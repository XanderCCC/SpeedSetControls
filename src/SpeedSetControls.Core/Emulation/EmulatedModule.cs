using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Emulation;

/// <summary>
/// A software stand-in for one Arduino panel. It speaks the module side of the protocol over a transport, so the PC app
/// can't tell it from the real thing: WHO/ID, SYNC, PING/PONG, L/G/ALLOFF/HOME, ERR replies and the 3 s fail-safe.
/// A window (or a test) drives the inputs with <see cref="SetInput"/> and watches <see cref="OutputChanged"/>.
/// Gauges jump straight to their target; there is no stepper model.
/// </summary>
public sealed class EmulatedModule : IDisposable
{
    public const string FirmwareVersion = "emu-1.0";

    private readonly IModuleTransport _transport;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Dictionary<string, ControlDefinition> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _outputs = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private Timer? _watchdogTimer;
    private DateTimeOffset _lastHostLine;
    private bool _safe;

    /// <param name="deviceTransport">The module end of the cable (for example from <see cref="InMemoryTransport.CreatePair"/>).</param>
    public EmulatedModule(ModuleId id, PanelCatalogue catalogue, IModuleTransport deviceTransport, Func<DateTimeOffset>? clock = null)
    {
        Id = id;
        _transport = deviceTransport;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Controls = catalogue.ForModule(id).ToList();

        foreach (var control in Controls)
        {
            _byName[control.Name] = control;
            if (control.IsInput)
                _inputs[control.Name] = DefaultInput(control);
            else
                _outputs[control.Name] = control.Min;
        }
    }

    public ModuleId Id { get; }

    /// <summary>Every control this panel has, in catalogue order.</summary>
    public IReadOnlyList<ControlDefinition> Controls { get; }

    /// <summary>A lamp or gauge value changed: control name, new value. Raised on whichever thread caused it.</summary>
    public event Action<string, int>? OutputChanged;

    /// <summary>Starts listening. <paramref name="runWatchdog"/> false is for tests that drive <see cref="Tick"/> themselves.</summary>
    public void Start(bool runWatchdog = true)
    {
        _lastHostLine = _clock();
        _transport.LineReceived += OnLine;
        _transport.Open();

        if (runWatchdog)
            _watchdogTimer = new Timer(_ => Tick(), null, 500, 500);
    }

    /// <summary>Current value of an input or output.</summary>
    public int GetValue(string control)
    {
        lock (_gate)
        {
            if (_inputs.TryGetValue(control, out var input))
                return input;
            return _outputs.TryGetValue(control, out var output) ? output : 0;
        }
    }

    /// <summary>Snapshot of every lamp and gauge value.</summary>
    public IReadOnlyDictionary<string, int> GetOutputs()
    {
        lock (_gate)
            return new Dictionary<string, int>(_outputs, StringComparer.Ordinal);
    }

    /// <summary>Moves a switch, selector, button or the handle, and reports it to the PC. Unknown or out-of-range values are ignored.</summary>
    public void SetInput(string control, int value)
    {
        bool changed;
        lock (_gate)
        {
            if (!_byName.TryGetValue(control, out var def) || !def.IsInput || value < def.Min || value > def.Max)
                return;

            changed = _inputs[control] != value;
            _inputs[control] = value;
        }

        // Never hold the lock while sending: the reply path can come straight back in.
        if (changed && _transport.IsOpen)
            Send(new InputMessage(control, value));
    }

    /// <summary>Fail-safe: no line from the PC for 3 s turns every lamp off and sends every gauge to zero.</summary>
    public void Tick()
    {
        List<(string Control, int Value)> changes;
        lock (_gate)
        {
            if (_safe || _clock() - _lastHostLine < ProtocolConstants.LinkTimeout)
                return;

            _safe = true;
            changes = ZeroOutputs(_ => true);
        }

        Raise(changes);
    }

    public void Dispose()
    {
        _watchdogTimer?.Dispose();
        _transport.LineReceived -= OnLine;
        _transport.Dispose();
    }

    private void OnLine(string line)
    {
        lock (_gate)
        {
            _lastHostLine = _clock();
            _safe = false;
        }

        var result = ProtocolParser.ParseHostLine(line);
        if (result.IsIgnored)
            return;

        if (!result.IsOk)
        {
            Send(ErrorFor(line, result.Error!));
            return;
        }

        switch (result.Message)
        {
            case WhoCommand:
                Send(new IdentityMessage(Id, FirmwareVersion, ProtocolConstants.Version));
                break;

            case SyncCommand:
                List<KeyValuePair<string, int>> inputs;
                lock (_gate)
                    inputs = _inputs.ToList();
                foreach (var (name, value) in inputs)
                    Send(new InputMessage(name, value));
                break;

            case PingCommand:
                Send(new PongMessage());
                break;

            case AllOffCommand:
                Raise(ZeroWith(c => c.Kind == ControlKind.Led));
                break;

            case HomeCommand:
                Raise(ZeroWith(c => c.Kind == ControlKind.Gauge));
                break;

            case LedCommand led:
                SetOutput(led.Control, ControlKind.Led, led.Level);
                break;

            case GaugeCommand gauge:
                SetOutput(gauge.Control, ControlKind.Gauge, gauge.Position);
                break;
        }
    }

    private void SetOutput(string control, ControlKind kind, int value)
    {
        var known = false;
        var changed = false;
        lock (_gate)
        {
            if (_byName.TryGetValue(control, out var def) && def.Kind == kind)
            {
                known = true;
                changed = _outputs[control] != value;
                _outputs[control] = value;
            }
        }

        if (!known)
        {
            Send(new ErrorMessage("UNKNOWN_CONTROL", control));
            return;
        }

        if (changed)
            OutputChanged?.Invoke(control, value);
    }

    private List<(string Control, int Value)> ZeroWith(Func<ControlDefinition, bool> pick)
    {
        lock (_gate)
            return ZeroOutputs(pick);
    }

    /// <summary>Caller holds the lock.</summary>
    private List<(string Control, int Value)> ZeroOutputs(Func<ControlDefinition, bool> pick)
    {
        var changes = new List<(string, int)>();
        foreach (var control in Controls.Where(c => c.IsOutput && pick(c)))
        {
            if (_outputs[control.Name] == 0)
                continue;
            _outputs[control.Name] = 0;
            changes.Add((control.Name, 0));
        }

        return changes;
    }

    private void Raise(List<(string Control, int Value)> changes)
    {
        foreach (var (control, value) in changes)
            OutputChanged?.Invoke(control, value);
    }

    private void Send(Message message)
    {
        try
        {
            _transport.SendLine(ProtocolFormatter.Format(message));
        }
        catch
        {
            // the cable is gone; the PC will notice by itself
        }
    }

    /// <summary>Resting state: handle mid-travel, selectors at OFF or CENTRE where they have one, everything else at its minimum.</summary>
    private static int DefaultInput(ControlDefinition control)
    {
        if (control.Kind == ControlKind.Analog)
            return (control.Min + control.Max) / 2;

        if (control.Kind == ControlKind.Selector && control.Positions is { } positions)
        {
            for (var i = 0; i < positions.Count; i++)
            {
                if (positions[i].Equals("OFF", StringComparison.OrdinalIgnoreCase)
                    || positions[i].Equals("CENTRE", StringComparison.OrdinalIgnoreCase))
                    return control.Min + i;
            }
        }

        return control.Min;
    }

    private static ErrorMessage ErrorFor(string line, string error)
    {
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (error.StartsWith("unknown command", StringComparison.Ordinal))
            return new ErrorMessage("BAD_CMD", parts.Length > 0 ? Shorten(parts[0]) : string.Empty);

        if (error.Contains("out of range", StringComparison.Ordinal))
            return new ErrorMessage("RANGE", parts.Length >= 3 ? Shorten($"{parts[1]} {parts[2]}") : string.Empty);

        return new ErrorMessage("BAD_ARG", parts.Length > 0 ? Shorten(parts[0]) : string.Empty);
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : text[..40];
}
