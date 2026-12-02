using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace TinyFlightBridge;

/// WebSocket server on a local HTTP listener. Broadcasts each message to all connected EFB clients
/// and sends the latest status to newly connected clients.
public sealed class BridgeServer
{
    private readonly HttpListener _listener = new();
    private readonly List<WebSocket> _clients = new();
    private readonly object _gate = new();
    private string? _lastStatus;

    public BridgeServer(string prefix) => _listener.Prefixes.Add(prefix);

    public async Task RunAsync(CancellationToken ct)
    {
        _listener.Start();
        Console.WriteLine($"Listening on {string.Join(", ", _listener.Prefixes)}");
        using var stop = ct.Register(() => _listener.Stop());

        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested || !_listener.IsListening)
            {
                break;
            }
            _ = HandleAsync(ctx, ct);
        }
    }

    /// Sends a JSON message to every connected client. Also remembers status messages for late joiners.
    public async Task BroadcastAsync(string json)
    {
        if (json.Contains("\"type\":\"status\"") || json.Contains("\"type\": \"status\""))
        {
            _lastStatus = json;
        }

        WebSocket[] snapshot;
        lock (_gate) snapshot = _clients.ToArray();

        foreach (var ws in snapshot)
        {
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    await SendAsync(ws, json);
                }
            }
            catch (WebSocketException)
            {
                // Client went away; its receive loop will remove it.
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        if (!ctx.Request.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
            return;
        }

        WebSocket ws;
        try
        {
            ws = (await ctx.AcceptWebSocketAsync(subProtocol: null)).WebSocket;
        }
        catch (WebSocketException)
        {
            return;
        }

        lock (_gate) _clients.Add(ws);
        Console.WriteLine($"Client connected ({_clients.Count} total)");

        try
        {
            if (_lastStatus is not null) await SendAsync(ws, _lastStatus);

            var buffer = new byte[1024];
            while (ws.State == WebSocketState.Open)
            {
                // Inbound messages are ignored; the bridge is one-way.
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (WebSocketException) { }
        catch (OperationCanceledException) { }
        finally
        {
            lock (_gate) _clients.Remove(ws);
            ws.Dispose();
            Console.WriteLine("Client disconnected");
        }
    }

    private static Task SendAsync(WebSocket ws, string json) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
}
