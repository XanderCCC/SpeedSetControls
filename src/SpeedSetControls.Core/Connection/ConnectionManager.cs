using System.IO.Ports;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Connection;

/// <param name="Module">Which panel.</param>
/// <param name="Online">True once it has identified itself.</param>
/// <param name="Port">Port or emulator name while online.</param>
/// <param name="Firmware">Version reported in its ID line.</param>
public sealed record ModuleStatus(ModuleId Module, bool Online, string? Port, string? Firmware);

/// <summary>
/// Owns every panel connection. Panels are found by the ID they report, never by COM port number, so USB sockets
/// don't matter. Works with real serial ports (<see cref="EnableSerialScan"/>) and in-memory transports for the emulator
/// (<see cref="AddTransport"/>). Implements <see cref="IPanelOutput"/> so the sim bridge can drive lamps and gauges,
/// and raises <see cref="InputChanged"/> for every panel input so the bridge can write it to the sim.
/// Latest output values are kept and replayed when a panel (re)connects.
/// </summary>
public sealed class ConnectionManager : IPanelOutput, IDisposable
{
    private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryPortAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryPortMax = TimeSpan.FromSeconds(60);

    /// <summary>A port that never identified itself is retried after 5, 10, 20, 40 s, then every 60 s.</summary>
    private static TimeSpan RetryDelay(int fails)
    {
        var seconds = RetryPortAfter.TotalSeconds * Math.Pow(2, Math.Min(Math.Max(fails - 1, 0), 6));
        return TimeSpan.FromSeconds(Math.Min(seconds, RetryPortMax.TotalSeconds));
    }
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);

    private readonly PanelCatalogue _catalogue;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private readonly List<ModuleLink> _links = new();
    private readonly Dictionary<ModuleId, ModuleLink> _online = new();
    private readonly Dictionary<string, int> _outputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _portTried = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _portFails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnedControls = new(StringComparer.Ordinal);

    private Timer? _timer;
    private int _ticking;
    private bool _scanSerial;
    private bool _disposed;
    private DateTimeOffset _lastScan = DateTimeOffset.MinValue;
    private int _scanHolds;

    public ConnectionManager(PanelCatalogue catalogue, Func<DateTimeOffset>? clock = null)
    {
        _catalogue = catalogue;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Which COM ports may be opened while scanning. Null = all of them.</summary>
    public Func<string, bool>? PortAllowed { get; set; }

    /// <summary>How long a panel may stay silent before it counts as lost. Read on every tick, so changes apply at once.</summary>
    public TimeSpan LinkTimeout { get; set; } = ProtocolConstants.LinkTimeout;

    /// <summary>The COM ports Windows reports right now, sorted. Empty if they can't be listed.</summary>
    public static IReadOnlyList<string> ListPorts()
    {
        try
        {
            var ports = SerialPort.GetPortNames();
            Array.Sort(ports, StringComparer.OrdinalIgnoreCase);
            return ports;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Connection events and module diagnostics, as text. Raised on background threads.</summary>
    public event Action<string>? Log;

    /// <summary>Every raw protocol line, for debugging: link description, true = sent to the module, the line. Raised on background threads.</summary>
    public event Action<string, bool, string>? Traffic;

    /// <summary>A panel input changed (including the SYNC replay after connecting): control name, value.</summary>
    public event Action<string, int>? InputChanged;

    /// <summary>A panel came online or went away.</summary>
    public event Action? StatusChanged;

    /// <summary>Scan USB serial ports for panels (every few seconds while any are missing).</summary>
    public void EnableSerialScan(bool enabled)
    {
        lock (_gate)
            _scanSerial = enabled;
    }

    /// <summary>Starts the background tick (handshake retries, PINGs, timeouts, serial scan).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null)
                return;
            _timer = new Timer(_ => Tick(), null, TickInterval, TickInterval);
        }
    }

    /// <summary>Links a transport (emulator pipe or serial port) and starts the handshake.</summary>
    public void AddTransport(IModuleTransport transport)
    {
        var link = new ModuleLink(transport, _catalogue, TryAccept, _clock, () => LinkTimeout);
        link.Identified += OnIdentified;
        link.InputReceived += OnInput;
        link.Diagnostic += OnDiagnostic;
        link.Traffic += (l, outgoing, line) => Traffic?.Invoke(Describe(l), outgoing, line);
        link.Ended += OnEnded;

        lock (_gate)
        {
            if (_disposed)
            {
                link.Dispose();
                return;
            }

            _links.Add(link);
        }

        link.Start();
    }

    public IReadOnlyList<ModuleStatus> GetStatus()
    {
        lock (_gate)
        {
            return Enum.GetValues<ModuleId>()
                .Select(id => _online.TryGetValue(id, out var link)
                    ? new ModuleStatus(id, true, link.PortName, link.Firmware)
                    : new ModuleStatus(id, false, null, null))
                .ToList();
        }
    }

    /// <summary>Sets a lamp (0..255) or gauge (0..1000). Remembered, and sent now if its panel is online.</summary>
    public void SetOutput(string control, int value)
    {
        var def = _catalogue.Find(control);
        if (def is null || !def.IsOutput)
        {
            bool first;
            lock (_gate)
                first = _warnedControls.Add(control);
            if (first)
                RaiseLog($"Ignoring output for '{control}': not a lamp or gauge in the catalogue.");
            return;
        }

        value = Math.Clamp(value, def.Min, def.Max);

        ModuleLink? link;
        lock (_gate)
        {
            _outputs[control] = value;
            _online.TryGetValue(def.Module, out link);
        }

        link?.Send(ToCommand(def, value));
    }

    /// <summary>One step of the background work. The timer calls this; tests call it directly with a fake clock.</summary>
    public void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1)
            return;

        try
        {
            ModuleLink[] links;
            lock (_gate)
            {
                if (_disposed)
                    return;
                links = _links.ToArray();
            }

            foreach (var link in links)
                link.Tick();

            ScanSerialIfDue();
        }
        finally
        {
            Interlocked.Exchange(ref _ticking, 0);
        }
    }

    /// <summary>Puts every panel in a safe state (lamps off, gauges to zero), then closes all connections.</summary>
    public void Shutdown()
    {
        ModuleLink[] links;
        Timer? timer;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            timer = _timer;
            _timer = null;
            links = _links.ToArray();
            _links.Clear();
            _online.Clear();
        }

        timer?.Dispose();

        foreach (var link in links)
        {
            if (link.State == LinkState.Online && link.Module is { } module)
            {
                link.Send(new AllOffCommand());
                foreach (var gauge in _catalogue.ForModule(module).Where(c => c.Kind == ControlKind.Gauge))
                    link.Send(new GaugeCommand(gauge.Name, 0));
            }

        }

        // Close every port at the same time, and wait only a short while: a panel that was unplugged can be slow to close.
        try
        {
            Task.WaitAll(links.Select(l => Task.Run(l.Dispose)).ToArray(), TimeSpan.FromSeconds(2));
        }
        catch
        {
            // a failed close is not worth stopping for
        }

        StatusChanged?.Invoke();
    }

    public void Dispose() => Shutdown();

    /// <summary>
    /// Stops the serial scan opening ports until the returned token is disposed (used while flashing, so the scan does not
    /// grab the bootloader port or the rebooting panel). Holds can nest. Releasing the last one makes the next scan retry every port.
    /// </summary>
    public IDisposable HoldScanning()
    {
        lock (_gate)
            _scanHolds++;
        return new ScanHold(this);
    }

    private void EndHold()
    {
        lock (_gate)
        {
            if (_scanHolds > 0)
                _scanHolds--;
            if (_scanHolds == 0)
            {
                _portTried.Clear();
                _portFails.Clear();
                _lastScan = DateTimeOffset.MinValue;
            }
        }
    }

    private sealed class ScanHold : IDisposable
    {
        private ConnectionManager? _owner;

        public ScanHold(ConnectionManager owner) => _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.EndHold();
    }

    /// <summary>Closes our connection to a port (if we have one) so something else, such as the flasher, can use it. Returns true if a link was closed.</summary>
    public bool ReleasePort(string port)
    {
        ModuleLink[] found;
        string[] gone;
        lock (_gate)
        {
            found = _links.Where(l => string.Equals(l.PortName, port, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 0)
                return false;

            gone = found.Select(Describe).ToArray();
            foreach (var link in found)
            {
                _links.Remove(link);
                if (link.Module is { } module && _online.TryGetValue(module, out var online) && ReferenceEquals(online, link))
                    _online.Remove(module);
            }
        }

        foreach (var link in found)
        {
            if (link.State == LinkState.Online && link.Module is { } module)
            {
                link.Send(new AllOffCommand());
                foreach (var gauge in _catalogue.ForModule(module).Where(c => c.Kind == ControlKind.Gauge))
                    link.Send(new GaugeCommand(gauge.Name, 0));
            }

            link.Dispose();
        }

        foreach (var text in gone)
            RaiseLog($"{text}: closed so the port can be used for flashing.");
        StatusChanged?.Invoke();
        return true;
    }

    private bool TryAccept(ModuleId module)
    {
        lock (_gate)
            return !_online.ContainsKey(module);
    }

    private void OnIdentified(ModuleLink link)
    {
        if (link.Module is not { } module)
            return;

        List<ControlDefinition> pending;
        lock (_gate)
        {
            _online[module] = link;
            pending = _outputs.Keys
                .Select(name => _catalogue.Find(name))
                .Where(def => def is not null && def.Module == module)
                .Select(def => def!)
                .ToList();
        }

        RaiseLog($"{link.PortName}: {module.ToWire()} online (firmware {link.Firmware}).");

        foreach (var def in pending)
        {
            int value;
            lock (_gate)
                value = _outputs[def.Name];
            link.Send(ToCommand(def, value));
        }

        StatusChanged?.Invoke();
    }

    private void OnInput(ModuleLink link, InputMessage input)
    {
        bool current;
        lock (_gate)
            current = link.Module is { } module && _online.TryGetValue(module, out var online) && ReferenceEquals(online, link);

        if (current)
            InputChanged?.Invoke(input.Control, input.Value);
    }

    private void OnDiagnostic(ModuleLink link, string text) => RaiseLog($"{Describe(link)}: {text}");

    private void OnEnded(ModuleLink link, string reason)
    {
        var wasOnline = false;
        var quiet = false;
        lock (_gate)
        {
            _links.Remove(link);
            if (link.Module is { } module && _online.TryGetValue(module, out var online) && ReferenceEquals(online, link))
            {
                _online.Remove(module);
                wasOnline = true;
            }

            _portTried[link.PortName] = _clock();
            if (link.Module is null)
            {
                // Never identified itself: back off, and only say so the first time.
                var fails = _portFails.GetValueOrDefault(link.PortName) + 1;
                _portFails[link.PortName] = fails;
                quiet = fails > 1;
            }
            else
                _portFails.Remove(link.PortName);
        }

        if (wasOnline && link.Module is { } gone)
            RaiseLog($"{link.PortName}: {gone.ToWire()} panel went OFFLINE ({reason}).");
        else if (!quiet)
            RaiseLog($"{Describe(link)}: {reason}. Not a panel? It will be tried again quietly, less often each time.");
        StatusChanged?.Invoke();
    }

    private void ScanSerialIfDue()
    {
        var now = _clock();
        lock (_gate)
        {
            if (!_scanSerial || _scanHolds > 0 || now - _lastScan < ScanInterval || _online.Count >= Enum.GetValues<ModuleId>().Length)
                return;
            _lastScan = now;
        }

        string[] ports;
        try
        {
            ports = SerialPort.GetPortNames();
        }
        catch
        {
            return;
        }

        Array.Sort(ports, StringComparer.OrdinalIgnoreCase);
        foreach (var port in ports)
        {
            if (PortAllowed is { } allowed && !allowed(port))
                continue;

            lock (_gate)
            {
                var busy = _links.Any(l => l.PortName == port);
                var triedRecently = _portTried.TryGetValue(port, out var tried) && now - tried < RetryDelay(_portFails.GetValueOrDefault(port));
                if (busy || triedRecently)
                    continue;
                _portTried[port] = now;
            }

            AddTransport(new SerialModuleTransport(port));
        }
    }

    private static Message ToCommand(ControlDefinition def, int value) =>
        def.Kind == ControlKind.Gauge ? new GaugeCommand(def.Name, value) : new LedCommand(def.Name, value);

    private static string Describe(ModuleLink link) =>
        link.Module is { } module ? $"{link.PortName} ({module.ToWire()})" : link.PortName;

    private void RaiseLog(string text) => Log?.Invoke(text);
}
