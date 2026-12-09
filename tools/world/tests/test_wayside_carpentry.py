"""Offline tests for --wayside-carpentry (R-127 asset 8, wild_build.carpentry) and its game switches.
Run: python -I tools/world/tests/test_wayside_carpentry.py"""
import os
import re
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import wild_build as wb  # noqa: E402

REPO = os.path.join(HERE, '..', '..', '..')
RUNTIME = os.path.join(REPO, 'CalradiaWorldEngine', 'RuntimeAssets')
SRC = os.path.join(REPO, 'CalradiaWorldEngine', 'src')


def rows(n=400):
    return [('cwe_wayside_cross_vlandia', 100.0 + 37.3 * k, 2000.0 - 11.9 * k, float(k % 360), 0.0) for k in range(n)]


class Swap(unittest.TestCase):
    def test_only_the_markers_change_and_nothing_moves(self):
        custom = rows(40) + [('cwe_signpost', 5.0, 6.0, 90.0, 0.0), ('cwe_inn_vlandia', 7.0, 8.0, 10.0, 0.0), ('cwe_milestone_empire', 1.0, 2.0, 3.0, 0.5)]
        out = wb.carpentry(custom, RUNTIME)
        self.assertEqual(len(out), len(custom))
        for a, b in zip(custom, out):
            self.assertEqual(a[1:], b[1:])
            if a[0] == 'cwe_wayside_cross_vlandia':
                self.assertIn(b[0], ('cwe_wayside_cross_oak', 'cwe_wayside_cross_plain'))
            elif a[0] == 'cwe_signpost':
                self.assertEqual(b[0], 'cwe_signpost_oak')
            else:
                self.assertEqual(a[0], b[0])

    def test_about_one_cross_in_four_is_plain_and_the_same_every_time(self):
        out = wb.carpentry(rows(), RUNTIME)
        plain = sum(1 for r in out if r[0] == 'cwe_wayside_cross_plain')
        self.assertTrue(70 <= plain <= 130, plain)
        self.assertEqual(out, wb.carpentry(rows(), RUNTIME))
        # a cross keeps its kind when the rows around it change
        self.assertEqual(out[37], wb.carpentry(rows()[37:38], RUNTIME)[0])

    def test_a_missing_asset_leaves_the_row(self):
        with tempfile.TemporaryDirectory() as td:
            self.assertEqual(wb.carpentry(rows(8), td), rows(8))

    def test_every_new_name_is_a_runtime_asset(self):
        for new in wb.CARPENTRY.values():
            for n in new:
                self.assertTrue(os.path.exists(os.path.join(RUNTIME, n + '.json')), n)

    def test_the_new_crosses_are_still_shrines_to_the_game(self):
        # Wayside.cs finds its shrines by the asset name's start: a renamed cross must still be one
        with open(os.path.join(SRC, 'Gameplay', 'Alive', 'Wayside.cs'), encoding='utf-8') as fh:
            m = re.search(r'string\[\] Shrines = \{([^}]*)\}', fh.read())
        starts = re.findall(r'"([^"]+)"', m.group(1))
        for n in wb.CARPENTRY['cwe_wayside_cross_vlandia']:
            self.assertTrue(any(n.startswith(s) for s in starts), n)


class Game(unittest.TestCase):
    def test_the_game_names_assets_that_exist(self):
        for rel in (('Gameplay', 'Roads', 'Signposts.cs'), ('Gameplay', 'Alive', 'NoticeBoards.cs')):
            with open(os.path.join(SRC, *rel), encoding='utf-8') as fh:
                names = set(re.findall(r'"(cwe_(?:signpost|notice_board)_[a-z_]+)"', fh.read()))
            self.assertTrue(names, rel)
            for n in names:
                self.assertTrue(os.path.exists(os.path.join(RUNTIME, n + '.json')), n)

    def test_both_switches_ship_off(self):
        with open(os.path.join(REPO, 'CalradiaWorldEngine', 'battle_settings.shipping.txt'), encoding='utf-8') as fh:
            prof = dict(l.strip().split('=', 1) for l in fh if '=' in l and not l.startswith('#'))
        self.assertEqual((prof.get('signpost_carpentry'), prof.get('notice_board_timber')), ('0', '0'))


if __name__ == '__main__':
    unittest.main(verbosity=1)
