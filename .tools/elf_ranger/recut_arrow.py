# -*- coding: utf-8 -*-
"""重新切游侠箭矢：把 src/arrow/pflow_*.png 的直通 alpha 正确写回工程。

问题根因：上一版导出把 alpha 全写成 255（RGB 与源图逐像素一致，只有 alpha 被抹平），
于是 644x210 的整张画布在游戏里是一只不透明黑框。

做法：
- 直接沿用源图的直通 alpha（源图半透明像素的 RGB 是真实颜色，不是压白底，勿再做去白）。
- 对全透明像素做 2 轮 RGB 外扩（alpha bleed），避免双线性采样把黑边拉进箭身。
- 画布、文件名、.meta / GUID 全部保持原样，运行时 ArrowFrames() 的加载与缩放口径不变。
"""
import os
import glob
import png_io

SRC = r"D:\unity\GameJam_Ring\.tools\elf_ranger\src\arrow"
DST = r"D:\unity\GameJam_Ring\Assets\Resources\ElfRanger"
OUT = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"


def bleed(w, h, buf, rounds=2):
    for _ in range(rounds):
        src = bytearray(buf)
        for y in range(h):
            for x in range(w):
                i = (y * w + x) * 4
                if src[i + 3] != 0:
                    continue
                r = g = b = n = 0
                for dy in (-1, 0, 1):
                    yy = y + dy
                    if yy < 0 or yy >= h:
                        continue
                    for dx in (-1, 0, 1):
                        xx = x + dx
                        if xx < 0 or xx >= w:
                            continue
                        j = (yy * w + xx) * 4
                        if src[j + 3] > 8:
                            r += src[j]
                            g += src[j + 1]
                            b += src[j + 2]
                            n += 1
                if n:
                    buf[i] = r // n
                    buf[i + 1] = g // n
                    buf[i + 2] = b // n
    return buf


def proof(paths, out):
    """暗底联系表：验证没有黑框、没有白边。"""
    imgs = [png_io.decode(p) for p in paths]
    f = 0.5
    cw = int(max(i[0] for i in imgs) * f)
    ch = int(max(i[1] for i in imgs) * f)
    canvas = png_io.new_canvas(cw, ch * len(imgs), (32, 40, 46, 255))
    for k, (w, h, buf) in enumerate(imgs):
        sw, sh, small = png_io.scale_nearest(w, h, buf, f)
        png_io.blit(cw, ch * len(imgs), canvas, sw, sh, small, 0, k * ch)
        for x in range(cw):
            d = ((k * ch) * cw + x) * 4
            canvas[d] = canvas[d + 1] = canvas[d + 2] = 80
    png_io.encode(out, cw, ch * len(imgs), canvas)
    print("proof ->", out)


def main():
    srcs = sorted(glob.glob(os.path.join(SRC, "pflow_*.png")))
    if len(srcs) != 12:
        raise SystemExit("源帧数量异常: %d" % len(srcs))

    written = []
    for i, p in enumerate(srcs, start=1):
        w, h, buf = png_io.decode(p)
        bleed(w, h, buf, 2)
        name = "ElfRanger_Arrow_%02d.png" % (i - 1)
        dst = os.path.join(DST, name)
        png_io.encode(dst, w, h, buf)
        # 校验：不透明度必须回落
        w2, h2, chk = png_io.decode(dst)
        al = chk[3::4]
        opaque = sum(1 for a in al if a == 255) / float(len(al))
        print("%-26s %4dx%-4d opaque%%=%.3f a_min=%d a_max=%d" % (name, w2, h2, opaque, min(al), max(al)))
        written.append(dst)

    proof(written, os.path.join(OUT, "arrow_recut_dark.png"))


if __name__ == "__main__":
    main()
