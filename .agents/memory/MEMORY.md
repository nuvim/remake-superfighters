# Memory Index

## User
- [user] PT-BR communication, Windows 11/PowerShell, Classic Flash controls default, local/Radmin VPN + moddability focus → user-preferences.md

## Project
- [project] Always create a new dedicated branch for major code changes (`feat/v017-flash-deep-parity` active — v0.1.7 verified & delivered) → project-conventions.md
- [project] `decompiled/` (5,591 files) and `reference/superfighters.swf` are strictly read-only; no Raylib-cs outside Client → project-conventions.md
- [project] Local .NET 8 SDK at `%LOCALAPPDATA%\Microsoft\dotnet`; verify via `scripts/verify-v01.ps1` → project-conventions.md
- [project] C# (.NET 8) + Raylib-cs + LiteNetLib + Box2DFlash 2.0 1:1 (24Hz sim / 60FPS render) + live Flash telemetry via FFDec/Ruffle → tech-decisions.md
- [project] Supports Antigravity, Claude Code, and Gemini CLI; SemVer metadata / CalVer toolkit releases → project-conventions.md

## Reference
- [reference] v0.1.5, v0.1.6 & v0.1.7 full 35.8k-LOC Flash AS3 parity audit (38 discrepancies: controls schema, 90%/50% roll/dive dodge, grenade octagon/restitution/cooking, kick impulse, fire Rank1→2, portals InverseX, slowmo 1.2x, gibs, spawns, music) → flash-parity-findings.md
