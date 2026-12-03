"""递归测量所有角色序列帧的世界尺寸（脚底到头顶 / PPU）。

只读。用法: python .tools/measure_sizes.py
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(ROOT, ".tools", "elf_ranger"))
import png_io as P  # noqa: E402


def read_meta(png_path):
    meta = png_path + ".meta"
    if not os.path.exists(meta):
        return None, "?"
    txt = open(meta, encoding="utf-8").read()
    m = re.search(r"spritePixelsToUnits:\s*([\d.]+)", txt)
    al = re.search(r"alignment:\s*(\d+)", txt)
    return (float(m.group(1)) if m else None), (al.group(1) if al else "?")


def bbox(png_path):
    w, h, buf = P.decode(png_path)
    x0, y0, x1, y1 = w, h, -1, -1
    cnt = 0
    for y in range(h):
        base = y * w
        for x in range(w):
            if buf[(base + x) * 4 + 3] > 8:
                cnt += 1
                if x < x0:
                    x0 = x
                if x > x1:
                    x1 = x
                if y < y0:
                    y0 = y
                if y > y1:
                    y1 = y
    if x1 < 0:
        return w, h, 0, 0, 0, 0, 0
    return w, h, cnt, x0, y0, x1, y1


def walk_pngs(folder):
    out = []
    for dirpath, _, files in os.walk(folder):
        for f in files:
            if f.endswith(".png"):
                out.append(os.path.join(dirpath, f))
    return sorted(out)


def scan(label, folder):
    if not os.path.isdir(folder):
        print("  [缺失] " + folder)
        return {}
    groups = {}
    for p in walk_pngs(folder):
        name = os.path.basename(p)
        if name.startswith(("Field", "Ego_", "ClockBlade", "PlayerMarker")):
            continue
        key = re.sub(r"_\d+\.png$", "", name)
        groups.setdefault(key, []).append(p)

    stats = {}
    print("=== %s ===" % label)
    for key in sorted(groups):
        best = None
        ppus = set()
        for p in groups[key]:
            ppu, _ = read_meta(p)
            if ppu:
                ppus.add(ppu)
            w, h, cnt, x0, y0, x1, y1 = bbox(p)
            if cnt == 0:
                continue
            hp = y1 - y0 + 1
            rec = dict(hp=hp, wh=hp / ppu if ppu else 0, ppu=ppu, w=w, h=h,
                       feet=y1, x0=x0, x1=x1, cnt=cnt)
            if best is None or hp > best["hp"]:
                best = rec
        if best is None:
            print("  %-26s 全空/无帧" % key)
            continue
        ppu_txt = "/".join("%g" % v for v in ppus) or "?"
        print("  %-26s n=%-3d 画布=%dx%d PPU=%-6s 最高=%3dpx  px/PPU=%.4f 脚底y=%d x=%d..%d" % (
            key, len(groups[key]), best["w"], best["h"], ppu_txt, best["hp"], best["wh"],
            best["feet"], best["x0"], best["x1"]))
        best["group"] = key
        best["n"] = len(groups[key])
        stats[key] = best
    print()
    return stats


TARGETS = [
    ("默认形象", "Assets/Resources/DefaultCharacter", 1.0),
    ("剑客", "Assets/Resources/Swordsman", 0.75),
    ("斯巴达", "Assets/Resources/Spartan", 0.78),
    ("精灵游侠", "Assets/Resources/ElfRanger", 0.70),
    ("蒸汽机械师", "Assets/Resources/SteamMechanic", 1.00),
    ("钟表师", "Assets/Resources/Clockmaker", 1.00),
]

# 用作「站姿身高」基准的组名优先级
STAND_KEYS = ["Idle", "Default_Idle", "Swordsman_Idle", "Spartan_Idle",
              "ElfRanger_Idle", "SteamMechanic_Idle", "Clockmaker_Idle"]


def main():
    all_stats = {}
    for label, rel, vs in TARGETS:
        all_stats[label] = (scan(label, os.path.join(ROOT, rel)), vs)

    print("=" * 108)
    print("站姿基准对比（世界高 = 像素高 / PPU × visualScale）")
    print("=" * 108)
    print("%-14s %-24s %-9s %-9s %-12s %-9s %s" % (
        "角色", "站姿组", "像素高", "px/PPU", "visualScale", "实际世界高", "需要的visualScale"))
    base_wh = None
    rows = []
    for label, rel, vs in TARGETS:
        stats = all_stats[label][0]
        pick = None
        for k in STAND_KEYS:
            if k in stats:
                pick = stats[k]
                break
        if pick is None:
            for k in sorted(stats):
                if "Idle" in k:
                    pick = stats[k]
                    break
        if pick is None:
            print("%-14s 无 Idle 组" % label)
            continue
        rows.append((label, pick["group"], pick["hp"], pick["wh"], vs))
        print("%-14s %-24s %-9d %-9.4f %-12.2f %.4f" % (
            label, pick["group"], pick["hp"], pick["wh"], vs, pick["wh"] * vs))
    print()
    # 以默认形象为基准
    for r in rows:
        if r[0] == "默认形象":
            base_wh = r[3] * r[4]
            break
    if base_wh:
        print("基准（默认形象）实际世界高 = %.4f" % base_wh)
        print()
        print("%-14s %-12s %-12s %s" % ("角色", "当前世界高", "偏差", "达成基准所需 visualScale"))
        for label, grp, hp, wh, vs in rows:
            cur = wh * vs
            need = base_wh / wh if wh else 0
            print("%-14s %-12.4f %-+12.4f %.4f" % (label, cur, cur - base_wh, need))


if __name__ == "__main__":
    main()
