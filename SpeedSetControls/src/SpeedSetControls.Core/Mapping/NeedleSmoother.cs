namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// Gives a gauge needle some weight: it chases the target at a limited speed, with one rate for rising (brake applying,
/// pressure building) and another for falling (brake releasing). No waver is added. The first value passes straight
/// through so the needle does not sweep up from zero when the sim connects.
/// </summary>
public sealed class NeedleSmoother
{
    private double? _position;
    private DateTimeOffset _last;

    /// <param name="applySeconds">Seconds for a full-scale rise. Zero or less = no limit.</param>
    /// <param name="releaseSeconds">Seconds for a full-scale fall. Zero or less = no limit.</param>
    /// <param name="fullScale">The span the seconds refer to (a gauge's 0..1000).</param>
    public NeedleSmoother(double applySeconds, double releaseSeconds, double fullScale = 1000)
    {
        ApplySeconds = applySeconds;
        ReleaseSeconds = releaseSeconds;
        FullScale = fullScale;
    }

    public double ApplySeconds { get; }

    public double ReleaseSeconds { get; }

    public double FullScale { get; }

    /// <summary>Moves the needle towards <paramref name="target"/> for the time since the last call and returns where it is now.</summary>
    public double Step(double target, DateTimeOffset now)
    {
        if (_position is not { } position)
        {
            _position = target;
            _last = now;
            return target;
        }

        var dt = Math.Max(0, (now - _last).TotalSeconds);
        _last = now;

        var seconds = target >= position ? ApplySeconds : ReleaseSeconds;
        if (seconds <= 0)
        {
            _position = target;
            return target;
        }

        var maxMove = FullScale / seconds * dt;
        var delta = target - position;
        position = Math.Abs(delta) <= maxMove ? target : position + Math.Sign(delta) * maxMove;
        _position = position;
        return position;
    }

    public void Reset() => _position = null;
}
