"""The city placer (CITIES_1200.md 4.5): a district plan (city_plan.py) and the culture's block catalogue (city_blocks.py)
turned into a layout in the town scene's own frame -- which block stands where, turned how, the gap fillers, garden
walls, villas and landmarks, and the streets -- deterministically (the same plan and catalogue give the same city).

Order:
  1. fronts: along each street marked "front" (and the world's roads through the districts, given by the builder), both
     sides, blocks with their long axis along the street, set back half the street's width plus FRONT_GAP;
  2. gardens and suburbs: garden plots (a garden wall rectangle with a door) behind the street fronts;
  3. back rows: a FILL_STEP grid over each district, blocks turned to the nearest street (native fake houses and small
     houses where no block fits, in the town districts), as long as the district is under its density (built area /
     district area x DENSITY_FULL);
  4. villas: a house in its walled garden, slid off any street;
  5. landmarks at their plan positions: a landmark with a footprint (the hippodrome) is a clear zone for the blocks,
     flattened and solid in the navmesh; "solid": false keeps it walkable (an arch, a gatehouse);
  6. outer walls: wall pieces every pitch along the line (none over water, none across a street or road where no gate
     stands), a tower every tower_every pieces, a gatehouse at each gate, passable;
  7. aqueducts: pieces every span along the line, all at one height (native piers sink into the ground: the channel
     keeps its level), an end piece at the start and a reservoir at the end.
Walls and aqueducts keep blocks off their lines like streets that have no fronts.
A block is refused if any of its outline (grown by BLOCK_GAP) is outside the district, inside the walled core plus its
glacis, in a clear zone or a plaza, within a street's half width plus STREET_GAP, over water, on ground of more than
MAX_SLOPE_RANGE m under it, or overlapping a block already placed; the same block never stands twice within
REPEAT_GAP m.

land(x, y) -> (ground, wet) in scene metres is the builder's (the world's ground and water seen from the scene); the
offline preview uses the scene's own heights inside the scene and calls everything beyond dry land at the scene edge.

  python -I city_place.py <game Modules> <module dir> town_EN1 [--preview out.png]
"""
import argparse
import hashlib
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

FRONT_GAP = 3.0        # m between a street's edge and a block's outline
STREET_GAP = 1.5       # m: no block outline within the street's half width plus this
BLOCK_GAP = 2.0        # m between two blocks' outlines
FRONT_STEP = 4.0       # m along a street between two front blocks
FILL_STEP = 16.0       # m: the back-row grid
DENSITY_FULL = 0.55    # built share of a district at density 1
REPEAT_GAP = 300.0     # m: the same block not twice within this
MAX_SLOPE_RANGE = 5.0  # m of ground range under a placed block (the builder flattens the ground under it)
MAX_LEN, MAX_DEPTH = 85.0, 65.0
GARDEN = (26.0, 20.0)  # m: a garden plot's walls
GARDEN_PIECE = ('empire_garden_wall_a1', 3.5)    # piece, pitch (measured: 3.6 m along, native boxes)
GARDEN_DOOR = 'empire_garden_door_a_close'
# Single houses for the lots no block fits, with their footprints (engine boxes): the native back-row facades first.
FILLERS = (('empire_house_fake_a', 18.4, 18.2), ('empire_house_fake_b', 16.5, 13.8), ('roman_houses_a', 13.5, 13.9),
           ('empire_house_fake_c', 15.0, 12.0))
FILL_KINDS = ('lower_town', 'workshops', 'harbour')


def _h(*a):
    return int(hashlib.md5(repr(a).encode()).hexdigest()[:8], 16) / 0xFFFFFFFF


def _rot(a):
    return np.array([[math.cos(a), -math.sin(a)], [math.sin(a), math.cos(a)]])


def _seg_dist(p, a, b):
    ab = b - a
    t = np.clip(((p - a) @ ab) / max(float(ab @ ab), 1e-9), 0.0, 1.0)
    return np.hypot(*(p - (a + np.outer(t, ab))).T)


def poly_dist(pts, line):
    """Distance from each point to a polyline."""
    d = np.full(len(pts), np.inf)
    for i in range(len(line) - 1):
        d = np.minimum(d, _seg_dist(pts, line[i], line[i + 1]))
    return d


def convex_overlap(a, b):
    """Separating axis test for two convex polygons."""
    for poly in (a, b):
        n = len(poly)
        for i in range(n):
            e = poly[(i + 1) % n] - poly[i]
            ax = np.array([-e[1], e[0]])
            pa, pb = a @ ax, b @ ax
            if pa.max() < pb.min() or pb.max() < pa.min():
                return False
    return True


def grow(poly, d):
    import city_blocks as cb
    return cb.shrink(poly, -d)


def samples(poly, step=6.0):
    import city_blocks as cb
    lo, hi = poly.min(0), poly.max(0)
    gx, gy = np.meshgrid(np.arange(lo[0], hi[0] + step, step), np.arange(lo[1], hi[1] + step, step))
    m = cb.point_in_poly(gx, gy, poly)
    return np.stack([gx[m], gy[m]], -1) if m.any() else poly.mean(0, keepdims=True)


class Layout:
    def __init__(self, plan, core_hull):
        self.plan = plan
        self.core = np.asarray(core_hull, np.float64)
        self.blocks, self.singles, self.gardens, self.streets = [], [], [], []
        self.rejected = {}
        self.used = {}     # block id -> [positions]

    stage = ''

    def refuse(self, why):
        k = f'{self.stage}: {why}' if self.stage else why
        self.rejected[k] = self.rejected.get(k, 0) + 1
        return False


def layout(plan, blocks, core_hull, land, roads=(), log=print):
    """The city's layout (Layout): see the module note. roads: [(polyline scene frame, width m)] -- the world's roads
    near the town, streets too."""
    import city_blocks as cb
    L = Layout(plan, core_hull)
    centre = L.core.mean(0)
    keep_out = grow(L.core, plan.get('glacis', 50.0))
    streets = [(s['line'], float(s['width']), s.get('surface', 'road'), s.get('name', ''), bool(s.get('front', True))) for s in plan.get('streets', [])]
    streets += [(np.asarray(r, np.float64), float(w), 'world_road', 'road', True) for r, w in roads]
    # Outer walls and aqueducts: lines blocks keep off (no fronts).
    for wl in plan.get('walls', []):
        streets.append((np.asarray(wl['line'], np.float64), float(wl.get('keep_off', 14.0)), 'wall', wl.get('name', 'wall'), False))
    for aq in plan.get('aqueducts', []):
        streets.append((np.asarray(aq['line'], np.float64), float(aq.get('keep_off', 12.0)), 'aqueduct', aq.get('name', 'aqueduct'), False))
    L.streets = streets
    zones = [z['outline'] for z in plan.get('clear_zones', [])]
    # A landmark's footprint (the hippodrome) is a clear zone for the blocks.
    feet = {}
    for k, lm in enumerate(plan.get('landmarks', [])):
        if lm.get('footprint'):
            w_, d_ = lm['footprint']
            off = np.asarray(lm.get('offset', (0.0, 0.0)), np.float64)
            yaw = math.radians(lm.get('yaw', 0.0))
            rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * np.array([w_, d_]) / 2 + off) @ _rot(yaw).T + np.asarray(lm['at'], np.float64)
            feet[k] = rect
            zones.append(grow(rect, 6.0))
    plazas = [(np.asarray(lm['at'], np.float64), float(lm.get('plaza', 0))) for lm in plan.get('landmarks', []) if lm.get('plaza')]
    districts = plan.get('districts', [])

    def district_of(p):
        for d in districts:
            if cb.point_in_poly(np.array([p[0]]), np.array([p[1]]), d['outline'])[0]:
                return d
        return None

    def palette(d):
        pal = d.get('palette', {})
        scenes = set(pal.get('scenes') or [])
        return [b for b in blocks if (not scenes or b['scene'] in scenes) and b['relief'] <= pal.get('max_relief', 6.0)
                and b['houses'] >= pal.get('min_houses', 2) and b['size'][0] <= MAX_LEN and b['size'][1] <= MAX_DEPTH]
    pals = {d['name']: palette(d) for d in districts}
    built = {d['name']: 0.0 for d in districts}
    area = {d['name']: max(1.0, _area(d['outline'])) for d in districts}

    def fits(outline, d, block_id=None, where=None):
        g = grow(outline, BLOCK_GAP)
        if not cb.point_in_poly(g[:, 0], g[:, 1], d['outline']).all():
            return L.refuse('outside its district')
        if cb.point_in_poly(g[:, 0], g[:, 1], keep_out).any() or cb.point_in_poly(keep_out[:, 0], keep_out[:, 1], g).any():
            return L.refuse('core and glacis')
        for z in zones:
            if cb.point_in_poly(g[:, 0], g[:, 1], z).any() or cb.point_in_poly(z[:, 0], z[:, 1], g).any():
                return L.refuse('clear zone')
        for c, r in plazas:
            if np.hypot(*(g - c).T).min() < r or cb.point_in_poly(np.array([c[0]]), np.array([c[1]]), g)[0]:
                return L.refuse('plaza')
        sm = samples(outline)
        edge = np.concatenate([sm, g])
        for line, w, _, _, _ in streets:
            if poly_dist(edge, line).min() < w / 2 + STREET_GAP:
                return L.refuse('on a street')
        for o in L.blocks:
            if np.hypot(*(o['centre'] - outline.mean(0))) < 160 and convex_overlap(g, o['outline']):
                return L.refuse('another block')
        for gd in L.gardens:
            if convex_overlap(g, gd['outline']):
                return L.refuse('a garden')
        for s_ in L.singles:
            if 'outline' in s_ and np.hypot(*(s_['at'] - outline.mean(0))) < 90 and convex_overlap(g, s_['outline']):
                return L.refuse('a house')
        hs = [land(float(x), float(y)) for x, y in sm]
        if any(wet for _, wet in hs):
            return L.refuse('water')
        gr = [h for h, _ in hs]
        if max(gr) - min(gr) > MAX_SLOPE_RANGE:
            return L.refuse('steep')
        if block_id is not None and any(np.hypot(*(np.asarray(q) - where)) < REPEAT_GAP for q in L.used.get(block_id, ())):
            return L.refuse('repeat within 300 m')
        return float(np.median(gr))

    def put(b, at, theta, d, how):
        o = np.asarray(b['outline'], np.float64)
        c = np.asarray(b['centre'], np.float64)
        rot = theta - b['axis']
        placed = (o - c) @ _rot(rot).T + at
        g = fits(placed, d, b['id'], at)
        if g is False:
            return False
        L.blocks.append(dict(block=b['id'], scene=b['scene'], at=at.copy(), theta=theta, rot=rot, outline=placed, centre=placed.mean(0),
                             ground=g, district=d['name'], how=how, size=b['size'], houses=b['houses'], spots=b['spots']))
        L.used.setdefault(b['id'], []).append(at.copy())
        built[d['name']] += _area(placed)
        return True

    def order(pal, *key):
        return sorted(pal, key=lambda b: _h(b['id'], *key))
    # 1. Fronts.
    L.stage = 'front'
    for line, w, surface, name, front in streets:
        if not front:
            continue
        seg = np.diff(line, axis=0)
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*seg.T))])
        for side in (1, -1):
            s = 0.0
            while s < cum[-1]:
                i = min(max(int(np.searchsorted(cum, s)) - 1, 0), len(seg) - 1)
                u = seg[i] / (np.hypot(*seg[i]) or 1.0)
                n = np.array([-u[1], u[0]]) * side
                p = line[i] + u * (s - cum[i])
                d = district_of(p + n * (w / 2 + 20))
                if d is None or built[d['name']] >= area[d['name']] * DENSITY_FULL * d.get('density', 0.7):
                    s += 10.0
                    continue
                theta = math.atan2(u[1], u[0]) + (math.pi if _h(name, side, round(s)) < 0.5 else 0.0)
                done = False
                for b in order(pals[d['name']], name, side, round(s))[:80]:
                    depth, length = b['size'][1], b['size'][0]
                    for back in (0.0, 4.0):
                        at = p + n * (w / 2 + FRONT_GAP + depth / 2 + BLOCK_GAP + back) + u * (length / 2)
                        if put(b, at, theta, d, 'front'):
                            s += length + FRONT_STEP
                            done = True
                            break
                    if done:
                        break
                if not done:
                    s += 8.0
    # 2. Garden plots in gardens and suburbs (before the back rows there: the plots are what those districts are made of).
    L.stage = 'garden'
    for d in districts:
        if d['kind'] not in ('gardens', 'suburb'):
            continue
        o = d['outline']
        lo, hi = o.min(0), o.max(0)
        for gx in np.arange(lo[0] + 8, hi[0], 18.0):
            for gy in np.arange(lo[1] + 8, hi[1], 18.0):
                for k in range(3):
                    sz = (GARDEN[0] * (0.8 + 0.4 * _h('gw', gx, gy, k)), GARDEN[1] * (0.8 + 0.4 * _h('gd', gx, gy, k)))
                    p = np.array([gx + (_h('gx', gx, gy, k) - 0.5) * 10, gy + (_h('gy', gx, gy, k) - 0.5) * 10])
                    ang = _h('ga', gx, gy, k) * 0.6
                    rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * np.array(sz) / 2) @ _rot(ang).T + p
                    g = fits(rect, d)
                    if g is False:
                        continue
                    L.gardens.append(dict(at=p, theta=ang, size=sz, outline=rect, ground=g, district=d['name']))
                    break
    # 3. Back rows.
    L.stage = 'fill'
    for d in districts:
        o = d['outline']
        lo, hi = o.min(0), o.max(0)
        for gx in np.arange(lo[0], hi[0], FILL_STEP):
            for gy in np.arange(lo[1], hi[1], FILL_STEP):
                if built[d['name']] >= area[d['name']] * DENSITY_FULL * d.get('density', 0.7):
                    break
                p = np.array([gx + (_h('fx', gx, gy) - 0.5) * 8, gy + (_h('fy', gx, gy) - 0.5) * 8])
                if not cb.point_in_poly(np.array([p[0]]), np.array([p[1]]), o)[0]:
                    continue
                # Turned to the nearest street.
                best = None
                for line, w, _, _, _ in streets:
                    for i in range(len(line) - 1):
                        dd = float(_seg_dist(p[None], line[i], line[i + 1])[0])
                        if best is None or dd < best[0]:
                            best = (dd, line[i + 1] - line[i])
                theta = math.atan2(best[1][1], best[1][0]) if best else _h('ft', gx) * 6.28
                done = False
                for b in order(pals[d['name']], 'fill', round(gx), round(gy))[:60]:
                    for th in (theta, theta + math.pi / 2):
                        if put(b, p, th, d, 'fill'):
                            done = True
                            break
                    if done:
                        break
                if not done and d['kind'] in FILL_KINDS:
                    for pf, fw, fd in sorted(FILLERS, key=lambda f: _h(f[0], round(gx), round(gy))):
                        rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * np.array([fw, fd]) / 2) @ _rot(theta).T + p
                        g = fits(rect, d)
                        if g is not False:
                            L.singles.append(dict(prefab=pf, at=p.copy(), yaw=theta, ground=g, kind='filler', outline=rect, district=d['name']))
                            built[d['name']] += fw * fd
                            break
    # 4. Villas, slid off the streets and roads.
    for v in plan.get('villas', []):
        at = np.asarray(v['at'], np.float64)
        w_, d_ = v.get('garden', [40, 34])
        for k in range(12):
            far = min((poly_dist(at[None], line)[0] - w / 2 for line, w, _, _, _ in streets), default=99.0)
            if far > max(w_, d_) / 2 + 6:
                break
            away = at - centre
            at = at + away / (np.hypot(*away) or 1.0) * 12.0
        yaw = math.radians(v.get('yaw', 0.0))
        rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * np.array([w_, d_]) / 2) @ _rot(yaw).T + at
        g, wet = land(float(at[0]), float(at[1]))
        if wet:
            L.refuse('villa on water')
            continue
        L.singles.append(dict(prefab=v['house'], at=at, yaw=yaw, ground=g, kind='villa'))
        L.gardens.append(dict(at=at, theta=yaw, size=(w_, d_), outline=rect, ground=g, district='villas'))
    # 5. Landmarks.
    for k, lm in enumerate(plan.get('landmarks', [])):
        at = np.asarray(lm['at'], np.float64)
        g, wet = land(float(at[0]), float(at[1]))
        one = dict(prefab=lm['prefab'], at=at, yaw=math.radians(lm.get('yaw', 0.0)), ground=g, kind='landmark', name=lm.get('name'),
                   solid=bool(lm.get('solid', True)))
        if k in feet:
            sm = samples(feet[k], 10.0)
            one.update(outline=feet[k], ground=float(np.median([land(float(x), float(y))[0] for x, y in sm])))
        L.singles.append(one)
    # 6. Outer walls.
    for wl in plan.get('walls', []):
        _walls(L, wl, land, streets)
    # 7. Aqueducts.
    for aq in plan.get('aqueducts', []):
        _aqueduct(L, aq, land)
    log(f"city {plan['settlement']}: {len(L.blocks)} blocks ({sum(1 for b in L.blocks if b['how'] == 'front')} on street fronts), "
        f"{len(L.gardens)} walled gardens and villas, {len(L.singles)} landmarks and houses; built share "
        + ', '.join(f"{k} {built[k] / area[k]:.0%}" for k in built) + f"; refused {dict(sorted(L.rejected.items(), key=lambda kv: -kv[1]))}")
    return L


def _along(line, step, start=0.0):
    """Points every step m along a polyline from start: (point, unit direction, distance)."""
    seg = np.diff(line, axis=0)
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*seg.T))])
    s = start
    while s <= cum[-1] + 1e-6:
        i = min(max(int(np.searchsorted(cum, s)) - 1, 0), len(seg) - 1)
        u = seg[i] / (np.hypot(*seg[i]) or 1.0)
        yield line[i] + u * (s - cum[i]), u, s
        s += step


def _project(line, p):
    """(distance along a polyline of the point on it nearest p, the line's length)."""
    seg = np.diff(line, axis=0)
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*seg.T))])
    best = (np.inf, 0.0)
    for i in range(len(seg)):
        L2 = float(seg[i] @ seg[i]) or 1e-9
        t = float(np.clip((p - line[i]) @ seg[i] / L2, 0.0, 1.0))
        d = float(np.hypot(*(line[i] + t * seg[i] - p)))
        if d < best[0]:
            best = (d, cum[i] + t * math.sqrt(L2))
    return best[1], float(cum[-1])


def _at(line, s):
    seg = np.diff(line, axis=0)
    cum = np.concatenate([[0.0], np.cumsum(np.hypot(*seg.T))])
    i = min(max(int(np.searchsorted(cum, s)) - 1, 0), len(seg) - 1)
    u = seg[i] / (np.hypot(*seg[i]) or 1.0)
    return line[i] + u * (s - cum[i]), u


def _walls(L, wl, land, streets):
    """An outer wall's pieces, towers and gatehouses (singles). The line is cut at its openings -- each gate (its width)
    and each street or road crossing with no gate (the street's width + 4 m) -- and every stretch between two is filled
    with pieces from both its ends (the last one overlapping its neighbour), so the wall meets each gatehouse; a piece
    over water is left out (the wall ends at the shore)."""
    line = np.asarray(wl['line'], np.float64)
    pitch = float(wl.get('pitch', 20.0))
    piece, tower = wl.get('piece', 'empire_wall_a'), wl.get('tower', 'empire_wall_tower_a')
    every = int(wl.get('tower_every', 4))
    total = _project(line, line[-1])[1]
    openings = [(_project(line, np.asarray(g['at'], np.float64))[0], float(g.get('width', 22.0)), g) for g in wl.get('gates', [])]
    for sl, w, surface, _, _ in streets:
        if surface == 'wall':
            continue   # (an aqueduct crossing is an opening too: the wall stops under its arches)
        hits = [s_ for p, u, s_ in _along(line, 2.0) if poly_dist(p[None], sl)[0] < w / 2]
        if hits:
            c = float(np.median(hits))
            if all(abs(c - o[0]) > o[1] / 2 + 6.0 for o in openings):
                openings.append((c, w + 4.0, None))
    openings.sort(key=lambda o: o[0])
    cuts = [0.0] + [v for s_, w, _ in openings for v in (s_ - w / 2, s_ + w / 2)] + [total]
    n = 0
    for a_, b_ in zip(cuts[::2], cuts[1::2]):
        if b_ - a_ < 4.0:
            continue
        k = max(1, int((b_ - a_) // pitch))
        centres = [a_ + pitch / 2 + i * pitch for i in range(k)]
        if b_ - a_ > k * pitch + 1.0:
            centres.append(b_ - pitch / 2)
        for c in centres:
            p, u = _at(line, min(max(c, 0.0), total))
            g, wet = land(float(p[0]), float(p[1]))
            if wet:
                continue
            yaw = math.atan2(u[1], u[0])
            rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * np.array([pitch, 3.0]) / 2) @ _rot(yaw).T + p
            L.singles.append(dict(prefab=piece, at=p, yaw=yaw, ground=g, kind='wall', outline=rect))
            n += 1
            if every and n % every == 0 and c + pitch / 2 < b_ - 1.0:
                q, _ = _at(line, c + pitch / 2)
                gq, wq = land(float(q[0]), float(q[1]))
                if not wq:
                    rect = (np.array([[-1, -1], [1, -1], [1, 1], [-1, 1]]) * 4.5) @ _rot(yaw).T + q
                    L.singles.append(dict(prefab=tower, at=q, yaw=yaw, ground=gq, kind='tower', outline=rect))
    for s_, gw, gd in openings:
        if gd is None:
            continue
        at, u = _at(line, s_)   # on the line; the gatehouse's passage runs along its forward axis, across the wall
        g, _ = land(float(at[0]), float(at[1]))
        L.singles.append(dict(prefab=gd.get('prefab', 'empire_gatehouse_b'), at=at, yaw=math.atan2(u[1], u[0]), ground=g, kind='gate',
                              name=gd.get('name'), solid=False))


def _aqueduct(L, aq, land):
    """An aqueduct's pieces (singles, z fixed): every span m along the line, the piece's x axis along it, all at the
    lowest ground under the line less sink m; an end piece at the start, a reservoir at the end on its own ground."""
    line = np.asarray(aq['line'], np.float64)
    span = float(aq.get('span', 89.0))
    pts = list(_along(line, span, span / 2))
    if not pts:
        return
    ground = [land(float(p[0]), float(p[1]))[0] for p, _, _ in _along(line, 5.0)]
    z = min(ground) - float(aq.get('sink', 8.0))
    for p, u, _ in pts:
        L.singles.append(dict(prefab=aq.get('piece', 'empire_aqueduct'), at=p, yaw=math.atan2(u[1], u[0]), ground=z, z=z, kind='aqueduct', solid=False))
    p0, u0, _ = next(_along(line, span))
    L.singles.append(dict(prefab=aq.get('end', 'empire_aqueduct_end'), at=line[0].copy(), yaw=math.atan2(u0[1], u0[0]), ground=z, z=z,
                          kind='aqueduct', solid=False))
    if aq.get('reservoir', 'empire_aqueduct_end_reservoir'):
        e = line[-1]
        u = (line[-1] - line[-2]) / (np.hypot(*(line[-1] - line[-2])) or 1.0)
        g, _ = land(float(e[0]), float(e[1]))
        L.singles.append(dict(prefab=aq.get('reservoir', 'empire_aqueduct_end_reservoir'), at=e.copy(), yaw=math.atan2(u[1], u[0]),
                              ground=g, z=g - float(aq.get('reservoir_sink', 6.0)), kind='aqueduct', solid=False))


def _area(poly):
    x, y = poly[:, 0], poly[:, 1]
    return 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))


def garden_pieces(gd):
    """The garden wall pieces of a walled garden or villa: (prefab, x, y, yaw rad) round its rectangle, a door in the
    side facing its centre's nearest street left to the placer's caller (here: the first side's middle)."""
    pf, pitch = GARDEN_PIECE
    w, d = gd['size']
    R = _rot(gd['theta'])
    out = []
    corners = np.array([[-w / 2, -d / 2], [w / 2, -d / 2], [w / 2, d / 2], [-w / 2, d / 2]])
    for k in range(4):
        a, b = corners[k], corners[(k + 1) % 4]
        L_ = float(np.hypot(*(b - a)))
        u = (b - a) / L_
        n = int(L_ // pitch)
        for i in range(n):
            q = a + u * (pitch * (i + 0.5))
            if k == 0 and i == n // 2:
                out.append((GARDEN_DOOR, *(R @ q + gd['at']), gd['theta'] + math.atan2(u[1], u[0])))
                continue
            out.append((pf, *(R @ q + gd['at']), gd['theta'] + math.atan2(u[1], u[0]) + math.pi / 2))
    return out


def preview(L, plan, path, land=None, blocks_by_id=None):
    """A top view of the layout: districts, core and glacis, streets, blocks (houses red), gardens, landmarks."""
    from PIL import Image, ImageDraw
    import xml.etree.ElementTree as ET
    import city_blocks as cb
    c = L.core.mean(0)
    R0 = plan['radius'] + 60
    S = 1200
    k = S / (2 * R0)
    img = Image.new('RGB', (S, S), (250, 250, 244))
    dr = ImageDraw.Draw(img)
    T = lambda x, y: ((x - c[0] + R0) * k, (c[1] + R0 - y) * k)   # noqa: E731
    if land is not None:
        for gx in np.arange(c[0] - R0, c[0] + R0, 8):
            for gy in np.arange(c[1] - R0, c[1] + R0, 8):
                _, wet = land(float(gx), float(gy))
                if wet:
                    a = T(gx, gy + 8)
                    dr.rectangle([a, (a[0] + 8 * k, a[1] + 8 * k)], fill=(170, 200, 235))
    cols = dict(lower_town=(240, 225, 200), workshops=(235, 215, 225), harbour=(205, 225, 240), gardens=(215, 235, 205), suburb=(230, 235, 210))
    for d in plan['districts']:
        dr.polygon([T(x, y) for x, y in d['outline']], fill=cols.get(d['kind'], (230, 230, 230)), outline=(150, 150, 150))
        m = d['outline'].mean(0)
        dr.text(T(m[0], m[1]), d['name'], fill=(90, 90, 90))
    dr.ellipse([T(c[0] - plan['radius'], c[1] + plan['radius']), T(c[0] + plan['radius'], c[1] - plan['radius'])], outline=(120, 120, 120))
    dr.polygon([T(x, y) for x, y in grow(L.core, plan.get('glacis', 50))], outline=(220, 120, 120))
    dr.polygon([T(x, y) for x, y in L.core], fill=(225, 205, 190), outline=(180, 0, 0))
    for z in plan.get('clear_zones', []):
        dr.polygon([T(x, y) for x, y in z['outline']], outline=(200, 120, 0))
    for line, w, surface, name, _ in L.streets:
        dr.line([T(x, y) for x, y in line], fill=(120, 110, 100) if surface == 'paved' else (160, 120, 80) if surface != 'world_road' else (150, 70, 20),
                width=max(1, int(w * k)))
    for b in L.blocks:
        dr.polygon([T(x, y) for x, y in b['outline']], outline=(60, 60, 60), fill=(250, 240, 230) if b['how'] == 'front' else (245, 245, 240))
        if blocks_by_id is not None:
            src = blocks_by_id[b['block']]
            cc = np.asarray(src['centre'])
            for (x, y, _), text in zip(src['root_pos'], src['roots']):
                name = ET.fromstring(text).get('prefab') or ''
                if cb.HOUSE.search(name):
                    q = (np.array([x, y]) - cc) @ _rot(b['rot']).T + b['at']
                    a = T(*q)
                    dr.ellipse([a[0] - 2, a[1] - 2, a[0] + 2, a[1] + 2], fill=(200, 40, 40))
    for gd in L.gardens:
        dr.polygon([T(x, y) for x, y in gd['outline']], outline=(60, 130, 60))
    for s_ in L.singles:
        a = T(*s_['at'])
        dr.rectangle([a[0] - 4, a[1] - 4, a[0] + 4, a[1] + 4], fill=(30, 30, 160) if s_['kind'] == 'landmark' else (120, 60, 160))
    dr.text((8, 8), f"{plan['settlement']} {plan['tier']} {plan['culture']}: {len(L.blocks)} blocks, {len(L.gardens)} gardens/villas; radius {plan['radius']} m", fill=(0, 0, 0))
    img.save(path)


def scene_land(st):
    """Offline: the town scene's own ground and water (its water level), beyond the scene dry at the scene's edge."""
    lim = (st.nx - 1.001) * st.spacing, (st.ny - 1.001) * st.spacing
    water = st.water if st.water is not None and st.water > -50 else -1e9

    def land(x, y):
        x_, y_ = min(max(x, 0.0), lim[0]), min(max(y, 0.0), lim[1])
        h = float(st.scene_height(x_, y_))
        inside = (x_ == x and y_ == y)
        return h, bool(inside and h < water + 0.3)
    return land


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('settlement')
    ap.add_argument('--preview', default='')
    a = ap.parse_args()
    import nmg
    import rnm
    import settlements as stl
    import city_blocks as cb
    import city_extent as ce
    import city_plan as cp
    plan = cp.load(a.settlement)
    st = stl.load(a.game_modules, a.module_dir, 50.0, stl.scene_obj_dirs_for(a.game_modules, True), nmg, rnm, only={a.settlement}, naval=True)[0]
    w = ce.walled(st)
    for line in cp.checks(plan, w[0], st.center):
        print('plan:', line)
    blocks = cb.catalogue(a.game_modules, a.module_dir, plan['culture'])
    land = scene_land(st)
    L = layout(plan, blocks, w[0], land)
    if a.preview:
        preview(L, plan, a.preview, land=land, blocks_by_id={b['id']: b for b in blocks})
        print('preview:', a.preview)


if __name__ == '__main__':
    main()
