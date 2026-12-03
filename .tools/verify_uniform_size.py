"""校验「统一身高」的数值结果，并输出前后对照图。

只读资产，不改任何游戏资源。
用法: python .tools/verify_uniform_size.py
"""
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402

REF_PX = 441.0
REF_PPU = 320.0
REF_WH = REF_PX / REF_PPU   # 1.378125

# (显示名, 待机首帧路径, meta PPU, 旧 visualScale)
CAST = [
    ("默认形象", "Assets/Resources/DefaultCharacter/Idle/Default_Idle_00.png", 320.0, 1.00),
    ("剑客", "Assets/Resources/Swordsman/Attack_00.png", 100.0, 0.75),
    ("斯巴达", "Assets/Resources/Spartan/ImportedFrames/Idle/Spartan_Idle_00.png", 780.0, 0.78),
    ("精灵游侠", "Assets/Resources/ElfRanger/ElfRanger_Idle_00.png", 292.0, 0.70),
    ("蒸汽机械师", "Assets/Resources/SteamMechanic/SteamMechanic_Idle_00.png", 310.0, 1.00),
    ("钟表师", "Assets/Resources/Clockmaker/Clockmaker_Idle_00.png", 640.0, 1.00),
]

# 对照图：1 世界单位 = 400 px
PX_PER_UNIT = 400.0
PAD_TOP = 40
LABEL_H = 34
GAP = 56


def load_frame(path):
    w, h, buf = P.decode(path)
    x0, y0, x1, y1 = P.alpha_bbox(w, h, buf)
    if x1 < 0:
        return None
    return w, h, buf, x0, y0, x1, y1


def draw_into(canvas, cw, ch, frame, scale, foot_x, foot_y):
    """把 frame 按 scale 缩放后，以 (foot_x, foot_y) 为脚底位置贴入画布。"""
    w, h, buf, x0, y0, x1, y1 = frame
    sw = max(1, int(round(w * scale)))
    sh = max(1, int(round(h * scale)))
    if abs(scale - 1.0) < 1e-6:
        sb, sw, sh = buf, w, h
    elif scale < 1.0:
        sw, sh, sb = P.scale_nearest(w, h, buf, scale)
    else:
        sw, sh, sb = P.scale_bilinear(w, h, buf, scale)
    # 脚底对齐：原脚底 y1 → 目标 foot_y
    ox = int(round(foot_x - (x0 + x1) * 0.5 * scale))
    oy = int(round(foot_y - y1 * scale))
    P.blit(cw, ch, canvas, sw, sh, sb, ox, oy)


def main():
    rows = []
    print("%-12s %-8s %-8s %-10s %-10s %-10s %-8s" % (
        "角色", "像素高", "PPU", "原生世界高", "旧世界高", "新世界高", "新旧比"))
    for name, rel, ppu, old_scale in CAST:
        path = os.path.join(ROOT, rel)
        if not os.path.exists(path):
            print("%-12s 缺失: %s" % (name, rel))
            continue
        w, h, buf = P.decode(path)
        x0, y0, x1, y1 = P.alpha_bbox(w, h, buf)
        hp = y1 - y0 + 1
        native = hp / ppu
        new_scale = REF_WH / native
        old_wh = native * old_scale
        new_wh = native * new_scale
        rows.append(dict(name=name, path=path, ppu=ppu, hp=hp, native=native,
                         old_scale=old_scale, new_scale=new_scale,
                         old_wh=old_wh, new_wh=new_wh, frame=(w, h, buf, x0, y0, x1, y1)))
        print("%-12s %-8d %-8g %-10.4f %-10.4f %-10.4f %-8.3f" % (
            name, hp, ppu, native, old_wh, new_wh, new_wh / old_wh))

    if not rows:
        return

    # ---------- 对照图 ----------
    total_max_wh = max(max(r["old_wh"], r["new_wh"]) for r in rows)
    panel_h = int(total_max_wh * PX_PER_UNIT) + PAD_TOP + LABEL_H

    # 每角色列宽按最宽内容算（按新缩放）
    col_ws = []
    for r in rows:
        w, h, buf, x0, y0, x1, y1 = r["frame"]
        px_w = (x1 - x0 + 1) * r["new_scale"] * PX_PER_UNIT / r["ppu"]
        col_ws.append(int(round(px_w * 1.15)))
    total_w = sum(col_ws) + GAP * (len(rows) + 1)
    canvas_h = panel_h * 2 + GAP
    canvas = P.new_canvas(total_w, canvas_h, (26, 28, 34, 255))

    for band in range(2):
        top = band * (panel_h + GAP)
        # 地面线
        foot_y = top + PAD_TOP + int(total_max_wh * PX_PER_UNIT)
        for x in range(total_w):
            idx = (foot_y * total_w + x) * 4
            canvas[idx] = 90
            canvas[idx + 1] = 96
            canvas[idx + 2] = 110
            canvas[idx + 3] = 255

        cx = GAP
        for i, r in enumerate(rows):
            vs = r["old_scale"] if band == 0 else r["new_scale"]
            # 图中 1 世界单位 = PX_PER_UNIT 像素；原图像素要先按 PPU 折成世界单位再乘回来。
            scale = vs * PX_PER_UNIT / r["ppu"]
            draw_into(canvas, total_w, canvas_h, r["frame"], scale, cx + col_ws[i] // 2, foot_y)
            cx += col_ws[i] + GAP

    out = os.path.join(ROOT, "output", "角色身高统一对照.png")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    P.encode(out, total_w, canvas_h, canvas)
    print()
    print("上排 = 统一前（各自原 visualScale），下排 = 统一后（全部 1.3781 世界单位）")
    print("输出:", out, "%dx%d" % (total_w, canvas_h))


if __name__ == "__main__":
    main()
