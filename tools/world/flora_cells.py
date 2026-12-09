"""The hand-placed flora of every battle tile and settlement as streamed cells, seasons included (FLORA_ENTITY_STREAMING.md
step 4, build_native_scene --flora-cells-all; the Sargot pilot's tile_flora.cells_xml map-wide).

About 8 M instances don't fit the pilot's road (a list of tuples, a scene xml through stream_settlements' ElementTree, one
pack and one manifest row a cell). Here:
- plan in batches, instances spooled to disk by 1,024 m region (36 bytes each), so the builder's RAM stays small;
- per cell one scene per season ("s0".."s3", the engine's native order: summer, autumn, winter, spring) plus "n", what looks
  the same all year (37 % of the instances: rocks, litter), written once. The runtime reads "n" and the current season's only;
- one file a region, StreamPacks/<world>_flora/r_<x>_<y>.fpk, each scene deflated (5-6x on the pilot's packs):
    FPK1 <index bytes>\\n<index><blobs>; index lines: id TAB centre x TAB centre y TAB key:offset:length,...
  (FloraRegions.cs reads an index as the player comes near; no manifest rows, no folders until then);
- one prewarm scene a season (SceneObj/<world>_flprewarm<k>), one component of each meta mesh.

Build cache (grids given): each tile's and settlement's records are a product keyed by its scene's files, its neighbours and the
settlements in reach, checked against the parts of the ground and water grids it read, so a build replans only what changed. A
region file is rewritten only if its records changed (regions.json beside the files, written last).
"""
import collections
import json
import math
import os
import shutil
import struct
import time
import zlib

import numpy as np

import build_cache
import tile_flora

REGION = 1024.0
# --flora-trees-native (build_native_scene): the tree-flagged kinds (flora_kinds.xml "tree", the engine's 0x400000) leave the cell
# scenes and go in each cell's "t" blob as raw records (REC, its kind an index into the region's "#kinds" line), for
# FloraRegions to make native flora objects of (the flora renderer: dithered LOD fades, no blink; s1_flora_renderer_scope.md).
TREES_NATIVE = [False]
# --flora-piece-entities (D125, build_native_scene): the engine places a cell scene's meta_mesh_component by its position only (its
# rotation and scale are dropped: R-132 referee run 3, 19,935 of 20,132 pieces unturned at scale 1). On: each piece is a child entity
# of its own carrying the whole transform (the frame the loader honours, as in every settlement and tile pack), its component frameless.
PIECE_ENTITIES = [False]
DROP = {'debug_flora'}    # the editor's marker kind (340 in the pilot's flora.bin)
MIN_FREE_GB = 2.0         # the stage stops below this (it needs about 0.8 GB: the spool, then the packs)
BATCH = 100               # tiles a batch
SEASONS = ('summer', 'fall', 'winter', 'spring')   # native order (SeasonSwitch: 0 summer, 1 autumn, 2 winter, 3 spring)
REC = np.dtype([('kind', '<u2'), ('var', '<u2'), ('p', '<f4', 3), ('r', '<f4', 3), ('sc', '<f4'), ('sz', '<f4')])
TAB, NL = chr(9), chr(10)
# A kind whose only variation of a season has no meta mesh: the same tree's sibling draws instead. flora_tree_spruce_01 (native's
# forest layers, as many as its spruce_forest kin in battle_terrain_003) was missing all year but winter, which raised the pines' share.
SIBLING = {('flora_tree_spruce_01', 'tree_spruce'): 'tree_spruce_2', ('tree_high_q_pine', 'tree_spruce'): 'tree_spruce_2',
           ('tree_high_u_pine', 'tree_spruce'): 'tree_spruce_2',
           ('flora_tree_spruce_young_01', 'tree_spruce_winter_5'): 'tree_spruce_winter_6',
           ('tree_high_o_pine_sprout_a', 'tree_spruce_winter_5'): 'tree_spruce_winter_6'}


def _head(name):
    return ('<?xml version="1.0"?>' + NL + f'<scene name="{name}" version="2">' + NL +
            TAB + '<flora_bounding_rect min="1.000, 1.000" max="2.000, 2.000"/>' + NL +
            TAB + '<levels>' + NL +
            ''.join(f'{TAB}{TAB}<level name="{n}" mask="{m}"/>{NL}' for n, m in (('base', 1), ('level_1', 2), ('level_2', 4), ('level_3', 8))) +
            TAB + '</levels>' + NL + TAB + NL + TAB + '<entities>' + NL)


def _tail():
    return NL + '</entities>' + NL + '</scene>' + NL


def _deflate(data):
    c = zlib.compressobj(6, zlib.DEFLATED, -15)
    return c.compress(data) + c.flush()


class Resolver:
    """(kind, variation) -> the meta mesh of each season: the variation's, else the kind's first that exists as a package
    asset (a few spruce variations have no meta mesh; the same tree's sibling draws, where flora.bin would feed the
    engine's tree pass); None: the kind has nothing that season."""

    def __init__(self, modules):
        import ground_stats as gs
        self.fk = gs.flora_kinds(modules)
        self.vn = [tile_flora.variation_names(modules, s) for s in SEASONS]
        self.have = tile_flora.package_names(modules)
        self.kinds, self.index = [], {}
        self.memo = {}

    def kind(self, name):
        k = self.index.get(name)
        if k is None:
            k = self.index[name] = len(self.kinds)
            self.kinds.append(name)
        return k

    def meshes(self, k, var):
        got = self.memo.get((k, var))
        if got is None:
            name, out = self.kinds[k], []
            for vn in self.vn:
                vs = vn.get(name) or []
                m = vs[var] if 0 <= var < len(vs) else (vs[0] if vs else None)
                if m not in self.have:
                    m = next((v for v in vs if v in self.have), SIBLING.get((name, m)))
                out.append(m)
            got = self.memo[(k, var)] = tuple(out)
        return got

    def fingerprint(self):
        """Everything meshes() and near() answer from."""
        return build_cache.digest(self.vn, sorted(self.have), {k: v.get('vd') for k, v in self.fk.items()},
                                  build_cache.code_of(fn=Resolver.meshes), sorted(SIBLING.items()))

    def near(self, k):
        return self.fk.get(self.kinds[k], {}).get('vd', 1e9) <= tile_flora.NEAR_VIEW


class Spool:
    def __init__(self, folder, res, origin):
        self.dir, self.res, self.origin = folder, res, origin
        shutil.rmtree(folder, ignore_errors=True)
        os.makedirs(folder)
        self.left, self.count, self.dropped = [], 0, 0
        self.buf, self.held = {}, 0

    def encode(self, inst):
        """Instances [(name, u32, 20 floats)] in the scene's coordinates as (kind names, records with an index into them, left
        with no meta mesh in any season, dropped): a tile's product, not tied to this run's kind numbers."""
        ox, oy = self.origin
        names, local, recs, left, dropped = [], {}, [], [], 0
        for name, var, f in inst:
            if name in DROP:
                dropped += 1
                continue
            if not any(self.res.meshes(self.res.kind(name), var)):
                left.append((name, var, f))             # no meta mesh in any season: flora.bin carries it
                continue
            k = local.get(name)
            if k is None:
                k = local[name] = len(names)
                names.append(name)
            sc = math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2) or 1.0
            sz = math.sqrt(f[8] ** 2 + f[9] ** 2 + f[10] ** 2) or sc
            yaw = math.atan2(f[1], f[0])
            rx = math.asin(max(-1.0, min(1.0, f[6] / (math.sqrt(f[4] ** 2 + f[5] ** 2 + f[6] ** 2) or 1.0))))
            ry = -math.asin(max(-1.0, min(1.0, f[2] / sc)))
            recs.append(struct.pack('<HH8f', k, var & 0xFFFF, f[12] + ox, f[13] + oy, f[14], rx, ry, yaw, sc, sz))
        return names, b''.join(recs), left, dropped

    def add(self, product):
        """A product of encode goes to its regions' files."""
        names, raw, left, dropped = product
        self.left += left
        self.dropped += dropped
        a = np.frombuffer(raw, REC).copy()
        if not len(a):
            return
        a['kind'] = np.array([self.res.kind(n) for n in names], np.uint16)[a['kind']]
        # Records in the scene's frame: encode's are the world's (origin added; its code is the plan cache's key, so kept), the
        # runtime has no origin and reads them as scene positions. The whole map's origin is 0 (no change); a pilot world's
        # (cwe_mini: 17,908 m) had every cell 17.9 km off the scene, none ever near the player (2026-11-04).
        ox, oy = self.origin
        if ox or oy:
            a['p'][:, 0] -= np.float32(ox)
            a['p'][:, 1] -= np.float32(oy)
        self.count += len(a)
        rx, ry = np.floor(a['p'][:, 0] / REGION).astype(np.int64), np.floor(a['p'][:, 1] / REGION).astype(np.int64)
        for x_, y_ in {(int(x), int(y)) for x, y in zip(rx, ry)}:
            self.buf.setdefault((x_, y_), []).append(a[(rx == x_) & (ry == y_)].tobytes())
        self.held += len(raw)
        if self.held > 1 << 28:
            self.flush()

    def flush(self):
        for (rx_, ry_), recs in self.buf.items():
            with open(os.path.join(self.dir, f'{rx_}_{ry_}.bin'), 'ab') as fh:
                fh.write(b''.join(recs))
        self.buf, self.held = {}, 0


def _comp(mesh, r, cx, cy):
    p, a = r['p'], r['r']
    if PIECE_ENTITIES[0]:
        return (f'<game_entity name="{mesh}" mobility="0"><transform position="{p[0] - cx:.2f}, {p[1] - cy:.2f}, {p[2]:.2f}" '
                f'rotation_euler="{a[0]:.3f}, {a[1]:.3f}, {a[2]:.3f}" scale="{r["sc"]:.3f}, {r["sc"]:.3f}, {r["sz"]:.3f}"/>'
                f'<components><meta_mesh_component name="{mesh}"/></components></game_entity>')
    return (f'<meta_mesh_component name="{mesh}" position="{p[0] - cx:.2f}, {p[1] - cy:.2f}, {p[2]:.2f}" '
            f'rotation="{a[0]:.3f}, {a[1]:.3f}, {a[2]:.3f}" scale="{r["sc"]:.3f}, {r["sc"]:.3f}, {r["sz"]:.3f}"/>')


def _scene(world, uid, key, tier, ix, iy, cx, cy, comps):
    name = f'{world}__{uid}__{key}'
    kids = ''.join(f'<game_entity name="cwe_flora_{tier}_{ix}_{iy}_{key}_{k // tile_flora.MAX_COMPONENTS}" mobility="0">'
                   f'<transform position="{cx:.3f}, {cy:.3f}, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
                   + (f'<children>{"".join(comps[k:k + tile_flora.MAX_COMPONENTS])}</children>' if PIECE_ENTITIES[0] else
                      f'<components>{"".join(comps[k:k + tile_flora.MAX_COMPONENTS])}</components>') + '</game_entity>'
                   for k in range(0, len(comps), tile_flora.MAX_COMPONENTS))
    return (_head(name) + f'<game_entity name="cwe_piece_{uid}_{key}" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>' + _tail()).encode('utf-8')


def body_meshes(modules):
    """{meta mesh: 0.0 for a body of its own, else its bounding radius (a rock_new kind's, which FloraBodies gives a dome)}:
    what FloraBodies.ReadBodyKinds reads, so the road clearing drops what would collide in game."""
    import xml.etree.ElementTree as ET
    out = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            if any(f.get('name') == 'is_grass' and f.get('value') == 'true' for f in k.iter('flag')):
                continue
            rock = (k.get('name') or '').startswith('rock_new')
            for v in k.iter('flora_variation'):
                mesh = v.get('name')
                if not mesh:
                    continue
                if v.get('body_name'):
                    out[mesh] = 0.0
                elif rock and v.get('bb_radius'):
                    out[mesh] = float(v.get('bb_radius'))
    return out


class RoadClear:
    """--flora-clear-roads: the tiles' and settlements' hand-placed flora is kept by the native scenes' rules, blind to our
    roads, so trees stood on them (build 60: 3,279 trunks and big rocks within a road's half width + 0.5 m, 2,132 on the
    carriageway; with flora_bodies on they are walls). Dropped: anything centred on the carriageway (half width), and
    whatever FloraBodies gives a body out to half width + margin (+ a big rock's radius). segments: [(pts world (n, 2), half)]."""
    CELL = 16.0

    def __init__(self, segments, res, modules, margin):
        self.res, self.margin = res, margin
        self.body = body_meshes(modules)
        a, b, h = [], [], []
        for pts, half in segments:
            pts = np.asarray(pts, np.float64)
            if len(pts) < 2:
                continue
            a.append(pts[:-1])
            b.append(pts[1:])
            h.append(np.full(len(pts) - 1, half))
        self.A = np.concatenate(a) if a else np.zeros((0, 2))
        self.B = np.concatenate(b) if a else np.zeros((0, 2))
        self.H = np.concatenate(h) if a else np.zeros(0)
        reach = (self.H.max() if len(self.H) else 0.0) + margin + 4.0      # (native's rock_new radii stay under 4 m)
        grid = {}
        for i, (p, q) in enumerate(zip(self.A, self.B)):
            lo, hi = np.minimum(p, q) - reach, np.maximum(p, q) + reach
            for cx in range(int(lo[0] // self.CELL), int(hi[0] // self.CELL) + 1):
                for cy in range(int(lo[1] // self.CELL), int(hi[1] // self.CELL) + 1):
                    grid.setdefault((cx, cy), []).append(i)
        self.grid = {k: np.array(v) for k, v in grid.items()}
        self.km = float(np.hypot(*(self.B - self.A).T).sum() / 1000) if len(self.A) else 0.0
        self.memo = {}
        self.dropped = collections.Counter()

    def _reach(self, k, var, sc):
        """How far past the half width this instance is dropped; None: only on the carriageway."""
        got = self.memo.get((k, var))
        if got is None:
            r = [self.body[m] for m in self.res.meshes(k, var) if m in self.body]
            got = self.memo[(k, var)] = (0.0 if 0.0 in r else max(r)) if r else -1.0
        if got < 0:
            return None
        if got > 0:
            rock = got * sc
            return self.margin + rock if rock >= 1.0 else None     # (FloraBodies: a rock under 1 m has no body)
        return self.margin

    def keep(self, a):
        """The records of a (a REC array) that stay."""
        if not len(a) or not len(self.A):
            return a
        p = a['p'][:, :2].astype(np.float64)
        cell = np.floor(p / self.CELL).astype(np.int64)
        keys = {}
        for i, c in enumerate(map(tuple, cell.tolist())):
            if c in self.grid:
                keys.setdefault(c, []).append(i)
        drop = np.zeros(len(a), bool)
        for c, idx in keys.items():
            idx = np.array(idx)
            seg = self.grid[c]
            A, d, H = self.A[seg], self.B[seg] - self.A[seg], self.H[seg]
            P = p[idx][:, None, :]
            t = np.clip(((P - A) * d).sum(2) / np.maximum((d * d).sum(1), 1e-9), 0, 1)
            past = (np.hypot(*(P - (A + t[..., None] * d)).transpose(2, 0, 1)) - H).min(1)     # beyond the nearest half width
            for j, i in enumerate(idx):
                if past[j] >= self.margin + 4.0:
                    continue
                r = self._reach(int(a['kind'][i]), int(a['var'][i]), float(a['sc'][i]))
                if past[j] < 0 or (r is not None and past[j] < r):
                    drop[i] = True
                    self.dropped['body' if r is not None else 'other'] += 1
        return a[~drop] if drop.any() else a


class FootprintClear:
    """--flora-footprints: no flora under a building (S5, 2026-11-04: ten spruces of a flora cell under european_city_house_c in
    Sargot, inside its tavern room once interiors stood there). Footprints: building_footprints_<world>.tsv rows settlement, x, y,
    half_length (along yaw), half_width, yaw_deg in world metres (S5's dumped meshes and collision boxes). Every record whose x / y lies
    inside one, grown by margin, is dropped if its kind is tree-flagged (flora_kinds.xml "tree"): the footprints are mesh boxes, which
    take in porches and yards (S5), so grass and bushes stay."""
    CELL = 32.0

    def __init__(self, path, margin, res, origin=(0.0, 0.0)):
        self.margin = margin
        self.res = res
        boxes = []
        for line in open(path, encoding='utf-8'):
            if not line.strip() or line.startswith('#'):
                continue
            f = line.rstrip('\n').split('\t')
            x, y, hl, hw, yaw = (float(v) for v in f[1:6])
            x, y = x - origin[0], y - origin[1]        # (the footprints are the map's, the records the scene's)
            a = math.radians(yaw)
            boxes.append((f[0], x, y, hl + margin, hw + margin, math.cos(a), math.sin(a)))
        self.boxes = boxes
        grid = {}
        for i, (_, x, y, hl, hw, c, s_) in enumerate(boxes):
            r = math.hypot(hl, hw)
            for cx in range(int((x - r) // self.CELL), int((x + r) // self.CELL) + 1):
                for cy in range(int((y - r) // self.CELL), int((y + r) // self.CELL) + 1):
                    grid.setdefault((cx, cy), []).append(i)
        self.grid = grid
        self.dropped = collections.Counter()

    def keep(self, a):
        """The records of a (a REC array) that stay."""
        if not len(a) or not self.boxes:
            return a
        tree = np.array([bool(self.res.fk.get(self.res.kinds[k], {}).get('tree')) for k in range(len(self.res.kinds))], bool)[a['kind']]
        p = a['p'][:, :2].astype(np.float64)
        cell = np.floor(p / self.CELL).astype(np.int64)
        drop = np.zeros(len(a), bool)
        for i, c in enumerate(map(tuple, cell.tolist())):
            if not tree[i]:
                continue
            for b in self.grid.get(c, ()):
                name, x, y, hl, hw, co, si = self.boxes[b]
                dx, dy = p[i, 0] - x, p[i, 1] - y
                u, v = dx * co + dy * si, -dx * si + dy * co      # along the yaw, across it
                if abs(u) <= hl and abs(v) <= hw:
                    drop[i] = True
                    self.dropped[name] += 1
                    break
        return a[~drop] if drop.any() else a


def write_region(path, a, res, world):
    """One region's file from its records (a REC array). Returns its statistics and the meta meshes it uses."""
    st = dict(raw=0, bytes=0, scenes=0, comps=0, cells_n=0, cells_f=0, max_cell=0)
    used = {k: set() for k in ('n', 's0', 's1', 's2', 's3')}
    tree_k = np.array([TREES_NATIVE[0] and bool(res.fk.get(res.kinds[k], {}).get('tree')) for k in range(len(res.kinds))], bool)
    is_tree = tree_k[a['kind']] if len(a) else np.zeros(0, bool)
    tree_names = sorted({res.kinds[int(k)] for k in np.unique(a['kind'][is_tree])}) if is_tree.any() else []
    tree_ix = {n_: t_ for t_, n_ in enumerate(tree_names)}
    near = np.array([res.near(k) for k in range(len(res.kinds))], bool)[a['kind']]
    size = np.where(near, tile_flora.CELL_NEAR, tile_flora.CELL_FAR)
    ix, iy = (a['p'][:, 0] // size).astype(np.int64), (a['p'][:, 1] // size).astype(np.int64)
    order = np.lexsort((iy, ix, ~near))
    index, blobs, off = [], [], 0
    i, n = 0, len(a)
    while i < n:
        o0 = order[i]
        j = i
        while j < n and near[order[j]] == near[o0] and ix[order[j]] == ix[o0] and iy[order[j]] == iy[o0]:
            j += 1
        tier = 'n' if near[o0] else 'f'
        s_ = tile_flora.CELL_NEAR if near[o0] else tile_flora.CELL_FAR
        cx, cy = (ix[o0] + 0.5) * s_, (iy[o0] + 0.5) * s_
        uid = f'tile_f{tier}_{ix[o0]}_{iy[o0]}'
        lists = {'n': [], 's0': [], 's1': [], 's2': [], 's3': []}
        trees = []
        for o in order[i:j]:
            r = a[o]
            if is_tree[o]:
                trees.append(o)
                continue
            ms = res.meshes(int(r['kind']), int(r['var']))
            if ms[0] is not None and all(m == ms[0] for m in ms):
                lists['n'].append(_comp(ms[0], r, cx, cy))
                used['n'].add(ms[0])
            else:
                for s, m in enumerate(ms):
                    if m is not None:
                        lists[f's{s}'].append(_comp(m, r, cx, cy))
                        used[f's{s}'].add(m)
        parts = []
        for key, comps in lists.items():
            if not comps:
                continue
            raw = _scene(world, uid, key, tier, ix[o0], iy[o0], cx, cy, comps)
            b = _deflate(raw)
            parts.append(f'{key}:{off}:{len(b)}')
            blobs.append(b)
            off += len(b)
            st['raw'] += len(raw)
            st['scenes'] += 1
            st['comps'] += len(comps)
        if trees:
            t_ = a[np.array(trees)].copy()
            t_['kind'] = np.array([tree_ix[res.kinds[int(k)]] for k in t_['kind']], np.uint16)
            b = _deflate(t_.tobytes())
            parts.append(f't:{off}:{len(b)}')
            blobs.append(b)
            off += len(b)
            st['trees'] = st.get('trees', 0) + len(trees)
        st['cells_' + tier] += 1
        st['max_cell'] = max(st['max_cell'], max(len(lists['n']) + len(lists[f's{s}']) for s in range(4)))
        index.append(TAB.join([uid, f'{cx:.1f}', f'{cy:.1f}', ','.join(parts)]))
        i = j
    if tree_names:
        index.insert(0, '#kinds' + TAB + ','.join(tree_names))
    idx = (NL.join(index) + NL).encode('utf-8')
    with open(path, 'wb') as fh:
        fh.write(f'FPK1 {len(idx)}{NL}'.encode('ascii') + idx + b''.join(blobs))
    st['bytes'] += os.path.getsize(path)
    return st, {k: sorted(v) for k, v in used.items()}


def extra_records(inst, res, modules, origin, roads=None, road_margin=1.0, footprints=None, footprint_margin=1.0):
    """Instances [(name, var, 20 floats)] in the scene's coordinates as build() files its extra ones: a REC array in the scene's
    frame (kind an index into res.kinds), after the same road and footprint clears (both per record, so an extra set cleared alone
    keeps what it keeps among the tiles' flora). R-132: the lane hedges, as a build writes them and as a plan sees them."""
    ctx = Spool.__new__(Spool)          # (encode reads only the origin and the resolver: no spool folder)
    ctx.origin, ctx.res = origin, res
    names, raw, _left, _dropped = ctx.encode(inst)
    a = np.frombuffer(raw, REC).copy()
    if len(a):
        a['kind'] = np.array([res.kind(n) for n in names], np.uint16)[a['kind']]
        a['p'][:, 0] -= np.float32(origin[0])
        a['p'][:, 1] -= np.float32(origin[1])
    if roads is not None:
        a = RoadClear(roads, res, modules, road_margin).keep(a)
    if footprints:
        a = FootprintClear(footprints, footprint_margin, res, origin).keep(a)
    return a


def write_extra(out, world, a, res, trees_native=None):
    """The records a (extra_records) as region files of their own in folder out (r_<x>_<y>.fpk, the build's REGION squares), and
    their positions as positions.npy (scene metres). -> the files written. trees_native: the build's --flora-trees-native, so the
    tree-flagged kinds go in as tree records ('t': turned and sized) as the build writes them; None keeps TREES_NATIVE as it is.
    (R-138: a plan stops before the flora build sets TREES_NATIVE, so its hedges went in as cell pieces, which the game and the
    inspector draw unturned at size 1: the vc11 plan's tree score read 2,430 hedge bushes of one look.)"""
    if trees_native is not None:
        was = TREES_NATIVE[0]
        TREES_NATIVE[0] = bool(trees_native)
        try:
            return write_extra(out, world, a, res)
        finally:
            TREES_NATIVE[0] = was
    # (the old files go first; under preview_build.py --plan the folder is made in the plan's overlay, which os.listdir and
    # os.path.isdir do not follow: the real path is then no folder and there is nothing old to clear -- vc11 plan 11-29, WinError 3)
    old = os.listdir(out) if os.path.isdir(out) else []
    os.makedirs(out, exist_ok=True)
    for f in old:
        if f.endswith('.fpk') or f == 'positions.npy':
            os.remove(os.path.join(out, f))
    np.save(os.path.join(out, 'positions.npy'), a['p'].astype(np.float32) if len(a) else np.zeros((0, 3), np.float32))
    files = []
    if not len(a):
        return files
    rx, ry = np.floor(a['p'][:, 0] / REGION).astype(np.int64), np.floor(a['p'][:, 1] / REGION).astype(np.int64)
    for x_, y_ in sorted({(int(x), int(y)) for x, y in zip(rx, ry)}):
        fn = f'r_{x_}_{y_}.fpk'
        write_region(os.path.join(out, fn), a[(rx == x_) & (ry == y_)], res, world)
        files.append(fn)
    return files


def write_prewarm(M, world, used):
    """SceneObj/<world>_flprewarm<k>: one bare component of each meta mesh the season draws, far below the world."""
    for s in range(4):
        name = f'{world}_flprewarm{s}'   # (not <world>__*: stream_settlements, run after the builder, moves those aside)
        comps = [f'<meta_mesh_component name="{m}" position="0.00, 0.00, -5000.00" rotation="0.000, 0.000, 0.000" scale="1.000, 1.000, 1.000"/>'
                 for m in sorted(used['n'] | used[f's{s}'])]
        kids = ''.join(f'<game_entity name="cwe_fl_pw_{k}" mobility="0"><transform position="0.000, 0.000, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
                       f'<components>{"".join(comps[k:k + 200])}</components></game_entity>' for k in range(0, len(comps), 200))
        d = os.path.join(M, 'SceneObj', name)
        os.makedirs(d, exist_ok=True)
        with open(os.path.join(d, 'scene.xscene'), 'wb') as fh:
            fh.write((_head(name) + f'<game_entity name="cwe_prewarm" mobility="0"><transform position="0.000, 0.000, 0.000"/>'
                      f'<children>{kids}</children></game_entity>' + _tail()).encode('utf-8'))


def _town_key(st):
    """What of a settlement's placement the flora's plans read: outer_at_scene and to_scene, as the bake's key has them."""
    key = (st.id, st.scene, st.world, st.center, st.R, float(st.theta), float(st.dz), float(st.radius), float(getattr(st, 'outer', st.radius)),
           getattr(st, 'outer_dir', None))
    tb = getattr(st, 'tree_band', None)
    key = key + (('tree_band', tuple(tb)),) if tb else key   # (--hybrid-village-trees; off: the key as before)
    so_ = getattr(st, 'flora_standoff', None)
    return key + (('flora_standoff', float(so_)),) if so_ is not None else key   # (--hybrid-flora-standoff; off: as before)


def water_grids(wg):
    """A _Cached water entry as the list of grids its digest reads: None none, a list as it is, one grid alone."""
    return [] if wg is None else list(wg) if isinstance(wg, (list, tuple)) else [wg]


def _stamp(path):
    return (os.path.getsize(path), int(os.path.getmtime(path))) if path and os.path.exists(path) else None


class _Cached:
    """Products of a plan, checked against the parts of the grids (spacing, ground grids, water grid or None) it read. The
    water may be a list of grids: every grid the trees' water test reads (D134: the fill's level, which carries the ribbons,
    beside the planned reaches; keyed on the planned reaches alone, vc11 kept a plan with four birches in a ribbon's water)."""

    def __init__(self, name, code, spool, ground, water_at, grids):
        self.stage = build_cache.Stage(name, code, compress=True) if grids else None
        self.spool, self.ground, self.water_at = spool, ground, water_at
        self.sp, self.gg, self.wg = grids if grids else (None, None, None)

    def _digest(self, box, g):
        import bake_entities as be
        return be._window_digest(box, g, self.sp)[1]

    def lookup(self, key):
        """The cached product for key if the grids it read are unchanged, else None (counted as built)."""
        if not self.stage:
            return None
        wgs = water_grids(self.wg)
        got = self.stage.get(key)
        if got is not None:
            if self._digest(got['gbox'], self.gg) == got['gdig'] and self._digest(got['wbox'], wgs) == got['wdig']:
                return got['product']
            self.stage.hits -= 1
            self.stage.misses += 1
        return None

    def store(self, key, product, gbox, wbox):
        if self.stage:
            wgs = water_grids(self.wg)
            self.stage.put(key, dict(product=product, gbox=gbox, gdig=self._digest(gbox, self.gg), wbox=wbox, wdig=self._digest(wbox, wgs)))

    def add(self, key, plan):
        """plan(ground, water_at) -> instances; this product goes to the spool, from the cache if its inputs are the same."""
        import bake_entities as be
        product = self.lookup(key)
        if product is not None:
            self.spool.add(product)
            return
        gp, wp = be._Probe(self.ground), be._Probe(self.water_at) if self.water_at is not None else None
        product = self.spool.encode(plan(gp, wp))
        self.spool.add(product)
        self.store(key, product, gp.box, wp.box if wp else None)

    def report(self, log):
        if self.stage:
            self.stage.report(log)


# --flora-workers N (build_native_scene): the plans and the region files in N spawned processes. A job is one scene's tiles (its
# flora and heights read once, then dropped: a worker holds one scene at a time), a chunk of settlements, or one region file. The
# products come back keyed by their tile / settlement and go to the spool in the serial order, and the regions are assembled in
# file order, so the region files are the same bytes as with one process. ground and water_at must be picklable (grid_samplers):
# a worker gets them once, with the tiles and settlements, at its start.
_W = {}


def _plan_init(ctx):
    _W.clear()
    _W.update(ctx)
    enc = Spool.__new__(Spool)                    # (encode reads only res and origin)
    enc.res, enc.origin = Resolver(ctx['modules']), ctx['origin']
    _W['enc'] = enc


def _plan_job(job):
    """('tile', [k, ...]) one scene's tiles, or ('town', [i, ...]) settlements -> [(kind, index, product, ground box, water box)]."""
    import bake_entities as be
    what, ks = job
    w = _W
    out = []
    caches = ({}, {})
    for k in ks:
        gp, wp = be._Probe(w['ground']), be._Probe(w['water_at']) if w['water_at'] is not None else None
        if what == 'tile':
            inst = tile_flora.plan(w['tiles'], w['everywhere'], w['scene_obj_dirs'], w['M'], gp, w['towns'], w['tile_spacing'], w['origin'],
                                   min_ground=w['min_ground'], water_at=wp, only={k}, caches=caches, quiet=True)
        else:
            inst = tile_flora.plan_settlements([w['towns'][k]], w['everywhere'], w['scene_obj_dirs'], gp, w['origin'], water_at=wp, quiet=True,
                                               min_ground=w.get('settlement_min_ground'))
        out.append((what, k, w['enc'].encode(inst), gp.box, wp.box if wp else None))
    return out


def _region_init(ctx):
    _W.clear()
    _W.update(ctx)
    tile_flora.MAX_COMPONENTS = ctx['max_components']   # (--flora-cell-components: a spawned worker sees the default)
    TREES_NATIVE[0] = ctx['trees_native']
    PIECE_ENTITIES[0] = ctx.get('piece_entities', False)


def _region_job(f):
    """One spool file -> (file, region entry, written, the road clearing's drops)."""
    w = _W
    res, clear, feet = w['res'], w['clear'], w.get('feet')
    if clear is not None:
        clear.dropped = collections.Counter()
    if feet is not None:
        feet.dropped = collections.Counter()
    with open(os.path.join(w['spool_dir'], f), 'rb') as fh:
        raw = fh.read()
    a = np.frombuffer(raw, REC)
    if clear is not None:
        a = clear.keep(a)
        raw = a.tobytes()
    if feet is not None:
        a = feet.keep(a)
        raw = a.tobytes()
    fpk = f'r_{f[:-4]}.fpk'
    path = os.path.join(w['out'], fpk)
    d = build_cache.digest(w['region_code'], raw, [res.kinds[int(k)] for k in np.unique(a['kind'])]) if w['digests'] else None
    got = w['known'].get(fpk)
    written = False
    if d is None or not got or got['d'] != d or not os.path.exists(path) or os.path.getsize(path) != got['st']['bytes']:
        r_st, r_used = write_region(path, a, res, w['world'])
        got = dict(d=d, st=r_st, used=r_used)
        written = True
    return f, fpk, got, written, (clear.dropped if clear is not None else None), (feet.dropped if feet is not None else None)


def _portable(towns, log):
    """The settlements as a spawned worker can receive them: each a shallow copy without the attributes pickle can't carry
    (settlements.variant_filter's closures). The plans read placement (world, to_scene, outer_at_scene ...), not those; one that
    did would fail in the worker, loudly."""
    import pickle
    out, gone = [], collections.Counter()
    for t in towns:
        c = object.__new__(type(t))
        for k, v in vars(t).items():
            try:
                pickle.dumps(v, protocol=pickle.HIGHEST_PROTOCOL)
            except Exception:  # noqa: BLE001 -- a closure or another unpicklable value: left behind
                gone[k] += 1
                continue
            setattr(c, k, v)
        out.append(c)
    if gone:
        log(f'flora cells: settlement attributes left out of the workers (unpicklable): {dict(gone)}')
    return out


def _pool(workers, init, ctx):
    import multiprocessing as mp
    return mp.get_context('spawn').Pool(workers, initializer=init, initargs=(ctx,))


def build(M, world, modules, tiles, towns, scene_obj_dirs, ground, origin, tile_spacing, min_ground=None, water_at=None, extra=(),
          pack_dir=None, spool_dir=None, tile_sample=None, grids=None, roads=None, road_margin=1.0, log=print,
          workers=1, worker_ground=None, worker_water=None, footprints=None, footprint_margin=1.0, settlement_min_ground=None):
    """Plans the map's hand-placed flora and writes the region files and prewarm scenes. extra: more instances (the pilots' tree
    layers). Returns the instances for flora.bin (no meta mesh in any season). tile_sample: every Nth tile only (offline checks).
    grids: (spacing, ground grids, water grid or None), what ground and water_at read: the build cache's keys (see the top).
    roads: [(pts world, half width)] for --flora-clear-roads (RoadClear); None = kept as the native scenes have them."""
    import ground_layers as gl
    import ground_stats as gs
    free = shutil.disk_usage(M).free / 1e9
    if free < MIN_FREE_GB:
        raise RuntimeError(f'flora cells: {free:.1f} GB free on the module disk, {MIN_FREE_GB:.0f} GB needed')
    t0 = time.time()
    res = Resolver(modules)
    spool = Spool(spool_dir or os.path.join(M, '_flora_spool'), res, origin)
    everywhere = [(26000.0, 26000.0, 1e7)]
    caches = ({}, {})
    picks = list(range(0, len(tiles), tile_sample or 1))
    code = build_cache.digest(build_cache.code_of('tile_flora.py', fn=(Spool.encode, gl.harvest_heights)), res.fingerprint(), origin, min_ground, tile_spacing, settlement_min_ground)
    cached = _Cached('flora_tile', code, spool, ground, water_at, grids)
    D = tile_spacing
    near_tiles = {}
    for k, t in enumerate(tiles):
        near_tiles.setdefault((int(t[0] // D), int(t[1] // D)), []).append(k)
    town_keys = [(t, _town_key(t)) for t in towns]
    tile_key = {}
    for k in picks:
        t = tiles[k]
        sid, reach = t[3], 1200.0 + 1.5 * t[6]
        sd = gs.scene_dir(modules, sid)
        near = [tiles[j][:2] for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in near_tiles.get((int(t[0] // D) + dx, int(t[1] // D) + dy), ()) if j != k]
        tile_key[k] = cached.stage.key(t, near, _stamp(tile_flora._flora_path(sid, scene_obj_dirs)), _stamp(os.path.join(sd, 'terrain.bin') if sd else None),
                                       [q for s_, q in town_keys if abs(t[0] - s_.world[0]) < reach and abs(t[1] - s_.world[1]) < reach]) if cached.stage else None
    cached_s = _Cached('flora_settlement', code, spool, ground, water_at, grids)
    town_key = [cached_s.stage.key(_town_key(t), getattr(t, 'scene_stamp', None), getattr(t, 'h_digest', None),
                                   _stamp(tile_flora._flora_path(t.scene, scene_obj_dirs))) if cached_s.stage else None for t in towns]
    par = workers > 1 and worker_ground is not None and (water_at is None or worker_water is not None)
    if workers > 1 and not par:
        log(f'flora cells: --flora-workers {workers} needs picklable samplers (grid_samplers); one process')
    if par:
        # The cache is read here, the misses planned in the workers (one scene's tiles a job, settlements 8 a job), and every
        # product added to the spool in the serial order: tiles by index, then the settlements.
        got_t = {k: cached.lookup(tile_key[k]) for k in picks}
        got_s = {i: cached_s.lookup(town_key[i]) for i in range(len(towns))}
        by_scene = collections.OrderedDict()
        for k in picks:
            if got_t[k] is None:
                by_scene.setdefault(tiles[k][3], []).append(k)
        miss_s = [i for i in range(len(towns)) if got_s[i] is None]
        jobs = [('tile', ks) for ks in by_scene.values()] + [('town', miss_s[j:j + 8]) for j in range(0, len(miss_s), 8)]
        jobs.sort(key=lambda j: -len(j[1]) if j[0] == 'tile' else 0)        # the big scenes first, so none is left alone at the end
        ctx = dict(tiles=tiles, everywhere=everywhere, scene_obj_dirs=scene_obj_dirs, M=M, towns=_portable(towns, log), tile_spacing=tile_spacing,
                   origin=origin, min_ground=min_ground, ground=worker_ground, water_at=worker_water, modules=modules,
                   settlement_min_ground=settlement_min_ground)
        miss_t = sum(len(v) for v in by_scene.values())
        log(f'flora cells: {len(jobs)} jobs ({miss_t} tiles in {len(by_scene)} scenes, {len(miss_s)} settlements) in {workers} processes; '
            f'{len(picks) - miss_t} tiles and {len(towns) - len(miss_s)} settlements from the cache')
        done_t, done_s = {}, {}
        nxt, n_add = 0, 0
        pool = _pool(workers, _plan_init, ctx)
        try:
            for part in pool.imap_unordered(_plan_job, jobs):
                for what, k, product, gbox, wbox in part:
                    (done_t if what == 'tile' else done_s)[k] = (product, gbox, wbox)
                while nxt < len(picks) and (got_t[picks[nxt]] is not None or picks[nxt] in done_t):   # the tiles in order, as they're ready
                    k = picks[nxt]
                    if got_t[k] is not None:
                        spool.add(got_t[k])
                    else:
                        product, gbox, wbox = done_t.pop(k)
                        spool.add(product)
                        cached.store(tile_key[k], product, gbox, wbox)
                    nxt += 1
                    n_add += 1
                    if n_add % 500 == 0:
                        log(f'  flora cells: tiles {n_add}/{len(picks)}, {spool.count / 1e6:.2f} M instances ({time.time() - t0:.0f} s)')
        finally:
            pool.close()
            pool.join()
        if nxt < len(picks):
            raise RuntimeError(f'flora cells: {len(picks) - nxt} tiles never came back from the workers')
        cached.report(log)
        n_tile = spool.count
        for i in range(len(towns)):
            if got_s[i] is not None:
                spool.add(got_s[i])
            else:
                product, gbox, wbox = done_s.pop(i)
                spool.add(product)
                cached_s.store(town_key[i], product, gbox, wbox)
        cached_s.report(log)
    else:
        for n, k in enumerate(picks):
            cached.add(tile_key[k], lambda g_, w_: tile_flora.plan(tiles, everywhere, scene_obj_dirs, M, g_, towns, tile_spacing, origin, min_ground=min_ground,
                                                                   water_at=w_, only={k}, caches=caches, quiet=True))
            if n % 500 == 0:
                log(f'  flora cells: tiles {n}/{len(picks)}, {spool.count / 1e6:.2f} M instances ({time.time() - t0:.0f} s)')
        cached.report(log)
        n_tile = spool.count
        for i, t in enumerate(towns):
            cached_s.add(town_key[i], lambda g_, w_: tile_flora.plan_settlements([t], everywhere, scene_obj_dirs, g_, origin, water_at=w_, quiet=True,
                                                                                     min_ground=settlement_min_ground))
        cached_s.report(log)
    del caches
    n_own = spool.count - n_tile
    spool.add(spool.encode(extra))
    spool.flush()
    log(f"flora cells: {n_tile} instances from the tiles, {n_own} on the settlements' own ground, {spool.count - n_tile - n_own} extra; "
        f'{spool.dropped} dropped, {len(spool.left)} with no meta mesh in any season ({time.time() - t0:.0f} s)')
    out = pack_dir or os.path.join(M, 'StreamPacks', f'{world}_flora')
    os.makedirs(out, exist_ok=True)
    index_path = os.path.join(out, 'regions.json')
    try:
        with open(index_path, encoding='utf-8') as fh:
            known = json.load(fh)
    except (OSError, ValueError):
        known = {}
    if os.path.exists(index_path):
        os.remove(index_path)                     # (back only once every region is written: a stopped build reuses nothing)
    region_code = build_cache.digest(build_cache.code_of(fn=(write_region, _comp, _scene, _head, _tail, _deflate)), res.fingerprint(), world,
                                     tile_flora.CELL_NEAR, tile_flora.CELL_FAR, tile_flora.MAX_COMPONENTS, TREES_NATIVE[0], PIECE_ENTITIES[0],
                                     (build_cache.file_bytes_digest(footprints), footprint_margin) if footprints else None)
    st = dict(raw=0, bytes=0, scenes=0, comps=0, cells_n=0, cells_f=0, max_cell=0, trees=0)
    used = {k: set() for k in ('n', 's0', 's1', 's2', 's3')}
    files = sorted(os.listdir(spool.dir))
    regions, written = {}, 0
    clear = RoadClear(roads, res, modules, road_margin) if roads is not None else None
    feet = FootprintClear(footprints, footprint_margin, res, origin) if footprints else None
    if par and len(files) > 1:
        # One region file a job; the entries are assembled in file order below, as the serial loop does.
        ctx = dict(res=res, clear=clear, feet=feet, spool_dir=spool.dir, out=out, region_code=region_code, digests=build_cache.enabled(), known=known, world=world,
                   max_components=tile_flora.MAX_COMPONENTS, trees_native=TREES_NATIVE[0], piece_entities=PIECE_ENTITIES[0])
        by_file = {}
        pool = _pool(workers, _region_init, ctx)
        try:
            for f, fpk, got, w_, dropped, fdropped in pool.imap_unordered(_region_job, files, chunksize=4):
                by_file[f] = (fpk, got)
                written += w_
                if dropped:
                    clear.dropped.update(dropped)
                if fdropped:
                    feet.dropped.update(fdropped)
        finally:
            pool.close()
            pool.join()
        region_list = [by_file[f] for f in files]
    else:
        region_list = []
        for f in files:
            with open(os.path.join(spool.dir, f), 'rb') as fh:
                raw = fh.read()
            a = np.frombuffer(raw, REC)
            if clear is not None:
                a = clear.keep(a)
                raw = a.tobytes()                     # (the region's digest follows what stays)
            if feet is not None:
                a = feet.keep(a)
                raw = a.tobytes()
            fpk = f'r_{f[:-4]}.fpk'
            path = os.path.join(out, fpk)
            d = build_cache.digest(region_code, raw, [res.kinds[int(k)] for k in np.unique(a['kind'])]) if build_cache.enabled() else None
            got = known.get(fpk)
            if d is None or not got or got['d'] != d or not os.path.exists(path) or os.path.getsize(path) != got['st']['bytes']:
                r_st, r_used = write_region(path, a, res, world)
                got = dict(d=d, st=r_st, used=r_used)
                written += 1
            region_list.append((fpk, got))
    for fpk, got in region_list:
        regions[fpk] = got
        for k_, v in got['st'].items():
            st[k_] = max(st[k_], v) if k_ == 'max_cell' else st[k_] + v
        for k_, v in got['used'].items():
            used[k_].update(v)
    for f in os.listdir(out):
        if f.endswith('.fpk') and f not in regions:
            os.remove(os.path.join(out, f))
    with open(index_path, 'w', encoding='utf-8') as fh:
        json.dump(regions, fh)
    write_prewarm(M, world, used)
    shutil.rmtree(spool.dir, ignore_errors=True)
    if feet is not None:
        log(f'flora cells: building footprints ({len(feet.boxes)} from {footprints}, margin {footprint_margin:.1f} m) dropped '
            f'{sum(feet.dropped.values())} tree instances under {len(feet.dropped)} settlements\' buildings; most: '
            + ', '.join(f'{k} {v}' for k, v in feet.dropped.most_common(6)))
    if clear is not None:
        log(f'flora cells: road clearing ({clear.km:.0f} km, margin {road_margin:.1f} m) dropped {clear.dropped["body"]} trunks and big rocks, '
            f'{clear.dropped["other"]} other instances on the carriageway')
    log(f'flora cells: {len(files)} regions ({written} written), {st["cells_n"]} near and {st["cells_f"]} far cells, {st["scenes"]} scenes, {st["comps"]} components '
        f'(busiest cell in a season {st["max_cell"]}); {st["raw"] / 1e9:.2f} GB of xml -> {st["bytes"] / 1e9:.2f} GB in {out}; '
        f'meta meshes by season {[len(used["n"] | used[f"s{s}"]) for s in range(4)]}'
        + (f'; {st["trees"]} tree-flagged instances as native flora records (--flora-trees-native)' if TREES_NATIVE[0] else '') + f' ({time.time() - t0:.0f} s)')
    return spool.left
