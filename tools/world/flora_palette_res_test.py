"""--flora-palette-res (R-155 gap 1, S5 12-02): the per-node grass masks keep their native detail at 513 / 1025 px.
python -I flora_palette_res_test.py"""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import flora_palettes as fp  # noqa: E402

ok = True


def check(name, cond, info=''):
    global ok
    ok &= bool(cond)
    print(('PASS ' if cond else 'FAIL ') + name + (': ' + info if info else ''))


rng = np.random.default_rng(3)
n = 1025
y, x = np.mgrid[:n, :n]
a = (127 + 127 * np.sin(x / 3.0) * np.cos(y / 5.0)).astype(np.uint8)    # detail at 2-5 texels (3-8 m on a 1628 m node)
d129 = fp.downsample(a, seed=7)
check('default as before: 129 px, on/off blocks', d129.shape == (129, 129) and set(np.unique(d129)) <= {0, 255} and fp.RES[0] == 129)
d513 = fp.downsample(a, res=513, seed=7)
check('513: 513 px blocks of 2 texels, the native share kept', d513.shape == (513, 513) and abs((d513 > 0).mean() - (a >= 128).mean()) < 0.03,
      f'{(d513 > 0).mean():.3f} vs {(a >= 128).mean():.3f}')
d1025 = fp.downsample(a, res=1025, seed=7)
check('1025 on a level-10 node: the raw weights as they are', d1025 is a)
check('513 of a level-9 node (513 px): the raw weights as they are', fp.downsample(a[:513, :513], res=513) is not None
      and np.array_equal(fp.downsample(a[:513, :513], res=513), a[:513, :513]))
def agree(m):
    f = (n - 1) // (m.shape[0] - 1)
    up = np.repeat(np.repeat(m, f, 0), f, 1)[:n, :n]
    return float(((up > 0) == (a[:up.shape[0], :up.shape[1]] >= 128)).mean())


check('where the grass stands matches the native layer texel by texel at 513 (not at 129: random blocks)', agree(d513) > 0.85 > agree(d129),
      f'{agree(d129):.2f} at 129, {agree(d513):.2f} at 513')
full = np.full((n, n), 255, np.uint8)
road = np.zeros((n, n), bool)
road[:, 500:503] = True            # a 3-texel (4.8 m) road core down a full meadow
r129 = fp.downsample(full, seed=1)
r513 = fp.downsample(full, res=513, seed=1, hard=road)
r1025 = fp.downsample(full, res=1025, hard=road)
up513 = np.repeat(np.repeat(r513, 2, 0), 2, 1)[:n, :n]
check('a road core under a meadow: at 129 its blocks stay on (the grass on the road); with hard at 513 / 1025 no grass on the core, '
      'the meadow beside it kept', (np.repeat(np.repeat(r129, 8, 0), 8, 1)[:n, :n][:, 500:503] > 0).all()
      and not (up513[:, 500:503] > 0).any() and (r1025[:, 500:503] == 0).all() and (up513[:, :496] > 0).all() and (r1025[:, 504:] == 255).all())
with tempfile.TemporaryDirectory() as td:
    p = os.path.join(td, 'm.bin')
    size = fp.write_masks(p, 2, 1, {(0, 0): {0: d513}, (1, 1): {0: d129}})
    b = open(p, 'rb').read()
    import struct
    s0 = struct.unpack_from('<IQ', b, 20)[0]
    s3 = struct.unpack_from('<IQ', b, 20 + 3 * 12)[0]
    check('the file carries each mask at its own side (the runtime reads the side per entry)', s0 == 513 and s3 == 129 and len(b) == size,
          f'{s0}, {s3}, {len(b)} bytes')
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
