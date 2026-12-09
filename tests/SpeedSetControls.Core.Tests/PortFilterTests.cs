using SpeedSetControls.Core.Connection;

namespace SpeedSetControls.Core.Tests;

public class PortFilterTests
{
    [Fact]
    public void Empty_lists_allow_every_port()
    {
        Assert.True(PortFilter.Allows("COM3", "", ""));
        Assert.True(PortFilter.Allows("COM3", null, null));
    }

    [Fact]
    public void Allow_list_limits_ports_ignoring_case_and_separator()
    {
        Assert.True(PortFilter.Allows("COM4", "com3, COM4;COM5 COM6", ""));
        Assert.False(PortFilter.Allows("COM7", "com3, COM4;COM5 COM6", ""));
    }

    [Fact]
    public void Ignore_list_wins_over_the_allow_list()
    {
        Assert.False(PortFilter.Allows("COM3", "COM3, COM4", "com3"));
        Assert.True(PortFilter.Allows("COM4", "COM3, COM4", "com3"));
    }

    [Fact]
    public void Ignore_list_alone_blocks_only_those_ports()
    {
        Assert.False(PortFilter.Allows("COM1", "", "COM1"));
        Assert.True(PortFilter.Allows("COM2", "", "COM1"));
    }
}
