"""Ship lanes on the world's rivers (RIVERS_DESIGN.md 6.4, S5): where a live ship can sail, read from the carved world
itself rather than from the plan. Native sea path-finding can't be used in our world (it routes over navmesh id 1,
which is the settlements' navmesh), so AI ships follow these lanes waypoint by waypoint (src/Gameplay/Naval/RiverLanes).

From the river network (river_data.network: centrelines with band width and flow, oriented downstream) and the built
world's heights (terrain.bin, decimated, as wilderness.py reads them) against the sea level:
- a centreline point is sailable where the carved bed is at least MIN_DEPTH under the sea and the water is at least
  MIN_WIDTH wide across it (scanned perpendicular to the line);
- sailable runs (gaps under GAP m bridged) become lane chains; chains whose ends meet (within JOIN m) are joined;
- a chain end in open sea water is a mouth; only chains reaching a mouth are kept (the global water is the sea's);
- a bridge site on a lane ends it there (decision: a bridge is a head of navigation); every other upstream end is a
  head of navigation where the bed rises (shallow);
- points under DEEP m are flagged shallow (only CanNavigateShallowWater hulls, RIVERS 7.2).

Output: native_ship_lanes_<scene>.tsv in the module folder:
  N  id  x  y  depth  width  flow_x  flow_y  flags        (flags: mouth, head_bridge, head_shallow, shallow)
  E  a  b  length                                         (a is downstream of b)
and ship_lanes_report_<scene>.txt / ship_lanes_preview_<scene>.png.

  python -I ship_lanes.py <game Modules> <module dir> [--scene cwe_naval_full] [--cells cells_naval_full]
"""
import argparse
import math
import os
import sys
from collections import defaultdict, deque

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import river_data  # noqa: E402
import road_data as rd  # noqa: E402

MIN_DEPTH = 2.0      # m of water over the bed at the centreline
DEEP = 4.0           # m: below this only shallow-draught hulls
MIN_WIDTH = 15.0     # m of water across (one ship; RIVERS 4.2)
SPACING = 25.0       # m between lane nodes
GAP = 40.0           # m: a shorter unsailable stretch is bridged (a carving seam)
JOIN = 60.0          # m: chain ends this close are joined
BRIDGE_CUT = 50.0    # m: a bridge site this close to the lane ends navigation there
OPEN_SEA = 6.0       # m: a mouth sees water this deep within MOUTH_REACH
MOUTH_REACH = 200.0


def heights(M, world, cache_dir, target=25.0):
    """The built world's heights decimated to ~target m (rows = y, from world 0,0), cached by terrain.bin's mtime
    (the same cache wilderness.py fills)."""
    import re
    import terrain_bin as tb
    d = os.path.join(M, 'SceneObj', world)
    tbin = os.path.join(d, 'terrain.bin')
    # (--plan reads a finer step: its own cache file; the 25 m one keeps wilderness.py's name)
    cp = os.path.join(cache_dir, f'wild_H_{world}_{int(os.path.getmtime(tbin))}' + ('' if target == 25.0 else f'_s{target:g}') + '.npz')
    if os.path.exists(cp):
        z = np.load(cp)
        return z['H'], float(z['step'])
    buf = ''
    with open(os.path.join(d, 'scene.xscene'), encoding='utf-8', errors='ignore') as fh:
        while not re.search(r'<terrain [^>]*>', buf):
            chunk = fh.read(1 << 20)
            if not chunk:
                raise SystemExit('no <terrain> in scene.xscene')
            buf += chunk
    t = re.search(r'<terrain [^>]*>', buf).group(0)
    g = lambda k: float(re.search(k + r'="([-\d.]+)"', t).group(1))
    nx, ns, hmin, hmax = int(g('node_dimension_x')), g('node_size'), g('min_height'), g('max_height')
    blocks = tb.read(tbin, nx * nx)['chunks']['HGHT']['nodes']
    v = np.array(tb.node_pngs(blocks[0])).shape[0]
    sp = ns / (v - 1)
    k = max(1, int(round(target / sp)))
    while (v - 1) % k:
        k -= 1
    per = (v - 1) // k
    H = np.zeros((nx * per + 1, nx * per + 1), np.float32)
    for y in range(nx):
        for x in range(nx):
            a = np.array(tb.node_pngs(blocks[y * nx + x]), dtype=np.float32) / 65535 * (hmax - hmin) + hmin
            H[y * per:y * per + per + 1, x * per:x * per + per + 1] = a[::k, ::k]
    os.makedirs(cache_dir, exist_ok=True)
    np.savez_compressed(cp, H=H, step=sp * k)
    return H, sp * k


def map_scale(M, cells):
    p = os.path.join(M, f'world_meta_{cells}.txt')
    if not os.path.exists(p):
        return 50.0
    m = dict(l.strip().split('=', 1) for l in open(p) if '=' in l)
    return float(m.get('scale', 50))


def sea_level(M, cells):
    p = os.path.join(M, f'world_meta_{cells}.txt')
    if not os.path.exists(p):
        return 26.9
    m = dict(l.strip().split('=', 1) for l in open(p) if '=' in l)
    return float(m.get('water', 2.5)) * float(m.get('vscale', 8)) - float(m.get('base', 0)) - 0.3


def resample(pts, w, flow, d):
    seg = np.hypot(*np.diff(pts, axis=0).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    if cum[-1] < d:
        return pts[[0, -1]], w[[0, -1]], flow[[0, -1]]
    s = np.arange(0.0, cum[-1], d)
    x = np.interp(s, cum, pts[:, 0])
    y = np.interp(s, cum, pts[:, 1])
    ww = np.interp(s, cum, w)
    fx = np.interp(s, cum, flow[:, 0])
    fy = np.interp(s, cum, flow[:, 1])
    return np.stack([x, y], -1), ww, np.stack([fx, fy], -1)


def lanes(G, M, scene, cells, log=print):
    H, hs = heights(M, scene, os.path.join(HERE, '.cache'))
    sea = sea_level(M, cells)
    n = H.shape[0]

    def h(x, y):
        i, j = int(round(y / hs)), int(round(x / hs))
        return float(H[min(n - 1, max(0, i)), min(n - 1, max(0, j))])

    def bed(x, y):
        i, j = int(round(y / hs)), int(round(x / hs))
        win = H[max(0, i - 1):min(n, i + 2), max(0, j - 1):min(n, j + 2)]
        return float(win.min()) if win.size else h(x, y)

    def width(x, y, tx, ty, reach):
        nx, ny = -ty, tx
        total = 0.0
        for side in (1, -1):
            for k in range(1, int(reach / 6.0) + 1):
                if h(x + nx * side * k * 6.0, y + ny * side * k * 6.0) > sea - 1.0:
                    break
                total += 6.0
        return total + 6.0 if bed(x, y) < sea - 1.0 else 0.0

    def open_sea(x, y):
        for r in (60.0, 120.0, MOUTH_REACH):
            for a in np.linspace(0, 2 * math.pi, 12, endpoint=False):
                if h(x + math.cos(a) * r, y + math.sin(a) * r) < sea - OPEN_SEA:
                    return True
        return False

    size, scale = (n - 1) * hs, map_scale(M, cells)          # the world's side (m), its metres per map unit
    step = size / 4096
    lines, _ = river_data.network(G, step, 4096, scale=scale, log=log)
    bridges = [(b['x'], b['y']) for b in rd.bridge_sites(G, scale=scale)]
    log(f'{len(lines)} river lines, {len(bridges)} bridge sites, heights {n}x{n} at {hs:.1f} m, sea {sea:.1f} m')

    nodes = []          # dict(x, y, depth, width, flow, flags)
    edges = []          # (downstream, upstream, length)
    chains = []         # lists of node ids, downstream first
    for ln in lines:
        pts, w, flow = resample(ln['pts'], ln['w'], ln['flow'], SPACING)
        if len(pts) < 2:
            continue
        # Downstream first.
        pts, w, flow = pts[::-1], w[::-1], flow[::-1]
        ok = []
        for k in range(len(pts)):
            x, y = pts[k]
            k2 = min(len(pts) - 1, k + 1) if k + 1 < len(pts) else k - 1
            t = pts[k2] - pts[k] if k + 1 < len(pts) else pts[k] - pts[k - 1]
            tl = math.hypot(*t) or 1.0
            d = sea - bed(x, y)
            wd = width(x, y, t[0] / tl, t[1] / tl, max(30.0, min(200.0, w[k])))
            near_bridge = any(math.hypot(bx - x, by - y) < BRIDGE_CUT for bx, by in bridges)
            ok.append((d >= MIN_DEPTH and wd >= MIN_WIDTH, d, wd, near_bridge))
        # Runs of sailable points (short gaps bridged); a bridge cuts the run.
        run = []
        gap = 0
        def flush(run, why):
            if len(run) >= 3:
                chains.append((run, why))
        stop_why = 'shallow'
        for k, (good, d, wd, br) in enumerate(ok):
            if br and run:
                flush(run, 'bridge')
                run, gap = [], 0
                continue
            if good:
                gap = 0
                fx, fy = flow[k]
                nid = len(nodes)
                nodes.append(dict(x=float(pts[k][0]), y=float(pts[k][1]), depth=d, width=wd, flow=(float(fx), float(fy)), flags=set()))
                if run:
                    a = run[-1]
                    edges.append((a, nid, math.hypot(nodes[a]['x'] - nodes[nid]['x'], nodes[a]['y'] - nodes[nid]['y'])))
                run.append(nid)
            elif run:
                gap += SPACING
                if gap > GAP:
                    flush(run, 'shallow')
                    run, gap = [], 0
        flush(run, 'shallow')

    # Join chain ends that meet (river junctions, carving seams).
    adj = defaultdict(set)
    for a, b, _ in edges:
        adj[a].add(b)
        adj[b].add(a)
    ends = [(c[0], c[-1]) for c, _ in chains]
    end_ids = [e for pair in ends for e in pair]
    P = np.array([[nodes[i]['x'], nodes[i]['y']] for i in end_ids]) if end_ids else np.zeros((0, 2))
    for ia, a in enumerate(end_ids):
        d = np.hypot(P[:, 0] - nodes[a]['x'], P[:, 1] - nodes[a]['y'])
        for ib in np.nonzero(d < JOIN)[0]:
            b = end_ids[ib]
            if b != a and b not in adj[a] and not any(b in c and a in c for c, _ in chains):
                edges.append((a, b, float(d[ib])))
                adj[a].add(b)
                adj[b].add(a)
    # Mouths: chain downstream ends in open sea water. Keep what reaches one.
    mouths = [c[0] for c, _ in chains if open_sea(nodes[c[0]]['x'], nodes[c[0]]['y'])]
    keep = set()
    q = deque(mouths)
    keep.update(mouths)
    while q:
        u = q.popleft()
        for v in adj[u]:
            if v not in keep:
                keep.add(v)
                q.append(v)
    for m in mouths:
        nodes[m]['flags'].add('mouth')
    for c, why in chains:
        top = c[-1]
        if top in keep and len(adj[top]) <= 1 and 'mouth' not in nodes[top]['flags']:
            nodes[top]['flags'].add('head_bridge' if why == 'bridge' else 'head_shallow')
    for i in keep:
        if nodes[i]['depth'] < DEEP:
            nodes[i]['flags'].add('shallow')
    return nodes, edges, keep, sea, len(lines)


PLAN_STEP = 12.0     # m: the heights' target step in --plan mode (the grid's own, not a 25 m decimation)
JOIN_WET = 300.0     # m: --plan, a chain joins another this far (from its ends or mid-way) when the straight join stays on water 1 m deep


def lanes_plan(M, scene, cells, plan, log=print):
    """--plan (s5_ship_lanes_v2_design.md): the lanes on the build's own plan (ship_lanes_plan_<scene>.json from
    build_native_scene --ship-lanes-plan), measured on the built heights at the grid's step. Nodes on the plan's navigable
    points where the bed is MIN_DEPTH under the sea and the water MIN_WIDTH wide; chains along each line (gaps under GAP
    bridged); a chain end joins the nearest node of any other chain (mid-chain too) within max(JOIN, its width / 2 + 25) m
    if the straight join stays on water at least 1 m deep; mouths and keep as lanes(). Bridges don't end a lane: the node
    nearest a span gets the flag 'bridge' and the deck's clearance over the sea. A kept-less chain (no mouth) is listed."""
    H, hs = heights(M, scene, os.path.join(HERE, '.cache'), target=PLAN_STEP)
    sea = float(plan.get('sea', sea_level(M, cells)))
    n = H.shape[0]

    def h(x, y):
        i, j = int(round(y / hs)), int(round(x / hs))
        return float(H[min(n - 1, max(0, i)), min(n - 1, max(0, j))])

    def bed(x, y, r):
        k = max(1, int(round(r / hs)))
        i, j = int(round(y / hs)), int(round(x / hs))
        win = H[max(0, i - k):min(n, i + k + 1), max(0, j - k):min(n, j + k + 1)]
        return float(win.min()) if win.size else h(x, y)

    def bed_at(x, y, r):
        """(the lowest ground within r, its position): build 70's ridge cuts put the carved bed beside the plan's centreline, whose
        own vertex stood dry -- 'depth 5.0 width 0' (lanes70_diag.py) -- so a node goes to the bed and its width is taken there."""
        k = max(1, int(round(r / hs)))
        i, j = int(round(y / hs)), int(round(x / hs))
        i0, j0 = max(0, i - k), max(0, j - k)
        win = H[i0:min(n, i + k + 1), j0:min(n, j + k + 1)]
        if not win.size:
            return h(x, y), x, y
        a, b = np.unravel_index(int(np.argmin(win)), win.shape)
        return float(win[a, b]), (j0 + b) * hs, (i0 + a) * hs

    def width(x, y, tx, ty, reach):
        nx_, ny_ = -ty, tx
        total = 0.0
        for side in (1, -1):
            for k in range(1, int(reach / 3.0) + 1):
                if h(x + nx_ * side * k * 3.0, y + ny_ * side * k * 3.0) > sea - 0.5:
                    break
                total += 3.0
        return total + 3.0 if h(x, y) < sea - 0.5 else total

    def open_sea(x, y):
        for r in (60.0, 120.0, MOUTH_REACH):
            for a in np.linspace(0, 2 * math.pi, 12, endpoint=False):
                if h(x + math.cos(a) * r, y + math.sin(a) * r) < sea - OPEN_SEA:
                    return True
        return False

    def wet_join(ax, ay, bx, by):
        L = math.hypot(bx - ax, by - ay)
        for t in np.linspace(0.0, 1.0, max(2, int(L / 5.0) + 1)):
            if h(ax + (bx - ax) * t, ay + (by - ay) * t) > sea - 1.0:
                return False
        return True

    bridges = [(np.asarray(b['a'], float), np.asarray(b['b'], float), float(b['deck'])) for b in plan.get('bridges', [])]

    def at_bridge(x, y):
        best = None
        for pa, pb, deck in bridges:
            d = pb - pa
            L2 = float(d @ d) or 1.0
            t = min(1.0, max(0.0, float((np.array([x, y]) - pa) @ d) / L2))
            dist = float(np.hypot(*(pa + d * t - np.array([x, y]))))
            if dist < BRIDGE_CUT and (best is None or dist < best[0]):
                best = (dist, deck - sea if np.isfinite(deck) else float('nan'))
        return best

    nodes, edges, chains = [], [], []
    cause = defaultdict(float)
    plan_km = 0.0
    for ln in plan['lines']:
        P = np.array([p[:3] for p in ln['pts']], np.float64)
        navp = np.array([p[3] for p in ln['pts']], bool)
        F = np.array([p[4:6] for p in ln['pts']], np.float64)
        if len(P) < 2 or not navp.any():
            continue
        # runs of navigable points; the plan's points run downstream (line_flow), a chain is built downstream FIRST (its c[0] is
        # the mouth end, as lanes() reverses the campaign lines): each run reversed
        k = 0
        while k < len(P):
            if not navp[k]:
                k += 1
                continue
            e = k
            while e + 1 < len(P) and navp[e + 1]:
                e += 1
            seg = P[k:e + 1][::-1]
            if len(seg) >= 2:
                pts, half, flow = resample(seg[:, :2], seg[:, 2], F[k:e + 1][::-1], SPACING)
                plan_km += float(np.hypot(*np.diff(seg[:, :2], axis=0).T).sum()) / 1000.0
                run, gap = [], 0.0
                for q in range(len(pts)):
                    x, y = pts[q]
                    t = pts[min(len(pts) - 1, q + 1)] - pts[q] if q + 1 < len(pts) else pts[q] - pts[q - 1]
                    tl = math.hypot(*t) or 1.0
                    zb, bx, by = bed_at(x, y, max(hs, 0.25 * half[q]))
                    d = sea - zb
                    if h(x, y) > sea - 0.5 and zb < sea - 0.5:
                        x, y = bx, by          # (the centreline vertex dry, the bed beside it wet: the node on the bed)
                    wd = width(x, y, t[0] / tl, t[1] / tl, half[q] + 40.0)
                    good = d >= MIN_DEPTH and wd >= MIN_WIDTH
                    if not good:
                        cause['shallow' if d < MIN_DEPTH else 'narrow'] += SPACING
                        if run:
                            gap += SPACING
                            if gap > GAP:
                                chains.append(run) if len(run) >= 3 else None
                                run, gap = [], 0.0
                        continue
                    gap = 0.0
                    nid = len(nodes)
                    nd = dict(x=float(x), y=float(y), depth=d, width=wd, flow=(float(flow[q][0]), float(flow[q][1])), flags=set(),
                              line=int(ln['line']), clearance=float('nan'))
                    br = at_bridge(x, y)
                    if br is not None:
                        nd['flags'].add('bridge')
                        nd['clearance'] = br[1]
                    nodes.append(nd)
                    if run:
                        a = run[-1]
                        edges.append((a, nid, math.hypot(nodes[a]['x'] - x, nodes[a]['y'] - y)))
                    run.append(nid)
                if len(run) >= 3:
                    chains.append(run)
            k = e + 1
    adj = defaultdict(set)
    for a, b, _ in edges:
        adj[a].add(b)
        adj[b].add(a)
    chain_of = {}
    for ci, c in enumerate(chains):
        for u in c:
            chain_of[u] = ci
    XY = np.array([[nd['x'], nd['y']] for nd in nodes]) if nodes else np.zeros((0, 2))
    made = refused = 0
    joined = set()
    for ci, c in enumerate(chains):
        # Chain ends: the nearest nodes of other chains out to JOIN_WET m, the first whose straight line stays on water 1 m deep
        # (build 70: line 9's 4.65 km piece lay 197 m from a kept lane over open water, past the old max(60, w/2 + 25) m).
        for end in (c[0], c[-1]):
            ex, ey = nodes[end]['x'], nodes[end]['y']
            reach = max(JOIN, nodes[end]['width'] / 2 + 25.0, JOIN_WET)
            dd = np.hypot(XY[:, 0] - ex, XY[:, 1] - ey)
            cand = [int(i) for i in np.argsort(dd) if dd[i] < reach and chain_of.get(int(i)) != ci]
            tried = 0
            for i in cand:
                if i in adj[end] or tried >= 3:
                    break
                tried += 1
                if wet_join(ex, ey, nodes[i]['x'], nodes[i]['y']):
                    edges.append((i, end, float(dd[i])))
                    adj[end].add(i); adj[i].add(end)
                    joined.add((min(ci, chain_of.get(i, -1)), max(ci, chain_of.get(i, -1))))
                    made += 1
                    break
                refused += 1
        # Chains that cross or come near mid-way (build 70: line 203 lay 0 m from a kept lane and line 9's piece 91 m over 21.9 m
        # water, their ends far from both): every other node tries the nearest nodes of other chains within JOIN_WET, nearest
        # first, on the same wet test; one join per chain pair.
        for u in c[::2]:
            dd = np.hypot(XY[:, 0] - nodes[u]['x'], XY[:, 1] - nodes[u]['y'])
            for i in np.argsort(dd)[:12]:
                i = int(i)
                if dd[i] >= JOIN_WET:
                    break
                cj = chain_of.get(i)
                if cj is None or cj == ci or (min(ci, cj), max(ci, cj)) in joined:
                    continue
                if wet_join(nodes[u]['x'], nodes[u]['y'], nodes[i]['x'], nodes[i]['y']):
                    edges.append((i, u, float(dd[i])))
                    adj[u].add(i); adj[i].add(u)
                    joined.add((min(ci, cj), max(ci, cj)))
                    made += 1
    mouths = [c[0] for c in chains if open_sea(nodes[c[0]]['x'], nodes[c[0]]['y'])]
    keep = set(mouths)
    q_ = deque(mouths)
    while q_:
        u = q_.popleft()
        for v in adj[u]:
            if v not in keep:
                keep.add(v)
                q_.append(v)
    for m in mouths:
        nodes[m]['flags'].add('mouth')
    for c in chains:
        top = c[-1]
        if top in keep and len(adj[top]) <= 1 and 'mouth' not in nodes[top]['flags']:
            nodes[top]['flags'].add('head_shallow')
    for i in keep:
        if nodes[i]['depth'] < DEEP:
            nodes[i]['flags'].add('shallow')
    lost = [c for c in chains if c[0] not in keep]
    log(f'ship lanes (plan): the plan has {plan_km:.1f} km of navigable centreline; gaps {cause["shallow"] / 1000:.1f} km shallow, '
        f'{cause["narrow"] / 1000:.1f} km narrow on the built heights (step {hs:.1f} m); joins made {made}, refused over land {refused}; '
        f'{sum(1 for i in keep if "bridge" in nodes[i]["flags"])} lane nodes at bridges')
    if lost:
        log(f'ship lanes (plan): GATE {len(lost)} chains ({sum(len(c) for c in lost) * SPACING / 1000:.1f} km) reach no mouth: ' +
            ', '.join(f'line {nodes[c[0]]["line"]} ({nodes[c[0]]["x"]:.0f},{nodes[c[0]]["y"]:.0f}) {len(c) * SPACING:.0f} m' for c in lost[:12]))
    return nodes, edges, keep, sea, len(plan['lines'])


def write(nodes, edges, keep, M, scene, nlines):
    remap = {old: new for new, old in enumerate(sorted(keep))}
    path = os.path.join(M, f'native_ship_lanes_{scene}.tsv')
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        plan_cols = any('line' in nodes[o] for o in keep)
        fh.write('# N id x y depth width flow_x flow_y flags' + (' clearance line' if plan_cols else '') + ' | E downstream upstream length\n')
        for old in sorted(keep):
            nd = nodes[old]
            # (--plan: clearance = a bridge deck's height over the sea at a 'bridge' node, NaN elsewhere; line = the plan's line id)
            extra = f"\t{nd.get('clearance', float('nan')):.1f}\t{nd.get('line', -1)}" if plan_cols else ''
            fh.write(f"N\t{remap[old]}\t{nd['x']:.1f}\t{nd['y']:.1f}\t{nd['depth']:.2f}\t{nd['width']:.0f}\t{nd['flow'][0]:.3f}\t{nd['flow'][1]:.3f}\t{','.join(sorted(nd['flags']))}{extra}\n")
        kept = [(a, b, l) for a, b, l in edges if a in keep and b in keep]
        for a, b, l in kept:
            fh.write(f'E\t{remap[a]}\t{remap[b]}\t{l:.1f}\n')
    km = sum(l for _, _, l in kept) / 1000.0
    flags = defaultdict(int)
    for old in keep:
        for f in nodes[old]['flags']:
            flags[f] += 1
    shallow_km = sum(l for a, b, l in kept if 'shallow' in nodes[a]['flags']) / 1000.0
    lines = [f'ship lanes: {len(keep)} nodes, {len(kept)} edges, {km:.1f} km of lane ({shallow_km:.1f} km shallow) from {nlines} river lines',
             f"  mouths {flags['mouth']}, heads of navigation at bridges {flags['head_bridge']}, where the bed rises {flags['head_shallow']}"]
    rep = os.path.join(M, f'ship_lanes_report_{scene}.txt')
    open(rep, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
    try:
        from PIL import Image, ImageDraw
        px = 2048
        size = max(16 * 3256.0, max((max(nd['x'], nd['y']) for nd in nodes), default=0.0) + 500.0)   # (a bigger world)
        k = px / size
        img = Image.new('RGB', (px, px), (230, 225, 210))
        dr = ImageDraw.Draw(img)
        for a, b, _ in kept:
            col = (220, 120, 40) if 'shallow' in nodes[a]['flags'] else (30, 90, 200)
            dr.line([(nodes[a]['x'] * k, px - nodes[a]['y'] * k), (nodes[b]['x'] * k, px - nodes[b]['y'] * k)], fill=col, width=2)
        for old in keep:
            f = nodes[old]['flags']
            if f & {'mouth', 'head_bridge', 'head_shallow'}:
                x, y = nodes[old]['x'] * k, px - nodes[old]['y'] * k
                c = (0, 160, 0) if 'mouth' in f else (200, 0, 0) if 'head_bridge' in f else (120, 0, 120)
                dr.ellipse([x - 4, y - 4, x + 4, y + 4], fill=c)
        img.save(os.path.join(M, f'ship_lanes_preview_{scene}.png'))
    except Exception as e:  # noqa: BLE001
        lines.append(f'  (no preview: {e})')
    return path, lines


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--scene', default='cwe_naval_full')
    ap.add_argument('--cells', default='cells_naval_full')
    ap.add_argument('--plan', default=None, help="ship_lanes_plan_<scene>.json (build_native_scene --ship-lanes-plan): the lanes "
                    "on the build's own plan; the campaign-line lanes are built too, for the old-vs-new comparison, and not written")
    a = ap.parse_args()
    if a.plan:
        import json
        plan = json.load(open(a.plan, encoding='utf-8'))
        o_nodes, o_edges, o_keep, _, _ = lanes(a.game_modules, a.module_dir, a.scene, a.cells, log=lambda *_: None)
        o_km = sum(l for x, y, l in o_edges if x in o_keep and y in o_keep) / 1000.0
        nodes, edges, keep, sea, nl = lanes_plan(a.module_dir, a.scene, a.cells, plan)
        n_km = sum(l for x, y, l in edges if x in keep and y in keep) / 1000.0
        print(f'ship lanes old (campaign lines) vs new (the plan) on the same world: {o_km:.1f} km in {len(o_keep)} nodes -> '
              f'{n_km:.1f} km in {len(keep)} nodes')
    else:
        nodes, edges, keep, sea, nl = lanes(a.game_modules, a.module_dir, a.scene, a.cells)
    path, lines = write(nodes, edges, keep, a.module_dir, a.scene, nl)
    print('\n'.join(lines))
    print('wrote', path)


if __name__ == '__main__':
    main()
