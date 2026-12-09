"""Offline tests for native_ground's --flora-fine-dry (audit 11-27 (b)): no game, no world. python -I flora_fine_dry_test.py
-> PASS lines and ALL PASS, exit 1 on a failure."""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import native_ground as ng  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class P:
    """A painter's few fields _fine_dry reads: roles -> slots, the sea, the water fill's level grid."""
    s = {'base_soil': 0, 'trees_conifer': 13, 'trees_broadleaf': 15, 'trees_dry': 14, 'meadow_grass': 11}
    sea = 26.9
    W = None
    cx0, cy0, sp = 1000.0, 2000.0, 16.0


try:
    with tempfile.TemporaryDirectory() as fd:
        V, res, size = 65, 33, 64.0
        # fine heights: x-major on disk; the west half (x < 32 m) at 26.0 (under the sea), the east half at 30.0
        a = np.zeros((V, V), dtype='<u2')
        xs = np.arange(V) * (size / (V - 1))
        a[xs < 32.0, :] = int((26.0 - 0.0) / 100.0 * 65535)
        a[xs >= 32.0, :] = int((30.0 - 0.0) / 100.0 * 65535)
        a.tofile(os.path.join(fd, '0_0.u16'))
        with open(os.path.join(fd, 'meta.txt'), 'w', encoding='utf-8') as f:
            f.write(f'V {V}\nhmin 0\nhmax 100\nquad 1\nnode_size {size}\nnodes 1\norigin 1000 2000\n')
        f_ = ng._fine_node(fd, 0, 0, res)
        check('fine node at the texels: [y, x], the west half under the sea', f_.shape == (res, res) and f_[5, 2] < 26.9 < f_[5, 30])
        cov = np.zeros((16, res, res), np.float32)
        cov[13] = 0.6; cov[15] = 0.4; cov[11] = 1.0
        ng.FLORA_FINE_DRY[:] = [0.3, fd]
        out = ng._fine_dry(cov.copy(), P(), 0, 0, 1000.0, 2000.0, size, res)
        west, east = (slice(None), slice(0, 15)), (slice(None), slice(18, None))
        check('trees go off the wet half, base soil takes their weight', (out[13][west] == 0).all() and (out[15][west] == 0).all()
              and np.allclose(out[0][west], 1.0))
        check('the dry half keeps its trees, nothing else moves', np.allclose(out[13][east], 0.6) and np.allclose(out[15][east], 0.4)
              and np.allclose(out[11], 1.0))
        # an inland pool at 31 m over the east half's 30 m ground (the water fill's level grid, 16 m cells, origin 1000, 2000)
        p = P()
        p.W = np.full((6, 6), -1e9, np.float32)
        p.W[:, 3:] = 31.0
        out2 = ng._fine_dry(cov.copy(), p, 0, 0, 1000.0, 2000.0, size, res)
        check('under inland water: no tree either', (out2[13][:, 28:] == 0).all() and np.allclose(out2[13][:, 18:20], 0.6))
        ng.FLORA_FINE_DRY[:] = [0.3, os.path.join(fd, 'none')]
        check('no fine node: the node as painted', np.array_equal(ng._fine_dry(cov.copy(), P(), 0, 0, 1000.0, 2000.0, size, res), cov))
finally:
    ng.FLORA_FINE_DRY[:] = []

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
