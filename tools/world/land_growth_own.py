"""R-134, our own buildings where the land run gives them a reason (--land-growth-own-buildings, off by default; with
--land-growth-places): sites for wild_build beside the run's own inns, alehouses, mills and crosses (land_growth_places.sites).

No spot is chosen by hand. Each site has a cause the run or the world already holds:

- a chapel at a grown hamlet (CHAPEL_HH households or more), at its edge on the side of its mother village: the way the hamlet
  walks to its parish. Its culture's own: a Vlandian, Imperial or Sturgian chapel, Battania's holy well, a Khuzait shrine, an
  Aserai qubba.
- a church in place of the chapel at the largest hamlets (CHURCH_HH or more), one a parish (none within PARISH m of another).
- a charcoal clamp at a village's wood (land_work's 'wood' sites: felling and faggots): one a village, its first wood.
- a watchtower for a castle: the highest ground TOWER_RING m out that stands TOWER_RISE m over the ring's mean. Where two
  castles would take the same hill (TOWER_APART m), the nearer holds it.
- a toll at a town's great bridge (pontage): the longest bridge on a highway or a trade road within TOLL_TOWN m of the town,
  one a town, at the end nearer the town, off the carriageway.

Chapels and churches lie east-west, the door to the west (heading 0: wild_build turns a site heading - 90 degrees, and the
models' chancel is +y). wild_build then fits each site to the ground within its search, off roads and water, clear of other
buildings, or leaves it out and says so. Sites are window metres + (cx0, cy0), as land_growth_places.sites gives them.
"""
import csv
import json
import math
import os

TAB = '\t'
CHAPEL_HH, CHURCH_HH, PARISH = 9, 15, 2500.0
EDGE = 35.0                      # m from the hamlet's outermost house to its chapel
TOWER_RING, TOWER_RISE, TOWER_STEP, TOWER_APART = (500.0, 1500.0), 10.0, 100.0, 400.0
TOWER_OFF, TOWER_CLEAR, TOWER_ROAD = 25.0, 15.0, 50.0   # by the road it watches: 15-50 m off every carriageway (relay 11-30)
TOWER_GATE = 80.0       # the plan fails on a standing tower further than this from a carriageway (gate_faults)
PATH_JOIN, PATH_GRADE, PATH_ID = 3.0, 0.25, 9000   # an abbey's footpath: ends within PATH_JOIN m of a carriageway
TOLL_BACK, TOLL_SIDE, TOLL_TOWN = 14.0, 7.0, 3000.0
# the site kind (wilderness.py's, so the game's Places and talk know it), the template by culture, the site radius
CHAPEL = ('hermitage', dict(vlandia='chapel_of_ease', empire='chapel_of_ease', sturgia='chapel_of_ease', battania='holy_well',
                            khuzait='spirit_shrine', aserai='qubba'), 12)
CHURCH = ('hermitage', dict(vlandia='parish_church', empire='parish_church', sturgia='parish_church', nord='parish_church'), 25)
TOWER = dict(empire='burgus_tower', vlandia='timber_tower_mound', battania='crag_tower', sturgia='timber_tower', nord='shore_tower',
             aserai='ribat_tower', khuzait='wooden_lookout')


def _rows(path):
    """A run table's rows as dicts (its last '#' line with tabs names the columns)."""
    cols, out = None, []
    if not os.path.exists(path):
        return out
    with open(path, encoding='utf-8') as fh:
        lines = fh.read().splitlines()
    for line in lines:
        if line.startswith('#'):
            if TAB in line:
                cols = line[1:].strip().split(TAB)
            continue
        if line and cols:
            out.append(dict(zip(cols, line.split(TAB))))
    return out


def hamlets(run_dir):
    """[dict(id, x, y, households, culture, owner, spread)] of the run's hamlets that live: the centre of its houses and how far
    the outermost stands from it."""
    with open(os.path.join(run_dir, 'land_growth.json')) as fh:
        d = json.load(fh)
    member = {}
    for f in d['features']:
        if f.get('hamlet'):
            member.setdefault('lp_' + f['hamlet'], []).append((float(f['x']), float(f['y'])))
    out = []
    for r in _rows(os.path.join(run_dir, 'land_places_window.tsv')):
        if r.get('kind') != 'hamlet':
            continue
        x, y = float(r['x']), float(r['y'])
        m = member.get(r['id'], [])
        out.append(dict(id=r['id'], x=x, y=y, households=int(float(r.get('households') or 0)), culture=r.get('culture') or '',
                        owner=r.get('owner') or '', spread=max([math.hypot(a - x, b - y) for a, b in m] or [0.0])))
    return out


def worship(hams, seeds):
    """The chapels and churches: [(hamlet, 'church' | 'chapel', x, y)]. The largest hamlets first take a church, one a parish;
    the rest of CHAPEL_HH or more a chapel. Each at the hamlet's edge towards its mother village (the nearest seed where the
    hamlet names none)."""
    at = {s['id']: (float(s['x']), float(s['y'])) for s in seeds if s.get('alive', True) and s.get('kind') in ('village', 'town', 'castle')}
    out, churches = [], []
    for h in sorted(hams, key=lambda h: (-h['households'], h['id'])):
        if h['households'] < CHAPEL_HH or not at:
            continue
        o = at.get(h['owner']) or min(at.values(), key=lambda p: math.hypot(p[0] - h['x'], p[1] - h['y']))
        dx, dy = o[0] - h['x'], o[1] - h['y']
        n = math.hypot(dx, dy) or 1.0
        what = 'chapel'
        if (h['households'] >= CHURCH_HH and h['culture'] in CHURCH[1]
                and all(math.hypot(h['x'] - cx, h['y'] - cy) >= PARISH for cx, cy in churches)):
            what = 'church'
            churches.append((h['x'], h['y']))
        elif h['culture'] not in CHAPEL[1]:
            continue
        r = h['spread'] + EDGE + (10.0 if what == 'church' else 0.0)
        out.append((h, what, h['x'] + dx / n * r, h['y'] + dy / n * r))
    return out


def clamps(work_rows):
    """One charcoal clamp a village: [(work id, village, x, y)] at the first (by id) of its wood sites."""
    first = {}
    for r in work_rows:
        if r.get('kind') == 'wood' and r.get('village'):
            k = r['village']
            if k not in first or r['id'] < first[k][0]:
                first[k] = (r['id'], k, float(r['x']), float(r['y']))
    return [first[k] for k in sorted(first)]


# R-156 4b-later (--watch-site, off): a station stands where it sees its owner. The user, 12-02: "don't cut watchtowers, make them
# make sense". SIGHT[0](p, top, q, walls) is watch_sight.sees on the build's coarse ground (window metres); when set, a tower, beacon
# or motte takes the highest of its own candidates (the same rules as before) from which its top sees its owner's walls within
# watch_sight.SEE; with none, the highest as before (watch_sight then names it blind). vc17 (20261203_034035 build): 6 blind.
SIGHT = [None]
STATION_TOP = dict(tower=10.0, beacon=4.0, motte=9.0)
OWNER_WALLS = dict(castle=16.0, town=12.0, village=4.0)


SEEN = {}            # owner id -> [(x, y, top)] its stations placed this build that see it (a later one may see one of them)
DISCS = [()]         # the settlements' discs [(x, y, R)] window metres (sites()): a seen spot must stand clear of them, as
                     # clear_of would push it out after the choice (vc17: B1's tower and V6_3's motte, pushed 59-113 m, went blind)
WIDE = dict(tower=(400.0, 1800.0, 50.0), beacon=800.0, motte=(200.0, 1500.0, 50.0))   # the wider search when no own candidate sees


def _clear(x, y, r):
    return all(math.hypot(x - dx, y - dy) >= R_ + r + CLEAR_MARGIN for dx, dy, R_ in DISCS[0])


def _sees_chain(x, y, owner, top):
    see = SIGHT[0]
    walls = OWNER_WALLS.get(owner.get('kind'), 8.0)
    if see((x, y), top, (owner['x'], owner['y']), walls):
        return True
    return any(see((x, y), top, (sx, sy), st) for sx, sy, st in SEEN.get(owner['id'], ()))


def _sighted(cands, owner, top, key, radius=8.0, wide=()):
    """The best of cands by key (largest first) that stands clear of the settlements and sees owner -- or one of the owner's
    stations that sees it (SEEN) -- else the best such of wide (a wider ring of spots), else the best of cands (blind: as
    before). cands / wide: [(.., x, y, ..)] with x, y at index 1 and 2 (window metres); owner: a seed."""
    if not cands and not wide:
        return None
    order = sorted(cands, key=key, reverse=True)
    if SIGHT[0] is None:
        return order[0] if order else None
    for group in (order, sorted(wide, key=key, reverse=True)):
        for c in group:
            if _clear(c[1], c[2], radius) and _sees_chain(c[1], c[2], owner, top):
                SEEN.setdefault(owner['id'], []).append((c[1], c[2], top))
                return c
    return order[0] if order else None


def _rings(cx, cy, r0, r1, dr, size, margin, ground):
    out = []
    r = r0
    while r <= r1 + 1e-6:
        n = max(24, int(2 * math.pi * r / 60.0))
        for k in range(n):
            x, y = cx + r * math.cos(2 * math.pi * k / n), cy + r * math.sin(2 * math.pi * k / n)
            if margin <= x <= size - margin and margin <= y <= size - margin:
                out.append((ground(x, y), x, y))
        r += dr
    return out


TOWER_KEEP = 60.0       # a tower's yard bank reaches ~41 m: it keeps this far from another place's spot (a lurk's props)


def towers(seeds, ground, size, roads=None, keep_off=()):
    """A castle's watchtower: [(castle, x, y, rise)] the highest ground on rings TOWER_RING m out (every TOWER_STEP m, 24 ways)
    where it stands TOWER_RISE m or more over the mean of all the rings' ground: a castle in a plain keeps none.
    roads ([(pts, half)] carriageways, window metres; the relay 11-30: a tower stands by the road it watches): the highest
    point TOWER_OFF m off a carriageway point in the rings, TOWER_CLEAR to TOWER_ROAD m from every carriageway; none: no tower.
    keep_off [(x, y)] window metres (lurks, the run's places): a roadside tower keeps TOWER_KEEP m from each (vc13 plan 29e282ae:
    ob_tower_castle_V2 stood 45 m from lp_lurk_25 and its yard's bank floated the lurk's crate 0.9 m)."""
    rp = road_points(roads, 5.0) if roads else []
    near = Near(rp, 100.0) if rp else None
    away = Near(list(keep_off), 100.0) if keep_off else None
    out = []
    for s in seeds:
        if s.get('kind') != 'castle' or not s.get('alive', True):
            continue
        pts = []
        r = TOWER_RING[0]
        while r <= TOWER_RING[1] + 1e-6:
            for k in range(24):
                x, y = s['x'] + r * math.cos(k * math.pi / 12), s['y'] + r * math.sin(k * math.pi / 12)
                if 150.0 <= x <= size - 150.0 and 150.0 <= y <= size - 150.0:
                    pts.append((ground(x, y), x, y))
            r += TOWER_STEP
        if len(pts) < 24:
            continue
        mean = sum(p[0] for p in pts) / len(pts)
        if roads is not None:
            pts = []
            for px, py in rp[::4]:                                           # every 20 m of road
                if not TOWER_RING[0] <= math.hypot(px - s['x'], py - s['y']) <= TOWER_RING[1]:
                    continue
                for k in range(8):
                    x, y = px + TOWER_OFF * math.cos(k * math.pi / 4), py + TOWER_OFF * math.sin(k * math.pi / 4)
                    if 150.0 <= x <= size - 150.0 and 150.0 <= y <= size - 150.0 and \
                            TOWER_CLEAR + 2.5 <= near.nearest(x, y, TOWER_ROAD + 50.0)[0] <= TOWER_ROAD and \
                            (away is None or away.nearest(x, y, TOWER_KEEP + 100.0)[0] >= TOWER_KEEP):   # (points 5 m apart)
                        pts.append((ground(x, y), x, y))
            if not pts:
                continue
        top_ = STATION_TOP['tower']
        try:
            import watch_sight as ws_
            top_ = ws_.TOP.get(TOWER.get(s.get('culture'), TOWER['vlandia']), top_)
        except ImportError:
            pass
        wide_ = [p for p in _rings(s['x'], s['y'], *WIDE['tower'], size, 150.0, ground) if p[0] - mean >= TOWER_RISE] \
            if SIGHT[0] is not None else ()
        best = _sighted([(p[0], p[1], p[2]) for p in pts if p[0] - mean >= TOWER_RISE], s, top_, lambda p: (p[0], -p[1], -p[2]),
                        8.0, wide_)
        if best is None:
            best = max(pts, key=lambda p: (p[0], -p[1], -p[2]))
        z, x, y = best
        if z - mean >= TOWER_RISE:
            out.append((s, x, y, z - mean))
    # one hill, one tower: the castle nearer to it holds it
    out.sort(key=lambda t: (math.hypot(t[1] - t[0]['x'], t[2] - t[0]['y']), t[0]['id']))
    kept = []
    for t in out:
        if all(math.hypot(t[1] - k[1], t[2] - k[2]) >= TOWER_APART for k in kept):
            kept.append(t)
    return sorted(kept, key=lambda t: t[0]['id'])


def tolls(bridges, seeds):
    """Pontage: [(bridge index, town, x, y, heading)] one a town, at the longest highway or trade-road bridge (tier 1 or 2)
    within TOLL_TOWN m of it: TOLL_BACK m beyond the end nearer the town, TOLL_SIDE m to the right of the road as one leaves the bridge.
    heading: from the road to the booth (wild_build faces the front to the road)."""
    towns = [s for s in seeds if s.get('kind') == 'town' and s.get('alive', True)]
    out, best = [], {}
    for k, b in enumerate(bridges):
        if str(b.get('tier', '')) not in ('1', '2') or not towns:
            continue
        a, c = (float(b['a'][0]), float(b['a'][1])), (float(b['b'][0]), float(b['b'][1]))
        mid = ((a[0] + c[0]) / 2, (a[1] + c[1]) / 2)
        t = min(towns, key=lambda s: math.hypot(s['x'] - mid[0], s['y'] - mid[1]))
        if math.hypot(t['x'] - mid[0], t['y'] - mid[1]) > TOLL_TOWN:
            continue
        end, far = (a, c) if math.hypot(t['x'] - a[0], t['y'] - a[1]) <= math.hypot(t['x'] - c[0], t['y'] - c[1]) else (c, a)
        ux, uy = end[0] - far[0], end[1] - far[1]
        n = math.hypot(ux, uy)
        if n < 1.0:
            continue
        ux, uy = ux / n, uy / n
        rx, ry = uy, -ux                                 # the right of the way off the bridge
        row = (k, t, end[0] + ux * TOLL_BACK + rx * TOLL_SIDE, end[1] + uy * TOLL_BACK + ry * TOLL_SIDE, math.degrees(math.atan2(ry, rx)))
        if t['id'] not in best or n > best[t['id']][0]:
            best[t['id']] = (n, row)
    return [best[t][1] for t in sorted(best)]


def _site(pid, kind, culture, owner, x, y, heading, radius, template, cause, cx0, cy0):
    row = [pid, kind, culture, owner or '', f'{x + cx0:.1f}', f'{y + cy0:.1f}', '0.00', f'{heading:.1f}', str(radius), 'land_growth,own', template]
    return dict(id=pid, kind=kind, culture=culture, owner=owner or '', x=x + cx0, y=y + cy0, heading=heading, radius=float(radius), template=template,
                cause=cause, line=TAB.join(row))


def sites(run_dir, cx0, cy0, ground=None, size=None, bridges=(), roads=(), run_sites=(), discs=None, sea=None):
    """The sites, as land_growth_places.sites gives the run's own (map metres). ground(x, y) and size (window metres): the
    towers need them; bridges: the build's bridge list (a, b, tier); roads [(pts, half)] window metres and run_sites (the run's own
    places, map metres): round 2's abbeys, baths, beacons, mottes, road watches and olive presses (more_sites)."""
    with open(os.path.join(run_dir, 'land_growth.json')) as fh:
        d = json.load(fh)
    seeds = d['seeds']
    out = []
    SEEN.clear()
    DISCS[0] = tuple(discs or ())
    for h, what, x, y in worship(hamlets(run_dir), seeds):
        kind, by, r = CHURCH if what == 'church' else CHAPEL
        out.append(_site(f'ob_{what}_{h["id"][3:]}', kind, h['culture'], h['owner'], x, y, 0.0, r, by[h['culture']],
                         f'{h["id"]}: {h["households"]} households', cx0, cy0))
    for wid, village, x, y in clamps(_rows(os.path.join(run_dir, 'land_work_window.tsv'))):
        out.append(_site(f'ob_clamp_{wid}', 'working_site', '*', village, x, y, 0.0, 10, 'logging', f'{village} fells its wood at {wid}', cx0, cy0))
    towers_xy = []
    if ground is not None and size:
        keep_ = lurks(run_dir) + [(float(s_['x']) - cx0, float(s_['y']) - cy0) for s_ in run_sites]
        for s, x, y, rise in towers(seeds, ground, size, roads=list(roads) if roads else None, keep_off=keep_):
            towers_xy.append((x, y))
            cul = s.get('culture') if s.get('culture') in TOWER else 'vlandia'
            head = math.degrees(math.atan2(y - s['y'], x - s['x']))          # its front looks back to the castle
            out.append(_site(f'ob_tower_{s["id"]}', 'tower', cul, s['id'], x, y, head, 8, TOWER[cul], f'{s["id"]} watches from {rise:.0f} m over its country', cx0, cy0))
    for k, t, x, y, head in tolls(bridges, seeds):
        cul = t.get('culture') or 'vlandia'
        out.append(_site(f'ob_toll_{k}', 'toll', cul, t['id'], x, y, head, 5, 'toll', f'{t["id"]} takes pontage at bridge {k}', cx0, cy0))
    if ground is not None and size:
        out += more_sites(run_dir, seeds, cx0, cy0, ground, size, roads, run_sites, towers_xy, sea=sea)
    if discs:
        # the settlements' discs (window metres, wild_build's own): every site clear of them, or marked 'drop' with why
        out, dropped = clear_of(out, discs, cx0, cy0)
        out += [dict(s, drop=why) for s, why in dropped]
    return out


def write_causes(path, ss, stood, cx0=0.0, cy0=0.0, why=None):
    """own_buildings_<scene>.tsv: every site with its cause, and whether wild_build stood it (stood: {id: (x, y)} window
    metres, as wild_build's moved); x, y: window metres."""
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        w = csv.writer(fh, delimiter=TAB, lineterminator='\n')
        fh.write('# id\tkind\tculture\ttemplate\tx\ty\tstands\tcause\twhy_not\n')
        for s in ss:
            at = stood.get(s['id'])
            at_ = at or (s['x'] - cx0, s['y'] - cy0)
            w.writerow([s['id'], s['kind'], s['culture'], s['template'], f'{at_[0]:.1f}', f'{at_[1]:.1f}',
                        int(at is not None), s["cause"], "" if at is not None else (s.get('drop') or (why or {}).get(s["id"], ""))])


# ---------------------------------------------------------------------------------------------- R-134 round 2: every building
ABBEY_RING, ABBEY_ROAD, ABBEY_SEAT, ABBEY_APART = (1500.0, 3500.0), 300.0, 800.0, 3000.0
ABBEY = dict(vlandia='abbey', empire='abbey')
ABBEY_DRY, ABBEY_DRY_R = 2.0, 60.0   # its whole close (the monastery ~45 m, the fit's search) stands 2 m over the sea
BATH_BACK = 150.0   # down its own lane behind the inn: two of our buildings' navmesh quads (block + ring) meet under ~140 m (70 m met them: plan 6, 11-29)
BEACON_SPAN, BEACON_RISE, BEACON_APART = (0.25, 0.75), 8.0, 600.0
MOTTE_FAR, MOTTE_RING, MOTTE_MAX = 2000.0, (300.0, 900.0), 1
WATCH_REACH, WATCH_MIN, WATCH_APART, WATCH_OFF, WATCH_MAX = 600.0, 6, 2000.0, 25.0, 3
PRESS_MIN = 20


def road_points(roads, step=20.0):
    """[(x, y)] window metres: the carriageways' points every step m (roads: [(pts, half)])."""
    out = []
    for pts, _half in roads:
        P = [(float(p[0]), float(p[1])) for p in pts]
        for (ax, ay), (bx, by) in zip(P, P[1:]):
            n = max(1, int(math.hypot(bx - ax, by - ay) / step))
            out += [(ax + (bx - ax) * k / n, ay + (by - ay) * k / n) for k in range(n)]
        if P:
            out.append(P[-1])
    return out


class Near:
    """The nearest of many points, by a bin grid."""

    def __init__(self, pts, cell=200.0):
        self.c, self.b = cell, {}
        for p in pts:
            self.b.setdefault((int(p[0] // cell), int(p[1] // cell)), []).append(p)

    def nearest(self, x, y, reach=2000.0):
        """(distance, point) of the nearest within about reach m; (inf, None) for none."""
        k = int(reach // self.c) + 1
        i0, j0 = int(x // self.c), int(y // self.c)
        best = (float('inf'), None)
        for di in range(-k, k + 1):
            for dj in range(-k, k + 1):
                for p in self.b.get((i0 + di, j0 + dj), ()):
                    d = math.hypot(p[0] - x, p[1] - y)
                    if d < best[0]:
                        best = (d, p)
        return best


def road_distance(x, y, roads):
    """(distance, (px, py)) from (x, y) to the nearest point of any carriageway's centre line (roads: [(pts, half)], window m)."""
    best = (float('inf'), None)
    for pts, _half in roads:
        P = [(float(p[0]), float(p[1])) for p in pts]
        for (ax, ay), (bx, by) in zip(P, P[1:]):
            if min(ax, bx) - best[0] > x or max(ax, bx) + best[0] < x or min(ay, by) - best[0] > y or max(ay, by) + best[0] < y:
                continue
            dx, dy = bx - ax, by - ay
            L = dx * dx + dy * dy
            t = 0.0 if L <= 0 else max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / L))
            qx, qy = ax + t * dx, ay + t * dy
            d = math.hypot(x - qx, y - qy)
            if d < best[0]:
                best = (d, (qx, qy))
    return best


def abbey_paths(stood, roads, ground, radius=22.0, H=None, sp=None, log=print):
    """S5's hook, R-134 (the relay 11-30: "a track to the nearest road"): {abbey id: [(x, y)]} window metres, a footpath from
    each standing ob_abbey_* (stood: {id: (x, y)}) from its yard's edge to the nearest carriageway point. The straight way where no
    8 m of it climbs more than PATH_GRADE; else roads.astar over the heights H (sp m apart) in a box about the two ends; else none
    (gate_faults then fails the plan)."""
    import numpy as np
    out = {}
    for sid in sorted(k for k in stood if str(k).startswith('ob_abbey_')):
        x, y = stood[sid]
        d, q = road_distance(x, y, roads)
        if q is None:
            continue
        ux, uy = (q[0] - x) / max(d, 1e-6), (q[1] - y) / max(d, 1e-6)
        a = (x + ux * (radius + 2.0), y + uy * (radius + 2.0))
        n = max(1, int(math.hypot(q[0] - a[0], q[1] - a[1]) / 8.0))
        line = [(a[0] + (q[0] - a[0]) * k / n, a[1] + (q[1] - a[1]) * k / n) for k in range(n + 1)]
        zs = [ground(*p) for p in line]
        steep = max((abs(z1 - z0) / max(math.hypot(p1[0] - p0[0], p1[1] - p0[1]), 1e-6)
                     for z0, z1, p0, p1 in zip(zs, zs[1:], line, line[1:])), default=0.0)
        if steep <= PATH_GRADE:
            out[sid] = line
            continue
        if H is None or not sp:
            log(f'abbey paths: {sid} has no way to the road (straight is {steep:.2f} steep, no heights to route on)')
            continue
        import roads as roads_
        ny, nx = H.shape
        s_, g_ = (int(round(a[0] / sp)), int(round(a[1] / sp))), (int(round(q[0] / sp)), int(round(q[1] / sp)))
        pad = int(200.0 / sp) + 1
        x0, x1 = max(0, min(s_[0], g_[0]) - pad), min(nx - 1, max(s_[0], g_[0]) + pad)
        y0, y1 = max(0, min(s_[1], g_[1]) - pad), min(ny - 1, max(s_[1], g_[1]) + pad)
        win = np.zeros(H.shape, bool)
        win[y0:y1 + 1, x0:x1 + 1] = True
        cells = roads_.astar(np.ones(H.shape, np.float32), H, sp, s_, g_, PATH_GRADE, window=win)
        if not cells:
            log(f'abbey paths: {sid} has no way to the road (straight is {steep:.2f} steep, and no route under {PATH_GRADE})')
            continue
        out[sid] = [a] + [(cx * sp, cy * sp) for cx, cy in cells[1:-1]] + [q]
    return out


def path_rows(paths, sp):
    """{abbey id: pts} -> ([road segment], [native_land_paths row]) as land growth's own footpaths (lg_PATH_ID+k)."""
    import land_growth_build as lgb
    segs, rows = [], []
    for k, sid in enumerate(sorted(paths)):
        s = lgb._segment(dict(rank=1, kind='footpath', pts=paths[sid]), PATH_ID + k, sp)
        if s is None:
            continue
        s['own'] = sid
        segs.append(s)
        p = s['pts']
        p = list(p[:-1:2]) + [p[-1]]
        rows.append(TAB.join((s['id'], 'footpath', '', '', ' '.join(f'{px:.1f},{py:.1f}' for px, py in p))))
    return segs, rows


def paint_faults(segs, road_segments):
    """[str] for each abbey footpath segment (path_rows) the ground painter would not draw: it must be among road_segments (the
    ways native_ground.build_ground paints, --road-paint-tiers) and paint as a footpath (native_ground.way_kind). A footpath is
    seen as trodden ground, not decals: road_decals' components draw nothing in a built world and the ruts skip footpaths
    (R-122); the paint reads in game (D067, lg_877 0.55, 11-26). Relay 12-01: a track the player cannot see is no track."""
    import native_ground
    ids = {id(s) for s in (road_segments or ())}
    out = []
    for s in segs:
        if id(s) not in ids:
            out.append(f'{s["own"]}: its footpath is not among the painted ways')
        elif native_ground.way_kind(s) != 'footpath' or len(s['pts']) < 2:
            out.append(f'{s["own"]}: its footpath would paint as {native_ground.way_kind(s)}, not a footpath')
    return out


def gate_faults(stood, roads, paths):
    """The relay 11-30 (S8 no longer judges our remote pieces, so these fail the plan): [fault] for every standing ob_tower_*
    over TOWER_GATE m from a carriageway, and every standing ob_abbey_* whose footpath (paths: {id: pts}, window m) does not
    end within PATH_JOIN m of one. stood: {id: (x, y)} window m; roads: [(pts, half)] carriageways."""
    out = []
    for sid in sorted(stood):
        x, y = stood[sid]
        if str(sid).startswith('ob_tower_'):
            d = road_distance(x, y, roads)[0]
            if d > TOWER_GATE:
                out.append(f'{sid} at ({x:.0f},{y:.0f}) stands {d:.0f} m from the nearest carriageway (bar {TOWER_GATE:.0f} m)')
        elif str(sid).startswith('ob_abbey_'):
            p = paths.get(sid)
            if p is None or len(p) < 2:
                out.append(f'{sid} at ({x:.0f},{y:.0f}) has no footpath to a road')
                continue
            d = road_distance(float(p[-1][0]), float(p[-1][1]), roads)[0]
            if d > PATH_JOIN:
                out.append(f'{sid}: its footpath ends {d:.1f} m from a carriageway (bar {PATH_JOIN:.0f} m)')
    return out


def _lowest(ground, x, y, r):
    return min([ground(x, y)] + [ground(x + q * math.cos(k * math.pi / 4), y + q * math.sin(k * math.pi / 4))
                                 for q in (r / 2, r) for k in range(8)])


def _relief(ground, x, y, r=12.0):
    hs = [ground(x + dx, y + dy) for dx, dy in ((0, 0), (r, 0), (-r, 0), (0, r), (0, -r), (r, r), (-r, -r), (r, -r), (-r, r))]
    return max(hs) - min(hs)


def abbeys(seeds, ground, size, near_road, sea=None):
    """A town's abbey (Vlandia, Empire): [(town, x, y)] on a ring ABBEY_RING m out, ABBEY_ROAD m or more off every carriageway and
    ABBEY_SEAT m from every settlement and ABBEY_APART m from another abbey (towns by id): the quiet, level ground a religious
    house was endowed with. The levellest such spot (ties:
    the nearer), every 250 m out on 36 bearings, on dry land (ABBEY_DRY m over the sea ABBEY_DRY_R m round: the sea is the
    levellest ground there is, and three of five abbeys stood in it, plan 11-29); a town with no quiet ground keeps none."""
    seats = [(s['x'], s['y']) for s in seeds if s.get('alive', True) and s.get('kind') in ('village', 'town', 'castle', 'hamlet')]
    out = []
    for t in sorted(seeds, key=lambda s: s['id']):
        if t.get('kind') != 'town' or not t.get('alive', True) or t.get('culture') not in ABBEY:
            continue
        best = None
        r = ABBEY_RING[0]
        while r <= ABBEY_RING[1] + 1e-6:
            for k in range(36):
                x, y = t['x'] + r * math.cos(k * math.pi / 18), t['y'] + r * math.sin(k * math.pi / 18)
                if not (200.0 <= x <= size - 200.0 and 200.0 <= y <= size - 200.0):
                    continue
                if near_road(x, y) < ABBEY_ROAD or any(math.hypot(x - sx, y - sy) < ABBEY_SEAT for sx, sy in seats) or any(
                        math.hypot(x - ax, y - ay) < ABBEY_APART for _t, ax, ay in out):
                    continue
                if sea is not None and _lowest(ground, x, y, ABBEY_DRY_R) < sea + ABBEY_DRY:
                    continue
                key = (round(_relief(ground, x, y), 1), r, k)
                if best is None or key < best[0]:
                    best = (key, x, y)
            r += 250.0
        if best is not None:
            out.append((t, best[1], best[2]))
    return out


def baths(run_sites, cx0, cy0):
    """A mansio keeps a bath: [(inn site, x, y, heading)] BATH_BACK m behind every Imperial inn of the run (window metres; behind =
    away from its road, along its heading)."""
    out = []
    for s in run_sites:
        if s.get('kind') == 'inn' and s.get('culture') == 'empire':
            h = math.radians(float(s.get('heading') or 0.0))
            out.append((s, s['x'] - cx0 + BATH_BACK * math.cos(h), s['y'] - cy0 + BATH_BACK * math.sin(h), float(s.get('heading') or 0.0)))
    return out


def beacons(seeds, ground, size, taken=()):
    """A castle's beacon toward its town: [(castle, town, x, y, rise)] the highest ground on the straight line between them (within
    BEACON_SPAN of the way), BEACON_RISE m or more over the line's mean, BEACON_APART m from any tower (taken) and other beacon."""
    towns = [s for s in seeds if s.get('kind') == 'town' and s.get('alive', True)]
    out, kept = [], list(taken)
    for c in sorted((s for s in seeds if s.get('kind') == 'castle' and s.get('alive', True)), key=lambda s: s['id']):
        if not towns:
            break
        t = min(towns, key=lambda s: (math.hypot(s['x'] - c['x'], s['y'] - c['y']), s['id']))
        pts = []
        for k in range(41):
            f = k / 40.0
            x, y = c['x'] + (t['x'] - c['x']) * f, c['y'] + (t['y'] - c['y']) * f
            if 150.0 <= x <= size - 150.0 and 150.0 <= y <= size - 150.0:
                pts.append((f, ground(x, y), x, y))
        if len(pts) < 20:
            continue
        mean = sum(p[1] for p in pts) / len(pts)
        mid = [p for p in pts if BEACON_SPAN[0] <= p[0] <= BEACON_SPAN[1]]
        if not mid:
            continue
        ok_ = [(p[1], p[2], p[3], p[0]) for p in mid if p[1] - mean >= BEACON_RISE
               and all(math.hypot(p[2] - kx, p[3] - ky) >= BEACON_APART for kx, ky in kept)]
        wide_ = []
        if SIGHT[0] is not None:
            L_ = math.hypot(t['x'] - c['x'], t['y'] - c['y']) or 1.0
            nx_, ny_ = -(t['y'] - c['y']) / L_, (t['x'] - c['x']) / L_
            for k in range(41):
                f = k / 40.0
                if not 0.1 <= f <= 0.9:
                    continue
                for o in range(-int(WIDE['beacon']), int(WIDE['beacon']) + 1, 50):
                    x, y = c['x'] + (t['x'] - c['x']) * f + nx_ * o, c['y'] + (t['y'] - c['y']) * f + ny_ * o
                    if 150.0 <= x <= size - 150.0 and 150.0 <= y <= size - 150.0:
                        z = ground(x, y)
                        if z - mean >= BEACON_RISE and all(math.hypot(x - kx, y - ky) >= BEACON_APART for kx, ky in kept):
                            wide_.append((z, x, y, f))
        pick = _sighted(ok_, c, STATION_TOP['beacon'], lambda p: (p[0], -p[3]), 5.0, wide_) if SIGHT[0] is not None else None
        if pick is None and wide_:
            # (--watch-site never cuts a beacon: with no seen spot, the highest of the wider ring that keeps its distances)
            pick = max(wide_, key=lambda p: (p[0], -p[3]))
        if pick is not None:
            z, x, y, f = pick
        else:
            f, z, x, y = max(mid, key=lambda p: (p[1], -p[0]))
        if z - mean >= BEACON_RISE and all(math.hypot(x - kx, y - ky) >= BEACON_APART for kx, ky in kept):
            out.append((c, t, x, y, z - mean))
            kept.append((x, y))
    return out


def mottes(seeds, ground, size):
    """A manor's motte: the MOTTE_MAX Vlandian villages farthest from every castle (over MOTTE_FAR m), each its lord's old motte
    on the highest ground MOTTE_RING m out (24 bearings, every 100 m): [(village, x, y)]."""
    castles = [(s['x'], s['y']) for s in seeds if s.get('kind') == 'castle' and s.get('alive', True)]
    vs = []
    for v in seeds:
        if v.get('kind') != 'village' or not v.get('alive', True) or v.get('culture') != 'vlandia':
            continue
        d = min((math.hypot(v['x'] - x, v['y'] - y) for x, y in castles), default=float('inf'))
        if d > MOTTE_FAR:
            vs.append((-d, v['id'], v))
    out = []
    for _d, _i, v in sorted(vs, key=lambda t: (t[0], t[1]))[:MOTTE_MAX]:
        best = None
        cands_ = []
        r = MOTTE_RING[0]
        while r <= MOTTE_RING[1] + 1e-6:
            for k in range(24):
                x, y = v['x'] + r * math.cos(k * math.pi / 12), v['y'] + r * math.sin(k * math.pi / 12)
                if 200.0 <= x <= size - 200.0 and 200.0 <= y <= size - 200.0:
                    z = ground(x, y)
                    cands_.append(((z, -r), x, y))
                    if best is None or (z, -r) > best[0]:
                        best = ((z, -r), x, y)
            r += 100.0
        if SIGHT[0] is not None and cands_:
            best = _sighted(cands_, v, STATION_TOP['motte'], lambda p: p[0], 30.0,
                            [((z, -math.hypot(x - v['x'], y - v['y'])), x, y) for z, x, y in _rings(v['x'], v['y'], *WIDE['motte'], size, 200.0, ground)])
        if best is not None:
            out.append((v, best[1], best[2]))
    return out


def watches(lurk_xy, near, towers=()):
    """A watch on the road where outlaws lurk: [(x, y, heading, n)] up to WATCH_MAX, at the road point with the most lurks
    (WATCH_MIN or more) within WATCH_REACH m, WATCH_OFF m off the road on the lurks' side, WATCH_APART m from one another and from
    the castles' towers. near: Near over the road points; heading: from the road to the tower."""
    cand = []
    for x, y in lurk_xy:
        _d, p = near.nearest(x, y, WATCH_REACH)
        if p is None:
            continue
        n = sum(1 for a, b in lurk_xy if math.hypot(a - p[0], b - p[1]) <= WATCH_REACH)
        if n >= WATCH_MIN:
            cand.append((-n, p, (x, y)))
    out, kept = [], list(towers)
    for negn, p, lk in sorted(cand, key=lambda c: (c[0], c[1], c[2])):
        if len(out) >= WATCH_MAX:
            break
        if any(math.hypot(p[0] - kx, p[1] - ky) < WATCH_APART for kx, ky in kept):
            continue
        ux, uy = lk[0] - p[0], lk[1] - p[1]
        n_ = math.hypot(ux, uy) or 1.0
        out.append((p[0] + ux / n_ * WATCH_OFF, p[1] + uy / n_ * WATCH_OFF, math.degrees(math.atan2(uy, ux)), -negn))
        kept.append(p)
    return out


def presses(work_rows, seeds):
    """An olive press for a village with PRESS_MIN or more olive plots: [(village, x, y, n)] at its plot nearest the village."""
    at = {s['id']: (s['x'], s['y']) for s in seeds}
    by = {}
    for r in work_rows:
        if r.get('kind') == 'olive' and r.get('village'):
            by.setdefault(r['village'], []).append((float(r['x']), float(r['y'])))
    out = []
    for v in sorted(by):
        if len(by[v]) < PRESS_MIN or v not in at:
            continue
        x, y = min(by[v], key=lambda p: (math.hypot(p[0] - at[v][0], p[1] - at[v][1]), p))
        out.append((v, x, y, len(by[v])))
    return out


CLEAR_MARGIN = 3 * 32.0 + 12.0     # wild_build.add: a settlement's radius + the building's + three navmesh quads (+ its pad)
CLEAR_MAX = dict(chapel=150.0, church=150.0, bath=0.0)   # how far a site may be pushed out and still read as its cause (else 300)


def clear_of(ss, discs, cx0=0.0, cy0=0.0):
    """Sites pushed straight out from any settlement disc they would stand in (discs [(x, y, R)] window metres), so wild_build
    does not refuse them as near a settlement: (kept, [(site, why)] dropped). A site pushed further than CLEAR_MAX of its kind
    (300 m else) no longer reads as its cause and is dropped."""
    kept, dropped = [], []
    for s in ss:
        x, y = s['x'] - cx0, s['y'] - cy0
        need_r = s['radius'] + CLEAR_MARGIN
        moved = 0.0
        for _ in range(4):
            bad = [(math.hypot(x - dx, y - dy) - (R + need_r), dx, dy) for dx, dy, R in discs]
            bad = [b for b in bad if b[0] < 0]
            if not bad:
                break
            short, dx, dy = min(bad)
            d = math.hypot(x - dx, y - dy) or 1.0
            ux, uy = ((x - dx) / d, (y - dy) / d) if d > 1.0 else (1.0, 0.0)
            x, y = x - ux * short + ux * 1.0, y - uy * short + uy * 1.0
            moved += -short + 1.0
        kind = s['id'].split('_')[1]
        if any(math.hypot(x - dx, y - dy) < R + need_r for dx, dy, R in discs) or moved > CLEAR_MAX.get(kind, 300.0):
            dropped.append((s, f'inside a settlement: {moved:.0f} m out would not read as its cause'))
            continue
        if moved:
            s = dict(s, x=x + cx0, y=y + cy0, cause=s['cause'] + f' (moved {moved:.0f} m clear of a settlement)')
            f = s['line'].split(TAB)
            f[4], f[5] = f'{s["x"]:.1f}', f'{s["y"]:.1f}'
            s['line'] = TAB.join(f)
        kept.append(s)
    return kept, dropped


def lurks(run_dir):
    return [(float(r['x']), float(r['y'])) for r in _rows(os.path.join(run_dir, 'land_places_window.tsv')) if r.get('kind') == 'lurk']


def more_sites(run_dir, seeds, cx0, cy0, ground, size, roads, run_sites, towers_xy, sea=None):
    """Round 2's sites (abbeys, baths, beacons, mottes, road watches, olive presses) as _site rows. roads: [(pts, half)] window
    metres; run_sites: land_growth_places.sites (map metres); towers_xy: the castles' towers (window metres)."""
    out = []
    pts = road_points(roads)
    near = Near(pts)
    near_road = (lambda x, y: near.nearest(x, y, ABBEY_ROAD + 50.0)[0]) if pts else (lambda x, y: float('inf'))
    for t, x, y in abbeys(seeds, ground, size, near_road, sea=sea):
        out.append(_site(f'ob_abbey_{t["id"]}', 'hermitage', t['culture'], t['id'], x, y, 0.0, 22, ABBEY[t['culture']],
                         f'{t["id"]} endows an abbey on quiet ground', cx0, cy0))
    for s, x, y, head in baths(run_sites, cx0, cy0):
        out.append(_site(f'ob_bath_{s["id"]}', 'landmark', 'empire', s.get('owner') or '', x, y, head, 10, 'bath_house',
                         f'the mansio {s["id"]} keeps a bath', cx0, cy0))
    for c, t, x, y, rise in beacons(seeds, ground, size, towers_xy):
        out.append(_site(f'ob_beacon_{c["id"]}', 'beacon', c.get('culture') or 'vlandia', c['id'], x, y, 0.0, 5, 'signal_fire',
                         f'{c["id"]} signals {t["id"]} from {rise:.0f} m over the way', cx0, cy0))
    for v, x, y in mottes(seeds, ground, size):
        out.append(_site(f'ob_motte_{v["id"]}', 'fort', 'vlandia', v['id'], x, y, 0.0, 30, 'motte_and_bailey',
                         f"{v['id']}, far from any castle, keeps its lord's old motte", cx0, cy0))
    for k, (x, y, head, n) in enumerate(watches(lurks(run_dir), near, towers_xy) if pts else ()):
        out.append(_site(f'ob_watch_{k}', 'tower', '*', '', x, y, head, 6, 'road_watch', f'{n} outlaw lurks within {WATCH_REACH:.0f} m of the road',
                         cx0, cy0))
    for v, x, y, n in presses(_rows(os.path.join(run_dir, 'land_work_window.tsv')), seeds):
        out.append(_site(f'ob_press_{v}', 'working_site', '*', v, x, y, 0.0, 8, 'olive_press', f'{v} presses the oil of {n} olive plots', cx0, cy0))
    return out
