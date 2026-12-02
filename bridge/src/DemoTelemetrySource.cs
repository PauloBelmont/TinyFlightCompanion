namespace TinyFlightBridge;

/// Synthetic flight for testing the EFB without MSFS.
public sealed class DemoTelemetrySource : ITelemetrySource
{
    public event Action<string>? MessageReady;

    public async Task RunAsync(CancellationToken ct)
    {
        MessageReady?.Invoke(Envelope.Status(true));
        var t = 0.0;
        var fuelGallons = 38.0;
        const double fuelCapacityGallons = 56.0;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        while (await timer.WaitForNextTickAsync(ct))
        {
            t += 0.2;
            // Single-engine demo: about 8 gal/h at cruise, more while climbing.
            var flowGph = 8.0 + 0.5 * Math.Sin(t / 5);
            fuelGallons = Math.Max(0, fuelGallons - flowGph / 3600.0 * 0.2 * 60);

            var telemetry = new Telemetry(
                Aircraft: "Cessna 172 Skyhawk (demo)",
                AirspeedIasKt: 110 + 5 * Math.Sin(t / 4),
                AltitudeMslFt: 5500 + 300 * Math.Sin(t / 10),
                HeadingMagDeg: (184 + t * 2) % 360,
                VerticalSpeedFpm: 250 * Math.Cos(t / 10),
                LatitudeDeg: 47.45 + 0.01 * Math.Sin(t / 30),
                LongitudeDeg: -122.31 + 0.01 * Math.Cos(t / 30),
                FuelPercent: fuelGallons / fuelCapacityGallons * 100,
                OnGround: false,
                FuelGallons: fuelGallons,
                FuelCapacityGallons: fuelCapacityGallons,
                FuelFlowGph: new double?[] { flowGph });
            MessageReady?.Invoke(Envelope.TelemetryMessage(telemetry));
        }
    }
}
