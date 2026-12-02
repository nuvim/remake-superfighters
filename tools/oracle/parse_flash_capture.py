"""Parse raw Ruffle trace logs from telemetry_superfighters.swf (v1 and v2)
into structured JSONL, a Markdown calibration summary, an optional session
manifest update, and a replay fixture JSON for C# parity tests.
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


def parse_xy(token: str) -> list[float]:
    parts = token.split(",")
    if len(parts) >= 2:
        return [safe_float(parts[0]), safe_float(parts[1])]
    return [0.0, 0.0]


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
    if kind in ("SESSION_BOOT", "GAME_INIT", "GAME_READY", "MATCH_START"):
        rec: dict[str, Any] = {"type": kind}
        rec.update(parse_kv(parts[1:]))
        return rec

    if kind == "MENU_STATE" and len(parts) >= 5:
        return {
            "type": "MENU_STATE",
            "globalTick": safe_int(parts[1]),
            "state": parts[2],
            "lvl": safe_int(parts[3], -1),
            "extra": safe_int(parts[4], 0),
        }

    if kind == "BOOKMARK" and len(parts) >= 5:
        return {
            "type": "BOOKMARK",
            "tick": safe_int(parts[1]),
            "globalTick": safe_int(parts[2]),
            "lvl": safe_int(parts[3], -1),
            "demo": safe_int(parts[4], 0),
        }

    if kind == "SYNC" and len(parts) >= 5:
        return {
            "type": "SYNC",
            "tick": safe_int(parts[1]),
            "globalTick": safe_int(parts[2]),
            "swfMs": safe_int(parts[3]),
            "lvl": safe_int(parts[4], -1),
        }

    # v2 Player tick (human + bots, full aiming/grab/elevator fields)
    if kind == "PLR2" and len(parts) >= 31:
        probes = parts[26].split(",")
        wpns = parts[27].split(",")
        keys_mask = safe_int(parts[4])
        return {
            "type": "PLR",
            "schema": 2,
            "tick": safe_int(parts[1]),
            "player": safe_int(parts[2]),
            "isBot": safe_int(parts[3]),
            "keysMask": keys_mask,
            "keys": decode_keys(keys_mask),
            "x": safe_float(parts[5]),
            "y": safe_float(parts[6]),
            "vx": safe_float(parts[7]),
            "vy": safe_float(parts[8]),
            "scaleX": safe_int(parts[9], 1),
            "anim": parts[10],
            "frame": safe_int(parts[11]),
            "helpRot": safe_float(parts[12]),
            "dollRot": safe_float(parts[13]),
            "wpnFrame": safe_int(parts[14]),
            "flags": parts[15],
            "aimPitch": safe_float(parts[16]),
            "aimAngle": safe_float(parts[17]),
            "aimMode": safe_int(parts[18]),
            "backToIdle": safe_int(parts[19]),
            "drawDelay": safe_float(parts[20]),
            "cooldown": safe_float(parts[21]),
            "grabbedNr": safe_int(parts[22], -1),
            "hp": safe_float(parts[23]),
            "energy": safe_float(parts[24]),
            "burn": safe_float(parts[25]),
            "walkCollL": safe_int(probes[0]) if len(probes) > 0 else 0,
            "walkCollR": safe_int(probes[1]) if len(probes) > 1 else 0,
            "sideCollL": safe_int(probes[2]) if len(probes) > 2 else 0,
            "sideCollR": safe_int(probes[3]) if len(probes) > 3 else 0,
            "rangeWpn": wpns[0] if len(wpns) > 0 else "-",
            "meleeWpn": wpns[1] if len(wpns) > 1 else "-",
            "throwWpn": wpns[2] if len(wpns) > 2 else "-",
            "indWpnId": safe_int(parts[28], -1),
            "standId": safe_int(parts[29], -1),
            "nearBody": parse_near_body(parts[30]) if len(parts) > 30 else None,
        }

    # v1 Player tick (backwards compatible)
    if kind == "PLR" and len(parts) >= 21:
        probes = parts[18].split(",")
        wpns = parts[19].split(",")
        keys_mask = safe_int(parts[3])
        return {
            "type": "PLR",
            "schema": 1,
            "tick": safe_int(parts[1]),
            "player": safe_int(parts[2]),
            "isBot": 0,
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
            "dollRot": 0.0,
            "wpnFrame": safe_int(parts[12]),
            "flags": parts[13],
            "aimPitch": safe_float(parts[14]),
            "aimAngle": 0.0,
            "aimMode": 0,
            "backToIdle": 0,
            "drawDelay": 0.0,
            "cooldown": 0.0,
            "grabbedNr": -1,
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
            "standId": -1,
            "nearBody": parse_near_body(parts[21]) if len(parts) > 21 else None,
        }

    if kind == "EVT" and len(parts) >= 4:
        tick = safe_int(parts[1])
        evt_name = parts[2]
        if evt_name == "DIVE_START" and len(parts) >= 12:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "x": safe_float(parts[4]),
                "y": safe_float(parts[5]),
                "vx": safe_float(parts[6]),
                "vy": safe_float(parts[7]),
                "diveSpeed": safe_float(parts[8]),
                "sprinting": safe_int(parts[9]),
                "shortDive": safe_int(parts[10]),
                "energy": safe_float(parts[11]),
                "isBot": safe_int(parts[12]) if len(parts) > 12 else 0,
            }
        if evt_name == "ROLL_START" and len(parts) >= 9:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "x": safe_float(parts[4]),
                "y": safe_float(parts[5]),
                "vx": safe_float(parts[6]),
                "sprinting": safe_int(parts[7]),
                "energy": safe_float(parts[8]),
                "isBot": safe_int(parts[9]) if len(parts) > 9 else 0,
            }
        if evt_name == "DIVE_GRAB" and len(parts) >= 10:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "victim": safe_int(parts[4]),
                "x": safe_float(parts[5]),
                "y": safe_float(parts[6]),
                "victimX": safe_float(parts[7]),
                "victimY": safe_float(parts[8]),
                "helpRot": safe_float(parts[9]),
            }
        if evt_name == "GRAB_DROP" and len(parts) >= 8:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "victim": safe_int(parts[4]),
                "x": safe_float(parts[5]),
                "y": safe_float(parts[6]),
                "helpRot": safe_float(parts[7]),
            }
        if evt_name == "RANGED_DOWN" and len(parts) >= 9:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "aimAngle": safe_float(parts[4]),
                "weapon": parts[5],
                "ammo": safe_int(parts[6]),
                "backToIdle": safe_int(parts[7]),
                "cooldown": safe_float(parts[8]),
            }
        if evt_name == "RANGED_UP" and len(parts) >= 10:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "aimAngle": safe_float(parts[4]),
                "weapon": parts[5],
                "ammo": safe_int(parts[6]),
                "backToIdle": safe_int(parts[7]),
                "drawDelay": safe_float(parts[8]),
                "cooldown": safe_float(parts[9]),
            }
        if evt_name == "FIRE_WEAPON" and len(parts) >= 14:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "weapon": parts[4],
                "aimAngle": safe_float(parts[5]),
                "ammo": safe_int(parts[6]),
                "x": safe_float(parts[7]),
                "y": safe_float(parts[8]),
                "dir": safe_int(parts[9], 1),
                "animWpn": parse_xy(parts[10]),
                "fireCenter": parse_xy(parts[11]),
                "lazerCenter": parse_xy(parts[12]),
                "aimPosition": parse_xy(parts[13]),
            }
        if evt_name == "AIM_ABORT" and len(parts) >= 8:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "force": safe_int(parts[4]),
                "aimAngle": safe_float(parts[5]),
                "weapon": parts[6],
                "backToIdle": safe_int(parts[7]),
            }
        if evt_name == "KICK" and len(parts) >= 10:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "fromPunch": safe_int(parts[4]),
                "isJumpKick": safe_int(parts[5]),
                "x": safe_float(parts[6]),
                "y": safe_float(parts[7]),
                "vx": safe_float(parts[8]),
                "vy": safe_float(parts[9]),
            }
        if evt_name == "WEAPON_PICKUP" and len(parts) >= 8:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "weapon": parts[4],
                "ammo": safe_int(parts[5]),
                "x": safe_float(parts[6]),
                "y": safe_float(parts[7]),
            }
        if evt_name == "ELEVATOR_STAND" and len(parts) >= 11:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "player": safe_int(parts[3]),
                "x": safe_float(parts[4]),
                "y": safe_float(parts[5]),
                "elevId": safe_int(parts[6]),
                "elevX": safe_float(parts[7]),
                "elevY": safe_float(parts[8]),
                "elevH": safe_float(parts[9]),
                "elevVy": safe_float(parts[10]),
            }
        if evt_name == "CONTACT_IMPACT" and len(parts) >= 10:
            return {
                "type": "EVT",
                "event": evt_name,
                "tick": tick,
                "idA": safe_int(parts[3]),
                "classA": parts[4],
                "idB": safe_int(parts[5]),
                "classB": parts[6],
                "relSpeed": safe_float(parts[7]),
                "x": safe_float(parts[8]),
                "y": safe_float(parts[9]),
            }
        return {"type": "EVT", "tick": tick, "event": evt_name, "raw": parts[3:]}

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
    human_ticks = [r for r in plr_ticks if r.get("isBot", 0) == 0]
    bot_ticks = [r for r in plr_ticks if r.get("isBot", 0) == 1]
    evts = [r for r in records if r["type"] == "EVT"]
    evt_counts = collections.Counter(e.get("event", "?") for e in evts)
    dives = [e for e in evts if e.get("event") == "DIVE_START"]
    grabs = [e for e in evts if e.get("event") == "DIVE_GRAB"]
    fires = [e for e in evts if e.get("event") == "FIRE_WEAPON"]
    kicks = [e for e in evts if e.get("event") == "KICK"]
    elevs = [e for e in evts if e.get("event") == "ELEVATOR_STAND"]
    bookmarks = [r for r in records if r["type"] == "BOOKMARK"]
    item_dmgs = [r for r in records if r["type"] == "ITEM_DMG"]
    item_destroys = [r for r in records if r["type"] == "ITEM_DESTROY"]
    explosions = [r for r in records if r["type"] == "EXPLOSION"]
    effects = [r for r in records if r["type"] == "EFFECT"]
    projs = [r for r in records if r["type"] == "PROJ"]

    lines: list[str] = [
        "# Flash Original Telemetry v2 Capture Summary",
        "",
        f"- **Source Log:** `{os.path.basename(source_log)}`",
        f"- **Total Telemetry Records:** `{len(records)}`",
        f"- **Player Ticks:** `{len(plr_ticks)}` total (`{len(human_ticks)}` human, `{len(bot_ticks)}` bot)",
        f"- **Matches Observed:** `{len(matches)}` (live={sum(1 for m in matches if m.get('demo') == 0)}, menuDemo={sum(1 for m in matches if m.get('demo') == 1)})",
        f"- **F9 Bookmarks:** `{len(bookmarks)}`",
        f"- **Dives / Dive-Grabs / Rolls / Kicks:** `{len(dives)}` dives / `{len(grabs)}` grabs / `{evt_counts['ROLL_START']}` rolls / `{len(kicks)}` kicks",
        f"- **Firing (`FIRE_WEAPON` / `PROJ`) / Explosions / Effects:** `{len(fires)}` fires / `{len(projs)}` projs / `{len(explosions)}` explosions / `{len(effects)}` effects",
        f"- **Item Damage / Destroy / Box2D Impacts:** `{len(item_dmgs)}` hits / `{len(item_destroys)}` destroys / `{evt_counts['CONTACT_IMPACT']}` impacts",
        "",
    ]

    if matches:
        lines.append("## Matches")
        for i, m in enumerate(matches, 1):
            lines.append(
                f"- Match {i}: `lvl={m.get('lvl')}`, `mode={m.get('mode')}`, `players={m.get('players')}`, `demo={m.get('demo')}`, `botArena={m.get('botArena', 0)}`"
            )
        lines.append("")

    if bookmarks:
        lines.append("## F9 Bookmarks")
        for b in bookmarks:
            lines.append(f"- `t={b['tick']}` (`gtick={b['globalTick']}`, `lvl={b['lvl']}`, `demo={b['demo']}`)")
        lines.append("")

    if fires:
        lines.append("## Live Weapon Socket Observations (`FIRE_WEAPON`)")
        lines.append("| Weapon | Samples | ANIM_WPN (x,y) | FIRE_CENTER (x,y) | LAZER_CENTER (x,y) | AIM_POSITION (x,y) |")
        lines.append("|---|---|---|---|---|---|")
        by_wpn: dict[str, list[dict[str, Any]]] = collections.defaultdict(list)
        for f in fires:
            by_wpn[f["weapon"]].append(f)
        for w, arr in sorted(by_wpn.items()):
            s = arr[0]
            lines.append(
                f"| `{w}` | {len(arr)} | {s['animWpn']} | {s['fireCenter']} | {s['lazerCenter']} | {s['aimPosition']} |"
            )
        lines.append("")

    if grabs:
        lines.append("## Dive-Grab Events")
        lines.append("| Tick | Diver | Victim | Diver (x,y) | Victim (x,y) | HelpRot |")
        lines.append("|---|---|---|---|---|---|")
        for g in grabs[:25]:
            lines.append(
                f"| {g['tick']} | P{g['player']} | P{g['victim']} | ({g['x']:.1f},{g['y']:.1f}) | ({g['victimX']:.1f},{g['victimY']:.1f}) | {g['helpRot']:.1f} |"
            )
        lines.append("")

    if elevs:
        lines.append("## Elevator Stance Samples")
        dy_vals = [e["elevY"] - e["y"] for e in elevs]
        lines.append(
            f"- Samples: `{len(elevs)}` | `elevY - playerY` min=`{min(dy_vals):.2f}`, max=`{max(dy_vals):.2f}`, avg=`{sum(dy_vals)/len(dy_vals):.2f}` px"
        )
        lines.append("")

    # Collision clearances near dynamic bodies
    near_stats: dict[str, dict[str, Any]] = {}
    for r in plr_ticks:
        nb = r.get("nearBody")
        if not nb or abs(nb["dy"]) > (nb["h"] * 0.5 + 8.0):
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

    # Item durability observations
    if item_dmgs or item_destroys:
        lines.append("## Item Durability & Resistance Observations")
        dmg_summary: dict[tuple[str, str], dict[str, Any]] = {}
        for d in item_dmgs:
            key = (d["class"], d["dmgKind"])
            s = dmg_summary.setdefault(
                key, {"hits": 0, "mult": d["mult"], "rawMin": d["raw"], "rawMax": d["raw"], "ind": d["indestructible"]}
            )
            s["hits"] += 1
            s["rawMin"] = min(s["rawMin"], d["raw"])
            s["rawMax"] = max(s["rawMax"], d["raw"])
        if dmg_summary:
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

    if evt_counts:
        lines.append("## Event Breakdown (`EVT`)")
        for k, v in evt_counts.most_common():
            lines.append(f"- `{k}`: {v}")
        lines.append("")

    lines.append("## Record Type Breakdown")
    for k, v in counts.most_common():
        lines.append(f"- `{k}`: {v}")
    lines.append("")
    return "\n".join(lines)


def build_replay_fixture(records: list[dict[str, Any]], source_log: str) -> dict[str, Any]:
    """Extract match segments into a compact fixture JSON for C# parity tests."""
    segments: list[dict[str, Any]] = []
    current: dict[str, Any] | None = None

    for r in records:
        t = r["type"]
        if t == "MATCH_START":
            if current and current["playerTicks"]:
                segments.append(current)
            if r.get("demo") == 0 or r.get("botArena") == 1:
                current = {
                    "lvl": r.get("lvl", -1),
                    "mode": r.get("mode", 0),
                    "players": r.get("players", 1),
                    "demo": r.get("demo", 0),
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
    parser = argparse.ArgumentParser(description="Parse Ruffle Flash telemetry capture logs (v1/v2).")
    parser.add_argument("log_path", help="Path to raw Ruffle capture log file")
    parser.add_argument("--jsonl-out", help="Output path for structured JSONL")
    parser.add_argument("--summary-out", help="Output path for Markdown summary")
    parser.add_argument("--fixture-out", help="Output path for C# replay fixture JSON")
    parser.add_argument("--skip-fixture", action="store_true", help="Skip writing large replay fixture JSON")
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
        else os.path.join(logs_dir, "summary.md")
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

    seg_count = 0
    if not args.skip_fixture:
        fixture = build_replay_fixture(records, log_path)
        seg_count = fixture["segmentCount"]
        with open(fixture_out, "w", encoding="utf-8") as ff:
            json.dump(fixture, ff, indent=2)

    plr_count = sum(1 for r in records if r["type"] == "PLR")
    evt_count = sum(1 for r in records if r["type"] in ("EVT", "ITEM_DMG", "ITEM_DESTROY", "EXPLOSION", "BOOKMARK"))
    print(f"[OK] Parsed {len(records)} REC records ({plr_count} player ticks, {evt_count} gameplay events)")
    print(f"     JSONL:   {jsonl_out}")
    print(f"     Summary: {summary_out}")
    if not args.skip_fixture:
        print(f"     Fixture: {fixture_out} ({seg_count} match segment(s))")
    return 0


if __name__ == "__main__":
    sys.exit(main())
