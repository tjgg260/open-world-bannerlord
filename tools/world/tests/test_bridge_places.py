"""Offline tests for bridge_places. Run: python -I tools/world/tests/test_bridge_places.py"""
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import bridge_places as bp  # noqa: E402


def br(x, y, span):
    return dict(a=(x - span / 2, y), b=(x + span / 2, y))


class Places(unittest.TestCase):
    def test_bridges_apart_are_places_of_their_own(self):
        ok, line = bp.check([br(0, 0, 40), br(0, 200, 40)])
        self.assertTrue(ok, line)
        self.assertIn('2 bridges at 2 places, 0 places', line)

    def test_bridges_through_each_other_are_one_place(self):
        ok, line = bp.check([br(0, 0, 40), br(10, 30, 40), br(0, 500, 40)], origin=(1000.0, 2000.0))
        self.assertFalse(ok)
        self.assertIn('3 bridges at 2 places, 1 places with more than one -- (1000,2000) 2', line)

    def test_a_chain_is_one_place(self):
        self.assertEqual([len(g) for g in bp.places([br(0, 0, 40), br(0, 44, 40), br(0, 88, 40)])], [3])

    def test_the_rule_is_half_the_spans_and_five_metres(self):
        self.assertTrue(bp.check([br(0, 0, 40), br(0, 45, 40)])[0])
        self.assertFalse(bp.check([br(0, 0, 40), br(0, 44.9, 40)])[0])

    def test_no_bridges(self):
        self.assertTrue(bp.check([])[0])


if __name__ == '__main__':
    unittest.main()
