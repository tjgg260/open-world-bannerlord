"""R-121 week 5 / R-122 (--land-growth-work, off by default): what the people plan needs from the land-growth run
(tools/design/SARGOT_PEOPLE.md section 10, the contract agreed with things-todo-town 2026-11-22).

1. native_worksites_<scene>.tsv: one `field` row per crop furlong and one `pasture` row per grazing furlong, after countryside's
   own rows: kind x y z facing_deg village_id radius crop furlong (scene metres; facing the contour, 0-179, 0 = +y; crop winter | spring
   | fallow | grass). The point is the deepest in the painted crop (land_growth_build.masks, the painter's own), and the gate is
   here: its ring in the crop and on the navmesh, or no row.
2. native_road_graph_<scene>.tsv: a ninth column `rank` (footpath | track | lane | road).
3. native_land_paths_<scene>.tsv: the run's own footpaths, tracks, lanes and roads (id rank from to polyline, scene metres).

Offline on a built module (reads only; writes to --out): the built rows against the contract, and the rows worked out again from
the module's own trees, farm pieces and water field (the builder has them in memory):
    python -I land_growth_work.py <module> <scene> <land-growth run> <heights.npz> --out DIR
"""
import collections
import json
import math
import os
import struct
import sys
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
for _p in (HERE, os.path.join(HERE, '..', 'navmesh')):
    if _p not in sys.path:
        sys.path.insert(0, _p)
import land_growth_build as lgb
import land_growth_fields as lgf

TAB, NL = chr(9), chr(10)
STEP = 4.0                     # m of the work grid
RADII = (25, 22, 19, 16, 13, 10, 8)     # m: the working ring, the largest that passes
REST = 5.0                     # m past the ring: the runtime's resting place (WorkSites.Layout)
MAX_DZ = 3.0                   # m between a ring point and the centre (WorkSites.Layout's own limit)
CANDIDATES = 6                 # points tried a furlong, at least APART from each other
APART = 20.0
MIN_AREA = {'field': 2000.0, 'pasture': 6000.0}     # m2 of it in the furlong, else no row
PASTURE_MAX_SLOPE = 14.0       # deg: sheep ground, not a scarp
ROAD_CLEAR = 2.0               # m past a carriageway's edge
OWN_CLEAR = 40.0               # m past a settlement's own-ground reach (things-todo-town 11-22), + a cell for the grid
CROP_WORD = ('winter', 'spring', 'fallow')          # lgf.CROPS' order
# --land-growth-work-kinds: the other planned land (land_growth_labour's units) gets rows too, kind field, its land kind as the crop word:
# the game's field_work_plan staffs them from the plan by that kind (vines and olives with the bush-cutting spots); without the plan the
# game skips them. Smaller pieces than a field: the ring from 16 m down.
LAND_KINDS = ('vine', 'olive', 'flax', 'garden', 'meadow')
KIND_CROP = {'vine': 1, 'olive': 2, 'flax': 3}     # the run's land_growth_crop codes (land_growth_labour.units)
KIND_MIN_AREA = {'vine': 2000.0, 'olive': 2000.0, 'flax': 2000.0, 'garden': 1500.0, 'meadow': 4000.0}   # m2 of it in the furlong
KIND_RADII = (16, 13, 10, 8)
RANK_WORD = ('footpath', 'track', 'lane', 'road')
RANK_FLOOR = {1: 4, 2: 3, 3: 2}                     # a routed edge is never less than its tier's: T1 road, T2 lane, T3 track
ON_EDGE, ALIGNED = 30.0, 0.82                       # a path runs along an edge within this far and this |cos| of heading
AT_SETTLEMENT = 150.0          # m: a path's end is at a settlement's seed


class NavIndex:
    """Point lookups on a navmesh (raw NMG body): z of the face under a point, or nan. Faces as triangle fans, per 32 m cell."""
    CELL = 32.0

    def __init__(self, verts, tris):
        self.V = np.asarray(verts, np.float64)
        self.T = np.asarray(tris, np.int64)
        p = self.V[self.T][:, :, :2]
        lo = np.floor(p.min(1) / self.CELL).astype(np.int64)
        hi = np.floor(p.max(1) / self.CELL).astype(np.int64)
        self.o = lo.min(0)
        self.n = hi.max(0) - self.o + 1
        n = (hi - lo + 1)
        cells, owner = [], []
        for di in range(int(n[:, 0].max())):
            for dj in range(int(n[:, 1].max())):
                m = (n[:, 0] > di) & (n[:, 1] > dj)
                c = lo[m] + (di, dj) - self.o
                cells.append(c[:, 0] * self.n[1] + c[:, 1])
                owner.append(np.nonzero(m)[0])
        cells, owner = np.concatenate(cells), np.concatenate(owner)
        s = np.argsort(cells, kind='stable')
        self.tri = owner[s]
        self.start = np.searchsorted(cells[s], np.arange(self.n[0] * self.n[1] + 1))

    @classmethod
    def from_nmg(cls, data):
        """data: the raw NMG body (rnm.read of a navmesh.bin, or the builder's bytes before they are packed)."""
        magic = data[:4]
        if magic not in (b'NMG7', b'NMG8', b'NMG9'):
            raise ValueError(f'unsupported navmesh {magic!r}')
        ew, flagged, o = (24 if magic == b'NMG9' else 20), magic != b'NMG7', 4
        nv, = struct.unpack_from('<I', data, o); o += 4
        V = np.frombuffer(data, '<f4', 3 * nv, o).reshape(nv, 3).astype(np.float64); o += 12 * nv
        ne, = struct.unpack_from('<I', data, o); o += 4 + ew * ne
        nf, = struct.unpack_from('<I', data, o); o += 4
        tris, get = [], struct.unpack_from
        for _ in range(nf):
            n, = get('<i', data, o)
            v = get(f'<{n}i', data, o + 4)
            for k in range(1, n - 1):
                tris.append((v[0], v[k], v[k + 1]))
            o += 4 + 8 * n + 20 + (1 if flagged else 0)
        return cls(V, tris)

    def z(self, x, y, near=None):
        """The face's height under (x, y) -- the nearest to `near` where faces lie over each other -- or nan."""
        i, j = int(math.floor(x / self.CELL)) - self.o[0], int(math.floor(y / self.CELL)) - self.o[1]
        if not (0 <= i < self.n[0] and 0 <= j < self.n[1]):
            return math.nan
        c = i * self.n[1] + j
        t = self.tri[self.start[c]:self.start[c + 1]]
        if not len(t):
            return math.nan
        a, b, d = (self.V[self.T[t, k]] for k in range(3))
        det = (b[:, 1] - d[:, 1]) * (a[:, 0] - d[:, 0]) + (d[:, 0] - b[:, 0]) * (a[:, 1] - d[:, 1])
        ok = np.abs(det) > 1e-9
        det = np.where(ok, det, 1.0)
        u = ((b[:, 1] - d[:, 1]) * (x - d[:, 0]) + (d[:, 0] - b[:, 0]) * (y - d[:, 1])) / det
        v = ((d[:, 1] - a[:, 1]) * (x - d[:, 0]) + (a[:, 0] - d[:, 0]) * (y - d[:, 1])) / det
        w = 1.0 - u - v
        m = ok & (u >= -1e-6) & (v >= -1e-6) & (w >= -1e-6)
        if not m.any():
            return math.nan
        zs = (u * a[:, 2] + v * b[:, 2] + w * d[:, 2])[m]
        return float(zs[0] if near is None else zs[np.argmin(np.abs(zs - near))])


def read_seeds(run):
    with open(os.path.join(run, 'land_growth.json'), encoding='utf-8') as fh:
        return json.load(fh)['seeds']


def village_of(seeds):
    """Per seed: the settlement id a row names (the contract): village and town as they are, a hamlet its parent's, a port its
    town, a castle (and what hangs on one) empty -- the runtime's nearest-village rule."""
    by = {s['id']: s for s in seeds}

    def of(s, depth=0):
        if s is None or depth > 8:
            return ''
        if s['kind'] in ('village', 'town'):
            return s['id']
        if s['kind'] == 'port':
            t = s['id'][:-5] if s['id'].endswith('_port') else s.get('parent')
            return t if t in by and by[t]['kind'] == 'town' else ''
        if s['kind'] == 'hamlet':
            return of(by.get(s.get('parent')), depth + 1)
        return ''
    return [of(s) for s in seeds]


def _erosions(m, n):
    """Per cell how many one-cell erosions it survives (0..n), 4- and 8-neighbour in turn (an octagon)."""
    d = m.astype(np.uint8)
    e = m.copy()
    for k in range(n - 1):
        f = np.zeros_like(e)
        f[1:-1, 1:-1] = (e[1:-1, 1:-1] & e[:-2, 1:-1] & e[2:, 1:-1] & e[1:-1, :-2] & e[1:-1, 2:])
        if k % 2:
            f[1:-1, 1:-1] &= e[:-2, :-2] & e[:-2, 2:] & e[2:, :-2] & e[2:, 2:]
        e = f
        if not e.any():
            break
        d += e
    return d


def _road_mask(shape, segments):
    """Cells of the work grid on a carriageway (its half width and ROAD_CLEAR)."""
    import roads
    out = np.zeros(shape, bool)
    for s in segments or ():
        pts = np.asarray(s['pts'], np.float64)
        if len(pts) < 2:
            continue
        r = float(s.get('half') or roads.TIERS[s['tier']]['half']) + ROAD_CLEAR
        L = np.hypot(*np.diff(pts, axis=0).T)
        for (x0, y0), (x1, y1), q in zip(pts[:-1], pts[1:], L):
            for t in np.linspace(0.0, 1.0, max(2, int(q / STEP) + 2)):
                x, y = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
                i0, i1 = max(0, int((y - r) / STEP)), min(shape[0], int((y + r) / STEP) + 2)
                j0, j1 = max(0, int((x - r) / STEP)), min(shape[1], int((x + r) / STEP) + 2)
                if i1 > i0 and j1 > j0:
                    ii, jj = np.mgrid[i0:i1, j0:j1]
                    out[i0:i1, j0:j1] |= (ii * STEP - y) ** 2 + (jj * STEP - x) ** 2 <= r * r
    return out


def _grid_size(cfg, H):
    size = (min(H.shape) - 1) * cfg['sp']
    return size, int(size // STEP) + 1


def _tiles(cfg, H, sea, tile=512):
    """The work grid (STEP m, window metres, rows = y) tile by tile: (window, wx, wy, land, slope deg)."""
    sp = cfg['sp']
    _, n = _grid_size(cfg, H)
    gy, gx = np.gradient(np.asarray(H, np.float32), sp)
    S = np.degrees(np.arctan(np.hypot(gx, gy))).astype(np.float32)
    for i0 in range(0, n, tile):
        for j0 in range(0, n, tile):
            ii, jj = np.arange(i0, min(n, i0 + tile)), np.arange(j0, min(n, j0 + tile))
            wx, wy = np.meshgrid(jj * STEP, ii * STEP)
            fx, fy = np.clip(wx / sp, 0, H.shape[1] - 1.001), np.clip(wy / sp, 0, H.shape[0] - 1.001)
            a, b = fy.astype(int), fx.astype(int)
            ty, tx = fy - a, fx - b

            def bil(G):
                return (G[a, b] * (1 - tx) + G[a, b + 1] * tx) * (1 - ty) + (G[a + 1, b] * (1 - tx) + G[a + 1, b + 1] * tx) * ty
            hs, sl = bil(H), bil(S)
            land = np.ones(wx.shape, bool) if sea is None else hs > sea + 0.5
            yield (slice(ii[0], ii[-1] + 1), slice(jj[0], jj[-1] + 1)), wx, wy, land, sl


def crop_grid(cfg, H, sea):
    """The painter's crop on the work grid (land_growth_build.masks), before the roads and the settlements' own ground go over it."""
    _, n = _grid_size(cfg, H)
    out = np.zeros((n, n), bool)
    for w, wx, wy, land, sl in _tiles(cfg, H, sea):
        out[w] = lgb.masks(wx + cfg['cx0'], wy + cfg['cy0'], land, cfg, sl)['field']
    return out


def ground_masks(cfg, H, sea, towns=(), segments=(), nq=32.0, tile=512, kinds=()):
    """(field, pasture, furlong index) on the work grid (STEP m, window metres, rows = y): the painter's masks on the land, off
    the carriageways, the farm pieces' yards and the settlements' keep-out (the settlement's own ground covers the crop there).
    With kinds (LAND_KINDS), a fourth: {kind: mask} of those pieces of land, under the same keep-outs."""
    import nav_obstacles as nob
    size, n = _grid_size(cfg, H)
    field, past = np.zeros((n, n), bool), np.zeros((n, n), bool)
    fidx = np.full((n, n), -1, np.int32)
    km = {k: np.zeros((n, n), bool) for k in kinds}
    crop = None
    if kinds:
        cp = os.path.join(cfg['dir'], 'land_growth_crop.npy')
        crop = np.load(cp, mmap_mode='r') if os.path.exists(cp) else None
    for w, wx, wy, land, sl in _tiles(cfg, H, sea, tile):
        q = lgb.masks(wx + cfg['cx0'], wy + cfg['cy0'], land, cfg, sl)
        graze = q['past'] | (land & ~q['field'] & np.isin(q['c'], [lgb.LU.index('rough'), lgb.LU.index('scrub')]))
        off = q['verge'] | q['head'] | q['hyard'] | q['wood_under'] | q['garth'] | q['gardn'] | q['path']   # (garths: --land-growth-garths)
        for px, py, pr in cfg.get('pieces') or ():
            x, y = px - cfg['cx0'], py - cfg['cy0']
            if wx[0, 0] - pr < x < wx[0, -1] + pr and wy[0, 0] - pr < y < wy[-1, 0] + pr:
                off |= (wx - x) ** 2 + (wy - y) ** 2 < (pr + 2.0) ** 2
        field[w] = q['field'] & ~off
        past[w] = graze & ~off & (sl <= PASTURE_MAX_SLOPE)
        fidx[w] = q['idx']
        if kinds:
            sp_ = cfg['sp']
            cr = np.zeros(wx.shape, np.int8)
            if crop is not None:
                cr = np.asarray(crop[np.clip(np.rint(wy / sp_).astype(int), 0, crop.shape[0] - 1), np.clip(np.rint(wx / sp_).astype(int), 0, crop.shape[1] - 1)])
            soil = land & np.isin(q['c'], [lgb.LU.index('garden'), lgb.LU.index('arable')])
            for k in kinds:
                if k in KIND_CROP:
                    m_ = soil & (cr == KIND_CROP[k])
                elif k == 'garden':
                    m_ = q['gard'] & ~np.isin(cr, [1, 2, 3, 4])
                else:
                    m_ = q['wetm']
                km[k][w] = m_ & ~off
    road = _road_mask((n, n), segments)
    nres = int(np.ceil(size / nq)) + 2
    ko = nob.keep_out_mask(nres, nq, list(towns), cfg['cx0'], cfg['cy0'])
    ax = np.minimum((np.arange(n) * STEP // nq).astype(int), nres - 1)
    keep = ~road & ~ko[np.ix_(ax, ax)]
    for t in towns:
        # its own ground reaches past the footprint the keep-out is drawn round (castle_B2: 297 m of 133 m): the ring stays off it
        r = max(float(t.radius), float(getattr(t, 'outer', 0.0) or 0.0)) + OWN_CLEAR + STEP
        x, y = float(t.world[0]) - cfg['cx0'], float(t.world[1]) - cfg['cy0']
        i0, i1 = max(0, int((y - r) / STEP)), min(n, int((y + r) / STEP) + 2)
        j0, j1 = max(0, int((x - r) / STEP)), min(n, int((x + r) / STEP) + 2)
        if i1 > i0 and j1 > j0:
            ii, jj = np.mgrid[i0:i1, j0:j1]
            keep[i0:i1, j0:j1] &= (ii * STEP - y) ** 2 + (jj * STEP - x) ** 2 > r * r
    edge = np.ones((n, n), bool)
    edge[:8, :] = edge[-8:, :] = edge[:, :8] = edge[:, -8:] = False        # no row on the window's rim
    if kinds:
        return field & keep & edge, past & keep & edge, fidx, {k: m_ & keep & edge for k, m_ in km.items()}
    return field & keep & edge, past & keep & edge, fidx


def rows(cfg, seeds, H, sea, nav, ground, towns=(), segments=(), water=None, nq=32.0, log=print, kinds=()):
    """[(kind, x, y, z, facing, village, radius, crop)] and the counts. cfg: LAND_GROWTH as the painter has it (verges, hero
    yards, pieces, woods); nav: NavIndex or None (no gate: offline tests only); ground(x, y): the final ground; water(x, y):
    the water level or nan. kinds (--land-growth-work-kinds, LAND_KINDS): after the fields and pastures, a field row for each
    furlong's piece of those kinds, its kind as the crop word, its ring apart from the furlong's other rows."""
    tab = lgb._tables(cfg)[1]
    gm = ground_masks(cfg, H, sea, towns, segments, nq, kinds=kinds)
    field, past, fidx = gm[:3]
    kmask = gm[3] if kinds else {}
    vil = village_of(seeds)
    n_f = len(tab['key'])
    area = {k: np.bincount(fidx[m & (fidx >= 0)], minlength=n_f) * STEP * STEP for k, m in (('field', field), ('pasture', past))}
    depth = {k: _erosions(m, int(RADII[0] // STEP) + 1) for k, m in (('field', field), ('pasture', past))}
    A = np.arange(16) * (2 * math.pi / 16)
    ring = [(math.cos(a), math.sin(a)) for a in A]
    cnt = collections.Counter()

    def fits(m, x, y, r):
        for f in (0.6, 1.0):
            for c, s in ring:
                i, j = int(round((y + s * r * f) / STEP)), int(round((x + c * r * f) / STEP))
                if not (0 <= i < m.shape[0] and 0 <= j < m.shape[1] and m[i, j]):
                    return False
        return True

    def walkable(x, y, z, r, centre=True):
        if nav is None:
            return True
        # (centre False: a vine ring round its plot (--land-growth-vine-work): the bays cut the middle; WorkSites.Layout's spots
        # stand at 0.6-1.0 r and its rest at r + REST, the middle is only their facing)
        pts = ([(0.0, 0.0)] if centre else []) + [(c * r * f, s * r * f) for f in (0.6, 1.0) for c, s in ring[::2]] \
            + [(c * r, s * r) for c, s in ring[1::2]] + [(c * (r + REST), s * (r + REST)) for c, s in ring[::2]]
        for dx, dy in pts:
            h = nav.z(x + dx, y + dy, z)
            if h != h or abs(h - z) > MAX_DZ or (sea is not None and h < sea + 0.3):
                return False
            if water is not None:
                w = water(x + dx, y + dy)
                if w == w and h < w + 0.3:
                    return False
        return True
    order = np.argsort(fidx, axis=None, kind='stable')
    flat = fidx.ravel()[order]
    start = np.searchsorted(flat, np.arange(n_f + 1))
    W = fidx.shape[1]
    out = []
    placed = collections.defaultdict(list)          # a furlong's rings so far: (x, y, r)
    for q in range(n_f):
        kind = 'field' if tab['field'][q] and area['field'][q] >= MIN_AREA['field'] else 'pasture'
        if kind == 'pasture' and (tab['field'][q] or area['pasture'][q] < MIN_AREA['pasture']):
            if tab['field'][q]:
                cnt['field: too little crop left (roads, yards, woods, a settlement)'] += 1
            continue
        own = int(tab['owner'][q])
        if not 0 <= own < len(seeds):
            cnt[f'{kind}: no owner'] += 1
            continue
        m = field if kind == 'field' else past
        cells = order[start[q]:start[q + 1]]
        d = depth[kind].ravel()[cells]
        cells, d = cells[d > 0], d[d > 0]
        if not len(cells):
            cnt[f'{kind}: no ground'] += 1
            continue
        ci, cj = cells // W, cells % W
        mid = np.hypot(ci - ci.mean(), cj - cj.mean())
        pick = np.lexsort((mid, -d.astype(int)))
        tried, got, why = [], None, 'no ring of 8 m in it'
        for k in pick:
            x, y = float(cj[k] * STEP), float(ci[k] * STEP)
            if any((x - a) ** 2 + (y - b) ** 2 < APART * APART for a, b, _ in tried):
                continue
            tried.append((x, y, float(ground(x, y))))
            if len(tried) >= CANDIDATES:
                break
        for r in RADII:
            for x, y, z in tried:
                if not fits(m, x, y, r):
                    continue
                why = 'no ring on the navmesh (or too steep, or wet)'
                if walkable(x, y, z, r):
                    got = (x, y, z, r)
                    break
            if got:
                break
        if not got:
            cnt[f'{kind}: {why}'] += 1
            continue
        # the strip's normal angle `ang` (from +x) is, in the sites' convention (0 = +y, (-sin a, cos a)), the strip's own direction
        facing = int(round(math.degrees(float(tab['ang'][q])))) % 180
        crop = CROP_WORD[int(tab['crop'][q])] if kind == 'field' else 'grass'
        cnt[f'{kind} rows'] += 1
        out.append((kind, got[0], got[1], got[2], facing, vil[own], got[3], crop))
        placed[q].append((got[0], got[1], got[3]))
    out.sort(key=lambda r_: (r_[0] != 'field',))
    extra = []
    # --land-growth-vine-work: the rings vine_plots() stood a plot in (scene metres; laid by this function without the navmesh before
    # the bays were cut): each tried first in its furlong, its fit taken as given (the bays' yards now hole the vine ground), the
    # navmesh gate without the middle
    pref = collections.defaultdict(list)
    for x_, y_, r_ in cfg.get('vine_rings') or ():
        i_, j_ = int(round(y_ / STEP)), int(round(x_ / STEP))
        if 0 <= i_ < fidx.shape[0] and 0 <= j_ < fidx.shape[1] and fidx[i_, j_] >= 0:
            pref[int(fidx[i_, j_])].append((float(x_), float(y_), float(r_)))
    for kd in kinds:
        mk = kmask.get(kd)
        if mk is None or not mk.any():
            continue
        karea = np.bincount(fidx[mk & (fidx >= 0)], minlength=n_f) * STEP * STEP
        kdep = _erosions(mk, int(KIND_RADII[0] // STEP) + 1).ravel()
        qs = set(np.nonzero(karea >= KIND_MIN_AREA[kd])[0].tolist()) | (set(pref) if kd == 'vine' else set())
        for q in sorted(qs):
            own = int(tab['owner'][q])
            if not 0 <= own < len(seeds):
                cnt[f'{kd}: no owner'] += 1
                continue
            got = None
            for x_, y_, r_ in (pref.get(q, ()) if kd == 'vine' else ()):
                z_ = float(ground(x_, y_))
                if not any(math.hypot(x_ - a, y_ - b) < r_ + rb + REST for a, b, rb in placed[int(q)]) and walkable(x_, y_, z_, r_, centre=False):
                    got = (x_, y_, z_, r_)
                    cnt['vine: round its plot'] += 1
                    break
            if got is None and pref.get(q) and kd == 'vine':
                cnt['vine: its plot\'s ring refused (navmesh or another ring)'] += 1
            if got is not None:
                facing = int(round(math.degrees(float(tab['ang'][q])))) % 180
                cnt[f'{kd} rows'] += 1
                extra.append(('field', got[0], got[1], got[2], facing, vil[own], got[3], kd))
                placed[int(q)].append((got[0], got[1], got[3]))
                continue
            if karea[q] < KIND_MIN_AREA[kd]:
                continue
            cells = order[start[q]:start[q + 1]]
            d = kdep[cells]
            cells, d = cells[d > 0], d[d > 0]
            if not len(cells):
                cnt[f'{kd}: no ground'] += 1
                continue
            ci, cj = cells // W, cells % W
            pick = np.lexsort((np.hypot(ci - ci.mean(), cj - cj.mean()), -d.astype(int)))
            tried, got, why = [], None, 'no ring of 8 m in it'
            for k in pick:
                x, y = float(cj[k] * STEP), float(ci[k] * STEP)
                if any((x - a) ** 2 + (y - b) ** 2 < APART * APART for a, b, _ in tried):
                    continue
                tried.append((x, y, float(ground(x, y))))
                if len(tried) >= CANDIDATES:
                    break
            for r in KIND_RADII:
                for x, y, z in tried:
                    if not fits(mk, x, y, r):
                        continue
                    if any(math.hypot(x - a, y - b) < r + rb + REST for a, b, rb in placed[int(q)]):
                        why = 'no room apart from the furlong\'s other rings'
                        continue
                    why = 'no ring on the navmesh (or too steep, or wet)'
                    if walkable(x, y, z, r):
                        got = (x, y, z, r)
                        break
                if got:
                    break
            if not got:
                cnt[f'{kd}: {why}'] += 1
                continue
            facing = int(round(math.degrees(float(tab['ang'][q])))) % 180
            cnt[f'{kd} rows'] += 1
            extra.append(('field', got[0], got[1], got[2], facing, vil[own], got[3], kd))
            placed[int(q)].append((got[0], got[1], got[3]))
    out += extra
    log(f'land growth work: {len(out)} furlong rows; ' + ', '.join(f'{k} {v}' for k, v in sorted(cnt.items())))
    return out, cnt


def row_lines(rs):
    out = []
    for k, x, y, z, f, v, r, c in rs:
        fi, fj = lgf.furlong_of(x, y)          # (the point lies in its furlong: ground_masks' own)
        out.append(TAB.join((k, f'{x:.1f}', f'{y:.1f}', f'{z:.2f}', f'{f}', v, f'{r}', c, f'{int(fi)}_{int(fj)}')))
    return out


def check(lines, nav, sea=None, water=None, towns=(), origin=(0.0, 0.0)):
    """Faults of furlong rows (a module's native_worksites lines) against a navmesh: the contract, read back. With towns (map
    metres; origin: the scene's), no ring within OWN_CLEAR of a settlement's own ground; with sea / water, no wet ring point."""
    bad = []
    for ln in lines:
        c = ln.rstrip(NL).split(TAB)
        if c[0] not in ('field', 'pasture'):
            continue
        if len(c) not in (8, 9):
            bad.append(f'{len(c)} columns: {ln}'); continue
        x, y, z, f, r = float(c[1]), float(c[2]), float(c[3]), int(c[4]), float(c[6])
        if not 0 <= f < 180 or not 8 <= r <= 25 or c[7] not in (CROP_WORD + LAND_KINDS if c[0] == 'field' else ('grass',)):
            bad.append(f'values: {ln}')
        for t in towns:
            d = math.hypot(x + origin[0] - float(t.world[0]), y + origin[1] - float(t.world[1])) - r \
                - max(float(t.radius), float(getattr(t, 'outer', 0.0) or 0.0))
            if d < OWN_CLEAR:
                bad.append(f'{d:.0f} m from own ground: {ln}'); break
        # (a vine row's ring stands round its plot, whose bays cut the navmesh in the middle: the placer (walkable, centre=False)
        # and WorkSites.Layout (spots at 0.6-1.0 r, the rest at r + 5) never use the middle, so neither does the check -- the
        # audit's 46 faults on rm89vc11 were all vine rings' middles)
        for q in ((0.6 * r, r, r + REST) if c[7] == 'vine' else (0.0, 0.6 * r, r, r + REST)):
            for a in np.arange(16) * (2 * math.pi / 16):
                if q > r and int(round(a / (math.pi / 8))) % 2:
                    continue
                if q == 0.6 * r and int(round(a / (math.pi / 8))) % 2:
                    continue
                h = nav.z(x + q * math.cos(a), y + q * math.sin(a), z)
                if h != h or abs(h - z) > MAX_DZ + 0.02:
                    bad.append(f'off the navmesh or {abs(h - z) if h == h else -1:.1f} m off at {q:.0f} m: {ln}'); break
                w = water(x + q * math.cos(a), y + q * math.sin(a)) if water is not None else math.nan
                if (sea is not None and h < sea + 0.28) or (w == w and h < w + 0.28):
                    bad.append(f'wet at {q:.0f} m: {ln}'); break
            else:
                continue
            break
    return bad


REC = np.dtype([('kind', '<u2'), ('var', '<u2'), ('p', '<f4', 3), ('r', '<f4', 3), ('sc', '<f4'), ('sz', '<f4')])


def built_trees(d):
    """The built tile trees (x, y scene metres): flora cells' region files (FPK1), their 't' parts. None without the folder."""
    if not os.path.isdir(d):
        return None
    out = [np.zeros((0, 2), np.float32)]
    for fn in sorted(os.listdir(d)):
        p = os.path.join(d, fn)
        if not os.path.isfile(p):
            continue
        with open(p, 'rb') as fh:
            raw = fh.read()
        if not raw.startswith(b'FPK1 '):
            continue
        nl = raw.index(b'\n')
        n = int(raw[5:nl])
        for ln in raw[nl + 1:nl + 1 + n].decode('utf-8').splitlines():
            if ln.startswith('#'):
                continue
            for part in ln.split(TAB)[3].split(','):
                key, off, size = part.split(':')
                if key == 't':
                    at = nl + 1 + n + int(off)
                    out.append(np.frombuffer(zlib.decompress(raw[at:at + int(size)], -15), REC)['p'][:, :2])
    return np.concatenate(out)


def built_yards(path):
    """The farm pieces' yards (map metres, x, y, r) from a build's lg_flora_footprints table (lgb.flora_footprints' lg_ rows): each
    piece's reach is its half diagonal, as lgb.pieces has it. None without the file."""
    if not os.path.exists(path):
        return None
    out = []
    for ln in open(path, encoding='utf-8'):
        c = ln.rstrip(NL).split(TAB)
        if c[0].startswith('lg_'):
            out.append((float(c[1]), float(c[2]), math.hypot(float(c[3]), float(c[4])) + lgb.YARD))
    return out


def edge_rank(pts, tier, chains, grid):
    """1-4: the busiest path rank along at least half of the edge (window metres), never under its tier's floor."""
    p = np.asarray(pts, np.float64)
    floor = RANK_FLOOR.get(tier, 2)
    if len(p) < 2:
        return floor, 0.0
    seg = np.diff(p, axis=0)
    L = np.hypot(*seg.T)
    mid, u = (p[:-1] + p[1:]) / 2, seg / np.maximum(L, 1e-6)[:, None]
    got = np.zeros(len(L), int)
    for k in range(len(L)):
        ci, cj = int(mid[k, 1] // ON_EDGE), int(mid[k, 0] // ON_EDGE)
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                for x, y, ux, uy, rk in grid.get((ci + di, cj + dj), ()):
                    if rk > got[k] and (x - mid[k, 0]) ** 2 + (y - mid[k, 1]) ** 2 <= ON_EDGE ** 2 and abs(ux * u[k, 0] + uy * u[k, 1]) >= ALIGNED:
                        got[k] = rk
    tot = max(L.sum(), 1e-6)
    best = max([r for r in (1, 2, 3, 4) if L[got >= r].sum() / tot >= 0.5], default=0)
    return max(best, floor), float(L[got > 0].sum() / tot)


def _chain_grid(paths):
    g = collections.defaultdict(list)
    for c in paths:
        p = np.asarray(c['pts'], np.float64)
        for (x0, y0), (x1, y1) in zip(p[:-1], p[1:]):
            d = math.hypot(x1 - x0, y1 - y0)
            if d < 1e-6:
                continue
            for t in np.linspace(0.0, 1.0, max(2, int(d / 8.0) + 1)):
                x, y = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
                g[(int(y // ON_EDGE), int(x // ON_EDGE))].append((x, y, (x1 - x0) / d, (y1 - y0) / d, int(c['rank'])))
    return g


def rank_graph(path, paths, cx0, cy0, out=None, log=print):
    """native_road_graph_<scene>.tsv (map metres) with the rank as its ninth column, in place or to out; running it again
    replaces the column. Every reader takes the polyline by its index (7)."""
    grid, lines, n, along = _chain_grid(paths), [], collections.Counter(), []
    for ln in open(path, encoding='utf-8', newline=''):
        f = ln.rstrip(NL).split(TAB)
        if len(f) < 8:
            lines.append(ln.rstrip(NL)); continue
        pts = [(float(a) - cx0, float(b) - cy0) for a, b in (q.split(',') for q in f[7].split())]
        rk, share = edge_rank(pts, int(f[1][1:]) if f[1][1:].isdigit() else 3, paths, grid)
        n[(f[1], RANK_WORD[rk - 1])] += 1
        along.append(share)
        lines.append(TAB.join(f[:8] + [RANK_WORD[rk - 1]]))
    with open(out or path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(''.join(q + NL for q in lines))
    log(f'land growth work: {sum(n.values())} road graph edges ranked ('
        + ', '.join(f'{t} {w} {k}' for (t, w), k in sorted(n.items())) + f'); a path runs along {100 * np.mean(along) if along else 0:.0f} % of an edge on average')
    return n


def path_lines(lg_paths, seeds, sp):
    """native_land_paths rows: id rank from to polyline (scene metres, 'x,y x,y ...', every ~8 m). from / to: the settlement or
    hamlet whose seed the end lies within AT_SETTLEMENT of, else empty -- the run keeps the worn network, not who walked it."""
    at = [(s['id'], s['x'], s['y']) for s in seeds if s.get('alive') and s['kind'] in ('village', 'town', 'castle', 'hamlet')]

    def near(p):
        d, i = min(((math.hypot(p[0] - x, p[1] - y), i) for i, x, y in at), default=(1e9, ''))
        return i if d <= AT_SETTLEMENT else ''
    out = []
    for n, c in enumerate(lg_paths):
        s = lgb._segment(c, n, sp)
        if s is None:
            continue
        p = np.asarray(s['pts'])
        p = np.vstack([p[:-1:2], p[-1:]])
        out.append(TAB.join((s['id'], RANK_WORD[int(c['rank']) - 1], near(p[0]), near(p[-1]), ' '.join(f'{x:.1f},{y:.1f}' for x, y in p))))
    return out


def write_paths(path, lg_paths, seeds, sp, log=print):
    ls = path_lines(lg_paths, seeds, sp)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write('# id rank from to polyline (scene metres; from / to: the settlement or hamlet the end is at, or empty) (land_growth_work.py)' + NL + ''.join(q + NL for q in ls))
    both = sum(1 for q in ls if q.split(TAB)[2] or q.split(TAB)[3])
    log(f'land growth work: {len(ls)} land paths ({both} with an end at a settlement or hamlet) -> {os.path.basename(path)}')
    return len(ls)


def main():
    import argparse
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module'); ap.add_argument('scene'); ap.add_argument('run'); ap.add_argument('heights')
    ap.add_argument('--out', required=True)
    ap.add_argument('--water-field', default='', help="no row under its water (default: the module's water_field_<scene>.bin)")
    ap.add_argument('--trees', default='', help="npz of tile trees (map metres x, y) the fields stop at (default: the module's built ones; "
                    "'none' for a build without --land-growth-woods)")
    ap.add_argument('--islands', type=float, default=0.0, metavar='HA', help='the build had --land-growth-islands HA (0: off)')
    a = ap.parse_args()
    import fine_heights
    import rnm
    import types
    z = np.load(a.heights)
    H, cx0, cy0, sp = z['H'], float(z['cx0']), float(z['cy0']), float(z['sp'])
    lg = lgb.load(a.run, cx0, cy0, sp, H.shape)
    seeds = read_seeds(a.run)
    cfg = dict(dir=a.run, cx0=cx0, cy0=cy0, sp=sp, digest=lg['digest'], verges=lgb.verges_of(lg), hero_yards=lgb.yards_of(lg))
    # what the builder has in memory, from the module: without the trees, the farm yards or the footpaths the rows worked out
    # here sat on ground the painter had taken (rm89d1: 1312 rows against the build's 1305, 468 of them elsewhere)
    if a.trees and a.trees != 'none':
        t = np.load(a.trees)
        cfg['woods'] = np.stack([t['x'] - cx0, t['y'] - cy0], 1).astype(np.float32)
    elif not a.trees:
        cfg['woods'] = built_trees(os.path.join(a.module, 'StreamPacks', a.scene + '_flora'))
    cfg['pieces'] = built_yards(os.path.join(a.module, f'lg_flora_footprints_{a.scene}.tsv'))
    n_of = lambda v: 'none found' if v is None else len(v)
    print(f"tile trees: {n_of(cfg.get('woods'))}; farm piece yards: {n_of(cfg['pieces'])}; hero verges {len(cfg['verges'])}, yards {len(cfg['hero_yards'])}")
    fg = fine_heights.FineGrid(a.module, a.scene)

    def ground(x, y):
        h = fg.height(x + cx0, y + cy0)
        if h is not None:
            return h
        j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
    # the settlements as the module has them (the builder passes its own towns): id, kind, x, y, radius in scene metres
    towns = []
    for ln in open(os.path.join(a.module, f'native_settlements_{a.scene}.tsv'), encoding='utf-8'):
        c = ln.rstrip(NL).split(TAB)
        if len(c) > 6 and c[1] in ('village', 'castle', 'town', 'port', 'hideout'):
            towns.append(types.SimpleNamespace(world=(float(c[2]) + cx0, float(c[3]) + cy0), radius=float(c[6]), outer=float(c[7]) if len(c) > 7 and c[7] else 0.0, kind=c[1], city_radius=0.0))
    graph = os.path.join(a.module, f'native_road_graph_{a.scene}.tsv')
    segs = []
    for ln in open(graph, encoding='utf-8'):
        f = ln.rstrip(NL).split(TAB)
        segs.append(dict(tier=int(f[1][1:]), pts=[(float(p) - cx0, float(q) - cy0) for p, q in (v.split(',') for v in f[7].split())]))
    segs += [s for n, c in enumerate(lg['paths']) for s in [lgb._segment(c, n, sp)] if s is not None]
    xs = open(os.path.join(a.module, 'SceneObj', a.scene, 'scene.xscene'), encoding='utf-8').read()
    import re
    m = re.search(r'<property name="water_level" value="([-\d.]+)"', xs)
    if a.islands > 0:
        cfg.update(lgb.plan_islands(cfg, H, float(m.group(1)) + 0.3 if m else None, segs, a.islands))
    nav = NavIndex.from_nmg(rnm.read(os.path.join(a.module, 'SceneObj', a.scene, 'navmesh.bin')))
    print(f'navmesh: {len(nav.T)} triangles')
    water = None
    wf = a.water_field or os.path.join(a.module, f'water_field_{a.scene}.bin')
    print(f'water field: {wf if os.path.exists(wf) else "none: rivers and lakes not tested"}')
    if os.path.exists(wf):
        import water_field
        with open(wf, 'rb') as fh:
            rd = water_field.Reader(fh.read())
        mx, my = struct.unpack_from('<ff', rd.d, 44)     # (a field of 2026-11-22 or later: scene metres, its map corner here; older: 0)

        def water(x, y):
            cls, lv = rd.at(x + cx0 - mx, y + cy0 - my)
            return math.nan if cls in (water_field.SEA, water_field.DRY) or lv is None else float(lv)
    sea = float(m.group(1)) + 0.3 if m else None
    rs, _ = rows(cfg, seeds, H, sea, nav, ground, towns, segs, water)
    os.makedirs(a.out, exist_ok=True)
    ls = row_lines(rs)
    base = [q.rstrip(NL) for q in open(os.path.join(a.module, f'native_worksites_{a.scene}.tsv'), encoding='utf-8', newline='')]
    built = [q for q in base if q.split(TAB)[0] in ('field', 'pasture')]
    with open(os.path.join(a.out, f'native_worksites_{a.scene}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write(NL.join([q for q in base if q.split(TAB)[0] not in ('field', 'pasture')] + ls) + NL)
    bad = []
    for what, lines in (("the module's own rows", built), ('the rows worked out here', ls)):
        f = check(lines, nav, sea, water, towns, (cx0, cy0))
        bad += f
        print(f'check: {what}: {len(lines)}, {len(f)} faults' + ''.join(NL + '  ' + b for b in f[:5]))
    if built:
        n = [collections.Counter(q.split(TAB)[0] for q in v) for v in (built, ls)]
        print(f'built / worked out: field {n[0]["field"]} / {n[1]["field"]}, pasture {n[0]["pasture"]} / {n[1]["pasture"]}; {len(set(built) & set(ls))} rows the same '
              '(no file keeps the countryside and hybrid paths, the planned trees or the last heights: a few rows sit elsewhere)')
    rank_graph(graph, lg['paths'], cx0, cy0, out=os.path.join(a.out, f'native_road_graph_{a.scene}.tsv'))
    write_paths(os.path.join(a.out, f'native_land_paths_{a.scene}.tsv'), lg['paths'], seeds, sp)
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
