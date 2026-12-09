using SpeedSetControls.Core.Flashing;

namespace SpeedSetControls.Core.Tests;

public class FirmwareFlasherTests
{
    /// <summary>Scripted machine with a fake clock: delays only move the clock.</summary>
    private sealed class FakeIo : IFlashIo
    {
        public TimeSpan Elapsed { get; private set; }
        public List<string> Ports { get; } = new() { "COM3" };
        public bool TouchFails { get; set; }
        public bool BootloaderAppears { get; set; } = true;
        public bool PanelReturns { get; set; } = true;
        public string? Id { get; set; } = "ID LEFT 0.3.1 1";
        public Queue<FlashProcessResult> Avrdude { get; } = new();
        public int AvrdudeRuns { get; private set; }
        public List<string> LastArgs { get; } = new();
        public string BootPort { get; set; } = "COM4";

        private bool _touched;
        private bool _flashed;

        public bool FileExists(string path) => true;

        public IReadOnlyList<string> GetPortNames() => Ports.ToArray();

        public void TouchAt1200Baud(string port)
        {
            if (TouchFails)
                throw new System.IO.IOException("busy");
            _touched = true;
            Ports.Remove(port);
            if (BootloaderAppears)
                Ports.Add(BootPort);
        }

        public Task<FlashProcessResult> RunAvrdudeAsync(string exe, IReadOnlyList<string> args, CancellationToken ct)
        {
            AvrdudeRuns++;
            LastArgs.Clear();
            LastArgs.AddRange(args);
            var result = Avrdude.Count > 0 ? Avrdude.Dequeue() : new FlashProcessResult(0, "ok");
            if (result.ExitCode == 0)
            {
                _flashed = true;
                Ports.Remove(BootPort);
                if (PanelReturns)
                    Ports.Add("COM3");
            }

            return Task.FromResult(result);
        }

        public Task<string?> ReadIdLineAsync(string port, CancellationToken ct) => Task.FromResult(_touched && _flashed ? Id : null);

        public Task DelayAsync(TimeSpan delay, CancellationToken ct)
        {
            Elapsed += delay;
            return Task.CompletedTask;
        }
    }

    private static readonly FlashRequest Request = new("COM3", @"C:\fw\left-0.3.1.hex", @"C:\avr\bin\avrdude.exe", @"C:\avr\etc\avrdude.conf");

    private static Task<FlashResult> Run(FakeIo io, FlashRequest? request = null) =>
        new FirmwareFlasher(io).RunAsync(request ?? Request, new Progress<string>(_ => { }));

    [Fact]
    public async Task Happy_path_flashes_and_reads_the_id()
    {
        var io = new FakeIo();
        var result = await Run(io);

        Assert.True(result.Success);
        Assert.Equal("ID LEFT 0.3.1 1", result.IdLine);
        Assert.Null(result.Warning);
        Assert.Equal(1, io.AvrdudeRuns);
        Assert.Contains("COM4", io.LastArgs);
        Assert.Contains("atmega32u4", io.LastArgs);
    }

    [Fact]
    public async Task No_new_port_fails_without_running_avrdude()
    {
        var io = new FakeIo { BootloaderAppears = false };
        var result = await Run(io);

        Assert.False(result.Success);
        Assert.Equal(0, io.AvrdudeRuns);
    }

    [Fact]
    public async Task Touch_that_cannot_open_the_port_fails()
    {
        var io = new FakeIo { TouchFails = true };
        var result = await Run(io);

        Assert.False(result.Success);
        Assert.Equal(0, io.AvrdudeRuns);
    }

    [Fact]
    public async Task Access_denied_is_retried_until_it_works()
    {
        var io = new FakeIo();
        io.Avrdude.Enqueue(new FlashProcessResult(1, "avrdude: ser_open(): can't open device: Access is denied."));
        io.Avrdude.Enqueue(new FlashProcessResult(1, "could not open port"));
        var result = await Run(io);

        Assert.True(result.Success);
        Assert.Equal(3, io.AvrdudeRuns);
    }

    [Fact]
    public async Task A_real_avrdude_error_gives_up_after_three_tries()
    {
        var io = new FakeIo();
        for (var i = 0; i < 10; i++)
            io.Avrdude.Enqueue(new FlashProcessResult(1, "avrdude: verification error"));
        var result = await Run(io);

        Assert.False(result.Success);
        Assert.Equal(3, io.AvrdudeRuns);
        Assert.Contains("verification error", result.Details);
    }

    [Fact]
    public async Task Board_that_never_returns_still_counts_as_flashed()
    {
        var io = new FakeIo { PanelReturns = false };
        var result = await Run(io);

        Assert.True(result.Success);
        Assert.Null(result.IdLine);
    }

    [Fact]
    public async Task Board_that_does_not_answer_WHO_still_counts_as_flashed()
    {
        var io = new FakeIo { Id = null };
        var result = await Run(io);

        Assert.True(result.Success);
        Assert.Null(result.IdLine);
    }

    [Fact]
    public async Task Bench_firmware_on_a_real_hex_name_warns_after_flashing()
    {
        var io = new FakeIo { Id = "ID LEFT 0.3.1-bench 1" };
        var result = await Run(io);

        Assert.True(result.Success);
        Assert.NotNull(result.Warning);
    }

    [Theory]
    [InlineData("COM3", "COM3")]
    [InlineData("COM12", @"\\.\COM12")]
    public void High_port_numbers_use_the_device_path(string port, string expected) =>
        Assert.Equal(expected, FlashChecks.BootloaderPortArgument(port));

    [Fact]
    public void Preflash_warns_on_wrong_panel_and_bench_mismatch()
    {
        Assert.Null(FlashChecks.PreflashWarning("left-0.3.1.hex", "LEFT", "0.3.0"));
        Assert.Contains("RIGHT", FlashChecks.PreflashWarning("right.hex", "LEFT", "0.3.0"));
        Assert.Contains("BENCH", FlashChecks.PreflashWarning("left-bench.hex", "LEFT", "0.3.0"));
        Assert.Contains("bench build", FlashChecks.PreflashWarning("left.hex", "LEFT", "0.3.0-bench"));
        Assert.Null(FlashChecks.PreflashWarning("left.hex", null, null));
    }

    [Fact]
    public void FindAvrdude_picks_the_newest_version_with_its_conf()
    {
        var files = new HashSet<string>
        {
            System.IO.Path.Combine("root", "6.3.0", "bin", "avrdude.exe"),
            System.IO.Path.Combine("root", "7.2.0", "bin", "avrdude.exe"),
            System.IO.Path.Combine("root", "7.2.0", "etc", "avrdude.conf"),
        };
        var found = FlashChecks.FindAvrdude(new[] { "root" },
            _ => new[] { System.IO.Path.Combine("root", "6.3.0"), System.IO.Path.Combine("root", "7.2.0") },
            files.Contains);

        Assert.NotNull(found);
        Assert.Contains("7.2.0", found!.Value.Exe);
        Assert.NotNull(found.Value.Conf);
        Assert.Null(FlashChecks.FindAvrdude(new[] { "root" }, _ => Array.Empty<string>(), _ => false));
    }
}
