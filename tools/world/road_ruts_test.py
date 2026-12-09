"""Road phase 2 (11-26/27): road_decals.rut_rows / write_ruts -- on a road two darkened ruts chained end to end (a varying gauge
round a wandering middle, inside the carriageway), a faint hoof line between, now and then a puddle in a rut and a faint damp
patch; two wheel lines on a track; none on footpaths or fords; the same rows on a rebuild; the table RoadRuts.cs reads.
    python road_ruts_test.py"""
import math
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import road_decals as rdc  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


road = {'pts': [(0.0, 0.0), (600.0, 0.0)], 'tier': 2}             # along +x, y = 0
track = {'pts': [(0.0, 50.0), (0.0, 110.0)], 'tier': 3, 'flags': ['land_growth', 'track']}
foot = {'pts': [(-200.0, 0.0), (-200.0, 80.0)], 'tier': 3, 'flags': ['land_growth', 'footpath']}
ford = {'pts': [(0.0, -300.0), (50.0, -300.0)], 'tier': 2, 'surface': 'pebbles'}
rows = rdc.rut_rows([road, track, foot, ford])
by = {}
for r in rows:
    by.setdefault(r[0], []).append(r)
ruts, hoof = by.get('road', []), by.get('hoof', [])
n_p = int(600 // rdc.RUT_ROAD_PIECE)
check('a 600 m road: two ruts and one hoof line, a piece each per 6 m', len(ruts) == 2 * n_p and len(hoof) == n_p, f'{len(ruts)} ruts, {len(hoof)} hoof')
check("the ruts: road_mud_02's whole strip (its soft edges), darkened, full opacity",
      all(r[6] == 'road_mud_02_decal_d' and r[7] == (1.0, 1.0, 0.0, 0.0) and r[8] == 1.0 and r[9] == rdc.RUT_TINT for r in ruts))
check('the hoof line: faint', all(r[8] == rdc.RUT_HOOF_ALPHA and r[9] == rdc.RUT_HOOF_TINT for r in hoof))
ys = np.array([r[2] for r in ruts])
check('every rut decal stays inside the carriageway (half 2.0 m - margin)', np.all(np.abs(ys) + rdc.RUT_HALF_W <= rdc.ROAD_HALF[2] - rdc.RUT_EDGE_MARGIN + 0.05),
      f'max |y| {np.abs(ys).max():.2f}')


def ends(r):
    a = math.radians(r[3])
    h = r[4] - rdc.RUT_OVERLAP
    return np.array([r[1] - math.cos(a) * h, r[2] - math.sin(a) * h]), np.array([r[1] + math.cos(a) * h, r[2] + math.sin(a) * h])


left = sorted([r for r in ruts if r[2] > np.mean([q[2] for q in ruts]) - 10 and ends(r)[0][1] > -5], key=lambda r: r[1])
chain_ok = True
lines = {}
for r in ruts:
    a0, a1 = ends(r)
    lines.setdefault(round(a0[0], 3), []).append((a0, a1))
# every piece's end meets the next piece's start on the same line (no steps): some piece starts where each one ends
starts = [ends(r)[0] for r in ruts]
for r in ruts:
    e = ends(r)[1]
    if e[0] > 595:
        continue
    if not any(np.hypot(*(e - s_)) < 1e-6 for s_ in starts):
        chain_ok = False
        break
check('each rut is a chain: every piece starts where the one before it ends (no steps)', chain_ok)
check('the pieces reach a little past their ends (no seam)', all(abs((r[4] - rdc.RUT_OVERLAP) * 2 - rdc.RUT_ROAD_PIECE) < 0.6 for r in ruts))
mids = sorted(((r[1], r[2]) for r in hoof))
check('the hoof line wanders along the road', max(m[1] for m in mids) - min(m[1] for m in mids) > 0.3)
pud, damp = by.get('puddle', []), by.get('damp', [])
check('now and then a puddle (about one per 45 m) in a rut', 3 <= len(pud) <= 30 and all(r[6] == 'puddles_d' and r[8] == 0.9 for r in pud), f'{len(pud)}')
check('and faint damp patches (about one per 28 m)', 5 <= len(damp) <= 45 and all(r[6] == 'puddles_d' and r[8] < 0.5 for r in damp), f'{len(damp)}')
check('the same way gives the same rows (a rebuild lays the same ruts)', rdc.rut_rows([road]) == rdc.rut_rows([road]))
t = by.get('track', [])
check('a 60 m track: two chained wheel lines, 10 pieces each', len(t) == 20 and all(r[6] == 'road_mud_02_decal_d' and r[9] == rdc.RUT_TRACK_TINT for r in t),
      f'{len(t)}')
tx = sorted(r[1] for r in t)
check('the wheel lines stand about 1.5 m apart', abs((tx[-1] - tx[0]) - rdc.RUT_TRACK_GAUGE) < 0.6, f'{tx[0]:.2f}..{tx[-1]:.2f}')
check('no ruts on a footpath or a ford', not any(r[1] < -150 for r in rows) and not any(r[2] < -250 for r in rows))
with tempfile.TemporaryDirectory() as td:
    p = os.path.join(td, 'road_ruts_x.tsv')
    rdc.write_ruts(p, rows, log=lambda s: None)
    lns = open(p, encoding='utf-8').read().splitlines()
    f = lns[1].split('\t')
    check('the table: a header and one row a piece, 13 columns', lns[0].startswith('# kind') and len(lns) == len(rows) + 1 and len(f) == 13)
    check('a row reads back', f[0] in ('road', 'hoof', 'puddle', 'damp') and float(f[4]) > 0 and 0 < float(f[12]) <= 1)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
