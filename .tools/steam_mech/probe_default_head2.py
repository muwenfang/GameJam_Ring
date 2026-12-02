# -*- coding: utf-8 -*-
"""用「头部高度（头顶到脖子最细处）」做尺度不变量。

姿势变化只改四肢，头球大小与头高在整批素材里应当是常数；
若某组帧的头高系统性偏小，就是该组素材整体被缩小过。
"""
import os
import glob
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"


def row_widths(w, h, buf, lum=80, alpha=200):
    out = []
    for y in range(h):
        base = y * w * 4
        lo, hi = None, None
        for x in range(w):
            i = base + x * 4
            if buf[i + 3] <= alpha:
                continue
            if (buf[i] + buf[i + 1] + buf[i + 2]) / 3.0 < lum:
                if lo is None:
                    lo = x
                hi = x
        out.append(0 if lo is None else hi - lo + 1)
    return out


def head_metrics(widths):
    top = next((y for y, v in enumerate(widths) if v > 0), None)
    if top is None:
        return None
    bottom = max(y for y, v in enumerate(widths) if v > 0)
    # 头球最宽
    search_end = top + int((bottom - top) * 0.35)
    head_rows = [(widths[y], y) for y in range(top, search_end) if widths[y] > 0]
    head_w, head_y = max(head_rows)
    # 头之后的最细处 = 脖子
    neck_y, neck_w = None, None
    for y in range(head_y + 3, min(bottom, head_y + int((bottom - top) * 0.35))):
        if widths[y] <= 0:
            continue
        if neck_w is None or widths[y] < neck_w:
            neck_w, neck_y = widths[y], y
    return dict(top=top, head_w=head_w, head_y=head_y, neck_y=neck_y,
                head_h=(neck_y - top) if neck_y else None)


print("%-24s %6s %6s %8s" % ("file", "头宽", "头高", "头顶y"))
agg = {}
for grp in ["Idle", "Run", "Jump", "Dodge"]:
    vals = []
    for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
        w, h, buf = png_io.decode(p)
        m = head_metrics(row_widths(w, h, buf))
        if m and m["head_h"]:
            vals.append(m["head_h"])
        print("%-24s %6s %6s %8s" % (os.path.basename(p)[:-4], m["head_w"],
                                     m["head_h"], m["top"]))
    if vals:
        vals.sort()
        agg[grp] = vals[len(vals) // 2]
print()
for g, v in agg.items():
    print("%-6s 头高中位数 %d" % (g, v))
