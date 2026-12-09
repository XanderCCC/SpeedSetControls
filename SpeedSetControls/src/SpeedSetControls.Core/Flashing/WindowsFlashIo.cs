using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;

namespace SpeedSetControls.Core.Flashing;

/// <summary>The real ports, avrdude process and clock for <see cref="FirmwareFlasher"/>.</summary>
public sealed class WindowsFlashIo : IFlashIo
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public TimeSpan Elapsed => _clock.Elapsed;

    public bool FileExists(string path) => File.Exists(path);

    public IReadOnlyList<string> GetPortNames()
    {
        try
        {
            return SerialPort.GetPortNames();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public void TouchAt1200Baud(string port)
    {
        try
        {
            using var serial = new SerialPort(port, 1200) { DtrEnable = true };
            serial.Open();
            Thread.Sleep(200);
            serial.Close();
        }
        catch (Exception ex) when (ex is not IOException)
        {
            throw new IOException($"Could not open {port}: {ex.Message}", ex);
        }
    }

    public async Task<FlashProcessResult> RunAvrdudeAsync(string exe, IReadOnlyList<string> args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
            info.ArgumentList.Add(a);

        using var process = new Process { StartInfo = info };
        var output = new StringBuilder();
        void Add(object _, DataReceivedEventArgs e)
        {
            if (e.Data is not null)
                lock (output)
                    output.AppendLine(e.Data);
        }

        process.OutputDataReceived += Add;
        process.ErrorDataReceived += Add;

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new FlashProcessResult(-1, $"Could not start avrdude: {ex.Message}");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // already gone
            }

            ct.ThrowIfCancellationRequested();
            return new FlashProcessResult(-1, "avrdude took too long and was stopped.");
        }

        process.WaitForExit(); // flushes the output handlers
        lock (output)
            return new FlashProcessResult(process.ExitCode, output.ToString());
    }

    public async Task<string?> ReadIdLineAsync(string port, CancellationToken ct)
    {
        using var serial = new SerialPort(port, 115200, Parity.None, 8, StopBits.One)
        {
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 300,
            WriteTimeout = 500,
            NewLine = "\n",
            Encoding = Encoding.ASCII,
        };

        try
        {
            serial.Open();
        }
        catch (Exception ex)
        {
            throw new IOException($"Could not open {port}: {ex.Message}", ex);
        }

        try
        {
            await Task.Delay(1500, ct); // the board needs a moment to start
            serial.Write("WHO\n");

            var text = new StringBuilder();
            var end = Stopwatch.StartNew();
            var lastPing = Stopwatch.StartNew();
            while (end.Elapsed < TimeSpan.FromSeconds(3))
            {
                string chunk;
                try
                {
                    chunk = serial.ReadExisting();
                }
                catch
                {
                    chunk = "";
                }

                if (chunk.Length > 0)
                {
                    text.Append(chunk);
                    foreach (var line in text.ToString().Split('\n'))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("ID ", StringComparison.Ordinal))
                            return t;
                    }
                }

                if (lastPing.Elapsed >= TimeSpan.FromMilliseconds(1500))
                {
                    try
                    {
                        serial.Write("PING\n"); // the firmware goes fail-safe after 3 s of silence
                    }
                    catch
                    {
                        // keep listening
                    }

                    lastPing.Restart();
                }

                await Task.Delay(200, ct);
            }

            return null;
        }
        finally
        {
            try
            {
                serial.Close();
            }
            catch
            {
                // already gone
            }
        }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, ct);
}
