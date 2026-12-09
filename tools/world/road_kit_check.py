"""--road-kit's puddles on a BUILT world's own roads and fine ground, checked before the next build (R-127 asset 4):

    python -I tools/world/road_kit_check.py <module dir> <scene> [out.tsv]

Reads native_road_graph_<scene>.tsv (world metres), native_land_paths_<scene>.tsv (scene metres), terrain_fine_<scene> and
native_settlements_<scene>.tsv, runs road_kit.puddles as the builder would, then checks every puddle again on a finer net
than the rule's own: floating or buried rim, tilt, its rim inside its way's carriageway, no ford or bridge. Exit 1 on a
finding. Not read here: the rivers' water (the builder passes river_water; a land-growth lane's stream crossing is not
flagged in the tables), so "at a river" prints 0.
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fine_heights  # noqa: E402
import native_ground as ng  # noqa: E402
import road_kit as rk  # noqa: E402
import settlements  # noqa: E402

FLOAT_MAX, BURY_MAX = 0.10, 0.06     # m a rim point may stand over / under the ground


def _polyline(text, dx=0.0, dy=0.0):
    return [(float(a) - dx, float(b) - dy) for a, b in (p.split(',') for p in text.split())]


def main(M, scene, out=None):
    fg = fine_heights.FineGrid(M, scene)
    ox, oy = fg.ox, fg.oy
    span = fg.node * fg.nodes
    miss = [0]

    def ground(x, y):
        h = fg.height(x + ox, y + oy)
        if h is None:
            miss[0] += 1
            return 1e6 * math.sin(x * 12.9898 + y * 78.233)       # (no fine node here: never flat, so never a puddle)
        return h
    segs = []
    for line in open(os.path.join(M, f'native_road_graph_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        if line.startswith('#') or len(c) < 8:
            continue
        pts = [p for p in _polyline(c[7], ox, oy) if 0 < p[0] < span and 0 < p[1] < span]
        if len(pts) > 2:
            segs.append(dict(id=c[0], tier=int(c[1][1:]), surface=c[3], flags=[f for f in c[4].split(',') if f], pts=pts))
    for line in open(os.path.join(M, f'native_land_paths_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        if line.startswith('#') or len(c) < 5:
            continue
        pts = _polyline(c[4])
        if len(pts) > 2:
            segs.append(dict(id=c[0], tier={'road': 2}.get(c[1], 3), flags=['land_growth', c[1]], pts=pts))
    towns = []
    for line in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        if not line.startswith('#') and len(c) > 7:
            towns.append((float(c[2]), float(c[3]), max(float(c[6]), float(c[7]))))
    rows = rk.puddles(segs, ground, towns)
    bad, worst, kinds = [], dict(fl=0.0, bu=0.0, tilt=0.0, edge=9.0), {}
    for n, x, y, z, roll, pitch, yaw, sx, sy in rows:
        R = settlements._euler_matrix(roll, pitch, yaw)
        hl, hw = rk.PUDDLE[n][0] * sx, rk.PUDDLE[n][1] * sy
        d = []
        for u in np.linspace(-1, 1, 9):
            for v in np.linspace(-1, 1, 5):
                if u * u + v * v > 1.3:
                    continue                      # (the mesh is an oval: its box's corners are not drawn)
                wx, wy, wz = np.array([x, y, z]) + R @ np.array([u * hl, v * hw, 0.0])
                d.append(wz - ground(wx, wy))
        fl, bu, tilt = max(d), -min(d), math.degrees(math.hypot(roll, pitch))
        best = None
        for s in segs:
            p = np.asarray(s['pts'])
            if np.abs(p[:, 0] - x).min() > 30 or np.abs(p[:, 1] - y).min() > 30:
                continue
            a, b = p[:-1], p[1:]
            t = np.clip(((x - a[:, 0]) * (b[:, 0] - a[:, 0]) + (y - a[:, 1]) * (b[:, 1] - a[:, 1])) / np.maximum(((b - a) ** 2).sum(1), 1e-9), 0, 1)
            dist = float(np.hypot(a[:, 0] + t * (b[:, 0] - a[:, 0]) - x, a[:, 1] + t * (b[:, 1] - a[:, 1]) - y).min())
            if best is None or dist < best[0]:
                best = (dist, s)
        dist, s = best
        inside = ng.WAYS[ng.way_kind(s)][0] - (dist + hw)     # > 0: the rim is inside the carriageway
        why = []
        if fl > FLOAT_MAX:
            why.append(f'floats {fl:.2f}')
        if bu > BURY_MAX:
            why.append(f'buried {bu:.2f}')
        if tilt > math.degrees(rk.TILT_MAX) + 0.01:
            why.append(f'tilt {tilt:.1f}')
        if inside < 0.0:
            why.append(f'rim {-inside:.2f} m past the carriageway')
        if set(s['flags']) & {'ford', 'bridge'}:
            why.append('ford or bridge')
        worst = dict(fl=max(worst['fl'], fl), bu=max(worst['bu'], bu), tilt=max(worst['tilt'], tilt), edge=min(worst['edge'], inside))
        kinds[ng.way_kind(s)] = kinds.get(ng.way_kind(s), 0) + 1
        if why:
            bad.append((n, round(x, 1), round(y, 1), s['id'], '; '.join(why)))
    km = sum(float(np.hypot(*np.diff(np.asarray(s['pts']), axis=0).T).sum()) for s in segs) / 1000.0
    print(f'road kit check: {len(rows)} puddles on {km:.0f} km of ways ({len(segs)} segments) in {scene}; by way: {kinds}')
    print(f"  worst: floats {worst['fl']:.3f} m (limit {FLOAT_MAX}), buried {worst['bu']:.3f} m (limit {BURY_MAX}), tilt {worst['tilt']:.2f} deg "
          f"(limit {math.degrees(rk.TILT_MAX):.0f}), rim inside the carriageway by at least {worst['edge']:.2f} m; ground samples off the fine nodes {miss[0]}")
    print(f'  findings: {len(bad)}')
    for b in bad[:20]:
        print('   ', b)
    if out:
        with open(out, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('# prefab\tx\ty\tz\troll\tpitch\tyaw\tsx\tsy\n')
            for r in rows:
                fh.write(r[0] + '\t' + '\t'.join(f'{v:.4f}' for v in r[1:]) + '\n')
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1], sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else None))
