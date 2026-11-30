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
        Assert.False(settings.EngineerMode);
    }

    [Fact]
    public void Settings_round_trip_through_the_file()
    {
        var path = TempFile();
        var saved = new AppSettings { Backend = 1, Panels = 2, AutoConnect = false, EngineerMode = true };

        Assert.True(saved.Save(path));
        var loaded = AppSettings.Load(path);

        Assert.Equal(1, loaded.Backend);
        Assert.Equal(2, loaded.Panels);
        Assert.False(loaded.AutoConnect);
        Assert.True(loaded.EngineerMode);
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
    public void Brightness_is_clamped_and_dial_lights_default_to_following_the_sim()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "DialLightBrightness": 250, "LampBrightness": -5 }""");

        var settings = AppSettings.Load(path);

        Assert.Equal(100, settings.DialLightBrightness);
        Assert.Equal(0, settings.LampBrightness);
        Assert.True(settings.DialLightsFollowSim);
    }
}
