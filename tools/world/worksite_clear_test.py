"""Offline test for worksite_clear (--worksite-clear-pieces). python -I tools/world/worksite_clear_test.py"""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, 'inspector'))
import spawned  # noqa: E402
import worksite_clear as wc  # noqa: E402

FAILS = []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f': {detail}' if detail and not ok else ''))
    if not ok:
        FAILS.append(name)


pre = spawned.site_prefabs()
kind = next(k for k in ('olive', 'quarry', 'woodcut', 'garden') if k in pre[0]) if any(k in pre[0] for k in ('olive', 'quarry', 'woodcut', 'garden')) \
    else sorted(pre[0])[0]
row = f'{kind}\t100.0\t100.0\t20.0\t0.0\tvillage_X\t12'
site = wc._site(row, 0, pre)
g = lambda xs, ys: np.full(np.shape(xs), 19.7)   # noqa: E731
spots = spawned.site_layout(site, g, pre)
check('the test site lays spots', len(spots) >= 2, str(len(spots)))
x0, y0 = spots[0][1][:2]
house = np.array([(x0 - 4, y0 - 3), (x0 + 4, y0 - 3), (x0 + 4, y0 + 3), (x0 - 4, y0 + 3)])
out, turned, stuck = wc.clear([row], [house], log=lambda *_: None, prefabs=pre)
check('a site with a spot in a house is turned', turned == 1 and stuck == 0 and out[0] != row, f'{turned} {stuck}')
f = out[0].split('\t')
check('its kind, point, village and radius kept', f[0] == kind and f[1:4] == ['100.0', '100.0', '20.0'] and f[5:] == ['village_X', '12'])
s2 = wc._site(out[0], 0, pre)
check('no spot of the turned site within the margin of the house',
      not any(wc._near_poly((x, y), house, wc.MARGIN) for _pf, (x, y, _z), _l, _i in spawned.site_layout(s2, g, pre)))
far = np.array([(500.0, 500.0), (508.0, 500.0), (508.0, 506.0), (500.0, 506.0)])
out2, t2, s2_ = wc.clear([row], [far], log=lambda *_: None, prefabs=pre)
check('a site clear of every piece is left as written', out2 == [row] and t2 == 0)
ring = []                                       # houses all round the spots' ring (radii 0.6-1.0 of 12 m), the point itself free
for a in np.radians(np.arange(0, 360, 10)):
    cx, cy = 100 + 9.5 * math.cos(a), 100 + 9.5 * math.sin(a)
    ring.append(np.array([(cx - 3, cy - 3), (cx + 3, cy - 3), (cx + 3, cy + 3), (cx - 3, cy + 3)]))
ring = [q for q in ring if not wc._near_poly((100.0, 100.0), q, wc.MARGIN)]
out3, t3, s3 = wc.clear([row], ring, log=lambda *_: None, prefabs=pre)
check('a site no turn clears is left and counted', out3 == [row] and s3 == 1)
inhouse = np.array([(95.0, 97.0), (110.0, 97.0), (110.0, 103.0), (95.0, 103.0)])   # the point 10 m in from the east side, 3 from north/south
out4, _, _ = wc.clear([row], [inhouse], log=lambda *_: None, prefabs=pre)
f4 = out4[0].split('\t')
px, py = float(f4[1]), float(f4[2])
check('a point inside a house is moved off it (R-134: workers faced the wall)', not wc._near_poly((px, py), inhouse, wc.MARGIN), f'{px},{py}')
check('by the least distance: out past the nearest side (north or south, 3 m in)', abs(px - 100.0) < 1e-6 and abs(abs(py - 100.0) - (3 + wc.MARGIN + 0.25)) < 0.05,
      f'{px},{py}')
s4 = wc._site(out4[0], 0, pre)
check('and its spots clear of the house after', not any(wc._near_poly((x, y), inhouse, wc.MARGIN) for _pf, (x, y, _z), _l, _i in spawned.site_layout(s4, g, pre)))
check('a header-less unknown row passes through', wc.clear(['nonsense\tx'], [house], log=lambda *_: None, prefabs=pre)[0] == ['nonsense\tx'])
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
