using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Superfighters.Core.Simulation;

namespace Superfighters.Core.Telemetry;

/// <summary>
/// Asynchronous JSONL telemetry writer + live counters + Frame-Phase Profiler +
/// automatic summary & session_manifest.json generator.
/// Never blocks the simulation or render thread.
/// </summary>
public sealed class TelemetryLogger : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private readonly struct QueueItem
    {
        public TelemetryEvent? Event { get; init; }
        public ManualResetEventSlim? FlushSignal { get; init; }
    }

    private readonly BlockingCollection<QueueItem>? _queue;
    private readonly Thread? _writerThread;
    private readonly ConcurrentDictionary<string, int> _anomalyCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<TelemetryEvent> _recentEvents = new();
    private readonly object _statsLock = new();

    private long _totalEvents;
    private long _warnCount;
    private long _errorCount;
    private long _shotsFired;
    private long _projectileHits;
    private long _meleeHits;
    private long _dives;
    private long _diveGrabs;
    private long _kicks;
    private long _explosions;
    private long _objectsDestroyed;
    private long _missingSprites;
    private long _missingSounds;
    private long _userBugMarkers;
    private bool _manifestWrittenWithVideo;

    private double _frameMsSum;
    private long _frameSamples;
    private double _maxFrameMs;
    private long _frameSpikeCount;
    private double _simMsSum;
    private double _maxSimMs;
    private double _renderMsSum;
    private double _maxRenderMs;
    private double _uiMsSum;
    private double _maxUiMs;
    private double _presentMsSum;
    private double _maxPresentMs;
    private double _audioMsSum;
    private double _maxAudioMs;
    private long _gcGen0Total;
    private long _profileSamples;
    private long _windowPauseCount;
    private double _maxWindowPauseMs;

    private double _rttMsSum;
    private long _rttSamples;
    private double _maxRttMs;
    private bool _disposed;

    public string? LogDirectory { get; }
    public string? JsonlFilePath { get; }
    public string? MirrorSummaryPath { get; set; }
    public DateTime SessionStartUtc { get; } = DateTime.UtcNow;
    public string MapId { get; set; } = "storage";
    public string ModeLabel { get; set; } = "local";
    public bool EnablePlayerTickStream { get; set; }
    public int PlayerTickSampleInterval { get; set; } = 12;
    public bool EnableVerboseContactLogging { get; set; }

    public long TotalEvents => Interlocked.Read(ref _totalEvents);
    public long WarnCount => Interlocked.Read(ref _warnCount);
    public long ErrorCount => Interlocked.Read(ref _errorCount);
    public long ShotsFired => Interlocked.Read(ref _shotsFired);
    public long ProjectileHits => Interlocked.Read(ref _projectileHits);
    public long MeleeHits => Interlocked.Read(ref _meleeHits);
    public long Dives => Interlocked.Read(ref _dives);
    public long DiveGrabs => Interlocked.Read(ref _diveGrabs);
    public long Kicks => Interlocked.Read(ref _kicks);
    public long Explosions => Interlocked.Read(ref _explosions);
    public long ObjectsDestroyed => Interlocked.Read(ref _objectsDestroyed);
    public long MissingSprites => Interlocked.Read(ref _missingSprites);
    public long MissingSounds => Interlocked.Read(ref _missingSounds);
    public long UserBugMarkers => Interlocked.Read(ref _userBugMarkers);
    public long FrameSpikeCount => Interlocked.Read(ref _frameSpikeCount);
    public long WindowPauseCount => Interlocked.Read(ref _windowPauseCount);
    public IReadOnlyDictionary<string, int> AnomalyCounts => _anomalyCounts;

    public TelemetryLogger(string? logDirectory = null, string? sessionPrefix = "session", string? exactFileName = null)
    {
        if (!string.IsNullOrWhiteSpace(logDirectory))
        {
            LogDirectory = Path.GetFullPath(logDirectory);
            Directory.CreateDirectory(LogDirectory);
            string fileName = !string.IsNullOrWhiteSpace(exactFileName)
                ? exactFileName
                : $"{sessionPrefix}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.jsonl";
            JsonlFilePath = Path.Combine(LogDirectory, fileName);

            _queue = new BlockingCollection<QueueItem>(new ConcurrentQueue<QueueItem>());
            // True dedicated OS thread with synchronous file I/O so ThreadPool saturation never delays flushing or file close
            _writerThread = new Thread(() => WriterLoop(JsonlFilePath, _queue))
            {
                IsBackground = true,
                Name = "SF-TelemetryWriter"
            };
            _writerThread.Start();

            Log(0, "session", "session_start", TelemetrySeverity.Info, data: new Dictionary<string, object?>
            {
                ["schema"] = 2,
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
            case "dive_start": Interlocked.Increment(ref _dives); break;
            case "dive_grab": Interlocked.Increment(ref _diveGrabs); break;
            case "kick": Interlocked.Increment(ref _kicks); break;
            case "explosion_triggered": Interlocked.Increment(ref _explosions); break;
            case "object_destroyed": Interlocked.Increment(ref _objectsDestroyed); break;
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

        // Offload JSON serialization onto the dedicated background OS writer thread
        var q = _queue;
        if (q != null && !Volatile.Read(ref _disposed))
        {
            try { q.Add(new QueueItem { Event = ev }); }
            catch (InvalidOperationException) { }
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
            Interlocked.Increment(ref _frameSpikeCount);
            Log(tick, "client", "frame_spike", TelemetrySeverity.Warn, data: new Dictionary<string, object?>
            {
                ["frameMs"] = Math.Round(frameMs, 2)
            });
        }
    }

    /// <summary>
    /// Records combat counters on remote multiplayer clients from authoritative ReliableEvents
    /// so client .txt session reports accurately reflect match activity (instead of all zeros).
    /// </summary>
    public void RecordRemoteSimEvents(IReadOnlyList<SimEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            switch (e.Kind)
            {
                case SimEventKind.Explosion:
                    Interlocked.Increment(ref _explosions);
                    break;

                case SimEventKind.PlayerKilled:
                    Log(e.Tick, "combat", "player_killed", TelemetrySeverity.Info, e.TargetId, e.X, e.Y,
                        data: new Dictionary<string, object?> { ["killerId"] = e.ActorId, ["source"] = e.Name });
                    break;

                case SimEventKind.Sound:
                    if (e.Name.EndsWith("_FIRE", StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref _shotsFired);
                    else if (e.Name.StartsWith("BULLET_HIT", StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref _projectileHits);
                    else if (e.Name.Equals("MELEE_HIT", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("KATANA_HIT", StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref _meleeHits);
                    else if (e.Name.Equals("KICK_SWING", StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref _kicks);
                    else if (e.Name.Equals("CRATE_BREAK", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("BUSTWOOD", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("BUSTGLASS", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("GLASS_BREAK", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("GLASS_SHATTER", StringComparison.OrdinalIgnoreCase) ||
                             e.Name.Equals("BUSTMOLOTOV", StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref _objectsDestroyed);
                    break;
            }
        }
    }

    /// <summary>
    /// Records per-phase client frame timings (sim, render, UI, present/VSync, audio, GC Gen0)
    /// to diagnose frame-time spikes while keeping Superfighters.Core 100% headless.
    /// Separates OS window minimize/drag SwapBuffers stalls from genuine gameplay spikes.
    /// </summary>
    public void RecordFrameProfile(
        int tick,
        double frameMs,
        double simMs,
        double renderMs,
        double uiMs,
        double presentMs,
        double audioMs,
        int gcGen0Delta,
        bool isWindowPaused = false)
    {
        double workMs = simMs + renderMs + uiMs + audioMs;
        bool osPause = isWindowPaused || (presentMs > 250.0 && workMs < 25.0);
        if (osPause)
        {
            Interlocked.Increment(ref _windowPauseCount);
            lock (_statsLock)
            {
                if (presentMs > _maxWindowPauseMs) _maxWindowPauseMs = presentMs;
                _gcGen0Total += gcGen0Delta;
            }
            if (presentMs > 100.0)
            {
                Log(tick, "client", "window_pause", TelemetrySeverity.Info,
                    data: new Dictionary<string, object?>
                    {
                        ["presentMs"] = Math.Round(presentMs, 2),
                        ["workMs"] = Math.Round(workMs, 2)
                    });
            }
            return;
        }

        long sampleIndex;
        lock (_statsLock)
        {
            _frameMsSum += frameMs;
            _frameSamples++;
            if (frameMs > _maxFrameMs) _maxFrameMs = frameMs;

            _profileSamples++;
            sampleIndex = _profileSamples;
            _simMsSum += simMs;
            if (simMs > _maxSimMs) _maxSimMs = simMs;
            _renderMsSum += renderMs;
            if (renderMs > _maxRenderMs) _maxRenderMs = renderMs;
            _uiMsSum += uiMs;
            if (uiMs > _maxUiMs) _maxUiMs = uiMs;
            _presentMsSum += presentMs;
            if (presentMs > _maxPresentMs) _maxPresentMs = presentMs;
            _audioMsSum += audioMs;
            if (audioMs > _maxAudioMs) _maxAudioMs = audioMs;
            _gcGen0Total += gcGen0Delta;
        }

        bool isSpike = frameMs > 33.3;
        if (isSpike)
        {
            Interlocked.Increment(ref _frameSpikeCount);
        }

        if (isSpike || sampleIndex % 120 == 0)
        {
            Log(tick, "client", "frame_profile", isSpike ? TelemetrySeverity.Warn : TelemetrySeverity.Info,
                data: new Dictionary<string, object?>
                {
                    ["frameMs"] = Math.Round(frameMs, 2),
                    ["simMs"] = Math.Round(simMs, 2),
                    ["renderMs"] = Math.Round(renderMs, 2),
                    ["uiMs"] = Math.Round(uiMs, 2),
                    ["presentMs"] = Math.Round(presentMs, 2),
                    ["audioMs"] = Math.Round(audioMs, 2),
                    ["gcGen0"] = gcGen0Delta,
                    ["spike"] = isSpike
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
        double avgFrameMs, maxFrameMs, avgRttMs, maxRttMs, maxWinPauseMs;
        long profSamples, gcTotal, winPauses;
        double avgSim, maxSim, avgRen, maxRen, avgUi, maxUi, avgPre, maxPre, avgAud, maxAud;

        lock (_statsLock)
        {
            avgFrameMs = _frameSamples > 0 ? _frameMsSum / _frameSamples : 0;
            maxFrameMs = _maxFrameMs;
            avgRttMs = _rttSamples > 0 ? _rttMsSum / _rttSamples : 0;
            maxRttMs = _maxRttMs;
            winPauses = _windowPauseCount;
            maxWinPauseMs = _maxWindowPauseMs;

            profSamples = _profileSamples;
            gcTotal = _gcGen0Total;
            avgSim = profSamples > 0 ? _simMsSum / profSamples : 0;
            maxSim = _maxSimMs;
            avgRen = profSamples > 0 ? _renderMsSum / profSamples : 0;
            maxRen = _maxRenderMs;
            avgUi = profSamples > 0 ? _uiMsSum / profSamples : 0;
            maxUi = _maxUiMs;
            avgPre = profSamples > 0 ? _presentMsSum / profSamples : 0;
            maxPre = _maxPresentMs;
            avgAud = profSamples > 0 ? _audioMsSum / profSamples : 0;
            maxAud = _maxAudioMs;
        }

        double avgFps = avgFrameMs > 0.001 ? 1000.0 / avgFrameMs : 0;
        var duration = DateTime.UtcNow - SessionStartUtc;

        var sb = new StringBuilder();
        sb.AppendLine("# Superfighters Session Telemetry Summary (v2)");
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
        sb.AppendLine($"| Kicks / Jump-Kicks | {Kicks} |");
        sb.AppendLine($"| Dives / Dive-Grabs | {Dives} / {DiveGrabs} |");
        sb.AppendLine($"| Explosions | {Explosions} |");
        sb.AppendLine($"| Objects Destroyed | {ObjectsDestroyed} |");
        sb.AppendLine($"| Missing Sprites | {MissingSprites} |");
        sb.AppendLine($"| Missing Sounds | {MissingSounds} |");
        sb.AppendLine($"| User Bug Markers (F9) | {UserBugMarkers} |");
        if (_frameSamples > 0)
        {
            sb.AppendLine($"| Client FPS (Avg / Max Frame ms) | {avgFps:F1} FPS ({avgFrameMs:F2} ms avg / {maxFrameMs:F2} ms max) |");
            sb.AppendLine($"| Frame Spikes (>33.3 ms) | {FrameSpikeCount} / {_frameSamples} ({100.0 * FrameSpikeCount / _frameSamples:F1}%) |");
        }
        if (_rttSamples > 0)
            sb.AppendLine($"| Network RTT (Avg / Max ms) | {avgRttMs:F1} ms / {maxRttMs:F1} ms |");
        sb.AppendLine();

        if (profSamples > 0)
        {
            sb.AppendLine("## Frame-Phase Profiler Breakdown");
            sb.AppendLine("| Phase | Avg (ms) | Max (ms) |");
            sb.AppendLine("|---|---:|---:|");
            sb.AppendLine($"| Simulation (`simMs`) | {avgSim:F2} | {maxSim:F2} |");
            sb.AppendLine($"| World Render (`renderMs`) | {avgRen:F2} | {maxRen:F2} |");
            sb.AppendLine($"| Menu / HUD UI (`uiMs`) | {avgUi:F2} | {maxUi:F2} |");
            sb.AppendLine($"| Audio (`audioMs`) | {avgAud:F2} | {maxAud:F2} |");
            sb.AppendLine($"| Present / VSync (`presentMs`) | {avgPre:F2} | {maxPre:F2} |");
            if (winPauses > 0)
                sb.AppendLine($"| OS Window Pauses (minimize/drag) | {winPauses} events | {maxWinPauseMs:F2} |");
            sb.AppendLine($"| GC Gen0 Collections | {gcTotal} total | - |");
            sb.AppendLine();
        }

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
        string md = BuildSummaryMarkdown();
        string summaryPath = Path.Combine(LogDirectory, "latest_summary.md");
        File.WriteAllText(summaryPath, md, Encoding.UTF8);

        if (!string.IsNullOrWhiteSpace(MirrorSummaryPath))
        {
            try
            {
                string? dir = Path.GetDirectoryName(MirrorSummaryPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(MirrorSummaryPath, md, Encoding.UTF8);
            }
            catch
            {
            }
        }
        return summaryPath;
    }

    public string? WriteSessionManifest(string sessionId, string? videoFile = null, int videoFps = 0, DateTime? videoStartUtc = null)
    {
        if (string.IsNullOrWhiteSpace(LogDirectory)) return null;
        // Never allow ProcessExit fallback (videoFile == null) to wipe out an already-written manifest with video metadata
        if (_manifestWrittenWithVideo && string.IsNullOrWhiteSpace(videoFile))
            return Path.Combine(LogDirectory, "session_manifest.json");
        if (!string.IsNullOrWhiteSpace(videoFile))
            _manifestWrittenWithVideo = true;

        string manifestPath = Path.Combine(LogDirectory, "session_manifest.json");
        var payload = new Dictionary<string, object?>
        {
            ["schemaVersion"] = 2,
            ["source"] = "remake",
            ["sessionId"] = sessionId,
            ["sessionDir"] = LogDirectory,
            ["startedUtc"] = SessionStartUtc.ToString("O"),
            ["videoStartUtc"] = videoStartUtc?.ToString("O"),
            ["endedUtc"] = DateTime.UtcNow.ToString("O"),
            ["mode"] = ModeLabel,
            ["mapId"] = MapId,
            ["videoEnabled"] = !string.IsNullOrWhiteSpace(videoFile),
            ["videoFile"] = videoFile,
            ["videoFps"] = videoFps,
            ["telemetryFile"] = JsonlFilePath != null ? Path.GetFileName(JsonlFilePath) : null,
            ["summaryFile"] = "latest_summary.md",
            ["totalEvents"] = TotalEvents,
            ["frameSpikes"] = FrameSpikeCount
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(payload, PrettyJsonOptions), Encoding.UTF8);
        return manifestPath;
    }

    public void Flush()
    {
        var q = _queue;
        if (q != null && !Volatile.Read(ref _disposed))
        {
            using var signal = new ManualResetEventSlim(false);
            try
            {
                q.Add(new QueueItem { FlushSignal = signal });
                signal.Wait(TimeSpan.FromSeconds(5));
            }
            catch (InvalidOperationException) { }
        }
        WriteSummaryFile();
    }

    private static void WriterLoop(string path, BlockingCollection<QueueItem> queue)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 16384, useAsync: false);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 16384) { AutoFlush = false };
            int unflushed = 0;

            foreach (var item in queue.GetConsumingEnumerable())
            {
                if (item.Event != null)
                {
                    string line = JsonSerializer.Serialize(item.Event, JsonOptions);
                    writer.WriteLine(line);
                    unflushed++;
                    if (unflushed >= 64)
                    {
                        writer.Flush();
                        unflushed = 0;
                    }
                }
                if (item.FlushSignal != null)
                {
                    if (unflushed > 0)
                    {
                        writer.Flush();
                        stream.Flush();
                        unflushed = 0;
                    }
                    try { item.FlushSignal.Set(); } catch (ObjectDisposedException) { }
                }
                else if (unflushed > 0 && queue.Count == 0)
                {
                    writer.Flush();
                    unflushed = 0;
                }
            }

            if (unflushed > 0)
                writer.Flush();
            stream.Flush();
        }
        catch
        {
        }
    }

    /// <summary>
    /// Exports a single self-contained plain-text telemetry report (.txt) suitable for sharing
    /// over Discord/WhatsApp after playtests (summary, hardware/network metadata, event-type
    /// breakdown, anomalies/warnings/errors/network log, and embedded JSONL stream).
    /// Safe to invoke either before or after Dispose().
    /// </summary>
    public string? WriteFullTextReport(
        string? outputPath = null,
        string? mirrorPath = null,
        IReadOnlyDictionary<string, string>? metadata = null,
        long maxEmbeddedJsonlBytes = 6L * 1024L * 1024L)
    {
        if (!Volatile.Read(ref _disposed))
            Flush();

        string? targetPath = outputPath;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            if (string.IsNullOrWhiteSpace(LogDirectory)) return null;
            targetPath = Path.Combine(LogDirectory, $"telemetria_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        }

        string? targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDir))
            Directory.CreateDirectory(targetDir);

        var eventCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var keyLines = new List<string>(256);
        long totalJsonlLines = 0;
        long jsonlFileSize = 0;
        bool hasJsonl = !string.IsNullOrEmpty(JsonlFilePath) && File.Exists(JsonlFilePath);

        if (hasJsonl)
        {
            try
            {
                jsonlFileSize = new FileInfo(JsonlFilePath!).Length;
                using var fs = new FileStream(JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string? line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    totalJsonlLines++;
                    string cat = "unknown";
                    string evt = "unknown";
                    bool isImportant = false;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("Category", out var cProp)) cat = cProp.GetString() ?? "unknown";
                        if (root.TryGetProperty("EventType", out var eProp)) evt = eProp.GetString() ?? "unknown";
                        int sev = root.TryGetProperty("Severity", out var sProp) && sProp.ValueKind == JsonValueKind.Number
                            ? sProp.GetInt32()
                            : 0;
                        bool isWarnOrErr = sev >= 1 ||
                            (root.TryGetProperty("Severity", out var sStr) && sStr.ValueKind == JsonValueKind.String &&
                             !string.Equals(sStr.GetString(), "Info", StringComparison.OrdinalIgnoreCase));
                        isImportant = isWarnOrErr ||
                            cat.Equals("network", StringComparison.OrdinalIgnoreCase) ||
                            cat.Equals("anomaly", StringComparison.OrdinalIgnoreCase) ||
                            cat.Equals("session", StringComparison.OrdinalIgnoreCase) ||
                            evt.Equals("menu_state", StringComparison.OrdinalIgnoreCase) ||
                            evt.Equals("USER_BUG_MARKER", StringComparison.OrdinalIgnoreCase) ||
                            evt.Equals("unhandled_exception", StringComparison.OrdinalIgnoreCase) ||
                            evt.Equals("player_killed", StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        isImportant = true;
                    }

                    string key = $"{cat}/{evt}";
                    eventCounts[key] = eventCounts.TryGetValue(key, out int c) ? c + 1 : 1;
                    if (isImportant && keyLines.Count < 4000)
                        keyLines.Add(line);
                }
            }
            catch (Exception ex)
            {
                keyLines.Add($"[REPORT_READ_WARNING] Failed to scan JSONL: {ex.Message}");
            }
        }

        using (var outFs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read))
        using (var w = new StreamWriter(outFs, new UTF8Encoding(false), 32768))
        {
            w.WriteLine("========================================================================");
            w.WriteLine("  SUPERFIGHTERS REMAKE - RELATORIO COMPLETO DE TELEMETRIA (.TXT)");
            w.WriteLine("========================================================================");
            w.WriteLine($"Gerado (Local): {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
            w.WriteLine($"Gerado (UTC):   {DateTime.UtcNow:O}");
            w.WriteLine($"Arquivo JSONL:  {(hasJsonl ? $"{Path.GetFileName(JsonlFilePath)} ({totalJsonlLines:N0} linhas, {jsonlFileSize / 1024.0:F1} KB)" : "(nenhum)")}");
            if (metadata != null && metadata.Count > 0)
            {
                w.WriteLine();
                w.WriteLine("--- AMBIENTE & SESSAO ---");
                foreach (var kv in metadata)
                    w.WriteLine($"{kv.Key}: {kv.Value}");
            }

            w.WriteLine();
            w.WriteLine(BuildSummaryMarkdown().TrimEnd());
            w.WriteLine();

            w.WriteLine("========================================================================");
            w.WriteLine("  CONTAGEM POR TIPO DE EVENTO (Category/EventType)");
            w.WriteLine("========================================================================");
            if (eventCounts.Count == 0)
            {
                w.WriteLine("(nenhum evento registrado)");
            }
            else
            {
                foreach (var kv in eventCounts.OrderByDescending(x => x.Value))
                    w.WriteLine($"- {kv.Key}: {kv.Value:N0}");
            }

            w.WriteLine();
            w.WriteLine("========================================================================");
            w.WriteLine($"  EVENTOS CHAVE: REDE / ANOMALIAS / AVISOS / ERROS / MENUS / F9 ({keyLines.Count:N0})");
            w.WriteLine("========================================================================");
            if (keyLines.Count == 0)
            {
                w.WriteLine("(nenhum evento chave registrado)");
            }
            else
            {
                for (int i = 0; i < keyLines.Count; i++)
                    w.WriteLine(keyLines[i]);
            }

            if (hasJsonl)
            {
                w.WriteLine();
                w.WriteLine("========================================================================");
                if (jsonlFileSize <= maxEmbeddedJsonlBytes)
                {
                    w.WriteLine($"  LOG COMPLETO JSONL ({totalJsonlLines:N0} linhas, {jsonlFileSize / 1024.0:F1} KB)");
                    w.WriteLine("========================================================================");
                    using var fs = new FileStream(JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    string? line;
                    while ((line = sr.ReadLine()) != null)
                        w.WriteLine(line);
                }
                else
                {
                    w.WriteLine($"  LOG JSONL COMPACTADO (bruto={jsonlFileSize / (1024.0 * 1024.0):F2} MB > limite={maxEmbeddedJsonlBytes / (1024.0 * 1024.0):F1} MB)");
                    w.WriteLine("  Inclui 100% dos eventos nao-player_tick + amostra de player_tick.");
                    w.WriteLine($"  Arquivo bruto integral preservado em: {JsonlFilePath}");
                    w.WriteLine("========================================================================");
                    long writtenBytes = 0;
                    long tickLineIdx = 0;
                    using var fs = new FileStream(JsonlFilePath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    string? line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        bool isPlayerTick = line.Contains("\"player_tick\"", StringComparison.Ordinal);
                        if (isPlayerTick)
                        {
                            tickLineIdx++;
                            if ((tickLineIdx % 8) != 0) continue;
                        }
                        if (writtenBytes + line.Length > maxEmbeddedJsonlBytes)
                        {
                            w.WriteLine($"[TRUNCATED_AT_LIMIT] Restante disponivel em {Path.GetFileName(JsonlFilePath)}");
                            break;
                        }
                        w.WriteLine(line);
                        writtenBytes += line.Length + 2;
                    }
                }
            }
            w.Flush();
        }

        if (!string.IsNullOrWhiteSpace(mirrorPath) &&
            !string.Equals(Path.GetFullPath(mirrorPath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string? mDir = Path.GetDirectoryName(mirrorPath);
                if (!string.IsNullOrEmpty(mDir)) Directory.CreateDirectory(mDir);
                File.Copy(targetPath, mirrorPath, overwrite: true);
            }
            catch
            {
            }
        }

        return targetPath;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _disposed)) return;
        Volatile.Write(ref _disposed, true);
        try { _queue?.CompleteAdding(); } catch (ObjectDisposedException) { }
        _writerThread?.Join(TimeSpan.FromSeconds(10));
        _queue?.Dispose();
        WriteSummaryFile();
    }
}
