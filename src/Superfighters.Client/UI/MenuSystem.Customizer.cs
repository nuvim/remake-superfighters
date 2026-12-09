using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Draft state for the in-game SFD quick fighter customizer (CRIAR LUTADOR).
/// Changes preview live at 60 FPS with zero disk writes until the player clicks SALVAR EM mods/.
/// </summary>
public sealed class CharacterCustomizerState
{
    public string? EditingModFolder { get; set; }
    public int CharacterId { get; set; } = 9;
    public string Name { get; set; } = "Cyber Johnny";
    public bool EditingName { get; set; }
    public int BaseCharIndex { get; set; } = 1; // 1..8 (default: 1 = Johnny camisa branca!)
    public int PunchMixIndex { get; set; }      // 0 = herdar base, 1..8 = override PUNCH_01..03 / KICK
    public int RunMixIndex { get; set; }        // 0 = herdar base, 1..8 = override RUN / SPRINT
    public int AimMixIndex { get; set; }        // 0 = herdar base, 1..8 = override AIM_*
    public int PreviewAnimIndex { get; set; }
    public int PreviewFacing { get; set; } = 1;
    public CharacterPaletteDef Palette { get; set; } = new();

    public static readonly string[] PreviewAnims =
    {
        "IDLE", "RUN", "SPRINT", "PUNCH_01", "PUNCH_02", "KICK", "JUMPKICK", "AIM_PISTOL", "AIM_SNIPER", "JUMP"
    };

    public void ResetNew(int nextId)
    {
        EditingModFolder = null;
        CharacterId = Math.Clamp(nextId, 9, 255);
        Name = $"Lutador {CharacterId}";
        EditingName = false;
        BaseCharIndex = 1;
        PunchMixIndex = 0;
        RunMixIndex = 0;
        AimMixIndex = 0;
        Palette = new CharacterPaletteDef();
    }

    public void LoadFromMod(SavedCustomCharacterMod mod)
    {
        EditingModFolder = mod.ModFolderName;
        CharacterId = mod.Character.Id;
        Name = mod.Character.Name;
        EditingName = false;
        BaseCharIndex = CharacterDef.BuiltInSpriteKeyToId(mod.Character.BaseCharacter);
        PunchMixIndex = ExtractMixId(mod.Character.PoseBases, "PUNCH_01");
        RunMixIndex = ExtractMixId(mod.Character.PoseBases, "RUN");
        AimMixIndex = ExtractMixId(mod.Character.PoseBases, "AIM_PISTOL");
        Palette = mod.Character.Palette?.Clone() ?? new CharacterPaletteDef();
    }

    public CharacterDef BuildDraftDef(string? authorName = null)
    {
        string baseKey = CharacterPoseCatalog.BuiltInSpriteKeys[Math.Clamp(BaseCharIndex - 1, 0, 7)];
        Dictionary<string, string>? poseBases = null;
        void AddMix(int idx, params string[] labels)
        {
            if (idx is < 1 or > 8) return;
            poseBases ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string k = CharacterPoseCatalog.BuiltInSpriteKeys[idx - 1];
            foreach (string lbl in labels) poseBases[lbl] = k;
        }
        AddMix(PunchMixIndex, "PUNCH_01", "PUNCH_02", "PUNCH_03", "KICK", "JUMPKICK");
        AddMix(RunMixIndex, "RUN", "SPRINT");
        AddMix(AimMixIndex, "AIM_PISTOL", "AIM_MAGNUM", "AIM_UZI", "AIM_SHOTGUN", "AIM_RIFLE", "AIM_SNIPER", "AIM_FLAMETHROWER", "AIM_BAZOOKA");

        return new CharacterDef
        {
            Id = Math.Clamp(CharacterId, 9, 255),
            Key = $"CUSTOM_{CharacterModWriter.SanitizeSlug(Name, $"fighter_{CharacterId}").ToUpperInvariant()}",
            Name = string.IsNullOrWhiteSpace(Name) ? $"Lutador {CharacterId}" : Name.Trim(),
            SpriteKey = $"custom_{CharacterModWriter.SanitizeSlug(Name, $"fighter_{CharacterId}")}",
            BaseCharacter = baseKey,
            PoseBases = poseBases,
            Palette = Palette.Clone(),
            IsCustom = true,
            Author = string.IsNullOrWhiteSpace(authorName) ? "Local Creator" : authorName.Trim()
        };
    }

    private static int ExtractMixId(Dictionary<string, string>? map, string label)
    {
        if (map == null) return 0;
        foreach (var kv in map)
        {
            if (kv.Key.Equals(label, StringComparison.OrdinalIgnoreCase))
            {
                string? norm = CharacterDef.NormalizeBuiltInKey(kv.Value);
                if (!string.IsNullOrEmpty(norm) && norm != "none")
                    return CharacterDef.BuiltInSpriteKeyToId(norm);
            }
        }
        return 0;
    }
}

public sealed partial class MenuSystem
{
    private static readonly (string Label, string Key, string[] Swatches)[] CustomizerSlotRows =
    {
        ("PELE",     "skin",    new[] { "#FFE0C8", "#FFC0A0", "#E8B088", "#D2996C", "#B87A52", "#A06040", "#7A4528", "#4F2C19", "#FFFFFF", "#B7E4C7", "#93C5FD", "#CBD5E1" }),
        ("CABELO",   "hair",    new[] { "#111111", "#2B1B12", "#5C3824", "#802010", "#D97706", "#FACC15", "#E63946", "#16A34A", "#06B6D4", "#3B82F6", "#A855F7", "#F8FAFC" }),
        ("ÓCULOS",   "shades",  new[] { "#09090B", "#1E293B", "#475569", "#DC2626", "#F97316", "#FACC15", "#22C55E", "#00F5D4", "#38BDF8", "#3B82F6", "#A855F7", "#FFFFFF" }),
        ("CAMISA",   "torso",   new[] { "#FAFAFA", "#141418", "#334155", "#D82410", "#991B1B", "#F97316", "#FACC15", "#16A34A", "#065F46", "#1D8CF8", "#1E3A8A", "#7C3AED" }),
        ("MANGAS",   "sleeves", new[] { "#FAFAFA", "#141418", "#1F2937", "#D82410", "#7F1D1D", "#EA580C", "#CA8A04", "#15803D", "#0F766E", "#1D4ED8", "#312E81", "#6D28D9" }),
        ("LUVAS",    "gloves",  new[] { "#09090B", "#262626", "#64748B", "#FAFAFA", "#DC2626", "#7F1D1D", "#F97316", "#FACC15", "#16A34A", "#06B6D4", "#1D4ED8", "#9333EA" }),
        ("DETALHE",  "detail",  new[] { "#FAFAFA", "#09090B", "#DC2626", "#F97316", "#FACC15", "#22C55E", "#00F5D4", "#38BDF8", "#3B82F6", "#A855F7", "#EC4899", "#94A3B8" }),
        ("CONTORNO", "outline", new[] { "#000000", "#18181B", "#1E293B", "#312E81", "#450A0A", "#052E16", "#422006", "#3B0764", "#334155", "#64748B", "#94A3B8", "#E2E8F0" }),
    };

    private static readonly string[] BuiltInShortNames =
        { "Johnny", "Boris", "Agent", "Billy", "Scott", "Funnyman", "Mac", "Jeff" };

    /// <summary>
    /// 6. IN-GAME QUICK FIGHTER CUSTOMIZER (SFD-style 8-slot semantic palette + pose mix + 1-click Web SVG Studio).
    /// Zero PNGs written to disk — saves compact JSON directly to mods/char_&lt;slug&gt;/.
    /// </summary>
    public void DrawCharacterCustomizer(
        MenuState st,
        CharacterCustomizerState cust,
        int sw,
        int sh,
        Action<CharacterDef, string?> onSave,
        Action onOpenWebStudio,
        Action onReloadMods,
        Action onBack,
        Action<string>? onDeleteExisting = null,
        IReadOnlyList<SavedCustomCharacterMod>? existingMods = null,
        string? activeStudioUrl = null,
        MenuNavInput nav = default,
        int connectedGamepads = 0,
        GamepadBrand activeBrand = GamepadBrand.Xbox,
        bool hasLiveBackdrop = false,
        bool muted = false,
        Action? onToggleMute = null)
    {
        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        int slide = GetSlideOffsetPx(18);
        int pw = Math.Min(sw - 32, 1080);
        int ph = Math.Min(sh - HeaderHeight - FooterHeight - 24, 578);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(10, (sh - HeaderHeight - FooterHeight - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 238);

        int leftW = Math.Clamp((int)(pw * 0.37f), 320, 390);
        int rightX = px + leftW + 18;
        int rightW = pw - leftW - 36;
        int lx = px + 18;
        int topY = py + 16;

        // Vertical divider between preview and palette columns
        Raylib.DrawLine(px + leftW + 4, py + 14, px + leftW + 4, py + ph - 66, new Color(64, 72, 88, 175));

        // === LEFT COLUMN: LIVE ANIMATED PREVIEW + IDENTITY + POSE MIX ===
        UiText.DrawTitle("CRIAR LUTADOR", lx, topY, 20, ChalkWhite, shadow: false);
        string idTag = cust.EditingModFolder != null ? $"EDITANDO #{cust.CharacterId}" : $"NOVO #{cust.CharacterId}";
        int idW = UiText.Measure(idTag, 11) + 14;
        Raylib.DrawRectangle(lx + leftW - 18 - idW, topY + 2, idW, 20, new Color(18, 28, 42, 240));
        Raylib.DrawRectangleLines(lx + leftW - 18 - idW, topY + 2, idW, 20, AccentCyan);
        UiText.Draw(idTag, lx + leftW - 18 - idW + 7, topY + 6, 11, AccentCyan);

        // Quick switcher for saved custom mods + "+ NOVO"
        int rowY = topY + 28;
        int modCount = existingMods?.Count ?? 0;
        if (DrawButton(new Rectangle(lx, rowY, 74, 24), "+ NOVO", fontSize: 11))
        {
            PlayClick();
            cust.ResetNew(_content.AllocateNextCustomCharacterId());
        }
        if (modCount > 0 && existingMods != null)
        {
            int curModIdx = cust.EditingModFolder == null
                ? -1
                : existingMods.Select((m, i) => (m, i)).FirstOrDefault(t => t.m.ModFolderName == cust.EditingModFolder).i;
            if (cust.EditingModFolder != null && existingMods.All(m => m.ModFolderName != cust.EditingModFolder))
                curModIdx = -1;

            if (DrawButton(new Rectangle(lx + 80, rowY, 152, 24), $"SALVOS ({modCount}) >", fontSize: 11))
            {
                PlayClick();
                int nextIdx = (curModIdx + 1) % existingMods.Count;
                cust.LoadFromMod(existingMods[nextIdx]);
            }
            if (cust.EditingModFolder != null && onDeleteExisting != null &&
                DrawButton(new Rectangle(lx + 238, rowY, 72, 24), "EXCLUIR", danger: true, fontSize: 10))
            {
                PlayClick(true);
                string delFolder = cust.EditingModFolder;
                cust.ResetNew(_content.AllocateNextCustomCharacterId());
                onDeleteExisting(delFolder);
            }
        }
        else
        {
            UiText.Draw("0 custom salvos em mods/", lx + 84, rowY + 6, 11, MutedSteel);
        }

        // Giant iconic 2011 chamfered vermilion portrait preview box
        int boxSize = Math.Min(176, ph - 360);
        boxSize = Math.Max(136, boxSize);
        int boxX = lx + (leftW - 18 - boxSize) / 2;
        int boxY = rowY + 32;
        int chf = 5;
        Raylib.DrawRectangle(boxX - 2, boxY - 2, boxSize + 4, boxSize + 4, new Color(5, 6, 9, 255));
        Raylib.DrawRectangle(boxX + chf, boxY, boxSize - chf * 2, boxSize, new Color(216, 36, 16, 255));
        Raylib.DrawRectangle(boxX, boxY + chf, boxSize, boxSize - chf * 2, new Color(216, 36, 16, 255));
        Raylib.DrawRectangle(boxX + 2, boxY + boxSize - 34, boxSize - 4, 32, new Color(132, 22, 10, 255));
        Raylib.DrawRectangleLines(boxX, boxY, boxSize, boxSize, ChalkWhite);

        var draftDef = cust.BuildDraftDef(st.PlayerName);
        string anim = CharacterCustomizerState.PreviewAnims[Math.Clamp(cust.PreviewAnimIndex, 0, CharacterCustomizerState.PreviewAnims.Length - 1)];
        int animFrame = 1 + ((int)(_uiTime * 8.0) % 7);
        _renderer?.DrawCharacterPreviewPortrait(
            draftDef,
            new Rectangle(boxX + 3, boxY + 3, boxSize - 6, boxSize - 6),
            _uiTime,
            anim,
            animFrame,
            cust.PreviewFacing,
            zoom: boxSize / 34f);

        // Animation switcher row below portrait
        int ay = boxY + boxSize + 8;
        int colW = leftW - 18;
        if (DrawButton(new Rectangle(lx, ay, 30, 24), "<", fontSize: 12))
        {
            PlayClick();
            cust.PreviewAnimIndex = (cust.PreviewAnimIndex + CharacterCustomizerState.PreviewAnims.Length - 1) % CharacterCustomizerState.PreviewAnims.Length;
        }
        Raylib.DrawRectangle(lx + 34, ay, colW - 102, 24, new Color(12, 15, 22, 245));
        Raylib.DrawRectangleLines(lx + 34, ay, colW - 102, 24, PanelBorder);
        int aw = UiText.Measure(anim, 11);
        UiText.Draw(anim, lx + 34 + (colW - 102 - aw) / 2, ay + 6, 11, AccentGold);
        if (DrawButton(new Rectangle(lx + colW - 64, ay, 30, 24), ">", fontSize: 12))
        {
            PlayClick();
            cust.PreviewAnimIndex = (cust.PreviewAnimIndex + 1) % CharacterCustomizerState.PreviewAnims.Length;
        }
        if (DrawButton(new Rectangle(lx + colW - 30, ay, 30, 24), cust.PreviewFacing >= 0 ? "→" : "←", fontSize: 12))
        {
            PlayClick();
            cust.PreviewFacing = -cust.PreviewFacing;
        }

        // Editable character name box
        int fy = ay + 34;
        UiText.Draw("NOME DO LUTADOR", lx, fy, 10, MutedSteel);
        var nameRect = new Rectangle(lx, fy + 14, colW, 28);
        bool nHov = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), nameRect);
        if (nHov && Raylib.IsMouseButtonPressed(MouseButton.Left)) cust.EditingName = true;
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left)) cust.EditingName = false;
        if (cust.EditingName)
        {
            string nm = cust.Name;
            HandleTextInput(ref nm, 20);
            cust.Name = nm;
            if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.Escape))
                cust.EditingName = false;
        }
        Raylib.DrawRectangleRec(nameRect, new Color(14, 18, 25, 250));
        Raylib.DrawRectangleLinesEx(nameRect, cust.EditingName ? 1.8f : 1f, cust.EditingName ? AccentGold : (nHov ? SteelBright : PanelBorder));
        UiText.Draw(cust.Name + (cust.EditingName ? "_" : ""), (int)nameRect.X + 8, (int)nameRect.Y + 6, 14, ChalkWhite);

        // Base + Quick Mix-and-Match rows
        int my = fy + 50;
        DrawMixRow(lx, my, colW, "BASE PADRÃO:", BuiltInShortNames[Math.Clamp(cust.BaseCharIndex - 1, 0, 7)],
            () => cust.BaseCharIndex = cust.BaseCharIndex <= 1 ? 8 : cust.BaseCharIndex - 1,
            () => cust.BaseCharIndex = cust.BaseCharIndex >= 8 ? 1 : cust.BaseCharIndex + 1, AccentGold);
        my += 30;
        DrawMixRow(lx, my, colW, "MIX SOCO/CHUTE:", cust.PunchMixIndex == 0 ? "Herdar" : BuiltInShortNames[cust.PunchMixIndex - 1],
            () => { cust.PunchMixIndex = (cust.PunchMixIndex + 8) % 9; cust.PreviewAnimIndex = 3; },
            () => { cust.PunchMixIndex = (cust.PunchMixIndex + 1) % 9; cust.PreviewAnimIndex = 3; },
            cust.PunchMixIndex == 0 ? MutedSteel : AccentCyan);
        my += 30;
        DrawMixRow(lx, my, colW, "MIX CORRIDA:", cust.RunMixIndex == 0 ? "Herdar" : BuiltInShortNames[cust.RunMixIndex - 1],
            () => { cust.RunMixIndex = (cust.RunMixIndex + 8) % 9; cust.PreviewAnimIndex = 1; },
            () => { cust.RunMixIndex = (cust.RunMixIndex + 1) % 9; cust.PreviewAnimIndex = 1; },
            cust.RunMixIndex == 0 ? MutedSteel : AccentCyan);
        my += 30;
        DrawMixRow(lx, my, colW, "MIX ARMAS:", cust.AimMixIndex == 0 ? "Herdar" : BuiltInShortNames[cust.AimMixIndex - 1],
            () => { cust.AimMixIndex = (cust.AimMixIndex + 8) % 9; cust.PreviewAnimIndex = 7; },
            () => { cust.AimMixIndex = (cust.AimMixIndex + 1) % 9; cust.PreviewAnimIndex = 7; },
            cust.AimMixIndex == 0 ? MutedSteel : AccentCyan);

        // === RIGHT COLUMN: SFD 8-CHANNEL PALETTE (0 PNGs!) + PRESETS ===
        UiText.DrawTitle("PALETA SFD (0 PNGs)", rightX, topY, 20, ChalkWhite, shadow: false);
        const string palHint = "Armas e sangue protegidos automaticamente";
        int palHintW = UiText.Measure(palHint, 11);
        UiText.Draw(palHint, rightX + rightW - palHintW, topY + 6, 11, MutedSteel);

        // Quick preset strip
        int pry = topY + 28;
        (string Label, Action Apply)[] presets =
        {
            ("Original", () => cust.Palette = new CharacterPaletteDef()),
            ("Cyber", () => cust.Palette = new CharacterPaletteDef { Skin="#D2996C", Hair="#E63946", Shades="#00F5D4", Torso="#1D4ED8", Sleeves="#111827", Gloves="#09090B", Detail="#38BDF8" }),
            ("SWAT", () => cust.Palette = new CharacterPaletteDef { Skin="#E8B088", Hair="#1E293B", Shades="#09090B", Torso="#1E3A8A", Sleeves="#111827", Gloves="#09090B", Detail="#94A3B8" }),
            ("Hitman", () => cust.Palette = new CharacterPaletteDef { Skin="#FFE0C8", Shades="#09090B", Torso="#141418", Sleeves="#141418", Gloves="#262626", Detail="#DC2626" }),
            ("Boxe", () => cust.Palette = new CharacterPaletteDef { Skin="#A06040", Hair="#111111", Torso="#FAFAFA", Gloves="#DC2626", Detail="#DC2626" }),
            ("Ninja", () => cust.Palette = new CharacterPaletteDef { Skin="#E8B088", Hair="#111111", Shades="#991B1B", Torso="#141418", Sleeves="#141418", Gloves="#7F1D1D", Detail="#DC2626" }),
            ("Aleatório", () => RandomizePalette(cust.Palette)),
        };
        int pbx = rightX;
        int pbw = (rightW - (presets.Length - 1) * 5) / presets.Length;
        for (int i = 0; i < presets.Length; i++)
        {
            if (DrawButton(new Rectangle(pbx, pry, pbw, 25), presets[i].Label, fontSize: 11))
            {
                PlayClick();
                presets[i].Apply();
            }
            pbx += pbw + 5;
        }

        // 8 semantic color swatch rows
        int sry = pry + 40;
        int rowStep = Math.Min(46, Math.Max(36, (ph - 196) / CustomizerSlotRows.Length));
        int lblW = 86;
        int autoW = 60;
        int swAreaW = rightW - lblW - autoW - 14;
        var mpos = Raylib.GetMousePosition();

        for (int r = 0; r < CustomizerSlotRows.Length; r++)
        {
            var row = CustomizerSlotRows[r];
            string? curHex = GetPaletteField(cust.Palette, row.Key);
            int swCount = row.Swatches.Length;
            int swGap = 4;
            int swW = Math.Max(18, (swAreaW - (swCount - 1) * swGap) / swCount);
            int swH = Math.Min(26, rowStep - 10);
            int cy = sry + r * rowStep;

            // Subtle row bar
            Raylib.DrawRectangle(rightX, cy - 3, rightW, swH + 6, (r & 1) == 0 ? new Color(14, 18, 26, 150) : new Color(10, 13, 19, 100));
            UiText.DrawTitle(row.Label, rightX + 6, cy + (swH - 12) / 2, 11, curHex != null ? ChalkWhite : MutedSteel, shadow: false);

            int sx = rightX + lblW;
            for (int c = 0; c < swCount; c++)
            {
                string hx = row.Swatches[c];
                CharacterPaletteRules.TryParseHexColor(hx, out byte cr, out byte cg, out byte cb, out _);
                var rect = new Rectangle(sx, cy, swW, swH);
                bool active = string.Equals(curHex, hx, StringComparison.OrdinalIgnoreCase);
                bool hov = Raylib.CheckCollisionPointRec(mpos, rect);
                Raylib.DrawRectangleRec(rect, new Color(cr, cg, cb, (byte)255));
                Raylib.DrawRectangleLinesEx(rect, active ? 2.5f : (hov ? 1.5f : 1f), active ? AccentGold : (hov ? ChalkWhite : new Color(48, 56, 70, 220)));
                if (hov && Raylib.IsMouseButtonPressed(MouseButton.Left))
                {
                    PlayClick();
                    SetPaletteField(cust.Palette, row.Key, hx);
                }
                sx += swW + swGap;
            }

            // AUTO reset button
            bool isAuto = string.IsNullOrWhiteSpace(curHex);
            if (DrawButton(new Rectangle(rightX + rightW - autoW, cy, autoW, swH), isAuto ? "AUTO" : "LIMPAR", fontSize: 10, primary: false))
            {
                PlayClick();
                SetPaletteField(cust.Palette, row.Key, null);
            }
        }

        // Info note pointing out the browser .SVG Studio for pixel-by-pixel drawing across all 77 poses
        int noteY = py + ph - 98;
        Raylib.DrawRectangle(rightX, noteY, rightW, 28, new Color(12, 20, 32, 210));
        Raylib.DrawRectangleLines(rightX, noteY, rightW, 28, new Color(56, 130, 178, 170));
        string noteText = activeStudioUrl != null
            ? $"Studio .SVG ativo em {activeStudioUrl}  •  Ao salvar no navegador o jogo recarrega sozinho!"
            : "Quer desenhar chapéus, roupas ou misturar cada uma das 77 poses em .SVG? Clique em ABRIR STUDIO .SVG abaixo!";
        UiText.Draw(noteText, rightX + 10, noteY + 8, 11, AccentCyan);

        // === BOTTOM ACTION BAR ===
        int by = py + ph - 54;
        Raylib.DrawLine(px + 14, by - 10, px + pw - 14, by - 10, new Color(64, 72, 88, 185));

        int saveW = 248;
        int studioW = 246;
        int reloadW = 148;
        int backW = 146;
        if (DrawButton(new Rectangle(px + 18, by, saveW, 40), "SALVAR EM mods/ (0 PNGs)", primary: true, fontSize: 13))
        {
            PlayClick();
            onSave(draftDef, cust.EditingModFolder);
        }
        if (DrawButton(new Rectangle(px + 18 + saveW + 10, by, studioW, 40), activeStudioUrl != null ? "ABRIR STUDIO .SVG (ATIVO)" : "ABRIR STUDIO .SVG (WEB)", fontSize: 12))
        {
            PlayClick();
            onOpenWebStudio();
        }
        if (DrawButton(new Rectangle(px + 18 + saveW + studioW + 20, by, reloadW, 40), "RECARREGAR MODS", fontSize: 11))
        {
            PlayClick();
            onReloadMods();
        }
        if (DrawButton(new Rectangle(px + pw - 18 - backW, by, backW, 40), "VOLTAR (ESC)", fontSize: 13) ||
            (!cust.EditingName && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
        {
            PlayClick(true);
            onBack();
        }

        DrawNoirHeader(st, sw, "CRIADOR DE LUTADORES • SFD & .SVG (ZERO PNG)", connectedGamepads, activeBrand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, "Clique nas cores para ver ao vivo   •   Salva em mods/char_<nome>/   •   ESC Voltar", connectedGamepads, activeBrand);
    }

    private void DrawMixRow(int x, int y, int w, string label, string value, Action onPrev, Action onNext, Color valueColor)
    {
        UiText.Draw(label, x, y + 6, 10, MutedSteel);
        int bw = 26;
        int valW = 88;
        int rx = x + w - (bw * 2 + valW + 8);
        if (DrawButton(new Rectangle(rx, y, bw, 24), "<", fontSize: 11)) { PlayClick(); onPrev(); }
        Raylib.DrawRectangle(rx + bw + 4, y, valW, 24, new Color(12, 15, 22, 240));
        Raylib.DrawRectangleLines(rx + bw + 4, y, valW, 24, PanelBorder);
        int vw = UiText.Measure(value, 11);
        UiText.Draw(value, rx + bw + 4 + (valW - vw) / 2, y + 6, 11, valueColor);
        if (DrawButton(new Rectangle(rx + bw + valW + 8, y, bw, 24), ">", fontSize: 11)) { PlayClick(); onNext(); }
    }

    private static string? GetPaletteField(CharacterPaletteDef p, string key) => key switch
    {
        "skin" => p.Skin,
        "hair" => p.Hair,
        "shades" => p.Shades,
        "torso" => p.Torso,
        "sleeves" => p.Sleeves,
        "gloves" => p.Gloves,
        "detail" => p.Detail,
        "outline" => p.Outline,
        _ => null
    };

    private static void SetPaletteField(CharacterPaletteDef p, string key, string? val)
    {
        switch (key)
        {
            case "skin": p.Skin = val; break;
            case "hair": p.Hair = val; break;
            case "shades": p.Shades = val; break;
            case "torso": p.Torso = val; break;
            case "sleeves": p.Sleeves = val; break;
            case "gloves": p.Gloves = val; break;
            case "detail": p.Detail = val; break;
            case "outline": p.Outline = val; break;
        }
    }

    private static void RandomizePalette(CharacterPaletteDef p)
    {
        var rng = Random.Shared;
        string Pick(string[] arr) => arr[rng.Next(arr.Length)];
        p.Skin = Pick(new[] { "#FFE0C8", "#FFC0A0", "#D2996C", "#B87A52", "#A06040", "#7A4528" });
        string[] cloths = { "#FAFAFA", "#141418", "#D82410", "#F97316", "#FACC15", "#16A34A", "#1D8CF8", "#1E3A8A", "#7C3AED", "#06B6D4" };
        p.Torso = Pick(cloths);
        p.Sleeves = rng.NextDouble() < 0.75 ? Pick(cloths) : null;
        p.Detail = Pick(cloths);
        p.Hair = rng.NextDouble() < 0.65 ? Pick(new[] { "#111111", "#2B1B12", "#5C3824", "#E63946", "#FACC15", "#F8FAFC", "#16A34A" }) : null;
        p.Gloves = rng.NextDouble() < 0.55 ? Pick(new[] { "#09090B", "#7F1D1D", "#DC2626", "#FAFAFA", "#1E3A8A" }) : null;
        p.Shades = rng.NextDouble() < 0.50 ? Pick(new[] { "#09090B", "#00F5D4", "#DC2626", "#FACC15" }) : null;
        p.Outline = null;
    }
}
