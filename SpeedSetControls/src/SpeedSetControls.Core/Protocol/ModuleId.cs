namespace SpeedSetControls.Core.Protocol;

/// <summary>The three physical Arduino panels.</summary>
public enum ModuleId
{
    Left,
    Centre,
    Right
}

public static class ModuleIdExtensions
{
    /// <summary>Name used on the wire, e.g. <c>LEFT</c>.</summary>
    public static string ToWire(this ModuleId id) => id switch
    {
        ModuleId.Left => "LEFT",
        ModuleId.Centre => "CENTRE",
        ModuleId.Right => "RIGHT",
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null)
    };

    /// <summary>Parses a wire name (upper-case only).</summary>
    public static bool TryParseWire(string? text, out ModuleId id)
    {
        switch (text)
        {
            case "LEFT": id = ModuleId.Left; return true;
            case "CENTRE": id = ModuleId.Centre; return true;
            case "RIGHT": id = ModuleId.Right; return true;
            default: id = default; return false;
        }
    }
}
