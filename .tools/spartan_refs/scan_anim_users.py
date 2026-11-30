# -*- coding: utf-8 -*-
"""列出指定目录下 .anim / .png 的 GUID 在整个 Assets 里的外部引用（排除自引用与 meta）。"""
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
GUID_RE = re.compile(r"guid:\s*([0-9a-f]{32})")

TARGET_DIRS = [
    os.path.join(ASSETS, "Animations", "Spartan"),
    os.path.join(ASSETS, "Resources", "Spartan"),
]


def read_guid(meta_path):
    with open(meta_path, "r", encoding="utf-8", errors="ignore") as f:
        m = GUID_RE.search(f.read())
    return m.group(1) if m else None


def main():
    targets = {}
    for base in TARGET_DIRS:
        for dirpath, _d, files in os.walk(base):
            for name in files:
                if not name.endswith(".meta"):
                    continue
                asset = os.path.join(dirpath, name[:-5])
                if not asset.lower().endswith((".anim", ".png")):
                    continue
                g = read_guid(os.path.join(dirpath, name))
                if g:
                    targets[g] = os.path.relpath(asset, ROOT).replace("\\", "/")

    exts = (".anim", ".controller", ".overrideController", ".prefab", ".unity",
            ".asset", ".mat", ".playable", ".mask", ".cs")
    refs = {g: [] for g in targets}
    for dirpath, _d, files in os.walk(ASSETS):
        for name in files:
            if not name.endswith(exts):
                continue
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, ROOT).replace("\\", "/")
            try:
                with open(path, "r", encoding="utf-8", errors="ignore") as f:
                    text = f.read()
            except OSError:
                continue
            for g in set(GUID_RE.findall(text)):
                if g in refs:
                    refs[g].append(rel)

    print("=== 引用旧/新斯巴达资产的**非 .anim 自引用**文件 ===")
    for g, asset in sorted(targets.items(), key=lambda kv: kv[1]):
        external = [r for r in refs[g]
                    if not r.endswith(".anim")
                    and r != asset]
        if external:
            print(f"{asset}\n    {external}")

    print("\n=== .anim 资产被谁引用（含场景/prefab）===")
    for g, asset in sorted(targets.items(), key=lambda kv: kv[1]):
        if not asset.endswith(".anim"):
            continue
        users = [r for r in refs[g] if r != asset]
        print(f"{asset}: {users if users else '（无外部引用）'}")


if __name__ == "__main__":
    main()
