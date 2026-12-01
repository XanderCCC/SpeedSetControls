using SpeedSetControls.Core.Mapping;

namespace SpeedSetControls.Core.Tests;

public class NeedleSmootherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_value_passes_straight_through()
    {
        var smoother = new NeedleSmoother(4, 4);
        Assert.Equal(700, smoother.Step(700, T0));
    }

    [Fact]
    public void Rises_at_the_apply_rate()
    {
        var smoother = new NeedleSmoother(4, 8); // 250 per second up
        smoother.Step(0, T0);
        Assert.Equal(250, smoother.Step(1000, T0.AddSeconds(1)), 3);
        Assert.Equal(500, smoother.Step(1000, T0.AddSeconds(2)), 3);
    }

    [Fact]
    public void Falls_at_the_release_rate()
    {
        var smoother = new NeedleSmoother(4, 8); // 125 per second down
        smoother.Step(1000, T0);
        Assert.Equal(875, smoother.Step(0, T0.AddSeconds(1)), 3);
    }

    [Fact]
    public void Does_not_overshoot_the_target()
    {
        var smoother = new NeedleSmoother(1, 1);
        smoother.Step(0, T0);
        Assert.Equal(100, smoother.Step(100, T0.AddSeconds(5)));
    }

    [Fact]
    public void Zero_seconds_means_no_limit()
    {
        var smoother = new NeedleSmoother(0, 0);
        smoother.Step(0, T0);
        Assert.Equal(900, smoother.Step(900, T0.AddMilliseconds(10)));
        Assert.Equal(0, smoother.Step(0, T0.AddMilliseconds(20)));
    }

    [Fact]
    public void Reset_makes_the_next_value_pass_straight_through()
    {
        var smoother = new NeedleSmoother(10, 10);
        smoother.Step(0, T0);
        smoother.Reset();
        Assert.Equal(800, smoother.Step(800, T0.AddMilliseconds(10)));
    }
}
