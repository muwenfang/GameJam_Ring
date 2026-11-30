# -*- coding: utf-8 -*-
"""盘点 Assets 下资产之间的 GUID 引用关系（只读）。"""
import os
import re
import sys
import json

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
GUID_RE = re.compile(r"guid:\s*([0-9a-f]{32})")


def read_meta_guid(meta_path):
    try:
        with open(meta_path, "r", encoding="utf-8", errors="ignore") as f:
            text = f.read()
    except OSError:
        return None
    m = GUID_RE.search(text)
    return m.group(1) if m else None


def collect_meta_guids(base):
    """返回 {guid: 资产相对路径}"""
    out = {}
    for dirpath, _dirnames, filenames in os.walk(base):
        for name in filenames:
            if not name.endswith(".meta"):
                continue
            meta_path = os.path.join(dirpath, name)
            asset_path = meta_path[: -len(".meta")]
            guid = read_meta_guid(meta_path)
            if guid:
                out[guid] = os.path.relpath(asset_path, ROOT).replace("\\", "/")
    return out


def scan_references(guids):
    """扫描整个 Assets，记录哪些文件引用了这些 GUID。"""
    refs = {g: [] for g in guids}
    exts = (".anim", ".controller", ".overrideController", ".prefab", ".unity",
            ".asset", ".mat", ".spriteatlas", ".playable", ".mask")
    for dirpath, _dirnames, filenames in os.walk(ASSETS):
        for name in filenames:
            if not name.endswith(exts):
                continue
            path = os.path.join(dirpath, name)
            try:
                with open(path, "r", encoding="utf-8", errors="ignore") as f:
                    text = f.read()
            except OSError:
                continue
            found = set(GUID_RE.findall(text))
            for g in found:
                if g in refs:
                    refs[g].append(os.path.relpath(path, ROOT).replace("\\", "/"))
    return refs


def sprite_guids_in_anim(path):
    try:
        with open(path, "r", encoding="utf-8", errors="ignore") as f:
            text = f.read()
    except OSError:
        return []
    return GUID_RE.findall(text)


def main():
    spartan_dir = os.path.join(ASSETS, "Resources", "Spartan")
    anim_dir = os.path.join(ASSETS, "Animations", "Spartan")

    guids = collect_meta_guids(spartan_dir)
    guids.update(collect_meta_guids(anim_dir))
    # 也把 Scripts 里可能引用的资源算进去
    refs = scan_references(guids)

    print("=== 斯巴达素材 GUID 与外部引用 ===")
    for guid, asset in sorted(guids.items(), key=lambda kv: kv[1]):
        if not asset.lower().endswith((".png", ".anim", ".asset")):
            continue
        outside = [r for r in refs[guid] if not r.startswith("Assets/Resources/Spartan/")
                   or r.endswith(".anim")]
        if outside:
            print(f"{asset}\n    guid={guid}\n    <- {outside}")

    print("\n=== Animations/Spartan 下 .anim 引用的 Sprite GUID ===")
    for name in sorted(os.listdir(anim_dir)):
        if not name.endswith(".anim"):
            continue
        path = os.path.join(anim_dir, name)
        sprites = sprite_guids_in_anim(path)
        owners = []
        for g in sprites:
            owners.append(guids.get(g, "???:" + g[:8]))
        print(f"{name}: {len(sprites)} sprite refs")
        for o in sorted(set(owners)):
            print("    ", o)


if __name__ == "__main__":
    main()
