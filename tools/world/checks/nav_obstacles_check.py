"""Offline check of nav_obstacles' cut on a synthetic grid (no world, no game): a GridMesh over rolling ground, random rocks,
boxes and fence lines, the cut baked in; then every edge has at most two faces, no vertex lies inside a one-face edge (a
T-junction), every face winds CCW with 3-4 corners, the faces' area plus the blocked area is the rebuilt quads' area, no
face covers an obstacle's centre, no face comes within MARGIN of a cut obstacle's footprint, and the mesh is one piece.
    python -I tools/world/checks/nav_obstacles_check.py [seed] [outline|rects]     (nav_obstacles.CUT; default outline)"""
import collections
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
sys.path.insert(0, os.path.join(HERE, '..'))
import numpy as np
import grid_mesh
import nmg
import nav_obstacles as no
import settlement_nav


def lookups(navm):
    return (lambda ij: navm.vertex_at(*ij)), navm.edge_between, navm.edge_face_counts()


def _seg_dist(P, Q):
    """Least distance between the closed polygons' boundaries P (n, 2) and Q (m, 2) (0 where edges cross)."""
    A, B = P, np.roll(P, -1, 0)
    C, D = Q, np.roll(Q, -1, 0)

    def pt_seg(X, S0, S1):                                     # X (k, 2) to segments S0-S1 (l, 2) -> (k, l)
        E = S1 - S0
        t = np.clip(((X[:, None, :] - S0[None]) * E[None]).sum(-1) / np.maximum((E * E).sum(-1), 1e-12)[None], 0, 1)
        return np.hypot(*(X[:, None, :] - (S0[None] + t[..., None] * E[None])).transpose(2, 0, 1))
    d = min(pt_seg(A, C, D).min(), pt_seg(C, A, B).min())
    for k in range(len(A)):                                    # proper crossings
        a, b = A[k], B[k]
        c1 = (b[0] - a[0]) * (C[:, 1] - a[1]) - (b[1] - a[1]) * (C[:, 0] - a[0])
        c2 = (b[0] - a[0]) * (D[:, 1] - a[1]) - (b[1] - a[1]) * (D[:, 0] - a[0])
        c3 = (D[:, 0] - C[:, 0]) * (a[1] - C[:, 1]) - (D[:, 1] - C[:, 1]) * (a[0] - C[:, 0])
        c4 = (D[:, 0] - C[:, 0]) * (b[1] - C[:, 1]) - (D[:, 1] - C[:, 1]) * (b[0] - C[:, 0])
        if ((c1 * c2 < 0) & (c3 * c4 < 0)).any():
            return 0.0
    return float(d)


def _inside_convex(p, Q):
    d = np.roll(Q, -1, 0) - Q
    cr = d[:, 0] * (p[1] - Q[:, 1]) - d[:, 1] * (p[0] - Q[:, 0])
    return (cr >= 0).all()


def main(seed=1, mode='outline', dens=1.0, z='grid'):
    no.CUT['mode'] = mode
    rng = np.random.default_rng(seed)
    nq, nres = 32.0, 14
    g = np.arange(nres + 1) * nq
    X, Y = np.meshgrid(g, g)
    NH = (6 * np.sin(X / 140.0) + 4 * np.cos(Y / 95.0) + 30).astype(np.float64)
    # z 'ground' (--nav-obstacles-z ground): a ground that equals the grid at its points and bulges 1.5 m between them, and one
    # grid point raised 6 m as a bridge deck is; lattice points must sit on the ground, but next to the raised point on the grid.
    # z 'fit' (--nav-obstacles-fit 1.0,1.0): the same with 4 m bulges, so the rebuilt quads must split to follow the ground.
    amp = 4.0 if z == 'fit' else 1.5
    ground_v = lambda x, y: 6 * np.sin(np.asarray(x) / 140.0) + 4 * np.cos(np.asarray(y) / 95.0) + 30 + amp * np.sin(np.pi * np.asarray(x) / nq) * np.sin(np.pi * np.asarray(y) / nq)
    ground = lambda x, y: float(ground_v(x, y))
    RAISED = (7, 7)                             # (i, j) grid point
    no.FIT[0] = (1.0, 1.0) if z == 'fit' else None   # the engine's window is |dz| < 1.5 both ways (0x3fce40)
    no.GROUND_V[0] = ground_v if z == 'fit' else None
    if z in ('ground', 'fit'):
        NH[RAISED[1], RAISED[0]] += 6.0
        no.GROUND[0] = ground
    else:
        no.GROUND[0] = None
    walk = np.ones((nres, nres), bool)
    walk[0, 5] = False                          # a hole in the grid (water) next to obstacles
    obs = []
    for k in range(int(70 * dens)):
        x, y = rng.uniform(40, nres * nq - 40, 2)
        r = rng.uniform(0.6, 3.0)
        obs.append(no.circle('rocks', 'r', x, y, r, n=6))
    for k in range(int(10 * dens)):
        x, y = rng.uniform(40, nres * nq - 40, 2)
        obs.append(no.rect('props', 'b', x, y, rng.uniform(0, math.pi), rng.uniform(0.6, 3.0), rng.uniform(0.4, 2.0)))
    for k in range(int(6 * dens)):             # fence runs: pieces 3.08 m along a line
        x, y, a = *rng.uniform(60, nres * nq - 60, 2), rng.uniform(0, math.pi)
        for m in range(-6, 7):
            if m == 0:
                continue                       # a gate
            obs.append(no.rect('hybrid', 'fence_old_a5', x + m * 3.08 * math.cos(a), y + m * 3.08 * math.sin(a), a, 1.54, no.FENCE_HW))
    keep_out = np.zeros((nres, nres), bool)
    keep_out[nres - 2:, nres - 2:] = True       # a settlement's corner
    kept = grid_mesh.GridMesh.kept_quads(NH, nq, walk)
    A, F, skipped = no.plan(obs, nq, kept, keep_out)
    keep = no.removed_mask(nres, A, F)
    navm = grid_mesh.GridMesh.build(NH, nq, walkable=walk & keep)
    n0 = len(navm.faces)
    st = no.bake(navm, A, F, obs, NH, nq, *lookups(navm), settlement_nav._add_face, log=lambda *a: None)
    faces = list(navm.faces)
    V = np.array(list(navm.vertices))
    E = list(navm.edges)
    fails = []
    # 1. edges: at most two faces each; each face's edges join its consecutive corners
    use = collections.Counter(e for f in faces for e in f['edges'])
    over = [e for e, c in use.items() if c > 2]
    if over:
        fails.append(f'{len(over)} edges with more than two faces')
    for fi, f in enumerate(faces):
        vs, es = f['verts'], f['edges']
        if not 3 <= len(vs) <= 4:   # (the engine's navmesh merge takes triangles and quads, as native navmeshes hold)
            fails.append(f'face {fi}: {len(vs)} corners')
        for k, e in enumerate(es):
            a, b = vs[k], vs[(k + 1) % len(vs)]
            if {E[e][1], E[e][2]} != {a, b}:
                fails.append(f'face {fi}: edge {e} does not join its corners')
                break
        p = V[vs][:, :2]
        area = 0.5 * float(np.sum(p[:, 0] * np.roll(p[:, 1], -1) - np.roll(p[:, 0], -1) * p[:, 1]))
        if area <= 0:
            fails.append(f'face {fi}: winds CW or is flat ({area:.4f})')
    # 2. T-junctions: a vertex strictly inside an edge that only one face uses
    cell = 4.0
    hv = collections.defaultdict(list)
    for k, (x, y, _) in enumerate(V):
        hv[(int(x // cell), int(y // cell))].append(k)
    tj = 0
    for e, c in use.items():
        if c != 1:
            continue
        a, b = E[e][1], E[e][2]
        pa, pb = V[a][:2], V[b][:2]
        lo, hi = np.minimum(pa, pb), np.maximum(pa, pb)
        for cx in range(int(lo[0] // cell), int(hi[0] // cell) + 1):
            for cy in range(int(lo[1] // cell), int(hi[1] // cell) + 1):
                for k in hv.get((cx, cy), ()):
                    if k in (a, b):
                        continue
                    q = V[k][:2]
                    ab, aq = pb - pa, q - pa
                    L2 = float(ab @ ab)
                    t = float(aq @ ab) / L2
                    if 1e-6 < t < 1 - 1e-6 and abs(ab[0] * aq[1] - ab[1] * aq[0]) / math.sqrt(L2) < 1e-4:
                        tj += 1
    if tj:
        fails.append(f'{tj} T-junctions on one-face edges')
    # 3. area: new faces + blocked cells = rebuilt quads
    new_area = 0.0
    for f in faces[n0:]:
        p = V[f['verts']][:, :2]
        new_area += 0.5 * float(np.sum(p[:, 0] * np.roll(p[:, 1], -1) - np.roll(p[:, 0], -1) * p[:, 1]))
    want = (len(A) + len(F)) * nq * nq
    if abs(new_area + st['blocked_m2'] - want) > 1.0:
        fails.append(f'area: faces {new_area:.0f} + blocked {st["blocked_m2"]} != quads {want:.0f}')
    # 4. no face over an obstacle's centre (of the obstacles cut)
    cut = {k for ks in A.values() for k in ks}
    covered = 0
    for k in cut:
        cx, cy = obs[k].poly.mean(0)
        for f in faces[n0:]:
            p = V[f['verts']][:, :2]
            if p[:, 0].min() <= cx <= p[:, 0].max() and p[:, 1].min() <= cy <= p[:, 1].max():
                d = np.roll(p, -1, 0) - p
                cr = d[:, 0] * (cy - p[:, 1]) - d[:, 1] * (cx - p[:, 0])
                if (cr >= 0).all():
                    covered += 1
                    break
    if covered:
        fails.append(f'{covered} obstacle centres under a face')
    # 4b. clearance: no new face within MARGIN of a cut obstacle's footprint (the agent's radius)
    boxes = []
    for f in faces[n0:]:
        p = V[f['verts']][:, :2]
        boxes.append((p.min(0), p.max(0), p))
    close, worst = 0, float('inf')
    for k in cut:
        P = obs[k].poly
        lo, hi = P.min(0) - no.MARGIN, P.max(0) + no.MARGIN
        for flo, fhi, p in boxes:
            if (fhi < lo).any() or (flo > hi).any():
                continue
            d = 0.0 if (_inside_convex(P.mean(0), p) or any(_inside_convex(q, P) for q in p)) else _seg_dist(P, p)
            worst = min(worst, d)
            if d < no.MARGIN - 1e-6:
                close += 1
    if close:
        fails.append(f'{close} faces within MARGIN of a footprint (closest {worst:.3f} m)')
    # 5. one piece: faces joined through shared edges
    by_edge = collections.defaultdict(list)
    for fi, f in enumerate(faces):
        for e in f['edges']:
            by_edge[e].append(fi)
    seen, stack = {0}, [0]
    while stack:
        fi = stack.pop()
        for e in faces[fi]['edges']:
            for fj in by_edge[e]:
                if fj not in seen:
                    seen.add(fj)
                    stack.append(fj)
    if len(seen) != len(faces):
        fails.append(f'{len(faces) - len(seen)} faces not joined to the rest')
    # 6. heights: the grid's points keep NH; with z 'ground', the new lattice points sit on the ground, except next to the
    # raised grid point (the grid's bilinear height there); with 'grid', every new point on the grid's bilinear height.
    def bil(x, y):
        fi, fj = y / nq, x / nq
        i0, j0 = min(int(fi), nres - 1), min(int(fj), nres - 1)
        ti, tj = fi - i0, fj - j0
        return float((NH[i0, j0] * (1 - tj) + NH[i0, j0 + 1] * tj) * (1 - ti) + (NH[i0 + 1, j0] * (1 - tj) + NH[i0 + 1, j0 + 1] * tj) * ti)
    new_v = {v for f in faces[n0:] for v in f['verts']}
    off, on_ground, by_raised = 0, 0, 0
    for v in new_v:
        x, y, zz = V[v]
        fx, fy = x / nq, y / nq
        if abs(fx - round(fx)) < 1e-6 and abs(fy - round(fy)) < 1e-6:
            want = NH[int(round(fy)), int(round(fx))]
        elif z in ('ground', 'fit') and not any((gi, gj) == RAISED for gi in {math.floor(fx), math.ceil(fx)} for gj in {math.floor(fy), math.ceil(fy)}):
            want = ground(x, y)
            on_ground += 1
        else:
            want = bil(x, y)
            by_raised += z in ('ground', 'fit')
        if abs(zz - want) > 0.01:
            off += 1
    if off:
        fails.append(f'{off} new vertices off their height ({z})')
    if z in ('ground', 'fit') and not on_ground:
        fails.append('no lattice point on the ground')
    st['z_check'] = f'{on_ground} on the ground, {by_raised} by the raised point'
    # 7. fit: no rebuilt face with the ground over 1 m above its plane or 1 m under (the faces by the raised point aside: the
    # grid's height there is the deck's, on purpose); report the faces before the fit for scale.
    if z == 'fit':
        over, near_raised = 0, 0
        for f in faces[n0:]:
            P = V[f['verts']]
            up, down = no.face_gap([tuple(p) for p in P], ground_v, 1.0)
            if up > 1.0 + 1e-6 or down > 1.0 + 1e-6:
                cx, cy = P[:, 0].mean() / nq, P[:, 1].mean() / nq
                if abs(cx - RAISED[0]) < 1.5 and abs(cy - RAISED[1]) < 1.5:
                    near_raised += 1
                else:
                    over += 1
        st['fit_check'] = f'{over} faces over (F included), {near_raised} by the raised point'
        if st.get('fit faces still over (rebuilt)', 0):
            fails.append(f"{st['fit faces still over (rebuilt)']} rebuilt faces still over the tolerance")
    data = nmg.write(navm, version=b'NMG8', prefixed=False)
    nmg.read(data, prefixed=False)
    print(f'seed {seed} ({mode}): {len(obs)} obstacles ({len(cut)} cut, skipped {dict(skipped)}), {len(A)} quads + {len(F)} neighbours; '
          f'{n0} grid faces + {len(faces) - n0} new ({dict(st)}); {len(data)} bytes; closest face to a footprint {worst:.2f} m')
    print('PASS' if not fails else 'FAIL: ' + '; '.join(fails[:12]))
    return not fails


if __name__ == '__main__':
    sys.exit(0 if main(int(sys.argv[1]) if len(sys.argv) > 1 else 1, sys.argv[2] if len(sys.argv) > 2 else 'outline',
                       float(sys.argv[3]) if len(sys.argv) > 3 else 1.0, sys.argv[4] if len(sys.argv) > 4 else 'grid') else 1)
