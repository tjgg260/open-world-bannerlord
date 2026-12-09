"""Offline tests for road_gates (--road-gate-join): no game, no world. python -I road_gates_test.py -> PASS lines, ALL PASS / exit 1."""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import road_gates as rg  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


# A 600 m scene at 1 m: own ground a 150 m disc round (300, 300); the gate at (300, 200) (south); a native way from the gate
# straight south out of the own ground and on (x 296..304); a second way east from the centre that stops at r 120 (inside);
# a stray texel on the edge north.
sp = 1.0
n = 600
W = np.zeros((n, n), np.float32)
W[0:201, 296:305] = 1.0              # rows are y: the south way, y 0..200
W[296:305, 300:421] = 1.0            # the east way, x 300..420 (r 120)
W[450, 300] = 1.0                    # a stray texel at the north edge
check('way_layers: by layer or texture name, not by physics material',
      rg.way_layers([dict(name='first_material', tex='ground_grass_a_d', phys='path'), dict(name='road', tex='ground_roads_a_d'),
                     dict(name='tarla', tex='plowed_field_a_d', phys='path'), dict(name='pathway', tex='ground_forest')]) == [1, 3])
ex = rg.exits(W, sp, (300.0, 300.0), lambda th: 150.0, gate=(300.0, 200.0))
check('exits: one exit (the south way), the stray texel and the inner way ignored', len(ex) == 1)
e = ex[0] if ex else dict(x=0, y=0, heading=0, main=False, width=0)
check('exits: on the edge, south (300, 150)', abs(e['x'] - 300.0) < 3 and abs(e['y'] - 150.0) < 3)
check('exits: heading outward along the way (south, -90 deg)', abs(math.degrees(e['heading']) + 90.0) < 8.0)
check('exits: its way reaches the gate (main)', e['main'])
check('exits: width about the way\'s (9 m)', 5.0 <= e['width'] <= 12.0)
check('choose: the main exit', rg.choose(ex, math.radians(-90.0)) == [e])
# no exit is main: the one nearest the gate's bearing
e2 = [dict(e, main=False, bearing=math.radians(-90.0)), dict(e, main=False, bearing=math.radians(90.0), x=1.0)]
check('choose: none main -> the exit nearest the gate\'s bearing', rg.choose(e2, math.radians(-80.0)) == [e2[0]])
# joins: our road runs east-west 250 m south of the settlement (y -100), from x -400 to 1000; the exit at (300, 150) heading south
road = dict(pts=np.array([(x, -100.0) for x in np.arange(-400.0, 1001.0, 25.0)]), tier=2, surface='road', kind='road')
inside = lambda x, y: math.hypot(x - 300.0, y - 300.0) <= 152.0  # noqa: E731
J = rg.joins([dict(e, sid='village_t')], [road], 80.0, inside)
check('joins: one join, to the road 250 m south', len(J) == 1 and abs(J[0]['dist'] - 250.0) < 13)
if J:
    p = J[0]['pts']
    check('joins: starts on the native way at the edge (3 m inside it) and ends on our road', abs(p[1, 0] - 300) < 1 and abs(p[1, 1] - 150) < 1
          and abs(p[-1, 1] + 100.0) < 0.5 and p[0, 1] > p[1, 1])
    check('joins: the arriving road\'s tier and kind', J[0]['tier'] == 2 and J[0]['kind'] == 'road' and J[0]['gate_join'] == 'village_t')
    # it leaves along the way's heading first (the first 40 m keep close to x 300)
    first = p[(p[:, 1] < 150) & (p[:, 1] > 110)]
    check('joins: leaves along the native way\'s line (within 4 m of it over its first 40 m)', len(first) == 0 or float(np.abs(first[:, 0] - 300).max()) < 4.0)
track = dict(road, tier=3, kind='track')
Jt = rg.joins([dict(e, sid='village_t')], [track], 80.0, inside)
check('joins: a join meeting a track is still a road (T2, kind road): the gate\'s approach',
      len(Jt) == 1 and Jt[0]['tier'] == 2 and Jt[0]['kind'] == 'road')
near = dict(road, pts=np.array([(x, 140.0) for x in np.arange(200.0, 400.0, 10.0)]))
check('joins: an exit with a road of ours within 20 m needs none', rg.joins([dict(e, sid='v')], [near], 80.0, None) == [])
far = dict(road, pts=road['pts'] + (0.0, -600.0))
check('joins: no road within reach, no join', rg.joins([dict(e, sid='v')], [far], 80.0, inside) == [])
# a road behind the way (north of the exit, the way heading south) is not taken when one ahead is in reach
behind = dict(road, pts=np.array([(x, 190.0) for x in np.arange(150.0, 160.0, 5.0)]))
J2 = rg.joins([dict(e, sid='v')], [behind, road], 80.0, None)
check('joins: the road ahead of the way, not one behind it', len(J2) == 1 and abs(J2[0]['pts'][-1, 1] + 100.0) < 0.5)
# a second join: only short and apart from the first
e_far = dict(e, x=420.0, y=250.0, heading=0.0, bearing=math.radians(40.0), main=True)
e_near = dict(e, x=305.0, y=150.0, bearing=math.radians(-88.0))
e0 = dict(e, bearing=math.radians(-90.0))
J3 = rg.joins([dict(e0, sid='v'), dict(e_near, sid='v'), dict(e_far, sid='v')], [road], 80.0, None)
check('joins: no second join next to the first (under 30 deg round the edge) nor over 150 m', len(J3) == 1)
gs = rg.gate_side_exit((300.0, 300.0), lambda th: 150.0, math.radians(-90.0))
check('gate_side_exit: on the edge at the gate\'s bearing, heading out, not main', abs(gs['x'] - 300) < 1e-6 and abs(gs['y'] - 150) < 1e-6
      and not gs['main'] and gs['gate_side'])
T = np.array([0.0, 0.01, 0.03, 0.05, 0.3, 1.0])
w = rg.relay_weight(T)
check('relay_weight: 0 on its own ground (T 0), full from RING_FADE (T 0.05) on, rising between', w[0] == 0.0 and w[3] == 1.0 and w[5] == 1.0
      and 0.0 < w[1] < w[2] < 1.0)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
