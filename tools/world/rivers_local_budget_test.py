"""Offline tests for --river-local-budget (rivers.LOCAL_BUDGET; coordinator-2 16-11, Hargard's pass): a navigable line from the sea
over a ridge 42 m over the sea back down to a basin at the sea's level -- closed at the ridge with the global budget 28; open all
the way with a local budget over the ridge's lowering; closed with one under it or a circle elsewhere.
    python -I tools/world/rivers_local_budget_test.py"""
import copy
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rivers  # noqa: E402

SEA, SP, BUDGET = 27.2, 10.0, 28.0
RIDGE = (3100.0, 3000.0)
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


yy, xx = np.mgrid[0:600, 0:600]   # (square: bed_along clips both axes to H.shape[0])
X = xx * SP
H = np.full(X.shape, SEA - 1.0, np.float32)                 # the river's floor and the basin: just under the sea
H[X >= 5000] = SEA - 10.0                                   # the sea
H[(X >= 3000) & (X < 3200)] = SEA + 42.0                    # the pass
H[(yy < 290) | (yy > 310)] = np.maximum(H[(yy < 290) | (yy > 310)], SEA + 30.0)   # valley sides
xs = np.arange(200.0, 5600.0, 50.0)
pts = np.stack([xs, np.full(len(xs), 3000.0)], axis=1)       # upstream (x 200) to the mouth (x 5550)
s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
LINE = dict(id=0, down=-1, up=[], pts=pts, w=np.full(len(pts), 100.0), kind='navigable', sea=True, s=s, mouth=True)


def run(local):
    rivers.LOCAL_BUDGET[:] = local
    lines = [copy.deepcopy(LINE)]
    rivers.plan(lines, H, SP, SEA, [], budget=BUDGET, log=lambda *_: None, bridge_heads=False)
    rivers.LOCAL_BUDGET[:] = []
    return lines[0]['nav'], list(rivers.LOCAL_PASSED)


ridge_k = np.nonzero(rivers.bed_along(H, SP, pts, LINE['w']) - (SEA - rivers.DEPTH) > BUDGET)[0]   # (the pass's points over the budget)
nav, lp = run([])
check('global budget 28: closed at the pass and above it', not nav[ridge_k].any() and not nav[:ridge_k[0]].any() and nav[-1],
      f'{int(nav.sum())} of {len(nav)} points navigable')
nav, lp = run([(RIDGE[0], RIDGE[1], 400.0, 50.0)])
check('local budget 50 over the pass: navigable all the way to the basin', bool(nav.all()), f'{int(nav.sum())} of {len(nav)}')
check('LOCAL_PASSED: only the pass\'s points', sorted(p[1] for p in lp) == sorted(ridge_k.tolist()) and all(p[4] > BUDGET for p in lp),
      f'{len(lp)} points, lowering {max(p[4] for p in lp) if lp else 0:.1f} m')
nav, lp = run([(RIDGE[0], RIDGE[1], 400.0, 40.0)])
check('a local budget under the pass\'s lowering: still closed', not nav[ridge_k].any() and not lp, f'{int(nav.sum())} of {len(nav)}')
nav, lp = run([(1000.0, 3000.0, 400.0, 80.0)])
check('a circle elsewhere: still closed', not nav[ridge_k].any() and not lp, f'{int(nav.sum())} of {len(nav)}')
nav0, _ = run([])
check('off (empty): as before', not rivers.LOCAL_BUDGET and np.array_equal(nav0, run([])[0]))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
