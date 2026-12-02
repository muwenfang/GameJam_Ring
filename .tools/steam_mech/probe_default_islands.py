# -*- coding: utf-8 -*-
"""扫默认形象各帧的孤立小碎点（连通域面积很小的 alpha 岛），确认是否需要清理。"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def islands(w, h, buf):
    seen = bytearray(w * h)
    out = []
    for y in range(h):
        for x in range(w):
            idx = y * w + x
            if seen[idx] or buf[idx * 4 + 3] <= 8:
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
                        if not seen[ni] and buf[ni * 4 + 3] > 8:
                            seen[ni] = 1
                            stack.append(ni)
            xs = [c % w for c in cells]
            ys = [c // w for c in cells]
            out.append((len(cells), min(xs), max(xs), min(ys), max(ys)))
    out.sort(reverse=True)
    return out


for grp in ["Idle", "Run", "Jump", "Dodge"]:
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        isl = islands(w, h, buf)
        main = isl[0][0] if isl else 0
        small = [i for i in isl[1:] if i[0] < max(200, main * 0.01)]
        if small:
            print("%-22s 主连通域 %d px，碎片 %d 个：%s" % (
                os.path.basename(p), main, len(small), small[:6]))
