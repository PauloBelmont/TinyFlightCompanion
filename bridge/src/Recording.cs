using System.Diagnostics;
using System.Text.Json;

namespace TinyFlightBridge;

/// Writes every outgoing message to a JSONL file so a flight can be replayed without the simulator.
/// Each line: {"t":<milliseconds since start>,"msg":<envelope>}
public sealed class Recorder : IDisposable
{
    private readonly StreamWriter _writer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _gate = new();

    public Recorder(string path)
    {
        _writer = new StreamWriter(path, append: false) { AutoFlush = true };
    }

    public void Write(string envelopeJson)
    {
        lock (_gate)
        {
            _writer.WriteLine($"{{\"t\":{_clock.ElapsedMilliseconds},\"msg\":{envelopeJson}}}");
        }
    }

    public void Dispose() => _writer.Dispose();
}

/// Plays a recording back at the original pace (or faster with speed > 1), looping at the end.
public sealed class ReplayTelemetrySource : ITelemetrySource
{
    private readonly string _path;
    private readonly double _speed;

    public event Action<string>? MessageReady;

    public ReplayTelemetrySource(string path, double speed)
    {
        _path = path;
        _speed = speed > 0 ? speed : 1;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var entries = Load(_path);
        if (entries.Count == 0)
        {
            throw new InvalidOperationException($"Recording '{_path}' has no messages.");
        }

        while (!ct.IsCancellationRequested)
        {
            double previousMs = 0;
            foreach (var (ms, json) in entries)
            {
                var wait = (ms - previousMs) / _speed;
                previousMs = ms;
                if (wait > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(wait), ct);
                }
                MessageReady?.Invoke(json);
            }

            // Pause before restarting so the EFB sees the loop boundary.
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }

    private static List<(double Ms, string Json)> Load(string path)
    {
        var list = new List<(double, string)>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var ms = doc.RootElement.GetProperty("t").GetDouble();
            var msg = doc.RootElement.GetProperty("msg").GetRawText();
            list.Add((ms, msg));
        }
        return list;
    }
}
