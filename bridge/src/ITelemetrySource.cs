namespace TinyFlightBridge;

/// A source of simulator data. Raises complete JSON envelopes for the server to broadcast.
public interface ITelemetrySource
{
    event Action<string>? MessageReady;

    Task RunAsync(CancellationToken ct);
}
