using SpeedSetControls.Core.Logging;

namespace SpeedSetControls.Core.Tests;

public class FileLoggerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "speedsetcontrols-logtests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Writes_timestamped_lines_and_flattens_newlines()
    {
        var time = new DateTime(2026, 11, 30, 9, 5, 7, 123);
        string path;
        using (var log = new FileLogger(Path.Combine(_dir, "sub"), now: () => time))
        {
            path = log.FilePath;
            log.Write("TX", "WHO");
            log.Write("APP", "two\nlines");
        }

        Assert.EndsWith("speedsetcontrols-20261130-090507.log", path);
        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Equal("09:05:07.123 TX    WHO", lines[0]);
        Assert.Equal("09:05:07.123 APP   two lines", lines[1]);
    }

    [Fact]
    public void Keeps_only_the_newest_files()
    {
        Directory.CreateDirectory(_dir);
        for (var day = 1; day <= 5; day++)
            File.WriteAllText(Path.Combine(_dir, $"speedsetcontrols-2026110{day}-000000.log"), "old");

        using var log = new FileLogger(_dir, keepFiles: 3, now: () => new DateTime(2026, 11, 30, 12, 0, 0));

        var names = Directory.GetFiles(_dir).Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal(3, names.Count);
        Assert.Contains("speedsetcontrols-20261130-120000.log", names);
        Assert.Contains("speedsetcontrols-20261105-000000.log", names);
        Assert.DoesNotContain("speedsetcontrols-20261101-000000.log", names);
    }

    [Fact]
    public void Writing_after_dispose_is_ignored()
    {
        var log = new FileLogger(_dir);
        log.Dispose();

        log.Write("APP", "late"); // must not throw
    }
}
