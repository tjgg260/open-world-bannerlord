"""The near trees per km2 of each 256 m cell, for FloraStream's flora_tree_budget (S5, 2026-10-27).

From a built world's terrain.bin and scene.xscene:
- per tree layer, the mean raw weight over each cell;
- times its cwe_near_ clones' native-density instances (PLACE_C x density^2 a km2 at full weight).
The lines (tree_grid / tree_node / tree_origin / tree_km2) go into native_flora_stream_<scene>.txt. FloraStream sums them
over a grown tree square and shrinks it until the expected trees fit the budget. A node mean (3.2 km) was too coarse:
dense woods averaged away, mid_woods' node read ~4k a km2 against ~78k in its stands. build_native_scene appends the
table after writing the world; for an older world:

  python -I tree_budget_table.py <module dir> <scene> [--append]
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'navmesh')]
import numpy as np  # noqa: E402
import ground_stats as gs  # noqa: E402

PLACE_C = 150.0
CELL = 256.0


def table(M, scene, cell=CELL):
    """(lines, summary text) of the near-tree table of a built world."""
    w = gs.read_world(M, scene)
    fk = gs.flora_kinds(w['modules'])
    per_layer = {}
    for k, L in enumerate(w['layers']):
        if not L['flora']:
            continue
        d2 = sum((m['density'] * fk.get(m['name'][len('cwe_near_'):], {}).get('dm', 1.0)) ** 2
                 for m in gs.layer_meshes(L['xml']) if m['name'].startswith('cwe_near_'))
        if d2 > 0:
            per_layer[k] = PLACE_C * d2
    ns = w['node_size']
    ncx, ncy = int(np.ceil(w['nx'] * ns / cell)), int(np.ceil(w['ny'] * ns / cell))
    tot = np.zeros((ncy, ncx), np.float64)
    cnt = np.zeros((ncy, ncx), np.float64)
    for y in range(w['ny']):
        for x in range(w['nx']):
            _, A = gs.world_node(w, x, y)
            res = A.shape[1]
            st = ns / (res - 1)
            dens = np.zeros((res, res), np.float64)
            for k, v in per_layer.items():
                dens += A[k] * v
            jj = np.clip(((x * ns + np.arange(res) * st) // cell).astype(int), 0, ncx - 1)
            ii = np.clip(((y * ns + np.arange(res) * st) // cell).astype(int), 0, ncy - 1)
            I, J = np.meshgrid(ii, jj, indexing='ij')
            np.add.at(tot, (I, J), dens)
            np.add.at(cnt, (I, J), 1.0)
    vals = tot / np.maximum(cnt, 1.0)
    lines = [f'tree_grid={ncx},{ncy}', f'tree_node={cell:.3f}', f"tree_origin={w['cx0']:.3f},{w['cy0']:.3f}",
             'tree_km2=' + ','.join(f'{v:.0f}' for v in vals.ravel())]
    return lines, (f'near-tree layers {sorted(per_layer)} (per km2 at full weight ' + ', '.join(f'{k}: {v:.0f}' for k, v in per_layer.items()) +
                   f'); {ncx} x {ncy} cells of {cell:.0f} m: max {vals.max():.0f} / km2, mean {vals.mean():.0f}')


def append(M, scene, cell=CELL):
    """The table into the module's native_flora_stream_<scene>.txt (older tree_ lines replaced); False without that file."""
    p = os.path.join(M, f'native_flora_stream_{scene}.txt')
    if not os.path.exists(p):
        return False
    lines, summary = table(M, scene, cell)
    keep = [l for l in open(p, encoding='utf-8').read().splitlines() if not re.match(r'tree_(grid|node|origin|km2)=', l)]
    with open(p, 'w', encoding='utf-8') as fh:
        fh.write('\n'.join(keep + lines) + '\n')
    print(f'flora stream: near-tree table for flora_tree_budget: {summary}')
    return True


def main():
    M, scene = sys.argv[1], sys.argv[2]
    if '--append' in sys.argv:
        append(M, scene)
        return
    lines, summary = table(M, scene)
    print(summary)
    print('\n'.join(line[:200] for line in lines))


if __name__ == '__main__':
    main()
