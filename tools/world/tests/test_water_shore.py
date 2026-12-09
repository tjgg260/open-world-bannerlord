"""Offline tests for water_shore.py (R-121, the ground meets the water). Run:
    python -I tools/world/tests/test_water_shore.py
"""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import water_field as wf  # noqa: E402
import water_shore as wsh  # noqa: E402

SP = 12.5
SEA = 0.0
N = 81                      # 1000 m a side


def ground(level=20.0):
    return np.full((N, N), level, np.float32)


def lake(z=20.0, size=200.0, cx=500.0, cy=500.0):
    return [(cx, cy, size, size, z)]


class ShoreRaise(unittest.TestCase):
    def run_pass(self, H, planes, ribbons=None, lock=None):
        return wsh.shore_raise(H, SP, SEA, planes, ribbons or [], (N - 1) * SP, lock=lock, log=lambda *_: None)

    def lake_in_a_hollow_side(self, drop):
        """A lake plane at 20 m; its bed 15 m; the ground beside it 20 m - drop on one side (the water ends over lower ground) and 25 m
        on the others."""
        H = ground(25.0)
        ii, jj = np.mgrid[0:N, 0:N]
        x, y = jj * SP, ii * SP
        H[(np.abs(x - 500) <= 80) & (np.abs(y - 500) <= 80)] = 15.0
        H[(x > 560) & (np.abs(y - 500) < 150)] = 20.0 - drop
        return H

    def test_lake_edge_over_lower_ground_is_raised(self):
        H = self.lake_in_a_hollow_side(1.0)
        H0 = H.copy()
        out = self.run_pass(H, lake())
        self.assertGreater(out['stepped_before_m'], 0)
        self.assertLess(out['stepped_after_m'], 0.3 * out['stepped_before_m'])
        self.assertLessEqual(out['max_raise'], wsh.MAX_RAISE[0] + 1e-4)
        self.assertTrue(np.all(H >= H0 - 1e-4))                       # only ever raised

    def test_over_the_limit_is_left(self):
        H = self.lake_in_a_hollow_side(6.0)
        H0 = H.copy()
        out = self.run_pass(H, lake())
        self.assertGreater(out['left'], 0)
        self.assertLessEqual(float((H - H0).max()), wsh.MAX_RAISE[0] + 1e-4)

    def test_locked_ground_is_never_touched(self):
        H = self.lake_in_a_hollow_side(1.0)
        H0 = H.copy()
        lock = np.zeros(H.shape, bool)
        lock[:, 49:] = True                                            # (the lower side is a settlement's own)
        self.run_pass(H, lake(), lock=lock)
        self.assertTrue(np.array_equal(H[lock], H0[lock]))

    def test_ground_under_the_water_is_never_raised(self):
        H = self.lake_in_a_hollow_side(1.0)
        bed = (slice(36, 45), slice(36, 45))
        before = H[bed].copy()
        self.run_pass(H, lake())
        self.assertTrue(np.array_equal(H[bed], before))

    def test_level_lake_in_higher_ground_is_left_alone(self):
        H = ground(25.0)
        ii, jj = np.mgrid[0:N, 0:N]
        H[(np.abs(jj * SP - 500) <= 80) & (np.abs(ii * SP - 500) <= 80)] = 15.0
        H0 = H.copy()
        out = self.run_pass(H, lake())
        self.assertEqual(out['stepped_before_m'], 0)
        self.assertTrue(np.array_equal(H, H0))

    def test_no_water_no_change(self):
        H = ground(25.0)
        H0 = H.copy()
        self.run_pass(H, [])
        self.assertTrue(np.array_equal(H, H0))

    def test_a_fall_is_not_dammed(self):
        """A ribbon reach at 20 m falling to 14 m: the ground at its foot is meant to be lower than the upper water."""
        H = ground(25.0)
        ii, jj = np.mgrid[0:N, 0:N]
        x, y = jj * SP, ii * SP
        H[(np.abs(x - 500) < 40) & (y < 500)] = 17.0
        H[(np.abs(x - 500) < 40) & (y >= 500)] = 11.0
        secs = []
        for k, yy in enumerate(np.arange(300.0, 710.0, 12.5)):
            top = yy < 500
            secs.append(dict(reach=0, line=0, k=k, x=500.0, y=float(yy), W=20.0 if top else 14.0, lx=475.0, ly=float(yy), rx=525.0, ry=float(yy),
                             fall=(yy < 500 <= yy + 12.5), miss=0, speed=1.0, foam=0.0))
        H0 = H.copy()
        self.run_pass(H, [], ribbons=secs)
        foot = (np.abs(x - 500) < 70) & (np.abs(y - 500) < 15)
        self.assertTrue(np.allclose(H[foot], H0[foot]))


if __name__ == '__main__':
    unittest.main()
