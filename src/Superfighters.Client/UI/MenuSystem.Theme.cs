using System.Numerics;
using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Client.Rendering;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Classic 2011 Noir Arcade drawing primitives &amp; micro-animation helpers for MenuSystem:
/// - Original distressed pixel logo header (images/3.png, TextureFilter.Point)
/// - Chamfered pixel portrait tiles mirroring Flash images/2141.png with live animated fighter sprites
/// - Double horizontal noir rules, industrial steel borders, left-rail sliding marker, and screen transitions.
/// </summary>
public sealed partial class MenuSystem
{
    public const int HeaderHeight = 78;
    public const int FooterHeight = 28;

    private FlashSpriteRenderer? _renderer;
    private double _uiTime;
    private AppScreen _lastScreen = (AppScreen)255;
    private float _screenAnim = 1f;
    private float _railMarkerY = -1f;
    private readonly double[] _portraitPoseTimers = new double[10];
    private float _pauseDrawerAnim;
    private bool _wasPaused;

    public void AttachRenderer(FlashSpriteRenderer renderer) => _renderer = renderer;

    public void UpdateAnimations(double dt, AppScreen currentScreen, bool isPaused)
    {
        float fdt = (float)Math.Clamp(dt, 0.0, 0.08);
        _uiTime += Math.Clamp(dt, 0.0, 0.1);

        if (currentScreen != _lastScreen)
        {
            _lastScreen = currentScreen;
            _screenAnim = 0f;
            _railMarkerY = -1f;
        }
        else if (_screenAnim < 1f)
        {
            _screenAnim = MathF.Min(1f, _screenAnim + fdt * 7.5f); // ~135ms crisp arcade slide-in
        }

        if (isPaused && !_wasPaused) _pauseDrawerAnim = 0f;
        _wasPaused = isPaused;
        if (isPaused)
            _pauseDrawerAnim = MathF.Min(1f, _pauseDrawerAnim + fdt * 8.5f);

        for (int i = 0; i < _portraitPoseTimers.Length; i++)
        {
            if (_portraitPoseTimers[i] > 0)
                _portraitPoseTimers[i] = Math.Max(0.0, _portraitPoseTimers[i] - dt);
        }
    }

    /// <summary>Triggers a brief live punch/pose animation inside a character portrait tile.</summary>
    public void TriggerPortraitPose(int slot, double seconds = 0.48)
    {
        if (slot >= 0 && slot < _portraitPoseTimers.Length)
            _portraitPoseTimers[slot] = seconds;
    }

    /// <summary>Snaps animations to their settled end state (for crisp automated visual audits).</summary>
    public void SnapAnimationsForAudit(double timeSec = 0.6)
    {
        _uiTime = timeSec;
        _screenAnim = 1f;
        _pauseDrawerAnim = 1f;
    }

    private float EaseOutCubic(float t)
    {
        float inv = 1f - Math.Clamp(t, 0f, 1f);
        return 1f - inv * inv * inv;
    }

    private int GetSlideOffsetPx(int distance = 18) => (int)MathF.Round((1f - EaseOutCubic(_screenAnim)) * distance);

    public static Color GetBotDifficultyColor(BotDifficultyPreset diff) => diff switch
    {
        BotDifficultyPreset.Easy => new Color(74, 206, 126, 255),
        BotDifficultyPreset.Normal => AccentCyan,
        BotDifficultyPreset.Hard => AccentGold,
        BotDifficultyPreset.Insane => AccentRed,
        _ => AccentCyan
    };

    public static string GetBotDifficultyShortLabel(BotDifficultyPreset diff) => diff switch
    {
        BotDifficultyPreset.Easy => "FÁCIL",
        BotDifficultyPreset.Normal => "NORMAL",
        BotDifficultyPreset.Hard => "DIFÍCIL",
        BotDifficultyPreset.Insane => "INSANO",
        _ => "NORMAL"
    };

    /// <summary>
    /// Draws a compact color-coded pill button (Team selector, Bot difficulty, Mode badge).
    /// </summary>
    private static bool DrawPillButton(Rectangle rect, string label, Color accent, int fontSize = 11, bool clickable = true, bool active = false)
    {
        var mouse = Raylib.GetMousePosition();
        bool hovered = clickable && Raylib.CheckCollisionPointRec(mouse, rect);
        bool clicked = hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);

        float mul = active ? 0.50f : (hovered ? 0.42f : 0.24f);
        var bg = new Color(
            (byte)Math.Clamp(accent.R * mul + 8, 0, 255),
            (byte)Math.Clamp(accent.G * mul + 8, 0, 255),
            (byte)Math.Clamp(accent.B * mul + 10, 0, 255),
            (byte)238);
        Raylib.DrawRectangleRec(rect, bg);
        Raylib.DrawRectangleLinesEx(rect, (hovered || active) ? 1.5f : 1.0f, (hovered || active) ? AccentGold : accent);

        int tw = UiText.Measure(label, fontSize);
        UiText.Draw(label, (int)(rect.X + (rect.Width - tw) * 0.5f), (int)(rect.Y + (rect.Height - fontSize) * 0.5f), fontSize, ChalkWhite);
        return clicked;
    }

    public static Color GetTeamTileColor(int team) => team switch
    {
        1 => new Color(30, 96, 206, 255),   // Blue squad
        2 => new Color(204, 38, 28, 255),   // Red squad
        3 => new Color(34, 152, 74, 255),   // Green squad
        4 => new Color(198, 138, 20, 255),  // Gold squad
        _ => new Color(216, 36, 16, 255)    // Iconic 2011 Superfighters vermilion (images/2141.png)
    };

    /// <summary>
    /// Draws a noir translucent panel with classic 2px pixel-chamfered corners and double top highlight rule.
    /// </summary>
    private static void DrawNoirPanel(int x, int y, int w, int h, Color? borderOverride = null, bool topRedAccent = false, byte bgAlpha = 228)
    {
        var border = borderOverride ?? PanelBorder;
        var bg = new Color((byte)8, (byte)10, (byte)14, bgAlpha);

        // Soft drop shadow
        Raylib.DrawRectangle(x + 4, y + 4, w, h, new Color(0, 0, 0, 125));
        // Main fill inset slightly at corners for subtle 2px pixel chamfer
        Raylib.DrawRectangle(x + 2, y, w - 4, h, bg);
        Raylib.DrawRectangle(x, y + 2, w, h - 4, bg);

        // Crisp 1px top highlight inside
        Raylib.DrawLine(x + 3, y + 1, x + w - 3, y + 1, new Color(255, 255, 255, 20));
        if (topRedAccent)
            Raylib.DrawRectangle(x + 2, y, w - 4, 3, AccentRed);

        // Chamfered perimeter lines
        Raylib.DrawLine(x + 2, y, x + w - 2, y, border);
        Raylib.DrawLine(x + 2, y + h, x + w - 2, y + h, border);
        Raylib.DrawLine(x, y + 2, x, y + h - 2, border);
        Raylib.DrawLine(x + w, y + 2, x + w, y + h - 2, border);

        // Corner bevel ticks (classic arcade look)
        Color tick = topRedAccent ? AccentGold : new Color(180, 188, 202, 210);
        Raylib.DrawRectangle(x + 1, y + 1, 2, 2, tick);
        Raylib.DrawRectangle(x + w - 2, y + 1, 2, 2, tick);
        Raylib.DrawRectangle(x + 1, y + h - 2, 2, 2, tick);
        Raylib.DrawRectangle(x + w - 2, y + h - 2, 2, 2, tick);
    }

    /// <summary>
    /// Draws the iconic 2011 chamfered fighter portrait box (mirroring Flash Sprite_2145 + images/2141.png)
    /// containing the ACTUAL animated character sprite from the GPU atlas or active loose-folder mod!
    /// </summary>
    private void DrawFighterPortraitTile(int x, int y, int size, int charIdx, int team, int poseSlot = -1, bool highlighted = false, int facing = 1)
    {
        Color tileCol = GetTeamTileColor(team);
        Color darkBand = new(
            (byte)(tileCol.R * 0.58f),
            (byte)(tileCol.G * 0.58f),
            (byte)(tileCol.B * 0.58f),
            (byte)255);

        int c = size >= 40 ? 3 : 2;
        // Dark outer matte backing
        Raylib.DrawRectangle(x, y, size, size, new Color(6, 7, 10, 255));
        // Chamfered colored tile (white corners just like Flash 2141.png!)
        Raylib.DrawRectangle(x + c, y + 1, size - c * 2, size - 2, tileCol);
        Raylib.DrawRectangle(x + 1, y + c, size - 2, size - c * 2, tileCol);
        // Subtle darker floor band for fighter feet contrast
        int floorH = Math.Max(6, size / 4);
        Raylib.DrawRectangle(x + 2, y + size - floorH - 1, size - 4, floorH, darkBand);
        // Subtle inner highlight at top
        Raylib.DrawLine(x + c + 1, y + 2, x + size - c - 1, y + 2, new Color(255, 255, 255, 65));

        // White chamfer frame (or muzzle-amber when focused)
        Color rim = highlighted ? AccentGold : ChalkWhite;
        Raylib.DrawLine(x + c, y, x + size - c, y, rim);
        Raylib.DrawLine(x + c, y + size, x + size - c, y + size, rim);
        Raylib.DrawLine(x, y + c, x, y + size - c, rim);
        Raylib.DrawLine(x + size, y + c, x + size, y + size - c, rim);
        Raylib.DrawRectangle(x + 1, y + 1, c - 1, c - 1, rim);
        Raylib.DrawRectangle(x + size - c, y + 1, c - 1, c - 1, rim);
        Raylib.DrawRectangle(x + 1, y + size - c, c - 1, c - 1, rim);
        Raylib.DrawRectangle(x + size - c, y + size - c, c - 1, c - 1, rim);

        // Render live animated fighter sprite inside (or crisp gold '?' when charIdx == 0 = Random)!
        if (charIdx <= 0)
        {
            int qSize = Math.Max(14, (int)(size * 0.52f));
            int qw = UiText.MeasureTitle("?", qSize);
            UiText.DrawTitle("?", x + (size - qw) / 2, y + (size - qSize) / 2 - 1, qSize, AccentGold);
        }
        else if (_renderer != null)
        {
            string anim = "IDLE";
            int frame = 1 + ((int)(_uiTime * 6.0) % 4);
            if (poseSlot >= 0 && poseSlot < _portraitPoseTimers.Length && _portraitPoseTimers[poseSlot] > 0)
            {
                anim = "PUNCH_01";
                double progress = 1.0 - (_portraitPoseTimers[poseSlot] / 0.48);
                frame = 1 + Math.Clamp((int)(progress * 6.0), 0, 5);
            }

            float zoom = size switch
            {
                >= 64 => 2.55f,
                >= 50 => 2.00f,
                >= 38 => 1.55f,
                _ => 1.05f
            };

            var inner = new Rectangle(x + 2, y + 2, size - 4, size - 4);
            _renderer.DrawCharacterPortrait(charIdx, inner, _uiTime, anim, frame, facing, zoom);
        }
        else
        {
            string initials = GetCharName(charIdx);
            if (initials.Length > 2) initials = initials[..2].ToUpperInvariant();
            int iw = UiText.MeasureTitle(initials, Math.Max(10, size / 3));
            UiText.DrawTitle(initials, x + (size - iw) / 2, y + size / 3, Math.Max(10, size / 3), ChalkWhite);
        }
    }

    /// <summary>
    /// Top Noir Header Bar featuring the authentic 2011 distressed pixel SUPERFIGHTERS logo (images/3.png),
    /// subtle crimson REMAKE badge, screen breadcrumb, and right-aligned player nickname + controller + mute pills.
    /// </summary>
    public void DrawNoirHeader(
        MenuState? st,
        int sw,
        string subtitle,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool muted = false,
        Action? onToggleMute = null,
        bool allowEditName = false)
    {
        // Solid jet-black bar echoing Flash Shape 1994
        Raylib.DrawRectangle(0, 0, sw, HeaderHeight, new Color(5, 6, 8, 252));

        // Double white-steel horizontal arcade stripe (matching images/3.png double bars!)
        Raylib.DrawLine(0, HeaderHeight - 4, sw, HeaderHeight - 4, new Color(230, 232, 236, 175));
        Raylib.DrawRectangle(0, HeaderHeight - 2, sw, 2, AccentRed);

        int logoLeft = 20;
        string logoAsset = string.IsNullOrWhiteSpace(_content.Brand.LogoAssetPath) ? "images/3.png" : _content.Brand.LogoAssetPath;
        var logoTex = _renderer?.GetOrLoadUiTexture(logoAsset);
        int badgeX;
        if (logoTex.HasValue && logoTex.Value.Width > 0)
        {
            var lt = logoTex.Value;
            // Crisp point-filtered scaling keeping exact aspect ratio (241x49 -> ~256x52)
            float targetH = 50f;
            float scale = targetH / lt.Height;
            float drawW = lt.Width * scale;
            Raylib.DrawTexturePro(
                lt,
                new Rectangle(0, 0, lt.Width, lt.Height),
                new Rectangle(logoLeft, (HeaderHeight - targetH - 3) * 0.5f, drawW, targetH),
                Vector2.Zero, 0f, ChalkWhite);
            badgeX = logoLeft + (int)drawW + 14;
        }
        else
        {
            // Clean typographic fallback if logo asset is absent (or replaced in emergency rebrand)
            string brandTitle = (string.IsNullOrWhiteSpace(_content.Brand.GameName) ? "SUPERFIGHTERS" : _content.Brand.GameName).ToUpperInvariant();
            int titleW = Math.Max(220, UiText.MeasureTitle(brandTitle, 28) + 8);
            Raylib.DrawRectangle(logoLeft, 14, titleW, 2, ChalkWhite);
            UiText.DrawTitle(brandTitle, logoLeft, 20, 28, ChalkWhite);
            Raylib.DrawRectangle(logoLeft, 56, titleW, 2, ChalkWhite);
            badgeX = logoLeft + titleW + 12;
        }

        // Compact REMAKE stamp + breadcrumb
        string badgePrefix = (string.IsNullOrWhiteSpace(_content.Brand.BadgeLabel) ? "REMAKE" : _content.Brand.BadgeLabel).ToUpperInvariant();
        string stampText = $"{badgePrefix} {DisplayVersion}";
        int stw = UiText.MeasureTitle(stampText, 11);
        var stampRect = new Rectangle(badgeX, 16, Math.Max(108, stw + 14), 20);
        Raylib.DrawRectangleRec(stampRect, AccentRed);
        UiText.DrawTitle(stampText, badgeX + ((int)stampRect.Width - stw) / 2, 21, 11, ChalkWhite, shadow: false);
        if (!string.IsNullOrWhiteSpace(subtitle))
            UiText.Draw(subtitle.ToUpperInvariant(), badgeX, 41, 13, MutedSteel);

        // Right side: Mute pill + Gamepad brand badge + editable Nickname pill
        int rx = sw - 18;

        if (onToggleMute != null)
        {
            int mw = 66;
            rx -= mw;
            var mRect = new Rectangle(rx, 22, mw, 30);
            bool mHov = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), mRect);
            Raylib.DrawRectangleRec(mRect, muted ? new Color(110, 24, 20, 235) : (mHov ? new Color(34, 38, 48, 245) : new Color(16, 19, 25, 245)));
            Raylib.DrawRectangleLinesEx(mRect, 1f, muted ? AccentRed : (mHov ? AccentGold : PanelBorder));
            string mTxt = muted ? "MUDO" : "SOM";
            int mtw = UiText.Measure(mTxt, 12);
            UiText.Draw(mTxt, (int)(mRect.X + (mRect.Width - mtw) * 0.5f), (int)mRect.Y + 8, 12, muted ? ChalkWhite : AccentGreen);
            if (mHov && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                PlayClick();
                onToggleMute();
            }
            rx -= 8;
        }

        if (connectedGamepads > 0)
        {
            string tag = $"PAD:{connectedGamepads} {GamepadMath.GetBrandTag(activeBrand)}";
            int gw = UiText.Measure(tag, 12) + 18;
            rx -= gw;
            var gRect = new Rectangle(rx, 22, gw, 30);
            Raylib.DrawRectangleRec(gRect, new Color(14, 34, 22, 235));
            Raylib.DrawRectangleLinesEx(gRect, 1f, AccentGreen);
            UiText.Draw(tag, (int)gRect.X + 9, (int)gRect.Y + 8, 12, AccentGreen);
            rx -= 8;
        }

        if (st != null && allowEditName && rx - badgeX > 240)
        {
            int nw = Math.Min(195, rx - badgeX - 140);
            if (nw >= 120)
            {
                rx -= nw;
                var nRect = new Rectangle(rx, 22, nw, 30);
                bool nHov = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), nRect);
                if (nHov && Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingName = true;
                else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) st.EditingName = false;
                if (st.EditingName)
                {
                    string n = st.PlayerName;
                    HandleTextInput(ref n, 16);
                    st.PlayerName = n;
                    if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.Escape))
                        st.EditingName = false;
                }
                Raylib.DrawRectangleRec(nRect, new Color(16, 19, 26, 245));
                Raylib.DrawRectangleLinesEx(nRect, st.EditingName ? 1.8f : 1f, st.EditingName ? AccentGold : (nHov ? SteelBright : PanelBorder));
                UiText.Draw("NOME", (int)nRect.X, 8, 10, MutedSteel);
                string disp = string.IsNullOrEmpty(st.PlayerName) && !st.EditingName ? "Fighter" : st.PlayerName;
                if (disp.Length > 14 && !st.EditingName) disp = disp[..14];
                UiText.Draw(disp + (st.EditingName ? "_" : ""), (int)nRect.X + 8, (int)nRect.Y + 7, 14, ChalkWhite);
            }
        }
    }

    /// <summary>
    /// Crisp bottom status strip displaying dynamic keyboard or gamepad glyphs + mod/hash telemetry.
    /// </summary>
    private void DrawNoirFooter(int sw, int sh, string leftHint, int connectedGamepads = 0, GamepadBrand activeBrand = GamepadBrand.Xbox)
    {
        int fy = sh - FooterHeight;
        Raylib.DrawRectangle(0, fy, sw, FooterHeight, new Color(5, 6, 8, 245));
        Raylib.DrawLine(0, fy, sw, fy, new Color(64, 70, 82, 220));

        string prompt = leftHint;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            prompt = connectedGamepads > 0
                ? $"D-Pad/Stick Navegar  •  {GamepadMath.GetGlyph(activeBrand, "South")} Confirmar  •  {GamepadMath.GetGlyph(activeBrand, "East")} Voltar  •  {GamepadMath.GetGlyph(activeBrand, "LB")}/{GamepadMath.GetGlyph(activeBrand, "RB")} Abas"
                : "Setas / Mouse Navegar  •  ENTER Confirmar  •  ESC Voltar  •  1-5 Atalhos";
        }
        UiText.Draw(prompt, 16, fy + 7, 12, MutedSteel);

        string rightMeta = $"MODS: {_content.LoadedMods.Count}  •  MAPAS: {_content.Maps.Count}  •  PROTO v{Superfighters.Core.Snapshots.SnapshotSerializer.ProtocolVersion}  •  #{_content.ContentHash[..Math.Min(8, _content.ContentHash.Length)]}";
        int rw = UiText.Measure(rightMeta, 11);
        if (sw - rw - 24 > UiText.Measure(prompt, 12) + 28)
            UiText.Draw(rightMeta, sw - rw - 16, fy + 8, 11, new Color(110, 118, 132, 255));
    }

    /// <summary>
    /// Draws a classic 2011 left-rail menu item with crisp retro uppercase display title,
    /// subtle right-aligned badge tag, and sliding hover/focus highlight bar.
    /// </summary>
    private bool DrawRailItem(Rectangle rect, string title, string tag, bool selected, bool danger = false, bool primary = false)
    {
        var mouse = Raylib.GetMousePosition();
        bool hovered = Raylib.CheckCollisionPointRec(mouse, rect);
        bool clicked = hovered && Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool lit = selected || hovered;

        if (lit)
        {
            Color tint = danger
                ? new Color(175, 32, 24, 95)
                : primary
                    ? new Color(226, 38, 18, 82)
                    : new Color(255, 255, 255, 26);
            Raylib.DrawRectangleGradientH((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height, tint, new Color(0, 0, 0, 0));
            Raylib.DrawLine((int)rect.X, (int)rect.Y, (int)(rect.X + rect.Width - 18), (int)rect.Y, new Color(255, 255, 255, 35));
            Raylib.DrawLine((int)rect.X, (int)(rect.Y + rect.Height), (int)(rect.X + rect.Width - 18), (int)(rect.Y + rect.Height), new Color(255, 255, 255, 25));
        }

        int textOffset = lit ? 34 : 24;
        Color textCol = lit
            ? (danger ? new Color(255, 110, 95, 255) : ChalkWhite)
            : (danger ? new Color(195, 115, 110, 220) : new Color(196, 202, 214, 240));

        UiText.DrawTitle(title, (int)rect.X + textOffset, (int)(rect.Y + (rect.Height - 20) * 0.5f), 20, textCol);

        if (!string.IsNullOrWhiteSpace(tag))
        {
            int tw = UiText.Measure(tag, 10) + 10;
            int tx = (int)(rect.X + rect.Width - tw - 18);
            int ty = (int)(rect.Y + (rect.Height - 17) * 0.5f);
            Color pillBg = lit
                ? (danger ? AccentRed : (primary ? AccentRed : new Color(46, 52, 64, 230)))
                : new Color(20, 24, 32, 200);
            Raylib.DrawRectangle(tx, ty, tw, 17, pillBg);
            Raylib.DrawRectangleLines(tx, ty, tw, 17, lit ? (danger ? AccentRed : AccentGold) : new Color(58, 64, 76, 200));
            UiText.Draw(tag, tx + 5, ty + 3, 10, lit ? ChalkWhite : MutedSteel);
        }

        return clicked;
    }

    private void DrawMapPreviewCard(string mapId, Rectangle rect)
    {
        bool isRandom = string.Equals(mapId, "random", StringComparison.OrdinalIgnoreCase);
        Raylib.DrawRectangleRec(rect, new Color(5, 6, 9, 255));
        if (!isRandom && _renderer != null && _content.Maps.TryGetValue(mapId, out var md))
        {
            _renderer.DrawMapPreview(md, new Rectangle(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4));
        }
        else if (isRandom)
        {
            // Cycle dimly through loaded maps behind the crisp RANDOM emblem!
            int cycleIdx = _mapIds.Length > 0 ? ((int)(_uiTime * 0.65) % _mapIds.Length) : 0;
            if (_renderer != null && _mapIds.Length > 0 && _content.Maps.TryGetValue(_mapIds[cycleIdx], out var rmd))
            {
                _renderer.DrawMapPreview(rmd, new Rectangle(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4));
                Raylib.DrawRectangle((int)rect.X + 2, (int)rect.Y + 2, (int)rect.Width - 4, (int)rect.Height - 4, new Color(6, 7, 10, 155));
            }
            const string q = "?  ALEATÓRIO  ?";
            int qw = UiText.MeasureTitle(q, rect.Height >= 100 ? 18 : 11);
            UiText.DrawTitle(q, (int)(rect.X + (rect.Width - qw) * 0.5f), (int)(rect.Y + rect.Height * 0.42f), rect.Height >= 100 ? 18 : 11, AccentGold);
        }
        Raylib.DrawRectangleLinesEx(rect, 1.5f, isRandom ? AccentGold : SteelBright);
    }
}
