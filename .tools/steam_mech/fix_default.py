# -*- coding: utf-8 -*-
"""默认人物（Assets/Resources/DefaultCharacter）补一道背景清理。

这批素材本身是直通 alpha 的 512x512，但个别帧（Jump_00）左下角残留了一块
不透明的纯白底。处理方式只在「与画布四边连通的纯白」上做，角色内部的白色
（匕首刃、高光）不会被误伤。
"""
import os
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402

DST = os.path.join(ROOT, "Assets", "Resources", "DefaultCharacter")
WHITE = 247


def clean(w, h, buf):
    bg = bytearray(w * h)
    stack = []

    def white(idx):
        i = idx * 4
        return buf[i] >= WHITE and buf[i + 1] >= WHITE and buf[i + 2] >= WHITE

    def push(x, y):
        idx = y * w + x
        if not bg[idx] and white(idx):
            bg[idx] = 1
            stack.append(idx)

    for x in range(w):
        push(x, 0)
        push(x, h - 1)
    for y in range(h):
        push(0, y)
        push(w - 1, y)

    removed = 0
    while stack:
        idx = stack.pop()
        y, x = divmod(idx, w)
        buf[idx * 4 + 3] = 0
        removed += 1
        if x > 0:
            push(x - 1, y)
        if x + 1 < w:
            push(x + 1, y)
        if y > 0:
            push(x, y - 1)
        if y + 1 < h:
            push(x, y + 1)

    # 被身体围住的「白色空洞」（Jump_00 两腿之间那块）不与画布边连通，上面冲不掉。
    # 面积阈值 2000：匕首白刃最大 644 px，不会被误删。
    seen = bytearray(w * h)
    for y in range(h):
        for x in range(w):
            idx = y * w + x
            if seen[idx]:
                continue
            i = idx * 4
            if buf[i + 3] <= 200 or buf[i] < WHITE or buf[i + 1] < WHITE or buf[i + 2] < WHITE:
                continue
            comp = [idx]
            seen[idx] = 1
            k = 0
            while k < len(comp):
                cur = comp[k]
                k += 1
                cy, cx = divmod(cur, w)
                for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    nx, ny = cx + dx, cy + dy
                    if 0 <= nx < w and 0 <= ny < h:
                        ni = ny * w + nx
                        j = ni * 4
                        if not seen[ni] and buf[j + 3] > 200 and buf[j] >= WHITE \
                                and buf[j + 1] >= WHITE and buf[j + 2] >= WHITE:
                            seen[ni] = 1
                            comp.append(ni)
            if len(comp) > 2000:
                for cur in comp:
                    buf[cur * 4 + 3] = 0
                removed += len(comp)

    # 上面挖掉的那块会在边缘留一圈半透明的白边（抗锯齿的壳）。
    # 做法：从画布四边找出「连通的透明区」，剩下的透明像素就是被围住的空洞，
    # 把空洞向外扩 2 圈、只清那里面的**近白**像素 —— 黑色剪影的腿不会被啃。
    outer = bytearray(w * h)
    stack = []
    for x in range(w):
        for y in (0, h - 1):
            idx = y * w + x
            if not outer[idx] and buf[idx * 4 + 3] == 0:
                outer[idx] = 1
                stack.append(idx)
    for y in range(h):
        for x in (0, w - 1):
            idx = y * w + x
            if not outer[idx] and buf[idx * 4 + 3] == 0:
                outer[idx] = 1
                stack.append(idx)
    while stack:
        idx = stack.pop()
        y, x = divmod(idx, w)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nx, ny = x + dx, y + dy
            if 0 <= nx < w and 0 <= ny < h:
                ni = ny * w + nx
                if not outer[ni] and buf[ni * 4 + 3] == 0:
                    outer[ni] = 1
                    stack.append(ni)

    holes = [idx for idx in range(w * h) if buf[idx * 4 + 3] == 0 and not outer[idx]]
    if holes:
        ring = set(holes)
        for _ in range(2):
            grown = set(ring)
            for idx in ring:
                y, x = divmod(idx, w)
                for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    nx, ny = x + dx, y + dy
                    if 0 <= nx < w and 0 <= ny < h:
                        grown.add(ny * w + nx)
            ring = grown
        for idx in ring:
            i = idx * 4
            if buf[i + 3] > 0 and min(buf[i], buf[i + 1], buf[i + 2]) >= 150:
                buf[i + 3] = 0
                removed += 1
    return removed


def main():
    total = 0
    for base, _dirs, files in os.walk(DST):
        for f in sorted(files):
            if not f.lower().endswith(".png"):
                continue
            path = os.path.join(base, f)
            w, h, buf = P.decode(path)
            removed = clean(w, h, buf)
            if removed:
                P.encode(path, w, h, buf)
                print("%-46s 去掉背景白 %d px" % (f, removed))
                total += 1
    print("处理 %d 帧" % total)


if __name__ == "__main__":
    main()
