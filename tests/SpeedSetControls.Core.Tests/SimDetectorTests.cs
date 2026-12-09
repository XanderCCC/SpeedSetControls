using SpeedSetControls.Core.Sim;

namespace SpeedSetControls.Core.Tests;

public class SimDetectorTests
{
    [Fact]
    public void Nothing_running_is_none() =>
        Assert.Equal(DetectedSim.None, SimDetector.Decide(false, new[] { "explorer", "chrome" }));

    [Theory]
    [InlineData("RailWorks64")]
    [InlineData("railworks")]
    [InlineData("RailWorks64.exe")]
    public void A_RailWorks_process_means_Classic(string process) =>
        Assert.Equal(DetectedSim.Classic, SimDetector.Decide(false, new[] { "explorer", process }));

    [Fact]
    public void The_TSW_API_answering_means_TSW() =>
        Assert.Equal(DetectedSim.TrainSimWorld, SimDetector.Decide(true, Array.Empty<string>()));

    [Fact]
    public void TSW_wins_if_both_look_alive() =>
        Assert.Equal(DetectedSim.TrainSimWorld, SimDetector.Decide(true, new[] { "RailWorks64" }));

    [Fact]
    public void Similar_names_do_not_count() =>
        Assert.Equal(DetectedSim.None, SimDetector.Decide(false, new[] { "RailWorksLauncher", "MyRailWorks64Helper" }));

    [Theory]
    [InlineData("http://127.0.0.1:31270", "127.0.0.1", 31270)]
    [InlineData("http://localhost:5000/", "localhost", 5000)]
    public void Addresses_are_split_into_host_and_port(string address, string host, int port) =>
        Assert.Equal((host, port), SimDetector.ParseAddress(address));

    [Fact]
    public void A_bad_address_gives_null() =>
        Assert.Null(SimDetector.ParseAddress("not an address"));
}
