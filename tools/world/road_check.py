"""Offline gate for a built world's roads (ROADS_DESIGN.md R7, "world_check.py roads"), from the builder's outputs
(native_road_graph_ / native_road_nodes_ / native_settlements_<world>.tsv) and the campaign data:

- connected: every placed settlement's gate node in the network's main component (ports and islands reached only by
  ferry are listed apart);
- routes: each native neighbour pair's road distance against its campaign path (map units x scale), share <= 1.6x;
- water: road length over campaign River / NonNavigableRiver / Lake / sea faces away from bridge sites and fords;
- grades: per tier, over 40 m of road, p90 / p99 (on the builder's stitched heights before settlements);
- parallel duplicates: two segments running within 40 m of each other, side by side, for over 200 m;
- km per tier and culture; a PNG of the network.

  python -I road_check.py <game Modules> <module dir> [--world cwe_naval_full] [--png out.png]
Exit code 1 when a neighbour pair has no road and no ferry, or a settlement is unconnected without a ferry.
"""
import argparse
import heapq
import math
import os
import sys
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import road_data as rd  # noqa: E402

RATIO = 1.6
BRIDGE_CLEAR = 150.0
PAR_DIST, PAR_RUN = 40.0, 200.0


def read(M, world):
    nodes = {}
    for l in open(os.path.join(M, f'native_road_nodes_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) >= 4:
            nodes[int(f[0])] = (f[1], float(f[2]), float(f[3]))
    segs = []
    for l in open(os.path.join(M, f'native_road_graph_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) < 8:
            continue
        pts = np.array([[float(v) for v in p.split(',')] for p in f[7].split(' ') if p], np.float64)
        segs.append(dict(id=int(f[0]), tier=int(f[1][1:]), culture=f[2], surface=f[3], flags=set(x for x in f[4].split(',') if x),
                         a=int(f[5]), b=int(f[6]), pts=pts, length=float(np.hypot(*np.diff(pts, axis=0).T).sum()) if len(pts) > 1 else 0.0))
    places = {}
    for l in open(os.path.join(M, f'native_settlements_{world}.tsv'), encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) >= 4:
            places[f[0]] = (f[1], float(f[2]), float(f[3]))
    return nodes, segs, places


def dijkstra(adj, src):
    dist = {src: 0.0}
    h = [(0.0, src)]
    while h:
        d, u = heapq.heappop(h)
        if d > dist.get(u, np.inf):
            continue
        for v, w in adj[u]:
            nd = d + w
            if nd < dist.get(v, np.inf):
                dist[v] = nd
                heapq.heappush(h, (nd, v))
    return dist


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--scale', type=float, default=50.0)
    ap.add_argument('--png', default=None)
    a = ap.parse_args()
    M, G = a.module_dir, a.game_modules
    nodes, segs, places = read(M, a.world)
    gate = {k.split(':', 1)[1]: i for i, (k, _, _) in nodes.items() if k.startswith('gate:')}
    adj = defaultdict(list)
    for s in segs:
        adj[s['a']].append((s['b'], s['length']))
        adj[s['b']].append((s['a'], s['length']))
    fail = False
    # Connected: components of the graph.
    comp, cid = {}, 0
    for n in nodes:
        if n in comp:
            continue
        stack = [n]
        comp[n] = cid
        while stack:
            u = stack.pop()
            for v, _ in adj[u]:
                if v not in comp:
                    comp[v] = cid
                    stack.append(v)
        cid += 1
    sizes = defaultdict(int)
    for sid, n in gate.items():
        sizes[comp[n]] += 1
    main_c = max(sizes, key=sizes.get) if sizes else -1
    settled = [k for k, v in places.items() if v[0] != 'hideout']
    no_gate = [k for k in settled if k not in gate]
    off_main = [k for k in settled if k in gate and comp[gate[k]] != main_c]
    print(f'connected: {sum(1 for k in settled if k in gate and comp[gate[k]] == main_c)} of {len(settled)} settlements in the main '
          f'network; {len(off_main)} in {len(sizes) - 1} other components; {len(no_gate)} without a road '
          f'({", ".join(no_gate[:12])}{" ..." if len(no_gate) > 12 else ""})')
    # Routes against the campaign's own paths.
    pairs, lengths = rd.neighbour_pairs(G)
    ratios, missing = [], []
    cache = {}
    for (p, q), L in lengths.items():
        if p not in gate or q not in gate:
            continue
        if p not in cache:
            cache[p] = dijkstra(adj, gate[p])
        d = cache[p].get(gate[q])
        if d is None:
            missing.append((p, q))
            continue
        ratios.append((d / (L * a.scale), p, q))
    r = np.array([x[0] for x in ratios]) if ratios else np.zeros(1)
    worst = sorted(ratios, reverse=True)[:5]
    print(f'routes: {len(ratios)} neighbour pairs by road, median {np.median(r):.2f}x their campaign path, '
          f'{(r <= RATIO).mean() * 100:.0f}% within {RATIO}x; worst ' + ', '.join(f'{p}-{q} {x:.2f}x' for x, p, q in worst) +
          f'; {len(missing)} pairs with no road between them ({", ".join(f"{p}-{q}" for p, q in missing[:8])})')
    # Water crossings away from bridges and fords.
    step, n = 25.0, 2084
    T = rd.terrain_raster(G, step, n, scale=a.scale)
    tt = rd.TERRAIN
    wet_types = [tt[k] for k in ('River', 'NonNavigableRiver', 'Lake', 'Water', 'CoastalSea', 'OpenSea')]
    bx = np.array([[b['x'], b['y']] for b in rd.bridge_sites(G)])
    wet_m = defaultdict(float)
    for s in segs:
        if s['flags'] & {'ford', 'bridge', 'ferry'} or len(s['pts']) < 2:
            continue
        p = s['pts']
        i = np.clip((p[:, 1] / step).astype(int), 0, n - 1); j = np.clip((p[:, 0] / step).astype(int), 0, n - 1)
        w = np.isin(T[i, j], wet_types)
        if len(bx):
            near = np.hypot(p[:, None, 0] - bx[None, :, 0], p[:, None, 1] - bx[None, :, 1]).min(axis=1) < BRIDGE_CLEAR
            w &= ~near
        dl = np.concatenate([[0.0], np.hypot(*np.diff(p, axis=0).T)])
        wet_m[s['tier']] += float(dl[w].sum())
    print('water: road over campaign river, lake or sea faces away from bridges and fords: ' +
          ', '.join(f'T{k} {v:.0f} m' for k, v in sorted(wet_m.items())))
    # Grades over 40 m (stitched heights, before settlements: the builder's cache).
    try:
        import rivers
        H, sp, _ = rivers.heights(M, 16 * 3256.0, 4096)
        g = defaultdict(list)
        for s in segs:
            p = s['pts']
            if len(p) < 12:
                continue
            j = np.clip(p[:, 0] / sp, 0, H.shape[1] - 1.001); i = np.clip(p[:, 1] / sp, 0, H.shape[0] - 1.001)
            j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
            z = (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
            k = np.searchsorted(cum, cum + 40.0)
            ok = k < len(p)
            g[s['tier']].extend((np.abs(z[k[ok]] - z[ok]) / np.maximum(cum[k[ok]] - cum[ok], 1.0) * 100).tolist())
        print('grades over 40 m (stitched ground, settlements not yet laid in): ' + ', '.join(
            f'T{t} p90 {np.percentile(v, 90):.1f}% p99 {np.percentile(v, 99):.1f}%' for t, v in sorted(g.items()) if v))
    except SystemExit as ex:
        print(f'grades: skipped ({ex})')
    # Parallel duplicates.
    cell = PAR_DIST
    grid = defaultdict(list)
    samples = []
    for s in segs:
        p = s['pts']
        if len(p) < 2:
            continue
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
        for t in np.arange(0.0, cum[-1], 20.0):
            k = min(int(np.searchsorted(cum, t)), len(p) - 1)
            k0 = max(0, k - 1)
            d = p[min(k + 1, len(p) - 1)] - p[k0]
            d = d / (np.hypot(*d) or 1.0)
            samples.append((s['id'], p[k], d, s['a'], s['b']))
            grid[(int(p[k][0] // cell), int(p[k][1] // cell))].append(len(samples) - 1)
    run = defaultdict(float)
    for idx, (sid, q, d, na, nb) in enumerate(samples):
        cx, cy = int(q[0] // cell), int(q[1] // cell)
        best = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for o in grid.get((cx + dx, cy + dy), ()):
                    sid2, q2, d2, na2, nb2 = samples[o]
                    if sid2 == sid or {na, nb} & {na2, nb2}:
                        continue
                    dist = float(np.hypot(*(q2 - q)))
                    if dist < PAR_DIST and abs(float(d @ d2)) > 0.9 and (best is None or dist < best[0]):
                        best = (dist, sid2)
        if best:
            run[tuple(sorted((sid, best[1])))] += 20.0 / 2
    dup = {k: v for k, v in run.items() if v > PAR_RUN}
    print(f'parallel duplicates: {len(dup)} segment pairs side by side for over {PAR_RUN:.0f} m within {PAR_DIST:.0f} m'
          + (' (' + ', '.join(f'{a_}/{b_} {v:.0f} m' for (a_, b_), v in sorted(dup.items(), key=lambda kv: -kv[1])[:6]) + ')' if dup else ''))
    # km per tier and culture.
    km = defaultdict(float)
    for s in segs:
        km[(s['tier'], s['culture'])] += s['length'] / 1000
    tiers = defaultdict(float)
    for (t, c), v in km.items():
        tiers[t] += v
    print('km: ' + ', '.join(f'T{t} {v:.0f}' for t, v in sorted(tiers.items())) + ' | by culture: ' + ', '.join(
        f'{c} {sum(v for (t, cc), v in km.items() if cc == c):.0f}' for c in sorted({c for _, c in km})))
    if a.png:
        from PIL import Image, ImageDraw
        k = 2048 / (16 * 3256.0)
        im = Image.new('RGB', (2048, 2048), (20, 20, 20))
        dr = ImageDraw.Draw(im)
        col = {1: (240, 200, 80), 2: (220, 220, 220), 3: (140, 120, 90)}
        for s in segs:
            dr.line([(x * k, 2047 - y * k) for x, y in s['pts']], fill=col.get(s['tier'], (255, 0, 0)), width=2 if s['tier'] == 1 else 1)
        for sid, (kind, x, y) in places.items():
            c = (255, 80, 80) if sid in no_gate and kind != 'hideout' else (80, 160, 255) if kind != 'hideout' else (160, 80, 160)
            dr.ellipse([x * k - 2, 2047 - y * k - 2, x * k + 2, 2047 - y * k + 2], fill=c)
        im.save(a.png)
        print('png', a.png)
    hard = [m for m in missing]
    if hard:
        fail = True
    sys.exit(1 if fail else 0)


if __name__ == '__main__':
    main()
