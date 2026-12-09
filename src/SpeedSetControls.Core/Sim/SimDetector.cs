using System.Diagnostics;
using System.Net.Sockets;

namespace SpeedSetControls.Core.Sim;

/// <summary>Which sim is running on this PC.</summary>
public enum DetectedSim
{
    None = 0,
    Classic = 1,
    TrainSimWorld = 2,
}

/// <summary>
/// Works out which sim is running, so the app can connect to it without being told. Train Sim World is recognised by its
/// HTTP API answering on its port (the API has to be on anyway); Train Simulator Classic by its RailWorks process.
/// </summary>
public static class SimDetector
{
    public const string DefaultTswAddress = "http://127.0.0.1:31270";

    /// <summary>Process names (no .exe) of Train Simulator Classic.</summary>
    public static readonly string[] ClassicProcessNames = { "RailWorks64", "RailWorks" };

    /// <summary>The pure decision. TSW wins if both look alive, since its API only answers when the game is ready.</summary>
    public static DetectedSim Decide(bool tswApiReachable, IEnumerable<string> runningProcessNames)
    {
        if (tswApiReachable)
            return DetectedSim.TrainSimWorld;

        var classic = runningProcessNames.Any(name =>
            ClassicProcessNames.Any(c => string.Equals(c, Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase)));
        return classic ? DetectedSim.Classic : DetectedSim.None;
    }

    /// <summary>Looks at this PC right now. Quick (well under a second); never throws.</summary>
    public static async Task<DetectedSim> DetectAsync(string? tswBaseUrl, CancellationToken ct = default)
    {
        var tsw = await TcpReachableAsync(string.IsNullOrWhiteSpace(tswBaseUrl) ? DefaultTswAddress : tswBaseUrl.Trim(), ct);
        string[] names;
        try
        {
            names = Process.GetProcesses().Select(p =>
            {
                try
                {
                    return p.ProcessName;
                }
                catch
                {
                    return "";
                }
                finally
                {
                    p.Dispose();
                }
            }).ToArray();
        }
        catch
        {
            names = Array.Empty<string>();
        }

        return Decide(tsw, names);
    }

    /// <summary>The host and port in an address like http://127.0.0.1:31270, or null if it isn't one.</summary>
    public static (string Host, int Port)? ParseAddress(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            return null;
        return (uri.Host, uri.Port);
    }

    private static async Task<bool> TcpReachableAsync(string address, CancellationToken ct)
    {
        if (ParseAddress(address) is not { } target)
            return false;

        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(400));
            await client.ConnectAsync(target.Host, target.Port, timeout.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
