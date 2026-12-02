#if SIMCONNECT
using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;

namespace TinyFlightBridge;

/// Reads the user aircraft from MSFS 2020 through SimConnect and publishes it as telemetry.
/// Variables are split into two groups with different refresh rates:
///   Fast (about 6 Hz): position, attitude, speeds, on-ground state
///   Slow (1 Hz):       title, fuel quantities, engine count and fuel flow
/// Each fast update is published with the latest slow values merged in.
/// When the sim is not running, it reports connected=false and retries.
/// NOTE: written against the SimConnect managed API from the MSFS SDK; not yet tested against a live sim.
public sealed class SimConnectTelemetrySource : ITelemetrySource
{
    public event Action<string>? MessageReady;

    private enum DefineId { Fast = 1, Slow = 2 }
    private enum RequestId { Fast = 1, Slow = 2 }

    /// Maximum engines read. Only the first NUMBER OF ENGINES entries are published.
    private const int MaxEngines = 4;

    /// Fast group. Field order must match the AddToDataDefinition calls in Setup().
    [StructLayout(LayoutKind.Sequential)]
    private struct FastData
    {
        public double Latitude;
        public double Longitude;
        public double AltitudeFt;
        public double HeadingMagDeg;
        public double AirspeedKt;
        public double VerticalSpeedFpm;
        public double OnGround;
    }

    /// Slow group. Field order must match the AddToDataDefinition calls in Setup().
    [StructLayout(LayoutKind.Sequential)]
    private struct SlowData
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Title;
        public double FuelGallons;
        public double FuelCapacityGallons;
        public double EngineCount;
        public double FuelFlow1Gph;
        public double FuelFlow2Gph;
        public double FuelFlow3Gph;
        public double FuelFlow4Gph;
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

    /// One connection attempt. Owns the SimConnect handle and the cached slow values for its lifetime.
    private sealed class Session
    {
        private readonly SimConnectTelemetrySource _owner;
        private SimConnect? _sim;
        private SlowData _slow;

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
                if (data.dwData.Length == 0) return;

                if (data.dwRequestID == (uint)RequestId.Slow)
                {
                    // Slow values only update the cache; the next fast update carries them.
                    _slow = (SlowData)data.dwData[0];
                    return;
                }

                if (data.dwRequestID == (uint)RequestId.Fast)
                {
                    var fast = (FastData)data.dwData[0];
                    _owner.Publish(Envelope.TelemetryMessage(ToTelemetry(fast, _slow)));
                }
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

            void AddFast(string name, string? unit) =>
                sim.AddToDataDefinition(DefineId.Fast, name, unit, SIMCONNECT_DATATYPE.FLOAT64, 0, Unused);
            void AddSlow(string name, string? unit, SIMCONNECT_DATATYPE type = SIMCONNECT_DATATYPE.FLOAT64) =>
                sim.AddToDataDefinition(DefineId.Slow, name, unit, type, 0, Unused);

            AddFast("PLANE LATITUDE", "degrees");
            AddFast("PLANE LONGITUDE", "degrees");
            AddFast("PLANE ALTITUDE", "feet");
            AddFast("PLANE HEADING DEGREES MAGNETIC", "degrees");
            AddFast("AIRSPEED INDICATED", "knots");
            AddFast("VERTICAL SPEED", "feet per minute");
            AddFast("SIM ON GROUND", "bool");
            sim.RegisterDataDefineStruct<FastData>(DefineId.Fast);

            AddSlow("TITLE", null, SIMCONNECT_DATATYPE.STRING256);
            AddSlow("FUEL TOTAL QUANTITY", "gallons");
            AddSlow("FUEL TOTAL CAPACITY", "gallons");
            AddSlow("NUMBER OF ENGINES", "number");
            for (var engine = 1; engine <= MaxEngines; engine++)
            {
                AddSlow($"ENG FUEL FLOW GPH:{engine}", "gallons per hour");
            }
            sim.RegisterDataDefineStruct<SlowData>(DefineId.Slow);

            // Visual-frame period, every 10th frame (about 6 Hz at 60 fps).
            sim.RequestDataOnSimObject(RequestId.Fast, DefineId.Fast, SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.VISUAL_FRAME, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 10, 0);
            // Once per second for the slow group.
            sim.RequestDataOnSimObject(RequestId.Slow, DefineId.Slow, SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.SECOND, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
        }

        private static Telemetry ToTelemetry(FastData f, SlowData s)
        {
            var engineCount = Math.Clamp((int)Math.Round(s.EngineCount), 0, MaxEngines);
            var allFlows = new[] { s.FuelFlow1Gph, s.FuelFlow2Gph, s.FuelFlow3Gph, s.FuelFlow4Gph };
            double?[] flows = allFlows.Take(engineCount).Select(v => (double?)v).ToArray();

            return new(
                Aircraft: s.Title,
                AirspeedIasKt: f.AirspeedKt,
                AltitudeMslFt: f.AltitudeFt,
                HeadingMagDeg: f.HeadingMagDeg,
                VerticalSpeedFpm: f.VerticalSpeedFpm,
                LatitudeDeg: f.Latitude,
                LongitudeDeg: f.Longitude,
                FuelPercent: s.FuelCapacityGallons > 0 ? s.FuelGallons / s.FuelCapacityGallons * 100 : null,
                OnGround: f.OnGround > 0.5,
                FuelGallons: s.FuelGallons,
                FuelCapacityGallons: s.FuelCapacityGallons,
                FuelFlowGph: flows);
        }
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
