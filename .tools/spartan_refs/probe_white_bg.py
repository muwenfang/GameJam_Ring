# -*- coding: utf-8 -*-
"""诊断新版斯巴达帧的白色背景残留：从画布四边做 flood fill，看能清掉多少、是否碰人物。"""
import os
import struct
import sys
import zlib
from collections import deque

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FRAMES = os.path.join(ROOT, "Assets", "Resources", "Spartan", "ImportedFrames")


def decode_rgba(path):
    data = open(path, "rb").read()
    pos = 8
    idat = []
    w = h = 0
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos + 4])[0]
        ct = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + ln]
        if ct == b"IHDR":
            w, h = struct.unpack(">II", chunk[:8])
        elif ct == b"IDAT":
            idat.append(chunk)
        elif ct == b"IEND":
            break
        pos += 12 + ln
    raw = zlib.decompress(b"".join(idat))
    bpp, stride = 4, w * 4
    prev = bytearray(stride)
    idx = 0
    rows = []
    for _ in range(h):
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
                a = line[i - bpp] if i >= bpp else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 0xFF
        elif f == 4:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 0xFF
        rows.append(bytes(line))
        prev = line
    return w, h, rows


def near_white(row, x, thr=200):
    i = x * 4
    return row[i + 3] > 200 and row[i] > thr and row[i + 1] > thr and row[i + 2] > thr


def flood(w, h, rows, thr=200):
    seen = bytearray(w * h)
    q = deque()
    for x in range(w):
        for y in (0, h - 1):
            if near_white(rows[y], x, thr) and not seen[y * w + x]:
                seen[y * w + x] = 1
                q.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            if near_white(rows[y], x, thr) and not seen[y * w + x]:
                seen[y * w + x] = 1
                q.append((x, y))
    count = 0
    minx, maxx, miny, maxy = w, -1, h, -1
    while q:
        x, y = q.popleft()
        count += 1
        if x < minx: minx = x
        if x > maxx: maxx = x
        if y < miny: miny = y
        if y > maxy: maxy = y
        for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
            if 0 <= nx < w and 0 <= ny < h and not seen[ny * w + nx] and near_white(rows[ny], nx, thr):
                seen[ny * w + nx] = 1
                q.append((nx, ny))
    return count, (minx, miny, maxx, maxy)


def main():
    for action in sys.argv[1:] or ["Idle", "Shield", "Sweep", "Thrust", "Jump", "JumpSheet", "Fall"]:
        d = os.path.join(FRAMES, action)
        if not os.path.isdir(d):
            continue
        for name in sorted(n for n in os.listdir(d) if n.lower().endswith(".png")):
            w, h, rows = decode_rgba(os.path.join(d, name))
            count, box = flood(w, h, rows)
            print(f"{action:9} {name:28} white_edge_px={count:8} ({count * 100.0 / (w * h):5.2f}%) bbox={box}")


if __name__ == "__main__":
    main()
