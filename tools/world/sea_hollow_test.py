"""Offline tests for sea_hollow.plan (--sea-hollow-floor). python -I tools/world/sea_hollow_test.py -> PASS lines, ALL PASS."""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sea_hollow as sh  # noqa: E402

FAILS = []


def check(name, ok):
    print(('PASS ' if ok else 'FAIL ') + name)
    if not ok:
        FAILS.append(name)


SEA, Q = 26.9, 2.0


def land(n=60, h=30.0):
    return np.full((n, n), h)


# a closed trench 14 m deep inside land, as town_V7's
g = land()
g[20:30, 15:45] = 12.8
new, rows = sh.plan(g, SEA, 1.2, Q)
check('a closed trench is floored at sea - 1.2', np.allclose(new[20:30, 15:45], SEA - 1.2) and rows[0][6] == 'filled')
check('nothing outside it moves', np.array_equal(new[:20], g[:20]) and np.array_equal(new[30:], g[30:]))
check('its area and rim are reported', abs(rows[0][2] - 300 * Q * Q / 1e4) < 1e-9 and abs(rows[0][4] - 30.0) < 1e-9)

# raise only: a patch partly shallower than the floor keeps those samples
g = land()
g[20:30, 15:45] = 12.8
g[20:30, 40:45] = 26.5
new, _ = sh.plan(g, SEA, 1.2, Q)
check('raise only: ground already above the floor is kept', np.allclose(new[20:30, 40:45], 26.5) and np.allclose(new[20:30, 15:40], SEA - 1.2))
check('never lowered anywhere', bool((new >= g - 1e-12).all()))

# open sea: the patch reaches the window's edge
g = land()
g[20:30, 0:45] = 12.8
new, rows = sh.plan(g, SEA, 1.2, Q)
check('a patch reaching the edge is the open sea: left', np.array_equal(new, g) and rows == [])

# a patch next to missing samples cannot be judged: left
g = land()
g[20:30, 15:45] = 12.8
g[25, 46:] = np.nan
g[25, 45] = 12.8
new, rows = sh.plan(g, SEA, 1.2, Q)
check('a patch touching a missing sample is left', np.array_equal(np.nan_to_num(new), np.nan_to_num(g)) and rows == [])

# a settlement piece standing in it below the floor holds it
g = land()
g[20:30, 15:45] = 12.8
new, rows = sh.plan(g, SEA, 1.2, Q, bases=[(25, 30, 14.0)])
check('a piece in the patch under the new floor holds it', np.array_equal(new, g) and rows[0][6] == 'held')
new, rows = sh.plan(g, SEA, 1.2, Q, bases=[(25, 30, 27.5), (5, 5, 0.0)])
check('a piece over the floor, or outside the patch, does not', rows[0][6] == 'filled')

# too big to be a basin
g = land(200)
g[10:190, 10:190] = 12.8
new, rows = sh.plan(g, SEA, 1.2, Q)
check('a closed patch over MAX_HA is left', np.array_equal(new, g) and rows[0][6] == 'too_big')

# already shallow
g = land()
g[20:30, 15:45] = 26.0
new, rows = sh.plan(g, SEA, 1.2, Q)
check('a hollow already shallower than the floor is untouched', np.array_equal(new, g) and rows == [])

# two closed patches: each judged on its own
g = land()
g[5:10, 5:10] = 12.8
g[40:50, 40:50] = 10.0
new, rows = sh.plan(g, SEA, 1.2, Q, bases=[(45, 45, 11.0)])
v = sorted(r[6] for r in rows)
check('two patches judged apart (one filled, one held)', v == ['filled', 'held'] and np.allclose(new[5:10, 5:10], SEA - 1.2)
      and np.array_equal(new[40:50, 40:50], g[40:50, 40:50]))

# diagonal contact does not join patches (4-connected)
g = land()
g[10, 10] = 12.8
g[11, 11] = 12.8
check('patches are 4-connected', len(sh.patches(g, SEA)) == 2)

# fill(): the written fine node (x-major u16) and the coarse heights, on a one-node module in a temp folder
import tempfile  # noqa: E402
import types  # noqa: E402

with tempfile.TemporaryDirectory() as M:
    d = os.path.join(M, 'terrain_fine_t')
    os.makedirs(d)
    V, q, hmin, hmax = 65, 2.0, 0.0, 100.0
    open(os.path.join(d, 'meta.txt'), 'w', encoding='utf-8').write(
        f'V {V}\nquad {q}\nnode_size {q * (V - 1)}\nnodes 1\nhmin {hmin}\nhmax {hmax}\norigin 0 0\n')
    yx = np.full((V, V), 30.0)                   # [y, x]
    yx[25:36, 20:41] = 12.8                       # the pit: map x 40-80, y 50-70
    yx[0:5, 50:60] = 12.8                         # another, at the node's edge: open (cannot be judged)
    q16 = np.round((yx - hmin) / (hmax - hmin) * 65535).astype('<u2')
    q16.T.tofile(os.path.join(d, '0_0.u16'))     # (x-major on disk)
    Hc = np.full((17, 17), 30.0)
    Hc[7:9, 5:10] = 12.8                          # coarse vertices over the pit (y 56, 64; x 40-72)
    Hc[0, 7] = 12.8                               # one over the open patch
    town = types.SimpleNamespace(id='town_T', world=(64.0, 64.0), radius=10.0)
    other = types.SimpleNamespace(id='town_U', world=(64.0, 64.0), radius=10.0)
    rows, nc, nodes = sh.fill(M, 't', [town, other], Hc, 8.0, 0.0, 0.0, SEA, 1.2, frozenset({'town_T'}), log=lambda s: None)
    back = np.fromfile(os.path.join(d, '0_0.u16'), dtype='<u2').reshape(V, V).T.astype(np.float64) / 65535 * (hmax - hmin) + hmin
    lsb = (hmax - hmin) / 65535
    check('fill: the pit is written at the floor on the fine node', np.allclose(back[25:36, 20:41], SEA - 1.2, atol=lsb))
    check('fill: the open patch at the edge and the land are as they were',
          np.allclose(back[0:5, 50:60], 12.8, atol=lsb) and np.allclose(back[40:, :], 30.0, atol=lsb))
    check('fill: the coarse vertices over the pit raised, the open one kept', np.allclose(Hc[7:9, 5:10], SEA - 1.2) and Hc[0, 7] == 12.8
          and nc == 10)
    check('fill: one census row per settlement listed, filled', len(rows) == 1 and rows[0][0] == 'town_T' and rows[0][8] == 'filled'
          and nodes == {(0, 0)})

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
