"""Oddity check: painter flora standing in water the game draws.

  python -I flora_fine_water.py <module dir> <scene> [--max-wild N] [--max-town N]

The painter tests the coarse ground; the game draws the fine heights (fine_ways cuts channels lower). Per node (ground_stats.world_node:
coarse heights + slot weights; the gate's visibility / placed / flora_maps): texels the painter called land (coarse h >= sea + 0.3 - 1,
the gate's sea) whose FINE ground is under the sea surface and which place flora (small or trees); split wild / settlement ground (the
gate's discs, radius + 120 m). Verdict: "flora over fine water: wild W texels, settlement S texels"; exit 1 if W > --max-wild (default
200) or S > --max-town (default 1000). Build 70 (texels placing any flora): wild 15,544 (2,513 of them trees), settlement 13,752.
--paint-fine-land should take wild to about 0, --towns-sea-wipe the settlement ground (S1's town_sea_flora counts the same kind)."""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
sys.path.insert(0, HERE)
from fine_util import sea_level  # noqa: E402


def run(M, scene, max_wild=200, max_town=1000, out=print, max_trees=None):
    import ground_stats as gs
    w = gs.read_world(M, scene)
    water = sea_level(M, scene)
    layers = w['layers']
    fk = gs.flora_kinds(w['modules'])
    fl = [L['flora'] for L in layers]
    vecs = [gs.mesh_vector(gs.layer_meshes(L['xml']), fk, gs.DECOR) for L in layers]
    fd = os.path.join(M, f'terrain_fine_{scene}')
    meta = dict(l.split(' ', 1) for l in open(os.path.join(fd, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
    FV, FMIN, FMAX = int(meta['V']), float(meta['hmin']), float(meta['hmax'])
    towns = []
    for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        t = l.rstrip('\n').split('\t')
        try:
            towns.append((t[0], float(t[2]), float(t[3]), float(t[6]) if len(t) > 6 else 130.0))
        except (ValueError, IndexError):
            pass
    T = np.array([(x, y, r) for _, x, y, r in towns]) if towns else np.zeros((0, 3))
    tot = dict(wild=0, wild_tree=0, town=0, town_tree=0, land_in_water=0)
    patches = []
    for y in range(w['ny']):
        for x in range(w['nx']):
            fp = os.path.join(fd, f'{x}_{y}.u16')
            if not os.path.exists(fp):
                continue
            h, A = gs.world_node(w, x, y)
            res = h.shape[0]
            land = h >= w['sea'] - 1.0
            if not land.any():
                continue
            fa = np.memmap(fp, dtype='<u2', mode='r', shape=(FV, FV))
            ix = np.round(np.linspace(0, FV - 1, res)).astype(int)
            fine = FMIN + fa[np.ix_(ix, ix)].T.astype(np.float32) / 65535.0 * (FMAX - FMIN)
            wetf = land & (fine < water)
            if not wetf.any():
                continue
            tot['land_in_water'] += int(wetf.sum())
            V = gs.visibility(fl, A[:len(layers)])
            fm = gs.flora_maps(vecs, gs.placed(layers, A, V))
            sm, tr = (fm['small'] > 0.5) & wetf, (fm['tree'] > 0.5) & wetf
            anyf = sm | tr
            if not anyf.any():
                continue
            step = w['node_size'] / (res - 1)
            xs = w['cx0'] + x * w['node_size'] + np.arange(res) * step
            ys = w['cy0'] + y * w['node_size'] + np.arange(res) * step
            X, Y = np.meshgrid(xs, ys)
            town = np.zeros((res, res), bool)
            for tx, ty, r in T:
                if abs(tx - xs.mean()) < w['node_size'] / 2 + r + 150 and abs(ty - ys.mean()) < w['node_size'] / 2 + r + 150:
                    town |= np.hypot(X - tx, Y - ty) <= r + 120.0
            tot['wild'] += int((anyf & ~town).sum()); tot['wild_tree'] += int((tr & ~town).sum())
            tot['town'] += int((anyf & town).sum()); tot['town_tree'] += int((tr & town).sum())
            if anyf.sum() > 50 and len(T):
                cx, cy = float(X[anyf].mean()), float(Y[anyf].mean())
                k = int(np.argmin(np.hypot(T[:, 0] - cx, T[:, 1] - cy)))
                patches.append((int(anyf.sum()), x, y, cx, cy, towns[k][0], float(math.hypot(T[k, 0] - cx, T[k, 1] - cy)), int((anyf & ~town).sum())))
    for n, x, y, cx, cy, sid, d, wild in sorted(patches, reverse=True)[:10]:
        out(f'  node ({x},{y}): {n} texels ({wild} wild) round ({cx:.0f},{cy:.0f}); nearest {sid} {d:.0f} m')
    out(f'land texels drawn under water: {tot["land_in_water"]}')
    out(f'flora over fine water: wild {tot["wild"]} texels ({tot["wild_tree"]} trees), settlement {tot["town"]} texels ({tot["town_tree"]} trees) '
        f'(want under {max_wild} / {max_town})')
    if max_trees is not None:   # (audit 11-27 (b): trees in water, a gate at zero -- --flora-fine-dry's own measure)
        out(f'trees over fine water: {tot["wild_tree"] + tot["town_tree"]} texels (want at most {max_trees})')
    return tot['wild'] > max_wild or tot['town'] > max_town or (max_trees is not None and tot['wild_tree'] + tot['town_tree'] > max_trees)


if __name__ == '__main__':
    a = sys.argv[1:]
    mw = int(a[a.index('--max-wild') + 1]) if '--max-wild' in a else 200
    mt = int(a[a.index('--max-town') + 1]) if '--max-town' in a else 1000
    mtr = int(a[a.index('--max-trees') + 1]) if '--max-trees' in a else None
    sys.exit(1 if run(a[0], a[1], mw, mt, max_trees=mtr) else 0)
