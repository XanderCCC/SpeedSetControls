namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// A stand-in main reservoir for sims that do not report one (the TSW 375/3 reads nothing useful). Pressure builds from
/// empty at a compressor rate up to the cut-out, the compressor then rests until the pressure has fallen to the cut-in,
/// and brake cylinder use drains the reservoir a little. Values are in bar.
/// </summary>
public sealed class MainReservoirModel
{
    public const double CutIn = 7.2;
    public const double CutOut = 7.8;

    private DateTimeOffset? _last;
    private bool _compressorOn;
    private double _lastBc;

    /// <summary>Compressor rate, bar per second (about 0.041 on the Armstrong 375 in the 2 Dec recording).</summary>
    public const double CompressorRate = 0.041;

    /// <summary>Slow leak, bar per second (0.005 in the recording).</summary>
    public const double LeakRate = 0.005;

    /// <summary>Air used per bar of brake cylinder rise (the recording shows roughly 0.06 to 0.09).</summary>
    public const double UsePerBcBar = 0.07;

    /// <summary>Pressure assumed when the sim loads: the train is already charged.</summary>
    public const double StartBar = 7.5;

    public MainReservoirModel() => Reset();

    /// <summary>Current pressure in bar.</summary>
    public double Bar { get; private set; }

    /// <summary>True while the model compressor is running.</summary>
    public bool CompressorOn => _compressorOn;

    public void Reset()
    {
        _last = null;
        Bar = StartBar;
        _lastBc = 0;
        _compressorOn = false; // charged: it runs again once the pressure has fallen to the cut-in
    }

    /// <param name="brakeCylinderBar">Current brake cylinder pressure, 0..7 bar. Applying the brakes uses air.</param>
    public double Step(DateTimeOffset now, double brakeCylinderBar)
    {
        var dt = _last is { } last ? Math.Max(0, (now - last).TotalSeconds) : 0;
        _last = now;

        if (_compressorOn)
            Bar += CompressorRate * dt;

        // Air used to charge the brake cylinders: only while the cylinder pressure is rising.
        var bc = Math.Clamp(brakeCylinderBar, 0, 7);
        Bar -= UsePerBcBar * Math.Max(0, bc - _lastBc);
        _lastBc = bc;
        Bar -= LeakRate * dt;

        Bar = Math.Clamp(Bar, 0, CutOut);
        if (_compressorOn && Bar >= CutOut)
            _compressorOn = false;
        else if (!_compressorOn && Bar <= CutIn)
            _compressorOn = true;

        return Bar;
    }
}

/// <summary>
/// Makes the speedometer needle a little alive: a faint slow waver while moving, and now and then a short kick like the
/// jolt of a rail joint or junction that settles again. Nothing is added when the train is stopped.
/// </summary>
public sealed class SpeedoWaver
{
    private readonly Random _random;
    private DateTimeOffset? _start;
    private DateTimeOffset _nextKick = DateTimeOffset.MinValue;
    private DateTimeOffset _kickAt = DateTimeOffset.MinValue;
    private double _kickSize;

    public SpeedoWaver(Random? random = null) => _random = random ?? new Random();

    /// <summary>Waver size as per-mille of full scale (default 1.5 = about 0.2 mph on a 120 mph dial).</summary>
    public double WaverAmount { get; set; } = 1.5;

    /// <summary>Junction kick size as per-mille of full scale (default 5 = under 1 mph).</summary>
    public double KickAmount { get; set; } = 5;

    /// <summary>Per-mille speed below which nothing is added.</summary>
    public double MovingThreshold { get; set; } = 25;

    public double Apply(double perMille, DateTimeOffset now)
    {
        if (perMille < MovingThreshold)
        {
            _kickSize = 0;
            return perMille;
        }

        _start ??= now;
        var t = (now - _start.Value).TotalSeconds;
        var wave = WaverAmount * (0.6 * Math.Sin(t * 1.3) + 0.4 * Math.Sin(t * 2.9 + 1.0));

        if (now >= _nextKick)
        {
            _kickAt = now;
            _kickSize = (_random.NextDouble() < 0.5 ? -1 : 1) * KickAmount * (0.5 + _random.NextDouble() * 0.5);
            _nextKick = now + TimeSpan.FromSeconds(8 + _random.NextDouble() * 17);
        }

        var age = (now - _kickAt).TotalSeconds;
        var kick = age < 0.8 ? _kickSize * Math.Exp(-age * 5) * Math.Cos(age * 9) : 0;
        return Math.Clamp(perMille + wave + kick, 0, 1000);
    }
}

/// <summary>
/// Works out whether the doors are closed and locked (the blue interlock lamp) from the Armstrong sim's door sounds, because
/// the sim has no usable interlock signal: <c>DoorInterlockLight</c> never moved in a recording with the doors opened and closed.
/// What does move is <c>DoorSoundLeft</c> and <c>DoorSoundRight</c>: +1 while a side is opening, -1 while it closes, 0 at rest.
/// A side is open from the moment it starts opening until its closing sound has finished.
/// </summary>
public sealed class DoorInterlockModel
{
    private enum Side { Closed, Open, Closing }

    private Side _left = Side.Closed;
    private Side _right = Side.Closed;

    /// <summary>True when every side that has been seen is closed and locked.</summary>
    public bool AllClosed => _left == Side.Closed && _right == Side.Closed;

    /// <summary>The left (driver's) side is open or still closing.</summary>
    public bool LeftOpen => _left != Side.Closed;

    /// <summary>The right (second man's) side is open or still closing.</summary>
    public bool RightOpen => _right != Side.Closed;

    public void Reset()
    {
        _left = Side.Closed;
        _right = Side.Closed;
    }

    public void Step(double? leftSound, double? rightSound)
    {
        if (leftSound is { } l)
            _left = Next(_left, l);
        if (rightSound is { } r)
            _right = Next(_right, r);
    }

    private static Side Next(Side state, double sound)
    {
        if (sound > 0.5)
            return Side.Open;
        if (sound < -0.5)
            return Side.Closing;
        return state == Side.Closing ? Side.Closed : state;
    }
}
