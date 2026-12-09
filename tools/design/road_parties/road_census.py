"""R-125, the roads move: how the campaign's own land trips lie on a world's road graph, offline.

    python -I road_census.py <campaign_log.tsv> <road_graph.tsv> <road_nodes.tsv> [--full <graph> <nodes>]
                             [--window x0 y0 x1 y1] [--at town_V1 --radius 3000] [--out report.md]

campaign_log.tsv: a campaign's trips (autotest campaignlog, R-122). A trip's straight line stands in for native's path
(which is never shorter). The rule is RoadRouting.TryRoad's: a node within 1,500 m of both ends, over 1,500 m, the road's
time at most SLACK x the straight line's time on the going (BLIND x its length). Party-hours, not trips, are counted: what a
rider meets is who is out. --full: the whole map's graph, where the settlements outside a window stand (a window graph has
only its own). Walkability on the campaign navmesh is not known offline.
"""
import argparse
import collections
import heapq
import math

MIN_TRIP, NEAR, BLIND = 1500.0, 1500.0, 1.27
SLACK = {'caravan': 2.0}
SPEED = {'T1': 1.20, 'T2': 1.12, 'T3': 1.06}
HIT = 60.0        # metres from the road line that counts as on the road
STEP = 50.0


def rows(path):
    with open(path, encoding='utf-8') as f:
        for ln in f:
            ln = ln.rstrip('\n')
            if ln and not ln.startswith('#'):
                yield ln.split('\t')


class Graph:
    def __init__(self, graph, nodes):
        self.pos, self.gate = {}, {}
        for f in rows(nodes):
            i = int(f[0])
            self.pos[i] = (float(f[2]), float(f[3]))
            if f[1].startswith('gate:'):
                self.gate[f[1][5:]] = i
        self.segs, self.adj = [], collections.defaultdict(list)
        for f in rows(graph):
            if 'ferry' in f[4]:
                continue
            pts = [tuple(map(float, p.split(','))) for p in f[7].split()]
            length = sum(math.dist(pts[i], pts[i + 1]) for i in range(len(pts) - 1))
            a, b, k = int(f[5]), int(f[6]), len(self.segs)
            self.segs.append((f[1], a, b, pts, length))
            t = length / SPEED.get(f[1], 1.0)
            self.adj[a].append((b, t, k))
            self.adj[b].append((a, t, k))
        self.cell = collections.defaultdict(list)
        for _, _, _, pts, _ in self.segs:
            for p in pts:
                self.cell[(int(p[0] // 100), int(p[1] // 100))].append(p)
        self.has = set(self.adj)
        self.tree = {}

    def dist(self, x, y, limit):
        """Metres to the nearest road point, or limit."""
        best, cx, cy = limit, int(x // 100), int(y // 100)
        for r in range(int(limit // 100) + 2):
            if (r - 1) * 100 > best:
                break
            for i in range(cx - r, cx + r + 1):
                js = range(cy - r, cy + r + 1) if abs(i - cx) == r else ((cy - r, cy + r) if r else (cy,))
                for j in js:
                    for p in self.cell.get((i, j), ()):
                        d = math.hypot(p[0] - x, p[1] - y)
                        if d < best:
                            best = d
        return best

    def nearest_node(self, p):
        best, bn = NEAR, None
        for n in self.has:
            d = math.dist(self.pos[n], p)
            if d < best:
                best, bn = d, n
        return bn

    def routes(self, a):
        if a not in self.tree:
            dist, prev, q = {a: 0.0}, {}, [(0.0, a)]
            while q:
                d, n = heapq.heappop(q)
                if d > dist[n]:
                    continue
                for m, t, k in self.adj[n]:
                    if d + t < dist.get(m, 1e18):
                        dist[m] = d + t
                        prev[m] = (n, k)
                        heapq.heappush(q, (d + t, m))
            self.tree[a] = (dist, prev)
        return self.tree[a]

    def route(self, a, b):
        dist, prev = self.routes(a)
        if b not in dist:
            return None, None
        out, n = [], b
        while n != a:
            m, k = prev[n]
            s = self.segs[k]
            out.append(s[3] if s[1] == m else s[3][::-1])
            n = m
        pts = []
        for p in reversed(out):
            pts += p
        return dist[b], pts


def line(a, b, step=STEP):
    n = max(1, int(math.dist(a, b) / step))
    return [(a[0] + (b[0] - a[0]) * (i + 0.5) / n, a[1] + (b[1] - a[1]) * (i + 0.5) / n) for i in range(n)]


def along(pts, step=STEP):
    out, left = [], step / 2
    for i in range(len(pts) - 1):
        d = math.dist(pts[i], pts[i + 1])
        t = left
        while t < d:
            out.append((pts[i][0] + (pts[i + 1][0] - pts[i][0]) * t / d, pts[i][1] + (pts[i + 1][1] - pts[i][1]) * t / d))
            t += step
        left = t - d
    return out or [pts[0]]


def choose(g, a, b, kind, near):
    """(reason, road points) of a trip between two places, by TryRoad's rule."""
    straight = math.dist(a, b)
    if straight < MIN_TRIP:
        return 'short (under 1.5 km)', None
    na, nb = near(a), near(b)
    if na is None or nb is None:
        return 'an end with no road node within 1.5 km', None
    if na == nb:
        return 'one node at both ends', None
    t, pts = g.route(na, nb)
    if pts is None:
        return 'no road between', None
    t += math.dist(g.pos[na], a) + math.dist(b, g.pos[nb])
    if t > straight * BLIND * SLACK.get(kind, 1.5):
        return 'road too long', pts
    return 'road', pts




def proposed(g, st, a, b, kind, near, in_box, minimum=400.0):
    """The proposed rule: from 400 m, and a trip that leaves the graph's box rides to the road node nearest to where its way leaves
    (a window; the whole map has none). Same slack. The road points, or None."""
    if math.dist(a, b) < minimum:
        return None
    inside = [p for p in st if in_box(p)]
    def end(p, way):
        return near(p) if near(p) is not None or not way else near(way)

    na, nb = end(a, inside[0] if inside else None), end(b, inside[-1] if inside else None)
    if na is None or nb is None or na == nb:
        return None
    t, pts = g.route(na, nb)
    if pts is None:
        return None
    pa, pb = (a if near(a) is not None else inside[0]), (b if near(b) is not None else inside[-1])
    t += math.dist(g.pos[na], pa) + math.dist(pb, g.pos[nb])
    return pts if t <= max(1.0, math.dist(pa, pb)) * BLIND * SLACK.get(kind, 1.5) else None


def quantile(pairs, q):
    pairs = sorted(pairs)
    total, acc = sum(w for _, w in pairs), 0.0
    for v, w in pairs:
        acc += w
        if acc >= q * total:
            return v
    return float('nan')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('log')
    ap.add_argument('graph')
    ap.add_argument('nodes')
    ap.add_argument('--full', nargs=2)
    ap.add_argument('--window', nargs=4, type=float)
    ap.add_argument('--at', default='town_V1')
    ap.add_argument('--radius', type=float, default=3000.0)
    ap.add_argument('--out')
    a = ap.parse_args()
    g = Graph(a.graph, a.nodes)
    full = Graph(*a.full) if a.full else g
    place = {s: full.pos[n] for s, n in full.gate.items()}
    place.update({s: g.pos[n] for s, n in g.gate.items()})
    trips, hours, unknown, days = collections.Counter(), collections.Counter(), 0, set()
    for f in rows(a.log):
        if f[0] != 'trip' or f[10] != '0':
            continue
        days.add(int(float(f[1])))
        if f[4] not in place or f[5] not in place or f[4] == f[5]:
            unknown += 1
            continue
        key = (f[2], f[4], f[5])
        trips[key] += 1
        hours[key] += float(f[6])
    ndays = max(days) - min(days) + 1
    x0, y0, x1, y1 = a.window if a.window else (-1e9, -1e9, 1e9, 1e9)
    c = place[a.at]
    nodes = {}

    def near(p):
        if p not in nodes:
            nodes[p] = g.nearest_node(p)
        return nodes[p]

    def in_box(p):
        return x0 <= p[0] <= x1 and y0 <= p[1] <= y1

    def in_ring(p):
        return math.dist(p, c) <= a.radius

    def on_road(p):
        return g.dist(p[0], p[1], HIT + 1.0) <= HIT

    out = []
    say = out.append
    say('# Campaign parties on the roads: ' + a.graph.replace(chr(92), '/').split('/')[-1])
    say(f'{sum(trips.values())} land trips in {ndays} days ({unknown} more with an end that has no gate, or going nowhere); '
        f'{len(g.segs)} road segments, {sum(s[4] for s in g.segs) / 1000:.0f} km')
    why = collections.defaultdict(collections.Counter)
    # in the box: all, straight near a road, by the rule near a road; in the ring: all, straight, rule, proposed
    ph = collections.defaultdict(lambda: [0.0] * 7)
    dists, ratio = collections.defaultdict(list), collections.defaultdict(list)
    load = collections.Counter()
    for (kind, s, e), n in trips.items():
        pa, pb = place[s], place[e]
        st = line(pa, pb)
        h = hours[(kind, s, e)] / 24.0 / ndays           # parties out on this trip at any moment
        reason, pts = choose(g, pa, pb, kind, near)
        each = h / len(st)
        r = ph[kind]
        inside = 0.0
        for p in st:
            if not in_box(p):
                continue
            inside += each
            d = g.dist(p[0], p[1], 1500.0)
            dists[kind].append((d, each))
            r[0] += each
            r[1] += each if d <= HIT else 0.0
            if in_ring(p):
                r[3] += each
                r[4] += each if d <= HIT else 0.0
        why[kind][reason] += inside
        if pts:
            length = sum(math.dist(pts[i], pts[i + 1]) for i in range(len(pts) - 1))
            if inside > 0:
                ratio[kind].append((length / max(1.0, math.dist(pa, pb)), inside))
        way = st
        if reason == 'road':
            way = line(pa, pts[0]) + along(pts) + line(pts[-1], pb)
        shown = h / len(way)
        for p in way:
            if in_box(p) and on_road(p):
                r[2] += shown
                if in_ring(p):
                    r[5] += shown
        new = proposed(g, st, pa, pb, kind, near, in_box)
        if new:
            way2 = along(new)
            if near(pa) is not None:
                way2 = line(pa, new[0]) + way2
            if near(pb) is not None:
                way2 = way2 + line(new[-1], pb)
            # a trip that leaves the box is out on this stretch for the time its way inside takes
            share = min(1.0, len([p for p in st if in_box(p)]) / len(st)) if near(pa) is None or near(pb) is None else 1.0
            for p in way2:
                if in_box(p) and on_road(p):
                    r[6] += h * share / len(way2) if in_ring(p) else 0.0
                    if in_ring(p):
                        load[(int(p[0] // 100), int(p[1] // 100))] += h * share / len(way2)
        else:
            for p in st:
                if in_ring(p) and on_road(p):
                    r[6] += each
    for kind in sorted(ph, key=lambda k: -ph[k][0]):
        r = ph[kind]
        total = sum(why[kind].values()) or 1.0
        say('')
        say(f'## {kind}: {r[0]:.1f} parties out in the box at any moment, {r[3]:.2f} within {a.radius / 1000:g} km of {a.at}')
        say('by the rule: ' + '; '.join(f'{k} {100 * v / total:.0f} %' for k, v in why[kind].most_common() if v > 0))
        if r[0] > 0:
            say(f'straight walkers: median {quantile(dists[kind], 0.5):.0f} m from a road (p75 {quantile(dists[kind], 0.75):.0f}), '
                f'{100 * r[1] / r[0]:.0f} % of their time within {HIT:.0f} m; by the rule {100 * r[2] / r[0]:.0f} %')
            say(f'near {a.at}, within {HIT:.0f} m of a road at any moment: straight {r[4]:.2f}, by the rule {r[5]:.2f}, '
                f'by the proposed rule {r[6]:.2f}')
        if ratio[kind]:
            say('road length / straight line, quartiles and p90: ' + ', '.join(f'{quantile(ratio[kind], q):.2f}' for q in (0.25, 0.5, 0.75, 0.9)))
    tot = [sum(ph[k][i] for k in ph) for i in range(7)]
    road_m = sum(STEP for _, _, _, pts, _ in g.segs for p in along(pts) if in_ring(p))
    say('')
    say(f'## What a rider meets: {road_m / 1000:.1f} km of road within {a.radius / 1000:g} km of {a.at}')
    for name, v in (('straight (no road rule)', tot[4]), ('by the rule', tot[5]), ('by the proposed rule (join from 400 m, ride out of the window)', tot[6])):
        lam = v / max(1.0, road_m)
        gap = 1.0 / (lam * 8.0) if lam > 0 else float('inf')
        say(f'- {name}: {v:.2f} parties on the road at any moment; riding those roads at 8 m/s, one every {gap:.0f} s on average')
    say('')
    say(f'## The busiest road within {a.radius / 1000:g} km of {a.at}, by the proposed rule (100 m cells)')
    top = sorted(load.values(), reverse=True)
    for km in (2, 5, 10):
        part = top[:km * 10]
        lam = sum(part) / max(1.0, len(part) * 100.0)
        say(f'- the busiest {km} km: {sum(part):.2f} parties at any moment; one every {1 / (lam * 8.0) if lam > 0 else float("inf"):.0f} s at 8 m/s')
    text = '\n'.join(out) + '\n'
    print(text)
    if a.out:
        with open(a.out, 'w', encoding='utf-8', newline='\n') as f:
            f.write(text)


if __name__ == '__main__':
    main()
