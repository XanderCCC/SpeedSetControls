using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Mapping;

namespace SpeedSetControls.Core.Tests;

public class MappingTests
{
    private static readonly PanelCatalogue Catalogue = PanelCatalogue.LoadDefault();

    private static string TestDataPath(string file) => Path.Combine(AppContext.BaseDirectory, "TestData", file);

    private static SimMapper MapperFor(string json) => new(Catalogue, MappingConfig.FromJson(json));

    // ───────────── parsing ─────────────

    [Fact]
    public void Parses_entries_settings_and_notes()
    {
        const string json = """
            {
              "settings": { "pollHz": 30, "railDriverDllPath": "  D:\\Games\\RailWorks\\plugins  " },
              "mappings": [
                { "control": "GAUGE_MR", "controller": "MyMainReservoirPressure", "curve": [[0,0],[10,1000]], "check": true, "note": "calibrate" },
                { "control": "MASTER_KEY", "controller": "MasterKey" }
              ],
              "unmapped": [ { "control": "WASH_BTN", "note": "none" } ],
              "somethingElse": 1
            }
            """;

        var config = MappingConfig.FromJson(json);

        Assert.Equal(30, config.PollHz);
        Assert.Equal(@"D:\Games\RailWorks\plugins", config.RailDriverDllPath);
        Assert.Equal(2, config.Entries.Count);
        Assert.Equal("GAUGE_MR", config.Entries[0].Control);
        Assert.NotNull(config.Entries[0].Curve);
        Assert.True(config.Entries[0].Check);
        Assert.Equal("calibrate", config.Entries[0].Note);
        Assert.Null(config.Entries[1].Curve);
        Assert.False(config.Entries[1].Check);
        Assert.Equal("WASH_BTN", Assert.Single(config.Unmapped).Control);
    }

    [Fact]
    public void Defaults_apply_when_settings_are_missing()
    {
        var config = MappingConfig.FromJson("""{ "mappings": [] }""");

        Assert.Equal(MappingConfig.DefaultPollHz, config.PollHz);
        Assert.Null(config.RailDriverDllPath);
        Assert.Empty(config.Entries);
    }

    [Theory]
    [InlineData("""{ "mappings": [ { "controller": "X" } ] }""")]                                         // no control
    [InlineData("""{ "mappings": [ { "control": "lower", "controller": "X" } ] }""")]                     // bad name
    [InlineData("""{ "mappings": [ { "control": "MASTER_KEY" } ] }""")]                                   // no controller
    [InlineData("""{ "mappings": [ { "control": "MASTER_KEY", "controller": "  " } ] }""")]               // blank controller
    [InlineData("""{ "mappings": [ { "control": "HANDLE", "controller": "X", "curve": [[0,0]] } ] }""")]  // one-point curve
    [InlineData("""{ "mappings": [ { "control": "HANDLE", "controller": "X", "curve": [[1,0],[0,1]] } ] }""")] // descending
    [InlineData("""{ "settings": { "pollHz": 0 } }""")]
    [InlineData("""{ "settings": { "pollHz": 500 } }""")]
    [InlineData("""{ "unmapped": [ { "control": "bad name" } ] }""")]
    [InlineData("not json")]
    public void Invalid_mapping_files_are_rejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => MappingConfig.FromJson(json));
    }

    [Fact]
    public void Toggle_flag_is_read_and_defaults_to_false()
    {
        var config = MappingConfig.FromJson("""
            { "mappings": [ { "control": "CAB_LIGHT", "controller": "A", "toggle": true },
                            { "control": "SAND", "controller": "B" } ] }
            """);

        Assert.True(config.Entries[0].Toggle);
        Assert.False(config.Entries[1].Toggle);
    }

    [Fact]
    public void Unit_and_notches_are_read_and_reach_the_mapper()
    {
        var config = MappingConfig.FromJson("""
            { "mappings": [
                { "control": "GAUGE_SPEEDO", "controller": "S", "curve": [[0, 0], [120, 1000]], "unit": "mph" },
                { "control": "HANDLE", "controller": "H", "curve": [[0, -1], [1023, 1]],
                  "notches": [ { "name": "OFF", "value": 0 }, { "name": "P1", "value": 0.25 } ] } ] }
            """);
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), config);

        Assert.Equal("mph", Assert.Single(mapper.Outputs).Unit);
        var notches = mapper.FindInput("HANDLE")!.Notches!;
        Assert.Equal(2, notches.Count);
        Assert.Equal("P1", notches[1].Name);
        Assert.Equal(0.25, notches[1].Value);
        Assert.Null(mapper.FindInput("SAND"));
    }

    [Fact]
    public void Chord_is_read_with_a_one_second_default_and_produces_no_direct_input_writes()
    {
        var config = MappingConfig.FromJson("""
            { "mappings": [
                { "control": "DS_ALL_RELEASE", "controller": "A", "chord": { "with": "DS_DOOR_RELEASE" } },
                { "control": "DS_ALL_RELEASE", "controller": "B", "chord": { "with": "DS_DOOR_RELEASE", "holdMs": 250 } } ] }
            """);
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), config);

        Assert.Equal(new ChordSpec("DS_DOOR_RELEASE", 1000), config.Entries[0].Chord);
        Assert.Equal(250, config.Entries[1].Chord!.HoldMs);
        Assert.Equal(2, mapper.Chords.Count);
        Assert.Empty(mapper.TranslateInput("DS_ALL_RELEASE", 1));
        Assert.Equal(new SimWrite("A", 1), mapper.ChordWrite(config.Entries[0], active: true));
        Assert.Equal(new SimWrite("A", 0), mapper.ChordWrite(config.Entries[0], active: false));
    }

    [Theory]
    [InlineData("""{ "mappings": [ { "control": "DS_ALL_RELEASE", "controller": "A", "chord": { "with": "bad name" } } ] }""")]
    [InlineData("""{ "mappings": [ { "control": "DS_ALL_RELEASE", "controller": "A", "chord": { "with": "DS_DOOR_RELEASE", "holdMs": -1 } } ] }""")]
    [InlineData("""{ "mappings": [ { "control": "DS_ALL_RELEASE", "controller": "A", "toggle": true, "chord": { "with": "DS_DOOR_RELEASE" } } ] }""")]
    public void Bad_chords_are_rejected_when_loading(string json)
    {
        Assert.Throws<InvalidDataException>(() => MappingConfig.FromJson(json));
    }

    [Fact]
    public void Chord_on_a_non_button_or_with_an_unknown_partner_is_a_validation_error()
    {
        var config = MappingConfig.FromJson("""
            { "mappings": [
                { "control": "DRA", "controller": "A", "chord": { "with": "DS_DOOR_RELEASE" } },
                { "control": "DS_ALL_RELEASE", "controller": "B", "chord": { "with": "NOPE" } },
                { "control": "DS_ALL_RELEASE", "controller": "C", "chord": { "with": "DRA" } } ] }
            """);

        var errors = config.Validate(PanelCatalogue.LoadDefault()).Where(i => i.Severity == IssueSeverity.Error).ToList();

        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void Tsw_settings_are_read_and_empty_values_mean_defaults()
    {
        var set = MappingConfig.FromJson("""{ "settings": { "tswBaseUrl": " http://127.0.0.1:9999 ", "tswKeyFile": "D:/keys/CommAPIKey.txt" }, "mappings": [] }""");
        var empty = MappingConfig.FromJson("""{ "settings": { "tswBaseUrl": "", "tswKeyFile": " " }, "mappings": [] }""");

        Assert.Equal("http://127.0.0.1:9999", set.TswBaseUrl);
        Assert.Equal("D:/keys/CommAPIKey.txt", set.TswKeyFile);
        Assert.Null(empty.TswBaseUrl);
        Assert.Null(empty.TswKeyFile);
    }

    [Fact]
    public void Toggle_only_press_writes_and_release_writes_nothing()
    {
        var config = MappingConfig.FromJson("""{ "mappings": [ { "control": "CAB_LIGHT", "controller": "A", "toggle": true } ] }""");
        var mapper = new SimMapper(PanelCatalogue.LoadDefault(), config);

        var press = Assert.Single(mapper.TranslateInput("CAB_LIGHT", 1));
        Assert.True(press.Toggle);
        Assert.Equal(1, press.Value);
        Assert.Empty(mapper.TranslateInput("CAB_LIGHT", 0));
    }

    [Fact]
    public void Toggle_on_a_non_button_is_a_validation_error()
    {
        var config = MappingConfig.FromJson("""{ "mappings": [ { "control": "DRA", "controller": "A", "toggle": true } ] }""");

        Assert.Contains(config.Validate(PanelCatalogue.LoadDefault()),
            i => i.Severity == IssueSeverity.Error && i.Message.Contains("toggle"));
    }

    [Fact]
    public void Single_backslashes_in_the_dll_path_give_a_helpful_error()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            MappingConfig.FromJson("""{ "settings": { "railDriverDllPath": "E:\SteamLibrary\RailWorks" } }"""));

        Assert.Contains("backslashes", ex.Message);
    }

    [Fact]
    public void A_backslash_that_forms_a_valid_escape_is_caught_too()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            MappingConfig.FromJson("""{ "settings": { "railDriverDllPath": "D:\temp\new" } }"""));

        Assert.Contains("control character", ex.Message);
    }

    [Fact]
    public void Forward_slashes_and_doubled_backslashes_are_both_fine()
    {
        var forward = MappingConfig.FromJson("""{ "settings": { "railDriverDllPath": "E:/SteamLibrary/steamapps/common/RailWorks/plugins" } }""");
        var doubled = MappingConfig.FromJson("""{ "settings": { "railDriverDllPath": "E:\\SteamLibrary\\steamapps\\common\\RailWorks\\plugins" } }""");

        Assert.Equal("E:/SteamLibrary/steamapps/common/RailWorks/plugins", forward.RailDriverDllPath);
        Assert.Equal(@"E:\SteamLibrary\steamapps\common\RailWorks\plugins", doubled.RailDriverDllPath);
    }

    // ───────────── validation ─────────────

    [Fact]
    public void Validate_flags_unknown_controls_duplicate_outputs_and_missing_sim_controllers()
    {
        const string json = """
            { "mappings": [
                { "control": "NOT_A_CONTROL", "controller": "A" },
                { "control": "GAUGE_MR", "controller": "B", "curve": [[0,0],[1,1]] },
                { "control": "GAUGE_MR", "controller": "C", "curve": [[0,0],[1,1]] },
                { "control": "MASTER_KEY", "controller": "Missing" }
            ] }
            """;

        var issues = MappingConfig.FromJson(json).Validate(Catalogue, new[] { "B", "C" });

        Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("NOT_A_CONTROL"));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("GAUGE_MR") && i.Message.Contains("more than once"));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("Missing"));
    }

    [Fact]
    public void Validate_lists_unmapped_controls_and_checks_as_info()
    {
        const string json = """
            { "mappings": [ { "control": "MASTER_KEY", "controller": "MasterKey", "check": true, "note": "verify" } ],
              "unmapped": [ { "control": "WASH_BTN", "note": "not in sim" } ] }
            """;

        var issues = MappingConfig.FromJson(json).Validate(Catalogue);

        Assert.DoesNotContain(issues, i => i.Severity != IssueSeverity.Info);
        Assert.Contains(issues, i => i.Message.Contains("MASTER_KEY") && i.Message.Contains("check in game") && i.Message.Contains("verify"));
        Assert.Contains(issues, i => i.Message.Contains("WASH_BTN") && i.Message.Contains("not in sim"));
    }

    [Fact]
    public void Mapper_rejects_unknown_controls_and_duplicate_outputs()
    {
        Assert.Throws<InvalidDataException>(() =>
            MapperFor("""{ "mappings": [ { "control": "NOPE", "controller": "A" } ] }"""));

        Assert.Throws<InvalidDataException>(() =>
            MapperFor("""
                { "mappings": [
                    { "control": "GAUGE_MR", "controller": "A", "curve": [[0,0],[1,1]] },
                    { "control": "GAUGE_MR", "controller": "B", "curve": [[0,0],[1,1]] } ] }
                """));
    }

    // ───────────── translation ─────────────

    [Fact]
    public void Input_without_a_curve_passes_through()
    {
        var mapper = MapperFor("""{ "mappings": [ { "control": "MASTER_KEY", "controller": "MasterKey" } ] }""");

        var write = Assert.Single(mapper.TranslateInput("MASTER_KEY", 1));

        Assert.Equal(new SimWrite("MasterKey", 1), write);
    }

    [Fact]
    public void Input_curve_scales_panel_value_to_sim_value()
    {
        var mapper = MapperFor("""
            { "mappings": [ { "control": "HANDLE", "controller": "ThrottleAndBrake", "curve": [[0,-1],[1023,1]] } ] }
            """);

        Assert.Equal(-1, Assert.Single(mapper.TranslateInput("HANDLE", 0)).Value, 6);
        Assert.Equal(1, Assert.Single(mapper.TranslateInput("HANDLE", 1023)).Value, 6);
        Assert.Equal(0, Assert.Single(mapper.TranslateInput("HANDLE", 511)).Value, 2);
    }

    [Fact]
    public void One_panel_input_can_drive_several_sim_controllers()
    {
        var mapper = MapperFor("""
            { "mappings": [
                { "control": "SM_DOOR_CLOSE", "controller": "DoorsOpenCloseLeft",  "curve": [[0,0],[1,-1]] },
                { "control": "SM_DOOR_CLOSE", "controller": "DoorsOpenCloseRight", "curve": [[0,0],[1,-1]] } ] }
            """);

        var writes = mapper.TranslateInput("SM_DOOR_CLOSE", 1);

        Assert.Equal(2, writes.Count);
        Assert.Contains(new SimWrite("DoorsOpenCloseLeft", -1), writes);
        Assert.Contains(new SimWrite("DoorsOpenCloseRight", -1), writes);
    }

    [Fact]
    public void Unmapped_and_output_controls_produce_no_input_writes()
    {
        var mapper = MapperFor("""{ "mappings": [ { "control": "GAUGE_MR", "controller": "A", "curve": [[0,0],[1,1]] } ] }""");

        Assert.Empty(mapper.TranslateInput("DRA", 1));
        Assert.Empty(mapper.TranslateInput("GAUGE_MR", 1));
        Assert.Empty(mapper.TranslateInput("UNKNOWN", 1));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(8.5, 850)]
    [InlineData(10, 1000)]
    [InlineData(14, 1000)]   // clamped to the gauge range
    [InlineData(-3, 0)]
    [InlineData(0.0051, 1)]  // 0.51 per-mille rounds up
    [InlineData(0.0049, 0)]  // 0.49 per-mille rounds down
    public void Gauge_output_is_scaled_rounded_and_clamped(double bar, int expected)
    {
        var mapper = MapperFor("""
            { "mappings": [ { "control": "GAUGE_MR", "controller": "MyMainReservoirPressure", "curve": [[0,0],[10,1000]] } ] }
            """);

        var binding = Assert.Single(mapper.Outputs);

        Assert.Equal(expected, mapper.TranslateOutput(binding, bar));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.4, 0)]
    [InlineData(0.5, 255)]
    [InlineData(1, 255)]
    public void Led_without_a_curve_switches_at_one_half(double simValue, int expected)
    {
        var mapper = MapperFor("""{ "mappings": [ { "control": "LAMP_LINE", "controller": "LineLight" } ] }""");

        var binding = Assert.Single(mapper.Outputs);

        Assert.Equal(expected, mapper.TranslateOutput(binding, simValue));
    }

    [Fact]
    public void Led_with_a_curve_can_dim_or_invert()
    {
        var mapper = MapperFor("""
            { "mappings": [
                { "control": "SUNFLOWER", "controller": "AWS", "curve": [[0,255],[1,0]] },
                { "control": "LAMP_LINE", "controller": "LineLight", "curve": [[0,0],[1,128]] } ] }
            """);

        var sunflower = mapper.Outputs.Single(b => b.Control.Name == "SUNFLOWER");
        var line = mapper.Outputs.Single(b => b.Control.Name == "LAMP_LINE");

        Assert.Equal(255, mapper.TranslateOutput(sunflower, 0));
        Assert.Equal(0, mapper.TranslateOutput(sunflower, 1));
        Assert.Equal(128, mapper.TranslateOutput(line, 1));
    }

    [Fact]
    public void Non_finite_sim_values_fall_back_to_the_minimum()
    {
        var mapper = MapperFor("""
            { "mappings": [ { "control": "GAUGE_MR", "controller": "A", "curve": [[0,0],[1,1000]] } ] }
            """);
        var binding = Assert.Single(mapper.Outputs);

        Assert.Equal(0, mapper.TranslateOutput(binding, double.NaN));
        Assert.Equal(1000, mapper.TranslateOutput(binding, double.PositiveInfinity)); // curve holds its last value
    }

    // ───────────── the shipped mapping against the real controller dump ─────────────

    [Fact]
    public void Shipped_mapping_loads_and_every_controller_exists_in_the_AP_dump()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));
        var dumpNames = ReadDumpNames();

        var issues = config.Validate(Catalogue, dumpNames);

        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Warning);
        _ = new SimMapper(Catalogue, config); // also builds
    }

    [Fact]
    public void Dial_lights_section_is_read_and_defaults_to_full_brightness()
    {
        var config = MappingConfig.FromJson("""
            { "mappings": [],
              "dialLights": { "enabledBy": "MasterKey", "controls": ["LAMP_SPEEDO", "LAMP_BRAKE_GAUGE"] } }
            """);

        Assert.Equal("MasterKey", config.DialLights!.EnabledBy);
        Assert.Equal(255, config.DialLights.Level);
        Assert.Equal(2, config.DialLights.Controls.Count);
    }

    [Fact]
    public void Dial_lights_section_without_lamps_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => MappingConfig.FromJson("""{ "dialLights": { "controls": [] } }"""));
    }

    [Fact]
    public void Dial_lights_that_are_not_lamps_are_an_error()
    {
        var config = MappingConfig.FromJson("""{ "dialLights": { "controls": ["MASTER_KEY"] } }""");

        Assert.Contains(config.Validate(Catalogue), i => i.Severity == IssueSeverity.Error && i.Message.Contains("MASTER_KEY"));
    }

    [Fact]
    public void Shipped_mappings_drive_both_dial_lights()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));

        Assert.NotNull(config.DialLights);
        Assert.Contains("LAMP_SPEEDO", config.DialLights!.Controls);
        Assert.Contains("LAMP_BRAKE_GAUGE", config.DialLights.Controls);
        Assert.Equal("InstrumentLights", config.DialLights.EnabledBy);
    }

    [Fact]
    public void Every_panel_control_is_either_mapped_or_explained()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));
        var mapped = config.Entries.Select(e => e.Control).ToHashSet();
        foreach (var lamp in config.DialLights?.Controls ?? Array.Empty<string>())
            mapped.Add(lamp);
        foreach (var lamp in config.AlwaysOn)
            mapped.Add(lamp);
        var explained = config.Unmapped.Select(u => u.Control).ToHashSet();

        var forgotten = Catalogue.Controls
            .Select(c => c.Name)
            .Where(n => !mapped.Contains(n) && !explained.Contains(n))
            .ToList();

        Assert.Empty(forgotten);
        Assert.Empty(mapped.Intersect(explained));
    }

    [Fact]
    public void Shipped_mapping_never_drives_a_gauge_or_lamp_from_two_controllers()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));

        var outputsMappedTwice = config.Entries
            .Where(e => Catalogue.Find(e.Control)?.IsOutput == true)
            .GroupBy(e => e.Control)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        Assert.Empty(outputsMappedTwice);
    }

    [Fact]
    public void Shipped_gauges_all_have_curves()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));

        var gaugeEntries = config.Entries.Where(e => Catalogue.Find(e.Control)?.Kind == ControlKind.Gauge).ToList();

        Assert.NotEmpty(gaugeEntries);
        Assert.All(gaugeEntries, e => Assert.NotNull(e.Curve));
    }

    [Fact]
    public void Always_on_lamps_are_read_and_must_be_lamps()
    {
        var config = MappingConfig.FromJson("""{ "mappings": [], "alwaysOn": ["LAMP_LINE"] }""");
        Assert.Equal(new[] { "LAMP_LINE" }, config.AlwaysOn);
        Assert.DoesNotContain(config.Validate(Catalogue), i => i.Severity == IssueSeverity.Error);

        var bad = MappingConfig.FromJson("""{ "alwaysOn": ["MASTER_KEY"] }""");
        Assert.Contains(bad.Validate(Catalogue), i => i.Severity == IssueSeverity.Error && i.Message.Contains("MASTER_KEY"));
    }

    [Fact]
    public void Shipped_classic_mapping_drives_the_second_man_doors_the_sdo_releases_and_the_safety_lamp()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping.json"));
        var mapper = new SimMapper(Catalogue, config);

        Assert.Contains("LAMP_LINE", config.AlwaysOn);
        Assert.Contains(config.Entries, e => e.Control == "SM_ALL_RELEASE" && e.Controller == "DoorReleaseRight" && e.Chord is not null);
        Assert.Contains(config.Entries, e => e.Control == "SM_SDO_RELEASE" && e.Controller == "DoorReleaseRight" && e.Chord is not null);
        Assert.Contains(config.Entries, e => e.Control == "DS_SDO_RELEASE" && e.Controller == "DoorReleaseLeft" && e.Chord is not null);
        // Each cluster works its own side only.
        Assert.Single(config.Entries.Where(e => e.Control == "DS_ALL_RELEASE"), e => e.Controller == "DoorReleaseLeft");
        Assert.Single(config.Entries.Where(e => e.Control == "SM_ALL_RELEASE"), e => e.Controller == "DoorReleaseRight");
        Assert.Contains(mapper.TranslateInput("SM_DOOR_CLOSE", 1), w => w.Controller == "DOODoorCloseRight");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_SAFETY_ISO" && b.Controller == "DVDIsolate");
    }

    [Fact]
    public void The_378_mapping_is_picked_by_its_pantograph_control_and_lights_line_from_the_breaker()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping-tsw-378.json"));
        var mapper = new SimMapper(Catalogue, config);

        Assert.Contains("CurrentDrivableActor/Pan_Up.InputValue", config.RequiresControllers);
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_LINE"
            && b.Controller == "CurrentDrivableActor/CurrentCollector_F.Property.bCircuitBreakerOpen"
            && mapper.TranslateOutput(b, 0) == 255 && mapper.TranslateOutput(b, 1) == 0);
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_MCB_VCB"
            && b.Controller == "CurrentDrivableActor/CurrentCollector_F.Property.bCircuitBreakerOpen");
        Assert.Empty(MappingConfig.Load(TestDataPath("sim-mapping-tsw.json")).RequiresControllers);
    }

    [Fact]
    public void The_387_mapping_is_picked_by_its_system_select_and_maps_its_own_doors_dra_brake_hold_and_power_lamps()
    {
        var config = MappingConfig.Load(TestDataPath("sim-mapping-tsw-387.json"));
        var mapper = new SimMapper(Catalogue, config);
        const string P = "CurrentDrivableActor/";

        Assert.Contains(P + "DCPower_SystemSelect.InputValue", config.RequiresControllers);
        Assert.Contains(mapper.TranslateInput("BRAKE_HOLD", 1), w => w.Controller == P + "HillStart.InputValue");
        Assert.Contains(mapper.TranslateInput("DRA", 1), w => w.Controller == P + "DRASwitch.InputValue");
        Assert.Contains(mapper.TranslateInput("DS_DOOR_RELEASE", 1), w => w.Controller == P + "DoorRelease_L2.InputValue");
        Assert.Contains(mapper.TranslateInput("DS_ALL_RELEASE", 1), w => w.Controller == P + "DoorRelease_L1.InputValue");
        Assert.Contains(mapper.TranslateInput("DS_DOOR_CLOSE", 1), w => w.Controller == P + "DoorClose_L.InputValue");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_LINE"
            && b.Controller == P + "CurrentCollector_DC.Property.bHasLocalSupply"
            && b.OrController == P + "CurrentCollector_AC.Property.bHasLocalSupply" && b.HoldOffMs == 1000);
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_MCB_VCB"
            && b.Controller == P + "CurrentCollector_DC.Property.bCircuitBreakerOpen"
            && b.AndController == P + "CurrentCollector_AC.Property.bCircuitBreakerOpen");
    }

    [Theory]
    [InlineData("sim-mapping-tsw.json")]
    [InlineData("sim-mapping-tsw-hs375.json")]
    public void Shipped_tsw_mappings_drive_the_tpws_sand_dra_and_interlock_lamps_from_the_3_dec_recording(string file)
    {
        var config = MappingConfig.Load(TestDataPath(file));
        var mapper = new SimMapper(Catalogue, config);

        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_TPWS_FAULT" && b.Controller == "CurrentDrivableActor/AWS_TPWS.Property.bTemporaryIsolation_TPWS");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_SAND" && b.Controller == "CurrentDrivableActor.Property.bIsWheelSlip");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_DRA" && b.Controller == "CurrentDrivableActor.Property.bIsDRA_Set");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_MCB_VCB" && b.Controller == "CurrentDrivableActor/CurrentCollector_F.Property.bCircuitBreakerOpen");
        Assert.Contains(mapper.Outputs, b => b.Control.Name == "LAMP_LINE" && b.Controller == "CurrentDrivableActor/CurrentCollector_F.Property.bHasLocalSupply" && b.OrController == "CurrentDrivableActor/CurrentCollector_B.Property.bHasLocalSupply" && b.HoldOffMs == 1000);

        // LastBrakeHold is -1 while any door is open or closing: lamp dark; 3 (closed) or 2 (brake hold held): lit.
        foreach (var lamp in new[] { "LAMP_DS_DOOR_CLOSE", "LAMP_SM_DOOR_CLOSE" })
        {
            var binding = Assert.Single(mapper.Outputs, b => b.Control.Name == lamp);
            Assert.Equal("CurrentDrivableActor.Property.LastBrakeHold", binding.Controller);
            Assert.Equal(0, binding.Curve!.Evaluate(-1));
            Assert.Equal(255, binding.Curve.Evaluate(2));
            Assert.Equal(255, binding.Curve.Evaluate(3));
        }
    }

    [Theory]
    [InlineData(22.35, "m/s", "50 mph")]
    [InlineData(53.64, "m/s", "120 mph")]
    [InlineData(101283, "Pa", "0.0 bar")]
    [InlineData(556541, "Pa", "4.6 bar")]
    [InlineData(7.5, "bar", "7.5 bar")]
    [InlineData(45.26, "mph", "45.3 mph")]
    public void The_emulator_shows_speed_in_mph_and_brake_pressure_in_bar_with_one_decimal(double value, string unit, string expected)
    {
        Assert.Equal(expected, UnitDisplay.Format(value, unit));
    }

    private static List<string> ReadDumpNames() =>
        File.ReadAllLines(TestDataPath("ap-class375-controllers.txt"))
            .Where(line => line.Contains(':'))
            .Select(line => line[..line.IndexOf(':')].Trim())
            .ToList();

    [Theory]
    [InlineData("GAUGE_MR", 754, "7.5 bar")]
    [InlineData("GAUGE_BC", 500, "3.5 bar")]
    [InlineData("GAUGE_SPEEDO", 500, "60 mph")]
    public void Unit_less_gauges_are_shown_in_the_dials_own_units(string control, double perMille, string expected) =>
        Assert.Equal(expected, UnitDisplay.FormatPerMille(control, perMille));
}
