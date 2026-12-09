"""Offline tests for water_slopes.py (R-50 stage 3): synthetic valleys, no game, no build. Run:
    python -I tools/world/tests/test_water_slopes.py
"""
import math
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import water_slopes as ws  # noqa: E402


def pava_down(y):
    vals, cnt = [], []
    for v in y:
        vals.append(float(v)); cnt.append(1)
        while len(vals) > 1 and vals[-2] < vals[-1]:
            v2, c2 = vals.pop(), cnt.pop()
            vals[-1] = (vals[-1] * cnt[-1] + v2 * c2) / (cnt[-1] + c2)
            cnt[-1] += c2
    return np.repeat(vals, cnt).astype(np.float32)


def smooth(y, n):
    if len(y) < 3 or n < 2:
        return y
    p = np.pad(y, (n // 2, n - 1 - n // 2), mode='edge')
    return np.convolve(p, np.ones(n) / n, mode='valid').astype(np.float32)


def cw(wb, nav, wbt=None):
    return float(np.clip(0.25 * wb, 12.0, 45.0))


class Staircase(unittest.TestCase):
    def test_gentle_unchanged(self):
        W = 100 - 0.01 * np.arange(50) * 10
        W2, st = ws.staircase(W, np.full(49, 10.0), 0.02, 1.0)
        np.testing.assert_allclose(W2, W, atol=1e-9)
        self.assertEqual(st, [])

    def test_cliff_is_one_fall(self):
        W = np.array([50, 50, 50, 30, 30, 30], float)       # a 20 m drop in one 12 m interval
        W2, st = ws.staircase(W, np.full(5, 12.0), 0.02, 1.0)
        self.assertEqual(len(st), 1)
        self.assertEqual(st[0][0], 2)
        self.assertAlmostEqual(st[0][1], 20.0, places=6)
        self.assertAlmostEqual(W2[-1], 30.0)

    def test_properties_random(self):
        rng = np.random.default_rng(3)
        for _ in range(200):
            n = int(rng.integers(3, 80))
            W = 200 - np.cumsum(np.abs(rng.normal(0, 1.0, n)) * rng.choice([0.02, 0.5, 3.0], n))
            seg = rng.uniform(5, 20, n - 1)
            W2, st = ws.staircase(W, seg, 0.02, 1.0)
            self.assertTrue(np.all(np.diff(W2) <= 1e-9), 'never rises downstream')
            self.assertAlmostEqual(W2[0], W[0]); self.assertAlmostEqual(W2[-1], W[-1], places=6)
            self.assertTrue(np.all(W2 >= W - 1e-9), 'never under the bed plan')
            ex = np.maximum(0, -np.diff(W) - 0.02 * seg)
            self.assertTrue(np.all(W2 - W <= max(ws.STEP_UNIT, ex.max()) + 1e-6))
            stepk = {k for k, _ in st}
            for k in range(n - 1):
                d = W2[k] - W2[k + 1]
                if k not in stepk:
                    # between steps: within the grade, or one release under STEP_MIN (a rapid)
                    self.assertLessEqual(d, 0.02 * seg[k] + 1.0 + 1e-6)
            for k, d in st:
                self.assertGreaterEqual(d, 1.0 - 1e-9)


def valley(n=200, sp=10.0, drop_at=None):
    """A straight valley along x (centre y = n*sp/2): the floor falling 1 % with an optional cliff, V sides at 10 %."""
    xs = np.arange(n) * sp
    floor = 60 - 0.01 * xs
    if drop_at is not None:
        floor = floor - np.where(xs > drop_at, 12.0, 0.0)
    yy = np.abs(np.arange(n)[:, None] * sp - n * sp / 2)
    H = floor[None, :] + np.maximum(0, yy - 20) * 0.1
    return H.astype(np.float32), sp


def line_on(H, sp, n_pts=150, w=120.0, x0=20.0, x1=None):
    xs = np.linspace(x0, (H.shape[1] - 3) * sp if x1 is None else x1, n_pts)
    pts = np.stack([xs, np.full(n_pts, H.shape[0] * sp / 2)], -1)
    bed = np.array([float(ws.ground_at(H, sp, (0, 0), x, y)) for x, y in pts])
    return dict(id=0, down=-1, pts=pts, w=np.full(n_pts, w), nav=np.zeros(n_pts, bool), bed=bed.astype(np.float32),
                W=(bed + 1.0).astype(np.float32), kind='stream', sea=True)


class Surface(unittest.TestCase):
    def test_slope_and_fall(self):
        H, sp = valley(drop_at=900.0)
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        W = np.asarray(ln['W'], float)
        self.assertTrue(np.all(np.diff(W) <= 1e-6))
        self.assertTrue(ln['slope'].all())
        big = [d for _, d in ln['steps'] if d >= 8]
        self.assertEqual(len(big), 1, ln['steps'])          # the 12 m cliff: one fall
        self.assertGreater(big[0], 10.0)

    def test_narrow_kept(self):
        H, sp = valley()
        ln = line_on(H, sp, w=40.0)                          # 0.25 x 40 = 12 m channel < MIN_WIDTH
        W0 = ln['W'].copy()
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        self.assertFalse(ln['slope'].any())
        np.testing.assert_array_equal(ln['W'], W0)

    def test_nav_stays_sea(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ln['nav'][100:] = True
        ln['W'][100:] = 5.0
        ws.surface([ln], sp, 5.0, cw, smooth, pava_down, log=lambda *_: None)
        self.assertTrue(np.all(ln['W'][100:] == 5.0))
        self.assertFalse(ln['slope'][100:].any())


class Ribbons(unittest.TestCase):
    def setUp(self):
        self.H, self.sp = valley(drop_at=900.0)
        self.ln = line_on(self.H, self.sp)
        ws.surface([self.ln], self.sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        # carve the channel to W - 2 so the water stands in it (the builder's carve does this)
        for (x, y), W in zip(self.ln['pts'], self.ln['W']):
            j, i = int(round(x / self.sp)), int(round(y / self.sp))
            self.H[i - 2:i + 3, max(0, j - 1):j + 2] = np.minimum(self.H[i - 2:i + 3, max(0, j - 1):j + 2], W - 2.0)
        self.secs = ws.sections([self.ln], self.H, self.sp, (0, 0), cw)

    def test_sections_level_across_and_buried(self):
        self.assertTrue(self.secs)
        for s in self.secs:
            if s['miss']:
                continue
            for ex, ey in ((s['lx'], s['ly']), (s['rx'], s['ry'])):
                # buried: at least over the water (a levee's LEVEE_FREE), BURY where the bank rises that far within BURY_MORE
                self.assertGreaterEqual(float(ws.ground_at(self.H, self.sp, (0, 0), ex, ey)), s['W'] + ws.LEVEE_FREE - 1e-3)
        falls = [(a, b) for a, b in zip(self.secs, self.secs[1:]) if a['fall']]
        self.assertTrue(any(a['W'] - b['W'] > 8 for a, b in falls))
        for a, b in falls:
            self.assertAlmostEqual(math.hypot(b['x'] - a['x'], b['y'] - a['y']), ws.FALL_FACE, places=3)

    def test_level_grid_matches_sections(self):
        S = ws.level_grid(self.secs, self.H.shape, self.sp, (0, 0))
        for a, b in zip(self.secs, self.secs[1:]):
            if a['fall'] or a['reach'] != b['reach']:
                continue
            # a grid vertex inside the quad's middle carries the ribbon's level there
            mx, my = (a['x'] + b['x']) / 2, (a['y'] + b['y']) / 2
            j, i = int(round(mx / self.sp)), int(round(my / self.sp))
            if np.isfinite(S[i, j]):
                self.assertLessEqual(S[i, j], max(a['W'], b['W']) + 0.02)
                self.assertGreaterEqual(S[i, j], min(a['W'], b['W']) - 0.02)

    def test_props(self):
        props = ws.falls_props(self.secs)
        kinds = [p[0] for p in props]
        self.assertIn('waterfall', kinds)
        self.assertIn('sound', kinds)
        wf = [p for p in props if p[0] == 'waterfall'][0]
        self.assertGreater(wf[5], 8 / ws.WATERFALL_H - 1e-6)

    def test_file_round_trip(self):
        import tempfile
        p = os.path.join(tempfile.mkdtemp(), 'r.tsv')
        ws.write(p, self.secs)
        back = ws.read(p)
        self.assertEqual(len(back), len(self.secs))
        self.assertAlmostEqual(back[5]['W'], self.secs[5]['W'], places=3)


class BankRule(unittest.TestCase):
    def test_levee_then_lower(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        # a gap in the left bank: the ground beside the channel 2 m under the water for 200 m (a levee fixes it)
        y0 = H.shape[0] // 2
        H[y0 + 3:, 60:80] = np.minimum(H[y0 + 3:, 60:80], H[y0, 60:80][None, :] - 1.0)   # (the water ~1 m over the floor: 2 m under it)
        r = ws.bank_fix([ln], H, sp, (0, 0), cw, log=lambda *_: None)
        self.assertGreater(r['levees'], 0)
        secs = ws.sections([ln], H, sp, (0, 0), cw)
        self.assertEqual(sum(1 for s in secs if s['miss'] & 3), 0)     # (the sides; this valley's ends are open by construction)

    def test_recut_keeps_lock(self):
        """the hybrid lane's review: recut never cuts a locked vertex (a ford's causeway, a settlement's ground)."""
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        ln['W'] = (np.asarray(ln['W']) - 3.0).astype(np.float32)        # a lowered level wants the bed recut
        lock = np.zeros(H.shape, bool)
        y0 = H.shape[0] // 2
        lock[y0 - 3:y0 + 4, 90:96] = True                                 # a road across the channel
        H0 = H.copy()
        n = ws.recut([ln], H, sp, (0, 0), cw, lock=lock)
        self.assertGreater(n, 0)
        np.testing.assert_array_equal(H[lock], H0[lock])
        self.assertTrue((H[~lock] < H0[~lock] - 0.01).any())

    def test_no_levee_under_a_deck(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        y0 = H.shape[0] // 2
        H[y0 + 3:, 60:80] = np.minimum(H[y0 + 3:, 60:80], H[y0, 60:80][None, :] - 1.0)
        decks = ws.deck_mask(H.shape, sp, [((700.0, (y0 - 6) * sp), (700.0, (y0 + 12) * sp))])
        H0 = H.copy()
        ws.bank_fix([ln], H, sp, (0, 0), cw, road=decks, log=lambda *_: None)
        np.testing.assert_array_equal(H[decks & (H0 < H0.max())], H0[decks & (H0 < H0.max())])

    def test_nonzero_origin_same_answers(self):
        """the hybrid lane: a window build has cx0, cy0 != 0 (Sargot's 11396, 16280). The river points are world metres, the grid
        and the deck spans grid-local: the same valley at origin 0 and at (11396, 16280) gives the same levels, sections
        (shifted) and the same deck protection."""
        O = (11396.0, 16280.0)
        out = []
        for org in ((0.0, 0.0), O):
            H, sp = valley()
            ln = line_on(H, sp)
            ln['pts'] = ln['pts'] + np.array(org)
            ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
            y0 = H.shape[0] // 2
            H[y0 + 3:, 60:80] = np.minimum(H[y0 + 3:, 60:80], H[y0, 60:80][None, :] - 1.0)
            decks = ws.deck_mask(H.shape, sp, [((700.0, (y0 - 6) * sp), (700.0, (y0 + 12) * sp))])   # grid-local, as bridges.py
            self.assertGreater(int(decks.sum()), 0)
            H0 = H.copy()
            r = ws.bank_fix([ln], H, sp, org, cw, road=decks, log=lambda *_: None)
            ws.recut([ln], H, sp, org, cw)
            secs = ws.sections([ln], H, sp, org, cw)
            self.assertTrue(np.all(H[decks] <= H0[decks] + 1e-6), 'no levee raised under the deck (the recut may lower the bed)')
            out.append((np.asarray(ln['W']).copy(), H.copy(), [(s['x'] - org[0], s['y'] - org[1], s['W'], s['lx'] - org[0]) for s in secs], r['levees']))
        np.testing.assert_allclose(out[0][0], out[1][0], atol=1e-4)
        np.testing.assert_allclose(out[0][1], out[1][1], atol=1e-4)
        self.assertEqual(out[0][3], out[1][3])
        np.testing.assert_allclose(np.array(out[0][2]), np.array(out[1][2]), atol=1e-2)

    def test_lock_lowers(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        y0 = H.shape[0] // 2
        k = 70
        Wk = float(ln['W'][k])
        H[y0 + 3:, 60:80] = np.minimum(H[y0 + 3:, 60:80], Wk - 2.0)
        lock = np.zeros(H.shape, bool); lock[y0 + 3:, 60:80] = True
        W0 = ln['W'].copy()
        r = ws.bank_fix([ln], H, sp, (0, 0), cw, lock=lock, log=lambda *_: None)
        self.assertEqual(r['levees'], 0)
        self.assertGreater(r['lowered'], 0)
        self.assertTrue(np.all(np.diff(ln['W']) <= 1e-6))
        self.assertTrue(np.all(ln['W'] <= W0 + 1e-6))


class UplandLevees(unittest.TestCase):
    """The bank rule's levee half on --river-upland reaches (S5 split, 2026-11-15): levees at most 3 m, never lowered, the rest listed."""
    def flat(self, gap):
        H, sp = valley()
        ln = line_on(H, sp)
        ln['kind'] = 'navigable'
        ln['up'] = np.ones(len(ln['pts']), bool)
        ln['W'] = np.full(len(ln['pts']), float(ln['bed'][-1]) + 1.0, np.float32)    # one flat reach at its lowest point's level
        y0 = H.shape[0] // 2
        Wf = float(ln['W'][0])
        H[y0 - 1:y0 + 2, :] = Wf - 3.5                                   # (the carved channel, 10 m each side of the line)
        H[y0 + 2:, 60:80] = np.minimum(H[y0 + 2:, 60:80], Wf - gap)       # (a hollow beside it on one side)
        return H, sp, ln

    def test_small_gap_levee(self):
        H, sp, ln = self.flat(2.0)
        W0 = ln['W'].copy()
        r = ws.upland_levees([ln], H, sp, (0, 0), cw, ws.water_index([ln], cw), log=lambda *_: None)
        self.assertGreater(r['upland_levees'], 0)
        self.assertEqual(len([o for o in r['upland_open'] if 60 * sp <= o[0] <= 80 * sp]), 0)
        self.assertTrue(np.array_equal(ln['W'], W0))          # never lowered

    def test_deep_gap_listed(self):
        H, sp, ln = self.flat(8.0)
        W0 = ln['W'].copy(); H0 = H.copy()
        y0 = H.shape[0] // 2
        r = ws.upland_levees([ln], H, sp, (0, 0), cw, ws.water_index([ln], cw), log=lambda *_: None)
        self.assertGreater(len([o for o in r['upland_open'] if 60 * sp <= o[0] <= 80 * sp and o[3] == 'deep']), 0)
        self.assertTrue(np.array_equal(H[y0 + 2:, 62:78], H0[y0 + 2:, 62:78]))   # (no part-levee in the hollow)
        self.assertTrue(np.array_equal(ln['W'], W0))

    def test_off_without_up(self):
        H, sp = valley()
        ln = line_on(H, sp); H0 = H.copy()
        r = ws.upland_levees([ln], H, sp, (0, 0), cw, ws.water_index([ln], cw), log=lambda *_: None)
        self.assertEqual((r['upland_levees'], len(r['upland_open'])), (0, 0))
        self.assertTrue(np.array_equal(H, H0))


class ReplayRules(unittest.TestCase):
    """The rules the second Sargot replay (11-14, evening) added: steep metre drops are falls, a recut stops at a run's end, a
    head inside a deeper channel starts where it leaves it, a head under higher water falls into it, side-by-side levels
    get the step bit."""

    def test_steep_metre_is_a_fall(self):
        self.assertTrue(ws.is_fall(1.15, 12.7, 0.02, 1.0))       # the replay's rapid: 9 %
        self.assertFalse(ws.is_fall(1.15, 60.0, 0.02, 1.0))      # the same drop over 60 m: 1.9 %, a slope
        self.assertFalse(ws.is_fall(0.9, 5.0, 0.02, 1.0))        # under a metre: a ramp
        self.assertEqual(ws.refalls(dict(W=np.array([60.0, 59.47, 58.32, 58.32], np.float32), pts=np.stack([np.arange(4) * 12.7, np.zeros(4)], -1),
                                         slope=np.ones(4, bool)))[0][0], 1)

    def test_recut_stops_at_the_end(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        ln['slope'][70:] = False                                  # the run ends at point 69
        ln['W'] = (np.asarray(ln['W']) - 3.0).astype(np.float32)
        H0 = H.copy()
        ws.recut([ln], H, sp, (0, 0), cw)
        xe = float(ln['pts'][69][0])
        ahead = (np.arange(H.shape[1]) * sp > xe + 1.0)[None, :].repeat(H.shape[0], 0)
        np.testing.assert_array_equal(H[ahead], H0[ahead])
        self.assertTrue((H[~ahead] < H0[~ahead] - 0.01).any())

    def test_head_inside_a_deeper_channel(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        y0 = H.shape[0] // 2
        # another line's deep channel under the first 8 points (a sea channel the line starts in)
        x8 = float(ln['pts'][8][0])
        H[:, :int(x8 / sp)] = np.minimum(H[:, :int(x8 / sp)], float(ln['W'][0]) - 12.0)
        other = dict(id=1, down=-1, pts=np.stack([np.arange(0, x8, 10.0), np.full(len(np.arange(0, x8, 10.0)), y0 * sp)], -1),
                     w=np.full(len(np.arange(0, x8, 10.0)), 200.0), nav=np.zeros(len(np.arange(0, x8, 10.0)), bool),
                     W=np.full(len(np.arange(0, x8, 10.0)), float(ln['W'][0]) - 11.0, np.float32))
        secs = ws.sections([ln, other], H, sp, (0, 0), cw)
        self.assertTrue(secs)
        self.assertGreaterEqual(min(s['k'] for s in secs), 8)

    def test_head_under_higher_water_falls(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        W = np.asarray(ln['W'], np.float64)
        W[:40] = W[40] + 4.0                                      # a pool above (today's fill draws it), 4 m over the head
        ln['W'] = W.astype(np.float32)
        ln['slope'][:40] = False
        ln['steps'] = []
        secs = ws.sections([ln], H, sp, (0, 0), cw)
        self.assertEqual(secs[0]['fall'], 1)
        self.assertAlmostEqual(secs[0]['W'] - secs[1]['W'], 4.0, places=3)
        self.assertEqual(secs[0]['miss'] & 4, 0)

    def test_lateral_fall_step_bits(self):
        import water_field as wf
        n = 32

        def rib(reach, y, W):
            return [dict(reach=reach, x=x, y=y, W=W, lx=x, ly=y + 10.0, rx=x, ry=y - 10.0, fall=0) for x in np.arange(10.0, 250.0, 12.0)]
        ribs = rib(0, 110.0, 30.0) + rib(1, 130.0, 25.0)             # side by side, 5 m apart in level, touching at y 120
        lev_cell = np.full((n, n), np.nan, np.float32)
        lev = np.full((n + 1, n + 1), np.nan, np.float32)
        step = wf.ribbons_into(ribs, lev_cell, lev, n)
        self.assertGreater(wf.ribbons_into.lateral, 0)
        rows = set(np.nonzero(step)[0].tolist())
        self.assertTrue(rows & {14, 15}, rows)                    # the cells along y 112-128
        self.assertFalse(rows & {0, 1, 2, 3, 4, 30, 31})


class RiverPorts(unittest.TestCase):
    """cwe_naval_hww, 11-15: Rhotae's port levelled onto a sloped point, then the bank rule lowered the river under it."""
    def setup(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        y0 = H.shape[0] // 2
        Wk = float(ln['W'][70])
        H[y0 + 3:, 60:80] = np.minimum(H[y0 + 3:, 60:80], Wk - 4.0)     # (too deep for a 3 m levee, within the 8 m lowering)
        return H, sp, ln

    def test_bank_rule_lowers_without_a_pin(self):
        H, sp, ln = self.setup()
        W0 = ln['W'].copy()
        r = ws.bank_fix([ln], H, sp, (0, 0), cw, log=lambda *_: None)
        self.assertGreater(r['lowered'], 0)
        self.assertLess(float(ln['W'][62]), float(W0[62]) - 0.5)

    def test_pin_holds_the_port_level(self):
        H, sp, ln = self.setup()
        ln['pins'] = [62]
        W0 = ln['W'].copy()
        r = ws.bank_fix([ln], H, sp, (0, 0), cw, log=lambda *_: None)
        self.assertAlmostEqual(float(ln['W'][62]), float(W0[62]), places=4)
        self.assertTrue(any(h[3] == 'port' for h in r['held']))
        self.assertTrue(np.all(np.diff(ln['W']) <= 1e-6))


class TributaryCaps(unittest.TestCase):
    """cwe_naval_hw2's tour, reach 190: a tributary joining far down capped the trunk from its head, 62 m under its bed."""
    def test_cap_only_below_the_junction(self):
        H, sp = valley()
        tr = line_on(H, sp)
        n = len(tr['pts'])
        def trib(i, k, W):
            p = tr['pts'][k]
            pts = np.array([[p[0], p[1] + 60.0], [p[0], p[1] + 5.0]])
            return dict(id=i, down=0, pts=pts, w=np.full(2, 10.0), nav=np.zeros(2, bool), bed=np.full(2, W - 1.0, np.float32),
                        W=np.full(2, W, np.float32), kind='stream', sea=True)
        k_low = 120
        low = float(tr['bed'][k_low]) + 0.5            # (within a step under the trunk's own bed + 1)
        lines = [trib(1, 0, float(tr['bed'][0]) + 20.0), trib(2, k_low, low), tr]
        ws.surface(lines, sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        W = np.asarray(tr['W'], np.float64)
        self.assertGreater(W[0], float(tr['bed'][0]) - 2.0)          # the head follows its own bed
        self.assertTrue(np.all(W[k_low:] <= low + ws.STEP_UNIT + 1e-3))   # below the junction, capped (the staircase may hold up to STEP_UNIT)
        self.assertTrue(np.all(np.diff(W) <= 1e-6))

    def test_buried_tributary_does_not_cap(self):
        """hw2's line 291: a narrow tributary left at the plan's level 32 m under its bed must not drag the trunk under ground."""
        H, sp = valley()
        tr = line_on(H, sp)
        k = 60
        p = tr['pts'][k]
        lowW = float(tr['bed'][k]) - 30.0
        t = dict(id=2, down=0, pts=np.array([[p[0], p[1] + 60.0], [p[0], p[1]]]), w=np.full(2, 10.0), nav=np.zeros(2, bool),
                 bed=np.full(2, float(tr['bed'][k]), np.float32), W=np.full(2, lowW, np.float32), kind='stream', sea=True)
        ws.surface([t, tr], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        W = np.asarray(tr['W'], np.float64)
        bed = np.asarray(tr['bed'], np.float64)
        self.assertTrue(np.all(W[k:k + 40] > bed[k:k + 40] - 2.0))   # the trunk keeps to its bed past the junction


class SeaJoins(unittest.TestCase):
    """cwe_naval_hww's field gate, 11-15: a line's last point into a navigable trunk is the sea's water (a ramp, not a lip)."""
    def test_end_into_navigable_trunk(self):
        a = dict(id=1, down=2, pts=np.array([[0.0, 0.0], [10.0, 0.0]]), W=np.array([27.5, 27.4]), nav=np.zeros(2, bool))
        b = dict(id=2, down=-1, pts=np.array([[12.0, 0.0], [20.0, 0.0]]), W=np.array([26.9, 26.9]), nav=np.ones(2, bool))
        nxt, to_sea = ws.next_water(a, 1, {1: a, 2: b}, 26.9)
        self.assertTrue(to_sea)
        self.assertAlmostEqual(nxt, 26.9)

    def test_run_ramps_to_the_sea_itself(self):
        """cwe_naval_hw2, 11-15: a sloped run ending 0.6 m over the sea before a navigable stretch ramps to the sea's level."""
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        sea = float(ln['W'][-10]) - 0.6
        W = np.asarray(ln['W'], np.float32).copy(); W[-9:] = sea; ln['W'] = np.minimum(W, W[0])
        ln['nav'] = np.asarray(ln['nav']).copy(); ln['nav'][-9:] = True
        ln['slope'] = np.asarray(ln['slope']).copy(); ln['slope'][-9:] = False
        secs = ws.sections([ln], H, sp, (0, 0), cw, sea=sea)
        self.assertTrue(secs)
        self.assertAlmostEqual(secs[-1]['W'], sea, places=3)

    def test_sea_level_water_is_not_the_fills(self):
        """cwe_naval_hw2's tour, line 221's mouth: points brought down to the sea went to the fill and were drawn as 26.9 m
        rectangles beside the sea. With sea given, unsloped leaves water within SEA_ABOVE of the sea out; higher water stays."""
        Wl = np.full((6, 6), np.nan, np.float32)
        Wl[1:3, 1:3] = 26.9
        Wl[3:5, 3:5] = 30.0
        out = ws.unsloped(Wl, [], 10.0, (0.0, 0.0), cw, sea=26.9)
        self.assertFalse(np.isfinite(out[1:3, 1:3]).any())
        self.assertTrue(np.isfinite(out[3:5, 3:5]).all())
        self.assertTrue(np.isfinite(ws.unsloped(Wl, [], 10.0, (0.0, 0.0), cw)[1:3, 1:3]).all())   # (no sea: as before)

    def test_coast_end_ramps_to_the_sea(self):
        """cwe_naval_hw3, lines 161 and 450-452: a line ending at the coast with no next water, 0.3-0.5 m over the sea."""
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        sea = float(ln['W'][-1]) - 0.4
        secs = ws.sections([ln], H, sp, (0, 0), cw, sea=sea)
        self.assertTrue(secs)
        self.assertAlmostEqual(secs[-1]['W'], sea, places=3)

    def test_end_into_upper_trunk(self):
        a = dict(id=1, down=2, pts=np.array([[0.0, 0.0], [10.0, 0.0]]), W=np.array([31.0, 30.5]), nav=np.zeros(2, bool))
        b = dict(id=2, down=-1, pts=np.array([[12.0, 0.0], [20.0, 0.0]]), W=np.array([30.0, 29.0]), nav=np.zeros(2, bool))
        self.assertFalse(ws.next_water(a, 1, {1: a, 2: b}, 26.9)[1])


class BankCutAddsUp(unittest.TestCase):
    """The whole-map trace, 11-16: lowerings of at most BANK_CUT each added up over points and passes (k56-k96 of line 221 went
    23 m down, 16 m under their bed). No point ends more than BANK_CUT under its level before the bank rule."""
    def test_total_lowering_capped(self):
        H, sp = valley()
        ln = line_on(H, sp)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        y0 = H.shape[0] // 2
        W0 = np.asarray(ln['W'], np.float64).copy()
        Wk = float(ln['W'][50])
        H[y0 + 3:, 60:75] = np.minimum(H[y0 + 3:, 60:75], Wk - 6.0)     # (a first hollow: a 6 m lowering)
        H[y0 + 3:, 75:95] = np.minimum(H[y0 + 3:, 75:95], Wk - 13.0)    # (a second, deeper: another 7 m on top)
        ws.bank_fix([ln], H, sp, (0, 0), cw, log=lambda *_: None)
        self.assertLessEqual(float((W0 - np.asarray(ln['W'], np.float64)).max()), ws.BANK_CUT + 1e-3)
        self.assertNotIn('_W0', ln)

    def test_down_to_the_sea_is_allowed(self):
        """rm89g, 11-21: a river's approach to the sea planned 34.8 m over ground at 22-28 m hung at 29.6 m; a lowering that
        brings the water to within a step of the sea is not capped at BANK_CUT."""
        ln = dict(_W0=np.array([34.8, 34.8, 34.8]))
        W = np.array([34.8, 34.8, 34.8])
        self.assertTrue(ws.cut_too_deep(ln, W, 0, 26.0))                  # (no sea given: the 8.8 m cut is capped)
        self.assertFalse(ws.cut_too_deep(ln, W, 0, 26.0, sea=26.9))       # (down to the sea: allowed)
        self.assertTrue(ws.cut_too_deep(ln, W, 0, 26.0, sea=20.0))        # (far over the sea: still capped)


class FieldJunctions(unittest.TestCase):
    """cwe_naval_hw3's field gate, 11-16: one reach's edge vertex in a cell whose four corners are all a neighbour's water at
    another level (a tributary's 37.36 m over the trunk's 34.82 m). The lower water stands there and the cell is an overlap."""
    def test_lower_water_at_a_missed_junction(self):
        import water_field as wf
        sp = 10.0
        H = np.full((31, 31), 5.0, np.float32)
        def sec(reach, x, W, yl, yr):
            return dict(reach=reach, line=reach, k=int(x), x=x, y=(yl + yr) / 2, W=W, lx=x, ly=yl, rx=x, ry=yr, fall=0, miss=0,
                        speed=0.0, foam=0.0)
        B = [sec(1, x, 12.0, 100.0, 50.0) for x in (20.0, 100.0, 180.0)]         # the higher reach, y 50-100
        A = [sec(0, x, 10.0, 63.5, 62.5) for x in (20.0, 100.0, 180.0)]          # the lower reach's thin edge inside it
        field = wf.build(H, sp, 0.0, [], lambda X, Y: np.zeros(X.shape, bool), 300.0, log=lambda *_: None, ribbons=A + B)
        rd = wf.Reader(wf.encode(field, 0.0, 0.0))
        c, v = rd.at(100.0, 63.5)
        self.assertAlmostEqual(v, 10.0, places=2)
        self.assertTrue(field['rib_overlap'][7:9, 12:14].any())


class GradedBanks(unittest.TestCase):
    """--river-graded-banks (R-121): from the water's edge the bank climbs at once and keeps climbing -- no 1 m step, no flat
    shelf (the user's river mouth: water ending over flat ground). Off: the profile as before."""
    def test_profile(self):
        import rivers
        d = np.arange(0.0, 200.0, 1.0)
        half, bed, wat = 20.0, 31.0, 34.8
        old = rivers.GRADED[0]
        try:
            rivers.GRADED[0] = False
            fw, fr = 40.0, 2.0
            z0 = rivers.bank_z(d, half, bed, wat, wat + rivers.BANK_H, fw, fr)
            rivers.GRADED[0] = True
            z1 = rivers.bank_z(d, half, bed, wat, wat + rivers.BANK_H, fw, fr)
        finally:
            rivers.GRADED[0] = old
        self.assertAlmostEqual(float(z1[20]), wat, places=3)                    # the water's edge at half
        past = z1[21:]
        self.assertTrue(np.all(np.diff(past) > 0.1))                            # climbs every metre: no shelf
        self.assertGreater(float(z1[20 + 12]), wat + 1.5)                       # 1.5 m over the water within ~12 m: edges go under
        self.assertTrue(np.any(np.abs(np.diff(z0[31:71])) < 0.06))             # (the old profile's shelf, for contrast)
        self.assertTrue(np.array_equal(z1[:20], z0[:20]))                       # the channel itself unchanged


class FillNeighbourWater(unittest.TestCase):
    """water_fill.EXTRA_OTHERS: a fill body ending against ribbon water within STEP_OK steps onto it instead of spilling."""
    def run_fill(self, extra):
        import water_fill as wfl
        sp = 10.0
        H = np.full((40, 40), 12.0, np.float32)
        H[17:23, 5:20] = 5.0                     # the port's channel (a fill body at 8 m)
        H[17:23, 20:35] = 4.0                    # the river's channel beside it, drawn by ribbons (no body)
        Wl = np.full(H.shape, np.nan, np.float32)
        Wl[18:22, 6:19] = 8.0
        bodies = wfl.river_bodies(Wl, sp)
        old = wfl.EXTRA_OTHERS[0]
        try:
            if extra:
                X = np.full(H.shape, np.nan, np.float32); X[17:23, 20:35] = 7.0
                wfl.EXTRA_OTHERS[0] = X
            planes, _, kept = wfl.fill(H.copy(), sp, bodies, log=lambda *_: None)
        finally:
            wfl.EXTRA_OTHERS[0] = old
        return planes

    def test_spills_without(self):
        self.assertFalse(any(abs(p[4] - 8.0) < 0.01 for p in self.run_fill(False)))

    def test_steps_onto_ribbon_water(self):
        planes = self.run_fill(True)
        self.assertTrue(planes and all(abs(p[4] - 8.0) < 0.01 for p in planes))

    def test_no_plane_over_the_ribbon(self):
        """cwe_naval_hww's field gate, 11-15: a body's corridor (its seeds + 1 vertex) reached into the ribbon channel and its plane
        stood 1.2-2.5 m over the ribbon. Seeds up to column 19, the ribbon from column 20 (x 200 m): no plane past x 200."""
        import water_fill as wfl
        sp = 10.0
        H = np.full((40, 40), 12.0, np.float32)
        H[17:23, 5:20] = 5.0
        H[17:23, 20:35] = 4.0
        Wl = np.full(H.shape, np.nan, np.float32)
        Wl[18:22, 6:20] = 8.0
        bodies = wfl.river_bodies(Wl, sp)
        old = wfl.EXTRA_OTHERS[0]
        try:
            X = np.full(H.shape, np.nan, np.float32); X[17:23, 20:35] = 7.0
            wfl.EXTRA_OTHERS[0] = X
            planes, _, _ = wfl.fill(H.copy(), sp, bodies, log=lambda *_: None)
        finally:
            wfl.EXTRA_OTHERS[0] = old
        self.assertTrue(planes)
        self.assertLessEqual(max(cx + sx / 2 for cx, cy, sx, sy, z in planes), 19 * sp + 1e-6)


class FieldV2(unittest.TestCase):
    """water_field.py's v2 path on a synthetic sloped river with a fall."""

    @classmethod
    def setUpClass(cls):
        import water_field as wf
        cls.wf = wf
        H, sp = valley(n=129, sp=8.0, drop_at=500.0)        # 1024 m: one field tile row of 4 x 4 tiles
        ln = line_on(H, sp, n_pts=90, x0=80.0, x1=940.0)
        ws.surface([ln], sp, 0.0, cw, smooth, pava_down, log=lambda *_: None)
        for (x, y), W in zip(ln['pts'], ln['W']):
            j, i = int(round(x / sp)), int(round(y / sp))
            H[i - 2:i + 3, max(0, j - 1):j + 2] = np.minimum(H[i - 2:i + 3, max(0, j - 1):j + 2], W - 2.0)
        # the channel's ends closed by their banks, as the carve's profile closes them (a source's bowl, a dam at the far end)
        j0, j1 = int(ln['pts'][0][0] / sp) - 2, int(ln['pts'][-1][0] / sp) + 3
        H[:, :max(0, j0)] = np.maximum(H[:, :max(0, j0)], float(ln['W'][0]) + 3.0)
        H[:, j1:] = np.maximum(H[:, j1:], float(ln['W'][-1]) + 3.0)
        cls.H, cls.sp, cls.ln = H, sp, ln
        cls.secs = ws.sections([ln], H, sp, (0, 0), cw)
        size = (H.shape[0] - 1) * sp
        cls.field = wf.build(H, sp, 0.0, [], lambda X, Y: np.zeros(X.shape, bool), size, log=lambda *_: None, ribbons=cls.secs)
        cls.data = wf.encode(cls.field)

    def test_gates_pass(self):
        ok, lines, vec = self.wf.gates(self.field, self.data, self.H, self.sp, [], n_vec=2000, log=lambda *_: None)
        self.assertTrue(ok, '\n'.join(lines))
        self.assertTrue(any('drawn ribbons' in l and l.startswith('PASS') for l in lines), lines)
        self.assertTrue(any('never rises' in l and l.startswith('PASS') for l in lines), lines)

    def test_step_bits_at_the_fall_only(self):
        st = self.field['step']
        self.assertGreater(int(st.sum()), 0)
        cols = np.nonzero(st.any(axis=0))[0] * self.wf.LATTICE
        self.assertTrue(np.all(np.abs(cols - 500.0) < 40.0), cols)    # the cliff at x = 500 m

    def test_palette_flag8_on_ribbon_cells(self):
        """S5: every ribbon cell's palette entry carries flag 8 ("drawn by ribbons"); class L, wave scale 0."""
        import struct
        rd = self.wf.Reader(self.data)
        seen = 0
        for s in self.secs[5:-5:7]:
            x, y = s['x'], s['y']
            ci, cj = int(y // self.wf.LATTICE), int(x // self.wf.LATTICE)
            if not self.field['rib_cells'][ci, cj]:
                continue
            ti, tj = ci // rd.tile, cj // rd.tile
            kind, _, _, base, off, _ = struct.unpack_from('<BBHfII', rd.d, 64 + 16 * (ti * rd.tx + tj))
            npal = rd.d[off]
            idx = rd.d[off + 4 + 8 * npal + 2 * (rd.tile + 1) ** 2 + (ci - ti * rd.tile) * rd.tile + (cj - tj * rd.tile)] & 0x7F
            cl, S, _, flags = struct.unpack_from('<BBHB', rd.d, off + 4 + 8 * idx)
            self.assertEqual(cl, self.wf.L); self.assertEqual(S, 0); self.assertTrue(flags & 8); self.assertEqual(flags & 7, 7)
            seen += 1
        self.assertGreater(seen, 3)

    def test_lookup_steps_not_ramps(self):
        rd = self.wf.Reader(self.data)
        y = self.ln['pts'][0][1]
        up = rd.at(470.0, y)[1]; down = rd.at(530.0, y)[1]
        self.assertGreater(up - down, 10.0)

    def test_v1_bytes_unchanged(self):
        """field v1 (no ribbons) from this file equals the committed main version's, byte for byte."""
        import subprocess, tempfile, importlib.util
        root = os.path.join(HERE, '..', '..', '..')
        try:
            src = subprocess.run(['git', '-C', root, 'show', 'origin/main:tools/world/water_field.py'], capture_output=True, check=True).stdout
        except Exception as e:  # noqa: BLE001
            self.skipTest(f'no git origin/main: {e}')
        d = tempfile.mkdtemp()
        p = os.path.join(d, 'water_field_main.py')
        open(p, 'wb').write(src)
        spec = importlib.util.spec_from_file_location('water_field_main', p)
        old = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(old)
        H, sp = valley(n=129, sp=8.0)
        planes = [(300.0, 512.0, 200.0, 40.0, 58.0), (700.0, 512.0, 100.0, 30.0, 55.5), (100.0, 100.0, 6.0, 6.0, 70.0)]
        dry = lambda X, Y: (X > 900) & (Y < 200)
        size = (H.shape[0] - 1) * sp
        a = old.encode(old.build(H, sp, 1.0, planes, dry, size, log=lambda *_: None), 5.0, 7.0)
        b = self.wf.encode(self.wf.build(H, sp, 1.0, planes, dry, size, log=lambda *_: None), 5.0, 7.0)
        self.assertEqual(a, b)


if __name__ == '__main__':
    unittest.main()
