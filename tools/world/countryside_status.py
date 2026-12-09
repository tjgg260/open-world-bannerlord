"""What a built world's countryside really has, measured from its deployed tables (tools/design/COUNTRYSIDE_STATUS.md).

  python -I countryside_status.py <module dir> <scene> <modules dir> <out dir> [build log]

Reads only: native_road_graph / _nodes, native_settlements, native_worksites, native_signposts, custom_assets, wilderness_sites,
water_planes, river_flood, scene.xscene (bridge pieces), and the campaign map (rivers, terrain types, tree cover, bridge sites).
Writes status.txt and status_map.png to <out dir>. No terrain.bin, so it runs beside a game; run it at low priority all the same.
"""
import heapq
import json
import math
import os
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'navmesh')]
import numpy as np  # noqa: E402
from PIL import Image, ImageDraw, ImageFilter  # noqa: E402
import river_data  # noqa: E402
import road_data as rd  # noqa: E402

SP, N = 3256.0 / 256, 4096           # the builder's height grid (build_native_scene: node 3256 m, 257 verts, 16 nodes)
BESIDE_M = 150.0                     # "beside the road"
BRIDGE_M, FORD_M = 60.0, 80.0        # the ford rule's own distances (countryside.plan)
FORD_PROBES = (24.0, 32.0, 40.0, 48.0)
RIDE_MS = 12.0                       # a horse at a canter, for minutes (the perf lane's ride pace)
NOT_A_STOP = ('cwe_fence', 'cwe_milestone')
MILLS = ('cwe_watermill', 'cwe_windmill', 'cwe_animal_mill')
SCENERY_KINDS = ('ruin', 'shieling', 'hermitage')      # wilderness rows countryside.SCENERY builds without a runtime asset


def tsv(path):
    with open(path, encoding='utf-8') as fh:
        for line in fh:
            line = line.rstrip('\r\n')
            if line and not line.startswith('#'):
                yield line.split('\t')


def load_roads(M, scene):
    segs = []
    for r in tsv(os.path.join(M, f'native_road_graph_{scene}.tsv')):
        pts = np.array([[float(v) for v in p.split(',')] for p in r[7].split()], np.float64)
        segs.append(dict(id=int(r[0]), tier=r[1], culture=r[2], style=r[3], flags=[f for f in r[4].split(',') if f], a=int(r[5]), b=int(r[6]), pts=pts,
                         km=float(np.hypot(*np.diff(pts, axis=0).T).sum()) / 1000))
    nodes = {int(r[0]): (r[1], float(r[2]), float(r[3])) for r in tsv(os.path.join(M, f'native_road_nodes_{scene}.tsv'))}
    return segs, nodes


def resample(pts, step):
    d = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
    if d[-1] <= 0:
        return pts[:1], d[:1]
    s = np.arange(0.0, d[-1] + step * 0.5, step)
    return np.stack([np.interp(s, d, pts[:, 0]), np.interp(s, d, pts[:, 1])], 1), s


def water_raster(M, scene):
    """True where a stream's water plane lies (centre x, y, z, full size x, y), with the plane's level."""
    W = np.full((N, N), np.nan, np.float32)
    count = 0
    for r in tsv(os.path.join(M, f'water_planes_{scene}.tsv')):
        x, y, z, sx, sy = (float(v) for v in r[:5])
        j0, j1 = int((x - sx / 2) / SP), int(math.ceil((x + sx / 2) / SP))
        i0, i1 = int((y - sy / 2) / SP), int(math.ceil((y + sy / 2) / SP))
        W[max(i0, 0):max(i1, 0), max(j0, 0):max(j1, 0)] = z
        count += 1
    return W, count


def at(R, x, y):
    i, j = np.clip((np.asarray(y) / SP).astype(int), 0, N - 1), np.clip((np.asarray(x) / SP).astype(int), 0, N - 1)
    return R[i, j]


def bridges_in_scene(M, scene):
    """(name, x, y) of every entity with a bridge in its name, with its parents' positions added (the groups sit at the origin)."""
    root = ET.parse(os.path.join(M, 'SceneObj', scene, 'scene.xscene')).getroot()
    out = []

    def walk(e, ox, oy):
        t = e.find('transform')
        x, y = ox, oy
        if t is not None and t.get('position'):
            p = [float(v) for v in t.get('position').split(',')]
            x, y = ox + p[0], oy + p[1]
        name = e.get('prefab') or e.get('name') or ''
        if 'bridge' in name and name != 'cwe_bridges':
            out.append((name, x, y))
        for k in e.findall('children/game_entity'):
            walk(k, x, y)
    for e in root.iter('entities'):
        for g in e.findall('game_entity'):
            walk(g, 0.0, 0.0)
    return out


def cluster(points, radius):
    out = []
    for p in points:
        for c in out:
            if math.hypot(c[0] - p[0], c[1] - p[1]) < radius:
                break
        else:
            out.append(p)
    return out


class Near:
    """Distance to the nearest feature on a coarse hash (features within `reach` only)."""

    def __init__(self, xy, reach):
        self.reach, self.g = reach, defaultdict(list)
        for x, y in xy:
            self.g[(int(x // reach), int(y // reach))].append((x, y))

    def hits(self, x, y):
        cx, cy = int(x // self.reach), int(y // self.reach)
        r2 = self.reach ** 2
        for i in (cx - 1, cx, cx + 1):
            for j in (cy - 1, cy, cy + 1):
                for fx, fy in self.g.get((i, j), ()):
                    if (fx - x) ** 2 + (fy - y) ** 2 <= r2:
                        return True
        return False


def line_hits(segs, lines):
    """Where road polylines cross river lines: (x, y, seg, line index). A 4 m road sample within half a river step of a line sample."""
    pts, ids = [], []
    for li, ln in enumerate(lines):
        p, _ = resample(np.asarray(ln['pts'], np.float64), 6.0)
        pts.append(p)
        ids.append(np.full(len(p), li))
    pts, ids = np.concatenate(pts), np.concatenate(ids)
    g = defaultdict(list)
    for k, (x, y) in enumerate(pts):
        g[(int(x // 16), int(y // 16))].append(k)
    out = []
    for s in segs:
        p, d = resample(s['pts'], 4.0)
        last = -1e9
        for (x, y), dd in zip(p, d):
            if dd - last < 60.0:
                continue
            best = None
            cx, cy = int(x // 16), int(y // 16)
            for i in (cx - 1, cx, cx + 1):
                for j in (cy - 1, cy, cy + 1):
                    for k in g.get((i, j), ()):
                        q = (pts[k, 0] - x) ** 2 + (pts[k, 1] - y) ** 2
                        if q < 36.0 and (best is None or q < best[0]):
                            best = (q, k)
            if best:
                out.append(dict(x=float(x), y=float(y), seg=s, line=int(ids[best[1]])))
                last = dd
    return out


def table_fords(M, scene, segs):
    """The fords the deployed tables name: the countryside's (river_flood's cs_ford_N column: the ones that cross a body of water) and
    the road segments the campaign's non-navigable river faces flag 'ford'. The build printed 20 countryside fords in all."""
    cs = {}
    for r in tsv(os.path.join(M, f'river_flood_{scene}.tsv')):
        if len(r) > 7 and r[7]:
            for item in r[7].split(';'):
                fid, rest = item.split('@')
                x, y = rest.split(',')[:2]
                if fid.startswith('cs_ford'):
                    cs[fid] = (float(x), float(y))
    flagged = []
    for s in segs:
        if 'ford' in s['flags']:
            p = s['pts'][len(s['pts']) // 2]
            flagged.append((float(p[0]), float(p[1])))
    return cs, flagged


def label(a):
    """Connected patches (4-neighbour) of a small boolean grid: their cell counts, largest first."""
    a = a.copy()
    h, w = a.shape
    sizes = []
    for i0, j0 in zip(*np.nonzero(a)):
        if not a[i0, j0]:
            continue
        a[i0, j0] = False
        stack, n = [(int(i0), int(j0))], 0
        while stack:
            i, j = stack.pop()
            n += 1
            for u, v in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                if 0 <= u < h and 0 <= v < w and a[u, v]:
                    a[u, v] = False
                    stack.append((u, v))
        sizes.append(n)
    return sorted(sizes, reverse=True)


def dijkstra_paths(segs, nodes, sources):
    adj = defaultdict(list)
    for i, s in enumerate(segs):
        adj[s['a']].append((s['b'], i, False))
        adj[s['b']].append((s['a'], i, True))
    paths = {}
    for src in sources:
        dist, prev = {src: 0.0}, {}
        q = [(0.0, src)]
        while q:
            d, u = heapq.heappop(q)
            if d > dist.get(u, 1e18) or d > 40.0:
                continue
            for v, i, rev in adj[u]:
                nd = d + segs[i]['km']
                if nd < dist.get(v, 1e18):
                    dist[v] = nd
                    prev[v] = (u, i, rev)
                    heapq.heappush(q, (nd, v))
        paths[src] = (dist, prev)
    return paths


def main():
    M, scene, modules, out = sys.argv[1:5]
    build_log = sys.argv[5] if len(sys.argv) > 5 else None
    os.makedirs(out, exist_ok=True)
    lines_out = []

    def say(s=''):
        print(s)
        lines_out.append(s)

    segs, nodes = load_roads(M, scene)
    towns = {r[0]: dict(id=r[0], kind=r[1], x=float(r[2]), y=float(r[3])) for r in tsv(os.path.join(M, f'native_settlements_{scene}.tsv'))}
    custom = [(r[0], float(r[1]), float(r[2])) for r in tsv(os.path.join(M, f'custom_assets_{scene}.tsv')) if r[0] != 'kind' and r[0] != 'name']
    works = [(r[0], float(r[1]), float(r[2]), r[5]) for r in tsv(os.path.join(M, f'native_worksites_{scene}.tsv'))]
    sites = [dict(kind=r[1], culture=r[2], x=float(r[4]), y=float(r[5]), template=r[10] if len(r) > 10 else '') for r in tsv(os.path.join(M, f'wilderness_sites_{scene}.tsv'))]
    signs = list(tsv(os.path.join(M, f'native_signposts_{scene}.tsv')))

    # Roads
    say('== Roads')
    km, count = Counter(), Counter()
    for s in segs:
        km[s['tier']] += s['km']
        count[s['tier']] += 1
    for t in sorted(km):
        say(f'{t}: {count[t]} segments, {km[t]:.0f} km')
    say(f'all: {len(segs)} segments, {sum(km.values()):.0f} km; styles {dict(Counter(s["style"] for s in segs))}')
    fl = Counter(f for s in segs for f in s['flags'])
    say(f'flags: {dict(fl)}')
    degree = Counter()
    for s in segs:
        degree[s['a']] += 1
        degree[s['b']] += 1
    junctions = [n for n, d in degree.items() if d >= 3]
    gates = [n for n, v in nodes.items() if v[0].startswith('gate:')]
    say(f'nodes {len(nodes)}: {len(gates)} gates, {len(junctions)} junctions of 3+ roads')
    say(f'runtime signposts possible (Signposts.cs: 3+ junctions and gates): {len(set(junctions) | set(gates))}; built-in table rows {len(signs)}; cwe_signpost assets {sum(1 for c in custom if c[0] == "cwe_signpost")}')
    say(f'milestones: {sum(1 for c in custom if c[0].startswith("cwe_milestone"))}')

    # Rivers
    say('')
    say('== Rivers')
    mask = river_data.river_mask(modules, SP, N, 50.0, (0.0, 0.0), True)
    lines, _ = river_data.network(modules, SP, N, scale=50.0, origin=(0.0, 0.0), naval=True, log=say)
    land_river = (mask > 0) & (mask != river_data.SEA)
    say(f'campaign map river mask: {land_river.sum() * SP * SP / 1e6:.1f} km2 of river')
    W, nplanes = water_raster(M, scene)
    wet_mask = W == W
    say(f'water planes {nplanes}, covering {wet_mask.sum() * SP * SP / 1e6:.1f} km2')
    total = wet = 0.0
    wet_by_line = []
    for ln in lines:
        p, d = resample(np.asarray(ln['pts'], np.float64), 12.0)
        w = at(W, p[:, 0], p[:, 1])
        ok = w == w
        total += d[-1]
        wet += d[-1] * ok.mean() if len(p) else 0.0
        wet_by_line.append((p, ok))
    say(f'river lines {len(lines)}: {total / 1000:.0f} km, with a water plane on the centre line {wet / 1000:.0f} km ({100 * wet / max(total, 1):.0f} %)')
    # (the sea plane covers the mouths, and this table has no heights: leave out what lies within about 500 m of the map's sea)
    sea = np.asarray(Image.fromarray(((mask == river_data.SEA) * 255).astype(np.uint8)).resize((N // 40, N // 40), Image.BOX).point(lambda v: 255 if v > 0 else 0).filter(ImageFilter.MaxFilter(3))) > 0
    inl_total = inl_wet = 0.0
    for p, ok in wet_by_line:
        near_sea = sea[np.clip((p[:, 1] / SP / 40).astype(int), 0, sea.shape[0] - 1), np.clip((p[:, 0] / SP / 40).astype(int), 0, sea.shape[1] - 1)]
        inl_total += 12.0 * (~near_sea).sum()
        inl_wet += 12.0 * (ok & ~near_sea).sum()
    say(f'  inland (over 500 m from the sea): {inl_total / 1000:.0f} km, {inl_wet / 1000:.0f} km with water ({100 * inl_wet / max(inl_total, 1):.0f} %)')
    say(f'  line kinds: {dict(Counter(ln.get("kind", "?") for ln in lines))}')
    say(f'river mask covered by a water plane: {100 * (land_river & wet_mask).sum() / max(land_river.sum(), 1):.0f} %')
    flood = list(tsv(os.path.join(M, f'river_flood_{scene}.tsv')))
    say(f'river reaches in the flood table {sum(1 for r in flood if r[1] == "river")}, settlement bodies {sum(1 for r in flood if r[1] == "settlement")}')

    # Campaign crossings
    T = rd.terrain_raster(modules, SP, N, scale=50.0, origin=(0.0, 0.0), naval=True)
    for name in ('Bridge', 'UnderBridge', 'Fording', 'NonNavigableRiver', 'River', 'Lake', 'Forest', 'Swamp'):
        code = rd.TERRAIN.get(name)
        if code is None:
            continue
        a = T == code
        say(f'campaign terrain {name}: {a.sum() * SP * SP / 1e6:.1f} km2')
    sites_b = rd.bridge_sites(modules, scale=50.0, naval=True)
    say(f'campaign map bridge sites: {len(sites_b)}')

    # Bridges and crossings
    say('')
    say('== Crossings')
    br = bridges_in_scene(M, scene)
    br_names = Counter(b[0] for b in br)
    decks = cluster([(b[1], b[2]) for b in br], 80.0)
    say(f'bridge pieces in the scene: {dict(br_names)}; {len(decks)} places (pieces within 80 m as one)')
    sb = sum(1 for s in sites_b if any(math.hypot(s['x'] - a, s['y'] - b) < 300.0 for a, b in decks))
    say(f'campaign bridge sites with a bridge within 300 m: {sb} of {len(sites_b)}')
    cs_fords, flagged = table_fords(M, scene, segs)
    printed = []
    if build_log:
        for line in open(build_log, encoding='utf-8', errors='replace'):
            if line.startswith('countryside fords (world):'):
                printed = [(float(a), float(b)) for a, b in re.findall(r'\((\d+),(\d+)\)', line)]
    made = cluster(list(cs_fords.values()) + printed, 30.0)
    fords = [(x, y, 'cs') for x, y in made] + [(x, y, 'flag') for x, y in flagged]
    say(f'fords: {len(made)} countryside fords located (from river_flood {len(cs_fords)} and the build log\'s first 12; the build printed 20 made), {len(flagged)} road segments flagged ford by the campaign faces (a tag: nothing is built for it)')
    # Road centre lines crossing river centre lines. The builder's test needs the river plan (heights); it printed 32 crossings, 25 bridged.
    cross = line_hits(segs, lines)
    say(f'road crossings of river centre lines: {len(cross)} (the build printed 32 on its planned channels, 25 bridged)')
    import bridges as bridges_mod
    wide = bridges_mod.find([dict(pts=s_['pts'], tier=int(s_['tier'][1:]), culture=s_['culture']) for s_ in segs], np.pad(land_river, ((0, 1), (0, 1))), SP, sites_b)
    wide = cluster([(float((c['a'][0] + c['b'][0]) / 2), float((c['a'][1] + c['b'][1]) / 2)) for c in wide], 120.0)
    say(f'places a road enters the map\'s river mask (the mask is the broad band, so an upper bound): {len(wide)}, with a bridge within 120 m: {sum(1 for w_ in wide if any(math.hypot(w_[0] - a, w_[1] - b) < 120.0 for a, b in decks))}')
    kinds = Counter()
    by_tier = defaultdict(Counter)
    for c in cross:
        x, y = c['x'], c['y']
        if any(math.hypot(x - a, y - b) < BRIDGE_M for a, b in decks):
            k = 'bridge'
        elif any(math.hypot(x - f[0], y - f[1]) < FORD_M + 40.0 for f in fords):
            k = 'ford'
        else:
            r = int(40 / SP) + 1
            i, j = int(y / SP), int(x / SP)
            k = 'neither, water there' if (W[max(i - r, 0):i + r, max(j - r, 0):j + r] == W[max(i - r, 0):i + r, max(j - r, 0):j + r]).any() else 'neither, dry bed'
        c['kind'] = k
        kinds[k] += 1
        by_tier[c['seg']['tier']][k] += 1
    say(f'  by what is there: {dict(kinds)}')
    say('  neither: ' + ', '.join(f'({c["x"]:.0f},{c["y"]:.0f}) {c["seg"]["tier"]} {"wet" if "water" in c["kind"] else "dry"}' for c in cross if c['kind'].startswith('neither')))
    for t in sorted(by_tier):
        say(f'  {t}: {dict(by_tier[t])}')
    wetroad = 0.0
    for s in segs:
        p, _ = resample(s['pts'], 8.0)
        w = at(W, p[:, 0], p[:, 1])
        wetroad += 8.0 * (w == w).sum()
    say(f'road length with a water plane on its centre line: {wetroad / 1000:.1f} km (no heights here: a causeway or deck may stand above it)')
    say(f'bridge places on the road network: {sum(1 for a, b in decks if any(np.hypot(*(s_["pts"] - (a, b)).T).min() < 40.0 for s_ in segs))} of {len(decks)}')

    # Mills, mines, work
    say('')
    say('== Mills, quarries, mines, work camps')
    say(f'custom assets {len(custom)}, by kind: ' + ', '.join(f'{k} {v}' for k, v in Counter(c[0] for c in custom).most_common()))
    say(f'wilderness sites {len(sites)}: {dict(Counter(s["kind"] for s in sites))}')
    say(f'templates of working_site rows: {dict(Counter(s["template"] for s in sites if s["kind"] == "working_site"))}')
    say(f'templates of mill rows: {dict(Counter(s["template"] for s in sites if s["kind"] == "mill"))}')
    mills = [c for c in custom if c[0].startswith(MILLS)]
    say(f'mills as runtime assets: {len(mills)} of {sum(1 for s in sites if s["kind"] == "mill")} mill sites')
    natmill = sum(1 for b in re.findall(r'(?:prefab|name)="([^"]*mill[^"]*)"', open(os.path.join(M, 'SceneObj', scene, 'scene.xscene'), encoding='utf-8', errors='replace').read()))
    say(f'entities named *mill* in scene.xscene: {natmill}')
    say(f'work sites (WorkSites.cs: people work there): {len(works)}: {dict(Counter(w[0] for w in works))}')
    say(f'quarry rows in the work sites table: {sum(1 for w in works if w[0] == "quarry")}')
    # How far from a road: can a rider see them?
    road_grid = defaultdict(list)
    for s_ in segs:
        rp, _ = resample(s_['pts'], 25.0)
        for x, y in rp:
            road_grid[(int(x // 200), int(y // 200))].append((x, y))

    def to_road(x, y):
        best = 1e9
        cx, cy = int(x // 200), int(y // 200)
        for r in range(0, 8):
            for i in range(cx - r, cx + r + 1):
                for j in range(cy - r, cy + r + 1):
                    if max(abs(i - cx), abs(j - cy)) != r:
                        continue
                    for a, b in road_grid.get((i, j), ()):
                        best = min(best, math.hypot(a - x, b - y))
            if best < r * 200.0:
                break
        return best
    dw = np.array([to_road(w[1], w[2]) for w in works])
    say(f'work sites to the nearest graph road: median {np.median(dw):.0f} m, within 150 m {100 * (dw <= 150).mean():.0f} %, within 300 m {100 * (dw <= 300).mean():.0f} % (their footpaths are not in the graph)')
    dm = np.array([to_road(c[1], c[2]) for c in mills])
    say(f'mills to the nearest road: ' + ', '.join(f'{v:.0f}' for v in sorted(dm)) + ' m')
    r_ = int(60 / SP) + 1
    wetm = sum(1 for c in mills if c[0].startswith('cwe_watermill') and (W[max(int(c[2] / SP) - r_, 0):int(c[2] / SP) + r_, max(int(c[1] / SP) - r_, 0):int(c[1] / SP) + r_] == W[max(int(c[2] / SP) - r_, 0):int(c[2] / SP) + r_, max(int(c[1] / SP) - r_, 0):int(c[1] / SP) + r_]).any())
    say(f'watermills with water within 60 m: {wetm} of {sum(1 for c in mills if c[0].startswith("cwe_watermill"))}')
    vill = [t for t in towns.values() if 'village' in t['kind']]
    say(f'villages in the settlement table: {len(vill)}; settlement kinds {dict(Counter(t["kind"] for t in towns.values()))}')

    # Forest
    say('')
    say('== Forest')
    forest = T == rd.TERRAIN['Forest']
    say(f'campaign Forest terrain: {forest.sum() * SP * SP / 1e6:.0f} km2 of {(T > 0).sum() * SP * SP / 1e6:.0f} km2 with a face')
    cover = None
    try:
        import native_ground as ng
        rm = ng.RegionMaps.load(M, modules, True, scale=50.0)
        step = 60.0
        k = int(52096 / step)
        X, Y = np.meshgrid((np.arange(k) + 0.5) * step, (np.arange(k) + 0.5) * step)
        tc = rm.tree_cov(X, Y)
        cover = tc['conifer'] + tc['broadleaf'] + tc['acacia']
        for th in (0.5, 0.25):
            a = cover > th
            sizes = [v * step * step / 1e6 for v in label(a)]
            say(f'map tree cover > {th}: {a.sum() * step * step / 1e6:.0f} km2 in {len(sizes)} patches; largest ' + ', '.join(f'{v:.1f}' for v in sizes[:6]) + f' km2; over 1 km2: {sum(1 for v in sizes if v > 1)}')
        say('tree cover by kind (km2 > 0.5): ' + ', '.join(f'{name} {(v > 0.5).sum() * step * step / 1e6:.0f}' for name, v in tc.items()))
    except Exception as e:  # noqa: BLE001
        say(f'tree cover unavailable: {e}')
    for t_ in sorted(km):
        tot = inside = 0
        for s_ in segs:
            if s_['tier'] == t_:
                p, _ = resample(s_['pts'], 25.0)
                inside += int(forest[np.clip((p[:, 1] / SP).astype(int), 0, N - 1), np.clip((p[:, 0] / SP).astype(int), 0, N - 1)].sum())
                tot += len(p)
        say(f'  {t_} road in map Forest: {inside * 25 / 1000:.0f} km ({100 * inside / max(tot, 1):.0f} %)')
    table = {}
    for line in open(os.path.join(M, f'native_flora_stream_{scene}.txt'), encoding='utf-8'):
        if '=' in line:
            key, val = line.strip().split('=', 1)
            table[key] = val
    gx, gy = (int(v) for v in table['tree_grid'].split(','))
    cell = float(table['tree_node'])
    near = np.array([float(v) for v in table['tree_km2'].split(',')], np.float64).reshape(gy, gx)
    # (per 256 m cell) the campaign's forest and tree cover on the same cells
    Fc = np.zeros((gy, gx), np.float64)
    for i in range(gy):
        for j in range(gx):
            ii, jj = int((i + 0.5) * cell / SP), int((j + 0.5) * cell / SP)
            Fc[i, j] = forest[min(ii, N - 1), min(jj, N - 1)]
    area = cell * cell / 1e6
    say(f'near-tree table (trees a km2 at native density): map total {near.sum() * area / 1e6:.2f} M; mean in map Forest {near[Fc > 0].mean():.0f}, outside it {near[(Fc == 0) & (near > 0)].mean():.0f} (cells with any)')
    fc = near[Fc > 0]
    say(f'  map Forest cells with no near trees: {100 * (fc == 0).mean():.0f} %; under 2,000 a km2: {100 * (fc < 2000).mean():.0f} %; percentiles 10/50/90: {np.percentile(fc, 10):.0f}/{np.percentile(fc, 50):.0f}/{np.percentile(fc, 90):.0f}')
    if cover is not None:
        pick = np.zeros((gy, gx), np.float64)
        for i in range(gy):
            for j in range(gx):
                pick[i, j] = cover[min(int((i + 0.5) * cell / step), cover.shape[0] - 1), min(int((j + 0.5) * cell / step), cover.shape[1] - 1)]
        c = pick > 0.5
        say(f'  cells with map cover > 0.5: mean {near[c].mean():.0f} a km2; no near trees {100 * (near[c] == 0).mean():.0f} %; under 2,000: {100 * (near[c] < 2000).mean():.0f} %')
        say(f'  trees outside any cover (cover < 0.1, cells with trees): {100 * ((near > 2000) & (pick < 0.1)).sum() / max((near > 2000).sum(), 1):.0f} % of cells over 2,000 a km2')

    # Stretches
    say('')
    say('== Rides')
    features = defaultdict(list)
    for t in towns.values():
        features['settlement'].append((t['x'], t['y']))
    for c in custom:
        if not c[0].startswith(NOT_A_STOP):
            features['roadside asset'].append((c[1], c[2]))
    for s in sites:
        if s['kind'] in SCENERY_KINDS:
            features['ruin, shieling, hermitage'].append((s['x'], s['y']))
    for w in works:
        features['work site'].append((w[1], w[2]))
    features['bridge'] = list(decks)
    features['ford'] = [(f[0], f[1]) for f in fords]
    say('counted as something beside the road, within %d m: ' % BESIDE_M + ', '.join(f'{k} {len(v)}' for k, v in features.items()) + ' (fences, milestones, farm props, forest-floor props not counted)')
    near_f = Near([p for k, v in features.items() if k != 'settlement' for p in v], BESIDE_M)
    near_town = Near(features['settlement'], 400.0)      # (a settlement's edge, not its centre)
    profile = {}
    empty_km = Counter()
    longest_seg = []
    for i, s in enumerate(segs):
        p, d = resample(s['pts'], 25.0)
        hit = np.array([near_f.hits(x, y) or near_town.hits(x, y) for x, y in p])
        profile[i] = (d, hit, p)
        empty_km[s['tier']] += 25.0 * (~hit).sum() / 1000
        run = best = 0
        start = bs = 0
        for k, h in enumerate(hit):
            if h:
                run = 0
                start = k + 1
            else:
                run += 1
                if run > best:
                    best, bs = run, start
        longest_seg.append((best * 25.0 / 1000, s['tier'], s['id'], p[bs]))
    say('share of road length with nothing beside it: ' + ', '.join(f'{t} {100 * empty_km[t] / km[t]:.0f} %' for t in sorted(km)))
    longest_seg.sort(key=lambda v: -v[0])
    say('longest empty run within one segment: ' + '; '.join(f'{a:.1f} km {t} seg {sid} from ({p[0]:.0f},{p[1]:.0f})' for a, t, sid, p in longest_seg[:6]))

    # Town and castle pairs: the shortest road between neighbours, walked
    tnode = {}
    for n, v in nodes.items():
        if v[0].startswith('gate:'):
            sid = v[0][5:]
            t = towns.get(sid)
            if t is not None and t['kind'] in ('town', 'castle') and sid not in tnode:
                tnode[sid] = n
    paths = dijkstra_paths(segs, nodes, list(tnode.values()))
    rides = []
    for a, na in tnode.items():
        dist, prev = paths[na]
        others = sorted(((dist[nb], b, nb) for b, nb in tnode.items() if b != a and nb in dist), key=lambda v: v[0])[:3]
        if a.startswith('town'):
            others += sorted(((dist[nb], b, nb) for b, nb in tnode.items() if b != a and b.startswith('town') and nb in dist), key=lambda v: v[0])[:3]
        others = list({v[1]: v for v in others}.values())
        for dkm, b, nb in others:
            if a > b:
                continue
            seq = []
            u = nb
            while u != na:
                pu, i, rev = prev[u]
                seq.append((i, rev))
                u = pu
            seq.reverse()
            run = best = 0.0
            stops = 0
            was = True
            km_tier = Counter()
            for i, rev in seq:
                d, hit, _ = profile[i]
                km_tier[segs[i]['tier']] += segs[i]['km']
                for h in (hit[::-1] if not rev else hit):
                    if h:
                        run = 0.0
                        if not was:
                            stops += 1
                    else:
                        run += 25.0
                        best = max(best, run)
                    was = bool(h)
            rides.append(dict(a=a, b=b, km=dkm, gap=best / 1000, stops=stops, towns=a.startswith('town') and b.startswith('town'), tiers=km_tier))
    gaps = np.array([r['gap'] for r in rides])
    say(f'{len(rides)} neighbour rides between towns and castles (each one\'s 3 nearest by road): length median {np.median([r["km"] for r in rides]):.1f} km; longest empty stretch median {np.median(gaps):.1f}, p90 {np.percentile(gaps, 90):.1f}, max {gaps.max():.1f} km (at {RIDE_MS:.0f} m/s: {np.median(gaps) * 1000 / RIDE_MS / 60:.1f}, {np.percentile(gaps, 90) * 1000 / RIDE_MS / 60:.1f}, {gaps.max() * 1000 / RIDE_MS / 60:.1f} min)')
    tt = [r for r in rides if r['towns']]
    tg = np.array([r['gap'] for r in tt])
    say(f'{len(tt)} town to town rides: length median {np.median([r["km"] for r in tt]):.1f} km ({np.median([r["km"] for r in tt]) * 1000 / RIDE_MS / 60:.0f} min), longest empty stretch median {np.median(tg):.1f}, p90 {np.percentile(tg, 90):.1f}, max {tg.max():.1f} km')
    say(f'stops a ride: median {np.median([r["stops"] for r in rides]):.0f}; km between stops median {np.median([r["km"] / max(r["stops"], 1) for r in rides]):.1f}')
    for r in sorted(rides, key=lambda v: -v['gap'])[:8]:
        say(f'  {r["a"]} - {r["b"]}: {r["km"]:.1f} km, empty {r["gap"]:.1f} km, {r["stops"]} stops')

    # Map
    px = 2048
    k = px / (N * SP)
    img = Image.new('RGB', (px, px), (235, 232, 222))
    base = np.full((N, N, 3), 235, np.uint8)
    base[T == rd.TERRAIN['Forest']] = (168, 205, 158)
    base[(T == rd.TERRAIN.get('Mountain'))] = (205, 198, 188)
    base[(T == 0) | (T == rd.TERRAIN['Water'])] = (205, 222, 236)
    img = Image.fromarray(base).resize((px, px), Image.BILINEAR)
    # (the raster's first row is y = 0; the picture is flipped at the end so north is up)
    dr = ImageDraw.Draw(img)

    def P(x, y):
        return (x * k, y * k)
    for p, ok in wet_by_line:
        if len(p) < 2:
            continue
        for a, b, o in zip(p[:-1], p[1:], ok[:-1]):
            dr.line([P(*a), P(*b)], fill=(40, 90, 210) if o else (225, 120, 40), width=3 if o else 2)
    style = dict(T1=((70, 30, 10), 3), T2=((130, 80, 40), 2), T3=((165, 130, 100), 1))
    for s in sorted(segs, key=lambda v: v['tier'], reverse=True):
        col, w = style.get(s['tier'], ((0, 0, 0), 1))
        dr.line([P(*q) for q in s['pts'][::4]] + [P(*s['pts'][-1])], fill=col, width=w)

    def dots(pts, col, r):
        for x, y in pts:
            a, b = P(x, y)
            dr.ellipse([a - r, b - r, a + r, b + r], fill=col, outline=(0, 0, 0))
    for r in longest_seg[:0]:
        pass
    # the empty runs, drawn over the roads
    for i, (d, hit, p) in profile.items():
        for a, b, h in zip(p[:-1], p[1:], hit[:-1]):
            if not h:
                dr.line([P(*a), P(*b)], fill=(225, 60, 200), width=1)
    dots([(c[1], c[2]) for c in custom if not c[0].startswith(NOT_A_STOP) and not c[0].startswith(MILLS)], (190, 190, 190), 2)
    dots([(s['x'], s['y']) for s in sites if s['kind'] in SCENERY_KINDS], (150, 150, 150), 2)
    dots([(w[1], w[2]) for w in works], (240, 200, 40), 4)
    dots([(c[1], c[2]) for c in mills], (120, 40, 200), 5)
    dots(decks, (20, 170, 200), 4)
    dots([(f[0], f[1]) for f in fords], (20, 200, 90), 4)
    dots([(c['x'], c['y']) for c in cross if c['kind'].startswith('neither')], (230, 30, 30), 3)
    for t in towns.values():
        if t['kind'] in ('town', 'castle'):
            a, b = P(t['x'], t['y'])
            r = 7 if t['kind'] == 'town' else 4
            dr.rectangle([a - r, b - r, a + r, b + r], fill=(30, 30, 30), outline=(255, 255, 255))
    img = img.transpose(Image.FLIP_TOP_BOTTOM)
    dr = ImageDraw.Draw(img)
    legend = [((168, 205, 158), 'map Forest terrain'), ((40, 90, 210), 'river with water'), ((225, 120, 40), 'river line, no water plane'), ((70, 30, 10), 'road T1'),
              ((130, 80, 40), 'road T2'), ((165, 130, 100), 'road T3'), ((225, 60, 200), 'road with nothing within 150 m'), ((20, 170, 200), 'bridge'), ((20, 200, 90), 'ford'),
              ((230, 30, 30), 'crossing with neither'), ((240, 200, 40), 'work site'), ((120, 40, 200), 'mill'), ((190, 190, 190), 'roadside asset, ruin'), ((30, 30, 30), 'town / castle')]
    dr.rectangle([8, 8, 300, 16 + 22 * len(legend)], fill=(255, 255, 255), outline=(0, 0, 0))
    for i, (col, text) in enumerate(legend):
        dr.rectangle([16, 14 + 22 * i, 34, 30 + 22 * i], fill=col, outline=(0, 0, 0))
        dr.text((42, 15 + 22 * i), text, fill=(0, 0, 0))
    img.save(os.path.join(out, 'status_map.png'))
    with open(os.path.join(out, 'status.txt'), 'w', encoding='utf-8') as fh:
        fh.write('\n'.join(lines_out) + '\n')
    with open(os.path.join(out, 'rides.json'), 'w', encoding='utf-8') as fh:
        json.dump([{k_: v for k_, v in r.items() if k_ != 'tiers'} for r in rides], fh)


if __name__ == '__main__':
    main()
