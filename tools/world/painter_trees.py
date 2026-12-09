"""R-137 Route A (--painter-trees-cells): the painter's tree layers (ng_trees_conifer / _broadleaf / _dry) as cell trees, so every
tree of every wood can be felled (the user, 2026-11-29: "I think let's make it so that we can chop all trees").

The engine places a layer's trees from the layer's own weight image (TERRAIN_PER_PLACE 15, 0x3E6950): where the raw weight is above
1 - weight_offset (0.5 for every built layer; ground_stats.layer_threshold), at full density, PLACE_C x density^2 a km^2 for each
mesh entry, each entry on its own (its own seed). This scatters the same: per node, per tree layer, per mesh entry, one candidate in
each jittered square of side sqrt(1e6 / (PLACE_C d^2)) m, kept where the bilinear weight passes the threshold. So the expected count
of each kind on each node is the engine's, and the woods' outline is the painted one (roads, fields, water and settlements already
cleared by the painter).

It reads what the engine reads: the written terrain.bin weights and the side masks (ground_stats.read_world / world_node), and the
layers' meshes from the scene xml. So it runs on a freshly written world inside the build (before the flora cells), and offline on
any built world (`report`), which is how its counts, memory and frame projection are measured without a build.

Seeded by the node's map position (not the scene's name), the layer and the kind: a rebuild of the same ground gives the same trees,
and a window build of another size gives the same trees on the same nodes.
"""
import argparse
import collections
import math
import os
import re
import sys
import time
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

PLACE_C = 150.0          # native_ground.PLACE_C: instances a km^2 per density^2 (S5's engine count, 11-03)
TREE_LAYER = re.compile(r'^ng_trees_')
NEAR_PREFIX = 'cwe_near_'   # native_ground.NEAR_TREE_PREFIX
SEASONS = ('summer', 'fall', 'winter', 'spring')
# What one record costs (FloraTrees.cs): 36 B on disk (flora_cells.REC, before deflate); live, a 40-byte engine item in our manager
# plus the C# copy kept for rewrites: a byte[40] (24 B header) + its List slot (8 B), and the cell row's share.
DISK_B, ENGINE_B, CSHARP_B = 36, 40, 72
REWRITE_US = 0.27        # BattleSettings.FloraTreesOutM's note: a re-chunk ~0.27 us a resident tree of a touched kind


def _mesh_entries(block):
    """A season block's <mesh> entries: dict(name, density, smin (x, y, z), smax, colony_r, colony_t, seed)."""
    out = []
    for t in re.findall(r'<mesh [^>]*/>', block):
        a = dict(re.findall(r'(\w+)="([^"]*)"', t))
        vec = lambda k, d: tuple(float(v) for v in a.get(k, d).split(','))
        out.append(dict(name=a['name'], density=float(a.get('density', 0)), smin=vec('size_min', '1,1,1'), smax=vec('size_max', '1,1,1'),
                        colony_r=float(a.get('colony_radius', 0)), colony_t=float(a.get('colony_threshold', 0)),
                        seed=int(a.get('seed_index', 0))))
    return out


def _season(xml, s):
    b = re.search(r'<%s\b[^>]*>(.*?)</%s>' % (s, s), xml, re.S)
    return b.group(1) if b else ''


def tree_layers(xs, fk, keep=None):
    """[(slot, layer name, [entry], threshold)] of the scene's tree layers: each entry a tree-flagged mesh of the summer block
    (a built tree layer carries the same meshes in every season; checked), its 'd' the density x dm x keep[kind] (KEEP_TSV).
    Only tree-flagged kinds (flora_kinds' 'tree', the kinds FloraTrees draws)."""
    import ground_layers as gl
    import ground_stats as gs
    keep = load_keep() if keep is None else keep
    out = []
    for k, L in enumerate(gl._layer_blocks(xs)):
        m = re.search(r'name="([^"]+)"', L['xml'])
        name = m.group(1) if m else ''
        if not TREE_LAYER.match(name):
            continue
        per = {s: [(e['name'], e['density']) for e in _mesh_entries(_season(L['xml'], s))] for s in SEASONS}
        if any(per[s] != per['summer'] for s in SEASONS):
            raise ValueError(f'painter trees: {name} has other meshes in another season ({per})')
        if any(n.startswith(NEAR_PREFIX) for n, _ in per['summer']):
            # its layers at density x far_factor, the rest in near clones FloraStream places: the scatter would be thinned
            raise ValueError(f'painter trees: {name} carries {NEAR_PREFIX} clones (a far-budget world): not supported')
        ms = []
        for e in _mesh_entries(_season(L['xml'], 'summer')):
            if fk.get(e['name'], {}).get('tree') and e['density'] > 0:
                e['d'] = e['density'] * fk[e['name']]['dm'] * keep.get(e['name'], 1.0)
                ms.append(e)
        out.append((k, name, ms, gs.layer_threshold(L['xml'])))
    return out


# The engine places fewer of a layer's sparser kinds than PLACE_C x d^2 (a load-time cull, not traced: 0x3EF1E8, named in
# NATIVE_GROUND_DESIGN as the proximity pass, lies inside the mesh attribute parser 0x3EEE00). Calibrated per kind from the
# engine's own 'Placed tree count' lines for a built world against this scatter at keep 1 (`calibrate`). The factor scales
# the candidate density, so each kind's count matches the engine's.
KEEP_TSV = os.path.join(HERE, 'painter_trees_keep.tsv')


def load_keep(path=KEEP_TSV):
    out = {}
    if os.path.exists(path):
        for l in open(path, encoding='utf-8'):
            f = l.rstrip('\n').split('\t')
            if len(f) >= 2 and not l.startswith('#') and f[0] != 'kind':
                out[f[0]] = float(f[1])
    return out


def _lattice(ix, iy, seed):
    h = (ix.astype(np.int64) * 73856093) ^ (iy.astype(np.int64) * 19349663) ^ np.int64((seed * 83492791) & 0x7FFFFFFF)
    h = (h ^ (h >> 13)) * 1274126177
    return ((h ^ (h >> 16)) & 0xFFFFFF).astype(np.float64) / float(0xFFFFFF)


def colony(mx, my, radius, seed):
    """0-1 smooth noise on a lattice of the colony radius, in map metres (continuous over nodes and windows)."""
    fx, fy = mx / radius, my / radius
    x0, y0 = np.floor(fx), np.floor(fy)
    tx, ty = fx - x0, fy - y0
    tx, ty = tx * tx * (3 - 2 * tx), ty * ty * (3 - 2 * ty)
    v = lambda dx, dy: _lattice(x0 + dx, y0 + dy, seed)
    return (v(0, 0) * (1 - tx) + v(1, 0) * tx) * (1 - ty) + (v(0, 1) * (1 - tx) + v(1, 1) * tx) * ty


def _bilinear(A, fx, fy):
    ny, nx = A.shape
    fx = np.clip(fx, 0, nx - 1.000001)
    fy = np.clip(fy, 0, ny - 1.000001)
    x0, y0 = fx.astype(np.int64), fy.astype(np.int64)
    tx, ty = fx - x0, fy - y0
    return ((A[y0, x0] * (1 - tx) + A[y0, x0 + 1] * tx) * (1 - ty) + (A[y0 + 1, x0] * (1 - tx) + A[y0 + 1, x0 + 1] * tx) * ty)


def seed_of(mx, my, layer, kind):
    return zlib.crc32(f'{mx:.0f}|{my:.0f}|{layer}|{kind}'.encode('ascii'))


def node_scatter(W, h, node_size, ox, oy, layer, kinds, thr, nvar, map_xy):
    """One node's trees of one layer. W, h: [res, res] raw weight (0-1) and ground height, row = y; (ox, oy) the node's corner in
    scene metres; map_xy its corner in map metres (the seed). Returns a dict of arrays: kind (index into kinds), var, x, y, z,
    yaw, sc."""
    res = W.shape[0]
    step = node_size / (res - 1)
    cols = collections.defaultdict(list)
    if not (W > thr).any():
        return None
    for ki, e in enumerate(kinds):
        kind, d = e['name'], e['d']
        if d <= 0:
            continue
        per_km2 = PLACE_C * d * d
        cell = math.sqrt(1e6 / per_km2)
        rng = np.random.default_rng(seed_of(map_xy[0], map_xy[1], layer, kind))
        g = np.arange(0.0, node_size, cell)
        gx, gy = np.meshgrid(g, g)
        sx = gx.ravel() + rng.random(gx.size) * cell
        sy = gy.ravel() + rng.random(gx.size) * cell
        yaw = rng.random(gx.size) * 2 * math.pi
        t = rng.random(gx.size)                              # the layer's own size range (size_min / size_max)
        sc = e['smin'][0] + (e['smax'][0] - e['smin'][0]) * t
        sz = e['smin'][2] + (e['smax'][2] - e['smin'][2]) * t
        var = rng.integers(0, max(1, nvar.get(kind, 1)), gx.size)
        inside = (sx < node_size) & (sy < node_size)
        w = _bilinear(W, sx / step, sy / step)
        keep = inside & (w > thr)
        if e['colony_r'] > 0 and e['colony_t'] > 0:
            # colonies: the kind grows in patches of its colony radius, where the noise passes the threshold
            keep &= colony(sx + map_xy[0], sy + map_xy[1], e['colony_r'], e['seed']) > e['colony_t']
        if not keep.any():
            continue
        sx, sy = sx[keep], sy[keep]
        cols['kind'].append(np.full(len(sx), ki, np.int32))
        cols['var'].append(var[keep].astype(np.int32))
        cols['x'].append(sx + ox)
        cols['y'].append(sy + oy)
        cols['z'].append(_bilinear(h, sx / step, sy / step))
        cols['yaw'].append(yaw[keep])
        cols['sc'].append(sc[keep])
        cols['sz'].append(sz[keep])
    if not cols:
        return None
    return {k: np.concatenate(v) for k, v in cols.items()}


def open_world(modules, xs, terrain_bin, side_path, cx0, cy0):
    """What ground_stats.world_node needs, from explicit files: the builder's xml string and its staged terrain.bin and side
    masks (before the scene is swapped in and native_scene_map written), or a built world's (read_world_files)."""
    import build_native_scene as bns
    import ground_layers as gl
    import terrain_bin as tb
    t = re.search(r'<terrain [^>]*>', xs).group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    nx, ny, node_size = int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))
    d = tb.read(terrain_bin, nx * ny)
    order = bns.node_order(d, nx, ny)
    index = (lambda x, y: y * nx + x) if order[1] == 'row-major' else (lambda x, y: x * ny + y)
    side = gl.read_flora_side(side_path) if side_path and os.path.exists(side_path) else None
    return dict(modules=modules, xs=xs, nx=nx, ny=ny, node_size=node_size, hmin=float(g('min_height')), hmax=float(g('max_height')),
                d=d, index=index, transposed=order[2], side=side, cx0=cx0, cy0=cy0)


def read_world_files(M, scene):
    sd = os.path.join(M, 'SceneObj', scene)
    xs = open(os.path.join(sd, 'scene.xscene'), encoding='utf-8').read()
    smap = dict(l.strip().split('=', 1) for l in open(os.path.join(M, f'native_scene_map_{scene}.txt')) if '=' in l)
    return open_world(os.path.dirname(os.path.abspath(M)), xs, os.path.join(sd, 'terrain.bin'),
                      os.path.join(M, f'terrain_flora_masks_{scene}.bin'), float(smap.get('cx0', 0)), float(smap.get('cy0', 0)))


def world_scatter(M, scene, log=print, nodes=None, keep=None, world=None):
    """Every painter tree of a world as arrays (the columns of node_scatter plus 'layer', 'node'), the kind names, the layer
    names and the world. world: open_world's (the builder's staged files); else the built world M / scene."""
    import ground_stats as gs
    import tile_flora
    w = world or read_world_files(M, scene)
    fk = gs.flora_kinds(w['modules'])
    nvar = tile_flora._variations(w['modules'])
    tl = tree_layers(w['xs'], fk, keep)
    names = []
    for _, _, ms, _ in tl:
        for e in ms:
            if e['name'] not in names:
                names.append(e['name'])
    cols = collections.defaultdict(list)
    t0 = time.perf_counter()
    ns = w['node_size']
    for y in range(w['ny']):
        for x in range(w['nx']):
            if nodes is not None and (x, y) not in nodes:
                continue
            h, A = gs.world_node(w, x, y)
            for li, (slot, lname, ms, thr) in enumerate(tl):
                r = node_scatter(A[slot], h, ns, x * ns, y * ns, lname, ms, thr, nvar, (w['cx0'] + x * ns, w['cy0'] + y * ns))
                if r is None:
                    continue
                remap = np.array([names.index(e['name']) for e in ms], np.int32)
                r['kind'] = remap[r['kind']]
                r['layer'] = np.full(len(r['x']), li, np.int32)
                r['node'] = np.full(len(r['x']), y * w['nx'] + x, np.int32)
                for k, v in r.items():
                    cols[k].append(v)
    out = {k: np.concatenate(v) for k, v in cols.items()} if cols else {}
    log(f'painter trees: {len(out.get("x", ()))} trees from {len(tl)} layers on {w["nx"]}x{w["ny"]} nodes in {time.perf_counter() - t0:.1f} s')
    return out, names, [t[1] for t in tl], w


def to_instances(a, names):
    """The arrays as tile_flora instances [(name, variation, 20 floats)] in scene metres, upright (flora_cells.Spool.encode)."""
    out = []
    c, s = np.cos(a['yaw']) * a['sc'], np.sin(a['yaw']) * a['sc']
    for i in range(len(a['x'])):
        sc = float(a['sz'][i])
        out.append((names[a['kind'][i]], int(a['var'][i]),
                    (float(c[i]), float(s[i]), 0.0, 0.0, -float(s[i]), float(c[i]), 0.0, 0.0, 0.0, 0.0, sc, 0.0,
                     float(a['x'][i]), float(a['y'][i]), float(a['z'][i]), 1.0, 1.0, 1.0, 1.0, 1.0)))
    return out


def strip_tree_meshes(xs, fk):
    """The scene xml with the tree layers' tree-flagged meshes taken out (every season), the layers' ground kept: the engine
    scatters none of them. Other meshes (none on vc11's three) stay, renumbered. Returns (xs, meshes removed)."""
    import ground_layers as gl
    gone = [0]
    pieces, last = [], 0
    for L in gl._layer_blocks(xs):
        m = re.search(r'name="([^"]+)"', L['xml'])
        if not m or not TREE_LAYER.match(m.group(1)):
            continue
        i = xs.index(L['xml'], last)

        def is_tree(t):
            n = re.search(r'name="([^"]+)"', t).group(1)
            # (a world thinned for its far budget carries cwe_near_<kind> clones, native_ground.add_near_trees: out too)
            return bool(fk.get(n[len(NEAR_PREFIX):] if n.startswith(NEAR_PREFIX) else n, {}).get('tree'))

        def meshes(mm):
            kept = [t for t in re.findall(r'<mesh [^>]*/>', mm.group(1)) if not is_tree(t)]
            gone[0] += len(re.findall(r'<mesh [^>]*/>', mm.group(1))) - len(kept)
            kept = [re.sub(r'index="\d+"', f'index="{j}"', t, count=1) for j, t in enumerate(kept)]
            return '<meshes>' + ''.join(kept) + '</meshes>'
        new = re.sub(r'<meshes>(.*?)</meshes>', meshes, L['xml'], flags=re.S)
        pieces.append(xs[last:i])
        pieces.append(new)
        last = i + len(L['xml'])
    pieces.append(xs[last:])
    return ''.join(pieces), gone[0]


# ---- offline report --------------------------------------------------------------------------------------------------------

def cell_trees(M, scene):
    """The world's cell 't' records today: arrays x, y, kind name (flora_cells' region files)."""
    d = os.path.join(M, 'StreamPacks', f'{scene}_flora')
    REC = np.dtype([('kind', '<u2'), ('var', '<u2'), ('p', '<f4', 3), ('r', '<f4', 3), ('sc', '<f4'), ('sz', '<f4')])
    xs_, ys_, ks_, cells = [], [], [], 0
    if not os.path.isdir(d):
        return np.zeros(0), np.zeros(0), [], 0
    for f in sorted(os.listdir(d)):
        if not f.endswith('.fpk'):
            continue
        data = open(os.path.join(d, f), 'rb').read()
        nl = data.index(b'\n')
        n_idx = int(data[:nl].decode('ascii').split()[1])
        idx = data[nl + 1:nl + 1 + n_idx].decode('utf-8').splitlines()
        base = nl + 1 + n_idx
        kinds = []
        for l in idx:
            p = l.split('\t')
            if p[0] == '#kinds':
                kinds = p[1].split(',') if len(p) > 1 else []
                continue
            for part in p[3].split(','):
                if part.startswith('t:'):
                    _, off, ln = part.split(':')
                    a = np.frombuffer(zlib.decompress(data[base + int(off):base + int(off) + int(ln)], -15), REC)
                    xs_.append(a['p'][:, 0])
                    ys_.append(a['p'][:, 1])
                    ks_ += [kinds[k] for k in a['kind']]
                    cells += 1
    if not xs_:
        return np.zeros(0), np.zeros(0), [], 0
    return np.concatenate(xs_), np.concatenate(ys_), ks_, cells


def nn_spacing(x, y, sample=4000, seed=1):
    """Median nearest-neighbour distance (m) over a sample of points (a 32 m bucket grid)."""
    if len(x) < 2:
        return float('nan')
    rng = np.random.default_rng(seed)
    pick = rng.choice(len(x), min(sample, len(x)), replace=False)
    B = 32.0
    bx, by = np.floor(x / B).astype(np.int64), np.floor(y / B).astype(np.int64)
    grid = collections.defaultdict(list)
    for i, k in enumerate(zip(bx.tolist(), by.tolist())):
        grid[k].append(i)
    out = []
    for i in pick:
        best = 1e9
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for j in grid.get((bx[i] + dx, by[i] + dy), ()):
                    if j != i:
                        d = (x[i] - x[j]) ** 2 + (y[i] - y[j]) ** 2
                        if d < best:
                            best = d
        if best < 1e9:
            out.append(math.sqrt(best))
    return float(np.median(out)) if out else float('nan')


def report(M, scene, spots, reach, block, out_tsv=None, log=print):
    t0 = time.perf_counter()
    a, names, lnames, w = world_scatter(M, scene, log=log)
    t_scatter = time.perf_counter() - t0
    n = len(a.get('x', ()))
    t1 = time.perf_counter()
    inst = to_instances({k: v[:20000] for k, v in a.items()}, names) if n else []
    t_inst = (time.perf_counter() - t1) * n / max(1, len(inst))
    import ground_stats as gs
    fk = gs.flora_kinds(w['modules'])
    ns = w['node_size']
    lines = [f'# painter trees on {scene}: {n} trees ({n / 1e3:.0f}k), {len(names)} kinds, scatter {t_scatter:.1f} s, '
             f'to instances ~{t_inst:.1f} s (projected from 20k)']
    by_kind = collections.Counter(names[k] for k in a['kind']) if n else {}
    lines.append('kind\tcount\tshare_pct\tbb_m')
    for k_, c in by_kind.most_common():
        lines.append(f'{k_}\t{c}\t{100 * c / n:.1f}\t{fk[k_]["bb"]:.1f}')
    # per node: stems a hectare of tree-layer ground (weight over the threshold)
    lines.append('node\ttrees\twood_ha\tstems_per_ha\tkinds_top3')
    wood_ha = {}
    for y in range(w['ny']):
        for x in range(w['nx']):
            _, A = gs.world_node(w, x, y)
            res = A.shape[1]
            px_ha = (ns / (res - 1)) ** 2 / 1e4
            area = 0.0
            for slot, _, _, thr in tree_layers(w['xs'], fk):
                area += float((A[slot] > thr).sum()) * px_ha
            wood_ha[(x, y)] = area
    for y in range(w['ny']):
        for x in range(w['nx']):
            m = a['node'] == y * w['nx'] + x if n else np.zeros(0, bool)
            c = int(m.sum())
            top = collections.Counter(names[k] for k in a['kind'][m]).most_common(3) if c else []
            ha = wood_ha[(x, y)]
            lines.append(f'{x},{y}\t{c}\t{ha:.0f}\t{c / ha if ha else 0:.0f}\t' + ','.join(f'{k_}:{v}' for k_, v in top))
    cx, cy, ck, ccells = cell_trees(M, scene)
    lines.append(f'# cell trees today: {len(cx)} records in {ccells} cells (scene metres)')
    # spacing within a kind and over all
    lines.append(f'# nearest-neighbour spacing, median m: all painter trees {nn_spacing(a["x"], a["y"]):.2f}; '
                 f'cell trees today {nn_spacing(cx, cy):.2f}')
    for k_, _ in list(by_kind.most_common())[:4]:
        m = a['kind'] == names.index(k_)
        lines.append(f'#   {k_}: {nn_spacing(a["x"][m], a["y"][m]):.2f}')
    # within reach of each spot: counts, memory, managers, rewrite projection
    lines.append(f'spot\tx\ty\treach_m\tpainter_in\tcell_in_today\tlive_MB\tbiggest_kind_in\trewrite_whole_ms\t'
                 f'rewrite_by_{block:.0f}m_block_ms')
    for name, sx, sy in spots:
        for r in reach:
            m = (a['x'] - sx) ** 2 + (a['y'] - sy) ** 2 <= r * r
            mc = (cx - sx) ** 2 + (cy - sy) ** 2 <= r * r
            k_in = collections.Counter(a['kind'][m].tolist())
            big = max(k_in.values()) if k_in else 0
            # a cell change re-chunks each touched kind's manager whole: worst one kind's residents (+ today's cell trees of it)
            bk = collections.Counter(zip(a['kind'][m].tolist(), np.floor(a['x'][m] / block).astype(int).tolist(),
                                         np.floor(a['y'][m] / block).astype(int).tolist()))
            big_b = max(bk.values()) if bk else 0
            live = (int(m.sum()) + int(mc.sum())) * (ENGINE_B + CSHARP_B) / 1e6
            lines.append(f'{name}\t{sx:.0f}\t{sy:.0f}\t{r:.0f}\t{int(m.sum())}\t{int(mc.sum())}\t{live:.1f}\t{big}\t'
                         f'{big * REWRITE_US / 1e3:.2f}\t{big_b * REWRITE_US / 1e3:.2f}')
    lines.append(f'# disk: {n * DISK_B / 1e6:.1f} MB of records before deflate; all held live: '
                 f'{(n + len(cx)) * (ENGINE_B + CSHARP_B) / 1e6:.0f} MB')
    text = '\n'.join(lines)
    log(text)
    if out_tsv:
        open(out_tsv, 'w', encoding='utf-8', newline='\n').write(text + '\n')
    return a, names


def engine_counts(rgl_log):
    """{kind: placed} from an rgl_log's 'Placed tree count, N, kind' lines (a kind in two layers: summed)."""
    out = collections.Counter()
    for l in open(rgl_log, encoding='utf-8', errors='replace'):
        m = re.search(r'Placed tree count, (\d+), (\S+)', l)
        if m:
            out[m.group(2)] += int(m.group(1))
    return out


def calibrate(M, scene, rgl_log, run_id, out=KEEP_TSV, log=print):
    """KEEP_TSV from the engine's placed counts of the same built world: keep = sqrt(engine / scatter at keep 1) (count goes
    with density squared). Kinds the engine also places outside the tree layers are not in a tree layer and are left out."""
    a, names, _, _ = world_scatter(M, scene, log=log, keep={})
    ours = collections.Counter(names[k] for k in a['kind'])
    eng = engine_counts(rgl_log)
    rows = [f'# painter_trees keep factors (density), from {scene}: the engine\'s Placed tree count (run {run_id}, '
            f'{os.path.basename(rgl_log)}) over the scatter at keep 1. Regenerate: python -I painter_trees.py calibrate ...',
            'kind\tkeep\tengine\tscatter_keep1']
    for k in names:
        if eng.get(k):
            rows.append(f'{k}\t{math.sqrt(eng[k] / ours[k]):.4f}\t{eng[k]}\t{ours[k]}')
        else:
            rows.append(f'# {k}: not in the log, keep 1 ({ours[k]} scattered)')
    open(out, 'w', encoding='utf-8', newline='\n').write('\n'.join(rows) + '\n')
    log('\n'.join(rows))


def check(M, scene, rgl_log, log=print):
    """Per kind: the calibrated scatter against the engine's count (the 'same woods' count gate: within 5 % a kind)."""
    a, names, _, _ = world_scatter(M, scene, log=log)
    ours = collections.Counter(names[k] for k in a['kind'])
    eng = engine_counts(rgl_log)
    bad, te, to = 0, 0, 0
    for k in names:
        e, o = eng.get(k, 0), ours[k]
        te, to = te + e, to + o
        off = (o - e) / e * 100 if e else float('nan')
        bad += not (e and abs(off) <= 5.0)
        log(f'{k}\tengine {e}\tours {o}\t{off:+.1f} %')
    log(f'total: engine {te}, ours {to} ({(to - te) / te * 100:+.2f} %); kinds off by over 5 %: {bad}')
    return bad


def main():
    if len(sys.argv) > 1 and sys.argv[1] in ('calibrate', 'check'):
        p = argparse.ArgumentParser()
        p.add_argument('cmd')
        p.add_argument('module')
        p.add_argument('scene')
        p.add_argument('rgl_log')
        p.add_argument('--run', default='?')
        a = p.parse_args()
        if a.cmd == 'calibrate':
            calibrate(a.module, a.scene, a.rgl_log, a.run)
        else:
            sys.exit(1 if check(a.module, a.scene, a.rgl_log) else 0)
        return
    p = argparse.ArgumentParser(description='R-137 Route A: the painter trees of a built world as cell trees, counted offline')
    p.add_argument('module')
    p.add_argument('scene')
    p.add_argument('--spot', action='append', default=[], help='name,x,y in scene metres (repeatable)')
    p.add_argument('--reach', default='958,2000,5000', help='m, comma list')
    p.add_argument('--block', type=float, default=1024.0, help='managers by area: block side (m)')
    p.add_argument('--out', help='TSV report')
    a = p.parse_args()
    spots = []
    for s in a.spot:
        n_, x_, y_ = s.split(',')
        spots.append((n_, float(x_), float(y_)))
    report(a.module, a.scene, spots, [float(r) for r in a.reach.split(',')], a.block, a.out)


if __name__ == '__main__':
    main()
