"""O1 (R-134): our own buildings in the countryside, judged as a player would see them at the yard gate. For every one of our
runtime-asset buildings (kinds.tsv 'ours_building'; markers and parts are not judged here, S1/S2/W8 judge them all):

- the yard: the drawn (fine) ground under its footprint against its base. Its uphill side sunk over O1_SINK m into the ground,
  or the ground falling over O1_RELIEF m across the footprint, is a finding; sunk over O1_SINK_FAIL m, a fail. (S2 counts
  buried mesh share; this names the slope that does it, which --own-yards removes.)
- too close: its footprint, grown by O1_GAP m, meets another of ours (a keep on its motte is a stack: kinds.tsv 'ours_stack').
- through it: a placed tree whose trunk stands inside its footprint (shrunk O1_IN m), or a native piece (not ground, decal or
  natural: geometry.S4_SKIP / NATURAL) whose box covers over O1_SHARE of its footprint or holds its centre, at its height.

  python -I wi.py rules <module> <world> --only O1"""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kinds  # noqa: E402
from rules import Result  # noqa: E402

O1_SINK, O1_SINK_FAIL, O1_RELIEF = 0.3, 1.0, 0.5
O1_GAP, O1_IN, O1_SHARE, O1_CELL = 1.0, 0.3, 0.10, 40.0
OURS = kinds.rx('ours_building')
STACK = kinds.rx('ours_stack')
BANKED, O1_BANK = re.compile(r'watermill'), 3.0     # own_yards.FILL_MAX: a mill's bank side may stand this deep in the bank


def footprint_world(fp, Mk):
    P = np.asarray(fp, np.float64).reshape(-1, 2)
    return P @ Mk[:2, :2].T + Mk[:2, 3]


def _axes(P):
    e = np.roll(P, -1, 0) - P
    n = np.stack([-e[:, 1], e[:, 0]], 1)
    return n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)


def gap(P, Q):
    """The separation of two convex polygons along their edge normals (negative: they overlap), m."""
    best = -1e9
    for n in np.vstack([_axes(P), _axes(Q)]):
        a, b = P @ n, Q @ n
        best = max(best, max(a.min() - b.max(), b.min() - a.max()))
    return best


def inside(P, x, y, shrink=0.0):
    """Points (x, y arrays) inside the convex polygon P (counter- or clockwise), at least shrink m in."""
    e0, e1 = P[1] - P[0], P[2] - P[1]
    s = 1.0 if e0[0] * e1[1] - e0[1] * e1[0] >= 0 else -1.0
    ok = np.ones(np.shape(x), bool)
    for a, b in zip(P, np.roll(P, -1, 0)):
        e = b - a
        n = np.hypot(*e) or 1.0
        ok &= s * ((e[0] * (y - a[1]) - e[1] * (x - a[0])) / n) >= shrink
    return ok


def grid_in(P, step=1.0):
    lo, hi = P.min(0), P.max(0)
    X, Y = np.meshgrid(np.arange(lo[0], hi[0] + 1e-6, step), np.arange(lo[1], hi[1] + 1e-6, step))
    X, Y = X.ravel(), Y.ravel()
    m = inside(P, X, Y, 0.05)
    return np.concatenate([X[m], P[:, 0]]), np.concatenate([Y[m], P[:, 1]])


def o1(M, scene, W, lib=None, ground=None):
    import own
    r = Result('O1', 'our buildings: yard slope, too close, a tree or native piece through them')
    if ground is None:
        import grounds
        ground = grounds.fine(M, scene)
    n0 = getattr(W, 'n_base', len(W.rows))
    ours = []
    for k in range(n0):
        row = W.rows[k]
        if row[1] != 'custom_assets' or row[4] != 'ours_asset' or not OURS.search(row[5]):
            continue
        r.cov['eligible'] += 1
        j = own.asset_json(M, row[5])
        if not j or not j.get('footprint'):
            r.cant(row[5], '-', 'no footprint in its asset json', key=row[2])
            continue
        P = footprint_world(j['footprint'], W.M[k])
        ours.append((k, P, float(W.M[k][2, 3]), float(j.get('height') or 10.0)))
    # the yard
    for k, P, z, _h in ours:
        row = W.rows[k]
        X, Y = grid_in(P)
        g = ground.at(X, Y)
        g = g[~np.isnan(g)]
        place = f'({P[:, 0].mean():.0f},{P[:, 1].mean():.0f},{z:.1f})'
        if not len(g):
            r.cant(row[5], place, 'no fine ground under it', key=row[2])
            continue
        r.cov['judged'] += 1
        sink, relief = float(g.max() - z), float(g.max() - g.min())
        if BANKED.search(row[5]) and sink <= O1_BANK:
            # a watermill is set into its river bank by design (own_yards leaves it): its bank-side wall in the ground is
            # how a mill stands; floating on the wheel side is S1's to judge
            if sink > O1_SINK:
                r.add('finding', row[5], place, f'yard: set into its bank {sink:.1f} m (a mill: allowed to {O1_BANK:.0f} m)',
                      key=f'yard:{row[2]}')
        elif sink > O1_SINK or relief > O1_RELIEF:
            r.add('fail' if sink > O1_SINK_FAIL else 'finding', row[5], place,
                  f'yard: its uphill side {max(sink, 0):.1f} m in the ground, {relief:.1f} m of fall under it', key=f'yard:{row[2]}')
    # too close
    cells = {}
    for i, (k, P, z, h) in enumerate(ours):
        lo, hi = P.min(0) - O1_GAP, P.max(0) + O1_GAP
        for cx in range(int(lo[0] // O1_CELL), int(hi[0] // O1_CELL) + 1):
            for cy in range(int(lo[1] // O1_CELL), int(hi[1] // O1_CELL) + 1):
                cells.setdefault((cx, cy), []).append(i)
    seen = set()
    for ids in cells.values():
        for a_ in range(len(ids)):
            for b_ in range(a_ + 1, len(ids)):
                i, j = ids[a_], ids[b_]
                if (i, j) in seen:
                    continue
                seen.add((i, j))
                (ka, Pa, za, ha), (kb, Pb, zb, hb) = ours[i], ours[j]
                d = gap(Pa, Pb)
                if d >= O1_GAP:
                    continue
                na, nb = W.rows[ka][5], W.rows[kb][5]
                if STACK.search(na) or STACK.search(nb):
                    r.exempt('ours_stack')
                    continue
                r.add('finding', na, f'({Pa[:, 0].mean():.0f},{Pa[:, 1].mean():.0f})',
                      f'{"overlaps" if d < 0 else f"{d:.1f} m from"} {nb} at ({Pb[:, 0].mean():.0f},{Pb[:, 1].mean():.0f})',
                      key=f'close:{W.rows[ka][2]}|{W.rows[kb][2]}')
    # a tree through it
    bins = {}
    for i, (k, P, z, h) in enumerate(ours):
        lo, hi = P.min(0), P.max(0)
        for cx in range(int(lo[0] // O1_CELL), int(hi[0] // O1_CELL) + 1):
            for cy in range(int(lo[1] // O1_CELL), int(hi[1] // O1_CELL) + 1):
                bins.setdefault((cx, cy), []).append(i)
    trees = {}
    for t in range(n0, len(W.rows)):
        if W.rows[t][4] != 'flora_tree':
            continue
        x, y = float(W.M[t][0, 3]), float(W.M[t][1, 3])
        for i in bins.get((int(x // O1_CELL), int(y // O1_CELL)), ()):
            if inside(ours[i][1], np.array([x]), np.array([y]), O1_IN)[0]:
                trees.setdefault(i, []).append(W.rows[t][5])
    for i, ts in trees.items():
        k, P, z, _h = ours[i]
        r.add('finding', W.rows[k][5], f'({P[:, 0].mean():.0f},{P[:, 1].mean():.0f},{z:.1f})',
              f'{len(ts)} placed tree{"s" if len(ts) > 1 else ""} through it ({", ".join(sorted(set(ts))[:3])})', key=f'tree:{W.rows[k][2]}')
    # a native piece through it
    if lib is not None:
        import geometry
        from geometry import _bbox_of, is_ours, NATURAL, S4_SKIP
        cache, hit = {}, {}
        for k in geometry.base_rows(W):
            row = W.rows[k]
            if is_ours(row) or S4_SKIP.search(row[5]) or NATURAL.search(row[5]) or S4_SKIP.search(W.shapes[int(W.shape[k])][0]):
                continue
            x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
            cx_, cy_ = int(x // O1_CELL), int(y // O1_CELL)
            cand = sorted({i for dx in (-1, 0, 1) for dy in (-1, 0, 1) for i in bins.get((cx_ + dx, cy_ + dy), ())})
            if not cand:
                continue
            b = _bbox_of(lib, W, int(W.shape[k]), cache)
            if b is None:
                continue
            lo, hi, _ = b
            C = np.array([[xx, yy, zz] for xx in (lo[0], hi[0]) for yy in (lo[1], hi[1]) for zz in (lo[2], hi[2])])
            Pw = C @ W.M[k][:, :3].T + W.M[k][:, 3]
            wlo, whi = Pw.min(0), Pw.max(0)
            for i in cand:
                ko, P, z, h = ours[i]
                if whi[2] < z - 0.5 or wlo[2] > z + h or (wlo[:2] > P.max(0)).any() or (whi[:2] < P.min(0)).any():
                    continue
                X, Y = grid_in(P)
                m = (X >= wlo[0]) & (X <= whi[0]) & (Y >= wlo[1]) & (Y <= whi[1])
                c = P.mean(0)
                if m.mean() > O1_SHARE or (wlo[0] <= c[0] <= whi[0] and wlo[1] <= c[1] <= whi[1]):
                    hit.setdefault(i, []).append((row[5], float(m.mean())))
        for i, ps in hit.items():
            k, P, z, _h = ours[i]
            r.add('finding', W.rows[k][5], f'({P[:, 0].mean():.0f},{P[:, 1].mean():.0f},{z:.1f})',
                  'native piece through it: ' + ', '.join(f'{n} ({s:.0%})' for n, s in ps[:3]), key=f'native:{W.rows[k][2]}')
    r.notes.append(f'{len(ours)} of our buildings; {len(seen)} close pairs tested; {len(trees)} with a tree through them')
    return r
