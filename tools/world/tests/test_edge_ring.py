"""Offline test for --drop-edge-ring (D035) and the backdrop census. Run:
    python -I tools/world/tests/test_edge_ring.py
"""
import os
import sys
import unittest
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import backdrop_census as bc  # noqa: E402
import bake_entities as be  # noqa: E402
import settlements as stl  # noqa: E402

RING = '<game_entity prefab="mountain_border_a"><transform position="611.8, 690.3, 4.7"/></game_entity>'
NEAR = ['mountain_border_b', 'mountain_border_c', 'mountain_border_long_a', 'mountain_border_ab', 'map_mountain_rock_d', 'rock_cliff_d', 'valley_mountain_a']


def ent(p):
    return ET.fromstring(f'<game_entity prefab="{p}"/>')


class EdgeRing(unittest.TestCase):
    def tearDown(self):
        stl.DROP_EDGE_RING[0] = False

    def test_off_changes_nothing(self):
        self.assertFalse(be._drop(ET.fromstring(RING)))
        self.assertEqual(stl.backdrop_key(), stl.FAR_BACKDROP.pattern)

    def test_on_drops_the_ring_as_prefab_name_and_mesh(self):
        stl.DROP_EDGE_RING[0] = True
        self.assertTrue(be._drop(ET.fromstring(RING)))
        self.assertTrue(be._drop(ET.fromstring('<game_entity name="mountain_border_a"/>')))
        self.assertTrue(be._drop(ET.fromstring('<game_entity name="x"><components><meta_mesh_component name="mountain_border_a"/></components></game_entity>')))
        self.assertNotEqual(stl.backdrop_key(), stl.FAR_BACKDROP.pattern)

    def test_on_keeps_the_small_pieces(self):
        stl.DROP_EDGE_RING[0] = True
        for p in NEAR:
            self.assertFalse(be._drop(ent(p)), p)

    def test_terrain_filter_is_not_touched(self):
        stl.DROP_EDGE_RING[0] = True
        self.assertIsNone(stl.FAR_BACKDROP.search('mountain_border_a'))     # (it also decides the settlements' own ground)

    def test_builder_census_sees_it(self):
        self.assertEqual(be.ring_census(RING), 1)
        self.assertEqual(be.ring_census('<meta_mesh_component name="mountain_border_a"/>' + ''.join(f'<game_entity prefab="{p}"/>' for p in NEAR)), 1)


class SizeCensus(unittest.TestCase):
    def test_a_ring_of_any_name_fails_and_the_rest_passes(self):
        rows = {('prefab', 'some_new_ring'): [(0.716, 'castle_B2'), (0.716, 'castle_B3')], ('prefab', 'nord_cliff_04'): [(1.2, 'castle_N1')], ('prefab', 'sp_x'): [(1, 'a')]}
        out, unknown = bc.find(rows, lambda k, n: {'some_new_ring': 4790.0, 'nord_cliff_04': 197.0}.get(n))
        self.assertEqual([(r[2], r[3], r[4]) for r in out], [('some_new_ring', 2, ['castle_B2', 'castle_B3'])])
        self.assertEqual(unknown, ['sp_x'])


if __name__ == '__main__':
    unittest.main()
