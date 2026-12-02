using TinyFlightBridge;

// Usage:
//   TinyFlightBridge              live MSFS data (requires a build with SimConnectDll)
//   TinyFlightBridge --demo       synthetic flight, no simulator needed
//   TinyFlightBridge --port 9000  change the WebSocket port (default 8383)

var demo = args.Contains("--demo");
var port = 8383;
var portIndex = Array.IndexOf(args, "--port");
if (portIndex >= 0 && portIndex + 1 < args.Length && int.TryParse(args[portIndex + 1], out var p))
{
    port = p;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

ITelemetrySource source = demo ? new DemoTelemetrySource() : new SimConnectTelemetrySource();
var server = new BridgeServer($"http://127.0.0.1:{port}/");

source.MessageReady += json => _ = server.BroadcastAsync(json);

Console.WriteLine(demo ? "Mode: demo" : "Mode: SimConnect");
var serverTask = server.RunAsync(cts.Token);
var sourceTask = source.RunAsync(cts.Token);

try
{
    await Task.WhenAll(serverTask, sourceTask);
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

return 0;
