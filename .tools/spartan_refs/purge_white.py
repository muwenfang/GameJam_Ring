# -*- coding: utf-8 -*-
"""清除新版斯巴达帧内部的纯白残留块（白底抠图未净）。

做法：
1. 找出「alpha>200 且 RGB>=250」的 4 邻接连通块；
2. 只清除面积 >= MIN_AREA 的块（人物身上零星的纯白高光保留）；
3. 对块边缘 1 圈（RGB>=232）做 alpha 减半，缓解白边。

不做全局 alpha 重算：这批图已经是抠好的 RGBA，重算会把红色披风等高饱和色误伤。
"""
import os
import struct
import sys
import zlib
from collections import deque

sys.path.insert(0, os.path.dirname(__file__))
from probe_white_bg import decode_rgba, FRAMES  # noqa: E402

MIN_AREA = 300
BACKUP = os.path.join(os.path.dirname(__file__), "backup")


def encode_png(path, w, h, rows):
    def chunk(tag, data):
        return (struct.pack(">I", len(data)) + tag + data
                + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))

    raw = bytearray()
    for row in rows:
        raw.append(0)
        raw.extend(row)
    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    blob = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr)
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))
    with open(path, "wb") as f:
        f.write(blob)


def purge(rows, w, h, min_area=MIN_AREA):
    seen = bytearray(w * h)
    cleared = []
    for y in range(h):
        row = rows[y]
        for x in range(w):
            idx = y * w + x
            if seen[idx]:
                continue
            i = x * 4
            if not (row[i + 3] > 200 and row[i] >= 250 and row[i + 1] >= 250 and row[i + 2] >= 250):
                seen[idx] = 1
                continue

            q = deque([(x, y)])
            seen[idx] = 1
            block = []
            while q:
                cx, cy = q.popleft()
                block.append((cx, cy))
                for nx, ny in ((cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1)):
                    if nx < 0 or ny < 0 or nx >= w or ny >= h:
                        continue
                    nidx = ny * w + nx
                    if seen[nidx]:
                        continue
                    r = rows[ny]
                    j = nx * 4
                    if r[j + 3] > 200 and r[j] >= 250 and r[j + 1] >= 250 and r[j + 2] >= 250:
                        seen[nidx] = 1
                        q.append((nx, ny))
                    else:
                        seen[nidx] = 1

            if len(block) >= min_area:
                cleared.append(block)

    rim = 0
    for block in cleared:
        for (x, y) in block:
            i = x * 4
            rows[y][i + 3] = 0
        # 边缘 1 圈羽化
        for (x, y) in block:
            for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
                if nx < 0 or ny < 0 or nx >= w or ny >= h:
                    continue
                j = nx * 4
                r = rows[ny]
                if r[j + 3] > 0 and r[j] >= 232 and r[j + 1] >= 232 and r[j + 2] >= 232:
                    r[j + 3] = max(0, r[j + 3] // 2)
                    rim += 1
    return sum(len(b) for b in cleared), rim


def main():
    dry = "--apply" not in sys.argv
    total_cleared = 0
    for action in sorted(os.listdir(FRAMES)):
        d = os.path.join(FRAMES, action)
        if not os.path.isdir(d):
            continue
        for name in sorted(n for n in os.listdir(d) if n.lower().endswith(".png")):
            path = os.path.join(d, name)
            w, h, rows = decode_rgba(path)
            rows = [bytearray(r) for r in rows]
            cleared, rim = purge(rows, w, h)
            if cleared == 0:
                continue
            total_cleared += cleared
            print(f"{'[dry] ' if dry else ''}{action:9} {name:30} cleared={cleared:7} rim={rim:6}")
            if not dry:
                rel = os.path.relpath(path, FRAMES)
                bak = os.path.join(BACKUP, rel)
                os.makedirs(os.path.dirname(bak), exist_ok=True)
                if not os.path.exists(bak):
                    with open(path, "rb") as f:
                        data = f.read()
                    with open(bak, "wb") as f:
                        f.write(data)
                encode_png(path, w, h, rows)
    print(("dry run" if dry else "applied") + f", total cleared px = {total_cleared}")


if __name__ == "__main__":
    main()
