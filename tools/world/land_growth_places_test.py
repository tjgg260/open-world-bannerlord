"""Offline tests for land_growth_places.py: the run's places as building sites, and the game's table holding only what stands.
    python -I tools/world/land_growth_places_test.py"""
import json
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_labour as ll  # noqa: E402
import land_growth_places as lp  # noqa: E402
import land_growth_tables as lt  # noqa: E402
import wild_build as wb  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


CX0, CY0 = 11396.0, 16280.0
SEEDS = [dict(id='village_V1_1', kind='village', x=2000.0, y=2000.0, hh=5, alive=True, culture='vlandia'),
         dict(id='hamlet_9', kind='hamlet', x=6000.0, y=6000.0, hh=4, alive=True, parent='village_B1_1', culture='battania')]
FEATS = [dict(kind='farmstead', x=2300.0, y=2100.0, hamlet='hamlet_0', of='village_V1_1', cause_code='holder', cause='c', fate='lived_in', founded=40),
         dict(kind='inn', x=2500.0, y=2500.0, road=[2500.0, 2475.0], cause_code='night', cause='c2', drinkers=20.0),
         dict(kind='alehouse', x=6100.0, y=6000.0, road=[6075.0, 6000.0], cause_code='drink', cause='c3', drinkers=18.0),
         dict(kind='inn', x=9000.0, y=100.0, road=[9000.0, 75.0], cause_code='night', cause='c2', drinkers=30.0),
         dict(kind='boundary_stone', x=50.0, y=50.0, owner='village_V1_1', owner2='hamlet_9', cause_code='boundary', cause='c5'),
         dict(kind='cottage', x=2340.0, y=2120.0, hamlet='hamlet_0', of='village_V1_1', cause_code='cottager', cause='c', fate='lived_in', founded=90),
         dict(kind='deserted', x=2400.0, y=2200.0, of='village_V1_1', cause_code='holder', cause='c', fate='deserted', changed=200, founded=190)]
with tempfile.TemporaryDirectory() as td:
    json.dump(dict(features=FEATS, seeds=SEEDS), open(os.path.join(td, 'land_growth.json'), 'w'))
    world = dict(roads=[], ox=CX0, oy=CY0)
    lt.places(td, 'window', world, None, FEATS + [dict(kind='lurk', x=100.0, y=200.0, passers=7.0, cells=9, cause_code='robbing', cause='c4')], lambda x, y: 10.0, SEEDS, log=lambda *_: None)
    s = lp.sites(td, CX0, CY0)
    check('an inn and an alehouse are sites, a farm is not', [(v['id'], v['kind'], v['template']) for v in s] ==
          [('lp_inn_0', 'inn', 'coaching_inn'), ('lp_alehouse_0', 'relay_post', 'alehouse'), ('lp_inn_1', 'inn', 'hall_inn')], str([(v['id'], v['template']) for v in s]))
    check('map metres, and the heading runs from the road to the house', abs(s[0]['x'] - (CX0 + 2500)) < 1e-6 and abs(s[0]['heading'] - 90.0) < 1e-6 and abs(s[1]['heading']) < 1e-6)
    check("the owner is the nearest settlement, a hamlet's its village; a culture without its own template builds as Vlandia",
          s[0]['owner'] == 'village_V1_1' and s[1]['owner'] == 'village_B1_1' and s[1]['culture'] == 'vlandia')
    p = os.path.join(td, 'wilderness_sites_sc.tsv')
    wb.write_window_sites(p, s[:2], CX0, CY0, lambda x, y: 5.0, {'lp_inn_0': (2510.0, 2505.0)})
    r = wb._read_sites(p)
    check('written as a window file and read back in map metres', abs(r[0]['x'] - (CX0 + 2510)) < 0.06 and r[1]['template'] == 'alehouse' and len(r) == 2)
    # (12-02 vc15 gate) plan() adds ferry landings from the roads with no file row: they are left out, not a KeyError
    ferry = dict(id='ferry_0', kind='ferry', culture='*', x=CX0 + 3000.0, y=CY0 + 3000.0, heading=90.0, template='*')
    wb.write_window_sites(p, s[:2] + [ferry], CX0, CY0, lambda x, y: 5.0)
    r = wb._read_sites(p)
    check('a ferry landing from the roads is left out of the window file', len(r) == 2 and all(v['kind'] != 'ferry' for v in r), str([v['id'] for v in r]))
    M = os.path.join(td, 'm')
    os.mkdir(M)
    n, gone = lp.finish(M, 'sc', td, {'lp_inn_0': (2510.0, 2505.0), 'lp_alehouse_0': (6100.0, 6000.0)}, {0: (2310.0, 2105.0, 3)}, lambda x, y: 7.0, log=lambda *_: None)
    check('only what stands has a row', n == {'farmstead': 1, 'inn': 1, 'alehouse': 1, 'lurk': 1, 'hamlet': 1} and gone == {'inn': 1, 'deserted': 1, 'cottage': 1, 'boundary_stone': 1}, f'{n} {gone}')
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(M, 'land_places_sc.tsv'), encoding='utf-8') if not l.startswith('#')]
    by = {c[0]: dict(zip(lt.PLACE_COLS, c)) for c in rows}
    check('where it stands, with its pieces', by['lp_inn_0']['x'] == '2510.0' and by['lp_farmstead_0']['built'] == '3' and by['lp_farmstead_0']['z'] == '7.00')
    check('the columns things-todo-wild reads by name, and the run\'s year', open(os.path.join(M, 'land_places_sc.tsv'), encoding='utf-8').readline().strip() == '# run_year=300' and
          {'cause_code', 'founded', 'fate', 'road', 'owner', 'use_x'} <= set(lt.PLACE_COLS))
    check('a hamlet is a place of its own, at its built houses, and its houses link to it', by['lp_hamlet_0']['x'] == '2310.0' and by['lp_hamlet_0']['households'] == '1' and
          'pair:lp_hamlet_0' in by['lp_farmstead_0']['links'], str(by['lp_hamlet_0']))
    src = open(os.path.join(td, 'land_places_window.tsv'), encoding='utf-8').read()
    check('a boundary with a hamlet is with its mother village', 'village_B1_1' in next(l for l in src.splitlines() if l.startswith('lp_boundary_stone_0')) and 'hamlet_9' not in src)
    check('causes by code', 'night\tc2' in open(os.path.join(M, 'land_causes.tsv'), encoding='utf-8').read())
    # the land tables' check: a land_work made by this labour code is copied and logged with its hash; one made by other code stops the build
    ll.write(td, 'window', [('0_0_field', 'field', 'winter', '1.0', '2.0', '90', 'village_V1_1', 'reaping', '30', '31', '6', '18', '3', '0', '0', '2.8', '400', '0_0')])
    said = []
    lp.finish(M, 'sc', td, {'lp_inn_0': (2510.0, 2505.0)}, {}, lambda x, y: 7.0, log=said.append)
    h = lp._md5(os.path.join(td, 'land_work_window.tsv'))
    check('a land_work made by this labour code is copied, and the log names each table\'s hash', lp._md5(os.path.join(M, 'land_work_sc.tsv')) == h and
          any(f'land_work_window.tsv {h[:12]}' in s_ for s_ in said) and any('each the run\'s own by hash' in s_ for s_ in said), str(said[:1]))
    w = open(os.path.join(td, 'land_work_window.tsv'), encoding='utf-8').read()
    open(os.path.join(td, 'land_work_window.tsv'), 'w', encoding='utf-8', newline='\n').write(w.replace(ll.code_hash(), '000000000000'))
    try:
        lp.finish(M, 'sc', td, {}, {}, lambda x, y: 7.0, log=lambda *_: None)
        stopped = ''
    except SystemExit as e:
        stopped = str(e)
    check('a land_work made by other labour code stops the build', 'was made by land_growth_labour.py 000000000000' in stopped, stopped[:120])
    open(os.path.join(td, 'land_work_window.tsv'), 'w', encoding='utf-8', newline='\n').write(''.join(l for l in w.splitlines(True) if not l.startswith('# made_by')))
    try:
        lp.finish(M, 'sc', td, {}, {}, lambda x, y: 7.0, log=lambda *_: None)
        stopped = ''
    except SystemExit as e:
        stopped = str(e)
    check('and so does one with no made_by line (older code)', 'no made_by line' in stopped, stopped[:120])
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
