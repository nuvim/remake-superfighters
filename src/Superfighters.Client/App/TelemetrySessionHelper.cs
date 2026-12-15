using System.Globalization;
using Superfighters.Client.Telemetry;
using Superfighters.Client.UI;
using Superfighters.Content;
using Superfighters.Core.Telemetry;
using Superfighters.Net;

namespace Superfighters.Client.App;

public sealed class SessionCliOptions
{
    public string? CustomSessionDir { get; init; }
    public string? RecordVideoPath { get; init; }
    public int RecordVideoFps { get; init; } = 30;
    public bool RecordWatermark { get; init; }
    public double AutoExitSeconds { get; init; }

    public static SessionCliOptions Parse(string[] args)
    {
        string? customSessionDir = null;
        string? recordVideoPath = null;
        int recordVideoFps = 30;
        bool recordWatermark = false;
        double autoExitSeconds = 0;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--session-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                customSessionDir = Path.GetFullPath(args[++i]);
                recordWatermark = true;
            }
            else if (args[i].Equals("--record", StringComparison.OrdinalIgnoreCase))
            {
                recordWatermark = true;
            }
            else if (args[i].Equals("--record-video", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                recordVideoPath = Path.GetFullPath(args[++i]);
                recordWatermark = true;
            }
            else if (args[i].Equals("--video-fps", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                int.TryParse(args[++i], out recordVideoFps);
                recordVideoFps = Math.Clamp(recordVideoFps, 10, 60);
            }
            else if (args[i].Equals("--auto-exit-seconds", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out autoExitSeconds);
            }
        }

        return new SessionCliOptions
        {
            CustomSessionDir = customSessionDir,
            RecordVideoPath = recordVideoPath,
            RecordVideoFps = recordVideoFps,
            RecordWatermark = recordWatermark,
            AutoExitSeconds = autoExitSeconds
        };
    }
}

/// <summary>
/// Manages session telemetry logging, video recording hooks, crash handlers,
/// and the automatic end-of-session text report export.
/// </summary>
public sealed class TelemetrySessionHelper : IDisposable
{
    private readonly RuntimePaths _paths;
    private readonly GameContentRegistry _content;
    private readonly SessionCliOptions _options;
    private readonly string _sessionId;
    private bool _manifestWritten;
    private int _telemetryFinalized;
    private string? _lastFatalError;

    public string ActiveLogsDir { get; }
    public TelemetryLogger Telemetry { get; }
    public ClientVideoRecorder? VideoRecorder { get; }

    public string LastNetworkSummary { get; set; } = "nenhuma";
    public string LastPlayerName { get; set; } = Environment.UserName;
    public string LastControlsPreset { get; set; } = "ClassicFlash";

    public TelemetrySessionHelper(RuntimePaths paths, GameContentRegistry content, SessionCliOptions options)
    {
        _paths = paths;
        _content = content;
        _options = options;

        ActiveLogsDir = options.CustomSessionDir ?? paths.LogsDir;
        _sessionId = options.CustomSessionDir != null
            ? Path.GetFileName(options.CustomSessionDir)
            : $"remake_{DateTime.UtcNow:yyyyMMdd_HHmmss}";

        string? videoMetaPath = options.RecordVideoPath != null
            ? Path.Combine(Path.GetDirectoryName(options.RecordVideoPath)!, "video_meta.json")
            : null;
        VideoRecorder = options.RecordVideoPath != null
            ? new ClientVideoRecorder(options.RecordVideoPath, options.RecordVideoFps, videoMetaPath)
            : null;

        Telemetry = new TelemetryLogger(
            ActiveLogsDir,
            "session",
            exactFileName: options.CustomSessionDir != null ? "telemetry.jsonl" : null)
        {
            ModeLabel = "menu",
            MapId = "storage",
            EnablePlayerTickStream = true,
            MirrorSummaryPath = options.CustomSessionDir != null ? Path.Combine(paths.LogsDir, "latest_summary.md") : null
        };

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        FinalizeSession(includeVideoManifest: false, fatalError: e.ExceptionObject?.ToString() ?? "Unknown unhandled exception");
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        FinalizeSession(includeVideoManifest: false);
    }

    public void FinalizeSession(bool includeVideoManifest, string? fatalError = null)
    {
        if (fatalError != null) _lastFatalError = fatalError;
        if (Interlocked.Exchange(ref _telemetryFinalized, 1) != 0) return;

        try
        {
            if (fatalError != null)
            {
                Telemetry.Log(0, "client", "unhandled_exception", TelemetrySeverity.Error,
                    data: new Dictionary<string, object?> { ["error"] = fatalError });
            }

            Telemetry.Log(0, "session", "session_end", TelemetrySeverity.Info,
                data: new Dictionary<string, object?>
                {
                    ["mode"] = Telemetry.ModeLabel,
                    ["player"] = LastPlayerName,
                    ["netSummary"] = LastNetworkSummary,
                    ["fatal"] = fatalError != null
                });

            Telemetry.Flush();
            if (_options.CustomSessionDir != null && !_manifestWritten)
            {
                _manifestWritten = true;
                if (includeVideoManifest)
                {
                    Telemetry.WriteSessionManifest(
                        _sessionId,
                        videoFile: _options.RecordVideoPath != null && File.Exists(_options.RecordVideoPath) ? Path.GetFileName(_options.RecordVideoPath) : null,
                        videoFps: _options.RecordVideoPath != null ? _options.RecordVideoFps : 0,
                        videoStartUtc: VideoRecorder?.VideoStartUtc);
                }
                else
                {
                    Telemetry.WriteSessionManifest(_sessionId);
                }
            }

            Telemetry.Dispose();

            string safeName = SanitizeFileToken(LastPlayerName ?? Environment.MachineName);
            string stampLocal = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string txtPath = _options.CustomSessionDir != null
                ? Path.Combine(_options.CustomSessionDir, $"telemetria_{safeName}_{stampLocal}.txt")
                : Path.Combine(ActiveLogsDir, $"telemetria_{safeName}_{stampLocal}.txt");
            string mirrorTxtPath = !string.IsNullOrWhiteSpace(_paths.LatestTelemetryPath)
                ? _paths.LatestTelemetryPath
                : Path.Combine(_paths.BaseRoot, "telemetria_ultima_sessao.txt");

            var meta = new Dictionary<string, string>
            {
                ["Versao"] = MenuSystem.DisplayVersion,
                ["ModoInstalacao"] = _paths.IsPortable ? "Portatil" : "Instalado (%LOCALAPPDATA%)",
                ["Jogador"] = LastPlayerName ?? "Fighter",
                ["Maquina"] = Environment.MachineName,
                ["Sistema"] = Environment.OSVersion.ToString(),
                ["CPUs"] = Environment.ProcessorCount.ToString(),
                ["ContentHash"] = _content.ContentHash,
                ["Mods"] = _content.LoadedMods.Count == 0 ? "nenhum (base)" : string.Join(", ", _content.LoadedMods.Select(m => $"{m.Id}@{m.Version}")),
                ["Controles"] = LastControlsPreset ?? "ClassicFlash",
                ["IPsLocais"] = FormatLocalIpsSummary(),
                ["ResumoRede"] = LastNetworkSummary ?? "nenhuma",
                ["CrashFatal"] = _lastFatalError ?? "nao"
            };

            Telemetry.WriteFullTextReport(outputPath: txtPath, mirrorPath: mirrorTxtPath, metadata: meta);
        }
        catch
        {
        }
    }

    public static string SanitizeFileToken(string raw)
    {
        var chars = raw.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(18).ToArray();
        return chars.Length > 0 ? new string(chars) : "player";
    }

    public static string FormatLocalIpsSummary()
    {
        try
        {
            var ips = NetConfig.GetLocalIpv4Addresses();
            if (ips.Count == 0) return "127.0.0.1";
            return string.Join(" | ", ips.Select(a => $"{(a.IsRadminVpn ? "[RADMIN]" : "[LAN]")} {a.IpAddress} ({a.AdapterName})"));
        }
        catch
        {
            return "(indisponivel)";
        }
    }

    public void Dispose()
    {
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        VideoRecorder?.Dispose();
        FinalizeSession(includeVideoManifest: true);
    }
}
