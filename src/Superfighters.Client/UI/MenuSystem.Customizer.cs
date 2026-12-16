using Raylib_cs;
using Superfighters.Client.Input;
using Superfighters.Content;
using Superfighters.Content.Models;
using Superfighters.Core.Simulation;

namespace Superfighters.Client.UI;

/// <summary>
/// Immutable undo snapshot for the native in-game fighter customizer.
/// </summary>
public readonly record struct CustomizerUndoSnapshot(
    string Name,
    int BaseCharIndex,
    CharacterPaletteDef Palette,
    CharacterCosmeticsDef Cosmetics);

/// <summary>
/// Draft state for the 100% native in-game SFD fighter customizer (CRIAR LUTADOR).
/// Changes preview live at 60 FPS with zero disk writes until the player clicks SALVAR EM mods/.
/// </summary>
public sealed class CharacterCustomizerState
{
    private const int MaxUndoSteps = 30;

    public string? EditingModFolder { get; set; }
    public int CharacterId { get; set; } = 9;
    public string Name { get; set; } = "Cyber Johnny";
    public bool EditingName { get; set; }
    public int BaseCharIndex { get; set; } = 1; // 1..8 (default: 1 = Johnny camisa branca)
    public int PunchMixIndex { get; set; }      // Preserved for legacy PoseBases mods
    public int RunMixIndex { get; set; }
    public int AimMixIndex { get; set; }
    public int PreviewAnimIndex { get; set; }
    public int PreviewFacing { get; set; } = 1;
    /// <summary>0 = Classic Vermilion, 1 = Dark Noir, 2 = Light Studio.</summary>
    public int PreviewBgMode { get; set; }
    /// <summary>Active semantic palette row (0..7) edited by the native RGB fine color picker.</summary>
    public int SelectedColorSlot { get; set; } = 3; // Default: CAMISA
    /// <summary>First visible index in the saved-fighters visual mini-portrait carousel.</summary>
    public int SavedCarouselOffset { get; set; }
    public CharacterPaletteDef Palette { get; set; } = new();
    public CharacterCosmeticsDef Cosmetics { get; set; } = new();

    private readonly List<CustomizerUndoSnapshot> _undoStack = new(MaxUndoSteps);
    private CharacterDef? _cachedDraft;
    private bool _draftDirty = true;

    public int UndoCount => _undoStack.Count;

    public static readonly string[] PreviewAnims =
    {
        "IDLE", "RUN", "SPRINT", "PUNCH_01", "PUNCH_02", "KICK", "JUMPKICK", "AIM_PISTOL", "AIM_SNIPER", "JUMP", "DIVE"
    };

    public void MarkDirty() => _draftDirty = true;

    public void PushUndo()
    {
        if (_undoStack.Count >= MaxUndoSteps)
            _undoStack.RemoveAt(0);
        _undoStack.Add(new CustomizerUndoSnapshot(Name, BaseCharIndex, Palette.Clone(), Cosmetics.Clone()));
    }

    public bool TryUndo()
    {
        if (_undoStack.Count == 0)
            return false;

        var snap = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        Name = snap.Name;
        BaseCharIndex = snap.BaseCharIndex;
        Palette = snap.Palette.Clone();
        Cosmetics = snap.Cosmetics.Clone();
        _draftDirty = true;
        return true;
    }

    public void ClearUndo() => _undoStack.Clear();

    public void ResetNew(int nextId)
    {
        _undoStack.Clear();
        EditingModFolder = null;
        CharacterId = Math.Clamp(nextId, 9, 255);
        Name = $"Lutador {CharacterId}";
        EditingName = false;
        BaseCharIndex = 1;
        PunchMixIndex = 0;
        RunMixIndex = 0;
        AimMixIndex = 0;
        Palette = new CharacterPaletteDef();
        Cosmetics = new CharacterCosmeticsDef();
        _draftDirty = true;
    }

    public void DuplicateAsNew(int nextId)
    {
        PushUndo();
        EditingModFolder = null;
        CharacterId = Math.Clamp(nextId, 9, 255);
        string baseName = string.IsNullOrWhiteSpace(Name) ? "Lutador" : Name.Trim();
        if (baseName.Length > 17) baseName = baseName[..17].TrimEnd();
        Name = $"{baseName} II";
        EditingName = false;
        _draftDirty = true;
    }

    public void LoadFromMod(SavedCustomCharacterMod mod)
    {
        _undoStack.Clear();
        EditingModFolder = mod.ModFolderName;
        CharacterId = mod.Character.Id;
        Name = mod.Character.Name;
        EditingName = false;
        BaseCharIndex = CharacterDef.BuiltInSpriteKeyToId(mod.Character.BaseCharacter);
        PunchMixIndex = ExtractMixId(mod.Character.PoseBases, "PUNCH_01");
        RunMixIndex = ExtractMixId(mod.Character.PoseBases, "RUN");
        AimMixIndex = ExtractMixId(mod.Character.PoseBases, "AIM_PISTOL");
        Palette = mod.Character.Palette?.Clone() ?? new CharacterPaletteDef();
        Cosmetics = mod.Character.Cosmetics?.Clone() ?? new CharacterCosmeticsDef();
        _draftDirty = true;
    }

    public CharacterDef GetOrBuildDraftDef(string? authorName = null)
    {
        if (_cachedDraft == null || _draftDirty)
        {
            _cachedDraft = BuildDraftDef(authorName);
            _draftDirty = false;
        }
        return _cachedDraft;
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
            Cosmetics = Cosmetics.HasAnyCosmetic ? Cosmetics.Clone() : null,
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

    private static readonly string[] PreviewBgLabels = { "CLÁSSICO", "ESCURO", "CLARO" };

    private static readonly (string? Value, string Label)[] HeadGearOptions =
        { (null, "Base"), ("Bald", "Careca"), ("BillyCap", "Boné Billy"), ("JeffHat", "Chapéu Jeff") };

    private static readonly (string? Value, string Label)[] FaceGearOptions =
        { (null, "Base"), ("Clean", "Limpo"), ("AgentShades", "Óculos Agent"), ("FunnymanFace", "Palhaço") };

    private static readonly (string? Value, string Label)[] TorsoStyleOptions =
        { (null, "Base"), ("Tank", "Regata"), ("Vest", "Colete Boris"), ("Suit", "Terno Agent"), ("ClownSuit", "Paletó"), ("Jacket", "Jaq. Mac"), ("Coat", "Jaq. Jeff") };

    private static readonly (string? Value, string Label)[] ArmsStyleOptions =
        { (null, "Base"), ("Bare", "Nus"), ("Sleeves", "Mangas"), ("Cuffed", "Manga Terno") };

    private static readonly (string? Value, string Label)[] HandsStyleOptions =
        { (null, "Base"), ("Bare", "Nuas"), ("Gloves", "Luvas") };

    private static readonly (string Label, Action<CharacterCustomizerState> Apply)[] CustomizerPresets =
    {
        ("Original", c => { c.Palette = new CharacterPaletteDef(); c.Cosmetics = new CharacterCosmeticsDef(); }),
        ("Cyber", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "BillyCap", FaceGear = "AgentShades", TorsoStyle = "Jacket", ArmsStyle = "Sleeves", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Skin = "#D2996C", Hair = "#E63946", Shades = "#00F5D4", Torso = "#1D4ED8", Sleeves = "#111827", Gloves = "#09090B", Detail = "#38BDF8" };
        }),
        ("SWAT", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "BillyCap", FaceGear = "AgentShades", TorsoStyle = "Vest", ArmsStyle = "Sleeves", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Skin = "#E8B088", Hair = "#1E293B", Shades = "#09090B", Torso = "#1E3A8A", Sleeves = "#111827", Gloves = "#09090B", Detail = "#94A3B8" };
        }),
        ("Hitman", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "Bald", FaceGear = "AgentShades", TorsoStyle = "Suit", ArmsStyle = "Cuffed", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Skin = "#FFE0C8", Shades = "#09090B", Torso = "#141418", Sleeves = "#141418", Gloves = "#262626", Detail = "#DC2626" };
        }),
        ("Aviador", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "JeffHat", FaceGear = "AgentShades", TorsoStyle = "Coat", ArmsStyle = "Sleeves", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Skin = "#E8B088", Hair = "#5C3824", Shades = "#09090B", Torso = "#7F1D1D", Sleeves = "#5C3824", Gloves = "#262626", Detail = "#FACC15" };
        }),
        ("Palhaço", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "JeffHat", FaceGear = "FunnymanFace", TorsoStyle = "ClownSuit", ArmsStyle = "Cuffed", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Hair = "#16A34A", Torso = "#7C3AED", Sleeves = "#6D28D9", Gloves = "#16A34A", Detail = "#DC2626" };
        }),
        ("Tático", c =>
        {
            c.Cosmetics = new CharacterCosmeticsDef { HeadGear = "BillyCap", FaceGear = "AgentShades", TorsoStyle = "Vest", ArmsStyle = "Sleeves", HandsStyle = "Gloves" };
            c.Palette = new CharacterPaletteDef { Skin = "#D2996C", Hair = "#2B1B12", Shades = "#FACC15", Torso = "#065F46", Sleeves = "#1F2937", Gloves = "#09090B", Detail = "#16A34A" };
        }),
        ("Aleatório", c => { RandomizeCosmetics(c.Cosmetics); RandomizePalette(c.Palette); }),
    };

    private int _draggingRgbChannel = -1;

    /// <summary>
    /// 6. 100% NATIVE IN-GAME FIGHTER CUSTOMIZER (3-Zone Noir Arcade Layout, Zero Browser, Zero PNGs).
    /// Keeps optional <paramref name="onOpenWebStudio"/> / <paramref name="activeStudioUrl"/> parameters for backward signature compatibility while keeping the public UI 100% native.
    /// </summary>
    public void DrawCharacterCustomizer(
        MenuState st,
        CharacterCustomizerState cust,
        int sw,
        int sh,
        Action<CharacterDef, string?> onSave,
        Action? onOpenWebStudio,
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
        _ = onOpenWebStudio;
        _ = activeStudioUrl;

        if (!hasLiveBackdrop)
            Raylib.ClearBackground(BgDark);

        // Ctrl+Z Undo shortcut when not typing fighter name
        if (!cust.EditingName
            && (Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl))
            && Raylib.IsKeyPressed(KeyboardKey.Z)
            && cust.TryUndo())
        {
            PlayClick(true);
        }

        int slide = GetSlideOffsetPx(18);
        int pw = Math.Min(sw - 28, 1188);
        int ph = Math.Min(sh - HeaderHeight - FooterHeight - 20, 594);
        int px = (sw - pw) / 2 + slide;
        int py = HeaderHeight + Math.Max(10, (sh - HeaderHeight - FooterHeight - ph) / 2);

        DrawNoirPanel(px, py, pw, ph, topRedAccent: true, bgAlpha: 240);

        int pad = 16;
        int gutter = 16;
        int innerW = pw - pad * 2;
        int col1W = Math.Clamp((int)(innerW * 0.275f), 268, 316);
        int col2W = Math.Clamp((int)(innerW * 0.275f), 260, 316);
        int col3W = innerW - col1W - col2W - gutter * 2;

        int col1X = px + pad;
        int col2X = col1X + col1W + gutter;
        int col3X = col2X + col2W + gutter;
        int topY = py + 14;
        int bodyBottomY = py + ph - 64;

        // Vertical column dividers
        var divCol = new Color(64, 72, 88, 165);
        Raylib.DrawLine(col2X - gutter / 2, topY, col2X - gutter / 2, bodyBottomY, divCol);
        Raylib.DrawLine(col3X - gutter / 2, topY, col3X - gutter / 2, bodyBottomY, divCol);

        var draftDef = cust.GetOrBuildDraftDef(st.PlayerName);

        DrawCustomizerPreviewColumn(cust, draftDef, col1X, topY, col1W, bodyBottomY, existingMods, onDeleteExisting);
        DrawCustomizerIdentityColumn(cust, col2X, topY, col2W, bodyBottomY);
        DrawCustomizerColorLabColumn(cust, col3X, topY, col3W, bodyBottomY);

        // === BOTTOM ACTION BAR (100% NATIVE — ZERO WEB STUDIO BUTTON) ===
        int by = py + ph - 52;
        Raylib.DrawLine(px + 14, by - 10, px + pw - 14, by - 10, new Color(64, 72, 88, 185));

        int saveW = 248;
        int reloadW = 160;
        int undoW = 176;
        int backW = 148;

        if (DrawButton(new Rectangle(px + pad, by, saveW, 40), "SALVAR EM mods/ (0 PNGs)", primary: true, fontSize: 13))
        {
            PlayClick();
            onSave(draftDef, cust.EditingModFolder);
        }

        if (DrawButton(new Rectangle(px + pad + saveW + 10, by, reloadW, 40), "RECARREGAR MODS", fontSize: 11))
        {
            PlayClick();
            onReloadMods();
        }

        string undoLabel = cust.UndoCount > 0 ? $"DESFAZER ({cust.UndoCount})  Ctrl+Z" : "DESFAZER (Ctrl+Z)";
        if (DrawButton(new Rectangle(px + pad + saveW + reloadW + 20, by, undoW, 40), undoLabel, fontSize: 11))
        {
            if (cust.TryUndo()) PlayClick(true);
        }

        if (DrawButton(new Rectangle(px + pw - pad - backW, by, backW, 40), "VOLTAR (ESC)", fontSize: 13) ||
            (!cust.EditingName && (Raylib.IsKeyPressed(KeyboardKey.Escape) || nav.Cancel)))
        {
            PlayClick(true);
            _draggingRgbChannel = -1;
            onBack();
        }

        DrawNoirHeader(st, sw, "CRIADOR DE LUTADORES • NATIVO (ZERO PNG)", connectedGamepads, activeBrand, muted, onToggleMute);
        DrawNoirFooter(sw, sh, "Personalize peças e cores ao vivo   •   Arraste os sliders RGB para qualquer cor   •   Ctrl+Z Desfazer   •   ESC Voltar", connectedGamepads, activeBrand);
    }

    private void DrawCustomizerPreviewColumn(
        CharacterCustomizerState cust,
        CharacterDef draftDef,
        int x,
        int topY,
        int w,
        int bottomY,
        IReadOnlyList<SavedCustomCharacterMod>? existingMods,
        Action<string>? onDeleteExisting)
    {
        UiText.DrawTitle("PREVIEW AO VIVO", x, topY, 17, ChalkWhite, shadow: false);
        string idTag = cust.EditingModFolder != null ? $"EDITANDO #{cust.CharacterId}" : $"NOVO #{cust.CharacterId}";
        int idW = UiText.Measure(idTag, 10) + 12;
        Raylib.DrawRectangle(x + w - idW, topY + 2, idW, 18, new Color(18, 28, 42, 240));
        Raylib.DrawRectangleLines(x + w - idW, topY + 2, idW, 18, AccentCyan);
        UiText.Draw(idTag, x + w - idW + 6, topY + 5, 10, AccentCyan);

        // Large live animated portrait box with 3 background modes
        int availH = bottomY - topY;
        int boxSize = Math.Clamp(availH - 292, 148, 192);
        int boxX = x + (w - boxSize) / 2;
        int boxY = topY + 28;
        DrawPreviewBackdropFrame(boxX, boxY, boxSize, cust.PreviewBgMode);

        string anim = CharacterCustomizerState.PreviewAnims[Math.Clamp(cust.PreviewAnimIndex, 0, CharacterCustomizerState.PreviewAnims.Length - 1)];
        int animFrame = 1 + ((int)(_uiTime * 8.0) % 7);
        _renderer?.DrawCharacterPreviewPortrait(
            draftDef,
            new Rectangle(boxX + 3, boxY + 3, boxSize - 6, boxSize - 6),
            _uiTime,
            anim,
            animFrame,
            cust.PreviewFacing,
            zoom: boxSize / 33f);

        // Background mode pill row (Clássico / Escuro / Claro)
        int bgY = boxY + boxSize + 8;
        int bgGap = 4;
        int bgBtnW = (w - bgGap * 2) / 3;
        for (int i = 0; i < PreviewBgLabels.Length; i++)
        {
            bool active = cust.PreviewBgMode == i;
            if (DrawButton(new Rectangle(x + i * (bgBtnW + bgGap), bgY, bgBtnW, 22), PreviewBgLabels[i], primary: active, fontSize: 10))
            {
                PlayClick();
                cust.PreviewBgMode = i;
            }
        }

        // Animation cycler + facing toggle
        int ay = bgY + 28;
        if (DrawButton(new Rectangle(x, ay, 28, 24), "<", fontSize: 12))
        {
            PlayClick();
            cust.PreviewAnimIndex = (cust.PreviewAnimIndex + CharacterCustomizerState.PreviewAnims.Length - 1) % CharacterCustomizerState.PreviewAnims.Length;
        }
        int midW = w - 96;
        Raylib.DrawRectangle(x + 32, ay, midW, 24, new Color(12, 15, 22, 245));
        Raylib.DrawRectangleLines(x + 32, ay, midW, 24, PanelBorder);
        int aw = UiText.Measure(anim, 11);
        UiText.Draw(anim, x + 32 + (midW - aw) / 2, ay + 6, 11, AccentGold);
        if (DrawButton(new Rectangle(x + 36 + midW, ay, 28, 24), ">", fontSize: 12))
        {
            PlayClick();
            cust.PreviewAnimIndex = (cust.PreviewAnimIndex + 1) % CharacterCustomizerState.PreviewAnims.Length;
        }
        if (DrawButton(new Rectangle(x + w - 28, ay, 28, 24), cust.PreviewFacing >= 0 ? "→" : "←", fontSize: 12))
        {
            PlayClick();
            cust.PreviewFacing = -cust.PreviewFacing;
        }

        // Saved custom fighters visual carousel + New / Duplicate / Delete
        DrawCustomizerSavedCarousel(cust, x, ay + 34, w, bottomY, existingMods, onDeleteExisting);
    }

    private void DrawCustomizerSavedCarousel(
        CharacterCustomizerState cust,
        int x,
        int y,
        int w,
        int bottomY,
        IReadOnlyList<SavedCustomCharacterMod>? existingMods,
        Action<string>? onDeleteExisting)
    {
        Raylib.DrawLine(x, y, x + w, y, new Color(54, 62, 78, 175));
        int modCount = existingMods?.Count ?? 0;
        UiText.DrawTitle($"SALVOS EM mods/ ({modCount})", x, y + 7, 11, MutedSteel, shadow: false);

        // Action row: + NOVO | DUPLICAR | EXCLUIR
        int btnY = y + 24;
        bool canDelete = cust.EditingModFolder != null && onDeleteExisting != null;
        int gap = 5;
        int b1W = canDelete ? (w - gap * 2) / 3 : (w - gap) / 2;
        int b2W = b1W;
        int b3W = w - b1W - b2W - gap * 2;

        if (DrawButton(new Rectangle(x, btnY, b1W, 24), "+ NOVO", fontSize: 10))
        {
            PlayClick();
            cust.ResetNew(_content.AllocateNextCustomCharacterId());
        }
        if (DrawButton(new Rectangle(x + b1W + gap, btnY, b2W, 24), "DUPLICAR", fontSize: 10))
        {
            PlayClick();
            cust.DuplicateAsNew(_content.AllocateNextCustomCharacterId());
        }
        if (canDelete && DrawButton(new Rectangle(x + b1W + b2W + gap * 2, btnY, b3W, 24), "EXCLUIR", danger: true, fontSize: 10))
        {
            PlayClick(true);
            string delFolder = cust.EditingModFolder!;
            cust.ResetNew(_content.AllocateNextCustomCharacterId());
            onDeleteExisting!(delFolder);
        }

        // Visual mini-portrait carousel
        int carY = btnY + 32;
        int carH = Math.Min(84, Math.Max(66, bottomY - carY - 4));
        if (modCount == 0 || existingMods == null)
        {
            Raylib.DrawRectangle(x, carY, w, carH, new Color(11, 14, 20, 220));
            Raylib.DrawRectangleLines(x, carY, w, carH, new Color(48, 56, 72, 180));
            const string emptyMsg = "Nenhum lutador salvo ainda";
            int ew = UiText.Measure(emptyMsg, 11);
            UiText.Draw(emptyMsg, x + (w - ew) / 2, carY + carH / 2 - 12, 11, MutedSteel);
            const string hintMsg = "Personalize e clique em SALVAR!";
            int hw = UiText.Measure(hintMsg, 10);
            UiText.Draw(hintMsg, x + (w - hw) / 2, carY + carH / 2 + 4, 10, new Color(118, 130, 152, 220));
            return;
        }

        const int visibleSlots = 4;
        bool needsPager = modCount > visibleSlots;
        int arrowW = needsPager ? 20 : 0;
        int maxOffset = Math.Max(0, modCount - visibleSlots);
        cust.SavedCarouselOffset = Math.Clamp(cust.SavedCarouselOffset, 0, maxOffset);

        if (needsPager && DrawButton(new Rectangle(x, carY, arrowW, carH), "<", fontSize: 11))
        {
            PlayClick();
            cust.SavedCarouselOffset = Math.Max(0, cust.SavedCarouselOffset - 1);
        }
        if (needsPager && DrawButton(new Rectangle(x + w - arrowW, carY, arrowW, carH), ">", fontSize: 11))
        {
            PlayClick();
            cust.SavedCarouselOffset = Math.Min(maxOffset, cust.SavedCarouselOffset + 1);
        }

        int stripX = x + (needsPager ? arrowW + 4 : 0);
        int stripW = w - (needsPager ? (arrowW + 4) * 2 : 0);
        int slotGap = 5;
        int tileW = (stripW - slotGap * (visibleSlots - 1)) / visibleSlots;
        int portraitH = Math.Max(42, carH - 20);
        var mpos = Raylib.GetMousePosition();

        int countToDraw = Math.Min(visibleSlots, modCount - cust.SavedCarouselOffset);
        for (int i = 0; i < countToDraw; i++)
        {
            var mod = existingMods[cust.SavedCarouselOffset + i];
            int tx = stripX + i * (tileW + slotGap);
            var tileRect = new Rectangle(tx, carY, tileW, carH);
            bool selected = string.Equals(cust.EditingModFolder, mod.ModFolderName, StringComparison.OrdinalIgnoreCase);
            bool hovered = Raylib.CheckCollisionPointRec(mpos, tileRect);

            Raylib.DrawRectangleRec(tileRect, selected ? new Color(36, 22, 20, 245) : (hovered ? new Color(24, 30, 42, 240) : new Color(13, 17, 24, 235)));
            Raylib.DrawRectangle(tx + 3, carY + 3, tileW - 6, portraitH, new Color(168, 30, 14, 235));
            _renderer?.DrawCharacterPreviewPortrait(
                mod.Character,
                new Rectangle(tx + 3, carY + 3, tileW - 6, portraitH),
                _uiTime,
                "IDLE",
                1,
                1,
                zoom: Math.Min(tileW - 6, portraitH) / 31f);

            string shortName = mod.Character.Name.Length > 8 ? mod.Character.Name[..8] : mod.Character.Name;
            int nw = UiText.Measure(shortName, 9);
            UiText.Draw(shortName, tx + (tileW - nw) / 2, carY + portraitH + 6, 9, selected ? AccentGold : ChalkWhite);
            Raylib.DrawRectangleLinesEx(tileRect, selected ? 2f : 1f, selected ? AccentGold : (hovered ? SteelBright : PanelBorder));

            if (hovered && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                PlayClick();
                cust.LoadFromMod(mod);
            }
        }
    }

    private void DrawCustomizerIdentityColumn(CharacterCustomizerState cust, int x, int topY, int w, int bottomY)
    {
        UiText.DrawTitle("IDENTIDADE & VISUAL", x, topY, 17, ChalkWhite, shadow: false);

        // Editable name box
        int ny = topY + 28;
        UiText.Draw("NOME DO LUTADOR", x, ny, 10, MutedSteel);
        var nameRect = new Rectangle(x, ny + 14, w, 30);
        bool nHov = Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), nameRect);
        if (nHov && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            if (!cust.EditingName) cust.PushUndo();
            cust.EditingName = true;
        }
        else if (Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            cust.EditingName = false;
        }

        if (cust.EditingName)
        {
            string nm = cust.Name;
            HandleTextInput(ref nm, 20);
            if (nm != cust.Name) { cust.Name = nm; cust.MarkDirty(); }
            if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.Escape))
                cust.EditingName = false;
        }

        Raylib.DrawRectangleRec(nameRect, new Color(13, 17, 25, 250));
        Raylib.DrawRectangleLinesEx(nameRect, cust.EditingName ? 1.8f : 1f, cust.EditingName ? AccentGold : (nHov ? SteelBright : PanelBorder));
        UiText.Draw(cust.Name + (cust.EditingName ? "_" : ""), (int)nameRect.X + 9, (int)nameRect.Y + 7, 14, ChalkWhite);

        // Base Body Card
        int by = ny + 54;
        DrawWardrobeCard(
            x, by, w, 44,
            "CORPO BASE",
            BuiltInShortNames[Math.Clamp(cust.BaseCharIndex - 1, 0, 7)],
            AccentGold,
            isCustomized: true,
            onPrev: () => { cust.PushUndo(); cust.BaseCharIndex = cust.BaseCharIndex <= 1 ? 8 : cust.BaseCharIndex - 1; cust.MarkDirty(); },
            onNext: () => { cust.PushUndo(); cust.BaseCharIndex = cust.BaseCharIndex >= 8 ? 1 : cust.BaseCharIndex + 1; cust.MarkDirty(); });

        // Modular Wardrobe Section
        int wy = by + 56;
        UiText.DrawTitle("GUARDA-ROUPA MODULAR", x, wy, 11, MutedSteel, shadow: false);
        wy += 17;

        int availCardsH = Math.Max(205, bottomY - wy - 44);
        int cardH = Math.Clamp((availCardsH - 24) / 5, 36, 44);
        int cardStep = cardH + 6;

        DrawWardrobeCard(x, wy, w, cardH, "CABEÇA", FindOptionLabel(HeadGearOptions, cust.Cosmetics.HeadGear),
            cust.Cosmetics.HeadGear == null ? MutedSteel : AccentCyan, cust.Cosmetics.HeadGear != null,
            () => { cust.PushUndo(); cust.Cosmetics.HeadGear = CycleOption(HeadGearOptions, cust.Cosmetics.HeadGear, -1); cust.MarkDirty(); },
            () => { cust.PushUndo(); cust.Cosmetics.HeadGear = CycleOption(HeadGearOptions, cust.Cosmetics.HeadGear, +1); cust.MarkDirty(); });
        wy += cardStep;

        DrawWardrobeCard(x, wy, w, cardH, "ROSTO", FindOptionLabel(FaceGearOptions, cust.Cosmetics.FaceGear),
            cust.Cosmetics.FaceGear == null ? MutedSteel : AccentCyan, cust.Cosmetics.FaceGear != null,
            () => { cust.PushUndo(); cust.Cosmetics.FaceGear = CycleOption(FaceGearOptions, cust.Cosmetics.FaceGear, -1); cust.MarkDirty(); },
            () => { cust.PushUndo(); cust.Cosmetics.FaceGear = CycleOption(FaceGearOptions, cust.Cosmetics.FaceGear, +1); cust.MarkDirty(); });
        wy += cardStep;

        DrawWardrobeCard(x, wy, w, cardH, "ROUPA / TORSO", FindOptionLabel(TorsoStyleOptions, cust.Cosmetics.TorsoStyle),
            cust.Cosmetics.TorsoStyle == null ? MutedSteel : AccentCyan, cust.Cosmetics.TorsoStyle != null,
            () => { cust.PushUndo(); cust.Cosmetics.TorsoStyle = CycleOption(TorsoStyleOptions, cust.Cosmetics.TorsoStyle, -1); cust.MarkDirty(); },
            () => { cust.PushUndo(); cust.Cosmetics.TorsoStyle = CycleOption(TorsoStyleOptions, cust.Cosmetics.TorsoStyle, +1); cust.MarkDirty(); });
        wy += cardStep;

        DrawWardrobeCard(x, wy, w, cardH, "BRAÇOS", FindOptionLabel(ArmsStyleOptions, cust.Cosmetics.ArmsStyle),
            cust.Cosmetics.ArmsStyle == null ? MutedSteel : AccentCyan, cust.Cosmetics.ArmsStyle != null,
            () => { cust.PushUndo(); cust.Cosmetics.ArmsStyle = CycleOption(ArmsStyleOptions, cust.Cosmetics.ArmsStyle, -1); cust.MarkDirty(); },
            () => { cust.PushUndo(); cust.Cosmetics.ArmsStyle = CycleOption(ArmsStyleOptions, cust.Cosmetics.ArmsStyle, +1); cust.MarkDirty(); });
        wy += cardStep;

        DrawWardrobeCard(x, wy, w, cardH, "MÃOS", FindOptionLabel(HandsStyleOptions, cust.Cosmetics.HandsStyle),
            cust.Cosmetics.HandsStyle == null ? MutedSteel : AccentCyan, cust.Cosmetics.HandsStyle != null,
            () => { cust.PushUndo(); cust.Cosmetics.HandsStyle = CycleOption(HandsStyleOptions, cust.Cosmetics.HandsStyle, -1); cust.MarkDirty(); },
            () => { cust.PushUndo(); cust.Cosmetics.HandsStyle = CycleOption(HandsStyleOptions, cust.Cosmetics.HandsStyle, +1); cust.MarkDirty(); });
        wy += cardStep + 4;

        // Quick actions: ALEATÓRIO & RESETAR PEÇAS
        int halfW = (w - 6) / 2;
        if (DrawButton(new Rectangle(x, wy, halfW, 28), "ALEATÓRIO", fontSize: 11))
        {
            PlayClick();
            cust.PushUndo();
            RandomizeCosmetics(cust.Cosmetics);
            RandomizePalette(cust.Palette);
            cust.MarkDirty();
        }
        if (DrawButton(new Rectangle(x + halfW + 6, wy, halfW, 28), "RESETAR PEÇAS", fontSize: 11))
        {
            PlayClick(true);
            cust.PushUndo();
            cust.Cosmetics = new CharacterCosmeticsDef();
            cust.MarkDirty();
        }
    }

    private void DrawCustomizerColorLabColumn(CharacterCustomizerState cust, int x, int topY, int w, int bottomY)
    {
        UiText.DrawTitle("LABORATÓRIO DE CORES", x, topY, 17, ChalkWhite, shadow: false);
        const string palHint = "Armas e sangue protegidos";
        int hintW = UiText.Measure(palHint, 10);
        UiText.Draw(palHint, x + w - hintW, topY + 4, 10, MutedSteel);

        // 8 presets in 2 crisp rows of 4 buttons
        int pry = topY + 26;
        int cols = 4;
        int gap = 5;
        int pbw = (w - gap * (cols - 1)) / cols;
        for (int i = 0; i < CustomizerPresets.Length; i++)
        {
            int col = i % cols;
            int row = i / cols;
            int bx = x + col * (pbw + gap);
            int by = pry + row * 28;
            if (DrawButton(new Rectangle(bx, by, pbw, 24), CustomizerPresets[i].Label, fontSize: 11))
            {
                PlayClick();
                cust.PushUndo();
                CustomizerPresets[i].Apply(cust);
                cust.MarkDirty();
            }
        }

        // 8 semantic color channel rows
        int sry = pry + 62;
        int pickerH = 128;
        int availRowsH = Math.Max(224, bottomY - sry - pickerH - 12);
        int rowStep = Math.Clamp(availRowsH / CustomizerSlotRows.Length, 28, 36);
        int lblW = 74;
        int autoW = 52;
        int swAreaW = w - lblW - autoW - 12;
        var mpos = Raylib.GetMousePosition();

        cust.SelectedColorSlot = Math.Clamp(cust.SelectedColorSlot, 0, CustomizerSlotRows.Length - 1);

        for (int r = 0; r < CustomizerSlotRows.Length; r++)
        {
            var row = CustomizerSlotRows[r];
            string? curHex = GetPaletteField(cust.Palette, row.Key);
            int swCount = row.Swatches.Length;
            int swGap = 3;
            int swW = Math.Max(14, (swAreaW - (swCount - 1) * swGap) / swCount);
            int swH = Math.Min(22, rowStep - 7);
            int cy = sry + r * rowStep;
            bool isSelectedRow = cust.SelectedColorSlot == r;

            var rowRect = new Rectangle(x, cy - 3, w, swH + 6);
            Color rowBg = isSelectedRow
                ? new Color(28, 34, 48, 225)
                : ((r & 1) == 0 ? new Color(14, 18, 26, 155) : new Color(10, 13, 19, 105));
            Raylib.DrawRectangleRec(rowRect, rowBg);
            if (isSelectedRow)
                Raylib.DrawRectangle(x, cy - 3, 3, swH + 6, AccentGold);

            // Clicking the label selects this channel for the native RGB fine picker
            var labelRect = new Rectangle(x, cy - 3, lblW, swH + 6);
            if (Raylib.CheckCollisionPointRec(mpos, labelRect) && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                PlayClick();
                cust.SelectedColorSlot = r;
            }

            UiText.DrawTitle(row.Label, x + 7, cy + (swH - 10) / 2, 10,
                isSelectedRow ? AccentGold : (curHex != null ? ChalkWhite : MutedSteel), shadow: false);

            int sx = x + lblW;
            for (int c = 0; c < swCount; c++)
            {
                string hx = row.Swatches[c];
                CharacterPaletteRules.TryParseHexColor(hx, out byte cr, out byte cg, out byte cb, out _);
                var rect = new Rectangle(sx, cy, swW, swH);
                bool active = string.Equals(curHex, hx, StringComparison.OrdinalIgnoreCase);
                bool hov = Raylib.CheckCollisionPointRec(mpos, rect);
                Raylib.DrawRectangleRec(rect, new Color(cr, cg, cb, (byte)255));
                Raylib.DrawRectangleLinesEx(rect, active ? 2.2f : (hov ? 1.5f : 1f),
                    active ? AccentGold : (hov ? ChalkWhite : new Color(48, 56, 70, 220)));
                if (hov && Raylib.IsMouseButtonPressed(MouseButton.Left))
                {
                    PlayClick();
                    cust.SelectedColorSlot = r;
                    cust.PushUndo();
                    SetPaletteField(cust.Palette, row.Key, hx);
                    cust.MarkDirty();
                }
                sx += swW + swGap;
            }

            bool isAuto = string.IsNullOrWhiteSpace(curHex);
            if (DrawButton(new Rectangle(x + w - autoW, cy, autoW, swH), isAuto ? "AUTO" : "LIMPAR", fontSize: 9, primary: false))
            {
                PlayClick();
                cust.SelectedColorSlot = r;
                if (!isAuto)
                {
                    cust.PushUndo();
                    SetPaletteField(cust.Palette, row.Key, null);
                    cust.MarkDirty();
                }
            }
        }

        // Native RGB Fine Color Picker for the active semantic channel
        int pickerY = sry + CustomizerSlotRows.Length * rowStep + 10;
        int actualPickerH = Math.Max(112, bottomY - pickerY);
        DrawNativeRgbColorPicker(cust, x, pickerY, w, actualPickerH);
    }

    private void DrawNativeRgbColorPicker(CharacterCustomizerState cust, int x, int y, int w, int h)
    {
        var activeSlot = CustomizerSlotRows[cust.SelectedColorSlot];
        string? curHex = GetPaletteField(cust.Palette, activeSlot.Key);
        byte r = 0, g = 0, b = 0;
        bool hasColor = !string.IsNullOrWhiteSpace(curHex)
                        && CharacterPaletteRules.TryParseHexColor(curHex, out r, out g, out b, out _);
        if (!hasColor)
        {
            CharacterPaletteRules.TryParseHexColor(activeSlot.Swatches[0], out r, out g, out b, out _);
        }

        Raylib.DrawRectangle(x, y, w, h, new Color(12, 16, 24, 235));
        Raylib.DrawRectangle(x, y, w, 2, AccentGold);
        Raylib.DrawRectangleLines(x, y, w, h, new Color(58, 68, 86, 220));

        // Header: Active channel + live swatch + HEX readout
        UiText.DrawTitle($"COR EXATA RGB: {activeSlot.Label}", x + 10, y + 8, 11, AccentGold, shadow: false);

        string hexText = hasColor ? $"#{r:X2}{g:X2}{b:X2}" : "AUTO (BASE)";
        int hexW = UiText.Measure(hexText, 11);
        int swatchW = 28;
        int swatchX = x + w - 10 - swatchW;
        Raylib.DrawRectangle(swatchX, y + 6, swatchW, 18, hasColor ? new Color(r, g, b, (byte)255) : new Color(30, 36, 48, 255));
        Raylib.DrawRectangleLines(swatchX, y + 6, swatchW, 18, ChalkWhite);
        UiText.Draw(hexText, swatchX - hexW - 8, y + 8, 11, hasColor ? ChalkWhite : MutedSteel);

        if (!Raylib.IsMouseButtonDown(MouseButton.Left))
            _draggingRgbChannel = -1;

        int sliderX = x + 10;
        int sliderW = w - 20;
        int startY = y + 32;
        int stepY = Math.Clamp((h - 38) / 3, 24, 30);

        byte nr = DrawRgbChannelSlider(cust, 0, "R", r, new Color(228, 56, 56, 255), sliderX, startY, sliderW, 20);
        byte ng = DrawRgbChannelSlider(cust, 1, "G", g, new Color(46, 204, 113, 255), sliderX, startY + stepY, sliderW, 20);
        byte nb = DrawRgbChannelSlider(cust, 2, "B", b, new Color(56, 152, 248, 255), sliderX, startY + stepY * 2, sliderW, 20);

        if (nr != r || ng != g || nb != b)
        {
            string updatedHex = $"#{nr:X2}{ng:X2}{nb:X2}";
            SetPaletteField(cust.Palette, activeSlot.Key, updatedHex);
            cust.MarkDirty();
        }
    }

    private byte DrawRgbChannelSlider(
        CharacterCustomizerState cust,
        int channelIndex,
        string label,
        byte current,
        Color barColor,
        int x,
        int y,
        int w,
        int h)
    {
        UiText.DrawTitle(label, x, y + 4, 11, barColor, shadow: false);
        int trackX = x + 22;
        int valW = 34;
        int trackW = Math.Max(80, w - 22 - valW - 8);
        int trackY = y + 5;
        int trackH = 10;
        var hitRect = new Rectangle(trackX - 4, y, trackW + 8, h);
        var mpos = Raylib.GetMousePosition();
        bool hov = Raylib.CheckCollisionPointRec(mpos, hitRect);

        if (hov && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            cust.PushUndo();
            _draggingRgbChannel = channelIndex;
        }

        byte result = current;
        if (_draggingRgbChannel == channelIndex && Raylib.IsMouseButtonDown(MouseButton.Left))
        {
            float t = Math.Clamp((mpos.X - trackX) / trackW, 0f, 1f);
            result = (byte)Math.Clamp((int)MathF.Round(t * 255f), 0, 255);
        }

        // Draw track background + active fill + crisp thumb
        Raylib.DrawRectangle(trackX, trackY, trackW, trackH, new Color(22, 26, 36, 255));
        int fillW = (int)MathF.Round((result / 255f) * trackW);
        if (fillW > 0)
            Raylib.DrawRectangle(trackX, trackY, fillW, trackH, barColor);
        Raylib.DrawRectangleLines(trackX, trackY, trackW, trackH, hov || _draggingRgbChannel == channelIndex ? ChalkWhite : PanelBorder);

        int knobX = trackX + fillW - 4;
        Raylib.DrawRectangle(knobX, y + 2, 8, h - 4, ChalkWhite);
        Raylib.DrawRectangleLines(knobX, y + 2, 8, h - 4, new Color(10, 12, 18, 255));

        string valTxt = result.ToString();
        int vw = UiText.Measure(valTxt, 11);
        UiText.Draw(valTxt, x + w - vw, y + 4, 11, ChalkWhite);
        return result;
    }

    private void DrawWardrobeCard(
        int x,
        int y,
        int w,
        int h,
        string category,
        string value,
        Color valueColor,
        bool isCustomized,
        Action onPrev,
        Action onNext)
    {
        Raylib.DrawRectangle(x, y, w, h, isCustomized ? new Color(18, 24, 34, 240) : new Color(13, 17, 24, 220));
        Raylib.DrawRectangle(x, y, 3, h, isCustomized ? valueColor : new Color(56, 64, 80, 180));
        Raylib.DrawRectangleLines(x, y, w, h, isCustomized ? new Color(68, 82, 104, 210) : new Color(46, 54, 68, 180));

        UiText.Draw(category, x + 10, y + 5, 9, MutedSteel);

        int btnW = 24;
        int btnH = Math.Min(22, h - 16);
        int ctrlY = y + h - btnH - 4;
        int valX = x + 10 + btnW + 5;
        int valW = w - 20 - btnW * 2 - 10;

        if (DrawButton(new Rectangle(x + 10, ctrlY, btnW, btnH), "<", fontSize: 11))
        {
            PlayClick();
            onPrev();
        }

        Raylib.DrawRectangle(valX, ctrlY, valW, btnH, new Color(9, 12, 18, 245));
        Raylib.DrawRectangleLines(valX, ctrlY, valW, btnH, PanelBorder);
        int vw = UiText.Measure(value, 11);
        UiText.Draw(value, valX + (valW - vw) / 2, ctrlY + (btnH - 11) / 2, 11, valueColor);

        if (DrawButton(new Rectangle(x + w - 10 - btnW, ctrlY, btnW, btnH), ">", fontSize: 11))
        {
            PlayClick();
            onNext();
        }
    }

    private static void DrawPreviewBackdropFrame(int boxX, int boxY, int boxSize, int bgMode)
    {
        int chf = 5;
        Color mainCol;
        Color floorCol;
        Color borderCol;
        switch (bgMode)
        {
            case 1: // Dark Noir
                mainCol = new Color(20, 25, 36, 255);
                floorCol = new Color(11, 14, 20, 255);
                borderCol = new Color(92, 112, 142, 255);
                break;
            case 2: // Light Studio
                mainCol = new Color(206, 214, 224, 255);
                floorCol = new Color(148, 160, 176, 255);
                borderCol = ChalkWhite;
                break;
            default: // Classic 2011 Vermilion
                mainCol = new Color(216, 36, 16, 255);
                floorCol = new Color(132, 22, 10, 255);
                borderCol = ChalkWhite;
                break;
        }

        Raylib.DrawRectangle(boxX - 2, boxY - 2, boxSize + 4, boxSize + 4, new Color(5, 6, 9, 255));
        Raylib.DrawRectangle(boxX + chf, boxY, boxSize - chf * 2, boxSize, mainCol);
        Raylib.DrawRectangle(boxX, boxY + chf, boxSize, boxSize - chf * 2, mainCol);
        Raylib.DrawRectangle(boxX + 2, boxY + boxSize - 34, boxSize - 4, 32, floorCol);
        Raylib.DrawRectangleLines(boxX, boxY, boxSize, boxSize, borderCol);
    }

    private static string FindOptionLabel((string? Value, string Label)[] options, string? current)
    {
        for (int i = 0; i < options.Length; i++)
            if (string.Equals(options[i].Value, current, StringComparison.OrdinalIgnoreCase))
                return options[i].Label;
        return options[0].Label;
    }

    private static string? CycleOption((string? Value, string Label)[] options, string? current, int delta)
    {
        int idx = 0;
        for (int i = 0; i < options.Length; i++)
        {
            if (string.Equals(options[i].Value, current, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }
        return options[(idx + delta % options.Length + options.Length) % options.Length].Value;
    }

    private static void RandomizeCosmetics(CharacterCosmeticsDef c)
    {
        var rng = Random.Shared;
        c.HeadGear = HeadGearOptions[rng.Next(HeadGearOptions.Length)].Value;
        c.FaceGear = FaceGearOptions[rng.Next(FaceGearOptions.Length)].Value;
        c.TorsoStyle = TorsoStyleOptions[rng.Next(TorsoStyleOptions.Length)].Value;
        c.ArmsStyle = ArmsStyleOptions[rng.Next(ArmsStyleOptions.Length)].Value;
        c.HandsStyle = HandsStyleOptions[rng.Next(HandsStyleOptions.Length)].Value;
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
