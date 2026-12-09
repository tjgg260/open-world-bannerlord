"""python -I tools/design/things_to_do/woods_table_test.py"""
import importlib.util
import os
import tempfile
import unittest
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('wt', HERE / 'woods_table.py')
wt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(wt)

CLASSES = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']


class Tests(unittest.TestCase):
    def test_a_cell_is_woods_when_half_its_land_use_cells_are(self):
        lu = np.full((4, 4), 9, dtype=np.int8)       # water: no trees, no worked land
        lu[0, 0] = lu[0, 1] = 1                  # two of the four, no worked land near: closed wood
        lu[2, 2] = 1                             # one of four: not
        cell, rows = wt.table(lu, CLASSES, 12.5)
        self.assertEqual(cell, 25.0)
        self.assertEqual(rows, ['10', '00'])

    def test_rough_ground_is_wood_only_far_from_worked_land(self):
        # a strip of arable, then rough: open (no trees) within 40 m, closed at 200 m; half the stand's stems at about 120 m
        lu = np.full((8, 60), 2, dtype=np.int8)      # rough; sp 10 m
        lu[:, 0:3] = 4                               # arable at the left edge
        cell, rows = wt.table(lu, CLASSES, 10.0)
        row = rows[2]
        self.assertEqual(row[0], '0')
        self.assertEqual(row[3:6], '000')            # 30 to 90 m from the field: open heath, grazed
        self.assertEqual(row[-5:], '11111')          # past 200 m: a closed stand
        first = row.index('1')
        self.assertTrue(6 <= first <= 9, first)      # where the stems pass half: about 120 m from the field, a cell of 20 m: 6 to 8

    def test_managed_wood_and_open_classes_are_not_woods(self):
        lu = np.full((2, 2), 7, dtype=np.int8)       # managed_wood: not painted
        self.assertEqual(wt.table(lu, CLASSES, 10.0)[1], ['0'])
        lu[:, :] = 4
        self.assertEqual(wt.table(lu, CLASSES, 10.0)[1], ['0'])
        lu[:, :] = 9
        self.assertEqual(wt.table(lu, CLASSES, 10.0)[1], ['0'])

    def test_an_odd_edge_is_padded_with_open_ground(self):
        lu = np.full((3, 3), 9, dtype=np.int8)       # water
        lu[2, 2] = 1
        self.assertEqual(wt.table(lu, CLASSES, 10.0)[1], ['00', '00'])
        lu[2, :] = 1
        self.assertEqual(wt.table(lu, CLASSES, 10.0)[1], ['00', '10'])

    def test_a_cell_is_where_the_landuse_cell_is(self):
        # S5: land-use cell (i, j) is centred on ((j + .5) sp, (i + .5) sp): a wood at x = 70, y = 20 (sp 10) is cell (2, 7); in the mask, column 3, row 1
        lu = np.full((6, 10), 9, dtype=np.int8)      # water round it
        lu[2, 7] = lu[2, 6] = 1
        cell, rows = wt.table(lu, CLASSES, 10.0)
        self.assertEqual(cell, 20.0)
        self.assertEqual(rows[1][3], '1')
        self.assertEqual(sum(r.count('1') for r in rows), 1)
        x, y = 70.0, 25.0
        self.assertEqual(rows[int(y // cell)][int(x // cell)], '1')

    def test_the_file_reads_back_as_the_c_sharp_reads_it(self):
        lu = np.full((4, 6), 9, dtype=np.int8)
        lu[0:2, 2:4] = 1
        cell, rows = wt.table(lu, CLASSES, 12.5)
        path = os.path.join(tempfile.mkdtemp(), 'w.tsv')
        wt.write(path, cell, rows)
        lines = open(path, encoding='utf-8').read().splitlines()
        self.assertEqual(lines[0], '# land_woods v1 cell=25 cols=3 rows=2')
        self.assertTrue(lines[1].startswith('#'))
        self.assertEqual(lines[2:], rows)
        self.assertTrue(all(set(r) <= {'0', '1'} and len(r) == 3 for r in lines[2:]))


if __name__ == '__main__':
    unittest.main()
