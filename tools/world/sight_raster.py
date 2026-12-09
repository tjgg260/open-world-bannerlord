"""The sight map for R-92 line of sight (tools/design/LINE_OF_SIGHT.md 3.1): writes sight_<scene>.bin, read by
CalradiaWorldEngine/src/Gameplay/Sight/SightRaster.cs (format in its summary: "CWSI", version 1, then u16 heights and u8
cover on a square grid in scene metres, row 0 at y = 0).

Made from a finished world build's own outputs, so it needs no world build of its own:
- heights: the builder's cached terrain grid (wild_H_<scene>_<terrain.bin mtime>_s12.npz in the world cache, exactly
  terrain.bin's heights at 12.72 m; ship_lanes.heights / wilderness.heights write it), averaged into each cell. Sea cells
  (below the scene's water level and joined to the map's edge) are held at the water level, so a ship's mast stands on
  the water.
- trees: the painted tree layers' trees per km2 (native_flora_stream_<scene>.txt, tree_km2 on 256 m cells) plus the
  hand-placed trees of the flora packs (StreamPacks/<scene>_flora/r_*.fpk); density = trees per km2 / FULL_WOOD, cleared
  where a road runs (road_tier_<scene>.png): a road through a wood is a clear lane.
- built ground: each town's and castle's edge ring from hybrid_features_<scene>.tsv: houses inside, the wall on the ring
  (12 m towns, 15 m castles); villages 4 m inside. No shipped file holds real wall heights; these are the design's.

R-89's going raster needs the same heights and forest: its builder can reuse load_heights() and tree_density().

    python -I tools/world/sight_raster.py --module "<...>/Modules/CalradiaWorldEngineHyMap" --out <dir> [--make-heights]

In a world build: build_native_scene.py --sight-raster runs make() on the world just written, writing the map into the
world data module beside road_tier_<scene>.png (a failure costs the map, not the world).

Prints a census and exits 1 if a gate fails (no heights, an implausible forest share, towns without walls).
"""
import argparse
import glob
import os
import re
import struct
import sys
import zlib

import numpy as np

FULL_WOOD = 30000.0         # trees per km2 counted as dense wood (density 1): 300 a hectare. Calibrated on cwe_naval_hyw 11-14:
                            # 10 % of land >= 0.8 and 21 % >= 0.3, near the campaign map's Forest faces (13 % of land)
HOUSES = {'town': 8.0, 'castle': 8.0, 'village': 4.0}
WALLS = {'town': 12.0, 'castle': 15.0}
HEIGHT_SCALE = 0.1
TREE_REC = np.dtype([('kind', '<u2'), ('var', '<u2'), ('p', '<f4', 3), ('r', '<f4', 3), ('sc', '<f4'), ('sz', '<f4')])


def load_heights(module, scene, cache, allow_stale=False, make_heights=False):
    """The final terrain heights: (H[i, j] at x = j*step, y = i*step, step)."""
    terrain = os.path.join(module, 'SceneObj', scene, 'terrain.bin')
    stamp = int(os.path.getmtime(terrain)) if os.path.exists(terrain) else None
    want = os.path.join(cache, 'wild_H_%s_%d_s12.npz' % (scene, stamp)) if stamp else None
    path = want if want and os.path.exists(want) else None
    if path is None and stamp is not None and make_heights:
        # (a world just built: read terrain.bin once into the shared cache, as wilderness.py and ship_lanes.py do)
        import ship_lanes
        H, step = ship_lanes.heights(module, scene, cache, target=12.0)
        print('heights: read terrain.bin into the cache (%d x %d at %.5f m)' % (H.shape[1], H.shape[0], step))
        return H.astype(np.float32), float(step)
    if path is None:
        found = sorted(glob.glob(os.path.join(cache, 'wild_H_%s_*_s12.npz' % scene)), key=os.path.getmtime)
        if not found:
            raise SystemExit('no cached heights wild_H_%s_*_s12.npz in %s (run ship_lanes.heights for the world first)' % (scene, cache))
        if not allow_stale:
            raise SystemExit('the cached heights do not match terrain.bin (want %s; have %s): pass --allow-stale to use the newest'
                             % (os.path.basename(want or '?'), ', '.join(os.path.basename(f) for f in found)))
        path = found[-1]
        print('heights: STALE cache %s (terrain.bin stamp %s)' % (os.path.basename(path), stamp))
    z = np.load(path)
    H, step = z['H'].astype(np.float32), float(z['step'])
    print('heights: %s, %d x %d at %.5f m, %.1f .. %.1f m' % (os.path.basename(path), H.shape[1], H.shape[0], step, np.nanmin(H), np.nanmax(H)))
    return H, step


def sea_level(module, scene, default=26.9):
    f = os.path.join(module, 'SceneObj', scene, 'scene.xscene')
    try:
        m = re.search(r'name="water_level"\s+value="([-0-9.]+)"', open(f, encoding='utf-8', errors='replace').read())
        return float(m.group(1)) if m else default
    except OSError:
        return default


def cell_means(H, step, cell, n):
    """The mean of the height samples falling in each cell (n x n cells of `cell` metres from the origin)."""
    rows, cols = H.shape
    cx = np.minimum(n - 1, (np.arange(cols) * step // cell).astype(np.int32))
    cy = np.minimum(n - 1, (np.arange(rows) * step // cell).astype(np.int32))
    idx = (cy[:, None] * n + cx[None, :]).ravel()
    sums = np.bincount(idx, weights=H.ravel().astype(np.float64), minlength=n * n)
    cnt = np.bincount(idx, minlength=n * n)
    out = np.where(cnt > 0, sums / np.maximum(cnt, 1), np.nan).reshape(n, n).astype(np.float32)
    if np.isnan(out).any():   # (cells past the last sample: copy the nearest row / column)
        for _ in range(4):
            bad = np.isnan(out)
            if not bad.any():
                break
            out[bad] = np.roll(out, 1, axis=0)[bad]
            bad = np.isnan(out)
            out[bad] = np.roll(out, 1, axis=1)[bad]
    return out


def flood_sea(Hc, level):
    """Cells below the water level and joined to the map's edge (four-way): the sea."""
    below = Hc < level - 0.25
    sea = np.zeros_like(below)
    sea[0, :] = below[0, :]
    sea[-1, :] = below[-1, :]
    sea[:, 0] |= below[:, 0]
    sea[:, -1] |= below[:, -1]
    while True:
        grow = sea.copy()
        grow[1:, :] |= sea[:-1, :]
        grow[:-1, :] |= sea[1:, :]
        grow[:, 1:] |= sea[:, :-1]
        grow[:, :-1] |= sea[:, 1:]
        grow &= below
        if (grow == sea).all():
            return sea
        sea = grow


def layer_trees(module, scene, cell, n):
    """Trees per km2 of the painted tree layers, sampled at each cell's centre (nearest 256 m cell)."""
    kv = {}
    for line in open(os.path.join(module, 'native_flora_stream_%s.txt' % scene), encoding='utf-8'):
        if '=' in line:
            k, v = line.split('=', 1)
            kv[k.strip()] = v.strip()
    gw, gh = (int(v) for v in kv['tree_grid'].split(','))
    node = float(kv['tree_node'])
    ox, oy = (float(v) for v in kv['tree_origin'].split(','))
    T = np.array([float(v) for v in kv['tree_km2'].split(',')], np.float32).reshape(gh, gw)
    c = (np.arange(n) + 0.5) * cell
    tx = np.clip(((c - ox) // node).astype(int), 0, gw - 1)
    ty = np.clip(((c - oy) // node).astype(int), 0, gh - 1)
    print('trees: painted layers %d x %d cells of %.0f m, %.0f .. %.0f per km2' % (gw, gh, node, T.min(), T.max()))
    return T[ty[:, None], tx[None, :]]


def placed_trees(module, scene, cell, n):
    """Trees per km2 of the hand-placed trees (battle tiles and settlements) in the flora packs."""
    cnt = np.zeros((n, n), np.float64)
    total = 0
    files = glob.glob(os.path.join(module, 'StreamPacks', '%s_flora' % scene, 'r_*.fpk'))
    for f in files:
        b = open(f, 'rb').read()
        nl = b.index(b'\n')
        head = b[:nl].split()
        if not head or head[0] != b'FPK1':
            raise SystemExit('not a flora pack: %s' % f)
        size = int(head[1])
        base = nl + 1 + size
        for ln in b[nl + 1:base].decode('utf-8', 'replace').splitlines():
            if not ln or ln.startswith('#'):
                continue
            parts = ln.split('\t')
            if len(parts) < 4:
                continue
            for part in parts[3].split(','):
                k, o, L = part.split(':')
                if k != 't':
                    continue
                t = np.frombuffer(zlib.decompress(b[base + int(o):base + int(o) + int(L)], -15), TREE_REC)
                if len(t) == 0:
                    continue
                cx = np.clip((t['p'][:, 0] // cell).astype(int), 0, n - 1)
                cy = np.clip((t['p'][:, 1] // cell).astype(int), 0, n - 1)
                np.add.at(cnt, (cy, cx), 1)
                total += len(t)
    print('trees: %d hand-placed trees in %d packs' % (total, len(files)))
    return cnt / (cell * cell / 1e6)


def road_cells(module, scene, cell, n):
    """Cells a road runs through (road_tier_<scene>.png: 25 m cells, row 0 at y = 0)."""
    from PIL import Image
    f = os.path.join(module, 'road_tier_%s.png' % scene)
    if not os.path.exists(f):
        print('roads: no %s (no lanes cleared)' % os.path.basename(f))
        return np.zeros((n, n), bool)
    R = np.asarray(Image.open(f)) > 0
    ys, xs = np.nonzero(R)
    # the raster is in map metres; a window's scene begins at its corner
    mp = os.path.join(module, 'native_scene_map_%s.txt' % scene)
    kv = dict(l.strip().split('=') for l in open(mp, encoding='utf-8') if '=' in l) if os.path.exists(mp) else {}
    ox, oy = float(kv.get('cx0', 0)), float(kv.get('cy0', 0))
    out = np.zeros((n, n), bool)
    cx = np.clip((((xs + 0.5) * 25.0 - ox) // cell).astype(int), 0, n - 1)
    cy = np.clip((((ys + 0.5) * 25.0 - oy) // cell).astype(int), 0, n - 1)
    out[cy, cx] = True
    print('roads: %d road pixels -> %d cells' % (len(xs), out.sum()))
    return out


def tree_density(module, scene, cell, n):
    trees = layer_trees(module, scene, cell, n) + placed_trees(module, scene, cell, n)
    dens = np.clip(trees / FULL_WOOD, 0.0, 1.0)
    dens[road_cells(module, scene, cell, n)] = 0.0
    return dens.astype(np.float32)


def inside_polygon(px, py, poly):
    """Even-odd rule for many points against one polygon (closed implicitly)."""
    x, y = poly[:, 0], poly[:, 1]
    x2, y2 = np.roll(x, -1), np.roll(y, -1)
    inside = np.zeros(px.shape, bool)
    for a, b, c, d in zip(x, y, x2, y2):
        cross = ((b > py) != (d > py))
        with np.errstate(divide='ignore', invalid='ignore'):
            xi = a + (py - b) * (c - a) / np.where(d - b == 0, 1e-9, d - b)
        inside ^= cross & (px < xi)
    return inside


def built_heights(module, scene, cell, n):
    """Metres of houses and walls on each cell, from the settlements' edge rings."""
    kinds = {}
    for line in open(os.path.join(module, 'native_settlements_%s.tsv' % scene), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) > 2 and not f[0].startswith('#'):
            kinds[f[0]] = f[1]
    rings = {}
    for line in open(os.path.join(module, 'hybrid_features_%s.tsv' % scene), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if f[0] == 'edge' and len(f) >= 5:
            rings.setdefault(f[1], []).append((float(f[3]), float(f[4])))
    built = np.zeros((n, n), np.float32)
    done = {}
    for sid, pts in rings.items():
        kind = kinds.get(sid)
        if kind not in HOUSES or len(pts) < 3:
            continue
        poly = np.array(pts, np.float64)
        x0, y0 = poly.min(0)
        x1, y1 = poly.max(0)
        i0, i1 = max(0, int(x0 // cell) - 1), min(n - 1, int(x1 // cell) + 1)
        j0, j1 = max(0, int(y0 // cell) - 1), min(n - 1, int(y1 // cell) + 1)
        gx, gy = np.meshgrid((np.arange(i0, i1 + 1) + 0.5) * cell, (np.arange(j0, j1 + 1) + 0.5) * cell)
        ins = inside_polygon(gx, gy, poly)
        if not ins.any():
            continue
        h = np.where(ins, HOUSES[kind], 0.0).astype(np.float32)
        if kind in WALLS:
            pad = np.pad(ins, 1, constant_values=False)
            edge = ins & ~(pad[:-2, 1:-1] & pad[2:, 1:-1] & pad[1:-1, :-2] & pad[1:-1, 2:])
            h[edge] = WALLS[kind]
        sub = built[j0:j1 + 1, i0:i1 + 1]
        np.maximum(sub, h, out=sub)
        done[kind] = done.get(kind, 0) + 1
    want = {k: sum(1 for v in kinds.values() if v == k) for k in HOUSES}
    print('built: %s (of %s settlements in the table)' % (', '.join('%s %d' % kv for kv in sorted(done.items())),
                                                            ', '.join('%s %d' % kv for kv in sorted(want.items()))))
    return built, done, want


def write(path, heights, cover, cell, base):
    n = heights.shape[0]
    q = np.clip(np.round((heights - base) / HEIGHT_SCALE), 0, 65535).astype('<u2')
    with open(path, 'wb') as f:
        f.write(struct.pack('<4siiifffff', b'CWSI', 1, n, n, float(cell), 0.0, 0.0, HEIGHT_SCALE, float(base)))
        f.write(q.tobytes(order='C'))
        f.write(cover.astype(np.uint8).tobytes(order='C'))
    return os.path.getsize(path)


def make(module, scene, cache, out_dir, cell=50.0, allow_stale=False, make_heights=False, spot=('town_V1', 'castle_V1')):
    """Writes <out_dir>/sight_<scene>.bin and prints the census; 0 if every gate passed, else 1."""
    cell = float(cell)
    H, step = load_heights(module, scene, cache, allow_stale, make_heights)
    extent = (H.shape[1] - 1) * step
    n = int(np.ceil(extent / cell))
    Hc = cell_means(H, step, cell, n)
    del H
    level = sea_level(module, scene)
    sea = flood_sea(Hc, level)
    Hc[sea] = level
    dens = tree_density(module, scene, cell, n)
    dens[sea] = 0.0
    built, done, want = built_heights(module, scene, cell, n)
    cover = np.where(built > 0, 200 + np.clip(np.round(built), 1, 55), np.round(dens * 200)).astype(np.uint8)
    base = float(np.floor(np.nanmin(Hc))) - 1.0
    out = os.path.join(out_dir, 'sight_%s.bin' % scene)
    os.makedirs(out_dir, exist_ok=True)
    size = write(out, Hc, cover, cell, base)
    # Beside it, what it was made from: sight_gate.py refuses a map older than the world's terrain.bin.
    tb = os.path.join(module, 'SceneObj', scene, 'terrain.bin')
    with open(os.path.splitext(out)[0] + '.txt', 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('terrain_stamp=%d\ncell=%g\nsize=%d x %d\nsea_level=%.2f\nfull_wood=%g\n'
                 % (int(os.path.getmtime(tb)) if os.path.exists(tb) else 0, cell, n, n, level, FULL_WOOD))

    # Census and gates.
    land = ~sea
    forest = (dens >= 0.3) & land
    print('sight map: %s, %d x %d cells of %.0f m (%.0f m), %.1f MB; heights %.1f .. %.1f m (base %.1f); sea %.1f %% at %.2f m'
          % (out, n, n, cell, n * cell, size / 1048576.0, np.nanmin(Hc), np.nanmax(Hc), base, 100.0 * sea.mean(), level))
    print('census: land %.1f %%, forest (density >= 0.3) %.1f %% of land, dense (>= 0.8) %.1f %%, mean density on land %.3f, built cells %d'
          % (100.0 * land.mean(), 100.0 * forest.sum() / max(1, land.sum()), 100.0 * ((dens >= 0.8) & land).sum() / max(1, land.sum()),
             float(dens[land].mean()) if land.any() else 0.0, int((built > 0).sum())))
    fails = []
    if np.isnan(Hc).any():
        fails.append('heights have holes')
    share = forest.sum() / max(1, land.sum())
    if not 0.01 <= share <= 0.7:
        fails.append('forest share %.1f %% outside 1-70 %%' % (100 * share))
    for k in ('town', 'castle'):
        if want.get(k, 0) and done.get(k, 0) < 0.9 * want[k]:
            fails.append('%s walls for %d of %d' % (k, done.get(k, 0), want[k]))
    if size != 36 + n * n * 3:
        fails.append('file size %d, expected %d' % (size, 36 + n * n * 3))
    for sid in spot:
        for line in open(os.path.join(module, 'native_settlements_%s.tsv' % scene), encoding='utf-8'):
            f = line.split('\t')
            if f[0] == sid:
                x, y = float(f[2]), float(f[3])
                i, j = min(n - 1, int(x // cell)), min(n - 1, int(y // cell))
                print('spot %s at (%.0f, %.0f): cell height %.1f m, cover %d' % (sid, x, y, Hc[j, i], cover[j, i]))
    if fails:
        print('GATE FAILED: ' + '; '.join(fails))
        return 1
    print('gates passed')
    return 0


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True, help='the world data module folder (holds SceneObj/<scene>, the tsv tables, StreamPacks)')
    ap.add_argument('--scene', default='cwe_naval_hyw')
    ap.add_argument('--cache', default=os.path.join(os.path.expanduser('~'), 'cwe_world_cache'), help='the builder cache with wild_H_<scene>_*_s12.npz')
    ap.add_argument('--cell', type=float, default=50.0)
    ap.add_argument('--out', default='.', help='folder for sight_<scene>.bin')
    ap.add_argument('--allow-stale', action='store_true', help='use the newest cached heights even if they do not match terrain.bin')
    ap.add_argument('--make-heights', action='store_true', help='no cached heights for this terrain.bin: read it into the cache (ship_lanes.heights; ~1-2 GB)')
    ap.add_argument('--spot', nargs='*', default=['town_V1', 'castle_V1'], help='settlement ids to print the cell at')
    a = ap.parse_args()
    sys.exit(make(a.module, a.scene, a.cache, a.out, a.cell, a.allow_stale, a.make_heights, a.spot))


if __name__ == '__main__':
    main()
