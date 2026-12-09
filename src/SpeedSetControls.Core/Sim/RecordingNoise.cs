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
        // Reading a TSW "Function." endpoint calls that function. Anything that sets or handles something is an action, not a
        // reading: calling it blind (as Record changes did at its first read) can flip the train's state, such as the MCB closing
        // or opening. Never read these, in any mode.
        if (IsAction(name))
            return true;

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

    /// <summary>A function endpoint that does something when called (set, handle, add or remove a tag) rather than reporting a value.</summary>
    public static bool IsAction(string name)
    {
        var at = name.IndexOf(".Function.", StringComparison.Ordinal);
        if (at < 0)
            return false;

        var fn = name[(at + ".Function.".Length)..];
        return fn.StartsWith("Set", StringComparison.Ordinal)
            || fn.StartsWith("K2_Set", StringComparison.Ordinal)
            || fn.StartsWith("Handle", StringComparison.Ordinal)
            || fn.StartsWith("AddedTag", StringComparison.Ordinal)
            || fn.StartsWith("RemovedTag", StringComparison.Ordinal)
            || fn.StartsWith("Receive", StringComparison.Ordinal)
            || fn.StartsWith("On", StringComparison.Ordinal) && fn.Length > 2 && char.IsUpper(fn[2]);
    }

    /// <summary>The game clock and timers tick all the time and would appear in every recording.</summary>
    private static bool IsClock(string leaf) =>
        leaf.Contains("Time", StringComparison.OrdinalIgnoreCase)
        || leaf.Contains("Clock", StringComparison.OrdinalIgnoreCase)
        || leaf.Contains("Timer", StringComparison.OrdinalIgnoreCase);
}
