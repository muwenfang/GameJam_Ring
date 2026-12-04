# -*- coding: utf-8 -*-
"""打印指定类名在场景里的序列化字段原文。
用法: python .tools/scene_audit/fields.py SampleScene.unity ClassA ClassB ...
"""
import io, os, re, sys, glob

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def main():
    scene = sys.argv[1]
    if not os.path.isabs(scene):
        scene = os.path.join(ROOT, scene)
    want = set(sys.argv[2:])
    guids = {}
    for meta in glob.glob(os.path.join(ROOT, "Assets", "**", "*.cs.meta"), recursive=True):
        try:
            g = re.search(r"guid:\s*([0-9a-f]{32})", io.open(meta, encoding="utf-8", errors="ignore").read())
            src = io.open(meta[:-5], encoding="utf-8", errors="ignore").read()
        except OSError:
            continue
        if g:
            c = re.search(r"class\s+(\w+)", src)
            guids[g.group(1)] = c.group(1) if c else "?"
    text = io.open(scene, encoding="utf-8", errors="replace").read()
    parts = re.split(r"^--- !u!(\d+) &(\d+).*$", text, flags=re.M)
    for i in range(1, len(parts), 3):
        cid, body = parts[i], parts[i + 2]
        if cid != "114":
            continue
        m = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})", body)
        if not m:
            continue
        cls = guids.get(m.group(1))
        if want and cls not in want:
            continue
        print("=" * 24, cls)
        print(body.split("m_EditorClassIdentifier:")[-1].strip())


if __name__ == "__main__":
    main()
