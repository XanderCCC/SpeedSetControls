using System.IO.Ports;
using System.Text;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Connection;

/// <summary>A real USB serial port. 115200 8N1 with DTR asserted, as the Pro Micro needs. Never opened at 1200 baud.</summary>
public sealed class SerialModuleTransport : IModuleTransport
{
    private const int MaxBufferedChars = 512;

    private readonly string _portName;
    private readonly StringBuilder _buffer = new();
    private readonly object _writeLock = new();
    private SerialPort? _port;
    private int _closedRaised;

    public SerialModuleTransport(string portName)
    {
        _portName = portName;
    }

    public string Name => _portName;

    public bool IsOpen => _port?.IsOpen == true;

    public event Action<string>? LineReceived;

    public event Action<string>? Closed;

    public void Open()
    {
        var port = new SerialPort(_portName, ProtocolConstants.BaudRate, Parity.None, 8, StopBits.One)
        {
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 500,
            WriteTimeout = 250,
            Encoding = Encoding.ASCII,
            NewLine = "\n"
        };

        port.DataReceived += OnDataReceived;

        try
        {
            port.Open();
            port.DiscardInBuffer();
        }
        catch (Exception ex)
        {
            port.Dispose();
            throw new IOException($"Could not open {_portName}: {ex.Message}", ex);
        }

        _port = port;
    }

    public void SendLine(string line)
    {
        var port = _port ?? throw new InvalidOperationException($"{_portName} is not open.");

        try
        {
            lock (_writeLock)
                port.Write(line + "\n");
        }
        catch (Exception ex)
        {
            RaiseClosed($"write failed: {ex.Message}");
            throw;
        }
    }

    public void Close()
    {
        var port = _port;
        _port = null;
        if (port is null)
            return;

        Interlocked.Exchange(ref _closedRaised, 1); // our own close is not a "lost connection"
        port.DataReceived -= OnDataReceived;

        // Closing a port whose USB device has just been unplugged can hang, and closing it from inside its own DataReceived
        // handler deadlocks outright. So close on another thread and wait only a moment: the caller (which may be the screen)
        // never freezes, and a close that is stuck is simply left to finish by itself.
        var closer = Task.Run(() =>
        {
            try
            {
                if (port.IsOpen)
                    port.Close();
            }
            catch
            {
                // already gone
            }

            try
            {
                port.Dispose();
            }
            catch
            {
                // already gone
            }
        });
        closer.Wait(CloseWait);
    }

    private static readonly TimeSpan CloseWait = TimeSpan.FromMilliseconds(700);

    public void Dispose() => Close();

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        List<string>? lines = null;

        try
        {
            var text = ((SerialPort)sender).ReadExisting();
            lock (_buffer)
            {
                foreach (var c in text)
                {
                    if (c == '\n')
                    {
                        lines ??= new List<string>();
                        lines.Add(_buffer.ToString().TrimEnd('\r'));
                        _buffer.Clear();
                    }
                    else if (_buffer.Length < MaxBufferedChars)
                    {
                        _buffer.Append(c);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            RaiseClosed($"read failed: {ex.Message}");
            return;
        }

        if (lines is null)
            return;

        foreach (var line in lines)
            LineReceived?.Invoke(line);
    }

    private void RaiseClosed(string reason)
    {
        if (Interlocked.Exchange(ref _closedRaised, 1) == 0)
            Closed?.Invoke(reason);
    }
}
