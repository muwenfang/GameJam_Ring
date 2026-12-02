# -*- coding: utf-8 -*-
"""找每帧里「浅灰」连通域（头带 / 围巾），头带是宽而扁、位于人物上部的那个，
它的高度与宽度是姿势无关的尺度不变量。"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def gray_mask(w, h, buf):
    mask = bytearray(w * h)
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            i = base + x * 4
            if buf[i + 3] <= 180:
                continue
            lum = (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0
            if 110 <= lum <= 225:
                mask[y * w + x] = 1
    return mask


def comps(w, h, mask, min_area=40):
    seen = bytearray(w * h)
    out = []
    for y in range(h):
        for x in range(w):
            idx = y * w + x
            if seen[idx] or not mask[idx]:
                continue
            stack = [idx]
            seen[idx] = 1
            cells = []
            while stack:
                cur = stack.pop()
                cells.append(cur)
                cy, cx = divmod(cur, w)
                for dy in (-1, 0, 1):
                    ny = cy + dy
                    if ny < 0 or ny >= h:
                        continue
                    for dx in (-1, 0, 1):
                        nx = cx + dx
                        if nx < 0 or nx >= w:
                            continue
                        ni = ny * w + nx
                        if not seen[ni] and mask[ni]:
                            seen[ni] = 1
                            stack.append(ni)
            if len(cells) < min_area:
                continue
            xs = [c % w for c in cells]
            ys = [c // w for c in cells]
            out.append(dict(area=len(cells), x0=min(xs), x1=max(xs), y0=min(ys), y1=max(ys),
                            w=max(xs) - min(xs) + 1, h=max(ys) - min(ys) + 1))
    out.sort(key=lambda c: -c["area"])
    return out


for grp in ["Idle", "Run", "Jump", "Dodge"]:
    print("== %s" % grp)
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        cs = comps(w, h, gray_mask(w, h, buf))[:3]
        desc = " | ".join("%dx%d@(%d,%d) a=%d" % (c["w"], c["h"], c["x0"], c["y0"], c["area"]) for c in cs)
        print("  %-22s %s" % (os.path.basename(p)[:-4], desc))
