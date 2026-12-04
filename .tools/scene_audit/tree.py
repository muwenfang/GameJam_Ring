# -*- coding: utf-8 -*-
"""输出 Unity 场景的 GameObject 层级树（含激活状态与挂载的脚本名）。
用法: python .tools/scene_audit/tree.py [scene.unity] [--all]
"""
import io, os, re, sys, glob

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def dec(raw):
    raw = raw.strip()
    if len(raw) >= 2 and raw[0] == raw[-1] and raw[0] in "\"'":
        raw = raw[1:-1]
    try:
        return raw.encode("utf-8").decode("unicode_escape")
    except Exception:
        return raw


def main():
    scene = sys.argv[1] if len(sys.argv) > 1 else "Assets/Scenes/SampleScene.unity"
    if not os.path.isabs(scene):
        scene = os.path.join(ROOT, scene)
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

    text = io.open(scene, encoding="utf-8", errors="ignore").read()
    parts = re.split(r"^--- !u!(\d+) &(\d+).*$", text, flags=re.M)
    objs = {}
    for i in range(1, len(parts), 3):
        objs[parts[i + 1]] = (parts[i], parts[i + 2])

    gos, trs, scripts = {}, {}, {}
    for oid, (cid, body) in objs.items():
        if cid == "1":
            n = re.search(r"^  m_Name: (.*)$", body, flags=re.M)
            a = re.search(r"m_IsActive: (\d)", body)
            gos[oid] = (dec(n.group(1)) if n else "?", a.group(1) == "1" if a else True)
        elif cid in ("4", "224"):
            go = re.search(r"m_GameObject: \{fileID: (\d+)", body)
            fa = re.search(r"m_Father: \{fileID: (\d+)", body)
            if go and fa:
                trs[go.group(1)] = fa.group(1)
        elif cid == "114":
            s = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})", body)
            go = re.search(r"m_GameObject: \{fileID: (\d+)", body)
            if s and go:
                scripts.setdefault(go.group(1), []).append(guids.get(s.group(1), "?"))

    # Transform id -> 所属 GameObject id（m_Father 指向父 Transform 的 fileID）
    tr2go = {}
    for oid, (cid, body) in objs.items():
        if cid in ("4", "224"):
            g = re.search(r"m_GameObject: \{fileID: (\d+)", body)
            if g:
                tr2go[oid] = g.group(1)

    children = {}
    roots = []
    for go, father in trs.items():
        parent_go = tr2go.get(father)
        if parent_go in gos:
            children.setdefault(parent_go, []).append(go)
        else:
            roots.append(go)

    def walk(go, depth):
        name, active = gos.get(go, ("?", True))
        tag = "" if active else "  [x]"
        sc = ("   {" + ",".join(scripts[go]) + "}") if go in scripts else ""
        print("  " * depth + "- " + name + tag + sc)
        for c in children.get(go, []):
            walk(c, depth + 1)

    for r in roots:
        walk(r, 0)


if __name__ == "__main__":
    main()
