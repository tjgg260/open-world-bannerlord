"""Buildings in the wilderness and new assets in the world bake (WILDERNESS_DESIGN.md phase A, first part;
tools/design/NEW_ASSETS_PIPELINE.md):

- plan(): the wilderness sites (wilderness_sites_<scene>.tsv, tools/world/wilderness.py) that get a building now. Each
  inn and tower uses a native piece where the game has one and one of our runtime assets (RuntimeAssets/*.json,
  placed at runtime by CustomAssets.cs) where it has none: timber watchtowers and coaching inns. Explicit placements
  (--custom-assets name,x,y,yaw;...) are added as they are.
- Each building is an obstacle for the world navmesh: quad_mask() takes the grid quads round it out of the grid and
  bake() puts back fine cells round its footprint plus triangle fans that join them to the grid's own edges (see
  Obstacle). Agents path round the building instead of sliding along its collision.
"""
import json
import math
import os

import numpy as np

# Our runtime assets where the game has no native piece (WILDERNESS_DESIGN 4.1 gaps: no standalone timber watchtower;
# no coaching-inn exterior for Empire, Vlandia, Battania, Sturgia and Khuzait).
CUSTOM = {
    ('tower', 'vlandia'): 'cwe_watchtower_vlandia', ('tower', 'sturgia'): 'cwe_watchtower_vlandia',
    ('tower', 'khuzait'): 'cwe_watchtower_vlandia', ('tower', 'nord'): 'cwe_watchtower_vlandia',
    ('inn', 'vlandia'): 'cwe_inn_vlandia', ('inn', 'sturgia'): 'cwe_inn_vlandia', ('inn', 'battania'): 'cwe_inn_vlandia',
    ('inn', 'empire'): 'cwe_inn_vlandia', ('inn', 'khuzait'): 'cwe_inn_vlandia',
}
# Native pieces: prefab, footprint (x0, y0, x1, y1) in its own frame (meshdump bounds / prefab child extents).
NATIVE = {
    ('tower', 'empire'): ('empire_tower_a', (-4.0, -4.0, 4.0, 4.0)),
    ('tower', 'battania'): ('battania_castle_tower_round_a_l1', (-5.0, -5.0, 5.0, 5.0)),
    ('tower', 'aserai'): ('aserai_castle_tower_round_a_l1', (-5.0, -5.0, 5.0, 5.0)),
    ('inn', 'nord'): ('nord_tavern_set_a', (-10.5, -11.0, 11.0, 18.5)),
    # Battania keeps native's own watermill (NEW_ASSETS 1.1); placement.tsv names it, the plan snaps it onto a river bank.
    # Footprint from the prefab's parts (battania_watermill_base + _mill), to be checked against the engine box in play.
    ('mill', 'battania'): ('battania_watermill', (-6.0, -5.0, 6.0, 5.0)),
}
CELL = 4.0          # m, the fine cells round a building (divides the grid quad)
MARGIN = 0.6        # m between a footprint and the walkable cells (agent radius)
PAD = 6.0           # m round the footprint covered by fine cells
WINDOW_RIM = 120.0  # m: no building this near a window's edge
SITE_RELIEF = (1.0, 1.8)   # m of fall under a footprint (a window's sites, fit_site): the model stands on the lowest ground under it, so the
                           # uphill side is buried by the fall; the gentle spots first, then the steeper ones
SITE_ROAD = 1.5     # m a footprint keeps off a carriageway
SITE_SEARCH, SITE_STEP = 60.0, 6.0   # m: how far a window's site is moved to stand on this world's ground
# The props WildernessLife.Props sets round a site on the engine's ground (inspector/spawned.wild_props: prop i at the
# site's heading + i golden angles, min(radius, 4 + 3.5 i) m out). A toll's horse_barrier_a and fire (vc12 gate 11-30:
# ob_toll_8's barrier up to 8 m over a bank) must find level ground: RING_RELIEF m of fall at most within RING_R m of each.
WILD_RING = [False]     # --wild-ring-level (default off; build_native_scene sets it)
FACE_ROAD = [False]     # R-134: sites with no heading face their road (build_native_scene sets it with --land-growth-own-buildings)
EAST_WEST = ('ob_chapel_', 'ob_church_')   # heading 0 on purpose: the door west, the altar east (land_growth_own.CHAPEL)
RING_KINDS = {'toll': 2}
RING_GOLDEN, RING_R, RING_RELIEF = 2.399, 3.0, 0.8


def ring_spots(kind, heading_deg, radius):
    """The world offsets (dx, dy) of the props WildernessLife sets round a site of this kind (RING_KINDS), or ()."""
    n = RING_KINDS.get(kind, 0)
    base = math.radians(heading_deg)
    return tuple((math.cos(base + i * RING_GOLDEN) * min(radius, 4.0 + 3.5 * i), math.sin(base + i * RING_GOLDEN) * min(radius, 4.0 + 3.5 * i))
                 for i in range(n))


class Obstacle:
    """A building in the world navmesh: the grid quads round its footprint (the block) are replaced by fine CELL m
    cells, minus the footprint; the grid quads beside the block (edge neighbours) become triangle fans whose outer
    sides are the grid's own edges and whose inner sides follow the block's subdivision. Every edge is then shared
    exactly (no bridging guesswork, no T-junctions)."""

    def __init__(self, oid, x, y, yaw, rect):
        self.id = oid
        self.world = np.array([x, y], dtype=np.float64)
        self.yaw, self.rect = yaw, rect
        fp = self.footprint_world()
        self.bbox = (min(p[0] for p in fp) - PAD, min(p[1] for p in fp) - PAD, max(p[0] for p in fp) + PAD, max(p[1] for p in fp) + PAD)
        self.radius = math.hypot(self.bbox[2] - self.bbox[0], self.bbox[3] - self.bbox[1]) / 2

    def footprint_world(self):
        c, s = math.cos(self.yaw), math.sin(self.yaw)
        x0, y0, x1, y1 = self.rect
        return [(self.world[0] + c * px - s * py, self.world[1] + s * px + c * py) for px, py in ((x0, y0), (x1, y0), (x1, y1), (x0, y1))]

    def block(self, nq):
        """Grid quad index ranges (i0, i1, j0, j1), inclusive, of the block."""
        return (int(math.floor(self.bbox[0] / nq)), int(math.floor(self.bbox[2] / nq)),
                int(math.floor(self.bbox[1] / nq)), int(math.floor(self.bbox[3] / nq)))

    def removed_quads(self, nq):
        i0, i1, j0, j1 = self.block(nq)
        q = {(i, j) for i in range(i0, i1 + 1) for j in range(j0, j1 + 1)}
        q |= {(i, j) for i in range(i0, i1 + 1) for j in (j0 - 1, j1 + 1)} | {(i, j) for j in range(j0, j1 + 1) for i in (i0 - 1, i1 + 1)}
        return q

    def blocked(self, px, py):
        """A point's cell is off the navmesh: within MARGIN of the footprint (the footprint's frame)."""
        c, s = math.cos(-self.yaw), math.sin(-self.yaw)
        lx, ly = c * (px - self.world[0]) - s * (py - self.world[1]), s * (px - self.world[0]) + c * (py - self.world[1])
        x0, y0, x1, y1 = self.rect
        return x0 - MARGIN < lx < x1 + MARGIN and y0 - MARGIN < ly < y1 + MARGIN


def read_placement(path):
    """tools/assets/models/placement.tsv (the models session): kind, culture, template (or *), piece, asset, dx, dy,
    dyaw_deg, flags -> {(kind, culture, template): [(asset, dx, dy, dyaw_rad, flags)]}. An asset 'native:<prefab>' is a
    native prefab; flag 'nonav': collision only, no navmesh cut (fences, signposts, small markers)."""
    out = {}
    if not path or not os.path.exists(path):
        return out
    for line in open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip('\n').split('\t')
        if len(f) < 8 or f[0] == 'kind':
            continue
        out.setdefault((f[0], f[1], f[2]), []).append((f[4], float(f[5]), float(f[6]), math.radians(float(f[7])), f[8] if len(f) > 8 else ''))
    return out


# --wayside-carpentry (R-127 asset 8): the October markers give way to the carpentry kit's (tools/assets/models/carpentry.py).
# A Vlandian wayside cross is the roofed oak cross; about one in four, by where it stands, is the plain old cross of a parish bound.
CARPENTRY = {'cwe_wayside_cross_vlandia': ('cwe_wayside_cross_oak', 'cwe_wayside_cross_plain'), 'cwe_signpost': ('cwe_signpost_oak',)}
CARPENTRY_PLAIN = 4


def carpentry(custom, repo_assets):
    """custom rows (asset, x, y, yaw_deg, dz) with the carpentry kit's assets in place of the markers they replace. A row keeps
    its place, turn and height; a new asset that RuntimeAssets does not hold leaves the row as it was. The same rows give the
    same answer (no random draw: the choice of cross is a hash of the row's whole metres)."""
    out = []
    for asset, x, y, yaw, dz in custom:
        new = CARPENTRY.get(asset)
        if new:
            h = ((int(round(x)) * 73856093) ^ (int(round(y)) * 19349663)) & 0xffffffff
            h = ((h ^ (h >> 15)) * 0x2c1b3c6d) & 0xffffffff             # (mixed: the plain xor's low bits follow the metres' own)
            h ^= h >> 12
            pick = new[1] if len(new) > 1 and (h >> 8) % CARPENTRY_PLAIN == 0 else new[0]
            if os.path.exists(os.path.join(repo_assets, pick + '.json')):
                asset = pick
        out.append((asset, x, y, yaw, dz))
    return out


MILL_REACH = 150.0   # m a watermill may move to reach a river
WHEEL = 5.4          # m from a watermill's origin to its wheel (the models' wheel_axis anchor, +x)


def _river_bank(x, y, water, ground):
    """(x, y, yaw) for a watermill: the nearest point within MILL_REACH m where the river is over 0.5 m deep, the
    mill WHEEL m back from it on the bank, +x (the wheel) towards the water. None without a river."""
    if water is None:
        return None
    best = None
    for r in np.arange(8.0, MILL_REACH, 6.0):
        for a in np.linspace(0, 2 * math.pi, max(12, int(r / 3)), endpoint=False):
            px, py = x + r * math.cos(a), y + r * math.sin(a)
            w = water(px, py)
            if w == w and ground(px, py) < w - 0.5:
                best = (px, py, a)
                break
        if best:
            break
    if best is None:
        return None
    px, py, a = best
    return px - WHEEL * math.cos(a), py - WHEEL * math.sin(a), a


FRAME = '# frame scene '     # a window's sites file is in scene metres (the game reads it so); this line gives the origin back


def _read_sites(path):
    """The sites, MAP metres (a window's file, in scene metres, by its frame line)."""
    rows, ox, oy = [], 0.0, 0.0
    for line in open(path, encoding='utf-8'):
        if line.startswith(FRAME):
            ox, oy = (float(v) for v in line[len(FRAME):].split()[:2])
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip('\n').split('\t')
        rows.append(dict(id=f[0], kind=f[1], culture=f[2], owner=f[3], x=float(f[4]) + ox, y=float(f[5]) + oy, heading=float(f[7]),
                         radius=float(f[8]), template=f[10] if len(f) > 10 else '', line=line.rstrip('\n')))
    return rows


def window_sites(sites, cx0, cy0, size):
    """The sites standing inside a window build (its scene is 0..size m): WINDOW_RIM m in from its edge."""
    return [s for s in sites if WINDOW_RIM < s['x'] - cx0 < size - WINDOW_RIM and WINDOW_RIM < s['y'] - cy0 < size - WINDOW_RIM]


def write_window_sites(path, sites, cx0, cy0, ground, moved=None):
    """A window's wilderness_sites_<scene>.tsv as the game reads it: scene metres, z on this world's ground, only the sites in it.
    (The whole map's file copied to a window put every site 11-16 km off: WildSites, Places and TavernLife read scene metres.)
    moved: {site id: (x, y)} scene, where the plan moved a building."""
    out = [f'{FRAME}{cx0:.3f} {cy0:.3f} (wild_build.py: this window only, scene metres; the whole map\'s file is in map metres)',
           '# id\tkind\tculture\towner\tx\ty\tz\theading_deg\tradius\tflags\ttemplate']
    for s in sites:
        if 'line' not in s:
            continue   # (12-02 vc15 gate: KeyError) a ferry landing plan() made from the road data is no site row; the game finds ferries from the roads
        f = s['line'].split('\t')
        x, y = (moved or {}).get(s['id'], (s['x'] - cx0, s['y'] - cy0))
        f[4:7] = [f'{x:.1f}', f'{y:.1f}', f'{ground(x, y):.2f}']
        out.append('\t'.join(f))
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(out) + '\n')


def _near_road(px, py, roads):
    """The least distance from a point to the carriageway edges in roads [(pts (n, 2), half width)], m."""
    best = 1e9
    for P, half, lo, hi in roads:
        if px < lo[0] - 60 or px > hi[0] + 60 or py < lo[1] - 60 or py > hi[1] + 60:
            continue
        a, b = P[:-1], P[1:]
        d = b - a
        t = np.clip(((px - a[:, 0]) * d[:, 0] + (py - a[:, 1]) * d[:, 1]) / np.maximum((d * d).sum(1), 1e-9), 0, 1)
        best = min(best, float(np.hypot(px - a[:, 0] - t * d[:, 0], py - a[:, 1] - t * d[:, 1]).min()) - half)
    return best


FACE_REACH = 150.0   # m: a site with no heading of its own faces a carriageway this near; past it, a turn of its own


def faces_road(sid, heading):
    """With FACE_ROAD: one of ours (ob_ / lp_) written with no heading, but not a chapel or church (its altar east)."""
    sid = str(sid)
    return heading == 0.0 and sid.startswith(('ob_', 'lp_')) and not sid.startswith(EAST_WEST)


def face_heading(sid, px, py, roads):
    """A heading (deg, from the road to the site, as wilderness.py's) for a site written with none (0: hermitages, mills, working
    sites, beacons, landmarks). vc13 gate 11-30: 52 of our buildings stood at the one yaw -90, and own asset score_pose fell
    96.9 -> 94.9 (alike_pose_200 0.020 -> 0.067). The nearest carriageway within FACE_REACH m gives it, so the front faces the
    road; with none near, a turn of its own from its id, the same every build."""
    best, bp = FACE_REACH, None
    for P, half, lo, hi in roads:
        if px < lo[0] - FACE_REACH or px > hi[0] + FACE_REACH or py < lo[1] - FACE_REACH or py > hi[1] + FACE_REACH:
            continue
        a, b = P[:-1], P[1:]
        d = b - a
        t = np.clip(((px - a[:, 0]) * d[:, 0] + (py - a[:, 1]) * d[:, 1]) / np.maximum((d * d).sum(1), 1e-9), 0, 1)
        qx, qy = a[:, 0] + t * d[:, 0], a[:, 1] + t * d[:, 1]
        dist = np.hypot(px - qx, py - qy)
        k = int(dist.argmin())
        if dist[k] < best and dist[k] > 0.5:
            best, bp = float(dist[k]), (float(qx[k]), float(qy[k]))
    if bp is not None:
        return math.degrees(math.atan2(py - bp[1], px - bp[0])) % 360.0
    import hashlib
    h = int.from_bytes(hashlib.md5(str(sid).encode('utf-8')).digest()[:4], 'little')
    return (h % 360) + 0.5        # never exactly 0 (the "none" mark)


def site_fault(x, y, yaw, rect, ground, water, sea, roads, avoid, relief=SITE_RELIEF[1], spots=(), ring=()):
    """Why a building's footprint (rect in its frame) can't stand at (x, y, yaw) on this world's ground, or None. ring: the
    world offsets of the props the game sets round it on the ground (ring_spots): each on level ground, dry, off the road."""
    c, s = math.cos(yaw), math.sin(yaw)
    pts = [(x + c * px - s * py, y + s * px + c * py) for px in np.linspace(rect[0], rect[2], 5) for py in np.linspace(rect[1], rect[3], 5)]
    # the site's origin and its loose pieces (hitching rails, a yard's fence): off the road and dry too, if not level with the house
    loose = [(x, y)] + [(x + c * px - s * py, y + s * px + c * py) for px, py in spots] + [(x + dx, y + dy) for dx, dy in ring]
    for dx, dy in ring:
        rh = [ground(x + dx + RING_R * math.cos(a), y + dy + RING_R * math.sin(a)) for a in np.linspace(0, 2 * math.pi, 8, endpoint=False)]
        rh.append(ground(x + dx, y + dy))
        if max(rh) - min(rh) > RING_RELIEF:
            return 'its props on a slope'
    hs = [ground(px, py) for px, py in pts]
    if sea is not None and min(hs) < sea + 0.3:
        return 'under the sea or at its edge'
    if water is not None:
        for (px, py), h in list(zip(pts, hs)) + [(q, ground(*q)) for q in loose]:
            w = water(px, py)
            if w == w and h < w + 0.2:
                return 'in water'
    if max(hs) - min(hs) > relief:
        return 'too steep'
    if any(_near_road(px, py, roads) < SITE_ROAD for px, py in pts + loose):
        return 'on a road'
    r = max(math.hypot(px, py) for px in (rect[0], rect[2]) for py in (rect[1], rect[3]))
    if any(math.hypot(x - ax, y - ay) < r + ar for ax, ay, ar in avoid):
        return 'on another place'
    return None


def fit_site(x, y, yaw, rect, ground, water, sea, roads, avoid, spots=(), ring=(), clear=None):
    """(x, y, fault): the site's own spot or the nearest one within SITE_SEARCH m where its footprint stands (the sites were chosen on
    the whole map's older roads and rivers); fault: why not, when none does. clear(x, y) -> fault or None: a further test
    (R-134's own sites: the navmesh test add() makes, so the fit does not stop at a spot add() refuses)."""
    why = None
    for relief in SITE_RELIEF:
        for r in np.arange(0.0, SITE_SEARCH + 0.1, SITE_STEP):
            for a in ([0.0] if r == 0 else np.linspace(0, 2 * math.pi, max(8, int(r / 3)), endpoint=False)):
                px, py = x + r * math.cos(a), y + r * math.sin(a)
                f = site_fault(px, py, yaw, rect, ground, water, sea, roads, avoid, relief, spots, ring)
                if f is None and clear is not None:
                    f = clear(px, py)
                if f is None:
                    return px, py, None
                why = f if relief == SITE_RELIEF[-1] and r == 0 else why
    return x, y, why or 'no ground'


def _asset_rect(repo_assets, name):
    j = json.load(open(os.path.join(repo_assets, name + '.json'), encoding='utf-8'))
    xs, ys = [p[0] for p in j['footprint']], [p[1] for p in j['footprint']]
    return (min(xs), min(ys), max(xs), max(ys))


def plan(sites_path, repo_assets, towns, cx0, cy0, extra='', nq=32.0, placement_path=None, ferries=(), water=None, ground=None,
         log=print, window=None):
    """dict(custom=[(asset, x, y, yaw_deg, dz)], native=[(prefab, x, y, yaw_rad, rect)], obstacles=[Obstacle]).
    ferries: roads.py's ferry landings (x, y, heading to the water, rad), placed as kind 'ferry'. water(x, y): the
    river's water level or NaN (watermills move onto the nearest river bank within MILL_REACH m, wheel over it)."""
    sites = _read_sites(sites_path) if sites_path and os.path.exists(sites_path) else []
    avoid, moved, polys, left = [], {}, [], set()
    if window is not None:
        # a window build: {size, sea, roads, avoid}, the sites in it, each on its own ground, off its roads and waters
        all_ = window['run_sites'] if window.get('run_sites') is not None else sites
        sites = window_sites(all_, cx0, cy0, window['size'])
        out_ = {s['id'] for s in all_} - {s['id'] for s in sites}
        if window.get('keep') is not None:                    # the sites the land run has a reason for (land_growth_build.site_reasons)
            sites = [s for s in sites if s['id'] in window['keep']]
        unkept_ = {s['id'] for s in all_} - out_ - {s['id'] for s in sites}
        avoid = list(window.get('avoid', ()))
        roads_ = []
        for p, half in window.get('roads', ()):
            p = np.asarray(p, np.float64)
            if len(p) > 1:
                roads_.append((p, float(half), p.min(0), p.max(0)))
    custom, native, obstacles, counts = [], [], [], {}
    asked_k, built_k = {}, {}   # D068: per kind, the sites with a building to stand and those that got at least one piece
    rects = {}
    own = [(t.world[0] - cx0, t.world[1] - cy0, t.radius) for t in towns]

    taken = set()
    why = {}    # R-134: per site, why it could not stand
    if window is not None:
        why.update({i: f'outside the window (or within {WINDOW_RIM:.0f} m of its edge)' for i in out_})
        why.update({i: 'the land run gives it no reason' for i in unkept_})

    def refused(x, y, yaw, rect):
        """Why add() would refuse a building here (or None), adding nothing."""
        ob = Obstacle('test', x, y, yaw, rect)
        if any(math.hypot(x - ox, y - oy) < r + ob.radius + 3 * nq for ox, oy, r in own):
            return 'near a settlement'
        mine = ob.removed_quads(nq)
        if {(i + di, j + dj) for i, j in mine for di in (-1, 0, 1) for dj in (-1, 0, 1)} & taken:
            return 'next to another building (navmesh quads meet)'
        return None

    def add(kind_key, x, y, yaw, rect):
        ob = Obstacle(f'{kind_key}_{len(obstacles)}', x, y, yaw, rect)
        # Clear of settlements' own navmesh holes (three grid quads beyond their radius) and of other buildings'
        # quads (their removed quads plus a ring of one quad must not meet).
        if any(math.hypot(x - ox, y - oy) < r + ob.radius + 3 * nq for ox, oy, r in own):
            counts['skipped: near a settlement'] = counts.get('skipped: near a settlement', 0) + 1
            near_ = min(own, key=lambda o: math.hypot(x - o[0], y - o[1]) - o[2])
            why[kind_key] = f'near a settlement ({math.hypot(x - near_[0], y - near_[1]):.0f} m from a {near_[2]:.0f} m disc, needs {near_[2] + ob.radius + 3 * nq:.0f})'
            return None
        mine = ob.removed_quads(nq)
        grown = {(i + di, j + dj) for i, j in mine for di in (-1, 0, 1) for dj in (-1, 0, 1)}
        if grown & taken:
            counts['skipped: next to another building'] = counts.get('skipped: next to another building', 0) + 1
            why[kind_key] = 'next to another building (navmesh quads meet)'
            return None
        taken.update(mine)
        obstacles.append(ob)
        return ob
    for item in [p for p in extra.split(';') if p.strip()]:
        name, x, y, yaw = item.split(',')
        rects.setdefault(name, _asset_rect(repo_assets, name))
        # Explicit placements stand regardless; too close to a settlement or a building, they get no navmesh of their own.
        custom.append((name, float(x), float(y), float(yaw), 0.0))
        counts['explicit'] = counts.get('explicit', 0) + 1
        if not add(name, float(x) - cx0, float(y) - cy0, math.radians(float(yaw)), rects[name]):
            counts['explicit without navmesh'] = counts.get('explicit without navmesh', 0) + 1
    placement = read_placement(placement_path)
    # Ferry landings (heading = towards the water; the ferry asset's water side is -y, hence +90 deg below).
    sites = sites + [dict(id=f'ferry_{k}', kind='ferry', culture='*', x=fx + cx0, y=fy + cy0, heading=math.degrees(fh) + 180.0,
                          template='*') for k, (fx, fy, fh) in enumerate(ferries)]
    for s in sites:
        if s['kind'] == 'campground':
            continue   # campgrounds are empty until a camp is pitched (WILDERNESS_DESIGN 5: dynamic camps)
        key = (s['kind'], s['culture'])
        # wilderness.py's heading points from the road to the site; our models face -y, so the front faces the road.
        x, y, yaw = s['x'] - cx0, s['y'] - cy0, math.radians(s['heading'] - 90.0)
        if window is not None and FACE_ROAD[0] and faces_road(s['id'], s['heading']):
            yaw = math.radians(face_heading(s['id'], x, y, roads_) - 90.0)     # R-134: one heading for all read as copies
        pieces = (placement.get((s['kind'], s['culture'], s['template'])) or placement.get((s['kind'], s['culture'], '*')) or
                  placement.get((s['kind'], '*', s['template'])) or placement.get((s['kind'], '*', '*')))
        if pieces and any('watermill' in p[0] for p in pieces):
            snap = _river_bank(x, y, water, ground)
            if snap is None:
                counts['skipped: watermill without a river'] = counts.get('skipped: watermill without a river', 0) + 1
                why[s['id']] = 'watermill without a river'
                left.add(s['id'])
                continue
            x, y, yaw = snap
        if pieces is None and key in CUSTOM and os.path.exists(os.path.join(repo_assets, CUSTOM[key] + '.json')):
            pieces = [(CUSTOM[key], 0.0, 0.0, 0.0, '')]
        if pieces is None and key in NATIVE:
            pieces = [('native:' + NATIVE[key][0], 0.0, 0.0, 0.0, '')]
        if not pieces:
            continue
        if not str(s['id']).startswith('ob_'):     # R-134's own sites are optional: own_buildings_<scene>.tsv counts them, not D068's gate
            asked_k[s['kind']] = asked_k.get(s['kind'], 0) + 1
        # One obstacle per site: the union of its solid pieces' footprints, in the site's frame.
        boxes = []
        for asset, dx, dy, dyaw, flags in pieces:
            if 'nonav' in flags:
                continue
            if asset.startswith('native:'):
                r = next((rc for (pf, rc) in NATIVE.values() if pf == asset[7:]), (-3.0, -3.0, 3.0, 3.0))
            else:
                if not os.path.exists(os.path.join(repo_assets, asset + '.json')):
                    continue
                r = rects.setdefault(asset, _asset_rect(repo_assets, asset))
            c, sn = math.cos(dyaw), math.sin(dyaw)
            pts = [(dx + c * px - sn * py, dy + sn * px + c * py) for px, py in ((r[0], r[1]), (r[2], r[1]), (r[2], r[3]), (r[0], r[3]))]
            boxes.append((min(p[0] for p in pts), min(p[1] for p in pts), max(p[0] for p in pts), max(p[1] for p in pts)))
        rect = (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes)) if boxes else None
        if window is not None and not any('watermill' in p[0] for p in pieces):
            # (a marker with no navmesh hole stands on fit ground too)
            clear_ = None
            if str(s['id']).startswith('ob_') and rect is not None:
                # R-134: our own sites fit to a spot add() takes (plan 11-29: five pushed clear of a settlement were fitted
                # back in, four stopped next to another building's navmesh); the run's sites fit as before
                clear_ = lambda px_, py_, yaw_=yaw, rect_=rect: refused(px_, py_, yaw_, rect_)
            fx, fy, why_ = fit_site(x, y, yaw, rect or (-1.0, -1.0, 1.0, 1.0), ground, water, window.get('sea'), roads_, avoid,
                                  [(p[1], p[2]) for p in pieces if math.hypot(p[1], p[2]) < 40.0],
                                  ring_spots(s['kind'], s['heading'], s.get('radius', 0.0)) if WILD_RING[0] else (), clear=clear_)
            if why_ is not None:
                counts[f'skipped: {why_}'] = counts.get(f'skipped: {why_}', 0) + 1
                why[s['id']] = why_
                left.add(s['id'])
                continue
            if (fx, fy) != (x, y):
                counts['moved to fit the ground'] = counts.get('moved to fit the ground', 0) + 1
            x, y = fx, fy
        if rect is not None and not add(s['id'], x, y, yaw, rect):
            left.add(s['id'])
            continue
        if window is not None:
            moved[s['id']] = (x, y)
            if rect is not None:
                r_ = max(math.hypot(px, py) for px in (rect[0], rect[2]) for py in (rect[1], rect[3]))
                avoid.append((x, y, r_))
                polys.append((s['id'], obstacles[-1].footprint_world(), (x, y, r_)))
        c, sn = math.cos(yaw), math.sin(yaw)
        n_site_ = 0
        for asset, dx, dy, dyaw, flags in pieces:
            px, py, pyaw = x + c * dx - sn * dy, y + sn * dx + c * dy, yaw + dyaw
            if asset.startswith('native:'):
                r = next((rc for (pf, rc) in NATIVE.values() if pf == asset[7:]), (-3.0, -3.0, 3.0, 3.0))
                dz = next((float(fl[3:]) for fl in flags.split(',') if fl.startswith('dz=')), None)
                native.append((asset[7:], px, py, pyaw, r, dz))
            elif os.path.exists(os.path.join(repo_assets, asset + '.json')):
                dz = next((float(fl[3:]) for fl in flags.split(',') if fl.startswith('dz=')), 0.0)
                custom.append((asset, px + cx0, py + cy0, math.degrees(pyaw), dz))
            else:
                continue
            label = f"{s['kind']} {s['culture']}: {asset}"
            counts[label] = counts.get(label, 0) + 1
            n_site_ += 1
        if n_site_:
            built_k[s['kind']] = built_k.get(s['kind'], 0) + 1
    log(f'wild buildings: {len(custom)} runtime assets and {len(native)} native pieces, {len(obstacles)} navmesh obstacles; ' +
        ', '.join(f'{k} {v}' for k, v in sorted(counts.items())))
    # a window's game file holds no site whose building could not stand (its people would be at a spot in water or on a road)
    return dict(custom=custom, native=native, obstacles=obstacles, sites=[s for s in sites if window is None or s['id'] not in left],
                moved=moved, polys=polys, left=left, why=why, kinds=dict(asked=asked_k, built=built_k))


def write_custom(M, scene, custom, cx0=0.0, cy0=0.0):
    """custom_assets_<scene>.tsv for CustomAssets.cs: asset, x, y, z ('auto' or 'auto+<dz>'), yaw degrees; scene metres (custom's are map
    metres: a whole map's are the same)."""
    with open(os.path.join(M, f'custom_assets_{scene}.tsv'), 'w', encoding='utf-8') as fh:
        for n, x, y, yaw, dz in custom:
            z = 'auto' if not dz else f'auto+{dz:g}'
            fh.write(f'{n}\t{x - cx0:.2f}\t{y - cy0:.2f}\t{z}\t{yaw:.1f}\n')


def xml(native, ground):
    """The native pieces as one static group (cwe_wild), each at the lowest ground under its footprint; a piece with a
    dz (placement.tsv's flag) stands that high above the piece before it (a windmill's fan on its mill)."""
    kids = []
    base = None
    for prefab, x, y, yaw, rect, *rest in native:
        dz = rest[0] if rest else None
        c, s = math.cos(yaw), math.sin(yaw)
        pts = [(x + c * px - s * py, y + s * px + c * py) for px, py in ((rect[0], rect[1]), (rect[2], rect[1]), (rect[2], rect[3]), (rect[0], rect[3]), (0, 0))]
        if dz is not None and base is not None:
            z = base + dz
        else:
            z = min(ground(px, py) for px, py in pts)
            base = z
        kids.append(f'<game_entity prefab="{prefab}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" rotation_euler="0.000, 0.000, {yaw:.6f}"/></game_entity>')
    return (f'<game_entity name="cwe_wild" mobility="0"><transform position="0.000, 0.000, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
            f'<children>{"".join(kids)}</children></game_entity>')


def quad_mask(obstacles, nq, nres):
    """Grid quads (nres x nres, [j, i]) the buildings take out of the grid (block and transition quads)."""
    keep = np.ones((nres, nres), bool)
    for o in obstacles:
        for i, j in o.removed_quads(nq):
            if 0 <= i < nres and 0 <= j < nres:
                keep[j, i] = False
    return keep


def bake(navm, obstacles, NH, nq, ground, grid_maps, add_face, cw, walkable=None):
    """The fine cells and transition fans of each building, joined to the grid's own vertices and edges.
    grid_maps(o) -> (vmap, emap, counts) round the building; add_face = settlement_nav._add_face. walkable(x, y): dry
    ground (fine cells over water are left out); a fan is only made where the grid has both of its far corners."""
    faces0, cells, fans = len(navm.faces), 0, 0
    sub = int(round(nq / CELL))
    for o in obstacles:
        i0, i1, j0, j1 = o.block(nq)
        vmap, emap, counts = grid_maps(o)
        navm._edge_faces, navm._face_keys = counts, set()

        def gkey(gi, gj):
            return ('p', round(gi * nq, 3), round(gj * nq, 3), round(float(NH[gj, gi]), 3))

        def point(fx, fy):
            """A fine lattice point (fine indices: x = fx * CELL): its key and position. Grid vertices keep the grid's
            key and height; points on a grid edge take the edge's linear height (the fans lie on it); others the
            ground."""
            gi, ri = divmod(fx, sub)
            gj, rj = divmod(fy, sub)
            x, y = fx * CELL, fy * CELL
            if ri == 0 and rj == 0:
                return gkey(gi, gj), (x, y, float(NH[gj, gi]))
            on_block_edge = (fx in (i0 * sub, (i1 + 1) * sub) and j0 * sub <= fy <= (j1 + 1) * sub) or                             (fy in (j0 * sub, (j1 + 1) * sub) and i0 * sub <= fx <= (i1 + 1) * sub)
            if on_block_edge:
                if ri == 0:
                    z = float(NH[gj, gi] * (1 - rj / sub) + NH[gj + 1, gi] * (rj / sub))
                else:
                    z = float(NH[gj, gi] * (1 - ri / sub) + NH[gj, gi + 1] * (ri / sub))
            else:
                z = float(ground(x, y))
            return ('f', round(x, 3), round(y, 3)), (x, y, z)

        def face(pts_keys):
            keys = [k for k, _ in pts_keys]
            pts = [p for _, p in pts_keys]
            if cw(*pts[:3]):
                pts, keys = pts[::-1], keys[::-1]
            return add_face(navm, pts, vmap, emap, (2, 0, 0, 0, -1), keys=keys, min_area=0.01)
        # Fine cells over the block, minus the footprint.
        for fy in range(j0 * sub, (j1 + 1) * sub):
            for fx in range(i0 * sub, (i1 + 1) * sub):
                if o.blocked((fx + 0.5) * CELL, (fy + 0.5) * CELL):
                    continue
                if walkable is not None and not all(walkable(px * CELL, py * CELL) for px, py in ((fx, fy), (fx + 1, fy), (fx + 1, fy + 1), (fx, fy + 1))):
                    continue
                cells += face([point(fx, fy), point(fx + 1, fy), point(fx + 1, fy + 1), point(fx, fy + 1)])
        # Transition fans: each edge neighbour of the block, fanned from its far corner over the shared side's points.
        for i in range(i0, i1 + 1):
            for j, far, side in ((j0 - 1, j0 - 1, j0), (j1 + 1, j1 + 2, j1 + 1)):
                side_pts = [point(fx, side * sub) for fx in range(i * sub, (i + 1) * sub + 1)]
                fa, fb = (gkey(i, far), (i * nq, far * nq, float(NH[far, i]))), (gkey(i + 1, far), ((i + 1) * nq, far * nq, float(NH[far, i + 1])))
                if fa[0] not in vmap or fb[0] not in vmap:
                    continue   # no grid quad there (water, a settlement): nothing to join to
                for k in range(len(side_pts) - 1):
                    fans += face([fa, side_pts[k], side_pts[k + 1]])
                fans += face([fa, side_pts[-1], fb])
        for j in range(j0, j1 + 1):
            for i, far, side in ((i0 - 1, i0 - 1, i0), (i1 + 1, i1 + 2, i1 + 1)):
                side_pts = [point(side * sub, fy) for fy in range(j * sub, (j + 1) * sub + 1)]
                fa, fb = (gkey(far, j), (far * nq, j * nq, float(NH[j, far]))), (gkey(far, j + 1), (far * nq, (j + 1) * nq, float(NH[j + 1, far])))
                if fa[0] not in vmap or fb[0] not in vmap:
                    continue   # no grid quad there (water, a settlement): nothing to join to
                for k in range(len(side_pts) - 1):
                    fans += face([fa, side_pts[k], side_pts[k + 1]])
                fans += face([fa, side_pts[-1], fb])
    del navm._edge_faces, navm._face_keys
    return len(navm.faces) - faces0, cells, fans
