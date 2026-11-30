using CabDesk.Core.Connection;
using CabDesk.Core.Definitions;
using CabDesk.Core.Mapping;
using CabDesk.Core.Protocol;

namespace CabDesk.Core.Tests;

public class PanelSelfTestTests
{
    private sealed class Recorder : IPanelOutput
    {
        public List<(string Control, int Value)> Calls { get; } = new();

        public void SetOutput(string control, int value) => Calls.Add((control, value));
    }

    private static readonly PanelCatalogue Catalogue = PanelCatalogue.LoadDefault();
    private static Task NoDelay(TimeSpan _, CancellationToken __) => Task.CompletedTask;

    [Fact]
    public async Task Every_lamp_and_gauge_is_driven_to_full_and_ends_at_zero()
    {
        var output = new Recorder();

        await PanelSelfTest.RunAsync(Catalogue, output, null, CancellationToken.None, NoDelay);

        foreach (var control in Catalogue.Controls.Where(c => c.IsOutput))
        {
            var calls = output.Calls.Where(c => c.Control == control.Name).ToList();
            Assert.Contains(calls, c => c.Value == control.Max);
            Assert.Equal(control.Min, calls[^1].Value);
        }
    }

    [Fact]
    public async Task Only_the_chosen_module_is_touched()
    {
        var output = new Recorder();

        await PanelSelfTest.RunAsync(Catalogue, output, ModuleId.Centre, CancellationToken.None, NoDelay);

        Assert.NotEmpty(output.Calls);
        Assert.All(output.Calls, c => Assert.Equal(ModuleId.Centre, Catalogue.Find(c.Control)!.Module));
    }

    [Fact]
    public async Task Cancelling_part_way_still_leaves_everything_at_zero()
    {
        var output = new Recorder();
        using var cts = new CancellationTokenSource();
        var steps = 0;

        Task CancelAfterFew(TimeSpan _, CancellationToken token)
        {
            if (++steps == 5)
                cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => PanelSelfTest.RunAsync(Catalogue, output, null, cts.Token, CancelAfterFew));

        foreach (var control in Catalogue.Controls.Where(c => c.IsOutput))
            Assert.Equal(control.Min, output.Calls.Last(c => c.Control == control.Name).Value);
    }
}
