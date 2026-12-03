"""边界剖面：看白边的层次（是否 255 不透明白 + 外侧半透灰）。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")


def show(rows, bpp, y, x0, x1, tag):
    print("  %s  y=%d x=%d..%d" % (tag, y, x0, x1))
    out = []
    for x in range(x0, x1 + 1):
        o = x * bpp
        r, g, b, a = rows[y][o], rows[y][o + 1], rows[y][o + 2], rows[y][o + 3]
        L = (r * 299 + g * 587 + b * 114) // 1000
        out.append("%d:%d/%d" % (x, L, a))
    print("    " + " ".join(out))


def main():
    name = "Swordsman_Dodge_00.png"
    w, h, bpp, rows = decode(os.path.join(FOLDER, name))
    # 帽子左边缘（y=760 附近应穿过帽檐）
    for y in (700, 760, 900, 1200):
        # 找该行最左的不透明像素
        xs = [x for x in range(w) if rows[y][x * bpp + 3] > 0]
        if not xs:
            print("  y=%d 空行" % y)
            continue
        x0 = xs[0]
        show(rows, bpp, y, max(0, x0 - 4), x0 + 14, "左边界")
    # 底边：竖直剖面穿过脚（x=1000 与 x=1100）
    for x in (1000, 1050, 1100, 1150):
        ys = [y for y in range(h - 1, 1000, -1) if rows[y][x * bpp + 3] > 0]
        print("  x=%d 最低不透明 y=%s" % (x, ys[0] if ys else None))
        if ys:
            y0 = ys[0]
            vals = []
            for y in range(max(0, y0 - 10), min(h, y0 + 3)):
                o = x * bpp
                r, g, b, a = rows[y][o], rows[y][o + 1], rows[y][o + 2], rows[y][o + 3]
                L = (r * 299 + g * 587 + b * 114) // 1000
                vals.append("%d:%d/%d" % (y, L, a))
            print("    竖直剖面 " + " ".join(vals))


if __name__ == "__main__":
    main()
