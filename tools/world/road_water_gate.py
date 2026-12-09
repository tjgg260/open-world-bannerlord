"""Every edge of a built road graph against the water it lies on (the relay, 2026-11-22: roads on the blue): runs where the road's ground is under
water deeper than a ford, and whether a crossing stands there (a bridge deck of native_bridges, or a ferry edge). Read only.

    python -I road_water_gate.py <module> <scene> [ford depth m = 0.6]        exit 1 when a run has no crossing"""
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fine_heights   # noqa: E402
import land_growth_roads as lr   # noqa: E402
import water_field as wf   # noqa: E402
import window_tables as wt   # noqa: E402

STEP = 4.0
DECK = 14.0         # m from a deck's line at which the road runs on it


def depth_fn(M, scene, cx0, cy0):
    """depth(x, y) in scene metres: (water over the ground, ground height), 0 on dry ground, nan where no ground is known."""
    g = fine_heights.FineGrid(M, scene)
    R = wf.Reader(open(os.path.join(M, f'water_field_{scene}.bin'), 'rb').read())
    mx, my = struct.unpack_from('<ff', R.d, 44)
    # a window's field: scene metres with its map corner at 44, or (older) map metres from its own origin
    ox, oy = (0.0, 0.0) if (mx or my) else (cx0, cy0) if R.ox > 1000 or R.oy > 1000 else (0.0, 0.0)

    def depth(x, y):
        z = g.height(x + g.ox, y + g.oy)          # (the fine heights' origin is the window's corner on the map)
        if z is None:
            return float('nan'), float('nan')
        c, lev = R.at(x + ox, y + oy)
        if c == wf.SEA:
            return max(0.0, R.sea - z), z
        if c == wf.DRY or lev is None:
            return 0.0, z
        return max(0.0, lev - z), z
    return depth


def main():
    M, scene = sys.argv[1:3]
    ford = float(sys.argv[3]) if len(sys.argv) > 3 else 0.6
    cx0, cy0, size = wt.scene_map(M, scene)
    g = lr.Graph.read(os.path.join(M, f'native_road_graph_{scene}.tsv'), os.path.join(M, f'native_road_nodes_{scene}.tsv'), cx0, cy0)
    depth = depth_fn(M, scene, cx0, cy0)
    decks = []
    p = os.path.join(M, f'native_bridges_{scene}.tsv')
    if os.path.exists(p):
        for l in open(p, encoding='utf-8'):
            c = l.rstrip('\r\n').split('\t')
            if not l.startswith('#') and len(c) > 8:
                decks.append(tuple(float(v) for v in c[3:7]))          # the deck's two ends, scene metres
    decks = np.array(decks).reshape(-1, 4)
    bad, good, wet_m, all_m, unknown = [], [], 0.0, 0.0, 0
    for i, e in sorted(g.edges.items()):
        pts = np.asarray(e['pts'], np.float64)
        c = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
        s = np.arange(0.0, c[-1], STEP)
        x, y = np.interp(s, c, pts[:, 0]), np.interp(s, c, pts[:, 1])
        d = np.array([depth(a, b)[0] for a, b in zip(x, y)])
        all_m += len(s) * STEP
        unknown += int(np.isnan(d).sum())
        m = np.nan_to_num(d) > ford
        wet_m += m.sum() * STEP
        k = np.nonzero(np.diff(np.concatenate([[0], m.view(np.int8), [0]])))[0].reshape(-1, 2)
        for a, b in k:
            L = (b - a) * STEP
            mid = (float(x[(a + b) // 2]), float(y[(a + b) // 2]))
            near = 0.0
            if len(decks):
                px, py = x[a:b][None], y[a:b][None]
                ux, uy = (decks[:, 2] - decks[:, 0])[:, None], (decks[:, 3] - decks[:, 1])[:, None]
                t = np.clip(((px - decks[:, 0][:, None]) * ux + (py - decks[:, 1][:, None]) * uy) / np.maximum(ux ** 2 + uy ** 2, 1e-6), 0, 1)
                dd = np.hypot(px - decks[:, 0][:, None] - t * ux, py - decks[:, 1][:, None] - t * uy).min(0)
                near = float((dd < DECK).mean())
            row = (i, e['flags'], round(L), round(float(np.nanmax(d[a:b])), 1), mid, near)
            (good if 'ferry' in e['flags'] or near > 0.6 else bad).append(row)
    print(f'{scene}: {len(g.edges)} edges, {all_m / 1000:.1f} km, {wet_m / 1000:.2f} km under more than {ford} m of water; '
          f'{len(good)} runs with a crossing (deck or ferry), {len(bad)} without ({len(decks)} bridge decks; {unknown} points with no ground known)')
    for t, rows in (('NO CROSSING', bad), ('crossing', good)):
        for i, fl, L, dm, mid, near in sorted(rows, key=lambda r: -r[2]):
            print(f'  {t}: edge {i} [{fl or "-"}] {L} m, deepest {dm} m, at ({mid[0]:.0f},{mid[1]:.0f}), {near:.0%} of it on a deck')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
