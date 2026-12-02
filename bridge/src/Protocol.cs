using System.Text.Json;
using System.Text.Json.Serialization;

namespace TinyFlightBridge;

/// Current telemetry schema version. Bump when fields change meaning or type.
/// v1: flat fields only (fuel_percent). v2: adds on_ground, fuel quantities and per-engine fuel flow.
public static class SchemaVersion
{
    public const int Current = 2;
}

/// Telemetry payload expected by efb/app.js. Missing values are null and render as "--" in the EFB.
/// Fields added in v2 are optional so older EFB builds ignore them.
public sealed record Telemetry(
    [property: JsonPropertyName("aircraft")] string? Aircraft,
    [property: JsonPropertyName("airspeed_ias_kt")] double? AirspeedIasKt,
    [property: JsonPropertyName("altitude_msl_ft")] double? AltitudeMslFt,
    [property: JsonPropertyName("heading_mag_deg")] double? HeadingMagDeg,
    [property: JsonPropertyName("vertical_speed_fpm")] double? VerticalSpeedFpm,
    [property: JsonPropertyName("latitude_deg")] double? LatitudeDeg,
    [property: JsonPropertyName("longitude_deg")] double? LongitudeDeg,
    [property: JsonPropertyName("fuel_percent")] double? FuelPercent,
    [property: JsonPropertyName("on_ground")] bool? OnGround = null,
    [property: JsonPropertyName("fuel_gallons")] double? FuelGallons = null,
    [property: JsonPropertyName("fuel_capacity_gallons")] double? FuelCapacityGallons = null,
    [property: JsonPropertyName("fuel_flow_gph")] double?[]? FuelFlowGph = null)
{
}

/// Builds the JSON envelopes the EFB understands:
/// {"type":"telemetry","data":{...}} and {"type":"status","connected":bool}.
public static class Envelope
{
    public static string TelemetryMessage(Telemetry data) =>
        JsonSerializer.Serialize(new { type = "telemetry", schema_version = SchemaVersion.Current, data });

    public static string Status(bool connected) =>
        JsonSerializer.Serialize(new { type = "status", connected });
}
