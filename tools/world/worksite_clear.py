"""--worksite-clear-pieces (S5 11-30, off by default): no work site's spot under a placed piece.

WorkLife lays each countryside work site's spots on a ring round its point, turned by the site's facing (WorkSites.Layout,
ported in inspector/spawned.site_layout). The rows are written late in the build (native_worksites, after the land growth's farm
pieces and our own buildings stand), and nothing checked the ring against them: vc13's gate plan (R-134) had olive site 17's
basket, carrots and barrel (village_V6_3) 100 % inside an lg farmhouse at window (727,4746).
Here a site whose ring holds a spot within MARGIN of a piece's footprint is turned in STEP-degree steps until none does; its number,
point and radius stay (the game's keys are 'site<number>...'). A site no turn clears is left as it is and counted."""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MARGIN = 1.5      # m a spot keeps from a footprint (a worker and his prop)
STEP = 15.0       # degrees a turn


def _near_poly(p, poly, margin):
    """True where point p lies inside poly or within margin of its sides."""
    x, y = p
    inside = False
    n = len(poly)
    for i in range(n):
        (x0, y0), (x1, y1) = poly[i], poly[(i + 1) % n]
        if (y0 > y) != (y1 > y) and x < (x1 - x0) * (y - y0) / (y1 - y0) + x0:
            inside = not inside
        dx, dy = x1 - x0, y1 - y0
        L2 = dx * dx + dy * dy
        t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, ((x - x0) * dx + (y - y0) * dy) / L2))
        if math.hypot(x - (x0 + t * dx), y - (y0 + t * dy)) <= margin:
            return True
    return inside


def _push_out(p, polys, margin, tries=4):
    """p moved by the least distance that puts it MARGIN + 0.25 m outside every poly (out past the nearest side of the one it is in
    or by, again if that lands it by another): (x, y), or None if 'tries' moves do not clear it."""
    x, y = p
    for _ in range(tries):
        hit = next((q for q in polys if _near_poly((x, y), q, margin)), None)
        if hit is None:
            return x, y
        best = None
        n = len(hit)
        c = hit.mean(0)
        for i in range(n):
            (x0, y0), (x1, y1) = hit[i], hit[(i + 1) % n]
            dx, dy = x1 - x0, y1 - y0
            L = math.hypot(dx, dy)
            if L < 1e-9:
                continue
            nx, ny = dy / L, -dx / L                       # the side's normal, turned outward (away from the centre)
            if (x0 - c[0]) * nx + (y0 - c[1]) * ny < 0:
                nx, ny = -nx, -ny
            t = max(0.0, min(1.0, ((x - x0) * dx + (y - y0) * dy) / (L * L)))
            qx, qy = x0 + t * dx, y0 + t * dy
            d = (x - qx) * nx + (y - qy) * ny              # signed: < 0 inside
            need = margin + 0.25 - d
            if best is None or need < best[0]:
                best = (need, nx, ny)
        x, y = x + best[1] * best[0], y + best[2] * best[0]
    return (x, y) if not any(_near_poly((x, y), q, margin) for q in polys) else None


def _site(line, number, prefabs):
    """A native_worksites row as spawned.site_rows reads it (None: a row WorkLife does not lay out here)."""
    f = line.split('\t')
    try:
        x, y, z, deg = float(f[1]), float(f[2]), float(f[3]), float(f[4])
    except (ValueError, IndexError):
        return None
    if len(f) < 6:
        return None
    kind = f[0].strip().lower()
    try:
        r = float(f[6]) if len(f) > 6 and float(f[6]) > 1.0 else 7.0
    except ValueError:
        r = 7.0
    crop = f[7].strip().lower() if len(f) > 7 else ''
    if kind not in prefabs[0] and not (kind == 'field' and crop in prefabs[1]):
        return None
    a = math.radians(deg)
    return dict(number=number, kind=kind, at=(x, y, z), facing=(-math.sin(a), math.cos(a)), village=f[5].strip(), radius=r,
                crop=crop, furlong=f[8].strip() if len(f) > 8 else '', deg=deg, fields=f)


def clear(rows, polys, log=print, prefabs=None):
    """rows: native_worksites lines (no header); polys: [(n, 2) footprints] in the rows' frame. -> (rows, turned, stuck)."""
    sys.path.insert(0, os.path.join(HERE, 'inspector'))
    import spawned
    pre = prefabs or spawned.site_prefabs()
    P =[np.asarray(p, np.float64) for p in polys if len(p) >= 3]
    if not P:
        return list(rows), 0, 0
    C = np.array([p.mean(0) for p in P])
    R = np.array([float(np.hypot(*(p - p.mean(0)).T).max()) for p in P])
    out, turned, stuck, points = [], 0, 0, 0
    for k, line in enumerate(rows):
        s = _site(line, k, pre)
        if s is None:
            out.append(line)
            continue
        reach = s['radius'] + 5.0 + MARGIN
        near = np.nonzero(np.hypot(C[:, 0] - s['at'][0], C[:, 1] - s['at'][1]) <= reach + R)[0]
        if not len(near):
            out.append(line)
            continue
        moved = False
        if any(_near_poly(s['at'][:2], P[j], MARGIN) for j in near):
            # (R-134 11-30: the point inside a farmhouse turns its workers to face the wall: off it first, least distance)
            q = _push_out(s['at'][:2], [P[j] for j in near], MARGIN)
            if q is not None:
                s = dict(s, at=(q[0], q[1], s['at'][2]))
                moved = True
                points += 1

        def hits(deg):
            a = math.radians(deg)
            t = dict(s, facing=(-math.sin(a), math.cos(a)))
            g = lambda xs, ys: np.full(np.shape(xs), t['at'][2] - 0.3)   # noqa: E731  (every spot at the site's own height)
            return sum(1 for _pf, (x, y, _z), _l, _i in spawned.site_layout(t, g, pre)
                       if any(_near_poly((x, y), P[j], MARGIN) for j in near))
        def emit(deg):
            f = list(s['fields'])
            if moved:
                f[1], f[2] = f"{s['at'][0]:.1f}", f"{s['at'][1]:.1f}"
            if deg is not None:
                f[4] = f'{deg:.1f}'
            out.append('\t'.join(f) if (moved or deg is not None) else line)
        if not hits(s['deg']):
            emit(None)
            continue
        best = None
        for n in range(1, int(360 / STEP)):
            d = (s['deg'] + n * STEP) % 360.0
            if not hits(d):
                best = d
                break
        if best is None:
            stuck += 1
            emit(None)
            continue
        emit(best)
        turned += 1
    log(f'work sites: {points} points moved off a piece, {turned} turned clear of the placed pieces, {stuck} with a spot no turn '
        f'clears (--worksite-clear-pieces)')
    return out, turned, stuck
