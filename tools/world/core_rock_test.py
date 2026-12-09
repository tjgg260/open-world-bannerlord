"""Offline test for core_rock (--core-rock, D142). python -I tools/world/core_rock_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import core_rock as cr  # noqa: E402

FAILS = []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f': {detail}' if detail and not ok else ''))
    if not ok:
        FAILS.append(name)


# a scene 100 x 100 m at 1 m: flat west half, a 66-degree face east of x = 60 (V7's shore)
sp = 1.0
X, Y = np.meshgrid(np.arange(100.0), np.arange(100.0))
h = np.where(X < 60, 10.0, 10.0 + (X - 60) * np.tan(np.radians(66)))
s = cr.slope_deg(h, sp, X, Y)
check('the slope reads 66 deg on the face, 0 on the flat', abs(float(s[50, 80]) - 66) < 0.5 and float(s[50, 20]) < 0.1, f'{s[50, 80]} {s[50, 20]}')
w = cr.weight(s, 45.0)
check('the move is full on the face, none on the flat', float(w[50, 80]) == 1.0 and float(w[50, 20]) == 0.0)
check('it ramps in over 35-45 deg', 0 < float(cr.weight(np.array(40.0), 45.0)) < 1 and float(cr.weight(np.array(35.0), 45.0)) == 0)
names = ['base_soil', 'rock', 'road', 'grass_flat', 'meadow_grass', 'trees_conifer']
cov = np.zeros((6, 100, 100), np.uint8)
cov[3] = 200; cov[0] = 55                   # grass and soil everywhere
cov[2, :, 90:] = 255; cov[3, :, 90:] = 0; cov[0, :, 90:] = 0   # a road on the face's far strip
cov[5] = 120                                # a tree mask over everything
out, moved = cr.roles(cov, names, w)
check('grass and soil on the face turn rock', int(out[1, 50, 80]) == 255 and int(out[3, 50, 80]) == 0 and int(out[0, 50, 80]) == 0, str(out[:, 50, 80]))
check('the flat keeps its grass', int(out[3, 50, 20]) == 200 and int(out[1, 50, 20]) == 0)
check('a road on the face stays road', int(out[2, 50, 95]) == 255 and int(out[1, 50, 95]) == 0)
check('the flora masks are untouched', bool((out[5] == 120).all()))
check('the textured roles still sum to 255', bool((out[:5].astype(int).sum(0) == 255).all()))
check('moved marks the face only', bool(moved[50, 80]) and not bool(moved[50, 20]) and not bool(moved[50, 95]))
# palette ids
ids_ = [7, 9, 11]
info = {7: dict(role='grass_flat'), 9: dict(role='rock'), 11: dict(role='road')}
c = np.zeros((3, 100, 100), np.float32); c[0] = 0.9; c[1] = 0.1
_, o, rid = cr.ids(ids_, c, info, w)
check('ids: the grass id goes to the scene\'s own rock id on the face', rid == 9 and abs(float(o[1, 50, 80]) - 1.0) < 1e-6 and float(o[0, 50, 80]) == 0)
check('ids: the flat is unchanged', abs(float(o[0, 50, 20]) - 0.9) < 1e-6)
i2, o2, rid2 = cr.ids([7, 11], c[[0, 2]], info, w)
check('ids: a scene with no rock texture keeps its ids', rid2 is None and np.array_equal(o2, c[[0, 2]]) and list(i2) == [7, 11])
# --core-rock-fallback: a scene with no rock texture takes the palette's flat rock id (town_V7)
c3 = np.zeros((2, 100, 100), np.float32); c3[0] = 1.0
info3 = {7: dict(role='grass_flat'), 11: dict(role='road')}
i3, o3, rid3 = cr.ids([7, 11], c3, info3, w, fallback=(42, dict(role='rock', tex='rock_flat')))
check('fallback: the flat rock id joins the list and takes the face', rid3 == 42 and list(i3) == [7, 11, 42] and o3.shape[0] == 3
      and abs(float(o3[2, 50, 80]) - 1.0) < 1e-6 and float(o3[0, 50, 80]) == 0, f'{rid3} {i3} {o3[:, 50, 80]}')
check('fallback: the flat keeps its grass and gets no rock', abs(float(o3[0, 50, 20]) - 1.0) < 1e-6 and float(o3[2, 50, 20]) == 0)
check('fallback: the ids still sum to 1', bool(np.allclose(o3.sum(0), 1.0)))
check('fallback: its info is recorded', info3.get(42, {}).get('role') == 'rock')
i4, o4, rid4 = cr.ids([7, 9, 11], c, dict(info), w, fallback=(42, dict(role='rock')))
check('fallback: unused when the scene has its own rock', rid4 == 9 and list(i4) == [7, 9, 11])
check('no rock role: nothing moves', not cr.roles(cov[[0, 2, 3]], ['base_soil', 'road', 'grass_flat'], w)[1].any())
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
