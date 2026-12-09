"""Offline tests for water_surface.py (R-121, water and ground as one surface). Run:
    python -I tools/world/tests/test_water_surface.py
"""
import math
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import water_surface as wsf  # noqa: E402


def meander_valley(n=160, sp=10.0, amp=30.0, wave=400.0):
    """A valley falling 1 % along x whose floor meanders amp m about the middle (wave m long), sides rising 10 %."""
    xs = np.arange(n) * sp
    ys = np.arange(n) * sp
    mid = n * sp / 2
    yc = mid + amp * np.sin(2 * math.pi * xs / wave)
    H = 60.0 - 0.01 * xs[None, :] + 0.1 * np.abs(ys[:, None] - yc[None, :])
    return H.astype(np.float32), sp, yc


def straight_line(H, sp, n_pts=120, w=200.0):
    xs = np.linspace(30.0, (H.shape[1] - 4) * sp, n_pts)
    pts = np.stack([xs, np.full(n_pts, H.shape[0] * sp / 2)], 1)
    return dict(id=0, down=-1, kind='stream', sea=True, pts=pts, w=np.full(n_pts, w), s=np.linspace(2000.0, 0.0, n_pts),
                flow=np.tile([1.0, 0.0], (n_pts, 1)), tag=np.arange(n_pts))


class Routing(unittest.TestCase):
    def setUp(self):
        self.H, self.sp, self.yc = meander_valley()
        self.ln = straight_line(self.H, self.sp)
        self.pts0 = self.ln['pts'].copy()

    def floor_at(self, P):
        j = np.clip(np.round(P[:, 0] / self.sp).astype(int), 0, self.H.shape[1] - 1)
        return np.interp(P[:, 0], np.arange(self.H.shape[1]) * self.sp, self.yc), j

    def test_follows_the_valley_floor(self):
        yc0, _ = self.floor_at(self.pts0)
        before = float(np.mean(np.abs(self.pts0[:, 1] - yc0)))
        import rivers
        ok, mean_, max_ = wsf.route_line(self.ln, self.H, self.sp, (0.0, 0.0), lambda p, w: rivers.bed_along(self.H, self.sp, p, w))
        self.assertTrue(ok)
        P = self.ln['pts']
        yc1, _ = self.floor_at(P)
        after = float(np.mean(np.abs(P[:, 1] - yc1)))
        self.assertLess(after, 0.4 * before)          # the course follows the floor: off by ~19 m straight, much less routed
        self.assertTrue(np.allclose(P[0], self.pts0[0]) and np.allclose(P[-1], self.pts0[-1]))   # ends kept
        mid = self.H.shape[0] * self.sp / 2
        self.assertLess(float(np.max(np.abs(P[:, 1] - mid))), 100.0 + 1e-6)                    # inside the corridor

    def test_arrays_carried_over(self):
        import rivers
        wsf.route_line(self.ln, self.H, self.sp, (0.0, 0.0), lambda p, w: rivers.bed_along(self.H, self.sp, p, w))
        n = len(self.ln['pts'])
        for key in ('w', 's', 'flow', 'tag'):
            self.assertEqual(len(self.ln[key]), n, key)
        self.assertTrue(np.all(np.diff(self.ln['tag']) >= 0))           # order along the line kept
        self.assertTrue(np.all(np.diff(self.ln['s']) <= 1e-6))          # s still falls downstream
        self.assertAlmostEqual(float(np.hypot(*self.ln['flow'][n // 2])), 1.0, places=5)

    def test_smooth(self):
        import rivers
        wsf.route_line(self.ln, self.H, self.sp, (0.0, 0.0), lambda p, w: rivers.bed_along(self.H, self.sp, p, w))
        P = self.ln['pts']
        t = np.diff(P, axis=0)
        ang = np.arctan2(t[:, 1], t[:, 0])
        turn = np.abs((np.diff(ang) + math.pi) % (2 * math.pi) - math.pi)
        self.assertLess(float(np.degrees(turn.max())), 30.0)           # no grid zig-zag: under 30 deg between neighbours


class Levels(unittest.TestCase):
    """Step B: rapids up to 6 % instead of a staircase; every mouth comes down to the sea."""
    @staticmethod
    def valley_line(grade, n_pts=150, sp=10.0):
        import rivers
        n = 200
        xs = np.arange(n) * sp
        yy = np.abs(np.arange(n)[:, None] * sp - n * sp / 2)
        H = (200.0 - grade * xs[None, :] + np.maximum(0, yy - 20) * 0.1).astype(np.float32)
        x = np.linspace(20.0, (n - 3) * sp, n_pts)
        pts = np.stack([x, np.full(n_pts, n * sp / 2)], 1)
        bed = np.array([float(H[n // 2, int(round(v / sp))]) for v in x], np.float32)
        ln = dict(id=0, down=-1, pts=pts, w=np.full(n_pts, 120.0), nav=np.zeros(n_pts, bool), bed=bed, W=bed + 1.0, kind='stream',
                  sea=True, s=np.linspace(2000.0, 0.0, n_pts))
        return ln, sp, rivers

    def falls(self, grade, one):
        import water_slopes as ws
        ln, sp, rivers = self.valley_line(grade)
        cw = lambda wb, nav, wbt=None: float(np.clip(0.25 * wb, 12.0, 45.0))
        if one:
            wsf.levels([ln], sp, 0.0, cw, rivers.smooth, rivers.pava_down, log=lambda *_: None)
        else:
            ws.surface([ln], sp, 0.0, cw, rivers.smooth, rivers.pava_down, log=lambda *_: None)
        return ln

    def test_five_percent_valley_is_a_rapid_not_a_staircase(self):
        old = self.falls(0.05, False)
        new = self.falls(0.05, True)
        self.assertGreater(len(old['steps']), 3)          # (the 2 % cap: a staircase of falls)
        self.assertEqual(len(new['steps']), 0)            # (one sloped surface)
        self.assertGreater(int(np.sum(new['rapid'])), 50)  # (marked a rapid: steeper than 2 %)
        self.assertTrue(np.all(np.diff(new['W']) <= 1e-6))

    def test_mouth_comes_down_to_the_sea(self):
        sea = 26.9
        n = 40
        pts = np.stack([np.arange(n) * 12.5, np.zeros(n)], 1)
        nav = np.zeros(n, bool); nav[30:] = True
        W = np.full(n, 34.8, np.float32); W[30:] = sea
        ln = dict(pts=pts, nav=nav, W=W, slope=~nav)
        k = wsf.mouth_ramp(ln, sea)
        self.assertGreater(k, 0)
        Wn = np.asarray(ln['W'], np.float64)
        self.assertTrue(np.all(np.diff(Wn) <= 1e-6))
        self.assertLessEqual(float((Wn[:30] - sea).max() - (34.8 - sea)), 1e-6)
        grades = -np.diff(Wn[:31]) / 12.5
        self.assertLessEqual(float(grades.max()), wsf.RAPID_MAX[0] + 1e-6)   # never steeper than a rapid: no fall onto the sea
        self.assertAlmostEqual(float(Wn[29]), sea + wsf.RAPID_MAX[0] * 12.5, places=3)


class Ground(unittest.TestCase):
    """Step C: the ground shaped from the water (bed under every point whatever its level, banks under 45 deg, levees)."""
    sp = 12.5

    @staticmethod
    def cw(wb, nav, wbt=None):
        return 40.0 if nav else 20.0

    def line(self, W, nav, y=250.0, n=40):
        pts = np.stack([np.linspace(50.0, 450.0, n), np.full(n, y)], 1)
        return dict(id=0, pts=pts, w=np.full(n, 100.0), W=np.asarray(W, np.float32), nav=np.asarray(nav, bool),
                    slope=~np.asarray(nav, bool))

    def test_mouth_sill_is_cut_with_its_water(self):
        """rm89c3: line 5's last points at the sea's level over a 28.05 m sill (sea 26.9) -- the ground under them comes down."""
        sea, n = 26.9, 40
        H = np.full((41, 41), 28.05, np.float32)
        nav = np.zeros(n, bool); nav[20:] = True
        W = np.where(nav, sea, sea)                      # (all brought to the sea: none of them a sloped point)
        ln = self.line(W, nav)
        wsf.shape_ground([ln], H, self.sp, (0.0, 0.0), self.cw, log=lambda *_: None)
        i = int(round(250.0 / self.sp))
        for x in (100.0, 200.0, 300.0, 400.0):
            j = int(round(x / self.sp))
            self.assertLess(float(H[i, j]), sea - 1.0, x)    # water over the bed all the way: no dry sill

    def test_banks_never_over_45_degrees_by_water(self):
        H = np.full((41, 41), 60.0, np.float32)
        H[18:23, :] = 40.0                                # a sheer trench, 20 m walls
        ln = self.line(np.full(40, 41.0), np.zeros(40, bool))
        wsf.shape_ground([ln], H, self.sp, (0.0, 0.0), self.cw, log=lambda *_: None)
        col = H[:, 20].astype(np.float64)
        g = np.abs(np.diff(col)) / self.sp
        ys = (np.arange(40) + 0.5) * self.sp
        by = np.abs(ys - 250.0) <= 10.0 + 10.0 + self.sp  # within 10 m of the waterline (half 10 m)
        self.assertLessEqual(float(np.degrees(np.arctan(g[by].max()))), 45.0 + 0.5)
        self.assertLess(float(col[20]), 41.0)             # the bed under the water

    def test_levee_and_leak(self):
        H = np.full((41, 41), 50.0, np.float32)
        H[:21, :] = 40.5                                  # one side 0.5 m under the water, the other 4 m under
        H[21:, :] = 37.0
        ln = self.line(np.full(40, 41.0), np.zeros(40, bool))
        out = wsf.shape_ground([ln], H, self.sp, (0.0, 0.0), self.cw, log=lambda *_: None)
        self.assertGreater(out['levee'], 0)               # 0.5 m + freeboard: raised
        self.assertGreater(out['leak'], 0)                # 4 m under: left for the levels (step D)

    def test_bank_between_two_reaches_holds_the_higher(self):
        # (two parallel channels, 1.5 m apart in level: the ground between takes the upper one's water + freeboard, up to the levee limit)
        H = np.full((41, 41), 40.0, np.float32)
        hi = self.line(np.full(40, 40.0), np.zeros(40, bool), y=200.0)
        lo = self.line(np.full(40, 38.5), np.zeros(40, bool), y=250.0)
        lo['id'] = 1
        wsf.shape_ground([hi, lo], H, self.sp, (0.0, 0.0), self.cw, log=lambda *_: None)
        self.assertGreaterEqual(float(H[17:19, 20].max()), 40.0 + wsf.FREEBOARD[0] - 1e-6)     # y 212-225: off both channels

    def test_lock_untouched(self):
        H = np.full((41, 41), 30.0, np.float32)
        lock = np.zeros(H.shape, bool); lock[:, 15:18] = True
        H0 = H.copy()
        ln = self.line(np.full(40, 26.9), np.ones(40, bool))
        wsf.shape_ground([ln], H, self.sp, (0.0, 0.0), self.cw, lock=lock, log=lambda *_: None)
        self.assertTrue(np.array_equal(H[lock], H0[lock]))
        self.assertLess(float(H[20, 25]), 26.9)


class Lock(unittest.TestCase):
    """Settlements' own ground is never cut: a routed river must not move onto it (rm89 line 10, Pravend's harbour)."""

    def setUp(self):
        self.H, self.sp, self.yc = meander_valley()
        self.lock = np.zeros(self.H.shape, bool)
        for k in range(60, 80):                                   # a harbour block on the valley floor's own course, off the campaign line
            i = int(round(self.yc[k] / self.sp))
            self.lock[max(0, i - 2):i + 3, k] = True

    def route(self, lock):
        import rivers
        ln = straight_line(self.H, self.sp)
        before = wsf.on_lock(ln['pts'], lock, self.sp, (0.0, 0.0))
        wsf.route_line(ln, self.H, self.sp, (0.0, 0.0), lambda p, w: rivers.bed_along(self.H, self.sp, p, w), lock=lock)
        return ln, before

    def test_off_locked_ground(self):
        ln, before = self.route(self.lock)
        free, _ = self.route(None)
        self.assertGreater(wsf.on_lock(free['pts'], self.lock, self.sp, (0.0, 0.0)), 0)   # (routed with no lock it runs through the block)
        self.assertLessEqual(wsf.on_lock(ln['pts'], self.lock, self.sp, (0.0, 0.0)), before)

    def test_keeps_its_course_beside_a_port(self):
        import rivers
        ln = straight_line(self.H, self.sp)
        pts0 = ln['pts'].copy()
        port = (float(pts0[60][0]), float(pts0[60][1]) + 60.0)
        wsf.route_line(ln, self.H, self.sp, (0.0, 0.0), lambda p, w: rivers.bed_along(self.H, self.sp, p, w), ports=[port])
        P = np.asarray(ln['pts'])
        by = np.hypot(P[:, 0] - port[0], P[:, 1] - port[1]) < 250.0
        mid = self.H.shape[0] * self.sp / 2
        self.assertLessEqual(float(np.abs(P[by, 1] - mid).max()), 2.5 * self.sp)    # within two cells of the campaign line there

    def test_a_lock_across_the_whole_corridor_still_routes(self):
        wall = np.zeros(self.H.shape, bool)
        wall[:, 70:73] = True
        ln, before = self.route(wall)
        self.assertEqual(len(ln['pts']), len(ln['w']))
        self.assertGreater(before, 0)


class Taper(unittest.TestCase):
    def test_channel_eases_out_from_the_head(self):
        n = 100
        ln = dict(pts=np.stack([np.arange(n) * 10.0, np.zeros(n)], 1), wbt=np.full(n, 252.0), nav_keep=np.arange(n) >= 40)
        self.assertEqual(wsf.taper_heads([ln]), 1)
        w = ln['wbt']
        self.assertAlmostEqual(float(w[40]), wsf.TAPER_FROM[0], places=3)       # the river's own width at the head
        self.assertTrue(np.all(np.diff(w[40:]) >= -1e-9))                        # only ever widening
        self.assertAlmostEqual(float(w[71]), 252.0, places=3)                    # full 300 m down
        self.assertAlmostEqual(float(w[10]), 252.0, places=3)                    # the closed stretch's value untouched
        top = dict(pts=ln['pts'], wbt=np.full(n, 252.0), nav_keep=np.ones(n, bool))
        self.assertEqual(wsf.taper_heads([top]), 0)


class ShipChannel(unittest.TestCase):
    """A navigable stretch keeps the campaign's own course; only the closed runs above it are routed."""

    def test_navigable_points_stay_put(self):
        import rivers
        H, sp, _ = meander_valley()
        ln = straight_line(H, sp)
        n = len(ln['pts'])
        ln['nav_keep'] = np.arange(n) >= 80
        pts0, nav0 = ln['pts'].copy(), ln['nav_keep'].copy()
        ok, _, mx = wsf.route_line(ln, H, sp, (0.0, 0.0), lambda p, w: rivers.bed_along(H, sp, p, w))
        self.assertTrue(ok)
        self.assertTrue(np.allclose(ln['pts'][ln['nav_keep']], pts0[nav0]))            # the ship channel exactly where it was
        self.assertEqual(int(ln['nav_keep'].sum()), int(nav0.sum()))
        self.assertFalse(np.allclose(ln['pts'][:len(ln['pts']) - int(nav0.sum())].mean(0)[1], pts0[:80].mean(0)[1], atol=0.5))   # (the rest routed)
        self.assertTrue(np.all(np.diff(ln['tag']) >= 0))

    def test_fully_navigable_line_is_untouched(self):
        import rivers
        H, sp, _ = meander_valley()
        ln = straight_line(H, sp)
        ln['nav_keep'] = np.ones(len(ln['pts']), bool)
        before = ln['pts'].copy()
        ok, _, _ = wsf.route_line(ln, H, sp, (0.0, 0.0), lambda p, w: rivers.bed_along(H, sp, p, w))
        self.assertFalse(ok)
        self.assertTrue(np.array_equal(ln['pts'], before))


class Breach(unittest.TestCase):
    """No ponded valleys: a ridge across a river is cut, not flooded behind (rm89 line 5: 47 m water over a 29 m village)."""

    def line(self, bed, nav=None, mouth=False):
        n = len(bed)
        return dict(id=0, down=-1, pts=np.stack([np.arange(n) * 12.0, np.zeros(n)], 1), w=np.full(n, 120.0),
                    nav=np.zeros(n, bool) if nav is None else nav, bed=np.asarray(bed, np.float32), W=np.asarray(bed, np.float32) + 1,
                    kind='stream', sea=True, mouth=mouth, s=np.linspace(12.0 * n, 0.0, n))

    def levels(self, ln, sea=0.0):
        import rivers
        cw = lambda wb, nav, wbt=None: float(np.clip(0.25 * wb, 12.0, 45.0))
        wsf.levels([ln], 12.0, sea, cw, rivers.smooth, rivers.pava_down, log=lambda *_: None)
        return np.asarray(ln['W'], np.float64)

    def test_ridge_is_cut_not_ponded(self):
        bed = np.full(120, 30.0)
        bed[70:100] = 55.0                                        # a 25 m ridge below a level valley
        bed[100:] = 20.0
        ln = self.line(bed)
        W = self.levels(ln)
        self.assertLess(float(W[:70].max()), 33.0)                # the valley's water at its floor + 1 (the old fit: about 40)
        self.assertTrue(np.all(np.diff(W) <= 1e-6))
        self.assertTrue(np.array_equal(ln['bed'], np.asarray(bed, np.float32)))     # the natural floor is put back

    def test_navigable_ground_does_not_pull_the_river_up(self):
        bed = np.full(120, 30.0)
        bed[60:] = 50.0                                           # the navigable stretch's natural ground stands over the valley
        nav = np.zeros(120, bool)
        nav[80:] = True
        ln = self.line(bed, nav)
        W = self.levels(ln, 26.9)
        self.assertLess(float(W[:60].max()), 32.0)

    def test_ridge_over_the_budget_is_left(self):
        b = np.full(60, 30.0)
        b[30:40] = 100.0                                          # 70 m: deeper than BREACH_MAX
        out = wsf.breach(b)
        self.assertAlmostEqual(float((b - out).max()), wsf.BREACH_MAX[0], places=5)

    def test_coast_end_comes_down_to_the_sea(self):
        sea = 26.9
        ln = self.line(np.full(40, 27.7), mouth=True)             # rm89 line 2: 27.91 m to its last point, the sea beside it
        W = self.levels(ln, sea)
        self.assertAlmostEqual(float(W[-1]), sea, places=3)
        self.assertTrue(np.all(np.diff(W) <= 1e-6))


class KeepNavigation(unittest.TestCase):
    """Routing bends a river; it never changes what is navigable (rm89 line 5: the ridge's closed stretch 530 m on the campaign
    course, 464 m smoothed, the rule's limit 500 m)."""

    def setUp(self):
        import rivers
        self.rivers = rivers
        self.old = list(rivers.RIDGE_PASS), rivers.NAV_RELINK[0]
        rivers.RIDGE_PASS[:] = [10.0, 500.0]
        sp, n = 10.0, 160
        xs, ys = np.arange(n) * sp, np.arange(n) * sp
        mid = n * sp / 2
        crest = 20.0 + 11.0 * ((xs > 500) & (xs < 960))            # cut to the navigable bed 25 m, over the ridge 36 m (budget 28)
        self.H = (np.broadcast_to(crest[None, :], (n, n)) + 0.02 * np.abs(ys[:, None] - mid)).astype(np.float32)
        self.sp = sp
        m = 300
        x = np.linspace(30.0, (n - 4) * sp, m)
        wig = 20.0 * np.sin(x / 14.0)                              # the campaign line's zigzag: long along itself, short once smoothed
        pts = np.stack([x, mid + wig], 1)
        s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
        self.ln = dict(id=0, down=-1, kind='navigable', sea=True, mouth=True, pts=pts, w=np.full(m, 60.0), s=(s[-1] - s), flow=np.tile([1.0, 0.0], (m, 1)))

    def tearDown(self):
        self.rivers.RIDGE_PASS[:] = self.old[0]
        self.rivers.NAV_RELINK[0] = self.old[1]

    def plan(self, ln):
        self.rivers.plan([ln], self.H, self.sp, 0.0, [], budget=28.0, log=lambda *_: None)
        return np.asarray(ln['nav'], bool)

    def straight(self, ln):
        """(what smoothing did at rm89: the same course without the zigzag)"""
        m = len(ln['pts'])
        wsf.apply_course(ln, np.stack([np.linspace(30.0, 156 * self.sp, m), np.full(m, 80 * self.sp)], 1))

    def test_smoothing_alone_would_open_the_ridge(self):
        import copy
        a, b = copy.deepcopy(self.ln), copy.deepcopy(self.ln)
        self.assertFalse(self.plan(a)[0])                          # the zigzag's stretch is over 500 m: closed
        self.straight(b)
        self.assertTrue(self.plan(b)[0])                           # (the bug: shorter once smoothed, so the pass opens it)

    def test_kept_navigation_stands(self):
        import copy
        a, b = copy.deepcopy(self.ln), copy.deepcopy(self.ln)
        want = self.plan(a)
        wsf.keep_navigation([b], self.H, self.sp, 0.0, [], 28.0, log=lambda *_: None)
        ridges = len(self.rivers.RIDGES)
        self.straight(b)
        got = self.plan(b)
        self.assertTrue(np.array_equal(got, want))                 # (as many points, carried along the new course in order)
        self.assertEqual(len(self.rivers.RIDGES), ridges)
        W = np.asarray(b['W'])
        self.assertTrue(np.all(W[got] == 0.0))                     # navigable points at the sea


class Cache(unittest.TestCase):
    def test_second_plan_reuses_the_course(self):
        """The builder plans twice (before the roads, then for real) on slightly different heights; the course must match."""
        H, sp, _ = meander_valley()
        cache = {}
        a = straight_line(H, sp)
        b = straight_line(H, sp)
        wsf.route_lines([a], H, sp, (0.0, 0.0), log=lambda *_: None, cache=cache)
        H2 = H.copy()
        H2[:, 40:60] += 3.0                                   # (the roads laid in between)
        wsf.route_lines([b], H2, sp, (0.0, 0.0), log=lambda *_: None, cache=cache)
        self.assertTrue(np.allclose(a['pts'], b['pts']))


if __name__ == '__main__':
    unittest.main()
