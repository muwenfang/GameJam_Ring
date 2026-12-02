# -*- coding: utf-8 -*-
"""叠图比对：待机（红）与目标帧（青）按「头顶 + 脚底」对齐后叠加，看头身是否同尺度。"""
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"
ALPHA = 200


def mask_and_box(w, h, buf):
    mask = bytearray(w * h)
    ymin, ymax, xmin, xmax = h, -1, w, -1
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                mask[y * w + x] = 1
                if y < ymin: ymin = y
                if y > ymax: ymax = y
                if x < xmin: xmin = x
                if x > xmax: xmax = x
    # 头顶水平中心
    xs = [x for x in range(w) if ymin < h and mask[ymin * w + x]]
    cx = (min(xs) + max(xs)) // 2 if xs else (xmin + xmax) // 2
    return mask, ymin, cx


def overlay(name_a, name_b, out):
    wa, ha, ba = png_io.decode(os.path.join(ROOT, name_a))
    wb, hb, bb = png_io.decode(os.path.join(ROOT, name_b))
    ma, ta, cxa = mask_and_box(wa, ha, ba)
    mb, tb, cxb = mask_and_box(wb, hb, bb)
    w, h = wa, ha
    canvas = png_io.new_canvas(w, h, (18, 20, 24, 255))
    for y in range(h):
        for x in range(w):
            a = ma[y * w + x]
            bx = x + (cxa - cxb)
            b = mb[y * w + bx] if 0 <= bx < w else 0
            d = (y * w + x) * 4
            if a and b:
                canvas[d], canvas[d + 1], canvas[d + 2] = 235, 235, 235
            elif a:
                canvas[d], canvas[d + 1], canvas[d + 2] = 230, 70, 70
            elif b:
                canvas[d], canvas[d + 1], canvas[d + 2] = 60, 200, 210
            else:
                canvas[d], canvas[d + 1], canvas[d + 2] = 18, 20, 24
    png_io.encode(os.path.join(OUT, out), w, h, canvas)
    print("overlay", out, "idle top", ta, "other top", tb)


overlay(r"Idle\Default_Idle_00.png", r"Dodge\Default_Dodge_00.png", "overlay_idle_dodge.png")
overlay(r"Idle\Default_Idle_00.png", r"Jump\Default_Jump_00.png", "overlay_idle_jump.png")
