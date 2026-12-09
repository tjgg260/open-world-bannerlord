"""--ground-never-bare (audit 12-01 VIS-3, S5): native_ground.never_bare's clumps on made-up nodes, and lg_field_mask against land
growth's own field mask on a real run (skipped if the run is not on this machine). Off (0) changes nothing.
    python never_bare_test.py
"""
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


check(ng.NEVER_BARE[0] == 0.0, 'off by default')
res, step = 401, 0.8
t = np.arange(res) * step
X, Y = np.meshgrid(t + 5000.0, t + 7000.0)
small = np.zeros((res, res), np.float32)
small[:, :100] = 0.6                     # a meadow already in flora
ok = np.ones((res, res), bool)
ok[300:, :] = False                      # a road, the water, a field: not to be grassed
lists = np.zeros((res, res), bool)
lists[:, 100:150] = True                 # the native grass lists on there
saved = ng.NEVER_BARE[0]
try:
    ng.NEVER_BARE[0] = 0.7
    add, bare = ng.never_bare(small, lists, ok, X, Y)
    check(not bare[:, :150].any() and not bare[300:].any(), 'flora already there (roles or lists) and ground not ok: not bare')
    check(bool(bare[:300, 150:].all()), 'the rest is bare')
    share = float((add[:300, 150:] >= 0.5).mean())
    check(0.6 < share < 0.8, f'clumps cover about 0.7 of the bare ground ({share:.2f})')
    check(float(add[:, :150].max()) == 0.0 and float(add[300:].max()) == 0.0, 'no grass outside the bare ground')
    mid = float(((add > 0.05) & (add < 0.95))[:300, 150:].mean())
    check(0.02 < mid < 0.4, f'soft clump edges ({mid:.2f} of the bare ground between 0.05 and 0.95)')
    # clump size: the run length of grass along a row is several metres, not single texels
    row = add[150, 150:] >= 0.5
    runs = np.diff(np.flatnonzero(np.diff(np.concatenate([[0], row.astype(int), [0]]))))[::2]
    check(len(runs) and float(np.median(runs)) * step > 2.5, f'clumps metres wide (median run {float(np.median(runs)) * step:.1f} m)')
    ng.NEVER_BARE[0] = 0.4
    add4, _ = ng.never_bare(small, lists, ok, X, Y)
    s4 = float((add4[:300, 150:] >= 0.5).mean())
    check(s4 < share and 0.3 < s4 < 0.5, f'the share follows the switch (0.4: {s4:.2f})')
    a2, _ = ng.never_bare(small, None, ok, X, Y)
    check(float(a2[:, 100:150].max()) > 0.0, 'no lists given: the lists do not hold grass off')
finally:
    ng.NEVER_BARE[0] = saved

# --ground-far-tint: which kept ids are soil-like and which grass they tint to; the weight moved
INFO = {'g': dict(role='grass_flat', tex='ground_grass_soil_a_d'), 's': dict(role='base_soil', tex='ground_soil_a_d'),
        'e': dict(role='settlement', tex='ground_earth'), 'n': dict(role='base_soil', tex='ground_soil_b_d'),
        'r': dict(role='road', tex='ground_mud_b_d'), 'p': dict(role='settlement', tex='plowed_field_a_d'),
        'd': dict(role='dry_grass', tex='ground_drygrass_a_d'), 'k': dict(role='rock', tex='rock_cliff_b_d'),
        'm': dict(role='base_soil', tex='ground_mud_a_d')}
t_ = ng.far_tint_ids(list(INFO), INFO)
check(t_['grass'] == 'g', 'tint target: the grass_flat role\'s own texture (ground_grass_soil_a_d is grass, not soil)')
check(sorted(t_['soil']) == ['m', 's', 'n'] or sorted(t_['soil']) == sorted(['s', 'n', 'm']),
      f'tinted: the plain soils and mud ({sorted(t_["soil"])}); not the road, the settlement\'s earth, a field, dry grass or rock')
t2_ = ng.far_tint_ids(['s', 'd'], INFO)
check(t2_['grass'] is None, 'no green grass kept: nothing to tint to (dry grass stays tan)')
cov_ = np.zeros((3, 4, 4), np.float32)
cov_[0] = 1.0                      # soil
flora_ = np.array([[0, 0.5, 1, 1]] * 4, np.float32)
ok_t = np.ones((4, 4), bool)
ok_t[3] = False
saved = ng.FAR_TINT[0]
try:
    ng.FAR_TINT[0] = 0.5
    mv = ng.far_tint(cov_, [0], 2, flora_, ok_t)
    check(abs(float(cov_[0, 0, 2]) - 0.5) < 1e-6 and abs(float(cov_[2, 0, 2]) - 0.5) < 1e-6, 'full flora cover: half the soil goes to grass')
    check(abs(float(cov_[0, 0, 1]) - 0.75) < 1e-6 and float(cov_[0, 0, 0]) == 1.0, 'half the cover: a quarter; none: no change')
    check(float(cov_[0, 3, 3]) == 1.0, 'not where never-bare may not grass (a settlement, a road)')
    check(np.allclose(cov_.sum(0), 1.0) and abs(mv - float(cov_[2].sum())) < 1e-4, 'weight only moves: the sum stays')
finally:
    ng.FAR_TINT[0] = saved
check(ng.FAR_TINT[0] == 0.0, 'the tint is off by default')

RUN = r'C:/Users/tjgg2/cwe_fb2/runs/run7_w2'
if os.path.exists(os.path.join(RUN, 'land_growth_furlongs.npz')):
    import land_growth_build as lgb
    meta = json.load(open(os.path.join(RUN, 'land_growth_landuse.json')))
    cfg = dict(dir=RUN, cx0=float(meta['origin'][0]), cy0=float(meta['origin'][1]), sp=float(meta['sp']))
    lu = np.load(os.path.join(RUN, 'land_growth_landuse.npy'), mmap_mode='r')
    ar = np.argwhere(np.asarray(lu) == lgb.LU.index('arable'))
    t2 = np.arange(-150, 150, 2.0)
    for i0, j0 in ar[np.linspace(0, len(ar) - 1, 25).astype(int)]:
        Xr, Yr = np.meshgrid(cfg['cx0'] + j0 * cfg['sp'] + t2, cfg['cy0'] + i0 * cfg['sp'] + t2)
        land = np.ones(Xr.shape, bool)
        f_lg = lgb.masks(Xr, Yr, land, cfg)['field']
        if f_lg.sum() > 500:
            break
    f_ng = ng.lg_field_mask(Xr, Yr, cfg)
    check(f_lg.any(), f'the test window holds land growth\'s field ({int(f_lg.sum())} texels)')
    check(not (f_lg & ~f_ng).any(), 'lg_field_mask holds every texel of land growth\'s field (never grassed over)')
    check(float(f_ng.mean()) < 0.98, f'and is not the whole window ({float(f_ng.mean()):.2f})')
else:
    print('SKIP lg_field_mask: run7_w2 not on this machine')
print('never_bare_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
