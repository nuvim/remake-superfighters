using System.Numerics;
using Raylib_cs;
using Superfighters.Content.Models;

namespace Superfighters.Client.Rendering;

/// <summary>
/// 1:1 port of Code/Handler/Cam.as (dynamic multi-player framing, smooth zoom, mapArea clamping + Shake offset).
/// </summary>
public sealed class CameraController
{
    private const double SizeIncrease = 40.0; // AS3: Cam.as:9
    private const double MinFrameWidth = 220.0;
    private const double MinFrameHeight = 165.0;
    private static readonly RectDef DefaultMapArea = new() { X = 23, Y = -26, Width = 477, Height = 365 };

    private double _curCenterX = 260;
    private double _curCenterY = 180;
    private double _curZoom = 2.0;
    private double _fastSnapTimer;
    private bool _initialized;

    public bool ShowAll { get; set; }
    public bool EnableScreenShake { get; set; } = true;

    public void Reset()
    {
        _initialized = false;
        _fastSnapTimer = 0;
    }

    public Camera2D ComputeCamera(RenderWorldState world, int screenWidth, int screenHeight, double dtSeconds)
    {
        screenWidth = Math.Max(320, screenWidth);
        screenHeight = Math.Max(240, screenHeight);

        RectDef mapArea = world.Map?.MapArea ?? DefaultMapArea;
        double aspect = (double)screenWidth / screenHeight;

        double desiredCenterX, desiredCenterY, desiredZoom;

        if (ShowAll)
        {
            desiredCenterX = mapArea.X + mapArea.Width * 0.5;
            desiredCenterY = mapArea.Y + mapArea.Height * 0.5;
            desiredZoom = Math.Min(screenWidth / Math.Max(1.0, mapArea.Width), screenHeight / Math.Max(1.0, mapArea.Height));
        }
        else
        {
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;
            int tracked = 0;

            for (int i = 0; i < world.Players.Count; i++)
            {
                var p = world.Players[i];
                if (p.CameraIgnoreMe || p.Gone) continue;
                tracked++;
                if (p.PosX < minX) minX = p.PosX;
                if (p.PosX > maxX) maxX = p.PosX;
                if (p.PosY - 18 < minY) minY = p.PosY - 18;
                if (p.PosY > maxY) maxY = p.PosY;
            }

            if (tracked == 0)
            {
                desiredCenterX = mapArea.X + mapArea.Width * 0.5;
                desiredCenterY = mapArea.Y + mapArea.Height * 0.5;
                desiredZoom = Math.Min(screenWidth / Math.Max(1.0, mapArea.Width), screenHeight / Math.Max(1.0, mapArea.Height));
            }
            else
            {
                // AS3: Cam.as:150-155
                double padX = SizeIncrease * 4.0;
                double padY = SizeIncrease * 3.0;
                double rawW = Math.Max(MinFrameWidth, (maxX - minX) + padX);
                double rawH = Math.Max(MinFrameHeight, (maxY - minY) + padY);
                double cx = (minX + maxX) * 0.5;
                double cy = (minY + maxY) * 0.5;

                // Match screen aspect ratio while keeping all tracked players visible
                if (rawW / rawH < aspect) rawW = rawH * aspect;
                else rawH = rawW / aspect;

                double zoomX = screenWidth / Math.Max(1.0, rawW);
                double zoomY = screenHeight / Math.Max(1.0, rawH);
                double minFitZoom = Math.Min(screenWidth / Math.Max(1.0, mapArea.Width), screenHeight / Math.Max(1.0, mapArea.Height));
                // Avoid horizontal void bleed on 16:9 when fighters don't span full vertical height
                double coverWidthZoom = screenWidth / Math.Max(1.0, mapArea.Width);
                bool fitsVertAtCover = (maxY - minY + SizeIncrease * 1.5) <= (screenHeight / coverWidthZoom);
                double minAllowedZoom = fitsVertAtCover ? Math.Max(minFitZoom, coverWidthZoom) : minFitZoom;
                desiredZoom = Math.Max(minAllowedZoom, Math.Min(zoomX, zoomY));

                // Clamp actual visible viewport strictly inside mapArea (or center symmetrically if wider/taller)
                double viewW = screenWidth / Math.Max(0.01, desiredZoom);
                double viewH = screenHeight / Math.Max(0.01, desiredZoom);
                desiredCenterX = viewW >= mapArea.Width
                    ? mapArea.X + mapArea.Width * 0.5
                    : Math.Clamp(cx, mapArea.X + viewW * 0.5, mapArea.X + mapArea.Width - viewW * 0.5);
                desiredCenterY = viewH >= mapArea.Height
                    ? mapArea.Y + mapArea.Height * 0.5
                    : Math.Clamp(cy, mapArea.Y + viewH * 0.5, mapArea.Y + mapArea.Height - viewH * 0.5);
            }
        }

        if (world.PortalFastSnapRequested)
        {
            world.PortalFastSnapRequested = false;
            _fastSnapTimer = 0.25; // AS3 Cam.as 3-tick fast-follow after portal teleport
        }

        if (!_initialized)
        {
            _curCenterX = desiredCenterX;
            _curCenterY = desiredCenterY;
            _curZoom = desiredZoom;
            _initialized = true;
        }
        else
        {
            double clampedDt = Math.Clamp(dtSeconds, 0.001, 0.1);
            double rate = _fastSnapTimer > 0 ? 20.0 : 7.5;
            if (_fastSnapTimer > 0) _fastSnapTimer = Math.Max(0, _fastSnapTimer - clampedDt);
            // Smooth exponential damping matching Cam.as 8-tick (normal) / 3-tick (portal fast snap)
            double blend = 1.0 - Math.Exp(-rate * clampedDt);
            _curCenterX += (desiredCenterX - _curCenterX) * blend;
            _curCenterY += (desiredCenterY - _curCenterY) * blend;
            _curZoom += (desiredZoom - _curZoom) * blend;
        }

        double sx = EnableScreenShake ? world.ShakeX : 0.0;
        double sy = EnableScreenShake ? world.ShakeY : 0.0;
        return new Camera2D
        {
            Offset = new Vector2(screenWidth * 0.5f, screenHeight * 0.5f),
            Target = new Vector2((float)(_curCenterX + sx), (float)(_curCenterY + sy)),
            Rotation = 0f,
            Zoom = (float)Math.Clamp(_curZoom, 0.5, 6.0)
        };
    }
}
