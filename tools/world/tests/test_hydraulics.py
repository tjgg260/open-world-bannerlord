"""Offline tests for tools/world/hydraulics.py (R-133 step 3: 1D hydraulics). Run:
    python -I tools/world/tests/test_hydraulics.py"""
import math
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import hydraulics as hy  # noqa: E402


class Manning(unittest.TestCase):
    def test_textbook_case(self):
        # wide channel: q = (1/n) d^(5/3) sqrt(S): d = 1 m, S = 0.001, n = 0.035 -> q = 0.9035 m^2/s
        q = 1.0 / 0.035 * math.sqrt(0.001)
        self.assertAlmostEqual(float(hy.normal_depth(q * 20.0, 20.0, 0.001)), 1.0, places=4)

    def test_monotone(self):
        d = hy.normal_depth(np.array([1, 2, 4, 8.0]), 20.0, 0.002)
        self.assertTrue(np.all(np.diff(d) > 0))                     # more water, deeper
        d = hy.normal_depth(5.0, 20.0, np.array([0.0005, 0.002, 0.01]))
        self.assertTrue(np.all(np.diff(d) < 0))                     # steeper, shallower
        self.assertGreaterEqual(float(hy.normal_depth(1e-6, 50.0, 0.05)), hy.D_MIN)

    def test_continuity(self):
        # Q = w d v exactly wherever no clip is hit
        Q, w, S = 12.0, 25.0, np.array([0.001, 0.004, 0.02])
        r = hy.line(W=50 - np.cumsum([0, 10, 10]) * S, s=np.array([0, 10, 20.0]), width=np.full(3, w), radius=np.full(3, np.inf), Q=Q)
        np.testing.assert_allclose(w * r['d'] * r['v'], Q, rtol=1e-9)


class Line(unittest.TestCase):
    def reach(self, slope=0.004, n=60, step_at=None, drop=0.0, Q=8.0, w=20.0):
        s = np.arange(n) * 12.7
        W = 60.0 - slope * s
        steps = []
        if step_at is not None:
            W[step_at + 1:] -= drop
            steps = [(step_at, drop)]
        return s, hy.line(W, s, np.full(n, w), np.full(n, np.inf), Q, steps)

    def test_slope_ignores_the_step(self):
        s, r = self.reach(step_at=30, drop=3.0)
        self.assertTrue(np.allclose(r['S'][2:-2], 0.004, atol=1e-6))

    def test_calm_pool_no_foam_fast_reach_foams(self):
        _, calm = self.reach(slope=0.0005)
        self.assertEqual(float(calm['foam'].max()), 0.0)
        self.assertLess(float(calm['Fr'].max()), 0.5)
        _, fast = self.reach(slope=0.06, Q=30.0, w=12.0)
        self.assertGreater(float(fast['Fr'].min()), 1.0)
        self.assertGreater(float(fast['foam'].min()), 0.0)

    def test_real_fall_gets_a_jump(self):
        s, r = self.reach(step_at=20, drop=2.0)
        self.assertEqual(int(r['fall'][20]), 1)
        self.assertEqual(float(r['foam'][21]), 1.0)
        self.assertTrue(r['jump'][21])
        self.assertFalse(r['jump'][40])

    def test_drowned_step_is_no_fall(self):
        # a 5 cm step under a 0.5 m deep flood is drowned
        s, r = self.reach(step_at=20, drop=0.05, Q=60.0)
        self.assertEqual(int(r['fall'][20]), 0)

    def test_banking(self):
        dz = float(hy.banking(2.0, 30.0, 150.0))
        self.assertAlmostEqual(dz, 4.0 * 30.0 / (9.81 * 150.0), places=9)
        self.assertEqual(float(hy.banking(2.0, 30.0, np.inf)), 0.0)


class Catchment(unittest.TestCase):
    def test_areas_add_at_a_confluence_and_never_fall_downstream(self):
        trunk = dict(id=0, pts=np.c_[np.arange(0, 10001, 100.0), np.zeros(101)], down=-1)
        trib = dict(id=1, pts=np.c_[np.full(51, 5000.0), np.linspace(5000, 0, 51)], down=0)
        A = hy.catchment_area([trunk, trib])
        self.assertTrue(np.all(np.diff(A[0]) >= 0))
        j = 50
        self.assertAlmostEqual(A[0][j] - A[0][j - 1], float(A[1][-1]) + float(hy.hack_area(5.0 + hy.HEAD_KM) - hy.hack_area(4.9 + hy.HEAD_KM)), places=6)
        self.assertAlmostEqual(float(A[1][-1]), float(hy.hack_area(5.0 + hy.HEAD_KM)), places=6)

    def test_loop_does_not_hang(self):
        a = dict(id=0, pts=np.c_[np.arange(0, 1001, 100.0), np.zeros(11)], down=1)
        b = dict(id=1, pts=np.c_[np.arange(1000, 2001, 100.0), np.zeros(11)], down=0)
        A = hy.catchment_area([a, b])
        self.assertEqual(set(A), {0, 1})

    def test_hack_inverse(self):
        self.assertAlmostEqual(float(hy.HACK_C * hy.hack_area(30.0) ** hy.HACK_H), 30.0, places=6)


class SlopesHook(unittest.TestCase):
    """water_slopes.hydraulic_flow / write_hydraulics (--river-hydraulics) on a trunk and a tributary."""

    def lines(self, with_area):
        n = 80
        trunk = dict(id=0, pts=np.c_[np.arange(n) * 12.7, np.zeros(n)], down=-1, w=np.full(n, 200.0), nav=np.zeros(n, bool),
                     W=np.linspace(60, 50, n).astype(np.float32), steps=[(40, 2.0)], slope=np.ones(n, bool))
        trunk['W'][41:] -= 2.0
        trib = dict(id=1, pts=np.c_[np.full(30, 500.0), np.linspace(380, 12.7, 30)], down=0, w=np.full(30, 120.0),
                    nav=np.zeros(30, bool), W=np.linspace(66, 60, 30).astype(np.float32), steps=[], slope=np.ones(30, bool))
        ls = [trunk, trib]
        if with_area:
            for lid, A in hy.catchment_area(ls).items():
                ls[lid]['area'] = A * 50.0          # (the full map's: much more upstream than the window shows)
        return ls

    def test_flow_tuples_and_file(self):
        import tempfile
        import water_slopes as ws
        for with_area in (False, True):
            ls = self.lines(with_area)
            log = []
            f = ws.hydraulic_flow(ls, lambda w, nav, wbt=None: 0.25 * w, log=log.append)
            out = f(ls[0])
            self.assertEqual(len(out), 80)
            self.assertTrue(all(abs(math.hypot(a, b) - 1) < 1e-6 and v > 0 and 0 <= fo <= 1 for a, b, v, fo in out))
            self.assertEqual(bool(log), not with_area)
            f(ls[1])
            self.assertEqual(int(ls[0]['hyd']['fall'][40]), 1)
            self.assertTrue(np.all(np.diff(ls[0]['hyd']['Q']) >= 0))
            with tempfile.TemporaryDirectory() as d:
                p = os.path.join(d, 'water_hydraulics_t.tsv')
                ws.write_hydraulics(p, ls, (0.0, 0.0))
                rows = [r.split('\t') for r in open(p, encoding='utf-8').read().split('\n') if r and not r.startswith('#')]
                self.assertEqual(len(rows), 110)
                self.assertTrue(all(len(r) == len(ws.HYD_COLS) for r in rows))
        q_small, q_big = self.lines(False), self.lines(True)
        for ls in (q_small, q_big):
            ws.hydraulic_flow(ls, lambda w, nav, wbt=None: 0.25 * w, log=lambda *_: None)(ls[0])
        self.assertGreater(float(q_big[0]['hyd']['v'].mean()), float(q_small[0]['hyd']['v'].mean()))


if __name__ == '__main__':
    unittest.main()
