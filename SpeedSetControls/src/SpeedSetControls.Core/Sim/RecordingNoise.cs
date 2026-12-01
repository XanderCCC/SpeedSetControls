namespace SpeedSetControls.Core.Sim;

/// <summary>Which sim controllers move on their own, so Record changes leaves them out and the ones the user operates stand out.</summary>
public static class RecordingNoise
{
    public static bool IsNoise(string name)
    {
        // TSW names are paths (CurrentDrivableActor/Node.Endpoint); judge by the last part.
        var slash = name.LastIndexOf('/');
        var leaf = slash < 0 ? name : name[(slash + 1)..];

        return IsClock(leaf)
            || name.StartsWith("AUD_", StringComparison.Ordinal)
            || name.StartsWith("IDU", StringComparison.Ordinal)
            || name.StartsWith("GSMR", StringComparison.Ordinal)
            || (name.StartsWith("My", StringComparison.Ordinal) && name != "MyHorn" && !name.Contains("AWS", StringComparison.Ordinal))
            || name is "Ammeter" or "Current" or "VirtualAmmeter" or "Adhesion" or "AuxAirPressure" or "SaveCount"
                or "CarSlider" or "DestinationControl";
    }

    /// <summary>The game clock and timers tick all the time and would appear in every recording.</summary>
    private static bool IsClock(string leaf) =>
        leaf.Contains("Time", StringComparison.OrdinalIgnoreCase)
        || leaf.Contains("Clock", StringComparison.OrdinalIgnoreCase)
        || leaf.Contains("Timer", StringComparison.OrdinalIgnoreCase);
}
