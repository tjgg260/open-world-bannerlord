"""Offline tests for tools/world/water_bake.py (R-133 step 4: the 2D bake on the ribbon corridors). Run:
    python -I tools/world/tests/test_water_bake.py
A synthetic reach: a 400 m channel at 0.3 % with banks, a 1.5 m weir halfway, the ribbon's edges buried in the banks as
water_slopes draws them. The bake must settle, conserve its discharge, run downstream, whiten the weir's foot and not the calm
reach, keep its banks dry, and fill the vertex colours the river shader decodes."""
import math
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import water_bake as wb  # noqa: E402

LEN, S, FALL_AT, FALL = 400.0, 0.003, 200.0, 1.5
HALF_BED, HALF_TOP, HALF_RIB = 7.0, 13.0, 11.0


def level(x):
    """The planner's W along the channel (the staircase: a grade and one fall)."""
    return 50.0 - S * x - np.where(x >= FALL_AT, FALL, 0.0)


def bed(X, Y):
    """A trapezoid channel along y = 100 (bed 1 m under W, banks rising to W + 2 m past HALF_TOP)."""
    d = np.abs(Y - 100.0)
    base = level(np.clip(X, 0, LEN)) - 1.0
    rise = np.clip((d - HALF_BED) / (HALF_TOP - HALF_BED), 0, 1) * 3.0
    return base + rise


def sections(curve=0.0):
    xs = np.arange(0.0, LEN + 0.1, 10.0)
    xs = np.sort(np.concatenate([xs, [FALL_AT - 0.5]]))
    out = []
    for k, x in enumerate(xs):
        out.append(dict(reach=0, line=5, k=k, x=x, y=100.0, W=float(level(x)), lx=x, ly=100.0 + HALF_RIB, rx=x, ry=100.0 - HALF_RIB,
                        fall=int(abs(x - (FALL_AT - 0.5)) < 1e-6), miss=0, speed=0.0, foam=0.0))
    return out


class Bake(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.S = sections()
        cls.Q = 4.0
        cls.b = wb.bake_reach(cls.S, bed, cls.Q, dx=1.0)
        cls.b['S'] = cls.S
        cls.res = {r.rule: r for r in wb.gates({0: cls.b})}

    def test_steady_and_conserved(self):
        self.assertTrue(self.b['run']['converged'], self.b['run'])
        r = self.res['W13']
        self.assertFalse(r.fails, [f['text'] for f in r.findings])

    def test_downstream_and_speed(self):
        self.assertFalse(self.res['W15'].fails, self.res['W15'].notes)
        self.assertFalse(self.res['W14'].fails)
        # faster mid-channel than near the banks, along the river (left to right is +y to -y: along = +x)
        row = self.b['vert'][10]
        mid = row[2]
        self.assertGreater(mid['along'], 0.05)
        self.assertGreater(mid['spd'], max(row[0]['spd'], row[4]['spd']))

    def test_banks_dry_and_wet_band(self):
        for row in self.b['vert']:
            self.assertFalse(row[0]['wet'] or row[4]['wet'])      # the ribbon's edges are buried in the banks
        self.assertGreater(int(self.b['ras']['wetbank'].sum()), 0)
        self.assertFalse(self.res['W18'].fails)
        self.assertFalse(self.res['W17'].findings, [f['text'] for f in self.res['W17'].findings])

    def test_foam_at_the_weir_only(self):
        self.assertFalse(self.res['W16'].fails, [f['text'] for f in self.res['W16'].findings])
        k_fall = next(k for k, s in enumerate(self.S) if s['fall'])
        foot = max(self.b['vert'][k_fall + 1][2]['foam'], self.b['vert'][k_fall + 2][2]['foam'])   # (the foot or the jump below it)
        calm = self.b['vert'][5][2]['foam']
        self.assertGreater(foot, 0.5)
        self.assertLess(calm, 0.2)

    def test_colours_round_trip(self):
        for along, across, spd, foam in ((1, 0, 0.8, 0), (0.6, -0.8, 1.5, 1.0), (-1, 0, 0.3, 0.4), (0, 0, 0.0, 0.0)):
            d = wb.decode_colour(wb.encode_colour(along, across, spd, foam))
            n = math.hypot(along, across) or 1.0
            if spd > 0:
                self.assertAlmostEqual(d['along'], along / n if n else 1.0, delta=0.01)
                self.assertAlmostEqual(d['across'], across / n, delta=0.01)
            self.assertAlmostEqual(d['foam'], foam, delta=0.003)
        self.assertEqual(wb.encode_colour(1, 0, 0, 0) & 255, 0)    # still water: no strength
        self.assertEqual(wb.encode_colour(1, 0, 1.0, 0), 0x00FF80AC)   # = WaterFlowBake.Neutral(1) (WaterFlowBakeTests: the same number)

    def test_flow_file(self):
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, 'water_flow_t.tsv')
            wb.write_flow(p, {0: self.b})
            back = wb.read_flow(p)
            self.assertEqual(len(back), len(self.S))
            self.assertEqual(back[(0, 3)]['colours'], [v['colour'] for v in self.b['vert'][3]])
            # v2: keyed by the section's place in its reach; a head cap dropped from the bake shifts them by i0
            wb.write_flow(p, {0: dict(self.b, i0=1)})
            back = wb.read_flow(p)
            self.assertEqual(min(i for _, i in back), 1)
            self.assertEqual(back[(0, 4)]['colours'], [v['colour'] for v in self.b['vert'][3]])
            with open(p, 'w', encoding='utf-8', newline='\n') as fh:
                fh.write('# water_flow v1 (old)\n0\t3\n')
            with self.assertRaises(ValueError):
                wb.read_flow(p)

    def test_end_caps_are_not_channel(self):
        # water_slopes' caps: the same line point and level as their neighbour, past the last (before the first) carved point
        S = [dict(s) for s in self.S]
        for s in S:
            s['line'] = 5
        head = dict(S[0], x=S[0]['x'] - 20.0, lx=S[0]['lx'] - 20.0, rx=S[0]['rx'] - 20.0, k=S[0]['k'])
        tail = dict(S[-1], x=S[-1]['x'] + 30.0, lx=S[-1]['lx'] + 30.0, rx=S[-1]['rx'] + 30.0, k=S[-1]['k'])
        C, i0 = wb.core([head] + S + [tail])
        self.assertEqual((i0, len(C)), (1, len(S)))
        self.assertIs(C[0], S[0])
        self.assertEqual(wb.core(S), (S, 0))                      # no caps: as it was
        face = [s for s in S if s['fall']][0]                     # a fall's face shares its point's level: not a cap
        self.assertFalse(wb.is_cap(face, dict(face, fall=0)))

    def test_more_water_runs_faster(self):
        b2 = wb.bake_reach(self.S, bed, self.Q * 3, dx=1.0)
        self.assertGreater(b2['vert'][10][2]['spd'], self.b['vert'][10][2]['spd'])
        self.assertGreater(b2['vert'][10][2]['h'], self.b['vert'][10][2]['h'])


class Corridor(unittest.TestCase):
    def test_masks(self):
        cor = wb.corridor(sections(), 2.0)
        self.assertTrue(cor['apron'].any() and cor['sponge'].any())
        self.assertFalse((cor['apron'] & cor['sponge']).any())
        # the corridor is the ribbon's width (22 m) and its length plus the aprons
        area = cor['active'].sum() * 4.0
        self.assertAlmostEqual(area / (2 * HALF_RIB * (LEN + 2 * wb.APRON)), 1.0, delta=0.12)   # (2 m cells on a 22 m ribbon)

    def test_discharge_catchment(self):
        Q, how = wb.reach_discharge(sections(), {}, 'catchment')
        self.assertEqual(how, 'hack on the reach')
        self.assertGreater(Q, 0)
        Q2, how2 = wb.reach_discharge(sections(), {(5, 3): 2.5, (5, 4): 3.0, (6, 1): 99.0}, 'catchment')
        self.assertEqual((Q2, how2), (3.0, 'hydraulics'))

    def test_discharge_from_width(self):
        # the drawn water is 18 m wide (bed under W out to 9 m each side): bankfull (18 / 4.5)^2 = 16 m3/s
        w = wb.drawn_width(sections(), bed)
        self.assertAlmostEqual(float(np.nanmedian(w)), 18.0, delta=1.0)
        self.assertTrue(np.isnan(w[[k for k, s in enumerate(sections()) if s['fall']][0]]))
        Q, how = wb.reach_discharge(sections(), {}, 'width', bed)
        self.assertAlmostEqual(Q, 16.0, delta=2.0)
        self.assertTrue(how.startswith('bankfull'))


class Falls(unittest.TestCase):
    def test_free_fall_bound_and_pool(self):
        S = sections()
        b = wb.bake_reach(S, bed, 4.0, dx=1.0, t_settle=900.0, t_avg=300.0)
        f = b['ras']['falls']
        self.assertEqual(len(f), 1)
        drop = S[f[0]['k']]['W'] - S[f[0]['k'] + 1]['W']
        self.assertAlmostEqual(f[0]['bound'], math.sqrt(f[0]['v_top'] ** 2 + 2 * 9.81 * drop) + wb.W14_FALL_MARGIN, places=6)
        # the pool is white across the whole wetted width of the foot section
        k = f[0]['k']
        self.assertTrue(all(p['foam'] >= wb.W16_FALL_FOAM for p in b['vert'][k + 1] if p['wet']))

    def test_steady_on_the_mean(self):
        S = sections()
        b = wb.bake_reach(S, bed, 4.0, dx=1.0, t_settle=900.0, t_avg=300.0)
        self.assertLess(b['run']['drift_max'], wb.W13_RATE)
        self.assertGreater(b['run']['window'], 299.0)


THROAT_AT, THROAT_LEN = 300.0, 30.0


def bed_throat(X, Y):
    """The channel with a 30 m throat at x = 300 m: the bed there 0.6 m higher (a riffle the planner never carved): the
    bankfull water backs up over its drawn level above it."""
    z = bed(X, Y)
    return z + np.where(np.abs(np.asarray(X) - THROAT_AT) < THROAT_LEN / 2, 0.6, 0.0)


class Recarve(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.sp = 2.5
        ys, xs = np.mgrid[0:81, 0:181]
        cls.H = bed_throat(xs * cls.sp, ys * cls.sp).astype(np.float32)
        cls.S = S = sections()
        import water_field as wf
        cls.Q, _ = wb.reach_discharge(S, {}, 'width', lambda X, Y: wf.bilinear_grid(cls.H, cls.sp, X, Y))
        cls.D, cls.b, cls.hist = wb.recarve_reach(S, cls.H, cls.sp, cls.Q, dx=2.0, passes=4, log=lambda *a: None)

    def test_backwater_found_and_removed(self):
        h = self.hist
        self.assertGreater(h[0]['over'], 0, h)                       # the throat backs the water up at first
        self.assertGreater(h[0]['worst'], wb.RECARVE_TOL)
        self.assertLess(h[-1]['worst'], h[0]['worst'])
        self.assertLessEqual(h[-1]['worst'], 2 * wb.RECARVE_TOL, h)  # and the loop takes it down to the drawn level

    def test_only_channel_lowered_and_capped(self):
        D = self.D
        self.assertTrue((D <= 0).all())
        self.assertGreaterEqual(float(D.min()), -wb.RECARVE_MAX - 1e-6)
        ii, jj = np.nonzero(D < 0)
        self.assertTrue(len(ii) > 0)
        # every lowered vertex lies in the channel (|y - 100| under the drawn water's half width)
        self.assertTrue((np.abs(ii * self.sp - 100.0) <= HALF_RIB).all())

    def test_file_round_trip_and_lock(self):
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, 'water_recarve_t.tsv')
            n = wb.write_recarve(p, self.D, self.sp)
            H2 = self.H.copy()
            lock = np.zeros(H2.shape, bool)
            ii, jj = np.nonzero(self.D < 0)
            lock[ii[0], jj[0]] = True
            got = wb.apply_recarve(H2, self.sp, p, lock=lock, log=lambda *a: None)
            self.assertEqual(got, n - 1)
            self.assertEqual(H2[ii[0], jj[0]], self.H[ii[0], jj[0]])
            self.assertAlmostEqual(float(H2[ii[1], jj[1]]), float(self.H[ii[1], jj[1]] + self.D[ii[1], jj[1]]), places=2)
            # another grid: refused
            self.assertEqual(wb.apply_recarve(np.zeros((10, 10), np.float32), self.sp, p, log=lambda *a: None), 0)


class TailSill(unittest.TestCase):
    def test_uncarved_ground_past_the_tail_backs_nothing_up(self):
        # vc11 reach 0 (2026-11-29): the sponge past the last section lay on uncarved ground at the drawn level, a sill that
        # held the 1.4 km tail pool ~1.7 m over its W. The bake floors the sponge at the last quad's bed: the sill is ignored.
        # (as there: the ground at the drawn level past the last section but for a narrow gap at the channel's bed; unfixed
        # this held the last 50 m 0.11 m up, fixed within 0.01 m)
        def sill(X, Y):
            high = np.maximum(bed(X, Y), level(LEN) + 0.05)
            return np.where((X > LEN + 0.5) & (np.abs(Y - 100.0) >= 2.0), high, bed(X, Y))
        S = sections()
        n = len(S)
        lv = {}
        for name, b_at in (('plain', bed), ('sill', sill)):
            b = wb.bake_reach(S, b_at, 12.0, dx=1.0, log=lambda *a: None)
            g, cor = b['grid'], b['cor']
            m = (cor['quad'] >= n - 3) & (cor['quad'] < n - 1) & (g.h > 0.05)
            lv[name] = float(np.mean((g.h + g.z)[m]))
        self.assertLess(abs(lv['sill'] - lv['plain']), 0.04, lv)


def bed_tailsill(X, Y):
    """The channel with its last 10 m raised across the channel to the drawn level + 5 cm (vc11 reach 0's tail, 2026-11-30): a
    sill above W, so no re-carve can lower it (only vertices under W are channel), and the pool above it stands up."""
    z = bed(X, Y)
    X = np.asarray(X)
    return np.where((X >= LEN - 10.0) & (np.abs(np.asarray(Y) - 100.0) <= HALF_TOP), np.maximum(z, level(LEN) + 0.05), z)


class RecarveGuard(unittest.TestCase):
    def test_lowering_the_level_did_not_answer_is_undone(self):
        # unguarded, 3 passes took the pool 3 m deeper and it stood +0.84 -> +0.92 m; the guard undoes what did not answer
        sp = 2.5
        ys, xs = np.mgrid[0:81, 0:181]
        H = bed_tailsill(xs * sp, ys * sp).astype(np.float32)
        S = sections()
        import water_field as wf
        Q, _ = wb.reach_discharge(S, {}, 'width', lambda X, Y: wf.bilinear_grid(H, sp, X, Y))
        D, b, hist = wb.recarve_reach(S, H, sp, Q, dx=2.0, passes=3, log=lambda *a: None)
        self.assertEqual(hist[-1]['it'], 'guard', hist)
        loop = hist[-2]
        self.assertGreater(hist[-1]['over'], 0)                       # undone
        self.assertLess(hist[-1]['lowered'], 0.5 * loop['lowered'])
        self.assertGreater(float(D.min()), -1.0)                      # not the loop's 3 m
        self.assertLessEqual(hist[-1]['worst'], loop['worst'] + wb.RECARVE_TOL)


class RecarveCrest(unittest.TestCase):
    def test_weir_crest_lowered_not_past_the_pool_below(self):
        # three times bankfull over the 1.5 m weir: ~1.5 critical depths over its crest hold the pool above its drawn level
        sp = 2.5
        ys, xs = np.mgrid[0:81, 0:181]
        H = bed(xs * sp, ys * sp).astype(np.float32)
        S = sections()
        D, b, hist = wb.recarve_reach(S, H, sp, 48.0, dx=2.0, passes=4, log=lambda *a: None)
        self.assertGreater(hist[0]['worst'], wb.RECARVE_TOL, hist)
        self.assertLess(hist[-1]['worst'], hist[0]['worst'], hist)
        k = next(i for i, s_ in enumerate(S) if s_['fall'])
        foot_w = S[k + 1]['W']
        crest = (np.abs(xs * sp - S[k]['x']) < sp) & (np.abs(ys * sp - 100.0) < 6.0)
        self.assertTrue(((H + D)[crest] >= np.minimum(H[crest], foot_w + wb.CREST_KEEP) - 1e-4).all())


if __name__ == '__main__':
    unittest.main()
