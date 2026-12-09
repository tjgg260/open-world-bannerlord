"""Offline tests for tools/check_test_words.py (run: python -I -m unittest discover -s tools/tests -p "test_check_test_words.py")."""
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import check_test_words as ctw  # noqa: E402


class NeverSet(unittest.TestCase):
    def test_d079_road_ruts_in_the_words_is_refused(self):
        # (vc12 run words carried new_switches.py's all-on list: road_ruts=1 among dozens of set: words)
        bad = ctw.check('livingnew native 1 set:wildlife_artem_animals=1 set:road_ruts=1 set:compass_hud=0')
        self.assertEqual(len(bad), 1, bad)
        self.assertIn('D079', bad[0])
        self.assertTrue(ctw.check('play set:road_ruts_native_maps=1'))
        self.assertTrue(ctw.check('play set:road_ruts=true'))

    def test_the_fixed_values_and_other_keys_pass(self):
        self.assertEqual(ctw.check('play set:road_ruts=0 set:road_ruts_native_maps=0 set:road_ruts_radius=1 set:not_road_ruts=1'), [])
        self.assertEqual(ctw.check(''), [])

    def test_a_run_file_and_the_profile(self):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / 'run.txt'
            p.write_text('# road_ruts=1 in a comment is fine\nroad_ruts_radius=150\nroad_ruts=1\n', encoding='utf-8')
            self.assertEqual(len(ctw.check(files=[p])), 1)
        self.assertEqual(ctw.check(profile=True), [], 'the shipping profile sets no never-set lever')

    def test_a_defect_row_can_say_never_set(self):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / 'DEFECTS.md'
            p.write_text('| D200 | 2 | x | y | never set: `glow_boost=2` (it blinds) | open |\n', encoding='utf-8')
            never = ctw.load(defects=[p])
            self.assertTrue(ctw.check('play set:glow_boost=2', never=never))
            self.assertIn('D200', ctw.check('play set:glow_boost=2', never=never)[0])
            self.assertEqual(ctw.check('play set:glow_boost=1', never=never), [])

    def test_main_exits_1_on_a_hit(self):
        self.assertEqual(ctw.main(['--mode', 'play set:road_ruts=1']), 1)
        self.assertEqual(ctw.main(['--mode', 'play set:road_ruts=0', '--profile']), 0)


if __name__ == '__main__':
    unittest.main()
