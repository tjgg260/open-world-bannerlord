"""Oddity check (audit 11-27, looks finding 8, d): boulders only where the ground is rocky, sunk into the slope.

  python -I boulders_check.py <module dir> <scene> [--flat DEG] [--tsv out.tsv]

Every ROOT of a big rock kind the builder places (footprint_gap.collect: stream pack pieces, the scene's cwe_* groups) -- cliff
rocks, big terrain and map rocks, boulders, crags (BIG) -- on the fine ground the game draws: the steepest slope over a 12 m
disc round it, and how far its origin stands over the lowest ground of a 4 m disc (the contact a player sees). FAILs:
- FLAT: a big rock on ground no steeper than --flat deg (default 12) all round: a house-sized rock dropped on pasture
  (rm89vc11 grasspop_001_a: town_V1's rock_cliff_b on the R1 road's verge);
  Outside the hideouts only (--boulder-rule spares their camp's rocks).
Told, not failed: PERCHED, its origin more than 0.5 m over the lowest ground under it (a rock's origin is not its base: without
its mesh's bounds the contact a player sees is not known).
Verdict: "boulders: N big rocks; F on flat ground outside the hideouts"; exit 1 if any (perched: told only)."""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import footprint_gap as fg  # noqa: E402
from fine_util import FineHeights  # noqa: E402

sys.path.insert(0, os.path.join(HERE, '..'))
import bake_entities as _be  # noqa: E402
BIG, NOT_BIG = _be.BIG_ROCK, _be.BIG_ROCK_NOT   # (--boulder-rule's own kinds)
SLOPE_R, CONTACT_R, PERCH_M = 12.0, 4.0, 0.5


def run(M, scene, flat=12.0, tsv=None, out=print):
    fh = FineHeights(M, scene)
    ox, oy = fg.window_origin(M, scene)
    rocks = [r for r in fg.collect(M, scene) if BIG.search(r[1]) and not NOT_BIG.search(r[1])]
    rows, n = [], 0
    ang = np.linspace(0, 2 * np.pi, 16, endpoint=False)
    for src, kind, x, y, z, _yaw in rocks:
        g0 = fh.at(np.array([x + ox]), np.array([y + oy]))[0]
        if g0 != g0:
            continue
        n += 1
        steep = 0.0
        for r in (4.0, 8.0, SLOPE_R):
            ring = fh.at(x + ox + r * np.cos(ang), y + oy + r * np.sin(ang))
            ok = ~np.isnan(ring)
            if ok.any():
                steep = max(steep, float(np.degrees(np.arctan(np.abs(ring[ok] - g0).max() / r))))
        disc = fh.at(x + ox + CONTACT_R * np.cos(ang), y + oy + CONTACT_R * np.sin(ang))
        low = float(np.nanmin(np.append(disc, g0)))
        over = z - low
        tags = []
        if steep <= flat:
            tags.append('FLAT')
        if over > PERCH_M:
            tags.append('PERCHED')
        rows.append((src, kind, x, y, z, steep, over, ' '.join(tags)))
    # FAIL: flat ground outside the hideouts (--boulder-rule spares their camp's rocks); perched is told, not failed (a rock's
    # origin is not its base: without its mesh's bounds the contact is not known)
    bad = [r for r in rows if 'FLAT' in r[7] and not r[0].startswith('hideout_')]
    if tsv:
        with open(tsv, 'w', encoding='utf-8', newline='') as f:
            f.write('source\tkind\tx\ty\tz\tsteepest_deg\tover_lowest_m\tflags\n')
            for r in rows:
                f.write('\t'.join((r[0], r[1], f'{r[2]:.1f}', f'{r[3]:.1f}', f'{r[4]:.1f}', f'{r[5]:.1f}', f'{r[6]:.2f}', r[7] or '-')) + '\n')
    for r in sorted(bad, key=lambda r: (r[5], -r[6]))[:12]:
        out(f'  {r[7]:13s} {r[1]} in {r[0]} at scene ({r[2]:.0f},{r[3]:.0f}): steepest {r[5]:.0f} deg within {SLOPE_R:g} m, origin {r[6]:+.1f} m over its lowest ground')
    by = {}
    for r in bad:
        k = re.sub(r'(_\d+)+$', '', r[0])
        by[k] = by.get(k, 0) + 1
    out('  by source: ' + ', '.join(f'{k} {v}' for k, v in sorted(by.items(), key=lambda kv: -kv[1])[:10]))
    nf = sum(1 for r in rows if 'FLAT' in r[7]); npch = sum(1 for r in rows if 'PERCHED' in r[7])
    out(f'boulders: {n} big rocks on the fine ground; {len(bad)} on flat ground outside the hideouts (all round {flat:g} deg or less; '
        f'{nf - len(bad)} more in hideouts, kept); info: {npch} with their origin over {PERCH_M:g} m above the lowest ground within {CONTACT_R:g} m')
    return bool(bad)


if __name__ == '__main__':
    a = sys.argv[1:]
    sys.exit(1 if run(a[0], a[1], float(a[a.index('--flat') + 1]) if '--flat' in a else 12.0, a[a.index('--tsv') + 1] if '--tsv' in a else None) else 0)
