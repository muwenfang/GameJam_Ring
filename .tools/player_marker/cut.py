# -*- coding: utf-8 -*-
"""把白底倒三角图标转成透明 PNG（含抗锯齿 alpha），并输出放大预览供目视检查。"""
import sys, os
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "elf_ranger"))
import png_io

SRC = r"C:\Users\Muwen\.workbuddy\clipboard-images\clipboard-2026-12-03T11-50-22-705Z-44999f54.png"
OUT_DIR = os.path.dirname(os.path.abspath(__file__))

w, h, buf = png_io.decode(SRC)

def is_green(r, g, b):
    """浅绿填充（含其与白的过渡）判定。"""
    return g > r + 4 and g > b + 4

def key_white(r, g, b):
    """白键控：返回 (alpha 0..1, 反解后的颜色)。"""
    # 前景色 F 取「黑描边」为 0；绿区单独处理
    mn = min(r, g, b)
    a = (255.0 - mn) / 255.0
    return a

out = bytearray(len(buf))
for i in range(0, len(buf), 4):
    r, g, b = buf[i], buf[i + 1], buf[i + 2]
    if is_green(r, g, b):
        # 绿区：只要不是纯白附近的淡绿，就整块不透明，保留原色
        # 与白混合的淡绿（r>248）视为背景过渡，按白键控走
        if r >= 250 and g >= 252:
            a = (255.0 - min(r, g, b)) / 255.0
            out[i], out[i + 1], out[i + 2] = r, g, b
            out[i + 3] = int(max(0.0, min(1.0, a)) * 255)
        else:
            out[i], out[i + 1], out[i + 2] = r, g, b
            out[i + 3] = 255
        continue
    a = key_white(r, g, b)
    if a <= 0.02:
        out[i], out[i + 1], out[i + 2], out[i + 3] = 0, 0, 0, 0
        continue
    # 反解：P = a*F + (1-a)*255，F 取黑边 0 → F = (P - (1-a)*255)/a
    f = [(buf[i + c] - (1.0 - a) * 255.0) / a for c in range(3)]
    f = [max(0, min(255, int(round(v)))) for v in f]
    out[i], out[i + 1], out[i + 2] = f
    out[i + 3] = int(a * 255)

box = png_io.alpha_bbox(w, h, out, thr=2)
print("bbox", box)
cw, ch, cropped = png_io.crop(w, h, out, box)
print("cropped", cw, ch)

dst = os.path.join(OUT_DIR, "marker.png")
png_io.encode(dst, cw, ch, cropped)

# 预览：贴到浅灰/深灰两种背景上，放大 3 倍
for name, bg in (("preview_light.png", (200, 200, 200, 255)), ("preview_dark.png", (40, 40, 40, 255))):
    canvas = png_io.new_canvas(cw, ch, bg)
    png_io.blit(cw, ch, canvas, cw, ch, cropped, 0, 0)
    pw, ph, pbuf = png_io.scale_nearest(cw, ch, canvas, 3)
    png_io.encode(os.path.join(OUT_DIR, name), pw, ph, pbuf)

print("done")
