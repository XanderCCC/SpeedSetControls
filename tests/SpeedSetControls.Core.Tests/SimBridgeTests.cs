using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Sim;

namespace SpeedSetControls.Core.Tests;

public class SimBridgeTests
{
    private const string Json = """
        { "mappings": [
            { "control": "GAUGE_MR",   "controller": "MainRes",  "curve": [[0,0],[10,1000]] },
            { "control": "LAMP_LINE",  "controller": "LineLight" },
            { "control": "MASTER_KEY", "controller": "MasterKey" },
            { "control": "SM_DOOR_RELEASE", "controller": "DoorL", "curve": [[0,0],[1,1]] },
            { "control": "SM_DOOR_RELEASE", "controller": "DoorR", "curve": [[0,0],[1,1]] }
        ] }
        """;

    private sealed class FakeSim : ISimBackend
    {
        public Dictionary<string, double> Values { get; } = new();
        public List<(string Controller, double Value)> Writes { get; } = new();
        public bool Connected { get; set; } = true;
        public bool Available { get; set; } = true;

        public string Name => "Fake";
        public bool StillAvailable() => Available;
        public bool IsConnected => Connected;
        public IReadOnlyList<SimController> Controllers => Array.Empty<SimController>();
        public void Connect() => Connected = true;
        public void Disconnect() => Connected = false;
        public void Dispose() { }

        public bool TryRead(string controller, out double value) => Values.TryGetValue(controller, out value);

        public bool TryWrite(string controller, double value)
        {
            Writes.Add((controller, value));
            return true;
        }
    }

    private sealed class ParallelFakeSim : ISimBackend, IParallelReadBackend
    {
        public string Name => "ParallelFake";
        public bool IsConnected => true;
        public IReadOnlyList<SimController> Controllers => Array.Empty<SimController>();
        public void Connect() { }
        public void Disconnect() { }
        public void Dispose() { }
        public bool TryRead(string controller, out double value)
        {
            value = controller.Length;
            return controller != "Nope";
        }
        public bool TryWrite(string controller, double value) => true;
    }

    private sealed class RecordingPanels : IPanelOutput
    {
        public List<(string Control, int Value)> Sent { get; } = new();
        public void SetOutput(string control, int value) => Sent.Add((control, value));
    }

    private static (SimBridge Bridge, FakeSim Sim, RecordingPanels Panels) Build()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        return (new SimBridge(sim, mapper, panels), sim, panels);
    }

    private const string DialJson = """
        { "mappings": [ { "control": "MASTER_KEY", "controller": "MasterKey" } ],
          "dialLights": { "enabledBy": "MasterKey", "controls": ["LAMP_SPEEDO", "LAMP_BRAKE_GAUGE"], "level": 200 } }
        """;

    private static (SimBridge Bridge, FakeSim Sim, RecordingPanels Panels) BuildDial()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(DialJson));
        return (new SimBridge(sim, mapper, panels), sim, panels);
    }

    [Fact]
    public void Dial_lights_stay_off_until_the_sim_allows_them()
    {
        var (bridge, sim, panels) = BuildDial();
        sim.Values["MasterKey"] = 0;
        bridge.Tick();
        Assert.Contains(("LAMP_SPEEDO", 0), panels.Sent);
        Assert.False(bridge.DialLightsLit);

        sim.Values["MasterKey"] = 1;
        bridge.Tick();
        Assert.Contains(("LAMP_SPEEDO", 200), panels.Sent);
        Assert.Contains(("LAMP_BRAKE_GAUGE", 200), panels.Sent);
        Assert.True(bridge.DialLightsLit);
    }

    [Fact]
    public void Manual_switch_is_ignored_while_following_the_sim()
    {
        var (bridge, sim, panels) = BuildDial();
        sim.Values["MasterKey"] = 0;
        bridge.DialLightsFollowSim = true;
        bridge.DialLightsManualOn = true;
        bridge.Tick();

        Assert.DoesNotContain(panels.Sent, x => x.Control == "LAMP_SPEEDO" && x.Value > 0);
        Assert.False(bridge.DialLightsSimAllows);
    }

    [Fact]
    public void Manual_mode_lights_the_dials_whatever_the_sim_says_and_can_turn_them_off()
    {
        var (bridge, sim, panels) = BuildDial();
        sim.Values["MasterKey"] = 0;
        bridge.DialLightsFollowSim = false;
        bridge.DialLightsManualOn = true;
        bridge.Tick();
        Assert.Equal(("LAMP_SPEEDO", 200), panels.Sent.Last(x => x.Control == "LAMP_SPEEDO"));

        bridge.DialLightsManualOn = false;
        bridge.Tick();
        Assert.Equal(("LAMP_SPEEDO", 0), panels.Sent.Last(x => x.Control == "LAMP_SPEEDO"));
        Assert.False(bridge.DialLightsLit);
    }

    [Fact]
    public void Sim_state_is_reported_even_in_manual_mode()
    {
        var (bridge, sim, _) = BuildDial();
        bridge.DialLightsFollowSim = false;
        bridge.DialLightsManualOn = false;
        sim.Values["MasterKey"] = 1;
        bridge.Tick();

        Assert.True(bridge.DialLightsSimAllows);
        Assert.False(bridge.DialLightsLit);
    }

    [Fact]
    public void Lamp_brightness_scales_mapped_lamps_but_not_gauges()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["LineLight"] = 1;
        sim.Values["MainRes"] = 10;
        bridge.LampBrightness = 40;
        bridge.Tick();

        Assert.Contains(("LAMP_LINE", 102), panels.Sent);
        Assert.Contains(("GAUGE_MR", 1000), panels.Sent);
    }

    [Fact]
    public void Dial_lights_are_not_resent_while_nothing_changes()
    {
        var (bridge, sim, panels) = BuildDial();
        sim.Values["MasterKey"] = 1;
        bridge.Tick();
        var count = panels.Sent.Count;

        bridge.Tick();
        bridge.Tick();

        Assert.Equal(count, panels.Sent.Count);
    }

    [Fact]
    public void Toggle_button_flips_a_latching_sim_control_on_each_press_and_ignores_release()
    {
        var sim = new FakeSim();
        var json = """{ "mappings": [ { "control": "CAB_LIGHT", "controller": "CabLights", "toggle": true } ] }""";
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(json));
        var bridge = new SimBridge(sim, mapper, new RecordingPanels());
        sim.Values["CabLights"] = 1;

        bridge.HandlePanelInput("CAB_LIGHT", 1);
        sim.Values["CabLights"] = sim.Writes[^1].Value;
        bridge.HandlePanelInput("CAB_LIGHT", 0);
        bridge.HandlePanelInput("CAB_LIGHT", 1);

        Assert.Equal(new[] { 0.0, 1.0 }, sim.Writes.Select(w => w.Value).ToArray());
    }

    private const string ChordJson = """
        { "mappings": [
            { "control": "DS_ALL_RELEASE", "controller": "DoorL", "chord": { "with": "DS_DOOR_RELEASE", "holdMs": 1000 } },
            { "control": "DS_ALL_RELEASE", "controller": "DoorR", "chord": { "with": "DS_DOOR_RELEASE", "holdMs": 1000 } }
        ] }
        """;

    private static (SimBridge Bridge, FakeSim Sim, Action<TimeSpan> Advance) BuildChord()
    {
        var sim = new FakeSim();
        var now = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(ChordJson));
        var bridge = new SimBridge(sim, mapper, new RecordingPanels(), () => now);
        return (bridge, sim, step => { now += step; bridge.Tick(); });
    }

    private const string HandleJson = """
        { "mappings": [
            { "control": "HANDLE", "controller": "Pwr", "curve": [[0, -1], [1023, 1]],
              "notches": [ {"name":"E","value":-1}, {"name":"B3","value":-0.6}, {"name":"B2","value":-0.4}, {"name":"B1","value":-0.2},
                           {"name":"OFF","value":0}, {"name":"P1","value":0.25}, {"name":"P2","value":0.5}, {"name":"P3","value":0.75}, {"name":"P4","value":1} ] }
        ] }
        """;

    private static (SimBridge Bridge, FakeSim Sim) BuildHandle()
    {
        var sim = new FakeSim();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(HandleJson));
        return (new SimBridge(sim, mapper, new RecordingPanels()), sim);
    }

    private static readonly int[] Detents = { 0, 100, 200, 300, 400, 500, 600, 700, 800 };

    [Fact]
    public void Handle_without_calibration_is_a_straight_line()
    {
        var (bridge, sim) = BuildHandle();

        bridge.HandlePanelInput("HANDLE", 1023);

        Assert.Equal(("Pwr", 1.0), sim.Writes.Single());
    }

    [Fact]
    public void Reversed_handle_flips_the_straight_line()
    {
        var (bridge, sim) = BuildHandle();
        bridge.SetHandleCalibration(invert: true, deadband: 0, detents: null);

        bridge.HandlePanelInput("HANDLE", 0);

        Assert.Equal(("Pwr", 1.0), sim.Writes.Single());
    }

    [Fact]
    public void Dead_band_ignores_small_movements_but_not_big_ones_or_the_end_stops()
    {
        var (bridge, sim) = BuildHandle();
        bridge.SetHandleCalibration(invert: false, deadband: 10, detents: null);

        bridge.HandlePanelInput("HANDLE", 500);
        bridge.HandlePanelInput("HANDLE", 505); // inside the band
        Assert.Single(sim.Writes);

        bridge.HandlePanelInput("HANDLE", 520);
        Assert.Equal(2, sim.Writes.Count);

        bridge.HandlePanelInput("HANDLE", 1023);
        bridge.HandlePanelInput("HANDLE", 0);
        Assert.Equal(4, sim.Writes.Count);
    }

    [Fact]
    public void Learned_detents_snap_the_handle_to_the_nearest_notch()
    {
        var (bridge, sim) = BuildHandle();
        bridge.SetHandleCalibration(invert: false, deadband: 0, detents: Detents);

        bridge.HandlePanelInput("HANDLE", 410);
        bridge.HandlePanelInput("HANDLE", 790);

        Assert.Equal(new[] { ("Pwr", 0.0), ("Pwr", 1.0) }, sim.Writes.ToArray());
    }

    [Fact]
    public void Staying_in_one_detent_sends_nothing_more()
    {
        var (bridge, sim) = BuildHandle();
        bridge.SetHandleCalibration(invert: false, deadband: 0, detents: Detents);

        bridge.HandlePanelInput("HANDLE", 395);
        bridge.HandlePanelInput("HANDLE", 405);
        bridge.HandlePanelInput("HANDLE", 410);

        Assert.Single(sim.Writes);
    }

    [Fact]
    public void Gauge_trim_spreads_the_sim_value_across_the_needle_span()
    {
        var (bridge, sim, panels) = Build();
        bridge.SetGaugeTrim("GAUGE_MR", zero: 100, full: 900);

        sim.Values["MainRes"] = 0;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 100), panels.Sent.Last(x => x.Control == "GAUGE_MR"));

        sim.Values["MainRes"] = 10;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 900), panels.Sent.Last(x => x.Control == "GAUGE_MR"));

        sim.Values["MainRes"] = 5;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 500), panels.Sent.Last(x => x.Control == "GAUGE_MR"));
    }

    [Fact]
    public void Clearing_gauge_trims_returns_to_full_travel()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 10;
        bridge.SetGaugeTrim("GAUGE_MR", zero: 100, full: 900);
        bridge.Tick();

        bridge.ClearGaugeTrims();
        bridge.Tick();

        Assert.Equal(("GAUGE_MR", 1000), panels.Sent.Last(x => x.Control == "GAUGE_MR"));
    }

    [Fact]
    public void Door_hold_setting_overrides_the_hold_time_in_the_mapping()
    {
        var (bridge, sim, advance) = BuildChord();
        bridge.ChordHoldMs = 2000;

        bridge.HandlePanelInput("DS_DOOR_RELEASE", 1);
        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromMilliseconds(1500));
        Assert.Empty(sim.Writes);

        advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, sim.Writes.Count);
    }

    [Fact]
    public void Chord_sends_nothing_until_both_buttons_have_been_held_for_the_hold_time()
    {
        var (bridge, sim, advance) = BuildChord();

        bridge.HandlePanelInput("DS_DOOR_RELEASE", 1);
        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromMilliseconds(500));
        Assert.Empty(sim.Writes);

        advance(TimeSpan.FromMilliseconds(500));
        Assert.Contains(("DoorL", 1.0), sim.Writes);
        Assert.Contains(("DoorR", 1.0), sim.Writes);
        Assert.Equal(2, sim.Writes.Count);
    }

    [Fact]
    public void Chord_drops_as_soon_as_either_button_is_released_and_does_not_repeat_while_held()
    {
        var (bridge, sim, advance) = BuildChord();
        bridge.HandlePanelInput("DS_DOOR_RELEASE", 1);
        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromSeconds(1));
        advance(TimeSpan.FromSeconds(1)); // still held: no further writes
        Assert.Equal(2, sim.Writes.Count);

        bridge.HandlePanelInput("DS_DOOR_RELEASE", 0); // let go of the enable button

        Assert.Equal(new[] { ("DoorL", 1.0), ("DoorR", 1.0), ("DoorL", 0.0), ("DoorR", 0.0) }, sim.Writes.ToArray());
    }

    [Fact]
    public void Chord_with_only_one_button_never_does_anything()
    {
        var (bridge, sim, advance) = BuildChord();

        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromSeconds(5));
        bridge.HandlePanelInput("DS_ALL_RELEASE", 0);
        bridge.HandlePanelInput("DS_DOOR_RELEASE", 1);
        advance(TimeSpan.FromSeconds(5));

        Assert.Empty(sim.Writes);
    }

    [Fact]
    public void Chord_released_early_never_fires_and_the_hold_time_restarts_on_the_next_try()
    {
        var (bridge, sim, advance) = BuildChord();
        bridge.HandlePanelInput("DS_DOOR_RELEASE", 1);
        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromMilliseconds(900));
        bridge.HandlePanelInput("DS_ALL_RELEASE", 0);
        Assert.Empty(sim.Writes);

        bridge.HandlePanelInput("DS_ALL_RELEASE", 1);
        advance(TimeSpan.FromMilliseconds(900)); // 900 ms into the new press, not 1800
        Assert.Empty(sim.Writes);

        advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(2, sim.Writes.Count);
    }

    [Fact]
    public void ReadValues_returns_only_controllers_the_sim_can_read()
    {
        var (bridge, sim, _) = Build();
        sim.Values["DoorL"] = 1;
        sim.Values["MasterKey"] = 0.5;

        var values = bridge.ReadValues(new[] { "DoorL", "MasterKey", "Nope" });

        Assert.Equal(2, values.Count);
        Assert.Equal(1, values["DoorL"]);
        Assert.Equal(0.5, values["MasterKey"]);
    }

    [Fact]
    public void ReadValues_reads_in_parallel_when_the_backend_allows_it()
    {
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        var bridge = new SimBridge(new ParallelFakeSim(), mapper, new RecordingPanels());
        var names = Enumerable.Range(0, 200).Select(i => "Control" + i).Append("Nope").ToList();

        var values = bridge.ReadValues(names);

        Assert.Equal(200, values.Count);
        Assert.Equal("Control7".Length, values["Control7"]);
        Assert.False(values.ContainsKey("Nope"));
    }

    [Fact]
    public void ReadValues_is_empty_when_not_connected()
    {
        var (bridge, sim, _) = Build();
        sim.Values["DoorL"] = 1;
        sim.Connected = false;

        Assert.Empty(bridge.ReadValues(new[] { "DoorL" }));
    }

    // The fault lamp is worked out by the app, so it is left out when counting what the mapping sends.
    private static IEnumerable<(string Control, int Value)> Sent(RecordingPanels panels) =>
        panels.Sent.Where(s => s.Control != "LAMP_FAULT_ACK" && s.Control != "LAMP_SAFETY_ISO" && s.Control != "LAMP_HAZARD" && s.Control != "LAMP_TSO");

    [Fact]
    public void Tick_sends_scaled_values_for_every_mapped_output()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 8.5;
        sim.Values["LineLight"] = 1;

        bridge.Tick();

        Assert.Contains(("GAUGE_MR", 850), Sent(panels));
        Assert.Contains(("LAMP_LINE", 255), Sent(panels));
        Assert.Equal(2, Sent(panels).Count());
    }

    [Fact]
    public void Tick_only_sends_changes()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 8.5;
        sim.Values["LineLight"] = 0;

        bridge.Tick();
        bridge.Tick();
        bridge.Tick();
        Assert.Equal(2, Sent(panels).Count());

        sim.Values["MainRes"] = 9.0;
        bridge.Tick();

        Assert.Equal(3, Sent(panels).Count());
        Assert.Equal(("GAUGE_MR", 900), Sent(panels).Last());
    }

    [Fact]
    public void Tiny_sim_changes_below_one_permille_are_not_resent()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 8.500;
        bridge.Tick();
        var before = Sent(panels).Count();

        sim.Values["MainRes"] = 8.503; // 850.3 per-mille still rounds to 850

        bridge.Tick();

        Assert.Equal(before, Sent(panels).Count());
    }

    [Fact]
    public void ResendAll_pushes_every_output_again()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 8.5;
        sim.Values["LineLight"] = 1;
        bridge.Tick();
        panels.Sent.Clear();

        bridge.ResendAll();
        bridge.Tick();

        Assert.Equal(2, Sent(panels).Count());
    }

    [Fact]
    public void Controllers_the_sim_does_not_report_are_skipped()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["LineLight"] = 1; // MainRes missing

        bridge.Tick();

        Assert.Equal(new[] { ("LAMP_LINE", 255) }, Sent(panels).ToArray());
    }

    [Fact]
    public void Tick_does_nothing_while_the_sim_is_disconnected()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 8.5;
        sim.Connected = false;

        bridge.Tick();

        Assert.Empty(panels.Sent);
    }

    [Fact]
    public void Panel_input_is_written_to_the_sim()
    {
        var (bridge, sim, _) = Build();

        bridge.HandlePanelInput("MASTER_KEY", 1);

        Assert.Equal(new[] { ("MasterKey", 1.0) }, sim.Writes.ToArray());
    }

    [Fact]
    public void Panel_input_can_fan_out_to_several_controllers()
    {
        var (bridge, sim, _) = Build();

        bridge.HandlePanelInput("SM_DOOR_RELEASE", 1);

        Assert.Contains(("DoorL", 1.0), sim.Writes);
        Assert.Contains(("DoorR", 1.0), sim.Writes);
        Assert.Equal(2, sim.Writes.Count);
    }

    [Fact]
    public void Unmapped_panel_input_writes_nothing()
    {
        var (bridge, sim, _) = Build();

        bridge.HandlePanelInput("DRA", 1);

        Assert.Empty(sim.Writes);
    }

    [Fact]
    public void Panel_input_is_ignored_while_the_sim_is_disconnected()
    {
        var (bridge, sim, _) = Build();
        sim.Connected = false;

        bridge.HandlePanelInput("MASTER_KEY", 1);

        Assert.Empty(sim.Writes);
    }

    [Fact]
    public void Snapshot_reports_latest_sim_and_panel_values()
    {
        var (bridge, sim, _) = Build();
        sim.Values["MainRes"] = 8.5;

        bridge.Tick();
        var rows = bridge.Snapshot();

        var mr = rows.Single(r => r.Control == "GAUGE_MR");
        Assert.Equal("MainRes", mr.Controller);
        Assert.Equal(8.5, mr.SimValue);
        Assert.Equal(850, mr.PanelValue);

        var line = rows.Single(r => r.Control == "LAMP_LINE");
        Assert.Null(line.SimValue);   // sim never reported it
        Assert.Null(line.PanelValue);
    }

    [Fact]
    public async Task RunAsync_ticks_until_cancelled()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["MainRes"] = 5;
        using var cts = new CancellationTokenSource();

        var run = bridge.RunAsync(50, cts.Token);
        for (var i = 0; i < 100 && panels.Sent.Count == 0; i++)
            await Task.Delay(20);
        cts.Cancel();
        await run;

        Assert.Contains(("GAUGE_MR", 500), panels.Sent);
    }

    [Fact]
    public void Needle_weight_slows_the_brake_gauges_and_leaves_other_outputs_alone()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        var bridge = new SimBridge(sim, mapper, panels, () => now);
        bridge.SetNeedleWeight(new[] { "GAUGE_MR" }, 4, 8); // 250 per second up, 125 down

        sim.Values["MainRes"] = 0;
        sim.Values["LineLight"] = 0;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 0), panels.Sent.Last(x => x.Control == "GAUGE_MR"));

        now = now.AddSeconds(1);
        sim.Values["MainRes"] = 10; // full scale
        sim.Values["LineLight"] = 1;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 250), panels.Sent.Last(x => x.Control == "GAUGE_MR"));
        Assert.True(panels.Sent.Last(x => x.Control == "LAMP_LINE").Value > 0);

        now = now.AddSeconds(10);
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 1000), panels.Sent.Last(x => x.Control == "GAUGE_MR"));

        now = now.AddSeconds(1);
        sim.Values["MainRes"] = 0;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 875), panels.Sent.Last(x => x.Control == "GAUGE_MR"));
    }

    [Fact]
    public void Gauges_jump_straight_to_the_sim_value_when_needle_weight_is_off()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        var bridge = new SimBridge(sim, mapper, panels, () => now);

        sim.Values["MainRes"] = 0;
        bridge.Tick();
        now = now.AddMilliseconds(50);
        sim.Values["MainRes"] = 10;
        bridge.Tick();
        Assert.Equal(("GAUGE_MR", 1000), panels.Sent.Last(x => x.Control == "GAUGE_MR"));
    }

    [Fact]
    public void Sim_is_reported_lost_once_after_a_run_of_polls_that_read_nothing()
    {
        var (bridge, sim, _) = Build();
        var lost = 0;
        bridge.SimLost += () => lost++;

        sim.Values["MainRes"] = 1;
        bridge.Tick();
        sim.Values.Clear(); // the train changed: every old controller path stops answering
        for (var i = 0; i < SimBridge.StalledTicksBeforeLost - 1; i++)
            bridge.Tick();
        Assert.Equal(0, lost);

        bridge.Tick();
        bridge.Tick();
        Assert.Equal(1, lost);
    }

    [Fact]
    public void Sim_is_reported_lost_when_the_backend_says_it_is_gone_even_though_reads_still_work()
    {
        var sim = new FakeSim();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        var bridge = new SimBridge(sim, mapper, new RecordingPanels(), () => now);
        var lost = 0;
        bridge.SimLost += () => lost++;

        sim.Values["MainRes"] = 1; // RailDriver keeps returning the last value after the game closes
        bridge.Tick();
        sim.Available = false;
        for (var i = 0; i < 2; i++)
        {
            now = now.AddMilliseconds(1100);
            bridge.Tick();
        }
        Assert.Equal(0, lost);

        now = now.AddMilliseconds(1100);
        bridge.Tick();
        now = now.AddMilliseconds(1100);
        bridge.Tick();
        Assert.Equal(1, lost);
    }

    [Fact]
    public void A_single_good_read_resets_the_lost_sim_count()
    {
        var (bridge, sim, _) = Build();
        var lost = 0;
        bridge.SimLost += () => lost++;

        for (var round = 0; round < 3; round++)
        {
            sim.Values.Clear();
            for (var i = 0; i < SimBridge.StalledTicksBeforeLost - 1; i++)
                bridge.Tick();
            sim.Values["MainRes"] = 1;
            bridge.Tick();
        }

        Assert.Equal(0, lost);
    }

    private static (SimBridge Bridge, RecordingPanels Panels, Action<int> Advance) BuildAntiIce()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        return (new SimBridge(sim, mapper, panels, () => now), panels, ms => now += TimeSpan.FromMilliseconds(ms));
    }

    [Fact]
    public void Anti_ice_lamp_flips_after_a_two_second_hold_and_flips_back_on_the_next()
    {
        var (bridge, panels, advance) = BuildAntiIce();

        bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
        advance(1500);
        bridge.Tick();
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_ANTI_ICE");
        Assert.False(bridge.IsHoldToggleOn("LAMP_ANTI_ICE"));

        advance(600);
        bridge.Tick();
        Assert.Contains(("LAMP_ANTI_ICE", 255), panels.Sent);
        Assert.True(bridge.IsHoldToggleOn("LAMP_ANTI_ICE"));

        advance(5000); // holding on does not flip it again
        bridge.Tick();
        Assert.Single(panels.Sent, s => s.Control == "LAMP_ANTI_ICE");

        bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
        bridge.Tick();
        Assert.True(bridge.IsHoldToggleOn("LAMP_ANTI_ICE"));

        bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
        advance(2100);
        bridge.Tick();
        Assert.Contains(("LAMP_ANTI_ICE", 0), panels.Sent);
        Assert.False(bridge.IsHoldToggleOn("LAMP_ANTI_ICE"));
    }

    [Fact]
    public void A_short_press_of_the_anti_ice_button_does_nothing()
    {
        var (bridge, panels, advance) = BuildAntiIce();

        bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
        advance(500);
        bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
        advance(5000);
        bridge.Tick();

        Assert.False(bridge.IsHoldToggleOn("LAMP_ANTI_ICE"));
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_ANTI_ICE");
    }

    [Fact]
    public void Anti_ice_lamp_is_sent_again_after_a_panel_reconnects()
    {
        var (bridge, panels, advance) = BuildAntiIce();

        bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
        advance(2100);
        bridge.Tick();
        bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
        var before = panels.Sent.Count(s => s.Control == "LAMP_ANTI_ICE" && s.Value == 255);

        bridge.ResendAll();
        bridge.Tick();

        Assert.Equal(before + 1, panels.Sent.Count(s => s.Control == "LAMP_ANTI_ICE" && s.Value == 255));
    }

    private const string RealismJson = """
        { "mappings": [
            { "control": "GAUGE_SPEEDO", "controller": "Speed", "curve": [[0,0],[120,1000]] },
            { "control": "GAUGE_BC",     "controller": "Bc",    "curve": [[0,0],[7,1000]] },
            { "control": "BRAKE_HOLD",   "controller": "Hold" }
        ] }
        """;

    private static (SimBridge Bridge, FakeSim Sim, RecordingPanels Panels, Action<int> Advance) BuildRealism()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(RealismJson));
        return (new SimBridge(sim, mapper, panels, () => now), sim, panels, ms => now += TimeSpan.FromMilliseconds(ms));
    }

    [Fact]
    public void Brake_hold_is_ignored_above_the_limit_and_works_below_it()
    {
        var (bridge, sim, _, _) = BuildRealism();
        bridge.SetBrakeHoldLimit(3);

        sim.Values["Speed"] = 20;
        bridge.Tick();
        bridge.HandlePanelInput("BRAKE_HOLD", 1);
        Assert.DoesNotContain(sim.Writes, w => w.Controller == "Hold");

        bridge.HandlePanelInput("BRAKE_HOLD", 0);
        sim.Values["Speed"] = 2;
        bridge.Tick();
        bridge.HandlePanelInput("BRAKE_HOLD", 1);
        Assert.Contains(sim.Writes, w => w.Controller == "Hold" && w.Value == 1);
    }

    [Fact]
    public void Brake_hold_has_no_limit_unless_one_is_set()
    {
        var (bridge, sim, _, _) = BuildRealism();
        sim.Values["Speed"] = 60;
        bridge.Tick();
        bridge.HandlePanelInput("BRAKE_HOLD", 1);
        Assert.Contains(sim.Writes, w => w.Controller == "Hold" && w.Value == 1);
    }

    [Fact]
    public void Simulated_reservoir_starts_charged_then_cycles_between_cut_in_and_cut_out()
    {
        var (bridge, sim, panels, advance) = BuildRealism();
        bridge.SetSimulatedReservoir(true);
        sim.Values["Speed"] = 0;
        sim.Values["Bc"] = 1; // a light brake application, draining a little air

        bridge.Tick();
        var first = panels.Sent.First(s => s.Control == "GAUGE_MR").Value;
        Assert.InRange(first, 740, 760); // 7.5 bar, as Brad says it should read of a 10 bar dial, no build-up from empty

        for (var i = 0; i < 400; i++)
        {
            advance(5000);
            bridge.Tick();
        }

        var values = panels.Sent.Where(s => s.Control == "GAUGE_MR").Select(s => s.Value).ToList();
        Assert.InRange(values.Max(), 750, 800);  // never above the 7.8 bar cut-out
        Assert.InRange(values.Min(), 680, 750);  // compressor cuts in near 7.2 bar
    }

    [Fact]
    public void Simulated_reservoir_is_off_by_default_and_yields_to_a_real_one()
    {
        var (bridge, sim, panels, advance) = BuildRealism();
        bridge.Tick();
        advance(5000);
        bridge.Tick();
        Assert.DoesNotContain(panels.Sent, s => s.Control == "GAUGE_MR");

        // The default test mapping has a real main reservoir: the model must stay out of its way.
        var sim2 = new FakeSim();
        var panels2 = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(Json));
        var bridge2 = new SimBridge(sim2, mapper, panels2);
        bridge2.SetSimulatedReservoir(true);
        sim2.Values["MainRes"] = 5;
        bridge2.Tick();
        Assert.Equal(new[] { 500 }, panels2.Sent.Where(s => s.Control == "GAUGE_MR").Select(s => s.Value).ToArray());
    }

    [Fact]
    public void Speedo_waver_leaves_a_stopped_train_alone_and_moves_a_running_one()
    {
        var waver = new SpeedoWaver(new Random(1));
        var t = DateTimeOffset.UtcNow;
        Assert.Equal(0, waver.Apply(0, t));

        var seen = new HashSet<int>();
        for (var i = 0; i < 200; i++)
            seen.Add((int)Math.Round(waver.Apply(500, t + TimeSpan.FromMilliseconds(i * 50))));

        Assert.True(seen.Count > 3);
        Assert.All(seen, v => Assert.InRange(v, 490, 510));
    }

    [Fact]
    public void Speedo_waver_is_off_unless_enabled()
    {
        var (bridge, sim, panels, advance) = BuildRealism();
        sim.Values["Speed"] = 60;
        for (var i = 0; i < 20; i++)
        {
            bridge.Tick();
            advance(100);
        }

        Assert.Single(panels.Sent.Where(s => s.Control == "GAUGE_SPEEDO").Select(s => s.Value).Distinct());
    }

    [Fact]
    public void Ten_quick_anti_ice_presses_run_the_sequence_and_then_the_sim_returns()
    {
        var (bridge, sim, panels, advance) = BuildRealism();
        sim.Values["Speed"] = 60;
        sim.Values["Bc"] = 0;
        bridge.Tick();

        for (var i = 0; i < 10; i++)
        {
            bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
            advance(100);
            bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
            advance(100);
        }

        Assert.True(bridge.AntiOopsActive);
        for (var i = 0; i < 20; i++)
        {
            bridge.Tick();
            advance(100);
        }

        Assert.True(panels.Sent.Where(s => s.Control == "GAUGE_SPEEDO").Select(s => s.Value).Distinct().Count() > 5);

        advance(5000);
        bridge.Tick();
        Assert.False(bridge.AntiOopsActive);
        Assert.Equal(500, panels.Sent.Last(s => s.Control == "GAUGE_SPEEDO").Value);
    }

    [Fact]
    public void The_antiOops_needs_ten_presses()
    {
        var (bridge, sim, _, advance) = BuildRealism();
        sim.Values["Speed"] = 60;
        bridge.Tick();

        for (var i = 0; i < 9; i++)
        {
            bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
            advance(100);
            bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
            advance(100);
        }

        Assert.False(bridge.AntiOopsActive); // only nine
    }

    [Fact]
    public void The_antiOops_dances_every_lamp_and_needle_then_darkens_the_ones_the_sim_does_not_drive()
    {
        var (bridge, sim, panels, advance) = BuildRealism();
        sim.Values["Speed"] = 0;
        sim.Values["Bc"] = 0;
        bridge.Tick();

        for (var i = 0; i < 10; i++)
        {
            bridge.HandlePanelInput("ANTI_ICE_BTN", 1);
            advance(100);
            bridge.HandlePanelInput("ANTI_ICE_BTN", 0);
            advance(100);
        }

        for (var i = 0; i < 60; i++)
        {
            bridge.Tick();
            advance(100);
        }

        // LAMP_SAND and GAUGE_MR have no mapping in this test, yet the dance reaches them.
        Assert.Contains(panels.Sent, s => s.Control == "LAMP_SAND" && s.Value > 0);
        Assert.Contains(panels.Sent, s => s.Control == "GAUGE_MR" && s.Value > 0);

        advance(2000);
        bridge.Tick();
        Assert.False(bridge.AntiOopsActive);
        Assert.Equal(0, panels.Sent.Last(s => s.Control == "LAMP_SAND").Value);
        Assert.Equal(0, panels.Sent.Last(s => s.Control == "GAUGE_MR").Value);
    }

    [Fact]
    public void The_dra_lamp_follows_the_dra_plunger_with_no_sim_signal()
    {
        var (bridge, _, panels) = Build();

        bridge.HandlePanelInput("DRA", 1);
        Assert.Contains(("LAMP_DRA", 255), panels.Sent);

        bridge.HandlePanelInput("DRA", 0);
        Assert.Equal(("LAMP_DRA", 0), panels.Sent.Last(s => s.Control == "LAMP_DRA"));
    }

    [Fact]
    public void The_fault_ack_lamp_is_off_at_start_up_and_lit_when_the_reverser_leaves_off()
    {
        var (bridge, _, panels) = Build();

        bridge.Tick();
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_FAULT_ACK" && s.Value > 0);

        bridge.HandlePanelInput("REVERSER", 0);
        bridge.HandlePanelInput("REVERSER", 2);
        Assert.Equal(("LAMP_FAULT_ACK", 255), panels.Sent.Last(s => s.Control == "LAMP_FAULT_ACK"));
    }

    [Fact]
    public void A_hold_off_keeps_a_lamp_lit_through_short_sim_dropouts_but_not_long_ones()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [ { "control": "LAMP_LINE", "controller": "Line", "curve": [[0,0],[1,255]], "holdOffMs": 2000 } ] }"""));
        var bridge = new SimBridge(sim, mapper, panels, () => now);
        int Last() => panels.Sent.Last(x => x.Control == "LAMP_LINE").Value;

        sim.Values["Line"] = 1;
        bridge.Tick();
        Assert.Equal(255, Last());

        sim.Values["Line"] = 0; // short gap: stays lit
        now += TimeSpan.FromMilliseconds(1500);
        bridge.Tick();
        Assert.Equal(255, Last());

        sim.Values["Line"] = 1; // back, and the clock restarts
        now += TimeSpan.FromMilliseconds(100);
        bridge.Tick();
        sim.Values["Line"] = 0;
        now += TimeSpan.FromMilliseconds(1900);
        bridge.Tick();
        Assert.Equal(255, Last());

        now += TimeSpan.FromMilliseconds(200); // a real dead section: goes out
        bridge.Tick();
        Assert.Equal(0, Last());

        sim.Values["Line"] = 1; // rising is instant
        bridge.Tick();
        Assert.Equal(255, Last());
    }

    [Fact]
    public void The_safety_isolated_lamp_lights_when_a_listed_isolation_reads_zero()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [], "isolatedWhenZero": ["Aws", "Dsd"], "isolatedWhenOn": ["Tpws"] }"""));
        var bridge = new SimBridge(sim, mapper, panels, () => now);
        int Last() => panels.Sent.LastOrDefault(x => x.Control == "LAMP_SAFETY_ISO").Value;

        sim.Values["Aws"] = 1;
        sim.Values["Dsd"] = 1;
        bridge.HandlePanelInput("REVERSER", 2);
        bridge.Tick();
        Assert.Equal(0, Last());

        sim.Values["Dsd"] = 0;
        now += TimeSpan.FromMilliseconds(300);
        bridge.Tick();
        Assert.NotEqual(0, Last());

        sim.Values["Dsd"] = 1;
        now += TimeSpan.FromMilliseconds(300);
        bridge.Tick();
        Assert.Equal(0, Last());

        sim.Values["Tpws"] = 1; // TPWS isolated: lit when a listed controller reads 1
        now += TimeSpan.FromMilliseconds(300);
        bridge.Tick();
        Assert.NotEqual(0, Last());
    }

    [Fact]
    public void A_panels_resting_zero_at_start_up_is_not_written_to_the_sim_but_later_changes_are()
    {
        var sim = new FakeSim();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [ { "control": "MASTER_KEY", "controller": "Key" } ] }"""));
        var bridge = new SimBridge(sim, mapper, new RecordingPanels());

        bridge.HandlePanelInput("MASTER_KEY", 0); // the panel announcing itself: the train may already be keyed on
        Assert.Empty(sim.Writes);

        bridge.HandlePanelInput("MASTER_KEY", 1);
        bridge.HandlePanelInput("MASTER_KEY", 0); // the driver turning it off is written
        Assert.Equal(new[] { 1.0, 0.0 }, sim.Writes.Select(w => w.Value).ToArray());
    }

    [Fact]
    public void A_running_self_test_lights_all_the_listed_tpws_lamps_until_it_ends()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """
            { "mappings": [ { "control": "LAMP_TPWS_BRAKE", "controller": "Brake", "curve": [[0,0],[1,255]] } ],
              "lampTest": { "controller": "SelfTest", "lamps": ["LAMP_TPWS_BRAKE", "LAMP_TPWS_FAULT", "LAMP_TSO"] } }
            """));
        var bridge = new SimBridge(sim, mapper, panels);
        int Last(string lamp) => panels.Sent.LastOrDefault(x => x.Control == lamp).Value;

        sim.Values["Brake"] = 0;
        sim.Values["SelfTest"] = 1;
        bridge.Tick();
        Assert.Equal(255, Last("LAMP_TPWS_BRAKE"));
        Assert.Equal(255, Last("LAMP_TPWS_FAULT"));
        Assert.Equal(255, Last("LAMP_TSO"));

        sim.Values["SelfTest"] = 0;
        bridge.Tick();
        bridge.Tick();
        Assert.Equal(0, Last("LAMP_TPWS_BRAKE"));
        Assert.Equal(0, Last("LAMP_TPWS_FAULT"));
        Assert.Equal(0, Last("LAMP_TSO"));
    }

    [Fact]
    public void The_dra_lamp_goes_dark_when_the_reverser_goes_to_off_even_with_dra_set()
    {
        var (bridge, _, panels, _) = BuildRealism();
        bridge.Tick();
        bridge.HandlePanelInput("REVERSER", 2);
        bridge.HandlePanelInput("DRA", 1);
        Assert.Equal(("LAMP_DRA", 255), panels.Sent.Last(s => s.Control == "LAMP_DRA"));

        bridge.HandlePanelInput("REVERSER", 0);
        Assert.Equal(("LAMP_DRA", 0), panels.Sent.Last(s => s.Control == "LAMP_DRA"));

        bridge.HandlePanelInput("REVERSER", 2);
        Assert.Equal(("LAMP_DRA", 255), panels.Sent.Last(s => s.Control == "LAMP_DRA"));
    }

    [Fact]
    public void An_or_controller_lights_the_lamp_when_either_reading_is_set()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [ { "control": "LAMP_LINE", "controller": "F", "orController": "B", "curve": [[0,0],[1,255]] } ] }"""));
        var bridge = new SimBridge(sim, mapper, panels);
        int Last() => panels.Sent.LastOrDefault(x => x.Control == "LAMP_LINE").Value;

        sim.Values["F"] = 0;
        sim.Values["B"] = 1; // only the back collector has supply
        bridge.Tick();
        Assert.Equal(255, Last());

        sim.Values["B"] = 0;
        bridge.Tick();
        Assert.Equal(0, Last());

        sim.Values["F"] = 1;
        bridge.Tick();
        Assert.Equal(255, Last());
    }

    [Fact]
    public void An_and_controller_lights_the_lamp_only_when_both_readings_are_set()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [ { "control": "LAMP_MCB_VCB", "controller": "DC", "andController": "AC", "curve": [[0,0],[1,255]] } ] }"""));
        var bridge = new SimBridge(sim, mapper, panels);
        int Last() => panels.Sent.LastOrDefault(x => x.Control == "LAMP_MCB_VCB").Value;

        sim.Values["DC"] = 0;
        sim.Values["AC"] = 1; // parked on DC: the unused AC breaker reads open
        bridge.Tick();
        Assert.Equal(0, Last());

        sim.Values["DC"] = 1; // both open
        bridge.Tick();
        Assert.Equal(255, Last());

        sim.Values["AC"] = 0;
        bridge.Tick();
        Assert.Equal(0, Last());
    }

    [Fact]
    public void The_fault_ack_lamp_also_pulses_when_the_reverser_leaves_off_in_the_sim()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var now = DateTimeOffset.UtcNow;
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """{ "mappings": [ { "control": "REVERSER", "controller": "Rev", "curve": [[0,1],[1,0.5],[2,0],[3,-0.5]] } ] }"""));
        var bridge = new SimBridge(sim, mapper, panels, () => now);

        sim.Values["Rev"] = 1; // OFF in the game
        bridge.Tick();
        Assert.DoesNotContain(panels.Sent, x => x.Control == "LAMP_FAULT_ACK" && x.Value > 0);

        sim.Values["Rev"] = 0.5; // forward, moved in the game's cab
        now += TimeSpan.FromMilliseconds(100);
        bridge.Tick();
        Assert.Equal(255, panels.Sent.Last(x => x.Control == "LAMP_FAULT_ACK").Value);

        now += TimeSpan.FromMilliseconds(1200);
        bridge.Tick();
        Assert.Equal(0, panels.Sent.Last(x => x.Control == "LAMP_FAULT_ACK").Value);
    }

    [Fact]
    public void The_line_lamp_is_off_while_the_mcb_lamp_is_lit()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson(
            """
            { "mappings": [ { "control": "LAMP_MCB_VCB", "controller": "Mcb", "curve": [[0,0],[1,255]] },
                            { "control": "LAMP_LINE", "controller": "Line", "curve": [[0,0],[1,255]] } ] }
            """));
        var bridge = new SimBridge(sim, mapper, panels);
        int Last(string lamp) => panels.Sent.LastOrDefault(x => x.Control == lamp).Value;

        sim.Values["Mcb"] = 0;
        sim.Values["Line"] = 1;
        bridge.Tick();
        bridge.Tick();
        Assert.Equal(255, Last("LAMP_LINE"));

        sim.Values["Mcb"] = 1; // MCB lit: Line is assumed off even if the sim still says supply
        bridge.Tick();
        bridge.Tick();
        Assert.Equal(255, Last("LAMP_MCB_VCB"));
        Assert.Equal(0, Last("LAMP_LINE"));

        sim.Values["Mcb"] = 0;
        bridge.Tick();
        bridge.Tick();
        Assert.Equal(255, Last("LAMP_LINE"));
    }

    [Fact]
    public void The_hazard_lamp_blinks_while_the_latching_hazard_switch_is_on()
    {
        var (bridge, _, panels, advance) = BuildRealism();
        bridge.Tick();

        bridge.HandlePanelInput("HAZARD_BTN", 1);
        for (var i = 0; i < 8; i++)
        {
            bridge.Tick();
            advance(340);
        }

        // An off lamp that was never lit is not sent, so judge by everything sent: on and off both happened, and it ended off.
        var sent = panels.Sent.Where(s => s.Control == "LAMP_HAZARD").Select(s => s.Value).ToList();
        Assert.Contains(255, sent);
        Assert.Contains(0, sent);

        bridge.HandlePanelInput("HAZARD_BTN", 0);
        bridge.Tick();
        Assert.Equal(0, panels.Sent.Last(s => s.Control == "LAMP_HAZARD").Value);
    }

    [Fact]
    public void The_TSO_lamp_stays_lit_for_twenty_seconds_after_the_button_is_pushed()
    {
        var (bridge, _, panels, advance) = BuildRealism();
        bridge.Tick();
        bridge.HandlePanelInput("TSO", 0); // the panel announcing itself: not a push
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_TSO" && s.Value > 0);

        bridge.HandlePanelInput("TSO", 1);
        bridge.HandlePanelInput("TSO", 0); // let go: the lamp stays on
        Assert.Equal(("LAMP_TSO", 255), panels.Sent.Last(s => s.Control == "LAMP_TSO"));

        advance(19000);
        bridge.Tick();
        Assert.Equal(("LAMP_TSO", 255), panels.Sent.Last(s => s.Control == "LAMP_TSO"));

        advance(1500);
        bridge.Tick();
        Assert.Equal(("LAMP_TSO", 0), panels.Sent.Last(s => s.Control == "LAMP_TSO"));
    }

    [Fact]
    public void The_fault_ack_lamp_flashes_briefly_only_when_the_reverser_comes_out_of_off()
    {
        var (bridge, _, panels, advance) = BuildRealism();
        bridge.Tick();
        bridge.HandlePanelInput("REVERSER", 0);
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_FAULT_ACK" && s.Value > 0);

        bridge.HandlePanelInput("REVERSER", 2);
        Assert.Equal(("LAMP_FAULT_ACK", 255), panels.Sent.Last(s => s.Control == "LAMP_FAULT_ACK"));

        advance(1000);
        Assert.Equal(("LAMP_FAULT_ACK", 255), panels.Sent.Last(s => s.Control == "LAMP_FAULT_ACK"));
        bridge.Tick();
        advance(500);
        bridge.Tick();
        Assert.Equal(("LAMP_FAULT_ACK", 0), panels.Sent.Last(s => s.Control == "LAMP_FAULT_ACK"));

        // Moving between forward, neutral and reverse does nothing.
        bridge.HandlePanelInput("REVERSER", 1);
        Assert.Equal(("LAMP_FAULT_ACK", 0), panels.Sent.Last(s => s.Control == "LAMP_FAULT_ACK"));
    }

    [Fact]
    public void The_safety_isolated_lamp_is_lit_while_the_reverser_is_off()
    {
        var (bridge, _, panels) = Build();

        bridge.HandlePanelInput("REVERSER", 0);
        bridge.Tick();
        Assert.Equal(("LAMP_SAFETY_ISO", 255), panels.Sent.Last(s => s.Control == "LAMP_SAFETY_ISO"));

        bridge.HandlePanelInput("REVERSER", 2);
        bridge.Tick();
        Assert.Equal(("LAMP_SAFETY_ISO", 0), panels.Sent.Last(s => s.Control == "LAMP_SAFETY_ISO"));
    }

    [Fact]
    public void The_blue_interlock_lamps_go_out_while_doors_are_open_and_return_when_they_have_closed()
    {
        var (bridge, sim, panels) = Build();
        sim.Values["DoorSoundLeft"] = 0;
        sim.Values["DoorSoundRight"] = 0;

        bridge.Tick();
        Assert.True(bridge.DoorInterlockActive);
        Assert.Contains(("LAMP_DS_DOOR_CLOSE", 255), panels.Sent);
        Assert.Contains(("LAMP_SM_DOOR_CLOSE", 255), panels.Sent);

        sim.Values["DoorSoundRight"] = 1; // opening
        bridge.Tick();
        Assert.Equal(("LAMP_DS_DOOR_CLOSE", 0), panels.Sent.Last(s => s.Control == "LAMP_DS_DOOR_CLOSE"));
        Assert.Equal(("LAMP_SM_DOOR_CLOSE", 0), panels.Sent.Last(s => s.Control == "LAMP_SM_DOOR_CLOSE"));
        Assert.Equal(("LAMP_SM_DOORS_OPEN", 255), panels.Sent.Last(s => s.Control == "LAMP_SM_DOORS_OPEN"));
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_DS_DOORS_OPEN" && s.Value > 0); // only that side

        sim.Values["DoorSoundRight"] = 0; // open and at rest: still dark
        bridge.Tick();
        Assert.Equal(0, panels.Sent.Last(s => s.Control == "LAMP_DS_DOOR_CLOSE").Value);

        sim.Values["DoorSoundRight"] = -1; // closing
        bridge.Tick();
        Assert.Equal(0, panels.Sent.Last(s => s.Control == "LAMP_DS_DOOR_CLOSE").Value);

        sim.Values["DoorSoundRight"] = 0; // closed and locked
        bridge.Tick();
        Assert.Equal(("LAMP_DS_DOOR_CLOSE", 255), panels.Sent.Last(s => s.Control == "LAMP_DS_DOOR_CLOSE"));
        Assert.Equal(("LAMP_SM_DOOR_CLOSE", 255), panels.Sent.Last(s => s.Control == "LAMP_SM_DOOR_CLOSE"));
        Assert.Equal(("LAMP_SM_DOORS_OPEN", 0), panels.Sent.Last(s => s.Control == "LAMP_SM_DOORS_OPEN"));
    }

    [Fact]
    public void The_interlock_lamps_stay_untouched_when_the_sim_gives_no_door_sounds()
    {
        var (bridge, _, panels) = Build();
        bridge.Tick();
        Assert.False(bridge.DoorInterlockActive);
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_DS_DOOR_CLOSE" || s.Control == "LAMP_SM_DOOR_CLOSE");
    }

    [Fact]
    public void Door_interlock_model_needs_the_closing_sound_to_finish_before_it_relocks()
    {
        var m = new DoorInterlockModel();
        Assert.True(m.AllClosed);
        m.Step(0, 1);
        Assert.False(m.AllClosed);
        m.Step(0, 0);
        Assert.False(m.AllClosed);
        m.Step(0, -1);
        Assert.False(m.AllClosed);
        m.Step(0, 0);
        Assert.True(m.AllClosed);
    }

    [Fact]
    public void Door_interlock_model_watches_each_side_on_its_own()
    {
        var m = new DoorInterlockModel();
        m.Step(1, 1);
        m.Step(-1, 0); // left closing, right still open
        m.Step(0, 0);
        Assert.False(m.AllClosed);
        m.Step(null, -1);
        m.Step(null, 0);
        Assert.True(m.AllClosed);
    }

    [Fact]
    public void Always_on_lamps_are_lit_while_the_sim_is_connected_and_not_before()
    {
        var sim = new FakeSim { Connected = false };
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson("""{ "mappings": [], "alwaysOn": ["LAMP_LINE"] }"""));
        var bridge = new SimBridge(sim, mapper, panels);

        bridge.Tick();
        Assert.DoesNotContain(panels.Sent, s => s.Control == "LAMP_LINE");

        sim.Connected = true;
        bridge.Tick();
        Assert.Contains(("LAMP_LINE", 255), panels.Sent);
    }

    [Fact]
    public void The_dra_lamp_follows_the_sim_when_dra_is_set_in_the_sim()
    {
        var sim = new FakeSim();
        var panels = new RecordingPanels();
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), MappingConfig.FromJson("""
            { "mappings": [
                { "control": "DRA", "controller": "DRA" },
                { "control": "LAMP_DRA", "controller": "DRA", "curve": [[0,0],[1,255]] } ] }
            """));
        var bridge = new SimBridge(sim, mapper, panels);

        sim.Values["DRA"] = 0;
        bridge.Tick();
        sim.Values["DRA"] = 1; // set in the game, not from the desk
        bridge.Tick();
        Assert.Equal(("LAMP_DRA", 255), panels.Sent.Last(s => s.Control == "LAMP_DRA"));

        sim.Values["DRA"] = 0;
        bridge.Tick();
        Assert.Equal(("LAMP_DRA", 0), panels.Sent.Last(s => s.Control == "LAMP_DRA"));
    }

    [Fact]
    public void Output_fade_eases_needles_and_lamps_down_to_zero_and_finishes_with_zeros()
    {
        var now = DateTimeOffset.UtcNow;
        var fade = new OutputFade(new Dictionary<string, int> { ["GAUGE_SPEEDO"] = 800, ["LAMP_LINE"] = 255, ["LAMP_DRA"] = 0 },
            TimeSpan.FromMilliseconds(1000), () => now);
        Assert.False(fade.IsEmpty);

        var sent = new Dictionary<string, int>();
        Assert.False(fade.Step((n, v) => sent[n] = v));
        Assert.Equal(800, sent["GAUGE_SPEEDO"]);
        Assert.False(sent.ContainsKey("LAMP_DRA")); // already off, nothing to send

        now += TimeSpan.FromMilliseconds(500);
        Assert.False(fade.Step((n, v) => sent[n] = v));
        Assert.InRange(sent["GAUGE_SPEEDO"], 300, 500);
        Assert.InRange(sent["LAMP_LINE"], 90, 165);

        now += TimeSpan.FromMilliseconds(600);
        Assert.True(fade.Step((n, v) => sent[n] = v));
        Assert.Equal(0, sent["GAUGE_SPEEDO"]);
        Assert.Equal(0, sent["LAMP_LINE"]);
    }

    [Fact]
    public void Output_fade_has_nothing_to_do_when_everything_is_already_off()
    {
        Assert.True(new OutputFade(new Dictionary<string, int> { ["LAMP_DRA"] = 0 }, TimeSpan.FromSeconds(1)).IsEmpty);
    }

    [Fact]
    public void The_bridge_reports_what_it_last_sent()
    {
        var (bridge, sim, _) = Build();
        sim.Values["MainRes"] = 8.5;
        bridge.Tick();
        Assert.Equal(850, bridge.SentSnapshot()["GAUGE_MR"]);
    }
}
