namespace SpeedSetControls.Core.Sim;

/// <summary>A backend could not connect or lost its connection. The message is meant for the user.</summary>
public class SimBackendException : Exception
{
    public SimBackendException(string message) : base(message)
    {
    }

    public SimBackendException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
