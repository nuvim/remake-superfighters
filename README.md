# Superfighters Remake (`v0.5.1`)

An independent **C# (.NET 8 + Raylib-cs + LiteNetLib)** remake inspired by the classic **Superfighters (Flash, 2011)**, focused on faithful gameplay parity, **2–8 player multiplayer** (LAN, Radmin VPN, direct IP/hostname, and dedicated headless server), **mod support** via `mods/`, deterministic **24 Hz Box2D 2.0** physics with interpolated **60–144 FPS** rendering, and automatic session telemetry.

> **AI Assistance Disclosure:** This project is developed with the assistance of **Artificial Intelligence** (architecture, code authoring/refactoring, automated tests, performance optimization, and telemetry analysis) under human direction, curation, and playtesting. No AI tool configurations, prompts, or internal agent planning files are committed to this repository.

> **Assets & Copyright Notice:** *Superfighters* is an original work by **MythoLogic Interactive**. This repository contains **only the remake source code, JSON data definitions, automated tests, and build scripts** — **no `.swf` files, decompiled scripts, original sprites, or audio files** are included here.

---

## Permanent Versioning Policy

- **`0.x.y` (Current: `v0.5.1`)** — Active development and parity releases targeting the original Flash game (e.g., `0.5.0`, `0.5.1`, `0.6.0`).
- **`1.0.0`** — Reserved **exclusively** for the definitive release with **all 8 original maps**, all weapons, menus, game modes (`Stage`, `Survival`, `Tutorial`, `VS`), and classic mechanics **100% functional and optimized**.
- **`2.0.0+`** — Modern expansions beyond the original game (new weapons, *Superfighters Deluxe*-inspired mechanics, advanced dedicated server features, new modes, and maps).

---

## Repository Structure

| Path | Responsibility |
|---|---|
| `src/Superfighters.Physics` | Deterministic C# Box2D 2.0 engine and `HitMask2D` (zero graphics dependencies) |
| `src/Superfighters.Content` | JSON data loading (`content/base/`) and `mods/` loader with SHA-256 content hashing |
| `src/Superfighters.Core` | 24 Hz simulation (fighters, combat, 18 weapons/items, fire, explosions, bot AI, snapshots, replay, telemetry) |
| `src/Superfighters.Net` | UDP protocol `v3` over LiteNetLib (keyframe-relative delta snapshots, LAN discovery `7778`), `HostServer`, and `GameClient` |
| `src/Superfighters.Server` | Headless dedicated server (`Superfighters.Server.exe`) |
| `src/Superfighters.Client` | Raylib-cs desktop client (600×400 GPU character atlases, 2–8P HUD, menus, audio, `F9` bug marker) |
| `src/Superfighters.Tools` | Headless C# utilities (e.g., `BotArena` benchmark/soak runner) |
| `content/base/` | JSON metadata for maps (`storage`), weapons, characters, materials, premade objects, effects, and sounds |
| `tests/` | `xUnit` suite (physics, determinism, combat, parity, soak, and real UDP multiplayer) + golden traces |
| `scripts/` | PowerShell verification/publish (`verify-v01.ps1`), recording, and bot arena scripts |
| `mods/` | Community mods directory |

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

## How to Run

### Run directly from source
```powershell
.\run.ps1
```

### Build a portable `win-x64` package (no .NET install required for friends)
```powershell
.\scripts\verify-v01.ps1
```
Outputs a self-contained folder at `publish\Superfighters-v0.5.1-win-x64\` (gitignored). Zip the folder, share it, and launch **`Superfighters.exe`**.

---

## Multiplayer (LAN / Radmin VPN / Direct IP / Dedicated Server)

Supports **2 to 8 fighters** (humans + server-driven AI bots), **4 teams + Solo (FFA)**, **automatic late-join spectator mode** (joins on the next round), clean disconnects, and an `ESC` pause menu that does not freeze the room.

1. **Radmin VPN or LAN:** Connect all players to the same local network or Radmin VPN room.
2. **Host:**
   - Launch `Superfighters.exe` → **Create Room** (`3. CRIAR SALA`).
   - Set room name, map, round limit (`FT`), optionally add/remove bots (`+ BOT` / `- BOT`), and click **Copy IP** (`COPIAR IP` — prioritizes `[RADMIN] 26.x.x.x:7777` or `[LAN]`).
   - Pick character and team (`SOLO` or `TEAM 1..4`) and start the match (`INICIAR PARTIDA`).
3. **Clients (Friends):**
   - Launch `Superfighters.exe` → **Join Room** (`4. ENTRAR NA SALA`).
   - Click the auto-discovered room (UDP broadcast on port `7778`), or enter `IP:Port` / hostname in **Direct Connect** and click **Connect** (`CONECTAR`).

### Optional Headless Dedicated Server
```powershell
.\Superfighters.Server.exe --port 7777 --map storage --rounds 5 --bots 2 --name "Friends Room"
```

---

## Controls (Switchable in Options or `ESC` Menu)

Default layout is **Classic Flash**. You can switch to **Modern WASD** anytime from the **Controls** menu (`5. CONTROLES`) or by pressing **`ESC`** in-game (saved locally in `keybindings.json`).

### Default Preset — Classic Flash
| Action | Player 1 (and Online) | Player 2 (Local 1v1) |
|---|---|---|
| Move | `←` / `→` | `A` / `D` |
| Jump / Ladder / Walljump | `↑` | `W` |
| Crouch / Roll / Dive | `↓` (`2x ↓` drop through platform) | `S` |
| Sprint | Double-tap `←`/`→` or `RShift` | Double-tap `A`/`D` or `LShift` |
| Melee / Combo / Kick / Bullet Deflect | `N` | `1` |
| **Pick Up / Swap Weapon or Item** | Auto (empty slot) or **`↓ + N`** | Auto or **`S + 1`** |
| Aim / Fire | `M` | `2` |
| Throw Grenade / Molotov | `,` | `3` |
| Use Powerup (Slowmo / Heal) | `.` | `4` |

### Alternative Preset — Modern WASD
- **P1:** `WASD` + `Space` (jump) + `LShift` (sprint) + `F` (melee / `S+F` pickup) + `G` (aim/fire) + `H` (grenade) + `E` (pickup) + `Q` (drop) + `R` (powerup).
- **P2:** `Arrow keys` + `RShift` (jump) + `RCtrl` (sprint) + `Num1` (melee) + `Num2` (fire) + `Num3` (grenade) + `Num4` (drop) + `Num5` (pickup) + `Num6` (powerup).
- **Gamepads (Xbox/USB):** Automatic support for Controller 1 & 2 (`LT` = Powerup, `Back/Select` = Drop).
- **Practice / Sandbox Mode:** `TAB` cycles weapons, `B` spawns an explosive barrel, `C` spawns a crate.

---

## Telemetry & Debug Shortcuts

On exit (or on crash), the client automatically writes a self-contained `.txt` telemetry report to **`telemetria_ultima_sessao.txt`** and a timestamped copy under **`logs/telemetria_<player>_<timestamp>.txt`** (FPS, frame spikes, phase profiler, GC counts, 5-second network samples, combat totals, and errors).

- **`ESC`**: Pause menu (volume/mute, control preset, dive-kick mode, restart/lobby/quit).
- **`F1`**: Box2D hitbox overlay + live FPS, Ping/RTT, and `AnomalyWatchdog` panel.
- **`F2`**: Toggle dynamic camera vs full-map view.
- **`F8`**: Toggle recording watermark (`T:xxxxx | FPS:xx`).
- **`F9` (Bug Marker)**: Saves a dump of the last 120 ticks, a PNG screenshot, and a deterministic `.sfrep` replay to `logs/`.

---

## Creating Mods (`mods/`)

Create `mods/my-mod/mod.json` (with `Id`, `Name`, `Version`, `Author`, `LoadOrder`) and override files following the `content/base/` directory layout. `ModLoader` normalizes BOM and `CRLF -> LF` when computing the SHA-256 `ContentHash` to avoid false mismatches in multiplayer.

---

## Roadmap (`v0.5` → `v1.0` → `v2.0`)

| Version | Focus | Status / Highlights |
|---|---|---|
| **`v0.5.0`** | Playable core, 2–8P Multiplayer, 600×400 Atlases & Optimization | `Storage` map, 18 weapons/items, 8 characters, VS Local/Bots/Online/Dedicated, Sandbox, auto `.txt` telemetry |
| **`v0.5.1` (Current)** | Post-playtest multiplayer hotfix | Keyframe-relative delta snapshots (`Sequenced`, `< MTU`), async lobby IP lookup, Flash 1:1 starter loadout (`PISTOL` + `3 GRENADE`) + toggle, tiled `window_seg` glass + rotated outlines, 1px ground weapon outline, circular `HitMask2D` (`COMFY_CHAIR`) & `F1` circle overlay, UTF-8 accents, client combat telemetry |
| **`v0.6.0`** | New Maps (Batch 1) & Bot AI Overhaul | `Rooftops`, `PoliceStation`, `Backstreets`, `BUTTON_01`, horizontal elevators, and `PathGrid`-based bot AI rewrite |
| **`v0.7.0`** | New Maps (Batch 2) & Stage Hazards | `Hazardous` (acid pit), `TestingFloor`, `WINDMILL_PROPELLER`, `RANDOM_MAP` |
| **`v0.8.0`** | Solo Modes | `Survival01` (enemy waves), `Tutorial` (15 lessons) |
| **`v0.9.0`** | `Stage` Campaign & Achievements | 12 stages + boss, `SaveState`, achievements, and final polish |
| **`v1.0.0`** | **Definitive 1:1 Release** | All 8 maps, weapons, modes, menus, and classic mechanics complete and optimized |
| **`v2.0.0+`** | Modern Expansions | New weapons, *Superfighters Deluxe*-style mechanics, advanced dedicated server |
