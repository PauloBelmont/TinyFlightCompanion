using System.Text.Json;
using System.Text.Json.Serialization;

namespace TinyFlightBridge;

/// Telemetry payload expected by efb/app.js. Missing values are null and render as "--" in the EFB.
public sealed record Telemetry(
    [property: JsonPropertyName("aircraft")] string? Aircraft,
    [property: JsonPropertyName("airspeed_ias_kt")] double? AirspeedIasKt,
    [property: JsonPropertyName("altitude_msl_ft")] double? AltitudeMslFt,
    [property: JsonPropertyName("heading_mag_deg")] double? HeadingMagDeg,
    [property: JsonPropertyName("vertical_speed_fpm")] double? VerticalSpeedFpm,
    [property: JsonPropertyName("latitude_deg")] double? LatitudeDeg,
    [property: JsonPropertyName("longitude_deg")] double? LongitudeDeg,
    [property: JsonPropertyName("fuel_percent")] double? FuelPercent);

/// Builds the JSON envelopes the EFB understands:
/// {"type":"telemetry","data":{...}} and {"type":"status","connected":bool}.
public static class Envelope
{
    public static string TelemetryMessage(Telemetry data) =>
        JsonSerializer.Serialize(new { type = "telemetry", data });

    public static string Status(bool connected) =>
        JsonSerializer.Serialize(new { type = "status", connected });
}
