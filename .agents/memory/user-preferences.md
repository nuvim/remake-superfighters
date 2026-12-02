---
type: user
created: 2026-07-18
updated: 2026-12-01
---

# User Preferences

## Environment & Language
- OS: Windows 11, Shell: PowerShell
- Communication language: Brazilian Portuguese (PT-BR), concise and direct
- Code identifiers & comments: English

## Superfighters Remake Preferences
- Primary goals: play with friends (local + online via LAN / Radmin VPN) and easily mod/extend (add maps, weapons, characters)
- Default control scheme: **Classic Flash** (`P1` Arrows + `N/M/,/.`, `UP=Jump`, `DOWN=Kneel/Roll/Dive`, double-tap Sprint, auto-pickup + `DOWN+N` swap; `P2` `WASD` + `1/2/3/4`), with an optional Modern WASD preset toggle in menu
- Quality expectations: automated tests + live telemetry logging + visual verification before delivery; faithful 1:1 recreation of original Flash feel (no arbitrary inventions)
- Gameplay feedback (v0.1.5):
  - Loves the remake's jump-kick ("voadora") post-hit recoil feel → keep `RemakeEnhanced` as default, AND preserve `ClassicFlash` kick implemented in code behind a toggle for future use.
  - Shooting/aiming: strictly 1:1 with original Flash (hold `M` aim, release `M` fire while keeping aim angle alive via `BackToIdleTimer = 6`, exact barrel sockets + white aim square).
  - Telemetry & video capture: auto-record video from launch (including menus!) for both Flash and Remake, plus large-scale Bot-vs-Bot automated arena testing via scripts.
  - Far-future vision (deferred until much later versions): let an AI agent directly play both original Flash Superfighters and the Remake to compare gameplay feel side-by-side.
