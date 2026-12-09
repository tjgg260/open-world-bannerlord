"""The placed flora (R-132 M2): the world's flora regions, StreamPacks/<world>_flora/r_<x>_<y>.fpk (flora_cells.write_region), as the
game draws them in one season. Each region file: "FPK1 <index bytes>" NL, the index (a "#kinds" line naming the tree kinds, then one
line a cell: id, centre x, centre y, key:offset:length,...), then raw-deflated blobs. Keys:
  n          what looks the same all year (rocks, litter): a scene of meta_mesh_components at cell-relative positions under a child
             entity standing at the cell's centre (flora_cells._scene, _comp);
  s0..s3     the season's own (summer, autumn, winter, spring: the engine's order);
  t          tree records (flora_cells.REC, 36 bytes: kind, variation, position, rotation, scale xy, scale z), the kind an index into
             "#kinds"; FloraRegions makes native flora objects of them, the season's mesh per kind and variation.
vc11 holds about 0.9 M of these in a season, so they are kept as arrays (flora.npz in the world's folder), not one dict each, and
join the world's instances as rows made on demand (wi.Rows). src 'flora:<region>', kind 'flora' or 'flora_tree': S1, S2 and W8
leave them to M2's flora rules; the views draw them."""
import json
import os
import re
import sys
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))          # tools/world: flora_cells, tile_flora, ground_stats
REC = np.dtype([('kind', '<u2'), ('var', '<u2'), ('p', '<f4', 3), ('r', '<f4', 3), ('sc', '<f4'), ('sz', '<f4')])
SEASON_KEYS = ('s0', 's1', 's2', 's3')
COMP = re.compile(rb'<meta_mesh_component name="([^"]+)" position="([^"]+)" rotation="([^"]+)" scale="([^"]+)"')
CHILD = re.compile(rb'<game_entity name="cwe_flora_[^"]*" mobility="0"><transform position="([^"]+)"')


def regions(M, scene, overlay=None):
    for base in ([overlay] if overlay else []) + [M]:
        d = os.path.join(base, 'StreamPacks', f'{scene}_flora')
        if os.path.isdir(d):
            files = sorted(f for f in os.listdir(d) if f.endswith('.fpk'))
            if base == overlay and files:
                # (a plan's overlay holding only copies of the build's flora: the module's own, read already -- kit.overlay_copies)
                import kit
                cp = kit.overlay_copies(overlay)
                if all(kit.norm_rel(os.path.join('StreamPacks', f'{scene}_flora', f)) in cp for f in files) and \
                        os.path.isdir(os.path.join(M, 'StreamPacks', f'{scene}_flora')):
                    return os.path.join(M, 'StreamPacks', f'{scene}_flora'), files
            return d, files
    return None, []


def read_region(path):
    """(tree kind names, [(cell id, cx, cy, {key: bytes})])"""
    data = open(path, 'rb').read()
    nl = data.index(b'\n')
    n_idx = int(data[:nl].decode('ascii').split()[1])
    idx = data[nl + 1:nl + 1 + n_idx].decode('utf-8').splitlines()
    base = nl + 1 + n_idx
    kinds, cells = [], []
    for l in idx:
        f = l.split('\t')
        if f[0] == '#kinds':
            kinds = f[1].split(',') if len(f) > 1 and f[1] else []
            continue
        parts = {}
        for p in f[3].split(','):
            if p:
                key, off, ln = p.split(':')
                parts[key] = zlib.decompress(data[base + int(off):base + int(off) + int(ln)], -15)
        cells.append((f[0], float(f[1]), float(f[2]), parts))
    return kinds, cells


def euler_many(e):
    """kit.euler_matrix for (n, 3) radians: R = Rz Rx Ry, (n, 3, 3)."""
    cx, sx = np.cos(e[:, 0]), np.sin(e[:, 0]); cy, sy = np.cos(e[:, 1]), np.sin(e[:, 1]); cz, sz = np.cos(e[:, 2]), np.sin(e[:, 2])
    R = np.empty((len(e), 3, 3))
    R[:, 0, 0] = cz * cy - sz * sx * sy; R[:, 0, 1] = -sz * cx; R[:, 0, 2] = cz * sy + sz * sx * cy
    R[:, 1, 0] = sz * cy + cz * sx * sy; R[:, 1, 1] = cz * cx; R[:, 1, 2] = sz * sy - cz * sx * cy
    R[:, 2, 0] = -cx * sy;               R[:, 2, 1] = sx;      R[:, 2, 2] = cx * cy
    return R


# The engine places a meta_mesh_component by its position only: its rotation and scale attributes are not applied (native scenes
# never write them; referee run 20261128_191715: 19,935 of the 20,132 flora pieces the game held stand unturned at scale 1, every one
# at the inspector's position to 1 mm). So the inspector draws the cells' components as the game does. The builder writes a turn and a
# size for each piece that no player sees (look_qa DEFECTS: flora pieces all face one way at one size).
COMP_ROT_SCALE = False


def comp_frames(pos, rot, scl):
    """A cell scene's component frames as the engine draws them (COMP_ROT_SCALE)."""
    if COMP_ROT_SCALE:
        return frames(pos, rot, scl)
    return frames(pos, np.zeros_like(rot), np.ones_like(scl))


def frames(pos, rot, scl):
    """(n, 3, 4) frames from positions, Euler radians and per-axis scales."""
    F = np.empty((len(pos), 3, 4))
    F[:, :, :3] = euler_many(rot) * scl[:, None, :]
    F[:, :, 3] = pos
    return F


def plan_hedges(M, scene, overlay):
    """A plan's own lane-hedge folder (build_native_scene.hedge_dir plan=True: region files and positions.npy), or None."""
    if not overlay:
        return None
    d = os.path.join(overlay, 'StreamPacks', f'{scene}_flora_plan')
    return d if os.path.isfile(os.path.join(d, 'positions.npy')) else None


def build_hedges(M, scene):
    """The last build's lane-hedge positions (scene metres) among its flora regions (hedge_dir), or None."""
    p = os.path.join(M, 'StreamPacks', f'{scene}_flora_hedges', 'positions.npy')
    return np.load(p).astype(np.float64) if os.path.isfile(p) else None


HEDGE_MATCH = 0.01      # m: a region's piece is one of the build's hedges within one to two cells of this on every axis (components keep 2 decimals)


def near_any(P, Q, tol=HEDGE_MATCH):
    """For each point of P (n, 3): whether a point of Q lies within about tol (one to two cells of a tol grid) on every axis."""
    if not len(P) or not len(Q):
        return np.zeros(len(P), bool)
    keys = set()
    q = np.floor(np.asarray(Q) / tol).astype(np.int64)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                keys.update(map(tuple, (q + (dx, dy, dz)).tolist()))
    p = np.floor(np.asarray(P) / tol).astype(np.int64)
    return np.fromiter((tuple(r) in keys for r in p.tolist()), bool, len(p))


FOOT_MARGIN = 1.0       # m: build_native_scene --flora-footprint-margin's default (vc13 runs 1)


def scene_origin(M, scene):
    """The window's corner in map metres (terrain_fine meta 'origin'), or (0, 0)."""
    p = os.path.join(M, f'terrain_fine_{scene}', 'meta.txt')
    if os.path.exists(p):
        for l in open(p, encoding='utf-8'):
            if l.startswith('origin '):
                x, y = l.split()[1:3]
                return float(x), float(y)
    return 0.0, 0.0


def in_footprints(P, path, origin=(0.0, 0.0), margin=FOOT_MARGIN):
    """For each scene point of P (n, 2+): whether it lies inside a footprint row (settlement, map x, y, half_length along yaw,
    half_width, yaw_deg: land_growth_build.flora_footprints) grown by margin -- flora_cells.FootprintClear's test."""
    P = np.asarray(P, np.float64)
    out = np.zeros(len(P), bool)
    if not len(P):
        return out
    cell = 32.0
    key = {}
    for i, c in enumerate(map(tuple, np.floor(P[:, :2] / cell).astype(np.int64).tolist())):
        key.setdefault(c, []).append(i)
    for line in open(path, encoding='utf-8'):
        if not line.strip() or line.startswith('#'):
            continue
        f = line.rstrip(chr(10)).split(chr(9))
        x, y, hl, hw, yaw = (float(v) for v in f[1:6])
        x, y, hl, hw = x - origin[0], y - origin[1], hl + margin, hw + margin
        co, si = np.cos(np.radians(yaw)), np.sin(np.radians(yaw))
        r = float(np.hypot(hl, hw))
        idx = [i for cx in range(int((x - r) // cell), int((x + r) // cell) + 1)
               for cy in range(int((y - r) // cell), int((y + r) // cell) + 1) for i in key.get((cx, cy), ())]
        if not idx:
            continue
        idx = np.array(idx)
        dx, dy = P[idx, 0] - x, P[idx, 1] - y
        u, v = dx * co + dy * si, -dx * si + dy * co
        out[idx[(np.abs(u) <= hl) & (np.abs(v) <= hw)]] = True
    return out


def plan_footprints(M, scene, overlay, d):
    """D137 A (things-todo-wild 11-30): a plan stopped before flora keeps the last build's trees (its regions are the module's, or
    copies), while the build clears every tree in the plan's lg_flora_footprints (--flora-footprints). The plan's footprint table
    when the plan wrote one and its flora is not its own, else None."""
    if not overlay or d is None:
        return None
    p = os.path.join(overlay, f'lg_flora_footprints_{scene}.tsv')
    if not os.path.exists(p):
        return None
    own = os.path.normcase(os.path.abspath(d)).startswith(os.path.normcase(os.path.abspath(overlay)))
    if own:
        import kit
        cp = kit.overlay_copies(overlay)
        own = not all(kit.norm_rel(os.path.join('StreamPacks', f'{scene}_flora', f)) in cp
                      for f in os.listdir(d) if f.endswith('.fpk'))
    return None if own else p


def resolve(M, scene, overlay=None, season=0, log=print):
    """The season's placed flora as arrays: dict(meta [names], shape (n) index into meta, M (n, 3, 4), tree (n) bool, region (n),
    cell (n), part (n), j (n), regions [names], cells [ids], kinds [tree kinds unresolved], stats)."""
    import flora_cells
    d, files = regions(M, scene, overlay)
    out = dict(meta=[], shape=[], M=[], tree=[], region=[], cell=[], part=[], j=[], regions=[], cells=[], unresolved={})
    if d is None and not plan_hedges(M, scene, overlay):
        return out
    res = flora_cells.Resolver(os.path.dirname(M))
    keep = ('n', SEASON_KEYS[season])
    mid = {}

    def meta_id(n):
        if n not in mid:
            mid[n] = len(out['meta']); out['meta'].append(n)
        return mid[n]
    plan_d = plan_hedges(M, scene, overlay)
    todo = [(d, fn, fn[:-4]) for fn in files]
    if plan_d:
        # R-132: a plan's lane hedges (the builder's plan stop, hedge_dir plan=True) stand in for the build's own
        todo += [(plan_d, fn, 'plan_hedges/' + fn[:-4]) for fn in sorted(os.listdir(plan_d)) if fn.endswith('.fpk')]
    for ri, (d_, fn, rname) in enumerate(todo):
        out['regions'].append(rname)
        kinds, cells = read_region(os.path.join(d_, fn))
        kix = [res.kind(k) for k in kinds]
        for cid, cx, cy, parts in cells:
            ci = len(out['cells']); out['cells'].append(cid)
            for pi, key in enumerate(keep):
                b = parts.get(key)
                if not b:
                    continue
                # each child entity's components follow its transform: walk them in order
                spans = [(m.start(), np.array([float(v) for v in m.group(1).split(b',')])) for m in CHILD.finditer(b)]
                comps = list(COMP.finditer(b))
                if not comps:
                    continue
                starts = np.array([s for s, _ in spans]) if spans else np.zeros(1)
                offs = [spans[max(0, int(np.searchsorted(starts, c.start(), 'right')) - 1)][1] if spans else np.zeros(3) for c in comps]
                pos = np.array([[float(v) for v in c.group(2).split(b',')] for c in comps]) + np.array(offs)
                rot = np.array([[float(v) for v in c.group(3).split(b',')] for c in comps])
                scl = np.array([[float(v) for v in c.group(4).split(b',')] for c in comps])
                out['M'].append(comp_frames(pos, rot, scl))
                out['shape'] += [meta_id(c.group(1).decode()) for c in comps]
                n = len(comps)
                out['tree'] += [False] * n; out['region'] += [ri] * n; out['cell'] += [ci] * n; out['part'] += [pi] * n
                out['j'] += list(range(n))
            b = parts.get('t')
            if b:
                a = np.frombuffer(b, REC)
                ms = [res.meshes(kix[int(r['kind'])], int(r['var']))[season] for r in a]
                ok = np.array([m is not None for m in ms])
                for r, m in zip(a, ms):
                    if m is None:
                        k = kinds[int(r['kind'])]
                        out['unresolved'][k] = out['unresolved'].get(k, 0) + 1
                a = a[ok]
                if len(a):
                    out['M'].append(frames(a['p'].astype(np.float64), a['r'].astype(np.float64),
                                           np.stack([a['sc'], a['sc'], a['sz']], -1).astype(np.float64)))
                    out['shape'] += [meta_id(m) for m in ms if m is not None]
                    n = len(a)
                    out['tree'] += [True] * n; out['region'] += [ri] * n; out['cell'] += [ci] * n; out['part'] += [2] * n
                    out['j'] += list(np.nonzero(ok)[0])
    out['M'] = np.concatenate(out['M']) if out['M'] else np.zeros((0, 3, 4))
    for k in ('shape', 'region', 'cell', 'part', 'j'):
        out[k] = np.asarray(out[k], np.int32)
    out['tree'] = np.asarray(out['tree'], bool)
    hedges_out = 0
    if plan_d:
        built = build_hedges(M, scene)
        if built is not None and len(built):
            base_n = int(np.searchsorted(out['region'], len(files)))      # (the plan's hedge regions come after the build's)
            gone = np.zeros(len(out['shape']), bool)
            gone[:base_n] = near_any(out['M'][:base_n, :, 3], built)
            hedges_out = int(gone.sum())
            for k in ('M', 'shape', 'region', 'cell', 'part', 'j', 'tree'):
                out[k] = out[k][~gone]
    feet_out = 0
    fp = plan_footprints(M, scene, overlay, d)
    if fp is not None and out['tree'].any():
        gone = np.zeros(len(out['shape']), bool)
        ti = np.nonzero(out['tree'])[0]
        gone[ti] = in_footprints(out['M'][ti, :, 3], fp, scene_origin(M, scene))
        feet_out = int(gone.sum())
        for k in ('M', 'shape', 'region', 'cell', 'part', 'j', 'tree'):
            out[k] = out[k][~gone]
    out['stats'] = dict(regions=len(todo), cells=len(out['cells']), instances=len(out['shape']), trees=int(out['tree'].sum()),
                        trees_unresolved=sum(out['unresolved'].values()), meshes=len(out['meta']), season=SEASON_KEYS[season])
    if plan_d:
        out['stats'].update(plan_hedge_regions=len(todo) - len(files), plan_hedges=int((out['region'] >= len(files)).sum()),
                            build_hedges_out=hedges_out)
    if fp is not None:
        out['stats'].update(plan_footprint_trees_out=feet_out)
    if log:
        log(f"flora: {out['stats']}")
    return out


def save(F, d):
    np.savez_compressed(os.path.join(d, 'flora.npz'), shape=F['shape'], M=F['M'].reshape(-1, 12).astype(np.float32), tree=F['tree'],
                        region=F['region'], cell=F['cell'], part=F['part'], j=F['j'])
    json.dump(dict(meta=F['meta'], regions=F['regions'], cells=F['cells'], unresolved=F['unresolved'], stats=F.get('stats', {})),
              open(os.path.join(d, 'flora.json'), 'w', encoding='utf-8'))
