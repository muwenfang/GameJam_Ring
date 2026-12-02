# -*- coding: utf-8 -*-
"""1:1 对照：把待机 / 跑动 / 跳跃 / 闪避各取一帧并排，共基线，肉眼比对人物大小。"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe\default_scale_compare.png"
BASELINE = 490

picks = [
    ("Idle_00", r"Idle\Default_Idle_00.png"),
    ("Run_00", r"Run\Default_Run_00.png"),
    ("Jump_00", r"Jump\Default_Jump_00.png"),
    ("Jump_03", r"Jump\Default_Jump_03.png"),
    ("Dodge_00", r"Dodge\Default_Dodge_00.png"),
]

imgs = [png_io.decode(os.path.join(ROOT, p)) for _, p in picks]
w, h = imgs[0][0], imgs[0][1]
gap = 4
W = (w + gap) * len(imgs)
H = h
canvas = png_io.new_canvas(W, H, (28, 32, 38, 255))
for k, (name, (iw, ih, buf)) in enumerate(zip([p[0] for p in picks], imgs)):
    png_io.blit(W, H, canvas, iw, ih, buf, k * (w + gap), 0, 1.0)
    # 基线
    for x in range(k * (w + gap), k * (w + gap) + w):
        d = (BASELINE * W + x) * 4
        canvas[d] = 230
        canvas[d + 1] = 70
        canvas[d + 2] = 70
    # 竖直分隔
    for y in range(H):
        d = (y * W + k * (w + gap) - 1) * 4
        canvas[d] = canvas[d + 1] = canvas[d + 2] = 80

png_io.encode(OUT, W, H, canvas)
print("ok", OUT, W, H)
