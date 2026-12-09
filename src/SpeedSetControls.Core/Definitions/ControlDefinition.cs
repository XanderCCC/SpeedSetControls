using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Definitions;

public enum ControlKind
{
    /// <summary>Momentary input, 0 = released, 1 = pressed.</summary>
    Button,
    /// <summary>Latching input, 0 = off, 1 = on.</summary>
    Switch,
    /// <summary>Multi-position input, 0..N-1.</summary>
    Selector,
    /// <summary>Raw 10-bit analogue input, 0..1023.</summary>
    Analog,
    /// <summary>LED or lamp output, 0..255 (0 = off; plain on/off lamps treat any non-zero as on).</summary>
    Led,
    /// <summary>Stepper gauge output, 0..1000 per-mille of full scale.</summary>
    Gauge
}

public enum ControlDirection
{
    /// <summary>Arduino → PC.</summary>
    Input,
    /// <summary>PC → Arduino.</summary>
    Output
}

/// <param name="Module">Which Arduino the control is wired to.</param>
/// <param name="Name">Unique wire name, e.g. <c>MASTER_KEY</c>.</param>
/// <param name="Label">Human-readable label for the emulator and debug window.</param>
/// <param name="Min">Lowest legal value.</param>
/// <param name="Max">Highest legal value.</param>
/// <param name="Positions">Labels for Selector positions (index = value), otherwise null.</param>
public sealed record ControlDefinition(
    ModuleId Module,
    string Name,
    ControlKind Kind,
    string Label,
    int Min,
    int Max,
    IReadOnlyList<string>? Positions)
{
    public ControlDirection Direction =>
        Kind is ControlKind.Led or ControlKind.Gauge ? ControlDirection.Output : ControlDirection.Input;

    public bool IsInput => Direction == ControlDirection.Input;
    public bool IsOutput => Direction == ControlDirection.Output;
}
