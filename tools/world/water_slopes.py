"""One Water Field stage 3 (R-50; the user 2026-11-14: "Rivers that slope to the sea I approve"): every upper river reach as
ONE surface that falls smoothly from its source towards the sea -- level across the channel, sloping along it -- with a
step (a fall line) only where the valley really drops faster than a river can slope. Builder flag --river-slope-reaches, off by
default: a world built without it comes out as before.

The pieces (all pure functions of the river lines and the heights, so they run the same in a build and in a replay of
--river-plan-dump):
  surface()   per line the sloped level W (rivers.plan's ln['W'] on the sloped points) from the band's bed with a short
              smoothing, never rising downstream (pava), capped at the tributaries' ends as plan's finish() does; then
              staircase(): the grade capped at GRADE, the excess over it released as steps of at least STEP_MIN m (falls)
              where it builds up, smaller remainders as steep ramps (rapids). Navigable points (the sea) and upland reaches
              (--river-upland, flat by design) are left as plan made them; narrow channels (< MIN_WIDTH m: the field's 8 m
              lattice can't hold their level) keep today's pools.
  sections()  the ribbon: per sloped point a cross-section level at W, its edges where the ground first stands BURY m over
              the water (buried in the banks), a fall split into a short face (FALL_FACE m) between its top and foot.
  bank_fix()  the bank rule (water never ends in mid-air): a section whose edge finds no bank within its reach gets a levee
              (the low vertices there raised to W + LEVEE_FREE, at most RIVER_LEVEE_MAX) or, where it can't (a settlement's
              own ground, a road, more than the levee limit), its level lowered to that ground (and so everything below it).
  falls_props() the dressing: native waterfall_a scaled by the drop (>= FALL_WATERFALL m), shore foam (>= FALL_FOAM m), a
              river sound at every fall, as water_fill.falls() does for today's steps (same props file).
  write()     water_ribbons_<scene>.tsv: the sections, for the field (water_field.py v2) and the run time (WaterRibbons.cs).
"""
import math
import os

import numpy as np

GRADE = [0.02]          # --river-slope-reaches-grade: the steepest the surface slopes between steps (m/m)
STEP_MIN = [1.0]        # --river-slope-reaches-step: the least drop drawn as a fall line (less is a ramp: a rapid)
STEP_UNIT = 1.5         # m: excess held back before it is released as a step (the most the surface stands over the bed's plan)
SMOOTH = 60.0           # m: the bed's running median before pava (plan box-smooths 200 m, which hides every real drop in a 5 % ramp)
MIN_WIDTH = 16.0        # m: narrower channels keep today's pools (two 8 m cells: one can't hold its own level)
POOL_DEPTH = 1.0        # m: the water over the band's bed (rivers.POOL_DEPTH)
BURY = 1.5              # m: a ribbon edge stands where the ground is this far over the water
EDGE_OUT = 30.0         # m past the channel's bank (BANK) a section looks for its edge before it calls the bank missing
FALL_FACE = 2.0         # m: a fall's drawn face (top to foot) along the river
LEVEE_FREE = 0.3        # m: a levee's top over the water
RIVER_LEVEE_MAX = 3.0   # m: the most a levee raises the ground (water_fill.RIVER_LEVEE_MAX)
OVERLAP_JOIN = [False]  # --river-overlap-join (D134, off): a channel reaching into a lower one's comes down to it where they meet
# --river-confluence-cap (D134 D, R-133, 2026-11-30; off): (1) surface() caps a trunk at a tributary that ends in SLOPED water even
# far below the trunk (vc13: lines 6 / 7 reach line 23 over a saddle, ending 52.54 / 57.97 under its head's 66.79; hw2's guard,
# a pool / narrow end far under the trunk, keeps the trunk's level as before); (2) bank_fix's water index rebuilt every pass (it
# lowered line 23 to 52.9 in pass 1, and passes 2-4 still read ~60); (3) water_surface.shape_ground counts a leak at a junction
# (inside a lower channel's half width) or a fall (its nearest water 1 m+ under the water that wants it) as such, not as a leak
# -- (3) is --river-leak-kinds since 12-01 (water_surface.LEAK_KINDS): (1) + (2) failed the plan gate at the D143 junction.
# Dump replay (r133\replay6.py): leaks 313 -> 304 with the cap + live index; the count's junction/fall share 172 (replay.py).
CONFLUENCE_CAP = [False]
OVERLAP_SAMPLES = 5     # points across each half of a section's own channel, centre to bank, tested against the other channels
BANK_CUT = 8.0          # m: the most a lowered level may cut the bed further (water_fill.BANK_CUT)
FALL_FOAM, FALL_WATERFALL, WATERFALL_H = 4.0, 8.0, 41.2   # (water_fill's)
ON = [False]
HYDRAULICS = [False]    # --river-hydraulics (R-133 step 3): speed, foam and falls from 1D hydraulics (hydraulics.py), not line_flow
SEA_ABOVE = 0.3         # m: a point's level this little over the sea is the sea's water (water_field.L_ABOVE_SEA)
INSIDE_DEEP = 2.0       # m: a point whose ground lies this much under its own carved bed (W - UP_DEPTH) stands in another, deeper
UP_DEPTH = 3.5          #    channel (a trunk, the sea channel): a tributary's ribbon ends before it (rivers.UP_DEPTH)


# ------------------------------------------------------------------------------------------------------------ surface

def median(y, n):
    """A running median over n points (odd, edges padded): it takes the noise out of the band's bed but keeps a real drop a
    drop (a box filter of plan's kind turns a 12 m cliff into a ramp, then into a cascade of 2 m steps)."""
    y = np.asarray(y, np.float32)
    n = n | 1
    if len(y) < 3 or n < 3:
        return y
    p = np.pad(y, (n // 2, n // 2), mode='edge')
    return np.median(np.lib.stride_tricks.sliding_window_view(p, n), axis=1).astype(np.float32)


CLIFF_DROP = 3.0        # m: the median bed falling this much within CLIFF_LEN m is a real drop (a fall stays there)
CLIFF_LEN = 40.0
LONG_SMOOTH = 200.0     # m: between real drops the profile is smoothed as plan's own (a river's gentle long profile)


def cliffs(med, seg):
    """Intervals k (between points k, k+1) where the median bed really drops: within each stretch whose drop over CLIFF_LEN m
    reaches CLIFF_DROP, the interval with the largest single drop."""
    n = len(med)
    s = np.concatenate([[0.0], np.cumsum(seg)])
    hot = np.zeros(max(n - 1, 0), bool)
    for k in range(n - 1):
        j = int(np.searchsorted(s, s[k] + CLIFF_LEN))
        j = min(max(j, k + 1), n - 1)
        if med[k] - med[j] >= CLIFF_DROP:
            hot[k:j] = True
    out = []
    k = 0
    d = np.maximum(0.0, med[:-1] - med[1:]) if n > 1 else np.zeros(0)
    while k < n - 1:
        if not hot[k]:
            k += 1
            continue
        e = k
        while e + 1 < n - 1 and hot[e + 1]:
            e += 1
        out.append(k + int(np.argmax(d[k:e + 1])))
        k = e + 1
    return out


def profile(target, seg, sp, smooth, pava_down):
    """The sloped level from the bed target (bed + depth): a running median (noise out, real drops kept), split at its real
    drops (cliffs()), each piece smoothed LONG_SMOOTH m and made never-rising (pava), joined never rising downstream. A
    river between its falls slopes gently, as a long profile does; plan's own 200 m smoothing over the whole line turned a
    12 m cliff into a 5 % ramp, and pava alone on the stitched bed made flat terraces with a step every ~440 m."""
    med = median(target, max(1, int(round(SMOOTH / sp))))
    cut = cliffs(med, seg)
    W = np.empty(len(med), np.float32)
    a = 0
    for k in cut + [len(med) - 1]:
        b = k + 1 if k < len(med) - 1 else len(med)
        W[a:b] = pava_down(smooth(med[a:b], max(1, int(round(LONG_SMOOTH / sp)))))
        a = b
    return np.minimum.accumulate(W)


def seg_lengths(pts):
    pts = np.asarray(pts, np.float64)
    return np.hypot(*np.diff(pts, axis=0).T) if len(pts) > 1 else np.zeros(0)


def is_fall(drop, seg, grade, step_min):
    """An interval's drop is a fall line when it is at least step_min AND steeper than twice the grade cap. (Not just its excess
    over the grade: the Sargot replay, 11-14, had a 1.15 m drop over 12.7 m -- 9 %, excess 0.9 m -- drawn as a ramp whose kink the
    8 m lattice smeared 60 cm. A steep metre-plus drop is a fall the eye sees; a long gentle one stays a slope.)"""
    return drop >= step_min and drop > 2.0 * grade * seg


def staircase(W, seg, grade, step_min, unit=STEP_UNIT):
    """W (non-increasing, per point downstream), seg (n-1 interval lengths) -> (W2, steps): the grade capped at `grade` between
    steps. Each interval keeps the part of its drop the grade allows; the excess builds up (the surface held up to `unit` m
    over W) and is released as one step at the interval where it reaches `unit`, or at the first gentle interval after the
    steep stretch. A release that is_fall is a step (fall line: (k, drop) between points k and k+1), less a ramp.
    W2 never rises downstream, starts and ends at W, and stands at most max(unit, the largest single interval's excess) over W."""
    W = np.asarray(W, np.float64)
    n = len(W)
    W2 = W.copy()
    steps = []
    acc = 0.0
    for k in range(n - 1):
        d = max(0.0, W[k] - W[k + 1])
        gentle = min(d, grade * float(seg[k]))
        ex = d - gentle
        acc += ex
        last = k == n - 2
        release = acc >= unit or (acc > 0 and (ex <= 1e-9 or last))
        drop = gentle + (acc if release else 0.0)
        W2[k + 1] = W2[k] - drop
        if release:
            if is_fall(drop, float(seg[k]), grade, step_min):
                steps.append((k, drop))
            acc = 0.0
    return W2, steps


def eligible(ln, channel_width):
    """The points drawn as one sloped surface: upper (not navigable, not upland) and at least MIN_WIDTH m wide."""
    n = len(ln['pts'])
    wbt = ln.get('wbt')
    wide = np.array([channel_width(float(ln['w'][k]), False, None if wbt is None else wbt[k]) >= MIN_WIDTH for k in range(n)])
    up = ln.get('up') if ln.get('up') is not None else np.zeros(n, bool)
    return wide & ~np.asarray(ln['nav'], bool) & ~np.asarray(up, bool)


def surface(lines, sp, sea, channel_width, smooth, pava_down, log=print):
    """After plan's finish (and upland): ln['W'] on each line's eligible points becomes the sloped surface, ln['slope'] the
    mask, ln['steps'] [(k, drop)]. Lines upstream first, so a trunk is capped at its tributaries' ends (finish's rule)."""
    by_id = {ln['id']: ln for ln in lines}
    up = {}
    for ln in lines:
        if ln['down'] >= 0:
            up.setdefault(ln['down'], []).append(ln['id'])
    done = set()
    stats = dict(points=0, km=0.0, narrow_km=0.0, steps=[], raised=0.0)

    def one(ln):
        if ln['id'] in done:
            return
        done.add(ln['id'])
        for u in up.get(ln['id'], []):
            one(by_id[u])
        n = len(ln['pts'])
        seg = seg_lengths(ln['pts'])
        el = eligible(ln, channel_width)
        ln['slope'] = el
        ln['steps'] = []
        upper = ~np.asarray(ln['nav'], bool)
        if upper.any():
            narrow = upper & ~el
            stats['narrow_km'] += float(sum(seg[k] for k in range(n - 1) if narrow[k] and narrow[k + 1])) / 1000
        if not el.any():
            return
        # Each tributary caps the trunk from where it joins, downstream -- not the whole trunk (cwe_naval_hw2's tour 11-15, reach
        # 190: line 221's tributary joining 1.5 km down at 80.5 m capped the trunk's head too, 62 m under its bed; the ribbons ran
        # under the ground and line 365 fell 63 m onto them).
        Ws = profile(np.asarray(ln['bed'], np.float32) + POOL_DEPTH, seg, sp, smooth, pava_down)
        cap = np.full(n, np.inf)
        pts_ = np.asarray(ln['pts'], np.float64)
        for u in up.get(ln['id'], []):
            pu = np.asarray(by_id[u]['pts'], np.float64)[-1]
            j_ = int(np.argmin(np.hypot(*(pts_ - pu).T)))
            wu = float(by_id[u]['W'][-1])
            su = np.asarray(by_id[u].get('slope', ()), bool)
            sloped_end = CONFLUENCE_CAP[0] and len(su) == len(by_id[u]['W']) and bool(su[-1])
            if wu < float(Ws[j_]) - STEP_MIN[0] and not sloped_end:
                # (a tributary ending more than a step under the trunk's own surface is not water the trunk can stand under:
                # hw2's line 291, 2 narrow points left at the plan's 80.54 m on a 112.9 m bed, capped line 221 32 m under its
                # bed from k56 down -- reach 190's buried ribbons. The trunk keeps its level; the tributary's stays its own.)
                continue
            cap[j_:] = np.minimum(cap[j_:], wu)
        Ws = np.maximum(np.minimum(Ws, cap), sea)
        W = np.where(el, Ws, np.asarray(ln['W'], np.float64))
        W = np.minimum.accumulate(W)                       # never rising downstream through the joins with the pools
        W[np.asarray(ln['nav'], bool)] = sea
        # The staircase on each run of eligible points.
        k = 0
        while k < n:
            if not el[k]:
                k += 1
                continue
            e = k
            while e + 1 < n and el[e + 1]:
                e += 1
            if e > k:
                W2, st = staircase(W[k:e + 1], seg[k:e], GRADE[0], STEP_MIN[0])
                stats['raised'] = max(stats['raised'], float((W2 - W[k:e + 1]).max()))
                W[k:e + 1] = W2
                ln['steps'] += [(k + a, d) for a, d in st]
                stats['km'] += float(seg[k:e].sum()) / 1000
            stats['points'] += e - k + 1
            k = e + 1
        ln['W'] = np.minimum.accumulate(W).astype(np.float32)
        # Points whose level is the sea's (plan clips W at the sea: a bed below it near a coast) are the sea's own water, not
        # a ribbon's (the Sargot replay, 11-14: line 19's lower points at 26.9 m drew ribbons ending 0.9 m off the sea).
        ln['slope'] = el & (ln['W'] > sea + SEA_ABOVE)
        ln['steps'] = [(k_, d_) for k_, d_ in ln['steps'] if ln['slope'][k_]]
        stats['steps'] += [d for _, d in ln['steps']]

    for ln in lines:
        one(ln)
    st = np.array(stats['steps']) if stats['steps'] else np.zeros(0)
    log(f'water slopes: {stats["km"]:.1f} km of upper river as one sloped surface ({stats["points"]} points; grade cap '
        f'{GRADE[0] * 100:.1f} %, steps from {STEP_MIN[0]:g} m); {len(st)} fall lines (drop 1-2.5 m {int(((st >= 1) & (st < 2.5)).sum())}, '
        f'2.5-8 m {int(((st >= 2.5) & (st < 8)).sum())}, 8 m+ {int((st >= 8).sum())}{f", max {st.max():.1f} m" if len(st) else ""}); '
        f'the surface stands at most {stats["raised"]:.2f} m over the bed plan; narrow channels kept as pools {stats["narrow_km"]:.1f} km')
    return stats


def refalls(ln):
    """[(k, drop)]: the intervals between two sloped points whose drop is_fall -- the falls as the levels stand now (after the
    bank rule)."""
    W = np.asarray(ln['W'], np.float64)
    seg = seg_lengths(ln['pts'])
    out = []
    for k in range(len(seg)):
        if ln['slope'][k] and ln['slope'][k + 1]:
            d = float(W[k] - W[k + 1])
            if is_fall(d, float(seg[k]), GRADE[0], STEP_MIN[0]):
                out.append((k, d))
    return out


def grades(lines):
    """Per sloped interval (grade, length m), for the river numbers (km by grade band)."""
    out = []
    for ln in lines:
        if 'slope' not in ln:
            continue
        seg = seg_lengths(ln['pts'])
        W = np.asarray(ln['W'], np.float64)
        stepk = {k for k, _ in ln.get('steps', [])}
        for k in range(len(seg)):
            if ln['slope'][k] and ln['slope'][k + 1] and k not in stepk and seg[k] > 0:
                out.append(((W[k] - W[k + 1]) / seg[k], float(seg[k])))
    return out


# ----------------------------------------------------------------------------------------------------------- sections

def _normals(pts):
    pts = np.asarray(pts, np.float64)
    n = len(pts)
    t = np.zeros((n, 2))
    for k in range(n):
        a, b = pts[max(0, k - 2)], pts[min(n - 1, k + 2)]
        t[k] = b - a
    t /= np.maximum(np.hypot(t[:, 0], t[:, 1]), 1e-6)[:, None]
    return t, np.stack([-t[:, 1], t[:, 0]], -1)


def _radius(pts):
    """Per point the bend radius from the turn over +-2 points (inf on a straight line)."""
    pts = np.asarray(pts, np.float64)
    n = len(pts)
    r = np.full(n, np.inf)
    for k in range(n):
        a, b, c = pts[max(0, k - 2)], pts[k], pts[min(n - 1, k + 2)]
        ab, bc = b - a, c - b
        la, lb = math.hypot(*ab), math.hypot(*bc)
        if la < 1e-6 or lb < 1e-6:
            continue
        ang = abs(math.atan2(ab[0] * bc[1] - ab[1] * bc[0], ab[0] * bc[0] + ab[1] * bc[1]))
        if ang > 1e-4:
            r[k] = (la + lb) / 2 / ang
    return r


def ground_at(H, sp, origin, x, y):
    fx = np.clip((np.asarray(x) - origin[0]) / sp, 0, H.shape[1] - 1.001)
    fy = np.clip((np.asarray(y) - origin[1]) / sp, 0, H.shape[0] - 1.001)
    j0 = fx.astype(np.int64); i0 = fy.astype(np.int64)
    tx = fx - j0; ty = fy - i0
    return (H[i0, j0] * (1 - tx) + H[i0, j0 + 1] * tx) * (1 - ty) + (H[i0 + 1, j0] * (1 - tx) + H[i0 + 1, j0 + 1] * tx) * ty


BURY_MORE = 6.0         # m: how far past its bank a ribbon edge may go to stand BURY m into the ground


def edge(H, sp, origin, x, y, nx, ny, half, W, reach, step=2.0):
    """Distance along (nx, ny) from (x, y) to the ribbon's edge: the bank is the first point (from half / 2 out to reach) where
    the ground stands LEVEE_FREE over W; the edge goes on past it to where the ground stands BURY m over W, at most BURY_MORE
    m further. None if there is no bank (the water would end in mid-air)."""
    ds = np.arange(max(2.0, half * 0.5), reach + BURY_MORE + step, step)
    g = ground_at(H, sp, origin, x + nx * ds, y + ny * ds)
    bank = np.nonzero((g >= W + LEVEE_FREE - 1e-4) & (ds <= reach + 1e-6))[0]
    if not len(bank):
        return None
    b = int(bank[0])
    deep = np.nonzero((g[b:] >= W + BURY) & (ds[b:] <= ds[b] + BURY_MORE))[0]
    return float(ds[b + deep[0]]) if len(deep) else float(min(ds[b] + BURY_MORE, ds[-1]))


def shore(H, sp, origin, x, y, nx, ny, half, W, reach, step=2.0):
    """A side with no bank: the distance to the water's own shore (the first point from half / 2 out where the ground stands at
    W), else the channel's half width -- the ribbon never runs out over lower ground."""
    ds = np.arange(max(2.0, half * 0.5), reach + step, step)
    g = ground_at(H, sp, origin, x + nx * ds, y + ny * ds)
    hit = np.nonzero(g >= W - 0.05)[0]
    return float(ds[hit[0]]) if len(hit) else float(half)


def water_index(lines, channel_width):
    """Every line's points with their water and half width -> other_water(x, y, line id, below): the level of another line's
    channel the point stands in (within its half width) lower than `below`, or None. What lies under a tributary's last points:
    its trunk's channel, the sea channel."""
    AX, AY, AW, AL, AH = [], [], [], [], []
    for ln in lines:
        if 'W' not in ln:
            continue
        wbt = ln.get('wbt')
        for k_, (x_, y_) in enumerate(ln['pts']):
            if np.isfinite(ln['W'][k_]):
                AX.append(x_); AY.append(y_); AW.append(float(ln['W'][k_])); AL.append(ln['id'])
                AH.append(channel_width(float(ln['w'][k_]), bool(ln['nav'][k_]), None if wbt is None else wbt[k_]) / 2)
    AX, AY, AW, AL, AH = (np.asarray(v) for v in (AX, AY, AW, AL, AH))

    def other_water(x, y, lid, below):
        if not len(AX):
            return None
        d_ = np.hypot(AX - x, AY - y)
        m = (AL != lid) & (d_ <= AH) & (AW < below - 0.05)
        return float(AW[m][np.argmin(d_[m])]) if m.any() else None
    return other_water


def section_reach(half, bank, rad):
    """How far out a section looks for its banks: past the channel's bank by EDGE_OUT, but under 0.9 of a bend's radius (the
    inner side's sections would cross), never under the half width. One rule for sections() and bank_fix()."""
    lim = half + bank + EDGE_OUT
    if np.isfinite(rad):
        lim = min(lim, 0.9 * rad)
    return max(lim, half)


def inside_other(H, sp, origin, p, W, lid, other_water):
    """The level of another, deeper channel point p stands in (its ground INSIDE_DEEP under its own carved bed W - UP_DEPTH, and
    within that channel's half width), else None: a tributary's tail in its trunk, a line's head in the sea channel."""
    if float(ground_at(H, sp, origin, p[0], p[1])) >= W - UP_DEPTH - INSIDE_DEEP:
        return None
    return other_water(p[0], p[1], lid, W)


END_OUT = 60.0          # m: how far past a ribbon's end its cap looks for ground over the water


def end_reach(H, sp, origin, x, y, tx, ty, W):
    """Distance along (tx, ty) from (x, y) to where the ground stands LEVEE_FREE over W (the end cap's length), None if not
    within END_OUT."""
    ds = np.arange(2.0, END_OUT + 2.0, 2.0)
    g = ground_at(H, sp, origin, x + tx * ds, y + ty * ds)
    hit = np.nonzero(g >= W + LEVEE_FREE)[0]
    return float(ds[hit[0]]) if len(hit) else None


def sections(lines, H, sp, origin, channel_width, bank=10.0, sea=None):
    """The ribbons: per run of sloped points, sections dict(reach, k, x, y, W, lx, ly, rx, ry, fall, miss) downstream; a
    fall between points k and k+1 adds a top section FALL_FACE / 2 before its middle (at W[k]) and a foot section after it
    (at W[k+1]), with fall=1 on the top (the face runs from it to the next). miss: 1 left / 2 right edge found no bank,
    4 an end with no ground to close it.
    Ends: a run's upstream end is capped (one more section where the ground rises over the water behind it); its downstream
    end, where the next water (the next point's, or the line's downstream line's nearest point) stands STEP_MIN or more lower
    -- the sea at a head of navigation, a pool, a trunk -- falls to it (a fall face to a foot at that level), else is capped."""
    out = []
    reach = 0
    by_id = {ln['id']: ln for ln in lines}
    other_water = water_index(lines, channel_width)

    for ln in lines:
        if 'slope' not in ln or not np.any(ln['slope']):
            continue
        pts = np.asarray(ln['pts'], np.float64)
        n = len(pts)
        t, nrm = _normals(pts)
        rad = _radius(pts)
        W = np.asarray(ln['W'], np.float64)
        wbt = ln.get('wbt')
        stepk = dict(ln.get('steps', []))
        k = 0
        while k < n:
            if not ln['slope'][k]:
                k += 1
                continue
            e = k
            while e + 1 < n and ln['slope'][e + 1]:
                e += 1
            # A run ends before its first point inside another, deeper channel (a tributary's last points in its trunk's channel,
            # or in the sea channel): its ribbon stretched over that water at its own level (the Sargot replay, 11-14: a sheet
            # 15 m over its trunk). That point's channel level is the next water.
            # (only the run's TAIL: the points from where it enters such a channel and stays in it to its end. Mid-run, a line
            # passing beside another's channel -- parallel lines in a wide campaign band -- keeps its ribbon: the replay cut
            # line 6's 415 points at its 49th.)
            inside = None
            for q in range(e, k, -1):
                ow = inside_other(H, sp, origin, pts[q], W[q], ln['id'], other_water)
                if ow is None:
                    break
                inside = (q, ow)
            e_full = e
            if inside is not None:
                e = inside[0] - 1
            # (and its HEAD: a line that starts inside a deeper channel -- the Sargot replay, 11-14: line 17's first points stood
            # 9 m over the sea channel's carved floor, its ribbon and cap drawn over that water -- begins where it leaves it)
            while k < e and inside_other(H, sp, origin, pts[k], W[k], ln['id'], other_water) is not None:
                k += 1
            if e > k:
                for q in range(k, e + 1):
                    half = channel_width(float(ln['w'][q]), False, None if wbt is None else wbt[q]) / 2
                    lim = section_reach(half, bank, rad[q])
                    x, y = pts[q]
                    nx, ny = nrm[q]

                    def sec(px, py, lev, fall):
                        # (each section finds its own edges: a fall's top stands a few metres from its point, by the drop)
                        dl = edge(H, sp, origin, px, py, nx, ny, half, lev, lim)
                        dr = edge(H, sp, origin, px, py, -nx, -ny, half, lev, lim)
                        miss = (1 if dl is None else 0) | (2 if dr is None else 0)
                        # (no bank: the edge stops at the water's own shore -- where the ground first stands at its level -- or
                        # at the channel's half width, never out at the search limit over lower ground)
                        dl = shore(H, sp, origin, px, py, nx, ny, half, lev, lim) if dl is None else dl
                        dr = shore(H, sp, origin, px, py, -nx, -ny, half, lev, lim) if dr is None else dr
                        return dict(reach=reach, line=ln['id'], k=q, x=px, y=py, W=float(lev), lx=px + nx * dl, ly=py + ny * dl,
                                    rx=px - nx * dr, ry=py - ny * dr, fall=fall, miss=miss, half=half)
                    cap = None
                    head_fall = False
                    if q == k:
                        # the upstream end: a fall from the higher water above it (a pool today's fill draws, a held point's
                        # level: the replay's lines 0 and 20 began 4.6-5.2 m under the pool above them, their heads open),
                        # else the upstream cap
                        if q > 0 and np.isfinite(W[q - 1]) and W[q - 1] - W[q] >= STEP_MIN[0] and \
                                inside_other(H, sp, origin, pts[q - 1], W[q - 1], ln['id'], other_water) is None:
                            mx, my = (pts[q - 1] + pts[q]) / 2
                            tx_, ty_ = (pts[q] - pts[q - 1]) / max(math.hypot(*(pts[q] - pts[q - 1])), 1e-6)
                            out.append(sec(mx - tx_ * FALL_FACE / 2, my - ty_ * FALL_FACE / 2, W[q - 1], 1))
                            out.append(sec(mx + tx_ * FALL_FACE / 2, my + ty_ * FALL_FACE / 2, W[q], 0))
                            ln.setdefault('head_falls', []).append((q, float(W[q - 1] - W[q])))
                            head_fall = True
                        else:
                            cap = end_reach(H, sp, origin, x, y, -t[q][0], -t[q][1], W[q])
                            if cap is not None:
                                out.append(sec(x - t[q][0] * cap, y - t[q][1] * cap, W[q], 0))
                    out.append(sec(x, y, W[q], 0))
                    if q == k and cap is None and not head_fall:
                        out[-1]['miss'] |= 4
                    if q in stepk and q < e:
                        mx, my = (pts[q] + pts[q + 1]) / 2
                        tx_, ty_ = (pts[q + 1] - pts[q]) / max(math.hypot(*(pts[q + 1] - pts[q])), 1e-6)
                        out.append(sec(mx - tx_ * FALL_FACE / 2, my - ty_ * FALL_FACE / 2, W[q], 1))
                        out.append(sec(mx + tx_ * FALL_FACE / 2, my + ty_ * FALL_FACE / 2, W[q + 1], 0))
                    if q == e:
                        # the downstream end: a fall into the lower water after it, or a cap
                        # (into the sea's water -- the navigable channel, or points at the sea's level -- even a small drop ramps)
                        nxt, to_sea = next_water(ln, e, by_id, sea, inside)
                        if nxt is not None and np.isfinite(nxt) and W[e] - nxt >= STEP_MIN[0]:
                            out[-1]['fall'] = 1
                            out.append(sec(x + t[q][0] * FALL_FACE, y + t[q][1] * FALL_FACE, nxt, 0))
                            ln.setdefault('end_falls', []).append((e, float(W[e] - nxt)))
                        elif sea is not None and (to_sea or (nxt is not None and np.isfinite(nxt) and nxt - sea < STEP_MIN[0])
                                                  or ((nxt is None or not np.isfinite(nxt)) and W[e] - sea < STEP_MIN[0])) \
                                and W[e] - sea > 0.005:
                            # (also an end with no next water at all within a step of the sea -- a line ending at the coast:
                            # cwe_naval_hw3, lines 161 and 450-452, capped at 27.2-27.4 m over the 26.9 m sea)
                            # (a small drop into the sea's water -- the sea channel, points within SEA_ABOVE of it, or a next
                            # water less than a step over it: a ramp down to THE SEA over one interval, never a lip. cwe_naval_hw2's
                            # field gate, 11-15: ramps to the next point's level left 0.3 m lips, ends 0.94 m over the sea capped)
                            ds_ = float(np.hypot(*(pts[min(e + 1, n - 1)] - pts[e]))) or sp
                            out.append(sec(x + t[q][0] * ds_, y + t[q][1] * ds_, float(sea), 0))
                        else:
                            c = end_reach(H, sp, origin, x, y, t[q][0], t[q][1], W[q])
                            if c is not None:
                                out.append(sec(x + t[q][0] * c, y + t[q][1] * c, W[q], 0))
                            else:
                                out[-1]['miss'] |= 4      # (no cap and no lower water: the end stands open -- close_ends' leftovers)
                reach += 1
            k = e_full + 1
    if EDGE_SMOOTH[0] > 0:
        smooth_edges(out, H, sp, origin, EDGE_SMOOTH[0])
    return out


EDGE_SMOOTH = [0.5]     # m of edge change per m along the river between neighbouring sections (0 = edges as found)


def smooth_edges(secs, H, sp, origin, slope):
    """The user, 11-16, on hw3's river mouth: "way too angular and square". Section edges jumped between neighbours (35 -> 55 m
    at a fall), and the ribbon is cut square across. Per reach and side: each edge distance is raised to the upper envelope
    max_j(d_j - slope * |s_i - s_j|), so no edge changes by more than `slope` m per m along the river. An edge is only moved
    OUT (never back out of its bank), and only where the ground stays at or over the water all the way to the new edge
    (never over lower ground: no floating water). -> the number of edges moved."""
    moved = 0
    i = 0
    while i < len(secs):
        j = i
        while j + 1 < len(secs) and secs[j + 1]['reach'] == secs[i]['reach']:
            j += 1
        run = secs[i:j + 1]
        s = np.concatenate([[0.0], np.cumsum([math.hypot(b['x'] - a['x'], b['y'] - a['y']) for a, b in zip(run, run[1:])])])
        for ex, ey in (('lx', 'ly'), ('rx', 'ry')):
            d = np.array([math.hypot(r[ex] - r['x'], r[ey] - r['y']) for r in run])
            env = np.max(d[None, :] - slope * np.abs(s[:, None] - s[None, :]), axis=1)
            for m, r in enumerate(run):
                if env[m] <= d[m] + 0.25 or d[m] < 1e-3:
                    continue
                ux, uy = (r[ex] - r['x']) / d[m], (r[ey] - r['y']) / d[m]
                ds = np.arange(d[m], env[m] + 1.0, 1.0)
                g = ground_at(H, sp, origin, r['x'] + ux * ds, r['y'] + uy * ds)
                if float(np.min(g)) < r['W'] - 0.05:
                    continue
                r[ex], r[ey] = r['x'] + ux * float(env[m]), r['y'] + uy * float(env[m])
                moved += 1
        i = j + 1
    smooth_edges.moved = moved
    return moved


# ----------------------------------------------------------------------------------------------------------- the bank rule

def next_water(ln, e, by_id, sea, inside=None):
    """A run's downstream end at point e: (the next water's level or None, whether it is the sea's water) -- the next point's
    level, the downstream line's nearest point's, or the deeper channel the run's tail stands in (inside: (q, level))."""
    W = np.asarray(ln['W'], np.float64)
    pts = np.asarray(ln['pts'], np.float64)
    n = len(W)
    nxt = None
    if inside is not None:
        nxt = inside[1]
    elif e + 1 < n:
        nxt = float(W[e + 1])
    elif ln['down'] >= 0 and ln['down'] in by_id:
        d_ = by_id[ln['down']]
        dp = np.asarray(d_['pts'], np.float64)
        nxt = float(np.asarray(d_['W'])[int(np.argmin(np.hypot(*(dp - pts[e]).T)))])
    if nxt is not None and sea is not None:
        nxt = max(nxt, sea)      # (never under the sea: a lowered neighbour's level below it is the sea's water)
    to_sea = (e + 1 < n and (bool(ln['nav'][e + 1]) or (sea is not None and float(W[e + 1]) <= sea + SEA_ABOVE))) \
        or (inside is not None and sea is not None and inside[1] <= sea + SEA_ABOVE)
    if not to_sea and inside is None and e + 1 >= n and ln['down'] >= 0 and ln['down'] in by_id and sea is not None:
        # (the line's last point into its downstream line: the sea's water when that line's nearest point is navigable or at the
        # sea's level -- cwe_naval_hww's field gate, 11-15: ends 0.3-0.94 m over the sea stood capped there, a lip over it)
        d_ = by_id[ln['down']]
        q_ = int(np.argmin(np.hypot(*(np.asarray(d_['pts'], np.float64) - pts[e]).T)))
        to_sea = bool(d_['nav'][q_]) or float(np.asarray(d_['W'])[q_]) <= sea + SEA_ABOVE
    return nxt, to_sea


END_CLOSE = 16.0        # m: the strip past a ribbon's end a levee closes it over (two lattice cells)


def close_ends(ln, by_id, H, sp, origin, channel_width, other_water, lock, road, sea, drop, held):
    """The bank rule at a run's ENDS (the Sargot replay, 11-14: most of the floating water left stood past ends with no ground
    to cap them -- before a held hollow, a head leaving the sea channel). An end that neither falls into lower water nor finds
    ground LEVEE_FREE over its water within END_OUT: a levee across it (the channel's width, END_CLOSE m out) when no raise
    passes RIVER_LEVEE_MAX and none is locked or under a deck; else a downstream end's level comes down to the ground ahead
    (within BANK_CUT; the drop above it becomes a fall), else the end point is held (no ribbon: the run ends one point
    sooner, and the next pass tries that end). A head is never lowered (that would lower the whole run): levee, or held.
    H, ln['W'], ln['slope'] change in place. -> (levee vertices, lowered ends, changed)."""
    if 'slope' not in ln:
        return 0, 0, False
    n0, n1 = H.shape
    pts = np.asarray(ln['pts'], np.float64)
    n = len(pts)
    t, _ = _normals(pts)
    W = np.asarray(ln['W'], np.float64).copy()
    wbt = ln.get('wbt')
    sl = np.asarray(ln['slope'], bool) & np.array([(ln['id'], q) not in drop for q in range(n)])
    levees, lowered, changed = 0, 0, False
    ends = []
    k = 0
    while k < n:
        if not sl[k]:
            k += 1
            continue
        e = k
        while e + 1 < n and sl[e + 1]:
            e += 1
        if e > k:
            ends += [(k, -1.0), (e, 1.0)]
        k = e + 1
    for q, s in ends:
        if inside_other(H, sp, origin, pts[q], W[q], ln['id'], other_water) is not None:
            continue
        if s > 0:
            nxt, to_sea = next_water(ln, q, by_id, sea)
            if nxt is not None and np.isfinite(nxt) and (W[q] - nxt >= STEP_MIN[0] or (to_sea and W[q] - nxt > 0.005)):
                continue      # (falls or ramps into the lower water: sections() closes it)
        elif q > 0 and np.isfinite(W[q - 1]) and W[q - 1] - W[q] >= STEP_MIN[0] and \
                inside_other(H, sp, origin, pts[q - 1], W[q - 1], ln['id'], other_water) is None:
            continue          # (a head under higher water above it: sections() draws the fall into it)
        tx, ty = s * t[q]
        x, y = pts[q]
        if end_reach(H, sp, origin, x, y, tx, ty, W[q]) is not None:
            continue
        half = channel_width(float(ln['w'][q]), False, None if wbt is None else wbt[q]) / 2
        a_ = np.arange(2.0, END_CLOSE + sp / 2, sp / 2)
        b_ = np.linspace(-half, half, max(3, int(2 * half / (sp / 2)) + 1))
        A, B = np.meshgrid(a_, b_)
        px, py = x + tx * A - ty * B, y + ty * A + tx * B
        fi, fj = np.floor((py - origin[1]) / sp).astype(int).ravel(), np.floor((px - origin[0]) / sp).astype(int).ravel()
        ii = np.clip(np.concatenate([fi, fi, fi + 1, fi + 1]), 0, n0 - 1)
        jj = np.clip(np.concatenate([fj, fj + 1, fj, fj + 1]), 0, n1 - 1)
        low = H[ii, jj] < W[q] + LEVEE_FREE
        raise_ = (W[q] + LEVEE_FREE) - H[ii, jj]
        blocked = (lock is not None and bool(lock[ii, jj][low].any())) or (road is not None and bool(road[ii, jj][low].any()))
        if low.any() and not blocked and float(raise_[low].max()) <= RIVER_LEVEE_MAX:
            H[ii[low], jj[low]] = np.float32(W[q] + LEVEE_FREE + 0.02)
            levees += int(low.sum())
            changed = True
            continue
        if s > 0:
            ds = np.arange(2.0, END_OUT + 2.0, 2.0)
            g = ground_at(H, sp, origin, x + tx * ds, y + ty * ds)
            lo = float(np.max(g)) - LEVEE_FREE - 0.05
            need = W[q] - lo
            if 0 < need <= BANK_CUT and (sea is None or lo > sea + SEA_ABOVE) and not pinned_below(ln, W, q, lo) \
                    and not cut_too_deep(ln, W, q, lo, sea):
                W[q:] = np.minimum(W[q:], lo)
                lowered += 1
                changed = True
                continue
        held.append((x, y, float(raise_[low].max()) if low.any() else 0.0, 'end'))
        ln['slope'][q] = False
        changed = True
    ln['W'] = np.minimum.accumulate(W).astype(np.float32)
    return levees, lowered, changed


def pinned_below(ln, W, q, lo):
    """A river port's point (ln['pins'], set by the builder's relevel_river_ports: its water was levelled onto W there) at or
    downstream of q whose level a lowering of W[q:] to lo would take down (cwe_naval_hww, 11-15: Rhotae's port levelled onto
    line 315 at 33.2 m, then the bank rule lowered the line to 29.7 m and the port's water was drawn nowhere)."""
    return any(p >= q and float(W[p]) > lo + 1e-3 for p in ln.get('pins', ()))


def cut_too_deep(ln, W, q, lo, sea=None):
    """A lowering of W[q:] to lo that would take any point more than BANK_CUT under its level before the bank rule
    (ln['_W0']): lowerings add up over passes and points -- line 221's hollow at k56 dragged k56-k96 23 m down, 16 m under
    their bed (the whole-map trace, 11-16; reach 190's buried water). Such a point is held instead.
    Not when the water comes down to within a step of the sea: a river meets the sea there whatever it planned (rm89g, 11-21:
    line 5's approach to its head of navigation, k55-k69, planned 34.8 m over ground at 22-28 m, was held at 29.6 m and hung
    over a dry 28 m sill in front of the sea)."""
    if sea is not None and lo <= sea + STEP_MIN[0]:
        return False
    W0 = ln.get('_W0')
    if W0 is None:
        return False
    tail, tail0 = np.asarray(W[q:], np.float64), np.asarray(W0[q:], np.float64)
    hit = tail > lo
    return bool(hit.any() and float((tail0[hit] - lo).max()) > BANK_CUT)


def bank_fix(lines, H, sp, origin, channel_width, lock=None, road=None, bank=10.0, passes=4, log=print, sea=None):
    """Water never ends in mid-air: per sloped point, each side's edge must find ground BURY m over the water within its reach.
    Where it doesn't: the low vertices along that side (from the channel's bank out to the reach, ground under W + LEVEE_FREE)
    are raised to W + LEVEE_FREE when no raise passes RIVER_LEVEE_MAX and none is a settlement's own ground or a road (lock) or
    under a bridge deck (road: deck_mask);
    otherwise the point's level comes down to the lowest ground there less 0.05 (never more than BANK_CUT; the levels below
    follow, never rising downstream), and the channel's bed under the lowered water is cut to keep its depth.
    H is changed in place. -> dict(levees vertices, lowered points, held: [(x, y, need m, why)])."""
    n0, n1 = H.shape
    levees, lowered, held = 0, 0, []
    joined = 0
    end_levees, end_lowered = 0, 0
    drop = set()
    other_water = water_index(lines, channel_width)
    by_id = {ln['id']: ln for ln in lines}
    for ln in lines:
        if 'W' in ln:
            ln['_W0'] = np.asarray(ln['W'], np.float64).copy()     # (cut_too_deep: each point's level before the bank rule)
    for pass_ in range(passes):
        changed = False
        if CONFLUENCE_CAP[0] and pass_ > 0:
            other_water = water_index(lines, channel_width)    # (D134 D: the levels the last pass lowered)
        for ln in lines:
            if 'slope' not in ln or not np.any(ln['slope']):
                continue
            pts = np.asarray(ln['pts'], np.float64)
            _, nrm = _normals(pts)
            rad = _radius(pts)
            W = np.asarray(ln['W'], np.float64)
            wbt = ln.get('wbt')
            for q in np.nonzero(ln['slope'])[0]:
                half = channel_width(float(ln['w'][q]), False, None if wbt is None else wbt[q]) / 2
                # (the reach sections() searches: on a tight bend it is shorter, and a bank found past it here left that
                # section's side without one -- the Sargot replay's open edges)
                reach = section_reach(half, bank, rad[q])
                x, y = pts[q]
                if inside_other(H, sp, origin, (x, y), W[q], ln['id'], other_water) is not None:
                    continue      # (inside another, lower channel: a tributary's tail or a head, which its ribbon skips -- sections' rule)
                if OVERLAP_JOIN[0]:
                    # (D134, 2026-11-30: step C shapes each vertex by its NEAREST channel after this rule, so where this channel's own
                    # cross-section reaches into a lower channel's half width, that channel's bed takes its bank: vc11's line 7
                    # k53-56 (W 58.1) beside line 23 (52.9), 34 m apart, its west side left 6-8 m over line 23's bed. Water that
                    # overlaps is one water: the level comes down to the lower channel's where they first meet, a fall there.)
                    lv_o = None
                    for t_ in np.linspace(0.0, half, OVERLAP_SAMPLES):
                        for s_ in (1.0, -1.0):
                            o_ = other_water(x + s_ * nrm[q][0] * t_, y + s_ * nrm[q][1] * t_, ln['id'], W[q] - LEVEE_FREE)
                            if o_ is not None and (lv_o is None or o_ < lv_o):
                                lv_o = o_
                    if lv_o is not None:
                        if W[q] - lv_o > BANK_CUT or cut_too_deep(ln, W, q, lv_o, sea):
                            held.append((x, y, W[q] - lv_o, 'overlap'))
                            drop.add((ln['id'], int(q)))
                            continue
                        if not pinned_below(ln, W, q, lv_o):
                            W[q:] = np.minimum(W[q:], lv_o)
                            joined += 1
                            changed = True
                for s in (1.0, -1.0):
                    nx, ny = s * nrm[q]
                    if edge(H, sp, origin, x, y, nx, ny, half, W[q], reach) is not None:
                        continue
                    ds = np.arange(half + bank * 0.5, reach + sp, sp / 2)
                    # (the four vertices round each sample: the edge search reads the ground bilinearly)
                    fi, fj = np.floor((y + ny * ds - origin[1]) / sp).astype(int), np.floor((x + nx * ds - origin[0]) / sp).astype(int)
                    ii = np.clip(np.concatenate([fi, fi, fi + 1, fi + 1]), 0, n0 - 1)
                    jj = np.clip(np.concatenate([fj, fj + 1, fj, fj + 1]), 0, n1 - 1)
                    low = H[ii, jj] < W[q] + LEVEE_FREE
                    raise_ = (W[q] + LEVEE_FREE) - H[ii, jj]
                    blocked = (lock is not None and bool(lock[ii, jj][low].any())) or (road is not None and bool(road[ii, jj][low].any()))
                    if low.any() and not blocked and float(raise_[low].max()) <= RIVER_LEVEE_MAX:
                        # (a hair over LEVEE_FREE: float32 heights exactly at it read under it in edge()'s bilinear)
                        H[ii[low], jj[low]] = np.float32(W[q] + LEVEE_FREE + 0.02)
                        levees += int(low.sum())
                        changed = True
                        continue
                    # (down to LEVEE_FREE under the lowest ground there, so edge() then finds that ground a bank: lowering only
                    # to the ground left the side still bankless, the water still ending in mid-air -- the replay)
                    lo = float(H[ii, jj].min()) - LEVEE_FREE - 0.05
                    need = W[q] - lo
                    if need <= 0:
                        continue
                    deep_ = need > BANK_CUT or cut_too_deep(ln, W, q, lo, sea)
                    if deep_ or pinned_below(ln, W, q, lo):
                        held.append((x, y, need, 'lock' if blocked else 'deep' if deep_ else 'port'))
                        drop.add((ln['id'], int(q)))
                        continue
                    W[q:] = np.minimum(W[q:], lo)
                    lowered += 1
                    changed = True
            ln['W'] = np.minimum.accumulate(W).astype(np.float32)
            lv_, lo_, ch_ = close_ends(ln, by_id, H, sp, origin, channel_width, other_water, lock, road, sea, drop, held)
            end_levees += lv_
            end_lowered += lo_
            changed |= ch_
        if not changed:
            break
    # A point whose water would have to come down more than BANK_CUT to meet its banks (the plan pooled it across a hollow of the
    # stitched ground, 20-30 m over the floor: the Sargot replay, line 6) gets no ribbon: water can't stand there, and a gorge
    # is against the rules. Today's fill does the same (--water-fill-drop: a body whose rim lies too far under it is left out).
    # The run splits there; its ends are capped or fall. Listed in the log ('held').
    for ln in lines:
        if 'slope' in ln:
            for (lid, q) in drop:
                if lid == ln['id']:
                    ln['slope'][q] = False
    if sea is not None:
        # (a level lowered to the sea's is the sea's water: no ribbon -- a ribbon a few cm under the sea drew a lip, the replay)
        for ln in lines:
            if 'slope' in ln:
                ln['slope'] = ln['slope'] & (np.asarray(ln['W']) > sea + SEA_ABOVE)
    # The falls again: a level lowered to its bank makes a new drop after surface() chose them (the replay: 58.3 -> 53.1 m in one
    # interval, drawn as a 40 % ramp with no step bit). An interval whose drop passes the grade by STEP_MIN or more is a fall.
    for ln in lines:
        if 'slope' in ln and np.any(ln['slope']):
            ln['steps'] = refalls(ln)
    up = upland_levees(lines, H, sp, origin, channel_width, other_water, lock=lock, road=road, bank=bank, log=log)
    held = list({(round(float(x), 1), round(float(y), 1), why): (float(x), float(y), float(nd), why) for x, y, nd, why in held}.values())
    log(f'water slopes, bank rule: {levees} levee vertices (at most {RIVER_LEVEE_MAX:g} m), {lowered} points lowered to their bank; '
        + (f'{joined} points joined to the lower channel their own overlaps (D134); ' if OVERLAP_JOIN[0] else '') +
        f'at the ends {end_levees} levee vertices, {end_lowered} ends lowered; {len(held)} points held (lowering past {BANK_CUT:g} m, '
        f'or an end no levee closes: listed)' +
        (': ' + '; '.join(f'({x:.0f},{y:.0f}) {nd:.1f} m {why}' for x, y, nd, why in sorted(held, key=lambda h: -h[2])[:8]) if held else ''))
    for ln in lines:
        ln.pop('_W0', None)
        if sea is not None and 'W' in ln:
            # (never under the sea: a lowering towards it -- cut_too_deep's exemption -- may aim at ground below it, but there the
            # water is the sea's own, at its level; plan's rule)
            ln['W'] = np.maximum(np.asarray(ln['W']), np.float32(sea)).astype(np.float32)
    return dict(levees=levees, lowered=lowered, held=held, end_levees=end_levees, end_lowered=end_lowered, joined=joined, **up)


def upland_levees(lines, H, sp, origin, channel_width, other_water, lock=None, road=None, bank=10.0, log=print):
    """--river-upland reaches (flat, navigable at their own level; S5's inland-nav design) under the bank rule's levee half only
    (R-50 / S5 split, 2026-11-15): each upland point's two sides must find ground LEVEE_FREE over its reach's W within its reach;
    where they don't, the low vertices are raised to W + LEVEE_FREE when no raise passes RIVER_LEVEE_MAX and none is lock, road
    or deck. Never lowered: a reach is one level, and one point lowered brought the whole reach down and cascaded the fill's caps
    below (S5's replay). A side no levee closes is listed (upland_open: x, y, need m, why, line, k) -- where rivers.plan's upland
    block should start a new reach (S5). No 'up' on the lines (--river-upland off): nothing happens.
    -> dict(upland_levees vertices, upland_open)."""
    n0, n1 = H.shape
    lev, open_ = 0, []
    for ln in lines:
        if 'up' not in ln or not np.any(ln['up']):
            continue
        pts = np.asarray(ln['pts'], np.float64)
        _, nrm = _normals(pts)
        rad = _radius(pts)
        W = np.asarray(ln['W'], np.float64)
        wbt = ln.get('wbt')
        for q in np.nonzero(np.asarray(ln['up'], bool) & ~np.asarray(ln['nav'], bool))[0]:
            half = channel_width(float(ln['w'][q]), True, None if wbt is None else wbt[q]) / 2
            reach = section_reach(half, bank, rad[q])
            x, y = pts[q]
            if inside_other(H, sp, origin, (x, y), W[q], ln['id'], other_water) is not None:
                continue
            for s in (1.0, -1.0):
                nx, ny = s * nrm[q]
                if edge(H, sp, origin, x, y, nx, ny, half, W[q], reach) is not None:
                    continue
                ds = np.arange(half + bank * 0.5, reach + sp, sp / 2)
                fi, fj = np.floor((y + ny * ds - origin[1]) / sp).astype(int), np.floor((x + nx * ds - origin[0]) / sp).astype(int)
                ii = np.clip(np.concatenate([fi, fi, fi + 1, fi + 1]), 0, n0 - 1)
                jj = np.clip(np.concatenate([fj, fj + 1, fj, fj + 1]), 0, n1 - 1)
                low = H[ii, jj] < W[q] + LEVEE_FREE
                if not low.any():
                    continue
                raise_ = (W[q] + LEVEE_FREE) - H[ii, jj]
                blocked = (lock is not None and bool(lock[ii, jj][low].any())) or (road is not None and bool(road[ii, jj][low].any()))
                if not blocked and float(raise_[low].max()) <= RIVER_LEVEE_MAX:
                    H[ii[low], jj[low]] = np.float32(W[q] + LEVEE_FREE + 0.02)
                    lev += int(low.sum())
                else:
                    open_.append((float(x), float(y), float(raise_[low].max()), 'lock' if blocked else 'deep', ln['id'], int(q)))
    if lev or open_:
        log(f'water slopes, upland levees: {lev} levee vertices (at most {RIVER_LEVEE_MAX:g} m); {len(open_)} upland sides no levee '
            f'closes (a new reach for rivers.plan)' + (': ' + '; '.join(f'line {l} k {k} ({x:.0f},{y:.0f}) {nd:.1f} m {w}' for x, y, nd, w, l, k in sorted(open_, key=lambda o: -o[2])[:8]) if open_ else ''))
    return dict(upland_levees=lev, upland_open=open_)


def deck_mask(shape, sp, decks, r=None):
    """The height-grid vertices under (within r m of) each bridge deck's span a -> b (grid-local metres, as bridges.py gives
    them): no levee there (it would raise ground under a deck: the hybrid lane's review, 11-14)."""
    m = np.zeros(shape, bool)
    r = sp if r is None else r
    for a, b in decks:
        a = np.asarray(a, np.float64); b = np.asarray(b, np.float64)
        L = max(float(np.hypot(*(b - a))), 1e-6)
        for s in np.arange(0.0, L + sp / 2, sp / 2):
            x, y = a + (b - a) * (s / L)
            k = int(r / sp) + 1
            i, j = int(round(y / sp)), int(round(x / sp))
            i0, i1, j0, j1 = max(0, i - k), min(shape[0], i + k + 1), max(0, j - k), min(shape[1], j + k + 1)
            if i0 < i1 and j0 < j1:
                ii, jj = np.mgrid[i0:i1, j0:j1]
                m[i0:i1, j0:j1] |= np.hypot(jj * sp - x, ii * sp - y) <= r
    return m


def recut(lines, H, sp, origin, channel_width, depth=3.5, lock=None):
    """After bank_fix lowered levels: the channel under each sloped point no higher than W - depth (only ever lowering, at most
    BANK_CUT under where it stood), never on `lock` (settlements' own ground and the roads: the carve's rule -- a ford is a
    road crossing with no bridge, and its causeway stays)."""
    n0, n1 = H.shape
    cut = 0
    for ln in lines:
        if 'slope' not in ln:
            continue
        wbt = ln.get('wbt')
        sl = np.asarray(ln['slope'], bool)
        t, _ = _normals(ln['pts'])
        nl = len(sl)
        for q in np.nonzero(sl)[0]:
            x, y = ln['pts'][q]
            half = channel_width(float(ln['w'][q]), False, None if wbt is None else wbt[q]) / 2
            r = int(half / sp) + 1
            i, j = int(round((y - origin[1]) / sp)), int(round((x - origin[0]) / sp))
            i0, i1, j0, j1 = max(0, i - r), min(n0, i + r + 1), max(0, j - r), min(n1, j + r + 1)
            if i0 >= i1 or j0 >= j1:
                continue
            ii, jj = np.mgrid[i0:i1, j0:j1]
            X, Y = origin[0] + jj * sp - x, origin[1] + ii * sp - y
            d = np.hypot(X, Y)
            bed = float(ln['W'][q]) - depth * (1 - (d / max(half, 1e-3)) ** 2.5)
            sub = H[i0:i1, j0:j1]
            m = (d <= half) & (sub > bed + 0.05)
            # (a run's end cuts no further than its own point's line: the disc past it took away the ground that caps the end,
            # which bank_fix had just found or built -- the Sargot replay, line 6 at its held hollow, the water open again)
            along = X * t[q][0] + Y * t[q][1]
            if q + 1 >= nl or not sl[q + 1]:
                m &= along <= 0
            if q == 0 or not sl[q - 1]:
                m &= along >= 0
            if lock is not None:
                m &= ~lock[i0:i1, j0:j1]
            sub[m] = np.maximum(bed[m], sub[m] - BANK_CUT)
            cut += int(m.sum())
    return cut


# ------------------------------------------------------------------------------------------------------- per vertex

def level_grid(secs, shape, sp, origin):
    """The sloped water per height-grid vertex (nan where none): each vertex inside a ribbon quad (two triangles per section
    pair, as drawn) takes the ribbon's level there; the fall faces are left out (no standing water on them)."""
    S = np.full(shape, np.nan, np.float32)
    for a, b in zip(secs, secs[1:]):
        if a['reach'] != b['reach'] or a['fall']:
            continue
        quad = [(a['lx'], a['ly'], a['W']), (a['rx'], a['ry'], a['W']), (b['rx'], b['ry'], b['W']), (b['lx'], b['ly'], b['W'])]
        for tri in ((quad[0], quad[1], quad[2]), (quad[0], quad[2], quad[3])):
            raster_tri(S, tri, sp, origin, np.fmax)
    return S


def raster_tri(G, tri, step, origin, combine, offset=0.0):
    """Write the triangle's planar level into grid G (point (i, j) at origin + ((j + offset), (i + offset)) * step) where the
    point lies inside it; `combine` (np.fmax / np.fmin) where G already holds a level."""
    (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = tri
    den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
    if abs(den) < 1e-9:
        return
    xs, ys = (x0, x1, x2), (y0, y1, y2)
    j0 = max(0, int(math.floor((min(xs) - origin[0]) / step - offset)))
    j1 = min(G.shape[1] - 1, int(math.ceil((max(xs) - origin[0]) / step - offset)))
    i0 = max(0, int(math.floor((min(ys) - origin[1]) / step - offset)))
    i1 = min(G.shape[0] - 1, int(math.ceil((max(ys) - origin[1]) / step - offset)))
    if j0 > j1 or i0 > i1:
        return
    jj, ii = np.meshgrid(np.arange(j0, j1 + 1), np.arange(i0, i1 + 1))
    X = origin[0] + (jj + offset) * step
    Y = origin[1] + (ii + offset) * step
    l0 = ((y1 - y2) * (X - x2) + (x2 - x1) * (Y - y2)) / den
    l1 = ((y2 - y0) * (X - x2) + (x0 - x2) * (Y - y2)) / den
    l2 = 1 - l0 - l1
    m = (l0 >= -1e-6) & (l1 >= -1e-6) & (l2 >= -1e-6)
    if not m.any():
        return
    z = (l0 * z0 + l1 * z1 + l2 * z2).astype(np.float32)
    sub = G[i0:i1 + 1, j0:j1 + 1]
    sub[m] = combine(sub[m], z[m])


def merge_into(water_level, water_deep, S, H):
    """The fill's per-vertex water (water_level, water_deep) with the sloped surface added where it stands over the ground."""
    wet = np.isfinite(S) & (H < S)
    if water_level is not None:
        water_level[wet] = np.maximum(water_level[wet], S[wet])
    if water_deep is not None:
        water_deep |= np.isfinite(S) & (H < S - 0.8)
    return int(wet.sum())


# ------------------------------------------------------------------------------------------------------------ falls props

def falls_props(secs, flows=None):
    """(kind, x, y, z, yaw, scale) per fall face, water_fill.FALL_PROPS' kinds: foam along the foot (>= FALL_FOAM m), a sound
    at the middle, waterfall_a over FALL_WATERFALL m (scaled drop / WATERFALL_H; origin at the lower water, as falls_xml)."""
    out = []
    for a, b in zip(secs, secs[1:]):
        if not a['fall'] or a['reach'] != b['reach']:
            continue
        drop = a['W'] - b['W']
        yaw = math.atan2(b['y'] - a['y'], b['x'] - a['x'])
        cx, cy = (a['x'] + b['x']) / 2, (a['y'] + b['y']) / 2
        out.append(('sound', cx, cy, b['W'] + drop / 2, yaw, 1.0))
        if drop >= FALL_FOAM:
            w = 2 * a['half']
            for f in np.linspace(-0.4, 0.4, max(2, int(w / 12.0))):
                out.append(('foam', b['x'] + (b['lx'] - b['x']) * f * 2 * a['half'] / max(math.hypot(b['lx'] - b['x'], b['ly'] - b['y']), 1e-3),
                            b['y'] + (b['ly'] - b['y']) * f * 2 * a['half'] / max(math.hypot(b['lx'] - b['x'], b['ly'] - b['y']), 1e-3), b['W'], yaw, 1.0))
        if drop >= FALL_WATERFALL:
            out.append(('waterfall', cx, cy, b['W'], yaw, drop / WATERFALL_H))
    return out


# ------------------------------------------------------------------------------------------------------------ builder

def unsloped(Wl, lines, sp, origin, channel_width, bank=10.0, sea=None):
    """The carve's upper-reach water (Wl) without the sloped channels (their vertices within half + a quarter bank + one cell of
    a sloped point: the carve's own 'inside'), for water_fill.river_bodies: the ribbons carry those, not flat pools.
    sea: also without the water at the sea's level (within SEA_ABOVE: points the sloped surface brought down to the sea are the
    sea's water, drawn by the global sea over their carved bed) -- cwe_naval_hw2's tour 20261115_173439, line 221's mouth: the
    fill drew them as two 26.9 m rectangles (305 x 610 m) beside the sea, pale and hard-edged."""
    out = Wl.copy()
    if sea is not None:
        out[out <= sea + SEA_ABOVE] = np.nan
    n0, n1 = Wl.shape
    for ln in lines:
        if 'slope' not in ln or not np.any(ln['slope']):
            continue
        wbt = ln.get('wbt')
        for q in np.nonzero(ln['slope'])[0]:
            x, y = ln['pts'][q]
            h = channel_width(float(ln['w'][q]), False, None if wbt is None else wbt[q]) / 2 + 0.25 * bank + sp
            r = int(h / sp) + 1
            i, j = int(round((y - origin[1]) / sp)), int(round((x - origin[0]) / sp))
            i0, i1, j0, j1 = max(0, i - r), min(n0, i + r + 1), max(0, j - r), min(n1, j + r + 1)
            if i0 >= i1 or j0 >= j1:
                continue
            ii, jj = np.mgrid[i0:i1, j0:j1]
            sub = out[i0:i1, j0:j1]
            sub[np.hypot(origin[0] + jj * sp - x, origin[1] + ii * sp - y) <= h] = np.nan
    return out


def hydraulic_flow(lines, channel_width, log=print):
    """(R-133 step 3, --river-hydraulics) A line_flow for the sloped lines from 1D hydraulics: per point (dx, dy, speed, foam) as
    rivers.line_flow returns, with each line's full result kept in ln['hyd'] for water_hydraulics_<scene>.tsv. The catchment is
    ln['area'] (river_data: the full map's network) where the lines carry it, else hydraulics.catchment_area over these lines
    (a window's own network: a river the window cuts off loses its upstream area, logged)."""
    import hydraulics as hy
    have = all('area' in ln for ln in lines)
    A = {ln['id']: np.asarray(ln['area'], float) for ln in lines} if have else hy.catchment_area(lines)
    if not have:
        log('water slopes: --river-hydraulics: no full-map catchment on the lines (use --river-network-full on a window): '
            'areas from these lines alone')

    def flow(ln):
        pts = np.asarray(ln['pts'], np.float64)
        n = len(pts)
        seg = seg_lengths(pts)
        s = np.concatenate([[0.0], np.cumsum(seg)])
        nav = np.asarray(ln['nav'], bool)
        wbt = ln.get('wbt')
        w = np.array([channel_width(float(ln['w'][k]), bool(nav[k]), None if wbt is None else wbt[k]) for k in range(n)])
        Q = hy.discharge(np.maximum.accumulate(A[ln['id']]))
        r = hy.line(np.asarray(ln['W'], float), s, w, _radius(pts), Q, [(k, d) for k, d in ln.get('steps', [])])
        r['w'] = w
        r['area'] = A[ln['id']]
        ln['hyd'] = r
        t, _ = _normals(pts)
        return [(float(t[k, 0]), float(t[k, 1]), float(r['v'][k]), float(r['foam'][k])) for k in range(n)]
    return flow


HYD_COLS = ('line', 'k', 'x', 'y', 'W', 'area km2', 'Q m3/s', 'width m', 'depth m', 'speed m/s', 'Froude', 'slope', 'bank m', 'foam',
            'fall', 'jump')
HYD_HEADER = ('# water_hydraulics v1 (R-133 step 3, water_slopes.py --river-hydraulics): one row per sloped centreline point; '
              'scene metres.\n# ' + '\t'.join(HYD_COLS) + '\n')


def write_hydraulics(path, lines, origin):
    """water_hydraulics_<scene>.tsv: each sloped line's 1D hydraulics (ln['hyd'], hydraulic_flow), the rasters step C starts from."""
    with open(path, 'w', newline='\n', encoding='utf-8') as fh:
        fh.write(HYD_HEADER)
        for ln in lines:
            r = ln.get('hyd')
            if r is None or 'slope' not in ln:
                continue
            for k in np.flatnonzero(np.asarray(ln['slope'], bool)):
                x, y = ln['pts'][k]
                row = [str(ln['id']), str(int(k)), f'{x - origin[0]:.2f}', f'{y - origin[1]:.2f}', f"{float(ln['W'][k]):.3f}",
                       f"{r['area'][k]:.1f}", f"{r['Q'][k]:.3f}", f"{r['w'][k]:.1f}", f"{r['d'][k]:.3f}", f"{r['v'][k]:.3f}",
                       f"{r['Fr'][k]:.3f}", f"{r['S'][k]:.5f}", f"{r['bank'][k]:.3f}", f"{r['foam'][k]:.2f}", str(int(r['fall'][k])),
                       str(int(r['jump'][k]))]
                fh.write('\t'.join(row) + '\n')


def finish(lines, H, sp, origin, channel_width, line_flow, water_level, water_deep, ribbons_path, log=print, sea=None):
    """At the end of the build's water (after the fill and its redo, on the final heights): the ribbons, their water merged into
    the fill's per-vertex water (the countryside, flora, navmesh and boats read it), the file written. -> (sections, props)."""
    secs = sections(lines, H, sp, origin, channel_width, sea=sea)
    S = level_grid(secs, H.shape, sp, origin)
    wet = merge_into(water_level, water_deep, S, H)
    flow = {}
    if HYDRAULICS[0]:
        line_flow = hydraulic_flow(lines, channel_width, log=log)
    for ln in lines:
        if 'slope' in ln and np.any(ln['slope']):
            for k, f in enumerate(line_flow(ln)):
                flow[(ln['id'], k)] = f
    scene = [dict(s, x=s['x'] - origin[0], y=s['y'] - origin[1], lx=s['lx'] - origin[0], ly=s['ly'] - origin[1],
                  rx=s['rx'] - origin[0], ry=s['ry'] - origin[1]) for s in secs]          # (scene metres, as water_planes_*.tsv)
    write(ribbons_path, scene, flow)
    if HYDRAULICS[0]:
        hp = ribbons_path.replace('water_ribbons_', 'water_hydraulics_')
        write_hydraulics(hp, lines, origin)
        hy_ = [ln['hyd'] for ln in lines if 'hyd' in ln and np.any(ln.get('slope', False))]
        if hy_:
            m_ = [np.asarray(ln['slope'], bool) for ln in lines if 'hyd' in ln and np.any(ln.get('slope', False))]
            v_ = np.concatenate([h['v'][m] for h, m in zip(hy_, m_)])
            fr_ = np.concatenate([h['Fr'][m] for h, m in zip(hy_, m_)])
            log(f'water slopes: --river-hydraulics -> {hp}: speed p10/50/90 ' + '/'.join(f'{np.percentile(v_, p):.2f}' for p in (10, 50, 90))
                + f' m/s, Froude over 1 on {100.0 * float((fr_ > 1).mean()):.1f} % of points')
    props = falls_props(scene)
    summary(lines, secs, log=log)
    log(f'water slopes: {len(secs)} ribbon sections -> {ribbons_path}; {wet} height-grid vertices under sloped water; '
        f'{sum(1 for p in props if p[0] == "waterfall")} waterfalls, {sum(1 for p in props if p[0] == "foam")} foam, '
        f'{sum(1 for p in props if p[0] == "sound")} sounds')
    return scene, props


# ------------------------------------------------------------------------------------------------------------- the file

HEADER = ('# water_ribbons v1 (R-50, water_slopes.py): one row per cross-section, downstream within a reach; scene metres.\n'
          '# reach\tline\tk\tx\ty\tW\tlx\tly\trx\try\tfall (1: the next section is this fall\'s foot)\tmiss (1 left, 2 right, 4 an open end)\tspeed m/s\tfoam'
          '\t[z0..z4: the 5 vertex heights left to right, from the field: water_field.py v2 adds them]\n')


def write(path, secs, flow=None):
    """water_ribbons_<scene>.tsv; flow: {(line, k): (dx, dy, speed, foam)} (rivers.line_flow)."""
    with open(path, 'w', newline='\n', encoding='utf-8') as fh:
        fh.write(HEADER)
        for s in secs:
            f = flow.get((s['line'], s['k'])) if flow else None
            v, fo = (f[2], f[3]) if f else (0.0, 0.0)
            if s['fall']:
                fo = 1.0
            fh.write(f"{s['reach']}\t{s['line']}\t{s['k']}\t{s['x']:.2f}\t{s['y']:.2f}\t{s['W']:.3f}\t{s['lx']:.2f}\t{s['ly']:.2f}\t"
                     f"{s['rx']:.2f}\t{s['ry']:.2f}\t{s['fall']}\t{s['miss']}\t{v:.2f}\t{fo:.2f}\n")


def read(path):
    out = []
    for line in open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip('\n').split('\t')
        out.append(dict(reach=int(f[0]), line=int(f[1]), k=int(f[2]), x=float(f[3]), y=float(f[4]), W=float(f[5]), lx=float(f[6]),
                        ly=float(f[7]), rx=float(f[8]), ry=float(f[9]), fall=int(f[10]), miss=int(f[11]),
                        speed=float(f[12]) if len(f) > 12 else 0.0, foam=float(f[13]) if len(f) > 13 else 0.0))
    return out


def summary(lines, secs, log=print):
    """The river numbers for the log: km of sloped surface by grade band, falls by height band, the bank misses."""
    g = grades(lines)
    bands = ((0, 0.002), (0.002, 0.01), (0.01, 0.02), (0.02, 1.0))
    km = [sum(L for gr, L in g if lo <= gr < hi) / 1000 for lo, hi in bands]
    drops = [a['W'] - b['W'] for a, b in zip(secs, secs[1:]) if a['fall'] and a['reach'] == b['reach']]
    d = np.array(drops) if drops else np.zeros(0)
    miss = sum(1 for s in secs if s['miss'])
    log(f'water slopes numbers: sloped km by grade <0.2 % {km[0]:.1f}, 0.2-1 % {km[1]:.1f}, 1-2 % {km[2]:.1f}, >2 % {km[3]:.1f}; '
        f'{len(d)} falls (1-2.5 m {int(((d >= 1) & (d < 2.5)).sum())}, 2.5-8 m {int(((d >= 2.5) & (d < 8)).sum())}, 8 m+ {int((d >= 8).sum())}); '
        f'{len(secs)} sections in {len({s["reach"] for s in secs})} ribbons, {miss} sections with a side that found no bank')
    return dict(km=km, falls=d, miss=miss)
