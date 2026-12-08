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

### Export a Local Readable Sprite Kit (Templates)
If you have local `assets/` configured, run:
```powershell
.\run.ps1 -- --export-sprites --out sprite_kit
```
This exports cleanly sliced, human-readable folders (`characters/`, `weapons/`, `objects/`) plus `anim.json` feet anchors into `/sprite_kit/` (gitignored — never commit original copyrighted sprites).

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
`ModLoader` normalizes BOM and `CRLF -> LF` when computing the SHA-256 `ContentHash` to keep multiplayer compatibility consistent, and safely skips malformed `mod.json` manifests with a warning log.
