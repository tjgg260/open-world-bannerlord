"""R-122 dense woods (build_native_scene.py --nature-woods, off by default; needs --land-growth).

The user, 2026-11-23: "i want dense forest as long as we stay over 30 fps". The woods come from the land-growth run, not from a
hand: every tree's stand has a stated cause, and the painter's own tree layers (engine flora, no prefabs, no entities) carry them.

Causes (one per cell of the run's land-use raster, 12.72 m):
- **Wood** (the run's `wood`: forest ground no village took in 300 years): a closed stand, thinning only over its outer
  WOOD_EDGE metres where it meets worked land (a wood's edge is scrub and young trees, not a wall of trunks).
- **Rough left ungrazed** (the run's `rough`: open ground no village worked): flocks and cattle bite the commons next to the
  worked land; past their reach nothing has kept the trees down for 300 years, so it is wood. Stems rise with the distance
  from worked land (pasture, meadow, fields, gardens, a settlement's own ground) from GRAZE_OPEN m (grazed short, open
  heath) to GRAZE_CLOSED m (closed stand): lone trees, then groves, then forest, the gradient grazing leaves.
- **Abandoned holdings** (the run's `scrub`, round deserted hamlets): treated as rough (regrowth).
- Managed wood (coppice, wood-pasture) stays S5's (land_growth_build.paint: COPSE_TREES clumps); fields, pasture, meadow,
  gardens, water and own ground get no tree here.

What stands: the stand's stems a hectare (TARGET in a closed stand; the user's look is 300-600, native's wooded median 396)
are met by two native tree layers: trees_conifer (spruce, pine, aspen; the engine's law gives about 778 stems a hectare at full
weight) and trees_broadleaf (beech, high mix, poplar, birch, aspen; about 280). The layers' masks act as 0/1 (weight_offset
0.5), so a stand's density is the share of CLUMP m squares that carry a tree layer: clumps, as trees grow in groups. The
conifer share rises with the slope (spruce and pine on the steep and thin soils, beech on the gentle and deep ones), with a
~120 m noise so stands are pure in places and mixed in others. Under a closed canopy the ground is forest floor (ferns,
brushwood, leaf litter, mossy rocks: native's own forest understorey), with FOREST_BARE patches of bare litter.

Never: on fields, roads, lanes, paths, farm yards, hero yards, water, beach, own ground, slopes over 35 deg (the painter's own
steep rule). The road corridor's clearing is the painter's road mask (passed in); the yards and verges are land_growth_build's.
"""
import hashlib
import json
import os

import numpy as np

LU = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']
WORKED = ('garden', 'arable', 'pasture', 'meadow', 'own_ground')   # what grazing and work keep open next to it
TARGET = 450.0          # stems a hectare in a closed stand (the user's look 300-600; native's wooded median 396)
GRAZE_OPEN = 40.0       # m from worked land: the commons grazed short (no tree)
GRAZE_CLOSED = 200.0    # m: past the flocks' daily reach, a closed stand
WOOD_EDGE = (8.0, 50.0)  # m from worked land over which a wood's own edge thins (scrub and young trees first)
CLUMP = 6.0             # m: the squares a tree layer is laid in (groups of 2-6 trees at these densities)
# --wood-edge's margin (native_ground.WOOD_MARGIN: bracken, ferns, tall herbs): over a stand's thin rim and the strip between it
# and the worked land, in MARGIN_CLUMP m squares, fuller towards the open side.
MARGIN_CLOSURE = 0.5    # the rim: where the stand's closure (stems over the target) is under this
MARGIN_CLUMP = 4.0
MARGIN_FILL = (0.35, 0.9)   # share of the clump squares that carry the margin at the closed side of the rim and at its open side
LAW = dict(trees_conifer=778.0, trees_broadleaf=280.0)   # engine stems a hectare at full mask (1.5 x sum density^2; scene layers)
CONIFER_SLOPE = (6.0, 24.0)   # deg: conifer share from CONIFER_MIN at the first to CONIFER_MAX at the second
CONIFER_MIN, CONIFER_MAX = 0.2, 0.85
FOREST_BARE = 0.22      # share of the floor left as bare litter patches (native_ground's FOREST_BARE)
STEEP = 35.0            # deg: the painter's own no-flora slope
CACHE = {}


def smoothstep(a, b, x):
    t = np.clip((np.asarray(x, np.float32) - a) / (b - a), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def distance(m, steps):
    """Distance in cells (octagonal: 4- and 8-neighbour steps in turn) from each cell to the nearest True of m, capped at
    steps + 1. No scipy in the builder's Python."""
    out = np.full(m.shape, steps + 1, np.float32)
    out[m] = 0
    cur = m.copy()
    for s in range(1, steps + 1):
        n = cur.copy()
        n[1:] |= cur[:-1]; n[:-1] |= cur[1:]; n[:, 1:] |= cur[:, :-1]; n[:, :-1] |= cur[:, 1:]
        if s % 2 == 0:
            n[1:, 1:] |= cur[:-1, :-1]; n[:-1, :-1] |= cur[1:, 1:]; n[1:, :-1] |= cur[:-1, 1:]; n[:-1, 1:] |= cur[1:, :-1]
        out[n & ~cur] = s
        cur = n
        if cur.all():
            break
    return out


def stems(lu, sp, target=TARGET):
    """Stems a hectare per land-use cell (float32, same shape), and the cause code per cell (0 none, 1 wood, 2 ungrazed rough)."""
    L = {k: i for i, k in enumerate(LU)}
    worked = np.isin(lu, [L[k] for k in WORKED])
    steps = int(np.ceil(max(GRAZE_CLOSED, WOOD_EDGE[1]) / sp)) + 1
    d = distance(worked, steps) * sp
    wood = lu == L['wood']
    rough = np.isin(lu, [L['rough'], L['scrub'], L['untouched']])
    t = np.zeros(lu.shape, np.float32)
    t[wood] = target * smoothstep(WOOD_EDGE[0], WOOD_EDGE[1], d[wood])
    t[rough] = target * smoothstep(GRAZE_OPEN, GRAZE_CLOSED, d[rough])
    cause = np.zeros(lu.shape, np.uint8)
    cause[wood & (t > 0)] = 1
    cause[rough & (t > 0)] = 2
    return t, cause


def config(run_dir, cx0, cy0, sp, target=TARGET):
    """The builder's dict for native_ground.NATURE_WOODS: the run's raster, its stems grid and a digest for the build cache."""
    lu = np.load(os.path.join(run_dir, 'land_growth_landuse.npy'))
    meta = json.load(open(os.path.join(run_dir, 'land_growth_landuse.json')))
    ox, oy = meta['origin']
    if abs(ox - cx0) > 0.5 or abs(oy - cy0) > 0.5 or abs(meta['sp'] - sp) > 1e-6:
        raise SystemExit(f'--nature-woods: the run is of another window ({ox:.1f},{oy:.1f} sp {meta["sp"]}; build {cx0:.1f},{cy0:.1f} sp {sp})')
    t, cause = stems(lu, sp, target)
    h = hashlib.sha256()
    h.update(lu.tobytes()); h.update(repr((target, GRAZE_OPEN, GRAZE_CLOSED, WOOD_EDGE, CLUMP, LAW, CONIFER_SLOPE, CONIFER_MIN,
                                         CONIFER_MAX, FOREST_BARE, STEEP)).encode())
    return dict(t=t, cause=cause, cx0=cx0, cy0=cy0, sp=sp, target=target, digest=h.hexdigest()[:16])


def report(cfg, box=None):
    """{'ha_closed', 'ha_any', 'stems'} over the raster (or a (x0, y0, x1, y1) box in window metres): the expected count by the law."""
    t, sp = cfg['t'], cfg['sp']
    if box is not None:
        x0, y0, x1, y1 = box
        t = t[int(y0 / sp):int(y1 / sp), int(x0 / sp):int(x1 / sp)]
    ha = sp * sp / 1e4
    return dict(ha_closed=float((t >= 0.95 * cfg['target']).sum() * ha), ha_any=float((t > 0).sum() * ha), stems=float(t.sum() * ha))


def _hash(*a):
    """A stable hash in [0, 1) of integers (numpy arrays welcome): splitmix64's finaliser over each argument in turn (the FNV-style
    mix gave 62 % of grid squares under 0.5)."""
    v = np.zeros(np.broadcast(*[np.asarray(x) for x in a]).shape, np.uint64)
    with np.errstate(over='ignore'):
        for x in a:
            v = v ^ np.asarray(x, np.int64).astype(np.uint64)
            v = v + np.uint64(0x9E3779B97F4A7C15)
            v = (v ^ (v >> np.uint64(30))) * np.uint64(0xBF58476D1CE4E5B9)
            v = (v ^ (v >> np.uint64(27))) * np.uint64(0x94D049BB133111EB)
            v = v ^ (v >> np.uint64(31))
    return (v >> np.uint64(40)).astype(np.float64) / float(1 << 24)


def bilinear(g, fx, fy):
    h, w = g.shape
    fx = np.clip(fx, 0, w - 1.001); fy = np.clip(fy, 0, h - 1.001)
    j0 = fx.astype(np.int64); i0 = fy.astype(np.int64)
    tx = (fx - j0).astype(np.float32); ty = (fy - i0).astype(np.float32)
    return ((g[i0, j0] * (1 - tx) + g[i0, j0 + 1] * tx) * (1 - ty) + (g[i0 + 1, j0] * (1 - tx) + g[i0 + 1, j0 + 1] * tx) * ty)


def masks(X, Y, cfg, slope, allowed, noise=None):
    """(conifer, broadleaf, closure) on the painter's grid X, Y (map metres): 0/1 tree masks by CLUMP squares, and the canopy
    closure 0..1 (stems over the target) for the floor. allowed: where a tree may stand (land, no field, road, yard, water...).
    noise: a 0..1 field ~120 m (the painter's vnoise) for the stands' conifer share; None = no stand noise."""
    t = bilinear(cfg['t'], (X - cfg['cx0']) / cfg['sp'], (Y - cfg['cy0']) / cfg['sp'])
    ok = allowed & (slope <= STEEP) & (t > 1.0)
    pc = CONIFER_MIN + (CONIFER_MAX - CONIFER_MIN) * smoothstep(CONIFER_SLOPE[0], CONIFER_SLOPE[1], slope)
    if noise is not None:
        pc = np.clip(pc + 0.6 * (noise - 0.5), 0.0, 1.0)
    # broadleaf alone tops out at its law (~280 a hectare): a denser stand takes the conifer it needs (spruce among the beech)
    lb, lc = LAW['trees_broadleaf'], LAW['trees_conifer']
    pc = np.maximum(pc, np.clip((t - lb) / (lc - lb), 0.0, 1.0))
    law = pc * LAW['trees_conifer'] + (1 - pc) * LAW['trees_broadleaf']
    fill = np.clip(t / law, 0.0, 1.0)
    ci, cj = np.floor(X / CLUMP), np.floor(Y / CLUMP)
    tree = ok & (_hash(101, ci, cj) < fill)
    con = tree & (_hash(7919, cj, ci) < pc)
    brd = tree & ~con
    closure = np.where(ok, np.clip(t / cfg['target'], 0, 1), 0).astype(np.float32)
    return con, brd, closure


def allowed(X, Y, land, slope, lg_cfg, road_clear=None):
    """Where a stand's tree may stand on the painter's grid: land (the painter's: no beach, over the sea guard), and not on
    land_growth_build's fields, verges, headlands, hero yards or the headland past tile trees, not on worked land, water or
    managed wood by the run's raster, not in a farm piece's yard or a ruin's disc, not in the road corridor (road_clear >= 0.5)."""
    import land_growth_build
    q_ = land_growth_build.masks(X, Y, land, lg_cfg, slope)
    out = q_['field'] | q_['verge'] | q_['head'] | q_['hyard'] | q_['wood_under'] | q_['wood_edge']
    out |= np.isin(q_['c'], [LU.index(k) for k in WORKED + ('water', 'managed_wood')])
    import land_growth_fields
    # (the yards' and ruins' discs: land_growth_fields.discs, the same test -- on each disc's own box with --land-growth-fast-discs)
    out |= land_growth_fields.discs(X, Y, [(px, py, pr) for px, py, pr in lg_cfg.get('pieces') or ()])
    out |= land_growth_fields.discs(X, Y, [(ru[0], ru[1], ru[2]) for ru in lg_cfg.get('ruins') or ()])
    ok = land & ~out
    if road_clear is not None:
        ok &= np.asarray(road_clear) < 0.5
    return ok


def margin(X, Y, cfg, slope, allowed):
    """Where --wood-edge's margin grows on the painter's grid: a stand's rim (closure under MARGIN_CLOSURE) and the strip of its own
    ground beside it where no tree stands yet (the stems raster's next cell holds some), in clumps; never where a tree may not stand."""
    if '_t_near' not in cfg:
        t_ = np.asarray(cfg['t'], np.float32)
        p_ = np.pad(t_, 1, mode='edge')
        cfg['_t_near'] = np.max([p_[i:i + t_.shape[0], j:j + t_.shape[1]] for i in range(3) for j in range(3)], axis=0)
    fx, fy = (X - cfg['cx0']) / cfg['sp'], (Y - cfg['cy0']) / cfg['sp']
    t = bilinear(cfg['t'], fx, fy)
    closure = np.clip(t / cfg['target'], 0.0, 1.0)
    rim = allowed & (slope <= STEEP) & (closure < MARGIN_CLOSURE) & ((t > 1.0) | (bilinear(cfg['_t_near'], fx, fy) > 1.0))
    fill = MARGIN_FILL[1] + (MARGIN_FILL[0] - MARGIN_FILL[1]) * closure / MARGIN_CLOSURE
    return rim & (_hash(313, np.floor(X / MARGIN_CLUMP), np.floor(Y / MARGIN_CLUMP)) < fill)


def paint(cov, s, X, Y, cfg, slope, allowed, pm, extras=(), noise=None, floor_noise=None, bare_noise=None):
    """The painter's step (native_ground.Painter._paint, after the tile-tree overlay and the roads): the stands' tree masks into
    trees_conifer / trees_broadleaf, and forest floor under a closing canopy (closure over floor_noise, a 0..1 ~10 m field).
    Returns the number of texels given a tree."""
    con, brd, closure = masks(X, Y, cfg, slope, allowed, noise)
    if 'trees_conifer' in s:
        cov[s['trees_conifer']] = np.maximum(cov[s['trees_conifer']], con.astype(cov.dtype))
    if 'trees_broadleaf' in s:
        cov[s['trees_broadleaf']] = np.maximum(cov[s['trees_broadleaf']], brd.astype(cov.dtype))
    if 'forest_floor' in s:
        fn = floor_noise if floor_noise is not None else np.full(X.shape, 0.5, np.float32)
        under = (closure > 0) & (fn < closure)
        if bare_noise is not None:
            bare = under & (bare_noise < FOREST_BARE)
        else:
            bare = np.zeros_like(under)
        if pm:
            for rr in ('short_grass', 'meadow_grass', 'dry_grass', 'flora_boost', 'town_blades') + tuple(extras):
                if rr in s:
                    cov[s[rr], under] = 0
            cov[s['forest_floor'], under & ~bare] = 1.0
        else:
            for rr in ('base_soil', 'grass_flat', 'earth_steppe', 'short_grass', 'meadow_grass', 'dry_grass'):
                if rr in s:
                    cov[s['forest_floor'], under] += cov[s[rr], under]
                    cov[s[rr], under] = 0
            if 'base_soil' in s:
                cov[s['base_soil'], bare] += cov[s['forest_floor'], bare]
        cov[s['forest_floor'], bare] = 0
    if 'wood_margin' in s:
        m = margin(X, Y, cfg, slope, allowed)
        if 'forest_floor' in s:
            m &= ~(cov[s['forest_floor']] >= 0.5)     # (under a closing canopy the floor is the forest's own)
        cov[s['wood_margin']] = np.where(m, 1.0, 0.0).astype(cov.dtype)
    return int((con | brd).sum())
