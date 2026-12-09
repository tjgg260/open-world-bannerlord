"""The summits a road passes, from the world's own heights (R-125, the valley RPG brief 2026-11-24; tools/design/VALLEY_ACTIVITIES.md).

    python -I lookouts_table.py <heights.npz> <native_road_graph_<scene>.tsv> <out land_lookouts_<scene>.tsv> [--sites f ...] [--assets f ...] [--places f ...] [--settlements f ...] [--max N]

The valley's places table (wilderness_sites_<scene>.tsv, written by wild_build.py from S5's land run) holds shrines and mills and no lookout, so play:things_places
found "no standing lookout" (vc6 run 20261125_005648). A lookout is not placed by hand: it is a SUMMIT, the highest ground within 300 m, standing 30 m or more over the
lowest ground within 700 m, with a road passing within 150 m (a rider can be told of it) and the country opening out from it (the mean of its sight lines to 3 km at least
1,400 m, the shortest at least 150 m: not a knoll in a wood's lee). Where several qualify within 1,200 m of each other the one with the longest sight wins. The game reads
the table (Gameplay/Alive/LandLookouts.cs) and puts a cairn of native stones on each top while the player is near; at the top the country round is sketched on the map.

A rider on that road must also be able to SEE the top as he passes (vc9 run 20261127_074415: lk_1 stood 113 m over the lowest ground with a road 81 m off,
but every one of play:things_places' 18 sight checks from its flank was blocked by the hill's own brow -- the game's ray, and this file's heights, agree): from at
least TOLD_SAMPLES road samples 56-170 m out on the road that passes nearest, a rider's eye (RIDER_EYE over the road) sees the mark Places.Sight looks for -- 4 m
over the top, or 2.5 m over its near face -- over the heights. The table (v2) writes where on the road he is first told (told_x, told_y, told_m: the farthest such
sample) and where the road passes nearest (pass_x, pass_y), for the game's test word to ride that road.

The heights file is the window build's (H [row = y / sp, column = x / sp], cx0, cy0, sp: scene metres from the window's origin in map metres). The road graph is the world's
(map metres; every edge with a point in the window is used). What already stands is named so a summit is left alone: --sites (wilderness_sites_<scene>.tsv), --assets
(custom_assets_<scene>.tsv), --places (land_places_<scene>.tsv) within 40 m, --settlements (native_settlements_<scene>.tsv) within 250 m of a middle. Nothing is placed that the land does not give: a summit is a reading of the heights.
"""
import math
import os
import sys

import numpy as np

# The rule. Metres.
PEAK_RADIUS = 300.0        # the highest ground within this
RISE = 30.0                # over the lowest ground within RISE_RADIUS
RISE_RADIUS = 700.0
ROAD_REACH = 150.0         # a road within this: a rider can be told of it (Places.SightBig 170 m)
ROAD_CLEAR = 25.0          # but not under it: a cairn does not stand in the road
SIGHT_MEAN, SIGHT_MIN = 1400.0, 150.0
SIGHT_RANGE = 3000.0
EYE = 2.0
SPACING = 1200.0           # between two lookouts
RIM = 150.0                # in from the window's edge
SLOPE = 0.30               # rise over run at the top: a cairn stands on a top, not on a crag
BUILT_CLEAR = 40.0         # from anything built or placed
SETTLEMENT_CLEAR = 250.0   # from a settlement's middle
SEA = 3.0
RAYS = 48
MAX = 12
# Told from the road (Gameplay/Alive/Places.cs, Sight): a rider is told of a lookout within SightBig (170 m), not nearer than 50 m + its radius (it is about to
# be found), when his eye sees 4 m over its middle or 2.5 m over its near face (radius + 1.5 m out on his side).
TOLD_REACH = 170.0
TOLD_NEAR = 56.0
RIDER_EYE = 2.4
TOP_MARK = 4.0
FACE_MARK = 2.5
RADIUS = 6.0
TOLD_SAMPLES = 2           # road samples 25 m apart: 50 m of road from which it is in sight


def sliding(H, radius_cells, fn):
    """fn (max or min) of H over a square of +-radius_cells, edges repeated."""
    from numpy.lib.stride_tricks import sliding_window_view
    r = int(radius_cells)
    padded = np.pad(H, r, mode='edge')
    return fn(sliding_window_view(padded, (2 * r + 1, 2 * r + 1)), axis=(2, 3))


def bilinear(H, sp, x, y):
    """Heights at scene metres (x, y), arrays; clamped to the grid."""
    n = H.shape[0]
    fx = np.clip(np.asarray(x, dtype=np.float64) / sp, 0, n - 1.001)
    fy = np.clip(np.asarray(y, dtype=np.float64) / sp, 0, n - 1.001)
    j0, i0 = np.floor(fx).astype(int), np.floor(fy).astype(int)
    tx, ty = fx - j0, fy - i0
    return (H[i0, j0] * (1 - tx) * (1 - ty) + H[i0, j0 + 1] * tx * (1 - ty) + H[i0 + 1, j0] * (1 - tx) * ty + H[i0 + 1, j0 + 1] * tx * ty)


def sight(H, sp, x, y, eye=EYE, reach=SIGHT_RANGE, rays=RAYS):
    """(mean, shortest) of how far, along `rays` bearings, the ground stays in view from a stander at (x, y): the farthest sample whose elevation angle is no lower than
    every nearer sample's (a ray ends where the window does)."""
    n = H.shape[0]
    size = n * sp
    z0 = float(bilinear(H, sp, x, y)) + eye
    d = np.arange(sp, reach + sp, sp * 2.0)
    far = []
    for b in range(rays):
        a = 2.0 * math.pi * b / rays
        px, py = x + math.cos(a) * d, y + math.sin(a) * d
        ok = (px >= 0) & (px < size - sp) & (py >= 0) & (py < size - sp)
        if not ok.any():
            far.append(0.0)
            continue
        k = len(d) if ok.all() else int(np.nonzero(~ok)[0][0])   # (to the window's edge)
        if k == 0:
            far.append(0.0)
            continue
        ang = (bilinear(H, sp, px[:k], py[:k]) - z0) / d[:k]
        run = np.maximum.accumulate(ang)
        seen = d[:k][ang >= run - 1e-12]
        far.append(float(seen[-1]))
    return float(np.mean(far)), float(np.min(far))


def clear_line(H, sp, a, b, slack=0.3):
    """Whether the ground stays under the straight line a -> b ((x, y, z), scene metres), sampled every half cell between the two ends."""
    d = math.hypot(b[0] - a[0], b[1] - a[1])
    k = max(2, int(d / (sp * 0.5)))
    t = np.linspace(0.0, 1.0, k + 1)[1:-1]
    if len(t) == 0:
        return True
    x = a[0] + (b[0] - a[0]) * t
    y = a[1] + (b[1] - a[1]) * t
    z = a[2] + (b[2] - a[2]) * t
    return bool(np.all(bilinear(H, sp, x, y) <= z + slack))


def told_from_road(H, sp, x, y, z, roads, edges=None, radius=RADIUS):
    """Where a rider on the road past a top is told of it, by Places.Sight's own test over the heights. Of the road that passes nearest (its edge in the
    road graph), the samples TOLD_NEAR-TOLD_REACH m from the top from which a rider's eye sees TOP_MARK over it or FACE_MARK over its near face.
    (how many, the farthest of them (x, y, metres) or None, the nearest road sample (x, y))."""
    dist = np.hypot(roads[:, 0] - x, roads[:, 1] - y)
    k = int(np.argmin(dist))
    near = (float(roads[k, 0]), float(roads[k, 1]))
    same = np.ones(len(roads), dtype=bool) if edges is None else (edges == edges[k])
    idx = np.nonzero(same & (dist >= TOLD_NEAR) & (dist <= TOLD_REACH))[0]
    top = (x, y, z + TOP_MARK)
    seen = []
    for i in idx.tolist():
        rx, ry = float(roads[i, 0]), float(roads[i, 1])
        eye = (rx, ry, float(bilinear(H, sp, rx, ry)) + RIDER_EYE)
        ux, uy = (rx - x) / dist[i], (ry - y) / dist[i]
        fx, fy = x + ux * (radius + 1.5), y + uy * (radius + 1.5)
        face = (fx, fy, float(bilinear(H, sp, fx, fy)) + FACE_MARK)
        if clear_line(H, sp, eye, top) or clear_line(H, sp, eye, face):
            seen.append(i)
    if not seen:
        return 0, None, near
    far = max(seen, key=lambda i: dist[i])
    return len(seen), (float(roads[far, 0]), float(roads[far, 1]), float(dist[far])), near


def summits(H, sp):
    """(row, col) of every top: the highest ground within PEAK_RADIUS, RISE over the lowest within RISE_RADIUS, above the sea, on a slope a cairn can stand on."""
    top = sliding(H, round(PEAK_RADIUS / sp), np.max)
    low = sliding(H, round(RISE_RADIUS / sp), np.min)
    gy, gx = np.gradient(H, sp)
    steep = np.hypot(gx, gy) > SLOPE
    mask = (H >= top - 1e-6) & (H - low >= RISE) & (H > SEA) & ~steep
    # a flat top is many equal cells: the first of each
    ii, jj = np.nonzero(mask)
    keep, seen = [], []
    for i, j in zip(ii.tolist(), jj.tolist()):
        if any(abs(i - a) <= 2 and abs(j - b) <= 2 for a, b in seen[-20:]):
            continue
        seen.append((i, j))
        keep.append((i, j))
    return keep


def read_roads(path, ox, oy, size, step=25.0):
    """The road samples inside the window, scene metres (every edge of the world's road graph; the file is in map metres)."""
    return read_road_edges(path, ox, oy, size, step)[0]


def read_road_edges(path, ox, oy, size, step=25.0):
    """(samples, edge): the road samples inside the window, scene metres, and the graph edge (its line in the file) each lies on."""
    pts_out, edge_out = [], []
    with open(path, encoding='utf-8') as fh:
        for n, ln in enumerate(fh):
            f = ln.rstrip('\n').split('\t')
            if len(f) < 8 or not f[1].startswith('T'):
                continue
            try:
                pts = [(float(p.split(',')[0]) - ox, float(p.split(',')[1]) - oy) for p in f[7].split()]
            except ValueError:
                continue
            carry = 0.0
            for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
                seg = math.hypot(x1 - x0, y1 - y0)
                if seg < 1e-6:
                    continue
                s = carry
                while s <= seg:
                    p = (x0 + (x1 - x0) * s / seg, y0 + (y1 - y0) * s / seg)
                    if 0 <= p[0] <= size and 0 <= p[1] <= size:
                        pts_out.append(p)
                        edge_out.append(n)
                    s += step
                carry = s - seg
    return np.array(pts_out, dtype=np.float64).reshape(-1, 2), np.array(edge_out, dtype=np.int64)


def read_xy(paths, xcol, ycol):
    """x, y (scene metres) of the rows of tab-separated tables, from the named columns; comment lines and rows without numbers there are skipped."""
    out = []
    for path in paths:
        with open(path, encoding='utf-8') as fh:
            for ln in fh:
                if not ln.strip() or ln.startswith('#'):
                    continue
                f = ln.rstrip('\n').split('\t')
                try:
                    out.append((float(f[xcol]), float(f[ycol])))
                except (ValueError, IndexError):
                    continue
    return np.array(out, dtype=np.float64).reshape(-1, 2)


def pick(H, sp, roads, built=None, limit=MAX, settlements=None, edges=None):
    """The lookouts: [(x, y, z, sight_mean, sight_min, road_m, rise_m, told_x, told_y, told_m, pass_x, pass_y)] best sight first, no two within SPACING.
    edges: the road graph edge of each road sample (read_road_edges); without it the samples are one road."""
    n = H.shape[0]
    size = n * sp
    low = sliding(H, round(RISE_RADIUS / sp), np.min)
    cands = []
    for i, j in summits(H, sp):
        x, y = j * sp, i * sp
        if not (RIM < x < size - RIM and RIM < y < size - RIM):
            continue
        if len(roads) == 0:
            continue
        road = float(np.min(np.hypot(roads[:, 0] - x, roads[:, 1] - y)))
        if road > ROAD_REACH or road < ROAD_CLEAR:
            continue
        if built is not None and len(built) and float(np.min(np.hypot(built[:, 0] - x, built[:, 1] - y))) < BUILT_CLEAR:
            continue
        if settlements is not None and len(settlements) and float(np.min(np.hypot(settlements[:, 0] - x, settlements[:, 1] - y))) < SETTLEMENT_CLEAR:
            continue
        mean, short = sight(H, sp, x, y)
        if mean < SIGHT_MEAN or short < SIGHT_MIN:
            continue
        seen, told, near = told_from_road(H, sp, x, y, float(H[i, j]), roads, edges)
        if seen < TOLD_SAMPLES:
            continue
        cands.append((mean, x, y, float(H[i, j]), short, road, float(H[i, j] - low[i, j]), told, near))
    cands.sort(key=lambda c: c[0], reverse=True)
    out = []
    for mean, x, y, z, short, road, rise, told, near in cands:
        if any(math.hypot(x - o[0], y - o[1]) < SPACING for o in out):
            continue
        out.append((x, y, z, mean, short, road, rise, told[0], told[1], told[2], near[0], near[1]))
        if len(out) >= limit:
            break
    return out


def write(path, rows, ox, oy, sp, source=''):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(f'# land_lookouts v2 frame scene {ox:.3f} {oy:.3f} sp={sp:g} (lookouts_table.py: the summits a road passes and sees, scene metres; {source})\n')
        f.write('# id\tx\ty\tz\tradius\tsight_mean\tsight_min\troad_m\trise_m\ttold_x\ttold_y\ttold_m\tpass_x\tpass_y\n')
        for k, (x, y, z, mean, short, road, rise, tx, ty, tm, px, py) in enumerate(rows):
            f.write(f'lk_{k}\t{x:.1f}\t{y:.1f}\t{z:.2f}\t{RADIUS:g}\t{mean:.0f}\t{short:.0f}\t{road:.0f}\t{rise:.0f}\t{tx:.1f}\t{ty:.1f}\t{tm:.0f}\t{px:.1f}\t{py:.1f}\n')


def main(argv):
    opts = {'--sites': [], '--assets': [], '--places': [], '--settlements': []}
    pos, limit, rest, cur = [], MAX, list(argv), None
    while rest:
        a = rest.pop(0)
        if a in opts:
            cur = a
        elif a == '--max' and rest:
            limit = int(rest.pop(0))
            cur = None
        elif cur is not None and not a.startswith('--'):
            opts[cur].append(a)
        else:
            pos.append(a)
            cur = None
    if len(pos) != 3:
        print(__doc__)
        return 2
    z = np.load(pos[0])
    H, sp, ox, oy = z['H'].astype(np.float64), float(z['sp']), float(z['cx0']), float(z['cy0'])
    roads, edges = read_road_edges(pos[1], ox, oy, H.shape[0] * sp)
    built = np.vstack([read_xy(opts['--sites'], 4, 5), read_xy(opts['--assets'], 1, 2), read_xy(opts['--places'], 2, 3)])
    settlements = read_xy(opts['--settlements'], 4, 5)
    rows = pick(H, sp, roads, built, limit, settlements, edges)
    write(pos[2], rows, ox, oy, sp, f"from {os.path.basename(pos[0])}")
    print(f'{len(rows)} lookouts to {pos[2]}: ' + ', '.join(f'({r[0]:.0f},{r[1]:.0f}) sight {r[3]:.0f} m road {r[5]:.0f} m told at {r[9]:.0f} m' for r in rows))
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
