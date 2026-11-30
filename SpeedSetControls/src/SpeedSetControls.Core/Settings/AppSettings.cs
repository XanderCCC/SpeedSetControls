using System.Text.Json;

namespace SpeedSetControls.Core.Settings;

/// <summary>What the app remembers between runs: which sim and panels were chosen, auto-connect, engineer mode.</summary>
public sealed class AppSettings
{
    /// <summary>0 test sim, 1 RailDriver (Classic), 2 Train Sim World.</summary>
    public int Backend { get; set; } = 2;

    /// <summary>0 none, 1 emulator, 2 USB panels.</summary>
    public int Panels { get; set; } = 1;

    /// <summary>Keep trying to connect to the sim in the background, and reconnect if it drops.</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>Sweep every gauge and light each lamp when a USB panel comes online.</summary>
    public bool SelfTest { get; set; } = true;

    /// <summary>Dial lights (speedometer, brake gauge) follow the sim. When false the manual switch decides.</summary>
    public bool DialLightsFollowSim { get; set; } = true;

    /// <summary>Manual dial light switch, used only when <see cref="DialLightsFollowSim"/> is false.</summary>
    public bool DialLightsManualOn { get; set; } = true;

    /// <summary>Brightness of the dial lights, 0..100 percent.</summary>
    public int DialLightBrightness { get; set; } = 100;

    /// <summary>Brightness of the button and indicator lamps, 0..100 percent. Only dimmable lamps respond.</summary>
    public int LampBrightness { get; set; } = 100;

    /// <summary>Show the engineer tools (live values, log, dump, record).</summary>
    public bool EngineerMode { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Reads the file. A missing, unreadable or damaged file gives the defaults; it never throws.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSettings();

            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            loaded.Backend = Math.Clamp(loaded.Backend, 0, 2);
            loaded.Panels = Math.Clamp(loaded.Panels, 0, 2);
            loaded.DialLightBrightness = Math.Clamp(loaded.DialLightBrightness, 0, 100);
            loaded.LampBrightness = Math.Clamp(loaded.LampBrightness, 0, 100);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>Writes the file, creating its folder. False if it could not be written (settings are a convenience).</summary>
    public bool Save(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
