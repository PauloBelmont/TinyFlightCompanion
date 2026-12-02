using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace TinyFlightBridge;

/// Local HTTP server on one port. It serves three things:
///  - WebSocket at "/" for live telemetry (broadcast to all clients)
///  - REST API at "/api/..." for profiles and flights (see Api.cs)
///  - the EFB static files from webRoot
/// Binds to 127.0.0.1 only.
public sealed class BridgeServer
{
    private readonly HttpListener _listener = new();
    private readonly List<WebSocket> _clients = new();
    private readonly object _gate = new();
    private readonly Database _db;
    private readonly string? _webRoot;
    private string? _lastStatus;

    public BridgeServer(int port, Database db, string? webRoot)
    {
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _db = db;
        _webRoot = webRoot;
    }

    public string Prefix => _listener.Prefixes.First();

    public async Task RunAsync(CancellationToken ct)
    {
        _listener.Start();
        Console.WriteLine($"Listening on {Prefix}" + (_webRoot is null ? " (no EFB files)" : $" serving {_webRoot}"));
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
        if (json.Contains("\"type\":\"status\""))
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
                // Client went away; its receive loop removes it.
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";

            if (ctx.Request.IsWebSocketRequest && path == "/")
            {
                await HandleWebSocketAsync(ctx, ct);
                return;
            }

            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                await Api.HandleAsync(ctx, _db);
                return;
            }

            if (ctx.Request.HttpMethod == "GET" && _webRoot is not null)
            {
                await ServeStaticAsync(ctx, path);
                return;
            }

            await WriteStatusAsync(ctx, 404);
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or WebSocketException)
        {
            // Client disconnected mid-request.
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Request error: {ex}");
            try { await WriteStatusAsync(ctx, 500); } catch { }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext ctx, CancellationToken ct)
    {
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

    private async Task ServeStaticAsync(HttpListenerContext ctx, string path)
    {
        var relative = Uri.UnescapeDataString(path).TrimStart('/');
        if (relative.Length == 0) relative = "index.html";

        var root = Path.GetFullPath(_webRoot!);
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            await WriteStatusAsync(ctx, 404);
            return;
        }

        var bytes = await File.ReadAllBytesAsync(full);
        ctx.Response.ContentType = ContentType(full);
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        _ => "application/octet-stream",
    };

    private static Task WriteStatusAsync(HttpListenerContext ctx, int status)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.Close();
        return Task.CompletedTask;
    }

    private static Task SendAsync(WebSocket ws, string json) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
}
