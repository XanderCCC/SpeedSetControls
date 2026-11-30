using System.Globalization;

namespace SpeedSetControls.Core.Protocol;

/// <summary>
/// Outcome of parsing one line. Three states:
/// <list type="bullet">
/// <item><see cref="IsOk"/> – a message was parsed.</item>
/// <item><see cref="IsIgnored"/> – blank line or <c>#</c> comment; nothing to do.</item>
/// <item>otherwise <see cref="Error"/> says what was wrong with the line.</item>
/// </list>
/// </summary>
public readonly record struct ParseResult(Message? Message, string? Error)
{
    public bool IsOk => Message is not null;
    public bool IsIgnored => Message is null && Error is null;

    public static ParseResult Ok(Message message) => new(message, null);
    public static ParseResult Fail(string error) => new(null, error);
    public static ParseResult Ignored => new(null, null);
}

public static class ProtocolParser
{
    /// <summary>Parse a line sent by an Arduino (what the PC receives).</summary>
    public static ParseResult ParseModuleLine(string? line) => Parse(line, fromModule: true);

    /// <summary>Parse a line sent by the PC (what an Arduino, or the emulator, receives).</summary>
    public static ParseResult ParseHostLine(string? line) => Parse(line, fromModule: false);

    /// <summary>Control names: 1..24 characters of A-Z, 0-9 and underscore.</summary>
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > ProtocolConstants.MaxNameLength)
            return false;
        foreach (var c in name)
        {
            var ok = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
            if (!ok) return false;
        }
        return true;
    }

    private static ParseResult Parse(string? raw, bool fromModule)
    {
        if (raw is null) return ParseResult.Ignored;

        var line = raw.Trim(); // also strips a trailing '\r'
        if (line.Length == 0 || line[0] == '#') return ParseResult.Ignored;

        if (line.Length > ProtocolConstants.MaxLineLength)
            return ParseResult.Fail($"line too long ({line.Length} > {ProtocolConstants.MaxLineLength})");

        var space = line.IndexOf(' ');
        var verb = space < 0 ? line : line[..space];
        var rest = space < 0 ? string.Empty : line[(space + 1)..].Trim();
        var args = rest.Length == 0
            ? Array.Empty<string>()
            : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return fromModule ? ParseModuleVerb(verb, rest, args) : ParseHostVerb(verb, args);
    }

    private static ParseResult ParseModuleVerb(string verb, string rest, string[] args)
    {
        switch (verb)
        {
            case "ID":
            {
                if (args.Length != 3)
                    return ParseResult.Fail("ID needs 3 arguments: <module> <firmware> <protocol>");
                if (!ModuleIdExtensions.TryParseWire(args[0], out var module))
                    return ParseResult.Fail($"unknown module '{args[0]}'");
                if (!TryInt(args[2], out var protocol))
                    return ParseResult.Fail($"bad protocol version '{args[2]}'");
                return ParseResult.Ok(new IdentityMessage(module, args[1], protocol));
            }

            case "I":
            {
                if (args.Length != 2)
                    return ParseResult.Fail("I needs 2 arguments: <control> <value>");
                if (!IsValidName(args[0]))
                    return ParseResult.Fail($"bad control name '{args[0]}'");
                if (!TryInt(args[1], out var value))
                    return ParseResult.Fail($"bad value '{args[1]}'");
                return ParseResult.Ok(new InputMessage(args[0], value));
            }

            case "PONG":
                return args.Length == 0
                    ? ParseResult.Ok(new PongMessage())
                    : ParseResult.Fail("PONG takes no arguments");

            case "ERR":
            {
                if (args.Length < 1)
                    return ParseResult.Fail("ERR needs a code");
                if (!IsValidName(args[0]))
                    return ParseResult.Fail($"bad error code '{args[0]}'");
                var detail = rest.Length > args[0].Length ? rest[args[0].Length..].Trim() : string.Empty;
                return ParseResult.Ok(new ErrorMessage(args[0], detail));
            }

            case "LOG":
                return ParseResult.Ok(new LogMessage(rest));

            default:
                return ParseResult.Fail($"unknown module message '{verb}'");
        }
    }

    private static ParseResult ParseHostVerb(string verb, string[] args)
    {
        switch (verb)
        {
            case "WHO": return NoArgs(verb, args, new WhoCommand());
            case "SYNC": return NoArgs(verb, args, new SyncCommand());
            case "ALLOFF": return NoArgs(verb, args, new AllOffCommand());
            case "HOME": return NoArgs(verb, args, new HomeCommand());
            case "PING": return NoArgs(verb, args, new PingCommand());

            case "L":
            {
                var r = NameAndValue("L", args, ProtocolConstants.LedMin, ProtocolConstants.LedMax, out var name, out var level);
                return r ?? ParseResult.Ok(new LedCommand(name, level));
            }

            case "G":
            {
                var r = NameAndValue("G", args, ProtocolConstants.GaugeMin, ProtocolConstants.GaugeMax, out var name, out var pos);
                return r ?? ParseResult.Ok(new GaugeCommand(name, pos));
            }

            default:
                return ParseResult.Fail($"unknown command '{verb}'");
        }
    }

    private static ParseResult NoArgs(string verb, string[] args, Message message) =>
        args.Length == 0 ? ParseResult.Ok(message) : ParseResult.Fail($"{verb} takes no arguments");

    /// <summary>Validates "&lt;NAME&gt; &lt;int in range&gt;". Returns a failure, or null when the out values are good.</summary>
    private static ParseResult? NameAndValue(string verb, string[] args, int min, int max, out string name, out int value)
    {
        name = string.Empty;
        value = 0;

        if (args.Length != 2)
            return ParseResult.Fail($"{verb} needs 2 arguments: <control> <value>");
        if (!IsValidName(args[0]))
            return ParseResult.Fail($"bad control name '{args[0]}'");
        if (!TryInt(args[1], out value))
            return ParseResult.Fail($"bad value '{args[1]}'");
        if (value < min || value > max)
            return ParseResult.Fail($"value {value} out of range {min}..{max}");

        name = args[0];
        return null;
    }

    private static bool TryInt(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
