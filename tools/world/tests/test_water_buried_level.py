"""Offline tests for --ribbon-buried-level (R-133 step 1): a ribbon vertex under its bank is drawn at its section's W, not at
another water's level the field holds there (vc11: the sheet climbed the bank by up to 5.5 m). Run:
    python -I tools/world/tests/test_water_buried_level.py"""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import water_field as wf  # noqa: E402

SEA, SP = 26.9, 8.0
SIZE = 8 * wf.TILE * wf.LATTICE
W, BANK, BED = 40.0, 50.0, 37.0
PLANE = (500.0, 646.0, 60.0, 24.0, 44.0)      # a higher pool on the left bank, over the ribbon's buried left edge (y 640)


def world():
    """A level river at W 40 along x in a 50 m wide channel; its sections 80 m wide, both edges buried in 50 m banks."""
    nv = int(SIZE / SP) + 1
    H = np.full((nv, nv), BANK, np.float32)
    i, _ = np.mgrid[0:nv, 0:nv]
    H[np.abs(i * SP - 600.0) < 25.0] = BED
    ribs = [dict(reach=0, line=1, k=q, x=300.0 + 12.7 * q, y=600.0, W=W, lx=300.0 + 12.7 * q, ly=640.0, rx=300.0 + 12.7 * q,
                 ry=560.0, fall=0, miss=0) for q in range(33)]
    return H, ribs


def make(H, ribs):
    field = wf.build(H, SP, SEA, [PLANE], lambda X, Y: np.zeros(np.shape(X), bool), SIZE, ribbons=ribs, log=lambda *_: None)
    return field, wf.Reader(wf.encode_scene(field, 0.0, 0.0))


def spreads(ribs, z):
    # (interior sections: the two open ends stand off the 8 m lattice, a separate case)
    return [max(z[(k, m)] for m in range(wf.ACROSS)) - min(z[(k, m)] for m in range(wf.ACROSS)) for k in range(2, len(ribs) - 2)]


class BuriedLevel(unittest.TestCase):
    def tearDown(self):
        wf.BURIED_LEVEL[0] = False

    def heights(self, on):
        wf.BURIED_LEVEL[0] = on
        H, ribs = world()
        field, rd = make(H, ribs)
        return H, ribs, field, rd, wf.ribbon_heights(ribs, rd, wf.flat_vertices(ribs, SEA, H, SP))

    def test_off_the_pool_tilts_the_buried_edge(self):
        _, ribs, _, _, z = self.heights(False)
        self.assertGreater(max(spreads(ribs, z)), 0.5)       # (the W1 fail this fixes)

    def test_on_every_section_is_level(self):
        _, ribs, _, _, z = self.heights(True)
        self.assertLessEqual(max(spreads(ribs, z)), 0.05)

    def test_on_only_buried_vertices_move(self):
        H, ribs, _, rd, a = self.heights(False)
        b = wf.ribbon_heights(ribs, rd, wf.buried_vertices(ribs, H, SP))
        moved = {q for q in a if abs(a[q] - b[q]) > 1e-6}
        self.assertTrue(moved)
        buried = wf.buried_vertices(ribs, H, SP)
        self.assertEqual(moved - buried, set())
        for k, m in buried:
            g = float(wf.bilinear_grid(H, SP, np.array(ribs[k]['lx'] + (ribs[k]['rx'] - ribs[k]['lx']) * m / 4),
                                       np.array(ribs[k]['ly'] + (ribs[k]['ry'] - ribs[k]['ly']) * m / 4)))
            self.assertGreaterEqual(g, W - 0.05)

    def test_the_gates_read_the_same(self):
        lines = []
        for on in (False, True):
            H, _, field, rd, _ = self.heights(on)
            _, out = wf.gates_v2(field, rd, H, SP, np.random.default_rng(1), log=lambda *_: None)
            lines.append(out)
        self.assertEqual(lines[0], lines[1])


if __name__ == '__main__':
    unittest.main()
