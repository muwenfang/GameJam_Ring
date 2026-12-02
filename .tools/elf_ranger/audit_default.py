# -*- coding: utf-8 -*-
"""审计默认形象（DefaultCharacter）序列帧：尺寸、alpha、PPU/pivot、帧间差异。"""
import os
import glob
import png_io

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def meta_of(path):
    txt = open(path + ".meta", encoding="utf-8").read()
    ppu = pivot = size = None
    for line in txt.splitlines():
        s = line.strip()
        if s.startswith("spritePixelsToUnits:"):
            ppu = s.split(":")[1].strip()
        elif s.startswith("spritePivot:"):
            pivot = s
        elif s.startswith("alignment:"):
            size = s
    return ppu, size, pivot


for grp in ["Idle", "Run", "Jump", "Dodge"]:
    files = sorted(glob.glob(os.path.join(ROOT, grp, "*.png")))
    print("== %s  n=%d" % (grp, len(files)))
    prev = None
    for f in files:
        w, h, buf = png_io.decode(f)
        a = buf[3::4]
        nz = sum(1 for v in a if v > 8)
        ys = [i // w for i, v in enumerate(a) if v > 8]
        xs = [i % w for i, v in enumerate(a) if v > 8]
        ppu, align, pivot = meta_of(f)
        diff = "-"
        if prev is not None:
            d = sum(1 for i in range(0, len(buf), 4) if buf[i:i + 3] != prev[i:i + 3])
            diff = "%d px(%.1f%%)" % (d, 100.0 * d / (w * h))
        print("  %-22s %dx%d alpha nz=%d bbox x[%d..%d] y[%d..%d] ppu=%s %s %s diff_vs_prev=%s" % (
            os.path.basename(f), w, h, nz, min(xs), max(xs), min(ys), max(ys), ppu, align, pivot, diff))
        prev = buf
