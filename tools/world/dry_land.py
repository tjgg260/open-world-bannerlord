"""Dry land under the sea level, step 0 (s5_region1/DRY_LAND_ENGINE_ROUTE.md; the user 2026-11-10: "In reality there are
parts of the world on land under sea level"): from a built world, the table that marks campaign LAND under the global water
level dry, for the engine's water query (Gameplay/World/DryLand + ShipLevelPatch, dry_land_query=1) and, later, the water
shader's mask.

Water (left as NaN: native's level) is everything the world means to be water:
  - the campaign's wet faces (sea, lakes, rivers, fords, under bridges; road_data.TERRAIN), grown by --grow-m;
  - the builder's river plan (ship_lanes_plan_<scene>.json: every plan point's channel: pt[2], its HALF width, + --plan-margin-m; halved
    again unless --plan-is-half, see plan_radius),
    which is where the carve widened navigable rivers past their campaign faces (river_width_from_map);
  - the water fill's flat planes (water_planes_<scene>.tsv) -- their boxes;
  - round every settlement levelled onto the sea ("its water on the sea" in the build log: harbours, naval-raid coasts) and
    every port, its own ground (--coast-r-m): a harbour's water is its scene's own.
Dry (-10000) = a cell whose ground lies under the sea + --margin-m and that none of the above covers. Everything else NaN.

Output: dry_land_<scene>.bin in the module ('CWSL' v1: float ox oy cell, int nx ny, nx * ny floats, rows from oy) and a
preview PNG beside it (blue water, red dry under the sea). Offline; reads the module's files only.
    python -I tools/world/dry_land.py <module dir> <scene> [--cell 25.4375] [--build-log path] [--out dir]
"""
import argparse
import json
import math
import os
import re
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import ground_stats as gs   # noqa: E402
import road_data as rd      # noqa: E402

WET = ('Lake', 'Water', 'River', 'NonNavigableRiver', 'Fording', 'UnderBridge', 'CoastalSea', 'OpenSea', 'SeaRestriction')
DRY = -10000.0


def disc(mask, cx, cy, r, ox, oy, cell):
    """Set a disc of radius r (m) round world (cx, cy) in a cell mask."""
    i0, i1 = int((cy - r - oy) / cell), int((cy + r - oy) / cell) + 1
    j0, j1 = int((cx - r - ox) / cell), int((cx + r - ox) / cell) + 1
    i0, j0 = max(i0, 0), max(j0, 0)
    i1, j1 = min(i1, mask.shape[0]), min(j1, mask.shape[1])
    if i0 >= i1 or j0 >= j1:
        return
    yy = oy + (np.arange(i0, i1) + 0.5) * cell
    xx = ox + (np.arange(j0, j1) + 0.5) * cell
    mask[i0:i1, j0:j1] |= (xx[None, :] - cx) ** 2 + (yy[:, None] - cy) ** 2 <= r * r


def plan_radius(pt2, margin_m, is_half):
    """The wet radius round a ship_lanes_plan point. The builder writes pt[2] as the channel's HALF width (build_native_scene
    --ship-lanes-plan); is_half False is the old reading, which halved it again: a 252 m channel wet to 93 m from its line instead
    of 156, and the sea stopping there in a stair of 8 m cells over ground below it (rm89c3: 3.95 of 5.58 km of stepped shore)."""
    return (float(pt2) if is_half else float(pt2) / 2) + margin_m


class DryRule:
    """The dry rule as a callable for the water field (water_field.py, class DRY): the same water main() leaves wet --
    campaign wet faces grown, river plan channels, fill planes, ports and sea-levelled settlements -- on a grid of `cell` m
    from the world's origin. dry(X, Y, ground) -> True where the ground lies under the sea + margin and none of it covers."""

    def __init__(self, M, scene, w, sea, build_log=None, cell=8.0, margin_m=0.3, grow_m=40.0, plan_margin_m=30.0, coast_r_m=450.0, plan_is_half=False):
        self.sea, self.margin, self.cell = float(sea), float(margin_m), float(cell)
        self.ox, self.oy = float(w['cx0']), float(w['cy0'])
        size = w['nx'] * w['node_size']
        n = self.n = int(math.ceil(size / cell))
        G = os.path.dirname(os.path.abspath(M))
        T = rd.terrain_raster(G, cell, n, scale=float(w.get('scale', 50)), origin=(self.ox, self.oy), naval=True)
        water = np.isin(T, [rd.TERRAIN[k] for k in WET if k in rd.TERRAIN]) | (T == 0)
        del T
        for _ in range(int(math.ceil(grow_m / cell))):
            w2 = water.copy()
            w2[1:, :] |= water[:-1, :]; w2[:-1, :] |= water[1:, :]; w2[:, 1:] |= water[:, :-1]; w2[:, :-1] |= water[:, 1:]
            water = w2
        plan = os.path.join(M, f'ship_lanes_plan_{scene}.json')
        if os.path.exists(plan):
            for ln in json.load(open(plan, encoding='utf-8')).get('lines', []):
                for pt in ln.get('pts', []):
                    disc(water, float(pt[0]), float(pt[1]), plan_radius(pt[2], plan_margin_m, plan_is_half), self.ox, self.oy, cell)
        planes = os.path.join(M, f'water_planes_{scene}.tsv')
        if os.path.exists(planes):
            for line in open(planes, encoding='utf-8'):
                f = line.rstrip('\n').split('\t')
                try:
                    cx, cy, z, sx, sy = (float(v) for v in f[:5])
                except (ValueError, IndexError):
                    continue
                # (planes and settlements are in scene metres, the mask's own frame: no origin -- a window build put them 11-16 km off)
                i0, i1 = int((cy - sy / 2) / cell), int((cy + sy / 2) / cell) + 1
                j0, j1 = int((cx - sx / 2) / cell), int((cx + sx / 2) / cell) + 1
                water[max(i0, 0):max(min(i1, n), 0), max(j0, 0):max(min(j1, n), 0)] = True
        sea_level = set()
        if build_log and os.path.exists(build_log):
            for m_ in re.finditer(r'settlement (\S+) \([^)]*\): footprint[^\n]*\(its water on the sea\)', open(build_log, encoding='utf-8', errors='replace').read()):
                sea_level.add(m_.group(1))
        for r in (l.rstrip('\n').split('\t') for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8') if l.strip()):
            if r[1] == 'port' or r[0] in sea_level or r[0].endswith('_port'):
                disc(water, float(r[2]), float(r[3]), coast_r_m, 0.0, 0.0, cell)   # (settlements: scene metres)
        self.water = water

    def dry(self, X, Y, ground):
        """X, Y world coordinates (arrays), ground the heights there."""
        i = np.clip(((np.asarray(Y) - self.oy) / self.cell).astype(np.int64), 0, self.n - 1)
        j = np.clip(((np.asarray(X) - self.ox) / self.cell).astype(np.int64), 0, self.n - 1)
        return (np.asarray(ground) < self.sea + self.margin) & ~self.water[i, j]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--cell', type=float, default=1628.0 / 64, help='m a cell (default 25.44: 2049 x 2049 on the 32-node map)')
    ap.add_argument('--margin-m', type=float, default=0.3, help='ground this little over the sea still counts as under it')
    ap.add_argument('--grow-m', type=float, default=40.0, help='campaign wet faces grown by this much')
    ap.add_argument('--plan-margin-m', type=float, default=30.0, help='river plan channels: half width + this')
    ap.add_argument('--plan-is-half', action='store_true', help="the plan's pt[2] read as the half width it is (off: halved again, as before; see plan_radius)")
    ap.add_argument('--coast-r-m', type=float, default=450.0, help="ports and sea-levelled settlements: their water left as it is within this")
    ap.add_argument('--build-log', default=None, help="the world's build log (for the settlements levelled onto the sea)")
    ap.add_argument('--out', default=None, help='output folder (default: the module)')
    a = ap.parse_args()
    M = a.module
    w = gs.read_world(M, a.scene)
    sea = float(w['sea']) - 0.3   # read_world's sea is the meta's; the build's world_sea is 0.3 under it (26.9 on g2)
    size = w['nx'] * w['node_size']
    n = int(math.ceil(size / a.cell))
    ox, oy, cell = float(w['cx0']), float(w['cy0']), a.cell
    print(f'{a.scene}: {n} x {n} cells of {cell:.2f} m from ({ox:.0f},{oy:.0f}); sea {sea:.2f} m')
    # The ground per cell: its lowest of 4 samples (a cell any part of which lies under the sea counts).
    H = np.full((n, n), np.inf, np.float32)
    CH = 256
    for i0 in range(0, n, CH):
        for j0 in range(0, n, CH):
            m = min(CH, n - i0, n - j0)
            k = max(CH, 1)
            h, _ = gs.world_window(M, w, ox + j0 * cell, oy + i0 * cell, k * cell, 2 * k)
            h = h.reshape(k, 2, k, 2).min(axis=(1, 3))
            H[i0:i0 + min(k, n - i0), j0:j0 + min(k, n - j0)] = h[:min(k, n - i0), :min(k, n - j0)]
    under = H < sea + a.margin_m
    print(f'  cells under the sea + {a.margin_m} m: {under.sum()} ({under.mean() * 100:.1f} %)')
    # Water the world means.
    G = os.path.dirname(os.path.abspath(M))
    T = rd.terrain_raster(G, cell, n, scale=float(w.get('scale', 50)), origin=(ox, oy), naval=True)
    water = np.isin(T, [rd.TERRAIN[k] for k in WET if k in rd.TERRAIN]) | (T == 0)   # (0: outside the campaign mesh -- the open sea)
    g = int(math.ceil(a.grow_m / cell))
    for _ in range(g):
        w2 = water.copy()
        w2[1:, :] |= water[:-1, :]; w2[:-1, :] |= water[1:, :]; w2[:, 1:] |= water[:, :-1]; w2[:, :-1] |= water[:, 1:]
        water = w2
    n_face = int(water.sum())
    plan = os.path.join(M, f'ship_lanes_plan_{a.scene}.json')
    n_plan = 0
    if os.path.exists(plan):
        P = json.load(open(plan, encoding='utf-8'))
        for ln in P.get('lines', []):
            for pt in ln.get('pts', []):
                disc(water, float(pt[0]), float(pt[1]), plan_radius(pt[2], a.plan_margin_m, a.plan_is_half), ox, oy, cell)
                n_plan += 1
    planes = os.path.join(M, f'water_planes_{a.scene}.tsv')
    n_planes = 0
    if os.path.exists(planes):
        for line in open(planes, encoding='utf-8'):
            f = line.rstrip('\n').split('\t')
            if len(f) < 5:
                continue
            try:
                cx, cy, z, sx, sy = (float(v) for v in f[:5])
            except ValueError:
                continue
            i0, i1 = int((cy - sy / 2 - oy) / cell), int((cy + sy / 2 - oy) / cell) + 1
            j0, j1 = int((cx - sx / 2 - ox) / cell), int((cx + sx / 2 - ox) / cell) + 1
            water[max(i0, 0):max(min(i1, n), 0), max(j0, 0):max(min(j1, n), 0)] = True
            n_planes += 1
    coast = []
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(M, f'native_settlements_{a.scene}.tsv'), encoding='utf-8') if l.strip()]
    sea_level = set()
    if a.build_log and os.path.exists(a.build_log):
        for m_ in re.finditer(r'settlement (\S+) \([^)]*\): footprint[^\n]*\(its water on the sea\)', open(a.build_log, encoding='utf-8', errors='replace').read()):
            sea_level.add(m_.group(1))
    for r in rows:
        if r[1] == 'port' or r[0] in sea_level or r[0].endswith('_port'):
            coast.append(r[0])
            disc(water, float(r[2]), float(r[3]), a.coast_r_m, 0.0, 0.0, cell)   # (settlements: scene metres)
    dry = under & ~water
    print(f'  water: campaign faces grown {a.grow_m:.0f} m ({n_face} cells), {n_plan} river plan points, {n_planes} fill planes, '
          f'{len(coast)} ports / sea-levelled settlements; dry under the sea: {dry.sum()} cells ({dry.sum() * cell * cell / 1e6:.1f} km2)')
    levels = np.full((n, n), np.nan, np.float32)
    levels[dry] = DRY
    out = a.out or M
    path = os.path.join(out, f'dry_land_{a.scene}.bin')
    with open(path, 'wb') as fh:
        fh.write(b'CWSL' + struct.pack('<i', 1) + struct.pack('<fff', ox, oy, cell) + struct.pack('<ii', n, n))
        fh.write(levels.astype('<f4').tobytes())
    print(f'  -> {path} ({os.path.getsize(path) / 1e6:.1f} MB)')
    try:
        from PIL import Image
        img = np.zeros((n, n, 3), np.uint8)
        img[...] = 40
        img[under] = (60, 60, 60)
        img[under & water] = (40, 90, 200)
        img[dry] = (220, 40, 40)
        Image.fromarray(img[::-1]).save(os.path.join(out, f'dry_land_{a.scene}.png'))
    except Exception as e:   # (the preview is a convenience)
        print(f'  preview not written: {e}')


if __name__ == '__main__':
    main()
