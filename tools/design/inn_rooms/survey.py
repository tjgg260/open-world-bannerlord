"""The exterior's own upright faces inside a house box that face INTO the house: grouped by their plane (x = c or y = c), with their area and z range.
These are the walls the room really has (a thick-walled model has inner faces)."""
import json, sys, collections
src, model = sys.argv[1], sys.argv[2]
hx0, hy0, hx1, hy1, top = map(float, sys.argv[3:8])
cx, cy = (hx0 + hx1) / 2, (hy0 + hy1) / 2
d = json.load(open(f'{src}/{model}.json'))
planes = collections.defaultdict(lambda: [0.0, 9e9, -9e9, 9e9, -9e9, set()])
for p in d['parts']:
    v, i = p['v'], p['i']
    for t in range(0, len(i), 3):
        P = [v[3 * i[t + k]:3 * i[t + k] + 3] for k in range(3)]
        m = [sum(q[k] for q in P) / 3 for k in range(3)]
        if not (hx0 - 0.05 < m[0] < hx1 + 0.05 and hy0 - 0.05 < m[1] < hy1 + 0.05 and -0.5 < m[2] < top): continue
        u = [P[1][k] - P[0][k] for k in range(3)]; w = [P[2][k] - P[0][k] for k in range(3)]
        n = [u[1]*w[2]-u[2]*w[1], u[2]*w[0]-u[0]*w[2], u[0]*w[1]-u[1]*w[0]]; L = sum(c*c for c in n) ** 0.5 or 1; n = [c / L for c in n]
        if abs(n[2]) > 0.3: continue
        inward = (cx - m[0]) * n[0] + (cy - m[1]) * n[1] > 0
        if not inward: continue
        if abs(n[0]) > 0.9: key = ('x', round(m[0], 2), '+' if n[0] > 0 else '-')
        elif abs(n[1]) > 0.9: key = ('y', round(m[1], 2), '+' if n[1] > 0 else '-')
        else: key = ('slant', 0, '')
        s = planes[key]
        s[0] += L / 2
        zs = [q[2] for q in P]; along = [q[1] for q in P] if key[0] == 'x' else [q[0] for q in P]
        s[1] = min(s[1], min(zs)); s[2] = max(s[2], max(zs)); s[3] = min(s[3], min(along)); s[4] = max(s[4], max(along)); s[5].add(p['material'])
for k, s in sorted(planes.items(), key=lambda kv: -kv[1][0]):
    if s[0] < 0.3: continue
    print(f'   plane {k[0]}={k[1]:6.2f} facing {k[2]}{k[0]}: {s[0]:6.1f} m2, z {s[1]:.2f}..{s[2]:.2f}, along {s[3]:.2f}..{s[4]:.2f}  {sorted(s[5])}')
