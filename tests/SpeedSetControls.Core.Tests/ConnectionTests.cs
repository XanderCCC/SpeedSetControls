using SpeedSetControls.Core.Connection;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Emulation;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Tests;

public class ConnectionTests
{
    private static readonly PanelCatalogue Catalogue = PanelCatalogue.LoadDefault();

    private sealed class FakeClock
    {
        public DateTimeOffset Now { get; private set; } = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        public DateTimeOffset Get() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    /// <summary>A link wired to a bare device end that the test drives by hand (no emulator).</summary>
    private sealed class ManualRig
    {
        public FakeClock Clock { get; } = new();
        public InMemoryTransport Device { get; }
        public ModuleLink Link { get; }
        public List<string> FromHost { get; } = new();
        public List<string> Diagnostics { get; } = new();
        public List<string> Ended { get; } = new();
        public List<InputMessage> Inputs { get; } = new();

        public ManualRig()
        {
            var (host, device) = InMemoryTransport.CreatePair("test");
            Device = device;
            device.LineReceived += FromHost.Add;
            device.Open();

            Link = new ModuleLink(host, Catalogue, null, Clock.Get);
            Link.Diagnostic += (_, text) => Diagnostics.Add(text);
            Link.Ended += (_, reason) => Ended.Add(reason);
            Link.InputReceived += (_, input) => Inputs.Add(input);
        }
    }

    // ───────────── ModuleLink ─────────────

    [Fact]
    public void Handshake_with_an_emulated_module_goes_online_and_syncs_every_input()
    {
        var clock = new FakeClock();
        var (host, device) = InMemoryTransport.CreatePair("left");
        var module = new EmulatedModule(ModuleId.Left, Catalogue, device, clock.Get);
        module.Start(runWatchdog: false);

        var link = new ModuleLink(host, Catalogue, null, clock.Get);
        var inputs = new List<InputMessage>();
        link.InputReceived += (_, input) => inputs.Add(input);

        Assert.True(link.Start());

        Assert.Equal(LinkState.Online, link.State);
        Assert.Equal(ModuleId.Left, link.Module);
        Assert.Equal(EmulatedModule.FirmwareVersion, link.Firmware);
        Assert.Equal(Catalogue.ForModule(ModuleId.Left).Count(c => c.IsInput), inputs.Count);
    }

    [Fact]
    public void Later_input_changes_arrive_as_input_messages()
    {
        var clock = new FakeClock();
        var (host, device) = InMemoryTransport.CreatePair("pbc");
        var module = new EmulatedModule(ModuleId.Pbc, Catalogue, device, clock.Get);
        module.Start(runWatchdog: false);
        var link = new ModuleLink(host, Catalogue, null, clock.Get);
        var inputs = new List<InputMessage>();
        link.InputReceived += (_, input) => inputs.Add(input);
        link.Start();
        inputs.Clear();

        module.SetInput("MASTER_KEY", 1);

        Assert.Equal(new InputMessage("MASTER_KEY", 1), Assert.Single(inputs));
    }

    [Fact]
    public void Traffic_reports_every_line_in_both_directions()
    {
        var clock = new FakeClock();
        var (host, device) = InMemoryTransport.CreatePair("pbc");
        var module = new EmulatedModule(ModuleId.Pbc, Catalogue, device, clock.Get);
        module.Start(runWatchdog: false);
        var link = new ModuleLink(host, Catalogue, null, clock.Get);
        var traffic = new List<(bool Outgoing, string Line)>();
        link.Traffic += (_, outgoing, line) => traffic.Add((outgoing, line));

        link.Start();

        Assert.Contains((true, "WHO"), traffic);
        Assert.Contains(traffic, t => !t.Outgoing && t.Line.StartsWith("ID PBC ", StringComparison.Ordinal));
        Assert.Contains((true, "SYNC"), traffic);
        Assert.Contains(traffic, t => !t.Outgoing && t.Line.StartsWith("I MASTER_KEY ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_different_protocol_version_ends_the_link()
    {
        var rig = new ManualRig();
        rig.Link.Start();

        rig.Device.SendLine("ID LEFT 0.1.0 2");

        Assert.Equal(LinkState.Closed, rig.Link.State);
        Assert.Contains("protocol 2", Assert.Single(rig.Ended));
    }

    [Fact]
    public void Handshake_repeats_WHO_and_gives_up_after_four_seconds()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        Assert.Single(rig.FromHost, "WHO");

        rig.Clock.Advance(TimeSpan.FromMilliseconds(500));
        rig.Link.Tick();
        Assert.Equal(2, rig.FromHost.Count(l => l == "WHO"));

        rig.Clock.Advance(TimeSpan.FromSeconds(4));
        rig.Link.Tick();

        Assert.Equal(LinkState.Closed, rig.Link.State);
        Assert.Contains("no ID", Assert.Single(rig.Ended));
    }

    [Fact]
    public void Online_link_pings_every_second_and_times_out_after_three_silent_seconds()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        rig.Device.SendLine("ID RIGHT 0.1.0 1");
        Assert.Equal(LinkState.Online, rig.Link.State);
        Assert.Contains("SYNC", rig.FromHost);

        rig.Clock.Advance(TimeSpan.FromSeconds(1));
        rig.Link.Tick();
        Assert.Contains("PING", rig.FromHost);

        rig.Clock.Advance(TimeSpan.FromSeconds(3));
        rig.Link.Tick();

        Assert.Equal(LinkState.Closed, rig.Link.State);
        Assert.Contains("no reply", Assert.Single(rig.Ended));
    }

    [Fact]
    public void A_pong_keeps_the_link_alive()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        rig.Device.SendLine("ID RIGHT 0.1.0 1");

        for (var i = 0; i < 6; i++)
        {
            rig.Clock.Advance(TimeSpan.FromSeconds(1));
            rig.Link.Tick();
            rig.Device.SendLine("PONG");
        }

        Assert.Equal(LinkState.Online, rig.Link.State);
        Assert.Empty(rig.Ended);
    }

    [Fact]
    public void Inputs_the_module_does_not_own_or_with_bad_values_are_reported_and_dropped()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        rig.Device.SendLine("ID PBC 0.1.0 1");
        rig.Inputs.Clear();

        rig.Device.SendLine("I GAUGE_MR 1");   // a gauge on another panel
        rig.Device.SendLine("I MASTER_KEY 7"); // switch value out of range
        rig.Device.SendLine("I MASTER_KEY 1"); // fine

        Assert.Equal(2, rig.Diagnostics.Count);
        Assert.Equal(new InputMessage("MASTER_KEY", 1), Assert.Single(rig.Inputs));
    }

    [Fact]
    public void Junk_is_ignored_in_the_first_second_and_reported_afterwards()
    {
        var rig = new ManualRig();
        rig.Link.Start();

        rig.Device.SendLine("garbage");
        Assert.Empty(rig.Diagnostics);

        rig.Clock.Advance(TimeSpan.FromSeconds(2));
        rig.Device.SendLine("garbage");
        Assert.Single(rig.Diagnostics);
    }

    [Fact]
    public void A_module_ERR_and_LOG_become_diagnostics()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        rig.Device.SendLine("ID LEFT 0.1.0 1");

        rig.Device.SendLine("ERR RANGE GAUGE_MR 5000");
        rig.Device.SendLine("LOG hello");

        Assert.Contains(rig.Diagnostics, d => d.Contains("ERR RANGE"));
        Assert.Contains(rig.Diagnostics, d => d.Contains("hello"));
    }

    [Fact]
    public void Losing_the_cable_ends_the_link()
    {
        var rig = new ManualRig();
        rig.Link.Start();
        rig.Device.SendLine("ID LEFT 0.1.0 1");

        rig.Device.Close();

        Assert.Equal(LinkState.Closed, rig.Link.State);
        Assert.Contains("connection lost", Assert.Single(rig.Ended));
    }

    // ───────────── EmulatedModule on its own ─────────────

    private sealed class EmuRig
    {
        public FakeClock Clock { get; } = new();
        public InMemoryTransport Host { get; }
        public EmulatedModule Module { get; }
        public List<string> Replies { get; } = new();
        public List<(string Control, int Value)> OutputChanges { get; } = new();

        public EmuRig(ModuleId id)
        {
            var (host, device) = InMemoryTransport.CreatePair("emu");
            Host = host;
            host.LineReceived += Replies.Add;
            host.Open();

            Module = new EmulatedModule(id, Catalogue, device, Clock.Get);
            Module.OutputChanged += (control, value) => OutputChanges.Add((control, value));
            Module.Start(runWatchdog: false);
        }
    }

    [Fact]
    public void Emulated_module_answers_WHO_and_PING()
    {
        var rig = new EmuRig(ModuleId.Left);

        rig.Host.SendLine("WHO");
        rig.Host.SendLine("PING");

        Assert.Equal(new[] { $"ID LEFT {EmulatedModule.FirmwareVersion} 1", "PONG" }, rig.Replies);
    }

    [Fact]
    public void Emulated_module_applies_lamp_and_gauge_commands_and_reports_changes()
    {
        var rig = new EmuRig(ModuleId.Centre);

        rig.Host.SendLine("G GAUGE_MR 500");
        rig.Host.SendLine("G GAUGE_MR 500"); // unchanged: no second event

        Assert.Equal(500, rig.Module.GetValue("GAUGE_MR"));
        Assert.Equal(("GAUGE_MR", 500), Assert.Single(rig.OutputChanges));
        Assert.Empty(rig.Replies);
    }

    [Theory]
    [InlineData("FOO", "ERR BAD_CMD FOO")]
    [InlineData("L LAMP_LINE", "ERR BAD_ARG L")]
    [InlineData("L LAMP_LINE 300", "ERR RANGE LAMP_LINE 300")]
    [InlineData("G GAUGE_MR 5", "ERR UNKNOWN_CONTROL GAUGE_MR")]  // belongs to the centre panel
    [InlineData("G LAMP_LINE 5", "ERR UNKNOWN_CONTROL LAMP_LINE")] // a lamp, not a gauge
    public void Emulated_module_rejects_bad_commands_like_the_real_firmware(string line, string expected)
    {
        var rig = new EmuRig(ModuleId.Left);

        rig.Host.SendLine(line);

        Assert.Equal(expected, Assert.Single(rig.Replies));
    }

    [Fact]
    public void Emulated_ALLOFF_clears_lamps_and_HOME_zeroes_gauges()
    {
        var rig = new EmuRig(ModuleId.Centre);
        var lamp = Catalogue.ForModule(ModuleId.Centre).First(c => c.Kind == ControlKind.Led).Name;
        rig.Host.SendLine($"L {lamp} 255");
        rig.Host.SendLine("G GAUGE_MR 800");

        rig.Host.SendLine("ALLOFF");
        Assert.Equal(0, rig.Module.GetValue(lamp));
        Assert.Equal(800, rig.Module.GetValue("GAUGE_MR"));

        rig.Host.SendLine("HOME");
        Assert.Equal(0, rig.Module.GetValue("GAUGE_MR"));
    }

    [Fact]
    public void Emulated_module_goes_safe_after_three_silent_seconds()
    {
        var rig = new EmuRig(ModuleId.Centre);
        rig.Host.SendLine("G GAUGE_MR 800");

        rig.Clock.Advance(TimeSpan.FromSeconds(2));
        rig.Module.Tick();
        Assert.Equal(800, rig.Module.GetValue("GAUGE_MR"));

        rig.Clock.Advance(TimeSpan.FromSeconds(2));
        rig.Module.Tick();
        Assert.Equal(0, rig.Module.GetValue("GAUGE_MR"));
    }

    [Fact]
    public void Emulated_defaults_are_a_resting_desk()
    {
        var rig = new EmuRig(ModuleId.Centre);

        Assert.Equal(0, rig.Module.GetValue("DRA")); // DRA out

        var left = new EmuRig(ModuleId.Pbc);
        Assert.Equal(511, left.Module.GetValue("HANDLE")); // mid-travel = notch 0
        Assert.Equal(0, left.Module.GetValue("REVERSER"));  // OFF
    }

    // ───────────── ConnectionManager ─────────────

    private sealed class ManagerRig
    {
        public FakeClock Clock { get; } = new();
        public ConnectionManager Manager { get; }
        public Dictionary<ModuleId, EmulatedModule> Modules { get; } = new();
        public List<(string Control, int Value)> Inputs { get; } = new();
        public List<string> Log { get; } = new();

        public ManagerRig()
        {
            Manager = new ConnectionManager(Catalogue, Clock.Get);
            Manager.InputChanged += (control, value) => Inputs.Add((control, value));
            Manager.Log += Log.Add;
        }

        public EmulatedModule Add(ModuleId id)
        {
            var (host, device) = InMemoryTransport.CreatePair(id.ToWire());
            var module = new EmulatedModule(id, Catalogue, device, Clock.Get);
            module.Start(runWatchdog: false);
            Modules.TryAdd(id, module);
            Manager.AddTransport(host);
            return module;
        }
    }

    [Fact]
    public void Manager_finds_all_four_units_by_their_ID()
    {
        var rig = new ManagerRig();

        rig.Add(ModuleId.Right);
        rig.Add(ModuleId.Left);
        rig.Add(ModuleId.Centre);
        rig.Add(ModuleId.Pbc);

        Assert.All(rig.Manager.GetStatus(), s => Assert.True(s.Online));
    }

    [Fact]
    public void ReleasePort_closes_the_link_and_the_panel_goes_offline()
    {
        var rig = new ManagerRig();
        rig.Add(ModuleId.Left);
        Assert.True(rig.Manager.GetStatus().Single(s => s.Module == ModuleId.Left).Online);

        Assert.True(rig.Manager.ReleasePort("LEFT")); // in-memory transports are named after the panel
        Assert.False(rig.Manager.GetStatus().Single(s => s.Module == ModuleId.Left).Online);
        Assert.False(rig.Manager.ReleasePort("left")); // nothing left to close
    }

    [Fact]
    public void HoldScanning_nests_and_releases()
    {
        var rig = new ManagerRig();
        var a = rig.Manager.HoldScanning();
        var b = rig.Manager.HoldScanning();
        a.Dispose();
        a.Dispose(); // double dispose must not release b's hold
        b.Dispose();
        rig.Manager.HoldScanning().Dispose(); // still usable
    }

    [Fact]
    public void Manager_forwards_panel_inputs_including_the_sync_replay()
    {
        var rig = new ManagerRig();
        var left = rig.Add(ModuleId.Pbc);
        Assert.Contains(rig.Inputs, i => i.Control == "HANDLE" && i.Value == 511);
        rig.Inputs.Clear();

        left.SetInput("MASTER_KEY", 1);

        Assert.Equal(("MASTER_KEY", 1), Assert.Single(rig.Inputs));
    }

    [Fact]
    public void Manager_routes_lamps_and_gauges_to_the_right_panel_and_clamps_values()
    {
        var rig = new ManagerRig();
        var left = rig.Add(ModuleId.Left);
        var centre = rig.Add(ModuleId.Centre);

        rig.Manager.SetOutput("LAMP_LINE", 255);
        rig.Manager.SetOutput("GAUGE_MR", 5000);

        Assert.Equal(255, left.GetValue("LAMP_LINE"));
        Assert.Equal(1000, centre.GetValue("GAUGE_MR"));
    }

    [Fact]
    public void Manager_replays_the_latest_outputs_when_a_panel_connects_late()
    {
        var rig = new ManagerRig();
        rig.Manager.SetOutput("GAUGE_MR", 250);
        rig.Manager.SetOutput("GAUGE_MR", 640);

        var centre = rig.Add(ModuleId.Centre);

        Assert.Equal(640, centre.GetValue("GAUGE_MR"));
    }

    [Fact]
    public void Manager_rejects_a_second_panel_claiming_the_same_ID()
    {
        var rig = new ManagerRig();
        rig.Add(ModuleId.Left);

        var impostor = rig.Add(ModuleId.Left);
        rig.Manager.SetOutput("LAMP_LINE", 255);

        Assert.Equal(0, impostor.GetValue("LAMP_LINE"));
        Assert.Contains(rig.Log, l => l.Contains("already connected"));
        Assert.Single(rig.Manager.GetStatus(), s => s.Online);
    }

    [Fact]
    public void Manager_notices_a_lost_panel_and_takes_it_back_when_it_returns()
    {
        var rig = new ManagerRig();
        var left = rig.Add(ModuleId.Left);
        rig.Manager.SetOutput("LAMP_LINE", 255);

        left.Dispose(); // cable pulled
        Assert.DoesNotContain(rig.Manager.GetStatus(), s => s.Online && s.Module == ModuleId.Left);

        var back = rig.Add(ModuleId.Left);
        Assert.Equal(255, back.GetValue("LAMP_LINE"));
    }

    [Fact]
    public void Manager_logs_when_a_panel_goes_offline()
    {
        var rig = new ManagerRig();
        var left = rig.Add(ModuleId.Left);

        left.Dispose(); // cable pulled

        Assert.Contains(rig.Log, l => l.Contains("LEFT panel went OFFLINE"));
    }

    [Fact]
    public void Manager_shutdown_leaves_panels_in_a_safe_state()
    {
        var rig = new ManagerRig();
        var left = rig.Add(ModuleId.Left);
        var centre = rig.Add(ModuleId.Centre);
        rig.Manager.SetOutput("LAMP_LINE", 255);
        rig.Manager.SetOutput("GAUGE_MR", 700);

        rig.Manager.Shutdown();

        Assert.Equal(0, left.GetValue("LAMP_LINE"));
        Assert.Equal(0, centre.GetValue("GAUGE_MR"));
    }

    [Fact]
    public void Manager_ignores_outputs_that_are_not_lamps_or_gauges()
    {
        var rig = new ManagerRig();
        rig.Add(ModuleId.Left);

        rig.Manager.SetOutput("MASTER_KEY", 1);   // an input
        rig.Manager.SetOutput("NO_SUCH_THING", 1);
        rig.Manager.SetOutput("NO_SUCH_THING", 1);

        Assert.Equal(2, rig.Log.Count(l => l.Contains("Ignoring output"))); // once per name, not once per call
    }
}
