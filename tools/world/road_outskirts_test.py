"""--road-over-outskirts (R-154, option b): native_ground.outskirt_weight and Painter._relay_roads on a made-up settlement window, with
--road-gate-join on: a way running out from a core over the window's own ground (T 0). Off: as before (nothing on own ground).
    python road_outskirts_test.py
"""
import os
import sys
import types

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


core = (0.0, 0.0, 100.0)
x = np.arange(0.0, 400.0, 2.0)
X, Y = np.meshgrid(x, np.arange(-10.0, 12.0, 2.0))
w = ng.outskirt_weight(X, Y, [core])
row = w[5]
check(float(row[x < 100 + ng.OUTSKIRT_START].max()) == 0.0, 'nothing inside the core and its start band (native streets)')
check(float(row[x >= 100 + ng.OUTSKIRT_START + ng.OUTSKIRT_FADE].min()) == 1.0, 'full past the hand-off')
mid = row[(x > 100 + ng.OUTSKIRT_START) & (x < 100 + ng.OUTSKIRT_START + ng.OUTSKIRT_FADE)]
check(len(mid) and 0.0 < float(mid.min()) and float(mid.max()) < 1.0 and bool(np.all(np.diff(mid) >= 0)), 'eased in, no seam')


def run(on):
    pt = object.__new__(ng.Painter)
    pt._town_T = np.zeros(X.shape, np.float32)          # the whole box is the window's own ground
    pt.cores = {0: core}
    pt.town_keep = []
    pt.s = {'road': 0}
    pt.pm = False
    pt.pal = types.SimpleNamespace(masks=[])
    cov = np.zeros((2, ) + X.shape, np.float32)
    cov[1] = 1.0                                        # the town scene's own ground (ground2)
    road = (np.abs(Y) < 2.5).astype(np.float32)         # our way along y = 0
    saved = (ng.GATE_JOIN[0], ng.ROAD_OVER_OUTSKIRTS[0])
    try:
        ng.GATE_JOIN[0] = 1
        ng.ROAD_OVER_OUTSKIRTS[0] = on
        ng.Painter._relay_roads(pt, cov, X, Y, ({'road': road}, road, np.zeros(X.shape, np.float32)), [1], [])
    finally:
        ng.GATE_JOIN[0], ng.ROAD_OVER_OUTSKIRTS[0] = saved
    return cov


off = run(False)
check(float(off[0].max()) == 0.0, 'off: nothing of ours on a settlement\'s own ground, as before')
on = run(True)
r_ = on[0][5]
check(float(r_[x < 100 + ng.OUTSKIRT_START].max()) == 0.0, 'on: the core keeps native\'s ground under the way')
far = x > 100 + ng.OUTSKIRT_START + ng.OUTSKIRT_FADE
check(float(r_[far].min()) > 0.99 and float(on[1][5][far].max()) < 0.01, 'on: past the hand-off the road takes the ground; the town\'s thins under it')
check(float(on[0][0].max()) == 0.0, 'on: off the way the town\'s ground is untouched')
check(np.allclose(on.sum(0), 1.0, atol=1e-5), 'weight only moves')
print('road_outskirts_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
