"""Unit tests for M7 (R-132; spawners.py, spawned.py, m7.py T1/T2, S5's town_max): synthetic sources, sites and rooms with known
answers, and the real contract table against the real source. python -I test_m7.py"""
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import m7  # noqa: E402
import spawned  # noqa: E402
import spawners  # noqa: E402

FAILS = []
WORK_SHARE_SHA = "77b9a842ae85"   # WorkCalendar.Share as work_share ports it (sha1 of its body, comments and spaces out)
NL, TAB = chr(10), chr(9)


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def write(p, text):
    os.makedirs(os.path.dirname(p), exist_ok=True)
    open(p, 'w', encoding='utf-8', newline='').write(text)


# ------------------------------------------------------------------ the scanner and the contract
with tempfile.TemporaryDirectory() as src:
    write(os.path.join(src, 'A', 'Camp.cs'), NL.join([
        'namespace X {',
        '  public class Camp {',
        '    private void Pitch(Scene scene) {',
        '      var a = GameEntity.Instantiate(scene, "tent", true);',
        '      // GameEntity.Instantiate(scene, "commented", true);',
        '      string s = "GameEntity.Instantiate(";',
        '      if (a == null) { var b = GameEntity.CreateEmpty(scene, false); }',
        '    }',
        '    public static GameEntity Make(Scene s) => GameEntity.Instantiate(s, "pole", true);',
        '  }',
        '}']))
    found = spawners.sites(src)
    check('scanner: 3 call sites (a comment and a string are not), each in its method with its ordinal',
          [(f, m, n) for f, m, n, _ in found] == [('A/Camp.cs', 'Make', 1), ('A/Camp.cs', 'Pitch', 1), ('A/Camp.cs', 'Pitch', 2)])
    rows = [dict(file='A/Camp.cs', method='Pitch', n=1, cls='fixed', what='tent', switch='-', port='camp', reason='table'),
            dict(file='A/Camp.cs', method='Pitch', n=2, cls='engine', what='holder', switch='-', port='-', reason='-'),
            dict(file='A/Camp.cs', method='Gone', n=1, cls='state', what='x', switch='-', port='-', reason='')]
    missing, stale, bad = spawners.check(rows, found)
    check('check: Make #1 has no row; Gone #1 is stale; a state row with no reason breaks the contract',
          [s[:3] for s in missing] == [('A/Camp.cs', 'Make', 1)] and [r['method'] for r in stale] == ['Gone'] and len(bad) == 1)
    tp = os.path.join(src, 'spawners.tsv')
    write(tp, NL.join(TAB.join([r['file'], r['method'], str(r['n']), r['cls'], r['what'], r['switch'], r['port'], r['reason'] or '-'])
                      for r in rows[:2]) + NL + TAB.join(['A/Camp.cs', 'Make', '1', 'fixed', 'pole', '-', '-', 'a road table']) + NL)
    r = m7.t1(src=src, table=tp, ported={'camp'})
    check('T1: a ported fixed row is judged, an unported fixed row is "could not judge", an engine row exempt, no fail',
          (r.cov['eligible'], r.cov['judged'], r.cov['unjudged'], r.cov['exempt'], len(r.fails)) == (3, 1, 1, 1, 0))
    r = m7.t1(src=src, table=tp, ported=set())
    check('T1: with no port, both fixed rows are "could not judge"', r.cov['unjudged'] == 2)

with tempfile.TemporaryDirectory() as src:
    write(os.path.join(src, 'B.cs'), NL.join(['class B {', '  void Gap(Scene s) { GameEntity.Instantiate(s, "x", true); }',
                                               '  void Off(Scene s) { GameEntity.Instantiate(s, "y", true); }', '}']))
    tp = os.path.join(src, 't.tsv')
    write(tp, TAB.join(['B.cs', 'Gap', '1', 'fixed_gap', 'x', '-', '-', 'needs the navmesh']) + NL
          + TAB.join(['B.cs', 'Off', '1', 'fixed', 'y', 'some_switch', '-', 'a table']) + NL)
    r = m7.t1(src=src, table=tp, ported=set(), S={'some_switch': '0'})
    check("T1: a fixed_gap row is a finding (known red, not 'could not judge'); a fixed row whose switch is off in the profile is exempt",
          r.cov['unjudged'] == 0 and len(r.findings) == 1 and r.findings[0]['sev'] == 'finding' and 'needs the navmesh' in r.findings[0]['text']
          and r.exempt_by.get('off in the profile (ported when its switch ships)') == 1)
    r = m7.t1(src=src, table=tp, ported=set(), S={'some_switch': '1'})
    check('T1: the same fixed row with its switch on is "could not judge" again', r.cov['unjudged'] == 1)
import findings as fz  # noqa: E402
r = m7.t1()
G = fz.with_ids([dict(rule='T1', sev=f['sev'], obj=f['obj'], place=f['place'], text=f['text']) for f in r.findings])
K = fz.load_known()
check(f"the real T1: its fixed_gap findings ({len(G)}) are all on the known-red list", len(G) == 4 and all(fz.known_row(g, K) for g in G))

rows = spawners.load()
missing, stale, bad = spawners.check(rows, spawners.sites())
check(f'the real contract: every call site of the mod has a row, no stale or broken row ({len(rows)} rows)', not missing and not stale and not bad)
check('the real contract: every port it names exists in spawned.PORTS',
      all(x['port'] in spawned.PORTS for x in rows if x['port'] not in ('', '-')))
check('the real contract: WildernessLife.Props is fixed and ported', any(x['method'] == 'Props' and x['file'].endswith('WildernessLife.cs')
                                                                         and x['cls'] == 'fixed' and x['port'] == 'wilderness' for x in rows))

# ------------------------------------------------------------------ the .NET Framework primitives (rng.py; values from PowerShell 5.1)
import rng  # noqa: E402
check('string_hash: .NET Framework 64-bit values (lp_inn_0, a, empty, lp_alehouse_4, town_V1, a space and !)',
      [rng.string_hash(s) for s in ('lp_inn_0', 'a', '', 'lp_alehouse_4', 'town_V1', 'Sargot tavern!')]
      == [-1945143023, 372029373, 371857150, 2143288624, -1227606462, -1575853057])
R = rng.Random(42)
check('Random(42): Next() x5 as .NET', [R.next() for _ in range(5)] == [1434747710, 302596119, 269548474, 1122627734, 361709742])
R = rng.Random(-12345)
v = [R.next(100) for _ in range(3)]
d = R.next_double()
check('Random(-12345): Next(100) x3, NextDouble, Next(-5, 17) as .NET', v == [6, 7, 77] and repr(d) == '0.5111392687592372' and R.next(-5, 17) == 12)
check('Random(int.MinValue): Next() as .NET', rng.Random(-2147483648).next() == 1559595546)
ok = True
for l in open(os.path.join(HERE, 'testdata_m7', 'sort_ref.txt'), encoding='utf-8').read().split():
    n_, mod, ref = l.split('|')
    items = [(((i * 37) % int(mod)) / 10.0, i) for i in range(int(n_))]
    ok &= [t for _s, t in rng.list_sort(items, lambda a, b: (b[0] > a[0]) - (b[0] < a[0]))] == [int(x) for x in ref.split(',')]
check("list_sort: List<T>.Sort's order of equal items as the game's .NET 4.7.2 introsort (testdata_m7/sort_ref.txt, from a 4.7.2-targeted "
      "exe: 5, 20, 108 and 300 items with ties)", ok)

# ------------------------------------------------------------------ settings
with tempfile.TemporaryDirectory() as d:
    p = os.path.join(d, 'p.txt')
    write(p, '# c' + NL + 'a=1' + NL + 'b = 0' + NL + 'x' + NL + '# Off.wild=0' + NL)
    S = spawned.settings(p, ['b=1', 'c=2'])
    check('settings: profile lines, comments skipped, overrides win', S == {'a': '1', 'b': '1', 'c': '2'} and spawned.on(S, 'b')
          and not spawned.on(S, 'zz'))
check('the shipping profile reads: wilderness on, wild_hitch_fence 1, interiors_in_buildings 1',
      all(spawned.on(spawned.settings(), k) for k in ('wilderness', 'wild_hitch_fence', 'interiors_in_buildings')))

# ------------------------------------------------------------------ WildernessLife's port
flat = lambda x, y: np.full(np.shape(x), 50.0)  # noqa: E731
site = dict(id='lp_alehouse_4', kind='relay_post', culture='vlandia', owner='v', x=3243.3, y=3243.3, z=53.0, heading=180.0, radius=20.0,
            flags=set(), template='alehouse')
P = spawned.wild_props(site, 0, ['campfire', 'bd_barrel_c', 'horse_barrier_a'], flat)
a2 = math.pi + 2 * spawned.GOLDEN
check('wild_props: prop i at heading + i golden angles, min(radius, 4 + 3.5 i) out, on the ground, turned by angle + pi',
      np.allclose(P[2]['M'][:3, 3], [3243.3 + 11 * math.cos(a2), 3243.3 + 11 * math.sin(a2), 50.0])
      and np.allclose(P[2]['M'][:2, 0], [math.cos(a2 + math.pi), math.sin(a2 + math.pi)]))
check("wild_props: D061's horse_barrier_a is slot 2 of the relay post's ring, 11 m from the site (min(20, 4 + 3.5 x 2))",
      abs(math.hypot(P[2]['M'][0, 3] - 3243.3, P[2]['M'][1, 3] - 3243.3) - 11) < 1e-6)
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'wilderness_sites_w.tsv'), '# frame' + NL + '# id' + NL + NL.join(TAB.join(map(str, r)) for r in [
        ('lp_alehouse_4', 'relay_post', 'vlandia', 'v', 100, 100, 50, 180, 20, 'land_growth', 'alehouse'),
        ('lp_inn_0', 'inn', 'battania', 'c', 300, 300, 50, -90, 30, '', 'hall_inn'),
        ('lm_0', 'landmark', 'vlandia', 'v', 500, 500, 50, 0, 10, '', 'x'),
        ('cg_0', 'campground', 'vlandia', 'v', 700, 700, 50, 0, 40, '', 'x')]) + NL)
    base = dict(wilderness='1', wild_hitch_fence='0', alive_inn_yard='1')
    pl, notes = spawned.wilderness(M, 'w', base, flat)
    names = [p['prefab'] for p in pl]
    check('wilderness: a relay post gets campfire, bd_barrel_c and the horse_barrier_a with wild_hitch_fence=0',
          names[:3] == ['campfire', 'bd_barrel_c', 'horse_barrier_a'])
    check('wilderness: an inn gets its 6 props, the yard (9, from slot 6) and the night torches (3, from slot 16); a landmark and a '
          'campground (state) get none', len(pl) == 3 + 6 + 9 + 3 and sum(1 for p in pl if p['note'] == 'yard') == 9
          and [p['key'] for p in pl if p['note'] == 'night'][0] == 'lp_inn_0/16' and notes.get('campground') == 1)
    pl1, _ = spawned.wilderness(M, 'w', dict(base, wild_hitch_fence='1', alive_inn_yard='0'), flat)
    check('wilderness: wild_hitch_fence=1 puts fence_a in the barrier place (D061 fixed); alive_inn_yard=0 drops the yard',
          'horse_barrier_a' not in [p['prefab'] for p in pl1] and [p['prefab'] for p in pl1][2] == 'fence_a' and len(pl1) == 3 + 6)
    pl0, _ = spawned.wilderness(M, 'w', dict(base, wilderness='0'), flat)
    check('wilderness: wilderness=0 places nothing', pl0 == [])

# ------------------------------------------------------------------ Signposts' port
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'native_scene_map_w.txt'), 'scale=50.0' + NL + 'cx0=1000.000' + NL + 'cy0=2000.000' + NL)
    # a junction (0) at scene (100, 100) with roads east to town_A's gate (1), north to village_B's gate (2), west to a dead end (3)
    write(os.path.join(M, 'native_road_nodes_w.tsv'), NL.join(TAB.join(r) for r in [
        ('0', 'junction', '1100', '2100'), ('1', 'gate:town_A', '1400', '2100'), ('2', 'gate:village_B', '1100', '2300'),
        ('3', 'end', '900', '2100')]) + NL)
    seg = lambda t, a, b, pts: TAB.join([str(len(pts)), t, 'v', 'dirt', '', a, b, ' '.join(f'{x},{y}' for x, y in pts)])  # noqa: E731
    write(os.path.join(M, 'native_road_graph_w.tsv'), NL.join([
        seg('T1', '0', '1', [(1100, 2100), (1250, 2100), (1400, 2100)]),
        seg('T2', '2', '0', [(1100, 2300), (1100, 2200), (1100, 2100)]),
        seg('T3', '0', '3', [(1100, 2100), (900, 2100)])]) + NL)
    write(os.path.join(M, 'native_settlements_w.tsv'), TAB.join(['town_A', 'A', '400', '100']) + NL + TAB.join(['village_B', 'B', '100', '300']) + NL)
    pl, notes = spawned.signposts(M, 'w', dict(roads_signposts='1'), flat)
    j = [p for p in pl if p['owner'] == 'node0']
    post = j[0]['M'][:3, 3]
    check('signposts: the junction has a post and 2 boards (the dead end leads nowhere): T1 east first, the post 4 m right of it '
          '(south), 0.2 m into the ground', [p['prefab'] for p in j] == ['bd_pole_3m', 'shop_sign__a', 'shop_sign__a']
          and np.allclose(post, [100, 96, 49.8]))
    check("signposts: the first board 0.3 m east, 2.7 m up, turned atan2(-dx, dy) (east: -90 deg); the second 2.4 m up, north",
          np.allclose(j[1]['M'][:3, 3], [100.3, 96, 52.7]) and np.allclose(j[1]['M'][:2, 0], [0, -1], atol=1e-9)
          and np.allclose(j[2]['M'][:3, 3], [100, 96.3, 52.4]))
    g1 = [p for p in pl if p['owner'] == 'node1'][0]['M'][:3, 3]
    check("signposts: town_A's gate post 15 m out along its road (west) and 4 m to its right (north)", np.allclose(g1, [385, 104, 49.8]))
    check('signposts: three posts (the junction, two gates), none for the dead end; roads_signposts=0 places none',
          notes['posts'] == 3 and spawned.signposts(M, 'w', dict(roads_signposts='0'), flat)[0] == [])
    check('signposts: a board is a part (a child of its post, hung by design), a post is not',
          all(p.get('part') for p in j[1:]) and not j[0].get('part'))

# ------------------------------------------------------------------ TavernLife's ports
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'wilderness_sites_w.tsv'), TAB.join(map(str, ('lp_inn_0', 'inn', 'battania', 'c', 300, 300, 50, -90, 30, '', 'hall_inn'))) + NL)
    pl, notes = spawned.tavern_inns(M, 'w', dict(alive_tavern='1', alive_tavern_inns='1'), flat)
    ang = 315 / 100.0                     # |hash('lp_inn_0')| = 1945143023; % 628 = 315
    d = (math.cos(ang), math.sin(ang)); side = (-d[1], d[0])
    yard = (300 + d[0] * 37, 300 + d[1] * 37); table = (yard[0] - side[0] * 4, yard[1] - side[1] * 4)
    by = {p['key']: p for p in pl}
    check("tavern_inns: lp_inn_0's yard at |hash| % 628 / 100 = 3.15 rad, radius + 7 m out; the musicians 5 m left, the table 4 m right",
          np.allclose(by['lp_inn_0/table']['M'][:2, 3], table) and np.allclose(by['lp_inn_0/musicians']['M'][:2, 3], (yard[0] + side[0] * 5, yard[1] + side[1] * 5)))
    check("tavern_inns: two chairs 1 m to each side turned +-1.57, Battania's board (BaghChal) 0.78 m over the table keeping its own frame",
          np.allclose(by['lp_inn_0/chair_npc']['M'][:2, 3], (table[0] + side[0], table[1] + side[1]))
          and by['lp_inn_0/board']['prefab'] == 'BoardGameBaghChal_FullSetup' and by['lp_inn_0/board']['keep_root']
          and abs(by['lp_inn_0/board']['M'][2, 3] - 50.78) < 1e-9 and by['lp_inn_0/board']['part'])
    check('tavern_inns: alive_tavern_inns=0 places nothing', spawned.tavern_inns(M, 'w', dict(alive_tavern='1', alive_tavern_inns='0'), flat)[0] == [])
    write(os.path.join(M, 'native_interiors4_w.tsv'), NL.join(TAB.join(r) for r in [
        ('L', 'town_V1', 'tavern', 'a', 'a', 'a', 'a', '100', '200', '52', '0', '1'),
        ('L', 'town_EW1', 'tavern', 'a', 'a', 'a', 'a', '500', '600', '80', '1', '0')]) + NL)
    write(os.path.join(M, 'interiors_in_buildings_w.tsv'), TAB.join(['town_EW1', 'tavern', '1', '2', '3', '0', '1', 'x']) + NL)
    S = dict(alive_tavern='1', alive_tavern_yard='1', interiors_closed='1', interiors_in_buildings='1')
    pl, notes = spawned.tavern_yards(M, 'w', S, flat)
    t = [p for p in pl if p['key'] == 'town_V1/yard/table']
    check("tavern_yards: Sargot's shut tavern (door forward +y, so out is -y): the table 6 m out, 5 m left at the door's ground (within 3 m), "
          "MuTorere (Vlandia's); EW1's tavern in its building gets none", notes['yards'] == 1 and t and np.allclose(t[0]['M'][:3, 3], [105, 194, 50])
          and any(p['prefab'] == 'BoardGameMuTorere_FullSetup' for p in pl))
    pl2, _ = spawned.tavern_yards(M, 'w', S, lambda x, y: np.full(np.shape(x), 40.0))
    check('tavern_yards: the drawn ground over 3 m off the door: the door height (52)', abs([p for p in pl2 if p['key'] == 'town_V1/yard/table'][0]['M'][2, 3] - 52) < 1e-9)

# ------------------------------------------------------------------ LandLookouts' port (reference: LookoutRules.Cairn compiled by the Framework)
REF = {'lk_0': [(0, 0, 0.836362243, 1.17082512), (0.9372527, 0.951153338, 2.80158, 0.569497168), (-1.24225056, 0.475837231, 5.454734, 0.7310558),
                (0.06835376, -1.97355783, 4.86144066, 0.7856132)],
       'lk_10': [(0, 0, 5.42174339, 1.30938625), (0.9538721, 0.932736754, 2.44001579, 0.5748638), (-1.6546874, 0.08292073, 3.961349, 0.6014924),
                 (0.425913543, -1.35144365, 4.354405, 0.7364848)]}
check('cairn_pieces: lk_0 and lk_10 as LookoutRules.Cairn (C# float32) to 1e-5', all(np.allclose(spawned.cairn_pieces(k), v, atol=1e-5) for k, v in REF.items()))
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'land_lookouts_w.tsv'), '# v2' + NL + NL.join(TAB.join(r) for r in [
        ('lk_0', '100', '100', '90', '6', '2122', '394', '109', '88', '1', '2', '3', '4', '5'),
        ('lk_1', '100', '100', '90', '61', '1', '1', '1', '1'), ('lk_0', '5', '5', '9', '6', '1', '1', '1', '1')]) + NL)
    spawned._CAMPAIGN.clear(); spawned._CAMPAIGN.update({'village_A': dict(culture='battania', pos=(2.2, 2.2), gate=None),
                                                         'town_B': dict(culture='empire', pos=(10, 10), gate=None)})
    write(os.path.join(M, 'native_scene_map_w.txt'), 'scale=50.0' + NL + 'cx0=0' + NL + 'cy0=0' + NL)
    pl, n = spawned.land_lookouts(M, 'w', dict(alive_places_land_lookouts='1'), flat)
    spawned._CAMPAIGN.clear()
    check("land_lookouts: one valid row (a 61 m radius and a second lk_0 are dropped); four of the nearest settlement's (Battania's) heaps, "
          "the top one at the ground - 0.05, scaled 1.17", n['lookouts'] == 1 and len(pl) == 4 and all(p['prefab'] == 'stone_pile_green_a' for p in pl)
          and np.allclose(pl[0]['M'][:3, 3], [100, 100, 49.95]) and abs(np.linalg.norm(pl[0]['M'][:3, 0]) - 1.17082512) < 1e-5)

# ------------------------------------------------------------------ NoticeBoards' port
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'native_scene_map_w.txt'), 'scale=50.0' + NL + 'cx0=0' + NL + 'cy0=0' + NL)
    write(os.path.join(M, 'native_settlements_w.tsv'), NL.join(TAB.join(r) for r in [
        ('town_A', 'town', '500', '500', '480', '500', '100'), ('village_B', 'village', '100', '100', '90', '100', '50'),
        ('castle_C', 'castle', '900', '900', '880', '900', '60')]) + NL)
    spawned._CAMPAIGN.clear(); spawned._CAMPAIGN.update({
        'town_A': dict(culture='empire', pos=(10, 10), gate=(9, 10)), 'village_B': dict(culture='empire', pos=(2, 2), gate=(1.8, 2)),
        'castle_C': dict(culture='empire', pos=(18, 18), gate=(17.6, 18))})
    pl, n = spawned.notice_boards(M, 'w', dict(alive_jobs='1', alive_jobs_boards_more='1', alive_real_gate='0'), flat)
    a = [p for p in pl if p['owner'] == 'town_A']
    check("notice_boards: town_A's board 14 m in from the campaign gate (450, 500) toward its centre and 6 m left (north): (464, 506), "
          "turned atan2(-1, 0) - pi/2; a village too (boards_more), no castle", n['boards'] == 2 and np.allclose(a[0]['M'][:3, 3], [464, 506, 50])
          and np.allclose(a[0]['M'][:2, 0], [math.cos(-math.pi), math.sin(-math.pi)], atol=1e-9) and not a[0].get('part') and a[1]['part'])
    pl, n = spawned.notice_boards(M, 'w', dict(alive_jobs='1', alive_jobs_boards_more='0', alive_real_gate='1'), flat)
    check("notice_boards: alive_real_gate=1 takes the world's gate (480, 500): the board at (494, 506); boards_more=0: towns only",
          n['boards'] == 1 and np.allclose(pl[0]['M'][:2, 3], [494, 506]))
    spawned._CAMPAIGN.clear()

# ------------------------------------------------------------------ Ambushes' port
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'native_scene_map_w.txt'), 'scale=50.0' + NL + 'cx0=0' + NL + 'cy0=0' + NL)
    write(os.path.join(M, 'native_road_nodes_w.tsv'), TAB.join(['0', 'end', '0', '500']) + NL + TAB.join(['2', 'end', '1000', '500']) + NL)
    pts = ' '.join(f'{x},500' for x in range(0, 1001, 10))
    write(os.path.join(M, 'native_road_graph_w.tsv'), TAB.join(['101', 'T2', 'v', 'dirt', '', '0', '2', pts]) + NL)
    hdr = '# id' + TAB + 'kind' + TAB + 'x' + TAB + 'y' + TAB + 'z' + TAB + 'facing' + TAB + 'flow'
    write(os.path.join(M, 'land_places_w.tsv'), '# run_year=300' + NL + hdr + NL + NL.join(TAB.join(r) for r in [
        ('lu_a', 'lurk', '200', '520', '5', '', '0.7'), ('lu_b', 'lurk', '400', '480', '5', '', '9.5'), ('lu_c', 'lurk', '600', '700', '5', '', '1'),
        ('lu_d', 'lurk', '800', '530', '5', '', '0.7'), ('co_e', 'cottage', '300', '520', '5', '', '50')]) + NL)
    hill = lambda x, y: np.where(np.asarray(y) > 500, 50.0 + (np.asarray(y) - 500) * 0.1, 50.0)  # noqa: E731
    sites = spawned.ambush_sites(M, 'w', hill)
    check('ambush_sites: the lurks on a road (lu_c 200 m off is dropped, the cottage is no lurk), busiest first: lu_b, then the 0.7 tie',
          [s['lurk'] for s in sites][0] == 'lu_b' and sorted(s['lurk'] for s in sites) == ['lu_a', 'lu_b', 'lu_d'] and [s['id'] for s in sites] == [0, 1, 2])
    a = [s for s in sites if s['lurk'] == 'lu_a'][0]
    b = sites[0]
    check("ambush_sites: the cover to the side that rises 1 m or more (north: +2 m at 20 m), else the place's own side (lu_b is south, "
          "the north rise of 2 m wins over its own side)", np.allclose(a['cover'], (0, 1)) and np.allclose(b['cover'], (0, 1)) and np.allclose(a['at'], (200, 500)))
    pl, n = spawned.ambushes(M, 'w', dict(ambushes='1', ambush_lurks='1'), hill)
    s0 = [p for p in pl if p['key'].startswith('ambush0/')]
    R = __import__('rng').Random(0)
    check('ambushes: site 0 dressed from Random(0 * 7919): 3 + Next(2) props, a wreck first, a bonfire last, the first 4-6 m toward the '
          'cover and within 6 m along', len(s0) == 3 + R.next(2) and s0[0]['prefab'] in ('bd_cartbroken_a', 'bd_cartbroken_c')
          and s0[-1]['prefab'] == 'fire_stones_bonfire' and 4 <= s0[0]['M'][1, 3] - 500 <= 6 and abs(s0[0]['M'][0, 3] - 400) <= 6)
    check('ambushes: ambush_lurks=0 (the ground scan) is named as not ported, not silently empty',
          'ground_scan' in spawned.ambushes(M, 'w', dict(ambushes='1', ambush_lurks='0'), hill)[1])

# ------------------------------------------------------------------ WorkLife's port
lab = spawned.work_labours()
check('work_labours: WorkCalendar.Spots read from the C# source (digging, harvest, laundry spots among them)',
      lab.get('sp_npc_farmer_digging') == 'Digging' and lab.get('sp_villager_filling_cart') == 'Harvest'
      and lab.get('sp_npc_villager_cloth_washing') == 'Laundry' and len(lab) > 30)
with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'native_settlements_w.tsv'), TAB.join(['village_A', 'village', '0', '0']) + NL + TAB.join(['town_B', 'town', '0', '0']) + NL)
    rows = [('village_A', '10', '20', '51', '0', '1', '-', 'sp_npc_villager_cloth_washing', 'sp_npc_villager_cloth_washing'),
            ('village_A', '30', '20', '52', '1', '0', '-', 'sp_npc_farmer_digging', 'sp_npc_farmer_digging'),
            ('town_B', '50', '20', '53', '0', '1', '-', 'sp_npc_villager_cloth_washing', 'sp_npc_villager_cloth_washing'),
            ('village_A', '70', '20', '54', '0', '1', '-', 'sp_npc_farmer_digging', 'sp_common'),
            ('village_A', '90', '20', '55', '0', '1', '-', 'sp_npc_wait', 'sp_npc_wait')]
    write(os.path.join(M, 'native_spots_w.tsv'), NL.join(TAB.join(r) for r in rows) + NL)
    pl, n = spawned.work_life(M, 'w', dict(alive_work='1', work_props='1'), flat)
    by = {p['key']: p for p in pl}
    check("work_life: the three work spots whose set is their own name (a set under another name and a non-labour spot are not); "
          "the spot at the table's height, facing +y -> yaw 0", n['spots'] == 3 and np.allclose(by['spot0']['M'][:3, 3], [10, 20, 51])
          and np.allclose(by['spot0']['M'][:2, 0], [1, 0]))
    check("work_life: a village's washing 2.4 m right of +y (east), turned pi/2, at the ground; its plough 3 m back and 1 m right of +x; "
          "a town's washing spot gets no prop", np.allclose(by['spot0/prop']['M'][:3, 3], [12.4, 20, 50]) and by['spot0/prop']['prefab'] == 'bd_cloth_hanging_a'
          and np.allclose(by['spot1/prop']['M'][:2, 3], [27, 19]) and 'spot2/prop' not in by)

# ------------------------------------------------------------------ T2: rooms
row = dict(settlement='t', location='tavern', x=10.0, y=20.0, z=5.0, yaw=math.pi / 2, scale=1.0, scene='s', ring=None)
F = m7.room_frame(row)
check('room_frame: yaw about up then the origin (local +x goes to world +y)', np.allclose(F[:3, :3] @ [1, 0, 0], [0, 1, 0])
      and np.allclose(F[:3, 3], [10, 20, 5]))


def box(x0, y0, z0, x1, y1, z1):
    """A closed box's 12 triangles (n, 3, 3)."""
    v = np.array([[x, y, z] for z in (z0, z1) for y in (y0, y1) for x in (x0, x1)], float)
    f = [(0, 1, 3), (0, 3, 2), (4, 6, 7), (4, 7, 5), (0, 4, 5), (0, 5, 1), (2, 3, 7), (2, 7, 6), (0, 2, 6), (0, 6, 4), (1, 5, 7), (1, 7, 3)]
    return v[np.array(f)]


def roof(x0, y0, x1, y1, z):
    return np.array([[[x0, y0, z], [x1, y0, z], [x1, y1, z]], [[x0, y0, z], [x1, y1, z], [x0, y1, z]]], float)


g0 = lambda x, y: np.zeros(np.shape(x))  # noqa: E731
house = np.concatenate([box(0, 0, 0, 10, 8, 6), roof(-0.5, -0.5, 10.5, 8.5, 7)])
j = m7.judge_room(box(1, 1, 0.5, 9, 7, 5), house, g0)
check('judge_room: a room inside its house has nothing open to the sky', j['open'] == 0 and j['judged'] == 8)
j = m7.judge_room(box(1, 1, 0.5, 9, 7, 8.5), house, g0)
check('judge_room: a room 1.5 m through the roof has its 4 top corners open (D021)', j['open'] == 4 and abs(j['worst'][1] - 8.5) < 1e-6)
j = m7.judge_room(box(6, 1, 0.5, 12, 7, 5), house, g0)
check('judge_room: a room out through the end wall past the eaves has its 4 outer corners open', j['open'] == 4)
j = m7.judge_room(box(1, 1, -3, 9, 7, -0.5), house[:0], g0)
check('judge_room: a cellar wholly under the ground is not judged (no vertex above it)', j['judged'] == 0 and j['under_ground'] == 8)
check('covered: a point on the roof plane counts as covered (tolerance), one 0.2 m over it does not',
      list(m7.covered(np.array([[5, 4, 7.0], [5, 4, 7.2]]), house)) == [True, False])

with tempfile.TemporaryDirectory() as M:
    write(os.path.join(M, 'interiors_in_buildings_w.tsv'), '# frame' + NL + TAB.join(['t', 'tavern', '1', '2', '3', '0.5', '1.00', 'sc']) + NL
          + TAB.join(['t', 'arena', '1', '2', '3', '0', '1.00', '-', 'ring=1,2,0.7,20']) + NL)
    write(os.path.join(M, 'interiors_in_buildings_extra_w.tsv'), TAB.join(['t', 'tavern', '9', '9', '9', '0', '1', 'x']) + NL
          + TAB.join(['t', 'lordshall', '4', '5', '6', '0', '1', 'hall']) + NL)
    rr = m7.room_rows(M, 'w', dict(interiors_extra_rows='1'))
    check("room_rows: the world's row wins over the extra file's; the extra adds what the world lacks; a ring is read",
          [k for k, _r, _s in rr] == ['t|tavern', 't|arena', 't|lordshall'] and rr[0][1]['x'] == 1.0 and rr[1][1]['ring'])
    check('room_rows: interiors_extra_rows=0 reads only the world table', len(m7.room_rows(M, 'w', dict(interiors_extra_rows='0'))) == 2)
    nan = 'nan'
    write(os.path.join(M, 'native_interiors4_w.tsv'), NL.join(TAB.join(r) for r in [
        ('L', 't', 'tavern', 'a', 'a', 'a', 'a', '1', '2', '3', '0', '1'),
        ('L', 't', 'arena', 'b', 'b', 'b', 'b', '1', '2', '3', '0', '1'),
        ('L', 't', 'port', 'c', 'c', 'c', 'c', '5', '6', '7', '0', '1'),
        ('L', 't', 'house_1', 'd', 'd', 'd', 'd', nan, nan, nan, nan, nan),
        ('L', 'c', 'lordshall', 'e', 'e', 'e', 'e', '1', '2', '3', '0', '1')]) + NL)
    write(os.path.join(M, 'native_settlements_w.tsv'), TAB.join(['t', 'T', '100', '200']) + NL + TAB.join(['c', 'C', '300', '400']) + NL)
    S = dict(interiors='1', interiors_in_buildings='1', interiors_closed='1', interiors_extra_rows='1')
    r = m7.t2_pockets(M, 'w', S, ground_at=g0)
    obj = [f['obj'] for f in r.findings]
    check('pockets: t keeps its port and its doorless house as pockets (arena and tavern in buildings); the finding counts the one '
          'with a door; castle c is shut', obj == ['t: 1 sky pockets shown over it'] and 'port 1800 m up' in r.findings[0]['text'] and 'house_1 1200 m up (no door' in r.findings[0]['text']
          and r.cov['exempt'] == 3)
    r = m7.t2_pockets(M, 'w', dict(S, interiors_closed='0', interiors_in_buildings='0'), ground_at=g0)
    check('pockets: no rooms in buildings, nothing shut: every room a pocket (t 4, c 1 with doors 3 + 1)',
          sorted(f['obj'] for f in r.findings) == ['c: 1 sky pockets shown over it', 't: 3 sky pockets shown over it'])

# ------------------------------------------------------------------ S5's habitat row for D061
import geometry  # noqa: E402
H = geometry.load_habitat()
hb = next((h for h in H if h['rx'].search('horse_barrier_a')), None)
check("habitat.tsv: horse_barrier_a's row is town_max 0 for all pieces, tolls exempt", hb is not None and hb['test'] == 'town_max'
      and hb['who'] == 'all' and hb['value'] == 0 and hb['exempt'].search('lp_toll_3') and not hb['exempt'].search('lp_alehouse_4'))
check('habitat.tsv: fence_a (the fix) matches no row', next((h for h in H if h['rx'].search('fence_a')), None) is None)

# the spawned layer stands on the engine's terrain (GetTerrainHeight: the coarse heights), not the fine ground drawn over it
# (referee run 20261128_191715: the game's signposts at coarse - 0.2 m to 2.4 cm, fine - 0.2 m up to 0.84 m off)
import grounds  # noqa: E402
_orig_c, _orig_f = grounds.coarse, grounds.fine
_sent = grounds.Grid(np.zeros((2, 2)), 0, 0, 1.0, 'coarse')
grounds.coarse = lambda M, s: _sent
grounds.fine = lambda *a, **k: (_ for _ in ()).throw(AssertionError('the fine ground asked'))
try:
    check('spawned: engine_terrain is the coarse ground (Scene.GetTerrainHeight), never the fine', spawned.engine_terrain('M', 'w') is _sent)
finally:
    grounds.coarse, grounds.fine = _orig_c, _orig_f
_bsrc = __import__('inspect').getsource(spawned.build)
check('spawned: build places every port on engine_terrain', 'engine_terrain(' in _bsrc and 'grounds.fine' not in _bsrc)

# WorkCalendar.Share, ported (spawned.work_share): referee run 20261128_191715 ran at Summer, day 1, 12:00
ws = spawned.work_share
check('work calendar: at summer noon on day 1 no harvest, a third digging, laundry, rest at its midday hour',
      (ws('Harvest', 'Summer', 0, 12.0), ws('Digging', 'Summer', 0, 12.0), ws('Laundry', 'Summer', 0, 12.0), ws('Rest', 'Summer', 0, 12.0))
      == (0.0, 0.33, 1.0, 0.7))
check('work calendar: harvest from summer day 11 to autumn day 10; laundry to 14:00; winter laundry only its first 14 days',
      (ws('Harvest', 'Summer', 10, 6.0), ws('Harvest', 'Autumn', 9, 18.9), ws('Harvest', 'Autumn', 10, 12.0), ws('Laundry', 'Spring', 0, 14.0),
       ws('Laundry', 'Winter', 13, 9.0), ws('Laundry', 'Winter', 14, 9.0), ws('Rest', 'Spring', 0, 13.5)) == (1.0, 1.0, 0.0, 0.0, 0.3, 0.0, 0.0))
check('work_at: summer noon idles the pitchforking spot and the plough, may draw the washing line and its spot',
      (spawned.work_at('sp_npc_villager_pitchforking', 'spot1', ('Summer', 0, 12.0)), spawned.work_at('bd_plough_a', 'spot2/prop', ('Summer', 0, 12.0)),
       spawned.work_at('bd_plough_a', 'spot2/prop', ('Spring', 0, 12.0)), spawned.work_at('bd_cloth_hanging_a', 'spot3/prop', ('Summer', 0, 12.0)),
       spawned.work_at('sp_npc_villager_cloth_washing', 'spot3', ('Summer', 0, 12.0))) == ('idle', 'idle', 'drawn?', 'drawn?', 'drawn?'))
# the port must follow the C#: Share's body as ported (a change in WorkCalendar.cs fails here until work_share is ported again)
import hashlib  # noqa: E402
import re as _re  # noqa: E402
_wc = open(os.path.join(spawned.REPO, 'CalradiaWorldEngine', 'src', 'Gameplay', 'Alive', 'WorkCalendar.cs'), encoding='utf-8-sig').read()
_i = _wc.index('public static float Share(Labour l, CampaignTime.Seasons s, int day, float h)')
_body = _re.sub(r'\s+', '', _re.sub(r'//[^\n]*', '', _wc[_i:_wc.index('private static bool In(', _i)]))
check('work calendar: WorkCalendar.Share is the body work_share ports (' + hashlib.sha1(_body.encode()).hexdigest()[:12] + ')',
      hashlib.sha1(_body.encode()).hexdigest()[:12] == WORK_SHARE_SHA)

# WorkSites + LandWorkPlan, ported (spawned.work_sites / site_at / LandPlan; R-132 referee footpath, 11-29)
_P, _C, _R = spawned.site_prefabs()
check('work sites: the kinds\' and crops\' spot prefabs read from WorkSites.cs (13 kinds, 5 plan-only crops, the rest spot)',
      len(_P) == 13 and sorted(_C) == ['flax', 'garden', 'meadow', 'olive', 'vine'] and _R == 'sp_sit_on_the_ground'
      and _P['vines'] == ['sp_npc_farmer_bush_cutting', 'sp_npc_farmer_bush_cutting_while_stand', 'sp_villager_filling_cart', 'sp_npc_farmer_digging'])
_flat = lambda x, y: np.full(np.shape(x), 50.0)   # noqa: E731
_site = dict(number=2, kind='vines', at=(100.0, 200.0, 50.2), facing=(-math.sin(math.radians(107)), math.cos(math.radians(107))), village='v', radius=7.0, crop='', furlong='')
_lay = spawned.site_layout(_site, _flat)
_cart = [q for q in _lay if q[0] == 'sp_villager_filling_cart'][0]
# by hand: base = atan2(fy, fx) = 197 deg; i = 2 of 4: 197 + 180 = 17 deg; r = 7 (0.6 + 0.4 ((2*7+3) % 5) / 4) = 5.6; z the ground + 0.35
check('work sites: Layout by hand (vines site 2: the cart 5.6 m out at 17 deg, 0.35 m over the ground, facing the middle; the rest 12 m out)',
      len(_lay) == 5 and abs(_cart[1][0] - (100 + 5.6 * math.cos(math.radians(17)))) < 0.01 and abs(_cart[1][1] - (200 + 5.6 * math.sin(math.radians(17)))) < 0.01
      and abs(_cart[1][2] - 50.35) < 1e-6 and abs(_cart[2][0] * (100 - _cart[1][0]) + _cart[2][1] * (200 - _cart[1][1]) - 5.6) < 0.01
      and abs(math.hypot(_lay[-1][1][0] - 100, _lay[-1][1][1] - 200) - 12.0) < 1e-6 and _lay[-1][0] == 'sp_sit_on_the_ground')
_lg = spawned.site_layout(_site, _flat, on_ground=True)
check('work sites: with worksite_ground every spot stands on the terrain (WorkSiteGround.SpotZ), the same spots and places as without',
      [(q[0], q[1][:2], q[3]) for q in _lg] == [(q[0], q[1][:2], q[3]) for q in _lay] and all(abs(q[1][2] - 50.0) < 1e-6 for q in _lg))
_ramp = lambda x, y: np.asarray(x, float) * 0.2           # noqa: E731  the ground rises 0.2 m a metre to the east
_eye = lambda x, y, z: [[1, 0, 0, x], [0, 1, 0, y], [0, 0, 1, z], [0, 0, 0, 1]]  # noqa: E731
_pl = [dict(key='site1.vines.-.-/2', spawner='WorkLife', M=_eye(10.0, 0.0, 2.0)), dict(key='site2.quarry.-.-/2', spawner='WorkLife', M=_eye(20.0, 0.0, 4.0))]
_in = [dict(key='site1.vines.-.-/2/1', name='bd_basket_a', M=_eye(10.5, 0.0, 2.0)), dict(key='site1.vines.-.-/2/1/+0', name='foods_carrots_b', M=_eye(10.5, 0.0, 2.1)),
       dict(key='site1.vines.-.-/2/3', name='bd_barrel_a', M=_eye(9.2, 0.0, 2.0)), dict(key='site1.vines.-.-/2/0', name='cart_mesh', M=_eye(11.0, 0.0, 2.0)),
       dict(key='site2.quarry.-.-/2/1', name='bd_basket_a', M=_eye(21.5, 0.0, 4.0))]
_mk = [dict(key='site1.vines.-.-/2/0', name='sp_filling_cart'), dict(key='site2.quarry.-.-/2/0', name='sp_filling_cart')]
_S1 = {'worksite_ground': '1', 'worksite_slope': '1'}
_i2, _m2, _sl = spawned.settle_work(_pl, [dict(x) for x in _in], list(_mk), _ramp, _S1)
_z = {i['key']: i['M'][2][3] for i in _i2}
check('worksite_slope: each prop moves by the rise under it (0.5 m east +0.1, its carrots with it; 0.8 m west -0.16); the standing-point child stays',
      abs(_z['site1.vines.-.-/2/1'] - 2.1) < 1e-6 and abs(_z['site1.vines.-.-/2/1/+0'] - 2.2) < 1e-6 and abs(_z['site1.vines.-.-/2/3'] - 1.84) < 1e-6
      and _z['site1.vines.-.-/2/0'] == 2.0)
check('worksite_slope: a prop 1.5 m up the slope (0.3 m over the 0.25 step) refuses the spot, its markers too; the counts',
      not any(k.startswith('site2.') for k in _z) and not any(m['key'].startswith('site2.') for m in _m2) and _sl == {'settled': 3, 'steep': 1})
check('worksite_slope: off, or without worksite_ground, nothing moves',
      spawned.settle_work(_pl, _in, _mk, _ramp, {'worksite_ground': '1', 'worksite_slope': '0'})[0] is _in
      and spawned.settle_work(_pl, _in, _mk, _ramp, {'worksite_ground': '0', 'worksite_slope': '1'})[0] is _in)
# spot_fine_ground (D150): a spoil heap's rocks settled by the fine ground's rise from the heap's origin (LandMarks.SettleRocks)
_hp = [dict(key='site:9#spoil0', spawner='LandMarks', M=_eye(10.0, 0.0, 2.0)), dict(key='site:9#kiln', spawner='LandMarks', M=_eye(30.0, 0.0, 6.0))]
_hi = [dict(key='site:9#spoil0/0', name='nord_small_rock_06', M=_eye(12.0, 0.0, 1.95)), dict(key='site:9#spoil0/1', name='group', M=_eye(8.0, 0.0, 2.0)),
       dict(key='site:9#spoil0/1/+0', name='nord_small_rock_09', M=_eye(8.0, 0.0, 2.05)), dict(key='site:9#kiln/0', name='kiln_mesh', M=_eye(31.0, 0.0, 6.0))]
_h2, _hm = spawned.settle_marks(_hp, [dict(x) for x in _hi], _ramp)
_hz = {i['key']: i['M'][2][3] for i in _h2}
check('spot_fine_ground: spoil rocks move by the rise under them (2 m east +0.4, set in as the pile sets them; 2 m west -0.4, what it holds '
      'with it); a kiln\'s pieces stay', abs(_hz['site:9#spoil0/0'] - 2.35) < 1e-6 and abs(_hz['site:9#spoil0/1'] - 1.6) < 1e-6
      and abs(_hz['site:9#spoil0/1/+0'] - 1.65) < 1e-6 and _hz['site:9#kiln/0'] == 6.0 and _hm == 2)
_h3, _hm3 = spawned.settle_marks(_hp, [dict(x) for x in _hi], lambda x, y: np.asarray(x, float) * 3.0)
check('spot_fine_ground: a rock more than LandMarks.SpoilMaxStep (5 m) off its heap\'s level stays',
      _hm3 == 0 and all(a['M'] == b['M'] for a, b in zip(_h3, _hi)))
_ls = open(os.path.join(spawned.REPO, 'CalradiaWorldEngine', 'src', 'Gameplay', 'Alive', 'LandMarks.cs'), encoding='utf-8-sig').read()
check('spot_fine_ground: the port\'s step is the game\'s (LandMarks.SpoilMaxStep 5) and FINE_PORTS are the two that read FineGround.Spot',
      'public const float SpoilMaxStep = 5f;' in _ls and 'FineGround.Spot(Mission.Scene, at)' in _ls
      and spawned.FINE_PORTS == ('work_sites', 'land_marks'))
_q = spawned.site_layout(dict(_site, kind='quarry', facing=(0.0, 1.0)), _flat)
_angs = [math.degrees(math.atan2(q[1][1] - 200, q[1][0] - 100)) for q in _q[:-1]]
check('work sites: a quarry\'s men in an arc of 140 deg before its face (6 spots from 20 to 160 deg), a spot 3 m off the site\'s height left out',
      len(_q) == 7 and abs(_angs[0] - (90 - 69.9)) < 0.1 and abs(_angs[-1] - (90 + 69.9)) < 0.1
      and len(spawned.site_layout(dict(_site, at=(100.0, 200.0, 53.5)), _flat)) == 0)
_plan = spawned.LandPlan(['# id\tkind\tcrop\tx\ty\tradius\tvillage\top\tday_from\tday_to\thour_from\thour_to\tpeople\tcarts\tteams\tarea_ha\twalk_m\tfurlong',
                          'a\tfield\tfallow\t0\t0\t90\tv\tcarting dung\t20\t22\t8\t16\t4\t1\t0\t2.8\t920\tF1',
                          'b\tfield\tfallow\t0\t0\t90\tv\tploughing\t21\t21\t6\t12\t5\t0\t0\t2.8\t920\tF1',
                          'c\tvine\tvine\t0\t0\t90\tv\tpruning\t21\t21\t8\t16\t2\t0\t0\t2.8\t920\tF1',
                          'bad\tfield\tfallow\t0\t0\t90\tv\tx\t5\t4\t8\t16\t2\t0\t0\t2.8\t920\tF2'])
check('land plan: LandWorkPlan.Active (rows summed to the cap, the largest gang\'s op, hour_to exclusive, by kind; a bad row skipped; day of year)',
      _plan.rows == 4 - 1 and _plan.bad == 1 and _plan.active('F1', 21, 9.0, 6, 'field') == (True, 6, 'ploughing')
      and _plan.active('F1', 21, 12.0, 6, 'field') == (True, 4, 'carting dung') and _plan.active('F1', 21, 16.0, 6, 'field')[0] is False
      and _plan.active('F1', 21, 9.0, 6, 'vine') == (True, 2, 'pruning') and _plan.active('F2', 4, 9.0)[0] is False
      and spawned.LandPlan.day_of_year('Summer', 0) == 21 and spawned.LandPlan.day_of_year(3, 40) == 83)
spawned.LAND_PLAN[0] = _plan
check('site_at: a furlong the plan works now may be drawn, one it does not idles; a plain site keeps the site\'s day (7-17), its rest the noon rest',
      (spawned.work_at('sp_npc_farmer_digging', 'site9.field.F1.fallow/0', ('Summer', 0, 9.0)),
       spawned.work_at('sp_npc_farmer_digging', 'site9.field.F1.fallow/0', ('Summer', 0, 17.0)),
       spawned.work_at('sp_villager_filling_cart', 'site2.vines.-.-/2', ('Summer', 0, 12.0)),
       spawned.work_at('sp_villager_filling_cart', 'site2.vines.-.-/2', ('Summer', 0, 18.0)),
       spawned.work_at('sp_sit_on_the_ground', 'site2.vines.-.-/4', ('Summer', 0, 12.5)),
       spawned.work_at('sp_sit_on_the_ground', 'site2.vines.-.-/4', ('Summer', 0, 15.0))) == ('drawn?', 'idle', 'drawn?', 'idle', 'drawn?', 'idle'))
check('site_at: a spot\'s children (the cart\'s barrel and baskets) take the spot\'s own labour by its index (referee run 3: the footpath cart\'s 8 pieces)',
      (spawned.work_at('bd_barrel_a', 'site2.vines.-.-/2/3', ('Summer', 0, 12.0)), spawned.work_at('foods_carrots_b', 'site2.vines.-.-/2/1/+0', ('Summer', 0, 12.0)),
       spawned.work_at('bd_barrel_a', 'site2.vines.-.-/2/3', ('Summer', 0, 18.0)), spawned.work_at('bd_basket_a', 'site2.vines.-.-/4/0', ('Summer', 0, 12.5)))
      == ('drawn?', 'drawn?', 'idle', 'drawn?'))
spawned.LAND_PLAN[0] = None
with tempfile.TemporaryDirectory() as _d:
    write(os.path.join(_d, 'native_worksites_w.tsv'), '# kind x y z facing_deg village_id radius crop\n'
          'vines\t10\t20\t5\t107\tv1\t7\nwharf\t1\t1\t1\t0\tv1\nfield\t0\t0\t5\t0\tv2\t90\tfallow\tF1\nfield\t0\t0\t5\t0\tv2\t90\tvine\tF9\n'
          'pasture\t0\t0\t5\t0\tv2\t90\tgrass\tP1\nquarry\t30\t30\t5\t0\tv1\n')
    _r1 = [(r['number'], r['kind']) for r in spawned.site_rows(_d, 'w', {'field_work': '1', 'field_work_plan': '0'})]
    _r2 = [(r['number'], r['kind'], r['crop']) for r in spawned.site_rows(_d, 'w', {'field_work': '1', 'field_work_plan': '1'})]
    _r3 = [r['kind'] for r in spawned.site_rows(_d, 'w', {'field_work': '0'})]
check('work sites: WorkSites.Of\'s numbering (an unknown kind and pasture skipped, a plan-only furlong only with field_work_plan, fields only with field_work)',
      _r1 == [(0, 'vines'), (1, 'field'), (2, 'quarry')] and _r2 == [(0, 'vines', ''), (1, 'field', 'fallow'), (2, 'field', 'vine'), (3, 'quarry', '')]
      and _r3 == ['vines', 'quarry'])
_ws = {}
for _nm, (_fn, _a, _b) in {'layout': ('WorkSites.cs', 'public static List<Spot> Layout(Mission m, WorkSite site, string village)', 'private static List<VineRowSpots.Piece> _vinePieces'),
                           'active': ('LandWorkPlan.cs', 'public bool Active(string furlong', 'public bool Has(string furlong)'),
                           'of': ('WorkSites.cs', 'public static List<WorkSite> Of(Mission m)', 'public static List<Spot> Layout(')}.items():
    _src = open(os.path.join(spawned.REPO, 'CalradiaWorldEngine', 'src', 'Gameplay', 'Alive', _fn), encoding='utf-8-sig').read()
    _j = _src.index(_a)
    _ws[_nm] = hashlib.sha1(_re.sub(r'\s+', '', _re.sub(r'//[^\n]*', '', _src[_j:_src.index(_b, _j)])).encode()).hexdigest()[:12]
check(f'work sites: WorkSites.Layout, WorkSites.Of and LandWorkPlan.Active are the bodies the port follows ({_ws})',
      _ws == {'layout': '4f61c720dba6', 'active': '01639c3e28ff', 'of': '22ca3c86132d'})
check('spawned: work_sites is a port of the layer', spawned.PORTS.get('work_sites') is spawned.work_sites)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
