"""Unified Telemetry + Synced Video Session Analyzer (Flash & Remake C#).

Reads any session directory under logs/sessions/<id>/ containing:
  - session_manifest.json (optional; auto-detected if absent)
  - telemetry.jsonl (Flash v1/v2 or Remake C# JSONL)
  - video.mp4 (optional)

Produces:
  - clips/<idx>_<label>_t<tick>.mp4  (+-2.0s trimmed video clip per highlight)
  - sheets/<idx>_<label>_t<tick>.png (6-frame horizontal contact sheet)
  - analysis_index.md                (stats + clickable links to clips & sheets)
"""

from __future__ import annotations

import argparse
import collections
import datetime as dt
import json
import os
import shutil
import subprocess
import sys
from typing import Any


def parse_iso_utc(value: str | None) -> dt.datetime | None:
    if not value:
        return None
    try:
        v = value.replace("Z", "+00:00")
        return dt.datetime.fromisoformat(v)
    except ValueError:
        return None


def probe_video_duration(video_path: str) -> float:
    ffprobe = shutil.which("ffprobe")
    if not ffprobe or not os.path.exists(video_path):
        return 0.0
    cmd = [
        ffprobe,
        "-v",
        "error",
        "-show_entries",
        "format=duration",
        "-of",
        "default=noprint_wrappers=1:nokey=1",
        video_path,
    ]
    res = subprocess.run(cmd, capture_output=True, text=True)
    try:
        return float(res.stdout.strip())
    except ValueError:
        return 0.0


def load_jsonl(path: str) -> list[dict[str, Any]]:
    records: list[dict[str, Any]] = []
    if not os.path.exists(path):
        return records
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.strip()
            if not line:
                continue
            try:
                records.append(json.loads(line))
            except json.JSONDecodeError:
                pass
    return records


def detect_source(manifest: dict[str, Any], records: list[dict[str, Any]]) -> str:
    if manifest.get("source") in ("flash", "remake"):
        return str(manifest["source"])
    for r in records[:25]:
        if "EventType" in r or "Category" in r:
            return "remake"
        if "type" in r:
            return "flash"
    return "unknown"


class FlashTimeMapper:
    """Maps Flash (matchIdx, tick) or globalTick to video.mp4 offset in seconds."""

    def __init__(self, manifest: dict[str, Any], records: list[dict[str, Any]], video_dur: float) -> None:
        self.video_dur = video_dur
        start_dt = parse_iso_utc(manifest.get("startedUtc"))
        vid_dt = parse_iso_utc(manifest.get("videoStartUtc"))
        self.video_lead_sec = 0.0
        if start_dt and vid_dt:
            self.video_lead_sec = max(0.0, (vid_dt - start_dt).total_seconds())

        # Collect SYNC points: (match_idx, tick, global_tick, swf_ms)
        self.sync_points: list[tuple[int, int, int, float]] = []
        match_idx = -1
        for r in records:
            if r.get("type") == "MATCH_START":
                match_idx += 1
            elif r.get("type") == "SYNC":
                self.sync_points.append(
                    (match_idx, int(r.get("tick", 0)), int(r.get("globalTick", 0)), float(r.get("swfMs", 0)) / 1000.0)
                )

    def to_video_sec(self, match_idx: int, tick: int, global_tick: int | None = None) -> float | None:
        if self.video_dur <= 0:
            return None
        # 1. Interpolate from SYNC points in same match
        same_match = [p for p in self.sync_points if p[0] == match_idx]
        if same_match:
            best = min(same_match, key=lambda p: abs(p[1] - tick))
            sec = best[3] + (tick - best[1]) / 24.0 - self.video_lead_sec
            return max(0.0, min(self.video_dur - 0.1, sec))
        # 2. Fallback to globalTick
        if global_tick is not None and self.sync_points:
            best = min(self.sync_points, key=lambda p: abs(p[2] - global_tick))
            sec = best[3] + (global_tick - best[2]) / 24.0 - self.video_lead_sec
            return max(0.0, min(self.video_dur - 0.1, sec))
        if global_tick is not None:
            sec = global_tick / 24.0 - self.video_lead_sec
            return max(0.0, min(self.video_dur - 0.1, sec))
        sec = tick / 24.0
        return max(0.0, min(self.video_dur - 0.1, sec))


def collect_flash_highlights(
    records: list[dict[str, Any]], mapper: FlashTimeMapper, max_clips: int
) -> list[dict[str, Any]]:
    """Select diverse high-value Flash events (ALL F9 bookmarks first, then grabs/shots/kicks/explosions)."""
    highlights: list[dict[str, Any]] = []
    match_idx = -1

    for r in records:
        rtype = r.get("type")
        if rtype == "MATCH_START":
            match_idx += 1
        elif rtype == "BOOKMARK":
            t = int(r.get("tick", 0))
            gt = int(r.get("globalTick", 0))
            highlights.append(
                {
                    "priority": 0,
                    "label": "F9_BOOKMARK",
                    "tick": t,
                    "matchIdx": match_idx,
                    "videoSec": mapper.to_video_sec(match_idx, t, gt),
                    "detail": f"lvl={r.get('lvl')} demo={r.get('demo')}",
                }
            )
        elif rtype == "EVT":
            ev = str(r.get("event", ""))
            t = int(r.get("tick", 0))
            if ev == "DIVE_GRAB":
                highlights.append(
                    {
                        "priority": 1,
                        "label": "DIVE_GRAB",
                        "tick": t,
                        "matchIdx": match_idx,
                        "videoSec": mapper.to_video_sec(match_idx, t),
                        "detail": f"P{r.get('player')} grabbed P{r.get('victim')} rot={r.get('helpRot')}",
                    }
                )
            elif ev == "FIRE_WEAPON":
                highlights.append(
                    {
                        "priority": 2,
                        "label": f"FIRE_{r.get('weapon', 'WPN')}",
                        "tick": t,
                        "matchIdx": match_idx,
                        "videoSec": mapper.to_video_sec(match_idx, t),
                        "detail": f"P{r.get('player')} {r.get('weapon')} ang={r.get('aimAngle')} fc={r.get('fireCenter')}",
                    }
                )
            elif ev == "KICK":
                kind = "JUMPKICK" if r.get("isJumpKick") else "KICK"
                highlights.append(
                    {
                        "priority": 3,
                        "label": kind,
                        "tick": t,
                        "matchIdx": match_idx,
                        "videoSec": mapper.to_video_sec(match_idx, t),
                        "detail": f"P{r.get('player')} vel=({r.get('vx')},{r.get('vy')})",
                    }
                )
            elif ev == "ELEVATOR_STAND":
                highlights.append(
                    {
                        "priority": 4,
                        "label": "ELEVATOR",
                        "tick": t,
                        "matchIdx": match_idx,
                        "videoSec": mapper.to_video_sec(match_idx, t),
                        "detail": f"P{r.get('player')} py={r.get('y')} elevY={r.get('elevY')}",
                    }
                )
            elif ev == "DIVE_START":
                highlights.append(
                    {
                        "priority": 5,
                        "label": "DIVE",
                        "tick": t,
                        "matchIdx": match_idx,
                        "videoSec": mapper.to_video_sec(match_idx, t),
                        "detail": f"P{r.get('player')} vel=({r.get('vx')},{r.get('vy')})",
                    }
                )
        elif rtype == "EXPLOSION":
            t = int(r.get("tick", 0))
            highlights.append(
                {
                    "priority": 3,
                    "label": "EXPLOSION",
                    "tick": t,
                    "matchIdx": match_idx,
                    "videoSec": mapper.to_video_sec(match_idx, t),
                    "detail": f"{r.get('expType')} at ({r.get('x')},{r.get('y')})",
                }
            )

    # Always add a menu/opening snapshot around t=1.5s if video exists
    if mapper.video_dur >= 1.0:
        highlights.append(
            {
                "priority": 1,
                "label": "MENU_START",
                "tick": 0,
                "matchIdx": 0,
                "videoSec": min(1.5, max(0.2, mapper.video_dur * 0.2)),
                "detail": "Opening menu / initial screen",
            }
        )

    return select_deduped_highlights(highlights, max_clips)


def collect_remake_highlights(
    records: list[dict[str, Any]], manifest: dict[str, Any], video_dur: float, max_clips: int
) -> list[dict[str, Any]]:
    vid_dt = parse_iso_utc(manifest.get("videoStartUtc"))
    start_dt = parse_iso_utc(manifest.get("startedUtc"))
    anchor = vid_dt or start_dt

    def to_sec(rec: dict[str, Any]) -> float | None:
        if video_dur <= 0:
            return None
        ts = parse_iso_utc(rec.get("TimestampUtc"))
        if ts and anchor:
            sec = (ts - anchor).total_seconds()
            return max(0.0, min(video_dur - 0.1, sec))
        return None

    highlights: list[dict[str, Any]] = []
    for r in records:
        cat = str(r.get("Category", ""))
        ev = str(r.get("EventType", ""))
        tick = int(r.get("Tick", 0))
        data = r.get("Data") or {}

        if ev == "USER_BUG_MARKER":
            highlights.append(
                {
                    "priority": 0,
                    "label": "F9_BUG_MARKER",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": str(data.get("note", "F9")),
                }
            )
        elif cat == "anomaly":
            highlights.append(
                {
                    "priority": 1,
                    "label": f"ANOMALY_{ev}",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"P{r.get('PlayerId')} {data}",
                }
            )
        elif ev == "dive_grab":
            highlights.append(
                {
                    "priority": 1,
                    "label": "DIVE_GRAB",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"P{r.get('PlayerId')} {data}",
                }
            )
        elif ev == "shot_fired":
            highlights.append(
                {
                    "priority": 2,
                    "label": f"SHOT_{data.get('weapon', 'WPN')}",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"P{r.get('PlayerId')} ang={data.get('angle')} ammo={data.get('ammoAfter')}",
                }
            )
        elif ev in ("kick_hit", "kick"):
            highlights.append(
                {
                    "priority": 3,
                    "label": "KICK",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"P{r.get('PlayerId')} {data}",
                }
            )
        elif ev == "explosion_triggered":
            highlights.append(
                {
                    "priority": 3,
                    "label": "EXPLOSION",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"({r.get('X')},{r.get('Y')}) {data}",
                }
            )
        elif ev == "dive_start":
            highlights.append(
                {
                    "priority": 4,
                    "label": "DIVE",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"P{r.get('PlayerId')} {data}",
                }
            )
        elif ev == "frame_profile" and float(data.get("frameMs", 0)) >= 50.0:
            highlights.append(
                {
                    "priority": 4,
                    "label": "FRAME_SPIKE",
                    "tick": tick,
                    "videoSec": to_sec(r),
                    "detail": f"frameMs={data.get('frameMs')} render={data.get('renderMs')} present={data.get('presentMs')}",
                }
            )

    if video_dur >= 1.0:
        highlights.append(
            {
                "priority": 1,
                "label": "MENU_START",
                "tick": 0,
                "videoSec": min(1.5, max(0.2, video_dur * 0.2)),
                "detail": "Opening menu / initial screen",
            }
        )

    return select_deduped_highlights(highlights, max_clips)


def select_deduped_highlights(candidates: list[dict[str, Any]], max_clips: int) -> list[dict[str, Any]]:
    # Keep ALL priority-0 (F9 bookmarks), then deduplicate same label within 3.0s
    ordered = sorted(candidates, key=lambda h: (h["priority"], h.get("videoSec") or 0.0, h["tick"]))
    chosen: list[dict[str, Any]] = []
    last_sec_by_label: dict[str, float] = {}

    for h in ordered:
        sec = h.get("videoSec")
        if sec is None:
            continue
        if h["priority"] == 0:
            chosen.append(h)
            continue
        if len(chosen) >= max_clips:
            break
        lbl = h["label"]
        if lbl in last_sec_by_label and abs(sec - last_sec_by_label[lbl]) < 3.0:
            continue
        last_sec_by_label[lbl] = sec
        chosen.append(h)

    return sorted(chosen, key=lambda h: h.get("videoSec") or 0.0)


def extract_clips_and_sheets(
    video_path: str, video_dur: float, session_dir: str, highlights: list[dict[str, Any]]
) -> None:
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg or not os.path.exists(video_path) or video_dur <= 0.2:
        return

    clips_dir = os.path.join(session_dir, "clips")
    sheets_dir = os.path.join(session_dir, "sheets")
    os.makedirs(clips_dir, exist_ok=True)
    os.makedirs(sheets_dir, exist_ok=True)

    for idx, h in enumerate(highlights, 1):
        sec = float(h["videoSec"])
        safe_label = "".join(c if c.isalnum() or c == "_" else "_" for c in h["label"])[:28]
        stem = f"{idx:02d}_{safe_label}_t{h['tick']}"

        clip_start = max(0.0, sec - 1.5)
        clip_dur = min(3.5, max(0.6, video_dur - clip_start))
        clip_path = os.path.join(clips_dir, f"{stem}.mp4")
        sheet_path = os.path.join(sheets_dir, f"{stem}.png")

        # 1. Trim MP4 clip
        cmd_clip = [
            ffmpeg,
            "-y",
            "-loglevel",
            "error",
            "-ss",
            f"{clip_start:.3f}",
            "-i",
            video_path,
            "-t",
            f"{clip_dur:.3f}",
            "-c:v",
            "libx264",
            "-preset",
            "veryfast",
            "-crf",
            "23",
            "-pix_fmt",
            "yuv420p",
            clip_path,
        ]
        subprocess.run(cmd_clip, capture_output=True)

        # 2. Extract 6-frame horizontal contact sheet spanning ~1.2s centered on event
        sheet_start = max(0.0, sec - 0.5)
        sheet_span = min(1.5, max(0.5, video_dur - sheet_start))
        fps_sample = max(1.0, 6.0 / sheet_span)
        cmd_sheet = [
            ffmpeg,
            "-y",
            "-loglevel",
            "error",
            "-ss",
            f"{sheet_start:.3f}",
            "-i",
            video_path,
            "-t",
            f"{sheet_span:.3f}",
            "-vf",
            f"fps={fps_sample:.2f},scale=320:-2,tile=6x1",
            "-frames:v",
            "1",
            sheet_path,
        ]
        subprocess.run(cmd_sheet, capture_output=True)

        h["clipRel"] = f"clips/{stem}.mp4" if os.path.exists(clip_path) else None
        h["sheetRel"] = f"sheets/{stem}.png" if os.path.exists(sheet_path) else None


def write_analysis_index(
    session_dir: str,
    source: str,
    manifest: dict[str, Any],
    records: list[dict[str, Any]],
    video_dur: float,
    highlights: list[dict[str, Any]],
) -> str:
    lines: list[str] = [
        f"# Session Analysis Index ({source.upper()})",
        "",
        f"- **Session ID:** `{manifest.get('sessionId', os.path.basename(session_dir))}`",
        f"- **Source:** `{source}`",
        f"- **Telemetry Records:** `{len(records)}`",
        f"- **Video Duration:** `{video_dur:.2f}s` ({'video.mp4' if video_dur > 0 else 'no video'})",
        f"- **Extracted Highlights:** `{len(highlights)}`",
        "",
    ]

    if source == "remake":
        cats = collections.Counter(f"{r.get('Category')}/{r.get('EventType')}" for r in records)
        profiles = [r.get("Data", {}) for r in records if r.get("EventType") == "frame_profile"]
        if profiles:
            avg_sim = sum(float(p.get("simMs", 0)) for p in profiles) / len(profiles)
            avg_ren = sum(float(p.get("renderMs", 0)) for p in profiles) / len(profiles)
            avg_pre = sum(float(p.get("presentMs", 0)) for p in profiles) / len(profiles)
            max_frm = max(float(p.get("frameMs", 0)) for p in profiles)
            lines.extend(
                [
                    "## Frame-Phase Profiler (Spikes / Samples)",
                    f"- Samples: `{len(profiles)}` | Avg `simMs={avg_sim:.2f}` | Avg `renderMs={avg_ren:.2f}` | Avg `presentMs={avg_pre:.2f}` | Max `frameMs={max_frm:.2f}`",
                    "",
                ]
            )
        lines.append("## Top Event Categories")
        for k, v in cats.most_common(20):
            lines.append(f"- `{k}`: {v}")
        lines.append("")
    else:
        evts = collections.Counter(r.get("event") for r in records if r.get("type") == "EVT")
        lines.append("## Flash Gameplay Events")
        for k, v in evts.most_common(20):
            lines.append(f"- `{k}`: {v}")
        lines.append("")

    lines.append("## Extracted Video Clips & 6-Frame Contact Sheets")
    if not highlights:
        lines.append("- No video highlights extracted (no video recorded or no matching events).")
    else:
        lines.append("| # | Event | Tick | Video Offset | Detail | Clip | Contact Sheet |")
        lines.append("|---:|---|---:|---:|---|---|---|")
        for idx, h in enumerate(highlights, 1):
            clip_cell = f"`{h['clipRel']}`" if h.get("clipRel") else "-"
            sheet_cell = f"`{h['sheetRel']}`" if h.get("sheetRel") else "-"
            lines.append(
                f"| {idx} | `{h['label']}` | {h['tick']} | {h['videoSec']:.2f}s | {h['detail']} | {clip_cell} | {sheet_cell} |"
            )
    lines.append("")

    out_path = os.path.join(session_dir, "analysis_index.md")
    with open(out_path, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))
    return out_path


def main() -> int:
    parser = argparse.ArgumentParser(description="Analyze a Flash or Remake telemetry + video session folder.")
    parser.add_argument("session_dir", help="Path to logs/sessions/<session_id> folder")
    parser.add_argument("--max-clips", type=int, default=20, help="Max non-bookmark clips to extract (default: 20)")
    args = parser.parse_args()

    session_dir = os.path.abspath(args.session_dir)
    if not os.path.isdir(session_dir):
        print(f"[ERROR] Session directory not found: {session_dir}", file=sys.stderr)
        return 1

    manifest_path = os.path.join(session_dir, "session_manifest.json")
    manifest: dict[str, Any] = {}
    if os.path.exists(manifest_path):
        with open(manifest_path, "r", encoding="utf-8-sig") as f:
            manifest = json.load(f)

    telemetry_file = manifest.get("telemetryFile") or "telemetry.jsonl"
    telemetry_path = os.path.join(session_dir, telemetry_file)
    if not os.path.exists(telemetry_path):
        # Fallback: find first .jsonl in folder
        for name in sorted(os.listdir(session_dir)):
            if name.endswith(".jsonl"):
                telemetry_path = os.path.join(session_dir, name)
                break

    records = load_jsonl(telemetry_path)
    source = detect_source(manifest, records)

    video_file = manifest.get("videoFile") or "video.mp4"
    video_path = os.path.join(session_dir, video_file)
    video_dur = probe_video_duration(video_path)

    if source == "flash":
        mapper = FlashTimeMapper(manifest, records, video_dur)
        highlights = collect_flash_highlights(records, mapper, args.max_clips)
    else:
        highlights = collect_remake_highlights(records, manifest, video_dur, args.max_clips)

    if video_dur > 0 and highlights:
        extract_clips_and_sheets(video_path, video_dur, session_dir, highlights)

    index_path = write_analysis_index(session_dir, source, manifest, records, video_dur, highlights)
    print(f"[OK] Analyzed {source} session ({len(records)} records, video={video_dur:.1f}s, highlights={len(highlights)})")
    print(f"     Index: {index_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
