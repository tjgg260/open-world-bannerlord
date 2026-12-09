r"""Holes in the world's grid navmesh round solid things (the coordinator, 2026-11-07, from the user's report: "AI walks into
rocks, as if they aren't there"; build_native_scene --nav-obstacles SOURCES).

Why: outside each settlement's authored navmesh the world's navmesh is a plain grid of 32 m quads with no holes. The
flora cells' trunks and big rocks collide round the player (FloraBodies, flora_bodies on by default), and so do the
countryside's and the hybrid's props (rocks, logs, fences, haystacks). Native AI follows the navmesh and doesn't steer
round static bodies -- native scenes rely on navmeshes cut round them -- so agents walk into the rocks and stick.

What:
  sources      before the grid is built, every solid thing the build will place outside the settlements:
               'rocks'   the flora cells' big rocks (rock_new kinds, a dome of 0.8 x bb_radius x scale when that radius is
                         1 m or more: FloraBodies.AddRockDome), from the same tile and settlement plans flora_cells makes;
               'trunks'  the flora cells' bodied trunks (native capsules: a disc of TRUNK_R x scale), optional;
               'props'   countryside.xml's placements (collect=);
               'hybrid'  hybrid_build.outskirts_xml's placements (collect=);
               each prefab only if its prefab has a collision shape (<physics shape="bo_...">), sized from the engine's own
               piece boxes (native_boxes_*.tsv) or, for fences and logs, as lines of their measured length.
  the cut      every grid quad an obstacle (grown by MARGIN, the agent's radius) touches is rebuilt from free rectangles on
               a LATTICE m raster; its walkable edge neighbours are rebuilt as one face each. A face with only its own
               corners is a quad; one with a neighbour's corner on a side is a fan of triangles round its middle, so every
               edge is shared exactly (no T-junctions) and no face has more than 4 corners or a straight one: the engine's
               navmesh merge at load crashed (Native+0x3FFC08) on 5-32-corner faces, which native navmeshes never hold.
  keep-out     nothing is cut within KEEP_OUT m of a settlement's footprint (its grid hole and the zipper that joins its
               authored navmesh), of a wild building's block, or of a city; those obstacles are counted, not cut.
Off (no --nav-obstacles): this module is not imported; the navmesh is today's byte for byte.
"""
import collections
import math
import os
import re
import time
import xml.etree.ElementTree as ET

import numpy as np

LATTICE = 1.0          # m, the raster the cut quads are rebuilt on
MARGIN = 0.6           # m round an obstacle kept off the navmesh (agent radius; wild_build.MARGIN)
MIN_R = 0.45           # m: a footprint under this radius is not cut (agents brush past it)
MAX_SIDE = 16          # lattice cells a rectangle side at most (its corners stay under 64)
MAX_CORNERS = 64       # NMG faces take 3-64 corners (nmg.read)
KEEP_OUT = 40.0        # m past a settlement's footprint where nothing is cut (its hole loop's quads reach ~radius + 61 m; the quad ring and the one-quad growth add the rest)
TRUNK_R = 0.35         # m a bodied trunk's disc at scale 1 (an estimate: native trunk capsules aren't dumped)
FENCE_HW = 0.12        # m half thickness of a fence line
LOG_HW = 0.35          # m half thickness of a log line
INTS = (2, 0, 0, 0, -1)
FLORA_ROCK_MIN = 1.0   # m: FloraBodies gives a rock a dome from this bounding radius (battle_settings flora_bodies_rock_min_m)
CUT = {'mode': 'outline'}   # 'outline': traced, simplified outlines triangulated (nav_outline.py); 'rects': build 71's
                            # 1 m rectangles and fans (hy0n). (A dict: the builder's switch sets it.)
OUTLINE_TOL = 0.9          # lattice cells an outline may give up to its hole when simplified (Recast's default is 1.3)
# --nav-obstacles-z ground: the rebuilt faces' lattice points (all but the grid's own corners) at the terrain's height, not
# the 32 m grid's bilinear height. On the hill rock's slope the grid's planes sit 1.4-2 m off the ground and the walker turned
# back and forth 4-5 m past the hole's corner (hy0n / hy4, 2026-11-08). None = the grid's height (today's navmesh).
GROUND = [None]
GROUND_V = [None]   # the same ground on arrays (FIT's checks); None = GROUND[0] point by point
# --nav-obstacles-fit UP,DOWN: the rebuilt quads' faces follow the ground (lattice points at GROUND's height), each rebuilt
# quad split into 2, 4 or 8 squares a side until no face has ground more than UP m over its plane or DOWN m under it. The
# engine drops an agent's face once he stands ~1.5 m over it -- and as far under: the test is |dz| < 1.5 (0x3fce40, 1.5f at 0xB2FDFC): hill walks, runs 20261108_101803 /
# _102042. The neighbours (F) stay whole -- their outer edges meet the plain grid -- so their faces are counted, not fixed.
FIT = [None]
FIT_MAX_LEVEL = 3   # 4 m squares
# --bridge-deck-faces (the walker that walked off site 49's bank on Mini, 2026-11-08): today every grid point within 0.75
# quad (24 m) of a bridge's road line takes the deck's height (build_native_scene.py's navmesh step), so the deck's walkable
# plane reaches a median 17 m past the real deck over the gorge on live's 62 bridges, and 24 decks have no grid point on them
# at all. With the switch each deck is its own faces: the quads it touches are rebuilt here (the cut's machinery) with the
# deck's own footprint at its height, the road past each end (its ramp) walkable, and the ground beside the deck kept apart
# from it where it lies more than DECK_GAP_DZ off the deck's height. Grid points only over the deck take its height.
DECK_SIDE = 0.9       # m in from each side of a piece's width: the parapet and an agent's radius
DECK_GAP = 2.0        # m round a deck's footprint where off-height ground is blocked (no face from the deck down to it): its
                      # cells' corners lie over DECK_GAP - 0.71 m from the deck, past DECK_Z_REACH
DECK_Z_REACH = 0.75   # m from a deck's footprint where points take its height: every deck cell's corners (0.71 m at most)
DECK_GAP_DZ = 1.0     # m: ground beside a deck more than this over or under it counts as off its height
DECK_END_DZ = 4.0     # m: past a deck's ends (its ramp, its bank) the step off it may be this much (the ramp's smoothing on
                      # the ~6 m height grid leaves the ground there 1-2 m under the deck)
DECK_RAMP = 24.0      # m of the road past each deck end kept walkable (its ramp), so the deck reaches the grid
DECK_WIDTH = 7.0      # m: a kind with no dumped piece
DECK_FIT = (1.0, 1.0)  # the decks' quads follow the ground to this (m over, under), FIT or not
DECK_FIT_MAX_LEVEL = 4  # 2 m squares at most there (a ramp's side falls 1 in 1.5)
DECKS = [None]        # the bake's deck rules (prepare): dict(decks, A {quad: [deck index]}, kept, g, gv, g2)
LOG = re.compile(r'^log_(?!bench)|_log_|trunk', re.I)
FENCE = re.compile(r'fence', re.I)


class Ob:
    """An obstacle: a convex polygon (CCW, scene coordinates) and where it came from."""
    __slots__ = ('src', 'name', 'poly', 'lo', 'hi')

    def __init__(self, src, name, poly):
        self.src, self.name = src, name
        self.poly = np.asarray(poly, np.float64)
        self.lo, self.hi = self.poly.min(0), self.poly.max(0)


def circle(src, name, x, y, r, n=8):
    a = np.arange(n) * (2 * math.pi / n)
    return Ob(src, name, np.stack([x + r * np.cos(a), y + r * np.sin(a)], -1))


def rect(src, name, x, y, yaw, hl, hw):
    c, s = math.cos(yaw), math.sin(yaw)
    pts = [(-hl, -hw), (hl, -hw), (hl, hw), (-hl, hw)]
    return Ob(src, name, [(x + c * u - s * v, y + s * u + c * v) for u, v in pts])


# --- bridge decks (--bridge-deck-faces) ---------------------------------------------------------------------------------

class Deck:
    """A bridge's walkable deck: the rectangle along its road line a-b (both ends on the banks: bridges.BANK), half as wide
    as its piece less DECK_SIDE, at the deck's height; and its two ramps, the road's corridor DECK_RAMP m past each end, as
    wide as bridges.RAMP_HALF (4 m) each side. Polygons CCW, scene coordinates."""

    def __init__(self, k, a, b, z, half, ramp_half=4.0):
        self.k, self.z, self.half = k, float(z), float(half)
        a, b = np.asarray(a, np.float64)[:2], np.asarray(b, np.float64)[:2]
        self.L = float(np.hypot(*(b - a))) or 1e-6
        u = (b - a) / self.L
        n = np.array([-u[1], u[0]])
        self.a, self.b, self.u = a, b, u
        self.poly = np.array([a - n * half, b - n * half, b + n * half, a + n * half])
        r = ramp_half
        self.ramps = [np.array([a - u * DECK_RAMP - n * r, a - n * r, a + n * r, a - u * DECK_RAMP + n * r]),
                      np.array([b - n * r, b + u * DECK_RAMP - n * r, b + u * DECK_RAMP + n * r, b + n * r])]
        pts = np.concatenate([self.poly] + self.ramps)
        self.lo, self.hi = pts.min(0), pts.max(0)

    def ends(self, C):
        """Points of C (n, 2) on the deck within 2 m of either end: (at a, at b) masks."""
        t = (C - self.a) @ self.u
        s = np.abs((C - self.a) @ np.array([-self.u[1], self.u[0]]))
        on = s <= self.half
        return on & (t >= 0) & (t <= 2.0), on & (t >= self.L - 2.0) & (t <= self.L)


def deck_plan(bridge_decks, kinds, dims, nq, nres, towns, cx0, cy0, wild_keep):
    """(decks, band): bridge_decks [(a, b, z)] (build_native_scene) as Decks, and the ones that keep the old band -- a deck
    with a quad within a settlement's keep-out (keep_out_mask, grown by one quad), whose grid hole and zipper own the ground
    there -- as (a, b, z)."""
    ko = keep_out_mask(nres, nq, towns, cx0, cy0, removed=wild_keep)
    ko_g = ko.copy()
    ko_g[1:, :] |= ko[:-1, :]; ko_g[:-1, :] |= ko[1:, :]; ko_g[:, 1:] |= ko[:, :-1]; ko_g[:, :-1] |= ko[:, 1:]
    decks, band = [], []
    for k, (a_, b_, z_) in enumerate(bridge_decks):
        kind = kinds[k] if k < len(kinds) else None
        width = float((dims or {}).get(kind, {}).get('width', DECK_WIDTH))
        d = Deck(k, a_, b_, z_, max(0.5, width / 2 - DECK_SIDE))
        if any(ko_g[j, i] for i, j in deck_quads(d, nq, nres)):
            band.append((a_, b_, z_))
        else:
            decks.append(d)
    return decks, band


def deck_quads(d, nq, nres):
    """The grid quads (i, j) a deck's footprint or ramps reach, DECK_GAP round them included."""
    g = DECK_GAP + LATTICE
    i0, i1 = max(0, int((d.lo[0] - g) // nq)), min(nres - 1, int((d.hi[0] + g) // nq))
    j0, j1 = max(0, int((d.lo[1] - g) // nq)), min(nres - 1, int((d.hi[1] + g) // nq))
    sub = int(round(nq / LATTICE))
    cc = (np.arange(sub) + 0.5) * (nq / sub)
    CX, CY = np.meshgrid(cc, cc)
    out = []
    for i in range(i0, i1 + 1):
        for j in range(j0, j1 + 1):
            C = np.stack([CX.ravel() + i * nq, CY.ravel() + j * nq], -1)
            if any((_dist(C, P) <= g).any() for P in [d.poly] + d.ramps):
                out.append((i, j))
    return out


def deck_band(NH, dry, nq, nres, band):
    """The old rule for the decks that keep it (deck_plan's band): grid points within 0.75 quad of the road line carry the
    deck. (build_native_scene.py's navmesh step, as it was.)"""
    gx_ = np.arange(nres + 1) * nq
    GX, GY = np.meshgrid(gx_, gx_)
    nd = 0
    for a_, b_, z_ in band:
        v_ = b_ - a_
        L_ = float(np.hypot(*v_)) or 1.0
        t_ = np.clip(((GX - a_[0]) * v_[0] + (GY - a_[1]) * v_[1]) / (L_ * L_), 0, 1)
        dd = np.hypot(GX - (a_[0] + t_ * v_[0]), GY - (a_[1] + t_ * v_[1]))
        on = dd <= 0.75 * nq
        NH[on] = z_
        dry[on] = True
        nd += int(on.sum())
    return nd


def deck_unford(deep_nh, deep0, nq, nres, bridge_decks):
    """The fords rule (grid points within a quad of a road stay walkable over deep water) not under a bridge: within 0.75
    quad of each road line a-b the deep points stay deep (the old band made them the deck instead). Returns the count."""
    gx_ = np.arange(nres + 1) * nq
    GX, GY = np.meshgrid(gx_, gx_)
    n = 0
    for a_, b_, z_ in bridge_decks:
        v_ = b_ - a_
        L_ = float(np.hypot(*v_)) or 1.0
        t_ = np.clip(((GX - a_[0]) * v_[0] + (GY - a_[1]) * v_[1]) / (L_ * L_), 0, 1)
        on = np.hypot(GX - (a_[0] + t_ * v_[0]), GY - (a_[1] + t_ * v_[1])) <= 0.75 * nq
        n += int((on & deep0 & ~deep_nh).sum())
        deep_nh[on] = deep0[on]
    return n


def deck_points(NH, nq, nres, decks):
    """Grid points over a deck's footprint (within LATTICE of it) take its height: the rebuilt faces' grid corners there."""
    n = 0
    for d in decks:
        i0, i1 = max(0, int(math.floor((d.poly[:, 0].min() - LATTICE) / nq))), min(nres, int(math.ceil((d.poly[:, 0].max() + LATTICE) / nq)))
        j0, j1 = max(0, int(math.floor((d.poly[:, 1].min() - LATTICE) / nq))), min(nres, int(math.ceil((d.poly[:, 1].max() + LATTICE) / nq)))
        for i in range(i0, i1 + 1):
            for j in range(j0, j1 + 1):
                if _dist(np.array([[i * nq, j * nq]], np.float64), d.poly)[0] <= DECK_Z_REACH:
                    NH[j, i] = d.z
                    n += 1
    return n


def deck_ground(g, gv, decks, by_quad, nq):
    """g and gv with each deck's height within LATTICE of its footprint: the rebuilt faces' heights there (and FIT's
    ground). by_quad {quad: [deck index]}."""
    def g2(x, y):
        for k in by_quad.get((int(x // nq), int(y // nq)), ()):
            d = decks[k]
            if _dist(np.array([[x, y]], np.float64), d.poly)[0] <= DECK_Z_REACH:
                return d.z
        return float(g(x, y))

    def gv2(x, y):
        X, Y = np.asarray(x, np.float64), np.asarray(y, np.float64)
        out = np.array(gv(X, Y), np.float64, copy=True)
        if out.ndim == 0 or not len(out):
            return out
        lo, hi = np.array([X.min(), Y.min()]), np.array([X.max(), Y.max()])
        C = None
        for d in decks:
            if (d.hi < lo - LATTICE).any() or (d.lo > hi + LATTICE).any():
                continue
            C = np.stack([X.ravel(), Y.ravel()], -1) if C is None else C
            m = (_dist(C, d.poly) <= DECK_Z_REACH).reshape(out.shape)
            out[m] = d.z
        return out
    return g2, gv2


# --- sizes and bodies -------------------------------------------------------------------------------------------------

class Sizes:
    """Which prefabs collide and how big they are (prefab XML and the engine's piece boxes)."""

    def __init__(self, modules, module_dir, fence_len=None, log=print):
        self.body = {}
        for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC', os.path.basename(module_dir.rstrip('\\/'))):
            d = os.path.join(modules, m, 'Prefabs')
            if not os.path.isdir(d):
                continue
            for f in sorted(os.listdir(d)):
                if not f.endswith('.xml'):
                    continue
                try:
                    root = ET.parse(os.path.join(d, f)).getroot()
                except ET.ParseError:
                    continue
                for e in root:
                    n = e.get('name')
                    if n and n not in self.body:
                        self.body[n] = any(p.get('shape') for p in e.iter('physics'))
        self.extent = {}
        boxes = [os.path.join(module_dir, f) for f in os.listdir(module_dir) if f.startswith('native_boxes_') and f.endswith('.tsv')]
        for p in sorted(boxes, key=os.path.getsize, reverse=True)[:1]:
            for line in open(p, encoding='utf-8'):
                c = line.rstrip('\n').split('\t')
                if len(c) < 8:
                    continue
                n = re.sub(r'\.\d+$', '', c[1])
                try:
                    m_ = max(float(c[5]) - float(c[2]), float(c[6]) - float(c[3]))
                except ValueError:
                    continue
                if m_ > 0.05 and (n not in self.extent or m_ < self.extent[n]):
                    self.extent[n] = m_
        self.fence_len = dict(fence_len or {})
        self.unsized = collections.Counter()
        log(f'nav obstacles: {sum(self.body.values())} of {len(self.body)} prefabs collide; {len(self.extent)} sized from the engine boxes')

    def obstacle(self, src, name, x, y, yaw, scale=1.0):
        if not self.body.get(name):
            return None
        ext = self.extent.get(name)
        if FENCE.search(name):
            L = self.fence_len.get(name) or (ext / 0.71 if ext else None)   # (the boxes' smallest is mostly a diagonal piece)
            if L is None:
                self.unsized[name] += 1
                return None
            return rect(src, name, x, y, yaw, 0.5 * L * scale, FENCE_HW)
        if ext is None:
            self.unsized[name] += 1
            return None
        if LOG.search(name):
            return rect(src, name, x, y, yaw, 0.5 * ext * 1.2 * scale, LOG_HW * scale)
        r = 0.45 * ext * scale
        return circle(src, name, x, y, r) if r >= MIN_R else None


def from_placements(placements, sizes, src):
    """[(prefab or mesh, x, y, yaw, scale, tag)] (scene coordinates) -> obstacles."""
    out = []
    for name, x, y, yaw, scale, _ in placements:
        o = sizes.obstacle(src, name, x, y, yaw, scale)
        if o is not None:
            out.append(o)
    return out


# --- flora --------------------------------------------------------------------------------------------------------------

def flora_kinds(modules):
    """{kind: (has a body, rock bounding radius or 0)} from flora_kinds.xml (flora_cells.body_meshes' rule, per kind)."""
    out = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            n = k.get('name') or ''
            if any(f.get('name') == 'is_grass' and f.get('value') == 'true' for f in k.iter('flag')):
                continue
            body = any(v.get('body_name') for v in k.iter('flora_variation'))
            rr = [float(v.get('bb_radius')) for v in k.iter('flora_variation') if v.get('bb_radius')]
            out[n] = (body, max(rr) if (n.startswith('rock_new') and rr) else 0.0)
    return out


class _RoadHash:
    """Distance to the nearest road (half width taken off): flora_cells.RoadClear's drop, for the same instances."""

    def __init__(self, roads, cell=32.0):
        self.cell, self.segs = cell, []
        self.grid = collections.defaultdict(list)
        for pts, half in roads or ():
            pts = np.asarray(pts, np.float64)
            for a, b in zip(pts[:-1], pts[1:]):
                k = len(self.segs)
                self.segs.append((a, b, half))
                lo, hi = np.minimum(a, b) - 12.0, np.maximum(a, b) + 12.0
                for cx in range(int(lo[0] // cell), int(hi[0] // cell) + 1):
                    for cy in range(int(lo[1] // cell), int(hi[1] // cell) + 1):
                        self.grid[(cx, cy)].append(k)

    def past_edge(self, x, y):
        best = 1e9
        for k in self.grid.get((int(x // self.cell), int(y // self.cell)), ()):
            a, b, half = self.segs[k]
            ab = b - a
            t = min(1.0, max(0.0, float(((x - a[0]) * ab[0] + (y - a[1]) * ab[1]) / (ab @ ab or 1e-9))))
            best = min(best, math.hypot(x - a[0] - t * ab[0], y - a[1] - t * ab[1]) - half)
        return best


def flora_bodied(inst, kinds, rocks=True, trunks=False):
    """(instance count, [(src, name, x, y, r)]): the plan's instances that become obstacles (a rock's dome, a bodied trunk),
    in the plan's order. All an obstacle needs of an instance, so a tile's share is small enough to keep in the build cache."""
    out = []
    for name, flag, f in inst:
        k = kinds.get(name)
        if k is None:
            continue
        body, rock = k
        sc = math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2)
        x, y = f[12], f[13]
        if not body and rock * sc >= FLORA_ROCK_MIN:
            if not rocks:
                continue
            r, src = 0.8 * round(rock * sc * 4) / 4, 'rocks'     # FloraBodies.AddRockDome's base hexagon
        elif body and trunks:
            r, src = TRUNK_R * sc, 'trunks'
        else:
            continue
        out.append((src, name, x, y, r))
    return len(inst), out


class _WindowCache:
    """flora_cells._Cached's rule for one plan's product: kept under a key of what the plan reads besides the grids
    (the tile, its neighbours, the scene files, the settlements in reach), and on a hit checked against the windows of the
    grids its ground and water probes were asked for (bake_entities._window_digest): a height change elsewhere keeps it."""

    def __init__(self, name, code, grids):
        import build_cache
        self.stage = build_cache.Stage(name, code, compress=True)
        self.sp, self.gg, self.wg = grids

    def _digest(self, box, g):
        import bake_entities as be
        return be._window_digest(box, g, self.sp)[1]

    def get(self, key, plan, ground, water_at):
        import bake_entities as be
        got = self.stage.get(key)
        if got is not None:
            if self._digest(got['gbox'], self.gg) == got['gdig'] and self._digest(got['wbox'], self.wg) == got['wdig']:
                return got['product']
            self.stage.hits -= 1
            self.stage.misses += 1
        gp, wp = be._Probe(ground), be._Probe(water_at) if water_at is not None else None
        product = plan(gp, wp)
        wbox = wp.box if wp else None
        self.stage.put(key, dict(product=product, gbox=gp.box, gdig=self._digest(gp.box, self.gg), wbox=wbox,
                                 wdig=self._digest(wbox, self.wg)))
        return product


def flora_obstacles(tiles, towns, scene_obj_dirs, M, modules, origin, tile_spacing, ground, min_ground=None, water_at=None,
                    roads=None, road_margin=0.0, rocks=True, trunks=False, settlement_min_ground=None, log=print, grids=None):
    """The flora cells' bodied instances as obstacles: the same plans flora_cells.build makes (tile_flora.plan over the tiles,
    plan_settlements over the settlements), its road clearing applied (--flora-clear-roads).
    grids (sp, [ground grids], [water grids]): what ground and water_at read. Given (and the build cache on), each tile's and
    each settlement's share is planned on its own and kept in the build cache (nav_flora_tile / nav_flora_settlement, the
    flora cells' keys): a rebuild replans only the tiles whose inputs changed (the whole plan was ~18 min of every hw2 build),
    and no build holds the map's 7.5 M instances at once. The obstacles are the same, in the same order. None: one plan."""
    import build_cache
    import tile_flora
    kinds = flora_kinds(modules)
    everywhere = [(26000.0, 26000.0, 1e7)]
    if grids is None or not build_cache.enabled():
        inst = tile_flora.plan(tiles, everywhere, scene_obj_dirs, M, ground, towns, tile_spacing, origin, min_ground=min_ground,
                               water_at=water_at, quiet=True)
        inst += tile_flora.plan_settlements(towns, everywhere, scene_obj_dirs, ground, origin, water_at=water_at, quiet=True,
                                            min_ground=settlement_min_ground)
        n_inst, cand = flora_bodied(inst, kinds, rocks, trunks)
        del inst
    else:
        n_inst, cand = _flora_bodied_cached(tiles, towns, scene_obj_dirs, M, modules, origin, tile_spacing, ground, min_ground,
                                            water_at, rocks, trunks, settlement_min_ground, kinds, everywhere, grids, log)
    rh = _RoadHash(roads) if roads is not None else None
    out, st = [], collections.Counter()
    for src, name, x, y, r in cand:
        if rh is not None and rh.past_edge(x, y) < road_margin + (r if src == 'rocks' else 0.0):
            st['cleared off a road'] += 1
            continue
        out.append(circle(src, name, x, y, r, n=6))
        st[src] += 1
    log(f'nav obstacles: flora {dict(st)} of {n_inst} instances')
    return out


def flora_keys(tiles, towns, scene_obj_dirs, modules, tile_spacing, stage_t, stage_s):
    """The per-tile and per-settlement keys (flora_cells.build's: the tile, its neighbours' centres, its scene's flora.bin and
    terrain.bin stamps, the placement of the settlements within its reach; a settlement's placement, scene stamp, heights
    digest and flora.bin stamp)."""
    import flora_cells as fc
    import ground_stats as gs
    import tile_flora
    D = tile_spacing
    near_tiles = {}
    for k, t in enumerate(tiles):
        near_tiles.setdefault((int(t[0] // D), int(t[1] // D)), []).append(k)
    town_keys = [(t, fc._town_key(t)) for t in towns]
    tk = []
    for k, t in enumerate(tiles):
        sid, reach = t[3], 1200.0 + 1.5 * t[6]
        sd = gs.scene_dir(modules, sid)
        near = [tiles[j][:2] for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in near_tiles.get((int(t[0] // D) + dx, int(t[1] // D) + dy), ()) if j != k]
        tk.append(stage_t.key(t, near, fc._stamp(tile_flora._flora_path(sid, scene_obj_dirs)), fc._stamp(os.path.join(sd, 'terrain.bin') if sd else None),
                              [q for s_, q in town_keys if abs(t[0] - s_.world[0]) < reach and abs(t[1] - s_.world[1]) < reach]))
    sk = [stage_s.key(fc._town_key(t), getattr(t, 'scene_stamp', None), getattr(t, 'h_digest', None),
                      fc._stamp(tile_flora._flora_path(t.scene, scene_obj_dirs))) for t in towns]
    return tk, sk


def _flora_bodied_cached(tiles, towns, scene_obj_dirs, M, modules, origin, tile_spacing, ground, min_ground, water_at, rocks, trunks,
                         settlement_min_ground, kinds, everywhere, grids, log):
    import build_cache
    import ground_layers as gl
    import tile_flora
    sp, gg, wg = grids
    code = build_cache.digest(build_cache.code_of('tile_flora.py', fn=(gl.harvest_heights, flora_bodied, flora_kinds)), sorted(kinds.items()),
                              FLORA_ROCK_MIN, TRUNK_R, bool(rocks), bool(trunks), tuple(origin), min_ground, tile_spacing, settlement_min_ground)
    ct = _WindowCache('nav_flora_tile', code, (sp, list(gg), list(wg)))
    cs = _WindowCache('nav_flora_settlement', code, (sp, list(gg), list(wg)))
    tk, sk = flora_keys(tiles, towns, scene_obj_dirs, modules, tile_spacing, ct.stage, cs.stage)
    caches = ({}, {})
    n_inst, cand = 0, []
    for k in range(len(tiles)):
        n, c = ct.get(tk[k], lambda g_, w_: flora_bodied(tile_flora.plan(tiles, everywhere, scene_obj_dirs, M, g_, towns, tile_spacing, origin,
                                                                          min_ground=min_ground, water_at=w_, only={k}, caches=caches, quiet=True),
                                                         kinds, rocks, trunks), ground, water_at)
        n_inst += n
        cand += c
    caches[0].clear()
    caches[1].clear()     # (the scenes' flora, read once for all their tiles)
    ct.stage.report(log)
    for i, t in enumerate(towns):
        n, c = cs.get(sk[i], lambda g_, w_: flora_bodied(tile_flora.plan_settlements([t], everywhere, scene_obj_dirs, g_, origin, water_at=w_,
                                                                                     quiet=True, min_ground=settlement_min_ground),
                                                         kinds, rocks, trunks), ground, water_at)
        n_inst += n
        cand += c
    cs.stage.report(log)
    return n_inst, cand


def prepare(a, M, modules, towns, scene_obj_dirs, tiles, cx0, cy0, H, sp, NH, nq, nres, walk, wild_keep, cs_plan, road_segments,
            water_at, min_ground, log=print, decks=None, water_grids=None, extra=()):
    """Every obstacle of the sources a.nav_obstacles names, and the plan of the cut: dict(obs, A, F, keep) -- keep is the
    [j, i] mask the grid is built with (the rebuilt quads out). walk: the grid's walkable quads before the cut; wild_keep:
    wild_build.quad_mask or None. decks (deck_plan's, --bridge-deck-faces): their quads rebuilt too (DECKS[0] set; the
    caller clears it after bake), the ground returned with their heights over them. water_grids: the grids water_at reads
    ([] with no water_at), for the flora's build cache (flora_obstacles); None = the flora planned whole, as before.
    extra: obstacles planned elsewhere, cut with the rest (R-122's farm pieces)."""
    import bake_entities
    import countryside
    import grid_mesh
    spec = a.nav_obstacles.strip()
    src = {'rocks', 'props', 'hybrid'} if spec == 'all' else {s.strip() for s in spec.split(',') if s.strip()}
    known = bake_entities.known_prefabs(M, a.naval)
    nr, nc = H.shape

    def g(x, y):
        j = min(max(x / sp, 0.0), nc - 1.001); i = min(max(y / sp, 0.0), nr - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)

    def gv(x, y):
        """g on arrays (FIT's face checks)."""
        j = np.clip(np.asarray(x, np.float64) / sp, 0.0, nc - 1.001); i = np.clip(np.asarray(y, np.float64) / sp, 0.0, nr - 1.001)
        j0, i0 = j.astype(np.int64), i.astype(np.int64); tj, ti = j - j0, i - i0
        return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
    fence_len = {p: L for p, L in countryside.FENCE.values()}
    fence_len.update({'fence_old_a5': 3.08, 'fence_old_a4': 3.18})
    sizes = Sizes(modules, M, fence_len=fence_len, log=log)
    sea_ = min_ground if min_ground is not None else -1e9
    obs = []
    t0_ = time.time()
    if cs_plan and 'props' in src:
        pl = []
        countryside.xml(cs_plan, g, sp, H, sea_, known=known, collect=pl)
        obs += from_placements(pl, sizes, 'props')
    if cs_plan and 'hybrid' in src and getattr(a, 'hybrid', ''):
        import hybrid_build
        pl = []
        hybrid_build.outskirts_xml(towns, cs_plan, g, H, sp, cx0, cy0, sea_, known=known, log=lambda *x: None, collect=pl)
        obs += from_placements(pl, sizes, 'hybrid')
        for t in towns:   # the ponds' water (hybrid_build.layout): no walking into them
            p = (getattr(t, 'hybrid', None) or {}).get('pond')
            if p:
                obs.append(circle('hybrid', 'pond', p['x'], p['y'], p['r'] + 0.3, n=12))
    obs += list(extra)   # obstacles the caller planned (R-122 --land-growth-pieces: the farm pieces' footprints)
    log(f'nav obstacles: {len(obs)} from the props ({time.time() - t0_:.1f} s)')
    t0_ = time.time()
    if src & {'rocks', 'trunks'}:
        roads = None
        if a.flora_clear_roads is not None:
            import roads as roads_m
            roads = [(np.asarray(s['pts'], np.float64), float(s.get('half') or roads_m.TIERS[s['tier']]['half'])) for s in (road_segments or ())]
        obs += flora_obstacles(tiles, towns, scene_obj_dirs, M, modules, (cx0, cy0), a.tile_spacing, g, min_ground=min_ground,
                               water_at=water_at, roads=roads, road_margin=a.flora_clear_roads or 0.0, rocks='rocks' in src,
                               trunks='trunks' in src, settlement_min_ground=min_ground if a.flora_settlement_sea else None, log=log,
                               grids=(sp, [H], list(water_grids)) if water_grids is not None else None)
        log(f'nav obstacles: the flora planned ({time.time() - t0_:.1f} s)')
    if sizes.unsized:
        log('nav obstacles: colliding prefabs with no size (not cut): ' + ', '.join(f'{k} {v}' for k, v in sizes.unsized.most_common(20)))
    kept = grid_mesh.GridMesh.kept_quads(NH, nq, walk)
    ko = keep_out_mask(nres, nq, towns, cx0, cy0, removed=wild_keep)
    A, F, skipped = plan(obs, nq, kept, ko)
    by = collections.Counter(o.src for o in obs)
    log(f'nav obstacles: {len(obs)} obstacles {dict(by)}; {len(A)} quads to rebuild, {len(F)} neighbours; '
        f'left uncut in the settlements\' keep-out: {dict(skipped)}')
    if not decks:
        return dict(obs=obs, A=A, F=F, keep=removed_mask(nres, A, F), ground=g, ground_v=gv)
    F, g2, gv2 = add_decks(A, decks, nq, nres, kept, g, gv, log)
    return dict(obs=obs, A=A, F=F, keep=removed_mask(nres, A, F), ground=g2, ground_v=gv2)


def add_decks(A, decks, nq, nres, kept, g, gv, log=print):
    """The decks' quads into A (in place, no obstacles of their own), DECKS[0] set for bake; returns (F, g2, gv2): the
    neighbours of A as rebuilt now, and the ground with the decks' heights over them."""
    deck_A = {}
    for k, d in enumerate(decks):
        for q in deck_quads(d, nq, nres):
            deck_A.setdefault(q, []).append(k)
    for q in deck_A:
        A.setdefault(q, [])
    F = sorted({(i + di, j + dj) for i, j in A for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1))
                if 0 <= i + di < nres and 0 <= j + dj < nres and kept[j + dj, i + di] and (i + di, j + dj) not in A})
    g2, gv2 = deck_ground(g, gv, decks, deck_A, nq)
    DECKS[0] = dict(decks=decks, A=deck_A, kept=kept, g=g, gv=gv, g2=g2, gv2=gv2)
    log(f'bridge decks: {len(decks)} decks as their own faces, {len(deck_A)} quads rebuilt for them '
        f'({sum(1 for i, j in deck_A if kept[j, i])} walkable on their own); with the cut {len(A)} quads, {len(F)} neighbours')
    return F, g2, gv2


# --- the cut ------------------------------------------------------------------------------------------------------------

def _dist(C, P):
    """Distance from points C (n, 2) to the convex polygon P (m, 2, CCW); 0 inside."""
    A = P
    B = np.roll(P, -1, axis=0)
    E = B - A                                                    # (m, 2)
    D = C[:, None, :] - A[None, :, :]                            # (n, m, 2)
    cross = E[None, :, 0] * D[..., 1] - E[None, :, 1] * D[..., 0]
    inside = (cross >= 0).all(1)
    t = np.clip((D * E[None]).sum(-1) / np.maximum((E * E).sum(-1), 1e-12)[None], 0.0, 1.0)
    Q = A[None] + t[..., None] * E[None]
    d = np.hypot(*(C[:, None, :] - Q).transpose(2, 0, 1)).min(1)
    return np.where(inside, 0.0, d)


def keep_out_mask(nres, nq, towns, cx0, cy0, removed=None, cities=()):
    """[j, i] quads where nothing is cut: within KEEP_OUT of a settlement's footprint (or a city's radius), and a wild
    building's removed quads with one quad round them."""
    gx = (np.arange(nres) + 0.5) * nq
    X, Y = np.meshgrid(gx, gx)
    out = np.zeros((nres, nres), bool)
    import port_nav
    for t in towns:
        r = max(float(t.radius), float(getattr(t, 'city_radius', 0.0) or 0.0)) + KEEP_OUT + nq
        if t.kind == 'port':
            # A port's grid hole (port_nav.hole_mask) reaches REACH + 3 quads past its footprint (grid_heights): hy0n's 11 faces
            # refused on edges that already had two were next to the window's ports.
            r = float(t.radius) + (port_nav.REACH + 5) * nq
        wx, wy = float(t.world[0]) - cx0, float(t.world[1]) - cy0
        i0, i1 = max(0, int((wx - r) // nq)), min(nres, int((wx + r) // nq) + 1)
        j0, j1 = max(0, int((wy - r) // nq)), min(nres, int((wy + r) // nq) + 1)
        if i1 > i0 and j1 > j0:
            out[j0:j1, i0:i1] |= np.hypot(X[j0:j1, i0:i1] - wx, Y[j0:j1, i0:i1] - wy) <= r
    if removed is not None:
        rm = ~removed
        grown = rm.copy()
        grown[1:, :] |= rm[:-1, :]; grown[:-1, :] |= rm[1:, :]; grown[:, 1:] |= rm[:, :-1]; grown[:, :-1] |= rm[:, 1:]
        out |= grown
    return out


def plan(obs, nq, kept, keep_out):
    """(A {quad: [obstacle index]}, F [quads], skipped counter): the quads rebuilt round obstacles and their edge neighbours.
    kept: [j, i] the grid's quads as they will be built; keep_out: [j, i] quads never touched (grown by one quad for A, so
    an untouched grid quad never borders a cut one)."""
    nres = kept.shape[0]
    ko = keep_out.copy()
    ko[1:, :] |= keep_out[:-1, :]; ko[:-1, :] |= keep_out[1:, :]; ko[:, 1:] |= keep_out[:, :-1]; ko[:, :-1] |= keep_out[:, 1:]
    grow = MARGIN + 0.5 * math.sqrt(2) * LATTICE
    A, skipped = {}, collections.Counter()
    for k, o in enumerate(obs):
        i0, i1 = int((o.lo[0] - grow) // nq), int((o.hi[0] + grow) // nq)
        j0, j1 = int((o.lo[1] - grow) // nq), int((o.hi[1] + grow) // nq)
        quads = [(i, j) for i in range(i0, i1 + 1) for j in range(j0, j1 + 1) if 0 <= i < nres and 0 <= j < nres and kept[j, i]]
        if any(ko[j, i] for i, j in quads):
            skipped[o.src] += 1       # (partly in the keep-out: not cut at all, so no half hole)
            continue
        for q in quads:
            A.setdefault(q, []).append(k)
    F = sorted({(i + di, j + dj) for i, j in A for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1))
                if 0 <= i + di < nres and 0 <= j + dj < nres and kept[j + dj, i + di] and (i + di, j + dj) not in A})
    return A, F, skipped


def write_tsv(path, obs, A):
    """Every obstacle (scene coordinates, as the runtime's positions): source, name, centre x, y, reach (m from the centre to
    its farthest corner), cut (1: its hole is in the navmesh; 0: left in a keep-out). The walk test picks its rock here."""
    cut = {k for ks in A.values() for k in ks}
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# src\tname\tx\ty\treach\tcut (nav_obstacles.py)\n')
        for k, o in enumerate(obs):
            c = o.poly.mean(0)
            r = float(np.hypot(*(o.poly - c).T).max())
            fh.write(f'{o.src}\t{o.name}\t{c[0]:.2f}\t{c[1]:.2f}\t{r:.2f}\t{1 if k in cut else 0}\n')


def removed_mask(nres, A, F):
    keep = np.ones((nres, nres), bool)
    for i, j in list(A) + list(F):
        keep[j, i] = False
    return keep


def _open_pockets(free_q, F):
    """free_q {quad: free cells [y, x]} over every rebuilt quad -> the cells joined, through free cells (4-neighbours, across
    quad borders), to a neighbour quad in F (the rest of the navmesh). Enclosed pockets -- cells caught in a diagonal
    fence's staircase, or rocks closing a gap -- become blocked: they would be islands joined by a corner at most. A cluster
    of rebuilt quads with no neighbour in F (an island before the cut too) keeps its cells."""
    Fs = set(F)
    n = next(iter(free_q.values())).shape[0] if free_q else 0
    reach = {q: np.zeros_like(fr) for q, fr in free_q.items()}
    stack = []
    sides = ((1, 0, lambda k: (k, n - 1)), (-1, 0, lambda k: (k, 0)), (0, 1, lambda k: (n - 1, k)), (0, -1, lambda k: (0, k)))
    for (i, j), fr in free_q.items():
        for di, dj, cell in sides:
            if (i + di, j + dj) in Fs:
                for k in range(n):
                    y, x = cell(k)
                    if fr[y, x] and not reach[(i, j)][y, x]:
                        reach[(i, j)][y, x] = True
                        stack.append((i, j, y, x))
    while stack:
        i, j, y, x = stack.pop()
        for y2, x2 in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
            qi, qj = i, j
            if x2 < 0:
                qi, x2 = i - 1, n - 1
            elif x2 >= n:
                qi, x2 = i + 1, 0
            elif y2 < 0:
                qj, y2 = j - 1, n - 1
            elif y2 >= n:
                qj, y2 = j + 1, 0
            fr = free_q.get((qi, qj))
            if fr is not None and fr[y2, x2] and not reach[(qi, qj)][y2, x2]:
                reach[(qi, qj)][y2, x2] = True
                stack.append((qi, qj, y2, x2))
    # Clusters of rebuilt quads that touch no neighbour in F keep their cells.
    seen = set()
    for q in free_q:
        if q in seen:
            continue
        comp, todo, seeded = [], [q], False
        seen.add(q)
        while todo:
            c = todo.pop()
            comp.append(c)
            for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                c2 = (c[0] + di, c[1] + dj)
                if c2 in Fs:
                    seeded = True
                elif c2 in free_q and c2 not in seen:
                    seen.add(c2)
                    todo.append(c2)
        if not seeded:
            for c in comp:
                reach[c] = free_q[c].copy()
    return reach


def _deck_end_reach(free_q, d, quads, F, A, sub, nq):
    """{quad: cells} of a deck's quads reached through free cells from the navmesh round them (a side shared with a quad of
    F or of A outside these quads), the deck's middle (its footprint more than 2 m in from either end) taken as blocked: an
    end's cells reached means that end joins the navmesh by its own bank."""
    qs = set(quads)
    Fs = set(F)
    L = nq / sub
    cc = (np.arange(sub) + 0.5) * L
    CX, CY = np.meshgrid(cc, cc)
    ok, reach = {}, {}
    for (i, j) in quads:
        C = np.stack([CX.ravel() + i * nq, CY.ravel() + j * nq], -1)
        t = (C - d.a) @ d.u
        mid = (_dist(C, d.poly) <= 0) & (t > 2.0) & (t < d.L - 2.0)
        ok[(i, j)] = free_q[(i, j)] & ~mid.reshape(sub, sub)
        reach[(i, j)] = np.zeros((sub, sub), bool)
    sides = ((1, 0, lambda k: (k, sub - 1)), (-1, 0, lambda k: (k, 0)), (0, 1, lambda k: (sub - 1, k)), (0, -1, lambda k: (0, k)))
    stack = []
    for (i, j) in quads:
        for di, dj, cell in sides:
            nb = (i + di, j + dj)
            if nb in qs or not (nb in Fs or nb in A):
                continue
            for k in range(sub):
                y, x = cell(k)
                if ok[(i, j)][y, x] and not reach[(i, j)][y, x]:
                    reach[(i, j)][y, x] = True
                    stack.append((i, j, y, x))
    while stack:
        i, j, y, x = stack.pop()
        for y2, x2 in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
            qi, qj = i, j
            if x2 < 0:
                qi, x2 = i - 1, sub - 1
            elif x2 >= sub:
                qi, x2 = i + 1, 0
            elif y2 < 0:
                qj, y2 = j - 1, sub - 1
            elif y2 >= sub:
                qj, y2 = j + 1, 0
            q2 = (qi, qj)
            if q2 in ok and ok[q2][y2, x2] and not reach[q2][y2, x2]:
                reach[q2][y2, x2] = True
                stack.append((qi, qj, y2, x2))
    return reach


def _rects(free):
    """Greedy rectangles (x0, y0, x1, y1) over the free cells [y, x], sides at most MAX_SIDE."""
    n = free.shape[0]
    used = ~free.copy()
    out = []
    for y in range(n):
        x = 0
        while x < n:
            if used[y, x]:
                x += 1
                continue
            w = 1
            while x + w < n and w < MAX_SIDE and not used[y, x + w]:
                w += 1
            h = 1
            while y + h < n and h < MAX_SIDE and not used[y + h, x:x + w].any():
                h += 1
            used[y:y + h, x:x + w] = True
            out.append((x, y, x + w, y + h))
            x += w
    return out


def _between(arr, a, b):
    if arr is None:
        return []
    lo, hi = np.searchsorted(arr, a, 'right'), np.searchsorted(arr, b, 'left')
    return arr[lo:hi].tolist()


def _outline_faces(free_q, F, sub, st, level=None, owners=None):
    """CUT 'outline': the faces (3-4 lattice points, CCW) of the rebuilt quads and their neighbours, and the blocked cells.
    Each quad's outlines are traced and simplified (raw where the simplified ones would meet). Then every outline point on
    a quad border goes onto both quads' edges along it, so neighbours share their vertices (no T-junction). The free
    ground is triangulated and paired into quads.
    level {quad: L} (FIT): a rebuilt quad split into 2^L x 2^L squares, each traced on its own, so no face spans more than
    one square (sub >> L lattice cells): faces small enough to follow the ground. Points on the squares' lines are shared
    like the quads' borders. owners (a list): filled with each face's quad."""
    import nav_outline as nl
    level = level or {}
    side = lambda q: sub >> level.get(q, 0)
    loops_q = {}
    for (i, j), free in free_q.items():
        s = side((i, j))
        fixed = lambda p, s=s: p[0] % s == 0 or p[1] % s == 0
        got = []
        for by in range(0, sub, s):
            for bx in range(0, sub, s):
                raw = nl.loops(free[by:by + s, bx:bx + s], i * sub + bx, j * sub + by)
                simp = [nl.simplify(lp, fixed, OUTLINE_TOL) for lp in raw]
                if nl.valid(simp):
                    got += simp
                else:
                    got += raw
                    st['squares kept raw'] += 1
        loops_q[(i, j)] = got
    hx, vy = collections.defaultdict(set), collections.defaultdict(set)
    for q, lps in loops_q.items():
        s = side(q)
        for lp in lps:
            for X, Y in lp:
                if X % s == 0:
                    vy[X].add(Y)
                if Y % s == 0:
                    hx[Y].add(X)
    hx = {Y: np.array(sorted(s)) for Y, s in hx.items()}
    vy = {X: np.array(sorted(s)) for X, s in vy.items()}

    def dense(lp, s):
        out = []
        for k in range(len(lp)):
            a, b = lp[k], lp[(k + 1) % len(lp)]
            out.append(a)
            if a[0] == b[0] and a[0] % s == 0:
                ys = _between(vy.get(a[0]), min(a[1], b[1]), max(a[1], b[1]))
                out += [(a[0], y) for y in (ys if b[1] > a[1] else ys[::-1])]
            elif a[1] == b[1] and a[1] % s == 0:
                xs = _between(hx.get(a[1]), min(a[0], b[0]), max(a[0], b[0]))
                out += [(x, a[1]) for x in (xs if b[0] > a[0] else xs[::-1])]
        return out

    faces, free_cells = [], 0
    for q, lps in list(loops_q.items()) + [(q, None) for q in F]:
        if lps is None:
            i, j = q
            lps = [[(i * sub, j * sub), ((i + 1) * sub, j * sub), ((i + 1) * sub, (j + 1) * sub), (i * sub, (j + 1) * sub)]]
        lps = [dense(lp, side(q) if q in free_q else sub) for lp in lps]
        outers = [lp for lp in lps if nl.area2(lp) > 0]
        holes = [lp for lp in lps if nl.area2(lp) < 0]
        own = {id(o): [] for o in outers}
        for h in holes:
            box = [o for o in outers if nl.inside(o, h[0])]
            if not box:
                raise ValueError(f'nav obstacles: a hole outside every outline in quad {q}')
            own[id(min(box, key=nl.area2))].append(h)
        for o in outers:
            tris = nl.triangulate(o, own[id(o)])
            got = nl.merge_quads(tris)
            faces += got
            if owners is not None:
                owners += [q] * len(got)
            if q in free_q:
                free_cells += (nl.area2(o) + sum(nl.area2(h) for h in own[id(o)])) / 2
    st['outlines'] = sum(len(v) for v in loops_q.values())
    blocked_cells = len(free_q) * sub * sub - free_cells
    return faces, blocked_cells


def face_gap(pts, gv, L):
    """(up, down): how far the ground (gv on arrays) rises over a face's plane and drops under it, over the 1 m lattice cells'
    centres inside the face (its middle if none). pts: the face's corners (x, y, z) in metres, CCW; a quad is the engine's
    two triangles (0,1,2) and (0,2,3)."""
    P = np.asarray(pts, np.float64)
    lo, hi = P[:, :2].min(0), P[:, :2].max(0)
    xs = (np.arange(math.floor(lo[0] / L), math.ceil(hi[0] / L)) + 0.5) * L
    ys = (np.arange(math.floor(lo[1] / L), math.ceil(hi[1] / L)) + 0.5) * L
    X, Y = np.meshgrid(xs, ys)
    X, Y = X.ravel(), Y.ravel()
    up, down, any_ = -np.inf, -np.inf, False
    for t in ((0, 1, 2),) + (((0, 2, 3),) if len(P) == 4 else ()):
        a, b, c = P[list(t)]
        d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(d) < 1e-12:
            continue
        wa = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / d
        wb = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / d
        wc = 1 - wa - wb
        m = (wa >= -1e-9) & (wb >= -1e-9) & (wc >= -1e-9)
        if not m.any():
            continue
        any_ = True
        g = gv(X[m], Y[m]) - (wa[m] * a[2] + wb[m] * b[2] + wc[m] * c[2])
        up, down = max(up, float(g.max())), max(down, float(-g.min()))
    if not any_:
        cx, cy = P[:, 0].mean(), P[:, 1].mean()
        g = float(gv(np.array([cx]), np.array([cy]))[0]) - P[:, 2].mean()
        up, down = g, -g
    return up, down


def _fit_faces(free_q, F, sub, st, point, L, ground, log, tol=None, only=None, gv=None, deep=None):
    """FIT: _outline_faces with the rebuilt quads split further until their faces follow the ground (FIT's UP, DOWN, or tol).
    only: the quads that may split (None = all; the decks' alone when FIT is off); gv: the ground on arrays (default
    GROUND_V[0]); deep: quads that may split to DECK_FIT_MAX_LEVEL (the decks'), the rest to FIT_MAX_LEVEL."""
    tol_up, tol_down = tol or FIT[0]
    gv = gv or GROUND_V[0] or np.vectorize(lambda x, y: float(ground(x, y)))
    lim = lambda q: DECK_FIT_MAX_LEVEL if deep and q in deep else FIT_MAX_LEVEL
    max_level = DECK_FIT_MAX_LEVEL if deep else FIT_MAX_LEVEL
    level = {q: 0 for q in free_q}
    for it in range(2 * max_level + 2):
        owners, st_ = [], collections.Counter()
        hist = collections.Counter(level.values())
        faces, blocked = _outline_faces(free_q, F, sub, st_, level, owners)
        bump, over_a, over_f, worst, raised = set(), 0, 0, 0.0, 0
        for f, q in zip(faces, owners):
            pts = [point(X, Y)[1] for X, Y in f]
            P = np.asarray(pts)
            if (np.abs(P[:, 2] - gv(P[:, 0], P[:, 1])) > 0.05).any():
                raised += 1     # a corner at a raised grid point's height (a bridge deck): not the ground's, on purpose
                continue
            up, down = face_gap(pts, gv, L)
            if up > tol_up or down > tol_down:
                if q in level and only is not None and q not in only:
                    continue    # (a quad that may not split: FIT off, only the decks' follow the ground)
                worst = max(worst, up, down)
                if q in level:
                    over_a += 1
                    if level[q] < lim(q):
                        bump.add(q)
                else:
                    over_f += 1
        if not bump:
            break
        for q in bump:
            level[q] += 1
    st.update(st_)
    st['fit squares'] = ', '.join(f'{sub >> k} lattice x{hist[k]}' for k in sorted(hist))
    st['fit faces still over (rebuilt)'] = over_a
    st['fit faces over (neighbours, kept whole)'] = over_f
    st['fit worst m'] = round(worst, 2)
    st['fit faces by a raised grid point (not fitted)'] = raised
    st['fit passes'] = it + 1
    return faces, blocked


def bake(navm, A, F, obs, NH, nq, vget, eget, ecount, add_face, log=print):
    """The rebuilt quads into navm (after the grid, the settlements and the wild buildings); returns stats."""
    outline = CUT.get('mode', 'outline') == 'outline'
    if outline:
        import nav_outline
    sub = int(round(nq / LATTICE))
    L = nq / sub
    half = MARGIN + 0.5 * math.sqrt(2) * L
    cc = (np.arange(sub) + 0.5) * L
    CX, CY = np.meshgrid(cc, cc)
    free_q = {}
    dk = DECKS[0]
    if dk is not None and not outline:
        raise ValueError('--bridge-deck-faces needs the outline cut (--nav-obstacles-cut outline)')
    deck_cells = {}   # {deck index: [(quad, on mask, end-a mask, end-b mask)]}: the join check after the pockets
    for (i, j), ks in A.items():
        C = np.stack([CX.ravel() + i * nq, CY.ravel() + j * nq], -1)
        blocked = np.zeros(sub * sub, bool)
        for k in ks:
            o = obs[k]
            near = (C[:, 0] >= o.lo[0] - half) & (C[:, 0] <= o.hi[0] + half) & (C[:, 1] >= o.lo[1] - half) & (C[:, 1] <= o.hi[1] + half)
            if near.any():
                idx = np.nonzero(near)[0]
                blocked[idx[_dist(C[idx], o.poly) <= half]] = True
        if dk is not None and (i, j) in dk['A']:
            # A deck's quad: its footprint free at its height; its ramps free; the ground round the footprint blocked where it
            # lies off the deck's height; the rest as the quad was (all free if the grid had it walkable, else blocked).
            on = np.zeros(sub * sub, bool)
            ramp = np.zeros(sub * sub, bool)
            gap = np.zeros(sub * sub, bool)
            gz = np.asarray(dk['gv'](C[:, 0], C[:, 1]), np.float64)
            for k in dk['A'][(i, j)]:
                d = dk['decks'][k]
                dist = _dist(C, d.poly)
                on_k = dist <= 0
                on |= on_k
                ramp |= (_dist(C, d.ramps[0]) <= 0) | (_dist(C, d.ramps[1]) <= 0)
                t_c = (C - d.a) @ d.u
                beside = (t_c >= 0) & (t_c <= d.L)
                dz_c = np.abs(gz - d.z)
                gap |= (dist > 0) & (dist <= DECK_GAP) & np.where(beside, dz_c > DECK_GAP_DZ, dz_c > DECK_END_DZ)
                ea, eb = d.ends(C)
                deck_cells.setdefault(k, []).append(((i, j), on_k.reshape(sub, sub), ea.reshape(sub, sub), eb.reshape(sub, sub)))
            base = np.ones(sub * sub, bool) if dk['kept'][j, i] else (on | ramp)
            blocked |= ~((base | on) & ~gap)
        free = ~blocked.reshape(sub, sub)
        free_q[(i, j)] = nav_outline.no_checkers(free) if outline else free
    free_q = _open_pockets(free_q, F)
    st = collections.Counter()
    if dk is not None:
        # The join check: each deck's footprint cells still free after the pockets went, and each end joined to the navmesh
        # past the deck's own quads without crossing the deck (_deck_end_reach), so a deck held at one end only is caught.
        joined, cut_off = 0, []
        for k, parts in sorted(deck_cells.items()):
            n_on = sum(int(m.sum()) for _, m, _, _ in parts)
            n_free = sum(int((m & free_q[q]).sum()) for q, m, _, _ in parts)
            reach_ = _deck_end_reach(free_q, dk['decks'][k], [q for q, _, _, _ in parts], F, A, sub, nq)
            a_ok = any((ea & reach_[q]).any() for q, _, ea, _ in parts)
            b_ok = any((eb & reach_[q]).any() for q, _, _, eb in parts)
            if a_ok and b_ok and n_free >= 0.9 * n_on:
                joined += 1
            else:
                d = dk['decks'][k]
                cut_off.append(f'deck {d.k} at ({(d.a[0] + d.b[0]) / 2:.0f},{(d.a[1] + d.b[1]) / 2:.0f}): {n_free}/{n_on} cells kept, '
                               f'end a {"joined" if a_ok else "CUT OFF"}, end b {"joined" if b_ok else "CUT OFF"}')
        st['decks joined'] = joined
        st['decks not joined'] = len(cut_off)
        log(f'bridge decks: {joined} of {len(deck_cells)} decks joined to the navmesh at both ends' +
            ('; NOT JOINED: ' + '; '.join(cut_off) if cut_off else ''))
    H, W = NH.shape

    def z_at(x, y):
        fi, fj = min(max(y / nq, 0.0), H - 1.001), min(max(x / nq, 0.0), W - 1.001)
        i0, j0 = int(fi), int(fj)
        ti, tj = fi - i0, fj - j0
        return float((NH[i0, j0] * (1 - tj) + NH[i0, j0 + 1] * tj) * (1 - ti) + (NH[i0 + 1, j0] * (1 - tj) + NH[i0 + 1, j0 + 1] * tj) * ti)

    ground = GROUND[0]
    zf = z_at
    if ground is not None:
        # The grid's heights are the same ground at its points (grid_heights), except where something raised them: a bridge
        # deck (NH set to the deck within 0.75 quad of its line). Points next to such a grid point keep the grid's height.
        raised = {}

        def is_raised(gi, gj):
            k = (gi, gj)
            if k not in raised:
                gi_, gj_ = min(max(gi, 0), W - 1), min(max(gj, 0), H - 1)
                raised[k] = abs(float(NH[gj_, gi_]) - ground(gi_ * nq, gj_ * nq)) > 0.05
            return raised[k]

        def zf(x, y):
            fi, fj = x / nq, y / nq
            if any(is_raised(gi, gj) for gi in {math.floor(fi), math.ceil(fi)} for gj in {math.floor(fj), math.ceil(fj)}):
                return z_at(x, y)
            return float(ground(x, y))
    if dk is not None:
        # A deck's quads take the ground with the deck's height over its footprint, whatever the z mode (the grid's bilinear
        # height there would be the gorge's and the deck's mixed).
        zf_plain, g2_ = zf, dk['g2']

        def zf(x, y):
            if (int(x // nq), int(y // nq)) in dk['A']:
                return g2_(x, y)
            return zf_plain(x, y)

    def point(X, Y):
        x, y = X * L, Y * L
        if X % sub == 0 and Y % sub == 0:
            gi, gj = X // sub, Y // sub
            z = float(NH[gj, gi])
            return ('p', round(gi * nq, 3), round(gj * nq, 3), round(z, 3)), (x, y, z)
        return ('o', X, Y), (x, y, zf(x, y))
    rects, blocked_cells = [], 0
    if outline:
        free_q = {q: nav_outline.no_checkers(fr) for q, fr in free_q.items()}
        if FIT[0] is not None and ground is not None:
            faces_o, blocked_cells = _fit_faces(free_q, F, sub, st, point, L, ground, log,
                                                deep=set(dk['A']) if dk is not None else None)
        elif dk is not None:
            # The decks' quads follow the ground (their ramps' sides fall 1 in 1.5) whether or not FIT is on; the rest as it was.
            faces_o, blocked_cells = _fit_faces(free_q, F, sub, st, point, L, dk['g2'], log, tol=DECK_FIT, only=set(dk['A']),
                                                gv=dk['gv2'], deep=set(dk['A']))
        else:
            faces_o, blocked_cells = _outline_faces(free_q, F, sub, st)
    else:
        for (i, j), free in free_q.items():
            blocked_cells += int(sub * sub - free.sum())
            for x0, y0, x1, y1 in _rects(free):
                rects.append((i * sub + x0, j * sub + y0, i * sub + x1, j * sub + y1))
    # Every rectangle corner, by the lines it lies on.
    hx, vy = collections.defaultdict(set), collections.defaultdict(set)
    for X0, Y0, X1, Y1 in rects:
        for X, Y in ((X0, Y0), (X1, Y0), (X1, Y1), (X0, Y1)):
            hx[Y].add(X)
            vy[X].add(Y)
    hx = {Y: np.array(sorted(s)) for Y, s in hx.items()}
    vy = {X: np.array(sorted(s)) for X, s in vy.items()}
    between = _between

    def ring(X0, Y0, X1, Y1):
        pts = [(X0, Y0)] + [(X, Y0) for X in between(hx.get(Y0), X0, X1)] + [(X1, Y0)]
        pts += [(X1, Y) for Y in between(vy.get(X1), Y0, Y1)] + [(X1, Y1)]
        pts += [(X, Y1) for X in reversed(between(hx.get(Y1), X0, X1))] + [(X0, Y1)]
        pts += [(X0, Y) for Y in reversed(between(vy.get(X0), Y0, Y1))]
        return pts
    # The grid's own vertices and edges round the rebuilt quads (grid_maps' keys), so the faces join the grid exactly.
    vmap, emap, counts = {}, {}, {}
    key = lambda i, j: ('p', round(i * nq, 3), round(j * nq, 3), round(float(NH[j, i]), 3))
    for i, j in list(A) + list(F):
        for ci, cj in ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)):
            a_ = vget((ci, cj))
            if a_ is not None:
                vmap[key(ci, cj)] = a_
        for (ai, aj), (bi, bj) in (((i, j), (i + 1, j)), ((i + 1, j), (i + 1, j + 1)), ((i, j + 1), (i + 1, j + 1)), ((i, j), (i, j + 1))):
            a_, b_ = vget((ai, aj)), vget((bi, bj))
            k = eget(a_, b_) if a_ is not None and b_ is not None else None
            if k is not None:
                ek = tuple(sorted((key(ai, aj), key(bi, bj))))
                emap[ek] = k
                counts[ek] = int(ecount[k])
    navm._edge_faces, navm._face_keys = counts, set()

    def face(pts, cx2, cy2):
        """A rectangle with only its 4 corners is a quad; one with corners of its neighbours on its sides is a fan of
        triangles round its middle (cx2, cy2: twice the middle in lattice units), so no face has more than 4 corners or a
        straight one: the engine's navmesh merge at load (Native+0x3FFC08, run cwe_naval_hy0n 2026-11-07) reads past the
        end of a face with 5-32 corners, and native navmeshes hold only triangles and quads."""
        kp = [point(X, Y) for X, Y in pts]
        if len(kp) == 4:
            ok = add_face(navm, [p for _, p in kp], vmap, emap, INTS, keys=[k for k, _ in kp], min_area=0.01)
            st['quads' if ok else 'rejected'] += 1
            return
        cx_, cy_ = cx2 * L / 2, cy2 * L / 2
        c = (('c', cx2, cy2), (cx_, cy_, zf(cx_, cy_)))
        for m in range(len(kp)):
            a_, b_ = kp[m], kp[(m + 1) % len(kp)]
            ok = add_face(navm, [c[1], a_[1], b_[1]], vmap, emap, INTS, keys=[c[0], a_[0], b_[0]], min_area=1e-4)
            st['fan triangles' if ok else 'rejected'] += 1
    if outline:
        for pts in faces_o:
            kp = [point(X, Y) for X, Y in pts]
            ok = add_face(navm, [p for _, p in kp], vmap, emap, INTS, keys=[k for k, _ in kp], min_area=1e-4)
            st[('quads' if len(kp) == 4 else 'triangles') if ok else 'rejected'] += 1
    else:
        for r in rects:
            face(ring(*r), r[0] + r[2], r[1] + r[3])
        for i, j in F:
            face(ring(i * sub, j * sub, (i + 1) * sub, (j + 1) * sub), (2 * i + 1) * sub, (2 * j + 1) * sub)
    del navm._edge_faces, navm._face_keys
    st.update(rebuilt=len(A), neighbours=len(F), rects=len(rects), blocked_m2=int(round(blocked_cells * L * L)))
    st['cut'] = CUT.get('mode', 'outline')
    st['z'] = 'ground' if ground is not None else 'grid'
    log(f'nav obstacles: {len(A)} quads rebuilt round obstacles and {len(F)} neighbours: {dict(st)}')
    return st
