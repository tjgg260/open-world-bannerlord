"""--road-edges (R-154, 12-03): clean junctions (the carriageways alone within JUNCTION_R of 3+ way ends), the fringe on ~85 % of the
edge with slow breaks, the region's own grass in among it, weights 0.7..1, and the road_verge meshes x EDGE_SIZE once. No world.
    python road_edges_test.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng
import road_kit

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


# junction clusters: three ends meeting at (100, 100), a lone pair of ends at (300, 0)
roads = [dict(pts=np.array([[0.0, 100.0], [99.0, 100.0]])), dict(pts=np.array([[101.0, 101.0], [200.0, 100.0]])),
         dict(pts=np.array([[100.0, 98.0], [100.0, 0.0]])), dict(pts=np.array([[200.0, 0.0], [300.0, 0.0]])),
         dict(pts=np.array([[301.0, 0.0], [400.0, 0.0]]))]
c = ng.junction_centres(roads)
check(len(c) == 1 and np.hypot(*(c[0] - [100.0, 100.0])) < 2.0, f'one junction, at the three ends ({c.tolist()})')
check(len(ng.junction_centres(roads[3:])) == 0, 'two ends meeting (a way joined end to end) are no junction')
check(len(ng.junction_centres([])) == 0, 'no ways, no junctions')

# runs off the junction
pts = np.stack([np.arange(0.0, 201.0, 5.0), np.full(41, 100.0)], 1)
r = ng.runs_off(pts, c, ng.JUNCTION_R)
check(len(r) == 2 and all(np.hypot(q[:, 0] - c[0, 0], q[:, 1] - c[0, 1]).min() > ng.JUNCTION_R for q in r),
      f'a way through the junction: two runs, both off it ({[len(q) for q in r]} points)')
check(len(ng.runs_off(pts, np.zeros((0, 2)), ng.JUNCTION_R)) == 1, 'no junctions: the whole way')

# the fringe along 40 edges of 2 km, 60 m apart, with the painter's noises (one edge alone is too small a sample of the 45 m breaks)
x = np.arange(0.0, 2000.0, 0.8)
X, Y = np.meshgrid(x, np.arange(0.0, 2400.0, 60.0))
band = np.ones(X.shape, np.float32)
cover = np.zeros(X.shape, np.float32)
land = np.ones(X.shape, bool)
nz = lambda w, seed: ng.noise_cdf(ng.vnoise(X, Y, w, seed), 1)
args = (nz(road_kit.FRINGE_RUN, 4131), nz(ng.EDGE_FRINGE_GAP, 4133), nz(ng.EDGE_KIND_RUN, 4135), nz(ng.EDGE_KIND_RUN * 0.6, 4137))
fm, reg, w = ng.edge_fringe(band, cover, land, *args, np.ones(X.shape), np.zeros(X.shape))
share = float(fm.mean())
check(0.78 <= share <= 0.9, f'the fringe on ~85 % of the edge ({share:.1%}; the old fringe 60 %)')
col = fm[0]
gaps = np.diff(np.flatnonzero(np.diff(col.astype(int)) != 0))
check(len(gaps) > 20, f'with breaks along it ({len(gaps)} run ends in 2 km): not a planted hedge line')
check(0.3 <= float(reg[fm].mean()) <= 0.6, f'a damp way: meadow grass on part of the fringe ({float(reg[fm].mean()):.0%})')
fm2, reg2, _ = ng.edge_fringe(band, cover, land, *args, np.zeros(X.shape), np.zeros(X.shape))
check(not reg2.any() and np.array_equal(fm, fm2), 'a way in no damp or dry region: the verge mix alone, the same tufts')
check(float(w.min()) >= ng.EDGE_WEIGHT_MIN - 1e-6 and float(w.max()) <= 1.0 and float(w.std()) > 0.05,
      f'the tufts\' weights vary ({w.min():.2f}..{w.max():.2f})')
fm3, _, _ = ng.edge_fringe(band, np.full(X.shape, 0.8, np.float32), land, *args, np.zeros(X.shape), np.zeros(X.shape))
check(not fm3.any(), 'none on the carriageway (the ways\' cover over road_kit.FRINGE_COVER)')

# the verge role's sizes, once
before = [m[3:5] for m in ng.ROAD_VERGE_DEF['opt']['meshes_extra']]
ng.apply_road_edges()
ng.apply_road_edges()
after = [m[3:5] for m in ng.ROAD_VERGE_DEF['opt']['meshes_extra']]
check(all(abs(a[0] - b[0] * ng.EDGE_SIZE) < 0.01 and abs(a[1] - b[1] * ng.EDGE_SIZE) < 0.01 for a, b in zip(after, before)),
      f'the road_verge meshes x{ng.EDGE_SIZE:g}, once (tall grass {after[0][0]:g}-{after[0][1]:g})')

# the widths: a road 4.5 m with a 0.5 m trodden margin each side, no verge thinning
rd = ng.WAYS_EDGES['road']
check(abs(2 * rd[0] - 4.5) < 1e-6 and abs(rd[2] - rd[0] - 0.5) < 1e-6 and rd[6] == 1.0,
      f'road {2 * rd[0]:g} m, margin to {2 * rd[2]:g} m, the verge keeps all its flora')

for kind_, v_ in sorted(ng.WAYS_EDGES.items()):
    band_ = v_[4] + road_kit.FRINGE_OUT - (v_[2] + ng.EDGE_SHOULDER)
    check(band_ >= 2.25, f'{kind_}: the fringe band past the {ng.EDGE_SHOULDER:g} m shoulder {band_:g} m wide (p17f: a 1 m band vanished)')
fs_, _, _ = ng.edge_fringe(band, cover, land, *args, np.zeros(X.shape), np.zeros(X.shape), shoulder=np.ones(X.shape))
check(not fs_.any(), 'no fringe on the trodden shoulder (p17g: it stood from the carriageway\'s edge and closed the road)')

# the painter: inside the junction only the carriageway is drawn
pt = object.__new__(ng.Painter)
pt.roads = [dict(r, tier=2, kind='road', culture='battania') for r in roads[:3]]
pt.road_bb = [(q['pts'][:, 0].min(), q['pts'][:, 1].min(), q['pts'][:, 0].max(), q['pts'][:, 1].max()) for q in pt.roads]
saved = (ng.ROAD_EDGES[0], ng.ROAD_KIT[0], dict(ng.WAYS), ng.ROAD_TIERS[0])
try:
    ng.ROAD_EDGES[0], ng.ROAD_KIT[0], ng.ROAD_TIERS[0] = True, True, 1
    ng.WAYS.update(ng.WAYS_EDGES)
    cov_, clear_ = pt.road_mask(60.0, 60.0, 80.0, 101)
    k = 100 / 80.0
    at = lambda a, x_, y_: float(np.asarray(a)[int(round((y_ - 60) * k)), int(round((x_ - 60) * k))])
    vg = pt._verge[0] if pt._verge is not None else np.zeros((101, 101))
    check(at(cov_['road'], 95.0, 100.0) > 0.5, 'the carriageway runs into the junction')
    check(at(vg, 95.0, 102.0) == 0.0 and at(pt._fringe, 95.0, 103.0) == 0.0, 'no verge or fringe beside it inside the junction')
    check(at(vg, 70.0, 102.0) > 0.0, 'the verge beside the road off the junction')
    sh_ = pt._shoulder if pt._shoulder is not None else np.zeros((101, 101))
    check(at(sh_, 70.0, 103.0) > 0.5 and at(sh_, 95.0, 103.0) == 0.0,
          'the trodden shoulder beside the road off the junction (3 m out), none inside the junction')
    check('fringe_wet' in pt._fringe_kind and at(pt._fringe_kind['fringe_wet'], 70.0, 103.0) > 0.0,
          'a Battanian road\'s fringe is the damp kind')
finally:
    ng.ROAD_EDGES[0], ng.ROAD_KIT[0], ng.ROAD_TIERS[0] = saved[0], saved[1], saved[3]
    ng.WAYS.clear()
    ng.WAYS.update(saved[2])

# the fringe is not ground the flora palettes keep (p17g: road_verge 0.1 % -- _write_node zeroed every flora role and extra on keep,
# and the fringe stands where the ways' cover is under 0.5, i.e. always on keep)
Xk, Yk = np.meshgrid(np.arange(0.0, 40.0, 2.0), np.arange(0.0, 20.0, 2.0))
fr = np.zeros(Xk.shape, bool)
fr[:, 5:8] = True


def keep_with(on):
    pk = object.__new__(ng.Painter)
    pk.s = {'forest_floor': 0, 'trees_conifer': 1, 'trees_broadleaf': 2, 'trees_dry': 3}
    pk._v = dict(X=Xk, Y=Yk, assigned=np.ones(Xk.shape, bool), clear=np.ones(Xk.shape, np.float32),
                 town=np.ones(Xk.shape, np.float32), ff0=np.zeros(Xk.shape, np.float32))
    if on:
        ng.place_flora(pk._v, fr)
    sv = (ng.ROAD_EDGES[0], ng.NEVER_BARE[0], ng.GROUND_PATCHES[0])
    try:
        ng.ROAD_EDGES[0], ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = on, 0, 0
        pk._palette_keep(np.zeros((4,) + Xk.shape, np.float32))
    finally:
        ng.ROAD_EDGES[0], ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = sv
    return pk._v['keep']


pk2 = object.__new__(ng.Painter)
pk2.s = {'forest_floor': 0, 'trees_conifer': 1, 'trees_broadleaf': 2, 'trees_dry': 3}
pk2._v = dict(X=Xk, Y=Yk, assigned=np.ones(Xk.shape, bool), clear=np.ones(Xk.shape, np.float32),
              town=np.ones(Xk.shape, np.float32), ff0=np.zeros(Xk.shape, np.float32), shoulder=fr.copy())
sv2 = (ng.NEVER_BARE[0], ng.GROUND_PATCHES[0])
try:
    ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = 0, 0
    pk2._palette_keep(np.zeros((4,) + Xk.shape, np.float32))
finally:
    ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = sv2
check(not pk2._v['keep'][fr].any(), 'the trodden shoulder is off keep too: no native grass on it')

import placed_gate as pg  # noqa: E402
log_ = ('builder args: M scene --road-edges --road-kit\n'
        'native ground: placed layers: road_verge 0.7000% of 36 nodes, way_flora 40.0000% of 30 nodes (36 nodes)\n')
rows_ = {r['what']: r['state'] for r in pg.judge(pg.parse(log_))}
check(rows_.get('flora on the ways') == 'FAIL', f'placed_gate: flora on the ways over its ceiling fails ({rows_.get("flora on the ways")})')
rows_ = {r['what']: r['state'] for r in pg.judge(pg.parse(log_.replace('40.0000', '3.0000')))}
check(rows_.get('flora on the ways') == 'PASS', 'and passes under it')

k_on, k_off = keep_with(True), keep_with(False)
check(k_off.all(), 'off: the fringe texels are keep, as before (where the writer zeroed the fringe)')
check(not k_on[fr].any() and k_on[~fr].all(), 'on: keep leaves the fringe\'s tufts out (the fringe stands, native grass elsewhere)')

print('road_edges_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
