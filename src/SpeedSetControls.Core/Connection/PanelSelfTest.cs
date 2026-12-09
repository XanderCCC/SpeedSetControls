using SpeedSetControls.Core.Definitions;
using SpeedSetControls.Core.Mapping;
using SpeedSetControls.Core.Protocol;

namespace SpeedSetControls.Core.Connection;

/// <summary>
/// Power-on style check of the desk's outputs: every lamp is held on for two seconds, released, then a single lamp
/// runs along the list and back; then every gauge makes slow full sweeps of its range. Everything ends at zero.
/// </summary>
public static class PanelSelfTest
{
    private static readonly TimeSpan HoldLamps = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ChaseStep = TimeSpan.FromMilliseconds(60);
    private const int SweepCount = 2;
    private const int SweepSteps = 50;
    private static readonly TimeSpan SweepStep = TimeSpan.FromMilliseconds(70); // 50 steps = 3.5 s each way

    private static void SetGauges(IPanelOutput output, List<ControlDefinition> gauges, int step)
    {
        foreach (var gauge in gauges)
            output.SetOutput(gauge.Name, gauge.Min + (gauge.Max - gauge.Min) * step / SweepSteps);
    }

    /// <summary>Runs the sequence for one module, or for all of them when <paramref name="module"/> is null.</summary>
    /// <param name="delay">Pause between steps; tests pass a no-op so they run instantly.</param>
    public static async Task RunAsync(
        PanelCatalogue catalogue,
        IPanelOutput output,
        ModuleId? module,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        delay ??= Task.Delay;
        var controls = catalogue.Controls.Where(c => c.IsOutput && (module is null || c.Module == module)).ToList();
        var lamps = controls.Where(c => c.Kind == ControlKind.Led).ToList();
        var gauges = controls.Where(c => c.Kind == ControlKind.Gauge).ToList();

        if (lamps.Count == 0 && gauges.Count == 0)
            return; // nothing to light or move (the PBC has only inputs), so nothing to wait for

        try
        {
            // 1. every lamp held on for two seconds, then released
            foreach (var lamp in lamps)
                output.SetOutput(lamp.Name, lamp.Max);
            await delay(HoldLamps, cancellationToken);

            foreach (var lamp in lamps)
                output.SetOutput(lamp.Name, lamp.Min);
            await delay(TimeSpan.FromMilliseconds(500), cancellationToken);

            // 2. lamp sweep: one lamp at a time, out along the list and back again
            var order = lamps.Concat(Enumerable.Reverse(lamps).Skip(1)).ToList();
            foreach (var lamp in order)
            {
                output.SetOutput(lamp.Name, lamp.Max);
                await delay(ChaseStep, cancellationToken);
                output.SetOutput(lamp.Name, lamp.Min);
            }

            await delay(TimeSpan.FromMilliseconds(300), cancellationToken);

            // 3. gauges: slow full sweeps, up to full scale and back to zero, together
            for (var sweep = 0; sweep < SweepCount; sweep++)
            {
                for (var i = 1; i <= SweepSteps; i++)
                {
                    SetGauges(output, gauges, i);
                    await delay(SweepStep, cancellationToken);
                }

                await delay(TimeSpan.FromMilliseconds(400), cancellationToken);
                for (var i = SweepSteps - 1; i >= 0; i--)
                {
                    SetGauges(output, gauges, i);
                    await delay(SweepStep, cancellationToken);
                }

                await delay(TimeSpan.FromMilliseconds(400), cancellationToken);
            }
        }
        finally
        {
            // Cancelled or finished: leave nothing lit or deflected.
            foreach (var lamp in lamps)
                output.SetOutput(lamp.Name, lamp.Min);
            foreach (var gauge in gauges)
                output.SetOutput(gauge.Name, gauge.Min);
        }
    }
}
