"""Native river data for the open world (RIVERS_DESIGN.md V0). World metres = map units x scale (50).

- river_triangles: the campaign's visible river mesh footprint (NavalDLC/SceneObj/Main_map/river_triangles.bin) as grid
  cells of 1040/1024 map units (+0.5 cell).
- flowmap: Main_map/flowmap.dds, 512 x 512 x (f16 x, f16 y) flow in map axes, row 0 at map y = 0 (points downstream on
  rivers; it also carries the sea currents).
- river_mask: per cell of an n x n grid of `step` m: 0 land, 1 navigable (River), 2 non-navigable (NonNavigableRiver or
  the river mesh alone), 3 bridge (UnderBridge), 9 sea (CoastalSea / OpenSea).
- network: centrelines of the river mask (thinned, traced between junctions and ends, spurs dropped), each point with
  its band width (2 x the distance to the mask edge), its flow, oriented downstream; the distance from the mouth along
  the network and whether the line reaches the sea.

  python -I river_data.py <game Modules> <module dir> [--scene cwe_naval_full]
writes native_rivers_<scene>.tsv (one line per river line: id, kind, sea-joined, downstream line id, s0, s1, points
"x,y,w_band,flow_x,flow_y" in scene metres) and river_preview_<scene>.png.
"""
import math
import os
import struct
import sys
from collections import deque

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import road_data as rd  # noqa: E402

CACHE_DIR = os.path.join(HERE, '.cache')
GRID = 1024
CELL = 1040.0 / 1024.0          # map units per river_triangles cell
SPUR = 150.0                    # m: dangling lines shorter than this are dropped
NAV, NONNAV, BRIDGE, SEA = 1, 2, 3, 9


def _main_map(modules, naval=True):
    return os.path.join(modules, 'NavalDLC' if naval else 'SandBox', 'SceneObj', 'Main_map')


def river_triangles(modules, naval=True):
    """(rows, cols) of every grid sample inside the river mesh (1024 x 1024 grid, cell CELL map units)."""
    b = open(os.path.join(_main_map(modules, naval), 'river_triangles.bin'), 'rb').read()
    n = struct.unpack_from('<I', b, 0)[0]
    o = 4
    cols, rows = [], []
    for _ in range(n):
        o += 24                                    # 3 corners (col, row)
        k = struct.unpack_from('<I', b, o)[0]
        o += 4
        a = np.frombuffer(b, dtype=np.dtype([('c', '<i4'), ('r', '<i4'), ('w', '<f4', 3)]), count=k, offset=o)
        cols.append(a['c']); rows.append(a['r'])
        o += k * 20
    return np.concatenate(rows), np.concatenate(cols)


def flowmap(modules, naval=True):
    """(512, 512, 2) float32 flow (x, y) in map axes, [v, u] with v along map y."""
    b = open(os.path.join(_main_map(modules, naval), 'flowmap.dds'), 'rb').read()
    a = np.frombuffer(b, dtype='<f2', count=512 * 512 * 2, offset=128).astype(np.float32)
    return a.reshape(512, 512, 2)


def river_mask(modules, step, n, scale=50.0, origin=(0.0, 0.0), naval=True):
    """uint8 n x n (rows = y) of NAV / NONNAV / BRIDGE / SEA / 0 at `step` m from world `origin`. Cached."""
    src = os.path.join(_main_map(modules, naval), 'river_triangles.bin')
    key = f'rivermask_{"naval" if naval else "base"}_{n}_{step:.5f}_{origin[0]:.0f}_{origin[1]:.0f}_{scale:g}_{int(os.path.getmtime(src))}.npy'
    cp = os.path.join(CACHE_DIR, key)
    if os.path.exists(cp):
        return np.load(cp)
    T = rd.terrain_raster(modules, step, n, scale=scale, origin=origin, naval=naval)
    tt = rd.TERRAIN
    out = np.zeros((n, n), np.uint8)
    out[np.isin(T, [tt['CoastalSea'], tt['OpenSea']])] = SEA
    r, c = river_triangles(modules, naval)
    wx = (c + 0.5) * CELL * scale - origin[0]
    wy = (r + 0.5) * CELL * scale - origin[1]
    tri = np.zeros((n, n), bool)
    half = int(math.ceil(CELL * scale / step / 2))        # each sample stands for one 50.8 m cell
    ii, jj = (wy / step).astype(int), (wx / step).astype(int)
    for di in range(-half, half + 1):
        for dj in range(-half, half + 1):
            i, j = ii + di, jj + dj
            ok = (i >= 0) & (i < n) & (j >= 0) & (j < n)
            tri[i[ok], j[ok]] = True
    out[tri & (out == 0)] = NONNAV
    out[T == tt['NonNavigableRiver']] = NONNAV
    out[T == tt['River']] = NAV
    out[T == tt['UnderBridge']] = BRIDGE
    os.makedirs(CACHE_DIR, exist_ok=True)
    np.save(cp, out)
    return out


def _nb(a):
    """The 8 neighbours of a boolean array, P2..P9 clockwise from north (row - 1)."""
    p = np.pad(a, 1)
    return [p[:-2, 1:-1], p[:-2, 2:], p[1:-1, 2:], p[2:, 2:], p[2:, 1:-1], p[2:, :-2], p[1:-1, :-2], p[:-2, :-2]]


def thin(mask):
    """Zhang-Suen thinning to one-pixel lines (vectorised)."""
    m = mask.copy()
    while True:
        changed = False
        for step in (0, 1):
            P = _nb(m)
            B = sum(x.astype(np.uint8) for x in P)
            A = sum(((~P[k]) & P[(k + 1) % 8]).astype(np.uint8) for k in range(8))
            if step == 0:
                c1, c2 = ~(P[0] & P[2] & P[4]), ~(P[2] & P[4] & P[6])
            else:
                c1, c2 = ~(P[0] & P[2] & P[6]), ~(P[0] & P[4] & P[6])
            rm = m & (B >= 2) & (B <= 6) & (A == 1) & c1 & c2
            if rm.any():
                m &= ~rm
                changed = True
        if not changed:
            return m


def edge_distance(mask, step):
    """Approximate distance (m) from each mask cell to the nearest non-mask cell (8-neighbour erosion count)."""
    d = np.zeros(mask.shape, np.float32)
    cur = mask.copy()
    k = 0
    while cur.any():
        k += 1
        d[cur] = k
        P = _nb(cur)
        nxt = cur.copy()
        for x in P[0::2]:      # 4-neighbour and diagonal erosions alternated: an octagonal metric
            nxt &= x
        if k % 2 == 0:
            for x in P[1::2]:
                nxt &= x
        cur = nxt
    return (d - 0.5) * step


def _degree(skel):
    """Branches meeting at each skeleton cell: the crossing number (0 -> 1 transitions around it), so a diagonal
    staircase counts 2, not 3; isolated or end cells 1."""
    P = _nb(skel)
    A = sum(((~P[k]) & P[(k + 1) % 8]).astype(np.uint8) for k in range(8))
    B = sum(x.astype(np.uint8) for x in P)
    return np.where(skel, np.where(B <= 1, B, A), 0).astype(np.uint8)


def trace(skel):
    """Polylines [(rows, cols)] of a one-pixel skeleton, split at junctions (cells with 3+ neighbours)."""
    deg = _degree(skel)
    H, W = skel.shape
    offs = [(-1, 0), (-1, 1), (0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1)]
    nodes = set(zip(*np.nonzero(skel & ((deg == 1) | (deg >= 3)))))
    seen = set()
    lines = []

    def nbrs(i, j):
        for di, dj in offs:
            a, b = i + di, j + dj
            if 0 <= a < H and 0 <= b < W and skel[a, b]:
                yield a, b
    for s in nodes:
        for nb in nbrs(*s):
            e = (s, nb) if s < nb else (nb, s)
            if e in seen:
                continue
            path = [s, nb]
            seen.add(e)
            prev, cur = s, nb
            while cur not in nodes:
                nxt = [q for q in nbrs(*cur) if q != prev and q not in path[-3:]]
                if not nxt:
                    break
                q = nxt[0]
                e = (cur, q) if cur < q else (q, cur)
                if e in seen:
                    break
                seen.add(e)
                prev, cur = cur, q
                path.append(cur)
            lines.append(path)
    return lines


def sea_distance(river, sea, step):
    """Geodesic distance (m) from the sea through the river cells (8-neighbour Dijkstra); inf where not joined."""
    import heapq
    H, W = river.shape
    near = np.zeros_like(sea)
    for x in _nb(sea):
        near |= x
    seeds = np.argwhere(river & near)
    dist = np.full(river.shape, np.inf, np.float32)
    heap = []
    for i, j in seeds:
        dist[i, j] = 0.0
        heap.append((0.0, int(i), int(j)))
    heapq.heapify(heap)
    steps = [(-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0), (-1, -1, 1.4142), (-1, 1, 1.4142), (1, -1, 1.4142), (1, 1, 1.4142)]
    while heap:
        d, i, j = heapq.heappop(heap)
        if d > dist[i, j]:
            continue
        for di, dj, w in steps:
            a, b = i + di, j + dj
            if 0 <= a < H and 0 <= b < W and river[a, b]:
                nd = d + w * step
                if nd < dist[a, b]:
                    dist[a, b] = nd
                    heapq.heappush(heap, (nd, a, b))
    return dist


# The river battle maps' water width (S5, 2026-11-03; rbt_widths.py in S5's scratchpad: harvest heights under each scene's water
# level, twice the distance to the bank along the channel's centre ridge, central area; p50 of the ridge, so along its length).
# p10 / p90: aserai_01 116 / 460, aserai_02 217 / 540, empireEast_01 292 / 444, empirewest_01 108 / 340, nord_01 28 / 284,
# nord_02 204 / 412, vlandia_01 212 / 452, vlandia_02 236 / 444.
RIVER_BT_WIDTH = {'river_bt_aserai_01_4x4km': 332.0, 'river_bt_aserai_02_4x4km': 340.0, 'river_bt_empireEast_01_4x4km': 372.0,
                  'river_bt_empirewest_01_4x4km': 252.0, 'river_bt_nord_01_4x4km': 172.0, 'river_bt_nord_02_4x4km': 284.0,
                  'river_bt_vlandia_01_4x4km': 268.0, 'river_bt_vlandia_02_4x4km': 348.0}


def battle_widths(lines, modules, module_dir, scale=50.0, naval=True, log=print):
    """--river-width-from-map battle: per river line point the water width of the river battle map a naval battle there loads, in
    ln['wbt'] (m). The scene: the campaign patch's index (export[_naval]/battle_index.bin, the grid build_stitched_world reads),
    then DefaultSceneModel.GetBattleSceneForMapPatch's rule for a naval encounter: the is_naval scenes whose map_indices hold the
    index, preferring terrain River; a patch none lists loads any naval River scene at random, and a patch only coastal / open-sea
    scenes list loads one of those (no river): both take the river maps' median width."""
    import xml.etree.ElementTree as ET
    export = os.path.join(module_dir, 'export_naval' if naval else 'export')
    meta = dict(l.strip().split('=', 1) for l in open(os.path.join(export, 'battle_index_meta.txt')) if '=' in l)
    bw, bh = int(meta['width']), int(meta['height'])
    bidx = np.fromfile(os.path.join(export, 'battle_index.bin'), dtype=np.uint8).reshape(bh, bw, 2)[..., 0]
    tm = dict(l.strip().split('=', 1) for l in open(os.path.join(export, 'terrain_meta.txt')) if '=' in l)
    node = tm['node'].split(',')
    map_size = (int(node[2]) - 1) * float(node[3])
    scenes = {}
    for m in (('NavalDLC',) if naval else ()):
        for s in ET.parse(os.path.join(modules, m, 'ModuleData', 'sp_battle_scenes.xml')).getroot().iter('Scene'):
            if s.get('is_naval') != 'true':
                continue
            for k in (s.get('map_indices') or '').replace(' ', '').split(','):
                if k:
                    scenes.setdefault(int(k), []).append((s.get('id'), s.get('terrain')))
    median = float(np.median(list(RIVER_BT_WIDTH.values())))
    by = {}
    for ln in lines:
        pts = np.asarray(ln['pts'], np.float64)
        i = np.clip((pts[:, 1] / scale / map_size * bh).astype(int), 0, bh - 1)
        j = np.clip((pts[:, 0] / scale / map_size * bw).astype(int), 0, bw - 1)
        out = np.empty(len(pts), np.float32)
        for q, idx in enumerate(bidx[i, j]):
            cand = scenes.get(int(idx), [])
            riv = [sid for sid, t in cand if t == 'River' and sid in RIVER_BT_WIDTH]
            out[q] = float(np.mean([RIVER_BT_WIDTH[s_] for s_ in riv])) if riv else median
            key = riv[0] if len(set(riv)) == 1 else ('several' if riv else 'median')
            by[key] = by.get(key, 0) + 1
        ln['wbt'] = out
    tot = max(1, sum(by.values()))
    log('river widths from the battle maps: ' + ', '.join(f'{k.replace("river_bt_", "").replace("_4x4km", "")} {100 * v / tot:.0f} %'
                                                          for k, v in sorted(by.items(), key=lambda kv: -kv[1]))
        + f' of the points (median {median:.0f} m where no river map is listed)')


def network(modules, step, n, scale=50.0, origin=(0.0, 0.0), naval=True, log=print):
    """River lines: [dict(id, kind, sea, pts (k, 2) world m, w (k,), flow (k, 2), s (k,) m from the mouth,
    down (line id downstream or -1))]."""
    M = river_mask(modules, step, n, scale, origin, naval)
    river = (M > 0) & (M != SEA)
    dist = edge_distance(river, step)
    skel = thin(river)
    lines = trace(skel)
    # Spurs: lines with a free end shorter than SPUR m.
    deg = _degree(skel)
    keep = []
    for p in lines:
        length = sum(math.hypot(a[0] - b[0], a[1] - b[1]) for a, b in zip(p, p[1:])) * step
        free = deg[p[0]] == 1 or deg[p[-1]] == 1
        if free and length < SPUR and not (deg[p[0]] == 1 and deg[p[-1]] == 1 and length > 3 * step):
            continue
        keep.append(p)
    fm = flowmap(modules, naval)
    tex = 512 / (1040.0 * scale)
    out = []
    for k, p in enumerate(keep):
        rc = np.array(p, np.float64)
        pts = np.stack([origin[0] + (rc[:, 1] + 0.5) * step, origin[1] + (rc[:, 0] + 0.5) * step], -1)
        w = 2.0 * dist[rc[:, 0].astype(int), rc[:, 1].astype(int)]
        u = np.clip((pts[:, 0] * tex).astype(int), 0, 511); v = np.clip((pts[:, 1] * tex).astype(int), 0, 511)
        flow = fm[v, u]
        tang = np.gradient(pts, axis=0) if len(pts) > 1 else np.zeros_like(pts)
        if float((flow * tang).sum()) < 0:     # orient downstream: majority of flow . tangent
            pts, w, flow, p = pts[::-1], w[::-1], flow[::-1], p[::-1]
        kinds = M[tuple(np.array(p).T)]
        kind = 'navigable' if (kinds == NAV).mean() + (kinds == BRIDGE).mean() > 0.5 else 'stream'
        out.append(dict(id=k, kind=kind, pts=pts, w=w, flow=flow, cells=p, mouth=False,
                        bridge=bool((kinds == BRIDGE).any())))
    # Distance from the sea along the river: geodesic through the river band itself (Dijkstra over mask cells, seeded
    # beside the sea), robust to the thinned lines' gaps at wide confluences. Lines take s from it and run downstream.
    geo = sea_distance(river, M == SEA, step)
    for ln in out:
        rc = np.array(ln['cells'])
        s = geo[rc[:, 0], rc[:, 1]]
        ln['sea'] = bool(np.isfinite(s).all())
        if np.isfinite(s[0]) and np.isfinite(s[-1]) and s[0] < s[-1]:
            ln['pts'], ln['w'], ln['flow'], ln['cells'], s = ln['pts'][::-1], ln['w'][::-1], ln['flow'][::-1], ln['cells'][::-1], s[::-1]
        ln['s'] = s
        ln['mouth'] = bool(np.isfinite(s[-1]) and s[-1] < max(150.0, float(ln['w'][-1])))
    # Downstream line: the one whose cells are nearest this line's last cell, among lines further down.
    owner = {}
    for ln in out:
        for c in ln['cells']:
            owner.setdefault(c, ln['id'])
    by_id = {ln['id']: ln for ln in out}
    for ln in out:
        ln['down'] = -1
        i, j = ln['cells'][-1]
        best = None
        for di in range(-6, 7):
            for dj in range(-6, 7):
                o = owner.get((i + di, j + dj))
                if o is not None and o != ln['id'] and np.isfinite(by_id[o]['s'][0]) and np.isfinite(ln['s'][-1])                         and by_id[o]['s'][-1] < ln['s'][-1] and (best is None or abs(di) + abs(dj) < best[0]):
                    best = (abs(di) + abs(dj), o)
        if best:
            ln['down'] = best[1]
    length = {ln['id']: float(np.hypot(*np.diff(ln['pts'], axis=0).T).sum()) if len(ln['pts']) > 1 else 0.0 for ln in out}
    km = sum(length.values()) / 1000
    log(f'river network: {len(out)} lines ({len(lines) - len(keep)} spurs dropped), {km:.0f} km; '
        f'{sum(1 for l in out if l["kind"] == "navigable")} navigable, {sum(1 for l in out if l["sea"])} joined to the sea, '
        f'{sum(1 for l in out if l["mouth"])} mouths; band width p10/50/90 '
        + ('/'.join(f'{np.percentile(np.concatenate([l["w"] for l in out]), p):.0f}' for p in (10, 50, 90)) if out else '-') + ' m')
    return out, M


def same_network(lines, full, origin, size, step, margin=200.0):
    """How far a window's river lines differ from the full map's, inside the window less `margin` m of its edge: the check that would have
    caught rm89's own network (57 % of its river length on the wrong sea link, kind or direction, 2026-11-22). Both networks sit on the
    same cells, so a window point is matched to a full-map point at the same place (under a cell), not to the nearest. Counted by
    length of the window's line pieces: 'sea' / 'kind' / 'direction' wrong against the full line there, 'extra' (no full line within a
    cell), and 'missing': full-map river inside the area with no window point within a cell. -> dict(km, differ_km, share, by={...},
    worst=[(line, km, why)])."""
    x0, y0 = origin
    key = lambda p: (int(round((p[0] - 0.5 * step) / step)), int(round((p[1] - 0.5 * step) / step)))
    at = {}
    for f in full:
        for k, p in enumerate(f['pts']):
            at.setdefault(key(p), []).append((f, k))
    def inside(p):
        return x0 + margin <= p[0] < x0 + size - margin and y0 + margin <= p[1] < y0 + size - margin
    def match(p):
        c = key(p)
        return next((h for di in (0, 1, -1) for dj in (0, 1, -1) for h in at.get((c[0] + di, c[1] + dj), []) if np.hypot(*(h[0]['pts'][h[1]] - p)) <= 1.01 * step), None)
    by = dict(sea=0.0, kind=0.0, direction=0.0, extra=0.0, missing=0.0)
    worst, total, any_km = [], 0.0, 0.0
    used = set()
    for ln in lines:
        p = np.asarray(ln['pts'], np.float64)
        hits = [match(q) for q in p]
        for h in hits:
            if h is not None:
                used.add((h[0]['id'], h[1]))
        why = {}
        for k in range(len(p) - 1):
            a, b = p[k], p[k + 1]
            if not (inside(a) and inside(b)):
                continue
            d = float(np.hypot(*(b - a))) / 1000
            total += d
            h = hits[k]
            rs = []
            if h is None:
                rs.append('extra')
            else:
                if bool(h[0]['sea']) != bool(ln['sea']):
                    rs.append('sea')
                if h[0]['kind'] != ln['kind']:
                    rs.append('kind')
                if hits[k + 1] is not None and hits[k + 1][0]['id'] == h[0]['id'] and hits[k + 1][1] < h[1]:
                    rs.append('direction')
            if not rs:
                continue
            any_km += d
            for r in rs:                       # (a piece wrong in two ways counts under both, once in differ_km)
                by[r] += d
            why[rs[0]] = why.get(rs[0], 0.0) + d
        if why:
            worst.append((int(ln['id']), sum(why.values()), max(why, key=why.get)))
    for f in full:
        for k in range(len(f['pts']) - 1):
            if inside(f['pts'][k]) and inside(f['pts'][k + 1]) and (f['id'], k) not in used and (f['id'], k + 1) not in used:
                by['missing'] += float(np.hypot(*(f['pts'][k + 1] - f['pts'][k]))) / 1000
    diff = any_km + by['missing']
    whole = total + by['missing']
    worst.sort(key=lambda t: -t[1])
    return dict(km=whole, differ_km=diff, share=100.0 * diff / whole if whole > 0 else 0.0, by=by, worst=worst[:5])


def same_network_line(r):
    """One log line for same_network's result."""
    b = r['by']
    return (f'river network against the full map (inside the window, 200 m off its edge): {r["differ_km"]:.1f} of {r["km"]:.1f} km differ ({r["share"]:.1f} %): '
            f'sea link {b["sea"]:.1f}, kind {b["kind"]:.1f}, direction {b["direction"]:.1f}, not on the full map {b["extra"]:.1f}, missing here {b["missing"]:.1f}; worst lines '
            + (', '.join(f'{i} ({k:.1f} km, {w})' for i, k, w in r['worst']) or 'none'))


def crop(lines, origin, size, step, nav_plan=None):
    """The full map's river lines cut to a window [origin, origin + size) on both axes: each line's runs of points inside become lines
    with new ids (full_id, full_k0: where they came from). The sea link (s, sea), kind, direction, width and flow stay the full map's,
    which the window's own network gets wrong where the window cuts a river off from the sea (rm89: 57 % of its river length, and line
    10-17's junction at Pravend stood 10 m over the sea it joins). down: the window line holding the full map's downstream line's
    nearest point, or -1 where the river leaves the window; mouth: only where the full line's last point is inside.
    nav_plan: a full-map ship_lanes_plan json (dict or path): a run that leaves the window opens for navigation only where that plan is
    navigable at the cut (ln['cut_open']); None leaves it to the plan's own relink rule. -> the window's lines."""
    plan = None
    if nav_plan is not None:
        import json
        src = nav_plan if isinstance(nav_plan, dict) else json.load(open(nav_plan, encoding='utf-8'))
        plan = {l['line']: l['pts'] for l in src['lines']}
    x0, y0 = origin
    runs = []
    for ln in lines:
        p = np.asarray(ln['pts'], np.float64)
        inside = (p[:, 0] >= x0) & (p[:, 0] < x0 + size) & (p[:, 1] >= y0) & (p[:, 1] < y0 + size)
        k = 0
        while k < len(p):
            if not inside[k]:
                k += 1
                continue
            e = k
            while e + 1 < len(p) and inside[e + 1]:
                e += 1
            if e - k + 1 >= 2:
                runs.append((ln, k, e))
            k = e + 1
    out, by_full = [], {}
    for n, (ln, a, b) in enumerate(runs):
        m = dict(ln)
        for key in ('pts', 'w', 'flow', 's') + (('area',) if 'area' in ln else ()):
            m[key] = np.asarray(ln[key])[a:b + 1].copy()
        if 'cells' in ln:
            di, dj = int(round(y0 / step)), int(round(x0 / step))
            m['cells'] = [(i - di, j - dj) for i, j in list(ln['cells'])[a:b + 1]]
        last = b == len(ln['pts']) - 1
        m.update(id=n, full_id=ln['id'], full_k0=a, mouth=bool(ln['mouth'] and last), cut=not last, cut_in=a > 0, down=-1)
        if not last and plan is not None:
            pts = plan.get(ln['id'])
            m['cut_open'] = bool(pts[b][3]) if pts is not None and b < len(pts) else False
        out.append(m)
        by_full.setdefault(ln['id'], []).append(m)
    full = {ln['id']: ln for ln in lines}
    for m in out:
        if m['cut']:
            continue
        d = full[m['full_id']]['down']
        q = m['pts'][-1]
        best = None
        for c in by_full.get(d, []):
            dd = float(np.hypot(*(np.asarray(c['pts']) - q).T).min())
            if best is None or dd < best[0]:
                best = (dd, c['id'])
        if best is not None and best[0] <= 10 * step:
            m['down'] = best[1]
    return out


def network_window(modules, step, n, scale=50.0, origin=(0.0, 0.0), naval=True, log=print, nav_plan=None, full_n=4096):
    """--river-network-full: network() on the full map's grid (step x full_n), cut to this window. -> (lines, None)."""
    full, _ = network(modules, step, full_n, scale=scale, origin=(0.0, 0.0), naval=naval, log=lambda *a: None)
    import hydraulics       # (R-133: each point's catchment on the FULL network, so a river the window cuts keeps its upstream area)
    for lid, A in hydraulics.catchment_area(full).items():
        next(l for l in full if l['id'] == lid)['area'] = A
    out = crop(full, origin, n * step, step, nav_plan)
    log(f'river network (the full map\'s, cut to the window): {len(out)} lines, {sum(1 for l in out if l["kind"] == "navigable")} navigable, '
        f'{sum(1 for l in out if l["sea"])} joined to the sea, {sum(1 for l in out if l["mouth"])} mouths, {sum(1 for l in out if l["cut"])} leave the window'
        + (f' ({sum(1 for l in out if l.get("cut_open"))} open for navigation there by the plan given)' if nav_plan is not None else ''))
    return out, None


def write(lines, M, module_dir, scene, origin, step):
    nl = chr(10)
    path = os.path.join(module_dir, f'native_rivers_{scene}.tsv')
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        for ln in lines:
            s = ln['s']
            pts = ' '.join(f'{x - origin[0]:.1f},{y - origin[1]:.1f},{w:.0f},{f[0]:.2f},{f[1]:.2f}'
                           for (x, y), w, f in zip(ln['pts'], ln['w'], ln['flow']))
            fh.write(f"{ln['id']}\t{ln['kind']}\t{int(ln['sea'])}\t{ln['down']}\t"
                     f"{(s[0] if np.isfinite(s[0]) else -1):.0f}\t{(s[-1] if np.isfinite(s[-1]) else -1):.0f}\t{pts}{nl}")
    from PIL import Image, ImageDraw
    k = max(1, M.shape[0] // 2048)
    small = M[::k, ::k]
    img = np.zeros(small.shape + (3,), np.uint8)
    img[small == SEA] = (40, 70, 120)
    img[small == NAV] = (90, 160, 220)
    img[small == NONNAV] = (110, 140, 120)
    img[small == BRIDGE] = (230, 200, 60)
    im = Image.fromarray(img[::-1])
    dr = ImageDraw.Draw(im)
    H = small.shape[0]
    for ln in lines:
        xy = [((x - origin[0]) / step / k, H - 1 - (y - origin[1]) / step / k) for x, y in ln['pts']]
        dr.line(xy, fill=(255, 255, 255) if ln['sea'] else (255, 80, 80), width=1)
    png = os.path.join(module_dir, f'river_preview_{scene}.png')
    im.save(png)
    return path, png


if __name__ == '__main__':
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--scene', default='cwe_naval_full')
    ap.add_argument('--size', type=float, default=16 * 3256.0)
    ap.add_argument('--cells', type=int, default=4096)
    a = ap.parse_args()
    step = a.size / a.cells
    lines, M = network(a.game_modules, step, a.cells)
    print('wrote', *write(lines, M, a.module_dir, a.scene, (0.0, 0.0), step))
