"""Capture a specific Windows HWND (works with DX12, OpenGL, and covered windows)
using Win32 PrintWindow(PW_RENDERFULLCONTENT) and pipe directly to ffmpeg MP4.

Falls back cleanly if window resizes (pads/crops to locked canvas size) and exits
automatically when the target PID terminates so ffmpeg always finalizes the MP4.
"""

from __future__ import annotations

import argparse
import ctypes
import ctypes.wintypes as wt
import datetime as dt
import json
import os
import shutil
import subprocess
import sys
import time

user32 = ctypes.windll.user32
gdi32 = ctypes.windll.gdi32
kernel32 = ctypes.windll.kernel32

PW_RENDERFULLCONTENT = 0x00000002
DIB_RGB_COLORS = 0
BI_RGB = 0
PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
STILL_ACTIVE = 259


class RECT(ctypes.Structure):
    _fields_ = [("left", wt.LONG), ("top", wt.LONG), ("right", wt.LONG), ("bottom", wt.LONG)]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", wt.DWORD),
        ("biWidth", wt.LONG),
        ("biHeight", wt.LONG),
        ("biPlanes", wt.WORD),
        ("biBitCount", wt.WORD),
        ("biCompression", wt.DWORD),
        ("biSizeImage", wt.DWORD),
        ("biXPelsPerMeter", wt.LONG),
        ("biYPelsPerMeter", wt.LONG),
        ("biClrUsed", wt.DWORD),
        ("biClrImportant", wt.DWORD),
    ]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", wt.DWORD * 3)]


def is_pid_alive(pid: int) -> bool:
    handle = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not handle:
        return False
    try:
        code = wt.DWORD(0)
        if kernel32.GetExitCodeProcess(handle, ctypes.byref(code)):
            return code.value == STILL_ACTIVE
        return False
    finally:
        kernel32.CloseHandle(handle)


def find_hwnd_for_pid(pid: int) -> int:
    found: list[int] = []
    EnumWindowsProc = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)

    def callback(hwnd: int, _lparam: int) -> bool:
        if not user32.IsWindowVisible(hwnd):
            return True
        win_pid = wt.DWORD(0)
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(win_pid))
        if win_pid.value == pid:
            rect = RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(rect))
            w = rect.right - rect.left
            h = rect.bottom - rect.top
            if w >= 200 and h >= 150:
                found.append(hwnd)
        return True

    user32.EnumWindows(EnumWindowsProc(callback), 0)
    return found[0] if found else 0


def get_window_size(hwnd: int) -> tuple[int, int]:
    rect = RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(rect))
    w = max(2, rect.right - rect.left)
    h = max(2, rect.bottom - rect.top)
    # Even dimensions required by libx264 yuv420p
    return w - (w % 2), h - (h % 2)


def capture_window_loop(
    pid: int, out_mp4: str, fps: int, wait_sec: float, log_path: str | None, meta_out: str | None
) -> int:
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)
    except Exception:
        try:
            user32.SetProcessDPIAware()
        except Exception:
            pass

    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        print("[ERROR] ffmpeg not found in PATH.", file=sys.stderr)
        return 1

    deadline = time.monotonic() + wait_sec
    hwnd = 0
    while time.monotonic() < deadline and is_pid_alive(pid):
        hwnd = find_hwnd_for_pid(pid)
        if hwnd:
            break
        time.sleep(0.1)

    if not hwnd:
        print(f"[WARN] No visible window found for PID {pid}.", file=sys.stderr)
        return 2

    # Wait briefly for initial frame present
    time.sleep(0.25)
    width, height = get_window_size(hwnd)
    if width < 64 or height < 64:
        print(f"[WARN] Invalid window dimensions {width}x{height}.", file=sys.stderr)
        return 3

    err_file = open(log_path, "w", encoding="utf-8") if log_path else subprocess.DEVNULL
    cmd = [
        ffmpeg,
        "-y",
        "-loglevel",
        "warning",
        "-f",
        "rawvideo",
        "-pix_fmt",
        "bgra",
        "-s",
        f"{width}x{height}",
        "-r",
        str(fps),
        "-i",
        "-",
        "-c:v",
        "libx264",
        "-preset",
        "veryfast",
        "-crf",
        "23",
        "-pix_fmt",
        "yuv420p",
        "-movflags",
        "+faststart",
        out_mp4,
    ]
    ff = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL, stderr=err_file)

    hdc_win = user32.GetWindowDC(hwnd)
    hdc_mem = gdi32.CreateCompatibleDC(hdc_win)
    hbmp = gdi32.CreateCompatibleBitmap(hdc_win, width, height)
    old_obj = gdi32.SelectObject(hdc_mem, hbmp)

    bmi = BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bmi.bmiHeader.biWidth = width
    bmi.bmiHeader.biHeight = -height  # top-down DIB
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    bmi.bmiHeader.biCompression = BI_RGB

    buf = ctypes.create_string_buffer(width * height * 4)
    video_start_utc = dt.datetime.now(dt.timezone.utc).isoformat().replace("+00:00", "Z")
    start_t = time.monotonic()
    frames = 0
    captured_unique = 0

    try:
        while is_pid_alive(pid) and user32.IsWindow(hwnd):
            if ff.poll() is not None:
                break
            ok = user32.PrintWindow(hwnd, hdc_mem, PW_RENDERFULLCONTENT)
            if ok:
                gdi32.GetDIBits(hdc_mem, hbmp, 0, height, buf, ctypes.byref(bmi), DIB_RGB_COLORS)
                captured_unique += 1
                raw_bytes = buf.raw
                elapsed = time.monotonic() - start_t
                target_frames = max(frames + 1, int(elapsed * fps) + 1)
                # Cap catch-up burst to 1s in case the system briefly suspended
                repeat = min(target_frames - frames, fps)
                try:
                    assert ff.stdin is not None
                    for _ in range(repeat):
                        ff.stdin.write(raw_bytes)
                        frames += 1
                except BrokenPipeError:
                    break
            next_due = start_t + (frames / max(1, fps))
            sleep_for = next_due - time.monotonic()
            if sleep_for > 0.002:
                time.sleep(sleep_for)
    finally:
        gdi32.SelectObject(hdc_mem, old_obj)
        gdi32.DeleteObject(hbmp)
        gdi32.DeleteDC(hdc_mem)
        user32.ReleaseDC(hwnd, hdc_win)
        try:
            if ff.stdin:
                ff.stdin.close()
        except Exception:
            pass
        try:
            ff.wait(timeout=8)
        except subprocess.TimeoutExpired:
            ff.kill()
        if log_path and err_file not in (None, subprocess.DEVNULL):
            err_file.close()

    if meta_out:
        try:
            with open(meta_out, "w", encoding="utf-8") as mf:
                json.dump(
                    {
                        "videoStartUtc": video_start_utc,
                        "width": width,
                        "height": height,
                        "fps": fps,
                        "frames": frames,
                        "uniqueGrabs": captured_unique,
                    },
                    mf,
                    indent=2,
                )
        except Exception:
            pass
    print(f"[REC] Captured {frames} output frames ({captured_unique} unique grabs, {width}x{height} @ {fps}fps) -> {out_mp4}")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Capture a Win32 window by PID to MP4 via PrintWindow + ffmpeg.")
    parser.add_argument("--pid", type=int, required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--fps", type=int, default=24)
    parser.add_argument("--wait-sec", type=float, default=10.0)
    parser.add_argument("--ffmpeg-log", default=None)
    parser.add_argument("--meta-out", default=None)
    args = parser.parse_args()
    return capture_window_loop(args.pid, os.path.abspath(args.out), args.fps, args.wait_sec, args.ffmpeg_log, args.meta_out)


if __name__ == "__main__":
    sys.exit(main())
