"""Offline tests of the Wayside and ShoreDressing ports (wayside.py): python -I test_wayside.py"""
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import rng  # noqa: E402
import spawned  # noqa: E402
import spawners  # noqa: E402
import wayside as wy  # noqa: E402

FAILS = []
NL, TAB = chr(10), chr(9)


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def write(p, text):
    os.makedirs(os.path.dirname(p), exist_ok=True)
    open(p, 'w', encoding='utf-8', newline='').write(text)


def world(M, gates=('junction', 'junction'), towns=((0.0, 0.0),), land=False):
    """A straight east-west road 0..3000 m on y = 0, a point every 10 m, one segment between nodes 0 and 1."""
    write(os.path.join(M, 'native_road_nodes_w.tsv'), NL.join([f'0{TAB}{gates[0]}{TAB}0{TAB}0', f'1{TAB}{gates[1]}{TAB}3000{TAB}0']) + NL)
    pts = ' '.join(f'{x},0' for x in range(0, 3001, 10))
    write(os.path.join(M, 'native_road_graph_w.tsv'), TAB.join(['0', 'T2', 'vlandia', 'gravel', '-', '0', '1', pts]) + NL)
    write(os.path.join(M, 'native_settlements_w.tsv'), NL.join(TAB.join([f'town_{chr(97 + k)}', 'town', str(x), str(y), str(x), str(y)])
                                                               for k, (x, y) in enumerate(towns)) + NL)
    if land:
        write(os.path.join(M, 'land_places_w.tsv'), '# run_year=300' + NL + '# id' + TAB + 'kind' + NL + TAB.join(['lp_1', 'cottage', '5', '5']) + NL)


def flat(x, y):
    return np.zeros(np.shape(x))


class Dry:
    def level(self, x, y):
        return -10000.0


class WetSouth:
    """Water over y < -5 (level 1 over flat ground at 0)."""
    def level(self, x, y):
        return 1.0 if y < -5 else -10000.0


# ------------------------------------------------------------------ float32 primitives
check('f32: 0.1 rounds to the float 0.100000001490116...', wy.f32(0.1) == float(np.float32(0.1)))
check('length: (3, 4) is 5; a float sum is rounded before the root', wy.length(3.0, 4.0) == 5.0
      and wy.length(wy.f32(0.1), wy.f32(0.2)) == float(np.sqrt(np.float32(0.1) * np.float32(0.1) + np.float32(0.2) * np.float32(0.2))))
check('i32: wraps as C# unchecked int', wy.i32(1500 * 73856093) == -885010196 and wy.i32(-1) == -1)

# ------------------------------------------------------------------ pass 1: farthest first, a near-tie to the first sample
with tempfile.TemporaryDirectory() as M:
    world(M)
    finds, n = wy.plan(M, 'w', dict(alive_wayside_told_cover='0'))
    p1 = [f['road'][0] for f in finds if f['pass_'] == 1]
    check('plan: 61 samples (every 50 m); a town at x = 0 covers to 400 m; the end node (a junction) is not clear, so 2950 first, '
          'then 1650, which ties 1700 at 1,250 m and is the first sample', n['samples'] == 61 and p1 == [2950.0, 1650.0])
    check('plan: no told cover: the town road pass needs two town gates (none here)', n['pass2'] == 0 and n['told_cover'] == 0)
    f0 = next(f for f in finds if f['road'][0] == 1650.0)
    check("plan: a find's id w_<int x>_<int y>; its normal (d.y, -d.x) / |d| for a road heading east is (0, -1), along RightVec (-1, 0)",
          f0['id'] == 'w_1650_0' and f0['normal'] == (0.0, -1.0) and f0['along'] == (-1.0, 0.0) and f0['culture'] == 'vlandia')
    h = wy.i32(wy.i32(1650 * 73856093) ^ 0)
    check("plan: the kind by the C# hash ((int)x * 73856093 ^ (int)y * 19349663) & 0x7fffffff % 6",
          f0['kind'] == wy.KINDS[(h & 0x7FFFFFFF) % 6])

# ------------------------------------------------------------------ pass 2: told cover on the road between two towns
with tempfile.TemporaryDirectory() as M:
    world(M, gates=('gate:town_a', 'gate:town_b'), towns=((0.0, 0.0), (3000.0, 0.0)))
    finds, n = wy.plan(M, 'w', dict(alive_wayside_told_cover='1'))
    p1 = [f['road'][0] for f in finds if f['pass_'] == 1]
    p2 = [f['road'][0] for f in finds if f['pass_'] == 2]
    check('pass 1 between two towns: the middle (1,100 m from both reaches)', p1 == [1500.0])
    check('pass 2 (told cover, a 700 m gap, the gate half of one, nothing on 260 m of a town): 350; a find covers 20 m of road '
          'itself, so the next is 700 m past 370: 1070; 700 m past the cover round 1500 (to 1520): 2220; then the last fitting point '
          'before town_b\'s ground: 2730', p2 == [350.0, 1070.0, 2220.0, 2730.0])
    check('pass 2: a point that is no 50 m sample gets a node of its own with no culture', next(f for f in finds if f['road'][0] == 2220.0)['culture'] is None)

with tempfile.TemporaryDirectory() as M:
    world(M, land=True)
    finds, n = wy.plan(M, 'w', dict(land_finds_from_state='1'))
    check('from state: land_finds_from_state with a land_places table puts nothing by the road, and says so',
          finds == [] and 'from_state' in n)
    finds, n = wy.plan(M, 'w', dict(land_finds_from_state='0'))
    check('from state off: the road finds come back', len(finds) == 2)

with tempfile.TemporaryDirectory() as M:
    world(M, gates=('gate:town_a', 'gate:town_a'))
    finds, n = wy.plan(M, 'w', {})
    check("two gates of one town: the game's ToDictionary throws, so no plan; the port says so", finds == [] and 'plan_throws' in n)

# ------------------------------------------------------------------ Lay and PlaceFind
f = dict(id='w_1650_0', kind='cart', road=(1650.0, 0.0), normal=(0.0, -1.0), along=(-1.0, 0.0), standing=False, pass_=1)
lay = wy.lay(f, (0.0, 1.0))
R = rng.Random(rng.string_hash('w_1650_0'))
check('lay: a cart: the wreck by Random(id.GetHashCode()).Next(4), two sacks at fixed offsets (world axes, unturned), '
      'yaw atan2(toRoad) - pi/2', [x[0] for x in lay] == [('bd_cartbroken_a', 'bd_cartbroken_b', 'bd_cartbroken_c', 'bd_cartbroken_d')[R.next(4)],
                                                          'bd_sack_a', 'bd_sack_b'] and lay[0][3] == 0.0 and lay[1][1:3] == (2.2, 1.2))
lay = wy.lay(dict(f, kind='berries'), (1.0, 0.0))
R = rng.Random(rng.string_hash('w_1650_0'))
a = R.next_double() * math.pi * 2
d = 1.4 + R.next_double() * 1.8
check('lay: berries: four shrub_b, three round the first at Random angles and 1.4-3.2 m',
      len(lay) == 4 and lay[1][1] == wy.f32(math.cos(a) * d) and lay[1][3] == wy.f32(a))

with tempfile.TemporaryDirectory() as M:
    world(M)
    pl, n = wy.wayside(M, 'w', dict(alive_wayside='1', alive_wayside_told_cover='0'), flat, water=Dry(), sets=[])
    first = [p for p in pl if p['owner'] == 'w_1650_0'][0]
    check('wayside: on flat dry ground each find is laid 14 m off the road on its normal side (y = -14)',
          n['placed'] == 2 and n['dropped'] == 0 and abs(first['M'][1][3] + 14.0) < 1e-4 and first['spawner'] == 'Wayside')
    pl, n = wy.wayside(M, 'w', dict(alive_wayside='1', alive_wayside_told_cover='0'), flat, water=WetSouth(), sets=[])
    first = [p for p in pl if p['owner'] == 'w_1650_0'][0]
    check('wayside: water on that side (level over ground - 0.5): the other side (y = +14)', abs(first['M'][1][3] - 14.0) < 1e-4)
    pl, n = wy.wayside(M, 'w', dict(alive_wayside='1', alive_wayside_told_cover='0'), lambda x, y: np.asarray(x) * 1.0, water=Dry(), sets=[])
    check('wayside: a 45 degree slope everywhere (normal z 0.71 < 0.86): every find dropped', n['placed'] == 0 and n['dropped'] == 2 and pl == [])
    pl, n = wy.wayside(M, 'w', dict(alive_wayside='1', alive_wayside_told_cover='0'), flat, water=Dry(), sets=[('village_x', 1650.0, -10.0)])
    check("wayside: a settlement within 250 m of both sides and 30 m along: that find dropped (Law.SettlementHere)", n['placed'] == 1 and n['dropped'] == 1)
    check('wayside: off when alive_wayside is 0', wy.wayside(M, 'w', dict(alive_wayside='0'), flat)[1] == {'off': 1})

# ------------------------------------------------------------------ ShoreDressing


class WetEast:
    """Water east of x = 50 (level 1 over flat ground at 0)."""
    def level(self, x, y):
        return 1.0 if x > 50 else -10000.0


bank, tw = wy.water_edge(flat, WetEast(), (0.0, 0.0))
check('water_edge: 16 ways every 2 m; due east the first water is 52 m, so the bank is the step before (50, 0), the way (1, 0)',
      bank == (50.0, 0.0) and tw == (1.0, 0.0))
check('water_edge: no water within 220 m: no bank', wy.water_edge(flat, Dry(), (0.0, 0.0)) == (None, None))
with tempfile.TemporaryDirectory() as M:
    spawned._CAMPAIGN.clear()
    spawned._CAMPAIGN['village_f'] = dict(culture='nord', pos=(0.0, 0.0), gate=None)
    spawned._CAMPAIGN['village_g'] = dict(culture='nord', pos=(2000.0, 2000.0), gate=None)
    pl, n = wy.shore(M, 'w', dict(alive_fishing_shore='1'), flat, water=WetEast(), villages=['village_f', 'village_g'])
    R = rng.Random(rng.string_hash('village_f'))
    yaw0 = wy.f32(0.0 + wy.f32((R.next_double() - 0.5) * wy.f32(0.6)))
    p0 = pl[0]
    check('shore: six props for the village with a bank (the other, its water 2 km off, has none: logged)',
          n['villages'] == 1 and n['no_water_edge'] == 1 and [p['prefab'] for p in pl] == list(wy.SHORE_KIT))
    check('shore: the first 1.5 m back from the bank and 11.25 m along LeftVec (south), turned to the water +- 0.3 by Random(id hash)',
          abs(p0['M'][0][3] - 48.5) < 1e-5 and abs(p0['M'][1][3] + 11.25) < 1e-5 and abs(math.atan2(p0['M'][1][0], p0['M'][0][0]) - yaw0) < 1e-6)
    spawned._CAMPAIGN.clear()
check('shore: off when alive_fishing_shore is 0', wy.shore('.', 'w', dict(alive_fishing_shore='0'), flat) == ([], {'off': 1}))

import kit  # noqa: E402
if os.path.exists(os.path.join(kit.GAME, 'NavalDLC', 'ModuleData', 'settlements.xml')):
    fv = wy.fishing_villages()
    check("fishing_villages: War Sails' campaign has 23 fishermen's villages (VillageType.fisherman; whalers and walrus hunters are not)",
          len(fv) == 23 and all(v.startswith(('village_', 'castle_village_')) for v in fv))

# ------------------------------------------------------------------ the contract
rows = spawners.load()
w = [r for r in rows if r['file'] in ('Gameplay/Alive/Wayside.cs', 'Gameplay/Alive/ShoreDressing.cs')]
check('spawners.tsv: Wayside.Prop and ShoreDressing.Dress are fixed rows with ports in spawned.PORTS',
      len(w) == 2 and all(r['cls'] == 'fixed' and r['port'] in spawned.PORTS for r in w))

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
