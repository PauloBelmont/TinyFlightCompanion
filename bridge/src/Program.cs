using TinyFlightBridge;

// Usage:
//   TinyFlightBridge                          live MSFS data (requires a build with SimConnectDll)
//   TinyFlightBridge --demo                   synthetic flight, no simulator needed
//   TinyFlightBridge --replay flight.jsonl    play back a recording (add --speed 4 for 4x)
//   TinyFlightBridge --record flight.jsonl    save everything sent to the EFB
//   TinyFlightBridge --port 9000              change the port (default 8383)
//   TinyFlightBridge --db path.db             SQLite file (default in %LOCALAPPDATA%)
//   TinyFlightBridge --web path/to/efb        EFB folder to serve (default: auto-detected)

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

var demo = args.Contains("--demo");
var replayPath = Option("--replay");
var recordPath = Option("--record");
var port = int.TryParse(Option("--port"), out var p) ? p : 8383;
var speed = double.TryParse(Option("--speed"), System.Globalization.NumberStyles.Float,
    System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 1.0;
var dbPath = Option("--db") ?? Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TinyFlightCompanion", "tinyflight.db");
var webRoot = Option("--web") ?? FindWebRoot();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

ITelemetrySource source = replayPath is not null
    ? new ReplayTelemetrySource(replayPath, speed)
    : demo ? new DemoTelemetrySource() : new SimConnectTelemetrySource();

using var db = new Database(dbPath);
db.CloseOrphanedFlights();
var logger = new FlightLogger(db);
var server = new BridgeServer(port, db, webRoot);
var recorder = recordPath is not null ? new Recorder(recordPath) : null;

source.MessageReady += json =>
{
    recorder?.Write(json);
    logger.Handle(json);
    _ = server.BroadcastAsync(json);
};

Console.WriteLine(replayPath is not null ? $"Mode: replay ({replayPath}, {speed}x)"
    : demo ? "Mode: demo" : "Mode: SimConnect");
Console.WriteLine($"Database: {dbPath}");
if (recordPath is not null) Console.WriteLine($"Recording to {recordPath}");

try
{
    await Task.WhenAll(server.RunAsync(cts.Token), source.RunAsync(cts.Token));
}
catch (OperationCanceledException)
{
    // Normal shutdown.
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
finally
{
    logger.Close();
    recorder?.Dispose();
}

return 0;

/// Looks for an "efb" folder containing index.html, starting from the current directory and walking up.
static string? FindWebRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, "efb");
        if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
        dir = dir.Parent;
    }
    return null;
}
