# Superfighters Remake (`v1.0.0`)

An independent **C# (.NET 8 + Raylib-cs + LiteNetLib)** 1:1 remake inspired by the classic **Superfighters (Flash, 2011)** — featuring **all 8/8 classic Flash arenas (`Storage`, `Rooftops`, `PoliceStation`, `Backstreets`, `Hazardous`, `TestingFloor`, `Survival01`, `Tutorial`) + `RANDOM`**, **all 5 classic game modes (`VS Mode`, `Stage Mode 12/12`, `Survival Mode 1–2P Co-op`, `Interactive 15-Lesson Tutorial`, `Sandbox`)**, **unified `savegame.json` with Records & 8 Achievements**, **18/18 classic weapons & items**, **symmetric 1:1 Flash HP regeneration & combat mechanics**, **native `SFD Pro` gamepad controls (`L2/LT` Aim, `R2/RT` Fire, `RB/R1` Dive, `Y/△` Direct Pickup, Auto-Sprint)**, **reformulated 100% native Character Creator (3-zone Noir UI, modular cosmetics, 8-channel RGB fine picker, visual saved-fighters carousel, `Ctrl+Z` undo, zero browser required)**, **2–8 player multiplayer** (LAN, Radmin VPN, direct IP/hostname, and dedicated headless server), **up to 4-player local couch multiplayer**, **zero-alloc hot-path optimizations**, **silent `WinExe` desktop launch**, **Windows Installer (`Superfighters-v1.0.0-Setup-win-x64.exe`) + Portable ZIP (`Superfighters-v1.0.0-win-x64.zip`)**, deterministic **24 Hz Box2D 2.0** physics with interpolated **60–144 FPS** rendering, and automatic session telemetry.

> **AI Assistance Disclosure:** This project is developed with the assistance of **Artificial Intelligence** (architecture, code authoring/refactoring, automated tests, performance optimization, and telemetry analysis) under human direction, curation, and playtesting. No AI tool configurations, prompts, or internal agent planning files are committed to this repository.

> **Assets & Copyright Notice:** *Superfighters* is an original work by **MythoLogic Interactive**. This repository contains **only the remake source code, JSON data definitions, automated tests, installer scripts, and build scripts** — **no `.swf` files, decompiled scripts, original sprites, or audio files** are included here.

---

## Permanent Versioning Policy

- **`0.x.y`** — Active parity development releases (`v0.5.0` → `v0.7.0`).
- **`1.0.0` (Current)** — Definitive 1:1 Flash parity release with **all 8/8 original maps**, all 18 weapons/items, all 5 game modes (`VS`, `Stage 12/12`, `Survival`, `Tutorial`, `Sandbox`), unified savegame/records, performance optimizations, clean modular architecture, and Windows Installer + Portable packaging.
- **`1.1.0+`** — Guided customization audit & 2-Layer Mannequin/Accessory Studio.
- **`2.0.0+`** — Modern expansions beyond the original game (*Superfighters Deluxe*-inspired mechanics such as ledge grab, weapon throwing, persistent dropped items, new weapons/maps — foundational schemas already built in and disabled by default under `ClassicFlash`).
- **`2.5.0+`** — Portable handheld & mobile targets (R36S/R35S Linux ARM64 & Android).

---

## Playable Maps (`8/8` Complete Flash Roster + `RANDOM`)

1. **`storage`** — Classic warehouse with vertical elevator (`LIFT_01`), hanging crates, glass partition, office furniture variants, and portals.
2. **`rooftops`** — Twin midnight rooftops (`#000080` sky, drifting night clouds + city skyline), 4 breakable glass skylights + 2 windows, vertical `LIFT_SMALL_01`, 3 industrial fans, ladder, stair, 4 portals, and 3 furniture layouts.
3. **`policestation`** — Courtyard & multi-story station with spinning `WINDMILL_PROPELLER` revolute prop, steel bollard (`GroundCircle`), `LIFT_SMALL_01`, 4 scaled industrial fans, permanent cover, `CLOUD` stairwell, ladder, and portals.
4. **`backstreets`** — Night alley with twin ramps, stairwell, 2 ladders, `CLOUD` walkways, 3 industrial fans, glass windows, and portals.
5. **`hazardous`** — Toxic chemical plant with instant-kill bubbling acid pit (`#80FF40` tank + `levels_front` immersion strip), 3 pouring acid streams, 2 horizontal elevators + 1 vertical lift, 3 hanging crates with dynamic `PathGrid` invalidation, 4 portals, 4 fans, 2 glass walls, 6 randomized prop layouts, and 52-node `PathGrid`.
6. **`testingfloor`** — Multi-tiered laboratory with 2 interactive `BUTTON_01` wall switches (`btn_left` / `btn_right`) activated by Melee to shatter overhead trapdoors (`hatch_left` / `hatch_right`) and drop 10 hidden explosive barrels & crates from behind `levels_front` ceiling masks, 4 industrial fans, 7 hanging lamps, and 69-node `PathGrid`.
7. **`survival01`** — Dedicated **Survival Mode** arena (`images/2547.png`) with twin ceiling enemy drop chutes, dual interactive `BUTTON_01` hatch traps, bottom warp portals, 4 industrial fans, 7 hanging lamps, `levels_front` trap/pit masks, and 37-node `PathGrid`.
8. **`tutorial`** — Dedicated **Interactive Tutorial** dojo (`images/2516.png`) driving all 15 official lessons with destructible `TUTORIAL_TARGET` / `TUTORIAL_TARGET_R` targets, auto-respawning cover crate, and auto-revive.
- **`random`** — Deterministically selects a combat arena at match start (excludes `tutorial`).

---

## Repository Structure

| Path | Responsibility |
|---|---|
| `src/Superfighters.Physics` | Deterministic C# Box2D 2.0 engine (including zero-alloc `QueryAABB`) and `HitMask2D` (box, polygon, and circle layers; zero graphics dependencies) |
| `src/Superfighters.Content` | JSON data loading (`content/base/`), `mods/` loader with SHA-256 content hashing, `UserDataPathResolver` (Portable vs `%LOCALAPPDATA%\SuperfightersRemake`), extensible `MapDef` & `LooseAnimationDef` |
| `src/Superfighters.Core` | 24 Hz simulation (modular `Player.Combat.{Melee,Ranged,Items,Damage}`, 18 weapons/items, fire, explosions, `SurvivalModeController`, `TutorialModeController`, `SaveGameManager`, Flash 1:1 `PathGrid` + modular `CombatBotDriver` AI, `GamepadMath`, `SnapshotSerializer`, replay, telemetry) |
| `src/Superfighters.Net` | UDP protocol `v4` over LiteNetLib (keyframe-relative delta snapshots with zero-copy buffer slices, LAN discovery `7778`), `HostServer`, and `GameClient` |
| `src/Superfighters.Server` | Headless dedicated server (`Superfighters.Server.exe`) |
| `src/Superfighters.Client` | Raylib-cs desktop client (modular `App/{GameHost,ClientPaths,TelemetrySessionHelper}`, `Rendering/FlashSpriteRenderer.{World,Characters,Effects}`, `UI/MenuSystem.{LocalSetup,Multiplayer,Records,Controls,Customizer}`, 600×400 GPU character atlases + hybrid `LooseSpriteAtlas`, 1–4P local / 2–8P online, gamepad/XInput rumble, audio, `F3` PathGrid & `F9` bug marker) |
| `src/Superfighters.Tools` | Headless C# utilities (`BotArena` multi-core benchmark/soak runner) |
| `content/base/` | JSON metadata for all 8 maps (`storage`, `rooftops`, `policestation`, `backstreets`, `hazardous`, `testingfloor`, `survival01`, `tutorial`), weapons, characters, materials, premade objects, effects, brand, and sounds |
| `installer/` | Inno Setup 6 Windows Installer script (`installer/Superfighters.iss`) |
| `tests/` | `xUnit` suite (physics, determinism across all 8/8 maps, combat, fire balance, playtest regression fixes, Survival mode, 15-lesson Tutorial, SaveGame/achievements, portable/installed path resolution, gamepad math & SFD Pro, sprite packer, custom characters, modular cosmetics & SVG rasterizer, per-bot AI difficulty, 12-stage campaign, 1,000-tick 4P perf/GC allocation gate, bot AI, soak, and real UDP multiplayer) |
| `scripts/` | PowerShell verification/publish (`verify-v01.ps1`), recording, and bot arena scripts |
| `mods/` | Community mods directory (JSON overrides & loose sprite folders — see [`mods/README.md`](mods/README.md)) |

---

## Requirements & Local Assets

- **.NET 8.0 SDK** (`x64`) — Windows 10/11 (headless tests and the dedicated server also build/run without graphics).
- **Running tests and the dedicated server:** no external sprite/audio assets are required:
  ```powershell
  dotnet build Superfighters.sln -c Release
  dotnet test tests/Superfighters.Tests/Superfighters.Tests.csproj -c Release --no-build
  ```
- **Running the desktop client (`Superfighters.Client`):** provide your own local `assets/` folder (containing `images/`, `sprites/`, and `sounds/` extracted from your copy of the original Flash game) either in the repository root or next to `Superfighters.exe`. `/assets/` is gitignored so original assets are never pushed to Git.

---

## How to Run & Package

### Run directly from source
```powershell
.\run.ps1
```

### Build & verify Portable ZIP + optional Windows Installer
```powershell
.\scripts\verify-v01.ps1
```
Runs all **6 verification gates** (architecture separation, 0-warning Release build, full xUnit test + perf/GC suite, graphical `--smoke-test`, local asset integrity, external portable `--smoke-test` from `$env:TEMP`), packages **`publish\Superfighters-v1.0.0-win-x64.zip`** (`< 40 MB`, `WinExe` with `portable.flag`), and automatically compiles **`Superfighters-v1.0.0-Setup-win-x64.exe`** whenever Inno Setup 6 (`ISCC.exe`) is installed.

- **Portable mode (`portable.flag` present):** saves `keybindings.json`, `savegame.json`, `mods/`, `logs/`, and `telemetria_ultima_sessao.txt` right next to `Superfighters.exe`.
- **Installed mode (Inno Setup / read-only `Program Files`):** automatically stores user data under `%LOCALAPPDATA%\SuperfightersRemake\` so upgrades and uninstalls never erase progress.

---

## What's New in `v1.0.0`

- **Final `v1.0.0` Polish:**
  - **Reformulated 100% Native Character Creator:** Clean 3-zone Noir Arcade UI right inside `Superfighters.exe` (no browser tab required) featuring an enlarged animated preview (`IDLE`–`DIVE`), 3 preview backdrops (`Classic` / `Dark` / `Light`), visual saved-fighters mini-portrait carousel (`+ New` / `Duplicate` / `Delete`), modular wardrobe cards (`Head`, `Face`, `Torso`, `Arms`, `Hands`), 8 curated presets (`Original`, `Cyber`, `SWAT`, `Hitman`, `Aviador`, `Palhaço`, `Tático`, `Aleatório`), native RGB fine color sliders across all 8 semantic channels, and `Ctrl+Z` undo stack.
  - **Smart Bot Glass Breaking:** Bots detect 3px-thick vertical glass windows (`SOLID_GLASS_01`) and horizontal skylights across all PathGrid bind types (`Road`, `Jump`, `SprintJump`, `Dive`, `Roll`, `Ladder`, and elevator approach) and shatter them cleanly with Melee/Kick to reach enemies, weapons, and lifts.
  - **Authentic 1:1 Flash World Bars (`PlayerBars.as`):** Replaced the oversized permanent overhead bar with Flash's sleek translucent (`alpha = 0.5`), zoom-compensated `20×2` bars positioned **below the fighter's feet** — the HP bar appears briefly on damage/healing (hidden at steady full HP) and the white Stamina bar appears right underneath whenever sprinting/recovering (`SprintEnergy < 100`).
  - **1:1 Compound `COMFY_CHAIR` Physics:** Added the original Flash flat bottom box (`14×9 px` @ `y = +3.5 px`) welded onto `COMFY_CHAIR`'s circle shape so office armchairs rest upright instead of rolling endlessly across floors.

- **All `v0.7.0` Playtest Fixes:**
  - Strict **Countdown input lock** (`3... 2... 1... FIGHT!`) blocking both human and bot movement/combat until fight start.
  - Eliminated the critical **`_cancelAimingAsap` weapon lockout** when interrupted mid-aim/AFS by knockdown or stagger.
  - **Collectable disarms:** punching/disarming a fighter drops their loaded firearm preserving remaining ammo (12-tick pickup cooldown); only empty guns toss as scrap.
  - **Crate physics & cover polish:** restored Flash `0.8×` velocity clamp on dynamic body impacts, `IsImmune` stunlock guard, `Roll`/`Sprint` escape out of `TakingCover`, smart bot crate jumping instead of kick spam, symmetric 3s HP regeneration (`72` ticks, `+2.4 HP/s`) for players and bots, and Flash-accurate `PoliceStation` fan scaling.
- **Map 7/8 (`Survival01`) & Survival Mode (`1–2P` Co-op):** Infinite 2-bot waves with all 30+ official Flash loadout tiers, Easy/Normal/Hard wave scaling, corpse despawn cleanup, `MM:SS:CC` survival timer, live `DamageBonus` & `TotalScore`, and **Bronze / Silver / Gold Survivor** medals (Waves 4 / 6 / 8).
- **Map 8/8 (`Tutorial`) & 15 Interactive Lessons:** Full guided training mode covering movement, jump/crouch, roll, sprint, dive, melee vs paused bot, pistol/rifle/grenade target drills, auto-respawning cover crate, slowmo powerup, auto-revive on KO, and dynamic HUD prompts reflecting your actual remapped keyboard keys or `SFD Pro` gamepad glyphs.
- **Unified `savegame.json`, Records & 8 Achievements:** Auto-migrates legacy `stage_progress.json`, tracks Survival Solo & Co-op bests, Stage Mode `12/12` stars, Tutorial completion, cumulative matches/kills, and 8 unlockable achievements in the new **`RECORDES`** screen alongside the complete 9-item `v1.0` Noir Arcade Main Menu.
- **Performance Optimizations & Clean Code Modularization:** Zero-allocation simulation hot paths (`QueryAABB`, `CalculateLaserInto`, `EnemiesInMeleeRange`, per-player socket cache), 3× lighter telemetry sampling, zero-copy `SnapshotSerializer` network buffers, `O(1)` sprite key lookup, bounded `UiText.Measure` cache, and clean modularization of the 6 largest files (`Program.cs`, `Player.Combat`, `FlashSpriteRenderer`, `CombatBotDriver`, `MapRuntime`, `MenuSystem`).

---

## Multiplayer (LAN / Radmin VPN / Direct IP / Dedicated Server)

Supports **2 to 8 fighters** (humans + server-driven `PathGrid` AI bots with 4 difficulty tiers: `Easy`, `Normal`, `Hard`, `Insane`), **4 teams + Solo (FFA)**, **automatic late-join spectator mode**, clean disconnects, and an `ESC`/`Start` pause menu that does not freeze the room.

> **Protocol `v4`:** Vanilla clients remain wire-compatible across **`v0.6.0`–`v1.0.0`**. Custom `.svg`/character mods update the SHA-256 `ContentHash` automatically so rooms stay in sync.

1. **Radmin VPN or LAN:** Connect all players to the same local network or Radmin VPN room.
2. **Host:** Launch `Superfighters.exe` → **`MULTIPLAYER`** → **`[+] CRIAR SALA (HOST)`**, configure map, rounds, bots, and click **`COPIAR IP`** (prioritizes `[RADMIN] 26.x.x.x:7777` or `[LAN]`).
3. **Clients (Friends):** Launch `Superfighters.exe` → **`MULTIPLAYER`**, click the auto-discovered room (UDP broadcast on port `7778`), or enter `IP:Port` in **Direct Connect**.

### Optional Headless Dedicated Server
```powershell
.\Superfighters.Server.exe --port 7777 --map random --rounds 5 --bots 2 --bot-difficulty hard --name "Friends Room"
```

---

## Controls & Gamepad Support (Up to 4 Local Players)

Default keyboard layout is **Classic Flash** (switchable to **Modern WASD** or fully remapped per-action for **Player 1 and Player 2** under **`CONFIGURAÇÕES`**).

| Action | Player 1 (and Online) | Player 2 (Local) | `SFD Pro` Gamepad (Default) |
|---|---|---|---|
| Move | `←` / `→` | `A` / `D` | Left Stick / D-Pad |
| Jump / Ladder / Walljump | `↑` | `W` | `A` / `×` |
| Crouch / Roll | `↓` (`2× ↓` drop cloud) | `S` | `B` / `○` |
| Dive | Sprint + `↓` | Sprint + `S` | **`RB` / `R1`** (1-tap) |
| Sprint | Double-tap `←`/`→` or `RShift` | Double-tap `A`/`D` or `LShift` | **Auto-Sprint** (>85% stick) |
| Melee / Kick / Deflect | `N` | `1` | `X` / `□` |
| Pick Up / Swap Item | Auto or `↓ + N` | Auto or `S + 1` | **`Y` / `△`** |
| Aim / Fire | `M` | `2` | **`LT/L2`** Aim + **`RT/R2`** Fire |
| Throw Grenade / Molotov | `,` | `3` | `LB` / `L1` |
| Use Powerup (Slowmo / Heal) | `.` | `4` | `R3` / `D-Up` |

---

## Telemetry & Debug Shortcuts

On exit (or crash), the client writes a self-contained `.txt` telemetry report to **`telemetria_ultima_sessao.txt`** and a timestamped copy under **`logs/telemetria_<player>_<timestamp>.txt`**.

- **`ESC` / `Start`**: Pause drawer (volume/mute, fullscreen, control preset, dive-kick mode, restart/lobby/quit).
- **`F1`**: Box2D hitbox overlay + live FPS, Ping/RTT, and `AnomalyWatchdog` panel.
- **`F2`**: Toggle dynamic camera vs full-map view.
- **`F3`**: Toggle color-coded AI **`PathGrid`** navigation overlay.
- **`F8`**: Toggle recording watermark (`T:xxxxx | FPS:xx`).
- **`F9` (Bug Marker)**: Saves a 120-tick dump, PNG screenshot, and deterministic `.sfrep` replay to `logs/`.
- **`F11`**: Toggle Borderless Fullscreen.

---

## Roadmap (`v0.5` → `v1.0` → `v2.5`)

| Version | Focus | Status / Highlights |
|---|---|---|
| **`v0.5.0`–`v0.5.1`** | Playable Core, 2–8P Multiplayer & Atlases | `Storage`, 18 weapons/items, 8 characters, delta snapshots, starter loadout, auto `.txt` telemetry |
| **`v0.6.0`–`v0.6.4`** | Maps Batch 1, AI, Gamepads, Noir UI, Cosmetics & Stage Mode | `Rooftops`, `PoliceStation`, `Backstreets`, Flash `PathGrid` A* Bot AI, `SFD Pro` gamepads + XInput rumble, Noir Arcade Menu + live demo backdrop, `.svg` Character Studio + modular cosmetics, 8-slot Match Organizer, 12-stage campaign, silent `WinExe`, `brand.json` |
| **`v0.7.0`** | Maps Batch 2, Hazards & Settings/Remapping | `Hazardous` (acid pit + bubbles + horizontal lifts), `TestingFloor` (`BUTTON_01` trapdoors), 12/12 official Stage Mode maps, ambient fans & clouds, full 3-tab Settings & P1/P2 key remapping |
| **`v1.0.0` (Current)** | **Definitive 1:1 Flash Parity, Optimizations & Installer** | Playtest fixes, bot glass breaking, 1:1 translucent bottom HP/stamina bars, compound `COMFY_CHAIR`, **`Survival01`** + Survival Mode (`1–2P`), **`Tutorial`** (15 lessons), unified `savegame.json` + Records/Achievements, zero-alloc hot paths & modular architecture, `installer/Superfighters.iss` + Portable/Installed path detection |
| **`v1.1.0+`** | Customization Audit & 2-Layer Mannequin Studio | Guided accessory audit + Mannequin/Accessory 2-layer editor |
| **`v2.0.0+`** | Modern *Deluxe* Expansions | Ledge grabbing, item/weapon throwing, persistent dropped items, manual blocking, custom maps/weapons |
| **`v2.5.0+`** | Handheld & Mobile Targets | R36S/R35S (Linux ARM64) and Android touch/gamepad builds |
