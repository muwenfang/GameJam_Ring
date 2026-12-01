# -*- coding: utf-8 -*-
"""1:1 放大校验：把箭身区域裁出来贴在暗底上，检查边缘是否有黑边/白边。"""
import png_io

p = r"D:\unity\GameJam_Ring\Assets\Resources\ElfRanger\ElfRanger_Arrow_00.png"
w, h, buf = png_io.decode(p)
box = (400, 60, 643, 150)  # 箭身 + 箭尖
cw = box[2] - box[0]
ch = box[3] - box[1]
scale = 3
W, H = cw * scale, ch * scale
canvas = png_io.new_canvas(W, H, (30, 36, 42, 255))
for y in range(ch):
    for x in range(cw):
        i = ((y + box[1]) * w + (x + box[0])) * 4
        a = buf[i + 3] / 255.0
        for dy in range(scale):
            for dx in range(scale):
                d = ((y * scale + dy) * W + (x * scale + dx)) * 4
                canvas[d] = int(buf[i] * a + canvas[d] * (1 - a))
                canvas[d + 1] = int(buf[i + 1] * a + canvas[d + 1] * (1 - a))
                canvas[d + 2] = int(buf[i + 2] * a + canvas[d + 2] * (1 - a))
png_io.encode(r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe\arrow_zoom.png", W, H, canvas)
print("ok", W, H)
