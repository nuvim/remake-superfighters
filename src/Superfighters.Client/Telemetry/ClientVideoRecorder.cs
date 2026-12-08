using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Raylib_cs;

namespace Superfighters.Client.Telemetry;

/// <summary>
/// Built-in Raylib framebuffer-to-FFmpeg MP4 recorder.
/// Captures exact OpenGL pixels (menus + gameplay + HUD + F8 watermark) even when the
/// window is unfocused or behind other windows, without ever capturing desktop pixels.
/// Encoding runs asynchronously on a dedicated background worker so the render thread stays smooth.
/// </summary>
public sealed class ClientVideoRecorder : IDisposable
{
    private readonly struct QueuedFrame
    {
        public byte[] Buffer { get; init; }
        public int Length { get; init; }
        public int Repeat { get; init; }
    }

    private readonly string _videoPath;
    private readonly string? _metaPath;
    private readonly int _fps;
    private readonly BlockingCollection<QueuedFrame> _queue = new(boundedCapacity: 8);

    private Process? _ffmpeg;
    private Task? _writerTask;
    private int _width;
    private int _height;
    private bool _started;
    private bool _failed;
    private bool _disposed;
    private double _lastCaptureSec = -1;
    private long _uniqueGrabs;
    private long _outputFrames;
    private readonly Stopwatch _wallClock = new();

    public DateTime? VideoStartUtc { get; private set; }
    public bool IsActive => _started && !_failed && !_disposed;

    public ClientVideoRecorder(string videoPath, int fps = 30, string? metaPath = null)
    {
        _videoPath = Path.GetFullPath(videoPath);
        _metaPath = string.IsNullOrWhiteSpace(metaPath) ? null : Path.GetFullPath(metaPath);
        _fps = Math.Clamp(fps, 10, 60);
    }

    /// <summary>
    /// Call right before Raylib.EndDrawing(). Samples the exact OpenGL framebuffer at target FPS.
    /// </summary>
    public void CaptureFrameBeforeEndDrawing(double elapsedSeconds)
    {
        if (_disposed || _failed) return;

        double interval = 1.0 / _fps;
        if (_lastCaptureSec >= 0 && (elapsedSeconds - _lastCaptureSec) < interval * 0.85)
            return;

        int sw = Raylib.GetScreenWidth();
        int sh = Raylib.GetScreenHeight();
        if (sw < 64 || sh < 64) return;

        if (!_started)
        {
            if (!StartFfmpeg(sw, sh))
            {
                _failed = true;
                return;
            }
            _started = true;
            VideoStartUtc = DateTime.UtcNow;
            _wallClock.Start();
        }

        // Skip frame if encoder queue is already saturated so we never stall the render thread
        if (_queue.Count >= _queue.BoundedCapacity - 1)
            return;

        try
        {
            Rlgl.DrawRenderBatchActive();
            Image img = Raylib.LoadImageFromScreen();
            // Resize seamlessly when the user maximizes or resizes the window instead of stopping recording permanently
            if (img.Width > 0 && img.Height > 0 && (img.Width != _width || img.Height != _height))
            {
                Raylib.ImageResizeNN(ref img, _width, _height);
            }
            int byteLen = _width * _height * 4;
            byte[]? frameBytes = CopyImageBytesPooled(ref img, _width, _height, byteLen);
            Raylib.UnloadImage(img);
            if (frameBytes == null) return;

            _lastCaptureSec = elapsedSeconds;
            Interlocked.Increment(ref _uniqueGrabs);

            // Real-time CFR pacing: repeat frame if wallclock advanced multiple slots
            long targetFrames = Math.Max(_outputFrames + 1, (long)(_wallClock.Elapsed.TotalSeconds * _fps) + 1);
            int repeat = (int)Math.Clamp(targetFrames - _outputFrames, 1, _fps);
            if (_queue.TryAdd(new QueuedFrame { Buffer = frameBytes, Length = byteLen, Repeat = repeat }))
            {
                _outputFrames += repeat;
            }
            else
            {
                ArrayPool<byte>.Shared.Return(frameBytes);
            }
        }
        catch
        {
        }
    }

    private static unsafe byte[]? CopyImageBytesPooled(ref Image img, int expectedWidth, int expectedHeight, int byteLen)
    {
        if (img.Width != expectedWidth || img.Height != expectedHeight || img.Data == null)
            return null;
        if (img.Format != PixelFormat.UncompressedR8G8B8A8)
            Raylib.ImageFormat(ref img, PixelFormat.UncompressedR8G8B8A8);
        if (img.Data == null) return null;

        byte[] frameBytes = ArrayPool<byte>.Shared.Rent(byteLen);
        Marshal.Copy((IntPtr)img.Data, frameBytes, 0, byteLen);
        return frameBytes;
    }

    private bool StartFfmpeg(int width, int height)
    {
        _width = width;
        _height = height;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_videoPath)!);
            var psi = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = $"-y -loglevel warning -f rawvideo -pix_fmt rgba -s {width}x{height} -r {_fps} -i - -vf \"scale=trunc(iw/2)*2:trunc(ih/2)*2\" -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p -movflags +faststart \"{_videoPath}\"",
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            _ffmpeg = Process.Start(psi);
            if (_ffmpeg == null) return false;

            // Drain stdout/stderr asynchronously so FFmpeg never deadlocks on a full OS pipe buffer
            _ffmpeg.OutputDataReceived += (_, _) => { };
            _ffmpeg.ErrorDataReceived += (_, _) => { };
            _ffmpeg.BeginOutputReadLine();
            _ffmpeg.BeginErrorReadLine();

            _writerTask = Task.Factory.StartNew(() =>
            {
                try
                {
                    var stdin = _ffmpeg.StandardInput.BaseStream;
                    foreach (var item in _queue.GetConsumingEnumerable())
                    {
                        try
                        {
                            if (!_ffmpeg.HasExited)
                            {
                                for (int r = 0; r < item.Repeat; r++)
                                    stdin.Write(item.Buffer, 0, item.Length);
                            }
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(item.Buffer);
                        }
                    }
                    stdin.Flush();
                    stdin.Close();
                }
                catch
                {
                }
            }, TaskCreationOptions.LongRunning);

            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        try { _writerTask?.Wait(TimeSpan.FromSeconds(8)); } catch { }
        if (_ffmpeg != null)
        {
            try
            {
                if (!_ffmpeg.HasExited && !_ffmpeg.WaitForExit(8000))
                    _ffmpeg.Kill();
            }
            catch { }
            finally { _ffmpeg.Dispose(); }
        }
        _queue.Dispose();

        if (!string.IsNullOrWhiteSpace(_metaPath) && _started)
        {
            try
            {
                var meta = new
                {
                    videoStartUtc = VideoStartUtc?.ToString("O"),
                    width = _width,
                    height = _height,
                    fps = _fps,
                    frames = _outputFrames,
                    uniqueGrabs = Interlocked.Read(ref _uniqueGrabs)
                };
                File.WriteAllText(_metaPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }
}
