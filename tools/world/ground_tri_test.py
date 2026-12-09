"""Offline tests for ground_tri (--coarse-engine-tris). python -I ground_tri_test.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ground_tri as gt  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def old(H, sp, x, y):
    """hybrid_build._bilinear before the switch, verbatim."""
    x = np.asarray(x, np.float64); y = np.asarray(y, np.float64)  # noqa: E702
    j = np.clip(x / sp, 0.0, H.shape[1] - 1.001); i = np.clip(y / sp, 0.0, H.shape[0] - 1.001)  # noqa: E702
    j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0  # noqa: E702
    return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti


rng = np.random.default_rng(7)
H = rng.normal(0, 20, (40, 50)).astype(np.float32)
sp = 12.7
xs, ys = rng.uniform(-30, 50 * sp + 30, 4000), rng.uniform(-30, 40 * sp + 30, 4000)
gt.ENGINE[0] = 0
check('ENGINE 0: the old bilinear heights byte for byte (in and off the grid)', np.array_equal(gt.at(H, sp, xs, ys), old(H, sp, xs, ys)))
gt.ENGINE[0] = 1
T = gt.at(H, sp, xs, ys)
check('ENGINE 1: the vertices themselves', np.allclose(gt.at(H, sp, np.arange(49) * sp, np.zeros(49)), H[0, :49]))
# one square, corners a 0, b (x+1) 0, c (y+1) 0, d (x+1, y+1) 4: bilinear at its centre is 1, the triangles 2 (on the diagonal)
Q = np.array([[0.0, 0.0], [0.0, 4.0]])
check('ENGINE 1: on the (0,0)-(1,1) diagonal, the diagonal\'s height (2), not bilinear\'s (1)', abs(float(gt.at(Q, 1.0, 0.5, 0.5)) - 2.0) < 1e-9)
check('ENGINE 1: below the diagonal (u > v) on the a-b-d triangle', abs(float(gt.at(Q, 1.0, 0.75, 0.25)) - 1.0) < 1e-9)
check('ENGINE 1: above it (v > u) on the a-c-d triangle', abs(float(gt.at(Q, 1.0, 0.25, 0.75)) - 1.0) < 1e-9)
# continuity: along the diagonal and across square edges the surface has no step
e = 1e-7
pts = rng.uniform(sp, 30 * sp, (500, 2))
check('ENGINE 1: continuous (no step across the diagonal or the square edges)',
      float(np.abs(gt.at(H, sp, pts[:, 0] + e, pts[:, 1]) - gt.at(H, sp, pts[:, 0], pts[:, 1])).max()) < 1e-3)
gt.ENGINE[0] = 0
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
