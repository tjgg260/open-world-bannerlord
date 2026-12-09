"""Offline tests for tools/popin_screen_diff.py on synthetic frames (run: python -I -m unittest discover -s tools/tests -p "test_popin*.py").

They cover the calibration set the gate needs, as far as synthetic frames allow: a no-change pair (must pass), a building that
pops in (must be a candidate), a grass sway of many tiny blobs (must not be), a long band (not compact, not a candidate), a
change under the HUD corner (masked), and the label merge. Real calibration (D010, the grass edge) needs tour frames: not here.
"""
import sys
import tempfile
import unittest
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import popin_screen_diff as psd  # noqa: E402

W, H = 400, 300


def frame(path, grey):
    arr = np.clip(grey, 0, 255).astype(np.uint8)
    Image.fromarray(np.stack([arr, arr, arr], axis=-1)).save(path)
    return path


def base(seed=1):
    rng = np.random.default_rng(seed)
    return 110.0 + rng.normal(0.0, 4.0, size=(H, W))


class PopInScreenDiffTests(unittest.TestCase):
    def setUp(self):
        self._dir = tempfile.TemporaryDirectory()
        self.dir = Path(self._dir.name)

    def tearDown(self):
        self._dir.cleanup()

    def pair(self, a, b):
        pa = frame(self.dir / "a.png", a)
        pb = frame(self.dir / "b.png", b)
        return psd.diff_pair(pa, pb, dict(psd.DEFAULTS))

    def test_a_no_change_pair_has_no_blobs(self):
        g = base()
        rng = np.random.default_rng(7)
        r = self.pair(g, g + rng.normal(0.0, 1.0, size=g.shape))
        self.assertEqual(r["blobs"], [])
        self.assertEqual(r["pops"], 0)

    def test_a_building_that_pops_in_is_a_candidate(self):
        a = base()
        b = a.copy()
        b[100:180, 150:210] = 230.0          # 60 x 80 px, sharp edges, a big change
        r = self.pair(a, b)
        self.assertEqual(r["pops"], 1)
        pop = [x for x in r["blobs"] if x["pop"]][0]
        self.assertEqual(pop["box"], [150, 100, 210, 180])
        self.assertGreaterEqual(pop["mean"], psd.DEFAULTS["strong"])

    def test_grass_sway_of_many_tiny_blobs_is_not_a_candidate(self):
        a = base()
        b = a.copy()
        rng = np.random.default_rng(3)
        for _ in range(400):
            x, y = rng.integers(0, W - 4), rng.integers(0, H - 4)
            b[y:y + 3, x:x + 3] = 200.0      # 9 px each: under min_area
        r = self.pair(a, b)
        self.assertEqual(r["pops"], 0)
        self.assertTrue(all(x["area"] < psd.DEFAULTS["min_area"] for x in r["blobs"]))

    def test_a_long_band_is_not_compact_so_not_a_candidate(self):
        a = base()
        b = a.copy()
        b[150:160, :] = 230.0                # a full-width band: span 1.0
        r = self.pair(a, b)
        self.assertTrue(r["blobs"])
        self.assertEqual(r["pops"], 0)

    def test_a_change_under_the_hud_corner_is_masked(self):
        a = base()
        b = a.copy()
        b[260:300, 340:400] = 230.0          # x >= 0.8 W and y >= 0.82 H
        r = self.pair(a, b)
        self.assertEqual(r["blobs"], [])
        self.assertEqual(r["changed_frac"], 0.0)

    def test_a_small_brightening_under_the_threshold_is_nothing(self):
        a = base()
        r = self.pair(a, a + 12.0)           # a whole-frame shift of 12 grey levels: under thresh 24
        self.assertEqual(r["blobs"], [])

    def test_label_runs_keeps_two_squares_apart_and_joins_a_u(self):
        m = np.zeros((20, 20), dtype=bool)
        m[2:5, 2:5] = True
        m[12:15, 12:15] = True
        self.assertEqual(len(psd.label_runs(m)), 2)
        u = np.zeros((10, 10), dtype=bool)
        u[1:9, 1:3] = True
        u[7:9, 1:9] = True
        u[1:9, 7:9] = True                  # a U: the arms meet along the bottom row
        self.assertEqual(len(psd.label_runs(u)), 1)

    def test_mismatched_sizes_are_an_error(self):
        pa = frame(self.dir / "a.png", base())
        pb = frame(self.dir / "b.png", np.full((H // 2, W // 2), 110.0))
        with self.assertRaises(ValueError):
            psd.diff_pair(pa, pb, dict(psd.DEFAULTS))


if __name__ == "__main__":
    unittest.main()
