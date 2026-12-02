# -*- coding: utf-8 -*-
"""量默认形象各帧的「人物尺度」：整体包围盒 + 头部宽度（顶部若干行的最大横向跨度）。

若某组帧的头部宽度与待机明显不同，说明该组素材是另一次渲染/另一套画布尺度，
直接按同一 PPU 播放就会「跳跃、闪避时人变大/变小」。
"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
ALPHA = 8


def measure(w, h, buf):
    ys, xs = [], []
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                ys.append(y)
                xs.append(x)
    if not ys:
        return None
    top, bottom = min(ys), max(ys)
    left, right = min(xs), max(xs)
    # 头部：取轮廓顶部往下 8% 的行，量最大横向跨度（头的直径）
    band = max(4, int((bottom - top) * 0.08))
    head_w = 0
    for y in range(top, min(bottom, top + band) + 1):
        base = y * w * 4
        row = [x for x in range(w) if buf[base + x * 4 + 3] > ALPHA]
        if row:
            head_w = max(head_w, max(row) - min(row) + 1)
    return dict(w=right - left + 1, h=bottom - top + 1, top=top, bottom=bottom,
                head=head_w, cx=(left + right) // 2)


for grp in ["Idle", "Run", "Jump", "Dodge"]:
    print("== %s" % grp)
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        m = measure(w, h, buf)
        print("  %-22s 高%3d 宽%3d 头宽%3d 顶%3d 底%3d 中心x%3d" % (
            os.path.basename(p), m["h"], m["w"], m["head"], m["top"], m["bottom"], m["cx"]))
