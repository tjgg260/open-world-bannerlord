"""R-122: the land run's tables for the game (things-todo-wild and army-movement-build, 2026-11-22): the trips, the ways they go, and where a
campaign party's way has no road yet. Scene metres. Written from a run with --trade; nothing reads them in game yet.

land_trips_<scene>.tsv: from to kind src per_day season hour_from hour_to goods people beasts path_ids hours
    kind market caravan lord mill wood kin hamlet castle home; src campaign (the game's own parties: never spawned from here) or run; goods kg and
    people, beasts of ONE journey; path_ids r<edge of native_road_graph> and p<path of land_growth_paths.json> in the order they are met.
land_ways_<scene>.tsv: path_id rank carries_day journeys_day for what (the ways the run makes; a way a campaign party takes and no built road has
    stands here with rank lane or road and is laid by the builder)."""
import collections
import json
import os

import numpy as np

import land_growth as lg

KIND = {'villagers to market': ('market', 'campaign'), 'caravans': ('caravan', 'campaign'), 'a lord and his men': ('lord', 'campaign'),
        'kin, church and hire': ('kin', 'run'), 'a hamlet to its village': ('hamlet', 'run'), "the castle's errands": ('castle', 'run'), 'firewood': ('wood', 'run')}
HOURS = {'kin': (6, 20), 'hamlet': (6, 20), 'castle': (6, 18), 'wood': (6, 17), 'home': (5, 20)}


def cells_to_ways(world, chains, net):
    """{flat coarse cell: way id}: built roads first, then the run's paths."""
    out = {}
    for q, r in enumerate(world['roads']):
        for (xa, ya), (xb, yb) in zip(r['pts'][:-1], r['pts'][1:]):
            for t in np.linspace(0, 1, max(2, int(np.hypot(xb - xa, yb - ya) / (net.sp * 0.5)) + 1)):
                i, j = net.ij(xa + t * (xb - xa), ya + t * (yb - ya))
                for a in (-1, 0, 1):
                    for b in (-1, 0, 1):
                        if 0 <= i + a < net.n0 and 0 <= j + b < net.n1:
                            c = (i + a) * net.n1 + j + b
                            if a == b == 0:
                                out[c] = f'r{r.get("edge", q)}'
                            else:
                                out.setdefault(c, f'r{r.get("edge", q)}')
    for q, c in enumerate(chains):
        for x, y in c['pts']:
            i, j = net.ij(x, y)
            out.setdefault(i * net.n1 + j, f'p{q}')
    return out


def write(out, scene, world, r, log=print):
    net, chains = r['net'], r['pw']['chains']
    ways = cells_to_ways(world, chains, net)
    rank = {f'p{q}': c['rank'] for q, c in enumerate(chains)}
    rows, use, off = [], collections.defaultdict(lambda: [0.0, 0.0, collections.Counter()]), collections.Counter()
    tot = collections.Counter()
    for f in r['flows']:
        kind, src = KIND.get(f['why'], (f['why'], 'run'))
        ids, none = [], 0
        for c in f['path'].tolist():
            w = ways.get(c)
            if w is None:
                none += 1
            elif not ids or ids[-1] != w:
                ids.append(w)
            if src == 'campaign':
                tot[kind] += f.get('journeys', 0.0)
                if w is None or (w[0] == 'p' and rank[w] < 3):
                    off[kind] += f.get('journeys', 0.0)
        # a way touched for a cell or two at a junction is not one it goes along
        n = collections.Counter(ways.get(c) for c in f['path'].tolist())
        ids = [w for q, w in enumerate(ids) if n[w] > 2 and w not in ids[:q]]
        if f.get('edges'):
            ids = [f'r{e}' for e in f['edges']]              # (on rm89* the plan's segments are the built graph's edges, number for number)
        j = f.get('journeys') or f['foot'] + f['horse'] + f['cart']
        h = HOURS.get(kind, (0, 24))
        rows.append((f['a'], f['b'], kind, src, f'{j:.3f}', '1234', h[0], h[1], f'{f.get("goods", 0):.0f}', f'{f.get("men", 1):.0f}', f'{f.get("beasts", 0):.0f}', ';'.join(ids), f'{f.get("hours", 0):.1f}'))
        for w in ids:
            use[w][0] += f['foot'] + f['horse'] + f['cart']
            use[w][1] += f.get('journeys', 0.0)
            use[w][2][kind] += f['foot'] + f['horse'] + f['cart']
    for h in r['homes']:
        if h.get('fate') == 'deserted':
            continue
        rows.append((f'{h["kind"]}@{h["x"]:.0f},{h["y"]:.0f}', h['of'], 'home', 'run', '0.600', '1234', 5, 20, 0, 1, 0, '', ''))
    with open(os.path.join(out, f'land_trips_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# from\tto\tkind\tsrc\tper_day\tseason\thour_from\thour_to\tgoods\tpeople\tbeasts\tpath_ids\thours\n')
        fh.write(''.join('\t'.join(str(v) for v in x) + '\n' for x in rows))
    with open(os.path.join(out, f'land_ways_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# way\trank\tpassers_day\tjourneys_day\tfor\n')
        for w, (p, j, k) in sorted(use.items(), key=lambda t: -t[1][0]):
            fh.write(f'{w}\t{lg.RANKS[rank[w] - 1][0] if w in rank else "built"}\t{p:.1f}\t{j:.2f}\t' + ','.join(f'{a}:{v:.1f}' for a, v in k.most_common(4)) + '\n')
    res = {k: round(100.0 * off[k] / tot[k], 1) for k in tot if tot[k]}
    log(f'tables: {len(rows)} trips, {len(use)} ways; share of the campaign parties\' way on neither a built road nor a lane of the run, %: {res}')
    json.dump(dict(off_road_pct=res), open(os.path.join(out, f'land_trips_{scene}.json'), 'w'))
    return rows


PLACE_COLS = ('id kind x y z facing use_x use_y radius built owner owner2 founder culture cause_code founded changed fate died households harvest stock flow makes grudge links '
              'roles road ref').split()


def places(out, scene, world, r, feats, ground, seeds, log=print):
    """land_places_<scene>.tsv and land_causes.tsv (things-todo-wild's final columns, 2026-11-22), scene metres; what the run knows, the rest empty. `built` is
    filled by the builder when it has placed the pieces: until then 0, and the game's table holds only rows with built > 0."""
    by = {s['id']: s for s in seeds}
    R = np.concatenate([q['pts'] for q in world['roads']]) if world['roads'] else np.zeros((0, 2))
    n, rows, codes = collections.Counter(), [], {}

    def camp_id(i):
        """A settlement the campaign knows: a daughter hamlet's own is its mother village's."""
        return by.get(i, {}).get('parent') or i if str(i).startswith('hamlet') else i
    # a cluster of dwellings is a place of its own, at the middle of those that are lived in (of all, when none is)
    group = collections.defaultdict(list)
    for f in feats:
        if f.get('hamlet'):
            group[f['hamlet']].append(f)
    for f in feats:
        k = f['kind']
        pid = f'lp_{k}_{n[k]}'
        n[k] += 1
        x, y = float(f['x']), float(f['y'])
        road = float(np.hypot(R[:, 0] - x, R[:, 1] - y).min()) if len(R) else ''
        to = f.get('road')
        face = f.get('facing', '')
        if to and face == '':
            face = round(float(np.degrees(np.arctan2(to[1] - y, to[0] - x))))
        own = camp_id(f.get('owner') or f.get('of') or '')
        o = by.get(own, {})
        code = f.get('cause_code') or k
        codes.setdefault(code, f.get('cause', ''))
        links = []
        if own and o.get('market'):
            links.append(f'market:{o["market"]}')
        if f.get('hamlet'):
            links.append(f'pair:lp_{f["hamlet"]}')
        row = dict(id=pid, kind=k, x=f'{x:.1f}', y=f'{y:.1f}', z=f'{ground(x, y):.2f}', facing=face, built=0, owner=own, owner2=camp_id(f.get('owner2', '')), founder=f.get('of', ''),
                   culture=o.get('culture', ''), cause_code=code, founded=f.get('founded', f.get('year', '')), changed=f.get('changed') or '', fate=f.get('fate', ''),
                   households=f.get('homes', 1 if k in ('farmstead', 'cottage') else ''), flow=f.get('drinkers', f.get('passers', '')), links=';'.join(links),
                   road='' if road == '' else f'{road:.0f}', ref=f.get('river', '') if f.get('river') is not None else '', makes=o.get('makes', '') if k in ('farmstead',) else '',
                   radius=f.get('cells', '') and round(float(f['cells']) ** 0.5 * 25), died='')
        rows.append([str(row.get(c, '')) for c in PLACE_COLS])
    for h, v in sorted(group.items(), key=lambda t: int(t[0].split('_')[1])):
        live = [f for f in v if f.get('fate') != 'deserted']
        at = live or v
        x, y = float(np.mean([f['x'] for f in at])), float(np.mean([f['y'] for f in at]))
        own = camp_id(v[0].get('of', ''))
        k = 'hamlet' if live else 'deserted_hamlet'
        n[k] += 1
        codes.setdefault('neighbours', f'{len(at)} households of {own} settled within call of each other')
        row = dict(id=f'lp_{h}', kind=k, x=f'{x:.1f}', y=f'{y:.1f}', z=f'{ground(x, y):.2f}', built=0, owner=own, founder=own, culture=by.get(own, {}).get('culture', ''), cause_code='neighbours',
                   founded=min(f.get('founded', 0) for f in v), changed='' if live else 200, fate='lived_in' if live else 'deserted', households=len(live) or len(v),
                   radius=round(max(float(np.hypot(f['x'] - x, f['y'] - y)) for f in at)) + 15, road=f'{float(np.hypot(R[:, 0] - x, R[:, 1] - y).min()):.0f}' if len(R) else '')
        rows.append([str(row.get(c, '')) for c in PLACE_COLS])
    with open(os.path.join(out, f'land_places_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# run_year=300\n# ' + '\t'.join(PLACE_COLS) + '\n' + ''.join('\t'.join(q) + '\n' for q in rows))
    with open(os.path.join(out, 'land_causes.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# code\texample (the sentence the run states for one of them)\n' + ''.join(f'{c}\t{v}\n' for c, v in sorted(codes.items())))
    log(f'tables: {len(rows)} places ({dict(n)})')
