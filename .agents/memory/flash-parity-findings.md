---
type: reference
created: 2026-12-01
updated: 2026-12-01
---

# Flash Ground-Truth & Live Telemetry Findings (v0.1.5)

Distilled from AS3 decompiled sources (`decompiled/scripts/`), `tools/extract/swf.xml`, user gameplay screenshots, and the live 3-minute Flash capture (`logs/flash_capture_20261201_155432.jsonl`: 8,761 records, 4,610 human ticks across 3 live matches including 42.7s on `Storage`, 11 dives, 33 rolls, 61 shots, 13 explosions, 628 item damage hits, 203 destructions, 2,999 effects).

## 1. Character Sprites & Visual Offset Bugs (Screenshots 1 & 2)
- **AIM_* double arms:** `swf.xml` (`spriteId="649"` frames 26/30) places TWO layers per aim pose: `depth=1 ANIM` (armless torso, e.g. `characterId=581`) + `depth=3 ANIM_WPN` (arm+gun with exact shoulder pivot `(-3,-12)` / `(-4,-12)`). `build-sprite-db.mjs` previously dropped depth 1, causing fallback to `IDLE` (with hanging arms). Fix: export `layers[]` + exact Flash registration pivot `(-minFx, -minFy)`.
- **Barrel overlap visual bug (`COVER`):** Live Flash ground clearance is `|dx| >= 13.40 px` (`barrel_01`, `10.5x14.5`) and `11.80-11.90 px` (`crate_01` cover, `15.5x15.5`). In `sprite_database.json`, Johnny's `COVER` (`child=533`) had inverted `subOffset=(+8.5, -16)` (vs `IDLE=(-10,-20)`), shifting the visual sprite ~14 px into the barrel when facing left! Must fix bounding-box sign handling for negative `scaleX` and nested `HELPMC` sprites across all 8 characters.
- **Weapon `[ ]` pickup reticle:** Flash toggles `indicator.gotoAndStop(1)` (hidden) vs `2` (`[ ]` visible only when player is in grab range with occupied slot). Ground weapons must render clean by default and show `[ ]` conditionally.

## 2. Exact Dive & Control Mechanics
- **Classic Flash controls (`Options.as`):** P1 = Arrows (`UP=Jump`, `DOWN=Kneel/Roll/Dive`), `N=Melee`, `M=Fire/Aim`, `,=Throw`, `.=Powerup`; P2 = `WASD` + `1/2/3/4`. Auto-pickup on empty slot; `DOWN + Melee` swaps occupied slot (`Player.as:7255-7265`). Sprint triggers via double-tap Left/Right (`_sprintActivationDuration = 3` ticks @ 24 Hz) or optional sprint key. Client needs 60 Hz → 24 Hz edge-latching so quick taps are never dropped.
- **Dive kinematics (11 live Flash dives):** Triggers from `SPRINT + DOWN + Dir` with `vel=(±3.50, -3.00)`, instant `-6 px` Y lift, `-12` energy. **`HELPMC` starts tilted upward at `-14.31°`** (frame 1 reads `-12.81°`, adding `+1.5°/tick` each tick until landing!). Landing from `DIVE` always transitions directly into `ROLL` (`-5` energy, `2.0 px/tick`).

## 3. Exact Item Durabilities & 2-Stage Explosive Barrel Chain
- `barrel_01` (`BARREL_EXPLOSIVE`): `HP=50`, `IMPACT=0.0x`, `FIRE=0.7x`, `BULLET=100.0x`, `EXPLOSION=100.0x`, `FireLifeSpan=6`. On HP<=0 (`BodyDataExplosiveBarrel`), switches to frame 2 alert, explodes 1 tick later, and spawns burning `barrel_03` (`BARREL_WRECK`), which explodes a **second time** (~24 ticks later) into `barrel_debris_01..03`.
- `barrel_02` (`BARREL`): `Indestructible=true` (`0.0x` all damage).
- `crate_01` (`CRATE`): `BULLET=0.8x`, `EXPLOSION=2.0x`, `IMPACT=1.0x`.
- `lamp_1` / `hanging_lamp`: `BULLET=10.0x` (1-shot break with glass shards + electric sparks + `LAMP_1_B` / `HANGING_LAMP_B`).
- `gascan`: `DrawHitBox=false`, `HP=50`, `Res=(0, 0.7, 100, 100)`, `FireLifeSpan=6`.
- `wpn_grenade_thrown`: `EXPLOSION=10.0x`, `IMPACT=0.0x`.

## 4. Original Flash Effects & Client Performance
- Replace procedural Raylib circles/lines with extracted Flash PNGs (`decompiled/assets/sprites/`): `EXPLOSION_CENTRUM` (1 center + 6 radial `DefineSprite_998_explosion_circle` at 60° intervals, r=12..19px), `fire_01..03` / `fire_big` / `fire_01_flamethrower`, `muzzle_flash_*`, `smoke_weapon_muzzle`, `blood_1..3`, `bullet_impact`, `hit_metal_*`, `electric_1..3`, `empty_shell_*`, `spark`, `trace_sword/axe/machete_*`, `pickup_sign`.
- C# v0.1 user session (`logs/session_20261201_142939_541.jsonl`, 7 min play): 0 errors, 0 missing assets, 0 watchdog anomalies, but 102 `client/frame_spike` warnings (35–100 ms on Intel HD 620) caused by lazy texture loads mid-match → preload character/weapon/effect sprites on match start.

## 5. v0.1.5 Implementation & Verification Summary (Completed on `feat/v015-flash-parity`)
- **Phase A:** `tools/oracle/make_telemetry_swf.py`, `record_flash_session.ps1`, `parse_flash_capture.py`; C# `TelemetryLogger` `session_start` + `AutoFlush` + `ProcessExit`.
- **Phase B:** `InputEdgeLatch` (60Hz→24Hz + 240 ms double-tap Sprint), `ClassicFlash` default preset + `ModernWasd` toggle in `MenuSystem` (`keybindings.json` schema v2), auto-pickup empty slots + `DOWN+Melee` swap + `_dropPickupCooldownTicks=12`, `DIVE` `-14.31°` init (`-12.81°` frame 1, `+1.5°/tick`) → `ROLL` landing.
- **Phase C:** Fixed `FlashContentExtractor` 7-arg `BodyData` regex (all 80 premade objects regenerated), wired 1:1 Box2D `IB2ContactListener.OnContactAdded` (`relSpeed >= 2.0` impact damage + glass shatter), 2-stage `BARREL_EXPLOSIVE` → burning `BARREL_WRECK` (`ObjectTimer=6`, sleeping resistance switch) → `BARREL_DEBRIS_01..03`, `GASCAN` fireburst-only (`DrawHitBox=false`), `LAMP_1`/`HANGING_LAMP` wrecks + sparks/shards, real premade pixel-art debris.
- **Phase D:** Rewrote `tools/extract/build-sprite-db.mjs` with full SWF display-list & recursive transformed bounds (`COVER` fixed from `+8.5` → `-6.5` across all 8 fighters, all 10 `AIM_*` weapon poses preserve `depth=1 ANIM` + `depth=3 ANIM_WPN` with exact Flash pivot, `HELPMC` inner sprite linked for unrotated `DIVE`/`FALL_F`/`FALL_B`). Ground weapon textures strip frame-2 indicator mask in-memory and render `[ ]` conditionally via `IndicationWeaponBodyId`.
- **Phase E:** Created `content/base/effects/effects.json` + `EffectDef` loader in `Superfighters.Content`; replaced procedural circles/rects with original Flash PNG animations (`EXPLOSION_CENTRUM` 1+6 radial `explosion_circle`, `fire_01..03`/`fire_01_flamethrower`, `bazooka_rocket`, muzzle flashes + smoke, blood, hit metal, electric sparks, shells, sword/axe/machete traces, `pickup_sign` 15f) + upfront `PreloadMatchAssets` (**2,882 textures preloaded**, 0 missing).
- **Phase X:** `tests/Superfighters.Tests/Fixtures/flash_capture_golden.json` + `FlashParityCaptureTests.cs` (**52/52 Release tests passing**), 4 visual audit screenshots verified (`--visual-audit`), `scripts/verify-v01.ps1 -Version v0.1.5` passing, portable build in `publish/Superfighters-v0.1.5-win-x64/`.

## 6. v0.1.6 Telemetry + Video Lab v2 & Bot Arena Discoveries (Branch `feat/v016-telemetry-video-v2`)
- **Flash Auto-Video + Telemetry v2 (`tools/oracle/record_flash_session.ps1`):** Win32 `PrintWindow(PW_RENDERFULLCONTENT)` via `tools/oracle/capture_window.py` captures crisp Ruffle DX12 pixels (menus + gameplay + green `T:<tick>` HUD watermark) even behind other windows; `make_telemetry_swf.py` patches 10 AS3 classes with all-player `PLR2`, `SYNC` (`getTimer()`), `F9` bookmark, `F7`/flag `-BotArena` passive rematch, and live weapon socket logging (verified live `PISTOL`: `ANIM_WPN=[-3,-12], FIRE_CENTER=[8.05,-3.5], AIM_POSITION=[12.5,-3.5]`).
- **Remake Auto-Video + Frame-Phase Profiler (`scripts/record-remake.ps1` + `ClientVideoRecorder.cs`):** Raylib's legacy WGL OpenGL client area captures white under Win32 `PrintWindow`, so built-in `ClientVideoRecorder` pipes native OpenGL framebuffer frames (`ArrayPool<byte>` zero-GC + background FFmpeg pipe) directly into `video.mp4` (pixel-perfect menus + `T:<tick>` HUD watermark).
- **Frame-Spike Root Cause Confirmed by Profiler:** On Intel HD 620, 100% of the 573+ `frame_spike` warnings come from `presentMs` (`Raylib.EndDrawing()`, avg 32.35ms) caused by enabling BOTH `ConfigFlags.VSyncHint` and `Raylib.SetTargetFPS(60)` simultaneously.
- **Large-Scale Headless Bot Arena (`scripts/run-bot-arena.ps1` / `Superfighters.Tools --bot-arena`):** 50 matches × 6 bots = 24,878 ticks (17.3 min gameplay) ran in 19.79s (bit-exact determinism PASS, 0 crashes, 2,175 shots, 52 explosions) and auto-caught **2 `TUNNELING_TELEPORT` + 12 `STAIR_JITTER`** with 6 deterministic `.sfrep` repros saved in `logs/bot_arena/` for Phase 4.
