"""Water that fills its bed (playtest 3, 2026-10-18: "the rivers and seas of Calradia should be in the right places").

The settlement planes (settlements.water_plane: 32 m tiles in each scene's frame, made before the roads and rivers
changed the ground) and the river planes (rivers.planes: 51 m tiles over the channel) read as disjoint flat
rectangles: tile edges over dry ground lower than the water, water strips at different heights side by side, ships
on dry ground. This replaces both, on the final terrain, as one pass:

Every water body has a level W, seeds (the vertices that must be under water: a settlement scene's own rivers, moats
and harbours; a river reach's channel) and a corridor it may fill (the settlement's own ground; the channel and a few
vertices beside it).
1. Flood: the vertices of the corridor lower than W that connect to the seeds. While the flood would run out of the
   corridor (lower ground just outside it), W drops to that ground: the water never stands higher than its own rim.
2. Bed: seeds are carved to W - depth (roads across them stay: a ford or causeway).
3. Planes: the flood's bounding box, split in halves until no box holds ground lower than W outside this body's
   flood, or any vertex of another body's flood. A plane's edge then lies only over ground at or above the water
   (hidden) or against its neighbour of the same body: no visible plane edges, no planes over dry ground.
Bodies are settlements first, then river reaches, and a river reach leaves a settlement's corridor to it.
"""
import math
from collections import deque

import numpy as np

MAX_DROP = 3.0       # m the level may come down to stay within its rim; more and the body is left out
MAX_SPAN = 48        # vertices: the largest plane side (~610 m)
LEVEE_MAX = 8.0      # m a settlement's levee may raise its rim (1 m left Epicrotea's harbour and its boats dry: its scene's
                     # channels leave its own ground onto a valley 6.6 m under the scene's water, after-snaps 2026-10-19)
MAX_CUT = 3.0        # m a seed may be carved; deeper and it is not water in the world (a scene whose water level is far off)
STEP_OK = 2.5        # m a body may stand over its neighbour's water (a reach's end against the next one) or a dip at its edge
PASSES = 6           # fill passes at most, until the kept bodies and their levels hold
RIVER_LEVEE_MAX = 3.0  # m a river reach's levee may raise a rim gap (--water-fill-river-levee)
BANK_SOFT = [False]    # --water-fill-banks: a river whose level came down gets its banks eased, not a one-vertex trench
BANK_RISE, BANK_SLOPE, BANK_RINGS = 1.0, 0.7, 5   # m over the water at the edge, rise per metre (35 deg), vertices out
BANK_CUT = 8.0         # m a bank vertex may come down at most (beside a real cliff the cliff stays)


def _flood(H, seeds, corridor, W):
    """Vertices of the corridor lower than W connected (4-neighbour) to the seeds, plus the seeds."""
    F = seeds.copy()
    ok = corridor & (H < W)
    q = deque(zip(*np.nonzero(seeds)))
    n0, n1 = H.shape
    while q:
        i, j = q.popleft()
        for a, b in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
            if 0 <= a < n0 and 0 <= b < n1 and ok[a, b] and not F[a, b]:
                F[a, b] = True
                q.append((a, b))
    return F


def _dilate(m, k=1):
    out = m.copy()
    for _ in range(k):
        g = out.copy()
        g[1:, :] |= out[:-1, :]; g[:-1, :] |= out[1:, :]; g[:, 1:] |= out[:, :-1]; g[:, :-1] |= out[:, 1:]
        g[1:, 1:] |= out[:-1, :-1]; g[:-1, :-1] |= out[1:, 1:]; g[1:, :-1] |= out[:-1, 1:]; g[:-1, 1:] |= out[1:, :-1]
        out = g
    return out


class Body:
    def __init__(self, name, W, depth, i0, j0, seeds, corridor, keep=None, levee=0):
        self.name, self.W0, self.W, self.depth, self.levee = name, W, W, depth, levee
        self.i0, self.j0 = i0, j0            # window origin in the height grid
        self.seeds, self.corridor = seeds, corridor
        self.keep = keep                     # vertices not to carve (roads)
        self.flood = None
        self.planes = []


def settle(body, Hw, others=None):
    """Steps 1 and 2 on the body's window of heights (in place). False when the body is dropped. others: per vertex the
    level of other bodies whose corridor holds it (-inf: none) -- a reach's end against the next reach downstream is a
    step, not a spill, while that reach's water stands at most STEP_OK under this one's."""
    W = body.W0
    # Seeds that stand far above the water are not water in the world (village_A2_3's scene counts its whole desert as
    # wet: 80 m pits on the first build). Too many of those and the body is not this world's water at all.
    # --water-monotone-floor: against the level the plan gave the reach, not a cap the monotone pass set (the first pass carves a
    # reach that settle brings down under its bed; a capped one at that same level was dropped: N4's reach_887, builds 64-66).
    # At most MAX_DROP over the cap, as settle itself brings a level down at most MAX_DROP: no deeper carve than any reach's.
    W_ref = min(getattr(body, 'W_plan', W), W + MAX_DROP) if MONOTONE_FLOOR[0] else W
    high = body.seeds & (Hw > W_ref - body.depth + MAX_CUT)
    if high.sum() > 0.5 * body.seeds.sum():
        return False
    body.seeds = body.seeds & ~high
    for _ in range(8):
        F = _flood(Hw, body.seeds, body.corridor, W)
        rim = _dilate(F) & ~body.corridor & (Hw < W)
        if others is not None:
            rim &= ~(others >= W - STEP_OK)
        if not rim.any():
            break
        # A gap no deeper than LEVEE_MAX (8 m; 1 m after playtest 3, when metre-high levees seemed to pop loose props
        # into the air -- the 2026-10-19 snaps check props and boats at the harbours again).
        if rim.sum() <= body.levee and float(W - Hw[rim].min()) <= (max(RIVER_LEVEE_MAX, RIVER_SILL[0]) if body.name.startswith('reach_') else LEVEE_MAX):
            # A short gap in the rim (a settlement's channel leaving its own ground): a low levee keeps the level, which
            # the scene's boats and docks were made for.
            lift = float(W - Hw[rim].min())
            if body.name.startswith('reach_') and lift > RIVER_LEVEE_MAX:
                body.sill = max(getattr(body, 'sill', 0.0), lift)   # (--water-river-sill: logged per fill)
            Hw[rim] = W + 0.15
            body.levees = getattr(body, 'levees', 0) + int(rim.sum())
            continue
        W = float(Hw[rim].min()) - 0.05
        if W < body.W0 - MAX_DROP:
            return False
    body.W = W
    carve = body.seeds & (Hw > W - body.depth)
    if body.keep is not None:
        carve &= ~body.keep
    Hw[carve] = W - body.depth
    body.flood = _flood(Hw, body.seeds, body.corridor, W)
    return True


def cover(body, Hw, foreign, above=None):
    """Step 3: rectangles [(i0, j0, i1, j1)] of window vertex indices (inclusive) covering the flood. above: the
    foreign vertices under a higher neighbour's water -- this body's planes may run under them, so the seam between
    two reaches has no dry strip under the higher one's edge."""
    F = body.flood
    above = np.zeros(Hw.shape, bool) if above is None else above
    bad = ((Hw < body.W) & ~F & ~above) | (foreign & ~above)
    ii, jj = np.nonzero(_dilate(F))
    if ii.size == 0:
        return []
    out = []
    stack = [(int(ii.min()), int(jj.min()), int(ii.max()), int(jj.max()))]
    n0, n1 = Hw.shape
    while stack:
        a0, b0, a1, b1 = stack.pop()
        a0, b0, a1, b1 = max(0, a0), max(0, b0), min(n0 - 1, a1), min(n1 - 1, b1)
        if a1 <= a0 or b1 <= b0:
            continue
        sub = F[a0:a1 + 1, b0:b1 + 1]
        if not sub.any():
            continue
        big = (a1 - a0) > MAX_SPAN or (b1 - b0) > MAX_SPAN
        if not big and not bad[a0:a1 + 1, b0:b1 + 1].any():
            out.append((a0, b0, a1, b1))
            continue
        if (a1 - a0) <= 1 and (b1 - b0) <= 1:
            # A single cell: kept as a sliver at a body's seam (water beside it) or over a shallow dip, never as a sheet
            # standing metres over dry ground (3,251 planes of the 19:22 build showed an edge up to 48 m in the air).
            dry = ((Hw < body.W) & ~F & ~foreign)[a0:a1 + 1, b0:b1 + 1]
            if not dry.any() or float(body.W - Hw[a0:a1 + 1, b0:b1 + 1][dry].min()) <= STEP_OK:
                out.append((a0, b0, a1, b1))
            continue
        if (a1 - a0) >= (b1 - b0):
            m = (a0 + a1) // 2
            stack += [(a0, b0, m, b1), (m, b0, a1, b1)]
        else:
            m = (b0 + b1) // 2
            stack += [(a0, b0, a1, m), (a0, m, a1, b1)]
    return merge(out, bad)


COVER_MAX = [False]    # --water-cover-max: the largest rectangles first (cover_max), not halving (cover)
MONOTONE = [False]     # --water-monotone: a river reach never settles higher than the reach above it (its planned neighbour)
MONOTONE_FLOOR = [False]  # --water-monotone-floor: no cap that puts more than half a reach's seeds out of reach of its water
                       # (N4's gorge, builds 64-66: reach_895 above spilled into reach_887's carved bed, the cap took 887 to 56.64
                       # under its own bed at 61.0, 887 was dropped and its cap stayed; 63's 381 x 178 m plane at 57.49 gone)
RIVER_SILL = [0.0]     # --water-river-sill M: a reach's rim gap of at most its levee vertices may be raised up to M m (not
                       # RIVER_LEVEE_MAX) -- a lake's outlet, its sill (A7_3's reach_76, builds 64-66: the outlet gully carved to the
                       # sea at 30.7 m, 11.5 m under the lake at 42.18, 10-17 rim vertices; the lake was dropped)
FLOORED = [0]          # (the caps --water-monotone-floor refused, per fill)


SKIRT = [False]        # --water-plane-skirt: a plane's edge where its bank rises over the water gets a one-cell strip to that bank
                       # vertex (skirt), so the waterline is the ground's own contour, not the 12.7 m grid's stair-steps (perf's R5a load, build 65)
SKIRT_ENDS = [0, 0, 0]  # per fill(): the strips' ends widened, refused (another body's vertex or low ground outside), strips dropped (one vertex, no end)
SLOPED = [False]       # --water-sloped: a run of stepping stream pools drawn as tilted sheets (sloped_sheets)
EXTRA_OTHERS = [None]  # (--river-slope-reaches, R-50) per vertex the level of water the fill doesn't own (the sloped channels, drawn by
                       # ribbons), -inf/NaN elsewhere: a body ending against it within STEP_OK is a step, not a spill (cwe_naval_hww's
                       # Rhotae port channel spilled into the ribbon channel's bed and lost its level). None = as before.
SLOPE_STEP = 3.0       # m: the largest step between two pools of one run
SLOPE_TILT = 22.0      # deg: the steepest sheet (native's tilted stream planes: p50 5.9, up to 24.6 in battle_terrain_biome_030)
SLOPE_WIDTH = 80.0     # m: a pool wider than this across the run keeps its flat planes (a broad river, not a stream)
SLOPE_MIN = 3          # pools a run needs
SHEETS = []            # the last fill's sheets: dict(cx, cy, z, length, width, yaw, pitch (rad), names)
FALLS = [False]        # --water-falls (WORLD_FINISH_LIST 11): a step over STEP_OK between two planes gets a tilted sheet across it
FALL_SHEETS = []       # falls()'s sheets: dict(cx, cy, z, length, width, yaw, pitch, drop) -- drawn always, nothing left out for them
FALL_PROPS = []        # falls()'s props: (kind, x, y, z, yaw, scale) -- 'foam' at a sheet's foot, 'sound' mid-step, 'waterfall' over FALL_WATERFALL m
FALL_FOAM = 4.0        # m: a fall this high or more gets foam along its foot (native prt_shore_foam)
FALL_WATERFALL = 8.0   # m: and this high, native's waterfall_a at its middle (scaled by its drop; WATERFALL_H m at scale 1)
WATERFALL_H = 41.2     # m: waterfall_a's top over its origin at scale 1 (meshdump 2026-11-04: x -22.3..22.2, y -18.8..23.1, z -11.6..41.2, a rock-and-water cliff 44 x 42 m; the origin goes at the lower water, scaled drop / WATERFALL_H all round)


def _simplify(P, tol):
    """Douglas-Peucker on a polyline [(x, y)]: the kept indices."""
    keep = {0, len(P) - 1}
    stack = [(0, len(P) - 1)]
    while stack:
        a, b = stack.pop()
        if b - a < 2:
            continue
        d = P[b] - P[a]
        n = math.hypot(*d)
        ds = (np.abs(d[0] * (P[a + 1:b, 1] - P[a, 1]) - d[1] * (P[a + 1:b, 0] - P[a, 0])) / n) if n > 1e-6 else \
            np.hypot(*(P[a + 1:b] - P[a]).T)
        k = int(np.argmax(ds))
        if ds[k] > tol:
            m = a + 1 + k
            keep.add(m)
            stack += [(a, m), (m, b)]
    return sorted(keep)


def sloped_sheets(kept, H, sp, log=print):
    """--water-sloped (the coordinator's decision on S1's build 63 cascade_EN9, castle_EN9's stream: 29 flat pools of 13 m
    squares stepping 0.1-7.6 m down a 4 deg valley, dry ground between them, upper squares over lower ones; native draws
    streams on a slope as tilted planes, p50 5.9 deg). A run: reaches touching one after another (each with one reach
    below and that one with one above), each step 0.05-SLOPE_STEP m, no pool wider than SLOPE_WIDTH across. Its pools'
    centroids, simplified to straight pieces, each become one tilted sheet from centroid to centroid (at their levels; the
    run's ends reach to its first and last pools' far edges), as wide as its pools across; the bed under a sheet is carved
    to the sheet less the pool's depth. The pools' flat planes stay in the fill's data (flood table, edges, boats) and the
    writers (xml, write_tsv) draw the sheets in their place. -> SHEETS."""
    SHEETS[:] = []
    reach = [b for b in kept if b.name.startswith('reach_')]
    pairs = reach_pairs(reach, flood=True)
    if not pairs:
        return
    down, up = {}, {}
    for hi, lo in pairs:
        down.setdefault(hi, []).append(lo)
        up.setdefault(lo, []).append(hi)
    geo = {}

    def g(k):
        if k not in geo:
            b = reach[k]
            ii, jj = np.nonzero(b.flood)
            geo[k] = np.column_stack([(b.j0 + jj) * sp, (b.i0 + ii) * sp]) if ii.size else np.zeros((0, 2))
        return geo[k]

    def narrow(k):
        P = g(k)
        if len(P) < 1:
            return False
        c = P - P.mean(0)
        ev = np.linalg.eigvalsh(np.cov(c.T)) if len(P) > 2 else np.array([0.0, 0.0])
        return 4.0 * math.sqrt(max(ev[0], 0.0)) <= SLOPE_WIDTH     # about the full width across its longer axis

    link = {}
    for hi, lo in pairs:
        st = reach[hi].W - reach[lo].W
        if len(down.get(hi, ())) == 1 and len(up.get(lo, ())) == 1 and 0.05 < st <= SLOPE_STEP and narrow(hi) and narrow(lo):
            link[hi] = lo
    heads = [k for k in link if k not in set(link.values())]
    n_runs = n_pools = carved = spill = 0
    tilts = []
    for h in heads:
        run = [h]
        while run[-1] in link:
            run.append(link[run[-1]])
        if len(run) < SLOPE_MIN:
            continue
        C = np.array([g(k).mean(0) for k in run])
        Wr = np.array([reach[k].W for k in run])
        width = max(float(np.max(np.hypot(*(g(k) - C[i]).T))) for i, k in enumerate(run)) * 2 + sp
        brk = _simplify(C, max(sp, width / 4))
        pieces = []
        for a, b in zip(brk[:-1], brk[1:]):
            d = C[b] - C[a]
            D = math.hypot(*d)
            if D < sp:
                continue
            u = d / D
            # The run's ends reach to the first / last pool's far edge along the piece.
            e0 = float(max(0.0, -np.min((g(run[a]) - C[a]) @ u))) if a == 0 else 0.0
            e1 = float(max(0.0, np.max((g(run[b]) - C[b]) @ u))) if b == len(run) - 1 else 0.0
            slope = (Wr[a] - Wr[b]) / D
            if math.degrees(math.atan(slope)) > SLOPE_TILT:
                pieces = None
                break
            pts = np.vstack([g(run[k]) for k in range(a, b + 1)])
            wd = float(np.max(np.abs((pts - C[a]) @ np.array([-u[1], u[0]])))) * 2 + sp
            L = D + e0 + e1
            mid = C[a] + u * (L / 2 - e0)
            zc = Wr[a] - slope * (L / 2 - e0)
            pieces.append(dict(cx=float(mid[0]), cy=float(mid[1]), z=float(zc), length=float(L), width=min(wd, SLOPE_WIDTH + sp),
                               yaw=math.atan2(u[1], u[0]), pitch=math.atan(slope), names=[reach[run[k]].name for k in range(a, b + 1)],
                               _u=u, _mid=mid, _slope=slope, _run=[run[k] for k in range(a, b + 1)]))
        if not pieces:
            continue
        for p in pieces:
            # The bed under the sheet: each pool's flood vertices no higher than the sheet there less the pool's depth.
            for k in p['_run']:
                b = reach[k]
                ii, jj = np.nonzero(b.flood)
                gi, gj = b.i0 + ii, b.j0 + jj
                s = p['z'] - ((np.column_stack([gj * sp, gi * sp]) - p['_mid']) @ p['_u']) * p['_slope']
                hv = H[gi, gj]
                low = hv > s - b.depth
                H[gi[low], gj[low]] = (s - b.depth)[low]
                carved += int(low.sum())
            # Ground under the sheet outside its pools (water where the pools had none): counted, not changed.
            c_, s_ = math.cos(p['yaw']), math.sin(p['yaw'])
            r = 0.5 * math.hypot(p['length'], p['width'])
            i0_, i1_ = max(0, int((p['cy'] - r) / sp)), min(H.shape[0], int((p['cy'] + r) / sp) + 2)
            j0_, j1_ = max(0, int((p['cx'] - r) / sp)), min(H.shape[1], int((p['cx'] + r) / sp) + 2)
            yy, xx = np.mgrid[i0_:i1_, j0_:j1_]
            lx = (xx * sp - p['cx']) * c_ + (yy * sp - p['cy']) * s_
            ly = -(xx * sp - p['cx']) * s_ + (yy * sp - p['cy']) * c_
            inside = (np.abs(lx) <= p['length'] / 2) & (np.abs(ly) <= p['width'] / 2)
            sz = p['z'] - lx * p['_slope']
            pool = np.zeros(inside.shape, bool)
            for k in p['_run']:
                b = reach[k]
                ii, jj = np.nonzero(b.flood)
                ok_ = (b.i0 + ii >= i0_) & (b.i0 + ii < i1_) & (b.j0 + jj >= j0_) & (b.j0 + jj < j1_)
                pool[b.i0 + ii[ok_] - i0_, b.j0 + jj[ok_] - j0_] = True
            spill += int((inside & ~pool & (H[i0_:i1_, j0_:j1_] < sz - 0.05)).sum())
            tilts.append(math.degrees(p['pitch']))
            SHEETS.append({k_: v_ for k_, v_ in p.items() if not k_.startswith('_')})
        n_runs += 1
        n_pools += len(run)
    log(f'water fill: --water-sloped: {n_runs} runs of {n_pools} pools drawn as {len(SHEETS)} tilted sheets'
        + (f' (tilt p50 {np.percentile(tilts, 50):.1f} deg, max {max(tilts):.1f})' if tilts else '')
        + f'; {carved} bed vertices carved under them; {spill} vertices under a sheet outside its pools (all sheets together)')


def reach_pairs(bodies, flood=False):
    """(upper, lower) index pairs of river reach bodies whose seeds touch (4-neighbour), upper = the higher planned level.
    flood: their floods instead (after fill: a reach's flood takes the next one's first column and fill trims its seeds)."""
    idx = [k for k, b in enumerate(bodies) if b.name.startswith('reach_')]
    if not idx:
        return []
    n0 = max(bodies[k].i0 + bodies[k].seeds.shape[0] for k in idx) + 1
    n1 = max(bodies[k].j0 + bodies[k].seeds.shape[1] for k in idx) + 1
    lab = np.full((n0, n1), -1, np.int32)
    for k in idx:
        b = bodies[k]
        w = lab[b.i0:b.i0 + b.seeds.shape[0], b.j0:b.j0 + b.seeds.shape[1]]
        w[(b.flood | b.seeds) if flood else b.seeds] = k
    pairs = set()
    for k in idx:
        b = bodies[k]
        m_ = (b.flood | b.seeds) if flood else b.seeds
        ring = _dilate(m_) & ~m_
        for o in np.unique(lab[b.i0:b.i0 + b.seeds.shape[0], b.j0:b.j0 + b.seeds.shape[1]][ring]):
            if o >= 0 and o != k:
                hi, lo = (k, int(o)) if bodies[k].W0 > bodies[o].W0 else (int(o), k)
                pairs.add((hi, lo))
    return sorted(pairs)


def cover_max(body, Hw, foreign, above=None):
    """--water-cover-max: cover's rectangles, the largest first. A rectangle may hold the same vertices cover's boxes may
    (no bad vertex); each pick is the largest unused one in the flood's box (sides at most MAX_SPAN), kept only if it puts
    a flood vertex under water that none did; the flood vertices no rectangle can reach get cover's single cells. S1's
    build 63 watermill: a straight line across village_B1_1's water where two of its planes meet, water 1 m deep on both
    sides (planes 500 / 501 share 369 m of a side but not all of it, so merge can't join them): fewer seams."""
    F = body.flood
    above = np.zeros(Hw.shape, bool) if above is None else above
    bad = ((Hw < body.W) & ~F & ~above) | (foreign & ~above)
    ii, jj = np.nonzero(_dilate(F))
    if ii.size == 0:
        return []
    r0, c0, r1, c1 = int(ii.min()), int(jj.min()), int(ii.max()), int(jj.max())
    f = F[r0:r1 + 1, c0:c1 + 1]
    bd = bad[r0:r1 + 1, c0:c1 + 1]
    n0, n1 = f.shape
    if n0 < 2 or n1 < 2:
        return cover(body, Hw, foreign, above)
    ok = ~(bd[:-1, :-1] | bd[1:, :-1] | bd[:-1, 1:] | bd[1:, 1:])      # quads (i, j): vertices i..i+1, j..j+1
    used = np.zeros(ok.shape, bool)
    cov = np.zeros(f.shape, bool)
    out = []
    while (f & ~cov).any():
        cand = ok & ~used
        if not cand.any():
            break
        h = np.zeros(cand.shape, np.int32)                 # the run of candidate quads up to (i, j) in its column, capped
        h[0] = cand[0]
        for i in range(1, cand.shape[0]):
            h[i] = np.where(cand[i], np.minimum(h[i - 1] + 1, MAX_SPAN), 0)
        best, at = 0, None
        m = h.copy()
        for wd in range(1, min(MAX_SPAN, cand.shape[1]) + 1):
            if wd > 1:
                m = np.minimum(m[:, :-1], h[:, wd - 1:])   # m[:, s]: the lowest run over columns s .. s + wd - 1
            if not m.size:
                break
            k = int(np.argmax(m))
            a = int(m.flat[k]) * wd
            if a > best:
                best, at = a, (k // m.shape[1], k % m.shape[1], int(m.flat[k]), wd)
        if at is None:
            break
        i, j, ht, wd = at
        q0, q1, p0, p1 = i - ht + 1, i, j, j + wd - 1           # quad rows q0..q1, quad cols p0..p1
        used[q0:q1 + 1, p0:p1 + 1] = True
        new = f[q0:q1 + 2, p0:p1 + 2] & ~cov[q0:q1 + 2, p0:p1 + 2]
        if new.any():
            cov[q0:q1 + 2, p0:p1 + 2] = True
            out.append((r0 + q0, c0 + p0, r0 + q1 + 1, c0 + p1 + 1))
    # The flood vertices left: cover's single cells (a sliver at a seam or over a shallow dip), on an unused quad.
    dry = (Hw < body.W) & ~F & ~foreign
    for vi, vj in zip(*np.nonzero(f & ~cov)):
        if cov[vi, vj]:
            continue
        for qi, qj in ((vi - 1, vj - 1), (vi - 1, vj), (vi, vj - 1), (vi, vj)):
            if not (0 <= qi < used.shape[0] and 0 <= qj < used.shape[1]) or used[qi, qj]:
                continue
            a0, b0 = r0 + qi, c0 + qj
            d_ = dry[a0:a0 + 2, b0:b0 + 2]
            if not d_.any() or float(body.W - Hw[a0:a0 + 2, b0:b0 + 2][d_].min()) <= STEP_OK:
                used[qi, qj] = True
                cov[qi:qi + 2, qj:qj + 2] = True
                out.append((a0, b0, a0 + 1, b0 + 1))
                break
    return merge(out, bad)


def skirts(rects, Hw, W, foreign, margin=0.05):
    """--water-plane-skirt: one-cell strips past a body's rectangles, along each side where the vertex just outside is bank
    (ground at or over the water, not another body's) and the side's own vertex is under the water: there the plane stopped a
    cell short of its waterline and showed the height grid's straight edge (stair-steps along every bank, perf's R5a load). The
    strip runs under the bank's ground, so the waterline is where the ground meets the level. Never past a low vertex (that would
    be a new open edge), nor where a rectangle of the body already is."""
    n0, n1 = Hw.shape
    cov = np.zeros(Hw.shape, bool)
    for a0, b0, a1, b1 in rects:
        cov[a0:a1 + 1, b0:b1 + 1] = True
    out = []

    def runs(mask):
        k, n = 0, len(mask)
        while k < n:
            if mask[k]:
                e = k
                while e + 1 < n and mask[e + 1]:
                    e += 1
                yield k, e
                k = e + 1
            else:
                k += 1
    for a0, b0, a1, b1 in rects:
        # (side's own row / column, the outside one, along which axis)
        for edge, outside, along in ((a1, a1 + 1, 'j'), (a0, a0 - 1, 'j'), (b1, b1 + 1, 'i'), (b0, b0 - 1, 'i')):
            if not (0 <= outside < (n0 if along == 'j' else n1)):
                continue
            idx = np.arange(b0, b1 + 1) if along == 'j' else np.arange(a0, a1 + 1)
            if along == 'j':
                hin, hout, fo, co = Hw[edge, idx], Hw[outside, idx], foreign[outside, idx], cov[outside, idx]
            else:
                hin, hout, fo, co = Hw[idx, edge], Hw[idx, outside], foreign[idx, outside], cov[idx, outside]
            ok = (hin < W - margin) & (hout >= W - margin) & ~fo & ~co
            # An end may go one vertex on only where its outside corner is this body's bank too: not another body's vertex
            # (two levels' planes would overlap there) nor low ground (a new open edge). The coordinator's review, 0470db2a.
            end_ok = (hout >= W - margin) & ~fo
            for s0, s1 in runs(ok):
                # a strip of at least one cell along the side (its ends one vertex on where the side allows)
                for k, inside in ((s0 - 1, s0 > 0), (s1 + 1, s1 + 1 < len(idx))):
                    if inside:
                        SKIRT_ENDS[0 if end_ok[k] else 1] += 1
                s0 = s0 - 1 if s0 > 0 and end_ok[s0 - 1] else s0
                s1 = s1 + 1 if s1 + 1 < len(idx) and end_ok[s1 + 1] else s1
                if s1 <= s0:
                    SKIRT_ENDS[2] += 1
                    continue
                c0, c1 = int(idx[s0]), int(idx[s1])
                lo, hi = min(edge, outside), max(edge, outside)
                out.append((lo, c0, hi, c1) if along == 'j' else (c0, lo, c1, hi))
    return out


def stair_edges(planes, H, sp, margin=0.05):
    """Where a plane stops a cell short of its waterline: its edge vertex under the water, the vertex just outside bank (over
    it) and under no plane at least that high -- the straight grid edge perf's R5a load saw along every bank, which open_edges
    does not count (it looks for low ground beyond). -> km."""
    n0, n1 = H.shape
    top = np.full(H.shape, -np.inf, np.float32)
    rects = []
    for cx, cy, sx, sy, z in planes:
        j0, j1 = int(round((cx - sx / 2) / sp)), int(round((cx + sx / 2) / sp))
        i0, i1 = int(round((cy - sy / 2) / sp)), int(round((cy + sy / 2) / sp))
        rects.append((i0, j0, i1, j1, z))
        w = top[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
        np.maximum(w, z, out=w)
    m = 0
    for i0, j0, i1, j1, z in rects:
        cols = np.arange(max(0, j0), min(n1, j1 + 1)); rows = np.arange(max(0, i0), min(n0, i1 + 1))
        for ei, ej, ri, rj in ((np.full(cols.size, i1), cols, np.full(cols.size, i1 + 1), cols), (np.full(cols.size, i0), cols, np.full(cols.size, i0 - 1), cols),
                               (rows, np.full(rows.size, j1), rows, np.full(rows.size, j1 + 1)), (rows, np.full(rows.size, j0), rows, np.full(rows.size, j0 - 1))):
            ok = (ri >= 0) & (ri < n0) & (rj >= 0) & (rj < n1) & (ei >= 0) & (ei < n0) & (ej >= 0) & (ej < n1)
            ei, ej, ri, rj = ei[ok], ej[ok], ri[ok], rj[ok]
            m += int(((H[ei, ej] < z - margin) & (H[ri, rj] >= z - margin) & (top[ri, rj] < z - margin)).sum())
    return m * sp / 1000.0


def merge(rects, bad):
    """Join neighbours that share a whole side when the union still holds no bad vertex (the halving leaves many
    small boxes along a shore that a single box could cover): fewer planes, same water."""
    rects = set(rects)
    changed = True
    while changed:
        changed = False
        by_row = {}
        for r in rects:
            by_row.setdefault((r[0], r[2]), []).append(r)
        by_col = {}
        for r in rects:
            by_col.setdefault((r[1], r[3]), []).append(r)
        for groups, key in ((by_row, lambda r: r[1]), (by_col, lambda r: r[0])):
            for rs in groups.values():
                rs.sort(key=key)
                k = 0
                while k + 1 < len(rs):
                    a, b = rs[k], rs[k + 1]
                    if a not in rects or b not in rects:
                        k += 1
                        continue
                    if groups is by_row and a[3] == b[1]:
                        u = (a[0], a[1], a[2], b[3])
                    elif groups is by_col and a[2] == b[0]:
                        u = (a[0], a[1], b[2], a[3])
                    else:
                        k += 1
                        continue
                    if (u[2] - u[0]) <= MAX_SPAN and (u[3] - u[1]) <= MAX_SPAN and not bad[u[0]:u[2] + 1, u[1]:u[3] + 1].any():
                        rects.discard(a); rects.discard(b); rects.add(u)
                        rs[k + 1] = u
                        changed = True
                    k += 1
    return sorted(rects)


def fill(H, sp, bodies, log=print, level_out=None, names_out=None):
    """Settle every body (in order; each later body treats the earlier floods as foreign), then cover each. Returns
    (planes [(cx, cy, sx, sy, z)] scene coordinates, deep mask (vertices over 0.8 m under water), names of the bodies
    kept); names_out (a list) gets each plane's body name (flood_table.py).
    A body may end against a neighbour's corridor without its level coming down (a reach's step to the next one) only
    while that neighbour's water stands within STEP_OK under it. The first pass takes every body at its own level; a
    neighbour can still be dropped, so the fill runs again with only the kept bodies, at their settled levels, until the
    kept set holds (a dropped reach left the reach above it ending in a sheet up to 12 m over the valley, 19:22 build)."""
    H0 = H.copy()
    SKIRT_ENDS[:] = [0, 0, 0]              # (a build fills twice, the first fill and the redo: each logs its own)
    FLOORED[0] = 0
    for b in bodies:
        b.sill = 0.0
        b.W_plan = getattr(b, 'W_plan', b.W0)   # (the plan's level: a cap lowers W0, never this; the redo keeps the first fill's)
    if EXTRA_OTHERS[0] is not None:
        # (the sloped channels are the ribbons' water: no body's corridor reaches into them past its own seeds, so no plane is
        # drawn over a ribbon -- cwe_naval_hww's field gate, 11-15: planes 1.2-2.5 m over the ribbon at (42487,15969), (22846,24027))
        rib = np.isfinite(EXTRA_OTHERS[0])
        for b in bodies:
            n0, n1 = b.seeds.shape
            b.corridor &= ~(rib[b.i0:b.i0 + n0, b.j0:b.j0 + n1] & ~b.seeds)
    start = [(b.seeds.copy(), b.corridor.copy()) for b in bodies]
    pairs = reach_pairs(bodies) if MONOTONE[0] else []
    capped = 0
    levels = prev_lv = None                # the kept bodies' levels and their water per vertex, from the pass before
    for attempt in range(PASSES):
        if attempt:
            H[...] = H0
            for b, (s, c) in zip(bodies, start):
                b.seeds, b.corridor, b.W, b.flood, b.levees = s.copy(), c.copy(), b.W0, None, 0
                b.sill = 0.0
        if prev_lv is None:
            # First pass: any other body's corridor at that body's own level.
            others = np.full(H.shape, -np.inf)
            for b in bodies:
                n0, n1 = b.seeds.shape
                w = others[b.i0:b.i0 + n0, b.j0:b.j0 + n1]
                np.maximum(w, np.where(b.corridor, b.W0, -np.inf), out=w)
        else:
            # Later passes: only where another body's water stood in the pass before, at its level -- a corridor
            # vertex nobody flooded is dry ground, and a step down onto it shows as a sheet in the air.
            others = prev_lv
        if EXTRA_OTHERS[0] is not None:
            others = np.maximum(others, np.where(np.isfinite(EXTRA_OTHERS[0]), EXTRA_OTHERS[0], -np.inf))
        claimed = np.zeros(H.shape, bool)
        claimed_lv = np.full(H.shape, -np.inf)   # the level of the water a claimed vertex is under
        owned = np.zeros(H.shape, bool)       # settlements' own ground: river reaches stay out of it
        kept = []
        dropped = carved_v = 0
        for b in bodies:
            n0, n1 = b.seeds.shape
            win = (slice(b.i0, b.i0 + n0), slice(b.j0, b.j0 + n1))
            b.seeds &= ~claimed[win] & ~owned[win]
            b.corridor &= ~claimed[win] & ~owned[win]
            if not b.seeds.any():
                continue
            before = H[win].copy()
            Hw = H[win]
            # (A vertex of this body's own corridor never counts as rim, so its own level in `others` does no harm.)
            if not settle(b, Hw, others=others[win]):
                H[win] = before
                dropped += 1
                continue
            carved_v += int((Hw < before - 1e-3).sum())
            claimed[win] |= b.flood
            cl = claimed_lv[win]
            cl[b.flood] = np.maximum(cl[b.flood], b.W)
            if b.levee and not b.name.startswith('reach_'):
                owned[win] |= b.corridor
            kept.append(b)
        now = {b.name: b.W for b in kept}
        # --water-monotone (S1's build 63 cascade_EN9: 3 of castle_EN9's 29 pools stood 0.85-2.35 m over the pool above them,
        # settle having brought the upper one down to its rim): the lower reach starts the next pass at most at the upper's.
        cap_ = 0
        for hi, lo in pairs:
            u, d = bodies[hi], bodies[lo]
            if u.name in now and d.name in now and now[d.name] > now[u.name] + 0.01 and d.W0 > now[u.name]:
                if MONOTONE_FLOOR[0]:
                    # (counted: caps that put the reach under its own uncarved bed, which settle then carves as for any reach
                    # brought down, instead of dropping it)
                    s0_ = start[lo][0]
                    n0_, n1_ = s0_.shape
                    hw0_ = H0[d.i0:d.i0 + n0_, d.j0:d.j0 + n1_]
                    if (s0_ & (hw0_ > now[u.name] - d.depth + MAX_CUT)).sum() > 0.5 * s0_.sum():
                        FLOORED[0] += 1
                d.W0 = now[u.name]
                cap_ += 1
        capped += cap_
        if not cap_ and levels is not None and set(now) == set(levels) and all(abs(now[k] - levels[k]) < 0.05 for k in now):
            break
        levels, prev_lv = now, claimed_lv
    if level_out is not None:
        level_out[...] = claimed_lv          # each kept body's water level over its flood (-inf: dry)
    if BANK_SOFT[0]:
        eased = 0
        H_settled = H.copy()                 # (a vertex beside two reaches still comes down BANK_CUT at most)
        for b in kept:
            if not b.name.startswith('reach_') or b.W0 - b.W < 1.0:
                continue
            n0, n1 = b.seeds.shape
            win = (slice(b.i0, b.i0 + n0), slice(b.j0, b.j0 + n1))
            Hw = H[win]
            off = claimed[win] | owned[win]
            if b.keep is not None:
                off = off | b.keep
            ring = b.flood
            for k in range(1, BANK_RINGS + 1):
                out = _dilate(ring) & ~ring
                lim = b.W + BANK_RISE + BANK_SLOPE * sp * (k - 1)
                low = out & ~off & (Hw > lim)
                Hw[low] = np.maximum(lim, H_settled[win][low] - BANK_CUT)
                eased += int(low.sum())
                ring = ring | out
        log(f'water fill: {eased} bank vertices eased')
    planes = []
    deep = np.zeros(H.shape, bool)
    for b in kept:
        n0, n1 = b.seeds.shape
        win = (slice(b.i0, b.i0 + n0), slice(b.j0, b.j0 + n1))
        Hw = H[win]
        foreign = claimed[win] & ~b.flood
        rects_ = (cover_max if COVER_MAX[0] else cover)(b, Hw, foreign, foreign & (claimed_lv[win] >= b.W))
        if SKIRT[0]:
            # The strips, then joined with the body's rectangles where the union covers no low ground of its own or another
            # body's (a synthetic bowl: 30 rectangles + 64 strips -> 20 planes, its 1.2 km of stair-steps to 0, no open edge).
            rects_ = rects_ + skirts(rects_, Hw, b.W, foreign)
            cov_ = np.zeros(Hw.shape, bool)
            for a0, b0, a1, b1 in rects_:
                cov_[a0:a1 + 1, b0:b1 + 1] = True
            rects_ = merge(rects_, ((Hw < b.W - 0.05) | foreign) & ~cov_)
        for a0, b0, a1, b1 in rects_:
            x0, x1 = (b.j0 + b0) * sp, (b.j0 + b1) * sp
            y0, y1 = (b.i0 + a0) * sp, (b.i0 + a1) * sp
            planes.append(((x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, b.W))
            if names_out is not None:
                names_out.append(b.name)
        deep[win] |= b.flood & (Hw < b.W - 0.8)
    if SKIRT[0]:
        log(f'water fill: --water-plane-skirt: strip ends {SKIRT_ENDS[0]} widened, {SKIRT_ENDS[1]} kept short (another body\'s vertex '
            f'or low ground at the outside corner), {SKIRT_ENDS[2]} one-vertex strips dropped')
    if MONOTONE_FLOOR[0] or RIVER_SILL[0] > RIVER_LEVEE_MAX:
        sills = sorted((b.sill for b in kept if getattr(b, 'sill', 0.0) > 0), reverse=True)
        log(f'water fill: --water-monotone-floor: {FLOORED[0]} caps under a reach\'s own bed, carved as settled (not dropped); '
            f'--water-river-sill {RIVER_SILL[0]:g}: {len(sills)} kept reaches hold their level on a sill over {RIVER_LEVEE_MAX:g} m'
            + (f' (highest ' + ', '.join(f'{v:.1f}' for v in sills[:6]) + ' m)' if sills else ''))
    if SLOPED[0]:
        sloped_sheets(kept, H, sp, log=log)
    lowered = [b for b in kept if b.W < b.W0 - 0.01]
    levees = sum(getattr(b, 'levees', 0) for b in kept)
    if MONOTONE[0]:
        rise = sum(1 for hi, lo in pairs if bodies[hi].name in {b.name for b in kept} and bodies[lo].name in {b.name for b in kept}
                   and bodies[lo].W > bodies[hi].W + 0.01)
        log(f'water fill: {len(pairs)} touching reach pairs; {capped} lower reaches capped at the reach above (--water-monotone); {rise} still higher')
    log(f'water fill: {levees} levee vertices; {len(kept)} bodies ({dropped} left out: their rim is more than {MAX_DROP:.0f} m below their level), '
        f'{len(planes)} planes, {carved_v} bed vertices carved, {len(lowered)} levels brought down to their rim '
        f'(median {np.median([b.W0 - b.W for b in lowered]) if lowered else 0:.2f} m)')
    return planes, deep, {b.name for b in kept}


def settlement_bodies(towns, H, sp, cx0=0.0, cy0=0.0, road_mask=None):
    """A body per inland settlement with its own water (settlements.water_plane's rule): seeds are its scene's shallow
    wet ground outside the walls, the corridor its own ground."""
    out = []
    for t in towns:
        if getattr(t, 'water', None) is None or t.water < -50 or getattr(t, 'coastal', False) or \
                (t.kind in ('hideout', 'port') and getattr(t, 'river_level', None) is None):   # (a river port: --port-river-level)
            continue
        r = getattr(t, 'outer', t.radius) + 10.0
        i0 = max(0, int((t.world[1] - cy0 - r) / sp)); i1 = min(H.shape[0], int((t.world[1] - cy0 + r) / sp) + 2)
        j0 = max(0, int((t.world[0] - cx0 - r) / sp)); j1 = min(H.shape[1], int((t.world[0] - cx0 + r) / sp) + 2)
        if i0 >= i1 or j0 >= j1:
            continue
        wy, wx = np.mgrid[i0:i1, j0:j1] * sp
        sx, sy = t.to_scene(wx + cx0, wy + cy0)
        dc = np.hypot(sx - t.center[0], sy - t.center[1])
        own = dc <= t.outer_at_scene(sx, sy)
        if not own.any():
            continue
        sh = t.scene_height_robust(sx, sy)
        seeds = own & (sh < t.water) & (sh > t.water - 10.0) & (dc > t.radius - 30.0)
        if seeds.sum() < 2:
            continue
        keep = road_mask[i0:i1, j0:j1] if road_mask is not None else None
        out.append(Body(t.id, float(t.water + t.dz), 1.0, i0, j0, seeds, own, keep, levee=80))
    return out


def river_bodies(Wl, sp, road_mask=None, reach=1):
    """A body per river reach: Wl's vertices at one level that connect (the reaches of rivers.plan), its corridor the
    channel and `reach` vertices beside it."""
    fin = np.isfinite(Wl)
    if not fin.any():
        return []
    levels = np.where(fin, np.round(Wl, 2), np.nan)
    seen = np.zeros(Wl.shape, bool)
    out = []
    n0, n1 = Wl.shape
    for i, j in zip(*np.nonzero(fin)):
        if seen[i, j]:
            continue
        lv = levels[i, j]
        comp = [(i, j)]
        seen[i, j] = True
        q = deque(comp)
        while q:
            a, b = q.popleft()
            for c, d in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                if 0 <= c < n0 and 0 <= d < n1 and not seen[c, d] and fin[c, d] and levels[c, d] == lv:
                    seen[c, d] = True
                    q.append((c, d))
                    comp.append((c, d))
        ci = np.array([p[0] for p in comp]); cj = np.array([p[1] for p in comp])
        i0, i1 = max(0, ci.min() - reach - 2), min(n0, ci.max() + reach + 3)
        j0, j1 = max(0, cj.min() - reach - 2), min(n1, cj.max() + reach + 3)
        seeds = np.zeros((i1 - i0, j1 - j0), bool)
        seeds[ci - i0, cj - j0] = True
        keep = road_mask[i0:i1, j0:j1] if road_mask is not None else None
        out.append(Body(f'reach_{len(out)}', float(lv), 0.8, i0, j0, seeds, _dilate(seeds, reach), keep))
    return out


def drop_over_sea(planes, H, sp, sea, cx0=0.0, cy0=0.0, rise=0.3, share=0.5, names=None, whole_body=False):
    """The planes without those standing over the sea: surface more than `rise` m above the sea level where more than
    `share` of the terrain under them is below it (a river mouth's or channel's last reach, levelled up to its rim: a
    second water layer at a ship's deck height over the real sea, user's naval run on build 31). Returns (kept, dropped);
    names (fill's names_out) is cut to the kept planes in place. whole_body: a body that loses a plane loses them all (what
    stayed of one hung over the sea with an open edge: 32.3 m beside castle_village_N6_2, 5.4 m above the sea, builds 57 and 59)."""
    kept, dropped, kept_names = [], 0, []
    over = [False] * len(planes)
    for k, pl in enumerate(planes):
        cx, cy, sx, sy, z = pl
        i0, i1 = max(0, int((cy - cy0 - sy / 2) / sp)), min(H.shape[0] - 1, int((cy - cy0 + sy / 2) / sp) + 1)
        j0, j1 = max(0, int((cx - cx0 - sx / 2) / sp)), min(H.shape[1] - 1, int((cx - cx0 + sx / 2) / sp) + 1)
        blk = H[i0:i1 + 1, j0:j1 + 1]
        over[k] = bool(z > sea + rise and blk.size and float((blk < sea).mean()) > share)
    gone = {names[k] for k, o in enumerate(over) if o} if whole_body and names is not None else set()
    for k, pl in enumerate(planes):
        if over[k] or (gone and names[k] in gone):
            dropped += 1
            continue
        kept.append(pl)
        if names is not None:
            kept_names.append(names[k])
    if names is not None:
        names[:] = kept_names
    return kept, dropped


def road_water(H, sp, planes, road_lines, tiers, cap, lock=None, skip=None, log=print):
    """Roads out of deep water (--road-water-cap): each road's vertices (the 3 x 3 the fill's road mask keeps) under a plane
    are raised so T2 and T3 wade at most cap m and T1 stays dry (0.15 m over the water). Only ever raises; never a settlement's
    own ground (lock) or a bridge's span (skip: {road index: [(k0, k1)]}, the channel under the deck). Planes are in H's frame."""
    W = np.full(H.shape, -np.inf, np.float32)
    n0, n1 = H.shape
    for cx, cy, sx, sy, z in planes:
        i0, i1 = max(0, int(math.ceil((cy - sy / 2) / sp))), min(n0 - 1, int((cy + sy / 2) / sp))
        j0, j1 = max(0, int(math.ceil((cx - sx / 2) / sp))), min(n1 - 1, int((cx + sx / 2) / sp))
        if i0 <= i1 and j0 <= j1:
            W[i0:i1 + 1, j0:j1 + 1] = np.maximum(W[i0:i1 + 1, j0:j1 + 1], z)
    raised, left, worst = 0, 0, 0.0
    for si, ln in enumerate(road_lines):
        p = np.asarray(ln, dtype=np.float64)
        if len(p) < 2:
            continue
        for k0, k1 in sorted((skip or {}).get(si, ()), reverse=True):
            p = np.concatenate([p[:k0], p[k1 + 1:]])
        if len(p) == 0:
            continue
        over = 0.15 if tiers[si] == 1 else -cap
        ii = np.round(p[:, 1] / sp).astype(int)
        jj = np.round(p[:, 0] / sp).astype(int)
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                a, b = np.clip(ii + di, 0, n0 - 1), np.clip(jj + dj, 0, n1 - 1)
                t = W[a, b] + over
                low = np.isfinite(t) & (H[a, b] < t)
                if lock is not None:
                    left += int((low & lock[a, b]).sum())
                    low &= ~lock[a, b]
                if low.any():
                    worst = max(worst, float((t[low] - H[a[low], b[low]]).max()))
                    raised += int(low.sum())
                    H[a[low], b[low]] = t[low]
    log(f'road water: {raised} road vertices raised (largest {worst:.2f} m), T2 and T3 wade at most {cap:g} m, T1 dry; {left} left on settlement ground')
    return raised


def falls(planes, H, sp, names=None, log=print, margin=0.05):
    """--water-falls (WORLD_FINISH_LIST 11; native draws a river step as a tilted sheet, p90 17 deg, and a waterfall_a at cliffs,
    falls_census.py): on the planes as finished, every plane edge whose outside vertex lies under a lower plane's water more
    than STEP_OK down (a fall: build 66's fill with 67's flags has 72, 2.72 km, drops p50 3.8 m, max 9.9 m) gets a sheet across
    the one cell between the edge and that water: from the upper level at the edge to the lower level at the outside vertex,
    pitch atan(drop / sp), as wide as the edge's run of such vertices (split where the lower level moves 0.5 m). Props: foam
    along the foot of a fall of FALL_FOAM m or more (one a cell), a river sound mid-step, a waterfall_a over FALL_WATERFALL m.
    -> FALL_SHEETS, FALL_PROPS (both drawn by write_tsv / xml; the planes are unchanged)."""
    FALL_SHEETS[:] = []
    FALL_PROPS[:] = []
    n0, n1 = H.shape
    top = np.full(H.shape, -np.inf, np.float32)
    rects = []
    for cx, cy, sx, sy, z in planes:
        j0, j1 = int(round((cx - sx / 2) / sp)), int(round((cx + sx / 2) / sp))
        i0, i1 = int(round((cy - sy / 2) / sp)), int(round((cy + sy / 2) / sp))
        rects.append((i0, j0, i1, j1, z))
        w = top[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
        np.maximum(w, z, out=w)
    drops, runs = [], []
    for i0, j0, i1, j1, z in rects:
        # each side: (the edge's own row / column, the outside one, the outward direction, along which axis)
        for edge, out_, d, along in ((i1, i1 + 1, (0.0, 1.0), 'j'), (i0, i0 - 1, (0.0, -1.0), 'j'),
                                     (j1, j1 + 1, (1.0, 0.0), 'i'), (j0, j0 - 1, (-1.0, 0.0), 'i')):
            if not (0 <= out_ < (n0 if along == 'j' else n1)) or not (0 <= edge < (n0 if along == 'j' else n1)):
                continue
            idx = np.arange(max(0, j0), min(n1, j1 + 1)) if along == 'j' else np.arange(max(0, i0), min(n0, i1 + 1))
            if along == 'j':
                hin, hout, t = H[edge, idx], H[out_, idx], top[out_, idx]
            else:
                hin, hout, t = H[idx, edge], H[idx, out_], top[idx, out_]
            # The outside vertex must lie under the LOWER water (t), not just under this one: the planes' rectangles reach over
            # their banks, so top[] covers dry bank vertices too, and build 68 drew 50 of its 114 sheets down to water that
            # the bank hid. The fine ground stood +1..+10 m over the lower water at their feet (falls_buried.py; look68 fall_2).
            f = (hout < t - margin) & np.isfinite(t) & (z - t > STEP_OK) & (hin < z - margin)
            k = 0
            while k < len(idx):
                if not f[k]:
                    k += 1
                    continue
                e = k
                while e + 1 < len(idx) and f[e + 1] and abs(float(t[e + 1]) - float(t[k])) <= 0.5:
                    e += 1
                runs.append(dict(d=d, along=along, line=edge, out=out_, a0=int(idx[k]), a1=int(idx[e]), z=float(z),
                                 lo=float(np.median(t[k:e + 1]))))
                k = e + 1
    # One sheet a step: runs on one line facing one way, at one upper and lower level, that touch or overlap (a body cut into
    # several rectangles gave each its own run along the same edge) are merged.
    runs.sort(key=lambda r: (r['d'], r['line'], round(r['z'], 1), round(r['lo'], 0), r['a0']))
    merged = []
    for r in runs:
        m = merged[-1] if merged else None
        if m and m['d'] == r['d'] and m['line'] == r['line'] and abs(m['z'] - r['z']) <= 0.1 and abs(m['lo'] - r['lo']) <= 0.5 \
                and r['a0'] <= m['a1'] + 1:
            m['a1'] = max(m['a1'], r['a1'])
            m['lo'] = min(m['lo'], r['lo'])
        else:
            merged.append(dict(r))
    for r in merged:
        d, along, edge, out_, z, lo = r['d'], r['along'], r['line'], r['out'], r['z'], r['lo']
        drop = z - lo
        pitch = math.atan(drop / sp)
        a0, a1 = float(r['a0']), float(r['a1'])
        mid = (a0 + a1) / 2.0
        width = (a1 - a0) * sp + sp           # (the run's vertices and half a cell past each end)
        if along == 'j':
            cx, cy = mid * sp, (edge + out_) / 2.0 * sp
        else:
            cx, cy = (edge + out_) / 2.0 * sp, mid * sp
        yaw = math.atan2(d[1], d[0])
        FALL_SHEETS.append(dict(cx=cx, cy=cy, z=(z + lo) / 2.0, length=sp / math.cos(pitch), width=width, yaw=yaw,
                                pitch=pitch, drop=drop))
        drops.append(drop)
        fx, fy = cx + d[0] * sp / 2.0, cy + d[1] * sp / 2.0     # the foot: the outside vertex line
        if drop >= FALL_FOAM:
            for q in np.arange(a0, a1 + 1.0):
                qx, qy = (q * sp, fy) if along == 'j' else (fx, q * sp)
                FALL_PROPS.append(('foam', qx, qy, lo, yaw, 1.0))
    # A step on a diagonal is a staircase of one-cell runs (the planes are axis-aligned): its sheets tile it, but it is one
    # fall -- one sound and one waterfall a cluster (sheets within 1.5 cells, the same upper and lower levels).
    S_ = FALL_SHEETS
    parent = list(range(len(S_)))

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for i in range(len(S_)):
        for j in range(i + 1, len(S_)):
            a, b = S_[i], S_[j]
            if math.hypot(a['cx'] - b['cx'], a['cy'] - b['cy']) <= 1.5 * sp + (a['width'] + b['width']) / 2 and \
                    abs((a['z'] + a['drop'] / 2) - (b['z'] + b['drop'] / 2)) <= 0.5 and abs(a['drop'] - b['drop']) <= 1.0:
                parent[root(i)] = root(j)
    groups = {}
    for i in range(len(S_)):
        groups.setdefault(root(i), []).append(S_[i])
    for g in groups.values():
        cx = float(np.mean([s_['cx'] for s_ in g])); cy = float(np.mean([s_['cy'] for s_ in g]))
        drop = float(np.max([s_['drop'] for s_ in g]))
        yaw = float(np.arctan2(np.mean([math.sin(s_['yaw']) for s_ in g]), np.mean([math.cos(s_['yaw']) for s_ in g])))
        lo = float(np.min([s_['z'] - s_['drop'] / 2 for s_ in g]))
        FALL_PROPS.append(('sound', cx, cy, lo + drop / 2, yaw, 1.0))
        if drop >= FALL_WATERFALL:
            FALL_PROPS.append(('waterfall', cx, cy, lo, yaw, drop / WATERFALL_H))
    if drops:
        dd = np.array(drops)
        log(f'water falls: {len(FALL_SHEETS)} fall sheets over steps of {STEP_OK} m or more ({sum(sh["width"] for sh in FALL_SHEETS) / 1000:.2f} km '
            f'of edge), drop p50 {np.median(dd):.1f} max {dd.max():.1f} m, tilt p50 {math.degrees(math.atan(np.median(dd) / sp)):.0f} max '
            f'{math.degrees(math.atan(dd.max() / sp)):.0f} deg; props: {sum(1 for p_ in FALL_PROPS if p_[0] == "foam")} foam, '
            f'{sum(1 for p_ in FALL_PROPS if p_[0] == "sound")} sounds, {sum(1 for p_ in FALL_PROPS if p_[0] == "waterfall")} waterfalls')
    else:
        log('water falls: no step over STEP_OK between planes')


def write_falls_props(path):
    """FALL_PROPS for the props stage: kind, x, y, z, yaw (rad), scale per line (scene metres)."""
    with open(path, 'w', newline='') as fh:
        fh.write('# kind\tx\ty\tz\tyaw\tscale (water_fill.falls: foam = prt_shore_foam, sound = detail_river_02_sound, waterfall = waterfall_a)\n')
        for kind, x, y, z, yaw, sc in FALL_PROPS:
            fh.write(f'{kind}\t{x:.2f}\t{y:.2f}\t{z:.2f}\t{yaw:.4f}\t{sc:.3f}\n')


FALL_PREFAB = {'foam': 'prt_shore_foam', 'sound': 'detail_river_02_sound', 'waterfall': 'waterfall_a'}


def falls_xml(sp):
    """FALL_PROPS baked into the scene as one static group (scene coordinates), as road_props.xml does the roadside's:
    prt_shore_foam at a fall's foot, detail_river_02_sound mid-step, waterfall_a on the falls over FALL_WATERFALL m.
    waterfall_a [E until the meshdump and an eye check]: its water runs towards its local -y (natural_rocks.xml: the top
    emitter at y -3.3, the splash at y -14.3, impulse (0, -5, 0)) and stands about WATERFALL_H m from its base, so it is
    turned yaw + 90 deg (its -y along the fall), set at the upper edge (half a cell back from the step's middle) at the lower
    level, and scaled drop / WATERFALL_H all round."""
    kids = []
    for kind, x, y, z, yaw, sc in FALL_PROPS:
        pf = FALL_PREFAB.get(kind)
        if pf is None:
            continue
        rz = yaw
        if kind == 'waterfall':
            x, y = x - math.cos(yaw) * sp / 2.0, y - math.sin(yaw) * sp / 2.0
            rz = yaw + math.pi / 2.0
        kids.append(f'<game_entity prefab="{pf}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" rotation_euler="0.000, 0.000, {rz:.6f}" '
                    f'scale="{sc:.3f}, {sc:.3f}, {sc:.3f}"/></game_entity>')
    if not kids:
        return ''
    return (f'<game_entity name="cwe_falls" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{"".join(kids)}</children></game_entity>')


def open_edges(planes, H, sp, names=None, margin=0.05):
    """Plane edges standing over ground lower than their water (a straight water edge over dry ground, or a sheet
    above it), on the heights given. Per plane its ring of vertices just outside: open where the ground is more than
    margin below its level and no plane at least that high covers the vertex; a lower neighbour's water there within
    STEP_OK is a step (a reach's weir), counted apart. Open only where the plane's own edge vertex is under its level too: a
    plane the fill's cover ends on its rim (ground over the water) hides its edge whatever lies beyond (build 62 counted 20.0 km,
    13.4 of it such rims: five of its six worst settlement bodies had none open), counted apart as rim_km. A plane with no vertex
    under its level is a slab (hidden by the ground when the ground is drawn, standing in the air when it is not). -> dict(planes,
    km, steps_km, rim_km, slabs, bodies {name: m}) with planes counting those with an open edge."""
    n0, n1 = H.shape
    top = np.full(H.shape, -np.inf, np.float32)
    rects = []
    for cx, cy, sx, sy, z in planes:
        j0, j1 = int(round((cx - sx / 2) / sp)), int(round((cx + sx / 2) / sp))
        i0, i1 = int(round((cy - sy / 2) / sp)), int(round((cy + sy / 2) / sp))
        rects.append((i0, j0, i1, j1, z))
        w = top[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
        np.maximum(w, z, out=w)
    n_open = n_slab = 0
    open_m = step_m = rim_m = 0.0
    bodies = {}
    for k, (i0, j0, i1, j1, z) in enumerate(rects):
        cols = np.arange(max(0, j0), min(n1, j1 + 1))
        rows = np.arange(max(0, i0), min(n0, i1 + 1))
        ri = np.concatenate([np.full(cols.size, i) for i in (i0 - 1, i1 + 1)] + [rows, rows])
        rj = np.concatenate([cols, cols] + [np.full(rows.size, j) for j in (j0 - 1, j1 + 1)])
        ei = np.concatenate([np.full(cols.size, i) for i in (i0, i1)] + [rows, rows])         # the edge vertex inside each
        ej = np.concatenate([cols, cols] + [np.full(rows.size, j) for j in (j0, j1)])
        ok = (ri >= 0) & (ri < n0) & (rj >= 0) & (rj < n1) & (ei >= 0) & (ei < n0) & (ej >= 0) & (ej < n1)
        ri, rj, ei, ej = ri[ok], rj[ok], ei[ok], ej[ok]
        low = H[ri, rj] < z - margin
        t = top[ri, rj]
        step = low & np.isfinite(t) & (t < z - margin) & (z - t <= STEP_OK)
        beyond = low & (t < z - margin) & ~step
        opn = beyond & (H[ei, ej] < z - margin)
        rim_m += float((beyond & ~opn).sum()) * sp
        step_m += float(step.sum()) * sp
        if opn.any():
            n_open += 1
            open_m += float(opn.sum()) * sp
            if names is not None and k < len(names):
                bodies[names[k]] = bodies.get(names[k], 0.0) + float(opn.sum()) * sp
        inside = H[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
        if inside.size and not (inside < z).any():
            n_slab += 1
    return dict(planes=n_open, km=open_m / 1000.0, steps_km=step_m / 1000.0, rim_km=rim_m / 1000.0, slabs=n_slab, bodies=bodies)


def shore_cut(planes, H, sp, sea=None, margin=0.05, min_wet=4, passes=40, log=print):
    """--water-shore-cut (S5 water plan step 2, 2026-11-09): the last pass over the flat planes, on the heights terrain.bin
    takes. Water can't stand at a plane's level where the ground just outside its edge is lower and no other water at least
    that high (a plane, or the sea over ground under it) covers it: the open edges of open_edges() -- the floating 13 m
    squares, the sheet hanging off a hillside, the boxes bigger than their pool (S2's g2 spots fall_8m and fall_2). Each such
    plane is lowered to its spill level (the lowest leaking ground + margin), passes repeated until nothing leaks, so a body's
    other rectangles follow it down; a lower neighbour's water within STEP_OK stays a step (a weir), as open_edges counts it.
    A plane left with fewer than min_wet vertices under its water goes. Planes at the sea (within 0.3 m) are left alone.
    -> (planes, keep indices into the input, stats)."""
    n0, n1 = H.shape
    P = [list(p) for p in planes]
    rects = []
    for cx, cy, sx, sy, z in planes:
        rects.append((int(round((cx - sx / 2) / sp)), int(round((cx + sx / 2) / sp)),
                      int(round((cy - sy / 2) / sp)), int(round((cy + sy / 2) / sp))))
    rings = []
    for j0, j1, i0, i1 in rects:
        cols = np.arange(max(0, j0), min(n1, j1 + 1))
        rows = np.arange(max(0, i0), min(n0, i1 + 1))
        ri = np.concatenate([np.full(cols.size, i) for i in (i0 - 1, i1 + 1)] + [rows, rows])
        rj = np.concatenate([cols, cols] + [np.full(rows.size, j) for j in (j0 - 1, j1 + 1)])
        ei = np.concatenate([np.full(cols.size, i) for i in (i0, i1)] + [rows, rows])
        ej = np.concatenate([cols, cols] + [np.full(rows.size, j) for j in (j0, j1)])
        ok = (ri >= 0) & (ri < n0) & (rj >= 0) & (rj < n1) & (ei >= 0) & (ei < n0) & (ej >= 0) & (ej < n1)
        rings.append((ri[ok], rj[ok], ei[ok], ej[ok]))
    sea_cover = np.where(H < sea, np.float32(sea), np.float32(-np.inf)) if sea is not None else None
    alive = [True] * len(P)
    z0 = [p[4] for p in P]
    lowered = set()
    for pas in range(passes):
        top = np.full(H.shape, -np.inf, np.float32) if sea_cover is None else sea_cover.copy()
        for k, (j0, j1, i0, i1) in enumerate(rects):
            if alive[k]:
                w = top[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
                np.maximum(w, P[k][4], out=w)
        changed = 0
        for k, (ri, rj, ei, ej) in enumerate(rings):
            z = P[k][4]
            if not alive[k] or (sea is not None and z <= sea + 0.3) or not ri.size:
                continue
            hr = H[ri, rj]
            t = top[ri, rj]
            low = hr < z - margin
            step = low & np.isfinite(t) & (t < z - margin) & (z - t <= STEP_OK)
            leak = low & (t < z - margin) & ~step & (H[ei, ej] < z - margin)
            if leak.any():
                P[k][4] = float(hr[leak].min()) + margin
                lowered.add(k)
                changed += 1
        if not changed:
            break
    # A plane on its own (no other plane at its level touching it) with almost no ground under its water: a sliver where a crest
    # dips through a buried pool (fall_2's hilltop line, plane 590: 94 % under the ground), not water anyone placed.
    R_ = np.array(rects, np.int64).reshape(-1, 4)
    Z_ = np.array([p[4] for p in P], np.float64)
    drop_low = drop_lone = 0
    keep = []
    for k, (j0, j1, i0, i1) in enumerate(rects):
        inside = H[max(0, i0):min(n0, i1 + 1), max(0, j0):min(n1, j1 + 1)]
        if int((inside < P[k][4] - margin).sum()) >= min_wet:
            keep.append(k)
            continue
        if k in lowered:
            alive[k] = False
            drop_low += 1
            continue
        touch = ((R_[:, 0] <= j1 + 1) & (R_[:, 1] >= j0 - 1) & (R_[:, 2] <= i1 + 1) & (R_[:, 3] >= i0 - 1)
                 & (np.abs(Z_ - P[k][4]) < 0.01) & np.array(alive))
        touch[k] = False
        if touch.any() or (sea is not None and P[k][4] <= sea + 0.3):
            keep.append(k)
            continue
        alive[k] = False
        drop_lone += 1
    drop_m = [z0[k] - P[k][4] for k in lowered if alive[k]]
    st = dict(passes=pas + 1, lowered=len(drop_m), dropped_lowered=drop_low, dropped_lone=drop_lone,
              drop_max=max(drop_m) if drop_m else 0.0, drop_mean=float(np.mean(drop_m)) if drop_m else 0.0)
    log(f'water fill: --water-shore-cut: {st["lowered"]} planes lowered to their spill level (mean {st["drop_mean"]:.2f} m, '
        f'most {st["drop_max"]:.2f} m) in {st["passes"]} passes; dropped with under {min_wet} wet vertices: {drop_low} lowered, '
        f'{drop_lone} on their own (no plane at their level touching)')
    return [tuple(P[k]) for k in keep], keep, st


def open_report(e, label):
    worst = sorted(e['bodies'].items(), key=lambda kv: -kv[1])[:8]
    return (f'water edges {label}: {e["planes"]} planes with an open edge, {e["km"]:.2f} km open, {e["steps_km"]:.2f} km of steps '
            f'within {STEP_OK} m, {e.get("rim_km", 0.0):.2f} km ending on their rim (hidden), {e["slabs"]} slabs'
            + ('; most: ' + ', '.join(f'{n} {m:.0f} m' for n, m in worst) if worst else ''))


def _sheeted(names):
    """--water-sloped: the body names whose flat planes the last fill's tilted sheets replace."""
    return {n for sh in SHEETS for n in sh['names']} if (SLOPED[0] and names) else set()


def write_tsv(planes, path, flow=None, names=None):
    """The planes for runtime streaming (WaterStreamer): cx, cy, z, sx, sy per line (scene metres; full sizes), then with
    flow (rivers.plane_flow) the river's angle (deg), speed (m/s) and foam (0..1) where it flows. --water-sloped: the
    sheets' pools' planes (names: each plane's body) left out, the sheets added with columns 9-10 their yaw and pitch
    (rad; Mat3.ApplyEulerAngles (0, pitch, yaw): the sheet's length along yaw, falling at pitch)."""
    skip = _sheeted(names)
    with open(path, 'w', newline='') as fh:
        for sh in list(SHEETS if skip else ()) + list(FALL_SHEETS if FALLS[0] else ()):
            # (column 11 'fall': a --water-falls sheet, which WaterStreamer leaves out under water_falls=0)
            fh.write('\t'.join(f'{sh[k_]:.3f}' for k_ in ('cx', 'cy', 'z', 'length', 'width')) +
                     f'\tNaN\tNaN\tNaN\t{sh["yaw"]:.5f}\t{sh["pitch"]:.5f}' + ('\tfall' if 'drop' in sh else '') + '\n')
        for k, (cx, cy, sx, sy, z) in enumerate(planes):
            if skip and k < len(names) and names[k] in skip:
                continue
            f = flow[k] if flow is not None and k < len(flow) else None
            fh.write('\t'.join(f'{v:.3f}' for v in (cx, cy, z, sx, sy)) +
                     (f'\t{f[0]:.1f}\t{f[1]:.3f}\t{f[2]:.3f}' if f is not None else '') + '\n')


def xml(planes, flow=None, names=None):
    """All the water planes as one static group (scene coordinates); the native water_plane prefab is 1 m square
    (editor_plane_high: its world box equals its scale, measured in game 2026-10-19). With flow (rivers.plane_flow), a
    river plane is named cwe_rflow_<angle>_<speed>_<foam> (RiverFlow.cs gives it a flow-map material) and its mesh
    arguments carry its speed and foam (rivers.flow_arguments)."""
    import rivers

    def one(k, cx, cy, sx, sy, z):
        f = flow[k] if flow is not None and k < len(flow) else None
        arg, arg2 = rivers.flow_arguments(f)
        name = f' name="{rivers.flow_name(f)}"' if f is not None else ''
        return (f'<game_entity{name} prefab="water_plane"><transform position="{cx:.3f}, {cy:.3f}, {z:.3f}" '
                f'rotation_euler="0.000, 0.000, 0.000" scale="{sx:.3f}, {sy:.3f}, 1.000"/><physics shape=""><body_flags/>'
                f'</physics><components><meta_mesh_component><mesh name="editor_plane_high" material="wat_canal_clear_2" '
                f'argument="{arg}" argument2="{arg2}"/></meta_mesh_component></components><scripts><script name="water_body">'
                '<variables><variable name="Water Prefab" value="Clear Puddle"/></variables></script></scripts>'
                '<tags><tag name="cwe_water"/></tags></game_entity>')
    skip = _sheeted(names)
    kids = ''.join(one(k, *pl) for k, pl in enumerate(planes) if not (skip and k < len(names) and names[k] in skip))
    sheets = list(SHEETS if skip else ()) + list(FALL_SHEETS if FALLS[0] else ())   # (--water-falls' sheets too)
    if sheets:
        # --water-sloped: the tilted sheets (rotation_euler (0, pitch, yaw), as Mat3.ApplyEulerAngles reads it: yaw about
        # up, then about forward, so the 1 m prefab's x side runs along yaw and falls at pitch).
        kids += ''.join(
            f'<game_entity prefab="water_plane"><transform position="{sh["cx"]:.3f}, {sh["cy"]:.3f}, {sh["z"]:.3f}" '
            f'rotation_euler="0.000, {sh["pitch"]:.5f}, {sh["yaw"]:.5f}" scale="{sh["length"]:.3f}, {sh["width"]:.3f}, 1.000"/>'
            '<physics shape=""><body_flags/></physics><components><meta_mesh_component><mesh name="editor_plane_high" '
            'material="wat_canal_clear_2"/></meta_mesh_component></components><scripts><script name="water_body"><variables>'
            '<variable name="Water Prefab" value="Clear Puddle"/></variables></script></scripts><tags><tag name="cwe_water"/>'
            '<tag name="cwe_sheet"/></tags></game_entity>' for sh in sheets)
    return (f'<game_entity name="cwe_water" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')
