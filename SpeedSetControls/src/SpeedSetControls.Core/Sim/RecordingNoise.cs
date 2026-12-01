namespace SpeedSetControls.Core.Sim;

/// <summary>Which sim controllers move on their own, so Record changes leaves them out and the ones the user operates stand out.</summary>
public static class RecordingNoise
{
    /// <param name="name">Controller name as the sim reports it.</param>
    /// <param name="noFilter">
    /// No-filter mode: keep audio, meters and the rest, so everything that moves is recorded. The clock and timers are still left out,
    /// since they tick constantly and say nothing about the cab.
    /// </param>
    public static bool IsNoise(string name, bool noFilter = false)
    {
        // TSW names are paths (CurrentDrivableActor/Node.Endpoint); judge by the last part.
        var slash = name.LastIndexOf('/');
        var leaf = slash < 0 ? name : name[(slash + 1)..];

        if (IsClock(leaf))
            return true;

        if (noFilter)
            return false;

        return name.StartsWith("AUD_", StringComparison.Ordinal)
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
