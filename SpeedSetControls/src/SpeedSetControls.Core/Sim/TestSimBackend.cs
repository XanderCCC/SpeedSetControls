using System.Diagnostics;

namespace SpeedSetControls.Core.Sim;

/// <summary>
/// Fake simulator for testing the desk with no game running. It is a small train: turn the master key, set the reverser
/// to forward or reverse, and move the power/brake handle (the controllers are the Armstrong Powerhouse 375 names
/// <c>MasterKey</c>, <c>VirtualReverser</c>, <c>ThrottleAndBrake</c>, <c>BrakeHold</c>, <c>EmergencyStop</c>, <c>SanderButton</c>).
/// Speed builds under power and falls away with drag, brake cylinder pressure rises and releases with the brake handle, the
/// main reservoir starts charged, drains as the brakes are used and refills when the compressor cuts in, and the line and AWS
/// lamps follow the key and reverser. Anything else you pass in is a plain stored value, so panel inputs can be written and read back.
/// </summary>
public sealed class TestSimBackend : ISimBackend
{
    private static readonly (string Name, double Min, double Max)[] Animated =
    {
        ("MySpeedometerMPH", 0, 100),
        ("SpeedSetNeedle", 0, 100),
        ("MyMainReservoirPressure", 0, 10),
        ("MyMainAirPressure", 0, 10),
        ("MyBrakeCylinderPressure", 0, 7),
        ("LineLight", 0, 1),
        ("AWS", 0, 1),
        ("DoorSoundLeft", -1, 1),
        ("DoorSoundRight", -1, 1),
    };

    private const double MetresPerSecondToMph = 2.23694;
    private const double MaxMph = 100;

    private readonly string[] _extra;
    private readonly List<SimController> _controllers = new();
    private readonly Dictionary<string, double> _stored = new(StringComparer.Ordinal);
    private readonly HashSet<string> _animatedNames = new(StringComparer.Ordinal);
    private readonly Stopwatch _stopwatch = new();
    private readonly Func<TimeSpan> _now;
    private bool _connected;

    // The little train.
    private TimeSpan _last;
    private double _speedMs;
    private double _brakeCylinder;
    private double _reservoir = 7.5;
    private bool _compressorOn;
    private bool _holdEngaged;
    private bool _holdWasDown;
    private readonly bool[] _doorOpen = new bool[2];
    private readonly double[] _doorSound = new double[2];
    private readonly TimeSpan[] _doorSoundUntil = new TimeSpan[2];

    /// <param name="extraControllers">Names of writable controllers to add (range -1..1), e.g. every controller used by the mapping.</param>
    /// <param name="clock">Time since connecting. Null = the real clock; tests pass their own.</param>
    public TestSimBackend(IEnumerable<string>? extraControllers = null, Func<TimeSpan>? clock = null)
    {
        _extra = extraControllers?.Distinct(StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();
        foreach (var a in Animated)
            _animatedNames.Add(a.Name);
        _now = clock ?? (() => _stopwatch.Elapsed);
    }

    public string Name => "Test sim";

    public bool IsConnected => _connected;

    public IReadOnlyList<SimController> Controllers => _controllers;

    public void Connect()
    {
        _controllers.Clear();
        _stored.Clear();

        var id = 0;
        foreach (var a in Animated)
            _controllers.Add(new SimController(a.Name, id++, a.Min, a.Max));

        foreach (var name in _extra)
        {
            if (_animatedNames.Contains(name))
                continue;
            _controllers.Add(new SimController(name, id++, -1, 1));
            _stored[name] = 0;
        }

        _speedMs = 0;
        _brakeCylinder = 0;
        _reservoir = 7.5; // the train is already charged when the sim loads
        _compressorOn = false;
        _holdEngaged = false;
        _holdWasDown = false;
        Array.Clear(_doorOpen);
        Array.Clear(_doorSound);
        _stopwatch.Restart();
        _last = _now();
        _connected = true;
    }

    public void Disconnect()
    {
        _connected = false;
        _controllers.Clear();
        _stored.Clear();
        _stopwatch.Stop();
    }

    private double Input(string name) => _stored.TryGetValue(name, out var v) ? v : 0;

    /// <summary>Moves the train on for the time since the last call.</summary>
    private void Advance()
    {
        var now = _now();
        var dt = Math.Clamp((now - _last).TotalSeconds, 0, 0.5);
        _last = now;
        if (dt <= 0)
            return;

        var key = Input("MasterKey") > 0.5;
        var reverser = (int)Math.Round(Input("VirtualReverser")); // 0 off, 1 forward, 2 neutral, 3 reverse
        var driving = key && (reverser == 1 || reverser == 3);
        var handle = Math.Clamp(Input("ThrottleAndBrake"), -1, 1);
        var emergency = Input("EmergencyStop") > 0.5 || (key && handle <= -1);
        var mph = _speedMs * MetresPerSecondToMph;

        // Brake hold (as recorded on the Armstrong 375, 3 Dec): it holds only while the button is pressed, and only if it
        // was pressed at 6 mph or less. It puts on 1.125 bar (the B1 level) and cuts power until it is let go.
        var holdDown = Input("BrakeHold") > 0.5;
        if (holdDown && !_holdWasDown)
            _holdEngaged = key && mph <= 6;
        if (!holdDown)
            _holdEngaged = false;
        _holdWasDown = holdDown;

        // Brake cylinder pressure: handle brake steps, emergency, hold, or nothing.
        double demandBar = 0;
        if (handle < 0)
            demandBar = -handle * 4.5;
        if (emergency)
            demandBar = 4.5;
        if (_holdEngaged)
            demandBar = Math.Max(demandBar, 1.125);
        if (!key && mph > 0.1)
            demandBar = Math.Max(demandBar, 0); // no key: nothing applies, the train just rolls down

        var before = _brakeCylinder;
        var rate = demandBar > _brakeCylinder ? 1.5 : 0.9; // bar per second, building and releasing
        _brakeCylinder = demandBar > _brakeCylinder
            ? Math.Min(demandBar, _brakeCylinder + rate * dt)
            : Math.Max(demandBar, _brakeCylinder - rate * dt);

        // Main reservoir: cylinders use air, a slow leak, the compressor refills between cut-in and cut-out.
        _reservoir -= Math.Max(0, _brakeCylinder - before) * 0.07 + 0.005 * dt;
        if (_compressorOn)
            _reservoir += 0.041 * dt;
        _reservoir = Math.Clamp(_reservoir, 0, 10);
        if (_compressorOn && _reservoir >= 7.8)
            _compressorOn = false;
        else if (!_compressorOn && _reservoir <= 7.2)
            _compressorOn = true;

        // Speed: tractive effort needs power, a driving setup and the brakes off; the brakes slow it, drag always does.
        var accel = 0.0;
        if (driving && handle > 0 && !_holdEngaged && _brakeCylinder < 0.3 && _reservoir > 5.0)
            accel = handle * 0.9 * Math.Max(0, 1 - mph / 125.0);

        var decel = _brakeCylinder * 0.25 + 0.01 + 0.00003 * _speedMs * _speedMs;
        if (_speedMs <= 0 && accel <= 0)
            decel = 0;

        _speedMs = Math.Clamp(_speedMs + (accel - decel) * dt, 0, MaxMph / MetresPerSecondToMph);
    }

    public bool TryRead(string controller, out double value)
    {
        value = 0;
        if (!_connected)
            return false;

        Advance();

        var key = Input("MasterKey") > 0.5;
        var reverser = (int)Math.Round(Input("VirtualReverser"));
        switch (controller)
        {
            case "MySpeedometerMPH":
                value = _speedMs * MetresPerSecondToMph;
                return true;
            case "SpeedSetNeedle":
                value = 60;
                return true;
            case "MyMainReservoirPressure":
            case "MyMainAirPressure":
                value = _reservoir;
                return true;
            case "MyBrakeCylinderPressure":
                value = _brakeCylinder;
                return true;
            case "DoorSoundLeft":
                value = DoorSound(0);
                return true;
            case "DoorSoundRight":
                value = DoorSound(1);
                return true;
            case "LineLight":
                value = key && reverser != 0 ? 1 : 0; // line supply available once the cab is set up
                return true;
            case "AWS":
                value = key && reverser != 0 ? 1 : 0; // the sunflower stays on after the self test, drops with the reverser off
                return true;
            default:
                return _stored.TryGetValue(controller, out value);
        }
    }

    public bool TryWrite(string controller, double value)
    {
        if (!_connected || !_stored.ContainsKey(controller))
            return false;

        _stored[controller] = value;
        DoorWrite(controller, value);
        return true;
    }

    private double DoorSound(int side) => _now() < _doorSoundUntil[side] ? _doorSound[side] : 0;

    /// <summary>A release opens a closed side (sound +1 for 4 s); a close press shuts an open one (sound -1 for 6 s).</summary>
    private void DoorWrite(string controller, double value)
    {
        if (value < 0.5)
            return;

        var side = controller.EndsWith("Left", StringComparison.Ordinal) ? 0 : controller.EndsWith("Right", StringComparison.Ordinal) ? 1 : -1;
        if (side < 0)
            return;

        if (controller.StartsWith("DoorRelease", StringComparison.Ordinal) && !_doorOpen[side])
        {
            _doorOpen[side] = true;
            _doorSound[side] = 1;
            _doorSoundUntil[side] = _now() + TimeSpan.FromSeconds(4);
        }
        else if (controller.StartsWith("DOODoorClose", StringComparison.Ordinal) && _doorOpen[side])
        {
            _doorOpen[side] = false;
            _doorSound[side] = -1;
            _doorSoundUntil[side] = _now() + TimeSpan.FromSeconds(6);
        }
    }

    public void Dispose() => Disconnect();
}
