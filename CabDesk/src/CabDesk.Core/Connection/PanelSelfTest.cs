using CabDesk.Core.Definitions;
using CabDesk.Core.Mapping;
using CabDesk.Core.Protocol;

namespace CabDesk.Core.Connection;

/// <summary>
/// Power-on style check of the desk's outputs: every lamp lights together, every gauge sweeps full scale and back,
/// then the lamps chase one at a time so a dead or mis-wired one stands out. Everything ends at zero.
/// </summary>
public static class PanelSelfTest
{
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

        try
        {
            // 1. all lamps on together
            foreach (var lamp in lamps)
                output.SetOutput(lamp.Name, lamp.Max);
            await delay(TimeSpan.FromMilliseconds(900), cancellationToken);

            foreach (var lamp in lamps)
                output.SetOutput(lamp.Name, lamp.Min);

            // 2. gauges sweep up and back down together
            const int steps = 20;
            for (var i = 1; i <= steps; i++)
            {
                foreach (var gauge in gauges)
                    output.SetOutput(gauge.Name, gauge.Min + (gauge.Max - gauge.Min) * i / steps);
                await delay(TimeSpan.FromMilliseconds(60), cancellationToken);
            }

            await delay(TimeSpan.FromMilliseconds(300), cancellationToken);
            for (var i = steps - 1; i >= 0; i--)
            {
                foreach (var gauge in gauges)
                    output.SetOutput(gauge.Name, gauge.Min + (gauge.Max - gauge.Min) * i / steps);
                await delay(TimeSpan.FromMilliseconds(60), cancellationToken);
            }

            // 3. lamp chase, one at a time
            foreach (var lamp in lamps)
            {
                output.SetOutput(lamp.Name, lamp.Max);
                await delay(TimeSpan.FromMilliseconds(150), cancellationToken);
                output.SetOutput(lamp.Name, lamp.Min);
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
