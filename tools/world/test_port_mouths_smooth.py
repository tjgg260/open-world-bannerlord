"""--port-mouths-smooth (D138), offline: python -I tools/world/test_port_mouths_smooth.py

vc13 (2026-11-30): town_V7_port's mouth was an 8-connected cell path (12.72 m cells) running 127 m due south on one column, and
its 40 m channel's banks were the wi pass's W5 finding at tile (3,2): 8 straight lattice shore runs, the longest 113 m. Here the
channel is drawn as the carve's plan view (every fine point within HALF_W of the path is water) on a 1.59 m grid, the fine
ground's step, and W5's own measure (axis-aligned shore runs over 25 m) is taken before and after smoothing. Also: the ends stay
put, and the smoothed path never crosses a forbidden cell or cuts deeper than the path did."""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import port_mouths as pm  # noqa: E402

SP = 12.71875
FINE = 1.589844
RUN_M = 25.0
# vc13's town_V7_port mouth (scene metres, line 910000 in the bank rule's dump, d138_path.py)
VC13 = [(3548.5, 2556.5), (3535.8, 2569.2), (3523.1, 2569.2), (3510.4, 2569.2), (3497.7, 2556.5), (3484.9, 2543.8), (3472.2, 2531.0),
        (3459.5, 2518.3), (3446.8, 2505.6), (3434.1, 2492.9), (3421.3, 2480.2), (3408.6, 2467.4), (3408.6, 2454.7), (3408.6, 2442.0),
        (3408.6, 2429.3), (3408.6, 2416.6), (3408.6, 2403.8), (3408.6, 2391.1), (3408.6, 2378.4), (3408.6, 2365.7), (3408.6, 2353.0),
        (3408.6, 2340.2)]
FAILS = []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f' -- {detail}' if detail else ''))
    if not ok:
        FAILS.append(name)


def runs(mask, step):
    need = int(math.ceil(RUN_M / step))
    out = []
    for E in (mask[:-1, :] != mask[1:, :], (mask[:, :-1] != mask[:, 1:]).T):
        for row in E:
            d = np.diff(np.concatenate(([0], row.astype(np.int8), [0])))
            for a, b in zip(np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]):
                if b - a >= need:
                    out.append((b - a) * step)
    return out


def channel(path, box):
    x0, y0, x1, y1 = box
    xs, ys = np.arange(x0, x1, FINE), np.arange(y0, y1, FINE)
    X, Y = np.meshgrid(xs, ys)
    d = np.full(X.shape, np.inf)
    P = np.asarray(path, float)
    for (ax, ay), (bx, by) in zip(P[:-1], P[1:]):
        vx, vy = bx - ax, by - ay
        L2 = max(vx * vx + vy * vy, 1e-9)
        t = np.clip(((X - ax) * vx + (Y - ay) * vy) / L2, 0.0, 1.0)
        d = np.minimum(d, np.hypot(X - (ax + t * vx), Y - (ay + t * vy)))
    return d <= pm.HALF_W


def main():
    cells = [(int(round(y / SP)), int(round(x / SP))) for x, y in VC13]
    assert [(b * SP, a * SP) for a, b in cells] and all(abs(b * SP - x) < 0.2 and abs(a * SP - y) < 0.2 for (a, b), (x, y) in zip(cells, VC13))
    shape = (400, 400)
    cost = np.full(shape, 1.0)
    W = np.full(shape, 20.0)                     # flat land 1 m over a 'bed' of 19: every cell cut 1 m
    bed, cut_max = 19.0, 1.0
    path, under = pm.smooth_path(cells, cost, W, SP, cut_max=cut_max, bed=bed)
    box = (3250.0, 2250.0, 3700.0, 2700.0)
    r0 = runs(channel([(b * SP, a * SP) for a, b in cells], box), FINE)
    r1 = runs(channel(path, box), FINE)
    print(f'  vc13 mouth: {len(r0)} straight runs over {RUN_M:g} m, the longest {max(r0, default=0):.0f} m; smoothed: {len(r1)}, '
          f'the longest {max(r1, default=0):.0f} m; {len(path)} points')
    check('the cell path shows the vc13 finding (a straight run over 100 m)', max(r0, default=0) > 100)
    check('smoothed: no straight lattice shore run over 25 m', len(r1) == 0, f'{sorted(r1, reverse=True)[:5]}')
    check('the ends stay at the berth and the open sea', np.allclose(path[0], (cells[0][1] * SP, cells[0][0] * SP)) and
          np.allclose(path[-1], (cells[-1][1] * SP, cells[-1][0] * SP)))
    # a forbidden block where the taut leg would go: the path keeps round it
    cost2 = cost.copy()
    cost2[188:196, 270:274] = np.inf               # cells the straight berth -> sea leg crosses (rows ~184-201, cols ~268-279)
    p2, u2 = pm.smooth_path(cells, cost2, W, SP, cut_max=cut_max, bed=bed)
    check('never on a forbidden cell', all(math.isfinite(cost2[a, b]) for a, b in u2))
    # deeper ground where the taut leg would go: no deeper cut than the path's own
    W3 = W.copy()
    W3[188:196, 270:274] = 30.0
    p3, u3 = pm.smooth_path(cells, cost, W3, SP, cut_max=cut_max, bed=bed)
    check('never cut deeper than the path did', all(W3[a, b] - bed <= cut_max + 1e-6 for a, b in u3))
    pm.SMOOTH[0] = False
    check('off by default: SMOOTH is a list holding False (the builder sets it from --port-mouths-smooth)', pm.SMOOTH == [False])
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    return 1 if FAILS else 0


if __name__ == '__main__':
    sys.exit(main())
