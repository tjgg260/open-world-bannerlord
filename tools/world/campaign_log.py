"""R-122: the campaign log (autotest campaignlog:<years>, AutoTest / CampaignLogTest.cs) read: trips as rates for land_growth_trade, events and
seasons for the states. The first SETTLE days are left out (a new campaign starts with everybody at home).

    python -I campaign_log.py <campaign_log.tsv> [Modules dir]            a summary beside the assumed rates"""
import collections
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
SETTLE = 21.0


def read(path):
    """(trips: list of dicts, events: [(day, what, who, where, more)], seasons: [(day, id, kind, value, militia, clan, kingdom, state)])."""
    trips, events, seasons = [], [], []
    for l in open(path, encoding='utf-8', errors='replace'):
        c = l.rstrip('\n').split('\t')
        if c[0] == 'trip' and len(c) >= 12:
            trips.append(dict(day=float(c[1]), kind=c[2], party=c[3], a=c[4], b=c[5], h=float(c[6]), men=int(c[7]), goods=float(c[8]), beasts=int(c[9]),
                              sea=c[10] == '1', culture=c[11]))
        elif c[0] == 'event' and len(c) >= 5:
            events.append((float(c[1]), c[2], c[3], c[4], c[5] if len(c) > 5 else ''))
        elif c[0] == 'season' and len(c) >= 9:
            seasons.append((float(c[1]), c[2], c[3], float(c[4]), float(c[5]), c[6], c[7], c[8]))
    return trips, events, seasons


def rates(trips):
    """{(from, to, kind, sea): (journeys a day, mean men, mean goods, mean beasts, mean hours)} after SETTLE."""
    days = max(t['day'] for t in trips) - SETTLE
    g = collections.defaultdict(list)
    for t in trips:
        if t['day'] >= SETTLE:
            g[(t['a'], t['b'], t['kind'], t['sea'])].append(t)
    return {k: (len(v) / days, *(float(np.mean([t[q] for t in v])) for q in ('men', 'goods', 'beasts', 'h'))) for k, v in g.items()}


def main():
    trips, events, seasons = read(sys.argv[1])
    end = max(t['day'] for t in trips)
    days = end - SETTLE
    T = [t for t in trips if t['day'] >= SETTLE]
    print(f'{len(trips)} trips in {end:.0f} days; after day {SETTLE:.0f}: {len(T)}')
    for k in sorted({t['kind'] for t in T}):
        v = [t for t in T if t['kind'] == k]
        pa = len({t['party'] for t in v})
        print(f'  {k:10s} {len(v) / days:6.1f} trips a day, {pa} parties, men p10/50/90 {[int(x) for x in np.percentile([t["men"] for t in v], [10, 50, 90])]}, '
              f'goods {np.median([t["goods"] for t in v]):.0f}, beasts {np.median([t["beasts"] for t in v]):.0f}, hours {np.median([t["h"] for t in v]):.1f}, by sea {100 * np.mean([t["sea"] for t in v]):.0f} %, same place {100 * np.mean([t["a"] == t["b"] for t in v]):.0f} %')
    print('events', dict(collections.Counter(e[1] for e in events)))
    s0, s1 = min(s[0] for s in seasons), max(s[0] for s in seasons)
    for kind in ('village', 'town', 'castle'):
        a, b = {s[1]: s[3] for s in seasons if s[0] == s0 and s[2] == kind}, {s[1]: s[3] for s in seasons if s[0] == s1 and s[2] == kind}
        c = [b[k] / a[k] for k in a if k in b and a[k] > 0]
        if c:
            print(f'  {kind}: {"hearth" if kind == "village" else "prosperity"} median {np.median(list(a.values())):.0f} -> {np.median(list(b.values())):.0f}; change p10/50/90 {[round(float(x), 2) for x in np.percentile(c, [10, 50, 90])]}')
    if len(sys.argv) > 2:
        import land_growth_trade as tr
        camp, king = tr.campaign(sys.argv[2]), tr.kingdoms(sys.argv[2])
        bound = tr.trade_bound(camp, king)
        vt = [t for t in T if t['kind'] == 'villagers' and camp.get(t['a'], {}).get('kind') == 'village']
        to = collections.defaultdict(collections.Counter)
        for t in vt:
            to[t['a']][t['b']] += 1
        ok = [sum(c.values()) for v, c in to.items() if c.most_common(1)[0][0] == bound.get(v)]
        print(f'villages that sell: {len(to)} of {sum(v["kind"] == "village" for v in camp.values())}; the market is the assumed one for {len(ok)} of them '
              f'({100 * sum(c[bound.get(v)] for v, c in to.items()) / max(1, len(vt)):.0f} % of trips)')
        r = [(sum(to[v].values()) / days) / tr.villager_party(camp[v])[0] for v in to]
        print(f'a village\'s trips a day, logged over assumed: p10/50/90 {[round(float(x), 2) for x in np.percentile(r, [10, 50, 90])]}')
        men = collections.defaultdict(list)
        for t in vt:
            men[t['a']].append(t['men'])
        m = [np.mean(v) / tr.villager_party(camp[k])[1] for k, v in men.items()]
        print(f'its people, logged over assumed: p10/50/90 {[round(float(x), 2) for x in np.percentile(m, [10, 50, 90])]}')
        cv = [t for t in T if t['kind'] == 'caravan' and t['a'] != t['b']]
        land = [t for t in cv if not t['sea']]
        d = [np.hypot(camp[t['a']]['x'] - camp[t['b']]['x'], camp[t['a']]['y'] - camp[t['b']]['y']) for t in land if t['a'] in camp and t['b'] in camp]
        sp = [np.hypot(camp[t['a']]['x'] - camp[t['b']]['x'], camp[t['a']]['y'] - camp[t['b']]['y']) / t['h'] * 24 for t in land if t['a'] in camp and t['b'] in camp and t['h'] > 0.5]
        print(f'caravans: {len({t["party"] for t in cv})} parties, {len(cv) / days:.1f} journeys a day ({len(land) / days:.1f} by land); land leg straight p10/50/90 {[round(float(x) / 1000, 1) for x in np.percentile(d, [10, 50, 90])]} km; '
              f'straight metres a day p50 {np.median(sp):.0f} (assumed way {tr.CARAVAN_SPEED:.0f})')


if __name__ == '__main__':
    main()
