"""The gate for R-89's going raster (tools/design/ARMY_MOVEMENT_TERRAIN.md 4.1): reads a going_<scene>.bin written by
going_raster.py and checks its census. going_raster.py runs the same checks at the end of its own run.

Needs sight_raster.py (R-92, same folder) for the road cells (road_tier_<scene>.png) and, to tell land from sea, the
world's cached heights. Without --module the road checks are skipped and shares are of all cells, not of land.

    python -I tools/world/going_gate.py <dir>/going_cwe_naval_hyw.bin --module "<...>/Modules/CalradiaWorldEngineHyMap"
        [--sight <dir>/sight_cwe_naval_hyw.bin] [--cache <dir>] [--allow-stale]

Checks (PASS / FAIL each; exit 1 on any FAIL):
- the header (magic CWGO, version 1) and the file's length;
- every ground class 0-5, and no bits set besides the class and the two snow bits;
- marsh under 3 % of land; no marsh on a road cell;
- forest between 3 % and 45 % of land;
- settlement cells present;
- grade bytes within +-127 (never -128); the median of |grade| on road cells at most 15 % (the p99 is printed). |grade|
  is the cell's steepest slope over ~100 m, so it is an upper bound on the grade along the road;
- with --sight: the same grid as the sight map (width, height, cell, origin).
"""
import argparse
import os
import struct
import sys

import numpy as np

MAGIC = b'CWGO'
VERSION = 1
HEADER = struct.Struct('<4siiifff')     # magic, version, width, height, cell, originX, originY: 28 bytes
CLASS_MASK = 0x07
SNOW_WINTER = 0x40
SNOW_SHOULDER = 0x80
CLASSES = ('open', 'forest', 'marsh', 'dunes', 'rock', 'settlement')
MARSH_MAX = 0.03
FOREST_MIN, FOREST_MAX = 0.03, 0.45
ROAD_MEDIAN_MAX = 15.0


def read(path):
    """(header dict, ground u8 [h, w], grade i8 [h, w, 2] or None if the length is wrong)."""
    with open(path, 'rb') as f:
        b = f.read()
    if len(b) < HEADER.size:
        return None, None, None
    magic, version, w, h, cell, ox, oy = HEADER.unpack_from(b, 0)
    head = dict(magic=magic, version=version, width=w, height=h, cell=cell, ox=ox, oy=oy, size=len(b))
    if magic != MAGIC or w <= 0 or h <= 0 or len(b) != HEADER.size + w * h * 3:
        return head, None, None
    ground = np.frombuffer(b, np.uint8, w * h, HEADER.size).reshape(h, w)
    grade = np.frombuffer(b, np.int8, w * h * 2, HEADER.size + w * h).reshape(h, w, 2)
    return head, ground, grade


def terrain_stamp(module, scene):
    """The world's terrain.bin modification time (whole seconds), or None when the module has none."""
    terrain = os.path.join(module, 'SceneObj', scene, 'terrain.bin')
    return int(os.path.getmtime(terrain)) if os.path.exists(terrain) else None


def check(path, roads=None, land=None, sight=None, stamp=None):
    """Runs the checks and prints them. roads / land: bool [h, w] or None (unknown). stamp: the world's terrain.bin stamp
    (terrain_stamp), or None to skip the stale-map check. Returns the number of failures."""
    fails = 0

    def say(ok, text):
        nonlocal fails
        if ok is None:
            print('  SKIP  ' + text)
            return
        fails += 0 if ok else 1
        print('  %s  %s' % ('PASS' if ok else 'FAIL', text))

    print('going gate: %s' % path)
    head, ground, grade = read(path)
    if head is None:
        say(False, 'header: the file is shorter than %d bytes' % HEADER.size)
        return fails
    say(head['magic'] == MAGIC and head['version'] == VERSION,
        'header: magic %r, version %d (want %r, %d)' % (head['magic'], head['version'], MAGIC, VERSION))
    want = HEADER.size + head['width'] * head['height'] * 3
    say(head['width'] > 0 and head['height'] > 0 and head['size'] == want,
        'length: %d bytes for %d x %d cells of %g m (want %d)' % (head['size'], head['width'], head['height'], head['cell'], want))
    if ground is None:
        return fails
    w, h = head['width'], head['height']
    for name, m in (('roads', roads), ('land', land)):
        if m is not None and m.shape != (h, w):
            say(False, '%s mask is %s, the file is %s' % (name, m.shape, (h, w)))
            return fails
    cls = ground & CLASS_MASK
    say(int(cls.max()) <= 5, 'classes: every value 0-5 (highest %d)' % int(cls.max()))
    stray = ground & ~np.uint8(CLASS_MASK | SNOW_WINTER | SNOW_SHOULDER)
    say(not stray.any(), 'bits: only the class and the two snow bits are used (%d cells with others)' % int((stray != 0).sum()))

    of = 'land' if land is not None else 'all cells (land unknown)'
    base = land if land is not None else np.ones((h, w), bool)
    nb = max(1, int(base.sum()))
    share = [float(((cls == k) & base).sum()) / nb for k in range(6)]
    print('  census: %s' % ', '.join('%s %.2f %%' % (CLASSES[k], 100 * share[k]) for k in range(6)) + ' of ' + of)
    say(share[2] < MARSH_MAX, 'marsh %.2f %% of %s (under %.0f %%)' % (100 * share[2], of, 100 * MARSH_MAX))
    if roads is None:
        say(None, 'no marsh on a road cell (no road raster: pass --module)')
    else:
        nm = int(((cls == 2) & roads).sum())
        say(nm == 0, 'no marsh on a road cell (%d of %d road cells)' % (nm, int(roads.sum())))
    say(FOREST_MIN <= share[1] <= FOREST_MAX,
        'forest %.2f %% of %s (%.0f-%.0f %%)' % (100 * share[1], of, 100 * FOREST_MIN, 100 * FOREST_MAX))
    ns = int((cls == 5).sum())
    say(ns > 0, 'settlement cells present (%d)' % ns)

    say(int(grade.min()) >= -127, 'grade bytes within +-127 (%d .. %d)' % (int(grade.min()), int(grade.max())))
    if roads is None or not roads.any():
        say(None, 'road grades (no road cells: pass --module)')
    else:
        mag = np.hypot(grade[..., 0].astype(np.float32), grade[..., 1].astype(np.float32))[roads]
        p50, p90, p99 = (float(v) for v in np.percentile(mag, (50, 90, 99)))
        say(p50 <= ROAD_MEDIAN_MAX, 'road cells: |grade| median %.1f %% (at most %.0f %%); p90 %.1f %%, p99 %.1f %%, worst %.1f %% on %d cells'
            % (p50, ROAD_MEDIAN_MAX, p90, p99, float(mag.max()), int(roads.sum())))

    if sight:
        with open(sight, 'rb') as f:
            sb = f.read(28)
        if len(sb) < 28 or sb[:4] != b'CWSI':
            say(False, 'sight map %s: not a CWSI file' % sight)
        else:
            _, sw, sh, sc, sox, soy = struct.unpack_from('<iiifff', sb, 4)
            say((sw, sh, sc, sox, soy) == (w, h, head['cell'], head['ox'], head['oy']),
                'same grid as the sight map: %d x %d of %g m at (%g, %g); sight %d x %d of %g m at (%g, %g)'
                % (w, h, head['cell'], head['ox'], head['oy'], sw, sh, sc, sox, soy))
    if stamp is not None:
        # A rebuilt world with an old raster: the stamp written beside the raster must be the world's terrain.bin's.
        note = os.path.splitext(path)[0] + '.txt'
        wrote = None
        if os.path.exists(note):
            for line in open(note, encoding='utf-8'):
                if line.startswith('terrain_stamp='):
                    wrote = line.split('=', 1)[1].strip()
        say(wrote == str(stamp), 'made from this world\'s terrain.bin (stamp %s; the raster\'s %s)' % (stamp, wrote if wrote is not None else 'none: no %s' % os.path.basename(note)))
    print('going gate: %s' % ('PASSED' if fails == 0 else 'FAILED (%d)' % fails))
    return fails


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('going', help='the going_<scene>.bin to check')
    ap.add_argument('--module', help='the world data module folder (road_tier_<scene>.png, SceneObj/<scene>); without it the road checks are skipped')
    ap.add_argument('--scene', help='default: from the file name going_<scene>.bin')
    ap.add_argument('--cache', default=os.path.join(os.path.expanduser('~'), 'cwe_world_cache'), help='the builder cache with wild_H_<scene>_*_s12.npz (to tell land from sea)')
    ap.add_argument('--allow-stale', action='store_true', help='use the newest cached heights even if they do not match terrain.bin')
    ap.add_argument('--sight', help='a sight_<scene>.bin whose grid must equal this file\'s')
    a = ap.parse_args()
    scene = a.scene
    if not scene:
        name = os.path.splitext(os.path.basename(a.going))[0]
        scene = name[len('going_'):] if name.startswith('going_') else name
    roads = land = None
    head, ground, _ = read(a.going)
    if a.module and ground is not None:
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # (python -I leaves the script's folder off the path)
        import sight_raster as sr       # (R-92's sight map builder, same folder)
        n, cell = head['width'], head['cell']
        roads = sr.road_cells(a.module, scene, cell, n) if head['width'] == head['height'] else None
        try:
            H, step = sr.load_heights(a.module, scene, a.cache, a.allow_stale)
            if int(np.ceil((H.shape[1] - 1) * step / cell)) == n == head['height']:
                land = ~sr.flood_sea(sr.cell_means(H, step, cell, n), sr.sea_level(a.module, scene))
            else:
                print('land: the heights\' extent does not give this grid; shares are of all cells')
        except SystemExit as e:
            print('land: %s; shares are of all cells' % e)
    sys.exit(1 if check(a.going, roads, land, a.sight, terrain_stamp(a.module, scene) if a.module else None) else 0)


if __name__ == '__main__':
    main()
