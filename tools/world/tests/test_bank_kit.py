"""Offline tests for --bank-kit (R-127 asset 5: bank_kit.reed_band and native_ground's bank_reeds role).
Run: python -I tools/world/tests/test_bank_kit.py"""
import os
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import bank_kit as bk  # noqa: E402
import native_ground as ng  # noqa: E402

TEXEL = 1.59
N = 80
X = np.tile((np.arange(N) + 0.5) * TEXEL, (N, 1))
EDGE = 60.0     # the water's edge: water where x < EDGE
WL = 50.0


def shore(fall=0.08, rise=None):
    """(under, depth, slope) of ground falling into the water at `fall` m a m; rise: the dry side's own gradient."""
    g = WL + np.where(X < EDGE, fall, fall if rise is None else rise) * (X - EDGE)
    depth = WL - g
    slope = np.degrees(np.arctan(np.where(X < EDGE, fall, fall if rise is None else rise))) * np.ones_like(X)
    return g < WL + 0.1, depth, slope


ALL = np.zeros((N, N))           # a noise under the share everywhere: one unbroken bed


class Band(unittest.TestCase):
    def test_reeds_stand_in_the_shallows_and_on_the_low_bank_only(self):
        under, depth, slope = shore()
        m = bk.reed_band(under, depth, slope, ALL, TEXEL)
        row = m[N // 2]
        xs = X[N // 2][row]
        self.assertTrue(len(xs))
        self.assertGreaterEqual(xs.min(), EDGE - bk.SHALLOW / 0.08 - TEXEL, 'no reed in water deeper than SHALLOW')
        self.assertLessEqual(xs.max(), EDGE + 0.1 / 0.08 + bk.REACH + TEXEL, 'none past REACH of the edge')
        self.assertTrue(row[int((EDGE - 1.0) / TEXEL)] and row[int((EDGE + 3.0) / TEXEL)], 'both sides of the waterline')
        self.assertFalse(m[:, :int((EDGE - 8.0) / TEXEL)].any(), 'open water stays open')

    def test_a_steep_or_a_high_bank_carries_none(self):
        under, depth, slope = shore(rise=0.9)         # a 42 degree cut bank
        m = bk.reed_band(under, depth, slope, ALL, TEXEL)
        self.assertFalse(m[:, int(EDGE / TEXEL) + 2:].any())
        under, depth, slope = shore()
        depth = np.where(X > EDGE + 2.0, -1.5, depth)  # ground 1.5 m over the water 2 m from the edge (a terrace: the slope raster misses it)
        m = bk.reed_band(under, depth, slope, ALL, TEXEL)
        self.assertFalse(m[:, int((EDGE + 2.0) / TEXEL) + 1:].any())

    def test_beds_with_gaps(self):
        under, depth, slope = shore()
        noise = np.tile(np.linspace(0.0, 1.0, N)[:, None], (1, N))
        m = bk.reed_band(under, depth, slope, noise, TEXEL)
        rows = m.any(1)
        self.assertTrue(rows[:int(N * bk.SHARE) - 1].all() and not rows[int(N * bk.SHARE) + 1:].any())

    def test_the_bed_changes_along_the_edge(self):
        under, depth, slope = shore()
        vary = np.tile(np.linspace(0.0, 1.0, N)[:, None], (1, N))             # thin at the top rows, deep at the bottom
        clump = (np.indices((N, N)).sum(0) % 2).astype(float)                  # every other texel
        m = bk.reed_band(under, depth, slope, ALL, TEXEL, vary=vary, clump=clump)
        width = m.sum(1) * TEXEL
        self.assertGreater(width[-5:].mean(), 2.5 * width[:5].mean(), 'deep and solid in places, a thin straggle in others')
        self.assertFalse((m & under)[vary < bk.WADE_OVER].any(), 'a thin stretch does not wade')
        self.assertTrue((m & under)[vary > 0.6].any())
        even = bk.reed_band(under, depth, slope, ALL, TEXEL)
        self.assertFalse((m & ~even).any(), 'never more than the even bed: the same limits hold')
        self.assertTrue(m[5].any(), 'the thin stretch still has its clumps')

    def test_no_water_no_reeds_and_an_unknown_level_keeps_the_bank(self):
        under, depth, slope = shore()
        self.assertFalse(bk.reed_band(np.zeros_like(under), depth, slope, ALL, TEXEL).any())
        d2 = np.where(under, depth, np.nan)            # the water raster holds no level over the dry bank
        m = bk.reed_band(under, d2, slope, ALL, TEXEL)
        self.assertTrue(m[N // 2, int((EDGE + 3.0) / TEXEL)])
        d3 = np.where(under, depth, -1e9)
        self.assertTrue(bk.reed_band(under, d3, slope, ALL, TEXEL)[N // 2, int((EDGE + 3.0) / TEXEL)])


class Role(unittest.TestCase):
    def test_an_extra_on_the_settlement_slot_off_by_default(self):
        d = ng.EXTRA_FLORA[ng.BANK_REEDS]
        self.assertEqual(d['host'], 'settlement')
        hosts = [v['host'] for v in ng.EXTRA_FLORA.values()]
        self.assertEqual(len(hosts), len(set(hosts)), 'one extra a host slot')
        self.assertTrue(set(hosts) <= set(ng.FLAT_ROLES))
        self.assertTrue(d['opt']['only_extra'])
        self.assertFalse(ng.BANK_KIT[0])
        self.assertNotIn(ng.BANK_REEDS, ng.DRY_MEADOW)

    def test_reeds_lead_and_a_metre_of_bank_holds_a_bed_not_a_field(self):
        ms = ng.BANK_REEDS_DEF['opt']['meshes_extra']
        reeds = sum(e[1] ** 2 for e in ms if 'reed' in e[0])
        total = sum(e[1] ** 2 for e in ms)
        self.assertGreater(reeds / total, 0.7)
        per_m = total * 150.0 / 1e6 * (bk.REACH + bk.SHALLOW / 0.1) * bk.SHARE     # clumps a metre of bank (a 1 in 10 shelving shore)
        self.assertTrue(4.0 < per_m < 9.0, per_m)
        self.assertNotIn('flora_reed_b', [e[0] for e in ms], 'view 500 m: not a near-streamed kind')
        self.assertFalse([e[0] for e in ms if e[0].startswith('flora_water_')], 'native\'s water plants are far kinds (view 5,000 m)')


if __name__ == '__main__':
    unittest.main()
