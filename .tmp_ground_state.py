import re, glob, sys

scene = 'Assets/Scenes/SampleScene.unity'
s = open(scene, encoding='utf-8', errors='ignore').read()

# sprite guid -> file name
spr = {}
for p in glob.glob('Assets/MapKit/Maps/**/*.png.meta', recursive=True) + glob.glob('Assets/MapKit/Maps/**/*.jpg.meta', recursive=True):
    t = open(p, encoding='utf-8', errors='ignore').read()
    m = re.search(r'guid:\s*([0-9a-f]+)', t)
    if m:
        spr[m.group(1)] = p[:-5].split('/')[-1]

blocks = re.split(r'(?=^--- !u!)', s, flags=re.M)
byid = {}
for b in blocks:
    m = re.match(r'--- !u!(\d+) &(\d+)', b)
    if m:
        byid[m.group(2)] = (m.group(1), b)


def name_of(fid):
    if fid not in byid:
        return '?'
    m = re.search(r'^\s*m_Name:\s*(.+)$', byid[fid][1], re.M)
    if not m:
        return '?'
    v = m.group(1).strip().strip('"')
    if '\\u' in v:
        try:
            v = v.encode('latin-1', 'backslashreplace').decode('unicode_escape')
        except Exception:
            pass
    return v


def transform_of(go):
    for c in re.findall(r'component: \{fileID: (\d+)\}', byid[go][1]):
        if c in byid and byid[c][0] == '4':
            return c
    return None


def father_of(go):
    t = transform_of(go)
    if not t:
        return '0'
    m = re.search(r'm_Father: \{fileID: (\d+)\}', byid[t][1])
    return m.group(1) if m else '0'


gos = [fid for fid, (t, b) in byid.items() if t == '1']
parent_of = {fid: father_of(fid) for fid in gos}


def root_of(fid):
    seen = set()
    while fid in parent_of and parent_of[fid] != '0' and fid not in seen:
        seen.add(fid)
        fid = parent_of[fid]
    return fid


print('%-12s %-14s %-8s %-6s %-9s %-26s %-8s %s' % ('地图根', '对象', '渲染', 'draw', 'size', '贴图', 'order', 'localScale / posY / collider'))
rows = []
for fid in gos:
    n = name_of(fid)
    if not n.startswith('Ground_'):
        continue
    r = name_of(root_of(fid))
    ren = None
    box = None
    tr = None
    for c in re.findall(r'component: \{fileID: (\d+)\}', byid[fid][1]):
        if c not in byid:
            continue
        ct, cb = byid[c]
        if ct == '212':
            ren = cb
        elif ct in ('61', '60', '62'):
            box = (ct, cb)
        elif ct == '4':
            tr = cb
    enabled = re.search(r'm_Enabled:\s*(\d)', ren).group(1) if ren else '-'
    dm = re.search(r'm_DrawMode:\s*(\d)', ren) if ren else None
    sg = re.search(r'm_Sprite: \{fileID: (-?\d+), guid: ([0-9a-f]+)', ren) if ren else None
    if sg and sg.group(1) == '0':
        sg = None
    so = re.search(r'm_SortingOrder:\s*(-?\d+)', ren) if ren else None
    size = re.search(r'm_Size: \{x: ([-\d.]+), y: ([-\d.]+)\}', ren) if ren else None
    scale = re.search(r'm_LocalScale: \{(.+?)\}', tr) if tr else None
    pos = re.search(r'm_LocalPosition: \{(.+?)\}', tr) if tr else None
    csize = re.search(r'm_Size: \{(.+?)\}', box[1]) if box else None
    cofs = re.search(r'm_Offset: \{(.+?)\}', box[1]) if box else None
    print('%-12s %-14s %-8s %-6s %-9s %-26s %-8s %s' % (
        r[:12], n[:14], enabled,
        (dm.group(1) if dm else '0'),
        (size.group(1) + ',' + size.group(2) if size else '-'),
        (spr.get(sg.group(2), sg.group(2)[:8]) if sg else '无贴图'),
        (so.group(1) if so else '?'),
        'scale=' + (scale.group(1).replace(' ', '') if scale else '?') +
        ' y=' + (pos.group(1).split(',')[1].strip() if pos else '?') +
        ' col=' + (csize.group(1).replace(' ', '') if csize else '?') +
        ' ofs=' + (cofs.group(1).replace(' ', '') if cofs else '?')
    ))

print()
print('=== 全部地图根节点 ===')
for fid in gos:
    n = name_of(fid)
    if n.startswith('Z'):
        t = transform_of(fid)
        sc = re.search(r'm_LocalScale: \{(.+?)\}', byid[t][1]).group(1).replace(' ', '') if t else '?'
        po = re.search(r'm_LocalPosition: \{(.+?)\}', byid[t][1]).group(1).replace(' ', '') if t else '?'
        print(' ', n, 'active=', re.search(r'm_IsActive: (\d)', byid[fid][1]).group(1), 'scale=', sc, 'pos=', po)
