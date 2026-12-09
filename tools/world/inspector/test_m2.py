"""Unit tests for the M2 rules (R-132): each on a small synthetic world with known answers. S1s uses the built tracer.
python -I test_m2.py -> PASS lines, ALL PASS / exit 1."""
import math
import os
import re
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import Lib, World, check, done, flat, stub  # noqa: E402
import rules  # noqa: E402
import siege  # noqa: E402

rules.WINDOW[0] = None
lib = Lib()
T = chr(9)

# ------------------------------------------------------------------- the siege layer on its own
G = flat(0.0); stub(G)
W = World([('town_X.pack', 'town_X/0/0', 'town_X', 'mesh', 'castle_wall_a', 'box', 0, 0, 0, 4),       # a peace wall 4 m high
           ('siege:town_X', 'siege/p/0/+0', 'town_X', 'siege', 'plank_wall', 'box', 0, 0, 4, 1),     # on the wall walk: held
           ('siege:town_X', 'siege/p/0/+1', 'town_X', 'siege', 'ladder_pile', 'box', 20, 0, 2, 1),   # 2 m over open ground
           ('siege:town_X', 'siege/p/0/+2', 'town_X', 'siege', 'tent_a', 'box', 30, 0, 0, 1),        # on the ground
           ('house.pack', 'house/0/0', 'v', 'mesh', 'house_a', 'box', 50, 0, 3, 1)],                 # a floating peace house
          markers=[('marker', 'sp_attacker', 30, 0, -1.0, 'siege:town_X', 'siege/p/0/+3', 'town_X'),
                   ('marker', 'sp_villager', 50, 0, -1.0, 'v.pack', 'v/0/1', 'v')])
JS = rules.judged_instances(W, kinds=('siege',))
check('judged_instances(siege): the three siege pieces only', [k for k, _ in JS] == [1, 2, 3])
check('judged_instances(peace): the siege layer not among them', all(not W.rows[k][1].startswith('siege:') for k, _ in rules.judged_instances(W)))
U = rules.underside('M', 'w', W, lib, [k for k, _ in JS], 'fine', 2, None, siege=True)
r, _ = rules.s1('M', 'w', W, lib, 'fine', idx=JS, U=U)
hit = {f['obj'].split(' ')[0] for f in r.findings}
check('S1s: the plank wall on the peace wall walk is held, the pile 2 m up floats, the tent stands', hit == {'ladder_pile'})
r2 = rules.s2('M', 'w', W, lib, 'fine', idx=JS, siege=True)
check('S2s judges the siege layer\'s spawn spot (1 m under), not the peace world\'s', [f['obj'] for f in r2.findings] == ['sp_attacker (town_X)'])
r3 = rules.s2('M', 'w', W, lib, 'fine', idx=[(4, 'native_building')])
check('S2 (peace) judges the peace spot, not the siege one', [f['obj'] for f in r3.findings] == ['sp_villager (v)'])

with tempfile.TemporaryDirectory() as M:
    rot = ['1', '0', '0', '0', '1', '0', '0', '0', '1']
    with open(os.path.join(M, 'native_props_w.tsv'), 'w', encoding='utf-8') as f:
        for nm, x in (('plank_wall', 0.0), ('ladder_pile', 20.02), ('ram_a', 70.0)):
            f.write(T.join(['prefab', nm, f'{x}', '0', '0'] + rot + ['bo', 'town_X', 's']) + chr(10))
        f.write(T.join(['prefab', 'house_a', '50', '0', '3'] + rot + ['bo', 'v', 'c']) + chr(10))
    r = siege.c3s(M, 'w', W)
    txt = ' | '.join(f['text'] for f in r.findings)
    check('C3s: the pack tent and spawn spot are pack only, the table ram only; plank wall and pile (2 cm) match; peace rows ignored',
          len(r.findings) == 2 and 'pack only: sp_attacker 1, tent_a 1' in txt and 'table only: ram_a 1' in txt and r.cov['judged'] == 7)

# ------------------------------------------------------------------- S6 S7 S8
import geometry  # noqa: E402
stretch = np.diag([1.0, 1.0, 2.0])
W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'barrel_a', 'barrel', 0, 0, 0, 1.0),         # native use: scale 1
           ('scene.xscene', 'scene/1:cs', '', 'scene:cwe_cs', 'barrel_a', 'barrel', 10, 0, 0, 3.0),  # ours at 3 times: finding
           ('scene.xscene', 'scene/2:cs', '', 'scene:cwe_cs', 'post_a', 'post', 20, 0, 0, stretch),  # stretched 2 times: finding
           ('tile_c1_1', 't/0/0', '', 'tile_c', 'crate_a', 'rock', 30, 0, 0, 400.0),                   # 400 m across: fail
           ('tile_c1_1', 't/1/0', '', 'tile_c', 'mountain_border_a', 'mountain_border_a', 40, 0, 0, 1.0),  # fail
           ('tile_c1_1', 't/2/0', '', 'tile_c', 'rock_a', 'rock', 50, 0, 0, 1.0),                     # the same rock twice:
           ('tile_c1_1', 't/3/0', '', 'tile_c', 'rock_a', 'rock', 50.02, 0, 0, 1.0),                  #  2 cm apart: S7
           ('tile_c1_1', 't/4/0', '', 'tile_c', 'rock_a', 'rock', 60, 0, 0, 1.0),
           ('tile_c1_1', 't/5/0', '', 'tile_c', 'rock_a', 'rock', 60.2, 0, 0, 1.0),                   # 20 cm: not a double
           ('farshell:town_X', 'f/0', 'town_X', 'farshell', 'barrel_a', 'barrel', 10, 0, 0, 9.0)])   # a copy: not judged
r = geometry.s6(W, lib)
kinds = sorted(f['id'].split(':')[1] for f in r.findings)
check('S6: ours scaled 3x and stretched 2x are findings, a 400 m rock (also scaled 400x) and a mountain_border piece fail; native and copies pass',
      kinds == ['border', 'huge', 'scale', 'scale', 'stretch'] and len(r.fails) == 2 and r.cov['judged'] == 5 and r.exempt_by == {'natural:rock': 4})
pud_mesh = np.array([[[-1, -0.5, 0], [1, -0.5, 0], [1, 0.5, 0]], [[-1, -0.5, 0], [1, 0.5, 0], [-1, 0.5, 0]]], np.float32)   # a 2 x 1 m puddle
Wp = World([('scene.xscene', 'scene/1:p', '', 'scene:cwe_road_puddles', 'puddles_a', 'puddles_a', 10, 0, 0, np.diag([0.63, 0.63, 1.0])),
            ('scene.xscene', 'scene/2:p', '', 'scene:cwe_road_puddles', 'puddles_a', 'puddles_a', 20, 0, 0, np.diag([1.38, 0.89, 1.0]))])
rp = geometry.s6(Wp, Lib({'puddles_a': pud_mesh}))
check('S6 on a flat mesh: its height scale is no stretch (0.63 0.63 1.00 passes); a 1.55 oval on the ground still is (vc11 plan 11-29)',
      [f['id'].split(':')[1] for f in rp.findings] == ['stretch'] and 'scene/2:p' in rp.findings[0]['id'])
import kinds as kinds_m  # noqa: E402
_rsrc = open(os.path.join(HERE, 'rules.py'), encoding='utf-8').read()
check("S1c / S2c leave a puddle to S1 / S2 (kinds coarse_skip 'near_cover'); a manure heap is still judged on the coarse ground",
      kinds_m.label('coarse_skip', 'puddles_c') == 'near_cover' and kinds_m.label('coarse_skip', 'bd_manure_a') is None
      and _rsrc.count("if ground == 'coarse' and kinds.label('coarse_skip'") == 2)
r = geometry.s7_doubles(W)
check('S7: the rock placed twice 2 cm apart is one double; 20 cm apart is not', len(r.findings) == 1 and 't/2/0' in r.findings[0]['text'])

with tempfile.TemporaryDirectory() as M:
    hdr = '# id cx cy ax ay bx by span kind nav tier culture deck' + chr(10)
    def br(i, ax, ay, bx, by, kind='stone', deck=10.0):
        return T.join([str(i), f'{(ax + bx) / 2}', f'{(ay + by) / 2}', f'{ax}', f'{ay}', f'{bx}', f'{by}', f'{math.hypot(bx - ax, by - ay):.1f}',
                       kind, '1', '2', '', f'{deck}']) + chr(10)
    with open(os.path.join(M, 'native_bridges_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(hdr + br(0, 0, 0, 20, 0) + br(1, 100, 0, 120, 0) + br(2, 200, 0, 220, 0)       # three within 150 m of each other
                + br(3, 2000, 0, 2040, 0) + br(4, 2005, 1, 2030, 1, 'timber', 10.5)               # a timber deck along a stone one
                + br(5, 5000, 0, 5010, 0))                                                        # alone
    r = geometry.s7(M, 'w')
    txt = ' | '.join(f['text'] for f in r.fails)
    check('S7b: the three bridges in 150 m are one tangle; the timber deck along the stone one is deck through deck (and a pair, no tangle)',
          len(r.fails) == 2 and 'a tangle: 3 bridges' in txt and 'deck through deck' in txt)
    with open(os.path.join(M, 'native_roads_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('0,0 1000,0' + chr(10))
    with open(os.path.join(M, 'native_settlements_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['town_X', 'town', '3000', '3000', '0', '0', '100']) + chr(10))
    W = World([('scene.xscene', 'scene/0:a', '', 'scene:cwe_cs', 'well', 'box', 500, 50, 0, 1),    # 50 m off the road: fine
               ('scene.xscene', 'scene/1:a', '', 'scene:cwe_cs', 'well', 'box', 500, 300, 0, 1),   # 300 m off: lone
               ('scene.xscene', 'scene/2:a', '', 'scene:cwe_cs', 'well', 'box', 3150, 3000, 0, 1), # 150 m from the town centre, 50 m out of its edge: fine
               ('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'well', 'box', 9000, 9000, 0, 1)])      # native: not judged
    r = geometry.s8(M, 'w', W)
    check('S8: the well 300 m from the road is lone; one 50 m off the road and one by the town are not; native pieces not judged',
          [f['place'] for f in r.findings] == ['(500,300)'] and r.cov['judged'] == 3)

# ------------------------------------------------------------------- S1's support chain
G = flat(0.0); stub(G)
plat = np.diag([4.0, 4.0, 1.0])
W = World([('v.pack', 'v/0/0', 'v', 'mesh', 'platform_a', 'box', 0, 0, 2.0, plat),     # a platform floating 2 m up (not judged)
           ('v.pack', 'v/1/0', 'v', 'mesh', 'house_a', 'box', 0, 0, 3.0, 1),           # a house on it: seated, not held
           ('v.pack', 'v/2/0', 'v', 'mesh', 'platform_a', 'box', 20, 0, 0.0, plat),    # a platform on the ground
           ('v.pack', 'v/3/0', 'v', 'mesh', 'house_a', 'box', 20, 0, 1.0, 1),          # a house on it: held
           ('v.pack', 'v/4/0', 'v', 'mesh', 'house_b', 'box', 40, 0, 0.0, 1)])         # a house on the ground
J = rules.judged_instances(W)
UU = rules.underside('M', 'w', W, lib, [k for k, _ in J], ('fine',), 2, None)
check('underside records the supporting piece: the house at (0,0) rests on the platform v/0/0', set(UU['fine'][1]['on']) == {0})
rules.extend_supports('M', 'w', W, lib, UU, ('fine',), 2, None)
check('extend_supports measures both platforms (the supports), and nothing else', 0 in UU['fine'] and 2 in UU['fine'])
held = rules.chain_held(UU['fine'])
check('chain_held: the platform on the ground and both houses on the ground or on it are held; the floating platform and its house are not',
      held[2] and held[3] and held[4] and not held[0] and not held[1])
r, _ = rules.s1('M', 'w', W, lib, 'fine', idx=J, U=UU['fine'])
ids = sorted(f['id'] for f in r.findings)
check('S1: the house on the floating platform is listed by the chain (a fail: the platform floats 2 m), and the platform as a support that floats',
      ids == ['S1:chain:v/1/0', 'S1:support:v/0/0'] and all(f['sev'] == 'fail' for f in r.findings))

# ------------------------------------------------------------------- the water rules
import grounds  # noqa: E402
import water  # noqa: E402
import water_field as wf  # noqa: E402


def rib(reach, k, x, y, W_, fall, lx, ly, rx, ry, zs):
    return T.join([str(reach), '0', str(k), f'{x}', f'{y}', f'{W_:.3f}', f'{lx}', f'{ly}', f'{rx}', f'{ry}', str(fall), '0', '2.5', '1']
                  + [f'{v:.3f}' for v in zs]) + chr(10)


class FakeField:
    """at_scene: river water at level `lv` inside x 0..200, |y| < 6; sea below y -500; dry elsewhere."""
    def __init__(self, lv=10.0):
        self.lv = lv

    def at_scene(self, x, y):
        if y < -500:
            return wf.SEA, None
        if 0 <= x <= 200 and abs(y) < 6:
            return wf.L, self.lv
        return wf.DRY, wf.DRY_LEVEL


with tempfile.TemporaryDirectory() as M:
    with open(os.path.join(M, 'water_ribbons_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('# header' + chr(10))
        f.write(rib(1, 0, 0, 0, 10.0, 0, 0, 5, 0, -5, [10.0] * 5))
        f.write(rib(1, 1, 10, 0, 10.0, 0, 10, 5, 10, -5, [10.0] * 5))
        f.write(rib(1, 2, 20, 0, 9.99, 0, 11, 5, 20, -5, [9.99] * 5))       # its left edge only 1 m from the last: pinched
        f.write(rib(1, 3, 30, 0, 9.98, 0, 30, -5, 30, 5, [9.98] * 5))      # banks swapped: a bow tie
        f.write(rib(1, 4, 40, 0, 7.98, 0, 40, 5, 40, -5, [7.98] * 5))      # 2 m in 10 m: a 20 % slope, no fall
        f.write(rib(1, 5, 50, 0, 7.97, 0, 50, 5, 50, -5, [7.97] * 5))
    G = flat(9.0); stub(G)                     # the ground 9 m: under the water's edge (10 m) by 1 m at sections 0-3
    r = water.w3(M, 'w')
    ids = sorted(f['id'].split(':')[1].split('/')[0] for f in r.findings)
    check('W3: a pinched quad, the swapped section: two bow ties (fails) and a 20 % slope away from a fall', ids == ['bow', 'bow', 'pinch', 'slope'] and len(r.fails) == 2, [(f['id'], f['text']) for f in r.findings])
    r = water.w4(M, 'w')
    hang = [f for f in r.fails if 'hangs' in f['text']]
    check('W4: the ground 1 m under the water\'s edge at sections 0-3 fails on both banks (8); at 7.98 m it meets the water',
          len(hang) == 8 and r.cov['judged'] == 12)
    # W10 and W11 on a fake field
    water.field = lambda M_, sc: FakeField(10.0)
    r = water.w10(M, 'w')
    off = {f['obj'] for f in r.findings}
    check('W10: sections at 7.98 and 7.97 m are off the field level (10 m); 10.0, 9.99 and 9.98 within 2 cm', off == {
        'reach 1 section 4', 'reach 1 section 5'}, [(f['obj'], f['text']) for f in r.findings])

    # W6: a plane 10 x 10 at level 10 over ground 9 (its rim hangs) and one at level 8 under ground 9 (buried)
    with open(os.path.join(M, 'water_planes_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['50', '50', '10.0', '10', '10']) + chr(10) + T.join(['80', '80', '8.0', '10', '10']) + chr(10))
    r = water.w6(M, 'w')
    check('W6: the plane over lower ground hangs (fail), the one under the ground is buried (fail)',
          sorted(f['id'].split(':')[1].split('/')[0] for f in r.fails) == ['buried', 'hang'])

    # W7: a bowl under the sea inland, and the open sea at the edge
    H = np.full((401, 401), 30.0, np.float32)
    H[:, :20] = 20.0                         # the open sea along the west edge
    H[200:220, 200:220] = 25.0               # an inland hollow under the sea (26.9): 10 x 10 m
    stub(grounds.Grid(H, -100, -100, 0.5, 'stub'), sea=26.9)
    r = water.w7(M, 'w')
    check('W7: the inland hollow (100 m2... under 200 m2 bar) is not listed; at 20 x 20 cells of 0.5 m = 100 m2', len(r.findings) == 0)
    H[150:250, 150:250] = 25.0               # 50 x 50 m: 2,500 m2
    stub(grounds.Grid(H, -100, -100, 0.5, 'stub'), sea=26.9)
    r = water.w7(M, 'w')
    check('W7: a 2,500 m2 inland sea is a finding; the edge sea is not', len(r.findings) == 1 and '2,500 m2' in r.findings[0]['obj'])

    # W5: a square shore: the land's edge along x = 0 for 100 m
    H = np.full((401, 401), 30.0, np.float32)
    H[:, :200] = 20.0
    stub(grounds.Grid(H, -100, -100, 0.5, 'stub'), sea=26.9)
    r = water.w5(M, 'w')
    check('W5: a straight lattice shore 200 m long is found', len(r.findings) >= 1 and 'straight lattice runs' in r.findings[0]['text'])
    noise = np.random.default_rng(3).normal(0, 3, (401, 401)).astype(np.float32)
    H2 = 26.9 + noise + np.linspace(-20, 20, 401)[None, :]
    stub(grounds.Grid(H2, -100, -100, 0.5, 'stub'), sea=26.9)
    check('W5: a rough natural shore has no straight run over 25 m', len(water.w5(M, 'w').findings) == 0)

    # W12: a 250 m span over dry ground with a deck 12 m over the ground at both ends; a short one over the river
    stub(flat(9.0, x0=-300, y0=-300, n=1201))
    with open(os.path.join(M, 'native_bridges_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['0', '125', '50', '0', '50', '250', '50', '250.0', 'stone', '1', '2', '', '21.0']) + chr(10))
        f.write(T.join(['1', '100', '0', '100', '-8', '100', '8', '16.0', 'stone', '1', '2', '', '12.0']) + chr(10))
    with open(os.path.join(M, 'water_ribbons_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('# header' + chr(10))
        f.write(rib(1, 0, 0, 0, 60.0, 0, 0, 5, 0, -5, [60.0] * 5) + rib(1, 1, 10, 0, 59.9, 0, 10, 5, 10, -5, [59.9] * 5))   # ends at 59.9 m
        f.write(rib(2, 0, 30, 0, 59.5, 0, 30, 5, 30, -5, [59.5] * 5) + rib(2, 1, 120, 0, 59.4, 0, 120, 5, 120, -5, [59.4] * 5))  # joined by 1, then on to 120 m
    open(os.path.join(M, 'water_planes_w.tsv'), 'w').close()
    r11 = [f['obj'] for f in water.w11(M, 'w').findings if f['obj'].startswith('reach')]
    check('W11: a reach ending at another river (a confluence) is fine; that river ending nowhere is listed', r11 == ['reach 2'], r11)
    r = water.w12(M, 'w')
    ids = sorted(f['id'].split(':')[1] for f in r.findings)
    check('W12: bridge 0 fails its 250 m span, is over dry ground, ramps at both ends; bridge 1 over the river (deck 12, water 10) passes',
          ids == ['dry/0', 'ramp/0/a', 'ramp/0/b', 'span/0'], [(f['id'], f['text']) for f in r.findings])

# ------------------------------------------------------------------- the road rules
import road_rules as roads  # noqa: E402
with tempfile.TemporaryDirectory() as M:
    with open(os.path.join(M, 'native_road_nodes_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['0', 'gate:a', '100', '-120']) + chr(10) + T.join(['1', 'gate:b', '100', '100']) + chr(10)
                + T.join(['2', 'x', '300', '0']) + chr(10) + T.join(['3', 'y', '400', '0']) + chr(10))
    line = ' '.join(f'100,{y}' for y in range(-100, 101, 4))
    with open(os.path.join(M, 'native_road_graph_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['0', 'T1', 'empire', 'road', '', '0', '1', line]) + chr(10))          # starts 20 m from node 0; crosses the river
        f.write(T.join(['1', 'T1', 'empire', 'track', '', '2', '3', '300,0 400,0']) + chr(10))   # over the hill
    H = np.full((1601, 1601), 9.0, np.float32)
    xs = np.arange(1601) * 0.5 - 300
    H[:, (xs >= 340) & (xs <= 360)] = 9.0 + (xs[(xs >= 340) & (xs <= 360)] - 340) * 0.5   # a 50 % ramp up 10 m
    H[:, xs > 360] = 19.0
    stub(grounds.Grid(H, -300, -300, 0.5, 'stub'), sea=-100.0)
    water.field = lambda M_, sc: FakeField(10.0)
    r = roads.r1(M, 'w')
    ids = sorted(f['id'].split(':')[1] for f in r.findings)
    check('R1: the road starts 20 m from its node (a gap), crosses the river with no bridge (a fail); the track climbs 50 %',
          ids == ['gap', 'slope', 'water'] and [f['id'].split(':')[1] for f in r.fails] == ['water'], [(f['id'], f['text']) for f in r.findings])
    with open(os.path.join(M, 'native_bridges_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['0', '100', '0', '100', '-8', '100', '8', '16.0', 'stone', '1', '2', '', '12.0']) + chr(10))
    r = roads.r1(M, 'w')
    check('R1: with a bridge over the river the crossing is the bridge\'s', not r.fails)
    W = World([('flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak', 'box', 100.5, 50, 9, 1),     # a tree on the road
               ('flora:r_0_0', 'c/t/1', '', 'flora_tree', 'tree_oak', 'box', 110, 50, 9, 1),      # 10 m off it
               ('scene.xscene', 'scene/0:r', '', 'scene:cwe_cs', 'rock_a', 'box', 99, 30, 9, 1),  # a rock of ours on it
               ('v.pack', 'v/0/0', 'v', 'mesh', 'house_a', 'box', 100, 70, 9, 1)])               # a house on it
    W.rows[0] = ('0', 'flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak')
    r = roads.r2(M, 'w', W)
    kinds = sorted(f['id'].split(':')[1] for f in r.findings)
    check('R2: the tree, the rock and the house in the carriageway are listed (the house fails); the tree 10 m off is not',
          kinds == ['building', 'prop', 'tree'] and len(r.fails) == 1, [(f['id'], f['text']) for f in r.findings])

# ------------------------------------------------------------------- S1's base band on a small prop (the siege sacks, 28 Nov)
G = flat(0.0); stub(G)
from fixtures import cube  # noqa: E402
sack = np.diag([0.6, 0.6, 0.6])
ring = np.array([[0.75 * np.cos(t), 0.75 * np.sin(t), 0.55] for t in np.linspace(0, 2 * np.pi, 17)[:-1]], np.float32)
layers = np.concatenate([cube() * np.array([0.8, 0.8, 1.0], np.float32), np.stack([ring, ring, ring], 1)])   # a sack: a box with a bulge at mid height
slib = Lib({'sack3': layers})                 # a sack with vertices every 6 cm up its side, as real props have
W = World([('scene.xscene', 'scene/0:a', '', 'scene:cwe_cs', 'sack_a', 'sack3', 0, 0, 0.0, sack),     # a 0.6 m sack on the ground
           ('scene.xscene', 'scene/1:a', '', 'scene:cwe_cs', 'sack_a', 'sack3', 5, 0, 0.5, sack)])    # one 0.5 m up
J = rules.judged_instances(W)
UU = rules.underside('M', 'w', W, slib, [k for k, _ in J], ('fine',), 2, None)
r, _ = rules.s1('M', 'w', W, slib, 'fine', idx=J, U=UU['fine'])
check('S1: a seated 0.6 m sack passes (its base band is a fifth of its height, not 0.5 m); one 0.5 m up is listed',
      [f['place'] for f in r.findings] == ['(5,0,0.5)'], [(f['place'], f['text']) for f in r.findings])

# ------------------------------------------------------------------- S4 clipping, S5 habitat
big = np.diag([10.0, 10.0, 6.0])
W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'house_a', 'box', 0, 0, 0, big),            # a house 10 x 10 x 6
           ('tile_c1_1', 't/0/0', '', 'tile_c', 'rock_a', 'box', 1, 1, 1, 2.0),                     # a tile rock inside it: clips
           ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'barrel_a', 'box', -2, -2, 0, 1.0),           # its own barrel inside: same owner
           ('tile_c1_1', 't/1/0', '', 'tile_c', 'rock_a', 'box', 30, 0, 0, 1.0),                    # far away
           ('flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak', 'box', 2, -2, 0, 1)])              # a tree in the house
W.n_base = 4
r = geometry.s4(W, lib)
ids = sorted(f['id'].split(':')[1] for f in r.findings)
check('S4: the tile rock inside the house clips it, the house\'s own barrel does not, the tree goes through its roof',
      ids == ['clip', 'roof'], [(f['id'], f['text']) for f in r.findings])

with tempfile.TemporaryDirectory() as M:
    H = np.full((401, 401), 10.0, np.float32)
    xs = np.arange(401) * 0.5 - 100
    H[:, xs > 50] = 10.0 + (xs[xs > 50] - 50) * 0.7          # a 35 deg slope east of x 50
    stub(grounds.Grid(H, -100, -100, 0.5, 'stub'), sea=-100.0)
    water.field = lambda M_, sc: FakeField(12.0)              # river water (12 m, over ground 10) at 0..200 x, |y| < 6
    hab = [dict(rx=re.compile('rock_cliff'), who='all', test='slope_min', value=12.0, exempt=re.compile('hideout'), why='cliff rock on flat ground'),
           dict(rx=re.compile('fishing'), who='all', test='water_max', value=40.0, exempt=None, why='fishing away from water'),
           dict(rx=re.compile('waterwell'), who='all', test='dry', value=0.0, exempt=None, why='well in water')]
    W = World([('tile_c1_1', 't/0/0', '', 'tile_c', 'rock_cliff_a', 'box', -50, 50, 10, 1),        # on the flat: listed
               ('tile_c1_1', 't/1/0', '', 'tile_c', 'rock_cliff_a', 'box', 80, 50, 31, 1),         # on the slope: fine
               ('hideout_x.pack', 'h/0/0', 'hideout_x', 'mesh', 'rock_cliff_b', 'box', -60, 60, 10, 1),   # a hideout's: exempt
               ('tile_c1_1', 't/2/0', '', 'tile_c', 'hut_fishing', 'box', 20, 30, 10, 1),          # 24 m from the river: fine
               ('tile_c1_1', 't/3/0', '', 'tile_c', 'hut_fishing', 'box', -80, -80, 10, 1),        # far from water: listed
               ('tile_c1_1', 't/4/0', '', 'tile_c', 'waterwell_a', 'box', 20, 0, 10, 1)])          # in the river: listed
    r = geometry.s5(M, 'w', W, hab)
    got = sorted(f['obj'] for f in r.findings)
    check('S5: a cliff rock on the flat, a fishing hut far from water and a well in the river; the hideout rock exempt',
          got == ['1 x cliff rock on flat ground (tile_c1_1)', '1 x fishing away from water (tile_c1_1)', '1 x well in water (tile_c1_1)']
          and r.cov['exempt'] == 1, got)
check('habitat.tsv loads', len(geometry.load_habitat()) >= 5)

# ------------------------------------------------------------------- stable ids, the known-red list, run against run
import datetime  # noqa: E402
import findings  # noqa: E402
a = [dict(rule='S1', sev='fail', obj='house_a (town_V1)', place='(4385.2,4424.9,51.0)', text='60% of its base over 0.3 m up'),
     dict(rule='W8', sev='finding', obj='hut (cwe_naval_rm89vc11__tile_c1_1)', place='(10,20)', text='0.3 m under'),
     dict(rule='S7b', sev='fail', obj='7 bridges', place='(2078,7032)', text='a tangle')]
b = [dict(rule='S1', sev='fail', obj='house_a (town_V1)', place='(4386.4,4425.6,52.0)', text='70% of its base over 0.3 m up'),   # moved 1.3 m
     dict(rule='W8', sev='finding', obj='hut (cwe_naval_rm89vc12__tile_c1_1)', place='(10,20)', text='0.4 m under'),            # next build
     dict(rule='S2', sev='finding', obj='well (scene.xscene)', place='(500,500)', text='60% under')]
findings.with_ids(a, 'cwe_naval_rm89vc11'); findings.with_ids(b, 'cwe_naval_rm89vc12')
check('stable ids: the same house 1.3 m off and the same hut in the next build keep their ids (world name out, 5 m snap)',
      a[0]['sid'] == b[0]['sid'] == 'S1:house_a (town_V1)@4385,4425' and a[1]['sid'] == b[1]['sid'], [x['sid'] for x in a + b])
c = findings.compare(a, b)
check('compare: the well is new, the bridge tangle fixed, the house and hut kept',
      [f['obj'] for f in c['new']] == ['well (scene.xscene)'] and [f['obj'] for f in c['fixed']] == ['7 bridges'] and len(c['kept']) == 2)
with tempfile.TemporaryDirectory() as d:
    kp = os.path.join(d, 'known.tsv')
    with open(kp, 'w', encoding='utf-8') as f:
        f.write(T.join(['S2', r'well \(scene', 'S5', '2026-11-28', '2026-12-03', 'D067: wells on roads']) + chr(10))
        f.write(T.join(['S1', r'house_a \(town_V1\)', 'S5', '2026-11-20', '2026-11-25', 'D078: Sargot seating']) + chr(10))
    known = findings.load_known(kp, today=datetime.date(2026, 11, 28))
    exp = findings.mark(b, known)
    c = findings.compare(a, b)
    check('known-red: the well is known (owner, until), not new; the house\'s row has expired and is reported',
          not c['new'] and [f['obj'] for f in c['known']] == ['well (scene.xscene)'] and [k['what'] for k in exp] == ['D078: Sargot seating'])
twin = [dict(rule='S7', sev='finding', obj='rock (tile)', place='(1,1)', text=''), dict(rule='S7', sev='finding', obj='rock (tile)', place='(1,1)', text='')]
findings.with_ids(twin)
check('stable ids: two identical things at one place get #1', [x['sid'] for x in twin] == ['S7:rock (tile)@0,0', 'S7:rock (tile)@0,0#1'])

# ------------------------------------------------------------------- the native baseline: matching a world piece to its own scene
import baseline  # noqa: E402
with tempfile.TemporaryDirectory() as M:
    old_dir = baseline.DIR
    baseline.DIR = os.path.join(M, 'baseline')
    os.makedirs(baseline.DIR)
    with open(os.path.join(M, 'native_settlements_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['town_X', 'town', '1000', '2000', '0', '0', '150', '150', 'vlandia_town_q']) + chr(10))
    with open(os.path.join(M, 'native_wall_levels_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['town_X', 'level_2']) + chr(10))
    os.makedirs(os.path.join(M, 'StreamPacks', 'w'))
    xml = (b'<scene><entities><game_entity name="cwe_piece_town_X_0000" mobility="0"><transform position="1000.0, 2000.0, 50.0" '
           b'rotation_euler="0.0, 0.0, 1.5707963"/></game_entity></entities></scene>')
    with open(os.path.join(M, 'StreamPacks', 'w', 'town_X.pack'), 'wb') as f:
        f.write(b'w__town_X__0000' + bytes([10]) + str(len(xml)).encode() + bytes([10]) + xml)
    with open(os.path.join(M, 'baseline', 'vlandia_town_q__level_2.tsv'), 'w', encoding='utf-8') as f:
        f.write('# name x y z share gap_med gap_p75 under' + chr(10))
        f.write(T.join(['house_a', '10.000', '20.000', '5.000', '0.600', '1.200', '1.500', '40']) + chr(10))   # floats as authored
        f.write(T.join(['house_a', '30.000', '20.000', '5.000', '0.000', '0.000', '0.050', '40']) + chr(10))
    BL = baseline.Baselines(M, 'w')
    # native (10, 20) turned 90 deg about z and moved by (1000, 2000, 50): world (980, 2010, 55)
    W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'house_a', 'box', 980.0, 2010.05, 55.0, 1),
               ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'house_a', 'box', 980.0, 2030.0, 55.0, 1),
               ('town_X.pack', 'n/2/0', 'town_X', 'mesh', 'house_a', 'box', 990.0, 2040.0, 55.0, 1)])
    m0, m1, m2 = (BL.match(W, k, 'town_X') for k in range(3))
    check('baseline: world pieces map through the pack\'s root frame to their own scene rows (5 cm off still matches; one with no row)',
          m0 is not None and m0['share'] == 0.6 and m1 is not None and m1['x'] == 30.0 and m2 is None, (m0, m1, m2))
    baseline.DIR = old_dir

# ------------------------------------------------------------------- S1 with the native baseline
G = flat(0.0); stub(G)
W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'house_a', 'box', 0, 0, 1.5, 1),     # floats 1.5 m, as in its own scene
           ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'house_a', 'box', 10, 0, 3.5, 1),    # floats 3.5 m, its own scene 1.5 m
           ('town_X.pack', 'n/2/0', 'town_X', 'mesh', 'house_a', 'box', 20, 0, 1.5, 1)])   # floats, no baseline row


class FakeBase:
    def match(self, W_, k, sid):
        return dict(share=1.0, gap_p75=1.5) if k in (0, 1) else None


J = rules.judged_instances(W)
UU = rules.underside('M', 'w', W, lib, [k for k, _ in J], ('fine',), 2, None)
r, _ = rules.s1('M', 'w', W, lib, 'fine', idx=J, U=UU['fine'], base=FakeBase())
check('S1 + baseline: floating as authored is explained; 2 m worse than authored fails; with no row it fails as before',
      sorted(f['place'] for f in r.fails) == ['(10,0,3.5)', '(20,0,1.5)'] and len(r.explained) == 1 and 'as authored' in r.explained[0]['text'],
      ([(f['place'], f['sev']) for f in r.findings], [e['text'][:40] for e in r.explained]))

# ------------------------------------------------------------------- the false-alarm cuts (vc11, 28 Nov)
a_ = dict(a=(0.0, 0.0), b=(20.0, 0.0)); b_ = dict(a=(20.0, 0.0), b=(40.0, 0.0)); c_ = dict(a=(5.0, 1.0), b=(30.0, 1.0)); d_ = dict(a=(10.0, -10.0), b=(10.0, 10.0))
check('deck_overlap: end to end 0 m; one along another 15 m; crossing mid-span over 5 m',
      geometry.deck_overlap(a_, b_) == 0.0 and abs(geometry.deck_overlap(a_, c_) - 15.0) < 1.0 and geometry.deck_overlap(a_, d_) > 5.0,
      (geometry.deck_overlap(a_, b_), geometry.deck_overlap(a_, c_), geometry.deck_overlap(a_, d_)))
W = World([('tile_c1_1', 't/0/0', '', 'tile_c', 'rock_a', 'box', 0, 0, 0, 3.0),
           ('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'rock_cliff_a', 'box', 0.5, 0, 0, 3.0)])
check('S4: a rock inside another owner\'s rock is not clipping (nature)', not geometry.s4(W, lib).findings)
with tempfile.TemporaryDirectory() as M:
    with open(os.path.join(M, 'land_work_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('# id kind crop x y radius' + chr(10) + T.join(['f1', 'field', 'wheat', '500', '500', '90']) + chr(10))
    W = World([('tile_c1_1', 't/0/0', '', 'tile_c', 'fence_a', 'box', 560, 500, 0, 1),     # a fence 60 m into a field: owned
               ('tile_c1_1', 't/1/0', '', 'tile_c', 'nord_small_rock', 'box', 2000, 2000, 0, 1),   # a rock in the wild: natural
               ('tile_c1_1', 't/2/0', '', 'tile_c', 'fence_a', 'box', 2000, 2100, 0, 1)])  # a fence alone: lone
    r = geometry.s8(M, 'w', W)
    check('S8: a fence in a field is its field\'s, a wild rock is nature (exempt), a fence alone is lone',
          [f['place'] for f in r.findings] == ['(2000,2100)'] and r.exempt_by == {'natural:rock': 1}, ([f['place'] for f in r.findings], r.exempt_by))
# D139 (R-134 11-30): the plan wrote the beacon sites; the module (the last build) has none. S8 read the module's, so each pyre, 1 m
# from its own site, read lone in the plan pass. It reads the plan's table where the plan wrote one (grounds._over).
import grounds  # noqa: E402
with tempfile.TemporaryDirectory() as M, tempfile.TemporaryDirectory() as O:
    open(os.path.join(M, 'wilderness_sites_w.tsv'), 'w', encoding='utf-8').write('')
    with open(os.path.join(O, 'wilderness_sites_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(T.join(['ob_beacon_castle_B2', 'beacon', 'battania', 'castle_B2', '6141.8', '7423.6', '149.7', '0.0', '5', '', '']) + chr(10))
    W = World([('custom_assets', 'cwe_beacon_pyre/0', '', 'custom', 'cwe_beacon_pyre', 'box', 6142, 7424, 0, 3),
               ('spawn:WildernessLife', 'ob_beacon_castle_B2/0', 'ob_beacon_castle_B2', 'spawned', 'banner_battania', 'box', 6146, 7424, 0, 3),
               ('custom_assets', 'cwe_watchtower/0', '', 'custom', 'cwe_watchtower', 'box', 3000, 7424, 0, 3)])
    try:
        grounds.OVERLAY[0] = None
        lone0 = sorted(f['place'] for f in geometry.s8(M, 'w', W).findings)
        grounds.OVERLAY[0] = O
        lone1 = sorted(f['place'] for f in geometry.s8(M, 'w', W).findings)
    finally:
        grounds.OVERLAY[0] = None
    check("S8 D139: with the module's sites the pyre and its banner read lone; with the plan's, only the watchtower with no site",
          lone0 == ['(3000,7424)', '(6142,7424)', '(6146,7424)'] and lone1 == ['(3000,7424)'], (lone0, lone1))

W = World([('town_X.pack', 'n/0/0', 'town_X', 'mesh', 'merlon', 'box', 0, 0, 0, 1),
           ('town_X.pack', 'n/1/0', 'town_X', 'mesh', 'merlon', 'box', 0.01, 0, 0, 1),            # native twice in its own scene
           ('scene.xscene', 'scene/0:far', '', 'scene:cwe_far', 'map_icons_house', 'box', 0, 0, 0, 1),   # a far stand-in
           ('tile_c1_1', 't/0/0', '', 'tile_c', 'fence_a', 'box', 50, 0, 0, 1),
           ('tile_c1_1', 't/1/0', '', 'tile_c', 'fence_a', 'box', 50.01, 0, 0, 1)])              # ours twice: a finding
with tempfile.TemporaryDirectory() as M:
    rot = ['1', '0', '0', '0', '1', '0', '0', '0', '1']
    with open(os.path.join(M, 'native_props_w.tsv'), 'w', encoding='utf-8') as f:
        for x in ('0.0', '0.01'):
            f.write(T.join(['prefab', 'merlon', x, '0', '0'] + rot + ['bo', 'town_X', 'c']) + chr(10))
    r = geometry.s7_doubles(W, M, 'w')
    check('S7: a native piece twice in its own scene (native_props lists both) is as authored; ours twice is a finding; far stand-ins not judged',
          len(r.findings) == 1 and 't/0/0' in r.findings[0]['text'] and len(r.explained) == 1 and 2 not in geometry.base_rows(W))
    r = geometry.s7_doubles(W)
    check('S7: a native piece the table does not list twice is a finding (a builder double)', len(r.findings) == 2 and not r.explained)

# ------------------------------------------------------------------- S1: a foot sunk into its platform (the false alarms of 28 Nov)
G = flat(0.0); stub(G)
W = World([('v.pack', 'v/0/0', 'v', 'mesh', 'platform_a', 'box', 0, 0, 0.0, np.diag([4.0, 4.0, 1.0])),   # a platform 1 m high
           ('v.pack', 'v/1/0', 'v', 'mesh', 'house_a', 'box', 0, 0, 0.8, 1)])                            # its foot 0.2 m into it
J = rules.judged_instances(W)
UU = rules.underside('M', 'w', W, lib, [k for k, _ in J], ('fine',), 2, None)
r, _ = rules.s1('M', 'w', W, lib, 'fine', idx=J, U=UU['fine'])
check('S1: a house whose foot is sunk 0.2 m into its platform is held by it, not floating 0.8 m over the ground',
      not r.findings and UU['fine'][1]['on'] == {0: UU['fine'][1]['under']}, ([f['text'] for f in r.findings], UU['fine'][1]))

W = World([('scene.xscene', 'scene/0:b', '', 'scene:cwe_bridges', 'cwe_bridge_stone_bridge_wide', 'box', 0, 0, 5.0, 1)])
G = flat(0.0); stub(G)
J = rules.judged_instances(W)
UU = rules.underside('M', 'w', W, lib, [k for k, _ in J], ('fine',), 2, None)
r, _ = rules.s1('M', 'w', W, lib, 'fine', idx=J, U=UU['fine'])
check('S1: a bridge over a gap is not judged (W12 judges bridges): exempt by its kinds row', not r.findings and r.exempt_by == {'water_kind:bridge': 1})

done()
