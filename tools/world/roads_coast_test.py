"""--road-coast-aware (D149): roads.ground_cost and the router on campaign sea that a settlement's ring lifted over the sea.

- Off (sunk=None): the world's land wins over the campaign's sea and lakes, as before.
- On: campaign CoastalSea and OpenSea outside the settlements' own ground (the ground rivers.coast_fix lowers to the sea - 1.5 m
  after the roads) stay walls; inside it, and lakes, land as before; a route that crossed such a strip goes round it.
    python -I roads_coast_test.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import roads  # noqa: E402

FAIL = []


def check(ok, what, detail=''):
    print(('PASS ' if ok else 'FAIL ') + what + ('' if ok else f'  [{detail}]'))
    if not ok:
        FAIL.append(what)


T_ = roads.T_
SEA = 26.9
n = 40
T = np.full((n, n), T_['Plain'], np.uint8)
H = np.full((n, n), 40.0, np.float32)
T[:, 18:22] = T_['CoastalSea']           # a strip of campaign sea, x 18-21, the ground over it lifted to 40 m by a ring
T[0:4, 18:22] = T_['Lake']               # its top a campaign lake
T[36:40, 18:22] = T_['OpenSea']
keep = np.zeros((n, n), bool)
keep[16:24, 16:24] = True                # a settlement's own ground over part of the strip (the coast leaves it)

s = roads.sunk_by_coast(T, keep)
check(bool(s[10, 19]) and bool(s[38, 19]) and not s[20, 19] and not s[2, 19] and not s[10, 10],
      'sunk_by_coast: campaign CoastalSea and OpenSea outside the settlements\' own ground; not inside it, not a lake, not plain land',
      (s[10, 19], s[38, 19], s[20, 19], s[2, 19], s[10, 10]))

C0 = roads.ground_cost(T, H, SEA)
C0n = roads.ground_cost(T, H, SEA, sunk=None)
check(np.array_equal(C0, C0n) and C0[10, 19] == 1.0 and C0[38, 19] == 1.0 and C0[2, 19] == 1.0,
      'off: the lifted campaign sea and lake are road ground at 1.0, as before (sunk=None is the old cost)')

C1 = roads.ground_cost(T, H, SEA, sunk=s)
check(np.isinf(C1[10, 19]) and np.isinf(C1[38, 19]) and C1[20, 19] == 1.0 and C1[2, 19] == 1.0 and C1[10, 10] == 1.0,
      'on: the strip outside the own ground is a wall; inside it, the lake and plain land unchanged',
      (C1[10, 19], C1[38, 19], C1[20, 19], C1[2, 19], C1[10, 10]))
Hw = H.copy()
Hw[5:8, 5:8] = 20.0
check(np.isinf(roads.ground_cost(T, Hw, SEA, sunk=s)[6, 6]) and np.isinf(roads.ground_cost(T, Hw, SEA)[6, 6]),
      'ground under the sea + 0.5 m is a wall either way')
Cf1 = roads.ground_cost(T, H, SEA, ford=True, sunk=s)
check(np.isinf(Cf1[10, 19]), 'on: the tracks\' cost (ford) keeps the strip a wall too')

# the router: from (10, 5) to (10, 34) across the strip at y 10
p0 = roads.astar(C0, H, 10.0, (5, 10), (34, 10), 0.2)
p1 = roads.astar(C1, H, 10.0, (5, 10), (34, 10), 0.2)
cross0 = [(x, y) for x, y in (p0 or []) if s[y, x]]
cross1 = [(x, y) for x, y in (p1 or []) if s[y, x]]
check(p0 is not None and len(cross0) > 0, 'off: the straight route crosses the lifted strip', (p0 is None, len(cross0)))
check(p1 is not None and not cross1 and any(keep[y, x] and T[y, x] == T_['CoastalSea'] for x, y in p1),
      'on: the route goes round through the strip\'s kept part (the settlement\'s own ground), never on sunk cells',
      (p1 is None, cross1[:3]))
plen = lambda p: float(np.hypot(*np.diff(np.array(p, float), axis=0).T).sum())   # noqa: E731 (cells; knight moves count 2.24)
check(plen(p1) > plen(p0) + 1.0, 'on: the detour is longer', (plen(p0), plen(p1)))

if FAIL:
    print(f'{len(FAIL)} FAILED')
    sys.exit(1)
print('ALL PASS')
