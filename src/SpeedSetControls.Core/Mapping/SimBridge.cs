using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;
using SpeedSetControls.Core.Sim;

namespace SpeedSetControls.Core.Mapping;

/// <summary>Where sim-driven values go: the connection manager (real or emulated panels) implements this.</summary>
public interface IPanelOutput
{
    /// <summary>Sets an LED/lamp (0..255) or gauge (0..1000) output by control name.</summary>
    void SetOutput(string control, int value);
}

/// <summary>Discards everything. Useful when only the sim side is being exercised.</summary>
public sealed class NullPanelOutput : IPanelOutput
{
    public void SetOutput(string control, int value)
    {
    }
}

/// <summary>One row of <see cref="SimBridge.Snapshot"/>.</summary>
public sealed record BridgeRow(string Control, string Controller, double? SimValue, int? PanelValue);

/// <summary>
/// Joins a sim backend and the panels using a <see cref="SimMapper"/>.
/// Sim → panel: <see cref="Tick"/> reads every mapped controller and sends only values that changed.
/// Panel → sim: <see cref="HandlePanelInput"/> writes the translated value(s).
/// All backend access happens under one lock, so backends needn't be thread-safe.
/// </summary>
public sealed class SimBridge
{
    private readonly ISimBackend _sim;
    private readonly SimMapper _mapper;
    private readonly IPanelOutput _panels;
    private readonly object _gate = new();
    private readonly Dictionary<string, double> _simValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _sent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _down = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _clock;
    private readonly DateTimeOffset?[] _chordSince;
    private readonly bool[] _chordOn;

    public SimBridge(ISimBackend sim, SimMapper mapper, IPanelOutput panels, Func<DateTimeOffset>? clock = null)
    {
        _sim = sim;
        _mapper = mapper;
        _panels = panels;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _chordSince = new DateTimeOffset?[mapper.Chords.Count];
        _chordOn = new bool[mapper.Chords.Count];
    }

    /// <summary>Raised once if the polling loop in <see cref="RunAsync"/> dies from an exception.</summary>
    public event Action<Exception>? Faulted;

    /// <summary>Raised after every write to the sim (controller, value, whether the sim accepted it). For diagnostics.</summary>
    public event Action<string, double, bool>? Written;

    /// <summary>A panel input changed. Call from the connection manager for every <c>I</c> message.</summary>
    public void HandlePanelInput(string control, int value)
    {
        lock (_gate)
        {
            IReadOnlyList<SimWrite> writes;
            if (control == HandleControl)
            {
                var handle = HandleWrites(ref value);
                if (handle is null)
                    return; // inside the dead band: the pot is just noisy

                writes = handle;
            }
            else
            {
                writes = _mapper.TranslateInput(control, value);
            }

            if (control == BrakeHoldControl && value != 0 && _brakeHoldLimitMph is { } limit
                && _lastSpeedPerMille * SpeedoFullScaleMph / 1000.0 > limit)
                return; // too fast: the real brake hold only works at walking pace

            if (value != 0 && _down.GetValueOrDefault(control) == 0)
                CountAntiOopsPress(control);

            if (control == "TSO" && value != 0 && _down.GetValueOrDefault(control) == 0)
                _tsoUntil = _clock() + TsoLit;

            _down[control] = value; // chords need to know what is held, mapped or not
            EvaluateHoldToggles();
            if (control == "REVERSER")
            {
                if (_lastReverser == 0 && value != 0)
                    _faultPulseUntil = _clock() + FaultPulse;
                _lastReverser = value;
            }

            if (control == "DRA" || control == "REVERSER" || control == "HAZARD_BTN" || control == "TSO")
                UpdateDerivedLamps();

            if (!_sim.IsConnected)
                return;

            // The first report of a control is the panel announcing its resting state when the desk starts, not the driver doing
            // anything. Writing a resting 0 (key out, reverser OFF, buttons up) would knock a train that is already keyed on.
            if (_firstReportSeen.Add(control) && value == 0 && control != HandleControl)
                return;

            foreach (var write in writes)
            {
                var target = write.Value;
                if (write.Toggle && _sim.TryRead(write.Controller, out var current))
                    target = Math.Abs(current - write.Value) < Math.Abs(current) ? 0 : write.Value;

                Write(write.Controller, target);
            }

            EvaluateChords();
        }
    }

    public const string BrakeHoldControl = "BRAKE_HOLD";
    public const string SpeedoControl = "GAUGE_SPEEDO";
    public const string MainReservoirControl = "GAUGE_MR";
    public const string BrakeCylinderControl = "GAUGE_BC";

    /// <summary>Speed at the top of the speedometer dial (both mapping files use 120 mph).</summary>
    public const double SpeedoFullScaleMph = 120;

    private double? _brakeHoldLimitMph;
    private double _lastSpeedPerMille;

    /// <summary>Brake hold only works at or below this speed (mph). Null = no limit. The real 375 is about 3 mph.</summary>
    public void SetBrakeHoldLimit(double? mph)
    {
        lock (_gate)
            _brakeHoldLimitMph = mph;
    }

    // ---- simulated main reservoir ----
    private bool _reservoirEnabled;
    private readonly MainReservoirModel _reservoir = new();

    /// <summary>Drive the main reservoir needle from a built-in model, when the sim gives no main reservoir of its own.</summary>
    public void SetSimulatedReservoir(bool enabled)
    {
        lock (_gate)
        {
            if (enabled && !_reservoirEnabled)
                _reservoir.Reset();
            _reservoirEnabled = enabled;
        }
    }

    // ---- speedo waver ----
    private bool _waverEnabled;
    private SpeedoWaver _waver = new();

    /// <summary>Adds a faint waver and the odd junction kick to the speedometer needle.</summary>
    public void SetSpeedoWaver(bool enabled)
    {
        lock (_gate)
            _waverEnabled = enabled;
    }

    // ---- anti-ice button extra ----
    public const int AntiOopsPresses = 10;
    public const int AntiOopsWindowMs = 5000;
    public const int AntiOopsDurationMs = 6000;

    private readonly List<DateTimeOffset> _antiOopsPresses = new();
    private DateTimeOffset? _antiOopsUntil;
    private DateTimeOffset _antiOopsStart;

    /// <summary>True while the sequence is running.</summary>
    public bool AntiOopsActive
    {
        get
        {
            lock (_gate)
                return _antiOopsUntil is { } until && _clock() < until;
        }
    }

    private void CountAntiOopsPress(string control)
    {
        if (control != "ANTI_ICE_BTN")
            return;

        var now = _clock();
        _antiOopsPresses.Add(now);
        _antiOopsPresses.RemoveAll(t => (now - t).TotalMilliseconds > AntiOopsWindowMs);
        if (_antiOopsPresses.Count >= AntiOopsPresses)
        {
            _antiOopsPresses.Clear();
            _antiOopsStart = now;
            _antiOopsUntil = now + TimeSpan.FromMilliseconds(AntiOopsDurationMs);
        }
    }

    // ---- lamps worked out by the app ----
    public const string DraLamp = "LAMP_DRA";
    public const string DsInterlockLamp = "LAMP_DS_DOOR_CLOSE";
    public const string SmInterlockLamp = "LAMP_SM_DOOR_CLOSE";
    public const string DsOpenLamp = "LAMP_DS_DOORS_OPEN";
    public const string SmOpenLamp = "LAMP_SM_DOORS_OPEN";

    private readonly DoorInterlockModel _doors = new();
    private bool _doorsLive;

    /// <summary>True once the sim has given door sounds, so the interlock lamps are being worked out.</summary>
    public bool DoorInterlockActive
    {
        get
        {
            lock (_gate)
                return _doorsLive;
        }
    }

    private const string FaultAckLamp = "LAMP_FAULT_ACK";
    private const string LineLamp = "LAMP_LINE";
    private const string McbLamp = "LAMP_MCB_VCB";
    private const string HazardLamp = "LAMP_HAZARD";
    private const string TsoLamp = "LAMP_TSO";
    private DateTimeOffset _tsoUntil = DateTimeOffset.MinValue;

    /// <summary>The train stop override lamp stays lit (yellow) this long after the TSO button is pushed (Brad, 9 Dec).</summary>
    public static readonly TimeSpan TsoLit = TimeSpan.FromSeconds(20);
    private const string SafetyIsoLamp = "LAMP_SAFETY_ISO";
    private int? _lastReverser;
    private bool _wasDeskOff;
    private DateTimeOffset _faultPulseUntil = DateTimeOffset.MinValue;

    /// <summary>The train fault lamp flashes this long (about 1 s, from the user) when the reverser comes out of OFF (the start-up and self-test state) (a little less than the AWS sunflower stays lit).</summary>
    public static readonly TimeSpan FaultPulse = TimeSpan.FromSeconds(1.0);

    /// <summary>
    /// True while the desk is off in the sim. Goes by the sim's own reverser (turned back into a panel position through the
    /// mapping curve) so the lamp matches the train, and falls back to the panel's reverser when the sim gives no reading.
    /// </summary>
    private bool DeskOff()
    {
        if (_mapper.FindInput("REVERSER") is { Chord: null, Toggle: false } entry && _sim.TryRead(entry.Controller, out var v))
        {
            var position = entry.Curve is null ? v : entry.Curve.InverseEvaluate(v);
            return Math.Round(position) == 0;
        }

        return _lastReverser == 0;
    }

    /// <summary>True while the MCB/VCB lamp is lit (as last sent). The Line lamp is then off.</summary>
    private bool McbLit() => _sent.GetValueOrDefault(McbLamp, 0) != 0;

    private bool _lampTestOn;
    private bool _isolatedCached;
    private long? _isolatedReadAtMs;

    /// <summary>True when the sim says AWS or DSD is isolated (a listed controller reads 0). Read at most 4 times a second: over TSW's HTTP API each read is a request.</summary>
    private bool AnySafetySystemIsolated()
    {
        if (_mapper.IsolatedWhenZero.Count == 0 && _mapper.IsolatedWhenOn.Count == 0)
            return false;

        var now = _clock().ToUnixTimeMilliseconds();
        if (_isolatedReadAtMs is { } at && now - at < 250)
            return _isolatedCached;

        _isolatedReadAtMs = now;
        _isolatedCached = false;
        foreach (var controller in _mapper.IsolatedWhenZero)
            if (_sim.TryRead(controller, out var v) && v < 0.5)
                _isolatedCached = true;
        foreach (var controller in _mapper.IsolatedWhenOn)
            if (_sim.TryRead(controller, out var on) && on >= 0.5)
                _isolatedCached = true;
        return _isolatedCached;
    }

    /// <summary>Hazard flasher: about 1.5 flashes a second (333 ms on, 333 ms off).</summary>
    public static readonly TimeSpan HazardHalfPeriod = TimeSpan.FromMilliseconds(333);

    private bool HazardPhaseOn() => (_clock().ToUnixTimeMilliseconds() / (long)HazardHalfPeriod.TotalMilliseconds) % 2 == 0;

    private int LampLevel(bool on) =>
        on ? (int)Math.Round(ProtocolConstants.LedMax * _lampBrightness / 100.0, MidpointRounding.AwayFromZero) : 0;

    private void SendDerived(string lamp, int level)
    {
        if (_mapper.Outputs.Any(b => b.Control.Name == lamp))
            return; // the mapping drives this lamp itself

        // A panel's lamps start off, so an off lamp that was never sent needs nothing sent.
        if (_sent.GetValueOrDefault(lamp, 0) == level)
            return;

        _sent[lamp] = level;
        _panels.SetOutput(lamp, level);
    }

    /// <summary>The DRA lamp follows the DRA plunger. The blue interlock lamps follow the doors. Gate held.</summary>
    private void UpdateDerivedLamps()
    {
        if (_outputsHeld || AntiOopsNow())
            return;

        // With the desk off (reverser OFF) the DRA lamp is dark even if the plunger is still set.
        // The reverser can be moved in the game's own cab too: leaving OFF there starts the pulse as well.
        var deskOffNow = _sim.IsConnected && DeskOff();
        if (_wasDeskOff && !deskOffNow)
            _faultPulseUntil = _clock() + FaultPulse;
        _wasDeskOff = deskOffNow;

        SendDerived(DraLamp, LampLevel(_down.GetValueOrDefault("DRA") != 0 && !(_sim.IsConnected && DeskOff())));

        // Like keying on in the real cab: the train fault lamp lights briefly when the reverser comes out of OFF.
        SendDerived(FaultAckLamp, LampLevel(_sim.IsConnected && _clock() < _faultPulseUntil));

        // The real cab lights Safety systems isolated while the desk is off (reverser in OFF). Where the mapping drives the lamp itself
        // (Classic, from DVDIsolate) that mapping wins.
        // The hazard button latches and its lamp blinks while on, like the indicators. Nothing in the sim drives it.
        SendDerived(HazardLamp, LampLevel(_down.TryGetValue("HAZARD_BTN", out var hazard) && hazard != 0 && HazardPhaseOn()));
        SendDerived(SafetyIsoLamp, LampLevel(_sim.IsConnected && (DeskOff() || AnySafetySystemIsolated())));

        // The TSO lamp lights for 20 s after the button is pushed, and with the other TPWS lamps during the self-test.
        var tsoInTest = _mapper.LampTest is { } tsoTest && tsoTest.Lamps.Contains(TsoLamp) && _lampTestOn;
        SendDerived(TsoLamp, LampLevel(_sim.IsConnected && (tsoInTest || _clock() < _tsoUntil)));

        if (_mapper.LampTest is { } test)
            foreach (var lamp in test.Lamps.Where(l => l != TsoLamp))
                SendDerived(lamp, LampLevel(_sim.IsConnected && _lampTestOn));

        if (_sim.IsConnected)
        {
            var on = LampLevel(true);
            foreach (var lamp in _mapper.AlwaysOn)
                SendDerived(lamp, lamp == LineLamp && McbLit() ? 0 : on);

            var haveLeft = _sim.TryRead("DoorSoundLeft", out var left);
            var haveRight = _sim.TryRead("DoorSoundRight", out var right);
            if (haveLeft || haveRight)
            {
                _doorsLive = true;
                _doors.Step(haveLeft ? left : null, haveRight ? right : null);
            }
        }

        if (_doorsLive)
        {
            // The blue interlock lamps stay lit with the doors closed even while the desk is off (user, 3 Dec).
            var level = LampLevel(_doors.AllClosed);
            SendDerived(DsInterlockLamp, level);
            SendDerived(SmInterlockLamp, level);
            SendDerived(DsOpenLamp, LampLevel(_doors.LeftOpen));
            SendDerived(SmOpenLamp, LampLevel(_doors.RightOpen));
        }
    }

    private static readonly Lazy<(string Name, ControlKind Kind)[]> AntiOopsControls = new(() =>
        PanelCatalogue.LoadDefault().Controls
            .Where(c => c.Kind == ControlKind.Gauge || c.Kind == ControlKind.Led)
            .Select(c => (c.Name, c.Kind))
            .ToArray());

    private readonly HashSet<string> _antiOopsTouched = new(StringComparer.Ordinal);
    private bool _antiOopsRunning;

    private bool AntiOopsNow() => _antiOopsUntil is { } until && _clock() < until;

    /// <summary>
    /// The dance, in four moves over 6 s: a running light along the lamps while a wave rolls across the needles; a
    /// checkerboard flash while every needle swings together; a sparkle of lamps while the needles flick in opposite
    /// directions; then every lamp on and every needle at full scale.
    /// </summary>
    private int AntiOopsValue(string name, ControlKind kind, DateTimeOffset now)
    {
        var all = AntiOopsControls.Value;
        var index = Array.FindIndex(all, c => c.Name == name);
        if (index < 0)
            index = Math.Abs(name.GetHashCode() % 16);

        var t = (now - _antiOopsStart).TotalSeconds;
        var lampOn = (int)Math.Round(ProtocolConstants.LedMax * _lampBrightness / 100.0, MidpointRounding.AwayFromZero);

        if (kind == ControlKind.Gauge)
        {
            double v;
            if (t < 2)
                v = 500 + 500 * Math.Sin(t * 6 + index * 1.3);                       // travelling wave
            else if (t < 4)
                v = 500 + 500 * Math.Sin((t - 2) * 11);                              // all swing together
            else if (t < 5.5)
                v = (Math.Floor((t - 4) * 5) + index) % 2 == 0 ? 950 : 50;           // alternate flicks
            else
                v = 1000;
            return (int)Math.Round(Math.Clamp(v, 0, 1000), MidpointRounding.AwayFromZero);
        }

        bool on;
        if (t < 2)
        {
            var count = Math.Max(1, all.Count(c => c.Kind == ControlKind.Led));
            var lampIndex = all.Take(index + 1).Count(c => c.Kind == ControlKind.Led) - 1;
            var head = (t * 14) % count;
            var d = (lampIndex - head + count) % count;
            on = d < 4;                                                               // running light, 4 lamps long
        }
        else if (t < 4)
            on = (index + (int)((t - 2) * 6)) % 2 == 0;                              // checkerboard
        else if (t < 5.5)
            on = ((index * 2654435761u + (uint)((t - 4) * 12) * 40503u) >> 7) % 3 == 0; // sparkle
        else
            on = true;
        return on ? lampOn : 0;
    }

    /// <summary>Drives every gauge and lamp the panels have, mapped or not, while the dance runs. Gate held.</summary>
    private void AntiOopsDance()
    {
        var now = _clock();
        foreach (var (name, kind) in AntiOopsControls.Value)
        {
            _antiOopsTouched.Add(name);
            var value = AntiOopsValue(name, kind, now);
            if (_sent.TryGetValue(name, out var last) && last == value)
                continue;

            _sent[name] = value;
            _panels.SetOutput(name, value);
        }
    }

    /// <summary>After the dance: every touched control is forgotten so the normal paths resend, and lamps nothing else drives go dark. Gate held.</summary>
    private void AntiOopsRestore()
    {
        var driven = new HashSet<string>(_mapper.Outputs.Select(b => b.Control.Name), StringComparer.Ordinal);
        // The hold-toggle and derived lamps skip a send when their level is already 0, so they are zeroed here and
        // re-sent by their own code on the next tick if they should be lit.
        if (_mapper.DialLights is { } dial)
            foreach (var c in dial.Controls)
                driven.Add(c);
        if (_reservoirEnabled)
            driven.Add(MainReservoirControl);

        foreach (var name in _antiOopsTouched)
        {
            _sent.Remove(name);
            if (driven.Contains(name))
                continue;

            _sent[name] = 0;
            _panels.SetOutput(name, 0);
        }

        _antiOopsTouched.Clear();
    }

    /// <summary>The panel's power/brake handle, which the handle calibration applies to.</summary>
    public const string HandleControl = "HANDLE";

    private bool _handleInvert;
    private int _handleDeadband;
    private int[] _handleDetents = Array.Empty<int>();
    private int? _handleLast;
    private int _handleNotch = -1;

    /// <summary>Handle calibration: flip the direction (straight-line mode only), ignore small movements, and snap to learned detents.</summary>
    /// <param name="invert">The pot reads backwards.</param>
    /// <param name="deadband">Ignore movements smaller than this many counts.</param>
    /// <param name="detents">Raw value at each detent (same count as the mapping's notches), or empty for the straight-line curve.</param>
    public void SetHandleCalibration(bool invert, int deadband, IReadOnlyList<int>? detents)
    {
        lock (_gate)
        {
            _handleInvert = invert;
            _handleDeadband = Math.Max(0, deadband);
            _handleDetents = detents?.ToArray() ?? Array.Empty<int>();
            _handleLast = null;
            _handleNotch = -1;
        }
    }

    /// <summary>Sim writes for a handle movement, or null to ignore it. Call with the gate held.</summary>
    private IReadOnlyList<SimWrite>? HandleWrites(ref int value)
    {
        var raw = value;

        if (_handleDeadband > 0 && _handleLast is { } last
            && Math.Abs(raw - last) < _handleDeadband
            && raw > ProtocolConstants.AnalogMin && raw < ProtocolConstants.AnalogMax)
            return null;

        _handleLast = raw;

        // Learned detents are raw pot readings, so they already encode the direction; Invert only matters without them.
        if (_handleDetents.Length > 0 && _handleDetents.Length == _mapper.NotchCount(HandleControl))
        {
            var best = 0;
            for (var i = 1; i < _handleDetents.Length; i++)
            {
                if (Math.Abs(raw - _handleDetents[i]) < Math.Abs(raw - _handleDetents[best]))
                    best = i;
            }

            if (best == _handleNotch)
                return Array.Empty<SimWrite>(); // still in the same detent

            _handleNotch = best;
            return _mapper.NotchWrite(HandleControl, best) is { } write ? new[] { write } : Array.Empty<SimWrite>();
        }

        if (_handleInvert)
            value = ProtocolConstants.AnalogMax - raw;

        return _mapper.TranslateInput(HandleControl, value);
    }

    private readonly HashSet<string> _weightedGauges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NeedleSmoother> _smoothers = new(StringComparer.Ordinal);
    private double _needleApplySeconds = 3.0;
    private double _needleReleaseSeconds = 5.0;

    /// <summary>The gauges that get needle weight (the brake gauges: main reservoir and brake cylinder).</summary>
    public static readonly string[] BrakeGauges = { "GAUGE_MR", "GAUGE_BC" };

    /// <summary>
    /// Realism: the named gauges chase the sim's value at a limited speed instead of jumping. An empty list turns it off.
    /// </summary>
    /// <param name="controls">Gauge control names to apply it to.</param>
    /// <param name="applySeconds">Seconds for a full-scale rise.</param>
    /// <param name="releaseSeconds">Seconds for a full-scale fall.</param>
    public void SetNeedleWeight(IEnumerable<string> controls, double applySeconds, double releaseSeconds)
    {
        lock (_gate)
        {
            _weightedGauges.Clear();
            foreach (var control in controls)
                _weightedGauges.Add(control);

            _needleApplySeconds = applySeconds;
            _needleReleaseSeconds = releaseSeconds;
            _smoothers.Clear();
            _sent.Clear();
        }
    }

    private readonly Dictionary<string, (int Zero, int Full)> _gaugeTrims = new(StringComparer.Ordinal);
    private int? _chordHoldMs;

    /// <summary>Sets where a gauge needle sits at zero and at full scale (per-mille). Takes effect on the next tick.</summary>
    public void SetGaugeTrim(string control, int zero, int full)
    {
        lock (_gate)
        {
            if (zero == ProtocolConstants.GaugeMin && full == ProtocolConstants.GaugeMax)
                _gaugeTrims.Remove(control);
            else
                _gaugeTrims[control] = (zero, full);

            _sent.Remove(control);
        }
    }

    /// <summary>Forget every gauge trim.</summary>
    public void ClearGaugeTrims()
    {
        lock (_gate)
        {
            _gaugeTrims.Clear();
            _sent.Clear();
        }
    }

    /// <summary>Overrides how long chord buttons (the doors) must be held together. Null = what the mapping says.</summary>
    public int? ChordHoldMs
    {
        get => _chordHoldMs;
        set
        {
            lock (_gate)
                _chordHoldMs = value;
        }
    }

    /// <summary>How long a hold-to-toggle button must be held before it flips its lamp.</summary>
    public const int HoldToggleMs = 2000;

    /// <summary>
    /// Buttons that flip a lamp the sim knows nothing about when held for <see cref="HoldToggleMs"/> (the anti-ice button:
    /// Brad says hold about two seconds for the yellow light to come on, hold again to switch it off; nothing else happens).
    /// </summary>
    public static readonly (string Button, string Lamp)[] HoldToggles = { ("ANTI_ICE_BTN", "LAMP_ANTI_ICE") };

    private readonly DateTimeOffset?[] _holdSince = new DateTimeOffset?[HoldToggles.Length];
    private readonly bool[] _holdFired = new bool[HoldToggles.Length];
    private readonly bool[] _holdLampOn = new bool[HoldToggles.Length];

    /// <summary>True if the hold-to-toggle lamp with this name is currently on.</summary>
    public bool IsHoldToggleOn(string lamp)
    {
        lock (_gate)
        {
            for (var i = 0; i < HoldToggles.Length; i++)
            {
                if (HoldToggles[i].Lamp == lamp)
                    return _holdLampOn[i];
            }

            return false;
        }
    }

    /// <summary>Flips each hold-to-toggle lamp once its button has been held long enough, and sends the lamp. Call with the gate held.</summary>
    private void EvaluateHoldToggles()
    {
        var now = _clock();
        for (var i = 0; i < HoldToggles.Length; i++)
        {
            var (button, lamp) = HoldToggles[i];
            if (_down.GetValueOrDefault(button) == 0)
            {
                _holdSince[i] = null;
                _holdFired[i] = false;
            }
            else
            {
                _holdSince[i] ??= now;
                if (!_holdFired[i] && now - _holdSince[i]!.Value >= TimeSpan.FromMilliseconds(HoldToggleMs))
                {
                    _holdFired[i] = true; // one flip per press, however long it is held
                    _holdLampOn[i] = !_holdLampOn[i];
                }
            }

            if (_outputsHeld || AntiOopsNow())
                continue;

            var level = _holdLampOn[i] ? (int)Math.Round(ProtocolConstants.LedMax * _lampBrightness / 100.0, MidpointRounding.AwayFromZero) : 0;
            // A panel's lamps start off, so an off lamp that was never sent needs nothing sent.
            if (_sent.GetValueOrDefault(lamp, 0) == level)
                continue;

            _sent[lamp] = level;
            _panels.SetOutput(lamp, level);
        }
    }

    private void Write(string controller, double value)
    {
        var ok = _sim.TryWrite(controller, value);
        Written?.Invoke(controller, value, ok);
    }

    /// <summary>
    /// Chords (see <see cref="MappingEntry.Chord"/>): switch on once both buttons have been held for the hold time,
    /// off as soon as either is released. Call with the gate held.
    /// </summary>
    private void EvaluateChords()
    {
        var chords = _mapper.Chords;
        if (chords.Count == 0)
            return;

        var now = _clock();
        for (var i = 0; i < chords.Count; i++)
        {
            var entry = chords[i];
            var chord = entry.Chord!;
            var both = _down.GetValueOrDefault(entry.Control) != 0 && _down.GetValueOrDefault(chord.With) != 0;

            if (!both)
            {
                _chordSince[i] = null;
                if (_chordOn[i])
                {
                    _chordOn[i] = false;
                    var off = _mapper.ChordWrite(entry, active: false);
                    Write(off.Controller, off.Value);
                }

                continue;
            }

            _chordSince[i] ??= now;
            if (!_chordOn[i] && now - _chordSince[i]!.Value >= TimeSpan.FromMilliseconds(_chordHoldMs ?? chord.HoldMs))
            {
                _chordOn[i] = true;
                var on = _mapper.ChordWrite(entry, active: true);
                Write(on.Controller, on.Value);
            }
        }
    }

    /// <summary>
    /// While true the bridge keeps reading the sim but sends nothing to the panels (the self-test uses them). Setting it
    /// back to false makes the next <see cref="Tick"/> send every output again.
    /// </summary>
    public bool OutputsHeld
    {
        get => _outputsHeld;
        set
        {
            lock (_gate)
            {
                _outputsHeld = value;
                if (!value)
                    _sent.Clear();
            }
        }
    }

    private bool _outputsHeld;

    /// <summary>
    /// True (default): the dial lights (speedometer, brake gauge) follow the sim. False: <see cref="DialLightsManualOn"/>
    /// decides and the sim is ignored.
    /// </summary>
    public bool DialLightsFollowSim
    {
        get => _dialFollowSim;
        set
        {
            lock (_gate)
                _dialFollowSim = value;
        }
    }

    /// <summary>Manual dial light switch. Used only while <see cref="DialLightsFollowSim"/> is false.</summary>
    public bool DialLightsManualOn
    {
        get => _dialManualOn;
        set
        {
            lock (_gate)
                _dialManualOn = value;
        }
    }

    /// <summary>Brightness of the mapped button and indicator lamps, 0..100 percent.</summary>
    public int LampBrightness
    {
        get => _lampBrightness;
        set
        {
            lock (_gate)
            {
                _lampBrightness = Math.Clamp(value, 0, 100);
                _sent.Clear();
            }
        }
    }

    private bool _dialFollowSim = true;
    private bool _dialManualOn = true;
    private int _lampBrightness = 100;

    /// <summary>What the sim says about the dial lights right now (the enabling controller reads on).</summary>
    public bool DialLightsSimAllows { get; private set; }

    /// <summary>True when the dial lights are lit right now (sim allows and the software switch is on).</summary>
    public bool DialLightsLit { get; private set; }

    /// <summary>Forget what was sent so the next <see cref="Tick"/> pushes every output again (call after a panel reconnects).</summary>
    public void ResendAll()
    {
        lock (_gate)
            _sent.Clear();
    }

    /// <summary>What each output was last sent, for easing everything down when the sim is disconnected.</summary>
    public IReadOnlyDictionary<string, int> SentSnapshot()
    {
        lock (_gate)
            return new Dictionary<string, int>(_sent);
    }

    /// <summary>Reads the sim once and sends changed outputs to the panels.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            EvaluateHoldToggles();
            _lampTestOn = _mapper.LampTest is { } lampTest && _sim.TryRead(lampTest.Controller, out var testValue) && testValue >= 0.5;
            UpdateDerivedLamps();

            if (!_sim.IsConnected)
                return;

            EvaluateChords();

            if (_outputsHeld)
                return;

            var attempted = 0;
            var succeeded = 0;
            var antiOopsNow = AntiOopsNow();
            if (antiOopsNow)
            {
                _antiOopsRunning = true;
                AntiOopsDance();
            }
            else if (_antiOopsRunning)
            {
                _antiOopsRunning = false;
                AntiOopsRestore();
            }

            foreach (var binding in _mapper.Outputs)
            {
                attempted++;
                var haveFirst = _sim.TryRead(binding.Controller, out var simValue);
                if (binding.OrController is not null && _sim.TryRead(binding.OrController, out var orValue))
                {
                    simValue = haveFirst ? Math.Max(simValue, orValue) : orValue;
                    haveFirst = true;
                }

                if (haveFirst && binding.AndController is not null && _sim.TryRead(binding.AndController, out var andValue))
                    simValue = Math.Min(simValue, andValue);

                if (!haveFirst)
                    continue;

                succeeded++;

                var name = binding.Control.Name;
                _simValues[name] = simValue;

                var panelValue = _mapper.TranslateOutput(binding, simValue);
                if (binding.HoldOffMs > 0)
                {
                    var nowMs = _clock().ToUnixTimeMilliseconds();
                    if (panelValue != 0)
                        _holdLast[name] = (nowMs, panelValue);
                    else if (_holdLast.TryGetValue(name, out var held) && nowMs - held.AtMs < binding.HoldOffMs)
                        panelValue = held.Value;
                }
                if (name == SpeedoControl)
                    _lastSpeedPerMille = panelValue;
                if (name == BrakeCylinderControl)
                    _lastBcPerMille = panelValue;
                if (name == SpeedoControl && _waverEnabled && binding.Control.Kind == ControlKind.Gauge)
                    panelValue = (int)Math.Round(_waver.Apply(panelValue, _clock()), MidpointRounding.AwayFromZero);
                if (_weightedGauges.Contains(name) && binding.Control.Kind == ControlKind.Gauge)
                {
                    if (!_smoothers.TryGetValue(name, out var smoother))
                        _smoothers[name] = smoother = new NeedleSmoother(_needleApplySeconds, _needleReleaseSeconds, ProtocolConstants.GaugeMax);
                    panelValue = (int)Math.Round(smoother.Step(panelValue, _clock()), MidpointRounding.AwayFromZero);
                }
                if (name == DraLamp && panelValue != 0 && DeskOff())
                    panelValue = 0; // desk off: the DRA lamp goes dark even if the sim still has DRA set
                if (name == LineLamp && McbLit())
                    panelValue = 0; // with the MCB lamp lit there is no line supply
                if (_lampTestOn && binding.Control.Kind == ControlKind.Led && _mapper.LampTest!.Lamps.Contains(name))
                    panelValue = ProtocolConstants.LedMax;
                if (_lampBrightness < 100 && binding.Control.Kind == ControlKind.Led)
                    panelValue = (int)Math.Round(panelValue * _lampBrightness / 100.0, MidpointRounding.AwayFromZero);
                if (binding.Control.Kind == ControlKind.Gauge && _gaugeTrims.TryGetValue(name, out var trim))
                    panelValue = Math.Clamp(
                        trim.Zero + (int)Math.Round(panelValue * (trim.Full - trim.Zero) / (double)ProtocolConstants.GaugeMax, MidpointRounding.AwayFromZero),
                        ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax);
                if (antiOopsNow)
                    continue; // AntiOopsDance already drives every control
                if (_sent.TryGetValue(name, out var last) && last == panelValue)
                    continue;

                _sent[name] = panelValue;
                _panels.SetOutput(name, panelValue);
            }

            StepReservoir(antiOopsNow);
            WatchForLostSim(attempted, succeeded);
            WatchSimAvailable();
            if (!antiOopsNow)
                UpdateDialLights();
        }
    }

    private readonly HashSet<string> _firstReportSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long AtMs, int Value)> _holdLast = new();

    private double _lastBcPerMille;

    /// <summary>Drives the main reservoir needle from the built-in model when enabled and the sim has no reservoir of its own. Gate held.</summary>
    private void StepReservoir(bool antiOopsNow)
    {
        if (!_reservoirEnabled)
            return;
        if (_mapper.Outputs.Any(b => b.Control.Name == MainReservoirControl))
            return; // the sim reports a real one

        var bar = _reservoir.Step(_clock(), _lastBcPerMille / 1000.0 * 7.0);
        if (antiOopsNow)
            return; // the dance already drives this needle

        var value = (int)Math.Round(bar / 10.0 * ProtocolConstants.GaugeMax, MidpointRounding.AwayFromZero);
        if (_gaugeTrims.TryGetValue(MainReservoirControl, out var trim))
            value = Math.Clamp(
                trim.Zero + (int)Math.Round(value * (trim.Full - trim.Zero) / (double)ProtocolConstants.GaugeMax, MidpointRounding.AwayFromZero),
                ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax);
        value = Math.Clamp(value, ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax);
        if (_sent.TryGetValue(MainReservoirControl, out var last) && last == value)
            return;

        _sent[MainReservoirControl] = value;
        _panels.SetOutput(MainReservoirControl, value);
    }

    /// <summary>How many polls in a row must read nothing at all before the sim counts as lost.</summary>
    public const int StalledTicksBeforeLost = 15;

    private int _blindTicks;
    private bool _lostRaised;

    /// <summary>
    /// Raised once when every mapped controller has failed to read for <see cref="StalledTicksBeforeLost"/> polls in a row.
    /// In TSW that is what a change of train, or leaving the cab, looks like: the old controller paths stop answering.
    /// The app reacts by disconnecting so that it can reconnect and pick the mapping that suits the new train.
    /// </summary>
    public event Action? SimLost;

    private long _nextAvailableCheckMs;
    private int _unavailableChecks;
    private bool _unavailableRaised;

    /// <summary>Checks once a second that the backend still has its sim; three bad checks in a row count as lost.</summary>
    private void WatchSimAvailable()
    {
        var nowMs = _clock().ToUnixTimeMilliseconds();
        if (nowMs < _nextAvailableCheckMs)
            return;
        _nextAvailableCheckMs = nowMs + 1000;

        if (_sim.StillAvailable())
        {
            _unavailableChecks = 0;
            _unavailableRaised = false;
            return;
        }

        if (++_unavailableChecks >= 3 && !_unavailableRaised)
        {
            _unavailableRaised = true; // own flag: good stale reads reset _lostRaised every tick
            SimLost?.Invoke();
        }
    }

    private void WatchForLostSim(int attempted, int succeeded)
    {
        if (attempted == 0)
            return;

        if (succeeded > 0)
        {
            _blindTicks = 0;
            _lostRaised = false;
            return;
        }

        if (++_blindTicks >= StalledTicksBeforeLost && !_lostRaised)
        {
            _lostRaised = true;
            SimLost?.Invoke();
        }
    }

    /// <summary>Lights or darkens the dial lamps. Call with the gate held.</summary>
    private void UpdateDialLights()
    {
        var spec = _mapper.DialLights;
        if (spec is null)
            return;

        var simAllows = spec.EnabledBy is null
            || (_sim.TryRead(spec.EnabledBy, out var enable) && enable >= 0.5);
        DialLightsSimAllows = simAllows;
        var lit = _dialFollowSim ? simAllows : _dialManualOn;
        DialLightsLit = lit;

        var value = lit ? spec.Level : 0;
        foreach (var name in spec.Controls)
        {
            if (_sent.TryGetValue(name, out var last) && last == value)
                continue;

            _sent[name] = value;
            _panels.SetOutput(name, value);
        }
    }

    /// <summary>Runs <see cref="Tick"/> at <paramref name="hz"/> until cancelled.</summary>
    public async Task RunAsync(int hz, CancellationToken cancellationToken)
    {
        var period = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(hz, 1, 100));
        using var timer = new PeriodicTimer(period);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                Tick();
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
        }
    }

    private const int ParallelReads = 8;

    /// <summary>Reads the named controllers. Unknown or unreadable ones are left out.</summary>
    public Dictionary<string, double> ReadValues(IEnumerable<string> controllers)
    {
        var names = controllers as IReadOnlyCollection<string> ?? controllers.ToList();

        // HTTP backends can answer many requests at once, which turns a multi-second pass over a TSW cab into a
        // fraction of that. They are read without the bridge lock, so panel presses and the output poll are never held up.
        if (_sim is IParallelReadBackend)
        {
            var found = new System.Collections.Concurrent.ConcurrentDictionary<string, double>(StringComparer.Ordinal);
            Parallel.ForEach(
                names,
                new ParallelOptions { MaxDegreeOfParallelism = ParallelReads },
                name =>
                {
                    if (_sim.IsConnected && _sim.TryRead(name, out var value))
                        found[name] = value;
                });
            return new Dictionary<string, double>(found, StringComparer.Ordinal);
        }

        var result = new Dictionary<string, double>(StringComparer.Ordinal);

        // One lock per read, not one for the whole pass: panel presses and the output poll must not wait for the
        // whole pass over the sim.
        foreach (var name in names)
        {
            lock (_gate)
            {
                if (!_sim.IsConnected)
                    return result;

                if (_sim.TryRead(name, out var value))
                    result[name] = value;
            }
        }

        return result;
    }

    /// <summary>Latest sim value and panel value for every mapped output, for monitor windows.</summary>
    public IReadOnlyList<BridgeRow> Snapshot()
    {
        lock (_gate)
        {
            var rows = new List<BridgeRow>(_mapper.Outputs.Count);
            foreach (var binding in _mapper.Outputs)
            {
                var name = binding.Control.Name;
                double? simValue = _simValues.TryGetValue(name, out var s) ? s : null;
                int? panelValue = _sent.TryGetValue(name, out var p) ? p : null;
                rows.Add(new BridgeRow(name, binding.Controller, simValue, panelValue));
            }

            return rows;
        }
    }
}
