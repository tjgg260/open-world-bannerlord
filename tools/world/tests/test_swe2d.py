"""Offline tests for tools/world/swe2d.py (R-133 step 4: the 2D shallow-water solver). Run:
    python -I tools/world/tests/test_swe2d.py
The textbook cases: a lake at rest over a rough bed stays at rest (well balanced); a dam break on a dry bed follows Ritter's exact
solution; a long sloped flume settles to Manning's normal depth; water is conserved to round-off with walls all round."""
import math
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import swe2d as sw  # noqa: E402
import hydraulics as hy  # noqa: E402


class LakeAtRest(unittest.TestCase):
    def test_rough_bed_with_islands_and_walls(self):
        rng = np.random.default_rng(3)
        z = rng.uniform(0.0, 1.5, (40, 50))
        z[10:15, 10:20] = 3.0                     # an island over the water
        act = np.ones(z.shape, bool)
        act[25:30, 30:35] = False                 # a wall block
        g = sw.Grid(z, 2.0, act)
        g.set_level(2.0)
        v0 = g.volume()
        g.run(steps=400)
        u, v = g.velocity()
        self.assertLess(float(np.max(np.hypot(u, v))), 1e-9)
        eta = g.eta[act & (g.h > 0)]
        self.assertLess(float(np.max(np.abs(eta - 2.0))), 1e-9)
        self.assertAlmostEqual(g.volume(), v0, delta=1e-8 * v0)


class DamBreak(unittest.TestCase):
    def test_ritter_dry_bed(self):
        # 1D along x (a channel 4 cells wide): 2 m of water left of x = 200 m, dry to the right, flat bed
        dx, nx = 1.0, 400
        z = np.zeros((4, nx))
        g = sw.Grid(z, dx, n=0.0)                 # (Ritter is frictionless)
        x = (np.arange(nx) + 0.5) * dx
        g.h[:] = np.where(x < 200.0, 2.0, 0.0)[None, :]
        g.run(t_end=20.0)
        exact = sw.ritter(x, g.t, 2.0, 200.0)
        got = g.h[1]
        # first order smears the fronts: compare away from them (the rarefaction head and the wet tip)
        c0 = math.sqrt(sw.G * 2.0)
        far = (np.abs(x - (200 - c0 * g.t)) > 12) & (np.abs(x - (200 + 2 * c0 * g.t)) > 40)
        err = np.abs(got - exact)[far]
        self.assertLess(float(err.mean()), 0.02)
        self.assertLess(float(err.max()), 0.12)
        # the wet front advanced (positivity held, no negative depth)
        self.assertGreaterEqual(float(g.h.min()), 0.0)
        self.assertGreater(float(x[got > 1e-3].max()), 200 + 0.5 * 2 * c0 * g.t)

    def test_symmetric(self):
        z = np.zeros((41, 41))
        g = sw.Grid(z, 1.0)
        yy, xx = np.mgrid[0:41, 0:41]
        g.h[:] = np.where((xx - 20) ** 2 + (yy - 20) ** 2 < 36, 2.0, 0.5)
        g.run(t_end=3.0)
        self.assertLess(float(np.max(np.abs(g.h - g.h.T))), 1e-9)
        self.assertLess(float(np.max(np.abs(g.h - g.h[::-1, :]))), 1e-9)


class Conservation(unittest.TestCase):
    def test_closed_basin_slosh(self):
        z = np.linspace(0, 1.0, 60)[None, :] * np.ones((20, 1))
        act = np.ones(z.shape, bool)
        act[:, 0] = act[:, -1] = False
        act[0, :] = act[-1, :] = False
        g = sw.Grid(z, 2.0, act)
        g.set_level(0.8)
        g.h[:, :20] += 0.3 * act[:, :20]          # a slab that sloshes up the slope and back (wet / dry front moving)
        v0 = g.volume()
        g.run(t_end=120.0)
        self.assertAlmostEqual(g.volume(), v0, delta=1e-9 * v0)
        self.assertGreaterEqual(float(g.h.min()), 0.0)


class Flume(unittest.TestCase):
    def test_uniform_flow_is_manning(self):
        # a 20 m wide, 600 m long flume at S = 0.002: walls on the sides, inflow at the head, the tail held at normal depth
        dx, S, Q, w = 2.0, 0.002, 8.0, 20.0
        nx, ny = 300, 12
        x = (np.arange(nx) + 0.5) * dx
        z = (600.0 - x) * S
        z = np.repeat(z[None, :], ny, 0)
        act = np.zeros(z.shape, bool)
        act[1:11, :] = True                        # 10 cells x 2 m = 20 m wide
        g = sw.Grid(z, dx, act, n=0.035)
        dn = float(hy.normal_depth(Q, w, S))
        g.set_level(z + dn)
        head = np.zeros(z.shape, bool)
        head[:, :3] = True
        tail = np.zeros(z.shape, bool)
        tail[:, -3:] = True
        g.inflow(head, Q, (1.0, 0.0), Q / (w * dn))
        g.outflow(tail, float(z[0, -2]) + dn)
        res = g.run(t_end=3000.0, steady=1e-4, check_every=500, min_time=600.0)
        self.assertTrue(res['converged'], res)
        mid = g.h[1:11, 120:180]
        self.assertLess(abs(float(mid.mean()) - dn) / dn, 0.04, (float(mid.mean()), dn))
        u, _ = g.velocity()
        q_mid = float((g.hu[1:11, 150]).sum() * dx)
        self.assertLess(abs(q_mid - Q) / Q, 0.02, q_mid)
        self.assertTrue(np.all(u[1:11, 10:-10] > 0))   # all downstream


class Outlet(unittest.TestCase):
    def test_open_outlet_passes_the_flow_out(self):
        # the flume with only an open outlet at its end (no sink): the water leaves through it with its own momentum. A
        # zero-gradient outlet is passive (it holds no level), so it is paired with a stage in use; here: mass leaves, no
        # drawdown forms at the outlet, nothing goes negative
        dx, S, Q, w = 2.0, 0.002, 8.0, 20.0
        nx, ny = 300, 12
        x = (np.arange(nx) + 0.5) * dx
        z = np.repeat(((600.0 - x) * S)[None, :], ny, 0)
        act = np.zeros(z.shape, bool)
        act[1:11, :] = True
        g = sw.Grid(z, dx, act, n=0.035)
        dn = float(hy.normal_depth(Q, w, S))
        g.set_level(z + dn)
        head = np.zeros(z.shape, bool)
        head[:, :3] = True
        tail = np.zeros(z.shape, bool)
        tail[:, -1] = True
        g.inflow(head, Q, (1.0, 0.0), Q / (w * dn))
        self.assertEqual(g.open_outlet(tail, (1.0, 0.0)), 10)
        v0 = g.volume()
        g.run(t_end=2500.0)
        self.assertGreater(g.q_out_vol / g.t, 0.85 * Q)
        self.assertAlmostEqual(g.volume(), v0 + g.q_in_vol - g.q_out_vol, delta=1e-6 * v0)   # conserved through the outlet
        self.assertGreater(float(g.h[1:11, -2].mean()), 0.95 * dn)     # no drawdown into it
        self.assertGreaterEqual(float(g.h.min()), 0.0)


if __name__ == '__main__':
    unittest.main()
