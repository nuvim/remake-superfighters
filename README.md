# Superfighters Remake (`v0.7.0`)

An independent **C# (.NET 8 + Raylib-cs + LiteNetLib)** remake inspired by the classic **Superfighters (Flash, 2011)**, now featuring **6 classic Flash arenas (`Storage`, `Rooftops`, `PoliceStation`, `Backstreets`, `Hazardous`, `TestingFloor`) + `RANDOM`**, **12/12 real official `Stage Mode` stages (zero fallbacks — Stages 4, 8, and Stage 12 Boss Funnyman now run natively on `Hazardous`!)**, **interactive `BUTTON_01` ceiling trapdoors**, **toxic acid pit physics & bubbling immersion layers**, **ambient animated fans, pouring acid streams & drifting clouds**, **rebalanced 1:1 fire physics & distinct Bot AI difficulty tiers (`Easy`/`Normal`/`Hard`/`Insane`)**, **native `SFD Pro` gamepad controls (`L2/LT` Aim, `R2/RT` Fire, `RB/R1` 1-tap Dive, `Y/△` Direct Pickup, Auto-Sprint)**, **live modular SFD cosmetics** (mix-and-match accessories directly from the 8 aligned atlases with **zero PNGs**), a **silent `WinExe` desktop build** (zero terminal popup on launch), a **classic 2011 8-slot Match Organizer**, an **unlimited custom character roster (`1..255`) with embedded `.svg` Character Studio (`--studio`)**, **2–8 player multiplayer** (LAN, Radmin VPN, direct IP/hostname, and dedicated headless server), **up to 4-player local couch multiplayer**, a **data-driven `brand.json` contingency layer**, deterministic **24 Hz Box2D 2.0** physics with interpolated **60–144 FPS** rendering, and automatic session telemetry.

> **AI Assistance Disclosure:** This project is developed with the assistance of **Artificial Intelligence** (architecture, code authoring/refactoring, automated tests, performance optimization, and telemetry analysis) under human direction, curation, and playtesting. No AI tool configurations, prompts, or internal agent planning files are committed to this repository.

> **Assets & Copyright Notice:** *Superfighters* is an original work by **MythoLogic Interactive**. This repository contains **only the remake source code, JSON data definitions, automated tests, and build scripts** — **no `.swf` files, decompiled scripts, original sprites, or audio files** are included here.

---

## Permanent Versioning Policy

- **`0.x.y` (Current: `v0.7.0`)** — Active development and parity releases targeting the original Flash game (e.g., `0.5.0`, `0.6.0`, `0.6.1`, `0.6.2`, `0.6.3`, `0.6.4`, `0.7.0`).
- **`1.0.0`** — Reserved **exclusively** for the definitive release with **all 8 original maps**, all weapons, menus, game modes (`Stage`, `Survival`, `Tutorial`, `VS`), and classic mechanics **100% functional and optimized**.
- **`2.0.0+`** — Modern expansions beyond the original game (new weapons, *Superfighters Deluxe*-inspired mechanics such as ledge grab, weapon throwing, and persistent dropped items — foundational schemas already built in and disabled by default under `ClassicFlash`).

---

## Playable Maps (`6` Classic Arenas + `RANDOM`)

- **`storage`** — Classic warehouse with vertical elevator (`LIFT_01`), hanging crates, glass partition, office furniture variants, and portals.
- **`rooftops`** — Twin midnight rooftops (`#000080` sky, drifting night clouds + city skyline), 4 breakable glass skylights + 2 windows, vertical `LIFT_SMALL_01`, 3 industrial fans, ladder, stair, 4 portals, and 3 furniture layouts.
- **`policestation`** — Courtyard & multi-story station with spinning `WINDMILL_PROPELLER` revolute prop, steel bollard (`GroundCircle`), `LIFT_SMALL_01`, 4 industrial fans, permanent cover, `CLOUD` stairwell, ladder, and portals.
- **`backstreets`** — Night alley with twin ramps, stairwell, 2 ladders, `CLOUD` walkways, 3 industrial fans, glass windows, and portals.
- **`hazardous`** — Toxic chemical plant with instant-kill bubbling acid pit (`#80FF40` tank + `levels_front` immersion strip), 3 pouring acid streams, 2 horizontal elevators (`lift_1`, `lift_2`) + 1 vertical lift (`lift_small`), 3 hanging crates with dynamic `PathGrid` invalidation (`CRATE_1..3`), 4 portals, 4 fans, 2 glass walls, 6 randomized prop layouts, and 52-node `PathGrid`.
- **`testingfloor`** — Multi-tiered laboratory with 2 interactive `BUTTON_01` wall switches (`btn_left` / `btn_right`) activated by Melee to shatter overhead trapdoors (`hatch_left` / `hatch_right`) and drop 10 hidden explosive barrels & crates from behind `levels_front` ceiling masks, 4 industrial fans, 7 hanging lamps, and 69-node `PathGrid`.
- **`random`** — Deterministically picks an arena at match start (local, listen-host, or dedicated server).

---

## Repository Structure

| Path | Responsibility |
|---|---|
| `src/Superfighters.Physics` | Deterministic C# Box2D 2.0 engine and `HitMask2D` (box, polygon, and circle layers; zero graphics dependencies) |
| `src/Superfighters.Content` | JSON data loading (`content/base/`), `mods/` loader with SHA-256 content hashing, extensible `MapDef` & `LooseAnimationDef` shelf packer |
| `src/Superfighters.Core` | 24 Hz simulation (fighters, combat, 18 weapons/items, fire, explosions, `MatchRulesConfig`, Flash 1:1 `PathGrid` + `CombatBotDriver` AI, `GamepadMath`, snapshots, replay, telemetry) |
| `src/Superfighters.Net` | UDP protocol `v4` over LiteNetLib (keyframe-relative delta snapshots, LAN discovery `7778`), `HostServer`, and `GameClient` |
| `src/Superfighters.Server` | Headless dedicated server (`Superfighters.Server.exe`) |
| `src/Superfighters.Client` | Raylib-cs desktop client (600×400 GPU character atlases + hybrid `LooseSpriteAtlas`, 1–4P local / 2–8P online, gamepad/XInput rumble, audio, menus, `F3` PathGrid & `F9` bug marker) |
| `src/Superfighters.Tools` | Headless C# utilities (`BotArena` multi-core benchmark/soak runner) |
| `content/base/` | JSON metadata for maps (`storage`, `rooftops`, `policestation`, `backstreets`, `hazardous`, `testingfloor` with Flash `PathGrid`), weapons, characters, materials, premade objects, effects, and sounds |
| `tests/` | `xUnit` suite (`162` tests: physics, determinism, combat, fire balance, parity, gamepad math & SFD Pro, sprite packer, custom characters, modular cosmetics & SVG rasterizer, per-bot AI difficulty, 12-stage campaign, brand & fast incremental reload, all 6 maps + acid pit + trapdoor buttons, bot AI, soak, and real UDP multiplayer) |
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

## How to Run

### Run directly from source
```powershell
.\run.ps1
```

### Build a portable `win-x64` package (no .NET install required for friends)
```powershell
.\scripts\verify-v01.ps1
```
Outputs a self-contained folder at `publish\Superfighters-v0.7.0-win-x64\` (gitignored, automatically pruned of ~3,500+ unused legacy PNGs and built as a clean `WinExe` with zero console popup on launch). Zip the folder, share it, and launch **`Superfighters.exe`**.

### Maps Batch 2, Interactive Hazards & Ambient Polish (`v0.7.0`)
- **Map 5 — `Hazardous` (1:1 Flash Extraction):** Toxic chemical factory (`images/2230.png`) featuring the instant-kill acid pit (`MidPosY > 325` + `GIB` sound + deep object cleanup), deterministic 12-frame `BUBBLE` stream, 3 animated `POURING` acid pipes, 2 horizontal elevators (`lift_1`, `lift_2`) + 1 vertical lift (`lift_small`), 3 hanging crates (`CRATE_1..3` dynamically disabling `PathGrid` nodes on destruction), 4 portals, 2 glass walls, 10 hanging lamps, 6 conditional furniture/crate variants, `levels_front` immersion overlays, and a 52-node / 107-bind Flash `PathGrid`.
- **Map 6 — `TestingFloor` (1:1 Flash Extraction):** High-chaos lab (`images/2242.png`) with 2 Melee-activated `BUTTON_01` wall triggers (`btn_left` / `btn_right`, flipping red frame 1 → dark pressed frame 2 with `NOAMMO_LIGHT` sound) that shatter `hatch_left` / `hatch_right` across both Box2D and `HitMask2D`, wake all 10 stacked explosive barrels & crates hidden behind opaque `#000000` `levels_front` roof wells, and synchronize reliably over UDP (`SimEventKind.MapButtonActivated`, `Protocol v4` preserved). Normal+ bots opportunistically punch trapdoor buttons when enemies pass beneath!
- **Stage Mode 12/12 Real Official Maps:** With `hazardous.json` live, **all 12 stages** (including Stages 4, 8, and Stage 12 Boss Funnyman) run natively on their true original maps with **zero fallbacks**.
- **Ambient World Props:** Added rotating industrial fans (`images/2212.png`) across `Rooftops`, `PoliceStation`, `Backstreets`, `Hazardous`, and `TestingFloor`, plus smoothly scrolling midnight clouds (`images/2217.png`) behind the `Rooftops` skyline.
- **Full Settings Hub & Interactive Keyboard Remapping (`CONFIGURAÇÕES`):** Replaced the static controls page with a 3-tab Noir Arcade Settings menu (`GERAL, VÍDEO & ÁUDIO` | `TECLADO (P1 & P2)` | `CONTROLE / GAMEPAD`) featuring Borderless Fullscreen (`F11`), window resolution presets (`960×540` / `1280×720` / `1600×900` / `1920×1080`), FPS cap (`60` / `120` / `144` / `Unlimited`), corner FPS counter, screen shake toggle, persistent player name, **click-to-remap for all 13 keyboard actions on both Player 1 and Player 2**, per-player key reset, and Restore All Defaults — saved automatically in `keybindings.json`.

### Playtest Balance, `SFD Pro` Gamepad, Modular Cosmetics & `WinExe` Polish (`v0.6.4`)
- **True Bot AI Difficulty Separation (`Easy` / `Normal` / `Hard` / `Insane`):** Enforced per-tier reaction `PhaseDelay`, real per-shot angular aim scatter (`±16°` on Easy down to `±1.2°` on Insane), Flash-accurate trigger hesitation, one-shot per-projectile dodge decisions (`0%` rocket/bullet dodge on Easy instead of per-tick compounding), melee cadence pacing, and dive cooldowns eliminating stair dive-spam.
- **Rebalanced 1:1 Fire Physics & Rolling:** Cleared `IsFlamethrower` on landed ground embers (`FireNodeData.as`), enabled wall-drop ember gravity (`_letFireDrop`), applied burning self-damage once per tick per fighter (no Rank 1 + Rank 2 double-ticking), tightened fire contact radii, and fixed rolling so 1–2 rolls cleanly clear `InWorldFire` and extinguish flames.
- **`SFD Pro` Native Gamepad Controls (New Default):** Hold **`LT/L2`** to aim with the right stick, tap/hold **`RT/R2`** to fire immediately without double-firing on release, **`RB/R1`** for instant 1-tap Dive, **`Y/△`** for direct pickup/swap, **`B/○`** for Crouch/Roll, and smooth **`Auto-Sprint`** past 85% left-stick tilt (`Modern` & `Classic Arcade` presets remain selectable alongside 10 remappable actions).
- **Modular SFD Cosmetics (Zero PNGs):** Mix and match real accessories extracted live from the 8 pixel-aligned atlases right inside **`CRIAR LUTADOR`** — **HeadGear** (Billy's cap, Jeff's hat), **FaceGear** (Agent's shades, Funnyman's clown face), **TorsoStyle** (Tank, Vest, Suit, Clown Suit, Mac's Jacket, Jeff's Coat), **ArmsStyle** (Bare, Sleeves, Agent White Cuffs), and **HandsStyle** (Bare, Boris Gloves) — with reusable zero-LOH preview buffers and ~5 ms fast incremental hot-reload on save.
- **Silent `WinExe` Launch & `brand.json` Contingency:** Normal launches open the game window with **zero background terminal** (CLI tools like `--smoke-test`, `--studio`, and `--console` still attach stdout cleanly). `content/base/brand.json` decouples game title, header logo, credits, and default room name without altering gameplay `ContentHash` compatibility.

### Classic 2011 Match Organizer, Per-Bot Difficulty & Stage Mode (`v0.6.3`)
- **8-Slot Classic Match Organizer (`MODO VS`):** Choose **`1P / 2P / 3P / 4P`** local humans and click any open **`[ + ]`** card to add up to 8 total fighters. Every single slot has its own **`< >` fighter selector** (including **`? ALEATÓRIO`** and custom fighters `#1..#255`), individual **Team (`SOLO` or `TEAM 1..4`)**, and every bot has its own **individual AI Difficulty (`Easy`, `Normal`, `Hard`, `Insane`)** plus a quick `[×]` remove button and instant `FFA` / `2v2` presets!
- **Official 12-Stage `Stage Mode` (`1–4P` Local Co-op):** Faithfully reproduces all 12 classic *Superfighters* stages (culminating in **Stage 12 Boss: Funnyman + escort squad**), supports **1–4P local co-op** (Team 1 vs Team 2), shows a live enemy squad & arena preview for every stage, persists cleared stages (`★`) in `stage_progress.json`, and advances straight to the next stage on victory — now with **all 12/12 official maps active (`rooftops`, `storage`, `policestation`, `hazardous`)**.
- **Per-Bot Controls in Multiplayer Lobby (`Protocol v4` preserved):** Hosts can edit each individual `[BOT]` row inline (`< >` character, Team pill, individual Difficulty pill, and `[×]` remove) and click the inline `[+]` empty slot row — all packed into unused `roleFlags` bits so `v0.6.0`–`v0.6.3` clients stay 100% wire-compatible!

### Character Creation & Embedded Zero-PNG `.svg` Studio (`v0.6.2`)
- **Unlimited Roster (`1..255`):** Create brand-new fighters beyond the 8 classic characters while keeping **`Protocol v4`** intact.
- **Per-Pose Base Mix-and-Match:** All 55 animations reuse **77 canonical unique poses** (`<= 32×29 px`, including inner `HELPMC`/`DOLL` poses) across all 8 pixel-aligned atlases. Default base is **Johnny (white shirt)**, and any single pose or animation (`pose_01..pose_77`, `PUNCH_01`, `IDLE#2`) can inherit **Boris, Agent, Billy, Scott, Funnyman, Mac, Jeff, or blank canvas (`none`)**.
- **Automatic SFD-Style Semantic Recolor (0 PNGs):** Cross-comparing your local 8 atlases at runtime isolates **8 semantic slots** (`skin`, `hair`, `shades`, `torso`, `sleeves`, `gloves`, `detail`, `outline`) while **protecting shared weapon/blood pixels (`#DCDCDC`, `#E00000`, `#FFC080`, `#404040`)**. Even Johnny can gain hair, sunglasses, sleeves, and gloves across all 55 animations with a tiny ~1 KB JSON file!
- **In-Game Quick Customizer (`5` / `CRIAR LUTADOR`):** Live 60 FPS animated preview with 8-slot color swatches, presets, and quick pose-mix selectors — saves straight to `mods/char_<name>/` with hot-reload.
- **Embedded Local Web Studio (`Superfighters.exe --studio`):** Offline localhost editor (`127.0.0.1:5179`, zero Node.js/Electron required — also launchable from inside `CRIAR LUTADOR` with automatic hot-reload on Save!). Paint overlays or cut base pixels (`data-slot="eraser"`), pick per-pose base fighters, tag semantic `<g data-slot="...">` SVG layers, import external `.svg` files, undo/redo, onion-skin, and preview all 55 real Flash animations at 24 FPS. Stores **only JSON + delta `.svg` files (`0` PNGs on disk, safe to share without original assets)**.

### Modernized 2011 Noir Arcade Menu (`v0.6.1`)
- **Live AI Demo Backdrop (`StartMenuGame` parity):** Automatic `PathGrid` bot skirmishes run directly behind the menu rail and auto-rotate across all playable maps (press **`R`** on the Main Menu to switch arena immediately, or toggle **`DEMO MENU: AO VIVO / OFF`** under **Controls & Mods**). The simulation stops automatically when entering a match for zero runtime overhead.
- **Classic 2011 Identity:** Original distressed pixel `SUPERFIGHTERS` logo (`images/3.png`, point-filtered), left-docked black rail with sliding `▸` marker and crimson accent edge, chamfered pixel-corner panels, inline player name & mute pills, and hybrid condensed arcade display + Latin-1 body typography.
- **Live Animated Fighter Portraits:** Character cards in **Local Setup** and player rows in the **Multiplayer Lobby** render real animated sprites (including custom loose-folder sprite mods!) inside team-colored chamfered tiles, throwing a brief punch pose on character swap.
- **Quick Menu Shortcuts:** `1` **Local VS**, `2` **Create Room (Host)**, `3` **Join Room (LAN/IP)**, `4` **Sandbox / Practice**, `5` **Create Fighter (SFD / `.svg`)**, `6` **Controls & Mods**, `R` **Next Demo Arena**, `ESC` **Quit / Slide-In Pause Drawer**.

---

## Multiplayer (LAN / Radmin VPN / Direct IP / Dedicated Server)

Supports **2 to 8 fighters** (humans + server-driven `PathGrid` AI bots with 4 difficulty tiers: `Easy`, `Normal`, `Hard`, `Insane`), **4 teams + Solo (FFA)**, **automatic late-join spectator mode**, clean disconnects, and an `ESC`/`Start` pause menu that does not freeze the room.

> **Protocol `v4`:** Vanilla clients remain wire-compatible across **`v0.6.0`–`v0.7.0`** (`CharacterIndex` uses `byte` `1..255`, `AimHold`/`DiveAction` use reserved `InputButtons` bits `14..15`, per-bot lobby difficulty packs into reserved `roleFlags` bits, and map button clicks sync via reliable `SimEventKind.MapButtonActivated`). Custom `.svg`/character mods update the SHA-256 `ContentHash` automatically so rooms stay in sync.

1. **Radmin VPN or LAN:** Connect all players to the same local network or Radmin VPN room.
2. **Host:**
   - Launch `Superfighters.exe` → **Create Room** (`2` / `CRIAR SALA`).
   - Set room name, map (`STORAGE`, `ROOFTOPS`, `POLICESTATION`, `BACKSTREETS`, `HAZARDOUS`, `TESTING FLOOR`, or `ALEATÓRIO`), round limit (`FT`), bot difficulty (`IA:`), starter loadout toggle, optionally add/remove bots (`+ BOT` / `- BOT`), and click **Copy IP** (`COPIAR IP` — prioritizes `[RADMIN] 26.x.x.x:7777` or `[LAN]`).
   - Pick character and team (`SOLO` or `TEAM 1..4`) and start the match (`INICIAR PARTIDA`).
3. **Clients (Friends):**
   - Launch `Superfighters.exe` → **Join Room** (`3` / `ENTRAR NA SALA`).
   - Click (or select with a gamepad) the auto-discovered room (UDP broadcast on port `7778`), or enter `IP:Port` / hostname in **Direct Connect**.

### Optional Headless Dedicated Server
```powershell
.\Superfighters.Server.exe --port 7777 --map random --rounds 5 --bots 2 --bot-difficulty hard --name "Friends Room"
```

---

## Controls & Gamepad Support (Up to 4 Local Players)

Default keyboard layout is **Classic Flash** (switchable to **Modern WASD** in **Controls** or `ESC`, auto-migrating `keybindings.json` from schema `v3 → v4`).

### Default Keyboard Preset — Classic Flash
| Action | Player 1 (and Online) | Player 2 (Local) |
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

### Gamepad / Controller Features (Xbox, PlayStation, Nintendo Switch, Generic USB)
- **Up to 4 local human fighters** on one PC (`1–2` keyboards + controllers), tracking up to **8 hot-pluggable gamepads** with connect/disconnect toasts.
- **Full menu, lobby, room browser, and pause navigation** with smooth hold-repeat and brand-matched glyphs (`[A]/[B]/[X]/[Y]`, `[X]/[O]/[SQ]/[TRI]`, `[ZL]/[ZR]`).
- **3 controller presets** (**`SFD Pro (L2/R2)`** default, `Modern Action`, and `Classic Arcade`), **Auto-Sprint** toggle, **radial deadzone** slider, normalized analog triggers (`LT`/`RT`), **right-stick aiming**, **10-action click-to-remap button grid**, **live visual controller tester**, and **Windows XInput rumble/vibration** (shots, explosions, melee, KOs — toggleable with test button).
- **`Pad #1 → P1 / P2` toggle:** easily play 2P local with 1 keyboard + 1 controller!

---

## Hybrid Sprite Folder Modding (`mods/` & `--export-sprites`)

You do **not** need to repack the original `600×400` GPU character atlases to create or edit sprites! The client uses a **3-tier override chain** (with zero GPU overhead when unused):

1. `mods/<your-mod>/sprites/characters/<char>/<ANIM>/<frame>.png` (highest priority, dynamically packed into `1024×1024` point-filtered GPU shelf atlases)
2. `assets/custom/sprites/...` (local drop-in overrides)
3. Base `600×400` GPU atlases (default Flash assets)

Export a ready-to-edit **Sprite Kit** (`2,344` character `.png` frames, `17` weapons, `80` objects) **or** a **zero-PNG semantic `.svg` Pose Kit** (`616` files = `77` unique poses × `8` fighters grouped by `<g data-slot="...">`) into `/sprite_kit/` (gitignored):
```powershell
.\Superfighters.exe --export-sprites --out sprite_kit
.\Superfighters.exe --export-sprites --format svg --out sprite_kit_svg
.\Superfighters.exe --studio
```
See [`mods/README.md`](mods/README.md) for the full folder layout, `anim.json` schema, and `ModManifest` v2 capabilities.

---

## Telemetry & Debug Shortcuts

On exit (or crash), the client writes a self-contained `.txt` telemetry report to **`telemetria_ultima_sessao.txt`** and a timestamped copy under **`logs/telemetria_<player>_<timestamp>.txt`**.

- **`ESC` / `Start`**: Pause menu (volume/mute, control preset, dive-kick mode, restart/lobby/quit).
- **`F1`**: Box2D hitbox overlay (boxes, polygons, circles) + live FPS, Ping/RTT, and `AnomalyWatchdog` panel.
- **`F2`**: Toggle dynamic camera vs full-map view.
- **`F3`**: Toggle color-coded AI **`PathGrid`** navigation overlay (nodes, ladders, jumps, cloud drops, dives, portals, dynamic elevator binds).
- **`F8`**: Toggle recording watermark (`T:xxxxx | FPS:xx`).
- **`F9` (Bug Marker)**: Saves a dump of the last 120 ticks, a PNG screenshot, and a deterministic `.sfrep` replay to `logs/`.

---

## Roadmap (`v0.5` → `v1.0` → `v2.0`)

| Version | Focus | Status / Highlights |
|---|---|---|
| **`v0.5.0`** | Playable core, 2–8P Multiplayer & 600×400 Atlases | `Storage`, 18 weapons/items, 8 characters, VS Local/Bots/Online/Dedicated, Sandbox, auto `.txt` telemetry |
| **`v0.5.1`** | Post-playtest multiplayer hotfix | Keyframe-relative delta snapshots (`Sequenced`, `< MTU`), async IP lookup, starter loadout (`PISTOL` + `3 GRENADE`), tiled glass, weapon outlines, circular `HitMask2D`, UTF-8 accents |
| **`v0.6.0`** | Maps Batch 1, `PathGrid` Bot AI, Gamepads & Modding Foundation | `Rooftops`, `PoliceStation` (`WINDMILL_PROPELLER`), `Backstreets`, `RANDOM` map, horizontal elevator engine, Flash 1:1 `PathGrid` A* Bot AI (`Easy`/`Normal`/`Hard`/`Insane`) + `F3` overlay, console-grade Gamepad support (4P local, XInput rumble, R-stick aim, live tester), hybrid loose-folder sprite pipeline + `--export-sprites`, Protocol `v4`, and `v2.0` Deluxe foundation schemas |
| **`v0.6.1`** | Modernized 2011 Noir Arcade Menu | Authentic `images/3.png` pixel logo, left-docked noir rail w/ sliding selector, live `StartMenuGame()` AI demo skirmish backdrop (`[R]` rotate / toggleable), live animated chamfered fighter portrait tiles (mod-aware) in Local Setup & Lobby, sky+skyline map carousel previews, left-docked Noir Pause Drawer |
| **`v0.6.2`** | Unlimited Custom Characters, SFD Palettes & Zero-PNG `.svg` Studio | Roster unlocked `1..255` (`Protocol v4` preserved), **77 canonical unique poses** w/ per-pose & per-animation base mix-and-match, automatic runtime 8-slot SFD semantic palette recolor protecting weapon/blood pixels, zero-dep Pixel-Vector `.svg` RAM rasterizer (`data-slot` & `eraser`), `--export-sprites --format svg`, in-game **`CRIAR LUTADOR`** customizer w/ hot-reload, and embedded offline web **`Character Studio` (`--studio`)** |
| **`v0.6.3`** | Classic 2011 Match Organizer, Per-Bot Difficulty & 12-Stage `Stage Mode` | Classic 8-slot clickable `[+]` organizer (`1–4P` local + `? ALEATÓRIO`, per-bot team & individual difficulty), inline per-bot controls in Multiplayer Lobby (`Protocol v4` preserved), and the official 12-stage `Stage Mode` co-op campaign with Boss Funnyman & `stage_progress.json` |
| **`v0.6.4`** | Playtest Balance, `SFD Pro` Gamepad, Modular Cosmetics & `WinExe` | Rebalanced 1:1 Fire damage & rolling, true Bot AI difficulty separation (`Easy`–`Insane`), native `SFD Pro` gamepad (`L2` Aim / `R2` Fire / `RB` Dive / `Y` Pickup / Auto-Sprint), live modular SFD cosmetics (`HeadGear`/`FaceGear`/`Torso`/`Arms`/`Hands`, 0 PNGs), silent `WinExe` (no terminal), `brand.json`, fast incremental reload, and pruned portable assets |
| **`v0.7.0` (Current)** | New Maps (Batch 2), Stage Hazards & Full Settings/Key Remapping | `Hazardous` (acid pit + bubbles + pouring streams + 2 horizontal lifts + hanging crate PathGrid), `TestingFloor` (`BUTTON_01` trapdoors + hidden overhead barrels + UDP sync), `Stage Mode` 12/12 real official maps, ambient industrial fans & `Rooftops` drifting clouds, plus full 3-tab Settings (Fullscreen/`F11`, resolution, FPS cap, shake, audio) and interactive P1/P2 keyboard remapping |
| **`v0.8.0`** | Solo Modes | `Survival01` (enemy waves), `Tutorial` (15 lessons) |
| **`v0.9.0`** | `Stage` Campaign & Achievements | 12 stages + boss, `SaveState`, achievements, and final polish |
| **`v1.0.0`** | **Definitive 1:1 Release** | All 8 maps, weapons, modes, menus, and classic mechanics complete and optimized |
| **`v2.0.0+`** | Modern *Deluxe* Expansions | Ledge grabbing, item/weapon throwing, persistent dropped items, manual blocking, new weapons, modes, and maps |
