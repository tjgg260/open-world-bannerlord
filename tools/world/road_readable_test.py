"""--road-readable (R-154 step 2): native_ground.Painter.road_mask on straight ways with the readable widths, without a world.
A road's carriageway 5.5 m at full weight with its margin to 7.5 m, a lane its own 3 m way, a track a worn 1.9 m strip; with
--road-kit the fringe on lanes and tracks too; off, nothing changes.
    python road_readable_test.py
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
        self.roads = [dict(pts=np.asarray(s['pts'], np.float64), tier=s['tier'], surface='road', flags=s.get('flags', []))
                      for s in segs]
        self.road_bb = [(r['pts'][:, 0].min(), r['pts'][:, 1].min(), r['pts'][:, 0].max(), r['pts'][:, 1].max()) for r in self.roads]


T = 0.5                 # a fine texel, so widths read to half a metre
RES = 129
Y0 = 32.0


def way(tier, flags=()):
    return dict(pts=[(0.0, Y0), (64.0, Y0)], tier=tier, flags=list(flags))


def widths(seg):
    st = Stub([seg])
    cov, clear = ng.Painter.road_mask(st, 0.0, 0.0, (RES - 1) * T, RES)
    tot = np.clip(sum(cov.values()), 0, 1)
    col = tot[:, RES // 2]
    full = float((col >= 0.95).sum() * T)
    anyc = float((col > 0.05).sum() * T)
    fr = getattr(st, '_fringe', None)
    return full, anyc, (float((fr[:, RES // 2] > 0.5).sum() * T) if fr is not None else 0.0)


saved = (dict(ng.WAYS), ng.ROAD_TIERS[0], ng.ROAD_READABLE[0], ng.ROAD_KIT[0], ng.FLORA_PALETTES[0])
try:
    ng.ROAD_TIERS[0] = 1
    ng.ROAD_KIT[0] = 1
    ng.FLORA_PALETTES[0] = 0
    check(ng.way_kind(way(3, ('land_growth', 'lane'))) == 'track', 'off: a land lane paints as a track, as before')
    f0, a0, fr0 = widths(way(2))
    lf0, la0, lfr0 = widths(way(3, ('land_growth', 'lane')))
    ng.ROAD_READABLE[0] = True
    ng.WAYS.update(ng.WAYS_READABLE)
    check(ng.way_kind(way(3, ('land_growth', 'lane'))) == 'lane', 'on: a lane is its own kind')
    f1, a1, fr1 = widths(way(2))
    check(5.0 <= f1 <= 6.5 and f1 > f0, f'on: a road\'s full-weight carriageway {f1:.1f} m (was {f0:.1f})')
    check(7.0 <= a1 <= 8.5, f'on: the road and its trodden margin {a1:.1f} m wide')
    lf1, la1, lfr1 = widths(way(3, ('land_growth', 'lane')))
    check(2.5 <= lf1 <= 3.5 and lf1 > lf0, f'on: a lane 3 m at full weight ({lf1:.1f} m; as a track it was {lf0:.1f})')
    check(lfr1 > 0 and lfr0 == 0.0, f'on: the fringe lines a lane too ({lfr1:.1f} m of band across; off {lfr0:.1f})')
    tf1, ta1, tfr1 = widths(way(3, ('land_growth', 'track')))
    check(1.5 <= ta1 <= 3.5 and tfr1 > 0, f'on: a track a worn strip ({ta1:.1f} m any cover), the fringe beside it')
    pf1, pa1, pfr1 = widths(way(3, ('land_growth', 'footpath')))
    check(pfr1 == 0.0, 'on: no fringe on a footpath')
    check(fr1 > 0, 'on: the road keeps its fringe')
    import graph_roads
    check(graph_roads.kind_of(dict(rank='lane', tier=2)) == 'lane' and graph_roads.kind_of(dict(rank='road', tier=2)) == 'road',
          'on: a graph edge ranked lane paints its gaps as a lane')
    ng.ROAD_READABLE[0] = False
    check(graph_roads.kind_of(dict(rank='lane', tier=2)) == 'track', 'off: a graph lane\'s gaps paint as a track, as before')
    ng.ROAD_READABLE[0] = True
finally:
    ng.WAYS.clear()
    ng.WAYS.update(saved[0])
    ng.ROAD_TIERS[0], ng.ROAD_READABLE[0], ng.ROAD_KIT[0], ng.FLORA_PALETTES[0] = saved[1:]
check(ng.ROAD_READABLE[0] is False, 'off by default')
# --road-tree-line: an Empire highway's rows past its corridor; off, none (as before: the painter never had the culture)
seg_ = [dict(pts=[(0.0, Y0), (32.0, Y0), (64.0, Y0)], tier=1, flags=[], culture='empire')]
check(ng.painter_roads(seg_, (), 0.0, 0.0)[0].get('culture') is None, 'off: the painter\'s road dicts carry no culture, as before')
saved_t = (ng.ROAD_TREE_LINE[0], ng.ROAD_TIERS[0])
try:
    ng.ROAD_TREE_LINE[0] = True
    ng.ROAD_TIERS[0] = 1
    pr_ = ng.painter_roads(seg_, (), 0.0, 0.0)
    check(pr_[0].get('culture') == 'empire', 'on: the painter gets the road\'s culture')
    st_ = Stub([])
    st_.roads = [dict(pr_[0])]
    st_.road_bb = [(0.0, Y0, 64.0, Y0)]
    ng.Painter.road_mask(st_, 0.0, 0.0, (RES - 1) * T, RES)
    tl_ = getattr(st_, '_tree_line', None)
    col_ = tl_[:, RES // 2] if tl_ is not None else np.zeros(RES)
    on_ = np.nonzero(col_ > 0.3)[0] * T - Y0
    near_ = float(np.abs(on_).min()) if len(on_) else 0.0
    check(tl_ is not None and near_ >= ng.Painter.ROAD_CLEAR[1] + ng.TREE_LINE_OFF - ng.TREE_LINE_WIDTH / 2 - T,
          f'on: the tree line stands past the cleared corridor ({near_:.1f} m from the centre; corridor {ng.Painter.ROAD_CLEAR[1]:g} m)')
    st2_ = Stub([])
    st2_.roads = [dict(pr_[0], culture='vlandia')]
    st2_.road_bb = st_.road_bb
    ng.Painter.road_mask(st2_, 0.0, 0.0, (RES - 1) * T, RES)
    check(getattr(st2_, '_tree_line', None) is None, 'on: not on a Vlandian highway')
finally:
    ng.ROAD_TREE_LINE[0], ng.ROAD_TIERS[0] = saved_t
print('road_readable_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
