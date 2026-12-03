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


def tr(fid):
    for c in re.findall(r'component: \{fileID: (\d+)\}', byid[fid][1]):
        if c in byid and byid[c][0] == '4':
            return c
    return None


def father(fid):
    t = tr(fid)
    if not t:
        return '0'
    m = re.search(r'm_Father: \{fileID: (\d+)\}', byid[t][1])
    return m.group(1) if m else '0'


gos = [f for f, (t, b) in byid.items() if t == '1']
print('GO 总数', len(gos))
print('--- BattleMaps / Z* / Presenter ---')
for f in gos:
    n = nm(f)
    if n in ('BattleMaps', 'BattleMapPresenter') or n.startswith('Z'):
        p = father(f)
        print('  %-16s father=%s' % (n, nm(p) if p != '0' and p in byid else 'ROOT'))
print('--- 场景根物体 ---')
roots = [nm(f) for f in gos if father(f) == '0']
print(len(roots), roots)
print('--- BattleMaps 子物体 ---')
for f in gos:
    if nm(f) == 'BattleMaps':
        kids = [c for c in gos if father(c) == f]
        print('  children:', [nm(k) for k in kids])
