using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Superfighters.Core.Telemetry;

/// <summary>
/// Asynchronous JSONL telemetry writer + live counters + automatic logs/latest_summary.md generator.
/// Never blocks the simulation or render thread.
/// </summary>
public sealed class TelemetryLogger : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private readonly Channel<string>? _channel;
    private readonly Task? _writerTask;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, int> _anomalyCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<TelemetryEvent> _recentEvents = new();
    private readonly object _statsLock = new();

    private long _totalEvents;
    private long _pendingWrites;
    private long _warnCount;
    private long _errorCount;
    private long _shotsFired;
    private long _projectileHits;
    private long _meleeHits;
    private long _missingSprites;
    private long _missingSounds;
    private long _userBugMarkers;
    private double _frameMsSum;
    private long _frameSamples;
    private double _maxFrameMs;
    private double _rttMsSum;
    private long _rttSamples;
    private double _maxRttMs;
    private bool _disposed;

    public string? LogDirectory { get; }
    public string? JsonlFilePath { get; }
    public DateTime SessionStartUtc { get; } = DateTime.UtcNow;
    public string MapId { get; set; } = "storage";
    public string ModeLabel { get; set; } = "local";

    public long TotalEvents => Interlocked.Read(ref _totalEvents);
    public long WarnCount => Interlocked.Read(ref _warnCount);
    public long ErrorCount => Interlocked.Read(ref _errorCount);
    public long ShotsFired => Interlocked.Read(ref _shotsFired);
    public long ProjectileHits => Interlocked.Read(ref _projectileHits);
    public long MissingSprites => Interlocked.Read(ref _missingSprites);
    public long MissingSounds => Interlocked.Read(ref _missingSounds);
    public long UserBugMarkers => Interlocked.Read(ref _userBugMarkers);
    public IReadOnlyDictionary<string, int> AnomalyCounts => _anomalyCounts;

    public TelemetryLogger(string? logDirectory = null, string? sessionPrefix = "session")
    {
        if (!string.IsNullOrWhiteSpace(logDirectory))
        {
            LogDirectory = Path.GetFullPath(logDirectory);
            Directory.CreateDirectory(LogDirectory);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            JsonlFilePath = Path.Combine(LogDirectory, $"{sessionPrefix}_{stamp}.jsonl");

            _channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
            // Dedicated thread so ThreadPool saturation never delays JSONL flushing
            _writerTask = Task.Factory.StartNew(
                () => WriterLoopAsync(JsonlFilePath, _channel.Reader, _cts.Token),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap();

            Log(0, "session", "session_start", TelemetrySeverity.Info, data: new Dictionary<string, object?>
            {
                ["prefix"] = sessionPrefix,
                ["pid"] = Environment.ProcessId
            });
        }
    }

    public void Log(
        int tick,
        string category,
        string eventType,
        TelemetrySeverity severity = TelemetrySeverity.Info,
        int? playerId = null,
        double? x = null,
        double? y = null,
        Dictionary<string, object?>? data = null)
    {
        var ev = new TelemetryEvent
        {
            Tick = tick,
            Category = category,
            EventType = eventType,
            Severity = severity,
            PlayerId = playerId,
            X = x,
            Y = y,
            Data = data
        };

        Record(ev);
    }

    public void Record(TelemetryEvent ev)
    {
        Interlocked.Increment(ref _totalEvents);
        if (ev.Severity == TelemetrySeverity.Warn) Interlocked.Increment(ref _warnCount);
        else if (ev.Severity == TelemetrySeverity.Error) Interlocked.Increment(ref _errorCount);

        switch (ev.EventType)
        {
            case "shot_fired": Interlocked.Increment(ref _shotsFired); break;
            case "projectile_hit": Interlocked.Increment(ref _projectileHits); break;
            case "melee_hit": Interlocked.Increment(ref _meleeHits); break;
            case "missing_sprite": Interlocked.Increment(ref _missingSprites); break;
            case "missing_sound": Interlocked.Increment(ref _missingSounds); break;
            case "USER_BUG_MARKER": Interlocked.Increment(ref _userBugMarkers); break;
        }

        if (string.Equals(ev.Category, "anomaly", StringComparison.OrdinalIgnoreCase))
        {
            _anomalyCounts.AddOrUpdate(ev.EventType, 1, (_, c) => c + 1);
        }

        _recentEvents.Enqueue(ev);
        while (_recentEvents.Count > 256)
            _recentEvents.TryDequeue(out _);

        if (_channel != null && !_disposed)
        {
            string line = JsonSerializer.Serialize(ev, JsonOptions);
            Interlocked.Increment(ref _pendingWrites);
            if (!_channel.Writer.TryWrite(line))
                Interlocked.Decrement(ref _pendingWrites);
        }
    }

    public void RecordFrameTime(double frameMs, int tick)
    {
        lock (_statsLock)
        {
            _frameMsSum += frameMs;
            _frameSamples++;
            if (frameMs > _maxFrameMs) _maxFrameMs = frameMs;
        }
        if (frameMs > 33.3)
        {
            Log(tick, "client", "frame_spike", TelemetrySeverity.Warn, data: new Dictionary<string, object?>
            {
                ["frameMs"] = Math.Round(frameMs, 2)
            });
        }
    }

    public void RecordNetworkRtt(double rttMs)
    {
        lock (_statsLock)
        {
            _rttMsSum += rttMs;
            _rttSamples++;
            if (rttMs > _maxRttMs) _maxRttMs = rttMs;
        }
    }

    public IReadOnlyList<TelemetryEvent> GetRecentEvents() => _recentEvents.ToArray();

    public string BuildSummaryMarkdown()
    {
        double avgFrameMs, maxFrameMs, avgRttMs, maxRttMs;
        lock (_statsLock)
        {
            avgFrameMs = _frameSamples > 0 ? _frameMsSum / _frameSamples : 0;
            maxFrameMs = _maxFrameMs;
            avgRttMs = _rttSamples > 0 ? _rttMsSum / _rttSamples : 0;
            maxRttMs = _maxRttMs;
        }

        double avgFps = avgFrameMs > 0.001 ? 1000.0 / avgFrameMs : 0;
        var duration = DateTime.UtcNow - SessionStartUtc;

        var sb = new StringBuilder();
        sb.AppendLine("# Superfighters Session Telemetry Summary");
        sb.AppendLine();
        sb.AppendLine($"- **Session Start (UTC):** `{SessionStartUtc:O}`");
        sb.AppendLine($"- **Duration:** `{duration.TotalSeconds:F1}s`");
        sb.AppendLine($"- **Mode / Map:** `{ModeLabel}` / `{MapId}`");
        if (!string.IsNullOrEmpty(JsonlFilePath))
            sb.AppendLine($"- **JSONL Log:** `{Path.GetFileName(JsonlFilePath)}`");
        sb.AppendLine();
        sb.AppendLine("## Metrics");
        sb.AppendLine("| Metric | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Total Events | {TotalEvents} |");
        sb.AppendLine($"| Warnings | {WarnCount} |");
        sb.AppendLine($"| Errors | {ErrorCount} |");
        sb.AppendLine($"| Shots Fired | {ShotsFired} |");
        sb.AppendLine($"| Projectile Hits | {ProjectileHits} |");
        sb.AppendLine($"| Melee Hits | {Interlocked.Read(ref _meleeHits)} |");
        sb.AppendLine($"| Missing Sprites | {MissingSprites} |");
        sb.AppendLine($"| Missing Sounds | {MissingSounds} |");
        sb.AppendLine($"| User Bug Markers (F9) | {UserBugMarkers} |");
        if (_frameSamples > 0)
            sb.AppendLine($"| Client FPS (Avg / Max Frame ms) | {avgFps:F1} FPS ({avgFrameMs:F2} ms avg / {maxFrameMs:F2} ms max) |");
        if (_rttSamples > 0)
            sb.AppendLine($"| Network RTT (Avg / Max ms) | {avgRttMs:F1} ms / {maxRttMs:F1} ms |");
        sb.AppendLine();

        sb.AppendLine("## Anomaly Watchdog Breakdown");
        if (_anomalyCounts.IsEmpty)
        {
            sb.AppendLine("- None detected (0 anomalies).");
        }
        else
        {
            foreach (var kv in _anomalyCounts.OrderByDescending(k => k.Value))
            {
                sb.AppendLine($"- `{kv.Key}`: **{kv.Value}**");
            }
        }
        sb.AppendLine();
        return sb.ToString();
    }

    public string? WriteSummaryFile()
    {
        if (string.IsNullOrWhiteSpace(LogDirectory)) return null;
        string summaryPath = Path.Combine(LogDirectory, "latest_summary.md");
        File.WriteAllText(summaryPath, BuildSummaryMarkdown(), Encoding.UTF8);
        return summaryPath;
    }

    public void Flush()
    {
        if (_channel != null && !_disposed)
        {
            int spin = 0;
            while (Interlocked.Read(ref _pendingWrites) > 0 && spin < 200)
            {
                Thread.Sleep(5);
                spin++;
            }
        }
        WriteSummaryFile();
    }

    private async Task WriterLoopAsync(string path, ChannelReader<string> reader, CancellationToken ct)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            await foreach (string line in reader.ReadAllAsync(ct))
            {
                await writer.WriteLineAsync(line);
                if (Interlocked.Decrement(ref _pendingWrites) <= 0)
                {
                    await writer.FlushAsync();
                    await stream.FlushAsync(ct);
                }
            }
            await writer.FlushAsync();
            await stream.FlushAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _channel?.Writer.TryComplete();
        try
        {
            _writerTask?.Wait(TimeSpan.FromSeconds(10));
        }
        catch
        {
        }
        _cts.Cancel();
        _cts.Dispose();
        WriteSummaryFile();
    }
}
