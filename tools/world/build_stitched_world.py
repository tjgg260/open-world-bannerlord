"""Stitched open world: every region of Calradia is filled with the battle scene vanilla assigns to it.

Inputs (all produced in-game by `run_autotest.ps1 -Mode worlddata`, see SceneHarvester.cs / TerrainExporter.cs):
  export/terrain_heights.bin + terrain_meta.txt   campaign-map heightfield (macro shape of Calradia)
  export/battle_index.bin + battle_index_meta.txt per map cell: battle scene index (+ patch coords)
  harvest/<scene>/heights.bin + summary.txt      each battle scene's terrain, sampled
  harvest/<scene>/entities.tsv                   each battle scene's entities (prefab + frame)
  SandBox/ModuleData/sp_battle_scenes.xml        scene index -> scene id (map_indices)

Height at a world point = Calradia macro height + blended local relief of the battle scene(s) owning that point.
Relief = scene height - low-passed scene height, so the scene's hills, gullies and ridges survive while the large
shape follows the real map. Regions blend over --blend metres so seams are invisible. Each region is anchored by
placing its centroid at the scene's playable centre (centre of the scene's AI navmesh area).

Outputs (into the module folder, read by CellStreamer world mode):
  world_meta.txt, cells/h_<cx>_<cy>.bin, NavMeshPrefabs/cwe_<cx>_<cy>.bin, cells/p_<cx>_<cy>.tsv (props)
  regions.tsv (region -> scene, anchor)

Usage: python -I build_stitched_world.py <module_dir> [--scale 10] [--vscale 8] [--water 0.2]

--naval: the War Sails DLC's campaign map instead (a larger, reworked map with Nordvyg and open seas): reads
export_naval/ (run_autotest.ps1 -Naval -Mode worlddata), the DLC's land battle scenes too (Nord), the DLC settlement list
at its own positions, and writes cells_naval/ + world_meta_naval.txt + regions_naval.tsv beside the base world
(build_native_scene.py --naval reads them). Heights only: the full mode's navmesh tiles and settlements.tsv are shared.
"""
import argparse, math, os, sys, collections
import xml.etree.ElementTree as ET
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
sys.path.insert(0, HERE)
import nmg, gen_tile, rnm  # noqa: E402
import settlements as stl  # noqa: E402


def box_blur(a, r):
    """Separable box blur, radius r cells, edge-clamped."""
    if r <= 0:
        return a
    out = a
    for axis in (0, 1):
        p = np.pad(out, [(r, r) if ax == axis else (0, 0) for ax in (0, 1)], mode='edge')
        c = np.cumsum(p, axis=axis, dtype=np.float64)
        c = np.concatenate([np.zeros_like(np.take(c, [0], axis=axis)), c], axis=axis)
        n = out.shape[axis]
        hi = np.take(c, np.arange(2 * r + 1, 2 * r + 1 + n), axis=axis)
        lo = np.take(c, np.arange(0, n), axis=axis)
        out = ((hi - lo) / (2 * r + 1)).astype(np.float32)
    return out


def bilinear(grid, xs, ys):
    H, W = grid.shape
    xs = np.clip(xs, 0, W - 1.001); ys = np.clip(ys, 0, H - 1.001)
    x0 = xs.astype(np.int64); y0 = ys.astype(np.int64); tx = xs - x0; ty = ys - y0
    return ((grid[y0, x0] * (1 - tx) + grid[y0, x0 + 1] * tx) * (1 - ty)
            + (grid[y0 + 1, x0] * (1 - tx) + grid[y0 + 1, x0 + 1] * tx) * ty)


def kv_file(path):
    d = {}
    for line in open(path, encoding='utf-8'):
        for part in line.strip().split(' | '):
            k, _, v = part.partition('=')
            if k:
                d[k.strip()] = v.strip()
    return d


class SceneData:
    def __init__(self, module, sid, scene_obj_dirs):
        hd = os.path.join(module, 'harvest', sid)
        s = kv_file(os.path.join(hd, 'summary.txt'))
        # heights=1001x1001 spacing=2 range=..
        dims, rest = s['heights'].split(' spacing=')
        self.nx, self.ny = map(int, dims.split('x'))
        self.spacing = float(rest.split(' ')[0])
        self.h = np.fromfile(os.path.join(hd, 'heights.bin'), dtype='<f4').reshape(self.ny, self.nx)
        self.low = box_blur(self.h, max(1, int(60 / self.spacing)))
        self.relief = self.h - self.low
        self.id = sid
        self.half = (self.nx * self.spacing / 2, self.ny * self.spacing / 2)
        # Playable centre: centre of the scene's authored navmesh, else the terrain centre.
        self.center = (self.nx * self.spacing / 2, self.ny * self.spacing / 2)
        for d in scene_obj_dirs:
            p = os.path.join(d, sid, 'navmesh.bin')
            if os.path.exists(p):
                try:
                    m = nmg.read(rnm.read(p), prefixed=False)
                    v = np.array(m.vertices, dtype=np.float32)
                    if len(v):
                        self.center = (float((v[:, 0].min() + v[:, 0].max()) / 2), float((v[:, 1].min() + v[:, 1].max()) / 2))
                        self.half = (float(v[:, 0].max() - v[:, 0].min()) / 2, float(v[:, 1].max() - v[:, 1].min()) / 2)
                except Exception as e:  # keep the terrain centre
                    print('navmesh read failed', sid, e)
                break
        self.entities = []
        ep = os.path.join(hd, 'entities.tsv')
        if os.path.exists(ep):
            lines = open(ep, encoding='utf-8').read().splitlines()
            head = lines[0].split('\t')
            for line in lines[1:]:
                f = dict(zip(head, line.split('\t')))
                if f.get('parent_is_root') == '1' and f.get('prefab'):
                    self.entities.append(f)

    def sample_clamped(self, arr, sx, sy):
        """Bilinear sample in scene metres, clamped to the scene (battle tiles only sample their playable area)."""
        return bilinear(arr, sx / self.spacing, sy / self.spacing)

    def sample(self, arr, sx, sy):
        """Bilinear sample in scene metres; coordinates past the scene edge are mirrored back in, so regions larger
        than their battle scene continue with plausible, seamless terrain instead of smeared edge rows."""
        def reflect(u, size):
            period = 2.0 * (size - 1)
            u = np.mod(u, period)
            return np.where(u > size - 1, period - u, u)
        return bilinear(arr, reflect(sx / self.spacing, self.nx), reflect(sy / self.spacing, self.ny))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('--scale', type=float, default=10.0)
    ap.add_argument('--vscale', type=float, default=8.0)
    ap.add_argument('--water', type=float, default=0.2)
    ap.add_argument('--cell', type=float, default=128.0)
    ap.add_argument('--res', type=int, default=32)
    ap.add_argument('--blend', type=float, default=48.0, help='metres over which neighbouring regions blend')
    ap.add_argument('--relief', type=float, default=1.0, help='multiplier on battle-scene local relief')
    ap.add_argument('--settlements', default='all', help="'all', 'none', or comma-separated settlement ids")
    ap.add_argument('--settlement-blend', type=float, default=60.0)
    ap.add_argument('--heights-only', action='store_true', help='only write cells/h_*.bin (input for build_native_scene.py)')
    ap.add_argument('--window', default=None, help='x0,y0,size in world metres: only the cells inside (a pilot region)')
    ap.add_argument('--naval', action='store_true', help="the War Sails DLC's campaign map (see above); needs --heights-only")
    ap.add_argument('--tiles', action='store_true', help='fill each region with many rotated copies of its battle '
                    'scene (its playable area only) instead of one mirrored copy; writes battle_tiles.tsv')
    ap.add_argument('--tile-spacing', type=float, default=600.0, help='distance between battle tile centres, m')
    ap.add_argument('--tiles-only', action='store_true', help='only write the battle tiles file (--tiles over --window or '
                    'the whole map), nothing else: native ground (build_native_scene.py) paints from it')
    ap.add_argument('--tiles-file', default=None, help='name of the battle tiles file (default battle_tiles[_naval].tsv)')
    ap.add_argument('--tile-spread', type=float, default=None, help='each tile samples its scene around a fixed random '
                    'point of the playable area, this many metres inside its edge (default: the playable centre)')
    ap.add_argument('--cells-dir', default=None, help='heights folder in the module folder (default cells[_naval]); its meta '
                    'file is then world_meta_<dir>.txt (build_native_scene.py --cells-dir reads both)')
    a = ap.parse_args()
    if a.tiles_only:
        a.tiles = True
    if a.naval and not a.heights_only and not a.tiles_only:
        ap.error('--naval writes heights only (cells_naval/); the full mode would overwrite the base world\'s navmesh tiles')
    M = a.module_dir
    export = 'export_naval' if a.naval else 'export'
    cells_dir = a.cells_dir or ('cells_naval' if a.naval else 'cells')
    suffix = '_naval' if a.naval else ''
    game_modules = os.path.dirname(os.path.abspath(M))
    scene_obj_dirs = [os.path.join(game_modules, m, 'SceneObj') for m in ('SandBoxCore', 'SandBox', 'Native', 'NavalDLC')]

    # Macro terrain.
    meta = {}
    for line in open(os.path.join(M, export, 'terrain_meta.txt')):
        k, _, v = line.strip().partition('=')
        meta[k] = v
    vc = int(meta['node'].split(',')[2]); mq = float(meta['node'].split(',')[3])
    macro = np.fromfile(os.path.join(M, export, 'terrain_heights.bin'), dtype='<f4').reshape(vc, vc)
    map_size = (vc - 1) * mq
    world = map_size * a.scale
    base = float(macro.min()) * a.vscale

    # Battle scene regions.
    bmeta = dict(l.strip().split('=') for l in open(os.path.join(M, export, 'battle_index_meta.txt')) if '=' in l)
    bw, bh = int(bmeta['width']), int(bmeta['height'])
    bidx = np.fromfile(os.path.join(M, export, 'battle_index.bin'), dtype=np.uint8).reshape(bh, bw, 2)[..., 0]
    index_to_scene = {}
    # The DLC adds its land battle scenes (Nord); its naval ones (open sea, coastal, river) share indices with land
    # scenes and are for fighting on water, not for the land's relief.
    for m in ('SandBox', 'NavalDLC') if a.naval else ('SandBox',):
        for s in ET.parse(os.path.join(game_modules, m, 'ModuleData', 'sp_battle_scenes.xml')).getroot().iter('Scene'):
            if s.get('is_naval') == 'true':
                continue
            for k in (s.get('map_indices') or '').replace(' ', '').split(','):
                if k:
                    index_to_scene[int(k)] = s.get('id')
    scenes = {}
    for k, sid in index_to_scene.items():
        if sid not in scenes and os.path.exists(os.path.join(M, 'harvest', sid, 'heights.bin')):
            scenes[sid] = SceneData(M, sid, scene_obj_dirs)
    print(f'map {map_size:.0f} m -> world {world / 1000:.2f} km; {len(scenes)} harvested battle scenes; index map {bw}x{bh}')

    # Region grid at world resolution `rg` metres.
    rg = 8.0
    n_r = int(np.ceil(world / rg)) + 1
    gx = np.arange(n_r) * rg
    rx = np.clip((gx / a.scale / map_size * bw).astype(np.int64), 0, bw - 1)
    ry = np.clip((gx / a.scale / map_size * bh).astype(np.int64), 0, bh - 1)
    region_idx = bidx[ry][:, rx]                                       # [y, x]
    region_scene = np.vectorize(lambda i: index_to_scene.get(int(i), ''), otypes=[object])(region_idx)
    present = collections.Counter(region_scene.ravel().tolist())
    # Anchor per scene (scenes can own several regions; one anchor per scene keeps its content continuous).
    anchors = {}
    yy, xx = np.mgrid[0:n_r, 0:n_r]
    for sid in scenes:
        mask = region_scene == sid
        if mask.any():
            anchors[sid] = (float(xx[mask].mean() * rg), float(yy[mask].mean() * rg))
    with open(os.path.join(M, f'regions{suffix}.tsv' if not (a.tiles_only or a.cells_dir) else os.devnull), 'w') as f:
        f.write('scene\tcells\tanchor_x\tanchor_y\tscene_center_x\tscene_center_y\n')
        for sid, (ax, ay) in sorted(anchors.items()):
            f.write(f'{sid}\t{present[sid]}\t{ax:.0f}\t{ay:.0f}\t{scenes[sid].center[0]:.0f}\t{scenes[sid].center[1]:.0f}\n')
    blur_r = max(1, int(a.blend / rg))
    # Region masks for the anchored (non-tile) relief only: ~170 MB each at whole-map size, so never built for tiles.
    soft = {} if a.tiles else {sid: box_blur((region_scene == sid).astype(np.float32), blur_r) for sid in anchors}
    print(f'{len(anchors)} scenes placed; blending over {a.blend} m')
    tiles, tile_hash = [], collections.defaultdict(list)
    if a.tiles:
        # Battle tiles: a jittered hex grid; each tile takes the scene of the region under it, turned to a random angle.
        rng = np.random.default_rng(1)
        D = a.tile_spacing
        wx0, wy0, wsz = ([float(v) for v in a.window.split(',')] if a.window else (0.0, 0.0, world))
        rows_ = int((wsz + 4 * D) / (D * 0.866)) + 1
        cols_ = int((wsz + 4 * D) / D) + 1
        for r_ in range(rows_):
            for c_ in range(cols_):
                tx = wx0 - 2 * D + c_ * D + (D / 2 if r_ % 2 else 0) + rng.uniform(-0.2, 0.2) * D
                ty = wy0 - 2 * D + r_ * D * 0.866 + rng.uniform(-0.2, 0.2) * D
                ang = float(rng.uniform(0, 2 * np.pi))
                if not (0 <= tx < world and 0 <= ty < world):
                    continue
                sid = region_scene[min(n_r - 1, int(ty / rg)), min(n_r - 1, int(tx / rg))]
                if sid not in scenes:
                    continue
                tiles.append((tx, ty, ang, sid))
                tile_hash[(int(tx // D), int(ty // D))].append(len(tiles) - 1)
        # Where in its scene each tile samples (heights, ground and props alike): the playable centre, or with
        # --tile-spread a fixed random point of the playable area (keeping that border): a tile's Voronoi cell is only
        # ~350 m across, so centre-only tiles would give a whole region the look of its scene's middle, repeated.
        rng2 = np.random.default_rng(2)
        centres = []
        for tx, ty, ang, sid in tiles:
            s_ = scenes[sid]
            ox, oy = rng2.uniform(-1, 1), rng2.uniform(-1, 1)
            if a.tile_spread is None:
                centres.append(s_.center)
            else:
                centres.append((s_.center[0] + ox * max(0.0, s_.half[0] - a.tile_spread),
                                s_.center[1] + oy * max(0.0, s_.half[1] - a.tile_spread)))
        tiles = [t + (c,) for t, c in zip(tiles, centres)]
        with open(os.path.join(M, a.tiles_file or f'battle_tiles{suffix}.tsv'), 'w') as f:
            for tx, ty, ang, sid, c in tiles:
                s_ = scenes[sid]
                f.write('\t'.join([f'{tx:.1f}', f'{ty:.1f}', f'{ang:.5f}', sid, f'{c[0]:.1f}',
                                   f'{c[1]:.1f}', f'{min(s_.half):.1f}']) + '\n')
        print(f'battle tiles: {len(tiles)} copies of {len(set(t[3] for t in tiles))} scenes, {D:.0f} m apart, each turned at random')
        if a.tiles_only:
            return
    only = None if a.settlements == 'all' else {x for x in a.settlements.split(',') if x}
    towns = [] if a.settlements == 'none' else stl.load(game_modules, M, a.scale, scene_obj_dirs, nmg, rnm, only,
                                                        naval=a.naval, naval_positions='dlc')
    if not a.naval:   # the naval world (heights only) leaves the base world's navmesh pieces alone
        for f in os.listdir(os.path.join(M, 'NavMeshPrefabs')):
            if f.startswith('cwe_s_'):
                os.remove(os.path.join(M, 'NavMeshPrefabs', f))
    print(f'{len(towns)} settlements with harvested scenes: ' +
          ', '.join(f'{t.id}({t.scene}, r={t.radius:.0f}m, rot={math.degrees(t.theta):.0f})' for t in towns[:12]))

    # Cells.
    q = a.cell / a.res; n = a.res + 1
    ncx = ncy = int(np.ceil(world / a.cell))
    os.makedirs(os.path.join(M, cells_dir), exist_ok=True)
    os.makedirs(os.path.join(M, 'NavMeshPrefabs'), exist_ok=True)
    if not a.naval:
        for f in os.listdir(os.path.join(M, 'NavMeshPrefabs')):
            if f.startswith('cwe_') and f[4].isdigit():
                os.remove(os.path.join(M, 'NavMeshPrefabs', f))
    li = np.arange(n) * q
    props_total = 0
    win = [float(v) for v in a.window.split(',')] if a.window else None
    for cy in range(ncy):
        for cx in range(ncx):
            if win and not (win[0] - a.cell <= cx * a.cell <= win[0] + win[2] and win[1] - a.cell <= cy * a.cell <= win[1] + win[2]):
                continue
            wx, wy = np.meshgrid(cx * a.cell + li, cy * a.cell + li)
            mapz = bilinear(macro, wx / a.scale / mq, wy / a.scale / mq)
            hz = mapz * a.vscale - base
            num = np.zeros_like(hz); den = np.zeros_like(hz)
            if tiles:
                D = a.tile_spacing
                hx0, hy0 = int(cx * a.cell // D), int(cy * a.cell // D)
                for k in {k for dx in range(-2, 3) for dy in range(-2, 3) for k in tile_hash.get((hx0 + dx, hy0 + dy), [])}:
                    tx, ty, ang, sid, cen = tiles[k]
                    s = scenes[sid]
                    d2 = ((wx - tx) ** 2 + (wy - ty) ** 2) / (D * D)
                    w = np.exp(-12.0 * d2)   # nearest tile dominates; neighbours blend only near the midpoint
                    if not (w > 1e-4).any():
                        continue
                    c_, s_ = math.cos(-ang), math.sin(-ang)
                    lx, ly = wx - tx, wy - ty
                    sx = cen[0] + c_ * lx - s_ * ly; sy = cen[1] + s_ * lx + c_ * ly
                    num += w * s.sample_clamped(s.relief, sx, sy)
                    den += w
            for sid, s in ([] if tiles else scenes.items()):
                if sid not in soft:
                    continue
                w = bilinear(soft[sid], wx / rg, wy / rg)
                if not (w > 1e-3).any():
                    continue
                ax, ay = anchors[sid]
                sx = s.center[0] + (wx - ax); sy = s.center[1] + (wy - ay)
                num += w * s.sample(s.relief, sx, sy)
                den += w
            land = mapz > a.water
            hz = (hz + np.where((den > 1e-3) & land, num / np.maximum(den, 1e-3), 0.0) * a.relief).astype(np.float32)
            core = stl.apply_terrain(towns, wx, wy, hz, a.settlement_blend) if towns else np.zeros(hz.shape, bool)
            hz.tofile(os.path.join(M, cells_dir, f'h_{cx}_{cy}.bin'))
            if a.heights_only:
                continue

            # Props: root prefab entities of the dominant scene that fall inside this cell.
            lines = []
            c0x, c0y = cx * a.cell, cy * a.cell
            ix0, iy0 = int(c0x / rg), int(c0y / rg)
            ix1, iy1 = min(n_r - 1, int((c0x + a.cell) / rg)), min(n_r - 1, int((c0y + a.cell) / rg))
            owners = set(region_scene[iy0:iy1 + 1, ix0:ix1 + 1].ravel().tolist()) - {''}
            for sid in owners:
                if sid not in anchors:
                    continue
                s = scenes[sid]; ax, ay = anchors[sid]
                for e in s.entities:
                    ex = float(e['ox']) - s.center[0] + ax; ey = float(e['oy']) - s.center[1] + ay
                    if not (c0x <= ex < c0x + a.cell and c0y <= ey < c0y + a.cell):
                        continue
                    gi, gj = min(n_r - 1, int(ex / rg)), min(n_r - 1, int(ey / rg))
                    if any(math.hypot(ex - t.world[0], ey - t.world[1]) < t.radius + a.settlement_blend for t in towns):
                        continue
                    if region_scene[gj, gi] != sid or bilinear(soft[sid], np.array([ex / rg]), np.array([ey / rg]))[0] < 0.6:
                        continue
                    if bilinear(macro, np.array([ex / a.scale / mq]), np.array([ey / a.scale / mq]))[0] <= a.water:
                        continue
                    above = float(e['oz']) - float(s.sample(s.h, np.array([float(e['ox'])]), np.array([float(e['oy'])]))[0])
                    lx, ly = ex - c0x, ey - c0y
                    gz = float(bilinear(hz, np.array([lx / q]), np.array([ly / q]))[0])
                    lines.append('\t'.join(['prefab', e['prefab'], f'{ex:.3f}', f'{ey:.3f}', f'{gz + above:.3f}',
                                            e['sx'], e['sy'], e['sz'], e['fx'], e['fy'], e['fz'], e['ux'], e['uy'], e['uz'], '']))
            for t in towns:
                if math.hypot(c0x + a.cell / 2 - t.world[0], c0y + a.cell / 2 - t.world[1]) < t.radius + a.cell:
                    lines.extend(stl.entity_rows(t, c0x, c0y, a.cell))
            if lines:
                with open(os.path.join(M, 'cells', f'p_{cx}_{cy}.tsv'), 'w') as f:
                    f.write('\n'.join(lines) + '\n')
                props_total += len(lines)
            elif os.path.exists(os.path.join(M, 'cells', f'p_{cx}_{cy}.tsv')):
                os.remove(os.path.join(M, 'cells', f'p_{cx}_{cy}.tsv'))

            dry = mapz > a.water
            okv = dry & ~core
            quad_ok = (okv[:-1, :-1] & okv[:-1, 1:] & okv[1:, :-1] & okv[1:, 1:]).astype(np.uint8)
            quad_ok.tofile(os.path.join(M, 'cells', f'w_{cx}_{cy}.bin'))   # per-quad walkability for pooled navmesh tiles
            if dry.any():
                ok = dry & ~core
                walk = lambda i, j, ok=ok: bool(ok[j, i] and ok[j, i + 1] and ok[j + 1, i] and ok[j + 1, i + 1])
                m = gen_tile.grid_to_navmesh(hz.ravel().tolist(), a.res, q, 1, walkable=walk, border_group=2)
                open(os.path.join(M, 'NavMeshPrefabs', f'cwe_{cx}_{cy}.bin'), 'wb').write(nmg.write(m))
        print(f'row {cy + 1}/{ncy}', end='\r')
    if a.naval:
        meta_name = f'world_meta{suffix}.txt' if not a.cells_dir else f'world_meta_{a.cells_dir}.txt'
        with open(os.path.join(M, meta_name), 'w') as f:
            f.write(f'scale={a.scale}\nvscale={a.vscale}\ncell={a.cell}\nres={a.res}\ncells={ncx},{ncy}\nbase={base}\n'
                    f'source_quad={mq}\nsource_scene=stitched_battle_scenes\nwater={a.water}\n')
        print(f'\nheights of the stitched world {world / 1000:.2f} km -> {cells_dir}/, {meta_name}')
        return
    # Shared full-grid tile for the streamer's navmesh pool (NavPool.cs): flat, every quad present, outer ring = group 2.
    pool = gen_tile.grid_to_navmesh([0.0] * (n * n), a.res, q, 1, border_group=2)
    open(os.path.join(M, 'NavMeshPrefabs', 'cwe_pool_tile.bin'), 'wb').write(nmg.write(pool))
    with open(os.path.join(M, 'settlements.tsv'), 'w') as f:
        f.write('id\tname\tkind\tscene\tworld_x\tworld_y\tradius\trotation_deg\tnav_prefab\tfaces\tgate_x\tgate_y\tnav_tiles\n')
        for t in towns:
            if t.nav is None:
                continue
            name = f'cwe_s_{t.id}'
            tiles = stl.navmesh_tiles(t, nmg)
            for suffix, data, _ in tiles:
                open(os.path.join(M, 'NavMeshPrefabs', f'{name}_{suffix}.bin'), 'wb').write(data)
            f.write(f'{t.id}\t{t.name}\t{t.kind}\t{t.scene}\t{t.world[0]:.2f}\t{t.world[1]:.2f}\t{t.radius:.1f}\t'
                    f'{math.degrees(t.theta):.2f}\t{name}\t{sum(n for _, _, n in tiles)}\t{t.gate_world[0]:.2f}\t{t.gate_world[1]:.2f}\t'
                    + ';'.join(s for s, _, _ in tiles) + '\n')
    with open(os.path.join(M, 'world_meta.txt'), 'w') as f:
        f.write(f'scale={a.scale}\nvscale={a.vscale}\ncell={a.cell}\nres={a.res}\ncells={ncx},{ncy}\nbase={base}\n'
                f'source_quad={mq}\nsource_scene=stitched_battle_scenes\n')
    print(f'\nstitched world {world / 1000:.2f} km, {ncx}x{ncy} cells, {len(anchors)} battle scenes, {props_total} props')


if __name__ == '__main__':
    main()
