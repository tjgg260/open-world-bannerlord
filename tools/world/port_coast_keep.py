"""--coast-keep-port-ways (S5, 2026-11-16; coordinator-2's order; off by default): rivers.coast_fix keeps each sea port's way out
as water. B9's ship test on the shipped world (cwe_naval_hyw) found 7 of its 12 failing sea ports -- EN2, EN4, A1, A8, N2, V5, K3 --
shut in by a bar exactly +0.10 m over the sea: coast_fix lifts campaign land under the sea to sea_w + 0.4 (= the sea + 0.1), and
the campaign raster calls a strip between those harbours and the open sea land. Their water was a way out before the lift.

ways() runs before coast_fix, on its heights: per sea port (not a river port), B9's minimax flood (oddity_gate.port_ship_ways)
from the open sea -- ground SHIP_DEPTH under the sea, in a component over OPEN_KM2 or at the map's edge -- to its berths, through
WATER ONLY (ground under the sea, campaign sea counted at coast_fix's sea - 1.5 where it stands higher). Found, the way's cells and
HALF_W m round them (water only, never `lock`) are the port's corridor: coast_fix lifts none of it, and where it is shallower than
DREDGE m it is lowered to DREDGE under the sea (a ship needs SHIP_DEPTH). A way that needs land over the sea is not this fix's:
reported, not cut (port_mouths). Pure numpy; offline tests in port_coast_keep_test.py.
"""
import heapq
import math

import numpy as np

SHIP_DEPTH = 2.0    # m (oddity_gate.B9_SHIP_DEPTH)
DREDGE = 2.5        # m under the sea: the corridor's bed where it is shallower
HALF_W = 20.0       # m (port_mouths.HALF_W: War Sails' largest hulls are ~12 m wide)
WINDOW = 1500.0     # m round the port the flood searches (oddity_gate.port_ship_ways)
OPEN_KM2 = 25.0     # km2: the open sea's least size (oddity_gate)
COAST_SEA_DEPTH = 1.5   # coast_fix's sea_depth: campaign sea standing over the sea is lowered to this under it
LEVEL_BIN = 0.25    # m: ways whose highest water is within this count as equally low
NEAR_LAND_COST = 4.0    # extra cost of a step onto a cell within HALF_W of land


def _bin(v):
    return math.ceil(float(v) / LEVEL_BIN) * LEVEL_BIN if math.isfinite(v) else math.inf


def _box_any(m, r):
    """Cells with any True within r cells (a square; summed-area table)."""
    c = np.pad(m.astype(np.int32), ((r + 1, r), (r + 1, r))).cumsum(0).cumsum(1)
    n0, n1 = m.shape
    s = c[2 * r + 1:2 * r + 1 + n0, 2 * r + 1:2 * r + 1 + n1] - c[:n0, 2 * r + 1:2 * r + 1 + n1] - c[2 * r + 1:2 * r + 1 + n0, :n1] + c[:n0, :n1]
    return s > 0


def ways(H, sp, ports, sea, campaign_sea=None, lock=None, origin=(0.0, 0.0)):
    """H: heights before coast_fix (rows = y, cell (i, j) at origin + (j, i) x sp). ports: [(id, x, y, r)] in world metres. sea: the
    sea level. campaign_sea: bool, the campaign's sea faces (coast_fix lowers them). lock: ground never changed.
    -> (keep: bool mask of the corridors, dredge: the heights to lower them to (nan elsewhere), report {id: dict})."""
    import oddity_gate as og
    S = H.astype(np.float64)
    if campaign_sea is not None:
        S = np.where(campaign_sea, np.minimum(S, sea - COAST_SEA_DEPTH), S)
    water = S < sea
    comp, rows, size, border = og.label_runs(S < sea - SHIP_DEPTH)
    good = {c for c, n in size.items() if n > OPEN_KM2 * 1e6 / (sp * sp)} | set(border)

    def comp_at(i, j):
        st, en, ids = rows[i]
        k = np.searchsorted(st, j, side='right') - 1
        return int(comp[ids[k]]) if k >= 0 and j < en[k] else None
    keep = np.zeros(H.shape, bool)
    rep = {}
    ox, oy = origin
    rr = int(math.ceil(HALF_W / sp))
    dy_, dx_ = np.mgrid[-rr:rr + 1, -rr:rr + 1]
    stamp = np.hypot(dx_, dy_) * sp <= HALF_W
    for pid, x, y, r in ports:
        cx, cy = (x - ox) / sp, (y - oy) / sp
        i0, i1 = max(0, int(cy - r / sp)), min(H.shape[0], int(cy + r / sp) + 2)
        j0, j1 = max(0, int(cx - r / sp)), min(H.shape[1], int(cx + r / sp) + 2)
        yy, xx = np.mgrid[i0:i1, j0:j1]
        disc = np.hypot(xx - cx, yy - cy) * sp <= r
        deep = disc & (S[i0:i1, j0:j1] < sea - SHIP_DEPTH)
        if any(comp_at(int(i), int(j)) in good for i, j in zip(yy[deep], xx[deep])):
            rep[pid] = dict(status='joined')
            continue
        a0, a1 = max(0, int(cy - (r + WINDOW) / sp)), min(H.shape[0], int(cy + (r + WINDOW) / sp) + 2)
        b0, b1 = max(0, int(cx - (r + WINDOW) / sp)), min(H.shape[1], int(cx + (r + WINDOW) / sp) + 2)
        W = np.where(water[a0:a1, b0:b1], S[a0:a1, b0:b1], np.inf)    # water only: land is port_mouths' work
        n0, n1 = W.shape
        # (among ways as low as each other -- LEVEL_BIN m -- the one with the fewest cells within HALF_W of land: a way hugging
        # the shore had its corridor clipped to 3 cells in the tests)
        near = _box_any(~np.isfinite(W), rr)
        step = 1.0 + NEAR_LAND_COST * near
        lvl = np.full(W.shape, np.inf)
        cost = np.full(W.shape, np.inf)
        prev = -np.ones(W.shape + (2,), np.int64)
        pq = []
        for i in range(n0):
            st, en, ids = rows[a0 + i]
            for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
                if int(comp[k]) in good:
                    for j in range(max(s_, b0), min(e_, b1)):
                        lvl[i, j - b0] = _bin(W[i, j - b0])
                        cost[i, j - b0] = 0.0
                        pq.append((lvl[i, j - b0], 0.0, i, j - b0))
        Y_, X_ = np.mgrid[a0:a1, b0:b1]
        berth = (np.hypot(X_ - cx, Y_ - cy) * sp <= r) & (W < sea - 1.0)
        if not pq or not berth.any():
            rep[pid] = dict(status='no open sea or no berth in reach')
            continue
        heapq.heapify(pq)
        while pq:
            v, cv, a, b = heapq.heappop(pq)
            if (v, cv) > (lvl[a, b], cost[a, b]):
                continue
            for c, d in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                if 0 <= c < n0 and 0 <= d < n1 and math.isfinite(W[c, d]):
                    nv, nc = max(v, _bin(W[c, d])), cv + float(step[c, d])
                    if (nv, nc) < (lvl[c, d], cost[c, d]):
                        lvl[c, d], cost[c, d] = nv, nc
                        prev[c, d] = (a, b)
                        heapq.heappush(pq, (nv, nc, c, d))
        bi, bj = np.nonzero(berth)
        k = int(np.argmin(lvl[bi, bj]))
        if not math.isfinite(lvl[bi[k], bj[k]]):
            rep[pid] = dict(status='needs land over the sea (port_mouths)')
            continue
        a, b = int(bi[k]), int(bj[k])
        path = [(a, b)]
        while prev[a, b, 0] >= 0:
            a, b = int(prev[a, b, 0]), int(prev[a, b, 1])
            path.append((a, b))
        corr = np.zeros(W.shape, bool)
        for a, b in path:
            c0, c1, d0, d1 = max(0, a - rr), min(n0, a + rr + 1), max(0, b - rr), min(n1, b + rr + 1)
            corr[c0:c1, d0:d1] |= stamp[c0 - a + rr:c1 - a + rr, d0 - b + rr:d1 - b + rr]
        corr &= np.isfinite(W)
        if lock is not None:
            corr &= ~lock[a0:a1, b0:b1]
        keep[a0:a1, b0:b1] |= corr
        top = float(lvl[bi[k], bj[k]])
        rep[pid] = dict(status='kept', cells=int(corr.sum()), length=len(path) * sp, top=top - sea,
                        shallow=int((corr & (W > sea - DREDGE)).sum()))
    dredge = np.where(keep & (S > sea - DREDGE), sea - DREDGE, np.nan)
    return keep, dredge, rep


def apply(H, keep, dredge):
    """In place: the corridors' beds lowered to the dredge heights (never raised). -> cells lowered."""
    m = keep & np.isfinite(dredge) & (H > dredge)
    H[m] = dredge[m].astype(H.dtype)
    return int(m.sum())
