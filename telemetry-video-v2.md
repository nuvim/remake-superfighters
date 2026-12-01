# Telemetry & Video Lab v2 + v0.1.6 Parity Fixes

> **Project Type:** Desktop Game (C# / .NET 8 + Raylib-cs + LiteNetLib + Box2DFlash 2.0 + Flash SWF Oracle)
> **Base Branch:** `feat/v015-flash-parity` → next implementation branch: `feat/v016-telemetry-video-v2`
> **Sacred Constraints:** Never modify `decompiled/` (5,591 files) or `reference/superfighters.swf`. Zero `Raylib-cs` references outside `Superfighters.Client`.

---

## 1. Overview & Motivation

During live v0.1.5 playtesting (`publish/Superfighters-v0.1.5-win-x64/logs/session_20261201_215746_649.jsonl`, 1,102 events + 2 screenshots), four concrete issues were surfaced:

1. **Aim resets after every shot (`Player.Combat.cs:411`):** `RangedUp()` erroneously sets `_cancelAimingAsap = true`, forcing `State.Aiming = false` right after firing. In Flash (`Player.as:6264-6279`), `RangedUp()` sets `BackToIdleTimer = 6` and calls `FireWeapon()` **without** dropping aim, keeping `CurrentAimAngle` stable across consecutive shots.
2. **Dive-Grab misalignment (Screenshot 1):** Grabbed victim stays upright instead of rotating via `DOLL.rotation = -HelpRotation` (`PlayerAnimation.as:611-616`), diver does not freeze its `DIVE` frame on grab (`_grabbed_player_updated` in `PlayerAnimation.as:509-555`), and Z-order swap (`Player.as:5935-5938`) is missing.
3. **Elevator stance & Slow-Mo pickup visuals (Screenshot 2):** Player feet gap on `ELEVATOR` platform + light halo/box around `pickup_slowmo`.
4. **573 `client/frame_spike` warnings (34–63 ms):** Observed on Intel HD 620 during live play; current telemetry lacks per-phase frame timing (`simMs` / `renderMs` / `presentMs` / `gcGen0`) to isolate the bottleneck.

Additionally, **both Flash and Remake telemetry need synchronized video + richer event/physics capture** so extended Flash play sessions (Stage, Versus, Survival) can be inspected both numerically (tick-accurate JSONL) and visually (24/30fps MP4 clips + auto-extracted frame strips anchored to exact tick numbers).

---

## 2. Success Criteria

- [ ] **Flash Recorder v2:** Single command (`tools/oracle/record_flash_session.ps1`) launches instrumented Flash SWF in Ruffle + records synced 24 fps MP4 via `ffmpeg 8.1` with on-screen `T:<tick>` watermark, capturing all players (human + bots), full aiming/firing state, dive-grab, kicks, Box2D impacts, elevators, pickups, and `F9` bookmarks.
- [ ] **Remake Recorder v2:** Unified session directory (`logs/sessions/remake_<timestamp>/`) with parity-matched JSONL events, per-phase frame profiler (`simMs`, `renderMs`, `presentMs`, `audioMs`, `gcGen0`), `F9` instant bug bundle (marker + PNG + `.sfrep` + video timestamp), and optional synced MP4 capture (`scripts/record-remake.ps1` / `F10`).
- [ ] **Automated Video + Telemetry Analyzer (`tools/oracle/analyze_session.py`):** Generates `summary.md`, slices ±2s MP4 clips and 6-frame PNG contact sheets around every `F9` bookmark, `DIVE_GRAB`, `FIRE_WEAPON`, `KICK`, `EXPLOSION`, and `ANOMALY`, directly readable by Antigravity.
- [ ] **Side-by-Side Parity Diff (`tools/oracle/compare_sessions.py`):** Compares Flash vs Remake kinematics, shooting cadence, dive-grab, collisions, and item durability into a ranked discrepancy report.
- [ ] **v0.1.6 Bugfixes Verified:** Aim persistence, Dive-Grab rotation/freeze/Z-order, Elevator/Slow-Mo visuals, and frame-spike root cause all fixed, covered by new unit/parity tests, visually audited, and verified by `scripts/verify-v01.ps1`.

---

## 3. Tech Stack & Rationale

| Component | Choice | Rationale |
| :--- | :--- | :--- |
| **Flash Instrumentation** | `tools/oracle/make_telemetry_swf.py` (`ffdec-cli` + AS3 patches) | Already proven in v0.1.5; leaves `reference/superfighters.swf` & `decompiled/` 100% untouched. |
| **Synced Video Capture** | Local **`ffmpeg 8.1`** (`gdigrab` HWND/title capture, H.264 `libx264 -preset veryfast -crf 23 -pix_fmt yuv420p`) | Already installed on machine; 24 fps matches Flash tick rate 1:1 (~1–2 MB/min); native `.mp4` readable directly by Antigravity `read_file`. |
| **Zero-Drift Sync** | On-screen SWF/Raylib `T:<tick>` HUD watermark + `session_manifest.json` UTC offset | Eliminates audio/video start-latency ambiguity — any video frame unambiguously identifies its exact JSONL tick. |
| **Clip & Sheet Extractor** | Python (`tools/oracle/analyze_session.py` invoking `ffmpeg`/`ffprobe`) | Automatically turns long play sessions (10–30 min) into bite-sized 4-second clips & PNG grids for fast root-cause analysis. |
| **Remake Profiler** | `System.Diagnostics.Stopwatch` + `GC.CollectionCount(0)` in `Superfighters.Client` | Zero-allocation phase breakdown keeping `Superfighters.Core` 100% headless. |

---

## 4. File Structure (Planned Additions & Modifications)

```text
tools/oracle/
├── make_telemetry_swf.py        # [MODIFY] v2 hooks: all players, HUD tick watermark, shooting/grab/contact/elevator/kick/F9
├── record_flash_session.ps1     # [MODIFY] Launches Ruffle + synced ffmpeg MP4 capture into logs/sessions/flash_<ts>/
├── parse_flash_capture.py       # [MODIFY] Parses v2 schema + writes session_manifest.json & telemetry.jsonl
├── analyze_session.py           # [NEW]    Unified Flash/Remake analyzer -> summary.md + auto clips/*.mp4 + sheets/*.png
└── compare_sessions.py          # [NEW]    Flash vs Remake parity diff generator -> parity_diff_report.md

scripts/
└── record-remake.ps1            # [NEW]    Launches Superfighters.exe + synced ffmpeg MP4 capture into logs/sessions/remake_<ts>/

src/Superfighters.Core/
├── Telemetry/TelemetryLogger.cs # [MODIFY] Session folder layout, frame-phase stats, unified v2 event helpers
├── Players/Player.Combat.cs     # [MODIFY] v2 shoot/aim/kick telemetry + Aim persistence fix (remove _cancelAimingAsap on RangedUp)
├── Players/Player.Movement.cs   # [MODIFY] v2 dive/grab/elevator/roll telemetry + GrabRotation & Z-order data
├── Players/PlayerAnimation.cs   # [MODIFY] Freeze DIVE frame when GrabbedPlayer == true; expose GrabRotation
└── Snapshots/WorldSnapshot.cs   # [MODIFY] Sync GrabRotation, GrabbedPlayerNr, GrabbedByPlayer

src/Superfighters.Client/
├── Program.cs                   # [MODIFY] Frame-phase Stopwatch profiler, F8 tick watermark, F9 bundle w/ timestamp, F10 video toggle
└── Rendering/FlashSpriteRenderer.cs # [MODIFY] GRABBED DOLL rotation, diver-on-top Z-order, elevator/pickup_slowmo visual fixes

tests/Superfighters.Tests/
└── FlashParityCaptureTests.cs   # [MODIFY] Add aim-persistence, dive-grab rotation/freeze, elevator & telemetry v2 tests
```

---

## 5. Task Breakdown

### Phase 1 — Flash Telemetry v2 + Synced Video Lab
- [ ] **T1.1 — Upgrade SWF Instrumentation (`make_telemetry_swf.py`):**
  - *Agent / Skills:* `@game-developer` (`@clean-code`, `@python-patterns`)
  - *INPUT:* `decompiled/scripts/scripts/Code/` AS3 sources (read-only) + `tools/oracle/make_telemetry_swf.py`
  - *OUTPUT:* Playable `telemetry_superfighters.swf` emitting: (a) tiny top-left `T:<tick> LVL:<id>` HUD watermark, (b) per-tick telemetry for human + bots (`P`), (c) full combat/physics events (`RANGED_DOWN/UP`, `FIRE_WEAPON`, `AIM_ABORT`, `DIVE_GRAB`, `GRAB_DROP`, `KICK`, `CONTACT_IMPACT`, `ELEVATOR_STAND`, `WEAPON_PICKUP/SWAP/DROP`, `POWERUP`, `FALL`, `KNOCKDOWN`, `F9` bookmark), and (d) adaptive dynamic body snapshots (moving/burning/elevators at 6 Hz).
  - *VERIFY:* `python tools/oracle/make_telemetry_swf.py` exits `0`; 5s Ruffle smoke run emits `REC|P|`, `REC|EVT|`, and visible `T:` HUD without errors; `git diff decompiled/ reference/` is empty.

- [ ] **T1.2 — Synced FFmpeg Video Wrapper (`record_flash_session.ps1` + `parse_flash_capture.py`):**
  - *Agent / Skills:* `@game-developer` (`@powershell-windows`, `@python-patterns`)
  - *INPUT:* Ruffle process + `ffmpeg 8.1` (`gdigrab`)
  - *OUTPUT:* Creates `logs/sessions/flash_<timestamp>/` containing `video.mp4` (24 fps, cropped to Ruffle window), `raw.log`, `telemetry.jsonl`, `session_manifest.json` (UTC sync timestamps + map/mode metadata), and `summary.md`. Includes `-NoVideo` fallback switch.
  - *VERIFY:* Run `record_flash_session.ps1 -TimeoutSeconds 8`; verify `video.mp4` (`ffprobe` > 0 frames, 24 fps) + non-empty `telemetry.jsonl` + valid `session_manifest.json`.

- [ ] **T1.3 — Auto Clip Slicer & Keyframe Sheet Extractor (`analyze_session.py`):**
  - *Agent / Skills:* `@game-developer` (`@python-patterns`, `@clean-code`)
  - *INPUT:* Any `logs/sessions/<session_id>/` (Flash or Remake)
  - *OUTPUT:* Generates `clips/<idx>_<event>_t<tick>.mp4` (±2s) and `sheets/<idx>_<event>_t<tick>.png` (6-frame strip at 0.15s spacing) for every `BOOKMARK` (`F9`), `DIVE_GRAB`, `FIRE_WEAPON` burst, `KICK`, `EXPLOSION`, and `ANOMALY`, plus markdown index linking events to clips.
  - *VERIFY:* Run `python tools/oracle/analyze_session.py <session_dir>` on a test capture; open generated `.png` sheet and `.mp4` clip with `read_file` to confirm readable `T:<tick>` watermark and crisp frames.

### Phase 2 — C# Remake Telemetry v2 + Frame Profiler + Video Capture
- [ ] **T2.1 — Unified Telemetry v2 & Frame-Phase Profiler (`TelemetryLogger.cs`, `Program.cs`, `Player.*.cs`):**
  - *Agent / Skills:* `@game-developer` (`@clean-code`, `@performance-profiling`)
  - *INPUT:* `TelemetryLogger.cs`, `GameSimulation.cs`, `Program.cs`
  - *OUTPUT:* Session folder `logs/sessions/remake_<timestamp>/`; unified v2 events matching Flash (`ranged_down/up`, `aim_state`, `dive_grab`, `grab_drop`, `kick`, `contact_impact`, `elevator_stand`, periodic/ring-buffered `player_tick`); per-phase timing (`simMs`, `renderMs`, `presentMs`, `audioMs`, `gcGen0`) logged on spikes & summarized in `latest_summary.md`; `F8` tick watermark HUD; `F9` instant bug bundle with video timestamp.
  - *VERIFY:* `dotnet test -c Release` passes; `--smoke-test` produces unified `telemetry.jsonl` + `latest_summary.md` with frame-phase breakdown and `0` Watchdog errors.

- [ ] **T2.2 — Remake Synced Video Recorder (`scripts/record-remake.ps1` + optional `F10` toggle):**
  - *Agent / Skills:* `@game-developer` (`@powershell-windows`)
  - *INPUT:* `Superfighters.exe` window + `ffmpeg 8.1`
  - *OUTPUT:* Launches Remake with `F8` watermark enabled and records `logs/sessions/remake_<timestamp>/video.mp4` (30 fps) synchronized with `session_manifest.json` + `telemetry.jsonl`.
  - *VERIFY:* 8-second test run generates readable `video.mp4` + `telemetry.jsonl` consumable by `analyze_session.py`.

### Phase 3 — Side-by-Side Parity Diff Engine
- [ ] **T3.1 — Flash vs Remake Comparison Tool (`tools/oracle/compare_sessions.py`):**
  - *Agent / Skills:* `@game-developer` (`@python-patterns`, `@testing-patterns`)
  - *INPUT:* One Flash session folder + one Remake session folder (or deterministic headless replay)
  - *OUTPUT:* `logs/parity_diff_report.md` ranking deltas across: shooting/aiming cadence & angle retention, dive-grab rotation & offsets, jump-kick velocity/recoil, elevator stance Y-offset, item durability, and collision clearances, linked to clip paths.
  - *VERIFY:* Run against a captured Flash session + Remake session and inspect generated markdown diff table.

### Phase 4 — v0.1.6 Bugfix Pass (Evidence-Driven from Live Telemetry + Video)
- [ ] **T4.1 — Fix Aim Persistence & Firing Parity (`Player.Combat.cs`, `PlayerState.cs`):**
  - *Agent / Skills:* `@game-developer` (`@systematic-debugging`, `@tdd-workflow`)
  - *INPUT:* `Player.as:6236-6279, 6465-6785` + Flash v2 capture
  - *OUTPUT:* Remove `_cancelAimingAsap = true` from `RangedUp()`, preserve `CurrentAimAngle` while `BackToIdleTimer > 0` across rapid shots, align full-auto/burst weapon behavior with SWF `FireSequence`.
  - *VERIFY:* Unit tests verifying aim angle retention across consecutive shots + manual/video verification.

- [ ] **T4.2 — Fix Dive-Grab Visuals & Sync (`PlayerAnimation.cs`, `WorldSnapshot.cs`, `FlashSpriteRenderer.cs`):**
  - *Agent / Skills:* `@game-developer` (`@systematic-debugging`, `@game-development`)
  - *INPUT:* `Player.as:5874-5951, 6067-6093`, `PlayerAnimation.as:509-555, 606-616` + Flash v2 dive-grab clip
  - *OUTPUT:* Sync `GrabRotation` (`-HelpRotation`) to grabbed player's `DOLL` render transform, freeze diver `DIVE` animation frame on grab (`_grabbedPlayerUpdated`), and render diver on top of grabbed opponent.
  - *VERIFY:* New `--visual-audit` dive-grab scene + unit test verifying `GrabRotation` & frame freeze.

- [ ] **T4.3 — Fix Elevator Stance, `pickup_slowmo` Halo & Frame Spikes:**
  - *Agent / Skills:* `@game-developer` (`@performance-profiling`, `@systematic-debugging`)
  - *INPUT:* Screenshot 2 + Flash v2 elevator/pickup capture + Remake Frame-Phase Profiler output
  - *OUTPUT:* Exact elevator standing surface alignment, clean `pickup_slowmo` sprite rendering, and elimination/reduction of the 34–63 ms client frame spikes.
  - *VERIFY:* `--visual-audit` elevator/pickup PNG inspection + live session showing frame spikes near 0.

---

## 6. Phase X — Final Verification Checklist

- [ ] All unit + parity tests pass in Release (`dotnet test -c Release` — 0 failures)
- [ ] `scripts/verify-v01.ps1 -Version v0.1.6` exits `0` (all 6 gates: Headless separation, Release build 0 warnings, Tests, Smoke-test 0 missing sprites/sounds, `decompiled/` 5,591 untouched, Portable win-x64 publish & run)
- [ ] End-to-end test of `record_flash_session.ps1` → `analyze_session.py` produces valid `video.mp4` + `sheets/*.png` with readable `T:<tick>` watermark
- [ ] End-to-end test of `record-remake.ps1` → `analyze_session.py` + `compare_sessions.py` produces `parity_diff_report.md`
- [ ] Visual audit screenshots confirm Aim persistence, Dive-Grab alignment, Elevator stance, and `pickup_slowmo`
- [ ] Update `.agents/memory/` & commit cleanly on dedicated branch
