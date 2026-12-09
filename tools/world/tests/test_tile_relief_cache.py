"""Offline test of tile_relief.stage's build cache (R-faster-builds): a node's relief is reused while the heights block and the
water windows it read are the same, rebuilt when the water under it changes (the key held no water before), and not kept
at all when the water's grids aren't known.
    python -I tools/world/tests/test_tile_relief_cache.py"""
import os
import shutil
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import numpy as np  # noqa: E402

import build_cache  # noqa: E402
import tile_relief  # noqa: E402

TMP = tempfile.mkdtemp(prefix='tile_relief_cache_')
build_cache.ROOT = TMP
SP = 10.0
CALLS = []


def fake_relief(M, x0, y0, node_size, V, blk, sp_c, tiles, towns, road_lines, water=None, sea=-1e9, **_):
    """Reads the water over the node as node_relief does (a coarse raster of it) and fades by it."""
    CALLS.append((x0, y0))
    xs = x0 + np.arange(0, V, 8) * node_size / (V - 1)
    ys = y0 + np.arange(0, V, 8) * node_size / (V - 1)
    wl = np.array([[water(float(x), float(y)) for x in xs] for y in ys], np.float32)
    return np.where(np.isfinite(wl), 0.0, 1.0).astype(np.float32)


tile_relief.node_relief = fake_relief


def water(W):
    def w(x, y):
        j, i = int(round(x / SP)), int(round(y / SP))
        return float(W[i, j]) if 0 <= i < W.shape[0] and 0 <= j < W.shape[1] else float('nan')
    return w


def run(W, grids):
    CALLS.clear()
    tiles = [(500.0, 500.0, 0.0, 'scn', 0.0, 0.0, 300.0), (1500.0, 500.0, 0.0, 'scn', 0.0, 0.0, 300.0)]
    rel = tile_relief.stage('', 'x', tiles, [], [], water(W), -5.0, SP, log=lambda *_: None, water_grids=grids)
    blk = np.zeros((9, 9), np.float32)
    out = [rel(0, 0, 0.0, 0.0, 1000.0, 65, blk), rel(1, 0, 1000.0, 0.0, 1000.0, 65, blk)]
    return out, list(CALLS)


def main():
    W = np.full((120, 220), np.nan)
    W[30:60, 0:90] = 3.0                                   # water under node 0 only (off the shared edge cells)
    a, c = run(W, [W])
    assert len(c) == 2, c                                  # cold: both built
    b, c = run(W, [W])
    assert c == [] and all((x == y).all() for x, y in zip(a, b)), c     # warm: both reused, same relief
    W2 = W.copy()
    W2[30:60, 0:90] = np.nan                              # node 0's water gone, the heights the same
    b, c = run(W2, [W2])
    assert c == [(0.0, 0.0)], c                            # node 0 rebuilt, node 1 reused
    assert not (a[0] == b[0]).all()
    _, c = run(W2, None)
    assert len(c) == 2, c                                  # the water's grids unknown: nothing reused
    print('test_tile_relief_cache: PASS')


if __name__ == '__main__':
    try:
        main()
    finally:
        shutil.rmtree(TMP, ignore_errors=True)
