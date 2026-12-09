"""--ground-patches (R-155 gap 1b): native_ground.patch_ids, patch_fields, patch_weights and ground_patches on made-up nodes. Off (0)
changes nothing.
    python ground_patches_test.py
"""
import os
import sys
import types

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


check(ng.GROUND_PATCHES[0] == 0.0, 'off by default')
INFO = {'g': dict(role='grass_flat', tex='ground_grass_soil_a_d'), 'h': dict(role='short_grass', tex='ground_grass_b_d'),
        's': dict(role='base_soil', tex='ground_soil_a_d'), 'r': dict(role='road', tex='ground_mud_b_d'),
        'm': dict(role='base_soil', tex='ground_mud_a_d'), 'k': dict(role='rock', tex='rock_cliff_b_d'),
        'st': dict(role='grass_flat', tex='ground_grass_rock_a_d'), 'd': dict(role='dry_grass', tex='ground_drygrass_a_d'),
        'e': dict(role='settlement', tex='ground_earth'), 'p': dict(role='base_soil', tex='plowed_field_a_d')}
pi = ng.patch_ids(list(INFO), INFO)
check(sorted(pi['hosts']) == ['g', 'h'], f'hosts: the green grasses, not the stony grass or dry grass ({sorted(pi["hosts"])})')
check(pi['kinds'] == {'soil': 's', 'stony': 'st', 'mud': 'm', 'dry': 'd'},
      f'kinds from the node\'s own kept textures; never the road\'s mud, the settlement\'s earth, rock or a field ({pi["kinds"]})')
pi2 = ng.patch_ids(['g', 's'], INFO)
check(pi2['kinds'] == {'soil': 's'}, 'a node without stony, mud or dry grass: only soil patches (no fold)')

# a made-up hill: a valley with a stream on the south side, a crest to the north
res, step = 257, 1.0
t = np.arange(res) * step
X, Y = np.meshgrid(t + 1000.0, t + 2000.0)
Hs = 10.0 + 8.0 * np.sin((Y - 2000.0) / res * np.pi) ** 2
slope = np.degrees(np.arctan(np.hypot(*np.gradient(Hs, step))))
lap = (ng.box_blur(Hs[None], 40)[0] - Hs).astype(np.float32)
P = types.SimpleNamespace(W=None, cy0=0.0, cx0=0.0, sp=1.0)
f = ng.patch_fields(P, X, Y, Hs, slope, lap, sea=10.5)
check(float(f['p_wet'][:8].mean()) > 0.6 and float(f['p_wet'][120:136].mean()) < 0.2, 'wet by the water (the low edge), dry on the crest')
check(float(f['p_crest'][120:136].mean()) > float(f['p_crest'][:8].mean()), 'the crest is convex, the hollow is not')
check(float(f['p_south'][40:80].mean()) > 0.3 and float(f['p_south'][180:220].mean()) < 0.05,
      'south-facing: the slope rising to the north faces south; the far side faces north')
w = ng.patch_weights(f, X, Y, 1.0)
check(float(w['mud'][:8].max()) > 0.2 and float(w['mud'][120:136].max()) == 0.0, 'mud only where wet')
check(float(w['dry'][:8].max()) == 0.0, 'no dry grass by the water')
tot = sum(w.values())
check(float(tot.max()) <= ng.PATCH_MAX + 1e-5, f'all kinds together at most {ng.PATCH_MAX} of the host')
on = tot > 0.15
check(0.05 < float(on.mean()) < 0.6, f'patches, not a carpet: {float(on.mean()):.0%} of the node takes any')
row = on[100]
runs = np.diff(np.flatnonzero(np.diff(np.concatenate([[0], row.astype(int), [0]]))))[::2]
check(len(runs) and 1.5 < float(np.median(runs)) * step < 20.0, f'metre-scale patches (median run {float(np.median(runs)) * step:.1f} m)')
w0 = ng.patch_weights(f, X, Y, 0.0)
check(all(float(v.max()) == 0.0 for v in w0.values()), 'scale 0: no patch')

cov = np.zeros((6, res, res), np.float32)
cov[0] = 0.7     # host grass_flat
cov[1] = 0.3     # host short grass
ok = np.ones((res, res), bool)
ok[:, :20] = False
before = cov.sum(0).copy()
moved = ng.ground_patches(cov, [0, 1], {'soil': 2, 'stony': 3, 'mud': 4, 'dry': 5}, w, ok)
check(np.allclose(cov.sum(0), before, atol=1e-5), 'weight only moves: the sum stays')
check(float(cov[2:, :, :20].max()) == 0.0 and np.allclose(cov[0, :, :20], 0.7), 'not where the ground mask says no (a road, a settlement)')
check(sum(moved.values()) > 0 and abs(float(cov[2:].sum()) - sum(moved.values())) < 1e-2 * max(1.0, sum(moved.values())), 'the stats are the weight moved')
check(np.allclose(cov[0] / np.maximum(cov[0] + cov[1], 1e-6), 0.7, atol=1e-4), 'the hosts give up in proportion')
# the ways stay readable (the user on rm89p17, 12-02): never-bare's and the patches' ground keeps off every way, its core and 1.5 m
res2, tx = 101, 0.5
t2 = np.arange(res2) * tx
X2, Y2 = np.meshgrid(t2, t2)
ways = np.zeros((res2, res2), bool)
ways[:, 50] = True                                     # a footpath's line, under 0.5 cover: only 'ways' knows it
pt = object.__new__(ng.Painter)
pt.s = {'forest_floor': 0, 'trees_conifer': 1, 'trees_broadleaf': 2, 'trees_dry': 3}
pt._v = dict(X=X2, Y=Y2, assigned=np.ones((res2, res2), bool), clear=np.ones((res2, res2), np.float32),
             town=np.ones((res2, res2), np.float32), ff0=np.zeros((res2, res2), np.float32), ways=ways)
saved = ng.GROUND_PATCHES[0]
try:
    ng.GROUND_PATCHES[0] = 1.0
    pt._palette_keep(np.zeros((4, res2, res2), np.float32))
    ok2 = pt._v['bare_ok']
    off = ~ok2[50]
    width = float(off.sum()) * tx
    check(not ok2[:, 50].any() and 2.5 <= width <= 4.5, f'a way and {ng.WAYS_KEEP_MARGIN:g} m each side kept off ({width:.1f} m wide)')
    check(bool(ok2[:, :40].all() and ok2[:, 60:].all()), 'the rest of the meadow may take patches and grass')
finally:
    ng.GROUND_PATCHES[0] = saved
print('ground_patches_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
