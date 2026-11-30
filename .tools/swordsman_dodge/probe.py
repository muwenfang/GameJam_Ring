"""剑士闪避帧探测：alpha 包围盒、脚底位置、尺寸，并合成预览条。"""
import os
import struct
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
FRAMES = os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge")
OUT = os.path.join(ROOT, ".tools", "swordsman_dodge", "out")


def decode(path):
    data = open(path, "rb").read()
    pos = 8
    idat = []
    w = h = ct = 0
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos + 4])[0]
        name = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + ln]
        if name == b"IHDR":
            w, h, _bd, ct = struct.unpack(">IIBB", chunk[:10])
        elif name == b"IDAT":
            idat.append(chunk)
        elif name == b"IEND":
            break
        pos += 12 + ln
    bpp = {6: 4, 2: 3}[ct]
    raw = zlib.decompress(b"".join(idat))
    stride = w * bpp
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
                line[i] = (line[i] + line[i - bpp]) & 255
        elif f == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 255
        elif f == 3:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 255
        elif f == 4:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 255
        rows.append(bytes(line))
        prev = line
    return w, h, bpp, rows


def encode(path, w, h, rows):
    raw = b"".join(b"\x00" + bytes(r) for r in rows)
    comp = zlib.compress(raw, 9)

    def chunk(tag, payload):
        return (struct.pack(">I", len(payload)) + tag + payload
                + struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF))

    png = (b"\x89PNG\r\n\x1a\n"
           + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
           + chunk(b"IDAT", comp)
           + chunk(b"IEND", b""))
    open(path, "wb").write(png)


def bbox(w, h, bpp, rows, thresh=8):
    x0, y0, x1, y1 = w, h, -1, -1
    for y, row in enumerate(rows):
        for x in range(w):
            if bpp == 4:
                a = row[x * 4 + 3]
            else:
                a = 255 if (row[x * 3] < 250 or row[x * 3 + 1] < 250 or row[x * 3 + 2] < 250) else 0
            if a > thresh:
                if x < x0: x0 = x
                if x > x1: x1 = x
                if y < y0: y0 = y
                if y > y1: y1 = y
    return x0, y0, x1, y1


def main():
    os.makedirs(OUT, exist_ok=True)
    names = sorted(n for n in os.listdir(FRAMES) if n.lower().endswith(".png"))
    total_w = 0
    infos = []
    for name in names:
        w, h, bpp, rows = decode(os.path.join(FRAMES, name))
        box = bbox(w, h, bpp, rows)
        infos.append((name, w, h, bpp, box))
        total_w += w
        print(f"{name} size={w}x{h} bpp={bpp} bbox={box} "
              f"pivot_px_y={h - int(round(h * 0.0625))} feet_from_bottom={h - 1 - box[3]}")
    return infos


if __name__ == "__main__":
    main()
