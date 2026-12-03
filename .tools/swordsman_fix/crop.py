"""任意区域放大导出：python crop.py <frame> <x0> <y0> <x1> <y1> <scale>"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, encode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")
OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")


def main():
    name, x0, y0, x1, y1, sc = sys.argv[1], *map(int, sys.argv[2:7])
    path = name if os.path.exists(name) else os.path.join(FOLDER, name)
    w, h, bpp, rows = decode(path)
    ow, oh = (x1 - x0) * sc, (y1 - y0) * sc
    out = []
    for oy in range(oh):
        srow = rows[y0 + oy // sc]
        line = bytearray()
        for ox in range(ow):
            o = (x0 + ox // sc) * bpp
            a = srow[o + 3]
            r, g, b = srow[o], srow[o + 1], srow[o + 2]
            bg = (0, 190, 50)
            r = (r * a + bg[0] * (255 - a)) // 255
            g = (g * a + bg[1] * (255 - a)) // 255
            b = (b * a + bg[2] * (255 - a)) // 255
            line += bytes((r, g, b, 255))
        out.append(bytes(line))
    dst = os.path.join(OUT, "zoom_%s_%d_%d.png" % (os.path.basename(path)[:-4], x0, y0))
    encode(dst, ow, oh, out)
    print(dst, ow, oh)


if __name__ == "__main__":
    main()
