"""Offline tests for water_field --dry-grow (S5 16-11, V1's walls of water at the hideouts): DRY grows into campaign land beside a
dry hollow, never into campaign water, never onto high ground, never into local water (L); off leaves the field as before.
    python -I tools/world/water_field_drygrow_test.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import water_field as wf  # noqa: E402

SEA, SP, SIZE = 27.2, 8.0, 1024.0
ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


n = int(SIZE / SP) + 1
yy, xx = np.mgrid[0:n, 0:n]
X, Y = xx * SP, yy * SP
d = np.hypot(X - 512, Y - 512)
H = np.where(d < 60, SEA - 3.0, np.where(d < 200, SEA + 2.0, SEA + 40.0)).astype(np.float32)   # a hollow, a low ring, high ground
H[:, :40] = SEA - 8.0                                                                         # campaign sea on the west
wet = lambda x, y: np.asarray(x) < 330.0                                                       # (campaign water: x < 330 m)
dry_cells = lambda x, y: (wf.bilinear_grid(H, SP, x, y) < SEA + 0.3) & ~wet(x, y)
land_cells = lambda x, y: ~wet(x, y)
plane = [(512.0 + 120.0, 512.0, 24.0, 24.0, SEA + 5.0)]                                        # a fill plane in the ring (L)


def build(grow):
    wf.DRY_GROW[0] = grow
    f = wf.build(H, SP, SEA, plane, dry_cells, SIZE, log=lambda *_: None, land_cells=land_cells)
    wf.DRY_GROW[0] = 0.0
    return f['cls']


off = build(0.0)
on = build(48.0)
cx = (np.arange(off.shape[0]) + 0.5) * wf.LATTICE
CX, CY = np.meshgrid(cx, cx)
dc = np.hypot(CX - 512, CY - 512)
check('off: DRY only over the coarse hollow', bool((off[dc < 50] == wf.DRY).all()) and not (off[(dc > 70) & (dc < 200)] == wf.DRY).any(),
      f'{int((off == wf.DRY).sum())} DRY cells')
grown = (on == wf.DRY) & (off != wf.DRY)
ring_ = (dc > 64) & (dc < 100) & (on != wf.L) & (np.abs(CX - 632) > 24)
check('on: DRY grows about 48 m past the hollow, round', bool((on[ring_] == wf.DRY).all()) and not (on[dc > 125] == wf.DRY).any(),
      f'{int(grown.sum())} cells grown')
check('never into campaign water', not (grown & (CX < 330)).any())
gi, gj = np.nonzero(grown)
check('every grown cell\'s coarse ground is under the sea + DRY_GROW_ABOVE',
      bool((wf.bilinear_grid(H, SP, cx[gj], cx[gi]) < SEA + wf.DRY_GROW_ABOVE).all()), f'{len(gi)} cells')
H[(d >= 60) & (d < 200) & (Y > 512)] = SEA + 40.0          # high ground right beside the hollow's north half
on2 = build(48.0)
north = (dc > 70) & (dc < 100) & (CY > 530)
check('never onto high ground beside the hollow', not (on2[north] == wf.DRY).any() and bool((on2[(dc > 70) & (dc < 100) & (CY < 490) & (CX > 340)] == wf.DRY).any()),
      f'{int((on2[north] == wf.DRY).sum())} DRY cells on the high north side')
check('never over local water (L)', bool((on[off == wf.L] == wf.L).all()), f'{int((off == wf.L).sum())} L cells')
check('only SEA cells change', bool((on[off != wf.SEA] == off[off != wf.SEA]).all()))
# --dry-fill: coast_fix's flats (0.4 m over the field's sea, which is the world sea - 0.3) round the hollow join it; a flat cut off by high ground, ground over sea + H, and
# campaign water never do
H[:] = np.where(d < 60, SEA - 3.0, np.where(d < 300, SEA + 0.4, SEA + 40.0)).astype(np.float32)
H[:, :40] = SEA - 8.0
H[(np.abs(X - 900) < 60) & (np.abs(Y - 900) < 60)] = SEA + 0.4           # a detached flat in the high ground (north-east)
H[(d >= 240) & (d < 300) & (Y < 512)] = SEA + 3.0                         # the ring's south rim stands 3 m over the sea
wf.DRY_FILL[0] = 1.5
f3 = wf.build(H, SP, SEA, plane, dry_cells, SIZE, log=lambda *_: None, land_cells=land_cells)['cls']
wf.DRY_FILL[0] = 0.0
ring_n = (dc > 80) & (dc < 230) & (CY > 530) & (CX >= 340) & (f3 != wf.L) & (np.abs(CX - 632) > 24)
check('fill: the flats round the hollow are DRY', bool((f3[ring_n] == wf.DRY).all()), f'{int((f3 == wf.DRY).sum())} DRY cells')
check('fill: the detached flat stays SEA', not (f3[(np.abs(CX - 900) < 50) & (np.abs(CY - 900) < 50)] == wf.DRY).any())
check('fill: ground over the sea + H stays SEA', not (f3[(dc > 250) & (dc < 290) & (CY < 490) & (CX >= 340)] == wf.DRY).any())
check('fill: never into campaign water', not ((f3 == wf.DRY) & (CX < 330)).any())
check('fill: never over local water (L)', bool((f3[off == wf.L] == wf.L).all()))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
