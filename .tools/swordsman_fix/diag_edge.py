"""检查内容是否被硬切在 96..1439 这个内框上（切分边界）。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")


def main():
    for name in sorted(n for n in os.listdir(FOLDER) if n.lower().endswith(".png")):
        w, h, bpp, rows = decode(os.path.join(FOLDER, name))
        col = [sum(1 for y in range(h) if rows[y][x * bpp + 3] > 8) for x in range(w)]
        row = [sum(1 for x in range(w) if rows[y][x * bpp + 3] > 8) for y in range(h)]
        nz = [x for x in range(w) if col[x]]
        nzr = [y for y in range(h) if row[y]]
        print("%-28s x:%d..%d  y:%d..%d" % (name, nz[0], nz[-1], nzr[0], nzr[-1]))
        print("   左缘列计数 x=94..102: %s" % [col[x] for x in range(94, 103)])
        print("   右缘列计数 x=1433..1441: %s" % [col[x] for x in range(1433, 1442)])
        print("   上缘行计数 y=94..102: %s" % [row[y] for y in range(94, 103)])
        print("   下缘行计数 y=1433..1441: %s" % [row[y] for y in range(1433, 1442)])


if __name__ == "__main__":
    main()
