namespace SpeedSetControls.Core.Protocol;

/// <summary>Numbers shared by the PC app and the firmware. Keep in step with docs/PROTOCOL.md.</summary>
public static class ProtocolConstants
{
    public const int Version = 1;
    public const int BaudRate = 115200;

    /// <summary>Longest legal line, excluding the line terminator.</summary>
    public const int MaxLineLength = 96;

    public const int MaxNameLength = 24;

    public const int LedMin = 0;
    public const int LedMax = 255;

    /// <summary>Gauge positions are per-mille of full scale; firmware converts to motor steps.</summary>
    public const int GaugeMin = 0;
    public const int GaugeMax = 1000;

    public const int AnalogMin = 0;
    public const int AnalogMax = 1023;

    public static readonly TimeSpan HandshakeRetry = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(1);

    /// <summary>No PONG for this long means the link is dead. The firmware uses the same figure for its own watchdog.</summary>
    public static readonly TimeSpan LinkTimeout = TimeSpan.FromSeconds(3);
}
