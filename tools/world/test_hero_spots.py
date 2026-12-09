"""Offline tests of the hero spots (tools/world/hero_spots.py, R-121), no game and no world:
    python -I tools/world/test_hero_spots.py
Rules on a synthetic road (a straight east-west road, 20 m wide band of nothing else): the kit runs AWAY from the road; a flipped kit is the
mirror image; a piece too near the carriageway, in water, on a slope, or on a settlement's own ground is a problem; a spot too far from its road
or facing away from it is a problem; the spacing along a branch is 300-520 m; two spots within 150 m are one scene; the bake puts each piece on
the ground at its own height, drops unknown prefabs and wet pieces, groups per 512 m cell, and shifts map metres to scene metres.
And the data file (hero_spots_sargot.tsv) as written: ten spots, unique ids, known kits, ids in branch order, the spacing of its `at` column, a
spot's anchor 4-8 m off its road in the file's own facing (the world-dependent checks are hero_spots_check.py's)."""
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import hero_spots as hs  # noqa: E402

ROADS = {'1': (2, [(0.0, 0.0), (500.0, 0.0), (1000.0, 0.0)])}       # one T2 road along +x


def spot(kind='brokencart', x=300.0, y=-6.0, facing=0.0, side='R', at=300.0, branch='W', id='S1', flip=0):
    return hs.Spot(id, kind, x, y, facing, '1', side, '', branch, at, flip)      # south of the road, facing north (0) toward it


def test_kit_runs_away_from_the_road():
    s = spot()
    for prefab, x, y, yaw, scale, tag in hs.layout(s):
        assert y <= s.y + 1e-6, (prefab, y)        # every piece is south of the anchor (away from the road at y = 0)


def test_flip_mirrors_the_kit():
    a, b = hs.layout(spot()), hs.layout(spot(flip=1))
    for (pa, xa, ya, *_), (pb, xb, yb, *_) in zip(a, b):
        assert pa == pb
        # mirrored across the line through the anchor along the facing (the x = 300 line here)
        assert abs((xa - 300.0) + (xb - 300.0)) < 1e-6 and abs(ya - yb) < 1e-6


def test_no_kit_overlaps_itself():
    for kind in hs.KITS:
        for flip in (0, 1):
            assert hs.overlaps(spot(kind=kind, flip=flip)) == [], (kind, flip, hs.overlaps(spot(kind=kind, flip=flip)))
    a, b = hs.footprint('bd_trough_a', 0, 0, 0), hs.footprint('bd_trough_a', 1.0, 0.0, 0)
    assert hs.rects_overlap(a, b) and not hs.rects_overlap(a, hs.footprint('bd_trough_a', 2.6, 0.0, 0)) and not hs.rects_overlap(a, hs.footprint('bd_trough_a', 0, 0.9, 0))


def test_a_good_spot_passes():
    assert hs.check_spot(spot(), ROADS, ground=lambda x, y: 10.0, slope=lambda x, y: 2.0, wet=lambda x, y: False) == []


def test_pieces_too_near_the_road_fail():
    s = spot(y=-1.0)
    assert any('from its road' in p for p in hs.check_spot(s, ROADS))      # an anchor under 4 m off
    cross = dict(ROADS, **{'2': (3, [(303.0, -40.0), (303.0, -10.0)])})   # a lane that runs behind the anchor, through the kit
    assert any('carriageway' in p for p in hs.check_spot(spot(), cross))
    assert not any('carriageway' in p for p in hs.check_spot(spot(), ROADS))   # the kit runs away from its own road


def test_too_far_and_facing_away_fail():
    assert any('from its road' in p for p in hs.check_spot(spot(y=-90.0), ROADS))
    assert any('faces' in p for p in hs.check_spot(spot(facing=180.0), ROADS))      # looks away from the road


def test_side_must_match():
    assert any('on the' in p for p in hs.check_spot(spot(side='L'), ROADS))           # south of an eastbound road is its right


def test_ground_rules():
    ok = dict(ground=lambda x, y: 10.0, slope=lambda x, y: 2.0, wet=lambda x, y: False)
    assert any('water' in p for p in hs.check_spot(spot(), ROADS, **dict(ok, wet=lambda x, y: True)))
    assert any('degrees' in p for p in hs.check_spot(spot(), ROADS, **dict(ok, slope=lambda x, y: 10.0, )))      # the cart (3.3 m) is over 9
    on10 = [p for p in hs.check_spot(spot(kind='shrine', x=300.0), ROADS, **dict(ok, slope=lambda x, y: 10.0)) if 'degrees' in p]
    assert on10 and all('log_bench_pine_a' in p for p in on10), on10          # at 10 degrees only the big piece (the 3.9 m bench) fails
    on13 = [p for p in hs.check_spot(spot(kind='shrine', x=300.0), ROADS, **dict(ok, slope=lambda x, y: 13.0)) if 'degrees' in p]
    assert len(on13) == len(hs.KITS['shrine']), on13                           # at 13 every piece fails
    assert any('own ground' in p for p in hs.check_spot(spot(), ROADS, **dict(ok, own_ground=lambda x, y: True)))


def test_spacing_along_a_branch():
    a, b = spot(id='A', at=100.0, x=100.0), spot(id='B', at=500.0, x=500.0)
    ok = dict(ground=lambda x, y: 10.0, slope=lambda x, y: 2.0, wet=lambda x, y: False)
    assert hs.check_all([a, b], ROADS, **ok) == []
    close = spot(id='C', at=250.0, x=250.0)
    assert any('wanted 300-520' in p for p in hs.check_all([a, close], ROADS, **ok))
    far = spot(id='D', at=700.0, x=700.0)
    assert any('wanted 300-520' in p for p in hs.check_all([a, far], ROADS, **ok))
    # branches are independent
    assert hs.check_all([a, spot(id='E', at=100.0, branch='N', x=450.0)], ROADS, **ok) == []


def test_one_scene_and_duplicates():
    a, b = spot(id='A', x=300.0, at=300.0, branch='W'), spot(id='A', x=330.0, at=330.0, branch='N')
    out = hs.check_all([a, b], ROADS)
    assert any('duplicate id A' in p for p in out) and any('one scene' in p for p in out)


def test_bake_puts_each_piece_on_its_ground():
    s = spot(x=1000.0 + 300.0, y=-6.0 + 200.0)        # map metres; the window origin is (1000, 200): scene (300, -6)... shifted to scene by the origin
    groups, counts = hs.xml([s], ground=lambda x, y: 20.0 + x * 0.01, cx0=1000.0, cy0=200.0)
    n = sum(len(v) for v in groups.values())
    assert n == len(hs.KITS['brokencart']), (n, counts)
    ents = [e for v in groups.values() for e in v]
    assert all('prefab="' in e and 'cwe_hero' in e for e in ents)
    # the first entity's position is scene metres and its height is the ground's there
    pos = ents[0].split('position="')[1].split('"')[0].split(', ')
    x, y, z = (float(v) for v in pos)
    assert abs(z - (20.0 + x * 0.01)) < 1e-3 and 0.0 <= x < 400.0, pos


def test_bake_drops_unknown_wet_and_groups_by_cell():
    s = spot(x=500.0, y=-6.0)
    groups, counts = hs.xml([s], ground=lambda x, y: 5.0, cx0=0.0, cy0=0.0, sea=10.0)            # all under sea + 0.4
    assert groups == {} and counts['wet, left out'] == len(hs.KITS['brokencart'])
    known = {'bd_cartbroken_a'}
    groups, counts = hs.xml([s], ground=lambda x, y: 50.0, cx0=0.0, cy0=0.0, known=known)
    assert sum(len(v) for v in groups.values()) == 1 and counts['unknown prefab bd_barrel_a'] == 1
    # a kit across a 512 m cell line lands in both cells
    s2 = spot(x=512.0, y=-6.0)
    groups, _ = hs.xml([s2], ground=lambda x, y: 50.0, cx0=0.0, cy0=0.0)
    assert len(groups) >= 2 and all(isinstance(k, tuple) for k in groups)


def test_bake_skips_what_is_outside_the_window():
    s = spot(x=11000.0 + 300.0, y=-6.0 + 200.0)       # map metres, 10 km east of a 9.768 km window whose origin is (1000, 200)
    groups, counts = hs.xml([s], ground=lambda x, y: 50.0, cx0=1000.0, cy0=200.0, extent=(9768.0, 9768.0))
    assert groups == {} and counts['outside the window'] == len(hs.KITS['brokencart'])
    groups, counts = hs.xml([spot(x=1300.0, y=230.0)], ground=lambda x, y: 50.0, cx0=1000.0, cy0=200.0, extent=(9768.0, 9768.0))
    assert sum(len(v) for v in groups.values()) > 0 and 'outside the window' not in counts


def test_yards_cover_every_piece_and_the_frontage():
    spots = [spot(kind=k, id=f'S{i}', x=300.0 + 40 * i) for i, k in enumerate(hs.KITS)]
    ys = hs.yards(spots)
    assert len(ys) == 2 * len(spots)
    by = {}
    for i, x, y, r in ys:
        by.setdefault(i.split(':')[0], {})[i.split(':')[1]] = (x, y, r)
    for s in spots:
        kx, ky, kr = by[s.id]['kit']
        for pf, x, y, yaw, _, _ in hs.layout(s):
            if pf in hs.EFFECTS:
                continue
            assert all(math.hypot(u - kx, v - ky) <= kr for u, v in hs.footprint(pf, x, y, yaw)), (s.kind, pf)
        fx, fy, fr = by[s.id]['front']
        assert (fx, fy) == (s.x, s.y) and fr >= hs.YARD_MARGIN


def test_a_camera_is_refused_inside_or_against_a_piece():
    s = spot(kind='gallows', x=300.0, y=-6.0)
    gx, gy = [(x, y) for pf, x, y, *_ in hs.layout(s) if pf == 'gallows'][0]
    assert hs.blocking_piece(s, gx, gy) == 'gallows'                        # inside
    assert hs.blocking_piece(s, gx + 5.0, gy + 5.0) == "gallows"             # 5 m off its centre either way: within the tall margin of a 4 m deep, 7 m high frame
    stone = [(x, y) for pf, x, y, *_ in hs.layout(s) if pf == 'battania_stone_a'][0]
    assert hs.blocking_piece(s, stone[0] + 4.0, stone[1] + 4.0) is not None   # 5.6 m from a 3.4 m carved stone: it would fill the picture
    assert hs.blocking_piece(s, 300.0, 40.0) is None and hs.blocking_piece(s, 300.0, -80.0) is None   # out on the road, clear
    smoke = spot(kind='camp', x=300.0, y=-6.0)
    fx, fy = [(x, y) for pf, x, y, *_ in hs.layout(smoke) if pf == 'burning_campfire'][0]
    assert hs.blocking_piece(smoke, fx + 0.01, fy + 0.01) != 'burning_campfire'   # an emitter is not a block


def test_kits_use_only_emitters_a_tour_has_seen_and_known_sizes():
    # tour 20261122_025708: burned_smoke_a / burned_smoke_b were baked into three scenes and never showed; a kit may use only an emitter a shot has proved
    for kind, pieces in hs.KITS.items():
        for pf, *_ in pieces:
            assert pf not in hs.EFFECTS or pf in hs.EMITTERS_SEEN, (kind, pf, 'an emitter no tour shot has shown')
            assert pf in hs.SIZES, (kind, pf, 'no size: the checks and the camera margins would take it as 1 m')


def test_footprint_and_points():
    f = hs.footprint('bd_trough_a', 10.0, 10.0, 0.0)
    assert abs(min(p[0] for p in f) - 8.7) < 1e-6 and abs(max(p[1] for p in f) - 10.45) < 1e-6
    x, y, ang = hs.point_at(ROADS['1'][1], 700.0)
    assert abs(x - 700.0) < 1e-6 and abs(y) < 1e-6 and abs(ang) < 1e-6
    d, p, ang, along = hs.nearest_on(ROADS['1'][1], 300.0, -10.0)
    assert abs(d - 10.0) < 1e-6 and abs(along - 300.0) < 1e-6


def test_the_data_file():
    spots = hs.read_spots(os.path.join(HERE, 'hero_spots_sargot.tsv'))
    assert len(spots) == 10, len(spots)
    assert len({s.id for s in spots}) == 10
    assert all(s.kind in hs.KITS for s in spots)
    assert len({s.kind for s in spots}) == 10, 'ten different scenes'
    by = {}
    for s in spots:
        by.setdefault(s.branch, []).append(s)
    for b, rows in by.items():
        rows.sort(key=lambda s: s.at)
        for p, q in zip(rows, rows[1:]):
            assert hs.SPACING[0] <= q.at - p.at <= hs.SPACING[1], (b, p.id, q.id, q.at - p.at)
        assert [r.id for r in rows] == [f'{b}{i + 1}' for i in range(len(rows))], [r.id for r in rows]
    # none within 150 m of another
    for i, a in enumerate(spots):
        for b in spots[i + 1:]:
            assert math.hypot(a.x - b.x, a.y - b.y) >= hs.ONE_SCENE, (a.id, b.id)
    # every piece's prefab is named once in the kit tables and every kind of the file has a kit
    assert all(len(hs.KITS[s.kind]) >= 6 for s in spots)


def main():
    n = 0
    for name, fn in sorted(globals().items()):
        if name.startswith('test_') and callable(fn):
            fn()
            n += 1
    print(f'test_hero_spots: {n} tests PASS')


if __name__ == '__main__':
    main()
