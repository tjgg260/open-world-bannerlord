"""Offline tests for --lane-hedges (R-127 asset 6: hedge_kit.rows).
Run: python -I tools/world/tests/test_hedge_kit.py"""
import collections
import math
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import hedge_kit as hk  # noqa: E402
import native_ground as ng  # noqa: E402

FLAT = lambda x, y: 50.0                                   # noqa: E731
VERGE = lambda s: ng.WAYS[ng.way_kind(s)][4]               # noqa: E731
QUIET = lambda *_: None                                    # noqa: E731
FAMILY = {k: n for n, f in enumerate(hk.FAMILIES) for k, _, _ in f}
STD = {k for k, _ in hk.STANDARDS}
H1 = dict([(k, h) for f in hk.FAMILIES for k, h, _ in f] + list(hk.STANDARDS))


def lane(y=500.0, x0=0.0, x1=1000.0, sid='lg_1', flags=('land_growth', 'lane'), tier=3):
    return dict(id=sid, tier=tier, flags=list(flags), pts=[(float(x), y) for x in range(int(x0), int(x1) + 1, 20)])


def cross(x=500.0, sid='lg_2', flags=('land_growth', 'track')):
    return dict(id=sid, tier=3, flags=list(flags), pts=[(x, float(y)) for y in range(300, 701, 20)])


def size(f):
    """The height scale (the record's sz): the up axis' length."""
    return math.sqrt(f[8] ** 2 + f[9] ** 2 + f[10] ** 2)


def width(f):
    return math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2)


def lean(f):
    return math.degrees(math.acos(max(-1.0, min(1.0, f[10] / size(f)))))


class Rows(unittest.TestCase):
    def setUp(self):
        self.out = hk.rows([lane()], FLAT, VERGE, log=QUIET)

    def test_two_rows_past_the_verge_never_on_the_way(self):
        off = VERGE(lane()) + hk.PAST_VERGE
        sides = set()
        for kind, var, f in self.out:
            self.assertIn(kind, hk.KINDS)
            d = f[13] - 500.0
            self.assertAlmostEqual(abs(d), off, delta=hk.JITTER + 1e-6)
            self.assertGreater(abs(d), ng.WAYS['track'][2], 'never on the carriageway or its worn margin')
            sides.add(d > 0)
            self.assertLessEqual(lean(f), max(hk.LEAN) + 1e-6, 'upright within its lean')
            self.assertTrue(hk.STRETCH_HZ[0] - 1e-6 <= size(f) / width(f) <= hk.STRETCH_HZ[1] + 1e-6)
            self.assertAlmostEqual(f[14], 50.0 - hk.SINK, places=6)
        self.assertEqual(sides, {True, False})

    def test_a_hedge_of_three_families_not_a_row_of_copies(self):
        bushes = [(k, f) for k, _, f in self.out if k not in STD]
        share = collections.Counter(FAMILY[k] for k, _ in bushes)
        for fam in range(len(hk.FAMILIES)):
            self.assertGreater(share[fam] / len(bushes), 0.15, share)
        self.assertGreaterEqual(len({k for k, _ in bushes}), 7, 'seven or more kinds in a kilometre')
        # a stretch leans to one family: of 40 m windows on one side, most have a family with over half the bushes
        north = sorted((f[12], FAMILY[k]) for k, f in bushes if f[13] > 500.0)
        lean = 0
        wins = range(0, 960, 40)
        for x0 in wins:
            c = collections.Counter(fm for x, fm in north if x0 <= x < x0 + 40)
            lean += bool(c) and max(c.values()) / sum(c.values()) > 0.5
        self.assertGreater(lean / len(wins), 0.5)   # (the rest straddle a change of family)
        self.assertGreaterEqual(len({max(collections.Counter(fm for x, fm in north if x0 <= x < x0 + 40).items(), key=lambda kv: kv[1])[0]
                                     for x0 in wins}), 3, 'and every family leads somewhere')

    def test_the_height_changes_along_the_lane(self):
        bushes = sorted((f[12], H1[k] * size(f)) for k, _, f in self.out if k not in STD and f[13] > 500.0)
        hs = [h for _, h in bushes]
        self.assertTrue(min(hs) < 1.6 and max(hs) > 3.0, (min(hs), max(hs)))
        self.assertTrue(all(0.7 < h < 4.9 for h in hs))
        means = [sum(h for x, h in bushes if x0 <= x < x0 + 30) / max(1, sum(1 for x, h in bushes if x0 <= x < x0 + 30)) for x0 in range(0, 990, 30)]
        self.assertGreater(max(means) - min(means), 1.0, 'laid low for a stretch, grown out for another')

    def test_a_standard_tree_every_30_to_80_m(self):
        for side in (True, False):
            xs = sorted(f[12] for k, _, f in self.out if k in STD and (f[13] > 500.0) == side)
            self.assertGreaterEqual(len(xs), 10)
            gaps = [b - a for a, b in zip(xs[:-1], xs[1:])]
            self.assertTrue(all(hk.STANDARD_APART[0] - 0.01 <= g <= hk.STANDARD_APART[1] + hk.STEP[1] + 0.01 for g in gaps), (min(gaps), max(gaps)))
        for k, _, f in self.out:
            if k in STD:
                self.assertGreater(H1[k] * size(f), 4.7)

    def test_no_gap_without_a_cause(self):
        for side in (True, False):
            xs = sorted(f[12] for _, _, f in self.out if (f[13] > 500.0) == side)
            self.assertLess(max(b - a for a, b in zip(xs[:-1], xs[1:])), hk.STEP[1] + 2 * hk.JITTER + 0.01)

    def test_a_gateway_where_the_lands_use_changes(self):
        out = hk.rows([lane()], FLAT, VERGE, land_class=lambda x, y: int(x // 200) if y > 500.0 else 0, log=QUIET)
        north = sorted(f[12] for _, _, f in out if f[13] > 500.0)
        gaps = [(a, b) for a, b in zip(north[:-1], north[1:]) if b - a > 3.0]
        self.assertEqual(len(gaps), 4, gaps)
        for (a, b), want in zip(gaps, (200.0, 400.0, 600.0, 800.0)):
            self.assertTrue(a < want + 3.0 and b > want - 3.0 and b - a < hk.GATE + 2 * hk.STEP[1], (a, b))
        south = sorted(f[12] for _, _, f in out if f[13] < 500.0)
        self.assertLess(max(b - a for a, b in zip(south[:-1], south[1:])), 3.0, 'the other side has its own land')
        busy = hk.rows([lane()], FLAT, VERGE, land_class=lambda x, y: int(x // 10), log=QUIET)
        nb = sorted(f[12] for _, _, f in busy if f[13] > 500.0)
        self.assertLessEqual(sum(1 for a, b in zip(nb[:-1], nb[1:]) if b - a > 3.0), 1000 / hk.GATE_APART + 1, 'at most one gateway in GATE_APART')

    def test_open_at_a_farm_a_crossing_a_settlement_and_water(self):
        out = hk.rows([lane()], FLAT, VERGE, openings=[(300.0, 505.0, 12.0)], log=QUIET)
        self.assertFalse([f for _, _, f in out if math.hypot(f[12] - 300.0, f[13] - 505.0) < 12.0])
        out = hk.rows([lane(), cross()], FLAT, VERGE, log=QUIET)
        reach = VERGE(cross()) + hk.OTHER_WAY_PAD
        self.assertFalse([f for _, _, f in out if abs(f[12] - 500.0) < reach - 0.2])   # (the other way is sampled every 1.5 m)
        self.assertTrue([f for _, _, f in out if abs(f[12] - 500.0) < reach + 6.0], 'and the hedge comes up to it')
        out = hk.rows([lane()], FLAT, VERGE, settlements=[(200.0, 500.0, 80.0)], log=QUIET)
        self.assertFalse([f for _, _, f in out if math.hypot(f[12] - 200.0, f[13] - 500.0) < 80.0])
        out = hk.rows([lane()], FLAT, VERGE, water_at=lambda x, y: 49.0 if 600.0 < x < 700.0 else float('nan'), log=QUIET)
        self.assertFalse([f for _, _, f in out if 600.0 < f[12] < 700.0])
        out = hk.rows([lane()], FLAT, VERGE, blocked=lambda x, y: x > 400.0, log=QUIET)
        self.assertTrue(out and max(f[12] for _, _, f in out) <= 400.0)

    def test_r127_no_bush_in_or_by_any_water_the_sea_included(self):
        # vc12's gate (relay 11-30): hedge pieces on ground 5 m under the sea, which the fill's water_at does not carry
        sea = 26.9
        shore = lambda x, y: 21.8 if x > 600.0 else 40.0                       # noqa: E731  (sea floor past x 600)
        out = hk.rows([lane()], shore, VERGE, sea=sea, log=QUIET)
        self.assertTrue(out, 'the hedge on dry land')
        self.assertLessEqual(max(f[12] for _, _, f in out), 600.0 - hk.WATER_CLEAR + 0.01)
        self.assertTrue(all(f[14] > sea for _, _, f in out), 'every foot over the sea')
        self.assertTrue(max(f[12] for _, _, f in hk.rows([lane()], shore, VERGE, log=QUIET)) > 600.0, 'no sea named: as before')
        # a river beside the lane: water_at is a level within WATER_CLEAR of the bush's own point, not at it
        river = lambda x, y: 49.0 if y < 500.0 - VERGE(lane()) - hk.PAST_VERGE - 0.5 else float('nan')   # noqa: E731
        out = hk.rows([lane()], FLAT, VERGE, water_at=river, log=QUIET)
        self.assertTrue(out and all(f[13] > 500.0 for _, _, f in out), 'the river side is bare, the far side hedged')

    def test_others_are_kept_clear_but_not_hedged(self):
        # (R-132 R4, vc11 plan 11-29: hedges stood on the road graph's joined-lane stubs, which the kit was never given)
        stub = cross(sid='g99', flags=())
        out = hk.rows([lane()], FLAT, VERGE, others=[stub], log=QUIET)
        reach = VERGE(stub) + hk.OTHER_WAY_PAD
        self.assertFalse([f for _, _, f in out if abs(f[12] - 500.0) < reach - 0.2])
        self.assertEqual(len([f for _, _, f in out]), len([f for _, _, f in hk.rows([lane()], FLAT, VERGE, others=[stub], log=QUIET)]))
        alone = hk.rows([lane()], FLAT, VERGE, log=QUIET)
        self.assertTrue([f for _, _, f in alone if abs(f[12] - 500.0) < reach - 0.2], 'without it a bush stands there')

    def test_d135_no_bush_in_the_graphs_chord_of_a_lane(self):
        # (D135, vc13 plan 11-30: the road graph held a lane as a chord of its painted line -- g285 a 300 m straight edge -- and
        # the hedge followed the painted line: 85 pieces in g285's carriageway as R2 judges it)
        import tempfile
        bent = dict(id='lg_7', tier=3, flags=['land_growth', 'lane'],
                    pts=[(float(x), 500.0 + 12.0 * math.sin(math.pi * x / 1000.0)) for x in range(0, 1001, 20)])
        with tempfile.TemporaryDirectory() as td:
            ox, oy = 100.0, 200.0
            with open(os.path.join(td, 'native_road_graph_t.tsv'), 'w', encoding='utf-8') as f:
                f.write('# id tier culture surface flags a b pts (map metres)\n')
                f.write(f'285\tT3\t\troad\tland_growth\t1\t2\t{0 + ox},{500 + oy} {1000 + ox},{500 + oy}\n')
            with open(os.path.join(td, 'native_land_paths_t.tsv'), 'w', encoding='utf-8') as f:
                f.write('# id rank from to polyline (scene metres)\n')
                f.write('lg_7\tlane\t\t\t' + ' '.join(f'{x:.1f},{y:.1f}' for x, y in bent['pts']) + '\n')
            ways = hk.ways_as_judged(td, 't', ox, oy)
        self.assertEqual(len(ways), 2)
        self.assertAlmostEqual(ways[0]['clear'], hk.JUDGED_HALF['road'] + hk.JUDGED_PAD)
        before = hk.rows([bent], FLAT, VERGE, log=QUIET)
        after = hk.rows([bent], FLAT, VERGE, others=ways, log=QUIET)
        on = lambda out: [f for _, _, f in out if 0.0 <= f[12] <= 1000.0 and abs(f[13] - 500.0) <= hk.JUDGED_HALF['road']]   # noqa: E731
        self.assertTrue(on(before), 'the chord cuts the bent hedge without the judged ways')
        self.assertFalse(on(after), 'no bush in the chord\'s carriageway')
        self.assertGreater(len(after), 0.6 * len(before), 'the lane keeps its hedge (its own land path does not thin it)')

    def test_d135_judged_ways_cut_out_of_settlements(self):
        # (the flora cells' extra road clearance: never a town's own native flora along a graph edge through its streets)
        runs = hk.outside([(0.0, 0.0), (1000.0, 0.0)], [(500.0, 0.0, 100.0)])
        self.assertEqual(len(runs), 2)
        self.assertLessEqual(runs[0][:, 0].max(), 400.0 + 1e-6)
        self.assertGreaterEqual(runs[1][:, 0].min(), 600.0 - 1e-6)
        self.assertEqual(len(hk.outside([(450.0, 0.0), (550.0, 0.0)], [(500.0, 0.0, 100.0)])), 0)
        self.assertEqual(len(hk.outside([(0.0, 0.0), (10.0, 0.0)], [])), 1)

    def test_r138_no_two_of_one_look_side_by_side(self):
        """The sameness score's look (sameness.looks: the mesh, each axis' size in 10 % steps): of the bushes within 50 m of each
        other on one lane, under 2 % are copies (the R-127 hedge: 26 %, the valley's trees 4 %); lean and stretch their own."""
        import numpy as np
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'inspector'))
        import sameness as S
        out = hk.rows([lane(x1=3000.0)], FLAT, VERGE, log=QUIET)
        M = np.array([[[f[0], f[4], f[8], f[12]], [f[1], f[5], f[9], f[13]], [f[2], f[6], f[10], f[14]]] for _, _, f in out])
        size_, pose = S.looks(M)
        mesh = {k: i for i, k in enumerate(sorted({k for k, _, _ in out}))}
        r = S.repeats(M[:, :2, 3], np.array([mesh[k] for k, _, _ in out]), size_, pose)
        self.assertLess(r['alike'][0], 0.02, r['alike'])
        self.assertLess(r['pose'][0], 0.002, r['pose'])
        leans = [lean(f) for _, _, f in out]
        self.assertGreater(sum(1 for a in leans if a > 1.5) / len(leans), 0.4, 'most lean a little')
        hz = [size(f) / width(f) for _, _, f in out]
        self.assertTrue(min(hz) < 0.9 and max(hz) > 1.1)

    def test_r138_every_kind_its_own_mesh_bushes_and_standards_apart(self):
        self.assertEqual(len(set(hk.KINDS)), len(hk.KINDS))
        self.assertFalse({k for f in hk.FAMILIES for k, _, _ in f} & {k for k, _ in hk.STANDARDS})
        import tile_flora
        mods = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
        if not os.path.exists(mods):
            self.skipTest('no game install')
        vn = tile_flora.variation_names(mods, 'summer')
        bush = [vn[k][0] for f in hk.FAMILIES for k, _, _ in f]
        self.assertEqual(len(set(bush)), len(bush), 'no two bush kinds draw one mesh')
        std = [vn[k][0] for k, _ in hk.STANDARDS]
        self.assertEqual(len(set(std)), len(std))
        self.assertGreaterEqual(len(set(bush)), 11)
        self.assertGreaterEqual(len(set(std)), 6)

    def test_r138_a_tall_kind_cut_back_never_drawn_small(self):
        out = hk.rows([lane(x1=3000.0)], FLAT, VERGE, log=QUIET)
        for k, _, f in out:
            if k in STD:
                self.assertTrue(4.9 < H1[k] * size(f) < 9.0, (k, H1[k] * size(f)))
                continue
            sc = math.sqrt(width(f) * size(f))
            self.assertGreaterEqual(sc, hk.sc_range(H1[k])[0] - 1e-6, k)

    def test_r138_the_record_reads_back_its_turn_lean_and_size(self):
        """flora_cells.Spool.encode's reading of the frame: the yaw, the lean and both sizes as written (the engine builds its
        frame from them: FloraTrees.cs)."""
        for yaw, rx, ry, sc, sz in ((0.3, 0.05, -0.04, 0.8, 0.9), (2.9, -0.06, 0.02, 1.3, 1.1), (5.0, 0.0, 0.0, 0.5, 0.5)):
            f = hk._frame(1.0, 2.0, 3.0, yaw, sc, sz, rx, ry)
            got_sc = math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2)
            got_sz = math.sqrt(f[8] ** 2 + f[9] ** 2 + f[10] ** 2)
            got_yaw = math.atan2(f[1], f[0])
            got_rx = math.asin(f[6] / math.sqrt(f[4] ** 2 + f[5] ** 2 + f[6] ** 2))
            got_ry = -math.asin(f[2] / got_sc)
            self.assertAlmostEqual(got_sc, sc, places=6)
            self.assertAlmostEqual(got_sz, sz, places=6)
            self.assertAlmostEqual(got_rx, rx, places=6)
            self.assertAlmostEqual(got_ry, ry, delta=0.004)
            self.assertAlmostEqual((got_yaw - yaw + math.pi) % (2 * math.pi) - math.pi, 0.0, delta=0.004)

    def test_the_same_lane_gives_the_same_hedge(self):
        self.assertEqual(self.out, hk.rows([lane()], FLAT, VERGE, log=QUIET))

    def test_only_the_land_growth_runs_lanes_and_roads(self):
        for fl, tier in ((('land_growth', 'track'), 3), (('land_growth', 'footpath'), 3), ((), 2), (('caravan',), 1), (('land_growth', 'lane', 'ford'), 3)):
            self.assertEqual(hk.rows([lane(flags=fl, tier=tier)], FLAT, VERGE, log=QUIET), [], fl)
        self.assertTrue(hk.rows([lane(flags=('land_growth', 'road'), tier=2)], FLAT, VERGE, log=QUIET))

    def test_bushes_follow_a_bend(self):
        pts = [(500.0 + 300.0 * math.cos(a), 500.0 + 300.0 * math.sin(a)) for a in [k * 0.05 for k in range(64)]]
        seg = dict(id='lg_9', tier=3, flags=['land_growth', 'lane'], pts=pts)
        off = VERGE(seg) + hk.PAST_VERGE
        for _, _, f in hk.rows([seg], FLAT, VERGE, log=QUIET):
            self.assertAlmostEqual(abs(math.hypot(f[12] - 500.0, f[13] - 500.0) - 300.0), off, delta=hk.JITTER + 0.2)

    def test_the_kinds_are_natives_tree_flagged_kinds_of_the_stated_heights(self):
        import xml.etree.ElementTree as ET
        p = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\Native\ModuleData\flora_kinds.xml'
        if not os.path.exists(p):
            self.skipTest('no game install')
        kinds = {k.get('name'): k for k in ET.parse(p).getroot().iter('flora_kind')}
        for name in hk.KINDS:
            k = kinds.get(name)
            self.assertIsNotNone(k, name)
            flags = [f.get('name') for f in k.iter('flag') if f.get('value') == 'true']
            self.assertIn('tree', flags, f'{name}: a tree-flagged kind is a native flora object, turned and sized (not a cell piece: D125)')
            self.assertEqual({sk.get('season') for sk in k.iter('seasonal_kind')}, {'summer', 'fall', 'winter', 'spring'}, name)
            self.assertTrue(all(len(list(sk.iter('flora_variation'))) >= 1 for sk in k.iter('seasonal_kind')), f'{name}: variation 0 in every season')


if __name__ == '__main__':
    unittest.main()
