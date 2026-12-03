namespace SpeedSetControls.Core.Mapping;

/// <summary>
/// How the emulator shows a sim value to a human: speeds in mph and brake pressures in bar as gauge pressure with one
/// decimal (7.5 bar), whatever unit the sim reports them in. Anything else is shown as the sim gives it.
/// </summary>
public static class UnitDisplay
{
    private const double MetresPerSecondToMph = 2.2369362920544;
    private const double AtmospherePa = 101325;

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
