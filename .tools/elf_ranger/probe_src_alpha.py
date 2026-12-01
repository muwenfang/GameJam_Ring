# -*- coding: utf-8 -*-
"""探测源箭矢的 alpha 形态：半透明边缘是否为「压在白底上」的预乘形式。"""
import png_io

p = r"D:\unity\GameJam_Ring\.tools\elf_ranger\src\arrow\pflow_01.png"
w, h, buf = png_io.decode(p)

buckets = {}
for i in range(w * h):
    a = buf[i * 4 + 3]
    if a == 0 or a == 255:
        continue
    b = a // 32
    r, g, bl = buf[i * 4], buf[i * 4 + 1], buf[i * 4 + 2]
    acc = buckets.setdefault(b, [0, 0, 0, 0])
    acc[0] += r
    acc[1] += g
    acc[2] += bl
    acc[3] += 1

print("alpha bucket  count   avg R  avg G  avg B")
for b in sorted(buckets):
    r, g, bl, n = buckets[b]
    print("%3d-%3d      %5d  %6.1f %6.1f %6.1f" % (b * 32, b * 32 + 31, n, r / n, g / n, bl / n))

# 箭头尖附近的实际半透明像素样本
print("\nsamples near tip:")
cnt = 0
for i in range(w * h):
    x = i % w
    y = i // w
    if 560 < x < 630 and 90 < y < 120:
        a = buf[i * 4 + 3]
        if 20 < a < 240:
            print("  (%d,%d) a=%d rgb=(%d,%d,%d)" % (x, y, a, buf[i * 4], buf[i * 4 + 1], buf[i * 4 + 2]))
            cnt += 1
            if cnt >= 8:
                break
