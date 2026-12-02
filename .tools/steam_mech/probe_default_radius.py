# -*- coding: utf-8 -*-
"""用头球曲率估尺度：由 w(k) = 2*sqrt(2rk - k^2) 反解半径 r，取 k=2..6 的中位。

只看头部最上面几行，那里不会有手臂/围巾干扰（飘带都在更下方或侧向）。
"""
import os
import glob
import sys
import math

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def widths(w, h, buf, alpha=200, lum=90):
    out = [0] * h
    for y in range(h):
        base = y * w * 4
        lo = hi = None
        for x in range(w):
            i = base + x * 4
            if buf[i + 3] <= alpha:
                continue
            if (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0 <= lum:
                if lo is None:
                    lo = x
                hi = x
        out[y] = 0 if lo is None else hi - lo + 1
    return out


def radius(ws):
    top = next((y for y, v in enumerate(ws) if v > 0), None)
    if top is None:
        return None
    est = []
    for k in range(2, 9):
        if top + k >= len(ws):
            break
        wk = ws[top + k]
        if wk <= 4:
            continue
        r = (wk * wk / 4.0 + k * k) / (2.0 * k)
        if 20 <= r <= 120:
            est.append(r)
    if not est:
        return None
    est.sort()
    return est[len(est) // 2]


groups = {}
for grp in ["Idle", "Run", "Jump", "Dodge"]:
    vals = []
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        r = radius(widths(w, h, buf))
        vals.append((os.path.basename(p)[:-4], r))
        print("%-24s r=%.1f" % (vals[-1][0], r if r else -1))
    groups[grp] = vals

ref = groups["Idle"][0][1]
print("\n相对待机的缩放（按头球半径）：")
for grp, vals in groups.items():
    rs = sorted(v for _, v in vals if v)
    med = rs[len(rs) // 2]
    print("  %-6s 中位 r=%.1f  → 应为待机的 %.3f 倍，需放大 %.3f" % (grp, med, med / ref, ref / med))
