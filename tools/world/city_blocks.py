"""City blocks cut out of the native town scenes (CITIES_1200.md 4.3): the hand-dressed clusters a lower town is built
from -- houses, their stairs, sheds and stall props, their people spots, and the authored navmesh between them.

A block is found, not drawn: in each source town scene (a native town of the culture), inside its walled interior
shrunk by WALL_MARGIN m (the walls, wall walks and their torches stay behind), the house roots (HOUSE) are clustered
by single linkage at LINK m and split into pieces of at most MAX_SPAN m; a block's outline is the hull of its houses
grown by GROW m. Its contents are every civilian root whose origin lies in the outline (STRUCTURE kinds -- castle
walls, gates, keeps, siege and battle markers, ships -- are never taken), kept as the scene's own XML, and the authored
navmesh faces (siege variant, walkable ids) wholly inside the outline.

The block is stored in its own frame: origin at its outline's centre, x along its long axis, z from its ground (the
median scene ground under it), so the placer puts it down as one group entity with its own position and turn, the
roots inside unchanged (tilted roots keep their rotation; the engine composes the frames as it does a settlement's).

  python -I city_blocks.py <game Modules> <module dir> [--culture empire] [--preview out.png]

prints the catalogue (blocks per scene, sizes, houses, spots, nav faces) and caches it in
.cache/city_blocks_<culture>.pkl (keyed by the source scenes' stamps and this file).
"""
import argparse
import math
import os
import pickle
import re
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

WALL_MARGIN = 25.0   # m inside the walled interior's hull: the walls, their walks and torches stay out of every block
LINK = 14.0          # m: houses this close belong to one cluster
MAX_SPAN = 70.0      # m: a cluster longer than this is split into pieces of about BLOCK_TARGET
BLOCK_TARGET = 50.0
GROW = 9.0           # m round the houses' origins: the outline holds the houses' own walls and their yards
MIN_HOUSES = 2
MAX_RELIEF = 6.0     # m of ground range under a block: steeper blocks (terraces with stairs) are kept but flagged

HOUSE = re.compile(r'^(empire_house|roman_house|empire_village_house|empire_grandbazaar_shop|workshop_|'
                   r'european_city_house|vlandia_city_house|sturgia_town_house|sturgia_house|arabian_house|aserai_village_house|'
                   r'khuzait_house|khuzait_village_house|pict_houses|pict_town_house|fake_pict|nord_house)', re.I)
FAKE = re.compile(r'_fake|^fake_', re.I)
STRUCTURE = re.compile(r'(^|_)(castle|city)_wall|_castle_|castle_|gatehouse|(^|_)gate(_|$)|keep|wall_tower|tower_large|'
                       r'empire_wall_|strategic|tactical|siege|barrier|placeholder|deployment|murder_hole|arrow_barrel|'
                       r'scaffold|aqueduct|^sp_(flee|battle|attacker|defender|duel|player)|spawn|(^|_)ship|boat|dromon|'
                       r'dock|pier|harbou?r|reverb|_occ|outer_?mesh|rock_cliff|cliff|editor_|border|landscape|'
                       r'torch_wall|empire_screen|ladder', re.I)
WALK_ID_MAX = 100    # authored face ids under this are plain walkable ground (scripted gates and ladders above)
CULTURE_TOWNS = dict(empire='town_E', vlandia='town_V', sturgia='town_S', aserai='town_A', khuzait='town_K', battania='town_B', nord='town_EN')


def _key(e):
    return (e.get('prefab') or '') + ' ' + (e.get('name') or '')


def _pos(e):
    tr = e.find('transform')
    if tr is None:
        return 0.0, 0.0, 0.0
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')]
    return p[0], p[1], p[2]


def point_in_poly(x, y, poly):
    """Even-odd test, vectorised over x, y."""
    x, y = np.asarray(x, np.float64), np.asarray(y, np.float64)
    inside = np.zeros(np.shape(x), bool)
    n = len(poly)
    for i in range(n):
        x1, y1 = poly[i]
        x2, y2 = poly[(i + 1) % n]
        cond = ((y1 > y) != (y2 > y))
        with np.errstate(divide='ignore', invalid='ignore'):
            xi = (x2 - x1) * (y - y1) / ((y2 - y1) if y2 != y1 else 1e-12) + x1
        inside ^= cond & (x < xi)
    return inside


def shrink(poly, d):
    """A convex polygon moved d m inwards (each edge's line offset, consecutive lines intersected)."""
    poly = np.asarray(poly, np.float64)
    n = len(poly)
    c = poly.mean(0)
    lines = []
    for i in range(n):
        a, b = poly[i], poly[(i + 1) % n]
        t = b - a
        L = float(np.hypot(*t)) or 1.0
        nrm = np.array([-t[1], t[0]]) / L
        if np.dot(c - a, nrm) < 0:
            nrm = -nrm
        lines.append((a + nrm * d, t / L))
    out = []
    for i in range(n):
        (p1, d1), (p2, d2) = lines[i - 1], lines[i]
        den = d1[0] * d2[1] - d1[1] * d2[0]
        if abs(den) < 1e-9:
            out.append(p2)
            continue
        s = ((p2[0] - p1[0]) * d2[1] - (p2[1] - p1[1]) * d2[0]) / den
        out.append(p1 + d1 * s)
    out = np.array(out)
    import city_extent as ce
    return ce.hull(out)


def _clusters(pts, link):
    """Single-linkage clusters of 2-D points (indices)."""
    n = len(pts)
    parent = list(range(n))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for i in range(n):
        d = np.hypot(*(pts[i + 1:] - pts[i]).T) if i + 1 < n else np.zeros(0)
        for j in np.nonzero(d < link)[0]:
            a, b = find(i), find(i + 1 + j)
            if a != b:
                parent[a] = b
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    return list(groups.values())


def _split(pts, idx):
    """A cluster cut into pieces of about BLOCK_TARGET along its long axis."""
    p = pts[idx]
    c = p.mean(0)
    u, s, vt = np.linalg.svd(p - c, full_matrices=False)
    ax = vt[0]
    t = (p - c) @ ax
    span = float(t.max() - t.min())
    if span <= MAX_SPAN:
        return [idx]
    k = int(math.ceil(span / BLOCK_TARGET))
    edges = np.linspace(t.min(), t.max() + 1e-6, k + 1)
    out = []
    for a, b in zip(edges[:-1], edges[1:]):
        sel = [idx[i] for i in range(len(idx)) if a <= t[i] < b]
        if sel:
            out.append(sel)
    return out


def _outline(p):
    import city_extent as ce
    ring = np.concatenate([p + GROW * np.array([math.cos(a), math.sin(a)]) for a in np.linspace(0, 2 * math.pi, 12, endpoint=False)])
    return ce.hull(ring)


def extract(st, scene_obj_dirs, log=print):
    """The blocks of one source settlement (a settlements.Settlement of a town): a list of dicts."""
    import bake_entities as be
    import city_extent as ce
    import settlements as stl
    w = ce.walled(st)
    if w is None:
        log(f'  {st.id} ({st.scene}): gates do not split its navmesh, no walled interior: no blocks')
        return []
    core = shrink(w[0], WALL_MARGIN)
    bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)   # (its own wall level)
    items = []
    for text in roots:
        e = ET.fromstring(text)
        if not civ(be._mask(e, bits)) or be._drop(e) or STRUCTURE.search(_key(e)):
            continue
        if not e.get('prefab') and e.find('children') is not None:
            continue   # plain editor groups span the scene: left out (few; their members are often walls)
        x, y, z = _pos(e)
        items.append((text, x, y, z, _key(e)))
    if not items:
        return []
    X = np.array([[x, y] for _, x, y, _, _ in items])
    in_core = point_in_poly(X[:, 0], X[:, 1], core)
    houses = [i for i in range(len(items)) if in_core[i] and HOUSE.search(items[i][4].split(' ')[0])]
    if len(houses) < MIN_HOUSES:
        return []
    hp = X[houses]
    nav = st.nav
    V = np.asarray(nav.vertices, np.float64) if nav is not None else np.zeros((0, 3))
    walk = [f for f in nav.faces if f['ints'][2] < WALK_ID_MAX] if nav is not None else []
    blocks = []
    for cl in _clusters(hp, LINK):
        for piece in _split(hp, cl):
            if len(piece) < MIN_HOUSES:
                continue
            outline = _outline(hp[piece])
            if not point_in_poly(outline[:, 0], outline[:, 1], w[0]).all():
                continue   # reaches past the walled interior: the wall would come with it
            members = [i for i in range(len(items)) if point_in_poly(X[i:i + 1, 0], X[i:i + 1, 1], outline)[0]]
            c = outline.mean(0)
            u, s, vt = np.linalg.svd(outline - c, full_matrices=False)
            ax = vt[0]
            ang = math.atan2(ax[1], ax[0])
            R = np.array([[math.cos(-ang), -math.sin(-ang)], [math.sin(-ang), math.cos(-ang)]])
            loc = (outline - c) @ R.T
            size = loc.max(0) - loc.min(0)
            gx, gy = np.meshgrid(np.linspace(outline[:, 0].min(), outline[:, 0].max(), 12), np.linspace(outline[:, 1].min(), outline[:, 1].max(), 12))
            ins = point_in_poly(gx, gy, outline)
            g = st.scene_height(gx[ins], gy[ins]) if ins.any() else np.array([st.scene_height(c[0], c[1])])
            ground = float(np.median(g))
            faces = []
            for f in walk:
                pts = V[f['verts']]
                if point_in_poly(pts[:, 0], pts[:, 1], outline).all():
                    faces.append(pts.copy())
            names = [items[i][4].split(' ')[0] for i in members]
            blocks.append(dict(
                scene=st.scene, source=st.id, id=f'{st.scene}:{len(blocks)}', centre=c.tolist(), axis=ang, ground=ground,
                relief=float(g.max() - g.min()), size=size.tolist(), outline=outline.tolist(),
                houses=sum(1 for n in names if HOUSE.search(n) and not FAKE.search(n)),
                fakes=sum(1 for n in names if FAKE.search(n)),
                spots=sum(1 for n in names if n.startswith('sp_')),
                roots=[items[i][0] for i in members], root_pos=[items[i][1:4] for i in members], nav=faces))
    return blocks


def catalogue(game_modules, module_dir, culture='empire', log=print, refresh=False):
    """Every block of the culture's native town scenes, cached in .cache/city_blocks_<culture>.pkl."""
    import nmg
    import rnm
    import build_cache
    import settlements as stl
    dirs = stl.scene_obj_dirs_for(game_modules, True)
    prefix = CULTURE_TOWNS.get(culture, 'town_')
    root = ET.parse(os.path.join(game_modules, 'NavalDLC', 'ModuleData', 'settlements.xml')).getroot()
    ids = set()
    for s in root.iter('Settlement'):
        sid = s.get('id') or ''
        cu = (s.get('culture') or '').split('.')[-1]
        if sid.startswith('town_') and cu == culture:
            ids.add(sid)
    sts = stl.load(game_modules, module_dir, 50.0, dirs, nmg, rnm, only=ids, naval=True)
    stamp = sorted((st.scene, tuple(map(tuple, st.scene_stamp))) for st in sts)
    key = build_cache.digest(build_cache.code_of('city_blocks.py', 'city_extent.py'), stamp, culture)
    cp = os.path.join(HERE, '.cache', f'city_blocks_{culture}.pkl')
    if not refresh and os.path.exists(cp):
        try:
            with open(cp, 'rb') as fh:
                hit = pickle.load(fh)
            if hit.get('key') == key:
                return hit['blocks']
        except Exception:  # noqa: BLE001 -- a broken cache is rebuilt
            pass
    seen, blocks = set(), []
    for st in sorted(sts, key=lambda s: s.id):
        if st.scene in seen:
            continue   # two towns on one scene: its blocks once
        seen.add(st.scene)
        b = extract(st, dirs, log=log)
        log(f'  {st.id} ({st.scene}): {len(b)} blocks')
        blocks += b
    os.makedirs(os.path.dirname(cp), exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(dict(key=key, blocks=blocks), fh, protocol=pickle.HIGHEST_PROTOCOL)
    return blocks


def preview(blocks, path, n=24):
    """A sheet of the first n blocks seen from above: outline, nav faces, roots (houses red, spots blue, others grey)."""
    from PIL import Image, ImageDraw
    cols = 6
    cell = 220
    rows = int(math.ceil(min(n, len(blocks)) / cols))
    img = Image.new('RGB', (cols * cell, rows * cell), (250, 250, 245))
    dr = ImageDraw.Draw(img)
    for k, b in enumerate(blocks[:n]):
        ox, oy = (k % cols) * cell + cell / 2, (k // cols) * cell + cell / 2
        c = np.array(b['centre'])
        s = (cell - 20) / max(80.0, max(b['size']))

        def tp(x, y):
            return ox + (x - c[0]) * s, oy - (y - c[1]) * s
        for f in b['nav']:
            dr.polygon([tp(x, y) for x, y, _ in f], fill=(205, 225, 205))
        dr.polygon([tp(x, y) for x, y in b['outline']], outline=(60, 60, 60))
        for (x, y, _), text in zip(b['root_pos'], b['roots']):
            name = (ET.fromstring(text).get('prefab') or '')
            col = (200, 40, 40) if HOUSE.search(name) else (40, 80, 220) if name.startswith('sp_') else (130, 130, 130)
            r = 3 if HOUSE.search(name) else 1.5
            dr.ellipse([tp(x, y)[0] - r, tp(x, y)[1] - r, tp(x, y)[0] + r, tp(x, y)[1] + r], fill=col)
        dr.text((ox - cell / 2 + 4, oy - cell / 2 + 4), f"{b['id']}  {b['size'][0]:.0f}x{b['size'][1]:.0f} m  h{b['houses']} s{b['spots']}", fill=(0, 0, 0))
    img.save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--culture', default='empire')
    ap.add_argument('--preview', default='')
    ap.add_argument('--refresh', action='store_true')
    a = ap.parse_args()
    blocks = catalogue(a.game_modules, a.module_dir, a.culture, refresh=a.refresh)
    if not blocks:
        print('no blocks')
        return
    sizes = np.array([b['size'] for b in blocks])
    print(f'{len(blocks)} {a.culture} blocks from {len({b["scene"] for b in blocks})} scenes: length p10/50/90 '
          f'{np.percentile(sizes[:, 0], 10):.0f}/{np.median(sizes[:, 0]):.0f}/{np.percentile(sizes[:, 0], 90):.0f} m, depth '
          f'{np.percentile(sizes[:, 1], 10):.0f}/{np.median(sizes[:, 1]):.0f}/{np.percentile(sizes[:, 1], 90):.0f} m; houses '
          f'{sum(b["houses"] for b in blocks)}, fake {sum(b["fakes"] for b in blocks)}, spots {sum(b["spots"] for b in blocks)}, '
          f'roots {sum(len(b["roots"]) for b in blocks)}, nav faces {sum(len(b["nav"]) for b in blocks)}; '
          f'{sum(1 for b in blocks if b["relief"] > MAX_RELIEF)} over {MAX_RELIEF:g} m of relief')
    if a.preview:
        preview(blocks, a.preview)
        print(f'preview: {a.preview}')


if __name__ == '__main__':
    main()
