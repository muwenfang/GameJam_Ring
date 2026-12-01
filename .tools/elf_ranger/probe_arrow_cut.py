# -*- coding: utf-8 -*-
"""诊断箭矢序列帧：尺寸、alpha 包围盒、偏白残留像素，并输出暗底联系表。"""
import os
import glob
import time
import png_io

SRC = r"D:\unity\GameJam_Ring\.tools\elf_ranger\src\arrow"
DST = r"D:\unity\GameJam_Ring\Assets\Resources\ElfRanger"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"
os.makedirs(OUT, exist_ok=True)


def stats(w, h, buf, name):
    n = w * h
    nz = solid = white = 0
    x0 = y0 = 10 ** 9
    x1 = y1 = -1
    sx0 = sy0 = 10 ** 9
    sx1 = sy1 = -1
    for i in range(n):
        a = buf[i * 4 + 3]
        if a > 8:
            nz += 1
            x = i % w
            y = i // w
            if x < x0: x0 = x
            if x > x1: x1 = x
            if y < y0: y0 = y
            if y > y1: y1 = y
            r, g, b = buf[i * 4], buf[i * 4 + 1], buf[i * 4 + 2]
            if r > 235 and g > 235 and b > 235:
                white += 1
        if a > 220:
            solid += 1
            x = i % w
            y = i // w
            if x < sx0: sx0 = x
            if x > sx1: sx1 = x
            if y < sy0: sy0 = y
            if y > sy1: sy1 = y
    print("%-26s %4dx%-4d soft=(%d,%d,%d,%d) solid=(%d,%d,%d,%d) nz=%d solidpx=%d white=%d" % (
        name, w, h, x0, y0, x1, y1, sx0, sy0, sx1, sy1, nz, solid, white))


def sheet(paths, out, bg=(26, 28, 34), factor=0.5):
    imgs = []
    for p in paths:
        imgs.append(png_io.decode(p))
    cw = int(max(i[0] for i in imgs) * factor)
    ch = int(max(i[1] for i in imgs) * factor)
    canvas = png_io.new_canvas(cw, ch * len(imgs), bg + (255,))
    for i, (w, h, buf) in enumerate(imgs):
        sw, sh, small = png_io.scale_nearest(w, h, buf, factor)
        png_io.blit(cw, ch * len(imgs), canvas, sw, sh, small, 0, i * ch)
        for x in range(cw):
            d = ((i * ch) * cw + x) * 4
            canvas[d] = canvas[d + 1] = canvas[d + 2] = 70
    png_io.encode(out, cw, ch * len(imgs), canvas)
    print("sheet ->", out, cw, ch * len(imgs))


t0 = time.time()
srcs = sorted(glob.glob(os.path.join(SRC, "pflow_*.png")))
dsts = sorted(glob.glob(os.path.join(DST, "ElfRanger_Arrow_*.png")))
print("src", len(srcs), "dst", len(dsts))

print("=== SRC ===")
for p in srcs:
    w, h, buf = png_io.decode(p)
    stats(w, h, buf, os.path.basename(p))

print("=== DST ===")
for p in dsts:
    w, h, buf = png_io.decode(p)
    stats(w, h, buf, os.path.basename(p))

sheet(srcs, os.path.join(OUT, "arrow_src_dark.png"))
sheet(dsts, os.path.join(OUT, "arrow_dst_dark.png"))
print("elapsed %.1fs" % (time.time() - t0))
