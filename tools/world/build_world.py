"""Offline world builder: campaign-map terrain export -> streamable walkable-world cells.

Input  (written in-game by F9 / TerrainExporter.cs): export/terrain_meta.txt, terrain_heights.bin, terrain_ground.bin
Output (read by the in-game streamer):
  world/world_meta.txt                 scale, cell size, resolution, cell range, base height
  world/cells/h_<cx>_<cy>.bin          float32 (res+1)^2 heights, local to the cell, row-major (y rows)
  world/cells/g_<cx>_<cy>.bin          uint8 res^2 ground layer per quad
  world/NavMeshPrefabs/cwe_<cx>_<cy>.bin  NMG9 navmesh tile per cell (face group = cell id)

Usage: python -I build_world.py <export_dir> <out_dir> [--scale 5] [--cell 128] [--res 32] [--detail 2.5]
"""
import argparse, os, struct, sys
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'navmesh'))
import nmg
import gen_tile


def read_export(d):
    meta, nodes = {}, []
    for line in open(os.path.join(d, 'terrain_meta.txt'), encoding='utf-8'):
        k, _, v = line.strip().partition('=')
        if k == 'node':
            x, y, vc, ql, mn, mx, nh, ng = v.split(',')
            nodes.append((int(x), int(y), int(vc), float(ql), int(nh), int(ng)))
        else:
            meta[k] = v
    heights = np.fromfile(os.path.join(d, 'terrain_heights.bin'), dtype='<f4')
    ground = np.fromfile(os.path.join(d, 'terrain_ground.bin'), dtype='<i2')
    ndx, ndy = map(int, meta['node_dim'].split(','))
    node_size = float(meta['node_size'])
    vc = nodes[0][2]
    assert all(n[2] == vc for n in nodes), 'mixed node resolutions not supported yet'
    quad = nodes[0][3]
    # Nodes either share their border vertex (vc-1 quads per node) or not (vc quads); infer from node_size.
    step = vc - 1 if abs((vc - 1) * quad - node_size) < abs(vc * quad - node_size) else vc
    W, H = ndx * step + 1, ndy * step + 1
    grid = np.zeros((H, W), np.float32)
    gnd = np.zeros((H, W), np.int16)
    ho = go = 0
    for (x, y, _, _, nh, ng) in nodes:
        side = int(round(nh ** 0.5))
        assert side * side == nh, 'non-square node data'
        block = heights[ho:ho + nh].reshape(side, side); ho += nh
        gblock = ground[go:go + ng].reshape(side, side) if ng == nh else None; go += ng
        ys, xs = y * step, x * step
        hh, ww = min(side, H - ys), min(side, W - xs)
        grid[ys:ys + hh, xs:xs + ww] = block[:hh, :ww]
        if gblock is not None:
            gnd[ys:ys + hh, xs:xs + ww] = gblock[:hh, :ww]
    origin = [float(v) for v in meta['scene_limits'].split(',')][:2]
    print(f'export: {ndx}x{ndy} nodes, {vc} verts/node, quad {quad:.3f} m, step {step} -> grid {W}x{H} '
          f'({(W - 1) * quad:.0f} x {(H - 1) * quad:.0f} m), heights {grid.min():.1f}..{grid.max():.1f}')
    return grid, gnd, quad, meta


def bilinear(grid, xs, ys):
    H, W = grid.shape
    xs = np.clip(xs, 0, W - 1.001); ys = np.clip(ys, 0, H - 1.001)
    x0 = xs.astype(int); y0 = ys.astype(int); tx = xs - x0; ty = ys - y0
    a = grid[y0, x0]; b = grid[y0, x0 + 1]; c = grid[y0 + 1, x0]; d = grid[y0 + 1, x0 + 1]
    return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty


def value_noise(x, y, seed):
    xi = np.floor(x).astype(np.int64); yi = np.floor(y).astype(np.int64)
    tx = x - xi; ty = y - yi
    tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty)

    def h(ix, iy):
        v = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
        v = ((v ^ (v >> 13)) * 1274126177) & 0xFFFFFFFF
        return ((v ^ (v >> 16)) & 0xFFFFFF) / float(0xFFFFFF)
    a, b, c, d = h(xi, yi), h(xi + 1, yi), h(xi, yi + 1), h(xi + 1, yi + 1)
    return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty


def detail(x, y, amp):
    out = np.zeros_like(x); f = 1 / 90.0
    for o in range(4):
        out += (value_noise(x * f, y * f, o) - 0.5) * amp
        amp *= 0.5; f *= 2.0
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('export_dir'); ap.add_argument('out_dir')
    ap.add_argument('--scale', type=float, default=5.0, help='walkable metres per campaign-map metre')
    ap.add_argument('--vscale', type=float, default=None, help='vertical scale (default: same as --scale)')
    ap.add_argument('--cell', type=float, default=128.0); ap.add_argument('--res', type=int, default=32)
    ap.add_argument('--detail', type=float, default=2.5, help='metres of added micro-relief')
    ap.add_argument('--water', type=float, default=None, help='campaign-map height below which ground is sea (no navmesh)')
    a = ap.parse_args()
    vscale = a.vscale or a.scale
    grid, gnd, quad, meta = read_export(a.export_dir)
    H, W = grid.shape
    world_w, world_h = (W - 1) * quad * a.scale, (H - 1) * quad * a.scale
    ncx, ncy = int(np.ceil(world_w / a.cell)), int(np.ceil(world_h / a.cell))
    base = float(grid.min()) * vscale
    os.makedirs(os.path.join(a.out_dir, 'cells'), exist_ok=True)
    os.makedirs(os.path.join(a.out_dir, 'NavMeshPrefabs'), exist_ok=True)
    q = a.cell / a.res
    n = a.res + 1
    li = np.arange(n) * q
    for cy in range(ncy):
        for cx in range(ncx):
            wx, wy = np.meshgrid(cx * a.cell + li, cy * a.cell + li)
            hz = bilinear(grid, wx / a.scale / quad, wy / a.scale / quad) * vscale - base + detail(wx, wy, a.detail)
            hz = hz.astype(np.float32)
            hz.tofile(os.path.join(a.out_dir, 'cells', f'h_{cx}_{cy}.bin'))
            cxq = (cx * a.cell + (np.arange(a.res) + 0.5) * q) / a.scale / quad
            cyq = (cy * a.cell + (np.arange(a.res) + 0.5) * q) / a.scale / quad
            gx, gy = np.meshgrid(np.clip(cxq.astype(int), 0, W - 1), np.clip(cyq.astype(int), 0, H - 1))
            gnd[gy, gx].astype(np.uint8).tofile(os.path.join(a.out_dir, 'cells', f'g_{cx}_{cy}.bin'))
            mapz = bilinear(grid, wx / a.scale / quad, wy / a.scale / quad)
            walk = None
            if a.water is not None:
                dry = mapz > a.water
                if not dry.any():
                    continue  # open sea: no navmesh tile
                walk = lambda i, j, dry=dry: bool(dry[j, i] and dry[j, i + 1] and dry[j + 1, i] and dry[j + 1, i + 1])
            group = 1  # vanilla convention: prefab-local id, shifted at import by ImportNavigationMeshPrefab(name, idStart)
            m = gen_tile.grid_to_navmesh(hz.ravel().tolist(), a.res, q, group, walkable=walk)
            open(os.path.join(a.out_dir, 'NavMeshPrefabs', f'cwe_{cx}_{cy}.bin'), 'wb').write(nmg.write(m))
        print(f'row {cy + 1}/{ncy}', end='\r')
    with open(os.path.join(a.out_dir, 'world_meta.txt'), 'w') as f:
        f.write(f'scale={a.scale}\nvscale={vscale}\ncell={a.cell}\nres={a.res}\ncells={ncx},{ncy}\nbase={base}\n'
                f'source_quad={quad}\nsource_scene={meta.get("scene", "")}\n')
    print(f'\nworld {world_w / 1000:.2f} x {world_h / 1000:.2f} km, {ncx}x{ncy} = {ncx * ncy} cells -> {a.out_dir}')


if __name__ == '__main__':
    main()
