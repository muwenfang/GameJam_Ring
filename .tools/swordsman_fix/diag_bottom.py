"""底边结构 + 绿底合成（看白边）：输出 2 倍裁剪图，背景纯绿。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, encode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")
OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")


def main():
    os.makedirs(OUT, exist_ok=True)
    names = sorted(n for n in os.listdir(FOLDER) if n.lower().endswith(".png"))
    for name in names:
        w, h, bpp, rows = decode(os.path.join(FOLDER, name))
        print("=====", name, w, h)
        for y in range(1439, 1424, -1):
            xs = [x for x in range(w) if rows[y][x * bpp + 3] > 8]
            if xs:
                # 该行像素的亮度特征
                vals = [(rows[y][x * bpp], rows[y][x * bpp + 3]) for x in xs]
                bright = sum(1 for r, a in vals if r >= 190)
                print("  row %d: %4d px x=%d..%d 亮(>=190)=%d" % (y, len(xs), xs[0], xs[-1], bright))
            else:
                print("  row %d: 0 px" % y)

    # 绿底合成
    for name in names:
        w, h, bpp, rows = decode(os.path.join(FOLDER, name))
        x0, y0, x1, y1 = 96, 380, 1440, 1440
        sc = 1
        ow, oh = (x1 - x0) // sc, (y1 - y0) // sc
        out = []
        for oy in range(oh):
            srow = rows[y0 + oy * sc]
            line = bytearray()
            for ox in range(ow):
                o = (x0 + ox * sc) * bpp
                a = srow[o + 3]
                r, g, b = srow[o], srow[o + 1], srow[o + 2]
                bg = (0, 200, 60)
                r = (r * a + bg[0] * (255 - a)) // 255
                g = (g * a + bg[1] * (255 - a)) // 255
                b = (b * a + bg[2] * (255 - a)) // 255
                line += bytes((r, g, b, 255))
            out.append(bytes(line))
        encode(os.path.join(OUT, "green_" + name), ow, oh, out)


if __name__ == "__main__":
    main()
