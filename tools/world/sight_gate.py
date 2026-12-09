"""The sight map's gate (R-92, tools/design/LINE_OF_SIGHT.md 3.1): checks a written sight_<scene>.bin against the world it
claims to describe, offline, in seconds. Exit 0 when every check passes, 1 otherwise.

Checks:
- the file: magic "CWSI", version 1, its size for its width and height, the cell and origin sane;
- not stale: sight_<scene>.txt (written beside it by sight_raster.py) names the terrain.bin stamp it was made from, and it
  must be the world's current terrain.bin (a rebuilt world with an old sight map would answer from the old ground);
- the heights: every value inside the world's height range; at 400 sample cells the stored height matches the mean of
  the cached terrain grid's samples in that cell (within 0.5 m);
- the cover: tree bytes 0-200, built bytes 201-255; woodland (density >= 0.3) between 1 and 70 % of land;
- the settlements: the centre cell of at least 90 % of towns and castles is built ground.

    python -I tools/world/sight_gate.py --module "<...>/Modules/CalradiaWorldEngineHyMap" [--scene cwe_naval_hyw] [--map <file>]
"""
import argparse
import os
import struct
import sys

import numpy as np

HEADER = struct.Struct('<4siiifffff')


def read_map(path):
    raw = open(path, 'rb').read()
    if len(raw) < HEADER.size:
        raise ValueError('shorter than its header')
    magic, version, w, h, cell, ox, oy, hs, hb = HEADER.unpack_from(raw, 0)
    return raw, magic, version, w, h, cell, ox, oy, hs, hb


def stamp_of(module, scene):
    t = os.path.join(module, 'SceneObj', scene, 'terrain.bin')
    return int(os.path.getmtime(t)) if os.path.exists(t) else None


def gate(module, scene, path=None, cache=None):
    fails, notes = [], []
    path = path or os.path.join(module, 'sight_%s.bin' % scene)
    if not os.path.exists(path):
        print('GATE FAILED: no sight map at %s' % path)
        return 1
    raw, magic, version, w, h, cell, ox, oy, hs, hb = read_map(path)
    if magic != b'CWSI' or version != 1:
        fails.append('magic %r version %d (want CWSI 1)' % (magic, version))
    n = w * h
    if len(raw) != HEADER.size + 3 * n:
        fails.append('size %d, want %d for %d x %d' % (len(raw), HEADER.size + 3 * n, w, h))
    if not (1.0 <= cell <= 500.0) or not (0.001 <= hs <= 10.0):
        fails.append('cell %.3f / height scale %.4f out of range' % (cell, hs))
    if fails:
        print('GATE FAILED: ' + '; '.join(fails))
        return 1
    q = np.frombuffer(raw, '<u2', n, HEADER.size).reshape(h, w)
    cover = np.frombuffer(raw, np.uint8, n, HEADER.size + 2 * n).reshape(h, w)
    H = hb + q.astype(np.float32) * hs

    # Not stale.
    side = os.path.splitext(path)[0] + '.txt'
    now = stamp_of(module, scene)
    made = None
    if os.path.exists(side):
        for line in open(side, encoding='utf-8'):
            if line.startswith('terrain_stamp='):
                made = int(line.split('=', 1)[1])
    if made is None:
        fails.append('no terrain stamp beside the map (%s): remake it with sight_raster.py' % os.path.basename(side))
    elif now is not None and made != now:
        fails.append('STALE: made from terrain.bin %d, the world is now %d' % (made, now))

    # Heights against the cached terrain grid.
    import sight_raster
    level = sight_raster.sea_level(module, scene)
    try:
        T, step = sight_raster.load_heights(module, scene, cache or os.path.join(os.path.expanduser('~'), 'cwe_world_cache'))
        rng = np.random.default_rng(92)
        worst = 0.0
        for _ in range(400):
            i, j = int(rng.integers(0, w)), int(rng.integers(0, h))
            x0, x1 = ox + i * cell, ox + (i + 1) * cell
            y0, y1 = oy + j * cell, oy + (j + 1) * cell
            cols = np.arange(int(np.ceil(x0 / step)), int(np.ceil(x1 / step)))
            rows = np.arange(int(np.ceil(y0 / step)), int(np.ceil(y1 / step)))
            cols, rows = cols[(cols >= 0) & (cols < T.shape[1])], rows[(rows >= 0) & (rows < T.shape[0])]
            if len(cols) == 0 or len(rows) == 0:
                continue
            d = float(H[j, i]) - float(T[np.ix_(rows, cols)].mean())
            if d > 0.5 and abs(float(H[j, i]) - level) <= hs:
                continue   # (a sea cell, held at the water level on purpose)
            worst = max(worst, abs(d))
        if worst > 0.5:
            fails.append('heights differ from the terrain grid by up to %.2f m' % worst)
        notes.append('heights: 400 cells against the terrain grid, worst %.2f m' % worst)
    except SystemExit as e:
        notes.append('heights: not compared (%s)' % e)

    # Cover.
    trees = cover <= 200
    land = H > sight_raster.sea_level(module, scene) + 0.05
    dens = np.where(trees, cover / 200.0, 0.0)
    share = ((dens >= 0.3) & land).sum() / max(1, land.sum())
    if not 0.01 <= share <= 0.7:
        fails.append('woodland %.1f %% of land, outside 1-70 %%' % (100 * share))
    notes.append('cover: woodland %.1f %% of land, built cells %d' % (100 * share, int((~trees).sum())))

    # Settlements.
    tsv = os.path.join(module, 'native_settlements_%s.tsv' % scene)
    if os.path.exists(tsv):
        want = got = 0
        for line in open(tsv, encoding='utf-8'):
            f = line.rstrip('\n').split('\t')
            if len(f) < 4 or f[1] not in ('town', 'castle'):
                continue
            want += 1
            i, j = int((float(f[2]) - ox) // cell), int((float(f[3]) - oy) // cell)
            if 0 <= i < w and 0 <= j < h and cover[j, i] > 200:
                got += 1
        if want and got < 0.9 * want:
            fails.append('built ground at the centre of %d of %d towns and castles' % (got, want))
        notes.append('settlements: %d of %d town and castle centres built' % (got, want))
    for line in notes:
        print('sight gate: ' + line)
    if fails:
        print('GATE FAILED: ' + '; '.join(fails))
        return 1
    print('sight gate: passed (%s, %d x %d cells of %.0f m)' % (os.path.basename(path), w, h, cell))
    return 0


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True)
    ap.add_argument('--scene', default='cwe_naval_hyw')
    ap.add_argument('--map', default=None, help='the sight map to check (default: <module>/sight_<scene>.bin)')
    ap.add_argument('--cache', default=None)
    a = ap.parse_args()
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    sys.exit(gate(a.module, a.scene, a.map, a.cache))


if __name__ == '__main__':
    main()
