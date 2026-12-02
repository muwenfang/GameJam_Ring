# -*- coding: utf-8 -*-
"""默认形象：① 所有帧脚底贴 y=490；② 把 jump / dodge / run 归一到待机的人物尺度。

尺度依据（人物上部 10~15% 处的最大内切圆＝头球半径，对整个人物剪影做距离变换）：
    Idle 45.0px / Run 39.7 / Jump 34.5 / Dodge 33.3
→ 相对待机 Run 0.88、Jump 0.77、Dodge 0.74：跳跃与闪避是另一次渲染的更小尺寸素材，
  按同一 PPU 播放就会「跳起来、翻滚时人变小」。

重采样锚点取「包围盒水平中心 + 脚底」，保证人物在原地长高、不横向漂移；
输出仍是 512×512，文件名与 .meta / GUID 不变，组件侧无需改动。
运行前请先用 backup_default/ 还原原图（本脚本不是幂等的）。
"""
import os
import sys
import glob

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
BASELINE = 490
ALPHA = 8

FACTORS = {
    "Idle": 1.0,
    "Run": 45.0 / 39.7,
    "Jump": 45.0 / 34.5,
    "Dodge": 45.0 / 33.3,
}


def bbox(w, h, buf):
    x0, y0, x1, y1 = w, h, -1, -1
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                if x < x0: x0 = x
                if x > x1: x1 = x
                if y < y0: y0 = y
                if y > y1: y1 = y
    return x0, y0, x1, y1


def shift(w, h, buf, dx, dy):
    out = bytearray(w * h * 4)
    for y in range(h):
        sy = y - dy
        if sy < 0 or sy >= h:
            continue
        drow = y * w * 4
        srow = sy * w * 4
        if dx == 0:
            out[drow:drow + w * 4] = buf[srow:srow + w * 4]
        else:
            for x in range(w):
                sx = x - dx
                if 0 <= sx < w:
                    d = drow + x * 4
                    s = srow + sx * 4
                    out[d:d + 4] = buf[s:s + 4]
    return out


def rescale(w, h, buf, factor, ax, ay):
    if abs(factor - 1.0) < 1e-6:
        return buf
    out = bytearray(w * h * 4)
    inv = 1.0 / factor
    for y in range(h):
        sy = ay + (y - ay) * inv
        y0 = int(sy)
        if y0 < 0:
            y0 = 0
        if y0 >= h - 1:
            y0 = y1 = h - 1
            wy = 0.0
        else:
            y1 = y0 + 1
            wy = sy - y0
            if wy < 0:
                wy = 0.0
        for x in range(w):
            sx = ax + (x - ax) * inv
            x0 = int(sx)
            if x0 < 0:
                x0 = 0
            if x0 >= w - 1:
                x0 = x1 = w - 1
                wx = 0.0
            else:
                x1 = x0 + 1
                wx = sx - x0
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
            if a <= 0.5:
                continue
            d = (y * w + x) * 4
            out[d] = min(255, int((buf[i00] * buf[i00 + 3] * w00 + buf[i10] * buf[i10 + 3] * w10
                                   + buf[i01] * buf[i01 + 3] * w01 + buf[i11] * buf[i11 + 3] * w11) / a + 0.5))
            out[d + 1] = min(255, int((buf[i00 + 1] * buf[i00 + 3] * w00 + buf[i10 + 1] * buf[i10 + 3] * w10
                                       + buf[i01 + 1] * buf[i01 + 3] * w01 + buf[i11 + 1] * buf[i11 + 3] * w11) / a + 0.5))
            out[d + 2] = min(255, int((buf[i00 + 2] * buf[i00 + 3] * w00 + buf[i10 + 2] * buf[i10 + 3] * w10
                                       + buf[i01 + 2] * buf[i01 + 3] * w01 + buf[i11 + 2] * buf[i11 + 3] * w11) / a + 0.5))
            out[d + 3] = min(255, int(a + 0.5))
    return out


def main():
    for grp, factor in FACTORS.items():
        print("== %s  ×%.3f" % (grp, factor))
        for p in sorted(glob.glob(os.path.join(ROOT, grp, "*.png"))):
            w, h, buf = png_io.decode(p)
            x0, y0, x1, y1 = bbox(w, h, buf)
            # ① 脚底贴基线
            buf = shift(w, h, buf, 0, BASELINE - y1)
            x0, y0, x1, y1 = bbox(w, h, buf)
            ax = (x0 + x1) / 2.0
            # ② 以「水平中心 + 脚底」为锚点等比重采样
            buf = rescale(w, h, buf, factor, ax, BASELINE)
            # ③ 重采样后最低点可能落 1px，压回基线
            x0, y0, x1, y1 = bbox(w, h, buf)
            buf = shift(w, h, buf, 0, BASELINE - y1)

            png_io.encode(p, w, h, buf)
            print("  %-22s 原始底 %3d → 490；锚点 x=%.1f；输出 高 %3d" % (
                os.path.basename(p), y1, ax, y1 - y0))


if __name__ == "__main__":
    main()
