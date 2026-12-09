r"""Window effects (R-121 light and atmosphere step; tools/design/WINDOW_FX.md): smoke, dust and mist on a window, behind the builder
switches --window-smoke, --window-dust and --window-mist (each off by default; they need --countryside, like --hero-spots).

Each kind is one library particle prefab of Native (Prefabs/*.xml, checked by bake_entities.known_prefabs and by --prefabs):
  smoke  prt_outdoor_smoke_medium   (lighting.xml; an effect_ref, so it draws when placed as a prefab)
  dust   dust_spawner_a             (props_other.xml; inline emitters in the library prefab, not made at run time; to be seen in a tour)
  mist   prt_wm_exponential_dust    (props_other.xml; the fog / exponential-dust family, a weather-map effect_ref)

Placement is procedural, not hand placed (the user, 11-22: fix the model, not the thing): a 50 m grid over the window, a hash-chosen
share of the cells (crc32 of kind, column and row: the same window gives the same placements), greedy spacing per kind. Rules, in map metres:
  - dry ground (over the sea + 0.4 m) and under 6 degrees of slope (finite differences over 8 m);
  - 30 m or more from every carriageway of the native road graph (dust: 40 m);
  - outside every settlement's core: 40 m beyond its radius, and 40 m or more from its gate (the doors);
  - smoke: 60-300 m from a settlement centre (a hearth's smoke seen from the road), spacing 180 m;
  - dust: open ground, spacing 260 m;
  - mist: in hollows (ground 2 m or more under the mean of 8 samples 120 m round the point), spacing 200 m.
Each placed piece is a countryside entity (tag cwe_fx), in the cell of countryside.CELL (hero_spots.CELL), on the final ground.

  python -I tools/world/window_fx.py <module dir> <scene> [--box x0,y0,x1,y1] [--origin cx0,cy0] [--kinds smoke,dust,mist] [--prefabs] [--out FILE]

The dry-run reads the built window (native_road_graph, native_settlements, the fine heights and water as preview.Scene does) and prints
the counts and the closest approach of every placement to a road, a settlement core and a gate. Exit 0 = no rule broken.
"""
import math
import os
import sys
import zlib
from collections import namedtuple

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import hero_spots as hs   # noqa: E402  (CELL, read_roads, the cell grouping)

GRID = 50.0               # m: the candidate grid (map metres)
MAX_SLOPE = 6.0           # degrees
DRY = 0.4                 # m over the sea: dry
ROAD_OFF = 30.0           # m from a carriageway centre line (dust: DUST_ROAD_OFF)
DUST_ROAD_OFF = 40.0
CORE_OFF = 40.0           # m beyond a settlement's radius; and from its gate
SMOKE_RING = (60.0, 300.0)
HOLLOW_R = 120.0          # m: the ring the hollow test samples
HOLLOW_DROP = 2.0         # m under the ring's mean

KINDS = {
    'smoke': dict(prefab='prt_outdoor_smoke_medium', share=0.5, spacing=180.0),
    'dust': dict(prefab='dust_spawner_a', share=0.25, spacing=260.0),
    'mist': dict(prefab='prt_wm_exponential_dust', share=0.08, spacing=200.0),   # cut to a third of 646 (share 0.5, 11-27 dry-run): valley scale
}
FLAG = {'smoke': '--window-smoke', 'dust': '--window-dust', 'mist': '--window-mist'}

Town = namedtuple('Town', 'id kind x y radius gx gy')     # map metres
Placed = namedtuple('Placed', 'kind prefab x y yaw')      # map metres, radians


def _u(kind, i, j):
    """Stable [0, 1) for a grid cell and kind: the same window always places the same pieces."""
    return zlib.crc32(f'{kind}:{i}:{j}'.encode('ascii')) / 4294967296.0


class Roads:
    """Carriageway segments in 40 m buckets (each segment is listed in every bucket its box touches). dist(x, y) is the exact distance to
    the centre line up to 40 m: a segment within 40 m of the query has a point in the query's 3x3 buckets, which reach 40 m in every direction."""
    BUCKET = 40.0

    def __init__(self, roads):
        self.b = {}
        for _, (_, poly) in roads.items():
            for (ax, ay), (bx, by) in zip(poly, poly[1:]):
                seg = (ax, ay, bx, by)
                i0, i1 = int(min(ax, bx) // self.BUCKET), int(max(ax, bx) // self.BUCKET)
                j0, j1 = int(min(ay, by) // self.BUCKET), int(max(ay, by) // self.BUCKET)
                for i in range(i0, i1 + 1):
                    for j in range(j0, j1 + 1):
                        self.b.setdefault((i, j), []).append(seg)

    @staticmethod
    def _seg_dist(px, py, ax, ay, bx, by):
        dx, dy = bx - ax, by - ay
        L2 = dx * dx + dy * dy
        t = 0.0 if L2 <= 0.0 else min(1.0, max(0.0, ((px - ax) * dx + (py - ay) * dy) / L2))
        return math.hypot(ax + dx * t - px, ay + dy * t - py)

    def dist(self, x, y):
        """Distance to the nearest carriageway centre line, or 40.0 when none is within 40 m."""
        ci, cj = int(x // self.BUCKET), int(y // self.BUCKET)
        best = self.BUCKET
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                for seg in self.b.get((ci + di, cj + dj), ()):
                    d = self._seg_dist(x, y, *seg)
                    if d < best:
                        best = d
        return best


def read_settlements(path, cx0, cy0):
    """[Town] from native_settlements_<scene>.tsv (scene metres: id, kind, centre x y, gate x y, radius, reach), in map metres."""
    out = []
    for ln in open(path, encoding='utf-8'):
        p = ln.rstrip('\n').split('\t')
        if ln.startswith('#') or len(p) < 7:
            continue
        out.append(Town(p[0], p[1], float(p[2]) + cx0, float(p[3]) + cy0, float(p[6]), float(p[4]) + cx0, float(p[5]) + cy0))
    return out


def slope_deg(ground, x, y):
    """Degrees of slope over 8 m, or None when the ground is unknown round the point."""
    samples = [ground(x + 4.0, y), ground(x - 4.0, y), ground(x, y + 4.0), ground(x, y - 4.0)]
    if any(s is None for s in samples):
        return None
    gx = (samples[0] - samples[1]) / 8.0
    gy = (samples[2] - samples[3]) / 8.0
    return math.degrees(math.atan(math.hypot(gx, gy)))


def candidates(kind, box, ground, sea, roads, towns):
    """The kind's placements over the box (map metres; x0, y0, x1, y1). ground(x, y) -> height in map metres' ground (None when unknown)."""
    spec = KINDS[kind]
    x0, y0, x1, y1 = box
    out = []
    taken = []
    off = DUST_ROAD_OFF if kind == 'dust' else ROAD_OFF
    i0, j0 = int(math.floor(x0 / GRID)), int(math.floor(y0 / GRID))
    i1, j1 = int(math.ceil(x1 / GRID)), int(math.ceil(y1 / GRID))
    for i in range(i0, i1):
        for j in range(j0, j1):
            x, y = (i + 0.5) * GRID, (j + 0.5) * GRID
            if not (x0 <= x < x1 and y0 <= y < y1):
                continue
            if _u(kind, i, j) >= spec['share']:
                continue
            z = ground(x, y)
            if z is None or z < sea + DRY:
                continue
            slope = slope_deg(ground, x, y)
            if slope is None or slope > MAX_SLOPE:
                continue
            if roads.dist(x, y) < off:
                continue
            near = [t for t in towns if math.hypot(x - t.x, y - t.y) < t.radius + CORE_OFF]
            if near or any(math.hypot(x - t.gx, y - t.gy) < CORE_OFF for t in towns):
                continue
            if kind == 'smoke':
                dmin = min((math.hypot(x - t.x, y - t.y) for t in towns), default=1e9)
                if not (SMOKE_RING[0] <= dmin <= SMOKE_RING[1]):
                    continue
            if kind == 'mist':
                ring = [ground(x + HOLLOW_R * math.cos(a), y + HOLLOW_R * math.sin(a)) for a in [k * math.pi / 4.0 for k in range(8)]]
                if any(r is None for r in ring):
                    continue
                if z - sum(ring) / 8.0 > -HOLLOW_DROP:
                    continue
            if any(math.hypot(x - tx, y - ty) < spec['spacing'] for tx, ty in taken):
                continue
            taken.append((x, y))
            yaw = math.radians(zlib.crc32(f'yaw:{kind}:{i}:{j}'.encode('ascii')) % 360)
            out.append(Placed(kind, spec['prefab'], x, y, yaw))
    return out


def place(kinds, box, ground, sea, roads, towns):
    """All placements of the chosen kinds (a list of kind names), in kind order."""
    out = []
    for k in kinds:
        out += candidates(k, box, ground, sea, roads, towns)
    return out


def xml(placements, ground, cx0, cy0, sea=-1e9, known=None, collect=None, extent=None):
    """countryside cells of the placements: ({(ix, iy): [entity xml]}, counts). ground(scene x, scene y) -> height in scene metres; the
    placements are map metres (scene = map less the window origin). A piece in water (under sea + 0.4), whose prefab the game lacks, or outside
    the window (extent = (width, height) in scene metres) is left out and counted."""
    groups, counts = {}, {}
    for p in placements:
        x, y = p.x - cx0, p.y - cy0
        if extent is not None and not (0.0 <= x < extent[0] and 0.0 <= y < extent[1]):
            counts['outside the window'] = counts.get('outside the window', 0) + 1
            continue
        if known is not None and p.prefab not in known:
            key = 'unknown prefab ' + p.prefab
            counts[key] = counts.get(key, 0) + 1
            continue
        z = ground(x, y)
        if z < sea + 0.4:
            counts['wet, left out'] = counts.get('wet, left out', 0) + 1
            continue
        groups.setdefault((int(x // hs.CELL), int(y // hs.CELL)), []).append(
            f'<game_entity prefab="{p.prefab}"><tags><tag name="cwe_fx"/></tags><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
            f'rotation_euler="0.000, 0.000, {p.yaw:.4f}" scale="1.000, 1.000, 1.000"/></game_entity>')
        counts[p.kind] = counts.get(p.kind, 0) + 1
        if collect is not None:
            collect.append(p)
    return groups, counts


def _dry_run(argv):
    import argparse
    import numpy as np
    sys.path.insert(0, os.path.join(HERE, 'preview'))
    import preview as pv   # noqa: E402  (preview/preview.py: Scene reads the fine heights and water as the 3D preview does)
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--box', help='x0,y0,x1,y1 in map metres (default: the settlements, padded 800 m)')
    ap.add_argument('--origin', help='cx0,cy0: the window origin in map metres (default: read from interiors_in_buildings_<scene>.tsv header)')
    ap.add_argument('--kinds', default='smoke,dust,mist')
    ap.add_argument('--prefabs', action='store_true')
    ap.add_argument('--out', help='write the placements (kind, prefab, x, y, yaw) as TSV')
    a = ap.parse_args(argv)
    kinds = [k for k in a.kinds.split(',') if k]
    cx0 = cy0 = None
    if a.origin:
        cx0, cy0 = (float(v) for v in a.origin.split(','))
    else:
        hp = os.path.join(a.module, f'interiors_in_buildings_{a.scene}.tsv')
        for ln in open(hp, encoding='utf-8'):
            if ln.startswith('# frame scene'):
                f = ln.split()
                cx0, cy0 = float(f[3]), float(f[4])
                break
    if cx0 is None:
        print('no window origin: pass --origin cx0,cy0')
        return 2
    towns = read_settlements(os.path.join(a.module, f'native_settlements_{a.scene}.tsv'), cx0, cy0)
    roads = Roads(hs.read_roads(os.path.join(a.module, f'native_road_graph_{a.scene}.tsv')))
    if a.box:
        box = tuple(float(v) for v in a.box.split(','))
    else:
        box = (min(t.x for t in towns) - 800, min(t.y for t in towns) - 800, max(t.x for t in towns) + 800, max(t.y for t in towns) + 800)
    TILE, REACH = 400.0, 240.0
    tiles = {}

    def tile(x, y):
        key = (int(math.floor(x / TILE)), int(math.floor(y / TILE)))
        if key not in tiles:
            tiles[key] = pv.Scene(a.module, a.scene, (key[0] + 0.5) * TILE, (key[1] + 0.5) * TILE, reach=REACH, step=2.0, log=lambda *x: None)
        return tiles[key]

    def ground(x, y):
        sc = tile(x, y)
        z = sc.ground_at(x, y)
        return None if z is None or not np.isfinite(z) else float(z)

    sea = float(tile(box[0], box[1]).sea)
    if not np.isfinite(sea):
        sea = -1e9
    placements = place(kinds, box, ground, sea, roads, towns)
    print(f'window {a.scene}: origin {cx0:.0f},{cy0:.0f}; box {box[0]:.0f},{box[1]:.0f} to {box[2]:.0f},{box[3]:.0f}; {len(towns)} settlements; sea {sea:.2f}')
    for k in kinds:
        ps = [p for p in placements if p.kind == k]
        if not ps:
            print(f'  {k}: 0 placements')
            continue
        d_road = min(roads.dist(p.x, p.y) for p in ps)
        d_core = min(min(math.hypot(p.x - t.x, p.y - t.y) - t.radius for t in towns) for p in ps)
        d_gate = min(min(math.hypot(p.x - t.gx, p.y - t.gy) for t in towns) for p in ps)
        print(f'  {k}: {len(ps)} placements ({KINDS[k]["prefab"]}); closest to a carriageway {d_road:.1f} m, to a core edge {d_core:.1f} m, '
              f'to a gate {d_gate:.1f} m')
        bad = [p for p in ps if ground(p.x, p.y) is None or ground(p.x, p.y) < sea + DRY]
        if bad:
            print(f'  PROBLEM {k}: {len(bad)} placements on wet or unknown ground')
            return 1
    if a.prefabs:
        import bake_entities
        known = bake_entities.known_prefabs(a.module, True)
        missing = sorted({p.prefab for p in placements if p.prefab not in known})
        for m in missing:
            print('PROBLEM prefab not in the game:', m)
        if missing:
            return 1
        print('prefabs: all', len({p.prefab for p in placements}), 'ids in the game')
    if a.out:
        with open(a.out, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('# kind\tprefab\tx\ty\tyaw (map metres, radians)\n')
            for p in placements:
                fh.write(f'{p.kind}\t{p.prefab}\t{p.x:.1f}\t{p.y:.1f}\t{p.yaw:.4f}\n')
    return 0


if __name__ == '__main__':
    sys.exit(_dry_run(sys.argv[1:]))
