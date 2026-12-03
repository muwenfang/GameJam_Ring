"""把修复后的闪避帧按游戏内尺寸（角色高约 120px）拼成对比条，验证缩小时的观感。"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, encode, ROOT

OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")
FOLDER = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")

X0, Y0, X1, Y1 = 96, 380, 1440, 1440   # 统一取景框
N = 7                                   # 缩小倍率
BG = (26, 26, 32)


def downscale(rows, w, x0, y0, x1, y1, n):
    ow, oh = (x1 - x0) // n, (y1 - y0) // n
    out = []
    for oy in range(oh):
        line = bytearray()
        for ox in range(ow):
            r = g = b = a = 0
            for dy in range(n):
                srow = rows[y0 + oy * n + dy]
                for dx in range(n):
                    o = (x0 + ox * n + dx) * 4
                    pa = srow[o + 3]
                    r += srow[o] * pa
                    g += srow[o + 1] * pa
                    b += srow[o + 2] * pa
                    a += pa
            if a == 0:
                line += bytes(BG + (255,))
            else:
                # r/a = 按 alpha 加权的平均色；aa = 块内平均覆盖率
                rr = r // a if a else 0
                gg = g // a if a else 0
                bb = b // a if a else 0
                aa = a // (n * n)
                line += bytes((
                    (rr * aa + BG[0] * (255 - aa)) // 255,
                    (gg * aa + BG[1] * (255 - aa)) // 255,
                    (bb * aa + BG[2] * (255 - aa)) // 255,
                    255))
        out.append(bytes(line))
    return ow, oh, out


def main():
    src = sys.argv[1] if len(sys.argv) > 1 else "raw_dodge_"
    suffix = sys.argv[2] if len(sys.argv) > 2 else "fixed"
    tiles = []
    if src == "orig":
        names = sorted(n for n in os.listdir(FOLDER) if n.lower().endswith(".png"))
        paths = [os.path.join(FOLDER, n) for n in names]
    else:
        names = sorted(n for n in os.listdir(OUT) if n.startswith(src) and n.endswith(".png"))
        paths = [os.path.join(OUT, n) for n in names]
    tw = th = 0
    for p in paths:
        w, h, bpp, rows = decode(p)
        ow, oh, out = downscale(rows, w, X0, Y0, X1, Y1, N)
        tiles.append((ow, oh, out))
        tw += ow
        th = max(th, oh)
    canvas = [bytearray(BG + (255,)) * tw for _ in range(th)]
    xoff = 0
    for ow, oh, out in tiles:
        for y in range(oh):
            row = canvas[y]
            row[xoff * 4:(xoff + ow) * 4] = out[y]
        xoff += ow
    dst = os.path.join(OUT, "strip_%s.png" % suffix)
    encode(dst, tw, th, [bytes(r) for r in canvas])
    print(dst, tw, th)


if __name__ == "__main__":
    main()
