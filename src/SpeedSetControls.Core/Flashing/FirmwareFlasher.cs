using System.IO;
using System.Text.RegularExpressions;

namespace SpeedSetControls.Core.Flashing;

/// <summary>What avrdude printed and how it ended.</summary>
public sealed record FlashProcessResult(int ExitCode, string Output);

/// <summary>
/// Everything the flasher needs from the machine: ports, avrdude, a clock. The real one is <see cref="WindowsFlashIo"/>;
/// tests use a scripted fake with a fake clock, so no waiting happens.
/// </summary>
public interface IFlashIo
{
    /// <summary>Time since the flash started. Delays advance it.</summary>
    TimeSpan Elapsed { get; }

    bool FileExists(string path);

    /// <summary>COM ports Windows lists right now.</summary>
    IReadOnlyList<string> GetPortNames();

    /// <summary>Opens the port at 1200 baud with DTR on and closes it, which resets a Pro Micro into its bootloader. Throws <see cref="IOException"/> when the port can't be opened.</summary>
    void TouchAt1200Baud(string port);

    Task<FlashProcessResult> RunAvrdudeAsync(string exe, IReadOnlyList<string> args, CancellationToken ct);

    /// <summary>
    /// One attempt to read the panel's ID line: opens the port at 115200 with DTR on, lets the board start, sends WHO and
    /// keeps PING going until an "ID ..." line arrives or about 3 s pass. Null if none came. Throws <see cref="IOException"/> if the port can't be opened.
    /// </summary>
    Task<string?> ReadIdLineAsync(string port, CancellationToken ct);

    Task DelayAsync(TimeSpan delay, CancellationToken ct);
}

/// <param name="Port">The panel's normal COM port (the one it uses when it is running, not the bootloader's).</param>
/// <param name="HexPath">The firmware file.</param>
/// <param name="AvrdudePath">avrdude.exe.</param>
/// <param name="AvrdudeConfPath">avrdude.conf, or null to let avrdude use its own.</param>
public sealed record FlashRequest(string Port, string HexPath, string AvrdudePath, string? AvrdudeConfPath);

/// <param name="Success">True when the firmware went onto the board (even if it did not answer WHO afterwards).</param>
/// <param name="Summary">One or two plain sentences for the person.</param>
/// <param name="IdLine">The board's "ID ..." reply, if it gave one.</param>
/// <param name="Warning">A mismatch worth shouting about (bench build on a real panel and so on), or null.</param>
/// <param name="Details">The tail of avrdude's output when it failed.</param>
public sealed record FlashResult(bool Success, string Summary, string? IdLine = null, string? Warning = null, string? Details = null);

/// <summary>
/// Flashes an ATmega32U4 Pro Micro (Caterina bootloader) through avrdude, following Grok's flash.ps1: touch the port at
/// 1200 baud, find the bootloader port that appears, run avrdude (retrying while the port is still busy), wait for the panel
/// to come back and ask it WHO. The 1200 baud touch is the one place the app opens a port at that speed, and only here.
/// </summary>
public sealed class FirmwareFlasher
{
    private static readonly TimeSpan TouchRetry = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan BootloaderWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AvrdudeWindow = TimeSpan.FromSeconds(9);
    private static readonly TimeSpan ReturnWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan IdWait = TimeSpan.FromSeconds(12);
    private const int TouchTries = 5;

    private readonly IFlashIo _io;

    public FirmwareFlasher(IFlashIo io)
    {
        _io = io;
    }

    public async Task<FlashResult> RunAsync(FlashRequest request, IProgress<string> progress, CancellationToken ct = default)
    {
        var port = FlashChecks.NormalisePort(request.Port);
        var hexName = Path.GetFileName(request.HexPath);

        if (string.IsNullOrWhiteSpace(port))
            return Fail("Pick the panel's COM port first.");
        if (!_io.FileExists(request.AvrdudePath))
            return Fail("I can't find avrdude (the flash program).", $"Looked for: {request.AvrdudePath}");
        if (!_io.FileExists(request.HexPath))
            return Fail("I can't find that firmware file.", request.HexPath);

        // 1. Flash mode: a 1200 baud touch makes the board reboot into its bootloader, which shows up as a NEW port.
        progress.Report("Step 1 of 3: putting the board into flash mode...");
        var before = Snapshot();

        var touched = false;
        for (var attempt = 1; attempt <= TouchTries && !touched; attempt++)
        {
            try
            {
                _io.TouchAt1200Baud(port);
                touched = true;
            }
            catch (IOException)
            {
                await _io.DelayAsync(TouchRetry, ct);
            }
        }

        if (!touched)
            return Fail($"I could not talk to {port}.", "Something else may be holding the port. Close any other program using it and try again.");

        string? bootPort = null;
        var started = _io.Elapsed;
        while (_io.Elapsed - started < BootloaderWait)
        {
            await _io.DelayAsync(PollEvery, ct);
            var fresh = Snapshot().Where(p => !before.Contains(p)).ToList();
            if (fresh.Count > 0)
            {
                bootPort = fresh[0];
                break;
            }
        }

        if (bootPort is null)
            return Fail("The board did not go into flash mode.", "Unplug the board, plug it back in, and try again.");
        progress.Report($"Flash mode port: {bootPort}");

        // 2. avrdude. The bootloader only waits about 8 s, and the first open is often refused, so keep trying for 9 s.
        progress.Report("Step 2 of 3: copying the firmware onto the board...");
        var args = FlashChecks.AvrdudeArguments(request, bootPort);
        var flashed = false;
        var lastOutput = "";
        var otherFailures = 0;
        started = _io.Elapsed;
        while (_io.Elapsed - started < AvrdudeWindow)
        {
            var run = await _io.RunAvrdudeAsync(request.AvrdudePath, args, ct);
            lastOutput = run.Output;
            if (run.ExitCode == 0)
            {
                flashed = true;
                break;
            }

            if (!FlashChecks.PortNotReady(run.Output) && ++otherFailures >= 3)
                break;
            await _io.DelayAsync(TouchRetry, ct);
        }

        if (!flashed)
            return Fail("The firmware did not copy onto the board.", Tail(lastOutput), "Unplug the board, plug it back in, and try again.");
        progress.Report("Firmware copied and checked. OK");

        // 3. Wait for the panel to come back, then ask who it is.
        progress.Report("Step 3 of 3: asking the board what firmware it has...");
        string? normalPort = null;
        started = _io.Elapsed;
        while (_io.Elapsed - started < ReturnWait)
        {
            await _io.DelayAsync(TimeSpan.FromMilliseconds(500), ct);
            var now = Snapshot();
            if (now.Contains(port))
            {
                normalPort = port;
                break;
            }

            var fresh = now.Where(p => !before.Contains(p) && p != bootPort).ToList();
            if (fresh.Count > 0)
            {
                normalPort = fresh[0];
                break;
            }
        }

        if (normalPort is null)
            return new FlashResult(true, "The firmware was copied OK, but the board did not come back, so I could not ask its name. Unplug and replug it if it seems stuck.");

        string? id = null;
        started = _io.Elapsed;
        while (id is null && _io.Elapsed - started < IdWait)
        {
            try
            {
                id = await _io.ReadIdLineAsync(normalPort, ct);
            }
            catch (IOException)
            {
                // port not ready yet: wait and try again
            }

            if (id is null)
                await _io.DelayAsync(TouchRetry, ct);
        }

        if (id is null)
            return new FlashResult(true, "The firmware was copied OK, but the board did not tell me its name (no answer to WHO).");

        return new FlashResult(true, $"Board says: {id}. Flashed file: {hexName}.", id, FlashChecks.IdWarning(hexName, id));
    }

    private HashSet<string> Snapshot() =>
        new(_io.GetPortNames().Select(FlashChecks.NormalisePort).Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase);

    private static FlashResult Fail(string summary, string? details = null, string? extra = null) =>
        new(false, extra is null ? summary : $"{summary} {extra}", Details: details);

    private static string Tail(string output) =>
        string.Join('\n', output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(8));
}

/// <summary>The pure parts: argument building, finding avrdude, and the bench-versus-real checks that guard against flashing the wrong build.</summary>
public static partial class FlashChecks
{
    public static string NormalisePort(string? port) => (port ?? "").Trim().ToUpperInvariant();

    /// <summary>avrdude wants \\.\COMn for ports above COM9.</summary>
    public static string BootloaderPortArgument(string port)
    {
        var digits = new string(port.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) && n >= 10 ? @"\\.\" + port : port;
    }

    public static IReadOnlyList<string> AvrdudeArguments(FlashRequest request, string bootPort)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.AvrdudeConfPath))
        {
            args.Add("-C");
            args.Add(request.AvrdudeConfPath!);
        }

        args.AddRange(new[]
        {
            "-p", "atmega32u4", "-c", "avr109", "-P", BootloaderPortArgument(bootPort), "-b", "57600", "-D",
            "-U", $"flash:w:{request.HexPath}:i"
        });
        return args;
    }

    /// <summary>True when avrdude's output says the port isn't ready yet, so trying again is worth it.</summary>
    public static bool PortNotReady(string output) =>
        output.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
        || output.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
        || output.Contains("could not open port", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Finds avrdude.exe in the Arduino IDE's package folder (the newest version), given the folders under it to search.
    /// avrdude.conf is expected in the etc folder beside bin. Returns null if nothing is found.
    /// </summary>
    public static (string Exe, string? Conf)? FindAvrdude(IEnumerable<string> toolRoots, Func<string, IEnumerable<string>> subfolders, Func<string, bool> fileExists)
    {
        foreach (var root in toolRoots)
        {
            foreach (var folder in subfolders(root).OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var exe = Path.Combine(folder, "bin", "avrdude.exe");
                if (!fileExists(exe))
                    continue;

                var conf = Path.Combine(folder, "etc", "avrdude.conf");
                return (exe, fileExists(conf) ? conf : null);
            }
        }

        return null;
    }

    /// <summary>"LEFT", "CENTRE", "RIGHT" or "PBC" if the hex file's name says so.</summary>
    public static string? PanelInName(string fileName)
    {
        foreach (var name in new[] { "LEFT", "CENTRE", "CENTER", "RIGHT", "PBC" })
        {
            if (fileName.Contains(name, StringComparison.OrdinalIgnoreCase))
                return name == "CENTER" ? "CENTRE" : name;
        }

        return null;
    }

    public static bool IsBenchName(string text) => text.Contains("bench", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A warning to show BEFORE flashing, when the panel that is online now doesn't fit the hex file: a real hex over a
    /// bench build (or the other way round), or a file for a different panel. Null when all is well or nothing is known.
    /// </summary>
    public static string? PreflashWarning(string hexFileName, string? onlineModule, string? onlineFirmware)
    {
        var parts = new List<string>();
        var hexPanel = PanelInName(hexFileName);
        if (hexPanel is not null && !string.IsNullOrEmpty(onlineModule) && !hexPanel.Equals(onlineModule, StringComparison.OrdinalIgnoreCase))
            parts.Add($"This port is the {onlineModule} panel but the file is for {hexPanel}.");

        if (!string.IsNullOrEmpty(onlineFirmware))
        {
            var fwBench = IsBenchName(onlineFirmware);
            var hexBench = IsBenchName(hexFileName);
            if (hexBench && !fwBench)
                parts.Add($"The panel is running a real build ({onlineFirmware}) but the file is a BENCH build.");
            else if (!hexBench && fwBench)
                parts.Add($"The panel is running a bench build ({onlineFirmware}) and the file is not.");
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>The same check after flashing, against the board's own "ID LEFT 0.3.1-bench 1" reply.</summary>
    public static string? IdWarning(string hexFileName, string idLine)
    {
        var parts = idLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return null;

        return PreflashWarning(hexFileName, parts[1], parts[2]);
    }
}
