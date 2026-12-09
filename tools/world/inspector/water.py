"""The world inspector's water rules (R-132 M2; plan 8.1): W3 pinched sections and streaked rapids, W4 banks that do not meet
the water, W5 straight (lattice) shore runs, W6 still-water planes (buried, edges hanging over lower ground), W7 sea where it
should not be, W10 drawn water against the played water field, W11 cut-off ports and rivers that end nowhere, W12 bridges.
W1, W2, W8 and W9 are in rules.py. Thresholds are the constants below and in tools/design/RULES.md.

Inputs (scene metres): water_ribbons (the rivers' sections), water_planes (still water), water_field (what the game plays),
native_bridges, native_settlements, the fine and coarse grounds and the sea level. A window build's rivers and coasts near its
edge are labelled window-only (57-62 % of a window's river length differs from the full map: memory note window-river-network)."""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
import grounds  # noqa: E402
from rules import Result, ribbons  # noqa: E402

NL, TAB = chr(10), chr(9)
W3_PINCH, W3_SLOPE = 0.30, 0.15
W4_HANG, W4_WALL, W4_WALL_DEG = 0.3, 2.0, 60.0
W5_RUN = 25.0
W6_HANG = 0.3                 # a plane's edge over ground lower by this: the sheet's straight edge shows
W6_HANG_SHARE = 0.10          # more than this share of its edge hanging: a finding; over half: a fail
W7_MIN_M2, W7_TOWN = 200.0, 0.05
W10_TOL = 0.02
W11_EDGE = 300.0              # a reach ending within this of the window's edge: window-only
W11_LAKE = 60.0               # a reach ending within this of a plane at its level (0.5 m): it ends in a lake
W11_JOIN = 40.0               # a reach ending within this of another reach's section at its level (1 m): it joins that river
W12_SPAN, W12_CLEAR, W12_RAMP_DEG, W12_RAMP_LEN = 200.0, 1.0, 20.0, 10.0
EDGE_M = 200.0                # window-only: within this of the window's edge


def window_size(M, scene):
    p = os.path.join(M, f'terrain_fine_{scene}', 'meta.txt')
    if not os.path.exists(p):
        return None
    meta = dict(l.split(' ', 1) for l in open(p, encoding='utf-8').read().splitlines() if ' ' in l)
    return int(meta['nodes']) * float(meta['node_size'])


def near_edge(x, y, size, d=EDGE_M):
    return size is not None and (x < d or y < d or x > size - d or y > size - d)


def field(M, scene):
    import water_field as wf
    p = os.path.join(M, f'water_field_{scene}.bin')
    return wf.Reader(open(p, 'rb').read()) if os.path.exists(p) else None


def planes(M, scene):
    """water_planes rows: (cx, cy, level, sx, sy) of the flat ones (water_field.flat_planes; sloped sheets and falls left out)."""
    import water_field as wf
    p = os.path.join(M, f'water_planes_{scene}.tsv')
    return [(cx, cy, z, sx, sy) for cx, cy, sx, sy, z in wf.flat_planes(p)] if os.path.exists(p) else []


def reaches(S):
    """The sections grouped by reach, in order."""
    out = {}
    for s in S:
        out.setdefault(s['reach'], []).append(s)
    return out


def _seg_cross(p, q, r, s):
    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    d1, d2, d3, d4 = cross(r, s, p), cross(r, s, q), cross(p, q, r), cross(p, q, s)
    return ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0))


def read_sections(M, scene):
    """ribbons() plus each section's bank points (lx, ly), (rx, ry)."""
    S = ribbons(M, scene)
    p = os.path.join(M, f'water_ribbons_{scene}.tsv')
    i = 0
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        S[i]['l'] = (float(f[6]), float(f[7]))
        S[i]['r'] = (float(f[8]), float(f[9]))
        i += 1
    return S


# ---------------------------------------------------------------------------------------------------------------- W3

def w3(M, scene):
    """Pinched quads and streaked rapids, between neighbouring sections of a reach: an inner (bank) edge under 30 % of the centre
    spacing is a finding; the two bank edges crossing (a bow tie) fails; a water slope over 15 % with no fall at either end is a
    finding."""
    r = Result('W3', 'pinched quads, bow ties, streaked rapids')
    for reach, ss in reaches(read_sections(M, scene)).items():
        for a, b in zip(ss, ss[1:]):
            r.cov['eligible'] += 1
            d = math.hypot(b['x'] - a['x'], b['y'] - a['y'])
            if d < 1e-3:
                r.cov['exempt'] += 1          # a fall's head and foot share a place: W2's
                continue
            r.cov['judged'] += 1
            obj = f"reach {reach} sections {a['k']}-{b['k']}"
            place = f"({b['x']:.0f},{b['y']:.0f})"
            el = math.hypot(b['l'][0] - a['l'][0], b['l'][1] - a['l'][1])
            er = math.hypot(b['r'][0] - a['r'][0], b['r'][1] - a['r'][1])
            if (_seg_cross(a['l'], b['l'], a['r'], b['r']) or _seg_cross(a['l'], a['r'], b['l'], b['r'])) and not (a['fall'] or b['fall']):
                r.add('fail', obj, place, f'the banks cross between the sections (a bow tie): left edge {el:.1f} m, right {er:.1f} m, centres {d:.1f} m apart',
                      key=f"bow/{reach}/{a['k']}/{b['k']}")
            elif min(el, er) < W3_PINCH * d:
                r.add('finding', obj, place, f"pinched: the inner bank edge {min(el, er):.1f} m against {d:.1f} m between the centres",
                      key=f"pinch/{reach}/{a['k']}/{b['k']}")
            slope = (a['W'] - b['W']) / d
            if slope > W3_SLOPE and not (a['fall'] or b['fall']):
                r.add('finding', obj, place, f'a {slope:.0%} water slope away from a fall (a streaked rapid)', key=f"slope/{reach}/{a['k']}")
    return r


# ---------------------------------------------------------------------------------------------------------------- W4

def slope_deg(G, x, y, h=2.0):
    zx = (G.at(np.array([x + h]), np.array([y])) - G.at(np.array([x - h]), np.array([y])))[0] / (2 * h)
    zy = (G.at(np.array([x]), np.array([y + h])) - G.at(np.array([x]), np.array([y - h])))[0] / (2 * h)
    return math.degrees(math.atan(math.hypot(zx, zy))) if zx == zx and zy == zy else float('nan')


def w4(M, scene, ground='fine'):
    """Banks that do not meet the water, at both bank points of every section: the ground under the water's edge by over 0.3 m
    fails (the sheet's edge hangs over lower ground); the ground over 2 m above it at a slope over 60 deg is a bare wall (a
    finding). Labelled window-only near the window's edge."""
    r = Result('W4' + ('c' if ground == 'coarse' else ''), f'banks that do not meet the water ({ground} ground)')
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    size = window_size(M, scene)
    for s in read_sections(M, scene):
        if s['z'] is None:
            continue
        for side, (bx, by), z in (('left', s['l'], s['z'][0]), ('right', s['r'], s['z'][4])):
            r.cov['eligible'] += 1
            g = float(G.at(np.array([bx]), np.array([by]))[0])
            if g != g:
                r.cant(f"reach {s['reach']} section {s['k']} {side}", f'({bx:.0f},{by:.0f})', f'no {ground} ground at the bank point', key=f"{s['reach']}/{s['k']}/{side}")
                continue
            r.cov['judged'] += 1
            tag = ' (window-only: near the edge)' if near_edge(bx, by, size) else ''
            obj = f"reach {s['reach']} section {s['k']} {side} bank"
            if g < z - W4_HANG:
                r.add('fail', obj, f'({bx:.0f},{by:.0f})', f'the ground {z - g:.2f} m under the water\'s edge ({z:.2f} m): the sheet hangs over the bank{tag}',
                      key=f"hang/{s['reach']}/{s['k']}/{side}")
            elif g > z + W4_WALL:
                sl = slope_deg(G, bx, by)
                if sl > W4_WALL_DEG:
                    r.add('finding', obj, f'({bx:.0f},{by:.0f})', f'a bare wall: the ground {g - z:.1f} m over the water at {sl:.0f} deg{tag}',
                          key=f"wall/{s['reach']}/{s['k']}/{side}")
    return r


# ---------------------------------------------------------------------------------------------------------------- W5

def straight_runs(land, step, run_m=W5_RUN):
    """Axis-aligned (lattice) shore runs over run_m in a land mask: [(length m, row or column, start, end, 'x' or 'y')]."""
    out = []
    need = int(math.ceil(run_m / step))
    for axis, E in (('x', land[:-1, :] != land[1:, :]), ('y', (land[:, :-1] != land[:, 1:]).T)):
        for i in range(E.shape[0]):
            row = E[i]
            if row.sum() < need:
                continue
            d = np.diff(np.concatenate(([0], row.astype(np.int8), [0])))
            st, en = np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]
            for a, b in zip(st, en):
                if b - a >= need:
                    out.append(((b - a) * step, i, int(a), int(b), axis))
    return out


def w5(M, scene, ground='fine'):
    """Stepped or square shore: the sea's shoreline on the ground, its straight lattice-aligned runs over 25 m (one finding per
    fine node with any, with the longest; the bar from native scenes is the native baseline's). The share of the shoreline in such
    runs is noted."""
    r = Result('W5' + ('c' if ground == 'coarse' else ''), f'straight lattice shore runs over {W5_RUN:g} m ({ground} ground)')
    sea = grounds.sea_level(M, scene)
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    size = window_size(M, scene)
    tile = 1000.0
    total_edge = total_run = 0.0
    ny, nx = G.H.shape
    per = int(tile / G.step)
    for j0 in range(0, ny - 1, per):
        for i0 in range(0, nx - 1, per):
            H = G.H[j0:j0 + per + 1, i0:i0 + per + 1]
            r.cov['eligible'] += 1
            if np.isnan(H).all():
                r.cov['exempt'] += 1
                continue
            r.cov['judged'] += 1
            land = H > sea
            total_edge += float(((land[:-1, :] != land[1:, :]).sum() + (land[:, :-1] != land[:, 1:]).sum()) * G.step)
            runs = straight_runs(land, G.step)
            if not runs:
                continue
            total_run += sum(x[0] for x in runs)
            L, i, a, b, ax = max(runs)
            if ax == 'x':
                x, y = G.x0 + (i0 + (a + b) / 2) * G.step, G.y0 + (j0 + i + 0.5) * G.step
            else:
                x, y = G.x0 + (i0 + i + 0.5) * G.step, G.y0 + (j0 + (a + b) / 2) * G.step
            tag = ' (window-only: near the edge)' if near_edge(x, y, size) else ''
            r.add('finding', f'shore tile ({x // tile:.0f},{y // tile:.0f})', f'({x:.0f},{y:.0f})',
                  f'{len(runs)} straight lattice runs over {W5_RUN:g} m, the longest {L:.0f} m along {ax}{tag}', key=f'{ground}/{int(x // tile)},{int(y // tile)}')
    r.notes.append(f'shoreline {total_edge / 1000:.1f} km of cell edges, {total_run / 1000:.2f} km ({total_run / max(1.0, total_edge):.1%}) in straight runs over {W5_RUN:g} m')
    return r


# ---------------------------------------------------------------------------------------------------------------- W6

def w6(M, scene, ground='fine'):
    """Still-water planes: a plane wholly under its banks (buried: the ground over its level on 99 % of it) fails; its edge over
    ground lower than its level by 0.3 m on over 10 % of its rim is a sheet over a bank (a finding; over half, a fail): its
    straight edge shows. A plane's cells are sampled every 2 m, its rim every 2 m."""
    r = Result('W6' + ('c' if ground == 'coarse' else ''), f'still-water planes: buried, edges over lower ground ({ground} ground)')
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    P = planes(M, scene)
    for n, (cx, cy, z, sx, sy) in enumerate(P):
        r.cov['eligible'] += 1
        xs = np.arange(cx - sx / 2, cx + sx / 2 + 1e-6, 2.0)
        ys = np.arange(cy - sy / 2, cy + sy / 2 + 1e-6, 2.0)
        X, Y = np.meshgrid(xs, ys)
        g = G.at(X, Y)
        if np.isnan(g).all():
            r.cant(f'plane {n}', f'({cx:.0f},{cy:.0f})', f'no {ground} ground under it', key=str(n))
            continue
        r.cov['judged'] += 1
        buried = float(np.nanmean(g > z + 0.05))
        rim = np.concatenate([np.stack([xs, np.full_like(xs, ys[0])], 1), np.stack([xs, np.full_like(xs, ys[-1])], 1),
                              np.stack([np.full_like(ys, xs[0]), ys], 1), np.stack([np.full_like(ys, xs[-1]), ys], 1)])
        gr = G.at(rim[:, 0], rim[:, 1])
        hang = float(np.nanmean(gr < z - W6_HANG))
        obj = f'plane {n} ({sx:.0f} x {sy:.0f} m, level {z:.2f})'
        if buried >= 0.99:
            r.add('fail', obj, f'({cx:.0f},{cy:.0f})', f'wholly under its banks: the ground over its level on {buried:.0%} of it', key=f'buried/{n}')
        if hang > W6_HANG_SHARE:
            r.add('fail' if hang > 0.5 else 'finding', obj, f'({cx:.0f},{cy:.0f})',
                  f'{hang:.0%} of its rim over ground lower than its level by {W6_HANG:g} m: its straight edge shows', key=f'hang/{n}')
    return r


# ---------------------------------------------------------------------------------------------------------------- W7

def w7(M, scene, ground='fine'):
    """Sea where it should not be: the game draws the sea wherever the ground is under its level, so ground under the sea that is
    not joined to the open sea (the window's edge or a body over 25 km2) is an inland sea (a finding over 200 m2, with its area);
    a settlement with over 5 % of its own disc under the sea is a finding."""
    from oddity_gate import label_runs
    r = Result('W7' + ('c' if ground == 'coarse' else ''), f'sea where it should not be ({ground} ground)')
    sea = grounds.sea_level(M, scene)
    G = grounds.fine(M, scene) if ground == 'fine' else grounds.coarse(M, scene)
    H = G.H
    wet = np.nan_to_num(H, nan=sea + 1.0) < sea
    comp, rows, size, border = label_runs(wet)
    lim = 25e6 / (G.step ** 2)
    good = {c for c, n in size.items() if n > lim} | set(border)
    cells = {}
    for i, (st, en, ids) in enumerate(rows):
        for a, b, rid in zip(st, en, ids):
            c = int(comp[rid])
            if c in good:
                continue
            e = cells.setdefault(c, [0, 0.0, 0.0, math.inf])
            n = int(b - a)
            e[0] += n
            e[1] += n * i
            e[2] += (a + b - 1) / 2 * n
            e[3] = min(e[3], float(np.nanmin(H[i, a:b])))
    r.cov['eligible'] = len(size)
    r.cov['judged'] = len(size)
    for c, (n, si, sj, lo) in sorted(cells.items(), key=lambda kv: -kv[1][0]):
        area = n * G.step ** 2
        if area < W7_MIN_M2:
            continue
        y, x = G.y0 + si / n * G.step, G.x0 + sj / n * G.step
        r.add('finding', f'inland sea {area:,.0f} m2', f'({x:.0f},{y:.0f})',
              f'ground under the sea ({sea:g} m) not joined to the open sea: the sea is drawn here, {sea - lo:.1f} m deep at most', key=f'{ground}/{x:.0f},{y:.0f}')
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            sid, x, y, rr = f[0], float(f[2]), float(f[3]), float(f[6])
        except (ValueError, IndexError):
            continue
        if f[1] == 'port':
            continue                          # a port's own ground is its berths
        r.cov['eligible'] += 1
        xs = np.arange(x - rr, x + rr, 4.0)
        X, Y = np.meshgrid(xs, np.arange(y - rr, y + rr, 4.0))
        inside = np.hypot(X - x, Y - y) <= rr
        g = G.at(X[inside], Y[inside])
        if np.isnan(g).all():
            r.cant(sid, f'({x:.0f},{y:.0f})', f'no {ground} ground under it', key='town/' + sid)
            continue
        r.cov['judged'] += 1
        share = float(np.nanmean(g < sea))
        if share > W7_TOWN:
            r.add('finding', sid, f'({x:.0f},{y:.0f})', f'{share:.0%} of its own ground (radius {rr:.0f} m) under the sea', key='town/' + sid)
    return r


# ---------------------------------------------------------------------------------------------------------------- W10

def w10(M, scene):
    """Drawn water against the played water field: each ribbon section's 5 drawn heights (across from its left to its right bank)
    within 2 cm of the field's level there; a plane's level against the field at its centre. Drawn where the field has no water
    there is a finding."""
    import water_field as wf
    r = Result('W10', f'drawn water against the played field ({W10_TOL * 100:.0f} cm)')
    rd = field(M, scene)
    if rd is None:
        r.cant('water_field', '-', 'no water field')
        return r
    for s in read_sections(M, scene):
        if s['z'] is None:
            continue
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        worst, dry = 0.0, 0
        for t, z in zip((0.0, 0.25, 0.5, 0.75, 1.0), s['z']):
            x = s['l'][0] + (s['r'][0] - s['l'][0]) * t
            y = s['l'][1] + (s['r'][1] - s['l'][1]) * t
            cls, lv = rd.at_scene(x, y)
            if cls == wf.DRY or lv is None:
                dry += 1
                continue
            worst = max(worst, abs(lv - z))
        if dry >= 3:
            r.add('finding', f"reach {s['reach']} section {s['k']}", f"({s['x']:.0f},{s['y']:.0f})",
                  f'drawn where the field has no river water ({dry} of 5 points)', key=f"dry/{s['reach']}/{s['k']}")
        elif worst > W10_TOL:
            r.add('finding', f"reach {s['reach']} section {s['k']}", f"({s['x']:.0f},{s['y']:.0f})",
                  f'drawn {worst * 100:.0f} cm off the field\'s level', key=f"off/{s['reach']}/{s['k']}")
    sea = grounds.sea_level(M, scene)
    for n, (cx, cy, z, sx, sy) in enumerate(planes(M, scene)):
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        cls, lv = rd.at_scene(cx, cy)
        if cls == wf.SEA and abs(z - sea) <= W10_TOL:
            continue
        if cls == wf.DRY or lv is None:
            r.add('finding', f'plane {n}', f'({cx:.0f},{cy:.0f})', f'a plane at {z:.2f} m where the field has no still water at its centre', key=f'plane/{n}')
        elif abs(lv - z) > W10_TOL:
            r.add('finding', f'plane {n}', f'({cx:.0f},{cy:.0f})', f'drawn at {z:.2f} m, the field {lv:.2f} m', key=f'plane/{n}')
    return r


# ---------------------------------------------------------------------------------------------------------------- W11

def w11(M, scene):
    """A cut-off port or river (the oddity gate's B9 rule, on the coarse ground the game draws beyond the ring): each sea port's
    berths (ground under the sea - 1 m within its radius) join the open sea at the sea's level and through water a ship's
    2 m deep; each river reach ends at the sea, in a lake (a plane at its level within 60 m) or at the window's edge
    (window-only)."""
    import oddity_gate as og
    r = Result('W11', 'cut-off ports and rivers that end nowhere')
    sea = grounds.sea_level(M, scene)
    C = grounds.coarse(M, scene)
    ports = []
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        if len(f) > 6 and f[1] == 'port':
            try:
                ports.append((f[0], float(f[2]), float(f[3]), float(f[6])))
            except ValueError:
                pass
    H = np.nan_to_num(C.H, nan=sea - 8.0)
    outl = og.port_outlets(H, C.step, ports, sea)
    ways = og.port_ship_ways(H, C.step, ports, sea)
    for sid, x, y, rr in ports:
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        o = outl.get(sid)
        if o == 'dry' or o is None or o > og.B9_SILL_M:
            what = 'no berth under the sea' if o == 'dry' else ('cut off by over 110 m of land' if o is None else f'joins the open sea only once the water rises {o:g} m')
            r.add('fail', sid, f'({x:.0f},{y:.0f})', what, key='port/' + sid)
        elif ways.get(sid) is not None:
            top, hx, hy = ways[sid]
            r.add('fail', sid, f'({x:.0f},{y:.0f})', (f'no way out at a ship\'s depth ({og.B9_SHIP_DEPTH:g} m)' if not math.isfinite(top) else
                                                    f'its lowest way out tops at {top:+.2f} m over the sea at ({hx:.0f},{hy:.0f}): a ship needs {-og.B9_SHIP_DEPTH:+.1f}'),
                  key='port/' + sid)
    size = window_size(M, scene)
    P = planes(M, scene)
    RS = reaches(ribbons(M, scene))
    for reach, ss in RS.items():
        r.cov['eligible'] += 1
        end = ss[-1]
        if any(math.hypot(s['x'] - end['x'], s['y'] - end['y']) <= W11_JOIN and abs(s['W'] - end['W']) <= 1.0
               for rr, oo in RS.items() if rr != reach for s in oo):
            r.cov['judged'] += 1              # it joins another river (a confluence)
            continue
        if abs(end['W'] - sea) <= 0.5:
            r.cov['judged'] += 1
            continue
        if any(math.hypot(cx - end['x'], cy - end['y']) <= max(sx, sy) / 2 + W11_LAKE and abs(z - end['W']) <= 0.5 for cx, cy, z, sx, sy in P):
            r.cov['judged'] += 1
            continue
        if near_edge(end['x'], end['y'], size, W11_EDGE):
            r.cov['exempt'] += 1
            r.notes.append(f"reach {reach} ends at the window's edge ({end['x']:.0f},{end['y']:.0f}): window-only")
            continue
        r.cov['judged'] += 1
        r.add('finding', f'reach {reach}', f"({end['x']:.0f},{end['y']:.0f})",
              f"ends at {end['W']:.1f} m, neither at the sea ({sea:g} m) nor in a lake at its level", key=f'reach/{reach}')
    return r


# ---------------------------------------------------------------------------------------------------------------- W12

def w12(M, scene):
    """Bridges (native_bridges): each spans water (the field or the sea under its middle third); its deck clears the water by
    1 m; a span over 200 m fails; its deck over the ground at an end by more than a 20 deg ramp over 10 m rises (a finding)."""
    import water_field as wf
    from geometry import read_bridges
    r = Result('W12', 'bridges: over water, clearance, span, ramps')
    rd = field(M, scene)
    sea = grounds.sea_level(M, scene)
    G = grounds.fine(M, scene)
    rise = math.tan(math.radians(W12_RAMP_DEG)) * W12_RAMP_LEN
    for b in read_bridges(M, scene):
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        obj = f"bridge {b['id']} ({b['kind']}, {b['span']:.0f} m)"
        place = f"({b['c'][0]:.0f},{b['c'][1]:.0f})"
        if b['span'] > W12_SPAN:
            r.add('fail', obj, place, f"a {b['span']:.0f} m span (over {W12_SPAN:g} m)", key=f"span/{b['id']}")
        wl = -math.inf
        for t in np.linspace(1 / 3, 2 / 3, 9):
            x = b['a'][0] + (b['b'][0] - b['a'][0]) * t
            y = b['a'][1] + (b['b'][1] - b['a'][1]) * t
            g = float(G.at(np.array([x]), np.array([y]))[0])
            lv = sea if g == g and g < sea else -math.inf
            if rd is not None:
                cls, l_ = rd.at_scene(x, y)
                if cls != wf.DRY and l_ is not None:
                    lv = max(lv, l_)
            wl = max(wl, lv)
        if not math.isfinite(wl):
            r.add('finding', obj, place, 'no water under its middle third: a bridge over dry ground', key=f"dry/{b['id']}")
        elif b['deck'] == b['deck'] and b['deck'] - wl < W12_CLEAR:
            r.add('finding', obj, place, f"its deck {b['deck']:.1f} m clears the water ({wl:.1f} m) by {b['deck'] - wl:.1f} m", key=f"clear/{b['id']}")
        for end, (x, y) in (('a', b['a']), ('b', b['b'])):
            g = float(G.at(np.array([x]), np.array([y]))[0])
            if g == g and b['deck'] == b['deck'] and abs(b['deck'] - g) > rise:
                r.add('finding', obj, f'({x:.0f},{y:.0f})', f"its deck ({b['deck']:.1f} m) {b['deck'] - g:+.1f} m from the ground at its {end} end: "
                      f"a ramp over {W12_RAMP_DEG:g} deg", key=f"ramp/{b['id']}/{end}")
    return r
