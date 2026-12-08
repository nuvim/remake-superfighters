using Raylib_cs;
using Superfighters.Core.Simulation;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Telemetry;

/// <summary>
/// Handles the F9 In-Game Bug Marker workflow:
/// 1. Dumps last 120 ticks to JSONL + saves deterministic logs/repro_<ts>.sfrep
/// 2. Captures a hitbox-overlay screenshot to logs/bug_<ts>.png
/// 3. Displays a confirmation toast in HUD.
/// </summary>
public sealed class ClientBugMarker
{
    public string? PendingScreenshotPath { get; private set; }
    public string? LastToastMessage { get; private set; }
    public double ToastTimerSeconds { get; private set; }
    public bool ForceDebugOverlayForCapture => PendingScreenshotPath != null;

    public (string? ReplayPath, string ScreenshotPath) Trigger(
        GameSimulation? localSim,
        TelemetryLogger? telemetry,
        string logsDirectory,
        string? note = null,
        double? videoOffsetSeconds = null)
    {
        Directory.CreateDirectory(logsDirectory);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        string screenshotPath = Path.Combine(logsDirectory, $"bug_{stamp}.png");
        string? replayPath = null;
        string fullNote = videoOffsetSeconds.HasValue
            ? $"{note ?? "F9 user bug marker"} [vid={videoOffsetSeconds.Value:F2}s]"
            : (note ?? "F9 user bug marker");

        if (localSim != null)
        {
            replayPath = localSim.TriggerUserBugMarker(logsDirectory, fullNote);
        }
        else
        {
            telemetry?.Log(0, "client", "USER_BUG_MARKER", TelemetrySeverity.Warn,
                data: new Dictionary<string, object?>
                {
                    ["note"] = fullNote,
                    ["screenshot"] = Path.GetFileName(screenshotPath),
                    ["videoOffsetSec"] = videoOffsetSeconds.HasValue ? Math.Round(videoOffsetSeconds.Value, 2) : null
                });
            telemetry?.Flush();
        }

        PendingScreenshotPath = screenshotPath;
        return (replayPath, screenshotPath);
    }

    public void CapturePendingScreenshotBeforeEndDrawing()
    {
        if (PendingScreenshotPath == null) return;
        string path = PendingScreenshotPath;
        PendingScreenshotPath = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Flush queued screen-space HUD & DebugOverlay batch to GPU before reading framebuffer
            Rlgl.DrawRenderBatchActive();
            Image img = Raylib.LoadImageFromScreen();
            if (img.Width > 0 && img.Height > 0)
            {
                Raylib.ExportImage(img, path);
                Raylib.UnloadImage(img);
            }
            if (!File.Exists(path))
            {
                Raylib.TakeScreenshot(path);
            }
            LastToastMessage = File.Exists(path)
                ? $"F9 Bug Marker saved! {Path.GetFileName(path)}"
                : "F9 Bug Marker: screenshot failed!";
            ToastTimerSeconds = 3.5;
        }
        catch (Exception ex)
        {
            LastToastMessage = $"F9 Bug Marker error: {ex.Message}";
            ToastTimerSeconds = 3.5;
        }
    }

    public void Update(double dt)
    {
        if (ToastTimerSeconds > 0)
            ToastTimerSeconds = Math.Max(0, ToastTimerSeconds - dt);
    }
}
