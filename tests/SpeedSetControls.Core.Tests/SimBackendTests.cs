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

public class TestSimTrainTests
{
    private static readonly string[] Names =
        { "MasterKey", "VirtualReverser", "ThrottleAndBrake", "BrakeHold", "EmergencyStop", "DoorReleaseRight", "DOODoorCloseRight" };

    private sealed class Rig
    {
        private TimeSpan _t;
        public TestSimBackend Sim { get; }

        public Rig()
        {
            Sim = new TestSimBackend(Names, () => _t);
            Sim.Connect();
        }

        public void Run(double seconds)
        {
            for (var i = 0; i < seconds * 10; i++)
            {
                _t += TimeSpan.FromMilliseconds(100);
                Sim.TryRead("MySpeedometerMPH", out _);
            }
        }

        public double Read(string name)
        {
            Sim.TryRead(name, out var v);
            return v;
        }

        public void Set(string name, double v) => Sim.TryWrite(name, v);

        public void SetUp(double handle)
        {
            Set("MasterKey", 1);
            Set("VirtualReverser", 1);
            Set("ThrottleAndBrake", handle);
        }
    }

    [Fact]
    public void A_parked_train_with_the_key_out_stays_still_with_lamps_off_and_the_reservoir_charged()
    {
        var r = new Rig();
        r.Run(30);
        Assert.Equal(0, r.Read("MySpeedometerMPH"));
        Assert.Equal(0, r.Read("LineLight"));
        Assert.Equal(0, r.Read("AWS"));
        Assert.InRange(r.Read("MyMainReservoirPressure"), 7.2, 7.8);
    }

    [Fact]
    public void Power_builds_speed_and_coasting_loses_it_slowly()
    {
        var r = new Rig();
        r.SetUp(1);
        r.Run(20);
        var fast = r.Read("MySpeedometerMPH");
        Assert.InRange(fast, 20, 100);
        Assert.Equal(1, r.Read("LineLight"));

        r.Set("ThrottleAndBrake", 0);
        r.Run(10);
        var coasting = r.Read("MySpeedometerMPH");
        Assert.InRange(coasting, fast * 0.7, fast);
    }

    [Fact]
    public void Braking_raises_cylinder_pressure_stops_the_train_and_uses_air()
    {
        var r = new Rig();
        r.SetUp(1);
        r.Run(25);
        var airBefore = r.Read("MyMainReservoirPressure");

        r.Set("ThrottleAndBrake", -0.75); // B3
        r.Run(4);
        Assert.InRange(r.Read("MyBrakeCylinderPressure"), 2.5, 4);
        Assert.True(r.Read("MyMainReservoirPressure") < airBefore + 0.2);

        r.Run(60);
        Assert.Equal(0, r.Read("MySpeedometerMPH"));

        r.Set("ThrottleAndBrake", 0);
        r.Run(10);
        Assert.Equal(0, r.Read("MyBrakeCylinderPressure"), 3);
    }

    [Fact]
    public void Power_does_nothing_without_the_key_or_with_the_reverser_off()
    {
        var r = new Rig();
        r.Set("ThrottleAndBrake", 1);
        r.Run(10);
        Assert.Equal(0, r.Read("MySpeedometerMPH"));

        r.Set("MasterKey", 1);
        r.Run(10);
        Assert.Equal(0, r.Read("MySpeedometerMPH")); // reverser still off
        Assert.Equal(0, r.Read("AWS"));

        r.Set("VirtualReverser", 1);
        r.Run(5);
        Assert.True(r.Read("MySpeedometerMPH") > 0); // key, reverser and power: now it moves
    }

    [Fact]
    public void Brake_hold_holds_while_pressed_at_low_speed_and_cuts_power_until_it_is_let_go()
    {
        var r = new Rig();
        r.SetUp(0);
        r.Set("BrakeHold", 1);
        r.Run(3);
        Assert.InRange(r.Read("MyBrakeCylinderPressure"), 1.0, 1.25); // the B1 level

        r.Set("ThrottleAndBrake", 0.5);
        r.Run(5);
        Assert.Equal(0, r.Read("MySpeedometerMPH")); // power is cut while it is held

        r.Set("BrakeHold", 0);
        r.Run(5);
        Assert.True(r.Read("MySpeedometerMPH") > 1);
        Assert.Equal(0, r.Read("MyBrakeCylinderPressure"), 2);
    }

    [Fact]
    public void Brake_hold_is_ignored_when_pressed_above_six_mph()
    {
        var r = new Rig();
        r.SetUp(1);
        r.Run(15);
        Assert.True(r.Read("MySpeedometerMPH") > 8);

        r.Set("BrakeHold", 1);
        r.Run(3);
        Assert.True(r.Read("MyBrakeCylinderPressure") < 0.1);
        Assert.True(r.Read("MySpeedometerMPH") > 8);
    }

    [Fact]
    public void Door_sounds_play_while_a_side_opens_and_closes()
    {
        var r = new Rig();
        Assert.Equal(0, r.Read("DoorSoundRight"));

        r.Set("DoorReleaseRight", 1);
        Assert.Equal(1, r.Read("DoorSoundRight"));
        r.Set("DoorReleaseRight", 0);
        r.Run(5);
        Assert.Equal(0, r.Read("DoorSoundRight"));

        r.Set("DOODoorCloseRight", 1);
        Assert.Equal(-1, r.Read("DoorSoundRight"));
        r.Set("DOODoorCloseRight", 0);
        r.Run(7);
        Assert.Equal(0, r.Read("DoorSoundRight"));
    }

    [Fact]
    public void The_compressor_keeps_the_reservoir_up_through_heavy_braking_and_it_settles_between_cut_in_and_cut_out()
    {
        var r = new Rig();
        r.SetUp(0);
        var lowest = 99.0;
        for (var i = 0; i < 12; i++)
        {
            r.Set("ThrottleAndBrake", -0.75);
            r.Run(4);
            lowest = Math.Min(lowest, r.Read("MyMainReservoirPressure"));
            r.Set("ThrottleAndBrake", 0);
            r.Run(4);
        }

        Assert.True(lowest > 7.0, $"reservoir fell to {lowest}"); // the compressor keeps up with repeated applications

        r.Run(120);
        Assert.InRange(r.Read("MyMainReservoirPressure"), 7.1, 7.9); // then it leaks down and cycles around 7.5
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
