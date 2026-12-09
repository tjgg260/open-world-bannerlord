"""Offline tests for --farm-open-houses (D155: no farm takes the walled Vlandian shells; D156: the garth path starts at the house's
door and goes round the house to the way). Run: python -I tools/world/tests/test_open_houses.py"""
import math
import os
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import farm_variety as fv  # noqa: E402
import land_growth_build as lgb  # noqa: E402


def farms(n=300):
    out = []
    for k in range(n):
        out.append(fv.farm(f'farmstead_{k}', 'farmstead', 'vlandia', 'holder', (k * 37) % 200, (0.5, 1.4, 2.6)[k % 3]))
        out.append(fv.farm(f'cottage_{k}', 'cottage', 'vlandia', ('carter', 'cottager')[k % 2], 60, 0.0))
        out.append(fv.farm(f'toft_{k}', 'farmstead', 'vlandia', 'holder', 80, None))
    return out


class OpenHouses(unittest.TestCase):
    def tearDown(self):
        fv.OPEN_HOUSES[0] = False
        lgb.OPEN_HOUSES[0] = False

    def test_off_keeps_todays_houses(self):
        fv.OPEN_HOUSES[0] = False
        self.assertTrue({fv.base(k[0][0]) for k, _ in farms()} & set(fv.WALLED))

    def test_on_no_farm_takes_a_walled_shell(self):
        fv.OPEN_HOUSES[0] = True
        got = {fv.base(k[0][0]) for k, _ in farms()}
        self.assertFalse(got & set(fv.WALLED), got)
        self.assertIn('european_village_house_b', got)
        for cu in ('battania', 'empire', 'sturgia', 'aserai', 'khuzait'):          # (the other cultures are not touched)
            self.assertEqual(fv.houses(cu), fv.HOUSES[cu])

    def test_on_every_vlandian_farm_house_has_a_door(self):
        fv.OPEN_HOUSES[0] = True
        for k, _ in farms():
            h = fv.base(k[0][0])
            if not h.startswith('hut_'):
                self.assertIn(h, fv.DOORS, h)

    def test_the_door_is_on_the_wall_and_out_is_outside(self):
        for h in fv.DOORS:
            for yaw in (0.0, 0.7, -2.1):
                (dx, dy), (ox, oy) = fv.door(h, 100.0, 50.0, yaw)
                poly = lgb._piece_poly(h, 100.0, 50.0, yaw) if h in lgb.FOOT else fv.poly(h, 100.0, 50.0, math.degrees(yaw))
                self.assertTrue(lgb._inside((dx, dy), fv.poly(h, 100.0, 50.0, math.degrees(yaw), grow=0.2)), (h, yaw))
                self.assertFalse(lgb._inside((ox, oy), fv.poly(h, 100.0, 50.0, math.degrees(yaw), grow=1.5)), (h, yaw))
                del poly


class DoorPath(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        for h in fv.DOORS:
            lgb.FOOT.setdefault(h, fv.foot(h))

    def check(self, h, yaw, way):
        segs = lgb.door_path(h, 0.0, 0.0, yaw, way)
        door, _ = fv.door(h, 0.0, 0.0, yaw, grow=lgb.PATH_ROUND)
        self.assertLess(math.hypot(segs[0][0][0] - door[0], segs[0][0][1] - door[1]), 1e-6)         # it starts at the door
        self.assertLess(math.hypot(segs[-1][1][0] - way[0], segs[-1][1][1] - way[1]), 1e-6)          # and ends on the way
        house = lgb._piece_poly(h, 0.0, 0.0, yaw, grow=0.5)
        for a, b in segs[1:]:
            self.assertFalse(lgb._crosses(a, b, house), (h, yaw, way, segs))                       # never through the house
        for (a, b), (c, d) in zip(segs[:-1], segs[1:]):
            self.assertLess(math.hypot(b[0] - c[0], b[1] - c[1]), 1e-6)                            # one line, unbroken
        return segs

    def test_way_on_the_door_side_is_straight(self):
        segs = self.check('european_village_house_b', 0.0, (-60.0, -3.0))
        self.assertEqual(len(segs), 2)

    def test_way_behind_the_house_goes_round(self):
        for h in ('european_village_house_b', 'european_village_house_c', 'european_village_house_d', 'european_village_house_f'):
            for yaw in (0.0, 1.1, 3.0, -0.4):
                for ang in np.linspace(0, 2 * math.pi, 13)[:-1]:
                    self.check(h, yaw, (70.0 * math.cos(ang), 70.0 * math.sin(ang)))

    def test_a_house_with_no_door_starts_at_its_wall(self):
        lgb.FOOT.setdefault('hut_b', fv.foot('hut_b'))
        segs = lgb.door_path('hut_b', 0.0, 0.0, 0.3, (40.0, 10.0))
        a = segs[0][0]
        self.assertFalse(lgb._inside(a, lgb._piece_poly('hut_b', 0.0, 0.0, 0.3, grow=lgb.PATH_ROUND - 0.1)))
        self.assertLess(math.hypot(*a), 12.0)


if __name__ == '__main__':
    unittest.main(verbosity=0)
