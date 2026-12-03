import re

s = open('Assets/Scenes/SampleScene.unity', encoding='utf-8', errors='ignore').read()
blocks = re.split(r'(?=^--- !u!)', s, flags=re.M)
byid = {}
for b in blocks:
    m = re.match(r'--- !u!(\d+) &(\d+)', b)
    if m:
        byid[m.group(2)] = (m.group(1), b)


def nm(fid):
    m = re.search(r'm_Name:\s*(.+)', byid[fid][1])
    if not m:
        return '?'
    v = m.group(1).strip().strip('"')
    if '\\u' in v:
        try:
            v = v.encode('latin-1', 'backslashreplace').decode('unicode_escape')
        except Exception:
            pass
    return v


def go_transform(go):
    for c in re.findall(r'component: \{fileID: (\d+)\}', byid[go][1]):
        if c in byid and byid[c][0] == '4':
            return c
    return None


def go_of_transform(tid):
    if tid not in byid:
        return None
    m = re.search(r'm_GameObject: \{fileID: (\d+)\}', byid[tid][1])
    return m.group(1) if m else None


def parent_go(go):
    t = go_transform(go)
    if not t:
        return None
    m = re.search(r'm_Father: \{fileID: (\d+)\}', byid[t][1])
    if not m or m.group(1) == '0':
        return None
    return go_of_transform(m.group(1))


gos = [f for f, (t, b) in byid.items() if t == '1']
print('GO 总数', len(gos))
for f in gos:
    n = nm(f)
    if n in ('BattleMaps', 'BattleMapPresenter') or n.startswith('Z'):
        p = parent_go(f)
        print('  %-16s parent=%s' % (n, nm(p) if p else 'ROOT'))

print('--- BattleMaps 子物体 ---')
for f in gos:
    if nm(f) == 'BattleMaps':
        kids = [c for c in gos if parent_go(c) == f]
        print('  children:', [(nm(k), nm(k)) for k in kids])
        t = go_transform(f)
        print('  active=', re.search(r'm_IsActive: (\d)', byid[f][1]).group(1),
              'scale=', re.search(r'm_LocalScale: \{(.+?)\}', byid[t][1]).group(1))

print('--- 每个 Z 根的子物体与组件 ---')
for f in gos:
    n = nm(f)
    if not n.startswith('Z'):
        continue
    kids = [c for c in gos if parent_go(c) == f]
    t = go_transform(f)
    sc = re.search(r'm_LocalScale: \{(.+?)\}', byid[t][1]).group(1)
    po = re.search(r'm_LocalPosition: \{(.+?)\}', byid[t][1]).group(1)
    comps = []
    for c in re.findall(r'component: \{fileID: (\d+)\}', byid[f][1]):
        if c in byid:
            comps.append(byid[c][0])
    print('  %-14s kids=%s' % (n, [nm(k) for k in kids]))
    print('       scale=%s pos=%s compTypes=%s' % (sc.replace(' ', ''), po.replace(' ', ''), comps))
