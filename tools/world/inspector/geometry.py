"""The world inspector's geometry rules on placed things (R-132 M2; plan 8.1): S4 clipping, S5 habitat, S6 scale, S7 doubles
and bridge tangles, S8 lone props. Thresholds are the constants below and in tools/design/RULES.md.

Which pieces: the base instances (packs, tiles, scene.xscene, our own models), never copies (far shells, flora, the siege
layer: rules.is_copy). 'Ours' are what our builder placed: scene.xscene (not the far stand-ins), the tile packs (tile_c*) and
custom_assets. Native pieces are TaleWorlds' settlement pieces as moved into the world."""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from rules import Result, is_copy, owner_of, whole_building  # noqa: E402

NL, TAB = chr(10), chr(9)
S6_LO, S6_HI, S6_STRETCH, S6_HUGE = 0.5, 2.0, 1.5, 300.0
S6_FLAT = 0.05   # m: an axis along which the mesh is thinner than this draws no stretch (a puddle's or a decal's height: vc11 plan 11-29)
import kinds  # noqa: E402
S6_BORDER = kinds.rx('s6_border')
S7_POS, S7_DEG = 0.05, 1.0
S7_BRIDGES, S7_NEAR = 2, 150.0          # more than 2 bridges whose spans come within 150 m of each other
S7_DECK = 5.0                           # two decks within 5 m of each other in plan, at heights within 3 m: one through the other
S8_FAR = 80.0


def is_ours(row):
    src, kind = row[1], row[4]
    return (src == 'scene.xscene' and 'cwe_far' not in kind) or src.startswith(('tile_c', 'spawn:')) or src == 'custom_assets'


def base_rows(W):
    """Indices of the base instances: not copies, not the flora that follows them, not the far stand-ins (scene:cwe_far: drawn
    only beyond a settlement's StreamIn, where its own pieces are not, so they never meet them)."""
    n = getattr(W, 'n_base', len(W.rows))
    return [k for k in range(n) if not is_copy(W.rows[k]) and W.rows[k][4] != 'scene:cwe_far']


class Near:
    """Points in a grid of cell size c: the nearest within one cell ring of a query point."""
    def __init__(self, P, c):
        self.c = float(c)
        self.cells = {}
        P = np.asarray(P, np.float64).reshape(-1, 2)
        self.P = P
        for i, (x, y) in enumerate(P):
            self.cells.setdefault((int(x // c), int(y // c)), []).append(i)

    def nearest(self, x, y):
        """(distance, index) of the nearest point within one cell ring (inf, -1 beyond)."""
        cx, cy = int(x // self.c), int(y // self.c)
        best, bi = math.inf, -1
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for i in self.cells.get((cx + dx, cy + dy), ()):
                    d = math.hypot(self.P[i, 0] - x, self.P[i, 1] - y)
                    if d < best:
                        best, bi = d, i
        return best, bi


def polyline_points(line, step=5.0):
    """Points every step m along a polyline [(x, y), ...]."""
    out = []
    for (ax, ay), (bx, by) in zip(line, line[1:]):
        L = math.hypot(bx - ax, by - ay)
        n = max(1, int(L // step))
        for i in range(n):
            t = i / n
            out.append((ax + (bx - ax) * t, ay + (by - ay) * t))
    if line:
        out.append(line[-1])
    return out


def read_polylines(path, col):
    """Polylines 'x,y x,y ...' in column col of a tsv (comment lines skipped)."""
    out = []
    for l in (open(path, encoding='utf-8') if os.path.exists(path) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        if len(f) <= col:
            continue
        pts = []
        for tok in f[col].split():
            try:
                x, y = tok.split(',')[:2]
                pts.append((float(x), float(y)))
            except ValueError:
                pass
        if len(pts) >= 2:
            out.append(pts)
    return out


# ---------------------------------------------------------------------------------------------------------------- S6

def scales(Mk):
    """The three axis scales of a 3 x 4 frame (its columns' lengths)."""
    return np.linalg.norm(Mk[:, :3], axis=0)


def s6(W, lib):
    """Wrong scale, stretched, huge: ours scaled outside 0.5..2 of the same mesh's median scale among native pieces (1 where no
    native piece uses it); stretched over 1.5 on one axis (ours); any piece over 300 m across; any mountain_border piece."""
    r = Result('S6', 'wrong scale, stretched, over 300 m, mountain_border')
    ks = base_rows(W)
    native = {}
    for k in ks:
        if not is_ours(W.rows[k]):
            native.setdefault(int(W.shape[k]), []).append(float(np.median(scales(W.M[k]))))
    med = {s: float(np.median(v)) for s, v in native.items()}
    ext = {}
    for k in ks:
        row = W.rows[k]
        r.cov['eligible'] += 1
        sid = int(W.shape[k])
        meta = W.shapes[sid][0]
        if is_ours(row) and kinds.label('natural', row[5]):
            r.exempt('natural:' + kinds.label('natural', row[5]))
            continue
        if sid not in ext:
            meshes = W.shapes[sid][1]
            T = lib.shape(meta, list(meshes) if meshes else None, coarse=True)
            ext[sid] = (T.reshape(-1, 3).max(0) - T.reshape(-1, 3).min(0)) if len(T) else None
        e = ext[sid]
        if e is None:
            r.cant(f'{row[5]} ({owner_of(row)})', '-', f'{meta}: no mesh in the library', key=row[2])
            continue
        r.cov['judged'] += 1
        sc = scales(W.M[k])
        place = f'({W.M[k][0, 3]:.0f},{W.M[k][1, 3]:.0f})'
        obj = f'{row[5]} ({owner_of(row)})'
        size = float(np.max(e * sc))
        if size > S6_HUGE:
            r.add('fail', obj, place, f'{size:.0f} m across (over {S6_HUGE:g})', key='huge:' + row[2])
        if S6_BORDER.search(meta) or S6_BORDER.search(row[5]):
            r.add('fail', obj, place, f'a mountain_border piece ({meta}) in the world', key='border:' + row[2])
        if is_ours(row):
            ref = med.get(sid, 1.0)
            m = float(np.median(sc)) / ref
            if m < S6_LO or m > S6_HI:
                r.add('finding', obj, place, f'scaled {m:.2f} times its native use ({float(np.median(sc)):.2f} against {ref:.2f})', key='scale:' + row[2])
            drawn = sc[e >= S6_FLAT]          # (stretch along the axes the mesh has extent on: a flat mesh's height is not drawn)
            if len(drawn) >= 2 and drawn.max() / max(drawn.min(), 1e-6) > S6_STRETCH:
                r.add('finding', obj, place, f'stretched {drawn.max() / drawn.min():.2f} times on one axis (scales {sc[0]:.2f} {sc[1]:.2f} {sc[2]:.2f})', key='stretch:' + row[2])
    return r


# ---------------------------------------------------------------------------------------------------------------- S7

def rot_deg(A, B):
    """The angle (degrees) between the rotations of two frames (scale taken out)."""
    Ra = A[:, :3] / np.maximum(np.linalg.norm(A[:, :3], axis=0), 1e-9)
    Rb = B[:, :3] / np.maximum(np.linalg.norm(B[:, :3], axis=0), 1e-9)
    c = (np.trace(Ra.T @ Rb) - 1.0) / 2.0
    return math.degrees(math.acos(max(-1.0, min(1.0, c))))


def native_twins(M, scene):
    """{(owner, name, x, y) on a 5 cm grid: rows} from native_props (peace rows): where TaleWorlds' own scene places a piece twice."""
    out = {}
    p = os.path.join(M, f'native_props_{scene}.tsv') if M else ''
    for l in (open(p, encoding='utf-8') if p and os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        if len(f) < 17 or f[16] not in ('c', 'cs'):
            continue
        k = (f[15], f[1], round(float(f[2]) / S7_POS), round(float(f[3]) / S7_POS))
        out[k] = out.get(k, 0) + 1
    return out


def s7_doubles(W, M=None, scene=None):
    """The same mesh placed twice: within 5 cm and 1 degree (base instances; an entity's own meshes are not doubles of each other)."""
    r = Result('S7', 'doubles: the same mesh within 5 cm and 1 degree')
    twins = native_twins(M, scene)          # native doubles are as authored only where native_props itself lists two
    ks = base_rows(W)
    cells = {}
    P = W.M[:, :3, 3]
    for k in ks:
        cells.setdefault((int(W.shape[k]),) + tuple(np.floor(P[k] / S7_POS).astype(int)), []).append(k)
    r.cov['eligible'] = r.cov['judged'] = len(ks)
    seen = set()
    for k in ks:
        key0 = np.floor(P[k] / S7_POS).astype(int)
        sid = int(W.shape[k])
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    for j in cells.get((sid, key0[0] + dx, key0[1] + dy, key0[2] + dz), ()):
                        if j <= k or (k, j) in seen or W.rows[j][2] == W.rows[k][2]:
                            continue
                        if np.linalg.norm(P[j] - P[k]) <= S7_POS and rot_deg(W.M[j], W.M[k]) <= S7_DEG:
                            seen.add((k, j))
                            a, b = W.rows[k], W.rows[j]
                            tk = (owner_of(a), a[5], round(P[k][0] / S7_POS), round(P[k][1] / S7_POS))
                            if (not is_ours(a) and not is_ours(b) and owner_of(a) == owner_of(b)
                                    and max(twins.get(tk[:2] + (tk[2] + dx_, tk[3] + dy_), 0) for dx_ in (-1, 0, 1) for dy_ in (-1, 0, 1)) >= 2):
                                r.explain(f'{a[5]} ({owner_of(a)})', f'({P[k][0]:.1f},{P[k][1]:.1f},{P[k][2]:.1f})',
                                          f'as authored: placed twice in its own native scene ({a[2]} and {b[2]})', key=f'double:{a[2]}|{b[2]}')
                                continue
                            r.add('finding', f'{a[5]} ({owner_of(a)})', f'({P[k][0]:.1f},{P[k][1]:.1f},{P[k][2]:.1f})',
                                  f'placed twice: {a[1]} {a[2]} and {b[1]} {b[2]}, {np.linalg.norm(P[j] - P[k]) * 100:.1f} cm apart',
                                  key=f'double:{a[2]}|{b[2]}')
    return r


def plan_table(M, name):
    """M's table, or the plan's where it wrote one (grounds._over: rules.main sets the plan). D139 (R-134 11-30): S8 read the
    module's wilderness_sites, so a plan's new beacon sites were no anchors and their pyres, 1 m from their own site, read lone."""
    import grounds
    return os.path.join(grounds._over(M, name), name)


def read_bridges(M, scene):
    rows = []
    p = plan_table(M, f'native_bridges_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        try:
            rows.append(dict(id=f[0], c=(float(f[1]), float(f[2])), a=(float(f[3]), float(f[4])), b=(float(f[5]), float(f[6])),
                             span=float(f[7]), kind=f[8], nav=f[9] == '1', tier=int(f[10]) if f[10] else 0,
                             deck=float(f[12]) if len(f) > 12 and f[12] else float('nan')))
        except (ValueError, IndexError):
            pass
    return rows


def seg_dist(p, q, r, s):
    """The least distance between segments pq and rs (2-D): 0 when they cross."""
    def pt_seg(x, a, b):
        dx, dy = b[0] - a[0], b[1] - a[1]
        L = dx * dx + dy * dy
        t = 0.0 if L == 0 else max(0.0, min(1.0, ((x[0] - a[0]) * dx + (x[1] - a[1]) * dy) / L))
        return math.hypot(x[0] - a[0] - t * dx, x[1] - a[1] - t * dy)

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    d1, d2, d3, d4 = cross(r, s, p), cross(r, s, q), cross(p, q, r), cross(p, q, s)
    if ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0)):
        return 0.0
    return min(pt_seg(p, r, s), pt_seg(q, r, s), pt_seg(r, p, q), pt_seg(s, p, q))


def deck_overlap(a, b):
    """How far (m) one deck runs along or through the other: the length of b's span within S7_DECK of a's line and inside a's
    ends (and the other way round), or more than S7_DECK when their interiors cross away from their ends. Two decks that only
    meet end to end overlap 0 m."""
    def along(p, q):
        (ax, ay), (bx, by) = p['a'], p['b']
        L = math.hypot(bx - ax, by - ay)
        if L < 1e-6:
            return 0.0
        ux, uy = (bx - ax) / L, (by - ay) / L
        ts = []
        for x, y in np.linspace(q['a'], q['b'], 41):
            t = (x - ax) * ux + (y - ay) * uy
            if 0.5 < t < L - 0.5 and abs(-(x - ax) * uy + (y - ay) * ux) <= S7_DECK:
                ts.append(t)
        return (max(ts) - min(ts)) if len(ts) > 1 else 0.0
    best = max(along(a, b), along(b, a))

    def cross(o, p, q):
        return (p[0] - o[0]) * (q[1] - o[1]) - (p[1] - o[1]) * (q[0] - o[0])
    p, q, r_, s_ = a['a'], a['b'], b['a'], b['b']
    if ((cross(r_, s_, p) > 0) != (cross(r_, s_, q) > 0)) and ((cross(p, q, r_) > 0) != (cross(p, q, s_) > 0)):
        ends = min(math.hypot(e[0] - f[0], e[1] - f[1]) for e in (p, q) for f in (r_, s_))
        if ends > 2.0:
            best = max(best, S7_DECK + 1.0)
    return best


def s7(M, scene, W=None):
    """S7, bridges (from native_bridges): more than 2 bridges whose spans come within 150 m of each other is a tangle (one
    fail per cluster); two decks within 5 m in plan at heights within 3 m: one deck through the other (a fail)."""
    r = Result('S7b', 'bridge tangles: more than 2 bridges in 150 m; deck through deck')
    br = read_bridges(M, scene)
    r.cov['eligible'] = r.cov['judged'] = len(br)
    parent = list(range(len(br)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for i in range(len(br)):
        for j in range(i + 1, len(br)):
            d = seg_dist(br[i]['a'], br[i]['b'], br[j]['a'], br[j]['b'])
            if d <= S7_NEAR:
                parent[find(i)] = find(j)
            if d <= S7_DECK and not (abs(br[i]['deck'] - br[j]['deck']) > 3.0) and deck_overlap(br[i], br[j]) > S7_DECK:
                a, b = br[i], br[j]
                r.add('fail', f"bridges {a['id']} and {b['id']}", f"({(a['c'][0] + b['c'][0]) / 2:.0f},{(a['c'][1] + b['c'][1]) / 2:.0f})",
                      f"deck through deck: {a['kind']} {a['span']:.0f} m (deck {a['deck']:.1f}) and {b['kind']} {b['span']:.0f} m (deck {b['deck']:.1f}) "
                      f"come within {d:.1f} m", key=f"deck:{a['id']}|{b['id']}")
    groups = {}
    for i in range(len(br)):
        groups.setdefault(find(i), []).append(br[i])
    for g in groups.values():
        if len(g) > S7_BRIDGES:
            g = sorted(g, key=lambda b: -b['span'])
            cx = sum(b['c'][0] for b in g) / len(g); cy = sum(b['c'][1] for b in g) / len(g)
            r.add('fail', f'{len(g)} bridges', f'({cx:.0f},{cy:.0f})',
                  f'a tangle: {len(g)} bridges within {S7_NEAR:g} m of each other: ' + ', '.join(f"{b['id']} {b['kind']} {b['span']:.0f} m" for b in g),
                  key='tangle:' + ','.join(sorted(b['id'] for b in g)))
    return r


# ---------------------------------------------------------------------------------------------------------------- S8

def anchors(M, scene):
    """The points a prop may stand near (scene metres): places, wayside sites, roads and paths (every 5 m), and the bridges'
    ends. Returns (points (n, 2), settlement discs [(id, x, y, r)])."""
    pts = []
    for name, cx, cy in ((f'land_places_{scene}.tsv', 2, 3), (f'wilderness_sites_{scene}.tsv', 4, 5)):
        p = plan_table(M, name)
        for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
            if l.startswith('#'):
                continue
            f = l.rstrip(NL).split(TAB)
            try:
                pts.append((float(f[cx]), float(f[cy])))
            except (ValueError, IndexError):
                pass
    for line in read_polylines(plan_table(M, f'native_roads_{scene}.tsv'), 0) + read_polylines(plan_table(M, f'native_land_paths_{scene}.tsv'), 4):
        pts += polyline_points(line)
    for b in read_bridges(M, scene):
        pts += [b['a'], b['b'], b['c']]
    discs = []
    p = plan_table(M, f'land_work_{scene}.tsv')           # fields, vine plots, gardens, pastures: a fence or a vine row's owner
    seen = set()
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#'):
            continue
        f = l.rstrip(NL).split(TAB)
        try:
            if f[0] not in seen:
                seen.add(f[0])
                discs.append(('work:' + f[0], float(f[3]), float(f[4]), float(f[5])))
        except (ValueError, IndexError):
            pass
    p = plan_table(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            discs.append((f[0], float(f[2]), float(f[3]), float(f[6]) if len(f) > 6 else 130.0))
        except (ValueError, IndexError):
            pass
    return np.array(pts, np.float64).reshape(-1, 2), discs


def s8(M, scene, W):
    """Lone props: one of ours over 80 m from every place, wayside site, road or path, bridge end and settlement edge. One
    finding per entity (an entity's meshes count once)."""
    r = Result('S8', f'lone props: ours over {S8_FAR:g} m from any place, road, settlement or bridge')
    P, discs = anchors(M, scene)
    N = Near(P, S8_FAR)
    lone = {}
    for k in base_rows(W):
        row = W.rows[k]
        if not is_ours(row):
            continue
        r.cov['eligible'] += 1
        if kinds.label('natural', row[5]):
            r.exempt('natural:' + kinds.label('natural', row[5]))
            continue
        r.cov['judged'] += 1
        x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
        d, _ = N.nearest(x, y)
        if d <= S8_FAR:
            continue
        if any(math.hypot(x - sx, y - sy) <= sr + S8_FAR for _, sx, sy, sr in discs):
            continue
        lone.setdefault(row[2], (row, x, y, d))
    for key, (row, x, y, d) in lone.items():
        r.add('finding', f'{row[5]} ({row[1]})', f'({x:.0f},{y:.0f})',
              f"over {S8_FAR:g} m from any place, road, settlement or bridge" + (f' (nearest {d:.0f} m)' if d < math.inf else ''), key=key)
    r.notes.append(f'{len(P):,} anchor points, {len(discs)} settlements')
    return r


# ---------------------------------------------------------------------------------------------------------------- S4

S4_SHARE, S4_DEPTH, S4_CELL, S4_SHRINK = 0.10, 0.5, 20.0, 0.1
S4_SKIP = kinds.rx('s4_skip')
NATURAL = kinds.rx('natural')
S4_TREE_LO, S4_TREE_HI = 2.0, 6.0          # a tree's trunk from 2 to 6 m up: inside a building there, through its roof


def _bbox_of(lib, W, sid, cache):
    if sid not in cache:
        meta, meshes = W.shapes[sid]
        T = lib.shape(meta, list(meshes) if meshes else None, coarse=True)
        V = T.reshape(-1, 3)
        cache[sid] = (V.min(0), V.max(0), V[::max(1, len(V) // 400)]) if len(V) else None
    return cache[sid]


def s4(W, lib):
    """Clipping between owners: two base pieces of different owners (a settlement, a tile, our scene) where the smaller one's
    vertices lie inside the other's box (its own frame, shrunk by 0.1 m) for over 10 % of them, or over 0.5 m deep, is a finding.
    Ground pieces and decals are not judged (S4_SKIP). Placed trees whose trunk (2 to 6 m up) stands inside a whole building's
    box: a tree through a roof (a finding per building). Boxes are a coarse stand-in for the shape: false alarms are counted."""
    r = Result('S4', 'clipping between owners; trees through roofs')
    ks = [k for k in base_rows(W) if not S4_SKIP.search(W.rows[k][5]) and not S4_SKIP.search(W.shapes[int(W.shape[k])][0])]
    cache, box = {}, {}
    cells = {}
    for k in ks:
        b = _bbox_of(lib, W, int(W.shape[k]), cache)
        if b is None:
            continue
        lo, hi, _ = b
        C = np.array([[x, y, z] for x in (lo[0], hi[0]) for y in (lo[1], hi[1]) for z in (lo[2], hi[2])])
        Pw = C @ W.M[k][:, :3].T + W.M[k][:, 3]
        wlo, whi = Pw.min(0), Pw.max(0)
        box[k] = (wlo, whi)
        for cx in range(int(wlo[0] // S4_CELL), int(whi[0] // S4_CELL) + 1):
            for cy in range(int(wlo[1] // S4_CELL), int(whi[1] // S4_CELL) + 1):
                cells.setdefault((cx, cy), []).append(k)
    r.cov['eligible'] = r.cov['judged'] = len(box)
    seen = set()
    inv = {}

    def local(k, P):
        if k not in inv:
            A = W.M[k][:, :3]
            inv[k] = np.linalg.inv(A)
        return (P - W.M[k][:, 3]) @ inv[k].T
    def pairs(ks_):
        by = {}
        for k in ks_:
            by.setdefault(owner_of(W.rows[k]), []).append(k)
        gs = list(by.values())
        for i, g1 in enumerate(gs):
            for g2 in gs[i + 1:]:
                for a in g1:
                    for b in g2:
                        yield (a, b) if a < b else (b, a)
    for ks_ in cells.values():
        for a, b in pairs(ks_):
                if (a, b) in seen:
                    continue
                seen.add((a, b))
                ra, rb = W.rows[a], W.rows[b]
                ba, bb_ = whole_building(ra[5]), whole_building(rb[5])
                if not (ba or bb_) or (NATURAL.search(ra[5]) and NATURAL.search(rb[5])):
                    continue          # a building on one side: boxes stand in for buildings well, not for rocks, fences and props
                (alo, ahi), (blo, bhi) = box[a], box[b]
                if (alo > bhi).any() or (blo > ahi).any():
                    continue
                if ba and not bb_:
                    small, big = b, a
                elif bb_ and not ba:
                    small, big = a, b
                else:
                    small, big = (a, b) if np.prod(ahi - alo) <= np.prod(bhi - blo) else (b, a)
                Vs = cache[int(W.shape[small])][2] @ W.M[small][:, :3].T + W.M[small][:, 3]
                L = local(big, Vs)
                lo, hi, _ = cache[int(W.shape[big])]
                lo, hi = lo + S4_SHRINK, hi - S4_SHRINK
                inside = np.all((L > lo) & (L < hi), axis=1)
                if not inside.any():
                    continue
                share = float(inside.mean())
                sc = np.linalg.norm(W.M[big][:, :3], axis=0)
                depth = float(np.max(np.min(np.minimum(L[inside] - lo, hi - L[inside]) * sc, axis=1)))
                if share > S4_SHARE or depth > S4_DEPTH:
                    rs, rbg = W.rows[small], W.rows[big]
                    p = W.M[small][:, 3]
                    r.add('finding', f'{rs[5]} ({owner_of(rs)})', f'({p[0]:.0f},{p[1]:.0f},{p[2]:.1f})',
                          f'{share:.0%} of it inside {rbg[5]} ({owner_of(rbg)}), {depth:.1f} m deep', key=f'clip:{rs[2]}|{rbg[2]}')
    # trees through roofs
    builds = [k for k in box if whole_building(W.rows[k][5])]
    bc = {}
    for k in builds:
        (lo, hi) = box[k]
        for cx in range(int(lo[0] // S4_CELL), int(hi[0] // S4_CELL) + 1):
            for cy in range(int(lo[1] // S4_CELL), int(hi[1] // S4_CELL) + 1):
                bc.setdefault((cx, cy), []).append(k)
    n0 = getattr(W, 'n_base', len(W.rows))
    roof = {}
    for t in range(n0, len(W.rows)):
        if W.rows[t][4] != 'flora_tree':
            continue
        x, y, z = W.M[t][:, 3]
        for k in bc.get((int(x // S4_CELL), int(y // S4_CELL)), ()):
            lo, hi, _ = cache[int(W.shape[k])]
            P = np.array([[x, y, z + S4_TREE_LO], [x, y, z + (S4_TREE_LO + S4_TREE_HI) / 2], [x, y, z + S4_TREE_HI]])
            if np.all((local(k, P) > lo + S4_SHRINK) & (local(k, P) < hi - S4_SHRINK), axis=1).any():
                roof.setdefault(k, []).append(W.rows[t][5])
    for k, trees in roof.items():
        row = W.rows[k]
        p = W.M[k][:, 3]
        r.add('finding', f'{row[5]} ({owner_of(row)})', f'({p[0]:.0f},{p[1]:.0f},{p[2]:.1f})',
              f'{len(trees)} placed tree{"s" if len(trees) > 1 else ""} through it ({", ".join(sorted(set(trees))[:3])})', key=f'roof:{row[2]}')
    r.notes.append(f'{len(seen):,} box pairs tested; {len(roof)} buildings with trees through them')
    return r


# ---------------------------------------------------------------------------------------------------------------- S5

HABITAT = os.path.join(HERE, 'habitat.tsv')


def load_habitat(path=HABITAT):
    out = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + [''] * 6)[:6]
        out.append(dict(rx=re.compile(f[0], re.I), who=f[1], test=f[2], value=float(f[3]), exempt=re.compile(f[4], re.I) if f[4] else None, why=f[5]))
    return out


def s5(M, scene, W, rules_=None):
    """Out of its habitat (habitat.tsv: a name family, whose pieces, a test and its value, owners exempt, why): slope_min (the
    ground's mean slope over a 6 m disc at least this, degrees: boulders on rocky ground), slope_max, water_max (within this many
    metres of water: a fishing hut by the water), dry (its foot over the water), town_max (M7: within this many metres of a
    settlement's disc: a town's street-end barrier). Pieces inside a settlement's disc are its own
    (not judged), unless the row's whose is 'all'."""
    import water as water_
    import water_field as wf
    import grounds
    r = Result('S5', 'out of its habitat (habitat.tsv)')
    rules_ = load_habitat() if rules_ is None else rules_
    G = grounds.fine(M, scene)
    sea = grounds.sea_level(M, scene)
    rd = water_.field(M, scene)
    _, discs = anchors(M, scene)

    def wet(x, y):
        g = float(G.at(np.array([x]), np.array([y]))[0])
        if g == g and g < sea:
            return True
        if rd is not None:
            cls, lv = rd.at_scene(x, y)
            return cls not in (wf.DRY, wf.SEA) and lv is not None and g == g and lv > g
        return False

    def slope(x, y):
        a = np.linspace(0, 2 * math.pi, 9)[:-1]
        X = np.concatenate([[x], x + 3 * np.cos(a)]); Y = np.concatenate([[y], y + 3 * np.sin(a)])
        g = G.at(X, Y)
        d = np.abs(g[1:] - g[0]) / 3.0
        return float(np.degrees(np.arctan(np.nanmean(d)))) if not np.isnan(d).all() else float('nan')

    def near_water(x, y, R):
        for rr in (2.0, R / 4, R / 2, R):
            for t in np.linspace(0, 2 * math.pi, 13)[:-1]:
                if wet(x + rr * math.cos(t), y + rr * math.sin(t)):
                    return True
        return wet(x, y)
    by = {}
    for k in base_rows(W):
        row = W.rows[k]
        rule = next((h for h in rules_ if h['rx'].search(row[5])), None)
        if rule is None:
            continue
        ours = is_ours(row)
        if (rule['who'] == 'ours' and not ours) or (rule['who'] == 'native' and ours):
            continue
        r.cov['eligible'] += 1
        x, y = float(W.M[k][0, 3]), float(W.M[k][1, 3])
        if (rule['exempt'] and rule['exempt'].search(owner_of(row))) or (rule['who'] != 'all' and any(
                math.hypot(x - sx, y - sy) <= sr for _, sx, sy, sr in discs)):
            r.cov['exempt'] += 1
            continue
        t, v = rule['test'], rule['value']
        if t in ('slope_min', 'slope_max'):
            s_ = slope(x, y)
            if s_ != s_:
                r.cant(f'{row[5]} ({owner_of(row)})', f'({x:.0f},{y:.0f})', 'no fine ground under it', key=row[2])
                continue
            bad = s_ < v if t == 'slope_min' else s_ > v
            what = f'on a {s_:.0f} deg slope ({"under" if t == "slope_min" else "over"} {v:g})'
        elif t == 'water_max':
            bad = not near_water(x, y, v)
            what = f'no water within {v:g} m'
        elif t == 'dry':
            bad = wet(x, y)
            what = 'its foot in water'
        elif t == 'town_max':                             # (M7) a town's own piece: within this many metres of a settlement's disc
            out_, sid_ = min(((math.hypot(x - sx, y - sy) - sr, s_id) for s_id, sx, sy, sr in discs if not s_id.startswith("work:")), default=(float('inf'), '-'))
            bad = out_ > v
            what = f'{out_:.0f} m outside the nearest settlement ({sid_})' if out_ != float('inf') else 'no settlement in the world'
        else:
            raise ValueError(f'habitat.tsv: test {t!r}')
        r.cov['judged'] += 1
        if bad:
            by.setdefault((rule['why'], owner_of(row)), []).append((row, x, y, what))
    for (why, owner), items in sorted(by.items(), key=lambda kv: -len(kv[1])):
        row, x, y, what = items[0]
        names = {}
        for it in items:
            names[it[0][5]] = names.get(it[0][5], 0) + 1
        r.add('finding', f'{len(items)} x {why} ({owner})', f'({x:.0f},{y:.0f})',
              f'{what} (the first); ' + ', '.join(f'{k} {v}' for k, v in sorted(names.items(), key=lambda kv: (-kv[1], kv[0]))[:4]),
              key=f'{why}:{owner}')
    return r
