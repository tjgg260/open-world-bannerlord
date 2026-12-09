"""Offline tests for --farm-yard-rows (D158 builder half: a lived farmstead's own work sites, 13 columns, home at the door).
Run: python -I tools/world/tests/test_farm_yard_rows.py"""
import math
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import farm_variety as fv  # noqa: E402
import farm_yard_rows as fy  # noqa: E402


def ground(x, y):
    return 40.0 + 0.01 * x


def farm(house='european_village_house_b', yaw=0.4, at=(500.0, 300.0), fate='lived_in', heap=True, beasts=True, garden=True):
    sites = [dict(id='farmstead_7', kit='farmstead', feature=1, at=at, house=house, house_yaw=yaw)]
    c, s = math.cos(yaw), math.sin(yaw)

    def w(u, v):
        return at[0] + c * u - s * v, at[1] + s * u + c * v
    placed = [(house, at[0], at[1], 40.0, yaw, 'farmstead_7'), ('european_village_barn_a', *w(0.0, -18.0), 40.0, yaw, 'farmstead_7')]
    if heap:
        placed.append(('bd_wood_heap_a', *w(-14.0, 8.0), 40.0, yaw, 'farmstead_7#yard1'))
    lv = [dict(kind='hens', night=(*w(-12.0, 0.0), 40.0), day=(*w(0.0, 14.0), 40.0), farm='farmstead_7'),
          dict(kind='cows', night=(*w(14.0, -14.0), 40.0), day=(*w(60.0, 0.0), 40.0), farm='farmstead_7')] if beasts else []
    places = {'lp_farmstead_0': dict(x=at[0] + 3.0, y=at[1] + 2.0, owner='village_V6_2', fate=fate)}
    gardens = {'farmstead_7': (*w(0.0, -32.0), 8.0)} if garden else {}
    return fy.rows(sites, placed, ['lp_cottage_0', 'lp_farmstead_0'], places, ground, lv, gardens), placed


class Rows(unittest.TestCase):
    def test_a_lived_farm_gets_its_three_sites_in_13_columns(self):
        (lines, counts), _ = farm()
        self.assertEqual(sorted(ln.split('\t')[0] for ln in lines), ['kitchen_garden', 'woodpile', 'yard'], counts)
        for ln in lines:
            c = ln.split('\t')
            self.assertEqual(len(c), 13)
            self.assertEqual((c[5], c[7], c[8], c[12]), ('village_V6_2', '', '', 'lp_farmstead_0'))
            self.assertTrue(3.0 <= float(c[6]) <= 4.0)
        self.assertEqual(len({tuple(ln.split('\t')[9:12]) for ln in lines}), 1)           # one home for the farm

    def test_home_is_just_outside_the_door(self):
        (lines, _), _ = farm(yaw=1.3)
        hx, hy = (float(v) for v in lines[0].split('\t')[9:11])
        door, _ = fv.door('european_village_house_b', 500.0, 300.0, 1.3)
        poly = fv.poly('european_village_house_b', 500.0, 300.0, math.degrees(1.3))
        self.assertGreater(fy.dist_poly((hx, hy), poly), 0.5)
        self.assertLess(math.hypot(hx - door[0], hy - door[1]), 6.0)                      # (the porch's depth + 1.25 m)

    def test_sites_keep_off_the_farm_pieces_and_within_reach(self):
        for yaw in (0.0, 0.9, 2.5, -1.7):
            (lines, _), placed = farm(yaw=yaw)
            polys = [fv.poly(pf, x, y, math.degrees(yw)) for pf, x, y, _z, yw, _s in placed]
            for ln in lines:
                c = ln.split('\t')
                x, y, r = float(c[1]), float(c[2]), float(c[6])
                for q in polys:
                    self.assertGreaterEqual(fy.dist_poly((x, y), q), r + fy.CLEAR - 1e-6, (yaw, c[0]))
                self.assertLessEqual(math.hypot(x - 503.0, y - 302.0), fy.REACH)

    def test_the_yard_is_by_the_cows_and_absent_without_beasts(self):
        (lines, _), _ = farm(yaw=0.0)
        y = [ln.split('\t') for ln in lines if ln.startswith('yard')][0]
        self.assertLess(math.hypot(float(y[1]) - 514.0, float(y[2]) - 286.0), 8.0)
        (lines, _), _ = farm(beasts=False)
        self.assertFalse([ln for ln in lines if ln.startswith('yard')])

    def test_no_rows_for_a_farm_not_lived_in(self):
        (lines, counts), _ = farm(fate='deserted')
        self.assertEqual(lines, [])
        self.assertEqual(counts['not a lived farm'], 1)

    def test_a_hut_with_no_door_has_its_home_at_its_wall(self):
        (lines, counts), _ = farm(house='hut_b', heap=False, garden=False)
        self.assertEqual(counts['home at the wall (no measured door)'], 1)
        hx, hy = (float(v) for v in lines[0].split('\t')[9:11])
        self.assertGreater(fy.dist_poly((hx, hy), fv.poly('hut_b', 500.0, 300.0, math.degrees(0.4))), 1.0)

    def test_facing_matches_worksites(self):
        self.assertAlmostEqual(fy.facing(0.0, 1.0), 0.0)
        self.assertAlmostEqual(fy.facing(-1.0, 0.0), 90.0)
        self.assertAlmostEqual(fy.facing(1.0, 0.0), 270.0)


if __name__ == '__main__':
    unittest.main(verbosity=0)
