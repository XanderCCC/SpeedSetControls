using System.Text.Json;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Definitions;

/// <summary>
/// Every control on the desk, loaded from <c>panels.json</c>.
/// Names are unique across all four modules.
/// </summary>
public sealed class PanelCatalogue
{
    private const string ResourceName = "SpeedSetControls.Core.Definitions.panels.json";

    private readonly Dictionary<string, ControlDefinition> _byName;

    private PanelCatalogue(IReadOnlyList<ControlDefinition> controls)
    {
        Controls = controls;
        _byName = controls.ToDictionary(c => c.Name, StringComparer.Ordinal);
    }

    public IReadOnlyList<ControlDefinition> Controls { get; }

    public ControlDefinition? Find(string name) => _byName.GetValueOrDefault(name);

    public bool Contains(string name) => _byName.ContainsKey(name);

    public IEnumerable<ControlDefinition> ForModule(ModuleId module) => Controls.Where(c => c.Module == module);

    /// <summary>Loads the catalogue embedded in this assembly.</summary>
    public static PanelCatalogue LoadDefault()
    {
        using var stream = typeof(PanelCatalogue).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' not found.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    /// <summary>Parses and validates a catalogue. Throws <see cref="InvalidDataException"/> with a readable message.</summary>
    public static PanelCatalogue FromJson(string json)
    {
        FileModel? file;
        try
        {
            file = JsonSerializer.Deserialize<FileModel>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Catalogue JSON is invalid: {ex.Message}", ex);
        }

        if (file?.Controls is null || file.Controls.Count == 0)
            throw new InvalidDataException("Catalogue has no controls.");

        var result = new List<ControlDefinition>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < file.Controls.Count; i++)
        {
            var e = file.Controls[i];
            var where = $"controls[{i}] ({e.Name ?? "?"})";

            if (!ProtocolParser.IsValidName(e.Name))
                throw new InvalidDataException($"{where}: name must be 1-{ProtocolConstants.MaxNameLength} chars of A-Z, 0-9, _.");
            if (!seen.Add(e.Name!))
                throw new InvalidDataException($"{where}: duplicate control name.");
            if (!ModuleIdExtensions.TryParseWire(e.Module?.ToUpperInvariant(), out var module))
                throw new InvalidDataException($"{where}: module must be LEFT, CENTRE, RIGHT or PBC.");
            if (e.Kind is null || !Enum.TryParse<ControlKind>(e.Kind, ignoreCase: true, out var kind)
                || !Enum.IsDefined(kind))
                throw new InvalidDataException($"{where}: unknown kind '{e.Kind}'.");

            var (defMin, defMax) = kind switch
            {
                ControlKind.Button or ControlKind.Switch => (0, 1),
                ControlKind.Analog => (ProtocolConstants.AnalogMin, ProtocolConstants.AnalogMax),
                ControlKind.Led => (ProtocolConstants.LedMin, ProtocolConstants.LedMax),
                ControlKind.Gauge => (ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax),
                // Selector: derived from its position labels unless given explicitly.
                _ => (0, e.Positions is { Length: > 0 } ? e.Positions.Length - 1 : -1)
            };

            var min = e.Min ?? defMin;
            var max = e.Max ?? defMax;
            if (max < min)
                throw new InvalidDataException($"{where}: max ({max}) is below min ({min}); selectors need 'positions' or 'max'.");
            if (e.Positions is not null && e.Positions.Length != max - min + 1)
                throw new InvalidDataException($"{where}: {e.Positions.Length} positions given but range {min}..{max} has {max - min + 1} values.");

            result.Add(new ControlDefinition(module, e.Name!, kind, e.Label ?? e.Name!, min, max, e.Positions));
        }

        return new PanelCatalogue(result);
    }

    // JSON shape. Everything nullable so we can report missing fields ourselves.
    private sealed class FileModel
    {
        public List<ControlEntry>? Controls { get; set; }
    }

    private sealed class ControlEntry
    {
        public string? Module { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }
        public string? Label { get; set; }
        public int? Min { get; set; }
        public int? Max { get; set; }
        public string[]? Positions { get; set; }
    }
}
