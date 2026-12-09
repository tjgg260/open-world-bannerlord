"""Ports' navmesh joined to the world (naval lane, 2026-10-21).

A port (settlements.load ports=True: kind 'port', the town's shipyard scene at its port position) stands mostly over
water, and its authored navmesh covers only its quay -- ~40 m of a 110-170 m footprint. The grid hole was cut over the
whole footprint (build_native_scene.grid_heights), so the quay's dry ground round the authored faces had no navmesh, the
grid's nearest hole edges were 320-475 m out, and the zipper's strip sides all went over STRIP_MAX: 14 of 29 ports were
islands (world lane census, side-session-notes/ports-navmesh-bridge.md).

Here, for a port:
  hole_mask   the grid is cut only where the port's own navmesh is -- grid points within MARGIN of one of its kept
              authored vertices, or inside one of its faces -- so the dry quay round it keeps the grid and the zipper's
              hole loop sits a quad or two out;
  over_water  a bridge-strip triangle whose middle is over open water (ground DEEP m under the sea level) is
              left out: on a coast the hole loop is only the landward arc, and its ends must not be joined to the port
              across open water (no walking on the sea).
A port with no dry ground round its quay stays an island: reachable by ship only, as it should be.
"""
import math

import numpy as np

MARGIN = 40.0      # m round the port's authored vertices that the grid leaves to it (a 32 m quad plus some)
SEA = None         # the world's sea level: set by build_native_scene.grid_heights before the bake
GRID = None        # (NH, quad): the grid heights in scene coordinates, set with SEA
DEEP = 1.0         # m under the sea at a strip triangle's middle: open water
LAKE = None        # (WL, quad): the water fill's level at the grid points (-inf dry), set with GRID after the fill
REACH = 16         # grid quads past the footprint a port's dry ground must join over land (the world beyond)


def _kept_world(t):
    """The port's kept authored faces (wholly inside its footprint) as world-coordinate polygons, and their vertices."""
    nav = getattr(t, 'nav', None)
    if nav is None or not nav.faces:
        return [], np.zeros((0, 2))
    v = np.array(nav.vertices, dtype=np.float64)
    inside = np.hypot(v[:, 0] - t.center[0], v[:, 1] - t.center[1]) <= t.radius
    wx, wy = t.to_world(v[:, 0], v[:, 1])
    wx, wy = np.asarray(wx, dtype=np.float64), np.asarray(wy, dtype=np.float64)
    faces = [f['verts'] for f in nav.faces if all(inside[i] for i in f['verts'])]
    used = sorted({i for f in faces for i in f})
    pts = np.stack([wx[used], wy[used]], -1) if used else np.zeros((0, 2))
    polys = [np.stack([wx[f], wy[f]], -1) for f in faces]
    return polys, pts


def hole_mask(t, gx2, gy2, dry):
    """Grid points (world coordinates gx2, gy2) cut for a port: those its own navmesh takes (near its authored vertices
    or inside its faces), and every other footprint point not joined over dry ground (dry, 4-neighbour) to the grid
    outside the footprint -- a pocket of grid inside it would only be a little island the strip joined the port to.
    No pocket joined: the whole footprint, as for any settlement."""
    foot = np.hypot(gx2 - t.world[0], gy2 - t.world[1]) <= t.radius
    cut = np.zeros(gx2.shape, bool)
    polys, pts = _kept_world(t)
    if not len(pts):
        return foot
    near = np.hypot(gx2 - t.world[0], gy2 - t.world[1]) <= t.radius + MARGIN
    boxes = [(p[:, 0].min(), p[:, 0].max(), p[:, 1].min(), p[:, 1].max()) for p in polys]
    for j, i in np.argwhere(near):
        x, y = gx2[j, i], gy2[j, i]
        if np.min(np.hypot(pts[:, 0] - x, pts[:, 1] - y)) <= MARGIN:
            cut[j, i] = True
            continue
        for p, (x0, x1, y0, y1) in zip(polys, boxes):
            if x0 <= x <= x1 and y0 <= y <= y1 and _inside(p, x, y):
                cut[j, i] = True
                break
    # Keep only footprint points reached from outside it over dry, uncut points.
    js, is_ = np.nonzero(foot)
    j0, j1 = max(0, js.min() - REACH), min(gx2.shape[0] - 1, js.max() + REACH)
    i0, i1 = max(0, is_.min() - REACH), min(gx2.shape[1] - 1, is_.max() + REACH)
    ok = dry[j0:j1 + 1, i0:i1 + 1] & ~cut[j0:j1 + 1, i0:i1 + 1]
    fw = foot[j0:j1 + 1, i0:i1 + 1]
    # Seeds: dry points on the window's own border (the land beyond, REACH quads out), so a pocket of the footprint
    # that is only an islet with the sea round it is cut.
    edge = np.zeros(ok.shape, bool); edge[0, :] = edge[-1, :] = edge[:, 0] = edge[:, -1] = True
    seen = ok & edge
    stack = list(zip(*np.nonzero(seen)))
    while stack:
        j, i = stack.pop()
        for a, b in ((j + 1, i), (j - 1, i), (j, i + 1), (j, i - 1)):
            if 0 <= a < ok.shape[0] and 0 <= b < ok.shape[1] and ok[a, b] and not seen[a, b]:
                seen[a, b] = True
                stack.append((a, b))
    pocket = fw & ~seen
    cut[j0:j1 + 1, i0:i1 + 1] |= pocket
    return cut


def _inside(poly, x, y):
    c = False
    n = len(poly)
    for k in range(n):
        x1, y1 = poly[k]; x2, y2 = poly[(k + 1) % n]
        if (y1 > y) != (y2 > y) and x < x1 + (y - y1) * (x2 - x1) / (y2 - y1):
            c = not c
    return c


def _ground(x, y):
    """Grid height at a scene point (the grid's own lattice: point (i, j) at i * quad, j * quad)."""
    NH, q = GRID
    gx, gy = x / q, y / q
    i0 = min(max(int(math.floor(gx)), 0), NH.shape[1] - 2)
    j0 = min(max(int(math.floor(gy)), 0), NH.shape[0] - 2)
    tx, ty = min(max(gx - i0, 0.0), 1.0), min(max(gy - j0, 0.0), 1.0)
    return float((NH[j0, i0] * (1 - tx) + NH[j0, i0 + 1] * tx) * (1 - ty) + (NH[j0 + 1, i0] * (1 - tx) + NH[j0 + 1, i0 + 1] * tx) * ty)


def over_water(pts):
    """A strip triangle (scene coordinates) over water: its middle or a side's middle on ground under the sea.
    False when the sea level or the grid is unknown (then nothing is left out)."""
    if SEA is None or GRID is None:
        return False
    # The middle only, and clearly under water: a side's middle on the port's own boundary can be a quay edge or a
    # pier's (water below it, the side itself walkable), which joins the strip's halves.
    x, y = (pts[0][0] + pts[1][0] + pts[2][0]) / 3, (pts[0][1] + pts[1][1] + pts[2][1]) / 3
    return _ground(x, y) < SEA - DEEP


def over_lake(pts):
    """A strip triangle (scene coordinates) over a lake or a river (the water fill's bodies): its middle under DEEP m of
    their water. The zipper laid strips across the lake round island towns (162 of 1,351 on S5's offline Epicrotea,
    CITIES_1200 4.5.1); a causeway or ford stays (the fill leaves the roads' ground dry). False when unknown."""
    if LAKE is None or GRID is None:
        return False
    WL, q = LAKE
    x, y = (pts[0][0] + pts[1][0] + pts[2][0]) / 3, (pts[0][1] + pts[1][1] + pts[2][1]) / 3
    w = WL[min(max(int(round(y / q)), 0), WL.shape[0] - 1), min(max(int(round(x / q)), 0), WL.shape[1] - 1)]
    return bool(np.isfinite(w)) and w - _ground(x, y) > DEEP
