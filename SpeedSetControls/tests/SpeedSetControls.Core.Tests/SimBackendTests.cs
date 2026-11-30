using SpeedSetControls.Core.Sim;
using SpeedSetControls.Core.Sim.RailDriver;

namespace SpeedSetControls.Core.Tests;

public class TestSimBackendTests
{
    [Fact]
    public void Nothing_works_before_connect()
    {
        using var sim = new TestSimBackend(new[] { "MasterKey" });

        Assert.False(sim.IsConnected);
        Assert.Empty(sim.Controllers);
        Assert.False(sim.TryRead("MySpeedometerMPH", out _));
        Assert.False(sim.TryWrite("MasterKey", 1));
    }

    [Fact]
    public void Animated_controllers_stay_inside_their_ranges()
    {
        using var sim = new TestSimBackend();
        sim.Connect();

        Assert.True(sim.IsConnected);
        foreach (var name in new[] { "MySpeedometerMPH", "SpeedSetNeedle", "MyMainReservoirPressure", "MyBrakeCylinderPressure", "LineLight", "AWS" })
        {
            var info = sim.Controllers.Single(c => c.Name == name);
            Assert.True(sim.TryRead(name, out var value), name);
            Assert.InRange(value, info.Min, info.Max);
        }
    }

    [Fact]
    public void Extra_controllers_can_be_written_and_read_back()
    {
        using var sim = new TestSimBackend(new[] { "MasterKey", "MasterKey", "ThrottleAndBrake" });
        sim.Connect();

        Assert.Equal(1, sim.Controllers.Count(c => c.Name == "MasterKey"));
        Assert.True(sim.TryWrite("MasterKey", 1));
        Assert.True(sim.TryRead("MasterKey", out var value));
        Assert.Equal(1, value);
    }

    [Fact]
    public void Animated_controllers_are_read_only_and_unknown_names_fail()
    {
        using var sim = new TestSimBackend(new[] { "MySpeedometerMPH" });
        sim.Connect();

        Assert.False(sim.TryWrite("MySpeedometerMPH", 50));
        Assert.False(sim.TryWrite("Nope", 1));
        Assert.False(sim.TryRead("Nope", out _));
        Assert.Equal(1, sim.Controllers.Count(c => c.Name == "MySpeedometerMPH"));
    }

    [Fact]
    public void Disconnect_clears_state()
    {
        var sim = new TestSimBackend(new[] { "MasterKey" });
        sim.Connect();

        sim.Disconnect();

        Assert.False(sim.IsConnected);
        Assert.Empty(sim.Controllers);
        Assert.False(sim.TryRead("MasterKey", out _));
    }
}

public class RailDriverBackendTests
{
    private static string DumpPath => Path.Combine(AppContext.BaseDirectory, "TestData", "ap-class375-controllers.txt");

    [Fact]
    public void Controller_list_is_split_on_double_colons()
    {
        var names = RailDriverBackend.ParseControllerList("Regulator::Reverser::MasterKey");

        Assert.Equal(new[] { "Regulator", "Reverser", "MasterKey" }, names.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_controller_list_gives_no_names(string? raw)
    {
        Assert.Empty(RailDriverBackend.ParseControllerList(raw));
    }

    [Fact]
    public void Trailing_delimiters_and_whitespace_are_dropped()
    {
        var names = RailDriverBackend.ParseControllerList(" Regulator :: Reverser ::\r\n");

        Assert.Equal(new[] { "Regulator", "Reverser" }, names.ToArray());
    }

    [Fact]
    public void Empty_names_in_the_middle_keep_ids_aligned()
    {
        var names = RailDriverBackend.ParseControllerList("A::::C");

        Assert.Equal(new[] { "A", "", "C" }, names.ToArray());

        var map = RailDriverBackend.BuildIdMap(names);
        Assert.Equal(0, map["A"]);
        Assert.Equal(2, map["C"]);
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void Duplicate_names_keep_the_first_id()
    {
        var map = RailDriverBackend.BuildIdMap(new[] { "HandBrake", "Other", "HandBrake" });

        Assert.Equal(0, map["HandBrake"]);
        Assert.Equal(1, map["Other"]);
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void The_real_class_375_list_parses_with_ids_in_order()
    {
        var dumpNames = File.ReadAllLines(DumpPath)
            .Where(line => line.Contains(':'))
            .Select(line => line[..line.IndexOf(':')].Trim())
            .ToList();
        var raw = string.Join("::", dumpNames);

        var names = RailDriverBackend.ParseControllerList(raw);
        var map = RailDriverBackend.BuildIdMap(names);

        Assert.Equal(dumpNames.Count, names.Count);
        Assert.Equal(dumpNames.Distinct().Count(), map.Count);   // HandBrake appears twice in the dump
        Assert.Equal(dumpNames.IndexOf("MasterKey"), map["MasterKey"]);
        Assert.Equal(dumpNames.IndexOf("MySpeedometerMPH"), map["MySpeedometerMPH"]);
        Assert.Equal(dumpNames.IndexOf("HandBrake"), map["HandBrake"]);
    }

    [Fact]
    public void Not_connected_backend_refuses_reads_and_writes()
    {
        using var backend = new RailDriverBackend(@"C:\does\not\exist");

        Assert.False(backend.IsConnected);
        Assert.Empty(backend.Controllers);
        Assert.False(backend.TryRead("MasterKey", out _));
        Assert.False(backend.TryWrite("MasterKey", 1));
    }

    [Fact]
    public void Connect_with_a_missing_dll_explains_where_it_looked()
    {
        using var backend = new RailDriverBackend(Path.Combine(AppContext.BaseDirectory, "no-such-folder", "raildriver64.dll"));

        var ex = Assert.Throws<SimBackendException>(backend.Connect);

        Assert.Contains("raildriver64.dll", ex.Message);
        Assert.Contains("no-such-folder", ex.Message);
        Assert.Contains("railDriverDllPath", ex.Message);
        Assert.False(backend.IsConnected);
    }
}
