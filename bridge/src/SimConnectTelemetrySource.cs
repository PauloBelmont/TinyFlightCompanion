#if SIMCONNECT
using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;

namespace TinyFlightBridge;

/// Reads the user aircraft from MSFS 2020 through SimConnect and publishes it as telemetry.
/// When the sim is not running, it reports connected=false and retries.
/// NOTE: written against the SimConnect managed API from the MSFS SDK; not yet tested against a live sim.
public sealed class SimConnectTelemetrySource : ITelemetrySource
{
    public event Action<string>? MessageReady;

    private enum DefineId { Aircraft = 1 }
    private enum RequestId { Aircraft = 1 }

    // Field order must match the AddToDataDefinition calls in Setup().
    [StructLayout(LayoutKind.Sequential)]
    private struct AircraftData
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Title;
        public double Latitude;
        public double Longitude;
        public double AltitudeFt;
        public double HeadingMagDeg;
        public double AirspeedKt;
        public double VerticalSpeedFpm;
        public double FuelGallons;
        public double FuelCapacityGallons;
    }

    private const int ConnectRetryMs = 2000;
    private const int PollMs = 50;

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var session = new Session(this);
            try
            {
                session.Open();
                while (!ct.IsCancellationRequested && session.IsOpen)
                {
                    session.Pump();
                    await Task.Delay(PollMs, ct);
                }
            }
            catch (COMException)
            {
                // Sim is not running; retry below.
            }
            finally
            {
                session.Close();
                MessageReady?.Invoke(Envelope.Status(false));
            }

            try { await Task.Delay(ConnectRetryMs, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private void Publish(string json) => MessageReady?.Invoke(json);

    /// One connection attempt. Owns the SimConnect handle for its lifetime.
    private sealed class Session
    {
        private readonly SimConnectTelemetrySource _owner;
        private SimConnect? _sim;

        public Session(SimConnectTelemetrySource owner) => _owner = owner;

        public bool IsOpen { get; private set; }

        public void Open()
        {
            _sim = new SimConnect("TinyFlightBridge", IntPtr.Zero, 0, null, 0);
            _sim.OnRecvOpen += (_, _) =>
            {
                Setup(_sim!);
                IsOpen = true;
                _owner.Publish(Envelope.Status(true));
            };
            _sim.OnRecvSimobjectData += (_, data) =>
            {
                if (data.dwRequestID != (uint)RequestId.Aircraft || data.dwData.Length == 0) return;
                var d = (AircraftData)data.dwData[0];
                _owner.Publish(Envelope.TelemetryMessage(ToTelemetry(d)));
            };
            _sim.OnRecvQuit += (_, _) => IsOpen = false;
            _sim.OnRecvException += (_, e) => Console.Error.WriteLine($"SimConnect exception: {e.dwException}");
        }

        public void Pump() => _sim?.ReceiveMessage();

        public void Close()
        {
            IsOpen = false;
            _sim?.Dispose();
            _sim = null;
        }

        private static void Setup(SimConnect sim)
        {
            const uint Unused = SimConnect.SIMCONNECT_UNUSED;
            void Add(string name, string? unit, SIMCONNECT_DATATYPE type) =>
                sim.AddToDataDefinition(DefineId.Aircraft, name, unit, type, 0, Unused);

            Add("TITLE", null, SIMCONNECT_DATATYPE.STRING256);
            Add("PLANE LATITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Add("PLANE LONGITUDE", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Add("PLANE ALTITUDE", "feet", SIMCONNECT_DATATYPE.FLOAT64);
            Add("PLANE HEADING DEGREES MAGNETIC", "degrees", SIMCONNECT_DATATYPE.FLOAT64);
            Add("AIRSPEED INDICATED", "knots", SIMCONNECT_DATATYPE.FLOAT64);
            Add("VERTICAL SPEED", "feet per minute", SIMCONNECT_DATATYPE.FLOAT64);
            Add("FUEL TOTAL QUANTITY", "gallons", SIMCONNECT_DATATYPE.FLOAT64);
            Add("FUEL TOTAL CAPACITY", "gallons", SIMCONNECT_DATATYPE.FLOAT64);
            sim.RegisterDataDefineStruct<AircraftData>(DefineId.Aircraft);

            // Visual-frame period, every 10th frame (~6 updates/s at 60 fps). Adjust if needed.
            sim.RequestDataOnSimObject(RequestId.Aircraft, DefineId.Aircraft, SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.VISUAL_FRAME, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 10, 0);
        }

        private static Telemetry ToTelemetry(AircraftData d) => new(
            Aircraft: d.Title,
            AirspeedIasKt: d.AirspeedKt,
            AltitudeMslFt: d.AltitudeFt,
            HeadingMagDeg: d.HeadingMagDeg,
            VerticalSpeedFpm: d.VerticalSpeedFpm,
            LatitudeDeg: d.Latitude,
            LongitudeDeg: d.Longitude,
            FuelPercent: d.FuelCapacityGallons > 0 ? d.FuelGallons / d.FuelCapacityGallons * 100 : null);
    }
}
#else
#pragma warning disable CS0067 // event required by ITelemetrySource; never raised in this build
namespace TinyFlightBridge;

/// Placeholder used when the project is built without SimConnectDll.
public sealed class SimConnectTelemetrySource : ITelemetrySource
{
    public event Action<string>? MessageReady;

    public Task RunAsync(CancellationToken ct) =>
        throw new InvalidOperationException(
            "This build has no SimConnect support. Rebuild with -p:SimConnectDll=<path to Microsoft.FlightSimulator.SimConnect.dll>, or run with --demo.");
}
#endif
