"""--graph-roads (S5 2026-11-29, the relay after the --way-no-bush proof): every road-graph edge the painter does not paint gets
painted, graded by its traffic.

native_road_graph_<world>.tsv is what the campaign's parties travel (world from simulation), but the painter paints its own list
(roads.build's segments and the land growth's lanes as laid). On vc11, 47 graph edges -- the land growth's lanes added to the
graph as straight chords (land_growth_roads.add_lanes), 4-40 m off the curved lane the painter laid -- had no road weight along
them, and R4 found bushes on them.

On: each graph edge is sampled every STEP m; a sample is covered when a painted road's centre line lies within that road's
carriageway half + COVER_TOL. Each run of uncovered samples (MIN_RUN or longer) that is not beside a painted way (D067, below) is
painted along the edge's line, OVERLAP onto the way at each side, graded by the rank column (land_growth_work.rank_graph: the
busiest path along it) -- 'road' a road, 'lane' a track, 'track' and 'footpath' a footpath; without a rank, by tier (T1/T2 a
road, T3 a track) -- with the no-bush band at R4's carriageway for the graph's surface.

D067 (things-todo-wild 12-01; held out of the vc14 line for it): painting whole edges laid 15 second roads 4-40 m beside lanes on
vc13 (19 by paint on vc11). Two causes, both fixed behind this flag: land_growth_roads.add_lanes joined a lane to a node behind or
beside its end, or to a gate past the gate's own road (near_joins, which the build turns on with --graph-roads), and a run that
lies beside a painted way is now that way (merged, not painted). doubled() is the check: the plan and the painter print it.
Pure: no game, no world; the painter's road dicts in, the added ones out."""
import math
import os

import numpy as np

GRAPH_ROADS = [0]
STEP = 2.0
COVER_TOL = 3.0          # m past a painted road's carriageway half: still the same way
MIN_RUN = 8.0            # m: a shorter gap is the laid line cutting a corner of the graph's (D067)
BESIDE = np.arange(4.0, 40.01, 2.0)     # m to the side probed for a painted way (D067; graph_roads_proof.py check 3)
BESIDE_SHARE = 0.5       # of a gap's samples with a way beside it: the gap is that way, not painted (D067)
OVERLAP = 6.0            # m a painted gap reaches onto the covered way at each side, so the paint joins it (D067)
KIND_OF_RANK = {'road': 'road', 'lane': 'track', 'track': 'footpath', 'footpath': 'footpath'}
KIND_OF_TIER = {1: 'road', 2: 'road', 3: 'track'}
HALF = {'highway': 3.5, 'road': 2.25, 'track': 1.3, 'footpath': 1.1}     # native_ground.WAYS' carriageway halves (strong ways)
R4_HALF = {'road_paved': 3.0, 'road': 2.5, 'track': 1.75, 'path': 1.0, 'footpath': 1.0}   # road_rules.HALF (R4's band)


def read_graph(path):
    """[dict(id, tier, surface, flags, rank, pts (map metres))] of native_road_graph_<world>.tsv."""
    out = []
    if not os.path.exists(path):
        return out
    for ln in open(path, encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if len(f) < 8:
            continue
        pts = np.array([[float(v) for v in q.split(',')] for q in f[7].split()], np.float64)
        tier = int(f[1][1:]) if f[1][1:].isdigit() else 3
        out.append(dict(id=f[0], tier=tier, surface=f[3] or 'road', flags=[x for x in f[4].split(',') if x],
                        rank=f[8] if len(f) > 8 and f[8] else None, pts=pts))
    return out


def densify(pts, step=STEP):
    p = np.asarray(pts, np.float64)
    out = [p[0]]
    for a, b in zip(p[:-1], p[1:]):
        L = float(np.hypot(*(b - a)))
        n = max(1, int(math.ceil(L / step)))
        out.extend(a + (b - a) * (k / n) for k in range(1, n + 1))
    return np.array(out)


class Painted:
    """The painter's roads as densified centre points on a hash, each with its carriageway half."""

    def __init__(self, roads, cell=32.0):
        self.cell, self.h = cell, {}
        for r in roads:
            half = HALF.get(r.get('kind') or 'road', HALF['road'])
            for x, y in densify(r['pts'], 1.0):
                self.h.setdefault((int(x // cell), int(y // cell)), []).append((x, y, half))

    def covered(self, x, y, tol=COVER_TOL):
        cx, cy = int(x // self.cell), int(y // self.cell)
        for i in (cx - 1, cx, cx + 1):
            for j in (cy - 1, cy, cy + 1):
                for px, py, half in self.h.get((i, j), ()):
                    if (px - x) ** 2 + (py - y) ** 2 <= (half + tol) ** 2:
                        return True
        return False


def kind_of(e):
    import native_ground
    if native_ground.ROAD_READABLE[0] and e['rank'] == 'lane':
        return 'lane'                 # (--road-readable: a lane's gap paints as the land growth's lanes do, 3 m)
    return KIND_OF_RANK.get(e['rank']) or KIND_OF_TIER.get(e['tier'], 'track')


def normals(s):
    d = np.gradient(s, axis=0) if len(s) > 1 else np.zeros_like(s)
    L = np.hypot(d[:, 0], d[:, 1])
    L[L == 0] = 1.0
    return np.stack([-d[:, 1] / L, d[:, 0] / L], axis=1)


def beside(s, P):
    """Per sample of s (a run of an edge, STEP apart): a painted way's carriageway 4-40 m to one side, probed square to the run (the
    things-todo-wild proof's check 3: graph_roads_proof.py). A run beside a way over BESIDE_SHARE of it is that way, laid on its own
    line a few metres off; a join square to a way is not."""
    nrm = normals(s)
    hit = np.zeros(len(s), bool)
    for k in range(len(s)):
        for L in BESIDE:
            if P.covered(s[k][0] + L * nrm[k][0], s[k][1] + L * nrm[k][1], tol=0.0) or \
                    P.covered(s[k][0] - L * nrm[k][0], s[k][1] - L * nrm[k][1], tol=0.0):
                hit[k] = True
                break
    return hit


def runs(mask):
    """[(i0, i1)] of the runs of True in mask (i1 past the last)."""
    out, i0 = [], None
    for i, v in enumerate(mask):
        if v and i0 is None:
            i0 = i
        elif not v and i0 is not None:
            out.append((i0, i))
            i0 = None
    if i0 is not None:
        out.append((i0, len(mask)))
    return out


def missing(graph, roads):
    """The painter's road dicts for the stretches of graph edges it does not paint: [dict(pts, tier, surface, kind, flags, band,
    graph_id)] (pts map metres, as the painter's), the census {kind: [stretches, km]} and the merged [stretches, km].

    D067 (things-todo-wild 12-01): only the gaps are painted. Each run of an edge's samples off every painted way, MIN_RUN or longer:
    - beside a painted way (beside() over BESIDE_SHARE of it) it is that way: not painted ('merged'). Until 12-01 the whole edge was
      painted along its line, a second road 4-40 m beside the lane laid: 15 on vc13 (19 by paint on vc11, 2.4 km);
    - else it is painted along the edge's line, reaching OVERLAP onto the covered samples at each side so the paint joins the way it
      leaves (a gap at a gate, a lane under the land growth's MIN_LEN, a road the painter never laid)."""
    P = Painted(roads)
    out, census, merged = [], {}, [0, 0.0]
    reach = int(round(OVERLAP / STEP))
    for e in graph:
        if len(e['pts']) < 2:
            continue
        s = densify(e['pts'])
        off = np.array([not P.covered(x, y) for x, y in s])
        if not off.any():
            continue
        k = kind_of(e)
        for i0, i1 in runs(off):
            run = s[max(0, i0 - 1):min(len(s), i1 + 1)]       # (from the last covered sample to the next)
            L = float(np.hypot(*np.diff(run, axis=0).T).sum()) if len(run) > 1 else 0.0
            if L < MIN_RUN:
                continue
            if beside(s[i0:i1], P).mean() >= BESIDE_SHARE:
                merged[0] += 1
                merged[1] += L / 1000
                continue
            pts = s[max(0, i0 - reach):min(len(s), i1 + reach)]
            out.append(dict(pts=pts.copy(), tier={'road': 2, 'lane': 3, 'track': 3, 'footpath': 3}[k], surface='road', kind=k,
                            flags=['graph'] + (['footpath'] if k == 'footpath' else []),
                            band=R4_HALF.get(e['surface'], R4_HALF['road']), graph_id=e['id']))
            c = census.setdefault(k, [0, 0.0])
            c[0] += 1
            c[1] += float(np.hypot(*np.diff(pts, axis=0).T).sum()) / 1000
    return out, census, merged


def paint_plan(graph_path, roads, table=None):
    """--graph-roads on the painter's roads (map metres): (the stretches to add, the log line, doubled()). A doubled road stops the
    build or the plan (SystemExit: D067's check). table: a TSV of the stretches (graph id, kind, metres, first and last point, map m)."""
    add, census, merged = missing(read_graph(graph_path), roads)
    dbl = doubled(add, roads)
    line = (f'road paint: {len(add)} stretches of road graph edges the painter does not paint, painted along their own line (--graph-roads): '
            + (', '.join(f'{k} {v[0]} ({v[1]:.1f} km)' for k, v in sorted(census.items())) or 'none')
            + f'; {merged[0]} stretches beside a painted way merged into it ({merged[1]:.1f} km); doubled roads {len(dbl)} (D067)')
    if table:
        with open(table, 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('# graph_id\tkind\tmetres\tx0,y0\tx1,y1 (map metres; graph_roads.paint_plan, --graph-roads)\n')
            for a in add:
                q = a['pts']
                fh.write(f"{a['graph_id']}\t{a['kind']}\t{float(np.hypot(*np.diff(q, axis=0).T).sum()):.1f}\t{q[0][0]:.1f},{q[0][1]:.1f}\t{q[-1][0]:.1f},{q[-1][1]:.1f}\n")
    if dbl:
        raise SystemExit(f'--graph-roads: {len(dbl)} painted stretches lie beside a way already painted (D067 doubled roads): '
                         + ', '.join(f'edge {i} {s:.0%} of {m:.0f} m' for i, s, m in dbl[:8]))
    return add, line, dbl


def doubled(add, roads, share=BESIDE_SHARE):
    """The painted stretches (missing()'s) that lie beside a way the painter already paints over share of their own new samples
    (those off every painted way): [(graph_id, share, metres)]. The plan's and the painter's D067 check: any is a second road."""
    P = Painted(roads)
    out = []
    for a in add:
        s = densify(a['pts'])
        new = np.array([not P.covered(x, y) for x, y in s])
        if new.sum() < 2:
            continue
        b = float(beside(s[new], P).mean())
        if b >= share:
            out.append((a['graph_id'], b, float(np.hypot(*np.diff(a['pts'], axis=0).T).sum())))
    return out
