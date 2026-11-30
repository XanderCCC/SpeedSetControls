using System.Globalization;

namespace SpeedSetControls.Core.Protocol;

public static class ProtocolFormatter
{
    /// <summary>Formats a message as a protocol line, without the line terminator.</summary>
    public static string Format(Message message) => message switch
    {
        IdentityMessage m => $"ID {m.Module.ToWire()} {m.Firmware} {Int(m.ProtocolVersion)}",
        InputMessage m => $"I {m.Control} {Int(m.Value)}",
        PongMessage => "PONG",
        ErrorMessage m => m.Detail.Length == 0 ? $"ERR {m.Code}" : $"ERR {m.Code} {SingleLine(m.Detail)}",
        LogMessage m => m.Text.Length == 0 ? "LOG" : $"LOG {SingleLine(m.Text)}",

        WhoCommand => "WHO",
        SyncCommand => "SYNC",
        LedCommand m => $"L {m.Control} {Int(m.Level)}",
        GaugeCommand m => $"G {m.Control} {Int(m.Position)}",
        AllOffCommand => "ALLOFF",
        HomeCommand => "HOME",
        PingCommand => "PING",

        _ => throw new ArgumentException($"Cannot format {message.GetType().Name}", nameof(message))
    };

    /// <summary>Formats a message and appends the <c>\n</c> terminator, ready to write to the port.</summary>
    public static string FormatLine(Message message) => Format(message) + "\n";

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string SingleLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ');
}
