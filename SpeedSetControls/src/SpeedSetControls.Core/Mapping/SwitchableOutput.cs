namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// A panel output whose target can be changed while the sim bridge keeps running: the desk (panels) and the sim connect
/// independently. With no target, outputs are discarded.
/// </summary>
public sealed class SwitchableOutput : IPanelOutput
{
    private volatile IPanelOutput? _target;

    /// <summary>Where outputs go now, or null to discard them.</summary>
    public IPanelOutput? Target
    {
        get => _target;
        set => _target = value;
    }

    public void SetOutput(string control, int value) => _target?.SetOutput(control, value);
}
