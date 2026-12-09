"""A city's navmesh (CITIES_1200.md 4.5 item 4): ONE settlement navmesh, in the town scene's own frame, made of
  - the core's authored faces (the native town's navmesh within its footprint radius, ids and gate passages as
    authored: the later bake keeps them exactly as it keeps any town's), and
  - a district grid of CELL m quads over the city out to its radius: walkable where the ground is dry and free, inside a
    placed block only where the block's own authored navmesh covered that spot in its source town (so every house is a
    hole, its yards and lanes are walkable, at the block's own heights), never on fillers, villas, landmarks or garden
    walls (a door left in each);
joined by the zipper strip of settlement_nav.build between the core's outer boundary loop and the grid's hole round it
(the same code that joins every settlement to the world grid). The result replaces the settlement's navmesh, and the
settlement's radius becomes the city's: the world grid's hole grows to it and the usual bake zips the city's outer
boundary to the world grid.
"""
import math

import numpy as np

CELL = 2.5          # m: the district grid
ZIP_GAP = 2.0       # m between the core's footprint and the grid's first cells
EDGE_MARGIN = 6.0   # m inside the city radius: the grid stops here (the world grid's hole is the radius itself)
WALL_HALF = 0.9     # m each side of a garden wall's line blocked
SHRINK = 0.6        # m a filler's, villa's or landmark's footprint is shrunk by (agents brush their walls)
CUT_BAND = 20.0     # m inside the core's radius: its boundary edges there whose face lies inwards are the cut (zipped)
ZIP_MAX = 12.0      # m: longest side of a zipper triangle (beyond: water or a wall between, left open)
GRID_BAND = 3       # cells beyond the grid's inner edge searched for its hole edges


class _CoreView:
    """The core as settlement_nav.build sees it in the sub-call: identity frame (scene metres), shifted by off."""

    def __init__(self, st, off):
        self.nav, self.center, self.radius, self.kind = st.nav, st.center, st.radius, 'town'
        self.dz = 0.0
        self.world = np.asarray(st.center, np.float64)   # with cx0 = cy0 = -off: the centre in the shifted frame

    def to_world(self, sx, sy):
        return np.asarray(sx, np.float64), np.asarray(sy, np.float64)


def _tri_cover(px, py, tris):
    """For points (px, py), the height of the first triangle covering each (nan where none)."""
    out = np.full(len(px), np.nan)
    for t in tris:
        (x1, y1, z1), (x2, y2, z2), (x3, y3, z3) = t
        den = (y2 - y3) * (x1 - x3) + (x3 - x2) * (y1 - y3)
        if abs(den) < 1e-9:
            continue
        a = ((y2 - y3) * (px - x3) + (x3 - x2) * (py - y3)) / den
        b = ((y3 - y1) * (px - x3) + (x1 - x3) * (py - y3)) / den
        c = 1 - a - b
        m = (a >= -1e-6) & (b >= -1e-6) & (c >= -1e-6) & np.isnan(out)
        out[m] = a[m] * z1 + b[m] * z2 + c[m] * z3
    return out


def build(st, layout, ground, wet, radius, blocks_by_id, nmg, log=print):
    """The city's navmesh (an nmg.NavMesh in scene coordinates) and stats. ground(x, y) / wet(x, y): the final ground in
    scene-equivalent metres (world height - dz) and whether it is under water, vectorised over arrays."""
    import settlement_nav
    import city_blocks as cb
    nav0 = st.nav
    c = np.asarray(st.center, np.float64)
    off = float(max(0.0, radius + 50.0 - min(c[0], c[1])))   # shifted frame: every coordinate positive
    n = int(math.ceil((max(c[0], c[1]) + off + radius + 50.0) / CELL)) + 2
    gi = np.arange(n) * CELL - off                   # vertex coordinates, scene frame
    GX, GY = np.meshgrid(gi, gi)                     # [j, i]
    cx_, cy_ = GX[:-1, :-1] + CELL / 2, GY[:-1, :-1] + CELL / 2   # cell centres
    d = np.hypot(cx_ - c[0], cy_ - c[1])
    walk = (d > st.radius + ZIP_GAP) & (d < radius - EDGE_MARGIN)
    # Water and the ground's heights (vertices).
    H = ground(GX.ravel(), GY.ravel()).reshape(GX.shape)
    walk &= ~wet(cx_.ravel(), cy_.ravel()).reshape(cx_.shape)
    stats = dict(cells=int(walk.sum()))
    # Blocks: walkable only where the block's own navmesh was, at its heights.
    Hb = np.full(GX.shape, np.nan)
    for b in layout.blocks:
        src = blocks_by_id[b['block']]
        o = b['outline']
        lo, hi = o.min(0), o.max(0)
        i0, i1 = max(0, int((lo[0] + off) / CELL)), min(n - 2, int((hi[0] + off) / CELL) + 1)
        j0, j1 = max(0, int((lo[1] + off) / CELL)), min(n - 2, int((hi[1] + off) / CELL) + 1)
        if i1 <= i0 or j1 <= j0:
            continue
        sub_x, sub_y = cx_[j0:j1 + 1, i0:i1 + 1], cy_[j0:j1 + 1, i0:i1 + 1]
        ins = cb.point_in_poly(sub_x, sub_y, o)
        R = np.array([[math.cos(b['rot']), -math.sin(b['rot'])], [math.sin(b['rot']), math.cos(b['rot'])]])
        sc = np.asarray(src['centre'], np.float64)
        tris = []
        for f in src['nav']:
            pts = np.asarray(f, np.float64)
            xy = (pts[:, :2] - sc) @ R.T + b['at']
            z = pts[:, 2] - src['ground'] + b['z']
            P = [(float(xy[k, 0]), float(xy[k, 1]), float(z[k])) for k in range(len(pts))]
            tris += [(P[0], P[k], P[k + 1]) for k in range(1, len(P) - 1)]
        cov = _tri_cover(sub_x[ins], sub_y[ins], tris)
        blk = walk[j0:j1 + 1, i0:i1 + 1]
        sel = np.zeros_like(ins)
        sel[ins] = np.isnan(cov)
        blk &= ~sel                                   # inside the block, no source navmesh: a house
        # Vertex heights inside the block: the block's navmesh where it covers, else the block's ground.
        vx, vy = GX[j0:j1 + 2, i0:i1 + 2], GY[j0:j1 + 2, i0:i1 + 2]
        vin = cb.point_in_poly(vx, vy, o)
        hv = _tri_cover(vx[vin], vy[vin], tris)
        hv[np.isnan(hv)] = b['z']
        sub = Hb[j0:j1 + 2, i0:i1 + 2]
        sub[vin] = hv
    Hv = np.where(np.isnan(Hb), H, Hb)
    # Fillers, villas, landmarks: their footprints (shrunk) are solid.
    for s_ in layout.singles:
        if not s_.get('solid', True):
            continue   # an arch, a gatehouse, an aqueduct: walked through or under
        if 'outline' in s_:
            o = s_['outline']
            cen = o.mean(0)
            o2 = cen + (o - cen) * np.maximum(0.0, 1.0 - SHRINK / max(1e-6, float(np.hypot(*(o - cen).T).max())))
            walk &= ~cb.point_in_poly(cx_, cy_, o2)
        elif s_.get('kind') in ('villa', 'landmark'):
            r = 6.0 if s_['kind'] == 'villa' else 3.0
            walk &= np.hypot(cx_ - s_['at'][0], cy_ - s_['at'][1]) > r
    # Garden walls: a band along each side, a door in the first.
    for gd in layout.gardens:
        w, dd = gd['size']
        ca, sa = math.cos(gd['theta']), math.sin(gd['theta'])
        lx = (cx_ - gd['at'][0]) * ca + (cy_ - gd['at'][1]) * sa
        ly = -(cx_ - gd['at'][0]) * sa + (cy_ - gd['at'][1]) * ca
        near_x = (np.abs(np.abs(lx) - w / 2) < WALL_HALF) & (np.abs(ly) <= dd / 2 + WALL_HALF)
        near_y = (np.abs(np.abs(ly) - dd / 2) < WALL_HALF) & (np.abs(lx) <= w / 2 + WALL_HALF)
        door = (np.abs(ly + dd / 2) < WALL_HALF + 0.1) & (np.abs(lx) < 1.8)
        walk &= ~((near_x | near_y) & ~door)
    stats['walkable'] = int(walk.sum())
    # The grid's faces first (vertex keys exactly as settlement_nav.build's zipper reads the grid: ('p', x, y, z)).
    m = nmg.NavMesh()
    m.trailer = nav0.trailer
    vmap, emap = {}, {}
    Hs = Hv.astype(np.float64)
    gp = lambda i, j: (round(i * CELL, 3), round(j * CELL, 3), round(float(Hs[j, i]), 3))   # noqa: E731 -- shifted frame
    for j, i in zip(*np.nonzero(walk)):
        pts = [gp(i, j), gp(i + 1, j), gp(i + 1, j + 1), gp(i, j + 1)]
        settlement_nav._add_face(m, [tuple(map(float, p)) for p in pts], vmap, emap, (2, 0, 0, 0, -1),
                                 keys=[('p',) + p for p in pts])
    stats['grid_faces'] = len(m.faces)
    # The core's authored faces, every scripted id (gates, ladders, wall grounds, siege layer) carried through
    # unchanged: the world bake picks them out of this navmesh as it does out of any town's (its keep_only / plain /
    # defer), so the sub-call maps its local groups straight back. settlement_nav.build only adds them here: its own
    # zipper joins the core's largest boundary loop, which round an island town is the wall line (Epicrotea: 118 m,
    # strips over the walls and the interior joined to the outside), so it gets no grid and the cut is zipped below.
    v0 = np.asarray(nav0.vertices, np.float64)
    dist0 = np.hypot(v0[:, 0] - c[0], v0[:, 1] - c[1])
    inside = dist0 <= st.radius
    kept = [f for f in nav0.faces if all(inside[i] for i in f['verts'])]
    scripted = sorted({f['ints'][2] for f in kept if f['ints'][2] >= settlement_nav.SPECIAL_ID})
    back = {3 + k: sid for k, sid in enumerate(scripted)}
    view = _CoreView(st, off)
    block0 = settlement_nav.ID_BLOCK
    settlement_nav.ID_BLOCK = len(scripted) + 4      # no cap on the scripted ids in this sub-call (restored below)
    try:
        _, _, zs = settlement_nav.build(view, nmg, -off, -off, Hs, CELL, np.zeros(Hs.shape, bool), priority=(),
                                        target=(m, vmap, emap), ids=lambda g: 0 if g in (1, 2) else back[g],
                                        keep_authored=lambda a, f: True, grid_quads=np.zeros(walk.shape, bool))
    finally:
        settlement_nav.ID_BLOCK = block0
    zip_stats = _zip_cut(m, vmap, emap, kept, v0, dist0, c, st.radius, off, walk, Hs, settlement_nav)
    stats.update(core_faces=zs['faces'], scripted=len(scripted), **zip_stats)
    # Back to scene coordinates.
    m.vertices = [(x - off, y - off, z) for x, y, z in m.vertices]
    for k in ('_edge_faces', '_face_keys'):
        m.__dict__.pop(k, None)
    stats['faces'] = len(m.faces)
    log(f"city navmesh {st.id}: {stats['faces']} faces ({stats['grid_faces']} district cells of {CELL:g} m, {stats['core_faces']} core, "
        f"{stats['zipper']} zipper on {stats['cut_chains']} cut arcs: {stats['zip_core_sides']} of {stats['cut_edges']} cut edges and "
        f"{stats['zip_grid_sides']} of {stats['grid_edges']} grid edges joined, {stats['zip_rejected']} strip triangles over {ZIP_MAX:g} m left out)")
    return m, stats


def _chains(edges):
    """Edges (pairs of hashable vertex keys) chained into open chains and loops: [[keys...]] (a loop repeats its start)."""
    adj = {}
    for u, v in edges:
        adj.setdefault(u, []).append(v); adj.setdefault(v, []).append(u)
    used, out = set(), []
    starts = [u for u in adj if len(adj[u]) == 1] + list(adj)
    for u0 in starts:
        for v0 in adj[u0]:
            if frozenset((u0, v0)) in used:
                continue
            ch, prev, cur = [u0], u0, v0
            used.add(frozenset((u0, v0)))
            while True:
                ch.append(cur)
                nxt = next((w for w in adj[cur] if w != prev and frozenset((cur, w)) not in used), None)
                if nxt is None:
                    break
                used.add(frozenset((cur, nxt)))
                prev, cur = cur, nxt
            out.append(ch)
    return out


def _angles(xy, cx, cy):
    """Unwrapped angles along a chain."""
    a = [math.atan2(xy[0][1] - cy, xy[0][0] - cx)]
    for k in range(1, len(xy)):
        t = math.atan2(xy[k][1] - cy, xy[k][0] - cx)
        a.append(a[-1] + math.remainder(t - a[-1], 2 * math.pi))
    return a


def _oriented(ch, xy, cx, cy):
    """The chain turned to run anticlockwise round (cx, cy), its angles kept from going back (a jagged edge steps back
    and forth)."""
    ta = _angles(xy, cx, cy)
    if ta[-1] < ta[0]:
        ch, xy = ch[::-1], xy[::-1]
        ta = _angles(xy, cx, cy)
    return ch, np.maximum.accumulate(np.asarray(ta))


def _zip_cut(m, vmap, emap, kept, v0, dist0, c, radius, off, walk, Hs, sn):
    """Strips between the core's cut arcs (its boundary edges in the last CUT_BAND m of its radius whose face lies
    inwards) and the district grid's inner hole edges in the same directions, walked together by angle: every
    triangle shares a real edge with one side and a spoke with its neighbour (the engine joins along identical edges
    only). Shifted frame (coordinates + off)."""
    cx, cy = c[0] + off, c[1] + off
    use, face_of = {}, {}
    for f in kept:
        n = len(f['verts'])
        for k in range(n):
            a, b = f['verts'][k], f['verts'][(k + 1) % n]
            e = (a, b) if a < b else (b, a)
            use[e] = use.get(e, 0) + 1
            face_of[e] = f
    cut = []
    for e, n_ in use.items():
        if n_ != 1:
            continue
        a, b = e
        if dist0[a] < radius - CUT_BAND or dist0[b] < radius - CUT_BAND:
            continue
        fc = v0[face_of[e]['verts'], :2].mean(0)
        mid = (v0[a, :2] + v0[b, :2]) / 2
        if math.hypot(fc[0] - c[0], fc[1] - c[1]) >= math.hypot(mid[0] - c[0], mid[1] - c[1]):
            continue   # the face lies outwards of the edge: a wall's or a shore's side, not the cut
        cut.append(e)
    P = lambda i: (float(v0[i, 0] + off), float(v0[i, 1] + off), float(v0[i, 2]))   # noqa: E731
    # The grid's inner hole edges: sides of kept cells facing the core whose neighbour is not kept.
    nj, ni = walk.shape
    r_in = radius + ZIP_GAP + GRID_BAND * CELL
    gp = lambda i, j: (round(i * CELL, 3), round(j * CELL, 3), round(float(Hs[j, i]), 3))   # noqa: E731
    kept_q = lambda i, j: 0 <= i < ni and 0 <= j < nj and bool(walk[j, i])   # noqa: E731
    gedges = []
    r_c = int(r_in / CELL) + 2
    ci, cj = int(cx / CELL), int(cy / CELL)
    for j in range(max(0, cj - r_c), min(nj, cj + r_c)):
        for i in range(max(0, ci - r_c), min(ni, ci + r_c)):
            if not walk[j, i]:
                continue
            dc = math.hypot((i + 0.5) * CELL - cx, (j + 0.5) * CELL - cy)
            if dc > r_in:
                continue
            for (pa, pb, i2, j2) in (((i, j), (i + 1, j), i, j - 1), ((i + 1, j), (i + 1, j + 1), i + 1, j),
                                     ((i + 1, j + 1), (i, j + 1), i, j + 1), ((i, j + 1), (i, j), i - 1, j)):
                if not kept_q(i2, j2) and math.hypot((i2 + 0.5) * CELL - cx, (j2 + 0.5) * CELL - cy) < dc:
                    gedges.append((gp(*pa), gp(*pb)))
    core_ch = [ch for ch in _chains(cut) if len(ch) >= 2]
    grid_ch = [ch for ch in _chains(gedges) if len(ch) >= 2]
    ints = (2, 0, 0, 0, -1)
    st_ = dict(cut_edges=len(cut), grid_edges=len(gedges), cut_chains=len(core_ch), grid_chains=len(grid_ch), zipper=0,
               zip_core_sides=0, zip_grid_sides=0, zip_rejected=0)
    cut_set = {frozenset(e) for e in cut}
    g_set = {frozenset(e) for e in gedges}

    def tri(pts, keys):
        if sn._cw(*pts):
            pts, keys = pts[::-1], keys[::-1]
        if max(math.dist(pts[k][:2], pts[(k + 1) % 3][:2]) for k in range(3)) > ZIP_MAX:
            st_['zip_rejected'] += 1
            return False
        return sn._add_face(m, pts, vmap, emap, ints, keys=keys, min_area=0.01)
    G = [_oriented(ch, [g[:2] for g in ch], cx, cy) for ch in grid_ch]
    for ch in core_ch:
        A, tA = _oriented(ch, [P(i)[:2] for i in ch], cx, cy)
        for gch, tg in G:
            tg2 = tg + 2 * math.pi * round((tA[0] + tA[-1] - tg[0] - tg[-1]) / (4 * math.pi))   # onto the arc's turn
            lo, hi = max(tA[0], tg2[0]), min(tA[-1], tg2[-1])
            if hi - lo <= 1e-6:
                continue
            ia = [k for k in range(len(A)) if lo - 1e-9 <= tA[k] <= hi + 1e-9]
            ib = [k for k in range(len(gch)) if lo - 1e-9 <= tg2[k] <= hi + 1e-9]
            # one vertex beyond each end too, so the strip reaches the overlap's ends
            ia = list(range(max(0, ia[0] - 1), min(len(A), ia[-1] + 2))) if ia else [int(np.argmin(np.abs(tA - lo)))]
            ib = list(range(max(0, ib[0] - 1), min(len(gch), ib[-1] + 2))) if ib else [int(np.argmin(np.abs(tg2 - lo)))]
            if len(ia) + len(ib) < 3:
                continue
            i = o = 0
            while i < len(ia) - 1 or o < len(ib) - 1:
                a_, g_ = A[ia[i]], gch[ib[o]]
                if o >= len(ib) - 1 or (i < len(ia) - 1 and tA[ia[i + 1]] <= tg2[ib[o + 1]]):
                    a2 = A[ia[i + 1]]
                    if tri([P(a_), tuple(map(float, g_)), P(a2)], [('a', a_), ('p',) + g_, ('a', a2)]):
                        st_['zipper'] += 1
                        st_['zip_core_sides'] += frozenset((a_, a2)) in cut_set
                    i += 1
                else:
                    g2 = gch[ib[o + 1]]
                    if tri([P(a_), tuple(map(float, g_)), tuple(map(float, g2))], [('a', a_), ('p',) + g_, ('p',) + g2]):
                        st_['zipper'] += 1
                        st_['zip_grid_sides'] += frozenset((g_, g2)) in g_set
                    o += 1
    return st_
