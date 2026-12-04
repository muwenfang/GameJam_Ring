# -*- coding: utf-8 -*-
"""默认形象 Run 重制：把「默认角色跑动修正.png」拆成序列帧并归一到项目规格。

规格（沿用 Docs/25 §四 与 .tools/steam_mech/normalize_default_scale.py）：
  · 画布 512×512、PPU 320、脚底 y=490（feetOffsetPixels = 234）；
  · 尺度按「头球半径＝人物上部最大内切圆半径」对齐到现有 Run 组（r ≈ 46.4px）；
  · 水平锚点取「头球圆心」，不取包围盒中心（跑动飘带左右长度不等，会让头部左右抖）；
  · 垂直逐帧压回 y=490（验收项「脚底不上下跳」）；
  · 边缘做白底反解（源图是在白底上抠的，不去白边会在暗色地图上出现亮圈）。

源图一行 9 个姿态，全部入循环（12-04 定案：9 帧整体循环，12fps → 0.75s/圈）。
左 3 帧看着像直立小跑、右 6 帧像前倾大步，但实测三者同尺度（头球 r 34.3~35.7）且
环绕接缝 8→0 的剪影 IoU 0.519 是全序列最高之一（组内 0.305~0.603），按源顺序 0..8 即为一条循环。
写入 Default_Run_00..08；06..08 的 .meta 需另建（GUID 唯一），DefaultCharacter_Run.anim
同步为 9 条 PPtr、m_StopTime 0.75。

源图右端 x=2999 有一个 1×2 的灰尘列，split_runs 已按最小宽度过滤，不影响姿态索引。

用法：
  python .tools/default_run/build_run.py --frames 0-8 --scale 1.34 --preview
  python .tools/default_run/build_run.py --frames 0-8 --scale 1.34 --write
"""
import argparse
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402

SHEET = os.path.join(os.path.expanduser("~"), "Downloads", "默认角色跑动修正.png")
DST_DIR = os.path.join(ROOT, "Assets", "Resources", "DefaultCharacter", "Run")

CANVAS = 512
BASELINE = 490
ANCHOR_X = 256.0
ALPHA = 8
HEAD_BAND = 0.28  # 只看人物顶部 28%：再高会把躯干的最大内切圆误判成头（姿态 5 踩过这个坑）
GAP_MERGE = 25
MIN_RUN_WIDTH = 40  # 过滤源图边缘的灰尘列（x=2999 有一列 1px 杂点）


def load_sheet():
    return P.decode(SHEET)


def split_runs(w, h, buf, gap=GAP_MERGE):
    cols = [0] * w
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if buf[base + x * 4 + 3] > ALPHA:
                cols[x] += 1
    runs, start = [], None
    for x, c in enumerate(cols):
        if c > 0 and start is None:
            start = x
        elif c == 0 and start is not None:
            runs.append([start, x - 1])
            start = None
    if start is not None:
        runs.append([start, w - 1])
    merged = []
    for r in runs:
        if merged and r[0] - merged[-1][1] - 1 < gap:
            merged[-1][1] = r[1]
        else:
            merged.append(r)
    return [r for r in merged if r[1] - r[0] + 1 >= MIN_RUN_WIDTH]


def frame_bbox(w, h, buf, x0, x1):
    ys = [y for y in range(h) if any(buf[((y * w) + x) * 4 + 3] > ALPHA
                                     for x in range(x0, x1 + 1))]
    return ys[0], ys[-1]


def chamfer(mw, mh, mask):
    INF = 1e9
    d = [0.0 if not v else INF for v in mask]
    for y in range(mh):
        for x in range(mw):
            i = y * mw + x
            if d[i] == 0.0:
                continue
            b = d[i]
            if x > 0:
                b = min(b, d[i - 1] + 3)
            if y > 0:
                b = min(b, d[i - mw] + 3)
                if x > 0:
                    b = min(b, d[i - mw - 1] + 4)
                if x < mw - 1:
                    b = min(b, d[i - mw + 1] + 4)
            d[i] = b
    for y in range(mh - 1, -1, -1):
        for x in range(mw - 1, -1, -1):
            i = y * mw + x
            if d[i] == 0.0:
                continue
            b = d[i]
            if x < mw - 1:
                b = min(b, d[i + 1] + 3)
            if y < mh - 1:
                b = min(b, d[i + mw] + 3)
                if x < mw - 1:
                    b = min(b, d[i + mw + 1] + 4)
                if x > 0:
                    b = min(b, d[i + mw - 1] + 4)
            d[i] = b
    return d


def head_circle(w, buf, x0, x1, y0, y1, band=HEAD_BAND):
    """返回 (圆心x, 半径)：人物上部 band 区间内最大内切圆 —— 即头部。"""
    mw, mh = x1 - x0 + 1, y1 - y0 + 1
    mask = bytearray(mw * mh)
    for y in range(mh):
        base = ((y0 + y) * w + x0) * 4
        for x in range(mw):
            if buf[base + x * 4 + 3] > ALPHA:
                mask[y * mw + x] = 1
    d = chamfer(mw, mh, mask)
    lim = int(mh * band)
    best, bx = 0.0, mw / 2.0
    for y in range(lim):
        for x in range(mw):
            v = d[y * mw + x]
            if v > best:
                best, bx = v, x
    return x0 + bx, best / 3.0


def sample(buf, w, h, sx, sy, dematte=True):
    """预乘 alpha 双线性采样；dematte 按「白底 matte」反解真色。"""
    if sx < 0 or sy < 0 or sx > w - 1.001 or sy > h - 1.001:
        return 0, 0, 0, 0
    x0, y0 = int(sx), int(sy)
    fx, fy = sx - x0, sy - y0
    x1, y1 = min(x0 + 1, w - 1), min(y0 + 1, h - 1)
    i00 = (y0 * w + x0) * 4
    i10 = (y0 * w + x1) * 4
    i01 = (y1 * w + x0) * 4
    i11 = (y1 * w + x1) * 4
    w00 = (1 - fx) * (1 - fy)
    w10 = fx * (1 - fy)
    w01 = (1 - fx) * fy
    w11 = fx * fy
    a = (buf[i00 + 3] * w00 + buf[i10 + 3] * w10
         + buf[i01 + 3] * w01 + buf[i11 + 3] * w11)
    if a <= 0.5:
        return 0, 0, 0, 0
    ch = []
    for c in range(3):
        ch.append((buf[i00 + c] * buf[i00 + 3] * w00 + buf[i10 + c] * buf[i10 + 3] * w10
                   + buf[i01 + c] * buf[i01 + 3] * w01 + buf[i11 + c] * buf[i11 + 3] * w11) / a)
    if dematte and a < 250.0:
        inv = 255.0 / a
        ch = [max(0.0, (v - 255.0) * inv + 255.0) for v in ch]
    return (min(255, int(ch[0] + 0.5)), min(255, int(ch[1] + 0.5)),
            min(255, int(ch[2] + 0.5)), min(255, int(a + 0.5)))


def build_frame(w, h, buf, box, scale, y0, y1, cx, anchor=ANCHOR_X, dematte=True):
    out = bytearray(CANVAS * CANVAS * 4)
    inv = 1.0 / scale
    lx, rx = box[0] - 2, box[1] + 2
    ty, by = y0 - 2, y1 + 2
    for y in range(CANVAS):
        sy = y1 + (y - BASELINE) * inv
        if sy < ty or sy > by:
            continue
        for x in range(CANVAS):
            sx = cx + (x - anchor) * inv
            if sx < lx or sx > rx:
                continue
            r, g, b, a = sample(buf, w, h, sx, sy, dematte)
            if a:
                i = (y * CANVAS + x) * 4
                out[i] = r
                out[i + 1] = g
                out[i + 2] = b
                out[i + 3] = a
    return out


def bbox_of(img, w, h):
    xs = [x for x in range(w) if any(img[(y * w + x) * 4 + 3] > ALPHA for y in range(h))]
    ys = [y for y in range(h) if any(img[(y * w + x) * 4 + 3] > ALPHA for x in range(w))]
    return min(xs), min(ys), max(xs), max(ys)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames", default="0-8")
    ap.add_argument("--scale", type=float, default=1.34)
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--no-dematte", action="store_true")
    ap.add_argument("--preview", default=os.path.join(ROOT, ".tools", "default_run", "preview.png"))
    args = ap.parse_args()

    if "-" in args.frames:
        a, b = args.frames.split("-")
        idx = list(range(int(a), int(b) + 1))
    else:
        idx = [int(v) for v in args.frames.split(",") if v.strip()]

    w, h, buf = load_sheet()
    runs = split_runs(w, h, buf)
    print("源图检测到 %d 个姿态：%s" % (len(runs), runs))

    # 先量一遍：头球位置 + 相对头球的左右伸出量（放大后），据此定统一锚点，
    # 保证「头球对齐」的同时最长的那一帧也不出画布。
    probes = []
    for i in idx:
        x0, x1 = runs[i]
        y0, y1 = frame_bbox(w, h, buf, x0, x1)
        hx, hr = head_circle(w, buf, x0, x1, y0, y1)
        probes.append((i, x0, x1, y0, y1, hx, hr))

    left = max((hx - x0) for _, x0, _, _, _, hx, _ in probes) * args.scale
    right = max((x1 - hx) for _, _, x1, _, _, hx, _ in probes) * args.scale
    anchor = max(ANCHOR_X, left + 18.0)
    if anchor + right > CANVAS - 4:
        print("  ! 头球锚点 %.1f 会让右侧伸出 %.1f 越界，改用居中" % (anchor, right))
        anchor = CANVAS - right - 4
    print("  头球锚点 x=%.1f（左伸 %.1f / 右伸 %.1f，画布 %d）" % (anchor, left, right, CANVAS))

    frames = []
    for n, (i, x0, x1, y0, y1, hx, hr) in enumerate(probes):
        out = build_frame(w, h, buf, (x0, x1), args.scale, y0, y1, hx, anchor,
                          not args.no_dematte)
        bx = bbox_of(out, CANVAS, CANVAS)
        frames.append((n, out))
        print("  #%d ← 姿态 %d  源 bbox x=%d..%d y=%d..%d  头球 x=%.1f r=%.2f"
              "  → 输出 bbox %s 高 %d" % (n, i, x0, x1, y0, y1, hx, hr, bx, bx[3] - bx[1] + 1))

    if args.write:
        os.makedirs(DST_DIR, exist_ok=True)
        for n, out in frames:
            p = os.path.join(DST_DIR, "Default_Run_%02d.png" % n)
            P.encode(p, CANVAS, CANVAS, out)
            print("  写入", p)

    if args.preview:
        pad = 8
        total_w = len(frames) * CANVAS + (len(frames) + 1) * pad
        total_h = CANVAS + pad * 2
        sheet = bytearray(total_w * total_h * 4)
        for i in range(total_w * total_h):
            sheet[i * 4], sheet[i * 4 + 1], sheet[i * 4 + 2], sheet[i * 4 + 3] = 30, 32, 36, 255
        for n, out in frames:
            ox, oy = pad + n * (CANVAS + pad), pad
            for y in range(CANVAS):
                for x in range(CANVAS):
                    si = (y * CANVAS + x) * 4
                    a = out[si + 3]
                    if not a:
                        continue
                    di = ((oy + y) * total_w + ox + x) * 4
                    for c in range(3):
                        sheet[di + c] = (out[si + c] * a + sheet[di + c] * (255 - a)) // 255
            for x in range(CANVAS):
                di = ((oy + BASELINE) * total_w + ox + x) * 4
                sheet[di], sheet[di + 1], sheet[di + 2] = 80, 200, 120
        P.encode(args.preview, total_w, total_h, sheet)
        print("  预览", args.preview)


if __name__ == "__main__":
    main()
