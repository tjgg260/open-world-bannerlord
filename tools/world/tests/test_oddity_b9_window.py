"""Offline test for oddity_gate B9 on a window build: a re-levelled river port's point is map metres in the build log. Run:
    python -I tools/world/tests/test_oddity_b9_window.py
(from claude/oddity-b9-window e8c7a6e0; the rest of test_oddity_b9.py tests code that is still on the hw4 tree)
"""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import oddity_gate as og  # noqa: E402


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
