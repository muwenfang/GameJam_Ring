# -*- coding: utf-8 -*-
"""默认形象（DefaultCharacter）序列帧：统一「脚底贴基线 y=490」。

背景：组件用固定 feetOffsetPixels=234 换算脚底位置，前提是**每一帧的最低不透明像素都在 y=490**。
实际导出只做了去白，没做落地对齐：
- Run 帧最低点在 458~496 之间漂（最多 32px ≈ 0.10 世界单位，跑起来上下浮）；
- Jump 帧在 347~491 之间（最高那帧离地 143px ≈ 0.45 世界单位），叠上 CombatBody 的
  JumpOffset 就是「两次位移叠加」，跳跃高度约为其他角色的 1.5 倍。

做法：整帧按 alpha 最低点整体平移，画布仍 512×512、文件名与 .meta 不变。
"""
import os
import sys
import shutil
import glob

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "elf_ranger"))
import png_io  # noqa: E402

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources\DefaultCharacter"
BACKUP = r"D:\unity\GameJam_Ring\.tools\steam_mech\backup_default"
PROBE = r"D:\unity\GameJam_Ring\.tools\elf_ranger\probe"
BASELINE = 490
ALPHA = 8


def bottom_row(w, h, buf):
    for y in range(h - 1, -1, -1):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                return y
    return None


def shift_vertical(w, h, buf, dy):
    out = bytearray(w * h * 4)
    for y in range(h):
        sy = y - dy
        if 0 <= sy < h:
            d = y * w * 4
            out[d:d + w * 4] = buf[sy * w * 4:(sy + 1) * w * 4]
    return out


def main():
    if os.path.isdir(BACKUP):
        shutil.rmtree(BACKUP)

    total = 0
    for grp in ["Idle", "Run", "Jump", "Dodge"]:
        files = sorted(glob.glob(os.path.join(ROOT, grp, "*.png")))
        print("== %s  n=%d" % (grp, len(files)))
        for p in files:
            w, h, buf = png_io.decode(p)
            b0 = bottom_row(w, h, buf)
            dy = BASELINE - b0
            name = os.path.basename(p)
            bak = os.path.join(BACKUP, grp)
            os.makedirs(bak, exist_ok=True)
            shutil.copy2(p, os.path.join(bak, name))

            if dy != 0:
                buf = shift_vertical(w, h, buf, dy)
                png_io.encode(p, w, h, buf)

            b1 = bottom_row(w, h, buf)
            print("  %-22s bottom %d -> %d (shift %+d)" % (name, b0, b1, dy))
            total += 1 if dy else 0

    print("已平移 %d 帧，原图备份在 %s" % (total, BACKUP))


if __name__ == "__main__":
    main()
