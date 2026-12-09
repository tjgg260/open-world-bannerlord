"""How often a rider between two neighbouring towns passes something to do (GOAL_OPEN_WORLD section 3), from the world data
only: for each town and its two nearest towns by road, the game's road route, and what stands within reach of it. No game
run; it measures what is placed, not whether it works.

    python -I route_density.py <module dir> [world] [reach metres]

Things rolled in play aren't counted: the roadside director, wildlife, herb patches, fishing pitches.

What counts is what's really built (S5, tools/design/COUNTRYSIDE_STATUS.md): custom_assets, not the wilderness rows, of which only
90 of the 134 ruins, shielings and hermitages stand. Fences, milestones and tents are kept clear of, not stops. A settlement
counts within SETTLEMENT_REACH (at 400 m a rider is at the settlement).

Wayside finds (src/Gameplay/Alive/Wayside.cs, alive_wayside) are planned here by the same rule as Wayside.Plan. The roads as a
graph sampled every STEP metres; a stop in reach makes a sample distance 0; farthest first, a find goes at the sample farthest
along the roads from any stop, until none is farther than RADIUS. Then each town's road to its two nearest towns is walked,
and where GAP_MAX metres pass with nothing in reach (a stop down a side road doesn't show from this one) another goes there.
Finds keep clear of road nodes and of anything built. Water and steep ground are only known in the game, which tries the other
side and a little along, then drops the find: `wayside:` lines log those.
"""
import heapq
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

mod = sys.argv[1]
world = sys.argv[2] if len(sys.argv) > 2 else 'cwe_naval_full'
REACH = float(sys.argv[3]) if len(sys.argv) > 3 else 150.0   # a rider sees it and turns aside
SPEED = 8.0                # m/s: a native horse at a canter
SETTLEMENT_REACH = 400.0
RADIUS = float(os.environ.get('WAYSIDE_RADIUS', 800))
GAP_MAX = float(os.environ.get('WAYSIDE_GAP', 1000))
# alive_wayside_told_cover (default 1, Wayside.GapTold / TellReach / SettlementClear): on the town roads only what a rider is
# told of covers a stretch (a find or a shrine he passes), a find every GAP_TOLD m, a gate as half a gap, none on a settlement's ground.
TOLD_COVER = os.environ.get('WAYSIDE_TOLD_COVER', '1') != '0'
GAP_TOLD = 700.0
TELL_REACH = 20.0
SETTLEMENT_CLEAR = 260.0
HINT = 30.0               # Wayside.HintMetres: a rider is told within this of a find (14 m off the road) or a shrine
STEP = 50.0
CLEAR_NODE = 20.0
CLEAR_BUILT = 30.0
FACTOR = {1: 1.20, 2: 1.12, 3: 1.06}   # RoadNetwork.SpeedFactor: the game's routes are by travel time

STOPS = ('cwe_inn', 'cwe_alehouse', 'cwe_relay', 'cwe_trading_post', 'cwe_toll_booth', 'cwe_well_station', 'cwe_watchtower', 'cwe_timber_keep', 'cwe_motte')
SHRINES = ('cwe_wayside_cross', 'cwe_idol', 'cwe_runestone', 'cwe_ovoo', 'cwe_standing_stone', 'cwe_chapel', 'cwe_zawiya')
WORKINGS = ('cwe_charcoal_clamp', 'cwe_mine_mouth', 'cwe_salt_pans', 'cwe_olive_press', 'cwe_watermill', 'cwe_animal_mill', 'cwe_windmill')
FAR = {'village', 'castle', 'town'}


def tsv(name):
    with open(os.path.join(mod, f'{name}_{world}.tsv'), encoding='utf-8') as f:
        return [l.rstrip('\n').split('\t') for l in f if l.strip() and not l.startswith('#')]


def named(name, names):
    return any(name == n or name.startswith(n + '_') for n in names)


def grid_of(points):
    g = {}
    for q in points:
        g.setdefault((int(q[0] // 400), int(q[1] // 400)), []).append(q)
    return g


def within(g, q, r):
    cx, cy = int(q[0] // 400), int(q[1] // 400)
    return any(math.dist(q, o) <= r for x in (cx - 1, cx, cx + 1) for y in (cy - 1, cy, cy + 1) for o in g.get((x, y), ()))


# ------------------------------------------------------------------ the road graph and its routes
nodes = {}
gate = {}
for r in tsv('native_road_nodes'):
    nodes[int(r[0])] = (float(r[2]), float(r[3]))
    if r[1].startswith('gate:town_') and not r[1].endswith('_port'):
        gate[r[1][5:]] = int(r[0])
adj = {}
segments = []
for r in tsv('native_road_graph'):
    pts = [tuple(map(float, p.split(','))) for p in r[7].split()]
    segments.append(pts)
    if 'ferry' in r[4]:
        continue
    length = sum(math.dist(a, b) for a, b in zip(pts, pts[1:]))
    a, b = int(r[5]), int(r[6])
    cost = length / FACTOR.get(int(r[1][1:]) if r[1][1:].isdigit() else 0, 1.0)
    adj.setdefault(a, []).append((b, cost, pts))
    adj.setdefault(b, []).append((a, cost, pts[::-1]))


def route(a, b):
    dist, prev = {a: 0.0}, {}
    heap = [(0.0, a)]
    while heap:
        d, u = heapq.heappop(heap)
        if u == b:
            break
        if d > dist[u]:
            continue
        for v, l, pts in adj.get(u, ()):
            if d + l < dist.get(v, 1e18):
                dist[v] = d + l
                prev[v] = (u, pts)
                heapq.heappush(heap, (d + l, v))
    if b not in prev:
        return None
    out = []
    u = b
    while u != a:
        p, pts = prev[u]
        out = pts + out
        u = p
    return out


pairs = set()
for t in sorted(gate):
    for o in sorted((x for x in gate if x != t), key=lambda x: math.dist(nodes[gate[t]], nodes[gate[x]]))[:2]:
        pairs.add(tuple(sorted((t, o))))
routes = [(a, b, route(gate[a], gate[b])) for a, b in sorted(pairs)]
routes = [r for r in routes if r[2]]

# ------------------------------------------------------------------ what stands
sites = {}
built = []
for r in tsv('custom_assets'):
    q = (float(r[1]), float(r[2]))
    built.append(q)
    k = 'stop' if named(r[0], STOPS) else 'shrine' if named(r[0], SHRINES) else 'working' if named(r[0], WORKINGS) else None
    if k:
        sites.setdefault(k, []).append(q)
for r in tsv('native_settlements'):
    if r[1] in ('village', 'hideout', 'castle', 'town'):
        sites.setdefault(r[1], []).append((float(r[2]), float(r[3])))
for r in tsv('native_worksites'):
    if r[0] in ('field', 'pasture'):
        continue   # R-122's furlong rows are land, not buildings (S5, 2026-11-22); Wayside.cs skips them too
    q = (float(r[1]), float(r[2]))
    sites.setdefault('worksite', []).append(q)
    built.append(q)


# ------------------------------------------------------------------ the wayside finds
def plan_finds():
    stops = grid_of(sites.get('stop', []) + sites.get('shrine', []))
    towns = grid_of(sites.get('village', []) + sites.get('castle', []) + sites.get('town', []))
    built_g = grid_of(built)
    junctions = grid_of(nodes.values())

    def in_stop(q):
        return within(stops, q, REACH) or within(towns, q, SETTLEMENT_REACH)

    def clear_of(q):
        return not within(junctions, q, CLEAR_NODE) and not within(built_g, q, CLEAR_BUILT)

    index, pos, links = {}, [], []

    def node(q):
        k = (round(q[0], 1), round(q[1], 1))
        if k not in index:
            index[k] = len(pos)
            pos.append(q)
            links.append([])
        return index[k]
    for pts in segments:
        prev, since = None, 0.0
        for i, q in enumerate(pts):
            if i:
                since += math.dist(pts[i - 1], q)
            if i == 0 or i == len(pts) - 1 or since >= STEP:
                n = node(q)
                if prev is not None and prev != n:
                    links[n].append((prev, since))
                    links[prev].append((n, since))
                prev, since = n, 0.0
    dist = [1e18] * len(pos)
    heap = [(0.0, i) for i, q in enumerate(pos) if in_stop(q)]
    for _, i in heap:
        dist[i] = 0.0
    heapq.heapify(heap)
    ok = [clear_of(q) for q in pos]

    def relax():
        while heap:
            d, u = heapq.heappop(heap)
            if d > dist[u]:
                continue
            for v, l in links[u]:
                if d + l < dist[v]:
                    dist[v] = d + l
                    heapq.heappush(heap, (d + l, v))
    relax()
    finds = []

    def choose(i):
        finds.append(pos[i])
        dist[i] = 0.0
        heap.append((0.0, i))
        heapq.heapify(heap)
        relax()
    while True:
        far = max(range(len(pos)), key=lambda i: dist[i] if ok[i] and dist[i] < 1e17 else -1.0)
        if dist[far] <= RADIUS or dist[far] >= 1e17 or not ok[far]:
            break
        choose(far)
    for i in range(len(pos)):   # a road with no stop on its part of the graph
        if ok[i] and dist[i] >= 1e17:
            choose(i)
    pass1 = len(finds)
    found = grid_of(finds)
    shrine_g = grid_of(sites.get('shrine', []))
    gap_max = GAP_TOLD if TOLD_COVER else GAP_MAX

    def covered(q):
        if TOLD_COVER:
            return within(found, q, TELL_REACH) or within(shrine_g, q, TELL_REACH)
        return in_stop(q) or within(found, q, REACH)

    def fits(q):
        return clear_of(q) and (not TOLD_COVER or not within(towns, q, SETTLEMENT_CLEAR))

    def put(q):
        finds.append(q)
        found.setdefault((int(q[0] // 400), int(q[1] // 400)), []).append(q)

    for _, _, pts in routes:
        run = gap_max / 2 if TOLD_COVER else 0.0
        last_fit, since_fit = None, 0.0   # told cover: the last point a find fits, and the road since it
        for i in range(1, len(pts)):
            step = math.dist(pts[i - 1], pts[i])
            run += step
            since_fit += step
            q = pts[i]
            if covered(q):
                run, last_fit = 0.0, None
            elif TOLD_COVER and within(towns, q, SETTLEMENT_CLEAR):
                # A settlement's ground ahead: a find at its edge if the gap is half gone, or the ground would add to it.
                if run >= gap_max / 2 and last_fit is not None:
                    put(last_fit)
                    run, last_fit = since_fit, None
            elif run >= gap_max and fits(q):
                put(q)
                run, last_fit = 0.0, None
            elif fits(q):
                last_fit, since_fit = q, 0.0
    print(f'wayside finds: {len(finds)} ({pass1} by road distance within {RADIUS:.0f} m, {len(finds) - pass1} on the town roads with a gap of {gap_max:.0f} m{" (told cover)" if TOLD_COVER else ""})')
    return finds


sites['wayside'] = plan_finds()


def tale_share():
    # Wayside.Plan's rule: the find's kind from its position, and a tale (ModuleData/cwe_wayside_tales.xml) on enough of them.
    def i32(v):
        return (v + 2 ** 31) % 2 ** 32 - 2 ** 31
    kinds = ('berries', 'camp', 'cart', 'trough', 'berries', 'camp')
    plan = [(kinds[(i32(i32(int(q[0]) * 73856093) ^ i32(int(q[1]) * 19349663)) & 0x7fffffff) % len(kinds)], q) for q in sites['wayside']]
    plan += [('shrine', q) for q in sites.get('shrine', [])]

    def fnv(s):
        h = 2166136261
        for c in s:
            h = ((h ^ ord(c)) * 16777619) % 2 ** 32
        return h

    # Wayside.Plan and TaleBook.Pick: a land's own tales get their finds first, then the least given of those that fit. A settlement's
    # culture from its native id (village_B1_1, castle_village_A1_2): the game reads Settlement.Culture.
    letters = {'E': 'empire', 'V': 'vlandia', 'S': 'sturgia', 'A': 'aserai', 'B': 'battania', 'K': 'khuzait', 'N': 'nord'}
    villages = []
    for r in tsv('native_settlements'):
        if r[1] == 'village':
            m = re.search(r'_([A-Z])', r[0])
            villages.append(((float(r[2]), float(r[3])), letters.get(m.group(1)) if m else None))
    book = ET.parse(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', 'CalradiaWorldEngine', 'ModuleData', 'cwe_wayside_tales.xml')).getroot().findall('tale')
    told = {t.get('id'): 0 for t in book}
    finds = [(k, f'w_{int(q[0])}_{int(q[1])}', min(villages, key=lambda v: math.dist(v[0], q))[1] if villages else None) for k, q in plan]
    tale_of = {}
    for t in sorted((t for t in book if t.get('culture')), key=lambda t: t.get('id')):
        fit = [f for f in finds if f[1] not in tale_of and f[0] in t.get('find').split(',') and f[2] in t.get('culture').split(',')]
        for f in sorted(fit, key=lambda f: fnv(f[1] + t.get('id')))[:3]:
            tale_of[f[1]] = t.get('id')
            told[t.get('id')] += 1
    tales = seen = 0
    for k, fid, land in finds:
        seen += 1
        if fid in tale_of:
            tales += 1
            continue
        if tales >= seen * 0.3:
            continue
        fit = [t for t in book if k in t.get('find').split(',') and (not t.get('culture') or land in t.get('culture').split(','))]
        if not fit:
            continue
        best = min(fit, key=lambda t: (told[t.get('id')] * (0.5 if t.get('culture') else 1), fnv(fid + t.get('id'))))
        tale_of[fid] = best.get('id')
        told[best.get('id')] += 1
        tales += 1
    print(f'tale finds: {tales} of {len(plan)} ({tales / max(1, len(plan)) * 100:.0f} %), counting every builder shrine (the game skips those Places already has)')
    print('  by tale: ' + ', '.join(f'{n} {t}' for t, n in sorted(told.items(), key=lambda kv: -kv[1])))
    for t, n in told.items():
        if n == 0:
            print(f'  NO FIND for tale {t}: the plan never gives it one, so it can only come by rotation, if at all')


tale_share()

# ------------------------------------------------------------------ the measure
GROUPS = {
    'built stops: inns, relays, trading posts, tolls, wells, towers, keeps': {'stop'},
    '+ shrines (usable with alive_wayside)': {'stop', 'shrine'},
    '+ villages, castles and towns': {'stop', 'shrine', 'village', 'castle', 'town'},
    '+ workings and work sites (scenery)': {'stop', 'shrine', 'village', 'castle', 'town', 'worksite', 'working'},
    'hideouts (40 of 99 occupied at start)': {'hideout'},
    'the bar: stops, shrines, settlements + wayside finds': {'stop', 'shrine', 'village', 'castle', 'town', 'wayside'},
}
grid = {}
for k, points in sites.items():
    for q in points:
        grid.setdefault((int(q[0] // 400), int(q[1] // 400)), []).append((k, q))


def near(p):
    cx, cy = int(p[0] // 400), int(p[1] // 400)
    for x in (cx - 1, cx, cx + 1):
        for y in (cy - 1, cy, cy + 1):
            for k, q in grid.get((x, y), ()):
                if math.dist(p, q) <= (SETTLEMENT_REACH if k in FAR else REACH):
                    yield k, q


print(f'{len(gate)} town gates, {len(pairs)} neighbouring pairs, {len(routes)} joined by road')
lens = sorted(sum(math.dist(p, q) for p, q in zip(r[2], r[2][1:])) for r in routes)
print(f'route length: median {lens[len(lens) // 2] / 1000:.1f} km, longest {lens[-1] / 1000:.1f} km; at {SPEED:.0f} m/s median {lens[len(lens) // 2] / SPEED / 60:.0f} min')
# The gap is the empty stretch: riding with nothing in reach. (From one thing's first sighting to the next's would count riding
# past a village, 800 m in reach, as empty: that figure is the second one, "entry to entry".)
m = lambda g: g / SPEED / 60
for name, kinds in GROUPS.items():
    empty, entry, counts, worst_of = [], [], [], []
    for a, b, pts in routes:
        s, run, last = 0.0, 0.0, 0.0
        seen = set()
        here = []
        for p, q in zip(pts, pts[1:]):
            d = math.dist(p, q)
            s += d
            hit = False
            for k, site in near(q):
                if k in kinds:
                    hit = True
                    if site not in seen:
                        seen.add(site)
                        entry.append(s - last)
                        last = s
            if hit:
                if run > 0:
                    here.append(run)
                run = 0.0
            else:
                run += d
        here.append(run)
        entry.append(s - last)
        empty += here
        worst_of.append(max(here))
        counts.append(len(seen))
    empty.sort()
    entry.sort()
    counts.sort()
    print(f'{name}: per route median {counts[len(counts) // 2]} (none on {sum(1 for c in counts if c == 0)} of {len(counts)}); '
          f'empty stretch median {m(empty[len(empty) // 2]):.1f} min, p90 {m(empty[int(len(empty) * .9)]):.1f}, worst {m(empty[-1]):.1f}; '
          f'routes with one over 3 min {sum(1 for g in worst_of if m(g) > 3)} of {len(counts)}; '
          f'entry to entry median {m(entry[len(entry) // 2]):.1f}, worst {m(entry[-1]):.1f}')

# What play:things_road counts: the stretch between things a rider is told of (Wayside.Tend: a find or a shrine within HINT
# of him), gate to gate on each route, finds 14 m off their road point. Settlements and inns aren't told.
gaps, worst_of = [], []
told_g = grid_of(sites['wayside'] + sites.get('shrine', []))
for a, b, pts in routes:
    s_, last, here = 0.0, 0.0, []
    for p, q in zip(pts, pts[1:]):
        s_ += math.dist(p, q)
        if within(told_g, q, HINT - 10.0) and s_ - last > 2 * HINT:
            here.append(s_ - last)
            last = s_
    here.append(s_ - last)
    gaps += here
    worst_of.append(max(here))
gaps.sort()
print(f'told to a rider (finds + shrines within {HINT - 10:.0f} m of the road): gap median {m(gaps[len(gaps) // 2]):.1f} min, p90 {m(gaps[int(len(gaps) * .9)]):.1f}, '
      f'worst {m(gaps[-1]):.1f}; routes with one over 3 min {sum(1 for g in worst_of if m(g) > 3)} of {len(worst_of)}')
