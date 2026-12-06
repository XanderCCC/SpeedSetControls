using System.Text.Json;
using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Mapping;

/// <summary>One link between a panel control and a sim controller.</summary>
/// <param name="Control">Panel control name from panels.json.</param>
/// <param name="Controller">Sim controller name, e.g. <c>MySpeedometerMPH</c>.</param>
/// <param name="Curve">Scaling. Inputs: panel value → sim value. Outputs: sim value → panel value. Null = pass through.</param>
/// <param name="Check">True when the mapping or its scaling is a guess that should be verified in game.</param>
/// <param name="Note">Free text shown in reports.</param>
/// <param name="Toggle">
/// For a momentary panel button driving a latching sim control: each press flips the sim value between 0 and the
/// pressed value (the curve's result for 1, default 1); releasing does nothing.
/// </param>
/// <param name="Chord">
/// Makes a button act only together with another one. The entry's writes are held at "pressed" while both buttons
/// are down and have been for the hold time, and drop back as soon as either is let go. Used for the doors: on the real
/// train Door Release must be held and All Release pressed with it before anything happens.
/// </param>
/// <param name="OrController">Outputs only: a second sim controller; the higher of the two readings is used (a lamp lit by either collector, say).</param>
/// <param name="AndController">Outputs only: a second sim controller; the lower of the two readings is used (a lamp lit only when both say so, such as both collectors' breakers open).</param>
/// <param name="HoldOffMs">Outputs only: once the panel value has been non-zero, a drop to 0 is held back this long, so a lamp rides over short flickers in the sim signal (rising is instant). 0 = off.</param>
/// <param name="Unit">Display unit of the sim value, such as <c>mph</c> or <c>bar</c>. Only the emulator shows it.</param>
/// <param name="Notches">Named sim values of a handle's detents. Only the emulator uses them, for its notch picker.</param>
public sealed record MappingEntry(
    string Control,
    string Controller,
    Curve? Curve,
    bool Check,
    string? Note,
    bool Toggle = false,
    string? Unit = null,
    IReadOnlyList<Notch>? Notches = null,
    ChordSpec? Chord = null,
    int HoldOffMs = 0,
    string? OrController = null,
    string? AndController = null);

/// <summary>The second button of a chord and how long both must be held before the sim is told.</summary>
public sealed record ChordSpec(string With, int HoldMs);

/// <summary>One detent of a handle: its name and the sim value that selects it.</summary>
public sealed record Notch(string Name, double Value);

/// <summary>
/// Lights inside the dials (speedometer, brake gauge). The sim only says when they may be on: while the controller named
/// by <paramref name="EnabledBy"/> reads 0.5 or more (null = always). On top of that the app has a software on/off
/// switch, so the lights are lit only when both agree.
/// </summary>
/// <param name="EnabledBy">Sim controller that enables the lights, such as the master key. Null = no sim condition.</param>
/// <param name="Controls">Panel lamps these rules drive.</param>
/// <param name="Level">Brightness sent when lit, 1..255.</param>
/// <param name="Note">Free text.</param>
public sealed record DialLightsSpec(string? EnabledBy, IReadOnlyList<string> Controls, int Level, string? Note);

/// <summary>Lamps that all light while one sim controller reads 0.5 or more (the AWS self-test lights the three TPWS lamps), on top of their own rules.</summary>
public sealed record LampTestSpec(string Controller, IReadOnlyList<string> Lamps, string? Note);

/// <summary>A panel control deliberately left without a sim controller, with the reason.</summary>
public sealed record UnmappedNote(string Control, string? Note);

public enum IssueSeverity
{
    Info,
    Warning,
    Error
}

public sealed record MappingIssue(IssueSeverity Severity, string Message);

/// <summary>The contents of sim-mapping.json.</summary>
public sealed class MappingConfig
{
    public const int DefaultPollHz = 20;

    /// <summary>How long both buttons of a chord must be held when the mapping doesn't say.</summary>
    public const int DefaultChordHoldMs = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private MappingConfig(
        int pollHz,
        string? railDriverDllPath,
        string? tswBaseUrl,
        string? tswKeyFile,
        IReadOnlyList<MappingEntry> entries,
        IReadOnlyList<UnmappedNote> unmapped,
        DialLightsSpec? dialLights = null,
        IReadOnlyList<string>? alwaysOn = null,
        IReadOnlyList<string>? isolatedWhenZero = null,
        LampTestSpec? lampTest = null,
        IReadOnlyList<string>? requiresControllers = null,
        IReadOnlyList<string>? isolatedWhenOn = null)
    {
        IsolatedWhenOn = isolatedWhenOn ?? Array.Empty<string>();
        RequiresControllers = requiresControllers ?? Array.Empty<string>();
        LampTest = lampTest;
        IsolatedWhenZero = isolatedWhenZero ?? Array.Empty<string>();
        DialLights = dialLights;
        AlwaysOn = alwaysOn ?? Array.Empty<string>();
        PollHz = pollHz;
        RailDriverDllPath = railDriverDllPath;
        TswBaseUrl = tswBaseUrl;
        TswKeyFile = tswKeyFile;
        Entries = entries;
        Unmapped = unmapped;
    }

    /// <summary>How often sim values are read and pushed to the panels.</summary>
    public int PollHz { get; }

    /// <summary>Optional location of raildriver64.dll (file or folder). Null = search the usual places.</summary>
    public string? RailDriverDllPath { get; }

    /// <summary>Address of TSW's HTTP API. Null = http://127.0.0.1:31270.</summary>
    public string? TswBaseUrl { get; }

    /// <summary>Full path of TSW's CommAPIKey.txt. Null = look in Documents\My Games.</summary>
    public string? TswKeyFile { get; }

    public IReadOnlyList<MappingEntry> Entries { get; }

    public IReadOnlyList<UnmappedNote> Unmapped { get; }

    /// <summary>How the dial lights are driven, or null when the mapping has none.</summary>
    public DialLightsSpec? DialLights { get; }

    /// <summary>Lamps the app keeps lit whenever the sim is connected, for signals the sim does not provide (the Line lamp in Classic).</summary>
    public IReadOnlyList<string> AlwaysOn { get; }

    /// <summary>Sim controllers that read 0 while a safety system (AWS, DSD) is isolated. Any one of them lights the Safety systems isolated lamp, on top of the desk being off.</summary>
    public IReadOnlyList<string> IsolatedWhenZero { get; }

    /// <summary>Sim controllers that read 1 while a safety system (TPWS) is isolated. Like <see cref="IsolatedWhenZero"/> the other way round.</summary>
    public IReadOnlyList<string> IsolatedWhenOn { get; }

    /// <summary>TSW only: sim controllers a train must have for this file to be picked automatically. A train that has them prefers this file over the general ones.</summary>
    public IReadOnlyList<string> RequiresControllers { get; }

    /// <summary>Lamps lit together while a sim controller says a self-test is running, or null.</summary>
    public LampTestSpec? LampTest { get; }

    public static MappingConfig Load(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Parses the file. Throws <see cref="InvalidDataException"/> with a readable message.</summary>
    public static MappingConfig FromJson(string json)
    {
        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            var hint = ex.Message.Contains("escap", StringComparison.OrdinalIgnoreCase)
                ? " Tip: in JSON a Windows path needs doubled backslashes (E:\\\\SteamLibrary\\\\...) or forward slashes (E:/SteamLibrary/...)."
                : string.Empty;
            throw new InvalidDataException($"Mapping JSON is invalid: {ex.Message}{hint}", ex);
        }

        if (file is null)
            throw new InvalidDataException("Mapping file is empty.");

        var pollHz = file.Settings?.PollHz ?? DefaultPollHz;
        if (pollHz < 1 || pollHz > 100)
            throw new InvalidDataException($"settings.pollHz must be 1..100 (got {pollHz}).");

        var dllPath = string.IsNullOrWhiteSpace(file.Settings?.RailDriverDllPath)
            ? null
            : file.Settings!.RailDriverDllPath!.Trim();

        // "D:\temp\new" is valid JSON but silently turns \t and \n into a tab and a newline.
        if (dllPath is not null && dllPath.Any(char.IsControl))
            throw new InvalidDataException(
                "settings.railDriverDllPath contains a control character. In JSON a Windows path needs doubled backslashes " +
                "(D:\\\\Games\\\\...) or forward slashes (D:/Games/...); a single backslash before t, n, b, f or r is read as a tab, newline and so on.");

        var entries = new List<MappingEntry>();
        var list = file.Mappings ?? new List<EntryModel>();
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            var where = $"mappings[{i}] ({e.Control ?? "?"})";

            if (!ProtocolParser.IsValidName(e.Control))
                throw new InvalidDataException($"{where}: 'control' must be a panel control name (A-Z, 0-9, _).");
            if (string.IsNullOrWhiteSpace(e.Controller))
                throw new InvalidDataException($"{where}: 'controller' is missing.");

            Curve? curve = null;
            if (e.Curve is not null)
            {
                if (!Curve.TryCreate(e.Curve, out curve, out var error))
                    throw new InvalidDataException($"{where}: bad curve: {error}.");
            }

            ChordSpec? chord = null;
            if (e.Chord is not null)
            {
                if (!ProtocolParser.IsValidName(e.Chord.With))
                    throw new InvalidDataException($"{where}: chord needs a 'with' panel control name (A-Z, 0-9, _).");

                var holdMs = e.Chord.HoldMs ?? DefaultChordHoldMs;
                if (holdMs < 0 || holdMs > 10_000)
                    throw new InvalidDataException($"{where}: chord holdMs must be 0..10000 (got {holdMs}).");
                if (e.Toggle == true)
                    throw new InvalidDataException($"{where}: 'chord' and 'toggle' can't be used together.");

                chord = new ChordSpec(e.Chord.With!, holdMs);
            }

            var holdOff = e.HoldOffMs ?? 0;
            if (holdOff < 0 || holdOff > 60_000)
                throw new InvalidDataException($"{where}: holdOffMs must be 0..60000 (got {holdOff}).");
            entries.Add(new MappingEntry(e.Control!, e.Controller.Trim(), curve, e.Check ?? false, e.Note, e.Toggle ?? false,
                string.IsNullOrWhiteSpace(e.Unit) ? null : e.Unit.Trim(),
                e.Notches?.Where(n => !string.IsNullOrWhiteSpace(n.Name) && double.IsFinite(n.Value))
                    .Select(n => new Notch(n.Name!.Trim(), n.Value)).ToList(),
                chord,
                holdOff,
                string.IsNullOrWhiteSpace(e.OrController) ? null : e.OrController.Trim(),
                string.IsNullOrWhiteSpace(e.AndController) ? null : e.AndController.Trim()));
        }

        var unmapped = new List<UnmappedNote>();
        foreach (var u in file.Unmapped ?? new List<UnmappedModel>())
        {
            if (!ProtocolParser.IsValidName(u.Control))
                throw new InvalidDataException($"unmapped entry has a bad control name '{u.Control}'.");
            unmapped.Add(new UnmappedNote(u.Control!, u.Note));
        }

        var tswBaseUrl = string.IsNullOrWhiteSpace(file.Settings?.TswBaseUrl) ? null : file.Settings!.TswBaseUrl!.Trim();
        var tswKeyFile = string.IsNullOrWhiteSpace(file.Settings?.TswKeyFile) ? null : file.Settings!.TswKeyFile!.Trim();
        if (tswKeyFile is not null && tswKeyFile.Any(char.IsControl))
            throw new InvalidDataException(
                "settings.tswKeyFile contains a control character. In JSON a Windows path needs doubled backslashes or forward slashes.");

        DialLightsSpec? dial = null;
        if (file.DialLights is not null)
        {
            var d = file.DialLights;
            var names = d.Controls ?? new List<string>();
            if (names.Count == 0)
                throw new InvalidDataException("dialLights needs a 'controls' list of lamp names.");
            foreach (var n in names)
                if (!ProtocolParser.IsValidName(n))
                    throw new InvalidDataException($"dialLights: '{n}' is not a panel control name (A-Z, 0-9, _).");

            var level = d.Level ?? 255;
            if (level < 1 || level > 255)
                throw new InvalidDataException($"dialLights.level must be 1..255 (got {level}).");

            dial = new DialLightsSpec(
                string.IsNullOrWhiteSpace(d.EnabledBy) ? null : d.EnabledBy.Trim(), names.ToList(), level, d.Note);
        }

        var alwaysOn = (file.AlwaysOn ?? new List<string>()).Select(n => n.Trim()).ToList();
        foreach (var n in alwaysOn)
            if (!ProtocolParser.IsValidName(n))
                throw new InvalidDataException($"alwaysOn: '{n}' is not a panel control name (A-Z, 0-9, _).");

        LampTestSpec? lampTest = null;
        if (file.LampTest is { } lt && !string.IsNullOrWhiteSpace(lt.Controller))
        {
            var lamps = (lt.Lamps ?? new List<string>()).Select(n => n.Trim()).ToList();
            foreach (var n in lamps)
                if (!ProtocolParser.IsValidName(n))
                    throw new InvalidDataException($"lampTest: '{n}' is not a panel control name (A-Z, 0-9, _).");
            lampTest = new LampTestSpec(lt.Controller.Trim(), lamps, lt.Note);
        }

        return new MappingConfig(pollHz, dllPath, tswBaseUrl, tswKeyFile, entries, unmapped, dial, alwaysOn,
            (file.IsolatedWhenZero ?? new List<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToList(),
            lampTest,
            (file.RequiresControllers ?? new List<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToList(),
            (file.IsolatedWhenOn ?? new List<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToList());
    }

    /// <summary>
    /// Checks the mapping against the panel catalogue and, if given, the controllers the sim actually has.
    /// Errors mean the mapping can't work; warnings mean part of it won't; info lists things to review.
    /// </summary>
    public IReadOnlyList<MappingIssue> Validate(PanelCatalogue catalogue, IEnumerable<string>? simControllers = null)
    {
        var issues = new List<MappingIssue>();
        var sim = simControllers is null ? null : new HashSet<string>(simControllers, StringComparer.Ordinal);
        var outputsSeen = new HashSet<string>(StringComparer.Ordinal);
        var mapped = new HashSet<string>(StringComparer.Ordinal);

        foreach (var e in Entries)
        {
            var control = catalogue.Find(e.Control);
            if (control is null)
            {
                issues.Add(new MappingIssue(IssueSeverity.Error, $"Mapping refers to unknown panel control '{e.Control}'."));
                continue;
            }

            mapped.Add(e.Control);

            if (e.Toggle && control.Kind != ControlKind.Button)
                issues.Add(new MappingIssue(IssueSeverity.Error,
                    $"{e.Control}: 'toggle' only makes sense on a Button (this is a {control.Kind})."));

            if (e.Chord is not null)
            {
                if (control.Kind != ControlKind.Button)
                    issues.Add(new MappingIssue(IssueSeverity.Error,
                        $"{e.Control}: 'chord' only makes sense on a Button (this is a {control.Kind})."));

                var partner = catalogue.Find(e.Chord.With);
                if (partner is null)
                    issues.Add(new MappingIssue(IssueSeverity.Error,
                        $"{e.Control}: chord partner '{e.Chord.With}' is not a panel control."));
                else if (partner.Kind != ControlKind.Button)
                    issues.Add(new MappingIssue(IssueSeverity.Error,
                        $"{e.Control}: chord partner '{e.Chord.With}' must be a Button (it is a {partner.Kind})."));
                else if (e.Chord.With == e.Control)
                    issues.Add(new MappingIssue(IssueSeverity.Error,
                        $"{e.Control}: a button can't be its own chord partner."));
            }

            if (control.IsOutput && !outputsSeen.Add(e.Control))
                issues.Add(new MappingIssue(IssueSeverity.Error,
                    $"Output '{e.Control}' is mapped more than once; only one sim controller can drive it."));

            if (sim is not null && !sim.Contains(e.Controller))
                issues.Add(new MappingIssue(IssueSeverity.Warning,
                    $"{e.Control}: the sim has no controller named '{e.Controller}'."));

            if (e.Check)
                issues.Add(new MappingIssue(IssueSeverity.Info,
                    $"{e.Control} -> {e.Controller}: check in game. {e.Note}".TrimEnd()));
        }

        if (DialLights is not null)
        {
            foreach (var name in DialLights.Controls)
            {
                var lamp = catalogue.Find(name);
                if (lamp is null)
                    issues.Add(new MappingIssue(IssueSeverity.Error, $"dialLights refers to unknown panel control '{name}'."));
                else if (lamp.Kind != ControlKind.Led)
                    issues.Add(new MappingIssue(IssueSeverity.Error, $"dialLights: {name} must be an Led (it is a {lamp.Kind})."));
                else if (!mapped.Add(name))
                    issues.Add(new MappingIssue(IssueSeverity.Error, $"{name} is both mapped and listed in dialLights."));
            }

            if (sim is not null && DialLights.EnabledBy is not null && !sim.Contains(DialLights.EnabledBy))
                issues.Add(new MappingIssue(IssueSeverity.Warning,
                    $"dialLights: the sim has no controller named '{DialLights.EnabledBy}', so the dial lights stay off."));
        }

        foreach (var name in AlwaysOn)
        {
            var lamp = catalogue.Find(name);
            if (lamp is null)
                issues.Add(new MappingIssue(IssueSeverity.Error, $"alwaysOn refers to unknown panel control '{name}'."));
            else if (lamp.Kind != ControlKind.Led)
                issues.Add(new MappingIssue(IssueSeverity.Error, $"alwaysOn: {name} must be an Led (it is a {lamp.Kind})."));
            else if (!mapped.Add(name))
                issues.Add(new MappingIssue(IssueSeverity.Error, $"{name} is both mapped and listed in alwaysOn."));
        }

        foreach (var control in catalogue.Controls)
        {
            if (mapped.Contains(control.Name))
                continue;

            var note = Unmapped.FirstOrDefault(u => u.Control == control.Name)?.Note;
            issues.Add(new MappingIssue(IssueSeverity.Info, $"{control.Name}: no sim controller mapped. {note}".TrimEnd()));
        }

        return issues;
    }

    // JSON shapes. Everything nullable so missing fields are reported with a useful message.
    private sealed class FileModel
    {
        public SettingsModel? Settings { get; set; }
        public List<EntryModel>? Mappings { get; set; }
        public List<UnmappedModel>? Unmapped { get; set; }
        public DialLightsModel? DialLights { get; set; }
        public List<string>? AlwaysOn { get; set; }
        public List<string>? IsolatedWhenZero { get; set; }
        public LampTestModel? LampTest { get; set; }
        public List<string>? RequiresControllers { get; set; }
        public List<string>? IsolatedWhenOn { get; set; }
    }

    private sealed class LampTestModel
    {
        public string? Controller { get; set; }
        public List<string>? Lamps { get; set; }
        public string? Note { get; set; }
    }

    private sealed class DialLightsModel
    {
        public string? EnabledBy { get; set; }
        public List<string>? Controls { get; set; }
        public int? Level { get; set; }
        public string? Note { get; set; }
    }

    private sealed class SettingsModel
    {
        public int? PollHz { get; set; }
        public string? RailDriverDllPath { get; set; }
        public string? TswBaseUrl { get; set; }
        public string? TswKeyFile { get; set; }
    }

    private sealed class EntryModel
    {
        public string? Control { get; set; }
        public string? Controller { get; set; }
        public double[][]? Curve { get; set; }
        public bool? Check { get; set; }
        public string? Note { get; set; }
        public bool? Toggle { get; set; }
        public ChordModel? Chord { get; set; }
        public string? Unit { get; set; }
        public int? HoldOffMs { get; set; }
        public string? OrController { get; set; }
        public string? AndController { get; set; }
        public List<NotchModel>? Notches { get; set; }
    }

    private sealed class ChordModel
    {
        public string? With { get; set; }
        public int? HoldMs { get; set; }
    }

    private sealed class NotchModel
    {
        public string? Name { get; set; }
        public double Value { get; set; }
    }

    private sealed class UnmappedModel
    {
        public string? Control { get; set; }
        public string? Note { get; set; }
    }
}
