"""LAND_MODEL L3 (R-134, R-156): the standalone kinds by cause, their stations and their hooks, over the settlement ledger.

LAND_MODEL.md 3 ("Standalone kinds", "Church") and R156_STANDALONE_R134.md section 7. Every standalone building is a
`buildings` row with a root (`settlement`), the way it `fronts`, a keeper household and a `cause`; here:

  causes(L)        G6 CAUSED for L3's kinds: each building's cause predicate on ledger rows only (a fall reach, a crossing, a
                   main way, a town's gate, a station's sight). A fault names what is missing, never a count.
  common(L)        the L3 part of G1-G3: a root that is a native settlement, a `fronts` way that exists, a keeper household of
                   the kind's tenure.
  station_rows(L, ground)  the `stations` table: each tower, beacon and motte through watch_sight's line-of-sight chain on the
                   coarse ground (owner = its root; next_hop = 'owner', a station bid or '' blind; top_m from its asset;
                   watches = the way it sees most of within watch_sight.THREAT).
  hook_rows(L)     the `hooks` table: what each kind does in game terms (R156 section 2), for own_economy to read.

The ledger is read by column name (ledger_schema.read). Nothing here places a building: the siting functions (FILE_BLOCKS
'siting' of land_growth_trade.py, and land_growth_own.py) do, and these predicates are their gate.

  python -I ledger_l3.py <ledger dir> [--coarse <terrain_coarse_plan .npy>] [--write]
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # (python -I leaves the script's folder off the path)
import ledger_schema as ls  # noqa: E402
import watch_sight  # noqa: E402

MILL_FALL = 80.0        # m: a mill stands on its fall reach (the wheel's leat)
NODE_NEAR = 60.0        # m: an inn, toll or motte stands at its crossing, ford or junction
ABBEY_WATER = 400.0     # m: an abbey's fishponds and mill want water near
GATE_ROAD = 450.0       # m: a bath house is on a gate road's first plots
KEEPER = dict(mill=('miller',), windmill=('miller',), inn=('innkeeper',), abbey=('brother',), grange=('brother', 'keeper'),
              tower=('garrison', 'keeper'), beacon=('keeper', 'garrison'), toll=('keeper',), motte=('keeper', 'garrison'),
              relay=('keeper', 'innkeeper'), bath=('keeper',))
L3_KINDS = ('mill', 'windmill', 'inn', 'abbey', 'grange', 'tower', 'beacon', 'toll', 'motte', 'relay', 'bath', 'church', 'chapel')
WATCH_KINDS = ('tower', 'beacon', 'motte')
ROOT_OF = dict(mill=('village',), windmill=('village',), inn=('town', 'village', 'castle'), abbey=('town',), grange=('town', 'village'),
               tower=('castle', 'town'), beacon=('castle', 'town'), toll=('town', 'castle'), motte=('village', 'castle'),
               relay=('town',), bath=('town',), church=('village',), chapel=('village',))
# What each kind does in game terms (R156_STANDALONE_R134.md 2): (model, target, effect, item, label)
HOOKS = {
    'mill': (('VillageProduction', 'root', '+8%', 'grain', 'Mill on its stream'), ('Hearth', 'root', '+0.1', '', 'Mill')),
    'windmill': (('VillageProduction', 'root', '+8%', 'grain', 'Windmill'), ('Hearth', 'root', '+0.1', '', 'Windmill')),
    'inn': (('Prosperity', 'root', '+0.4', '', 'Inn on the road'), ('TownTax', 'root', '+15', '', 'Inn on the road'),
            ('Volunteer', 'root', '+10%', '', 'Men for hire at the inn')),
    'abbey': (('Loyalty', 'root', '+0.5', '', 'The abbey\'s alms'),),
    'grange': (('VillageProduction', 'root', '+10%', 'by_culture', 'The abbey\'s grange'),),
    'bath': (('Loyalty', 'root', '+0.2', '', 'The bath house'),),
}
GRANGE_ITEM = dict(vlandia='wool', battania='wool', sturgia='wool', empire='olives', aserai='grape', khuzait='wool')


def xy(r):
    return float(r['x']), float(r['y'])


def dist(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


class Ledger:
    """The tables L3 reads, by id."""

    def __init__(self, tables):
        g = lambda t: tables.get(t, [])
        self.settlements = {r['sid']: r for r in g('settlements')}
        self.ways = {r['wid']: r for r in g('ways')}
        self.nodes = g('nodes')
        self.water = g('water')
        self.trips = g('trips')
        self.households = {r['hid']: r for r in g('households')}
        self.buildings = g('buildings')
        self.stations = {r['bid']: r for r in g('stations')}

    @staticmethod
    def load(d):
        t = {}
        for name in ('settlements', 'ways', 'nodes', 'water', 'trips', 'households', 'buildings', 'stations'):
            p = os.path.join(d, name + '.tsv')
            t[name] = ls.read(p)[1] if os.path.exists(p) else []
        return Ledger(t)

    def mine(self):
        return [b for b in self.buildings if b.get('kind') in L3_KINDS and b.get('native', '0') != '1']

    def gates(self, sid):
        s = self.settlements.get(sid)
        if not s:
            return []
        g = ls.parse_polyline(s.get('gates', '')) if s.get('gates') else []
        return g or [xy(s)]

    def rank(self, wid):
        w = self.ways.get(wid)
        return w.get('rank') if w else None

    def near_nodes(self, p, kinds, reach, ranks=None):
        out = []
        for n in self.nodes:
            if n.get('kind') not in kinds or dist(p, xy(n)) > reach:
                continue
            if ranks and not any(self.rank(w) in ranks for w in (n.get('ways') or '').split(',') if w):
                continue
            out.append(n)
        return out


def common(L):
    """[(bid, kind, fault)]: the L3 part of G1-G3 (a root, its kind; a fronted way; a keeper of the kind's tenure)."""
    out = []
    for b in L.mine():
        k, bid = b['kind'], b['bid']
        s = L.settlements.get(b.get('settlement', ''))
        if s is None:
            out.append((bid, k, f'no root (settlement {b.get("settlement") or "-"} is not a native settlement)'))
        elif s.get('kind') not in ROOT_OF.get(k, ()):
            out.append((bid, k, f'root {s["sid"]} is a {s.get("kind")}; a {k} serves a {"/".join(ROOT_OF[k])}'))
        if not b.get('fronts') or b['fronts'] not in L.ways:
            out.append((bid, k, f'fronts no way ({b.get("fronts") or "-"})'))
        if k in KEEPER:
            h = L.households.get(b.get('household', ''))
            if h is None or h.get('tenure') not in KEEPER[k]:
                out.append((bid, k, f'no keeper ({KEEPER[k][0]}): household {b.get("household") or "-"} '
                                    f'{"tenure " + h.get("tenure", "") if h else "missing"}'))
    return out


def _cause(L, b):
    """None when the building's cause holds, else the fault."""
    k, p, sid = b['kind'], xy(b), b.get('settlement', '')
    fr = L.rank(b.get('fronts', ''))
    if k in ('mill', 'windmill'):
        falls = [w for w in L.water if w.get('kind') == 'fall' and w.get('settlement') == sid]
        grain = any(t.get('purpose') == 'mill' and t.get('settlement') == sid for t in L.trips)
        if not grain:
            return f'{sid} sends no grain to a mill (no trip purpose mill)'
        if k == 'mill':
            return None if any(dist(p, xy(w)) <= MILL_FALL for w in falls) else f'no fall reach of {sid} within {MILL_FALL:.0f} m'
        return None if not falls else f'{sid} has a fall reach: its mill is a watermill'
    if k == 'inn':
        if fr != 'main':
            return f'fronts a {fr or "missing"} way, not a main way'
        return None if L.near_nodes(p, ('crossing', 'junction'), NODE_NEAR, ('main',)) else \
            f'no crossing or junction of a main way within {NODE_NEAR:.0f} m'
    if k == 'toll':
        return None if L.near_nodes(p, ('crossing', 'ford'), NODE_NEAR, ('main',)) else \
            f'no crossing or ford of a main way within {NODE_NEAR:.0f} m (a toll the road could ride round)'
    if k == 'motte':
        return None if L.near_nodes(p, ('crossing', 'ford'), NODE_NEAR * 2) else f'no old crossing or ford within {NODE_NEAR * 2:.0f} m'
    if k == 'relay':
        return None if fr == 'main' else f'fronts a {fr or "missing"} way, not a main way'
    if k == 'abbey':
        if not any(dist(p, xy(w)) <= ABBEY_WATER for w in L.water):
            return f'no water within {ABBEY_WATER:.0f} m'
        w = L.ways.get(b.get('fronts', ''))
        if not w or not any(L.rank(j) == 'main' for j in (w.get('joins') or '').split(',') if j) and w.get('rank') != 'main':
            return 'its track joins no main way'
        return None
    if k == 'bath':
        return None if any(dist(p, g) <= GATE_ROAD for g in L.gates(sid)) else f'not within {GATE_ROAD:.0f} m of a gate of {sid}'
    if k in ('tower', 'beacon'):
        st = L.stations.get(b['bid'])
        if st is None:
            return 'no stations row'
        if not st.get('watches'):
            return 'watches nothing (no way, ford or border in sight)'
        if st.get('sight_ok') != '1' or not st.get('next_hop'):
            return 'blind: sees neither its owner nor a station on the way to it'
        return None
    if k == 'church':
        s = L.settlements.get(sid)
        return None if s and s.get('parish') in ('', b['bid']) else f'{sid} already has its parish church ({s.get("parish") if s else "-"})'
    if k == 'chapel':
        return None if b.get('end') else 'a chapel of ease serves an End; this one has none'
    return None


def causes(L):
    """[(bid, kind, fault)]: G6 for L3's kinds."""
    out = []
    for b in L.mine():
        f = _cause(L, b)
        if f:
            out.append((b['bid'], b['kind'], f))
    return out


TOP_ASSET = (('crag', 10.0), ('burgus', 12.0), ('timber_tower', 11.0), ('ribat', 12.0), ('lookout', 8.0), ('road_watch', 8.0),
             ('shore', 10.0), ('motte', 9.0), ('beacon', 4.0), ('signal', 4.0), ('fire', 4.0))


def top_m(b):
    a = (b.get('asset') or '').lower()
    for key, h in TOP_ASSET:
        if key in a:
            return h
    return watch_sight.TOP_KIND.get('fort' if b['kind'] == 'motte' else b['kind'], 6.0)


def station_rows(L, ground):
    """The stations table (module doc). ground: a watch_sight.Ground."""
    watch = [b for b in L.mine() if b['kind'] in WATCH_KINDS]
    sites = [dict(id=b['bid'], kind='fort' if b['kind'] == 'motte' else b['kind'], owner=b.get('settlement', ''),
                  x=float(b['x']), y=float(b['y']), template='') for b in watch]
    tops = {b['bid']: top_m(b) for b in watch}
    setts = {sid: dict(kind=s.get('kind'), at=xy(s), gate=(L.gates(sid) or [xy(s)])[0]) for sid, s in L.settlements.items()}
    saved = watch_sight.top_of
    watch_sight.top_of = lambda s: tops.get(s['id'], saved(s))
    try:
        chain = watch_sight.chain(ground, sites, setts)
        rows = []
        for b, s in zip(watch, sites):
            c = chain[b['bid']]
            best, seen_best = '', 0.0
            for wid, w in L.ways.items():
                if w.get('rank') not in ('main', 'lane'):
                    continue
                pts = ls.parse_polyline(w.get('polyline', ''))
                if len(pts) < 2:
                    continue
                m = watch_sight.watch_m(ground, s, [np.asarray(pts, np.float64)])
                if m > seen_best:
                    best, seen_best = wid, m
            rows.append(dict(bid=b['bid'], owner=b.get('settlement', ''), watches=best, next_hop=c['next'],
                             sight_ok=1 if c['next'] else 0, keeper=b.get('household', ''), top_m=f'{tops[b["bid"]]:.1f}'))
        return rows
    finally:
        watch_sight.top_of = saved


def hook_rows(L):
    out = []
    for b in L.mine():
        for i, (model, target, effect, item, label) in enumerate(HOOKS.get(b['kind'], ())):
            s = L.settlements.get(b.get('settlement', ''), {})
            if item == 'by_culture':
                item = GRANGE_ITEM.get(s.get('culture', ''), 'wool')
            out.append(dict(hook_id=ls.stable_id('hook', b.get('settlement', ''), b['bid'], i), bid=b['bid'], model=model,
                            target=b.get('settlement', '') if target == 'root' else target, effect=effect, label=label,
                            requires='not_raided', item=item))
    return out


def report(L):
    c, g = common(L), causes(L)
    lines = [f'L3 (R-134): {len(L.mine())} standalone buildings; {len(c)} root/way/keeper faults, {len(g)} cause faults (G6)']
    by = {}
    for bid, k, f in c + g:
        by.setdefault(k, []).append(f'{bid}: {f}')
    for k in sorted(by):
        lines.append(f'  {k}: {len(by[k])}')
        lines += [f'    {x}' for x in by[k][:4]]
    return '\n'.join(lines)


if __name__ == '__main__':
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('ledger')
    ap.add_argument('--coarse', default='')
    ap.add_argument('--write', action='store_true', help='write stations.tsv and hooks.tsv into the ledger folder')
    a = ap.parse_args()
    L = Ledger.load(a.ledger)
    if a.coarse:
        rows = station_rows(L, watch_sight.Ground.load(a.coarse))
        L.stations = {r['bid']: {k: str(v) for k, v in r.items()} for r in rows}
        print(f'stations: {len(rows)} ({sum(1 for r in rows if r["sight_ok"])} with a seen path)')
        if a.write:
            ls.write(os.path.join(a.ledger, 'stations.tsv'), 'stations', rows, made_by='ledger_l3.py')
    if a.write:
        ls.write(os.path.join(a.ledger, 'hooks.tsv'), 'hooks', hook_rows(L), made_by='ledger_l3.py')
    print(report(L))
