using System.Net;
using System.Text;
using System.Text.Json;

namespace TinyFlightBridge;

/// REST endpoints for profiles and flights. All responses are JSON.
///   GET  /api/profiles                 list profiles
///   PUT  /api/profiles/{title}         create or replace a profile (body: any JSON value)
///   GET  /api/flights                  list flights with fuel used
///   GET  /api/flights/{id}/samples     samples for one flight
public static class Api
{
    private const int MaxBodyBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static async Task HandleAsync(HttpListenerContext ctx, Database db)
    {
        var req = ctx.Request;
        var segments = req.Url!.AbsolutePath.Trim('/').Split('/');   // ["api", ...]
        var method = req.HttpMethod;

        if (segments is ["api", "profiles"] && method == "GET")
        {
            var items = db.GetProfiles().Select(p => new
            {
                title = p.Title,
                updated_utc = p.UpdatedUtc,
                data = JsonDocument.Parse(p.DataJson).RootElement,
            });
            await WriteJsonAsync(ctx, 200, items);
            return;
        }

        if (segments is ["api", "profiles", _] && method == "PUT")
        {
            var title = Uri.UnescapeDataString(segments[2]).Trim();
            if (title.Length == 0 || title.Length > 200)
            {
                await WriteJsonAsync(ctx, 400, new { error = "title must be 1-200 characters" });
                return;
            }

            var body = await ReadBodyAsync(req);
            if (body is null)
            {
                await WriteJsonAsync(ctx, 413, new { error = "body too large" });
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(body);
                db.UpsertProfile(title, doc.RootElement.GetRawText());
            }
            catch (JsonException)
            {
                await WriteJsonAsync(ctx, 400, new { error = "body must be valid JSON" });
                return;
            }

            ctx.Response.StatusCode = 204;
            ctx.Response.Close();
            return;
        }

        if (segments is ["api", "flights"] && method == "GET")
        {
            await WriteJsonAsync(ctx, 200, db.GetFlights());
            return;
        }

        if (segments is ["api", "flights", var id, "samples"] && method == "GET" && long.TryParse(id, out var flightId))
        {
            await WriteJsonAsync(ctx, 200, db.GetSamples(flightId));
            return;
        }

        await WriteJsonAsync(ctx, 404, new { error = "not found" });
    }

    private static async Task<string?> ReadBodyAsync(HttpListenerRequest req)
    {
        using var buffer = new MemoryStream();
        await req.InputStream.CopyToAsync(buffer, 81920);
        if (buffer.Length > MaxBodyBytes) return null;
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task WriteJsonAsync(HttpListenerContext ctx, int status, object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json));
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }
}
