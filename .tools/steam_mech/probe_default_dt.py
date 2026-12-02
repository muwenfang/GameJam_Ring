# -*- coding: utf-8 -*-
"""距离变换找「最大内切圆」：头部是人物最圆的实心块，其半径可当尺度不变量。

输出每帧前 3 个内切圆（半径, 圆心），并判断圆心是否位于人物上部（头）。
"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
INF = 1 << 20


def dist_transform(w, h, mask):
    d = [INF if mask[i] else 0 for i in range(w * h)]
    for y in range(h):
        base = y * w
        for x in range(w):
            i = base + x
            if d[i] == 0:
                continue
            best = d[i]
            if x > 0:
                best = min(best, d[i - 1] + 3)
                if y > 0:
                    best = min(best, d[i - w - 1] + 4)
                if y + 1 < h:
                    best = min(best, d[i + w - 1] + 4)
            if y > 0:
                best = min(best, d[i - w] + 3)
            d[i] = best
    for y in range(h - 1, -1, -1):
        base = y * w
        for x in range(w - 1, -1, -1):
            i = base + x
            if d[i] == 0:
                continue
            best = d[i]
            if x + 1 < w:
                best = min(best, d[i + 1] + 3)
                if y + 1 < h:
                    best = min(best, d[i + w + 1] + 4)
                if y > 0:
                    best = min(best, d[i - w + 1] + 4)
            if y + 1 < h:
                best = min(best, d[i + w] + 3)
            d[i] = best
    return [v / 3.0 for v in d]


def mask_of(w, h, buf, alpha=200, lum=255):
    m = bytearray(w * h)
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            i = base + x * 4
            if buf[i + 3] > alpha and (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0 <= lum:
                m[y * w + x] = 1
    return m


def top_circles(w, h, d, k=3):
    cand = []
    for y in range(h):
        base = y * w
        for x in range(w):
            v = d[base + x]
            if 8 < v < 120:
                cand.append((v, x, y))
    cand.sort(reverse=True)
    picked = []
    for v, x, y in cand:
        if all(abs(x - px) > 20 or abs(y - py) > 20 for _, px, py in picked):
            picked.append((v, x, y))
        if len(picked) >= k:
            break
    return picked


for grp in ["Idle", "Run", "Jump", "Dodge"]:
    print("== %s" % grp)
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        m = mask_of(w, h, buf)
        ys = [i // w for i, v in enumerate(m) if v]
        top, bottom = min(ys), max(ys)
        d = dist_transform(w, h, m)
        cs = top_circles(w, h, d)
        rel = ["r=%.1f@(x%d,y%d,上%.0f%%)" % (v, x, y, 100.0 * (y - top) / max(1, bottom - top))
               for v, x, y in cs]
        print("  %-22s %s" % (os.path.basename(p)[:-4], " | ".join(rel)))
