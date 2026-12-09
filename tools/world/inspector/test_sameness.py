"""Unit tests for the sameness score (sameness.py, R-138). python -I test_sameness.py -> ALL PASS / exit 1."""
import collections
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sameness as S  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def frame(x, y, s=1.0, yaw=0.0, lean=0.0):
    c, n = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    cl, sl = math.cos(math.radians(lean)), math.sin(math.radians(lean))
    Rz = np.array([[c, -n, 0], [n, c, 0], [0, 0, 1.0]])
    Rx = np.array([[1, 0, 0], [0, cl, -sl], [0, sl, cl]])
    A = Rz @ Rx * s
    return np.concatenate([A, [[x], [y], [0.0]]], 1)


rng = np.random.default_rng(7)

# ---- pairs ----
P = np.array([[0, 0], [30, 0], [0, 40], [500, 0]], float)
p, near = S.pairs_direct(P, (50.0, 200.0, 1000.0))
check('pairs: 3 within 50 m (the 3-4-5 corner), 3 within 200 m, all 6 within 1 km', list(p) == [3, 3, 6])
check('pairs: the far point has no one within 50 m', list(near) == [2, 2, 2, 0])

# ---- repeats, direct ----
n = 400
P = rng.uniform(0, 300, (n, 2))
one = S.repeats(P, np.zeros(n, np.int64), np.zeros(n, np.int64), np.zeros(n, np.int64))
check('one mesh, one size, one pose: every pair is a copy, score 0', one['alike'] == [1.0, 1.0, 1.0] and S.score(one['alike']) == 0.0 and one['twin50'] == 1.0)
five = S.repeats(P, rng.integers(0, 5, n), np.zeros(n, np.int64), np.zeros(n, np.int64))
check('five meshes used alike: about one pair in five is a copy', all(abs(a - 0.2) < 0.03 for a in five['alike']))
allv = S.repeats(P, np.arange(n), np.zeros(n, np.int64), np.zeros(n, np.int64))
check('every piece its own mesh: no copies, score 100', allv['alike'] == [0.0, 0.0, 0.0] and S.score(allv['alike']) == 100.0 and allv['twin50'] == 0.0)
sized = S.repeats(P, np.zeros(n, np.int64), rng.integers(0, 4, n), np.zeros(n, np.int64))
check('one mesh in four sizes scores as four looks', abs(sized['alike'][1] - 0.25) < 0.04 and sized['looks'] == 4)
posed = S.repeats(P, np.zeros(n, np.int64), np.zeros(n, np.int64), rng.integers(0, 18, n))
check('turning the copies leaves the copy share at 1 and lowers the same-pose share', posed['alike'][0] == 1.0 and posed['pose'][0] < 0.1)
far = np.array([[0, 0], [600, 0], [0, 600], [600, 600]] * 10, float) + rng.uniform(0, 5, (40, 2))
sp = S.repeats(far, np.repeat(np.arange(10), 4), np.zeros(40, np.int64), np.zeros(40, np.int64))
check('copies 600 m apart: none within 50 m or 200 m, some within 1 km', sp['alike'][0] == 0.0 and sp['alike'][1] == 0.0 and sp['alike'][2] > 0 and sp['twin50'] == 0.0)
few = S.repeats(np.array([[0, 0], [1, 0]], float), np.zeros(2, np.int64), np.zeros(2, np.int64), np.zeros(2, np.int64))
check('two pieces: too few pairs to judge', few['alike'] == [None, None, None] and S.score(few['alike']) is None)
w = S.repeats(P, np.where(np.arange(n) < 300, 0, np.arange(n)), np.zeros(n, np.int64), np.zeros(n, np.int64))
check('the most copied mesh is named first', w['worst'][0][0] == 0 and w['worst'][0][1] == 300)

# ---- the grid agrees with the direct count ----
n = 9000
P = rng.uniform(0, 3000, (n, 2))
sh = rng.integers(0, 6, n)
big = S.repeats(P, sh, np.zeros(n, np.int64), np.zeros(n, np.int64))
old = S.DIRECT_MAX
S.DIRECT_MAX = 10 ** 9
ref = S.repeats(P, sh, np.zeros(n, np.int64), np.zeros(n, np.int64))
S.DIRECT_MAX = old
check('a big kind is counted on the grid', big['method'] == 'grid' and ref['method'] == 'direct')
check('grid and direct agree on the copy share within 0.01', all(abs(a - b) < 0.01 for a, b in zip(big['alike'], ref['alike'])))
check('grid and direct agree on the pair count within 8 %', all(abs(a - b) / b < 0.08 for a, b in zip(big['pairs'], ref['pairs'])))
old = S.LOOK_DIRECT
S.LOOK_DIRECT = 100
fft = S.repeats(P, sh, np.zeros(n, np.int64), np.zeros(n, np.int64))
S.LOOK_DIRECT = old
check('on the grid, the FFT and the point-by-point count are the same number', fft['alike'] == big['alike'] and fft['pairs'] == big['pairs'])

# ---- looks ----
M = np.array([frame(0, 0), frame(1, 1, 1.04), frame(2, 2, 1.3), frame(3, 3, 1.0, 90), frame(4, 4, 1.0, 5), frame(5, 5, 1.0, 0, 9)])
size, pose = S.looks(M)
check('sizes 4 % apart are one look, 30 % apart are not', size[0] == size[1] and size[0] != size[2])
tall = frame(6, 6)
tall[:, 2] *= 1.25
size2, _ = S.looks(np.array([frame(0, 0), tall]))
check('a piece stretched 25 % upward only is another look', size2[0] != size2[1])
check('a quarter turn is another pose, 5 degrees is not', pose[0] != pose[3] and pose[0] == pose[4])
check('a lean of 9 degrees is another pose, and not another size', pose[0] != pose[5] and size[0] == size[5])

# ---- kinds ----
K = S.Kinds()
check('kinds: a far stand-in and the siege layer are left out', K.of('farshell', 'farshell', 'x')[0] == '-' and K.of('siege', 'siege', 'x')[0] == '-')
check("kinds: a crop's other seasons are left out, its summer is scored", K.of('tile_c', 'tile_3_4', 'cwe_crop_ripe')[0] == '-' and K.of('tile_c', 'tile_3_4', 'cwe_crop_summer')[0] == 'vine and crop')
check('kinds: a settlement piece by its owner kind, whatever its name', K.of('town_V', 'town_V1', 'fence_a')[0] == 'settlement piece')
check('kinds: fence, rock, hut, broken tree, tree, bush', [K.of('tile_c', 't', n)[0] for n in ('fence_old_a5', 'terrain_rock_small_a', 'hut_b', 'forest_ruinous_tree_beech__broken_a', 'flora_tree_forest_beech_young_c', 'shrub_d')]
      == ['fence and wall', 'rock', 'building', 'fallen wood', 'tree', 'bush'])
check('kinds: a storage barn and a shed are buildings (R-138: farm variety: european_village_storage_a read as an other prop)',
      [K.of('lg_farm', 'cwe_lg_farms', n)[0] for n in ('european_village_storage_a', 'empire_house_storage_a', 'pict_houses_storage', 'empire_house_shed_a')]
      == ['building'] * 4)
check('kinds: cell flora with no other row is a ground plant; an unknown prop is an other prop', K.of('flora', 'flora:r_1_2', 'flora_green_k')[0] == 'ground plant' and K.of('tile_c', 't', 'zzz')[0] == 'other prop')

# ---- places ----
a = collections.Counter(house=1, hut=2)
check('likeness: the same set is 1, a disjoint set is 0, half shared is between', S.jaccard(a, a) == 1.0 and S.jaccard(a, collections.Counter(cart=1)) == 0.0
      and 0 < S.jaccard(a, collections.Counter(house=1, cart=1)) < 1)
check('signature: 5 and 7 huts are one kit, 1 and 2 are not', S.signature(collections.Counter(hut=5)) == S.signature(collections.Counter(hut=7))
      and S.signature(collections.Counter(hut=1)) != S.signature(collections.Counter(hut=2)))
pl = [dict(id=f'f{i}', kind='farmstead', x=200.0 * i, y=0.0, culture='') for i in range(5)]
same = S.u3(pl, [collections.Counter(house=1, hut=2) for _ in pl])['farmstead']
check('five farms of one set: likeness 1, all with an identical neighbour, one signature', same['like'] == 1.0 and same['identical'] == 1.0 and same['different'] == 1)
diff = S.u3(pl, [collections.Counter({f'p{i}': 1}) for i in range(5)])['farmstead']
check('five farms with nothing shared: likeness 0, none identical, five signatures', diff['like'] == 0.0 and diff['identical'] == 0.0 and diff['different'] == 5)
lone = S.u3([dict(id='a', kind='inn', x=0.0, y=0.0, culture=''), dict(id='b', kind='inn', x=9000.0, y=0.0, culture='')], [a, a])['inn']
check('places over 1.5 km apart are not neighbours: not judged', lone['judged'] == 0 and lone['like'] is None)
check('a place with no pieces is not counted', 'farmstead' not in S.u3(pl, [collections.Counter() for _ in pl]))

Q = np.array([[10.0, 0.0], [100.0, 0.0]])
own = S.nearest(np.array([[12.0, 1.0], [80.0, 0.0], [55.0, 39.0], [300.0, 0.0]]), Q, 40.0)
check('a piece goes to the nearest place within 40 m, or to none', list(own) == [0, 1, -1, -1])

# ---- the ride ----
route = [(0.0, 0.0), (1000.0, 0.0), (1000.0, 1000.0)]
d, at, L = S.along(route, np.array([[500.0, 100.0], [1100.0, 500.0], [-50.0, 0.0]]))
check('along the route: distance off it and metres along it', L == 2000.0 and list(np.round(d)) == [100, 100, 50] and list(np.round(at)) == [500, 1500, 0])
pl = [dict(id='a', kind='farmstead', x=200.0, y=50.0, culture=''), dict(id='b', kind='farmstead', x=600.0, y=-80.0, culture=''),
      dict(id='c', kind='farmstead', x=600.0, y=400.0, culture=''), dict(id='d', kind='cottage', x=1050.0, y=900.0, culture='')]
sets = [collections.Counter(house=1), collections.Counter(house=1), collections.Counter(house=1), collections.Counter(hut=1)]
u = S.u2(route, pl, sets, [])
check('the ride: three kits within 150 m in 2 km, two different, the farm 400 m off is not passed', u['kits'] == 3 and u['different'] == 2 and abs(u['per_km'] - 1.5) < 1e-9)
check('the ride: the longest stretch with no kit', abs(u['gap'] - 1300.0) < 1.0)
check('the ride: no route, no measure', S.u2(None, pl, sets, []) is None)

# ---- marks and the baseline ----
R = dict(u1=dict(building=one), u2=u, u3=S.u3(pl[:3], sets[:3]), left=collections.Counter(), scenes=(0, 0, []), n=0)
res = S.judge(R, [('building', 'alike_200', 'max', 0.2, 'five looks'), ('ride', 'different_per_km', 'min', 0.5, ''), ('place:*', 'identical', 'max', 0.1, ''),
                  ('tree', 'alike_200', 'max', 0.2, '')])
check('marks: copies over the mark fail U1; the ride passes; identical farms fail U3; a kind not in the world is exempt',
      [len(x.fails) for x in res] == [1, 0, 1] and res[0].cov['exempt'] == 1)
base = {('building', 'score'): '40.0', ('ride', 'score'): '66.7', ('tree', 'score'): ''}
now = {('building', 'score'): '39.6', ('ride', 'score'): '60.0'}
check('against the baseline: a fall over 0.5 is named, a fall within it is not, an unjudged baseline row is not', S.against(now, base) == [('ride', 'score', '66.7', '60.0')])
check('against the baseline: a kind the world does not hold is not a fall', S.against({}, {('building', 'score'): '40.0'}) == [])
now2 = {('place:windmill', 'places'): '2', ('place:windmill', 'score'): '', ('own asset', 'score'): ''}
base2 = {('own asset', 'score'): '83.7', ('place:inn', 'score'): '22.2', ('place:windmill', 'score'): '0.0', ('tree', 'score'): '96.2'}
check('against the baseline: own assets, inns and windmills a plan does not hold are named, not placed or too few, never a fall',
      S.against(now2, base2) == [] and S.unjudged(now2, base2) == [('own asset', 'score', '83.7', 'not placed'), ('place:inn', 'score', '22.2', 'not placed'),
                                                                  ('place:windmill', 'score', '0.0', 'too few to judge'), ('tree', 'score', '96.2', 'not placed')])
K_ = S.Kinds()
check("our palisade, fence and drystone sections are walls (vc13: a motte's ring of 32 read as 32 copies of an own asset)",
      all(K_.of('ours_asset', 'custom_assets', n)[0] == 'fence and wall' for n in ('cwe_fence_palisade', 'cwe_fence_rail', 'cwe_fence_drystone'))
      and K_.of('ours_asset', 'custom_assets', 'cwe_motte')[0] == 'own asset' and K_.of('ours_asset', 'custom_assets', 'cwe_gate_tower')[0] == 'own asset')
rows = S.rows_of(R)
check('the rows carry each kind, the ride and each place kind', {r[0] for r in rows} == {'building', 'ride', 'place:farmstead'})

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
