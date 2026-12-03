# -*- coding: utf-8 -*-
"""裁剪放大单帧局部，检查碎点/边缘质量。用法: crop_zoom.py <png> x0 y0 x1 y1 <scale> <out>"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

src, x0, y0, x1, y1, scale, out = sys.argv[1:8]
x0, y0, x1, y1 = int(x0), int(y0), int(x1), int(y1)
scale = float(scale)

w, h, buf = png_io.decode(src)
cw, ch = x1 - x0, y1 - y0
W, H = int(cw * scale), int(ch * scale)
canvas = png_io.new_canvas(W, H, (24, 28, 34, 255))

for y in range(ch):
    for x in range(cw):
        i = ((y + y0) * w + (x + x0)) * 4
        a = buf[i + 3] / 255.0
        if a <= 0.001:
            continue
        for dy in range(int(scale)):
            for dx in range(int(scale)):
                d = ((y * int(scale) + dy) * W + (x * int(scale) + dx)) * 4
                canvas[d] = int(buf[i] * a + canvas[d] * (1 - a))
                canvas[d + 1] = int(buf[i + 1] * a + canvas[d + 1] * (1 - a))
                canvas[d + 2] = int(buf[i + 2] * a + canvas[d + 2] * (1 - a))

png_io.encode(out, W, H, canvas)
print("ok", out, W, H)
