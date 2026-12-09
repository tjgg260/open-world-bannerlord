"""Offline tests for R-145 livestock (tools/world/livestock.py, --livestock; livestock_timetable.py, the port of LivestockRules.cs).
Run: python -I tools/world/tests/test_livestock.py"""
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import livestock as ls  # noqa: E402
import livestock_timetable as tt  # noqa: E402

CASES = os.path.normpath(os.path.join(HERE, '..', '..', 'tests', 'CalradiaWorldEngine.Tests', 'Fixtures', 'livestock_timetable.tsv'))
LU = ls.LU
SP = 2.0


def box(x, y, hw, hh):
    return np.array([(x - hw, y - hh), (x + hw, y - hh), (x + hw, y + hh), (x - hw, y + hh)], float)


def foot(prefab, x, y, yaw):
    size = {'european_village_house_a': (5, 4), 'hut_b': (2.5, 2.5), 'hut_c': (3, 3), 'cwe_pb_cattle_shed': (7, 4), 'cwe_pb_hen_run': (3, 3)}
    hw, hh = size.get(prefab.split('@')[0], (1, 1))
    return box(x, y, hw, hh)


def world(wood=True, water=True, pasture=True, road_x=None):
    """A 400 x 400 m window (the farm's house at (120, 110)): arable; wood in the west (x < 60), a pond at x 140-170, y 130-150,
    pasture east of x = 240 (y < 200); a north-south lane at road_x."""
    lu = np.full((201, 201), LU.index('arable'), np.int8)
    if wood:
        lu[:, :30] = LU.index('wood')
        lu[:, 30:36] = LU.index('rough')          # the wood's rough edge (pigs never root in the sown field)
    if pasture:
        lu[:100, 120:] = LU.index('pasture')
    if water:
        lu[62:78, 67:88] = LU.index('rough')      # the pond's bank
        lu[65:75, 70:85] = LU.index('water')
    segs = [dict(pts=[(road_x, 0.0), (road_x, 400.0)], half=2.5, tier='lane')] if road_x is not None else None
    return lu, segs


def farm(sid='farmstead_1', kit='farmstead', culture='vlandia', x=150.0, y=150.0, pieces=()):
    site = dict(id=sid, kit=kit, culture=culture, at=(x - 30.0, y - 40.0), rot=0.0, x=x, y=y)
    placed = [('european_village_house_a', x - 30.0, y - 40.0, 0.0, 0.0, sid), ('hut_b', x - 36.0, y - 56.0, 0.0, 0.0, sid),
              ('hut_c', x - 9.0, y - 46.0, 0.0, 0.0, sid)]
    placed += [(p, x - 30.0 + dx, y - 40.0 + dy, 0.0, 0.0, f'{sid}#yard{k}') for k, (p, dx, dy) in enumerate(pieces)]
    return dict(sites=[site], placed=placed)


def ground(x, y):
    return 10.0 + 0.01 * x


def plan(lgp, lu, segs=None, **kw):
    return ls.plan(lgp, lu, SP, ground, road_segments=segs, foot=foot, log=lambda *_: None, **kw)


class Timetable(unittest.TestCase):
    def test_the_shared_cases_agree_with_the_csharp_rules(self):
        n = 0
        with open(CASES, encoding='utf-8') as fh:
            lines = fh.read().splitlines()
        for line in lines:
            if line.startswith('#') or line.startswith('kind\t') or not line.strip():
                continue
            k, h, s, state, al = line.rstrip('\n').split('\t')
            self.assertEqual(tt.at(k, float(h), int(s)), state, line)
            self.assertAlmostEqual(tt.along(k, float(h), int(s)), float(al), places=3, msg=line)
            n += 1
        self.assertGreaterEqual(n, 25)

    def test_predict_walks_the_drove_and_houses_at_night(self):
        row = dict(kind='cows', night=(0.0, 0.0, 1.0), day=(100.0, 0.0, 3.0), count=2)
        self.assertEqual(tt.predict(row, 2.0, tt.SUMMER)[0], 'In')
        self.assertEqual(tt.predict(row, 2.0, tt.SUMMER)[1], None)
        s, x, y, z = tt.predict(row, 6.5, tt.SUMMER)
        self.assertEqual((s, round(x, 3), round(z, 3)), ('Going', 50.0, 2.0))
        self.assertEqual(tt.predict(row, 12.0, tt.SUMMER)[1:3], (100.0, 0.0))
        self.assertEqual(tt.predict(row, 12.0, tt.WINTER)[0], 'In')


class Stock(unittest.TestCase):
    def test_who_lives_where(self):
        s = dict(id='f', kit='farmstead', culture='vlandia')
        kinds = dict(ls.stock(s, False, False, False, True, True, True))
        self.assertEqual(kinds['hens'], 5)
        self.assertEqual(kinds['cows'], 2)
        self.assertEqual(kinds['pigs'], 4)
        self.assertEqual(dict(ls.stock(s, True, True, True, False, False, False)), {'hens': 7, 'cows': 4})
        self.assertNotIn('cows', dict(ls.stock(dict(s, culture='khuzait'), True, False, False, True, True, True)))
        self.assertNotIn('pigs', dict(ls.stock(dict(s, culture='aserai'), False, False, False, True, True, True)))
        self.assertEqual(dict(ls.stock(dict(s, culture='aserai'), False, False, False, False, True, False)).get('cows'), 1)
        self.assertEqual(dict(ls.stock(s, False, False, False, False, False, False)), {'hens': 5})

    def test_cottages_keep_less_and_the_same_farm_keeps_the_same(self):
        a = [ls.stock(dict(id=f'cottage_{k}', kit='cottage', culture='battania'), False, False, False, True, True, True) for k in range(200)]
        b = [ls.stock(dict(id=f'cottage_{k}', kit='cottage', culture='battania'), False, False, False, True, True, True) for k in range(200)]
        self.assertEqual(a, b)
        self.assertTrue(all(dict(r)['hens'] == 3 for r in a))
        cows = sum('cows' in dict(r) for r in a)
        self.assertTrue(60 < cows < 140, cows)


class Plan(unittest.TestCase):
    def test_a_farm_by_wood_water_and_pasture_keeps_all_four_and_every_spot_is_clear(self):
        lu, _ = world()
        out = plan(farm(), lu)
        kinds = {r['kind'] for r in out['rows']}
        self.assertEqual(kinds, {'hens', 'cows', 'pigs'} | ({'geese'} if ls.roll('geese', 'farmstead_1') < 0.8 else set()))
        land = ls.Land(lu, SP, ground, pieces=[foot(*p[:3], p[4]) for p in farm()['placed']])
        for r in out['rows']:
            self.assertIsNone(land.why_not(*r['night'][:2]), r)
            self.assertIsNone(land.why_not(*r['day'][:2]), r)
            self.assertIsNone(land.drove(r['night'][:2], r['day'][:2])[0], r)
            self.assertAlmostEqual(r['day'][2], ground(*r['day'][:2]))
        pigs = next(r for r in out['rows'] if r['kind'] == 'pigs')
        i, j = land.cell(*pigs['day'][:2])
        self.assertNotIn(lu[i, j], (LU.index('wood'), LU.index('arable'), LU.index('garden')))
        self.assertTrue(land.wood[max(0, i - 1):i + 2, max(0, j - 1):j + 2].any(), 'pigs at the wood edge')
        cows = next(r for r in out['rows'] if r['kind'] == 'cows')
        self.assertEqual(lu[land.cell(*cows['day'][:2])], LU.index('pasture'))
        hens = next(r for r in out['rows'] if r['kind'] == 'hens')
        self.assertLess(np.hypot(hens['day'][0] - 120.0, hens['day'][1] - 119.0), 12.0, 'hens in the yard before the house')

    def test_no_wood_no_pigs_no_water_no_geese_no_grazing_no_cows(self):
        lu, _ = world(wood=False, water=False, pasture=False)
        kinds = {r['kind'] for r in plan(farm(), lu)['rows']}
        self.assertEqual(kinds, {'hens'})

    def test_pb_pieces_house_them_and_they_come_out_of_the_door(self):
        lu, _ = world()
        lgp = farm(pieces=[('cwe_pb_cattle_shed', -30.0, -30.0), ('cwe_pb_hen_run', 25.0, 0.0)])
        rows = {r['kind']: r for r in plan(lgp, lu)['rows']}
        self.assertEqual(rows['cows']['count'], 3)
        self.assertEqual(rows['hens']['count'], 7)
        shed = (120.0 - 30.0, 110.0 - 30.0)
        self.assertLess(np.hypot(rows['cows']['night'][0] - (shed[0] + 2.4), rows['cows']['night'][1] - (shed[1] - 5.6)), 3.0)

    def test_a_road_through_the_farm_keeps_spots_off_it_and_counts_the_crossing(self):
        lu, segs = world(road_x=200.0)
        out = plan(farm(), lu, segs)
        for r in out['rows']:
            for p in (r['night'], r['day']):
                self.assertGreater(abs(p[0] - 200.0), 2.5 + ls.ROAD_GAP - 1e-6, r)
        cows = [r for r in out['rows'] if r['kind'] == 'cows']
        self.assertTrue(cows and cows[0]['roads'] >= 1, 'the drove to the pasture east of the road crosses it')

    def test_a_drove_through_water_is_refused(self):
        lu, _ = world(wood=False, pasture=False)
        lu[:, 100:104] = LU.index('water')        # a river between the farm and its grazing
        lu[:100, 0:90] = LU.index('pasture')
        lgp = farm(x=170.0, y=150.0)
        out = plan(lgp, lu)
        for r in out['rows']:
            self.assertIsNone(ls.Land(lu, SP, ground).drove(r['night'][:2], r['day'][:2])[0])
        self.assertFalse(any(r['kind'] == 'cows' and r['day'][0] < 100.0 for r in out['rows']))

    def test_the_table_round_trips(self):
        lu, _ = world()
        rows = plan(farm(), lu)['rows']
        with tempfile.TemporaryDirectory() as d:
            p = ls.write(d, 'sc', rows)
            back = ls.read(p)
            with open(p, 'rb') as fh:
                raw = fh.read()
        self.assertNotIn(b'\r', raw)
        self.assertEqual([(b['kind'], b['count'], b['farm']) for b in back], [(r['kind'], r['count'], r['farm']) for r in rows])
        for b, r in zip(back, rows):
            self.assertAlmostEqual(b['day'][0], r['day'][0], places=2)

    def test_a_drove_never_goes_through_a_house_seeded_fault(self):
        lu, _ = world(wood=False, water=False, pasture=False)
        land = ls.Land(lu, SP, ground, pieces=[box(200.0, 200.0, 40.0, 40.0)])
        self.assertIsNone(land.drove((150.0, 200.0), (150.0, 260.0))[0])          # round the side of it
        self.assertEqual(land.why_not(200.0, 200.0), 'in a piece')                 # nobody stands inside a house
        hut = ls.Land(lu, SP, ground, pieces=[box(200.0, 200.0, 8.0, 6.0)])
        self.assertIsNone(hut.drove((180.0, 200.0), (220.0, 200.0))[0])           # the way round a hut (the straight line goes through)
        walled = ls.Land(lu, SP, ground, pieces=[box(200.0, 200.0, 40.0, 40.0), box(200.0, 120.0, 4.0, 60.0), box(200.0, 280.0, 4.0, 60.0)])
        self.assertEqual(walled.drove((140.0, 200.0), (260.0, 200.0))[0], 'no way through (water or pieces)')

    def test_point_in_footprint(self):
        P = box(0, 0, 2, 1)
        self.assertLess(ls._poly_dist(P, 0, 0), 0)
        self.assertAlmostEqual(ls._poly_dist(P, 5, 0), 3.0)
        self.assertAlmostEqual(ls._poly_dist(P[::-1], 0, 3), 2.0)
        self.assertLess(ls._poly_dist(P[::-1], 1, 0.5), 0)


if __name__ == '__main__':
    unittest.main()
