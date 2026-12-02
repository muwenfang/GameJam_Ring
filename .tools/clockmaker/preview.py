# -*- coding: utf-8 -*-
"""钟表师接触表：每组一行，底部画一条参考线检查脚底是否齐平。"""
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P

D = os.path.join(ROOT, "Assets", "Resources", "Clockmaker")
OUT = os.path.join(ROOT, ".tools", "clockmaker")

F = 0.30
COLS = 10
FEET_Y = 1023
LINE = (255, 64, 64, 255)
BG = (30, 32, 38, 255)

GROUPS = [("Idle", 8), ("Run", 4), ("Attack", 8), ("Attack2", 6),
          ("Attack3", 8), ("Id", 8), ("Jump", 10), ("Dodge", 8), ("Superego", 7)]

cw, ch = int(640 * F), int(1024 * F)
W, H = cw * COLS, ch * len(GROUPS)
sheet = P.new_canvas(W, H, BG)

report = []
for r, (g, n) in enumerate(GROUPS):
    for c in range(n):
        p = os.path.join(D, "Clockmaker_%s_%02d.png" % (g, c))
        if not os.path.exists(p):
            report.append("%s_%02d 缺失" % (g, c))
            continue
        w, h, buf = P.decode(p)
        # 该帧不透明包围盒
        x0, y0, x1, y1 = w, h, -1, -1
        for y in range(h):
            b = y * w
            for x in range(w):
                if buf[(b + x) * 4 + 3] > 8:
                    if x < x0: x0 = x
                    if x > x1: x1 = x
                    if y < y0: y0 = y
                    if y > y1: y1 = y
        if x1 < 0:
            report.append("%s_%02d 空白" % (g, c))
            continue
        report.append("%s_%02d %dx%d 底y=%d" % (g, c, x1 - x0 + 1, y1 - y0 + 1, y1))
        sw, sh, sb = P.scale_nearest(w, h, buf, F)
        P.blit(W, H, sheet, sw, sh, sb, c * cw, r * ch)

# 参考线：每行在脚底处画一条
for r in range(len(GROUPS)):
    ly = r * ch + int(FEET_Y * F)
    if ly >= H:
        continue
    for x in range(0, W, 8):
        for dx in range(4):
            if x + dx < W:
                i = (ly * W + x + dx) * 4
                sheet[i:i + 4] = bytes(LINE)

P.encode(os.path.join(OUT, "preview.png"), W, H, sheet)
print("preview.png %dx%d" % (W, H))
print("\n".join(report))
