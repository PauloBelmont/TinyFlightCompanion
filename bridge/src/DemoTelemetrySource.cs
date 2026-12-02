namespace TinyFlightBridge;

/// Synthetic flight for testing the EFB without MSFS.
public sealed class DemoTelemetrySource : ITelemetrySource
{
    public event Action<string>? MessageReady;

    public async Task RunAsync(CancellationToken ct)
    {
        MessageReady?.Invoke(Envelope.Status(true));
        var t = 0.0;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        while (await timer.WaitForNextTickAsync(ct))
        {
            t += 0.2;
            var telemetry = new Telemetry(
                Aircraft: "Cessna 172 Skyhawk (demo)",
                AirspeedIasKt: 110 + 5 * Math.Sin(t / 4),
                AltitudeMslFt: 5500 + 300 * Math.Sin(t / 10),
                HeadingMagDeg: (184 + t * 2) % 360,
                VerticalSpeedFpm: 250 * Math.Cos(t / 10),
                LatitudeDeg: 47.45 + 0.01 * Math.Sin(t / 30),
                LongitudeDeg: -122.31 + 0.01 * Math.Cos(t / 30),
                FuelPercent: Math.Max(0, 78 - t * 0.01));
            MessageReady?.Invoke(Envelope.TelemetryMessage(telemetry));
        }
    }
}
