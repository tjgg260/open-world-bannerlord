"""Offline check of --bridge-deck-faces (nav_obstacles.Deck) on a synthetic gorge (no world, no game): a 60 m bank, a gorge
40 m wide with water 25 m down (its grid points not walkable), a lower east bank at 57 m with ramps up to the decks, and three
bridges across -- stone square, stone skew, timber. The decks are baked as their own faces, then: every edge has at most two
faces, every face winds CCW with 3-4 corners; no face lies more than 1.5 m (the engine's window) off what is under it -- the
deck where the piece is, else the ground; no face over the gorge beside a deck; each deck's faces reach both banks. The old
band (every grid point within 0.75 quad of the road line at the deck's height) is measured on the same ground for scale.
    python -I tools/world/checks/nav_decks_check.py [grid|ground|fit]     (z mode; default ground)"""
import collections
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
sys.path.insert(0, os.path.join(HERE, '..'))
import grid_mesh
import nav_obstacles as no
import nmg
import settlement_nav

NQ, NRES = 32.0, 16
GX0, GX1 = 236.0, 276.0            # the gorge's floor (x); its walls 10 m wide each side
WEST, EAST, FLOOR = 60.0, 57.0, 25.0
DIMS = {'stone': {'width': 12.25}, 'timber': {'width': 4.64}}
BRIDGES = [((210.0, 120.0), (302.0, 120.0), 'stone'), ((210.0, 290.0), (302.0, 322.0), 'stone'), ((210.0, 430.0), (302.0, 430.0), 'timber')]
WINDOW = 1.5   # the engine keeps a face within 1.5 m (0x3fce40): counted
AIR = 3.0      # m a rebuilt face may stand over what is under it before it is walkable air: a fail


def base_ground(x, y):
    x = np.asarray(x, np.float64)
    y = np.asarray(y, np.float64)
    bank = np.where(x < 256.0, WEST, EAST) + 0.4 * np.sin(y / 37.0)
    wall = np.clip((np.where(x < 256.0, GX0 - x, x - GX1)) / 10.0, 0.0, 1.0)   # 0 on the floor, 1 on the bank
    return FLOOR + (bank - FLOOR) * wall


def ramps(decks):
    """bridges.ramps' effect: the lower bank raised along the road past each end to the deck, 0.08 down per m."""
    def g(x, y):
        x = np.asarray(x, np.float64)
        y = np.asarray(y, np.float64)
        z = base_ground(x, y)
        for a, b, dz in decks:
            a, b = np.asarray(a), np.asarray(b)
            u = (b - a) / np.hypot(*(b - a))
            n = np.array([-u[1], u[0]])
            for end, sgn in ((a, -1.0), (b, 1.0)):
                t = ((x - end[0]) * u[0] + (y - end[1]) * u[1]) * sgn
                s = np.abs((x - end[0]) * n[0] + (y - end[1]) * n[1])
                crest = dz - 0.08 * np.maximum(t, 0.0) - np.maximum(s - 4.0, 0.0) / 1.5
                on = (t >= -2.0) & (t <= 150.0) & (base_ground(x, y) > FLOOR + 1.0)
                z = np.where(on, np.maximum(z, crest), z)
        return z
    return g


def surface(x, y, g, decks_phys):
    """What an agent stands on at (x, y): the deck where its piece is (the piece's full width), else the ground."""
    z = np.asarray(g(x, y), np.float64).copy()
    C = np.stack([np.ravel(x), np.ravel(y)], -1)
    for P, dz in decks_phys:
        m = (no._dist(C, P) <= 0).reshape(z.shape)
        z[m] = dz
    return z


def plane_gaps(faces, V, surf):
    """Per face: the largest |plane - surface| over the 1 m cell centres inside it (its two triangles for a quad)."""
    out = []
    for f in faces:
        P = V[f['verts']]
        lo, hi = P[:, :2].min(0), P[:, :2].max(0)
        xs = np.arange(math.floor(lo[0]), math.ceil(hi[0])) + 0.5
        ys = np.arange(math.floor(lo[1]), math.ceil(hi[1])) + 0.5
        X, Y = np.meshgrid(xs, ys)
        X, Y = X.ravel(), Y.ravel()
        worst = 0.0
        for t in ((0, 1, 2),) + (((0, 2, 3),) if len(P) == 4 else ()):
            a, b, c = P[list(t)]
            d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
            if abs(d) < 1e-12:
                continue
            wa = ((b[1] - c[1]) * (X - c[0]) + (c[0] - b[0]) * (Y - c[1])) / d
            wb = ((c[1] - a[1]) * (X - c[0]) + (a[0] - c[0]) * (Y - c[1])) / d
            wc = 1 - wa - wb
            m = (wa >= -1e-9) & (wb >= -1e-9) & (wc >= -1e-9)
            if m.any():
                gap = (wa[m] * a[2] + wb[m] * b[2] + wc[m] * c[2]) - surf(X[m], Y[m])   # + : the face over what is under it
                k = int(np.argmax(np.abs(gap)))
                if abs(gap[k]) > abs(worst):
                    worst = float(gap[k])
        out.append(worst)
    return out


def lookups(navm):
    return (lambda ij: navm.vertex_at(*ij)), navm.edge_between, navm.edge_face_counts()


def bilinear(f, sp=6.36):
    """f sampled on an sp m grid and read back bilinearly, as the builder's ground is (its H grid, ~6.36 m on the whole map):
    no step sharper than one cell."""
    n = int(NRES * NQ / sp) + 2
    gx = np.arange(n) * sp
    X, Y = np.meshgrid(gx, gx)
    H = np.asarray(f(X, Y), np.float64)

    def g(x, y):
        j = np.clip(np.asarray(x, np.float64) / sp, 0.0, n - 1.001)
        i = np.clip(np.asarray(y, np.float64) / sp, 0.0, n - 1.001)
        j0, i0 = j.astype(np.int64), i.astype(np.int64)
        tj, ti = j - j0, i - i0
        return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
    return g


def world(decks_rows):
    g = bilinear(ramps(decks_rows))
    gx = np.arange(NRES + 1) * NQ
    X, Y = np.meshgrid(gx, gx)
    NH = np.asarray(g(X, Y), np.float64)
    dry = NH > FLOOR + 1.0                         # the gorge floor is water
    walk = dry[:-1, :-1] & dry[:-1, 1:] & dry[1:, :-1] & dry[1:, 1:]
    return g, NH, dry, walk


def main(z='ground'):
    fails = []
    rows = []
    for a, b, kind in BRIDGES:
        rows.append((np.array(a), np.array(b), max(float(base_ground(*a)), float(base_ground(*b)))))
    kinds = [k for _, _, k in BRIDGES]
    g, NH, dry, walk = world(rows)
    gv = lambda x, y: np.asarray(g(x, y), np.float64)
    gs = lambda x, y: float(g(x, y))
    phys = []
    for (a, b, dz), kind in zip(rows, kinds):
        d = no.Deck(0, a, b, dz, DIMS[kind]['width'] / 2)
        phys.append((d.poly, dz))
    surf = lambda x, y: surface(x, y, g, phys)

    # The old band, for scale.
    NHb, dryb = NH.copy(), dry.copy()
    no.deck_band(NHb, dryb, NQ, NRES, rows)
    walkb = dryb[:-1, :-1] & dryb[:-1, 1:] & dryb[1:, :-1] & dryb[1:, 1:]
    old = grid_mesh.GridMesh.build(NHb, NQ, walkable=walkb)
    sg_old = plane_gaps(list(old.faces), np.array(list(old.vertices)), surf)
    air_old = sum(1 for x in sg_old if x > AIR)
    gaps_old = [abs(x) for x in sg_old]

    # The switch.
    no.CUT['mode'] = 'outline'
    decks, band = no.deck_plan(rows, kinds, DIMS, NQ, NRES, [], 0.0, 0.0, None)
    if band:
        fails.append(f'{len(band)} decks kept the band with no settlement near')
    kept = grid_mesh.GridMesh.kept_quads(NH, NQ, walk)
    A = {}
    F, g2, gv2 = no.add_decks(A, decks, NQ, NRES, kept, gs, gv, log=lambda *x: None)
    keep = no.removed_mask(NRES, A, F)
    no.deck_points(NH, NQ, NRES, decks)
    navm = grid_mesh.GridMesh.build(NH, NQ, walkable=walk & keep)
    n0 = len(navm.faces)
    no.GROUND[0] = g2 if z in ('ground', 'fit') else None
    no.GROUND_V[0] = gv2 if z == 'fit' else None
    no.FIT[0] = (1.0, 1.0) if z == 'fit' else None
    logs = []
    st = no.bake(navm, A, F, [], NH, NQ, *lookups(navm), settlement_nav._add_face, log=logs.append)
    no.GROUND[0] = no.GROUND_V[0] = no.FIT[0] = no.DECKS[0] = None
    faces = list(navm.faces)
    V = np.array(list(navm.vertices))
    E = list(navm.edges)

    # 1. the mesh
    use = collections.Counter(e for f in faces for e in f['edges'])
    if any(c > 2 for c in use.values()):
        fails.append(f'{sum(1 for c in use.values() if c > 2)} edges with more than two faces')
    for fi, f in enumerate(faces):
        vs = f['verts']
        if not 3 <= len(vs) <= 4:
            fails.append(f'face {fi}: {len(vs)} corners')
        for k, e in enumerate(f['edges']):
            if {E[e][1], E[e][2]} != {vs[k], vs[(k + 1) % len(vs)]}:
                fails.append(f'face {fi}: edge {e} does not join its corners')
                break
        p = V[vs][:, :2]
        if 0.5 * float(np.sum(p[:, 0] * np.roll(p[:, 1], -1) - np.roll(p[:, 0], -1) * p[:, 1])) <= 0:
            fails.append(f'face {fi}: winds CW or is flat')
    # 2. no face off what is under it by more than the engine's window
    # (the rebuilt faces; the plain grid's 32 m faces leave the window on any rounded ground -- navmesh-grid-gap -- and are
    # not the switch's)
    sgaps = [0.0] * n0 + plane_gaps(faces[n0:], V, surf)
    gaps = [abs(x) for x in sgaps[n0:]]
    off_window = sum(1 for x in gaps if x > WINDOW)
    air = sorted(((x, fi) for fi, x in enumerate(sgaps) if x > AIR), reverse=True)
    if air:
        where = '; '.join(f'face {fi} at ({V[faces[fi]["verts"]][:, 0].mean():.0f},{V[faces[fi]["verts"]][:, 1].mean():.0f}) '
                          f'{sgaps[fi]:+.1f} m' for _, fi in air[:4])
        fails.append(f'{len(air)} rebuilt faces more than {AIR} m over the deck or ground (walkable air): {where}')
        if os.environ.get('DECKS_CHECK_DEBUG'):
            fi = air[0][1]
            P = V[faces[fi]['verts']]
            print(f'worst face {fi}: ' + '; '.join(f'({p[0]:.2f},{p[1]:.2f},{p[2]:.2f}) surface {float(surf(np.array([p[0]]), np.array([p[1]]))[0]):.2f} '
                                                   f'ground {float(g(p[0], p[1])):.2f}' for p in P))
    # 3. nothing over the gorge beside a deck
    gorge = 0
    for f in faces:
        c = V[f['verts']][:, :2].mean(0)
        if GX0 - 5 < c[0] < GX1 + 5 and not any(no._dist(c[None], P)[0] <= 0.5 for P, _ in phys):
            gorge += 1
    if gorge:
        fails.append(f'{gorge} faces over the gorge beside the decks')
    # 4. each deck's faces reach both banks
    by_edge = collections.defaultdict(list)
    for fi, f in enumerate(faces):
        for e in f['edges']:
            by_edge[e].append(fi)
    for d, (a, b, dz) in zip(decks, rows):
        # (through faces on the banks, or over the gorge only on this deck: the other decks are other ways across)
        def near(fi, d=d):
            c = V[faces[fi]['verts']][:, :2].mean(0)
            return not (GX0 - 10 < c[0] < GX1 + 10) or no._dist(c[None], d.poly)[0] <= 2.0
        mid = (d.a + d.b) / 2
        start = [fi for fi in range(n0, len(faces)) if _inside(mid, V[faces[fi]['verts']][:, :2])]
        if not start:
            fails.append(f'deck {d.k}: no face over its middle')
            continue
        seen, todo = {start[0]}, [start[0]]
        while todo:
            fi = todo.pop()
            for e in faces[fi]['edges']:
                for fj in by_edge[e]:
                    if fj not in seen and near(fj):
                        seen.add(fj)
                        todo.append(fj)
        ts = [float((V[v][:2] - d.a) @ d.u) for fi in seen for v in faces[fi]['verts']]
        if min(ts) > -0.5 or max(ts) < d.L + 0.5:
            fails.append(f'deck {d.k}: its faces reach {min(ts):.1f} .. {max(ts):.1f} m along a {d.L:.0f} m deck (both banks: < 0, > L)')
    if st.get('decks not joined'):
        fails.append(f"{st['decks not joined']} decks not joined (bake's check): " + '; '.join(l for l in logs if 'NOT JOINED' in l))
    data = nmg.write(navm, version=b'NMG8', prefixed=False)
    nmg.read(data, prefixed=False)
    print(f'z {z}: {len(decks)} decks; {n0} grid faces + {len(faces) - n0} rebuilt ({dict(st)}); rebuilt faces: worst gap '
          f'{max(gaps):.2f} m, {off_window} over the {WINDOW} m window; the old band on the same ground: {air_old} of '
          f'{len(gaps_old)} faces over {AIR} m above what is under them (worst {max(gaps_old):.1f} m)')
    print('PASS' if not fails else 'FAIL: ' + '; '.join(fails[:12]))
    return not fails


def _inside(p, Q):
    d = np.roll(Q, -1, 0) - Q
    cr = d[:, 0] * (p[1] - Q[:, 1]) - d[:, 1] * (p[0] - Q[:, 0])
    return (cr >= -1e-9).all()


if __name__ == '__main__':
    sys.exit(0 if main(sys.argv[1] if len(sys.argv) > 1 else 'ground') else 1)
