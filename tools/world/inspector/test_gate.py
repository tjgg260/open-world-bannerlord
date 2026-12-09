"""The gate's old fails (relay 11-30, D050's stilt hut through a vc12 pass): findings.visible, old_blocking, an accept row with no
defect id, and the size column through rules.write / findings.read_tsv. python -I test_gate.py"""
import os
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import findings as fz  # noqa: E402
import rules  # noqa: E402


def f(rule='S1', sev='fail', size='m=1.20 h=5.0 b=1', obj='hut_b_fishing (village_V1_1)', sid='S1:hut_b_fishing (village_V1_1)@1,2'):
    return dict(rule=rule, sev=sev, size=size, obj=obj, sid=sid, text='x', place='(1,2)')


import wi  # noqa: E402
_a = os.path.join(tempfile.gettempdir(), 'r132_planA', 'CalradiaWorldEngineHybrid')
_b = os.path.join(tempfile.gettempdir(), 'r132_planB', 'CalradiaWorldEngineHybrid')
check('R-132 12-01: two plans with one module name get two kit folders', wi.overlay_tag(_a) != wi.overlay_tag(_b))
check('R-132 12-01: the same plan, spelled with a trailing slash or other case, gets one',
      os.path.normcase(wi.overlay_tag(_a)) == os.path.normcase(wi.overlay_tag(_a + os.sep))
      == os.path.normcase(wi.overlay_tag(_a.upper() if os.name == 'nt' else _a)))
check('R-132 12-01: the tag keeps the folder name readable', wi.overlay_tag(_a).startswith('CalradiaWorldEngineHybrid-'))

check('D050: a stilt hut floating 1.2 m (a building) is visible', fz.visible(f()))
check('a 3 m crate-stack floating 0.8 m is visible', fz.visible(f(size='m=0.80 h=3.0 b=0', obj='bd_crates (x)')))
check('a 0.6 m sack floating 0.8 m is not', not fz.visible(f(size='m=0.80 h=0.6 b=0', obj='bd_sack (x)')))
check('a building floating 0.3 m is not', not fz.visible(f(size='m=0.30 h=6.0 b=1')))
check('S2c burials count, S4 clips do not', fz.visible(f(rule='S2c', size='m=2.0 h=8.0 b=1')) and not fz.visible(f(rule='S4')))
check('no size: not visible (a marker, a C3 row)', not fz.visible(f(size='')))
check('an old visible fail blocks; an old small one does not', len(fz.old_blocking([f(), f(size='m=0.2 h=1 b=0')])) == 1)

with tempfile.TemporaryDirectory() as d:
    p = os.path.join(d, 'known.tsv')
    open(p, 'w', encoding='utf-8').write('S1\t^S1:hut_b_fishing\tS5\t2026-11-28\t2026-12-31\tB12: lift the stilt hut (build B)\n'
                                         'S7b\t^S7b:\tS5\t2026-11-28\t2026-12-31\tD040: the bridge tangle\n')
    K = fz.load_known(p)
    check('an accept row names its defect id or none', [k['defect'] for k in K] == ['', 'D040'], [k['defect'] for k in K])
    F = [f(), f(rule='S7b', sid='S7b:bridges 1 and 2@3,4', size='')]
    fz.mark(F, K)
    check('a row with no defect id accepts nothing: the finding is marked, not known', F[0].get('nodefect') and not F[0].get('known'))
    check('a row with a defect id accepts', F[1].get('known') and not F[1].get('nodefect'))
    check('the accepted-with-no-defect finding blocks even when small', fz.old_blocking([dict(F[0], size='m=0.1 h=1 b=0')]))
    r = rules.Result('S1', 't')
    r.add('fail', 'hut_b_fishing (village_V1_1)', '(1,2,3)', 'floats', key='k1')
    r.findings[0]['size'] = 'm=1.20 h=5.0 b=1'
    r.findings[0]['sid'] = 'S1:k1'
    out = os.path.join(d, 'findings.tsv')
    rules.write([r], out)
    back = fz.read_tsv(out)
    check('the size column goes through write and read', back[0]['size'] == 'm=1.20 h=5.0 b=1' and fz.visible(back[0]), back)
    old = os.path.join(d, 'old.tsv')
    open(old, 'w', encoding='utf-8').write('id\trule\tseverity\tobject\tplace\twhat\tsid\tknown\nS1:a\tS1\tfail\ta (b)\t(1,2)\tx\tS1:a\t\n')
    check('a findings file from before the size column reads (no size)', fz.read_tsv(old)[0]['size'] == '')
K = fz.load_known()
check('every known-red row names its defect (relay 11-30)', all(k['defect'] for k in K), [k['what'][:40] for k in K if not k['defect']])
check('the D130 sibling is read with the default list', any(k['defect'] == 'D130' for k in K) and fz.known_files()[1:])
check('D050 (hut_b_fishing, village_V1_1) is not accepted under D130',
      not any(k['rx'].search('S1:hut_b_fishing (village_V1_1)@3330,4405') and k['defect'] != 'D050' for k in K))
# relay 11-30 (vc13 fallback): the hut may be accepted for vc13 under its own D050 row only, dated, expiring at the next build
check('an accepted D050 hut row expires by 2026-12-02',
      all(k['until'] and k['until'] <= '2026-12-02' for k in K if k['defect'] == 'D050'))
check('Result.add keeps k and m for the sizes pass', rules.Result('S1', 't').add('fail', 'o', 'p', 't', k=3, m=0.7) is None)

# coordinator-3 11-30: vc13's noown gate printed "new fails 0, old blocks 0" and was red on 120 new findings of severity 'finding'.
N = [f(sev='finding', size='m=0.1 h=1 b=0', sid=f'S4:x{i}') for i in range(120)]
code, L = fz.gate(N, [], [])
check('(1) 120 new findings, no fails: the summary counts them as blocking',
      code == 1 and L[0].startswith('gate: new findings 120 (blocking), new fails 0'), L[0])
check('(1) the last line is RED and names the cause', L[-1].startswith('GATE: RED') and '120 new findings (0 fails, 120 findings)' in L[-1], L[-1])
code, L = fz.gate([], [f()], [], nf=0)
check('(1) RED names an old block too', code == 1 and 'old findings block' in L[-1] and 'new findings' not in L[-1], L[-1])
code, L = fz.gate([], [], [], nf=0)
check('(1) nothing blocks: GATE: PASS', code == 0 and L[-1].startswith('GATE: PASS'), L)
import io  # noqa: E402
import contextlib  # noqa: E402
buf = io.StringIO()
with contextlib.redirect_stdout(buf):
    fz.print_old([], [], N[:3])
check("(1) print_old's header counts the new findings", buf.getvalue().startswith('new findings 3 (blocking), new fails 0'), buf.getvalue()[:80])

# D137: a count over an owner ("75 prefab roots pack only ... e.g. (7567,7644)") keeps its id when the count and its example move.
c11 = dict(rule='C3', sev='finding', obj='town_B1', place='e.g. (7567,7644)', text='75 prefab roots pack only', id='C3:pack only:town_B1')
c13 = dict(c11, place='e.g. (8249,7096)', text='73 prefab roots pack only')
check('D137: C3 town_B1 at 75 (vc11) and 73 (vc13) is one finding, kept not new',
      fz.stable_id(c11) == fz.stable_id(c13) == 'C3:pack only:town_B1' and not fz.compare(fz.with_ids([c11]), fz.with_ids([c13]))['new'])
check('a placed finding keeps its 5 m place in its id', fz.stable_id(f()) == 'S1:hut_b_fishing (village_V1_1)@0,0')
import prebuild  # noqa: E402
with tempfile.TemporaryDirectory() as d:
    hdr = 'id\trule\tseverity\tobject\tplace\twhat\tsid\tknown\tsize\n'
    base = os.path.join(d, 'base.tsv')
    open(base, 'w', encoding='utf-8').write(hdr + 'S4:a\tS4\tfinding\ta (b)\t(1,2)\tx\tS4:a\t\t\n')
    plan = os.path.join(d, 'plan_findings.tsv')
    open(plan, 'w', encoding='utf-8').write(hdr + 'S4:a\tS4\tfinding\ta (b)\t(1,2)\tx\tS4:a\t\t\n'
                                            'S4:zz_test_new\tS4\tfinding\tq (r)\t(3,4)\ty\tS4:zz_test_new\t\t\n')
    man = os.path.join(d, 'manifest.tsv')
    open(man, 'w').write('x')
    check('(2) wi plan before any pass says the gate is not judged yet', 'not judged yet' in prebuild.plan_gate(d, man)[0])
    prebuild.write_gate_file(d, 'cwe_test_w', plan, base, None, [])
    L = prebuild.plan_gate(d, man)
    check('(2) wi plan prints the pass\'s count: new findings 1 (blocking), new fails 0',
          L[0].startswith('gate: new findings 1 (blocking), new fails 0') and L[-1].startswith('GATE: RED'), L)
    check('(2) the new finding is listed by its sid, to file an accept row', any('S4:zz_test_new' in l for l in L), L)
    os.utime(man, (os.path.getmtime(plan) + 10, os.path.getmtime(plan) + 10))
    check('(2) a plan newer than its pass says STALE', 'STALE' in prebuild.plan_gate(d, man)[0])
    code, L2 = prebuild.gate_of('cwe_test_w', plan, base, None, [])
    check('(2) wi pass and wi plan end on the same line', code == 1 and L2[-1].startswith(L[-1].split(' [settings')[0]))

    # D137 (coordinator-3 11-30): vc13 ran with a settings file (145 keys at 1, worksite_ground=1) and its gate judged the shipping
    # profile only (worksite_ground=0): the work-site roots 0.35 m up, four S1 rows of a game-off judgement.
    import spawned  # noqa: E402
    check('D137: with no settings file, the shipping profile only', spawned.OVERLAY[0] is None and spawned.overlay_tag() == ''
          and spawned.overlay_label() == 'shipping profile only' and spawned.layer_name() == 'spawned')
    check('D137: the gate line warns for a pass with the shipping profile only',
          any('WARNING' in l and 'shipping profile only' in l for l in L) and L[-1].startswith('GATE: RED'), L)
    ship = spawned.settings()
    key = next(k for k, v in ship.items() if v.strip() in ('0', ''))      # (a key the profile ships off: the batch turns it on)
    ov = os.path.join(d, 'vc13_battle_settings.txt')
    open(ov, 'w', encoding='utf-8').write(f'# a batch profile\n{key}=1\ncwe_test_only_key=7\n')
    try:
        try:
            spawned.use_overlay(os.path.join(d, 'nope.txt'))
            check('D137: a missing --settings file is refused', False)
        except SystemExit:
            check('D137: a missing --settings file is refused', spawned.OVERLAY[0] is None)
        spawned.use_overlay(ov)
        S = spawned.settings()
        check(f'D137: the settings file is read over the profile ({key} 0 -> 1)', spawned.on(S, key) and S['cwe_test_only_key'] == '7'
              and len(S) == len(ship) + 1)
        check('D137: --set still wins over the settings file', not spawned.on(spawned.settings(overrides=[f'{key}=0']), key))
        tag = spawned.overlay_tag()
        check('D137: the spawned layer is named by the settings file (no profile-only layer read for a batch)',
              tag.startswith('settings=vc13_battle_settings-') and spawned.layer_name() == 'spawned@' + tag
              and spawned.layer_name('wild_hitch_fence=0') == f'spawned@{tag},wild_hitch_fence=0')
        open(ov, 'a', encoding='utf-8').write('another=1\n')
        check('D137: a changed settings file is another layer', spawned.overlay_tag() != tag)
        code, G = fz.gate([], [], [], nf=0, settings=spawned.overlay_label())
        check('D137: the gate names the settings file in its first and last lines',
              'settings: ' + ov in G[0] and G[-1].startswith('GATE: PASS') and ov in G[-1], G)
        prebuild.write_gate_file(d, 'cwe_test_w', plan, base, None, [], spawned.overlay_label())
        L = prebuild.plan_gate(d, man)
        check('D137: wi plan prints the settings the pass judged with, and no warning when they match',
              ov in L[0] and not any('WARNING' in l for l in L), L)
        prebuild.write_gate_file(d, 'cwe_test_w', plan, base, None, [], 'shipping profile only')
        check('D137: wi plan --settings warns when the pass judged with other settings',
              any('this call names' in l for l in prebuild.plan_gate(d, man)))
    finally:
        spawned.use_overlay(None)
    sv = prebuild.settings_verdict
    check('D137: passcheck: an OK pass with no settings warns, and is refused for a batch build (--need-settings)',
          sv('OK', dict(settings=None), False).startswith('OK (WARNING') and sv('OK', dict(settings='shipping profile only'), True).startswith('NO SETTINGS')
          and sv('OK', dict(settings=ov + ' (settings=x)'), True) == 'OK' and sv('FAIL', dict(settings=None), True) == 'FAIL')
    pf = os.path.join(d, 'wi_pass.txt')
    prebuild.write_pass(pf, 'PASS', 'h', 'c', '', [], [f'settings\t{ov} (settings=x)'])
    check('D137: the PASS file keeps the settings line', prebuild.read_pass(pf)['settings'] == f'{ov} (settings=x)')

# D137 F (coordinator-3 11-30): findings a player does not see compare by (rule, kind, owner) count; a rising count blocks; visible
# ones stay by stable id; the gate prints each bucket's base and now count
def ff(rule, obj, x, y, sev='finding', size=''):
    return dict(rule=rule, sev=sev, obj=obj, place=f'({x},{y})', text='t', size=size)


B_ = fz.with_ids([ff('S2c', 'animation_point (village_B5_2)', 100, 100), ff('S2c', 'animation_point (village_B5_2)', 200, 200),
                  ff('S2', 'stone_pile_b (scene.xscene)', 300, 300, size='m=0.2 h=0.5 b=0'),
                  ff('S1', 'hut_a (village_X)', 400, 400, 'fail', 'm=1.2 h=6 b=1')])
N_ = fz.with_ids([ff('S2c', 'animation_point (village_B5_2)', 100, 100), ff('S2c', 'animation_point (village_B5_2)', 250, 250),  # moved
                  ff('S2', 'stone_pile_b (scene.xscene)', 330, 330, size='m=0.2 h=0.5 b=0'),                               # re-laid
                  ff('S2', 'stone_pile_b (scene.xscene)', 360, 360, size='m=0.2 h=0.5 b=0'),                               # one more
                  ff('S1', 'hut_a (village_X)', 420, 420, 'fail', 'm=1.2 h=6 b=1')])                                       # visible, moved
c_ = fz.compare(B_, N_)
bk = {x['key']: x for x in c_['buckets']}
check('D137 F: a hidden finding with a new id in a bucket whose count holds is churn, not new',
      [f['place'] for f in c_['churn']] == ['(250,250)'] and ('S2c', 'animation_point', 'village_B5_2') in bk
      and not bk[('S2c', 'animation_point', 'village_B5_2')]['blocks'] and all(f['place'] != '(250,250)' for f in c_['new']))
check('D137 F: a bucket whose count rises blocks, its new ids new (base 1, now 2)',
      bk[('S2', 'stone_pile_b', 'scene.xscene')]['blocks'] and bk[('S2', 'stone_pile_b', 'scene.xscene')]['base'] == 1
      and bk[('S2', 'stone_pile_b', 'scene.xscene')]['now'] == 2 and sorted(f['place'] for f in c_['new'] if f['rule'] == 'S2') == ['(330,330)', '(360,360)'])
check('D137 F: a visible finding is still compared by its stable id (moved 20 m: new, no bucket)',
      [f['place'] for f in c_['new'] if f['rule'] == 'S1'] == ['(420,420)'] and not any(k[0] == 'S1' for k in bk))
code_, gl_ = fz.gate(c_['new'], fz.old_blocking(c_['kept']), [], buckets=c_['buckets'])
check('D137 F: the gate prints each bucket with its base and now count, the rising one marked',
      code_ == 1 and any('BUCKET RISE  S2 stone_pile_b (scene.xscene): base 1, now 2' in l for l in gl_)
      and any('BUCKET held  S2c animation_point (village_B5_2): base 2, now 2' in l for l in gl_)
      and any('2 buckets, 1 rising (block), 1 held or fewer (churn, 1 findings)' in l for l in gl_), gl_)
c2_ = fz.compare(B_, [f for f in N_ if f['rule'] == 'S2c'])
code2_, gl2_ = fz.gate(c2_['new'], fz.old_blocking(c2_['kept']), [], buckets=c2_['buckets'])
check('D137 F: churn alone, the counts held or fewer: the gate passes', code2_ == 0 and gl2_[-1].startswith('GATE: PASS'), gl2_)
nk_ = fz.with_ids([ff('S2c', 'animation_point (village_B5_2)', 100, 100), ff('S2c', 'animation_point (village_B5_2)', 250, 250),
                   ff('S2c', 'animation_point (village_B5_2)', 290, 290)])
nk_[2]['known'] = 'S5 until 2026-12-07'
c3_ = fz.compare(B_, nk_)
check('D137 F: an accepted (known) finding does not count toward its bucket: 2 held, no block',
      not c3_['new'] and [x['blocks'] for x in c3_['buckets']] == [False])

# D140: a rule's --set k=v reaches the rule, not wi's --settings (argparse abbreviations ate it: 'no such file')
import wi  # noqa: E402
a_, rest_ = wi.parser().parse_known_args(['rules', 'M', 'w', '--settings', 'b.txt', '--only', 'W8', '--set', 'water_dry_draw=1'])
check('D140: --set goes to the rule, --settings to wi', a_.settings == 'b.txt' and rest_ == ['--only', 'W8', '--set', 'water_dry_draw=1'])
a_, rest_ = wi.parser().parse_known_args(['rules', 'M', 'w', '--set', 'k=1'])
check('D140: --set alone is not read as --settings', a_.settings is None and rest_ == ['--set', 'k=1'])

# D067 (vc14 item 7): R4 judges a land-growth lane by its laid lg_ way, not by its straight graph connector
import numpy as np  # noqa: E402
import road_rules  # noqa: E402
import paint  # noqa: E402
TB, NLc = chr(9), chr(10)
with tempfile.TemporaryDirectory() as d:
    with open(os.path.join(d, 'native_road_graph_w.tsv'), 'w', encoding='utf-8') as f:
        f.write(TB.join(['1', 'T3', '', 'road', 'land_growth', 'a', 'b', '0,0 100,0']) + NLc)        # its lane bends north of it
        f.write(TB.join(['2', 'T3', '', 'road', 'land_growth', 'c', 'd', '0,500 100,500']) + NLc)    # no lane near: a link only
        f.write(TB.join(['3', 'T2', '', 'road', '', 'e', 'f', '0,900 100,900']) + NLc)               # a native road
    with open(os.path.join(d, 'native_land_paths_w.tsv'), 'w', encoding='utf-8') as f:
        f.write('# id rank from to polyline' + NLc + TB.join(['lg_1', 'lane', '', '', '5,3 50,40 98,8']) + NLc)
    E_ = road_rules.edges(d, 'w')
    check('D067: a land-growth connector with its laid lane at an end is that lane\'s; one with no lane near and a native road are not',
          road_rules.lg_laid(E_) == {'g1': True} and [e['id'] for e in E_] == ['g1', 'g2', 'g3', 'lg_1']
          and [e['connector'] for e in E_[:3]] == [True, True, False], [e['id'] for e in E_])
    check('D067: the join is LG_JOIN (15 m) from either end',
          road_rules.LG_JOIN == 15.0 and road_rules.lg_laid(E_, join=2.0) == {} and road_rules.lg_laid(E_, join=600.0) == {'g1': True, 'g2': True})

    class _P:
        R = True

        def sample(self, X, Y, keys):
            return {'bushy': np.where(np.asarray(Y) < 20, 1.0, 0.0)}     # bushes along y < 20: under g1's straight line and lg_1's ends
    real_set = paint.settlements
    paint.settlements = lambda M, scene: []
    try:
        r_ = paint.r4(d, 'w', P=_P())
    finally:
        paint.settlements = real_set
    ids_ = sorted(f['id'].split(':', 1)[1] for f in r_.findings)
    check('D067: R4 -- g1\'s straight line under bushes is not failed (exempt, judged as its lane); g2 (no lane near) and the native '
          'road are judged; the laid lane lg_1 is judged on its own line', 'g1' not in ids_ and r_.cov['exempt'] == 1
          and r_.cov['judged'] == 3, (ids_, dict(r_.cov)))

# D137 C (released 11-30 with conditions): a land-growth stone pile bedded as designed (LIE_SINK x scale under its footprint's mean
# ground, within S2_BED_TOL) passes S2's share line; deeper it is found
import grounds  # noqa: E402
sys.path.insert(0, os.path.dirname(HERE))
import land_growth_build as lgb_  # noqa: E402
G_ = grounds.Grid(np.full((81, 81), 10.0), -20, -20, 0.5, 'stub')
V_ = np.array([[x, y, z] for x in (-1.0, 1.0) for y in (-1.0, 1.0) for z in (9.8, 10.3)])


def frame(z, s=1.0):
    return np.array([[s, 0, 0, 0], [0, s, 0, 0], [0, 0, s, z]], float)


des = lgb_.LIE_SINK * 1.4
b0 = rules.s2_bedded('stone_pile_green_a@1.4', frame(10.0 - des, 1.4), G_, V_)
b1 = rules.s2_bedded('stone_pile_green_a@1.4', frame(10.0 - des - 0.04, 1.4), G_, V_)
b2 = rules.s2_bedded('stone_pile_green_a@1.4', frame(10.0 - des - 0.10, 1.4), G_, V_)
ok_ = lambda b: b[1] <= b[0] + rules.S2_BED_TOL   # noqa: E731
check('D137 C: a stone pile at its design depth (LIE_SINK x 1.4 = %.3f m) passes; 4 cm deeper (inside the 5 cm tolerance) passes; '
      '10 cm deeper fails' % des, abs(b0[0] - des) < 1e-9 and abs(b0[1] - des) < 1e-9 and ok_(b0) and ok_(b1) and not ok_(b2), (b0, b1, b2))
check('D137 C: only the bedded rubble kinds have a design (a crate, a native building none)',
      rules.s2_bedded('bd_crate_a', frame(9.0), G_, V_) is None and rules.s2_bedded('european_village_house_a', frame(9.0), G_, V_) is None
      and rules.S2_BEDDED == ('stone_pile_', 'ruinous_battania_castle_stone_heap_'))

# D149 (12-01): on a plan, R1 and R2 judge the plan's roads, nodes, lanes and settlements (rules.main hands them the module; vc14's
# g156 'new' water fail and 73 % slope were the vc13 build's route judged on the plan's ground)
with tempfile.TemporaryDirectory() as mod_, tempfile.TemporaryDirectory() as ov_:
    for dd, y in ((mod_, 0), (ov_, 300)):
        with open(os.path.join(dd, 'native_road_graph_w.tsv'), 'w', encoding='utf-8') as f:
            f.write(TB.join(['156', 'T3', '', 'road', '', 'a', 'b', f'0,{y} 100,{y}']) + NLc)
        with open(os.path.join(dd, 'native_road_nodes_w.tsv'), 'w', encoding='utf-8') as f:
            f.write(TB.join(['a', 'gate:v', '0', str(y)]) + NLc + TB.join(['b', 'junction', '100', str(y)]) + NLc)
        with open(os.path.join(dd, 'native_settlements_w.tsv'), 'w', encoding='utf-8') as f:
            f.write(TB.join(['v', 'village', '0', str(y), '0', str(y), str(50 + y), '50']) + NLc)
    was_ = grounds.OVERLAY[0]
    try:
        grounds.OVERLAY[0] = None
        e0 = road_rules.edges(mod_, 'w')
        t0 = road_rules.towns(mod_, 'w')
        grounds.OVERLAY[0] = ov_
        e1 = road_rules.edges(mod_, 'w')
        t1 = road_rules.towns(mod_, 'w')
    finally:
        grounds.OVERLAY[0] = was_
    check('D149: with no plan, R1 and R2 read the module\'s road graph and nodes',
          [e['pts'][0][1] for e in e0] == [0.0] and e0[0]['ends'][0] == (0.0, 0.0) and t0 == [('v', 0.0, 0.0, 50.0)], (e0, t0))
    check('D149: on a plan, the plan\'s (its g156 at y 300, its nodes; the settlements are R-132 D147\'s, ca435370)',
          [e['pts'][0][1] for e in e1] == [300.0] and e1[0]['ends'][1] == (100.0, 300.0), (e1, t1))
# D150: a small rock of a native rock pile (spoil heaps) set in at its origin passes S2's share line; sunk past S2_SET_IN_TOL it is found
si0 = rules.s2_set_in('nord_small_rock_06', frame(10.01), G_)    # as nord_rock_pile_03 sets it (origin 0.01 m over the pile's ground)
si1 = rules.s2_set_in('nord_small_rock_06@0.9', frame(9.92), G_)   # V1_1's 0.08 m under
si2 = rules.s2_set_in('nord_small_rock_09', frame(9.7), G_)        # seeded: 0.3 m under
check('D150: a pile rock at its design (origin on the ground) and 8 cm under passes; 30 cm under is found',
      si0 <= rules.S2_SET_IN_TOL and si1 <= rules.S2_SET_IN_TOL and si2 > rules.S2_SET_IN_TOL, (si0, si1, si2))
check('D150: only the rock piles small rocks (a barrel, a stone pile none)',
      rules.s2_set_in('bd_barrel_a', frame(10.0), G_) is None and rules.s2_set_in('stone_pile_green_a', frame(10.0), G_) is None
      and rules.S2_SET_IN == ('nord_small_rock_',))
done()
