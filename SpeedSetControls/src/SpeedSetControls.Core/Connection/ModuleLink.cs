using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Connection;

public enum LinkState
{
    /// <summary>Port open, sending WHO, waiting for ID.</summary>
    Handshaking,

    /// <summary>ID accepted; PING/PONG running.</summary>
    Online,

    /// <summary>Ended (failed, lost or closed). Final.</summary>
    Closed
}

/// <summary>
/// The PC side of the protocol for one transport: handshake (WHO until ID), SYNC, PING keep-alive and the 3 s
/// link timeout, and decoding of everything the module sends.
/// Time is injected (<c>clock</c>) and <see cref="Tick"/> is called by the owner, so tests need no real waiting.
/// No lock is held while sending or raising events, so in-memory transports can reply re-entrantly.
/// </summary>
public sealed class ModuleLink : IDisposable
{
    /// <summary>Malformed lines this soon after opening are expected (a 32u4 can emit junk) and ignored.</summary>
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(1);

    private readonly IModuleTransport _transport;
    private readonly PanelCatalogue _catalogue;
    private readonly Func<ModuleId, bool> _accepts;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<TimeSpan> _linkTimeout;
    private readonly object _gate = new();

    private LinkState _state = LinkState.Handshaking;
    private DateTimeOffset _openedAt;
    private DateTimeOffset _lastWho;
    private DateTimeOffset _lastPing;
    private DateTimeOffset _lastHeard;
    private ModuleId? _module;
    private string? _firmware;

    /// <param name="accepts">Asked when a module first identifies itself; false rejects it (e.g. that module is already connected).</param>
    public ModuleLink(
        IModuleTransport transport,
        PanelCatalogue catalogue,
        Func<ModuleId, bool>? accepts = null,
        Func<DateTimeOffset>? clock = null,
        Func<TimeSpan>? linkTimeout = null)
    {
        _linkTimeout = linkTimeout ?? (() => ProtocolConstants.LinkTimeout);
        _transport = transport;
        _catalogue = catalogue;
        _accepts = accepts ?? (_ => true);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The module has identified itself and been accepted. Also raised if it reboots and identifies again.</summary>
    public event Action<ModuleLink>? Identified;

    /// <summary>An input value from the module (including the SYNC replay), already checked against the catalogue.</summary>
    public event Action<ModuleLink, InputMessage>? InputReceived;

    /// <summary>Something worth showing in the debug log: ERR, LOG, bad lines.</summary>
    public event Action<ModuleLink, string>? Diagnostic;

    /// <summary>Every raw line on the wire, for the debug window and log file: true = sent to the module, false = received.</summary>
    public event Action<ModuleLink, bool, string>? Traffic;

    /// <summary>The link is over. Raised once with the reason.</summary>
    public event Action<ModuleLink, string>? Ended;

    public string PortName => _transport.Name;

    public LinkState State
    {
        get { lock (_gate) return _state; }
    }

    public ModuleId? Module
    {
        get { lock (_gate) return _module; }
    }

    public string? Firmware
    {
        get { lock (_gate) return _firmware; }
    }

    /// <summary>Opens the transport and starts the handshake. False if it could not be opened (<see cref="Ended"/> is raised).</summary>
    public bool Start()
    {
        _transport.LineReceived += OnLine;
        _transport.Closed += OnTransportClosed;

        var now = _clock();
        lock (_gate)
            _openedAt = _lastWho = _lastPing = _lastHeard = now;

        try
        {
            _transport.Open();
        }
        catch (Exception ex)
        {
            Fail($"could not open: {ex.Message}");
            return false;
        }

        TrySend(new WhoCommand());
        return true;
    }

    /// <summary>Sends a command if the link is online. False if it is not, or the write failed.</summary>
    public bool Send(Message message)
    {
        lock (_gate)
        {
            if (_state != LinkState.Online)
                return false;
        }

        return TrySend(message);
    }

    /// <summary>Drives retries, PING and timeouts. Call about every 250 ms.</summary>
    public void Tick()
    {
        var now = _clock();
        LinkState state;
        DateTimeOffset opened, lastWho, lastPing, lastHeard;
        lock (_gate)
        {
            state = _state;
            opened = _openedAt;
            lastWho = _lastWho;
            lastPing = _lastPing;
            lastHeard = _lastHeard;
        }

        switch (state)
        {
            case LinkState.Handshaking:
                if (now - opened >= ProtocolConstants.HandshakeTimeout)
                {
                    Fail($"no ID within {ProtocolConstants.HandshakeTimeout.TotalSeconds:0} s (not one of the desk panels?)");
                    return;
                }

                if (now - lastWho >= ProtocolConstants.HandshakeRetry)
                {
                    lock (_gate)
                        _lastWho = now;
                    TrySend(new WhoCommand());
                }

                break;

            case LinkState.Online:
                var timeout = _linkTimeout();
                if (now - lastHeard >= timeout)
                {
                    Fail($"no reply for {timeout.TotalSeconds:0} s");
                    return;
                }

                if (now - lastPing >= ProtocolConstants.PingInterval)
                {
                    lock (_gate)
                        _lastPing = now;
                    TrySend(new PingCommand());
                }

                break;
        }
    }

    /// <summary>Ends the link and closes the transport. <see cref="Ended"/> is raised.</summary>
    public void Close(string reason = "closed") => Fail(reason);

    /// <summary>Closes quietly: no <see cref="Ended"/>.</summary>
    public void Dispose()
    {
        lock (_gate)
            _state = LinkState.Closed;

        _transport.LineReceived -= OnLine;
        _transport.Closed -= OnTransportClosed;
        SafeClose();
    }

    private void OnLine(string line)
    {
        if (!string.IsNullOrWhiteSpace(line))
            Traffic?.Invoke(this, false, line.TrimEnd());

        var now = _clock();
        var result = ProtocolParser.ParseModuleLine(line);
        if (result.IsIgnored)
            return;

        DateTimeOffset opened;
        lock (_gate)
        {
            if (_state == LinkState.Closed)
                return;
            opened = _openedAt;
        }

        if (!result.IsOk)
        {
            if (now - opened >= QuietPeriod)
                RaiseDiagnostic($"bad line from module ({result.Error}): '{Shorten(line)}'");
            return;
        }

        lock (_gate)
            _lastHeard = now; // any valid line proves the module is alive

        switch (result.Message)
        {
            case IdentityMessage id:
                HandleIdentity(id, now);
                break;

            case InputMessage input:
                HandleInput(input);
                break;

            case ErrorMessage err:
                RaiseDiagnostic(err.Detail.Length == 0
                    ? $"module reported ERR {err.Code}"
                    : $"module reported ERR {err.Code} {err.Detail}");
                break;

            case LogMessage log:
                RaiseDiagnostic($"module: {log.Text}");
                break;

            // PongMessage: nothing to do beyond the lastHeard update above.
        }
    }

    private void HandleIdentity(IdentityMessage id, DateTimeOffset now)
    {
        if (id.ProtocolVersion != ProtocolConstants.Version)
        {
            Fail($"{id.Module.ToWire()} speaks protocol {id.ProtocolVersion}, this app speaks {ProtocolConstants.Version}");
            return;
        }

        bool reboot;
        ModuleId? current;
        lock (_gate)
        {
            if (_state == LinkState.Closed)
                return;
            reboot = _state == LinkState.Online;
            current = _module;
        }

        if (reboot)
        {
            if (current != id.Module)
            {
                Fail($"module changed identity from {current?.ToWire()} to {id.Module.ToWire()}");
                return;
            }
        }
        else if (!_accepts(id.Module))
        {
            Fail($"{id.Module.ToWire()} is already connected on another port");
            return;
        }

        lock (_gate)
        {
            _state = LinkState.Online;
            _module = id.Module;
            _firmware = id.Firmware;
            _lastPing = now;
            _lastHeard = now;
        }

        Identified?.Invoke(this);
        TrySend(new SyncCommand());
    }

    private void HandleInput(InputMessage input)
    {
        ModuleId? module;
        lock (_gate)
        {
            if (_state != LinkState.Online)
                return; // ignore until the module has identified itself
            module = _module;
        }

        var control = _catalogue.Find(input.Control);
        if (control is null || control.Module != module || !control.IsInput)
        {
            RaiseDiagnostic($"module sent an input it does not own: {input.Control}");
            return;
        }

        if (input.Value < control.Min || input.Value > control.Max)
        {
            RaiseDiagnostic($"{input.Control} value {input.Value} is outside {control.Min}..{control.Max}");
            return;
        }

        InputReceived?.Invoke(this, input);
    }

    private bool TrySend(Message message)
    {
        try
        {
            var line = ProtocolFormatter.Format(message);
            _transport.SendLine(line);
            Traffic?.Invoke(this, true, line);
            return true;
        }
        catch (Exception ex)
        {
            Fail($"write failed: {ex.Message}");
            return false;
        }
    }

    private void OnTransportClosed(string reason) => Fail($"connection lost: {reason}");

    private void Fail(string reason)
    {
        lock (_gate)
        {
            if (_state == LinkState.Closed)
                return;
            _state = LinkState.Closed;
        }

        _transport.LineReceived -= OnLine;
        _transport.Closed -= OnTransportClosed;
        SafeClose();
        Ended?.Invoke(this, reason);
    }

    private void SafeClose()
    {
        try
        {
            _transport.Close();
        }
        catch
        {
            // best effort
        }
    }

    private void RaiseDiagnostic(string text) => Diagnostic?.Invoke(this, text);

    private static string Shorten(string line) => line.Length <= 60 ? line : line[..60] + "...";
}
