"""--road-paint-tiers (D067): native_ground.Painter.road_mask on straight ways, without a world.

- Off: the old strips exactly as they were (a T2 4 m line at 0.8, a T3 track at 0.5; no verge).
- On: way_kind from land growth's flags and the tiers; a road's and a track's carriageway at full and 0.85 weight at a native
  battle scene's texel (1.59 m); the worn margin; a footpath's line; the verge out to WAYS' half widths; road_paved on a T1.
    python road_tiers_test.py
"""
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


class Stub:
    ROAD_STRIPS = ng.Painter.ROAD_STRIPS
    ROAD_CLEAR = ng.Painter.ROAD_CLEAR

    def __init__(self, segs):
        self.roads = [dict(pts=np.asarray(s['pts'], np.float64), tier=s['tier'], surface=s.get('surface', 'road'), kind=ng.way_kind(s))
                      for s in segs]
        self.road_bb = [(r['pts'][:, 0].min(), r['pts'][:, 1].min(), r['pts'][:, 0].max(), r['pts'][:, 1].max()) for r in self.roads]


def mask(seg, texel, tiers):
    ng.ROAD_TIERS[0] = 1 if tiers else 0
    size = 64 * texel
    res = 65
    st = Stub([seg])
    cover, clear = ng.Painter.road_mask(st, 0.0, 0.0, size, res)
    t = np.arange(res) * texel
    vg = getattr(st, '_verge', None)
    THIN[0] = vg[1] if vg is not None else None
    return cover, clear, (vg[0] if vg is not None else None), t


THIN = [None]   # the last mask's verge thinning (1 - WAYS' keep, where the verge is)


def across(a, t, y_line):
    """The column profile of a map across a way running along x at y_line: (value at the centre, distance where it ends)."""
    col = a[:, a.shape[1] // 2]
    i = int(np.argmin(np.abs(t - y_line)))
    on = np.nonzero(col > 0.05)[0]
    return float(col[i]), (float(max(abs(t[on[0]] - y_line), abs(t[on[-1]] - y_line))) if len(on) else 0.0)


def way(tier, flags=(), y=31 * 1628.0 / 1024, length=110.0):
    return dict(pts=[(0.0, y), (length, y)], tier=tier, flags=list(flags), surface='road')


# kinds
check(ng.way_kind(way(3, ('land_growth', 'footpath'))) == 'footpath', 'a land footpath is a footpath')
check(ng.way_kind(way(3, ('land_growth', 'lane'))) == 'track', 'a land lane paints as a track')
check(ng.way_kind(way(3, ('land_growth', 'track'))) == 'track', 'a land track is a track')
check(ng.way_kind(way(2, ('land_growth', 'road'))) == 'road', 'a land road is a road')
check(ng.way_kind(way(1)) == 'highway' and ng.way_kind(way(2)) == 'road' and ng.way_kind(way(3)) == 'track', 'the tiers: T1 highway, T2 road, T3 track')

T10 = 1628.0 / 1024
Y10 = 31 * T10
# off: the old strips, no verge
cov, clear, verge, t = mask(way(2), T10, False)
c, end = across(cov['road'], t, Y10)
check(abs(c - 0.8) < 1e-3 and verge is None, f'off: a T2 at 0.8 on its centre ({c:.2f}), no verge')
cov, clear, verge, t = mask(way(3, ('land_growth', 'footpath')), T10, False)
check('road_track' in cov and 'road_foot' not in cov, 'off: a land footpath is a T3 road_track, as before')

# on
cov, clear, verge, t = mask(way(2), T10, True)
c, end = across(cov['road'], t, Y10)
check(c > 0.99, f'on: a road at full weight on its centre ({c:.2f})')
check(3.0 < end < 5.0, f'on: the road and its margin end {end:.1f} m from the centre (3.5 m + a texel)')
vc, vend = across(verge, t, Y10)
check(vc > 0.99 and 5.0 < vend < 7.5, f'on: the road\'s verge {vend:.1f} m out (5.5 m + a texel)')
th, _ = across(THIN[0], t, Y10)
check(abs(th - 0.4) < 0.01, f'on: the road\'s verge thins its grass by {th:.2f} (keep 0.6)')
cov, clear, verge, t = mask(way(3, ('land_growth', 'lane')), T10, True)
c, end = across(cov['road'], t, Y10)
check(abs(c - 0.85) < 0.02 and 1.5 < end < 3.7, f'on: a lane as a track, 0.85 on its centre ({c:.2f}), ends {end:.1f} m out')
th, _ = across(THIN[0], t, Y10)
check(abs(th - 0.6) < 0.01, f'on: a track\'s verge thins its grass by {th:.2f} (keep 0.4)')
# a track meeting a road: the strongest thinning where the verges overlap, the road's move everywhere it reaches
ng.ROAD_TIERS[0] = 1
st_ = Stub([way(2), dict(pts=[(55.0, 0.0), (55.0, 100.0)], tier=3, flags=['land_growth', 'track'], surface='road')])
ng.Painter.road_mask(st_, 0.0, 0.0, 64 * T10, 65)
mv_, th_ = st_._verge
i_, j_ = int(round(Y10 / T10)), int(round(55.0 / T10))
check(abs(float(th_[i_, j_]) - 0.6) < 0.01 and float(mv_[i_, j_]) > 0.99, f'on: where a track crosses a road the verge thins by {float(th_[i_, j_]):.2f}')
cov, clear, verge, t = mask(way(3, ('land_growth', 'footpath')), T10, True)
check('road_foot' in cov and 'road' not in cov, 'on: a footpath paints its own line (road_foot), no margin')
c, end = across(cov['road_foot'], t, Y10)
check(0.6 < c <= 0.8 + 1e-3 and end < 2.5, f'on: the footpath\'s line {c:.2f} on its centre, ends {end:.1f} m out')
vc, vend = across(verge, t, Y10)
check(1.5 < vend < 3.7, f'on: the footpath\'s verge {vend:.1f} m out (2.0 m + a texel)')
cov, clear, verge, t = mask(way(1), T10, True)
p, _ = across(cov.get('road_paved', np.zeros((1, 1))), t, Y10)
r, rend = across(cov['road'], t, Y10)
check(p > 0.99 and r < 0.01 and rend > 3.5, f'on: a T1 paved at the core ({p:.2f}, road {r:.2f} under it), its gravel margin out to {rend:.1f} m')
# the old texel: a 4.5 m carriageway is 0.7 of a 6.36 m texel (x 1.25 in road_mask), so the centre stays under 1
cov, clear, verge, t = mask(way(2, y=32 * 1628.0 / 256, length=420.0), 1628.0 / 256, True)
c, _ = across(cov['road'], t, 32 * 1628.0 / 256)
check(c > 0.8, f'on at 6.36 m: a road\'s centre {c:.2f} (off: 0.46 coverage measured on rm89vc6)')
# the pebbles / earth_steppe caravan routes keep their streaks either way
s_ = way(3)
s_['surface'] = 'pebbles'
cov, clear, verge, t = mask(s_, T10, True)
check('pebbles' in cov and 'road' not in cov, 'on: a caravan route keeps its pebble streak')
# vc16 review: with --flora-palettes at a fine res, every way's core is a hard mask for the grass lists (road_mask's _wcore),
# whatever its paint weight; a footpath between two texels paints its line under 0.5
fp_ = ng.FLORA_PALETTES[0], ng.FLORA_PALETTE_RES[0]
ng.FLORA_PALETTES[0], ng.FLORA_PALETTE_RES[0] = 1, 513
for off_ in (0.0, 0.5):
    st_ = Stub([way(3, ('land_growth', 'footpath'), y=Y10 + off_ * T10)])
    ng.ROAD_TIERS[0] = 1
    cov_, _ = ng.Painter.road_mask(st_, 0.0, 0.0, 64 * T10, 65)
    wc_ = st_._wcore
    col_ = wc_[:, 32] >= 0.5
    w_ = float(col_.sum() * T10)
    lc_ = float(cov_['road_foot'][:, 32].max())
    check(wc_ is not None and col_.any() and w_ <= 3.3, f'way core: a footpath {off_:.1f} texel off-grid is hard over {w_:.1f} m (its line peaks {lc_:.2f})')
ng.FLORA_PALETTE_RES[0] = 129
st_ = Stub([way(3, ('land_growth', 'footpath'))])
ng.Painter.road_mask(st_, 0.0, 0.0, 64 * T10, 65)
check(st_._wcore is None, 'way core: none at 129 (the default unchanged)')
ng.FLORA_PALETTES[0], ng.FLORA_PALETTE_RES[0] = fp_
ng.ROAD_TIERS[0] = 0
print('road_tiers_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
