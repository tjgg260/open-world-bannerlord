"""D067 b/c (11-26): native_ground's --road-through-settlements re-lay (Painter._relay_roads), its walled keeps (town_keep)
and --way-cover-strong's ways (WAYS_STRONG), on a synthetic grid.    python road_settle_test.py"""
import os
import sys
from types import SimpleNamespace

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import native_ground as ng  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


# a 100 x 60 m grid at 1 m: channels 0 base, 1 road, 2 grass (textured), 3 a tree mask
X, Y = np.meshgrid(np.arange(100.0), np.arange(60.0))
BASE, ROAD, GRASS, TREE = 0, 1, 2, 3


def ground():
    cov = np.zeros((4,) + X.shape, np.float32)
    cov[GRASS] = 1.0
    cov[TREE] = 0.8
    return cov


road = (np.abs(Y - 30.0) <= 2.0).astype(np.float32)          # a road along y = 30
clear = (np.abs(Y - 30.0) <= 6.0).astype(np.float32)
relay = ({'road': road}, road.copy(), clear)
T = np.ones(X.shape, np.float32)
T[:, :60] = 0.0                                               # a settlement's own ground over x < 60 (its window), our world past it
T[:, 50:60] = 0.5                                             # its blend ring
self_ = SimpleNamespace(_town_T=T, town_keep=[(10.0, 30.0, 15.0)], s={'road': ROAD, 'grass': GRASS, 'base': BASE},
                        pal=SimpleNamespace(masks=[TREE]), pm=True)
cov = ground()
n = ng.Painter._relay_roads(self_, cov, X, Y, relay, [GRASS], [])
on_road_in = (np.abs(Y - 30.0) <= 2.0) & (X >= 30) & (X < 60)
check('in the window, past the keep: the road is laid again (road 1, grass 0 under it)',
      np.allclose(cov[ROAD][on_road_in], 1.0) and np.allclose(cov[GRASS][on_road_in], 0.0), f'{n} texels')
check('in the window, in the corridor: the tree mask clears', np.allclose(cov[TREE][(np.abs(Y - 30.0) <= 6.0) & (X >= 30) & (X < 60)], 0.0))
check('in the window, off the corridor: the settlement ground stays', np.allclose(cov[GRASS][np.abs(Y - 30.0) > 6.0], 1.0)
      and np.allclose(cov[TREE][np.abs(Y - 30.0) > 6.0], 0.8))
keep = (X - 10.0) ** 2 + (Y - 30.0) ** 2 < 15.0 ** 2
check("inside the walled keep: the settlement's own paving stays (no road laid)", np.allclose(cov[ROAD][keep], 0.0)
      and np.allclose(cov[GRASS][keep], 1.0))
past = X >= 60
check('past the window (T = 1): untouched (4f laid the road there already)', np.allclose(cov[ROAD][past], 0.0) and np.allclose(cov[GRASS][past], 1.0))
cov2 = ground()
self_._town_T = np.ones(X.shape, np.float32)
check('no window in the node: nothing changes', ng.Painter._relay_roads(self_, cov2, X, Y, relay, [GRASS], []) == 0 and np.array_equal(cov2, ground()))
# town_keep: walled settlements only, at ROAD_KEEP_SHARE of the centre-to-gate way
towns = [SimpleNamespace(id='town_x', kind='town', world=(100.0, 100.0), gate_world=(100.0, 240.0)),
         SimpleNamespace(id='castle_x', kind='castle', world=(500.0, 500.0), gate_world=(560.0, 580.0)),
         SimpleNamespace(id='village_x', kind='village', world=(900.0, 900.0), gate_world=(950.0, 900.0))]
k = ng.town_keep(towns)
check('town_keep: the town and the castle, not the village', [round(r, 1) for _, _, r in k] == [round(0.95 * 140, 1), round(0.95 * 100, 1)], f'{k}')
# --way-cover-strong: tracks and footpaths at full weight, the footpath's noise floor 0.9; the other ways as they were
check('WAYS_STRONG: track and footpath carriageways at 1.0, footpath floor 0.9',
      ng.WAYS_STRONG['track'][1] == 1.0 and ng.WAYS_STRONG['footpath'][1] == 1.0 and ng.WAYS_STRONG['footpath'][5] == 0.9)
check("WAYS_STRONG: the track keeps its widths; the footpath paints 2.2 m (a 1.6 m stroke is one 1.59 m texel: 0.25-1.0 by where it falls)",
      all(ng.WAYS_STRONG['track'][i] == ng.WAYS['track'][i] for i in (0, 2, 4, 6)) and 2 * ng.WAYS_STRONG['footpath'][0] >= 2.2 - 1e-9)
check('the switches are off by default', ng.SETTLE_ROADS[0] == 0 and ng.ROAD_TIERS[0] == 0)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
