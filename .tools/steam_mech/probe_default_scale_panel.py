# -*- coding: utf-8 -*-
"""对不同放大系数做叠图：待机（红）+ 目标帧放大 s（青），找出头身重合的那个 s。"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"
ALPHA = 200
BASELINE = 490


def mask_box(w, h, buf):
    mask = bytearray(w * h)
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                mask[y * w + x] = 1
    return mask


def bottom_center(mask, w, h):
    for y in range(h - 1, -1, -1):
        xs = [x for x in range(w) if mask[y * w + x]]
        if xs:
            return y, (min(xs) + max(xs)) // 2
    return h - 1, w // 2


def panel(name_other, factors, out_name):
    w, h, idle = png_io.decode(os.path.join(ROOT, r"Idle\Default_Idle_00.png"))
    mi = mask_box(w, h, idle)
    bi_y, bi_x = bottom_center(mi, w, h)

    sw, sh, other = png_io.decode(os.path.join(ROOT, name_other))

    W = w * len(factors)
    canvas = png_io.new_canvas(W, h, (16, 18, 22, 255))
    for k, s in enumerate(factors):
        nw, nh, scaled = png_io.scale_bilinear(sw, sh, other, s)
        ms = mask_box(nw, nh, scaled)
        by, bx = bottom_center(ms, nw, nh)
        ox = k * w + (bi_x - bx)
        oy = BASELINE - by
        for y in range(nh):
            ty = y + oy
            if ty < 0 or ty >= h:
                continue
            for x in range(nw):
                tx = x + ox
                if tx < 0 or tx >= W:
                    continue
                lx = tx - k * w
                a = mi[ty * w + lx] if 0 <= lx < w and 0 <= ty < h else 0
                b = ms[y * nw + x]
                if not a and not b:
                    continue
                d = ((ty * W + tx)) * 4
                if a and b:
                    canvas[d], canvas[d + 1], canvas[d + 2] = 235, 235, 235
                elif a:
                    canvas[d], canvas[d + 1], canvas[d + 2] = 225, 60, 60
                else:
                    canvas[d], canvas[d + 1], canvas[d + 2] = 60, 205, 215
        # 面板分隔
        for y in range(h):
            d = (y * W + k * w) * 4
            canvas[d] = canvas[d + 1] = canvas[d + 2] = 90

    png_io.encode(os.path.join(OUT, out_name), W, h, canvas)
    print("panel", out_name, factors)


panel(r"Dodge\Default_Dodge_00.png", [1.20, 1.30, 1.40], "scale_panel_dodge.png")
panel(r"Jump\Default_Jump_00.png", [1.20, 1.30, 1.40], "scale_panel_jump.png")
