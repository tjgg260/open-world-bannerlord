"""D158 builder half (--farm-yard-rows, off; relay split 12-01, contract roadmap/D158_FARM_WORK.md): a lived farmstead's own work
sites as native_worksites rows, so its household works its yard (R-140's runtime half, switch farm_yard_work, reads them).

Player moment: I ride past a farmstead at mid-morning; a man splits logs at the woodpile, a woman hoes the garden, someone forks
hay to the beasts, and they go indoors at dusk. (Pillar: people with routines.)

Each lived farmstead (land_places fate lived_in) gets, in 13 tab columns
  kind x y z facing_deg village radius crop furlong home_x home_y home_z farm
(the first 9 as every row; crop and furlong empty; home: a point HOME_OUT m outside the house's door, farm_variety.DOORS, the
same for all the farm's rows; farm: its land_places id):
  woodpile        at the farm's wood heap (its yard's bd_wood_heap_* / bd_log_and_axe), else beside the door;
  kitchen_garden  on the garth's kitchen garden (land_growth_build.garths), else behind the house;
  yard            by its beasts (livestock.py rows: the cows' or pigs' night place, else the hens' day yard), when it has any.
(No kit places a well, so no well rows.) Every centre keeps its radius + CLEAR m off the farm's own pieces and lies within REACH m
of the farm's place point (P7's yard reach); a row that can't is left out and counted."""
import collections
import math

import farm_variety as fv

TAB = '\t'
RADIUS = {'woodpile': 3.0, 'kitchen_garden': 4.0, 'yard': 3.5}
REACH = 45.0          # m from the place point (people.py P7)
CLEAR = 1.0           # m past a site's radius off every piece of its farm
HOME_OUT = 1.25       # m out from the door (the contract: 1.0-1.5)
WOOD = ('bd_wood_heap_', 'bd_log_and_axe')
BEASTS = (('cows', 'night'), ('pigs', 'night'), ('hens', 'day'))
HEADER = '# kind x y z facing_deg village_id radius crop furlong home_x home_y home_z farm (countryside.py; farm_yard_rows.py D158)'


def facing(fx, fy):
    """The heading of (fx, fy) in WorkSites' degrees: 0 = +y, anticlockwise (countryside.worksite_rows)."""
    return math.degrees(math.atan2(-fx, fy)) % 360.0


def dist_poly(p, poly):
    """Distance from p to a convex polygon given by its corners in order (0 inside)."""
    px, py = p
    n = len(poly)
    sides, best = [], float('inf')
    for k in range(n):
        ax, ay = float(poly[k][0]), float(poly[k][1])
        bx, by = float(poly[(k + 1) % n][0]), float(poly[(k + 1) % n][1])
        ex, ey = bx - ax, by - ay
        L2 = ex * ex + ey * ey or 1e-12
        t = max(0.0, min(1.0, ((px - ax) * ex + (py - ay) * ey) / L2))
        best = min(best, math.hypot(px - ax - t * ex, py - ay - t * ey))
        sides.append(ex * (py - ay) - ey * (px - ax))
    if all(v >= 0 for v in sides) or all(v <= 0 for v in sides):
        return 0.0
    return best


def _clear(c, polys, r, away):
    """Push the centre c along `away` until it keeps r + CLEAR off every polygon; None when 30 m is not enough."""
    ux, uy = away
    n = math.hypot(ux, uy) or 1.0
    ux, uy = ux / n, uy / n
    x, y = c
    for _ in range(61):
        if all(dist_poly((x, y), q) >= r + CLEAR for q in polys):
            return (x, y)
        x, y = x + ux * 0.5, y + uy * 0.5
    return None


def _out(poly, centre, toward, d):
    """The point d m outside the polygon on the line from its centre toward `toward`."""
    ux, uy = toward[0] - centre[0], toward[1] - centre[1]
    n = math.hypot(ux, uy) or 1.0
    ux, uy = ux / n, uy / n
    t = 0.0
    while t < 60.0 and dist_poly((centre[0] + ux * t, centre[1] + uy * t), poly) == 0.0:
        t += 0.25
    return (centre[0] + ux * (t + d), centre[1] + uy * (t + d))


def rows(sites, placed, lp_ids, places, ground, livestock=(), gardens=None):
    """(lines, counts). sites: land_growth_build.pieces' placed sites (window m; with 'house', 'house_yaw'); placed: its
    (prefab, x, y, z, yaw rad, site) pieces; lp_ids: the run features' land_places ids (land_growth_places.ids); places:
    {lp id: dict(x, y, owner, fate)}; ground(x, y): window metres; livestock: livestock.plan's rows; gardens: {site id: (x, y, r)}
    window metres."""
    counts = collections.Counter()
    pieces = collections.defaultdict(list)
    for pf, x, y, _z, yaw, sid in placed or ():
        pieces[str(sid).split('#')[0]].append((pf, float(x), float(y), float(yaw)))
    beasts = collections.defaultdict(dict)
    for r in livestock or ():
        beasts[r['farm']].setdefault(r['kind'], r)
    cat = fv.catalogue()
    out = []
    for s in sites or ():
        if s.get('kit') != 'farmstead' or s.get('feature') is None or not s.get('house'):
            continue
        lp = lp_ids[s['feature']] if 0 <= s['feature'] < len(lp_ids) else None
        pl = places.get(lp)
        if pl is None or pl.get('fate') != 'lived_in':
            counts['not a lived farm'] += 1
            continue
        sid, house, yaw = s['id'], s['house'], float(s['house_yaw'])
        hx, hy = float(s['at'][0]), float(s['at'][1])
        hpoly = fv.poly(house, hx, hy, math.degrees(yaw))
        polys = [fv.poly(pf, x, y, math.degrees(yw)) for pf, x, y, yw in pieces[sid] if fv.base(pf) in cat]
        place = (float(pl['x']), float(pl['y']))
        d = fv.door(house, hx, hy, yaw, grow=HOME_OUT)
        if d is not None:
            home = d[1]
            counts['home at the door'] += 1
        else:
            to = place if math.hypot(place[0] - hx, place[1] - hy) > 1.0 else (hx, hy + 1.0)
            home = _out(hpoly, (hx, hy), to, HOME_OUT)
            counts['home at the wall (no measured door)'] += 1
        dirx, diry = home[0] - hx, home[1] - hy
        want = []
        # the woodpile: at the yard's wood heap, else beside the door
        heap = next(((x, y) for pf, x, y, _ in pieces[sid] if fv.base(pf).startswith(WOOD)), None)
        if heap is not None:
            want.append(('woodpile', heap, (heap[0] - hx, heap[1] - hy), heap))
        else:
            side = (home[0] - diry * 0.6 + dirx * 0.4, home[1] + dirx * 0.6 + diry * 0.4)
            want.append(('woodpile', side, (side[0] - hx, side[1] - hy), None))
        # the kitchen garden: the garth's own, else behind the house
        g = (gardens or {}).get(sid)
        if g is not None:
            want.append(('kitchen_garden', (float(g[0]), float(g[1])), (g[0] - hx, g[1] - hy), (hx, hy)))
        else:
            back = (hx - dirx, hy - diry)
            want.append(('kitchen_garden', back, (back[0] - hx, back[1] - hy), (hx, hy)))
        # the yard: by its beasts
        for kind, when in BEASTS:
            r = beasts[sid].get(kind)
            if r is not None:
                p = (float(r[when][0]), float(r[when][1]))
                want.append(('yard', p, (p[0] - hx, p[1] - hy), p))
                break
        for kind, c, away, look in want:
            rad = RADIUS[kind]
            c2 = _clear(c, polys + [hpoly], rad, away)
            if c2 is None:
                counts[f'{kind} left out: no clear ground'] += 1
                continue
            if math.hypot(c2[0] - place[0], c2[1] - place[1]) > REACH:
                counts[f'{kind} left out: over {REACH:.0f} m from the place'] += 1
                continue
            lx, ly = (look[0] - c2[0], look[1] - c2[1]) if look is not None else (c2[0] - hx, c2[1] - hy)
            if math.hypot(lx, ly) < 0.1:
                lx, ly = c2[0] - hx, c2[1] - hy
            out.append(TAB.join((kind, f'{c2[0]:.1f}', f'{c2[1]:.1f}', f'{float(ground(*c2)):.2f}', f'{facing(lx, ly):.0f}',
                                 str(pl.get('owner') or ''), f'{rad:g}', '', '', f'{home[0]:.1f}', f'{home[1]:.1f}',
                                 f'{float(ground(*home)):.2f}', lp)))
            counts[f'{kind} rows'] += 1
    return out, counts


def read_places(path):
    """{lp id: dict(x, y, owner, fate)} from a run's land_places_window.tsv (its last '#' line with tabs names the columns)."""
    cols, out = None, {}
    with open(path, encoding='utf-8') as fh:
        for line in fh.read().splitlines():
            if line.startswith('#'):
                if TAB in line:
                    cols = line[1:].strip().split(TAB)
                continue
            if line and cols:
                r = dict(zip(cols, line.split(TAB)))
                try:
                    out[r['id']] = dict(x=float(r['x']), y=float(r['y']), owner=r.get('owner') or '', fate=r.get('fate') or '')
                except (KeyError, ValueError):
                    continue
    return out
