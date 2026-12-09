"""R-134: our own buildings by cause (tools/world/land_growth_own.py). python -I tools/world/tests/test_land_growth_own.py"""
import json
import math
import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import land_growth_own as lo  # noqa: E402

TAB = '\t'
SEEDS = [dict(id='village_A', kind='village', x=0.0, y=0.0, alive=True, culture='vlandia'),
         dict(id='town_T', kind='town', x=5000.0, y=0.0, alive=True, culture='vlandia'),
         dict(id='castle_C', kind='castle', x=3000.0, y=3000.0, alive=True, culture='empire'),
         dict(id='castle_D', kind='castle', x=3200.0, y=3000.0, alive=True, culture='battania'),
         dict(id='village_dead', kind='village', x=900.0, y=1000.0, alive=False, culture='vlandia')]


def ham(i, x, y, hh, culture='vlandia', owner='village_A', spread=40.0):
    return dict(id=f'lp_hamlet_{i}', x=x, y=y, households=hh, culture=culture, owner=owner, spread=spread)


class Worship(unittest.TestCase):
    def test_sizes_and_parishes(self):
        hs = [ham(0, 1000, 0, 8), ham(1, 1000, 1000, 9), ham(2, 2000, 0, 16), ham(3, 2500, 0, 20), ham(4, 9000, 0, 15),
              ham(5, 4000, 4000, 30, culture='battania'), ham(6, 500, 500, 12, culture='nord')]
        got = {h['id']: (what, x, y) for h, what, x, y in lo.worship(hs, SEEDS)}
        self.assertNotIn('lp_hamlet_0', got)                                    # 8 households: none
        self.assertEqual(got['lp_hamlet_1'][0], 'chapel')
        self.assertEqual(got['lp_hamlet_3'][0], 'church')                       # the largest of the parish
        self.assertEqual(got['lp_hamlet_2'][0], 'chapel')                       # 500 m from that church: a chapel
        self.assertEqual(got['lp_hamlet_4'][0], 'church')                       # its own parish
        self.assertEqual(got['lp_hamlet_5'][0], 'chapel')                       # Battania has no church: its holy well, however large
        self.assertNotIn('lp_hamlet_6', got)                                    # a Nord hamlet under 15: no chapel of its own

    def test_stands_at_the_edge_towards_the_mother_village(self):
        (h, what, x, y), = lo.worship([ham(1, 1000, 0, 9, spread=60.0)], SEEDS)
        self.assertAlmostEqual(x, 1000 - (60.0 + lo.EDGE))
        self.assertAlmostEqual(y, 0.0)
        (h, what, x, y), = lo.worship([ham(1, 1000, 0, 15, spread=60.0)], SEEDS)
        self.assertAlmostEqual(x, 1000 - (60.0 + lo.EDGE + 10.0))               # a church stands a little farther out
        # no owner named, or a dead one: towards the nearest living settlement
        (h, what, x, y), = lo.worship([ham(1, 4000, 0, 9, owner='', spread=0.0)], SEEDS)
        self.assertGreater(x, 4000)

    def test_order_does_not_matter(self):
        hs = [ham(2, 2000, 0, 16), ham(3, 2500, 0, 16)]
        a = [(h['id'], w) for h, w, _, _ in lo.worship(hs, SEEDS)]
        b = [(h['id'], w) for h, w, _, _ in lo.worship(hs[::-1], SEEDS)]
        self.assertEqual(a, b)
        self.assertEqual(dict(a), {'lp_hamlet_2': 'church', 'lp_hamlet_3': 'chapel'})   # a tie: the lower id


class Clamps(unittest.TestCase):
    def test_one_a_village_at_its_first_wood(self):
        rows = [dict(id='5_38_wood', kind='wood', village='v1', x='10', y='20'), dict(id='5_38_wood', kind='wood', village='v1', x='10', y='20'),
                dict(id='3_10_wood', kind='wood', village='v1', x='30', y='40'), dict(id='1_1_wood', kind='wood', village='v2', x='5', y='6'),
                dict(id='0_0_field', kind='field', village='v3', x='1', y='1'), dict(id='9_9_wood', kind='wood', village='', x='1', y='1')]
        self.assertEqual(lo.clamps(rows), [('3_10_wood', 'v1', 30.0, 40.0), ('1_1_wood', 'v2', 5.0, 6.0)])


class Towers(unittest.TestCase):
    def test_high_ground_only_and_one_a_hill(self):
        hill = (3900.0, 3000.0)

        def ground(x, y):
            return 50.0 + 80.0 * math.exp(-((x - hill[0]) ** 2 + (y - hill[1]) ** 2) / (2 * 200.0 ** 2))
        got = lo.towers(SEEDS, ground, 10000.0)
        self.assertEqual([t[0]['id'] for t in got], ['castle_D'])               # both castles see the one hill: the nearer holds it
        _, x, y, rise = got[0]
        self.assertLess(math.hypot(x - hill[0], y - hill[1]), 110.0)
        self.assertGreater(rise, lo.TOWER_RISE)
        self.assertEqual(lo.towers(SEEDS, lambda x, y: 50.0, 10000.0), [])      # a plain: no tower
        self.assertEqual(lo.towers(SEEDS, ground, 3100.0), [])                  # the rings off the window: none

    def test_by_the_road_it_watches(self):
        hill = (3900.0, 3000.0)                                                  # the hill top, 400 m off the road at y=2600

        def ground(x, y):
            return 50.0 + 80.0 * math.exp(-((x - hill[0]) ** 2 + (y - hill[1]) ** 2) / (2 * 300.0 ** 2))
        road = [([(2000.0, 2600.0), (6000.0, 2600.0)], 4.0)]
        got = lo.towers(SEEDS, ground, 10000.0, roads=road)
        self.assertEqual(len(got), 1)
        _, x, y, rise = got[0]
        d = lo.road_distance(x, y, road)[0]
        self.assertGreaterEqual(d, lo.TOWER_CLEAR)                               # off the carriageway
        self.assertLessEqual(d, lo.TOWER_ROAD)                                   # but by it
        self.assertGreater(y, 2600.0)                                            # on the hill's side of the road
        self.assertEqual(lo.towers(SEEDS, ground, 10000.0, roads=[([(0.0, 9000.0), (9000.0, 9000.0)], 4.0)]), [])  # no road in the rings: none
        self.assertEqual(lo.gate_faults({'ob_tower_castle_D': (x, y)}, road, {}), [])
        bad = lo.gate_faults({'ob_tower_castle_D': hill}, road, {})
        self.assertEqual(len(bad), 1)
        self.assertIn('400 m', bad[0])
        # a lurk by the road under the best spot: the tower keeps its yard's bank off the lurk's props (vc13 lp_lurk_25)
        moved = lo.towers(SEEDS, ground, 10000.0, roads=road, keep_off=[(x, y - 20.0)])
        self.assertEqual(len(moved), 1)
        self.assertGreaterEqual(math.hypot(moved[0][1] - x, moved[0][2] - (y - 20.0)), lo.TOWER_KEEP)
        self.assertLessEqual(lo.road_distance(moved[0][1], moved[0][2], road)[0], lo.TOWER_ROAD)


class Abbeys(unittest.TestCase):
    ROAD = [([(0.0, 1000.0), (2000.0, 1000.0)], 4.0)]

    def test_footpath_joins_the_road_and_the_gate_holds_it(self):
        stood = {'ob_abbey_town_T': (800.0, 600.0), 'ob_tower_x': (800.0, 1030.0)}
        paths = lo.abbey_paths(stood, self.ROAD, lambda x, y: 0.1 * y, log=lambda *_: None)   # 10% climb: the straight way
        self.assertEqual(sorted(paths), ['ob_abbey_town_T'])
        p = paths['ob_abbey_town_T']
        self.assertAlmostEqual(math.hypot(p[0][0] - 800.0, p[0][1] - 600.0), 24.0)        # from its yard's edge
        self.assertLess(lo.road_distance(p[-1][0], p[-1][1], self.ROAD)[0], 0.01)         # to the road
        segs, rows = lo.path_rows(paths, 5.0)
        self.assertEqual([s['id'] for s in segs], [f'lg_{lo.PATH_ID}'])
        self.assertIn('footpath', segs[0]['flags'])
        self.assertEqual(rows[0].split(TAB)[:4], [f'lg_{lo.PATH_ID}', 'footpath', '', ''])
        self.assertEqual(lo.gate_faults(stood, self.ROAD, {s['own']: s['pts'] for s in segs}), [])

    def test_the_footpath_is_painted(self):
        # relay 12-01: a track the player cannot see is no track. The painter (native_ground.build_ground, --road-paint-tiers)
        # draws every way in road_segments by way_kind; the abbey's footpath must be among them, as a footpath.
        import native_ground
        stood = {'ob_abbey_town_T': (800.0, 600.0)}
        segs, _ = lo.path_rows(lo.abbey_paths(stood, self.ROAD, lambda x, y: 0.1 * y, log=lambda *_: None), 5.0)
        other = [dict(id='g1', tier=2, flags=[], pts=[(0.0, 1000.0), (2000.0, 1000.0)])]
        ways = other + segs                                                 # as build_native_scene appends them
        self.assertEqual(lo.paint_faults(segs, ways), [])
        self.assertEqual([native_ground.way_kind(s) for s in ways], ['road', 'footpath'])
        self.assertEqual(len(native_ground.WAYS['footpath']), 7)            # the footpath has its own paint (width, weight..)
        self.assertIn('not among the painted ways', lo.paint_faults(segs, other)[0])
        bad = [dict(segs[0], flags=['land_growth', 'lane'])]
        self.assertIn('would paint as track', lo.paint_faults(bad, bad)[0])

    def test_no_path_fails_the_gate(self):
        stood = {'ob_abbey_town_T': (800.0, 600.0)}
        paths = lo.abbey_paths(stood, self.ROAD, lambda x, y: 2.0 * y, log=lambda *_: None)   # a cliff, no heights to route on
        self.assertEqual(paths, {})
        self.assertIn('no footpath', lo.gate_faults(stood, self.ROAD, paths)[0])
        self.assertIn('ends 50.0 m', lo.gate_faults(stood, self.ROAD, {'ob_abbey_town_T': [(800.0, 600.0), (800.0, 950.0)]})[0])

    def test_routes_round_a_steep_straight_way(self):
        import numpy as np
        sp = 5.0
        n = 300
        H = np.zeros((n, n), np.float32)
        H[100:180, 130:170] = 40.0                                               # a block between the abbey and the road
        ground = lambda x, y: float(H[min(n - 1, int(round(y / sp))), min(n - 1, int(round(x / sp)))])
        road = [([(0.0, 1000.0), (1490.0, 1000.0)], 4.0)]
        stood = {'ob_abbey_town_T': (750.0, 400.0)}
        paths = lo.abbey_paths(stood, road, ground, H=H, sp=sp, log=lambda *_: None)
        p = paths['ob_abbey_town_T']
        self.assertLess(lo.road_distance(p[-1][0], p[-1][1], road)[0], sp)
        self.assertEqual(lo.gate_faults(stood, road, paths), [])
        self.assertFalse(any(ground(*q) > 0 for q in p))                        # round the block, not over it


class Tolls(unittest.TestCase):
    def test_one_a_town_at_its_longest_bridge_on_the_town_side(self):
        br = [dict(a=(4000.0, 0.0), b=(4100.0, 0.0), tier='2'), dict(a=(4500.0, 100.0), b=(4520.0, 100.0), tier=1),
              dict(a=(4600.0, 0.0), b=(4900.0, 0.0), tier='3'), dict(a=(100.0, 0.0), b=(200.0, 0.0), tier='1')]
        got = lo.tolls(br, SEEDS)
        self.assertEqual(len(got), 1)                                            # the track's bridge and the far one take none
        k, t, x, y, head = got[0]
        self.assertEqual((k, t['id']), (0, 'town_T'))
        self.assertAlmostEqual(x, 4100.0 + lo.TOLL_BACK)                         # beyond the end nearer the town
        self.assertAlmostEqual(y, -lo.TOLL_SIDE)                                 # to the right of the way off the bridge (east: south)
        self.assertAlmostEqual(head, -90.0)


class Sites(unittest.TestCase):
    def test_sites_from_a_run(self):
        with tempfile.TemporaryDirectory() as d:
            feats = [dict(kind='cottage', x=1000.0 + 10 * k, y=0.0, hamlet='hamlet_0') for k in range(9)]
            with open(os.path.join(d, 'land_growth.json'), 'w') as fh:
                json.dump(dict(seeds=SEEDS, features=feats), fh)
            with open(os.path.join(d, 'land_places_window.tsv'), 'w', encoding='utf-8') as fh:
                fh.write('# run_year=300\n# id\tkind\tx\ty\thouseholds\tculture\towner\n')
                fh.write('lp_hamlet_0\thamlet\t1040.0\t0.0\t9\tvlandia\tvillage_A\n')
            with open(os.path.join(d, 'land_work_window.tsv'), 'w', encoding='utf-8') as fh:
                fh.write('# id\tkind\tcrop\tx\ty\tradius\tvillage\n1_1_wood\twood\t\t600.0\t700.0\t50\tvillage_A\n')
            ss = lo.sites(d, 100.0, 200.0, ground=lambda x, y: 0.0, size=10000.0, bridges=[dict(a=(4000.0, 0.0), b=(4100.0, 0.0), tier='2')])
            by = {s['id']: s for s in ss}
            # round 2 on level ground with no roads: the town's abbey and the far village's motte as well
            self.assertEqual(sorted(by), ['ob_abbey_town_T', 'ob_chapel_hamlet_0', 'ob_clamp_1_1_wood', 'ob_motte_village_A', 'ob_toll_0'])
            ss = [s for s in ss if s['id'] in ('ob_chapel_hamlet_0', 'ob_clamp_1_1_wood', 'ob_toll_0')]
            c = by['ob_chapel_hamlet_0']
            self.assertEqual((c['kind'], c['template'], c['culture'], c['heading']), ('hermitage', 'chapel_of_ease', 'vlandia', 0.0))
            self.assertAlmostEqual(c['x'], 100.0 + 1040.0 - (40.0 + lo.EDGE))    # map metres: the window's corner added
            self.assertEqual(len(c['line'].split(TAB)), 11)                      # wilderness_sites' columns
            self.assertIn('9 households', c['cause'])
            p = os.path.join(d, 'own.tsv')
            lo.write_causes(p, ss, {'ob_toll_0': (4114.0, -7.0)}, 100.0, 200.0)
            with open(p, encoding='utf-8') as fh:
                rows = [l.split(TAB) for l in fh.read().splitlines() if not l.startswith('#')]
            self.assertEqual([r[6] for r in rows], ['0', '0', '1'])
            self.assertEqual(rows[0][4], f'{1040.0 - (40.0 + lo.EDGE):.1f}')     # window metres

    def test_every_template_has_a_placement_row_and_an_asset(self):
        with open(os.path.join(HERE, '..', '..', 'assets', 'models', 'placement.tsv'), encoding='utf-8') as fh:
            rows = [l.split(TAB) for l in fh.read().splitlines()[1:]]
        have = {(r[0], r[1], r[2]): r[4] for r in rows if len(r) > 4 and r[3] == '1'}
        assets = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
        want = [(k, c, t) for k, by, _ in (lo.CHAPEL, lo.CHURCH) for c, t in by.items()] + [('tower', c, t) for c, t in lo.TOWER.items()]
        for key in want:
            self.assertIn(key, have, key)
            if not have[key].startswith('native:'):
                self.assertTrue(os.path.exists(os.path.join(assets, have[key] + '.json')), have[key])
        self.assertIn(('working_site', '*', 'logging'), have)
        self.assertIn(('toll', '*', '*'), have)


class Round2(unittest.TestCase):
    """Abbeys, baths, beacons, mottes, road watches, olive presses (more_sites)."""

    def test_abbey_quiet_level_and_apart(self):
        seeds = [dict(id='town_A', kind='town', x=5000.0, y=5000.0, culture='vlandia'),
                 dict(id='town_B', kind='town', x=5600.0, y=5000.0, culture='vlandia'),
                 dict(id='town_S', kind='town', x=8000.0, y=8000.0, culture='sturgia')]

        def ground(x, y):                                   # level only west of x = 3600
            return 0.0 if x < 3600.0 else 0.05 * x
        road = lo.Near([(3400.0 + k * 1.0, 5000.0) for k in range(0, 200, 20)])
        out = lo.abbeys(seeds, ground, 20000.0, lambda x, y: road.nearest(x, y, 400.0)[0])
        self.assertEqual([t['id'] for t, _x, _y in out][:1], ['town_A'])      # no Sturgian abbey
        self.assertNotIn('town_S', [t['id'] for t, _x, _y in out])
        for _t, x, y in out:
            self.assertLess(x, 3600.0)                                       # on the level ground only
            self.assertGreaterEqual(road.nearest(x, y, 400.0)[0], lo.ABBEY_ROAD)
        if len(out) == 2:
            self.assertGreaterEqual(math.hypot(out[0][1] - out[1][1], out[0][2] - out[1][2]), lo.ABBEY_APART)

    def test_abbey_not_in_the_sea(self):
        # the sea (x < 3600, level at 0) is the levellest ground; with the sea level given, the abbey takes the dry slope
        seeds = [dict(id='town_A', kind='town', x=5000.0, y=5000.0, culture='vlandia')]

        def ground(x, y):
            return 0.0 if x < 3600.0 else 0.01 * (x - 3600.0) + 3.0
        out = lo.abbeys(seeds, ground, 20000.0, lambda x, y: 1e9, sea=0.2)
        self.assertEqual(len(out), 1)
        self.assertGreater(out[0][1], 3600.0 + lo.ABBEY_DRY_R)
        self.assertEqual(lo.abbeys(seeds, ground, 20000.0, lambda x, y: 1e9)[0][1] < 3600.0, True)   # (without it: the sea)

    def test_bath_behind_the_mansio(self):
        sites = [dict(id='lp_inn_1', kind='inn', culture='empire', x=1100.0, y=2200.0, heading=90.0),
                 dict(id='lp_inn_2', kind='inn', culture='vlandia', x=0.0, y=0.0, heading=0.0)]
        out = lo.baths(sites, 100.0, 200.0)
        self.assertEqual(len(out), 1)
        self.assertAlmostEqual(out[0][1], 1000.0, places=6)
        self.assertAlmostEqual(out[0][2], 2000.0 + lo.BATH_BACK, places=6)

    def test_beacon_on_the_rise_between(self):
        seeds = [dict(id='castle_C', kind='castle', x=1000.0, y=1000.0, culture='battania'),
                 dict(id='town_T', kind='town', x=5000.0, y=1000.0, culture='battania')]

        def ground(x, y):
            return 30.0 * math.exp(-((x - 3000.0) / 300.0) ** 2)
        out = lo.beacons(seeds, ground, 10000.0)
        self.assertEqual(len(out), 1)
        self.assertAlmostEqual(out[0][2], 3000.0, delta=60.0)
        self.assertEqual(lo.beacons(seeds, ground, 10000.0, taken=[(3000.0, 1000.0)]), [])

    def test_motte_far_from_castles_on_high_ground(self):
        seeds = [dict(id='castle_C', kind='castle', x=0.0, y=0.0), dict(id='village_N', kind='village', x=500.0, y=500.0, culture='vlandia'),
                 dict(id='village_F', kind='village', x=6000.0, y=6000.0, culture='vlandia'),
                 dict(id='village_E', kind='village', x=9000.0, y=9000.0, culture='empire')]
        out = lo.mottes(seeds, lambda x, y: x, 20000.0)
        self.assertEqual([v['id'] for v, _x, _y in out], ['village_F'])
        self.assertAlmostEqual(out[0][1], 6900.0, places=6)               # the highest ground: due east, 900 m out

    def test_watch_where_lurks_gather(self):
        road = lo.Near([(float(x), 0.0) for x in range(0, 10001, 20)])
        lurk_xy = [(1000.0 + 30 * k, 200.0) for k in range(7)] + [(8000.0, 300.0)]
        out = lo.watches(lurk_xy, road)
        self.assertEqual(len(out), 1)
        x, y, head, n = out[0]
        self.assertEqual(n, 7)
        self.assertAlmostEqual(y, lo.WATCH_OFF, places=6)                  # off the road, on the lurks' side
        self.assertAlmostEqual(head, 90.0, places=6)
        self.assertEqual(lo.watches(lurk_xy, road, towers=[(1100.0, 0.0)]), [])

    def test_press_for_an_olive_village(self):
        seeds = [dict(id='village_O', x=0.0, y=0.0), dict(id='village_P', x=500.0, y=0.0)]
        rows = [dict(kind='olive', village='village_O', x=str(100.0 + k), y='0') for k in range(lo.PRESS_MIN)]
        rows += [dict(kind='olive', village='village_P', x='600', y='0')]
        out = lo.presses(rows, seeds)
        self.assertEqual([(v, x) for v, x, _y, _n in out], [('village_O', 100.0)])

    def test_clear_of_settlements(self):
        disc = [(1000.0, 1000.0, 200.0)]
        near = lo._site('ob_press_village_X', 'working_site', '*', 'village_X', 1250.0, 1000.0, 0.0, 8, 'olive_press', 'c', 100.0, 0.0)
        deep = lo._site('ob_chapel_hamlet_1', 'hermitage', 'vlandia', 'v', 1010.0, 1000.0, 0.0, 12, 'chapel_of_ease', 'c', 100.0, 0.0)
        far = lo._site('ob_clamp_1', 'working_site', '*', 'v', 3000.0, 1000.0, 0.0, 10, 'logging', 'c', 100.0, 0.0)
        kept, dropped = lo.clear_of([near, deep, far], disc, 100.0, 0.0)
        self.assertEqual([s['id'] for s in kept], ['ob_press_village_X', 'ob_clamp_1'])
        self.assertEqual([s['id'] for s, _w in dropped], ['ob_chapel_hamlet_1'])         # 200+ m out: no longer at its hamlet
        p = kept[0]
        self.assertGreaterEqual(math.hypot(p['x'] - 100.0 - 1000.0, p['y'] - 1000.0), 200.0 + 8 + lo.CLEAR_MARGIN)
        self.assertAlmostEqual(p['y'], 1000.0, places=6)                                 # straight out from the disc
        self.assertEqual(p['line'].split(TAB)[4], f'{p["x"]:.1f}')
        self.assertIs(kept[1], far)

    def test_round2_templates_resolve(self):
        with open(os.path.join(HERE, '..', '..', 'assets', 'models', 'placement.tsv'), encoding='utf-8') as fh:
            rows = [l.split(TAB) for l in fh.read().splitlines()[1:]]
        have = {(r[0], r[1], r[2]) for r in rows if len(r) > 4}
        for key in [('hermitage', 'vlandia', 'abbey'), ('hermitage', 'empire', 'abbey'), ('landmark', 'empire', 'bath_house'),
                    ('tower', '*', 'road_watch'), ('fort', 'vlandia', 'motte_and_bailey'), ('working_site', '*', 'olive_press'),
                    ('beacon', '*', '*')]:
            self.assertIn(key, have, key)
        self.assertTrue(any(r[:3] == ['hermitage', 'battania', 'holy_well'] and r[4] == 'cwe_clochan_battania' for r in rows))


if __name__ == '__main__':
    unittest.main()
