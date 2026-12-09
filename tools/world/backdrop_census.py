"""Census of backdrop-sized pieces among a built world's settlement props (D035: battania_castle_b's 3.4 km mountain ring was baked with
castle_B2..B8, because the name filter did not know its name; this looks at the size, so a new name fails too).

    python -I tools/world/backdrop_census.py <module dir> <scene> [--limit 600] [--cache <dir>]

Reads native_props_<scene>.tsv and the game's own mesh packs (read only). Every prop whose mesh, as placed, is wider than --limit metres
is a backdrop piece: exit 1 and a line per name with its settlements. hw4 on 2026-11-22: the ring at 3429 m, the next prop 388 m.
The first run measures every mesh (minutes); --cache keeps the sizes.
"""
import argparse
import os
import pickle
import sys
from collections import defaultdict

LIMIT = 600.0


def read_rows(path):
    """{(kind, name): [(largest horizontal scale, settlement)]} of a native_props file."""
    rows = defaultdict(list)
    with open(path, encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\n').split('\t')
            if len(f) > 15 and f[0] in ('prefab', 'mesh'):
                v = [float(x) for x in f[5:11]]
                rows[(f[0], f[1])].append((max((v[0] ** 2 + v[1] ** 2) ** 0.5, (v[3] ** 2 + v[4] ** 2) ** 0.5), f[15]))
    return rows


def find(rows, size_of, limit=LIMIT):
    """[(metres, kind, name, count, settlements)] over the limit, widest first, and how many names have no known size."""
    out, unknown = [], []
    for (kind, name), rs in rows.items():
        m = size_of(kind, name)
        if m is None:
            unknown.append(name)
            continue
        hit = [(m * s, st) for s, st in rs if m * s > limit]
        if hit:
            out.append((max(h[0] for h in hit), kind, name, len(hit), sorted({h[1] for h in hit})))
    return sorted(out, reverse=True), unknown


def sizer(cache_dir):
    """size_of(kind, name): the widest of its meshes in metres at scale 1 (a prefab: every mesh in its tree), from the game's packs."""
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'baker'))
    import numpy as np
    import native_geom as ng
    os.makedirs(cache_dir, exist_ok=True)
    idx = ng.index(os.path.join(cache_dir, 'tpac_index.pkl'))
    stamp = os.path.getmtime(os.path.join(cache_dir, 'tpac_index.pkl'))
    p = os.path.join(cache_dir, 'mesh_sizes.pkl')
    sizes = {}
    if os.path.exists(p):
        with open(p, 'rb') as fh:
            c = pickle.load(fh)
        sizes = c['sizes'] if c['stamp'] == stamp else {}
    prefabs = ng.prefabs()

    def mesh(n):
        if n not in sizes:
            lods = ng.meta_mesh(idx, n, {})
            sizes[n] = float(np.ptp(np.concatenate([v.reshape(-1, 3) for v in lods.values()])[:, :2], axis=0).max()) if lods else None
        return sizes[n]

    def size_of(kind, name):
        names = name.split() if kind == 'mesh' else ([c.get('name') for c in prefabs[name].iter('meta_mesh_component')] if name in prefabs else [])
        got = [v for v in (mesh(n) for n in names if n) if v]
        return max(got) if got else None

    def save():
        with open(p, 'wb') as fh:
            pickle.dump(dict(stamp=stamp, sizes=sizes), fh)

    return size_of, save


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('scene')
    ap.add_argument('--limit', type=float, default=LIMIT)
    ap.add_argument('--cache', default='')
    a = ap.parse_args()
    rows = read_rows(os.path.join(a.module_dir, f'native_props_{a.scene}.tsv'))
    size_of, save = sizer(a.cache or os.path.join(os.environ.get('TEMP', '.'), 'cwe_backdrop_census'))
    out, unknown = find(rows, size_of, a.limit)
    save()
    print(f'backdrop census {a.scene}: {len(rows)} names, {sum(map(len, rows.values()))} props, {len(unknown)} names without a mesh of their own')
    for m, kind, name, n, st in out:
        print(f'  FAIL {m:.0f} m: {kind} {name} x{n}: {", ".join(st[:12])}')
    print(f'backdrop census {a.scene}: {"FAIL" if out else "PASS"}, {len(out)} names wider than {a.limit:.0f} m')
    return 1 if out else 0


if __name__ == '__main__':
    sys.exit(main())
