"""Offline tests for --coast-grade (rivers.COAST_GRADE; coordinator-2 16-11): coast_fix's lifted flats rise from the campaign shore
(sea + land_lift at the water, + R by D m inland); off = the flat lift as before; kept port ways, locked ground and natural land
untouched; nothing lowered.   python -I tools/world/rivers_coast_grade_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rivers          # noqa: E402
import road_data as rd  # noqa: E402

SEA, SP, R, D = 26.9, 5.0, 1.0, 30.0
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


n = 80
yy, xx = np.mgrid[0:n, 0:n]
T = np.where(xx < 20, rd.TERRAIN['OpenSea'], rd.TERRAIN['Plain']).astype(np.int32)    # campaign sea west of x 100 m
H0 = np.where(xx < 20, SEA - 5.0, SEA - 1.0).astype(np.float32)                        # the land beside it under the sea (flats)
H0[:, 60:] = SEA + 6.0                                                                 # natural land over the sea in the east
keep = np.zeros((n, n), bool); keep[38:42, 20:60] = True                               # a kept port way out to the sea
lock = np.zeros((n, n), bool); lock[5:10, 30:40] = True                                # a settlement's own ground


def run(grade):
    rivers.COAST_GRADE[:] = [grade, D]
    H = H0.copy()
    rivers.coast_fix(H, T, SEA, lock=lock, keep=keep, sp=SP, log=lambda *_: None)
    rivers.COAST_GRADE[:] = [0.0, 30.0]
    return H


off, on = run(0.0), run(R)
flat = (xx >= 20) & (xx < 60) & ~keep & ~lock
check('off: the flat lift as before (sea + 0.4)', bool(np.allclose(off[flat], SEA + 0.4)))
row = on[60, 20:40]
dist = (np.arange(20, 40) - 19) * SP                                                   # (the first land vertex is one step from the sea)
want = SEA + 0.4 + R * np.minimum(1.0, dist / D)
check('on: the flats rise from the shore by R over D m', float(np.abs(row - want).max()) < 0.25,
      f'worst {float(np.abs(row - want).max()):.3f} m; at the shore {row[0]:.2f}, at {D:g} m+ {row[-1]:.2f}')
check('on: full height past D m', bool(np.allclose(on[60, 30:58], SEA + 0.4 + R)))
check('kept port ways untouched', bool(np.array_equal(on[keep], H0[keep])))
check('locked ground untouched', bool(np.array_equal(on[lock], H0[lock])))
check('natural land over the sea untouched', bool(np.array_equal(on[:, 60:], H0[:, 60:])))
check('nothing lowered on land', bool((on[:, 20:] >= H0[:, 20:] - 1e-6).all()))
check('the banks of a kept way also rise from it', float(on[43, 45]) < float(on[50, 45]) and float(on[43, 45]) < SEA + 0.4 + 0.5 * R,
      f'1 vertex off the way {float(on[43, 45]):.2f}, 8 off {float(on[50, 45]):.2f}')
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
