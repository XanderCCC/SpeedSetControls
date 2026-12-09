namespace SpeedSetControls.Core.Sim;

/// <summary>
/// Marks a backend whose <see cref="ISimBackend.TryRead"/> is safe to call from several threads at once
/// (an HTTP client, say). <c>SimBridge.ReadValues</c> then reads many controllers in parallel instead of one at a time.
/// </summary>
public interface IParallelReadBackend
{
}
