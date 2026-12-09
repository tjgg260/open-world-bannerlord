"""Offline tests for land_growth (R-122): least-cost distance on open ground, the land split midway between two equal
villages, no fields on steep ground, a worn path between the villages, a ford where it crosses a narrow stream, nothing
claimed inside a settlement's own ground; and the preview renders.   python -I tools/world/land_growth_test.py"""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth as lg  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


# least-cost distance on uniform ground: 8-neighbour steps, so 40 cells straight is 40, the diagonal 40 * 1.4142
D, _ = lg.relax(np.ones((60, 60)), np.pad(np.ones((1, 1), bool), ((0, 59), (0, 59))))
check('relax: straight and diagonal distances', abs(D[0, 40] - 40) < 1e-6 and abs(D[40, 40] - 40 * 1.4142) < 1e-3,
      f'{D[0, 40]:.3f}, {D[40, 40]:.3f}')

# a synthetic window: 96 x 96 cells at 12.5 m (1.2 km), gentle land at 40 m, a steep ridge in the north-east corner, a narrow
# stream running north-south through the middle, two villages either side of it
n, sp = 96, 12.5
H = np.full((n, n), 40.0) + np.linspace(0, 3, n)[None, :]
H[70:, 70:] += (np.arange(n - 70)[:, None] + np.arange(n - 70)[None, :]) * 6.0      # ~25 degrees
lock = np.zeros((n, n), bool)
for cx in (300.0, 900.0):
    yy, xx = np.mgrid[0:n, 0:n]
    lock |= (xx * sp - cx) ** 2 + (yy * sp - 600.0) ** 2 < 60.0 ** 2
world = dict(H=H, sp=sp, sea=5.0, T=np.full((n, n), 1, np.uint8), names={1: 'Plain'},
             sets=[dict(id='village_W', kind='village', x=300.0, y=600.0), dict(id='village_E', kind='village', x=900.0, y=600.0)],
             river=[dict(id='s1', pts=np.array([[600.0, y] for y in np.arange(0, 1200.0, 25.0)]), w=np.full(48, 60.0), kind='stream')],
             roads=[], lock=lock, ox=0.0, oy=0.0)
quiet = lambda *_: None  # noqa: E731
lg.HOUSEHOLDS['village'] = 30
st = lg.simulate(world, steps=3, log=quiet)
lab = st['lab']
west, east = lab[48, 10], lab[48, 85]
check('two equal villages split the land at the stream', west != east and lab[48, 40] == west and lab[48, 55] == east,
      f'labels W {west} E {east}, at x 500 m {lab[48, 40]}, at x 690 m {lab[48, 55]}')
ar = st['lu'] == lg.LU.index('arable')
check('fields claimed, none on slopes over 8 degrees', ar.sum() > 100 and not (ar & (st['slope'] > 8)).any(),
      f'{int(ar.sum())} arable cells, {int((ar & (st["slope"] > 8)).sum())} steep')
check("nothing claimed inside a settlement's own ground", (st['lu'][lock] == lg.LU.index('own_ground')).all())
pw = lg.wear_paths(world, st, rounds=2, log=quiet)
rank = pw['rank']
row = rank[48 // 2 - 3:48 // 2 + 4, :]
check('a worn path runs between the villages', (row[:, 300 // 25 + 3:900 // 25 - 3] >= 1).any(axis=0).all(),
      f'{len(pw["chains"])} chains')
feats = lg.features(world, st, pw)
fords = [f for f in feats if f['kind'] == 'ford']
check('a ford where the path meets the narrow stream', any(abs(f['x'] - 600) < 40 for f in fords),
      ', '.join(f"{f['kind']} {f['x']:.0f},{f['y']:.0f}" for f in feats if f['kind'] in ('ford', 'bridge')))
check('no feature inside own ground', not any(lock[min(n - 1, int(f['y'] / sp)), min(n - 1, int(f['x'] / sp))] for f in feats
                                              if f['kind'] in ('farmstead', 'shrine', 'mill', 'inn')))
with tempfile.TemporaryDirectory() as td:
    p = os.path.join(td, 'spots.tsv')
    with open(p, 'w', encoding='utf-8') as fh:
        fh.write('# hero spots\nid\tkind\tx\ty\tfacing\nT1\tshrine\t1600.0\t2600.0\t0\n')
    probe = [dict(kind='shrine', x=640.0, y=620.0), dict(kind='mill', x=600.0, y=600.0), dict(kind='gallows', x=700.0, y=600.0)]
    kept, dropped = lg.hero_clear(probe, lg.read_hero_spots(p), 1000.0, 2000.0)
    check('hero spots: shrines / gallows within 70 m of an anchor dropped, other pieces kept',
          [f['kind'] for f in dropped] == ['shrine'] and dropped[0]['hero'] == 'T1' and [f['kind'] for f in kept] == ['mill', 'gallows'])
s = lg.stats(world, st, pw, feats)
check('stats: shares add up to 100 %', abs(sum(s['land_share_pct'].values()) - 100) < 0.5, str(s['land_share_pct']))
try:
    import land_growth_draw as lgd
    with tempfile.TemporaryDirectory() as td:
        p = os.path.join(td, 'c.jpg')
        lgd.closeup(world, st, pw, feats, 600.0, 600.0, 300.0, p, title='test')
        check('a close-up renders', os.path.getsize(p) > 10000)
except Exception as e:   # noqa: BLE001
    check('a close-up renders', False, repr(e))
# run 8: the hard century a slow decline, households leaving one by one through it
import land_growth_people as lgp_c  # noqa: E402
check('the hard century: four steps of the same cut, together what the shock and the regrowth left (today as before)',
      abs(lg.HARD_STEP_CUT ** len(lg.HARD_STEPS) - lg.HARD_CUT * lg.GROWTH ** 3) < 1e-9 and lg.HARD_STEPS[0] == lg.HARD_STEP
      and abs(lgp_c.PEAK * lg.HARD_TOTAL - 1.0) < 1e-9)
ly = lgp_c.leave_years([3, 4, 5, 6])
check('leavers: the last to settle left first, evenly through the century, none outside it',
      ly[6] < ly[5] < ly[4] < ly[3] and min(ly.values()) > 200 and max(ly.values()) < 300 and lgp_c.leave_years([9]) == {9: 250}, str(ly))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
