# -*- coding: utf-8 -*-
"""探查玩家标记源图：尺寸 / alpha / 白底 / 主色。"""
import sys, os
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "elf_ranger"))
import png_io

SRC = r"C:\Users\Muwen\.workbuddy\clipboard-images\clipboard-2026-12-03T11-50-22-705Z-44999f54.png"

w, h, buf = png_io.decode(SRC)
print("size", w, h)

# 四角与边缘采样
def px(x, y):
    i = (y * w + x) * 4
    return tuple(buf[i:i + 4])

print("corners", px(0, 0), px(w - 1, 0), px(0, h - 1), px(w - 1, h - 1))
print("center", px(w // 2, h // 2))

# alpha 分布
alphas = {}
for i in range(3, len(buf), 4):
    alphas[buf[i]] = alphas.get(buf[i], 0) + 1
print("alpha hist (top5)", sorted(alphas.items(), key=lambda kv: -kv[1])[:5])

# 颜色直方图
cols = {}
for i in range(0, len(buf), 4):
    key = (buf[i], buf[i + 1], buf[i + 2], buf[i + 3])
    cols[key] = cols.get(key, 0) + 1
print("colors total", len(cols))
for k, v in sorted(cols.items(), key=lambda kv: -kv[1])[:12]:
    print("  ", k, v)

print("bbox", png_io.alpha_bbox(w, h, buf))
