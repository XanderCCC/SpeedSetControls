using SpeedSetControls.Core.Settings;

namespace SpeedSetControls.Core.Tests;

public class AppSettingsTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "speedsetcontrols-tests-" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void Defaults_are_tsw_emulator_and_auto_connect()
    {
        var settings = AppSettings.Load(TempFile());

        Assert.Equal(2, settings.Backend);
        Assert.Equal(1, settings.Panels);
        Assert.True(settings.AutoConnect);
        Assert.False(settings.DeveloperMode);
    }

    [Fact]
    public void Settings_round_trip_through_the_file()
    {
        var path = TempFile();
        var saved = new AppSettings { Backend = 1, Panels = 2, AutoConnect = false, DeveloperMode = true };

        Assert.True(saved.Save(path));
        var loaded = AppSettings.Load(path);

        Assert.Equal(1, loaded.Backend);
        Assert.Equal(2, loaded.Panels);
        Assert.False(loaded.AutoConnect);
        Assert.True(loaded.DeveloperMode);
    }

    [Fact]
    public void A_damaged_file_gives_defaults_instead_of_throwing()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");

        var settings = AppSettings.Load(path);

        Assert.Equal(2, settings.Backend);
        Assert.True(settings.AutoConnect);
    }

    [Fact]
    public void Out_of_range_choices_are_clamped()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "Backend": 9, "Panels": -3 }""");

        var settings = AppSettings.Load(path);

        Assert.Equal(2, settings.Backend);
        Assert.Equal(0, settings.Panels);
    }

    [Fact]
    public void Lamp_brightness_is_clamped_and_dial_lights_default_to_following_the_sim()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "LampBrightness": -5 }""");

        var settings = AppSettings.Load(path);

        Assert.Equal(0, settings.LampBrightness);
        Assert.True(settings.DialLightsFollowSim);
    }

    [Fact]
    public void Restore_defaults_copies_every_value_back()
    {
        var settings = new AppSettings
        {
            Backend = 0, AutoConnect = false, DoorHoldMs = 2500, LogKeepFiles = 5, TswKeyFile = "x.txt",
            HandleDetents = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, StartMinimised = true
        };
        settings.GaugeTrims["GAUGE_MR"] = new GaugeTrim { Zero = 50, Full = 900 };

        settings.CopyFrom(new AppSettings());

        Assert.Equal(2, settings.Backend);
        Assert.True(settings.AutoConnect);
        Assert.Equal(1000, settings.DoorHoldMs);
        Assert.Equal(20, settings.LogKeepFiles);
        Assert.Equal("", settings.TswKeyFile);
        Assert.Empty(settings.HandleDetents);
        Assert.Empty(settings.GaugeTrims);
        Assert.False(settings.StartMinimised);
    }

    [Fact]
    public void New_settings_are_clamped_and_missing_values_replaced()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            { "TswBaseUrl": null, "LinkTimeoutSeconds": 99, "DoorHoldMs": -5, "LogKeepFiles": 0, "HandleDeadband": 500,
              "HandleDetents": [1, 2, 3],
              "GaugeTrims": { "GAUGE_MR": { "Zero": 300, "Full": 300 }, "GAUGE_BC": { "Zero": -20, "Full": 5000 } } }
            """);

        var settings = AppSettings.Load(path);

        Assert.Equal("", settings.TswBaseUrl);
        Assert.Equal(30, settings.LinkTimeoutSeconds);
        Assert.Equal(0, settings.DoorHoldMs);
        Assert.Equal(1, settings.LogKeepFiles);
        Assert.Equal(100, settings.HandleDeadband);
        Assert.Empty(settings.HandleDetents);
        Assert.False(settings.GaugeTrims.ContainsKey("GAUGE_MR"));
        Assert.Equal(0, settings.GaugeTrims["GAUGE_BC"].Zero);
        Assert.Equal(1000, settings.GaugeTrims["GAUGE_BC"].Full);
    }

    [Fact]
    public void Calibration_round_trips_through_the_file()
    {
        var path = TempFile();
        var saved = new AppSettings { HandleInvert = true, HandleDetents = new[] { 0, 100, 200, 300, 400, 500, 600, 700, 800 } };
        saved.GaugeTrims["GAUGE_SPEEDO"] = new GaugeTrim { Zero = 40, Full = 960 };

        Assert.True(saved.Save(path));
        var loaded = AppSettings.Load(path);

        Assert.True(loaded.HandleInvert);
        Assert.Equal(9, loaded.HandleDetents.Length);
        Assert.Equal(960, loaded.GaugeTrims["GAUGE_SPEEDO"].Full);
    }

    [Fact]
    public void Developer_mode_is_still_read_from_the_old_engineer_mode_setting()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "EngineerMode": true }""");

        Assert.True(AppSettings.Load(path).DeveloperMode);
    }

    [Fact]
    public void Realism_is_off_by_default_and_its_times_are_clamped()
    {
        Assert.False(new AppSettings().RealismBrakeGauges);

        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "RealismBrakeGauges": true, "BrakeGaugeApplySeconds": 0, "BrakeGaugeReleaseSeconds": 500 }""");

        var loaded = AppSettings.Load(path);
        Assert.True(loaded.RealismBrakeGauges);
        Assert.Equal(0.2, loaded.BrakeGaugeApplySeconds);
        Assert.Equal(20.0, loaded.BrakeGaugeReleaseSeconds);
    }
}
