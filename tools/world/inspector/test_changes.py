"""Tests for M4's computed parts (changes.py, vchecks.py): synthetic buffers and tables, no tracer, no game.

  python -I test_changes.py"""
import os
import sys
import types

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import changes  # noqa: E402
import vchecks  # noqa: E402

FAILS = []


def check(name, ok):
    print(('ok   ' if ok else 'FAIL ') + name)
    if not ok:
        FAILS.append(name)


# ---- water triangles
S = [dict(reach=1, fall=0, l=(0, 0), r=(10, 0), W=5.0, z=None), dict(reach=1, fall=0, l=(0, 10), r=(10, 10), W=4.0, z=None),
     dict(reach=1, fall=1, l=(0, 20), r=(10, 20), W=3.0, z=None), dict(reach=1, fall=0, l=(0, 25), r=(10, 25), W=1.0, z=None),
     dict(reach=2, fall=0, l=(50, 0), r=(60, 0), W=9.0, z=[9, 8.8, 8.6, 8.8, 9])]
T = changes.water_tris(S, [(100.0, 100.0, 7.0, 20.0, 10.0)])
check('water: 8 tris a section pair (two pairs), the fall section face left out, a reach change not joined, 2 a plane', len(T) == 16 + 2)
check('water: the plane at its level', np.allclose(T[-1][[2, 5, 8]], 7.0))
T2 = changes.water_tris(S, [], box=(40, -5, 70, 5))
check('water: a box keeps only what it touches', len(T2) == 0)

e = [dict(pts=np.array([[0.0, 50.0], [100.0, 50.0]]), half=2.5, kind='road'), dict(pts=np.array([[50.0, 0.0], [50.0, 100.0]]), half=1.0, kind='path')]
h, w = 40, 64

# ---- V1-V4
K = np.zeros((h, w), np.int32); Id = -np.ones((h, w), np.int64); Tt = np.full((h, w), 1000.0, np.float32)
K[20:, :] = 1; Tt[20:, :] = 50.0
check('V1: eye under the ground', vchecks.v1(K, Id, Tt, 10.0, 12.0)[0][1] == 'finding')
K2 = K.copy(); K2[:, :] = 3; Tt2 = np.full((h, w), 0.1, np.float32)
check('V1: eye inside a piece', any(r[1] == 'finding' and 'inside' in r[2] for r in vchecks.v1(K2, Id, Tt2, 12.0, 10.0)))
check('V1: ok', vchecks.v1(K, Id, Tt, 12.0, 10.0)[0][1] == 'ok')
check('V1: subject too small', vchecks.v1(K, Id, Tt, 12.0, 10.0, subject=[5])[0][1] == 'finding')
Kb, Ib, Tb = K.copy(), Id.copy(), Tt.copy()
Kb[5:12, 10:30] = 3; Ib[5:12, 10:30] = 9; Tb[5:12, 10:30] = 40.0
check('V2: a building over sky', vchecks.v2(Kb, Ib, Tb, [9])[0][1] == 'finding')
Kc, Ic, Tc = K.copy(), Id.copy(), Tt.copy()
Kc[12:20, 10:30] = 3; Ic[12:20, 10:30] = 9; Tc[12:20, 10:30] = 45.0
check('V2: a building on the ground ok', vchecks.v2(Kc, Ic, Tc, [9])[0][1] == 'ok')
check('V4: a thing touching only sky', vchecks.v4(Kb, Ib)[0][1] == 'finding')
check('V4: a thing on the ground ok', vchecks.v4(Kc, Ic)[0][1] == 'ok')
Kw = K.copy(); Kw[25:, :] = 2
check('V3: a straight water edge across the picture', vchecks.v3(Kw)[0][1] == 'finding')
Kw2 = K.copy()
yy, xx = np.mgrid[0:h, 0:w]
Kw2[(yy > 25) & ((xx - 32) ** 2 / 400 + (yy - 40) ** 2 / 60 < 1)] = 2
check('V3: a curved shore ok', vchecks.v3(Kw2)[0][1] == 'ok')

# ---- tiles, hashes and changed tiles
W = types.SimpleNamespace(shapes=[('house_a', None), ('house_b', None)], shape=np.array([0, 1]), M=np.zeros((2, 3, 4)), rows=[])
W.M[:, :3, :3] = np.eye(3)
W.M[1, :, 3] = (10, 10, 5)
s = changes.spec('place', 'p', 'orbit', (0, 0, 0, 70, 45, 35), (-50, -50, 50, 50))
h1 = changes.tile_hash(s, W, [0, 1], None, [], [], np.zeros((0, 9)))
h2 = changes.tile_hash(s, W, [1, 0], None, [], [], np.zeros((0, 9)))
check('hash: the order of the instances does not matter', h1 == h2)
W.M[1, 2, 3] += 0.004
check('hash: a 4 mm change does not change it (1 cm rounding)', changes.tile_hash(s, W, [0, 1], None, [], [], np.zeros((0, 9))) == h1)
W.M[1, 2, 3] += 0.5
h3 = changes.tile_hash(s, W, [0, 1], None, [], [], np.zeros((0, 9)))
check('hash: a 0.5 m lift changes it', h3 != h1)
check('hash: a road in the box changes it', changes.tile_hash(s, W, [0, 1], None, e[:1], [], np.zeros((0, 9))) != h3)
a1 = dict(s, id='P1', hash=h1, hide=[]); a2 = dict(s, id='P9', hash=h3, hide=[]); a3 = dict(changes.spec('place', 'q', 'plan', (0, 0, 1, 1), (0, 0, 1, 1)), id='P2', hash='x')
check('changed: only the tile whose hash differs, matched by camera not id', changes.changed([a1, dict(a3)], [a2, dict(a3, id='P7')]) == ['P9'])
import tempfile
with tempfile.TemporaryDirectory() as d:
    p = os.path.join(d, 'tiles.tsv')
    changes.write_tiles(p, [a1, a3])
    back = changes.read_tiles(p)
    check('tiles.tsv round trip', back[0]['params'] == a1['params'] and back[1]['id'] == 'P2' and back[0]['hash'] == h1)

print(f'{len(FAILS)} failed' if FAILS else 'all passed')
sys.exit(1 if FAILS else 0)
