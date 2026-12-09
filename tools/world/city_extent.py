"""How big the native towns are, and how much room each has to grow (CITIES_1200.md section 2; the doc's measuring
method moved into the builder's tools).

Walled area: the convex hull of the walled interior's navmesh faces (settlements.walled_interior_faces: the region the
gates shut off, siege variant), from the shared builder cache. Spacing and room: from the placed world
(native_settlements_<world>.tsv: id, kind, centre x y, gate x y, radius, own-ground reach). Room at a map scale k is
how far a town could grow before its ground (plus the builder's BLEND m ring) touches a neighbour's own ground, the
neighbours' distances scaled by k and their own ground kept at native size.

  python -I city_extent.py <game Modules> <module dir> [--world cwe_naval_full] [--scales 1,1.5,2,3] [--only town_EN1,...]
          [--tsv out.tsv]

Prints the table and writes city_extent_<world>.tsv (one row per town) next to the module data unless --tsv says
otherwise. Read by the city plan checks (city_plan.py) for the room a plan may fill.
"""
import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

BLEND = 150.0       # m: the blend ring the builder keeps between a settlement's own ground and the next


def hull(pts):
    """Convex hull of 2-D points (monotone chain), counter-clockwise."""
    p = sorted(set(map(tuple, np.round(np.asarray(pts, np.float64), 3))))
    if len(p) < 3:
        return np.array(p)

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, hi = [], []
    for q in p:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], q) <= 0:
            lo.pop()
        lo.append(q)
    for q in reversed(p):
        while len(hi) >= 2 and cross(hi[-2], hi[-1], q) <= 0:
            hi.pop()
        hi.append(q)
    return np.array(lo[:-1] + hi[:-1])


def polygon_area(poly):
    x, y = poly[:, 0], poly[:, 1]
    return 0.5 * abs(float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))))


def polygon_perimeter(poly):
    return float(np.hypot(*(np.roll(poly, -1, axis=0) - poly).T).sum())


def across(poly):
    d = poly[:, None, :] - poly[None, :, :]
    return float(np.sqrt((d ** 2).sum(-1)).max()) if len(poly) > 1 else 0.0


def walled(st):
    """(hull, area m2, circuit m, across m) of a settlement's walled interior, or None (its gates do not split it)."""
    import settlements as stl
    if not st.gate_ids or st.nav is None:
        return None
    faces = stl.walled_interior_faces(st.nav, {a for a, _ in st.gate_ids}, getattr(st, 'people', []))
    if not faces:
        return None
    V = np.asarray(st.nav.vertices, np.float64)[:, :2]
    pts = V[sorted({i for f in faces for i in f})]
    h = hull(pts)
    return h, polygon_area(h), polygon_perimeter(h), across(h)


def read_placed(M, world):
    rows = {}
    for line in open(os.path.join(M, f'native_settlements_{world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) < 8 or line.startswith('#'):
            continue
        try:
            rows[f[0]] = dict(kind=f[1], x=float(f[2]), y=float(f[3]), radius=float(f[6]), outer=float(f[7]))
        except ValueError:
            continue
    return rows


def room(placed, sid, k=1.0):
    """Free radius of settlement sid at map scale k: before its ground plus BLEND meets a neighbour's own ground."""
    me = placed[sid]
    best, who = float('inf'), None
    for oid, o in placed.items():
        if oid == sid or o['kind'] == 'hideout' or oid == sid + '_port':
            continue   # (a town's own port is part of the town: the harbour quarter reaches it)
        d = math.hypot(o['x'] - me['x'], o['y'] - me['y']) * k
        r = d - o['outer'] - BLEND
        if r < best:
            best, who = r, oid
    return best, who


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--scales', default='1,1.5,2,3')
    ap.add_argument('--only', default='')
    ap.add_argument('--tsv', default='')
    a = ap.parse_args()
    import nmg
    import rnm
    import settlements as stl
    placed = read_placed(a.module_dir, a.world)
    towns = sorted(s for s, r in placed.items() if r['kind'] == 'town')
    if a.only:
        towns = [t for t in towns if t in set(a.only.split(','))]
    scales = [float(v) for v in a.scales.split(',')]
    sts = {st.id: st for st in stl.load(a.game_modules, a.module_dir, 50.0, stl.scene_obj_dirs_for(a.game_modules, True), nmg, rnm,
                                        only=set(towns), naval=True)}
    out = []
    head = ['id', 'scene', 'walled_ha', 'circuit_m', 'across_m', 'nearest_town_m', 'nearest_town'] + [f'room_x{k:g}_m' for k in scales] + ['room_limit']
    print('\t'.join(head))
    for sid in towns:
        st = sts.get(sid)
        w = walled(st) if st is not None else None
        me = placed[sid]
        nt = min(((math.hypot(o['x'] - me['x'], o['y'] - me['y']), oid) for oid, o in placed.items() if oid != sid and o['kind'] == 'town'),
                 default=(float('nan'), ''))
        rooms = [room(placed, sid, k) for k in scales]
        row = [sid, st.scene if st else '', f'{w[1] / 1e4:.1f}' if w else '', f'{w[2]:.0f}' if w else '', f'{w[3]:.0f}' if w else '',
               f'{nt[0]:.0f}', nt[1]] + [f'{r:.0f}' for r, _ in rooms] + [rooms[0][1]]
        out.append(row)
        print('\t'.join(row))
    ha = [float(r[2]) for r in out if r[2]]
    if ha:
        print(f'walled area: median {np.median(ha):.1f} ha ({min(ha):.1f}-{max(ha):.1f}) over {len(ha)} of {len(out)} towns; '
              f'room at x{scales[0]:g}: median {np.median([float(r[7]) for r in out]):.0f} m')
    path = a.tsv or os.path.join(a.module_dir, f'city_extent_{a.world}.tsv')
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\t'.join(head) + '\n' + ''.join('\t'.join(r) + '\n' for r in out))
    print(f'wrote {path}')


if __name__ == '__main__':
    main()
