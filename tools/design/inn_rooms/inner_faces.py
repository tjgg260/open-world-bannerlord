"""Does the runtime asset's mesh have faces that face INTO its house (an inside to see), or only outward-facing walls?
Per material: wall-like triangles (|nz| < 0.3) on the house box's walls, counted by whether the normal points in or out."""
import json, sys, collections
src = sys.argv[1]
HOUSE = {'cwe_inn_vlandia': (-8.0, 0.0, 8.0, 9.0), 'cwe_inn_battania': (-11.0, -4.0, 11.0, 4.0),
         'cwe_inn_empire': (-10.0, 6.0, 10.0, 13.0), 'cwe_alehouse_vlandia': (-4.1, -3.1, 4.1, 3.1)}
for n, (x0, y0, x1, y1) in HOUSE.items():
    d = json.load(open(f'{src}/{n}.json'))
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    cnt = collections.Counter(); floors = collections.Counter()
    for p in d['parts']:
        v, idx = p['v'], p['i']
        P = [(v[k], v[k + 1], v[k + 2]) for k in range(0, len(v), 3)]
        for t in range(0, len(idx), 3):
            a, b, c = (P[idx[t]], P[idx[t + 1]], P[idx[t + 2]])
            ux, uy, uz = b[0] - a[0], b[1] - a[1], b[2] - a[2]; vx, vy, vz = c[0] - a[0], c[1] - a[1], c[2] - a[2]
            nx, ny, nz = uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx
            L = (nx * nx + ny * ny + nz * nz) ** 0.5 or 1; nx, ny, nz = nx / L, ny / L, nz / L
            mx, my, mz = (a[0] + b[0] + c[0]) / 3, (a[1] + b[1] + c[1]) / 3, (a[2] + b[2] + c[2]) / 3
            if not (x0 - 0.6 <= mx <= x1 + 0.6 and y0 - 0.6 <= my <= y1 + 0.6): continue
            if abs(nz) < 0.3:
                on_wall = min(abs(mx - x0), abs(mx - x1), abs(my - y0), abs(my - y1)) < 0.6
                if not on_wall: cnt[(p['material'], 'inner partition')] += 1; continue
                inward = (cx - mx) * nx + (cy - my) * ny > 0
                cnt[(p['material'], 'faces IN' if inward else 'faces out')] += 1
            elif nz > 0.7 and mz < 1.0 and x0 + 0.5 < mx < x1 - 0.5 and y0 + 0.5 < my < y1 - 0.5:
                floors[p['material']] += 1
    print(n); [print('   ', k, c) for k, c in sorted(cnt.items())]; print('    floor-like tris inside:', dict(floors))
