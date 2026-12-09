"""R-122 / R-125, the roads that move: the built road graph, the rule by which the game's own parties take a road (Roads/RoadRouting.cs and
MarchCampaign, as army-movement-build gave it 2026-11-22), and the run's lanes as edges of that graph.

The rule (roads_move, its second form, 22-11 23:5x): from the nearest road POINT to each end (joined by the cheaper of that segment's two nodes,
with the stretch along the segment), over the edges by length / f; the road is taken when
  |end - point| + sum(length / f) + |point - end|  <=  the time off the road x slack.
Trips from MIN_TRIP on. The join allowed at each end is JOIN for a trip of JOIN or more, below that a third of the trip, at least 100 m.
f 1.20 / 1.12 / 1.06 by tier, slack 2.0 caravans, 1.5 all others; off the road a metre takes 1.27 (no going raster)."""
import collections
import heapq
import math
import os

import numpy as np

JOIN, MIN_TRIP = 1500.0, 200.0
F_TIER = {1: 1.20, 2: 1.12, 3: 1.06}
SLACK = {'caravan': 2.0}
SLACK_ALL, OFF = 1.5, 1.27
SNAP = 45.0             # m a lane's end may lie from the road, lane or node it meets
GATE = 320.0            # m a lane's end may lie from a settlement's gate node and still be its way out
TAB = '\t'


class Graph:
    """edges {id: dict(tier, culture, surface, flags, a, b, pts [window m], more)}, nodes {id: (name, x, y)}."""

    def __init__(self, edges, nodes):
        self.edges, self.nodes = edges, nodes

    @classmethod
    def read(cls, graph, nodes, cx0=0.0, cy0=0.0):
        E, N = {}, {}
        for l in open(graph, encoding='utf-8'):
            c = l.rstrip('\r\n').split(TAB)
            if l.startswith('#') or len(c) < 8:
                continue
            E[int(c[0])] = dict(tier=int(c[1][1:]), culture=c[2], surface=c[3], flags=c[4], a=int(c[5]), b=int(c[6]), more=c[8:],
                                pts=np.array([[float(v) for v in q.split(',')[:2]] for q in c[7].split()]) - (cx0, cy0))
        for l in open(nodes, encoding='utf-8'):
            c = l.rstrip('\r\n').split(TAB)
            if not l.startswith('#') and len(c) > 3:
                N[int(c[0])] = (c[1], float(c[2]) - cx0, float(c[3]) - cy0)
        return cls(E, N)

    def renumber(self):
        """Edge and node ids as the game reads them: in row order, from 0, none skipped (it numbers edges by row; a node id past the count drops the
        edge). What was there first keeps its number."""
        nm = {o: k for k, o in enumerate(sorted(self.nodes))}
        self.nodes = {nm[o]: v for o, v in self.nodes.items()}
        em = {o: k for k, o in enumerate(sorted(o for o, e in self.edges.items() if len(e['pts']) > 1))}
        self.edges = {k: dict(self.edges[o], a=nm[self.edges[o]['a']], b=nm[self.edges[o]['b']]) for o, k in em.items()}
        return em

    def rim(self, size, r=120.0):
        """A junction one edge alone reaches at the window's rim is where the road leaves the window: an "end" (through traffic goes there)."""
        deg = collections.Counter(v for e in self.edges.values() for v in (e['a'], e['b']))
        out = [n for n, (name, x, y) in self.nodes.items() if deg[n] == 1 and not name.startswith('gate:') and min(x, y, size - x, size - y) < r]
        for n in out:
            self.nodes[n] = ('end',) + tuple(self.nodes[n][1:])
        return out

    def write(self, graph, nodes, cx0=0.0, cy0=0.0):
        with open(graph, 'w', encoding='utf-8', newline='\n') as fh:
            for i, e in sorted(self.edges.items()):
                fh.write(TAB.join([str(i), f'T{e["tier"]}', e['culture'], e['surface'], e['flags'], str(e['a']), str(e['b']),
                                   ' '.join(f'{x + cx0:.1f},{y + cy0:.1f}' for x, y in e['pts'])] + list(e['more'])) + '\n')
        with open(nodes, 'w', encoding='utf-8', newline='\n') as fh:
            for i, (n, x, y) in sorted(self.nodes.items()):
                fh.write(f'{i}\t{n}\t{x + cx0:.1f}\t{y + cy0:.1f}\n')

    def adjacency(self):
        adj = collections.defaultdict(list)
        for i, e in self.edges.items():
            if 'ferry' in e['flags']:
                continue
            m = float(np.hypot(*np.diff(e['pts'], axis=0).T).sum())
            adj[e['a']].append((e['b'], m / F_TIER[min(3, max(1, e['tier']))], i))
            adj[e['b']].append((e['a'], m / F_TIER[min(3, max(1, e['tier']))], i))
        return adj


class Router:
    def __init__(self, g):
        self.g, self.adj = g, g.adjacency()
        self.cache = {}
        A, B, self.eid, self.sid = [], [], [], []
        self.cum = {}
        for i, e in g.edges.items():
            if 'ferry' in e['flags']:
                continue
            p = np.asarray(e['pts'], np.float64)
            self.cum[i] = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
            A.append(p[:-1])
            B.append(p[1:])
            self.eid += [i] * (len(p) - 1)
            self.sid += list(range(len(p) - 1))
        self.a, self.d = np.concatenate(A), np.concatenate(B) - np.concatenate(A)
        self.l2 = np.maximum((self.d ** 2).sum(1), 1e-9)
        self.eid, self.sid = np.array(self.eid), np.array(self.sid)

    def point(self, x, y):
        """(metres to it, edge, metres along it, the point) of the road point nearest to (x, y)."""
        t = np.clip((((x, y) - self.a) * self.d).sum(1) / self.l2, 0, 1)
        p = self.a + self.d * t[:, None]
        m = np.hypot(p[:, 0] - x, p[:, 1] - y)
        q = int(m.argmin())
        e, k = int(self.eid[q]), int(self.sid[q])
        return float(m[q]), e, float(self.cum[e][k] + t[q] * math.sqrt(self.l2[q])), p[q]

    def f(self, e):
        return F_TIER[min(3, max(1, self.g.edges[e]['tier']))]

    def stretch(self, e, s0, s1):
        """The edge's polyline from metre s0 to s1 (either way round)."""
        pts, c = np.asarray(self.g.edges[e]['pts'], np.float64), self.cum[e]
        lo, hi = min(s0, s1), max(s0, s1)
        at = lambda s_: np.array([np.interp(s_, c, pts[:, 0]), np.interp(s_, c, pts[:, 1])])
        mid = [pts[q] for q in range(len(c)) if lo < c[q] < hi]
        out = np.array([at(lo)] + mid + [at(hi)])
        return out if s0 <= s1 else out[::-1]

    def _from(self, n):
        if n not in self.cache:
            D, P, h = {n: 0.0}, {}, [(0.0, n)]
            while h:
                d, u = heapq.heappop(h)
                if d > D[u]:
                    continue
                for v, w, e in self.adj[u]:
                    if d + w < D.get(v, math.inf):
                        D[v] = d + w
                        P[v] = (u, e)
                        heapq.heappush(h, (d + w, v))
            self.cache[n] = D, P
        return self.cache[n]

    def route(self, a, b, kind, off_m):
        """(edge ids in order, polyline from a to b, road time, off-road time, why not or '')."""
        off = off_m * OFF
        L = math.hypot(a[0] - b[0], a[1] - b[1])
        if L < MIN_TRIP:
            return [], None, math.inf, off, 'short'
        (d1, e1, s1, p1), (d2, e2, s2, p2) = self.point(*a), self.point(*b)
        allow = JOIN if L >= JOIN else max(100.0, L / 3.0)
        if d1 > allow or d2 > allow:
            return [], None, math.inf, off, 'no road near'
        G1, G2 = self.g.edges[e1], self.g.edges[e2]
        best = None
        if e1 == e2:
            best = (d1 + abs(s1 - s2) / self.f(e1) + d2, [e1], self.stretch(e1, s1, s2))
        for n1, t1 in ((G1['a'], s1), (G1['b'], self.cum[e1][-1] - s1)):
            D, P = self._from(n1)
            for n2, t2 in ((G2['a'], s2), (G2['b'], self.cum[e2][-1] - s2)):
                if n2 not in D:
                    continue
                t = d1 + t1 / self.f(e1) + D[n2] + t2 / self.f(e2) + d2
                if best is None or t < best[0] - 1e-9:
                    ids, pts, u = [], [], n2
                    while u != n1:
                        u2, e = P[u]
                        ed = self.g.edges[e]
                        ids.append(e)
                        pts.append(ed['pts'] if ed['b'] == u and ed['a'] == u2 else ed['pts'][::-1])
                        u = u2
                    head = self.stretch(e1, s1, 0.0 if n1 == G1['a'] else float(self.cum[e1][-1]))
                    tail = self.stretch(e2, 0.0 if n2 == G2['a'] else float(self.cum[e2][-1]), s2)
                    best = (t, [e1] + ids[::-1] + [e2], np.concatenate([head] + pts[::-1] + [tail]))
        if best is None:
            return [], None, math.inf, off, 'not joined'
        if best[0] > off * SLACK.get(kind, SLACK_ALL):
            return [], None, best[0], off, 'too far round'
        ids = [e for q, e in enumerate(best[1]) if q == 0 or best[1][q - 1] != e]
        return ids, np.concatenate([[a], best[2], [b]]), best[0], off, ''


def cells(pts, net):
    """A polyline's coarse cells in order, each once in a row."""
    out = []
    for (xa, ya), (xb, yb) in zip(pts[:-1], pts[1:]):
        k = max(1, int(math.hypot(xb - xa, yb - ya) / (net.sp * 0.4)))
        for q in range(k + 1):
            i, j = net.ij(xa + (xb - xa) * q / k, ya + (yb - ya) * q / k)
            c = i * net.n1 + j
            if not out or out[-1] != c:
                out.append(c)
    return np.array(out, np.int64)


def _cut(pts, x, y):
    """(distance, index after which, point) of the polyline's nearest point to (x, y)."""
    a, b = pts[:-1], pts[1:]
    d = b - a
    t = np.clip((((x, y) - a) * d).sum(1) / np.maximum((d ** 2).sum(1), 1e-9), 0, 1)
    p = a + d * t[:, None]
    m = np.hypot(p[:, 0] - x, p[:, 1] - y)
    q = int(m.argmin())
    return float(m[q]), q, p[q]


FOLD = 4.0              # m (near joins): a lane whose two joins leave it less than this apart folds back onto them: no edge
MERGE_GAIN = 10.0       # m (near joins): a gate's own road this much nearer a lane's end than the gate takes the join instead


def arc(pts):
    """Each vertex's distance along the polyline from its start."""
    return np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])


def nearest_on(pts, x, y):
    """(distance along the polyline, point) of its nearest point to (x, y)."""
    d, q, p = _cut(pts, x, y)
    s = arc(pts)
    return float(s[q] + math.hypot(*(p - pts[q]))), p


def stretch(pts, s0, s1):
    """The polyline between distances s0 < s1 along it."""
    s = arc(pts)
    inner = pts[(s > s0) & (s < s1)]
    a = np.array([np.interp(s0, s, pts[:, 0]), np.interp(s0, s, pts[:, 1])])
    b = np.array([np.interp(s1, s, pts[:, 0]), np.interp(s1, s, pts[:, 1])])
    return np.vstack([a, inner, b])


def add_lanes(g, lanes, tier=3, log=print, near_joins=False):
    """The run's lanes and roads ([dict(rank, pts)]) as edges of the graph: an end within SNAP of a node, an edge (cut there by a junction) or another
    lane's end meets it; an end within GATE of a settlement's gate node goes on to it. A lane with an end that meets nothing is not an edge (no road
    ends in a field); it is reported. -> (added edge ids, left out [(rank, length, why)]).

    near_joins (D067, with --graph-roads; things-todo-wild 12-01): an edge was [node a] + the whole lane + [node b], so a node behind or beside the
    lane's end gave a join that ran back along the lane (vc13: 10 of --graph-roads' 15 doubled roads, and parties walking a 36 m zigzag), and a gate
    up to GATE away a straight chord beside the gate's own road (5 of 15). With it on:
    - each join leaves the lane at the lane's point nearest the node it meets, and the lane past that point is not part of the edge;
    - a lane whose two joins leave it under FOLD apart (or crossed) folds back onto them: it is no edge ('folds onto its joins');
    - an end that goes on to a gate joins the gate's own road instead where that road (the edges within GATE of the gate along the graph) passes
      MERGE_GAIN nearer the end than the gate: the parties follow the road to the gate, and no chord runs beside it.
    (Lane ends still share a junction by the grid of SNAP cells: held to SNAP itself, the run's short parallel lanes -- paths 98-101 by
    Sargot -- stopped folding onto one node and came in as 19 more edges side by side, 26 doubled roads on the vc13 replay.)"""
    first = set(g.nodes)
    nid, eid = max(g.nodes, default=-1) + 1, max(g.edges, default=-1) + 1
    added, left = [], []
    for e in g.edges.values():
        e['pts'] = np.asarray(e['pts'], np.float64)

    def node_at(x, y, r, gates=False):
        best = None
        for n, (name, u, v) in g.nodes.items():
            d = math.hypot(u - x, v - y)
            if d <= r and (not gates or name.startswith('gate:')) and (best is None or d < best[0]):
                best = (d, n)
        return best[1] if best else None

    def edge_near(x, y, r, among=None):
        """(distance, edge, index after which, point) of the nearest non-ferry edge within r (among: those ids only), or None."""
        best = None
        for i, e in g.edges.items():
            if 'ferry' in e['flags'] or (among is not None and i not in among):
                continue
            lo, hi = e['pts'].min(0) - r, e['pts'].max(0) + r
            if lo[0] <= x <= hi[0] and lo[1] <= y <= hi[1]:
                d, q, p = _cut(e['pts'], x, y)
                if d <= r and (best is None or d < best[0]):
                    best = (d, i, q, p)
        return best

    def cut_at(i, q, p):
        nonlocal nid, eid
        e = g.edges[i]
        g.nodes[nid] = ('junction', float(p[0]), float(p[1]))
        one, two = np.vstack([e['pts'][:q + 1], p]), np.vstack([p, e['pts'][q + 1:]])
        g.edges[eid] = dict(e, a=nid, pts=two)                # the first half keeps its number
        g.edges[i] = dict(e, b=nid, pts=one)
        nid, eid = nid + 1, eid + 1
        return nid - 1

    def gate_roads(n):
        """The edges within GATE of gate node n along the graph (its own road out, cut or not)."""
        adj = collections.defaultdict(list)
        for i, e in g.edges.items():
            if 'ferry' not in e['flags']:
                L = float(np.hypot(*np.diff(e['pts'], axis=0).T).sum())
                adj[e['a']].append((e['b'], L, i))
                adj[e['b']].append((e['a'], L, i))
        seen, out, todo_ = {n: 0.0}, set(), [(0.0, n)]
        while todo_:
            d, v = heapq.heappop(todo_)
            if d > seen.get(v, math.inf):
                continue
            for w, L, i in adj[v]:
                out.add(i)
                if d + L < seen.get(w, math.inf) and d + L <= GATE:
                    seen[w] = d + L
                    heapq.heappush(todo_, (d + L, w))
        return out

    def meet(x, y, cut=True):
        """The node this end meets (None: nothing); cut=False only asks (-1: an edge that would be cut)."""
        n = node_at(x, y, SNAP)
        if n is not None:
            return n
        best = edge_near(x, y, SNAP)
        if best and not cut:
            return -1
        if best:
            return cut_at(*best[1:])
        n = node_at(x, y, GATE, gates=True)
        if n is None or not near_joins or not cut:
            return n
        # near joins: the gate's own road where it passes MERGE_GAIN nearer this end than the gate
        r = edge_near(x, y, GATE, among=gate_roads(n))
        if r and r[0] + MERGE_GAIN < math.hypot(g.nodes[n][1] - x, g.nodes[n][2] - y):
            on_road[0] += 1
            e = g.edges[r[1]]
            for v in (e['a'], e['b']):        # (at the edge's own end: its node, no cut)
                if math.hypot(g.nodes[v][1] - r[3][0], g.nodes[v][2] - r[3][1]) < 1.0:
                    return v
            return cut_at(*r[1:])
        return n
    on_road = [0]
    todo = [(c, np.asarray(c['pts'], np.float64)) for c in lanes]
    # lanes meet each other too: junctions where two ends lie together
    ends = [(k, e, p[e]) for k, (_, p) in enumerate(todo) for e in (0, -1)]
    used = {}
    for k, e, p in ends:
        for k2, e2, p2 in ends:
            if k2 < k and math.hypot(*(p - p2)) <= SNAP and (k2, e2) in used:
                used[(k, e)] = used[(k2, e2)]
                break
        else:
            if sum(math.hypot(*(p - p2)) <= SNAP for _, _, p2 in ends) > 1 and node_at(*p, SNAP) is None:
                # (a road or gate nearer than the other end wins below)
                used[(k, e)] = None
    group = {}
    for k, (c, p) in enumerate(todo):
        L = float(np.hypot(*np.diff(p, axis=0).T).sum())
        n = []
        if any(meet(*p[e], cut=False) is None and (k, e) not in used for e in (0, -1)):
            left.append((c['rank'], round(L), 'an end meets no road'))          # (nothing is cut for it)
            continue
        for e in (0, -1):
            m = meet(*p[e])
            if m is None:
                q = (round(p[e][0] / SNAP), round(p[e][1] / SNAP))
                m = next((group[a, b] for a in (q[0] - 1, q[0], q[0] + 1) for b in (q[1] - 1, q[1], q[1] + 1) if (a, b) in group), None)
                if m is None and (k, e) in used:
                    g.nodes[nid] = ('junction', float(p[e][0]), float(p[e][1]))
                    group[q] = m = nid
                    nid += 1
            n.append(m)
        if None in n or n[0] == n[1]:
            left.append((c['rank'], round(L), 'an end meets no road' if None in n else 'both ends at one node'))
            continue
        if near_joins:
            # each join from the lane's point nearest its node; the lane past it is not the edge's
            s0, a0 = nearest_on(p, *g.nodes[n[0]][1:])
            s1, a1 = nearest_on(p, *g.nodes[n[1]][1:])
            if s1 - s0 < FOLD:
                left.append((c['rank'], round(L), 'folds onto its joins'))
                continue
            q = np.vstack([g.nodes[n[0]][1:], stretch(p, s0, s1), g.nodes[n[1]][1:]])
            # (a join of no length: the node on the lane itself, one point)
            q = q[np.concatenate([[True], np.hypot(*np.diff(q, axis=0).T) > 1e-6])]
        else:
            q = np.vstack([g.nodes[n[0]][1:], p, g.nodes[n[1]][1:]])
        g.edges[eid] = dict(tier=tier, culture='', surface='road', flags='land_growth', a=n[0], b=n[1], pts=q, more=[])
        added.append(eid)
        eid += 1
    # a junction only one edge reaches is an end in a field: that lane goes again
    while True:
        deg = collections.Counter(v for e in g.edges.values() for v in (e['a'], e['b']))
        bad = [i for i in added if any(deg[v] < 2 and not g.nodes[v][0].startswith('gate:') for v in (g.edges[i]['a'], g.edges[i]['b']))]
        if not bad:
            break
        for i in bad:
            left.append((0, round(float(np.hypot(*np.diff(g.edges[i]['pts'], axis=0).T).sum())), 'an end meets no road'))
            del g.edges[i]
            added.remove(i)
    live = {v for e in g.edges.values() for v in (e['a'], e['b'])} | first
    for v in [v for v in g.nodes if v not in live and not g.nodes[v][0].startswith('gate:')]:
        del g.nodes[v]
    em = g.renumber()
    added = [em[i] for i in added]
    log(f'road graph: {len(added)} of {len(todo)} lanes are edges ({sum(float(np.hypot(*np.diff(g.edges[i]["pts"], axis=0).T).sum()) for i in added) / 1000:.1f} km), '
        f'{len(left)} left out ({dict(collections.Counter(w for _, _, w in left))})'
        + (f'; near joins (D067): joins from the lane\'s nearest point, {on_road[0]} gate joins on the gate\'s own road' if near_joins else ''))
    return added, left


def stamp_tier(png, g, ids, cx0, cy0, cell=25.0):
    """The lanes on the tier raster (map metres; the road speed reads it, not the graph), a better road already there staying."""
    from PIL import Image, ImageDraw
    img = Image.open(png).convert('L')
    lane = Image.new('L', img.size, 0)
    d = ImageDraw.Draw(lane)
    for i in ids:
        d.line([((x + cx0) / cell, (y + cy0) / cell) for x, y in g.edges[i]['pts']], fill=g.edges[i]['tier'], width=1)
    a, b = np.array(img), np.array(lane)
    Image.fromarray(np.where((b > 0) & (a == 0), b, a).astype(np.uint8)).save(png)
    return int(((b > 0) & (a == 0)).sum())


def main():
    import json
    import sys
    graph, nodes, run, cx0, cy0, out = sys.argv[1:7]
    cx0, cy0 = float(cx0), float(cy0)
    g = Graph.read(graph, nodes, cx0, cy0)
    lanes = [c for c in json.load(open(os.path.join(run, 'land_growth_paths.json'))) if c['rank'] >= 3]
    add_lanes(g, lanes)
    os.makedirs(out, exist_ok=True)
    g.write(os.path.join(out, os.path.basename(graph)), os.path.join(out, os.path.basename(nodes)), cx0, cy0)


if __name__ == '__main__':
    main()
