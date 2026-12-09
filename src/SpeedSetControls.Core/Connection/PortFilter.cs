namespace SpeedSetControls.Core.Connection;

/// <summary>Decides which COM ports the app may open while looking for panels.</summary>
public static class PortFilter
{
    /// <summary>
    /// False if the port is on the ignore list; otherwise true when there is no allow list or the port is on it.
    /// Lists are separated by commas, semicolons or spaces and compared without regard to case.
    /// </summary>
    public static bool Allows(string port, string? allowed, string? ignored)
    {
        if (Parse(ignored).Contains(port))
            return false;

        var allow = Parse(allowed);
        return allow.Count == 0 || allow.Contains(port);
    }

    /// <summary>Splits a list such as "COM3, com4".</summary>
    public static HashSet<string> Parse(string? list) =>
        new((list ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
}
