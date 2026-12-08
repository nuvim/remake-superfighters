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
    └── sounds/
```

`ModLoader` normalizes BOM and `CRLF -> LF` when computing the SHA-256 `ContentHash` to keep multiplayer compatibility consistent, and safely skips malformed `mod.json` manifests with a warning log.
