"""Offline tests for the water field's frame (S5 2026-11-22): a window build's field answers the game's scene-metre lookups, the gate
fails the encoding every rm89 window shipped with, offline readers find both kinds of file in map metres, and a full map's bytes have
not changed.   python -I tools/world/water_field_frame_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import water_field as wf  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


SEA, SP, CX0, CY0 = 26.9, 8.0, 11396.0, 16280.0
size = 8 * wf.TILE * wf.LATTICE
nv = int(size / SP) + 1
H = np.full((nv, nv), 40.0, np.float32)
x0, y0, half, z = 1303.0, 705.0, 60.0, 33.0          # a pond well inside the window, its bed under its level
i, j = np.mgrid[0:nv, 0:nv]
H[(abs(j * SP - x0) < half) & (abs(i * SP - y0) < half)] = 30.0
planes = [(x0, y0, 2 * half, 2 * half, z)]
field = wf.build(H, SP, SEA, planes, lambda X, Y: np.zeros(np.shape(X), bool), size, log=lambda *_: None)
old, new, full = wf.encode(field, CX0, CY0), wf.encode_scene(field, CX0, CY0), wf.encode_scene(field, 0.0, 0.0)
ro, rn = wf.Reader(old), wf.Reader(new)

c, v = rn.at(x0, y0)
check('the game asks a spot inside the window in scene metres and gets its water', c == wf.L and abs(v - z) < 0.02, f'{c} {v}')
check('the shipped encoding answers that spot with a miss (the bug)', ro.at(x0, y0) == (wf.SEA, None))
for name, rd in (('old', ro), ('new', rn)):
    check(f'at_map, {name} file', rd.at_map(x0 + CX0, y0 + CY0) == rn.at(x0, y0))
    check(f'at_scene, {name} file', rd.at_scene(x0, y0) == rn.at(x0, y0))
    check(f'map corner, {name} file', (rd.map_x, rd.map_y) == (CX0, CY0))
check('a full map is byte for byte what it was', full == wf.encode(field) and full == wf.encode(field, 0.0, 0.0))
check('a window differs from the shipped one only in its header', old[64:] == new[64:] and len(old) == len(new))

vo, vn = (wf.gates(field, d, H, SP, planes, n_vec=400, log=lambda *_: None) for d in (old, new))
check('the other gates pass both (why nothing caught it)', vo[0] and vn[0])
g_old, g_new = wf.frame_gate(old, planes, None, vo[2]), wf.frame_gate(new, planes, None, vn[2])
check('the gate passes the new encoding', g_new[0], g_new[1])
check('the gate fails the shipped one', not g_old[0], g_old[1])
mixed = wf.frame_gate(new, planes, None, vo[2])
check('the gate fails vectors left in map metres', not mixed[0], mixed[1])
half_way = wf.frame_gate(wf.encode(field, 0.0, 0.0, CX0, CY0), [(p[0] + CX0, p[1] + CY0) + p[2:] for p in planes], None)
check('the gate fails drawn water in map metres', not half_way[0], half_way[1])
check('vectors: the same points, in scene metres', len(vo[2]) == len(vn[2]) and all(abs(a[0] - CX0 - b[0]) < 1e-6 and abs(a[1] - CY0 - b[1]) < 1e-6 for a, b in zip(vo[2], vn[2])))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
