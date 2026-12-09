"""The two grounds a world draws (R-132 draw rules, DRAW_RULES.md): the FINE heights (terrain_fine_<w>, 1.59 m, drawn in the player's
node and its ring with terrain_ring=1) and the COARSE heights (terrain.bin's HGHT nodes, 12.72 m, drawn everywhere else, and everywhere
while tests run with the ring off). Both in the world's scene metres (window-local): a grid (heights [rows y, columns x], x0, y0, step).
Every ground rule runs on both."""
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))

NL = chr(10)


class Grid:
    def __init__(self, H, x0, y0, step, name):
        self.H, self.x0, self.y0, self.step, self.name = H.astype(np.float32), float(x0), float(y0), float(step), name

    def at(self, x, y):
        """Bilinear heights at points (arrays), NaN off the grid."""
        x, y = np.asarray(x, np.float64), np.asarray(y, np.float64)
        fx, fy = (x - self.x0) / self.step, (y - self.y0) / self.step
        ny, nx = self.H.shape
        ok = (fx >= 0) & (fy >= 0) & (fx <= nx - 1.001) & (fy <= ny - 1.001)
        i, j = np.clip(fx.astype(int), 0, nx - 2), np.clip(fy.astype(int), 0, ny - 2)
        u, v = fx - i, fy - j
        H = self.H
        # the engine's terrain: each quad is two triangles split along (0,0)-(1,1) (the referee, run 20261128_140307: the game's
        # terrain heights match this to 2 cm at the 90th percentile on a slope; bilinear was off by up to 0.5 m)
        a, b, c, d = H[j, i], H[j, i + 1], H[j + 1, i], H[j + 1, i + 1]
        h = np.where(u >= v, a + (b - a) * u + (d - b) * v, a + (c - a) * v + (d - c) * u)
        return np.where(ok, h, np.nan)

    def crop(self, x0, y0, x1, y1):
        ny, nx = self.H.shape
        i0, i1 = max(0, int((x0 - self.x0) / self.step)), min(nx, int((x1 - self.x0) / self.step) + 2)
        j0, j1 = max(0, int((y0 - self.y0) / self.step)), min(ny, int((y1 - self.y0) / self.step) + 2)
        if i1 <= i0 or j1 <= j0:
            return None
        return Grid(self.H[j0:j1, i0:i1], self.x0 + i0 * self.step, self.y0 + j0 * self.step, self.step, self.name)


def window_origin(M, scene):
    o = {}
    p = os.path.join(M, f'native_scene_map_{scene}.txt')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        k, _, v = line.strip().partition('=')
        if k in ('cx0', 'cy0'):
            o[k] = float(v)
    return o.get('cx0', 0.0), o.get('cy0', 0.0)


# A plan (wi rules / pass --overlay): its own ground, where it wrote one, over the module's (R-132 asset kits 11-29: S1 and S2 read the
# module's heights, so a plan's pieces were judged on the last build's ground; its coarse heights were the build's terrain.bin, a copy,
# while the plan's own sat in the builder's memory). rules.main sets it.
OVERLAY = [None]
PLAN_COARSE = 'plan_coarse_{}.npz'        # build_native_scene.plan_stop: the plan's coarse heights (H, sp; window frame)


def _over(M, rel):
    """M, or the plan's folder where it holds rel."""
    o = OVERLAY[0]
    return o if (o and os.path.exists(os.path.join(o, rel))) else M


def mpath(M, rel):
    """M/rel, or the plan's own rel where a plan (OVERLAY, wi --overlay) wrote one (D147, coordinator-3 12-01): the settlement
    list, wall levels and the packs' root frames came from the installed module while the ground came from the plan, so a
    settlement the plan lifted (village_V6_3) read its wall 15.1 m buried (S9f) and its pieces against the old frame (S1
    baselines)."""
    return os.path.join(_over(M, rel), rel)


def fine(M, scene, box=None, raw=False):
    """The fine heights as one grid, window frame; box = (x0, y0, x1, y1) scene metres crops it before reading (memory). Where a node
    is missing (node 0_0 of a window, the sea nodes) the game draws the coarse ground: its heights fill those cells, and
    where it has none either the floor is the sea level - 8 m, as the tracer draws it (raw=True: NaN)."""
    d = os.path.join(_over(M, f'terrain_fine_{scene}'), f'terrain_fine_{scene}')
    meta = dict(l.split(' ', 1) for l in open(os.path.join(d, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
    V, q, node, nodes = int(meta['V']), float(meta['quad']), float(meta['node_size']), int(meta['nodes'])
    hmin, hmax = float(meta['hmin']), float(meta['hmax'])
    fox, foy = (float(v) for v in meta['origin'].split())
    cx0, cy0 = window_origin(M, scene)
    ox, oy = fox - cx0, foy - cy0          # the fine grid's corner in scene metres
    per = V - 1
    n = nodes * per + 1
    i0, j0, i1, j1 = 0, 0, n - 1, n - 1
    if box:
        i0, i1 = max(0, int((box[0] - ox) / q)), min(n - 1, int((box[2] - ox) / q) + 1)
        j0, j1 = max(0, int((box[1] - oy) / q)), min(n - 1, int((box[3] - oy) / q) + 1)
    H = np.full((j1 - j0 + 1, i1 - i0 + 1), np.nan, np.float32)
    for nx_ in range(nodes):
        for ny_ in range(nodes):
            gi0, gi1 = max(i0, nx_ * per), min(i1, nx_ * per + per)
            gj0, gj1 = max(j0, ny_ * per), min(j1, ny_ * per + per)
            if gi1 < gi0 or gj1 < gj0:
                continue
            p = os.path.join(d, f'{nx_}_{ny_}.u16')
            if not os.path.exists(p):
                continue
            a = np.memmap(p, dtype='<u2', mode='r', shape=(V, V))                    # x-major: a[x, y]
            blk = np.asarray(a[gi0 - nx_ * per:gi1 - nx_ * per + 1, gj0 - ny_ * per:gj1 - ny_ * per + 1], np.float32)
            H[gj0 - j0:gj1 - j0 + 1, gi0 - i0:gi1 - i0 + 1] = (hmin + blk / 65535.0 * (hmax - hmin)).T
            del a
    G = Grid(H, ox + i0 * q, oy + j0 * q, q, 'fine')
    H = G.H                                # (Grid keeps its own copy)
    if not raw and np.isnan(H).any():
        jj, ii = np.nonzero(np.isnan(H))
        H[jj, ii] = coarse(M, scene).at(G.x0 + ii * q, G.y0 + jj * q)
        # neither ground: the tracer's rule (Program.cs Surface: past every grid the floor is the sea level - 8, the sea drawn over it)
        H[np.isnan(H)] = sea_level(M, scene) - 8.0
    return G


_COARSE = {}


def coarse(M, scene):
    """terrain.bin's HGHT nodes as one grid (window frame, vertex (0, 0) at the scene's corner); in a plan the plan's own coarse
    heights (PLAN_COARSE, the grid terrain.bin would take)."""
    pc = os.path.join(_over(M, PLAN_COARSE.format(scene)), PLAN_COARSE.format(scene))
    if os.path.exists(pc):
        k = (pc, scene)
        if k not in _COARSE:
            z = np.load(pc)
            _COARSE[k] = Grid(np.asarray(z['H'], np.float32), 0.0, 0.0, float(z['sp']), 'coarse')
        return _COARSE[k]
    k = (M, scene)
    if k not in _COARSE:
        import ground_stats as gs
        import terrain_bin as tb
        w = gs.read_world(M, scene)
        nodes = {}
        for y in range(w['ny']):
            for x in range(w['nx']):
                h = np.array(tb.node_pngs(w['d']['chunks']['HGHT']['nodes'][w['index'](x, y)]), np.float32) / 65535 * (w['hmax'] - w['hmin']) + w['hmin']
                nodes[(x, y)] = h.T if w['transposed'] else h
        v = next(iter(nodes.values())).shape[0]
        per = v - 1
        H = np.zeros((w['ny'] * per + 1, w['nx'] * per + 1), np.float32)
        for (x, y), h in nodes.items():
            H[y * per:y * per + v, x * per:x * per + v] = h
        _COARSE[k] = Grid(H, 0.0, 0.0, w['node_size'] / per, 'coarse')
    return _COARSE[k]


def sea_level(M, scene, default=26.9):
    p = os.path.join(M, 'SceneObj', scene, 'scene.xscene')
    if os.path.exists(p):
        with open(p, encoding='utf-8', errors='ignore') as fh:
            m = re.search(r'<property name="water_level" value="([-\d.]+)"', fh.read(4 << 20))
        if m:
            return float(m.group(1))
    return default
