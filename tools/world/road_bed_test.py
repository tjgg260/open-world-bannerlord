"""Road phase 2 (11-26): fine_ways' --road-bed on a flat world -- the carriageway sunk under its verges with a crown and a soft
shoulder, nothing past the shoulder, a junction sunk once, footpaths and the switch off untouched.    python road_bed_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fine_ways as fw  # noqa: E402
import roads as rd  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


depth, crown, sh = fw.BED[2]
half = rd.TIERS[2]['half']
check('bed_sink: the middle stands crown above the full depth', abs(fw.bed_sink(0.0, half, depth, crown, sh) - (depth - crown)) < 1e-9)
check('bed_sink: the full depth at the carriageway edge', abs(fw.bed_sink(half, half, depth, crown, sh) - depth) < 1e-9)
check('bed_sink: nothing past the shoulder', fw.bed_sink(half + sh + 0.01, half, depth, crown, sh) == 0.0)
d = np.linspace(half, half + sh, 20)
s = fw.bed_sink(d, half, depth, crown, sh)
check('bed_sink: the shoulder eases down without a step', np.all(np.diff(s) <= 1e-12) and abs(s[0] - depth) < 1e-9)
check('every bed fits its tier\'s corridor and cut', all(rd.TIERS[t]['half'] + b[2] <= rd.TIERS[t]['corridor'] and b[0] <= rd.TIERS[t]['cut']
                                                        for t, b in fw.BED.items()))

SP, SPF = 12.7, 1.59
H = np.zeros((40, 40), np.float32)


def run(segs, on):
    fw.ROAD_BED[0] = 1 if on else 0
    try:
        ways = fw.Ways(H, H, SP, road_segments=segs)
        fine = np.zeros((200, 200), np.float32)
        ways.apply(fine, 0.0, 0.0, SPF)
        return fine
    finally:
        fw.ROAD_BED[0] = 0


ew = {'pts': [(20.0, 160.0), (300.0, 160.0)], 'tier': 2}          # along y = 160 m, x 20..300
ns = {'pts': [(160.0, 20.0), (160.0, 300.0)], 'tier': 2}          # along x = 160 m
row = int(round(160.0 / SPF))
col = int(round(100.0 / SPF))
off = run([ew], False)
check('switch off: a flat road changes nothing', np.allclose(off, 0.0))
on = run([ew], True)
mid = on[row, col]
check('switch on: the road\'s middle sinks by about depth - crown', abs(mid + (depth - crown)) < 0.03, f'{mid:.3f}')
far = on[row + int(round((half + sh + 2.0) / SPF)), col]
check('switch on: past the shoulder the ground stays', abs(far) < 1e-6, f'{far:.4f}')
ys = (np.arange(200) * SPF - 160.0)
prof = on[:, col]
check('switch on: the bed is deepest at the carriageway, never deeper than the depth', prof.min() >= -depth - 1e-4 and prof[np.abs(ys) > half + sh + SPF].max() <= 1e-6)
both = run([ew, ns], True)
check('a junction sinks once (the deeper of the two ways), not twice', both[row, int(round(160.0 / SPF))] >= -depth - 1e-4,
      f'{both[row, int(round(160.0 / SPF))]:.3f}')
foot = run([dict(ew, flags=['land_growth', 'footpath'])], True)
check('a land-growth footpath is trodden, not sunk', np.allclose(foot, 0.0))
peb = run([dict(ew, surface='pebbles')], True)
check('a ford\'s pebble bed is not sunk', np.allclose(peb, 0.0))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
