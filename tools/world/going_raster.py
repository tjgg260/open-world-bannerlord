"""The going raster for R-89 army movement over terrain (tools/design/ARMY_MOVEMENT_TERRAIN.md 4.1): writes
going_<scene>.bin, the ground class and the height gradient of every cell, on the same grid as R-92's sight map.

NEEDS tools/world/sight_raster.py (R-92, branch claude/r-92-line-of-sight; both merge to main): the heights, the sea, the
tree density, the road cells and the settlements' rings are its functions, so the two maps line up cell for cell. Also
needs going_gate.py (same folder), which holds the format's constants and the gate.

Format, little-endian (read by the mod's going reader):
- header, 28 bytes: magic "CWGO", int32 version = 1, int32 width, int32 height, float32 cell (m), float32 originX,
  float32 originY (the south-west corner in scene metres: 0, 0);
- width x height u8 ground, row-major, row 0 at originY (the south), x rising east along a row: bits 0-2 the class
  (0 open, 1 forest, 2 marsh, 3 dunes, 4 rock, 5 settlement), bit 6 (0x40) lying snow in winter, bit 7 (0x80) lying snow
  in autumn and spring; bits 3-5 zero;
- width x height pairs of int8 grade, row-major, each pair (dh/dx x 100, dh/dy x 100) clamped to +-127, +x east and
  +y north. So the file is 28 + 3 x width x height bytes.

Where each layer comes from (a finished world build's outputs; no world build of its own):
- grade: the cached terrain heights averaged into each cell (sea cells held at the water level, as the sight map does),
  smoothed with a 3 x 3 cell mean (150 m across at 50 m cells; the design's "over 100 m"), then central differences over
  two cells. Sea cells: grade 0.
- settlement (5): cells with houses or walls in sight_raster.built_heights (the towns', castles' and villages' rings).
- forest (1): sight_raster.tree_density >= 0.3, the sight map's woodland (roads already cleared there).
- rock (4), dunes (3), marsh (2): THE BUILT OUTPUTS HOLD NO GROUND-ROLE RASTER (the painter's roles exist only as layer
  weights inside terrain.bin, which this does not decode). Two honest signals are used instead:
  * the campaign map's face types, when a cached raster of them is found in the builder cache
    (terrain_<naval|base>_<n>_<step>_<ox>_<oy>_<scale>_<navmesh stamp>.npy, written by road_data.terrain_raster during a
    world build; the scale and origin must be the world's, the stamp the installed campaign navmesh's): Mountain, Canyon
    and Cliff faces -> rock, Dune faces -> dunes, Swamp faces -> marsh (never on a road cell), Snow faces -> the winter
    snow bit. On cwe_naval_hyw the campaign map has no Swamp, Dune or Snow faces, so dunes and marsh are EMPTY there
    (Desert faces are flat desert, which the design keeps as open ground at native's own 0.9);
  * steepness: a land cell whose smoothed grade is >= 45 % and is not forest is rock.
  The design's marsh proposal (swamp-group ground within 2 m of its water and under 2 % grade) needs a swamp-group mask
  from the ground painter; none is written, so it is not done here.
- snow bits: NO snow line is defined anywhere in the builder or the design docs. PLACEHOLDERS TO CALIBRATE: lying snow
  in winter at WINTER_SNOW_ABOVE metres above the scene's water level and up (and on campaign Snow faces), in autumn and
  spring at SHOULDER_SNOW_ABOVE and up.
- precedence: settlement > marsh > forest > dunes > rock > open. Sea cells are class 0, no snow, grade 0.

    python -I tools/world/going_raster.py --module "<...>/Modules/CalradiaWorldEngineHyMap" --out <dir>

Prints a census, then runs the gate (going_gate.check); exits 1 if it fails.
"""
import argparse
import glob
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # (python -I leaves the script's folder off the path)
import going_gate as gate  # noqa: E402
import sight_raster as sr  # noqa: E402

FOREST_DENSITY = 0.3            # the sight map's woodland threshold
ROCK_GRADE = 45.0               # % over ~100 m: steeper open ground counts as rock / scree (a proxy, not painted rock)
WINTER_SNOW_ABOVE = 250.0       # m above the water level: lying snow in winter. PLACEHOLDER, to calibrate
SHOULDER_SNOW_ABOVE = 450.0     # m above the water level: lying snow in autumn and spring. PLACEHOLDER, to calibrate
# TaleWorlds.Core.TerrainType values used here (road_data.TERRAIN)
FACE_SNOW, FACE_MOUNTAIN, FACE_CANYON, FACE_SWAMP, FACE_DUNE, FACE_CLIFF = 3, 7, 13, 15, 16, 21
OPEN, FOREST, MARSH, DUNES, ROCK, SETTLEMENT = range(6)


def scene_map(module, scene):
    """The world's campaign-to-scene mapping (native_scene_map_<scene>.txt): scale, cx0, cy0."""
    kv = {'scale': 50.0, 'cx0': 0.0, 'cy0': 0.0}
    try:
        for line in open(os.path.join(module, 'native_scene_map_%s.txt' % scene), encoding='utf-8-sig'):
            if '=' in line:
                k, v = line.split('=', 1)
                try:
                    kv[k.strip()] = float(v)
                except ValueError:
                    pass
    except OSError:
        print('faces: no native_scene_map_%s.txt (assuming scale 50, origin 0, 0)' % scene)
    return kv['scale'], kv['cx0'], kv['cy0']


def face_types(module, scene, cache, cell, n, explicit=None):
    """Campaign face types at each cell's centre from a cached road_data.terrain_raster, or None when there is none."""
    if explicit and explicit.lower() == 'none':
        print('faces: off (--faces none)')
        return None
    scale, ox, oy = scene_map(module, scene)
    pat = re.compile(r'terrain_(naval|base)_(\d+)_([0-9.]+)_(-?\d+)_(-?\d+)_([0-9.]+)_(\d+)\.npy$')
    best = None
    for f in ([explicit] if explicit else glob.glob(os.path.join(cache, 'terrain_*.npy'))):
        m = pat.search(os.path.basename(f))
        if not m:
            if explicit:
                raise SystemExit('faces: %s is not named like road_data.terrain_raster\'s cache' % f)
            continue
        kind, fn, step, fox, foy, fscale, stamp = m.group(1), int(m.group(2)), float(m.group(3)), float(m.group(4)), float(m.group(5)), float(m.group(6)), int(m.group(7))
        if not explicit:
            nav = os.path.join(os.path.dirname(os.path.abspath(module)), 'NavalDLC' if kind == 'naval' else 'SandBox', 'SceneObj', 'Main_map', 'navmesh.bin')
            if not os.path.exists(nav) or int(os.path.getmtime(nav)) != stamp:
                continue
            if fscale != scale or fox != round(ox) or foy != round(oy) or fn * step < (n - 1) * cell:
                continue
        key = (kind == 'naval', -step)          # the naval campaign map first, then the finest
        if best is None or key > best[0]:
            best = (key, f, step, fox, foy)
    if best is None:
        print('faces: no cached campaign face raster for scale %g, origin (%g, %g) in %s' % (scale, ox, oy, cache))
        return None
    _, f, step, fox, foy = best
    T = np.load(f, mmap_mode='r')
    c = (np.arange(n) + 0.5) * cell             # (the raster's pixel k covers scene metres [k, k + 1) x step from its origin)
    ix = np.clip(((c + ox - fox) // step).astype(int), 0, T.shape[1] - 1)
    iy = np.clip(((c + oy - foy) // step).astype(int), 0, T.shape[0] - 1)
    out = np.asarray(T[iy[:, None], ix[None, :]], np.uint8)
    v, k = np.unique(out, return_counts=True)
    print('faces: %s (%d x %d at %g m), sampled at cell centres; types %s'
          % (os.path.basename(f), T.shape[1], T.shape[0], step, ', '.join('%d: %.1f %%' % (a, 100.0 * b / out.size) for a, b in zip(v, k))))
    return out


def grades(Hc, cell):
    """(dh/dx, dh/dy) x 100 per cell, from the cell means smoothed with a 3 x 3 mean (edges repeat)."""
    n0, n1 = Hc.shape
    p = np.pad(Hc.astype(np.float64), 1, mode='edge')
    s = np.zeros((n0, n1), np.float64)
    for dy in range(3):
        for dx in range(3):
            s += p[dy:dy + n0, dx:dx + n1]
    s /= 9.0
    gy, gx = np.gradient(s, cell)               # central differences over two cells; one-sided at the map's edge
    return (gx * 100.0).astype(np.float32), (gy * 100.0).astype(np.float32)


def write(path, ground, gx, gy, cell):
    h, w = ground.shape
    g = np.empty((h, w, 2), np.int8)
    g[..., 0] = np.clip(np.round(gx), -127, 127)
    g[..., 1] = np.clip(np.round(gy), -127, 127)
    with open(path, 'wb') as f:
        f.write(gate.HEADER.pack(gate.MAGIC, gate.VERSION, w, h, float(cell), 0.0, 0.0))
        f.write(np.ascontiguousarray(ground, np.uint8).tobytes(order='C'))
        f.write(g.tobytes(order='C'))
    return os.path.getsize(path)


def build(args):
    module, scene, cell = args.module, args.scene, float(args.cell)
    H, step = sr.load_heights(module, scene, args.cache, args.allow_stale)
    extent = (H.shape[1] - 1) * step            # (the grid exactly as sight_raster.build makes it)
    n = int(np.ceil(extent / cell))
    Hc = sr.cell_means(H, step, cell, n)
    del H
    level = sr.sea_level(module, scene)
    sea = sr.flood_sea(Hc, level)
    Hc[sea] = level
    land = ~sea
    gx, gy = grades(Hc, cell)
    gx[sea] = 0.0
    gy[sea] = 0.0
    mag = np.hypot(gx, gy)

    dens = sr.tree_density(module, scene, cell, n)
    built, _, _ = sr.built_heights(module, scene, cell, n)
    roads = sr.road_cells(module, scene, cell, n)
    T = face_types(module, scene, args.cache, cell, n, args.faces)

    steep = land & (mag >= ROCK_GRADE)
    none = np.zeros((n, n), bool)
    f_rock = land & np.isin(T, (FACE_MOUNTAIN, FACE_CANYON, FACE_CLIFF)) if T is not None else none
    f_dune = land & (T == FACE_DUNE) if T is not None else none
    f_marsh = land & (T == FACE_SWAMP) & ~roads if T is not None else none
    f_snow = land & (T == FACE_SNOW) if T is not None else none
    forest = land & (dens >= FOREST_DENSITY)
    settle = land & (built > 0)

    cls = np.zeros((n, n), np.uint8)            # lowest precedence first
    cls[steep | f_rock] = ROCK
    cls[f_dune] = DUNES
    cls[forest] = FOREST
    cls[f_marsh] = MARSH
    cls[settle] = SETTLEMENT
    above = Hc - level
    winter = land & ((above >= WINTER_SNOW_ABOVE) | f_snow)
    shoulder = land & (above >= SHOULDER_SNOW_ABOVE)
    ground = cls | np.where(winter, gate.SNOW_WINTER, 0).astype(np.uint8) | np.where(shoulder, gate.SNOW_SHOULDER, 0).astype(np.uint8)

    os.makedirs(args.out, exist_ok=True)
    out = os.path.join(args.out, 'going_%s.bin' % scene)
    size = write(out, ground, gx, gy, cell)

    nl = max(1, int(land.sum()))

    def pct(m):
        return 100.0 * float(m.sum()) / nl

    print('going raster: %s, %d x %d cells of %.0f m (%.0f m), %d bytes (%.2f MB); sea %.1f %% at %.2f m, land %d cells'
          % (out, n, n, cell, n * cell, size, size / 1048576.0, 100.0 * sea.mean(), level, int(land.sum())))
    print('census, share of land by class: ' + ', '.join('%s %.2f %%' % (gate.CLASSES[k], pct(land & (cls == k))) for k in range(6)))
    print('  settlement: %d cells inside the settlements\' rings (sight_raster.built_heights)' % int(settle.sum()))
    print('  forest: tree density >= %.1f, %.2f %% of land before settlements take theirs' % (FOREST_DENSITY, pct(forest)))
    rock = land & (cls == ROCK)
    if T is None:
        print('  rock: BY STEEPNESS ONLY (grade >= %.0f %%, not forest). No role data in the built outputs and no cached campaign '
              'face raster: dunes and marsh are empty' % ROCK_GRADE)
    else:
        print('  rock: %.2f %% of land = campaign Mountain / Canyon / Cliff faces %.2f %% (of which forest or settlement took %.2f %%) '
              'or steepness (grade >= %.0f %%) %.2f %%; rock cells from steepness alone %.2f %%, from faces alone %.2f %%, both %.2f %%'
              % (pct(rock), pct(f_rock), pct(f_rock & ~rock), ROCK_GRADE, pct(steep), pct(rock & steep & ~f_rock), pct(rock & f_rock & ~steep), pct(rock & steep & f_rock)))
        print('  dunes: campaign Dune faces, %d cells; marsh: campaign Swamp faces off roads, %d cells%s'
              % (int(f_dune.sum()), int(f_marsh.sum()),
                 '' if f_dune.any() or f_marsh.any() else ' (this campaign map has neither: dunes and marsh are EMPTY; no role data in the built outputs)'))
    print('  snow (PLACEHOLDER lines, to calibrate): winter >= %.0f m above the water %.2f %% of land%s; autumn and spring >= %.0f m %.2f %% of land; land height above the water p50 %.0f m, p90 %.0f m, p99 %.0f m, top %.0f m'
          % (WINTER_SNOW_ABOVE, pct(winter), ' (campaign Snow faces: %d cells)' % int(f_snow.sum()) if T is not None else '', SHOULDER_SNOW_ABOVE, pct(shoulder),
             *(float(v) for v in np.percentile(above[land], (50, 90, 99))), float(above[land].max())))
    p50, p90, p99 = (float(v) for v in np.percentile(mag[land], (50, 90, 99)))
    print('  grade on land, |grade| in %%: p50 %.1f, p90 %.1f, p99 %.1f, worst %.1f; cells clamped at +-127: %d'
          % (p50, p90, p99, float(mag[land].max()), int(((np.abs(gx) > 127.5) | (np.abs(gy) > 127.5)).sum())))

    # The stale-map guard (as R-92's sight map): the world's terrain.bin stamp beside the raster, for going_gate.py.
    stamp = gate.terrain_stamp(module, scene)
    with open(os.path.join(args.out, 'going_%s.txt' % scene), 'w', encoding='utf-8', newline='\n') as f:
        f.write('terrain_stamp=%s\n' % ('' if stamp is None else stamp))
    sight = args.sight
    if sight is None:
        beside = os.path.join(args.out, 'sight_%s.bin' % scene)
        sight = beside if os.path.exists(beside) else None
    return 1 if gate.check(out, roads, land, sight, stamp) else 0


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True, help='the world data module folder (holds SceneObj/<scene>, the tsv tables, StreamPacks)')
    ap.add_argument('--scene', default='cwe_naval_hyw')
    ap.add_argument('--cache', default=os.path.join(os.path.expanduser('~'), 'cwe_world_cache'), help='the builder cache with wild_H_<scene>_*_s12.npz (and terrain_*.npy face rasters)')
    ap.add_argument('--cell', type=float, default=50.0)
    ap.add_argument('--out', default='.', help='folder for going_<scene>.bin')
    ap.add_argument('--allow-stale', action='store_true', help='use the newest cached heights even if they do not match terrain.bin')
    ap.add_argument('--faces', help='a road_data.terrain_raster cache file to use for the campaign face types, or "none" (default: found in --cache)')
    ap.add_argument('--sight', help='a sight_<scene>.bin whose grid the gate compares (default: one beside the output, if any)')
    sys.exit(build(ap.parse_args()))


if __name__ == '__main__':
    main()
