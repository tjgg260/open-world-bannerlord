"""River water plan for the open world (RIVERS_DESIGN.md V1), offline: from the river network (river_data.network) and
the world heights, where the water is and at what level. Nothing is carved here (V2b).

- Navigable reaches: global water at sea level, from each mouth upstream to the head of navigation -- the first point
  where keeping the bed at sea - DEPTH would lower the valley floor by more than the budget (user decision: 15 m), or
  the first bridge site (user decision: a bridge is a head of navigation).
- Upper reaches: a water surface W(s), never rising downstream, in flat pools (W 1.5-3 m over their lowest bed); a step
  where the bed drops more than STEP_DROP within 100 m or a pool grows past POOL_MAX. Steps by drop: rapid (< 1 m),
  weir (1-3 m), fall (> 3 m).

  python -I rivers.py <game Modules> <module dir> [--scene cwe_naval_full] [--budget 15] [--out dir]
writes native_river_reaches_<scene>.tsv: reach id, line id, kind (navigable / pool), water level, s0, s1 (m from the
sea), first and last point index on the line, the step at its downstream end (kind, drop m), the points' x,y (scene m);
and prints the gate checks (world_check rivers): every navigable reach joins the sea, W never rises downstream.
"""
import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import river_data  # noqa: E402
import road_data as rd  # noqa: E402

DEPTH = 5.0          # m: navigable bed under the sea
POOL_DEPTH = 1.0     # m: an upper pool's water over its lowest ground (user 2026-10-19: rivers narrower and deeper, in their
                     # channel -- 2 m flooded the valley floor 130-160 m wide)
STEP_DROP = 1.5      # m: bed drop that starts a new pool
WIDTH_FROM_MAP = [0.0, 0.0]   # --river-width-from-map NAV UP: a navigable / upper channel that factor x the campaign band's own width (0: that kind's clamped third / quarter as before)
# --river-width-from-map battle (the user, 2026-11-03: "The rivers should be as wide as they are on the corresponding river
# battle maps"): each centreline point takes the water width of the river battle map the game loads there (river_data.battle_widths:
# the campaign patch's scene index, then DefaultSceneModel.GetBattleSceneForMapPatch's rule), in ln['wbt']; a navigable channel
# never under NAV_MIN_BATTLE (a War Sails hull turns in 30-40 m). 'all' every channel; 'nav' the navigable ones only: a non-navigable
# river has no naval battle (its faces aren't naval-valid, a fight there loads a land scene), so no battle map of its own.
WIDTH_BATTLE = ['']
# --river-cut-spikes (S1's river ship sheet, build 62, castle_village_V8_1's reach (12286, 23275)): a vertex MAX_CUT would leave
# standing (its cut over 25 m) inside a carved channel stood as a lone grass wedge 19 m over the water, 65 deg sides, its
# neighbours cut: (12260, 23275) at 43.6 m between 24.6 and 27.2. On, such a vertex is cut too where 5 or more of its 8
# neighbours are (twice, so a two-vertex spine goes); a real ridge the river meets stays.
CUT_SPIKES = [False]
# --river-cut-taper B (the coordinator, 2026-11-03): where the target needs more than MAX_CUT the carve stopped in a wall (a
# 25 m cut beside an uncut vertex: 45-55 deg in valleys steeper than 18 deg, synthetic). On, the cut eases back to the uncut
# ground over about B m: each such vertex is cut by its cut neighbours' cut less MAX_CUT per B m of grid distance (|di|+|dj|).
CUT_TAPER = [0.0]
# --river-nav-relink (the coordinator, 2026-11-03: the campaign has ~127 km of navigable river, build 64's plan 7.5 km): a navigable
# line joined to the sea through the river band (finite s) also opens where the network gave it no downstream line, or a stream
# one: 63 of the 91 navigable lines with no downstream line aren't mouths (the join search, +-6 cells, misses wide confluences),
# 15 drain into a short stream line, and each closed line closed every line above it (119 lines, 68 km, offline). A line whose
# downstream line is navigable but closed at its upstream end (a head of navigation) stays closed.
NAV_RELINK = [False]
# --river-upland STEP (the coordinator, 2026-11-03; s5_inland_nav_design.md): the campaign-navigable water the plan leaves
# closed (above the budget's heads of navigation, 49.5 km with build 65's flags, and the 42.1 km of inland systems no water
# joins to the sea) is navigable at its own level: flat reaches, each a weir of at most about STEP m above the next one down,
# carved NAV_DEPTH under its water at the navigable width. Ships float on them through ShipLevelPatch's table (the builder's
# ship_levels_<scene>.bin, from carve's 'upland' mask). Offline at STEP 4: 128 weirs, one per 0.72 km, the bed p90 7.6 m
# under the valley floor (budget 25: 22.2 m). 0: off.
UPLAND = [0.0]
# --river-ridge-pass X,L (the user's choice for A7_3, 2026-11-04: "Ridge pass rule"): navigation passes a closed stretch of a
# navigable line -- its bed more than the budget over the navigable bed -- when the bed comes back within budget upstream of it on
# the same line, the stretch is at most X m over the budget and at most L m long. The ridge is cut to the navigable bed like any
# navigable point (A7_3's lake, its outlet ridge 34.5 m over: 6.5 m over a 28 m budget). Offline on build 67's plan input at
# 10 m / 500 m: 49.4 km navigable (31.6), A7_3 open, cut max 34.6 m. RIDGES: what passed, for the look. (0, 0): off.
RIDGE_PASS = [0.0, 0.0]
RIDGES = []
# --river-ridge-except NAME:X,Y,R[;...] (the user, 2026-11-22: exempt only the river at (18951, 21277), by Sargot; the ridge pass
# rule stays as it is for A7_3 and every other river): a closed stretch with a point within R m of (X, Y) is not passed. Empty (off)
# by default. RIDGE_EXEMPTED: what an entry stopped, for the log; an entry that stops nothing is logged too.
RIDGE_EXCEPT = []
RIDGE_EXEMPTED = []
# --river-local-budget X,Y,R,B[;...] (coordinator-2, 2026-11-16: Hargard, town_N4_port -- its river point sits in a basin at the
# sea's level behind a pass 42.3 m over the sea at (44020, 36159), 5.9 km from the sea; budget 28 closes it): navigable points
# within R m of (X, Y) are planned with budget max(budget, B). With --river-nav-cut the carve then cuts them to the plan's depth.
# Off (empty) by default; LOCAL_PASSED: the points it opened past the global budget, for the log.
LOCAL_BUDGET = []
LOCAL_PASSED = []


def parse_ridge_except(spec):
    """'NAME:X,Y,R;...' -> [(name, x, y, r)]."""
    out = []
    for item in (spec or '').split(';'):
        if item.strip():
            name, rest = item.split(':', 1)
            x, y, r = (float(v) for v in rest.split(','))
            out.append((name.strip(), x, y, r))
    return out


def ridge_exemption(pts):
    """The name of the first RIDGE_EXCEPT entry with any of `pts` (k, 2) within its radius, or ''."""
    p = np.asarray(pts, np.float64).reshape(-1, 2)
    for name, x, y, r in RIDGE_EXCEPT:
        if len(p) and float(np.hypot(p[:, 0] - x, p[:, 1] - y).min()) <= r:
            return name
    return ''


def budget_at(pt, budget):
    """The plan's budget at a centreline point: the global one, or a --river-local-budget circle's when larger."""
    b = budget
    for x, y, r, lb in LOCAL_BUDGET:
        if lb > b and (float(pt[0]) - x) ** 2 + (float(pt[1]) - y) ** 2 <= r * r:
            b = lb
    return b


NAV_MIN_BATTLE = 40.0
MAX_TRENCH = [0.0]       # --river-max-trench M: an upper reach's water at most M m under its lower bank (0: as before)
TRENCH_RAISE = 8.0       # m: the most --river-max-trench lifts any point (unbounded, a gorge downstream lifted its whole valley 95 m)
SLOPES = [False]         # --river-slope-reaches (R-50 stage 3, water_slopes.py): upper channels as one sloped surface
ONE_SURFACE = [False]    # --water-one-surface (R-121, WATER_ONE_SURFACE.md): plan's sloped levels come from water_surface.levels
BANK_WANDER = [0.0]      # --river-bank-wander A (R-50, the user 11-16 on hw3's river mouth: "way too angular and square"): each
                         # side of an upper channel's half width wanders by up to +-A of itself along the river (two slow waves,
                         # 170 m and 63 m, phases per line and side), so the ground draws a waterline that is not a ruler line.
                         # 0 = the carve as before.
WANDER_WAVES = [260.0, 110.0]   # m: the two waves' lengths (a spot's carve is the deepest of many points' circles 12.7 m apart,
                                # so waves much under ~100 m are flattened out: 170/63 m moved the rm89 mouth's shore by ~0.4 m)
POOL_MAX = 1000.0    # m: longest pool
BRIDGE_REACH = 120.0  # m: a bridge site this close to a navigable line ends navigation


def heights(module_dir, size, n):
    """The world's stitched heights ((n+1) x (n+1), rows = y) from the builder's cache (build_native_scene.py)."""
    meta = os.path.join(module_dir, 'world_meta_cells_naval_full.txt')
    sp = size / n
    key = f"HN_0_0_{n + 1}_{sp:.5f}_{int(os.path.getmtime(meta))}.npy"
    p = os.path.join(HERE, '.cache', key)
    if not os.path.exists(p):
        raise SystemExit(f'no height cache {key}: run build_native_scene.py for this world first')
    m = dict(l.strip().split('=', 1) for l in open(meta) if '=' in l)
    sea = float(m.get('water', 0.2)) * float(m.get('vscale', 8)) - float(m.get('base', 0)) - 0.3
    return np.load(p), sp, sea


def bed_along(H, sp, pts, w, origin=(0.0, 0.0)):
    """Lowest ground within min(w/2, 60 m) of each point: the campaign band's floor under the centreline."""
    out = np.empty(len(pts), np.float32)
    n = H.shape[0]
    for k, ((x, y), wk) in enumerate(zip(pts, w)):
        r = max(1, int(min(wk / 2, 60.0) / sp))
        i, j = int(round((y - origin[1]) / sp)), int(round((x - origin[0]) / sp))
        win = H[max(0, i - r):min(n, i + r + 1), max(0, j - r):min(n, j + r + 1)]
        out[k] = float(win.min()) if win.size else float(H[min(n - 1, max(0, i)), min(n - 1, max(0, j))])
    return out


def pava_down(y, w=None):
    """Least-squares non-increasing fit of y (pool adjacent violators): flat blocks where the data would rise."""
    vals, wts, cnt = [], [], []
    for k, v in enumerate(y):
        vals.append(float(v)); wts.append(1.0 if w is None else float(w[k])); cnt.append(1)
        while len(vals) > 1 and vals[-2] < vals[-1]:
            v2, w2, c2 = vals.pop(), wts.pop(), cnt.pop()
            vals[-1] = (vals[-1] * wts[-1] + v2 * w2) / (wts[-1] + w2)
            wts[-1] += w2
            cnt[-1] += c2
    return np.repeat(vals, cnt).astype(np.float32)


def smooth(y, n):
    if len(y) < 3 or n < 2:
        return y
    k = np.ones(n) / n
    p = np.pad(y, (n // 2, n - 1 - n // 2), mode='edge')
    return np.convolve(p, k, mode='valid').astype(np.float32)


def plan(lines, H, sp, sea, bridges, budget=15.0, log=print, origin=(0.0, 0.0), pools=False, bridge_heads=True):
    """pools (--river-pools): the water really stands in the flat pools the steps below describe, one level from a pool's head
    to its end (its lowest, so the surface still never rises downstream), rather than a new level at nearly every point. The
    fill then has one body a pool, not one a point (2,505 on the mini world), whose rims are easier to keep."""
    by_id = {ln['id']: ln for ln in lines}
    up = {}
    for ln in lines:
        if ln['down'] >= 0:
            up.setdefault(ln['down'], []).append(ln['id'])
    for ln in lines:
        ln['bed'] = bed_along(H, sp, ln['pts'], ln['w'], origin)
        ln['nav'] = np.zeros(len(ln['pts']), bool)
        if MAX_TRENCH[0] > 0:
            ln['bank'] = bank_along(H, sp, ln['pts'], ln['w'], origin, wbt=ln.get('wbt'))
    raised = [0, 0.0]                   # (--river-max-trench: points raised, most raised m)
    bx = np.array([[b['x'], b['y']] for b in bridges]) if bridges else np.zeros((0, 2))
    # Navigable: from the mouths upstream, while the lowering stays within budget and no bridge is passed. Lines are
    # visited upstream from their downstream neighbour (s0 descending order = upstream first is reversed here).
    heads = []
    # (--water-one-surface: what is navigable was decided on the campaign's own courses -- water_surface.keep_navigation, whose
    # RIDGES and LOCAL_PASSED stand -- because a smoothed course is shorter, and the ridge pass measures metres along it)
    kept = any('nav_keep' in ln for ln in lines)
    if not kept:
        RIDGES[:] = []
        RIDGE_EXEMPTED[:] = []
        LOCAL_PASSED[:] = []
    order = sorted([ln for ln in lines if ln['sea']], key=lambda l: float(l['s'][-1]))

    for ln in order:
        if kept:
            if 'nav_keep' in ln:
                ln['nav'] = np.asarray(ln['nav_keep'], bool).copy()
                if ln['nav'].any() and not ln['nav'][0]:
                    k_ = int(np.argmax(ln['nav']))
                    heads.append((ln['id'], k_, 'kept from the campaign course', ln['pts'][k_]))
            continue
        if ln['kind'] != 'navigable':
            continue
        d = by_id.get(ln['down'])
        start_open = bool(ln['cut_open']) if 'cut_open' in ln else ln['mouth'] or (d is not None and bool(d['nav'][0])) or (NAV_RELINK[0] and ln['sea'] and (d is None or d['kind'] != 'navigable'))
        if not start_open:
            continue
        stop = None
        seg_ = None
        k = len(ln['pts']) - 1
        while k >= 0:                                    # from its downstream end upstream
            lower = float(ln['bed'][k]) - (sea - DEPTH)
            if lower > budget and LOCAL_BUDGET and lower <= budget_at(ln['pts'][k], budget):
                # (--river-local-budget: within a circle's budget -- navigable like a point within the global one)
                LOCAL_PASSED.append((ln['id'], k, float(ln['pts'][k][0]), float(ln['pts'][k][1]), lower))
            elif lower > budget:
                if RIDGE_PASS[0] > 0:
                    # (the ridge pass: the closed stretch k..e+1, and the bed back within budget at e)
                    e = k
                    while e >= 0 and float(ln['bed'][e]) - (sea - DEPTH) > budget:
                        e -= 1
                    if seg_ is None:
                        seg_ = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(ln['pts'], axis=0).T))]) if len(ln['pts']) > 1 else np.zeros(1)
                    over = float(np.max(ln['bed'][e + 1:k + 1])) - (sea - DEPTH) - budget
                    length = float(seg_[k] - seg_[e + 1])
                    ex_ = ridge_exemption(ln['pts'][e + 1:k + 1]) if RIDGE_EXCEPT and e >= 0 and over <= RIDGE_PASS[0] and length <= RIDGE_PASS[1] else ''
                    if ex_:
                        RIDGE_EXEMPTED.append((ex_, ln['id'], float(ln['pts'][k][0]), float(ln['pts'][k][1]), over + budget, length))
                    elif e >= 0 and over <= RIDGE_PASS[0] and length <= RIDGE_PASS[1]:
                        top = e + 1 + int(np.argmax(ln['bed'][e + 1:k + 1]))
                        RIDGES.append(dict(line=ln['id'], x=float(ln['pts'][top][0]), y=float(ln['pts'][top][1]),
                                           cut=float(ln['bed'][top]) - (sea - DEPTH), over=over, length=length))
                        ln['nav'][e + 1:k + 1] = True
                        k = e
                        continue
                stop = (k, f'lowering {lower:.0f} m')
                break
            if bridge_heads and len(bx) and np.hypot(*(bx - ln['pts'][k]).T).min() < BRIDGE_REACH:
                stop = (k, 'bridge')
                ln['nav'][k] = True
                break
            ln['nav'][k] = True
            k -= 1
        if stop:
            heads.append((ln['id'], stop[0], stop[1], ln['pts'][stop[0]]))
            ln['nav'][:stop[0]] = False
    # Upper reaches: W from the bed, then never rising downstream, through junctions (upstream lines first).
    for ln in lines:
        ln['W'] = ln['bed'] + POOL_DEPTH
    done = set()

    def finish(ln):
        if ln['id'] in done:
            return
        for u in up.get(ln['id'], []):
            finish(by_id[u])
        cap = min([float(by_id[u]['W'][-1]) for u in up.get(ln['id'], [])] or [np.inf])
        # Smoothed bed (about 200 m), then the closest never-rising surface: flat pools where the stitched ground dips.
        W = pava_down(smooth(ln['W'], max(1, int(200.0 / sp))))
        if MAX_TRENCH[0] > 0:
            # No deeper than MAX_TRENCH under the lower bank (build 62's A7_3 reach ran 20-25 m down a desert trench: the
            # never-rising fit lowers the water through a rise of the stitched ground). A raise lifts the water above it too,
            # so the surface still never rises downstream: a pool behind the rise, its drop at the foot a weir or fall.
            # (each point lifted at most TRENCH_RAISE over its own level; the planned levels never rise downstream, so neither
            # does the lift carried upstream exceed it)
            lo = np.minimum(ln['bank'] - MAX_TRENCH[0], W + TRENCH_RAISE)
            W2 = np.maximum.accumulate(np.maximum(W, lo)[::-1])[::-1]
            up_ = W2 - W
            raised[0] += int((up_ > 0.01).sum())
            raised[1] = max(raised[1], float(up_.max()) if up_.size else 0.0)
            W = W2.astype(np.float32)
        W = np.minimum(W, cap)
        W = np.maximum(W, sea)          # below the sea the global water is there anyway
        W[ln['nav']] = sea
        ln['W'] = W
        done.add(ln['id'])
    sys.setrecursionlimit(10000)
    for ln in lines:
        finish(ln)
    if UPLAND[0] > 0:
        # Upland reaches: a campaign-navigable line's closed points take one level per reach, from its downstream end
        # upstream, a new reach where the never-falling-upstream W stands STEP over the reach's level. Each level is the W
        # of its reach's lowest point, so no reach rises downstream and none stands over the plan's own surface; a tributary's
        # lowest reach stands at its own W, over its trunk's at the junction (finish's cap).
        for ln in lines:
            ln['up'] = (~ln['nav']) if ln['kind'] == 'navigable' else np.zeros(len(ln['pts']), bool)
            if not ln['up'].any():
                continue
            W = ln['W'].copy()
            L = None
            for k in range(len(W) - 1, -1, -1):
                if not ln['up'][k]:
                    L = None
                elif L is None or float(W[k]) - L > UPLAND[0]:
                    L = float(W[k])
                if L is not None:
                    W[k] = L
            ln['W'] = W
    if SLOPES[0]:
        # --river-slope-reaches (R-50 stage 3): the upper channels wide enough to hold their own level as one sloped surface, steps
        # only at real drops (water_slopes.surface); --river-pools leaves those points as they are.
        if ONE_SURFACE[0]:
            # (--water-one-surface, R-121 step B: the levels with rapids up to 6 % and every mouth down to the sea)
            import water_surface
            water_surface.levels(lines, sp, sea, channel_width, smooth, pava_down, log=log)
        else:
            import water_slopes
            water_slopes.surface(lines, sp, sea, channel_width, smooth, pava_down, log=log)
    # Pools and steps along each line (downstream order of points).
    reaches = []
    for ln in lines:
        pts, W, s = ln['pts'], ln['W'], ln['s']
        seg = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))]) if len(pts) > 1 else np.zeros(1)
        k0 = 0
        while k0 < len(pts):
            if ln['nav'][k0]:
                k1 = k0
                while k1 + 1 < len(pts) and ln['nav'][k1 + 1]:
                    k1 += 1
                reaches.append(dict(line=ln['id'], kind='navigable', W=sea, k0=k0, k1=k1, step=('', 0.0)))
                k0 = k1 + 1
                continue
            level = float(W[k0])
            k1 = k0
            upl = UPLAND[0] > 0 and bool(ln['up'][k0])
            if upl:
                # An upland reach: its points of one level, however long.
                while k1 + 1 < len(pts) and ln['up'][k1 + 1] and float(W[k1 + 1]) == level:
                    k1 += 1
            while not upl and k1 + 1 < len(pts) and not ln['nav'][k1 + 1] and level - float(W[k1 + 1]) < STEP_DROP \
                    and seg[k1 + 1] - seg[k0] < POOL_MAX:
                k1 += 1
            nxt = sea if k1 + 1 < len(pts) and ln['nav'][k1 + 1] else (float(W[k1 + 1]) if k1 + 1 < len(pts) else None)
            if nxt is None:
                d = by_id.get(ln['down'])
                nxt = float(d['W'][0]) if d is not None else level
            drop = max(0.0, level - nxt)
            if upl:
                kind = '' if drop < 0.05 else 'weir' if drop <= UPLAND[0] + 0.5 else 'fall'
            else:
                kind = '' if drop < 0.05 else 'rapid' if drop < 1.0 else 'weir' if drop <= 3.0 else 'fall'
            reaches.append(dict(line=ln['id'], kind='upland' if upl else 'pool', W=level, k0=k0, k1=k1, step=(kind, drop)))
            k0 = k1 + 1
    for i, r in enumerate(reaches):
        r['id'] = i
    if pools:
        for r in reaches:
            if r['kind'] == 'pool' and not (SLOPES[0] and bool(by_id[r['line']].get('slope', np.zeros(r['k0'] + 1, bool))[r['k0']])):
                W = by_id[r['line']]['W']
                W[r['k0']:r['k1'] + 1] = W[r['k1']]
                r['W'] = float(W[r['k1']])
    # Gate checks.
    bad_rise = sum(int((np.diff(ln['W']) > 1e-3).sum()) for ln in lines)
    bad_join = sum(1 for r in reaches if r['kind'] == 'navigable' and not by_id[r['line']]['sea'])
    nav_km = sum(float(np.hypot(*np.diff(by_id[r['line']]['pts'][r['k0']:r['k1'] + 1], axis=0).T).sum()) for r in reaches if r['kind'] == 'navigable') / 1000
    cut = np.concatenate([np.maximum(0.0, ln['bed'][ln['nav']] - (sea - DEPTH)) for ln in lines if ln['nav'].any()] or [np.zeros(1)])
    steps = [r['step'][0] for r in reaches if r['step'][0]]
    log(f'river plan: sea {sea:.1f} m, budget {budget:.0f} m; navigable {nav_km:.1f} km in '
        f'{sum(1 for r in reaches if r["kind"] == "navigable")} reaches, {len(heads)} heads of navigation '
        f'({sum(1 for h in heads if h[2] == "bridge")} at bridges); cut to the bed p50 {np.percentile(cut, 50):.1f} m, '
        f'p90 {np.percentile(cut, 90):.1f} m; {sum(1 for r in reaches if r["kind"] == "pool")} pools; steps: '
        f'{steps.count("rapid")} rapids, {steps.count("weir")} weirs, {steps.count("fall")} falls')
    if RIDGE_EXCEPT:
        hit_ = {e_[0] for e_ in RIDGE_EXEMPTED}
        idle_ = sorted(n_ for n_, *_ in RIDGE_EXCEPT if n_ not in hit_)
        log('river plan: --river-ridge-except: ' + ('; '.join(f'{n_} stopped line {l_} at ({x_:.0f},{y_:.0f}), {c_:.1f} m over {m_:.0f} m' for n_, l_, x_, y_, c_, m_ in RIDGE_EXEMPTED)
            or 'nothing stopped') + (f'; no pass at {idle_}' if idle_ else ''))
    if RIDGE_PASS[0] > 0:
        rc = sorted(RIDGES, key=lambda r: -r['cut'])
        log(f'river plan: --river-ridge-pass {RIDGE_PASS[0]:g},{RIDGE_PASS[1]:g}: {len(RIDGES)} ridges passed' +
            (f', cut max {rc[0]["cut"]:.1f} m, {sum(1 for r in rc if r["cut"] > 30)} over 30 m: ' +
             '; '.join(f'line {r["line"]} ({r["x"]:.0f},{r["y"]:.0f}) {r["cut"]:.1f} m over {r["length"]:.0f} m' for r in rc[:8]) if rc else ''))
    if UPLAND[0] > 0:
        ur = [r for r in reaches if r['kind'] == 'upland']
        up_km = sum(float(np.hypot(*np.diff(by_id[r['line']]['pts'][r['k0']:r['k1'] + 1], axis=0).T).sum()) for r in ur) / 1000
        up_cut = np.concatenate([np.maximum(0.0, ln['bed'][ln['up']] - (ln['W'][ln['up']] - NAV_DEPTH)) for ln in lines if ln['up'].any()] or [np.zeros(1)])
        log(f'river plan: upland (--river-upland {UPLAND[0]:g}) {up_km:.1f} km in {len(ur)} reaches, of them inland '
            f'{sum(1 for r in ur if not by_id[r["line"]]["sea"])}; steps {sum(1 for r in ur if r["step"][0] == "weir")} weirs, '
            f'{sum(1 for r in ur if r["step"][0] == "fall")} falls; cut to the bed p50 {np.percentile(up_cut, 50):.1f} m, '
            f'p90 {np.percentile(up_cut, 90):.1f} m, max {up_cut.max():.1f} m')
    log(f'gate: W rises downstream at {bad_rise} points (want 0); navigable reaches not joined to the sea {bad_join} (want 0)')
    if MAX_TRENCH[0] > 0:
        log(f'river plan: {raised[0]} points raised to at most {MAX_TRENCH[0]:g} m under their lower bank (most {raised[1]:.1f} m)')
    if WIDTH_FROM_MAP[0] > 0 or WIDTH_FROM_MAP[1] > 0:
        def q_(nav):
            ws_ = np.concatenate([ln['w'][ln['nav'] == nav] for ln in lines] or [np.zeros(0)])
            return '/'.join(f'{channel_width(np.percentile(ws_, p), nav):.0f}' for p in (10, 50, 90)) if ws_.size else '-'
        log(f'river plan: channels from the campaign band, navigable x{WIDTH_FROM_MAP[0]:g} ({q_(True)} m, p10/50/90), '
            f'upper x{WIDTH_FROM_MAP[1]:g} ({q_(False)} m); 0 = as before')
    return reaches, heads


NAV_DEPTH, UP_DEPTH = 5.0, 3.5      # m: navigable bed under the sea; an upper pool's bed under its water
BANK, BANK_H = 10.0, 1.0            # m: bank width and height over the water
# --river-floodplain (s5_natural_banks_plan.md part 1; bank_profile.py on War Sails' eight river_bt_* maps against build 62:
# native rises about 1 m in its first 10 m, then a floodplain at 2-8 deg, still 2-8 m up 25-50 m out; ours climbed straight
# from the 1 m bank at 18 deg, 8.7 m up at 25-50 m): between the bank and the 18 deg valley side a shelf FP_WIDTH x the
# channel's width (FP_MIN..FP_MAX m, never past the campaign band's edge) rising at FP_GRADE deg (FP_RISE_MIN..MAX m in all).
# Only ever lowering, as the carve always is: a valley floor already under the shelf stays as it is.
FLOODPLAIN = [False]
FP_WIDTH, FP_MIN, FP_MAX = 1.5, 20.0, 120.0
FP_GRADE = 3.0
FP_RISE_MIN, FP_RISE_MAX = 1.5, 5.0
# The land a valley side climbs back to: the highest ground within LAND_R m of a centreline point, plus the shelf's width
# (the shelf moves the side out by fw; with 120 m alone fp1's sides ended under the ground beyond and left a wall: the
# lowered ground's slope p90 went 18 -> 30 deg against rw0).
LAND_R = 120.0
MAX_SLOPE = math.tan(math.radians(18.0))
TILE = 48.0                         # m: local water plane tiles (upper reaches)
MAX_CUT = 25.0                      # m: deeper than this (a river into a stitched ridge) is left uncut
# --river-nav-cut (the coordinator, 2026-11-04; the user's rule 2026-11-01: campaign-sailable sails, valleys carved to sea level):
# a navigable point's window may be cut to the plan's own depth there -- the line's bed over the navigable bed (what the budget and
# the ridge pass accepted, up to 28 + 10 m) plus NAV_CUT_EXTRA -- not MAX_CUT. ridge_beds69.py: 6 of 7 ridges over 30 m stood 11.7-34.6 m
# over the planned bed on 69 (sills), and 68's log had 37,564 vertices needing more than MAX_CUT. Settlements' own ground and the roads
# (the lock) are still never cut.
NAV_CUT = [False]
NAV_CUT_EXTRA = 5.0
LOCK_SLOPE = 30.0                   # deg: the steepest bank a channel may cut down from a settlement's own ground


# --coast-grade R[,D] (S5 2026-11-16, coordinator-2): coast_fix's lifted flats graded -- campaign land under the sea is raised to
# sea + land_lift + R x min(1, d / D), d its distance (m) to campaign water (sea / river faces, the kept port ways), not to a flat
# sea + land_lift. V1's dry draw (chain4g): flats at the sea + 0.1 m beside the hideouts had the sea's waves washing over them, and
# the field's DRY cells cut that water in 8 m steps; graded, the shore is a terrain contour. (0, ...) = off.
COAST_GRADE = [0.0, 30.0]


def coast_grade_dist(water, sp, max_m):
    """Metres from each vertex to the nearest `water` vertex, up to max_m (beyond: max_m + sp): octagonal steps (4- and
    8-neighbour dilations alternated), no scipy."""
    d = np.where(water, 0.0, np.inf).astype(np.float32)
    cur = water.copy()
    k = int(np.ceil(max_m / sp)) + 1
    for i in range(1, k + 1):
        nxt = cur.copy()
        nxt[1:, :] |= cur[:-1, :]; nxt[:-1, :] |= cur[1:, :]; nxt[:, 1:] |= cur[:, :-1]; nxt[:, :-1] |= cur[:, 1:]
        if i % 2 == 0:
            nxt[1:, 1:] |= cur[:-1, :-1]; nxt[:-1, :-1] |= cur[1:, 1:]; nxt[1:, :-1] |= cur[:-1, 1:]; nxt[:-1, 1:] |= cur[1:, :-1]
        d[nxt & ~cur] = i * sp
        cur = nxt
    d[~np.isfinite(d)] = max_m + sp
    return d


def coast_fix(H, T, sea, lock=None, land_lift=0.4, sea_depth=1.5, log=print, keep=None, sp=None):
    """S3, the coastline where the campaign map has it (user: "the rivers and seas of Calradia in the right places"). In
    place on H, outside `lock` (settlements' own ground: harbours keep their scenes' water): campaign land under the
    sea -- inland 'sea' in low basins, the shore band where the stitched coast runs inland of the campaign's -- is raised
    to sea + land_lift; campaign sea standing over the sea is lowered to sea - sea_depth. Rivers (River, UnderBridge,
    NonNavigableRiver faces) are left to carve(). T: campaign face types (road_data.terrain_raster) on H's grid.
    keep (--coast-keep-port-ways, port_coast_keep.ways): sea ports' ways out -- never raised (the lift shut 7 of the shipped
    world's harbours behind a bar at the sea + 0.1 m)."""
    import road_data as rd
    tt = rd.TERRAIN
    sea_f = np.isin(T, [tt['CoastalSea'], tt['OpenSea']])
    river_f = np.isin(T, [tt['River'], tt['UnderBridge'], tt['NonNavigableRiver']])
    land_f = (T > 0) & ~sea_f & ~river_f
    free = np.ones(H.shape, bool) if lock is None else ~lock
    up = land_f & free & (H < sea)
    if keep is not None:
        log(f'coast: {int((up & keep).sum())} vertices of campaign land under the sea kept as water on sea ports\' ways out')
        up &= ~keep
    down = sea_f & free & (H > sea)
    a = H.dtype.type
    if COAST_GRADE[0] > 0 and sp:
        # (--coast-grade: the lifted flats rise from the campaign shore; never into a kept port way, never on locked ground)
        wet_ = sea_f | river_f | (keep if keep is not None else False)
        dist_ = coast_grade_dist(wet_, float(sp), COAST_GRADE[1])
        lift_ = land_lift + COAST_GRADE[0] * np.minimum(1.0, dist_ / max(COAST_GRADE[1], 1e-6))
        H[up] = (sea + lift_[up]).astype(H.dtype)
        log(f'coast: --coast-grade {COAST_GRADE[0]:g},{COAST_GRADE[1]:g} -- {int(up.sum())} lifted vertices graded, '
            f'{int((up & (dist_ >= COAST_GRADE[1])).sum())} at the full sea + {land_lift + COAST_GRADE[0] - 0.3:.2f} m')
    else:
        H[up] = a(sea + land_lift)
    H[down] = np.minimum(H[down], a(sea - sea_depth))
    log(f'coast: {int(up.sum())} vertices of campaign land raised out of the sea, {int(down.sum())} of campaign sea lowered into it')
    return int(up.sum()), int(down.sum())


def point_water(ln, k, sea):
    """A centreline point's (navigable width?, bed, water): navigable at the sea, NAV_DEPTH under it; an upland reach's
    (--river-upland) at its own level, as deep and as wide; an upper pool UP_DEPTH under its W."""
    if ln['nav'][k]:
        return True, sea - NAV_DEPTH, sea
    W = float(ln['W'][k])
    if UPLAND[0] > 0 and 'up' in ln and ln['up'][k]:
        return True, W - NAV_DEPTH, W
    return False, W - UP_DEPTH, W


def channel_width(wb, nav, wbt=None):
    """Water width from the campaign band width (user 2026-10-19: real medieval rivers, so bridges and fords matter):
    navigable 0.3 x band in 40..60 m, upper 0.25 x band in 12..45 m (were 50..150 and 25..80 m). WIDTH_FROM_MAP (coordinator
    2026-11-03, the rule: campaign-sized rivers): F x the band, at least 40 / 12 m; build 62 drew 0.13-0.15 of the band."""
    if (WIDTH_BATTLE[0] == 'all' or (WIDTH_BATTLE[0] == 'nav' and nav)) and wbt is not None and np.isfinite(wbt):
        return float(max(NAV_MIN_BATTLE if nav else 12.0, wbt))
    f = WIDTH_FROM_MAP[0] if nav else WIDTH_FROM_MAP[1]
    if f > 0:
        return float(max(40.0 if nav else 12.0, f * wb))
    return float(np.clip(0.3 * wb, 40.0, 60.0)) if nav else float(np.clip(0.25 * wb, 12.0, 45.0))


def bank_along(H, sp, pts, w, origin=(0.0, 0.0), out=20.0, wbt=None):
    """--river-max-trench: per centreline point the lower of its two banks' ground, `out` m beyond the channel's bank on each
    side (across the line's local direction)."""
    n0, n1 = H.shape
    res = np.empty(len(pts), np.float32)
    for k in range(len(pts)):
        a, b = pts[max(0, k - 2)], pts[min(len(pts) - 1, k + 2)]
        d = np.asarray(b, np.float64) - np.asarray(a, np.float64)
        L = float(np.hypot(*d))
        nx, ny = (-d[1] / L, d[0] / L) if L > 1e-6 else (1.0, 0.0)
        r = channel_width(w[k], False, None if wbt is None else wbt[k]) / 2 + BANK + out
        side = []
        for s in (1.0, -1.0):
            x, y = pts[k][0] + s * r * nx, pts[k][1] + s * r * ny
            i, j = int(round((y - origin[1]) / sp)), int(round((x - origin[0]) / sp))
            side.append(float(H[min(n0 - 1, max(0, i)), min(n1 - 1, max(0, j))]))
        res[k] = min(side)
    return res


def channel_mask(lines, shape, sp, origin=(0.0, 0.0), min_half=0.0, only_nav=False):
    """The planned channels (channel_width around each centreline point) on the height grid: bool, for finding the road
    crossings before carving (bridges.py)."""
    m = np.zeros(shape, bool)
    for ln in lines:
        if 'W' not in ln:
            continue
        wbt = ln.get('wbt')
        for k, ((x, y), wb, nav) in enumerate(zip(ln['pts'], ln['w'], ln['nav'])):
            if only_nav and not nav:
                continue
            h = max(channel_width(wb, point_water(ln, k, 0.0)[0], None if wbt is None else wbt[k]) / 2, min_half)
            r = int(h / sp) + 1
            i, j = int(round((y - origin[1]) / sp)), int(round((x - origin[0]) / sp))
            i0, i1, j0, j1 = max(0, i - r), min(shape[0], i + r + 1), max(0, j - r), min(shape[1], j + r + 1)
            if i0 >= i1 or j0 >= j1:
                continue
            ii, jj = np.mgrid[i0:i1, j0:j1]
            m[i0:i1, j0:j1] |= np.hypot(origin[1] + ii * sp - y, origin[0] + jj * sp - x) <= h
    return m


# --river-shelf-past-band (s5_banks70_proposal.md step 1; bank_vary.py on build 68): the shelf was capped inside the campaign band
# (wb / 2 - half - BANK), and since --river-width-from-map battle-nav a navigable channel (172-372 m) fills the band, so its
# shelf was 0 and the bank went from the 1 m lip into the 18 deg side: 4 of 6 navigable windows at 16-18 deg 10-50 m out, 10-14 m
# up at 25-50 m (native 2-8 m). With this on, the shelf may reach past the band, at least NAV_SHELF_MIN m beside navigable channels.
SHELF_PAST_BAND = [False]
NAV_SHELF_MIN = 40.0


def shelf(half, wb, nav=False):
    """--river-floodplain: (width, rise) m of the shelf beyond a channel of half width `half` in a campaign band wb m wide;
    (0, 0) when off. --river-shelf-past-band: no band cap, and at least NAV_SHELF_MIN m on navigable channels."""
    if not FLOODPLAIN[0] or GRADED[0]:
        return 0.0, 0.0
    if SHELF_PAST_BAND[0]:
        fw = float(np.clip(FP_WIDTH * 2 * half, FP_MIN, FP_MAX))
        if nav:
            fw = max(fw, NAV_SHELF_MIN)
    else:
        fw = max(0.0, min(float(np.clip(FP_WIDTH * 2 * half, FP_MIN, FP_MAX)), wb / 2 - half - BANK))
    return fw, (float(np.clip(fw * math.tan(math.radians(FP_GRADE)), FP_RISE_MIN, FP_RISE_MAX)) if fw > 0 else 0.0)


def bank_wander(ln, a=None):
    """--river-bank-wander: per point (nx, ny, mL, mR): the left normal and each side's half-width factor 1 + a * (0.6 sin(s/170 m)
    + 0.4 sin(s/63 m)), the phases fixed by the line id and side (the same world builds the same banks)."""
    a = BANK_WANDER[0] if a is None else a
    pts = np.asarray(ln['pts'], np.float64)
    n = len(pts)
    if n < 2:
        return np.zeros(n), np.ones(n), np.ones(n), np.ones(n)
    tx = np.gradient(pts[:, 0]); ty = np.gradient(pts[:, 1])
    tl = np.maximum(np.hypot(tx, ty), 1e-9)
    nx, ny = -ty / tl, tx / tl
    s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
    rng = np.random.default_rng(int(ln['id']) * 7919 + 17)
    ph = rng.uniform(0.0, 2 * math.pi, 4)
    def m(p1, p2):
        return 1.0 + a * (0.6 * np.sin(2 * math.pi * s / WANDER_WAVES[0] + p1) + 0.4 * np.sin(2 * math.pi * s / WANDER_WAVES[1] + p2))
    return nx, ny, m(ph[0], ph[1]), m(ph[2], ph[3])


GRADED = [False]         # --river-graded-banks (R-50 / R-121, the user 11-16: "way too angular and square"; coordinator-3:
                         # "graded banks, so rivers sit under their banks"): from the water's edge the ground rises at
                         # GRADED_G for GRADED_KNEE m, then steepens to MAX_SLOPE; no bank step, no flat shelf.
GRADED_G, GRADED_KNEE = math.tan(math.radians(8.5)), 25.0


def graded_rise(dd):
    """--river-graded-banks: the ground over the water at dd m past the water's edge (0 at the edge)."""
    dd = np.maximum(dd, 0.0)
    return GRADED_G * dd + (MAX_SLOPE - GRADED_G) * np.maximum(dd - GRADED_KNEE, 0.0)


def bank_z(d, half, bed, wat, top, fw=0.0, fr=0.0):
    """The carve's profile at d m from a centreline point: the channel to the water's edge, the bank up BANK_H over
    BANK m, the shelf (fw, fr: shelf()), then the valley side at MAX_SLOPE. carve and fine_ways share it.
    --river-graded-banks: the channel to the water's edge, then graded_rise (no bank step, no shelf)."""
    if GRADED[0]:
        return np.where(d <= half, bed + (wat - bed) * (np.minimum(d, half) / half) ** 2.5, wat + graded_rise(d - half))
    if fw > 0:
        return np.where(d <= half, bed + (wat - bed) * (d / half) ** 2.5,
                        np.where(d <= half + BANK, wat + BANK_H * (d - half) / BANK,
                                 np.where(d <= half + BANK + fw, top + fr * (d - half - BANK) / fw,
                                          top + fr + (d - half - BANK - fw) * MAX_SLOPE)))
    return np.where(d <= half, bed + (wat - bed) * (d / half) ** 2.5,
                    np.where(d <= half + BANK, wat + BANK_H * (d - half) / BANK, top + (d - half - BANK) * MAX_SLOPE))


def carve(lines, H, sp, sea, origin=(0.0, 0.0), lock=None, log=print):
    """V2b: the river channels into the world's heights H (in place; vertex (i, j) at origin + (j, i) x sp), only ever
    lowering, never under `lock` (settlements' own ground). Per centreline point: a channel of the plan's width -- the
    bed at sea - NAV_DEPTH on navigable reaches (the global sea fills it), W - UP_DEPTH on upper ones --, shelving
    sides, a bank BANK_H over the water, then back up to the land at most 18 degrees. Returns the per-vertex water
    level of the upper reaches (nan elsewhere) and stats."""
    n0, n1 = H.shape
    T = np.full(H.shape, np.inf, np.float32)          # carve target (min over points)
    T0 = np.full(H.shape, np.inf, np.float32) if FLOODPLAIN[0] else None     # the same without the shelf (the depth cap)
    Wl =np.full(H.shape, np.nan, np.float32)         # upper-reach water level where the channel is
    navm = np.zeros(H.shape, bool)
    upm = np.zeros(H.shape, bool) if UPLAND[0] > 0 else None   # upland channels (--river-upland: the ship level table's cells)
    # Flow (LOOKS_AT_60 row 15): per upper-channel vertex the nearest centreline point's downstream direction, surface
    # speed (m/s, from the bed slope) and foam (0..1: rapids, weirs, falls at the step ending a pool, fast water).
    FX = np.zeros(H.shape, np.float32); FY = np.zeros(H.shape, np.float32)
    FV = np.zeros(H.shape, np.float32); FF = np.zeros(H.shape, np.float32)
    FD = np.full(H.shape, np.inf, np.float32)
    CAP = np.full(H.shape, MAX_CUT, np.float32) if NAV_CUT[0] else None   # --river-nav-cut: the depth cap per vertex
    navwin = np.zeros(H.shape, bool) if NAV_CUT[0] else None             # (vertices in a navigable point's window)
    for ln in lines:
        if 'W' not in ln:
            continue
        flow = line_flow(ln)
        wander = bank_wander(ln) if BANK_WANDER[0] > 0 else None
        for k, ((x, y), wb, W, nav) in enumerate(zip(ln['pts'], ln['w'], ln['W'], ln['nav'])):
            if not np.isfinite(W):
                continue
            wide, bed, wat = point_water(ln, k, sea)
            half = channel_width(wb, wide, ln['wbt'][k] if 'wbt' in ln else None) / 2
            top = wat + BANK_H
            fw, fr = shelf(half, wb, nav)
            # Far enough out for the 18 degree bank to climb back to the land around (no cliff where it stops).
            lr = LAND_R + fw
            wj0, wj1 = max(0, int((x - origin[0] - lr) / sp)), min(n1, int((x - origin[0] + lr) / sp) + 2)
            wi0, wi1 = max(0, int((y - origin[1] - lr) / sp)), min(n0, int((y - origin[1] + lr) / sp) + 2)
            land = float(H[wi0:wi1, wj0:wj1].max()) if wi0 < wi1 and wj0 < wj1 else top
            reach = half + BANK + fw + float(np.clip((land - top - fr) / MAX_SLOPE, 30.0, 250.0))
            if GRADED[0]:
                reach += GRADED_KNEE        # (the gentler first stretch climbs slower: no step where the window stops)
            if wander is not None and not nav:
                reach *= max(float(wander[2][k]), float(wander[3][k]), 1.0)
            j0, j1 = max(0, int((x - origin[0] - reach) / sp)), min(n1, int((x - origin[0] + reach) / sp) + 2)
            i0, i1 = max(0, int((y - origin[1] - reach) / sp)), min(n0, int((y - origin[1] + reach) / sp) + 2)
            if j0 >= j1 or i0 >= i1:
                continue
            jj, ii = np.meshgrid(np.arange(j0, j1), np.arange(i0, i1))
            d = np.hypot(origin[0] + jj * sp - x, origin[1] + ii * sp - y)
            if wander is not None and not nav:
                # (--river-bank-wander: each side's profile stretched by its own factor, so the waterline sits at half x m)
                nxk, nyk, mL, mR = wander[0][k], wander[1][k], wander[2][k], wander[3][k]
                left = (origin[0] + jj * sp - x) * nxk + (origin[1] + ii * sp - y) * nyk >= 0
                d = d / np.where(left, mL, mR)
            z = bank_z(d, half, bed, wat, top, fw, fr)
            sub = T[i0:i1, j0:j1]
            np.minimum(sub, z.astype(np.float32), out=sub)
            if CAP is not None and nav and 'bed' in ln:
                # (--river-nav-cut: this point's window may be cut as deep as the plan cut its bed here, plus the bank and profile)
                # (the higher of the plan's bed -- bed_along, the ground beside the line -- and the point's own ground: line 36's ridge at
                # (24172,7599) has its bed 55.2 m but 65.4 m on the centreline, a hump the bed cap of 38.3 m left standing; carve69_replay.py)
                gi_, gj_ = min(n0 - 1, max(0, int(round((y - origin[1]) / sp)))), min(n1 - 1, max(0, int(round((x - origin[0]) / sp))))
                cap_k = max(MAX_CUT, max(float(ln['bed'][k]), float(H[gi_, gj_])) - (sea - DEPTH) + NAV_CUT_EXTRA)
                cs = CAP[i0:i1, j0:j1]
                np.maximum(cs, np.float32(cap_k), out=cs)
                navwin[i0:i1, j0:j1] = True
            if T0 is not None:
                # The point's carve without the shelf, as with --river-floodplain off (its land window and reach).
                wj0, wj1 = max(0, int((x - origin[0] - LAND_R) / sp)), min(n1, int((x - origin[0] + LAND_R) / sp) + 2)
                wi0, wi1 = max(0, int((y - origin[1] - LAND_R) / sp)), min(n0, int((y - origin[1] + LAND_R) / sp) + 2)
                land0 = float(H[wi0:wi1, wj0:wj1].max()) if wi0 < wi1 and wj0 < wj1 else top
                r0 = half + BANK + float(np.clip((land0 - top) / MAX_SLOPE, 30.0, 250.0))
                b0, b1 = max(0, int((x - origin[0] - r0) / sp)), min(n1, int((x - origin[0] + r0) / sp) + 2)
                a0, a1 = max(0, int((y - origin[1] - r0) / sp)), min(n0, int((y - origin[1] + r0) / sp) + 2)
                if b0 < b1 and a0 < a1:
                    jb, ia = np.meshgrid(np.arange(b0, b1), np.arange(a0, a1))
                    s0 = T0[a0:a1, b0:b1]
                    np.minimum(s0, bank_z(np.hypot(origin[0] + jb * sp - x, origin[1] + ia * sp - y), half, bed, wat, top).astype(np.float32), out=s0)
            inside = d <= half + 0.25 * BANK
            if nav:
                navm[i0:i1, j0:j1] |= inside
            else:
                if upm is not None and wide:
                    upm[i0:i1, j0:j1] |= inside
                w = Wl[i0:i1, j0:j1]
                w[inside] = np.where(np.isnan(w[inside]), W, np.fmin(w[inside], W))
                fd = FD[i0:i1, j0:j1]
                near = inside & (d < fd)
                if near.any():
                    fx, fy, fv, ff = flow[k]
                    fd[near] = d[near]
                    FX[i0:i1, j0:j1][near] = fx
                    FY[i0:i1, j0:j1][near] = fy
                    FV[i0:i1, j0:j1][near] = fv
                    FF[i0:i1, j0:j1][near] = ff
    # (--river-nav-cut: what the navigable windows want past MAX_CUT under the lock or its LOCK_SLOPE cone -- counted before the cone
    # raises T, or the hold is hidden: line 36's ridge in a settlement's own ground read "0 held" after it; carve69_replay.py)
    nav_held = None
    if CAP is not None:
        nav_want0 = np.isfinite(T) & (T < H) & navwin & (H - T > MAX_CUT)
        if lock is not None and lock.any():
            import settlements as stl
            cone0 = stl._cone(np.where(lock, H, -np.inf), math.tan(math.radians(LOCK_SLOPE)) * sp, False).astype(np.float32)
            nav_held = nav_want0 & (lock | (cone0 > T + 0.5))
        else:
            nav_held = np.zeros(H.shape, bool)
    if lock is not None and lock.any():
        # Never deeper than a LOCK_SLOPE bank down from a settlement's own ground: cut right beside it, a channel left a
        # one-vertex trench 15 m deep along Epicrotea's plateau (after-snaps 2026-10-19, (25440, 25770)).
        import settlements as stl
        cone = stl._cone(np.where(lock, H, -np.inf), math.tan(math.radians(LOCK_SLOPE)) * sp, False).astype(np.float32)
        T = np.maximum(T, cone)
        if T0 is not None:
            T0 = np.maximum(T0, cone)
    capv = CAP if CAP is not None else MAX_CUT   # (--river-nav-cut: per vertex; MAX_CUT everywhere else)
    if CAP is not None:
        want_ = np.isfinite(T) & (T < H) & navwin & (H - T > MAX_CUT)
        log(f'rivers: --river-nav-cut: {int(want_.sum())} vertices in navigable windows want a cut past MAX_CUT after the lock '
            f'(cap p50 {np.percentile(CAP[want_], 50) if want_.any() else MAX_CUT:.1f} m, max {CAP.max():.1f} m), '
            f'{int((want_ & (H - T > CAP)).sum())} of them deeper than their cap; {int(nav_held.sum())} held by the lock or its cone')
    free = np.isfinite(T) & (T < H) & (H - T <= capv)
    if T0 is not None:
        # The shelf lowers the valley side, so where the carve without it cut a vertex less than MAX_CUT deep, its own cut
        # can pass MAX_CUT and leave the vertex uncut: cwe_fp2, 2,900 vertices up to 25.0 m over cwe_rw0's, beside 755 of
        # the 1,073 lowered vertices steeper than 25 deg (a wall 24 m high, p50). There it cuts MAX_CUT deep instead.
        free0 = np.isfinite(T0) & (T0 < H) & (H - T0 <= capv) & ~free
        T = np.where(free0, np.maximum(T, H - capv), T)
        free |= free0
    if lock is not None:
        free &= ~lock
    if CUT_SPIKES[0]:
        deep = np.isfinite(T) & (T < H) & (H - T > capv)
        if lock is not None:
            deep &= ~lock
        spikes = 0
        # Only inside the channel itself (its water: the upper reaches' level or the navigable mask), never on the banks;
        # on rough ground the 25 m limit leaves bank vertices that pass any neighbour count (synthetic, 4 m noise: 9,775).
        chan = np.isfinite(Wl) | navm

        def at(f, di, dj):
            """f at (i + di, j + dj), False past the edge."""
            o = np.zeros_like(f)
            o[max(0, -di):f.shape[0] - max(0, di), max(0, -dj):f.shape[1] - max(0, dj)] = \
                f[max(0, di):f.shape[0] + min(0, di), max(0, dj):f.shape[1] + min(0, dj)]
            return o
        for _ in range(2):
            # Cut on opposite sides along 2 of the 4 axes, or 5 of 8 neighbours cut (a 2 x 2 block: V8_1's spike in the cwe_fp5
            # mini, 7 of 8 left it standing). The channel mask keeps the banks out: S1's ships63, '5 of 8' alone took bank
            # vertices (445 map-wide, a 12.7 m stair shoreline at V8_1, the bank eye's ground 29.8 -> 23.9 m).
            nb = sum(at(free, di, dj).astype(np.int8) for di in (-1, 0, 1) for dj in (-1, 0, 1) if di or dj)
            pairs = sum((at(free, di, dj) & at(free, -di, -dj)).astype(np.int8) for di, dj in ((0, 1), (1, 0), (1, 1), (1, -1)))
            add = deep & ~free & chan & ((pairs >= 2) | (nb >= 5))
            spikes += int(add.sum())
            free |= add
        log(f'rivers: {spikes} uncut vertices inside carved channels cut as spikes (--river-cut-spikes)')
    # The deepest the carve allows per vertex, for fine_ways (its own target is the profile again, uncapped).
    floor = (H - capv).astype(np.float32) if (FLOODPLAIN[0] or CUT_TAPER[0] > 0 or CAP is not None) else None
    if CUT_TAPER[0] > 0:
        # Every vertex the carve leaves standing (a cut over MAX_CUT, or past every point's reach: where the ground climbs
        # faster than MAX_SLOPE the side never meets it, a 22 m step in a 20 deg valley, synthetic) eases back: no deeper
        # than its cut neighbours' cut less MAX_CUT per B m, and no lower than an 18 deg ramp up from their carved surface
        # (so ground already under that ramp, a dip beside the river, stays as it is).
        import settlements as stl
        rest = ~free if lock is None else ~free & ~lock
        n_cap = int((free & (H - T > capv - 0.5)).sum())
        n_deep = int((rest & np.isfinite(T) & (T < H) & (H - T > capv)).sum())
        allow = np.minimum(np.maximum(stl._cone(np.where(free, H - T, -np.inf), MAX_CUT / CUT_TAPER[0] * sp, False), 0.0), capv)
        ramp = stl._cone(np.where(free, T, np.inf), MAX_SLOPE * sp, True)
        R = np.maximum(np.maximum(H - allow, np.minimum(H, ramp)), np.where(np.isfinite(T), np.minimum(T, H), -np.inf))
        tap = rest & (R < H - 0.05)
        T = np.where(tap, R, T)
        floor[tap] = R[tap]
        free |= tap
        log(f'rivers: {n_cap} vertices cut to MAX_CUT, {n_deep} needing more; {int(tap.sum())} uncut vertices eased back to the '
            f'ground over {CUT_TAPER[0]:.0f} m (--river-cut-taper; their cut p50 {np.percentile((H - R)[tap], 50) if tap.any() else 0:.1f} m, '
            f'max {(H - R)[tap].max() if tap.any() else 0:.1f} m)')
    if floor is not None:
        floor = np.where(free, floor, H).astype(np.float32)   # uncut ground: no fine cut either
    shelf_extra = shelf_held = None
    if SHELF_PAST_BAND[0] and T0 is not None:
        # What the shelf lowers beyond the carve without it (T0), and what it would have lowered under the lock (settlements'
        # own ground and the roads: never cut) -- the builder reports both against roads, settlements and bridges.
        base_ = np.minimum(T0, H)
        shelf_extra = free & (T < base_ - 0.05)
        shelf_held = (lock if lock is not None else np.zeros(H.shape, bool)) & np.isfinite(T) & (T < base_ - 0.05)
        log(f'rivers: --river-shelf-past-band: {int(shelf_extra.sum())} vertices lowered by the shelf beyond the carve without it '
            f'(p50 {np.percentile((base_ - T)[shelf_extra], 50) if shelf_extra.any() else 0:.1f} m more); {int(shelf_held.sum())} more '
            f'held by the lock (settlements, roads)')
    lowered = H - np.where(free, T, H)
    nav_deep = (free & (lowered > MAX_CUT)) if CAP is not None else None   # (--river-nav-cut: what it cut past MAX_CUT)
    H[free] = T[free]
    Wl[navm] = np.nan
    if lock is not None:
        Wl[lock] = np.nan
    cut = lowered[free]
    log(f'rivers: {int(free.sum())} vertices lowered (cut p50 {np.percentile(cut, 50) if cut.size else 0:.1f} m, p90 '
        f'{np.percentile(cut, 90) if cut.size else 0:.1f} m, max {cut.max() if cut.size else 0:.1f} m); navigable channel '
        f'{int(navm.sum()) * sp * sp / 1e6:.1f} km2, upper channel {int(np.isfinite(Wl).sum()) * sp * sp / 1e6:.1f} km2')
    FV[~np.isfinite(Wl)] = 0.0
    if upm is not None:
        upm &= ~navm & np.isfinite(Wl)
        log(f'rivers: upland channel {int(upm.sum()) * sp * sp / 1e6:.1f} km2 (--river-upland)')
    return Wl, dict(lowered=int(free.sum()), flow=(FX, FY, FV, FF), nav=navm, floor=floor, upland=upm, nav_deep=nav_deep, nav_held=nav_held,
                    shelf_extra=shelf_extra, shelf_held=shelf_held)


FLOW_V_MIN, FLOW_V_MAX = 0.25, 2.5   # m/s: surface speed range
FOAM_STEP = 0.3                      # m: a water drop at a point this big or more is a rapid (foam 0.5 + drop / 6)
FOAM_FAST = 1.4                      # m/s: water faster than this foams (to full at FOAM_FAST + 1)


def line_flow(ln):
    """Per centreline point (points run downstream): (dx, dy) the downstream unit direction, the surface speed from the
    bed slope over ~10 points (v = 0.25 + 12 sqrt(slope), clipped: a lowland pool at 1 m/km ~0.6 m/s, a mountain reach
    at 2% ~2 m/s), and foam from the water's own drop at the point (the step ending a pool: rapid, weir, fall) and speed."""
    pts = np.asarray(ln['pts'], np.float64)
    n = len(pts)
    d = np.zeros((n, 2))
    if n > 1:
        d[:-1] = pts[1:] - pts[:-1]
        d[-1] = d[-2]
    d /= np.maximum(np.hypot(d[:, 0], d[:, 1]), 1e-6)[:, None]
    seg = np.hypot(*np.diff(pts, axis=0).T) if n > 1 else np.zeros(0)
    s = np.concatenate([[0.0], np.cumsum(seg)])
    bed = np.asarray(ln.get('bed', np.zeros(n)), np.float64)
    W = np.asarray(ln['W'], np.float64)
    out = []
    for k in range(n):
        a, b = max(0, k - 5), min(n - 1, k + 5)
        slope = max(0.0, (bed[a] - bed[b]) / max(s[b] - s[a], 1.0)) if b > a else 0.0
        v = float(np.clip(FLOW_V_MIN + 12.0 * math.sqrt(slope), FLOW_V_MIN, FLOW_V_MAX))
        drop = (W[k] - W[k + 1]) if k + 1 < n and np.isfinite(W[k]) and np.isfinite(W[k + 1]) else 0.0
        foam = max(0.5 + drop / 6.0 if drop >= FOAM_STEP else 0.0, (v - FOAM_FAST) / 1.0)
        out.append((float(d[k, 0]), float(d[k, 1]), v, float(np.clip(foam, 0.0, 1.0))))
    return out


def plane_flow(planes, flow, sp, origin=(0.0, 0.0)):
    """Per water plane (cx, cy, sx, sy, z): (angle_deg, speed, foam) of the river under it -- the mean downstream
    direction and speed of the upper-channel vertices it covers, the foam their 90th percentile -- or None where no
    river flows (settlement water, lakes, pools a road cut off)."""
    FX, FY, FV, FF = flow
    n0, n1 = FV.shape
    out = []
    for cx, cy, sx, sy, z in planes:
        j0, j1 = max(0, int((cx - sx / 2 - origin[0]) / sp)), min(n1, int((cx + sx / 2 - origin[0]) / sp) + 1)
        i0, i1 = max(0, int((cy - sy / 2 - origin[1]) / sp)), min(n0, int((cy + sy / 2 - origin[1]) / sp) + 1)
        if j0 >= j1 or i0 >= i1:
            out.append(None)
            continue
        v = FV[i0:i1, j0:j1]
        m = v > 0
        if not m.any():
            out.append(None)
            continue
        fx, fy = float(FX[i0:i1, j0:j1][m].mean()), float(FY[i0:i1, j0:j1][m].mean())
        if math.hypot(fx, fy) < 0.2:          # directions cancel (a confluence or a loop under one plane): still
            out.append(None)
            continue
        out.append((math.degrees(math.atan2(fy, fx)) % 360.0, float(v[m].mean()), float(np.percentile(FF[i0:i1, j0:j1][m], 90))))
    return out


def flow_name(f):
    """The plane entity's name carrying its flow (RiverFlow.cs parses it): cwe_rflow_<angle deg>_<speed cm/s>_<foam %>."""
    return f'cwe_rflow_{int(round(f[0])) % 360:03d}_{int(round(f[1] * 100)):03d}_{int(round(f[2] * 100)):03d}'


def flow_arguments(f):
    """The water material's mesh arguments for a plane with flow f (water_shared_functions.rsh): argument = texture scale
    10, normal-map speed (native 0.13; faster water scrolls faster), shallow / deep levels as before; argument2 = detail
    scale 6, detail speed (the flow phase), flow-map frequency 0.14, foam power (native 0.09, up to 0.6 at rapids).
    The foam power has NO effect on screen: the native local water shader (watermap.rsh) never calls its compute_water_foam()
    (NATIVE_FINDINGS.md "Local water draws no foam", R-133). It stays as the record of the white-water estimate for our own
    river shader (R-133 step 5); a river's visible foam today is only water_fill's prt_shore_foam particles at falls."""
    if f is None:
        return '10.000, 0.130, 0.420, 0.900', '6.000, 0.180, 0.140, 0.090'
    _, v, foam = f
    return (f'10.000, {0.13 * (0.6 + 0.5 * v):.3f}, 0.420, 0.900',
            f'6.000, {0.18 * (0.6 + 0.5 * v):.3f}, 0.140, {0.09 + 0.51 * foam:.3f}')


def planes(Wl, H, sp, origin=(0.0, 0.0), tile=TILE):
    """Local water planes over the upper reaches' channels: tile x tile m squares holding channel vertices, at their
    lowest water level, kept only where the (carved) ground under them is not lower than the water outside the channel
    (no plane showing over dry land); merged into runs along x. [(cx, cy, sx, sy, z)] in scene coordinates."""
    k = max(1, int(round(tile / sp)))
    n0, n1 = Wl.shape
    out = []
    for i in range(0, n0 - 1, k):
        row = []
        for j in range(0, n1 - 1, k):
            w = Wl[i:i + k + 1, j:j + k + 1]
            if not np.isfinite(w).any():
                row.append(None)
                continue
            z = float(np.nanmin(w))
            g = H[i:i + k + 1, j:j + k + 1]
            dry_low = (~np.isfinite(w)) & (g < z - 0.05)
            row.append(z if dry_low.mean() <= 0.05 else None)
        j = 0
        while j < len(row):
            if row[j] is None:
                j += 1
                continue
            j1 = j
            while j1 + 1 < len(row) and row[j1 + 1] is not None and abs(row[j1 + 1] - row[j]) < 0.01:
                j1 += 1
            x0, x1 = origin[0] + j * k * sp, origin[0] + (j1 + 1) * k * sp
            y0, y1 = origin[1] + i * sp, origin[1] + (i + k) * sp
            out.append(((x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, row[j]))
            j = j1 + 1
    return out


def planes_xml(pl):
    """The river planes as one top-level group entity (scene coordinates)."""
    kids = ''.join(
        f'<game_entity prefab="water_plane"><transform position="{cx:.3f}, {cy:.3f}, {z:.3f}" rotation_euler="0.000, 0.000, 0.000" '
        f'scale="{sx:.3f}, {sy:.3f}, 1.000"/><physics shape=""><body_flags/></physics><components><meta_mesh_component>'
        '<mesh name="editor_plane_high" material="wat_canal_clear_2" argument="10.000, 0.130, 0.420, 0.900" '
        'argument2="6.000, 0.180, 0.140, 0.090"/></meta_mesh_component></components><scripts><script name="water_body">'
        '<variables><variable name="Water Prefab" value="Clear Puddle"/></variables></script></scripts>'
        '<tags><tag name="cwe_water"/></tags></game_entity>' for cx, cy, sx, sy, z in pl)
    return (f'<game_entity name="cwe_rivers" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')


SHIP_CELL = 2                        # height-grid vertices per ship level cell (25.4 m on the whole map: 2048 x 2048, 16 MB)


def write_ship_levels(path, level, upland, sp, log=print):
    """--river-upland: the water level ships float on (ShipLevelPatch.SetTable, ShipLevels.cs) per SHIP_CELL x SHIP_CELL
    cell, from the fill's own water (`level`, what is drawn, not the plan) on the upland channels, NaN elsewhere (native's
    level: the sea and its reaches keep their waves). A cell takes its centre vertex; NaN cells beside a set one take its
    level, twice (a hull's origin near the bank). Little-endian: 'CWSL', int32 1, float32 ox oy cell, int32 nx ny, then
    nx * ny float32 rows from (ox, oy), in scene metres."""
    import struct
    c = SHIP_CELL
    ny, nx = (level.shape[0] - 1) // c, (level.shape[1] - 1) // c
    vi, vj = np.arange(ny) * c + c // 2, np.arange(nx) * c + c // 2
    lv = level[np.ix_(vi, vj)].astype(np.float32)
    ok = upland[np.ix_(vi, vj)] & np.isfinite(lv)
    t = np.where(ok, lv, np.nan).astype(np.float32)
    n_set = int(ok.sum())
    for _ in range(2):
        p = np.pad(t, 1, constant_values=np.nan)
        nb = np.stack([p[1 + di:1 + di + ny, 1 + dj:1 + dj + nx] for di in (-1, 0, 1) for dj in (-1, 0, 1) if di or dj])
        fill = np.where(np.isfinite(nb), nb, np.inf).min(axis=0)
        t =np.where(np.isnan(t) & np.isfinite(fill), fill, t).astype(np.float32)
    with open(path, 'wb') as fh:
        fh.write(b'CWSL' + struct.pack('<i3f2i', 1, 0.0, 0.0, c * sp, nx, ny))
        fh.write(t.astype('<f4').tobytes())
    lv_set = t[np.isfinite(t)]
    log(f'ship levels: {nx} x {ny} cells of {c * sp:.1f} m, {n_set} on upland water (+{lv_set.size - n_set} bank cells), levels '
        + (f'{lv_set.min():.1f}..{lv_set.max():.1f} m' if lv_set.size else 'none') + f' -> {os.path.basename(path)}')


def write(reaches, lines, module_dir, scene):
    by_id = {ln['id']: ln for ln in lines}
    path = os.path.join(module_dir, f'native_river_reaches_{scene}.tsv')
    nl = chr(10)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        for r in reaches:
            ln = by_id[r['line']]
            pts = ' '.join(f'{x:.1f},{y:.1f}' for x, y in ln['pts'][r['k0']:r['k1'] + 1])
            fh.write(f"{r['id']}\t{r['line']}\t{r['kind']}\t{r['W']:.2f}\t{float(ln['s'][r['k0']]):.0f}\t{float(ln['s'][r['k1']]):.0f}\t"
                     f"{r['k0']}\t{r['k1']}\t{r['step'][0]}\t{r['step'][1]:.2f}\t{pts}{nl}")
    return path


if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--scene', default='cwe_naval_full')
    ap.add_argument('--budget', type=float, default=15.0)
    ap.add_argument('--size', type=float, default=16 * 3256.0)
    ap.add_argument('--cells', type=int, default=4096)
    ap.add_argument('--out', default=None)
    a = ap.parse_args()
    H, sp, sea = heights(a.module_dir, a.size, a.cells)
    lines, _ = river_data.network(a.game_modules, sp, a.cells)
    bridges = rd.bridge_sites(a.game_modules)
    reaches, heads = plan(lines, H, sp, sea, bridges, a.budget)
    out = a.out or a.module_dir
    print('wrote', write(reaches, lines, out, a.scene))
    for lid, k, why, p in heads[:40]:
        print(f'  head of navigation: line {lid} at ({p[0]:.0f},{p[1]:.0f}): {why}')
