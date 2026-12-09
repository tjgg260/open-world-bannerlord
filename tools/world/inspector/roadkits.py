"""P8, the region road kits (R-154; user 12-02: "You can create new road assets as well as use existing ones from the game -
just keep it region appropriate"). The pieces S5's builder places from tools/world/road_kits.tsv, judged against the same rows.

Which pieces: an instance whose provenance key or name carries 'road_kit' (the builder names each placed group
road_kit:<culture>:<role>:...), or a runtime piece of ours (src spawn:) that the table names (signposts, milestones).
Native stones the land growth also lays by a road are not the kit's and are not judged here.

Per piece: its road is the nearest road-graph segment (within ROAD_NEAR m; NEAR_FAR for a landmark, shrine or well, which may
stand back from the road); its culture is that segment's. A piece no row of that culture (or of 'all') names: FAIL (the
user's region rule). A piece of that culture on a rank its rows do not list: finding.
Per (culture, role), when the kit is in the world: a role whose culture has roads of its ranks but which places nothing,
spot and each-rows excepted (placed where the ground calls for them): FAIL (a silent kit, as P7). Too few for its spacing
(under P8_THIN of what the road length or junction count asks, alternates of a role counted together): finding.
New pieces: footprint and height within road_kits.SIZE_RANGE of the native analogue (S6 cannot judge a mesh native never
places): finding.
"""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import road_kits  # noqa: E402

ROAD_NEAR = 25.0          # m: a kit piece's road
NEAR_FAR = 120.0          # m: a landmark, shrine or well's road
STANDS_BACK = ('landmark', 'shrine', 'well')
P8_THIN = 0.5             # under half of what its spacing asks: a finding
STEP = 5.0                # m between sampled road points


UNRANKED = None


def rank_of(seg):
    """main / lane / track / footpath of a road-graph segment from its 'rank=<r>' flag (R-154's --road-ranks), else None.
    The tier is no rank (S5 12-02, vc14: T2 is 56 km main road and 0 km lane; lanes are T3): with no token the rank and
    spacing checks are skipped, region and silent roles are still judged."""
    fl = str(seg.get('flags') or '')
    for t in fl.replace(',', ' ').replace(';', ' ').split():
        if t.startswith('rank='):
            return t[5:]
    return UNRANKED


def parse_key(key):
    """(culture, role, piece id) of a key road_kit:<culture>:<role>:<n>[/<part>] (anywhere in the key), or None."""
    i = key.find('road_kit:')
    if i < 0:
        return None
    f = key[i:].split('/', 1)[0].split(':')
    if len(f) < 4:
        return None
    return f[1], f[2], ':'.join(f[:4])


def is_kit_row(row, own_names):
    """An instance row (#, src, key, owner, kind, name) the road kit placed."""
    if 'road_kit' in row[2] or 'road_kit' in row[5]:
        return True
    return row[1].startswith('spawn:') and row[5] in own_names


class Roads:
    """The road graph's segments as sampled points (culture, rank per point) and junctions (nodes of 3+ segments)."""

    def __init__(self, nodes, segs):
        P, S = [], []
        self.length = {}           # (culture, rank) -> m
        for s in segs:
            if s.get('ferry'):
                continue
            r = rank_of(s)
            key = (s['culture'], r)
            self.length[key] = self.length.get(key, 0.0) + float(s['length'])
            pts = s['pts']
            for a, b in zip(pts[:-1], pts[1:]):
                d = math.hypot(b[0] - a[0], b[1] - a[1])
                n = max(1, int(math.ceil(d / STEP)))
                for k in range(n):
                    t = k / n
                    P.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
                    S.append(s['i'])
            P.append(tuple(pts[-1]))
            S.append(s['i'])
        self.segs = {s['i']: s for s in segs}
        self.P = np.asarray(P, np.float64).reshape(-1, 2)
        self.S = np.asarray(S, np.int64)
        self.cell = NEAR_FAR
        self.grid = {}
        for i, (x, y) in enumerate(self.P):
            self.grid.setdefault((int(x // self.cell), int(y // self.cell)), []).append(i)
        self.junctions = {}        # (culture, rank) -> count of nodes of 3+ segments where a segment of it meets
        for n in nodes:
            ss = [self.segs[i] for i in n['segs'] if i in self.segs and not self.segs[i].get('ferry')]
            if len(ss) < 3:
                continue
            for key in {(s['culture'], rank_of(s)) for s in ss}:
                self.junctions[key] = self.junctions.get(key, 0) + 1

    def nearest(self, x, y):
        """(distance, segment) of the nearest road point within one cell ring, or (inf, None)."""
        cx, cy = int(x // self.cell), int(y // self.cell)
        best, bi = math.inf, -1
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for i in self.grid.get((cx + dx, cy + dy), ()):
                    d = math.hypot(self.P[i, 0] - x, self.P[i, 1] - y)
                    if d < best:
                        best, bi = d, i
        return best, (self.segs[int(self.S[bi])] if bi >= 0 else None)


def expected(rows_, roads, culture):
    """How many pieces a (culture, role)'s rows ask over the culture's roads, or None when its spacing sets no count."""
    out = 0.0
    counted = False
    seen = set()
    for r in rows_:
        k, n = r['spacing_kind'], r['spacing_n']
        if (k, n, r['ranks']) in seen:     # alternates (two pieces, one spacing): asked once
            continue
        seen.add((k, n, r['ranks']))
        L = sum(roads.length.get((culture, rk), 0.0) for rk in r['ranks'])
        J = sum(roads.junctions.get((culture, rk), 0) for rk in r['ranks'])
        if k == 'metres' and n:
            out += L / n
        elif k == 'every_junction':
            out += J
        elif k == 'one_in_junctions' and n:
            out += J / n
        else:                      # 1 in N milestones, 1 per region, spot, each, continuous: no count from the roads

            continue
        counted = True
    return out if counted else None


def p8(M, scene, W, rows=None, net=None, bbox=None, parts=None):
    """The rule. rows: road_kits.load() (default the table); net: wayside.load_net(M, scene) (default); bbox(name) -> (dx, dy, dz)
    of a piece's mesh or None (the size check is skipped without it)."""
    from rules import Result
    r = Result('P8', 'region road kits: pieces by their road\'s culture and rank, spacing, silent roles, new pieces\' size')
    rows = road_kits.load() if rows is None else rows
    parts = road_kits.load_parts() if parts is None else parts
    if net is None:
        import wayside
        net = wayside.load_net(M, scene)
    own_names = {x['piece'] for x in rows if x['src'] in ('own', 'new')}
    ks = [k for k in range(getattr(W, 'n_base', len(W.rows))) if is_kit_row(W.rows[k], own_names)]
    if not ks:
        r.notes.append('no road-kit piece in the world (the kit is not built here): not judged')
        return r
    if net is None:
        r.cant('road graph', scene, 'no native_road_graph / native_road_nodes table: the pieces\' roads are unknown')
        return r
    roads = Roads(*net)
    by_piece = {}
    for x in rows:
        by_piece.setdefault(x['piece'], []).append(x)
    by_role = {}
    for x in rows:
        by_role.setdefault((x['culture'], x['role']), []).append(x)
    placed = {}                    # (culture, role) -> count of pieces (a composed piece's parts count once)
    seen_piece = set()
    for k in ks:
        row = W.rows[k]
        name = row[5]
        kk = parse_key(row[2])
        if kk is not None:          # road_kit:<culture>:<role>:<n>[/<part>]: the piece it belongs to, whatever the part
            if kk[2] in seen_piece:
                continue
            seen_piece.add(kk[2])
            cand = by_role.get(kk[:2])
        else:
            cand = by_piece.get(name)
        r.cov['eligible'] += 1
        x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
        if not cand:
            r.add('finding', name, f'({x:.0f},{y:.0f})', 'a road-kit piece no row of road_kits.tsv names', key=row[2])
            continue
        far = NEAR_FAR if any(c['role'] in STANDS_BACK or c['spacing_kind'] == 'per_region' for c in cand) else ROAD_NEAR
        d, seg = roads.nearest(x, y)
        if seg is None or d > far:
            r.cant(name, f'({x:.0f},{y:.0f})', f'no road within {far:g} m: its culture is unknown', key=row[2])
            continue
        r.cov['judged'] += 1
        cul, rk = seg['culture'], rank_of(seg)
        mine = [c for c in cand if c['culture'] in (cul, 'all')]
        if not mine:
            r.add('fail', name, f'({x:.0f},{y:.0f})',
                  f"a {'/'.join(sorted({c['culture'] for c in cand}))} piece on a {cul} {rk} (region rule)", key=row[2])
            continue
        c = next((c for c in mine if rk is UNRANKED or rk in c['ranks']), None)
        if c is None:
            r.add('finding', name, f'({x:.0f},{y:.0f})',
                  f"on a {cul} {rk}; its rows ask {'/'.join(sorted({q for c_ in mine for q in c_['ranks']}))}", key=row[2])
            c = mine[0]
        placed[(c['culture'], c['role'])] = placed.get((c['culture'], c['role']), 0) + 1
    groups = {}
    for x in rows:
        if x['piece'] == road_kits.NEED_NEW:
            continue
        groups.setdefault((x['culture'], x['role']), []).append(x)
    cultures = {s['culture'] for s in roads.segs.values()}
    ranked = any(rk is not UNRANKED for (_, rk) in roads.length)
    if not ranked:
        r.notes.append('the road graph carries no rank= flags (--road-ranks): ranks and spacing not judged')
    for (cul, role), rs in sorted(groups.items()):
        rks = {q for x in rs for q in x['ranks']} if ranked else {UNRANKED}
        on_roads = any(roads.length.get((c_, rk), 0) > 0 for rk in rks for c_ in (cultures if cul == 'all' else (cul,)))
        if not on_roads:
            continue
        n = placed.get((cul, role), 0)
        if all(x['spacing_kind'] in road_kits.ON_CALL for x in rs):
            r.notes.append(f'{cul} {role}: {n} placed (placed where the ground calls for it)')
            continue
        if n == 0:
            r.add('fail', f'{cul} {role}', cul, f"asked on {cul} roads ({', '.join(x['piece'] for x in rs)}) and placed none: a silent kit",
                  key=f'silent:{cul}:{role}')
            continue
        want = None if (cul == 'all' or not ranked) else expected(rs, roads, cul)
        if want and n < P8_THIN * want:
            r.add('finding', f'{cul} {role}', cul, f'{n} placed; its spacing asks about {want:.0f}', key=f'thin:{cul}:{role}')
    if bbox is not None:
        for x in rows:
            if x['src'] != 'new' or x['piece'] == road_kits.NEED_NEW or not x['native_analogue'] or x['piece'] in parts:
                continue
            a, b = bbox(x['piece']), bbox(x['native_analogue'])
            if a is None or b is None:
                r.cant(x['piece'], x['culture'], f"no mesh for it or its analogue {x['native_analogue']}", key=f"size:{x['piece']}")
                continue
            lo, hi = road_kits.SIZE_RANGE
            fp = math.sqrt(max(a[0] * a[1], 1e-6) / max(b[0] * b[1], 1e-6))
            h = a[2] / max(b[2], 1e-6)
            if not (lo <= fp <= hi and lo <= h <= hi):
                r.add('finding', x['piece'], x['culture'],
                      f"{fp:.2f}x the footprint and {h:.2f}x the height of {x['native_analogue']} (asked {lo}-{hi}x)", key=f"size:{x['piece']}")
    r.notes.append(f'{len(ks)} road-kit pieces; {len(placed)} (culture, role) placed; '
                   f"{sum(1 for x in rows if x['piece'] == road_kits.NEED_NEW)} rows still 'need new'")
    return r
