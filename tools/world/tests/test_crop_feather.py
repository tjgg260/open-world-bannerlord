"""--land-growth-crop-feather (S5 vc16 review, 12-02): the corn's edge thins over N texels, the core stays full, the tile border
is not an edge, off is the old 0/1 paint. Run: python -I tools/world/tests/test_crop_feather.py"""
import os
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
import land_growth_build as lgb  # noqa: E402


def grid(n=40, step=1.59):
    wy, wx = np.mgrid[0:n, 0:n].astype(np.float64) * step
    return wx, wy


class CropFeather(unittest.TestCase):
    def setUp(self):
        self.wx, self.wy = grid()
        # a field whose edge runs at an angle to the grid, touching the tile's right border
        i, j = np.mgrid[0:40, 0:40]
        self.m = (j > 0.6 * i + 5)

    def test_off_is_old_paint(self):
        w = lgb.crop_feather(self.m, self.wx, self.wy, 0)
        self.assertTrue(np.array_equal(w, self.m.astype(np.float32)))

    def test_core_full_edge_thins(self):
        w = lgb.crop_feather(self.m, self.wx, self.wy, 3)
        self.assertTrue(np.all(w[~self.m] == 0))
        i, j = np.mgrid[0:40, 0:40]
        core = self.m & (j > 0.6 * i + 12) & (i > 4) & (i < 35)
        self.assertTrue(np.all(w[core] == 1.0))
        edge = self.m & ~np.roll(self.m, 1, axis=1)           # first crop texel along each row
        edge[:, 0] = False
        self.assertTrue(np.all(w[edge] < 1.0 / 3 + 1e-6))
        self.assertGreater(float(np.std(w[edge])), 0.02)      # ragged, not a second straight line

    def test_tile_border_is_not_an_edge(self):
        w = lgb.crop_feather(self.m, self.wx, self.wy, 3)
        # the right border column, deep in the field: full weight (the field runs on into the next tile)
        rows = [r for r in range(5, 35) if self.m[r, 30:].all()]
        self.assertTrue(rows)
        self.assertTrue(np.all(w[rows, 39] == 1.0))

    def test_stable(self):
        a = lgb.crop_feather(self.m, self.wx, self.wy, 2)
        b = lgb.crop_feather(self.m, self.wx, self.wy, 2)
        self.assertTrue(np.array_equal(a, b))


if __name__ == '__main__':
    unittest.main()
