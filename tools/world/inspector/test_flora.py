"""Unit tests for the placed flora's reader (R-132 M2): a region file made the way flora_cells.write_region makes one, read back to
the same frames; the vectorised Euler frames against kit.euler_matrix; wi.Rows. python -I test_flora.py -> ALL PASS / exit 1."""
import math
import os
import sys
import tempfile
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import flora  # noqa: E402
import kit  # noqa: E402
import wi  # noqa: E402
import flora_cells  # noqa: E402  (tools/world, on the path through flora)

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


rng = np.random.default_rng(3)
E = rng.uniform(-math.pi, math.pi, (50, 3))
R = flora.euler_many(E)
check('euler_many equals kit.euler_matrix (R = Rz Rx Ry) on 50 random angles',
      max(np.abs(R[i] - kit.euler_matrix(E[i])).max() for i in range(50)) < 1e-12)


def deflate(b):
    c = zlib.compressobj(6, zlib.DEFLATED, -15)
    return c.compress(b) + c.flush()


with tempfile.TemporaryDirectory() as td:
    # one cell at (512, 512): two components in its "n" scene, one tree record
    cx, cy = 512.0, 512.0
    recs = np.zeros(2, flora.REC)
    recs[0] = (0, 0, (500.0, 520.0, 31.5), (0.0, 0.0, 1.2), 1.1, 0.9)
    recs[1] = (0, 0, (530.0, 505.0, 30.0), (0.1, 0.0, 0.3), 2.0, 2.0)
    comps = [flora_cells._comp('ground_rock_1', recs[0], cx, cy), flora_cells._comp('flora_grass_a_big', recs[1], cx, cy)]
    scene = flora_cells._scene('w', 'tile_fn_0_0', 'n', 'n', 0, 0, cx, cy, comps)
    trees = np.zeros(1, flora.REC)
    trees[0] = (0, 1, (515.0, 515.0, 32.0), (0.0, 0.0, 0.5), 1.3, 1.6)
    b1, b2 = deflate(scene), deflate(trees.tobytes())
    idx = f'#kinds\ttree_oak\ntile_fn_0_0\t{cx:.1f}\t{cy:.1f}\tn:0:{len(b1)},t:{len(b1)}:{len(b2)}\n'.encode()
    path = os.path.join(td, 'r_0_0.fpk')
    with open(path, 'wb') as fh:
        fh.write(f'FPK1 {len(idx)}\n'.encode() + idx + b1 + b2)
    kinds, cells = flora.read_region(path)
    check('read_region: the kinds line, one cell, its n and t blobs', kinds == ['tree_oak'] and len(cells) == 1 and set(cells[0][3]) == {'n', 't'})
    b = cells[0][3]['n']
    got = [m.group(1).decode() for m in flora.COMP.finditer(b)]
    check('the n scene lists both components by name', got == ['ground_rock_1', 'flora_grass_a_big'])
    # the frames as resolve builds them: component position (2 decimals) + the child's cell centre
    spans = [np.array([float(v) for v in m.group(1).split(b',')]) for m in flora.CHILD.finditer(b)]
    comps_ = list(flora.COMP.finditer(b))
    pos = np.array([[float(v) for v in c.group(2).split(b',')] for c in comps_]) + spans[0]
    rot = np.array([[float(v) for v in c.group(3).split(b',')] for c in comps_])
    scl = np.array([[float(v) for v in c.group(4).split(b',')] for c in comps_])
    Fm = flora.frames(pos, rot, scl)
    ref = kit.frame(None)
    want0 = kit.euler_matrix([0.0, 0.0, 1.2]) * np.array([1.1, 1.1, 0.9])
    check('component frames: the record\'s world position and R * s', np.abs(Fm[0, :, 3] - [500.0, 520.0, 31.5]).max() < 0.006
          and np.abs(Fm[0, :, :3] - want0).max() < 1e-3 and np.abs(Fm[1, :, 3] - [530.0, 505.0, 30.0]).max() < 0.006)
    Fe = flora.comp_frames(pos, rot, scl)
    check('component frames as the engine draws them (run 20261128_191715): the same positions, unturned, scale 1',
          np.abs(Fe[:, :, 3] - Fm[:, :, 3]).max() < 1e-9 and np.abs(Fe[:, :, :3] - np.eye(3)).max() < 1e-12)
    t = np.frombuffer(cells[0][3]['t'], flora.REC)
    check('tree records read back whole', len(t) == 1 and t[0]['var'] == 1 and abs(t[0]['sz'] - 1.6) < 1e-6)

# wi.Rows: base rows as given, flora rows made from the arrays
F = dict(shape=np.array([1, 0]), tree=np.array([False, True]), region=np.array([0, 0]), cell=np.array([0, 0]), part=np.array([0, 2]),
         j=np.array([4, 0]))
names = dict(meta=['tree_oak_a', 'ground_rock_1'], regions=['r_0_0'], cells=['tile_fn_0_0'])
rows = wi.Rows([('0', 'a.pack', 'k/0/0', 'town_X', 'mesh', 'house_a')], F, names)
check('wi.Rows: length, base row, a flora row and a tree row', len(rows) == 3 and rows[0][5] == 'house_a'
      and rows[1] == ('1', 'flora:r_0_0', 'tile_fn_0_0/n/4', '', 'flora', 'ground_rock_1')
      and rows[2][4] == 'flora_tree' and rows[-1][5] == 'tree_oak_a' and len(list(rows)) == 3)

import views  # noqa: E402
cls = np.array(['native', 'tree', 'flora', 'rock', 'tree'])
check('views.shown: the trees-hidden twin leaves trees and flora out, keeps the rest', list(views.shown([0, 1, 2, 3, 4], cls, ('tree', 'flora'))) == [0, 3]
      and list(views.shown([1, 3], cls, ())) == [1, 3])

# the settlement draw rule by distance: pieces near, the shell between StreamIn and the shell radius, the map model beyond
rows = [('0', 'town_X', 'k/0/0', 'town_X', 'mesh', 'house_a'),
        ('1', 'farshell:town_X', 's/0', 'town_X', 'farshell', 'house_a'),
        ('2', 'scene.xscene', 'scene/5:cwe_far_town_X/+0', '', 'scene:cwe_far', 'town_model'),
        ('3', 'scene.xscene', 'scene/6:cwe_far_town_Y/+0', '', 'scene:cwe_far', 'town_model'),
        ('4', 'tile_c1_1', 't/0/0', '', 'tile_c', 'fence'), ('5', 'custom_assets', 'custom_assets/0', '', 'ours_asset', 'mill')]
C = {'town_X': (0.0, 0.0), 'town_Y': (100.0, 0.0), 'custom_assets': (0.0, 0.0)}
sel = np.arange(6)
near = views.drawn_by_distance(rows, sel, C, (1000.0, 0.0), {'town_X'})
mid = views.drawn_by_distance(rows, sel, C, (5000.0, 0.0), {'town_X'})
far = views.drawn_by_distance(rows, sel, C, (9000.0, 0.0), {'town_X'})
check('draw by distance: near -> pieces; 5 km -> the shell (town_Y with no shell: its model); 9 km -> the models; tiles and own models always',
      list(near) == [True, False, False, False, True, True] and list(mid) == [False, True, False, True, True, True]
      and list(far) == [False, False, True, True, True, True])

# D125 --flora-piece-entities: each piece its own child entity carrying the record's whole transform (the frame the loader honours)
import xml.etree.ElementTree as ET  # noqa: E402
rec = np.zeros(1, flora.REC)
rec[0] = (0, 0, (500.0, 520.0, 31.5), (0.2, -0.1, 1.2), 1.5, 0.8)
flora_cells.PIECE_ENTITIES[0] = True
try:
    xml = flora_cells._scene('w', 'tile_fn_0_0', 'n', 'n', 0, 0, 512.0, 512.0, [flora_cells._comp('ground_rock_1', rec[0], 512.0, 512.0)])
finally:
    flora_cells.PIECE_ENTITIES[0] = False
w = kit.World.__new__(kit.World)
w.inst, w.markers, w.ledger, w.levels, w.mode = [], [], kit.Ledger(), {}, 'civilian'
for e in ET.fromstring(xml).find('entities').findall('game_entity'):
    w._entity(e, np.eye(4), 'flora:r', 'k', '', 'flora')
want = kit.euler_matrix([0.2, -0.1, 1.2]) * np.array([1.5, 1.5, 0.8])
check('D125 flag: one entity a piece, its transform as in the record (position, Rz Rx Ry turn, scale) read as packs are read',
      len(w.inst) == 1 and np.abs(w.inst[0]['M'][:3, 3] - [500.0, 520.0, 31.5]).max() < 0.006
      and np.abs(w.inst[0]['M'][:3, :3] - want).max() < 2e-3 and 'rotation=' not in xml.decode())



# R-132 asset kits: a plan's lane hedges (the builder's plan stop) stand in for the build's own among its flora regions.
class StubRes:
    kinds = ['bush_hedge', 'tree_oak', 'grass_a']
    fk = {'tree_oak': {'tree': True}}

    def kind(self, name):
        return self.kinds.index(name)

    def meshes(self, k, var):
        return [f'mm_{self.kinds[k]}'] * 4

    def near(self, k):
        return True


import hedge_kit  # noqa: E402  (tools/world)
real_res, real_tn = flora_cells.Resolver, flora_cells.TREES_NATIVE[0]
flora_cells.Resolver = lambda modules: StubRes()
flora_cells.TREES_NATIVE[0] = True
try:
    with tempfile.TemporaryDirectory() as td:
        res, W2 = StubRes(), 'wk'
        M2 = os.path.join(td, 'Modules', 'm'); ov = os.path.join(td, 'plan', 'm')
        org = (100.0, 200.0)
        # the build: two hedge bushes and a standard oak along a lane, a tuft of grass that is no hedge
        built_h = [('bush_hedge', 0, hedge_kit._frame(10.0, 10.0, 5.0, 0.3, 1.0)), ('bush_hedge', 0, hedge_kit._frame(11.5, 10.2, 5.1, 0.3, 0.9)),
                   ('tree_oak', 0, hedge_kit._frame(13.0, 10.4, 5.2, 0.0, 1.2))]
        other = [('grass_a', 0, hedge_kit._frame(10.03, 10.02, 5.0, 0.0, 1.0)), ('tree_oak', 0, hedge_kit._frame(40.0, 40.0, 6.0, 0.0, 1.0))]
        ah = flora_cells.extra_records(built_h, res, None, org)
        check('extra_records: the hedges in the scene frame, kinds as the resolver numbers them',
              len(ah) == 3 and abs(float(ah['p'][0][0]) - 10.0) < 1e-4 and list(ah['kind']) == [0, 0, 1])
        allb = np.concatenate([ah, flora_cells.extra_records(other, res, None, org)])
        rd = os.path.join(M2, 'StreamPacks', f'{W2}_flora'); os.makedirs(rd)
        flora_cells.write_region(os.path.join(rd, 'r_0_0.fpk'), allb, res, W2)
        hd = os.path.join(M2, 'StreamPacks', f'{W2}_flora_hedges'); os.makedirs(hd)
        np.save(os.path.join(hd, 'positions.npy'), ah['p'])
        F0 = flora.resolve(M2, W2, None, log=None)
        check('the build alone: all five pieces, hedges and others', F0['stats']['instances'] == 5)
        # the plan: its hedges moved (one bush gone, the oak 2 m on)
        plan_h = [built_h[0], ('tree_oak', 0, hedge_kit._frame(15.0, 10.4, 5.2, 0.0, 1.2))]
        fs = flora_cells.write_extra(os.path.join(ov, 'StreamPacks', f'{W2}_flora_plan'), W2, flora_cells.extra_records(plan_h, res, None, org), res)
        F1 = flora.resolve(M2, W2, ov, log=None)
        P1 = F1['M'][:, :, 3]
        st = F1['stats']
        check(f'a plan: the build\'s 3 hedges out, the plan\'s 2 in, the grass 3 cm from a hedge and the far oak kept ({st})',
              fs == ['r_0_0.fpk'] and st['instances'] == 4 and st['build_hedges_out'] == 3 and st['plan_hedges'] == 2
              and np.any(np.all(np.abs(P1 - [15.0, 10.4, 5.2]) < 0.01, 1)) and np.any(np.all(np.abs(P1 - [40.0, 40.0, 6.0]) < 0.01, 1))
              and not np.any(np.all(np.abs(P1 - [11.5, 10.2, 5.1]) < 0.01, 1)))
        check('the plan\'s hedge regions are named apart', F1['regions'] == ['r_0_0', 'plan_hedges/r_0_0'])
        flora_cells.write_extra(os.path.join(ov, 'StreamPacks', f'{W2}_flora_plan'), W2, flora_cells.extra_records([], res, None, org), res)
        F2 = flora.resolve(M2, W2, ov, log=None)
        check('a plan with no hedges (--lane-hedges off): the build\'s hedges go, none come', F2['stats']['instances'] == 2
              and F2['stats']['plan_hedges'] == 0)
        # under preview_build.py --plan, makedirs and open go to the overlay but listdir / isdir see the real (absent) folder
        real_md, real_ld, real_isd = os.makedirs, os.listdir, os.path.isdir
        vdir = os.path.join(td, 'virtual')
        os.makedirs = lambda p, exist_ok=False: None
        os.listdir = lambda p: (_ for _ in ()).throw(FileNotFoundError(3, 'redirected', p)) if p == vdir else real_ld(p)
        os.path.isdir = lambda p: False if p == vdir else real_isd(p)
        try:
            real_md(vdir)                 # (where the redirected open lands, for this stand-in)
            ok_v = flora_cells.write_extra(vdir, W2, flora_cells.extra_records(plan_h, res, None, org), res) == ['r_0_0.fpk']
        except OSError as e_:
            ok_v = repr(e_)
        finally:
            os.makedirs, os.listdir, os.path.isdir = real_md, real_ld, real_isd
        check(f'write_extra under the plan\'s redirect (a folder listdir cannot see) writes its regions ({ok_v})', ok_v is True)
        # R-138: the plan writes its hedges as the build does: tree-flagged kinds as tree records only under --flora-trees-native
        flora_cells.TREES_NATIVE[0] = False
        pd_ = os.path.join(td, 'tn')
        os.makedirs(pd_)
        flora_cells.write_extra(pd_, W2, flora_cells.extra_records(plan_h, res, None, org), res, trees_native=True)
        def t_parts_(path):
            raw = open(path, 'rb').read()
            n = int(raw.split(b' ', 1)[1].split(bytes([10]), 1)[0])
            idx = raw.split(bytes([10]), 1)[1][:n].decode('utf-8')
            return sum(1 for l in idx.splitlines() if not l.startswith('#') and any(q.startswith('t:') for q in l.split(chr(9))[-1].split(',')))
        on_ = t_parts_(os.path.join(pd_, 'r_0_0.fpk'))
        flora_cells.write_extra(pd_, W2, flora_cells.extra_records(plan_h, res, None, org), res, trees_native=False)
        off_ = t_parts_(os.path.join(pd_, 'r_0_0.fpk'))
        check(f'write_extra(trees_native=...): the oak a tree record under True ({on_} cells), a cell piece under False ({off_}); the switch put back',
              on_ >= 1 and off_ == 0 and flora_cells.TREES_NATIVE[0] is False)
        flora_cells.TREES_NATIVE[0] = True
        check('no plan folder in the overlay: the build\'s flora as it is', flora.resolve(M2, W2, os.path.join(td, 'none'), log=None)['stats']['instances'] == 5)
finally:
    flora_cells.Resolver, flora_cells.TREES_NATIVE[0] = real_res, real_tn

# D137 A: a plan stopped before flora keeps the build's trees; the build clears those in the plan's lg_flora_footprints (map metres,
# grown by the 1 m margin). A 10 x 4 m house yawed 90 deg at map (1105, 2210), window corner (1000, 2000): scene (105, 210)
with tempfile.TemporaryDirectory() as td:
    fp = os.path.join(td, 'lg_flora_footprints_w.tsv')
    with open(fp, 'w', encoding='utf-8') as f:
        f.write('# settlement' + chr(9) + 'x' + chr(10) + chr(9).join(['lg_farm', '1105', '2210', '5', '2', '90']) + chr(10))
    P = np.array([[105, 215.5, 0], [105, 216.5, 0], [107.5, 210, 0], [108.5, 210, 0], [95, 200, 0]], float)
    check('D137 A: in_footprints -- the yawed box grown 1 m: in along its length to 6 m, across to 3 m; out past them',
          flora.in_footprints(P, fp, (1000.0, 2000.0)).tolist() == [True, False, True, False, False])
    Mx, ov = os.path.join(td, 'M'), os.path.join(td, 'plan')
    os.makedirs(os.path.join(Mx, 'StreamPacks', 'w_flora')); os.makedirs(ov)
    check('D137 A: no footprint table in the plan: none', flora.plan_footprints(Mx, 'w', ov, os.path.join(Mx, 'StreamPacks', 'w_flora')) is None)
    with open(os.path.join(ov, 'lg_flora_footprints_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('# h' + chr(10))
    check('D137 A: the plan\'s table, the build\'s flora: the table',
          flora.plan_footprints(Mx, 'w', ov, os.path.join(Mx, 'StreamPacks', 'w_flora')) == os.path.join(ov, 'lg_flora_footprints_w.tsv'))
    os.makedirs(os.path.join(ov, 'StreamPacks', 'w_flora'))
    with open(os.path.join(ov, 'StreamPacks', 'w_flora', 'r_0_0.fpk'), 'wb') as f:
        f.write(b'x')
    check('D137 A: the plan built its own flora: none (its trees are cleared already)',
          flora.plan_footprints(Mx, 'w', ov, os.path.join(ov, 'StreamPacks', 'w_flora')) is None)
    check('D137 A: no plan: none', flora.plan_footprints(Mx, 'w', None, os.path.join(Mx, 'StreamPacks', 'w_flora')) is None)

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
