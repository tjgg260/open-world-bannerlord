import json, sys, collections
src, model, x0, y0, x1, y1, top = sys.argv[1], sys.argv[2], *map(float, sys.argv[3:8])
d = json.load(open(f'{src}/{model}.json'))
flat, other = collections.Counter(), collections.defaultdict(list)
for p in d['parts']:
    v, i = p['v'], p['i']
    for t in range(0, len(i), 3):
        P = [v[3 * i[t + k]:3 * i[t + k] + 3] for k in range(3)]
        m = [sum(q[k] for q in P) / 3 for k in range(3)]
        if not (x0 + 0.02 < m[0] < x1 - 0.02 and y0 + 0.02 < m[1] < y1 - 0.02 and 0.0 < m[2] < top - 0.02): continue
        u = [P[1][k] - P[0][k] for k in range(3)]; w = [P[2][k] - P[0][k] for k in range(3)]
        n = [u[1]*w[2]-u[2]*w[1], u[2]*w[0]-u[0]*w[2], u[0]*w[1]-u[1]*w[0]]; L = sum(c*c for c in n) ** 0.5 or 1; n = [c / L for c in n]
        area = L / 2
        if abs(n[2]) > 0.9:
            flat[(p['material'], round(m[2], 2), 'up' if n[2] > 0 else 'down')] += area
        else:
            other[p['material']].append((round(m[0], 1), round(m[1], 1), round(m[2], 1), round(area, 2)))
for k, a in sorted(flat.items(), key=lambda kv: kv[0][1]): print('   flat', k, f'{a:.1f} m2')
for mat, l in other.items():
    xs = sorted(set((q[0], q[1]) for q in l))
    print('   upright', mat, len(l), 'tris; z', min(q[2] for q in l), '..', max(q[2] for q in l), '; area', round(sum(q[3] for q in l), 1), 'm2; at', xs[:12])
