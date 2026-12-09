"""Offline tests for river_data.crop / --river-network-full (2026-11-22: the rm89 window's own network cut rivers off from the sea). Run:
    python -I tools/world/tests/test_river_crop.py
"""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import river_data as rd  # noqa: E402

STEP = 10.0


def line(i, x0, y0, x1, y1, n, down=-1, mouth=False, kind='navigable', sea=True, s0=1000.0, s1=0.0):
    pts = np.stack([np.linspace(x0, x1, n), np.linspace(y0, y1, n)], 1)
    return dict(id=i, kind=kind, sea=sea, pts=pts, w=np.full(n, 100.0), flow=np.tile([1.0, 0.0], (n, 1)), s=np.linspace(s0, s1, n), cells=[(0, 0)] * n,
                down=down, mouth=mouth, bridge=False)


class Crop(unittest.TestCase):
    WIN = (1000.0, 1000.0)
    SIZE = 500.0

    def crop(self, lines, plan=None):
        return rd.crop(lines, self.WIN, self.SIZE, STEP, plan)

    def test_a_river_leaving_the_window_keeps_its_sea_link_and_direction(self):
        # (it runs east through the window to a mouth outside: the window's own network called this landlocked)
        ln = line(7, 1100, 1250, 1900, 1250, 81, mouth=True)
        out = self.crop([ln])
        self.assertEqual(len(out), 1)
        m = out[0]
        self.assertTrue(m['sea'])
        self.assertTrue(m['cut'])
        self.assertFalse(m['mouth'])                                    # its mouth is outside
        self.assertEqual(m['down'], -1)
        self.assertEqual(m['full_id'], 7)
        self.assertTrue(np.all(np.diff(m['s']) < 0))                    # still falling to the sea, so upstream is upstream
        self.assertLess(float(m['pts'][:, 0].max()), 1500.0)

    def test_links_inside_the_window_are_kept(self):
        up = line(3, 1100, 1400, 1250, 1300, 16, down=4)
        dn = line(4, 1250, 1300, 1450, 1100, 25, mouth=True)
        out = self.crop([up, dn])
        by = {m['full_id']: m for m in out}
        self.assertEqual(by[3]['down'], by[4]['id'])
        self.assertTrue(by[4]['mouth'])
        self.assertFalse(by[4]['cut'])

    def test_a_line_crossing_twice_becomes_two(self):
        pts = np.array([[950.0 + 20 * k, 1250.0] for k in range(5)] + [[1060.0 + 10 * k, 1250.0] for k in range(5)])
        ln = line(1, 0, 0, 0, 0, len(pts))
        ln['pts'] = np.concatenate([pts, [[1000.0 + 20 * k, 960.0] for k in range(5)], [[1100.0, 1250.0 + 10 * k] for k in range(5)]])
        n = len(ln['pts'])
        ln['w'], ln['flow'], ln['s'], ln['cells'] = np.full(n, 100.0), np.tile([1.0, 0.0], (n, 1)), np.linspace(1000, 0, n), [(0, 0)] * n
        out = self.crop([ln])
        self.assertEqual([m['full_k0'] for m in out][:1], [3])
        self.assertGreaterEqual(len(out), 2)
        self.assertEqual(len({m['id'] for m in out}), len(out))

    def test_navigation_opens_at_the_cut_only_where_the_full_plan_is_navigable(self):
        ln = line(7, 1100, 1250, 1900, 1250, 81)
        plan = {'lines': [{'line': 7, 'pts': [[0, 0, 0, k >= 10, 0, 0] for k in range(81)]}]}
        self.assertTrue(self.crop([ln], plan)[0]['cut_open'])
        plan['lines'][0]['pts'] = [[0, 0, 0, False, 0, 0] for _ in range(81)]
        self.assertFalse(self.crop([ln], plan)[0]['cut_open'])
        self.assertNotIn('cut_open', self.crop([ln])[0])                  # (no plan: the plan's own relink rule)

    def test_lines_outside_are_left_out_and_cells_are_local(self):
        a = line(1, 100, 100, 300, 300, 10)
        b = line(2, 1200, 1200, 1300, 1300, 11)
        b['cells'] = [(120 + k, 120 + k) for k in range(11)]
        out = self.crop([a, b])
        self.assertEqual([m['full_id'] for m in out], [2])
        self.assertEqual(out[0]['cells'][0], (20, 20))

    def test_cut_closes_navigation_in_the_plan(self):
        import rivers
        ln = self.crop([line(7, 1100, 1250, 1900, 1250, 81)], {'lines': [{'line': 7, 'pts': [[0, 0, 0, False, 0, 0]] * 81}]})[0]
        H = np.full((60, 60), -2.0, np.float32)
        rivers.NAV_RELINK[0] = True
        try:
            rivers.plan([ln], H, STEP, 0.0, [], budget=28.0, origin=self.WIN, log=lambda *_: None)
        finally:
            rivers.NAV_RELINK[0] = False
        self.assertFalse(np.any(ln['nav']))
        ln2 = self.crop([line(7, 1100, 1250, 1900, 1250, 81)], {'lines': [{'line': 7, 'pts': [[0, 0, 0, True, 0, 0]] * 81}]})[0]
        rivers.plan([ln2], H, STEP, 0.0, [], budget=28.0, origin=self.WIN, log=lambda *_: None)
        self.assertTrue(np.all(ln2['nav']))


class SameNetwork(unittest.TestCase):
    """The check that would have caught rm89: the window's rivers against the full map's inside it."""

    WIN, SIZE = (1000.0, 1000.0), 1000.0

    def full(self):
        a = line(1, 1300, 1300, 1800, 1300, 51)
        b = line(2, 1300, 1600, 1800, 1600, 51, kind='stream', sea=False, s0=500.0, s1=500.0)
        a['pts'] = a['pts'] + 5.0
        b['pts'] = b['pts'] + 5.0
        return [a, b]

    def check(self, lines):
        return rd.same_network(lines, self.full(), self.WIN, self.SIZE, STEP, margin=50.0)

    def test_the_crop_itself_is_the_same(self):
        r = self.check(rd.crop(self.full(), self.WIN, self.SIZE, STEP))
        self.assertEqual(r['differ_km'], 0.0, r)
        self.assertGreater(r['km'], 0.9)

    def copy(self, **kw):
        out = [dict(l) for l in rd.crop(self.full(), self.WIN, self.SIZE, STEP)]
        for l in out:
            if l['full_id'] == 1:
                l.update(kw)
        return out

    def test_a_wrong_sea_link_shows(self):
        r = self.check(self.copy(sea=False))
        self.assertGreater(r['by']['sea'], 0.4)
        self.assertGreater(r['share'], 30.0)

    def test_a_wrong_kind_shows(self):
        self.assertGreater(self.check(self.copy(kind='stream'))['by']['kind'], 0.4)

    def test_a_reversed_river_shows(self):
        l = [dict(m) for m in rd.crop(self.full(), self.WIN, self.SIZE, STEP)]
        for m in l:
            if m['full_id'] == 1:
                m['pts'] = m['pts'][::-1]
        self.assertGreater(self.check(l)['by']['direction'], 0.4)

    def test_missing_and_extra_rivers_show(self):
        kept = [m for m in rd.crop(self.full(), self.WIN, self.SIZE, STEP) if m['full_id'] == 2]
        r = self.check(kept)
        self.assertGreater(r['by']['missing'], 0.4)
        odd = line(9, 1300, 1450, 1800, 1450, 51)
        r = self.check(kept + [odd])
        self.assertGreater(r['by']['extra'], 0.4)

    def test_the_edge_is_left_out(self):
        near = line(1, 1005, 1300, 1030, 1300, 4)
        r = rd.same_network([near], [], self.WIN, self.SIZE, STEP, margin=200.0)
        self.assertEqual(r['km'], 0.0)


if __name__ == '__main__':
    unittest.main()
