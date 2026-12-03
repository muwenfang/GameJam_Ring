"""剑士闪避帧结构诊断：亮度分布、底边是否被切、连通块、白边厚度。"""
import os
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, ROOT

FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")


def mask_of(rows, w, h, bpp, th=8):
    return [[1 if rows[y][x * bpp + 3] > th else 0 for x in range(w)] for y in range(h)]


def components(m, w, h):
    seen = [[0] * w for _ in range(h)]
    out = []
    for y in range(h):
        for x in range(w):
            if not m[y][x] or seen[y][x]:
                continue
            stack = [(x, y)]
            seen[y][x] = 1
            n = 0
            x0, y0, x1, y1 = x, y, x, y
            while stack:
                cx, cy = stack.pop()
                n += 1
                if cx < x0: x0 = cx
                if cx > x1: x1 = cx
                if cy < y0: y0 = cy
                if cy > y1: y1 = cy
                for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    nx, ny = cx + dx, cy + dy
                    if 0 <= nx < w and 0 <= ny < h and m[ny][nx] and not seen[ny][nx]:
                        seen[ny][nx] = 1
                        stack.append((nx, ny))
            out.append((n, x0, y0, x1, y1))
    out.sort(reverse=True)
    return out


def main():
    names = sorted(n for n in os.listdir(FOLDER) if n.lower().endswith(".png"))
    for name in names:
        w, h, bpp, rows = decode(os.path.join(FOLDER, name))
        m = mask_of(rows, w, h, bpp)
        print("=====", name)
        # 亮度直方图（仅在 mask 内）
        lum_hist = Counter()
        for y in range(h):
            row = rows[y]
            for x in range(w):
                if not m[y][x]:
                    continue
                o = x * bpp
                r, g, b = row[o], row[o + 1], row[o + 2]
                L = (r * 299 + g * 587 + b * 114) // 1000
                lum_hist[L // 16 * 16] += 1
        total = sum(lum_hist.values())
        print("  亮度分布(0-255, 每16一档, %):")
        print("   ", " ".join("%d:%d" % (k, 100 * v // total) for k, v in sorted(lum_hist.items())))
        # 底边
        print("  底边各行不透明像素:")
        for y in range(h - 1, h - 16, -1):
            cnt = sum(m[y])
            if cnt:
                xs = [x for x in range(w) if m[y][x]]
                print("    row %d: %d px, x=%d..%d" % (y, cnt, xs[0], xs[-1]))
        # 连通块
        comps = components(m, w, h)
        big = [c for c in comps if c[0] >= 200]
        print("  连通块: 总 %d，>=200px 的 %d 个; 最大 3:" % (len(comps), len(big)))
        for c in comps[:3]:
            print("    n=%d box=(%d,%d)-(%d,%d)" % c)
        print("  小碎片(<=200px): %d 个, 合计 %d px" % (len(comps) - len(big), sum(c[0] for c in comps[len(big):])))


if __name__ == "__main__":
    main()
