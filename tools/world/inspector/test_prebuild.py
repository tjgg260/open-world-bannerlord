"""M5 (inspect before the build): prebuild.py's tables, plan against build, the PASS line and the wrapper's check; the builder's
shared bake look-ups. Synthetic, seconds, no game, no world.

  python -I test_prebuild.py"""
import hashlib
import math
import os
import re
import shutil
import sys
import tempfile
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(1, os.path.dirname(HERE))
import contract  # noqa: E402
import prebuild as P  # noqa: E402

NL, TAB = chr(10), chr(9)
W = 'cwe_test_w'
FAILS = []


def check(ok, what):
    print(('ok   ' if ok else 'FAIL ') + what)
    if not ok:
        FAILS.append(what)


def frame(x, y, z, yaw_deg=0.0, s=1.0):
    a = math.radians(yaw_deg)
    M = np.zeros((3, 4))
    M[:3, :3] = s * np.array([[math.cos(a), -math.sin(a), 0], [math.sin(a), math.cos(a), 0], [0, 0, 1]])
    M[:, 3] = (x, y, z)
    return M


def write_fine(d, nodes, V, node_size, hmin, hmax, heights):
    """A terrain_fine_<w> folder: meta.txt and one .u16 per node in heights {(nx, ny): array (V, V) x-major, metres}."""
    os.makedirs(d, exist_ok=True)
    q = node_size / (V - 1)
    open(os.path.join(d, 'meta.txt'), 'w', encoding='utf-8').write(
        f'V {V}{NL}quad {q}{NL}node_size {node_size}{NL}nodes {nodes}{NL}hmin {hmin}{NL}hmax {hmax}{NL}origin 0 0{NL}')
    for (nx, ny), h in heights.items():
        u = np.round((np.asarray(h) - hmin) / (hmax - hmin) * 65535).astype('<u2')
        u.tofile(os.path.join(d, f'{nx}_{ny}.u16'))


def t_tables():
    pr = P.part_rules()
    claims = contract.load_claims()
    reads = {c['by'] for c in claims if c['status'] == 'read'}
    check(reads <= set(pr), f'every part claims.tsv names is in part_rules.tsv (missing: {sorted(reads - set(pr))})')
    reach = {r for v in pr.values() for r in v}
    dflt = P.default_rules()
    check(len(dflt) > 20 and set(dflt) <= reach, f'every rule of the default run is reached from a part (not: {sorted(set(dflt) - reach)})')
    t = P.stage_table(W)
    check(t and not [r for r in t if r['status'] == 'UNCLAIMED'], f'every stage file pattern is claimed ({len(t)} rows; '
          f'unclaimed: {[r["file"] for r in t if r["status"] == "UNCLAIMED"]})')
    st = P.stages()
    check(P.stage_of(f'terrain_fine_{W}/3_4.u16', W, st) == ['builder:terrain nodes and fine heights'], 'a fine node belongs to the fine-heights stage')
    check('stream' in P.stage_of(f'StreamPacks/{W}/town_V1.pack', W, st), 'a pack belongs to the stream stage')
    check(P.stage_of(f'water_field_{W}.bin', W, st) == ['field'], 'the water field belongs to the field stage')
    check(any(s['stage'] == 'builder:native ground' and not s['in_plan'] for s in st), 'the native ground paint is not in the plan')
    c = P.claim_of(f'StreamPacks/{W}/town_V1.pack', W, claims)
    check(c is not None and c['by'] == 'kit.World.resolve', 'a pack is read by the resolver')


def t_frames():
    I = frame(0, 0, 0)
    check(abs(P.rot_deg(I, I)) < 1e-9, 'the same frame: 0 deg')
    check(abs(P.rot_deg(I, frame(0, 0, 0, 0.02)) - 0.02) < 1e-6, '0.02 deg about the vertical reads 0.02')
    check(abs(P.rot_deg(frame(0, 0, 0, 30, 2.0), frame(0, 0, 0, 30, 1.0))) < 1e-9, 'a scale change is not a rotation')
    rows_p = [['0', 'town_V1', 'k/0', 'town_V1', 'x', 'house_a'], ['1', 'town_V1', 'k/1', 'town_V1', 'x', 'house_b'],
              ['2', 'town_V1', 'k/2', 'town_V1', 'x', 'wall'], ['3', 'town_V1', 'k/2', 'town_V1', 'x', 'wall'],
              ['4', 'town_V1', 'k/3', 'town_V1', 'x', 'barrel'], ['5', 'tile_x', 'k/9', 'tile_x', 'x', 'new']]
    rows_b = [['0', 'town_V1', 'k/0', 'town_V1', 'x', 'house_a'], ['1', 'town_V1', 'k/1', 'town_V1', 'x', 'house_b'],
              ['2', 'town_V1', 'k/2', 'town_V1', 'x', 'wall'], ['3', 'town_V1', 'k/2', 'town_V1', 'x', 'wall'],
              ['4', 'town_V1', 'k/4', 'town_V1', 'x', 'gone'], ['5', 'farshell', 'f/0', 'town_V1', 'x', 'far'],
              ['6', 'tile_x', 'k/8', 'tile_x', 'x', 'old']]
    Mp = np.stack([frame(10, 10, 5.005), frame(20, 10, 5.02), frame(30, 10, 5, 0.02), frame(31, 10, 5), frame(40, 10, 5), frame(50, 5, 1)])
    Mb = np.stack([frame(10, 10, 5), frame(20, 10, 5), frame(30, 10, 5), frame(31, 10, 5), frame(40, 10, 5), frame(1, 1, 1), frame(50, 6, 1)])
    d = P.instance_diffs(rows_p, Mp, rows_b, Mb)
    moved = {(x[1], x[2]) for x in d['diffs']}
    check(('k/1', 'house_b') in moved, 'a piece 2 cm up is a difference')
    check(('k/0', 'house_a') not in moved, 'a piece 5 mm up is within 1 cm')
    check(('k/2', 'wall') in moved and len([x for x in d['diffs'] if x[1] == 'k/2']) == 1, 'a repeated key pairs in order: only the turned one differs')
    check([x[1] for x in d['plan_only']] == ['k/3', 'k/9'] and [x[1] for x in d['build_only']] == ['k/4', 'k/8'], 'pieces only on one side are listed')
    check(d['not_planned'] == {'farshell': 1}, f'a group only the build has is not planned, not a difference ({d["not_planned"]})')
    check(d['pairs'] == 4, f'four pairs ({d["pairs"]})')
    sp = [['0', 'scene.xscene', 'scene/7:cwe_roadside/0', '', 'x', 'cart']]
    sb = [['0', 'scene.xscene', 'scene/3:cwe_roadside/0', '', 'x', 'cart']]
    ds = P.instance_diffs(sp, np.stack([frame(1, 1, 1)]), sb, np.stack([frame(1, 1, 1)]))
    check(ds['pairs'] == 1 and not ds['plan_only'], "the world scene's own pieces pair by name, not by their place among the scene's entities")
    check(d['owners'] == {'town_V1', 'tile_x'}, f'the owners of moved, new and gone pieces are the changed ones ({sorted(d["owners"])})')
    sp = [['0', 'scene.xscene', 'scene/7:cwe_road_puddles/0', '', 'scene:cwe_road_puddles', 'puddle_a'],
          ['1', 'scene.xscene', 'scene/8:cwe_lg_farms/0', '', 'scene:cwe_lg_farms', 'barn'],
          ['2', 'scene.xscene', 'scene/9:cwe_roadside/0', '', 'scene:cwe_roadside', 'cart']]
    sb = [['0', 'scene.xscene', 'scene/3:cwe_lg_farms/0', '', 'scene:cwe_lg_farms', 'barn'],
          ['1', 'scene.xscene', 'scene/4:cwe_roadside/0', '', 'scene:cwe_roadside', 'cart']]
    ds = P.instance_diffs(sp, np.stack([frame(1, 1, 1), frame(5, 5, 2.1), frame(9, 9, 1)]), sb, np.stack([frame(5, 5, 2), frame(9, 9, 1.5)]))
    check(ds['owners'] == {'scene:cwe_road_puddles', 'scene:cwe_lg_farms'},
          f"a new puddle and a farm piece the plan settled anew are judged by their group; the roadside (not planned) is not ({sorted(ds['owners'])})")


def t_ground(tmp):
    mod, ov = os.path.join(tmp, 'mod'), os.path.join(tmp, 'ov')
    V, ns = 9, 80.0
    base = {(0, 0): np.full((V, V), 30.0), (1, 0): np.full((V, V), 31.0)}
    chg = {(0, 0): np.full((V, V), 30.0), (1, 0): np.full((V, V), 31.0)}
    chg[(1, 0)][2:4, 5:7] += 0.05
    write_fine(os.path.join(mod, f'terrain_fine_{W}'), 2, V, ns, 0.0, 100.0, base)
    write_fine(os.path.join(ov, f'terrain_fine_{W}'), 2, V, ns, -5.0, 120.0, chg)      # another hmin / hmax: decoded per side
    gd = P.ground_diffs(mod, ov, W)
    by = {g[0]: g for g in gd}
    check(by['0_0'][2] == 0, f'an unchanged node reads unchanged under another height range (max {by["0_0"][1]:.4f} m)')
    check(by['1_0'][2] == 4 and 0.04 < by['1_0'][1] < 0.06, f'a 5 cm patch of 4 samples is found ({by["1_0"][2]} samples, {by["1_0"][1]:.3f} m)')
    out = os.path.join(tmp, 'tiles.png')
    moved = [('town_V1', 'k/1', 'house_b', 0.02, 0.0, 0.0, (10.0, 10.0, 5.0))]
    n = P.tile_sheet(gd, moved, out, ns)
    check(n == 2 and os.path.exists(out), f'the changed-tile sheet draws the changed node and the node with a moved piece ({n})')
    check(P.tile_sheet([g for g in gd if g[0] == '0_0'], [], os.path.join(tmp, 'none.png'), ns) == 0, 'nothing changed: no sheet')


def t_tables_diff(tmp):
    a, b = os.path.join(tmp, 'a.tsv'), os.path.join(tmp, 'b.tsv')
    open(a, 'w', encoding='utf-8').write(f'# h{NL}p1{TAB}10.004{TAB}5.0{NL}p2{TAB}11.0{TAB}6.0{NL}')
    open(b, 'w', encoding='utf-8').write(f'# h{NL}p1{TAB}10.000{TAB}5.0{NL}p2{TAB}11.0{TAB}6.05{NL}p3{TAB}1{TAB}1{NL}')
    n_a, n_b, d = P.table_diffs(a, b)
    check(n_a == 2 and n_b == 3 and d == [(1, 2, '6.0', '6.05')], f'tables: 4 mm is within, 5 cm is not, the extra row is counted ({d})')


def sha(p):
    return hashlib.sha1(open(p, 'rb').read()).hexdigest()


def t_plan(tmp):
    mod = os.path.join(tmp, 'pmod')
    out = os.path.join(tmp, 'plan')
    ov = os.path.join(out, 'pmod')
    for p, txt in ((f'StreamPacks/{W}/town_V1.pack', 'old'), (f'StreamPacks/{W}/castle_B1.pack', 'same'), (f'water_planes_{W}.tsv', 'w')):
        os.makedirs(os.path.dirname(os.path.join(mod, p)), exist_ok=True)
        open(os.path.join(mod, p), 'w').write(txt)
    rows = []
    for p, txt in ((f'StreamPacks/{W}/town_V1.pack', 'new'), (f'StreamPacks/{W}/castle_B1.pack', 'same'), (f'water_ribbons_{W}.tsv', 'r')):
        q = os.path.join(ov, p)
        os.makedirs(os.path.dirname(q), exist_ok=True)
        open(q, 'w').write(txt)
        rows.append(f'write{TAB}{"stream" if p.endswith(".pack") else "builder"}{TAB}{p.replace("/", os.sep)}{TAB}{os.path.getsize(q)}{TAB}{sha(q)}')
    inp = os.path.join(tmp, 'input.tsv')
    open(inp, 'w').write('in')
    rows.append(f'read{TAB}builder{TAB}{inp}{TAB}{os.path.getsize(inp)}{TAB}{int(os.path.getmtime(inp))}')
    # module files the plan read: one older than the build (its own input then too), one the build wrote (newer than its outputs' start)
    t_build = min(os.path.getmtime(os.path.join(mod, p)) for p in (f'StreamPacks/{W}/town_V1.pack', f'StreamPacks/{W}/castle_B1.pack'))
    rows.append(f'mread{TAB}builder{TAB}native_old_{W}.tsv{TAB}10{TAB}{int(t_build) - 86400}')
    rows.append(f'mread{TAB}builder{TAB}native_rewritten_{W}.tsv{TAB}10{TAB}{int(t_build) + 30}')
    open(os.path.join(out, 'plan_manifest.tsv'), 'w', encoding='utf-8').write(
        f'# what{NL}# module{TAB}{mod}{NL}# overlay{TAB}{ov}{NL}# world{TAB}{W}{NL}# args{TAB}{mod} {W} --nodes 2 --stop-after-plan{NL}' + NL.join(rows) + NL)
    man = P.manifest_of(ov)
    check(man.world == W and len(man.writes) == 3 and len(man.reads) == 1, 'the manifest reads back (3 writes, 1 input)')
    ch = {r['rel']: r for r in P.changes(mod, W, man)}
    check(ch[f'StreamPacks/{W}/town_V1.pack']['change'] == 'changed' and ch[f'StreamPacks/{W}/castle_B1.pack']['change'] == 'same'
          and ch[f'water_ribbons_{W}.tsv']['change'] == 'new', 'changed, same and new files are told apart')
    rr = P.rules_for(list(ch.values()))
    check('S1' in rr and 'W1' in rr and 'C1' not in rr, f'a changed pack and new ribbons call for S1 and the water rules ({",".join(rr)})')
    check(P.changed_owners(list(ch.values()), W) == {'town_V1'}, 'only the changed settlement is judged')
    rw = [r['rel'] for r in P.rewritten_inputs(mod, man)]
    check(len(man.mreads) == 2 and rw == [f'native_rewritten_{W}.tsv'],
          f'a module file the last build wrote, read by the plan, is flagged; an older one is not ({rw})')
    return mod, man, inp


def t_pass(tmp, mod, man, inp):
    code = 'abc123'
    pf = os.path.join(tmp, 'wi_pass.txt')
    ins = P.inputs_now(man.reads)
    h = P.pass_hash(code, man.args, ins)
    check(h == P.pass_hash(code, man.args.replace(' --stop-after-plan', ''), ins), "the plan's own flag is not part of the hash")
    P.write_pass(pf, 'PASS', h, code, man.args, ins, ['world\tx'])
    build_args = man.args.replace(' --stop-after-plan', '')
    v, _ = P.check_pass(pf, code, build_args)
    check(v == 'OK', f'the build with the plan\'s code, flags and inputs: OK ({v})')
    v, _ = P.check_pass(pf, 'def456', build_args)
    check(v.startswith('STALE') and 'code' in v, f'other code: STALE ({v})')
    v, _ = P.check_pass(pf, code, build_args + ' --rivers')
    check(v.startswith('STALE') and 'args' in v, f'other flags: STALE ({v})')
    t = os.path.getmtime(inp) + 5
    os.utime(inp, (t, t))
    v, _ = P.check_pass(pf, code, build_args)
    check(v.startswith('STALE') and 'inputs' in v, f'an input changed since: STALE ({v})')
    P.write_pass(pf, 'FAIL', P.pass_hash(code, man.args, P.inputs_now(man.reads)), code, man.args, P.inputs_now(man.reads), [])
    v, _ = P.check_pass(pf, code, build_args)
    check(v == 'FAIL', f'a plan that failed: FAIL ({v})')
    v, _ = P.check_pass(os.path.join(tmp, 'none.txt'), code, build_args)
    check(v == 'NO PASS', 'no PASS file: NO PASS')


def t_builder(tmp):
    """The builder's shared look-ups (bake_ground_fns, used by the build's props bake and the plan's): the fine node where there is one,
    the coarse grid bilinearly elsewhere; the water over a point. And both the build and the plan bake through bake_pieces."""
    import build_native_scene as B
    M = os.path.join(tmp, 'bmod')
    V, ns = 5, 40.0
    write_fine(os.path.join(M, f'terrain_fine_{W}'), 2, V, ns, 0.0, 100.0, {(0, 0): np.full((V, V), 42.0)})
    H = np.array([[10.0, 20.0, 30.0], [10.0, 20.0, 30.0], [10.0, 20.0, 30.0]])      # 3 x 3 coarse, step 40
    wl = np.full((3, 3), -1e9)
    wl[2, 2] = 12.5
    fine_g, ground_t, water_t = B.bake_ground_fns(M, W, H, 40.0, 0.0, 0.0, wl, 11.0)
    check(abs(ground_t(10.0, 10.0) - 42.0) < 0.01, f'on a fine node the fine height ({ground_t(10.0, 10.0):.3f})')
    check(abs(ground_t(60.0, 20.0) - 25.0) < 1e-9, f'off the fine nodes the coarse grid, bilinear ({ground_t(60.0, 20.0):.3f})')
    check(water_t(79.0, 79.0) == 12.5 and water_t.sea == 11.0, 'the water: the fill body at the nearest vertex')
    check(water_t(40.0, 40.0) < -1e8, 'dry ground above the sea: no water (the fill says none)')
    # A file the builder reads and writes again: a build keeps it as read, a plan reads that copy (vc11: wilderness_sites, 4 nodes 0.5 m).
    rel = f'wilderness_sites_{W}.tsv'
    open(os.path.join(M, rel), 'w').write('built by vc10')
    p = B.recorded_input(M, rel, plan=False)
    check(p == os.path.join(M, rel) and open(p + '.as_read').read() == 'built by vc10', 'a build reads the file and keeps a copy as it read it')
    open(os.path.join(M, rel), 'w').write('rewritten by vc11')                    # (the build then writes its own)
    p = B.recorded_input(M, rel, plan=True)
    check(p.endswith('.as_read') and open(p).read() == 'built by vc10', "a plan reads what its build read, not the build's own output")
    os.remove(os.path.join(M, rel + '.as_read'))
    check(B.recorded_input(M, rel, plan=True) == os.path.join(M, rel), 'no copy kept (a build before M5): the plan reads the file and warns')
    src = open(B.__file__, encoding='utf-8').read()
    check(src.count("recorded_input(M, f'wilderness_sites_") == 2, 'both of the builder\'s reads of the sites go through recorded_input')
    main_src, plan_src = src[src.index('def main('):], src[src.index('def plan_stop('):src.index('def run_sight_raster(')]
    check('bake_pieces(' in main_src and 'bake_pieces(' in plan_src and 'bake_entities.bake(' not in main_src,
          'the build and the plan seat the pieces through the same bake_pieces (no second copy in main)')
    check("'--stop-after-plan'" in src and 'plan_stop(a, T, M' in main_src, 'the builder has its plan stop')
    check('rivers.planes_xml(river_planes)' in plan_src and 'scene.xscene.baked' in plan_src,
          "the plan's scene is the build's own before its stream cut, with the water groups joined (vc11 dry runs 3, 5 and 11)")
    xs = ('<scene><entities><game_entity name="sp_battle_set"/><game_entity name="cwe_set_town_A"><children><game_entity name="x"/>'
          '<game_entity name="y"><children/></game_entity></children></game_entity>\n<game_entity name="cwe_roadside"><a/></game_entity>'
          '<game_entity name="cwe_water"/><game_entity name="cwe_far_town_A"></game_entity></entities></scene>')
    out, n = B.drop_top_entities(xs, B.PLAN_GROUPS)
    check(n == 2 and 'cwe_set_town_A' not in out and 'cwe_water' not in out and '"x"' not in out
          and all(k in out for k in ('sp_battle_set', 'cwe_roadside', 'cwe_far_town_A', '<a/>')),
          f"the plan takes out the settlement and water groups (with their children) and keeps the rest ({n}: {out[:160]})")
    # The asset kits (R-132 on R-127): the farm pieces and the road kit's puddles are made again in the plan, the build's way.
    xs2 = ('<scene><entities><game_entity name="cwe_lg_farms"><children><game_entity name="barn"/></children></game_entity>'
           '<game_entity name="cwe_road_puddles"/><game_entity name="cwe_road_decals"/></entities></scene>')
    out2, n2 = B.drop_top_entities(xs2, B.PLAN_GROUPS)
    check(n2 == 2 and 'cwe_road_decals' in out2 and 'barn' not in out2,
          f'the plan makes the farm group and the puddles again and keeps the other road groups ({n2}: {out2})')
    bake_src = src[src.index('def bake_pieces('):src.index('def drop_top_entities(')]
    check('road_kit.puddles(' in bake_src and 'road_kit.puddles(' not in main_src,
          'the puddles are laid in bake_pieces, so the plan and the build lay the same ones')
    check('settle_lg_fine(' in plan_src and 'pieces_xml(lg_pieces, ground_t)' in plan_src and 'settle_lg_fine(' in main_src
          and 'lgb_.settle(' not in main_src, 'the farm pieces are settled on the fine heights by one function in the build and the plan')
    check('lane_hedge_rows(' in plan_src and 'lane_hedge_rows(' in main_src and 'hedge_kit.rows(' not in main_src
          and 'flora_road_clear(a, road_segments, ways_from=(M, a.scene_name' in plan_src and 'flora_road_clear(a, road_segments, ways_from=(M, a.scene_name' in main_src
          and 'flora_feet(' in plan_src and 'flora_feet(' in main_src and 'write_extra(hedge_dir(M, a.scene_name, plan=True)' in plan_src
          and "np.save(os.path.join(hedge_dir(M, a.scene_name), 'positions.npy')" in main_src,
          "the lane hedges: one function makes them and one set of clears keeps them in the build and the plan; the build keeps "
          "their positions, the plan writes them as regions of their own")
    import land_growth_build as lgb
    seen, real = {}, lgb.settle
    lgb.settle = lambda p, g, coarse=None: seen.update(z_fine=g(10.0, 10.0), z_coarse=g(60.0, 20.0), terrain=coarse(10.0, 10.0))
    try:
        B.settle_lg_fine({'placed': []}, M, W, 0.0, 0.0, lambda x, y: -7.0)
    finally:
        lgb.settle = real
    check(abs(seen.get('z_fine', 0) - 42.0) < 0.01 and seen.get('z_coarse') == -7.0 and seen.get('terrain') == -7.0,
          f'the farm pieces settle on the fine node where there is one, the coarse ground elsewhere, and are judged on the coarse '
          f'terrain too (yard pieces and vine bays) ({seen})')
    # the builder's settle judges the coarse ground as the engine draws it, the inspector's grid to the millimetre (11-29: g_lg's bilinear
    # heights were 0.3-0.6 m off the engine's triangles under 11 yard pieces the inspector saw floating)
    _H = np.random.default_rng(5).normal(50.0, 3.0, (9, 9)).astype(np.float32)
    _f = B.engine_coarse(_H, 12.5)
    import grounds as gr0_
    _G = gr0_.Grid(_H, 0.0, 0.0, 12.5, 'c')
    _X = np.random.default_rng(6).uniform(0.0, 99.0, (300, 2))
    check(float(np.abs(np.array([_f(x_, y_) for x_, y_ in _X]) - _G.at(_X[:, 0], _X[:, 1])).max()) < 1e-4
          and 'coarse=engine_coarse(H, sp)' in src,
          "the farm pieces' coarse check is the engine's triangles (inspector grounds.Grid), not g_lg's bilinear")
    check("with open(os.path.join(M, f'plan_coarse_{a.scene_name}.npz'), 'wb')" in plan_src,
          "the plan writes its coarse heights (the grid terrain.bin would take) for the inspector's coarse rules (grounds.PLAN_COARSE)")
    # the inspector reads them in a plan (rules --overlay sets grounds.OVERLAY), the module's terrain otherwise
    import grounds as gr_
    ov_ = os.path.join(tmp, 'plan_over')
    os.makedirs(ov_, exist_ok=True)
    with open(os.path.join(ov_, gr_.PLAN_COARSE.format('w_pc')), 'wb') as fh_:
        np.savez(fh_, H=np.full((3, 3), 12.5, np.float32), sp=np.float64(10.0))
    old_ = gr_.OVERLAY[0]
    try:
        gr_.OVERLAY[0] = ov_
        z_ = float(gr_.coarse(os.path.join(tmp, 'no_module'), 'w_pc').at(np.array([15.0]), np.array([5.0]))[0])
        gr_.OVERLAY[0] = None
        try:
            gr_.coarse(os.path.join(tmp, 'no_module'), 'w_pc')
            no_ = 'read'
        except Exception:   # noqa: BLE001
            no_ = 'none'
    finally:
        gr_.OVERLAY[0] = old_
    check(abs(z_ - 12.5) < 1e-6 and no_ == 'none' and "grounds.OVERLAY[0] = a.overlay" in open(os.path.join(HERE, 'rules.py'), encoding='utf-8').read(),
          f"a plan's coarse rules read the plan's own coarse heights; without the overlay, the module's terrain ({z_}, {no_})")


def t_overlay_copies(tmp):
    """The kit reads the module's own file where a plan's overlay holds only a copy of it, or a file the plan wrote byte for byte as
    the build had it (the first read of fresh files cost about 90 s on vc11)."""
    import kit
    M = os.path.join(tmp, 'kmod')
    os.makedirs(os.path.join(M, 'StreamPacks', W), exist_ok=True)
    open(os.path.join(M, 'StreamPacks', W, 'town_A.pack'), 'wb').write(b'pack')
    # a plan's overlay holding a copy of the pack: the module's own is read (the manifest's copy row says so)
    out = os.path.join(tmp, 'kplan')
    ov = os.path.join(out, 'kmod')
    os.makedirs(os.path.join(ov, 'StreamPacks', W))
    open(os.path.join(ov, 'StreamPacks', W, 'town_A.pack'), 'wb').write(b'not a pack: must not be read')
    open(os.path.join(out, 'plan_manifest.tsv'), 'w', encoding='utf-8').write(f'# what{NL}copy{TAB}-{TAB}StreamPacks/{W}/town_A.pack{TAB}0{TAB}-{NL}')
    os.makedirs(os.path.join(ov, 'SceneObj', f'{W}__town_A__far0'))
    open(os.path.join(ov, 'SceneObj', f'{W}__town_A__far0', 'scene.xscene'), 'w').write('x')
    open(os.path.join(out, 'plan_report.tsv'), 'w', encoding='utf-8').write(
    f'# file{TAB}change{NL}SceneObj/{W}__town_A__far0/scene.xscene{TAB}same{TAB}stream{NL}')
    kit._COPIES.clear()
    wc = kit.World(M, W, ov)
    check(os.path.normcase(wc.path(os.path.join('SceneObj', f'{W}__town_A__far0', 'scene.xscene'))).startswith(os.path.normcase(M)),
      "a file the plan wrote byte for byte as the build had it (wi plan's 'same') is read from the module")
    check(os.path.normcase(wc.path(os.path.join('StreamPacks', W, 'town_A.pack'))) == os.path.normcase(os.path.join(M, 'StreamPacks', W, 'town_A.pack')),
      "an overlay's copy of a build file is read from the module (already read: no fresh-file cost)")


def main():
    tmp = tempfile.mkdtemp(prefix='wi_m5_')
    t0 = time.time()
    try:
        t_tables()
        t_frames()
        t_ground(tmp)
        t_tables_diff(tmp)
        mod, man, inp = t_plan(tmp)
        t_pass(tmp, mod, man, inp)
        t_builder(tmp)
        t_overlay_copies(tmp)
        t_sameness_gate()
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print(f'{"FAIL" if FAILS else "PASS"}: {len(FAILS)} failed ({time.time() - t0:.1f} s)')
    return 1 if FAILS else 0



def t_sameness_gate():
    """R-138: wi pass holds every plan to its world's sameness baseline when there is one; none, or --no-sameness, no gate."""
    import types
    check(P.sameness_baseline('cwe_naval_rm89vc11').endswith('sameness_baseline_cwe_naval_rm89vc11.tsv'), "the valley's baseline is found beside prebuild.py")
    check(P.sameness_baseline('no_such_world') is None and P.sameness_baseline('no_such_world', 'x.tsv') == 'x.tsv', 'no baseline unless given')
    check(P.sameness_gate(types.SimpleNamespace(world='no_such_world'), types.SimpleNamespace(no_sameness=False, sameness_base=None), '.') is None,
          'a world with no baseline: no sameness gate')
    check(P.sameness_gate(types.SimpleNamespace(world='cwe_naval_rm89vc11'), types.SimpleNamespace(no_sameness=True, sameness_base=None), '.') is None,
          '--no-sameness: no gate')

if __name__ == '__main__':
    sys.exit(main())
