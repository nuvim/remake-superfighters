# Mods — Superfighters C# Remake

Place each mod in its own subfolder here (e.g., `mods/my-mod/`).
Files inside `mods/` override or extend the base data loaded from `content/base/`.

```text
mods/
└── my-mod/
    ├── mod.json
    ├── weapons/
    ├── maps/
    ├── characters/
    ├── sprites/
    │   ├── characters/
    │   │   └── boris/
    │   │       ├── IDLE/
    │   │       │   ├── anim.json   (optional anchor/pivot, scale, sockets)
    │   │       │   ├── 1.png
    │   │       │   └── 2.png
    │   │       └── LEDGE_GRAB/     (example future v2.0 animation folder)
    │   ├── weapons/
    │   │   └── pistol/
    │   │       └── 1.png           (auto-receives the 1px visibility outline)
    │   └── objects/
    │       └── crate/
    │           └── 1.png
    └── sounds/
```

## Hybrid Sprite Resolution (3-Tier Priority)

Artists and modders do **not** have to edit full `600×400` atlas sheets. You can override even a single animation frame:

1. `mods/<your-mod>/sprites/characters/<name>/<ANIM>/<frame>.png` (highest priority)
2. `assets/custom/characters/<name>/<ANIM>/<frame>.png`
3. Original `600×400` GPU base atlases (fast fallback)

At match preload time, any loose PNG overrides are automatically packed into compact GPU atlas pages (with 1px padding to prevent bleeding) so runtime rendering stays at full speed.

### Export a Local Readable Sprite Kit (`.png` or Semantic `.svg`)
If you have local `assets/` configured, run:
```powershell
.\run.ps1 -- --export-sprites --out sprite_kit
.\run.ps1 -- --export-sprites --format svg --out sprite_kit_svg
```
- `--format png` (default) slices all animations (`characters/`, `weapons/`, `objects/`) plus `anim.json` anchors.
- `--format svg` exports the **77 canonical unique poses × 8 fighters (`616` `.svg` files)** grouped into recolorable semantic layers (`<g data-slot="skin|hair|shades|torso|sleeves|gloves|detail|outline">`).

### Zero-PNG Custom Characters (`Id: 9..255`) & Character Studio (`--studio`)
Launch the built-in offline web editor directly from the exe (or click **`CRIAR LUTADOR` → `ABRIR STUDIO .SVG`** in the main menu):
```powershell
.\Superfighters.exe --studio
```
Custom fighters live in `mods/char_<slug>/` with **zero `.png` files** (safe to share without copyrighted assets!):
- `characters/<slug>.json`: sets `Id` (`9..255`), `BaseCharacter` (default `"player_johnny"`), optional per-pose/per-animation `PoseBases` (e.g. `"pose_02": "player_boris"`, `"PUNCH_01": "player_boris"`, `"pose_05": "none"`), and optional 8-slot `Palette` (`Skin`, `Hair`, `Shades`, `Torso`, `Sleeves`, `Gloves`, `Detail`, `Outline`).
- `sprites/characters/<spriteKey>/poses/pose_01.svg` (optional delta overlays rasterized directly to GPU in RAM — supports `data-mode="overlay|replace"`, `data-base="boris"`, `data-slot="..."`, and `data-slot="eraser"` to carve out base pixels!).
- You can also drop `<ANIM>/<frame>.svg` files alongside `.png` files inside `sprites/characters/<name>/<ANIM>/`!

### Optional `anim.json` Schema
```json
{
  "AnchorX": 0.5,
  "AnchorY": 1.0,
  "NormalizedAnchor": true,
  "Scale": 1.0,
  "Fps": 24,
  "Loop": true
}
```

### Multiplayer Hash
`ModLoader` normalizes BOM and `CRLF -> LF` and hashes mod `.json` and `.svg` sprite files when computing the SHA-256 `ContentHash` to keep multiplayer compatibility consistent, and safely skips malformed `mod.json` manifests with a warning log.
