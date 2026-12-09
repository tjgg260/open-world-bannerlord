"""The world inspector's road rules (R-132 M2; plan 8.1): R1 a road that breaks, R2 things on roads. R3 (a road that does not
read: its paint) is M6's.

Inputs: native_road_graph (edges: id, tier, culture, kind, -, from node, to node, polyline in MAP metres), native_road_nodes
(id, name, x, y, map metres), native_land_paths (the land growth's tracks and paths, scene metres), native_bridges, the water
field, the fine ground, the sea level and the instances. Map metres are taken to scene metres by the window's corner
(native_scene_map). Only the parts inside the window are judged; inside a settlement's disc a road is a street (not judged)."""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
from geometry import Near, is_ours, plan_table, polyline_points, read_bridges, read_polylines  # noqa: E402
from rules import Result, is_copy, owner_of, whole_building  # noqa: E402

NL, TAB = chr(10), chr(9)
R1_END, R1_SLOPE, R1_STEP, R1_SLOPE_RUN = 10.0, 0.25, 5.0, 10.0
SLOPE = {'road_paved': 0.25, 'road': 0.25, 'track': 0.30, 'lane': 0.30, 'path': 0.45, 'footpath': 0.45}   # a footpath may climb
R1_BRIDGE = 15.0                # a water crossing within this of a bridge's span is the bridge's
HALF = {'road_paved': 3.0, 'road': 2.5, 'track': 1.75, 'path': 1.0, 'footpath': 1.0}
import kinds  # noqa: E402
R2_KIND = kinds.rx('r2_kind')


def edges(M, scene):
    """[dict(id, kind, half, pts (n, 2) scene metres, ends ((x, y) of its from and to nodes, or None))]: the road graph's edges and
    the land growth's paths. Each table is the plan's where it wrote one (plan_table). D149 (12-01): rules.main hands R1 and R2 the
    module, so on a plan they judged the build's roads on the plan's ground: vc14's g156 'new' water fail was vc13's own, re-keyed,
    and its 73 % slope the old route over V6_3's raised land."""
    ox, oy = grounds.window_origin(M, scene)
    nodes = {}
    p = plan_table(M, f'native_road_nodes_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            nodes[f[0]] = (float(f[2]) - ox, float(f[3]) - oy)
        except (ValueError, IndexError):
            pass
    out = []
    p = plan_table(M, f'native_road_graph_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        if len(f) < 8:
            continue
        pts = []
        for tok in f[7].split():
            try:
                x, y = tok.split(',')[:2]
                pts.append((float(x) - ox, float(y) - oy))
            except ValueError:
                pass
        if len(pts) >= 2:
            out.append(dict(id='g' + f[0], kind=f[3], half=HALF.get(f[3], 2.5), pts=np.array(pts), ends=(nodes.get(f[5]), nodes.get(f[6])),
                            connector=f[4] == 'land_growth'))     # (a land-growth lane's straight graph link: D067, lg_laid)
    p = plan_table(M, f'native_land_paths_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        line = read_polylines_line(f[4]) if len(f) > 4 else []
        if len(line) >= 2:
            out.append(dict(id=f[0], kind=f[1], half=HALF.get(f[1], 1.5), pts=np.array(line), ends=(None, None)))
    return out


LG_JOIN = 15.0     # m: a land-growth connector's end this near a laid lg_ way is that way's (D067)


def lg_laid(E, join=LG_JOIN):
    """D067 (coordinator-3 11-30, vc14 item 7): {edge id: True} for the land-growth graph connectors (connector=True) with a laid
    lg_ way within join m of either end. Such a connector is the parties' straight link to a lane the land growth laid on its own
    line (native_land_paths); the lane is judged as its own lg_ edge, so the connector is not a way on the ground. A connector with
    no laid way near either end stays judged (no lane there at all). vc13 noown: 58 of 84; R-89's joins from the nearest lane
    point put every end on its lane."""
    laid = [e['pts'] for e in E if str(e['id']).startswith('lg_')]
    out = {}
    if not laid:
        return out
    from geometry import polyline_points
    L = np.concatenate([np.array(polyline_points([tuple(p) for p in q], 2.0)) for q in laid])
    for e in E:
        if not e.get('connector'):
            continue
        for p in (e['pts'][0], e['pts'][-1]):
            if float(np.hypot(L[:, 0] - p[0], L[:, 1] - p[1]).min()) <= join:
                out[e['id']] = True
                break
    return out


def read_polylines_line(s):
    pts = []
    for tok in s.split():
        try:
            x, y = tok.split(',')[:2]
            pts.append((float(x), float(y)))
        except ValueError:
            pass
    return pts


def towns(M, scene):
    out = []
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            out.append((f[0], float(f[2]), float(f[3]), float(f[6])))
        except (ValueError, IndexError):
            pass
    return out


def in_town(x, y, T, pad=0.0):
    return any(math.hypot(x - tx, y - ty) <= tr + pad for _, tx, ty, tr in T)


def window(M, scene):
    import water
    return water.window_size(M, scene)


def samples(e, step=R1_STEP):
    return np.array(polyline_points([tuple(p) for p in e['pts']], step))


def r1(M, scene):
    """A road that breaks, per graph edge and path, inside the window and outside settlements: its ends more than 10 m from its
    nodes (a gap); a stretch over water (the sea where the ground is lower, or the water field) with no bridge within 15 m (a
    fail); a slope over 25 % over 10 m (a finding)."""
    import water_field as wf
    r = Result('R1', 'roads that break: gaps at the nodes, water with no bridge, slopes over 25 %')
    size = window(M, scene)
    G = grounds.fine(M, scene)
    sea = grounds.sea_level(M, scene)
    fp = plan_table(M, f'water_field_{scene}.bin')             # (the plan's field where it wrote one: D149)
    rd = wf.Reader(open(fp, 'rb').read()) if os.path.exists(fp) else None
    T = towns(M, scene)
    br = read_bridges(M, scene)
    bpts = []
    for b in br:
        bpts += polyline_points([b['a'], b['b']], 2.0)
    BN = Near(np.array(bpts).reshape(-1, 2), R1_BRIDGE) if bpts else None
    inside = (lambda x, y: size is None or (0 <= x <= size and 0 <= y <= size))
    for e in edges(M, scene):
        S = samples(e)
        keep = np.array([inside(x, y) and not in_town(x, y, T) for x, y in S])
        if not keep.any():
            continue
        r.cov['eligible'] += 1
        g = G.at(S[:, 0], S[:, 1])
        if np.isnan(g[keep]).all():
            r.cant(e['id'], f'({S[0][0]:.0f},{S[0][1]:.0f})', 'no fine ground under it', key=e['id'])
            continue
        r.cov['judged'] += 1
        obj = f"{e['kind']} {e['id']}"
        for end, node, p in (('from', e['ends'][0], e['pts'][0]), ('to', e['ends'][1], e['pts'][-1])):
            if node is not None and inside(*p) and math.hypot(node[0] - p[0], node[1] - p[1]) > R1_END:
                r.add('finding', obj, f'({p[0]:.0f},{p[1]:.0f})', f'its {end} end {math.hypot(node[0] - p[0], node[1] - p[1]):.0f} m from its node: a gap',
                      key=f"gap:{e['id']}:{end}")
        wet = np.zeros(len(S), bool)
        for i, (x, y) in enumerate(S):
            if not keep[i]:
                continue
            if g[i] == g[i] and g[i] < sea - 0.3:
                wet[i] = True
            elif rd is not None:
                cls, lv = rd.at_scene(float(x), float(y))
                if cls not in (wf.DRY, wf.SEA) and lv is not None and g[i] == g[i] and lv > g[i] + 0.3:
                    wet[i] = True
        if BN is not None:
            for i in np.nonzero(wet)[0]:
                if BN.nearest(*S[i])[0] <= R1_BRIDGE:
                    wet[i] = False
        if wet.any():
            d = np.diff(np.concatenate(([0], wet.astype(np.int8), [0])))
            for a, b in zip(np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]):
                m = (a + b - 1) // 2
                r.add('fail', obj, f'({S[m][0]:.0f},{S[m][1]:.0f})', f'{(b - a) * R1_STEP:.0f} m through water with no bridge', key=f"water:{e['id']}:{int(S[m][0])},{int(S[m][1])}")
        n = max(1, int(R1_SLOPE_RUN / R1_STEP))
        if len(S) > n:
            dz = np.abs(g[n:] - g[:-n]) / (n * R1_STEP)
            ok = keep[n:] & keep[:-n] & ~np.isnan(dz) & ~wet[n:] & ~wet[:-n]
            bar = SLOPE.get(e['kind'], R1_SLOPE)
            if (dz[ok] > bar).any():
                i = int(np.nanargmax(np.where(ok, dz, -1)))
                r.add('finding', obj, f'({S[i][0]:.0f},{S[i][1]:.0f})', f'a {dz[i]:.0%} slope over {R1_SLOPE_RUN:g} m (bar {bar:.0%} for a {e["kind"]}; {int((dz[ok] > bar).sum())} such stretches)',
                      key=f"slope:{e['id']}")
    return r


def r2(M, scene, W):
    """Things on roads (outside settlements, inside the window): a building's pivot within the carriageway (R1's 'no footprint on
    it'), and placed trees, rocks, crops, fences and props of ours inside the road's half width. One finding per road and kind
    with the count and the first place."""
    r = Result('R2', 'things on roads: buildings, trees and props in the carriageway')
    T = towns(M, scene)
    size = window(M, scene)
    pts, half, eid = [], [], []
    for e in edges(M, scene):
        S = samples(e, 1.0)
        pts.append(S)
        half += [e['half']] * len(S)
        eid += [e['id'] + ' ' + e['kind']] * len(S)
    if not pts:
        return r
    P = np.concatenate(pts)
    N = Near(P, 4.0)
    half = np.array(half)
    hits = {}
    n = len(W.rows)
    for k in range(n):
        row = W.rows[k]
        src = row[1]
        if src.startswith(('farshell:', 'siege:')):
            continue
        tree = row[4] == 'flora_tree'
        if src.startswith('flora:') and not tree:
            continue                        # undergrowth (grass, small plants) may stand at a track's edge
        build = whole_building(row[5]) and not is_copy(row)
        if not (tree or build or (is_ours(row) and R2_KIND.search(row[5]))):
            continue
        x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
        if size is not None and not (0 <= x <= size and 0 <= y <= size):
            continue
        r.cov['eligible'] += 1
        if in_town(x, y, T, 20.0):
            r.cov['exempt'] += 1
            continue
        r.cov['judged'] += 1
        d, i = N.nearest(x, y)
        if i >= 0 and d <= half[i]:
            kind = 'tree' if tree else ('building' if build else 'prop')
            h = hits.setdefault((eid[i], kind), [0, x, y, row[5], set()])
            h[0] += 1
            h[4].add(row[5])
    for (e, kind), (cnt, x, y, nm, names) in sorted(hits.items(), key=lambda kv: -kv[1][0]):
        sev = 'fail' if kind == 'building' else 'finding'
        r.add(sev, e, f'({x:.0f},{y:.0f})', f"{cnt} {kind}{'s' if cnt > 1 else ''} in the carriageway: " + ', '.join(sorted(names)[:4]),
              key=f"{kind}:{e.split(' ')[0]}")
    return r
