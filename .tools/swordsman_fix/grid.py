"""对比原图与清理图指定区域的像素值。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")
OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")


def grid(path, x0, y0, x1, y1, step=2):
    w, h, bpp, rows = decode(path)
    print("==", os.path.basename(path))
    for y in range(y0, y1, step):
        cells = []
        for x in range(x0, x1, step):
            o = x * 4
            r, g, b, a = rows[y][o], rows[y][o + 1], rows[y][o + 2], rows[y][o + 3]
            L = (r * 299 + g * 587 + b * 114) // 1000
            cells.append("%3d/%3d" % (L, a))
        print(" y=%4d " % y + " ".join(cells))


name = sys.argv[1] if len(sys.argv) > 1 else "Swordsman_Dodge_00.png"
x0, y0, x1, y1 = (int(v) for v in sys.argv[2:6]) if len(sys.argv) > 5 else (700, 880, 740, 920)
grid(os.path.join(FOLDER, name), x0, y0, x1, y1)
grid(os.path.join(OUT, "raw_" + name), x0, y0, x1, y1)
