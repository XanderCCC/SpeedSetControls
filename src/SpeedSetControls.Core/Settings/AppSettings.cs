using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Settings;

/// <summary>The travel of one gauge needle, in per-mille of the dial the firmware drives (0 to 1000).</summary>
public sealed class GaugeTrim
{
    /// <summary>Panel position where the needle sits on the printed zero.</summary>
    public int Zero { get; set; }

    /// <summary>Panel position where the needle sits on the printed full-scale mark.</summary>
    public int Full { get; set; } = ProtocolConstants.GaugeMax;
}

/// <summary>What the app remembers between runs. Stored in settings.json beside the exe.</summary>
public sealed class AppSettings
{
    /// <summary>Number of detents on the power/brake handle (E, B3, B2, B1, off, P1 to P4).</summary>
    public const int HandleDetentCount = 9;

    // ---- General ----

    private const int CurrentVersion = 1;

    /// <summary>Which version of the app wrote the file. A file without one is from before Automatic sim detection existed.</summary>
    public int? SettingsVersion { get; set; }

    /// <summary>0 automatic (finds the running sim), 1 RailDriver (Classic), 2 Train Sim World, 3 test sim (developer mode).</summary>
    public int Backend { get; set; } = 0;

    /// <summary>0 none, 1 emulator, 2 USB panels.</summary>
    public int Panels { get; set; } = 2;

    public bool StartWithWindows { get; set; }

    public bool StartMinimised { get; set; }

    /// <summary>Close the app once a safe shutdown has finished.</summary>
    public bool CloseAfterShutdown { get; set; }

    /// <summary>Developer mode: shows the live values, log, dump and record tools. (Stored as "EngineerMode" so older settings files still work.)</summary>
    [JsonPropertyName("EngineerMode")]
    public bool DeveloperMode { get; set; }

    /// <summary>The engineer code has been entered (Settings > General). Only has an effect while Developer mode is on.</summary>
    public bool EngineerUnlocked { get; set; }

    /// <summary>Developer mode on and the engineer code entered: the deepest tools are shown.</summary>
    [JsonIgnore]
    public bool Engineer => DeveloperMode && EngineerUnlocked;

    // ---- Realism (all off by default) ----

    /// <summary>Give the main reservoir and brake cylinder needles weight: they chase the sim's value at a limited speed.</summary>
    public bool RealismBrakeGauges { get; set; }

    /// <summary>Seconds for the brake gauge needles to rise across the full scale (brake applying, pressure building).</summary>
    public double BrakeGaugeApplySeconds { get; set; } = 3.0;

    /// <summary>Seconds for the brake gauge needles to fall across the full scale (brake releasing).</summary>
    public double BrakeGaugeReleaseSeconds { get; set; } = 5.0;

    /// <summary>Brake hold only works below the limit speed, like the real train.</summary>
    public bool RealismBrakeHoldLimit { get; set; }

    /// <summary>Brake hold speed limit in mph (the real 375 is about 3; the Armstrong model allows 6).</summary>
    public double BrakeHoldLimitMph { get; set; } = 3.0;

    /// <summary>Drive the main reservoir needle from a built-in model when the sim has none.</summary>
    public bool RealismSimulatedReservoir { get; set; }

    /// <summary>A faint waver and the odd junction kick on the speedometer needle.</summary>
    public bool RealismSpeedoWaver { get; set; }

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximised { get; set; }

    // ---- Simulator (blank = use what the mapping file says) ----

    public string TswBaseUrl { get; set; } = "";
    public string TswKeyFile { get; set; } = "";
    public string RailDriverDllPath { get; set; } = "";

    /// <summary>Mapping file name, such as sim-mapping-tsw.json. Blank = choose automatically.</summary>
    public string MappingFile { get; set; } = "";

    // ---- Panels ----

    /// <summary>Sweep every gauge and light each lamp when a USB panel comes online.</summary>
    public bool SelfTest { get; set; } = true;

    /// <summary>Only look for panels on these COM ports (comma separated). Blank = every port.</summary>
    public string AllowedPorts { get; set; } = "";

    /// <summary>Never open these COM ports (comma separated).</summary>
    public string IgnoredPorts { get; set; } = "";

    /// <summary>How long Door Release and the release button must be held together.</summary>
    public int DoorHoldMs { get; set; } = 1000;

    // ---- Lights ----

    /// <summary>Dial lights (speedometer, brake gauge) follow the sim. When false the manual switch decides.</summary>
    public bool DialLightsFollowSim { get; set; } = true;

    /// <summary>Manual dial light switch, used only when <see cref="DialLightsFollowSim"/> is false.</summary>
    public bool DialLightsManualOn { get; set; } = true;

    /// <summary>Brightness of the button and indicator lamps, 0..100 percent. Only dimmable lamps respond.</summary>
    public int LampBrightness { get; set; } = 100;

    // ---- Calibration ----

    public bool HandleInvert { get; set; }

    /// <summary>Ignore handle movements smaller than this many counts (0..1023 scale). Steadies a noisy pot.</summary>
    public int HandleDeadband { get; set; }

    /// <summary>Raw handle value at each detent, in order E, B3, B2, B1, off, P1..P4. Empty = straight line.</summary>
    public int[] HandleDetents { get; set; } = Array.Empty<int>();

    /// <summary>Needle end stops by gauge control name. Missing = full travel.</summary>
    public Dictionary<string, GaugeTrim> GaugeTrims { get; set; } = new(StringComparer.Ordinal);

    // ---- Logs ----

    /// <summary>Folder for log files. Blank = a logs folder beside the exe.</summary>
    public string LogFolder { get; set; } = "";

    /// <summary>avrdude.exe for the Firmware tab (developer mode). Empty = look in the Arduino IDE's folder.</summary>
    public string FlashAvrdudePath { get; set; } = "";

    /// <summary>The last firmware .hex chosen on the Firmware tab.</summary>
    public string FlashHexPath { get; set; } = "";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Reads the file. A missing, unreadable or damaged file gives the defaults; it never throws.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new AppSettings();

            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            loaded.Normalise();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>Puts every value in range and replaces missing text and lists, so a hand-edited file can't break the app.</summary>
    public void Normalise()
    {
        // Settings saved before Automatic existed hold an old simulator choice (Test sim or one fixed sim): start from Automatic once.
        if (SettingsVersion is null)
            Backend = 0;
        SettingsVersion = CurrentVersion;

        Backend = Math.Clamp(Backend, 0, 3);
        Panels = Math.Clamp(Panels, 0, 2);
        LampBrightness = Math.Clamp(LampBrightness, 0, 100);
        DoorHoldMs = Math.Clamp(DoorHoldMs, 0, 5000);
        HandleDeadband = Math.Clamp(HandleDeadband, 0, 100);
        BrakeHoldLimitMph = Math.Clamp(double.IsFinite(BrakeHoldLimitMph) ? BrakeHoldLimitMph : 3.0, 0.5, 20);
        BrakeGaugeApplySeconds = ClampSeconds(BrakeGaugeApplySeconds, 3.0);
        BrakeGaugeReleaseSeconds = ClampSeconds(BrakeGaugeReleaseSeconds, 5.0);

        TswBaseUrl ??= "";
        TswKeyFile ??= "";
        RailDriverDllPath ??= "";
        MappingFile ??= "";
        AllowedPorts ??= "";
        IgnoredPorts ??= "";
        LogFolder ??= "";
        FlashAvrdudePath ??= "";
        FlashHexPath ??= "";

        if (HandleDetents is null || HandleDetents.Length != HandleDetentCount)
            HandleDetents = Array.Empty<int>();
        else
            HandleDetents = HandleDetents.Select(v => Math.Clamp(v, ProtocolConstants.AnalogMin, ProtocolConstants.AnalogMax)).ToArray();

        GaugeTrims ??= new Dictionary<string, GaugeTrim>(StringComparer.Ordinal);
        foreach (var key in GaugeTrims.Keys.ToList())
        {
            var trim = GaugeTrims[key];
            if (trim is null)
            {
                GaugeTrims.Remove(key);
                continue;
            }

            trim.Zero = Math.Clamp(trim.Zero, ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax);
            trim.Full = Math.Clamp(trim.Full, ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax);
            if (trim.Zero == trim.Full)
                GaugeTrims.Remove(key); // a needle with no travel is a typo, not a wish
        }
    }

    private static double ClampSeconds(double value, double fallback) =>
        double.IsNaN(value) || double.IsInfinity(value) ? fallback : Math.Clamp(value, 0.2, 20.0);

    /// <summary>Copies every setting from <paramref name="other"/> (used to restore the defaults).</summary>
    public void CopyFrom(AppSettings other)
    {
        foreach (var property in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.CanRead && property.CanWrite)
                property.SetValue(this, property.GetValue(other));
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
            SettingsVersion = CurrentVersion;
            File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
