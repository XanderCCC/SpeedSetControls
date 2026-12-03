namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// Eases a set of panel outputs (needles and lamps) from where they are down to zero, for a smooth finish when the sim is
/// disconnected instead of everything snapping off. Pure: call <see cref="Step"/> on a timer until it returns true.
/// </summary>
public sealed class OutputFade
{
    private readonly Dictionary<string, int> _start;
    private readonly TimeSpan _duration;
    private readonly Func<DateTimeOffset> _clock;
    private readonly DateTimeOffset _began;

    public OutputFade(IReadOnlyDictionary<string, int> start, TimeSpan duration, Func<DateTimeOffset>? clock = null)
    {
        _start = start.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => p.Value);
        _duration = duration;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _began = _clock();
    }

    /// <summary>Nothing was on, so there is nothing to ease.</summary>
    public bool IsEmpty => _start.Count == 0;

    /// <summary>Sends each output's current step. Returns true once everything has reached zero (the last step sends zeros).</summary>
    public bool Step(Action<string, int> set)
    {
        var t = _duration <= TimeSpan.Zero ? 1.0 : Math.Clamp((_clock() - _began) / _duration, 0.0, 1.0);
        var remaining = 1.0 - t * t * (3 - 2 * t); // smoothstep: gentle at both ends

        foreach (var (name, value) in _start)
            set(name, t >= 1.0 ? 0 : (int)Math.Round(value * remaining, MidpointRounding.AwayFromZero));

        return t >= 1.0;
    }
}
