"""Every road out of a town a player would take, as one table (R-125, tools/design/LIVING_LAND.md section 11; the relay, 2026-11-23: the 60-90 s bar is judged on
every road, R1 included; a thin road is a question for the model or the traffic, never a reason to change road).

    python -I road_table.py <land_places.tsv> <module dir> <scene> --from town_V1 [--trips land_trips.tsv] [--valley 1046,2115,5283,7467] [--md out.md]

For each road (by travel time, to each settlement within --reach, and the R1 loop):
  km, minutes at 8 m/s (a canter: the ride harness's and the R1 bar's pace)
  places    the land's places within 60 m of the road that a rider sees (a lonely stretch is natural ground, and boundary stones and gallows are cut from the
            valley: not counted), and the houses, crosses and farms among them; stretches are counted apart
  people    people of an event who stand there on an average ride, as if every building stood (share of the time, hours, arbiter's spacing); robbed is
            not counted: it needs a real robbery near
  parties   the campaign's own parties met, from S5's trips (src=campaign) at the run's journeys a day on each segment: Poisson rate x length; it needs
            the parties to keep to the roads (army-movement-build's rule)
  every     one place, person or party every so many seconds, on average
  gap       the longest stretch with no place within 60 m and no person of an event (the rider sees only land there), minutes; parties aren't in it (they move)
  passed    villages, castles and towns the road passes: within 60 m of their edge (their footprint's radius from the settlement's own row), the one set out from left out
  work      the gangs at work within 150 m of the road, at 08:00, 12:00 and 17:00 of the chosen days (--work-days, S5's land_work_window.tsv), on average
  gap+work  the gap+sett gap when work within 150 m also counts; w/o sett: the gap with places and work only, no event people and no settlements (as S5 counts it)
  gap+sett  the same gap when a settlement that is passed or plainly in view also counts: a village within 250 m, a castle or town within 600 m of its edge
            (straight line; no terrain check here, and S5 measured a town or castle in sight from 90 of 101 points of R1, so this is a lower limit on what is seen)
The bar: one thing every 60-90 s and no gap over 150 s. A road that misses is THIN, and what it misses is named: a question for the model (S5: no place, a gap), or
for traffic (army-movement-build: no parties, where the places are there). A measure only: it places nothing.
"""
import argparse
import collections
import importlib.util
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


rm = load('rm', os.path.join(HERE, 'ride_meetings.py'))
clp = load('clp', os.path.join(HERE, '..', '..', 'check_land_points.py'))
PACE = 8.0
DAY_REAL_S = 2796.0       # real seconds a campaign day takes at the shipped pace (46.6 min)
PARTY_MPS = 2.1           # a party's own pace in real metres a second (campaign speed ~5 a day-hour x 50 m an hour over that)
NEAR = 60.0
UNSEEN = {'lurk', 'boundary_stone', 'gallows'}
IN_VIEW = {'village': 250.0, 'castle': 600.0, 'town': 600.0}
WORK_M = 150.0
WORK_HOURS = (8.0, 12.0, 17.0)
BAR_S, BAR_GAP_S = 90.0, 150.0


def gather_flow(trips, src='campaign'):
    """Journeys a day by road segment id (r<n>)."""
    flow = collections.Counter()
    for t in trips:
        if t.get('src') != src:
            continue
        try:
            n = float(t.get('per_day', ''))
        except ValueError:
            continue
        for pid in (t.get('path_ids') or '').split(';'):
            if pid.startswith('r') and pid[1:].isdigit():
                flow[int(pid[1:])] += n
    return flow


def route_with_ids(nodes, adj_ids, a, b):
    """Edges (segment id, metres, polyline) from a to b by travel time, or None."""
    import heapq
    dist, prev, heap = {a: 0.0}, {}, [(0.0, a)]
    while heap:
        d, n = heapq.heappop(heap)
        if n == b:
            break
        if d > dist.get(n, math.inf):
            continue
        for to, cost, length, sid, pts in adj_ids[n]:
            nd = d + cost
            if nd < dist.get(to, math.inf):
                dist[to] = nd
                prev[to] = (n, sid, length, pts)
                heapq.heappush(heap, (nd, to))
    if b not in dist:
        return None
    legs, n = [], b
    while n != a:
        n, sid, length, pts = prev[n]
        legs.append((sid, length, pts))
    return legs[::-1]


def graph_ids(module, scene, ox, oy):
    factor = {1: 1.20, 2: 1.12, 3: 1.06}
    nodes, adj = {}, collections.defaultdict(list)
    for ln in rm.rows(os.path.join(module, f'native_road_nodes_{scene}.tsv')):
        f = ln.split('\t')
        if len(f) >= 4:
            nodes[int(f[0])] = (float(f[2]) - ox, float(f[3]) - oy, f[1][5:] if f[1].startswith('gate:') else None)
    for ln in rm.rows(os.path.join(module, f'native_road_graph_{scene}.tsv')):
        f = ln.split('\t')
        if len(f) < 8 or not f[1].startswith('T'):
            continue
        a, b, tier = int(f[5]), int(f[6]), int(f[1][1:])
        pts = [(float(p.split(',')[0]) - ox, float(p.split(',')[1]) - oy) for p in f[7].split()]
        if len(pts) < 2 or a not in nodes or b not in nodes:
            continue
        length = sum(math.dist(p, q) for p, q in zip(pts, pts[1:]))
        cost = length / factor.get(tier, 1.0)
        adj[a].append((b, cost, length, int(f[0]), pts))
        adj[b].append((a, cost, length, int(f[0]), pts[::-1]))
    return nodes, adj


def read_settlements(path):
    """(id, kind, x, y, radius) of every town, castle and village in a scene's settlement table: the radius is column 8 (the footprint's), or 100 m."""
    out = []
    for ln in open(path, encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if ln.startswith('#') or len(f) < 6 or f[1] not in ('town', 'castle', 'village'):
            continue
        try:
            radius = float(f[7]) if len(f) > 7 and f[7] else 100.0
            out.append((f[0], f[1], float(f[2]), float(f[3]), radius))
        except ValueError:
            continue
    return out


def read_work(path):
    """Rows of land_work_window.tsv as dicts with numbers."""
    out = []
    for r in clp.read(path)[0]:
        try:
            out.append(dict(x=float(r['x']), y=float(r['y']), radius=float(r['radius']), d0=int(float(r['day_from'])), d1=int(float(r['day_to'])),
                            h0=float(r['hour_from']), h1=float(r['hour_to']), people=float(r.get('people') or 0), op=r.get('op', ''), village=r.get('village', '')))
        except (KeyError, ValueError):
            continue
    return out


def work_marks(samples, work, day, hour):
    """For each sample, is a gang at work within 150 m of it then; and how many different gangs are."""
    marks, gangs = [False] * len(samples), set()
    for n, w in enumerate(work):
        if not (w['d0'] <= day <= w['d1'] and w['h0'] <= hour < w['h1']):
            continue
        reach = WORK_M   # (the gang's own place, not its whole field: S5's 150 m)
        for i, (sx, sy, _) in enumerate(samples):
            if abs(sx - w['x']) <= reach and abs(sy - w['y']) <= reach and math.hypot(sx - w['x'], sy - w['y']) <= reach:
                marks[i] = True
                gangs.add(n)
    return marks, gangs


def covered(samples, settlements, skip):
    """For each sample of a ride, is a settlement passed or plainly in view (True), and which are passed within 60 m of their edge."""
    marks, passed = [False] * len(samples), set()
    for sid, kind, x, y, radius in settlements:
        if sid == skip:
            continue
        for i, (sx, sy, _) in enumerate(samples):
            d = math.hypot(sx - x, sy - y) - radius
            if d <= NEAR:
                passed.add(sid)
            if d <= IN_VIEW[kind]:
                marks[i] = True
    return marks, passed


def gap_with_cover(times, total_s, samples, marks):
    """The longest time with neither a thing met nor a settlement in view, from setting out to arriving: what is in view counts at every sample it is in view."""
    return longest_gap(list(times) + [s / PACE for (_, _, s), m in zip(samples, marks) if m], total_s)


def longest_gap(times, total):
    """The longest time with nothing, from setting out to arriving, given when things are met."""
    best, last = 0.0, 0.0
    for t in sorted(times):
        best, last = max(best, t - last), t
    return max(best, total - last)


def passes(samples, x, y, reach):
    """Every time along a ride it comes within reach of a point: the metres along the ride at the nearest of each pass (a road ridden twice passes twice)."""
    out, best, last = [], None, None
    for sx, sy, at in samples:
        d = math.hypot(sx - x, sy - y)
        if d <= reach:
            if best is None or d < best[0]:
                best = (d, at)
            last = at
        elif best is not None and at - last > 30.0:
            out.append(best[1])
            best = None
    if best is not None:
        out.append(best[1])
    return out


def measure(legs, places, events, year, flow, days=10, hours=(7.0, 10.0, 13.0, 16.0, 19.0), settlements=(), skip=None, work=(), work_days=()):
    """The table's row of a road, from its edges."""
    pts = [p for _, _, pl in legs for p in pl]
    samples, total = rm.sample(pts, 10.0)
    ride_s = total / PACE
    near = []
    for r in places:
        near += [(at / PACE, r) for at in passes(samples, float(r['x']), float(r['y']), NEAR)]
    counted = {}
    for _, r in near:
        counted[r['id']] = r
    by = collections.Counter(r['kind'].lower() for r in counted.values())
    seen = [(at, r) for at, r in near if r['kind'].lower() not in UNSEEN]   # (every pass of every place in sight)
    people = []
    for day in range(days):
        for hour in hours:
            rides, _, _, _ = rm.meet_rides(list(counted.values()), events, clp.holds, pts, PACE, 1, (hour + day * 24.0,), year)
            people.append(rides[0])
    told = sum(len(p) for p in people) / len(people)
    # the gap: the rider's own eyes: a place within 60 m, or someone standing by the road (an average ride's people, at their own places)
    gap_s = longest_gap([t for t, _ in seen], ride_s)
    gap_people = sum(longest_gap([t for t, _ in seen] + [t for t, _, _ in p], ride_s) for p in people) / len(people)
    marks, passed = covered(samples, settlements, skip)
    gap_set = sum(gap_with_cover([t for t, _ in seen] + [t for t, _, _ in p], ride_s, samples, marks) for p in people) / len(people)
    gangs, gap_work, gap_alone = 0.0, gap_set, gap_people
    if work and work_days:
        counts, gaps_w, gaps_a = [], [], []
        for day in work_days:
            for hour in WORK_HOURS:
                wm, seen_gangs = work_marks(samples, work, day, hour)
                both = [a or b for a, b in zip(marks, wm)]
                counts.append(len(seen_gangs))
                gaps_a.append(gap_with_cover([t for t, _ in seen], ride_s, samples, wm))
                gaps_w.append(sum(gap_with_cover([t for t, _ in seen] + [t for t, _, _ in p], ride_s, samples, both) for p in people) / len(people))
        gangs, gap_work, gap_alone = sum(counts) / len(counts), sum(gaps_w) / len(gaps_w), sum(gaps_a) / len(gaps_a)
    parties = sum(flow.get(sid, 0.0) * length for sid, length, _ in legs) / (DAY_REAL_S * PARTY_MPS)
    return dict(km=total / 1000.0, minutes=ride_s / 60.0, places=len({r['id'] for _, r in seen}), kinds=by, told=told, parties=parties, gap_min=gap_s / 60.0, gap_people_min=gap_people / 60.0, passed=len(passed), gap_set_min=gap_set / 60.0, gangs=gangs, gap_work_min=gap_work / 60.0, gap_alone_min=gap_alone / 60.0)


def thin(row):
    why = []
    every = row['every']
    if every > BAR_S:
        alone = row['minutes'] * 60.0 / max(0.01, row['places'] + row['told'])
        why.append('S5: too few places and people' if alone > BAR_S and row['parties'] < 1.0 else 'S5: too few places and people' if alone > BAR_S else 'traffic: too few parties')
    if row['gap_work_min'] * 60.0 > BAR_GAP_S:
        why.append(f"S5: {row['gap_work_min']:.1f} min with nothing in view but land")
    return why


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('table')
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--from', dest='town', default='town_V1')
    ap.add_argument('--trips')
    ap.add_argument('--reach', type=float, default=7000.0)
    ap.add_argument('--valley', help='x0,y0,x1,y1 in scene metres: roads are marked inside or outside')
    ap.add_argument('--outside', default='town_V6,town_B5,town_EW1,village_EW1_1,castle_B2', help='the roads out of the valley to keep')
    ap.add_argument('--work', help='land_work_window.tsv')
    ap.add_argument('--work-days', default='22,24', help='days of the year (0 = first of spring; a new campaign opens on Summer 1 = day 21)')
    ap.add_argument('--settlements', help='native_settlements_<scene>.tsv (default: in the module dir)')
    ap.add_argument('--r1', default='town_V1,village_V6_2,village_V1_1,town_V1')
    ap.add_argument('--real-built', action='store_true', help='keep the table own built column (a built world); without it every building is marked as standing')
    ap.add_argument('--md')
    a = ap.parse_args(argv)
    mp = dict(kv.split('=') for kv in rm.rows(os.path.join(a.module, f'native_scene_map_{a.scene}.txt')) if '=' in kv)
    nodes, adj = graph_ids(a.module, a.scene, float(mp['cx0']), float(mp['cy0']))
    places, year = clp.read(a.table)
    for r in places:
        if not a.real_built and r['kind'].lower() not in clp.NATURAL:
            r['built'] = '1'
    places = [r for r in places if r.get('x') and r.get('y')]
    events = [e for e in rm.land_events(os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'ModuleData', 'cwe_land_events.xml')) if 'robbed' not in (e[2] or '')]
    flow = gather_flow(clp.read(a.trips)[0]) if a.trips else {}
    valley = tuple(float(v) for v in a.valley.split(',')) if a.valley else None
    gate = {}
    for n, (x, y, s) in nodes.items():
        if s:
            gate.setdefault(s, (n, x, y))
    if a.town not in gate:
        print(f'no gate for {a.town}')
        return 1
    tx, ty = gate[a.town][1:]
    sett = read_settlements(a.settlements or os.path.join(a.module, f'native_settlements_{a.scene}.tsv'))
    work = read_work(a.work) if a.work else ()
    days = [int(d) for d in a.work_days.split(',')] if a.work else []
    out = []

    def add(name, legs, note=''):
        row = measure(legs, places, events, year, flow, settlements=sett, skip=a.town, work=work, work_days=days)
        row['every'] = row['minutes'] * 60.0 / max(0.01, row['places'] + row['told'] + row['parties'])
        row.update(name=name, note=note)
        row['thin'] = thin(row)
        out.append(row)

    for s, (n, x, y) in sorted(gate.items(), key=lambda kv: math.hypot(kv[1][1] - tx, kv[1][2] - ty)):
        if s == a.town or s.endswith('_port') or math.hypot(x - tx, y - ty) > a.reach:
            continue
        legs = route_with_ids(nodes, adj, gate[a.town][0], n)
        if legs:
            inside = valley is None or (valley[0] <= x <= valley[2] and valley[1] <= y <= valley[3])
            if inside or s in a.outside.split(','):
                add(s, legs, '' if inside else 'OUTSIDE the 6 December valley')
    ids = [s.strip() for s in a.r1.split(',')]
    legs = []
    for s0, s1 in zip(ids, ids[1:]):
        legs += route_with_ids(nodes, adj, gate[s0][0], gate[s1][0]) or []
    if legs:
        add('R1 (' + ', '.join(ids[1:]) + ')', legs, 'the frame line')
    head = ['road from Sargot to', 'km', 'min', 'places', 'of them houses', 'farms', 'crosses', 'stretches', 'people', 'parties', 'every s', 'gap min', 'passed', 'gap+sett min', 'work gangs', 'gap+work min', 'w/o sett', 'thin: whose question']
    lines = ['| ' + ' | '.join(head) + ' |', '|' + '---|' * len(head)]
    for r in sorted(out, key=lambda r: (r['name'].startswith('R1'), r['km'])):
        k = r['kinds']
        farms = k['farmstead'] + k['cottage'] + k['deserted']
        lines.append('| ' + ' | '.join([r['name'] + (f" ({r['note']})" if r['note'] else ''), f"{r['km']:.1f}", f"{r['minutes']:.1f}", str(r['places']), str(k['inn'] + k['alehouse']), str(farms),
                                        str(k['cross']), str(k['lurk']), f"{r['told']:.1f}", f"{r['parties']:.1f}", f"{r['every']:.0f}", f"{r['gap_people_min']:.1f}", str(r['passed']), f"{r['gap_set_min']:.1f}", f"{r['gangs']:.1f}", f"{r['gap_work_min']:.1f}", f"{r['gap_alone_min']:.1f}", '; '.join(r['thin']) or '-']) + ' |')
    text = '\n'.join(lines)
    print(text)
    t = [r for r in out if r['thin']]
    print(f'{len(out)} roads; {len(t)} thin: ' + ', '.join(r['name'] for r in t))
    if a.md:
        with open(a.md, 'w', encoding='utf-8', newline='\n') as f:
            f.write(text + '\n')
    return 0


if __name__ == '__main__':
    sys.exit(main())
