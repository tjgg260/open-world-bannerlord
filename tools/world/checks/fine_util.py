"""Shared reader for the oddity checks: the built world's fine heights (terrain_fine_<scene>, what the game draws), vectorised.

FineHeights(module_dir, scene).at(x, y) -> heights (numpy, NaN where no fine node), scene coordinates (x east, y north)."""
import os

import numpy as np


class FineHeights:
    def __init__(self, module_dir, scene):
        self.dir = os.path.join(module_dir, f'terrain_fine_{scene}')
        meta = dict(l.split(' ', 1) for l in open(os.path.join(self.dir, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
        self.V, self.quad, self.node = int(meta['V']), float(meta['quad']), float(meta['node_size'])
        self.nodes, self.hmin, self.hmax = int(meta['nodes']), float(meta['hmin']), float(meta['hmax'])
        self.ox, self.oy = (float(v) for v in meta['origin'].split())
        self._n = {}

    def node_array(self, nx, ny):
        """The node's raw samples, x-major (a[xi, yi]), or None."""
        k = (nx, ny)
        if k not in self._n:
            p = os.path.join(self.dir, f'{nx}_{ny}.u16')
            self._n[k] = np.memmap(p, dtype='<u2', mode='r', shape=(self.V, self.V)) if os.path.exists(p) else None
        return self._n[k]

    def at(self, x, y):
        """Nearest-sample heights at points (any shape), NaN where no fine node."""
        x, y = np.asarray(x, float), np.asarray(y, float)
        out = np.full(x.shape, np.nan)
        nx = ((x - self.ox) // self.node).astype(int)
        ny = ((y - self.oy) // self.node).astype(int)
        for a, b in set(zip(nx.ravel().tolist(), ny.ravel().tolist())):
            if not (0 <= a < self.nodes and 0 <= b < self.nodes):
                continue
            arr = self.node_array(a, b)
            if arr is None:
                continue
            m = (nx == a) & (ny == b)
            i = np.clip(np.round((x[m] - self.ox - a * self.node) / self.quad).astype(int), 0, self.V - 1)
            j = np.clip(np.round((y[m] - self.oy - b * self.node) / self.quad).astype(int), 0, self.V - 1)
            out[m] = self.hmin + arr[i, j].astype(float) / 65535.0 * (self.hmax - self.hmin)
        return out


def sea_level(module_dir, scene, default=26.9):
    """The world's sea surface: the scene's water_level property (26.900 on the War Sails map), else default."""
    import re
    p = os.path.join(module_dir, 'SceneObj', scene, 'scene.xscene')
    if os.path.exists(p):
        with open(p, encoding='utf-8', errors='ignore') as fh:
            m = re.search(r'<property name="water_level" value="([-\d.]+)"', fh.read(4 << 20))
        if m:
            return float(m.group(1))
    return default
