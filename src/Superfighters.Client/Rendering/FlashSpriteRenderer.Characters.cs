using System.Numerics;
using Raylib_cs;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Telemetry;

namespace Superfighters.Client.Rendering;

/// <summary>Character portraits, live fighter sprites, weapon aiming layers, and sub-sprite transforms.</summary>
public sealed partial class FlashSpriteRenderer
{
    public void DrawCharacterPortrait(
        int characterIndex,
        Rectangle box,
        double timeSeconds,
        string animation = "IDLE",
        int animFrame = 1,
        int facing = 1,
        float zoom = 2.6f)
    {
        if (!_looseAtlasBuilt)
        {
            _looseAtlas.Build(_content);
            _looseAtlasBuilt = true;
        }

        string spriteKey = _content.Characters.TryGetValue(characterIndex, out var cd)
            ? cd.SpriteKey
            : "player_1";

        _portraitScratch.PlayerId = -1;
        _portraitScratch.CharacterIndex = characterIndex;
        _portraitScratch.CharacterKey = spriteKey;
        _portraitScratch.PosX = 0;
        _portraitScratch.PosY = 0;
        _portraitScratch.Facing = facing >= 0 ? 1 : -1;
        _portraitScratch.Animation = string.IsNullOrWhiteSpace(animation) ? "IDLE" : animation;
        _portraitScratch.AnimFrame = Math.Max(1, animFrame);
        _portraitScratch.Alpha = 1.0;
        _portraitScratch.Burned = false;
        _portraitScratch.BurnState = 0;
        _portraitScratch.BloodVisible = false;
        _portraitScratch.IgnoreMe = false;
        _portraitScratch.Gone = false;
        _portraitScratch.HelpRotation = 0;

        int sx = Math.Max(0, (int)MathF.Floor(box.X));
        int sy = Math.Max(0, (int)MathF.Floor(box.Y));
        int sw = Math.Max(1, (int)MathF.Ceiling(box.Width));
        int sh = Math.Max(1, (int)MathF.Ceiling(box.Height));

        var cam = new Camera2D
        {
            Offset = new Vector2(box.X + box.Width * 0.5f, box.Y + box.Height * 0.86f),
            Target = Vector2.Zero,
            Rotation = 0f,
            Zoom = zoom
        };

        Raylib.BeginScissorMode(sx, sy, sw, sh);
        Raylib.BeginMode2D(cam);
        DrawPlayer(_portraitScratch, timeSeconds);
        Raylib.EndMode2D();
        Raylib.EndScissorMode();
    }

    /// <summary>
    /// Live preview renderer for an unsaved CharacterDef inside the in-game SFD quick customizer.
    /// Reuses a single GPU texture with zero disk writes.
    /// </summary>
    public void DrawCharacterPreviewPortrait(
        CharacterDef draftDef,
        Rectangle box,
        double timeSeconds,
        string animation = "IDLE",
        int animFrame = 1,
        int facing = 1,
        float zoom = 2.6f,
        string? explicitSignature = null)
    {
        if (box.Width < 4 || box.Height < 4) return;
        if (!_content.SpriteDatabase.Characters.TryGetValue("player_johnny", out var templateSprite))
            return;

        var previewAtlas = _customAtlasCache.GetOrUpdatePreviewAtlas(draftDef, explicitSignature);
        _portraitScratch.CharacterIndex = draftDef.Id;
        _portraitScratch.CharacterKey = draftDef.SpriteKey;
        _portraitScratch.PosX = 0;
        _portraitScratch.PosY = 0;
        _portraitScratch.Facing = facing >= 0 ? 1 : -1;
        _portraitScratch.Animation = string.IsNullOrWhiteSpace(animation) ? "IDLE" : animation;
        _portraitScratch.AnimFrame = Math.Max(1, animFrame);
        _portraitScratch.WeaponFrameNr = 1;
        _portraitScratch.CurrentAimPitch = 0;
        _portraitScratch.Alpha = 1.0;
        _portraitScratch.Burned = false;
        _portraitScratch.BurnState = 0;
        _portraitScratch.BloodVisible = false;
        _portraitScratch.IgnoreMe = false;
        _portraitScratch.Gone = false;
        _portraitScratch.HelpRotation = 0;

        int sx = Math.Max(0, (int)MathF.Floor(box.X));
        int sy = Math.Max(0, (int)MathF.Floor(box.Y));
        int sw = Math.Max(1, (int)MathF.Ceiling(box.Width));
        int sh = Math.Max(1, (int)MathF.Ceiling(box.Height));
        var cam = new Camera2D
        {
            Offset = new Vector2(box.X + box.Width * 0.5f, box.Y + box.Height * 0.86f),
            Target = Vector2.Zero,
            Rotation = 0f,
            Zoom = zoom
        };

        Raylib.BeginScissorMode(sx, sy, sw, sh);
        Raylib.BeginMode2D(cam);
        var prevOv = _activeAtlasOverride;
        _activeAtlasOverride = previewAtlas;
        try
        {
            DrawCharacterSprite(_portraitScratch, templateSprite, Color.White);
        }
        finally
        {
            _activeAtlasOverride = prevOv;
        }
        Raylib.EndMode2D();
        Raylib.EndScissorMode();
    }

    /// <summary>
    /// Preloads all textures needed for a match (map background, all characters/frames, all clean weapons,
    /// map objects + debris/wrecks, and all VFX frames in effects.json) so mid-match GPU uploads never stall.
    /// </summary>

    private void DrawPlayer(RenderPlayerState p, double timeSeconds)
    {
        if (p.IgnoreMe || p.Gone || p.Animation == "EMPTY") return;

        // AS3 Player.as:5632 — player_burnt applies SWF blackening ColorTransform to silhouette across all 55 labels
        bool useBurntSprite = p.Burned && _content.SpriteDatabase.Characters.ContainsKey("player_burnt");
        string activeKey = useBurntSprite ? "player_burnt" : p.CharacterKey;

        byte alphaByte = (byte)Math.Clamp((int)(p.Alpha * 255), 0, 255);
        Color tint = p.Burned
            ? new Color((byte)22, (byte)20, (byte)20, alphaByte)
            : p.BurnState >= 15
                ? new Color((byte)255, (byte)175, (byte)125, alphaByte)
                : new Color((byte)255, (byte)255, (byte)255, alphaByte);

        // Tier 1 & 2: Check packed loose folder override (mods/<mod>/sprites/characters/<char>/<ANIM>/<frame>.png or assets/custom/...)
        if (!useBurntSprite && _looseAtlas.TryGetCharacterFrame(p.CharacterKey, p.Animation, p.AnimFrame, out var looseFrame))
        {
            bool flipX = p.Facing < 0;
            float drawW = looseFrame.SourceRect.Width * looseFrame.Scale;
            float drawH = looseFrame.SourceRect.Height * looseFrame.Scale;
            float origX = flipX ? (drawW - looseFrame.AnchorX * looseFrame.Scale) : (looseFrame.AnchorX * looseFrame.Scale);
            float origY = looseFrame.AnchorY * looseFrame.Scale;
            var src = new Rectangle(
                looseFrame.SourceRect.X,
                looseFrame.SourceRect.Y,
                flipX ? -looseFrame.SourceRect.Width : looseFrame.SourceRect.Width,
                looseFrame.SourceRect.Height);
            var dst = new Rectangle((float)p.PosX, (float)p.PosY, drawW, drawH);
            float rotDeg = (float)(p.HelpRotation != 0 ? (flipX ? -p.HelpRotation : p.HelpRotation) : 0.0);
            Raylib.DrawTexturePro(looseFrame.Texture, src, dst, new Vector2(origX, origY), rotDeg, tint);
            return;
        }

        CharacterDef? charDef = null;
        if (!useBurntSprite)
        {
            _content.Characters.TryGetValue(p.CharacterIndex, out charDef);
            if (charDef == null && !string.IsNullOrWhiteSpace(p.CharacterKey))
                _charactersBySpriteKey.TryGetValue(p.CharacterKey, out charDef);
        }

        Texture2D? customAtlas = null;
        if (charDef != null && _customAtlasCache.NeedsCustomAtlas(charDef))
            customAtlas = _customAtlasCache.TryGetAtlasForDraw(charDef, p.Animation, p.AnimFrame);

        string templateKey = activeKey;
        if (customAtlas.HasValue && _content.SpriteDatabase.Characters.ContainsKey("player_johnny"))
            templateKey = "player_johnny"; // Superset slice geometry (covers AIM_FLAMETHROWER#1 25x13 for all 8 bases!)
        else if (!_content.SpriteDatabase.Characters.ContainsKey(templateKey) && charDef != null)
            templateKey = charDef.ResolveBaseSpriteKey(_content.SpriteDatabase);

        if (!_content.SpriteDatabase.Characters.TryGetValue(templateKey, out var charSprite))
            return;

        var prevOverride = _activeAtlasOverride;
        _activeAtlasOverride = customAtlas;
        try
        {
            DrawCharacterSprite(p, charSprite, tint);
        }
        finally
        {
            _activeAtlasOverride = prevOverride;
        }

        // Original Flash player_blood overlay when Hp <= 25 && !Burned (PlayerAnimation.as:86)
        if (p.BloodVisible && !p.Burned &&
            _content.SpriteDatabase.Characters.TryGetValue("player_blood", out var bloodSprite))
        {
            DrawCharacterSprite(p, bloodSprite, new Color((byte)255, (byte)255, (byte)255, alphaByte));
        }

        // Heal white flash effect (PlayerState.ShowFlashEffect / FlashEffectTimer)
        if (p.FlashEffect)
        {
            Raylib.BeginBlendMode(BlendMode.Additive);
            _activeAtlasOverride = customAtlas;
            try
            {
                DrawCharacterSprite(p, charSprite, new Color((byte)255, (byte)255, (byte)255, (byte)175));
            }
            finally
            {
                _activeAtlasOverride = prevOverride;
            }
            Raylib.EndBlendMode();
        }
    }

    private void DrawCharacterSprite(RenderPlayerState p, CharacterSpriteDef charSprite, Color tint)
    {
        if (!charSprite.Labels.TryGetValue(p.Animation, out var labelEntry))
        {
            string fallback = SpriteAtlasShelfPacker.ResolveFallbackLabel(p.Animation);
            if (!charSprite.Labels.TryGetValue(fallback, out labelEntry) &&
                !charSprite.Labels.TryGetValue("IDLE", out labelEntry))
                return;
        }

        // Multi-layer SWF timeline composition (sorted by depth ascending):
        // AIM_* frames draw depth=1 ANIM (armless/headless torso) + depth=3 ANIM_WPN (rotating head+arms+gun).
        if (labelEntry.Layers.Count > 0)
        {
            for (int i = 0; i < labelEntry.Layers.Count; i++)
            {
                var layer = labelEntry.Layers[i];
                if (!TryGetSubSprite(layer.ChildId, out var sub))
                    continue;

                if (string.Equals(layer.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
                {
                    DrawAimWeaponLayer(p, layer.Matrix, sub, tint);
                }
                else
                {
                    DrawCharacterSubSprite(p, layer.Matrix, sub, p.AnimFrame, tint, applyHelpRotation: true);
                }
            }
            return;
        }

        // Legacy fallback if a modded sprite_database.json lacks Layers[]
        if (labelEntry.ChildId.HasValue &&
            TryGetSubSprite(labelEntry.ChildId.Value, out var fallbackSub))
        {
            if (string.Equals(labelEntry.ChildName, "ANIM_WPN", StringComparison.OrdinalIgnoreCase))
            {
                DrawAimWeaponLayer(p, labelEntry.Matrix, fallbackSub, tint);
            }
            else
            {
                DrawCharacterSubSprite(p, labelEntry.Matrix, fallbackSub, p.AnimFrame, tint, applyHelpRotation: true);
            }
        }
    }

    private void DrawAimWeaponLayer(
        RenderPlayerState p,
        SpriteMatrixDef? matrix,
        SubSpriteDef sub,
        Color tint)
    {
        int wpnFrame = Math.Clamp(p.WeaponFrameNr, 1, Math.Max(1, sub.FrameCount));
        double mx = matrix?.X ?? -3.0;
        double my = matrix?.Y ?? -12.0;
        double absSx = Math.Abs(matrix?.ScaleX ?? 1.0);
        double absSy = Math.Abs(matrix?.ScaleY ?? 1.0);

        // Exact Flash shoulder registration pivot: (p.PosX + facing * mx, p.PosY + my)
        float shoulderX = (float)(p.PosX + p.Facing * mx);
        float shoulderY = (float)(p.PosY + my);
        float pitch = (float)(p.Facing >= 0 ? p.CurrentAimPitch : -p.CurrentAimPitch);

        var slices = GetFrameAtlasSlices(sub, wpnFrame);
        if (slices != null && DrawAtlasSlicesRotated(slices, shoulderX, shoulderY, absSx, absSy, p.Facing < 0, pitch, tint))
            return;

        Texture2D? wTex = GetOrLoadFolderFrame(sub.BasePath, wpnFrame, reportMissing: false)
                          ?? GetOrLoadFolderFrame(sub.BasePath, 1, reportMissing: true);
        if (!wTex.HasValue) return;

        var wt = wTex.Value;
        float drawW = (float)(wt.Width * absSx);
        float drawH = (float)(wt.Height * absSy);

        float origX = p.Facing >= 0
            ? (float)(-sub.OffsetX * absSx)
            : (float)(drawW + sub.OffsetX * absSx);
        float origY = (float)(-sub.OffsetY * absSy);

        Rectangle wSrc = p.Facing >= 0
            ? new Rectangle(0, 0, wt.Width, wt.Height)
            : new Rectangle(0, 0, -wt.Width, wt.Height);
        var wDst = new Rectangle(shoulderX, shoulderY, drawW, drawH);
        Raylib.DrawTexturePro(wt, wSrc, wDst, new Vector2(origX, origY), pitch, tint);
    }

    private void DrawCharacterSubSprite(
        RenderPlayerState p,
        SpriteMatrixDef? matrix,
        SubSpriteDef sub,
        int frameNumber,
        Color tint,
        bool applyHelpRotation)
    {
        double mx = matrix?.X ?? 0;
        double my = matrix?.Y ?? 0;
        double sx = matrix?.ScaleX ?? 1.0;
        double sy = matrix?.ScaleY ?? 1.0;
        bool flipX = (p.Facing < 0) ^ (sx < 0);
        double absSx = Math.Abs(sx);
        double absSy = Math.Abs(sy);

        // If this animation wraps an inner HELPMC (DIVE, FALL_F, FALL_B), render the unrotated HELPMC
        // around its exact Flash pivot using PlayerAnimation.HelpRotation so rotation never double-applies!
        if (applyHelpRotation && sub.HelpMcChildId.HasValue &&
            TryGetSubSprite(sub.HelpMcChildId.Value, out var helpSub))
        {
            int hFrame = Math.Clamp(frameNumber, 1, Math.Max(1, helpSub.FrameCount));
            float pivotX = (float)(p.PosX + p.Facing * (mx + sub.HelpMcX));
            float pivotY = (float)(p.PosY + my + sub.HelpMcY);
            float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);

            var hSlices = GetFrameAtlasSlices(helpSub, hFrame);
            if (hSlices != null && DrawAtlasSlicesRotated(hSlices, pivotX, pivotY, absSx, absSy, flipX, rot, tint))
                return;

            Texture2D? hTex = GetOrLoadFolderFrame(helpSub.BasePath, hFrame, reportMissing: false)
                              ?? GetOrLoadFolderFrame(helpSub.BasePath, 1, reportMissing: true);
            if (!hTex.HasValue) return;

            var ht = hTex.Value;
            float hDrawW = (float)(ht.Width * absSx);
            float hDrawH = (float)(ht.Height * absSy);

            float hOrigX = !flipX
                ? (float)(-helpSub.OffsetX * absSx)
                : (float)(hDrawW + helpSub.OffsetX * absSx);
            float hOrigY = (float)(-helpSub.OffsetY * absSy);

            Rectangle hSrc = !flipX
                ? new Rectangle(0, 0, ht.Width, ht.Height)
                : new Rectangle(0, 0, -ht.Width, ht.Height);
            var hDst = new Rectangle(pivotX, pivotY, hDrawW, hDrawH);
            Raylib.DrawTexturePro(ht, hSrc, hDst, new Vector2(hOrigX, hOrigY), rot, tint);
            return;
        }

        // If this animation wraps an inner DOLL (GRABBED during Dive-Grab), render the DOLL child
        // rotated by PlayerAnimation.GrabRotation (-diver.HelpRotation) around its Flash origin!
        if (sub.DollChildId.HasValue &&
            TryGetSubSprite(sub.DollChildId.Value, out var dollSub))
        {
            int dFrame = Math.Clamp(frameNumber, 1, Math.Max(1, dollSub.FrameCount));
            float pivotX = (float)(p.PosX + p.Facing * (mx + sub.DollX));
            float pivotY = (float)(p.PosY + my + sub.DollY);
            float dollRot = (float)(p.Facing >= 0 ? p.GrabRotation : -p.GrabRotation);

            var dSlices = GetFrameAtlasSlices(dollSub, dFrame);
            if (dSlices != null && DrawAtlasSlicesRotated(dSlices, pivotX, pivotY, absSx, absSy, flipX, dollRot, tint))
                return;

            Texture2D? dTex = GetOrLoadFolderFrame(dollSub.BasePath, dFrame, reportMissing: false)
                              ?? GetOrLoadFolderFrame(dollSub.BasePath, 1, reportMissing: true);
            if (!dTex.HasValue) return;

            var dtTex = dTex.Value;
            float dDrawW = (float)(dtTex.Width * absSx);
            float dDrawH = (float)(dtTex.Height * absSy);

            float dOrigX = !flipX
                ? (float)(-dollSub.OffsetX * absSx)
                : (float)(dDrawW + dollSub.OffsetX * absSx);
            float dOrigY = (float)(-dollSub.OffsetY * absSy);

            Rectangle dSrc = !flipX
                ? new Rectangle(0, 0, dtTex.Width, dtTex.Height)
                : new Rectangle(0, 0, -dtTex.Width, dtTex.Height);
            var dDst = new Rectangle(pivotX, pivotY, dDrawW, dDrawH);
            Raylib.DrawTexturePro(dtTex, dSrc, dDst, new Vector2(dOrigX, dOrigY), dollRot, tint);
            return;
        }

        int clampedFrame = Math.Clamp(frameNumber, 1, Math.Max(1, sub.FrameCount));
        var slices = GetFrameAtlasSlices(sub, clampedFrame);
        if (slices != null)
        {
            if (applyHelpRotation && Math.Abs(p.HelpRotation) > 0.01)
            {
                float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);
                double lpx = sub.OffsetX + sub.BoundsWidth * 0.5;
                double lpy = sub.OffsetY + sub.BoundsHeight * 0.5;
                if (DrawAtlasSlicesRotated(slices, (float)p.PosX, (float)(p.PosY - 9.0), absSx, absSy, flipX, rot, tint, lpx, lpy))
                    return;
            }
            else if (DrawAtlasSlicesWorld(slices, p.PosX, p.PosY, mx, my, absSx, absSy, flipX, tint))
            {
                return;
            }
        }

        Texture2D? tex = GetOrLoadFolderFrame(sub.BasePath, clampedFrame, reportMissing: false)
                         ?? GetOrLoadFolderFrame(sub.BasePath, 1, reportMissing: true);

        if (!tex.HasValue) return;
        var t = tex.Value;

        // Exact recursive SWF bounding-box top-left (minX, minY) exported by build-sprite-db.mjs
        double minFx = sub.OffsetX;
        double minFy = sub.OffsetY;

        float drawW = (float)(t.Width * absSx);
        float drawH = (float)(t.Height * absSy);

        Rectangle src = !flipX
            ? new Rectangle(0, 0, t.Width, t.Height)
            : new Rectangle(0, 0, -t.Width, t.Height);

        if (applyHelpRotation && Math.Abs(p.HelpRotation) > 0.01)
        {
            float rot = (float)(p.Facing >= 0 ? p.HelpRotation : -p.HelpRotation);
            var dst = new Rectangle((float)p.PosX, (float)(p.PosY - 9.0), drawW, drawH);
            var origin = new Vector2(drawW * 0.5f, drawH * 0.5f);
            Raylib.DrawTexturePro(t, src, dst, origin, rot, tint);
        }
        else
        {
            double worldTop = p.PosY + my + minFy * absSy;
            double worldLeft = !flipX
                ? p.PosX + mx + minFx * absSx
                : p.PosX - (mx + (minFx + t.Width) * absSx);

            var dst = new Rectangle((float)worldLeft, (float)worldTop, drawW, drawH);
            Raylib.DrawTexturePro(t, src, dst, Vector2.Zero, 0f, tint);
        }
    }

}
