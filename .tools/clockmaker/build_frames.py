# -*- coding: utf-8 -*-
"""钟表师序列帧重裁。

源素材：C:\\Users\\Muwen\\OneDrive\\Desktop\\钟表师\\钟表师\\*.png|jpg（白底条带）

上一轮的问题：
  1. 跳跃.png / 闪避.png 的格子是 512x512（其余组是 512x1024），按 1024 高裁 → 整帧落在图外，输出 18 张空白。
  2. 平A2段 实际 6 个人，被当 3 帧切，每格 640 宽含两个半身。
  3. 各组按自己的 bbox 对齐，脚底中心在 255 / 302 / 330 三个值上乱跳，换动作会横向瞬移。

本脚本口径：
  - 每格按格宽硬切（原条带相邻帧没有空白列，见 Docs/27）。
  - 先把整格缩放到目标比例（预乘 alpha 双线性），再在缩放后的图上做白底 alpha 与去白边，控制像素量。
  - 缩放比例来自「帧00 站姿高 → 940 px」的实测值，组内固定，不按帧自适应。
  - 输出 640x1024：脚底 y=1023、脚底质心 x=320。

用法：
  python build_frames.py --group Jump
  python build_frames.py --all
"""
import os
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P

SRC_DIR = r"C:\Users\Muwen\OneDrive\Desktop\钟表师\钟表师"
# 行走条带只在工程里（Assets/Art/ArtDesign/行走.png），桌面那份没有。
RUN_SRC = os.path.join(ROOT, "Assets", "Art", "ArtDesign", "行走.png")
OUT_DIR = os.path.join(ROOT, "Assets", "Resources", "Clockmaker")
WORK = os.path.join(ROOT, ".tools", "clockmaker", "work")

CANVAS_W, CANVAS_H = 640, 1024
FEET_Y = 1023          # 脚底所在行（画布底边）
FEET_CX = 320          # 脚底质心目标列 = 画布中心
TARGET_STAND_H = 940   # 站立帧人物像素高，取自旧版 Idle_00（84..1023）

BG_WHITE = 236         # 四边洪水填充的「背景白」阈值（jpg 有噪声，不能取 247）
EDGE_SOFT = 248        # 边界反解的参考白
MAX_W = CANVAS_W - 8   # 允许的最大内容宽度，避免贴边被裁

# scale = TARGET_STAND_H / 帧00 站姿实测高
GROUPS = [
    # name, 源文件, 帧数, 缩放比例, 说明
    dict(name="Jump",     src="跳跃.png",                   n=10, scale=940.0 / 362.0),
    dict(name="Dodge",    src="闪避.png",                   n=8,  scale=940.0 / 362.0),
    dict(name="Attack",   src="平A一段.png",                 n=8,  scale=940.0 / 864.0),
    dict(name="Id",       src="本我技能.png",                 n=8,  scale=940.0 / 908.0),
    dict(name="Attack3",  src="平A3段.png",                  n=8,  scale=940.0 / 866.0),
    dict(name="Attack2",  src="钟表师-平A2段-序列帧.png",       n=6,  scale=940.0 / 610.0),
    dict(name="Superego", src="超我技能.jpg",                n=7,  scale=940.0 / 1174.0),
    dict(name="Run",      src=RUN_SRC,                     n=4,  scale=940.0 / 483.0, absolute=True),
]

# 组内单帧最大内容宽（实测，用于压住缩放比防止溢出画布）
GROUP_MAX_W = {
    "Jump": 176, "Dodge": 203, "Attack": 503, "Id": 452,
    "Attack3": 600, "Attack2": 203, "Superego": 452, "Run": 263,
}


def scale_bilinear(w, h, buf, factor):
    """预乘 alpha 的双线性缩放。白底稿必须先转 alpha 再进来，否则边缘会渗白。"""
    nw = max(1, int(round(w * factor)))
    nh = max(1, int(round(h * factor)))
    if nw == w and nh == h:
        return w, h, bytearray(buf)
    out = bytearray(nw * nh * 4)
    xmap = []
    for x in range(nw):
        sx = (x + 0.5) / factor - 0.5
        if sx < 0:
            sx = 0.0
        x0 = int(sx)
        if x0 >= w - 1:
            x0 = w - 1
            fx = 0.0
        else:
            fx = sx - x0
        xmap.append((x0, x0 + 1 if x0 + 1 < w else x0, fx))
    for y in range(nh):
        sy = (y + 0.5) / factor - 0.5
        if sy < 0:
            sy = 0.0
        y0 = int(sy)
        if y0 >= h - 1:
            y0 = h - 1
            fy = 0.0
        else:
            fy = sy - y0
        y1 = y0 + 1 if y0 + 1 < h else y0
        r0 = y0 * w
        r1 = y1 * w
        o = y * nw * 4
        for x in range(nw):
            a0, a1, fx = xmap[x]
            i00 = (r0 + a0) * 4
            i01 = (r0 + a1) * 4
            i10 = (r1 + a0) * 4
            i11 = (r1 + a1) * 4
            w00 = (1 - fx) * (1 - fy)
            w01 = fx * (1 - fy)
            w10 = (1 - fx) * fy
            w11 = fx * fy
            # 预乘：alpha 加权后插值颜色，再除以插值后的 alpha
            aa = (buf[i00 + 3] * w00 + buf[i01 + 3] * w01
                  + buf[i10 + 3] * w10 + buf[i11 + 3] * w11)
            if aa <= 0.5:
                continue
            for c in range(3):
                v = (buf[i00 + c] * buf[i00 + 3] * w00
                     + buf[i01 + c] * buf[i01 + 3] * w01
                     + buf[i10 + c] * buf[i10 + 3] * w10
                     + buf[i11 + c] * buf[i11 + 3] * w11)
                out[o + c] = max(0, min(255, int(v / aa + 0.5)))
            out[o + 3] = max(0, min(255, int(aa + 0.5)))
            o += 4
    return nw, nh, out


def white_to_alpha(w, h, buf):
    """四边洪水填充近白背景 → alpha；边界像素做软 alpha + 颜色反解去白边。"""
    n = w * h
    near = bytearray(n)
    for i in range(n):
        p = i * 4
        if buf[p] >= BG_WHITE and buf[p + 1] >= BG_WHITE and buf[p + 2] >= BG_WHITE:
            near[i] = 1

    bg = bytearray(n)
    stack = []
    for x in range(w):
        for y in (0, h - 1):
            i = y * w + x
            if near[i] and not bg[i]:
                bg[i] = 1
                stack.append(i)
    for y in range(h):
        for x in (0, w - 1):
            i = y * w + x
            if near[i] and not bg[i]:
                bg[i] = 1
                stack.append(i)
    while stack:
        i = stack.pop()
        y, x = divmod(i, w)
        if x > 0:
            j = i - 1
            if near[j] and not bg[j]:
                bg[j] = 1
                stack.append(j)
        if x + 1 < w:
            j = i + 1
            if near[j] and not bg[j]:
                bg[j] = 1
                stack.append(j)
        if y > 0:
            j = i - w
            if near[j] and not bg[j]:
                bg[j] = 1
                stack.append(j)
        if y + 1 < h:
            j = i + w
            if near[j] and not bg[j]:
                bg[j] = 1
                stack.append(j)

    for i in range(n):
        p = i * 4
        if bg[i]:
            buf[p] = buf[p + 1] = buf[p + 2] = buf[p + 3] = 0
            continue
        m = min(buf[p], buf[p + 1], buf[p + 2])
        buf[p + 3] = 255
        y, x = divmod(i, w)
        touch = ((x > 0 and bg[i - 1]) or (x + 1 < w and bg[i + 1])
                 or (y > 0 and bg[i - w]) or (y + 1 < h and bg[i + w]))
        if not touch:
            continue
        a = (EDGE_SOFT - m) * 255 // 26
        if a <= 0:
            buf[p] = buf[p + 1] = buf[p + 2] = buf[p + 3] = 0
        elif a < 250:
            inv = 255 - a
            for c in range(3):
                buf[p + c] = max(0, min(255, (buf[p + c] * 255 - inv * 255) // a))
            buf[p + 3] = a
    return w, h, buf


def measure(w, h, buf):
    """返回 (bbox, 脚底质心 x)。脚底质心取底部 8% 高度内不透明像素的 x 均值。"""
    x0, y0, x1, y1 = w, h, -1, -1
    for y in range(h):
        base = y * w
        row = base * 4
        for x in range(w):
            if buf[row + x * 4 + 3] > 8:
                if x < x0:
                    x0 = x
                if x > x1:
                    x1 = x
                if y < y0:
                    y0 = y
                if y > y1:
                    y1 = y
    if x1 < 0:
        return None, None
    band = max(6, (y1 - y0 + 1) // 12)
    sy = 0
    cnt = 0
    for y in range(max(y0, y1 - band + 1), y1 + 1):
        base = y * w
        for x in range(w):
            if buf[(base + x) * 4 + 3] > 8:
                sy += x
                cnt += 1
    return (x0, y0, x1, y1), (sy / cnt if cnt else (x0 + x1) * 0.5)


def build_group(g):
    name, src, n, factor = g["name"], g["src"], g["n"], g["scale"]
    path = os.path.join(SRC_DIR, src) if not g.get("absolute") else src
    if not os.path.exists(path):
        print("  [跳过] 源文件不存在: " + path)
        return
    t0 = time.time()
    w, h, buf = P.decode(path)
    cw = w // n
    if cw * n != w:
        print("  [警告] %s 宽度 %d 不能被 %d 整除，末格多 %d px" % (src, w, n, w - cw * n))

    # 宽度防溢出：按组内最大内容宽压一次，之后组内固定
    mx = GROUP_MAX_W.get(name, 0)
    if mx:
        limit = MAX_W / float(mx)
        if factor > limit:
            print("  宽度限幅 %.4f → %.4f（%d px 内容）" % (factor, limit, mx))
            factor = limit

    tiles = []
    for i in range(n):
        x0 = i * cw
        t = bytearray(cw * h * 4)
        for y in range(h):
            s = (y * w + x0) * 4
            t[y * cw * 4:(y * cw + cw) * 4] = buf[s:s + cw * 4]
        if len(t) != cw * h * 4:
            print("  [错误] 帧 %02d 切片长度异常" % i)
            return
        tiles.append((cw, h, t))
    del buf

    outs = []
    for i, (tw, th, tb) in enumerate(tiles):
        tw, th, tb = white_to_alpha(tw, th, tb)
        sw = int(round(tw * factor))
        sh = int(round(th * factor))
        tw2, th2, tb = scale_bilinear(tw, th, tb, factor)
        bbox, feet_cx = measure(tw2, th2, tb)
        if bbox is None:
            print("  帧%02d 缩放后为空（源格 %dx%d）" % (i, sw, sh))
            continue
        outs.append((i, tw2, th2, tb, bbox, feet_cx))
    tiles = None

    made = 0
    for i, tw, th, tb, bbox, feet_cx in outs:
        bx0, by0, bx1, by1 = bbox
        ox = int(round(FEET_CX - feet_cx))
        oy = FEET_Y - by1
        # 横向兜底：整体挪进画布，宁可贴边也不裁人物
        if bx0 + ox < 0:
            ox -= bx0 + ox
        if bx1 + ox > CANVAS_W - 1:
            ox -= (bx1 + ox) - (CANVAS_W - 1)
        canvas = P.new_canvas(CANVAS_W, CANVAS_H, (0, 0, 0, 0))
        P.blit(CANVAS_W, CANVAS_H, canvas, tw, th, tb, ox, oy)
        dst = os.path.join(OUT_DIR, "Clockmaker_%s_%02d.png" % (name, i))
        P.encode(dst, CANVAS_W, CANVAS_H, canvas)
        made += 1
        print("  %-14s 内容%3dx%3d 脚底cx=%5.1f→%d 偏移(%4d,%4d)"
              % ("%s_%02d" % (name, i), bx1 - bx0 + 1, by1 - by0 + 1, feet_cx, FEET_CX, ox, oy))

    # 组内帧数变化时清掉多余旧帧
    stale = n
    while True:
        p = os.path.join(OUT_DIR, "Clockmaker_%s_%02d.png" % (name, stale))
        if not os.path.exists(p):
            break
        os.remove(p)
        meta = p + ".meta"
        if os.path.exists(meta):
            os.remove(meta)
        print("  删除多余帧 %s_%02d" % (name, stale))
        stale += 1

    print("[%s] %d/%d 帧，缩放 %.4f，耗时 %.1fs" % (name, made, n, factor, time.time() - t0))


def main():
    args = sys.argv[1:]
    only = None
    if "--group" in args:
        only = args[args.index("--group") + 1]
    os.makedirs(WORK, exist_ok=True)
    os.makedirs(OUT_DIR, exist_ok=True)
    for g in GROUPS:
        if only and g["name"] != only:
            continue
        build_group(g)


if __name__ == "__main__":
    main()
