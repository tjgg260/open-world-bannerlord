"""Settlement navmesh for native scenes, loaded per settlement at runtime (the scene's own navmesh is the countryside
grid with a hole at each settlement):

  cwe_s_<id>_all   the settlement's authored navmesh (siege variant) + a bridge strip to the grid hole, as ONE piece in
                   SCENE coordinates (attach at the identity frame). The engine joins a runtime piece only to the
                   scene's static navmesh, never to another runtime piece, so the settlement must not be split up.
                   group 1 = interior (attach unconnected); group 2 = footprint ring + bridge (attach connected: the
                   bridge's grid-side edges are identical to the grid hole's, which is what joins the settlement to the
                   countryside); groups 3..49 = scripted faces (gates first), stats['specials']['all'] = {local: authored}.
"""
import math
import numpy as np

import port_nav

SPECIAL_ID = 100   # authored face ids from here up are scripted faces (gates, ladders, siege towers)
ID_BLOCK = 50      # Mission.GetNextDynamicNavMeshIdStart() hands out 50 ids per imported navmesh piece


def _new(nmg, trailer):
    m = nmg.NavMesh()
    m.trailer = trailer
    return m


def _add_face(m, pts, vmap, emap, ints, keys=None, min_area=0.0):
    """pts: list of (x, y, z) in CCW order (seen from +Z). keys: per-point identity for vertex sharing (default: the
    position rounded to 1 mm). A face is skipped if it is degenerate (repeated corner, area < min_area), a duplicate,
    or would give an edge a third face -- each of those shows up in-game as "Corrupted face found in navigation mesh"."""
    keys = keys or [(round(p[0], 3), round(p[1], 3), round(p[2], 3)) for p in pts]
    if len(set(keys)) < 3:
        return False
    if min_area > 0:
        a = sum(pts[k][0] * pts[(k + 1) % len(pts)][1] - pts[(k + 1) % len(pts)][0] * pts[k][1] for k in range(len(pts))) / 2
        if a < min_area:
            return False
    ekeys = [tuple(sorted((keys[k], keys[(k + 1) % len(keys)]))) for k in range(len(keys))]
    faces_of = m.__dict__.setdefault('_edge_faces', {})
    fkey = tuple(sorted(keys))
    seen = m.__dict__.setdefault('_face_keys', set())
    if fkey in seen or any(faces_of.get(e, 0) >= 2 for e in ekeys):
        return False
    seen.add(fkey)
    vs = []
    for p, key in zip(pts, keys):
        if key not in vmap:
            vmap[key] = len(m.vertices)
            m.vertices.append(p)
        vs.append(vmap[key])
    es = []
    for k, ek in enumerate(ekeys):
        faces_of[ek] = faces_of.get(ek, 0) + 1
        if ek not in emap:
            emap[ek] = len(m.edges)
            m.edges.append((-1, vs[k], vs[(k + 1) % len(vs)], -1, -1, 0))
        es.append(emap[ek])
    m.faces.append(dict(verts=vs, edges=es, ints=ints, flag=0))
    return True


STRIP_MAX = 200.0   # longest bridge-strip side, m (a town loop can sit ~90 m inside the grid hole: town_K3)
PATH_MAX = 8        # hole edges between two of the fallback's picked vertices that are walked as real grid edges
ARC_MAX = 300.0     # degrees: a fallback hole covering less than this is zipped to the facing part of the town loop only


def kept_faces(st):
    """How many of the settlement's authored navmesh faces lie wholly inside its footprint (what build() bakes)."""
    nav = getattr(st, 'nav', None)
    if nav is None or not nav.faces:
        return 0
    v = np.array(nav.vertices, dtype=np.float64)
    inside = np.hypot(v[:, 0] - st.center[0], v[:, 1] - st.center[1]) <= st.radius
    return sum(1 for f in nav.faces if all(inside[i] for i in f['verts']))


def build(st, nmg, cx0, cy0, grid_heights, grid_quad, grid_ok, ring_width=8.0, priority=(), target=None, ids=None, keep_only=None,
          keep_authored=None, plain=(), defer=(), grid_quads=None):
    """The settlement's navmesh as ONE runtime piece, in scene coordinates: ({'all': bytes}, None, stats).
    The engine joins a runtime navmesh piece only to the scene's static navmesh, never to another runtime piece, so the
    settlement is not split up: its authored faces (group 1 interior, attached unconnected; group 2 the footprint's
    outer ring, connected), its scripted faces (groups 3..49: gates first, then ladders / siege towers; mapping in
    stats['specials']['all']) and the bridge strip to the grid hole (group 2, connected -- it is what joins the
    settlement to the countryside) all go in one file, the bridge sharing the authored boundary's own vertices.
    grid_heights/grid_ok: the scene grid navmesh heights and per-vertex 'kept' mask (indexed [j, i], i * quad).
    target=(mesh, vmap, emap): write into that mesh instead (baking into the scene navmesh: vmap/emap pre-seeded with the
    grid's vertices ('p', x, y, z) and edges around the hole, so the bridge joins the grid's own edges); ids maps the
    group ids above (1, 2, 3..49) to the face ids written. keep_only: if given, the only scripted ids kept; faces with
    any other scripted id are dropped (ladder / siege-tower faces, gate faces that exist only while a gate is shut)."""
    nav = st.nav
    v = np.array(nav.vertices, dtype=np.float64)
    wx, wy = st.to_world(v[:, 0], v[:, 1])
    sx, sy, sz = wx - cx0, wy - cy0, v[:, 2] + st.dz
    dist = np.hypot(v[:, 0] - st.center[0], v[:, 1] - st.center[1])
    inside = dist <= st.radius
    faces = [f for f in nav.faces if all(inside[i] for i in f['verts'])]
    if (getattr(st, 'hybrid', None) or {}).get('moat'):
        # The hybrid's moat (hybrid_build.moat_plan): the authored faces over its water are left out (a hole along it).
        import hybrid_build
        wet_ = hybrid_build.moat_mask(st, np.array([v[f['verts'], :2].mean(0) for f in faces]).reshape(-1, 2))
        faces = [f for f, w_ in zip(faces, wet_) if not w_]
    # defer: scripted ids held back (the siege layer's faces, baked after every settlement as one block each): returned in
    # stats['deferred'] as (points, ints, vertex keys) for the caller to add with this settlement's vertex and edge maps.
    held = [f for f in faces if f['ints'][2] in defer] if defer else []
    if keep_only is not None:
        faces = [f for f in faces if f['ints'][2] < SPECIAL_ID or f['ints'][2] in keep_only or f['ints'][2] in plain]
    if defer:
        faces = [f for f in faces if f['ints'][2] not in defer]

    # --- authored faces ------------------------------------------------------------------------------------
    m, vmap, emap = target if target else (_new(nmg, nav.trailer), {}, {})
    ids = ids or (lambda g: g)
    faces0 = len(m.faces)
    stats_kept = [0]
    # plain: scripted ids baked as ordinary faces (a wall's intact ground strips: walkable in peacetime).
    scripted = sorted({f['ints'][2] for f in faces if f['ints'][2] >= SPECIAL_ID and f['ints'][2] not in plain}, key=lambda i: (i not in priority, i))
    local = {sid: 3 + k for k, sid in enumerate(scripted[:ID_BLOCK - 3])}
    for f in faces:
        ints = list(f['ints'])
        # The authored upgrade-level mask (e.g. level_3 + siege) names levels this scene doesn't have; faces outside the
        # scene's active levels are left out of pathfinding. The variant was already chosen: valid at every level.
        ints[4] = -1
        if ints[2] in local:
            ints[2] = ids(local[ints[2]])
        elif keep_authored is not None and 0 < ints[2] < SPECIAL_ID and keep_authored(ints[2], f):
            stats_kept[0] += 1   # an authored id kept as is (keep_authored)
        else:
            ints[2] = ids(2 if any(dist[i] > st.radius - ring_width for i in f['verts']) else 1)
        _add_face(m, [(float(sx[i]), float(sy[i]), float(sz[i])) for i in f['verts']], vmap, emap, tuple(ints),
                  keys=[('a', i) for i in f['verts']])
    authored_faces = len(m.faces) - faces0

    # --- bridge --------------------------------------------------------------------------------------------
    # Every triangle shares a REAL edge with one side (the engine joins navmesh only along identical edges):
    #   one triangle per authored outer-boundary edge (apex: nearest grid-hole vertex), and
    #   one triangle per grid-hole boundary edge (apex: nearest authored boundary vertex).
    use = {}
    for f in faces:
        n = len(f['verts'])
        for k in range(n):
            a, b = f['verts'][k], f['verts'][(k + 1) % n]
            key = (a, b) if a < b else (b, a)
            use[key] = use.get(key, 0) + 1
    boundary = [(a, b) for (a, b), c in use.items() if c == 1]
    inner_edges = [(a, b) for a, b in boundary if dist[a] > st.radius - 25.0 and dist[b] > st.radius - 25.0]
    if not inner_edges and boundary:
        # The authored navmesh ends well inside the footprint: its own outermost boundary instead.
        reach = max(min(dist[a], dist[b]) for a, b in boundary)
        inner_edges = [(a, b) for a, b in boundary if dist[a] > reach - 25.0 and dist[b] > reach - 25.0]
    H, W = grid_ok.shape
    cxs = st.world[0] - cx0; cys = st.world[1] - cy0
    ci, cj = int(cxs / grid_quad), int(cys / grid_quad)
    if grid_quads is not None:
        # The grid's own quads (GridMesh.kept_quads: walkable AND not too steep): the hole edges are real grid edges.
        kept = lambda i, j: 0 <= i < W - 1 and 0 <= j < H - 1 and bool(grid_quads[j, i])
    else:
        kept = lambda i, j: 0 <= i < W - 1 and 0 <= j < H - 1 and grid_ok[j, i] and grid_ok[j, i + 1] and grid_ok[j + 1, i] and grid_ok[j + 1, i + 1]
    gp = lambda i, j: (i * grid_quad, j * grid_quad, float(grid_heights[j, i]))
    outer_edges = []
    # The grid's hole edges within the footprint + 3 quads; where there are none (steep or wet ground round the
    # settlement), further out, a quad at a time, up to 12 quads.
    for ring in range(3, 13):
        r_cells = int((st.radius + (ring + 1) * grid_quad) / grid_quad)
        i0, i1 = max(0, ci - r_cells), min(W - 1, ci + r_cells)
        j0, j1 = max(0, cj - r_cells), min(H - 1, cj + r_cells)
        for j in range(j0, j1):
            for i in range(i0, i1):
                if not kept(i, j):
                    continue
                # quad (i, j); sides: bottom (j), right (i+1), top (j+1), left (i); neighbour across each side
                for (pa, pb, ni, nj) in (((i, j), (i + 1, j), i, j - 1), ((i + 1, j), (i + 1, j + 1), i + 1, j),
                                         ((i + 1, j + 1), (i, j + 1), i, j + 1), ((i, j + 1), (i, j), i - 1, j)):
                    if not kept(ni, nj):
                        mx_, my_ = (pa[0] + pb[0]) * grid_quad / 2, (pa[1] + pb[1]) * grid_quad / 2
                        if math.hypot(mx_ - cxs, my_ - cys) < st.radius + ring * grid_quad:
                            outer_edges.append((gp(*pa), gp(*pb)))
        if outer_edges:
            break
    bridge = 0
    joined = 0   # strip sides that are the grid's own hole edges (target emap): what joins the settlement to the grid
    joined_town = 0   # strip sides that are the town's own boundary edges
    grid_sides = 0    # strip sides on the grid's hole edges (joined when the grid is the target)
    loop_sizes = None
    rejected = [0, 0]   # strip triangles left out: a side over STRIP_MAX; refused by _add_face's guards
    if boundary and outer_edges:
        # A zipper strip between two ordered loops (2026-10-21): the town's own outer boundary loop (its boundary edges
        # chained; the loop of largest area) and the grid hole's loop round the settlement (the hole edges chained; the
        # loop holding the centre). Both are walked together by arc length, one triangle a step: every inner side is a
        # town boundary edge, every outer side a grid hole edge, neighbours share a spoke -- one piece, joined all round.
        # (Two nearest-point fans met only where their choices coincided: ~130 settlements were islands; an angle
        # zipper over envelope points broke on jagged villages.) Sides over STRIP_MAX m are left out.
        ints = (2, 0, ids(2), 0, -1)
        pos = lambda p: ('p', round(p[0], 3), round(p[1], 3), round(p[2], 3))   # tagged like ('a', i) so keys stay sortable
        cx_w, cy_w = st.world[0] - cx0, st.world[1] - cy0
        P = lambda i: (float(sx[i]), float(sy[i]), float(sz[i]))

        def loops(edges):
            adj = {}
            for u, v in edges:
                adj.setdefault(u, []).append(v); adj.setdefault(v, []).append(u)
            used, out = set(), []
            for u0, v0 in edges:
                if frozenset((u0, v0)) in used:
                    continue
                loop, prev, cur = [u0], u0, v0
                used.add(frozenset((u0, v0)))
                while cur != u0:
                    loop.append(cur)
                    nxt = next((w for w in adj[cur] if w != prev and frozenset((cur, w)) not in used), None)
                    if nxt is None:
                        break
                    used.add(frozenset((cur, nxt)))
                    prev, cur = cur, nxt
                if len(loop) >= 3:
                    out.append(loop)
            return out

        def area(xy):
            return 0.5 * sum(xy[k][0] * xy[(k + 1) % len(xy)][1] - xy[(k + 1) % len(xy)][0] * xy[k][1] for k in range(len(xy)))

        def holds(xy, x, y):
            c = False
            for k in range(len(xy)):
                (x1, y1), (x2, y2) = xy[k], xy[(k + 1) % len(xy)]
                if (y1 > y) != (y2 > y) and x < x1 + (y - y1) * (x2 - x1) / (y2 - y1):
                    c = not c
            return c
        # The town's main piece (an authored navmesh can be several pieces): its faces' boundary loops only.
        piece = {}
        for f in faces:
            vs_ = f['verts']
            for v_ in vs_:
                piece.setdefault(v_, v_)
        def root(x):
            r_ = x
            while piece.get(r_, r_) != r_:
                r_ = piece[r_]
            while piece.get(x, x) != r_ and x != r_:
                piece[x], x = r_, piece[x]
            return r_
        for f in faces:
            vs_ = f['verts']
            for v_ in vs_[1:]:
                ra_, rb_ = root(vs_[0]), root(v_)
                if ra_ != rb_:
                    piece[rb_] = ra_
        size = {}
        for f in faces:
            r_ = root(f['verts'][0]); size[r_] = size.get(r_, 0) + 1
        main_piece = max(size, key=size.get) if size else None
        town_loops = [lp for lp in loops(boundary) if root(lp[0]) == main_piece]
        grid_loops = loops([(a_, b_) for a_, b_ in outer_edges])
        I = max(town_loops, key=lambda lp: abs(area([P(i)[:2] for i in lp])), default=None)
        around = [lp for lp in grid_loops if holds([g[:2] for g in lp], cx_w, cy_w)]
        O = min(around, key=lambda lp: abs(area([g[:2] for g in lp])), default=None)
        fallback = O is None
        if O is None:
            # No hole loop round the centre (the hole runs into water or steep ground: town_K3): every hole-edge vertex,
            # the innermost per 2 degrees round the centre, in angle order.
            bins = {}
            for g in {p_ for e in outer_edges for p_ in e}:
                d_ = math.hypot(g[0] - cx_w, g[1] - cy_w)
                b_ = int((math.atan2(g[1] - cy_w, g[0] - cx_w) + math.pi) / math.radians(2.0))
                if b_ not in bins or d_ < bins[b_][0]:
                    bins[b_] = (d_, g)
            O = [g for _, g in sorted(bins.values(), key=lambda dg: math.atan2(dg[1][1] - cy_w, dg[1][0] - cx_w))] or None
            if O:
                # Between two picked vertices that are not grid neighbours, the hole edges' own short path between them
                # (at most PATH_MAX edges): the strip's outer sides are then real grid edges there and join (x2 2026-10-25:
                # town_A5 and castle_N7 had strips of 197 and 460 faces joined nowhere -- picks 2 degrees apart at 200 m
                # out are ~7 m apart only on a straight hole edge, and further where it meanders).
                adj_ = {}
                for u_, v_ in outer_edges:
                    adj_.setdefault(u_, set()).add(v_); adj_.setdefault(v_, set()).add(u_)

                def hole_path(a_, b_):
                    if b_ in adj_.get(a_, ()):
                        return []
                    prev_, front_ = {a_: None}, [a_]
                    for _ in range(PATH_MAX):
                        nxt_ = []
                        for u_ in front_:
                            for w_ in adj_.get(u_, ()):
                                if w_ not in prev_:
                                    prev_[w_] = u_
                                    nxt_.append(w_)
                        if b_ in prev_:
                            out_, c_ = [], prev_[b_]
                            while c_ != a_:
                                out_.append(c_)
                                c_ = prev_[c_]
                            return out_[::-1]
                        front_ = nxt_
                    return []
                O = [w_ for k_, g in enumerate(O) for w_ in [g] + hole_path(g, O[(k_ + 1) % len(O)])]
        loop_sizes = (len(I) if I else 0, len(O) if O else 0, len(town_loops), len(grid_loops), len(around),
                      round(float(np.median([math.hypot(P(i)[0] - cx_w, P(i)[1] - cy_w) for i in I])), 1) if I else None,
                      round(float(np.median([math.hypot(g[0] - cx_w, g[1] - cy_w) for g in O])), 1) if O else None)
        arc = None
        arc_info = None
        if I and O and fallback:
            # The fallback's hole vertices may cover only an arc (a sea castle's grid ends at the shore: x2's castle_N7,
            # its 28 hole vertices on the landward 1/4 turn). Zipping the whole town loop to them stretched every
            # triangle away from the arc past STRIP_MAX (538 rejected, no grid side). Under ARC_MAX the strip is the
            # part of the town loop facing the arc, zipped to it as two open chains by angle across the arc.
            ang_ = sorted(math.atan2(g[1] - cy_w, g[0] - cx_w) for g in O)
            gaps_ = [(ang_[(k + 1) % len(ang_)] - ang_[k]) % (2 * math.pi) for k in range(len(ang_))]
            kg_ = max(range(len(gaps_)), key=gaps_.__getitem__)
            span_ = 2 * math.pi - gaps_[kg_]
            if len(O) >= 2 and span_ < math.radians(ARC_MAX):
                arc = (ang_[(kg_ + 1) % len(ang_)], span_)
                # The town loop's longest unbroken run inside the arc (+2 degrees): a castle outline that does not
                # sweep round its centre left runs of 1-7 vertices from a first-miss walk (x2: castle_S7, V4, V5, V7
                # and four ports cut off); under 3 vertices the whole-loop zipper is kept (it joined them).
                s0_ = arc[0]
                offs_ = [(math.atan2(P(v_)[1] - cy_w, P(v_)[0] - cx_w) - s0_) % (2 * math.pi) for v_ in I]
                offs_ = [0.0 if o_ > 2 * math.pi - math.radians(2.0) else o_ for o_ in offs_]
                inside_ = [o_ <= span_ + math.radians(2.0) for o_ in offs_]
                best_, cur_, start_ = (0, 0), 0, 0
                if all(inside_):
                    best_ = (len(I), 0)
                else:
                    k1_ = inside_.index(False)
                    for k in range(1, len(I) + 1):
                        idx_ = (k1_ + k) % len(I)
                        if inside_[idx_]:
                            if cur_ == 0:
                                start_ = idx_
                            cur_ += 1
                            if cur_ > best_[0]:
                                best_ = (cur_, start_)
                        else:
                            cur_ = 0
                run_ = [I[(best_[1] + k) % len(I)] for k in range(best_[0])]
                if len(run_) < 3:
                    arc = None
                else:
                    if offs_[I.index(run_[0])] > offs_[I.index(run_[-1])]:
                        run_.reverse()
                    arc_run = run_
            arc_info = ['arc' if arc else 'full', round(math.degrees(span_))]
        if I and O and arc:
            s_, span_ = arc
            ixy = [P(i)[:2] for i in I]
            if area(ixy) < 0:
                I.reverse(); ixy.reverse()
            def off(xy):
                # angle past the arc's start; a jagged outline's step just behind the start counts as the start
                o_ = (math.atan2(xy[1] - cy_w, xy[0] - cx_w) - s_) % (2 * math.pi)
                return 0.0 if o_ > 2 * math.pi - math.radians(2.0) else o_
            # O from its vertex nearest the arc's start, in the order it was built (by angle, hole paths between)
            k0 = min(range(len(O)), key=lambda k: off(O[k][:2]) if off(O[k][:2]) <= span_ + 1e-6 else 99.0)
            Oc = O[k0:] + O[:k0]
            Oc = [g for g in Oc if off(g[:2]) <= span_ + 1e-6]
            # the town loop's run facing the arc (its longest unbroken run inside it, ordered along the arc)
            Ic = arc_run

            def tparams(xys):
                out, hi = [], 0.0
                for xy in xys:
                    o_ = off(xy)
                    hi = max(hi, o_ if o_ <= span_ + math.radians(2.0) else hi)
                    out.append(min(1.0, hi / span_) if span_ > 0 else 0.0)
                return out
            ti, to = tparams([P(v_)[:2] for v_ in Ic]), tparams([g[:2] for g in Oc])
            town_edges = {tuple(sorted(e)) for e in boundary}

            def tri(pts, keys):
                if _cw(*pts):
                    pts, keys = pts[::-1], keys[::-1]
                if max(math.dist(pts[k][:2], pts[(k + 1) % 3][:2]) for k in range(3)) > STRIP_MAX:
                    rejected[0] += 1
                    return False
                if st.kind == 'port' and port_nav.over_water(pts):   # no strip over open water (port_nav.py)
                    rejected[0] += 1
                    return False
                if port_nav.over_lake(pts):                          # nor over a lake or river (island towns)
                    rejected[0] += 1
                    return False
                ok_ = _add_face(m, pts, vmap, emap, ints, keys=keys, min_area=0.05)
                rejected[1] += not ok_
                return ok_
            arc_info += [len(Ic), len(Oc)]
            i = o = 0
            nI, nO = len(Ic), len(Oc)
            while i < nI - 1 or o < nO - 1:
                ci_, co_ = Ic[i], Oc[o]
                if o >= nO - 1 or (i < nI - 1 and ti[i + 1] <= to[o + 1]):
                    ni_ = Ic[i + 1]
                    ok = tri([P(ci_), tuple(map(float, co_)), P(ni_)], [('a', ci_), pos(co_), ('a', ni_)])
                    joined_town += bool(ok and tuple(sorted((ci_, ni_))) in town_edges)
                    i += 1
                else:
                    no_ = Oc[o + 1]
                    ok = tri([P(ci_), tuple(map(float, co_)), tuple(map(float, no_))], [('a', ci_), pos(co_), pos(no_)])
                    if ok:
                        grid_sides += 1
                        joined += tuple(sorted((pos(co_), pos(no_)))) in emap
                    o += 1
                bridge += bool(ok)
        elif I and O:
            ixy = [P(i)[:2] for i in I]; oxy = [g[:2] for g in O]
            if area(ixy) < 0:
                I.reverse(); ixy.reverse()
            if area(oxy) < 0:
                O.reverse(); oxy.reverse()
            # start both where the town loop starts, by angle round the centre
            a0 = math.atan2(ixy[0][1] - cy_w, ixy[0][0] - cx_w)
            k0 = min(range(len(O)), key=lambda k: abs(math.remainder(math.atan2(oxy[k][1] - cy_w, oxy[k][0] - cx_w) - a0, 2 * math.pi)))
            O = O[k0:] + O[:k0]; oxy = oxy[k0:] + oxy[:k0]

            def params(xy):
                # Each vertex's angle round the centre, unwrapped along the loop and kept from going back (a jagged
                # boundary steps back and forth): the two loops are paired by direction, not by length run (an
                # arc-length pairing joined points far apart round a castle's 1,400-vertex outline).
                a_ = [math.atan2(xy[0][1] - cy_w, xy[0][0] - cx_w)]
                for k in range(1, len(xy)):
                    t_ = math.atan2(xy[k][1] - cy_w, xy[k][0] - cx_w)
                    a_.append(a_[-1] + math.remainder(t_ - a_[-1], 2 * math.pi))
                out, hi = [], a_[0]
                for v_ in a_:
                    hi = max(hi, v_)
                    out.append(min(1.0, (hi - a_[0]) / (2 * math.pi)))
                return out + [1.0]
            ti, to = params(ixy), params(oxy)
            town_edges = {tuple(sorted(e)) for e in boundary}

            def tri(pts, keys):
                if _cw(*pts):
                    pts, keys = pts[::-1], keys[::-1]
                if max(math.dist(pts[k][:2], pts[(k + 1) % 3][:2]) for k in range(3)) > STRIP_MAX:
                    rejected[0] += 1
                    return False
                if st.kind == 'port' and port_nav.over_water(pts):   # no strip over open water (port_nav.py)
                    rejected[0] += 1
                    return False
                if port_nav.over_lake(pts):                          # nor over a lake or river (island towns)
                    rejected[0] += 1
                    return False
                ok_ = _add_face(m, pts, vmap, emap, ints, keys=keys, min_area=0.05)
                rejected[1] += not ok_
                return ok_
            i = o = 0
            nI, nO = len(I), len(O)
            while i < nI or o < nO:
                ci_, co_ = I[i % nI], O[o % nO]
                if o >= nO or (i < nI and ti[i + 1] <= to[o + 1]):
                    ni_ = I[(i + 1) % nI]
                    ok = tri([P(ci_), tuple(map(float, co_)), P(ni_)], [('a', ci_), pos(co_), ('a', ni_)])
                    joined_town += bool(ok and tuple(sorted((ci_, ni_))) in town_edges)
                    i += 1
                else:
                    no_ = O[(o + 1) % nO]
                    ok = tri([P(ci_), tuple(map(float, co_)), tuple(map(float, no_))], [('a', ci_), pos(co_), pos(no_)])
                    if ok:
                        grid_sides += 1
                        joined += tuple(sorted((pos(co_), pos(no_)))) in emap
                    o += 1
                bridge += bool(ok)
    deferred = [([(float(sx[i]), float(sy[i]), float(sz[i])) for i in f['verts']], list(f['ints']), [('a', i) for i in f['verts']])
                for f in held]
    stats = dict(deferred=deferred, tiles=1, faces=authored_faces, kept_ids=stats_kept[0], inner_edges=len(inner_edges), outer_edges=len(outer_edges),
                 bridge_faces=bridge, joined_edges=joined, joined_town=joined_town, grid_sides=grid_sides, loops=loop_sizes, arc=locals().get('arc_info'), rejected=tuple(rejected), specials={'all': {lo: sid for sid, lo in local.items()}} if local else {})
    return ({} if target else {'all': nmg.write(m)}), None, stats


def _cw(p, q, r):
    return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0]) < 0
