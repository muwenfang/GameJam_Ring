# -*- coding: utf-8 -*-
"""用「四肢笔画粗细」估尺度：每行黑色游程的中位宽度，与姿势无关，只跟整体缩放走。"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def stroke_widths(w, h, buf, alpha=200, lum=90, lo=6, hi=70):
    vals = []
    for y in range(h):
        base = y * w * 4
        run = 0
        for x in range(w):
            i = base + x * 4
            dark = buf[i + 3] > alpha and (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0 <= lum
            if dark:
                run += 1
            else:
                if lo <= run <= hi:
                    vals.append(run)
                run = 0
        if lo <= run <= hi:
            vals.append(run)
    vals.sort()
    if not vals:
        return None
    return vals[len(vals) // 2], vals[int(len(vals) * 0.75)], len(vals)


print("%-24s %6s %6s" % ("file", "中位", "75分位"))
base = None
for grp in ["Idle", "Run", "Jump", "Dodge"]:
    rs = []
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        m = stroke_widths(w, h, buf)
        if grp == "Idle":
            base = m[0]
        rs.append(m[0])
        print("%-24s %6d %6d" % (os.path.basename(p)[:-4], m[0], m[1]))
    rs.sort()
    print("  → %s 中位笔画 %d，相对待机 %.3f" % (grp, rs[len(rs) // 2], rs[len(rs) // 2] / float(base)))
