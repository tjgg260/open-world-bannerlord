"""Offline test for oddity_gate B9's river-port rule (R-50): ribbon water counts as drawn water. Run:
    python -I tools/world/tests/test_oddity_b9.py
Numbers from cwe_naval_hw2 (build 11-15 15:30; tour 20261115_162707 shows the water at Rhotae's port):
- build log: "river port: town_EW6_port: re-levelled +6.3 m onto its river at 33.2 m at (23587,20166) ..."
- native_settlements: town_EW6_port at (23588.72, 20271.75), radius 130.4 m
- water_ribbons: line 315 near the river point -- k32 (23581, 20165) W 33.161 (the fall's top), then W 27.753 downstream
- no fill plane at 33.2 m within 330 m (B9 failed it: "a river port at 33.2 m with no water drawn at that level near it")
"""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import oddity_gate as og  # noqa: E402

PORT = (23588.72, 20271.75)
RADIUS = 130.4
LEVEL = 33.2
RIBBONS = [(23581.0, 20165.0, 33.161), (23579.0, 20165.0, 27.753), (23574.0, 20165.0, 27.753), (23561.0, 20165.0, 27.753),
           (23548.0, 20152.0, 27.753), (23536.0, 20140.0, 27.753)]


class RiverPortRibbons(unittest.TestCase):
    def test_rhotae_ribbon_counts(self):
        self.assertTrue(og.water_drawn_at(*PORT, RADIUS, LEVEL, [], RIBBONS))

    def test_planes_only_fails_as_hw2_did(self):
        self.assertFalse(og.water_drawn_at(*PORT, RADIUS, LEVEL, [], []))

    def test_ribbon_at_another_level_does_not_count(self):
        self.assertFalse(og.water_drawn_at(*PORT, RADIUS, LEVEL, [], [r for r in RIBBONS if r[2] < 30.0]))

    def test_ribbon_too_far_does_not_count(self):
        far = [(PORT[0] + RADIUS + 250.0, PORT[1], 33.161)]
        self.assertFalse(og.water_drawn_at(*PORT, RADIUS, LEVEL, [], far))

    def test_plane_still_counts(self):
        self.assertTrue(og.water_drawn_at(*PORT, RADIUS, LEVEL, [(23600.0, 20200.0, 33.4)], []))


class WindowRiverPorts(unittest.TestCase):
    """cwe_naval_rm89c3 (window origin 11396, 16280): the log's point is map metres, the heights are window-local."""
    LOG = ('river port: town_V3_port: re-levelled +3.6 m onto its river at 30.5 m at (11568,25139) (165 m off, line 10 point 46)\n'
           'river port: town_EW1_port: its river at 26.9 m, 131 m off -- already there\n')

    def test_window_point_is_window_local(self):
        self.assertEqual(og.river_ports(self.LOG, (11396.0, 16280.0)), {'town_V3_port': (30.5, 172.0, 8859.0)})

    def test_whole_map_point_is_kept(self):
        self.assertEqual(og.river_ports(self.LOG), {'town_V3_port': (30.5, 11568.0, 25139.0)})

    def test_origin_is_read_from_the_scene_map(self):
        import tempfile
        with tempfile.TemporaryDirectory() as d:
            self.assertEqual(og.window_origin(d, 's'), (0.0, 0.0))
            with open(os.path.join(d, 'native_scene_map_s.txt'), 'w', encoding='utf-8') as f:
                f.write('scale=50.0\ncx0=11396.000\ncy0=16280.000\n')
            self.assertEqual(og.window_origin(d, 's'), (11396.0, 16280.0))


if __name__ == '__main__':
    unittest.main()
