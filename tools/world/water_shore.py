"""The ground meets the water (R-121, the user's 11-22 order; behind --water-shore-raise, off by default): after every water level is
final, one pass raises the ground wherever water ends over lower ground -- lakes' planes, rivers' ribbons and the sea alike -- by at
most MAX_RAISE m, so the water has a bank and no edge stands over lower ground. It uses the field's own classes and levels and
S5's shore gate's own test (water_field.shore_gate), so what it closes is what the gate counts. Never on locked ground
(settlements, roads), never on a vertex under drawn water, never within FALL_SKIP m of a fall's face (its ground is meant to be lower).
"""
import math

import numpy as np

import water_field as wf

MAX_RAISE = [3.0]      # m: the most any vertex is raised over where the pass found it
CLEAR = [0.3]          # m of ground over the water it meets
FALL_SKIP = [25.0]     # m round a fall's face
PASSES = [3]
EASE = [0.5]           # the next ring of vertices takes this share of the raise beside it


def cell_grid(field):
    n = field['n']
    xc = (np.arange(n) + 0.5) * wf.LATTICE
    return np.meshgrid(xc, xc)


def falls_of(ribbons):
    """(x, y) of each drawn fall face."""
    out = []
    for a, b in zip(ribbons or [], (ribbons or [])[1:]):
        if a['reach'] == b['reach'] and a['fall']:
            out.append(((a['x'] + b['x']) / 2, (a['y'] + b['y']) / 2))
    return np.array(out, np.float64).reshape(-1, 2)


def levels(field, sea_drawn):
    cls, lc = field['cls'], field['lev_cell']
    own = (cls == wf.L) | (cls == wf.G) | (cls == wf.VISUAL)
    return np.where(cls == wf.SEA, sea_drawn, np.where(own, lc, np.nan)).astype(np.float32)


def drawn_cells(field, ribbons, planes, sea):
    """Per cell: its centre lies inside drawn local water (a ribbon triangle, or a plane box over the sea)."""
    cls, n = field['cls'], field['n']
    ri = wf.RibbonIndex(field['ribbons']) if field.get('ribbons') else None
    out = np.zeros((n, n), bool)
    X, Y = cell_grid(field)
    lp = [p for p in planes if p[4] > sea + wf.L_ABOVE_SEA]
    for cx, cy, sx, sy, _ in lp:
        out |= (np.abs(X - cx) <= sx / 2) & (np.abs(Y - cy) <= sy / 2)
    for i, j in np.argwhere((cls == wf.L) & ~out):
        if ri is not None and ri.at(float(X[i, j]), float(Y[i, j])) is not None:
            out[i, j] = True
    return out


def shore_raise(H, sp, sea, planes, ribbons, size, lock=None, sea_drawn=None, log=print):
    """H in place (rows = y, spacing sp, from 0): the pass above. planes [(cx, cy, sx, sy, z)], ribbons as wf.build takes them (local).
    -> dict(raised, cells, left, max_raise, stepped_before_m, stepped_after_m, ...)."""
    sea_drawn = sea + 0.3 if sea_drawn is None else sea_drawn
    field = wf.build(H, sp, sea, planes, lambda X, Y: np.zeros(X.shape, bool), size, ribbons=[dict(s) for s in ribbons or []] or None, log=lambda *_: None)
    X, Y = cell_grid(field)
    lv = levels(field, sea_drawn)
    cls, n = field['cls'], field['n']
    drawn = drawn_cells(field, ribbons, planes, sea)
    falls = falls_of(field.get('ribbons'))
    H0 = H.astype(np.float32).copy()
    n0, n1 = H.shape
    near_fall = np.zeros((n, n), bool)
    for fx, fy in falls:
        near_fall |= np.hypot(X - fx, Y - fy) <= FALL_SKIP[0]
    jv, iv = (np.arange(n1) * sp / wf.LATTICE).astype(int), (np.arange(n0) * sp / wf.LATTICE).astype(int)
    vi, vj = np.clip(iv, 0, n - 1), np.clip(jv, 0, n - 1)
    ij = np.ix_(vi, vj)
    stepped0 = None
    raised_total = np.zeros(H.shape, bool)
    left = 0
    for _pass in range(PASSES[0]):
        g = wf.bilinear_grid(H, sp, X, Y).astype(np.float32)
        show = np.isfinite(lv) & (lv > g + 0.02)
        target = np.full((n, n), -np.inf, np.float32)
        stepped = 0
        for di, dj in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            s2 = np.zeros_like(show); g2 = np.full_like(g, np.inf); c2 = np.zeros_like(cls)
            a = (slice(max(0, -di), n - max(0, di)), slice(max(0, -dj), n - max(0, dj)))
            b = (slice(max(0, di), n + min(0, di)), slice(max(0, dj), n + min(0, dj)))
            s2[a] = show[b]; g2[a] = g[b]; c2[a] = cls[b]
            edge = show & ~s2
            edge[0] = edge[-1] = False; edge[:, 0] = edge[:, -1] = False
            clip = edge & (g2 < lv - wf.SHORE_TOL) & (c2 != wf.DRY)
            stepped += int(clip.sum())
            tb = np.full((n, n), -np.inf, np.float32)
            tb[b] = np.where(clip[a], lv[a], -np.inf)
            target = np.maximum(target, tb)
        if stepped0 is None:
            stepped0 = stepped
        # local water the field holds outside every drawn box and ribbon triangle: its own ground comes up to it
        own = (cls == wf.L) & ~drawn & show
        target = np.where(own, np.maximum(target, lv), target)
        want = np.isfinite(target) & ~near_fall & (g < target - wf.SHORE_TOL)
        up = target + CLEAR[0]
        can = want & (up - g <= MAX_RAISE[0])
        left = int((want & ~can).sum())
        if not can.any():
            break
        need = np.full(H.shape, -np.inf, np.float32)
        for i, j in np.argwhere(can):
            fy_, fx_ = (i + 0.5) * wf.LATTICE / sp, (j + 0.5) * wf.LATTICE / sp
            i0, j0 = int(fy_), int(fx_)
            for di in (0, 1):
                for dj in (0, 1):
                    a, b = i0 + di, j0 + dj
                    if a < n0 and b < n1:
                        need[a, b] = max(need[a, b], float(up[i, j]))
        wet_v = (show & (drawn | (cls == wf.SEA)))[ij] & (lv[ij] > H + 0.02)
        ok = ~wet_v
        if lock is not None:
            ok &= ~np.asarray(lock, bool)
        room = H0 + MAX_RAISE[0]
        raised = np.maximum(H, np.minimum(need, room))
        raised = np.where(ok, raised, H)
        delta = raised - H
        # ring: each vertex beside a raised one takes EASE of the highest raise next to it
        d2 = np.zeros_like(H)
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                if di or dj:
                    sh = np.zeros_like(H)
                    a = (slice(max(0, di), n0 + min(0, di)), slice(max(0, dj), n1 + min(0, dj)))
                    b = (slice(max(0, -di), n0 - max(0, di)), slice(max(0, -dj), n1 - max(0, dj)))
                    sh[a] = delta[b]
                    d2 = np.maximum(d2, sh)
        eased = np.minimum(H + np.maximum(delta, EASE[0] * d2), room)
        new = np.where(ok, np.maximum(raised, eased), H).astype(H.dtype)
        raised_total |= new > H + 1e-4
        H[:] = new
    g = wf.bilinear_grid(H, sp, X, Y).astype(np.float32)
    show = np.isfinite(lv) & (lv > g + 0.02)
    stepped1 = 0
    for di, dj in ((0, 1), (0, -1), (1, 0), (-1, 0)):
        a = (slice(max(0, -di), n - max(0, di)), slice(max(0, -dj), n - max(0, dj)))
        b = (slice(max(0, di), n + min(0, di)), slice(max(0, dj), n + min(0, dj)))
        e = show[a] & ~show[b] & (g[b] < lv[a] - wf.SHORE_TOL) & (cls[b] != wf.DRY)
        stepped1 += int(e.sum())
    up = H - H0
    out = dict(raised=int(raised_total.sum()), max_raise=float(up.max()) if up.size else 0.0, left=left,
               stepped_before_m=stepped0 * wf.LATTICE if stepped0 is not None else 0, stepped_after_m=stepped1 * wf.LATTICE, mean_raise=float(up[up > 0].mean()) if (up > 0).any() else 0.0)
    log(f'water shore: {out["raised"]} vertices raised (mean {out["mean_raise"]:.2f} m, most {out["max_raise"]:.2f} m; limit {MAX_RAISE[0]:g}) so water meets the '
        f'ground; stepped edges {out["stepped_before_m"] / 1000:.2f} -> {out["stepped_after_m"] / 1000:.2f} km on the 8 m lattice; {out["left"]} cells left over the limit')
    return out
