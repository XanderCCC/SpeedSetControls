namespace SpeedSetControls.Core.Connection;

/// <summary>
/// A line-based channel to one panel: a USB serial port, or an in-memory pipe to the emulator.
/// Lines carry no terminator; the transport adds <c>\n</c> when sending and strips it when receiving.
/// </summary>
public interface IModuleTransport : IDisposable
{
    /// <summary>Port name or description, for logs.</summary>
    string Name { get; }

    bool IsOpen { get; }

    /// <summary>A complete line arrived. Raised on a background thread.</summary>
    event Action<string>? LineReceived;

    /// <summary>The other end went away (cable pulled, port vanished, write failed). Not raised for our own <see cref="Close"/>.</summary>
    event Action<string>? Closed;

    /// <summary>Opens the channel. Throws <see cref="IOException"/> with a readable message on failure.</summary>
    void Open();

    /// <summary>Sends one line. Throws if the channel is not open or the write fails.</summary>
    void SendLine(string line);

    /// <summary>Closes the channel quietly.</summary>
    void Close();
}
