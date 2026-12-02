# -*- coding: utf-8 -*-
"""把 Assets/Resources/SteamMechanic 下的 1032x1024 白底「双人条」裁成单人透明序列帧。

源图问题（AI 出图，见 Docs/25）：
1. 每张图里画了 1.5 个人：主角 + 右边露出半个的下一个复制体，两者之间没有干净的白色分隔列；
2. 纯 RGB 无 alpha，背景是 254 的纯白，直接拖进 Unity 就是一个白框；
3. 人物前景与蒸汽/火焰都是白到浅灰，**不能**按「白底阈值」全局一刀切。

处理口径：
- 列剖面（列内暗像素数 > 躯体阈值才算「躯干列」，枪管只有 120 左右）找出完整那一份，
  再用剖面自相关求出的复制间距 s 定右边界 → 得到干净的单人图；
- 去背用「从四边洪水填充纯白」，蒸汽内部的白、刀身高光不会被误删；
- 与背景相邻的一圈像素按亮度算软 alpha 并反解颜色（去白边）；
- 残留的近白像素（蒸汽/白刃）统一染冷灰 + alpha 210，暗色地图上看得见；
- 透明区做 2 圈 RGB 外扩，防双线性采样出白边；
- 统一画布 400x512 / PPU 310 / 脚底 y=500 / 脚底中心 x=150（源图 1032x1024 的 1/2 采样）。

原始图备份在 .tools/steam_mech/src/（不入 Assets）。重跑本脚本会覆盖 Assets 下同名 png。
"""
import os
import shutil
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402

DST = os.path.join(ROOT, "Assets", "Resources", "SteamMechanic")
BACKUP = os.path.join(ROOT, ".tools", "steam_mech", "src")

HALF = 2                     # 1/2 采样：1032x1024 -> 516x512
CANVAS_W, CANVAS_H = 460, 512
FEET_Y = 500
FEET_CX = 180

BG_WHITE = 247               # 洪水填充的纯白阈值
INK_THR = 205                # 「有墨」亮度阈值
BODY_TALL = 125              # 半分辨率下的躯体列阈值（原 250）
BODY_GAP = 12
SOFT_WHITE = 238             # 残留近白 → 染冷灰
STEAM_TINT = (206, 214, 224)


def half_down(w, h, buf):
    nw, nh = w // HALF, h // HALF
    out = bytearray(nw * nh * 4)
    for y in range(nh):
        src = (y * HALF) * w * 4
        row = bytearray(nw * 4)
        for x in range(nw):
            i = src + (x * HALF) * 4
            row[x * 4:x * 4 + 4] = buf[i:i + 4]
        out[y * nw * 4:(y + 1) * nw * 4] = row
    return nw, nh, out


def column_profile(w, h, buf):
    cols = [0] * w
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            i = base + x * 4
            if buf[i] < INK_THR or buf[i + 1] < INK_THR or buf[i + 2] < INK_THR:
                cols[x] += 1
    return cols


def body_runs(cols):
    runs = []
    start = last = None
    for x, c in enumerate(cols):
        if c > BODY_TALL:
            if start is None:
                start = x
            last = x
        elif start is not None and x - last > BODY_GAP:
            runs.append((start, last))
            start = None
    if start is not None:
        runs.append((start, last))
    return runs


def period(cols, lo=215, hi=430):
    """列剖面自相关：两份复制体的水平间距。"""
    w = len(cols)
    best = (1e18, 0)
    for s in range(lo, hi):
        total = n = 0
        for x in range(0, w - s):
            a, b = cols[x], cols[x + s]
            if a or b:
                total += abs(a - b)
                n += 1
        if n and total / n < best[0]:
            best = (total / n, s)
    return best[1] or 350


def cut_background(w, h, buf):
    """四边洪水填充纯白 → 透明；边界一圈按亮度软 alpha；残留近白染冷灰。
    返回 (bbox, frontier)。"""
    bg = bytearray(w * h)
    stack = []

    def is_white(i):
        return buf[i] >= BG_WHITE and buf[i + 1] >= BG_WHITE and buf[i + 2] >= BG_WHITE

    def push(x, y):
        idx = y * w + x
        if not bg[idx] and is_white(idx * 4):
            bg[idx] = 1
            stack.append(idx)

    for x in range(w):
        push(x, 0)
        push(x, h - 1)
    for y in range(h):
        push(0, y)
        push(w - 1, y)

    while stack:
        idx = stack.pop()
        y, x = divmod(idx, w)
        if x > 0:
            push(x - 1, y)
        if x + 1 < w:
            push(x + 1, y)
        if y > 0:
            push(x, y - 1)
        if y + 1 < h:
            push(x, y + 1)

    x0, y0, x1, y1 = w, h, -1, -1
    frontier = []
    for y in range(h):
        base = y * w
        for x in range(w):
            idx = base + x
            i = idx * 4
            if bg[idx]:
                buf[i] = buf[i + 1] = buf[i + 2] = buf[i + 3] = 0
                if 0 < x < w - 1 and 0 < y < h - 1:
                    if not bg[idx - 1] or not bg[idx + 1] or not bg[idx - w] or not bg[idx + w]:
                        frontier.append(idx)
                continue

            m = min(buf[i], buf[i + 1], buf[i + 2])
            if m >= SOFT_WHITE:
                buf[i], buf[i + 1], buf[i + 2] = STEAM_TINT
                buf[i + 3] = 210
            else:
                buf[i + 3] = 255

            # 与背景相邻：按亮度给软 alpha 并反解颜色（去白边）
            if (x > 0 and bg[idx - 1]) or (x + 1 < w and bg[idx + 1]) \
                    or (y > 0 and bg[idx - w]) or (y + 1 < h and bg[idx + w]):
                a = (248 - m) * 255 // 26
                if a <= 0:
                    buf[i] = buf[i + 1] = buf[i + 2] = buf[i + 3] = 0
                    continue
                if a > 255:
                    a = 255
                if a < 250:
                    inv = 255 - a
                    for c in range(3):
                        buf[i + c] = max(0, min(255, (buf[i + c] * 255 - inv * 255) // a))
                buf[i + 3] = a

            if x < x0:
                x0 = x
            if x > x1:
                x1 = x
            if y < y0:
                y0 = y
            if y > y1:
                y1 = y

    # 透明区 RGB 外扩 2 圈（alpha 保持 0），交给双线性采样用
    for _ in range(2):
        src = bytearray(buf)
        for idx in frontier:
            i = idx * 4
            r = g = b = n = 0
            for j in (idx - 1, idx + 1, idx - w, idx + w):
                k = j * 4
                if src[k + 3] > 0:
                    r += src[k]
                    g += src[k + 1]
                    b += src[k + 2]
                    n += 1
            if n:
                buf[i] = r // n
                buf[i + 1] = g // n
                buf[i + 2] = b // n

    if x1 < 0:
        return None, frontier
    return (x0, y0, x1, y1), frontier


def drop_strays(w, h, buf, keep_ratio=0.08, reach=0):
    """删掉离主体太远的小连通块（裁剪窗里混进来的、隔壁那一份的蒸汽/枪口烟）。"""
    labels = [-1] * (w * h)
    comps = []
    for y in range(h):
        for x in range(w):
            idx = y * w + x
            if labels[idx] >= 0 or buf[idx * 4 + 3] < 16:
                continue
            cid = len(comps)
            stack = [idx]
            labels[idx] = cid
            area = 1
            x0 = x1 = x
            y0 = y1 = y
            while stack:
                cur = stack.pop()
                cy, cx = divmod(cur, w)
                if cx < x0:
                    x0 = cx
                if cx > x1:
                    x1 = cx
                if cy < y0:
                    y0 = cy
                if cy > y1:
                    y1 = cy
                for dy in (-1, 0, 1):
                    for dx in (-1, 0, 1):
                        nx, ny = cx + dx, cy + dy
                        if 0 <= nx < w and 0 <= ny < h:
                            ni = ny * w + nx
                            if labels[ni] < 0 and buf[ni * 4 + 3] >= 16:
                                labels[ni] = cid
                                stack.append(ni)
                                area += 1
            comps.append((area, x0, y0, x1, y1))

    if not comps:
        return
    main_id = max(range(len(comps)), key=lambda i: comps[i][0])
    main = comps[main_id]
    limit = max(1200, int(main[0] * keep_ratio))
    for cid, (area, x0, y0, x1, y1) in enumerate(comps):
        if cid == main_id:
            continue
        # 只按面积判定：贴边的蒸汽早就在 main 里了，剩下的连通块要么是隔壁那份的烟，
        # 要么是本体的浮空小烟点，留着反而在暗色地图上像噪点。
        if area >= limit:
            continue
        for y in range(y0, y1 + 1):
            base = y * w
            for x in range(x0, x1 + 1):
                if labels[base + x] == cid:
                    i = (base + x) * 4
                    buf[i] = buf[i + 1] = buf[i + 2] = buf[i + 3] = 0


def feather_side(w, h, buf, side, ramp=10):
    """只对「被裁剪窗切断」的那条边做渐隐（被切断的蒸汽），四边分别调用。"""
    for k in range(ramp):
        f = int(255 * (k + 1) / float(ramp + 1))
        if side in ("L", "R"):
            x = k if side == "L" else w - 1 - k
            for y in range(h):
                i = (y * w + x) * 4
                buf[i + 3] = buf[i + 3] * f // 255
        else:
            y = k if side == "T" else h - 1 - k
            for x in range(w):
                i = (y * w + x) * 4
                buf[i + 3] = buf[i + 3] * f // 255


def build_one(path):
    w, h, raw = P.decode(path)
    w, h, buf = half_down(w, h, raw)
    cols = column_profile(w, h, buf)
    runs = body_runs(cols)
    if not runs:
        raise RuntimeError("找不到躯干列: " + path)

    s = period(cols)

    if runs[0][0] > 20:
        bs = runs[0][0]
        next_body = runs[1][0] if len(runs) > 1 else w
        right_limit = min(next_body - 8, bs + s - 8)
    else:
        bs = runs[1][0] if len(runs) > 1 else runs[0][0]
        right_limit = bs + s - 8

    x0 = max(0, bs - 28)
    x1 = min(w - 1, right_limit)
    if x1 - x0 < 150:
        x1 = min(w - 1, x0 + 150)

    cw, ch, crop = P.crop(w, h, buf, (x0, 0, x1, h - 1))
    box, _ = cut_background(cw, ch, crop)
    if box is None:
        raise RuntimeError("抠图后是空的: " + path)
    drop_strays(cw, ch, crop)
    box = P.alpha_bbox(cw, ch, crop)
    bx0, by0, bx1, by1 = box
    ow, oh, obj = P.crop(cw, ch, crop, box)

    # 内容贴着裁剪窗边 = 被切断（多半是蒸汽），那条边做渐隐；底边是脚，绝不能淡出
    if bx0 == 0:
        feather_side(ow, oh, obj, "L")
    if bx1 == cw - 1:
        feather_side(ow, oh, obj, "R")
    if by0 == 0:
        feather_side(ow, oh, obj, "T")

    # 脚底中心：最下 6 行不透明像素的 x 重心
    fx = 0.0
    fn = 0
    for y in range(max(0, oh - 6), oh):
        base = y * ow * 4
        for x in range(ow):
            if obj[base + x * 4 + 3] > 96:
                fx += x
                fn += 1
    feet_cx = fx / fn if fn else ow / 2.0

    canvas = P.new_canvas(CANVAS_W, CANVAS_H, (0, 0, 0, 0))
    ox = int(round(FEET_CX - feet_cx))
    oy = FEET_Y - oh
    ox = max(0, min(CANVAS_W - ow, ox))
    if ow > CANVAS_W:          # 兜底：画布比图像窄时按行裁剪，绝不跨行写入
        obj = P.crop(ow, oh, obj, (0, 0, CANVAS_W - 1, oh - 1))[2]
        ow = CANVAS_W
        ox = 0
    for y in range(oh):
        ty = y + oy
        if 0 <= ty < CANVAS_H:
            row = obj[y * ow * 4:(y + 1) * ow * 4]
            start = ty * CANVAS_W * 4 + ox * 4
            canvas[start:start + len(row)] = row

    info = dict(crop=(x0, x1), period=s, feet=(round(feet_cx), oh), size=(ow, oh))
    return CANVAS_W, CANVAS_H, canvas, info


def main():
    os.makedirs(BACKUP, exist_ok=True)
    names = sorted(f for f in os.listdir(DST) if f.lower().endswith(".png"))
    if not names:
        raise SystemExit("没有 png: " + DST)

    for name in names:
        src = os.path.join(DST, name)
        bak = os.path.join(BACKUP, name)
        if not os.path.exists(bak):
            shutil.copy2(src, bak)
        out_w, out_h, data, info = build_one(bak)
        P.encode(src, out_w, out_h, data)
        print("%-32s crop=%s period=%d feet=%s size=%s"
              % (name, info["crop"], info["period"], info["feet"], info["size"]), flush=True)
    print("完成：%d 帧 -> %s" % (len(names), DST))


if __name__ == "__main__":
    main()
