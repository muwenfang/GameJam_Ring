# -*- coding: utf-8 -*-
"""用「头顶往下 k 行的宽度」估尺度：头球大小与姿势无关，只有整体缩放会改变它。

w_s(k) ≈ s * w_1(k/s)，在同一 k 上取比值即可得到相对待机的缩放系数。
"""
import os
import glob
import sys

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


KS = [2, 4, 6, 8, 10, 14, 18]

def sample(ws):
    top = next((y for y, v in enumerate(ws) if v > 0), None)
    if top is None:
        return None
    return [ws[top + k] if top + k < len(ws) else 0 for k in KS], top


ref = None
print("%-24s %s" % ("file", "  ".join("k%-2d" % k for k in KS)))
for grp in ["Idle", "Run", "Jump", "Dodge"]:
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        vals, top = sample(widths(w, h, buf))
        if grp == "Idle":
            ref = vals
        ratio = ""
        if ref and vals:
            rs = [vals[i] / float(ref[i]) for i in range(len(KS)) if ref[i] > 8 and vals[i] > 0]
            if rs:
                rs.sort()
                ratio = " 比例中位 %.3f" % rs[len(rs) // 2]
        print("%-24s %s%s" % (os.path.basename(p)[:-4], "  ".join("%3d" % v for v in vals), ratio))
