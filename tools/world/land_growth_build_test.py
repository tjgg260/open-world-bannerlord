"""Offline tests for land_growth_build (R-122, --land-growth): a run of another window is refused; lanes are laid into the
heights and stay index-matched; the painter step turns field furlongs into crop strips without trees, pasture into short
grass, and leaves the rest of the ground as it was; the pictures and the painter agree on which furlongs are fields.
    python -I tools/world/land_growth_build_test.py"""
import collections
import json
import re
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth as lg  # noqa: E402
import land_growth_build as lgb  # noqa: E402
import land_growth_fields as lgf  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


n, sp, CX0, CY0 = 96, 12.5, 1000.0, 2000.0
H = np.full((n, n), 40.0) + np.linspace(0, 3, n)[None, :]
lock = np.zeros((n, n), bool)
yy, xx = np.mgrid[0:n, 0:n]
for cx in (300.0, 900.0):
    lock |= (xx * sp - cx) ** 2 + (yy * sp - 600.0) ** 2 < 60.0 ** 2
world = dict(H=H.copy(), sp=sp, sea=5.0, T=np.full((n, n), 1, np.uint8), names={1: 'Plain'},
             sets=[dict(id='village_W', kind='village', x=300.0, y=600.0), dict(id='village_E', kind='village', x=900.0, y=600.0)],
             river=[], roads=[], lock=lock, ox=CX0, oy=CY0)
lg.HOUSEHOLDS['village'] = 30
st = lg.simulate(world, steps=3, log=lambda *_: None)
pw = lg.wear_paths(world, st, rounds=2, log=lambda *_: None)
feats = lg.features(world, st, pw)
tab = lgf.table(H, sp, st['lu'], st['lab'], st['seeds'])
with tempfile.TemporaryDirectory() as td:
    np.save(os.path.join(td, 'land_growth_landuse.npy'), st['lu'])
    json.dump(dict(classes=lg.LU, sp=sp, origin=[CX0, CY0], rows='y'), open(os.path.join(td, 'land_growth_landuse.json'), 'w'))
    lgf.save(os.path.join(td, 'land_growth_furlongs.npz'), tab)
    paths = [dict(rank=c['rank'], kind=lg.RANKS[c['rank'] - 1][0], pts=[list(p) for p in c['pts']]) for c in pw['chains']]
    paths.append(dict(rank=3, kind='lane', pts=[[100.0, 300.0], [1100.0, 300.0]]))      # a straight lane across the window
    json.dump(paths, open(os.path.join(td, 'land_growth_paths.json'), 'w'))
    json.dump(dict(features=feats), open(os.path.join(td, 'land_growth.json'), 'w'), default=float)
    try:
        lgb.load(td, CX0 + 100, CY0, sp, H.shape)
        check('a run of another window is refused', False)
    except SystemExit as e:
        check('a run of another window is refused', 'another window' in str(e), str(e)[:90])
    run = lgb.load(td, CX0, CY0, sp, H.shape)
    Hb, R = H.copy(), np.zeros_like(H)
    Hb[:, 44:47] += 1.5        # a ridge across the lane at y 300 m (x 550-580 m): laying eases it
    H0 = Hb.copy()
    major = lgb.major_segments(run, Hb, R, sp, log=lambda *_: None)
    minor = lgb.minor_segments(run, sp, log=lambda *_: None)
    check('lanes laid into the heights (R marks the carriageway, the bump eased)',
          any('lane' in s['flags'] for s in major) and R[24, 8:88].max() > 0.5 and np.abs(Hb - H0).max() > 0.05,
          f'{len(major)} major, {len(minor)} minor, R {R[24, 8:88].max():.2f}, dH {np.abs(Hb - H0).max():.2f} m')
    check('segments carry tier, flags, pts at 4 m and their ends', all(s['tier'] in (2, 3) and 'land_growth' in s['flags']
                                                                       and np.allclose(np.hypot(*np.diff(s['pts'], axis=0).T)[:-1], 4.0, atol=0.6)
                                                                       for s in major + minor))
    # the painter step on a 1 m window over the whole run (map metres), roles as channels
    roles = list(lgb.GROUND) + list(lgb.TREES) + ['rock', 'road']
    s = {r: k for k, r in enumerate(roles)}
    res = 300
    t = np.linspace(0.0, n * sp - 1, res)
    X, Y = np.meshgrid(CX0 + t, CY0 + t)
    cov = np.zeros((len(roles), res, res), np.float32)
    cov[s['grass_flat']] = 0.6; cov[s['trees_broadleaf']] = 0.4; cov[s['rock']] = 0.2
    before_rock = cov[s['rock']].copy()
    out = lgb.paint(cov, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp))
    fi, fj = lgf.furlong_of(X - CX0, Y - CY0)
    luv = np.asarray(run['lu'])[np.clip(np.rint((Y - CY0) / sp).astype(int), 0, n - 1), np.clip(np.rint((X - CX0) / sp).astype(int), 0, n - 1)]
    field = lgf.field_mask(tab, lgf.lookup(tab, fi, fj)) & np.isin(luv, [lg.LU.index(k) for k in ('arable', 'pasture', 'rough', 'scrub', 'meadow')])
    crops = cov[[s['dry_grass'], s['short_grass'], s['meadow_grass'], s['base_soil']]].sum(0)
    check('field furlongs: crop strips, no trees, no other ground', out['field'] > 1000 and (crops[field] >= 0.99).mean() > 0.95
          and cov[s['trees_broadleaf']][field].max() == 0 and cov[s['grass_flat']][field].max() == 0, str(out))
    check('all three crops and the balks show', all((cov[s[r]][field] > 0.5).any() for r in ('dry_grass', 'short_grass', 'meadow_grass')))
    other = luv == lg.LU.index('own_ground')
    check("own ground untouched (today's ground and trees as they were)", other.any() and np.allclose(cov[s['grass_flat']][other], 0.6)
          and np.allclose(cov[s['trees_broadleaf']][other], 0.4))
    check('roles the step does not own are kept (rock)', np.allclose(cov[s['rock']], before_rock))
    check('the digest names the run', len(run['digest']) == 16)
    # common grazing / scrub and managed wood outside the fields: their bare ground (grass_flat here) is grazed short grass /
    # forest floor, managed wood carries broadleaf trees at least COPSE_TREES; rock untouched (checked above)
    com = ~field & np.isin(luv, [lg.LU.index('rough'), lg.LU.index('scrub')])
    cop = ~field & (luv == lg.LU.index('managed_wood'))
    check('common grazing and managed wood: no bare ground left, short grass; managed wood with tree clumps',
          (out['common'] == 0 or (cov[s['grass_flat']][com].max() == 0 and cov[s['short_grass']][com].min() > 0.5)) and
          (out['copse'] == 0 or (cov[s['short_grass']][cop].min() > 0.5 and (cov[s['trees_broadleaf']][cop] == 1).any())),
          f"{out['common']} common, {out['copse']} copse pixels")
    # R-155 gap 3 (--land-growth-meadow-trees): lone trees and copses on open grazed land only; off by default changes nothing
    covm = np.zeros((len(roles), res, res), np.float32)
    covm[s['grass_flat']] = 0.6; covm[s['rock']] = 0.2
    covo = covm.copy()
    km_ = {}
    om_ = lgb.paint(covm, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, meadow_trees=True), keep=km_)
    oo_ = lgb.paint(covo, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp))
    mt_ = (covm[s['trees_broadleaf']] == 1.0) & (covo[s['trees_broadleaf']] < 1.0)
    # (arable land outside the furlongs' field mask is painted as pasture by masks(): grazed, so open)
    openm_ = ~field & np.isin(luv, [lg.LU.index(k) for k in ('pasture', 'meadow', 'rough', 'scrub', 'arable')])
    ds_ = lgb.meadow_tree_discs(0.0, 0.0, 10000.0, 10000.0)
    lone_ = sum(1 for d in ds_ if d[2] == lgb.MEADOW_TREE_R)
    check('meadow trees: off by default changes nothing, on stands trees only on open grazed land (no field, own ground), kept for the '
          'tile-tree overlay, about 0.45 lone trees a ha and copses of 3-7 discs, stable by cell',
          oo_['meadow_trees'] == 0 and om_['meadow_trees'] > 0 and mt_.any() and not (mt_ & field).any() and not (mt_ & other).any()
          and (mt_ & ~openm_).sum() == 0 and any(r_ == 'trees_broadleaf' for r_, _m in km_.get('trees', ()))
          and 0.3 < lone_ / 1e4 < 0.6 and ds_ == lgb.meadow_tree_discs(0.0, 0.0, 10000.0, 10000.0)
          and np.allclose(covm[s['rock']], covo[s['rock']]),
          f"{om_['meadow_trees']} tree texels, {int((mt_ & ~openm_).sum())} off open land "
          f"({sorted(collections.Counter(lg.LU[v] for v in luv[mt_ & ~openm_].tolist()).items())}), {lone_ / 1e4:.2f} lone trees a ha")
    # with ground palettes (flat_of = native_ground.FLAT_OF): every flora mask the step set has its ground texture under it
    FLAT = dict(forest_floor='base_soil', dry_grass='earth_steppe', short_grass='grass_flat', meadow_grass='grass_flat')
    cov3 = np.zeros((len(roles), res, res), np.float32)
    cov3[s['grass_flat']] = 0.6; cov3[s['base_soil']] = 0.4
    o3 = lgb.paint(cov3, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp), flat_of=FLAT)
    touched = field | com | cop | (luv == lg.LU.index('pasture')) | (luv == lg.LU.index('garden'))
    ok3 = all((cov3[s[fl]][touched] >= cov3[s[r]][touched] - 1e-6).all() for r, fl in FLAT.items())
    check('ground palettes: each flora mask set has its texture (FLAT_OF) under it', ok3 and o3['common'] > 0,
          f"grass_flat under short grass on common: {cov3[s['grass_flat']][com].min():.2f}" if com.any() else '')
    # the painter's slope: no strips on a pixel steeper than FIELD_MAX_SLOPE, whatever its furlong (rm89lg's painter dump: wheat
    # on 21-27 deg breaks inside a field furlong)
    sl = np.where(X - CX0 < 600.0, 20.0, 2.0)
    # --meadow-mix: the flower drifts' plane (native_ground.FLOWER_DRIFTS, an extra as the wheat's)
    roles5 = roles + ['flower_drifts']
    s5 = {r: k for k, r in enumerate(roles5)}
    cov5 = np.zeros((len(roles5), res, res), np.float32)
    cov5[s5['grass_flat']] = 0.6; cov5[s5['trees_broadleaf']] = 0.4; cov5[s5['rock']] = 0.2
    o5 = lgb.paint(cov5, s5, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp), extras=('flower_drifts',))
    dr5 = cov5[s5['flower_drifts']] > 0.5
    sward5 = (cov5[s5['meadow_grass']] >= 0.5) | (cov5[s5['short_grass']] >= 0.5)
    check('flower drifts: only on meadow and pasture sward, a share of it, with gaps',
          dr5.any() and not (dr5 & ~sward5).any() and 0.03 < dr5.sum() / max(1, sward5.sum()) < 0.40 and o5['flower_drift'] == int(dr5.sum()),
          f"{int(dr5.sum())} of {int(sward5.sum())} sward pixels ({dr5.sum() / max(1, sward5.sum()):.0%})")
    check('flower drifts: the other planes are as without the role',
          all(np.array_equal(cov5[s5[r]], cov[s[r]]) for r in roles) and out['flower_drift'] == 0)
    cov4 = np.zeros((len(roles), res, res), np.float32)
    o4 = lgb.paint(cov4, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp), slope=sl)
    steep_field = field & (sl > lgb.FIELD_MAX_SLOPE)
    check('no strips on steep pixels (slope over FIELD_MAX_SLOPE): the furlong goes on only where gentle',
          o4['field'] > 0 and not (cov4[s['dry_grass']][steep_field] > 0.5).any() and (cov4[s['dry_grass']][field & (sl <= 8)] > 0.5).any(),
          f"{o4['field']} field pixels with the slope, {out['field']} without")
    # with the wheat extra (--flora-side-masks: EXTRA_FLORA field_wheat as a plane after the 16): corn strips are bare soil
    # with the wheat mask, fallow stays meadow
    s2 = dict(s, field_wheat=len(roles))
    cov2 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov2[s2['grass_flat']] = 0.6
    lgb.paint(cov2, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp))
    wh = cov2[s2['field_wheat']] > 0.5
    check('wheat extra: corn strips are soil with the wheat mask, no dry_grass; fallow meadow',
          wh.any() and (wh <= field).all() and (cov2[s2['base_soil']][wh] == 1).all() and cov2[s2['dry_grass']][field].max() == 0
          and (cov2[s2['meadow_grass']][field] > 0.5).any(), f'wheat on {100.0 * wh.sum() / max(1, field.sum()):.0f} % of the field pixels')
    # farm pieces (--land-growth-pieces): a farmstead and a hamlet seed in the open, one farmstead on the lane, one in a
    # settlement's keep-out
    import collections
    import types
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'navmesh'))
    import nav_obstacles as nob
    import settlement_nav
    import grid_mesh
    rj = json.load(open(os.path.join(td, 'land_growth.json')))
    rj['features'] = [dict(kind='farmstead', x=600.0, y=900.0, facing=270.0), dict(kind='farmstead', x=700.0, y=300.0, facing=90.0),
                      dict(kind='farmstead', x=310.0, y=610.0, facing=0.0)]
    rj['seeds'] = [dict(id='hamlet_9', kind='hamlet', x=300.0, y=1000.0, alive=True), dict(id='hamlet_8', kind='hamlet', x=900.0,
                                                                                              y=1050.0, alive=False)]
    rj['hero_spots'] = []
    json.dump(rj, open(os.path.join(td, 'land_growth.json'), 'w'), default=float)
    run2 = dict(run, feats=rj['features'])

    def g(x, y):
        j = min(max(x / sp, 0.0), n - 1.001); i = min(max(y / sp, 0.0), n - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
    towns = [types.SimpleNamespace(world=(CX0 + 300.0, CY0 + 600.0), radius=60.0, kind='village', city_radius=0.0)]
    lane = [s for s in major if 'lane' in s['flags']]
    P = lgb.pieces(run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    kinds = collections.Counter(s['hamlet'] or 'farmstead' for s in P['sites'])
    check('pieces: the open farmstead and the living hamlet tofts placed, the dead hamlet not',
          kinds['hamlet_9'] >= 2 and kinds['farmstead'] >= 1 and not kinds['hamlet_8'], str(P['counts']))
    check("pieces: none in a settlement's keep-out (its cut would be skipped)", P['counts'].get('farmstead skipped: settlement keep-out', 0) == 1
          and all(np.hypot(x - 300.0, y - 600.0) > 60 + nob.KEEP_OUT + 32 for _, x, y, *_ in P['placed']), str(P['counts']))
    import roads
    gap = min(float((np.hypot(*(lgb._samples(lgb._piece_poly(pf, x, y, yaw))[:, None, :] - np.asarray(sg['pts'])[None]).transpose(2, 0, 1))
                     - roads.TIERS[sg['tier']]['half']).min())
              for pf, x, y, z, yaw, _ in P['placed'] for sg in major + minor)
    check('pieces: every footprint ROAD_GAP clear of the carriageways (the farmstead on the lane moved off it)', gap >= lgb.ROAD_GAP - 0.05,
          f'closest {gap:.1f} m; lane farmstead at {[s["at"] for s in P["sites"] if s["id"] == "farmstead_1"]}')
    polys = [lgb._piece_poly(pf, x, y, yaw) for pf, x, y, z, yaw, _ in P['placed']]
    over = sum(1 for a_ in range(len(polys)) for b_ in range(a_ + 1, len(polys)) if (nob._dist(polys[a_], polys[b_]) < 0.5).any())
    check('pieces: no two footprints closer than 0.5 m; one obstacle and one yard a piece', over == 0 and len(P['obs']) == len(P['placed'])
          == len(P['yards']), f'{len(P["placed"])} pieces')
    # --land-growth-farm-yard (R-127 asset 7): each living farm's yard pieces, tried one by one after their site stands
    lgb.FARM_YARD[0] = True
    try:
        PY = lgb.pieces(run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    finally:
        lgb.FARM_YARD[0] = False
    base_rows = [r for r in PY['placed'] if lgb.YARD_TAG not in r[5]]
    yard_rows = [r for r in PY['placed'] if lgb.YARD_TAG in r[5]]
    check('farm yard: off is as before; on, the same houses stand where they stood (no farm lost to its yard)',
          not [r for r in P['placed'] if lgb.YARD_TAG in r[5]] and base_rows == P['placed'] and [s_['id'] for s_ in PY['sites']] == [s_['id'] for s_ in P['sites']],
          f"{len(P['placed'])} pieces off, {len(base_rows)} + {len(yard_rows)} yard on")
    check('farm yard: pieces placed, all native village pieces with a measured footprint, every one by a placed site',
          len(yard_rows) >= 3 and all(lgb._base(r[0]).startswith('bd_') and lgb._base(r[0]) in lgb.FOOT for r in yard_rows)
          and {r[5].split(lgb.YARD_TAG)[0] for r in yard_rows} <= {s_['id'] for s_ in PY['sites']}, str({k: v for k, v in PY['counts'].items() if 'yard' in k}))
    polys_y = [lgb._piece_poly(pf, x, y, yaw) for pf, x, y, z, yaw, _ in PY['placed']]
    over_y = sum(1 for a_ in range(len(polys_y)) for b_ in range(a_ + 1, len(polys_y)) if (nob._dist(polys_y[a_], polys_y[b_]) < 0.3).any())
    gap_y = min(float((np.hypot(*(lgb._samples(lgb._piece_poly(pf, x, y, yaw))[:, None, :] - np.asarray(sg['pts'])[None]).transpose(2, 0, 1))
                       - roads.TIERS[sg['tier']]['half']).min()) for pf, x, y, z, yaw, _ in yard_rows for sg in major + minor)
    fall_y = max(max(zs_) - min(zs_) for zs_ in ([g(px, py) for px, py in lgb._samples(lgb._piece_poly(r[0], r[1], r[2], r[4]), step=1.0)] for r in yard_rows))
    check('farm yard: no piece in a house, a hut or another piece; ROAD_GAP clear of the ways; on ground that falls under YARD_FALL (a big piece a little more)',
          over_y == 0 and gap_y >= lgb.ROAD_GAP - 0.05 and fall_y <= lgb.YARD_FALL * 1.6 and len(PY['obs']) == len(PY['placed']) == len(PY['yards']),
          f'{over_y} overlaps, closest way {gap_y:.1f} m, steepest fall {fall_y:.2f} m')
    lu_sh = np.asarray(run2['lu']).shape
    span_x, span_y = (lu_sh[1] - 1) * sp, (lu_sh[0] - 1) * sp
    inside = all((S_ := lgb._samples(lgb._piece_poly(r[0], r[1], r[2], r[4]))).min() >= lgb.YARD_EDGE - 1e-6
                 and S_[:, 0].max() <= span_x - lgb.YARD_EDGE + 1e-6 and S_[:, 1].max() <= span_y - lgb.YARD_EDGE + 1e-6 for r in yard_rows)
    check('farm yard: every piece YARD_EDGE inside the window (vc11 plan 11-29: 8 stood 5-16 m past it, where the grid clips)', inside)
    # --land-growth-kit-edge (D136): the window cut through a placed house (the land-use grid cropped there): off, a piece stands past
    # the new edge; on, every piece of every farm keeps YARD_EDGE inside it, and the off run is the run as before
    h0 = next(r for r in P['placed'] if lgb.YARD_TAG not in r[5])
    S0 = lgb._samples(lgb._piece_poly(h0[0], h0[1], h0[2], h0[4]))
    kcut = int(np.floor(float(S0[:, 0].mean()) / sp)) + 1            # the edge column: through the house's middle
    run_e = dict(run2, lu=np.asarray(run2['lu'])[:, :kcut + 1])
    edge_x = kcut * sp

    def past(rows_):
        return [r for r in rows_ if (S_ := lgb._samples(lgb._piece_poly(r[0], r[1], r[2], r[4])))[:, 0].max() > edge_x - lgb.YARD_EDGE + 1e-6
                or S_.min() < lgb.YARD_EDGE - 1e-6]
    PE0 = lgb.pieces(run_e, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    lgb.KIT_EDGE[0] = True
    try:
        PE1 = lgb.pieces(run_e, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    finally:
        lgb.KIT_EDGE[0] = False
    check('kit edge (D136): off, a farm piece stands past a window edge cut through a house; on, none does and farms still stand',
          len(past(PE0['placed'])) > 0 and not past(PE1['placed']) and len(PE1['placed']) > 0,
          f"edge x {edge_x:.0f} m: off {len(past(PE0['placed']))} past of {len(PE0['placed'])}, on {len(past(PE1['placed']))} past of {len(PE1['placed'])}")
    check('farm yard: a piece lies on its ground (its origin within 0.3 m of the mean ground under it)',
          all(abs(r[3] - float(np.mean([g(px, py) for px, py in lgb._samples(lgb._piece_poly(r[0], r[1], r[2], r[4]))]))) < 0.3 for r in yard_rows))
    # settle(): a yard piece whose own ground fails goes alone; a farm that goes takes its yard
    import copy
    PS = copy.deepcopy(PY)
    y0_ = yard_rows[0]
    g_bump = lambda x_, y_: g(x_, y_) + (3.0 if (abs(x_ - y0_[1]) < 0.7 and abs(y_ - y0_[2]) < 0.7) else 0.0)   # noqa: E731
    gone = lgb.settle(PS, g_bump, log=lambda *_: None)
    check('farm yard settle: a yard piece on bad final ground goes alone, its farm stays',
          gone == [y0_[5]] and len(PS['placed']) == len(PY['placed']) - 1 and [s_['id'] for s_ in PS['sites']] == [s_['id'] for s_ in PY['sites']], str(gone))
    PS2 = copy.deepcopy(PY)
    farm_ = y0_[5].split(lgb.YARD_TAG)[0]
    house_ = next(r for r in PY['placed'] if r[5] == farm_)
    g_bump2 = lambda x_, y_: g(x_, y_) + (30.0 if (abs(x_ - house_[1]) < 1.5 and abs(y_ - house_[2]) < 1.5) else 0.0)   # noqa: E731
    gone2 = lgb.settle(PS2, g_bump2, log=lambda *_: None)
    check('farm yard settle: a farm that goes takes its yard with it',
          farm_ in gone2 and not [r for r in PS2['placed'] if r[5].split(lgb.YARD_TAG)[0] == farm_], str(gone2))
    # R-132 asset kits 11-29: a yard piece is judged on the coarse terrain too (settle coarse=); a house is not (its foundation)
    PC = copy.deepcopy(PY)
    gone_c0 = lgb.settle(PC, g, log=lambda *_: None, coarse=g)
    PC = copy.deepcopy(PY)
    g_low = lambda x_, y_: g(x_, y_) - (0.6 if (abs(x_ - y0_[1]) < 6 and abs(y_ - y0_[2]) < 6) else 0.0)   # noqa: E731
    gone_c1 = lgb.settle(PC, g, log=lambda *_: None, coarse=g_low)
    PC2 = copy.deepcopy(PY)
    g_high = lambda x_, y_: g(x_, y_) + (1.2 if (abs(x_ - y0_[1]) < 6 and abs(y_ - y0_[2]) < 6) else 0.0)   # noqa: E731
    gone_c2 = lgb.settle(PC2, g, log=lambda *_: None, coarse=g_high)
    PC3 = copy.deepcopy(PY)
    g_house = lambda x_, y_: g(x_, y_) - (0.6 if (abs(x_ - house_[1]) < 3 and abs(y_ - house_[2]) < 3) else 0.0)   # noqa: E731
    gone_c3 = [b_ for b_ in lgb.settle(PC3, g, log=lambda *_: None, coarse=g_house) if lgb.YARD_TAG not in b_]
    check('farm yard settle coarse=: the same coarse ground changes nothing; a yard piece 0.6 m over the coarse ground or 1.2 m in it '
          '(a 2.7 m rick: SEAT_BURY_SHARE) goes alone (S1c / S2c); a house over it stays (its foundation takes it)',
          gone_c0 == [] and y0_[5] in gone_c1 and not [b_ for b_ in gone_c1 if lgb.YARD_TAG not in b_] and y0_[5] in gone_c2
          and gone_c3 == [], f'{gone_c0} {gone_c1} {gone_c2} {gone_c3}')
    # D137 D: --yard-ground-agree 0.12: a yard piece where the grounds part by 0.2 m goes (off_ground passes it), at 0 it stays; 0.1 m
    g_part = lambda x_, y_: g(x_, y_) + (0.2 if (abs(x_ - y0_[1]) < 6 and abs(y_ - y0_[2]) < 6) else 0.0)   # noqa: E731
    g_near = lambda x_, y_: g(x_, y_) + (0.1 if (abs(x_ - y0_[1]) < 6 and abs(y_ - y0_[2]) < 6) else 0.0)   # noqa: E731
    PA = copy.deepcopy(PY)
    gone_a0 = lgb.settle(PA, g, log=lambda *_: None, coarse=g_part)
    lgb.YARD_AGREE[0] = 0.12
    try:
        PA = copy.deepcopy(PY)
        gone_a1 = lgb.settle(PA, g, log=lambda *_: None, coarse=g_part)
        PA = copy.deepcopy(PY)
        gone_a2 = lgb.settle(PA, g, log=lambda *_: None, coarse=g_near)
    finally:
        lgb.YARD_AGREE[0] = 0.0
    check('D137 D: --yard-ground-agree off: a yard piece on grounds 0.2 m apart stays; at 0.12 it goes alone (its farm stays); '
          '0.1 m apart it stays', gone_a0 == [] and y0_[5] in gone_a1 and not [b_ for b_ in gone_a1 if lgb.YARD_TAG not in b_]
          and gone_a2 == [] and lgb.grounds_part([1.0] * 4, [1.2] * 4, 0.12) and not lgb.grounds_part([1.0] * 4, [1.2] * 4, 0.0),
          f'{gone_a0} {gone_a1} {gone_a2}')
    check('both grounds: yard pieces and vine bays are judged on the coarse ground, a house not',
          lgb.both_grounds('bd_cart_c', 'farmstead_1#yard4') and lgb.both_grounds('vineyard_a2', 'vine_1_2') and lgb.both_grounds('vineyard_end', 'vine_1_3')
          and not lgb.both_grounds('european_village_house_a', 'farmstead_1'))
    check('off_ground: floats over SEAT_FLOAT on more than SEAT_FLOAT_SHARE of either ground (the S1 line), or its mean depth over '
          'SEAT_BURY_SHARE of its height (the S2 line), a little inside them',
          lgb.off_ground(10.0, [10.0] * 10, [10.0] * 10) is None and lgb.off_ground(10.0, [10.0] * 10, [9.6] * 3 + [10.0] * 7) == 'floats over the coarse ground'
          and lgb.off_ground(10.0, [10.0] * 10, [9.6] * 2 + [10.0] * 8) is None and lgb.off_ground(10.0, [10.4] + [10.0] * 9, [10.0] * 10) is None
          and lgb.off_ground(10.0, [10.5] * 10, [10.0] * 10, 1.0) == 'in the fine ground' and lgb.off_ground(10.0, [10.5] * 10, [10.0] * 10, 1.66) is None)
    _near = lgb._prop_index([(100.0, 100.0, 3.5), (40.0, 40.0, 1.5)])
    _hut = lgb._piece_poly('hut_b', 104.0, 100.0, 0.0)
    check('pieces props=: a piece within a countryside prop\'s disc + PROP_GAP is refused (an olive at 4 m from a hut), one 20 m off is not',
          _near(_hut) and not _near(lgb._piece_poly('hut_b', 124.0, 100.0, 0.0)) and not lgb._prop_index([])(_hut))
    check('a manure heap sinks SINK_OF 0.03 m, not LIE_SINK (sunk 0.12 m 52 % of its flat dome is under the ground: S2)',
          abs(lgb._seat('bd_manure_a', [5.0] * 5)[0] - 4.97) < 1e-9 and abs(lgb._seat('bd_wood_heap_a', [5.0] * 5)[0] - (5.0 - lgb.LIE_SINK)) < 1e-9)
    # --land-growth-farm-variety (R-138): each farm assembled by farm_variety.farm; off is as before (P above)
    import farm_variety as fv
    lgb.FARM_VARIETY[0] = True
    lgb.FARM_YARD[0] = True
    try:
        PV = lgb.pieces(run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT) | fv.all_prefabs(), log=lambda *_: None)
        PV2 = lgb.pieces(run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT) | fv.all_prefabs(), log=lambda *_: None)
    finally:
        lgb.FARM_VARIETY[0] = False
        lgb.FARM_YARD[0] = False
    farms_v = [s_ for s_ in PV['sites'] if s_['kit'] in ('farmstead', 'cottage')]
    by_site = {}
    for r in PV['placed']:
        by_site.setdefault(r[5].split(lgb.YARD_TAG)[0], []).append(lgb._base(r[0]))
    sig_v = {s_['id']: tuple(sorted(by_site[s_['id']])) for s_ in farms_v}
    sig_0 = {}
    for r in PY['placed']:
        sig_0.setdefault(r[5].split(lgb.YARD_TAG)[0], []).append(lgb._base(r[0]))
    n0 = len({tuple(sorted(v)) for k, v in sig_0.items() if k in sig_v})
    check('farm variety: the same run gives the same farms', PV['placed'] == PV2['placed'])
    check('farm variety: farms placed, each with a house of the rule first', len(farms_v) >= 4 and all(lgb._base(by_site[s_['id']][0]) in fv.all_houses() for s_ in farms_v),
          f"{len(farms_v)} farms; {len(P['sites'])} sites with the flag off")
    check('farm variety: more different farms than without it', len(set(sig_v.values())) > n0, f'{len(set(sig_v.values()))} different of {len(sig_v)}; {n0} without')
    cult_v = {s_['id']: s_.get('culture') for s_ in farms_v}
    check("farm variety: a farm's house is of its people's culture", all(lgb._base(by_site[i][0]) in {h for v in fv.HOUSES[c if c in fv.HOUSES else 'vlandia'].values() for h in v}
                                                                          for i, c in cult_v.items()), str(sorted(set(cult_v.values()), key=str)))
    polys_v = [lgb._piece_poly(pf, x, y, yaw) for pf, x, y, z, yaw, _ in PV['placed']]
    over_v = sum(1 for a_ in range(len(polys_v)) for b_ in range(a_ + 1, len(polys_v)) if (nob._dist(polys_v[a_], polys_v[b_]) < 0.3).any())
    gap_v = min(float((np.hypot(*(lgb._samples(lgb._piece_poly(pf, x, y, yaw))[:, None, :] - np.asarray(sg['pts'])[None]).transpose(2, 0, 1))
                       - roads.TIERS[sg['tier']]['half']).min()) for pf, x, y, z, yaw, _ in PV['placed'] for sg in major + minor)
    check('farm variety: no piece in another; ROAD_GAP clear of the ways; one obstacle and one yard disc a piece',
          over_v == 0 and gap_v >= lgb.ROAD_GAP - 0.05 and len(PV['obs']) == len(PV['placed']) == len(PV['yards']), f'{over_v} overlaps, closest way {gap_v:.1f} m')
    fall_v = [(max(zs_) - min(zs_), -lgb._foot(r[0])[1]) for r, zs_ in ((r, [g(px, py) for px, py in lgb._samples(lgb._piece_poly(r[0], r[1], r[2], r[4]))])
                                                                      for r in PV['placed'] if not lgb._lies(r[0]))]
    check('farm variety: a building stands on ground that falls less than its foundation, 2.5 m at most', all(f_ <= z_ and z_ <= 2.5 + 1e-6 for f_, z_ in fall_v),
          f'steepest {max(f_ for f_, _ in fall_v):.2f} m')
    xml = lgb.pieces_xml(P, g, log=lambda *_: None)
    check('pieces xml: one static group, every piece by prefab', xml.startswith('<game_entity name="cwe_lg_farms"') and
          xml.count('<game_entity prefab=') == len(P['placed']) and 'european_village_house_a' in xml)
    # --land-growth-pieces-inline (D056 step 3): each piece its prefab's own entity, nested references inlined, a root with its own
    # transform kept as a reference; the same entities otherwise; off, the xml unchanged
    import xml.etree.ElementTree as ET
    defs_ = {e.get('name'): e for e in ET.fromstring(
        '<prefabs>'
        '<game_entity name="european_village_house_a" old_prefab_name="" occlusion_body_name="bo_occ_h"><transform position="0.000, 0.000, '
        '0.000" rotation_euler="0.000, 0.000, 0.000"/><physics shape="bo_h" mass="1.000"/><components><meta_mesh_component name="h"/>'
        '</components><children><game_entity prefab="hut_c"><transform position="1.000, 2.000, 0.000" rotation_euler="0.000, 0.000, '
        '0.500"/></game_entity><game_entity name="smoke"><transform position="0.000, 0.000, 6.000"/><components><particle_system_instanced '
        'name="psys"/></components></game_entity></children></game_entity>'
        '<game_entity name="hut_a" old_prefab_name=""><physics shape="bo_hut_a" override_material="wood" mass="1.000"/><components>'
        '<meta_mesh_component name="hut_a"/></components></game_entity>'
        '<game_entity name="hut_b" old_prefab_name=""><transform position="0.000, 0.000, 0.500" rotation_euler="0.000, 0.000, 0.000"/>'
        '<components><meta_mesh_component name="hut_b"/></components></game_entity>'
        '<game_entity name="hut_c" old_prefab_name=""><transform position="0.000, 0.000, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
        '<components><meta_mesh_component name="hut_c"/></components></game_entity>'
        '</prefabs>')}
    xml_off = lgb.pieces_xml(P, g, log=lambda *_: None)
    lines_ = []
    lgb.INLINE[0] = defs_
    try:
        xml_in = lgb.pieces_xml(P, g, log=lines_.append)
    finally:
        lgb.INLINE[0] = None
    refs_, n_in, bad_ = lgb.inline_check(xml_in, defs_)
    kinds_p = collections.Counter(lgb._base(r_[0]) for r_ in P['placed'])
    root_in = ET.fromstring(xml_in)
    pos_ok = all(ch.find('transform').get('position') == f'{x:.3f}, {y:.3f}, ' + ch.find('transform').get('position').split(', ')[2]
                 and ch.find('transform').get('rotation_euler') == f'0.000, 0.000, {yaw:.6f}'
                 for ch, (pf, x, y, z, yaw, _) in zip(root_in.find('children'), P['placed']))
    check('pieces inline: each piece its prefab\'s own entity (nested hut_c inlined, the smoke child kept), placed as the reference was; a '
          'root with a transform of its own (hut_b) kept a reference; off, the xml as before',
          refs_ == kinds_p['hut_b'] and n_in == len(P['placed']) - kinds_p['hut_b'] and bad_ == 0 and pos_ok
          and xml_in.count('name="smoke"') == kinds_p['european_village_house_a'] and xml_in.count('name="hut_c"') >= kinds_p['european_village_house_a']
          and xml_off == lgb.pieces_xml(P, g, log=lambda *_: None) and xml_off.count('prefab=') == len(P['placed'])
          and 'inline (--land-growth-pieces-inline)' in lines_[0],
          f'{n_in} inline, {refs_} references; {lines_[0][-90:]}')
    # the proof catches a changed piece
    bad2_ = lgb.inline_check(xml_in.replace('shape="bo_h"', 'shape="bo_x"', 1), defs_)[2]
    bad3_ = lgb.inline_check(xml_in.replace('position="0.000, 0.000, 6.000"', 'position="0.000, 0.000, 7.000"', 1), defs_)[2]
    check('pieces inline: the check finds an entity that differs from its prefab (its physics, a nested child\'s transform)',
          bad2_ == 1 and bad3_ == 1 and kinds_p['european_village_house_a'] > 0, f'{bad2_} {bad3_}')
    M_ = 'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules'
    if os.path.isdir(os.path.join(M_, 'Native', 'Prefabs')):
        real_ = lgb.prefab_defs(M_)
        lgb.INLINE[0] = real_
        try:
            xml_r = lgb.pieces_xml(P, g, log=lambda *_: None)
        finally:
            lgb.INLINE[0] = None
        rr_ = lgb.inline_check(xml_r, real_)
        check("pieces inline on the game's own prefab files: every farm piece inline, none differs from its definition",
              rr_[0] == 0 and rr_[1] == len(P['placed']) and rr_[2] == 0, str(rr_))
    # --land-growth-deserted: the run's deserted houses as what is left of them, by cause, culture and age
    rd = json.load(open(os.path.join(td, 'land_growth.json')))
    rd['features'] = rd['features'] + [dict(kind='deserted', x=640.0, y=700.0, of='village_V', cause_code='holder', changed=200.0, fate='deserted'),
                                       dict(kind='deserted', x=860.0, y=860.0, of='village_B', cause_code='cottager', changed=280.0, fate='deserted')]
    rd['seeds'] = rd['seeds'] + [dict(id='village_V', kind='village', culture='vlandia', x=0.0, y=0.0, alive=True),
                                 dict(id='village_B', kind='village', culture='battania', x=0.0, y=0.0, alive=True)]
    json.dump(rd, open(os.path.join(td, 'land_growth.json'), 'w'), default=float)
    run3 = dict(run2, feats=rd['features'])
    PN = lgb.pieces(run3, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    check('deserted: off, no deserted site (the flag alone decides)', not any(s_['id'].startswith('deserted') for s_ in PN['sites']))
    lgb.DESERTED[0] = True
    try:
        PD = lgb.pieces(run3, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    finally:
        lgb.DESERTED[0] = False
    ds = {s_['id']: s_ for s_ in PD['sites'] if s_['id'].startswith('deserted')}
    kits_ = sorted(s_['kit'] for s_ in ds.values())
    check("deserted: each by its own cause, culture and age (a Vlandian holder's left 100 years ago, a Battanian cottager's 20)",
          kits_ == ['deserted_cottager_battania_young', 'deserted_holder_vlandia_old'], f'{kits_}; {PD["counts"]}')
    old = [r for r in PD['placed'] if r[5] in ds and ds[r[5]]['kit'].endswith('_old')]
    young = [r for r in PD['placed'] if r[5] in ds and ds[r[5]]['kit'].endswith('_young')]
    tall = {'stone_pile_a': 0.52, 'stone_pile_b': 0.30, 'stone_pile_green_a': 0.39, 'stone_pile_green_b': 0.47,
            'ruinous_battania_castle_stone_heap_a': 0.76, 'ruinous_battania_castle_stone_heap_b': 2.12}   # the meshdump's top over the origin
    hi = max(tall[lgb._base(r[0])] * lgb._scale(r[0]) for r in old if lgb._base(r[0]) in tall)
    check('deserted: an old one is low: footings and a stub under 1.5 m, no fallen gable; a young one has its gable heap',
          old and hi < 1.5 and not any('stone_heap_b' in r[0] for r in old) and any('stone_heap_b' in r[0] for r in young), f'old top {hi:.2f} m')
    check('deserted: elder and bramble in and by it, a lone tree by the holder\'s, none burned',
          any(r[0].startswith('shrub_') for r in old) and any(r[0].startswith('flora_tree_') for r in old)
          and not any('burned' in r[0] for r in PD['placed']))
    r0 = next(r for r in old if r[0].startswith('stone_pile_a'))
    zs0 = [g(px, py) for px, py in lgb._samples(lgb._piece_poly(r0[0], r0[1], r0[2], r0[4]))]
    check('deserted: rubble lies at its mean ground, a little sunk (not on its highest point)', abs(r0[3] - (np.mean(zs0) - lgb.LIE_SINK * lgb._scale(r0[0]))) < 1e-6)
    lgb.DESERTED[0] = lgb.DESERTED_BARE[0] = True
    try:
        PB = lgb.pieces(run3, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
    finally:
        lgb.DESERTED[0] = lgb.DESERTED_BARE[0] = False
    bare = [r for r in PB['placed'] if r[5].startswith('deserted')]
    check('deserted, bare: the same ruins, stones only (no shrub, no tree)', bare and not any(lgb._base(r[0]).startswith(lgb.GROWTH) for r in bare)
          and {r[5] for r in bare} == {r[5] for r in PD['placed'] if r[5].startswith('deserted')}, f'{len(bare)} pieces')
    xd = lgb.pieces_xml(PD, g, log=lambda *_: None)
    check('deserted xml: the base prefab with its scale, an unscaled piece without one', 'prefab="stone_pile_a"' in xd and 'scale="0.750, 0.750, 0.750"' in xd
          and '@' not in xd and xd.count('scale=') == sum(1 for r in PD['placed'] if '@' in r[0]))
    # settle: the final ground (fine heights) drops 4 m under one site's hut: that site goes whole, the others stay
    import copy
    Q = copy.deepcopy(P)
    hut = next(r for r in Q['placed'] if r[0] != lgb.KITS_HOUSE)
    hx, hy, hsite = hut[1], hut[2], hut[5]

    def g_fine(x, y):
        return g(x, y) - (4.0 if (x - hx) ** 2 + (y - hy) ** 2 < 2.0 ** 2 else 0.0)
    gone = lgb.settle(Q, g_fine, log=lambda *_: None)
    deep = []
    lgb.pieces_xml(Q, g_fine, log=deep.append)
    check('settle: a site with a fall deeper than a foundation on the final ground left out whole, the rest kept, cuts and '
          'yards with them', gone == [hsite] and not any(r[5] == hsite for r in Q['placed'])
          and len(Q['placed']) == len(P['placed']) - sum(r[5] == hsite for r in P['placed']) == len(Q['obs']) == len(Q['yards'])
          and len(Q['sites']) == len(P['sites']) - 1 and lgb.settle(copy.deepcopy(P), g, log=lambda *_: None) == []
          and '; 0 with a fall' in deep[0], f'{gone}; {deep}')
    # the navmesh: a grid over the window, the pieces cut (nav_obstacles.plan + bake): every piece cut, no face over a piece,
    # no edge with three faces, triangles and quads only, one piece
    nq, nres = 32.0, int(n * sp // 32.0)
    gx = np.arange(nres + 1) * nq
    NH = np.array([[g(x, y) for x in gx] for y in gx])
    kept = grid_mesh.GridMesh.kept_quads(NH, nq, np.ones((nres, nres), bool))
    ko = nob.keep_out_mask(nres, nq, towns, CX0, CY0)
    A, F, skipped = nob.plan(P['obs'], nq, kept, ko)
    navm = grid_mesh.GridMesh.build(NH, nq, walkable=nob.removed_mask(nres, A, F))
    n0 = len(navm.faces)
    nob.bake(navm, A, F, P['obs'], NH, nq, lambda ij: navm.vertex_at(*ij), navm.edge_between, navm.edge_face_counts(),
             settlement_nav._add_face, log=lambda *_: None)
    faces, V = list(navm.faces), np.array(list(navm.vertices))
    use = collections.Counter(e for f in faces for e in f['edges'])
    covered = 0
    for o in P['obs']:
        cx_, cy_ = o.poly.mean(0)
        for f in faces[n0:]:
            p = V[f['verts']][:, :2]
            d = np.roll(p, -1, 0) - p
            if ((d[:, 0] * (cy_ - p[:, 1]) - d[:, 1] * (cx_ - p[:, 0])) >= 0).all():
                covered += 1
                break
    by_edge = collections.defaultdict(list)
    for fi, f in enumerate(faces):
        for e in f['edges']:
            by_edge[e].append(fi)
    seen, stack = {n0}, [n0]
    while stack:
        fi = stack.pop()
        for e in faces[fi]['edges']:
            for fj in by_edge[e]:
                if fj not in seen:
                    seen.add(fj); stack.append(fj)
    check('navmesh: every piece cut, no face over one, at most two faces an edge, 3-4 corners, one piece',
          not skipped and len(faces) > n0 and covered == 0 and max(use.values()) <= 2 and all(3 <= len(f['verts']) <= 4 for f in faces)
          and len(seen) == len(faces), f'{len(faces) - n0} new faces, {len(A)} quads rebuilt, skipped {dict(skipped)}, '
          f'{len(faces) - len(seen)} faces apart')
    # the painter: no trees and no crop in a yard
    cov5 = np.zeros((len(roles), res, res), np.float32)
    cov5[s['trees_broadleaf']] = 1.0
    o5 = lgb.paint(cov5, s, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, pieces=P['yards']))
    yd = np.zeros((res, res), bool)
    for px, py, pr in P['yards']:
        yd |= (X - px) ** 2 + (Y - py) ** 2 < pr * pr
    check('painter: the yards have no trees, no crop, trodden soil and grass', o5['yard'] > 0 and cov5[s['trees_broadleaf']][yd].max() == 0
          and cov5[s['dry_grass']][yd].max() == 0 and np.allclose(cov5[s['base_soil']][yd], 0.6), f"{o5['yard']} yard pixels")
    # hero-spot verges (map metres): an anchor in the middle of a field furlong -- no crop within VERGE m, grass there (trodden
    # soil in the middle), the headland's tall grass where the strips end, the crop again past the headland
    fy, fx = np.nonzero(field[60:240, 60:240])
    ax, ay = float(X[60 + fy[len(fy) // 2], 60 + fx[len(fx) // 2]]), float(Y[60 + fy[len(fy) // 2], 60 + fx[len(fx) // 2]])
    cov6 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov6[s2['grass_flat']] = 0.6
    o6 = lgb.paint(cov6, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, verges=[(ax, ay)]))
    d6 = np.hypot(X - ax, Y - ay)
    inner = d6 < lgf.VERGE
    ring = field & (d6 > lgf.VERGE + 2 * lgf.VERGE_JITTER + lgf.HEADLAND + 2) & (d6 < 120)
    check('hero verge: no crop within VERGE m of the anchor, grass there (soil in its middle), a headland of tall grass, crop past it',
          o6['verge'] > 0 and o6['headland'] > 0 and cov6[s2['field_wheat']][inner].max() == 0 and cov6[s2['dry_grass']][inner].max() == 0
          and (cov6[s2['short_grass']][inner] >= 0.65).all() and (cov6[s2['base_soil']][d6 < 5] > 0.3).all()
          and (cov6[s2['meadow_grass']][(d6 > lgf.VERGE + lgf.VERGE_JITTER) & (d6 < lgf.VERGE + lgf.VERGE_JITTER + lgf.HEADLAND) & field] > 0.5).mean() > 0.9
          and ((cov6[s2['field_wheat']][ring] > 0.5) | (cov6[s2['meadow_grass']][ring] > 0.5) | (cov6[s2['base_soil']][ring] > 0.5)).mean() > 0.95,
          f"anchor {ax - CX0:.0f},{ay - CY0:.0f}: {o6['verge']} verge, {o6['headland']} headland pixels")
    # R-121 hero yards (map metres, x y r): short grass, no strips, no trees, whatever the land use under them
    cov7 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov7[s2['grass_flat']] = 0.6; cov7[s2['trees_broadleaf']] = 1.0
    hy = [(ax, ay, 20.0), (CX0 + 300.0, CY0 + 600.0, 15.0)]          # one in a field, one on the village's own ground
    o7 = lgb.paint(cov7, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, hero_yards=hy))
    m7 = lgf.discs(X, Y, hy[:1])
    own7 = lgf.discs(X, Y, hy[1:]) & (luv == lg.LU.index('own_ground'))
    check('hero yards: short grass, no strips, no trees; own ground left as it was',
          o7['hero_yard'] > 0 and cov7[s2['trees_broadleaf']][m7].max() == 0 and cov7[s2['field_wheat']][m7].max() == 0
          and cov7[s2['dry_grass']][m7].max() == 0 and (cov7[s2['short_grass']][m7] == 1).all()
          and (not own7.any() or np.allclose(cov7[s2['trees_broadleaf']][own7], 1.0)), f"{o7['hero_yard']} yard pixels")
    # --land-growth-garths: a garth's size from its own household; one garth a dwelling site and a wild-built place, a kitchen garden a
    # dwelling, a path from the garth's edge to the nearest way; painted: no crop or tree in garth, garden or path, grass and soil there,
    # the crop again past them, and no pasture on them (no flock grazes a garth)
    check('garths: sized from the household (a holder 0.6 ha 1400 m2, an inn 15 drinkers and 2.6 lodgers 1665 m2, capped)',
          abs(lgb.garth_area(dict(kind='farmstead', claim_ha=0.6)) - 1400.0) < 1e-6
          and abs(lgb.garth_area(dict(kind='inn', drinkers=15.0, lodgers=2.6)) - 1665.0) < 1e-6
          and lgb.garth_area(dict(kind='inn', drinkers=500.0, lodgers=40.0)) == lgb.GARTH_MAX
          and lgb.garth_area(dict(kind='mill', homes=100)) == lgb.GARTH_BASE['mill'] + 200.0)
    feats_ = json.load(open(os.path.join(run2['dir'], 'land_growth.json')))['features']
    dw_ = [s_ for s_ in P['sites'] if s_['kit'] in lgb.DWELLINGS]
    gx_, gy_ = ax - CX0, ay - CY0                                     # a wild-built place of the run's first feature id, in the field
    import land_growth_places as lgpl_
    pid_ = lgpl_.ids(feats_)[0]
    seg_ = [dict(pts=[(gx_ - 200.0, gy_ + 60.0), (gx_ + 200.0, gy_ + 60.0)], tier=3)]
    G = lgb.garths(run2['dir'], P['sites'], [(pid_, (gx_, gy_))], seg_, CX0, CY0)
    gw_ = G['garths'][-1]
    pw_ = [p_ for p_ in G['paths'] if abs(p_[0] - (ax + 0.0)) < 40 and abs(p_[1] - ay) < 40]
    check('garths: one a dwelling site and a wild-built place, a kitchen garden a dwelling, the place\'s path from its garth to the way',
          len(G['garths']) == len(dw_) + 1 and len(G['gardens']) == len(dw_) + (feats_[0]['kind'] in lgb.DWELLINGS)
          and abs(gw_[0] - ax) < 1e-6 and abs(gw_[1] - ay) < 1e-6 and len(pw_) == 1 and abs(pw_[0][3] - (ay + 60.0)) < 1e-6
          and abs(pw_[0][2] - ax) <= 4.0, f"{len(G['garths'])} garths, {len(G['gardens'])} gardens, {len(G['paths'])} paths")
    cov9 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov9[s2['grass_flat']] = 0.6; cov9[s2['trees_broadleaf']] = 1.0
    cfg9 = dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, garths=[(ax, ay, 18.0, 'inn')], gardens=[(ax - 30.0, ay, 8.0)],
                paths=[(ax, ay + 14.0, ax, ay + 60.0, lgb.PATH_HALF)])
    o9 = lgb.paint(cov9, s2, X, Y, np.ones((res, res), bool), cfg9)
    own_ = (luv == lg.LU.index('own_ground')) | (luv == lg.LU.index('water'))
    g9 = lgf.discs(X, Y, [(ax, ay, 18.0)]) & ~own_
    p9 = lgb.paths_mask(X, Y, cfg9['paths']) & ~own_
    crop9 = (cov9[s2['field_wheat']] > 0.5) | (cov9[s2['dry_grass']] > 0.5)
    far9 = field & (np.hypot(X - ax, Y - ay) > 40) & (np.hypot(X - ax, Y - ay) < 120) & ~lgb.paths_mask(X, Y, [(ax, ay + 14.0, ax, ay + 60.0, 3.0)])
    q9 = lgb.masks(X, Y, np.ones((res, res), bool), cfg9)
    check('garths painted: no crop or tree in garth or path, grass and soil there, crop past them, no pasture on them',
          o9['garth'] > 0 and o9['path'] > 0 and o9['kitchen_garden'] >= 0 and not crop9[g9 | p9].any()
          and cov9[s2['trees_broadleaf']][g9 | p9].max() == 0 and np.allclose(cov9[s2['short_grass']][g9 & ~p9], 0.75)
          and np.allclose(cov9[s2['base_soil']][p9], 0.6) and crop9[far9].any()
          and not (q9['past'] & (q9['garth'] | q9['path'])).any() and not (q9['field'] & (q9['garth'] | q9['path'])).any(),
          f"{o9['garth']} garth, {o9['kitchen_garden']} garden, {o9['path']} path pixels")
    # D059 road verges (with the garths): no crop within a way's half width + ROAD_VERGE of its centre line, grass there; the crop
    # again past it; the reach by tier (T1 5.0, T2 3.5, T3 2.9 m); the grid cut and the point test agree
    rv_ = lgb.road_verges([dict(pts=[(0.0, 0.0), (10.0, 0.0)], tier=1), dict(pts=[(0.0, 0.0), (10.0, 0.0)], tier=2),
                           dict(pts=[(0.0, 0.0), (10.0, 0.0), (20.0, 5.0)], tier=3), dict(pts=[(0.0, 0.0), (1.0, 0.0)], tier=3, half=0.5)], CX0, CY0)
    check('road verges: reach by tier from the centre line (T1 5.0, T2 3.5, T3 2.9 m, a segment\'s own half kept), map metres',
          [round(r_[4], 2) for r_ in rv_] == [5.0, 3.5, 2.9, 2.9, 2.0] and rv_[0][:4] == (CX0, CY0, CX0 + 10.0, CY0))
    segv_ = [(ax - 150.0, ay + 3.0, ax + 150.0, ay - 4.0, 2.9)]
    cov11 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov11[s2['grass_flat']] = 0.6
    o11 = lgb.paint(cov11, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, road_verges=segv_))
    near11 = lgb.reach_mask(X, Y, segv_)
    crop11 = (cov11[s2['field_wheat']] > 0.5) | (cov11[s2['dry_grass']] > 0.5)
    band11 = field & ~lgb.reach_mask(X, Y, [segv_[0][:4] + (8.0,)]) & lgb.reach_mask(X, Y, [segv_[0][:4] + (40.0,)])
    pts11 = np.stack([X[::7, ::7].ravel(), Y[::7, ::7].ravel()])
    check('road verges painted: no crop within the reach of the way, grass there, crop past it; grid and points agree',
          o11['road_verge'] > 0 and not crop11[near11].any() and (cov11[s2['short_grass']][near11 & field] == 0.6).all()
          and crop11[band11].mean() > 0.5
          and (lgb.reach_mask(pts11[0], pts11[1], segv_) == near11[::7, ::7].ravel()).all(), f"{o11['road_verge']} verge pixels")
    # --land-growth-verge-texel (R-89 11-24): on each texel's whole square -- no crop texel whose square reaches the reach (its centre
    # within reach + half the diagonal), the crop again past it; off as before
    cov11t = np.zeros((len(roles) + 1, res, res), np.float32)
    cov11t[s2['grass_flat']] = 0.6
    lgb.paint(cov11t, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, road_verges=segv_, verge_texel=True))
    cell11 = float(X[0, 1] - X[0, 0])
    near11t = lgb.reach_mask(X, Y, segv_, grow=cell11 / np.sqrt(2.0))
    crop11t = (cov11t[s2['field_wheat']] > 0.5) | (cov11t[s2['dry_grass']] > 0.5)
    band11t = field & ~lgb.reach_mask(X, Y, [segv_[0][:4] + (8.0 + cell11,)]) & lgb.reach_mask(X, Y, [segv_[0][:4] + (40.0,)])
    check('road verges on the whole texel: no crop texel within reach + half its diagonal, crop past it, wider than on the centres',
          not crop11t[near11t].any() and crop11t[band11t].mean() > 0.5 and (near11t & field).sum() > (near11 & field).sum()
          and lgb.reach_mask(np.array([0.0]), np.array([3.0]), [(-5.0, 0.0, 5.0, 0.0, 2.9)], grow=0.5)[0]
          and not lgb.reach_mask(np.array([0.0]), np.array([3.5]), [(-5.0, 0.0, 5.0, 0.0, 2.9)], grow=0.5)[0],
          f'texel {cell11:.2f} m; {int((near11t & field).sum())} verge field pixels against {int((near11 & field).sum())}')
    # --land-growth-olives: the run's olive ground (crop code 2 on arable or garden land) a grove -- no strips, grazed short, the dry
    # trees on bands every GROVE_ROW m across the furlong's strip angle; no pasture there; a run without the crop raster paints none
    lu_ = np.asarray(run['lu'])
    crop_ = np.zeros(lu_.shape, np.int8)
    crop_[np.isin(lu_, [lg.LU.index('arable'), lg.LU.index('garden')])] = lgb.OLIVE_CODE
    crop_[:, : lu_.shape[1] // 2] = 0                                 # olives on the east half only
    cp_ = os.path.join(run['dir'], 'land_growth_crop.npy')
    np.save(cp_, crop_)
    try:
        lgb._CACHE.clear()
        cov10 = np.zeros((len(roles) + 1, res, res), np.float32)
        cov10[s2['grass_flat']] = 0.6
        cfg10 = dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, olives=True)
        o10 = lgb.paint(cov10, s2, X, Y, np.ones((res, res), bool), cfg10)
        q10 = lgb.masks(X, Y, np.ones((res, res), bool), cfg10)
        ol_ = q10['olive']
        crop10 = (cov10[s2['field_wheat']] > 0.5) | (cov10[s2['dry_grass']] > 0.5)
        rows_ = lgb.grove_rows(q10['wx'], q10['wy'], q10['tab'], q10['idx'])
        west_ = (X - CX0) < (lu_.shape[1] // 2 - 1) * sp
        check('olives: the olive ground a grove (no strips, short grass, dry trees on the rows only), none on the west half, no pasture on it',
              o10['olive'] > 0 and not crop10[ol_].any() and (cov10[s2['short_grass']][ol_] == 1).all()
              and (cov10[s2['trees_dry']][ol_ & rows_] == 1).all() and cov10[s2['trees_dry']][ol_ & ~rows_].max() == 0
              and 0.2 < rows_[ol_].mean() < 0.4 and not ol_[west_].any() and not (q10['past'] & ol_).any()
              and not (q10['field'] & ol_).any(), f"{o10['olive']} grove pixels, {rows_[ol_].mean():.2f} under the rows")
        # the painter stands the olive rows again after the tile-tree overlay (rm89vc1 11-24: --stamp-all --tile-trees cleared them)
        cov10k = np.zeros((len(roles) + 1, res, res), np.float32)
        cov10k[s2['grass_flat']] = 0.6
        keep10 = {}
        lgb.paint(cov10k, s2, X, Y, np.ones((res, res), bool), cfg10, keep=keep10)
        kt10 = dict(keep10.get('trees', ()))
        cov10k[s2['trees_dry']] *= 0                                   # the overlay
        for r_, m_ in keep10['trees']:
            cov10k[s2[r_]][m_] = 1.0
        check('olives: the rows kept for the painter (keep[trees]) are the trees_dry it stood, so the overlay can\'t take them',
              set(kt10) == {'trees_dry'} and np.array_equal(kt10['trees_dry'], ol_ & rows_)
              and np.array_equal(cov10k, cov10), f"{int(kt10.get('trees_dry', np.zeros(1)).sum())} row pixels kept")
    finally:
        os.remove(cp_)
        lgb._CACHE.clear()
    q10b = lgb.masks(X, Y, np.ones((res, res), bool), cfg10)
    check('olives: a run without its crop raster has no grove', not q10b['olive'].any())
    # --land-growth-vines: the run's vine ground (crop code 1) in rows of hoed soil every VINE_ROW m, grass between, no strips, no pasture;
    # --land-growth-vine-plots: vineyard bays on those rows nearest the ways, within the instance budget
    crop_[crop_ == lgb.OLIVE_CODE] = lgb.VINE_CODE
    np.save(cp_, crop_)
    try:
        lgb._CACHE.clear()
        cov12 = np.zeros((len(roles) + 1, res, res), np.float32)
        cov12[s2['grass_flat']] = 0.6
        cfg12 = dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, vines=True)
        o12 = lgb.paint(cov12, s2, X, Y, np.ones((res, res), bool), cfg12)
        q12 = lgb.masks(X, Y, np.ones((res, res), bool), cfg12)
        vn_ = q12['vine']
        crop12 = (cov12[s2['field_wheat']] > 0.5) | (cov12[s2['dry_grass']] > 0.5)
        rows12 = lgb.grove_rows(q12['wx'], q12['wy'], q12['tab'], q12['idx'], lgb.VINE_ROW, lgb.VINE_BAND)
        check('vines: the vine ground in rows (hoed soil on the bands, short and tall grass between), no strips, none on the west half, '
              'no pasture on it, no olive', o12['vine'] > 0 and not crop12[vn_].any() and (cov12[s2['base_soil']][vn_ & rows12] == 0.65).all()
              and (cov12[s2['short_grass']][vn_ & ~rows12] == 0.6).all() and (cov12[s2['meadow_grass']][vn_ & ~rows12] == 0.4).all()
              and 0.3 < rows12[vn_].mean() < 0.5 and not vn_[west_].any() and not (q12['past'] & vn_).any() and not (q12['field'] & vn_).any()
              and not q12['olive'].any(), f"{o12['vine']} vine pixels, {rows12[vn_].mean():.2f} under the rows")
        # --land-growth-vine-ground (D063): the vine ground hoed bare, earth with flat grass texture, no flora role on it
        cov12g = np.zeros((len(roles) + 1, res, res), np.float32)
        cov12g[s2['grass_flat']] = 0.6
        lgb.paint(cov12g, s2, X, Y, np.ones((res, res), bool), dict(cfg12, vine_ground=True))
        flora12 = [s2[r_] for r_ in ('base_soil', 'short_grass', 'meadow_grass', 'dry_grass', 'forest_floor', 'field_wheat') if r_ in s2]
        check('vine ground: earth and flat grass texture only (no flora role: no tufts, shrubs or wheat), the rest of the land as before',
              (cov12g[s2['earth_steppe']][vn_] == lgb.VINE_EARTH).all() and np.allclose(cov12g[s2['grass_flat']][vn_], 1.0 - lgb.VINE_EARTH)
              and all((cov12g[k_][vn_] == 0).all() for k_ in flora12) and (cov12g[:, ~vn_] == cov12[:, ~vn_]).all(),
              f"{int(vn_.sum())} vine pixels")
        # --land-growth-vine-plot-ground (D063, fb2 11-25): a bay's bed off the vine ground (the west half has none) is vine ground too
        wi_, wj_ = np.argwhere(west_)[len(np.argwhere(west_)) // 2]
        bed12 = [(float(X[wi_, wj_]), float(Y[wi_, wj_]), 3.0 * float(X[0, 1] - X[0, 0]))]
        bm12 = lgf.discs(X, Y, bed12)
        q12b = lgb.masks(X, Y, np.ones((res, res), bool), dict(cfg12, vine_beds=bed12))
        cov12b = np.zeros((len(roles) + 1, res, res), np.float32)
        cov12b[s2['grass_flat']] = 0.6
        lgb.paint(cov12b, s2, X, Y, np.ones((res, res), bool), dict(cfg12, vine_ground=True, vine_beds=bed12))
        own12 = np.isin(q12b['c'], [lgb.LU.index('own_ground'), lgb.LU.index('water')]) if 'c' in q12b else np.zeros_like(bm12)
        check('vine plot ground: a bay\'s bed off the vine ground is vine ground (earth, no field, no olive), the vine ground '
              'elsewhere as before', bm12.any() and (q12b['vine'] == (vn_ | (bm12 & ~own12))).all() and not (q12b['field'] & bm12).any()
              and (cov12b[s2['earth_steppe']][bm12 & ~own12] == lgb.VINE_EARTH).all()
              and (cov12b[:, ~(bm12 | vn_)] == cov12[:, ~(bm12 | vn_)]).all()
              and lgb.vine_beds(dict(placed=[('vineyard_a1', 1.0, 2.0, 0.0, 0.0, 'vine_0_0'), ('house', 5.0, 5.0, 0.0, 0.0, 'lg_house_1')]),
                                10.0, 20.0) == [(11.0, 22.0, lgb.VINE_BED_R)],
              f"{int(bm12.sum())} bed pixels")
        q12o = lgb.masks(X, Y, np.ones((res, res), bool), dict(cfg12, olives=True))
        check('vines: off, no vine ground (the flag alone decides); olives on a vine raster none',
              not lgb.masks(X, Y, np.ones((res, res), bool), dict(cfg12, vines=False))['vine'].any() and not q12o['olive'].any())

        def pcopy(P_):
            return dict(placed=list(P_['placed']), obs=list(P_['obs']), yards=list(P_['yards']), sites=list(P_['sites']), counts=dict(P_['counts']))
        P12 = pcopy(P)
        vp12 = lgb.vine_plots(P12, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), budget=400, log=lambda *_: None)
        vb12 = [r_ for r_ in P12['placed'] if r_[5].startswith('vine_')]
        bays12 = [r_ for r_ in vb12 if r_[0] != lgb.VINE_END]
        used12 = len(vb12)
        # --land-growth-vine-plot-r (D063): a bigger reach, fewer and bigger plots, the budget kept
        r0_ = lgb.VINE_PLOT_R
        lgb.VINE_PLOT_R = 18.0
        try:
            P12r = pcopy(P)
            vp12r = lgb.vine_plots(P12r, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), budget=400, log=lambda *_: None)
        finally:
            lgb.VINE_PLOT_R = r0_
        mb12 = max((q_['bays'] for q_ in vp12), default=0)
        mb12r = max((q_['bays'] for q_ in vp12r), default=0)
        check('vine plot reach: at 18 m the biggest plot is bigger and the plots no more, within the same budget',
              vp12r and mb12r > mb12 and len(vp12r) <= len(vp12) and sum(q_['pieces'] for q_ in vp12r) <= 400,
              f'10 m: {len(vp12)} plots, biggest {mb12} bays; 18 m: {len(vp12r)} plots, biggest {mb12r} bays')
        mid12 = np.array([(x + np.cos(yaw) * lgb.VINE_BAY / 2, y + np.sin(yaw) * lgb.VINE_BAY / 2) for _, x, y, z, yaw, _ in bays12]).reshape(-1, 2)
        qm12 = lgb.masks(mid12[:, 0] + CX0, mid12[:, 1] + CY0, np.ones(len(mid12), bool), cfg12)
        on12 = lgb.grove_rows(qm12['wx'], qm12['wy'], qm12['tab'], qm12['idx'], lgb.VINE_ROW, lgb.VINE_BAND)
        gaps12 = [(float((np.hypot(*(lgb._samples(lgb._piece_poly(pf, x, y, yaw))[:, None, :] - np.asarray(sg['pts'])[None]).transpose(2, 0, 1))
                          - float(sg.get('half') or roads.TIERS[sg['tier']]['half'])).min()), pf, sid_) for pf, x, y, z, yaw, sid_ in vb12
                  for sg in major + minor]                       # (a way's own half width where it has one, as pieces() reads it)
        gap12 = min(gaps12)[0] if gaps12 else 99.0
        rq12, rh12 = lgb._carriageways([dict(pts=[(0.0, 0.0), (10.0, 0.0)], tier=3), dict(pts=[(0.0, 5.0), (1.0, 5.0)], tier=1, half=2.5)])
        check("carriageways: a way's points every <= 4 m, its end too, its own half width", len(rq12) == len(rh12) == 6
              and tuple(rq12[3]) == (10.0, 0.0) and tuple(rq12[-1]) == (1.0, 5.0) and rh12[-1] == 2.5, str(rq12.tolist()))
        check('vine plots: bays placed within the budget, each on the vine ground on a painted row, ROAD_GAP clear of the ways; one obstacle '
              'and one (empty) yard a piece; the farm pieces kept',
              len(vp12) >= 1 and len(bays12) >= lgb.VINE_PLOT_MIN and used12 <= 400 and qm12['vine'].all() and on12.all()
              and gap12 >= lgb.ROAD_GAP - 0.05 and len(P12['obs']) == len(P12['placed']) == len(P12['yards'])
              and all(r_[2] == 0.0 for r_ in P12['yards'][len(P['yards']):]) and P12['placed'][:len(P['placed'])] == P['placed']
              and sum(q_['pieces'] for q_ in vp12) == used12,
              f"{len(vp12)} plots, {len(bays12)} bays, {used12} instances, closest way {gap12:.1f} m; {P12['counts']}")
        P12b = pcopy(P)
        lgb.vine_plots(P12b, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), budget=lgb.VINE_PLOT_MIN + 4,
                       log=lambda *_: None)
        P12c = pcopy(P)
        lgb.vine_plots(P12c, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), budget=0, log=lambda *_: None)
        P12d = pcopy(P)
        lgb.vine_plots(P12d, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT) - set(lgb.VINE_BAYS), budget=400,
                       log=lambda *_: None)
        check('vine plots: a small budget never passed, budget 0 none, no bay prefab in the game none',
              len(P12b['placed']) - len(P['placed']) <= lgb.VINE_PLOT_MIN + 4 and len(P12c['placed']) == len(P['placed'])
              and len(P12d['placed']) == len(P['placed']), f"{len(P12b['placed']) - len(P['placed'])} under the small budget")
        # --land-growth-vine-work: a gang's ring (r 16) on the vine ground gets its plot first, every bay within 0.6 r - VINE_RING_CLEAR
        # of its middle (the gang's spots clear of the cut); an 8 m ring is too small for one; the plots by the ways after it
        mr13 = (float(mid12[0][0]), float(mid12[0][1]), 16.0)
        P13 = pcopy(P)
        vp13 = lgb.vine_plots(P13, run2, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), budget=400, log=lambda *_: None,
                              rings=[mr13, (mr13[0] + 200.0, mr13[1], 8.0)])
        rb13 = [r_ for r_ in P13['placed'] if r_[5].startswith('vine_0_')]
        far13 = max((float(np.hypot(*(lgb._piece_poly(pf, x, y, yaw) - mr13[:2]).T).max()) for pf, x, y, z, yaw, _ in rb13), default=99.0)
        check('vine work: the ring\'s plot first, its bays within 0.6 r - VINE_RING_CLEAR of the middle, an 8 m ring none, the way plots after',
              vp13 and vp13[0].get('ring') == mr13 and len([r_ for r_ in rb13 if r_[0] != lgb.VINE_END]) >= lgb.VINE_PLOT_MIN
              and far13 <= 0.6 * 16.0 - lgb.VINE_RING_CLEAR + 0.05 and sum(1 for q_ in vp13 if q_.get('ring')) == 1
              and P13['counts'].get('vine ring plot skipped: ring too small') == 1 and len(vp13) >= 2
              and sum(q_['pieces'] for q_ in vp13) <= 400, f'{len(vp13)} plots, ring plot reach {far13:.2f} m; {P13["counts"]}')
        xml12 = lgb.pieces_xml(P12, g, log=lambda *_: None)
        check('vine plots xml: the bays in the farm group by prefab, yaw along the row', xml12.count('<game_entity prefab="vineyard_') == used12)
        # --land-growth-vine-tinted (D063): the bays are cwe_vineyard_*, the end posts native's; the guard names the bays a tree lacks
        nb12 = sum(1 for r_ in P12['placed'] if lgb._base(r_[0]) in lgb.VINE_BAYS)
        ne12 = sum(1 for r_ in P12['placed'] if lgb._base(r_[0]) == lgb.VINE_END)
        lgb.VINE_TINT[0] = 'cwe_'
        try:
            xml12t = lgb.pieces_xml(P12, g, log=lambda *_: None)
        finally:
            lgb.VINE_TINT[0] = None
        td12 = tempfile.mkdtemp()
        os.makedirs(os.path.join(td12, 'CalradiaWorldEngine', 'Prefabs'))
        with open(os.path.join(td12, 'CalradiaWorldEngine', 'Prefabs', 'cwe_vines.xml'), 'w', encoding='utf-8') as fh:
            fh.write('<prefabs>' + ''.join(f'<game_entity name="cwe_{b}"/>' for b in lgb.VINE_BAYS[:-1]) + '</prefabs>')
        miss12 = lgb.vine_tint_missing(td12)
        __import__('shutil').rmtree(td12, ignore_errors=True)
        check('vine tinted: the bays cwe_vineyard_*, the end posts vineyard_end, nothing else changed; the guard names the missing bay',
              nb12 > 0 and ne12 > 0 and xml12t.count('<game_entity prefab="cwe_vineyard_') == nb12
              and xml12t.count('<game_entity prefab="vineyard_end"') == ne12 and xml12t.replace('prefab="cwe_vineyard_', 'prefab="vineyard_') == xml12
              and miss12 == ['cwe_' + lgb.VINE_BAYS[-1]] and lgb.vine_tint_missing(os.path.join(td12, 'none')) == ['cwe_' + b for b in lgb.VINE_BAYS],
              f'{nb12} bays, {ne12} end posts, missing {miss12}')
    finally:
        os.remove(cp_)
        lgb._CACHE.clear()
    # --land-growth-ruin-growth: the deserted houses' ground gone back, painted -- tall grass and undergrowth, no trodden yard, no crop, a
    # holder's lone tree; the rest of the paint as without it
    rg13 = lgb.ruin_grounds(PD['sites'], CX0, CY0, tree=True)
    rg13n = lgb.ruin_grounds(PD['sites'], CX0, CY0)
    check('ruin growth with the growth pieces (not bare): the same grounds, no painted tree (the kit\'s beech stands)',
          [r_[:3] for r_ in rg13n] == [r_[:3] for r_ in rg13] and all(r_[3] is None for r_ in rg13n))
    cfg13 = dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, pieces=PD['yards'])
    cov13a = np.zeros((len(roles) + 1, res, res), np.float32)
    cov13a[s2['grass_flat']] = 0.6
    lgb.paint(cov13a, s2, X, Y, np.ones((res, res), bool), cfg13)
    cov13 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov13[s2['grass_flat']] = 0.6
    o13 = lgb.paint(cov13, s2, X, Y, np.ones((res, res), bool), dict(cfg13, ruins=rg13))
    fl13 = lgf.discs(X, Y, [(x_, y_, r_ - lgb.RUIN_REACH + lgb.RUIN_FLOOR) for x_, y_, r_, *_ in rg13])
    rm13 = lgf.discs(X, Y, [r_[:3] for r_ in rg13])
    check('ruin growth: the house\'s own floor short grass only (its footings above it), the weeds round it',
          fl13.any() and (cov13[s2['short_grass']][fl13] == 0.8).all() and cov13[s2['meadow_grass']][fl13].max() == 0
          and cov13[s2['forest_floor']][fl13].max() == 0 and (fl13 <= rm13).all(), f'{int(fl13.sum())} floor pixels')
    ri13 = rm13 & ~fl13                                                # the ring of weeds round the floor
    tr13 = cov13[s2['trees_broadleaf']] > 0.5
    check('ruin growth: one ground a deserted house, a lone tree by the holder\'s only; tall grass and undergrowth there, no crop, no trodden '
          'soil; the rest as before', len(rg13) == 2 and sum(r_[3] is not None for r_ in rg13) == 1
          and o13['ruin'] > 0 and cov13[s2['base_soil']][rm13].max() == 0 and cov13[s2['field_wheat']][rm13].max() == 0
          and (cov13[s2['forest_floor']][ri13] == 0.7).mean() > 0.3 and (cov13[s2['meadow_grass']][ri13] > 0).all()
          and tr13.any() and (tr13 <= rm13).all()
          and np.array_equal(cov13[:, ~rm13], cov13a[:, ~rm13]), f"{o13['ruin']} ruin pixels, {int(tr13.sum())} under the tree, "
          f"{(cov13[s2['forest_floor']][ri13] == 0.7).mean():.2f} undergrowth")
    # --land-growth-ruin-walls (relay 11-24, rm89vc2): the old footings hid in the grass -- wall lines of the rubble heap at half size, the
    # growth behind the back wall, the floor and ring on the house's own centre, the undergrowth behind the house only
    lgb.DESERTED[0] = lgb.RUIN_WALLS[0] = True
    try:
        PW = lgb.pieces(run3, CX0, CY0, sp, g, major + minor, towns, 32.0, known=set(lgb.FOOT), log=lambda *_: None)
        rg14 = lgb.ruin_grounds(PW['sites'], CX0, CY0)
    finally:
        lgb.DESERTED[0] = lgb.RUIN_WALLS[0] = False
    dw = {s_['id']: s_ for s_ in PW['sites'] if s_['id'].startswith('deserted')}
    wl = [r for r in PW['placed'] if r[5] in dw]
    stones14 = [r for r in wl if lgb._base(r[0]) in tall]
    top14 = [tall[lgb._base(r[0])] * lgb._scale(r[0]) - lgb.LIE_SINK * lgb._scale(r[0]) for r in stones14
             if r[0] == lgb.WALL_HEAP or lgb._base(r[0]) == 'ruinous_battania_castle_stone_heap_a']   # the walls and the stub
    check('ruin walls: the same ruins placed, walls of the rubble heap (a holder\'s 2 + 2 + 1, a cottager\'s 1 + 1 + 1), each heap and the '
          'stub over 0.9 m (the grass under 0.8)', sorted(s_['kit'] for s_ in dw.values()) == [k_ + '_walls' for k_ in kits_]
          and {r[5] for r in wl} == {r[5] for r in PD['placed'] if r[5].startswith('deserted')}
          and sum(lgb.WALL_HEAP == r[0] for r in wl) == 5 + 3 and min(top14) > 0.9,
          f"{len(wl)} pieces, tops {min(top14):.2f}-{max(top14):.2f} m; {PW['counts']}")
    ok14 = True
    for id_, s_ in dw.items():
        c_, sn_ = np.cos(s_['rot']), np.sin(s_['rot'])
        hx_, hy_w = (4.5, 3.0) if '_holder_' in s_['kit'] else (3.5, 2.5)
        x0_, y0_ = s_['at'][0] + c_ * hx_, s_['at'][1] + sn_ * hx_                       # the house's centre
        for r in (r for r in wl if r[5] == id_):
            u_, v_ = (r[1] - x0_) * c_ + (r[2] - y0_) * sn_, -(r[1] - x0_) * sn_ + (r[2] - y0_) * c_   # the kit frame
            if lgb._base(r[0]).startswith(lgb.GROWTH) and not v_ < -hy_w - 0.5:
                ok14 = False
            if not lgb._base(r[0]).startswith(lgb.GROWTH) and not (abs(u_) <= hx_ + 0.1 and abs(v_) <= hy_w + 0.1):
                ok14 = False
    rc14 = {(round(r_[0], 3), round(r_[1], 3)) for r_ in rg14}
    cen14 = {(round(s_['at'][0] + np.cos(s_['rot']) * ((4.5 if '_holder_' in s_['kit'] else 3.5)) + CX0, 3),
              round(s_['at'][1] + np.sin(s_['rot']) * ((4.5 if '_holder_' in s_['kit'] else 3.5)) + CY0, 3)) for s_ in dw.values()}
    check('ruin walls: stones on the house\'s own footprint, the growth behind its back wall; the grounds on the house\'s centre with its '
          'front', ok14 and rc14 == cen14 and all(r_[4] is not None and abs(np.hypot(*r_[4]) - 1) < 1e-9 for r_ in rg14))
    cov14 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov14[s2['grass_flat']] = 0.6
    lgb.paint(cov14, s2, X, Y, np.ones((res, res), bool), dict(cfg13, ruins=rg14))
    cell14 = float(X[0, 1] - X[0, 0])
    fl14 = lgf.discs(X, Y, [(r_[0], r_[1], r_[2] - lgb.RUIN_REACH + lgb.RUIN_FLOOR) for r_ in rg14])
    fw14 = lgf.discs(X, Y, [(r_[0], r_[1], r_[2] - lgb.RUIN_REACH + lgb.RUIN_FLOOR + cell14 / np.sqrt(2.0)) for r_ in rg14])
    rm14 = lgf.discs(X, Y, [r_[:3] for r_ in rg14])
    fr14 = np.zeros_like(rm14)
    bk14 = np.zeros_like(rm14)
    for r_ in rg14:
        d_ = (X - r_[0]) * r_[4][0] + (Y - r_[1]) * r_[4][1]
        disc_ = lgf.discs(X, Y, [r_[:3]]) & ~fw14
        fr14 |= disc_ & (d_ > 0)
        bk14 |= disc_ & (d_ < 0)
    check('ruin walls: every texel the floor touches short grass, no undergrowth on the lane\'s side, undergrowth behind',
          fl14.any() and (cov14[s2['short_grass']][fw14] == 0.8).all() and cov14[s2['forest_floor']][fw14].max() == 0
          and fr14.any() and cov14[s2['forest_floor']][fr14].max() == 0 and (cov14[s2['meadow_grass']][fr14] > 0).all()
          and (cov14[s2['forest_floor']][bk14] == 0.7).mean() > 0.3,
          f"{int(fw14.sum())} floor, {int(fr14.sum())} front, {(cov14[s2['forest_floor']][bk14] == 0.7).mean():.2f} undergrowth behind")
    import native_ground as ng_
    ng_.OLIVE_GROVES[0] = True
    try:
        o_ = ng_.OLIVE_GROVES_OPT['trees_dry']({'mesh_density': {'tree_high__mix_pine': 8.0}})
    finally:
        ng_.OLIVE_GROVES[0] = False
    check('olives: trees_dry olive only (the source pine dropped, no pine added, 22 trees a unit)',
          'tree_high__mix_pine' in o_['mesh_drop'] and not o_['mesh_density'] and all('olive' in m[0] for m in o_['meshes_extra'])
          and abs(sum(m[1] for m in o_['meshes_extra']) - 22.0) < 1e-6)
    # --land-growth-woods: tile trees (window frame) in the field -- no crop under a crown or in the headland past it (meadow
    # grass there), the crop again further out; the masks also stamp a tree just outside the painted window
    trees8 = np.array([(ax - CX0 + dx, ay - CY0 + dy) for dx, dy in ((0, 0), (8, 3), (-6, 5), (60, -40), (-50, 45))], np.float32)
    cov8 = np.zeros((len(roles) + 1, res, res), np.float32)
    cov8[s2['grass_flat']] = 0.6
    o8 = lgb.paint(cov8, s2, X, Y, np.ones((res, res), bool), dict(dir=run['dir'], cx0=CX0, cy0=CY0, sp=sp, woods=trees8))
    d8 = np.min([np.hypot(X - CX0 - tx, Y - CY0 - ty) for tx, ty in trees8], axis=0)
    crop8 = (cov8[s2['field_wheat']] > 0.5) | (cov8[s2['dry_grass']] > 0.5)
    edge8 = field & (d8 > lgf.CANOPY + 1) & (d8 < lgf.CANOPY + lgf.WOOD_EDGE - 1)
    far8 = field & (d8 > lgf.CANOPY + lgf.WOOD_EDGE + lgf.WOOD_JITTER + 2) & (d8 < 120)
    u8, e8 = lgf.woods(np.array([[0.0, 2.0]]), np.array([[0.0, 0.0]]), np.array([(5.5, 0.0)], np.float32))   # a tree past the window's edge
    check('woods: no crop under a tile tree or in the headland past it, meadow grass there, crop further out',
          o8['wood_under'] > 0 and o8['wood_edge'] > 0 and not crop8[d8 < lgf.CANOPY + lgf.WOOD_EDGE].any()
          and (cov8[s2['meadow_grass']][edge8] > 0.5).mean() > 0.9
          and (crop8[far8] | (cov8[s2['meadow_grass']][far8] > 0.5) | (cov8[s2['base_soil']][far8] > 0.5)).mean() > 0.95
          and crop8[far8].any() and u8.tolist() == [[False, True]] and e8.tolist() == [[True, False]],
          f"{o8['wood_under']} under crowns, {o8['wood_edge']} headland pixels")
    # the tile flora's clear list: the farm pieces and the hero yards added to --flora-footprints' rows, read back by flora_cells
    import flora_cells
    base = os.path.join(td, 'base_feet.tsv')
    open(base, 'w', encoding='utf-8').write('town_X' + chr(9) + '1.0' + chr(9) + '2.0' + chr(9) + '3.0' + chr(9) + '4.0' + chr(9) + '0.0' + chr(10))
    fp = lgb.flora_footprints(td, 'test', base, P, hy, CX0, CY0, log=lambda *_: None)
    fc = flora_cells.FootprintClear(fp, 1.0, None, origin=(CX0, CY0))
    hx, hy_ = P['placed'][0][1], P['placed'][0][2]
    box0 = [b_ for b_ in fc.boxes if b_[0].startswith('lg_')][0]
    check("tile flora's clear list: its own rows, one box a farm piece, one a hero yard, read back in the scene frame",
          len(fc.boxes) == 1 + len(P['placed']) + len(hy) and abs(box0[1] - hx) < 10 and abs(box0[2] - hy_) < 10
          and lgb.flora_footprints(td, 'test', base, None, None, CX0, CY0, log=lambda *_: None) == base, f'{len(fc.boxes)} boxes')
    lgb._CACHE.clear()         # the memmap holds the file open (Windows: the temp dir could not be removed)
# the builder: lgb_.vine_plots() is called in the body of `if a.land_growth_vine_plots > 0:` (3978fb79 put an elif-raise in the
# block's middle; the call fell under the raise and rm89vc7 placed no plot at all)
import ast  # noqa: E402
_src = ast.parse(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'build_native_scene.py'), encoding='utf-8').read())
_vp = [n for n in ast.walk(_src) if isinstance(n, ast.If) and 'land_growth_vine_plots > 0' in ast.unparse(n.test)
       and any('lgb_.vine_plots(' in ast.unparse(b) for b in n.body)]
_dead = [n for n in ast.walk(_src) if isinstance(n, (ast.If,)) for blk in (n.body, n.orelse)
         for i, s in enumerate(blk[:-1]) if isinstance(s, ast.Raise) and any('vine_plots(' in ast.unparse(b) for b in blk[i + 1:])]
check('builder: the vine plots are placed in the --land-growth-vine-plots block, not after a raise', len(_vp) >= 1 and not _dead,
      f'{len(_vp)} blocks, {len(_dead)} dead calls')
# and the D068 gate: none laid stops the build (after the call, in the same block)
_gate = [n for n in _vp if 'no vine bay was placed' in ast.unparse(n)
         and ast.unparse(n).index('no vine bay was placed') > ast.unparse(n).index('lgb_.vine_plots(')]
check('builder: plots asked for and none laid stops the build (D068 gate)', len(_gate) == 1)
# the general gate: every asked feature logs its count, an empty one is returned; the builder calls it before the painter and
# raises on what it returns
_lines = []
_e = lgb.gate([('a', True, 3), ('b', True, 0), ('c', False, 0)], log=_lines.append)
_bns = ast.unparse(_src)
check('land growth gate: asked rows logged as "asked X, placed N", the empty one returned, the unasked one silent',
      _e == ['b'] and _lines == ['land growth gate: asked a, placed 3', 'land growth gate: asked b, placed 0'], str(_lines))
check('builder: the land growth gate runs before the painter and stops the build on an empty feature',
      'lgb_.gate(' in _bns and _bns.index('lgb_.gate(') < _bns.index('native_ground.build_ground(')
      and 'asked for and placed nothing' in _bns)
# the gate's table counter on what LAND_GROWTH really holds (woods is a numpy array: 086c7722's `len(x or ())` raised
# ValueError and stopped the vc8 build, fb2 11-25): the builder's own n_ lambda, evaluated here
_n = [n for n in ast.walk(_src) if isinstance(n, ast.Assign) and any(getattr(t, 'id', '') == 'n_' for t in n.targets)
      and 'lgcfg_' in ast.unparse(n.value)]
_cfg = dict(woods=np.zeros((7, 3)), ruins=[(1, 2, 3, None, None)] * 2, garths=[], vine_beds=None)
try:
    _nf = eval(compile(ast.Expression(_n[0].value), 'n_', 'eval'), {'lgcfg_': _cfg}) if _n else None
    _got = [_nf(k) for k in ('woods', 'ruins', 'garths', 'vine_beds', 'missing')] if _nf else None
except Exception as e_:   # noqa: BLE001
    _got = repr(e_)
check('builder: the land growth gate counts a numpy array, a list, an empty list, None and a missing key',
      _got == [7, 2, 0, 0, 0] and 'or ())' not in ast.unparse(_vp[0]) and not re.search(r"len\(lgcfg_\.get\([^)]*\) or", _bns), str(_got))
check('builder: the wild build gate (inns, alehouses, towers ...) runs on the plan and stops on an empty kind',
      'lgb_wg_.gate(' in _bns and _bns.index('wild_build.plan(') < _bns.index('lgb_wg_.gate(') < _bns.index('lgb_.pieces(')
      and 'asked for and built nothing' in _bns)
check('builder (R-132 asset kits 11-29): the pieces and the vine bays keep ROAD_GAP from the road graph\'s joined lanes too '
      '(edge 235\'s stub held a chopping block), settle_lg_fine judges on the coarse heights, the plan settles before the props bake, '
      'and the tile props keep off the settled pieces',
      'lg_graph_ways_ = ' in _bns and 'lgb_.pieces(lg_run, cx0, cy0, sp, g_lg, ways_lg_,' in _bns
      and 'lgb_.vine_plots(lg_pieces, lg_run, cx0, cy0, sp, g_lg, ways_lg_,' in _bns
      and _bns.index('lg_graph_ways_ = ') < _bns.index('ways_lg_ = ') < _bns.index('lgb_.pieces(')
      and 'lgb_s.settle(lg_pieces, g_fine, coarse=engine_coarse(H, sp) if H is not None else g_lg)' in _bns
      and "avoid=[ob.poly for ob in (lg_pieces or {}).get('obs', ())]" in _bns
      and _bns.count('lg_pieces=lg_pieces') + _bns.count("lg_pieces=locals().get('lg_pieces')") >= 2
      and (lambda ps: ps.index('settle_lg_fine(') < ps.index('bake_pieces('))(_bns[_bns.index('def plan_stop('):]))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
