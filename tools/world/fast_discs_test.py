"""--land-growth-fast-discs (S5 11-27, builder speed): land_growth_fields.discs on each disc's own box gives the full-raster
mask byte for byte -- on the painter's grids (either orientation, ascending or descending, float32 or float64), discs off the
edge, a negative or zero radius, one disc or none -- and a grid that is not regular takes the full test.
    python fast_discs_test.py"""
import os
import sys
import time

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_fields as lgf  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def both(X, Y, ds):
    lgf.FAST_DISCS[0] = False
    a = lgf.discs(X, Y, ds)
    lgf.FAST_DISCS[0] = True
    b = lgf.discs(X, Y, ds)
    lgf.FAST_DISCS[0] = False
    return a, b


rng = np.random.default_rng(7)
x0, y0, n, st = 14000.0, 20000.0, 513, 3.17
xs = x0 + st * np.arange(n)
ys = y0 + st * np.arange(n)
ds = [(float(x), float(y), float(r)) for x, y, r in zip(rng.uniform(x0 - 80, x0 + st * n + 80, 400), rng.uniform(y0 - 80, y0 + st * n + 80, 400),
                                                         rng.uniform(1.0, 60.0, 400))]
ds += [(x0 + 10.0, y0 + 10.0, -25.0), (x0 + 500.0, y0 + 500.0, 0.0), (x0 - 5000.0, y0, 30.0), (x0 + 100.3, y0 + 200.7, 0.4)]
for dt in (np.float64, np.float32):
    X, Y = np.meshgrid(xs.astype(dt), ys.astype(dt))
    a, b = both(X, Y, ds)
    check(f'meshgrid {dt.__name__}: the same mask', np.array_equal(a, b), f'{int(a.sum())} px in, {int((a != b).sum())} differ')
    a, b = both(X.T, Y.T, ds)
    check(f'transposed {dt.__name__}: the same mask', np.array_equal(a, b))
    a, b = both(X[::-1, ::-1], Y[::-1, ::-1], ds)
    check(f'descending {dt.__name__}: the same mask', np.array_equal(a, b))
X, Y = np.meshgrid(xs, ys)
check('a negative radius is a disc of |r|, as before', both(X, Y, [(x0 + 10.0, y0 + 10.0, -25.0), (x0, y0, 1.0)])[1].sum() > 100)
a, b = both(X, Y, ds[:1])
check('one disc: the same', np.array_equal(a, b))
a, b = both(X, Y, [])
check('no discs: empty', not a.any() and not b.any())
Xj = X + rng.normal(0, 0.01, X.shape)
check('a jittered grid is not regular', lgf._grid_axes(Xj, Y) is None)
a, b = both(Xj, Y, ds)
check('...and takes the full test: the same', np.array_equal(a, b))
S = np.stack([X.ravel()[:500], Y.ravel()[:500]], -1)
a, b = both(S[:, 0], S[:, 1], ds)
check('points (1-D, land_growth_build.verges_of\'s use): the same', np.array_equal(a, b))
big = [(float(x), float(y), float(r)) for x, y, r in zip(rng.uniform(x0, x0 + st * n, 3000), rng.uniform(y0, y0 + st * n, 3000), rng.uniform(3, 30, 3000))]
lgf.FAST_DISCS[0] = False
t0 = time.perf_counter()
a = lgf.discs(X, Y, big)
t1 = time.perf_counter()
lgf.FAST_DISCS[0] = True
b = lgf.discs(X, Y, big)
t2 = time.perf_counter()
lgf.FAST_DISCS[0] = False
check('3000 discs on a 513 px node: the same, and faster', np.array_equal(a, b) and t2 - t1 < (t1 - t0) / 5,
      f'full {t1 - t0:.2f} s, boxes {t2 - t1:.3f} s')
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
