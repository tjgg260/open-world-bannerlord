"""Offline tests for stream_settlements --shell-mesh-cap (light-4, 2026-11-25: far-shell chunks cut by their expanded meshes as
well as their xml entries; town_V6 far18, 32 xml entries and 126 meshes, read in 71-77 ms on rm89vc6). Run:
    python -I tools/world/tests/test_shell_mesh_cap.py
"""
import os
import sys
import unittest
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import stream_settlements as ss  # noqa: E402


def item(prefab, meshes=0, kids=0):
    e = ET.Element('game_entity', {'prefab': prefab} if prefab else {'name': 'g'})
    if meshes:
        comps = ET.SubElement(e, 'components')
        for _ in range(meshes):
            ET.SubElement(comps, 'meta_mesh_component', {'name': 'm'})
    if kids:
        ch = ET.SubElement(e, 'children')
        for _ in range(kids):
            ET.SubElement(ch, 'game_entity', {'name': 'k'})
    return ((0, 0, 0.0, 0.0, e), e)


PM = {'wall': 5, 'tower': 12, 'keep': 227}


class ShellMeshCap(unittest.TestCase):
    def test_off_is_todays_cut_by_xml_entries(self):
        items = [item('wall') for _ in range(70)]
        ch = ss._shell_chunks(items, 0, PM)
        self.assertEqual([len(c) for c in ch], [32, 32, 6])

    def test_cap_cuts_by_expanded_meshes(self):
        items = [item('wall') for _ in range(30)]          # 150 meshes in 30 entries: one chunk today
        self.assertEqual(len(ss._shell_chunks(items, 0, PM)), 1)
        ch = ss._shell_chunks(items, 60, PM)
        self.assertEqual([len(c) for c in ch], [12, 12, 6])
        for c in ch:
            self.assertLessEqual(sum(ss.item_meshes(el, PM) for _, el in c), 60)

    def test_an_item_over_the_cap_stands_alone(self):
        items = [item('wall'), item('keep'), item('wall')]
        self.assertEqual([len(c) for c in ss._shell_chunks(items, 60, PM)], [1, 1, 1])

    def test_the_xml_target_still_holds_under_the_cap(self):
        items = [item(None, kids=10) for _ in range(5)]     # 11 entries each, no meshes
        self.assertEqual([len(c) for c in ss._shell_chunks(items, 60, PM)], [2, 2, 1])

    def test_item_meshes_counts_own_and_prefab_meshes(self):
        _, el = item('tower', meshes=2)
        self.assertEqual(ss.item_meshes(el, PM), 14)
        _, el = item('unknown_prefab', meshes=1)
        self.assertEqual(ss.item_meshes(el, PM), 1)

    def test_prefab_meshes_on_the_installed_game(self):
        mods = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
        if not os.path.isdir(os.path.join(mods, 'Native', 'Prefabs')):
            self.skipTest('no game install')
        pm = ss.prefab_meshes(mods)
        self.assertGreater(len(pm), 5000)
        self.assertEqual(pm.get('european_castle_wall_c_l1'), 5)    # (prefabsize.py, the rm89vc6 census)
        self.assertGreater(pm.get('battania_castle_keep', 0), 200)


if __name__ == '__main__':
    unittest.main()
