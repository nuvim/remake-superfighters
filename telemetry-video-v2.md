# Telemetry & Video Lab v2 + Bot Arena + v0.1.6 Parity Fixes & Roadmap to 10/10

> **Project Type:** Desktop Game (C# / .NET 8 + Raylib-cs + LiteNetLib + Box2DFlash 2.0 + Flash SWF Oracle)
> **Base Branch:** `feat/v015-flash-parity` → next implementation branch: `feat/v016-telemetry-video-v2`
> **Sacred Constraints:** Never modify `decompiled/` (5,591 files) or `reference/superfighters.swf`. Zero `Raylib-cs` references outside `Superfighters.Client`.

---

## 0. Locked User Decisions

1. **Automatic Video Recording:** Starts automatically on launch for both Flash (`record_flash_session.ps1`) and Remake (`record-remake.ps1`), capturing **menus + gameplay** from frame 1 (lightweight ~1–2 MB/min MP4; `-NoVideo` available as optional override).
2. **Shooting & Aiming:** **100% faithful to original Flash** (hold `M` to aim, release `M` to fire semi-auto while preserving `CurrentAimAngle` during `BackToIdleTimer = 6`, full-auto/burst following SWF `FireSequence`, plus exact barrel sockets & white aim square `_aim_mc`).
3. **Jump-Kick ("Voadora"):** Keep the **Remake enhanced post-hit recoil as default** (`JumpKickMode.RemakeEnhanced`), while keeping the **original Flash kick implemented in code** (`JumpKickMode.ClassicFlash`) behind a clean rule/config option so it can be revived anytime.
4. **Execution Order:** Strictly follow **Phases 1 → 2 → 3** first (build Telemetry + Video Lab v2 + Large-Scale Bot-vs-Bot Arena + Diff Engine) → **User records extended Flash & Remake sessions** → **Phase 4** (data-driven v0.1.6 bugfix pass) → **Phase X** (full verification).

---

## 1. Overview & Motivation

Live v0.1.5 playtesting (`publish/Superfighters-v0.1.5-win-x64/logs/session_20261201_215746_649.jsonl`, 1,102 events + 3 screenshots) surfaced five concrete bugs:

1. **Aim resets after every shot (`Player.Combat.cs:411`):** `RangedUp()` sets `_cancelAimingAsap = true`, forcing `State.Aiming = false` right after firing. In Flash (`Player.as:6264-6279`), `RangedUp()` sets `BackToIdleTimer = 6` and calls `FireWeapon()` without dropping aim, keeping `CurrentAimAngle` stable across rapid shots.
2. **Aim, Laser & Bullets misaligned across ALL weapons (Screenshot 3 — Sniper laser detached from barrel):** `Player.Combat.cs:503-504, 604-605` hardcodes muzzle/laser spawn at `(MidPosX + cos*10, MidPosY - 2 + sin*10)` instead of Flash's exact per-weapon child sockets inside `ANIM_WPN` (`Player.as:6518-6542, 6716-6744`). All exact sockets are already present in `tools/extract/swf.xml` (`FIRE_CENTER`: 64, `LAZER_CENTER`: 8, `AIM_POSITION`: 72, `MUZZLE_CENTER`: 64, `SHELL_CENTER`: 64), and Flash's white aim square (`_aim_mc` / `CalculateAimSquare`) is not yet wired.
3. **Dive-Grab misalignment (Screenshot 1):** Grabbed victim stays upright instead of rotating via `DOLL.rotation = -HelpRotation` (`PlayerAnimation.as:611-616`), diver does not freeze its `DIVE` frame on grab (`_grabbed_player_updated` in `PlayerAnimation.as:509-555`), and Z-order swap (`Player.as:5935-5938`) is missing.
4. **Elevator stance & Slow-Mo pickup visuals (Screenshot 2):** Feet gap on `ELEVATOR` platform + `wpn_slowmo_05` (`DefineSprite_803_wpn_slowmo_05`) presentation to audit directly against Flash video.
5. **573 `client/frame_spike` warnings (34–63 ms):** Observed on Intel HD 620; `Program.cs` sets BOTH `ConfigFlags.VSyncHint` and `Raylib.SetTargetFPS(60)` simultaneously (double-pacing conflict), and telemetry lacks per-phase timing (`simMs`/`renderMs`/`presentMs`/`audioMs`/`gcGen0`).

Additionally, to accelerate bug discovery without relying solely on manual playtesting, we will add **synchronized Video + Telemetry v2** AND **large-scale Bot-vs-Bot automated testing** (both passive native-AI Bot Arena in Flash and high-speed parallel headless Bot Arena in C#).

---

## 2. Success Criteria

- [x] **Flash Recorder v2 (Auto-Video + Menus):** `tools/oracle/record_flash_session.ps1` auto-records 24 fps MP4 from launch (including menus!) with on-screen `T:<tick>` HUD watermark, capturing all players (human + bots), full aiming/firing/socket coordinates, dive-grab, kicks, Box2D impacts, elevators, pickups, and `F9` bookmarks.
- [x] **Large-Scale Bot-vs-Bot Arena (Flash & C#):**
  - **Flash `-BotArena` script mode:** Zero changes to Flash physics/AI — runs native Flash multi-bot Versus matches hands-off to harvest thousands of authentic combat/collision/weapon/dive/explosion events.
  - **Remake Headless Bot Arena (`Superfighters.Tools --bot-arena`):** Runs 50–100+ parallel Bot-vs-Bot matches headless, reporting Watchdog anomalies, weapon/combat stats, determinism hashes, and auto-saving `.sfrep` repros for any stuck/clip/crash edge case.
- [x] **Remake Recorder v2 + Frame Profiler:** Unified session folder (`logs/sessions/remake_<ts>/`), parity-matched JSONL schema, per-phase frame profiler (`simMs`, `renderMs`, `presentMs`, `audioMs`, `gcGen0`), `F8` tick watermark, `F9` bug bundle (marker + PNG + `.sfrep` + video timestamp), and `scripts/record-remake.ps1` auto-recording native OpenGL MP4 from launch (menus + match).
- [x] **Automated Clip & Contact-Sheet Analyzer (`analyze_session.py`) + Diff Engine (`compare_sessions.py`):** Slices ±2s `.mp4` clips & 6-frame `.png` strips around every `F9`, `DIVE_GRAB`, `FIRE_WEAPON`, `KICK`, `EXPLOSION`, and `ANOMALY`, and outputs `parity_diff_report.md`.
- [ ] **v0.1.6 Bugfix Pass:** Exact SWF weapon sockets (`FIRE_CENTER`/`LAZER_CENTER`/`AIM_POSITION`/`MUZZLE_CENTER`/`SHELL_CENTER`) + white aim square, aim persistence on `RangedUp`, Dive-Grab `DOLL.rotation`/freeze/Z-order, Elevator/Slow-Mo fixes, Jump-Kick mode (`RemakeEnhanced` default + `ClassicFlash` preserved), and frame-spike elimination — all passing `scripts/verify-v01.ps1`.

---

## 3. Tech Stack & Rationale

| Component | Choice | Rationale |
| :--- | :--- | :--- |
| **Flash Instrumentation** | `tools/oracle/make_telemetry_swf.py` (`ffdec-cli` + AS3 patches) | Proven in v0.1.5; leaves `reference/superfighters.swf` & `decompiled/` 100% read-only. |
| **Synced Auto-Video** | Local **`ffmpeg 8.1`** (`gdigrab`, H.264 `libx264 -preset veryfast -crf 23 -pix_fmt yuv420p`) | Already installed; 24 fps matches Flash tick rate (~1–2 MB/min); `.mp4` and `.png` strips readable directly by Antigravity. |
| **Zero-Drift Sync** | On-screen `T:<tick>` watermark + `session_manifest.json` UTC offset | Every video frame shows its exact JSONL tick — zero drift even across menus, pauses, and slow-mo. |
| **Large-Scale Bot Stress** | Native Flash multi-bot Versus (`-BotArena`) + C# Headless `Superfighters.Tools --bot-arena` (`Parallel.For`) | Flash gives authentic ground-truth combat telemetry without touching Flash physics; C# headless executes 100+ matches in seconds to hunt rare physics/combat edge cases. |
| **Weapon Socket Data** | Extracted directly from `tools/extract/swf.xml` via `tools/extract/build-sprite-db.mjs` | Zero guesswork: exact Flash coordinates for all 8 characters × all ranged weapons (`FIRE_CENTER`, `LAZER_CENTER`, `AIM_POSITION`, `MUZZLE_CENTER`, `SHELL_CENTER`, `ANIM_WPN`). |

---

## 4. File Structure (Planned Additions & Modifications)

```text
tools/
├── extract/
│   └── build-sprite-db.mjs          # [MODIFY] Export weapon sockets (FIRE/LAZER/AIM/MUZZLE/SHELL) & DOLL bounds from swf.xml
└── oracle/
    ├── make_telemetry_swf.py        # [MODIFY] v2 hooks: all players, HUD T:<tick>, shooting/sockets/grab/kick/contact/elevator/F9 + passive BotArena loop
    ├── record_flash_session.ps1     # [MODIFY] Auto-records MP4 from launch (menus + match) into logs/sessions/flash_<ts>/ (-BotArena, -NoVideo)
    ├── parse_flash_capture.py       # [MODIFY] Parses v2 schema + writes session_manifest.json & telemetry.jsonl
    ├── analyze_session.py           # [NEW]    Unified Flash/Remake analyzer -> summary.md + auto clips/*.mp4 + sheets/*.png
    └── compare_sessions.py          # [NEW]    Flash vs Remake parity diff engine -> logs/parity_diff_report.md

scripts/
├── record-remake.ps1                # [NEW]    Auto-records Superfighters.exe (menus + match) MP4 + synced telemetry into logs/sessions/remake_<ts>/
└── run-bot-arena.ps1                # [NEW]    Runs large-scale headless C# Bot-vs-Bot stress suites & aggregates anomaly reports

src/Superfighters.Content/Models/
└── CharacterDef.cs                  # [MODIFY] Add WeaponSocketDef (AnimWpnX/Y, FireCenter, LazerCenter, AimPosition, MuzzleCenter, ShellCenter)

src/Superfighters.Core/
├── AI/
│   └── CombatBotDriver.cs           # [NEW]    Deterministic bot input driver for large-scale Bot Arena stress tests (foundation for v0.2 PathGrid/BotAI)
├── Simulation/
│   └── MatchRules.cs                # [NEW]    JumpKickMode enum (RemakeEnhanced default, ClassicFlash preserved) & match config
├── Telemetry/TelemetryLogger.cs     # [MODIFY] Session folder layout, unified v2 events, frame-phase profiler stats
├── Players/Player.Combat.cs         # [MODIFY] Exact SWF weapon sockets, _aim_mc aim square, Aim persistence fix, JumpKickMode switch, v2 events
├── Players/Player.Movement.cs       # [MODIFY] v2 dive/grab/elevator/roll telemetry + GrabRotation & diver Z-order flag
├── Players/PlayerAnimation.cs       # [MODIFY] Freeze DIVE frame on grab (_grabbedPlayerUpdated), expose GrabRotation
└── Snapshots/WorldSnapshot.cs       # [MODIFY] Sync GrabRotation, GrabbedPlayerNr, GrabbedByPlayer, AimSquareX/Y

src/Superfighters.Client/
├── Program.cs                       # [MODIFY] Fix VSync/SetTargetFPS pacing, Frame-Phase Stopwatch profiler, F8 watermark, F9 bundle w/ video timestamp
├── UI/MenuSystem.cs                 # [MODIFY] Fix stale v0.1 version string + add JumpKickMode toggle in Controls/Options
├── UI/HudRenderer.cs                # [MODIFY] Dynamic controls footer matching active preset (Classic vs Modern)
└── Rendering/FlashSpriteRenderer.cs # [MODIFY] Render _aim_mc white square, GRABBED DOLL rotation, diver-on-top Z-order, elevator & pickup_slowmo fixes

src/Superfighters.Tools/
└── Program.cs                       # [MODIFY] Add --bot-arena CLI mode (parallel headless matches + Watchdog + auto .sfrep anomaly dumps)

tests/Superfighters.Tests/
└── FlashParityCaptureTests.cs       # [MODIFY] Aim persistence, exact weapon socket alignment, dive-grab rotation/freeze, JumpKickMode, BotArena soak tests
```

---

## 5. Task Breakdown (Strict Phase Order: 1 → 2 → 3 → Capture → 4 → X)

### Phase 1 — Flash Telemetry v2 + Auto-Video Lab + Flash Bot Arena ✅
- [x] **T1.1 — Upgrade SWF Instrumentation (`make_telemetry_swf.py`):**
  - *Agent / Skills:* `@game-developer` (`@clean-code`, `@python-patterns`)
  - *INPUT:* Read-only `decompiled/scripts/scripts/Code/` AS3 sources + `tools/oracle/make_telemetry_swf.py`
  - *OUTPUT:* Playable `telemetry_superfighters.swf` emitting:
    - Corner HUD watermark `T:<tick> | LVL:<id>` visible from menu & match.
    - All-player per-tick stream `P` (human + bots: pos, vel, anim, frame, wpnFrame, aimAngle, aiming, afs, backToIdle, drawDelay, helpRot, grabRot, grabbedPlayerNr, grabbedBy, coverObjId, standingOnId, hp, energy, keyMask, flags).
    - Full `EVT` hooks: `MENU_STATE`, `RANGED_DOWN/UP`, `FIRE_WEAPON`, `SHOT_SPAWN` (with exact Flash `posX/posY` vs `ANIM_WPN` origin!), `AIM_ABORT`, `DIVE_GRAB`, `GRAB_DROP`, `KICK`, `CONTACT_IMPACT`, `ELEVATOR_STAND`, `WEAPON_PICKUP/SWAP/DROP`, `POWERUP`, `FALL`, `KNOCKDOWN`, and `F9` bookmark.
    - Adaptive moving/active `BODIES` stream at 6 Hz + full map baseline at tick 1.
    - Optional passive `-BotArena` auto-rematch hook (only triggers StartNewGame rematch on match end when enabled; zero changes to Flash physics/AI).
  - *VERIFY:* `python tools/oracle/make_telemetry_swf.py` exits `0`; 8s Ruffle smoke run emits `REC|P|`, `REC|EVT|`, and visible `T:` HUD; `git diff decompiled/ reference/` is empty.

- [x] **T1.2 — Auto-Video Flash Recorder (`record_flash_session.ps1` + `parse_flash_capture.py` + `capture_window.py`):**
  - *Agent / Skills:* `@game-developer` (`@powershell-windows`, `@python-patterns`)
  - *INPUT:* Ruffle process + Win32 `PrintWindow(PW_RENDERFULLCONTENT)` + local `ffmpeg 8.1`
  - *OUTPUT:* Automatically starts 24 fps MP4 capture on launch (capturing menus + gameplay even behind other windows!) into `logs/sessions/flash_<timestamp>/` (`video.mp4`, `raw.log`, `telemetry.jsonl`, `session_manifest.json`, `summary.md`). Supports `-NoVideo` and `-BotArena`.
  - *VERIFY:* Run `record_flash_session.ps1 -TimeoutSeconds 10`; verified crisp Flash pixels + `T:<tick>` HUD + `video.mp4` + `telemetry.jsonl` + `session_manifest.json`.

- [x] **T1.3 — Auto Clip Slicer & Keyframe Contact-Sheet Extractor (`analyze_session.py`):**
  - *Agent / Skills:* `@game-developer` (`@python-patterns`, `@clean-code`)
  - *INPUT:* Any `logs/sessions/<session_id>/` (Flash or Remake)
  - *OUTPUT:* Generates `summary.md`, `clips/<idx>_<event>_t<tick>.mp4` (±2s), and `sheets/<idx>_<event>_t<tick>.png` (6-frame strip) around every `F9` bookmark, `DIVE_GRAB`, `FIRE_WEAPON` burst, `KICK`, `EXPLOSION`, and `ANOMALY`.
  - *VERIFY:* Visually inspected generated `.png` sheets for both Flash and Remake via `read_file`.

### Phase 2 — C# Remake Telemetry v2 + Frame-Phase Profiler + Auto-Video Recorder ✅
- [x] **T2.1 — Unified Telemetry v2 & Frame-Phase Profiler (`TelemetryLogger.cs`, `Program.cs`, `Player.*.cs`, `GameSimulation.cs`):**
  - *Agent / Skills:* `@game-developer` (`@clean-code`, `@performance-profiling`)
  - *INPUT:* `TelemetryLogger.cs`, `GameSimulation.cs`, `Program.cs`
  - *OUTPUT:* Session folder `logs/sessions/remake_<timestamp>/`; unified v2 events matching Flash (`menu_state`, `ranged_down/up`, `shot_fired` with aim/socket info, `dive_grab`, `grab_drop`, `kick`, `contact_impact`, `elevator_stand`, 6 Hz `player_tick`); per-phase `Stopwatch` profiler (`simMs`, `renderMs`, `presentMs`, `audioMs`, `gcGen0`) logged on spikes & summarized in `latest_summary.md`; `F8` tick watermark (ON by default when `--record` is passed); `F9` instant bug bundle with video timestamp.
  - *VERIFY:* Confirmed profiler isolated Intel HD 620 spikes to `presentMs` (`Raylib.EndDrawing()` VSync/FPS conflict).

- [x] **T2.2 — Remake Auto-Video Recorder (`scripts/record-remake.ps1` + `ClientVideoRecorder.cs`):**
  - *Agent / Skills:* `@game-developer` (`@powershell-windows`, `@game-development`)
  - *INPUT:* `Superfighters.exe` native OpenGL framebuffer + `ffmpeg 8.1`
  - *OUTPUT:* Built-in asynchronous `ClientVideoRecorder` pipes exact OpenGL framebuffer frames (menus + gameplay + `T:<tick>` watermark, zero white screen / zero desktop leak) to `logs/sessions/remake_<timestamp>/video.mp4` synced via `session_manifest.json`.
  - *VERIFY:* 6s test capture produced crisp menu + `T:00000` sheet verified visually via `read_file`.

### Phase 3 — Large-Scale Bot-vs-Bot Arena + Side-by-Side Parity Diff Engine ✅
- [x] **T3.1 — Headless Large-Scale Bot Arena (`CombatBotDriver.cs`, `Superfighters.Tools --bot-arena`, `scripts/run-bot-arena.ps1`):**
  - *Agent / Skills:* `@game-developer` (`@game-development`, `@testing-patterns`)
  - *INPUT:* `Superfighters.Core` headless simulation
  - *OUTPUT:* Deterministic scriptable bot controller + parallel runner executing 50+ Bot-vs-Bot matches (6 bots each) in ~20s, producing `logs/bot_arena/bot_arena_report.md` + `bot_arena_stats.json` and auto-saving `.sfrep` repros on Watchdog warnings/errors.
  - *VERIFY:* Ran `scripts/run-bot-arena.ps1 -Matches 50 -Bots 6`: 24,878 ticks (17.3 min gameplay) in 19.79s, bit-exact determinism PASS, 0 crashes, 2,175 shots, 52 explosions, and auto-caught 2 `TUNNELING_TELEPORT` + 12 `STAIR_JITTER` with 6 `.sfrep` repro files saved for Phase 4!

- [x] **T3.2 — Side-by-Side Flash vs Remake Diff Engine (`tools/oracle/compare_sessions.py`):**
  - *Agent / Skills:* `@game-developer` (`@python-patterns`, `@testing-patterns`)
  - *INPUT:* One Flash session folder/JSONL + one Remake session folder/JSONL
  - *OUTPUT:* `logs/parity_diff_report.md` ranking discrepancies across shooting cadence, aim retention, barrel/laser offsets, dive-grab rotation, elevator Y-offset, item durability, and frame-time health, with links to extracted clips.
  - *VERIFY:* Verified against both v1 and v2 Flash/Remake sessions.

> ⏸️ **CHECKPOINT REACHED (Phases 1–3 COMPLETE):** Ready for user to record extended Flash & Remake sessions (normal gameplay + optional `-BotArena`) before Phase 4 v0.1.6 bugfix pass!

### Phase 4 — Evidence-Driven v0.1.6 Bugfix Pass ✅
- [x] **T4.1 — Extract All SWF Weapon Sockets & Fix Aiming/Laser/Bullets (`build-sprite-db.mjs`, `CharacterDef.cs`, `Player.Combat.cs`, `ProjectilesUpdater.cs`, `FlashSpriteRenderer.cs`):**
  - *Agent / Skills:* `@game-developer` (`@systematic-debugging`, `@tdd-workflow`)
  - *INPUT:* `tools/extract/swf.xml` (`64 FIRE_CENTER`, `8 LAZER_CENTER`, `72 AIM_POSITION`, `64 MUZZLE_CENTER`, `64 SHELL_CENTER`) + Flash v2 capture
  - *OUTPUT:* Exact per-weapon, per-character barrel/laser/aim/muzzle/shell world-space transform matching `Player.as:6518-6542, 6716-6744`; render Flash's white aim square (`_aim_mc`); remove `_cancelAimingAsap = true` from `RangedUp()` so aim angle & stance persist across rapid shots (`BackToIdleTimer = 6`).
  - *VERIFY:* `AimPersistence_ConsecutiveShotsPreserveAimAngleWithoutReset` + `WeaponSockets_MatchLiveFlashSniperPistolShotgunRifleAndAimSquare` pass + `logs/audit_v016_sniper_aim_square.png` confirms laser dead-center on Sniper scope + crisp `_aim_mc` white square.

- [x] **T4.2 — Fix Dive-Grab Visuals, Rotation & Z-Order (`PlayerAnimation.cs`, `Player.cs`, `Player.Movement.cs`, `WorldSnapshot.cs`, `SnapshotSerializer.cs`, `RenderWorldState.cs`, `FlashSpriteRenderer.cs`):**
  - *Agent / Skills:* `@game-developer` (`@systematic-debugging`, `@game-development`)
  - *INPUT:* `Player.as:5874-5951, 6067-6093`, `PlayerAnimation.as:509-555, 606-616` + Flash v2 dive-grab clip (`flash_20261202_100517` t=1584..1592)
  - *OUTPUT:* Extracted `GRABBED` inner `DOLL` child into `sprite_database.json`, synced `GrabRotation` (`-HelpRotation`) + `GrabbedPlayer`/`GrabbedByPlayer`, froze diver's `DIVE` frame on grab (`_grabbedPlayerUpdated`), enforced Flash Z-order (victim behind diver), and added `SyncGrabbedCoordinates` for jitter-free 60 FPS interpolation.
  - *VERIFY:* `DiveGrab_FreezesDiveFrame_RotatesVictimDoll_AndTracksSmoothly` passes + `logs/audit_v016_dive_grab.png` visually confirmed.

- [x] **T4.3 — Preserve Dual Jump-Kick Mode + Fix Elevator, `pickup_slowmo`, HUD Footer, Frame Spikes & Wall-Climb Teleport:**
  - *Agent / Skills:* `@game-developer` (`@performance-profiling`, `@clean-code`)
  - *INPUT:* `MatchRules.cs`, `Player.Combat.cs`, `Player.Movement.cs`, `Body.cs`, `World.cs`, `MapRuntime.cs`, `GameSimulation.cs`, `InputManager.cs`, `Program.cs`, `MenuSystem.cs`, `HudRenderer.cs`, `HostServer.cs`, `record_flash_session.ps1`
  - *OUTPUT:*
    - `JumpKickMode.RemakeEnhanced` (default, keeps loved post-hit recoil) + `JumpKickMode.ClassicFlash` (Flash 1:1 kick preserved in code, selectable in Menu & persisted in `keybindings.json`).
    - Removed conflicting `ConfigFlags.VSyncHint` alongside `SetTargetFPS(60)` & deferred `PreloadMatchAssets` outside `BeginDrawing..EndDrawing`.
    - Made Storage `LIFT_01` kinematic (`B2Body.IsKinematic`, updated before `World.Step` with smooth crank curve) eliminating the `+1.46 px` floating feet gap; removed lavender tint on ground weapons so `SLOMO05` renders crisp pure white/black.
    - Updated `MenuSystem` (`v0.1.6` + preset-aware Local Setup) and dynamic Classic/Modern controls footer in `HudRenderer.cs`.
    - Capped `UpdateSimpleGroundMovement` step-up inside `MovePlayer`'s 0.1px horizontal step loop eliminating sheer-wall vertical teleport (`TUNNELING_TELEPORT` dropped `5 -> 0` in 100×8 Bot Arena).
  - *VERIFY:* `JumpKickMode_RemakeEnhancedRecoils_ClassicFlashDoesNotRecoil` + `ElevatorStance_KinematicLiftMatchesFlashFeetOffsetWithoutGap` pass + `logs/audit_v016_elevator_and_slowmo.png` visually confirmed.

---

## 6. Phase X — Final Verification Checklist ✅

- [x] All unit + parity tests pass in Release (`dotnet test -c Release` — **59/59 passed**, 0 failures)
- [x] `scripts/verify-v01.ps1 -Version v0.1.6` exits `0` (all 6 gates: Headless separation 0 Raylib, Release build 0 warnings, 59/59 tests, Smoke-test 2,898 sprites / 71 sounds 0 missing, `decompiled/` 5,591 untouched, Portable `publish/Superfighters-v0.1.6-win-x64/` verified outside repo)
- [x] End-to-end test of `record_flash_session.ps1` → `analyze_session.py` verified on user Flash sessions (`flash_20261202_100517`, `flash_20261202_100923`)
- [x] End-to-end test of `record-remake.ps1` → `analyze_session.py` + `compare_sessions.py` verified (`remake_20261202_101211` → `logs/parity_diff_user_v2.md`)
- [x] `scripts/run-bot-arena.ps1 -Matches 100 -Bots 8` passes with **0 Watchdog errors**, 0 crashes, bit-exact determinism PASS (72,526 ticks in 18.79s)
- [x] Visual audit confirms Sniper/Pistol barrel-aligned laser & white aim square, Dive-Grab alignment & Z-order, Elevator flush feet stance, and crisp `SLOMO05`
- [x] Updated `.agents/memory/` & committed cleanly on `feat/v016-telemetry-video-v2`

## ✅ PHASE X COMPLETE — v0.1.6 Verified & Shipped (2026-12-02)

---

## 7. Full-Project Audit, Scorecard & Concrete Path to 10/10

> Audited at `feat/v015-flash-parity` (`7a7fd90`): **19,823 LOC** across 7 `src/` projects + **1,936 LOC** across 10 test suites (52 passing tests).

### Current Scorecard — **6.25 / 10 Overall**

| # | Pillar | Score | What's Strong Today | What's Weak / Missing | Concrete Requirements for **10/10** |
| :--- | :--- | :---: | :--- | :--- | :--- |
| 1 | **Architecture & Clean Code** | **8.5 / 10** | Strict headless separation (0 `Raylib-cs` refs outside Client), deterministic 24Hz tick, 0 compiler warnings, clean `Content` / `Physics` / `Core` / `Net` split. | Large monolith files (`Player.Movement.cs` ~1.3k LOC, `Player.Combat.cs` ~1k LOC, `FlashSpriteRenderer.cs`); stale UI strings (`v0.1` in `MenuSystem.cs:118`, hardcoded `WASD` in `HudRenderer.cs:153`). | Extract `WeaponSocketTable`, `DiveGrabController`, `MatchRules`, `FrameProfiler`; keep all UI strings data/version-driven. |
| 2 | **Physics & Collision** | **7.5 / 10** | Box2DFlash 2.0 1:1 + `HitMask2D`, `OnContactAdded` impact damage, 80 premade items exact, 2-stage explosive barrel chain. | Minor elevator feet offset (Screenshot 2); untested hazards from the other maps (conveyors, smashers, cranes, acid/lava); no high-volume automated stress testing yet. | Fix elevator surface alignment; validate via 100+ headless Bot-vs-Bot matches (0 Watchdog anomalies); port all map hazards in v0.2. |
| 3 | **Combat, Aiming & Feel** | **6.5 / 10** | All 18 weapons, dive kinematics, roll, cover, bullet deflection, throwables, loved jump-kick recoil. | Aim resets after every shot (`_cancelAimingAsap = true`); hardcoded barrel/laser offsets misaligned on Sniper & all guns; missing `_aim_mc` aim square; Dive-Grab broken; player burn & weapon kickback incomplete. | Extract all 64+72 SWF weapon sockets + `_aim_mc`; fix aim persistence & Dive-Grab; implement player fire-burn & weapon kickback; keep dual `JumpKickMode`. |
| 4 | **Sprites, Animation & VFX** | **7.5 / 10** | Multi-layer `AIM_*` (no double arms), exact `COVER` bounds, unrotated `HELPMC`, original Flash PNG explosions/fire/muzzle/shells/traces, clean ground weapons + `[ ]`. | `GRABBED` misses `DOLL.rotation`; `DIVE` doesn't freeze frame on grab; `pickup_slowmo` halo needs audit; missing persistent blood decals (`_blood` layer) & Flash dynamic multi-player camera zoom (`Cam.as`). | Fix `GRABBED` + `DIVE` freeze + Z-order + `pickup_slowmo`; add `_blood` layer & 1:1 `Cam.as` smooth multi-player framing. |
| 5 | **Client Performance** | **5.5 / 10** | Upfront `PreloadMatchAssets` loads 2,882 sprites & 71 sounds (0 missing). | **573 `client/frame_spike` (34–63 ms)** during live session on Intel HD 620; `Program.cs` combines `VSyncHint` + `SetTargetFPS(60)` causing frame pacing stutter; no phase profiler. | Add Frame-Phase Profiler, fix VSync/FPS pacing conflict, eliminate per-frame render allocations, verify < 1% spikes (> 20 ms) on integrated GPU. |
| 6 | **UI, Menus & HUD** | **4.5 / 10** | Functional Local 1v1, Sandbox, Host/Join LAN/Radmin/Direct IP, Controls preset toggle. | Generic programmer rectangles + Raylib default bitmap font; stale `v0.1` label; footer stuck on `WASD`; no animated bot-demo background; no map/mode/bot selector; no volume/video/key-remap screens. | Crisp pixel font, live animated bot battle behind menu, Map/Mode/Bot selector, dynamic preset-aware HUD, full Settings screen (audio/video/remapping), Flash-style Scoreboard. |
| 7 | **Audio & Music** | **5.5 / 10** | All 71 original Flash SFX loaded, slow-motion pitch shift, sound alias pooling. | `MenuMusic` & `AmbientMusic` loaded into memory but **never played**; `PlaySoundAt(x, y)` ignores position (no stereo pan / attenuation); 3-alias cap clips during chain explosions; no SFX/Music volume sliders. | Play Menu & Arena music with slowmo/crossfade, add X-axis stereo pan & distance falloff, raise alias pool to 6–8, wire SFX/Music sliders. |
| 8 | **Content, Maps & Bot AI** | **3.0 / 10** | All 8 characters, 18 weapons, highly faithful `Storage` map. | **Biggest project gap:** only **1 map** (`storage.json`) extracted out of all original maps/stages; **0% Bot AI / `PathGrid`** in C# (`IsBot` is unimplemented); no Stage, Survival, Challenge, or 1P vs Bots modes. | Port `PathGrid.as` + full `BotAI` (unlocks 1P vs Bots, Stage, Survival & Bot Arena); extract all remaining maps via `gen-map.mjs`; implement Stage & Survival wave rules. |
| 9 | **Multiplayer & Netcode** | **6.5 / 10** | Authoritative LiteNetLib UDP, headless `Superfighters.Server`, LAN broadcast discovery, Radmin VPN / Direct IP, `ContentHash` check, latency/loss simulation tests. | No client-side prediction/reconciliation (feels sluggish above ~60 ms RTT); no lobby chat/ready-kick/spectator; no automatic mod transfer from host. | Add lightweight client prediction + reconciliation, adaptive jitter buffer, lobby chat & kick, spectator/reconnect support, and automatic mod pack sync. |
| 10 | **Testing, Telemetry & Mods** | **7.5 / 10** | 52/52 Release tests, 6-gate `verify-v01.ps1`, `AutoFlush` JSONL telemetry, `.sfrep` replays, F9 Bug Marker, JSON mod loader. | No synced video capture or clip slicer; Flash v1 logs only 1 human player; no large-scale Bot-vs-Bot soak harness; `mods/` lacks sample mod, hot-reload, and visual map editor. | Ship **Telemetry & Video Lab v2 + Bot Arena** (this plan) → **9.5/10**; add sample mod + Mod Manager UI + Visual Map Editor in v0.3 → **10/10**. |

### Milestone Path from **6.25 → 10.0 / 10**
- **v0.1.6 (`telemetry-video-v2.md` — Next):** Telemetry + Auto-Video Lab v2 + Flash/C# Bot Arena + Weapon Sockets/Aim/Dive-Grab/Elevator/Frame-Spike fixes + Dual Jump-Kick → **~7.7 / 10**
- **v0.2 (Full Content & AI):** Complete `PathGrid` + `BotAI`, all original maps & hazards extracted via `gen-map.mjs`, Versus Bots / Stage / Survival modes, Menu & Arena Music + Stereo Pan → **~8.9 / 10**
- **v0.3 (10/10 Polish & Modding Ecosystem):** Stylized Pixel-Art UI + Animated Menu Demo + Full Settings/Remap, Client Prediction/Reconciliation + Lobby Chat + Auto Mod Sync, Sample Mod + Mod Manager + Visual Map Editor → **10.0 / 10**
