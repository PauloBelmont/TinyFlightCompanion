using Microsoft.Data.Sqlite;

namespace TinyFlightBridge;

/// SQLite storage for aircraft consumption profiles and logged flights.
/// Profiles are stored as opaque JSON so the EFB can evolve their shape without schema migrations.
public sealed class Database : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();

    public Database(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        _connection = new SqliteConnection($"Data Source={path}");
        _connection.Open();
        Execute("""
            CREATE TABLE IF NOT EXISTS aircraft_profiles (
                title TEXT PRIMARY KEY,
                data_json TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS flights (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                aircraft_title TEXT NOT NULL,
                started_utc TEXT NOT NULL,
                ended_utc TEXT,
                fuel_start_gal REAL,
                fuel_end_gal REAL
            );
            CREATE TABLE IF NOT EXISTS flight_samples (
                flight_id INTEGER NOT NULL REFERENCES flights(id),
                t_utc TEXT NOT NULL,
                latitude_deg REAL,
                longitude_deg REAL,
                altitude_ft REAL,
                airspeed_kt REAL,
                fuel_gal REAL,
                fuel_flow_gph REAL,
                PRIMARY KEY (flight_id, t_utc)
            );
            """);
    }

    /// Closes flights left open by a crash or forced exit. Their end time is the last sample, or the start time.
    public int CloseOrphanedFlights()
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                UPDATE flights SET ended_utc = COALESCE(
                    (SELECT MAX(t_utc) FROM flight_samples WHERE flight_samples.flight_id = flights.id),
                    started_utc),
                    fuel_end_gal = COALESCE(
                    (SELECT fuel_gal FROM flight_samples WHERE flight_samples.flight_id = flights.id ORDER BY t_utc DESC LIMIT 1),
                    fuel_start_gal)
                WHERE ended_utc IS NULL
                """;
            return cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<(string Title, string DataJson, string UpdatedUtc)> GetProfiles()
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT title, data_json, updated_utc FROM aircraft_profiles ORDER BY title";
            using var reader = cmd.ExecuteReader();
            var list = new List<(string, string, string)>();
            while (reader.Read())
            {
                list.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
            return list;
        }
    }

    public void UpsertProfile(string title, string dataJson)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO aircraft_profiles (title, data_json, updated_utc) VALUES ($title, $data, $updated)
                ON CONFLICT(title) DO UPDATE SET data_json = excluded.data_json, updated_utc = excluded.updated_utc
                """;
            cmd.Parameters.AddWithValue("$title", title);
            cmd.Parameters.AddWithValue("$data", dataJson);
            cmd.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public long StartFlight(string aircraftTitle, double? fuelGallons)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO flights (aircraft_title, started_utc, fuel_start_gal)
                VALUES ($title, $started, $fuel);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$title", aircraftTitle);
            cmd.Parameters.AddWithValue("$started", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$fuel", (object?)fuelGallons ?? DBNull.Value);
            return (long)cmd.ExecuteScalar()!;
        }
    }

    public void EndFlight(long flightId, double? fuelGallons)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "UPDATE flights SET ended_utc = $ended, fuel_end_gal = $fuel WHERE id = $id";
            cmd.Parameters.AddWithValue("$ended", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$fuel", (object?)fuelGallons ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", flightId);
            cmd.ExecuteNonQuery();
        }
    }

    public void AddSample(long flightId, FlightSample s)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO flight_samples (flight_id, t_utc, latitude_deg, longitude_deg, altitude_ft, airspeed_kt, fuel_gal, fuel_flow_gph)
                VALUES ($id, $t, $lat, $lon, $alt, $ias, $fuel, $flow)
                """;
            cmd.Parameters.AddWithValue("$id", flightId);
            cmd.Parameters.AddWithValue("$t", s.TimeUtc);
            cmd.Parameters.AddWithValue("$lat", (object?)s.LatitudeDeg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$lon", (object?)s.LongitudeDeg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$alt", (object?)s.AltitudeFt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ias", (object?)s.AirspeedKt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fuel", (object?)s.FuelGallons ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$flow", (object?)s.FuelFlowGph ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<FlightSummary> GetFlights()
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                SELECT id, aircraft_title, started_utc, ended_utc, fuel_start_gal, fuel_end_gal
                FROM flights ORDER BY id DESC
                """;
            using var reader = cmd.ExecuteReader();
            var list = new List<FlightSummary>();
            while (reader.Read())
            {
                var start = reader.IsDBNull(4) ? (double?)null : reader.GetDouble(4);
                var end = reader.IsDBNull(5) ? (double?)null : reader.GetDouble(5);
                list.Add(new FlightSummary(
                    Id: reader.GetInt64(0),
                    AircraftTitle: reader.GetString(1),
                    StartedUtc: reader.GetString(2),
                    EndedUtc: reader.IsDBNull(3) ? null : reader.GetString(3),
                    FuelStartGal: start,
                    FuelEndGal: end,
                    FuelUsedGal: start is not null && end is not null ? start - end : null));
            }
            return list;
        }
    }

    public IReadOnlyList<FlightSample> GetSamples(long flightId)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                SELECT t_utc, latitude_deg, longitude_deg, altitude_ft, airspeed_kt, fuel_gal, fuel_flow_gph
                FROM flight_samples WHERE flight_id = $id ORDER BY t_utc
                """;
            cmd.Parameters.AddWithValue("$id", flightId);
            using var reader = cmd.ExecuteReader();
            var list = new List<FlightSample>();
            while (reader.Read())
            {
                list.Add(new FlightSample(
                    TimeUtc: reader.GetString(0),
                    LatitudeDeg: ReadNullable(reader, 1),
                    LongitudeDeg: ReadNullable(reader, 2),
                    AltitudeFt: ReadNullable(reader, 3),
                    AirspeedKt: ReadNullable(reader, 4),
                    FuelGallons: ReadNullable(reader, 5),
                    FuelFlowGph: ReadNullable(reader, 6)));
            }
            return list;
        }
    }

    private static double? ReadNullable(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);

    private void Execute(string sql)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() => _connection.Dispose();
}

public sealed record FlightSample(
    string TimeUtc,
    double? LatitudeDeg,
    double? LongitudeDeg,
    double? AltitudeFt,
    double? AirspeedKt,
    double? FuelGallons,
    double? FuelFlowGph);

public sealed record FlightSummary(
    long Id,
    string AircraftTitle,
    string StartedUtc,
    string? EndedUtc,
    double? FuelStartGal,
    double? FuelEndGal,
    double? FuelUsedGal);
