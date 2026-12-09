"""R-122 open fields, shared by the pictures (land_growth_draw.py) and the ground painter (native_ground.py, --land-growth):
furlongs as a Voronoi of ~230 m blocks, decided once per furlong from the land-growth run (land_growth_furlongs.npz), strips
along the contour inside them. Pure numpy; coordinates are window metres (map metres less the window's cx0, cy0)."""
import math

import numpy as np

L = 230.0                       # furlong block
FIELD_SHARE = 0.4               # a furlong at least this arable (of its land cells) is all strips
PLOUGHED = 0.03                 # share of strips just ploughed
BALK = 0.12                     # the grass balk between strips, as a share of a strip's width
CROPS = ('winter corn', 'spring corn', 'fallow')


def hsh(*a):
    """A small stable hash in [0, 1) of integers (numpy arrays welcome)."""
    v = np.uint64(1469598103934665603)
    with np.errstate(over='ignore'):
        for x in a:
            v = (v ^ np.asarray(x, np.int64).astype(np.uint64)) * np.uint64(1099511628211)
            v = v ^ (v >> np.uint64(29))
    return (v % np.uint64(1 << 24)).astype(np.float64) / float(1 << 24)


def seed_of(fi, fj):
    return (fj + 0.15 + 0.7 * hsh(fi, fj, 1)) * L, (fi + 0.15 + 0.7 * hsh(fi, fj, 2)) * L


def furlong_of(X, Y):
    """The furlong (fi, fj) of each point: the nearest jittered block seed among the 3x3 blocks round it."""
    X = np.asarray(X, np.float64); Y = np.asarray(Y, np.float64)
    gi, gj = np.floor(Y / L), np.floor(X / L)
    best = np.full(X.shape, np.inf)
    fi, fj = np.zeros(X.shape), np.zeros(X.shape)
    for di in (-1, 0, 1):
        for dj in (-1, 0, 1):
            ci, cj = gi + di, gj + dj
            px, py = seed_of(ci, cj)
            d = (X - px) ** 2 + (Y - py) ** 2
            m = d < best
            best[m] = d[m]; fi[m] = ci[m]; fj[m] = cj[m]
    return fi.astype(np.int64), fj.astype(np.int64)


def _key(fi, fj):
    return (np.asarray(fi, np.int64) + 1000) * 100003 + (np.asarray(fj, np.int64) + 1000)


def table(H, sp, lu, lab, seeds, arable=4, skip=(9, 10)):
    """Per furlong: field (arable share of its land cells >= FIELD_SHARE), crop (0-2: its owner's great field -- the furlong's
    bearing from the owner settlement in thirds, turned per settlement), strip normal angle (across the smoothed slope at the
    seed; random on the flat) and strip width (11-19 m). lu / lab on H's cells (rows = y), seeds the run's seeds."""
    n0, n1 = lu.shape
    ii, jj = np.mgrid[0:n0, 0:n1]
    fi, fj = furlong_of(jj * sp, ii * sp)
    key = _key(fi, fj).ravel()
    uk, inv = np.unique(key, return_inverse=True)
    landc = ~np.isin(lu, skip).ravel()
    ar = (lu.ravel() == arable) & landc
    share = np.bincount(inv, weights=ar, minlength=len(uk)) / np.maximum(1, np.bincount(inv, weights=landc, minlength=len(uk)))
    # owner: the commonest label among its cells
    labr = lab.ravel().astype(np.int64)
    ok = labr >= 0
    pair = inv[ok] * (len(seeds) + 1) + labr[ok]
    cnt = np.bincount(pair, minlength=len(uk) * (len(seeds) + 1)).reshape(len(uk), len(seeds) + 1)
    owner = np.where(cnt.sum(1) > 0, cnt.argmax(1), -1)
    ufi = (uk // 100003) - 1000
    ufj = (uk % 100003) - 1000
    sx, sy = seed_of(ufi, ufj)
    ox = np.array([s['x'] for s in seeds] + [0.0])[owner]
    oy = np.array([s['y'] for s in seeds] + [0.0])[owner]
    turn = (np.arctan2(sy - oy, sx - ox) + math.pi) / (2 * math.pi)
    crop = (np.floor(turn * 3 + 3 * hsh(owner, 5)) % 3).astype(np.int8)
    k = 6
    Hc = H[:(n0 // k) * k, :(n1 // k) * k].reshape(n0 // k, k, n1 // k, k).mean(axis=(1, 3))
    gyc, gxc = np.gradient(Hc, sp * k)
    ci = np.clip((sy / (sp * k)).astype(int), 0, Hc.shape[0] - 1)
    cj = np.clip((sx / (sp * k)).astype(int), 0, Hc.shape[1] - 1)
    gx_, gy_ = gxc[ci, cj], gyc[ci, cj]
    ang = np.where(np.hypot(gx_, gy_) > 0.01, np.arctan2(gy_, gx_), hsh(ufi, ufj, 3) * math.pi)
    wdt = 11.0 + 8.0 * hsh(ufi, ufj, 4)
    return dict(key=uk, field=(share >= FIELD_SHARE) & (owner >= 0), crop=crop, ang=ang.astype(np.float32),
                wdt=wdt.astype(np.float32), share=share.astype(np.float32), owner=owner.astype(np.int32))


def lookup(tab, fi, fj):
    """Index into the table per point (-1 where the furlong is not in it)."""
    k = _key(fi, fj)
    q = np.searchsorted(tab['key'], k)
    q = np.clip(q, 0, len(tab['key']) - 1)
    return np.where(tab['key'][q] == k, q, -1)


def strips(X, Y, tab, idx, fi, fj):
    """Per point inside a field furlong: (strip id, position across the strip 0..1, crop 0-2, ploughed?, balk?)."""
    q = np.maximum(idx, 0)
    ang, wdt = tab['ang'][q], tab['wdt'][q]
    s = (X * np.cos(ang) + Y * np.sin(ang)) / wdt
    sid = np.floor(s)
    frac = s - sid
    return sid, frac, tab['crop'][q], hsh(fi, fj, sid, 7) < PLOUGHED, frac < BALK


def field_mask(tab, idx):
    return (idx >= 0) & tab['field'][np.maximum(idx, 0)]


VERGE = 25.0          # m round a hero spot's anchor with no crop (Relay-2 11-22: rm89c2's N1 N2 W3 W4 stood in mid-wheat)
VERGE_JITTER = 5.0    # m the verge's edge wanders out (a soft, bending edge, not a circle cut)
HEADLAND = 6.0        # m of tall grass beyond it where the crop turns (the plough's headland), + up to VERGE_JITTER
TRODDEN = 9.0         # m round the anchor worn to soil and grass by the people who stop there
ALONG = 1.6           # the verge reaches this many times further along the road than across it (a wayside green, not a disc)


CANOPY = 4.0          # m: a tile tree's crown round its trunk -- no crop under it (Relay-2 11-22: wheat between E2's pines)
WOOD_EDGE = 4.0       # m of headland grass past the crowns where a field meets a wood or a tree
WOOD_JITTER = 3.0     # m the headland's outer edge wanders (noise), so the field's edge follows the wood softly


def tree_distance(X, Y, pts, reach):
    """Distance (m) from each point of the regular grid X / Y to the nearest of pts [(x, y)] in the same frame, capped at
    reach (np.inf beyond it). Discs stamped per tree with np.minimum.at: fine for the painter's windows."""
    d = np.full(np.shape(X), np.inf, np.float32)
    if pts is None or len(pts) == 0:
        return d
    x0, y0 = float(X[0, 0]), float(Y[0, 0])
    st = float(X[0, 1] - X[0, 0]) if X.shape[1] > 1 else 1.0
    n0, n1 = X.shape
    p = np.asarray(pts, np.float64)
    sel = (p[:, 0] > x0 - reach) & (p[:, 0] < x0 + n1 * st + reach) & (p[:, 1] > y0 - reach) & (p[:, 1] < y0 + n0 * st + reach)
    p = p[sel]
    if not len(p):
        return d
    k = int(np.ceil(reach / st))
    oi, oj = np.mgrid[-k:k + 1, -k:k + 1]
    oi, oj = oi.ravel(), oj.ravel()
    ci = np.rint((p[:, 1] - y0) / st).astype(np.int64)
    cj = np.rint((p[:, 0] - x0) / st).astype(np.int64)
    flat = d.ravel()
    B = max(1, 2000000 // len(oi))      # trees a batch (about 2 M grid offsets)
    for a in range(0, len(p), B):
        ii = ci[a:a + B, None] + oi[None]
        jj = cj[a:a + B, None] + oj[None]
        ok = (ii >= 0) & (ii < n0) & (jj >= 0) & (jj < n1)
        dist = np.hypot(x0 + jj * st - p[a:a + B, 0:1], y0 + ii * st - p[a:a + B, 1:2])
        ok &= dist < reach
        np.minimum.at(flat, ii[ok] * n1 + jj[ok], dist[ok].astype(np.float32))
    return d


def woods(X, Y, pts):
    """Masks (under, edge) round tile trees pts [(x, y)] in X / Y's frame: under a crown (CANOPY), and the headland past it
    (WOOD_EDGE + 0..WOOD_JITTER m, a soft noisy edge). Pictures and painter use the same masks."""
    reach = CANOPY + WOOD_EDGE + WOOD_JITTER
    d = tree_distance(X, Y, pts, reach)
    n = hsh(np.floor(np.asarray(X) / 3.0), np.floor(np.asarray(Y) / 3.0), 67)
    under = d < CANOPY
    edge = (d < CANOPY + WOOD_EDGE + WOOD_JITTER * n) & ~under
    return under, edge


def components(m):
    """(label per cell, -1 outside m; cells per label) of a mask's 8-connected pieces (row runs joined by union-find)."""
    lab = np.full(m.shape, -1, np.int32)
    par = []

    def find(a):
        while par[a] != a:
            par[a] = par[par[a]]
            a = par[a]
        return a
    prev = []
    for i in range(m.shape[0]):
        d = np.diff(np.concatenate([[0], m[i].astype(np.int8), [0]]))
        cur, k = [], 0
        for a, b in zip(np.nonzero(d == 1)[0].tolist(), np.nonzero(d == -1)[0].tolist()):
            while k < len(prev) and prev[k][1] < a:          # (a run ending at a touches this one at a corner)
                k += 1
            own, q = -1, k
            while q < len(prev) and prev[q][0] <= b:
                r = find(prev[q][2])
                if own >= 0 and r != own:
                    par[max(r, own)] = min(r, own)
                own = r if own < 0 else min(r, own)
                q += 1
            if own < 0:
                own = len(par)
                par.append(own)
            cur.append((a, b, own))
            lab[i, a:b] = own
        prev = cur
    if not par:
        return lab, np.zeros(0, np.int64)
    _, dense = np.unique([find(k) for k in range(len(par))], return_inverse=True)
    lab[m] = dense[lab[m]]
    return lab, np.bincount(lab[m], minlength=int(dense.max()) + 1)


def grow(m, cells):
    """m and the cells within `cells` of it (4-neighbour steps)."""
    o = m.copy()
    for _ in range(int(cells)):
        p = o.copy()
        p[1:] |= o[:-1]
        p[:-1] |= o[1:]
        p[:, 1:] |= o[:, :-1]
        p[:, :-1] |= o[:, 1:]
        o = p
    return o


ISLAND_TOUCH = 8.0    # m: an island this near a field (a piece over the size) or a carriageway is part of it and stays


def islands(field, step, road, min_ha):
    """Crop islands (--land-growth-islands; the relay 11-22: small yellow patches of real wheat in gaps between trees): the pieces of
    field (bool, step m a cell) under min_ha that come within ISLAND_TOUCH of neither a piece of at least that size nor road.
    -> (drop mask with a one-cell rim that takes no kept crop, counts)."""
    lab, size = components(field)
    if not len(size):
        return np.zeros_like(field), dict(pieces=0, small=0, dropped=0, dropped_ha=0.0, crop_ha=0.0)
    ha = size * step * step / 1e4
    small = ha < min_ha
    k = int(round(ISLAND_TOUCH / step))
    at = np.maximum(lab, 0)
    stays = ~small
    for near in (grow(field & ~small[at], k), grow(road, k)):
        stays[np.unique(lab[field & near])] = True
    drop = field & ~stays[at]
    rim = drop.copy()                                  # one cell out, corners too: the painter's pixels round to the nearest cell
    rim[1:] |= drop[:-1]
    rim[:-1] |= drop[1:]
    row = rim.copy()
    rim[:, 1:] |= row[:, :-1]
    rim[:, :-1] |= row[:, 1:]
    rim &= ~(field & stays[at])
    return rim, dict(pieces=int(len(size)), small=int(small.sum()), dropped=int((~stays).sum()), dropped_ha=float(ha[~stays].sum()),
                     crop_ha=float(ha.sum()))


FAST_DISCS = [False]   # --land-growth-fast-discs (S5 11-27, builder speed): discs() tests each disc on its own box only, when X / Y
                       # are a regular grid (the painter's); the same expression on the same pixels, so the same mask byte for byte.
                       # The overnight profile of rm89vc8's line: discs 631 s of the build's 2184 s (5177 calls, every disc over a
                       # whole node raster).


def _grid_axes(X, Y):
    """(xs, ys, transposed) when X / Y are a regular grid -- X the same down one axis and monotonic along the other, Y the other
    way round -- else None."""
    X, Y = np.asarray(X), np.asarray(Y)
    if X.ndim != 2 or X.shape != Y.shape or X.shape[0] < 2 or X.shape[1] < 2:
        return None
    for t in (False, True):
        A, B = (X.T, Y.T) if t else (X, Y)      # A varies along axis 1, B along axis 0
        xs, ys = A[0], B[:, 0]
        if (A == xs[None, :]).all() and (B == ys[:, None]).all():
            dx, dy = np.diff(xs), np.diff(ys)
            if ((dx > 0).all() or (dx < 0).all()) and ((dy > 0).all() or (dy < 0).all()):
                return xs, ys, t
    return None


def _span(v, lo, hi):
    """The index range [i0, i1) of the monotonic v holding every value in [lo, hi], one index of slack either side."""
    asc = v[-1] > v[0]
    w = v if asc else v[::-1]
    i0 = max(0, int(np.searchsorted(w, lo, 'left')) - 1)
    i1 = min(len(v), int(np.searchsorted(w, hi, 'right')) + 1)
    return (i0, i1) if asc else (len(v) - i1, len(v) - i0)


def discs(X, Y, ds):
    """Mask of the discs [(x, y, r)] in X / Y's frame (R-121's hero yards: the ground each scene needs clear)."""
    m = np.zeros(np.shape(X), bool)
    g = _grid_axes(X, Y) if FAST_DISCS[0] and len(ds) > 1 else None
    if g is None:
        for x, y, r in ds:
            m |= (X - x) ** 2 + (Y - y) ** 2 < r * r
        return m
    xs, ys, t = g
    A, B, M = (X.T, Y.T, m.T) if t else (X, Y, m)
    for x, y, r in ds:
        ra = abs(r)                               # (the full test reads r * r: a negative r is a disc of |r|)
        if not ra > 0:
            continue
        c0, c1 = _span(xs, x - ra, x + ra)
        r0, r1 = _span(ys, y - ra, y + ra)
        if c0 >= c1 or r0 >= r1:
            continue
        w = (slice(r0, r1), slice(c0, c1))
        M[w] |= (A[w] - x) ** 2 + (B[w] - y) ** 2 < r * r
    return m


def read_yards(path):
    """hero_spots_yards.tsv (hero_spots_check.py --yards): [(id, x, y, r)] map metres."""
    out = []
    for ln in open(path, encoding='utf-8'):
        c = ln.rstrip(chr(10)).split(chr(9))
        if ln.startswith('#') or len(c) < 4 or c[0] == 'id':
            continue
        out.append((c[0], float(c[1]), float(c[2]), float(c[3])))
    return out


def verges(X, Y, anchors):
    """Masks (verge, headland, trodden) round hero-spot anchors [(x, y)] or [(x, y, facing)] in X / Y's frame (facing: compass
    degrees towards the anchor's road, 0 = +y): the verge is common grass, its edge VERGE + 0..VERGE_JITTER m out across the
    road and ALONG times that along it, bending with the angle and a 4 m hash; the headland the band of tall grass past it
    where a field's strips end; trodden the anchor's worn middle. Pictures and painter use the same masks."""
    verge = np.zeros(np.shape(X), bool)
    head = np.zeros(np.shape(X), bool)
    trod = np.zeros(np.shape(X), bool)
    for k, an in enumerate(anchors):
        ax, ay = an[0], an[1]
        dx, dy = X - ax, Y - ay
        if len(an) > 2 and an[2] is not None:
            f = np.radians(float(an[2]))
            along = dx * np.cos(f) - dy * np.sin(f)          # along the road
            across = dx * np.sin(f) + dy * np.cos(f)         # towards the road
            d = np.hypot(along / ALONG, across)
        else:
            d = np.hypot(dx, dy)
        near = d < VERGE + VERGE_JITTER + HEADLAND + VERGE_JITTER
        if not near.any():
            continue
        th = np.arctan2(dy, dx)
        n = 0.5 + 0.25 * np.sin(3 * th + 1.7 * k) + 0.25 * (hsh(np.floor(X / 4.0), np.floor(Y / 4.0), 53) - 0.5) * 2
        r_in = VERGE + VERGE_JITTER * np.clip(n, 0, 1)
        verge |= near & (d < r_in)
        head |= near & (d >= r_in) & (d < r_in + HEADLAND + VERGE_JITTER * (1 - np.clip(n, 0, 1)))
        trod |= d < TRODDEN * (0.8 + 0.4 * hsh(np.floor(X / 2.0), np.floor(Y / 2.0), 59))
    return verge, head & ~verge, trod


def save(path, tab):
    np.savez(path, **tab)


def load(path):
    with np.load(path) as z:
        return {k: z[k] for k in z.files}
