"""The sameness score (R-138, roadmap/BRIEF_VARIETY.md): how samey a world looks, computed from the inspector's tables. No pictures.

Three measures, on a built world's kit or a plan's (wi.py kit ... [--overlay]):

  U1 repeats   per kind of thing (sameness_kinds.tsv): of every two pieces of that kind standing within 50 m, 200 m and 1 km of
               each other, the share that are copies: the same mesh at the same size (sizes 10 % apart count as the same). Also the
               share that are copies in the same pose (turned within 20 degrees, leaning within 3), and the share of pieces with a
               copy of themselves within 50 m. 1 / share is the number of different looks a rider effectively sees together.
  U2 the ride  along the R1 ride (straight lines through the gates of its settlements): the placed kits (land places with their
               pieces, settlements) within 150 m of the rider, per km: how many, how many different by their set of pieces, and
               the longest stretch with none.
  U3 places    how alike a land place is to its three nearest places of its kind within 1.5 km, by its set of pieces (weighted
               Jaccard), and the share of places with an identical neighbour. Hamlets by every piece within 80 m.

A look has no colour here: the kit holds no tint (said in the report). A piece is judged where it stands in the plan (x, y).

  python -I wi.py sameness <module> <world> [--overlay DIR] [--base sameness_baseline_<world>.tsv] [--out FILE]

--base: every score of the baseline must hold (a score may not fall by more than 0.5 point); a fall exits 1. A kind this world
has none of, or too few to judge, is named NOT JUDGED and is not a fall (a plan's kit holds no own assets).
The pass marks are sameness_marks.tsv; a mark missed is a finding (rules U1, U2, U3: wi.py rules ... --only U1,U2,U3)."""
import collections
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402

NL, TAB = chr(10), chr(9)
RADII = (50.0, 200.0, 1000.0)
SIZE_STEP = 1.10          # sizes within 10 % are one look
TURN_STEP = 20.0          # degrees: one pose
LEAN_STEP = 3.0
DIRECT_MAX = 6000         # a kind with more pieces is counted on a grid (cell = radius / 5)
GRID_DIV = 5
LOOK_DIRECT = 3000        # on a grid, a look with fewer pieces is paired point by point (on its cells' centres)
MIN_PAIRS = 30            # fewer pairs within a radius: too few to judge
RIDE_REACH = 150.0
RIDE = ('town_V1', 'castle_village_V7_2', 'village_V1_1', 'castle_village_V1_1', 'town_V1')    # SARGOT_PEOPLE.md: the R1 ride
PLACE_REACH = 40.0        # a piece belongs to the nearest land place within this
HAMLET_REACH = 80.0
NEAR_K, NEAR_MAX = 3, 1500.0
TOL = 0.5                 # a score may fall by this against the baseline (rounding)
KINDS = os.path.join(HERE, 'sameness_kinds.tsv')
MARKS = os.path.join(HERE, 'sameness_marks.tsv')


def read_tsv(path):
    return [l.rstrip(NL).rstrip('\r').split(TAB) for l in open(path, encoding='utf-8') if l.strip() and not l.startswith('#')]


class Kinds:
    """sameness_kinds.tsv: class, where (regex on the row's kind and src, 'kind|src'), name (regex on the piece's name). First row
    that matches wins; class '-' leaves the piece out (counted, with the row's why)."""

    def __init__(self, path=KINDS):
        self.rows = [(c, re.compile(w, re.I), re.compile(n, re.I), why) for c, w, n, why in (r[:4] for r in read_tsv(path))]
        self.memo = {}

    def of(self, kind, src, name):
        k = (kind, src.split(':')[0] if not src.startswith('flora') else 'flora', name)
        v = self.memo.get(k)
        if v is None:
            where = kind + '|' + src
            v = next(((c, why) for c, w, n, why in self.rows if w.search(where) and n.search(name)), ('other prop', ''))
            self.memo[k] = v
        return v


def looks(M):
    """Per piece: the size bucket (its three axes' sizes, 10 % steps) and the pose bucket from its 3 x 4 frame."""
    A = M[:, :, :3].astype(np.float64)
    ax = np.round(np.log(np.sqrt((A * A).sum(1)).clip(1e-6)) / math.log(SIZE_STEP)).astype(np.int64)     # each axis' own size (its column)
    size = (ax[:, 0] + 50) + 100 * (ax[:, 1] + 50) + 10000 * (ax[:, 2] + 50)
    yaw = np.degrees(np.arctan2(A[:, 1, 0], A[:, 0, 0])) % 360.0
    up = A[:, :, 2] / np.linalg.norm(A[:, :, 2], axis=1).clip(1e-12)[:, None]
    lean = np.degrees(np.arccos(np.clip(up[:, 2], -1, 1)))
    lb = np.round(lean / LEAN_STEP).astype(np.int64)
    ld = np.where(lb > 0, np.floor((np.degrees(np.arctan2(up[:, 1], up[:, 0])) % 360.0) / 45.0).astype(np.int64) + 1, 0)
    pose = np.floor(yaw / TURN_STEP).astype(np.int64) + 100 * lb + 10000 * ld
    return size, pose


def pairs_direct(P, radii):
    """Pairs of points within each radius (each pair once), and per point the number of others within radii[0]."""
    n = len(P)
    out = np.zeros(len(radii), np.int64)
    near = np.zeros(n, np.int64)
    r2 = np.array(radii, np.float64) ** 2
    step = max(1, 4_000_000 // max(n, 1))
    for a in range(0, n, step):
        d = P[a:a + step, None, :] - P[None, :, :]
        d2 = (d * d).sum(-1)
        for k in range(len(radii)):
            c = (d2 <= r2[k]).sum(1)
            out[k] += c.sum()
            if k == 0:
                near[a:a + step] = c - 1
    return (out - n) // 2, near


class Grid:
    """Pair counts for a big kind: points snapped to cells of radius / 5, a disc of cells summed with an FFT."""

    def __init__(self, P, r):
        self.r, self.cell = r, r / GRID_DIV
        lo = P.min(0) - r - self.cell
        self.ij = np.floor((P - lo) / self.cell).astype(np.int64)
        self.shape = tuple(int(v) + GRID_DIV + 2 for v in self.ij.max(0))
        k = np.arange(-GRID_DIV, GRID_DIV + 1)
        disc = (k[:, None] ** 2 + k[None, :] ** 2 <= GRID_DIV ** 2).astype(np.float64)
        K = np.zeros(self.shape)
        for a in range(-GRID_DIV, GRID_DIV + 1):
            for b in range(-GRID_DIV, GRID_DIV + 1):
                K[a % self.shape[0], b % self.shape[1]] = disc[a + GRID_DIV, b + GRID_DIV]
        self.Kf = np.fft.rfft2(K)

    def pairs(self, sel):
        """Pairs within the radius among the points sel (indices), and per point the others within it."""
        ij = self.ij[sel]
        if len(ij) <= LOOK_DIRECT:
            p, near = pairs_direct(ij.astype(np.float64), (float(GRID_DIV),))
            return int(p[0]), near
        C = np.zeros(self.shape)
        np.add.at(C, (ij[:, 0], ij[:, 1]), 1.0)
        D = np.fft.irfft2(np.fft.rfft2(C) * self.Kf, s=self.shape)
        near = np.rint(D[ij[:, 0], ij[:, 1]]).astype(np.int64) - 1
        return int(near.sum() // 2), near


def groups(keys):
    """Indices grouped by equal rows of the integer array keys (n x k): lists of index arrays, groups of 2 or more only."""
    if len(keys) == 0:
        return []
    order = np.lexsort(keys.T[::-1])
    k = keys[order]
    cut = np.flatnonzero((k[1:] != k[:-1]).any(1)) + 1
    return [g for g in np.split(order, cut) if len(g) > 1]


def repeats(P, shape, size, pose, radii=RADII):
    """One kind's repeat measures. P: n x 2. Returns dict(n, pairs[r], alike[r], pose[r], twin50, twin50_pose, looks, worst)
    where worst is a list of (shape id, copies, copy pairs within radii[0])."""
    n = len(P)
    out = dict(n=n, pairs=[], alike=[], pose=[], twin50=0.0, twin50_pose=0.0, looks=0, worst=[], method='direct' if n <= DIRECT_MAX else 'grid')
    if n == 0:
        return out
    Lk = np.stack([shape, size], 1)
    Pk = np.stack([shape, size, pose], 1)
    out['looks'] = len(np.unique(Lk, axis=0))
    gl, gp = groups(Lk), groups(Pk)
    twin = np.zeros(n, bool)
    twinp = np.zeros(n, bool)
    worst = collections.Counter()
    copies = collections.Counter()
    if n <= DIRECT_MAX:
        tot, _ = pairs_direct(P, radii)
        same = np.zeros(len(radii), np.int64)
        samep = np.zeros(len(radii), np.int64)
        for g in gl:
            p, near = pairs_direct(P[g], radii)
            same += p
            twin[g] = near > 0
            worst[int(shape[g[0]])] += int(p[0])
            copies[int(shape[g[0]])] += len(g)
        for g in gp:
            p, near = pairs_direct(P[g], radii)
            samep += p
            twinp[g] = near > 0
    else:
        tot, same, samep = [], [], []
        for k, r in enumerate(radii):
            G = Grid(P, r)
            tot.append(G.pairs(np.arange(n))[0])
            s = 0
            for g in gl:
                p, near = G.pairs(g)
                s += p
                if k == 0:
                    twin[g] = near > 0
                    worst[int(shape[g[0]])] += p
                    copies[int(shape[g[0]])] += len(g)
            same.append(s)
            s = 0
            for g in gp:
                p, near = G.pairs(g)
                s += p
                if k == 0:
                    twinp[g] = near > 0
            samep.append(s)
    for k in range(len(radii)):
        t = int(tot[k])
        out['pairs'].append(t)
        out['alike'].append(min(1.0, int(same[k]) / t) if t >= MIN_PAIRS else None)
        out['pose'].append(min(1.0, int(samep[k]) / t) if t >= MIN_PAIRS else None)
    out['twin50'] = float(twin.mean())
    out['twin50_pose'] = float(twinp.mean())
    out['worst'] = [(s, copies[s], c) for s, c in worst.most_common(5) if c > 0]
    return out


def score(alike):
    """0-100: 100 = no two alike. The mean over the radii that could be judged."""
    v = [a for a in alike if a is not None]
    return None if not v else 100.0 * (1.0 - sum(v) / len(v))


def classify(W, kinds=None):
    """Per instance its class (or None), and the left-out counts by reason."""
    kinds = kinds or Kinds()
    n = len(W.rows)
    cls = np.empty(n, object)
    left = collections.Counter()
    for i, r in enumerate(W.rows.base):
        c, why = kinds.of(r[4], r[1], r[5])
        if c == '-':
            left[why] += 1
            c = None
        cls[i] = c
    F = W.rows.F
    if F is not None:
        nb = W.rows.nb
        meta = W.rows.names['meta']
        per = {}
        for t in (False, True):
            for s in np.unique(F['shape'][F['tree'] == t]):
                per[(t, int(s))] = kinds.of('flora_tree' if t else 'flora', 'flora:', meta[int(s)])
        key = F['shape'].astype(np.int64) * 2 + F['tree']
        for (t, s), (c, why) in per.items():
            m = key == s * 2 + int(t)
            if c == '-':
                left[why] += int(m.sum())
                c = None
            cls[nb:][m] = c
    return cls, left


def u1(W, cls):
    P = W.M[:, :2, 3].astype(np.float64)
    size, pose = looks(W.M)
    out = {}
    for c in sorted({c for c in cls if c}):
        m = np.flatnonzero(cls == c)
        r = repeats(P[m], W.shape[m].astype(np.int64), size[m], pose[m])
        r['worst'] = [(W.shapes[s][0], k, p) for s, k, p in r['worst']]
        out[c] = r
    return out


# ---- kits: land places and their pieces ----

def places(M, scene):
    p = os.path.join(M, f'land_places_{scene}.tsv')
    out = []
    for r in (read_tsv(p) if os.path.exists(p) else ()):
        try:
            out.append(dict(id=r[0], kind=r[1], x=float(r[2]), y=float(r[3]), culture=r[13] if len(r) > 13 else ''))
        except (ValueError, IndexError):
            pass
    return out


def nearest(P, Q, reach):
    """For each point of P the index of the nearest point of Q within reach, or -1."""
    out = np.full(len(P), -1, np.int64)
    if len(Q) == 0 or len(P) == 0:
        return out
    cell = reach
    buckets = collections.defaultdict(list)
    for j, (cx, cy) in enumerate(np.floor(Q / cell).astype(np.int64)):
        buckets[(int(cx), int(cy))].append(j)
    for i, (x, y) in enumerate(P):
        cx, cy = int(math.floor(x / cell)), int(math.floor(y / cell))
        best, bd = -1, reach * reach
        for a in (cx - 1, cx, cx + 1):
            for b in (cy - 1, cy, cy + 1):
                for j in buckets.get((a, b), ()):
                    d = (Q[j, 0] - x) ** 2 + (Q[j, 1] - y) ** 2
                    if d <= bd:
                        best, bd = j, d
        out[i] = best
    return out


def bucket(n):
    return 1 if n == 1 else 2 if n == 2 else 4 if n <= 4 else 8 if n <= 8 else 16


def kits(W, cls, pl):
    """Each land place's pieces: the placed, classed things that are not settlement pieces, plants in cells or trees, nearest to it
    within PLACE_REACH (a hamlet: every such piece within HAMLET_REACH). Returns per place a Counter of piece names."""
    nb = W.rows.nb
    idx = [i for i in range(nb) if cls[i] and cls[i] != 'settlement piece']
    P = W.M[idx][:, :2, 3].astype(np.float64) if idx else np.zeros((0, 2))
    Q = np.array([[p['x'], p['y']] for p in pl], np.float64).reshape(-1, 2)
    own = nearest(P, Q, PLACE_REACH)
    sets = [collections.Counter() for _ in pl]
    for k, j in enumerate(own):
        if j >= 0:
            sets[j][W.rows.base[idx[k]][5]] += 1
    for j, p in enumerate(pl):
        if 'hamlet' in p['kind']:
            d2 = ((P - Q[j]) ** 2).sum(1) if len(P) else np.zeros(0)
            sets[j] = collections.Counter(W.rows.base[idx[k]][5] for k in np.flatnonzero(d2 <= HAMLET_REACH ** 2))
    return sets


def signature(c):
    return tuple(sorted((n, bucket(k)) for n, k in c.items()))


def jaccard(a, b):
    keys = set(a) | set(b)
    lo = sum(min(a.get(k, 0), b.get(k, 0)) for k in keys)
    hi = sum(max(a.get(k, 0), b.get(k, 0)) for k in keys)
    return lo / hi if hi else 1.0


def u3(pl, sets):
    """Per place kind: n with pieces, the mean likeness to the nearest NEAR_K of the kind within NEAR_MAX, the share with an
    identical neighbour among them, the number of different signatures."""
    out = {}
    by = collections.defaultdict(list)
    for j, p in enumerate(pl):
        if sets[j]:
            by[p['kind']].append(j)
    for kind, js in sorted(by.items()):
        Q = np.array([[pl[j]['x'], pl[j]['y']] for j in js])
        like, ident, judged = [], 0, 0
        for a, j in enumerate(js):
            d = np.hypot(*(Q - Q[a]).T)
            near = [b for b in np.argsort(d)[1:NEAR_K + 1] if d[b] <= NEAR_MAX]
            if not near:
                continue
            judged += 1
            v = [jaccard(sets[j], sets[js[b]]) for b in near]
            like.append(sum(v) / len(v))
            ident += any(signature(sets[j]) == signature(sets[js[b]]) for b in near)
        out[kind] = dict(n=len(js), judged=judged, like=(sum(like) / len(like)) if like else None,
                         identical=(ident / judged) if judged else None, different=len({signature(sets[j]) for j in js}))
    return out


def ride_route(M, scene, ids=RIDE):
    """The R1 ride's corners: each settlement's gate (native_gates, else the gate point of native_settlements: columns 5-6)."""
    g = {}
    p = os.path.join(M, f'native_gates_{scene}.tsv')
    for r in (read_tsv(p) if os.path.exists(p) else ()):
        g.setdefault(r[0], (float(r[2]), float(r[3])))
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for r in (read_tsv(p) if os.path.exists(p) else ()):
        if len(r) > 5:
            g.setdefault(r[0], (float(r[4]), float(r[5])))
    return [g[i] for i in ids] if all(i in g for i in ids) else None


def along(route, Q):
    """For each point of Q: (distance to the route, metres along it at the nearest point)."""
    R = np.array(route, np.float64)
    best = np.full(len(Q), np.inf)
    at = np.zeros(len(Q))
    s0 = 0.0
    for a, b in zip(R[:-1], R[1:]):
        ab = b - a
        L = float(np.hypot(*ab))
        if L <= 0:
            continue
        t = np.clip(((Q - a) @ ab) / (L * L), 0, 1)
        d = np.hypot(*(Q - (a + t[:, None] * ab)).T)
        m = d < best
        best[m], at[m] = d[m], s0 + t[m] * L
        s0 += L
    return best, at, s0


def settlements(M, scene):
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    return [dict(id=r[0], kind=r[1], x=float(r[2]), y=float(r[3]), scene=r[8]) for r in (read_tsv(p) if os.path.exists(p) else ()) if len(r) > 8]


def u2(route, pl, sets, st):
    """The kits a rider passes: per km, the different ones per km, the repeat share, the longest stretch with none."""
    if not route:
        return None
    items = [(p['x'], p['y'], ('place', p['kind'], signature(sets[j]))) for j, p in enumerate(pl) if sets[j]]
    items += [(s['x'], s['y'], ('settlement', s['scene'])) for s in st]
    Q = np.array([[x, y] for x, y, _ in items], np.float64).reshape(-1, 2)
    d, at, L = along(route, Q)
    m = np.flatnonzero(d <= RIDE_REACH)
    sig = [items[k][2] for k in m]
    marks = sorted([0.0, L] + [float(at[k]) for k in m])
    km = L / 1000.0
    return dict(length=L, kits=len(m), different=len(set(sig)), per_km=len(m) / km if km else 0.0, different_per_km=len(set(sig)) / km if km else 0.0,
                repeat=(1.0 - len(set(sig)) / len(m)) if len(m) else None, gap=max(b - a for a, b in zip(marks[:-1], marks[1:])))


def shared_scenes(st):
    c = collections.Counter(s['scene'] for s in st)
    return sum(1 for s in st if c[s['scene']] > 1), len(st), sorted((k, v) for k, v in c.items() if v > 1)


# ---- the report ----

def measure(module, world, overlay=None, W=None):
    import wi
    W = W or wi.Loaded(world, overlay, spawned=None)
    M = overlay or module
    cls, left = classify(W)
    pl = places(M, world) or places(module, world)
    sets = kits(W, cls, pl)
    st = settlements(M, world) or settlements(module, world)
    route = ride_route(M, world) or ride_route(module, world)
    return dict(u1=u1(W, cls), u2=u2(route, pl, sets, st), u3=u3(pl, sets), left=left, scenes=shared_scenes(st), n=len(W.rows))


def rows_of(R):
    """The score as rows (what, measure, value): the baseline file's rows."""
    out = []
    f = lambda v: '' if v is None else f'{v:.4f}'
    for c, r in R['u1'].items():
        out.append((c, 'pieces', str(r['n'])))
        out.append((c, 'looks', str(r['looks'])))
        for k, rad in enumerate(RADII):
            out.append((c, f'alike_{int(rad)}', f(r['alike'][k])))
            out.append((c, f'alike_pose_{int(rad)}', f(r['pose'][k])))
        out.append((c, 'twin_50', f(r['twin50'])))
        out.append((c, 'twin_pose_50', f(r['twin50_pose'])))
        s = score(r['alike'])
        out.append((c, 'score', '' if s is None else f'{s:.1f}'))
        s = score(r['pose'])
        out.append((c, 'score_pose', '' if s is None else f'{s:.1f}'))
    if R['u2']:
        u = R['u2']
        out += [('ride', 'kits_per_km', f(u['per_km'])), ('ride', 'different_per_km', f(u['different_per_km'])), ('ride', 'repeat', f(u['repeat'])),
                ('ride', 'longest_gap_m', f"{u['gap']:.0f}"), ('ride', 'score', '' if u['repeat'] is None else f"{100 * (1 - u['repeat']):.1f}")]
    for k, r in R['u3'].items():
        out += [('place:' + k, 'places', str(r['n'])), ('place:' + k, 'different', str(r['different'])), ('place:' + k, 'like', f(r['like'])),
                ('place:' + k, 'identical', f(r['identical'])), ('place:' + k, 'score', '' if r['like'] is None else f"{100 * (1 - r['like']):.1f}")]
    return out


def write(R, path):
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write('# The sameness score (sameness.py, R-138). score: 0-100, 100 = no two alike.' + NL + 'what\tmeasure\tvalue' + NL)
        for r in rows_of(R):
            fh.write(TAB.join(r) + NL)
        for c, r in R['u1'].items():
            for name, n, p in r['worst']:
                fh.write(TAB.join((c, 'worst:' + name, f'{n} copies, {p} copy pairs within 50 m')) + NL)


def load(path):
    return {(r[0], r[1]): r[2] for r in read_tsv(path) if len(r) >= 3 and r[0] != 'what'}


def marks(path=MARKS):
    """sameness_marks.tsv: what (a class, 'ride', 'place:<kind>' or 'place:*'), measure, min|max, value, why."""
    return [(r[0], r[1], r[2], float(r[3]), r[4] if len(r) > 4 else '') for r in read_tsv(path)]


def judge(R, mk=None):
    """The rules' results: U1, U2, U3 (rules.Result)."""
    import rules
    have = {(a, b): c for a, b, c in rows_of(R)}
    res = {k: rules.Result(k, t) for k, t in (('U1', 'copies within sight of each other, per kind'), ('U2', 'the kits a rider passes on the R1 ride'),
                                              ('U3', 'land places like their neighbours'))}
    whats = sorted({a for a, _ in have})
    for what, meas, side, val, why in (mk if mk is not None else marks()):
        rule = 'U2' if what == 'ride' else 'U3' if what.startswith('place:') else 'U1'
        for w in ([x for x in whats if x.startswith('place:')] if what == 'place:*' else [what]):
            r = res[rule]
            r.cov['eligible'] += 1
            v = have.get((w, meas))
            if v is None or v == '':
                r.exempt('too few to judge' if w in whats else 'not in this world')
                continue
            r.cov['judged'] += 1
            v = float(v)
            if (side == 'max' and v > val) or (side == 'min' and v < val):
                r.add('fail', w, '-', f'{meas} is {v:.3g}, the mark is {side} {val:g} ({why})', key=f'{w}:{meas}')
    for c, r in R['u1'].items():
        if r['worst']:
            res['U1'].notes.append(f"{c}: most copied within 50 m: " + ', '.join(f'{n} ({k} copies, {p} pairs)' for n, k, p in r['worst'][:3]))
    n_sh, n_st, sh = R['scenes']
    res['U3'].notes.append(f'{n_sh} of {n_st} settlements share their native scene with another in this world (native, no mark): '
                           + ', '.join(f'{k} x{v}' for k, v in sh))
    res['U1'].notes.append('left out: ' + ', '.join(f'{k} {v}' for k, v in sorted(R['left'].items(), key=lambda kv: -kv[1])))
    res['U1'].notes.append('a look is the mesh and its size: the kit holds no tint, so two pieces of different colour count as copies')
    return [res['U1'], res['U2'], res['U3']]


def against(now, base):
    """Scores that fell against the baseline: (what, measure, base, now). A score the baseline judged and this world does not is
    not a fall (unjudged() names it): a plan's kit may not hold a kind at all (own assets, the inns and windmills built of them)."""
    out = []
    for (w, m), b in sorted(base.items()):
        if m not in ('score', 'score_pose') or b == '':
            continue
        v = now.get((w, m), '')
        if v != '' and float(v) < float(b) - TOL:
            out.append((w, m, b, v))
    return out


def unjudged(now, base):
    """Scores the baseline judged that this world cannot: (what, measure, base, why), why 'not placed' (no piece or place of
    the kind) or 'too few to judge' (some, but too few pairs or neighbours). Reported, never a fall (the relay, 11-29)."""
    out = []
    for (w, m), b in sorted(base.items()):
        if m not in ('score', 'score_pose') or b == '' or now.get((w, m), '') != '':
            continue
        n = now.get((w, 'places' if w.startswith('place:') else 'pieces'), '')
        out.append((w, m, b, 'too few to judge' if n not in ('', '0') else 'not placed'))
    return out


def text(R):
    L = ['kind                  pieces  looks  copies among pairs within 50 m / 200 m / 1 km   same pose too (50 m)  copy within 50 m  score']
    pc = lambda v: '   -  ' if v is None else f'{100 * v:5.1f}%'
    for c, r in R['u1'].items():
        s = score(r['alike'])
        L.append(f"{c:20s} {r['n']:7d} {r['looks']:6d}  {pc(r['alike'][0])} {pc(r['alike'][1])} {pc(r['alike'][2])}                    "
                 f"{pc(r['pose'][0])}            {pc(r['twin50'])}        {'-' if s is None else f'{s:5.1f}'}")
    if R['u2']:
        u = R['u2']
        L.append(f"ride: {u['length']:.0f} m, {u['kits']} kits within {RIDE_REACH:.0f} m ({u['per_km']:.2f} a km), {u['different']} different "
                 f"({u['different_per_km']:.2f} a km), longest stretch with none {u['gap']:.0f} m")
    else:
        L.append('ride: no route (the gates table lacks one of the R1 settlements)')
    for k, r in R['u3'].items():
        L.append(f"place {k:18s} {r['n']:4d} with pieces, {r['different']:3d} different; like its neighbours "
                 f"{'-' if r['like'] is None else f'{r_like(r):.2f}'}; with an identical neighbour {pc(r['identical'])}")
    return NL.join(L)


def r_like(r):
    return r['like']


def cmd(a, rest):
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--base', default=None)
    ap.add_argument('--out', default=None)
    b = ap.parse_args(rest)
    R = measure(a.module, a.world, a.overlay)
    out = b.out or os.path.join(wi.world_dir(a.world, a.overlay), 'sameness.tsv')
    write(R, out)
    print(text(R))
    res = judge(R)
    for x in res:
        print(x.line())
        for f_ in x.findings:
            print('   ', f_['obj'] + ':', f_['text'])
        for n in x.notes:
            print('    note:', n)
    print('sameness:', out)
    if b.base:
        now, base = load(out), load(b.base)
        fell = against(now, base)
        for w, m, was, why in unjudged(now, base):
            print(f'NOT JUDGED {w} {m}: {was} -> {why} (not a fall)')
        for w, m, was, v in fell:
            print(f'FELL {w} {m}: {was} -> {v}')
        print(f"sameness against {os.path.basename(b.base)}: {'FELL ' + str(len(fell)) if fell else 'held'}")
        return 1 if fell else 0
    return 0
