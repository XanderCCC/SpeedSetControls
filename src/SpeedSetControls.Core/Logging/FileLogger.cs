using System.Text;

namespace SpeedSetControls.Core.Logging;

/// <summary>
/// Appends timestamped lines to one log file per run (<c>speedsetcontrols-yyyyMMdd-HHmmss.log</c>), flushing every line so the
/// file is complete even after a crash. Thread-safe. Keeps only the newest few files. Never throws from <see cref="Write"/>:
/// a full disk must not take the app down.
/// </summary>
public sealed class FileLogger : IDisposable
{
    private readonly object _gate = new();
    private readonly Func<DateTime> _now;
    private StreamWriter? _writer;

    public FileLogger(string directory, string prefix = "speedsetcontrols", int keepFiles = 20, Func<DateTime>? now = null)
    {
        _now = now ?? (() => DateTime.Now);
        System.IO.Directory.CreateDirectory(directory);
        Folder = directory;
        FilePath = Path.Combine(directory, $"{prefix}-{_now():yyyyMMdd-HHmmss}.log");
        _writer = new StreamWriter(
            new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
            new UTF8Encoding(false)) { AutoFlush = true };

        Prune(directory, prefix, Math.Max(1, keepFiles));
    }

    /// <summary>The folder holding the log files.</summary>
    public string Folder { get; }

    /// <summary>The file this run writes to.</summary>
    public string FilePath { get; }

    /// <summary>Writes one line: time, a short category such as TX, RX, SIM or APP, then the text.</summary>
    public void Write(string category, string text)
    {
        var flat = text.Replace("\r\n", " | ").Replace('\n', ' ').Replace('\r', ' ');
        var line = $"{_now():HH:mm:ss.fff} {category,-5} {flat}";

        lock (_gate)
        {
            if (_writer is null)
                return;

            try
            {
                _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
            {
                _writer = null; // give up quietly; the screen log still works
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Prune(string directory, string prefix, int keep)
    {
        try
        {
            var old = System.IO.Directory.GetFiles(directory, $"{prefix}-*.log")
                .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal)
                .Skip(keep);

            foreach (var file in old)
            {
                if (string.Equals(file, FilePath, StringComparison.OrdinalIgnoreCase))
                    continue;
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruning is housekeeping only.
        }
    }
}
