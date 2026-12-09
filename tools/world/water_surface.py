"""Water and ground as one surface (R-50 / R-121; tools/design/WATER_ONE_SURFACE.md), behind --water-one-surface.

Step A (this file so far): where the water flows. Each river line keeps the campaign map's course -- towns, bridges and the
naval map agree with it -- but inside its campaign band it takes the way water would: the least-cost path over the heights,
cheap on low ground (the valley floor) and near the campaign course, dear uphill and out at the band's edge. The path is
smoothed (Chaikin) and resampled at the line's own spacing; every per-point array of the line is carried over by the nearest
original point. Endpoints stay where they were, so junctions and mouths still join.

Runs on the plan-time heights, before rivers.plan (which then finds its beds, levels and navigation on the new course).
"""
import heapq
import math

import numpy as np

CORRIDOR = [0.5, 20.0, 150.0]   # the corridor's half width: band width x [0], at least [1] m, at most [2] m
COST_UP = [0.5]                 # cost per metre a cell stands over the campaign line's floor there
COST_OFF = [0.6]                # cost at the corridor's edge (grows as (d / r)^2 from the campaign line)
COST_LOCK = [25.0]              # cost per cell of settlements' own ground (no carve may cut it) and LOCK_CLEAR cells round it: rm89's
PORT_KEEP = [400.0]             # m round a port within which a river keeps its campaign course (a port joins the point it stands beside)
LOCK_CLEAR = [2]                # line 10 left its campaign course 140 m east into Pravend's harbour ground, and the port lost the sea
SMOOTH_PASSES = [3]             # Chaikin passes over the cell path


def _stamp_corridor(pts, w, sp, origin, shape, ports=()):
    """Cells within each segment's corridor radius of the campaign polyline: mask, the nearest original point per cell, the
    distance to the polyline over that radius (0 on the line, 1 at the edge)."""
    n0, n1 = shape
    near = np.full(shape, -1, np.int32)
    rel = np.full(shape, np.inf, np.float32)
    rad = np.clip(np.asarray(w, np.float64) * CORRIDOR[0], CORRIDOR[1], CORRIDOR[2])
    for px, py in ports:
        near_port = np.hypot(np.asarray(pts, np.float64)[:, 0] - px, np.asarray(pts, np.float64)[:, 1] - py) <= PORT_KEEP[0]
        rad[near_port] = np.minimum(rad[near_port], 1.5 * sp)
    for k in range(len(pts)):
        x, y = pts[k]
        r = float(rad[k])
        i, j = (y - origin[1]) / sp, (x - origin[0]) / sp
        ri = int(r / sp) + 1
        i0, i1 = max(0, int(i) - ri), min(n0, int(i) + ri + 2)
        j0, j1 = max(0, int(j) - ri), min(n1, int(j) + ri + 2)
        if i0 >= i1 or j0 >= j1:
            continue
        ii, jj = np.mgrid[i0:i1, j0:j1]
        d = np.hypot(origin[0] + jj * sp - x, origin[1] + ii * sp - y) / r
        sub = rel[i0:i1, j0:j1]
        better = d < sub
        sub[better] = d[better]
        near[i0:i1, j0:j1][better] = k
    return rel <= 1.0, near, rel


def corridor_path(pts, w, floor, H, sp, origin, lock=None, ports=()):
    """The least-cost 8-connected cell path from the first point's cell to the last's, inside the corridor. Cost per cell:
    1 + COST_UP x (height over the campaign floor at its nearest point, >= 0) + COST_OFF x (d / r)^2. -> [(i, j)] or None."""
    shape = H.shape
    mask, near, rel = _stamp_corridor(pts, w, sp, origin, shape, ports)
    def cell(p):
        return int(round((p[1] - origin[1]) / sp)), int(round((p[0] - origin[0]) / sp))
    a, b = cell(pts[0]), cell(pts[-1])
    for c in (a, b):
        if not (0 <= c[0] < shape[0] and 0 <= c[1] < shape[1]):
            return None
        mask[c] = True
        if near[c] < 0:
            near[c] = 0 if c == a else len(pts) - 1
            rel[c] = 0.0
    up = np.maximum(H - np.where(near >= 0, np.asarray(floor, np.float32)[np.maximum(near, 0)], H), 0.0)
    cost = 1.0 + COST_UP[0] * up + COST_OFF[0] * np.where(np.isfinite(rel), rel, 1.0) ** 2
    if lock is not None:
        near_lock = np.asarray(lock, bool).copy()
        for _ in range(LOCK_CLEAR[0]):
            g = near_lock.copy()
            g[1:] |= near_lock[:-1]; g[:-1] |= near_lock[1:]; g[:, 1:] |= near_lock[:, :-1]; g[:, :-1] |= near_lock[:, 1:]
            near_lock = g
        cost = cost + COST_LOCK[0] * near_lock
    dist = {a: 0.0}
    prev = {}
    pq = [(0.0, a)]
    steps = [(-1, -1), (-1, 0), (-1, 1), (0, -1), (0, 1), (1, -1), (1, 0), (1, 1)]
    while pq:
        dcur, c = heapq.heappop(pq)
        if c == b:
            break
        if dcur > dist.get(c, math.inf):
            continue
        for di, dj in steps:
            nb = (c[0] + di, c[1] + dj)
            if not (0 <= nb[0] < shape[0] and 0 <= nb[1] < shape[1]) or not mask[nb]:
                continue
            nd = dcur + 0.5 * (cost[c] + cost[nb]) * math.hypot(di, dj)
            if nd < dist.get(nb, math.inf):
                dist[nb] = nd
                prev[nb] = c
                heapq.heappush(pq, (nd, nb))
    if b not in dist:
        return None
    path = [b]
    while path[-1] != a:
        path.append(prev[path[-1]])
    return path[::-1]


def chaikin(P, passes):
    """Corner cutting: each pass replaces every segment by its 1/4 and 3/4 points; the ends stay."""
    P = np.asarray(P, np.float64)
    for _ in range(passes):
        if len(P) < 3:
            break
        q = 0.75 * P[:-1] + 0.25 * P[1:]
        r = 0.25 * P[:-1] + 0.75 * P[1:]
        mid = np.empty((2 * (len(P) - 1), 2))
        mid[0::2], mid[1::2] = q, r
        P = np.vstack([P[:1], mid, P[-1:]])
    return P


def resample(P, step):
    """Points every `step` m along the polyline P, its ends kept."""
    seg = np.hypot(*np.diff(P, axis=0).T)
    s = np.concatenate([[0.0], np.cumsum(seg)])
    if s[-1] <= 0:
        return P[:1].copy()
    m = max(2, int(round(s[-1] / step)) + 1)
    t = np.linspace(0.0, s[-1], m)
    return np.stack([np.interp(t, s, P[:, 0]), np.interp(t, s, P[:, 1])], 1)


ROUTE_CACHE = {}   # (line id, first point, last point) -> the routed course: the builder plans twice (before the roads, for their
                   # crossings, then for real); both must see the same course, or the bridges miss the river


def on_lock(pts, lock, sp, origin):
    """How many of the points (metres) lie on locked cells."""
    if lock is None:
        return 0
    P = np.asarray(pts, np.float64)
    i = np.clip(np.round((P[:, 1] - origin[1]) / sp).astype(int), 0, lock.shape[0] - 1)
    j = np.clip(np.round((P[:, 0] - origin[0]) / sp).astype(int), 0, lock.shape[1] - 1)
    return int(np.asarray(lock, bool)[i, j].sum())


def course(pts, w, H, sp, origin, floor_fn, lock=None, ports=()):
    """The routed, smoothed course between a line's (or a run's) first and last point, its ends where they were; (pts, True) when it
    would lie on more locked ground than the campaign one (no carve may cut it); None when no path is found."""
    pts = np.asarray(pts, np.float64)
    floor = floor_fn(pts, w)
    path = corridor_path(pts, w, floor, H, sp, origin, lock, ports)
    if path is None or len(path) < 2:
        return None
    P = np.array([[origin[0] + j * sp, origin[1] + i * sp] for i, j in path], np.float64)
    P[0], P[-1] = pts[0], pts[-1]
    P = chaikin(P, SMOOTH_PASSES[0])
    step = float(np.median(np.hypot(*np.diff(pts, axis=0).T))) or sp
    Q = resample(P, step)
    if len(Q) > 6:
        # (a light 5-point moving average over the resampled course: the cell path's 45-degree corners still showed as
        # 30+ degree turns between neighbours)
        k_ = np.ones(5) / 5.0
        for c in (0, 1):
            pad = np.pad(Q[:, c], 2, mode='edge')
            Q[2:-2, c] = np.convolve(pad, k_, mode='valid')[2:-2]
    Q[0], Q[-1] = pts[0], pts[-1]
    # (never onto more locked ground than the campaign course has, measured per metre of line)
    if on_lock(Q, lock, sp, origin) / max(len(Q), 1) > on_lock(pts, lock, sp, origin) / len(pts):
        return pts.copy(), True
    return Q, False


def route_line(ln, H, sp, origin, floor_fn, cache=None, lock=None, ports=()):
    """One line onto its routed course (in place). -> (moved: bool, mean shift m, max shift m). Navigable points (nav_keep) keep
    the campaign's own course (design 2.1: "navigable reaches keep the campaign's navigable faces"): a ship channel is its battle
    map's width, and moving rm89 line 5's 252 m channel lowered its new banks by 7.8 m (median) and added 3,300 m2 of ground over
    45 deg. Only the runs between them are routed."""
    pts = np.asarray(ln['pts'], np.float64)
    n = len(pts)
    if n < 3:
        return False, 0.0, 0.0
    key = (int(ln['id']), round(float(pts[0][0]), 1), round(float(pts[0][1]), 1), round(float(pts[-1][0]), 1), round(float(pts[-1][1]), 1))
    if cache is not None and key in cache:
        Q, idx = cache[key]
        return apply_course(ln, Q, idx)
    w = np.asarray(ln['w'])
    nav = np.asarray(ln.get('nav_keep', np.zeros(n, bool)), bool)
    Qs, ids, k, moved = [], [], 0, False
    while k < n:
        if nav[k]:
            Qs.append(pts[k:k + 1]); ids.append(np.array([k])); k += 1
            continue
        e = k
        while e + 1 < n and not nav[e + 1]:
            e += 1
        # (a run of closed points, pinned at its neighbours: the navigable point before and after it stay where they are)
        a0, b0 = (k - 1 if k > 0 else k), (e + 1 if e + 1 < n else e)
        got = course(pts[a0:b0 + 1], w[a0:b0 + 1], H, sp, origin, floor_fn, lock, ports) if b0 - a0 >= 2 else None
        if got is None:
            Qs.append(pts[k:e + 1]); ids.append(np.arange(k, e + 1))
        else:
            Q, kept = got
            if kept:
                ln['route_kept'] = True
            m = b0 - a0
            idr = np.clip(np.round(np.linspace(0.0, 1.0, len(Q)) * m).astype(int), 0, m) + a0
            moved = moved or not kept
            lo, hi = (1 if a0 < k else 0), (len(Q) - 1 if b0 > e else len(Q))
            Qs.append(Q[lo:hi]); ids.append(idr[lo:hi])
        k = e + 1
    Q, idx = np.concatenate(Qs), np.concatenate(ids)
    if not moved:
        return False, 0.0, 0.0
    if cache is not None:
        cache[key] = (Q.copy(), idx.copy())
    return apply_course(ln, Q, idx)


def apply_course(ln, Q, idx=None):
    """The line onto the course Q (in place): every per-point array carried over by its nearest original point along the line,
    s and flow recomputed. -> (True, mean shift m, max shift m)."""
    pts = np.asarray(ln['pts'], np.float64)
    n = len(pts)
    Q = np.asarray(Q, np.float64).copy()
    # every per-point array carried over by the nearest original point (in order along the line: the nearest by arc fraction)
    s0 = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
    s1 = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(Q, axis=0).T))])
    if idx is None:
        idx = np.clip(np.round(np.interp(s1 / max(s1[-1], 1e-9), s0 / max(s0[-1], 1e-9), np.arange(n))).astype(int), 0, n - 1)
    shift = np.array([float(np.min(np.hypot(*(pts - q).T))) for q in Q])
    for key, val in list(ln.items()):
        if key == 'pts':
            continue
        if isinstance(val, np.ndarray) and val.shape[:1] == (n,):
            ln[key] = val[idx].copy()
    if 's' in ln:
        # (s: metres from the mouth, decreasing downstream along the points; a line whose s isn't finite keeps the carried values)
        sa = np.asarray(ln['s'], np.float64)
        if np.isfinite(sa[0]) and np.isfinite(sa[-1]):
            ln['s'] = (sa[0] - s1 * ((sa[0] - sa[-1]) / max(s1[-1], 1e-9))).astype(np.float32)
    if 'flow' in ln:
        t = np.gradient(Q, axis=0)
        t /= np.maximum(np.hypot(t[:, 0], t[:, 1])[:, None], 1e-9)
        ln['flow'] = t.astype(np.float32)
    ln['pts'] = Q
    ln['routed'] = True
    return True, float(shift.mean()), float(shift.max())


# ----------------------------------------------------------------------------------------------- step B: the levels

RAPID_MAX = [0.06]      # the steepest a river's surface slopes before the excess becomes a fall (6 %: steeper water is a rapid
                        # drawn sloped, not a staircase of faces)
RAPID_FROM = [0.02]     # a stretch steeper than this is marked a rapid (foam, faster flow)


BREACH_MAX = [28.0]     # m: the deepest a river cuts a ridge below its valley instead of ponding the valley (the carve's own budget)


def breach(bed):
    """The floor a river follows: never rising downstream, the ridges in its way cut down to the valley above them, at most
    BREACH_MAX (past that the rest is left for the never-rising fit, which ponds the valley as before). The fit alone splits the
    difference: rm89 line 5's valley floor of 29 m behind a 55 m ridge got a 47 m surface, up to 18 m over the village's ground
    (castle_village_B2_1, 11-22)."""
    b = np.asarray(bed, np.float64)
    return np.maximum(np.minimum.accumulate(b), b - BREACH_MAX[0])


def levels(lines, sp, sea, channel_width, smooth, pava_down, log=print):
    """Step B (WATER_ONE_SURFACE.md 2.2): the water level along every river, from the ground under its routed course.
    - water_slopes.surface's never-rising profile from the bed (median, split at real cliffs, smoothed, pava; tributaries cap
      their trunk only from where they join), but the grade cap is RAPID_MAX, not 2 %: a valley up to 6 % is drawn as one
      sloped surface (a rapid where steeper than RAPID_FROM), and only a real cliff makes a fall.
    - Mouths: the last points before a navigable stretch (the sea at a head of navigation) come down to the sea's level at
      most RAPID_MAX per metre, so a river arrives at the sea instead of falling onto it (rm89's held stretch over a sill).
    Sets ln['W'], ln['slope'], ln['steps'] (as surface does) and ln['rapid'] (per point). -> water_slopes.surface's stats."""
    import water_slopes as ws
    old = ws.GRADE[0], ws.CLIFF_DROP
    ws.GRADE[0] = RAPID_MAX[0]
    # (a real cliff is steeper than a rapid: over CLIFF_LEN m more than RAPID_MAX's drop plus 1.5 m. The old 3 m within 40 m split
    # a 5 % valley at nearly every point -- with the bed's 1 m grid steps -- and its pieces joined in 4 m falls every 170 m)
    ws.CLIFF_DROP = max(old[1], RAPID_MAX[0] * ws.CLIFF_LEN + 1.5)
    beds, deepest = {}, 0.0
    for ln in lines:
        if 'bed' not in ln:
            continue
        nav = np.asarray(ln.get('nav', np.zeros(len(ln['pts']), bool)), bool)
        beds[ln['id']] = ln['bed']
        # (a navigable stretch enters at the sea's level: its natural ground, up to 28 m higher, pulled the never-rising fit of
        # the river above it up again -- rm89 line 5 stayed at 39.8 m over a 29.9 m floor)
        b = breach(np.where(nav, sea - ws.POOL_DEPTH, ln['bed'])).astype(np.float32)
        deepest = max(deepest, float(np.where(nav, 0.0, np.asarray(ln['bed']) - b).max()))
        ln['bed'] = b                                    # (surface reads the floor the river follows; the natural one is put back)
        W = np.asarray(ln['W'], np.float64)
        W[~nav] = np.minimum(W[~nav], np.maximum(b[~nav] + ws.POOL_DEPTH, sea))     # (and no narrow pool over it)
        ln['W'] = np.minimum.accumulate(W).astype(np.float32)
    try:
        stats = ws.surface(lines, sp, sea, channel_width, smooth, pava_down, log=log)
    finally:
        ws.GRADE[0], ws.CLIFF_DROP = old
        for ln in lines:
            if ln['id'] in beds:
                ln['bed'] = beds[ln['id']]
    ramped = 0
    for ln in lines:
        if 'slope' not in ln:
            continue
        mouth_ramp_n = mouth_ramp(ln, sea, end=ends_at_sea(ln, lines))
        ramped += mouth_ramp_n
        W = np.asarray(ln['W'], np.float64)
        seg = ws.seg_lengths(ln['pts'])
        g = np.zeros(len(W))
        if len(seg):
            gg = np.maximum(0.0, -np.diff(W)) / np.maximum(seg, 1e-6)
            g[:-1] = gg
            g[1:] = np.maximum(g[1:], gg)
        ln['rapid'] = np.asarray(ln['slope'], bool) & (g > RAPID_FROM[0])
    log(f'water surface, levels: ridges cut up to {deepest:.1f} m under the natural floor (budget {BREACH_MAX[0]:.0f}); grade cap {RAPID_MAX[0] * 100:.0f} % (rapids from {RAPID_FROM[0] * 100:.0f} %); '
        f'{ramped} points ramped down to the sea at river mouths; rapids at '
        f'{sum(int(np.sum(ln.get("rapid", []))) for ln in lines)} points')
    return stats


def ends_at_sea(ln, lines):
    """Does the line's last point meet water at the sea's level: a mouth on the coast, or a navigable downstream line."""
    if ln.get('mouth') and ln.get('down', -1) < 0:
        return True
    d = next((l for l in lines if l['id'] == ln.get('down', -1)), None)
    if d is None or not np.any(d.get('nav', [])):
        return False
    P = np.asarray(d['pts'], np.float64)
    return bool(np.asarray(d['nav'], bool)[int(np.argmin(np.hypot(*(P - np.asarray(ln['pts'], np.float64)[-1]).T)))])


def mouth_ramp(ln, sea, end=False):
    """A river's points before a navigable stretch come down to the sea at most RAPID_MAX per metre (the distance along the
    line to the stretch's first point), never rising downstream, never under the sea; points brought within SEA_ABOVE of the
    sea are the sea's water. -> points lowered."""
    import water_slopes as ws
    nav = np.asarray(ln.get('nav', np.zeros(len(ln['pts']), bool)), bool)
    if nav.all() or not (nav.any() or end):
        return 0
    W = np.asarray(ln['W'], np.float64).copy()
    s = np.concatenate([[0.0], np.cumsum(ws.seg_lengths(ln['pts']))])
    lowered = 0
    stops = list(np.nonzero(nav[1:] & ~nav[:-1])[0] + 1)      # each navigable stretch's first point, entered from upstream
    if end and not nav[-1]:
        stops.append(len(nav) - 1)                           # the line's own end, at the sea: its last point is the sea's water
        if W[-1] > sea:
            W[-1] = sea
            lowered += 1
    for j in stops:
        k = j - 1
        while k >= 0 and not nav[k]:
            cap = sea + RAPID_MAX[0] * (s[j] - s[k])
            if W[k] <= cap:
                break
            W[k] = cap
            lowered += 1
            k -= 1
    if lowered:
        W = np.maximum(np.minimum.accumulate(W), sea)
        ln['W'] = W.astype(np.float32)
        ln['slope'] = np.asarray(ln['slope'], bool) & (ln['W'] > sea + ws.SEA_ABOVE)
    return lowered


def keep_navigation(lines, H, sp, sea, sites, budget, origin=(0.0, 0.0), pools=False, bridge_heads=True, log=print):
    """What is navigable is decided on the campaign's own courses, before any routing: the plan's rule (budget, ridge pass, local
    budgets, bridges) run on a copy of the lines, its answer in ln['nav_keep'] (carried along the routed course; rivers.plan takes
    it as it is). Routing must not move the user's rule: the ridge pass (10 m over, 500 m long) measures metres along the line,
    and smoothing shortened rm89 line 5's closed stretch from 530 to 464 m -- the same 33.83 m crest -- so the river at the
    user's mouth became a 252 m ship channel (cwe_naval_rm89w1). -> navigable points."""
    import copy
    import rivers
    ls = copy.deepcopy(lines)
    old = rivers.ONE_SURFACE[0], rivers.SLOPES[0]
    rivers.ONE_SURFACE[0] = rivers.SLOPES[0] = False        # (levels aren't wanted here, only what is navigable)
    try:
        rivers.plan(ls, H, sp, sea, sites, budget=budget, origin=origin, pools=pools, bridge_heads=bridge_heads, log=lambda *_: None)
    finally:
        rivers.ONE_SURFACE[0], rivers.SLOPES[0] = old
    n = 0
    for ln, l in zip(lines, ls):
        ln['nav_keep'] = np.asarray(l['nav'], bool).copy()
        n += int(ln['nav_keep'].sum())
    log(f'water surface: navigation kept from the campaign courses ({n} points; {len(rivers.RIDGES)} ridges passed)')
    return n


TAPER = [300.0]          # m below a head of navigation over which the ship channel widens from the river's own width to its battle map's
TAPER_FROM = [45.0]      # m: the width at the head (a river's channel there is at most 45 m)


def taper_heads(lines):
    """Below each head of navigation (nav_keep's first navigable point after a closed one) ln['wbt'], the channel's width, eases
    from TAPER_FROM to its battle map's width over TAPER m: rm89 line 5 was a 45 m river meeting a 252 m channel square on.
    (Off where it isn't given; a line navigable from its very top has no head.) -> heads tapered."""
    n = 0
    for ln in lines:
        nav = ln.get('nav_keep')
        wbt = ln.get('wbt')
        if nav is None or wbt is None or not np.any(nav) or bool(nav[0]):
            continue
        s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(np.asarray(ln['pts'], np.float64), axis=0).T))])
        w = np.asarray(wbt, np.float64).copy()
        for k in np.nonzero(np.asarray(nav, bool)[1:] & ~np.asarray(nav, bool)[:-1])[0] + 1:
            f = np.clip((s[k:] - s[k]) / max(TAPER[0], 1.0), 0.0, 1.0)
            full = w[k:]
            with np.errstate(invalid='ignore'):
                w[k:] = np.where(np.isfinite(full), np.minimum(full, TAPER_FROM[0] + (full - TAPER_FROM[0]) * f), full)
            n += 1
        ln['wbt'] = w.astype(np.asarray(wbt).dtype)
    return n


def route_lines(lines, H, sp, origin=(0.0, 0.0), log=print, cache=ROUTE_CACHE, lock=None, ports=()):
    """Step A over every river line (a course found once is reused from `cache`). -> (lines moved, mean shift m, max shift m)."""
    import rivers

    def floor_fn(pts, w):
        return rivers.bed_along(H, sp, pts, w, origin)
    moved, means, mx = 0, [], 0.0
    for ln in lines:
        ok, mean_, max_ = route_line(ln, H, sp, origin, floor_fn, cache=cache, lock=lock, ports=ports)
        if ok:
            moved += 1
            means.append(mean_)
            mx = max(mx, max_)
    tapered = taper_heads(lines)
    log(f'water surface: {tapered} heads of navigation tapered over {TAPER[0]:.0f} m; {moved} of {len(lines)} river lines routed inside their bands (shift from the campaign line: mean '
        f'{np.mean(means) if means else 0:.1f} m, max {mx:.1f} m); {sum(1 for ln in lines if ln.get("route_kept"))} kept on their campaign course (locked ground)')
    return moved, float(np.mean(means)) if means else 0.0, mx


# ------------------------------------------------------------------------------------------------------- step C: the ground

BANK_KINDS = {             # (WATER_ONE_SURFACE.md 2.3; S5 owns their palettes) gentle grade near the water, its knee (m), steep grade past it
    'shoal': (math.tan(math.radians(8.5)), 25.0, math.tan(math.radians(22.0))),   # inside of bends, slow reaches: wide gravel
    'cut': (math.tan(math.radians(18.0)), 6.0, math.tan(math.radians(35.0))),     # outside of bends, rapids: a steeper bank
}
BANK_MAX = [math.tan(math.radians(45.0))]   # never steeper by water (the finish line)
BANK_REACH = [160.0]       # m past the waterline the bank may cut back the ground
# --river-leak-kinds (D134 D, R-133, 2026-12-01; off): step C's leak count leaves out junctions and falls (water meeting
# water, leak_kinds); a count only, no ground changes. Split from --river-confluence-cap, whose levels the 12-01 plan gate
# failed at the D143 junction (W4 6 -> 27).
LEAK_KINDS = [False]
LEVEE_MAX = [3.0]          # m the ground beside the water may be raised to hold it; past that it is a leak (step D)
FREEBOARD = [0.3]          # m of bank over the water at the waterline
BEND_CUT = [0.004]         # 1/m: a bend tighter than this (radius under 250 m) has its cut bank outside
POINT_FIELDS = ('W', 'w', 'nav')


def bank_rise(dd, kind):
    """The bank's height over the water dd m past the waterline (gentle to its knee, then steeper; never over BANK_MAX)."""
    g0, knee, g1 = BANK_KINDS[kind]
    g1 = min(g1, BANK_MAX[0])
    return FREEBOARD[0] + g0 * dd + (g1 - g0) * np.maximum(dd - knee, 0.0)


def _curvature(P):
    """Signed curvature per point (1/m; > 0 turning left)."""
    n = len(P)
    k = np.zeros(n)
    if n < 3:
        return k
    a, b = P[1:-1] - P[:-2], P[2:] - P[1:-1]
    la, lb = np.hypot(*a.T), np.hypot(*b.T)
    cr = a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]
    k[1:-1] = cr / np.maximum(la * lb * (la + lb) / 2, 1e-6)
    return k


def nearest_channel(lines, shape, sp, origin, channel_width, reach, with_low=False):
    """Per height-grid vertex within half + reach of a channel: the distance to the nearest centreline segment (d), and that
    point's water (W), half width, bed depth, bank kind on that side, and whether it is navigable. Every point of every line
    counts, whatever its level -- the sea's level is just the lowest a channel can have (2.2: rm89's dry sill).
    with_low: also Low, the lowest water of any channel whose half width (+ half a cell) covers the vertex (D134 D's count)."""
    import rivers
    n0, n1 = shape
    D = np.full(shape, np.inf, np.float32)
    Wg = np.full(shape, np.nan, np.float32)
    Hf = np.zeros(shape, np.float32)
    Dp = np.zeros(shape, np.float32)
    Kc = np.zeros(shape, bool)           # cut bank (else shoal)
    Need = np.full(shape, -np.inf, np.float32)   # the highest water (+ freeboard) of any channel whose waterline is within 2 cells
    Low = np.full(shape, np.inf, np.float32) if with_low else None
    for ln in lines:
        P = np.asarray(ln['pts'], np.float64)
        n = len(P)
        if n < 2 or 'W' not in ln:
            continue
        W = np.asarray(ln['W'], np.float64)
        nav = np.asarray(ln.get('nav', np.zeros(n, bool)), bool)
        rap = np.asarray(ln.get('rapid', np.zeros(n, bool)), bool)
        wbt = ln.get('wbt')
        half = np.array([channel_width(float(ln['w'][q]), bool(nav[q]), None if wbt is None else wbt[q]) / 2 for q in range(n)])
        depth = np.where(nav, rivers.NAV_DEPTH, rivers.UP_DEPTH)
        curv = _curvature(P)
        for q in range(n - 1):
            a, b = P[q], P[q + 1]
            if not (np.isfinite(W[q]) and np.isfinite(W[q + 1])):
                continue
            hq = max(half[q], half[q + 1])
            R = hq + reach
            x0, x1 = min(a[0], b[0]) - R, max(a[0], b[0]) + R
            y0, y1 = min(a[1], b[1]) - R, max(a[1], b[1]) + R
            j0, j1 = max(0, int(math.floor((x0 - origin[0]) / sp))), min(n1, int(math.ceil((x1 - origin[0]) / sp)) + 1)
            i0, i1 = max(0, int(math.floor((y0 - origin[1]) / sp))), min(n0, int(math.ceil((y1 - origin[1]) / sp)) + 1)
            if i0 >= i1 or j0 >= j1:
                continue
            ii, jj = np.mgrid[i0:i1, j0:j1]
            X, Y = origin[0] + jj * sp, origin[1] + ii * sp
            ab = b - a
            L2 = float(ab @ ab) or 1e-9
            t = np.clip(((X - a[0]) * ab[0] + (Y - a[1]) * ab[1]) / L2, 0.0, 1.0)
            px, py = a[0] + t * ab[0], a[1] + t * ab[1]
            d = np.hypot(X - px, Y - py)
            sub = D[i0:i1, j0:j1]
            hseg = half[q] + t * (half[q + 1] - half[q])
            lipm = (d > hseg) & (d - hseg <= 2.0 * sp)
            if lipm.any():
                wq = (W[q] + t * (W[q + 1] - W[q])) + FREEBOARD[0]
                nsub = Need[i0:i1, j0:j1]
                nsub[lipm] = np.maximum(nsub[lipm], wq[lipm].astype(np.float32))
            if Low is not None:
                inm = d <= hseg + 0.5 * sp
                if inm.any():
                    lsub = Low[i0:i1, j0:j1]
                    lsub[inm] = np.minimum(lsub[inm], (W[q] + t * (W[q + 1] - W[q]))[inm].astype(np.float32))
            m = d < sub
            if not m.any():
                continue
            sub[m] = d[m]
            Wg[i0:i1, j0:j1][m] = (W[q] + t * (W[q + 1] - W[q]))[m]
            Hf[i0:i1, j0:j1][m] = (half[q] + t * (half[q + 1] - half[q]))[m]
            Dp[i0:i1, j0:j1][m] = (depth[q] + t * (depth[q + 1] - depth[q]))[m]
            side = np.sign(ab[0] * (Y - a[1]) - ab[1] * (X - a[0]))           # > 0: left of the flow
            k = curv[q] if abs(curv[q]) >= abs(curv[q + 1]) else curv[q + 1]
            outside = (side * k < 0) & (abs(k) > BEND_CUT[0])                  # turning left -> the right bank is outside
            Kc[i0:i1, j0:j1][m] = (outside | bool(rap[q] or rap[q + 1]))[m]
    if with_low:
        return D, Wg, Hf, Dp, Kc, Need, Low
    return D, Wg, Hf, Dp, Kc, Need


def leak_kinds(leak, want, Wg, Low, step=1.0):
    """D134 D's count: a leak vertex that is not an open bank. junction: inside a lower channel's half width (the lower water's
    own bed beside a higher channel's lip, Low under want - step); fall: its nearest channel's water + FREEBOARD under want - step
    (the step between two waters). -> (junction, fall, open) masks."""
    junction = leak & np.isfinite(Low) & (Low < want - step)
    fall = leak & ~junction & (Wg + FREEBOARD[0] < want - step)
    return junction, fall, leak & ~junction & ~fall


def shape_ground(lines, H, sp, origin, channel_width, lock=None, log=print):
    """Step C (WATER_ONE_SURFACE.md 2.3): the ground shaped from the water, after the levels are final. Per height vertex, by
    its nearest channel:
    - inside the half width: the bed, a parabola deepest at the centreline (depth by reach kind: navigable NAV_DEPTH under its
      water, upper UP_DEPTH), only ever lowering -- for EVERY point whatever its level, so a mouth's ground comes down with
      its water (rm89c3's 28.05 m sill at y 21190 stayed because only sloped points were recut);
    - past it: the bank, rising from FREEBOARD over the water by its kind (shoal / cut bank), cutting back ground that stands
      over it (no cliff over 45 deg by water) and never raised here;
    - at the waterline: ground lower than the water plus FREEBOARD is raised to it (a natural levee) up to LEVEE_MAX; deeper
      gaps are counted as leaks (step D brings that water down).
    Never on `lock` (settlements' ground, roads). Modifies H in place. -> dict of counts."""
    kinds = LEAK_KINDS[0]
    r_ = nearest_channel(lines, H.shape, sp, origin, channel_width, BANK_REACH[0], with_low=kinds)
    D, Wg, Hf, Dp, Kc, Need = r_[:6]
    Low = r_[6] if kinds else None
    near = np.isfinite(Wg)
    D = np.where(near, D, 0.0).astype(np.float32)
    if lock is not None:
        near &= ~lock
    inside = near & (D <= Hf)
    bed = Wg - Dp * (1.0 - (D / np.maximum(Hf, 1e-3)) ** 2)
    cut_bed = inside & (H > bed + 0.05)
    dd = np.maximum(D - Hf, 0.0)
    bank = Wg + np.where(Kc, bank_rise(dd, 'cut'), bank_rise(dd, 'shoal'))
    outside = near & ~inside
    cut_bank = outside & (H > bank + 0.05)
    lip = outside & (dd <= 2.0 * sp)
    # (the highest water beside it, not its nearest channel's: at a fall or a junction the lower reach's bank is the upper one's edge too)
    want = np.where(np.isfinite(Need), Need, Wg + FREEBOARD[0])
    low = lip & (H < want)
    levee = low & (want - H <= LEVEE_MAX[0])
    leak = low & ~levee
    depth_cut = np.where(cut_bed, H - bed, 0.0)
    H[cut_bed] = bed[cut_bed]
    H[cut_bank] = bank[cut_bank]
    H[levee] = want[levee]
    kind_txt = ''
    if kinds:
        # (D134 D: a junction or a fall is water meeting water, not an open bank: counted apart, the leak count is the open ones)
        jn, fa, op = leak_kinds(leak, want, Wg, Low)
        kind_txt = f' (of {int(leak.sum())} low lip vertices: {int(jn.sum())} at junctions, {int(fa.sum())} at falls -- not leaks)'
        leak = op
    out = dict(bed=int(cut_bed.sum()), bank=int(cut_bank.sum()), levee=int(levee.sum()), leak=int(leak.sum()),
               cut_bank_vertices=int((outside & Kc).sum()), max_bed_cut=float(depth_cut.max()) if cut_bed.any() else 0.0)
    log(f'water surface, ground: bed cut at {out["bed"]} vertices (deepest {out["max_bed_cut"]:.1f} m), banks cut back at '
        f'{out["bank"]}, levees at {out["levee"]}, leaks left for the levels {out["leak"]}{kind_txt}; cut banks on '
        f'{out["cut_bank_vertices"]} vertices')
    return out
