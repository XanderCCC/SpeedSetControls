using SpeedSetControls.Core.Mapping;

namespace SpeedSetControls.Core.Tests;

public class SwitchableOutputTests
{
    private sealed class Recorder : IPanelOutput
    {
        public List<(string Control, int Value)> Calls { get; } = new();

        public void SetOutput(string control, int value) => Calls.Add((control, value));
    }

    [Fact]
    public void Discards_outputs_until_a_target_is_set()
    {
        var output = new SwitchableOutput();
        var target = new Recorder();

        output.SetOutput("LAMP_LINE", 255);
        output.Target = target;
        output.SetOutput("LAMP_LINE", 128);

        Assert.Equal(("LAMP_LINE", 128), Assert.Single(target.Calls));
    }

    [Fact]
    public void Stops_forwarding_when_the_target_is_cleared()
    {
        var output = new SwitchableOutput();
        var target = new Recorder();
        output.Target = target;
        output.SetOutput("GAUGE_MR", 500);

        output.Target = null;
        output.SetOutput("GAUGE_MR", 0);

        Assert.Single(target.Calls);
    }
}
