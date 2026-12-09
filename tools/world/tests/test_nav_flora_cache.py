"""Offline test of nav_obstacles' per-tile flora cache (R-faster-builds step 1). No game, no world: synthetic battle tiles
whose scenes hold a few rocks (tile_flora.read faked), a temporary flora_kinds.xml and a temporary build cache.
    python -I tools/world/tests/test_nav_flora_cache.py
Checks: the cached path gives the same obstacles, in the same order, as one plan over the map (cold and warm); a warm
build reuses every tile; a height change under one tile replans that tile only; a height change nowhere near any rock keeps
them all; the water grid's windows are checked too; a kind's change (the code key) replans everything."""
import math
import os
import shutil
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

import numpy as np  # noqa: E402

import build_cache  # noqa: E402
import ground_layers  # noqa: E402
import nav_obstacles as no  # noqa: E402
import tile_flora  # noqa: E402

TMP = tempfile.mkdtemp(prefix='nav_flora_cache_')
build_cache.ROOT = os.path.join(TMP, 'cache')
SCENES = os.path.join(TMP, 'SceneObj')
MODULES = os.path.join(TMP, 'Modules')
os.makedirs(os.path.join(MODULES, 'Native', 'ModuleData'))
KINDS_XML = os.path.join(MODULES, 'Native', 'ModuleData', 'flora_kinds.xml')


def write_kinds(rock_bb=1.6):
    with open(KINDS_XML, 'w', encoding='utf-8') as fh:
        fh.write('<flora_kinds>'
                 f'<flora_kind name="rock_new_a"><flora_variation bb_radius="{rock_bb}"/></flora_kind>'
                 '<flora_kind name="tree_a"><flora_variation body_name="bo_tree" bb_radius="3"/></flora_kind>'
                 '<flora_kind name="grass_a"><flag name="is_grass" value="true"/></flora_kind>'
                 '</flora_kinds>')


def frame(x, y, s=1.0):
    return (s, 0.0, 0.0, 0.0, 0.0, s, 0.0, 0.0, 0.0, 0.0, s, 0.0, x, y, 5.0, 1.0, 0, 0, 0, 0)


FLORA = {}
for n, sid in enumerate(('scn_a', 'scn_b')):
    os.makedirs(os.path.join(SCENES, sid))
    p = os.path.join(SCENES, sid, 'flora.bin')
    open(p, 'wb').close()
    rnd = np.random.default_rng(7 + n)
    inst = []
    for k in range(60):
        x, y = (float(v) for v in rnd.uniform(-280, 280, 2))
        inst.append((('rock_new_a', 'tree_a', 'grass_a')[k % 3], 0, frame(x, y, float(rnd.uniform(0.7, 1.4)))))
    FLORA[p] = inst
tile_flora.read = lambda p: FLORA.get(p, [])


def _no_heights(*_a):
    raise OSError('no harvest in the test')


ground_layers.harvest_heights = _no_heights

SP = 10.0
N = 320                                   # 3.2 km of grid (the last tiles reach ~2.6 km)
TILES = [(400.0 + 600.0 * i, 400.0 + 600.0 * j, 0.3 * (i + 2 * j), ('scn_a', 'scn_b')[(i + j) % 2], 0.0, 0.0, 300.0)
         for i in range(4) for j in range(4)]


def base_H():
    yy, xx = np.mgrid[0:N, 0:N]
    return (5.0 + 3.0 * np.sin(xx / 17.0) + 2.0 * np.cos(yy / 23.0)).astype(np.float64)


def sampler(H):
    def g(x, y):
        j = min(max(x / SP, 0.0), N - 1.001); i = min(max(y / SP, 0.0), N - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
    return g


def water(W):
    def w(x, y):
        j, i = int(round(x / SP)), int(round(y / SP))
        return float(W[i, j]) if 0 <= i < N and 0 <= j < N else float('nan')
    return w


class Town:
    """What tile_flora.plan / plan_settlements and flora_cells._town_key read of a placed settlement."""

    def __init__(self, sid, x, y, theta):
        self.id, self.scene, self.world, self.center = f'town_{sid}', sid, (x, y), (0.0, 0.0)
        self.R, self.theta, self.dz, self.radius = None, theta, 0.0, 150.0

    def outer_at_scene(self, sx, sy):
        return 200.0

    def to_scene(self, wx, wy):
        return wx - self.world[0], wy - self.world[1]

    def to_world(self, sx, sy):
        c, s = math.cos(self.theta), math.sin(self.theta)
        return self.world[0] + c * sx - s * sy, self.world[1] + s * sx + c * sy

    def scene_height(self, sx, sy):
        return 0.0


TOWNS = [Town('scn_a', 1300.0, 1300.0, 0.4), Town('scn_b', 2500.0, 700.0, 1.1)]


def run(H, W, cached, log):
    return no.flora_obstacles(TILES, TOWNS, [SCENES], '', MODULES, (0.0, 0.0), 600.0, sampler(H), min_ground=4.0, water_at=water(W),
                              rocks=True, trunks=True, log=log, grids=(SP, [H], [W]) if cached else None)


def sig(obs):
    return [(o.src, o.name, o.poly.tobytes()) for o in obs]


def counts(lines, stage):
    for ln in lines:
        if ln.startswith(f'build cache {stage}:'):
            w = ln.split()
            return int(w[3]), int(w[5])
    raise AssertionError(f'no report for {stage}: {lines}')


def main():
    write_kinds()
    H, W = base_H(), np.full((N, N), np.nan)
    W[100:120, :] = 9.0                                         # a river across the map: drowns the low flora under it
    ref = sig(run(H, W, False, lambda *_: None))
    assert len(ref) > 50, len(ref)

    L = []
    assert sig(run(H, W, True, L.append)) == ref, 'cold cached path differs from the single plan'
    assert counts(L, 'nav_flora_tile') == (0, len(TILES)), L
    L = []
    assert sig(run(H, W, True, L.append)) == ref, 'warm cached path differs'
    assert counts(L, 'nav_flora_tile') == (len(TILES), 0), L
    assert counts(L, 'nav_flora_settlement') == (len(TOWNS), 0), L
    assert any(o[0] == 'rocks' for o in ref[-20:]), 'the settlements gave no rocks: the test covers nothing there'

    # A height change under tile 5 only: that tile replans (its neighbours read none of these cells), the rest is reused.
    H2 = H.copy()
    tx, ty = TILES[5][0], TILES[5][1]
    H2[int(ty / SP) - 3:int(ty / SP) + 3, int(tx / SP) - 3:int(tx / SP) + 3] += 0.5
    L = []
    got = sig(run(H2, W, True, L.append))
    assert got == sig(run(H2, W, False, lambda *_: None)), 'after a local change the cached path differs'
    hit, miss = counts(L, 'nav_flora_tile')
    assert miss == 1 and hit == len(TILES) - 1, (hit, miss)

    # A change past every tile's reach (the grid's far corner rows, read by no probe): all reused.
    H3 = H2.copy()                      # (from H2: tile 5 was stored again under H2 just now)
    H3[-2:, -2:] += 5.0
    L = []
    assert sig(run(H3, W, True, L.append)) == sig(run(H3, W, False, lambda *_: None))
    assert counts(L, 'nav_flora_tile') == (len(TILES), 0), L

    # The water grid's windows count too: a lowered river replans the tiles it crosses only.
    W2 = W.copy()
    W2[100:120, :] = 2.0
    L = []
    got = sig(run(H, W2, True, L.append))
    assert got == sig(run(H, W2, False, lambda *_: None)), 'after a water change the cached path differs'
    hit, miss = counts(L, 'nav_flora_tile')
    assert 0 < miss < len(TILES), (hit, miss)

    # The kinds are in the code key: a rock's size change replans every tile.
    write_kinds(rock_bb=2.2)
    L = []
    got = sig(run(H, W, True, L.append))
    assert got == sig(run(H, W, False, lambda *_: None))
    assert counts(L, 'nav_flora_tile') == (0, len(TILES)), L

    # Cache off: the single plan, nothing stored.
    build_cache.set_enabled(False)
    L = []
    assert sig(run(H, W, True, L.append)) == sig(run(H, W, False, lambda *_: None))
    assert not any(ln.startswith('build cache') for ln in L), L
    build_cache.set_enabled(True)
    print(f'test_nav_flora_cache: PASS ({len(ref)} obstacles over {len(TILES)} tiles)')


if __name__ == '__main__':
    try:
        main()
    finally:
        shutil.rmtree(TMP, ignore_errors=True)
