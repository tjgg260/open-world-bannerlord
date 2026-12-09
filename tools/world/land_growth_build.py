"""R-122: a land-growth run's outputs into the builder (build_native_scene.py --land-growth DIR, off by default).

- Paths: lanes and roads join the road set right after roads.build, laid into the heights like a T3 / T2 road (bridges
  and fords see them); tracks and footpaths join after the rivers with the countryside paths, flagged, not graded.
- Ground: native_ground's painter, between the forests and the roads (LAND_GROWTH switch): the field furlongs as strips of
  dry_grass (winter corn), short_grass (spring corn), meadow_grass (fallow and balks) and base_soil (just ploughed), no trees;
  pasture short_grass, wet meadow meadow_grass, gardens soil and grass, no trees. Elsewhere today's ground, untouched.
- Pieces (--land-growth-pieces): farmsteads and hamlet houses from native Vlandian pieces of measured size (FOOT, KITS),
  baked static (cwe_lg_farms), each cut out of the world navmesh as a nav_obstacles obstacle; their yards painted.

The run must be of this window: its land-use raster's origin and cell size are the build's cx0, cy0 and sp (checked)."""
import hashlib
import json
import os

import numpy as np

import land_growth_fields as lgf

LU = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']
FILES = ('land_growth_landuse.npy', 'land_growth_landuse.json', 'land_growth_furlongs.npz', 'land_growth_paths.json', 'land_growth.json')
TIER_OF_RANK = {1: 3, 2: 3, 3: 3, 4: 2}        # footpath, track, lane: T3 widths and grades; road: T2
MIN_LEN = 40.0                                  # m: shorter path chains are left out (stubs at junctions)
FIELD_MAX_SLOPE = 8.0                           # deg: no strips on a steeper pixel, whatever its furlong


def digest(d):
    h = hashlib.sha256()
    for f in FILES:
        with open(os.path.join(d, f), 'rb') as fh:
            h.update(f.encode()); h.update(fh.read())
    return h.hexdigest()[:16]


def load(d, cx0, cy0, sp, shape):
    for f in FILES:
        if not os.path.exists(os.path.join(d, f)):
            raise SystemExit(f'--land-growth: {f} missing in {d} (run tools/world/land_growth.py on this window first)')
    meta = json.load(open(os.path.join(d, 'land_growth_landuse.json')))
    ox, oy = meta['origin']
    if abs(ox - cx0) > 0.5 or abs(oy - cy0) > 0.5 or abs(meta['sp'] - sp) > 1e-6:
        raise SystemExit(f'--land-growth: the run is of another window (origin {ox:.1f},{oy:.1f} sp {meta["sp"]}; this build '
                         f'{cx0:.1f},{cy0:.1f} sp {sp})')
    lu = np.load(os.path.join(d, 'land_growth_landuse.npy'))
    if lu.shape != tuple(shape):
        raise SystemExit(f'--land-growth: land use {lu.shape} against the heights {tuple(shape)}')
    return dict(dir=os.path.abspath(d), lu=lu, paths=json.load(open(os.path.join(d, 'land_growth_paths.json'))),
                feats=json.load(open(os.path.join(d, 'land_growth.json')))['features'],
                sp=sp,
                heroes=json.load(open(os.path.join(d, 'land_growth.json'))).get('hero_spots') or [],
                hero_yards=json.load(open(os.path.join(d, 'land_growth.json'))).get('hero_yards') or [], digest=digest(d))


def _segment(c, n, sp):
    import roads
    pts = np.asarray(c['pts'], np.float64)
    if len(pts) < 2 or float(np.hypot(*np.diff(pts, axis=0).T).sum()) < MIN_LEN:
        return None
    pts = roads._resample(roads._chaikin(pts), 4.0)
    kind = c.get('kind') or ('footpath', 'track', 'lane', 'road')[c['rank'] - 1]
    return dict(id=f'lg_{n}', tier=TIER_OF_RANK[c['rank']], flags=sorted(['land_growth', kind]), pts=pts,
                a=(int(pts[0][0] / sp), int(pts[0][1] / sp)), b=(int(pts[-1][0] / sp), int(pts[-1][1] / sp)), links=[], culture='',
                surface='road', holloway_m=float(c.get('holloway_m', 0.0)))


def major_segments(lg, H, R, sp, log=print):
    """Lanes and roads as road segments, laid into H / R like the routed roads (higher tiers last)."""
    import roads
    segs = [s for n, c in enumerate(lg['paths']) if c['rank'] >= 3 for s in [_segment(c, n, sp)] if s is not None]
    for s in sorted(segs, key=lambda s: -s['tier']):
        roads._lay(H, R, s['pts'], sp, roads.TIERS[s['tier']])
    km = sum(float(np.hypot(*np.diff(s['pts'], axis=0).T).sum()) for s in segs) / 1000
    log(f'land growth: {len(segs)} lanes and roads laid ({km:.1f} km)')
    return segs


def minor_segments(lg, sp, log=print):
    """Tracks and footpaths as flagged T3 segments (painted, decaled, fine heights; not graded on the coarse heights)."""
    segs = [s for n, c in enumerate(lg['paths']) if c['rank'] <= 2 for s in [_segment(c, n, sp)] if s is not None]
    km = sum(float(np.hypot(*np.diff(s['pts'], axis=0).T).sum()) for s in segs) / 1000
    log(f'land growth: {len(segs)} tracks and footpaths ({km:.1f} km)')
    return segs


_CACHE = {}


def _tables(cfg):
    if cfg['dir'] not in _CACHE:
        _CACHE.clear()
        _CACHE[cfg['dir']] = (np.load(os.path.join(cfg['dir'], 'land_growth_landuse.npy'), mmap_mode='r'),
                              lgf.load(os.path.join(cfg['dir'], 'land_growth_furlongs.npz')))
    return _CACHE[cfg['dir']]


GROUND = ('base_soil', 'grass_flat', 'short_grass', 'meadow_grass', 'dry_grass', 'earth_steppe', 'forest_floor', 'sand',
          'flora_boost', 'town_blades')
TREES = ('trees_broadleaf', 'trees_conifer', 'trees_dry')
CROP_ROLE = ('dry_grass', 'short_grass', 'meadow_grass')   # winter corn, spring corn, fallow
COPSE_TREES = 0.35                                          # share of managed wood under broadleaf clumps (0/1 masks, ~10 m)
# R-155 gap 3 (--land-growth-meadow-trees, S5 12-02): native battle scenes stand trees inside their open ground (biome_012 / 003, the
# scenes the campaign names at Sargot's meadows: tree index 4.8 / 12.6 in a 120 m disc; ours 0). Lone trees and small copses on the open
# grazed land (pasture, meadow, rough and scrub), painted as the ruins' lone tree is (trees_broadleaf discs at 1.0: one or two trees a
# disc), never on a field, verge, headland, yard, garth, path, grove, vine or ruin ground; the ways' clearing (painter 4f) runs after.
MEADOW_TREE_CELL, MEADOW_TREE_P, MEADOW_TREE_R = 70.0, 0.22, 3.5     # m cell, share of cells with a lone tree, its disc (~0.45 a ha)
COPSE_CELL, COPSE_P, COPSE_R, COPSE_SPREAD = 240.0, 0.35, 4.0, 13.0  # a copse of COPSE_N discs within COPSE_SPREAD of its centre
COPSE_N = (3, 7)


def meadow_tree_discs(x0, y0, x1, y1):
    """[(x, y, r)] of the lone trees and copses whose discs reach the box (map metres): stable by world cell (lgf.hsh)."""
    out = []
    for cell, p, seed in ((MEADOW_TREE_CELL, MEADOW_TREE_P, 401), (COPSE_CELL, COPSE_P, 409)):
        pad = COPSE_SPREAD + COPSE_R if seed == 409 else MEADOW_TREE_R
        for i in range(int(np.floor((x0 - pad) / cell)), int(np.floor((x1 + pad) / cell)) + 1):
            for j in range(int(np.floor((y0 - pad) / cell)), int(np.floor((y1 + pad) / cell)) + 1):
                if lgf.hsh(i, j, seed) >= p:
                    continue
                cx = (i + 0.15 + 0.7 * lgf.hsh(i, j, seed + 1)) * cell
                cy = (j + 0.15 + 0.7 * lgf.hsh(i, j, seed + 2)) * cell
                if seed == 401:
                    out.append((float(cx), float(cy), MEADOW_TREE_R))
                    continue
                n = COPSE_N[0] + int(lgf.hsh(i, j, seed + 3) * (COPSE_N[1] - COPSE_N[0] + 1))
                for k in range(n):
                    a = 2 * np.pi * lgf.hsh(i, j, k, seed + 4)
                    d = COPSE_SPREAD * np.sqrt(lgf.hsh(i, j, k, seed + 5)) if k else 0.0
                    out.append((float(cx + d * np.cos(a)), float(cy + d * np.sin(a)), COPSE_R))
    return out


def masks(X, Y, land, cfg, slope=None):
    """Where land growth puts what on the grid X, Y (map metres): dict of masks (field, past, wetm, gard, verge, head, trod, hyard,
    wood_under, wood_edge), the land use c and the furlong lookup (fi, fj, idx, tab). The painter and the work-site rows
    (land_growth_work.py) share it, so a row can't stand where no crop is painted."""
    lu, tab = _tables(cfg)
    wx, wy = X - cfg['cx0'], Y - cfg['cy0']
    sp = cfg['sp']
    ci = np.clip(np.rint(wy / sp).astype(int), 0, lu.shape[0] - 1)
    cj = np.clip(np.rint(wx / sp).astype(int), 0, lu.shape[1] - 1)
    c = np.asarray(lu[ci, cj])
    fi, fj = lgf.furlong_of(wx, wy)
    idx = lgf.lookup(tab, fi, fj)
    soft = np.isin(c, [LU.index('arable'), LU.index('pasture'), LU.index('rough'), LU.index('scrub'), LU.index('meadow')])
    field = lgf.field_mask(tab, idx) & soft & land
    if slope is not None:
        # a field furlong is decided over ~230 m; its steep pixels are no ploughland (the gate: no fields over 8 deg; the painter
        # dump at rm89lg's deserted camera found wheat on 21-27 deg breaks): arable there grazes, scrub stays common
        field &= slope <= FIELD_MAX_SLOPE
    verge = head = trod = np.zeros_like(land)
    if cfg.get('verges'):
        # R-121 hero spots (map metres): a common-grass verge round each anchor, a headland of tall grass where the strips end
        # (Relay-2 11-22: rm89c2's gallows, well and shrine stood in mid-wheat with a bare hole round them)
        verge, head, trod = lgf.verges(X, Y, cfg['verges'])
        own = (c == LU.index('own_ground')) | (c == LU.index('water'))
        head = head & field & land & ~own
        verge, trod = verge & land & ~own, trod & land & ~own
        field &= ~(verge | head)
    wood_under = wood_edge = np.zeros_like(land)
    if cfg.get('woods') is not None and len(cfg['woods']) and field.any():
        # --land-growth-woods: the tile trees (flora cells places them after this step, from the battle scenes) -- no crop under
        # a crown, a headland of tall grass past it (Relay-2 11-22: rm89c3's wheat grew between E2's and N3's pines)
        wood_under, wood_edge = lgf.woods(wx, wy, cfg['woods'])
        wood_under &= field
        wood_edge &= field
        field &= ~(wood_under | wood_edge)
        head = head | wood_edge
    if cfg.get('islands') is not None and field.any():
        # --land-growth-islands: the crop's small pieces that touch no field and no road go back to what grows round them
        st_ = cfg['islands_step']
        g_ = cfg['islands']
        field &= ~g_[np.clip(np.rint(wy / st_).astype(int), 0, g_.shape[0] - 1), np.clip(np.rint(wx / st_).astype(int), 0, g_.shape[1] - 1)]
    hyard = np.zeros_like(land)
    if cfg.get('hero_yards'):
        # R-121's hero yards (things-todo-wild 11-22: wheat swallowed the plough, the well and the cairn; trees hid E2 and E3 from
        # the road): short grass, no strips, no trees
        hyard = lgf.discs(X, Y, cfg['hero_yards']) & land & (c != LU.index('own_ground')) & (c != LU.index('water'))
        field &= ~hyard
    olive = np.zeros_like(land)
    if cfg.get('olives'):
        # --land-growth-olives: the run's olive ground (land_growth_crop code 2 on garden or arable land, as the work rows read it) is a
        # grove in rows, not strips (relay 11-23: the vine and olive gangs worked among scrub)
        cr = _crop(cfg)
        if cr is not None:
            olive = land & np.isin(c, [LU.index('garden'), LU.index('arable')]) & (np.asarray(cr[ci, cj]) == OLIVE_CODE)
            olive &= ~(verge | head | hyard | wood_under)
            field &= ~olive
    vine = np.zeros_like(land)
    if cfg.get('vines'):
        # --land-growth-vines: the run's vine ground (land_growth_crop code 1 on garden or arable land) in rows of hoed soil, grass
        # between, on its slope too (no FIELD_MAX_SLOPE: a vineyard climbs the hill the plough leaves)
        cr = _crop(cfg)
        if cr is not None:
            vine = land & np.isin(c, [LU.index('garden'), LU.index('arable')]) & (np.asarray(cr[ci, cj]) == VINE_CODE)
            vine &= ~(verge | head | hyard | wood_under | olive)
            field &= ~vine
        if cfg.get('vine_beds'):
            # --land-growth-vine-plot-ground (D063, fb2 11-25: rm89vc6's vine_plot stood on plain grass): a plot on a small patch of vine
            # ground read as its neighbours' grass and wheat on the 6.36 m weight texel (earth 0.35 under plot 23's bays). Each bay's own
            # bed (VINE_BED_R round it, map metres) is vine ground too: the hoed ground reaches past the plot's last row.
            own_ = (c == LU.index('own_ground')) | (c == LU.index('water'))
            bed_ = lgf.discs(X, Y, cfg['vine_beds']) & land & ~own_
            vine |= bed_
            field &= ~bed_
            olive &= ~bed_
    garth = gardn = path = np.zeros_like(land)
    if cfg.get('garths'):
        # --land-growth-garths: each built house's garth, a dwelling's kitchen garden and the worn path from its door to the nearest
        # way (garths()); the strips stop at their edge, no flock grazes them
        own = (c == LU.index('own_ground')) | (c == LU.index('water'))
        garth = lgf.discs(X, Y, [g[:3] for g in cfg['garths']]) & land & ~own
        gardn = lgf.discs(X, Y, cfg.get('gardens') or ()) & land & ~own
        path = paths_mask(X, Y, cfg.get('paths') or ()) & land & ~own
        field &= ~(garth | gardn | path)
        olive &= ~(garth | gardn | path)
        vine &= ~(garth | gardn | path)
    ruin = np.zeros_like(land)
    if cfg.get('ruins'):
        # --land-growth-ruin-growth: a deserted house's ground gone back (ruin_grounds), no crop on it (the field mask: an extra such as
        # field_wheat is not cleared by paint() after the strips)
        own = (c == LU.index('own_ground')) | (c == LU.index('water'))
        # (--land-growth-ruin-walls, a front given: the reach over each texel's whole square too, so the ring outlives the floor's growth)
        gw_ = float(X[0, 1] - X[0, 0]) / np.sqrt(2.0) if np.ndim(X) == 2 and np.shape(X)[1] > 1 else 0.0
        ruin = lgf.discs(X, Y, [(r_[0], r_[1], r_[2] + (gw_ if len(r_) > 4 and r_[4] is not None else 0.0)) for r_ in cfg['ruins']]) & land & ~own
        field &= ~ruin
        olive &= ~ruin
        vine &= ~ruin
    rverge = rhead = np.zeros_like(land)
    if cfg.get('road_verges'):
        # (with the garths) a grass verge between every way and its crop: no strip within the tier's half width + ROAD_VERGE
        # --land-growth-verge-texel (R-89 11-24): a texel is the flora's whole square, not its centre -- no crop texel whose square
        # comes within the reach (the reach grown by half the texel's diagonal: +4.5 m at rm89v5g's 6.36 m)
        cell = float(X[0, 1] - X[0, 0]) if cfg.get('verge_texel') and np.ndim(X) == 2 and np.shape(X)[1] > 1 else 0.0
        rverge = reach_mask(X, Y, cfg['road_verges'], grow=cell / np.sqrt(2.0)) & (field | olive | vine)
        field &= ~rverge
        olive &= ~rverge
        vine &= ~rverge
        if cfg.get('road_headland'):
            # road phase 2 (--land-growth-road-headland): past the verge a headland of tall grass road_headland m wide, then the crop
            rhead = reach_mask(X, Y, cfg['road_verges'], grow=cell / np.sqrt(2.0) + float(cfg['road_headland'])) & (field | olive | vine)
            field &= ~rhead
            olive &= ~rhead
            vine &= ~rhead
    past = land & ~field & ((c == LU.index('pasture')) | (c == LU.index('arable'))) & ~(garth | gardn | path | olive | vine | ruin)
    wetm = land & ~field & (c == LU.index('meadow')) & ~ruin
    gard = land & ~field & (c == LU.index('garden')) & ~(olive | vine | ruin)
    return dict(field=field, past=past, wetm=wetm, gard=gard, verge=verge, head=head, trod=trod, hyard=hyard, wood_under=wood_under,
                wood_edge=wood_edge, garth=garth, gardn=gardn, path=path, rverge=rverge, rhead=rhead, olive=olive, vine=vine, ruin=ruin, c=c, fi=fi, fj=fj, idx=idx,
                tab=tab, wx=wx, wy=wy)


OLIVE_CODE = 2             # land_growth_crop's olive (land_growth_work.KIND_CROP)
GROVE_ROW = 8.0            # m between a grove's rows, along its furlong's strips (lgf.strips' angle)
GROVE_BAND = 0.3           # of a row's spacing under the trees (2.4 m: one tree's crown wide)


def _crop(cfg):
    k = ('crop', cfg['dir'])
    if k not in _CACHE:
        p = os.path.join(cfg['dir'], 'land_growth_crop.npy')
        _CACHE[k] = np.load(p) if os.path.exists(p) else None          # (small: read whole, no file held open)
    return _CACHE[k]


def grove_rows(wx, wy, tab, idx, step=GROVE_ROW, band=GROVE_BAND):
    """The rows of a grove: True on a band `band` of every `step` m across its furlong's strip angle (window metres)."""
    ang = tab['ang'][np.maximum(idx, 0)]
    s = (wx * np.cos(ang) + wy * np.sin(ang)) / step
    return (s - np.floor(s)) < band


# --land-growth-vines / --land-growth-vine-plots (relay 11-23; the vineyard meshdump 11-23, run 20261123_201558): native has no vine
# flora kind and no flora flag holds a heading, so a vineyard's rows are (a) painted -- a band of hoed soil every VINE_ROW m across its
# furlong's strip angle, grass between -- and (b) near the ways, where they are seen, stood up from native's vineyard bays
# (natural_plants.xml vineyard_a1-b3: one 3.0-3.2 m bay of trellis and vine, 0.9 m wide, posts 1.2 m into the ground; vineyard_end a
# post) on those same bands, at most VINE_PLOTS[0] prefab instances (D056: scene prefab instances are the load-crash line).
VINE_CODE = 1              # land_growth_crop's vine (land_growth_work.KIND_CROP)
VINE_ROW = 2.2             # m between a vineyard's rows (a bay 0.9 m wide, a man with his basket between)
VINE_BAND = 0.4            # of a row's spacing: the hoed soil under the vines (0.88 m)
VINE_BAY = 3.0             # m along a row between bay origins
VINE_BAYS = ('vineyard_a1', 'vineyard_a2', 'vineyard_a3', 'vineyard_b1', 'vineyard_b2', 'vineyard_b3')
VINE_END = 'vineyard_end'
VINE_PLOT_R = 10.0         # m: a plot is its vine piece's ground within this of its anchor (the piece's point nearest a way)
VINE_PLOT_GAP = 120.0      # m between two plots' anchors
VINE_PLOT_MIN = 8          # bays: a smaller plot is left out
VINE_HOUSE_GAP = 30.0      # m past a house piece's or wild-built place's reach (its garth reaches GARTH_MAX's 30 m)
VINE_PLOTS = [0]           # --land-growth-vine-plots N: at most N prefab instances (0: none)
VINE_EARTH = 0.7           # --land-growth-vine-ground: the vine ground's earth (earth_steppe), the rest flat grass texture
VINE_BED_R = 4.0           # --land-growth-vine-plot-ground: each vine bay's bed of vine ground, m round its origin
VINE_TINT = [None]         # --land-growth-vine-tinted: the prefix of the tinted bays (assets 11-25, cwe_vines.xml: 'cwe_'), None: native's


# --land-growth-garths (R-122, relay 11-23: rm89v5b's inn stood in ripe wheat to its walls, no yard, no way to its door): every house
# the build stands up -- the farm pieces' dwellings and the wild-built inns, alehouses, mills and smithies of the run -- keeps its
# garth, sized from its own household (a holder's claim, an inn's drinkers and lodgers, a mill's homes), a dwelling its kitchen
# garden behind the house, and each a worn path from its door to the nearest way of the run's road network.
GARTH_BASE = {'farmstead': 500.0, 'cottage': 350.0, 'inn': 900.0, 'alehouse': 600.0, 'mill': 500.0, 'windmill': 350.0, 'smithy': 450.0}  # m2
GARTH_PER_HA = 1500.0      # m2 of garth per ha a dwelling's household claims (a holder's 0.6 ha: 1400 m2, r 21 m)
GARTH_PER_DRINKER = 25.0   # m2 an inn's or alehouse's daily drinker (benches, carts)
GARTH_PER_LODGER = 150.0   # m2 a lodger a night (his horse, his cart)
GARTH_PER_HOME = 2.0       # m2 a home a mill or smithy serves (carts waiting)
GARTH_MAX = 2800.0         # m2 (r 30 m)
GARDEN_SHARE = 0.35        # of a dwelling's garth, its kitchen garden behind the house
HAMLET_CLAIM = 0.4         # ha: a hamlet toft (no feature of its own)
PATH_HALF = 1.1            # m: a path's half width
PATH_MAX = 250.0           # m: past this from a way a house has no path of its own (its people go over the fields)
DWELLINGS = ('farmstead', 'cottage')


def garth_area(f):
    """m2 of garth for a feature dict of the run (kind and its household's own numbers)."""
    k = f.get('kind')
    if k in DWELLINGS:
        a = GARTH_BASE[k] + GARTH_PER_HA * float(f.get('claim_ha') or 0.0)
    elif k in ('inn', 'alehouse'):
        a = GARTH_BASE[k] + GARTH_PER_DRINKER * float(f.get('drinkers') or 0.0) + GARTH_PER_LODGER * float(f.get('lodgers') or 0.0)
    else:
        a = GARTH_BASE.get(k, 400.0) + GARTH_PER_HOME * float(f.get('homes') or 0.0)
    return float(min(GARTH_MAX, a))


def _road_points(road_segments):
    pts = []
    for sg in road_segments or ():
        p = np.asarray(sg['pts'], np.float64)
        if len(p) > 1:
            for a, b in zip(p[:-1], p[1:]):
                n = max(1, int(np.ceil(np.hypot(*(b - a)) / 4.0)))
                pts += [a + (b - a) * (k / n) for k in range(n + 1)]
    return np.array(pts) if pts else np.zeros((0, 2))


PATH_ROUND = 3.0           # m: a door path going round its house keeps this off the walls (--farm-open-houses)


def _crosses(a, b, poly):
    """True if the segment a-b passes inside the convex polygon poly (its corners in order)."""
    a, b = np.asarray(a, np.float64), np.asarray(b, np.float64)
    t0, t1, d = 0.0, 1.0, b - a
    n_ = len(poly)
    e0, e1 = poly[1] - poly[0], poly[2] - poly[1]
    sgn = float(np.sign(e0[0] * e1[1] - e0[1] * e1[0])) or 1.0
    for k in range(n_):
        p, q = poly[k], poly[(k + 1) % n_]
        nrm = sgn * np.array([q[1] - p[1], -(q[0] - p[0])])        # outward
        num, den = float(nrm @ (p - a)), float(nrm @ d)
        if abs(den) < 1e-12:
            if num < 0:
                return False
            continue
        t = num / den
        if den > 0:
            t1 = min(t1, t)
        else:
            t0 = max(t0, t)
        if t0 > t1:
            return False
    return t1 - t0 > 1e-6


def _inside(p, poly):
    """True if the point p is inside the convex polygon poly."""
    p = np.asarray(p, np.float64)
    s = [float((poly[(k + 1) % len(poly)][0] - poly[k][0]) * (p[1] - poly[k][1]) - (poly[(k + 1) % len(poly)][1] - poly[k][1]) * (p[0] - poly[k][0]))
         for k in range(len(poly))]
    return all(v > 0 for v in s) or all(v < 0 for v in s)


def door_path(house, x, y, yaw, way):
    """D156 (--farm-open-houses): the worn path of a house placed at x, y (window m, turned yaw rad) to the point `way` on its
    nearest way: [(x0, y0, x1, y1)] window m. It starts at the house's door (farm_variety.DOORS; a house with none: at its wall
    towards the way), goes PATH_ROUND m out and round the house where the straight line would cross it."""
    import farm_variety as fv_
    poly = _piece_poly(house, x, y, yaw, grow=0.5)
    ring = _piece_poly(house, x, y, yaw, grow=PATH_ROUND)
    dr = fv_.door(house, x, y, yaw, grow=PATH_ROUND)
    if dr is None:
        # the wall towards the way: the first point of the centre-to-way line out of the ring
        u = np.array(way, np.float64) - (x, y)
        u /= (np.hypot(*u) or 1.0)
        t = 0.0
        while t < 200.0 and _inside(np.array((x, y)) + u * t, ring):
            t += 0.5
        start = out = tuple(float(v) for v in np.array((x, y)) + u * t)
    else:
        start, out = dr
    segs = [(start, out)] if np.hypot(out[0] - start[0], out[1] - start[1]) > 0.1 else []
    if not _crosses(out, way, poly):
        return segs + [(out, tuple(way))]
    # round the house: by one corner of the ring, or two neighbouring ones, the shortest whose legs keep off the house
    best = None
    C = [tuple(c) for c in ring]
    for i in range(4):
        legs = [(out, C[i]), (C[i], tuple(way))]
        if not any(_crosses(a, b, poly) for a, b in legs):
            L = sum(np.hypot(b[0] - a[0], b[1] - a[1]) for a, b in legs)
            best = min(best or (L, legs), (L, legs), key=lambda v: v[0])
        for j in ((i + 1) % 4, (i + 3) % 4):
            legs = [(out, C[i]), (C[i], C[j]), (C[j], tuple(way))]
            if not any(_crosses(a, b, poly) for a, b in legs):
                L = sum(np.hypot(b[0] - a[0], b[1] - a[1]) for a, b in legs)
                best = min(best or (L, legs), (L, legs), key=lambda v: v[0])
    return segs + (best[1] if best else [(out, tuple(way))])


def garths(run_dir, sites, wild, road_segments, cx0, cy0):
    """The garths, kitchen gardens and paths (map metres) of the houses a build stands up. sites: pieces()'s placed sites (window
    metres: kit, at, feature index or None for a hamlet toft); wild: [(id lp_kind_n, (x, y))] the wild-built places of the run
    (window metres); road_segments: the window's ways (pts window metres). Returns dict(garths=[(x, y, r, kind)],
    gardens=[(x, y, r)], paths=[(x0, y0, x1, y1, half)])."""
    import land_growth_places as lgpl
    run = json.load(open(os.path.join(run_dir, 'land_growth.json')))
    feats = run['features']
    by_id = dict(zip(lgpl.ids(feats), feats))
    R = _road_points(road_segments)
    out = dict(garths=[], gardens=[], paths=[])
    houses = []
    for s in sites or ():
        if not s['kit'] in DWELLINGS:
            continue                                       # (ruins keep their weeds; no garth)
        f = feats[s['feature']] if s.get('feature') is not None else dict(kind='farmstead', claim_ha=HAMLET_CLAIM)
        hz = (s['house'], float(s['house_yaw'])) if OPEN_HOUSES[0] and s.get('house') else None
        houses.append((float(s['at'][0]), float(s['at'][1]), f, hz))
    for pid, (x, y) in wild or ():
        f = by_id.get(pid)
        if f is not None:
            houses.append((float(x), float(y), f, None))
    for x, y, f, hz in houses:
        a = garth_area(f)
        r = float(np.sqrt(a / np.pi))
        ux, uy = 0.0, -1.0
        if len(R):
            d = np.hypot(R[:, 0] - x, R[:, 1] - y)
            k = int(np.argmin(d))
            if d[k] > 1.0:
                ux, uy = (R[k, 0] - x) / d[k], (R[k, 1] - y) / d[k]
            if hz is not None and d[k] <= PATH_MAX:
                # D156 (--farm-open-houses): from the house's own door, round the house, to the way
                for (ax, ay), (bx, by) in door_path(hz[0], x, y, hz[1], (float(R[k, 0]), float(R[k, 1]))):
                    out['paths'].append((ax + cx0, ay + cy0, bx + cx0, by + cy0, PATH_HALF))
            elif r < d[k] <= PATH_MAX:
                # from the garth's edge to the way
                out['paths'].append((x + ux * r * 0.8 + cx0, y + uy * r * 0.8 + cy0, float(R[k, 0]) + cx0, float(R[k, 1]) + cy0, PATH_HALF))
        out['garths'].append((x + cx0, y + cy0, r, f.get('kind')))
        if f.get('kind') in DWELLINGS:
            # the kitchen garden: behind the house, away from the way
            rg = float(np.sqrt(GARDEN_SHARE * a / np.pi))
            out['gardens'].append((x - ux * (r - rg * 0.6) + cx0, y - uy * (r - rg * 0.6) + cy0, rg))
    return out


ROAD_VERGE = 1.5           # m of grass verge past a way's half width before the crop (D059, R-89 11-23: rm89v4's caravans walked in wheat)
# --land-growth-verge-texel: cfg['verge_texel'] (LAND_GROWTH, so the painter's workers have it): the verge test on each texel's whole
# square (R-89 11-24: at 6.36 m a crop texel 2.9 m out reached over a track's centre line)


def road_verges(road_segments, cx0, cy0):
    """[(x0, y0, x1, y1, reach)] map metres: every piece of the window's ways (pts window metres), reach its tier's half width
    (or its own 'half') + ROAD_VERGE from the centre line: T1 5.0, T2 3.5, T3 2.9 m."""
    import roads
    out = []
    for sg in road_segments or ():
        p = np.asarray(sg['pts'], np.float64)
        reach = float(sg.get('half') or roads.TIERS[int(sg.get('tier') or 3)]['half']) + ROAD_VERGE
        for a, b in zip(p[:-1], p[1:]):
            out.append((a[0] + cx0, a[1] + cy0, b[0] + cx0, b[1] + cy0, reach))
    return out


def reach_mask(X, Y, segs, grow=0.0):
    """Points within each segment's reach (+ grow) of its centre line [(x0, y0, x1, y1, reach)], no wobble (a verge's least width is
    the point). A regular grid (X rows equal, Y columns equal) is cut per segment to its box; any other points tested whole."""
    if grow and len(segs):
        segs = [tuple(s_[:4]) + (float(s_[4]) + grow,) for s_ in segs]
    X = np.asarray(X, np.float64)
    Y = np.asarray(Y, np.float64)
    m = np.zeros(X.shape, bool)
    if not len(segs) or not X.size:
        return m
    S = np.asarray(segs, np.float64)
    lo_x, hi_x = np.minimum(S[:, 0], S[:, 2]) - S[:, 4], np.maximum(S[:, 0], S[:, 2]) + S[:, 4]
    lo_y, hi_y = np.minimum(S[:, 1], S[:, 3]) - S[:, 4], np.maximum(S[:, 1], S[:, 3]) + S[:, 4]
    S = S[(hi_x >= X.min()) & (lo_x <= X.max()) & (hi_y >= Y.min()) & (lo_y <= Y.max())]
    if not len(S):
        return m
    grid = X.ndim == 2 and X.shape[0] > 1 and X.shape[1] > 1 and np.all(X[0] == X[-1]) and np.all(Y[:, 0] == Y[:, -1]) \
        and np.all(np.diff(X[0]) > 0) and np.all(np.diff(Y[:, 0]) > 0)
    xs, ys = (X[0], Y[:, 0]) if grid else (None, None)
    for x0, y0, x1, y1, r in S:
        if grid:
            j0, j1 = np.searchsorted(xs, min(x0, x1) - r), np.searchsorted(xs, max(x0, x1) + r, 'right')
            i0, i1 = np.searchsorted(ys, min(y0, y1) - r), np.searchsorted(ys, max(y0, y1) + r, 'right')
            if j1 <= j0 or i1 <= i0:
                continue
            sl = (slice(i0, i1), slice(j0, j1))
            px, py = X[sl], Y[sl]
        else:
            sl = (X > min(x0, x1) - r) & (X < max(x0, x1) + r) & (Y > min(y0, y1) - r) & (Y < max(y0, y1) + r)
            if not sl.any():
                continue
            px, py = X[sl], Y[sl]
        L2 = (x1 - x0) ** 2 + (y1 - y0) ** 2
        t = np.clip(((px - x0) * (x1 - x0) + (py - y0) * (y1 - y0)) / L2, 0, 1) if L2 > 1e-9 else 0.0
        m[sl] |= np.hypot(px - (x0 + t * (x1 - x0)), py - (y0 + t * (y1 - y0))) < r
    return m


def paths_mask(X, Y, paths):
    """Pixels within a path's half width (a 2 m hash wobbles its edge) of the segments [(x0, y0, x1, y1, half)]."""
    m = np.zeros(np.shape(X), bool)
    if not len(paths):
        return m
    wob = 0.8 + 0.4 * lgf.hsh(np.floor(X / 2.0), np.floor(Y / 2.0), 61)
    for x0, y0, x1, y1, half in paths:
        L2 = (x1 - x0) ** 2 + (y1 - y0) ** 2
        if L2 < 1e-6:
            continue
        lo_x, hi_x, lo_y, hi_y = min(x0, x1) - 3 * half, max(x0, x1) + 3 * half, min(y0, y1) - 3 * half, max(y0, y1) + 3 * half
        box = (X > lo_x) & (X < hi_x) & (Y > lo_y) & (Y < hi_y)
        if not box.any():
            continue
        t = np.clip(((X[box] - x0) * (x1 - x0) + (Y[box] - y0) * (y1 - y0)) / L2, 0, 1)
        d = np.hypot(X[box] - (x0 + t * (x1 - x0)), Y[box] - (y0 + t * (y1 - y0)))
        m[box] |= d < half * wob[box]
    return m


def garths_digest(g):
    return hashlib.sha256(json.dumps([[[round(float(v), 1) if isinstance(v, (int, float)) else v for v in r] for r in g.get(k, ())]
                                      for k in ('garths', 'gardens', 'paths', 'road_verges')]).encode()).hexdigest()[:8]


def crop_feather(m, wx, wy, n):
    """--land-growth-crop-feather N (S5's vc16 review, 12-02: W4_near's wheat edge stood as 1.6 m grid steps of full-height corn):
    the crop's weight over its own mask m, 1 deep inside and thinning over the n texels nearest the crop's edge, times a per-metre
    value noise, so the edge breaks up raggedly as a native field's soft brush does. The texel's depth k is how many 3x3 erosions
    it survives (0 at the edge, capped at n); weight = clip((k + u) / n, 0, 1), u in [0, 1) from lgf.hsh. The array's own border
    is not an edge (the tile's edge is padded with itself), so a field running on into the next tile is not feathered there."""
    w = m.astype(np.float32)
    if n <= 0 or not m.any():
        return w
    depth = np.zeros(m.shape, np.int16)
    cur = m.copy()
    for _ in range(int(n)):
        pd = np.pad(cur, 1, mode='edge')
        er = cur.copy()
        for di in (0, 1, 2):
            for dj in (0, 1, 2):
                er &= pd[di:di + m.shape[0], dj:dj + m.shape[1]]
        depth += er
        cur = er
        if not cur.any():
            break
    u = lgf.hsh(np.floor(wx).astype(np.int64), np.floor(wy).astype(np.int64), 59).astype(np.float32)
    w[m] = np.clip((depth[m] + u[m]) / float(n), 0.0, 1.0)
    return w


def paint(cov, s, X, Y, land, cfg, extras=(), flat_of=None, slope=None, keep=None):
    """The painter's step (native_ground.Painter._paint, after 4e forests): X, Y in map metres; cov[role channel, res, res].
    keep (a dict): keep['trees'] = [(role, mask)] the tree layers this step stood (the olive rows, a ruin's lone tree), for the painter
    to stand again after the tile-tree overlay (--stamp-all --tile-trees clears every painter tree layer map-wide: rm89vc1 11-24, the
    olive camera showed no olive tree)."""
    if keep is not None:
        keep['trees'] = []
    q_ = masks(X, Y, land, cfg, slope)
    field, past, wetm, gard, verge, head, trod, hyard = (q_[k] for k in ('field', 'past', 'wetm', 'gard', 'verge', 'head', 'trod', 'hyard'))
    wood_under, wood_edge, c, fi, fj, idx, tab, wx, wy = (q_[k] for k in ('wood_under', 'wood_edge', 'c', 'fi', 'fj', 'idx', 'tab', 'wx', 'wy'))
    ground = [s[r] for r in GROUND + tuple(extras) if r in s]
    trees = [s[r] for r in TREES if r in s]
    if field.any():
        sid, frac, crop, ploughed, balk = lgf.strips(wx, wy, tab, idx, fi, fj)
        for k in ground + trees:
            cov[k, field] = 0
        wheat = 'field_wheat' in s and 'base_soil' in s
        feather = int(cfg.get('crop_feather') or 0)
        for q, role in enumerate(CROP_ROLE):
            m = field & (crop == q) & ~ploughed & ~balk
            if wheat and q < 2:
                # winter and spring corn: native's field wheat (its own seasons) on bare soil
                cov[s['base_soil']][m] = 1.0
                if feather > 0 and np.ndim(m) == 2:
                    # the corn thins out at its edge over the soil (base_soil stays 1: no bare ring)
                    cov[s['field_wheat']][m] = crop_feather(m, wx, wy, feather)[m]
                else:
                    cov[s['field_wheat']][m] = 1.0
            elif role in s:
                cov[s[role]][m] = 1.0
        if 'base_soil' in s:
            cov[s['base_soil']][field & ploughed & ~balk] = 1.0
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][field & balk] = 1.0
    for m, role in ((past, 'short_grass'), (wetm, 'meadow_grass')):
        if m.any() and role in s:
            tot = sum(cov[k][m] for k in ground)
            for k in ground:
                cov[k, m] = 0
            cov[s[role]][m] = np.maximum(tot, 1.0)
    if gard.any():
        for k in ground + trees:
            cov[k, gard] = 0
        if 'base_soil' in s:
            cov[s['base_soil']][gard] = 0.5
        if 'short_grass' in s:
            cov[s['short_grass']][gard] = 0.5
    # The rest of a lived-in land (round 5's tour: a managed-wood cell left to the native recipe stood as bare grey soil): its
    # bare ground goes to what is grazed or grown there; rock, sand and steppe ground stay as painted.
    BARE = [s[r] for r in ('base_soil', 'grass_flat') if r in s]
    common = land & ~field & np.isin(c, [LU.index('rough'), LU.index('scrub')])
    copse = land & ~field & (c == LU.index('managed_wood'))
    for m, role in ((common, 'short_grass'), (copse, 'short_grass')):
        # (managed wood as wood-pasture: grass under the trees -- forest_floor's ground texture is base_soil's grey soil)
        if m.any() and role in s:
            moved = sum(cov[k][m] for k in BARE) if BARE else 0.0
            for k in BARE:
                cov[k, m] = 0
            cov[s[role]][m] = cov[s[role]][m] + moved
    if copse.any() and 'trees_broadleaf' in s:
        # coppice and wood-pasture: broadleaf clumps (the tree masks act as 0/1 patterns, as the forest step's: a uniform 0.35
        # placed no tree in rm89lg 5b) on about COPSE_TREES of the ground, ~10 m clumps; the forest step's own trees kept
        clump = (lgf.hsh(np.floor(wx / 10.0), np.floor(wy / 10.0), 31) < COPSE_TREES).astype(np.float32)
        cov[s['trees_broadleaf']][copse] = np.maximum(cov[s['trees_broadleaf']][copse], clump[copse])
    if verge.any() or head.any():
        for k in ground:
            cov[k, verge | head] = 0
        for k in trees:
            cov[k, head] = 0          # (was crop: no tree in the headland either)
        if 'short_grass' in s:
            cov[s['short_grass']][verge] = 1.0
            cov[s['short_grass']][verge & trod] = 0.65
        if 'base_soil' in s:
            cov[s['base_soil']][verge & trod] = 0.35
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][head] = 1.0
    if hyard.any():
        for k in ground + trees:
            cov[k, hyard] = 0
        if 'short_grass' in s:
            cov[s['short_grass']][hyard] = 1.0
    olive = q_['olive']
    if olive.any():
        # --land-growth-olives: a grove, grazed short under its trees, the trees (trees_dry, olive only with the switch) in rows
        for k in ground + trees:
            cov[k, olive] = 0
        if 'short_grass' in s:
            cov[s['short_grass']][olive] = 1.0
        if 'trees_dry' in s:
            ot_ = olive & grove_rows(wx, wy, tab, idx)
            cov[s['trees_dry']][ot_] = 1.0
            if keep is not None:
                keep['trees'].append(('trees_dry', ot_))
    vine = q_['vine']
    if vine.any():
        # --land-growth-vines: rows of hoed soil under the vines (the plots' bays stand on them), grass grazed short between
        for k in ground + trees:
            cov[k, vine] = 0
        rows = vine & grove_rows(wx, wy, tab, idx, VINE_ROW, VINE_BAND)
        gap = vine & ~rows
        if cfg.get('vine_ground') and 'earth_steppe' in s:
            # --land-growth-vine-ground (D063, relay 11-24: rm89vc5's plot stood "pasted on" in meadow): the 0.88 m rows alias away on
            # the 6.36 m weight texel, so the ground read as short grass -- its tall dry tufts and shrub_d bushes through the vines --
            # and base_soil's flora is the wheat (wheat_group_summer). A medieval vineyard is hoed bare two or three times a year:
            # the whole vine ground is the region's earth (earth_steppe, no flora) with a little flat grass texture, no flora role.
            cov[s['earth_steppe']][vine] = VINE_EARTH
            if 'grass_flat' in s:
                cov[s['grass_flat']][vine] = 1.0 - VINE_EARTH
            rows = gap = vine & False
        if 'base_soil' in s:
            cov[s['base_soil']][rows] = 0.65
        if 'short_grass' in s:
            cov[s['short_grass']][rows] = 0.35
            cov[s['short_grass']][gap] = 0.6
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][gap] = 0.4
    rverge, rhead = q_['rverge'], q_['rhead']
    if rverge.any():
        # D059: the verge between a way and its crop, grass grazed short with tall grass at the crop's edge
        for k in ground + trees:
            cov[k, rverge] = 0
        if 'short_grass' in s:
            cov[s['short_grass']][rverge] = 1.0 if rhead.any() else 0.6
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][rverge] = 0.0 if rhead.any() else 0.4
    if rhead.any():
        # road phase 2 (--land-growth-road-headland): short grass on the verge, then a headland of tall grass, then the plough
        for k in ground + trees:
            cov[k, rhead] = 0
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][rhead] = 1.0
    garth, gardn, path = q_['garth'], q_['gardn'], q_['path']
    if garth.any() or gardn.any() or path.any():
        # --land-growth-garths: the garth grazed short and worn, the kitchen garden dug beds, the path worn soil; no tree, no crop
        for k in ground + trees:
            cov[k, garth | gardn | path] = 0
        for m, soil, grass in ((garth, 0.25, 0.75), (gardn, 0.7, 0.3), (path, 0.6, 0.4)):
            if 'base_soil' in s:
                cov[s['base_soil']][m] = soil
            if 'short_grass' in s:
                cov[s['short_grass']][m] = grass
    yard = np.zeros_like(land)
    # a farm piece (--land-growth-pieces): no trees or crop through it; its yard trodden soil and grass (lgf.discs: the same test,
    # on each disc's own box with --land-growth-fast-discs)
    yard |= lgf.discs(X, Y, [(px, py, pr) for px, py, pr in cfg.get('pieces') or ()])
    yard &= land
    if yard.any():
        for k in ground + trees:
            cov[k, yard] = 0
        if 'base_soil' in s:
            cov[s['base_soil']][yard] = 0.6
        if 'short_grass' in s:
            cov[s['short_grass']][yard] = 0.4
    ruin = q_['ruin']
    if ruin.any():
        # --land-growth-ruin-growth: a deserted house's ground gone back (no trodden yard): tall grass, patches of undergrowth (the forest
        # floor's ferns, shrubs and dry plants: the elder and bramble), a holder's lone tree from its garden -- painted flora, no prefab
        for k in ground + trees:
            cov[k, ruin] = 0
        under = ruin & (lgf.hsh(np.floor(X / RUIN_PATCH), np.floor(Y / RUIN_PATCH), 67) < RUIN_UNDER)
        rw_ = [r_ for r_ in cfg['ruins'] if len(r_) > 4 and r_[4] is not None]
        # --land-growth-ruin-walls: each house's floor over every texel its floor disc touches (the flora blends between the texel's
        # corners: at 6.36 m a 6.4 m disc kept a corner or two), and its undergrowth behind it, tall grass only on the lane's side
        grow_ = float(X[0, 1] - X[0, 0]) / np.sqrt(2.0) if rw_ and np.ndim(X) == 2 and np.shape(X)[1] > 1 else 0.0
        for x_, y_, r_, _t, (fx_, fy_) in rw_:
            under &= ~(lgf.discs(X, Y, [(x_, y_, r_ + grow_)]) & ((X - x_) * fx_ + (Y - y_) * fy_ > 0))
        if 'meadow_grass' in s:
            cov[s['meadow_grass']][ruin] = 0.8
            cov[s['meadow_grass']][under] = 0.3
        if 'short_grass' in s:
            cov[s['short_grass']][ruin & ~under] = 0.2
        if 'forest_floor' in s:
            cov[s['forest_floor']][under] = 0.7
        # the house's own floor short (thin soil over the rubble), so its footings stand above the grass and the weeds ring them
        # (rm89vc1 11-24: an old cottager's 0.5 m stone piles lay hidden in the tall grass at 24 m)
        floor = lgf.discs(X, Y, [(r_[0], r_[1], r_[2] - RUIN_REACH + RUIN_FLOOR + (grow_ if len(r_) > 4 and r_[4] is not None else 0.0))
                                 for r_ in cfg['ruins']]) & ruin
        for k in ground:
            cov[k, floor] = 0
        if 'short_grass' in s:
            cov[s['short_grass']][floor] = 0.8
        if 'trees_broadleaf' in s:
            tree = lgf.discs(X, Y, [(r_[3][0], r_[3][1], RUIN_TREE) for r_ in cfg['ruins'] if r_[3] is not None]) & ruin
            cov[s['trees_broadleaf']][tree] = 1.0
            if keep is not None:
                keep['trees'].append(('trees_broadleaf', tree))
    mtree = np.zeros(field.shape, bool)
    if cfg.get('meadow_trees') and 'trees_broadleaf' in s and np.ndim(X) == 2 and np.size(X):
        # --land-growth-meadow-trees (R-155 gap 3): lone trees and copses on the open grazed land only
        openl = (past | wetm | common) & land & ~(field | verge | head | trod | hyard | rverge | rhead | garth | gardn | path | yard | olive
                                                  | vine | ruin | gard)
        if openl.any():
            ds_ = meadow_tree_discs(float(np.min(X)), float(np.min(Y)), float(np.max(X)), float(np.max(Y)))
            if ds_:
                mtree = lgf.discs(X, Y, ds_) & openl
                cov[s['trees_broadleaf']][mtree] = 1.0
                if keep is not None:
                    keep['trees'].append(('trees_broadleaf', mtree))
    drift = np.zeros(field.shape, bool)
    if 'flower_drifts' in s:
        # --meadow-mix: flowers in mass where a slow noise is high over the meadow and (less) the pasture, plain sward between
        import native_ground as ng_
        cov[s['flower_drifts']][:] = np.where(land, 0.0, cov[s['flower_drifts']])
        for role, m, (share, wl), seed in (('meadow_grass', wetm | head | rhead | (field & (cov[s.get('meadow_grass', 0)] >= 0.5)), ng_.DRIFT_MEADOW, 4127),
                                           ('short_grass', (past | common | verge | hyard) & ~trod, ng_.DRIFT_PASTURE, 4129)):
            if role not in s:
                continue
            d_ = m & (cov[s[role]] >= 0.5) & (ng_.vnoise(X, Y, wl, seed) > ng_.noise_quantile(1.0 - share, octaves=1))
            cov[s['flower_drifts']][d_] = 1.0
            drift |= d_
    if flat_of:
        # With ground palettes a flora role is a mask over its ground texture (native_ground.FLAT_OF): the texture under
        # every mask this step set (rm89lg 5b: the masks alone left base_soil showing, the grey ground)
        touched = field | past | wetm | gard | common | copse | yard | verge | head | hyard | garth | gardn | path | rverge | rhead | olive | vine | ruin
        for r, fl in flat_of.items():
            if r in s and fl in s:
                cov[s[fl]][touched] = np.maximum(cov[s[fl]][touched], cov[s[r]][touched])
    return dict(field=int(field.sum()), pasture=int(past.sum()), meadow=int(wetm.sum()), garden=int(gard.sum()),
                common=int(common.sum()), copse=int(copse.sum()), yard=int(yard.sum()), verge=int(verge.sum()), headland=int(head.sum()),
                hero_yard=int(hyard.sum()), wood_under=int(wood_under.sum()), wood_edge=int(wood_edge.sum()), garth=int(garth.sum()),
                kitchen_garden=int(gardn.sum()), path=int(path.sum()), road_verge=int(rverge.sum()), olive=int(olive.sum()),
                vine=int(vine.sum()), ruin=int(ruin.sum()), flower_drift=int(drift.sum()), meadow_trees=int(mtree.sum()))


# --- farm pieces (--land-growth-pieces) ---------------------------------------------------------------------------------
# Native Vlandian pieces whose size is measured: (x0, y0, x1, y1) in the piece's own frame and z0, how deep its foundation
# reaches under its origin -- the meshdump's extents (support_meshes/<mesh>.tsv, MeshExport.cs). Barns, storage and the
# other european_village_house_* have no meshdump yet (their world boxes are scaled instances): they wait for one.
FOOT = {
    'european_village_house_a': ((-13.7, -7.4, 13.7, 7.3), -2.5),
    'hut_a': ((-3.5, -2.2, 3.5, 2.4), -1.7),
    'hut_b': ((-4.6, -3.1, 4.4, 2.4), -1.9),
    'hut_c': ((-3.3, -2.2, 3.2, 2.4), -1.9),
    # --land-growth-deserted's pieces, measured by the meshdump 11-23 (run 20261123_122245, the Hybrid module's support_meshes): stone
    # piles of the cultures (cairn-sized: footings and a chimney stub), the rubble heaps, and the shrubs and the young tree by their
    # trunk only (a canopy is no footprint: the piece stands where its trunk does)
    'stone_pile_a': ((-1.33, -1.40, 1.39, 1.18), -0.19),
    'stone_pile_b': ((-0.90, -0.83, 0.93, 0.75), -0.16),
    'stone_pile_green_a': ((-0.24, -0.39, 0.43, 0.47), -0.04),
    'stone_pile_green_b': ((-0.20, -0.53, 0.42, 0.75), -0.09),
    'ruinous_battania_castle_stone_heap_a': ((-1.18, -0.79, 1.25, 0.74), -0.12),
    'ruinous_battania_castle_stone_heap_b': ((-3.57, -2.76, 3.31, 2.74), -0.65),
    'shrub_b': ((-0.4, -0.4, 0.4, 0.4), -0.29),
    'shrub_c': ((-0.4, -0.4, 0.4, 0.4), -0.29),
    'shrub_d': ((-0.4, -0.4, 0.4, 0.4), -0.38),
    'flora_tree_forest_beech_young_c': ((-0.4, -0.4, 0.4, 0.4), -0.3),
    # --land-growth-vine-plots: native's vineyard bays along their +x from the origin, posts 1.2 m into the ground (meshdump 11-23, run
    # 20261123_201558)
    'vineyard_a1': ((-0.19, -0.43, 3.02, 0.35), -1.2),
    'vineyard_a2': ((-0.14, -0.40, 3.02, 0.40), -1.2),
    'vineyard_a3': ((-0.14, -0.39, 2.85, 0.49), -1.2),
    'vineyard_b1': ((-0.19, -0.43, 3.02, 0.35), -1.2),
    'vineyard_b2': ((-0.14, -0.40, 3.02, 0.40), -1.2),
    'vineyard_b3': ((-0.14, -0.39, 2.85, 0.49), -1.2),
    'vineyard_end': ((-0.09, -0.09, 0.09, 0.09), -1.18),
    # --land-growth-farm-yard's pieces, measured OFFLINE by tools/assets/prefab_shapes.py 11-28 (the prefab's meshes read from the
    # packs: the same numbers as the meshdump's for the house, the huts and the stone piles above, so no game run is needed for a
    # new piece). All stand on their own lowest vertex (z0 about 0): no legs or shaft to bury.
    'bd_straw_a': ((-1.71, -1.68, 1.66, 1.77), 0.0),          # a round heap of straw, 1.78 m high: at 1.5 a hay rick
    'bd_wood_heap_a': ((-1.20, -0.81, 1.09, 0.35), -0.01),    # split logs heaped, 1.1 m
    'bd_log_and_axe': ((-0.38, -0.39, 0.92, 0.39), -0.01),    # the chopping block
    'bd_cart_c': ((-0.88, -1.10, 0.97, 2.33), 0.10),          # a small cart upright on its wheels (bd_cart_a rests tipped on its shafts and read as fallen; bd_hay_cart_a is 50,000 triangles)
    'bd_wheelbarrow_a': ((-3.07, -0.62, 0.36, 0.62), -0.03),
    'bd_manure_a': ((-1.26, -1.16, 1.25, 1.29), -0.05),
}
# A kit piece may be scaled: 'prefab@scale' (uniform). Its footprint and foundation scale with it; the bake writes the scale.
LIE = ('stone_pile_', 'ruinous_battania_castle_stone_heap_', 'shrub_', 'flora_tree_', 'vineyard_', 'bd_', 'cwe_pb_')   # rubble, growth, vines, yard pieces: on the ground
LIE_FALL = 0.7          # m of fall under a lying piece at most (its stones settle into a slope; more and an edge floats)
LIE_SINK = 0.12         # m a lying piece sits below its footprint's mean ground (grassed in)
# A low heap's own sink (R-132 asset kits 11-29): bd_manure_a is a flat dome (mesh z -0.05..1.0, its skirt at 0): sunk LIE_SINK on
# flat ground 52 % of its vertices are under it (S2 fails over 50 %); at 0.03, 3 % flat and 24 % on a 0.35 m fall (meshes.json).
SINK_OF = {'bd_manure_a': 0.03, **{k: 0.03 for k in ('cwe_pb_handcart', 'cwe_pb_wool', 'cwe_pb_wool_bales', 'cwe_pb_grain_sacks',
           'cwe_pb_flour_sacks', 'cwe_pb_hides', 'cwe_pb_log_pile', 'cwe_pb_boards', 'cwe_pb_apples', 'cwe_pb_cabbages', 'cwe_pb_leeks',
           'cwe_pb_melons', 'cwe_pb_olives', 'cwe_pb_grapes')}}   # (R-138: PB's goods and handcart stand on their base: a skirt's sink only)
# The yard pieces and vine bays on BOTH grounds the game draws (R-132 asset kits 11-29): seated on the fine heights, 29 yard pieces
# stood 0.3-0.8 m over the coarse terrain under them (S1c) and vine posts 0.5 m+ in it (S2c), where the tile relief parts the two.
# settle(coarse=) leaves such a piece out by the inspector's own lines, a little inside them: more than SEAT_FLOAT_SHARE of its
# footprint's samples over SEAT_FLOAT m under its seat on either ground (S1: over 25 % of the base over 0.3 m), or its mean depth in
# either ground over SEAT_BURY_SHARE of its height (S2: over half the mesh under). The first cut (any sample 0.35 m in) left out
# 1,267 of vc11's yard pieces and vine bays, most of which the inspector passes.
SEAT_FLOAT, SEAT_FLOAT_SHARE, SEAT_BURY_SHARE = 0.28, 0.22, 0.4
# --yard-ground-agree M (D137 D, R-132 11-30; 0 = off): a yard piece goes where the fine and the coarse ground part by more than M
# under it (75th percentile of its footprint's samples). Seated on the fine, such a piece floats or sinks 0.2-0.6 m on the coarse
# terrain the game draws past the fine ring (vc13: bd_cart_c, bd_wheelbarrow_a, bd_manure_a x3 by S1c / S2c, though off_ground
# passed them). At 0.12 on plan_noown_f7f7d441: 60 of 367 yard pieces, every one of those rows.
YARD_AGREE = [0.0]
SEAT_HEIGHT = {'bd_wood_heap_a': 1.11, 'bd_log_and_axe': 1.06, 'bd_manure_a': 1.0, 'bd_wheelbarrow_a': 0.75, 'bd_cart_c': 1.2,
               'bd_straw_a': 1.78, 'vineyard_a1': 1.31, 'vineyard_a2': 1.66, 'vineyard_a3': 0.99, 'vineyard_b1': 1.62,
               'vineyard_b2': 1.38, 'vineyard_b3': 1.54, 'vineyard_end': 1.66}   # m over the origin (meshes.json, cwe_inspect lib)


def _base(key):
    return key.split('@')[0]


def _scale(key):
    return float(key.split('@')[1]) if '@' in key else 1.0


def _foot(key):
    (x0, y0, x1, y1), z0 = FOOT[_base(key)]
    s = _scale(key)
    return (x0 * s, y0 * s, x1 * s, y1 * s), z0 * s


def _lies(key):
    return _base(key).startswith(LIE)


def _seat(key, zs):
    """(z of the origin, too steep?) on the ground under a piece's footprint: a building at its highest ground (the foundation takes the
    fall), rubble and growth at its mean, a little sunk, the fall at most LIE_FALL."""
    if _lies(key):
        return float(np.mean(zs)) - SINK_OF.get(_base(key), LIE_SINK) * _scale(key), (max(zs) - min(zs)) > LIE_FALL
    return max(zs) - 0.1, (max(zs) - min(zs)) > -_foot(key)[1]
# Kits in the site frame: +x along the contour, +y down the slope (the front, towards the valley and mostly the lane);
# (prefab, dx, dy, yaw deg). A farmstead's toft: the house along the contour, a shed behind it, a hut at its end.
KITS = {
    'farmstead': [('european_village_house_a', 0.0, 0.0, 0.0), ('hut_b', -6.0, -16.0, 0.0), ('hut_c', 21.0, -6.0, 90.0)],
    # a cottager's: one small house and a shed (run 7; barns, wells and carts wait for the meshdump)
    'cottage': [('hut_b', 0.0, 0.0, 0.0), ('hut_a', 10.0, -3.0, 90.0)],
}
# --land-growth-deserted (the relay 11-23: "the kit follows each site's own cause and year"): a house the run left (fate deserted) as what
# is left of it after its years. Old (DESERTED_OLD years and more: run 7's are all 100, left in the hard century by a holder or a
# cottager): low grassed footings of the culture's field stones along a house's own footprint (a holder's 9 x 6 m, a cottager's 7 x 5),
# a chimney stub at a gable end, elder and bramble (the shrubs) in and by it, and by a holder's a lone tree from its garden (no native
# fruit tree: the orchards' young beech). Younger: a fallen gable (the rubble heap at half size, 1.4 m) in it. Charred timbers only for
# a raid or war cause, which run 7 has none of (burned_wood waits for its meshdump). Vlandian and Imperial field stones, Battania's own.
DESERTED_OLD = 60
STONES = dict(vlandia=('stone_pile_a@0.75', 'stone_pile_a@0.6'), empire=('stone_pile_b@1.0', 'stone_pile_b@0.85'),
              battania=('stone_pile_green_b@1.3', 'stone_pile_green_a@1.4'))


def _deserted_kit(size, culture, old, walls=False):
    a, b = STONES.get(culture, STONES['vlandia'])
    hx, hy = (4.5, 3.0) if size == 'holder' else (3.5, 2.5)
    if walls:
        return _deserted_walls_kit(size, a, b, hx, hy, old)
    kit = [('ruinous_battania_castle_stone_heap_a@0.9', -hx, 0.0, 90.0)]                     # the chimney stub at the uphill gable: the house
    kit += [(a if k % 2 else b, x, y, 37.0 * k) for k, (x, y) in enumerate(
        [(-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)] + ([(0.0, -hy), (0.0, hy)] if size == 'holder' else []))]
    if not old:
        kit.append(('ruinous_battania_castle_stone_heap_b@0.5', 0.8, 0.0, 10.0))
    kit += [('shrub_d', 1.0, 0.6, 20.0), ('shrub_b@0.85', hx + 2.5, hy + 1.0, 80.0)]
    if size == 'holder':
        kit += [('shrub_c@0.9', -hx - 2.0, -hy - 1.0, 150.0), ('flora_tree_forest_beech_young_c', hx + 6.0, -hy - 5.0, 0.0)]
    return kit


# --land-growth-ruin-walls (the relay 11-24, rm89vc1/vc2: "make the footings read as a ruin from the road"): the old kit's stones stood
# 0.3 m out of the ground (stone_pile_a's mesh tops at 0.52 m, at 0.75 scale and sunk LIE_SINK), under the meadow grass. Its walls are
# lines of the fallen-wall rubble heap at half size (ruinous_battania_castle_stone_heap_b: 2.12 m mesh, 1.0 m at 0.5, 3.4 m along the
# wall), two to a holder's long wall, one to a cottager's and one to the far gable; the chimney stub at 1.5 (1.1 m); the culture's field
# stones at the far gable's corners. The growth stands behind the back wall (the uphill side, away from the lane), none in the house.
RUIN_WALLS = [False]   # --land-growth-ruin-walls (main process: pieces() and ruin_grounds() run in the build, not in the painter)
WALL_HEAP = 'ruinous_battania_castle_stone_heap_b@0.5'


def _deserted_walls_kit(size, a, b, hx, hy, old):
    kit = [('ruinous_battania_castle_stone_heap_a@1.5', -hx, 0.0, 90.0)]                     # the chimney stub (kit[0]: the site's 'at')
    xs = (-hx / 2, hx / 2) if size == 'holder' else (0.0,)
    kit += [(WALL_HEAP, x, y, 0.0 if y > 0 else 180.0) for y in (-hy, hy) for x in xs]      # the long walls, along +x
    kit += [(WALL_HEAP, hx, 0.0, 90.0), (a, hx, -hy, 37.0), (b, hx, hy, 74.0)]             # the far gable, its corners
    if not old:
        kit.append(('ruinous_battania_castle_stone_heap_b@0.35', 0.0, 0.0, 10.0))          # a younger house's fallen gable in it
    kit += [('shrub_d', 0.5, -hy - 2.2, 20.0), ('shrub_b@0.85', hx + 2.5, -hy - 0.8, 80.0)]
    if size == 'holder':
        kit += [('shrub_c@0.9', -hx - 2.0, -hy - 1.0, 150.0), ('flora_tree_forest_beech_young_c', hx + 6.0, -hy - 5.0, 0.0)]
    return kit


for _sz in ('holder', 'cottager'):
    for _cu in STONES:
        for _old in (True, False):
            KITS[f'deserted_{_sz}_{_cu}_{"old" if _old else "young"}'] = _deserted_kit(_sz, _cu, _old)
            KITS[f'deserted_{_sz}_{_cu}_{"old" if _old else "young"}_walls'] = _deserted_kit(_sz, _cu, _old, walls=True)
# --land-growth-farm-yard (R-127 asset 7, off; tools/design/VALLEY_FARM_YARD.md): what a living farm keeps round the house. A
# farmstead in rm89vc11 is a house and two huts on bare grass ("barns, wells and carts wait for the meshdump"); kcd2_refs 11's
# has a rick, a woodpile, a cart in the yard. Native's own village pieces, in the kit's site frame like KITS, but each tried ON
# ITS OWN after its site is placed: a piece that finds no ground (YARD_FALL, wet, a road, another site) is left out and the farm
# stands as before, so no farm is lost to its yard. Behind the house (-y, uphill): the rick, the woodpile at the back wall with
# its chopping block, the dung heap by the shed; in front: the cart, at the gable end, 15 m and more from the door (the door is in
# the front wall's -x half). A cottager's: a small rick, a woodpile, a barrow. The ground: every piece's disc joins the farm's
# painted yard (paint(): no flora, trodden earth 0.6 over short grass 0.4), the yard pieces' reach + YARD_RING.
FARM_YARD = [False]
KIT_EDGE = [False]      # --land-growth-kit-edge (D136, faster-builds-2 11-30, off): a farmstead's own pieces keep YARD_EDGE inside the
                        # window too, as its yard pieces do (vc13: 6 houses and huts 2-20 m past the north edge, C7)
FARM_VARIETY = [False]   # --land-growth-farm-variety (R-138, off): each farm assembled by farm_variety.farm from its culture, standing and age
# --farm-open-houses (D155 / D156, relay 12-01, off): no farm takes the walled Vlandian shells (farm_variety.WALLED: the plain kit's
# house turns OPEN_HOUSE, farm variety's Vlandian houses are farm_variety.OPEN_VLANDIA), and each dwelling's garth path starts at its
# house's door (farm_variety.DOORS; a house with none: at its wall towards the way) and goes round the house to the way
OPEN_HOUSES = [False]
OPEN_HOUSE = 'european_village_house_b'
YARD_KITS = {
    'farmstead': [('bd_straw_a@1.5', 9.0, -14.5, 0.0), ('bd_wood_heap_a', -9.0, -9.0, 0.0), ('bd_log_and_axe', -5.5, -10.6, 40.0),
                  ('bd_manure_a', -13.2, -19.5, 0.0), ('bd_cart_c', 11.5, 10.5, 105.0), ('bd_wheelbarrow_a', 13.5, -11.5, 200.0)],
    'cottage': [('bd_straw_a', -8.2, -4.0, 0.0), ('bd_wood_heap_a', 0.0, -5.4, 0.0), ('bd_log_and_axe', 3.2, -5.6, 30.0),
                ('bd_wheelbarrow_a', 3.5, 4.6, 160.0)],
}
YARD_FALL = 0.35        # m of fall under a yard piece at most (a cart on more stands with a wheel in the air)
PB_FALL = 0.6           # m of fall under a rigid PB shed or hen run at most, whatever its reach (R-138 --land-growth-pb-pieces: its pen cannot
                        # bend to the ground; seated at the mean ground (LIE), its high side sinks and its low side floats about half this,
                        # under the inspector's 0.3 m S1 line; plan 3 at 0.3 m on the highest ground placed 5 of about 300)
YARD_GAP = 1.5          # m between a yard piece and another site's pieces
YARD_OWN_GAP = 0.5      # m between a yard piece and its own farm's house, huts and other yard pieces
YARD_RING = 3.0         # m round a yard piece painted as yard (the house's and huts' own ring is YARD)
YARD_TAG = '#yard'      # a yard piece's site id: '<site>#yard<k>' -- settle() drops it alone, or with its site
YARD_EDGE = 2.0         # m a yard piece keeps inside the window (the grid clips past it; C7 judges what stands out)
DESERTED = [False]      # --land-growth-deserted
DESERTED_BARE = [False]  # --land-growth-deserted-bare: the stones only, no shrubs and no tree (D056's split: rm89v5 crashed at the start;
                         # shrub_d's prefab has physics with no shape, and the growth brings new vegetation materials into the baked group)
GROWTH = ('shrub_', 'flora_tree_')
# A hamlet: HAMLET_TOFTS farmstead tofts either side of its seed along the contour, each placed on its own (one kit 75 m
# across found ground in 4 of 23 hamlets on the Sargot window: too steep 11, on a road 4)
HAMLET_TOFTS = ((-30.0, 0.0), (30.0, 6.0), (0.0, 34.0))
ROAD_GAP = 3.5          # m between a piece and a carriageway's edge (hero_spots_check's rule)
SITE_GAP = 15.0         # m between two sites' pieces
HERO_GAP = 70.0         # m from an R-121 hero spot's anchor (the run's hero_spots, land_growth.py --hero-spots)
YARD = 5.0              # m round a piece's reach painted as its yard (no trees, no crop)
SEARCH = [(0.0, 0.0)] + [(r * np.cos(a), r * np.sin(a)) for r in (8.0, 16.0, 24.0, 32.0, 40.0)
                         for a in np.arange(8) * (np.pi / 4)]
TURNS = (0.0, 15.0, -15.0, 30.0, -30.0)


def _piece_poly(prefab, x, y, yaw, grow=0.0):
    (x0, y0, x1, y1), _ = _foot(prefab)
    c, s = np.cos(yaw), np.sin(yaw)
    pts = [(x0 - grow, y0 - grow), (x1 + grow, y0 - grow), (x1 + grow, y1 + grow), (x0 - grow, y1 + grow)]
    return np.array([(x + c * u - s * v, y + s * u + c * v) for u, v in pts])


def _samples(poly, step=2.0):
    """Corners, points along the sides every `step` m, and the centre."""
    out = [poly.mean(0)]
    for a, b in zip(poly, np.roll(poly, -1, 0)):
        n = max(1, int(np.ceil(np.hypot(*(b - a)) / step)))
        out += [a + (b - a) * (k / n) for k in range(n)]
    return np.array(out)


def _carriageways(road_segments):
    """The ways as points every <= 4 m (window metres) and their half widths."""
    import roads
    rp, rh = [], []
    for sg in road_segments or ():
        p = np.asarray(sg['pts'], np.float64)
        half = float(sg.get('half') or roads.TIERS[sg['tier']]['half'])
        if len(p) > 1:
            d = np.hypot(*np.diff(p, axis=0).T)
            for a, b, L in zip(p[:-1], p[1:], d):
                n = max(1, int(np.ceil(L / 4.0)))
                rp += [a + (b - a) * (k / n) for k in range(n)]
                rh += [half] * n
            rp.append(p[-1])            # (its end too: a footpath's dead end was no way, a vine bay stood 0.2 m from it)
            rh.append(half)
    return (np.array(rp) if rp else np.zeros((0, 2))), np.array(rh)


def _keep_out(lu, sp, nq, towns, cx0, cy0):
    """in_keep_out(poly): the navmesh cut's own keep-out (nav_obstacles.keep_out_mask grown by one quad, as plan() tests an
    obstacle's quads) -- a piece there would stand without its cut."""
    import nav_obstacles as nob
    nres = int(np.ceil(max(lu.shape) * sp / nq)) + 2
    ko0 = nob.keep_out_mask(nres, nq, towns or [], cx0, cy0)
    ko = ko0.copy()
    ko[1:, :] |= ko0[:-1, :]; ko[:-1, :] |= ko0[1:, :]; ko[:, 1:] |= ko0[:, :-1]; ko[:, :-1] |= ko0[:, 1:]
    grow = nob.MARGIN + 0.5 * np.sqrt(2) * nob.LATTICE

    def in_keep_out(poly):
        lo, hi = poly.min(0) - grow, poly.max(0) + grow
        i0, i1 = int(lo[0] // nq), int(hi[0] // nq)
        j0, j1 = int(lo[1] // nq), int(hi[1] // nq)
        if i0 < 0 or j0 < 0 or i1 >= nres or j1 >= nres:
            return True
        return bool(ko[j0:j1 + 1, i0:i1 + 1].any())
    return in_keep_out


PROP_GAP = 0.5         # m between a piece and the countryside's own props (pieces props=: their discs)
PROP_CELL = 20.0


def _prop_index(props):
    """props [(x, y, r)] in cells of PROP_CELL m: near(poly) -> whether a disc reaches within PROP_GAP of the polygon."""
    import nav_obstacles as nob_p
    cells = {}
    for x, y, r in props or ():
        cells.setdefault((int(x // PROP_CELL), int(y // PROP_CELL)), []).append((float(x), float(y), float(r)))
    rmax = max((r for _x, _y, r in props), default=0.0) + PROP_GAP

    def near(poly):
        if not cells:
            return False
        lo, hi = poly.min(0) - rmax, poly.max(0) + rmax
        for i in range(int(lo[0] // PROP_CELL), int(hi[0] // PROP_CELL) + 1):
            for j in range(int(lo[1] // PROP_CELL), int(hi[1] // PROP_CELL) + 1):
                for x, y, r in cells.get((i, j), ()):
                    if float(nob_p._dist(np.array([[x, y]]), poly)[0]) < r + PROP_GAP:
                        return True
        return False
    return near


def pieces(lg, cx0, cy0, sp, ground, road_segments, towns, nq, water=None, sea=None, known=None, heroes=None, log=print, avoid=(),
           props=()):
    """The farm pieces of a land-growth run (window metres, as the scene): farmsteads at the run's farmstead features and
    HAMLET_TOFTS farmsteads round each living hamlet seed, each kit laid on the first spot within 40 m of its point (and the first of TURNS)
    where every piece is: a prefab the game has (known), on dry ground, its ground dropping less than its foundation under
    it, ROAD_GAP clear of every carriageway, off a settlement's own ground and out of the navmesh's keep-out round the
    settlements (so its cut is made: nav_obstacles.plan skips a keep-out obstacle whole), SITE_GAP from the others and
    HERO_GAP from the hero spots. Returns dict(placed=[(prefab, x, y, z, yaw rad, site)], obs=[nav_obstacles.Ob],
    yards=[(x map, y map, r)], sites=[...], counts)."""
    import collections
    import nav_obstacles as nob
    import roads
    counts = collections.Counter()
    lu = lg['lu']
    run = json.load(open(os.path.join(lg['dir'], 'land_growth.json')))
    heroes = [(float(h[2]) - cx0, float(h[3]) - cy0) for h in (run.get('hero_spots', ()) if heroes is None else heroes)]
    seed_cult = {s['id']: s.get('culture') for s in run.get('seeds', ())}
    seed_of = {s['id']: s for s in run.get('seeds', ())}
    now = run_year(lg['dir']) if FARM_VARIETY[0] else 0.0
    sites = [dict(id=f"{f['kind']}_{k}", kit=f['kind'], hamlet=None, x=f['x'], y=f['y'], facing=f.get('facing'), feature=k,
                  culture=seed_cult.get(f.get('of')), cause=f.get('cause_code'), age=now - float(f.get('founded') or 0.0), claim=float(f.get('claim_ha') or 0.0))
             for k, f in enumerate(run['features']) if f['kind'] in ('farmstead', 'cottage')]
    if FARM_VARIETY[0]:
        import farm_variety as fv
        for p_, f_ in fv.feet().items():
            FOOT.setdefault(p_, f_)
        houses_ok = set(KITS_HOUSE) | fv.all_houses()
    else:
        fv, houses_ok = None, set(KITS_HOUSE)
    if OPEN_HOUSES[0]:
        import farm_variety as fv_
        fv_.OPEN_HOUSES[0] = True
        FOOT.setdefault(OPEN_HOUSE, fv_.foot(OPEN_HOUSE))
        houses_ok |= {OPEN_HOUSE}
    houses_done = []          # (x, y, house prefab) of the farms placed: a farm avoids its neighbours' house
    if DESERTED[0]:
        # the run's deserted houses (fate deserted), each by its own cause, age and culture
        year = run_year(lg['dir'])
        cult = {s['id']: s.get('culture') for s in run.get('seeds', ())}
        for k, f in enumerate(run['features']):
            if f['kind'] != 'deserted':
                continue
            size = 'holder' if f.get('cause_code') == 'holder' else 'cottager'
            cu = cult.get(f.get('of')) if cult.get(f.get('of')) in STONES else 'vlandia'
            old = year - float(f.get('changed', year)) >= DESERTED_OLD
            sites.append(dict(id=f'deserted_{k}', kit=f'deserted_{size}_{cu}_{"old" if old else "young"}' + ('_walls' if RUIN_WALLS[0] else ''), hamlet=None, x=f['x'], y=f['y'],
                              facing=None, feature=k))
    for sd in run.get('seeds', ()):
        if sd.get('kind') == 'hamlet' and sd.get('alive'):
            e = 6.0
            gx = ground(sd['x'] + e, sd['y']) - ground(sd['x'] - e, sd['y'])
            gy = ground(sd['x'], sd['y'] + e) - ground(sd['x'], sd['y'] - e)
            down = float(np.arctan2(-gy, -gx)) if gx or gy else 0.0
            c, sn = np.cos(down - np.pi / 2), np.sin(down - np.pi / 2)
            for k, (dx, dy) in enumerate(HAMLET_TOFTS):
                par = seed_of.get(sd.get('parent')) or {}
                sites.append(dict(id=f"{sd['id']}_{'abc'[k]}", kit='farmstead', hamlet=sd['id'], x=sd['x'] + c * dx - sn * dy,
                                  y=sd['y'] + sn * dx + c * dy, facing=float(np.degrees(down)), culture=sd.get('culture') or par.get('culture'),
                                  cause='holder', age=now - float(sd.get('born') or 0.0), claim=None))
    rp, rh = _carriageways(road_segments)
    in_keep_out = _keep_out(lu, sp, nq, towns, cx0, cy0)
    taken =[((float(x), float(y)), float(r)) for x, y, r in avoid]          # (centre, reach) of the placed pieces, and of what stands already (the wilderness buildings)
    # the countryside's own props (its crop strips, groves, production pieces: countryside.xml's placements as discs): no piece on one
    # (R-132 asset kits 11-29: tile crops and an olive stood 0.6-2.7 m inside farm huts, S4)
    on_prop = _prop_index(props)
    placed, obs, yards, done = [], [], [], []
    for prefab in sorted({_base(k[0]) for kit in KITS.values() for k in kit}):
        if known is not None and prefab not in known:
            counts[f'piece left out (not in the game): {prefab}'] = 1

    def lay(site, ox, oy, yaw):
        out = []
        c, s = np.cos(yaw), np.sin(yaw)
        for prefab, dx, dy, dyaw in site.get('pieces') or KITS[site['kit']]:
            if OPEN_HOUSES[0] and _base(prefab) in ('european_village_house_a', 'european_village_house_f'):
                prefab = OPEN_HOUSE                     # (D155: the plain kit's walled shell; farm variety's never offers one)
            if known is not None and _base(prefab) not in known:
                continue
            if DESERTED_BARE[0] and _base(prefab).startswith(GROWTH):
                continue
            out.append((prefab, ox + c * dx - s * dy, oy + s * dx + c * dy, yaw + np.radians(dyaw)))
        return out

    def why_not(kit):
        if not kit or kit[0][0] not in houses_ok:
            return 'no house'
        for prefab, x, y, yaw in kit:
            poly = _piece_poly(prefab, x, y, yaw)
            P = _samples(poly)
            ctr, reach = poly.mean(0), float(np.hypot(*(poly - poly.mean(0)).T).max())
            if in_keep_out(poly):
                return 'settlement keep-out'
            if on_prop(poly):
                return "on the countryside's props"
            if KIT_EDGE[0] and (P.min() < YARD_EDGE or P[:, 0].max() > (lu.shape[1] - 1) * sp - YARD_EDGE
                                or P[:, 1].max() > (lu.shape[0] - 1) * sp - YARD_EDGE):
                return 'past the window edge'
            ci = np.clip(np.rint(P[:, 1] / sp).astype(int), 0, lu.shape[0] - 1)
            cj = np.clip(np.rint(P[:, 0] / sp).astype(int), 0, lu.shape[1] - 1)
            if np.isin(np.asarray(lu[ci, cj]), [LU.index('own_ground'), LU.index('water')]).any():
                return "own ground or water"
            z = np.array([ground(px, py) for px, py in P])
            if sea is not None and z.min() < sea + 1.0:
                return 'by the sea'
            if water is not None:
                w = np.array([water(px, py) for px, py in P])
                if np.any((w == w) & (z < w + 0.5)):
                    return 'wet'
            if (z.max() - z.min() > LIE_FALL) if _lies(prefab) else (z.max() - z.min() > -_foot(prefab)[1] - 0.3):
                return 'too steep'
            if len(rp):
                near = np.hypot(rp[:, 0] - ctr[0], rp[:, 1] - ctr[1]) < reach + 30.0
                if near.any():
                    d = np.hypot(P[:, None, 0] - rp[None, near, 0], P[:, None, 1] - rp[None, near, 1]) - rh[None, near]
                    if d.min() < ROAD_GAP:
                        return 'on a road'
            if any(np.hypot(ctr[0] - tx, ctr[1] - ty) < tr + reach + SITE_GAP for (tx, ty), tr in taken):
                return 'next to another site'
            if any(np.hypot(ctr[0] - hx, ctr[1] - hy) < HERO_GAP for hx, hy in heroes):
                return 'by a hero spot'
        return None
    def yard_why_not(prefab, x, y, yaw, own, own_polys):
        """Why one yard piece cannot stand (None: it can): the kit's tests for one piece, with the yard's own fall, and clear of the
        pieces placed so far -- its own site's by their footprints (YARD_OWN_GAP apart), the others' by their reach and YARD_GAP."""
        poly = _piece_poly(prefab, x, y, yaw)
        P = _samples(poly, step=1.0)
        ctr, reach = poly.mean(0), float(np.hypot(*(poly - poly.mean(0)).T).max())
        if in_keep_out(poly):
            return 'settlement keep-out'
        if on_prop(poly):
            return "on the countryside's props"
        if P.min() < YARD_EDGE or P[:, 0].max() > (lu.shape[1] - 1) * sp - YARD_EDGE or P[:, 1].max() > (lu.shape[0] - 1) * sp - YARD_EDGE:
            return 'past the window edge'      # (the land-use grid clips there: vc11 plan 11-29, 8 yard pieces 5-16 m out, C7)
        ci = np.clip(np.rint(P[:, 1] / sp).astype(int), 0, lu.shape[0] - 1)
        cj = np.clip(np.rint(P[:, 0] / sp).astype(int), 0, lu.shape[1] - 1)
        if np.isin(np.asarray(lu[ci, cj]), [LU.index('own_ground'), LU.index('water')]).any():
            return 'own ground or water'
        z = np.array([ground(px, py) for px, py in P])
        if sea is not None and z.min() < sea + 1.0:
            return 'by the sea'
        if water is not None:
            w = np.array([water(px, py) for px, py in P])
            if np.any((w == w) & (z < w + 0.5)):
                return 'wet'
        if z.max() - z.min() > (PB_FALL if _base(prefab).startswith('cwe_pb_') and reach > 2.0 else YARD_FALL * max(1.0, reach / 2.5)):
            return 'too steep'
        if len(rp):
            near = np.hypot(rp[:, 0] - ctr[0], rp[:, 1] - ctr[1]) < reach + 30.0
            if near.any() and (np.hypot(P[:, None, 0] - rp[None, near, 0], P[:, None, 1] - rp[None, near, 1]) - rh[None, near]).min() < ROAD_GAP:
                return 'on a road'
        if any(np.hypot(ctr[0] - tx, ctr[1] - ty) < tr + reach + YARD_GAP for (tx, ty), tr in taken[:own]):
            return 'next to another site'
        if any((nob._dist(poly, q) < YARD_OWN_GAP).any() or (nob._dist(q, poly) < YARD_OWN_GAP).any() for q in own_polys):
            return 'on a piece of its own farm'
        if any(np.hypot(ctr[0] - hx, ctr[1] - hy) < HERO_GAP for hx, hy in heroes):
            return 'by a hero spot'
        return None
    for site in sites:
        if site['facing'] is not None:
            down = np.radians(float(site['facing']))
        else:
            e = 6.0
            gx = ground(site['x'] + e, site['y']) - ground(site['x'] - e, site['y'])
            gy = ground(site['x'], site['y'] + e) - ground(site['x'], site['y'] - e)
            down = float(np.arctan2(-gy, -gx)) if gx or gy else 0.0
        if fv is not None and site['kit'] in ('farmstead', 'cottage'):
            used = collections.Counter(h for hx, hy, h in houses_done if np.hypot(hx - site['x'], hy - site['y']) < fv.NEAR)
            site['pieces'], site['yard'] = fv.farm(site['id'], site['kit'], site.get('culture'), site.get('cause'), site.get('age') or 0.0, site.get('claim'), used)
        last = None
        for dx, dy in SEARCH:
            for turn in TURNS:
                rot = down - np.pi / 2 + np.radians(turn)
                kit = lay(site, site['x'] + dx, site['y'] + dy, rot)
                last = why_not(kit)
                if last is None:
                    break
            if last is None:
                break
        if last is not None:
            counts[f'{"hamlet toft" if site["hamlet"] else site["kit"]} skipped: {last}'] += 1
            continue
        counts[f'{"hamlet toft" if site["hamlet"] else site["kit"]} placed'] += 1
        done.append(dict(site, at=(float(kit[0][1]), float(kit[0][2])), rot=float(rot),     # rot: the kit's +x heading (ruin_grounds)
                         house=kit[0][0], house_yaw=float(kit[0][3])))                     # (garths: the door's path, D156)
        if fv is not None and site.get('pieces'):
            houses_done.append((site['x'], site['y'], _base(kit[0][0])))
            counts[f'farm variety: {site.get("culture") or "?"} {_base(kit[0][0])}'] += 1
        for prefab, x, y, yaw in kit:
            poly = _piece_poly(prefab, x, y, yaw)
            ctr, reach = poly.mean(0), float(np.hypot(*(poly - poly.mean(0)).T).max())
            taken.append(((float(ctr[0]), float(ctr[1])), reach))
            # the origin at the highest ground under it: the foundation (z0) takes the fall, no wall foot buried (rubble: its mean, _seat)
            z, _ = _seat(prefab, [ground(px, py) for px, py in _samples(poly)])
            placed.append((prefab, float(x), float(y), float(z), float(yaw), site['id']))
            obs.append(nob.Ob('land_growth', _base(prefab), poly))
            yards.append((float(ctr[0]) + cx0, float(ctr[1]) + cy0, reach + YARD))
        if FARM_YARD[0] and site['kit'] in YARD_KITS:
            # the yard: each piece on its own, in the placed kit's frame (kit[0] is the house, at the frame's origin)
            ox_, oy_ = float(kit[0][1]), float(kit[0][2])
            c_, s_ = np.cos(rot), np.sin(rot)
            own = len(taken) - len(kit)
            own_polys = [_piece_poly(pf_, x_, y_, yaw_) for pf_, x_, y_, yaw_ in kit]
            for k_, (prefab, dx, dy, dyaw) in enumerate(site.get('yard') or YARD_KITS[site['kit']]):
                if known is not None and _base(prefab) not in known:
                    counts[f'yard piece left out (not in the game): {_base(prefab)}'] = 1
                    continue
                x, y, yaw = ox_ + c_ * dx - s_ * dy, oy_ + s_ * dx + c_ * dy, rot + np.radians(dyaw)
                why = yard_why_not(prefab, x, y, yaw, own, own_polys)
                if why is not None:
                    counts[f'yard piece left out: {why}'] += 1
                    continue
                poly = _piece_poly(prefab, x, y, yaw)
                own_polys.append(poly)
                ctr, reach = poly.mean(0), float(np.hypot(*(poly - poly.mean(0)).T).max())
                taken.append(((float(ctr[0]), float(ctr[1])), reach))
                z, _ = _seat(prefab, [ground(px, py) for px, py in _samples(poly)])
                placed.append((prefab, float(x), float(y), float(z), float(yaw), f"{site['id']}{YARD_TAG}{k_}"))
                obs.append(nob.Ob('land_growth', _base(prefab), poly))
                yards.append((float(ctr[0]) + cx0, float(ctr[1]) + cy0, reach + YARD_RING))
                counts['yard pieces placed'] += 1
    log(f'land growth pieces: {len(placed)} pieces at {len(done)} of {len(sites)} sites; ' +
        ', '.join(f'{k} {v}' for k, v in sorted(counts.items())))
    return dict(placed=placed, obs=obs, yards=yards, sites=done, counts=dict(counts))


RUIN_REACH = 7.0           # m past a deserted house's half diagonal its ground has gone back (--land-growth-ruin-growth)
RUIN_PATCH = 3.0           # m: the undergrowth's patches
RUIN_UNDER = 0.55          # of the patches undergrowth (forest_floor), the rest tall grass
RUIN_TREE = 3.5            # m: the lone tree's disc (trees_broadleaf at 1.0: one or two trees)
RUIN_FLOOR = 1.0           # m past the house's half diagonal its floor stays short grass (the footings show)


def ruin_grounds(sites, cx0, cy0, tree=None, walls=None):
    """--land-growth-ruin-growth: [(x, y, r, tree (x, y) or None, front (fx, fy) or None)] map metres, one a deserted site pieces()
    placed (and settle() kept): round the house's footprint (its kit's size) RUIN_REACH m, a holder's lone tree at 0.6 r on the far side
    from the chimney stub -- painted only when the kit's own young beech is left out (tree None: DESERTED_BARE[0]; relay 11-24, D056
    fixed: the shrubs and the beech stand again, the paint is the weeds under them).
    walls (None: RUIN_WALLS[0], --land-growth-ruin-walls): the disc on the house's own centre (without it, on the chimney stub, kit[0]:
    a holder's far gable stood 9 m off, in the weeds; rm89vc2), and front, the kit's +y (down the slope, mostly the lane): paint() keeps
    the undergrowth behind the house, tall grass only on the lane's side."""
    tree = DESERTED_BARE[0] if tree is None else bool(tree)
    walls = RUIN_WALLS[0] if walls is None else bool(walls)
    out = []
    for s in sites or ():
        if not str(s.get('kit', '')).startswith('deserted_'):
            continue
        hx, hy = (4.5, 3.0) if '_holder_' in s['kit'] else (3.5, 2.5)
        r = float(np.hypot(hx, hy)) + RUIN_REACH
        x, y = float(s['at'][0]) + cx0, float(s['at'][1]) + cy0
        front = None
        if walls and s.get('rot') is not None:
            c_, s_ = np.cos(float(s['rot'])), np.sin(float(s['rot']))
            x, y, front = x + c_ * hx, y + s_ * hx, (float(-s_), float(c_))
        a = 2 * np.pi * float(lgf.hsh(int(np.floor(x)), int(np.floor(y)), 71))
        out.append((x, y, r, (x + 0.6 * r * np.cos(a), y + 0.6 * r * np.sin(a)) if tree and '_holder_' in s['kit'] else None, front))
    return out


VINE_SEEN = 200.0          # m: vine ground farther than this from every way gets no plot (its rows stay painted)
VINE_BAY_REACH = 1.7       # m from a bay's middle to its farthest corner or its end post (FOOT: 3.2 x 0.9 m, the post at 3.0)
VINE_RING_CLEAR = 2.0     # m between a ring plot's bays and its gang's nearest spots (0.6 r): the cut's MARGIN + a lattice cell's half diagonal, and some
VINE_OVER = 20             # plots over what is left of the budget tried before vine_plots stops


def vine_plots(p, lg, cx0, cy0, sp, ground, road_segments, towns, nq, garths=None, water=None, sea=None, known=None, heroes=None,
               avoid=(), budget=None, log=print, rings=None):
    """--land-growth-vine-plots: native vineyard bays stood on the painted vine rows of the run's vine ground nearest the ways, within
    `budget` prefab instances (VINE_PLOTS[0]; D056). The vine pieces are taken by their distance to the nearest way, nearest first; a
    plot is a piece's ground within VINE_PLOT_R of its anchor (the piece's cell nearest the way), VINE_PLOT_GAP from the other
    plots' anchors: on each painted row (masks' vine rows: grove_rows at VINE_ROW / VINE_BAND on the anchor's furlong angle) the bays
    every VINE_BAY m whose whole footprint is the anchor furlong's vine ground, off the settlement keep-out, ROAD_GAP clear of every
    carriageway, VINE_HOUSE_GAP past a house or a wild-built place, out of the garths, gardens and paths (garths(): map metres),
    HERO_GAP from the hero spots, dry, its ground falling less than LIE_FALL; runs of two bays and more, an end post after each run.
    In place on pieces()'s dict p: placed (site ids vine_<plot>_<n>, so settle() drops a bay alone), obs (each bay cut from the
    navmesh), yards (r 0: no yard paint), counts, vine_plots = [dict(x, y, bays, pieces, way, ring)] (map metres). Returns vine_plots.
    rings (--land-growth-vine-work): [(x, y, r)] scene metres, the vine gangs' rings (land_growth_work.rows without the navmesh):
    a plot inside each first, nearest a way first, then the plots by the ways with what is left; ring = (x, y, r) scene metres or None."""
    import collections
    import nav_obstacles as nob
    budget = VINE_PLOTS[0] if budget is None else int(budget)
    counts = collections.Counter()
    plots = []
    p.setdefault('vine_plots', plots)
    cr = _crop(dict(dir=lg['dir']))
    if budget <= 0 or cr is None:
        return plots
    bays = [b for b in VINE_BAYS if known is None or b in known]
    end = VINE_END if known is None or VINE_END in known else None
    for b in VINE_BAYS + (VINE_END,):
        if known is not None and b not in known:
            counts[f'vine piece left out (not in the game): {b}'] = 1
    lu = np.asarray(lg['lu'])
    tab = _tables(dict(dir=lg['dir']))[1]
    vin = (np.asarray(cr) == VINE_CODE) & np.isin(lu, [LU.index('garden'), LU.index('arable')])
    I, J = np.nonzero(vin)
    rp, rh = _carriageways(road_segments)
    if not bays or not len(I) or not len(rp):
        log(f'land growth vine plots: none (bays in the game {len(bays)}, vine cells {len(I)}, way points {len(rp)})')
        return plots
    P = np.c_[J * sp, I * sp].astype(np.float64)
    d = np.full(len(P), np.inf)
    nr = np.zeros(len(P), int)
    rpf, rhf = rp.astype(np.float32), rh.astype(np.float32)
    for k in range(0, len(P), 128):
        q = P[k:k + 128].astype(np.float32)
        e = np.hypot(q[:, None, 0] - rpf[None, :, 0], q[:, None, 1] - rpf[None, :, 1]) - rhf[None, :]
        nr[k:k + 128] = e.argmin(1)
        d[k:k + 128] = e[np.arange(len(q)), nr[k:k + 128]]
    in_keep_out = _keep_out(lu, sp, nq, towns, cx0, cy0)
    taken = [(float(x), float(y), float(r)) for x, y, r in avoid]
    for pf, x, y, z, yaw, site in p['placed']:
        poly = _piece_poly(pf, x, y, yaw)
        c = poly.mean(0)
        taken.append((float(c[0]), float(c[1]), float(np.hypot(*(poly - c).T).max())))
    T = np.array(taken) if taken else np.zeros((0, 3))
    if heroes is None:
        run = json.load(open(os.path.join(lg['dir'], 'land_growth.json')))
        heroes = [(float(h[2]) - cx0, float(h[3]) - cy0) for h in run.get('hero_spots', ())]
    hz = np.array(heroes, np.float64).reshape(-1, 2) if len(heroes) else np.zeros((0, 2))
    g_discs = [tuple(g[:3]) for g in (garths or {}).get('garths', ())] + [tuple(g[:3]) for g in (garths or {}).get('gardens', ())]
    g_paths = list((garths or {}).get('paths', ()))

    def bay_ok(pf, x, y, yaw, idx0, gd, gp):
        poly = _piece_poly(pf, x, y, yaw)
        S = _samples(poly, 1.0)
        ci = np.clip(np.rint(S[:, 1] / sp).astype(int), 0, lu.shape[0] - 1)
        cj = np.clip(np.rint(S[:, 0] / sp).astype(int), 0, lu.shape[1] - 1)
        if not vin[ci, cj].all():
            return 'off the vine ground'
        fi, fj = lgf.furlong_of(S[:, 0], S[:, 1])
        if (lgf.lookup(tab, fi, fj) != idx0).any():
            return 'another furlong'
        if in_keep_out(poly):
            return 'settlement keep-out'
        ctr = poly.mean(0)
        reach = float(np.hypot(*(poly - ctr).T).max())
        if len(T) and (np.hypot(T[:, 0] - ctr[0], T[:, 1] - ctr[1]) < T[:, 2] + reach + VINE_HOUSE_GAP).any():
            return 'by a house'
        if len(hz) and (np.hypot(hz[:, 0] - ctr[0], hz[:, 1] - ctr[1]) < HERO_GAP).any():
            return 'by a hero spot'
        near = np.hypot(rp[:, 0] - ctr[0], rp[:, 1] - ctr[1]) < reach + 30.0
        if near.any():
            dd = np.hypot(S[:, None, 0] - rp[None, near, 0], S[:, None, 1] - rp[None, near, 1]) - rh[None, near]
            if dd.min() < ROAD_GAP:
                return 'on a road'
        if (gd and lgf.discs(S[:, 0] + cx0, S[:, 1] + cy0, gd).any()) or (gp and paths_mask(S[:, 0] + cx0, S[:, 1] + cy0, gp).any()):
            return 'in a garth'
        z = np.array([ground(px, py) for px, py in S])
        if sea is not None and z.min() < sea + 1.0:
            return 'by the sea'
        if water is not None:
            w = np.array([water(px, py) for px, py in S])
            if np.any((w == w) & (z < w + 0.5)):
                return 'wet'
        if z.max() - z.min() > LIE_FALL:
            return 'too steep'
        return None
    def lay_plot(a, idx0, R):
        """The bays on the painted rows of furlong idx0 whose middle is within R of a (scene metres): (plot, bays, reasons)."""
        ang = float(tab['ang'][idx0])
        n_, r_ = np.array([np.cos(ang), np.sin(ang)]), np.array([-np.sin(ang), np.cos(ang)])
        yaw = float(np.arctan2(r_[1], r_[0]))
        # the garths and paths near the plot (map metres)
        ax, ay = a[0] + cx0, a[1] + cy0
        gd = [g for g in g_discs if np.hypot(g[0] - ax, g[1] - ay) < g[2] + R + 10.0]
        gp = [q for q in g_paths if min(np.hypot(q[0] - ax, q[1] - ay), np.hypot(q[2] - ax, q[3] - ay),
                                         np.hypot((q[0] + q[2]) / 2 - ax, (q[1] + q[3]) / 2 - ay)) < R + 140.0]
        sn, sr = float(a @ n_) / VINE_ROW, float(a @ r_) / VINE_BAY
        kr, mr = int(np.ceil(R / VINE_ROW)) + 1, int(np.ceil(R / VINE_BAY)) + 1
        plot, why = [], collections.Counter()
        for k in range(int(np.floor(sn)) - kr, int(np.floor(sn)) + kr + 1):
            dn = (k + VINE_BAND / 2) * VINE_ROW
            run_ = []
            for m in range(int(np.floor(sr)) - mr, int(np.floor(sr)) + mr + 2):
                og = n_ * dn + r_ * (m * VINE_BAY)
                w_ = None
                if np.hypot(*(og + r_ * (VINE_BAY / 2) - a)) > R:
                    w_ = ''                                   # (outside the plot: no reason counted)
                else:
                    pf = bays[int(float(lgf.hsh(k, m, 41)) * len(bays)) % len(bays)]
                    w_ = bay_ok(pf, og[0], og[1], yaw, idx0, gd, gp)
                if w_ is None:
                    run_.append((pf, float(og[0]), float(og[1]), yaw))
                    continue
                if w_:
                    why[w_] += 1
                if len(run_) >= 2:
                    plot += run_ + ([(end, run_[-1][1] + r_[0] * VINE_BAY, run_[-1][2] + r_[1] * VINE_BAY, yaw)] if end else [])
                run_ = []
            if len(run_) >= 2:
                plot += run_ + ([(end, run_[-1][1] + r_[0] * VINE_BAY, run_[-1][2] + r_[1] * VINE_BAY, yaw)] if end else [])
        return plot, sum(1 for q in plot if q[0] != end), why

    def place(plot, a, nb, way, ring=None):
        for q, (pf, x, y, yw) in enumerate(plot):
            poly = _piece_poly(pf, x, y, yw)
            z, _ = _seat(pf, [ground(px, py) for px, py in _samples(poly)])
            ctr = poly.mean(0)
            p['placed'].append((pf, x, y, float(z), yw, f'vine_{len(plots)}_{q}'))
            p['obs'].append(nob.Ob('land_growth', pf, poly))
            p['yards'].append((float(ctr[0]) + cx0, float(ctr[1]) + cy0, 0.0))
        plots.append(dict(x=float(a[0]) + cx0, y=float(a[1]) + cy0, bays=nb, pieces=len(plot), way=float(way), ring=ring))

    used, anchors, tried = 0, np.zeros((0, 2)), np.zeros((0, 2))
    if rings:
        # --land-growth-vine-work: first a plot inside each vine gang's ring (land_growth_work.rows: the furlong's vine heartland),
        # the rings nearest a way first: the bays within 0.6 r - VINE_RING_CLEAR of its middle (the navmesh cut grows MARGIN and a
        # lattice cell round them; WorkSites.Layout's spots stand at 0.6-1.0 r facing the middle), the gang round its vines
        rw = []
        for x_, y_, r_ in rings:
            c_ = np.array([x_, y_], np.float64)
            rw.append((float((np.hypot(rp[:, 0] - c_[0], rp[:, 1] - c_[1]) - rh).min()), c_, float(r_)))
        rw.sort(key=lambda t: t[0])
        for way, a, rr in rw:
            R = 0.6 * rr - VINE_RING_CLEAR - VINE_BAY_REACH        # (R bounds a bay's middle; its corners and end post reach further)
            if R < VINE_BAY:
                counts['vine ring plot skipped: ring too small'] += 1
                continue
            if used + VINE_PLOT_MIN > budget:
                counts['vine ring plot skipped: over the budget'] += 1
                continue
            fi, fj = lgf.furlong_of(a[0:1], a[1:2])
            idx0 = int(lgf.lookup(tab, fi, fj)[0])
            if idx0 < 0:
                counts['vine ring plot skipped: no furlong'] += 1
                continue
            plot, nb, why = lay_plot(a, idx0, R)
            if nb < VINE_PLOT_MIN:
                counts['vine ring plot skipped: too small' + (f' ({why.most_common(1)[0][0]} most)' if why else '')] += 1
                continue
            if used + len(plot) > budget:
                counts['vine ring plot skipped: over the budget'] += 1
                continue
            anchors = np.vstack([anchors, a])
            used += len(plot)
            place(plot, a, nb, way, ring=(float(a[0]), float(a[1]), rr))
            counts['vine ring plot placed'] += 1
    for o in np.argsort(d, kind='stable'):
        if d[o] > VINE_SEEN or used + VINE_PLOT_MIN > budget:
            break
        a = P[o]
        # the plot beside the way, not across it: its centre VINE_PLOT_R + ROAD_GAP past the way's edge, away from it
        u = a - rp[nr[o]]
        L = float(np.hypot(*u))
        if L > 1e-6:
            a = rp[nr[o]] + u / L * (rh[nr[o]] + ROAD_GAP + VINE_PLOT_R)
        if len(anchors) and np.hypot(*(anchors - a).T).min() < VINE_PLOT_GAP:
            continue
        if len(tried) and np.hypot(*(tried - a).T).min() < VINE_PLOT_R:
            continue
        tried = np.vstack([tried, a])
        fi, fj = lgf.furlong_of(P[o][0:1], P[o][1:2])          # (the vine cell's own furlong)
        idx0 = int(lgf.lookup(tab, fi, fj)[0])
        if idx0 < 0:
            counts['vine plot skipped: no furlong'] += 1
            continue
        plot, nb, why = lay_plot(a, idx0, VINE_PLOT_R)
        if nb < VINE_PLOT_MIN:
            counts['vine plot skipped: too small' + (f' ({why.most_common(1)[0][0]} most)' if why else '')] += 1
            continue
        if used + len(plot) > budget:
            # a smaller plot farther on may fit what is left: VINE_OVER tries more, then stop (each try lays a plot)
            counts['vine plot skipped: over the budget'] += 1
            if counts['vine plot skipped: over the budget'] > VINE_OVER:
                break
            continue
        anchors = np.vstack([anchors, a])
        used += len(plot)
        place(plot, a, nb, d[o])
        counts['vine plot placed'] += 1
    p['counts'] = dict(p.get('counts', {}), **counts)
    log(f'land growth vine plots: {len(plots)} plots, {used} prefab instances of {budget} '
        f'({sum(q["bays"] for q in plots)} bays, {used - sum(q["bays"] for q in plots)} end posts); '
        + ', '.join(f'{k} {v}' for k, v in sorted(counts.items())) + '; at (map m): '
        + ' '.join(f'{q["x"]:.0f},{q["y"]:.0f}' for q in plots))
    return plots


KITS_HOUSE = tuple({k[0][0] for k in KITS.values()})


def both_grounds(pf, site):
    """A piece settle(coarse=) judges on the coarse terrain as well: a yard piece or a vine bay (no foundation takes a fall)."""
    return YARD_TAG in site or _base(pf) in VINE_BAYS or _base(pf) == VINE_END


def off_ground(z, zs, zc, height=1.0):
    """Why a piece seated at z, height m tall, cannot stand on the fine samples zs and the coarse ones zc (None: it can):
    SEAT_FLOAT / SEAT_FLOAT_SHARE floating, SEAT_BURY_SHARE of its height in the ground on the mean."""
    for name, g in (('fine', zs), ('coarse', zc)):
        g = np.asarray(g, np.float64)
        if ((z - g) > SEAT_FLOAT).mean() > SEAT_FLOAT_SHARE:
            return f'floats over the {name} ground'
        if np.clip(g - z, 0.0, None).mean() > SEAT_BURY_SHARE * height:
            return f'in the {name} ground'
    return None


def grounds_part(zs, zc, agree=None):
    """--yard-ground-agree: True when the fine samples zs and the coarse ones zc part by more than agree (YARD_AGREE; 0 = never)
    on the 75th percentile."""
    agree = YARD_AGREE[0] if agree is None else agree
    if not agree:
        return False
    d = np.abs(np.asarray(zs, np.float64) - np.asarray(zc, np.float64))
    d = d[d == d]
    return bool(len(d)) and float(np.percentile(d, 75)) > agree


def settle(p, ground, log=print, coarse=None):
    """The plan on the final ground (fine heights, tile relief): a site whose any piece has a fall under it deeper than its
    foundation is left out whole -- its pieces, cuts and yards -- so no house stands on stilts of air (rm89c3: 4 of 186 on
    the plan's coarse ground passed with 0.3 m to spare and failed on the fine). Call before the navmesh cut. In place;
    returns the sites dropped. coarse(x, y): the terrain's coarse heights; a yard piece or a vine bay (both_grounds) seated on
    the fine ground that floats over or stands in either ground (off_ground) goes too."""
    bad = set()
    off = 0
    for pf, x, y, z, yaw, site in p['placed']:
        S = _samples(_piece_poly(pf, x, y, yaw))
        zs = [ground(px, py) for px, py in S]
        z_, steep = _seat(pf, zs)
        if steep:
            bad.add(site)
        elif coarse is not None and both_grounds(pf, site) and (
                off_ground(z_, zs, [coarse(px, py) for px, py in S], SEAT_HEIGHT.get(_base(pf), 1.0) * _scale(pf))
                or (YARD_TAG in site and grounds_part(zs, [coarse(px, py) for px, py in S]))):
            bad.add(site)
            off += 1
    if off:
        p.setdefault('counts', {})['yard piece or vine bay left out: off the fine or the coarse ground'] = off
    if not bad:
        return []
    # (a yard piece is its own 'site': it goes alone when its ground fails, and with its farm when the farm goes)
    bad |= {row[5] for row in p['placed'] if YARD_TAG in row[5] and row[5].split(YARD_TAG)[0] in bad}
    yard_bad = sorted(b for b in bad if YARD_TAG in b)
    keep = [k for k, row in enumerate(p['placed']) if row[5] not in bad]
    p['placed'] = [p['placed'][k] for k in keep]
    p['obs'] = [p['obs'][k] for k in keep]
    p['yards'] = [p['yards'][k] for k in keep]
    p['sites'] = [s for s in p['sites'] if s['id'] not in bad]
    sites_bad = sorted(b for b in bad if YARD_TAG not in b)
    p['counts'] = dict(p['counts'], **{'site dropped: too steep on the final ground': len(sites_bad)})
    if yard_bad:
        p['counts']['yard piece dropped on the final ground (too steep, or its farm went)'] = len(yard_bad)
    log(f'land growth pieces: {len(sites_bad)} sites too steep on the final ground left out ({", ".join(sites_bad)}); '
        + (f'{len(yard_bad)} yard pieces left out with them or for their own ground; ' if yard_bad else '')
        + (f'{off} yard pieces and vine bays off the fine or the coarse ground (off_ground); ' if off else '')
        + f'{len(p["placed"])} pieces at {len(p["sites"])} sites')
    return sorted(bad)


def verges_of(lg, hero_tsv=''):
    """The hero-spot anchors (map metres) the painter keeps a verge round: the run's own (land_growth.py --hero-spots), else
    the build's --hero-spots table."""
    if lg.get('heroes'):
        return [(float(h[2]), float(h[3]), h[4] if len(h) > 4 else None) for h in lg['heroes']]
    if hero_tsv:
        import land_growth
        return [(h[2], h[3], h[4]) for h in land_growth.read_hero_spots(hero_tsv)]
    return []


def yards_of(lg, hero_tsv=''):
    """The hero yards (map metres, [(x, y, r)]) the painter clears: the run's own (land_growth.py --hero-yards), else
    hero_spots.yards() of the build's --hero-spots table (claude/r-121-hero-spots)."""
    if lg.get('hero_yards'):
        return [(float(y[1]), float(y[2]), float(y[3])) for y in lg['hero_yards']]
    if hero_tsv:
        try:
            import hero_spots
        except ImportError:
            return []
        if hasattr(hero_spots, 'yards'):
            return [(x, y, r) for _, x, y, r in hero_spots.yards(hero_spots.read_spots(hero_tsv))]
    return []


TAB, NL = chr(9), chr(10)


def flora_footprints(M, scene, base, lg_pieces, hero_yards, cx0, cy0, log=print, wild=()):
    """The tile flora's footprint table (flora_cells.FootprintClear: name, x, y, half_length, half_width, yaw_deg, map metres) with
    the farm pieces and the hero yards added to --flora-footprints' own rows: no tile tree through a farmhouse or in a hero scene's
    yard (the painter clears only the painted trees). Returns the written path, or `base` when there is nothing to add."""
    rows = []
    for pf, x, y, z, yaw, site in (lg_pieces or {}).get('placed', ()):
        poly = _piece_poly(pf, x, y, yaw)
        (x0, y0, x1, y1), _ = _foot(pf)
        c = poly.mean(0)
        rows.append(TAB.join([f'lg_{site}', f'{c[0] + cx0:.2f}', f'{c[1] + cy0:.2f}', f'{(x1 - x0) / 2:.2f}', f'{(y1 - y0) / 2:.2f}',
                              f'{np.degrees(yaw):.1f}']))
    for name, poly, _ in wild:                  # the wilderness buildings (wild_build.plan's polys, scene metres)
        poly = np.asarray(poly, np.float64)
        c, u, v = poly.mean(0), poly[1] - poly[0], poly[3] - poly[0]
        rows.append(TAB.join([f'{name}', f'{c[0] + cx0:.2f}', f'{c[1] + cy0:.2f}', f'{np.hypot(*u) / 2:.2f}', f'{np.hypot(*v) / 2:.2f}',
                              f'{np.degrees(np.arctan2(u[1], u[0])):.1f}']))
    for x, y, r in hero_yards or ():
        rows.append(TAB.join(['hero_yard', f'{x:.2f}', f'{y:.2f}', f'{r:.2f}', f'{r:.2f}', '0.0']))
    if not rows:
        return base
    path = os.path.join(M, f'lg_flora_footprints_{scene}.tsv')
    with open(path, 'w', encoding='utf-8', newline=NL) as fh:
        if base:
            fh.write(open(base, encoding='utf-8').read().rstrip(NL) + NL)
        fh.write(NL.join(rows) + NL)
    log(f"land growth: {len(rows)} footprints (farm pieces, hero yards, wilderness buildings) added to the tile flora's clear list -> {path}")
    return path


def tile_tree_points(tiles, pilots, scene_obj_dirs, M, modules, ground, towns, tile_spacing, origin, min_ground=None, water_at=None,
                     layer_pilots=None, log=print):
    """--land-growth-woods: where the tile trees will stand, for the painter before flora cells places them -- the same
    tile_flora.plan calls (the battle scenes' flora.bin, its tree kinds; with layer_pilots, also the scenes' tree layers as
    --tile-trees plans them). [(x, y)] float32 in the scene frame. ground only seats instances (and drops those under
    min_ground); a tree flora cells later clears from a road or a footprint still counts here (it costs a few m2 of crop)."""
    import ground_stats as gs
    import tile_flora
    fk = gs.flora_kinds(modules)
    tree = {k for k, v in fk.items() if v.get('tree')}
    inst = tile_flora.plan(tiles, pilots, scene_obj_dirs, M, ground, towns, tile_spacing, origin, min_ground=min_ground,
                           water_at=water_at, quiet=True)
    pts = [(f[12], f[13]) for name, _, f in inst if name in tree]
    n_bin = len(pts)
    if layer_pilots is not None:
        lay = tile_flora.plan(tiles, layer_pilots, scene_obj_dirs, M, ground, towns, tile_spacing, origin, min_ground=min_ground,
                              water_at=water_at, layer_trees=True, quiet=True)
        pts += [(f[12], f[13]) for _, _, f in lay]
    log(f'land growth woods: {len(pts)} tile trees for the fields to stop at ({n_bin} from the scenes\' flora.bin, '
        f'{len(pts) - n_bin} from their tree layers)')
    return np.array(pts, np.float32).reshape(-1, 2)


def site_reasons(sites, lg, cx0, cy0):
    """{wilderness site id: the run's reason for that kind of place there} -- the sites come from an earlier rule set (wilderness.py's density
    settings); with the user's rule on R-122 (2026-11-22) one stays only where the land run itself has such a place or the cause of it."""
    feats, dead = {}, []
    for f in lg['feats']:
        feats.setdefault(f['kind'], []).append((float(f['x']), float(f['y'])))
    seeds = json.load(open(os.path.join(lg['dir'], 'land_growth.json'))).get('seeds', ())
    dead = [(float(s['x']), float(s['y'])) for s in seeds if not s.get('alive', True)]
    sp, lu = float(lg['sp']), lg['lu']

    def near(ps, x, y, r):
        return any((a - x) ** 2 + (b - y) ** 2 < r * r for a, b in ps)

    def share(x, y, kinds, r=300.0):
        i0, i1, j0, j1 = (max(0, int(v / sp)) for v in (y - r, y + r, x - r, x + r))
        s = np.asarray(lu[i0:i1, j0:j1])
        return float(np.isin(s, [LU.index(k) for k in kinds]).mean()) if s.size else 0.0
    out = {}
    for s in sites:
        x, y, k, t, r = s['x'] - cx0, s['y'] - cy0, s['kind'], s['template'], None
        if k == 'inn' and near(feats.get('inn', ()), x, y, 800.0):
            r = 'the run has an inn within 800 m'
        elif k == 'mill' and 'water' in t and near(feats.get('mill', ()), x, y, 800.0):
            r = 'the run has a watermill within 800 m'      # (the run's mills stand on streams: no reason for a windmill)
        elif k == 'landmark' and (near(feats.get('shrine', ()), x, y, 300.0) or near(feats.get('boundary_stone', ()), x, y, 300.0)):
            r = 'the run has a shrine or a boundary stone within 300 m'
        elif k == 'ruin' and near(dead, x, y, 600.0):
            r = 'a hamlet was deserted within 600 m'
        elif k == 'shieling' and share(x, y, ('pasture', 'rough')) > 0.3:
            r = 'grazing land round it'
        elif k == 'working_site' and t in ('logging', 'charcoal') and share(x, y, ('managed_wood', 'wood')) > 0.3:
            r = 'worked wood round it'
        if r:
            out[s['id']] = r
    return out


def plan_islands(cfg, H, sea, segments, min_ha, log=print):
    """--land-growth-islands: the crop the painter would paint over the whole window (its own masks on land_growth_work's 4 m grid;
    the pieces can't be found node by node), its islands -> dict(islands, islands_step) for the painter's cfg. segments: the
    builder's road_segments, of which the tracks, footpaths and fords are no roads."""
    import land_growth_work as lgw
    field = lgw.crop_grid({k: v for k, v in cfg.items() if k not in ('islands', 'islands_step')}, H, sea)
    roads_ = [s for s in segments or () if not {'footpath', 'track', 'ford'} & set(s.get('flags') or ())]
    drop, c = lgf.islands(field, lgw.STEP, lgw._road_mask(field.shape, roads_), min_ha)
    log(f"land growth: --land-growth-islands {min_ha:g} ha -- {c['dropped']} of {c['pieces']} crop pieces dropped ({c['dropped_ha']:.1f} of "
        f"{c['crop_ha']:.1f} ha; {c['small']} under the size, the others of those within {lgf.ISLAND_TOUCH:g} m of a field or a road; {len(roads_)} of {len(segments or ())} segments are roads)")
    return dict(islands=drop, islands_step=lgw.STEP)


def islands_digest(p):
    return hashlib.sha256(np.packbits(p['islands']).tobytes()).hexdigest()[:8]


def woods_digest(w):
    return hashlib.sha256(np.ascontiguousarray(np.round(np.asarray(w, np.float64), 1)).tobytes()).hexdigest()[:8]


def vine_tint_missing(repo_root, prefix='cwe_'):
    """--land-growth-vine-tinted: the tinted bays (prefix + VINE_BAYS) that CalradiaWorldEngine/Prefabs/*.xml in the source tree does not
    define (the build copies that folder into the module; a scene naming a prefab no module has is a load risk)."""
    import glob
    import xml.etree.ElementTree as ET
    have = set()
    for f in glob.glob(os.path.join(repo_root, 'CalradiaWorldEngine', 'Prefabs', '*.xml')):
        try:
            have.update(e.get('name') for e in ET.parse(f).getroot().iter('game_entity'))
        except ET.ParseError:
            continue
    return [prefix + b for b in VINE_BAYS if prefix + b not in have]


def crop_cells(cfg, code):
    """The run's cells of a land_growth_crop code (OLIVE_CODE, VINE_CODE) on garden or arable land: what --land-growth-olives /
    --land-growth-vines paint from (masks()); 0 = the flag has nothing to paint."""
    cr = _crop(cfg)
    if cr is None:
        return 0
    lu, _ = _tables(cfg)
    on = np.asarray(cr) == code
    if lu.shape == on.shape:
        on &= np.isin(np.asarray(lu), [LU.index('garden'), LU.index('arable')])
    return int(on.sum())


def gate(rows, log=print):
    """D068 (relay 11-25): a land-growth feature asked for and nothing of it placed, whatever the cause (rm89vc7 shipped with no
    vines and nothing said so). rows: [(what, asked, placed)]; logs 'land growth gate: asked X, placed N' for every asked row and
    returns the asked rows that placed 0."""
    empty = []
    for what, asked, placed in rows:
        if not asked:
            continue
        log(f'land growth gate: asked {what}, placed {placed}')
        if not placed:
            empty.append(what)
    return empty


def vine_beds(lg_pieces, cx0, cy0, r=None):
    """--land-growth-vine-plot-ground: [(x, y, r)] map metres, a disc of VINE_BED_R round each vine bay vine_plots() placed (site ids
    vine_<plot>_<n>, scene metres in lg_pieces['placed'])."""
    r = VINE_BED_R if r is None else float(r)
    return [(float(q[1]) + cx0, float(q[2]) + cy0, r) for q in (lg_pieces or {}).get('placed', ()) if str(q[5]).startswith('vine_')]


def verges_digest(vg):
    return hashlib.sha256(repr([tuple(None if v is None else round(float(v), 1) for v in a) for a in vg]).encode()).hexdigest()[:8]


def run_year(run_dir):
    """The run's year (land_places_window.tsv's '# run_year=N' line), 300 when it is not there."""
    try:
        with open(os.path.join(run_dir, 'land_places_window.tsv'), encoding='utf-8') as fh:
            for line in fh:
                if line.startswith('# run_year='):
                    return float(line.split('=', 1)[1])
                if not line.startswith('#'):
                    break
    except OSError:
        pass
    return 300.0


def pieces_digest(p):
    h = hashlib.sha256(json.dumps([[round(v, 2) for v in y] for y in p['yards']]).encode())
    return h.hexdigest()[:8]


# --land-growth-pieces-inline (D056 step 3, the relay 11-23: rm89v4x's ~2,874 instances of known-good pieces crashed at load; light-4,
# light_slice/D056_PREFAB_LIMIT.md): each piece written as its prefab's own entity -- the definition's physics, components and children,
# the placement as its transform -- not a prefab="..." reference, in case the limit is on prefab instances as such. INLINE[0]: the
# definitions (prefab_defs) when on, else None.
INLINE = [None]
_PREFAB_DEFS = {}
INLINE_DEPTH = 4           # nested prefab references inlined this deep


def prefab_defs(modules_dir, naval=False):
    """{name: ET.Element} of every prefab the loaded modules define in their Prefabs xml (the modules bake_entities.known_prefabs
    reads; the first definition of a name kept)."""
    key = (os.path.abspath(modules_dir), bool(naval))
    if key not in _PREFAB_DEFS:
        import glob
        import xml.etree.ElementTree as ET
        d = {}
        for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle') + (('NavalDLC',) if naval else ()):
            for f in sorted(glob.glob(os.path.join(modules_dir, m, 'Prefabs', '**', '*.xml'), recursive=True)):
                try:
                    root = ET.parse(f).getroot()
                except ET.ParseError:
                    continue
                for top in root:
                    if top.tag == 'game_entity' and top.get('name'):
                        d.setdefault(top.get('name'), top)
        _PREFAB_DEFS[key] = d
    return _PREFAB_DEFS[key]


def _identity(tr):
    """A prefab root's transform places nothing (absent, or position 0, rotation 0, scale 1)."""
    if tr is None:
        return True

    def v(a, dflt):
        return np.array([float(t) for t in (tr.get(a) or dflt).split(',')])
    return bool(np.allclose(v('position', '0,0,0'), 0) and np.allclose(v('rotation_euler', '0,0,0'), 0)
                and np.allclose(v('scale', '1,1,1'), 1) and set(tr.attrib) <= {'position', 'rotation_euler', 'scale'})


def _strip_space(e):
    for x in e.iter():
        if x.text is not None and not x.text.strip():
            x.text = None
        if x.tail is not None and not x.tail.strip():
            x.tail = None


def inline_entity(defs, prefab, attrs, depth=0):
    """The prefab's definition as one scene entity (ET.Element) whose transform is `attrs` (position, rotation_euler[, scale]), its nested
    prefab references inlined the same way (INLINE_DEPTH deep); None when the prefab is not defined or its root has a transform of its
    own (the caller keeps the reference: composing two transforms would need the engine's Euler order)."""
    import copy
    import xml.etree.ElementTree as ET
    el = defs.get(prefab)
    if el is None or not _identity(el.find('transform')):
        return None
    e = copy.deepcopy(el)
    _strip_space(e)
    tr = e.find('transform')
    if tr is None:
        tr = ET.Element('transform')
        e.insert(0, tr)
    tr.attrib.clear()
    tr.attrib.update(attrs)
    if depth < INLINE_DEPTH:
        for kids in list(e.iter('children')):
            for k, ch in enumerate(list(kids)):
                if ch.tag != 'game_entity' or not ch.get('prefab'):
                    continue
                ctr = ch.find('transform')
                sub = inline_entity(defs, ch.get('prefab'), dict(ctr.attrib) if ctr is not None else {}, depth + 1)
                if sub is not None and len(ch) <= (1 if ctr is not None else 0):     # (a reference with overrides stays one)
                    kids.remove(ch)
                    kids.insert(k, sub)
    return e


def inline_check(xml, defs):
    """Offline proof of --land-growth-pieces-inline on a pieces_xml string: (entities with a prefab reference left, inline pieces, pieces
    that differ from their definition apart from the transform). A piece is a group's child; it matches when its element, the transform
    and nested children set aside, equals the definition's, and each nested child matches its own definition the same way."""
    import xml.etree.ElementTree as ET
    root = ET.fromstring('<r>' + xml + '</r>')
    refs = sum(1 for e in root.iter('game_entity') if e.get('prefab'))

    def bare(e):
        e2 = ET.Element(e.tag, dict(e.attrib))
        for c in e:
            if c.tag not in ('transform', 'children'):
                e2.append(c)
        _strip_space(e2)
        return ET.tostring(e2, encoding='unicode')

    def same(e, name):
        d = defs.get(name)
        if d is None or bare(e) != bare(d):
            return False
        dk = [c for ch in d.findall('children') for c in ch]
        ek = [c for ch in e.findall('children') for c in ch]
        if len(dk) != len(ek):
            return False
        for a, b in zip(ek, dk):
            if b.get('prefab'):
                if not (a.get('prefab') == b.get('prefab') or same(a, b.get('prefab'))):
                    return False
            elif not same_plain(a, b):
                return False
        return True

    def same_plain(a, b):
        ta, tb = a.find('transform'), b.find('transform')
        if (ta is None) != (tb is None) or (ta is not None and dict(ta.attrib) != dict(tb.attrib)):
            return False
        return bare(a) == bare(b) and all(same_plain(x, y) for x, y in zip([c for ch in a.findall('children') for c in ch],
                                                                            [c for ch in b.findall('children') for c in ch]))
    n, bad = 0, 0
    for g in root:
        for ch in g.findall('children'):
            for e in ch:
                if e.get('prefab'):
                    continue
                n += 1
                bad += not same(e, e.get('name'))
    return refs, n, bad


def _piece_entity(prefab, x, y, z, yaw, s, inl):
    """One piece's xml: its prefab's entity inline (INLINE on and inline_entity can), else the prefab reference."""
    attrs = {'position': f'{x:.3f}, {y:.3f}, {z:.3f}', 'rotation_euler': f'0.000, 0.000, {yaw:.6f}'}
    if s != 1.0:
        attrs['scale'] = f'{s:.3f}, {s:.3f}, {s:.3f}'
    if INLINE[0] is not None:
        import xml.etree.ElementTree as ET
        e = inline_entity(INLINE[0], prefab, attrs)
        if e is not None:
            inl['inline'] += 1
            return ET.tostring(e, encoding='unicode')
        inl['kept'] += 1
        inl['why'].add(prefab)
    return f'<game_entity prefab="{prefab}"><transform ' + ' '.join(f'{k}="{v}"' for k, v in attrs.items()) + '/></game_entity>'


def pieces_xml(p, ground=None, log=print):
    """The pieces as one static group (cwe_lg_farms), each origin at the highest ground under its footprint: on `ground`
    (the bake's final ground, fine heights where they exist) when given, else the plan's coarse ground. With INLINE on, each piece is its
    prefab's own entity (inline_entity), else a prefab reference."""
    kids, deep = [], 0
    inl = dict(inline=0, kept=0, why=set())
    for pf, x, y, z, yaw, _ in p['placed']:
        if ground is not None:
            zs = [ground(px, py) for px, py in _samples(_piece_poly(pf, x, y, yaw))]
            z, steep = _seat(pf, zs)
            deep += steep
        s = _scale(pf)
        nm = _base(pf)
        if VINE_TINT[0] and nm in VINE_BAYS:
            # --land-growth-vine-tinted (D063): the same bay, its leaves tinted to the summer shrubs (cwe_vines.xml); the end post native's
            nm = VINE_TINT[0] + nm
        kids.append(_piece_entity(nm, x, y, z, yaw, s, inl))
    if ground is not None:
        log(f'land growth pieces: {len(kids)} baked on the final ground; {deep} with a fall under them deeper than their foundation'
            + (f'; inline (--land-growth-pieces-inline): {inl["inline"]}, prefab references kept {inl["kept"]} '
               f'({", ".join(sorted(inl["why"]))})' if INLINE[0] is not None else ''))
    kids = ''.join(kids)
    return (f'<game_entity name="cwe_lg_farms" mobility="0"><transform position="0.000, 0.000, 0.000" rotation_euler="0.000, '
            f'0.000, 0.000"/><children>{kids}</children></game_entity>')
