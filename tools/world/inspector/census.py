"""The census of a built world (R-132 M2): counts per kind and name of everything it places, and the two rules that compare worlds.

What a row counts (census(W) on a wi.Loaded world):
  instances by their source family: pack (settlement packs), tile, scene (our scene.xscene pieces), own (custom assets), flora,
  tree (placed tree records), shell (far-shell copies), siege (the siege layer); markers by their kind: light, particle_system(_instanced), decal, effect,
  marker (spawn spots, anchors, named markers).
Written as census.tsv in the world's folder (what, name, count).

C5, a new kind nobody approved (plan 8): a name new in this world (none in the reference world) with over C5_MIN instances, unless
acknowledged (inspector/acknowledged_kinds.tsv: what, name, who, why).
C4, a thing that is missing: counts against the reference world as absolute bars (a name with C4_MIN or more there that falls by half
is a finding, to zero fails); and asked-for against built: each settlement's tallest pieces stand in its far shell."""
import collections
import os

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
C5_MIN = 20
C4_MIN = 20
ACK = os.path.join(HERE, 'acknowledged_kinds.tsv')


def family(row):
    src, kind = row[1], row[4]
    if src.startswith('flora:'):
        return 'tree' if kind == 'flora_tree' else 'flora'
    if src.startswith('farshell:'):
        return 'shell'
    if src.startswith('siege:'):
        return 'siege'
    if src == 'scene.xscene':
        return 'scene'
    if src == 'custom_assets':
        return 'own'
    if src.startswith('tile_'):
        return 'tile'
    return 'pack'


def census(W):
    c = collections.Counter()
    for row in W.rows:
        c[(family(row), row[5])] += 1
    for m in W.markers:
        c[(m[0], m[1])] += 1
    return c


def save(c, path):
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write('what\tname\tcount\n')
        for (w, n), k in sorted(c.items(), key=lambda kv: (kv[0][0], -kv[1], kv[0][1])):
            f.write(f'{w}\t{n}\t{k}\n')


def load(path):
    c = collections.Counter()
    for l in open(path, encoding='utf-8').read().splitlines()[1:]:
        f = l.split('\t')
        if len(f) >= 3:
            c[(f[0], f[1])] = int(f[2])
    return c


def acknowledged(path=ACK):
    out = {}
    for l in (open(path, encoding='utf-8').read().splitlines() if os.path.exists(path) else ()):
        f = l.split('\t')
        if len(f) >= 2 and not l.startswith('#'):
            out[(f[0], f[1])] = f[2:] if len(f) > 2 else []
    return out


def c5(now, ref, ref_name, acks=None):
    import rules
    r = rules.Result('C5', f'a new kind nobody approved (over {C5_MIN}, none in {ref_name})')
    acks = acknowledged() if acks is None else acks
    for (w, n), k in sorted(now.items(), key=lambda kv: -kv[1]):
        r.cov['eligible'] += 1
        if ref.get((w, n), 0) or k <= C5_MIN:
            r.cov['judged'] += 1
            continue
        if (w, n) in acks:
            r.cov['exempt'] += 1
            r.explain(f'{w} {n}', '-', f'{k} new, acknowledged: {" ".join(acks[(w, n)])}', key=f'{w}/{n}')
            continue
        r.cov['judged'] += 1
        r.add('finding', f'{w} {n}', '-', f'{k} in this world, none in {ref_name}: acknowledge it or remove it', key=f'{w}/{n}')
    return r


def c4(now, ref, ref_name):
    import rules
    r = rules.Result('C4', f'a thing that is missing (against {ref_name}: {C4_MIN} or more there)')
    for (w, n), k0 in sorted(ref.items(), key=lambda kv: -kv[1]):
        if k0 < C4_MIN:
            continue
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        k = now.get((w, n), 0)
        if k == 0:
            r.add('fail', f'{w} {n}', '-', f'gone: {k0} in {ref_name}, none now', key=f'{w}/{n}')
        elif k < k0 / 2:
            r.add('finding', f'{w} {n}', '-', f'{k} now, {k0} in {ref_name} (under half)', key=f'{w}/{n}')
    return r


def c4_shells(W, lib, top=5, tol=0.5):
    """Asked-for against built: each settlement with a far shell has its `top` tallest pieces (by mesh height) in the shell (a copy
    of the same name within tol m)."""
    import rules
    r = rules.Result('C4s', f"each town's {top} tallest pieces stand in its far shell")
    shells = collections.defaultdict(list)
    pieces = collections.defaultdict(list)
    for k in range(len(W.rows)):
        row = W.rows[k]
        if row[1].startswith('farshell:'):
            shells[row[3]].append(k)
        elif family(row) == 'pack' and row[3]:
            pieces[row[3]].append(k)
    hcache = {}
    for sid, sk in sorted(shells.items()):
        ks = pieces.get(sid, [])
        r.cov['eligible'] += 1
        if not ks:
            r.cant(sid, '-', 'no pack pieces for a settlement with a far shell')
            continue
        r.cov['judged'] += 1

        def height(k):
            sh = int(W.shape[k])
            if sh not in hcache:
                meta, meshes = W.shapes[sh]
                T = lib.shape(meta, list(meshes) if meshes else None, coarse=True)
                hcache[sh] = T.reshape(-1, 3) if len(T) else np.zeros((0, 3))
            V = hcache[sh]
            if not len(V):
                return 0.0
            z = V @ W.M[k][2, :3] + W.M[k][2, 3]
            return float(z.max() - z.min())
        tall = sorted(ks, key=height, reverse=True)[:top]
        sp = np.array([W.M[k][:3, 3] for k in sk])
        sn = [W.rows[k][5] for k in sk]
        for k in tall:
            p = W.M[k][:3, 3]
            d = np.linalg.norm(sp - p, axis=1)
            if not any(d[i] <= tol and sn[i] == W.rows[k][5] for i in np.nonzero(d <= tol)[0]):
                r.add('finding', f'{W.rows[k][5]} ({sid})', f'({p[0]:.0f},{p[1]:.0f})', f'{height(k):.0f} m tall, not in its far shell',
                      key=f'{sid}/{W.rows[k][2]}')
    return r
