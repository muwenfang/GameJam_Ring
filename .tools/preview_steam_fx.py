"""把 SteamPelletSprite / SteamPuff 的像素逻辑导出成 PNG 预览（深底 + 放大）。

与 Assets/Scripts/Flow/ProjectileView.cs 的生成逻辑逐行对齐；
改过 C# 的贴图算法后必须同步这里的实现，否则预览图会说谎。
"""

import math
import struct
import zlib


def _lerp(a, b, t):
    return a + (b - a) * t


def _clerp(a, b, t):
    t = max(0.0, min(1.0, t))
    return tuple(_lerp(a[i], b[i], t) for i in range(3))


BRASS_DARK = (0.58, 0.36, 0.11)
BRASS = (0.86, 0.60, 0.22)
CORE = (1.0, 0.86, 0.46)
HIGHLIGHT = (1.0, 0.97, 0.84)
TAIL_HOT = (1.0, 0.72, 0.24)
TAIL_COOL = (1.0, 0.97, 0.80)


def pellet_pixels(width=32, height=18):
    half_h = (height - 1) * 0.5
    radius = half_h - 1.0
    out = []
    for y in range(height):
        row = []
        for x in range(width):
            t = x / (width - 1)
            alpha = 0.0
            rgb = BRASS_DARK

            if t >= 0.30:
                taper = _lerp(1.0, 0.28, (t - 0.80) / 0.20) if t > 0.80 else 1.0
                if t < 0.40:
                    taper *= _lerp(0.86, 1.0, (t - 0.30) / 0.10)
                ny = (y - half_h) / max(0.01, radius * taper)
                radial = abs(ny)
                if radial <= 1.0:
                    alpha = 1.0 - min(1.0, max(0.0, (radial - 0.72) / 0.28)) * 0.50
                    rgb = _clerp(BRASS_DARK, BRASS, (t - 0.30) * 1.7)
                    if t > 0.50:
                        rgb = _clerp(rgb, CORE, (t - 0.50) / 0.40)
                    rgb = _clerp(rgb, BRASS_DARK, min(1.0, max(0.0, (ny + 0.25) / 1.25)) * 0.35)
                    if abs(ny) < 0.24 and t > 0.42:
                        rgb = _clerp(rgb, HIGHLIGHT, 0.45 + 0.40 * t)
                    if t < 0.38:
                        rgb = _clerp(rgb, BRASS_DARK, 0.35)

            if t < 0.40:
                tail = min(1.0, max(0.0, (0.40 - t) / 0.40))
                spread = _lerp(0.72, 0.04, tail * tail)
                ty = (y - half_h) / max(0.01, radius * spread)
                radial = ty * ty
                if radial <= 1.0:
                    soft = 1.0 - min(1.0, max(0.0, (radial - 0.10) / 0.90))
                    ta = (1.0 - tail * 0.88) * 0.92 * soft
                    if ta > alpha:
                        alpha = ta
                        rgb = _clerp(TAIL_HOT, TAIL_COOL, 1.0 - tail)
            row.append((rgb, alpha))
        out.append(row)
    return out


def puff_pixels(res=64):
    center = (res - 1) * 0.5
    out = []
    for y in range(res):
        row = []
        for x in range(res):
            dx = (x - center) / center
            dy = (y - center) / center
            r = math.sqrt(dx * dx + dy * dy)
            wobble = 1.0 + 0.04 * math.sin(math.atan2(dy, dx) * 3.0)
            edge = min(1.0, max(0.0, 1.0 - r * wobble))
            a = edge * edge * (3.0 - 2.0 * edge)
            row.append(((1.0, 0.988, 0.957), a))
        out.append(row)
    return out


def compose(sprite, scale, bg=(0.10, 0.12, 0.16)):
    h = len(sprite)
    w = len(sprite[0])
    W, H = w * scale, h * scale
    px = bytearray()
    for Y in range(H):
        px.append(0)
        sy = Y // scale
        for X in range(W):
            sx = X // scale
            rgb, a = sprite[sy][sx]
            r = int(round((rgb[0] * a + bg[0] * (1 - a)) * 255))
            g = int(round((rgb[1] * a + bg[1] * (1 - a)) * 255))
            b = int(round((rgb[2] * a + bg[2] * (1 - a)) * 255))
            px += bytes((max(0, min(255, r)), max(0, min(255, g)), max(0, min(255, b))))
    return W, H, bytes(px)


def write_png(path, W, H, raw):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(
            ">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 9))
    png += chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


pellet = pellet_pixels()
W, H, raw = compose(pellet, 14)
write_png("output/steam_pellet_preview.png", W, H, raw)
print("弹丸预览 %d x %d" % (W, H))

# 排成一行看飞行姿态（模拟 4 枚散弹散开后的观感）
strip_w = 32 * 6
strip = [[(pellet[y][x % 32] if (x // 32) % 2 == 0 else (BRASS_DARK, 0.0))
          for x in range(strip_w)] for y in range(18)]
W, H, raw = compose(strip, 10)
write_png("output/steam_pellet_strip.png", W, H, raw)

puff = puff_pixels()
W, H, raw = compose(puff, 4)
write_png("output/steam_puff_preview.png", W, H, raw)
print("白汽预览 %d x %d" % (W, H))
