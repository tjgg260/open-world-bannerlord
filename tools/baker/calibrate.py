"""The baker against native's own file, term by term (LIGHTING_OWN_BAKER.md step 3). No game run.

    python -I tools/baker/calibrate.py prepare --scene vlandia_town_e --variant "civilian level_2 " --geom <dir> --count 3000
    <PrtBake> --probes <dir>/probes.bin --out <dir>/out_<name>.bin <geom files>     (once per geometry set)
    python -I tools/baker/calibrate.py compare --geom <dir> out_lod0 out_terrain ...

prepare: picks the probes (every probe type alike, by a fixed seed), settles the terrain's orientation against the probes (each
column's lowest active probe sits just above the ground), writes terrain.bin and native.npz (native's w, T for those probes).
compare: per direction group (up, sideways, down), the error in w and, after one fitted scale per coefficient, in T. T's scale stands
for the unknown albedo, so T is judged by shape: correlation and relative RMS.
"""
import argparse
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
import native_geom  # noqa: E402
import prt_regrid  # noqa: E402
import prt_window  # noqa: E402
import tile_flora  # noqa: E402

GROUPS = (('up', [5]), ('side', [0, 1, 2, 3]), ('down', [4]))


def layer_trees(geom, scene, grid, sp):
    """The scene's tree flora layers, placed as the builder places them: the engine's density at random spots, so right on average
    and not tree by tree."""
    idx = native_geom.index(os.path.join(geom, 'tpac_index.pkl'))
    modules = native_geom.GAME
    dirs = [os.path.join(modules, m, 'SceneObj') for m in native_geom.MODULES]
    box = (0.0, 0.0, grid.shape[1] * sp, grid.shape[0] * sp)
    names, cache, out = tile_flora.variation_names(modules), {}, []
    inst = tile_flora.layer_tree_instances(scene, grid, sp, box, dirs, modules)
    for kind, var, f in inst:
        v = names.get(kind)
        mm = native_geom.meta_mesh(idx, v[var % len(v)], cache) if v else None
        if not mm:
            continue
        M = np.array(f[:12]).reshape(3, 4)[:, :3].T
        out.append((mm[max(mm)].reshape(-1, 3) @ M.T + np.array(f[12:15])).reshape(-1, 3, 3).astype(np.float32))
    t = np.concatenate(out) if out else np.zeros((0, 3, 3), np.float32)
    t.astype('<f4').tofile(os.path.join(geom, 'ltrees.bin'))
    print(f'layer trees: {len(inst)} instances, {len(t):,} triangles')


def terrain(geom, g, scene):
    z = np.load(os.path.join(geom, 'terrain_nodes.npz'))
    nodes, nx, ny, ns, v = z['nodes'], int(z['nx']), int(z['ny']), float(z['node_size']), int(z['verts'])
    s = v - 1
    sp = ns / s
    pos = g['positions']
    best = None
    for name, index in (('row', lambda x, y: y * nx + x), ('col', lambda x, y: x * ny + y)):
        for tr in (False, True):
            grid = np.zeros((ny * s + 1, nx * s + 1), np.float32)
            for y in range(ny):
                for x in range(nx):
                    a = nodes[index(x, y)]
                    grid[y * s:y * s + v, x * s:x * s + v] = a.T if tr else a
            ix = np.clip((pos[:, 0] / sp).astype(int), 0, grid.shape[1] - 1)
            iy = np.clip((pos[:, 1] / sp).astype(int), 0, grid.shape[0] - 1)
            key = ix * 100000 + iy
            order = np.argsort(pos[:, 2])
            _, first = np.unique(key[order], return_index=True)
            low = order[first]
            err = float(np.median(np.abs(pos[low, 2] - grid[iy[low], ix[low]])))
            if best is None or err < best[0]:
                best = (err, name, tr, grid)
    err, name, tr, grid = best
    print(f'terrain: nodes {name}, transposed {tr}, median |lowest probe - ground| {err:.2f} m, spacing {sp:.3f} m')
    layer_trees(geom, scene, grid, sp)
    # Every second vertex is plenty for a ray cast from probes metres above the ground, at a quarter of the memory.
    st = 2
    H, W = grid.shape
    yy, xx = np.mgrid[0:(H - 1) // st, 0:(W - 1) // st]
    def v3(x, y):
        return np.stack([x * st * sp, y * st * sp, grid[y * st, x * st]], -1)
    a, b, c, d = v3(xx, yy), v3(xx + 1, yy), v3(xx + 1, yy + 1), v3(xx, yy + 1)
    tris = np.concatenate([np.stack([a, b, c], -2).reshape(-1, 3, 3), np.stack([a, c, d], -2).reshape(-1, 3, 3)])
    tris.astype('<f4').tofile(os.path.join(geom, 'terrain.bin'))
    print(f'terrain: {len(tris):,} triangles')


def prepare(a):
    src = prt_regrid.find_scene(a.scene)
    g = prt_regrid.read(src, a.variant)
    w, t, s = prt_window.decoded(g)
    n = w.shape[0]
    print(f"{src}: {g['magic']}, dims {g['dims']}, spacing {g['spacing']}, {n} probes")
    rng = np.random.default_rng(1259)
    pick = np.sort(rng.choice(n, min(a.count, n), replace=False))
    g['positions'][pick].astype('<f4').tofile(os.path.join(a.geom, 'probes.bin'))
    np.savez(os.path.join(a.geom, 'native.npz'), w=w[pick], t=t[pick], s=s[pick], pos=g['positions'][pick])
    terrain(a.geom, g, a.scene)
    for k, name in enumerate('w up side down'.split()[1:]):
        d = GROUPS[k][1]
        print(f'native w {name}: mean {w[:, d].mean():.3f}, p5 {np.percentile(w[:, d], 5):.3f}, p95 {np.percentile(w[:, d], 95):.3f}')


def compare(a):
    z = np.load(os.path.join(a.geom, 'native.npz'))
    nw, nt = z['w'], z['t'].mean(axis=3)   # T: the three channels' mean, against albedo 1
    print(f'native: mean w up {nw[:, 5].mean():.3f}, side {nw[:, :4].mean():.3f}')
    print(f'{"set":14s} {"term":10s} {"mean ours":>9s} {"mean nat":>9s} {"bias":>7s} {"MAE":>7s} {"RMS":>7s} {"corr":>6s}')
    for name in a.sets:
        r = np.fromfile(os.path.join(a.geom, name + '.bin'), '<f4').reshape(-1, 30)
        w, t = r[:, :6], r[:, 6:].reshape(-1, 6, 4)
        for gname, d in GROUPS:
            x, y = w[:, d].ravel(), nw[:, d].ravel()
            c = np.corrcoef(x, y)[0, 1] if x.std() > 1e-6 and y.std() > 1e-6 else 0.0
            print(f'{name:14s} w {gname:8s} {x.mean():9.3f} {y.mean():9.3f} {x.mean() - y.mean():7.3f} {np.abs(x - y).mean():7.3f} {np.sqrt(((x - y) ** 2).mean()):7.3f} {c:6.3f}')
        for k, kn in enumerate(('L0', 'L1y', 'L1z', 'L1x')):
            for gname, d in GROUPS:
                x, y = t[:, d, k].ravel(), nt[:, d, k].ravel()
                sc = float((x * y).sum() / max(1e-12, (x * x).sum()))
                c = np.corrcoef(x, y)[0, 1] if x.std() > 1e-9 and y.std() > 1e-9 else 0.0
                e = sc * x - y
                print(f'{name:14s} T {kn} {gname:4s} {sc * x.mean():9.4f} {y.mean():9.4f} {e.mean():7.4f} {np.abs(e).mean():7.4f} {np.sqrt((e ** 2).mean()):7.4f} {c:6.3f}  scale {sc:.3f}, RMS / native RMS {np.sqrt((e ** 2).mean()) / max(1e-9, np.sqrt((y ** 2).mean())):.2f}')


def main():
    ap = argparse.ArgumentParser()
    sub = ap.add_subparsers(dest='cmd', required=True)
    p = sub.add_parser('prepare')
    p.add_argument('--scene', required=True); p.add_argument('--variant', default='')
    p.add_argument('--geom', required=True); p.add_argument('--count', type=int, default=3000)
    p = sub.add_parser('compare')
    p.add_argument('--geom', required=True); p.add_argument('sets', nargs='+')
    a = ap.parse_args()
    (prepare if a.cmd == 'prepare' else compare)(a)


if __name__ == '__main__':
    main()
