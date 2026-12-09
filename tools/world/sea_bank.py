"""--settlement-sea-floor-bank S (S5, 2026-11-15; off by default, lifted settlements only): a bank out into the sea where a lifted
settlement's own ground ends at the water. The water build hw2 (tour 20261115_162707): Makeb's seaward hill, 91-140 m after its lift,
ends at the coastline -- one cell out is the sea, so the terrain is a vertical face 50-110 m high with its texture stretched into
blocks. apply_terrain's ring is trimmed where the world is water, and bank_under_cliffs only builds between the edge and the water.

bank() works on one settlement's window (the arrays apply_terrain has): beyond the own edge, over water, the ground becomes
max(ground, edge height - S x distance to the edge), stopping where that falls to STOP m under the sea. Never on held ground (other
settlements' own ground, the settlement's port and its way out to the sea), never within LANE_CLEAR of a ship-lane point, never over
deep water (the world's floor more than DEEP_MAX under the sea: a shelf is filled, a deep channel is not), never from a low edge
(EDGE_MIN over the sea). Pure numpy; port_mouths-style offline tests in sea_bank_test.py.
"""
import numpy as np

STOP = 3.0           # m: the bank ends where it reaches this far under the sea
EDGE_MIN = 10.0      # m: an own edge lower than this over the sea is a shore already, no bank
DEEP_MAX = 15.0      # m: no fill where the world's floor is deeper than this under the sea
LANE_CLEAR = 150.0   # m: no bank within this of a ship-lane point


def bank(hz, wx, wy, own, sea, slope, hold=None, lanes=()):
    """In place on hz (a window: wx / wy the cells' world x / y; own: the settlement's own ground; sea: the sea level).
    -> dict(cells (raised), new_land (cells raised from under the sea to over it), max_raise, width (m: the farthest raised cell
    from the edge), held (cells a hold / lane / deep stopped))."""
    rep = dict(cells=0, new_land=0, max_raise=0.0, width=0.0, held=0)
    if slope <= 0 or not own.any():
        return rep
    # the own edge: own cells with a 4-neighbour that is water outside the own ground (the face itself; an own rim on land
    # does not bank into a sea further off), high enough to need a bank. (Padded shifts: np.roll wrapped round the window.)
    wet = ~own & (hz < sea)
    p = np.pad(wet, 1, constant_values=False)
    edge = own & (p[:-2, 1:-1] | p[2:, 1:-1] | p[1:-1, :-2] | p[1:-1, 2:])
    edge &= hz >= sea + EDGE_MIN
    ei, ej = np.nonzero(edge)
    if not len(ei):
        return rep
    ex, ey, eh = wx[ei, ej], wy[ei, ej], hz[ei, ej]
    # candidates: water cells outside the own ground, within reach of the highest edge
    reach = float((eh.max() - (sea - STOP)) / slope) + 1.0
    cand = ~own & (hz < sea)
    ci, cj = np.nonzero(cand)
    if not len(ci):
        return rep
    cx, cy = wx[ci, cj], wy[ci, cj]
    # per candidate: the bank's height from every edge cell (edge height - S x distance), the highest wins
    best = np.full(len(ci), -np.inf)
    bestd = np.zeros(len(ci))
    step = 2048
    for k in range(0, len(ex), step):
        dx = cx[:, None] - ex[None, k:k + step]
        dy = cy[:, None] - ey[None, k:k + step]
        dd = np.hypot(dx, dy)
        hh = eh[None, k:k + step] - slope * dd
        a = np.argmax(hh, axis=1)
        v = hh[np.arange(len(ci)), a]
        better = v > best
        best = np.where(better, v, best)
        bestd = np.where(better, dd[np.arange(len(ci)), a], bestd)
    want = (best > sea - STOP) & (bestd <= reach) & (best > hz[ci, cj])
    stop = np.zeros(len(ci), bool)
    if hold is not None:
        stop |= hold[ci, cj]
    stop |= hz[ci, cj] < sea - DEEP_MAX
    L = np.asarray(lanes, np.float64).reshape(-1, 2)
    if len(L):
        L = L[(L[:, 0] > cx.min() - LANE_CLEAR) & (L[:, 0] < cx.max() + LANE_CLEAR) & (L[:, 1] > cy.min() - LANE_CLEAR) & (L[:, 1] < cy.max() + LANE_CLEAR)]
        for lx, ly in L:
            stop |= np.hypot(cx - lx, cy - ly) <= LANE_CLEAR
    rep['held'] = int((want & stop).sum())
    go = want & ~stop
    if not go.any():
        return rep
    gi, gj = ci[go], cj[go]
    before = hz[gi, gj].copy()
    hz[gi, gj] = best[go].astype(hz.dtype)
    rep.update(cells=int(go.sum()), new_land=int(((before < sea) & (hz[gi, gj] >= sea)).sum()),
               max_raise=float((hz[gi, gj] - before).max()), width=float(bestd[go].max()))
    return rep
