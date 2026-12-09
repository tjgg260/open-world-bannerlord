"""R-126: which causes a world-made quest could hang on, near one settlement, per in-game week, from a campaign log.

    python -I census.py <campaign_log.tsv> <settlements.xml> [centre=town_V1] [km=3,5,8] [first_days=2.6]

The log is the R-122 campaign log (AutoTest CampaignLogTest.cs; tools/world/campaign_log.py reads the same rows). Campaign map
units are 50 scene metres (LIVING_LAND.md section 11, S5's exact conversion). A cause counts within a radius if its place is
within it: a beaten party's battle by its x,y; a raid, a looting, a siege or a change of owner by its settlement; a town's
hunger by the town (food 0 at a season snapshot); a war or a peace if the centre's realm is in it. Nothing here is a target:
it is a measurement of what the campaign made.
"""
import collections
import math
import sys
import xml.etree.ElementTree as ET

UNIT_M = 50.0
WEEK = 7.0


def positions(xml_path):
    pos, owner = {}, {}
    for s in ET.parse(xml_path).getroot().iter('Settlement'):
        sid, x, y = s.get('id'), s.get('posX'), s.get('posY')
        if sid and x and y:
            pos[sid] = (float(x), float(y))
    return pos


def read(path):
    events, seasons = [], []
    for line in open(path, encoding='utf-8', errors='replace'):
        c = line.rstrip('\n').split('\t')
        if c[0] == 'event' and len(c) >= 5:
            events.append((float(c[1]), c[2], c[3], c[4], c[5] if len(c) > 5 else ''))
        elif c[0] == 'season' and len(c) >= 9:
            seasons.append((float(c[1]), c[2], c[3], c[7], c[8]))
    return events, seasons


def where_of(ev, pos):
    """(x, y) in map units, or None."""
    day, what, who, where, more = ev
    if what == 'lost':
        parts = more.split(' ')
        if len(parts) >= 2 and ',' in parts[1]:
            x, y = parts[1].split(',')
            return float(x), float(y)
        return pos.get(where)
    if what in ('raid', 'looted', 'siege', 'owner'):
        return pos.get(where)
    return None


def cause_of(ev):
    day, what, who, where, more = ev
    if what == 'lost':
        by = more.split(' ')[0] if more else '-'
        kind = who.split(' ')[0]
        if by == 'bandits':
            return f'robbed by bandits ({kind})'
        if by == 'lord':
            return f'beaten by a lord at war ({kind})'
        return f'beaten by {by} ({kind})'
    return {'raid': 'village raided (each raid hour)', 'looted': 'village looted', 'siege': 'siege laid',
            'owner': 'fief changed hands'}.get(what, what)


def fixture(events, pos, cx, cy, km, span, last_day, out_path, settle=21.0):
    """The local causes of each window (after the settling weeks) within km of the centre, as quest causes for the replay test
    (WorldQuestsReplayTests): window, hour in the window, cause, id, distance in map units, facts. Robberies and war losses are real
    battles; a raid is a village looted (the moment the game's VillageRaided fires)."""
    r = km * 1000.0 / UNIT_M
    rows, w, t = [], 0, settle
    while t + span <= last_day:
        n = 0
        for ev in events:
            day, what, who, where, more = ev
            if not (t <= day < t + span):
                continue
            p = where_of(ev, pos)
            if p is None:
                continue
            d = math.hypot(p[0] - cx, p[1] - cy)
            if d > r:
                continue
            kind = who.split(' ')[0] if what == 'lost' else ''
            by = more.split(' ')[0] if what == 'lost' and more else ''
            if what == 'lost' and kind in ('villagers', 'caravan') and by == 'bandits':
                cause, facts = 'robbed', 'goods,band' if kind == 'villagers' else 'band'
            elif what == 'lost' and kind in ('villagers', 'caravan') and by == 'lord':
                cause, facts = 'warloss', 'goods,next,raider' if kind == 'villagers' else 'next,raider'
            elif what == 'looted':
                cause, facts = 'raided', 'village,next,raider'
            else:
                continue
            n += 1
            rows.append((w, (day - t) * 24.0, cause, f'{cause}:{where}:{w}.{n}', d, facts))
        w += 1
        t += span
    with open(out_path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('# R-126 census windows: window\thour\tcause\tid\tdistance_units\tfacts (tools/design/world_quests/census.py --fixture)\n')
        for row in rows:
            f.write(f'{row[0]}\t{row[1]:.1f}\t{row[2]}\t{row[3]}\t{row[4]:.1f}\t{row[5]}\n')
    print(f'{len(rows)} causes in {w} windows -> {out_path}')


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    if '--fixture' in sys.argv:
        i = sys.argv.index('--fixture')
        out_path = sys.argv[i + 1]
        del sys.argv[i:i + 2]
        pos = positions(sys.argv[2])
        centre = sys.argv[3] if len(sys.argv) > 3 else 'town_V1'
        km = float(sys.argv[4]) if len(sys.argv) > 4 else 8.0
        span = float(sys.argv[5]) if len(sys.argv) > 5 else 2.6
        events, seasons = read(sys.argv[1])
        last_day = max(e[0] for e in events)
        fixture(events, pos, pos[centre][0], pos[centre][1], km, span, last_day, out_path)
        return 0
    log, xml_path = sys.argv[1], sys.argv[2]
    centre = sys.argv[3] if len(sys.argv) > 3 else 'town_V1'
    kms = [float(k) for k in (sys.argv[4] if len(sys.argv) > 4 else '3,5,8').split(',')]
    first = float(sys.argv[5]) if len(sys.argv) > 5 else 2.6
    pos = positions(xml_path)
    if centre not in pos:
        print(f'{centre} has no position in {xml_path}')
        return 1
    cx, cy = pos[centre]
    events, seasons = read(log)
    last_day = max([e[0] for e in events] + [s[0] for s in seasons])
    weeks = max(1, int(math.ceil(last_day / WEEK)))
    realm = next((s[3] for s in seasons if s[1] == centre), None)
    print(f'{log}: {len(events)} events, {len(seasons)} season rows, {last_day:.1f} days = {weeks} weeks; centre {centre} at '
          f'({cx:.1f}, {cy:.1f}), realm {realm}; {UNIT_M:.0f} m a map unit')

    for km in kms:
        r = km * 1000.0 / UNIT_M
        per_week = collections.defaultdict(lambda: [0] * weeks)
        firsts = collections.Counter()
        near = set()
        for ev in events:
            p = where_of(ev, pos)
            if p is None or math.hypot(p[0] - cx, p[1] - cy) > r:
                continue
            c = cause_of(ev)
            # a raid is logged once per raiding hour: count distinct (village, raider) raids, each a day apart at least
            if ev[1] == 'raid':
                key = (ev[2], ev[3], int(ev[0]))
                if key in near:
                    continue
                near.add(key)
            per_week[c][min(weeks - 1, int(ev[0] // WEEK))] += 1
            if ev[0] <= first:
                firsts[c] += 1
        for day, sid, kind, kingdom, state in seasons:
            if kind != 'town' or sid not in pos or math.hypot(pos[sid][0] - cx, pos[sid][1] - cy) > r:
                continue
            if state == '0':
                per_week['town with no food (season snapshot)'][min(weeks - 1, int(day // WEEK))] += 1
        for ev in events:
            if ev[1] in ('war', 'peace') and realm and realm in (ev[2], ev[3]):
                per_week[f'{ev[1]} for {realm}'][min(weeks - 1, int(ev[0] // WEEK))] += 1
                if ev[0] <= first:
                    firsts[f'{ev[1]} for {realm}'] += 1
        print(f'\nWithin {km:g} km of {centre} (per in-game week: mean, min, max, weeks with one or more; in the first {first:g} days):')
        for c in sorted(per_week, key=lambda k: -sum(per_week[k])):
            w = per_week[c]
            print(f'  {c:44s} {sum(w) / weeks:6.2f} {min(w):3d} {max(w):4d} {sum(1 for x in w if x):3d}/{weeks}   first {first:g} d: {firsts[c]}')
        windows(events, pos, cx, cy, r, first, last_day, km)
    return 0


def windows(events, pos, cx, cy, r, span, last_day, km, settle=21.0):
    """Two hours of play as windows of `span` days after the settling weeks: how many causes (kind, place) each holds, and how
    much two windows share (Jaccard over (kind, place)): a stand-in for two campaigns' first two hours, which one log cannot give."""
    sets = []
    t = settle
    while t + span <= last_day:
        s = set()
        for ev in events:
            if not (t <= ev[0] < t + span):
                continue
            p = where_of(ev, pos)
            if p is None or math.hypot(p[0] - cx, p[1] - cy) > r:
                continue
            s.add((cause_of(ev), ev[3]))
        sets.append(s)
        t += span
    if len(sets) < 2:
        return
    sizes = [len(s) for s in sets]
    pairs = [(a, b) for i, a in enumerate(sets) for b in sets[i + 1:] if a or b]
    jac = [len(a & b) / len(a | b) for a, b in pairs]
    empty = sum(1 for s in sets if not s)
    print(f'  windows of {span:g} days after day {settle:g}: {len(sets)}; causes each: mean {sum(sizes) / len(sizes):.1f}, '
          f'min {min(sizes)}, max {max(sizes)}; empty {empty}; two windows share on average {100 * sum(jac) / max(1, len(jac)):.0f} % '
          f'(Jaccard over cause and place, {len(jac)} pairs)')


if __name__ == '__main__':
    sys.exit(main())
