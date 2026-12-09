"""Offline tests for way_bush (--way-no-bush). python -I way_bush_test.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import way_bush as wb  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


# vc11's layer bush densities (ground_stats.mesh_vector big + far): R4's sum over the roles' weights
BUSHD = {'forest_floor': 38.7, 'meadow_grass': 57.28, 'short_grass': 3.0, 'flora_boost': 3.0, 'town_blades': 100.0}
roles = ['base_soil', 'road', 'grass_flat', 'forest_floor', 'short_grass', 'meadow_grass', 'flora_boost', 'town_blades']
s = {r: k for k, r in enumerate(roles)}
n = 20
cov = np.zeros((len(roles), n, n), np.float32)
cov[s['short_grass']] = 0.6
cov[s['meadow_grass']] = 0.3
cov[s['forest_floor']] = 0.1
cov[s['flora_boost']] = 0.2
cov[s['road']] = 0.4
band = np.zeros((n, n), np.float32)
band[:, 8:12] = 1.0
band[:, 7] = 0.4                   # under half: not the band
T = np.ones((n, n), np.float32)
T[:5] = 0.0                        # a settlement's own ground
T[5:7] = 0.02                      # its ring
before = cov.copy()
k = wb.apply(cov, s, band, T)
on = (band >= 0.5) & (T > 0)
bushy = sum(cov[s[r]] * d for r, d in BUSHD.items())
check('on the band (outside own ground): R4\'s bush density under 1', float(bushy[on].max()) < 1.0)
check('on the band: short grass capped at 0.25, meadow, forest floor and the boost at 0',
      np.allclose(cov[s['short_grass']][on], 0.25) and not cov[s['meadow_grass']][on].any() and not cov[s['forest_floor']][on].any()
      and not cov[s['flora_boost']][on].any())
check('a settlement\'s own ground (T 0) untouched', np.array_equal(cov[:, :5], before[:, :5]))
check('its ring (T > 0) is ours: cleared', not cov[s['meadow_grass']][5:7, 8:12].any())
check('off the band (and its under-half edge) untouched', np.array_equal(cov[:, :, :8], before[:, :, :8]) and np.array_equal(cov[:, :, 12:], before[:, :, 12:]))
check('the road and the ground roles untouched', np.array_equal(cov[s['road']], before[s['road']]) and np.array_equal(cov[s['base_soil']], before[s['base_soil']]))
check('the count of texels changed', k == int(on.sum()))
check('short grass under the cap stays as it was', wb.apply(cov, s, band, T) == 0)
check('band_half: R4\'s carriageway + the margin (road 2.5, track 1.4, footpath 0.6, lane 2.5; unknown as a road)',
      wb.band_half('road') == 5.0 and wb.band_half('track') == 3.9 and wb.band_half('footpath') == 3.1 and wb.band_half('x') == 5.0 and wb.band_half('lane') == 5.0)
c2 = before.copy()
wb.apply(c2, s, band)
check('without T: the whole band', not c2[s['meadow_grass']][:, 8:12].any())
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
