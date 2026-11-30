using System.Diagnostics;

namespace SpeedSetControls.Core.Sim;

/// <summary>
/// Fake simulator for testing the desk with no game running.
/// Speed, pressures and lamps move on their own (read-only); any extra controller names you pass in
/// are plain stored values, so panel inputs can be written and read back.
/// </summary>
public sealed class TestSimBackend : ISimBackend
{
    private static readonly (string Name, double Min, double Max)[] Animated =
    {
        ("MySpeedometerMPH", 0, 100),
        ("SpeedSetNeedle", 0, 100),
        ("MyMainReservoirPressure", 0, 10),
        ("MyBrakeCylinderPressure", 0, 5),
        ("LineLight", 0, 1),
        ("AWS", 0, 1),
    };

    private readonly string[] _extra;
    private readonly List<SimController> _controllers = new();
    private readonly Dictionary<string, double> _stored = new(StringComparer.Ordinal);
    private readonly HashSet<string> _animatedNames = new(StringComparer.Ordinal);
    private readonly Stopwatch _clock = new();
    private bool _connected;

    /// <param name="extraControllers">Names of writable controllers to add (range -1..1), e.g. every controller used by the mapping.</param>
    public TestSimBackend(IEnumerable<string>? extraControllers = null)
    {
        _extra = extraControllers?.Distinct(StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();
        foreach (var a in Animated)
            _animatedNames.Add(a.Name);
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

        _clock.Restart();
        _connected = true;
    }

    public void Disconnect()
    {
        _connected = false;
        _controllers.Clear();
        _stored.Clear();
        _clock.Stop();
    }

    public bool TryRead(string controller, out double value)
    {
        value = 0;
        if (!_connected)
            return false;

        var t = _clock.Elapsed.TotalSeconds;
        switch (controller)
        {
            case "MySpeedometerMPH":
                value = 50 - 50 * Math.Cos(t * 0.35); // 0..100 mph, starts at 0
                return true;
            case "SpeedSetNeedle":
                value = 60;
                return true;
            case "MyMainReservoirPressure":
                value = 9 + 0.8 * Math.Sin(t * 0.7); // 8.2..9.8 bar
                return true;
            case "MyBrakeCylinderPressure":
                value = Math.Max(0, 3.5 * Math.Sin(t * 0.5)); // 0..3.5 bar
                return true;
            case "LineLight":
                value = (int)t % 2 == 0 ? 1 : 0; // flashes every second
                return true;
            case "AWS":
                value = (int)(t / 3) % 2 == 0 ? 1 : 0; // flips every 3 s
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
        return true;
    }

    public void Dispose() => Disconnect();
}
