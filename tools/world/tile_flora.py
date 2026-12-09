"""The battle scenes' hand-placed flora (their flora.bin) for the battle-stamp pilots (BATTLE_STAMP_PILOT.md 1b).

A native battle scene carries, besides its layer flora, instances painted one by one in the editor: rocks, brushwood,
shrubs, green mixes, a few trees (biome_012 2.2k in its 0.74 km2, 020 15.3k, t 0.8k, biome_030 2.6k with 417 spruces).
Our world's flora.bin was empty. Inside a pilot, each battle tile contributes the instances of its playable area,
turned with the tile and kept by the rules the tile props follow (bake_entities.bake_tiles): only where this tile is the
nearest, not on a settlement's own ground, the sea floor or under a river; re-seated on our ground at their native
height above ground. Over the pilot's ease band (native_ground.STAMP_EASE) they thin out by a hash.

flora.bin (FLR2), read from the native files: b'FLR2', u32 payload bytes (file size - 8), u32 count; per instance u32
name length, the kind name, u32 (a per-instance value, kept), 20 floats: a 4x4 frame (rows: scaled side, forward and up
vectors, then the origin at floats 12-14, w 1) and 4 more (1.0 in every file read; kept).
"""
import collections
import functools
import hashlib
import math
import os
import re
import struct

import numpy as np

ABOVE = (-1.0, 3.0)    # m: an instance's height above ground (from its scene) is clamped to this
# Standing trees and conifers by flora kind name (--hybrid-village-trees; Native + NavalDLC flora_kinds.xml: every conifer
# kind is a pine or a spruce -- flora_tree_spruce_forest, tree_high__mix_pine, flora_tree_pines_01 ...; no cypress kind).
TREE_KIND = re.compile(r'tree|pine|spruce', re.I)
TREE_KIND_NOT = re.compile(r'seeds|branches|broken|cutted|stump|(^|_)log', re.I)
CONIFER_KIND = re.compile(r'pine|spruce', re.I)


@functools.lru_cache(maxsize=None)
def tree_class(name):
    """'conifer', 'tree', or '' (not a standing tree) for a flora kind name."""
    if not TREE_KIND.search(name) or TREE_KIND_NOT.search(name):
        return ''
    return 'conifer' if CONIFER_KIND.search(name) else 'tree'


def read(path):
    """[(name, u32, 20 floats)] of a flora.bin."""
    b = open(path, 'rb').read()
    if len(b) < 12 or b[:4] != b'FLR2':
        return []
    cnt = struct.unpack_from('<I', b, 8)[0]
    o, out = 12, []
    for _ in range(cnt):
        ln = struct.unpack_from('<I', b, o)[0]
        name = b[o + 4:o + 4 + ln].decode('utf-8', 'replace')
        o += 4 + ln
        flag = struct.unpack_from('<I', b, o)[0]
        o += 4
        out.append((name, flag, struct.unpack_from('<20f', b, o)))
        o += 80
    return out


def write(path, inst):
    body = bytearray(struct.pack('<I', len(inst)))
    for name, flag, f in inst:
        nb = name.encode('utf-8')
        body += struct.pack('<I', len(nb)) + nb + struct.pack('<I', flag) + struct.pack('<20f', *f)
    with open(path, 'wb') as fh:
        fh.write(b'FLR2' + struct.pack('<I', len(body)) + bytes(body))


def _flora_path(sid, scene_obj_dirs):
    for d in scene_obj_dirs:
        p = os.path.join(d, sid, 'flora.bin')
        if os.path.exists(p):
            return p
    return None


def _u(*k):
    return int(hashlib.md5(repr(k).encode()).hexdigest()[:8], 16) / 0xFFFFFFFF


def plan(tiles, pilots, scene_obj_dirs, module_dir, ground, settlements, tile_spacing=600.0, origin=(0.0, 0.0),
         min_ground=None, water_at=None, ease=300.0, only=None, layer_trees=False, caches=None, quiet=False):
    """The pilots' instances in this scene's coordinates: [(name, u32, 20 floats)]. tiles = [(x, y, angle, scene,
    centre_x, centre_y, half)] in world coordinates (bake_tiles' convention); pilots = [(x, y, r)] in the same frame;
    ground(x, y) -> height at scene coordinates; water_at(x, y) -> river level or nan."""
    import ground_layers
    ox, oy = origin
    D = tile_spacing
    hash_ = collections.defaultdict(list)
    for k, t in enumerate(tiles):
        hash_[(int(t[0] // D), int(t[1] // D))].append(k)
    cache, hcache = caches if caches is not None else ({}, {})    # (caches: the scenes read once over flora_cells' batches)
    stats = collections.Counter()
    kinds = collections.Counter()
    out = []
    for k, (tx, ty, ang, sid, scx, scy, half) in enumerate(tiles):
        if only is not None and k not in only:
            continue                                      # (a sample of the tiles: estimates)
        dp = min((math.hypot(tx - px, ty - py) - r for px, py, r in pilots), default=1e18)
        if dp > ease + 1.5 * half:
            continue
        if sid not in cache:
            try:
                hcache[sid] = ground_layers.harvest_heights(module_dir, sid)
            except Exception:  # noqa: BLE001 -- not harvested: instances keep no height above ground
                hcache[sid] = None
            if layer_trees:
                # The scene's tree LAYERS as instances over its playable square (--tile-trees), instead of its flora.bin.
                modules = os.path.dirname(os.path.abspath(module_dir))
                cache[sid] = layer_tree_instances(sid, hcache[sid][0], hcache[sid][1], (scx - half, scy - half, scx + half, scy + half),
                                                  scene_obj_dirs, modules) if hcache[sid] is not None else []
            else:
                p = _flora_path(sid, scene_obj_dirs)
                cache[sid] = read(p) if p else []
        inst = cache[sid]
        if not inst:
            continue
        hs = hcache[sid]
        c_, s_ = math.cos(ang), math.sin(ang)
        near = [tiles[j] for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in hash_.get((int(tx // D) + dx, int(ty // D) + dy), []) if j != k]
        for i, (name, flag, f) in enumerate(inst):
            sx, sy, sz = f[12], f[13], f[14]
            if abs(sx - scx) > half or abs(sy - scy) > half:
                stats['outside_playable'] += 1
                continue
            wx = tx + c_ * (sx - scx) - s_ * (sy - scy)
            wy = ty + s_ * (sx - scx) + c_ * (sy - scy)
            d = min(math.hypot(wx - px, wy - py) - r for px, py, r in pilots)
            if d > 0 and _u(k, i) > 1.0 - d / ease:
                stats['outside_pilot'] += 1
                continue
            d0 = (wx - tx) ** 2 + (wy - ty) ** 2
            if any((wx - t[0]) ** 2 + (wy - t[1]) ** 2 < d0 for t in near):
                stats['other_tile'] += 1
                continue
            hit = None
            for st in settlements:
                if abs(wx - st.world[0]) >= 1200 or abs(wy - st.world[1]) >= 1200:
                    continue
                d = math.hypot(wx - st.world[0], wy - st.world[1]) - float(st.outer_at_scene(*st.to_scene(wx, wy)))
                # (--hybrid-flora-standoff M: past a cut core's edge only trees keep the 30 m; grass, bushes and ground cover
                # come to M m of it -- the core's own flora stops at that edge. Inside the core, d < 0 < M: none, as before.)
                so_ = getattr(st, 'flora_standoff', None)
                if d < (30.0 if so_ is None or tree_class(name) else so_):
                    hit = 'in_settlement'
                    break
                # --hybrid-village-trees (L2e, Echarfurd's toft: the tiles' spruces crowded native's field edge): past a hybrid
                # village's core edge no trees within its band's CLEAR m, no conifers within BAND m (broadleaf stays).
                tb = getattr(st, 'tree_band', None)
                if tb and d < tb[1]:
                    tc = tree_class(name)
                    if tc and d < tb[0]:
                        hit = 'hybrid_tree_clear'
                        break
                    if tc == 'conifer':
                        hit = 'hybrid_conifer'
                        break
            if hit:
                stats[hit] += 1
                continue
            g = ground(wx - ox, wy - oy)
            if min_ground is not None and g < min_ground:
                stats['under_sea'] += 1
                continue
            if water_at is not None:
                lvl = water_at(wx - ox, wy - oy)
                if lvl == lvl and g < lvl - 0.1:
                    stats['under_river'] += 1
                    continue
            above = 0.0
            if hs is not None:
                h, sp = hs
                above = sz - float(h[min(h.shape[0] - 1, max(0, int(sy / sp))), min(h.shape[1] - 1, max(0, int(sx / sp)))])
            f2 = list(f)
            for r_ in range(3):                                   # the frame's rows turned with the tile (about z)
                a, b = f[4 * r_], f[4 * r_ + 1]
                f2[4 * r_], f2[4 * r_ + 1] = c_ * a - s_ * b, s_ * a + c_ * b
            f2[12], f2[13], f2[14] = wx - ox, wy - oy, g + max(ABOVE[0], min(above, ABOVE[1]))
            out.append((name, flag, tuple(f2)))
            kinds[name] += 1
            stats['kept'] += 1
    top = ', '.join(f'{n} {c}' for n, c in kinds.most_common(8))
    what = 'tree-layer' if layer_trees else 'hand-placed'
    if not quiet:
        print(f'tile flora: {stats["kept"]} {what} instances from the battle tiles in {len(pilots)} pilot(s) '
              f'({dict(stats)}); kinds: {top}')
    return out


PLACE_C = 150.0   # instances a km2 of layer weight per density^2 (native_ground.PLACE_C: the engine's placement, measured)


def _variations(modules):
    """{kind: summer variation count} from flora_kinds.xml (a flora.bin instance's u32 is its variation index)."""
    import xml.etree.ElementTree as ET
    out = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            for sk in k.iter('seasonal_kind'):
                if sk.get('season') == 'summer':
                    out[k.get('name')] = max(1, len(list(sk.iter('flora_variation'))))
    return out


def layer_tree_instances(scene, h, spacing, box, scene_obj_dirs, modules):
    """A scene's tree flora LAYERS as instances in scene coordinates within box (x0, y0, x1, y1): each tree mesh of a tree
    layer placed at the engine's density (PLACE_C x density^2 per km2 of weight) on a jittered grid, the variation, yaw and
    size random (seeded by the scene), on the ground (0 m above). [(name, variation, 20 floats)]."""
    import random
    import ground_layers as gl
    import ground_stats as gs
    g = gl.scene_ground(scene, scene_obj_dirs, h, spacing, keep_flora=True)
    if g is None:
        return []
    fk = gs.flora_kinds(modules)
    nvar = _variations(modules)
    sp = g['spacing']
    rnd = random.Random(scene)
    out = []

    def ground(x, y):
        return float(h[min(h.shape[0] - 1, max(0, int(y / spacing))), min(h.shape[1] - 1, max(0, int(x / spacing)))])
    for k, L in enumerate(g['layers']):
        if not L['flora']:
            continue
        for m in gs.layer_meshes(L['xml']):
            f = fk.get(m['name'])
            if not f or f['vd'] <= 300 or f['bb'] < gs.TREE_BB or m['density'] <= 0:
                continue
            d = m['density'] * f['dm']
            per_km2 = PLACE_C * d * d
            cell = math.sqrt(0.5e6 / per_km2)                     # about half an instance a cell at full weight
            W = g['weights'][k]
            ny, nx = W.shape
            x0, y0, x1, y1 = max(0.0, box[0]), max(0.0, box[1]), min(nx * sp, box[2]), min(ny * sp, box[3])
            for gy in np.arange(y0, y1, cell):
                for gx in np.arange(x0, x1, cell):
                    sx, sy = gx + rnd.random() * cell, gy + rnd.random() * cell
                    w = float(W[min(ny - 1, int(sy / sp)), min(nx - 1, int(sx / sp))])
                    if w <= 0.004 or rnd.random() >= per_km2 * w * cell * cell / 1e6:
                        continue
                    a, sc = rnd.random() * 2 * math.pi, 0.8 + 0.4 * rnd.random()
                    c_, s_ = math.cos(a) * sc, math.sin(a) * sc
                    f20 = (c_, s_, 0.0, 0.0, -s_, c_, 0.0, 0.0, 0.0, 0.0, sc, 0.0, sx, sy, ground(sx, sy), 1.0, 1.0, 1.0, 1.0, 1.0)
                    out.append((m['name'], rnd.randrange(nvar.get(m['name'], 1)), f20))
    return out


def tree_layer_instances(t, scene_obj_dirs, modules):
    """A settlement's tree layers as instances (layer_tree_instances) round its own ground."""
    r = float(np.max(t.outer_at_scene(t.center[0], t.center[1]))) + 1.0 if hasattr(t, 'outer_at_scene') else 400.0
    box = (t.center[0] - r - 300, t.center[1] - r - 300, t.center[0] + r + 300, t.center[1] + r + 300)
    return layer_tree_instances(t.scene, t.h, t.spacing, box, scene_obj_dirs, modules)


def plan_settlements(towns, pilots, scene_obj_dirs, ground, origin=(0.0, 0.0), water_at=None, tree_layers=False, quiet=False, min_ground=None):
    """The hand-placed flora of the settlements inside the pilots (their own scene's flora.bin: vlandia_town_e holds 2,986,
    2,920 flora_green__mix and 20 pines -- Sargot's in-town tall grass and pines, S2 2026-10-26), carried through each
    settlement's placement (settlements.Settlement: to_world, theta, its scene heights): only on its own ground (within
    outer_at_scene of its centre; the battle tiles' flora stops 30 m beyond it), re-seated on our ground at the native
    height above ground. [(name, u32, 20 floats)] in this scene's coordinates."""
    ox, oy = origin
    stats = collections.Counter()
    kinds = collections.Counter()
    out = []
    for t in towns:
        if not hasattr(t, 'to_world') or not pilots:
            continue
        if min(math.hypot(t.world[0] - px, t.world[1] - py) - r for px, py, r in pilots) > 0:
            continue
        p = _flora_path(t.scene, scene_obj_dirs)
        inst = read(p) if p and tree_layers != 'only' else []
        if tree_layers:
            # Its tree LAYERS too (--town-trees): native_ground leaves them out of the pilot settlements' conversion.
            tl = tree_layer_instances(t, scene_obj_dirs, os.path.dirname(os.path.dirname(os.path.abspath(scene_obj_dirs[0]))))
            stats['tree_layer_instances'] += len(tl)
            inst = inst + tl
        if not inst:
            continue
        th = float(getattr(t, 'theta', 0.0))
        c_, s_ = math.cos(th), math.sin(th)
        for name, flag, f in inst:
            sx, sy, sz = f[12], f[13], f[14]
            if math.hypot(sx - t.center[0], sy - t.center[1]) > float(t.outer_at_scene(sx, sy)):
                stats['beyond_own_ground'] += 1
                continue
            wx, wy = (float(v) for v in t.to_world(sx, sy))
            g = ground(wx - ox, wy - oy)
            if min_ground is not None and g < min_ground:
                # (--flora-settlement-sea: under the sea level, as the tile flora's test -- a river carved to the sea beside
                # the settlement, a navigable channel or a ridge cut; Mareiven's bushes in its river, build 67)
                stats['under_sea'] += 1
                continue
            if water_at is not None:
                lvl = water_at(wx - ox, wy - oy)
                if lvl == lvl and g < lvl - 0.1:
                    stats['under_water'] += 1
                    continue
            above = float(sz - t.scene_height(sx, sy))
            f2 = list(f)
            for r_ in range(3):
                a, b = f[4 * r_], f[4 * r_ + 1]
                f2[4 * r_], f2[4 * r_ + 1] = c_ * a - s_ * b, s_ * a + c_ * b
            f2[12], f2[13], f2[14] = wx - ox, wy - oy, g + max(ABOVE[0], min(above, ABOVE[1]))
            out.append((name, flag, tuple(f2)))
            kinds[name] += 1
            stats['kept'] += 1
    top = ', '.join(f'{n} {c}' for n, c in kinds.most_common(6))
    if not quiet:
        print(f'settlement flora: {stats["kept"]} hand-placed instances of the settlements in the pilots ({dict(stats)}); kinds: {top}')
    return out


def cap_trees(inst, modules, node_size, cap):
    """The trees thinned so no (kind, terrain node) group holds more than cap (--tree-cap: the engine's O(n^2) tree pass at
    load), each over-full group thinned evenly by a hash of the instance (stands keep their shape at a lower density);
    other kinds untouched. Returns (kept, removed)."""
    import ground_stats as gs
    fk = gs.flora_kinds(modules)

    def key(name, f):
        k = fk.get(name)
        return (name, int(f[12] // node_size), int(f[13] // node_size)) if k and k['vd'] > 300 and k['bb'] >= gs.TREE_BB else None
    count = collections.Counter(key(n, f) for n, _, f in inst)
    out, removed = [], 0
    for n, v, f in inst:
        k = key(n, f)
        if k is not None and count[k] > cap and _u('cap', n, round(f[12], 2), round(f[13], 2)) >= cap / count[k]:
            removed += 1
            continue
        out.append((n, v, f))
    return out, removed


CELL_NEAR, CELL_FAR = 128.0, 256.0   # m: the streamed flora cells (FLORA_ENTITY_STREAMING.md): kinds seen to NEAR_VIEW, the rest
NEAR_VIEW = 100.0
MAX_COMPONENTS = 1000   # meta mesh components a merged flora entity at most


def variation_names(modules, season='summer'):
    """{kind: [variation names of the season, in order]} from flora_kinds.xml (a flora.bin instance's u32 indexes it)."""
    import xml.etree.ElementTree as ET
    out = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            for sk in k.iter('seasonal_kind'):
                if sk.get('season') == season:
                    out[k.get('name')] = [v.get('name') for v in sk.iter('flora_variation')]
    return out


def package_names(modules):
    """Every asset name in the game's packages (the .tpac headers' tables), cached by the packages' stamp: a flora
    variation's meta mesh exists when its name is among them (87 % of the hand-placed instances, 2026-10-26)."""
    import pickle
    import re as re_
    import tpac
    import ground_layers as gl
    roots = [os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')]
    st = tpac.stamp(roots)
    cp = os.path.join(gl.CACHE_DIR, 'package_names.pkl')
    if os.path.exists(cp):
        with open(cp, 'rb') as fh:
            c = pickle.load(fh)
        if c.get('stamp') == st:
            return c['names']
    names = set()
    for f, _, _ in st:
        with open(f, 'rb') as fh:
            head = fh.read(0x24)
            if head[:4] != b'TPAC':
                continue
            table = struct.unpack_from('<II', head, 0x18)[1]
            tb = fh.read(table)
        names.update(m.group(0).decode() for m in re_.finditer(rb'[A-Za-z0-9_.]{4,100}', tb))
    os.makedirs(os.path.dirname(cp), exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(dict(stamp=st, names=names), fh, protocol=pickle.HIGHEST_PROTOCOL)
    return names


def cells_xml(inst, modules, origin=(0.0, 0.0)):
    """The instances as streamed merged entities (FLORA_ENTITY_STREAMING.md, the pilot: summer only): per cell one
    physics-free entity of meta_mesh_components (the variation's meta mesh, position relative to the cell's middle with
    the ground's z, rotation, scale), groups cwe_fn_<ix>_<iy> (kinds seen to NEAR_VIEW m, CELL_NEAR m cells) and
    cwe_ff_<ix>_<iy> (the rest, CELL_FAR m). Instances whose kind or variation has no meta mesh are returned for
    flora.bin. Returns (xml, [left for flora.bin], stats)."""
    import ground_stats as gs
    fk = gs.flora_kinds(modules)
    vn = variation_names(modules)
    have = package_names(modules)
    ox, oy = origin
    cells, left = {}, []
    stats = collections.Counter()
    for name, var, f in inst:
        vs = vn.get(name) or []
        mesh = vs[var] if 0 <= var < len(vs) else (vs[0] if vs else None)
        if not mesh or mesh not in have:
            left.append((name, var, f))
            stats['no_meta_mesh'] += 1
            continue
        near = fk.get(name, {}).get('vd', 1e9) <= NEAR_VIEW
        size = CELL_NEAR if near else CELL_FAR
        wx, wy = f[12] + ox, f[13] + oy
        cells.setdefault(('n' if near else 'f', int(wx // size), int(wy // size)), []).append((mesh, f))
        stats['near' if near else 'far'] += 1
    out = []
    for (tier, ix, iy), items in sorted(cells.items()):
        size = CELL_NEAR if tier == 'n' else CELL_FAR
        cx, cy = (ix + 0.5) * size - ox, (iy + 0.5) * size - oy
        comps = []
        for mesh, f in items:
            sc = math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2) or 1.0
            sz = math.sqrt(f[8] ** 2 + f[9] ** 2 + f[10] ** 2) or sc
            yaw = math.atan2(f[1], f[0])
            rx = math.asin(max(-1.0, min(1.0, f[6] / (math.sqrt(f[4] ** 2 + f[5] ** 2 + f[6] ** 2) or 1.0))))
            ry = -math.asin(max(-1.0, min(1.0, f[2] / sc)))
            comps.append(f'<meta_mesh_component name="{mesh}" position="{f[12] - cx:.3f}, {f[13] - cy:.3f}, {f[14]:.3f}" '
                         f'rotation="{rx:.4f}, {ry:.4f}, {yaw:.4f}" scale="{sc:.3f}, {sc:.3f}, {sz:.3f}"/>')
        # A dense tree cell held 8,427 components (build 51's pilot): children of at most MAX_COMPONENTS each, adopted apart.
        kids = ''.join(f'<game_entity name="cwe_flora_{tier}_{ix}_{iy}_{k // MAX_COMPONENTS}" mobility="0"><tags><tag name="cwe_flora_summer"/></tags>'
                       f'<transform position="{cx:.3f}, {cy:.3f}, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
                       f'<components>{"".join(comps[k:k + MAX_COMPONENTS])}</components></game_entity>' for k in range(0, len(comps), MAX_COMPONENTS))
        out.append(f'<game_entity name="cwe_f{tier}_{ix}_{iy}" mobility="0"><transform position="0.000, 0.000, 0.000" '
                   f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')
    stats['cells_near'] = sum(1 for k in cells if k[0] == 'n')
    stats['cells_far'] = sum(1 for k in cells if k[0] == 'f')
    return NL_.join(out), left, dict(stats)


NL_ = chr(10)


def tree_report(inst, modules, node_size, cell=512.0):
    """The flora.bin's trees for the build report (the engine's O(n^2) tree proximity pass at load, 0x3EF1E8, works per
    bucket; its bucket is not known, so per kind per terrain node and per kind per 512 m cell are logged as proxies):
    the count by kind, the largest (kind, node) and (kind, cell) groups, and sum(n^2) over each grouping (a relative
    cost index for the A/B against flora_notrees.bin). Returns the report line."""
    import ground_stats as gs
    fk = gs.flora_kinds(modules)
    kinds = collections.Counter()
    by_node, by_cell = collections.Counter(), collections.Counter()
    for name, _, f in inst:
        k = fk.get(name)
        if not k or k['vd'] <= 300 or k['bb'] < gs.TREE_BB:
            continue
        kinds[name] += 1
        by_node[(name, int(f[12] // node_size), int(f[13] // node_size))] += 1
        by_cell[(name, int(f[12] // cell), int(f[13] // cell))] += 1
    if not kinds:
        return 'flora.bin trees: none'
    (kn, nmax), (kc, cmax) = by_node.most_common(1)[0], by_cell.most_common(1)[0]
    sq_n, sq_c = sum(v * v for v in by_node.values()), sum(v * v for v in by_cell.values())
    return (f'flora.bin trees: {sum(kinds.values())} in {len(kinds)} kinds ({", ".join(f"{n} {c}" for n, c in kinds.most_common(6))}); '
            f'per kind and terrain node: max {nmax} ({kn[0]} at node {kn[1]},{kn[2]}), sum n^2 {sq_n / 1e6:.1f} M; '
            f'per kind and {cell:.0f} m cell: max {cmax} ({kc[0]}), sum n^2 {sq_c / 1e6:.2f} M')


class _Disc:
    """A settlement as the plan reads it, from native_settlements_<scene>.tsv: a disc of its outer radius."""

    def __init__(self, sid, x, y, r):
        self.id, self.world, self._r = sid, (x, y), r

    def to_scene(self, x, y):
        return x, y

    def outer_at_scene(self, x, y):
        return self._r


def main():
    """Offline, for a load test on a deployed world: python -I tile_flora.py <module dir> <scene> <out flora.bin> [pilot ...]
    (default town_V1:3000). Ground from the deployed terrain.bin, settlements as discs, inland water from the water fill's
    planes; nothing in the module is written unless <out> points there."""
    import sys
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path[:0] = [here, os.path.join(here, '..', 'navmesh')]
    import ground_stats as gs
    import native_ground as ng
    M, scene, out = sys.argv[1:4]
    specs = sys.argv[4:] or ['town_V1:3000']
    modules = os.path.dirname(os.path.abspath(M))
    w = gs.read_world(M, scene)
    ns = w['node_size']
    nodes = {}

    def ground(x, y):
        nx_, ny_ = int(x // ns), int(y // ns)
        if not (0 <= nx_ < w['nx'] and 0 <= ny_ < w['ny']):
            return -1e9
        if (nx_, ny_) not in nodes:
            nodes[(nx_, ny_)] = gs.world_node(w, nx_, ny_)[0]
        h = nodes[(nx_, ny_)]
        st = ns / (h.shape[0] - 1)
        fx, fy = (x - nx_ * ns) / st, (y - ny_ * ns) / st
        j0, i0 = min(int(fx), h.shape[1] - 2), min(int(fy), h.shape[0] - 2)
        tx, ty = fx - j0, fy - i0
        return float((h[i0, j0] * (1 - tx) + h[i0, j0 + 1] * tx) * (1 - ty) + (h[i0 + 1, j0] * (1 - tx) + h[i0 + 1, j0 + 1] * tx) * ty)
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8')]
    towns = [_Disc(r[0], float(r[2]), float(r[3]), float(r[7]) if len(r) > 7 and r[7] else float(r[6])) for r in rows if len(r) > 7]
    planes = gs.water_planes(M, scene)

    def water_at(x, y):
        for cx, cy, z, sx, sy in planes.get((int(x // 1000), int(y // 1000)), ()):
            if abs(x - cx) <= sx / 2 and abs(y - cy) <= sy / 2:
                return z
        return float('nan')
    tiles_f = os.path.join(M, 'battle_tiles_naval.tsv')
    tiles = [(float(f[0]), float(f[1]), float(f[2]), f[3], float(f[4]), float(f[5]), float(f[6]))
             for f in (l.rstrip('\n').split('\t') for l in open(tiles_f, encoding='utf-8')) if len(f) >= 7]
    inst = plan(tiles, ng.parse_stamp(specs, towns), gs.scene_obj_dirs(modules), M, ground, towns,
                origin=(w['cx0'], w['cy0']), min_ground=w['sea'], water_at=water_at)
    write(out, inst)
    print(f'wrote {out}: {len(inst)} instances, {os.path.getsize(out) / 1e6:.1f} MB')


def main_cap():
    """python -I tile_flora.py cap <flora.bin> <flora_notrees.bin> <out flora.bin> <cap> [node_size=3256]: a built world's
    flora.bin with its tree-layer trees (those not in flora_notrees.bin) capped per kind and terrain node, the hand-placed
    instances kept as they are -- a live A/B of --tree-cap without a rebuild."""
    import sys
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path[:0] = [here, os.path.join(here, '..', 'navmesh')]
    full, notrees, out, cap = sys.argv[2], sys.argv[3], sys.argv[4], int(sys.argv[5])
    node_size = float(sys.argv[6]) if len(sys.argv) > 6 else 3256.0
    modules = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(full)))))
    base = read(notrees)
    left = collections.Counter((n, v, tuple(round(x, 4) for x in f)) for n, v, f in base)
    trees = []
    for n, v, f in read(full):
        k = (n, v, tuple(round(x, 4) for x in f))
        if left[k] > 0:
            left[k] -= 1
        else:
            trees.append((n, v, f))
    kept, removed = cap_trees(trees, modules, node_size, cap)
    write(out, base + kept)
    print(f'{out}: {len(base)} hand-placed + {len(kept)} of {len(trees)} tree-layer trees (cap {cap}: {removed} out); ' +
          tree_report(base + kept, modules, node_size))


if __name__ == '__main__':
    import sys as _s
    main_cap() if len(_s.argv) > 1 and _s.argv[1] == 'cap' else main()
