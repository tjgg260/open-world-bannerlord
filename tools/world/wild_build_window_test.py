"""Offline tests for the wilderness buildings on a window build (LAND_GROWTH_SIM.md 10, part A; 2026-11-22): the window's sites and no
others, each on ground it can stand on, written in the frame the game reads; a whole map's plan and files are what they were.
    python -I tools/world/wild_build_window_test.py"""
import json
import math
import os
import sys
import tempfile
import types

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import wild_build as wb  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


CX0, CY0, SIZE, SEA = 11396.0, 16280.0, 2000.0, 10.0
SITES = [   # id, kind, culture, x, y (scene of the window), template
    ('s_inn', 'inn', 'vlandia', 400.0, 400.0, 'coaching_inn'),
    ('s_road', 'inn', 'empire', 1000.0, 1000.0, 'mansio'),            # its footprint lies over the road at x 1000
    ('s_water', 'relay_post', 'vlandia', 1500.0, 500.0, 'alehouse'),  # in a pond
    ('s_steep', 'tower', 'empire', 300.0, 1500.0, 'burgus_tower'),    # a slope all round
    ('s_rim', 'inn', 'vlandia', 60.0, 900.0, 'coaching_inn'),         # at the window's edge
    ('s_out', 'inn', 'vlandia', -5000.0, 900.0, 'coaching_inn'),      # another part of the map
    ('s_camp', 'campground', 'vlandia', 700.0, 1500.0, 'campground'),
    ('s_stone', 'landmark', 'battania', 1600.0, 1700.0, 'standing_stone'),
]
ROAD = [(np.array([[1000.0, 0.0], [1000.0, 2000.0]]), 3.0)]


def ground(x, y):
    return 30.0 + (max(0.0, 400.0 - x) * 0.2 if y > 1200 else 0.0)


def water(x, y):
    return 40.0 if math.hypot(x - 1500, y - 500) < 30 else float('nan')


def write(path, rows):
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# id\tkind\tculture\towner\tx\ty\tz\theading_deg\tradius\tflags\ttemplate\n')
        for i, k, c, x, y, t in rows:
            fh.write(f'{i}\t{k}\t{c}\ttown_X\t{x + CX0:.1f}\t{y + CY0:.1f}\t99.00\t0.0\t12\tflag_a\t{t}\n')


ASSETS = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
PLACE = os.path.join(HERE, '..', 'assets', 'models', 'placement.tsv')
with tempfile.TemporaryDirectory() as td:
    src = os.path.join(td, 'src.tsv')
    write(src, SITES)
    win = dict(size=SIZE, sea=SEA, roads=ROAD)
    said = []
    p = wb.plan(src, ASSETS, [], CX0, CY0, placement_path=PLACE, water=water, ground=ground, window=win, log=said.append)
    ids = [s['id'] for s in p['sites']]
    check('only the sites inside the window, off its rim, and not the one whose tower could not stand', ids == ['s_inn', 's_road', 's_water', 's_camp', 's_stone']
          and p['left'] == {'s_steep'}, str(ids))
    check('the buildings stand: inn, road inn, post and stone; the tower on the slope does not', set(p['moved']) == {'s_inn', 's_road', 's_water', 's_stone'},
          str(sorted(p['moved'])) + ' ' + said[-1][:200])
    check('a good site is not moved', np.allclose(p['moved']['s_inn'], (400.0, 400.0)))
    # D068: per kind, the sites with a building to stand and the ones built; the builder's gate names a kind with none built
    kind_ = {s['id']: s['kind'] for s in wb._read_sites(src)}
    kk = p['kinds']
    steep_k = kind_['s_steep']
    others_k = {kind_[i] for i in p['moved']}
    import land_growth_build as lgb_g
    empty = lgb_g.gate([(k, True, kk['built'].get(k, 0)) for k in sorted(kk['asked'])], log=lambda *_: None)
    check('D068: kinds asked and built; a kind whose only site could not stand is the gate\'s empty one',
          kk['asked'].get(steep_k, 0) >= 1 and all(kk['built'].get(k, 0) >= 1 for k in others_k)
          and (empty == [steep_k]) == (steep_k not in others_k), f'{kk} empty {empty}')
    faults = {i: wb.site_fault(*p['moved'][i], math.radians(-90.0), wb._asset_rect(ASSETS, a), ground, water, SEA,
                               [(r, h, r.min(0), r.max(0)) for r, h in ROAD], []) for i, a in (('s_road', 'cwe_inn_empire'), ('s_water', 'cwe_alehouse_vlandia'))}
    check('the road inn and the pond post were moved to dry ground off the road', p['moved']['s_road'] != (1000.0, 1000.0) and
          p['moved']['s_water'] != (1500.0, 500.0) and all(v is None for v in faults.values()), str(faults))
    over = wb.site_fault(1000.0, 1000.0, math.radians(-90.0), wb._asset_rect(ASSETS, 'cwe_inn_empire'), ground, water, SEA,
                         [(r, h, r.min(0), r.max(0)) for r, h in ROAD], [])
    check('a yard over the road is a fault though the hall stands beside it', over == 'on a road', str(over))
    check('moved no further than the search', all(math.hypot(p['moved'][i][0] - x, p['moved'][i][1] - y) <= wb.SITE_SEARCH + 1e-6
                                                  for i, _, _, x, y, _ in SITES if i in p['moved']))
    check('every footprint with a navmesh hole goes to the cut (the standing stone has none)', len(p['polys']) == 3 and len(p['obstacles']) == 3)
    # the files as the game reads them
    wb.write_custom(td, 'sc', p['custom'], CX0, CY0)
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(td, 'custom_assets_sc.tsv'), encoding='utf-8')]
    xy = np.array([[float(r[1]), float(r[2])] for r in rows])
    check('custom_assets in scene metres', len(rows) >= 4 and (xy > 0).all() and (xy < SIZE).all(), f'{len(rows)} rows')
    inn = next(r for r in rows if r[0] == 'cwe_inn_vlandia')
    check('the inn stands where the plan put it', abs(float(inn[1]) - 400) < 0.02 and abs(float(inn[2]) - 400) < 0.02, str(inn))
    out = os.path.join(td, 'wilderness_sites_sc.tsv')
    wb.write_window_sites(out, p['sites'], CX0, CY0, ground, p['moved'])
    game = [l.rstrip('\n').split('\t') for l in open(out, encoding='utf-8') if not l.startswith('#')]
    check('the game reads scene metres, this window only, on its own ground', len(game) == 5 and all(0 < float(g[4]) < SIZE and 0 < float(g[5]) < SIZE for g in game)
          and abs(float(game[0][6]) - ground(400, 400)) < 0.01 and game[0][9] == 'flag_a' and game[0][10] == 'coaching_inn', str(game[0]))
    check('a moved site is written where it stands', all(abs(float(g[4]) - p['moved'][g[0]][0]) < 0.06 for g in game if g[0] in p['moved']))
    back = wb._read_sites(out)
    check('the builder reads it back in map metres (a second build finds the same sites)', [b['id'] for b in back] == ids and
          all(abs(b['x'] - CX0 - p['moved'].get(b['id'], (next(s for s in SITES if s[0] == b['id'])[3:5]))[0]) < 0.06 for b in back))
    p2 = wb.plan(out, ASSETS, [], CX0, CY0, placement_path=PLACE, water=water, ground=ground, window=win, log=lambda *_: None)
    check('planned again from the written file: the same buildings in the same places', {k: tuple(np.round(v, 0)) for k, v in p2['moved'].items()} ==
          {k: tuple(np.round(v, 0)) for k, v in p['moved'].items()})
    # two buildings on one spot: the second steps aside or is left out
    pile = os.path.join(td, 'pile.tsv')
    write(pile, [('a1', 'inn', 'vlandia', 600.0, 600.0, 'coaching_inn'), ('a2', 'relay_post', 'vlandia', 606.0, 604.0, 'alehouse')])
    p3 = wb.plan(pile, ASSETS, [], CX0, CY0, placement_path=PLACE, water=water, ground=ground, window=win, log=lambda *_: None)
    if len(p3['moved']) == 2:
        (ax, ay), (bx, by) = p3['moved']['a1'], p3['moved']['a2']
        apart = math.hypot(ax - bx, ay - by)
    else:
        apart = 1e9
    check('two sites on one spot do not stand in each other', apart > 14.0, f'{len(p3["moved"])} placed, {apart:.0f} m apart')
    # another place in the way (a farm piece, a hero spot)
    p4 = wb.plan(src, ASSETS, [], CX0, CY0, placement_path=PLACE, water=water, ground=ground, log=lambda *_: None,
                 window=dict(win, avoid=[(400.0, 400.0, 30.0)]))
    check('a place in the way moves the inn clear of it', math.hypot(p4['moved']['s_inn'][0] - 400, p4['moved']['s_inn'][1] - 400) > 30.0)
    # R-134: our own site (ob_) is fitted clear of a settlement's disc + three navmesh quads; a run's site is not (as before)
    town = types.SimpleNamespace(world=(500.0 + CX0, 1000.0 + CY0), radius=100.0)
    near = os.path.join(td, 'near.tsv')
    write(near, [('ob_watch_0', 'tower', '*', 500.0, 1200.0, 'road_watch'), ('lp_near', 'tower', 'empire', 1500.0, 1000.0, 'burgus_tower')])
    p5 = wb.plan(near, ASSETS, [town], CX0, CY0, placement_path=PLACE, water=water, ground=lambda x, y: 30.0, window=win,
                 log=lambda *_: None)
    st = p5['moved'].get('ob_watch_0')
    check('our site is fitted clear of a settlement instead of refused', st is not None and
          math.hypot(st[0] - 500.0, st[1] - 1000.0) >= 100.0 + 3 * 32.0, f'{st} why {p5["why"].get("ob_watch_0")}')
    write(near, [('lp_watch_0', 'tower', '*', 500.0, 1200.0, 'road_watch')])
    p6 = wb.plan(near, ASSETS, [town], CX0, CY0, placement_path=PLACE, water=water, ground=lambda x, y: 30.0, window=win,
                 log=lambda *_: None)
    check('(the same spot for a run site is refused as near a settlement, as before)', 'near a settlement' in p6['why'].get('lp_watch_0', ''),
          str(p6['why'].get('lp_watch_0')))
    write(near, [('ob_watch_a', 'tower', '*', 1500.0, 1500.0, 'road_watch'), ('ob_watch_b', 'tower', '*', 1600.0, 1500.0, 'road_watch')])
    p7 = wb.plan(near, ASSETS, [], CX0, CY0, placement_path=PLACE, water=water, ground=lambda x, y: 30.0, window=win,
                 log=lambda *_: None)
    check('our second site beside another is fitted to where the navmesh quads do not meet', len(p7['obstacles']) == 2,
          f"{len(p7['obstacles'])} stand; {p7['why']}")
    check('a site left out of the window says so', 's_out' in p['why'] and 'outside the window' in p['why']['s_out'], str(p['why'].get('s_out')))
    # a whole map: exactly as before
    whole = wb.plan(src, ASSETS, [], 0.0, 0.0, placement_path=PLACE, water=lambda x, y: float('nan'), ground=lambda x, y: 30.0, log=lambda *_: None)
    check('a whole-map plan takes every site unmoved', len(whole['obstacles']) >= 6 and whole['moved'] == {} and whole['polys'] == [])
    wb.write_custom(td, 'whole', whole['custom'])
    w = [l.split('\t') for l in open(os.path.join(td, 'custom_assets_whole.tsv'), encoding='utf-8')]
    inn_w = next(r for r in w if r[0] == 'cwe_inn_vlandia')
    check('its file is in map metres', abs(float(inn_w[1]) - (400 + CX0)) < 0.02)
    # land_growth_build.flora_footprints takes the footprints with it
    import land_growth_build as lgb
    path = lgb.flora_footprints(td, 'sc', '', None, (), CX0, CY0, log=lambda *_: None, wild=p['polys'])
    ff = [l.rstrip('\n').split('\t') for l in open(path, encoding='utf-8')]
    check('the trees are kept off the buildings', len(ff) == 3 and all(len(r) == 6 and float(r[3]) > 0 for r in ff)
          and abs(float(next(r for r in ff if r[0] == 's_inn')[1]) - (400 + CX0)) < 8.0, str(ff[0]))
# --wild-ring-level (vc12 gate 11-30): a toll whose barrier spot is on a bank is refused there and moved onto level ground
bank = lambda x, y: 60.0 if x < 104.0 else 60.0 - 3.0 * (x - 104.0)   # noqa: E731  a bank 4 m east of the toll at (100, 100)
ring = wb.ring_spots('toll', 0.0, 5.0)
check('ring_spots: a toll\'s barrier 4 m out along its heading, its fire next; none for an inn',
      len(ring) == 2 and abs(ring[0][0] - 4.0) < 1e-6 and abs(ring[0][1]) < 1e-6 and wb.ring_spots('inn', 0.0, 28.0) == ())
rect_ = (-1.0, -1.0, 1.0, 1.0)
check('site_fault: its barrier over the bank is refused', wb.site_fault(100.0, 100.0, 0.0, rect_, bank, None, None, [], [], ring=ring)
      == 'its props on a slope')
check('site_fault: without the ring (switch off) it stands as before', wb.site_fault(100.0, 100.0, 0.0, rect_, bank, None, None, [], []) is None)
fx_, fy_, why_ = wb.fit_site(100.0, 100.0, 0.0, rect_, bank, None, None, [], [], ring=ring)
check('fit_site: moved back from the bank onto level ground', why_ is None and fx_ + 4.0 + wb.RING_R < 104.0, f'{fx_:.1f} {fy_:.1f} {why_}')
# R-134 vc13 gate 11-30: a site with no heading faces its road (FACE_ROAD), or takes a turn of its own; never all at one yaw
road_ = [(np.array([[0.0, 0.0], [200.0, 0.0]]), 3.0, np.array([0.0, 0.0]), np.array([200.0, 0.0]))]
h_ = wb.face_heading('ob_x', 100.0, 40.0, road_)
check('face_heading: from the road to the site (the road 40 m south: 90 deg)', abs(h_ - 90.0) < 1e-6, f'{h_:.2f}')
check('faces_road: an abbey, a clamp, a landmark turn; a chapel, a church, a headed site or a native one keep theirs',
      [wb.faces_road(s, h) for s, h in (('ob_abbey_town_T', 0.0), ('ob_clamp_1_1_wood', 0.0), ('lp_inn_4', 0.0), ('ob_chapel_hamlet_3', 0.0),
                                        ('ob_church_hamlet_9', 0.0), ('ob_tower_castle_C', 35.0), ('hermit_2', 0.0))]
      == [True, True, True, False, False, False, False])
far_ = [wb.face_heading(f'ob_far_{i}', 100.0, 400.0, road_) for i in range(8)]
check('face_heading: no road near: a turn of its own per id, the same every build, never 0',
      len({round(v) for v in far_}) >= 6 and all(v != 0.0 for v in far_) and far_ == [wb.face_heading(f'ob_far_{i}', 100.0, 400.0, road_) for i in range(8)], str(far_))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
