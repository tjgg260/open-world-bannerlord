"""R1 (whole-map land run, S5 12-05): run land_growth.py on a coarser grid than the builder's and bring the run back onto it.

The land run works on its plan dump's own grid. On the whole map at the builder's 12.72 m (4096 x 4096) it would need ~40 GB
(Sargot's 769 x 769 window: 1.9 GB peak, ~2.5 KB a cell). The builder accepts only a run on its own grid (land_growth_build.load:
origin, sp and the land use's shape), so:

    python -I land_growth_coarse.py dump <plan_dump.pkl> <coarse.pkl> <k>
        the plan dump with its grids (H: block mean, lock: block max) k x k coarser and sp x k; everything else is in metres
    python -I land_growth_coarse.py up <coarse_run_dir> <plan_dump.pkl> <out_run_dir>
        the coarse run's grids (land use, crop, land use history) back onto the dump's grid -- each fine cell takes its coarse cell
        moved by a smooth noise of up to half a coarse cell, so class edges curve instead of stairing -- land_growth_landuse.json's
        sp set to the dump's; every other file copied as it is (tables, paths, furlongs and ways are in metres; the traffic grids
        and the ledger's parish raster carry their own sp and origin)
"""
import json
import os
import pickle
import shutil
import sys

import numpy as np

GRIDS = ('land_growth_landuse.npy', 'land_growth_crop.npy', 'landuse_history.npy')


def coarse_dump(src, dst, k):
    d = pickle.load(open(src, 'rb'))
    H = np.asarray(d['H'], np.float64)
    n0, n1 = (H.shape[0] // k) * k, (H.shape[1] // k) * k
    out = dict(d)
    out['H'] = H[:n0, :n1].reshape(n0 // k, k, n1 // k, k).mean(axis=(1, 3)).astype(np.float32)
    lock = d.get('lock')
    if lock is not None and np.ndim(lock) == 2:
        L = np.asarray(lock, bool)[:n0, :n1]
        out['lock'] = L.reshape(n0 // k, k, n1 // k, k).max(axis=(1, 3))
    out['sp'] = float(d['sp']) * k
    out['coarse'] = dict(k=k, fine_shape=list(H.shape), fine_sp=float(d['sp']))
    with open(dst, 'wb') as fh:
        pickle.dump(out, fh, protocol=4)
    print(f'coarse dump: {H.shape} at {float(d["sp"]):g} m -> {out["H"].shape} at {out["sp"]:g} m (k {k}) -> {dst}')


JITTER = 0.5        # of a coarse cell: how far a fine cell's pick wanders (the user 12-05, "beautiful and seamless": no staircase)
JITTER_WAVE = 2.0   # coarse cells: the wander's wavelength, so an edge bends in curves, not per-cell noise


def _smooth_noise(shape, wave, seed):
    """-1..1, smooth at about `wave` fine cells (value noise: a coarse random lattice, bilinear)."""
    rng = np.random.default_rng(seed)
    g0, g1 = int(np.ceil(shape[0] / wave)) + 2, int(np.ceil(shape[1] / wave)) + 2
    L = rng.uniform(-1.0, 1.0, (g0, g1))
    y = np.arange(shape[0]) / wave
    x = np.arange(shape[1]) / wave
    y0, x0 = np.floor(y).astype(int), np.floor(x).astype(int)
    fy, fx = (y - y0)[:, None], (x - x0)[None, :]
    fy, fx = fy * fy * (3 - 2 * fy), fx * fx * (3 - 2 * fx)
    a, b = L[y0][:, x0], L[y0][:, x0 + 1]
    c, d = L[y0 + 1][:, x0], L[y0 + 1][:, x0 + 1]
    return ((a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy).astype(np.float32)


def pick(fine_shape, k, coarse_shape, jitter=JITTER, seed=1205):
    """For each fine cell, the coarse cell it takes: its own block's, moved by a smooth noise of up to `jitter` coarse cells, so
    class edges wander (no 38 m staircase) and stay within half a coarse cell of where the run put them. One pick for every grid,
    so land use, crop and history agree cell for cell."""
    i = (np.arange(fine_shape[0]) + 0.5) / k - 0.5
    j = (np.arange(fine_shape[1]) + 0.5) / k - 0.5
    dy = _smooth_noise(fine_shape, JITTER_WAVE * k, seed) * jitter
    dx = _smooth_noise(fine_shape, JITTER_WAVE * k, seed + 1) * jitter
    ii = np.clip(np.rint(i[:, None] + dy), 0, coarse_shape[0] - 1).astype(np.int32)
    jj = np.clip(np.rint(j[None, :] + dx), 0, coarse_shape[1] - 1).astype(np.int32)
    return ii, jj


def upsample(a, fine_shape, k, ij=None):
    """The coarse grid on the fine one: through `ij` (pick()) when given, else the plain nearest block (fine (i, j) -> coarse
    (i // k, j // k), clipped at the far edges)."""
    if ij is not None:
        return a[..., ij[0], ij[1]]
    ii = np.minimum(np.arange(fine_shape[0]) // k, a.shape[-2] - 1)
    jj = np.minimum(np.arange(fine_shape[1]) // k, a.shape[-1] - 1)
    return a[..., ii[:, None], jj[None, :]]


def up(run, fine_dump, out):
    d = pickle.load(open(fine_dump, 'rb'))
    fine_shape, fine_sp = tuple(np.shape(d['H'])), float(d['sp'])
    meta = json.load(open(os.path.join(run, 'land_growth_landuse.json'), encoding='utf-8'))
    k = int(round(float(meta['sp']) / fine_sp))
    if abs(k * fine_sp - float(meta['sp'])) > 1e-3 or k < 1:
        raise SystemExit(f'the run is at {meta["sp"]} m, not a whole multiple of the dump\'s {fine_sp} m')
    if os.path.exists(out):
        shutil.rmtree(out)
    shutil.copytree(run, out)
    ij = None
    for fn in GRIDS:
        p = os.path.join(run, fn)
        if os.path.exists(p):
            a = np.load(p)
            if ij is None and k > 1:
                ij = pick(fine_shape, k, a.shape[-2:])
            b = upsample(a, fine_shape, k, ij)
            np.save(os.path.join(out, fn), b)
            print(f'{fn}: {a.shape} -> {b.shape}')
    meta['sp'] = fine_sp
    meta['coarse_k'] = k
    json.dump(meta, open(os.path.join(out, 'land_growth_landuse.json'), 'w', encoding='utf-8'))
    print(f'coarse run (k {k}) on the builder grid {fine_shape} at {fine_sp:g} m -> {out}')


if __name__ == '__main__':
    if len(sys.argv) >= 5 and sys.argv[1] == 'dump':
        coarse_dump(sys.argv[2], sys.argv[3], int(sys.argv[4]))
    elif len(sys.argv) >= 5 and sys.argv[1] == 'up':
        up(sys.argv[2], sys.argv[3], sys.argv[4])
    else:
        print(__doc__)
        sys.exit(2)
