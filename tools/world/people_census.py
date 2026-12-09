"""People census round one settlement (R-121 week 5, tools/design/SARGOT_PEOPLE.md section 3). Read only, no game.

What a rider can meet round Sargot depends on three tables the builder writes next to the world: the settlements, the
native spots (where the native cast and the work animations stand) and the countryside work sites. This counts them
inside a radius of one settlement, so the plan's numbers are read from the world and not from memory:

  python -I tools/world/people_census.py <module dir> <scene name> [--centre town_V1] [--radius 3000]

Prints, in Markdown: the settlements by kind in the ring, the spots of each castle and village by role (guards, outdoor
work, townsfolk), and the work sites by kind with their distance. Scene coordinates are metres (a window scene's own).
"""
import argparse
import collections
import io
import math
import os

WORK_WORDS = ('digging', 'shovel', 'scythe', 'pitchfork', 'filling_cart', 'bush_cutting', 'woodcutter', 'lumberjack',
              'shepherd', 'sheep', 'washing', 'cleaner')


def read_rows(path):
    out = []
    if not os.path.exists(path):
        return out
    for line in io.open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        out.append(line.rstrip('\n').split('\t'))
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--centre', default='town_V1')
    ap.add_argument('--radius', type=float, default=3000.0)
    a = ap.parse_args()

    settlements = {}
    for f in read_rows(os.path.join(a.module, 'native_settlements_%s.tsv' % a.scene)):
        if len(f) > 3:
            settlements[f[0]] = (f[1], float(f[2]), float(f[3]))
    if a.centre not in settlements:
        raise SystemExit('no settlement %s in native_settlements_%s.tsv' % (a.centre, a.scene))
    cx, cy = settlements[a.centre][1], settlements[a.centre][2]

    def dist(x, y):
        return math.hypot(x - cx, y - cy)

    ring = sorted((dist(x, y), sid, kind) for sid, (kind, x, y) in settlements.items()
                  if sid != a.centre and dist(x, y) <= a.radius)
    kinds = collections.Counter(k for _, _, k in ring)
    print('## Within %.0f m of %s (%s)\n' % (a.radius, a.centre, a.scene))
    print('Settlements: ' + ', '.join('%d %s' % (n, k) for k, n in sorted(kinds.items())) + '\n')

    spots = collections.defaultdict(collections.Counter)
    wanted = {sid for _, sid, _ in ring} | {a.centre}
    for f in read_rows(os.path.join(a.module, 'native_spots_%s.tsv' % a.scene)):
        if f[0] in wanted and len(f) > 8:
            spots[f[0]][f[8]] += 1

    print('| settlement | kind | metres | spots | guard | outdoor work | top prefabs |')
    print('|---|---|---|---|---|---|---|')
    for d, sid, kind in [(0.0, a.centre, settlements[a.centre][0])] + ring:
        if kind not in ('town', 'castle', 'village'):
            continue
        c = spots[sid]
        guard = sum(v for k, v in c.items() if 'guard' in k)
        work = sum(v for k, v in c.items() if any(w in k for w in WORK_WORDS))
        top = ', '.join('%s %d' % kv for kv in c.most_common(4))
        print('| %s | %s | %.0f | %d | %d | %d | %s |' % (sid, kind, d, sum(c.values()), guard, work, top))

    sites = []
    for f in read_rows(os.path.join(a.module, 'native_worksites_%s.tsv' % a.scene)):
        if len(f) > 5:
            d = dist(float(f[1]), float(f[2]))
            if d <= a.radius:
                sites.append((d, f[0], f[5], f[7] if len(f) > 7 else ''))
    print('\nWork sites in the ring: %d (%s)' % (len(sites), ', '.join('%s %d' % kv for kv in
                                                                       sorted(collections.Counter(k for _, k, _, _ in sites).items()))))
    furlongs = [x for x in sites if x[1] in ('field', 'pasture')]
    if not furlongs:
        print('Furlong rows (field, pasture): none in the table')
        return
    crops = collections.Counter('%s/%s' % (k, c or 'no crop') for _, k, _, c in furlongs)
    print('Furlong rows: %d (%s)' % (len(furlongs), ', '.join('%s %d' % kv for kv in sorted(crops.items()))))
    owners = collections.Counter(v or '(none: nearest village)' for _, _, v, _ in furlongs)
    print('By village: ' + ', '.join('%s %d' % kv for kv in owners.most_common(12)))
    unknown = [v for v in owners if v and not v.startswith('(') and v not in settlements]
    print('Owners not in the settlement table: %s' % (', '.join(unknown) if unknown else 'none'))


if __name__ == '__main__':
    main()
