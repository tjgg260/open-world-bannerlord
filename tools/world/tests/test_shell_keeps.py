"""Offline tests for stream_settlements --shell-keeps (D062, light-4 2026-11-24: town_B5's far shell lost its keep, so the
2.5 km load-in and the margin swap changed the town's outline). Run:
    python -I tools/world/tests/test_shell_keeps.py
"""
import os
import sys
import unittest
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import stream_settlements as ss  # noqa: E402


def item(label, children=(), cell=(0, 0)):
    """A builder item (row, col, x, y, element) whose element is <game_entity prefab=label> with the given child labels
    (a child label may be (label, [grandchildren])), the shape _cut_group makes."""
    e = ET.Element('game_entity', {'prefab': label})
    ET.SubElement(e, 'transform', {'position': '0,0,0'})

    def add(parent, kids):
        if not kids:
            return
        ch = ET.SubElement(parent, 'children')
        for k in kids:
            name, sub = (k, ()) if isinstance(k, str) else k
            c = ET.SubElement(ch, 'game_entity', {'name': name})
            add(c, sub)
    add(e, children)
    return (cell[0], cell[1], 0.0, 0.0, e)


def labels(kept):
    return [el.get('prefab') for _, el in kept]


def size(el):
    return sum(1 for _ in el.iter('game_entity'))


class ShellKeeps(unittest.TestCase):
    def town_b5_like(self):
        # A keep of 477 entities, 400 of them stakes and fences, and walls enough to fill the cap first.
        keep = item('battania_keep_a', ['castle_keep_wood_stake'] * 300 + ['barn_fence'] * 100 + ['battania_castle_corner'] * 76,
                    cell=(5, 5))
        walls = [item(f'battania_castle_wall_{i}', ['battania_castle_wall_part'] * 59, cell=(0, i)) for i in range(10)]
        return walls + [keep]

    def test_today_the_cap_leaves_the_big_keep_out(self):
        kept = ss._shell_pick(self.town_b5_like(), shell_keeps=False)
        self.assertNotIn('battania_keep_a', labels(kept))
        self.assertLessEqual(sum(size(el) for _, el in kept), ss.SHELL_MAX_XML)

    def test_shell_keeps_puts_the_pruned_keep_in_and_keeps_most_walls(self):
        kept = ss._shell_pick(self.town_b5_like(), shell_keeps=True)
        self.assertIn('battania_keep_a', labels(kept))
        keep = next(el for _, el in kept if el.get('prefab') == 'battania_keep_a')
        self.assertEqual(size(keep), 77)   # the keep and its 76 corners; stakes and fences pruned
        self.assertGreaterEqual(sum(1 for l in labels(kept) if 'wall' in l), 8)
        self.assertLessEqual(sum(size(el) for _, el in kept), ss.SHELL_MAX_XML)

    def test_prune_drops_a_skipped_childs_whole_subtree_and_leaves_the_source_alone(self):
        it = item('castle_keep_x', [('battania_castle_corner', ['x', 'y']), ('barn_fence', ['z'] * 5)])
        pruned = ss._shell_prune(it[4])
        self.assertEqual(size(pruned), 4)          # keep, corner, x, y
        self.assertEqual(size(it[4]), 10)          # the piece's own copy untouched
        self.assertIsNone(ss._shell_prune(item('lone_tower')[4]).find('children'))

    def test_keeps_go_biggest_first_and_the_result_is_in_cell_order(self):
        items = [item('small_keep_a', ['battania_castle_corner'] * 5, cell=(0, 1)),
                 item('big_keep_b', ['battania_castle_corner'] * 50, cell=(0, 2)),
                 item('town_wall_a', cell=(0, 0))]
        kept = ss._shell_pick(items, shell_keeps=True, cap=55)
        self.assertEqual(labels(kept), ['town_wall_a', 'big_keep_b'])   # the big keep (51) first; the small one (6) no longer fits; the wall (1) does; cell order

    def test_skipped_and_unnamed_items_never_enter(self):
        items = [item('vlandia_keep_door_b'), item('bd_banner_b'), item('rock_small'), item('house_a')]
        self.assertEqual(labels(ss._shell_pick(items, shell_keeps=True)), ['house_a'])
        self.assertEqual(labels(ss._shell_pick(items, shell_keeps=False)), ['house_a'])


if __name__ == '__main__':
    unittest.main()
