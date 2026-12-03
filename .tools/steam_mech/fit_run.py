"""把蒸汽机械师 Run 的 6 帧重裁到与其它组一致的规格。

原素材：512×512 / PPU 100 / 脚底 y=466~483 不齐 / 上半身中心 ≈239
目标：  460×512 / PPU 310 / 脚底 y=499     / 上半身中心 = 180（Idle 实测值）

变换是「整组统一平移」而非逐帧对齐：跑步时双脚交替，逐帧对齐会让整个人原地踏步。
用法: python .tools/steam_mech/fit_run.py [--dry]
"""
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402

SRC_DIR = os.path.join(ROOT, "Assets", "Resources", "SteamMechanic", "Run")
DST_DIR = os.path.join(ROOT, "Assets", "Resources", "SteamMechanic")
PREVIEW = os.path.join(ROOT, ".tools", "steam_mech", "run_fit_preview.png")

CANVAS_W, CANVAS_H = 460, 512
TARGET_TOP_CX = 180.0     # Idle 上半身中心实测 180.0
TARGET_FEET_Y = 499       # Idle 脚底 y
SCALE = 1.06              # 再大就会让 Run_03 的背包贴到画布左缘
TOP_BAND = 0.22           # 上半身判定高度比例

COUNT = 6


def top_center(w, h, buf):
    x0, y0, x1, y1 = P.alpha_bbox(w, h, buf)
    ht = y1 - y0 + 1
    yb = y0 + int(ht * TOP_BAND)
    a, c = w, -1
    for y in range(y0, yb + 1):
        base = y * w
        for x in range(w):
            if buf[(base + x) * 4 + 3] > 8:
                if x < a:
                    a = x
                if x > c:
                    c = x
    return (a + c) / 2.0 if c >= 0 else w / 2.0


def main():
    dry = "--dry" in sys.argv

    # ---- 1. 量全组基准 ----
    frames = []
    cxs, feet = [], []
    for i in range(COUNT):
        p = os.path.join(SRC_DIR, "SteamMechanic_Run_%02d.png" % i)
        if not os.path.exists(p):
            raise SystemExit("缺帧: " + p)
        w, h, buf = P.decode(p)
        cx = top_center(w, h, buf)
        x0, y0, x1, y1 = P.alpha_bbox(w, h, buf)
        frames.append((i, p, w, h, buf, x0, y0, x1, y1, cx))
        cxs.append(cx)
        feet.append(y1)
        print("  Run_%02d 上半身中心=%6.1f 脚底y=%d bbox=%d..%d" % (i, cx, y1, x0, x1))

    base_cx = sum(cxs) / float(len(cxs))
    base_feet = max(feet)
    print("\n组基准: 上半身中心均值=%.1f  脚底=max(%d)=%d  缩放=%.2f" % (
        base_cx, base_feet, base_feet, SCALE))
    print("平移量: dx=%+.1f dy=%+.1f（整组统一，保持跑动节奏）\n" % (
        TARGET_TOP_CX - base_cx * SCALE, TARGET_FEET_Y - base_feet * SCALE))

    # 缩放后的整图偏移：final = scaled + offset
    ox = int(round(TARGET_TOP_CX - base_cx * SCALE))
    oy = int(round(TARGET_FEET_Y - base_feet * SCALE))
    print("blit 偏移: ox=%d oy=%d" % (ox, oy))

    outs = []
    for i, p, w, h, buf, x0, y0, x1, y1, cx in frames:
        sw, sh, sb = P.scale_bilinear(w, h, buf, SCALE)
        # 越界检查：缩放后必须在画布可见区
        if ox + sw < 0 or oy + sh < 0:
            raise SystemExit("Run_%02d 完全落在画布外" % i)
        # 关键内容是否被裁：bbox 映射后的范围
        nx0 = ox + int(round(x0 * SCALE))
        nx1 = ox + int(round(x1 * SCALE))
        ny0 = oy + int(round(y0 * SCALE))
        ny1 = oy + int(round(y1 * SCALE))
        clipped = nx0 < 0 or nx1 >= CANVAS_W or ny0 < 0 or ny1 >= CANVAS_H
        print("  Run_%02d 内容区 x=%d..%d y=%d..%d %s" % (
            i, nx0, nx1, ny0, ny1, "**越界**" if clipped else "ok"))
        outs.append((i, sw, sh, sb, clipped))

    if dry:
        print("\n--dry：不写文件")
        return

    # ---- 2. 写 PNG ----
    for i, sw, sh, sb, _ in outs:
        canvas = P.new_canvas(CANVAS_W, CANVAS_H, (0, 0, 0, 0))
        P.blit(CANVAS_W, CANVAS_H, canvas, sw, sh, sb, ox, oy)
        out = os.path.join(DST_DIR, "SteamMechanic_Run_%02d.png" % i)
        P.encode(out, CANVAS_W, CANVAS_H, canvas)
        print("  写入 " + os.path.relpath(out, ROOT))

    # ---- 3. 预览 ----
    sheet = P.new_canvas(CANVAS_W * COUNT // 2, CANVAS_H // 2, (30, 32, 38, 255))
    for k, (i, sw, sh, sb, _) in enumerate(outs):
        hw, hh, hb = P.scale_nearest(CANVAS_W, CANVAS_H, P.decode(
            os.path.join(DST_DIR, "SteamMechanic_Run_%02d.png" % i))[2], 0.5)
        P.blit(sheet[0] if False else CANVAS_W * COUNT // 2, CANVAS_H // 2,
               sheet, hw, hh, hb, k * (CANVAS_W // 2), 0)
    P.encode(PREVIEW, CANVAS_W * COUNT // 2, CANVAS_H // 2, sheet)
    print("\n预览: " + os.path.relpath(PREVIEW, ROOT))


if __name__ == "__main__":
    main()
