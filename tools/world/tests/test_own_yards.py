"""R-134 --own-yards (tools/world/own_yards.py). python -I tools/world/tests/test_own_yards.py"""
import math
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import own_yards as oy  # noqa: E402


class FakeFine:
    """native_seat.Fine's window/write_window over one array (map metres, step q, origin 0)."""

    def __init__(self, f, size=200.0, q=0.5):
        self.q = q
        n = int(size / q) + 1
        X, Y = np.meshgrid(np.arange(n) * q, np.arange(n) * q)
        self.h = f(X, Y).astype(np.float64)

    def window(self, x0, y0, x1, y1):
        q = self.q
        i0, i1 = max(0, int(math.floor(x0 / q))), min(self.h.shape[1] - 1, int(math.ceil(x1 / q)))
        j0, j1 = max(0, int(math.floor(y0 / q))), min(self.h.shape[0] - 1, int(math.ceil(y1 / q)))
        return self.h[j0:j1 + 1, i0:i1 + 1].copy(), (i0 * q, j0 * q), q, (i0, j0)

    def write_window(self, g, ij0, changed):
        i0, j0 = ij0
        blk = self.h[j0:j0 + g.shape[0], i0:i0 + g.shape[1]]
        blk[changed] = g[changed]
        return {(0, 0)}

    def at(self, x, y):
        return float(self.h[int(round(y / self.q)), int(round(x / self.q))])


def rect(cx, cy, a, b):
    return [(cx - a, cy - b), (cx + a, cy - b), (cx + a, cy + b), (cx - a, cy + b)]


SLOPE = 0.12      # 1.2 m over a 10 m house: inside wild_build's 1.8 m


def slope(X, Y):
    return 50.0 + SLOPE * X


class Yards(unittest.TestCase):
    def setUp(self):
        self.fine = FakeFine(slope)
        self.H = slope(*np.meshgrid(np.arange(17) * 12.5, np.arange(17) * 12.5))
        self.polys = [('inn_1', rect(100.0, 100.0, 5.0, 4.0), (100.0, 100.0, 6.4))]

    def run_(self, **kw):
        return oy.level(self.fine, self.polys, self.H, 12.5, 0.0, 0.0, log=None, **kw)

    def test_pad_is_level_at_the_highest_ground(self):
        rows, yards, raised, _ = self.run_()
        lv = 50.0 + SLOPE * 105.0
        self.assertAlmostEqual(yards['inn_1'][1], lv, places=6)
        for x in np.arange(93.0, 105.1, 0.5):           # the footprint and 2 m of yard downhill (uphill is higher)
            for y in (96.0, 100.0, 104.0):
                self.assertAlmostEqual(self.fine.at(x, y), lv, places=6, msg=(x, y))
        self.assertEqual(rows[0][7], 'levelled')
        self.assertGreater(raised, 0)

    def test_fill_only_uphill_untouched(self):
        before = self.fine.h.copy()
        self.run_()
        self.assertTrue(np.all(self.fine.h >= before - 1e-9))
        # uphill the drawn ground is the natural slope, except where the raised pad vertex (x 100) lifts the coarse triangle
        # the game spawns props on: there it meets the coarse (a75b50d6: no prop floats over a yard's uphill cells)
        self.assertAlmostEqual(self.fine.at(110.0, 100.0), float(oy.coarse_tri(self.H, 12.5, 110.0, 100.0)), places=6)
        self.assertAlmostEqual(self.fine.at(130.0, 100.0), slope(130.0, 100.0), places=6)

    def test_a_road_keeps_its_own_surface(self):
        # vc13 R1 g201: a yard's bank 33 m off steepened a road. A carriageway 4 m half-width runs north-south at x=88 m,
        # downhill of the inn (its bank reaches there): no fill on it or 1 m round it, full fill again past 8 m more; the
        # pad and its 2 m yard keep theirs (a footprint may stand 1.5 m off a road: the walls stay seated).
        before = self.fine.h.copy()
        self.run_(roads=[([(85.0, 0.0), (85.0, 200.0)], 4.0)])
        for y in (96.0, 100.0, 104.0):
            for x in np.arange(80.0, 90.1, 0.5):
                self.assertAlmostEqual(self.fine.at(x, y), slope(x, y), places=6, msg=(x, y))
        self.assertGreater(self.fine.at(93.0, 100.0), slope(93.0, 100.0) + 0.1)   # the yard itself still filled
        self.run_(roads=[([(91.0, 0.0), (91.0, 200.0)], 4.0)])                    # a road at the yard's edge: the yard keeps it
        self.assertAlmostEqual(self.fine.at(93.0, 100.0), 50.0 + SLOPE * 105.0, places=6)
        self.assertTrue(np.all(self.fine.h >= before - 1e-9))
        w = oy.road_weight(*np.meshgrid([88.0, 93.0, 101.0, 120.0], [50.0]), [([(88.0, 0.0), (88.0, 200.0)], 4.0)])
        self.assertEqual([round(float(v), 3) for v in w[0]], [0.0, 0.0, 1.0, 1.0])

    def test_a_forecourt_keeps_its_bank_by_a_road(self):
        # vc13 plan 29e282ae: lp_inn_4's forecourt (the mesh meets the ground 12 m past the declared footprint) hung 0.8 m over
        # the road-side ground once the road eased the bank. Where our asset meets the ground (+ YARD) the bank is as with no
        # road; past it the road still keeps its surface.
        self.run_()
        free = self.fine.h.copy()
        self.fine = FakeFine(slope)
        base = oy.rect_frame(rect(98.0, 100.0, 7.0, 4.0))          # x 91..105: 4 m of forecourt west of the house
        self.run_(roads=[([(85.0, 0.0), (85.0, 200.0)], 4.0)], bases=[base])
        q = self.fine.q
        for x in np.arange(89.0, 95.1, 0.5):
            for y in (96.0, 100.0, 104.0):
                self.assertAlmostEqual(self.fine.at(x, y), float(free[int(round(y / q)), int(round(x / q))]), places=6, msg=(x, y))
        for x in np.arange(80.0, 88.1, 0.5):
            self.assertAlmostEqual(self.fine.at(x, 100.0), slope(x, 100.0), places=6, msg=x)

    def test_asset_base_reads_the_mesh(self):
        here = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
        b = oy.asset_base(here, 'cwe_inn_vlandia')
        fp = oy.asset_footprint(here, 'cwe_inn_vlandia')
        self.assertLess(b[1], min(p[1] for p in fp) - 5.0)       # the forecourt, in front of the declared footprint
        self.assertIsNone(oy.asset_base(here, 'cwe_no_such_asset'))
        fr = oy.base_frames([('cwe_inn_vlandia', 10.0, 20.0, 90.0, 0.0), ('cwe_no_such_asset', 0.0, 0.0, 0.0, 0.0)], here)
        self.assertEqual(len(fr), 1)
        self.assertAlmostEqual(fr[0][3] * 2, b[2] - b[0], places=6)   # turned 90 degrees: the same rectangle

    def test_no_prop_floats_on_the_coarse_round_a_yard(self):
        # the game spawns WildernessLife's props on the coarse triangles: round a levelled yard (outside the footprint, where the
        # yard touched) the drawn ground is never under them by more than 2 cm
        self.run_()
        q = self.fine.q
        for x in np.arange(60.0, 125.0, 0.5):
            for y in (90.0, 100.0, 110.0):
                if 95.0 <= x <= 105.0 and 96.0 <= y <= 104.0:
                    continue                                             # the footprint: the building's own floor
                c = float(oy.coarse_tri(self.H, 12.5, x, y))
                self.assertGreaterEqual(self.fine.at(x, y), min(c, slope(x, y) + oy.FILL_MAX) - 0.02 if c - slope(x, y) <= 1.0 else
                                        self.fine.at(x, y), msg=(x, y))

    def test_bank_is_gentle_and_ends(self):
        self.run_()
        xs = np.arange(60.0, 93.0, 0.5)
        hs = np.array([self.fine.at(x, 100.0) for x in xs])
        g = np.abs(np.diff(hs)) / 0.5
        self.assertLess(float(g.max()), math.tan(math.radians(oy.GENTLE)) + 0.03)
        self.assertAlmostEqual(self.fine.at(60.0, 100.0), slope(60.0, 100.0), places=6)

    def test_a_crag_is_not_banked(self):
        # a tower on a crag top: level for 8 m past the house, then a 45 degree cliff 40 m down
        self.fine = FakeFine(lambda X, Y: np.where(X < 113.0, 90.0, np.maximum(90.0 - (X - 113.0), 50.0)))
        before = self.fine.h.copy()
        rows, yards, raised, _ = self.run_()
        self.assertEqual(rows[0][7], 'level already')
        self.assertLessEqual(float((self.fine.h - before).max()), oy.FILL_MAX + 1e-9)
        self.fine = FakeFine(lambda X, Y: np.where(X < 106.0, 50.0 + 0.1 * X, np.maximum(50.6 + 0.1 * X - 1.0 * (X - 106.0), 20.0)))
        before = self.fine.h.copy()
        rows, _, _, _ = self.run_()
        self.assertEqual(rows[0][7], 'levelled')
        self.assertLessEqual(float((self.fine.h - before).max()), oy.FILL_MAX + 1e-9)    # was a 30 m embankment

    def test_too_steep_left(self):
        self.fine = FakeFine(lambda X, Y: 50.0 + 0.5 * X)          # 5 m over the house
        rows, yards, raised, _ = self.run_()
        self.assertEqual(rows[0][7], 'too steep: left')
        self.assertEqual(raised, 0)
        self.assertNotIn('inn_1', yards)

    def test_no_fill_in_water(self):
        wl = np.full(self.H.shape, -np.inf)
        wl[:, :7] = 80.0                                   # water over everything west of x = 75 m
        before = self.fine.h.copy()
        self.run_(water_level=wl)
        self.assertTrue(np.allclose(self.fine.h[:, :int(70 / 0.5)], before[:, :int(70 / 0.5)]))

    def test_a_building_over_the_water_keeps_its_seat(self):
        wl = np.full(self.H.shape, -np.inf)
        wl[:, :9] = 80.0                                   # the river reaches under the west of the house (x <= 100 m)
        before = self.fine.h.copy()
        rows, yards, raised, _ = self.run_(water_level=wl)
        self.assertEqual(rows[0][7], 'at the water: left')
        self.assertNotIn('inn_1', yards)
        self.assertEqual(raised, 0)
        self.assertTrue(np.array_equal(self.fine.h, before))

    def test_a_watermill_is_set_into_its_bank(self):
        self.polys = [('lp_mill_2', rect(100.0, 100.0, 3.5, 4.5), (100.0, 100.0, 5.7))]
        before = self.fine.h.copy()
        rows, yards, raised, _ = self.run_()
        self.assertEqual(rows[0][7], 'a watermill: set into its bank')
        self.assertEqual((yards, raised), ({}, 0))
        self.assertTrue(np.array_equal(self.fine.h, before))
        self.polys = [('lp_windmill_2', rect(100.0, 100.0, 3.5, 4.5), (100.0, 100.0, 5.7))]
        self.assertEqual(self.run_()[0][0][7], 'levelled')                 # a windmill still gets its yard

    def test_seat_rows_puts_the_base_on_the_pad(self):
        rows, yards, _, _ = self.run_()
        lv = yards['inn_1'][1]
        fp = [(-5.0, -4.0), (5.0, -4.0), (5.0, 4.0), (-5.0, 4.0)]
        oy.asset_footprint.__defaults__[0]['cwe_test_inn'] = fp
        oy.asset_footprint.__defaults__[0]['cwe_test_keep'] = fp
        custom = [('cwe_test_inn', 100.0, 100.0, 0.0, 0.0), ('cwe_test_keep', 100.0, 100.0, 0.0, 5.0),
                  ('cwe_far_cross', 30.0, 30.0, 0.0, 0.0)]
        out, n = oy.seat_rows(custom, yards, self.H, 12.5, 0.0, 0.0, '.')
        z = oy.runtime_z(self.H, 12.5, 0.0, 0.0, 100.0, 100.0, 0.0, fp)
        self.assertAlmostEqual(z + out[0][4], lv, places=1)
        self.assertAlmostEqual(out[1][4] - out[0][4], 5.0, places=6)     # the keep keeps its own lift
        self.assertEqual(out[2], custom[2])                               # outside every yard: untouched
        self.assertGreaterEqual(n, 1)


def foot_rise(fine, lv, fp):
    """The drawn ground's highest point over lv inside the footprint fp, as O1 reads it: the fine triangles (inspector
    grounds.Grid.at) on a 0.25 m grid and the corners."""
    P = np.asarray(fp, np.float64)
    X, Y = np.meshgrid(np.arange(P[:, 0].min(), P[:, 0].max() + 1e-6, 0.25), np.arange(P[:, 1].min(), P[:, 1].max() + 1e-6, 0.25))
    return float(np.max(oy.coarse_tri(fine.h, fine.q, X.ravel(), Y.ravel()))) - lv


class WallFoot(unittest.TestCase):
    """D144 (--own-yards-feet): the uphill wall foot, on the real world's fine step (1.59 m) and coarse step (12.72 m)."""
    Q, SP = 1.59, 12.72

    def setUp(self):
        self.fine = FakeFine(slope, q=self.Q)
        self.H = slope(*np.meshgrid(np.arange(17) * self.SP, np.arange(17) * self.SP))
        self.fp = rect(100.0, 100.0, 5.0, 4.0)
        self.polys = [('ob_press_1', self.fp, (100.0, 100.0, 6.4))]

    def run_(self, **kw):
        return oy.level(self.fine, self.polys, self.H, self.SP, 0.0, 0.0, log=None, **kw)

    def test_the_wall_foot_is_level(self):
        # without the strip the first fine node uphill of the wall stands over the pad (the slope and the coarse lift) and the
        # triangles touching the footprint carry it into the walls; with it no point under the footprint is over the base
        _, yards, _, _ = self.run_()
        self.assertGreater(foot_rise(self.fine, yards['ob_press_1'][1], self.fp), 0.1)
        self.fine = FakeFine(slope, q=self.Q)
        self.H = slope(*np.meshgrid(np.arange(17) * self.SP, np.arange(17) * self.SP))
        _, yards, _, _ = self.run_(feet=oy.FOOT_CELLS)
        self.assertLessEqual(foot_rise(self.fine, yards['ob_press_1'][1], self.fp), 0.005)

    def test_the_strip_is_cut_and_never_lifted(self):
        before = self.fine.h.copy()
        _, yards, _, _ = self.run_(feet=oy.FOOT_CELLS)
        lv = yards['ob_press_1'][1]
        fr = oy.rect_frame(self.fp)
        X, Y = np.meshgrid(np.arange(self.fine.h.shape[1]) * self.Q, np.arange(self.fine.h.shape[0]) * self.Q)
        d = oy.rect_dist(X, Y, fr)
        strip = (d > 0) & (d <= oy.FOOT_CELLS * self.Q)
        # (the strip is inside the YARD m the pad fills downhill: every node of it is the yard's level, unless the cut capped)
        self.assertLess(oy.FOOT_CELLS * self.Q, oy.YARD)
        self.assertTrue(np.allclose(self.fine.h[strip], lv + np.maximum(before[strip] - lv - oy.CUT_MAX, 0.0)))
        self.assertTrue((before[strip] > lv + 0.05).any())                       # there was uphill ground to cut
        far = d > 50.0        # past the bank's reach and the coarse cell round its last raised vertex
        self.assertTrue(np.array_equal(self.fine.h[far], before[far]))

    def test_a_cut_is_at_most_cut_max(self):
        # a 2.5 m bank right at the uphill wall: the strip is cut by CUT_MAX, not to the pad
        f = lambda X, Y: np.where(X > 105.5, slope(X, Y) + 2.5, slope(X, Y))     # noqa: E731
        self.fine = FakeFine(f, q=self.Q)
        before = self.fine.h.copy()
        self.run_(feet=oy.FOOT_CELLS)
        self.assertGreaterEqual(float((self.fine.h - before).min()), -oy.CUT_MAX - 1e-9)

    def test_no_prop_floats_past_the_strip(self):
        # the coarse-lift guarantee (a75b50d6) still holds outside the strip
        self.run_(feet=oy.FOOT_CELLS)
        fr = oy.rect_frame(self.fp)
        for x in np.arange(60.0, 125.0, 0.5):
            for y in (90.0, 100.0, 110.0):
                if float(oy.rect_dist(np.array([x]), np.array([y]), fr)[0]) <= oy.FOOT_CELLS * self.Q + self.Q:
                    continue
                c = float(oy.coarse_tri(self.H, self.SP, x, y))
                g = float(oy.coarse_tri(self.fine.h, self.Q, x, y))
                if c - slope(x, y) <= 1.0:
                    self.assertGreaterEqual(g, min(c, slope(x, y) + oy.FILL_MAX) - 0.05, msg=(x, y))

    def test_off_is_unchanged(self):
        a = FakeFine(slope, q=self.Q)
        self.fine = a
        self.run_()
        b = FakeFine(slope, q=self.Q)
        self.fine = b
        self.H = slope(*np.meshgrid(np.arange(17) * self.SP, np.arange(17) * self.SP))
        self.run_(feet=0.0)
        self.assertTrue(np.array_equal(a.h, b.h))

    def test_a_building_outside_every_yard_gets_its_own(self):
        here = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
        rx = oy.ours_building_rx()
        self.assertTrue(rx.search('cwe_gate_tower') and rx.search('cwe_motte'))
        self.assertFalse(rx.search('cwe_fence_palisade'))
        # the motte's site yard at (100, 100); its gate tower 22 m south (nonav: outside the site's rectangle); a palisade; and
        # a chapel inside the site's yard
        custom = [('cwe_motte', 100.0, 100.0, 0.0, 0.0), ('cwe_gate_tower', 100.0, 78.0, 0.0, 0.0),
                  ('cwe_fence_palisade', 120.0, 100.0, 0.0, 0.0), ('cwe_chapel_vlandia', 101.0, 101.0, 0.0, 0.0)]
        polys = [('ob_motte_1', rect(100.0, 100.0, 5.0, 5.0), (100.0, 100.0, 7.1))]
        loose = oy.loose_polys(custom, polys, 0.0, 0.0, here, rx.search)
        self.assertEqual([p[0] for p in loose], ['own:cwe_gate_tower@100,78'])
        P = np.asarray(loose[0][1])
        self.assertLess(P[:, 0].min(), 100.0 - 3.0)                              # both legs (the footprint is the west one)
        self.assertGreater(P[:, 0].max(), 100.0 + 3.0)
        # and it is levelled and seated like any yard
        self.polys = polys + loose
        _, yards, _, _ = self.run_(feet=oy.FOOT_CELLS)
        self.assertIn('own:cwe_gate_tower@100,78', yards)
        out, _ = oy.seat_rows(custom, yards, self.H, self.SP, 0.0, 0.0, here)
        z = oy.runtime_z(self.H, self.SP, 0.0, 0.0, 100.0, 78.0, 0.0, oy.asset_footprint(here, 'cwe_gate_tower'))
        self.assertAlmostEqual(z + out[1][4], yards['own:cwe_gate_tower@100,78'][1], places=1)


if __name__ == '__main__':
    unittest.main()
