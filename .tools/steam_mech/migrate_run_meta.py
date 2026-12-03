"""把 Run 的 .meta 迁移到根目录并修正导入参数（保留 GUID，引用不断）。

原 .meta：spriteMode: 2（Multiple，会被 Unity 当成图集）+ spritePixelsToUnits: 100
新 .meta：spriteMode: 1（Single）+ spritePixelsToUnits: 310，与其它组一致。
"""
import os
import shutil

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC = os.path.join(ROOT, "Assets", "Resources", "SteamMechanic", "Run")
DST = os.path.join(ROOT, "Assets", "Resources", "SteamMechanic")

for i in range(6):
    name = "SteamMechanic_Run_%02d.png.meta" % i
    src = os.path.join(SRC, name)
    dst = os.path.join(DST, name)
    if not os.path.exists(src):
        raise SystemExit("缺 meta: " + src)

    lines = open(src, encoding="utf-8").read().splitlines(keepends=True)
    out = []
    for line in lines:
        stripped = line.strip()
        if stripped.startswith("spriteMode:"):
            out.append("  spriteMode: 1\n")
        elif stripped.startswith("spritePixelsToUnits:"):
            out.append("  spritePixelsToUnits: 310\n")
        else:
            out.append(line)
    open(dst, "w", encoding="utf-8", newline="\n").write("".join(out))
    print("写入 " + os.path.relpath(dst, ROOT))

# 原始子目录移走（已备份到 .tools/steam_mech/run_src_backup）
backup = os.path.join(ROOT, ".tools", "steam_mech", "run_src_backup")
if os.path.isdir(SRC):
    shutil.rmtree(SRC)
    print("删除 " + os.path.relpath(SRC, ROOT) + "（原始文件已备份到 .tools/steam_mech/run_src_backup）")
folder_meta = SRC + ".meta"
if os.path.exists(folder_meta):
    os.remove(folder_meta)
    print("删除 Run.meta")
