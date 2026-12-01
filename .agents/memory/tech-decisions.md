---
type: project
created: 2026-07-18
updated: 2026-12-01
---

# Technical Decisions

## Superfighters Remake Stack (v0.1+)
- Language & Runtime: C# (.NET 8)
- Rendering & Audio: `Raylib-cs` (isolated in `Superfighters.Client` only)
- Networking: `LiteNetLib` UDP (LAN discovery + direct IP / Radmin VPN host-client + headless `Superfighters.Server`)
- Physics & Simulation: 1:1 port of `Box2DFlash 2.0` + analytical `HitMask2D`, fixed 24 Hz simulation tick with 60 FPS client rendering
- Data & Modding: JSON content packs under `content/base/` + mod override layer in `mods/`

## Live Flash Telemetry Calibration Pipeline
- Tooling installed locally: `tools/ffdec/ffdec-cli.exe` + `C:\Program Files\ruffle\bin\ruffle.exe` + Python 3
- `tools/oracle/make_telemetry_swf.py` bypasses Y8/ID.NET sitelock (`MainTimeline.frame1` waits for `framesLoaded >= 6`, initializes `IDI.idnetUpdates = new Array()`, jumps to frame 6) and injects `REC|...` trace hooks across 9 AS3 classes without altering gameplay.
- `tools/oracle/record_flash_session.ps1` + `parse_flash_capture.py` capture human play sessions into `logs/flash_capture_*.jsonl`, `logs/flash_capture_summary.md`, and replay fixtures (`logs/flash_capture_latest_fixture.json`).

## AG Kit Metadata
- Component metadata uses SemVer while the toolkit release keeps CalVer.
- `manifest.json` and `manifest.lock.json` must remain synchronized with component frontmatter.
