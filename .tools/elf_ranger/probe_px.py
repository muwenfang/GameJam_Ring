# -*- coding: utf-8 -*-
import png_io
p = r"D:\unity\GameJam_Ring\Assets\Resources\ElfRanger\ElfRanger_Arrow_00.png"
w, h, buf = png_io.decode(p)
print("size", w, h)
for (x, y) in [(0, 0), (5, 5), (100, 100), (640, 105), (320, 200), (10, 200)]:
    i = (y * w + x) * 4
    print((x, y), buf[i], buf[i + 1], buf[i + 2], buf[i + 3])
# 统计 alpha 值分布
from collections import Counter
c = Counter(buf[3::4])
print("alpha dist", c.most_common(6))
c2 = Counter(buf[0::4])
print("R dist", c2.most_common(6))
