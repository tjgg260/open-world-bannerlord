"""--sea-hollow-floor M --sea-hollow-ids ID[,ID...] (S5 2026-12-01, vc14 known issue 4; 0 = off): a closed hollow under the sea in a
listed settlement's ground gets a floor M metres under the sea, so the sea over it reads shallow and lit.

town_V7 (vlandia_town_g, levelled -263.1 m: its own water 290 m lands on our sea, 26.9 m): under its lower wall the native harbour
basin is a closed trench 0.7 ha, rim 27.1 m, floor 12.8 m -- 14 m of the sea's water over it, drawn near black at the foot of the
66 deg bank (ring_town_V7_near). The water field classes it SEA, so water_dry_draw does not touch it (audit/float/v7_pit_shape.py).

Within 1.5 radii of each listed settlement's centre, on the final fine heights: every 4-connected patch of ground below the sea that
reaches neither the window's edge nor a missing sample (so it is not the open sea) is raised -- raise only -- to sea - M where it is
deeper. Nothing above the water moves; the water's own level and the field stay as they are. A patch is left as it is when a
settlement piece's base stands in it below the new floor (it would be buried), or when it is larger than MAX_HA (not a basin).
The coarse vertices over a filled patch are raised to the same floor. Census rows: settlement, patch centre, area, old floor, rim,
samples raised, coarse vertices raised, verdict."""
import math
from collections import deque

import numpy as np

REACH = 1.5        # window half-size: this many of the settlement's radii (+ PAD m)
PAD = 50.0
MAX_HA = 5.0       # a closed patch larger than this is no harbour basin: left as it is


def patches(g, sea):
    """Closed 4-connected patches of finite ground below the sea: [(rows, cols)] -- a patch touching the window's edge or a nan sample
    is open (the sea itself, or ground this window cannot judge) and left out."""
    n0, n1 = g.shape
    low = np.isfinite(g) & (g < sea)
    nan = ~np.isfinite(g)
    seen = np.zeros(g.shape, bool)
    out = []
    for i0, j0 in zip(*np.nonzero(low)):
        if seen[i0, j0]:
            continue
        seen[i0, j0] = True
        q = deque([(i0, j0)])
        cells, open_ = [], False
        while q:
            a, b = q.popleft()
            cells.append((a, b))
            if a in (0, n0 - 1) or b in (0, n1 - 1):
                open_ = True
            for u, v in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                if 0 <= u < n0 and 0 <= v < n1:
                    if nan[u, v]:
                        open_ = True
                    elif low[u, v] and not seen[u, v]:
                        seen[u, v] = True
                        q.append((u, v))
        if not open_:
            out.append((np.array([c[0] for c in cells]), np.array([c[1] for c in cells])))
    return out


def rim(g, rr, cc):
    """The lowest ground just outside a patch (its spill height)."""
    inside = np.zeros(g.shape, bool)
    inside[rr, cc] = True
    ring = np.zeros(g.shape, bool)
    ring[1:, :] |= inside[:-1, :]
    ring[:-1, :] |= inside[1:, :]
    ring[:, 1:] |= inside[:, :-1]
    ring[:, :-1] |= inside[:, 1:]
    ring &= ~inside & np.isfinite(g)
    return float(g[ring].min()) if ring.any() else float('nan')


def plan(g, sea, depth, q, bases=(), max_ha=MAX_HA):
    """(new heights, rows): the window g (rows y, cols x; step q) with each closed patch's floor raised to sea - depth. bases: the
    settlement pieces' (row, col, z) in this window. rows: (row centre, col centre, ha, old floor, rim, samples raised, verdict)."""
    new = g.copy()
    floor = sea - depth
    rows = []
    for rr, cc in patches(g, sea):
        ha = len(rr) * q * q / 1e4
        bed = float(g[rr, cc].min())
        r_ = rim(g, rr, cc)
        ci, cj = float(rr.mean()), float(cc.mean())
        if bed >= floor:
            continue                                     # (shallow already)
        if ha > max_ha:
            rows.append((ci, cj, ha, bed, r_, 0, 'too_big'))
            continue
        mask = np.zeros(g.shape, bool)
        mask[rr, cc] = True
        held = [z for i, j, z in bases if 0 <= i < g.shape[0] and 0 <= j < g.shape[1] and mask[i, j] and z < floor + 0.05]
        if held:
            rows.append((ci, cj, ha, bed, r_, 0, 'held'))
            continue
        up = mask & (g < floor)
        new[up] = floor
        rows.append((ci, cj, ha, bed, r_, int(up.sum()), 'filled'))
    return new, rows


def fill(M, scene, towns, H, sp, cx0, cy0, sea, depth, ids, guard=None, log=print):
    """--sea-hollow-floor: the listed settlements' closed hollows under the sea floored at sea - depth on the written fine heights
    and the coarse heights H (raise only). Returns (census rows, coarse vertices raised, fine nodes rewritten)."""
    import native_seat
    fine = native_seat.Fine(M, scene)
    out, raised_c, nodes_t = [], 0, set()
    floor = sea - depth
    for st in towns:
        if st.id not in ids:
            continue
        wx, wy = float(st.world[0]), float(st.world[1])
        R = REACH * float(st.radius) + PAD
        g0, (x0, y0), q, ij0 = fine.window(wx - R, wy - R, wx + R, wy + R)
        bases = []
        if guard is not None and guard.Z is not None:
            for (px, py, _r), z in zip(guard.P, guard.Z):
                if abs(px - wx) <= R and abs(py - wy) <= R:
                    bases.append((int(round((py - y0) / q)), int(round((px - x0) / q)), float(z)))
        new, rows = plan(g0, sea, depth, q, bases)
        changed = np.isfinite(new) & (new > g0 + 0.02)
        nc = 0
        if changed.any():
            nodes_t |= fine.write_window(new, ij0, changed)
            # the coarse vertices over the raised samples: the same floor (raise only)
            ii, jj = np.nonzero(changed)
            xs, ys = x0 + jj * q, y0 + ii * q
            ci = np.round((ys - cy0) / sp).astype(int)
            cj = np.round((xs - cx0) / sp).astype(int)
            ok = (ci >= 0) & (ci < H.shape[0]) & (cj >= 0) & (cj < H.shape[1])
            for a, b in set(zip(ci[ok].tolist(), cj[ok].tolist())):
                # (only a vertex whose own fine sample was raised: one on the rim keeps the bank)
                fi, fj = int(round((cy0 + a * sp - y0) / q)), int(round((cx0 + b * sp - x0) / q))
                if 0 <= fi < changed.shape[0] and 0 <= fj < changed.shape[1] and changed[fi, fj] and H[a, b] < floor:
                    H[a, b] = floor
                    nc += 1
        raised_c += nc
        for ci_, cj_, ha, bed, r_, n, verdict in rows:
            out.append((st.id, round(x0 + cj_ * q - cx0, 1), round(y0 + ci_ * q - cy0, 1), round(ha, 2), round(bed, 1), round(r_, 2), n,
                        nc if verdict == 'filled' else 0, verdict))
        log(f'sea hollow: {st.id}: ' + (', '.join(f'{r[8]} {r[3]:.2f} ha floor {r[4]:.1f} -> {floor:.1f} m (rim {r[5]:.1f})' for r in out
                                                  if r[0] == st.id) or 'no closed hollow under the sea'))
    fine.close()
    return out, raised_c, nodes_t


def write_census(M, scene, rows):
    import os
    with open(os.path.join(M, f'sea_hollow_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('settlement\tx\ty\tha\tfloor_was\trim\tsamples_raised\tcoarse_raised\tverdict\n')
        for r in rows:
            f.write('\t'.join(str(v) for v in r) + '\n')
