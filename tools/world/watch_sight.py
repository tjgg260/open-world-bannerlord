"""R-156 4b: the watch chain by line of sight (builder flag --watch-sight, off by default).

The user, 12-02: "Don't cut watchtowers etc just make them make sense". A watchtower or beacon is there to pass a warning: it
must see the road, ford or border it watches, and it must see the next station towards its castle or town (or the walls
themselves), so its fire or horn is seen there. Today the game links each station to the nearest station of the same owner
within 3.5 km (BeaconChain.Build), whatever stands between them.

This finds, on the coarse ground the engine draws (own_yards.coarse_tri), for each station (wilderness sites of kind tower,
beacon or fort):

  sees_owner   a clear line from the station's top (TOP by template, else by kind) to its owner's walls (WALLS by kind) at
               the owner's centre or gate (either will do), within SEE m
  next         the station's next hop: 'owner' when it sees its owner; else the same-owner station it sees, within SEE m,
               on the shortest seen path to the owner (Dijkstra over the sight graph); '' when no seen path reaches the
               owner (a blind station: it lights, but its warning goes no further by fire)
  hops, path   the number of fires to the owner and the path's length (m)
  watch_m      the length of road (native_roads, window metres) within THREAT m of the station that its top sees

and writes watch_chain_<scene>.tsv beside the wilderness sites; BeaconChain reads it with beacon_chain_sight=1. A blind
station is a finding for the siting step (R-156 item 4b-later): a beacon on a crest that links it, held until LAND_MODEL.md.

Every rule is a cause (a fire must be seen); nothing is a count. Owners outside the window are judged by their stations
only ('owner_out')."""
import heapq
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # (python -I leaves the script's folder off the path)
import own_yards  # noqa: E402

TAB, NL = '\t', '\n'
SEE = 8000.0            # m: a signal fire by night or its smoke by day, read from the next station (a clear day)
THREAT = 2500.0         # m: BeaconChain.Threat, how near an army lights a station
STEP = 6.0              # m between sight-line samples (the coarse quad is ~12.7 m)
CLEAR = 1.0             # m the line must pass over the ground
EARTH_R = 6.371e6 / 0.87   # refraction-corrected earth radius for the drop over distance (0.87: standard refraction)
KINDS = ('tower', 'beacon', 'fort')
TOP = dict(crag_tower=10.0, burgus_tower=12.0, timber_tower_mound=11.0, timber_tower=9.0, shore_tower=10.0, ribat_tower=12.0,
           wooden_lookout=8.0, road_watch=8.0, signal_fire=4.0, motte_and_bailey=9.0)
TOP_KIND = dict(tower=10.0, beacon=4.0, fort=6.0)
WALLS = dict(castle=16.0, town=12.0, village=4.0)


def _lines(path):
    with open(path, encoding='utf-8') as fh:
        return fh.read().splitlines()


def read_sites(path):
    out = []
    for l in _lines(path):
        if not l or l.startswith('#'):
            continue
        f = l.split(TAB)
        if len(f) < 11 or f[1] not in KINDS:
            continue
        out.append(dict(id=f[0], kind=f[1], owner=f[3], x=float(f[4]), y=float(f[5]), template=f[10]))
    return out


def read_settlements(path):
    out = {}
    for l in _lines(path):
        f = l.split(TAB)
        if len(f) < 6:
            continue
        out[f[0]] = dict(kind=f[1], at=(float(f[2]), float(f[3])), gate=(float(f[4]), float(f[5])))
    return out


def read_roads(path):
    lines = []
    for l in _lines(path):
        pts = [tuple(float(v) for v in p.split(',')) for p in l.split() if ',' in p]
        if len(pts) > 1:
            lines.append(np.asarray(pts, np.float64))
    return lines


class Ground:
    def __init__(self, H, sp):
        self.H, self.sp = np.asarray(H, np.float64), float(sp)

    @staticmethod
    def load(npy):
        A = np.load(npy)
        return Ground(A[0], A[1, 0, 0])

    def at(self, X, Y):
        return own_yards.coarse_tri(self.H, self.sp, X, Y)

    def inside(self, x, y):
        ny, nx = self.H.shape
        return 0.0 <= x <= (nx - 1) * self.sp and 0.0 <= y <= (ny - 1) * self.sp


def top_of(site):
    return TOP.get(site['template'], TOP_KIND.get(site['kind'], 6.0))


def sees(g, a, ha, b, hb):
    """A clear line from a (x, y) at ha m over its ground to b at hb m over its ground: every sample between stands CLEAR m
    under the line (earth drop included)."""
    (ax, ay), (bx, by) = a, b
    d = math.hypot(bx - ax, by - ay)
    if d < 1.0:
        return True
    za = float(g.at(np.array([ax]), np.array([ay]))[0]) + ha
    zb = float(g.at(np.array([bx]), np.array([by]))[0]) + hb
    n = max(int(d / STEP), 2)
    t = np.linspace(0.0, 1.0, n + 1)[1:-1]
    X, Y = ax + (bx - ax) * t, ay + (by - ay) * t
    s = t * d
    line = za + (zb - za) * t - s * (d - s) / (2.0 * EARTH_R)
    return bool((g.at(X, Y) < line - CLEAR).all())


def chain(g, sites, settlements, see=SEE):
    """{site id: row} for every station (module doc)."""
    rows = {}
    by_owner = {}
    for s in sites:
        by_owner.setdefault(s['owner'], []).append(s)
    for owner, ss in by_owner.items():
        o = settlements.get(owner)
        hw = WALLS.get(o['kind'], 8.0) if o else 0.0
        targets = [o['at'], o['gate']] if o else []
        seen_owner = {}
        for s in ss:
            p = (s['x'], s['y'])
            ok = any(math.hypot(t[0] - p[0], t[1] - p[1]) <= see and sees(g, p, top_of(s), t, hw) for t in targets)
            seen_owner[s['id']] = ok
        # the sight graph between this owner's stations
        edges = {s['id']: [] for s in ss}
        for i, a in enumerate(ss):
            for b in ss[i + 1:]:
                d = math.hypot(a['x'] - b['x'], a['y'] - b['y'])
                if d <= see and sees(g, (a['x'], a['y']), top_of(a), (b['x'], b['y']), top_of(b)):
                    edges[a['id']].append((b['id'], d))
                    edges[b['id']].append((a['id'], d))
        # Dijkstra from the owner: dist to the owner through the stations that see it
        dist, nxt, hops = {}, {}, {}
        heap = []
        for s in ss:
            if seen_owner[s['id']]:
                d0 = min(math.hypot(t[0] - s['x'], t[1] - s['y']) for t in targets)
                dist[s['id']], nxt[s['id']], hops[s['id']] = d0, 'owner', 1
                heapq.heappush(heap, (d0, s['id']))
        done = set()
        while heap:
            d, u = heapq.heappop(heap)
            if u in done:
                continue
            done.add(u)
            for v, w in edges[u]:
                if v not in dist or d + w < dist[v] - 1e-6:
                    dist[v], nxt[v], hops[v] = d + w, u, hops[u] + 1
                    heapq.heappush(heap, (d + w, v))
        for s in ss:
            sid = s['id']
            rows[sid] = dict(id=sid, owner=owner, kind=s['kind'], x=s['x'], y=s['y'], sees_owner=int(seen_owner[sid]),
                             next=nxt.get(sid, ''), hops=hops.get(sid, 0), path=dist.get(sid, 0.0),
                             owner_out=int(o is None), links=len(edges[sid]))
    return rows


def watch_m(g, site, roads, threat=THREAT, step=25.0):
    """Metres of road within threat m of the station that its top sees (a road's eye at 2 m: a rider)."""
    p, h, tot = (site['x'], site['y']), top_of(site), 0.0
    for L in roads:
        seg = np.hypot(*np.diff(L, axis=0).T)
        for (a, b), sl in zip(zip(L[:-1], L[1:]), seg):
            n = max(int(sl / step), 1)
            for k in range(n):
                q = a + (b - a) * ((k + 0.5) / n)
                if math.hypot(q[0] - p[0], q[1] - p[1]) <= threat and sees(g, p, h, (q[0], q[1]), 2.0):
                    tot += sl / n
    return tot


def write(path, rows):
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# R-156 4b watch chain by line of sight (watch_sight.py); next: owner | station id | blank (blind)' + NL)
        fh.write(TAB.join(('id', 'owner', 'kind', 'sees_owner', 'next', 'hops', 'path_m', 'watch_m', 'owner_out')) + NL)
        for r in sorted(rows.values(), key=lambda r: (r['owner'], r['id'])):
            fh.write(TAB.join((r['id'], r['owner'], r['kind'], str(r['sees_owner']), r['next'], str(r['hops']),
                               f"{r['path']:.0f}", f"{r.get('watch', 0.0):.0f}", str(r['owner_out']))) + NL)


def census(rows):
    n = len(rows)
    blind = [r['id'] for r in rows.values() if not r['next'] and not r['owner_out']]
    direct = sum(1 for r in rows.values() if r['next'] == 'owner')
    out = sum(1 for r in rows.values() if r['owner_out'])
    no_watch = [r['id'] for r in rows.values() if r.get('watch', 0.0) < 1.0]
    return (f'watch sight (R-156 4b): {n} stations; {direct} see their owner, {n - direct - len(blind) - out} pass through a '
            f'station, {len(blind)} blind ({", ".join(blind[:8])}), {out} with the owner outside the window; '
            f'{len(no_watch)} see no road within {THREAT:.0f} m ({", ".join(no_watch[:8])})')


def run(module_dir, scene, log=print, ground=None):
    """ground: (H, sp) the builder's final coarse heights; None reads the plan's terrain_coarse_plan_<scene>.npy."""
    p = lambda n: os.path.join(module_dir, f'{n}_{scene}.{"npy" if n == "terrain_coarse_plan" else "tsv"}')
    g = Ground(*ground) if ground is not None else Ground.load(p('terrain_coarse_plan'))
    sites = read_sites(p('wilderness_sites'))
    rows = chain(g, sites, read_settlements(p('native_settlements')))
    roads = read_roads(p('native_roads')) if os.path.exists(p('native_roads')) else []
    for s in sites:
        rows[s['id']]['watch'] = watch_m(g, s, roads)
    write(p('watch_chain'), rows)
    log(census(rows))
    return rows


if __name__ == '__main__':
    import sys
    run(sys.argv[1], sys.argv[2])
