# -*- coding: utf-8 -*-
"""只量「黑色身体」的头部直径：排除浅灰围巾/头带，避免把飘带算进头宽。"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def black_mask(w, h, buf, lum=70, alpha=8):
    mask = bytearray(w * h)
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            i = base + x * 4
            if buf[i + 3] <= alpha:
                continue
            r, g, b = buf[i], buf[i + 1], buf[i + 2]
            if (r + g + b) / 3.0 < lum:
                mask[y * w + x] = 1
    return mask


def rows(mask, w, h):
    out = {}
    for y in range(h):
        base = y * w
        xs = [x for x in range(w) if mask[base + x]]
        if xs:
            out[y] = (min(xs), max(xs), max(xs) - min(xs) + 1)
    return out


def head_diameter(mask, w, h):
    r = rows(mask, w, h)
    if not r:
        return None
    top = min(r)
    bottom = max(r)
    # 头顶往下 6%~22% 之间取最大宽度（头球最宽处），避开肩膀
    lo = top + int((bottom - top) * 0.06)
    hi = top + int((bottom - top) * 0.22)
    widths = [r[y][2] for y in range(lo, min(hi, bottom) + 1) if y in r]
    if not widths:
        return None
    return dict(top=top, bottom=bottom, head=max(widths), h=bottom - top + 1)


print("%-24s %5s %5s %5s" % ("file", "头宽", "身高", "头顶"))
for grp in ["Idle", "Run", "Jump", "Dodge"]:
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        m = head_diameter(black_mask(w, h, buf), w, h)
        print("%-24s %5d %5d %5d" % (os.path.basename(p)[:-4], m["head"], m["h"], m["top"]))
