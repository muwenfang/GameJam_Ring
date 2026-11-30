"""把旧待机帧与新闪避帧按代码的实际换算渲染到同一坐标系，核对人物高度。

换算口径（与 SwordsmanSpriteAnimation 一致）：
  世界高度 = 像素高度 / 素材 PPU × visualScale × 该动作的 scaleMultiplier
  脚底恒在原点（旧帧靠 feetOffsetPixels 补偿，新帧 pivot 已落在脚底）
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from probe import decode, bbox, encode  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, ".tools", "swordsman_dodge", "out")

# (路径, PPU, visualScale, scaleMultiplier, 脚底距画布底像素)
SAMPLES = [
    ("Assets/Resources/Swordsman/Attack_00.png", 100.0, 0.75, 1.0, 19),
    ("Assets/Resources/Swordsman/ImportedFrames/Dodge/Swordsman_Dodge_00.png", 780.0, 0.75, 1.45, 96),
    ("Assets/Resources/Swordsman/ImportedFrames/Dodge/Swordsman_Dodge_04.png", 780.0, 0.75, 1.45, 96),
]

PX_PER_WORLD = 300  # 输出像素密度
GROUND_Y = 560       # 地面线在输出图中的 y（从顶算）


def main():
    os.makedirs(OUT, exist_ok=True)
    cell_w = 420
    total_w = cell_w * len(SAMPLES)
    total_h = 700
    canvas = [bytearray([28] * (total_w * 4)) for _ in range(total_h)]
    for row in canvas:
        for x in range(total_w):
            row[x * 4 + 3] = 255

    for i, (path, ppu, vscale, mult, feet_px) in enumerate(SAMPLES):
        w, h, bpp, src = decode(os.path.join(ROOT, path))
        box = bbox(w, h, bpp, src)
        scale = vscale * mult
        px_per_src = PX_PER_WORLD * scale / ppu  # 源像素 → 输出像素
        feet_out_y = GROUND_Y
        # 源图里脚底所在行（画布底 - feet_px）
        src_feet = h - 1 - feet_px
        ox = i * cell_w + cell_w // 2 - int((box[0] + box[2]) * 0.5 * px_per_src)

        for y in range(box[1], box[3] + 1):
            dy = feet_out_y - int((src_feet - y) * px_per_src)
            if dy < 0 or dy >= total_h:
                continue
            srow = src[y]
            drow = canvas[dy]
            for x in range(box[0], box[2] + 1):
                a = srow[x * 4 + 3]
                if a == 0:
                    continue
                dx = ox + int(x * px_per_src)
                if dx < 0 or dx >= total_w:
                    continue
                k = dx * 4
                al = a / 255.0
                for c in range(3):
                    drow[k + c] = int(srow[x * 4 + c] * al + drow[k + c] * (1 - al))

        height_world = (box[3] - box[1] + 1) / ppu * scale
        print("%-42s 世界高=%.3f  输出高=%dpx" % (
            os.path.basename(path), height_world,
            int((box[3] - box[1] + 1) * px_per_src)))

    # 地面线 + 旧待机人物顶线
    old_top = None
    w, h, bpp, src = decode(os.path.join(ROOT, SAMPLES[0][0]))
    box = bbox(w, h, bpp, src)
    px_per_src = PX_PER_WORLD * SAMPLES[0][2] * SAMPLES[0][3] / SAMPLES[0][1]
    old_top = GROUND_Y - int((h - 1 - SAMPLES[0][4] - box[1]) * px_per_src)

    for x in range(total_w):
        k = x * 4
        canvas[GROUND_Y][k:k + 4] = bytes((255, 90, 90, 255)) if (x % 16 < 8) else bytes((110, 220, 110, 255))
    if 0 <= old_top < total_h:
        for x in range(total_w):
            k = x * 4
            canvas[old_top][k:k + 4] = bytes((90, 170, 255, 255)) if (x % 12 < 6) else bytes((60, 60, 60, 255))
    for i in range(1, len(SAMPLES)):
        for y in range(total_h):
            k = (i * cell_w) * 4
            canvas[y][k:k + 4] = bytes((60, 60, 60, 255))

    out = os.path.join(OUT, "dodge_scale_check.png")
    encode(out, total_w, total_h, canvas)
    print("旧待机顶线 y=%d，输出：%s" % (old_top, out))


if __name__ == "__main__":
    main()
