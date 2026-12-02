namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// A stand-in main reservoir for sims that do not report one (the TSW 375/3 reads nothing useful). Pressure builds from
/// empty at a compressor rate up to the cut-out, the compressor then rests until the pressure has fallen to the cut-in,
/// and brake cylinder use drains the reservoir a little. Values are in bar.
/// </summary>
public sealed class MainReservoirModel
{
    public const double CutIn = 8.0;
    public const double CutOut = 9.5;

    private DateTimeOffset? _last;
    private bool _compressorOn;

    /// <summary>Pressure assumed when the sim loads: the train is already charged.</summary>
    public const double StartBar = 9.0;

    public MainReservoirModel() => Reset();

    /// <summary>Current pressure in bar.</summary>
    public double Bar { get; private set; }

    /// <summary>Seconds the compressor needs to build from empty to the cut-out.</summary>
    public double BuildSeconds { get; set; } = 90;

    /// <summary>True while the model compressor is running.</summary>
    public bool CompressorOn => _compressorOn;

    public void Reset()
    {
        _last = null;
        Bar = StartBar;
        _compressorOn = false; // charged: it runs again once the pressure has fallen to the cut-in
    }

    /// <param name="brakeCylinderBar">Current brake cylinder pressure, 0..7 bar. Applying the brakes uses air.</param>
    public double Step(DateTimeOffset now, double brakeCylinderBar)
    {
        var dt = _last is { } last ? Math.Max(0, (now - last).TotalSeconds) : 0;
        _last = now;

        if (_compressorOn)
            Bar += CutOut / Math.Max(1, BuildSeconds) * dt;

        // Air used to charge the brake cylinders: a steady small drain that scales with how hard the brakes are on.
        Bar -= 0.02 * Math.Clamp(brakeCylinderBar, 0, 7) * dt;
        // And a very slow leak, as every real train has.
        Bar -= 0.002 * dt;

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

    /// <summary>Waver size as per-mille of full scale (default 4 = about 0.5 mph on a 120 mph dial).</summary>
    public double WaverAmount { get; set; } = 4;

    /// <summary>Junction kick size as per-mille of full scale (default 14 = under 2 mph).</summary>
    public double KickAmount { get; set; } = 14;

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
        var wave = WaverAmount * (0.6 * Math.Sin(t * 2.1) + 0.4 * Math.Sin(t * 5.3 + 1.0));

        if (now >= _nextKick)
        {
            _kickAt = now;
            _kickSize = (_random.NextDouble() < 0.5 ? -1 : 1) * KickAmount * (0.5 + _random.NextDouble() * 0.5);
            _nextKick = now + TimeSpan.FromSeconds(3 + _random.NextDouble() * 9);
        }

        var age = (now - _kickAt).TotalSeconds;
        var kick = age < 0.8 ? _kickSize * Math.Exp(-age * 5) * Math.Cos(age * 18) : 0;
        return Math.Clamp(perMille + wave + kick, 0, 1000);
    }
}
