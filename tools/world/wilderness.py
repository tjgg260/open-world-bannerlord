"""Wilderness sites (tools/world/WILDERNESS_DESIGN.md 3.3): where inns, relay posts, trading posts, forts, watchtowers,
beacons, campgrounds, village satellites (mills, working sites, shielings), hill landmarks, hermitages, ruins and toll
points stand in a built world. Offline, deterministic (fixed seeds, ids from kind and a 100 m grid cell, so a re-run
keeps the ids of sites that did not move). The world session bakes the props from this table in a later build; the
gameplay side (src/Gameplay/Wilderness) reads it at runtime.

Inputs (all already produced by the builder or shipped with the game):
  native_road_graph_<world>.tsv / native_road_nodes_<world>.tsv   roads.py v2: segments with tier, culture, flags
  native_settlements_<world>.tsv                                  centres, gates, inner and outer radii (world m)
  NavalDLC settlements.xml, SandBox spclans.xml / kingdoms        culture, owner clan -> kingdom, village types
  the campaign navmesh (road_data.terrain_raster)                  face types on a 25 m grid
  SceneObj/<world>/terrain.bin + scene.xscene                     heights, decimated to ~25 m (cached)
  world_meta_cells_<world-cells>.txt                               the sea level
  bridge sites and hideouts (road_data)

Density "medium" and the other recommended defaults of WILDERNESS_DESIGN.md section 9 (decisions 1, 2, 3, 6, 11).

Output: wilderness_sites_<world>.tsv in the module folder (the design's native_wild table), one row per site:
  id  kind  culture  owner  x  y  z  heading_deg  radius  flags  template
and wilderness_report_<world>.txt (the offline gate: counts per kind and culture, spacing, slope, distances) and
wilderness_preview_<world>.png.

  python -I wilderness.py <game Modules> <module dir> [--world cwe_naval_full] [--cells cells_naval_full]
Exit code 1 when the gate fails (a site on water, overlapping a settlement or a hideout, or on a slope over 12 deg).
"""
import argparse
import hashlib
import heapq
import math
import os
import re
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import road_data as rd  # noqa: E402

STEP = 25.0               # m, the terrain and height grids
SEED = 20261017
MAX_SLOPE = 12.0          # deg under a footprint
MILLS_MORE = [False]      # --mills-more: a grain village with no river gets a windmill on a rise, if its culture builds them
WINDMILL_CULTURES = ('empire', 'vlandia', 'sturgia')
MILL_RIVER = 1200.0       # m: a village's watermill stands on a river this near, else the village has none
LARGE = {'inn', 'trading_post', 'fort', 'caravanserai'}
RADIUS = dict(inn=28.0, relay_post=14.0, trading_post=30.0, fort=40.0, tower=6.0, beacon=4.0, campground=45.0, mill=10.0,
              working_site=16.0, shieling=14.0, landmark=4.0, hermitage=10.0, ruin=18.0, toll=8.0, shrine=5.0)
ROADSIDE = {'inn', 'relay_post', 'trading_post', 'fort', 'toll'}
ON_MOUNTAIN = {'tower', 'beacon', 'ruin', 'landmark', 'hermitage', 'shrine'}
T = rd.TERRAIN
WET = {T['Lake'], T['Water'], T['River'], T['CoastalSea'], T['OpenSea'], T['NonNavigableRiver'], T['Swamp']}

# Kind x culture -> the template the builder kitbashes (WILDERNESS_DESIGN 3.2, 4); '-' where a culture has none.
TEMPLATES = {
    'inn': dict(empire='mansio', vlandia='coaching_inn', battania='hall_inn', sturgia='posting_house', nord='tavern_hall',
                aserai='caravanserai', khuzait='yam_station'),
    'relay_post': dict(empire='mutatio', vlandia='alehouse', aserai='well_station', khuzait='minor_yam'),
    'trading_post': dict(empire='customs_post', vlandia='fairground', sturgia='pogost', nord='beach_market', aserai='oasis_market',
                         khuzait='steppe_market', battania='border_market'),
    'fort': dict(empire='burgus_fort', vlandia='motte_and_bailey', battania='hillfort', sturgia='log_fort', nord='ring_fort',
                 aserai='ribat'),
    'tower': dict(empire='burgus_tower', vlandia='timber_tower_mound', battania='crag_tower', sturgia='timber_tower', nord='shore_tower',
                  aserai='ribat_tower', khuzait='wooden_lookout'),
    'beacon': dict(empire='fire_tower', battania='hill_fire', nord='vardha', aserai='tower_fire'),
    'campground': {},
    'mill': dict(empire='watermill', vlandia='windmill', battania='watermill', sturgia='windmill', aserai='animal_mill'),
    'working_site': {},
    'shieling': dict(battania='booley', nord='seter', aserai='bedouin_tents', khuzait='yurt_camp', sturgia='summer_huts',
                     vlandia='fold', empire='fold'),
    'landmark': dict(empire='old_shrine', battania='standing_stone', sturgia='wooden_idol', nord='rune_stone', khuzait='ovoo',
                     aserai='cairn', vlandia='wayside_cross'),
    'hermitage': dict(empire='monastery_cell', vlandia='hermitage', battania='island_cell', sturgia='skete', aserai='zawiya'),
    'ruin': dict(empire='old_fort', vlandia='burnt_motte', battania='broch', sturgia='burnt_stockade', aserai='qasr', khuzait='kurgan',
                 nord='longhouse_ruin'),
    'toll': {},
}
WORK = dict(lumberjack='logging', iron_mine='mine', silver_mine='mine', clay_quarry='quarry', salt_mine='salt_works',
            trapper='hunters_camp', fisherman='fish_huts', whaler='fish_huts', walrus_hunter='fish_huts', olive_trees='olive_press',
            vineyard='vineyard_huts', date_farm='date_grove', sheep_farm='fold', cattle_farm='fold', europe_horse_ranch='horse_lines',
            steppe_horse_ranch='herders_camp', desert_horse_ranch='herders_camp', battanian_horse_ranch='horse_lines')
MILLS = {'wheat_farm', 'flax_plant', 'barley_farm'}
HERDS = {'sheep_farm', 'cattle_farm', 'europe_horse_ranch', 'steppe_horse_ranch', 'desert_horse_ranch', 'battanian_horse_ranch',
         'hog_farm'}


# ---------------------------------------------------------------------------------------------------------------- inputs

def read_world(M, world):
    nodes = {}
    for l in open(os.path.join(M, f'native_road_nodes_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) >= 4:
            nodes[int(f[0])] = (f[1], float(f[2]), float(f[3]))
    segs = []
    for l in open(os.path.join(M, f'native_road_graph_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) < 8:
            continue
        pts = np.array([[float(v) for v in p.split(',')] for p in f[7].split(' ') if p], np.float64)
        if len(pts) < 2:
            continue
        segs.append(dict(id=int(f[0]), tier=int(f[1][1:]), culture=f[2], flags=set(x for x in f[4].split(',') if x),
                         a=int(f[5]), b=int(f[6]), pts=pts, length=float(np.hypot(*np.diff(pts, axis=0).T).sum())))
    places = {}
    for l in open(os.path.join(M, f'native_settlements_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) >= 4:
            outer = float(f[7]) if len(f) >= 8 else 150.0
            places[f[0]] = dict(kind=f[1], x=float(f[2]), y=float(f[3]), outer=outer)
    return nodes, segs, places


def campaign_data(G):
    """Per settlement: culture, kingdom (owner clan's), village type and bound."""
    clans, kingdoms = {}, {}
    for mod, name in (('SandBox', 'spclans.xml'), ('NavalDLC', 'clans.xml')):
        p = os.path.join(G, mod, 'ModuleData', name)
        if os.path.exists(p):
            for c in ET.parse(p).getroot():
                if c.get('id'):
                    clans[c.get('id')] = (c.get('super_faction') or '').replace('Kingdom.', '')
    out = {}
    root = ET.parse(os.path.join(G, 'NavalDLC', 'ModuleData', 'settlements.xml')).getroot()
    for s in root.iter('Settlement'):
        sid = s.get('id')
        comps = s.find('Components')
        if comps is None:
            continue
        v = comps.find('Village')
        owner = (s.get('owner') or '').replace('Faction.', '')
        out[sid] = dict(culture=(s.get('culture') or '').split('.')[-1], owner=owner, kingdom=clans.get(owner, ''),
                        vtype=(v.get('village_type') or '').replace('VillageType.', '') if v is not None else None,
                        bound=(v.get('bound') or '').replace('Settlement.', '') if v is not None else None)
    for sid, d in out.items():
        if d['bound'] and not d['kingdom']:
            d['kingdom'] = out.get(d['bound'], {}).get('kingdom', '')
    return out


def heights(M, world, cache_dir):
    """The built world's heights decimated to ~STEP m (rows = y, from world 0,0), cached by terrain.bin's mtime."""
    import terrain_bin as tb
    d = os.path.join(M, 'SceneObj', world)
    tbin = os.path.join(d, 'terrain.bin')
    key = f'wild_H_{world}_{int(os.path.getmtime(tbin))}.npz'
    cp = os.path.join(cache_dir, key)
    if os.path.exists(cp):
        z = np.load(cp)
        return z['H'], float(z['step'])
    buf = ''
    with open(os.path.join(d, 'scene.xscene'), encoding='utf-8', errors='ignore') as fh:
        while not re.search(r'<terrain [^>]*>', buf):
            chunk = fh.read(1 << 20)
            if not chunk:
                raise SystemExit('no <terrain> in scene.xscene')
            buf += chunk
    t = re.search(r'<terrain [^>]*>', buf).group(0)
    g = lambda k: float(re.search(k + r'="([-\d.]+)"', t).group(1))
    nx, ns, hmin, hmax = int(g('node_dimension_x')), g('node_size'), g('min_height'), g('max_height')
    tr = tb.read(tbin, nx * nx)
    blocks = tr['chunks']['HGHT']['nodes']
    first = np.array(tb.node_pngs(blocks[0]), dtype=np.float32)
    v = first.shape[0]
    sp = ns / (v - 1)
    k = max(1, int(round(STEP / sp)))
    while (v - 1) % k:
        k -= 1
    per = (v - 1) // k
    H = np.zeros((nx * per + 1, nx * per + 1), np.float32)
    for y in range(nx):
        for x in range(nx):
            a = np.array(tb.node_pngs(blocks[y * nx + x]), dtype=np.float32) / 65535 * (hmax - hmin) + hmin
            H[y * per:y * per + per + 1, x * per:x * per + per + 1] = a[::k, ::k]
    step = sp * k
    os.makedirs(cache_dir, exist_ok=True)
    np.savez_compressed(cp, H=H, step=step)
    return H, step


def map_scale(M, cells):
    """Metres per campaign map unit of the world built from these cells (50 the whole map; 75 its 1.5x)."""
    p = os.path.join(M, f'world_meta_{cells}.txt')
    if not os.path.exists(p):
        return 50.0
    m = dict(l.strip().split('=', 1) for l in open(p) if '=' in l)
    return float(m.get('scale', 50))


def sea_level(M, cells):
    p = os.path.join(M, f'world_meta_{cells}.txt')
    if not os.path.exists(p):
        return 26.9
    m = dict(l.strip().split('=', 1) for l in open(p) if '=' in l)
    return float(m.get('water', 2.5)) * float(m.get('vscale', 8)) - float(m.get('base', 0)) - 0.3


# ---------------------------------------------------------------------------------------------------------------- the grid

class Ground:
    def __init__(self, H, hstep, Tr, tstep, sea):
        self.H, self.hs, self.T, self.ts, self.sea = H, hstep, Tr, tstep, sea
        gy, gx = np.gradient(H, hstep)
        self.slope = np.degrees(np.arctan(np.hypot(gx, gy)))

    def h(self, x, y):
        i, j = int(round(y / self.hs)), int(round(x / self.hs))
        n = self.H.shape[0]
        return float(self.H[min(n - 1, max(0, i)), min(n - 1, max(0, j))])

    def slope_at(self, x, y, r=0.0):
        n = self.slope.shape[0]
        rr = max(0, int(math.ceil(r / self.hs)))
        i, j = int(round(y / self.hs)), int(round(x / self.hs))
        win = self.slope[max(0, i - rr):min(n, i + rr + 1), max(0, j - rr):min(n, j + rr + 1)]
        return float(np.percentile(win, 75)) if win.size else 90.0   # the pad levels the odd steep cell

    def terrain(self, x, y):
        n = self.T.shape[0]
        i, j = int(y / self.ts), int(x / self.ts)
        return int(self.T[min(n - 1, max(0, i)), min(n - 1, max(0, j))])

    def dry(self, x, y):
        return self.h(x, y) > self.sea + 0.8 and self.terrain(x, y) not in WET

    def highest_near(self, x, y, r):
        n = self.H.shape[0]
        rr = int(r / self.hs)
        i, j = int(round(y / self.hs)), int(round(x / self.hs))
        i0, i1, j0, j1 = max(0, i - rr), min(n, i + rr + 1), max(0, j - rr), min(n, j + rr + 1)
        win = self.H[i0:i1, j0:j1]
        if not win.size:
            return x, y
        k = int(np.argmax(win))
        di, dj = divmod(k, win.shape[1])
        return (j0 + dj) * self.hs, (i0 + di) * self.hs

    def line_of_sight(self, a, b, mast=12.0):
        (x0, y0), (x1, y1) = a, b
        z0, z1 = self.h(x0, y0) + mast, self.h(x1, y1) + mast
        n = max(2, int(math.hypot(x1 - x0, y1 - y0) / self.hs))
        for k in range(1, n):
            t = k / n
            if self.h(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t) > z0 + (z1 - z0) * t + 1.0:
                return False
        return True


# ---------------------------------------------------------------------------------------------------------------- siting

class Sites:
    def __init__(self, ground, places, camp, hideouts, segs):
        self.g, self.places, self.camp, self.rows = ground, places, camp, []
        self.hideouts = hideouts
        self.rejected = defaultdict(int)
        pts = [p for s in segs for p in s['pts'][::3]]
        self.road = np.array(pts) if pts else np.zeros((0, 2))
        cell = 100.0
        self.road_grid = defaultdict(list)
        for x, y in self.road:
            self.road_grid[(int(x // cell), int(y // cell))].append((x, y))
        self._cell = cell

    def road_dist(self, x, y, cap=400.0):
        c, best = self._cell, cap
        r = int(cap // c) + 1
        cx, cy = int(x // c), int(y // c)
        for i in range(cx - r, cx + r + 1):
            for j in range(cy - r, cy + r + 1):
                for px, py in self.road_grid.get((i, j), ()):
                    d = math.hypot(px - x, py - y)
                    if d < best:
                        best = d
        return best

    def nearest(self, x, y, kinds=('town', 'castle', 'village')):
        best, bd = None, 1e18
        for sid, p in self.places.items():
            if p['kind'] not in kinds:
                continue
            d = math.hypot(p['x'] - x, p['y'] - y)
            if d < bd:
                bd, best = d, sid
        return best, bd

    def culture_at(self, x, y):
        sid, _ = self.nearest(x, y)
        return self.camp.get(sid, {}).get('culture', 'empire') if sid else 'empire'

    def owner_for(self, kind, x, y, culture=None):
        """Forts, towers, beacons and tolls: the nearest castle or town (of the culture where given); inns and posts:
        the nearest town; village satellites set their own."""
        kinds = ('town',) if kind in ('inn', 'relay_post', 'trading_post', 'campground') else ('castle', 'town')
        best, bd = None, 1e18
        for sid, p in self.places.items():
            if p['kind'] not in kinds:
                continue
            if culture and kind in ('fort', 'tower', 'beacon', 'toll') and self.camp.get(sid, {}).get('culture') != culture:
                continue
            d = math.hypot(p['x'] - x, p['y'] - y)
            if d < bd:
                bd, best = d, sid
        return best or self.nearest(x, y, kinds)[0]

    def ok(self, kind, x, y, min_to_same=None, radius=None):
        g = self.g
        r = radius or RADIUS[kind]
        if not g.dry(x, y):
            return self._no('water')
        if g.terrain(x, y) == T['Mountain'] and kind not in ON_MOUNTAIN:
            return self._no('mountain')
        if g.slope_at(x, y, r) > MAX_SLOPE + (10.0 if kind in ('tower', 'beacon', 'landmark', 'ruin') else 0.0):
            return self._no('slope')
        for sid, p in self.places.items():
            if p['kind'] == 'hideout':
                continue
            if math.hypot(p['x'] - x, p['y'] - y) < p['outer'] + r + 40.0:
                return self._no('settlement')
        for hx, hy in self.hideouts:
            if math.hypot(hx - x, hy - y) < 500.0:
                return self._no('hideout')
        if kind not in ROADSIDE and self.road_dist(x, y, 30.0 + r + 5.0) < 30.0 + r:
            return self._no('road')
        for row in self.rows:
            d = math.hypot(row['x'] - x, row['y'] - y)
            if d < row['radius'] + r + 20.0:
                return self._no('overlap')
            if kind in LARGE and row['kind'] in LARGE and d < 1000.0:
                return self._no('large_spacing')
            if min_to_same and row['kind'] == kind and d < min_to_same:
                return self._no('spacing')
        return True

    def _no(self, why):
        self.rejected[why] += 1
        return False

    def add(self, kind, x, y, heading=0.0, culture=None, owner=None, flags=(), template=None, radius=None):
        culture = culture or self.culture_at(x, y)
        owner = owner or self.owner_for(kind, x, y, culture)
        tpl = template or TEMPLATES.get(kind, {}).get(culture) or TEMPLATES.get(kind, {}).get('empire') or kind
        hid = hashlib.md5(f'{kind}_{int(x // 100)}_{int(y // 100)}'.encode()).hexdigest()[:8]
        row = dict(id=f'wild_{kind}_{hid}', kind=kind, culture=culture, owner=owner or '', x=x, y=y, z=self.g.h(x, y),
                   heading=heading % 360.0, radius=radius or RADIUS[kind], flags=sorted(set(flags)), template=tpl)
        self.rows.append(row)
        return row


def build_graph(segs):
    adj = defaultdict(list)
    for s in segs:
        adj[s['a']].append((s['b'], s['length'], s))
        adj[s['b']].append((s['a'], s['length'], s))
    return adj


def road_path(adj, src, dst, max_tier=2):
    """The shortest road path from node to node over tiers <= max_tier: (length, [segments in order, reversed flag])."""
    dist, prev = {src: 0.0}, {}
    h = [(0.0, src)]
    while h:
        d, u = heapq.heappop(h)
        if u == dst:
            break
        if d > dist.get(u, 1e18):
            continue
        for v, w, s in adj[u]:
            if s['tier'] > max_tier:
                continue
            nd = d + w
            if nd < dist.get(v, 1e18):
                dist[v] = nd
                prev[v] = (u, s)
                heapq.heappush(h, (nd, v))
    if dst not in dist:
        return None
    path, u = [], dst
    while u != src:
        p, s = prev[u]
        path.append((s, s['a'] != p))
        u = p
    path.reverse()
    return dist[dst], path


def polyline(path):
    pts = []
    for s, rev in path:
        q = s['pts'][::-1] if rev else s['pts']
        pts.extend(q if not pts else q[1:])
    return np.array(pts)


def along(pts):
    d = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
    return d


def point_at(pts, cum, s):
    k = int(np.searchsorted(cum, s))
    k = min(max(1, k), len(pts) - 1)
    t = (s - cum[k - 1]) / max(1e-6, cum[k] - cum[k - 1])
    p = pts[k - 1] + (pts[k] - pts[k - 1]) * t
    d = pts[k] - pts[k - 1]
    return float(p[0]), float(p[1]), math.degrees(math.atan2(d[1], d[0]))


def site(G, M, world, cells, log=print):
    nodes, segs, places = read_world(M, world)
    camp = campaign_data(G)
    log(f'inputs: {len(segs)} road segments, {len(nodes)} nodes, {len(places)} placed settlements')
    H, hstep = heights(M, world, os.path.join(HERE, '.cache'))
    n = int(math.ceil(H.shape[0] * hstep / STEP))
    scale = map_scale(M, cells)
    Tr = rd.terrain_raster(G, STEP, n, scale=scale)
    sea = sea_level(M, cells)
    ground = Ground(H, hstep, Tr, STEP, sea)
    log(f'heights {H.shape[0]}x{H.shape[1]} at {hstep:.1f} m, terrain {Tr.shape[0]}x{Tr.shape[1]} at {STEP:.0f} m, sea {sea:.1f} m')
    hideouts = [(p['x'], p['y']) for p in places.values() if p['kind'] == 'hideout']
    if not hideouts:
        hideouts = [(x * scale, y * scale) for _, _, (x, y) in rd.hideouts(G)]
    bridges = [(b['x'], b['y']) for b in rd.bridge_sites(G, scale=scale)]
    S = Sites(ground, places, camp, hideouts, segs)
    adj = build_graph(segs)
    gate = {k.split(':', 1)[1]: i for i, (k, _, _) in nodes.items() if k.startswith('gate:')}
    forts = [sid for sid, p in places.items() if p['kind'] in ('town', 'castle') and sid in gate]
    rng = np.random.default_rng(SEED)

    # Legs: the native neighbour pairs of fortifications, routed over the trunk roads.
    pairs, lengths = rd.neighbour_pairs(G)
    legs = []
    seen = set()
    for (p, q), _ in sorted(lengths.items()):
        if p not in gate or q not in gate or (q, p) in seen:
            continue
        seen.add((p, q))
        r = road_path(adj, gate[p], gate[q])
        if r is None:
            continue
        L, path = r
        pts = polyline(path)
        if len(pts) < 2:
            continue
        flags = set()
        for s, _ in path:
            flags |= s['flags']
        cp, cq = camp.get(p, {}), camp.get(q, {})
        legs.append(dict(a=p, b=q, length=L, pts=pts, cum=along(pts), flags=flags, ca=cp.get('culture'), cb=cq.get('culture'),
                         ka=cp.get('kingdom'), kb=cq.get('kingdom')))
    log(f'legs: {len(legs)} fortification neighbour pairs routed by road')

    def best_on_leg(leg, kind, lo, hi, centre, extra=()):
        """The best point between fractions lo..hi of a leg: bridge (+3), pass (+2), border (+2), flat, near the centre."""
        pts, cum, L = leg['pts'], leg['cum'], leg['length']
        best = None
        for s in np.arange(lo * L, hi * L, 40.0):
            x, y, hd = point_at(pts, cum, s)
            # The yard beside the road, on its verge.
            nx, ny = -math.sin(math.radians(hd)), math.cos(math.radians(hd))
            off = RADIUS[kind] + 12.0
            for side in (1, -1):
                px, py = x + nx * off * side, y + ny * off * side
                if not S.ok(kind, px, py):
                    continue
                score = 0.0
                if any(math.hypot(bx - x, by - y) < 250 for bx, by in bridges):
                    score += 3
                if 'pass' in leg['flags']:
                    score += 1
                if leg['ka'] != leg['kb'] and kind in ('inn', 'trading_post', 'fort'):
                    score += 2 * (1.0 - abs(s / L - 0.5) * 2)
                score += 1.5 - abs(s / L - centre) * 3
                score -= ground.slope_at(px, py, RADIUS[kind]) / 12.0
                if best is None or score > best[0]:
                    best = (score, px, py, hd + (90.0 if side > 0 else -90.0), s / L)
        return best

    # 3. Forts: one per kingdom-border crossing on a trunk road (crossings within 2 km merge), and per pass;
    #    >= 1.2 km from any castle. 4. Towers at the crossing, 1.5-2.5 km out on each side, on the highest ground;
    #    5. beacons chaining each tower back to its owner castle over hilltops (hops <= 2.5 km).
    crossings = []
    for leg in legs:
        if leg['ka'] and leg['kb'] and leg['ka'] != leg['kb'] and leg['length'] > 1500.0:
            x, y, hd = point_at(leg['pts'], leg['cum'], leg['length'] * 0.5)
            if all(math.hypot(x - cx, y - cy) > 2000.0 for cx, cy, _, _ in crossings):
                crossings.append((x, y, hd, leg))
        elif 'pass' in leg['flags'] and leg['length'] > 1500.0:
            x, y, hd = point_at(leg['pts'], leg['cum'], leg['length'] * 0.5)
            if all(math.hypot(x - cx, y - cy) > 2000.0 for cx, cy, _, _ in crossings):
                crossings.append((x, y, hd, leg))
    castles = [(p['x'], p['y'], sid) for sid, p in places.items() if p['kind'] == 'castle']
    towers = []
    for x, y, hd, leg in crossings:
        b = best_on_leg(leg, 'fort', 0.35, 0.65, 0.5)
        if b and all(math.hypot(b[1] - cx, b[2] - cy) > 1200.0 for cx, cy, _ in castles):
            side = leg['ca'] if b[4] < 0.5 else leg['cb']
            S.add('fort', b[1], b[2], b[3], culture=side, flags=['road', 'border' if leg['ka'] != leg['kb'] else 'pass'])
            # The toll at the fort's gate on the road.
            tx, ty, thd = point_at(leg['pts'], leg['cum'], leg['length'] * b[4])
            nx, ny = -math.sin(math.radians(thd)), math.cos(math.radians(thd))
            if S.ok('toll', tx + nx * 14, ty + ny * 14):
                S.add('toll', tx + nx * 14, ty + ny * 14, thd, culture=side, flags=['road', 'gate'])
        for frac, cult in ((0.5 - 2000.0 / max(leg['length'], 1.0), leg['ca']), (0.5 + 2000.0 / max(leg['length'], 1.0), leg['cb'])):
            if not 0.05 < frac < 0.95:
                frac = 0.25 if cult == leg['ca'] else 0.75
            px, py, _ = point_at(leg['pts'], leg['cum'], leg['length'] * frac)
            hx, hy = ground.highest_near(px, py, 400.0)
            if S.ok('tower', hx, hy, min_to_same=1500.0):
                towers.append(S.add('tower', hx, hy, culture=cult, flags=['frontier']))
    # Coast towers: two on high ground within sight of the sea, ~2.2 km either side of each Nord, Sturgian and Empire
    # port.
    for sid, p in sorted(places.items()):
        if not sid.endswith('_port'):
            continue
        cult = camp.get(sid[:-5], {}).get('culture')
        if cult not in ('nord', 'sturgia', 'empire'):
            continue
        cands = []
        for a in np.linspace(0, 2 * math.pi, 24, endpoint=False):
            cx, cy = p['x'] + math.cos(a) * 2200.0, p['y'] + math.sin(a) * 2200.0
            hx, hy = ground.highest_near(cx, cy, 300.0)
            if not ground.dry(hx, hy):
                continue
            near_sea = any(not ground.dry(hx + math.cos(b) * 450.0, hy + math.sin(b) * 450.0) for b in np.linspace(0, 2 * math.pi, 8, endpoint=False))
            if near_sea:
                cands.append((ground.h(hx, hy), a, hx, hy))
        placed = []
        for z, a, hx, hy in sorted(cands, reverse=True):
            if len(placed) >= 2 or any(abs((a - b + math.pi) % (2 * math.pi) - math.pi) < 2.0 for b in placed):
                continue
            if S.ok('tower', hx, hy, min_to_same=1500.0):
                towers.append(S.add('tower', hx, hy, culture=cult, owner=sid[:-5], flags=['coast']))
                placed.append(a)
    # Border towers: along the lines where the nearest fortification changes kingdom (a Voronoi border on a 300 m grid),
    # on the highest ground within 400 m, 2.2 km apart; up to ~110 towers in all.
    fpos = np.array([(places[f]['x'], places[f]['y']) for f in forts])
    fking = [camp.get(f, {}).get('kingdom', '') for f in forts]
    size = H.shape[0] * hstep
    border = []
    for gx in np.arange(300.0, size - 300.0, 300.0):
        for gy in np.arange(300.0, size - 300.0, 300.0):
            if not ground.dry(gx, gy):
                continue
            d = np.hypot(fpos[:, 0] - gx, fpos[:, 1] - gy)
            o = np.argsort(d)
            i1 = o[0]
            i2 = next((j for j in o[1:6] if fking[j] and fking[j] != fking[i1]), None)
            if i2 is None or not fking[i1] or d[i1] > 3500.0:
                continue
            if d[i2] - d[i1] < 300.0:
                border.append((d[i1], gx, gy, forts[i1]))
    for _, gx, gy, near in sorted(border):
        if sum(1 for r in S.rows if r['kind'] == 'tower') >= 110:
            break
        hx, hy = ground.highest_near(gx, gy, 400.0)
        if S.ok('tower', hx, hy, min_to_same=2200.0):
            towers.append(S.add('tower', hx, hy, culture=camp.get(near, {}).get('culture'), flags=['frontier', 'border']))
    beacons = 0
    for tw in towers:
        owner = places.get(tw['owner'])
        if not owner:
            continue
        x, y = tw['x'], tw['y']
        hops = 0
        while math.hypot(owner['x'] - x, owner['y'] - y) > 2500.0 and hops < 8:
            d = math.hypot(owner['x'] - x, owner['y'] - y)
            sx, sy = x + (owner['x'] - x) / d * 2200.0, y + (owner['y'] - y) / d * 2200.0
            hx, hy = ground.highest_near(sx, sy, 400.0)
            if S.ok('beacon', hx, hy, min_to_same=800.0):
                S.add('beacon', hx, hy, culture=tw['culture'], owner=tw['owner'], flags=['chain', tw['id']])
                beacons += 1
            x, y, hops = hx, hy, hops + 1

    # 2. Trading posts on cross-culture legs (Khuzait/Empire, Aserai/Empire, Sturgia/Nord first), 15-20.
    pri = {frozenset(('khuzait', 'empire')), frozenset(('aserai', 'empire')), frozenset(('sturgia', 'nord'))}
    cross = [l for l in legs if l['ca'] and l['cb'] and l['ca'] != l['cb']]
    for leg in sorted(cross, key=lambda l: (frozenset((l['ca'], l['cb'])) not in pri, -l['length']))[:20]:
        b = best_on_leg(leg, 'trading_post', 0.3, 0.7, 0.5)
        if b:
            S.add('trading_post', b[1], b[2], b[3], culture=leg['ca'] if b[4] < 0.5 else leg['cb'], flags=['road', 'border'])

    # 1. Inns: one per leg over ~2.5 km (decision 2, recommended), legs sharing a road counted once (no inn within
    #    900 m of the leg's middle half already, and inns at least 2 km apart); relay posts at half-stages on legs over
    #    4.5 km with no inn or post within 1.5 km.
    inns = 0
    def served(leg, kinds, reach):
        mid = leg['pts'][(leg['cum'] > 0.25 * leg['length']) & (leg['cum'] < 0.75 * leg['length'])]
        if not len(mid):
            return False
        for r in S.rows:
            if r['kind'] in kinds and np.min(np.hypot(mid[:, 0] - r['x'], mid[:, 1] - r['y'])) < reach:
                return True
        return False
    for leg in sorted(legs, key=lambda l: -l['length']):
        if leg['length'] < 2500.0 or served(leg, ('inn', 'trading_post', 'fort'), 900.0):
            continue
        b = best_on_leg(leg, 'inn', 0.25, 0.75, 0.5)
        if b and all(math.hypot(r['x'] - b[1], r['y'] - b[2]) > 2000.0 for r in S.rows if r['kind'] == 'inn'):
            _, x, y, hd, t = b
            S.add('inn', x, y, hd, flags=['road', 'border'] if leg['ka'] != leg['kb'] else ['road'])
            inns += 1
    for leg in sorted(legs, key=lambda l: -l['length']):
        if leg['length'] < 4500.0:
            continue
        for c in (0.22, 0.78):
            b2 = best_on_leg(leg, 'relay_post', c - 0.1, c + 0.1, c)
            if b2 and all(math.hypot(r['x'] - b2[1], r['y'] - b2[2]) > 1500.0 for r in S.rows if r['kind'] in ('inn', 'relay_post', 'trading_post')):
                S.add('relay_post', b2[1], b2[2], b2[3], flags=['road'])

    # 6. Campgrounds: one per town and castle, 150-400 m out of the gate, flat, dry, off the road.
    gates = {}
    for i, (k, gx, gy) in nodes.items():
        if k.startswith('gate:'):
            gates[k[5:]] = (gx, gy)
    for sid in forts:
        p = places[sid]
        gx, gy = gates.get(sid, (p['x'], p['y']))
        ox, oy = gx - p['x'], gy - p['y']
        base = math.atan2(oy, ox)
        best = None
        for r in (p['outer'] + 150.0, p['outer'] + 250.0, p['outer'] + 380.0):
            for k in range(24):
                a = base + (k - 12) * math.pi / 12
                cx, cy = p['x'] + math.cos(a) * r, p['y'] + math.sin(a) * r
                if not S.ok('campground', cx, cy):
                    continue
                score = -ground.slope_at(cx, cy, 45.0) - abs(k - 12) * 0.3 + (2.0 if S.road_dist(cx, cy, 300.0) < 250.0 else 0.0)
                if best is None or score > best[0]:
                    best = (score, cx, cy)
            if best:
                break
        if best:
            S.add('campground', best[1], best[2], culture=camp.get(sid, {}).get('culture'), owner=sid, flags=['muster'], template='campground')

    # 7. Village satellites: mills (wheat, flax, barley) at the village's river (PLAN_LOOKS_FIDELITY_KCD2 section 4 item 3:
    #    a watermill stands on a bank, so a village without a river within MILL_RIVER m gets none), a working site by
    #    village type, shielings for herds.
    import river_data
    try:
        rlines, _ = river_data.network(G, STEP, Tr.shape[0], scale=scale, naval=True, log=lambda *a: None)
        rpts = np.concatenate([np.asarray(r['pts'], np.float64) for r in rlines if len(r['pts']) > 1]) if rlines else np.zeros((0, 2))
    except Exception as ex:   # noqa: BLE001 -- no river data: mills fall back to the old ring
        log(f'rivers not read for the mills ({type(ex).__name__}: {ex})')
        rpts = np.zeros((0, 2))
    for sid, p in sorted(places.items()):
        if p['kind'] != 'village':
            continue
        c = camp.get(sid, {})
        vt, cult = c.get('vtype') or '', c.get('culture') or 'empire'
        want = []
        if vt in MILLS and TEMPLATES['mill'].get(cult):
            placed_mill = False
            if len(rpts):
                d = np.hypot(rpts[:, 0] - p['x'], rpts[:, 1] - p['y'])
                for k in np.argsort(d)[:60]:
                    if d[k] > MILL_RIVER or d[k] < p['outer'] + 60.0:
                        continue
                    # The mill 14 m off the river's centre line, on the village's side (wild_build snaps the wheel onto the bank).
                    ux, uy = (p['x'] - rpts[k, 0]) / d[k], (p['y'] - rpts[k, 1]) / d[k]
                    x, y = rpts[k, 0] + ux * 14.0, rpts[k, 1] + uy * 14.0
                    if S.ok('mill', x, y):
                        S.add('mill', x, y, math.degrees(math.atan2(y - p['y'], x - p['x'])), culture=cult, owner=sid, flags=['village', vt, 'river'],
                              template=TEMPLATES['mill'][cult])
                        placed_mill = True
                        break
            if not placed_mill and MILLS_MORE[0] and cult in WINDMILL_CULTURES:
                best = None
                for r in np.arange(p['outer'] + 80.0, 900.0, 40.0):
                    for an in np.linspace(0, 2 * math.pi, 16, endpoint=False):
                        x, y = p['x'] + r * math.cos(an), p['y'] + r * math.sin(an)
                        if S.ok('mill', x, y):
                            v = S.g.h(x, y) - 0.01 * r + (10.0 if S.road_dist(x, y, 151.0) <= 150.0 else 0.0)
                            if best is None or v > best[0]:
                                best = (v, x, y)
                if best:
                    S.add('mill', best[1], best[2], math.degrees(math.atan2(best[2] - p['y'], best[1] - p['x'])), culture=cult, owner=sid, flags=['village', vt],
                          template='windmill')
                    placed_mill = True
            if not placed_mill:
                S.rejected['mill_no_river'] += 1
        if vt in WORK and rng.random() < 0.65:
            want.append(('working_site', 400.0, 900.0, WORK[vt]))
        if vt in HERDS and TEMPLATES['shieling'].get(cult):
            want.append(('shieling', 800.0, 1800.0, TEMPLATES['shieling'][cult]))
        for kind, r0, r1, tpl in want:
            placed = False
            for tries in range(24):
                a = rng.uniform(0, 2 * math.pi)
                r = rng.uniform(r0, r1) + p['outer']
                x, y = p['x'] + math.cos(a) * r, p['y'] + math.sin(a) * r
                if kind == 'shieling':
                    x, y = ground.highest_near(x, y, 250.0)
                if S.ok(kind, x, y):
                    S.add(kind, x, y, math.degrees(a), culture=cult, owner=sid, flags=['village', vt], template=tpl)
                    placed = True
                    break
            if not placed:
                S.rejected[f'{kind}_unplaced'] += 1

    # 8. Hill landmarks: prominent hilltops (local maxima on a 200 m grid, 15 m above the ring 300 m round) away from
    #    roads and settlements; ~100. 9. Hermitages on remote land (> 1.5 km from any settlement), ruins on hills,
    #    more inside the Empire.
    hill = []
    gstep = 200.0
    size = H.shape[0] * hstep
    for gx in np.arange(gstep, size - gstep, gstep):
        for gy in np.arange(gstep, size - gstep, gstep):
            x, y = ground.highest_near(gx, gy, gstep / 2)
            z = ground.h(x, y)
            if z < sea + 5:
                continue
            ring = [ground.h(x + math.cos(a) * 300.0, y + math.sin(a) * 300.0) for a in np.linspace(0, 2 * math.pi, 12, endpoint=False)]
            prom = z - max(ring)
            if prom > 10.0:
                hill.append((prom, x, y))
    hill.sort(reverse=True)
    landmarks = ruins = hermitages = 0
    for prom, x, y in hill:
        _, ds = S.nearest(x, y)
        cult = S.culture_at(x, y)
        if ruins < 60 and (cult == 'empire' or rng.random() < 0.35) and ds > 800.0 and S.ok('ruin', x, y, min_to_same=1500.0):
            S.add('ruin', x, y, rng.uniform(0, 360), culture=cult, flags=['hill'])
            ruins += 1
        elif landmarks < 100 and ds > 500.0 and S.ok('landmark', x, y, min_to_same=1200.0):
            S.add('landmark', x, y, rng.uniform(0, 360), culture=cult, flags=['hill'])
            landmarks += 1
    for tries in range(4000):
        if hermitages >= 18:
            break
        x, y = rng.uniform(500, size - 500), rng.uniform(500, size - 500)
        _, ds = S.nearest(x, y)
        cult = S.culture_at(x, y)
        if ds > 1500.0 and TEMPLATES['hermitage'].get(cult) and S.ok('hermitage', x, y, min_to_same=3000.0):
            S.add('hermitage', x, y, rng.uniform(0, 360), culture=cult, flags=['remote'])
            hermitages += 1

    # 10. Tolls at bridges within 1 km of a fort or castle on a trunk road.
    strong = [(r['x'], r['y']) for r in S.rows if r['kind'] == 'fort'] + [(cx, cy) for cx, cy, _ in castles]
    for bx, by in bridges:
        if S.road_dist(bx, by, 80.0) > 60.0:
            continue
        if not any(math.hypot(bx - sx, by - sy) < 1000.0 for sx, sy in strong):
            continue
        for a in np.linspace(0, 2 * math.pi, 8, endpoint=False):
            tx, ty = bx + math.cos(a) * 30.0, by + math.sin(a) * 30.0
            if S.ok('toll', tx, ty, min_to_same=600.0):
                S.add('toll', tx, ty, math.degrees(a), flags=['road', 'bridge'])
                break
    worship(S, ground, camp)
    return S, legs, crossings


# R-134: the countryside's worship by the settlements that keep it, last of all (so no earlier site moves). Every site has its
# settlement as its cause; none is random.
CHURCH_CULTURES, CHURCH_OUT, CHURCH_APART, CHURCH_R = ('vlandia', 'empire', 'sturgia', 'nord'), 450.0, 3500.0, 14.0
MUSALLA_OUT, MUSALLA_R = 900.0, 32.0
HIGH_SHRINE = dict(aserai=('shrine', '*', 600.0, 2500.0), khuzait=('hermitage', 'spirit_shrine', 800.0, 3000.0))
VARDA_NEAR, VARDA_APART = 1500.0, 800.0


def _toward(S, sid, p):
    """The place a settlement's people walk to: its bound town or castle, else the nearest town or castle."""
    b = S.places.get(S.camp.get(sid, {}).get('bound') or '')
    if b:
        return b
    best, bd = None, 1e18
    for k, q in S.places.items():
        if q['kind'] in ('town', 'castle') and k != sid:
            d = math.hypot(q['x'] - p['x'], q['y'] - p['y'])
            if d < bd:
                best, bd = q, d
    return best


def _on_the_way(S, kind, p, to, out, radius, min_to_same):
    """The first spot that stands, out m from p toward to (then 30 and 60 degrees either side, then 1.4 x out)."""
    a0 = math.atan2(to['y'] - p['y'], to['x'] - p['x']) if to else 0.0
    for o in (out, out * 1.4):
        for da in (0.0, 0.52, -0.52, 1.05, -1.05):
            x, y = p['x'] + math.cos(a0 + da) * o, p['y'] + math.sin(a0 + da) * o
            if S.ok(kind, x, y, min_to_same=min_to_same, radius=radius):
                return x, y, math.degrees(a0 + da)
    return None


def worship(S, ground, camp):
    """Parish churches (a village of a church-building culture, on its way to its town, one in CHURCH_APART m), an Aserai town's
    musalla mosque with its minaret outside it, a saint's qubba and a Khuzait spirit shrine on a village's high ground, and a
    Nord town's or castle's varda on its highest ground."""
    n = dict(church=0, musalla=0, shrine=0, varda=0)
    for sid in sorted(S.places):
        p = S.places[sid]
        cul = camp.get(sid, {}).get('culture', '')
        if p['kind'] == 'village' and cul in CHURCH_CULTURES:
            at = _on_the_way(S, 'hermitage', p, _toward(S, sid, p), CHURCH_OUT, CHURCH_R, None)
            if at and all(math.hypot(r['x'] - at[0], r['y'] - at[1]) >= CHURCH_APART for r in S.rows if r['template'] == 'parish_church'):
                S.add('hermitage', at[0], at[1], at[2] + 90.0, culture=cul, owner=sid, flags=['parish', sid], template='parish_church',
                      radius=CHURCH_R)
                n['church'] += 1
        if p['kind'] == 'town' and cul == 'aserai':
            at = _on_the_way(S, 'hermitage', p, _toward(S, sid, p), MUSALLA_OUT + p.get('outer', 0.0), MUSALLA_R, None)
            if at:
                S.add('hermitage', at[0], at[1], at[2], culture=cul, owner=sid, flags=['musalla', sid], template='musalla', radius=MUSALLA_R)
                n['musalla'] += 1
        if p['kind'] == 'village' and cul in HIGH_SHRINE:
            kind, tpl, near, apart = HIGH_SHRINE[cul]
            hx, hy = ground.highest_near(p['x'], p['y'], near)
            if S.ok(kind, hx, hy, min_to_same=apart):
                S.add(kind, hx, hy, math.degrees(math.atan2(p['y'] - hy, p['x'] - hx)), culture=cul, owner=sid, flags=['high', sid],
                      template=None if tpl == '*' else tpl)
                n['shrine'] += 1
        if p['kind'] in ('town', 'castle') and cul == 'nord':
            hx, hy = ground.highest_near(p['x'], p['y'], VARDA_NEAR)
            if S.ok('beacon', hx, hy, min_to_same=VARDA_APART):
                S.add('beacon', hx, hy, culture='nord', owner=sid, flags=['varda', sid], template='vardha')
                n['varda'] += 1
    return n


# ---------------------------------------------------------------------------------------------------------------- outputs

def report(S, legs, crossings, out, sea):
    rows = S.rows
    g = S.g
    lines = [f'wilderness sites: {len(rows)} ({len(legs)} legs, {len(crossings)} frontier crossings or passes)']
    by = defaultdict(lambda: defaultdict(int))
    for r in rows:
        by[r['kind']][r['culture']] += 1
    for kind in sorted(by):
        lines.append(f'  {kind:13s} {sum(by[kind].values()):4d}  ' + ', '.join(f'{c} {n}' for c, n in sorted(by[kind].items())))
    fail = []
    for r in rows:
        if not g.dry(r['x'], r['y']):
            fail.append(f"{r['id']} on water")
        if g.slope_at(r['x'], r['y'], r['radius']) > MAX_SLOPE + (10.0 if r['kind'] in ('tower', 'beacon', 'landmark', 'ruin') else 0.0):
            fail.append(f"{r['id']} slope {g.slope_at(r['x'], r['y'], r['radius']):.0f} deg")
        for sid, p in S.places.items():
            if p['kind'] != 'hideout' and math.hypot(p['x'] - r['x'], p['y'] - r['y']) < p['outer'] + r['radius']:
                fail.append(f"{r['id']} inside {sid}")
    # Spacing: nearest same-kind neighbour per kind.
    for kind in ('inn', 'tower', 'fort', 'campground'):
        pts = [(r['x'], r['y']) for r in rows if r['kind'] == kind]
        if len(pts) > 1:
            P = np.array(pts)
            d = np.sqrt(((P[:, None, :] - P[None, :, :]) ** 2).sum(-1))
            np.fill_diagonal(d, np.inf)
            nn = d.min(1)
            lines.append(f'  spacing {kind}: nearest same kind median {np.median(nn):.0f} m, min {nn.min():.0f} m')
    tw = [r for r in rows if r['kind'] in ('tower', 'beacon')]
    if tw:
        los = 0
        pairs = 0
        for r in tw:
            if r['kind'] != 'beacon':
                continue
            pairs += 1
            prev = min((o for o in tw if o is not r), key=lambda o: math.hypot(o['x'] - r['x'], o['y'] - r['y']))
            los += g.line_of_sight((r['x'], r['y']), (prev['x'], prev['y']))
        if pairs:
            lines.append(f'  beacons in line of sight of their nearest tower or beacon: {los} of {pairs}')
    lines.append(f'  rejected spots: ' + ', '.join(f'{k} {v}' for k, v in sorted(S.rejected.items())))
    lines.append(f'  gate: {"PASS" if not fail else "FAIL"} ({len(fail)} problems{": " + "; ".join(fail[:10]) if fail else ""})')
    open(out, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    return lines, not fail


def write_tsv(S, path):
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# id\tkind\tculture\towner\tx\ty\tz\theading_deg\tradius\tflags\ttemplate\n')
        for r in sorted(S.rows, key=lambda r: r['id']):
            fh.write(f"{r['id']}\t{r['kind']}\t{r['culture']}\t{r['owner']}\t{r['x']:.1f}\t{r['y']:.1f}\t{r['z']:.2f}\t{r['heading']:.1f}\t"
                     f"{r['radius']:.0f}\t{','.join(r['flags'])}\t{r['template']}\n")


def preview(S, segs, path, size_m):
    from PIL import Image, ImageDraw
    px = 2048
    k = px / size_m
    img = Image.new('RGB', (px, px), (226, 214, 188))
    dr = ImageDraw.Draw(img)
    for s in segs:
        dr.line([(x * k, px - y * k) for x, y in s['pts'][::4]], fill=(150, 120, 90) if s['tier'] < 3 else (190, 170, 140), width=1)
    for p in S.places.values():
        r = max(2, p['outer'] * k)
        col = (60, 60, 60) if p['kind'] != 'hideout' else (150, 40, 40)
        dr.ellipse([p['x'] * k - r, px - p['y'] * k - r, p['x'] * k + r, px - p['y'] * k + r], outline=col)
    colours = dict(inn=(200, 30, 30), relay_post=(230, 120, 30), trading_post=(200, 160, 0), fort=(20, 20, 120), tower=(40, 80, 200),
                   beacon=(255, 80, 0), campground=(30, 130, 30), mill=(120, 80, 40), working_site=(100, 100, 100), shieling=(90, 150, 90),
                   landmark=(130, 0, 130), hermitage=(0, 130, 130), ruin=(80, 60, 60), toll=(0, 0, 0))
    for r in S.rows:
        c = colours.get(r['kind'], (0, 0, 0))
        x, y = r['x'] * k, px - r['y'] * k
        rr = 4 if r['kind'] in LARGE else 2
        dr.rectangle([x - rr, y - rr, x + rr, y + rr], fill=c)
    img.save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--cells', default='cells_naval_full')
    ap.add_argument('--out-dir', default='', help='write the sites, report and preview here, not into module_dir')
    ap.add_argument('--mills-more', action='store_true', help='windmills for grain villages with no river')
    a = ap.parse_args()
    MILLS_MORE[0] = a.mills_more
    S, legs, crossings = site(a.game_modules, a.module_dir, a.world, a.cells)
    od = a.out_dir or a.module_dir
    out = os.path.join(od, f'wilderness_sites_{a.world}.tsv')
    write_tsv(S, out)
    lines, ok = report(S, legs, crossings, os.path.join(od, f'wilderness_report_{a.world}.txt'), S.g.sea)
    _, segs, _ = read_world(a.module_dir, a.world)
    preview(S, segs, os.path.join(od, f'wilderness_preview_{a.world}.png'), S.g.H.shape[0] * S.g.hs)
    print('\n'.join(lines))
    print(f'wrote {out}')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
