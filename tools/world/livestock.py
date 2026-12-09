"""R-145 livestock on the land: which beasts each farm keeps, where they spend the night and the day, and the drove between
(builder flag --livestock, off; tools/design/LIVESTOCK.md). Writes native_livestock_<scene>.tsv, read by the game's
Gameplay/Wildlife/WildlifeLogic.Farms.cs (switch farm_livestock).

Who lives where comes from the farm itself (land_growth_build.pieces' sites and pieces) and S5's land use round it:
  hens   every farm; more with a hen run (R-138's cwe_pb_hen_run); by day in the yard before the house.
  geese  a farm with water (land use 'water', or the river field) within GOOSE_WATER m; by day at the water's edge.
  cows   a farmstead with a cattle shed (cwe_pb_cattle_shed*), or a holder's farmstead / a cottage with grazing (pasture,
         meadow) within COW_GRAZE m; none in the Khuzait steppe farms (the horse herds are theirs), one at an Aserai farmstead;
         by day on the nearest grazing.
  pigs   a farm with wood (wood, managed_wood) within PIG_WOOD m, not Aserai; by day at the wood's edge.
  sheep  not a farm's: the village flock with its shepherd (WorkLife, pasture_flocks; the seasons: pasture_flocks_seasons).

Night: the beasts are housed (coop, byre, sty), so the night place is the house's door: outside the PB pieces' gate (their pens are
cut out of the navmesh whole, land_growth_build's nav_obstacles, so no beast can stand inside one), else beside the farm's hut, clear
of every piece. The game shows them only while they walk out, are out, or walk home (LivestockRules: Going, Out, Coming).

Every spot and drove is judged here, the rules R-132/R-140 use for people: a spot not in water, own ground, or a piece's footprint,
ROAD_GAP clear of a carriageway, above the sea; a drove (the straight line night -> day, every 2 m) through no water and no piece; a
road may be crossed (counted). A kind whose spots fail is left out, with its reason counted.

Coordinates are the window's (scene) metres, as the land-growth pieces."""
import collections
import hashlib
import os

import numpy as np

LU = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']
ON = [False]           # --livestock

GOOSE_WATER = 90.0     # m from the house to the water's edge at most
COW_GRAZE = 150.0      # m to the grazing at most
PIG_WOOD = 260.0       # m to the wood's edge at most
MIN_DAY = 12.0         # m: a day spot at least this far from the night place (else they would not walk)
ROAD_GAP = 3.5         # m between a spot and a carriageway's edge (land_growth_build.ROAD_GAP)
PIECE_GAP = 1.0        # m between a spot and any piece's footprint
DROVE_STEP = 2.0       # m between the straight drove's samples (its road crossings)
DROVE_MARGIN = 40.0    # m round the night place and the day spot the way round may go
DROVE_DETOUR = 2.0     # the way round at most this many times the straight (grid) way
CANDIDATES = 8         # day spots tried, nearest first
YARD_FRONT = 9.0       # m before the house (+y, the kit's front) the hens' yard lies

# The PB pieces' doors, in the piece's own frame (Prefabs/cwe_pb_farm.xml: pb_barn_door at (2.36, -2.89), the hen run's door at
# (2.24, 2.82)), and a step outside each, where the beasts come out.
DOORS = {'cwe_pb_cattle_shed': (2.4, -5.6), 'cwe_pb_cattle_shed_long': (2.4, -5.6), 'cwe_pb_hen_run': (2.3, 4.8)}
SHEDS = ('cwe_pb_cattle_shed', 'cwe_pb_cattle_shed_long')
HUTS = ('hut_a', 'hut_b', 'hut_c')

HEADER = '# kind night_x night_y night_z day_x day_y day_z count farm village (livestock.py, R-145; scene metres)'


def roll(*key):
    return int(hashlib.sha1(repr(key).encode()).hexdigest()[:8], 16) / 0x100000000


def _base(key):
    return key.split('@')[0]


def _scale(key):
    return float(key.split('@')[1]) if '@' in key else 1.0


def stock(site, has_shed, long_shed, has_run, water_near, graze_near, wood_near):
    """[(kind, count)] a farm keeps, by its kind, standing, culture and land. Deterministic by the site's id."""
    sid, kit = site['id'], site.get('kit')
    cu = site.get('culture') or ''
    holder = kit == 'farmstead'
    out = []
    out.append(('hens', (5 if holder else 3) + (2 if has_run else 0)))
    if water_near and roll('geese', sid) < (0.8 if holder else 0.55):
        out.append(('geese', 4 if holder else 3))
    if cu != 'khuzait':
        if has_shed:
            out.append(('cows', 4 if long_shed else 3))
        elif graze_near and cu == 'aserai':
            if holder:
                out.append(('cows', 1))
        elif graze_near and holder:
            out.append(('cows', 2))
        elif graze_near and roll('cow', sid) < 0.5:
            out.append(('cows', 1))
    if wood_near and cu != 'aserai' and (holder or roll('pigs', sid) < 0.6):
        out.append(('pigs', 4 if holder else 2))
    return out


class Land:
    """The land use as masks, with the helpers every spot test needs."""

    def __init__(self, lu, sp, ground, roads=None, water=None, sea=None, pieces=()):
        self.lu, self.sp, self.ground, self.water, self.sea = np.asarray(lu), float(sp), ground, water, sea
        L = self.lu
        self.wet = L == LU.index('water')
        self.own = L == LU.index('own_ground')
        wood = np.isin(L, [LU.index('wood'), LU.index('managed_wood')])
        graze = np.isin(L, [LU.index('pasture'), LU.index('meadow')])
        dry = ~self.wet & ~self.own
        near_wood = _dilate(wood, 1)
        near_wet = _dilate(self.wet, 1)
        # pigs root at the wood's edge on open ground (never in the sown fields or a garden) or in the managed wood's edge (pannage)
        open_ = np.isin(L, [LU.index(k) for k in ('untouched', 'rough', 'pasture', 'meadow', 'scrub')])
        managed = L == LU.index('managed_wood')
        self.edge = {'pigs': (open_ & near_wood) | (managed & _dilate(~wood & dry, 1)),
                     'geese': dry & near_wet & ~np.isin(L, [LU.index('arable'), LU.index('garden')]),
                     'cows': graze & ~_dilate(~graze, 2)}
        self.wood, self.graze = wood, graze
        self.rp, self.rh = roads if roads is not None else (np.zeros((0, 2)), np.zeros(0))
        self.polys = [p for p in pieces]          # footprints (N x 2 arrays, window metres)
        self.boxes = [(p[:, 0].min(), p[:, 1].min(), p[:, 0].max(), p[:, 1].max()) for p in self.polys]
        self._block = None

    def cell(self, x, y):
        i, j = int(round(y / self.sp)), int(round(x / self.sp))
        return i, j

    def inside(self, x, y):
        i, j = self.cell(x, y)
        return 0 <= i < self.lu.shape[0] and 0 <= j < self.lu.shape[1]

    def why_not(self, x, y, own_poly=None):
        """Why a beast cannot stand at (x, y), or None."""
        if not self.inside(x, y):
            return 'past the window'
        i, j = self.cell(x, y)
        if self.wet[i, j]:
            return 'in water'
        if self.own[i, j]:
            return "on a settlement's own ground"
        z = self.ground(x, y)
        if self.sea is not None and z < self.sea + 0.5:
            return 'by the sea'
        if self.water is not None:
            w = self.water(x, y)
            if w == w and z < w + 0.3:
                return 'in water'
        if len(self.rp):
            d = np.hypot(self.rp[:, 0] - x, self.rp[:, 1] - y) - self.rh
            if d.min() < ROAD_GAP:
                return 'on a road'
        if self.in_piece(x, y, PIECE_GAP) is not None:
            return 'in a piece'
        return None

    def in_piece(self, x, y, gap=0.0):
        for k, (x0, y0, x1, y1) in enumerate(self.boxes):
            if x < x0 - gap or x > x1 + gap or y < y0 - gap or y > y1 + gap:
                continue
            if _poly_dist(self.polys[k], x, y) < gap:
                return k
        return None

    def _blocked(self):
        """Cells a beast cannot walk: water, own ground and every piece's footprint (+0.3 m), rasterised once."""
        if self._block is None:
            B = self.wet | self.own
            sp = self.sp
            for P in self.polys:
                x0, y0 = P[:, 0].min() - 0.3, P[:, 1].min() - 0.3
                x1, y1 = P[:, 0].max() + 0.3, P[:, 1].max() + 0.3
                j0, j1 = max(0, int(np.floor(x0 / sp))), min(B.shape[1] - 1, int(np.ceil(x1 / sp)))
                i0, i1 = max(0, int(np.floor(y0 / sp))), min(B.shape[0] - 1, int(np.ceil(y1 / sp)))
                if i0 > i1 or j0 > j1:
                    continue
                J, I = np.meshgrid(np.arange(j0, j1 + 1), np.arange(i0, i1 + 1))
                B[I, J] |= _in_convex(P, J * sp, I * sp, 0.3)
            self._block = B
        return self._block

    def drove(self, a, b):
        """(why not or None, roads crossed) on the drove a -> b: the two must join through walkable cells (no water, own ground or
        piece; roads may be crossed) within DROVE_MARGIN of their box, and the way round no longer than DROVE_DETOUR times the
        straight line. Roads crossed: counted on the straight line (an estimate of the drove's)."""
        if not (self.inside(*a) and self.inside(*b)):
            return 'past the window', 0
        sp = self.sp
        ia, ja = self.cell(*a)
        ib, jb = self.cell(*b)
        m = int(np.ceil(DROVE_MARGIN / sp))
        i0, i1 = max(0, min(ia, ib) - m), min(self.lu.shape[0], max(ia, ib) + m + 1)
        j0, j1 = max(0, min(ja, jb) - m), min(self.lu.shape[1], max(ja, jb) + m + 1)
        free = ~self._blocked()[i0:i1, j0:j1]
        free[ia - i0, ja - j0] = free[ib - i0, jb - j0] = True
        reach = np.zeros_like(free)
        reach[ia - i0, ja - j0] = True
        straight = max(abs(ia - ib) + abs(ja - jb), 1)
        steps = 0
        while not reach[ib - i0, jb - j0]:
            grown = reach.copy()
            grown[1:, :] |= reach[:-1, :]
            grown[:-1, :] |= reach[1:, :]
            grown[:, 1:] |= reach[:, :-1]
            grown[:, :-1] |= reach[:, 1:]
            grown &= free
            steps += 1
            if steps > DROVE_DETOUR * straight + 4 or (grown == reach).all():
                return 'no way through (water or pieces)', 0
            reach = grown
        L = float(np.hypot(b[0] - a[0], b[1] - a[1]))
        n = max(1, int(np.ceil(L / DROVE_STEP)))
        crossed, on_road = 0, False
        for k in range(1, n):
            x, y = a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n
            r = bool(len(self.rp)) and float((np.hypot(self.rp[:, 0] - x, self.rp[:, 1] - y) - self.rh).min()) < 0.0
            if r and not on_road:
                crossed += 1
            on_road = r
        return None, crossed

    def near(self, mask, x, y, reach):
        """Cells of a mask within reach of (x, y), nearest first, as window metres."""
        sp = self.sp
        i0, j0 = self.cell(x, y)
        r = int(np.ceil(reach / sp))
        a0, a1 = max(0, i0 - r), min(mask.shape[0], i0 + r + 1)
        b0, b1 = max(0, j0 - r), min(mask.shape[1], j0 + r + 1)
        if a0 >= a1 or b0 >= b1:
            return []
        ii, jj = np.nonzero(mask[a0:a1, b0:b1])
        if not len(ii):
            return []
        X, Y = (jj + b0) * sp, (ii + a0) * sp
        D = np.hypot(X - x, Y - y)
        keep = D <= reach
        order = np.argsort(D[keep], kind='stable')
        return list(zip(X[keep][order].tolist(), Y[keep][order].tolist(), D[keep][order].tolist()))


def _dilate(m, r):
    out = m.copy()
    for di in range(-r, r + 1):
        for dj in range(-r, r + 1):
            if di == 0 and dj == 0:
                continue
            s = np.zeros_like(m)
            s[max(0, di):m.shape[0] + min(0, di), max(0, dj):m.shape[1] + min(0, dj)] = \
                m[max(0, -di):m.shape[0] + min(0, -di), max(0, -dj):m.shape[1] + min(0, -dj)]
            out |= s
    return out


def _poly_dist(P, x, y):
    """Signed-ish distance from a point to a convex footprint: negative inside, else the distance to its nearest edge."""
    n = len(P)
    inside, best = True, float('inf')
    area = 0.0
    for k in range(n):
        a, b = P[k], P[(k + 1) % n]
        area += a[0] * b[1] - b[0] * a[1]
    sgn = 1.0 if area >= 0 else -1.0
    for k in range(n):
        a, b = P[k], P[(k + 1) % n]
        ex, ey = b[0] - a[0], b[1] - a[1]
        if sgn * (ex * (y - a[1]) - ey * (x - a[0])) < 0:
            inside = False
        L2 = ex * ex + ey * ey
        t = 0.0 if L2 == 0 else min(max(((x - a[0]) * ex + (y - a[1]) * ey) / L2, 0.0), 1.0)
        best = min(best, float(np.hypot(x - a[0] - t * ex, y - a[1] - t * ey)))
    return -best if inside else best


def _in_convex(P, X, Y, gap=0.0):
    """Vectorised: True where (X, Y) lies inside the convex footprint P grown by gap (approximately: each edge pushed out by gap)."""
    n = len(P)
    area = sum(P[k][0] * P[(k + 1) % n][1] - P[(k + 1) % n][0] * P[k][1] for k in range(n))
    sgn = 1.0 if area >= 0 else -1.0
    ok = np.ones(np.shape(X), bool)
    for k in range(n):
        a, b = P[k], P[(k + 1) % n]
        ex, ey = b[0] - a[0], b[1] - a[1]
        L = float(np.hypot(ex, ey)) or 1.0
        ok &= sgn * (ex * (Y - a[1]) - ey * (X - a[0])) / L >= -gap
    return ok


def _frame(x, y, yaw, dx, dy, s=1.0):
    c, sn = np.cos(yaw), np.sin(yaw)
    return float(x + c * dx * s - sn * dy * s), float(y + sn * dx * s + c * dy * s)


def _clear_near(land, x, y, ox, oy, step=1.0, reach=12.0):
    """The first clear spot from (x, y) stepping away from (ox, oy), then round it; None when none within reach."""
    d = np.array([x - ox, y - oy], float)
    L = float(np.hypot(*d))
    d = d / L if L > 1e-6 else np.array([0.0, 1.0])
    for k in range(int(reach / step) + 1):
        for turn in (0.0, 0.5, -0.5, 1.0, -1.0, 1.6, -1.6, 3.14159):
            c, s = np.cos(turn), np.sin(turn)
            u = (d[0] * c - d[1] * s, d[0] * s + d[1] * c)
            px, py = x + u[0] * k * step, y + u[1] * k * step
            if land.why_not(px, py) is None:
                return px, py
    return None


def farm_rows(site, own, land, village=''):
    """The rows of one farm: own = [(prefab key, x, y, z, yaw, site id)] of its pieces (land_growth_build.pieces' placed). Returns
    (rows, Counter of reasons)."""
    why = collections.Counter()
    hx, hy = (site['at'] if site.get('at') else (site['x'], site['y']))
    rot = float(site.get('rot') or 0.0)
    shed = next((p for p in own if _base(p[0]) in SHEDS), None)
    run = next((p for p in own if _base(p[0]) == 'cwe_pb_hen_run'), None)
    huts = [p for p in own if _base(p[0]) in HUTS]
    water_near = bool(land.near(land.edge['geese'], hx, hy, GOOSE_WATER))
    graze_near = bool(land.near(land.edge['cows'], hx, hy, COW_GRAZE)) or bool(land.near(land.graze, hx, hy, COW_GRAZE * 0.6))
    wood_near = bool(land.near(land.edge['pigs'], hx, hy, PIG_WOOD))
    yard = _frame(hx, hy, rot, 0.0, YARD_FRONT)

    def door_of(piece):
        dx, dy = DOORS[_base(piece[0])]
        return _frame(piece[1], piece[2], piece[4], dx, dy, _scale(piece[0]))

    def by_hut(k):
        if not huts:
            return yard
        h = huts[min(k, len(huts) - 1)]
        return h[1], h[2]

    rows = []
    for kind, n in stock(site, shed is not None, shed is not None and _base(shed[0]).endswith('_long'), run is not None, water_near, graze_near, wood_near):
        if kind == 'cows':
            night0 = door_of(shed) if shed is not None else by_hut(len(huts) - 1)
        elif kind == 'hens':
            night0 = door_of(run) if run is not None else by_hut(0)
        elif kind == 'pigs':
            night0 = by_hut(0)
        else:
            night0 = yard
        night = night0 if land.why_not(*night0) is None else _clear_near(land, night0[0], night0[1], hx, hy)
        if night is None:
            why[f'{kind} left out: no clear night place'] += 1
            continue
        if kind == 'hens':
            days = [(yard[0], yard[1], 0.0)] + [(_frame(hx, hy, rot, dx, YARD_FRONT + dy)) + (0.0,) for dx, dy in ((5, 0), (-5, 0), (0, 4), (8, 3), (-8, 3))]
            minimum = 0.0
        else:
            reach = {'geese': GOOSE_WATER, 'cows': COW_GRAZE, 'pigs': PIG_WOOD}[kind]
            mask = land.edge[kind] if kind != 'cows' or land.near(land.edge['cows'], hx, hy, reach) else land.graze
            days = land.near(mask, hx, hy, reach)
            minimum = MIN_DAY
        last = 'no day spot'
        tried = 0
        for dx_, dy_, _ in days:
            if np.hypot(dx_ - night[0], dy_ - night[1]) < minimum:
                continue
            tried += 1
            if tried > CANDIDATES:
                break
            w = land.why_not(dx_, dy_)
            if w is not None:
                last = f'day spot {w}'
                continue
            w, crossed = land.drove(night, (dx_, dy_))
            if w is not None:
                last = f'drove {w}'
                continue
            rows.append(dict(kind=kind, night=(float(night[0]), float(night[1]), float(land.ground(*night))), day=(float(dx_), float(dy_), float(land.ground(dx_, dy_))),
                             count=int(n), farm=site['id'], village=village or site.get('hamlet') or '', roads=crossed))
            why[f'{kind} placed'] += 1
            if crossed:
                why[f'{kind} drove crosses a road'] += 1
            last = None
            break
        if last is not None:
            why[f'{kind} left out: {last}'] += 1
    return rows, why


def plan(lg_pieces, lu, sp, ground, road_segments=None, water=None, sea=None, foot=None, log=print):
    """Every farm's rows from land_growth_build.pieces' result (sites done + placed pieces). foot(prefab key, x, y, yaw) -> polygon
    (land_growth_build._piece_poly by default)."""
    import land_growth_build as lgb
    foot = foot or lgb._piece_poly
    roads = lgb._carriageways(road_segments) if road_segments else None
    placed = lg_pieces.get('placed') or ()
    polys = [foot(p[0], p[1], p[2], p[4]) for p in placed]
    land = Land(lu, sp, ground, roads=roads, water=water, sea=sea, pieces=polys)
    by_site = collections.defaultdict(list)
    for p in placed:
        by_site[str(p[5]).split('#yard')[0]].append(p)
    rows, why = [], collections.Counter()
    for site in lg_pieces.get('sites') or ():
        if site.get('kit') not in ('farmstead', 'cottage'):
            continue
        if not by_site.get(site['id']):
            why['farm left out: its pieces were settled away'] += 1     # (land_growth_build.settle dropped the site whole)
            continue
        r, w = farm_rows(site, by_site[site['id']], land)
        rows += r
        why.update(w)
    log(f'livestock: {len(rows)} rows at {len({r["farm"] for r in rows})} farms, ' +
        ', '.join(f'{k} {v}' for k, v in sorted(why.items())))
    return dict(rows=rows, counts=dict(why))


def row_line(r):
    n, d = r['night'], r['day']
    return '\t'.join([r['kind'], f'{n[0]:.2f}', f'{n[1]:.2f}', f'{n[2]:.2f}', f'{d[0]:.2f}', f'{d[1]:.2f}', f'{d[2]:.2f}', str(r['count']),
                      r['farm'], r.get('village') or ''])


def write(M, scene, rows):
    path = os.path.join(M, f'native_livestock_{scene}.tsv')
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(HEADER + '\n' + ''.join(row_line(r) + '\n' for r in rows))
    return path


def read(path):
    out = []
    with open(path, encoding='utf-8') as fh:
        lines = fh.read().splitlines()
    for line in lines:
        if not line.strip() or line.startswith('#'):
            continue
        f = line.rstrip('\n').split('\t')
        out.append(dict(kind=f[0], night=tuple(map(float, f[1:4])), day=tuple(map(float, f[4:7])), count=int(f[7]), farm=f[8],
                        village=f[9] if len(f) > 9 else ''))
    return out
