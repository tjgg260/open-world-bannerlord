"""Unit tests for the M1 checks (R-132): every rule on a small synthetic world with known answers. The grounds are stubbed (a flat or
shaped Grid); S1 uses the built tracer (tools/inspect_tracer). python -I test_rules.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import rules  # noqa: E402
import tracer  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def cube():
    """A unit box: x, y -0.5..0.5, z 0..1 (its foot on z 0)."""
    c = np.array([[x, y, z] for z in (0, 1) for y in (-0.5, 0.5) for x in (-0.5, 0.5)], np.float32)
    q = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return np.array([t for a, b, d, e in q for t in ([c[a], c[b], c[d]], [c[a], c[d], c[e]])], np.float32)


class Lib:
    def shape(self, meta, meshes=None, coarse=False):
        if meta == 'nothing':
            return np.zeros((0, 3, 3), np.float32)
        if meta == 'stilt_hut':          # a box on its top quarter (z 0.75..1) and one thin leg to z 0, in one mesh
            body = cube() * np.array([1, 1, 0.25], np.float32) + np.array([0, 0, 0.75], np.float32)
            leg = cube() * np.array([0.1, 0.1, 0.75], np.float32) + np.array([0.3, 0.3, 0], np.float32)
            return np.concatenate([body, leg])
        if meta == 'skirt':              # a house whose pivot is half way up: its foundation reaches 0.5 under the pivot
            return cube() - np.array([0, 0, 0.5], np.float32)
        return cube()

    def has(self, meta):
        return meta not in ('nothing', 'gone')


class World:
    """wi.Loaded's shape: rows (#, src, key, owner, kind, name), M (N x 3 x 4), shape ids into shapes [(meta, meshes)], markers
    (kind, name, x, y, z, src, key, owner), ledger."""
    def __init__(self, items, markers=(), ledger=None):
        self.shapes, sid = [], {}
        self.rows, Ms, sh = [], [], []
        for i, (src, key, owner, kind, name, meta, x, y, z, s) in enumerate(items):
            if meta not in sid:
                sid[meta] = len(self.shapes); self.shapes.append((meta, None))
            self.rows.append((str(i), src, key, owner, kind, name))
            Ms.append([[s, 0, 0, x], [0, s, 0, y], [0, 0, s, z]])
            sh.append(sid[meta])
        self.M = np.array(Ms, np.float64).reshape(-1, 3, 4)
        self.shape = np.array(sh, np.int32)
        self.markers = list(markers)
        self.ledger = ledger or dict(rows=[], unresolved={}, skipped={})


def flat(z, x0=-100, y0=-100, n=401, step=0.5):
    return grounds.Grid(np.full((n, n), float(z)), x0, y0, step, 'stub')


def stub(G, sea=-1000.0):
    grounds.fine = lambda M, scene, box=None: G
    grounds.coarse = lambda M, scene: G
    grounds.sea_level = lambda M, scene, default=26.9: sea


rules.WINDOW[0] = None
lib = Lib()

# ------------------------------------------------------------------- Result, kinds, C6
check('whole_building: house_a yes, house_wall no, hut_b_fishing yes, sp_house no',
      rules.whole_building('house_a') and not rules.whole_building('house_wall_a') and rules.whole_building('hut_b_fishing')
      and not rules.whole_building('sp_house'))
a = rules.Result('XX', 't'); a.cov['unjudged'] = 2; a.cov['eligible'] = 5
b = rules.Result('YY', 't')
c6 = rules.c6([a, b])
check('C6 fails the rule that could not judge, only it', len(c6.fails) == 1 and c6.fails[0]['obj'] == 'XX')

# ------------------------------------------------------------------- C2
W = World([('p', 'k/0/0', 's', 'm', 'a', 'box', 0, 0, 0, 1), ('p', 'k/0/1', 's', 'm', 'b', 'gone', 5, 0, 0, 1)],
          ledger=dict(rows=[('f', 'shape', 2), ('f', 'skipped', 1)], unresolved={'ghost_prefab': 3}, skipped={'x': 1}))
r = rules.c2(W, lib)
objs = {f['obj'] for f in r.fails}
check('C2 fails an unresolved name and a meta mesh the packs lack', objs == {'ghost_prefab', 'gone'})
check('C2 coverage: 3 eligible, 2 judged, 1 exempt', (r.cov['eligible'], r.cov['judged'], r.cov['exempt']) == (3, 2, 1))

with tempfile.TemporaryDirectory() as M:
    sc = 'w'
    # ------------------------------------------------------------------- C7
    os.makedirs(os.path.join(M, 'SceneObj', sc)); open(os.path.join(M, 'SceneObj', sc, 'scene.xscene'), 'w').close()
    r = rules.c7(M, sc, World([]))
    check('C7 lists the six missing inputs, judges the one there', len(r.fails) == 6 and r.cov['judged'] == 1)

    # ------------------------------------------------------------------- C3
    T = '\t'
    rows = [['prefab', 'house_a', '10.00', '10.00'] + ['0'] * 11 + ['town_X', 'c'],
            ['prefab', 'house_a', '50.00', '50.00'] + ['0'] * 11 + ['town_X', 'c'],
            ['prefab', 'house_a', '90.00', '90.00'] + ['0'] * 11 + ['town_X', 'w']]           # war variant: not compared
    with open(os.path.join(M, f'native_props_{sc}.tsv'), 'w', encoding='utf-8') as f:
        f.write(''.join(T.join(x) + '\n' for x in rows))
    W = World([('town_X.pack', 'town_X/0/0', 'town_X', 'mesh', 'house_a', 'box', 10.02, 10.0, 0, 1),     # 2 cm: matches
               ('town_X.pack', 'town_X/1/0', 'town_X', 'mesh', 'house_a', 'box', 70.0, 70.0, 0, 1)],     # nowhere in the table
              markers=[('decal', 'road_part', 1.0, 1.0, 0.0, 'town_X.pack', 'town_X/2/0', 'town_X')])
    r = rules.c3(M, sc, W, tol=0.05)
    txt = ' '.join(f['text'] for f in r.findings)
    check('C3: one table-only root (50,50), one pack-only root (70,70), the war row and the decal not counted',
          len(r.findings) == 2 and 'table only' in txt and 'pack only' in txt and r.cov['judged'] == 4 and r.cov['exempt'] == 1)

    # ------------------------------------------------------------------- W1 W2
    def rib(reach, k, x, W_, fall, zs):
        return T.join([str(reach), '0', str(k), str(x), '0', f'{W_:.3f}'] + ['0'] * 4 + [str(fall)] + ['0'] * 3 + [f'{v:.3f}' for v in zs]) + '\n'
    with open(os.path.join(M, f'water_ribbons_{sc}.tsv'), 'w', encoding='utf-8') as f:
        f.write('# reach line k x y W ...\n')
        f.write(rib(1, 0, 0, 10.00, 0, [10.0] * 5))                       # flat
        f.write(rib(1, 1, 10, 9.99, 0, [9.99, 9.99, 10.09, 9.99, 9.99]))  # creased 10 cm: finding
        f.write(rib(1, 2, 20, 9.98, 0, [9.0, 9.98, 9.98, 9.98, 10.6]))    # 1.6 m: fail
        f.write(rib(1, 3, 30, 9.97, 1, [9.97] * 4 + [11.0]))              # a fall's head: exempt
        f.write(rib(1, 4, 40, 7.50, 0, [7.5] * 5))                        # its foot: exempt; the 2.47 m drop is flagged: fine
        f.write(rib(1, 5, 50, 7.60, 0, [7.6] * 5))                        # rises 10 cm: W2 fail
        f.write(rib(1, 6, 60, 6.90, 1, [6.9] * 5))                        # 0.70 m step with no fall flag: W2 fail
        f.write(rib(1, 7, 70, 6.60, 0, [6.6] * 5))                        # a fall flag on a 0.3 m drop: W2 finding
    r = rules.w1(M, sc)
    sev = sorted((f['obj'], f['sev']) for f in r.findings)
    check('W1: section 1 a finding, section 2 a fail, each fall head and foot exempt',
          sev == [('reach 1 section 1', 'finding'), ('reach 1 section 2', 'fail')] and r.cov['exempt'] == 4)
    r = rules.w2(M, sc)
    kinds = sorted(f['id'].split(':')[1].split('/')[0] for f in r.findings)
    check('W2: the rise, the unflagged step and the small fall', kinds == ['fall', 'rise', 'step'])

    # ------------------------------------------------------------------- S1 (the tracer), S2, W8
    if not os.path.exists(tracer.EXE):
        check('the tracer is built (S1)', False)
    else:
        stub(flat(5.0))
        # a 4 m box on the ground; one 2 m up (ours); a native house 0.5 m up (finding) and one 3 m up (fail); a native hut on a
        # stilt (one mesh: its body 3 m up, one leg to the ground) touches with its lowest point -> no finding
        items = [('scene.xscene', 'a', '', 'cwe_x', 'piece_ok', 'box', 0, 0, 5.0, 4),
                 ('scene.xscene', 'b', '', 'cwe_x', 'piece_up', 'box', 20, 0, 7.0, 4),
                 ('t.pack', 't/0/0', 'town_T', 'mesh', 'house_low', 'box', 40, 0, 5.5, 4),
                 ('t.pack', 't/0/1', 'town_T', 'mesh', 'house_high', 'box', 60, 0, 8.0, 4),
                 ('t.pack', 't/0/2', 'town_T', 'mesh', 'hut_stilt', 'stilt_hut', 80, 0, 5.0, 4)]
        W = World(items)
        J = [(0, 'ours'), (1, 'ours'), (2, 'native_building'), (3, 'native_building'), (4, 'native_building')]
        r, U = rules.s1(M, sc, W, lib, 'fine', idx=J)
        got = {f['obj'].split(' ')[0]: f['sev'] for f in r.findings}
        check('S1: piece_up fails, house_high fails, house_low a finding, piece_ok and the stilt hut pass',
              got == {'piece_up': 'fail', 'house_high': 'fail', 'house_low': 'finding'})
        check('S1 judged all five', r.cov['judged'] == 5 and r.cov['unjudged'] == 0)
        # the sea carries: the same high house over ground under the sea, the sea at its foot
        stub(flat(0.0), sea=8.0)
        r, U = rules.s1(M, sc, World([items[3]]), lib, 'fine', idx=[(0, 'native_building')])
        check('S1: a house standing on the sea (ground under it) passes', not r.findings)

        # a tent on a platform (a closed 2 m box on the ground): the probes go through the platform and meet its top -> passes;
        # the same tent 1.5 m over the platform's top fails
        stub(flat(5.0))
        W = World([('t.pack', 't/0/0', 'castle_T', 'mesh', 'platform', 'box', 0, 0, 5.0, 6),
                   ('t.pack', 't/0/1', 'castle_T', 'mesh', 'tent_on', 'box', 0, 0, 11.0, 3),
                   ('t.pack', 't/1/0', 'castle_T', 'mesh', 'platform', 'box', 30, 0, 5.0, 6),
                   ('t.pack', 't/1/1', 'castle_T', 'mesh', 'tent_over', 'box', 30, 0, 12.5, 3)])
        r, U = rules.s1(M, sc, W, lib, 'fine', idx=[(1, 'native_building'), (3, 'native_building')])
        got = {f['obj'].split(' ')[0]: f['sev'] for f in r.findings}
        check('S1: a tent on a platform passes (the gap to the platform top), one 1.5 m over it fails', got == {'tent_over': 'fail'}
              and U[1]['held'] == U[1]['under'] and abs(U[3]['gap_min'] - 1.5) < 0.05)
        # (R-132 asset kits 11-29) a settlement's map model (scene:cwe_far) is never drawn with a near piece: the tent on it is not
        # held by it (it floats 6 m over the ground), while the map model's own pieces still stand on it
        Wf = World([('scene.xscene', 'scene/1:cwe_far_X', '', 'scene:cwe_far', 'platform', 'box', 0, 0, 5.0, 6),
                    ('scene.xscene', 'scene/2:p', '', 'scene:cwe_road_puddles', 'tent_on', 'box', 0, 0, 11.0, 3),
                    ('scene.xscene', 'scene/1:cwe_far_X', '', 'scene:cwe_far', 'far_icon', 'box', 0, 0, 11.0, 3)])
        Uf = rules.underside(M, sc, Wf, lib, [1, 2], 'fine')
        check('S1: a near piece does not rest on a map model (cwe_far); the map model\'s own piece does',
              Uf[1]['held'] == 0 and Uf[1]['gap_min'] > 5.5 and Uf[2]['held'] == Uf[2]['under'] and abs(Uf[2]['gap_min']) < 0.05)
        # a native house with its pivot 2 m up and its skirt on the ground: not flagged, explained (never a silent pass)
        stub(flat(5.0))
        Ws = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'house_skirt', 'skirt', 0, 0, 7.0, 4)])
        r, _u = rules.s1(M, sc, Ws, lib, 'fine', idx=[(0, 'native_building')])
        check('S1: a house whose foundation reaches the ground passes, with its reason printed',
              not r.findings and len(r.explained) == 1 and 'foundation reaches the ground' in r.explained[0]['text'])
        # both grounds from one trace
        UU = rules.underside(M, sc, W, lib, [1, 3], ('fine', 'coarse'))
        check('S1: one trace gives both grounds', set(UU) == {'fine', 'coarse'} and abs(UU['coarse'][3]['gap_min'] - 1.5) < 0.05)

        # S2 (vertex shares: a box is 0, half or all under): ours sunk whole a finding; a native house sunk 2 m (50 %) not; a door marker 1 m under
        stub(flat(5.0))
        W = World([('scene.xscene', 'a', '', 'cwe_x', 'piece_sunk', 'box', 0, 0, 0.5, 4),
                   ('t.pack', 't/0/0', 'town_T', 'mesh', 'house_half', 'box', 20, 0, 3.0, 4)],
                  markers=[('marker', 'door_a', 30.0, 0.0, 4.0, 't.pack', 't/1/0', 'town_T'),
                           ('marker', 'sp_npc', 32.0, 0.0, 4.9, 't.pack', 't/1/1', 'town_T')])
        r = rules.s2(M, sc, W, lib, 'fine', idx=[(0, 'ours'), (1, 'native_building')])
        objs = sorted(f['obj'].split(' ')[0] for f in r.findings)
        check('S2: the sunk piece and the buried door, not the half-sunk native house nor the spot 0.1 m under', objs == ['door_a', 'piece_sunk'])
        # D137 E2: a 2 cm piece of ours wholly under but only 6-8 cm in is set into the ground (explained); a 10 cm one 20-30 cm in is not
        W = World([('scene.xscene', 'a', '', 'cwe_x', 'carrots_in', 'box', 0, 0, 4.92, 0.02),
                   ('scene.xscene', 'b', '', 'cwe_x', 'crate_in', 'box', 10, 0, 4.7, 0.1)])
        r = rules.s2(M, sc, W, lib, 'fine', idx=[(0, 'ours'), (1, 'ours')])
        check('D137 E2: S2 share line -- under the 0.1 m depth floor explained, past it a finding',
              [f['obj'].split(' ')[0] for f in r.findings] == ['crate_in']
              and [f['obj'].split(' ')[0] for f in r.explained] == ['carrots_in'] and 'set into the ground' in r.explained[0]['text'])

        # spawn and use points (R-132 11-29): an animation point 1.5 m in fails, a sitting spot 0.5 m in a finding, a defender spot
        # 3.6 m in fails, a passage use point on the ground passes, a road part (not a point anyone is put at) is not judged
        stub(flat(5.0))
        Wm = World([], markers=[('marker', 'animation_point', 0.0, 0.0, 3.5, 't.pack', 't/2/0', 'town_T'),
                                ('marker', 'chair_sit_position_left', 5.0, 0.0, 4.5, 't.pack', 't/2/1', 'town_T'),
                                ('marker', 'sp_defender_archer_reinforcement', 9.0, 0.0, 1.4, 't.pack', 't/2/2', 'town_T'),
                                ('marker', 'passage_use_point', 12.0, 0.0, 5.0, 't.pack', 't/2/3', 'town_T'),
                                ('marker', 'road_part', 15.0, 0.0, 3.0, 't.pack', 't/2/4', 'town_T')])
        rm = rules.s2(M, sc, Wm, lib, 'fine', idx=[])
        gm = {f['obj'].split(' ')[0]: f['sev'] for f in rm.findings}
        check('S2 use points: animation point and defender spot fail, a sitting spot 0.5 m in a finding, on the ground and road parts not',
              gm == {'animation_point': 'fail', 'chair_sit_position_left': 'finding', 'sp_defender_archer_reinforcement': 'fail'}
              and rm.cov['judged'] == 4)

        # S2 by depth (R-132 11-29: EW4_2's house and tent, ~11 m under on the uphill side, passed the 75 % share line): base rings
        # from S1's underside; a native house against its own scene (b), ours against none
        stub(flat(5.0))
        Wd = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'house_cut', 'box', 0, 0, 5.0, 4),        # uphill side 11 m in
                    ('t.pack', 't/0/1', 'town_T', 'mesh', 'house_slope', 'box', 20, 0, 5.0, 4),     # its foundation in, as authored
                    ('t.pack', 't/0/2', 'town_T', 'mesh', 'house_slope', 'box', 40, 0, 5.0, 4),     # the same, no baseline
                    ('t.pack', 't/0/3', 'town_T', 'mesh', 'house_sunk', 'box', 60, 0, 5.0, 4),      # median 0.8 m in, authored 0.1
                    ('scene.xscene', 'a', '', 'cwe_x', 'crate_deep', 'box', 80, 0, 5.0, 1),         # a prop of ours 1.4 m in
                    ('scene.xscene', 'b', '', 'cwe_x', 'crate_ok', 'box', 90, 0, 5.0, 1)])          # 0.3 m in
        rec = lambda med, p25: dict(under=20, nog=0, gap_med=med, gap_p25=p25, share=0.0, gap_p75=0.0)   # noqa: E731
        Ud = {0: rec(-5.5, -10.8), 1: rec(-0.3, -1.6), 2: rec(-0.3, -1.6), 3: rec(-0.8, -0.9), 4: rec(-1.4, -1.5), 5: rec(-0.3, -0.4)}

        class _BL:
            def match(self, W_, k_, sid):
                return {0: dict(gap_med=0.0, gap_p25=-0.2), 1: dict(gap_med=-0.2, gap_p25=-1.5), 3: dict(gap_med=-0.1, gap_p25=None)}.get(k_)
        Jd = [(0, 'native_building'), (1, 'native_building'), (2, 'native_building'), (3, 'native_building'), (4, 'ours'), (5, 'ours')]
        rd = rules.s2(M, sc, Wd, lib, 'fine', idx=Jd, U=Ud, base=_BL())
        gd = {f['obj'].split(' ')[0] + ('@%s' % f['place'].split(',')[0]): f['sev'] for f in rd.findings if ':depth:' in f['id']}
        check('S2 depth: the cut house fails (base 5.5 m under); the slope house as authored passes, the same with no baseline fails on '
              'its wall foot; a house 0.8 m in (0.1 as authored) fails; a crate of ours 1.4 m in is a finding, 0.3 m not',
              gd == {'house_cut@(0': 'fail', 'house_slope@(40': 'fail', 'house_sunk@(60': 'fail', 'crate_deep@(80': 'finding'}, )
        check('S2 depth: the rule names the depth, the part and the as-authored depth',
              any('its base 5.5 m under the ground (in its own scene 0.0 m)' in f['text'] for f in rd.findings)
              and any('a wall foot 1.6 m under the ground (its own reach under its origin 0.0 m); ' in f['text'] for f in rd.findings))
        # with no baseline, a piece's own reach under its origin is allowed (vc11 11-29: our huts' foundations and the vine posts,
        # 1.2 m under their origins, were 4,200 of the replay's 10,149 depth findings)
        _u = dict(under=20, nog=0, gap_med=-1.4, gap_p25=-1.9)
        check('S2 depth: a hut with a 1.2 m foundation and its base median 1.4 m under passes; with none it fails; a vine post 1.2 m '
              'into the ground passes, 2.4 m in is a finding',
              rules.s2_depth(_u, None, True, 1.2) is None and rules.s2_depth(_u, None, True, 0.0)[0] == 'its base'
              and rules.s2_depth(dict(_u, gap_med=-1.2), None, False, 1.2) is None
              and rules.s2_depth(dict(_u, gap_med=-2.4), None, False, 1.2)[:2] == ('its base', 2.4))

        # W8 trees: a tree whose foot stands under the sea (ground under it) 0.4 m and one 3 m under; one on dry ground
        stub(flat(0.0), sea=8.0)
        Wt = World([('flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak', 'box', 0, 0, 7.6, 1),
                    ('flora:r_0_0', 'c/t/1', '', 'flora_tree', 'tree_oak', 'box', 10, 0, 5.0, 1),
                    ('flora:r_0_0', 'c/t/2', '', 'flora_tree', 'tree_oak', 'box', 20, 0, 9.0, 1)])
        stub(grounds.Grid(np.where(np.arange(401)[None, :] * 0.5 - 100 >= 19, 9.0, 0.0) * np.ones((401, 1)), -100, -100, 0.5, 'stub'), sea=8.0)
        r = rules.w8_trees(M, sc, Wt)
        got = {f['id'].split(':', 1)[1]: f['sev'] for f in r.findings}
        check('W8 trees: the tree 0.4 m in the sea a finding, the one 3 m in a fail, the one on dry ground none',
              got == {'c/t/0': 'finding', 'c/t/1': 'fail'} and r.cov['judged'] == 3)
        # W8: a house with its foot 0.5 m under the sea (finding), one 2 m under (fail), a dock 2 m under (exempt)
        stub(flat(0.0), sea=8.0)
        W = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'house_wet', 'box', 0, 0, 7.5, 4),
                   ('t.pack', 't/0/1', 'town_T', 'mesh', 'house_drowned', 'box', 20, 0, 6.0, 4),
                   ('t.pack', 't/0/2', 'town_T', 'mesh', 'dock_a', 'box', 40, 0, 6.0, 4)])
        r = rules.w8(M, sc, W, lib, idx=[(0, 'native_building'), (1, 'native_building'), (2, 'native_building')])
        got = {f['obj'].split(' ')[0]: f['sev'] for f in r.findings}
        check('W8: house_wet a finding, house_drowned a fail, the dock exempt', got == {'house_wet': 'finding', 'house_drowned': 'fail'}
              and r.cov['exempt'] == 1)
        # D140: the dry draw (water_dry_draw + shader_hooks_shared) shows no sea over the field's DRY cells: a hollow house on a DRY
        # cell is dry with both on, in the sea with either off; a house on a SEA cell stays in the sea; a lake's level still counts
        import water_field as wf

        class _Field:
            def at_scene(self, x, y):
                return (wf.DRY, wf.DRY_LEVEL) if x < 10 else ((wf.L, 9.0) if x > 30 else (wf.SEA, None))
        Wd = World([('t.pack', 't/0/0', 'hideout_H', 'mesh', 'hut_dry', 'box', 0, 0, 6.0, 4),
                    ('t.pack', 't/0/1', 'village_V', 'mesh', 'hut_sea', 'box', 20, 0, 6.0, 4),
                    ('t.pack', 't/0/2', 'tile_T', 'mesh', 'hut_lake', 'box', 40, 0, 6.0, 4)])
        J3 = [(0, 'native_building'), (1, 'native_building'), (2, 'native_building')]
        on2 = {'water_dry_draw': '1', 'shader_hooks_shared': '1'}

        def w8d(S):
            r_ = rules.w8(M, sc, Wd, lib, idx=J3, S=S, rd=_Field())
            return {f['obj'].split(' ')[0] for f in r_.findings}, r_
        g_on, r_on = w8d(on2)
        g_off, _ = w8d({'water_dry_draw': '0', 'shader_hooks_shared': '1'})
        g_half, _ = w8d({'water_dry_draw': '1'})
        check('W8 D140: with the dry draw on, the hut on a DRY cell is explained, not found; the one on a SEA cell and the one in a lake '
              'are found; with either switch off the DRY hut is in the sea again',
              g_on == {'hut_sea', 'hut_lake'} and g_off == g_half == {'hut_dry', 'hut_sea', 'hut_lake'}
              and any('DRY cell' in f['text'] and f['obj'].startswith('hut_dry') for f in r_on.explained)
              and any('not drawn' in n_ for n_ in r_on.notes))
        check('W8 D140: w8_sea -- no sea over land; the sea over a DRY cell only with the draw off',
              rules.w8_sea(9.0, 8.0, wf.SEA, True) == -1e9 and rules.w8_sea(0.0, 8.0, wf.DRY, True) == -1e9
              and rules.w8_sea(0.0, 8.0, wf.DRY, False) == 8.0 and rules.w8_sea(0.0, 8.0, wf.SEA, True) == 8.0
              and rules.w8_dry_draw(on2) and not rules.w8_dry_draw({'water_dry_draw': '1', 'shader_hooks_shared': '0'}))
        Wt2 = World([('flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak', 'box', 0, 0, 7.0, 1),
                     ('flora:r_0_0', 'c/t/1', '', 'flora_tree', 'tree_oak', 'box', 20, 0, 7.0, 1)])
        rt_on = rules.w8_trees(M, sc, Wt2, S=on2, rd=_Field())
        rt_off = rules.w8_trees(M, sc, Wt2, S={}, rd=_Field())
        check('W8t D140: a tree on a DRY cell is dry with the draw on, in the sea with it off; one on a SEA cell is in the sea both ways',
              {f['id'].split(':', 1)[1] for f in rt_on.findings} == {'c/t/1'}
              and {f['id'].split(':', 1)[1] for f in rt_off.findings} == {'c/t/0', 'c/t/1'})

    # ------------------------------------------------------------------- S3
    # a 6 m pad raised with a 60+ deg face to the east, a gentle 20 deg face to the west; a rock piece covers the north half of the
    # east face in a second run
    n = 401
    xs = np.arange(n) * 0.5 - 100
    X, Y = np.meshgrid(xs, xs)
    H = np.zeros((n, n))
    H = np.maximum(H, np.where(X < 0, 6.0 - np.clip(-X - 9, 0, None) * np.tan(np.radians(20)), 6.0 - np.clip(X - 9, 0, None) * np.tan(np.radians(70))))
    H = np.clip(H, 0, 6.0)
    stub(grounds.Grid(H, -100, -100, 0.5, 'stub'))
    with open(os.path.join(M, 'census.tsv'), 'w', encoding='utf-8') as f:
        f.write('sid\tpiece\tlift\n' + 'town_T\thouse_pad\t6.0\n')
    W = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'house_pad', 'box', 0, 0, 6.0, 4)])
    r = rules.s3(M, sc, W, census=os.path.join(M, 'census.tsv'))
    check('S3: the 70 deg face fails', len(r.fails) == 1)
    rocks = [('t.pack', f't/r/{i}', 'town_T', 'mesh', f'rock_{i}', 'rock_cliff_a', 10.0, float(y), 3.0, 1) for i, y in enumerate(range(-24, 25, 2))]
    W = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'house_pad', 'box', 0, 0, 6.0, 4)] + rocks)
    r = rules.s3(M, sc, W, census=os.path.join(M, 'census.tsv'))
    check('S3: rock pieces along the face clear it', not r.findings and r.cov['judged'] == 1)
    W = World([('t.pack', 't/0/0', 'town_T', 'mesh', 'shed_elsewhere', 'box', 0, 0, 6.0, 4)])
    r = rules.s3(M, sc, W, census=os.path.join(M, 'census.tsv'))
    check('S3: a census row with no instance cannot be judged (C6 sees it), and is named with the reason', r.cov['unjudged'] == 1
      and r.unjudged[0]['obj'] == 'house_pad (town_T)' and 'no instance' in r.unjudged[0]['text'])

# W9's per-node count: land by the coarse ground, under the sea by the fine, placing flora; wild vs settlement
h = np.full((4, 4), 30.0); fine = np.full((4, 4), 30.0); fine[0, :] = 20.0          # row 0 drawn under the sea (26.9)
fm = dict(small=np.zeros((4, 4)), tree=np.zeros((4, 4))); fm['tree'][0, :2] = 1.0; fm['small'][0, 2] = 1.0; fm['tree'][1, :] = 1.0
town = np.zeros((4, 4), bool); town[0, 1] = True
q = rules.w9_node(h, fine, 26.9, fm, town)
check('W9 node count: 4 wet texels; flora over water at 3, wild 2 (1 tree), settlement 1 (1 tree); dry trees not counted',
      (q['wet'], q['wild'], q['wild_tree'], q['town'], q['town_tree']) == (4, 2, 1, 1, 1))

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
