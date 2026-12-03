"""剑士序列帧诊断：alpha 包围盒、边缘白边、脚底/质心，并导出裁剪预览图。

纯 stdlib 实现（zlib + struct），不依赖 PIL / numpy。
"""
import os
import struct
import sys
import zlib

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")


def decode(path):
    """返回 (w, h, bpp, rows)；rows 为每行的 bytes。"""
    data = open(path, "rb").read()
    pos = 8
    idat = []
    w = h = ct = bd = 0
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos + 4])[0]
        name = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + ln]
        if name == b"IHDR":
            w, h, bd, ct = struct.unpack(">IIBB", chunk[:10])
        elif name == b"IDAT":
            idat.append(chunk)
        elif name == b"IEND":
            break
        pos += 12 + ln
    if bd != 8:
        raise ValueError("only 8-bit supported: %s" % path)
    bpp = {6: 4, 2: 3, 0: 1, 4: 2}[ct]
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


def analyze(path, name):
    w, h, bpp, rows = decode(path)
    alphas = [row[3::bpp] for row in rows] if bpp == 4 else None
    th = 8
    x0, y0, x1, y1 = w, h, -1, -1
    opaque = 0
    solid = 0
    for y, a in enumerate(alphas):
        for x in range(w):
            v = a[x]
            if v > th:
                opaque += 1
                if v > 200:
                    solid += 1
                if x < x0: x0 = x
                if x > x1: x1 = x
                if y < y0: y0 = y
                if y > y1: y1 = y
    # 边缘白边：alpha 介于 1..250 且 RGB 偏白（>=200）
    fringe = 0
    very_white = 0
    for y, row in enumerate(rows):
        a = row[3::bpp]
        for x in range(w):
            v = a[x]
            if 0 < v <= 250:
                r = row[x * bpp]
                g = row[x * bpp + 1]
                b = row[x * bpp + 2]
                if r >= 200 and g >= 200 and b >= 200:
                    fringe += 1
                    if v > 40:
                        very_white += 1
    # 完全不透明的白像素（糊在身上的白边）
    solid_white = 0
    for y, row in enumerate(rows):
        a = row[3::bpp]
        for x in range(w):
            if a[x] > 250:
                r = row[x * bpp]; g = row[x * bpp + 1]; b = row[x * bpp + 2]
                if r >= 200 and g >= 200 and b >= 200:
                    solid_white += 1
    print("%-28s %dx%d bbox=(%d,%d)-(%d,%d) wh=%dx%d  solid=%d alpha>8=%d "
          "fringepx=%d (半透明白 a>40: %d) 不透明白=%d 贴边=%s"
          % (name, w, h, x0, y0, x1, y1, x1 - x0 + 1, y1 - y0 + 1,
             solid, opaque, fringe, very_white, solid_white,
             "是" if (x0 <= 0 or y0 <= 0 or x1 >= w - 1 or y1 >= h - 1) else "否"))
    return dict(w=w, h=h, bpp=bpp, rows=rows, bbox=(x0, y0, x1, y1))


def crop_scale(info, box, scale, pad=8, bg=(40, 40, 46, 255)):
    w, h, bpp, rows = info["w"], info["h"], info["bpp"], info["rows"]
    x0, y0, x1, y1 = box
    x0 = max(0, x0 - pad); y0 = max(0, y0 - pad)
    x1 = min(w - 1, x1 + pad); y1 = min(h - 1, y1 + pad)
    cw = x1 - x0 + 1
    ch = y1 - y0 + 1
    ow, oh = cw * scale, ch * scale
    out = []
    for oy in range(oh):
        sy = y0 + oy // scale
        srow = rows[sy]
        line = bytearray()
        for ox in range(ow):
            sx = x0 + ox // scale
            o = sx * bpp
            a = srow[o + 3] if bpp == 4 else 255
            r = srow[o]; g = srow[o + 1]; b = srow[o + 2]
            if a == 0:
                r, g, b = bg[0], bg[1], bg[2]
            elif a < 255:
                # 与深色底合成，白边会非常显眼
                r = (r * a + bg[0] * (255 - a)) // 255
                g = (g * a + bg[1] * (255 - a)) // 255
                b = (b * a + bg[2] * (255 - a)) // 255
            line += bytes((r, g, b, 255))
        out.append(bytes(line))
    return ow, oh, out


def main():
    os.makedirs(OUT, exist_ok=True)
    folders = sys.argv[1:]
    if not folders:
        folders = [os.path.join(ROOT, "Assets", "Resources", "Swordsman",
                                "ImportedFrames", "Dodge")]
    for folder in folders:
        print("====", os.path.relpath(folder, ROOT))
        names = sorted(n for n in os.listdir(folder) if n.lower().endswith(".png"))
        for name in names:
            p = os.path.join(folder, name)
            info = analyze(p, name)
            ow, oh, out = crop_scale(info, info["bbox"], 2)
            dst = os.path.join(OUT, os.path.basename(folder) + "_" + name)
            encode(dst, ow, oh, out)


if __name__ == "__main__":
    main()
