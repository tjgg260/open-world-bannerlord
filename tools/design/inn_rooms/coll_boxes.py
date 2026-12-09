"""Collision of our runtime inn assets as connected pieces (indexed triangles): each piece's box, in the asset's own frame."""
import json, sys, collections
src = sys.argv[1]
for n in sys.argv[2:]:
    d = json.load(open(src + '/' + n + '.json'))
    c = d['collision']; v = c['v']; idx = c['i']
    P = [(v[k], v[k + 1], v[k + 2]) for k in range(0, len(v), 3)]
    parent = list(range(len(P)))
    def f(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]; a = parent[a]
        return a
    tris = [idx[k:k + 3] for k in range(0, len(idx), 3)]
    for a, b, cc in tris:
        parent[f(b)] = f(a); parent[f(cc)] = f(a)
    # also join coincident points
    seen = {}
    for k, p in enumerate(P):
        key = tuple(round(t, 3) for t in p)
        if key in seen: parent[f(k)] = f(seen[key])
        else: seen[key] = k
    comp = collections.defaultdict(set)
    for a, b, cc in tris:
        comp[f(a)].update((a, b, cc))
    print(n, 'verts', len(P), 'tris', len(tris), 'pieces', len(comp))
    for vs in sorted(comp.values(), key=lambda s: -len(s)):
        xs = [P[k][0] for k in vs]; ys = [P[k][1] for k in vs]; zs = [P[k][2] for k in vs]
        print('   x %6.2f..%6.2f  y %6.2f..%6.2f  z %5.2f..%5.2f  (%d verts)' % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs), len(vs)))
