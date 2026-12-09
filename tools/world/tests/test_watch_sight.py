"""R-156 4b, watch_sight: a fire must be seen. python -I tools/world/tests/test_watch_sight.py"""
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import watch_sight as ws  # noqa: E402

SP = 12.5
N = 801          # 10 km of coarse ground


def flat():
    return ws.Ground(np.zeros((N, N)), SP)


def ridge(at_x, h, width=40.0):
    """A north-south ridge h m high at x = at_x."""
    x = np.arange(N) * SP
    row = np.where(np.abs(x - at_x) < width / 2, h, 0.0)
    return ws.Ground(np.tile(row, (N, 1)), SP)


def site(i, kind, owner, x, y, template=''):
    return dict(id=i, kind=kind, owner=owner, x=x, y=y, template=template)


CASTLE = {'castle_A': dict(kind='castle', at=(1000.0, 5000.0), gate=(1000.0, 5000.0))}


class Sight(unittest.TestCase):
    def test_flat_ground_is_seen(self):
        self.assertTrue(ws.sees(flat(), (1000, 1000), 10, (5000, 1000), 4))

    def test_a_ridge_between_blocks_it(self):
        self.assertFalse(ws.sees(ridge(3000, 30), (1000, 1000), 10, (5000, 1000), 4))

    def test_a_tower_tall_enough_sees_over_a_low_ridge(self):
        # the ridge at the middle 3 m high: tops of 10 m and 4 m pass 7 m over it
        self.assertTrue(ws.sees(ridge(3000, 3), (1000, 1000), 10, (5000, 1000), 4))

    def test_the_earth_drops_away_over_distance(self):
        # at 9.9 km two eyes 1 m up on a flat plain no longer see each other (drop ~ d^2 / 8R = 2.2 m at the middle)
        self.assertFalse(ws.sees(flat(), (10, 10), 1, (9910, 10), 1))


class Chain(unittest.TestCase):
    def test_a_station_that_sees_its_castle_hands_to_it(self):
        r = ws.chain(flat(), [site('t1', 'tower', 'castle_A', 4000, 5000)], CASTLE)
        self.assertEqual(r['t1']['next'], 'owner')
        self.assertEqual(r['t1']['hops'], 1)

    def test_a_station_behind_a_ridge_passes_through_one_that_sees_both(self):
        # ridge at x=6000 hides t_far (x=8000) from the castle (x=1000), and the tower t_near on the ridge's crest sees both
        g = ridge(6000, 40, width=60)
        sites = [site('t_near', 'tower', 'castle_A', 6000, 5000), site('t_far', 'beacon', 'castle_A', 8000, 5000)]
        r = ws.chain(g, sites, CASTLE)
        self.assertEqual(r['t_near']['next'], 'owner')
        self.assertEqual(r['t_far']['next'], 't_near')
        self.assertEqual(r['t_far']['hops'], 2)

    def test_a_station_nothing_sees_is_blind(self):
        g = ridge(3000, 60)
        r = ws.chain(g, [site('t1', 'tower', 'castle_A', 5000, 5000)], CASTLE)
        self.assertEqual(r['t1']['next'], '')
        self.assertEqual(ws.census(r).count('1 blind'), 1)

    def test_another_owners_station_is_never_a_hop(self):
        g = ridge(6000, 40, width=60)
        cs = dict(CASTLE, castle_B=dict(kind='castle', at=(9500.0, 9500.0), gate=(9500.0, 9500.0)))
        sites = [site('t_near', 'tower', 'castle_B', 6000, 5000), site('t_far', 'beacon', 'castle_A', 8000, 5000)]
        r = ws.chain(g, sites, cs)
        self.assertEqual(r['t_far']['next'], '')

    def test_the_shortest_seen_path_wins(self):
        sites = [site('a', 'tower', 'castle_A', 3000, 5000), site('b', 'tower', 'castle_A', 5000, 5000)]
        r = ws.chain(flat(), sites, CASTLE)
        self.assertEqual(r['b']['next'], 'owner')       # on flat ground it sees the castle itself: no detour

    def test_an_owner_outside_the_window_is_marked(self):
        r = ws.chain(flat(), [site('t1', 'tower', 'castle_Z', 4000, 5000)], CASTLE)
        self.assertEqual(r['t1']['owner_out'], 1)
        self.assertEqual(r['t1']['next'], '')


class Watch(unittest.TestCase):
    def test_road_within_reach_and_in_sight_counts(self):
        road = [np.array([[3000.0, 4000.0], [3000.0, 6000.0]])]
        self.assertAlmostEqual(ws.watch_m(flat(), site('t', 'tower', 'x', 4000, 5000), road), 2000.0, delta=30)

    def test_road_behind_a_ridge_is_not_watched(self):
        road = [np.array([[3000.0, 4000.0], [3000.0, 6000.0]])]
        self.assertEqual(ws.watch_m(ridge(3500, 60), site('t', 'tower', 'x', 4000, 5000), road), 0.0)


class Files(unittest.TestCase):
    def test_run_reads_and_writes_the_module_files(self):
        with tempfile.TemporaryDirectory() as d:
            A = np.zeros((2, N, N)); A[1, 0, 0] = SP
            np.save(os.path.join(d, 'terrain_coarse_plan_sc.npy'), A)
            with open(os.path.join(d, 'wilderness_sites_sc.tsv'), 'w', encoding='utf-8') as fh:
                fh.write('# frame\n# id\tkind\n')
                fh.write('\t'.join(['t1', 'tower', 'vlandia', 'castle_A', '4000', '5000', '0', '0', '12', '', 'timber_tower_mound']) + '\n')
                fh.write('\t'.join(['inn1', 'inn', 'vlandia', 'castle_A', '4000', '5000', '0', '0', '12', '', 'coaching_inn']) + '\n')
            with open(os.path.join(d, 'native_settlements_sc.tsv'), 'w', encoding='utf-8') as fh:
                fh.write('castle_A\tcastle\t1000\t5000\t1000\t5000\t100\t100\n')
            lines = []
            rows = ws.run(d, 'sc', log=lines.append)
            self.assertEqual(list(rows), ['t1'])
            out = ws._lines(os.path.join(d, 'watch_chain_sc.tsv'))
            self.assertEqual(out[1].split('\t')[:5], ['id', 'owner', 'kind', 'sees_owner', 'next'])
            self.assertEqual(out[2].split('\t')[4], 'owner')
            self.assertIn('1 see their owner', lines[0])


if __name__ == '__main__':
    unittest.main()
