"""python -I tools/design/things_to_do/road_table_test.py"""
import importlib.util
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('rt', ROOT / 'road_table.py')
rt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(rt)


class Tests(unittest.TestCase):
    def test_the_longest_gap_is_the_greatest_wait_between_things_and_the_ends(self):
        self.assertEqual(rt.longest_gap([100.0, 400.0], 1000.0), 600.0)
        self.assertEqual(rt.longest_gap([], 1000.0), 1000.0)
        self.assertEqual(rt.longest_gap([900.0], 1000.0), 900.0)

    def test_a_place_passed_twice_counts_at_each_pass(self):
        # a road out and back along the same line, a place 40 m off it at 500 m
        there = [(float(i), 0.0, float(i)) for i in range(0, 1001, 10)]
        back = [(float(1000 - i), 0.0, float(1000 + i)) for i in range(10, 1001, 10)]
        ats = rt.passes(there + back, 500.0, 40.0, 60.0)
        self.assertEqual(len(ats), 2)
        self.assertAlmostEqual(ats[0], 500.0, delta=15)
        self.assertAlmostEqual(ats[1], 1500.0, delta=15)
        self.assertEqual(rt.passes(there, 500.0, 70.0, 60.0), [])                    # too far
        self.assertEqual(len(rt.passes(there, 500.0, 40.0, 60.0)), 1)

    def test_a_settlement_in_view_ends_the_gap_while_it_is_in_view(self):
        samples = [(0.0, 0.0, 10.0 * i) for i in range(101)]        # a 1 km road, a sample every 10 m
        marks = [i in range(50, 61) for i in range(101)]             # in view 500 to 600 m
        self.assertAlmostEqual(rt.gap_with_cover([], 1000.0 / rt.PACE, samples, marks), 500.0 / rt.PACE, places=3)
        marks2 = [False] * 101
        self.assertAlmostEqual(rt.gap_with_cover([200.0 / rt.PACE], 1000.0 / rt.PACE, samples, marks2), 800.0 / rt.PACE, places=3)

    def test_passed_is_within_60_m_of_the_edge_and_in_view_is_further(self):
        samples = [(0.0, 0.0, 0.0), (1000.0, 0.0, 1000.0)]
        sett = [('v', 'village', 500.0, 100.0, 45.0), ('far', 'village', 500.0, 5000.0, 45.0), ('home', 'town', 0.0, 0.0, 100.0)]
        samples = [(float(i), 0.0, float(i)) for i in range(0, 1001, 10)]
        marks, passed = rt.covered(samples, sett, 'home')
        self.assertEqual(passed, {'v'})                              # its edge is 55 m off the road
        self.assertTrue(any(marks))
        marks, passed = rt.covered(samples, [('v', 'village', 500.0, 500.0, 45.0)], 'home')
        self.assertEqual(passed, set())
        self.assertFalse(any(marks))                                 # 455 m off its edge is past a village's 250 m
        marks, _ = rt.covered(samples, [('c', 'castle', 500.0, 500.0, 45.0)], 'home')
        self.assertTrue(any(marks))                                  # a castle is plainly seen from 600 m

    def test_work_within_150_m_of_the_road_counts_at_its_hours_and_days(self):
        samples = [(float(i), 0.0, float(i)) for i in range(0, 1001, 10)]
        work = [dict(x=500.0, y=100.0, radius=90.0, d0=22, d1=24, h0=6.0, h1=18.0, people=4, op='', village=''),
                dict(x=500.0, y=500.0, radius=90.0, d0=22, d1=24, h0=6.0, h1=18.0, people=4, op='', village=''),
                dict(x=200.0, y=100.0, radius=10.0, d0=30, d1=40, h0=6.0, h1=18.0, people=1, op='', village='')]
        marks, gangs = rt.work_marks(samples, work, 22, 12.0)
        self.assertEqual(gangs, {0})                                 # 100 m off; the second is 500 m, the third is another day
        self.assertTrue(marks[50])
        self.assertFalse(marks[0])
        self.assertEqual(rt.work_marks(samples, work, 22, 5.0)[1], set())    # before the hour it starts
        self.assertEqual(rt.work_marks(samples, work, 25, 12.0)[1], set())

    def test_a_road_flow_is_the_campaigns_journeys_on_its_segments(self):
        flow = rt.gather_flow([dict(src='campaign', per_day='2.5', path_ids='r3;r4;p1'), dict(src='run', per_day='9', path_ids='r3'), dict(src='campaign', per_day='1', path_ids='r4')])
        self.assertEqual(dict(flow), {3: 2.5, 4: 3.5})


if __name__ == '__main__':
    unittest.main()
