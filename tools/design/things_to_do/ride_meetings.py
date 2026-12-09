"""How often a rider meets something (R-125, tools/design/LIVING_LAND.md section 4): counted on a ride that was really made (its
log), or planned offline over the land-growth run's points before any world build.

    python -I ride_meetings.py log <cwe_log.txt or .gz> [more ...]
    python -I ride_meetings.py plan <land_growth.json> <module dir> <scene> --route town_V1,village_V6_2,village_V1_1,town_V1
    python -I ride_meetings.py meet <land_places.tsv> <module dir> <scene> --route ... [--days 10] [--built]

`log`: between "ridetour: N settlements, L m at V m/s" and "ridetour done", every line where the game told the rider of something
to do (TOLD below). Spawns the rider may not have seen (deer, hunters, flocks) are counted apart, as "maybe seen".

`plan`: the route by road between the settlements' gates (the road graph, by travel time, as RoadNetwork.Route), ridden at
--speed (8 m/s, a canter). A point is met where the road first comes within its kind's TELL metres; MeetingRules (the runtime's
arbiter, same numbers: ride_meetings_test.py reads them from the C# source) decides which of them may speak.

`meet`: the people of cwe_land_events.xml a rider would come on along the route, at the hours they can be met, with the share of the time somebody is
there (LandPresence, mirrored), over many days and hours of setting out; the arbiter spaces the tellings. Events that need a real robbery are counted
apart, as possible. --built: as if every building stood.

The bar (R-125): a meeting every 60-90 s, none of a kind twice in a row, the worst gap under 150 s, quieter at night.
"""
import argparse
import collections
import gzip
import heapq
import json
import math
import os
import re
import sys

# ---------------------------------------------------------------------------------------------------- MeetingRules.cs, mirrored
GAP_DAY, GAP_NIGHT = 40.0, 90.0        # seconds between two things told of
SAME_KIND = 240.0                      # seconds before the same kind may speak again straight after itself
GAP_OVER, OVER = 15.0, 3               # a thing this much heavier may speak this soon after the last
NIGHT_FROM, NIGHT_TO = 21.0, 5.0
TELL = {                               # metres from the road at which a rider is told of a point
    'inn': 250.0, 'mill': 140.0, 'hamlet': 160.0, 'farmstead': 120.0, 'deserted_hamlet': 140.0, 'gallows': 120.0,
    'shrine': 60.0, 'boundary_stone': 45.0, 'ford': 60.0, 'bridge': 60.0, 'crossroads': 40.0, 'holloway': 40.0, 'wood': 60.0,
    'pasture': 90.0, 'field': 70.0,
    'alehouse': 160.0, 'windmill': 160.0, 'smithy': 90.0, 'cross': 60.0,
}
WEIGHT = {                             # which speaks when two could at once: the rarer and the more storied first
    'inn': 8, 'deserted_hamlet': 7, 'gallows': 7, 'mill': 6, 'hamlet': 5, 'ford': 5, 'bridge': 5, 'shrine': 4,
    'farmstead': 4, 'boundary_stone': 3, 'crossroads': 3, 'holloway': 3, 'wood': 2, 'pasture': 2, 'field': 1,
    'alehouse': 6, 'windmill': 6, 'smithy': 4, 'cross': 4,
    'tale': 7, 'place': 5, 'work': 2, 'wayside': 2, 'fishing': 2, 'herbs': 1,
}


def base(kind):
    """MeetingRules.Base: 'wayside:cart' is a wayside find in weight, a kind of its own to the arbiter."""
    return kind.split(':', 1)[0]


# -----------------------------------------------------------------------------------------------------------------------------

GOAL, WORST = 90.0, 150.0

TOLD = [
    (re.compile(r'wayside: a rider told of (\S+) \((\w+)\)(, a tale: (\w+))?'), lambda m: (('tale' if m[1].startswith('w_') else 'tale:' + m[2]) if m[3] else 'wayside:' + m[2], m[1])),
    (re.compile(r'foraging: a rider told of (.+?) at \(([-\d]+),([-\d]+)\)'), lambda m: ('herbs', f'{m[2]},{m[3]}')),
    (re.compile(r'fishing: a rider told of the pitch at \(([-\d]+),([-\d]+)\)'), lambda m: ('fishing', f'{m[1]},{m[2]}')),
    (re.compile(r'worksite: told (?:a rider|on foot) of (\w+) site (\d+)'), lambda m: ('work:' + m[1], m[2])),
    (re.compile(r'places: sighted (\S+) \((\w+),'), lambda m: ('place:' + m[2], m[1])),
    (re.compile(r'places: found (\S+) \((\w+),'), lambda m: ('place:' + m[2], m[1])),
    (re.compile(r'happenings: (\w+) built at'), lambda m: ('scene:' + m[1], m[1])),
    (re.compile(r'inn telling: (\S+) \((\w+),'), lambda m: (m[2] if m[2] == 'inn' else 'place:' + m[2], m[1])),
    (re.compile(r'meeting: (\w+) (\S+)'), lambda m: (m[1], m[2])),
]
MAYBE = [
    (re.compile(r'wildlife: hunters from (.+?): '), 'hunters'),
    (re.compile(r'wildlife: \d+ (\w+)(?: \(stand-in\))? for cell'), 'game'),
    (re.compile(r"alive: (.+?)'s flock"), 'flock'),
]
START = re.compile(r'ridetour: (\d+) settlements, (\d+) m at ([\d.]+) m/s')
CLOCK = re.compile(r'^(\d\d):(\d\d):(\d\d)\.(\d+)')


def seconds(line):
    m = CLOCK.match(line)
    return None if not m else int(m[1]) * 3600 + int(m[2]) * 60 + int(m[3]) + int(m[4]) / 1000.0


def read_log(lines):
    """(meetings [(t s from the ride's start, kind, id)], maybe {kind: n}, ride seconds, metres, m/s); None without a ride."""
    t0 = end = None
    metres = speed = 0.0
    meet, maybe = [], collections.Counter()
    for line in lines:
        t = seconds(line)
        if t is None:
            continue
        if t0 is None:
            m = START.search(line)
            if m:
                t0, metres, speed = t, float(m[2]), float(m[3])
            continue
        if t < t0:
            t += 86400.0              # past midnight
        if 'ridetour done' in line:
            end = t - t0
            break
        for rx, made in TOLD:
            m = rx.search(line)
            if m:
                kind, ident = made(m)
                meet.append((t - t0, kind, ident))
                break
        else:
            for rx, kind in MAYBE:
                if rx.search(line):
                    maybe[kind] += 1
                    break
        last = t - t0
    if t0 is None:
        return None
    return meet, dict(maybe), end if end is not None else last, metres, speed


def summary(meet, ride_s):
    """Gaps (the ride's start and end count), repeats of a kind in a row, and the bar."""
    ts = [t for t, _, _ in meet]
    edges = [0.0] + ts + [ride_s]
    gaps = [b - a for a, b in zip(edges, edges[1:])]
    s = sorted(gaps)
    repeats = sum(1 for (_, a, _), (_, b, _) in zip(meet, meet[1:]) if a == b)
    n = len(meet)
    return dict(n=n, ride_s=ride_s, per_min=n / ride_s * 60.0 if ride_s else 0.0, mean_gap=ride_s / n if n else math.inf,
                median_gap=s[len(s) // 2], worst_gap=s[-1], over_goal=sum(g for g in gaps if g > GOAL), repeats=repeats,
                kinds=dict(collections.Counter(k for _, k, _ in meet)),
                ok=bool(n and ride_s / n <= GOAL and s[-1] <= WORST and repeats == 0))


def show(name, meet, s, extra=''):
    print(f"{name}: {s['n']} met in {s['ride_s']:.0f} s ({s['per_min']:.2f} a min), one every {s['mean_gap']:.0f} s; "
          f"worst gap {s['worst_gap']:.0f} s; {s['over_goal']:.0f} s in gaps over {GOAL:.0f} s; {s['repeats']} of a kind twice in a row; "
          f"{'PASS' if s['ok'] else 'FAIL'}{extra}")
    print('   kinds: ' + ', '.join(f'{k} {n}' for k, n in sorted(s['kinds'].items(), key=lambda kv: -kv[1])))


# -------------------------------------------------------------------------------------------------------------- the plan


def is_night(hour):
    return hour >= NIGHT_FROM or hour < NIGHT_TO


class Arbiter:
    """MeetingRules, mirrored: may a kind be told of at a moment, and what was told."""

    def __init__(self):
        self.last_t, self.last_kind = -1e9, None

    def may(self, kind, t, hour):
        since = t - self.last_t
        if since < (GAP_NIGHT if is_night(hour) else GAP_DAY):
            return since >= GAP_OVER and WEIGHT.get(base(kind), 0) >= WEIGHT.get(base(self.last_kind or ''), 0) + OVER
        return not (kind == self.last_kind and since < SAME_KIND)

    def told(self, kind, t):
        self.last_t, self.last_kind = t, kind


def arbitrate(cands, hour):
    """The candidates that speak, when each is asked once: cands [(t, kind, id)]."""
    arb, out, told = Arbiter(), [], set()
    for t, kind, ident in sorted(cands, key=lambda c: (c[0], -WEIGHT.get(base(c[1]), 0))):
        if ident in told or not arb.may(kind, t, hour):
            continue
        out.append((t, kind, ident))
        told.add(ident)
        arb.told(kind, t)
    return out


def rows(path):
    with open(path, encoding='utf-8') as fh:
        return fh.read().splitlines()


def road_graph(module, scene, ox, oy):
    """(nodes {id: (x, y, settlement or None)}, edges {id: [(to, metres, tier, polyline)]}) in scene metres."""
    factor = {1: 1.20, 2: 1.12, 3: 1.06}
    nodes, adj = {}, collections.defaultdict(list)
    for ln in rows(os.path.join(module, f'native_road_nodes_{scene}.tsv')):
        f = ln.split('\t')
        if len(f) >= 4:
            nodes[int(f[0])] = (float(f[2]) - ox, float(f[3]) - oy, f[1][5:] if f[1].startswith('gate:') else None)
    for ln in rows(os.path.join(module, f'native_road_graph_{scene}.tsv')):
        f = ln.split('\t')
        if len(f) < 8 or not f[1].startswith('T'):
            continue
        tier = int(f[1][1:])
        a, b = int(f[5]), int(f[6])
        pts = [(float(p.split(',')[0]) - ox, float(p.split(',')[1]) - oy) for p in f[7].split()]
        if len(pts) < 2 or a not in nodes or b not in nodes:
            continue
        length = sum(math.dist(p, q) for p, q in zip(pts, pts[1:]))
        cost = length / factor.get(tier, 1.0)
        adj[a].append((b, cost, length, pts))
        adj[b].append((a, cost, length, pts[::-1]))
    return nodes, adj


def route(nodes, adj, a, b):
    """The road points from node a to node b by travel time, or None."""
    dist, prev, heap = {a: 0.0}, {}, [(0.0, a)]
    while heap:
        d, n = heapq.heappop(heap)
        if n == b:
            break
        if d > dist.get(n, math.inf):
            continue
        for to, cost, _, pts in adj[n]:
            nd = d + cost
            if nd < dist.get(to, math.inf):
                dist[to] = nd
                prev[to] = (n, pts)
                heapq.heappush(heap, (nd, to))
    if b not in dist:
        return None
    legs, n = [], b
    while n != a:
        n, pts = prev[n]
        legs.append(pts)
    return [p for pts in reversed(legs) for p in pts]


def sample(pts, step):
    """Points every step metres along a polyline: (x, y, metres so far)."""
    out, so, carry = [], 0.0, 0.0
    for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
        seg = math.hypot(x1 - x0, y1 - y0)
        if seg < 1e-6:
            continue
        s = carry
        while s <= seg:
            out.append((x0 + (x1 - x0) * s / seg, y0 + (y1 - y0) * s / seg, so + s))
            s += step
        carry = s - seg
        so += seg
    return out, so


def read_points(path, ox, oy):
    """[(kind, id, x, y)] scene metres from a land_growth.json: its features and hamlets (what the run made; no hand spots)."""
    with open(path, encoding='utf-8') as fh:
        d = json.load(fh)
    out = []
    for i, f in enumerate(d.get('features', [])):
        out.append((f['kind'], f"{f['kind']}_{i}", f['x'], f['y']))
    for i, f in enumerate(d.get('places', [])):              # the trade cause's output (land_growth_trade.json: a preview)
        out.append((f['kind'], f"{f['kind']}_t{i}", f['x'], f['y']))
    for s in d.get('seeds', []):
        if s['kind'] == 'hamlet':
            out.append(('hamlet' if s['alive'] else 'deserted_hamlet', s['id'], s['x'], s['y']))
    return out


def unit(s):
    """LandPresence.Unit: a number in [0, 1) from a text, the same as the C#."""
    h = 2166136261
    for c in s:
        h = ((h ^ ord(c)) * 16777619) & 0xFFFFFFFF
    h ^= h >> 16
    h = (h * 2246822519) & 0xFFFFFFFF
    h ^= h >> 13
    h = (h * 3266489917) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / float(0x1000000)


def here(place, event, hours, share):
    """LandPresence.Here: is the person of an event at a place in this three-hour watch?"""
    if share >= 1.0:
        return True
    return share > 0.0 and unit(f'{place}|{event}|{math.floor(hours / 3.0)}') < share


def land_events(path):
    """(id, kinds, condition, (from, to) hours or None, share) of cwe_land_events.xml."""
    import xml.etree.ElementTree as ET
    out = []
    for t in ET.parse(path).getroot().findall('tale'):
        hours = t.get('hours')
        out.append((t.get('id'), set((t.get('find') or '').split(',')), t.get('place'), tuple(float(x) for x in hours.split('-')) if hours else None, float(t.get('share') or 1.0)))
    return out


def meet_rides(places, events, holds, pts, speed, days, hours_of_day, year):
    """Every place of the land with an event along pts, as rides set out on each day at each hour: how many people stand by the road, and who is told of.
    places: rows (dicts); holds: check_land_points.holds. A rider is told of one whose stand is within 60 m of the road; someone who is there now
    counts, whoever he is (the first event of his place that fits). Returns rides of [(t, kind, id)], the same without anyone told, and the robbed (possible) count."""
    samples, total = sample(pts, 10.0)
    near = []
    for r in places:
        x, y = float(r['x']), float(r['y'])
        at = min(((math.hypot(sx - x, sy - y), t) for sx, sy, t in samples), default=(1e9, 0))
        if at[0] <= 60.0:
            near.append((r, at[1]))
    rides, possible = [], 0
    for day in range(days):
        for hour in hours_of_day:
            start = day * 24.0 + hour
            arb, told = Arbiter(), []
            for r, at in sorted(near, key=lambda n: n[1]):
                t = at / speed
                now = start + t / 3600.0
                for tid, kinds, cond, window, share in events:
                    if r['kind'].lower() not in kinds:
                        continue
                    h = now % 24.0
                    if window and not (window[0] <= h < window[1] if window[0] <= window[1] else h >= window[0] or h < window[1]):
                        continue
                    ok = holds(cond, r, year)
                    if ok is False:
                        continue
                    if ok is None:
                        possible += 1
                        continue
                    if not here(r['id'], tid, now, share):
                        continue
                    kind = 'tale:' + r['kind'].lower()
                    if arb.may(kind, t, h):
                        arb.told(kind, t)
                        told.append((t, kind, r['id']))
                    break
            rides.append(told)
    return rides, near, possible, total / speed


def plan_ride(points, pts, speed, hour):
    """The meetings a ride along pts would make, as the game would: at every step the places in reach and not yet told are asked, the heaviest
    first, and one that is held back is asked again at the next step while it is in reach, and on any later pass of the same road. One telling a
    place. Also every place's first moment in reach (cands), for what was held back, and the kinds never in reach."""
    samples, total = sample(pts, 10.0)
    near, unseen = [], collections.Counter()
    for kind, ident, x, y in points:
        reach = TELL.get(base(kind))
        if reach is None:
            continue
        if any(math.hypot(sx - x, sy - y) <= reach for sx, sy, _ in samples):
            near.append((kind, ident, x, y, reach))
        else:
            unseen[kind] += 1
    arb, told, out, first = Arbiter(), set(), [], {}
    order = sorted(near, key=lambda p: -WEIGHT.get(base(p[0]), 0))
    for sx, sy, at in samples:
        t = at / speed
        for kind, ident, x, y, reach in order:
            if ident in told or math.hypot(sx - x, sy - y) > reach:
                continue
            first.setdefault(ident, (t, kind, ident))
            if arb.may(kind, t, hour):
                arb.told(kind, t)
                told.add(ident)
                out.append((t, kind, ident))
                break            # one telling a step, as each teller looks once a second
    cands = sorted(first.values())
    return out, cands, unseen, total / speed


def road_of(module, scene, ids):
    """The route by road between settlements' gates, in scene metres; a message when there is none."""
    mp = dict(kv.split('=') for kv in rows(os.path.join(module, f'native_scene_map_{scene}.txt')) if '=' in kv)
    nodes, adj = road_graph(module, scene, float(mp['cx0']), float(mp['cy0']))
    gate = {}
    for n, (x, y, s) in nodes.items():
        if s:
            gate.setdefault(s, n)
    missing = [s for s in ids if s not in gate]
    if missing:
        return None, 'no road gate for ' + ', '.join(missing)
    pts = []
    for s0, s1 in zip(ids, ids[1:]):
        leg = route(nodes, adj, gate[s0], gate[s1])
        if leg is None:
            return None, f'no road from {s0} to {s1}'
        pts += leg
    return pts, None


def meet_main(a):
    import importlib.util
    root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..')
    spec = importlib.util.spec_from_file_location('clp', os.path.join(root, 'tools', 'check_land_points.py'))
    clp = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(clp)
    places, year = clp.read(a.table)
    if a.built:
        for r in places:
            if r['kind'].lower() not in clp.NATURAL:
                r['built'] = '1'
    pts, why = road_of(a.module, a.scene, [s.strip() for s in a.route.split(',')])
    if pts is None:
        print(why)
        return 1
    events = land_events(os.path.join(root, 'CalradiaWorldEngine', 'ModuleData', 'cwe_land_events.xml'))
    hours = (7.0, 10.0, 13.0, 16.0, 19.0)
    rides, near, possible, ride_s = meet_rides(places, events, clp.holds, pts, a.speed, a.days, hours, year)
    n = [len(r) for r in rides]
    print(f'{a.route}: {ride_s * a.speed / 1000:.1f} km of road at {a.speed:g} m/s ({ride_s:.0f} s); {len(near)} places within 60 m of it, {sum(1 for r, _ in near if r["kind"] == "lurk")} of them stretches')
    print(f'  {len(rides)} rides over {a.days} days at {", ".join(f"{h:.0f} h" for h in hours)}: {sum(n) / len(n):.1f} people told of a ride (least {min(n)}, most {max(n)}), one every {ride_s * len(n) / max(1, sum(n)):.0f} s')
    kinds = collections.Counter(k for r in rides for _, k, _ in r)
    print('  by kind: ' + ', '.join(f'{k} {c / len(rides):.1f}' for k, c in kinds.most_common()))
    print(f'  robbed (only after a real robbery near): possible at {possible / len(rides):.1f} places a ride')
    return 0


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest='cmd', required=True)
    p = sub.add_parser('log')
    p.add_argument('logs', nargs='+')
    p = sub.add_parser('plan')
    p.add_argument('growth')
    p.add_argument('module')
    p.add_argument('scene')
    p.add_argument('--route', default='town_V1,village_V6_2,village_V1_1,town_V1')
    p.add_argument('--speed', type=float, default=8.0)
    p.add_argument('--hour', type=float, default=12.0)
    p.add_argument('--night', action='store_true', help='also the same ride at 23:00')
    p = sub.add_parser('meet')
    p.add_argument('table')
    p.add_argument('module')
    p.add_argument('scene')
    p.add_argument('--route', default='town_V1,village_V6_2,village_V1_1,town_V1')
    p.add_argument('--speed', type=float, default=8.0)
    p.add_argument('--days', type=int, default=10)
    p.add_argument('--built', action='store_true')
    a = ap.parse_args()
    if a.cmd == 'meet':
        return meet_main(a)
    if a.cmd == 'log':
        for path in a.logs:
            op = gzip.open if path.endswith('.gz') else open
            with op(path, 'rt', encoding='utf-8', errors='replace') as fh:
                got = read_log(fh)
            if got is None:
                print(f'{path}: no ride')
                continue
            meet, maybe, ride_s, metres, speed = got
            show(os.path.basename(os.path.dirname(os.path.abspath(path)))[:15] or path, meet, summary(meet, ride_s), f' ({metres:.0f} m at {speed:g} m/s)')
            if maybe:
                print('   maybe seen (spawned, not told): ' + ', '.join(f'{k} {n}' for k, n in sorted(maybe.items(), key=lambda kv: -kv[1])))
        return 0
    mp = dict(kv.split('=') for kv in rows(os.path.join(a.module, f'native_scene_map_{a.scene}.txt')) if '=' in kv)
    ox, oy = float(mp['cx0']), float(mp['cy0'])
    nodes, adj = road_graph(a.module, a.scene, ox, oy)
    gate = {}
    for n, (x, y, s) in nodes.items():
        if s:
            gate.setdefault(s, n)
    ids = [s.strip() for s in a.route.split(',')]
    missing = [s for s in ids if s not in gate]
    if missing:
        print('no road gate for ' + ', '.join(missing) + '; known: ' + ', '.join(sorted(gate)))
        return 1
    pts = []
    for s0, s1 in zip(ids, ids[1:]):
        leg = route(nodes, adj, gate[s0], gate[s1])
        if leg is None:
            print(f'no road from {s0} to {s1}')
            return 1
        pts += leg
    points = read_points(a.growth, ox, oy)
    for hour in [a.hour] + ([23.0] if a.night else []):
        told, cands, unseen, ride_s = plan_ride(points, pts, a.speed, hour)
        show(f'{a.route} at {hour:04.1f} h', told, summary(told, ride_s), f' ({ride_s * a.speed / 1000:.1f} km of road at {a.speed:g} m/s; {len(cands)} in reach, {len(told)} may speak)')
        print('   never in reach: ' + ', '.join(f'{k} {n}' for k, n in sorted(unseen.items(), key=lambda kv: -kv[1])))
        print('   ' + '; '.join(f'{t:.0f}s {k}' for t, k, _ in told))
    return 0


if __name__ == '__main__':
    sys.exit(main())
