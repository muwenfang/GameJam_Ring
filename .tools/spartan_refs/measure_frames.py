# -*- coding: utf-8 -*-
"""纯 Python 解码 PNG（8bit RGBA，非隔行），统计 alpha 包围盒并换算脚底锚定偏移。

不依赖 PIL：只需 zlib + struct。用于斯巴达新版素材（1536x1536, PPU 780, pivot 0.0625）。
"""
import os
import struct
import sys
import zlib

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FRAMES = os.path.join(ROOT, "Assets", "Resources", "Spartan", "ImportedFrames")
PPU = 780.0
PIVOT_Y = 0.0625


def decode_png(path):
    with open(path, "rb") as f:
        data = f.read()
    pos = 8
    idat = []
    w = h = 0
    while pos < len(data):
        length = struct.unpack(">I", data[pos:pos + 4])[0]
        ctype = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + length]
        if ctype == b"IHDR":
            w, h, bd, ct, _comp, _filt, inter = struct.unpack(">IIBBBBB", chunk[:13])
            if bd != 8 or ct != 6 or inter != 0:
                raise ValueError(f"unsupported png {path}: bd={bd} ct={ct} inter={inter}")
        elif ctype == b"IDAT":
            idat.append(chunk)
        elif ctype == b"IEND":
            break
        pos += 12 + length

    raw = zlib.decompress(b"".join(idat))
    bpp = 4
    stride = w * bpp
    prev = bytearray(stride)
    alpha_rows = []
    idx = 0
    for _y in range(h):
        f = raw[idx]
        idx += 1
        line = bytearray(raw[idx:idx + stride])
        idx += stride
        if f == 1:
            for i in range(bpp, stride):
                line[i] = (line[i] + line[i - bpp]) & 0xFF
        elif f == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 0xFF
        elif f == 3:
            for i in range(stride):
                left = line[i - bpp] if i >= bpp else 0
                line[i] = (line[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif f == 4:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 0xFF
        alpha_rows.append(bytes(line[3::4]))
        prev = line
    return w, h, alpha_rows


def alpha_bbox(alpha_rows, threshold=8):
    top = None
    bottom = None
    left = None
    right = None
    for y, row in enumerate(alpha_rows):
        # 该行是否有不透明像素
        hit = False
        for x, a in enumerate(row):
            if a > threshold:
                hit = True
                if left is None or x < left:
                    left = x
                if right is None or x > right:
                    right = x
        if hit:
            if top is None:
                top = y
            bottom = y
    return left, top, right, bottom


def main():
    actions = ["Idle", "Shield", "Sweep", "Thrust", "Jump", "JumpSheet", "Fall"]
    print(f"{'action':10} {'w':>5} {'h':>5} {'l':>5} {'t':>5} {'r':>5} {'b':>5} "
          f"{'height':>7} {'feet_from_bottom':>17} {'feetOffsetPx':>13}")
    for action in actions:
        d = os.path.join(FRAMES, action)
        if not os.path.isdir(d):
            continue
        names = sorted(n for n in os.listdir(d) if n.lower().endswith(".png"))
        if not names:
            continue
        path = os.path.join(d, names[0])
        w, h, rows = decode_png(path)
        l, t, r, b = alpha_bbox(rows)
        if b is None:
            print(f"{action:10} 全透明")
            continue
        feet_from_bottom = h - 1 - b
        pivot_px = PIVOT_Y * h
        feet_offset_px = pivot_px - feet_from_bottom
        print(f"{action:10} {w:5} {h:5} {l:5} {t:5} {r:5} {b:5} "
              f"{b - t + 1:7} {feet_from_bottom:17} {feet_offset_px:13.1f}"
              f"    scaleToOldHeight={(b - t + 1) / PPU:.3f}")


if __name__ == "__main__":
    main()
