"""--watch-site (R-156 4b-later, coordinator-3 12-03: vc17 had 6 blind stations): a castle's tower takes the highest of its
candidates that sees the castle, not the higher hill behind a ridge; off keeps the old pick. Run: python -I tools/world/tests/test_watch_site.py"""
import math
import os
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import land_growth_own as lgo  # noqa: E402
import watch_sight as ws  # noqa: E402


class WatchSite(unittest.TestCase):
    def setUp(self):
        sp, n = 20.0, 301
        yy, xx = np.mgrid[0:n, 0:n] * sp
        H = 30.0 * np.exp(-((xx - 3000) ** 2 + (yy - 2000) ** 2) / (2 * 150.0 ** 2))          # a lower hill south, in view
        H += 50.0 * np.exp(-((xx - 4200) ** 2 + (yy - 3000) ** 2) / (2 * 150.0 ** 2))         # a higher hill east ...
        H += 45.0 * np.exp(-((xx - 3780) ** 2) / (2 * 15.0 ** 2)) * (np.abs(yy - 3000) < 400)  # ... behind a thin ridge
        self.g = ws.Ground(H, sp)
        self.ground = lambda x, y: float(self.g.at(np.array([x]), np.array([y]))[0])
        self.size = (n - 1) * sp
        self.seeds = [dict(id='castle_T', kind='castle', culture='vlandia', x=3000.0, y=3000.0)]
        self.top = ws.TOP['timber_tower_mound']

    def tearDown(self):
        lgo.SIGHT[0] = None

    def tower(self, on):
        lgo.SIGHT[0] = (lambda p, ha, q, hb: math.hypot(q[0] - p[0], q[1] - p[1]) <= ws.SEE and ws.sees(self.g, p, ha, q, hb)) if on else None
        t = lgo.towers(self.seeds, self.ground, self.size)
        self.assertEqual(len(t), 1)
        return t[0]

    def test_off_takes_the_highest_blind_hill(self):
        _s, x, y, _r = self.tower(False)
        self.assertLess(math.hypot(x - 4200, y - 3000), 120)
        self.assertFalse(ws.sees(self.g, (x, y), self.top, (3000.0, 3000.0), 16.0))

    def test_on_stands_where_it_sees_its_castle(self):
        _s, x, y, rise = self.tower(True)
        self.assertTrue(ws.sees(self.g, (x, y), self.top, (3000.0, 3000.0), 16.0))
        self.assertGreaterEqual(rise, lgo.TOWER_RISE)


if __name__ == '__main__':
    unittest.main()
