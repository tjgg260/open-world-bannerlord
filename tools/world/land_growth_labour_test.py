"""Offline tests for land_growth_labour.py: the year's work is done in its window by the hands there are, a gang a furlong, and what is not done is said.
    python -I tools/world/land_growth_labour_test.py"""
import json
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth as lg  # noqa: E402
import land_growth_fields as lgf  # noqa: E402
import land_growth_labour as ll  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


SP = 12.71875


def make(td, houses, n=160):
    """A square of arable with a pasture strip, one village in the middle with `houses` houses in its scene."""
    lu = np.full((n, n), lg.LU.index('arable'), np.int8)
    lu[:40, :] = lg.LU.index('pasture')
    lu[70:90, 70:90] = lg.LU.index('own_ground')
    lab = np.zeros((n, n), np.int32)
    seeds = [dict(id='village_V1_1', kind='village', x=80 * SP, y=80 * SP, hh=5.0, alive=True, scene_houses=houses)]
    H = np.add.outer(np.arange(n) * 0.2, np.zeros(n))
    tab = lgf.table(H, SP, lu, lab, seeds)
    np.save(os.path.join(td, 'land_growth_landuse.npy'), lu)
    np.save(os.path.join(td, 'land_growth_crop.npy'), np.zeros_like(lu))
    json.dump(dict(sp=SP), open(os.path.join(td, 'land_growth_landuse.json'), 'w'))
    lgf.save(os.path.join(td, 'land_growth_furlongs.npz'), tab)
    json.dump(dict(seeds=seeds, features=[dict(kind='farmstead', of='village_V1_1', x=1.0, y=1.0), dict(kind='deserted', of='village_V1_1', x=2.0, y=2.0)]),
              open(os.path.join(td, 'land_growth.json'), 'w'))


with tempfile.TemporaryDirectory() as td:
    make(td, 40)
    us, H, rows, idle = ll.plan(td, log=lambda *_: None)
    hands = int(H['village_V1_1'][2] * ll.HANDS)
    check('hands are the houses its scene shows and the dwellings outside, not the deserted ones', H['village_V1_1'][2] == 41.0, str(H['village_V1_1'][2]))
    check('three fields: every corn furlong has its crop', {u['crop'] for u in us if u['kind'] == 'field'} <= {'winter', 'spring', 'fallow'} and any(u['kind'] == 'field' for u in us))
    worst = max(sum(v[2] for v in ll.at_work(us, d, 10) if v[3] != 'grazing a flock') for d in range(ll.YEAR))
    check('never more people at work than there are hands', worst <= hands, f'{worst} of {hands}')
    check('no gang is bigger than a furlong holds', max(w[4] for u in us for w in u['work']) <= ll.GANG)
    bad = [(u['id'], w) for u in us for w in u['work'] if w[0] != 'grazing a flock' and not any(op[0] == w[0] and op[1] <= w[1] and w[2] <= op[2] for op in ll.OPS[(u['kind'], u['crop'])])]
    check('every stretch lies in its operation\'s window', not bad, str(bad[:2]))
    tm = [sum(w[6] for u in us for w in u['work'] if w[1] <= d <= w[2]) for d in range(ll.YEAR)]
    check('never more plough teams out than the village yokes', max(tm) <= max(1, int(H['village_V1_1'][2] / ll.TEAM_HOUSEHOLDS)) and max(tm) > 0, f'{max(tm)}')
    check('a plough gang is the people of one team', max(w[4] for u in us for w in u['work'] if w[6]) <= ll.PLOUGH_GANG)
    flock = [w for u in us for w in u['work'] if w[0] == 'grazing a flock']
    check('a village with pasture keeps a flock out from spring to autumn', flock and all(w[1] == 0 and w[2] == 62 for w in flock))
    done = {}
    for u in us:
        for op in ll.OPS.get((u['kind'], u['crop']), ()):
            md = sum(w[4] * (w[2] - w[1] + 1) for w in u['work'] if w[0] == op[0])
            done[(u['id'], op[0])] = md / (op[3] * u['ha'])
    check('work done is at most what the land asks (a day\'s gang more)', max(done.values()) <= 1.0 + ll.GANG / 3.0 and min(done.values()) >= 0, f'{max(done.values()):.2f}')
    r = [x for x in rows if x[0] == us[0]['id']] or rows
    check('a row has the table\'s columns, the last its furlong', len(rows[0]) == 18 and rows[0][0].startswith(rows[0][17] + '_'))
    ll.write(td, 'sc', rows)
    head = open(os.path.join(td, 'land_work_sc.tsv'), encoding='utf-8').readline()
    tail = open(os.path.join(td, 'land_work_sc.tsv'), encoding='utf-8').read().splitlines()[-1]
    check('the table ends with the labour code that made it', tail == f'# made_by land_growth_labour.py {ll.code_hash()}' and len(ll.code_hash()) == 12, tail)
    check('and its header names them', head.startswith('# id\tkind\tcrop\tx\ty\tradius\tvillage\top\tday_from\tday_to') and head.rstrip('\n').count('\t') == 17)
    # at a time nobody is at work (night)
    check('nobody works at night but the shepherd is home too', ll.at_work(us, 22, 2) == [])
with tempfile.TemporaryDirectory() as td:
    # commons, no pasture furlong: the flock grazes the nearest common ground
    make(td, 40)
    lu_ = np.load(os.path.join(td, 'land_growth_landuse.npy'))
    lu_[lu_ == lg.LU.index('pasture')] = lg.LU.index('rough')
    np.save(os.path.join(td, 'land_growth_landuse.npy'), lu_)
    us_c, H_c, rows_c, _ = ll.plan(td, log=lambda *_: None)
    fl_c = [(u['id'], w) for u in us_c for w in u['work'] if w[0] == 'grazing a flock']
    g_c = ll.grazing(td, H_c)
    check('commons count as grazing: a village with commons and no pasture keeps a flock on them', fl_c and all(i == 'common_village_V1_1_pasture' for i, _ in fl_c) and
          g_c['village_V1_1'][0] >= ll.MIN_FLOCK_HA and any(r[0] == 'common_village_V1_1_pasture' and r[17] == 'common_village_V1_1' for r in rows_c), f'{fl_c[:1]} {g_c}')
with tempfile.TemporaryDirectory() as td:
    make(td, 3)
    _, _, _, idle_s = ll.plan(td, log=lambda *_: None)
with tempfile.TemporaryDirectory() as td:
    make(td, 200)
    _, _, _, idle_b = ll.plan(td, log=lambda *_: None)
check('few hands leave more land unworked than many', sum(idle_s.values()) > sum(idle_b.values()) + 1, f'{sum(idle_s.values()):.0f} ha against {sum(idle_b.values()):.0f}')
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
