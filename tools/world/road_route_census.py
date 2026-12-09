"""The road route census for R-89 (tools/design/ARMY_MOVEMENT_TERRAIN.md 4.2): for every pair of settlement gates a few
kilometres apart, the road route's time against the straight way's, blind (its length, as RoadRouting's rule was) and on
the going (going_<scene>.bin), and whether the road itself stays on ground a campaign land party may walk. Offline: it
reads a finished build's road graph, its going raster and a cached campaign face-type raster. No game.

It answers, before any game run: at a given slack, what share of trips takes the road; and how many road stretches the
mod's RoadRouting must refuse because the campaign navmesh under them is not walkable (it samples a road leg every 20 m).

    python -I tools/world/road_route_census.py --module "<...>/Modules/CalradiaWorldEngineHyMap" --going <dir>/going_<scene>.bin

The straight line stands in for native's path (which is never shorter), so the shares here are a floor for the road.
"""
import argparse
import glob
import heapq
import math
import os
import re
import struct
import sys

import numpy as np

SPEED = {1: 1.20, 2: 1.12, 3: 1.06}                 # RoadNetwork.SpeedFactor
WALKABLE = {1, 2, 3, 4, 5, 6, 15, 16, 17, 20}       # DefaultPartyNavigationModel.IsTerrainTypeValidForDefault (1.5.7)
NAMES = {0: 'none', 1: 'Plain', 2: 'Desert', 3: 'Snow', 4: 'Forest', 5: 'Steppe', 6: 'Fording', 7: 'Mountain', 8: 'Lake', 10: 'Water',
         11: 'River', 13: 'Canyon', 14: 'RuralArea', 15: 'Swamp', 16: 'Dune', 17: 'Bridge', 18: 'CoastalSea', 19: 'OpenSea', 20: 'Beach',
         21: 'Cliff', 22: 'NonNavigableRiver', 23: 'LandRestriction', 24: 'SeaRestriction', 25: 'UnderBridge'}
GROUND_G = {0: 1.0, 1: 0.8, 2: 0.5, 3: 0.65, 4: 0.7, 5: 1.0}   # MarchGoing.GroundG, a foot host


def scene_map(module, scene):
    kv = {'scale': 50.0, 'cx0': 0.0, 'cy0': 0.0}
    try:
        for line in open(os.path.join(module, 'native_scene_map_%s.txt' % scene), encoding='utf-8-sig'):
            if '=' in line:
                k, v = line.split('=', 1)
                try:
                    kv[k.strip()] = float(v)
                except ValueError:
                    pass
    except OSError:
        pass
    return kv['scale'], kv['cx0'], kv['cy0']


def load_graph(module, scene):
    nodes = {}
    for line in open(os.path.join(module, 'native_road_nodes_%s.tsv' % scene), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) >= 4:
            nodes[int(f[0])] = (f[1], float(f[2]), float(f[3]))
    segs = []
    for line in open(os.path.join(module, 'native_road_graph_%s.tsv' % scene), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) < 8:
            continue
        pts = np.array([[float(v) for v in p.split(',')] for p in f[7].split()], np.float64)
        if len(pts) < 2:
            continue
        length = float(np.hypot(*np.diff(pts, axis=0).T).sum())
        tier = int(f[1].lstrip('T')) if f[1].lstrip('T').isdigit() else 3
        segs.append({'tier': tier, 'flags': f[4], 'a': int(f[5]), 'b': int(f[6]), 'pts': pts, 'len': length})
    return nodes, segs


def face_raster(cache, scale, extent):
    """The finest cached campaign face-type raster at the world's origin (road_data.terrain_raster): (T, step) or None."""
    pat = re.compile(r'terrain_naval_(\d+)_([0-9.]+)_0_0_([0-9.]+)_(\d+)\.npy$')
    best = None
    for f in glob.glob(os.path.join(cache, 'terrain_naval_*.npy')):
        m = pat.search(os.path.basename(f))
        if m and float(m.group(3)) == scale and int(m.group(1)) * float(m.group(2)) >= extent and (best is None or float(m.group(2)) < best[1]):
            best = (f, float(m.group(2)))
    if best is None:
        return None
    print('faces: %s' % os.path.basename(best[0]))
    return np.load(best[0], mmap_mode='r'), best[1]


def read_going(path):
    with open(path, 'rb') as f:
        data = f.read()
    magic, version, w, h, cell, ox, oy = struct.unpack_from('<4siiifff', data, 0)
    if magic != b'CWGO' or version != 1 or len(data) != 28 + 3 * w * h:
        raise SystemExit('%s is not a CWGO v1 going raster' % path)
    ground = np.frombuffer(data, np.uint8, w * h, 28).reshape(h, w)
    grade = np.frombuffer(data, np.int8, w * h * 2, 28 + w * h).reshape(h, w, 2)
    return ground, grade, cell


def slope_g(grade):
    return np.minimum(1.0, np.exp(-3.5 * np.abs(grade + 0.05)) / math.exp(-3.5 * 0.05))


def going_time(ground, grade, cell, a, b, step=50.0):
    """MarchGoing.TimeOnGoing for one straight stretch, a foot host, no snow: scene metres."""
    d = b - a
    length = float(np.hypot(*d))
    if length < 1e-3:
        return 0.0
    parts = max(1, int(math.ceil(length / step)))
    t = (np.arange(parts) + 0.5) / parts
    x, y = a[0] + d[0] * t, a[1] + d[1] * t
    i = np.floor(x / cell).astype(int)
    j = np.floor(y / cell).astype(int)
    inside = (i >= 0) & (j >= 0) & (i < ground.shape[1]) & (j < ground.shape[0])
    ic, jc = np.clip(i, 0, ground.shape[1] - 1), np.clip(j, 0, ground.shape[0] - 1)
    cls = np.where(inside, ground[jc, ic] & 7, 0)
    g = np.array([GROUND_G.get(int(c), 1.0) for c in cls])
    along = np.where(inside, (grade[jc, ic, 0] * d[0] + grade[jc, ic, 1] * d[1]) / (100.0 * length), 0.0)
    f = np.clip(g * slope_g(along), 0.25, 1.10)
    return float((length / parts / f).sum())


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True)
    ap.add_argument('--scene', default='cwe_naval_hyw')
    ap.add_argument('--cache', default=os.path.join(os.path.expanduser('~'), 'cwe_world_cache'))
    ap.add_argument('--going', help='going_<scene>.bin (without it only the blind comparison is made)')
    ap.add_argument('--least', type=float, default=1500.0, help='shortest trip counted, metres (RoadRouting.MinTrip)')
    ap.add_argument('--most', type=float, default=9000.0, help='longest trip counted, metres as the crow flies (3 town spacings)')
    a = ap.parse_args()
    scale, ox, oy = scene_map(a.module, a.scene)
    nodes, segs = load_graph(a.module, a.scene)
    print('graph: %d nodes (%d gates), %d segments, %.0f km' % (len(nodes), sum(1 for n in nodes.values() if n[0].startswith('gate')), len(segs), sum(s['len'] for s in segs) / 1000.0))

    # Which road stretches leave ground the campaign lets a land party walk (sampled every 20 m, as RoadRouting.Walkable).
    faces = face_raster(a.cache, scale, max(float(s['pts'].max()) for s in segs))   # (one that covers the whole road graph)
    bad_types = {}
    if faces is not None:
        T, step = faces
        for s in segs:
            p = s['pts']
            seg_len = np.hypot(*np.diff(p, axis=0).T)
            cum = np.concatenate([[0.0], np.cumsum(seg_len)])
            at = np.arange(0.0, cum[-1], 20.0)
            x = np.interp(at, cum, p[:, 0])
            y = np.interp(at, cum, p[:, 1])
            ix = np.clip((x // step).astype(int), 0, T.shape[1] - 1)   # (the graph's coordinates are the raster's: world metres from the map's origin)
            iy = np.clip((y // step).astype(int), 0, T.shape[0] - 1)
            types = np.asarray(T[iy, ix])
            off = ~np.isin(types, list(WALKABLE))
            s['off'] = int(off.sum())
            s['off_m'] = float(off.sum() * 20.0)
            for t in np.unique(types[off]):
                bad_types[int(t)] = bad_types.get(int(t), 0) + int((types[off] == t).sum())
        bad = [s for s in segs if s['off'] > 0]
        print('walkable: %d of %d segments have a sample off walkable campaign ground (%.1f km of %.0f km); by flag: %s'
              % (len(bad), len(segs), sum(s['off_m'] for s in bad) / 1000.0, sum(s['len'] for s in segs) / 1000.0,
                 ', '.join('%s %d' % (k or 'plain', sum(1 for s in bad if ((k in s['flags']) if k else not s['flags']))) for k in ('bridge', 'pass', 'ford', 'ferry', ''))))
        print('  the ground under those samples: %s' % ', '.join('%s %d' % (NAMES.get(t, str(t)), n) for t, n in sorted(bad_types.items(), key=lambda kv: -kv[1])))
        print('  (a face raster cell is %.0f m: a road along a face edge can read the wrong face; the game samples the navmesh itself)' % step)
    else:
        print('walkable: no cached face raster; not checked')
        for s in segs:
            s['off'] = 0

    going = read_going(a.going) if a.going else None

    # Dijkstra from every gate, by time (length / the tier's speed).
    adj = {}
    for k, s in enumerate(segs):
        w = s['len'] / SPEED.get(s['tier'], 1.0)
        adj.setdefault(s['a'], []).append((s['b'], w, k))
        adj.setdefault(s['b'], []).append((s['a'], w, k))
    gates = [i for i, n in nodes.items() if n[0].startswith('gate') and i in adj]
    rows = []
    for g in gates:
        dist, bad_on = {g: 0.0}, {g: False}
        heap = [(0.0, g)]
        while heap:
            d, u = heapq.heappop(heap)
            if d > dist.get(u, 1e30) or d > a.most * 3.0:
                continue
            for v, w, k in adj.get(u, ()):
                nd = d + w
                if nd < dist.get(v, 1e30):
                    dist[v] = nd
                    bad_on[v] = bad_on[u] or segs[k]['off'] > 0
                    heapq.heappush(heap, (nd, v))
        gx, gy = nodes[g][1], nodes[g][2]
        for h in gates:
            if h <= g:
                continue
            hx, hy = nodes[h][1], nodes[h][2]
            straight = math.hypot(hx - gx, hy - gy)
            if straight < a.least or straight > a.most:
                continue
            road = dist.get(h)
            off_time = None
            if going is not None and road is not None:
                # (scene metres = graph metres less the map's origin)
                off_time = going_time(going[0], going[1], going[2], np.array([gx - ox, gy - oy]), np.array([hx - ox, hy - oy]))
            rows.append((straight, road, bad_on.get(h, False), off_time))
    n = len(rows)
    if n == 0:
        print('no gate pairs in range')
        return 1
    routed = [r for r in rows if r[1] is not None]
    clean = [r for r in routed if not r[2]]
    print('trips: %d gate pairs %.1f-%.1f km apart; a road between them %d (%.0f %%); of those, a stretch off walkable ground on the way %d (%.0f %%)'
          % (n, a.least / 1000.0, a.most / 1000.0, len(routed), 100.0 * len(routed) / n, len(routed) - len(clean), 100.0 * (len(routed) - len(clean)) / max(1, len(routed))))
    ratio = np.array([r[1] / r[0] for r in routed])
    print('road time over the straight line (blind): p10 %.2f, p50 %.2f, p90 %.2f' % tuple(np.percentile(ratio, (10, 50, 90))))
    for slack in (1.15, 1.3, 1.5, 2.0):
        print('  blind, slack %.2f: the road is taken on %.0f %% of the trips that have one' % (slack, 100.0 * float((ratio <= slack).mean())))
    if going is not None:
        gr = np.array([r[1] / r[3] for r in routed if r[3]])
        slow = np.array([r[3] / r[0] for r in routed if r[3]])
        print('the straight way on the going takes x%.2f its length (p50; p90 x%.2f)' % tuple(np.percentile(slow, (50, 90))))
        print('road time over the straight way on the going: p10 %.2f, p50 %.2f, p90 %.2f' % tuple(np.percentile(gr, (10, 50, 90))))
        for slack in (1.03, 1.15, 1.3, 1.4, 1.5, 2.0):
            print('  on the going, slack %.2f: the road is taken on %.0f %% of the trips that have one' % (slack, 100.0 * float((gr <= slack).mean())))
    return 0


if __name__ == '__main__':
    sys.exit(main())
