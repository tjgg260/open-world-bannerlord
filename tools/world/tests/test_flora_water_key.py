"""D134 (2026-11-30): flora_cells' build cache keys a plan on every water grid its trees' water test read. vc11 kept a cached plan
with four birches in a ribbon's water (flora:r_2_6, 2.8-4.1 m under): the key held the planned reaches (Wl) alone, while the test
read the fill's level too, which carries the ribbons. No game, no world: a temporary build cache and a fake spool.
    python -I tools/world/tests/test_flora_water_key.py"""
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

import numpy as np  # noqa: E402

import build_cache  # noqa: E402
import flora_cells  # noqa: E402

TMP = tempfile.mkdtemp(prefix='flora_water_key_')
build_cache.ROOT = os.path.join(TMP, 'cache')
FAILS = []


def check(name, ok):
    print(('PASS ' if ok else 'FAIL ') + name)
    if not ok:
        FAILS.append(name)


class Spool:
    def __init__(self):
        self.got = []

    def encode(self, inst):
        return list(inst)

    def add(self, product):
        self.got.append(product)


SP = 8.0
H = np.full((64, 64), 50.0, np.float32)
WL = np.full((64, 64), np.nan, np.float32)          # the planned reaches: nothing here
FILL = np.full((64, 64), np.nan, np.float32)        # the fill's level (ribbons merged in)


def water_at(x, y):
    j, i = int(round(x / SP)), int(round(y / SP))
    v = np.nanmax([FILL[i, j], WL[i, j]]) if np.isfinite([FILL[i, j], WL[i, j]]).any() else np.nan
    return float(v)


def plan(ground, water):
    """Trees at four spots, each left out where the water stands over the ground (tile_flora's rule)."""
    out = []
    for x, y in ((100.0, 100.0), (110.0, 100.0), (300.0, 300.0), (310.0, 300.0)):
        g, lv = ground(x, y), water(x, y)
        if lv == lv and g < lv - 0.1:
            continue
        out.append(('tree_birch_summer', x, y))
    return out


def ground(x, y):
    return float(H[int(round(y / SP)), int(round(x / SP))])


def run(grids):
    sp_ = Spool()
    c = flora_cells._Cached('flora_tile_test', 'code1', sp_, ground, water_at, grids)
    c.add('tile_a', plan)
    return sp_.got[0], c.stage.hits


check('water_grids: None, one grid, a list', flora_cells.water_grids(None) == [] and len(flora_cells.water_grids(WL)) == 1
      and len(flora_cells.water_grids([FILL, WL])) == 2)
# cold: four trees, no water yet
p0, _ = run((SP, [H], [FILL, WL]))
check('cold: four trees on dry ground', len(p0) == 4)
# a ribbon now covers the first two trees: the fill's level there is 53 m over ground 50 m. Wl is unchanged.
FILL[11:14, 11:15] = 53.0
p1, hits = run((SP, [H], [FILL, WL]))
check('keyed on the fill too: the ribbon replans the tile, and its two trees go', len(p1) == 2 and hits == 0)
# the old key (Wl alone) would have reused the cold plan: the defect
shutil.rmtree(build_cache.ROOT, ignore_errors=True)
FILL[:] = np.nan
run((SP, [H], WL))
FILL[11:14, 11:15] = 53.0
p2, hits2 = run((SP, [H], WL))
check('the old key (planned reaches alone) kept the cold plan: four trees, two in water (the vc11 birches)', len(p2) == 4 and hits2 == 1)
# a water change outside every tree's box keeps the plan
shutil.rmtree(build_cache.ROOT, ignore_errors=True)
FILL[:] = np.nan
run((SP, [H], [FILL, WL]))
FILL[50:60, 2:6] = 60.0
p3, hits3 = run((SP, [H], [FILL, WL]))
check('water far from the trees: the cached plan is kept', len(p3) == 4 and hits3 == 1)
shutil.rmtree(TMP, ignore_errors=True)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
