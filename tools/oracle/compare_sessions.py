"""Side-by-side Parity Diff Engine comparing a Flash telemetry session against a Remake C# session.

Accepts either session directories (logs/sessions/<id>/) or direct JSONL files.
Produces logs/parity_diff_report.md ranking discrepancies across aiming/shooting,
dive-grab, kicks, elevator stance, dynamic body collisions, item durability, and performance.
"""

from __future__ import annotations

import argparse
import collections
import json
import os
import sys
from typing import Any


def resolve_jsonl(path_or_dir: str) -> tuple[str, str]:
    p = os.path.abspath(path_or_dir)
    if os.path.isdir(p):
        cand = os.path.join(p, "telemetry.jsonl")
        if os.path.exists(cand):
            return cand, p
        for name in sorted(os.listdir(p)):
            if name.endswith(".jsonl"):
                return os.path.join(p, name), p
        raise FileNotFoundError(f"No .jsonl found inside {p}")
    return p, os.path.dirname(p)


def load_jsonl(path: str) -> list[dict[str, Any]]:
    out: list[dict[str, Any]] = []
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                out.append(json.loads(line))
            except json.JSONDecodeError:
                pass
    return out


def summarize_flash(records: list[dict[str, Any]]) -> dict[str, Any]:
    evts = [r for r in records if r.get("type") == "EVT"]
    plrs = [r for r in records if r.get("type") == "PLR"]
    ranged_up = [e for e in evts if e.get("event") == "RANGED_UP"]
    fires = [e for e in evts if e.get("event") == "FIRE_WEAPON"]
    aim_aborts = [e for e in evts if e.get("event") == "AIM_ABORT"]
    dives = [e for e in evts if e.get("event") == "DIVE_START"]
    grabs = [e for e in evts if e.get("event") == "DIVE_GRAB"]
    kicks = [e for e in evts if e.get("event") == "KICK"]
    elevs = [e for e in evts if e.get("event") == "ELEVATOR_STAND"]
    impacts = [e for e in evts if e.get("event") == "CONTACT_IMPACT"]
    explosions = [r for r in records if r.get("type") == "EXPLOSION"]
    destroys = [r for r in records if r.get("type") == "ITEM_DESTROY"]

    # Measure immediate aim aborts within <=2 ticks of RANGED_UP
    abort_ticks = {(a.get("player"), a.get("tick")) for a in aim_aborts}
    immediate_resets = sum(
        1
        for u in ranged_up
        if any((u.get("player"), u.get("tick", 0) + dt) in abort_ticks for dt in (0, 1, 2))
    )

    elev_dy = [e["elevY"] - e["y"] for e in elevs] if elevs else []
    dive_vx = [abs(d["vx"]) for d in dives] if dives else []
    dive_vy = [d["vy"] for d in dives] if dives else []
    weapons_sockets: dict[str, dict[str, Any]] = {}
    for f in fires:
        w = f.get("weapon", "?")
        if w not in weapons_sockets:
            weapons_sockets[w] = {
                "animWpn": f.get("animWpn"),
                "fireCenter": f.get("fireCenter"),
                "lazerCenter": f.get("lazerCenter"),
                "aimPosition": f.get("aimPosition"),
            }

    return {
        "totalRecords": len(records),
        "playerTicks": len(plrs),
        "rangedUpCount": len(ranged_up),
        "shotsFired": len(fires) or sum(1 for r in records if r.get("type") == "PROJ"),
        "aimAborts": len(aim_aborts),
        "immediateAimResetRate": (immediate_resets / len(ranged_up)) if ranged_up else None,
        "dives": len(dives),
        "diveAvgAbsVx": sum(dive_vx) / len(dive_vx) if dive_vx else None,
        "diveAvgVy": sum(dive_vy) / len(dive_vy) if dive_vy else None,
        "diveGrabs": len(grabs),
        "kicks": len(kicks),
        "elevatorSamples": len(elevs),
        "elevatorAvgDy": sum(elev_dy) / len(elev_dy) if elev_dy else None,
        "contactImpacts": len(impacts),
        "explosions": len(explosions),
        "objectsDestroyed": len(destroys),
        "weaponSockets": weapons_sockets,
    }


def summarize_remake(records: list[dict[str, Any]]) -> dict[str, Any]:
    ranged_up = [r for r in records if r.get("EventType") == "ranged_up"]
    shots = [r for r in records if r.get("EventType") == "shot_fired"]
    aim_aborts = [r for r in records if r.get("EventType") == "aim_abort"]
    dives = [r for r in records if r.get("EventType") == "dive_start"]
    grabs = [r for r in records if r.get("EventType") == "dive_grab"]
    kicks = [r for r in records if r.get("EventType") in ("kick", "kick_hit")]
    elevs = [r for r in records if r.get("EventType") == "elevator_stand"]
    impacts = [r for r in records if r.get("EventType") == "contact_impact"]
    explosions = [r for r in records if r.get("EventType") == "explosion_triggered"]
    destroys = [r for r in records if r.get("EventType") == "object_destroyed"]
    anomalies = [r for r in records if r.get("Category") == "anomaly"]
    profiles = [r.get("Data") or {} for r in records if r.get("EventType") == "frame_profile"]
    spikes = [r for r in records if r.get("EventType") == "frame_spike" or (r.get("EventType") == "frame_profile" and (r.get("Data") or {}).get("spike"))]

    cancel_queued = sum(1 for s in shots if (s.get("Data") or {}).get("cancelAimQueued") is True)
    elev_dy = [
        float((e.get("Data") or {}).get("elevY", 0)) - float(e.get("Y", 0))
        for e in elevs
        if e.get("Y") is not None and (e.get("Data") or {}).get("elevY") is not None
    ]
    dive_vx = [abs(float((d.get("Data") or {}).get("vx", 0))) for d in dives]
    dive_vy = [float((d.get("Data") or {}).get("vy", 0)) for d in dives]

    return {
        "totalRecords": len(records),
        "playerTicks": sum(1 for r in records if r.get("EventType") == "player_tick"),
        "rangedUpCount": len(ranged_up),
        "shotsFired": len(shots),
        "aimAborts": len(aim_aborts),
        "immediateAimResetRate": (cancel_queued / len(shots)) if shots else None,
        "dives": len(dives),
        "diveAvgAbsVx": sum(dive_vx) / len(dive_vx) if dive_vx else None,
        "diveAvgVy": sum(dive_vy) / len(dive_vy) if dive_vy else None,
        "diveGrabs": len(grabs),
        "kicks": len(kicks),
        "elevatorSamples": len(elevs),
        "elevatorAvgDy": sum(elev_dy) / len(elev_dy) if elev_dy else None,
        "contactImpacts": len(impacts),
        "explosions": len(explosions),
        "objectsDestroyed": len(destroys),
        "anomalies": len(anomalies),
        "frameSpikes": len(spikes),
        "avgPresentMs": (sum(float(p.get("presentMs", 0)) for p in profiles) / len(profiles)) if profiles else None,
        "avgRenderMs": (sum(float(p.get("renderMs", 0)) for p in profiles) / len(profiles)) if profiles else None,
    }


def fmt(val: Any, suffix: str = "") -> str:
    if val is None:
        return "-"
    if isinstance(val, float):
        return f"{val:.2f}{suffix}"
    return f"{val}{suffix}"


def build_diff_report(flash_path: str, flash_dir: str, remake_path: str, remake_dir: str, fl: dict[str, Any], rm: dict[str, Any]) -> str:
    findings: list[tuple[str, str]] = []

    if fl["immediateAimResetRate"] is not None and rm["immediateAimResetRate"] is not None:
        if rm["immediateAimResetRate"] - fl["immediateAimResetRate"] > 0.25:
            findings.append(
                ("HIGH", f"Remake resets aim after shooting ({rm['immediateAimResetRate']*100:.0f}%) vs Flash ({fl['immediateAimResetRate']*100:.0f}%).")
            )
    elif rm["immediateAimResetRate"] is not None and rm["immediateAimResetRate"] > 0.5:
        findings.append(("HIGH", f"Remake queued aim-cancel on {rm['immediateAimResetRate']*100:.0f}% of shots (Flash keeps aim open during BackToIdleTimer=6)."))

    if fl["diveAvgAbsVx"] is not None and rm["diveAvgAbsVx"] is not None:
        dvx = abs(fl["diveAvgAbsVx"] - rm["diveAvgAbsVx"])
        if dvx > 0.25:
            findings.append(("MEDIUM", f"Dive init |vx| differs: Flash={fl['diveAvgAbsVx']:.2f} vs Remake={rm['diveAvgAbsVx']:.2f}."))

    if fl["elevatorAvgDy"] is not None and rm["elevatorAvgDy"] is not None:
        edy = abs(fl["elevatorAvgDy"] - rm["elevatorAvgDy"])
        if edy > 1.5:
            findings.append(("MEDIUM", f"Elevator stance Y-offset differs by {edy:.2f}px (Flash={fl['elevatorAvgDy']:.2f}, Remake={rm['elevatorAvgDy']:.2f})."))

    if rm["frameSpikes"] > 10:
        findings.append(
            ("HIGH", f"Remake logged {rm['frameSpikes']} frame spikes (>33.3ms); avg renderMs={fmt(rm['avgRenderMs'])}, presentMs={fmt(rm['avgPresentMs'])}.")
        )
    if rm["anomalies"] > 0:
        findings.append(("HIGH", f"Remake Watchdog reported {rm['anomalies']} simulation anomalies."))

    lines: list[str] = [
        "# Flash vs Remake Side-by-Side Parity Diff Report",
        "",
        f"- **Flash Source:** `{flash_path}`",
        f"- **Remake Source:** `{remake_path}`",
        "",
        "## Ranked Discrepancies & Action Items",
    ]
    if not findings:
        lines.append("- No major metric discrepancies detected in the sampled metrics (inspect video sheets/clips for visual alignment).")
    else:
        for sev, msg in findings:
            lines.append(f"- **[{sev}]** {msg}")
    lines.append("")

    lines.extend(
        [
            "## Metric Comparison Table",
            "| Metric | Flash Original | Remake C# |",
            "|---|---:|---:|",
            f"| Total Telemetry Records | {fl['totalRecords']} | {rm['totalRecords']} |",
            f"| Sampled Player Ticks | {fl['playerTicks']} | {rm['playerTicks']} |",
            f"| Shots Fired | {fl['shotsFired']} | {rm['shotsFired']} |",
            f"| Post-Shot Aim Reset Rate | {fmt(fl['immediateAimResetRate'] * 100 if fl['immediateAimResetRate'] is not None else None, '%')} | {fmt(rm['immediateAimResetRate'] * 100 if rm['immediateAimResetRate'] is not None else None, '%')} |",
            f"| Dives (`avg |vx|`, `avg vy`) | {fl['dives']} ({fmt(fl['diveAvgAbsVx'])}, {fmt(fl['diveAvgVy'])}) | {rm['dives']} ({fmt(rm['diveAvgAbsVx'])}, {fmt(rm['diveAvgVy'])}) |",
            f"| Dive-Grabs | {fl['diveGrabs']} | {rm['diveGrabs']} |",
            f"| Kicks / Jump-Kicks | {fl['kicks']} | {rm['kicks']} |",
            f"| Elevator Stance `elevY - playerY` | {fmt(fl['elevatorAvgDy'], ' px')} ({fl['elevatorSamples']}x) | {fmt(rm['elevatorAvgDy'], ' px')} ({rm['elevatorSamples']}x) |",
            f"| Box2D Contact Impacts (`>=2.0`) | {fl['contactImpacts']} | {rm['contactImpacts']} |",
            f"| Explosions | {fl['explosions']} | {rm['explosions']} |",
            f"| Objects Destroyed | {fl['objectsDestroyed']} | {rm['objectsDestroyed']} |",
            f"| Remake Frame Spikes (>33.3ms) | - | {rm['frameSpikes']} (render={fmt(rm['avgRenderMs'], 'ms')}, present={fmt(rm['avgPresentMs'], 'ms')}) |",
            f"| Remake Watchdog Anomalies | - | {rm['anomalies']} |",
            "",
        ]
    )

    if fl["weaponSockets"]:
        lines.append("## Flash Live Weapon Socket Ground Truth")
        lines.append("| Weapon | ANIM_WPN | FIRE_CENTER | LAZER_CENTER | AIM_POSITION |")
        lines.append("|---|---|---|---|---|")
        for w, s in sorted(fl["weaponSockets"].items()):
            lines.append(f"| `{w}` | `{s['animWpn']}` | `{s['fireCenter']}` | `{s['lazerCenter']}` | `{s['aimPosition']}` |")
        lines.append("")

    # Link session indexes if available
    fl_idx = os.path.join(flash_dir, "analysis_index.md")
    rm_idx = os.path.join(remake_dir, "analysis_index.md")
    lines.append("## Visual Clip Indexes")
    lines.append(f"- Flash Clips/Sheets: `{fl_idx}`" if os.path.exists(fl_idx) else "- Flash Clips/Sheets: *(run analyze_session.py on Flash session)*")
    lines.append(f"- Remake Clips/Sheets: `{rm_idx}`" if os.path.exists(rm_idx) else "- Remake Clips/Sheets: *(run analyze_session.py on Remake session)*")
    lines.append("")

    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description="Compare a Flash telemetry session vs a Remake telemetry session.")
    parser.add_argument("flash_session", help="Flash session directory or telemetry.jsonl")
    parser.add_argument("remake_session", help="Remake session directory or telemetry.jsonl")
    parser.add_argument("--out", default="logs/parity_diff_report.md", help="Output markdown path")
    args = parser.parse_args()

    fl_jsonl, fl_dir = resolve_jsonl(args.flash_session)
    rm_jsonl, rm_dir = resolve_jsonl(args.remake_session)

    fl_summary = summarize_flash(load_jsonl(fl_jsonl))
    rm_summary = summarize_remake(load_jsonl(rm_jsonl))

    report = build_diff_report(fl_jsonl, fl_dir, rm_jsonl, rm_dir, fl_summary, rm_summary)
    out_path = os.path.abspath(args.out)
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", encoding="utf-8") as f:
        f.write(report)

    print(f"[OK] Parity diff report written to: {out_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
