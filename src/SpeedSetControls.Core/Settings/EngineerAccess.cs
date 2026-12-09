namespace SpeedSetControls.Core.Settings;

/// <summary>
/// The code that unlocks the engineer tools (the deepest developer options). This only keeps clutter and accidents away from
/// ordinary users: the source is public, so it is not a secret.
/// </summary>
public static class EngineerAccess
{
    private const string Code = "134";

    public static bool IsValid(string? entered) => string.Equals((entered ?? "").Trim(), Code, StringComparison.Ordinal);
}
