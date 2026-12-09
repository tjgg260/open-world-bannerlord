"""--port-mouths (S5, 2026-11-15): a harbour mouth for every port whose berths don't join the open sea -- a channel from its
berth water to the nearest open sea, its bed DEPTH m under the sea, HALF_W m either side of its line, banks easing back to the
ground at BANK_SLOPE, never through another settlement's own ground. The water build hww (11-15): the oddity gate's B9 failed
five ports -- Makeb (town_K3_port) +12 m, Hvalvik +15, Thronderlag +20, Hargard +50, Rhotae (a river port) -- harbours left
in landlocked ponds behind a coastal strip.

The heights are a grid H (rows y, columns x, step hs, origin 0,0 -- the oddity gate's and ship_lanes' frame). carve() changes H in
place and returns one report row per port it was asked for. The offline check (port_mouths_check.py) runs it on a built world's
heights and recomputes B9 with the gate's own port_outlets before and after.
"""
import math

import numpy as np

HALF_W = 20.0        # m: the channel's half width at its bed (War Sails' largest hulls are ~12 m wide)
DEPTH = 3.0          # m: its bed under the sea
BANK_SLOPE = 0.5     # m of rise per m past HALF_W, back up to the ground
MAX_LEN = 500.0      # m: a longer way to the open sea is not a harbour mouth (reported, not cut)
MAX_CUT = 30.0       # m: deeper ground on the line is not cut (reported)
OPEN_KM2 = 25.0      # km2: a water body this big, or touching the map's edge, is the open sea (the gate's own rule)


def _open_sea(H, hs, sea):
    """The open sea mask: components of H < sea - 1 over OPEN_KM2 or touching the map's edge (oddity_gate.label_runs)."""
    import oddity_gate as og
    wet = H < sea - 1.0
    comp, rows, size, border = og.label_runs(wet)
    lim = OPEN_KM2 * 1e6 / (hs * hs)
    good = {c for c, n in size.items() if n > lim} | set(border)
    out = np.zeros(H.shape, bool)
    for i, (st, en, ids) in enumerate(rows):
        for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
            if int(comp[k]) in good:
                out[i, s_:e_] = True
    return out


def build_lines(towns, H, sp, cx0, cy0, sea, log=print, only=None):
    """--port-mouths in the builder (after rivers.plan and relevel_river_ports, before the carve): for each sea port (not a river
    port) whose berths don't join the open sea within the oddity gate's B9_SILL_M on these heights, a straight navigable channel
    line from its berth nearest the open sea to that sea, in relevel_river_ports' line form (W = the sea, navigable, its bed
    rivers.NAV_DEPTH under it), so rivers.carve cuts it under the same lock as every channel (settlements' own ground, roads,
    bridge decks) and the fill takes it as the sea's water. -> new lines; one 'port mouth:' log line per port asked."""
    import math
    import oddity_gate as og
    import rivers
    ports = [(t.id, float(t.world[0]) - cx0, float(t.world[1]) - cy0, float(t.radius)) for t in towns
             if t.kind == 'port' and not getattr(t, 'river_port', False) and (not only or t.id in only)]
    if not ports:
        return []
    before = og.port_outlets(H, sp, ports, sea)
    failing = [p for p in ports if before.get(p[0]) is None or (isinstance(before.get(p[0]), (int, float)) and before[p[0]] > og.B9_SILL_M)]
    openm = _open_sea(H, sp, sea)
    out = []
    for pid, x, y, r in failing:
        ln = _mouth_line(H, sp, sea, x, y, r, openm)
        if isinstance(ln, str):
            log(f'port mouth: {pid}: joins the open sea at +{before.get(pid)} m; none cut: {ln}')
            continue
        sx, sy, tx, ty, L, cmax = ln
        n = max(2, int(L / 10.0) + 1)
        pts = np.stack([np.linspace(sx, tx, n), np.linspace(sy, ty, n)], 1) + np.array([cx0, cy0])
        nl = dict(id=910000 + len(out), pts=pts, w=np.full(n, 2.0 * HALF_W), W=np.full(n, float(sea)), nav=np.ones(n, bool),
                  bed=np.full(n, float(sea) - rivers.NAV_DEPTH), s=np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))]),
                  sea=True, kind='navigable', down=-1, mouth=True)
        nl['up'] = np.zeros(n, bool)
        out.append(nl)
        log(f'port mouth: {pid}: joined the open sea at +{before.get(pid)} m; a {L:.0f} m channel to it at the sea, '
            f'{2 * HALF_W:.0f} m wide, the ground on its line at most {cmax:.1f} m over its bed (the carve holds settlements, roads, decks)')
    return out


def _mouth_line(H, hs, sea, x, y, r, openm):
    """(sx, sy, tx, ty, length, the ground's most over the bed on the line) from the port's berth nearest the open sea to that
    sea, in H's frame; or why none."""
    import math
    reach = MAX_LEN + r + 200.0
    i0, i1 = max(0, int((y - reach) / hs)), min(H.shape[0], int((y + reach) / hs) + 1)
    j0, j1 = max(0, int((x - reach) / hs)), min(H.shape[1], int((x + reach) / hs) + 1)
    yy, xx = np.mgrid[i0:i1, j0:j1]
    X, Y, W = xx * hs, yy * hs, H[i0:i1, j0:j1]
    berth = (np.hypot(X - x, Y - y) <= r) & (W < sea - 1.0)
    if not berth.any():
        return 'no berth under the sea'
    o = openm[i0:i1, j0:j1]
    oi, oj = np.nonzero(o)
    if not len(oi):
        return f'no open sea within {reach:.0f} m'
    bi, bj = np.nonzero(berth)
    bx, by, ox_, oy_ = X[bi, bj], Y[bi, bj], X[oi, oj], Y[oi, oj]
    best = None
    for k in range(0, len(bx), max(1, len(bx) // 400)):
        d2 = (ox_ - bx[k]) ** 2 + (oy_ - by[k]) ** 2
        m = int(np.argmin(d2))
        if best is None or d2[m] < best[0]:
            best = (float(d2[m]), float(bx[k]), float(by[k]), float(ox_[m]), float(oy_[m]))
    L = math.sqrt(best[0])
    if L > MAX_LEN:
        return f'the open sea is {L:.0f} m away (over {MAX_LEN:.0f})'
    sx, sy, tx, ty = best[1:]
    ts = np.linspace(0.0, 1.0, max(2, int(L / (hs / 2)) + 1))
    gi = np.clip(((sy + ts * (ty - sy)) / hs).round().astype(int), 0, H.shape[0] - 1)
    gj = np.clip(((sx + ts * (tx - sx)) / hs).round().astype(int), 0, H.shape[1] - 1)
    cmax = float((H[gi, gj] - (sea - DEPTH)).max())
    if cmax > MAX_CUT:
        return f'the ground on its line stands {cmax:.1f} m over its bed (over {MAX_CUT:.0f})'
    return sx, sy, tx, ty, L, cmax


SHIP_DEPTH = 2.0     # m: water a ship needs (oddity_gate.B9_SHIP_DEPTH): the open sea the path ends in, and the bed's least depth
PROP_CLEAR = 15.0    # m: no cut on land within this of one of the port's own props (its quays, slipways, sheds stay)
ROAD_CLEAR = 13.0    # m: no cut on land within this of a road point (rivers.carve's own causeway rule)
STEP_COST = 0.2      # the path's cost per cell crossed on top of the metres cut there (a short way wins among equal cuts)


def forbid_mask(X, Y, H, sea, props=(), held=None, roads=(), port_xy=None, port_r=0.0):
    """The cells (a window: X, Y world-in-H's-frame, H) a mouth may not cut: land (H >= sea - SHIP_DEPTH) within PROP_CLEAR of one
    of the port's props [(x, y)], within ROAD_CLEAR of a road point [(x, y)], or on held ground (a mask: other settlements' own
    ground; the port's own disc is not held for its own mouth). Water deep enough is never forbidden -- it needs no cut."""
    land = H >= sea - SHIP_DEPTH
    bad = np.zeros(H.shape, bool)
    # (the path is the channel's centreline: its bed reaches HALF_W either side, so every clearance counts from there)
    for pts, clear in ((props, PROP_CLEAR + HALF_W), (roads, ROAD_CLEAR + HALF_W)):
        P = np.asarray(pts, np.float64).reshape(-1, 2)
        if not len(P):
            continue
        x0, x1, y0, y1 = float(X.min()) - clear, float(X.max()) + clear, float(Y.min()) - clear, float(Y.max()) + clear
        P = P[(P[:, 0] >= x0) & (P[:, 0] <= x1) & (P[:, 1] >= y0) & (P[:, 1] <= y1)]
        hs = float(X[0, 1] - X[0, 0]) if X.shape[1] > 1 else 1.0
        k = int(math.ceil(clear / hs))
        for px, py in P:
            j, i = int(round((px - X[0, 0]) / hs)), int(round((py - Y[0, 0]) / hs))
            a0, a1, b0, b1 = max(0, i - k), min(H.shape[0], i + k + 1), max(0, j - k), min(H.shape[1], j + k + 1)
            if a0 < a1 and b0 < b1:
                bad[a0:a1, b0:b1] |= np.hypot(X[a0:a1, b0:b1] - px, Y[a0:a1, b0:b1] - py) <= clear
    if held is not None:
        h = held.copy()
        if port_xy is not None:
            h &= np.hypot(X - port_xy[0], Y - port_xy[1]) > port_r + 10.0
        k_ = int(math.ceil(HALF_W / max(1e-6, float(X[0, 1] - X[0, 0]) if X.shape[1] > 1 else 1.0)))
        for _ in range(k_):                      # (held ground widened by the channel's half width)
            g_ = h.copy()
            g_[1:, :] |= h[:-1, :]; g_[:-1, :] |= h[1:, :]; g_[:, 1:] |= h[:, :-1]; g_[:, :-1] |= h[:, 1:]
            h = g_
        bad |= h
    return bad & land


def mouth_path(H, hs, sea, x, y, r, openm, forbid_fn, window=None):
    """The redesign (15-11; the straight line met Makeb's own shipyard): the least-cost way from the port's berths (ground under
    sea - 1 within r) to open sea at a ship's depth (openm: the open-sea mask at sea - SHIP_DEPTH), through cells forbid_fn(X, Y, W)
    allows. Cost per cell: the metres to cut it to the bed (sea - rivers' NAV_DEPTH, 5 m) plus STEP_COST. -> dict(path [(x, y)] in
    H's frame, cells [(i, j)] global, length (m of land cut), cut_max) or the reason none (a str)."""
    import heapq
    window = window or (MAX_LEN + r + 100.0)
    i0, i1 = max(0, int((y - window) / hs)), min(H.shape[0], int((y + window) / hs) + 1)
    j0, j1 = max(0, int((x - window) / hs)), min(H.shape[1], int((x + window) / hs) + 1)
    W = H[i0:i1, j0:j1].astype(np.float64)
    yy, xx = np.mgrid[i0:i1, j0:j1]
    X, Y = xx * hs, yy * hs
    berth = (np.hypot(X - x, Y - y) <= r) & (W < sea - 1.0)
    if not berth.any():
        return 'no berth under the sea'
    goal = openm[i0:i1, j0:j1]
    if not goal.any():
        return f'no open sea at a ship\'s depth within {window:.0f} m'
    bad = forbid_fn(X, Y, W)
    bed = sea - 5.0
    cost = np.where(bad, np.inf, np.maximum(W - bed, 0.0) + STEP_COST)
    n0, n1 = W.shape
    dist = np.full(W.shape, np.inf)
    prev = -np.ones(W.shape + (2,), np.int64)
    pq = []
    for a, b in zip(*np.nonzero(berth)):
        dist[a, b] = 0.0
        pq.append((0.0, int(a), int(b)))
    heapq.heapify(pq)
    end = None
    while pq:
        d, a, b = heapq.heappop(pq)
        if d > dist[a, b]:
            continue
        if goal[a, b]:
            end = (a, b)
            break
        for c, e in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1), (a + 1, b + 1), (a - 1, b - 1), (a + 1, b - 1), (a - 1, b + 1)):
            if 0 <= c < n0 and 0 <= e < n1 and math.isfinite(cost[c, e]):
                nd = d + cost[c, e] * (1.4142 if (c != a and e != b) else 1.0)
                if nd < dist[c, e]:
                    dist[c, e] = nd
                    prev[c, e] = (a, b)
                    heapq.heappush(pq, (nd, c, e))
    if end is None:
        return 'no way to the open sea round its props, roads and other settlements'
    cells = [end]
    while prev[cells[-1][0], cells[-1][1], 0] >= 0:
        a, b = cells[-1]
        cells.append((int(prev[a, b, 0]), int(prev[a, b, 1])))
    cells.reverse()                                     # berth -> open sea
    land = [(a, b) for a, b in cells if W[a, b] >= sea - SHIP_DEPTH]
    cut_max = max((float(W[a, b] - bed) for a, b in land), default=0.0)
    length = 0.0
    for (a, b), (c, e) in zip(cells, cells[1:]):
        if W[a, b] >= sea - SHIP_DEPTH or W[c, e] >= sea - SHIP_DEPTH:
            length += hs * math.hypot(c - a, e - b)
    if length > MAX_LEN:
        return f'its least-cost way cuts {length:.0f} m of land (over {MAX_LEN:.0f})'
    if cut_max > MAX_CUT:
        return f'its least-cost way cuts {cut_max:.1f} m deep (over {MAX_CUT:.0f})'
    path = [(float(X[a, b]), float(Y[a, b])) for a, b in cells]
    out_cells = cells
    if SMOOTH[0]:
        path, out_cells = smooth_path(cells, cost, W, hs, x0=float(X[0, 0]), y0=float(Y[0, 0]), cut_max=cut_max, bed=bed)
    return dict(path=path, cells=[(a + i0, b + j0) for a, b in out_cells], length=length, cut_max=cut_max)


# --port-mouths-smooth (D138, R-133, 2026-11-30; off): the least-cost path is 8-connected on the heights' cells (12.7 m), so a mouth
# is drawn as dead-straight lattice runs (vc13's town_V7_port: 127 m due south at one x), and its 40 m channel's banks are straight
# lattice shores (the wi pass's W5, tile (3,2): 8 runs, the longest 113 m). Smoothed: the path pulled taut (a straight leg wherever
# every cell it crosses is allowed and cut no deeper than the path's own deepest cut), then its corners rounded (Chaikin) and
# resampled at a cell; if a rounded point lands on a forbidden or deeper cell, the taut legs are kept.
# Proof: tools/world/test_port_mouths_smooth.py (the vc13 path: 3 runs, the longest 141 m -> none over 25 m).
SMOOTH = [False]
SMOOTH_ROUNDS = 2


def _leg_ok(c0, c1, cost, W, cut_max, bed):
    """The straight leg between cell centres c0 and c1 (row, col): every cell it crosses (sampled at a quarter cell) allowed and
    cut no deeper than cut_max."""
    (a0, b0), (a1, b1) = c0, c1
    n = int(max(abs(a1 - a0), abs(b1 - b0)) * 4) + 1
    for t in np.linspace(0.0, 1.0, n + 1):
        a, b = int(round(a0 + (a1 - a0) * t)), int(round(b0 + (b1 - b0) * t))
        if not math.isfinite(cost[a, b]) or W[a, b] - bed > cut_max + 1e-6:
            return False
    return True


def smooth_path(cells, cost, W, hs, x0=0.0, y0=0.0, cut_max=0.0, bed=0.0, rounds=None):
    """cells [(row, col)] of a least-cost path in the window -> (path [(x, y)], cells [(row, col)] under it), see SMOOTH."""
    rounds = SMOOTH_ROUNDS if rounds is None else rounds
    if len(cells) < 3:
        return [(x0 + b * hs, y0 + a * hs) for a, b in cells], list(cells)
    taut = [cells[0]]
    i = 0
    while i < len(cells) - 1:
        j = len(cells) - 1
        while j > i + 1 and not _leg_ok(cells[i], cells[j], cost, W, cut_max, bed):
            j -= 1
        taut.append(cells[j])
        i = j
    P = np.array([(float(b), float(a)) for a, b in taut])       # (col, row) = (x, y) in cells
    R = P
    for _ in range(rounds):
        if len(R) < 3:
            break
        q = 0.75 * R[:-1] + 0.25 * R[1:]
        r = 0.25 * R[:-1] + 0.75 * R[1:]
        mid = np.empty((2 * (len(R) - 1), 2))
        mid[0::2], mid[1::2] = q, r
        R = np.vstack([R[:1], mid[1:-1], R[-1:]])                # the ends stay at the berth and the open sea

    def resample(Q):
        seg = np.hypot(*np.diff(Q, axis=0).T)
        s = np.concatenate([[0.0], np.cumsum(seg)])
        m = max(2, int(math.ceil(s[-1])) + 1)                   # about one point a cell
        t = np.linspace(0.0, s[-1], m)
        return np.column_stack([np.interp(t, s, Q[:, 0]), np.interp(t, s, Q[:, 1])])

    S = resample(R)
    under = [(int(round(y)), int(round(x))) for x, y in S]
    if any(not math.isfinite(cost[a, b]) or W[a, b] - bed > cut_max + 1e-6 for a, b in under):
        S = resample(P)                                          # rounding touched a forbidden or deeper cell: the taut legs
        under = [(int(round(y)), int(round(x))) for x, y in S]
    keep = []
    for c in under:
        if not keep or keep[-1] != c:
            keep.append(c)
    return [(x0 + x * hs, y0 + y * hs) for x, y in S], keep


def _open_deep(H, hs, sea, depth=None):
    """The open sea at a ship's depth: components of H < sea - depth over OPEN_KM2 or touching the map's edge."""
    import oddity_gate as og
    depth = SHIP_DEPTH if depth is None else depth
    comp, rows, size, border = og.label_runs(H < sea - depth)
    lim = OPEN_KM2 * 1e6 / (hs * hs)
    good = {c for c, n in size.items() if n > lim} | set(border)
    out = np.zeros(H.shape, bool)
    for i, (st, en, ids) in enumerate(rows):
        for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
            if int(comp[k]) in good:
                out[i, s_:e_] = True
    return out


def _dilate_cells(cells, k, shape):
    """The cells (i, j) within k cells (a square) of the given ones, as an index pair."""
    m = np.zeros(shape, bool)
    for i, j in cells:
        m[max(0, i - k):i + k + 1, max(0, j - k):j + k + 1] = True
    return m


def build_lines_v2(towns, H, sp, cx0, cy0, sea, lock=None, road_lines=(), props_of=None, log=print, only=None):
    """--port-mouths v2 (15-11): for each sea port whose way out fails the ship test (oddity_gate.port_ship_ways), the least-cost
    path (mouth_path) from its berths to the open sea at a ship's depth, never on land within PROP_CLEAR + HALF_W of its own props
    (props_of(t) -> [(x, y)] world), ROAD_CLEAR + HALF_W of a road, or on other settlements' own ground (lock, widened by HALF_W);
    as a navigable line at the sea (relevel_river_ports' form) whose 'unlock' names the port's own locked cells under the channel
    (off its props and roads) for the carve. -> new lines (each carries 'port': (id, x, y, r) in H's frame for verify())."""
    import oddity_gate as og
    import rivers
    ports = [(t, t.id, float(t.world[0]) - cx0, float(t.world[1]) - cy0, float(t.radius)) for t in towns
             if t.kind == 'port' and not getattr(t, 'river_port', False) and (not only or t.id in only)]
    if not ports:
        return []
    # (a port's own ground runs to its outer, not its radius: the lock there is its own, not another settlement's)
    own_r = {t.id: max(float(t.radius), float(getattr(t, 'outer', t.radius))) for t, *_ in ports}
    ways = og.port_ship_ways(H, sp, [(pid, x, y, r) for _, pid, x, y, r in ports], sea)
    failing = [p for p in ports if ways.get(p[1]) is not None]
    if not failing:
        return []
    openm = _open_deep(H, sp, sea)
    roads = np.concatenate([np.asarray(p, np.float64).reshape(-1, 2) for p in road_lines if len(p)]) if road_lines else np.zeros((0, 2))
    out = []
    k = int(math.ceil(HALF_W / sp))
    for t, pid, x, y, r in failing:
        props = [(px - cx0, py - cy0) for px, py in (props_of(t) if props_of else ())]
        held = lock

        def fb(X, Y, W, props=props, x=x, y=y, r=own_r[pid]):
            i0, j0 = int(round(Y[0, 0] / sp)), int(round(X[0, 0] / sp))
            hw = held[i0:i0 + W.shape[0], j0:j0 + W.shape[1]] if held is not None else None
            return forbid_mask(X, Y, W, sea, props=props, held=hw, roads=roads, port_xy=(x, y), port_r=r)
        res = mouth_path(H, sp, sea, x, y, r, openm, fb)
        top = ways[pid]
        if isinstance(res, str):
            log(f'port mouth: {pid}: its way out tops at {top[0]:+.2f} m; NOT DONE: {res}')
            continue
        pts = np.asarray(res['path'], np.float64) + np.array([cx0, cy0])
        n = len(pts)
        nl = dict(id=910000 + len(out), pts=pts, w=np.full(n, 2.0 * HALF_W), W=np.full(n, float(sea)), nav=np.ones(n, bool),
                  bed=np.full(n, float(sea) - rivers.NAV_DEPTH), s=np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))]),
                  sea=True, kind='navigable', down=-1, mouth=True, port=(pid, x, y, r), path_cells=res['cells'], origin=(cx0, cy0))
        nl['up'] = np.zeros(n, bool)
        if lock is not None:
            near = _dilate_cells(res['cells'], k, H.shape)
            ii, jj = np.nonzero(near)
            a0, a1, b0, b1 = int(ii.min()), int(ii.max()) + 1, int(jj.min()), int(jj.max()) + 1
            yw, xw = np.mgrid[a0:a1, b0:b1]
            fbw = forbid_mask(xw * sp, yw * sp, H[a0:a1, b0:b1], sea, props=props, roads=roads)
            keep = near[a0:a1, b0:b1] & lock[a0:a1, b0:b1] & ~fbw & (np.hypot(xw * sp - x, yw * sp - y) <= own_r[pid] + 10.0)
            ky, kx = np.nonzero(keep)
            nl['unlock'] = (ky + a0, kx + b0)
        out.append(nl)
        log(f'port mouth: {pid}: its way out topped at {top[0]:+.2f} m; a path of {res["length"]:.0f} m of land to the open sea, '
            f'cut at most {res["cut_max"]:.1f} m, {len(nl.get("unlock", ((),))[0])} of its own cells released for the carve')
    return out


def verify(rlines, H, H_pre, Wl, sp, sea, log=print):
    """After the carve: each mouth line's port must now pass the ship test; a mouth that doesn't is undone (H and Wl back on the
    cells it changed that lie nearer it than any other line) and reported NOT DONE. -> [(id, ok)]."""
    import oddity_gate as og
    mouths = [ln for ln in rlines if ln.get('mouth') and ln.get('port')]
    if not mouths:
        return []
    ways = og.port_ship_ways(H, sp, [ln['port'] for ln in mouths], sea)
    others = [np.asarray(ln['pts'], np.float64) for ln in rlines if not ln.get('mouth')]
    res = []
    for ln in mouths:
        pid = ln['port'][0]
        w = ways.get(pid)
        if w is None:
            log(f'port mouth: {pid}: joined at a ship\'s depth after the carve')
            res.append((pid, True))
            continue
        k = int(math.ceil((HALF_W + 60.0) / sp))
        near = _dilate_cells(ln['path_cells'], k, H.shape) & (np.abs(H - H_pre) > 1e-3)
        yy, xx = np.nonzero(near)
        P = np.asarray(ln['pts'], np.float64)
        ox, oy = ln['origin']                                          # (H's frame -> world)
        Xw, Yw = xx * sp + ox, yy * sp + oy
        dm = np.min(np.hypot(Xw[:, None] - P[None, :, 0], Yw[:, None] - P[None, :, 1]), axis=1) if len(xx) else np.zeros(0)
        mine = np.ones(len(xx), bool)
        for Q in others:
            Q = Q[(Q[:, 0] > Xw.min() - 200) & (Q[:, 0] < Xw.max() + 200) & (Q[:, 1] > Yw.min() - 200) & (Q[:, 1] < Yw.max() + 200)] if len(xx) else Q[:0]
            if len(Q):
                mine &= dm <= np.min(np.hypot(Xw[:, None] - Q[None, :, 0], Yw[:, None] - Q[None, :, 1]), axis=1)
        H[yy[mine], xx[mine]] = H_pre[yy[mine], xx[mine]]
        if Wl is not None:
            Wl[yy[mine], xx[mine]] = np.nan
        top = 'no deep berth or open sea near' if not math.isfinite(w[0]) else f'tops at {w[0]:+.2f} m at ({w[1]:.0f},{w[2]:.0f})'
        log(f'port mouth: {pid}: NOT DONE after the carve -- its way out still {top}; {int(mine.sum())} cells put back')
        res.append((pid, False))
    return res


def carve(H, hs, sea, ports, held=(), lock=None, log=print):
    """ports: [(id, x, y, r)] -- the ports to open (the caller's failing ones). held: [(x, y, r)] other settlements' own ground
    (discs) no channel may cross; lock: a mask of the same (either). -> [dict(id, ok, why, length, cut_max, cells)]."""
    openm = _open_sea(H, hs, sea)
    rows = []
    reach = MAX_LEN + HALF_W + DEPTH / BANK_SLOPE + 200.0
    for pid, x, y, r in ports:
        rep = dict(id=pid, ok=False, why='', length=0.0, cut_max=0.0, cells=0)
        rows.append(rep)
        i0, i1 = max(0, int((y - r - reach) / hs)), min(H.shape[0], int((y + r + reach) / hs) + 1)
        j0, j1 = max(0, int((x - r - reach) / hs)), min(H.shape[1], int((x + r + reach) / hs) + 1)
        yy, xx = np.mgrid[i0:i1, j0:j1]
        X, Y = xx * hs, yy * hs
        W = H[i0:i1, j0:j1]
        berth = (np.hypot(X - x, Y - y) <= r) & (W < sea - 1.0)
        if not berth.any():
            rep['why'] = 'no berth under the sea'
            continue
        o = openm[i0:i1, j0:j1]
        if (berth & o).any():
            rep.update(ok=True, why='already open')
            continue
        # the nearest open-sea cell to any berth cell (berth cells sampled; the windows are small)
        bi, bj = np.nonzero(berth)
        oi, oj = np.nonzero(o)
        if not len(oi):
            rep['why'] = f'no open sea within {reach:.0f} m'
            continue
        bx, by = X[bi, bj], Y[bi, bj]
        ox_, oy_ = X[oi, oj], Y[oi, oj]
        step = max(1, len(bx) // 400)
        best = None
        for k in range(0, len(bx), step):
            d2 = (ox_ - bx[k]) ** 2 + (oy_ - by[k]) ** 2
            m = int(np.argmin(d2))
            if best is None or d2[m] < best[0]:
                best = (float(d2[m]), float(bx[k]), float(by[k]), float(ox_[m]), float(oy_[m]))
        L = math.sqrt(best[0])
        rep['length'] = L
        if L > MAX_LEN:
            rep['why'] = f'the open sea is {L:.0f} m away (over {MAX_LEN:.0f})'
            continue
        sx, sy, tx, ty = best[1:]
        rep['line'] = (sx, sy, tx, ty)
        vx, vy = tx - sx, ty - sy
        L2 = max(1e-6, vx * vx + vy * vy)
        t = np.clip(((X - sx) * vx + (Y - sy) * vy) / L2, 0.0, 1.0)
        dist = np.hypot(X - (sx + t * vx), Y - (sy + t * vy))
        bed = sea - DEPTH
        target = bed + BANK_SLOPE * np.maximum(dist - HALF_W, 0.0)
        cut = (target < W) & (dist <= HALF_W + (W.max() - bed) / BANK_SLOPE)
        core = cut & (dist <= HALF_W)
        blocked = np.zeros(W.shape, bool)
        for hx, hy, hr in held:
            blocked |= np.hypot(X - hx, Y - hy) <= hr
        if lock is not None:
            blocked |= lock[i0:i1, j0:j1]
        if (core & blocked).any():
            rep['why'] = 'its line crosses another settlement\'s own ground'
            continue
        cmax = float((W - bed)[core].max()) if core.any() else 0.0
        rep['cut_max'] = cmax
        if cmax > MAX_CUT:
            rep['why'] = f'the ground on its line stands {cmax:.1f} m over its bed (over {MAX_CUT:.0f})'
            continue
        cut &= ~blocked
        W[cut] = target[cut]
        # (width: the cut's widest extent across its line, banks included)
        rep.update(ok=True, why='cut', cells=int(cut.sum()), width=float(2 * dist[cut].max()) if cut.any() else 0.0)
    return rows
