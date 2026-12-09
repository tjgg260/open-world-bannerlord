"""S5's land use as the world's woods table (R-125, the valley RPG brief 2026-11-24; tools/design/VALLEY_ACTIVITIES.md).

    python -I woods_table.py <land_growth_landuse.npy> <land_growth_landuse.json> <out land_woods_<scene>.tsv>

The wildlife planner reads the campaign map's terrain faces, which know nothing of woods painted onto the ground: the valley's woods were plain land to it,
and no boar was ever planned there. This writes the woods that are painted as a mask, read by Gameplay/Logic/LandWoods.cs: where nature's own rule
(tools/world/nature_woods.py: a wood closes 8-50 m from worked land; rough, scrub and untouched ground grows from open at 40 m to closed at 200 m) gives at
least half the closed stand's stems, which is also where the painter plants them. A cell is woods when at least half of its 2 x 2 land-use cells are. Scene metres, row i the strip of y from i x cell, column j
of x from j x cell (S5's convention: a land-use cell (i, j) is centred on ((j + .5) sp, (i + .5) sp)). Nothing is placed: it is a reading of the run.
Run it at the build, on the run's own land use, and write the file into the world's data folder beside land_places_<scene>.tsv.
"""
import importlib.util
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location('nature_woods', os.path.join(HERE, '..', '..', 'world', 'nature_woods.py'))
nature = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(nature)
HALF_STAND = 0.5          # of the closed stand's stems a hectare (nature_woods.TARGET)


def table(landuse, classes, sp):
    """(cell metres, mask rows as strings of 0 and 1) from a land-use array and its class names."""
    if list(classes) != list(nature.LU):
        raise SystemExit(f'the land use classes {classes} are not nature_woods.LU {nature.LU}')
    stems, _ = nature.stems(landuse, sp)
    wood = stems >= HALF_STAND * nature.TARGET
    h, w = wood.shape
    h2, w2 = (h + 1) // 2, (w + 1) // 2
    padded = np.zeros((h2 * 2, w2 * 2), dtype=np.int8)
    padded[:h, :w] = wood
    blocks = padded.reshape(h2, 2, w2, 2).sum(axis=(1, 3))
    mask = blocks >= 2
    return sp * 2.0, [''.join('1' if v else '0' for v in row) for row in mask]


def write(path, cell, rows, source=''):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(f'# land_woods v1 cell={cell:g} cols={len(rows[0])} rows={len(rows)}\n')
        f.write(f'# the painted woods (nature_woods.stems at half the closed stand); a cell is woods when half its land-use cells are. {source}\n')
        for r in rows:
            f.write(r + '\n')


def main(argv):
    if len(argv) != 3:
        print(__doc__)
        return 2
    meta = json.load(open(argv[1], encoding='utf-8'))
    lu = np.load(argv[0])
    cell, rows = table(lu, meta['classes'], float(meta['sp']))
    write(argv[2], cell, rows, f"From {argv[0].replace(chr(92), '/').split('/')[-3:-1]}.")
    closed = sum(r.count('1') for r in rows)
    print(f'{len(rows[0])} x {len(rows)} cells of {cell:g} m, {closed} woods ({closed * 100.0 / (len(rows) * len(rows[0])):.0f} %) to {argv[2]}')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
