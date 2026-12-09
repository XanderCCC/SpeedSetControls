using System.Diagnostics.CodeAnalysis;

namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// Piecewise-linear scaling: a list of [from, to] points, evaluated by linear interpolation and
/// held flat beyond the first and last point. Two points make a straight line; extra points let you
/// calibrate a dial that isn't linear, or a handle with detents, without touching code.
/// </summary>
public sealed class Curve
{
    private readonly double[] _x;
    private readonly double[] _y;

    private Curve(double[] x, double[] y)
    {
        _x = x;
        _y = y;
    }

    public int PointCount => _x.Length;

    /// <summary>Builds a curve from [from, to] pairs. The "from" values must strictly increase.</summary>
    public static bool TryCreate(
        IReadOnlyList<double[]>? pairs,
        [NotNullWhen(true)] out Curve? curve,
        [NotNullWhen(false)] out string? error)
    {
        curve = null;

        if (pairs is null || pairs.Count < 2)
        {
            error = "a curve needs at least 2 points";
            return false;
        }

        var x = new double[pairs.Count];
        var y = new double[pairs.Count];

        for (var i = 0; i < pairs.Count; i++)
        {
            var pair = pairs[i];
            if (pair is null || pair.Length != 2)
            {
                error = $"point {i + 1} must be a [from, to] pair";
                return false;
            }

            if (!double.IsFinite(pair[0]) || !double.IsFinite(pair[1]))
            {
                error = $"point {i + 1} has a value that is not a finite number";
                return false;
            }

            if (i > 0 && pair[0] <= x[i - 1])
            {
                error = $"point {i + 1}: 'from' values must increase ({pair[0]} follows {x[i - 1]})";
                return false;
            }

            x[i] = pair[0];
            y[i] = pair[1];
        }

        curve = new Curve(x, y);
        error = null;
        return true;
    }

    /// <summary>Convenience for code and tests; throws <see cref="ArgumentException"/> on bad input.</summary>
    public static Curve Create(params (double From, double To)[] points)
    {
        var pairs = points.Select(p => new[] { p.From, p.To }).ToList();
        if (!TryCreate(pairs, out var curve, out var error))
            throw new ArgumentException(error, nameof(points));
        return curve;
    }

    /// <summary>
    /// The input that produces <paramref name="y"/>: the reverse of <see cref="Evaluate"/>, for showing a panel value
    /// in sim units or finding the raw reading for a sim value. Meant for curves that only go one way; if the curve
    /// goes up and down, the first matching segment wins. A value outside the curve's output range gives the nearest end.
    /// </summary>
    public double InverseEvaluate(double y)
    {
        if (double.IsNaN(y))
            return _x[0];

        for (var i = 0; i < _x.Length - 1; i++)
        {
            var y0 = _y[i];
            var y1 = _y[i + 1];
            if (y < Math.Min(y0, y1) || y > Math.Max(y0, y1))
                continue;
            if (y0 == y1)
                return _x[i];
            return _x[i] + (y - y0) / (y1 - y0) * (_x[i + 1] - _x[i]);
        }

        // Outside every segment: use whichever end is closer in output terms.
        return Math.Abs(y - _y[0]) <= Math.Abs(y - _y[^1]) ? _x[0] : _x[^1];
    }

    public double Evaluate(double x)
    {
        if (double.IsNaN(x) || x <= _x[0])
            return _y[0];
        if (x >= _x[^1])
            return _y[^1];

        var index = Array.BinarySearch(_x, x);
        if (index >= 0)
            return _y[index];

        var hi = ~index; // first point whose 'from' is above x
        var lo = hi - 1;
        var t = (x - _x[lo]) / (_x[hi] - _x[lo]);
        return _y[lo] + t * (_y[hi] - _y[lo]);
    }
}
