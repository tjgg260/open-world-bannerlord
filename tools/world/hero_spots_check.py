r"""Offline check of the hero spots against a built world (R-121; no game): every spot's kit on the real ground.

  python -I tools/world/hero_spots_check.py <module dir> <scene> [--spots tools/world/hero_spots_sargot.tsv] [--landuse <land growth run dir>] [--prefabs]

Reads the world's native road graph and fine heights / water field (as the 3D preview does), and runs hero_spots.check_all: each spot 4-60 m
from its road and facing it, no piece within 3.5 m of a carriageway, dry ground, slope under 9 degrees (12 for a small piece), not on a
settlement's own ground (the land growth run's land use, when given), 300-520 m along its branch between neighbours, no two within 150 m.
--prefabs also checks that every piece's prefab exists in the game (bake_entities.known_prefabs). Exit 0 = no problem.
"""
import argparse
import json
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, 'preview'))
import hero_spots as hs   # noqa: E402
import preview as pv      # noqa: E402


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--spots', default=os.path.join(HERE, 'hero_spots_sargot.tsv'))
    ap.add_argument('--landuse')
    ap.add_argument('--prefabs', action='store_true')
    ap.add_argument('--yards', metavar='FILE', help='write the cleared-ground discs (hero_spots.yards: id, x, y, r in map metres) for the land growth painter')
    a = ap.parse_args()
    spots = hs.read_spots(a.spots)
    roads = hs.read_roads(os.path.join(a.module, f'native_road_graph_{a.scene}.tsv'))
    lu = meta = None
    if a.landuse:
        meta = json.load(open(os.path.join(a.landuse, 'land_growth_landuse.json')))
        lu = np.load(os.path.join(a.landuse, 'land_growth_landuse.npy'))
    cache = {}

    def per_spot(s):
        if s.id not in cache:
            sc = pv.Scene(a.module, a.scene, s.x, s.y, reach=60.0, step=1.5, log=lambda *x: None)
            gy, gx = np.gradient(sc.ground, sc.step)
            sl = np.degrees(np.arctan(np.hypot(gx, gy)))

            def ix(x, y):
                j, i = int(round((x - sc.x0) / sc.step)), int(round((y - sc.y0) / sc.step))
                return (i, j) if 0 <= i < sc.n and 0 <= j < sc.n else None

            def ground(x, y):
                return sc.ground_at(x, y)

            def slope(x, y):
                k = ix(x, y)
                return float(sl[k]) if k else 90.0

            def wet(x, y):
                k = ix(x, y)
                return bool(sc.wet[k]) if k else True

            def own(x, y):
                if lu is None:
                    return False
                i, j = int((y - meta['origin'][1]) / meta['sp']), int((x - meta['origin'][0]) / meta['sp'])
                return 0 <= i < lu.shape[0] and 0 <= j < lu.shape[1] and meta['classes'][int(lu[i, j])] == 'own_ground'

            cache[s.id] = dict(ground=ground, slope=slope, wet=wet, own_ground=own)
        return cache[s.id]

    if a.yards:
        with open(a.yards, 'w', encoding='utf-8', newline='') as fh:
            fh.write('# id' + chr(9) + 'x' + chr(9) + 'y' + chr(9) + 'r (map metres; hero_spots.yards)' + chr(10))
            for i, x, y, r in hs.yards(spots):
                fh.write(chr(9).join([i, f'{x:.1f}', f'{y:.1f}', f'{r:.1f}']) + chr(10))
    problems = hs.check_all(spots, roads, per_spot=per_spot)
    if a.prefabs:
        import bake_entities
        known = bake_entities.known_prefabs(a.module, True)
        for s in spots:
            for prefab, *_ in hs.layout(s):
                if prefab not in known:
                    problems.append(f'{s.id}: prefab {prefab} is not in the game')
    branches = {}
    for s in spots:
        branches.setdefault(s.branch, []).append(s)
    for b, rows in sorted(branches.items()):
        rows.sort(key=lambda r: r.at)
        print(f'branch {b}: ' + ', '.join(f'{r.id} {r.kind} @{r.at:.0f}' for r in rows))
    for p in problems:
        print('PROBLEM', p)
    print(f'hero spots: {len(spots)} spots, {sum(len(hs.KITS[s.kind]) for s in spots)} pieces, {len(problems)} problems')
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
