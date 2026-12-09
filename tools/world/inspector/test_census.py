"""Unit tests for the census and its rules (C4, C4s, C5). python -I test_census.py -> ALL PASS / exit 1."""
import collections
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import census  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class W:
    def __init__(self, rows, markers, M, shape, shapes):
        self.rows, self.markers, self.M, self.shape, self.shapes = rows, markers, np.asarray(M, float), np.asarray(shape), shapes


def frame(x, y, z=0.0, s=1.0):
    return [[s, 0, 0, x], [0, s, 0, y], [0, 0, s, z]]


rows = [('0', 'town_X', 'k/0/0', 'town_X', 'mesh', 'house_a'), ('1', 'town_X', 'k/0/1', 'town_X', 'mesh', 'tower_a'),
        ('2', 'farshell:town_X', 's/0', 'town_X', 'farshell', 'tower_a'), ('3', 'flora:r_0_0', 'c/t/0', '', 'flora_tree', 'tree_oak'),
        ('4', 'scene.xscene', 'scene/1', '', 'scene:cwe_lg_farms', 'hut_b'), ('5', 'custom_assets', 'custom_assets/0', '', 'ours_asset', 'mill')]
markers = [('light', 'torch', 0, 0, 0, 'town_X', 'k/1/0', 'town_X')] * 25
w = W(rows, markers, [frame(0, 0), frame(10, 0), frame(10, 0), frame(5, 5), frame(9, 9), frame(20, 20)], [0, 1, 1, 0, 0, 0],
      [('box', None), ('tall', None)])
c = census.census(w)
check('census: families and marker kinds', c[('pack', 'house_a')] == 1 and c[('shell', 'tower_a')] == 1 and c[('tree', 'tree_oak')] == 1
      and c[('scene', 'hut_b')] == 1 and c[('own', 'mill')] == 1 and c[('light', 'torch')] == 25)
with tempfile.TemporaryDirectory() as td:
    census.save(c, os.path.join(td, 'census.tsv'))
    check('census round trip', census.load(os.path.join(td, 'census.tsv')) == c)

ref = collections.Counter({('pack', 'house_a'): 40, ('pack', 'wall_a'): 30, ('light', 'torch'): 0, ('pack', 'barn'): 21})
now = collections.Counter({('pack', 'house_a'): 15, ('light', 'torch'): 25, ('pack', 'barn'): 21, ('decal', 'road_part'): 300})
r5 = census.c5(now, ref, 'ref', acks={('decal', 'road_part'): ['S5', 'the road paint']})
check('C5: a new name over 20 found (torch 25), an acknowledged one explained (road_part)',
      [f['obj'] for f in r5.findings] == ['light torch'] and len(r5.explained) == 1 and r5.cov['exempt'] == 1)
r4 = census.c4(now, ref, 'ref')
got = {f['obj']: f['sev'] for f in r4.findings}
check('C4: house_a under half a finding, wall_a gone a fail, barn kept', got == {'pack house_a': 'finding', 'pack wall_a': 'fail'})


class Lib:
    def shape(self, meta, meshes=None, coarse=False):
        h = 20.0 if meta == 'tall' else 3.0
        return np.array([[[0, 0, 0], [1, 0, 0], [0, 0, h]]], np.float32)


r = census.c4_shells(w, Lib(), top=1)
check("C4s: the tallest piece (the tower) stands in the shell: no finding", not r.findings and r.cov['judged'] == 1)
r = census.c4_shells(w, Lib(), top=2)
check('C4s: the second tallest (the house) is not in the shell: a finding', [f['obj'] for f in r.findings] == ['house_a (town_X)'])

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
