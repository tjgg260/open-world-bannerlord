"""Offline tests for --river-ridge-except (rivers.RIDGE_EXCEPT; the user 2026-11-22: one river exempt, the rule itself as it is for A7_3
and every other river) and dry_land.plan_radius.
    python -I tools/world/rivers_ridge_except_test.py"""
import copy
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dry_land  # noqa: E402
import rivers  # noqa: E402

SEA, SP, BUDGET = 27.2, 10.0, 28.0
SPEC = 'mouth:18951,21277,150'
ok = True
# hw4's eleven ridge passes, from its build log (2026-11-16): line, x, y of the crest, cut to the navigable bed m. A7_3's are line 334's two.
HW4 = [(410, 13208, 23104, 30.8), (318, 21819, 20051, 30.7), (334, 22862, 3466, 30.4), (109, 42385, 32859, 29.6), (217, 11784, 24515, 29.3),
       (109, 42767, 32973, 29.0), (109, 42589, 32897, 28.4), (334, 22188, 3351, 28.4), (410, 13081, 22824, 28.2), (410, 12394, 22964, 28.1),
       (410, 12165, 23447, 28.3)]


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


# a line from x 200 to the sea over two ridges 7 m over the budget: A at x 1500-1800, B at x 3000-3300
yy, xx = np.mgrid[0:600, 0:600]
X = xx * SP
H = np.full(X.shape, SEA - 1.0, np.float32)
H[X >= 5000] = SEA - 10.0
for a, b in ((1500, 1800), (3000, 3300)):
    H[(X >= a) & (X < b)] = SEA + 30.0
H[(yy < 290) | (yy > 310)] = np.maximum(H[(yy < 290) | (yy > 310)], SEA + 30.0)
xs = np.arange(200.0, 5600.0, 50.0)
pts = np.stack([xs, np.full(len(xs), 3000.0)], axis=1)
s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
LINE = dict(id=0, down=-1, up=[], pts=pts, w=np.full(len(pts), 100.0), kind='navigable', sea=True, s=s, mouth=True)


def run(spec):
    rivers.RIDGE_PASS[:] = [10.0, 500.0]
    rivers.RIDGE_EXCEPT[:] = rivers.parse_ridge_except(spec)
    lines = [copy.deepcopy(LINE)]
    rivers.plan(lines, H, SP, SEA, [], budget=BUDGET, log=lambda *_: None, bridge_heads=False)
    rivers.RIDGE_EXCEPT[:] = []
    rivers.RIDGE_PASS[:] = [0.0, 0.0]
    return lines[0]['nav'], [(r['x'], round(r['cut'], 1)) for r in rivers.RIDGES], list(rivers.RIDGE_EXEMPTED)


nav0, rid0, _ = run('')
check('no exemption: both ridges pass', bool(nav0.all()) and len(rid0) == 2, f'{int(nav0.sum())} of {len(nav0)}; {rid0}')
nav1, rid1, ex1 = run('a:1650,3000,150')
check('ridge A exempt: closed there and above, B still passes',
      not nav1[xs < 1500].any() and bool(nav1[xs > 3300].all()) and len(rid1) == 1 and len(ex1) == 1 and ex1[0][0] == 'a', f'{rid1} {ex1}')
nav2, rid2, ex2 = run('elsewhere:9000,9000,150')
check('an exemption elsewhere changes nothing', np.array_equal(nav2, nav0) and rid2 == rid0 and not ex2)
check('the spec parses', rivers.parse_ridge_except('x:1,2,3; y:4,5,6') == [('x', 1.0, 2.0, 3.0), ('y', 4.0, 5.0, 6.0)])
check('off by default', rivers.RIDGE_EXCEPT == [] and rivers.parse_ridge_except('') == [])

# the user's one river: on hw4's plan A7_3 (line 334) and the other nine passes are outside the circle by more than a closed stretch
rivers.RIDGE_EXCEPT[:] = rivers.parse_ridge_except(SPEC)
_, ex, ey, er = rivers.RIDGE_EXCEPT[0]
near = min(float(np.hypot(x - ex, y - ey)) for _, x, y, _ in HW4)
check('none of hw4\'s 11 passes (A7_3\'s two included) is exempted', all(rivers.ridge_exemption([(x, y)]) == '' for _, x, y, _ in HW4))
check('...by more than the rule\'s 500 m stretch plus the radius', near > er + 500.0, f'nearest pass {near:.0f} m away')
check('the mouth itself is', rivers.ridge_exemption([(18951, 21277)]) == 'mouth')
rivers.RIDGE_EXCEPT[:] = []

check('dry rule, as before (off): a 126 m half width is wet to 93 m', abs(dry_land.plan_radius(126.0, 30.0, False) - 93.0) < 1e-9)
check('dry rule, fixed: to 156 m', abs(dry_land.plan_radius(126.0, 30.0, True) - 156.0) < 1e-9)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
