"""Brightness of each pair split by native's own shadowed and lit pixels (B4.4's check, 2026-10-27).

Usage: python -I tools/pairs/luma_split.py <screens dir> [stem filter, e.g. pair_town_V1_] [--world-suffix world]

For every pair_<...>_native.png with a matching _world.png in the screens folder:
- **Masks.** Native's pixels are split by luma: shadowed = native's darkest 40% below the sky line, lit = the brightest
  30% below it. The top third is the sky band, excluded from both.
- **Measures.** The same masks are applied to the world shot (the same camera, so roughly the same geometry). The table
  lists mean luma (0-255) for the whole frame, the sky band, the shadowed and lit masks, and mean R/B, native against
  world.
- **Reading it.** If the world is much brighter on native's shadowed pixels and close on its lit ones, the gap is the
  light that fills shadows (baked GI). If it is brighter everywhere, it is exposure or the sky.
"""
import glob
import os
import sys

import numpy as np
from PIL import Image


def load(path, width=640):
    im = Image.open(path).convert('RGB')
    im = im.resize((width, int(im.height * width / im.width)))
    a = np.asarray(im, dtype=np.float32)
    return a, 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]


def stats(a, y, mask):
    if not mask.any():
        return float('nan'), float('nan')
    rb = a[..., 0][mask].mean() / max(1e-3, a[..., 2][mask].mean())
    return float(y[mask].mean()), float(rb)


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 1
    d = sys.argv[1]
    flt = sys.argv[2] if len(sys.argv) > 2 and not sys.argv[2].startswith('--') else 'pair_'
    ws = 'world'
    if '--world-suffix' in sys.argv:
        ws = sys.argv[sys.argv.index('--world-suffix') + 1]
    rows = []
    for nat in sorted(glob.glob(os.path.join(d, flt + '*_native.png'))):
        wld = nat[:-len('_native.png')] + f'_{ws}.png'
        if not os.path.exists(wld):
            continue
        na, ny = load(nat)
        wa, wy = load(wld)
        h = min(ny.shape[0], wy.shape[0]); na, ny, wa, wy = na[:h], ny[:h], wa[:h], wy[:h]
        below = np.zeros_like(ny, bool); below[h // 3:] = True
        lo, hi = np.percentile(ny[below], 40), np.percentile(ny[below], 70)
        shadow, lit = below & (ny <= lo), below & (ny >= hi)
        sky = ~below
        stem = os.path.basename(nat)[:-len('_native.png')]
        r = [stem]
        for a, y in ((na, ny), (wa, wy)):
            r += [float(y.mean()), stats(a, y, sky)[0], stats(a, y, shadow)[0], stats(a, y, lit)[0], stats(a, y, np.ones_like(y, bool))[1]]
        rows.append(r)
    if not rows:
        print('no pairs found')
        return 1
    print(f'{"pair":44s} {"whole":>11s} {"sky":>11s} {"shadowed":>11s} {"lit":>11s} {"R/B":>11s}   (native / world)')
    for r in rows:
        n, w = r[1:6], r[6:11]
        print(f'{r[0][:44]:44s} ' + ' '.join(f'{a:5.0f}/{b:<5.0f}' if i < 4 else f'{a:5.2f}/{b:<5.2f}' for i, (a, b) in enumerate(zip(n, w))))
    m = np.nanmean(np.array([r[1:] for r in rows], dtype=float), axis=0)
    print(f'{"MEAN":44s} ' + ' '.join(f'{m[i]:5.0f}/{m[i + 5]:<5.0f}' if i < 4 else f'{m[i]:5.2f}/{m[i + 5]:<5.2f}' for i in range(5)))
    print(f'world / native: whole {m[5] / m[0]:.2f}, sky {m[6] / m[1]:.2f}, shadowed {m[7] / m[2]:.2f}, lit {m[8] / m[3]:.2f}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
