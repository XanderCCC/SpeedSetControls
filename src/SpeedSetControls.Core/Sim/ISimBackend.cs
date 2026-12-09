namespace SpeedSetControls.Core.Sim;

/// <summary>One named controller exposed by a simulator.</summary>
/// <param name="Name">Controller name as the sim reports it, e.g. <c>MySpeedometerMPH</c>.</param>
/// <param name="Id">Backend-specific index (RailDriver: position in the controller list).</param>
/// <param name="Min">Lowest value the sim accepts or reports.</param>
/// <param name="Max">Highest value the sim accepts or reports.</param>
public sealed record SimController(string Name, int Id, double Min, double Max);

/// <summary>
/// A simulator the desk can talk to: the fake test sim, RailDriver, and later the TSW HTTP API.
/// Everything is addressed by controller name; backends hide ids, units and transport.
/// </summary>
/// <remarks>
/// Backends are not required to be thread-safe. <c>SimBridge</c> serialises all calls.
/// </remarks>
public interface ISimBackend : IDisposable
{
    string Name { get; }

    bool IsConnected { get; }

    /// <summary>Controllers found at <see cref="Connect"/>. Empty when not connected.</summary>
    IReadOnlyList<SimController> Controllers { get; }

    /// <summary>Connects and enumerates controllers. Throws <see cref="SimBackendException"/> with a readable message on failure.</summary>
    void Connect();

    void Disconnect();

    /// <summary>Reads the current value. False if not connected or the controller is unknown.</summary>
    bool TryRead(string controller, out double value);

    /// <summary>Writes a value. False if not connected, the controller is unknown, or it is read-only.</summary>
    bool TryWrite(string controller, double value);

    /// <summary>
    /// False when the sim has gone away or changed loco even though reads still "succeed" (RailDriver keeps answering
    /// with stale values after the game closes). Backends that notice it through failed reads can leave the default.
    /// </summary>
    bool StillAvailable() => true;
}
