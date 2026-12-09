namespace SpeedSetControls.Core.Connection;

/// <summary>
/// Two linked ends of an in-process "cable". Lines sent on one end are delivered, synchronously, to the other.
/// Used for the panel emulator and for tests; no real serial port involved.
/// </summary>
public sealed class InMemoryTransport : IModuleTransport
{
    private InMemoryTransport? _peer;
    private volatile bool _open;

    private InMemoryTransport(string name)
    {
        Name = name;
    }

    /// <summary>Creates the PC end and the module end of a cable.</summary>
    public static (InMemoryTransport Host, InMemoryTransport Device) CreatePair(string name)
    {
        var host = new InMemoryTransport(name);
        var device = new InMemoryTransport(name + " (module end)");
        host._peer = device;
        device._peer = host;
        return (host, device);
    }

    public string Name { get; }

    public bool IsOpen => _open;

    public event Action<string>? LineReceived;

    public event Action<string>? Closed;

    public void Open() => _open = true;

    public void SendLine(string line)
    {
        if (!_open)
            throw new InvalidOperationException($"{Name} is not open.");

        var peer = _peer;
        if (peer is null || !peer._open)
            return; // writing into a cable nobody is listening to: nothing arrives

        peer.LineReceived?.Invoke(line);
    }

    public void Close()
    {
        if (!_open)
            return;

        _open = false;
        _peer?.PeerClosed();
    }

    public void Dispose() => Close();

    private void PeerClosed()
    {
        if (!_open)
            return;

        _open = false;
        Closed?.Invoke("the other end closed the connection");
    }
}
