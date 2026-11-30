using SpeedSetControls.Core.Mapping;

namespace SpeedSetControls.Core.Tests;

public class CurveTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 500)]
    [InlineData(100, 1000)]
    [InlineData(12.5, 125)]
    public void Two_points_make_a_straight_line(double input, double expected)
    {
        var curve = Curve.Create((0, 0), (100, 1000));

        Assert.Equal(expected, curve.Evaluate(input), 6);
    }

    [Theory]
    [InlineData(-50, 0)]
    [InlineData(250, 1000)]
    public void Values_beyond_the_ends_are_held_flat(double input, double expected)
    {
        var curve = Curve.Create((0, 0), (100, 1000));

        Assert.Equal(expected, curve.Evaluate(input), 6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(20, 100)]    // exactly on a point
    [InlineData(10, 50)]     // first segment, slope 5
    [InlineData(60, 550)]    // second segment, slope 11.25
    [InlineData(100, 1000)]
    public void Extra_points_calibrate_a_non_linear_dial(double input, double expected)
    {
        var curve = Curve.Create((0, 0), (20, 100), (100, 1000));

        Assert.Equal(expected, curve.Evaluate(input), 6);
    }

    [Fact]
    public void Descending_outputs_are_allowed()
    {
        var curve = Curve.Create((0, 1), (1, 0));

        Assert.Equal(1, curve.Evaluate(0), 6);
        Assert.Equal(0.25, curve.Evaluate(0.75), 6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 60)]
    [InlineData(1000, 120)]
    [InlineData(2000, 120)]
    [InlineData(-5, 0)]
    public void Inverse_turns_a_panel_value_back_into_sim_units(double panelValue, double expected)
    {
        var curve = Curve.Create((0, 0), (120, 1000));

        Assert.Equal(expected, curve.InverseEvaluate(panelValue), 6);
    }

    [Fact]
    public void Inverse_handles_a_descending_curve_and_a_multi_point_curve()
    {
        Assert.Equal(0.75, Curve.Create((0, 1), (1, 0)).InverseEvaluate(0.25), 6);
        Assert.Equal(60, Curve.Create((0, 0), (20, 100), (100, 1000)).InverseEvaluate(550), 6);
    }

    [Fact]
    public void Inverse_of_the_handle_curve_finds_the_raw_reading_for_a_notch()
    {
        var curve = Curve.Create((0, -1), (1023, 1));

        Assert.Equal(0, curve.InverseEvaluate(-1), 6);
        Assert.Equal(1023, curve.InverseEvaluate(1), 6);
        Assert.Equal(511.5, curve.InverseEvaluate(0), 6);
    }

    [Fact]
    public void Nan_input_gives_the_first_output()
    {
        var curve = Curve.Create((0, 7), (1, 9));

        Assert.Equal(7, curve.Evaluate(double.NaN));
    }

    [Fact]
    public void Point_count_is_reported()
    {
        Assert.Equal(3, Curve.Create((0, 0), (1, 1), (2, 4)).PointCount);
    }

    public static IEnumerable<object[]> BadCurves() => new[]
    {
        new object[] { new List<double[]> { new[] { 0.0, 0.0 } } },                                // one point
        new object[] { new List<double[]> { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } } },            // duplicate 'from'
        new object[] { new List<double[]> { new[] { 5.0, 0.0 }, new[] { 1.0, 1.0 } } },            // descending 'from'
        new object[] { new List<double[]> { new[] { 0.0, 0.0 }, new[] { 1.0 } } },                 // not a pair
        new object[] { new List<double[]> { new[] { 0.0, 0.0 }, new[] { 1.0, 2.0, 3.0 } } },       // too long
        new object[] { new List<double[]> { new[] { 0.0, 0.0 }, new[] { double.NaN, 1.0 } } },     // not finite
    };

    [Theory]
    [MemberData(nameof(BadCurves))]
    public void Bad_curves_are_rejected_with_a_reason(List<double[]> pairs)
    {
        var ok = Curve.TryCreate(pairs, out var curve, out var error);

        Assert.False(ok);
        Assert.Null(curve);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Null_and_empty_curves_are_rejected()
    {
        Assert.False(Curve.TryCreate(null, out _, out var error1));
        Assert.False(string.IsNullOrEmpty(error1));

        Assert.False(Curve.TryCreate(new List<double[]>(), out _, out var error2));
        Assert.False(string.IsNullOrEmpty(error2));
    }
}
