using System.Text.Json;

namespace TinyFlightBridge;

/// Watches telemetry and records flights automatically.
/// A flight starts when fuel is flowing and ends after engines have been idle for IdleEndSeconds.
/// While a flight is open, one sample is stored every SampleIntervalSeconds.
public sealed class FlightLogger
{
    private const double FlowThresholdGph = 0.1;
    private const int IdleEndSeconds = 60;
    private const int SampleIntervalSeconds = 5;

    private readonly Database _db;
    private readonly object _gate = new();

    private long? _flightId;
    private string _aircraft = "";
    private DateTime _lastSampleUtc;
    private DateTime _idleSinceUtc;
    private double? _lastFuelGal;

    public FlightLogger(Database db) => _db = db;

    /// Feeds one outgoing JSON message. Non-telemetry messages are ignored.
    public void Handle(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("type", out var type) || type.GetString() != "telemetry") return;
        if (!root.TryGetProperty("data", out var data)) return;

        var now = DateTime.UtcNow;
        var fuel = Number(data, "fuel_gallons");
        var flows = data.TryGetProperty("fuel_flow_gph", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToArray()
            : Array.Empty<double>();
        var totalFlow = flows.Sum();

        lock (_gate)
        {
            _lastFuelGal = fuel ?? _lastFuelGal;

            if (_flightId is null)
            {
                if (totalFlow > FlowThresholdGph)
                {
                    _aircraft = data.TryGetProperty("aircraft", out var a) && a.ValueKind == JsonValueKind.String
                        ? a.GetString() ?? "Unknown"
                        : "Unknown";
                    _flightId = _db.StartFlight(_aircraft, fuel);
                    _lastSampleUtc = DateTime.MinValue;
                    _idleSinceUtc = DateTime.MinValue;
                }
                return;
            }

            if (totalFlow > FlowThresholdGph)
            {
                _idleSinceUtc = DateTime.MinValue;
            }
            else if (_idleSinceUtc == DateTime.MinValue)
            {
                _idleSinceUtc = now;
            }

            if (_idleSinceUtc != DateTime.MinValue && (now - _idleSinceUtc).TotalSeconds >= IdleEndSeconds)
            {
                _db.EndFlight(_flightId.Value, _lastFuelGal);
                _flightId = null;
                return;
            }

            if ((now - _lastSampleUtc).TotalSeconds >= SampleIntervalSeconds)
            {
                _lastSampleUtc = now;
                _db.AddSample(_flightId.Value, new FlightSample(
                    TimeUtc: now.ToString("O"),
                    LatitudeDeg: Number(data, "latitude_deg"),
                    LongitudeDeg: Number(data, "longitude_deg"),
                    AltitudeFt: Number(data, "altitude_msl_ft"),
                    AirspeedKt: Number(data, "airspeed_ias_kt"),
                    FuelGallons: fuel,
                    FuelFlowGph: totalFlow));
            }
        }
    }

    /// Closes any open flight, e.g. on shutdown, so its end fuel and time are stored.
    public void Close()
    {
        lock (_gate)
        {
            if (_flightId is null) return;
            _db.EndFlight(_flightId.Value, _lastFuelGal);
            _flightId = null;
        }
    }

    private static double? Number(JsonElement data, string name) =>
        data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
