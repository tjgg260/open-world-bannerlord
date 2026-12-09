"""Streams the campaign map doesn't draw (COUNTRYSIDE_STATUS.md gap 2, prototype behind --streams): where water would run on the
world's own ground, as lines river_data.network's consumers take (rivers.plan, carve, bridges, the fill, the countryside's banks).

On a coarse copy of the heights: fill the pits (priority flood), route each cell to its lowest neighbour, add up the area draining
through it. A cell draining at least area_km2 is a stream; chains of them become lines, oriented downstream. A stream starts at its
threshold and ends where it reaches the sea, a river or a settlement's ground. Lines shorter than MIN_LEN are dropped.
"""
import heapq
import math

import numpy as np

COARSE = 4           # height grid vertices a routing cell (about 51 m)
MIN_LEN = 600.0      # m
WIDTH = (48.0, 96.0)  # m: campaign band width equivalents at the threshold and at ten times it (channel_width takes a quarter: 12-24 m)
NEIGHBOURS = ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1))


def _route(Z, closed):
    """Each cell's downstream neighbour index (flat) after a priority flood from the outflow cells (closed), and the visit order."""
    h, w = Z.shape
    seen = closed.copy()
    down = np.full(h * w, -1, np.int64)
    q = [(float(Z[i, j]), int(i) * w + int(j)) for i, j in zip(*np.nonzero(closed))]
    heapq.heapify(q)
    order = []
    while q:
        z, c = heapq.heappop(q)
        order.append(c)
        i, j = divmod(c, w)
        for di, dj in NEIGHBOURS:
            a, b = i + di, j + dj
            if 0 <= a < h and 0 <= b < w and not seen[a, b]:
                seen[a, b] = True
                down[a * w + b] = c
                heapq.heappush(q, (max(z, float(Z[a, b])), a * w + b))
    return down, np.array(order, np.int64)


def network(H, sp, sea, blocked, origin=(0.0, 0.0), area_km2=1.0, first_id=100000, log=print):
    """Stream lines in the shape of river_data.network's. blocked: height-grid bool, ground streams may not enter (rivers, settlements)
    and where they end. origin: world metres of H[0, 0]; pts are world metres, as the rivers' are."""
    n0, n1 = H.shape[0] // COARSE, H.shape[1] // COARSE
    Z = H[:n0 * COARSE, :n1 * COARSE].reshape(n0, COARSE, n1, COARSE).mean((1, 3))
    B = blocked[:n0 * COARSE, :n1 * COARSE].reshape(n0, COARSE, n1, COARSE).any((1, 3))
    water = Z < sea + 0.5
    edge = np.zeros(Z.shape, bool)
    edge[0, :] = edge[-1, :] = edge[:, 0] = edge[:, -1] = True
    down, order = _route(Z, water | B | edge)
    cell_km2 = (COARSE * sp) ** 2 / 1e6
    area = np.full(n0 * n1, cell_km2, np.float64)
    for c in order[::-1]:
        d = down[c]
        if d >= 0:
            area[d] += area[c]
    stop = (water | B | edge).ravel()
    want = area >= area_km2
    want &= ~stop
    # A line: from each cell with no wanted cell upstream or at a confluence, downstream to the next confluence or the end.
    ups = np.zeros(n0 * n1, np.int32)
    idx = np.nonzero(want)[0]
    for c in idx:
        d = down[c]
        if d >= 0:
            ups[d] += 1
    lines = []
    owner = {}
    heads = [int(c) for c in idx if ups[c] != 1]
    for c0 in heads:
        chain = [c0]
        c = int(down[c0])
        while c >= 0 and want[c] and ups[c] == 1:
            chain.append(c)
            c = int(down[c])
        end = c if c >= 0 else None
        lines.append(dict(chain=chain, end=end))
        for c_ in chain:
            owner[c_] = len(lines) - 1
    out = []
    keep = [ln for ln in lines if len(ln['chain']) * COARSE * sp >= MIN_LEN / 1.2]
    index = {}
    for k, ln in enumerate(keep):
        chain = np.array(ln['chain'])
        i, j = np.divmod(chain, n1)
        pts = np.stack([origin[0] + (j + 0.5) * COARSE * sp, origin[1] + (i + 0.5) * COARSE * sp], -1).astype(np.float64)
        # A little smoothing: cell centres make stairs, and a channel follows its points.
        if len(pts) >= 5:
            s_ = np.pad(pts, ((2, 2), (0, 0)), mode='edge')
            pts = np.stack([np.convolve(s_[:, a], np.ones(5) / 5, mode='valid') for a in (0, 1)], -1)
        seg = np.hypot(*np.diff(pts, axis=0).T) if len(pts) > 1 else np.zeros(0)
        length = float(seg.sum())
        if length < MIN_LEN:
            continue
        a = area[chain]
        w = np.clip(WIDTH[0] * (1.0 + np.log10(np.maximum(a / area_km2, 1.0))), WIDTH[0], WIDTH[1])
        tang = np.gradient(pts, axis=0)
        L = np.maximum(np.hypot(*tang.T), 1e-6)
        s = np.concatenate([[0.0], np.cumsum(seg)])[::-1]
        lid = first_id + len(out)
        index[ln['chain'][0]] = lid
        out.append(dict(id=lid, kind='stream', pts=pts, w=w.astype(np.float32), flow=(tang / L[:, None]).astype(np.float32), cells=[], mouth=False, bridge=False, sea=False,
                        s=s, down=-1, stream=True, _end=ln['end']))
    # Downstream line: the stream the end cell starts (a confluence), when kept.
    for ln in out:
        e = ln.pop('_end')
        if e is not None and e in index:
            ln['down'] = index[e]
    km = sum(float(np.hypot(*np.diff(l['pts'], axis=0).T).sum()) for l in out) / 1000
    log(f'streams: {len(out)} lines, {km:.0f} km, draining at least {area_km2:g} km2 (routing cells {COARSE * sp:.0f} m)')
    return out


def blocked_mask(H, sp, lines, towns, origin=(0.0, 0.0), river_reach=40.0):
    """Where streams stop: the map's rivers (their centre lines and river_reach m round them) and the settlements' own ground."""
    m = np.zeros(H.shape, bool)
    r = int(math.ceil(river_reach / sp))
    for ln in lines:
        p = np.asarray(ln['pts'], np.float64)
        ii = np.round((p[:, 1] - origin[1]) / sp).astype(int)
        jj = np.round((p[:, 0] - origin[0]) / sp).astype(int)
        for i, j in zip(ii, jj):
            m[max(i - r, 0):i + r + 1, max(j - r, 0):j + r + 1] = True
    for t in towns or ():
        rad = getattr(t, 'outer', getattr(t, 'radius', 100.0)) + 30.0
        i, j = int((t.world[1] - origin[1]) / sp), int((t.world[0] - origin[0]) / sp)
        k = int(rad / sp) + 1
        i0, i1, j0, j1 = max(i - k, 0), min(i + k + 1, H.shape[0]), max(j - k, 0), min(j + k + 1, H.shape[1])
        if i0 < i1 and j0 < j1:
            ii, jj = np.mgrid[i0:i1, j0:j1]
            m[i0:i1, j0:j1] |= np.hypot(ii - i, jj - j) <= k
    return m
