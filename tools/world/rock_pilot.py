"""The scanned-rock pilot (NATIVE_GROUND_DESIGN 9, coordinator 2026-10-25): G3's Poly Haven rocks round Seonon's forest
loop and Epicrotea's dry hills only, for the user's side-by-side verdict against native's rocks before anything goes
map-wide. The ground palette and native's rock flora are left exactly as they are.

  - small and medium rocks: physics-free, MERGED -- one entity per countryside cell (CELL m), each rock a
    meta_mesh_component with its own position, rotation (radians, as native's components) and scale, LODs from the
    meta mesh;
  - the two big boulders (rows with a body and a prefab): a few dozen static entities with their simple bodies.
Groups cwe_rk_<ix>_<iy> (identity frame); stream_settlements streams each as a unit "tile_k<ix>_<iy>"; the runtime shows
them with rock_pilot=1 (battle_settings), so the user can compare with them off.

Input: G3's flora_rocks.tsv (tools/assets/natural/process_pilot.py): kind, variation, class, bb_radius, body, material,
size_m, lod_triangles, and after the editor import meta_mesh (the pack's name, default the variation) and prefab (the
bodied boulders' prefab). No file: no rocks (build_native_scene --rock-pilot PATH).
"""
import math
import os
import re

import numpy as np

CELL = 512.0          # the countryside cells (countryside.CELL)
BAND = 600.0          # m either side of the Battanian loop
EMPIRE_RING = (450.0, 2200.0)   # m from Epicrotea's centre: its dry hills
AREAS = (
    # name, settlement ids along the loop (in order) or a ring centre, the rock kinds' prefix, the ground rule
    ('battania', ('village_B4_2', 'village_B4_3', 'town_B4', 'village_B4_4'), 'cwe_rocks_forest', 'forest'),
    ('empire', ('town_EN1',), 'cwe_rocks_dry', 'dry'),
)
SEED_STEP = 34.0      # m: the cluster seed lattice
P_FOREST = 0.30       # a seed's chance at full tree cover (forest rule)
P_DRY = 0.18          # at the best slope (dry rule)
CLUSTER = (2, 6)      # rocks in a cluster
CLUSTER_R = 4.5       # m
BOULDERS_MAX = 30     # bodied boulders per area
BOULDER_EVERY = 0.08  # a cluster's chance of a bodied boulder at its heart (until BOULDERS_MAX)
ROAD_KEEP = 5.0       # m beyond a road's or path's half width
SITE_KEEP = 35.0      # m round a work site, a farm plot, a fence, a milestone
MAX_SLOPE = 38.0      # deg


def _h(*a):
    import hashlib
    return int(hashlib.md5(repr(a).encode()).hexdigest()[:8], 16) / 0xFFFFFFFF


def read_rows(path):
    """flora_rocks.tsv -> [dict] (size_m: the largest side, metres)."""
    rows = []
    if not path or not os.path.exists(path):
        return rows
    with open(path, encoding='utf-8') as fh:
        head = None
        for line in fh:
            f = line.rstrip('\r\n').split('\t')
            if not line.strip() or line.startswith('#'):
                continue
            if head is None:
                head = f
                continue
            r = dict(zip(head, f))
            nums = [float(v) for v in re.findall(r'[\d.]+', r.get('size_m', '') or '')]
            r['size'] = max(nums) if nums else 1.0
            r['bb'] = float(r.get('bb_radius') or 0.5)
            r['meta_mesh'] = r.get('meta_mesh') or r['variation']
            for k in ('body', 'prefab'):
                if (r.get(k) or '').strip().lower() in ('', 'none', '-'):
                    r[k] = ''
            rows.append(r)
    return rows


def plan(P, rows, H, sp, sea, log=print):
    """The rocks' positions (scene coordinates, as the countryside plan's): dict(rocks=[...], boulders=[...], counts)."""
    import countryside as cs
    if not rows or not P:
        return None
    towns = {t.id: t for t in P['towns']}
    roads = P['roads']
    paths = cs._Roads(P.get('paths') or [])
    slope = cs._slope(H, sp)
    tree_cov = P.get('tree_cov')
    water = P.get('water')
    # A farm 'track' row (village to village) has no position (build 45: KeyError 'x').
    keep = [(s['x'], s['y']) for s in P.get('sites', []) if 'x' in s] + [(f['x'], f['y']) for f in P.get('farm', []) if 'x' in f] + \
           [(m[0], m[1]) for m in P.get('milestones', []) if isinstance(m, (tuple, list))]
    kh = {}
    for x, y in keep:
        kh.setdefault((int(x // 64), int(y // 64)), []).append((x, y))

    def near_keep(x, y):
        cx, cy = int(x // 64), int(y // 64)
        return any(math.hypot(x - a, y - b) < SITE_KEEP for dx in (-1, 0, 1) for dy in (-1, 0, 1) for a, b in kh.get((cx + dx, cy + dy), ()))

    def ground_ok(x, y):
        i, j = int(round(y / sp)), int(round(x / sp))
        if not (0 <= i < H.shape[0] and 0 <= j < H.shape[1]) or H[i, j] < sea + 1.0:
            return None
        if water is not None:
            w = water(x, y)
            if w == w and H[i, j] < w + 0.8:
                return None
        if any(math.hypot(x - fx, y - fy) < r for fx, fy, r in P['feet']):
            return None
        for t in P['towns']:
            cr = float(getattr(getattr(t, 't', t), 'city_radius', 0.0) or 0.0)
            if cr and math.hypot(x - t.world[0], y - t.world[1]) < cr + 60.0:
                return None
        s = float(slope[i, j])
        if s > MAX_SLOPE:
            return None
        if roads.dist(x, y, 20.0) < 4.5 + ROAD_KEEP or paths.dist(x, y, 12.0) < 1.5 + ROAD_KEEP or near_keep(x, y):
            return None
        return s

    def cover(x, y):
        if tree_cov is None:
            return 0.0
        tc = tree_cov(np.array([x]), np.array([y]))
        return float(sum(v[0] for v in tc.values()))

    out = dict(rocks=[], boulders=[], counts={})
    for name, ids, prefix, rule in AREAS:
        kinds = [r for r in rows if r['kind'].startswith(prefix)]
        small = [r for r in kinds if r.get('class', 'small') in ('small', 'medium')]
        bodied = [r for r in kinds if r.get('body') and r.get('prefab')]
        if not small:
            log(f'rock pilot {name}: no rocks of {prefix}* in the table')
            continue
        pts = [np.array(towns[i].world, np.float64) for i in ids if i in towns]
        if not pts:
            log(f'rock pilot {name}: none of {ids} in this world')
            continue
        if rule == 'forest':
            line = np.vstack(pts)
            lo, hi = line.min(0) - BAND, line.max(0) + BAND

            def inside(x, y, line=line):
                if len(line) == 1:
                    return math.hypot(x - line[0][0], y - line[0][1]) < BAND
                p = np.array([x, y])
                d = min(float(np.hypot(*(p - (a + np.clip((p - a) @ (b - a) / max(float((b - a) @ (b - a)), 1e-9), 0, 1) * (b - a)))))
                        for a, b in zip(line[:-1], line[1:]))
                return d < BAND
        else:
            c = pts[0]
            lo, hi = c - EMPIRE_RING[1], c + EMPIRE_RING[1]

            def inside(x, y, c=c):
                return EMPIRE_RING[0] < math.hypot(x - c[0], y - c[1]) < EMPIRE_RING[1]
        n_cl = n_b = 0
        for gx in np.arange(lo[0], hi[0], SEED_STEP):
            for gy in np.arange(lo[1], hi[1], SEED_STEP):
                x = gx + (_h(name, 'x', gx, gy) - 0.5) * SEED_STEP
                y = gy + (_h(name, 'y', gx, gy) - 0.5) * SEED_STEP
                if not inside(x, y):
                    continue
                s = ground_ok(x, y)
                if s is None:
                    continue
                if rule == 'forest':
                    p = P_FOREST * min(1.0, cover(x, y) / 0.6) * (1.0 + min(s, 25.0) / 25.0) * 0.5
                else:
                    if cover(x, y) > 0.35:
                        continue   # the dry hills, not their woods
                    p = P_DRY * min(1.0, max(0.0, s - 4.0) / 14.0)
                if _h(name, 'p', gx, gy) >= p:
                    continue
                n_cl += 1
                k = CLUSTER[0] + int(_h(name, 'n', gx, gy) * (CLUSTER[1] - CLUSTER[0] + 1))
                if bodied and n_b < BOULDERS_MAX and _h(name, 'b', gx, gy) < BOULDER_EVERY:
                    r = bodied[int(_h(name, 'bk', gx, gy) * len(bodied)) % len(bodied)]
                    out['boulders'].append(dict(prefab=r['prefab'], x=x, y=y, yaw=_h(name, 'by', gx, gy) * 2 * math.pi, size=r['size'], area=name))
                    n_b += 1
                for q in range(k):
                    a_, d_ = _h(name, 'a', gx, gy, q) * 2 * math.pi, CLUSTER_R * math.sqrt(_h(name, 'd', gx, gy, q))
                    rx, ry = x + d_ * math.cos(a_), y + d_ * math.sin(a_)
                    if q and ground_ok(rx, ry) is None:
                        continue
                    r = small[int(_h(name, 'k', gx, gy, q) * len(small)) % len(small)]
                    # walk-through rocks stay knee to hip high: the bodied boulders' flora copies at half size, big moss rocks below 1x
                    u_ = _h(name, 's', gx, gy, q)
                    sc = 0.5 + 0.3 * u_ if r.get('body') else (0.6 + 0.4 * u_ if r['size'] > 1.2 else 0.75 + 0.5 * u_)
                    out['rocks'].append(dict(mesh=r['meta_mesh'], x=rx, y=ry, yaw=_h(name, 'yaw', gx, gy, q) * 2 * math.pi,
                                             tilt=((_h(name, 'tx', gx, gy, q) - 0.5) * 0.2, (_h(name, 'ty', gx, gy, q) - 0.5) * 0.2),
                                             scale=sc, sink=0.22 * r['size'] * sc, area=name))
        out['counts'][name] = dict(clusters=n_cl, rocks=sum(1 for r in out['rocks'] if r['area'] == name), boulders=n_b)
    log('rock pilot: ' + ', '.join(f"{k} {v['rocks']} rocks in {v['clusters']} clusters, {v['boulders']} bodied boulders"
                                  for k, v in out['counts'].items()))
    return out


def xml(R, ground, known=None, log=print):
    """Scene xml of the pilot's groups: per CELL m cell one merged, physics-free entity of the rocks' meta-mesh
    components (positions relative to the cell's middle) and the bodied boulders as prefab entities. Nothing while the
    table's prefabs are not in the module (the pack not imported yet: its meta meshes would not exist either)."""
    if not R:
        return ''
    if known is not None and R['boulders'] and not any(b['prefab'] in known for b in R['boulders']):
        log('rock pilot: none of the boulder prefabs is in the module -- the rocks are not imported yet: nothing placed')
        return ''
    cells = {}
    for r in R['rocks']:
        cells.setdefault((int(r['x'] // CELL), int(r['y'] // CELL)), ([], []))[0].append(r)
    unknown = 0
    for b in R['boulders']:
        if known is not None and b['prefab'] not in known:
            unknown += 1
            continue
        cells.setdefault((int(b['x'] // CELL), int(b['y'] // CELL)), ([], []))[1].append(b)
    out = []
    for (ix, iy), (rocks, boulders) in sorted(cells.items()):
        cx, cy = (ix + 0.5) * CELL, (iy + 0.5) * CELL
        kids = []
        if rocks:
            comps = ''.join(
                f'<meta_mesh_component name="{r["mesh"]}" position="{r["x"] - cx:.3f}, {r["y"] - cy:.3f}, {ground(r["x"], r["y"]) - r["sink"]:.3f}" '
                f'rotation="{r["tilt"][0]:.3f}, {r["tilt"][1]:.3f}, {r["yaw"]:.3f}" scale="{r["scale"]:.3f}, {r["scale"]:.3f}, {r["scale"]:.3f}"/>'
                for r in rocks)
            kids.append(f'<game_entity name="cwe_rocks_{ix}_{iy}" mobility="0"><transform position="{cx:.3f}, {cy:.3f}, 0.000" '
                        f'rotation_euler="0.000, 0.000, 0.000"/><components>{comps}</components></game_entity>')
        for b in boulders:
            kids.append(f'<game_entity prefab="{b["prefab"]}" mobility="0"><transform position="{b["x"]:.3f}, {b["y"]:.3f}, '
                        f'{ground(b["x"], b["y"]) - 0.2 * b["size"]:.3f}" rotation_euler="0.000, 0.000, {b["yaw"]:.4f}"/></game_entity>')
        out.append(f'<game_entity name="cwe_rk_{ix}_{iy}" mobility="0"><transform position="0.000, 0.000, 0.000" '
                   f'rotation_euler="0.000, 0.000, 0.000"/><children>{"".join(kids)}</children></game_entity>')
    log(f'rock pilot: {len(R["rocks"])} rocks merged into {sum(1 for _, (r, _) in cells.items() if r)} entities, '
        f'{len(R["boulders"]) - unknown} bodied boulders, in {len(cells)} cells' + (f'; {unknown} boulders of unknown prefabs left out' if unknown else ''))
    return '\n'.join(out)
