"""Field edges (R-127 asset 6, --lane-hedges, off by default): the hedges the land-growth run already counts, planted.

land_growth.hedge_km lays hedges on both sides of every lane and road the run wore (rank 3 and up) and the review pictures
draw them (land_growth_draw: "a bush every ~2.5 m"); the built world has none, so a lane is a brown line across open
ground. kcd2_refs 10 / 11: the lane into a hamlet runs between hedges, with gaps where a gate opens on a field.

rows() gives native woody kinds as flora instances in tile_flora's record form, which the builder hands to
flora_cells.build with the tile trees (extra=): streamed with the cells, no entity each.

A hedge, not a row of copies (the relay on the first sheet: "one grey-green bush copied in a row at one height"):
  kinds    three families of native kinds, each a different green and habit: the grey-green shrubs (shrub_b/c/d), young
           beech (a fresher green) and young aspen and broadleaf (a warmer, yellower green). A stretch of 20-60 m leans to
           one family (a slow wave picks it), with the others through it, as a real hedge is hazel here and thorn there;
  height   a second slow wave: laid low for a stretch (about 1.3 m), then grown out (to 3.5 m), every bush with its own size,
           its own height against its width (STRETCH_HZ) and its own lean (LEAN; R-138: no two of one look side by side);
  trees    a standard, a young tree of 5-8 m left to grow in the row, every 30-80 m on each side;
  gaps     only where there is a cause: another way (a crossing, a junction), an opening the caller names (a farm's yard,
           a place by the lane), a settlement, water, and a gateway where the land beside the hedge changes its use (one
           field ends and the next begins: land_class), at most one in GATE_APART m of a side. No random gaps;
  where    both sides of a land-growth lane or road, a little past its painted verge.

Colour: a flora instance carries no tint (its record is a frame; the layers' albedo multiplier is the paint's, not the
cells'), so the hedge is matched to the land by its mix of kinds, not by a tint.

Not built here: the hedges on parish boundaries and the wattle fences round garden closes. The run holds both on its 12.7 m
raster only, so they would stand in stair-steps (the art bible's "no grid edges"); they wait for a smooth boundary.
"""
import math
import zlib

import numpy as np

# family: [(kind, its height at size 1 in m, weight)]; heights from the kinds' summer meshes (tools/assets/prefab_shapes' reader)
# R-138 (VALLEY_VARIETY.md): every kind a mesh of its own (flora_tree_beech_young_03 and flora_tree_aspen_young_03 were the same
# meshes as tree_forest_beech_young_c and tree_high_n_sprout_c), and taller young trees cut back into the row (HEDGE_SC_MIN):
# 11 meshes in the bushes and 6 in the standards, against 7 and 4 (the R-127 plan's trees fell 96.2 -> 95.4 on the hedges' copies).
# Heights from the summer meshes (tools/assets/prefab_shapes.sub_meshes).
FAMILIES = (
    (('shrub_c', 2.8, 3.0), ('shrub_b', 2.7, 3.0), ('shrub_d', 1.8, 2.0), ('shrub_a', 3.9, 1.0)),            # leaf sheet mean 80, 83, 64
    (('tree_forest_beech_young_c', 2.0, 4.0), ('flora_tree_beech_young_02', 4.9, 2.5), ('flora_tree_beech_young_04', 5.9, 1.5)),   # beech young 3, 2, 4
    (('flora_tree_high_young_03', 3.2, 3.0), ('tree_high_n_sprout_c', 2.7, 3.0), ('flora_tree_high_young_02', 4.8, 2.0),
     ('flora_tree_aspen_young_02', 5.3, 1.5)),                                                                 # high 7, aspen 12, high 6, aspen 11
)
STANDARDS = (('tree_forest_beech_young_d', 5.9), ('tree_forest_beech_young_b', 4.9), ('flora_tree_high_young_01', 6.4),
             ('tree_forest_beech_young_f', 8.5), ('tree_high_n_sprout_a', 10.0), ('tree_forest_beech_young_a', 9.3))
KINDS = tuple(k for f in FAMILIES for k, _, _ in f) + tuple(k for k, _ in STANDARDS)
OWN_FAMILY = 0.62         # of a stretch's bushes from the family it leans to
STRETCH = 150.0           # m, the family wave's length (a family holds 20-60 m)
HEIGHT = (1.3, 3.5)       # m, a bush's height by the height wave (laid ... grown out)
HEIGHT_WAVE = 70.0        # m
HEIGHT_OWN = 0.22         # each bush's own share around its stretch's height
STANDARD_APART = (30.0, 80.0)   # m between two standards on a side
STANDARD_H = (5.0, 8.6)         # m, a standard's height
STANDARD_SC = (0.6, 1.4)        # of the kind's own size, at most
BUSH_SC = (0.45, 1.6)           # of a bush kind's own size: a kind is picked only where the wanted height lies in its range
HEDGE_SC_MIN = 0.55             # of a kind over 4 m (a young tree cut back into the row): leaves under half size read as a toy
STRETCH_HZ = (0.86, 1.16)       # a piece's height against its width, its own (the record's sz / sc): squat or drawn up
LEAN = (4.0, 2.5)               # degrees at most, a bush's and a standard's lean, each its own way
STEP = (1.0, 1.6)         # m between bushes along a row: crowns touch
PAST_VERGE = 0.6          # m past the way's painted verge
JITTER = 0.4              # m a bush stands off its row's line
OTHER_WAY_PAD = 0.5       # m past another way's verge that stays open
GATE = 4.5                # m, a gateway's width
GATE_APART = 60.0         # m of a side with at most one gateway
GATE_PROBE = 7.0          # m past the hedge where the land's use is read
SINK = 0.08               # m into the ground (a root collar)
# Water (the relay 11-30, vc12's gate: 25 hedge pieces at (9470-9500, 1991-2003) stood with their feet 5.08 m under the sea, W8t):
# the test was the fill's level at the bush's own point only, and the sea is not in the fill. A bush now stands only where no
# water is within WATER_CLEAR of it: the caller's water_at (the fill's bodies, ribbons and planes) nowhere on a ring of that
# radius nor at its centre, and the ground there over the sea (sea=, the scene's water level) by SEA_FREEBOARD.
WATER_CLEAR = 3.0         # m, the ring a bush keeps clear of any water surface
WATER_RING = 8            # points on it, and the centre
SEA_FREEBOARD = 0.6       # m the ground stands over the scene's water level (its surface draws 0.3 over it)
HEDGED = {'lane', 'road'}


def _hash(*v):
    return (zlib.crc32(repr(v).encode()) & 0xFFFFFF) / float(0x1000000)


def _wave(t, length, *key):
    """0..1 along a side, smooth, its phase the key's own (two sines)."""
    a, b = _hash(key, 'p1') * 6.2832, _hash(key, 'p2') * 6.2832
    return min(1.0, max(0.0, 0.5 + 0.32 * math.sin(6.2832 * t / length + a) + 0.22 * math.sin(6.2832 * t / (length * 0.41) + b)))


def hedged(seg):
    fl = set(seg.get('flags') or ())
    return 'land_growth' in fl and bool(fl & HEDGED) and not fl & {'bridge', 'ford'}


def _pick(options, u):
    w = np.cumsum([o[-1] for o in options])
    return options[int(np.searchsorted(w, u * w[-1], side='right').clip(0, len(options) - 1))]


def sc_range(h1):
    return (HEDGE_SC_MIN if h1 > 4.0 else BUSH_SC[0], BUSH_SC[1])


def _fits(family, want):
    """The family's kinds whose size range holds the wanted height (all of them when none does)."""
    ok = [o for o in family if sc_range(o[1])[0] * o[1] <= want <= sc_range(o[1])[1] * o[1]]
    return ok or list(family)


def _frame(x, y, z, yaw, sc, sz=None, rx=0.0, ry=0.0):
    """tile_flora's 20 floats: the axes as columns of R = Rz Rx Ry (the engine's ApplyEulerAngles, the inspector's euler_many),
    scaled (sc, sc, sz), then the position. flora_cells.Spool.encode reads back rx, ry, yaw, sc and sz."""
    sz = sc if sz is None else sz
    cx, sx, cy, sy, cz, s_ = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(yaw), math.sin(yaw)
    c0 = (cz * cy - s_ * sx * sy, s_ * cy + cz * sx * sy, -cx * sy)
    c1 = (-s_ * cx, cz * cx, sx)
    c2 = (cz * sy + s_ * sx * cy, s_ * sy - cz * sx * cy, cx * cy)
    return (c0[0] * sc, c0[1] * sc, c0[2] * sc, 0.0, c1[0] * sc, c1[1] * sc, c1[2] * sc, 0.0, c2[0] * sz, c2[1] * sz, c2[2] * sz, 0.0,
            x, y, z, 1.0, 1.0, 1.0, 1.0, 1.0)


def _lean(most, *key):
    """(rx, ry) in radians: a lean of up to most degrees, its own way."""
    a, d = _hash(key, 'lw') * 6.2832, math.radians(most) * math.sqrt(_hash(key, 'la'))
    return d * math.cos(a), d * math.sin(a)


def wet(x, y, ground, water_at=None, sea=None):
    """True where water is within WATER_CLEAR of (x, y): water_at's level is a number, or the ground is under sea + SEA_FREEBOARD,
    at the centre or on the ring."""
    for k in range(WATER_RING + 1):
        if k:
            a = 2.0 * math.pi * (k - 1) / WATER_RING
            px, py = x + WATER_CLEAR * math.cos(a), y + WATER_CLEAR * math.sin(a)
        else:
            px, py = x, y
        if water_at is not None:
            lv = water_at(px, py)
            if lv == lv:
                return True
        if sea is not None and float(ground(px, py)) < sea + SEA_FREEBOARD:
            return True
    return False


# D135 (S5 11-30): R-132's R2 half widths (inspector/road_rules.HALF) by way kind, and the margin a bush keeps past them
JUDGED_HALF = {'road_paved': 3.0, 'road': 2.5, 'track': 1.75, 'path': 1.0, 'footpath': 1.0}
JUDGED_HALF_ELSE = (2.5, 1.5)   # a graph edge's kind not listed, a land path's
JUDGED_PAD = 0.5


def ways_as_judged(M, scene, cx0, cy0):
    """[dict(pts, clear)] scene metres: every way of the written native_road_graph_<scene>.tsv (map metres) and
    native_land_paths_<scene>.tsv (scene metres), each with its carriageway's half width as R2 judges it + JUDGED_PAD. The vc13
    plan's hedges stood in 13 graph lanes' carriageways (g285: 85 pieces within 2.5 m): the graph holds a lane as a chord of its
    painted line, and the hedge followed the painted line. Missing files: []."""
    import os
    out = []
    p = os.path.join(M, f'native_road_graph_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip('\n').split('\t')
        if l.startswith('#') or len(f) < 8:
            continue
        pts = _poly(f[7], cx0, cy0)
        if len(pts) >= 2:
            out.append(dict(pts=pts, clear=JUDGED_HALF.get(f[3], JUDGED_HALF_ELSE[0]) + JUDGED_PAD, id=None))
    p = os.path.join(M, f'native_land_paths_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip('\n').split('\t')
        if l.startswith('#') or len(f) < 5:
            continue
        pts = _poly(f[4], 0.0, 0.0)
        if len(pts) >= 2:
            out.append(dict(pts=pts, clear=JUDGED_HALF.get(f[1], JUDGED_HALF_ELSE[1]) + JUDGED_PAD, id=None))
    return out


def outside(pts, discs, step=2.0):
    """The runs of a polyline (n, 2) that lie outside every disc (x, y, r), resampled every `step` m: [(m, 2)] of 2+ points."""
    pts = np.asarray(pts, np.float64)
    if len(pts) < 2:
        return []
    if not discs:
        return [pts]
    seg = [pts[:1]]
    for a, b in zip(pts[:-1], pts[1:]):
        n = max(1, int(math.ceil(math.hypot(*(b - a)) / step)))
        seg.append(a + (b - a) * (np.arange(1, n + 1)[:, None] / n))
    P = np.concatenate(seg)
    D = np.asarray(discs, np.float64)
    inside = (np.hypot(P[:, None, 0] - D[None, :, 0], P[:, None, 1] - D[None, :, 1]) < D[None, :, 2]).any(1)
    runs, cur = [], []
    for p, k in zip(P, inside):
        if k:
            if len(cur) >= 2:
                runs.append(np.array(cur))
            cur = []
        else:
            cur.append(p)
    if len(cur) >= 2:
        runs.append(np.array(cur))
    return runs


def _poly(s, ox, oy):
    pts = []
    for tok in s.split():
        try:
            x, y = tok.split(',')[:2]
            pts.append((float(x) - ox, float(y) - oy))
        except ValueError:
            pass
    return np.asarray(pts, np.float64).reshape(-1, 2)


def rows(segments, ground, verge_half, settlements=(), water_at=None, blocked=None, openings=(), land_class=None, log=print, others=(),
         sea=None):
    """[(kind, variation, 20 floats)] in scene metres: the hedge bushes and standards of every hedged way.
    verge_half(seg) -> m from a way's centre line to its painted verge's edge (native_ground.WAYS[way_kind(seg)][4]);
    settlements, openings: [(x, y, radius)]; water_at(x, y) -> a level or nan; blocked(x, y) -> True where nothing may stand;
    land_class(x, y) -> the land's use there (any value): a gateway where it changes along a side. others: more ways no bush stands
    on, not hedged themselves (the road graph's joined lanes: their stubs to the node they meet; R-132 R4, vc11 plan 11-29: 42 ways).
    sea: the scene's water level, or None for a world with no sea; no bush within WATER_CLEAR of the sea or of water_at's water."""
    cell = 8.0
    grid = {}
    for sg in list(segments) + list(others):
        p = np.asarray(sg['pts'], np.float64)[:, :2]
        if len(p) < 2:
            continue
        # (D135, S5 11-30: a way the caller names by its carriageway, 'clear' m from its centre line -- the road graph's and the land
        # paths' ways as R-132's R2 judges them; else its painted verge)
        vh = float(sg['clear']) if sg.get('clear') is not None else float(verge_half(sg)) + OTHER_WAY_PAD
        for (x0, y0), (x1, y1) in zip(p[:-1], p[1:]):
            L = math.hypot(x1 - x0, y1 - y0)
            for t in np.arange(0.0, L + 1e-9, 1.5):
                x, y = x0 + (x1 - x0) * t / max(L, 1e-9), y0 + (y1 - y0) * t / max(L, 1e-9)
                grid.setdefault((int(x // cell), int(y // cell)), []).append((x, y, vh, sg.get('id')))
    out = []
    stats = dict(ways=0, metres=0.0, bushes=0, standards=0, gateways=0, at_way=0, at_opening=0, at_settlement=0, at_water=0, blocked=0)
    for sg in segments:
        if not hedged(sg):
            continue
        sid = sg.get('id')
        p = np.asarray(sg['pts'], np.float64)[:, :2]
        d = np.hypot(*np.diff(p, axis=0).T)
        p = p[np.concatenate([[True], d > 1e-6])]
        if len(p) < 2:
            continue
        s = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
        off = float(verge_half(sg)) + PAST_VERGE
        stats['ways'] += 1
        stats['metres'] += float(s[-1])

        def at(t, side, o):
            k = min(int(np.searchsorted(s, t, side='right')) - 1, len(p) - 2)
            u = (t - s[k]) / max(s[k + 1] - s[k], 1e-9)
            dx, dy = (p[k + 1] - p[k]) / max(s[k + 1] - s[k], 1e-9)
            return (float(p[k][0] + (p[k + 1][0] - p[k][0]) * u - dy * side * o), float(p[k][1] + (p[k + 1][1] - p[k][1]) * u + dx * side * o))
        for side in (-1.0, 1.0):
            # the gateways: where the land beside this side changes its use, at most one in GATE_APART
            gates = []
            if land_class is not None:
                last_c, last_gate = None, -1e9
                for t in np.arange(0.0, s[-1], 3.0):
                    c = land_class(*at(t, side, off + GATE_PROBE))
                    if last_c is not None and c != last_c and t - last_gate >= GATE_APART:
                        gates.append(float(t))
                        last_gate = t
                    last_c = c
                stats['gateways'] += len(gates)
            next_std = STANDARD_APART[0] * (0.3 + 0.7 * _hash(sid, side, 'std0'))
            t, n = 0.5 * STEP[1] * _hash(sid, side, 'start'), 0
            while t < s[-1]:
                n += 1
                step = STEP[0] + (STEP[1] - STEP[0]) * _hash(sid, side, n, 'step')
                if any(abs(t - g) < GATE / 2 for g in gates):
                    t += step
                    continue
                x, y = at(t, side, off + (2.0 * _hash(sid, side, n, 'j') - 1.0) * JITTER)
                cx, cy = int(x // cell), int(y // cell)
                if any(oid != sid and math.hypot(x - qx, y - qy) < vh for i in (-1, 0, 1) for j in (-1, 0, 1)
                       for qx, qy, vh, oid in grid.get((cx + i, cy + j), ())):
                    stats['at_way'] += 1
                elif any(math.hypot(x - ox_, y - oy_) < r for ox_, oy_, r in openings):
                    stats['at_opening'] += 1
                elif any(math.hypot(x - sx, y - sy) < r for sx, sy, r in settlements):
                    stats['at_settlement'] += 1
                elif wet(x, y, ground, water_at, sea):
                    stats['at_water'] += 1
                elif blocked is not None and blocked(x, y):
                    stats['blocked'] += 1
                else:
                    z = float(ground(x, y)) - SINK
                    yaw = _hash(sid, side, n, 'yaw') * 6.2832
                    if t >= next_std:
                        kind, h1 = STANDARDS[int(_hash(sid, side, n, 'sk') * len(STANDARDS)) % len(STANDARDS)]
                        want = STANDARD_H[0] + (STANDARD_H[1] - STANDARD_H[0]) * _hash(sid, side, n, 'ss')
                        sc = min(STANDARD_SC[1], max(STANDARD_SC[0], want / h1))
                        next_std = t + STANDARD_APART[0] + (STANDARD_APART[1] - STANDARD_APART[0]) * _hash(sid, side, n, 'sn')
                        stats['standards'] += 1
                        most = LEAN[1]
                    else:
                        lean = min(len(FAMILIES) - 1, int(_wave(t, STRETCH, sid, side, 'fam') * len(FAMILIES)))
                        fam = lean if _hash(sid, side, n, 'own') < OWN_FAMILY else int(_hash(sid, side, n, 'oth') * len(FAMILIES)) % len(FAMILIES)
                        want = HEIGHT[0] + (HEIGHT[1] - HEIGHT[0]) * _wave(t, HEIGHT_WAVE, sid, side, 'h')
                        want *= 1.0 + HEIGHT_OWN * (2.0 * _hash(sid, side, n, 'ho') - 1.0)
                        kind, h1, _ = _pick(_fits(FAMILIES[fam], want), _hash(sid, side, n, 'kind'))
                        lo, hi = sc_range(h1)
                        sc = min(hi, max(lo, want / h1))
                        stats['bushes'] += 1
                        most = LEAN[0]
                    # its own build: height against width, and a lean (the record carries rx, ry, yaw, sc, sz: FloraTrees.cs)
                    hz = STRETCH_HZ[0] * (STRETCH_HZ[1] / STRETCH_HZ[0]) ** _hash(sid, side, n, 'hz')
                    rx, ry = _lean(most, sid, side, n)
                    out.append((kind, 0, _frame(x, y, z, yaw, sc / math.sqrt(hz), sc * math.sqrt(hz), rx, ry)))
                t += step
    log(f"lane hedges: {stats['bushes']} bushes and {stats['standards']} standard trees along {stats['ways']} lanes and roads "
        f"({stats['metres'] / 1000.0:.1f} km of way, {len(out) / max(stats['metres'], 1.0):.2f} a metre), {stats['gateways']} field gateways; "
        f"left out: {stats['at_way']} at another way, {stats['at_opening']} at a farm or place, {stats['at_settlement']} at settlements, "
        f"{stats['at_water']} at water, {stats['blocked']} on the settlements' own ground or water class")
    return out
