"""Roads between the settlements of a native scene (ROADS_DESIGN.md R1): a tiered network over the campaign's walkable
ground, built from the game's own links.

Links, routed in this order (higher tiers first, so lower ones merge onto them):
  T1 highway     Empire town-town / town-castle neighbour pairs, cross-border pairs with an Empire town, Empire ports;
  T2 trade road  the other native fortification neighbour pairs (settlements_distance_cache_Default.bin), other ports;
  T3 track       each village to its bound town or castle.
Afterwards a link is flagged by what its route crosses: caravan (>= 50 % Desert/Dune/Steppe ground, Aserai and
Khuzait), pass (it needed a steeper grade or runs over campaign Mountain faces), forest (>= 40 % Forest faces), and
bridge / ford crossings.

Cost (per metre of a step of length l and rise dh, g = |dh| / l): l * ground * (1 + 4 (g / g_max)^4), impassable
above 2 g_max (g_max per tier: switchbacks appear on their own), on a 16-neighbour stencil (the 8 plus knight moves).
Ground: the campaign face type -- Plain/Steppe 1, Desert/Dune 1.15, Forest 1.4, Mountain x6 (soft: mountain-locked
villages still get a track); River, NonNavigableRiver, lakes, cliffs and the sea are walls except UnderBridge cells (the
native bridge decks) and, for tracks only, NonNavigableRiver as a ford (x8). Campaign sea or lake the world's ground stands
over (a settlement's ring lifted it) is land, except, with --road-coast-aware (D149), campaign sea outside the settlements'
own ground: the coast lowers it after the roads (sunk_by_coast). Settlement footprints and hideout spots
(99, never road ends) are obstacles. Cells already on a road of the same or higher tier cost x0.6, so routes converge.
Routing: A* on a 100 m grid, then at full height resolution inside a corridor around that path.

The routes become one graph: where a route rides an existing road the road takes the higher tier, junctions where
they meet or part. Segments are smoothed (Chaikin), resampled to 4 m, laid into the heights per tier (smoothed
profile, cut/fill limit) and returned as polylines with their tier for the ground painter.

Outputs (build_native_scene): native_roads_<scene>.tsv (plain polylines, as before), native_road_graph_<scene>.tsv,
native_road_nodes_<scene>.tsv and road_tier_<scene>.png (tier per 25 m cell in map coordinates, map x scale).
"""
import heapq
import math
import os
import time

import numpy as np

# Legacy constants (native_ground.road_mask's default width, the old single-tier laying).
WIDTH = 3.5
SHOULDER = 7.0
MAX_CUT = 1.0

COARSE = 100.0        # m, first pass grid
GRADE_SMOOTH = 1      # cells: a 3x3 (~38 m) window: grades are measured on heights smoothed this much (the laid profile is smooth;
                      # cell-to-cell micro relief on plain land already reaches a highway's 8 %)
CORRIDOR = 260.0      # m each side of the coarse path searched at full resolution
REUSE = 0.6
END_OUT = 30.0        # m beyond a settlement's footprint where its road ends

# Per tier: half carriageway, half worked corridor (flattened), sustained grade, cut/fill, profile window, terrain
# weight. T1 adds a paved core (road_paved) inside gravel margins.
TIERS = {
    1: dict(name='highway', half=3.5, corridor=5.5, gmax=0.08, cut=2.5, window=150.0, weight=1.0),
    2: dict(name='trade', half=2.0, corridor=4.5, gmax=0.10, cut=1.5, window=80.0, weight=0.8),
    3: dict(name='track', half=1.4, corridor=2.5, gmax=0.14, cut=0.5, window=40.0, weight=0.5),
}
PASS_EXTRA = 0.04     # grade allowance for a pass (T5) when the tier's grade finds no way
PAVED_HALF = 2.5      # T1 paved core half width (5 m) inside 1 m gravel margins

T_ = dict(Plain=1, Desert=2, Snow=3, Forest=4, Steppe=5, Fording=6, Mountain=7, Lake=8, Water=10, River=11, Canyon=13,
          RuralArea=14, Swamp=15, Dune=16, Bridge=17, CoastalSea=18, OpenSea=19, Beach=20, Cliff=21, NonNavigableRiver=22,
          LandRestriction=23, SeaRestriction=24, UnderBridge=25)
GROUND = {T_['Plain']: 1.0, T_['Steppe']: 1.0, T_['Desert']: 1.15, T_['Dune']: 1.15, T_['Forest']: 1.4, T_['Snow']: 1.2,
          T_['Swamp']: 1.3, T_['Beach']: 1.2, T_['Fording']: 1.3, T_['RuralArea']: 0.95, T_['Bridge']: 1.0,
          T_['UnderBridge']: 1.0, T_['Mountain']: 6.0}
FORD = 8.0
WET, WET_REACH = 1.2, 150.0        # T1/T2 near campaign rivers (keeps highways on the drier valley sides)
BORDER, BORDER_REACH = 1.3, 120.0  # near a culture border, except on the native cross-border neighbour links
HIDEOUT_WALL, HIDEOUT_RING = 120.0, 260.0

# 16-neighbour stencil: (dx, dy, length in cells, cells the step passes through besides its ends)
STENCIL = [(1, 0, 1.0, ()), (-1, 0, 1.0, ()), (0, 1, 1.0, ()), (0, -1, 1.0, ()),
           (1, 1, 1.4142, ()), (1, -1, 1.4142, ()), (-1, 1, 1.4142, ()), (-1, -1, 1.4142, ())]
for _dx, _dy in ((2, 1), (1, 2), (-2, 1), (-1, 2), (2, -1), (1, -2), (-2, -1), (-1, -2)):
    _mid = ((int(math.copysign(1, _dx)) if abs(_dx) == 2 else 0, 0), (int(math.copysign(1, _dx)), int(math.copysign(1, _dy))))
    if abs(_dy) == 2:
        _mid = ((0, int(math.copysign(1, _dy))), (int(math.copysign(1, _dx)), int(math.copysign(1, _dy))))
    STENCIL.append((_dx, _dy, math.hypot(_dx, _dy), _mid))


def sunk_by_coast(T, keep):
    """The cells rivers.coast_fix lowers to the sea - 1.5 m after the roads are routed and laid: campaign CoastalSea and
    OpenSea outside keep (its lock, the settlements' own ground). Where they stand over the sea, a settlement's ring lifted
    them; a road routed there ends under the sea (D149: village_V6_3's track, 380-405 m through it to its south gate)."""
    return np.isin(T, [T_['CoastalSea'], T_['OpenSea']]) & ~keep


def ground_cost(T, H, sea, ford=False, sunk=None):
    """Per-metre ground cost of each cell (inf = wall) from the campaign face types T. sunk (--road-coast-aware, D149;
    sunk_by_coast): cells the coast will lower after the roads, which stay walls."""
    lut = np.full(256, np.inf, np.float32)
    for t, c in GROUND.items():
        lut[t] = c
    if ford:
        lut[T_['NonNavigableRiver']] = FORD
    C = lut[T]
    # The world's land wins over the campaign's sea and lakes (coastal settlements stand on their scenes' own ground,
    # laid before the roads); the campaign's rivers stay walls; with sunk, not where the coast will take the land back.
    land = H >= sea + 0.5
    over = land & np.isin(T, [0, T_['CoastalSea'], T_['OpenSea'], T_['Lake'], T_['Water'], T_['SeaRestriction']])
    if sunk is not None:
        over &= ~sunk
    C[over] = 1.0
    C[~land] = np.inf
    return C


def astar(C, H, step, start, goal, gmax, used=None, tier=1, window=None, heur=0.55):
    """Shortest path (list of (x, y) cells) from start to goal over cost grid C with heights H (both [y, x], `step` m
    apart), directional grade cost, 16-neighbour stencil. used: tier raster (0 = no road; <= tier gets REUSE).
    window: boolean [y, x] of the cells that may be searched. None if no path."""
    ny_, nx_ = C.shape
    sx, sy = start
    gx, gy = goal
    if window is not None and (not window[sy, sx] or not window[gy, gx]):
        return None
    inv_g = 1.0 / gmax
    lim = 2.0 * gmax
    dist = {start: 0.0}
    prev = {}
    pq = [(0.0, start)]
    closed = set()
    while pq:
        _, cur = heapq.heappop(pq)
        if cur in closed:
            continue
        if cur == goal:
            path = [cur]
            while cur in prev:
                cur = prev[cur]
                path.append(cur)
            return path[::-1]
        closed.add(cur)
        x, y = cur
        d0 = dist[cur]
        h0 = H[y, x]
        for dx, dy, ln, mids in STENCIL:
            nx, ny = x + dx, y + dy
            if nx < 0 or ny < 0 or nx >= nx_ or ny >= ny_ or (nx, ny) in closed:
                continue
            if window is not None and not window[ny, nx]:
                continue
            c = C[ny, nx]
            if c == np.inf:
                continue
            blocked = False
            for mx, my in mids:
                if C[y + my, x + mx] == np.inf:
                    blocked = True
                    break
            if blocked:
                continue
            l = ln * step
            g = abs(H[ny, nx] - h0) / l
            if g > lim:
                continue
            if used is not None:
                u = used[ny, nx]
                if u and u <= tier:
                    c *= REUSE
            r = g * inv_g
            nd = d0 + l * c * (1.0 + 4.0 * r * r * r * r)
            if nd < dist.get((nx, ny), 1e30):
                dist[(nx, ny)] = nd
                prev[(nx, ny)] = cur
                heapq.heappush(pq, (nd + heur * step * math.hypot(gx - nx, gy - ny), (nx, ny)))
    return None


def box_blur(a, r):
    """Mean over a (2r+1)^2 window (edges clamped), via summed area tables."""
    p = np.pad(a, r + 1, mode='edge').astype(np.float64)
    s = p.cumsum(0).cumsum(1)
    n = 2 * r + 1
    out = s[n:, n:] - s[:-n, n:] - s[n:, :-n] + s[:-n, :-n]
    return (out / (n * n))[:a.shape[0], :a.shape[1]]


def _snap(C, cell, r=12):
    x, y = cell
    ny_, nx_ = C.shape
    if 0 <= x < nx_ and 0 <= y < ny_ and np.isfinite(C[y, x]):
        return cell
    best = None
    for d in range(1, r + 1):
        for dy in range(-d, d + 1):
            for dx in range(-d, d + 1):
                if max(abs(dx), abs(dy)) != d:
                    continue
                xx, yy = x + dx, y + dy
                if 0 <= xx < nx_ and 0 <= yy < ny_ and np.isfinite(C[yy, xx]):
                    dd = dx * dx + dy * dy
                    if best is None or dd < best[0]:
                        best = (dd, (xx, yy))
        if best:
            return best[1]
    return None


def _chaikin(pts, rounds=3):
    for _ in range(rounds):
        if len(pts) < 3:
            break
        q = 0.75 * pts[:-1] + 0.25 * pts[1:]
        r = 0.25 * pts[:-1] + 0.75 * pts[1:]
        pts = np.vstack([pts[:1], np.column_stack([q, r]).reshape(-1, 2), pts[-1:]])
    return pts


def _resample(pts, d=4.0):
    seg = np.hypot(*np.diff(pts, axis=0).T)
    s = np.concatenate([[0], np.cumsum(seg)])
    if s[-1] < d:
        return pts
    ss = np.linspace(0, s[-1], max(2, int(round(s[-1] / d)) + 1))
    return np.column_stack([np.interp(ss, s, pts[:, 0]), np.interp(ss, s, pts[:, 1])])


def _fine(G, Hs, used, sp, P, fa, fb, corridor, gmax, tier, nv):
    """Full-resolution A* within `corridor` m of the coarse path P (fine cells). Returns (path in window cells, x0, y0)."""
    from PIL import Image, ImageDraw
    r = corridor / sp
    x0 = int(max(0, min(P[:, 0].min(), fa[0], fb[0]) - r - 2))
    x1 = int(min(nv, max(P[:, 0].max(), fa[0], fb[0]) + r + 3))
    y0 = int(max(0, min(P[:, 1].min(), fa[1], fb[1]) - r - 2))
    y1 = int(min(nv, max(P[:, 1].max(), fa[1], fb[1]) + r + 3))
    img = Image.new('L', (x1 - x0, y1 - y0), 0)
    dr = ImageDraw.Draw(img)
    pts = [(fa[0] - x0, fa[1] - y0)] + [(px - x0, py - y0) for px, py in P] + [(fb[0] - x0, fb[1] - y0)]
    dr.line(pts, fill=255, width=int(2 * r))
    for px, py in pts:
        dr.ellipse([px - r, py - r, px + r, py + r], fill=255)
    win = np.array(img) > 0
    sub = (slice(y0, y1), slice(x0, x1))
    return astar(G[sub], Hs[sub], sp, (fa[0] - x0, fa[1] - y0), (fb[0] - x0, fb[1] - y0), gmax, used[sub], tier, win), x0, y0


def plan_links(towns, info, pairs):
    """[(tier, a, b)] for the placed settlements: neighbour pairs, ports, village -> bound. info: road_data table."""
    placed = {t.id: t for t in towns}

    def cult(sid):
        base = sid[:-5] if sid.endswith('_port') else sid
        return info.get(base, {}).get('culture', '')

    def kind(sid):
        return placed[sid].kind
    links = []
    for a, b in pairs:
        if a not in placed or b not in placed:
            continue
        ka, kb = kind(a), kind(b)
        ca, cb = cult(a), cult(b)
        empire_town = (ca == 'empire' and ka == 'town') or (cb == 'empire' and kb == 'town')
        both_empire = ca == cb == 'empire'
        t1 = (both_empire and 'town' in (ka, kb)) or (ca != cb and empire_town)
        links.append((1 if t1 else 2, a, b))
    for t in towns:
        if t.kind == 'port' and t.id[:-5] in placed:
            links.append((1 if cult(t.id) == 'empire' else 2, t.id[:-5], t.id))
    for t in towns:
        if t.kind == 'village':
            bound = info.get(t.id, {}).get('bound')
            if bound in placed:
                links.append((3, bound, t.id))
    def straight(l):
        return float(np.hypot(*(placed[l[1]].world - placed[l[2]].world)))
    links.sort(key=lambda l: (l[0], straight(l)))
    return links


class Network:
    """The road graph on the fine grid: segments (cell lists with tier and flags) joined at nodes."""

    def __init__(self, shape):
        self.owner = np.full(shape, -1, np.int32)      # segment id per cell
        self.tier = np.zeros(shape, np.uint8)          # best tier on the cell (0 = none)
        self.segs = {}                                 # id -> dict(cells, tier, links, flags)
        self.nodes = {}                                # cell -> kind ('gate:<id>', 'junction')
        self._next = 0

    def _new(self, cells, tier, flags):
        sid = self._next
        self._next += 1
        self.segs[sid] = dict(cells=list(cells), tier=tier, flags=set(flags), links=0)
        for c in cells:
            # A cell already on a road keeps its owner: a new run's end cells are junctions on the road it leaves or
            # joins, and a later route splitting "the owner" there must split that road, not this stub.
            if self.owner[c[1], c[0]] < 0:
                self.owner[c[1], c[0]] = sid
            if self.tier[c[1], c[0]] == 0 or tier < self.tier[c[1], c[0]]:
                self.tier[c[1], c[0]] = tier
        return sid

    def _split(self, sid, cell):
        """Splits segment sid at cell (a junction); returns the ids covering it."""
        s = self.segs[sid]
        cells = s['cells']
        try:
            i = cells.index(cell)
        except ValueError:
            return [sid]
        if i == 0 or i == len(cells) - 1:
            return [sid]
        tail = cells[i:]
        s['cells'] = cells[:i + 1]
        nid = self._new(tail, s['tier'], s['flags'])
        self.segs[nid]['links'] = s['links']
        for c in tail[1:]:
            if self.owner[c[1], c[0]] == sid:
                self.owner[c[1], c[0]] = nid
        self.owner[cell[1], cell[0]] = sid   # the junction cell stays with the first part (both end there)
        return [sid, nid]

    def add_route(self, path, tier, flags, a_node, b_node):
        """Merges a routed path (cells) into the graph."""
        self.nodes.setdefault(path[0], a_node)
        self.nodes.setdefault(path[-1], b_node)
        runs = []          # (owned?, [cells])
        for c in path:
            o = self.owner[c[1], c[0]] >= 0
            if runs and runs[-1][0] == o:
                runs[-1][1].append(c)
            else:
                runs.append((o, [c]))
        for k, (owned, cells) in enumerate(runs):
            if owned:
                # Junctions where the route joins and leaves the existing road; the ridden part takes the higher tier.
                for c in (cells[0], cells[-1]):
                    if c not in self.nodes:
                        self.nodes[c] = 'junction'
                    self._split(int(self.owner[c[1], c[0]]), c)
                # A crossing (one or two shared cells) is a junction, not a ride.
                ridden = {int(self.owner[c[1], c[0]]) for c in cells[1:-1]} if len(cells) > 2 else set()
                for sid in ridden:
                    s = self.segs[sid]
                    if tier < s['tier']:
                        s['tier'] = tier
                        for c in s['cells']:
                            if tier < self.tier[c[1], c[0]] or self.tier[c[1], c[0]] == 0:
                                self.tier[c[1], c[0]] = tier
                    s['links'] += 1
            else:
                # New road: from the junction cell before it to the one after it.
                full = list(cells)
                if k > 0:
                    full.insert(0, runs[k - 1][1][-1])
                if k + 1 < len(runs):
                    full.append(runs[k + 1][1][0])
                if len(full) >= 2:
                    sid = self._new(full, tier, flags)
                    self.segs[sid]['links'] = 1


def _cache_key(towns, H, sp, cx0, cy0, sea, modules, naval, scale, hideouts_at):
    """Content hash of everything build() reads: its code, the heights, the settlements' placement and the campaign
    data files (stamps)."""
    import hashlib
    import road_data as rd
    h = hashlib.sha1()
    here = os.path.dirname(os.path.abspath(__file__))
    for f in ('roads.py', 'road_data.py'):
        h.update(open(os.path.join(here, f), 'rb').read())
    h.update(np.ascontiguousarray(H).tobytes())
    h.update(repr((H.dtype.str, H.shape, sp, cx0, cy0, sea, naval, scale, sorted((hideouts_at or {}).items()))).encode())
    for t in towns:
        h.update(repr((t.id, t.kind, tuple(map(float, t.world)), float(t.radius), tuple(map(float, t.gate_world)))).encode())
    md = rd._main_dir(modules, naval)
    for p in (('ModuleData', 'settlements.xml'), ('ModuleData', 'DistanceCaches', 'settlements_distance_cache_Default.bin'),
              ('SceneObj', 'Main_map', 'navmesh.bin'), ('SceneObj', 'Main_map', 'scene.xscene')):
        fp = os.path.join(md, *p)
        h.update(repr((p, os.path.getsize(fp), os.path.getmtime(fp)) if os.path.exists(fp) else (p, None)).encode())
    return h.hexdigest()


ROAD_OUTPUTS = ('native_road_graph_{}.tsv', 'native_road_nodes_{}.tsv', 'native_roads_{}.tsv', 'road_tier_{}.png')


def build(towns, H, sp, cx0, cy0, sea, modules=None, module_dir=None, scene_name=None, naval=True, scale=50.0, log=print,
          hideouts_at=None, square=None, square_key='', coast_keep=None):
    """Plans and lays the network. H (vertex heights, spacing sp, scene coords from (cx0, cy0)) is modified in place.
    Returns (road weight map like H, polylines in scene coords, stats with 'segments' for the ground painter).
    Cached (World Architecture v2 part 5): with the same inputs (_cache_key) a build restores the laid heights, the
    weights, the stats and the written files of the last one instead of routing again (~130 s on cwe_naval_full).
    square (--long-bridges' square crossings): square(segments) changes the segments' pts before they are laid; square_key
    (its inputs' hash) goes into the cache key. coast_keep (--road-coast-aware, D149): the ground rivers.coast_fix will not
    lower (its lock); campaign sea outside it is no road ground (sunk_by_coast). None = off, the routes as before."""
    import pickle
    modules = modules or (os.path.dirname(module_dir) if module_dir else None)
    cp = key = None
    if module_dir and scene_name:
        key = _cache_key(towns, H, sp, cx0, cy0, sea, modules, naval, scale, hideouts_at)
        if square is not None:
            import hashlib
            key = hashlib.sha1((key + '|square|' + square_key).encode()).hexdigest()
        if coast_keep is not None:
            import hashlib
            key = hashlib.sha1((key + '|coast|' + hashlib.sha1(np.packbits(coast_keep)).hexdigest()).encode()).hexdigest()
        cp = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache', f'roads_{scene_name}.pkl')
        if os.path.exists(cp):
            try:
                with open(cp, 'rb') as fh:
                    c = pickle.load(fh)
                if c['key'] == key:
                    H[:] = c['H']
                    for name, data in c['files'].items():
                        with open(os.path.join(module_dir, name), 'wb') as fh:
                            fh.write(data)
                    c['stats']['seconds'] = 0.0
                    log(f'roads: the cached network of the same inputs ({key[:12]})')
                    return c['R'], c['lines'], c['stats']
            except Exception as ex:
                log(f'roads: cache not read ({type(ex).__name__}: {ex})')
    R, lines, stats = _build(towns, H, sp, cx0, cy0, sea, modules, module_dir, scene_name, naval, scale, log, hideouts_at, square,
                             coast_keep)
    if cp:
        files = {}
        for pat in ROAD_OUTPUTS:
            fp = os.path.join(module_dir, pat.format(scene_name))
            if os.path.exists(fp):
                files[os.path.basename(fp)] = open(fp, 'rb').read()
        os.makedirs(os.path.dirname(cp), exist_ok=True)
        with open(cp + '.tmp', 'wb') as fh:
            pickle.dump(dict(key=key, H=np.array(H), R=R, lines=lines, stats=stats, files=files), fh, protocol=pickle.HIGHEST_PROTOCOL)
        os.replace(cp + '.tmp', cp)
    return R, lines, stats


def _build(towns, H, sp, cx0, cy0, sea, modules=None, module_dir=None, scene_name=None, naval=True, scale=50.0, log=print,
           hideouts_at=None, square=None, coast_keep=None):
    import road_data as rd
    t0 = time.time()
    modules = modules or (os.path.dirname(module_dir) if module_dir else None)
    nv = H.shape[0]
    info = rd.settlement_table(modules, naval)
    pairs, plen = rd.neighbour_pairs(modules, 'Default', naval)
    T = rd.terrain_raster(modules, sp, nv, scale, (cx0, cy0), naval)
    sunk = None if coast_keep is None else sunk_by_coast(T, coast_keep)
    if sunk is not None:
        log(f'roads: --road-coast-aware -- {int((sunk & (H >= sea + 0.5)).sum())} cells of campaign sea over the sea now, '
            f'outside the settlements\' own ground, kept off the roads (the coast lowers them after the roads)')
    C = ground_cost(T, H, sea, sunk=sunk)
    Cf = ground_cost(T, H, sea, ford=True, sunk=sunk)
    def disc(cx, cy, r):
        # (index ranges per disc, not a whole-grid np.mgrid pair: 1.07 GB of int64 at the 1.5x world's 8,193 vertices)
        i0, i1 = max(0, int((cy - r) / sp)), min(nv, int((cy + r) / sp) + 2)
        j0, j1 = max(0, int((cx - r) / sp)), min(nv, int((cx + r) / sp) + 2)
        if i0 >= i1 or j0 >= j1:
            return None
        m = np.hypot(np.arange(j0, j1)[None, :] * sp - cx, np.arange(i0, i1)[:, None] * sp - cy) < r
        return (slice(i0, i1), slice(j0, j1)), m
    for t in towns:                                    # through no settlement
        d = disc(t.world[0] - cx0, t.world[1] - cy0, t.radius + 10.0)
        if d:
            C[d[0]][d[1]] = np.inf
            Cf[d[0]][d[1]] = np.inf
    n_hide = 0
    for hid, hc, (hx, hy) in rd.hideouts(modules, naval):
        wx, wy = hx * scale - cx0, hy * scale - cy0
        if hideouts_at and hid in hideouts_at:   # placed in the world (relaxed): {id: (world x, world y)}
            wx, wy = hideouts_at[hid][0] - cx0, hideouts_at[hid][1] - cy0
        if not (0 <= wx < nv * sp and 0 <= wy < nv * sp):
            continue
        n_hide += 1
        for r, f in ((HIDEOUT_RING, 3.0), (HIDEOUT_WALL, np.inf)):
            d = disc(wx, wy, r)
            if d:
                for G in (C, Cf):
                    sub = G[d[0]]
                    sub[d[1]] = sub[d[1]] * f if np.isfinite(f) else np.inf
    Hs = box_blur(H, GRADE_SMOOTH)               # grades for routing
    # Wetness (T1/T2) and culture borders (nearest fortification's culture, at 100 m, then spread over BORDER_REACH).
    wet = box_blur(np.isin(T, [T_['River'], T_['NonNavigableRiver']]).astype(np.float32), max(1, int(WET_REACH / sp))) > 1e-3
    forts = [t for t in towns if t.kind in ('town', 'castle')]
    fc = [info.get(t.id, {}).get('culture', '') for t in forts]
    kb = max(1, int(round(COARSE / sp)))
    gy_, gx_ = np.mgrid[0:nv:kb, 0:nv:kb] * sp
    best_d = np.full(gx_.shape, np.inf)
    cult_i = np.zeros(gx_.shape, np.int16)
    cnames = sorted(set(fc))
    for t, c in zip(forts, fc):
        d = np.hypot(gx_ - (t.world[0] - cx0), gy_ - (t.world[1] - cy0))
        m = d < best_d
        best_d[m] = d[m]
        cult_i[m] = cnames.index(c)
    edge = np.zeros(cult_i.shape, bool)
    edge[:, 1:] |= cult_i[:, 1:] != cult_i[:, :-1]
    edge[1:, :] |= cult_i[1:, :] != cult_i[:-1, :]
    edge = box_blur(edge.astype(np.float32), max(1, int(BORDER_REACH / COARSE))) > 1e-3
    border = np.repeat(np.repeat(edge, kb, 0), kb, 1)[:nv, :nv]
    f32 = np.float32                                             # (float32 factors: no float64 whole-grid temporaries)
    C_cross = C * np.where(wet, f32(WET), f32(1.0))              # T1/T2 cross-border native links
    bf = np.where(border, f32(BORDER), f32(1.0))
    C_trunk = C_cross * bf
    Cf = Cf * bf
    del bf, border
    # Road ends: just outside each footprint towards its gate; if that is a wall (a neighbour's footprint, water),
    # the first open point turning away from the gate direction and further out.
    ends = {}
    for t in towns:
        c = np.array([t.world[0] - cx0, t.world[1] - cy0])
        g = np.array([t.gate_world[0] - cx0, t.gate_world[1] - cy0])
        d = g - c
        a0 = math.atan2(d[1], d[0]) if np.linalg.norm(d) > 1 else 0.0
        best = None
        for out in (END_OUT, END_OUT + 40.0, END_OUT + 100.0, END_OUT + 200.0):
            for da in (0, 20, -20, 40, -40, 60, -60, 90, -90, 120, -120, 150, -150, 180):
                a_ = a0 + math.radians(da)
                p = c + np.array([math.cos(a_), math.sin(a_)]) * (t.radius + out)
                x_, y_ = int(round(p[0] / sp)), int(round(p[1] / sp))
                if 0 <= x_ < nv and 0 <= y_ < nv and np.isfinite(C[y_, x_]):
                    best = p
                    break
            if best is not None:
                break
        ends[t.id] = best if best is not None else c + np.array([math.cos(a0), math.sin(a0)]) * (t.radius + END_OUT)
    # Coarse grid: a block is a wall if most of it is, or it has river and no bridge deck.
    k = max(1, int(round(COARSE / sp)))
    nc = (nv + k - 1) // k
    pad = nc * k - nv
    Cp = np.pad(C, ((0, pad), (0, pad)), constant_values=np.inf).reshape(nc, k, nc, k)
    Tp = np.pad(T, ((0, pad), (0, pad))).reshape(nc, k, nc, k)
    fin = np.isfinite(Cp)
    import warnings
    with np.errstate(invalid='ignore'), warnings.catch_warnings():
        warnings.simplefilter('ignore', RuntimeWarning)
        Cc = np.where(fin.mean((1, 3)) >= 0.5, np.nanmean(np.where(fin, Cp, np.nan), (1, 3)), np.inf).astype(np.float32)
    river = ((Tp == T_['River']) | (Tp == T_['NonNavigableRiver'])).any((1, 3))
    deck = (Tp == T_['UnderBridge']).any((1, 3))
    Cc[river & ~deck] = np.inf
    Cc[deck] = np.minimum(Cc[deck], 1.0)
    Hc = np.pad(Hs, ((0, pad), (0, pad)), mode='edge')[::k, ::k][:nc, :nc]
    net = Network((nv, nv))
    coarse_used = np.zeros((nc, nc), np.uint8)
    links = plan_links(towns, info, pairs)
    placed_by_id = {t.id: t for t in towns}
    stats = dict(links=len(links), routed=0, failed=[], passes=0, coarse_fallback=0, by_tier={1: 0, 2: 0, 3: 0},
                 hideouts=n_hide, bridges_used=0, fords=0)
    routes = []
    for tier, a, b in links:
        cfg = TIERS[tier]
        if tier == 3:
            G = Cf
        else:
            ca_, cb_ = (info.get(x[:-5] if x.endswith('_port') else x, {}).get('culture', '') for x in (a, b))
            G = C_cross if ca_ != cb_ else C_trunk
        if b.endswith('_port') or a.endswith('_port'):
            # A harbour approach crosses its town's own ground: both footprints open (land only) for this link.
            G = G.copy()
            for sid_ in (a, b):
                t_ = placed_by_id[sid_]
                d = disc(t_.world[0] - cx0, t_.world[1] - cy0, t_.radius + 10.0)
                if d:
                    sub_ = G[d[0]]
                    land_ = H[d[0]] >= sea + 0.5
                    if sunk is not None:
                        land_ = land_ & ~sunk[d[0]]
                    sub_[d[1] & land_] = 1.5
        pa, pb = ends[a], ends[b]
        fa = _snap(G, (int(round(pa[0] / sp)), int(round(pa[1] / sp))))
        fb = _snap(G, (int(round(pb[0] / sp)), int(round(pb[1] / sp))))
        ca = _snap(Cc, (int(round(pa[0] / sp / k)), int(round(pa[1] / sp / k))), 4)
        cb = _snap(Cc, (int(round(pb[0] / sp / k)), int(round(pb[1] / sp / k))), 4)
        if None in (fa, fb):
            stats['failed'].append((a, b, 'end on a wall'))
            continue
        flags = set()
        cpath = None
        if ca is not None and cb is not None:
            cpath = astar(Cc, Hc, sp * k, ca, cb, cfg['gmax'] * 1.5, coarse_used, tier)
            if cpath is None:
                cpath = astar(Cc, Hc, sp * k, ca, cb, (cfg['gmax'] + PASS_EXTRA) * 1.5, coarse_used, tier)
                flags.add('pass')
        if cpath is None:
            # Short links (ports, villages on a spit): the coarse grid can lose a narrow neck of land; search the fine
            # grid directly around the straight line instead.
            if np.hypot(*(pa - pb)) < 4000.0:
                cpath = [(int(round(pa[0] / sp / k)), int(round(pa[1] / sp / k))), (int(round(pb[0] / sp / k)), int(round(pb[1] / sp / k)))]
                flags.add('direct')
            else:
                stats['failed'].append((a, b, 'no coarse route'))
                continue
        # Fine pass inside a corridor around the coarse path; wider corridors, then a steeper grade, if it finds no way.
        P = np.array(cpath, np.float64) * k
        fpath = None
        g = cfg['gmax'] + (PASS_EXTRA if 'pass' in flags else 0.0)
        for corridor, gx_ in ((CORRIDOR, g), (CORRIDOR * 3, g), (CORRIDOR * 3, g + PASS_EXTRA), (CORRIDOR * 6, 2.5 * g)):
            fpath, x0, y0 = _fine(G, Hs, net.tier, sp, P, fa, fb, corridor, gx_, tier, nv)
            if fpath is not None:
                if gx_ > g:
                    flags.add('pass')
                break
        if fpath is None:
            # Last resort: the coarse path itself, upsampled.
            x0 = y0 = 0
            pts_ = [fa] + [(int(px), int(py)) for px, py in P] + [fb]
            fpath = []
            for (ax_, ay_), (bx_, by_) in zip(pts_[:-1], pts_[1:]):
                n_ = max(1, int(max(abs(bx_ - ax_), abs(by_ - ay_))))
                fpath += [(int(round(ax_ + (bx_ - ax_) * i_ / n_)), int(round(ay_ + (by_ - ay_) * i_ / n_))) for i_ in range(n_)]
            fpath.append(pts_[-1])
            if any(H[min(nv - 1, max(0, y_)), min(nv - 1, max(0, x_))] < sea + 0.5 for x_, y_ in fpath):
                # Across water: a ferry (offshore port scenes, islands) -- the naval workstream's, not a road.
                stats['failed'].append((a, b, 'ferry'))
                stats.setdefault('ferries', []).append((a, b))
                # The landings: the last land cell before the water from each side, facing the water (scene m, heading).
                wetc = [H[min(nv - 1, max(0, y_)), min(nv - 1, max(0, x_))] < sea + 0.5 for x_, y_ in fpath]
                if any(wetc) and not all(wetc):
                    i_ = wetc.index(True)
                    j_ = len(wetc) - 1 - wetc[::-1].index(True)
                    for land, water in ((i_ - 1, i_), (j_ + 1, j_)):
                        if 0 <= land < len(fpath):
                            lx, ly = fpath[land]; wx_, wy_ = fpath[water]
                            stats.setdefault('ferry_landings', []).append((lx * sp, ly * sp, math.atan2(wy_ - ly, wx_ - lx)))
                continue
            flags.add('fallback')
            stats['coarse_fallback'] += 1
        path = [(px + x0, py + y0) for px, py in fpath]
        tt = T[[p[1] for p in path], [p[0] for p in path]]
        share = lambda *names: float(np.isin(tt, [T_[nm] for nm in names]).mean())
        if share('Mountain') > 0.2:
            flags.add('pass')
        if share('Desert', 'Dune', 'Steppe') >= 0.5 and tier >= 2:
            flags.add('caravan')
        if share('Forest') >= 0.4 and tier == 3:
            flags.add('forest')
        if (tt == T_['UnderBridge']).any():
            flags.add('bridge')
        if (tt == T_['NonNavigableRiver']).any():
            flags.add('ford')
            stats['fords'] += 1
        for cx_, cy_ in cpath:
            if coarse_used[cy_, cx_] == 0 or tier < coarse_used[cy_, cx_]:
                coarse_used[cy_, cx_] = tier
        net.add_route(path, tier, flags, f'gate:{a}', f'gate:{b}')
        stats['routed'] += 1
        stats['by_tier'][tier] += 1
        stats['passes'] += 'pass' in flags
        straight = float(np.hypot(*(pa - pb)))
        pp = np.array(path, np.float64)
        routes.append(dict(a=a, b=b, tier=tier, flags=flags, km=float(np.hypot(*np.diff(pp, axis=0).T).sum()) * sp / 1000, straight=straight,
                           native=plen.get(tuple(sorted((a, b)))), cells=len(path)))
    # Segments -> smoothed polylines in scene coords.
    segments = []
    for sid, s in net.segs.items():
        cells = s['cells']
        if len(cells) < 2:
            continue
        pts = np.array(cells, np.float64) * sp
        pts = _resample(_chaikin(pts), 4.0)
        culture = ''
        segments.append(dict(id=sid, tier=s['tier'], flags=sorted(s['flags']), pts=pts, a=cells[0], b=cells[-1],
                             links=s['links'], culture=culture))
    if square is not None:
        square(segments)
    # Culture of a segment: the nearest settlement's to its midpoint.
    tw = np.array([[t.world[0] - cx0, t.world[1] - cy0] for t in towns])
    tc = [info.get(t.id[:-5] if t.id.endswith('_port') else t.id, {}).get('culture', '') for t in towns]
    for s in segments:
        m = s['pts'][len(s['pts']) // 2]
        s['culture'] = tc[int(np.argmin(np.hypot(*(tw - m).T)))]
        s['surface'] = surface_of(s)
    # Laying: heights eased towards each road's smoothed profile within its corridor; weights for the painter.
    R = np.zeros_like(H)
    for s in sorted(segments, key=lambda s: -s['tier']):   # higher tiers last: they win where roads meet
        _lay(H, R, s['pts'], sp, TIERS[s['tier']])
    km = {t: sum(float(np.hypot(*np.diff(s['pts'], axis=0).T).sum()) for s in segments if s['tier'] == t) / 1000 for t in TIERS}
    stats.update(segments=segments, routes=routes, nodes=net.nodes, km=sum(km.values()), km_by_tier=km,
                 roads=len(segments), seconds=time.time() - t0,
                 bridges_used=len({(c[0] // 8, c[1] // 8) for s in net.segs.values() for c in s['cells'] if T[c[1], c[0]] == T_['UnderBridge']}))
    connected = set()
    for r_ in routes:
        connected.update((r_['a'], r_['b']))
    stats['settlements_connected'] = len(connected)
    stats['settlements'] = len(towns)
    lines = [s['pts'] for s in segments]
    if module_dir and scene_name:
        write_outputs(module_dir, scene_name, segments, net, towns, cx0, cy0, sp, scale, nv)
    return R, lines, stats


def surface_of(s):
    """Terrain role painted along a segment: road_paved (T1 core), pebbles / earth_steppe for caravan routes, road."""
    if s['tier'] == 1:
        return 'road_paved'
    if 'caravan' in s['flags']:
        return 'earth_steppe' if s['culture'] == 'khuzait' else 'pebbles'
    return 'road'


def _lay(H, R, pts, sp, cfg):
    """Eases heights within the tier's corridor towards the smoothed along-road profile (at most its cut/fill) and
    paints R (1 on the carriageway, fading over 1.5 m)."""
    nv = H.shape[0]
    half, corr, cut = cfg['half'], cfg['corridor'], cfg['cut']
    seg = np.hypot(*np.diff(pts, axis=0).T)
    s = np.concatenate([[0], np.cumsum(seg)])
    n = max(2, int(s[-1] / 2.0))
    ss = np.linspace(0, s[-1], n)
    cx = np.interp(ss, s, pts[:, 0])
    cy = np.interp(ss, s, pts[:, 1])
    ix = np.clip((cx / sp).astype(int), 0, nv - 1)
    iy = np.clip((cy / sp).astype(int), 0, nv - 1)
    prof = H[iy, ix].astype(np.float64)
    win = max(1, int(cfg['window'] / 2.0 / 2.0))
    prof = np.convolve(np.pad(prof, win, mode='edge'), np.ones(2 * win + 1) / (2 * win + 1), mode='valid')
    # Grade limit: forward-backward passes.
    gm = cfg['gmax'] * 1.25 * (ss[1] - ss[0])
    for _ in range(2):
        for i in range(1, n):
            prof[i] = min(max(prof[i], prof[i - 1] - gm), prof[i - 1] + gm)
        for i in range(n - 2, -1, -1):
            prof[i] = min(max(prof[i], prof[i + 1] - gm), prof[i + 1] + gm)
    r = int(math.ceil(corr / sp)) + 1
    j0, j1 = max(0, int(cy.min() / sp) - r), min(nv, int(cy.max() / sp) + r + 1)
    i0, i1 = max(0, int(cx.min() / sp) - r), min(nv, int(cx.max() / sp) + r + 1)
    if j0 >= j1 or i0 >= i1:
        return
    D = np.full((j1 - j0, i1 - i0), np.inf)
    Tg = np.zeros_like(D)
    for k in range(0, n, max(1, int(sp / 4.0))):
        x0, y0 = int(cx[k] / sp) - i0, int(cy[k] / sp) - j0
        a0, a1 = max(0, y0 - r), min(D.shape[0], y0 + r + 1)
        b0, b1 = max(0, x0 - r), min(D.shape[1], x0 + r + 1)
        if a0 >= a1 or b0 >= b1:
            continue
        gy, gx = np.mgrid[a0 + j0:a1 + j0, b0 + i0:b1 + i0] * sp
        d = np.hypot(gx - cx[k], gy - cy[k])
        sub = D[a0:a1, b0:b1]
        closer = d < sub
        sub[closer] = d[closer]
        Tg[a0:a1, b0:b1][closer] = prof[k]
    w_flat = np.clip((corr + sp - D) / max(corr + sp - half, 1e-3), 0, 1)
    w_road = np.clip((half + 1.5 - D) / 1.5, 0, 1)
    sub = H[j0:j1, i0:i1]
    H[j0:j1, i0:i1] = sub + np.clip(Tg - sub, -cut, cut) * w_flat
    R[j0:j1, i0:i1] = np.maximum(R[j0:j1, i0:i1], w_road)


def write_outputs(M, scene, segments, net, towns, cx0, cy0, sp, scale, nv):
    """native_road_graph / nodes, the plain polyline export and the tier raster in map coordinates."""
    from PIL import Image, ImageDraw
    nl = chr(10)
    node_id = {}
    for c, kind in net.nodes.items():
        node_id[c] = len(node_id)
    for s in segments:
        for c in (s['a'], s['b']):
            if c not in node_id:
                node_id[c] = len(node_id)
                net.nodes[c] = 'end'
    with open(os.path.join(M, f'native_road_graph_{scene}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        for s in segments:
            poly = ' '.join(f'{x + cx0:.1f},{y + cy0:.1f}' for x, y in s['pts'])
            fh.write(f"{s['id']}\tT{s['tier']}\t{s['culture']}\t{s['surface']}\t{','.join(s['flags'])}\t{node_id[s['a']]}\t{node_id[s['b']]}\t{poly}{nl}")
    with open(os.path.join(M, f'native_road_nodes_{scene}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        for c, i in sorted(node_id.items(), key=lambda kv: kv[1]):
            fh.write(f'{i}\t{net.nodes.get(c, "end")}\t{c[0] * sp + cx0:.1f}\t{c[1] * sp + cy0:.1f}{nl}')
    with open(os.path.join(M, f'native_roads_{scene}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        for s in segments:
            fh.write(' '.join(f'{x:.1f},{y:.1f}' for x, y in s['pts']) + nl)
    # Tier per 25 m cell in map coordinates (map units x scale = world): 0 none, 1-3 tier.
    cell = 25.0
    # (a window's raster reaches from the map's corner too: the game asks in map metres; until 2026-11-22 it was the window's size and every road
    # of a window lay outside it)
    n = int(math.ceil((max(cx0, cy0, 0.0) + nv * sp) / cell))
    img = Image.new('L', (n, n), 0)
    dr = ImageDraw.Draw(img)
    for s in sorted(segments, key=lambda s: -s['tier']):
        dr.line([((x + cx0) / cell, (y + cy0) / cell) for x, y in s['pts']], fill=s['tier'], width=1)
    img.save(os.path.join(M, f'road_tier_{scene}.png'))
