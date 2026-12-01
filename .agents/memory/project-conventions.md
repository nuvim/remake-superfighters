---
type: project
created: 2026-05-25
updated: 2026-12-01
---

# Project Conventions

## Git Workflow
- Always create a new dedicated branch for major code changes.
- Active branches: `feat/csharp-remake` (v0.1 baseline, HEAD `5929b4a`), `feat/v015-flash-parity` (Phase A committed at `8358832`).

## Sacred Read-Only Assets
- NEVER modify or delete anything inside `decompiled/` (must remain 5,591 files, clean `git diff`).
- NEVER modify `reference/superfighters.swf` directly; FFDec patches always write to temporary gitignored outputs in `tools/oracle/`.

## Architecture & Build Rules
- Strict headless separation: `Superfighters.Physics`, `Superfighters.Content`, `Superfighters.Core`, `Superfighters.Net`, and `Superfighters.Server` must NEVER reference `Raylib-cs`.
- Local .NET 8 SDK location on this machine: `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe` (set `DOTNET_ROOT=$env:LOCALAPPDATA\Microsoft\dotnet`).
- Verification gate: `scripts/verify-v01.ps1` must exit 0 (0 warnings, all xUnit Release tests passing, `--smoke-test` 0 missing sprites/sounds, portable `win-x64` verified).

## Supported AI platforms (Fork)
- This kit is designed to empower both Google Antigravity and Claude Code (claude.ai/code), as well as Gemini CLI.
- Skills and agents conform to portable Markdown + YAML frontmatter contracts for maximum cross-runtime capability.
