"""S9 (walls.py: a native wall's outer face on the drawn ground, D129) and P6 (decals.py: run-time decal materials, D079) on synthetic
data, plus P6's completeness over the C# sources. python -I test_walls_decals.py"""
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import decals  # noqa: E402
import rules  # noqa: E402
import walls  # noqa: E402

# --- S9: the face points and the verdict
c = np.array([0.0, 0.0])
V = np.array([[x, y, z] for x in np.linspace(-10, 10, 21) for y in (98.0, 100.0) for z in (0.0, 8.0)])   # a wall 98-100 m north
P = walls.face_points(V, c)
check('S9 face points lie past the outer face (radius over 100 m)', len(P) and np.hypot(P[:, 0], P[:, 1]).min() > 100.0,
      np.hypot(P[:, 0], P[:, 1]).min())
check('S9 D129: the drawn ground 6 m under the town ground (vc11 rays, town_V7) fails as a foundation shown',
      (walls.judge(np.full(40, -6.0)) or ('',))[0] == 'fail' and 'foundation' in walls.judge(np.full(40, -6.0))[1])
check('S9 2 m under: a finding', (walls.judge(np.full(40, -2.0)) or ('',))[0] == 'finding')
check('S9 humps: a quarter of the face 4 m under fails, the rest on the ground',
      (walls.judge(np.r_[np.zeros(30), np.full(10, -4.0)]) or ('',))[0] == 'fail')
check('S9 a wall on its own ground (within 1 m) passes', walls.judge(np.r_[np.full(20, 0.4), np.full(20, -0.8)]) is None)
check('S9 buried 3.5 m: fail', (walls.judge(np.full(40, 3.5)) or ('', 'x'))[1].startswith('buried') and walls.judge(np.full(40, 3.5))[0] == 'fail')
check('S9 no ground: no verdict', walls.judge(np.full(5, np.nan)) is None)

# --- D147 (coordinator-3 12-01): a plan that lifts a settlement writes its own pack (root frame), list and wall levels; S9 / S9f and
# the S1 baselines read them, not the installed module's (V6_3's wall read 15.1 m buried with the installed frame, 0 with the plan's).
import tempfile  # noqa: E402
import baseline  # noqa: E402
import grounds  # noqa: E402


def _module(d, z, cx):
    os.makedirs(os.path.join(d, 'StreamPacks', 'w'), exist_ok=True)
    x = (f'<scene><entities><game_entity name="a"><transform position="{cx}, 200.000, {z}" rotation_euler="0.000, 0.000, 0.000"/>'
         '</game_entity></entities></scene>').encode()
    open(os.path.join(d, 'StreamPacks', 'w', 'village_V6_3.pack'), 'wb').write(b'pack 1\n' + str(len(x)).encode() + b'\n' + x)
    open(os.path.join(d, 'native_settlements_w.tsv'), 'w', encoding='utf-8').write(
        f'village_V6_3\tvillage\t{cx}\t200\t0\t0\t80\t120\tscn_v63\n')
    open(os.path.join(d, 'native_wall_levels_w.tsv'), 'w', encoding='utf-8').write('village_V6_3\tlevel_2\n')


with tempfile.TemporaryDirectory() as t:
    inst, plan = os.path.join(t, 'Mod'), os.path.join(t, 'plan', 'Mod')
    _module(inst, 10.0, 100.0)
    _module(plan, 25.0, 101.0)                     # the plan lifted it 15 m (and moved it 1 m)
    old = grounds.OVERLAY[0]
    try:
        grounds.OVERLAY[0] = None
        F0 = baseline.root_frame(inst, 'w', 'village_V6_3')
        grounds.OVERLAY[0] = plan
        F1 = baseline.root_frame(inst, 'w', 'village_V6_3')
        check('D147: with a plan, the root frame is the plan pack\'s (z 25, lifted 15 m), not the installed one\'s (z 10)',
              F0 is not None and F1 is not None and abs(F0[2, 3] - 10.0) < 1e-6 and abs(F1[2, 3] - 25.0) < 1e-6, (F0, F1))
        check('D147: the settlement centre walls.s9 measures from is the plan\'s', abs(walls.centres(inst, 'w')['village_V6_3'][0] - 101.0) < 1e-6)
        check('D147: the settlement list and wall levels are the plan\'s',
              baseline.settlements(inst, 'w') == [('village_V6_3', 'scn_v63')] and baseline.wall_levels(inst, 'w') == {'village_V6_3': 'level_2'})
        B = baseline.Baselines(inst, 'w')
        B.rows('village_V6_3')
        check('D147: the S1 baselines carry pieces into the native scene through the plan\'s frame',
              B.inv.get('village_V6_3') is not None and abs(np.linalg.inv(B.inv['village_V6_3'])[2, 3] - 25.0) < 1e-6)
        os.remove(os.path.join(plan, 'StreamPacks', 'w', 'village_V6_3.pack'))
        check('D147: where the plan wrote no pack, the installed one is read', abs(baseline.root_frame(inst, 'w', 'village_V6_3')[2, 3] - 10.0) < 1e-6)
    finally:
        grounds.OVERLAY[0] = old
for n, want in (('european_castle_wall_a_l2', True), ('european_castle_tower_round_a_l2', True), ('european_city_gatehouse_a', True),
                ('castle_plank_wall_a', True), ('empire_retaining_wall_b', True), ('bd_wall_scales', False), ('vlandia_arena_wall_c', False),
                ('empire_garden_wall_top_b2', False), ('european_castle_wall_stairs_a', False), ('european_city_house_a', False)):
    got = bool(walls.WALL.search(n)) and not walls.WALL_NOT.search(n)
    check(f'S9 judges {n}: {want}', got == want)

# S9f (S5 11-30, D130 route A): the same rule on the fine heights, the ground the terrain ring draws near the player; its own id
import inspect  # noqa: E402
src = inspect.getsource(walls.s9)
check('S9f: s9 names its result S9f on the fine ground, S9 on the coarse', "'S9' if ground == 'coarse' else 'S9f'" in src)
check('S9f: wi rules runs it and part_rules reaches it from grounds.fine',
      "rule in ('S9', 'S9f')" in open(os.path.join(HERE, 'rules.py'), encoding='utf-8').read()
      and any(l.startswith('grounds.fine	') and 'S9f' in l.split('	')[1].split(',') for l in open(os.path.join(HERE, 'part_rules.tsv'), encoding='utf-8')))

# --- P6: one recipe, by hand
RC = dict(id='ruts', cs='x.cs', switch='road_ruts', base='ground_plates_material', textures='table:t.tsv:6', blend='road_ruts_blend_mode',
          alpha_test='road_ruts_alpha_test', status='bad', evidence='D079')
clear = np.zeros((8, 8, 4), np.uint8) + 128
clear[:4, :, 3] = 0                                                       # half clear
solid = np.zeros((8, 8, 4), np.uint8) + 200


def run(S, names, px, rc=RC, has_at=False, never=frozenset({('road_ruts', '1')})):
    r = rules.Result('P6', 't')
    decals.judge(rc, S, 'table', names, lambda n: px.get(n), has_at, never, r)
    return r


r = run({'road_ruts': '0', 'road_ruts_blend_mode': '10', 'road_ruts_alpha_test': '0'}, ['puddles_d'], {'puddles_d': clear})
check('P6 the shipped state (road_ruts 0, blend 10, on never_set) is clean', not r.findings, r.findings)
r = run({'road_ruts': '1', 'road_ruts_blend_mode': '10'}, ['puddles_d'], {'puddles_d': clear})
check('P6 D079: road_ruts=1 (a run word) fails: a proven bad class switched on', any(f['sev'] == 'fail' and 'proven' in f['text'] for f in r.findings))
r = run({'road_ruts': '1', 'road_ruts_blend_mode': '-1'}, ['puddles_d'], {'puddles_d': clear})
check("P6 vc10's base blend: a half-clear texture fails as a dark box", any(f['sev'] == 'fail' and 'dark box' in f['text'] for f in r.findings))
r = run({'road_ruts': '1', 'road_ruts_blend_mode': '-1'}, ['mud_d'], {'mud_d': solid}, rc=dict(RC, status='proven'))
check('P6 an opaque texture under the base blend, a proven class: clean', not r.findings, r.findings)
r = run({'road_ruts': '0'}, ['gone_d'], {})
check('P6 a texture in no package fails', any('in no package' in f['text'] and f['sev'] == 'fail' for f in r.findings))
r = run({'road_ruts': '0', 'road_ruts_blend_mode': '10', 'road_ruts_alpha_test': '0.08'}, ['puddles_d'], {'puddles_d': clear})
check('P6 an alpha test on a shader with no alpha_test flag: a finding', any('does nothing' in f['text'] for f in r.findings))
r = run({'road_ruts': '0', 'road_ruts_blend_mode': '10'}, ['puddles_d'], {'puddles_d': clear}, never=frozenset())
check('P6 a bad class off but not on never_set.tsv: a finding', any('never_set' in f['text'] for f in r.findings))
r = rules.Result('P6', 't')
decals.judge(RC, {}, 'table', None, lambda n: None, False, set(), r)
check('P6 no table in the world: exempt, not judged', r.cov['exempt'] == 1 and not r.findings)
check('P6 never_set.tsv lists road_ruts=1', ('road_ruts', '1') in decals.never_set())

# --- P6 completeness: every C# file that copies the deferred decal material has a recipe
src = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'src'))
have = {rc['cs'].replace('/', os.sep) for rc in decals.recipes()}
makers = set()
for root, _, files in os.walk(src):
    for f in files:
        if f.endswith('.cs') and f != 'BattleSettings.cs':
            t = open(os.path.join(root, f), encoding='utf-8', errors='replace').read()
            if re.search(r'Material\.GetFromResource\((BattleSettings\.GroundPlatesMaterial|"deferred_decal)', t) and 'CreateCopy' in t:
                makers.add(os.path.relpath(os.path.join(root, f), src))
check('P6 every C# deferred-decal maker has a decal_recipes.tsv row', makers and makers <= have, sorted(makers - have))
check('P6 every recipe names a C# file that exists', all(os.path.exists(os.path.join(src, x)) for x in have), sorted(have))
done()
