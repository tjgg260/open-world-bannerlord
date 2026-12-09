"""Offline tests for painter_trees (R-137 Route A): python -I tools/world/painter_trees_test.py. No game data."""
import math
import os
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import painter_trees as pt  # noqa: E402


def entry(name, density, colony_r=0.0, colony_t=0.0, smin=(0.8, 0.8, 0.8), smax=(1.2, 1.2, 1.4)):
    return dict(name=name, density=density, d=density, smin=smin, smax=smax, colony_r=colony_r, colony_t=colony_t, seed=3)


LAYER = '''<layer name="ng_trees_conifer"><summer is_enabled="true" name="ng_trees_conifer"><textures/><meshes>
<mesh name="flora_tree_spruce_mix" index="0" density="20.000" seed_index="0" colony_radius="0.000" colony_threshold="0.000" size_min="0.650, 0.650, 0.650" size_max="1.550, 1.550, 1.750" weight_offset="0.500"/>
<mesh name="shrub__mix" index="1" density="3.000" seed_index="4" size_min="0.4, 0.4, 0.4" size_max="1, 1, 1" weight_offset="0.500"/>
<mesh name="cwe_near_flora_tree_spruce_mix" index="2" density="40.000" seed_index="7" weight_offset="0.500"/>
<mesh name="flora_grass_a" index="3" density="30.000" seed_index="9" weight_offset="0.500"/>
</meshes></summer></layer>'''
_S = LAYER[LAYER.index('<summer'):LAYER.index('</summer>') + len('</summer>')]
LAYER = LAYER.replace('</layer>', ''.join(_S.replace('summer', s_) for s_ in ('fall', 'winter', 'spring')) + '</layer>')
FK = {'flora_tree_spruce_mix': dict(tree=True, dm=1.0, bb=8.0, vd=5000.0), 'shrub__mix': dict(tree=True, dm=1.0, bb=2.0, vd=5000.0),
      'flora_grass_a': dict(tree=False, dm=1.0, bb=0.5, vd=60.0)}


class Scatter(unittest.TestCase):
    def full(self, res=129, w=1.0):
        return np.full((res, res), w, np.float32), np.zeros((res, res), np.float32)

    def test_count_matches_engine_density(self):
        # PLACE_C x d^2 a km^2 of weight over the threshold: d 20 over 1 km^2 -> 60,000
        W, h = self.full()
        r = pt.node_scatter(W, h, 1000.0, 0.0, 0.0, 'ng_trees_conifer', [entry('a', 20.0)], 0.5, {}, (0.0, 0.0))
        self.assertAlmostEqual(len(r['x']) / 60000.0, 1.0, delta=0.01)

    def test_threshold_is_a_step(self):
        # 0.49 everywhere: nothing (the engine keeps a candidate only above 1 - weight_offset); 0.51: all of it
        W, h = self.full(w=0.49)
        self.assertIsNone(pt.node_scatter(W, h, 500.0, 0, 0, 'L', [entry('a', 10.0)], 0.5, {}, (0, 0)))
        W, h = self.full(w=0.51)
        r = pt.node_scatter(W, h, 500.0, 0, 0, 'L', [entry('a', 10.0)], 0.5, {}, (0, 0))
        self.assertAlmostEqual(len(r['x']) / (150 * 100 * 0.25), 1.0, delta=0.03)

    def test_painted_outline_is_kept(self):
        # the left half painted: no tree right of it (beyond the bilinear half texel)
        W, h = self.full()
        W[:, 65:] = 0.0
        r = pt.node_scatter(W, h, 1000.0, 0, 0, 'L', [entry('a', 10.0)], 0.5, {}, (0, 0))
        step = 1000.0 / 128
        self.assertLess(r['x'].max(), 64.5 * step + 0.01)
        self.assertGreater(r['x'].max(), 63 * step)

    def test_deterministic_and_seeded_by_map_position(self):
        W, h = self.full()
        a = pt.node_scatter(W, h, 500.0, 0, 0, 'L', [entry('a', 8.0)], 0.5, {'a': 3}, (1628.0, 0.0))
        b = pt.node_scatter(W, h, 500.0, 0, 0, 'L', [entry('a', 8.0)], 0.5, {'a': 3}, (1628.0, 0.0))
        c = pt.node_scatter(W, h, 500.0, 0, 0, 'L', [entry('a', 8.0)], 0.5, {'a': 3}, (3256.0, 0.0))
        for k in ('x', 'y', 'yaw', 'sc', 'var'):
            self.assertTrue(np.array_equal(a[k], b[k]))
        self.assertFalse(np.array_equal(a['x'], c['x']))
        self.assertTrue(set(np.unique(a['var'])) <= {0, 1, 2})

    def test_size_from_the_layer(self):
        W, h = self.full()
        e = entry('a', 10.0, smin=(0.65, 0.65, 0.65), smax=(1.55, 1.55, 1.75))
        r = pt.node_scatter(W, h, 500.0, 0, 0, 'L', [e], 0.5, {}, (0, 0))
        self.assertGreaterEqual(r['sc'].min(), 0.65)
        self.assertLessEqual(r['sc'].max(), 1.55)
        self.assertLessEqual(r['sz'].max(), 1.75)
        self.assertTrue(np.all(r['sz'] >= r['sc'] - 1e-9))

    def test_ground_height(self):
        res = 65
        W = np.ones((res, res), np.float32)
        h = np.tile(np.linspace(0, 64, res, dtype=np.float32), (res, 1))     # rises 1 m a texel along x
        r = pt.node_scatter(W, h, 640.0, 0, 0, 'L', [entry('a', 5.0)], 0.5, {}, (0, 0))
        self.assertLess(np.abs(r['z'] - r['x'] / 10.0).max(), 1e-3)

    def test_colonies_cluster_and_continue_over_nodes(self):
        W, h = self.full()
        plain = pt.node_scatter(W, h, 1000.0, 0, 0, 'L', [entry('a', 7.0)], 0.5, {}, (0, 0))
        col = pt.node_scatter(W, h, 1000.0, 0, 0, 'L', [entry('a', 7.0, 30.0, 0.5)], 0.5, {}, (0, 0))
        self.assertLess(len(col['x']), 0.8 * len(plain['x']))
        self.assertGreater(len(col['x']), 0.2 * len(plain['x']))
        # the field is a function of map position alone: equal on both sides of a node border
        xs = np.array([1000.0 - 1e-6, 1000.0])
        v = pt.colony(xs, np.array([500.0, 500.0]), 30.0, 3)
        self.assertLess(abs(v[0] - v[1]), 1e-4)


class Layers(unittest.TestCase):
    XS = '<scene><layers>' + LAYER + '<layer name="ng_meadow_grass"><summer><meshes><mesh name="shrub__mix" index="0" density="3"/></meshes></summer></layer></layers></scene>'

    def test_strip_takes_trees_and_near_clones_keeps_the_rest(self):
        xs, gone = pt.strip_tree_meshes(self.XS, FK)
        self.assertEqual(gone, 12)                     # spruce, shrub (tree-flagged), the near clone; in 4 seasons
        self.assertIn('flora_grass_a', xs)
        self.assertNotIn('flora_tree_spruce_mix', xs)
        self.assertIn('index="0"', xs[xs.index('flora_grass_a') - 40:xs.index('flora_grass_a') + 40])
        # another layer's tree-flagged shrub stays (only the tree layers are emptied)
        self.assertIn('<mesh name="shrub__mix" index="0" density="3"/>', xs)
        self.assertIn('ng_trees_conifer', xs)

    def test_near_clones_refused_by_the_scatter(self):
        import ground_layers  # noqa: F401  (tools/world on the path)
        with self.assertRaises(ValueError):
            pt.tree_layers(self.XS, FK, keep={})

    def test_keep_scales_density(self):
        xs = self.XS.replace('<mesh name="cwe_near_flora_tree_spruce_mix" index="2" density="40.000" seed_index="7" weight_offset="0.500"/>', '')
        tl = pt.tree_layers(xs, FK, keep={'flora_tree_spruce_mix': 0.5})
        d = {e['name']: e['d'] for e in tl[0][2]}
        self.assertAlmostEqual(d['flora_tree_spruce_mix'], 10.0)
        self.assertAlmostEqual(d['shrub__mix'], 3.0)
        e = [e for e in tl[0][2] if e['name'] == 'flora_tree_spruce_mix'][0]
        self.assertEqual(e['smax'], (1.55, 1.55, 1.75))


class Instances(unittest.TestCase):
    def test_records_round_trip_through_the_spool_encoding(self):
        # what flora_cells.Spool.encode reads back: yaw, scale xy, scale z, upright
        a = dict(kind=np.array([0]), var=np.array([2]), x=np.array([10.0]), y=np.array([20.0]), z=np.array([3.0]),
                 yaw=np.array([1.0]), sc=np.array([0.9]), sz=np.array([1.3]))
        (name, var, f), = pt.to_instances(a, ['k'])
        self.assertEqual((name, var), ('k', 2))
        sc = math.sqrt(f[0] ** 2 + f[1] ** 2 + f[2] ** 2)
        sz = math.sqrt(f[8] ** 2 + f[9] ** 2 + f[10] ** 2)
        self.assertAlmostEqual(sc, 0.9, 6)
        self.assertAlmostEqual(sz, 1.3, 6)
        self.assertAlmostEqual(math.atan2(f[1], f[0]), 1.0, 6)
        self.assertEqual((f[2], f[6]), (0.0, 0.0))
        self.assertEqual(f[12:15], (10.0, 20.0, 3.0))


if __name__ == '__main__':
    unittest.main()
