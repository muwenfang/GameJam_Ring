# -*- coding: utf-8 -*-
"""默认形象帧的落地校验图：每帧并排，画出脚底基准线 y=490 与画布中线 x=256。"""
import os
import glob
import png_io

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"
os.makedirs(OUT, exist_ok=True)

BASELINE = 490
CENTER = 256
SCALE = 0.55


def strip(group):
    files = sorted(glob.glob(os.path.join(ROOT, group, "*.png")))
    imgs = [png_io.decode(f) for f in files]
    w, h = imgs[0][0], imgs[0][1]
    cw, ch = int(w * SCALE), int(h * SCALE)
    pad = 6
    W = cw * len(imgs) + pad * (len(imgs) + 1)
    H = ch + pad * 2
    canvas = png_io.new_canvas(W, H, (30, 34, 40, 255))

    for k, (iw, ih, buf) in enumerate(imgs):
        ox = pad + k * (cw + pad)
        sw, sh, small = png_io.scale_nearest(iw, ih, buf, SCALE)
        png_io.blit(W, H, canvas, sw, sh, small, ox, pad, 1.0)
        # 画布中线（竖直）
        for y in range(H):
            d = (y * W + ox + int(CENTER * SCALE)) * 4
            canvas[d] = 70
            canvas[d + 1] = 90
            canvas[d + 2] = 120
        # 脚底基准线（水平）
        gy = pad + int(BASELINE * SCALE)
        for x in range(ox, ox + cw):
            d = (gy * W + x) * 4
            canvas[d] = 220
            canvas[d + 1] = 80
            canvas[d + 2] = 80

    out = os.path.join(OUT, "default_%s_feet.png" % group)
    png_io.encode(out, W, H, canvas)
    print("sheet", out, W, H)


for g in ["Idle", "Run", "Jump", "Dodge"]:
    strip(g)
