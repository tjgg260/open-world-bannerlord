"""The reader's score (R-132 M1 done-when d): the mesh library against the game's own vertex dumps (MeshExport: support_meshes/*.tsv,
"x y z" per line in the meta mesh's frame; the 7 rock dumps in cwe_fb2/shapes/rock_dumps). A dump vertex counts as read when a
library vertex of the same meta mesh (any lod) lies within 1 mm. Per dump: vertices, share read, worst distance; mismatches listed.
python -I score_reader.py [--out score.tsv]"""
import glob
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kit  # noqa: E402

DIRS = [os.path.join(kit.GAME, 'CalradiaWorldEngineHybrid', 'support_meshes'), r'C:\Users\tjgg2\cwe_fb2\shapes\rock_dumps']
TOL = 0.001


def all_vertices(lib, meta):
    e = lib.meta.get(meta)
    if not e or e.get('missing'):
        return None
    T = lib._tris()
    parts = [np.asarray(T[s:s + c]).reshape(-1, 3) for _, (lod, s, c) in e['meshes'].items()]
    return np.concatenate(parts).astype(np.float64) if parts else None


def nearest(a, b, q=0.0005):
    """Per point of a: 0 when a point of b lies in its 0.5 mm cell or a neighbouring one (so within 1.5 mm at worst, 0.5 mm at
    best: the 1 mm test's grain), else inf. Vectorised: integer keys and set membership."""
    def key(p):
        k = np.round(p / q).astype(np.int64) + (1 << 20)
        return (k[:, 0] << 42) | (k[:, 1] << 21) | k[:, 2]
    kb = np.unique(key(b))
    ka = np.round(a / q).astype(np.int64) + (1 << 20)
    hit = np.zeros(len(a), bool)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for dz in (-1, 0, 1):
                kk = ((ka[:, 0] + dx) << 42) | ((ka[:, 1] + dy) << 21) | (ka[:, 2] + dz)
                hit |= np.isin(kk, kb)
    return np.where(hit, 0.0, np.inf)


def main():
    out = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else os.path.join(kit.CACHE, 'm1', 'reader_score.tsv')
    lib = kit.Library()
    files = [f for d in DIRS for f in sorted(glob.glob(os.path.join(d, '*.tsv')))]
    need = [os.path.splitext(os.path.basename(f))[0] for f in files]
    lib.extract(need, log=print)
    rows = []
    for f in files:
        meta = os.path.splitext(os.path.basename(f))[0]
        try:
            D = np.loadtxt(f, ndmin=2)[:, :3]
        except Exception as e:
            rows.append((meta, 0, 0.0, float('nan'), f'unreadable dump: {e}'))
            continue
        L = all_vertices(lib, meta)
        if L is None:
            rows.append((meta, len(D), 0.0, float('nan'), 'not in the packs'))
            continue
        if len(D) > 20000:
            D = D[np.linspace(0, len(D) - 1, 20000).astype(int)]
        d = nearest(D, L)
        rows.append((meta, len(D), float((d <= TOL).mean()), float(np.nanmax(d[np.isfinite(d)])) if np.isfinite(d).any() else float('inf'),
                     '' if (d <= TOL).all() else f'{int((d > TOL).sum())} vertices over 1 mm'))
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, 'w', encoding='utf-8', newline='') as fh:
        fh.write('meta_mesh\tdump_vertices\tread_share\tworst_m\tnote\n')
        for r in rows:
            fh.write('\t'.join([r[0], str(r[1]), f'{r[2]:.4f}', f'{r[3]:.4f}', r[4]]) + '\n')
    ok = sum(1 for r in rows if r[2] == 1.0)
    print(f'reader score: {len(rows)} dumps, {ok} read to 1 mm in full, {len(rows) - ok} with mismatches -> {out}')
    for r in sorted(rows, key=lambda r: r[2])[:15]:
        if r[2] < 1.0:
            print(f'  {r[0]}: {r[1]} vertices, {r[2]:.1%} read, worst {r[3]:.3f} m; {r[4]}')


if __name__ == '__main__':
    main()
