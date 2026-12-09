"""Offline tests for oddity_gate's B9b berth test (D102, naval lane 12-01): the game moors a port's ships (and a ship just bought
there) at the first 6 m spot on rings out from the quay (PortQuays.Berth -> NavalSpikeTest.FindSea); that spot's water must join
the open sea at a ship's depth. No game, no world: small made-up height grids.
python -I berth_rule_test.py -> PASS lines and ALL PASS, exit 1 on a failure."""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import oddity_gate as og  # noqa: E402

FAILS = []
SEA = og.SEA_DEFAULT
HS = 12.5
N = 200                                    # 2.5 km square


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def world(pocket=False, channel_depth=None):
    """Land 5 m over the sea; open sea (20 m deep) from y = 1700 m to the grid's south edge. pocket: a 17 m deep hole 80 m round
    (1000, 1250), shut in by land; channel_depth: a 50 m wide cut from the pocket to the sea, that deep under the sea."""
    yy, xx = np.mgrid[0:N + 1, 0:N + 1] * HS
    H = np.full(xx.shape, SEA + 5.0, np.float32)
    H[yy >= 1700] = SEA - 20.0
    if pocket:
        H[np.hypot(xx - 1000, yy - 1250) <= 80] = SEA - 17.0
    if channel_depth is not None:
        H[(abs(xx - 1000) <= 25) & (yy >= 1320) & (yy < 1700)] = SEA - channel_depth    # from the hole's rim
    return H


QUAY = ('town_T_port', 1000.0, 1100.0)

# 1. no pocket: the berth is out on the open sea, and joined
H = world()
check('open coast 600 m off: none in Berth\'s first 600 m reach', og.find_berth(H, HS, QUAY[1], QUAY[2], SEA) is None)
b = og.find_berth(H, HS, QUAY[1], QUAY[2], SEA, reach=og.BERTH_REACH[1])
check('open coast: a berth is found in its 1.5 km reach', b is not None)
check('open coast: it is on the open sea (south of 1700 m)', b is not None and b[1] >= 1700 - 1e-3)
r = og.berth_ways(H, HS, [QUAY], SEA)[QUAY[0]]
check('open coast: the berth joins the open sea at a ship\'s depth', r[0] is not None and r[1] is None)

# 2. a shut-in hole nearer the quay than the sea: the ships go in the hole -- D102 -- and B9b says so
H = world(pocket=True)
b = og.find_berth(H, HS, QUAY[1], QUAY[2], SEA)
check('shut-in hole: the berth is in the hole (FindSea takes the nearest 6 m water)',
      b is not None and math.hypot(b[0] - 1000, b[1] - 1250) <= 80)
r = og.berth_ways(H, HS, [QUAY], SEA)[QUAY[0]]
check('shut-in hole: the berth does NOT join the open sea', r[1] is not None)
check('shut-in hole: its way out tops at the land, +5 m', r[1] is not None and abs(r[1][0] - 5.0) < 0.01)

# 3. the same hole with a 4 m cut to the sea (a port mouth): joined at a ship's 2 m
H = world(pocket=True, channel_depth=4.0)
r = og.berth_ways(H, HS, [QUAY], SEA)[QUAY[0]]
check('hole with a 4 m port mouth: joined', r[0] is not None and r[1] is None)

# 4. a cut only 1 m deep: the surface joins but a ship can't pass (B9's ship test)
H = world(pocket=True, channel_depth=1.0)
r = og.berth_ways(H, HS, [QUAY], SEA)[QUAY[0]]
check('hole with a 1 m cut: not joined at a ship\'s depth, tops at -1 m', r[1] is not None and abs(r[1][0] + 1.0) < 0.01)

# 5. no 6 m water within 1.5 km: not judged (the game moors by the shore or a river lane)
H = np.full((N + 1, N + 1), SEA + 5.0, np.float32)
r = og.berth_ways(H, HS, [QUAY], SEA)[QUAY[0]]
check('no deep water: not judged', r == (None, None))

# 6. heights off the grid read as dry
check('off the grid is dry', og.height_at(H, HS, -10.0, 50.0) == math.inf and og.height_at(H, HS, 50.0, N * HS + 1) == math.inf)

# port_berths.py: the table the game reads with naval_berth_table=1 moors on water joined to the sea, never in the hole
import port_berths as pb  # noqa: E402
H = world(pocket=True)
t = pb.berths(H, HS, [QUAY], SEA)[QUAY[0]]
check('table, shut-in hole: the berth is on the open sea, not in the hole', t is not None and t[1] >= 1700 - 1e-3 and t[4] == 6.0)
check('table, shut-in hole: its berth joins the open sea (B9b agrees)',
      t is not None and og.port_ship_ways(H, HS, [('b', t[0], t[1], 40.0)], SEA)['b'] is None)
check('table: heading points at water, not the land (400 m out is sea)',
      t is not None and og.height_at(H, HS, t[0] + t[2] * 400.0, t[1] + t[3] * 400.0) < SEA - 6.0)
H = world(pocket=True, channel_depth=4.0)
t = pb.berths(H, HS, [QUAY], SEA)[QUAY[0]]
check('table, hole with a 4 m mouth: the hole is joined, so it keeps FindSea\'s berth there',
      t is not None and math.hypot(t[0] - 1000, t[1] - 1250) <= 80)
H = np.full((N + 1, N + 1), SEA - 3.5, np.float32)      # a 3.5 m deep shallow sea everywhere: the 3 m tier
H[:40, :] = SEA + 5.0
t = pb.berths(H, HS, [QUAY], SEA)[QUAY[0]]
check('table, shallow harbour: moored in 3 m water when nothing deeper', t is not None and t[4] == og.B9_SHIP_DEPTH + 1.0)
H = np.full((N + 1, N + 1), SEA + 5.0, np.float32)
check('table, no water: left out', pb.berths(H, HS, [QUAY], SEA)[QUAY[0]] is None)

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
