"""Checks NavMeshPrefabs files for the defects the engine reports as "Corrupted face found in navigation mesh":
repeated corners, zero/negative (clockwise) area, duplicate faces, edges shared by more than two faces, and face
edges that don't match the edge table.

  python -I validate_prefabs.py <NavMeshPrefabs dir> [glob, default cwe_*.bin]
"""
import glob, os, sys
from collections import Counter
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import nmg


def check(m):
    problems = Counter()
    v = m.vertices
    edge_use = Counter()
    seen = set()
    for f in m.faces:
        vs = f['verts']
        n = len(vs)
        if len(set(vs)) < n:
            problems['repeated corner'] += 1
            continue
        a = sum(v[vs[k]][0] * v[vs[(k + 1) % n]][1] - v[vs[(k + 1) % n]][0] * v[vs[k]][1] for k in range(n)) / 2
        if a <= 1e-4:
            problems['zero/clockwise area'] += 1
        key = tuple(sorted(vs))
        if key in seen:
            problems['duplicate face'] += 1
        seen.add(key)
        for k in range(n):
            e = m.edges[f['edges'][k]]
            if {e[1], e[2]} != {vs[k], vs[(k + 1) % n]}:
                problems['edge table mismatch'] += 1
            edge_use[tuple(sorted((vs[k], vs[(k + 1) % n])))] += 1
    problems['edge on >2 faces'] = sum(1 for c in edge_use.values() if c > 2)
    return +problems


def main():
    d = sys.argv[1]
    pat = sys.argv[2] if len(sys.argv) > 2 else 'cwe_*.bin'
    files = sorted(glob.glob(os.path.join(d, pat)))
    bad = 0
    total = Counter()
    for p in files:
        pr = check(nmg.read(open(p, 'rb').read()))
        if pr:
            bad += 1
            total.update(pr)
            if bad <= 10:
                print(os.path.basename(p), dict(pr))
    print(f'{len(files)} files, {bad} with problems', dict(total))
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
