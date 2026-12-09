"""Native campaign data the road network is built from (ROADS_DESIGN.md R0). Map units are the campaign's; the world
is map x scale (50 for the War Sails worlds).

- settlement_table: every town, castle, village (and its bound settlement), port position and culture.
- neighbour_pairs: the game's own fortification neighbours and navmesh path lengths, from
  ModuleData/DistanceCaches/settlements_distance_cache_<name>.bin (NavigationCache.Serialize).
- hideouts: the 99 bandit hideout spots (road obstacles, never road ends).
- terrain_raster: the campaign navmesh's face types (TaleWorlds.Core.TerrainType) rasterised in world metres.
- bridge_sites: the map's bridge entities (map_bridge_*, emp_bridge_g, stone_bridge, flat_bridge) in world metres,
  their parents' transforms applied, clustered into sites.
"""
import math
import os
import pickle
import struct
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

CACHE_DIR = os.path.join(HERE, '.cache')

# TaleWorlds.Core.TerrainType
TERRAIN = dict(Plain=1, Desert=2, Snow=3, Forest=4, Steppe=5, Fording=6, Mountain=7, Lake=8, Water=10, River=11,
               Canyon=13, RuralArea=14, Swamp=15, Dune=16, Bridge=17, CoastalSea=18, OpenSea=19, Beach=20, Cliff=21,
               NonNavigableRiver=22, LandRestriction=23, SeaRestriction=24, UnderBridge=25)
# DefaultPartyNavigationModel: where land parties may walk (RuralArea is missing there but is field patches beside
# villages; UnderBridge carries a walkable deck face above it).
WALKABLE = ('Plain', 'Desert', 'Snow', 'Forest', 'Steppe', 'Swamp', 'Dune', 'Bridge', 'Fording', 'Beach', 'RuralArea',
            'UnderBridge')


def _main_dir(modules, naval):
    return os.path.join(modules, 'NavalDLC' if naval else 'SandBox')


def settlement_table(modules, naval=True):
    """{id: dict(kind town/castle/village/hideout, culture, pos, gate, bound, port)} in map units."""
    out = {}
    root = ET.parse(os.path.join(_main_dir(modules, naval), 'ModuleData', 'settlements.xml')).getroot()
    for s in root.iter('Settlement'):
        c = s.find('Components')
        if c is None or not s.get('posX'):
            continue
        t, v, h = c.find('Town'), c.find('Village'), c.find('Hideout')
        if t is not None:
            kind = 'castle' if t.get('is_castle') == 'true' else 'town'
        elif v is not None:
            kind = 'village'
        elif h is not None:
            kind = 'hideout'
        else:
            continue
        pos = (float(s.get('posX')), float(s.get('posY')))
        gate = (float(s.get('gate_posX') or pos[0]), float(s.get('gate_posY') or pos[1]))
        port = (float(s.get('port_posX')), float(s.get('port_posY'))) if s.get('port_posX') else None
        out[s.get('id')] = dict(kind=kind, culture=(s.get('culture') or '').split('.')[-1], pos=pos, gate=gate, port=port,
                                bound=(v.get('bound') or '').replace('Settlement.', '') if v is not None else None)
    return out


def _rstr(b, o):
    n = sh = 0
    while True:
        c = b[o]
        o += 1
        n |= (c & 0x7F) << sh
        sh += 7
        if c < 0x80:
            break
    return b[o:o + n].decode('utf-8'), o + n


def neighbour_pairs(modules, name='Default', naval=True):
    """(sorted unique (a, b) fortification neighbour pairs, {(a, b): navmesh path length in map units}).
    The cache: header, then per settlement (string id, byte is-port flag) its distances to others, then the neighbour
    list; '_All' entries carry one extra float (land ratio)."""
    b = open(os.path.join(_main_dir(modules, naval), 'ModuleData', 'DistanceCaches', f'settlements_distance_cache_{name}.bin'), 'rb').read()
    extra = name == 'All'
    o = 8
    n = struct.unpack_from('<i', b, o)[0]
    o += 4
    dist = {}
    for _ in range(n):
        a, o = _rstr(b, o)
        pa = b[o]
        o += 1
        m = struct.unpack_from('<i', b, o)[0]
        o += 4
        for _ in range(m):
            c, o = _rstr(b, o)
            pc = b[o]
            o += 1
            d = struct.unpack_from('<f', b, o)[0]
            o += 4
            if extra:
                o += 4
            if not pa and not pc:
                dist[(a, c)] = d
    k = struct.unpack_from('<i', b, o)[0]
    o += 4
    pairs = set()
    for _ in range(k):
        a, o = _rstr(b, o)
        c, o = _rstr(b, o)
        pairs.add(tuple(sorted((a, c))))
    lengths = {}
    for a, c in pairs:
        d = dist.get((a, c), dist.get((c, a)))
        if d is not None and d < 1e6:
            lengths[(a, c)] = d
    return sorted(pairs), lengths


def hideouts(modules, naval=True):
    """[(id, culture, (x, y) map units)] of every hideout spot."""
    return [(k, v['culture'], v['pos']) for k, v in settlement_table(modules, naval).items() if v['kind'] == 'hideout']


def campaign_navmesh(modules, naval=True):
    import nmg
    import rnm
    return nmg.read(rnm.read(os.path.join(_main_dir(modules, naval), 'SceneObj', 'Main_map', 'navmesh.bin')), prefixed=False)


def terrain_raster(modules, step, n, scale=50.0, origin=(0.0, 0.0), naval=True):
    """Campaign face types (uint8, TERRAIN values; 0 = no face) on an n x n grid of `step` m starting at world `origin`,
    rows = y. Cached."""
    from PIL import Image, ImageDraw
    src = os.path.join(_main_dir(modules, naval), 'SceneObj', 'Main_map', 'navmesh.bin')
    key = f'terrain_{"naval" if naval else "base"}_{n}_{step:.5f}_{origin[0]:.0f}_{origin[1]:.0f}_{scale:g}_{int(os.path.getmtime(src))}.npy'
    cp = os.path.join(CACHE_DIR, key)
    if os.path.exists(cp):
        return np.load(cp)
    nm = campaign_navmesh(modules, naval)
    img = Image.new('L', (n, n), 0)
    dr = ImageDraw.Draw(img)
    for f in nm.faces:
        pts = [((nm.vertices[v][0] * scale - origin[0]) / step, (nm.vertices[v][1] * scale - origin[1]) / step) for v in f['verts']]
        if len(pts) >= 3:
            dr.polygon(pts, fill=int(f['ints'][2]) & 255)
    T = np.array(img, np.uint8)
    os.makedirs(CACHE_DIR, exist_ok=True)
    np.save(cp, T)
    return T


def _euler(rx, ry, rz):
    cx, sx, cy, sy, cz, sz = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return Rz @ Rx @ Ry


def _frame(e):
    tr = e.find('transform')
    if tr is None:
        return np.eye(3), np.zeros(3)
    p = np.array([float(v) for v in tr.get('position', '0,0,0').split(',')])
    r = [float(v) for v in tr.get('rotation_euler', '0,0,0').split(',')]
    s = np.array([float(v) for v in tr.get('scale', '1,1,1').split(',')])
    return _euler(*r) @ np.diag(s), p


BRIDGE_NAMES = ('map_bridge', 'emp_bridge', 'stone_bridge', 'flat_bridge')


def bridge_sites(modules, scale=50.0, naval=True, radius=100.0):
    """Bridge sites in world metres: [dict(x, y, heading (deck axis, radians), pieces, names)], the map's bridge
    entities (children of map groups: parents' frames applied) clustered within `radius` m. Cached."""
    src = os.path.join(_main_dir(modules, naval), 'SceneObj', 'Main_map', 'scene.xscene')
    # (The map scale joins the key off its default only: the 50 m caches stay valid.)
    sc = '' if scale == 50.0 else f'_s{scale:g}'
    cp = os.path.join(CACHE_DIR, f'bridges_{"naval" if naval else "base"}_{int(os.path.getmtime(src))}_{radius:g}{sc}.pkl')
    if os.path.exists(cp):
        with open(cp, 'rb') as fh:
            return pickle.load(fh)
    root = ET.parse(src).getroot()
    found = []

    def walk(e, R, t):
        Rl, tl = _frame(e)
        Rg, tg = R @ Rl, R @ tl + t
        name = (e.get('name') or '') + ' ' + (e.get('prefab') or '')
        if any(b in name for b in BRIDGE_NAMES) and 'support' not in name:
            fwd = Rg @ np.array([0.0, 1.0, 0.0])
            found.append((tg[0], tg[1], math.atan2(fwd[1], fwd[0]), name.strip()))
            return   # a bridge's own children are its parts
        ch = e.find('children')
        for c in (ch if ch is not None else []):
            if c.tag == 'game_entity':
                walk(c, Rg, tg)
    ents = root.find('entities')
    for e in (ents if ents is not None else []):
        if e.tag == 'game_entity':
            walk(e, np.eye(3), np.zeros(3))
    pts = np.array([(x * scale, y * scale) for x, y, _, _ in found]) if found else np.zeros((0, 2))
    site = -np.ones(len(found), int)
    sites = []
    for i in range(len(found)):
        if site[i] >= 0:
            continue
        stack = [i]
        site[i] = len(sites)
        members = []
        while stack:
            j = stack.pop()
            members.append(j)
            near = np.nonzero((np.hypot(*(pts - pts[j]).T) < radius) & (site < 0))[0]
            site[near] = len(sites)
            stack.extend(near.tolist())
        c = pts[members].mean(0)
        heading = found[members[0]][2]
        sites.append(dict(x=float(c[0]), y=float(c[1]), heading=heading, pieces=len(members),
                          names=sorted({found[j][3] for j in members})))
    os.makedirs(CACHE_DIR, exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(sites, fh)
    return sites


if __name__ == '__main__':
    G = sys.argv[1] if len(sys.argv) > 1 else r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
    st = settlement_table(G)
    from collections import Counter
    print('settlements', Counter(v['kind'] for v in st.values()))
    pairs, lengths = neighbour_pairs(G)
    print('neighbour pairs', len(pairs), 'with path lengths', len(lengths),
          'median %.2f km' % (np.median(list(lengths.values())) * 50 / 1000))
    print('hideouts', len(hideouts(G)))
    b = bridge_sites(G)
    print('bridge sites', len(b), 'pieces', sum(s['pieces'] for s in b))
