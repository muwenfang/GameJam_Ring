# -*- coding: utf-8 -*-
"""裁剪/可视化新版斯巴达帧（纯 Python PNG 编解码，不依赖 PIL）。"""
import os
import struct
import sys
import zlib

sys.path.insert(0, os.path.dirname(__file__))
from probe_white_bg import decode_rgba, FRAMES  # noqa: E402

OUT = os.path.join(os.path.dirname(__file__), "out")


def encode_png(path, w, h, rgba_rows):
    def chunk(tag, data):
        return (struct.pack(">I", len(data)) + tag + data
                + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))

    raw = bytearray()
    for row in rgba_rows:
        raw.append(0)
        raw.extend(row)
    ihdr = struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)
    blob = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 6)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(blob)


def crop(rows, x0, y0, x1, y1):
    out = []
    for y in range(y0, y1):
        row = rows[y]
        out.append(row[x0 * 4:x1 * 4])
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    src = os.path.join(FRAMES, "Thrust", "Spartan_Thrust_00.png")
    w, h, rows = decode_rgba(src)

    # 1) 原图裁剪（人物 + 白块）
    encode_png(os.path.join(OUT, "thrust_crop.png"), 600, 700, crop(rows, 700, 800, 1300, 1500))

    # 2) 只保留「alpha>200 且 RGB>240」的像素，其余涂成黑
    mask_rows = []
    for row in rows:
        m = bytearray(len(row))
        for i in range(0, len(row), 4):
            r, g, b, a = row[i], row[i + 1], row[i + 2], row[i + 3]
            if a > 200 and r > 240 and g > 240 and b > 240:
                m[i:i + 4] = b"\xff\xff\xff\xff"
            else:
                m[i:i + 4] = b"\x00\x00\x00\xff"
        mask_rows.append(bytes(m))
    encode_png(os.path.join(OUT, "thrust_white_mask.png"), w, h, crop(mask_rows, 256, 256, 1280, 1472))
    print("written", OUT)


if __name__ == "__main__":
    main()
