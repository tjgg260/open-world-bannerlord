"""Offline tests for water_field.shore_gate (the shoreline jaggedness gate, S5 16-11): a natural shore (ground rising out of the
water) is shoreline with no stepped clip; a DRY patch beside the sea over ground under the sea is all stepped clips (the hideout
walls); an L plane ending over lower ground is a clip; fail mode fails above its threshold.   python -I tools/world/water_field_shore_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import water_field as wf  # noqa: E402

SEA, SP = 27.2, 8.0
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def field(cls, lev_cell=None):
    n = cls.shape[0]
    return dict(cls=cls, n=n, lev_cell=lev_cell if lev_cell is not None else np.full((n, n), np.nan, np.float32))


n = 64
# heights on an (n + 1)-vertex grid at 8 m, so cell centres sit mid-way: x < 32 cells sea floor, ground rises past the shore
xs = np.arange(n + 1) * SP
X, Y = np.meshgrid(xs, xs)
H = np.where(X < 256, SEA - 5.0, SEA + 5.0).astype(np.float32)
cls = np.full((n, n), wf.SEA, np.uint8)
ok1, lines, st = wf.shore_gate(field(cls), H, SP, SEA, log=lambda *_: None)
check('a natural shore: shoreline, no stepped clip', st['shore_m'] > 0 and st['stepped_m'] == 0, lines[0][:140])

# a DRY patch on the sea floor beside the sea (ground under the sea, the sea not drawn there): every edge round it is a clip
cls2 = cls.copy()
cls2[20:30, 5:15] = wf.DRY
ok2, lines2, st2 = wf.shore_gate(field(cls2), H, SP, SEA, log=lambda *_: None)
ring = 2 * (10 + 10)
check('DRY beside the sea over low ground: its whole edge is stepped clips', st2['stepped_m'] == ring * SP, f"{st2['stepped_m']:.0f} m of {ring * SP:.0f} m")

# an L plane (level 40 m) ending over ground at 35 m: a clip; one ending against ground at 45 m: natural
H3 = np.full((n + 1, n + 1), SEA + 8.0, np.float32)            # 35.2 m everywhere
H3[:, 40:] = SEA + 18.0                                          # 45.2 m east of x 320 m
cls3 = np.full((n, n), wf.DRY, np.uint8)
cls3[10:20, 30:40] = wf.L
lev = np.full((n, n), np.nan, np.float32); lev[10:20, 30:40] = 40.0
ok3, lines3, st3 = wf.shore_gate(field(cls3, lev), H3, SP, SEA, log=lambda *_: None)
check('an L plane: clipped over lower ground, natural against higher', st3['stepped_m'] == (9 + 9 + 10) * SP and st3['shore_m'] == 38 * SP,   # (cell 39's centre reads 40.2 m between the 35.2 / 45.2 vertices: over the plane, no water: 9 columns show)
      f"{st3['stepped_m']:.0f} m stepped of {st3['shore_m']:.0f} m")

# fail mode
wf.SHORE_GATE[0] = 2.0
ok4, lines4, _ = wf.shore_gate(field(cls2), H, SP, SEA, log=lambda *_: None)
wf.SHORE_GATE[0] = 0.0
check('fail mode: FAIL above the threshold, report mode: info', (not ok4) and lines4[0].startswith('FAIL') and lines2[0].startswith('info'))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
