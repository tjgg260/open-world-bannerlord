"""--never-bare-outskirts (R-154, 12-03): never-bare's ground (Painter._palette_keep's bare_ok) on a settlement's own ground past its core,
off the town's own paths / yards (town_own), and nothing inside the core; off, as before (town < 0.5 never). Stub painter, no world.
    python never_bare_outskirts_test.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


x = np.arange(0.0, 400.0, 2.0)
X, Y = np.meshgrid(x, np.arange(-20.0, 22.0, 2.0))
own = np.zeros(X.shape, bool)
own[:, (x >= 250) & (x < 270)] = True               # the town scene's own path / yard across the box at x 250-270


def keep(on):
    pt = object.__new__(ng.Painter)
    pt.s = {'forest_floor': 0, 'trees_conifer': 1, 'trees_broadleaf': 2, 'trees_dry': 3}
    pt.cores = {0: (0.0, 0.0, 100.0)}
    pt._v = dict(X=X, Y=Y, assigned=np.ones(X.shape, bool), clear=np.ones(X.shape, np.float32),
                 town=np.zeros(X.shape, np.float32), ff0=np.zeros(X.shape, np.float32), town_own=own)
    saved = (ng.NEVER_BARE[0], ng.NEVER_BARE_OUTSKIRTS[0])
    try:
        ng.NEVER_BARE[0] = 0.7
        ng.NEVER_BARE_OUTSKIRTS[0] = on
        pt._palette_keep(np.zeros((4,) + X.shape, np.float32))
    finally:
        ng.NEVER_BARE[0], ng.NEVER_BARE_OUTSKIRTS[0] = saved
    return pt._v['bare_ok']


off = keep(False)
check(not off.any(), 'off: a settlement\'s own ground (T 0) never takes never-bare\'s grass, as before')
on = keep(True)
row = on[10]
core_edge = 100.0 + ng.OUTSKIRT_START
check(not row[x < core_edge].any(), 'on: nothing inside the core and its start band (walls, streets)')
past = x >= core_edge + ng.OUTSKIRT_FADE
check(bool(row[past & ~own[10]].all()), 'on: the outskirts past the core may take grass')
check(not row[own[10]].any(), 'on: never on the town\'s own paths, paving, fields or yards')
check(ng.NEVER_BARE_OUTSKIRTS[0] is False, 'off by default')
check(bool(ng.TOWN_OWN_TEX.search('ground_earth')) and bool(ng.TOWN_OWN_TEX.search('empire_road_floor')) and not ng.TOWN_OWN_TEX.search('ground2'),
      'the town\'s own ground by texture: earth, paving, paths kept; the plain apron (ground2) may grass')
print('never_bare_outskirts_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
