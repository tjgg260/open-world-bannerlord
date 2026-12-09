"""Offline tests for nature_woods (R-122, --nature-woods): stems by cause (worked land, wood, the commons by the flocks' reach),
the run's window checked, and the painter step: trees only where a tree may stand (never on fields, roads, yards, water, the
steep), the stand's density by the engine's law near the target, more conifer on the steep, forest floor under a closed canopy,
the same answer twice.
    python -I tools/world/nature_woods_test.py"""
import json
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_fields as lgf  # noqa: E402
import nature_woods as nw  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


L = {k: i for i, k in enumerate(nw.LU)}
n, sp, CX0, CY0 = 120, 12.5, 1000.0, 2000.0          # a 1.5 km window
lu = np.full((n, n), L['rough'], np.uint8)
lu[:, :30] = L['arable']                              # x 0-375 m: fields
lu[:, 30:40] = L['pasture']                           # x 375-500 m: pasture
lu[:, 100:] = L['wood']                               # x 1250-1500 m: a wood
lu[:10, :] = L['water']                               # y 0-125 m: water
lu[60:70, 100:110] = L['managed_wood']                # coppice inside the wood
ha = sp * sp / 1e4

# 1. stems by cause
t, cause = nw.stems(lu, sp)
check('worked land, water and managed wood carry no stand', t[lu == L['arable']].max() == 0 and t[lu == L['water']].max() == 0
      and t[lu == L['managed_wood']].max() == 0 and t[lu == L['pasture']].max() == 0)
row = 80                                              # a row away from water and the coppice
x_m = np.arange(n) * sp
dw = x_m - 500.0                                      # metres from the pasture's edge (worked land) along the row
r_ = t[row]
check('the commons next to worked land are grazed open (no tree within GRAZE_OPEN)', r_[(lu[row] == L['rough']) & (dw < nw.GRAZE_OPEN - sp)].max() == 0)
check('past the flocks\' reach the commons are a closed stand', np.allclose(r_[(lu[row] == L['rough']) & (dw > nw.GRAZE_CLOSED + sp)], nw.TARGET))
band = (lu[row] == L['rough']) & (dw > nw.GRAZE_OPEN + sp) & (dw < nw.GRAZE_CLOSED - sp)
check('between, the stems rise with the distance (lone trees, groves, forest)', band.any() and np.all(np.diff(r_[band]) >= 0)
      and 0 < r_[band].min() < r_[band].max() < nw.TARGET, f'{r_[band].min():.0f}..{r_[band].max():.0f}')
check('the wood is a closed stand (no worked land near its inside)', np.allclose(t[20:55, 105:], nw.TARGET))
check('causes named: 1 wood, 2 ungrazed commons', set(np.unique(cause[t > 0])) == {1, 2})
t2, _ = nw.stems(lu, sp, target=300.0)
check('the target scales the stand', np.allclose(t2[t > 0] / t[t > 0], 300.0 / nw.TARGET))

with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    np.save(os.path.join(td, 'land_growth_landuse.npy'), lu)
    json.dump(dict(classes=nw.LU, sp=sp, origin=[CX0, CY0], rows='y'), open(os.path.join(td, 'land_growth_landuse.json'), 'w'))
    H = np.full((n, n), 40.0)
    seeds = [dict(id='village_W', kind='village', x=150.0, y=750.0, hh=30.0, alive=True)]
    tab = lgf.table(H, sp, lu, np.zeros((n, n), np.int32), seeds)
    lgf.save(os.path.join(td, 'land_growth_furlongs.npz'), tab)
    # 2. the run's window
    try:
        nw.config(td, CX0 + 50, CY0, sp)
        check('a run of another window is refused', False)
    except SystemExit as e:
        check('a run of another window is refused', 'another window' in str(e))
    cfg = nw.config(td, CX0, CY0, sp)
    check('the digest follows the target', cfg['digest'] != nw.config(td, CX0, CY0, sp, 300.0)['digest'])
    rep = nw.report(cfg)
    check('the report counts stems by the law', abs(rep['stems'] - float(t.sum() * ha)) < 1.0, f"{rep['stems']:.0f} stems, {rep['ha_any']:.0f} ha")

    # 3. the painter step on a 1 m grid over the whole window (map metres)
    lg_cfg = dict(dir=td, cx0=CX0, cy0=CY0, sp=sp, pieces=[(CX0 + 900.0, CY0 + 1200.0, 20.0)])
    roles = ['base_soil', 'grass_flat', 'short_grass', 'meadow_grass', 'dry_grass', 'forest_floor', 'flora_boost',
             'trees_conifer', 'trees_broadleaf', 'trees_dry']
    s = {r: k for k, r in enumerate(roles)}
    res = 1500
    g = np.arange(res, dtype=np.float64) + 0.5
    X, Y = np.meshgrid(CX0 + g, CY0 + g)
    slope = np.where(Y - CY0 > 1300.0, 40.0, np.where(X - CX0 > 1000.0, 22.0, 2.0)).astype(np.float32)   # steep top strip; a hillside east
    land = np.ones((res, res), bool)
    road = np.zeros((res, res), np.float32)
    road[:, 800:806] = 1.0                            # a road corridor north-south at x 800-806 m
    ok_ = nw.allowed(X, Y, land, slope, lg_cfg, road)
    cov = np.zeros((len(roles), res, res), np.float32)
    cov[s['short_grass']] = 1.0
    nt = nw.paint(cov, s, X, Y, cfg, slope, ok_, pm=True, noise=None, floor_noise=np.full((res, res), 0.5, np.float32),
                  bare_noise=np.ones((res, res), np.float32))
    tree = (cov[s['trees_conifer']] > 0) | (cov[s['trees_broadleaf']] > 0)
    ci = np.clip(np.rint((Y - CY0) / sp).astype(int), 0, n - 1); cj = np.clip(np.rint((X - CX0) / sp).astype(int), 0, n - 1)   # (the painter's nearest cell)
    luv = lu[ci, cj]
    check('trees painted', nt > 0 and tree.any(), f'{nt} texels')
    check('no tree on worked land, water or managed wood', not tree[np.isin(luv, [L['arable'], L['pasture'], L['water'], L['managed_wood']])].any())
    fld = lgf.field_mask(tab, lgf.lookup(tab, *lgf.furlong_of(X - CX0, Y - CY0)))
    check('no tree on a field furlong', not tree[fld].any(), f'{int(fld.sum())} field texels')
    check('no tree in the road corridor', not tree[:, 800:806].any())
    yard = (X - (CX0 + 900.0)) ** 2 + (Y - (CY0 + 1200.0)) ** 2 < 20.0 ** 2
    check('no tree in a farm piece\'s yard', yard.any() and not tree[yard].any())
    check('no tree on the steep (> 35 deg)', not tree[slope > nw.STEEP].any())
    # density by the law in the closed commons (x 750-1000 m, y 300-1000 m: > 250 m from the pasture, flat, no road)
    box = np.s_[300:1000, 700:790]
    con, brd = cov[s['trees_conifer']][box] > 0, cov[s['trees_broadleaf']][box] > 0
    st_ = (con.mean() * nw.LAW['trees_conifer'] + brd.mean() * nw.LAW['trees_broadleaf'])
    check('a closed stand meets the target by the engine\'s law (+-15 %)', abs(st_ / nw.TARGET - 1) < 0.15, f'{st_:.0f} stems/ha')
    hill = np.s_[300:1000, 1300:1500]                 # the wood on the 22 deg hillside
    flat_c = con.mean() / max(con.mean() + brd.mean(), 1e-9)
    hc, hb = cov[s['trees_conifer']][hill] > 0, cov[s['trees_broadleaf']][hill] > 0
    hill_c = hc.mean() / max(hc.mean() + hb.mean(), 1e-9)
    check('more conifer on the steep than on the flat', hill_c > flat_c + 0.3, f'conifer share {flat_c:.2f} flat, {hill_c:.2f} at 22 deg')
    hs = hc.mean() * nw.LAW['trees_conifer'] + hb.mean() * nw.LAW['trees_broadleaf']
    check('the hillside wood meets the target too (+-15 %)', abs(hs / nw.TARGET - 1) < 0.15, f'{hs:.0f} stems/ha')
    check('forest floor under the closed canopy, the grass gone', (cov[s['forest_floor']][box] == 1).mean() > 0.95
          and cov[s['short_grass']][box].max() == 0)
    check('the open commons keep their grass', cov[s['short_grass']][300:1000, 505:520].min() == 1.0
          and not tree[300:1000, 505:520].any())
    # clumps: trees come in groups, so a closed stand is not a uniform sprinkle (squares of CLUMP m)
    # (rows and columns aligned to the clump squares: CX0 + 602 and CY0 + 304 are multiples of CLUMP)
    blk = tree[304:994, 602:650].reshape(-1, 6, 8, 6).any(axis=(1, 3))      # the grove band (100-150 m past the pasture)
    full = tree[304:994, 602:650].reshape(-1, 6, 8, 6).all(axis=(1, 3))
    check('in the grove band trees stand in clumps of CLUMP m squares, some squares empty', 0.2 < blk.mean() < 0.95 and (full == blk).mean() > 0.9,
          f'{blk.mean():.2f} of squares carry trees')
    a_ = (cov[s['trees_conifer']] > 0)[300:1000, 700:790].ravel(); b_ = tree[300:1000, 700:790].ravel()
    check('which squares and which kind are independent (no single-kind stand on the flat)', 0.25 < a_[b_].mean() < 0.6, f'{a_[b_].mean():.2f} conifer')
    cov2 = np.zeros_like(cov); cov2[s['short_grass']] = 1.0
    nw.paint(cov2, s, X, Y, cfg, slope, ok_, pm=True, noise=None, floor_noise=np.full((res, res), 0.5, np.float32),
             bare_noise=np.ones((res, res), np.float32))
    check('the same answer twice', np.array_equal(cov, cov2))
    # the palette-free painter: forest floor takes the flat roles' weight, bare patches go to base soil
    cov3 = np.zeros_like(cov); cov3[s['grass_flat']] = 1.0
    nw.paint(cov3, s, X, Y, cfg, slope, ok_, pm=False, noise=None, floor_noise=np.full((res, res), 0.5, np.float32),
             bare_noise=np.where(X - CX0 < 760.0, 0.0, 1.0).astype(np.float32))
    check('without palettes: floor from the flat roles, bare litter as base soil', cov3[s['forest_floor']][300:1000, 770:790].min() == 1.0
          and cov3[s['base_soil']][300:1000, 700:750].min() == 1.0 and cov3[s['forest_floor']][300:1000, 700:750].max() == 0)

print('ALL PASS' if ok else 'SOME FAILED')
sys.exit(0 if ok else 1)
