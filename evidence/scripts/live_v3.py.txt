# -*- coding: utf-8 -*-
"""真机验证公共层（v3 轮）：与 live.py 同源，只把截图目录换到 arcade_v020_v3。"""
import json
import os
import struct
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from mcp_cli import mcp_tool, payload, q   # noqa: E402

SHOTS = r"D:\0TavernWeave\probably-stolen\shots\arcade_v020_v3"
STATE = os.path.join(HERE, "session.json")

with open(STATE, encoding="utf-8-sig") as _f:
    _s = json.load(_f)
SID = _s["SID"]
WID = _s["WID"]


def refresh_ids():
    global SID, WID
    with open(STATE, encoding="utf-8-sig") as f:
        s = json.load(f)
    SID, WID = s["SID"], s["WID"]
    return SID, WID


def probe(cmd, timeout=240):
    return payload(mcp_tool("call_probe",
                            {"session_id": SID, "world_id": WID, "command": cmd},
                            timeout=timeout))


def png_size(path):
    with open(path, "rb") as f:
        head = f.read(33)
    if head[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError("not a png: " + path)
    w, h = struct.unpack(">II", head[16:24])
    return w, h


class ShotError(Exception):
    pass


def shot(name, frames=3, settle=0.2, timeout=15.0):
    os.makedirs(SHOTS, exist_ok=True)
    path = os.path.join(SHOTS, name if name.endswith(".png") else name + ".png")
    if os.path.exists(path):
        os.remove(path)
    probe("shotreset")
    base = name[:-4] if name.endswith(".png") else name
    arm = probe("shot %s %d" % (base, frames))
    if not arm.get("ok"):
        raise ShotError("arm failed: " + json.dumps(arm, ensure_ascii=False)[:300])
    time.sleep(settle)
    return collect(base, timeout=timeout)


def collect(name, timeout=15.0):
    path = os.path.join(SHOTS, name if name.endswith(".png") else name + ".png")
    info = {}
    deadline = time.time() + timeout
    while time.time() < deadline:
        info = probe("shotinfo")
        if info.get("state") in ("done", "error"):
            break
        time.sleep(0.15)
    if info.get("state") != "done":
        raise ShotError("shot not done: " + json.dumps(info, ensure_ascii=False)[:300])
    if not os.path.exists(path):
        raise ShotError("probe says done but file missing: " + path)
    w, h = png_size(path)
    size = os.path.getsize(path)
    rec = {
        "name": os.path.basename(path), "path": path, "width": w, "height": h,
        "bytes": size, "probeWidth": info.get("width"), "probeHeight": info.get("height"),
        "nonBlackPermille": info.get("nonBlackPermille"),
        "sprite": info.get("sprite"), "line": info.get("line"),
    }
    print("   [shot] %-34s %dx%d  %d bytes  nonBlack=%s‰  sprite=%s" %
          (rec["name"], w, h, size, rec["nonBlackPermille"], rec.get("sprite")))
    assert (w, h) == (1920, 1080), "分辨率不是 1920x1080：%dx%d (%s)" % (w, h, path)
    assert size > 30000, "截图太小，可能没画东西：%d" % size
    if rec["nonBlackPermille"] is not None:
        assert rec["nonBlackPermille"] > 30, "截图几乎全黑：%s‰" % rec["nonBlackPermille"]
    return rec


def wait(seconds=0.5):
    time.sleep(seconds)


RESULTS = {"checks": []}


def step(name, cond, detail=None):
    ok = bool(cond)
    print("   [%s] %s%s" % ("PASS" if ok else "FAIL", name,
                           "" if detail is None else "  -> " + json.dumps(detail, ensure_ascii=False)[:300]))
    RESULTS["checks"].append({"name": name, "ok": ok, "detail": detail})
    return ok


def save(name="result_v3.json"):
    p = os.path.join(HERE, name)
    with open(p, "w", encoding="utf-8") as f:
        json.dump(RESULTS, f, ensure_ascii=False, indent=1)
    print("saved ->", p)
    return p
