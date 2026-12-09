"""The last two fixed spawner rows (R-132 M7 follow-up; spawners.tsv): Wayside.Prop (alive_wayside) and ShoreDressing.Dress
(alive_fishing_shore), ported for spawned.PORTS.

Wayside.Plan is ported in float32 (the game's Vec2 maths): every add, product, quotient and square root is rounded to a float,
which a double holds exactly for one operation, so f32() after each step gives the game's bits. The farthest-first choice is
decided by near-ties between road distances, so the Dijkstra (SortedSet order: distance, then node) is the game's too.

With the shipped profile (land_finds_from_state=1) and a world that has a land_places table, the plan puts nothing by the road
(pass 1 and 2 are skipped); the finds are the builder's shrines and the land's places, both Standing: no props of ours, but a
tale's props when its event is on (state). So on such a world the port places nothing, and says why.

The water the game reads (GetWaterLevelAtPosition) is the world's water field (water_field_query=1, shipped): SEA is native
(the sea level; its waves are not ported), DRY -10000, a river or lake its level. The ground's normal (GetNormalAt) is taken
from the drawn ground by central differences 2 m out: a find within a degree of its 0.86 bar may differ."""
import heapq
import math
import os
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))

TAB = chr(9)
_PK, _UN = struct.Struct('<f').pack, struct.Struct('<f').unpack
FMAX = 3.4028234663852886e38           # float.MaxValue


def f32(x):
    """x rounded to a float (one IEEE single operation's result, when x is a double's exact result of float operands)."""
    return _UN(_PK(x))[0]


def length(dx, dy):
    """Vec2.Length: (float)Math.Sqrt(x * x + y * y), each step a float."""
    return f32(math.sqrt(f32(f32(dx * dx) + f32(dy * dy))))


def sub(a, b):
    return (f32(a[0] - b[0]), f32(a[1] - b[1]))


def dist(a, b):
    d = sub(a, b)
    return length(d[0], d[1])


def i32(v):
    v &= 0xFFFFFFFF
    return v - (1 << 32) if v >= 1 << 31 else v


# Wayside's constants (Wayside.cs)
STEP, REACH, SETTLEMENT_REACH, RADIUS, GAP_MAX, SIDE = 50.0, 150.0, 400.0, 800.0, 1000.0, 14.0
GAP_TOLD, TELL_REACH, SETTLEMENT_CLEAR = 700.0, 20.0, 260.0
CLEAR_OF_NODE, CLEAR_OF_BUILT = 20.0, 30.0
COVERS = ('cwe_inn', 'cwe_alehouse', 'cwe_relay', 'cwe_trading_post', 'cwe_toll_booth', 'cwe_well_station', 'cwe_watchtower',
          'cwe_timber_keep', 'cwe_motte')
SHRINES = ('cwe_wayside_cross', 'cwe_idol', 'cwe_runestone', 'cwe_ovoo', 'cwe_standing_stone', 'cwe_chapel', 'cwe_zawiya')
KINDS = ('berries', 'camp', 'cart', 'trough', 'berries', 'camp')
NORMAL_Z, SETTLEMENT_HERE = 0.86, 250.0


def named(name, lst):
    return any(name == l or name.startswith(l + '_') for l in lst)


class Grid:
    """Wayside.Plan's 400 m point grids (Add / Within): Within is (o - p).Length <= range over the 3 x 3 cells."""

    def __init__(self, cell=400.0):
        self.cell, self.g = cell, {}

    def add(self, p):
        self.g.setdefault((math.floor(p[0] / self.cell), math.floor(p[1] / self.cell)), []).append(p)

    def within(self, p, rng):
        cx, cy = math.floor(p[0] / self.cell), math.floor(p[1] / self.cell)
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for o in self.g.get((cx + dx, cy + dy), ()):
                    if dist(o, p) <= rng:
                        return True
        return False


# ---------------------------------------------------------------------------------------------------------------- the roads

def rows(M, table, scene):
    p = os.path.join(M, f'{table}_{scene}.tsv')
    if not os.path.exists(p):
        return
    for l in open(p, encoding='utf-8-sig').read().splitlines():
        if l and l[0] != '#':
            yield l.split(TAB)


def coord(f, at):
    try:
        return (f32(float(f[at])), f32(float(f[at + 1])))
    except (ValueError, IndexError):
        return None


def load_net(M, scene):
    """RoadNetwork.Load in floats: nodes [dict(id, kind, pos or None, segs)] by id, segments [dict(tier, culture, flags, a, b, pts,
    length)]; positions less -MapToScene(0) (native_scene_map's cx0, cy0, as floats). None when the world has no road graph."""
    import grounds
    gp, npth = os.path.join(M, f'native_road_graph_{scene}.tsv'), os.path.join(M, f'native_road_nodes_{scene}.tsv')
    if not (os.path.exists(gp) and os.path.exists(npth)):
        return None
    ox, oy = grounds.window_origin(M, scene)
    org = (f32(ox), f32(oy))
    nodes = []
    for l in open(npth, encoding='utf-8').read().splitlines():
        f = l.split(TAB)
        if len(f) < 4:
            continue
        i = int(f[0])
        while len(nodes) <= i:
            nodes.append(None)
        nodes[i] = dict(id=i, kind=f[1], pos=sub((f32(float(f[2])), f32(float(f[3]))), org), segs=[])
    for i, n in enumerate(nodes):
        if n is None:
            nodes[i] = dict(id=i, kind='end', pos=None, segs=[])
    segs = []
    for l in open(gp, encoding='utf-8').read().splitlines():
        f = l.split(TAB)
        if len(f) < 8:
            continue
        pts = f[7].split()
        if len(pts) < 2:
            continue
        poly, ln = [], 0.0
        for k, t in enumerate(pts):
            x, y = t.split(',')
            poly.append(sub((f32(float(x)), f32(float(y))), org))
            if k > 0:
                ln = f32(ln + dist(poly[k], poly[k - 1]))
        tier = f[1].lstrip('T')
        a, b = int(f[5]), int(f[6])
        if a >= len(nodes) or b >= len(nodes):
            continue
        s = dict(i=len(segs), tier=int(tier) if tier.lstrip('-').isdigit() else 3, culture=f[2], flags=f[4], a=a, b=b, pts=poly,
                 length=ln, ferry='ferry' in f[4])
        segs.append(s)
        nodes[a]['segs'].append(s['i'])
        nodes[b]['segs'].append(s['i'])
    return nodes, segs


def speed(tier):
    return f32(1.20) if tier == 1 else f32(1.12) if tier == 2 else f32(1.06) if tier == 3 else 1.0


def route(nodes, segs, frm, to):
    """RoadNetwork.Route: Dijkstra by travel time (length / the tier's factor, floats), SortedSet order, stopping at `to`;
    ferries skipped. -> [segment index] or None."""
    if frm == to:
        return []
    n = len(nodes)
    d, via = [FMAX] * n, [-1] * n
    d[frm] = 0.0
    heap = [(0.0, frm)]
    while heap:
        D, N = heapq.heappop(heap)
        if D != d[N]:
            continue                                     # (a stale entry: SortedSet removed it)
        if N == to:
            break
        for si in nodes[N]['segs']:
            s = segs[si]
            if s['ferry']:
                continue
            o = s['b'] if s['a'] == N else s['a']
            nd = f32(D + f32(s['length'] / speed(s['tier'])))
            if nd >= d[o]:
                continue
            d[o], via[o] = nd, si
            heapq.heappush(heap, (nd, o))
    if via[to] < 0:
        return None
    out, cur = [], to
    while cur != frm:
        si = via[cur]
        out.append(si)
        cur = segs[si]['b'] if segs[si]['a'] == cur else segs[si]['a']
    return out[::-1]


def route_points(nodes, segs, frm, rt):
    pts, at = [nodes[frm]['pos']], frm
    for si in rt:
        s = segs[si]
        fwd = s['a'] == at
        P = s['pts']
        for k in range(1, len(P)):
            pts.append(P[k] if fwd else P[len(P) - 1 - k])
        at = s['b'] if fwd else s['a']
    return pts


def normal_of(pts, i):
    a, b = pts[min(i + 1, len(pts) - 1)], pts[max(i - 1, 0)]
    d = sub(a, b)
    L = length(d[0], d[1])
    return (f32(d[1] / L), f32(-d[0] / L)) if L > f32(0.001) else (1.0, 0.0)


# ---------------------------------------------------------------------------------------------------------------- Plan

def plan(M, scene, S, net=None):
    """Wayside.Plan -> (finds [dict(id, kind, culture, road, normal, along, standing, pass)], notes). The tales (TaleBook) are
    not assigned: which find has a tale only changes its props while the tale is told (state)."""
    from spawned import on
    net = net or load_net(M, scene)
    if net is None or not net[1]:
        return [], dict(no_roads=1)
    nodes, segs = net
    stops, towns, built, shrines = Grid(), Grid(), Grid(), []
    for f in rows(M, 'custom_assets', scene):
        p = coord(f, 1)
        if p is None:
            continue
        built.add(p)
        if named(f[0], COVERS):
            stops.add(p)
        elif named(f[0], SHRINES):
            stops.add(p)
            shrines.append(p)
    for f in rows(M, 'native_worksites', scene):
        p = coord(f, 1)
        if f and f[0] not in ('field', 'pasture') and p is not None:
            built.add(p)
    for f in rows(M, 'native_settlements', scene):
        p = coord(f, 2) if len(f) > 1 and f[1] in ('village', 'castle', 'town') else None
        if p is not None:
            towns.add(p)
    junctions = Grid()
    for n in nodes:
        if n['pos'] is not None:
            junctions.add(n['pos'])
        # (C#: an 'end' node the table skipped has Vec2.Invalid, far off every grid cell we test)

    def in_reach(p):
        return stops.within(p, REACH) or towns.within(p, SETTLEMENT_REACH)

    def clear_at(p):
        return not junctions.within(p, CLEAR_OF_NODE) and not built.within(p, CLEAR_OF_BUILT)

    index, pos, normal, culture, links = {}, [], [], [], []

    def key(p):
        return (round(f32(p[0] * 10.0)), round(f32(p[1] * 10.0)))     # Math.Round: to even, as Python's round

    def node_at(p, nrm, c):
        k = key(p)
        if k in index:
            return index[k]
        i = len(pos)
        index[k] = i
        pos.append(p)
        normal.append(nrm)
        culture.append(c)
        links.append([])
        return i

    for s in segs:
        P = s['pts']
        prev, since = -1, 0.0
        for i in range(len(P)):
            if i > 0:
                since = f32(since + dist(P[i], P[i - 1]))
            if i != 0 and i != len(P) - 1 and since < STEP:
                continue
            nd = node_at(P[i], normal_of(P, i), s['culture'])
            if prev >= 0 and prev != nd:
                links[nd].append((prev, since))
                links[prev].append((nd, since))
            prev, since = nd, 0.0

    count = len(pos)
    D = [FMAX] * count
    heap = []
    for i in range(count):
        if in_reach(pos[i]):
            D[i] = 0.0
            heap.append((0.0, i))
    heapq.heapify(heap)

    def relax():
        while heap:
            d0, n0 = heapq.heappop(heap)
            if d0 != D[n0]:
                continue                                 # (stale: SortedSet removed it)
            for to, ln in links[n0]:
                d = f32(d0 + ln)
                if d >= D[to]:
                    continue
                D[to] = d
                heapq.heappush(heap, (d, to))

    relax()
    chosen = []

    def choose(nd):
        chosen.append(nd)
        D[nd] = 0.0
        heapq.heappush(heap, (0.0, nd))
        relax()

    clear = np.array([clear_at(p) for p in pos], bool)
    table = os.path.exists(os.path.join(M, f'land_places_{scene}.tsv')) and any(True for _ in rows(M, 'land_places', scene))
    from_state = on(S, 'land_finds_from_state') and table
    while not from_state:
        a = np.array(D, np.float64)
        cand = np.where(clear & (a != FMAX), a, -1.0)
        far = int(np.argmax(cand)) if count else -1        # (the first of the greatest: the C# scan's strict >)
        if far < 0 or not cand[far] > RADIUS:
            break
        choose(far)
    if not from_state:
        for i in range(count):
            if clear[i] and D[i] == FMAX:
                choose(i)
    pass1 = len(chosen)

    found = Grid()
    for c in chosen:
        found.add(pos[c])
    told = on(S, 'alive_wayside_told_cover', 1)
    gap_max = GAP_TOLD if told else GAP_MAX
    shrine_grid = Grid()
    for p in shrines:
        shrine_grid.add(p)

    def covered(p):
        if told:
            return found.within(p, TELL_REACH) or shrine_grid.within(p, TELL_REACH)
        return in_reach(p) or found.within(p, REACH)

    def fits(p):
        return clear_at(p) and (not told or not towns.within(p, SETTLEMENT_CLEAR))

    gates = [n for n in nodes if n['kind'].startswith('gate:town_') and not n['kind'].endswith('_port')]
    names = [g['kind'][5:] for g in gates]
    if len(set(names)) != len(names):
        # Enumerable.ToDictionary throws on a second gate of one town, and the plan with it: no finds at all.
        dup = sorted({x for x in names if names.count(x) > 1})
        return [], dict(plan_throws=f'two gates of {", ".join(dup)}: ToDictionary throws, Wayside has no plan')
    by_name = dict(zip(names, gates))
    pairs = set()
    for g, gn in zip(gates, names):
        others = [(o, on_) for o, on_ in zip(gates, names) if o is not g]
        others.sort(key=lambda t: f32(f32(f32(t[0]['pos'][0] - g['pos'][0]) ** 2) + f32(f32(t[0]['pos'][1] - g['pos'][1]) ** 2)))
        for o, on_ in others[:2]:
            pairs.add(gn + '|' + on_ if gn < on_ else on_ + '|' + gn)        # (ordinal: the ids are ASCII)
    if from_state:
        pairs = set()
    for pair in sorted(pairs):
        a, b = pair.split('|')
        frm, to = by_name[a]['id'], by_name[b]['id']
        rt = route(nodes, segs, frm, to)
        if rt is None:
            continue
        pts = route_points(nodes, segs, frm, rt)

        def put(i):
            k = key(pts[i])
            nd = index[k] if k in index else node_at(pts[i], normal_of(pts, i), None)
            chosen.append(nd)
            found.add(pts[i])

        gap = f32(gap_max / 2.0) if told else 0.0
        last_fit, since_fit = -1, 0.0
        for i in range(1, len(pts)):
            st = dist(pts[i], pts[i - 1])
            gap = f32(gap + st)
            since_fit = f32(since_fit + st)
            if covered(pts[i]):
                gap, last_fit = 0.0, -1
                continue
            if told and towns.within(pts[i], SETTLEMENT_CLEAR):
                if gap >= gap_max / 2.0 and last_fit >= 0:
                    put(last_fit)
                    gap, last_fit = since_fit, -1
                continue
            ft = fits(pts[i])
            if gap >= gap_max and ft:
                put(i)
                gap, last_fit = 0.0, -1
                continue
            if ft:
                last_fit, since_fit = i, 0.0
    pass2 = len(chosen) - pass1

    finds = []
    for k, nd in enumerate(chosen):
        p = pos[nd]
        h = i32(i32(int(p[0]) * 73856093) ^ i32(int(p[1]) * 19349663))
        nrm = normal[nd]
        finds.append(dict(id=f'w_{int(p[0])}_{int(p[1])}', kind=KINDS[(h & 0x7FFFFFFF) % len(KINDS)], culture=culture[nd], road=p,
                          normal=nrm, along=(nrm[1], f32(-nrm[0])), standing=False, pass_=1 if k < pass1 else 2))
    for p in shrines:
        # (C#: unless Places already has one within 30 m; Standing either way: no props of ours)
        finds.append(dict(id=f'w_{int(p[0])}_{int(p[1])}', kind='shrine', culture=None, road=p, normal=(1.0, 0.0), along=(0.0, 1.0),
                          standing=True, pass_=0))
    # shrines: before the game drops those Places already has within 30 m (vc11: 39 here, 24 in the game's log); no props either way
    notes = dict(samples=count, pass1=pass1, pass2=pass2, shrines=len(shrines), told_cover=int(bool(told)))
    if from_state:
        notes['from_state'] = 'land_finds_from_state with a land_places table: no finds put by the road (the land\'s places: no props of ours)'
    return finds, notes


# ---------------------------------------------------------------------------------------------------------------- the water

class Water:
    """GetWaterLevelAtPosition through the water field (water_field_query=1): SEA -> the sea level (native; no waves), DRY ->
    -10000, else the field's level. A world with no field: the sea level everywhere (native)."""

    def __init__(self, M, scene):
        import grounds
        import water as wmod
        self.sea = grounds.sea_level(M, scene)
        self.rd = wmod.field(M, scene)

    def level(self, x, y):
        if self.rd is None:
            return self.sea
        import water_field as wf
        cls, lv = self.rd.at_scene(x, y)
        if cls == wf.SEA or lv is None:
            return self.sea
        return lv


def h1(ground_at, x, y):
    return float(ground_at(np.array([x], float), np.array([y], float))[0])


def normal_z(ground_at, x, y, h=2.0):
    g = ground_at(np.array([x + h, x - h, x, x], float), np.array([y, y, y + h, y - h], float))
    gx, gy = (g[0] - g[1]) / (2 * h), (g[2] - g[3]) / (2 * h)
    return 1.0 / math.sqrt(1.0 + gx * gx + gy * gy)


def campaign_scene(M, scene):
    """Recognition.Nearest's settlements (towns, castles, villages of the campaign) in scene metres: [(id, x, y)]."""
    import spawned
    out = []
    for sid, c in spawned.campaign_settlements().items():
        if c['pos'][0] is None or not sid.startswith(('town_', 'castle_', 'village_')):
            continue
        # (hideouts and the like are not IsTown / IsCastle / IsVillage; the ids say which, as the campaign's own do)
        x, y = spawned.map_to_scene(M, scene, c['pos'])
        out.append((sid, x, y))
    return out


def settlement_here(sets, x, y):
    """Law.SettlementHere outside a settlement's visit area: the nearest campaign settlement, if within 250 m."""
    best, bd = None, float('inf')
    for sid, sx, sy in sets:
        d = (sx - x) ** 2 + (sy - y) ** 2
        if d < bd:
            best, bd = sid, d
    return best if best is not None and math.sqrt(bd) < SETTLEMENT_HERE else None


# ---------------------------------------------------------------------------------------------------------------- Lay

def lay(f, to_road):
    """Wayside.Lay for a find with no tale told now: (prefab, x, y, yaw) offsets in world axes from f.At (Prop adds them unturned)."""
    import rng
    R = rng.Random(rng.string_hash(f['id']))
    yaw = f32(f32(math.atan2(to_road[1], to_road[0])) - f32(math.pi / 2))
    k = f['kind']
    if k == 'cart':
        return [(('bd_cartbroken_a', 'bd_cartbroken_b', 'bd_cartbroken_c', 'bd_cartbroken_d')[R.next(4)], 0.0, 0.0, yaw),
                ('bd_sack_a', 2.2, 1.2, f32(yaw + f32(1.1))), ('bd_sack_b', 2.6, -0.8, f32(yaw + f32(2.4)))]
    if k == 'camp':
        return [('bd_sack_heap_a', 0.0, 0.0, yaw), ('bd_log_and_axe', 2.4, 0.6, f32(yaw + f32(0.7))), ('bd_barrel_a', -1.8, 1.0, yaw)]
    if k == 'trough':
        return [('bd_trough_a', 0.0, 0.0, yaw), ('bd_barrel_a', 2.0, 0.4, yaw)]
    out = [('shrub_b', 0.0, 0.0, yaw)]
    for _ in range(3):
        a = R.next_double() * math.pi * 2
        d = 1.4 + R.next_double() * 1.8
        out.append(('shrub_b', f32(math.cos(a) * d), f32(math.sin(a) * d), f32(a)))
    return out


def wayside(M, scene, S, ground_at, net=None, water=None, sets=None):
    """Wayside.PlaceFind for every planned find with no tale on (the plan's own look): 14 m off the road on this side, the other,
    then 30 m along either way; not on water (level over ground - 0.5), a slope (normal z under 0.86) or a settlement's ground
    (250 m). Standing finds (shrines, the land's places) get no props of ours; a tale's look and what a tale's end left are
    state (not ported)."""
    from spawned import on, yaw_frame
    if not on(S, 'alive_wayside'):
        return [], {'off': 1}
    finds, notes = plan(M, scene, S, net)
    water = water or Water(M, scene)
    sets = sets if sets is not None else campaign_scene(M, scene)
    out, dropped, placed, seen = [], 0, 0, {}
    for f in finds:
        if f['standing']:
            continue
        ok = False
        for al in (0.0, 30.0, -30.0):
            for side in (1, -1):
                x = f['road'][0] + f['along'][0] * al + f['normal'][0] * (SIDE * side)
                y = f['road'][1] + f['along'][1] * al + f['normal'][1] * (SIDE * side)
                g = h1(ground_at, x, y)
                w = water.level(x, y)
                if w > -1000 and w > g - 0.5:
                    continue
                if normal_z(ground_at, x, y) < NORMAL_Z:
                    continue
                if settlement_here(sets, x, y) is not None:
                    continue
                for pf, dx, dy, yaw in lay(f, (-f['normal'][0] * side, -f['normal'][1] * side)):
                    px, py = x + dx, y + dy
                    k = seen[f['id']] = seen.get(f['id'], -1) + 1      # (a node chosen twice is two finds, as in the game)
                    out.append(dict(prefab=pf, M=yaw_frame(px, py, h1(ground_at, px, py), yaw), key=f"{f['id']}/{k}",
                                    owner=f['id'], spawner='Wayside', note=f"{f['kind']} (pass {f['pass_']})"))
                ok = True
                break
            if ok:
                break
        if ok:
            placed += 1
        else:
            dropped += 1
    notes.update(finds=len(finds), placed=placed, dropped=dropped)
    return out, notes


# ---------------------------------------------------------------------------------------------------------------- ShoreDressing

SHORE_KIT = ('fish_smoker_a', 'fishnet_a', 'hut_b_fishing', 'merchandise_fish_barrel_a', 'fishnet_b', 'merchandise_fish_barrel_a')
SHORE_RANGE = 220.0


def fishing_villages():
    """The campaign's villages whose VillageType id has 'fish' in it (settlements.xml village_type; War Sails' file first)."""
    import kit
    for mod in ('NavalDLC', 'SandBox'):
        p = os.path.join(kit.GAME, mod, 'ModuleData', 'settlements.xml')
        if not os.path.exists(p):
            continue
        out = []
        for e in ET.parse(p).getroot().iter('Settlement'):
            v = e.find('Components/Village')
            vt = (v.get('village_type') or '') if v is not None else ''
            if 'fish' in vt.replace('VillageType.', '').lower():
                out.append(e.get('id'))
        return out
    return []


def water_edge(ground_at, water, p, rng_=SHORE_RANGE):
    """Fishing.WaterEdge: 16 ways, every 2 m to the range; the nearest first water whose step before is land. -> (bank, toWater)."""
    best, bank, tw = FMAX, None, None
    steps = int(rng_ // 2)
    for a in range(16):
        d = (f32(math.cos(a * math.pi / 8)), f32(math.sin(a * math.pi / 8)))
        rs = [f32(2.0 * (k + 1)) for k in range(steps)]
        xs = np.array([f32(p[0] + f32(d[0] * r)) for r in rs])
        ys = np.array([f32(p[1] + f32(d[1] * r)) for r in rs])
        gs = ground_at(xs, ys)
        prev = p
        for k, r in enumerate(rs):
            w = water.level(float(xs[k]), float(ys[k]))
            if w > -1000 and w > gs[k] + 0.3:
                pg = h1(ground_at, prev[0], prev[1])
                pw = water.level(prev[0], prev[1])
                if r < best and not (pw > -1000 and pw > pg + 0.3):
                    best, bank, tw = r, prev, d
                break
            prev = (float(xs[k]), float(ys[k]))
    return bank, tw


def shore(M, scene, S, ground_at, water=None, villages=None):
    """ShoreDressing.Dress for each fishing village of the world (dressed within 400 m): the bank by Fishing.WaterEdge within 220 m
    of its campaign position; Random(id.GetHashCode()); six props 1.5 + (i % 3) * 1.2 m back from the water and (i - 2.5) * 4.5 m
    along the bank, turned to the water +- 0.3 rad, at the drawn ground."""
    import rng
    import spawned
    import water as wmod
    if not spawned.on(S, 'alive_fishing_shore'):
        return [], {'off': 1}
    water = water or Water(M, scene)
    size = wmod.window_size(M, scene)
    camp = spawned.campaign_settlements()
    out, n, no_edge, outside = [], 0, [], 0
    for vid in (villages if villages is not None else fishing_villages()):
        c = camp.get(vid)
        if c is None or c['pos'][0] is None:
            continue
        v = spawned.map_to_scene(M, scene, c['pos'])
        v = (f32(v[0]), f32(v[1]))
        if size is not None and not (0 <= v[0] <= size and 0 <= v[1] <= size):
            outside += 1
            continue
        bank, tw = water_edge(ground_at, water, v)
        if bank is None:
            no_edge.append(vid)
            continue
        along = (f32(-tw[1]), tw[0])                       # Vec2.LeftVec
        R = rng.Random(rng.string_hash(vid))
        for i, pf in enumerate(SHORE_KIT):
            back, sd = f32(1.5 + f32((i % 3) * f32(1.2))), f32((i - 2.5) * 4.5)
            x = f32(f32(bank[0] - f32(tw[0] * back)) + f32(along[0] * sd))
            y = f32(f32(bank[1] - f32(tw[1] * back)) + f32(along[1] * sd))
            yaw = f32(f32(math.atan2(tw[1], tw[0])) + f32((R.next_double() - 0.5) * f32(0.6)))
            out.append(dict(prefab=pf, M=spawned.yaw_frame(x, y, h1(ground_at, x, y), yaw), key=f'{vid}/shore/{i}', owner=vid,
                            spawner='ShoreDressing', note=''))
        n += 1
    return out, dict(villages=n, no_water_edge=len(no_edge), outside=outside)
