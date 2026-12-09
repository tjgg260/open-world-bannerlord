"""Offline tests for --road-kit (R-127 asset 4: road_kit.py and native_ground's road_verge role).
Run: python -I tools/world/tests/test_road_kit.py (the kind checks read the installed game's flora_kinds.xml)."""
import math
import os
import re
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import native_ground as ng  # noqa: E402
import road_kit as rk  # noqa: E402
import settlements  # noqa: E402


def road(pts, tier=2, flags=(), sid=7, **kw):
    return dict(id=sid, tier=tier, flags=list(flags), pts=pts, **kw)


STRAIGHT = [(float(x), 100.0) for x in range(0, 401, 20)]


def dip(x, y, at=200.0, depth=0.5, half=30.0):
    """Level ground with one smooth hollow across the road at x = at."""
    return 50.0 - depth * max(0.0, 1.0 - ((x - at) / half) ** 2)


class Hollows(unittest.TestCase):
    def test_a_dip_is_one_hollow_and_a_slope_or_a_level_road_none(self):
        x = np.arange(0.0, 400.0, 2.0)
        self.assertEqual(len(rk.hollows([dip(v, 0) for v in x])), 1)
        self.assertEqual(rk.hollows(50.0 + 0.03 * x), [])
        self.assertEqual(rk.hollows(np.full(200, 50.0)), [])

    def test_a_road_that_ends_low_drains(self):
        x = np.arange(0.0, 60.0, 2.0)
        self.assertEqual(rk.hollows(50.0 - 0.02 * x), [])


class Puddles(unittest.TestCase):
    def rows(self, ground=dip, **kw):
        return rk.puddles([road(STRAIGHT, **kw.pop('road', {}))], ground, log=lambda *_: None, **kw)

    def test_they_lie_in_the_hollow_on_the_wheel_lines(self):
        rows = self.rows()
        self.assertTrue(1 <= len(rows) <= 3)
        self.assertTrue(all(abs(r[4]) < 0.06 and abs(r[5]) < 0.06 for r in rows), 'near level')
        for n, x, y, z, roll, pitch, yaw, sx, sy in rows:
            self.assertIn(n, rk.PUDDLE)
            self.assertLess(abs(x - 200.0), 8.0)
            self.assertLess(abs(y - 100.0), 2.25, 'inside a road\'s carriageway')
        lines = [r for r in rows if r[0] == 'puddles_c']
        self.assertTrue(lines)
        for r in lines:
            self.assertAlmostEqual(abs(r[2] - 100.0), rk.GAUGE / 2, places=3)
            self.assertTrue(2.9 <= 2 * rk.PUDDLE['puddles_c'][0] * r[7] <= 4.2, 'a wheel line\'s pool is 2.9-4.1 m long')
            self.assertLessEqual(r[7] / r[8], 1.8, 'and never drawn out into a sliver: the texture\'s rim would smear')

    def test_the_same_road_gives_the_same_puddles(self):
        self.assertEqual(self.rows(), self.rows())

    def test_no_puddle_is_drawn_out_past_the_inspectors_stretch(self):
        rows = self.rows()
        self.assertTrue(rows)
        self.assertTrue(all(max(sx, sy) / min(sx, sy) <= rk.STRETCH_MAX + 1e-9 for *_, sx, sy in rows))

    def test_every_rim_point_is_on_the_ground(self):
        """The mesh's corners, turned as the builder reads rotation_euler, stand LIFT over the ground within the tolerance."""
        tilted = lambda x, y: dip(x, y) + 0.03 * (y - 100.0)           # noqa: E731  (a 1.7 degree crossfall)
        rows = self.rows(ground=tilted)
        self.assertTrue(rows)
        for n, x, y, z, roll, pitch, yaw, sx, sy in rows:
            R = settlements._euler_matrix(roll, pitch, yaw)
            hl, hw = rk.PUDDLE[n][0] * sx, rk.PUDDLE[n][1] * sy
            for u, v in ((-1, -1), (-1, 1), (1, -1), (1, 1), (0, 0)):
                wx, wy, wz = np.array([x, y, z]) + R @ np.array([u * hl, v * hw, 0.0])
                self.assertLess(abs(wz - rk.LIFT - tilted(wx, wy)), rk.FLAT_TOL + 0.01, (n, u, v))
            self.assertTrue(abs(roll) > 0.005 or abs(pitch) > 0.005, 'tilted to the crossfall')

    def test_no_puddle_on_ground_that_cannot_hold_water(self):
        bumpy = lambda x, y: dip(x, y) + 0.25 * math.sin(y * 4.0)     # noqa: E731
        self.assertEqual(self.rows(ground=bumpy), [])
        steep = lambda x, y: dip(x, y) + 0.12 * (y - 100.0)           # noqa: E731  (a 7 degree crossfall)
        self.assertEqual(self.rows(ground=steep), [])

    def test_not_at_a_settlement_a_river_a_ford_a_bridge_or_on_a_footpath(self):
        self.assertEqual(self.rows(settlements=[(230.0, 100.0, 40.0)]), [])
        self.assertEqual(self.rows(water_at=lambda x, y: 49.0), [])
        self.assertTrue(self.rows(water_at=lambda x, y: float('nan')))
        for fl in ('ford', 'bridge', 'footpath'):
            self.assertEqual(self.rows(road=dict(flags=[fl])), [], fl)
        self.assertEqual(self.rows(road=dict(surface='pebbles')), [])

    def test_no_puddle_where_ways_meet(self):
        other = dict(id=99, tier=3, flags=['footpath'], pts=[(203.0, float(y)) for y in range(0, 201, 20)])
        self.assertEqual(rk.puddles([road(STRAIGHT), other], dip, log=lambda *_: None), [])
        far = dict(id=99, tier=3, flags=['footpath'], pts=[(260.0, float(y)) for y in range(0, 201, 20)])
        self.assertTrue(rk.puddles([road(STRAIGHT), far], dip, log=lambda *_: None))

    def test_a_tracks_pools_stay_inside_its_carriageway(self):
        for sid in range(40):
            for n, x, y, z, roll, pitch, yaw, sx, sy in rk.puddles([road(STRAIGHT, tier=3, sid=sid)], dip, log=lambda *_: None):
                self.assertLess(abs(y - 100.0) + rk.PUDDLE[n][1] * sy, ng.WAYS['track'][0])

    def test_a_track_gets_wheel_lines_only(self):
        for sid in range(40):
            rows = rk.puddles([road(STRAIGHT, tier=3, sid=sid)], dip, log=lambda *_: None)
            self.assertTrue(all(r[0] == 'puddles_c' for r in rows))

    def test_r138_puddles_of_many_looks_never_two_alike_in_one_hollow(self):
        """The sameness score's look (sameness.looks: mesh and each axis' size in 10 % steps) over eight 4 km ways with a hollow
        every 64 m: the R-127 kit's 24 looks gave copies among pairs within 50 / 200 / 1000 m of 10 / 11 / 9 %."""
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'inspector'))
        import sameness as S
        g = lambda x, y: 50.0 + 0.25 * math.cos(2 * math.pi * x / 64.0)     # noqa: E731
        ways = [road([(float(x), 300.0 * k) for x in range(0, 4001, 20)], tier=2 if k % 3 else 3, flags=['track'] if k % 3 == 0 else [], sid=k)
                for k in range(1, 9)]
        rows = rk.puddles(ways, g, log=lambda *_: None)
        self.assertGreater(len(rows), 800)
        M = np.array([[[math.cos(w) * sx, -math.sin(w) * sy, 0, x], [math.sin(w) * sx, math.cos(w) * sy, 0, y], [0, 0, 1, z]]
                      for n, x, y, z, roll, pitch, w, sx, sy in rows])
        size, pose = S.looks(M)
        ids = {k: i for i, k in enumerate(sorted(rk.PUDDLE))}
        r = S.repeats(M[:, :2, 3], np.array([ids[q[0]] for q in rows]), size, pose)
        self.assertLess(r['alike'][0], 0.01, r['alike'])
        self.assertLess(max(r['alike']), 0.05, r['alike'])
        self.assertGreaterEqual(r['looks'], 60)
        for n, x, y, z, roll, pitch, w, sx, sy in rows:
            self.assertLessEqual(max(sx / sy, sy / sx), rk.STRETCH_MAX + 1e-9, 'never drawn out into a sliver')

    def test_hollows_close_together_share_one_wet_place(self):
        two = lambda x, y: min(dip(x, y, at=180.0, half=12.0), dip(x, y, at=215.0, half=12.0))   # noqa: E731
        rows = rk.puddles([road(STRAIGHT)], two, log=lambda *_: None)
        self.assertLess(max(r[1] for r in rows) - min(r[1] for r in rows), 12.0)

    def test_the_xml_is_one_group_of_native_prefabs(self):
        rows = self.rows()
        xs = rk.add('<scene><entities>\n</entities></scene>', rows)
        self.assertEqual(xs.count('<game_entity name="cwe_road_puddles"'), 1)
        self.assertEqual(len(re.findall(r'prefab="puddles_[abc]"', xs)), len(rows))
        self.assertNotIn('decal', xs)
        self.assertTrue(xs.endswith('</entities></scene>'))
        self.assertEqual(rk.add('<scene><entities>\n</entities></scene>', []), '<scene><entities>\n</entities></scene>')


class Fringe(unittest.TestCase):
    def test_it_grows_beside_the_road_never_on_it(self):
        n = 64
        band = np.zeros((n, n), np.float32); band[:, 20:44] = 1.0
        cover = np.zeros((n, n), np.float32); cover[:, 27:37] = 1.0; cover[:, 25:27] = cover[:, 37:39] = 0.5
        land = np.ones((n, n), bool); land[:8] = False
        noise = np.tile(np.linspace(0.0, 1.0, n)[:, None], (1, n))
        m = rk.fringe(band, cover, land, noise)
        self.assertFalse(m[:, 25:39].any(), 'the carriageway and its worn margin stay bare')
        self.assertFalse(m[:, :20].any() or m[:, 44:].any(), 'and the land past the band is the land\'s own')
        self.assertFalse(m[:8].any(), 'no fringe in the water')
        share = m[8:, 20:25].mean()
        self.assertTrue(0.35 < share < 0.75, share)
        self.assertFalse(m[noise >= rk.FRINGE_SHARE].any(), 'runs with gaps: the short verge shows between')

    def test_the_role_is_an_extra_on_the_free_road_slot_and_off_by_default(self):
        d = ng.EXTRA_FLORA[ng.ROAD_VERGE]
        self.assertEqual(d['host'], 'road')
        self.assertEqual([r for r, v in ng.EXTRA_FLORA.items() if v['host'] == 'road'], [ng.ROAD_VERGE], 'one extra a host slot')
        self.assertTrue(d['opt']['only_extra'])
        self.assertFalse(ng.ROAD_KIT[0])
        self.assertNotIn(ng.ROAD_VERGE, ng.DRY_MEADOW)

    def test_tracks_and_footpaths_keep_their_short_verge(self):
        self.assertEqual(rk.FRINGE_KINDS, ('highway', 'road'))
        self.assertTrue(set(rk.FRINGE_KINDS) <= set(ng.WAYS))

    def test_its_kinds_are_native_streamed_and_under_a_riders_eye(self):
        import xml.etree.ElementTree as ET
        game = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
        if not os.path.isdir(game):
            self.skipTest('no game install')
        kinds = {}
        for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
            p = os.path.join(game, m, 'ModuleData', 'flora_kinds.xml')
            if os.path.exists(p):
                for k in ET.parse(p).getroot().iter('flora_kind'):
                    kinds.setdefault(k.get('name'), k)
        for e in ng.ROAD_VERGE_DEF['opt']['meshes_extra']:
            k = kinds.get(e[0])
            self.assertIsNotNone(k, e[0])
            self.assertLessEqual(float(k.get('view_distance', '0')), 300.0, e[0])
            self.assertLess(e[4], 1.6, 'no size that turns a herb into a bush')
        total = sum(e[1] ** 2 for e in ng.ROAD_VERGE_DEF['opt']['meshes_extra'])
        self.assertLess(total, 4900, 'fewer plants a m2 than the corn strips\' wheat, which the R1 ride crosses inside the frame bar')


if __name__ == '__main__':
    unittest.main()
