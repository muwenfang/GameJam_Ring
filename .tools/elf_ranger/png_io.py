# -*- coding: utf-8 -*-
"""纯标准库 PNG 读写与轻量图像操作（本机没有可用的 Pillow / numpy）。

统一图像表示：(w, h, bytearray) —— RGBA，行主序，每像素 4 字节。
"""
import struct
import zlib

PNG_SIG = b"\x89PNG\r\n\x1a\n"


# ---------------------------------------------------------------- decode
def _paeth(a, b, c):
    p = a + b - c
    pa = p - a if p >= a else a - p
    pb = p - b if p >= b else b - p
    pc = p - c if p >= c else c - p
    if pa <= pb and pa <= pc:
        return a
    if pb <= pc:
        return b
    return c


def decode(path):
    with open(path, "rb") as f:
        raw = f.read()
    if raw[:8] != PNG_SIG:
        raise ValueError("not png: %s" % path)

    pos = 8
    width = height = depth = ctype = 0
    idat = bytearray()
    plte = None
    trns = None
    while pos < len(raw):
        (length,) = struct.unpack(">I", raw[pos:pos + 4])
        tag = raw[pos + 4:pos + 8]
        body = raw[pos + 8:pos + 8 + length]
        pos += 12 + length
        if tag == b"IHDR":
            width, height, depth, ctype, _c, _f, interlace = struct.unpack(">IIBBBBB", body)
            if interlace:
                raise ValueError("interlaced not supported")
        elif tag == b"PLTE":
            plte = body
        elif tag == b"tRNS":
            trns = body
        elif tag == b"IDAT":
            idat += body
        elif tag == b"IEND":
            break

    if depth != 8:
        raise ValueError("only 8bit supported: %s depth=%d" % (path, depth))

    nch = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[ctype]
    data = zlib.decompress(bytes(idat))
    stride = width * nch
    prev = bytearray(stride)
    cur = bytearray(stride)
    rgba = bytearray(width * height * 4)

    p = 0
    for y in range(height):
        ft = data[p]
        p += 1
        line = data[p:p + stride]
        p += stride

        if ft == 0:
            cur[:] = line
        elif ft == 2:
            for i in range(stride):
                cur[i] = (line[i] + prev[i]) & 0xFF
        elif ft == 1:
            cur[0:nch] = line[0:nch]
            for i in range(nch, stride):
                cur[i] = (line[i] + cur[i - nch]) & 0xFF
        elif ft == 3:
            for i in range(stride):
                left = cur[i - nch] if i >= nch else 0
                cur[i] = (line[i] + ((left + prev[i]) >> 1)) & 0xFF
        elif ft == 4:
            for i in range(stride):
                left = cur[i - nch] if i >= nch else 0
                ul = prev[i - nch] if i >= nch else 0
                cur[i] = (line[i] + _paeth(left, prev[i], ul)) & 0xFF
        else:
            raise ValueError("bad filter %d" % ft)

        o = y * width * 4
        if ctype == 6:
            rgba[o:o + width * 4] = cur
        elif ctype == 2:
            for x in range(width):
                s = x * 3
                d = o + x * 4
                rgba[d] = cur[s]
                rgba[d + 1] = cur[s + 1]
                rgba[d + 2] = cur[s + 2]
                rgba[d + 3] = 255
        elif ctype == 0:
            for x in range(width):
                v = cur[x]
                d = o + x * 4
                rgba[d] = rgba[d + 1] = rgba[d + 2] = v
                rgba[d + 3] = 255
        elif ctype == 4:
            for x in range(width):
                v = cur[x * 2]
                d = o + x * 4
                rgba[d] = rgba[d + 1] = rgba[d + 2] = v
                rgba[d + 3] = cur[x * 2 + 1]
        elif ctype == 3:
            for x in range(width):
                idx = cur[x]
                d = o + x * 4
                rgba[d] = plte[idx * 3]
                rgba[d + 1] = plte[idx * 3 + 1]
                rgba[d + 2] = plte[idx * 3 + 2]
                rgba[d + 3] = trns[idx] if trns is not None and idx < len(trns) else 255

        prev[:] = cur

    return width, height, rgba


# ---------------------------------------------------------------- encode
def encode(path, width, height, rgba):
    stride = width * 4
    rows = bytearray((stride + 1) * height)
    for y in range(height):
        rows[y * (stride + 1)] = 0
        rows[y * (stride + 1) + 1:(y + 1) * (stride + 1)] = rgba[y * stride:(y + 1) * stride]
    comp = zlib.compress(bytes(rows), 9)

    def chunk(tag, body):
        return (struct.pack(">I", len(body)) + tag + body
                + struct.pack(">I", zlib.crc32(tag + body) & 0xFFFFFFFF))

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    with open(path, "wb") as f:
        f.write(PNG_SIG)
        f.write(chunk(b"IHDR", ihdr))
        f.write(chunk(b"IDAT", comp))
        f.write(chunk(b"IEND", b""))


# ---------------------------------------------------------------- helpers
def alpha_bbox(w, h, buf, thr=8):
    x0, y0, x1, y1 = w, h, -1, -1
    for y in range(h):
        base = y * w * 4
        row_hit = False
        for x in range(w):
            if buf[base + x * 4 + 3] > thr:
                if x < x0:
                    x0 = x
                if x > x1:
                    x1 = x
                row_hit = True
        if row_hit:
            if y < y0:
                y0 = y
            y1 = y
    if x1 < 0:
        return None
    return x0, y0, x1, y1


def crop(w, h, buf, box):
    x0, y0, x1, y1 = box
    cw, ch = x1 - x0 + 1, y1 - y0 + 1
    out = bytearray(cw * ch * 4)
    for y in range(ch):
        src = ((y + y0) * w + x0) * 4
        dst = y * cw * 4
        out[dst:dst + cw * 4] = buf[src:src + cw * 4]
    return cw, ch, out


def new_canvas(w, h, color=(0, 0, 0, 0)):
    r, g, b, a = color
    row = bytes((r, g, b, a)) * w
    return bytearray(row * h)


def blit(dst_w, dst_h, dst, src_w, src_h, src, ox, oy, alpha_scale=1.0):
    """把 src 以 float alpha 混合到 dst 的 (ox, oy)。"""
    for y in range(src_h):
        ty = y + oy
        if ty < 0 or ty >= dst_h:
            continue
        dbase = ty * dst_w * 4
        sbase = y * src_w * 4
        for x in range(src_w):
            tx = x + ox
            if tx < 0 or tx >= dst_w:
                continue
            si = sbase + x * 4
            sa = src[si + 3] * alpha_scale / 255.0
            if sa <= 0.001:
                continue
            di = dbase + tx * 4
            ia = 1.0 - sa
            dst[di] = int(src[si] * sa + dst[di] * ia)
            dst[di + 1] = int(src[si + 1] * sa + dst[di + 1] * ia)
            dst[di + 2] = int(src[si + 2] * sa + dst[di + 2] * ia)
            dst[di + 3] = min(255, int(src[si + 3] * alpha_scale + dst[di + 3] * ia))


def scale_nearest(w, h, buf, factor):
    nw, nh = max(1, int(w * factor)), max(1, int(h * factor))
    out = bytearray(nw * nh * 4)
    xs = [min(w - 1, int(x / factor)) for x in range(nw)]
    for y in range(nh):
        sy = min(h - 1, int(y / factor)) * w
        d = y * nw * 4
        for x in range(nw):
            s = (sy + xs[x]) * 4
            out[d:d + 4] = buf[s:s + 4]
            d += 4
    return nw, nh, out


def scale_bilinear(w, h, buf, factor):
    """双线性缩放，按 alpha 预乘采样，避免透明区的黑色把边缘压暗。"""
    nw, nh = max(1, int(round(w * factor))), max(1, int(round(h * factor)))
    out = bytearray(nw * nh * 4)
    sx = w / float(nw)
    sy = h / float(nh)
    for y in range(nh):
        fy = (y + 0.5) * sy - 0.5
        y0 = int(fy)
        if y0 < 0:
            y0 = 0
        y1 = min(h - 1, y0 + 1)
        wy = fy - y0
        if wy < 0:
            wy = 0.0
        for x in range(nw):
            fx = (x + 0.5) * sx - 0.5
            x0 = int(fx)
            if x0 < 0:
                x0 = 0
            x1 = min(w - 1, x0 + 1)
            wx = fx - x0
            if wx < 0:
                wx = 0.0

            i00 = (y0 * w + x0) * 4
            i10 = (y0 * w + x1) * 4
            i01 = (y1 * w + x0) * 4
            i11 = (y1 * w + x1) * 4

            w00 = (1 - wx) * (1 - wy)
            w10 = wx * (1 - wy)
            w01 = (1 - wx) * wy
            w11 = wx * wy

            a = (buf[i00 + 3] * w00 + buf[i10 + 3] * w10
                 + buf[i01 + 3] * w01 + buf[i11 + 3] * w11)
            if a <= 0.05:
                d = (y * nw + x) * 4
                out[d] = out[d + 1] = out[d + 2] = out[d + 3] = 0
                continue

            r = (buf[i00] * buf[i00 + 3] * w00 + buf[i10] * buf[i10 + 3] * w10
                 + buf[i01] * buf[i01 + 3] * w01 + buf[i11] * buf[i11 + 3] * w11) / a
            g = (buf[i00 + 1] * buf[i00 + 3] * w00 + buf[i10 + 1] * buf[i10 + 3] * w10
                 + buf[i01 + 1] * buf[i01 + 3] * w01 + buf[i11 + 1] * buf[i11 + 3] * w11) / a
            b = (buf[i00 + 2] * buf[i00 + 3] * w00 + buf[i10 + 2] * buf[i10 + 3] * w10
                 + buf[i01 + 2] * buf[i01 + 3] * w01 + buf[i11 + 2] * buf[i11 + 3] * w11) / a

            d = (y * nw + x) * 4
            out[d] = min(255, int(r + 0.5))
            out[d + 1] = min(255, int(g + 0.5))
            out[d + 2] = min(255, int(b + 0.5))
            out[d + 3] = min(255, int(a + 0.5))
    return nw, nh, out

