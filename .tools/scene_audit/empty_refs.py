# -*- coding: utf-8 -*-
"""扫描场景里 MonoBehaviour 的空引用槽位（{fileID: 0}）与关键字段，输出「挂了组件但没接线」。
用法: python .tools/scene_audit/empty_refs.py [scene.unity]
"""
import io, os, re, sys, glob

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def build_guid_map():
    out = {}
    for meta in glob.glob(os.path.join(ROOT, "Assets", "**", "*.cs.meta"), recursive=True):
        cs = meta[:-5]
        try:
            g = re.search(r"guid:\s*([0-9a-f]{32})", io.open(meta, encoding="utf-8", errors="ignore").read())
            src = io.open(cs, encoding="utf-8", errors="ignore").read()
        except OSError:
            continue
        if not g:
            continue
        cls = re.search(r"class\s+(\w+)", src)
        out[g.group(1)] = cls.group(1) if cls else os.path.basename(cs)
    return out


def main():
    scene = sys.argv[1] if len(sys.argv) > 1 else "Assets/Scenes/SampleScene.unity"
    if not os.path.isabs(scene):
        scene = os.path.join(ROOT, scene)
    guids = build_guid_map()
    text = io.open(scene, encoding="utf-8", errors="ignore").read()
    parts = re.split(r"^--- !u!(\d+) &(\d+).*$", text, flags=re.M)
    objs = {}
    for i in range(1, len(parts), 3):
        objs[parts[i + 1]] = (parts[i], parts[i + 2])

    def go_name(oid, depth=0):
        if depth > 4 or oid not in objs:
            return "?"
        cid, body = objs[oid]
        if cid == "1":
            m = re.search(r"m_Name: (.*)", body)
            raw = (m.group(1).strip() if m else "")
            if len(raw) >= 2 and raw[0] == raw[-1] and raw[0] in "\"'":
                raw = raw[1:-1]
            try:
                return raw.encode("utf-8").decode("unicode_escape")
            except Exception:
                return raw
        m = re.search(r"m_GameObject: \{fileID: (\d+)", body)
        return go_name(m.group(1), depth + 1) if m else "?"

    print("=== 空引用槽位（{fileID: 0}）===")
    for oid, (cid, body) in objs.items():
        if cid != "114":
            continue
        g = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})", body)
        if not g or g.group(1) not in guids:
            continue
        cls = guids[g.group(1)]
        go = re.search(r"m_GameObject: \{fileID: (\d+)", body)
        name = go_name(go.group(1)) if go else "?"
        empty = re.findall(r"^  (\w+): \{fileID: 0\}", body, flags=re.M)
        if empty:
            print("%-32s @ %-24s 空: %s" % (cls, name, ", ".join(empty)))


if __name__ == "__main__":
    main()
