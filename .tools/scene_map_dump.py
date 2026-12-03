# -*- coding: utf-8 -*-
"""完整 dump 六张地图子树：GameObject 激活态 + SpriteRenderer/Collider2D 关键数值 + 贴图名。"""
import io
import os
import re
import glob

P = r"D:\unity\GameJam_Ring\Assets\Scenes\SampleScene.unity"

def decode(raw):
    raw = raw.strip()
    if len(raw) >= 2 and raw[0] == raw[-1] and raw[0] in "\"'":
        raw = raw[1:-1]
    try:
        return raw.encode("utf-8").decode("unicode_escape")
    except Exception:
        return raw

text = io.open(P, encoding="utf-8", errors="replace").read()
objs = []
for d in text.split("--- !u!")[1:]:
    lines = d.splitlines()
    m = re.match(r"(\d+)\s+&(\d+)", lines[0])
    if not m:
        continue
    objs.append((m.group(2), lines[1].strip() if len(lines) > 1 else "", d))

go, tr, comps = {}, {}, {}
for oid, kind, d in objs:
    if kind == "GameObject:":
        name = ""
        for line in d.splitlines():
            if line.startswith("  m_Name:"):
                name = decode(line[len("  m_Name:"):])
                break
        mm = re.search(r"m_IsActive:\s*(\d)", d)
        go[oid] = {"name": name, "act": mm.group(1) if mm else "1"}
    elif kind in ("Transform:", "RectTransform:"):
        g = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", d)
        f = re.search(r"m_Father:\s*\{fileID:\s*(\d+)\}", d)
        lp = re.search(r"m_LocalPosition:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
        tr[oid] = {"go": g.group(1) if g else None, "f": f.group(1) if f else None,
                   "pos": lp.groups() if lp else None}
        if g:
            go[g.group(1)]["tr"] = oid
    elif kind in ("SpriteRenderer:", "BoxCollider2D:"):
        g = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", d)
        if g:
            comps.setdefault(g.group(1), []).append((kind, d))

gmap = {}
for meta in glob.glob("Assets/MapKit/**/*.png.meta", recursive=True):
    s = io.open(meta, encoding="utf-8", errors="replace").read()
    m = re.search(r"^guid:\s*([0-9a-f]+)", s, re.M)
    if m:
        gmap[m.group(1)] = os.path.basename(meta)[:-len(".png.meta")]

def desc(gid):
    out = []
    for kind, d in comps.get(gid, []):
        if kind == "SpriteRenderer:":
            en = re.search(r"m_Enabled:\s*(\d)", d)
            dm = re.search(r"m_DrawMode:\s*(\d)", d)
            sz = re.search(r"m_Size:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
            so = re.search(r"m_SortingOrder:\s*(-?\d+)", d)
            sl = re.search(r"m_SortingLayerID:\s*(-?\d+)", d)
            sg = re.search(r"m_Sprite:\s*\{fileID:\s*(-?\d+),\s*guid:\s*([0-9a-f]+)", d)
            spr = "none"
            if sg and sg.group(2).strip("0"):
                spr = gmap.get(sg.group(2), sg.group(2)[:8])
            out.append("SR en=%s dm=%s size=%s order=%s layer=%s spr=%s" % (
                en.group(1) if en else "?", dm.group(1) if dm else "?",
                "%sx%s" % sz.groups() if sz else "-",
                so.group(1) if so else "?", sl.group(1) if sl else "?", spr))
        elif kind == "BoxCollider2D:":
            en = re.search(r"m_Enabled:\s*(\d)", d)
            sz = re.search(r"m_Size:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
            out.append("Box en=%s size=%s" % (
                en.group(1) if en else "?", "%sx%s" % sz.groups() if sz else "-"))
    return " | ".join(out)

def kids(tid):
    return [o for o, x in tr.items() if x["f"] == tid]

def walk(tid, dep):
    x = tr[tid]
    g = go.get(x["go"], {"name": "?", "act": "?"})
    pos = "%s,%s" % x["pos"] if x["pos"] else "-"
    print("%s%s (act=%s) pos=%s %s" % ("   " * dep, g["name"], g["act"], pos, desc(x["go"])))
    for c in kids(tid):
        walk(c, dep + 1)

roots = [o for o, x in tr.items() if re.match(r"^Z[1-6]", go.get(x["go"], {}).get("name", ""))]
for r in roots:
    walk(r, 0)
    print("-" * 80)
