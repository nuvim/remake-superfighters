using System.Globalization;
using Superfighters.Content.Models;

namespace Superfighters.Content;

/// <summary>
/// Semantic body-part channels automatically segmented at runtime by cross-comparing
/// the 8 pixel-aligned 600x400 Flash fighter atlases (zero copyrighted assets embedded in code).
/// </summary>
public enum SemanticSlot : byte
{
    None = 0,
    WeaponFx = 1, // Shared metal guns/blades/blood (#DCDCDC, #E00000, #FFC080, #404040) — NEVER recolored
    Outline = 2,  // Shared #000000 border / thin legs & boots (only recolored if user sets Outline)
    Skin = 3,     // Face, bare head, bare hands
    Sleeves = 4,  // Arms / jacket sleeves (falls back to Skin on bare-armed Johnny/Billy unless Sleeves is set)
    Torso = 5,    // Shirt / jacket / vest body
    Hair = 6,     // Top & back hair / Billy cap/bandana (bald Skin on Johnny unless Hair is set!)
    Gloves = 7,   // Hands / gloves (Boris black & Funnyman green gloves — bare Skin on others unless Gloves is set!)
    Shades = 8,   // Sunglasses band (Agent/Jeff shades — bare Skin on others unless Shades is set!)
    Detail = 9,   // Shirt V-front, tie, vest trim, cuffs, clown nose (falls back to Torso/Skin naturally)
    Eraser = 10   // Special SVG overlay channel that punches transparent pixels out of the base sprite
}

/// <summary>
/// Pure C# SFD-style semantic pixel classifier & shade-preserving palette mapper.
/// </summary>
public static class CharacterPaletteRules
{
    public const int AtlasWidth = 600;
    public const int AtlasHeight = 400;

    /// <summary>
    /// Classifies one (x, y) position across all 8 aligned built-in atlases ordered:
    /// [0]=Johnny, [1]=Boris, [2]=Agent, [3]=Billy, [4]=Scott, [5]=Funnyman, [6]=Mac, [7]=Jeff.
    /// </summary>
    public static SemanticSlot ClassifyCrossAtlasPixel(ReadOnlySpan<uint> rgba8)
    {
        if (rgba8.Length < 8) return SemanticSlot.None;

        int opaqueCount = 0;
        int blackCount = 0;
        uint firstNonBlack = 0;
        bool hasNonBlack = false;
        int matchingNonBlack = 0;

        for (int i = 0; i < 8; i++)
        {
            uint px = rgba8[i];
            if ((px >> 24) < 128) continue;
            opaqueCount++;
            if (IsNearRgb(px, 0x00, 0x00, 0x00, 5))
            {
                blackCount++;
            }
            else
            {
                if (!hasNonBlack)
                {
                    firstNonBlack = px;
                    hasNonBlack = true;
                    matchingNonBlack = 1;
                }
                else if (IsNearPixel(px, firstNonBlack, 5))
                {
                    matchingNonBlack++;
                }
            }
        }

        if (opaqueCount == 0)
            return SemanticSlot.None;

        // Shared non-black pixels across ALL opaque fighters (>= 7, e.g. 8/8) are weapons, ammo, shells, or blood highlights (#DCDCDC, #E00000, #FFC080, #404040, #C3C3C3).
        // Must NOT be >= 6 because 6/8 fighters share peach face skin (#FFC0A0) while Billy (#A06040) and Funnyman (#FFFFFF) differ!
        if (hasNonBlack && matchingNonBlack == opaqueCount && opaqueCount >= 7)
            return SemanticSlot.WeaponFx;

        // Shared black outline/legs/boots on all opaque fighters
        if (blackCount == opaqueCount)
            return SemanticSlot.Outline;

        uint johnny = rgba8[0];
        uint boris = rgba8[1];
        uint agent = rgba8[2];
        uint billy = rgba8[3];
        uint funnyman = rgba8[5];
        uint mac = rgba8[6];
        uint jeff = rgba8[7];

        bool jSkin = IsNearRgb(johnny, 0xFF, 0xC0, 0xA0, 8);
        bool jShirt = IsNearRgb(johnny, 0xFA, 0xFA, 0xFA, 8) || IsNearRgb(johnny, 0xFF, 0xFF, 0xFF, 6);
        bool jBlack = IsOpaque(johnny) && IsNearRgb(johnny, 0x00, 0x00, 0x00, 6);
        bool bSkin = IsNearRgb(boris, 0xFF, 0xC0, 0xA0, 8);

        // 1. Arms / Sleeves: Johnny bare (#FFC0A0) while Boris green sleeve (#008000) & Agent black sleeve (#101010)
        if (jSkin && IsNearRgb(boris, 0x00, 0x80, 0x00, 10) && IsNearRgb(agent, 0x10, 0x10, 0x10, 10))
            return SemanticSlot.Sleeves;

        // 2. Torso vs Chest Detail (shirt V-neck / tie / inner jacket trim)
        if (jShirt && IsNearRgb(boris, 0x00, 0x40, 0x00, 10))
        {
            bool hasDistinctDetail =
                IsNearRgb(agent, 0xFF, 0xFF, 0xFF, 8) ||
                IsNearRgb(agent, 0x00, 0x00, 0x00, 6) ||
                IsNearRgb(mac, 0x20, 0x26, 0x20, 10) ||
                IsNearRgb(jeff, 0xFF, 0xFF, 0xFF, 8) ||
                IsNearRgb(jeff, 0xFA, 0xFA, 0xFA, 8);
            return hasDistinctDetail ? SemanticSlot.Detail : SemanticSlot.Torso;
        }

        // 3. Hands / Gloves (Boris dark #101010 & Funnyman green #004000 — 482 px across all poses, bare hands on Johnny!)
        if (jSkin && IsNearRgb(boris, 0x10, 0x10, 0x10, 10) && IsNearRgb(funnyman, 0x00, 0x40, 0x00, 10))
            return SemanticSlot.Gloves;

        // 4. Billy's raised bandana/cap outline pixels (black on others, dark green #004000 on Billy)
        if (jBlack && IsNearRgb(billy, 0x00, 0x40, 0x00, 10))
            return SemanticSlot.Hair;

        // 5. Billy-only extra top outline silhouette pixels
        if (!IsOpaque(johnny) && IsOpaque(billy) && IsNearRgb(billy, 0x00, 0x00, 0x00, 8))
            return SemanticSlot.Outline;

        // 6. Sunglasses / brow band (Agent black shades or Jeff brow shades over Johnny/Boris face skin)
        if (jSkin && bSkin && (IsNearRgb(agent, 0x00, 0x00, 0x00, 6) || IsNearRgb(jeff, 0x00, 0x00, 0x00, 6)))
            return SemanticSlot.Shades;

        // 7. Top & back Hair (Jeff #802010 brown hair over Johnny/Boris skin — verified visually!)
        if (jSkin && bSkin && IsNearRgb(jeff, 0x80, 0x20, 0x10, 12))
            return SemanticSlot.Hair;

        // 8. Funnyman clown nose/mouth (Detail) & Agent sunglasses white glint (Shades)
        if (jSkin && bSkin && IsNearRgb(funnyman, 0xFF, 0x00, 0x00, 12))
            return SemanticSlot.Detail;
        if (jBlack && IsNearRgb(agent, 0xFF, 0xFF, 0xFF, 10))
            return SemanticSlot.Shades;

        // 9. Remaining face/head/hand skin
        if (jSkin || bSkin || IsNearRgb(billy, 0xA0, 0x60, 0x40, 12))
            return SemanticSlot.Skin;

        // 10. Agent/Mac inner collar white
        if (jShirt)
            return SemanticSlot.Detail;

        return SemanticSlot.Outline;
    }

    /// <summary>
    /// Applies an SFD-style palette to a single pixel belonging to built-in character id (1..8).
    /// Naturally preserves bare-armed/bald/clean-shaven appearance when optional slots are omitted,
    /// while letting users add Hair, Beard, Shades, or Sleeves onto ANY base (including Johnny!).
    /// </summary>
    public static uint ApplyPaletteToPixel(int baseCharId, uint origRgba, SemanticSlot slot, CharacterPaletteDef? palette)
    {
        byte a = (byte)(origRgba >> 24);
        if (a == 0 || palette == null || !palette.HasAnyColor)
            return origRgba;

        if (slot is SemanticSlot.None or SemanticSlot.WeaponFx)
            return origRgba;

        // Compute subtle shade factor so shaded coat folds (Mac #601010 vs #801010, Jeff #C08060) retain depth
        float shade = 1.0f;
        if (baseCharId == 7 && IsNearRgb(origRgba, 0x60, 0x10, 0x10, 10))
            shade = 0.76f;
        else if (baseCharId == 8 && IsNearRgb(origRgba, 0xC0, 0x80, 0x60, 12))
            shade = 0.84f;

        string? hex = null;
        switch (slot)
        {
            case SemanticSlot.Outline:
                hex = palette.Outline;
                break;

            case SemanticSlot.Skin:
                hex = palette.Skin;
                break;

            case SemanticSlot.Sleeves:
                if (!string.IsNullOrWhiteSpace(palette.Sleeves))
                    hex = palette.Sleeves;
                else if (baseCharId is 1 or 4) // Bare-armed Johnny & Billy follow Skin when Sleeves isn't overridden
                    hex = palette.Skin;
                break;

            case SemanticSlot.Torso:
                hex = palette.Torso;
                break;

            case SemanticSlot.Hair:
                // Raised Billy cap outline pixels are black outline on non-Billy fighters
                if (baseCharId != 4 && IsNearRgb(origRgba, 0x00, 0x00, 0x00, 6))
                {
                    hex = palette.Outline;
                }
                else if (!string.IsNullOrWhiteSpace(palette.Hair))
                {
                    hex = palette.Hair;
                }
                else if (baseCharId != 8 && !(baseCharId == 4 && IsNearRgb(origRgba, 0x00, 0x40, 0x00, 10)))
                {
                    // Bald fighters follow Skin when Hair isn't explicitly set
                    hex = palette.Skin;
                }
                break;

            case SemanticSlot.Gloves:
                if (!string.IsNullOrWhiteSpace(palette.Gloves))
                    hex = palette.Gloves;
                else if (baseCharId is not (2 or 6)) // Bare-handed fighters follow Skin (Boris=black, Funnyman=green gloves)
                    hex = palette.Skin;
                break;

            case SemanticSlot.Shades:
                // Agent's 2 iconic white sunglasses reflection dots always stay crisp white!
                if (baseCharId == 3 && IsNearRgb(origRgba, 0xFF, 0xFF, 0xFF, 10))
                    return origRgba;
                if (baseCharId != 3 && baseCharId != 8 && IsNearRgb(origRgba, 0x00, 0x00, 0x00, 6))
                    hex = palette.Outline; // Plain black eye outline on fighters without shades
                else if (!string.IsNullOrWhiteSpace(palette.Shades))
                    hex = palette.Shades;
                else if (baseCharId == 4 && IsNearRgb(origRgba, 0x00, 0x40, 0x00, 10))
                    hex = palette.Hair; // Billy's headband
                else if (baseCharId is not (3 or 8) || !IsNearRgb(origRgba, 0x00, 0x00, 0x00, 6))
                    hex = palette.Skin; // Keep Agent/Jeff's black shades black unless overridden; skin on others
                break;

            case SemanticSlot.Detail:
                // Agent white collar/cuff pixels are black outline on non-Agent fighters
                if (baseCharId != 3 && IsNearRgb(origRgba, 0x00, 0x00, 0x00, 6))
                {
                    hex = palette.Outline;
                }
                // Funnyman clown nose pixel is face skin on all other 7 fighters
                else if (baseCharId != 6 && (IsNearRgb(origRgba, 0xFF, 0xC0, 0xA0, 8) || IsNearRgb(origRgba, 0xA0, 0x60, 0x40, 12)))
                {
                    hex = palette.Skin;
                }
                else if (!string.IsNullOrWhiteSpace(palette.Detail))
                {
                    hex = palette.Detail;
                }
                else if (baseCharId is 1 or 2 or 4)
                {
                    // Plain-shirt Johnny/Boris/Billy inherit Torso when Detail isn't explicitly set
                    hex = palette.Torso;
                }
                else if (baseCharId == 6 && IsNearRgb(origRgba, 0x80, 0x00, 0x80, 10))
                {
                    hex = palette.Torso;
                }
                break;
        }

        if (string.IsNullOrWhiteSpace(hex) || !TryParseHexColor(hex, out byte nr, out byte ng, out byte nb, out _))
            return origRgba;

        byte fr = (byte)Math.Clamp((int)MathF.Round(nr * shade), 0, 255);
        byte fg = (byte)Math.Clamp((int)MathF.Round(ng * shade), 0, 255);
        byte fb = (byte)Math.Clamp((int)MathF.Round(nb * shade), 0, 255);
        return PackRgba(fr, fg, fb, a);
    }

    /// <summary>
    /// Composites modular SFD cosmetic pieces (HeadGear, FaceGear, TorsoStyle, ArmsStyle, HandsStyle)
    /// directly from the 8 aligned built-in atlases at a single pixel, then applies CharacterPaletteDef.
    /// </summary>
    public static uint ComposeModularCosmeticPixel(
        ReadOnlySpan<uint> rgba8,
        int baseCharId,
        SemanticSlot slot,
        CharacterCosmeticsDef? cosmetics,
        CharacterPaletteDef? palette)
    {
        int baseIdx = Math.Clamp(baseCharId - 1, 0, 7);
        if (rgba8.Length < 8)
            return 0;

        if (cosmetics == null || !cosmetics.HasAnyCosmetic)
        {
            uint orig = rgba8[baseIdx];
            return IsOpaque(orig) ? ApplyPaletteToPixel(baseCharId, orig, slot, palette) : 0;
        }

        if (slot == SemanticSlot.WeaponFx)
        {
            uint orig = rgba8[baseIdx];
            return IsOpaque(orig) ? orig : 0;
        }

        uint johnny = rgba8[0];
        uint agent = rgba8[2];
        uint billy = rgba8[3];
        uint funnyman = rgba8[5];

        bool isBillyExtraTop = !IsOpaque(johnny) && IsOpaque(billy);
        bool isAgentShadesGlint = IsNearRgb(johnny, 0, 0, 0, 8) && IsNearRgb(agent, 0xFF, 0xFF, 0xFF, 10);
        bool isClownNose = slot == SemanticSlot.Detail && IsNearRgb(funnyman, 0xFF, 0x00, 0x00, 12) && IsNearRgb(johnny, 0xFF, 0xC0, 0xA0, 10);
        int bareSkinDonor = baseCharId == 4 ? 4 : (baseCharId == 6 ? 6 : 1);

        int donorId = baseCharId;
        uint donorPx = rgba8[baseIdx];

        // 1. HeadGear (Bald / BillyCap / JeffHat)
        if (!string.IsNullOrWhiteSpace(cosmetics.HeadGear))
        {
            string hg = cosmetics.HeadGear.Trim().ToLowerInvariant();
            if (hg is "billycap" or "cap" or "bone")
            {
                if (isBillyExtraTop || slot == SemanticSlot.Hair)
                {
                    donorId = 4;
                    donorPx = billy;
                }
            }
            else if (hg is "jeffhat" or "hat" or "chapeu")
            {
                if (isBillyExtraTop)
                    return 0;
                if (slot == SemanticSlot.Hair)
                {
                    donorId = 8;
                    donorPx = rgba8[7];
                }
            }
            else if (hg is "bald" or "none" or "careca")
            {
                if (isBillyExtraTop)
                    return 0;
                if (slot == SemanticSlot.Hair)
                {
                    donorId = bareSkinDonor;
                    donorPx = rgba8[bareSkinDonor - 1];
                }
            }
        }

        // 2. FaceGear (Clean / AgentShades / FunnymanFace)
        if (!string.IsNullOrWhiteSpace(cosmetics.FaceGear))
        {
            string fg = cosmetics.FaceGear.Trim().ToLowerInvariant();
            if (fg is "agentshades" or "shades" or "oculos")
            {
                if (isAgentShadesGlint || (slot == SemanticSlot.Shades && IsNearRgb(agent, 0, 0, 0, 8)))
                {
                    donorId = 3;
                    donorPx = agent;
                }
            }
            else if (fg is "funnymanface" or "clown" or "palhaco")
            {
                if (isAgentShadesGlint)
                {
                    donorId = 1;
                    donorPx = johnny;
                }
                else if (slot == SemanticSlot.Skin || isClownNose)
                {
                    donorId = 6;
                    donorPx = funnyman;
                }
            }
            else if (fg is "clean" or "none" or "limpo")
            {
                if (isAgentShadesGlint)
                {
                    donorId = 1;
                    donorPx = johnny;
                }
                else if (slot == SemanticSlot.Shades || isClownNose)
                {
                    donorId = bareSkinDonor;
                    donorPx = rgba8[bareSkinDonor - 1];
                }
            }
        }

        // 3. TorsoStyle (Tank / Vest / Suit / ClownSuit / Jacket / Coat)
        int selectedTorsoDonor = 0;
        if (!string.IsNullOrWhiteSpace(cosmetics.TorsoStyle))
        {
            selectedTorsoDonor = cosmetics.TorsoStyle.Trim().ToLowerInvariant() switch
            {
                "tank" or "johnny" => 1,
                "vest" or "boris" => 2,
                "suit" or "agent" => 3,
                "clownsuit" or "funnyman" => 6,
                "jacket" or "mac" => 7,
                "coat" or "jeff" => 8,
                _ => 0
            };
            bool isChestSlot = slot == SemanticSlot.Torso || (slot == SemanticSlot.Detail && !isClownNose);
            if (isChestSlot && selectedTorsoDonor > 0)
            {
                donorId = selectedTorsoDonor;
                donorPx = rgba8[selectedTorsoDonor - 1];
            }
        }

        // 4. ArmsStyle (Bare / Sleeves / Cuffed)
        if (!string.IsNullOrWhiteSpace(cosmetics.ArmsStyle))
        {
            string ar = cosmetics.ArmsStyle.Trim().ToLowerInvariant();
            if (ar is "bare" or "nus")
            {
                if (slot == SemanticSlot.Sleeves)
                {
                    donorId = bareSkinDonor;
                    donorPx = rgba8[bareSkinDonor - 1];
                }
            }
            else if (ar is "sleeves" or "mangas")
            {
                if (slot == SemanticSlot.Sleeves)
                {
                    // Auto-match selected torso's sleeves (Coat->Jeff, Jacket->Mac, Suit->Agent, Clown->Funnyman, else Boris)
                    int sleeveDonor = selectedTorsoDonor is 2 or 3 or 6 or 7 or 8 ? selectedTorsoDonor : 2;
                    donorId = sleeveDonor;
                    donorPx = rgba8[sleeveDonor - 1];
                }
            }
            else if (ar is "cuffed" or "punho" or "terno")
            {
                if (slot == SemanticSlot.Sleeves)
                {
                    donorId = 3;
                    donorPx = agent;
                }
            }
        }

        // 5. HandsStyle (Bare / Gloves)
        if (!string.IsNullOrWhiteSpace(cosmetics.HandsStyle))
        {
            string ha = cosmetics.HandsStyle.Trim().ToLowerInvariant();
            if (ha is "bare" or "nuas" && slot == SemanticSlot.Gloves)
            {
                donorId = bareSkinDonor;
                donorPx = rgba8[bareSkinDonor - 1];
            }
            else if (ha is "gloves" or "luvas" && slot == SemanticSlot.Gloves)
            {
                donorId = 2;
                donorPx = rgba8[1];
            }
        }

        if (!IsOpaque(donorPx))
            return 0;

        return ApplyPaletteToPixel(donorId, donorPx, slot, palette);
    }

    public static SemanticSlot ParseSlotName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return SemanticSlot.None;
        return raw.Trim().ToLowerInvariant() switch
        {
            "skin" or "pele" or "face" => SemanticSlot.Skin,
            "torso" or "shirt" or "camisa" or "body" or "vest" => SemanticSlot.Torso,
            "sleeves" or "arms" or "mangas" or "bracos" => SemanticSlot.Sleeves,
            "hair" or "hat" or "cabelo" or "chapeu" or "headgear" => SemanticSlot.Hair,
            "gloves" or "hands" or "luvas" or "maos" => SemanticSlot.Gloves,
            "shades" or "glasses" or "oculos" or "visor" => SemanticSlot.Shades,
            "detail" or "detalhe" or "tie" or "gravata" or "trim" or "accessory" => SemanticSlot.Detail,
            "outline" or "contorno" or "pants" or "boots" => SemanticSlot.Outline,
            "weapon" or "weapon_fx" or "weaponfx" or "fx" => SemanticSlot.WeaponFx,
            "eraser" or "erase" or "borracha" or "cutout" => SemanticSlot.Eraser,
            _ => SemanticSlot.None
        };
    }

    public static string SlotToId(SemanticSlot slot) => slot switch
    {
        SemanticSlot.Skin => "skin",
        SemanticSlot.Sleeves => "sleeves",
        SemanticSlot.Torso => "torso",
        SemanticSlot.Hair => "hair",
        SemanticSlot.Gloves => "gloves",
        SemanticSlot.Shades => "shades",
        SemanticSlot.Detail => "detail",
        SemanticSlot.Outline => "outline",
        SemanticSlot.WeaponFx => "weapon_fx",
        SemanticSlot.Eraser => "eraser",
        _ => "custom"
    };

    public static string? GetPaletteHexForSlot(CharacterPaletteDef? palette, SemanticSlot slot)
    {
        if (palette == null) return null;
        return slot switch
        {
            SemanticSlot.Skin => palette.Skin,
            SemanticSlot.Sleeves => palette.Sleeves,
            SemanticSlot.Torso => palette.Torso,
            SemanticSlot.Hair => palette.Hair,
            SemanticSlot.Gloves => palette.Gloves,
            SemanticSlot.Shades => palette.Shades,
            SemanticSlot.Detail => palette.Detail,
            SemanticSlot.Outline => palette.Outline,
            _ => null
        };
    }

    public static bool TryParseHexColor(string? raw, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = 0;
        a = 255;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.StartsWith('#')) s = s[1..];

        if (s.Length == 3 || s.Length == 4)
        {
            if (byte.TryParse($"{s[0]}{s[0]}", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                byte.TryParse($"{s[1]}{s[1]}", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                byte.TryParse($"{s[2]}{s[2]}", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                if (s.Length == 4 && !byte.TryParse($"{s[3]}{s[3]}", NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
                    return false;
                return true;
            }
            return false;
        }

        if (s.Length == 6 || s.Length == 8)
        {
            if (byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
                byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
                byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
            {
                if (s.Length == 8 && !byte.TryParse(s[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
                    return false;
                return true;
            }
        }

        return false;
    }

    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
    public static uint PackRgba(byte r, byte g, byte b, byte a) => (uint)(r | (g << 8) | (b << 16) | (a << 24));
    private static bool IsOpaque(uint px) => (px >> 24) >= 128;

    private static bool IsNearRgb(uint px, byte r, byte g, byte b, int tol)
    {
        if ((px >> 24) < 128) return false;
        int pr = (int)(px & 0xFF);
        int pg = (int)((px >> 8) & 0xFF);
        int pb = (int)((px >> 16) & 0xFF);
        return Math.Abs(pr - r) <= tol && Math.Abs(pg - g) <= tol && Math.Abs(pb - b) <= tol;
    }

    private static bool IsNearPixel(uint a, uint b, int tol) =>
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= tol &&
        Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= tol &&
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= tol;
}
