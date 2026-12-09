r"""Recast-style outlines for nav_obstacles' cut. The idea came via the top session, 2026-11-07; the user: "pass the recast
idea on". A rebuilt quad's free cells on the 1 m lattice become outlines. Each outline is simplified on its free side only
(a hole may grow, never shrink, so the MARGIN clearance holds). The free ground is triangulated as a polygon with holes
(bridges, then ear clipping), and triangle pairs merge into strictly convex quads. Points are integer lattice points
throughout, so every geometric test is exact. This replaces build 71's rectangles and fans (hy0n: 220,152 fan triangles,
+41 % faces on the twin's).

Steps, for one quad's free mask [y, x]:
  no_checkers   block one cell of every 2 x 2 checkerboard, so outlines are simple loops that never touch
  loops         trace the outlines, free on the left (outer loops CCW, holes CW); straight runs collapse to their ends
  simplify      Douglas-Peucker; a chord may pass skipped corners only on their hole side (up to tol cells), and points on
                the quad's border stay
  valid         no two segments of the quad's loops meet except consecutive ones at their shared end
  triangulate   holes bridged to their outer loop (a visible vertex, nearest first), then ears cut
  merge_quads   triangle pairs into strictly convex quads, longest shared edge first"""
import numpy as np


def cross(o, a, b):
    return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])


def area2(loop):
    """Twice the signed area (CCW positive)."""
    s = 0
    for k in range(len(loop)):
        (x0, y0), (x1, y1) = loop[k - 1], loop[k]
        s += x0 * y1 - x1 * y0
    return s


def no_checkers(free):
    """free [y, x] with one free cell of every checkerboard (two free cells meeting only at a corner) blocked."""
    fr = free.copy()
    while True:
        a, b, c, d = fr[:-1, :-1], fr[:-1, 1:], fr[1:, :-1], fr[1:, 1:]
        m1 = a & d & ~b & ~c
        m2 = b & c & ~a & ~d
        if not (m1.any() or m2.any()):
            return fr
        ys, xs = np.nonzero(m1)
        fr[ys, xs] = False
        ys, xs = np.nonzero(m2)
        fr[ys, xs + 1] = False


def loops(free, ox, oy):
    """The outlines of the free cells [y, x] (the quad's n x n lattice cells; ox, oy its lower-left lattice point, so the
    loops are in global lattice points), free on the left. Needs no_checkers first: then every point starts at most one
    outline edge (two only at a checkerboard), and the loops are simple and disjoint."""
    n = free.shape[0]
    pad = np.zeros((n + 2, n + 2), bool)
    pad[1:-1, 1:-1] = free
    nxt = {}
    ys, xs = np.nonzero(free)
    for y, x in zip(ys.tolist(), xs.tolist()):
        py, px = y + 1, x + 1
        if not pad[py - 1, px]:
            nxt[(x, y)] = (x + 1, y)
        if not pad[py, px + 1]:
            nxt[(x + 1, y)] = (x + 1, y + 1)
        if not pad[py + 1, px]:
            nxt[(x + 1, y + 1)] = (x, y + 1)
        if not pad[py, px - 1]:
            nxt[(x, y + 1)] = (x, y)
    out = []
    while nxt:
        p0, p = nxt.popitem()
        pts = [p0]
        while p != p0:
            pts.append(p)
            p = nxt.pop(p)
        m = len(pts)
        keep = [pts[k] for k in range(m) if cross(pts[k - 1], pts[k], pts[(k + 1) % m]) != 0]
        out.append([(ox + x, oy + y) for x, y in keep])
    return out


def _give_up(a, b, p):
    """How far the chord a -> b passes p on p's hole side (the chord's left is free: p right of it gives free ground up;
    p left of it means the chord cuts into the hole: inf). Distance to the segment, not the line."""
    s = cross(a, b, p)
    if s > 0:
        return float('inf')
    ex, ey = b[0] - a[0], b[1] - a[1]
    L2 = ex * ex + ey * ey
    t = max(0.0, min(1.0, ((p[0] - a[0]) * ex + (p[1] - a[1]) * ey) / L2)) if L2 else 0.0
    dx, dy = p[0] - (a[0] + t * ex), p[1] - (a[1] + t * ey)
    return (dx * dx + dy * dy) ** 0.5


def simplify(loop, fixed, tol):
    """loop with corners dropped where a chord passes them on their hole side by at most tol (lattice cells). fixed(p):
    points that stay (the quad's border). Returns the raw loop if the result would be degenerate."""
    m = len(loop)
    if m <= 4:
        return loop
    anchors = [k for k in range(m) if fixed(loop[k])]
    if len(anchors) < 2:
        k0 = anchors[0] if anchors else 0
        p0 = loop[k0]
        k1 = max(range(m), key=lambda k: (loop[k][0] - p0[0]) ** 2 + (loop[k][1] - p0[1]) ** 2)
        anchors = sorted({k0, k1})
    keep = set(anchors)
    for s, e in zip(anchors, anchors[1:] + [anchors[0] + m]):
        stack = [(s, e)]
        while stack:
            a, b = stack.pop()
            if b - a < 2:
                continue
            A, B = loop[a % m], loop[b % m]
            worst, wk = tol, None
            for k in range(a + 1, b):
                g = _give_up(A, B, loop[k % m])
                if g > worst:
                    worst, wk = g, k
            if wk is not None:
                keep.add(wk % m)
                stack += [(a, wk), (wk, b)]
    out = [loop[k] for k in sorted(keep)]
    if len(out) < 3 or (area2(out) > 0) != (area2(loop) > 0) or area2(out) == 0:
        return loop
    return out


def valid(lps):
    """True when no two segments of the loops meet, except consecutive segments of one loop at their shared end (and those
    don't fold back on each other)."""
    segs, ids = [], []
    for li, lp in enumerate(lps):
        m = len(lp)
        for k in range(m):
            a, b = lp[k], lp[(k + 1) % m]
            segs.append((a[0], a[1], b[0], b[1]))
            ids.append((li, k, m))
            c = lp[(k + 2) % m]
            if cross(a, b, c) == 0 and (b[0] - a[0]) * (c[0] - b[0]) + (b[1] - a[1]) * (c[1] - b[1]) <= 0:
                return False                                       # a spike: the outline doubles back
    S = np.array(segs, np.int64)
    if len(S) < 3:
        return True
    ax, ay, bx, by = (S[:, i][:, None] for i in range(4))
    cx, cy, dx, dy = (S[:, i][None, :] for i in range(4))

    def orient(px, py, qx, qy, rx, ry):
        return np.sign((qx - px) * (ry - py) - (qy - py) * (rx - px))
    o1, o2 = orient(ax, ay, bx, by, cx, cy), orient(ax, ay, bx, by, dx, dy)
    o3, o4 = orient(cx, cy, dx, dy, ax, ay), orient(cx, cy, dx, dy, bx, by)

    def on(px, py, qx, qy, rx, ry, o):                             # r on segment p-q (o: orient(p, q, r) == 0)
        return (o == 0) & (np.minimum(px, qx) <= rx) & (rx <= np.maximum(px, qx)) & (np.minimum(py, qy) <= ry) & (ry <= np.maximum(py, qy))
    meet = ((o1 * o2 < 0) & (o3 * o4 < 0)) | on(ax, ay, bx, by, cx, cy, o1) | on(ax, ay, bx, by, dx, dy, o2) | \
        on(cx, cy, dx, dy, ax, ay, o3) | on(cx, cy, dx, dy, bx, by, o4)
    n = len(S)
    meet[np.arange(n), np.arange(n)] = False
    li = np.array([i[0] for i in ids])
    k = np.array([i[1] for i in ids])
    m = np.array([i[2] for i in ids])
    same = li[:, None] == li[None, :]
    nb = same & (((k[:, None] + 1) % m[:, None] == k[None, :]) | ((k[None, :] + 1) % m[None, :] == k[:, None]))
    return not (meet & ~nb).any()


def _in_wedge(u, v, w, d):
    """Direction d from vertex v lies strictly inside the polygon's angle at v (prev u, next w; the inside on the left)."""
    e1 = (w[0] - v[0], w[1] - v[1])
    e0 = (u[0] - v[0], u[1] - v[1])
    c = e1[0] * e0[1] - e1[1] * e0[0]
    a = e1[0] * d[1] - e1[1] * d[0]                                # d left of e1
    b = d[0] * e0[1] - d[1] * e0[0]                                # e0 left of d
    if c > 0:
        return a > 0 and b > 0
    if c < 0:
        return a > 0 or b > 0
    return a > 0 if (e1[0] * e0[0] + e1[1] * e0[1]) < 0 else False


def _bridge_blocked(M, P, S):
    """The segment M-P meets a segment of S (k, 4) anywhere but at M or P."""
    if not len(S):
        return False
    cx, cy, dx, dy = S[:, 0], S[:, 1], S[:, 2], S[:, 3]

    def orient(px, py, qx, qy, rx, ry):
        return np.sign((qx - px) * (ry - py) - (qy - py) * (rx - px))
    o1, o2 = orient(M[0], M[1], P[0], P[1], cx, cy), orient(M[0], M[1], P[0], P[1], dx, dy)
    o3, o4 = orient(cx, cy, dx, dy, M[0], M[1]), orient(cx, cy, dx, dy, P[0], P[1])
    proper = (o1 * o2 < 0) & (o3 * o4 < 0)

    def strictly_on(px, py, qx, qy, rx, ry, o):                    # r on p-q, not at p or q
        inside = (np.minimum(px, qx) <= rx) & (rx <= np.maximum(px, qx)) & (np.minimum(py, qy) <= ry) & (ry <= np.maximum(py, qy))
        return (o == 0) & inside & ~((rx == px) & (ry == py)) & ~((rx == qx) & (ry == qy))
    hit = proper | strictly_on(M[0], M[1], P[0], P[1], cx, cy, o1) | strictly_on(M[0], M[1], P[0], P[1], dx, dy, o2) | \
        strictly_on(cx, cy, dx, dy, M[0], M[1], o3) | strictly_on(cx, cy, dx, dy, P[0], P[1], o4)
    return bool(hit.any())


def _segments(*lps):
    out = []
    for lp in lps:
        m = len(lp)
        out += [(lp[k][0], lp[k][1], lp[(k + 1) % m][0], lp[(k + 1) % m][1]) for k in range(m)]
    return np.array(out, np.int64).reshape(-1, 4)


def triangulate(outer, holes):
    """Triangles (CCW point triples) covering the CCW loop outer minus the CW loops holes (inside it, disjoint)."""
    poly = list(outer)
    pending = sorted((list(h) for h in holes), key=lambda h: -max(p[0] for p in h))
    while pending:
        h = pending.pop(0)
        S = _segments(poly, h, *pending)
        mi = max(range(len(h)), key=lambda k: (h[k][0], h[k][1]))
        M = h[mi]
        hp, hn = h[mi - 1], h[(mi + 1) % len(h)]
        order = sorted(range(len(poly)), key=lambda k: (poly[k][0] - M[0]) ** 2 + (poly[k][1] - M[1]) ** 2)
        for k in order:
            P = poly[k]
            if P == M:
                continue
            if not _in_wedge(hp, M, hn, (P[0] - M[0], P[1] - M[1])):
                continue
            if not _in_wedge(poly[k - 1], P, poly[(k + 1) % len(poly)], (M[0] - P[0], M[1] - P[1])):
                continue
            if _bridge_blocked(M, P, S):
                continue
            break
        else:
            raise ValueError('no bridge for a hole')
        poly = poly[:k + 1] + h[mi:] + h[:mi] + [M] + poly[k:]
    return _earclip(poly)


def _earclip(pts):
    idx = list(range(len(pts)))
    tris = []
    k, stall = 0, 0
    while len(idx) > 3:
        m = len(idx)
        a, b, c = idx[(k - 1) % m], idx[k % m], idx[(k + 1) % m]
        A, B, C = pts[a], pts[b], pts[c]
        ear = cross(A, B, C) > 0
        if ear:
            for t in idx:
                q = pts[t]
                if q == A or q == B or q == C:
                    continue
                if cross(A, B, q) >= 0 and cross(B, C, q) >= 0 and cross(C, A, q) >= 0:
                    ear = False
                    break
        if ear:
            tris.append((A, B, C))
            del idx[k % m]
            k = (k - 1) % (m - 1)
            stall = 0
        else:
            k = (k + 1) % m
            stall += 1
            if stall > m:
                raise ValueError(f'no ear among {m} corners')
    A, B, C = (pts[t] for t in idx)
    if cross(A, B, C) > 0:
        tris.append((A, B, C))
    elif cross(A, B, C) < 0:
        raise ValueError('the last triangle winds CW')
    return tris


def merge_quads(tris):
    """Faces (3 or 4 points, CCW): triangle pairs sharing an edge joined where the quad is strictly convex."""
    by_edge = {}
    for t, (a, b, c) in enumerate(tris):
        for u, v in ((a, b), (b, c), (c, a)):
            by_edge.setdefault((u, v), t)
    cands = []
    for (u, v), t in by_edge.items():
        s = by_edge.get((v, u))
        if s is not None and t < s:
            cands.append(((u[0] - v[0]) ** 2 + (u[1] - v[1]) ** 2, u, v, t, s))
    cands.sort(key=lambda c: -c[0])
    used = set()
    faces = []
    for _, u, v, t, s in cands:
        if t in used or s in used:
            continue
        T, S2 = tris[t], tris[s]
        w = next(p for p in T if p != u and p != v)                # t: u -> v -> w
        d = next(p for p in S2 if p != u and p != v)               # s: v -> u -> d
        q = [u, d, v, w]
        if all(cross(q[i - 1], q[i], q[(i + 1) % 4]) > 0 for i in range(4)):
            used.update((t, s))
            faces.append(q)
    faces += [list(tr) for t, tr in enumerate(tris) if t not in used]
    return faces


def inside(loop, p):
    """p strictly inside the loop (p not on it), by ray crossing."""
    x, y = p
    c = False
    m = len(loop)
    for k in range(m):
        (x0, y0), (x1, y1) = loop[k - 1], loop[k]
        if (y0 > y) != (y1 > y):
            if (x1 - x0) * (y - y0) > (x - x0) * (y1 - y0) if y1 > y0 else (x1 - x0) * (y - y0) < (x - x0) * (y1 - y0):
                c = not c
    return c
