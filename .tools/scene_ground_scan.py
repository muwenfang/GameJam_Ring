# -*- coding: utf-8 -*-
"""扫描 SampleScene：地图根节点层级 + SpriteRenderer/Collider2D 关键数值。"""
import io
import re

PATH = r"D:\unity\GameJam_Ring\Assets\Scenes\SampleScene.unity"


def decode_name(raw):
    raw = raw.strip()
    if len(raw) >= 2 and raw[0] == raw[-1] and raw[0] in "\"'":
        raw = raw[1:-1]
    try:
        return raw.encode("utf-8").decode("unicode_escape")
    except Exception:
        return raw


text = io.open(PATH, "r", encoding="utf-8", errors="replace").read()
chunks = text.split("--- !u!")
objs = []  # (classid, fileid, kind, body)
for d in chunks[1:]:
    lines = d.splitlines()
    m = re.match(r"(\d+)\s+&(\d+)", lines[0])
    if not m:
        continue
    kind = lines[1].strip() if len(lines) > 1 else ""
    objs.append((m.group(1), m.group(2), kind, d))

go = {}
for cid, oid, kind, d in objs:
    if kind != "GameObject:":
        continue
    name = ""
    for line in d.splitlines():
        if line.startswith("  m_Name:"):
            name = decode_name(line[len("  m_Name:"):])
            break
    mm = re.search(r"m_IsActive:\s*(\d)", d)
    comps = re.findall(r"component:\s*\{fileID:\s*(\d+)\}", d)
    go[oid] = {"name": name, "active": mm.group(1) if mm else "1", "comps": comps, "tid": None}

tr = {}
for cid, oid, kind, d in objs:
    if kind != "Transform:":
        continue
    g = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", d)
    f = re.search(r"m_Father:\s*\{fileID:\s*(\d+)\}", d)
    lp = re.search(r"m_LocalPosition:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
    ls = re.search(r"m_LocalScale:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
    tr[oid] = {"go": g.group(1) if g else None, "father": f.group(1) if f else None,
               "pos": lp.groups() if lp else None, "scale": ls.groups() if ls else None}
    if g and g.group(1) in go:
        go[g.group(1)]["tid"] = oid

comps_of = {}
for cid, oid, kind, d in objs:
    g = re.search(r"m_GameObject:\s*\{fileID:\s*(\d+)\}", d)
    if g and kind in ("SpriteRenderer:", "BoxCollider2D:", "MonoBehaviour:"):
        comps_of.setdefault(g.group(1), []).append((kind, d))


def describe(go_id):
    out = []
    for kind, d in comps_of.get(go_id, []):
        if kind == "SpriteRenderer:":
            en = re.search(r"m_Enabled:\s*(\d)", d)
            dm = re.search(r"m_DrawMode:\s*(\d)", d)
            sz = re.search(r"m_Size:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
            sp = re.search(r"m_Sprite:\s*\{fileID:\s*(-?\d+)", d)
            out.append("SR[en=%s dm=%s sz=%s spr=%s]" % (
                en.group(1) if en else "-", dm.group(1) if dm else "-",
                "%sx%s" % sz.groups() if sz else "-", sp.group(1) if sp else "-"))
        elif kind == "BoxCollider2D:":
            en = re.search(r"m_Enabled:\s*(\d)", d)
            sz = re.search(r"m_Size:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
            of = re.search(r"m_Offset:\s*\{x:\s*([-\d.eE]+),\s*y:\s*([-\d.eE]+)", d)
            out.append("Box[en=%s sz=%s off=%s]" % (
                en.group(1) if en else "-", "%sx%s" % sz.groups() if sz else "-",
                "%s,%s" % of.groups() if of else "-"))
        elif kind == "MonoBehaviour:":
            sm = re.search(r"m_Script:\s*\{fileID:\s*(-?\d+),\s*guid:\s*([0-9a-f]+)", d)
            if sm:
                out.append("MB[%s]" % sm.group(2)[:6])
    return (" " + " ".join(out)) if out else ""


def children(tid):
    return [o for o, t in tr.items() if t["father"] == tid]


def walk(tid, depth, maxdepth):
    t = tr.get(tid)
    if not t:
        return
    g = go.get(t["go"], {"name": "?", "active": "?"})
    print("%s%s act=%s pos=%s scale=%s%s" % (
        "  " * depth, g["name"], g["active"],
        "%s,%s" % t["pos"] if t["pos"] else "-",
        "%s,%s" % t["scale"] if t["scale"] else "-",
        describe(t["go"])))
    if depth < maxdepth:
        for c in children(tid):
            walk(c, depth + 1, maxdepth)


roots = [oid for oid, t in tr.items()
         if re.match(r"^Z[1-6]", go.get(t["go"], {}).get("name", ""))]
print("=== map roots: %d, total GameObjects: %d ===" % (len(roots), len(go)))
for r in roots:
    walk(r, 0, 2)
    print("-" * 70)

# 其它含 Ground / BattleGround 的物体
print("=== others with Ground in name ===")
for oid, t in tr.items():
    n = go.get(t["go"], {}).get("name", "")
    if "Ground" in n and not re.match(r"^Z[1-6]", n):
        walk(oid, 0, 1)
