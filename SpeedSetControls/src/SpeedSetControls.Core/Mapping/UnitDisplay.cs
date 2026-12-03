namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// How the emulator shows a sim value to a human: speeds in mph and brake pressures in bar as gauge pressure with one
/// decimal (7.5 bar), whatever unit the sim reports them in. Anything else is shown as the sim gives it.
/// </summary>
public static class UnitDisplay
{
    private const double MetresPerSecondToMph = 2.2369362920544;
    private const double AtmospherePa = 101325;

    /// <summary>
    /// Readout for a gauge whose mapping has no unit (the simulated m.r.): the per-mille value on the wire shown in the dial's
    /// own units, using the full scales the emulator dials print (speedo 120 mph, m.r. 10 bar, b.c. 7 bar).
    /// </summary>
    public static string FormatPerMille(string control, double perMille)
    {
        var fraction = Math.Clamp(perMille / 1000.0, 0, 1);
        return control switch
        {
            "GAUGE_SPEEDO" => $"{fraction * 120:0.#} mph",
            "GAUGE_MR" => $"{fraction * 10:0.0} bar",
            "GAUGE_BC" => $"{fraction * 7:0.0} bar",
            _ => perMille.ToString("0.#")
        };
    }

    public static string Format(double simValue, string unit)
    {
        switch (unit.Trim().ToLowerInvariant())
        {
            case "m/s":
                return $"{simValue * MetresPerSecondToMph:0.#} mph";
            case "km/h":
            case "kph":
                return $"{simValue * 0.621371192:0.#} mph";
            case "mph":
                return $"{simValue:0.#} mph";
            case "pa": // TSW brake gauges read absolute pressure
                return $"{Math.Max(0, (simValue - AtmospherePa) / 100000.0):0.0} bar";
            case "kpa":
                return $"{Math.Max(0, (simValue * 1000 - AtmospherePa) / 100000.0):0.0} bar";
            case "psi":
                return $"{simValue * 0.0689475729:0.0} bar";
            case "bar":
                return $"{simValue:0.0} bar";
            default:
                return $"{simValue:0.#} {unit}";
        }
    }
}
