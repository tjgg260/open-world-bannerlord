"""Offline tests for --sea-end-flat (R-121 D036): a ribbon that meets the sea is drawn at the sea. Run:
    python -I tools/world/tests/test_water_sea_end.py"""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import water_field as wf  # noqa: E402

SEA, SP = 26.9, 8.0
SIZE = 8 * wf.TILE * wf.LATTICE


def section(k, x, W, half=40.0, reach=0, fall=0, y=600.0):
    return dict(reach=reach, line=1, k=k, x=x, y=y, W=W, lx=x, ly=y + half, rx=x, ry=y - half, fall=fall, miss=0)


def world(end=SEA, half=40.0, y=603.0):
    """A 6 % slope to the sea at x 1000 (off the lattice, as the real one), water 80 m wide, its bed 4 m under the sea."""
    nv = int(SIZE / SP) + 1
    H = np.full((nv, nv), 40.0, np.float32)
    i, j = np.mgrid[0:nv, 0:nv]
    X, Y = j * SP, i * SP
    H[(np.abs(Y - y) < half + 30.0)] = SEA - 4.0                        # (a channel along x)
    H[X > 1002.0] = SEA - 6.0                                          # (the open sea past the end)
    # sections every 12.7 m, so the end stands off the 8 m lattice
    xs = [1002.0 - 12.7 * (20 - q) for q in range(21)]
    ribs = [section(q, x, max(SEA, min(SEA + 0.06 * (1002.0 - x), SEA + 3.0)), half=half, y=y) for q, x in enumerate(xs)]
    ribs[-1]['W'] = end
    return H, ribs


def make(H, ribs):
    field = wf.build(H, SP, SEA, [], lambda X, Y: np.zeros(np.shape(X), bool), SIZE, ribbons=ribs, log=lambda *_: None)
    return field, wf.Reader(wf.encode_scene(field, 0.0, 0.0))


class SeaEnd(unittest.TestCase):
    def setUp(self):
        wf.MOUTH_FLOOR[0] = True                                        # (as the mouth was built: the sea bed is no bank)

    def tearDown(self):
        wf.SEA_END[0] = wf.MOUTH_FLOOR[0] = False

    def lines(self, H, ribs, on):
        wf.SEA_END[0] = on
        field, rd = make(H, ribs)
        ok, out = wf.gates_v2(field, rd, H, SP, np.random.default_rng(1), log=lambda *_: None)
        return ok, {('drawn' if 'drawn ribbon ends' in l else 'a' if 'drawn ribbons = field' in l else 'f' if 'ribbons meeting' in l else l[:20]): l for l in out}

    def test_off_the_end_stands_over_the_sea_and_the_old_gate_passes_it(self):
        H, ribs = world()
        field, rd = make(H, ribs)
        z = wf.ribbon_heights(ribs, rd)
        self.assertGreater(max(z[(20, m)] for m in (1, 2, 3)) - SEA, 0.02)
        _, l = self.lines(H, ribs, False)
        self.assertTrue(l['f'].startswith('PASS'), l['f'])
        self.assertTrue(l['drawn'].startswith('info') and ' 0 of them' not in l['drawn'], l['drawn'])

    def test_on_the_drawn_end_is_the_sea(self):
        H, ribs = world()
        field, rd = make(H, ribs)
        v = wf.sea_end_vertices(ribs, SEA, H, SP)
        z = wf.ribbon_heights(ribs, rd, v)
        self.assertGreaterEqual(len(v), 3)
        for k, m in v:
            self.assertEqual(k, 20)
            self.assertAlmostEqual(z[(k, m)], SEA, places=6)
        _, l = self.lines(H, ribs, True)
        self.assertTrue(l['drawn'].startswith('PASS'), l['drawn'])
        self.assertTrue(l['a'].startswith('PASS'), l['a'])

    def test_every_other_vertex_is_untouched(self):
        H, ribs = world()
        _, rd = make(H, ribs)
        a, b = wf.ribbon_heights(ribs, rd), wf.ribbon_heights(ribs, rd, wf.sea_end_vertices(ribs, SEA, H, SP))
        self.assertEqual({q for q in a if a[q] != b[q]} - {(20, m) for m in range(wf.ACROSS)}, set())

    def test_a_ribbon_that_ends_over_the_sea_is_left_alone(self):
        H, ribs = world(end=SEA + 0.5)
        self.assertEqual(wf.sea_end_vertices(ribs, SEA, H, SP), set())

    def test_vertices_under_the_bank_are_left_tucked(self):
        H, ribs = world()
        nv = H.shape[0]
        i, j = np.mgrid[0:nv, 0:nv]
        H[(i * SP > 625.0)] = 40.0                                      # (the left bank stands over the last two vertices)
        self.assertTrue(all(m >= 1 for _, m in wf.sea_end_vertices(ribs, SEA, H, SP)))
        self.assertNotIn((20, 0), wf.sea_end_vertices(ribs, SEA, H, SP))

    def test_the_fill_of_other_reaches_is_not_the_end(self):
        H, ribs = world()
        ribs[10]['W'] = SEA                                             # (mid-reach at the sea: not an end)
        self.assertTrue(all(k == 20 for k, _ in wf.sea_end_vertices(ribs, SEA, H, SP)))


if __name__ == '__main__':
    unittest.main()
