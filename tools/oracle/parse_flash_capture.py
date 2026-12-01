"""Parse raw Ruffle trace logs from telemetry_superfighters.swf into JSONL,
a human-readable calibration summary, and a replay fixture for C# parity tests.
"""

from __future__ import annotations

import argparse
import collections
import json
import os
import re
import sys
from typing import Any

ANSI_RE = re.compile(r"\x1b\[[0-9;]*m")
KEY_BITS = [
    (0, "UP"),
    (1, "DOWN"),
    (2, "LEFT"),
    (3, "RIGHT"),
    (4, "MELEE"),
    (5, "FIRE"),
    (6, "THROW"),
    (7, "POWERUP"),
    (8, "JUMP"),
    (9, "KNEEL"),
    (10, "SPRINT"),
]


def decode_keys(mask: int) -> list[str]:
    return [name for bit, name in KEY_BITS if (mask & (1 << bit)) != 0]


def safe_float(val: str, default: float = 0.0) -> float:
    try:
        return float(val)
    except (ValueError, TypeError):
        return default


def safe_int(val: str, default: int = 0) -> int:
    try:
        return int(float(val))
    except (ValueError, TypeError):
        return default


def parse_kv(parts: list[str]) -> dict[str, Any]:
    out: dict[str, Any] = {}
    for p in parts:
        if "=" in p:
            k, v = p.split("=", 1)
            if re.fullmatch(r"-?\d+", v):
                out[k] = int(v)
            elif re.fullmatch(r"-?\d+\.\d+", v):
                out[k] = float(v)
            else:
                out[k] = v
    return out


def parse_near_body(token: str) -> dict[str, Any] | None:
    if not token or token == "-":
        return None
    fields = token.split(":")
    if len(fields) < 9:
        return None
    return {
        "id": safe_int(fields[0]),
        "class": fields[1],
        "x": safe_float(fields[2]),
        "y": safe_float(fields[3]),
        "dx": safe_float(fields[4]),
        "dy": safe_float(fields[5]),
        "w": safe_float(fields[6]),
        "h": safe_float(fields[7]),
        "hp": safe_float(fields[8]),
    }


def parse_rec_line(raw_line: str) -> dict[str, Any] | None:
    clean = ANSI_RE.sub("", raw_line).strip()
    idx = clean.find("REC|")
    if idx < 0:
        return None
    payload = clean[idx + 4 :]
    parts = payload.split("|")
    if not parts:
        return None

    kind = parts[0]
    if kind == "SESSION_BOOT":
        rec: dict[str, Any] = {"type": "SESSION_BOOT"}
        rec.update(parse_kv(parts[1:]))
        return rec

    if kind == "MATCH_START":
        rec = {"type": "MATCH_START"}
        rec.update(parse_kv(parts[1:]))
        return rec

    if kind == "PLR" and len(parts) >= 21:
        probes = parts[18].split(",")
        wpns = parts[19].split(",")
        keys_mask = safe_int(parts[3])
        return {
            "type": "PLR",
            "tick": safe_int(parts[1]),
            "player": safe_int(parts[2]),
            "keysMask": keys_mask,
            "keys": decode_keys(keys_mask),
            "x": safe_float(parts[4]),
            "y": safe_float(parts[5]),
            "vx": safe_float(parts[6]),
            "vy": safe_float(parts[7]),
            "scaleX": safe_int(parts[8], 1),
            "anim": parts[9],
            "frame": safe_int(parts[10]),
            "helpRot": safe_float(parts[11]),
            "wpnFrame": safe_int(parts[12]),
            "flags": parts[13],
            "aimPitch": safe_float(parts[14]),
            "hp": safe_float(parts[15]),
            "energy": safe_float(parts[16]),
            "burn": safe_float(parts[17]),
            "walkCollL": safe_int(probes[0]) if len(probes) > 0 else 0,
            "walkCollR": safe_int(probes[1]) if len(probes) > 1 else 0,
            "sideCollL": safe_int(probes[2]) if len(probes) > 2 else 0,
            "sideCollR": safe_int(probes[3]) if len(probes) > 3 else 0,
            "rangeWpn": wpns[0] if len(wpns) > 0 else "-",
            "meleeWpn": wpns[1] if len(wpns) > 1 else "-",
            "throwWpn": wpns[2] if len(wpns) > 2 else "-",
            "indWpnId": safe_int(parts[20], -1),
            "nearBody": parse_near_body(parts[21]) if len(parts) > 21 else None,
        }

    if kind == "EVT" and len(parts) >= 4:
        evt_name = parts[2]
        if evt_name == "DIVE_START" and len(parts) >= 12:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": safe_int(parts[1]),
                "player": safe_int(parts[3]),
                "x": safe_float(parts[4]),
                "y": safe_float(parts[5]),
                "vx": safe_float(parts[6]),
                "vy": safe_float(parts[7]),
                "diveSpeed": safe_float(parts[8]),
                "sprinting": safe_int(parts[9]),
                "shortDive": safe_int(parts[10]),
                "energy": safe_float(parts[11]),
            }
        if evt_name == "ROLL_START" and len(parts) >= 9:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": safe_int(parts[1]),
                "player": safe_int(parts[3]),
                "x": safe_float(parts[4]),
                "y": safe_float(parts[5]),
                "vx": safe_float(parts[6]),
                "sprinting": safe_int(parts[7]),
                "energy": safe_float(parts[8]),
            }
        return {"type": "EVT", "tick": safe_int(parts[1]), "event": evt_name, "raw": parts[3:]}

    if kind == "ITEM_DMG" and len(parts) >= 12:
        return {
            "type": "ITEM_DMG",
            "tick": safe_int(parts[1]),
            "id": safe_int(parts[2]),
            "class": parts[3],
            "dmgKind": parts[4],
            "raw": safe_float(parts[5]),
            "mult": safe_float(parts[6]),
            "hpBefore": safe_float(parts[7]),
            "hpAfter": safe_float(parts[8]),
            "indestructible": safe_int(parts[9]),
            "x": safe_float(parts[10]),
            "y": safe_float(parts[11]),
        }

    if kind == "ITEM_DESTROY" and len(parts) >= 8:
        return {
            "type": "ITEM_DESTROY",
            "tick": safe_int(parts[1]),
            "id": safe_int(parts[2]),
            "class": parts[3],
            "lastDmg": safe_int(parts[4]),
            "onFire": safe_int(parts[5]),
            "x": safe_float(parts[6]),
            "y": safe_float(parts[7]),
        }

    if kind == "EXPLOSION" and len(parts) >= 9:
        return {
            "type": "EXPLOSION",
            "tick": safe_int(parts[1]),
            "expType": parts[2],
            "x": safe_float(parts[3]),
            "y": safe_float(parts[4]),
            "powerObj": safe_float(parts[5]),
            "powerPlr": safe_float(parts[6]),
            "dmgObj": safe_float(parts[7]),
            "dmgPlr": safe_float(parts[8]),
        }

    if kind == "EFFECT" and len(parts) >= 9:
        return {
            "type": "EFFECT",
            "tick": safe_int(parts[1]),
            "effect": parts[2],
            "x": safe_float(parts[3]),
            "y": safe_float(parts[4]),
            "rot": safe_float(parts[5]),
            "sx": safe_float(parts[6]),
            "sy": safe_float(parts[7]),
            "alpha": safe_float(parts[8]),
        }

    if kind == "PROJ" and len(parts) >= 7:
        return {
            "type": "PROJ",
            "tick": safe_int(parts[1]),
            "projType": parts[2],
            "x": safe_float(parts[3]),
            "y": safe_float(parts[4]),
            "angle": safe_float(parts[5]),
            "owner": safe_int(parts[6]),
        }

    if kind == "BODIES" and len(parts) >= 3:
        bodies = []
        for entry in parts[2].split(";"):
            f = entry.split(":")
            if len(f) >= 12:
                bodies.append(
                    {
                        "id": safe_int(f[0]),
                        "class": f[1],
                        "x": safe_float(f[2]),
                        "y": safe_float(f[3]),
                        "angle": safe_float(f[4]),
                        "vx": safe_float(f[5]),
                        "vy": safe_float(f[6]),
                        "hp": safe_float(f[7]),
                        "onFire": safe_int(f[8]),
                        "drawHitBox": safe_int(f[9]),
                        "w": safe_float(f[10]),
                        "h": safe_float(f[11]),
                    }
                )
        return {"type": "BODIES", "tick": safe_int(parts[1]), "bodies": bodies}

    return {"type": kind, "raw": parts[1:]}


def build_summary_markdown(records: list[dict[str, Any]], source_log: str) -> str:
    counts = collections.Counter(r["type"] for r in records)
    matches = [r for r in records if r["type"] == "MATCH_START"]
    plr_ticks = [r for r in records if r["type"] == "PLR"]
    dives = [r for r in records if r["type"] == "EVT" and r.get("event") == "DIVE_START"]
    rolls = [r for r in records if r["type"] == "EVT" and r.get("event") == "ROLL_START"]
    item_dmgs = [r for r in records if r["type"] == "ITEM_DMG"]
    item_destroys = [r for r in records if r["type"] == "ITEM_DESTROY"]
    explosions = [r for r in records if r["type"] == "EXPLOSION"]
    effects = [r for r in records if r["type"] == "EFFECT"]
    projs = [r for r in records if r["type"] == "PROJ"]

    lines: list[str] = [
        "# Flash Original Telemetry Capture Summary",
        "",
        f"- **Source Log:** `{os.path.basename(source_log)}`",
        f"- **Total Telemetry Records:** `{len(records)}`",
        f"- **Human Player Ticks (`PLR`):** `{len(plr_ticks)}` ({len(plr_ticks) / 24.0:.1f}s @ 24Hz)",
        f"- **Matches Observed:** `{len(matches)}` (live={sum(1 for m in matches if m.get('demo') == 0)}, menuDemo={sum(1 for m in matches if m.get('demo') == 1)})",
        f"- **Dives / Rolls:** `{len(dives)}` dives / `{len(rolls)}` rolls",
        f"- **Projectiles / Explosions / Effects:** `{len(projs)}` shots / `{len(explosions)}` explosions / `{len(effects)}` effects",
        f"- **Item Damage / Destroy Events:** `{len(item_dmgs)}` hits / `{len(item_destroys)}` destructions",
        "",
    ]

    if matches:
        lines.append("## Matches")
        for i, m in enumerate(matches, 1):
            lines.append(
                f"- Match {i}: `lvl={m.get('lvl')}`, `mode={m.get('mode')}`, `players={m.get('players')}`, `demo={m.get('demo')}`"
            )
        lines.append("")

    # 1. Collision clearance near dynamic bodies (key for Screenshot 2 barrel bug)
    near_stats: dict[str, dict[str, Any]] = {}
    for r in plr_ticks:
        nb = r.get("nearBody")
        if not nb:
            continue
        # Only count side-by-side contact (not standing far above/below the object)
        if abs(nb["dy"]) > (nb["h"] * 0.5 + 8.0):
            continue
        cls = nb["class"]
        st = near_stats.setdefault(
            cls,
            {
                "samples": 0,
                "minAbsDx": 9999.0,
                "minDxWhenSideHit": 9999.0,
                "minDxWhenCover": 9999.0,
                "w": nb["w"],
                "h": nb["h"],
                "sampleTick": r["tick"],
                "sampleFlags": r["flags"],
                "sampleAnim": r["anim"],
            },
        )
        abs_dx = abs(nb["dx"])
        st["samples"] += 1
        if abs_dx < st["minAbsDx"]:
            st["minAbsDx"] = abs_dx
            st["sampleTick"] = r["tick"]
            st["sampleFlags"] = r["flags"]
            st["sampleAnim"] = r["anim"]
        if (r["sideCollL"] or r["sideCollR"]) and abs_dx < st["minDxWhenSideHit"]:
            st["minDxWhenSideHit"] = abs_dx
        if "C" in r["flags"] and abs_dx < st["minDxWhenCover"]:
            st["minDxWhenCover"] = abs_dx

    lines.append("## Dynamic Body Collision Clearances (Side-by-Side)")
    if not near_stats:
        lines.append("- No side-by-side dynamic body contacts recorded.")
    else:
        lines.append("| Flash Class | Box (WxH) | Samples | Min |dx| (px) | Min |dx| on SideHit | Min |dx| on Cover | Anim/Flags @ Min |")
        lines.append("|---|---|---|---|---|---|---|")
        for cls, st in sorted(near_stats.items()):
            side_str = f"{st['minDxWhenSideHit']:.2f}" if st["minDxWhenSideHit"] < 999 else "-"
            cov_str = f"{st['minDxWhenCover']:.2f}" if st["minDxWhenCover"] < 999 else "-"
            lines.append(
                f"| `{cls}` | {st['w']:.1f}x{st['h']:.1f} | {st['samples']} | **{st['minAbsDx']:.2f}** | {side_str} | {cov_str} | `{st['sampleAnim']}` (`{st['sampleFlags']}`) @ t={st['sampleTick']} |"
            )
    lines.append("")

    # 2. Dive & Roll kinematics
    lines.append("## Dive Kinematics")
    if not dives:
        lines.append("- No dives recorded.")
    else:
        lines.append("| Tick | Player | Pos (x, y) | Init Vel (vx, vy) | DiveSpeed | Sprinting | ShortDive | Energy |")
        lines.append("|---|---|---|---|---|---|---|---|")
        for d in dives[:20]:
            lines.append(
                f"| {d['tick']} | P{d['player']} | ({d['x']:.1f}, {d['y']:.1f}) | ({d['vx']:.2f}, {d['vy']:.2f}) | {d['diveSpeed']:.1f} | {d['sprinting']} | {d['shortDive']} | {d['energy']:.1f} |"
            )
    lines.append("")

    # 3. Item durability / damage multipliers
    lines.append("## Item Durability & Resistance Observations")
    if not item_dmgs and not item_destroys:
        lines.append("- No item damage or destruction events recorded.")
    else:
        dmg_summary: dict[tuple[str, str], dict[str, Any]] = {}
        for d in item_dmgs:
            key = (d["class"], d["dmgKind"])
            s = dmg_summary.setdefault(
                key, {"hits": 0, "mult": d["mult"], "rawMin": d["raw"], "rawMax": d["raw"], "ind": d["indestructible"]}
            )
            s["hits"] += 1
            s["rawMin"] = min(s["rawMin"], d["raw"])
            s["rawMax"] = max(s["rawMax"], d["raw"])
        lines.append("| Flash Class | Damage Kind | Hits | Multiplier | Raw Range | Indestructible |")
        lines.append("|---|---|---|---|---|---|")
        for (cls, dk), s in sorted(dmg_summary.items()):
            lines.append(
                f"| `{cls}` | `{dk}` | {s['hits']} | `{s['mult']:.2f}` | {s['rawMin']:.1f}..{s['rawMax']:.1f} | {s['ind']} |"
            )
        if item_destroys:
            destroy_counts = collections.Counter(d["class"] for d in item_destroys)
            lines.append("")
            lines.append("**Destroyed objects:** " + ", ".join(f"`{k}` x{v}" for k, v in destroy_counts.most_common()))
    lines.append("")

    # 4. Animations & Effects histograms
    anim_counts = collections.Counter(r["anim"] for r in plr_ticks)
    if anim_counts:
        lines.append("## Player Animations Observed")
        lines.append(", ".join(f"`{a}` ({c})" for a, c in anim_counts.most_common(25)))
        lines.append("")

    effect_counts = collections.Counter(e["effect"] for e in effects)
    if effect_counts:
        lines.append("## Flash Effects Spawned")
        lines.append(", ".join(f"`{e}` ({c})" for e, c in effect_counts.most_common(30)))
        lines.append("")

    lines.append("## Record Type Breakdown")
    for k, v in counts.most_common():
        lines.append(f"- `{k}`: {v}")
    lines.append("")
    return "\n".join(lines)


def build_replay_fixture(records: list[dict[str, Any]], source_log: str) -> dict[str, Any]:
    """Extract live human-match segments into a compact fixture JSON for C# parity tests."""
    segments: list[dict[str, Any]] = []
    current: dict[str, Any] | None = None

    for r in records:
        t = r["type"]
        if t == "MATCH_START":
            if current and current["playerTicks"]:
                segments.append(current)
            if r.get("demo") == 0:
                current = {
                    "lvl": r.get("lvl", -1),
                    "mode": r.get("mode", 0),
                    "players": r.get("players", 1),
                    "initialBodies": [],
                    "playerTicks": [],
                    "events": [],
                    "itemDamage": [],
                    "itemDestroys": [],
                    "explosions": [],
                    "effects": [],
                }
            else:
                current = None
        elif current is not None:
            if t == "BODIES" and not current["initialBodies"]:
                current["initialBodies"] = r["bodies"]
            elif t == "PLR":
                current["playerTicks"].append(r)
            elif t == "EVT":
                current["events"].append(r)
            elif t == "ITEM_DMG":
                current["itemDamage"].append(r)
            elif t == "ITEM_DESTROY":
                current["itemDestroys"].append(r)
            elif t == "EXPLOSION":
                current["explosions"].append(r)
            elif t == "EFFECT":
                current["effects"].append(r)

    if current and current["playerTicks"]:
        segments.append(current)

    return {
        "sourceLog": os.path.basename(source_log),
        "segmentCount": len(segments),
        "segments": segments,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Parse Ruffle Flash telemetry capture logs.")
    parser.add_argument("log_path", help="Path to raw Ruffle capture log file")
    parser.add_argument("--jsonl-out", help="Output path for structured JSONL")
    parser.add_argument("--summary-out", help="Output path for Markdown summary")
    parser.add_argument("--fixture-out", help="Output path for C# replay fixture JSON")
    args = parser.parse_args()

    log_path = os.path.abspath(args.log_path)
    if not os.path.exists(log_path):
        print(f"[ERROR] Log file not found: {log_path}", file=sys.stderr)
        return 1

    base, _ = os.path.splitext(log_path)
    logs_dir = os.path.dirname(log_path)
    jsonl_out = os.path.abspath(args.jsonl_out) if args.jsonl_out else f"{base}.jsonl"
    summary_out = (
        os.path.abspath(args.summary_out)
        if args.summary_out
        else os.path.join(logs_dir, "flash_capture_summary.md")
    )
    fixture_out = (
        os.path.abspath(args.fixture_out)
        if args.fixture_out
        else os.path.join(logs_dir, "flash_capture_latest_fixture.json")
    )

    records: list[dict[str, Any]] = []
    with open(log_path, "r", encoding="utf-8", errors="replace") as f:
        for line in f:
            rec = parse_rec_line(line)
            if rec is not None:
                records.append(rec)

    with open(jsonl_out, "w", encoding="utf-8") as jf:
        for rec in records:
            jf.write(json.dumps(rec, separators=(",", ":")) + "\n")

    summary_md = build_summary_markdown(records, log_path)
    with open(summary_out, "w", encoding="utf-8") as sf:
        sf.write(summary_md)

    fixture = build_replay_fixture(records, log_path)
    with open(fixture_out, "w", encoding="utf-8") as ff:
        json.dump(fixture, ff, indent=2)

    plr_count = sum(1 for r in records if r["type"] == "PLR")
    evt_count = sum(1 for r in records if r["type"] in ("EVT", "ITEM_DMG", "ITEM_DESTROY", "EXPLOSION"))
    print(f"[OK] Parsed {len(records)} REC records ({plr_count} player ticks, {evt_count} gameplay events)")
    print(f"     JSONL:   {jsonl_out}")
    print(f"     Summary: {summary_out}")
    print(f"     Fixture: {fixture_out} ({fixture['segmentCount']} live match segment(s))")
    return 0


if __name__ == "__main__":
    sys.exit(main())
