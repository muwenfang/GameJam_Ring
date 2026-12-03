"""剑士闪避帧修复：去除白边（去白边=按深度压暗边缘 RGB），并清除被切断的地面/尘土亮条。

用法：
  python fix.py --dry          # 只出预览，不覆盖 Assets
  python fix.py                # 覆盖 Assets（先备份到 .tools/swordsman_fix/backup）

原理：
  源素材是「深色剪影 + 一圈被抠图带进来的白色柔光」。alpha 通道把整圈白也标成了不透明，
  所以直接调 alpha 会让角色缩小／半透明。这里保持 alpha 形状不变，只把边缘若干像素的
  RGB 按「距背景的深度」压暗到墨色，白色柔光因此消失，剪影尺寸与边缘抗锯齿都保留。
  地面/尘土的亮条是被 96px 内框硬切断的残留，按「亮 + 薄 + 位于底部」直接清空 alpha。
"""
import os
import shutil
import sys
from collections import deque

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from analyze import decode, encode, ROOT

BACKUP = os.path.join(ROOT, ".tools", "swordsman_fix", "backup")
OUT = os.path.join(ROOT, ".tools", "swordsman_fix", "out")

ALPHA_TH = 8
PURE_WHITE = 185        # 残留的纯白一律压到 PURE_WHITE_CAP
PURE_WHITE_CAP = 60

# 两批素材的白边宽度不同：新批（1536²、PPU 780）约 12px 柔光；旧批（256×240、PPU 100）约 1~2px 硬描边。
BATCHES = [
    dict(folder=os.path.join(ROOT, "Assets", "Resources", "Swordsman", "ImportedFrames", "Dodge"),
         tag="dodge", edge_depth=12, cap_base=30, cap_step=7, dust_y=1400, pivot_row=1439),
    dict(folder=os.path.join(ROOT, "Assets", "Resources", "Swordsman"),
         tag="classic", edge_depth=3, cap_base=30, cap_step=20, dust_y=10 ** 6, pivot_row=None),
]


def lum(r, g, b):
    return (r * 299 + g * 587 + b * 114) // 1000


def depth_map(A, w, h, box):
    """8 邻域倒角距离：返回每个像素到「透明区」的近似像素距离（0 表示本身透明）。"""
    x0, y0, x1, y1 = box
    INF = 1 << 14
    dep = [INF] * (w * h)
    for y in range(y0, y1):
        base = y * w
        for x in range(x0, x1):
            if A[base + x] <= ALPHA_TH:
                dep[base + x] = 0
    for y in range(y0, y1):
        base = y * w
        for x in range(x0, x1):
            i = base + x
            v = dep[i]
            if v == 0:
                continue
            if x > x0:
                t = dep[i - 1] + 3
                if t < v: v = t
            if y > y0:
                up = i - w
                t = dep[up] + 3
                if t < v: v = t
                if x > x0:
                    t = dep[up - 1] + 4
                    if t < v: v = t
                if x + 1 < x1:
                    t = dep[up + 1] + 4
                    if t < v: v = t
            dep[i] = v
    for y in range(y1 - 1, y0 - 1, -1):
        base = y * w
        for x in range(x1 - 1, x0 - 1, -1):
            i = base + x
            v = dep[i]
            if v == 0:
                continue
            if x + 1 < x1:
                t = dep[i + 1] + 3
                if t < v: v = t
            if y + 1 < y1:
                dn = i + w
                t = dep[dn] + 3
                if t < v: v = t
                if x + 1 < x1:
                    t = dep[dn + 1] + 4
                    if t < v: v = t
                if x > x0:
                    t = dep[dn - 1] + 4
                    if t < v: v = t
            dep[i] = v
    return dep


def clean(path, cfg):
    EDGE_DEPTH, CAP_BASE, CAP_STEP = cfg["edge_depth"], cfg["cap_base"], cfg["cap_step"]
    DUST_Y = cfg["dust_y"]
    w, h, bpp, rows = decode(path)
    if bpp != 4:
        raise ValueError("需要 RGBA：%s" % path)
    D = bytearray().join(rows)
    A = bytearray(w * h)
    for y in range(h):
        row = rows[y]
        A[y * w:(y + 1) * w] = row[3::4]

    xs, ys, xe, ye = w, h, 0, 0
    for y in range(h):
        base = y * w
        for x in range(w):
            if A[base + x] > ALPHA_TH:
                if x < xs: xs = x
                if x > xe: xe = x
                if y < ys: ys = y
                if y > ye: ye = y
    box = (max(0, xs - 12), max(0, ys - 12), min(w, xe + 13), min(h, ye + 13))
    dep = depth_map(A, w, h, box)

    white_before = 0
    white_after = 0
    killed_alpha = 0
    for y in range(ys, ye + 1):
        base = y * w
        for x in range(xs, xe + 1):
            i = base + x
            a = A[i]
            if a <= ALPHA_TH:
                continue
            o = i * 4
            r, g, b = D[o], D[o + 1], D[o + 2]
            L = lum(r, g, b)
            d = dep[i] // 3
            if a > 200 and L >= 195:
                white_before += 1
            # 1) 底部被硬切断的亮线：清空 alpha
            if L >= 100 and d <= 14 and y >= DUST_Y:
                A[i] = 0
                killed_alpha += 1
                continue
            # 2) 边缘白边：按深度压暗 RGB（alpha 不动）
            if d < EDGE_DEPTH:
                cap = CAP_BASE + CAP_STEP * (d - 1) if d >= 1 else CAP_BASE
                if L > cap:
                    s = cap / float(L)
                    D[o] = int(r * s)
                    D[o + 1] = int(g * s)
                    D[o + 2] = int(b * s)
                    r, g, b = D[o], D[o + 1], D[o + 2]
                    L = lum(r, g, b)
            # 3) 兜底：任何残留纯白都压暗，保证边缘不再发白
            if L >= PURE_WHITE:
                s = PURE_WHITE_CAP / float(L)
                D[o] = int(r * s)
                D[o + 1] = int(g * s)
                D[o + 2] = int(b * s)
                r, g, b = D[o], D[o + 1], D[o + 2]
                L = lum(r, g, b)
            if a > 200 and L >= 195:
                white_after += 1

    # 3) 去掉清空 alpha 后留下的小碎块
    removed = remove_small(A, w, h, box, min_px=40)
    # 4) 写回 alpha
    for y in range(h):
        base = y * w
        row = bytearray(D[y * 4 * w:(y + 1) * 4 * w])
        for x in range(w):
            row[x * 4 + 3] = A[base + x]
        rows[y] = bytes(row)

    # 5) 统计脚底（深色主体最低行）
    dark_bottom = None
    for y in range(h - 1, -1, -1):
        base = y * w
        for x in range(w):
            i = base + x
            if A[i] > ALPHA_TH:
                o = i * 4
                if lum(D[o], D[o + 1], D[o + 2]) <= 100:
                    dark_bottom = y
                    break
        if dark_bottom is not None:
            break

    # 6) 残留亮度统计
    hi140 = hi100 = 0
    for y in range(ys, ye + 1):
        for x in range(xs, xe + 1):
            i = y * w + x
            if A[i] <= ALPHA_TH:
                continue
            o = i * 4
            L = lum(D[o], D[o + 1], D[o + 2])
            if L >= 140:
                hi140 += 1
            elif L >= 100:
                hi100 += 1

    print("  %-28s 白像素 %d→%d  清掉alpha %d  小碎块 %d  脚底行 %s  残留亮(L>=140)=%d (100..139)=%d"
          % (os.path.basename(path), white_before, white_after,
             killed_alpha, removed, dark_bottom, hi140, hi100))
    return w, h, rows, dark_bottom


def remove_small(A, w, h, box, min_px=40):
    x0, y0, x1, y1 = box
    seen = bytearray(w * h)
    removed = 0
    for y in range(y0, y1):
        base = y * w
        for x in range(x0, x1):
            i = base + x
            if A[i] <= ALPHA_TH or seen[i]:
                continue
            q = deque([i])
            seen[i] = 1
            comp = []
            while q:
                c = q.popleft()
                comp.append(c)
                cy, cx = divmod(c, w)
                for nx, ny in ((cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1)):
                    if x0 <= nx < x1 and y0 <= ny < y1:
                        j = ny * w + nx
                        if A[j] > ALPHA_TH and not seen[j]:
                            seen[j] = 1
                            q.append(j)
            if len(comp) < min_px:
                for c in comp:
                    A[c] = 0
                removed += len(comp)
    return removed


def preview(name, w, h, rows, bg, tag):
    out = []
    for y in range(h):
        row = rows[y]
        line = bytearray()
        for x in range(w):
            o = x * 4
            a = row[o + 3]
            r, g, b = row[o], row[o + 1], row[o + 2]
            if a == 0:
                r, g, b = bg
            else:
                r = (r * a + bg[0] * (255 - a)) // 255
                g = (g * a + bg[1] * (255 - a)) // 255
                b = (b * a + bg[2] * (255 - a)) // 255
            line += bytes((r, g, b, 255))
        out.append(bytes(line))
    encode(os.path.join(OUT, "%s_%s" % (tag, name)), w, h, out)


def main():
    dry = "--dry" in sys.argv
    os.makedirs(OUT, exist_ok=True)
    os.makedirs(BACKUP, exist_ok=True)
    for cfg in BATCHES:
        folder, tag = cfg["folder"], cfg["tag"]
        print("==== 批次 %s：%s" % (tag, os.path.relpath(folder, ROOT)))
        names = sorted(n for n in os.listdir(folder)
                       if n.lower().endswith(".png") and os.path.isfile(os.path.join(folder, n)))
        for name in names:
            src = os.path.join(folder, name)
            w, h, rows, dark_bottom = clean(src, cfg)
            pivot = cfg["pivot_row"]
            if pivot is not None and dark_bottom is not None and dark_bottom != pivot:
                print("    注意：脚底行 %d ≠ pivot 行 %d（差 %d px）"
                      % (dark_bottom, pivot, pivot - dark_bottom))
            if dry:
                preview(name, w, h, rows, (32, 32, 40), "fixdark_" + tag)
                preview(name, w, h, rows, (0, 190, 50), "fixgreen_" + tag)
                encode(os.path.join(OUT, "raw_%s_%s" % (tag, name)), w, h, rows)
            else:
                shutil.copy2(src, os.path.join(BACKUP, name))
                encode(src, w, h, rows)
                print("    已覆盖", os.path.relpath(src, ROOT))


if __name__ == "__main__":
    main()
