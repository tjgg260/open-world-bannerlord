"""Oddity check: streamed water planes standing over sea-level ground (a sheet floating over the global sea) or far over their ground.

  python -I perched_planes.py <module dir> <scene> [--sea 26.9]

Per flat plane of water_planes_<scene>.tsv (tilted sheets and falls skipped), sampled every 4 m on the fine heights:
- PERCHED: over 20 % of its area has fine ground under the sea and the plane stands over sea + 1 m;
- DEEP: over half its area more than 3 m under the plane (reported, not failed: settlements' own ponds and moats).
Verdict: "perched planes: N (want 0)"; exit 1 if N > 0. (69 and 68: 11; 70 after --water-sea-fine 0.15: 0.)"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fine_util import FineHeights, sea_level  # noqa: E402

PERCHED_SHARE, PERCHED_RISE, DEEP_SHARE, DEEP_M = 0.2, 1.0, 0.5, 3.0


def run(M, scene, sea=None, out=print):
    sea = sea_level(M, scene) if sea is None else sea
    fh = FineHeights(M, scene)
    perched, deep, n = [], [], 0
    for k, line in enumerate(open(os.path.join(M, f'water_planes_{scene}.tsv'), encoding='utf-8'), 1):
        r = line.rstrip('\n').split('\t')
        if len(r) < 5 or (len(r) >= 10 and r[9] not in ('', 'NaN')):
            continue
        cx, cy, z, sx, sy = (float(v) for v in r[:5])
        xs, ys = np.meshgrid(np.linspace(cx - sx / 2 + 1, cx + sx / 2 - 1, max(2, int(sx / 4))),
                             np.linspace(cy - sy / 2 + 1, cy + sy / 2 - 1, max(2, int(sy / 4))))
        f = fh.at(xs, ys)
        if np.isnan(f).all():
            continue
        n += 1
        ok = ~np.isnan(f)
        share = float(np.mean((f[ok] < sea) & (z > sea + PERCHED_RISE)))
        if share > PERCHED_SHARE:
            perched.append((share, k, cx, cy, z, sx, sy))
        dshare = float(np.mean(z - f[ok] > DEEP_M))
        if dshare > DEEP_SHARE:
            deep.append((dshare, k, cx, cy, z, sx, sy))
    for s, k, cx, cy, z, sx, sy in sorted(perched, reverse=True)[:20]:
        out(f'  PERCHED row {k}: ({cx:.0f},{cy:.0f}) z {z:.2f} {sx:.0f}x{sy:.0f} m, {s:.0%} over sea-level ground')
    out(f'deep planes (over half more than {DEEP_M:g} m over the ground; reported only): {len(deep)}')
    out(f'perched planes: {len(perched)} of {n} (want 0)')
    return len(perched)


if __name__ == '__main__':
    a = sys.argv[1:]
    sea_ = float(a[a.index('--sea') + 1]) if '--sea' in a else None
    sys.exit(1 if run(a[0], a[1], sea_) else 0)
