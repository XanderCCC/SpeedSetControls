using SpeedSetControls.Core.Definitions;

namespace SpeedSetControls.Core.Mapping;

/// <summary>A sim → panel link, resolved against the catalogue.</summary>
public sealed record OutputBinding(ControlDefinition Control, string Controller, Curve? Curve, string? Unit = null, int HoldOffMs = 0, string? OrController = null, string? AndController = null);

/// <summary>
/// A value to write to a sim controller. With <paramref name="Toggle"/> the bridge reads the controller and writes
/// 0 if it is already at <paramref name="Value"/>, otherwise <paramref name="Value"/>.
/// </summary>
public readonly record struct SimWrite(string Controller, double Value, bool Toggle = false);

/// <summary>
/// Pure translation between panel values and sim values using the mapping. No I/O, no threads.
/// Panel inputs fan out to one or more sim writes; each sim value drives at most one panel output.
/// </summary>
public sealed class SimMapper
{
    private readonly Dictionary<string, List<MappingEntry>> _inputs = new(StringComparer.Ordinal);
    private readonly List<MappingEntry> _chords = new();

    public SimMapper(PanelCatalogue catalogue, MappingConfig config)
    {
        var outputs = new List<OutputBinding>();
        var outputNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in config.Entries)
        {
            var control = catalogue.Find(entry.Control)
                ?? throw new InvalidDataException($"Mapping refers to unknown panel control '{entry.Control}'.");

            if (control.IsInput)
            {
                if (!_inputs.TryGetValue(entry.Control, out var list))
                    _inputs[entry.Control] = list = new List<MappingEntry>();
                list.Add(entry);
                if (entry.Chord is not null)
                    _chords.Add(entry);
            }
            else
            {
                if (!outputNames.Add(entry.Control))
                    throw new InvalidDataException($"Output '{entry.Control}' is mapped more than once.");
                outputs.Add(new OutputBinding(control, entry.Controller, entry.Curve, entry.Unit, entry.HoldOffMs, entry.OrController, entry.AndController));
            }
        }

        Outputs = outputs;
        DialLights = config.DialLights;
        AlwaysOn = config.AlwaysOn;
        IsolatedWhenZero = config.IsolatedWhenZero;
        LampTest = config.LampTest;
        IsolatedWhenOn = config.IsolatedWhenOn;
    }

    /// <summary>Sim controllers that read 1 while a safety system is isolated.</summary>
    public IReadOnlyList<string> IsolatedWhenOn { get; }

    /// <summary>Lamps lit together while a self-test runs, or null.</summary>
    public LampTestSpec? LampTest { get; }

    /// <summary>Sim controllers that read 0 while a safety system is isolated.</summary>
    public IReadOnlyList<string> IsolatedWhenZero { get; }

    /// <summary>Dial light rules from the mapping, or null.</summary>
    public DialLightsSpec? DialLights { get; }

    /// <summary>Lamps kept lit while the sim is connected.</summary>
    public IReadOnlyList<string> AlwaysOn { get; }

    /// <summary>Mapping entries that only act while two buttons are held together. The bridge times these.</summary>
    public IReadOnlyList<MappingEntry> Chords => _chords;

    /// <summary>The sim write for a chord becoming active (both buttons held long enough) or inactive.</summary>
    public SimWrite ChordWrite(MappingEntry entry, bool active)
    {
        var panelValue = active ? 1 : 0;
        var value = entry.Curve is null ? panelValue : entry.Curve.Evaluate(panelValue);
        return new SimWrite(entry.Controller, value);
    }

    /// <summary>The first mapping entry for a panel input, or null. The emulator uses it for notch names.</summary>
    public MappingEntry? FindInput(string control) =>
        _inputs.TryGetValue(control, out var entries) && entries.Count > 0 ? entries[0] : null;

    /// <summary>How many named detents a handle's mapping lists (0 if none).</summary>
    public int NotchCount(string control) => FindInput(control)?.Notches?.Count ?? 0;

    /// <summary>The sim write that selects detent <paramref name="index"/> of a handle, or null if there is no such detent.</summary>
    public SimWrite? NotchWrite(string control, int index)
    {
        var entry = FindInput(control);
        if (entry?.Notches is not { } notches || index < 0 || index >= notches.Count)
            return null;

        return new SimWrite(entry.Controller, notches[index].Value);
    }

    /// <summary>Everything that flows sim → panel (LEDs, lamps, gauges).</summary>
    public IReadOnlyList<OutputBinding> Outputs { get; }

    /// <summary>Sim writes caused by a panel input changing. Empty if the control isn't mapped.</summary>
    public IReadOnlyList<SimWrite> TranslateInput(string control, int panelValue)
    {
        if (!_inputs.TryGetValue(control, out var entries))
            return Array.Empty<SimWrite>();

        var writes = new List<SimWrite>(entries.Count);
        foreach (var entry in entries)
        {
            if (entry.Chord is not null)
                continue; // timed by the bridge, see Chords

            if (entry.Toggle)
            {
                // Only the press counts; the release is ignored.
                if (panelValue == 0)
                    continue;

                var on = entry.Curve is null ? 1 : entry.Curve.Evaluate(1);
                writes.Add(new SimWrite(entry.Controller, on, Toggle: true));
                continue;
            }

            double value = entry.Curve is null ? panelValue : entry.Curve.Evaluate(panelValue);
            writes.Add(new SimWrite(entry.Controller, value));
        }

        return writes;
    }

    /// <summary>
    /// Converts a sim value to the integer sent to the panel, clamped to the control's range.
    /// Without a curve a LED is on (255) at 0.5 or above and off below it, which suits 0/1 lamps;
    /// a gauge passes the value straight through, so give gauges a curve.
    /// </summary>
    public int TranslateOutput(OutputBinding binding, double simValue)
    {
        double value;
        if (binding.Curve is not null)
            value = binding.Curve.Evaluate(simValue);
        else if (binding.Control.Kind == ControlKind.Led)
            value = simValue >= 0.5 ? binding.Control.Max : binding.Control.Min;
        else
            value = simValue;

        if (double.IsNaN(value) || double.IsInfinity(value))
            value = binding.Control.Min;

        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(rounded, binding.Control.Min, binding.Control.Max);
    }
}
