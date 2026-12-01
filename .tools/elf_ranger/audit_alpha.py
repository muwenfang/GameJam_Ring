# -*- coding: utf-8 -*-
"""扫描 ElfRanger 全部帧：判断是否存在「整张不透明」的坏帧（黑底/白底未抠）。"""
import os
import glob
import png_io

ROOT = r"D:\unity\GameJam_Ring\Assets\Resources"
p = r"D:\unity\GameJam_Ring\.tools\elf_ranger\src\arrow\pflow_01.png"
w, h, buf = png_io.decode(p)
print("SRC corner", [buf[i] for i in range(0, 8)])
alf = buf[3::4]
print("SRC alpha min/max", min(alf), max(alf), "transparent px", sum(1 for a in alf if a == 0))

groups = {}
for f in sorted(glob.glob(os.path.join(ROOT, "**", "*.png"), recursive=True)):
    name = os.path.basename(f)
    if "_" not in name:
        continue
    grp = name.rsplit("_", 1)[0]
    w, h, buf = png_io.decode(f)
    alf = buf[3::4]
    mn, mx = min(alf), max(alf)
    opaque = sum(1 for a in alf if a == 255) / float(len(alf))
    if mn > 200:
        flag = "BAD(opaque)"
    elif opaque > 0.90:
        flag = "MOSTLY-OPAQUE"
    else:
        flag = ""
    groups.setdefault(grp, []).append((name, mn, mx, round(opaque, 3), flag))

for g in sorted(groups):
    bad = [r for r in groups[g] if r[4]]
    print("%-34s n=%-3d bad=%d" % (g, len(groups[g]), len(bad)))
    for r in bad[:4]:
        print("    ", r)
