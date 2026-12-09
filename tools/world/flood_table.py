"""River floods (G2's weather, coordinator 2026-10-24): per river reach its streamed water planes, normal level, a
flood level, the planes that show the flood, and the fords and low road stretches the flood covers.

The flood is the water fill's own rule (water_fill.py) at a raised level: the reach's water spreads from its planes over
ground lower than the flood level, at most MARGIN vertices (~200 m) beyond them and never onto a settlement's ground;
where it would run out of that corridor onto dry ground (above the normal level) lower than the flood, the level comes
down to that rim (as the fill does), so a flood plane's edge stands only where the normal water's edge already does.
Raising the normal planes instead would show their edges: most stand within 0.15 m of the ground beside them.

Settlement water (a village's stream, a town's moat or harbour; the fill's settlement bodies) gets no flood planes:
water rising on a settlement's own ground would stand in its streets and houses. Its rows list the fords across it
(the countryside's footpath fords mostly cross villages' streams), so the runtime can close them on the same days.

The runtime (G2, Gameplay: spring thaw and heavy-rain days) adds a reach's flood planes (they cover its normal planes,
which can stay) and closes the fords and road stretches listed to the player and local walkers; campaign ford faces
are never touched.

river_flood_<world>.tsv, one row per water body, tab separated, positions in world metres (as water_planes_<world>.tsv):
  body          id: reach_<n> (a river reach, the water fill's body name) or the settlement id; stable within one build
  kind          river | settlement
  level_m       normal water level: every plane of the body stands at it (its z in water_planes_<world>.tsv)
  rise_m        flood level - level_m: the size rule (0.5-2.0 m by the reach's water area: 1 ha 0.5, 10 ha 1.25, 100 ha 2)
                or less where the rim holds no more; 0 = no flood planes (a settlement's water; a reach whose valley
                opens out under MIN_RISE)
  area_m2       the normal planes' area
  planes        row indices (0-based) in water_planes_<world>.tsv, comma separated
  flood_planes  row indices (0-based) in river_flood_planes_<world>.tsv, comma separated
  fords         id@x,y,half_m,depth_m;...  fords under the flood (a settlement: under its normal water): the deepest
                point, half the covered length, the water over that point
  roads         id@x0,y0>x1,y1,length_m,depth_m;...  road stretches under a river's flood (bridge decks left out)
  Ids in fords and roads are native_road_graph_<world>.tsv segment ids or the countryside's path ids (cs_...).
river_flood_planes_<world>.tsv: cx cy z sx sy body, the first five as water_planes_<world>.tsv (the water_plane
prefab, 1 m square, scaled sx x sy).
"""
import math
import os
from types import SimpleNamespace

import numpy as np

import water_fill as wf

STEP = 4.0          # m: road polylines are sampled at most this far apart
MIN_DEPTH = 0.05    # m: shallower than this over the road is not under water
BRIDGE_CLEAR = 8.0  # m: road samples this close to a bridge deck's line stand on the deck
MARGIN = 16         # vertices (~200 m) a flood may spread beyond the reach's own planes (6 left the flat floodplains dry)
MIN_RISE = 0.3      # m: a flood lower than this is no flood


def rise_for(area):
    return float(np.clip(0.5 + 0.75 * (math.log10(max(area, 1.0)) - 4.0), 0.5, 2.0))


def _ground(H, sp, x, y):
    j = np.clip(x / sp, 0.0, H.shape[1] - 1.001); i = np.clip(y / sp, 0.0, H.shape[0] - 1.001)
    j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
    return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti


def _dense(p):
    out = [p[:1]]
    for a, b in zip(p[:-1], p[1:]):
        n = max(1, int(math.ceil(float(np.hypot(*(b - a))) / STEP)))
        out.append(a + (b - a) * (np.arange(1, n + 1)[:, None] / n))
    return np.concatenate(out)


def _near_deck(q, decks):
    near = np.zeros(len(q), bool)
    for a, b, _ in decks:
        a, b = np.asarray(a, float), np.asarray(b, float)
        d = b - a
        t = np.clip(((q - a) @ d) / max(float(d @ d), 1e-9), 0.0, 1.0)
        near |= np.hypot(*(q - (a + t[:, None] * d)).T) < BRIDGE_CLEAR
    return near


def _flood(n, r, L, H, owned):
    """A river reach's flood: (level, mask, window origin, rectangles) or None. L: body index + 1 per vertex under the
    normal planes."""
    n0, n1 = H.shape
    i0, i1, j0, j1 = r['box']
    m = MARGIN + 2
    a0, a1, b0, b1 = max(0, i0 - m), min(n0, i1 + m + 1), max(0, j0 - m), min(n1, j1 + m + 1)
    Lw, Hw = L[a0:a1, b0:b1], H[a0:a1, b0:b1]
    own = Lw == n + 1
    foreign = (Lw != 0) & ~own
    corridor = wf._dilate(own, MARGIN) & ~foreign
    if owned is not None:
        corridor &= ~owned[a0:a1, b0:b1]
    W = r['level'] + r['target']
    for _ in range(20):
        F = wf._flood(Hw, own, corridor, W)
        # Other water is never a rim (the flood meets the next reach at a step, a weir, as the normal water does), and
        # ground already under the normal level beside the reach (a town's ground, a fall) is a seam the normal water
        # lives with too: only dry ground the flood would spill onto holds it down.
        rim = wf._dilate(F) & ~corridor & ~foreign & (Hw < W) & (Hw >= r['level'] - 0.05)
        if not rim.any():
            break
        W = float(Hw[rim].min()) - 0.05
        if W < r['level'] + MIN_RISE:
            return None
    else:
        return None
    # The flood's planes may run under a higher neighbour's water, never over a lower one's.
    lv = np.where(Lw > 0, L_levels[np.maximum(Lw - 1, 0)], -np.inf)
    above = foreign & (lv >= W)
    rects = wf.cover(SimpleNamespace(flood=F, W=W), Hw, foreign & ~F, above)
    return W, F, (a0, b0), rects


L_levels = np.zeros(1)


def table(planes, names, H, sp, segments=(), decks=(), owned=None):
    """(bodies, flood planes). planes: water_fill's [(cx, cy, sx, sy, z)] in scene metres, in the order of
    water_planes_<world>.tsv; names: each plane's body name; segments: road segments (scene metres) with id, flags, pts;
    decks: [(a, b, deck z)] bridge deck lines; owned: settlement ground per vertex (no flood there)."""
    global L_levels
    L = np.zeros(H.shape, np.int32)          # vertex -> body index + 1 under its normal planes
    ids, bodies, boxes = {}, [], []
    for k, ((cx, cy, sx, sy, z), nm) in enumerate(zip(planes, names)):
        j0, j1 = int(round((cx - sx / 2) / sp)), int(round((cx + sx / 2) / sp))
        i0, i1 = int(round((cy - sy / 2) / sp)), int(round((cy + sy / 2) / sp))
        boxes.append((i0, i1, j0, j1))
        if nm not in ids:
            ids[nm] = len(bodies)
            bodies.append(dict(body=nm, kind='river' if nm.startswith('reach_') else 'settlement', level=float(z), planes=[],
                               area=0.0, box=[i0, i1, j0, j1], flood_planes=[], fords=[], roads=[], rise=0.0, target=0.0))
        b = bodies[ids[nm]]
        b['planes'].append(k)
        b['area'] += sx * sy
        b['box'] = [min(b['box'][0], i0), max(b['box'][1], i1), min(b['box'][2], j0), max(b['box'][3], j1)]
    # Settlements first, rivers over them: a vertex both cover is the river's.
    for n, b in sorted(enumerate(bodies), key=lambda nb: nb[1]['kind'] == 'river'):
        for k in b['planes']:
            i0, i1, j0, j1 = boxes[k]
            L[i0:i1 + 1, j0:j1 + 1] = n + 1
    L_levels = np.array([b['level'] for b in bodies] or [0.0])
    FL = np.zeros(H.shape, np.int32)         # vertex -> body index + 1 under its flood (the first reach to flood it)
    fplanes = []
    for n, b in enumerate(bodies):
        if b['kind'] != 'river':
            continue
        b['target'] = rise_for(b['area'])
        got = _flood(n, b, L, H, owned)
        if got is None:
            continue
        W, F, (a0, b0), rects = got
        if not rects:
            continue
        b['rise'] = W - b['level']
        w = FL[a0:a0 + F.shape[0], b0:b0 + F.shape[1]]
        w[F & (w == 0)] = n + 1
        for p0, q0, p1, q1 in rects:
            x0, x1 = (b0 + q0) * sp, (b0 + q1) * sp
            y0, y1 = (a0 + p0) * sp, (a0 + p1) * sp
            b['flood_planes'].append(len(fplanes))
            fplanes.append(((x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0, W, b['body']))
    # Under water: a river's flood (FL), else a settlement's normal water (L, settlement bodies only).
    is_set = np.array([b['kind'] == 'settlement' for b in bodies] + [False])
    tops = np.array([b['level'] + b['rise'] for b in bodies] or [0.0])
    n0, n1 = H.shape
    for s in segments:
        p = np.asarray(s['pts'], dtype=np.float64)
        if len(p) < 2:
            continue
        ford = 'ford' in s.get('flags', ())
        q = _dense(p)
        ii = np.clip(np.round(q[:, 1] / sp).astype(int), 0, n0 - 1); jj = np.clip(np.round(q[:, 0] / sp).astype(int), 0, n1 - 1)
        lab = FL[ii, jj]
        if ford:
            ls = L[ii, jj]
            lab = np.where((lab == 0) & is_set[np.where(ls > 0, ls - 1, len(bodies))], ls, lab)
        if not (lab > 0).any():
            continue
        g = _ground(H, sp, q[:, 0], q[:, 1])
        top = np.where(lab > 0, tops[np.maximum(lab - 1, 0)], -np.inf)
        wet = (lab > 0) & (top - g > MIN_DEPTH)
        if len(decks) and wet.any():
            wet &= ~_near_deck(q, decks)
        k = 0
        while k < len(q):
            if not wet[k]:
                k += 1
                continue
            v, e = lab[k], k
            while e + 1 < len(q) and wet[e + 1] and lab[e + 1] == v:
                e += 1
            seg = q[k:e + 1]
            length = float(np.hypot(*np.diff(seg, axis=0).T).sum()) if e > k else STEP
            depth = top[k:e + 1] - g[k:e + 1]
            deep = k + int(np.argmax(depth))
            b = bodies[v - 1]
            if ford:
                b['fords'].append((str(s['id']), q[deep], length / 2, float(depth.max())))
            else:
                b['roads'].append((str(s['id']), seg[0], seg[-1], length, float(depth.max())))
            k = e + 1
    return bodies, fplanes


def owned_mask(towns, shape, sp, cx0=0.0, cy0=0.0, pad=10.0):
    """Settlement ground per vertex: within each settlement's outer radius (+ pad) of its world position."""
    owned = np.zeros(shape, bool)
    for t in towns or ():
        r = getattr(t, 'outer', None) or getattr(t, 'radius', 0.0)
        x, y = float(t.world[0]) - cx0, float(t.world[1]) - cy0
        i0, i1 = max(0, int((y - r - pad) / sp)), min(shape[0], int((y + r + pad) / sp) + 2)
        j0, j1 = max(0, int((x - r - pad) / sp)), min(shape[1], int((x + r + pad) / sp) + 2)
        if i0 >= i1 or j0 >= j1:
            continue
        yy, xx = np.mgrid[i0:i1, j0:j1] * sp
        owned[i0:i1, j0:j1] |= np.hypot(xx - x, yy - y) <= r + pad
    return owned


def write(module_dir, scene, planes, names, H, sp, segments=(), decks=(), owned=None, cx0=0.0, cy0=0.0, log=print):
    path = os.path.join(module_dir, f'river_flood_{scene}.tsv')
    ppath = os.path.join(module_dir, f'river_flood_planes_{scene}.tsv')
    bodies, fplanes = table(planes, names, H, sp, segments, decks, owned)
    if not bodies:
        for p in (path, ppath):
            if os.path.exists(p):
                os.remove(p)
        log('river floods: no water bodies')
        return bodies, fplanes
    # scene metres: the game's RiverFloods reads them so (a window's were map metres until 2026-11-22, window_tables.py; on a whole map both
    # are the same). cx0, cy0 are kept for the callers.
    xy = lambda p: f'{p[0]:.1f},{p[1]:.1f}'
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write('# body\tkind\tlevel_m\trise_m\tarea_m2\tplanes\tflood_planes\tfords id@x,y,half_m,depth_m;...\t'
                 'roads id@x0,y0>x1,y1,length_m,depth_m;... (flood_table.py)\n')
        for b in bodies:
            fords = ';'.join(f'{i}@{xy(p)},{h:.1f},{d:.2f}' for i, p, h, d in b['fords'])
            roads = ';'.join(f'{i}@{xy(a)}>{xy(c)},{ln:.1f},{d:.2f}' for i, a, c, ln, d in b['roads'])
            fh.write(f"{b['body']}\t{b['kind']}\t{b['level']:.3f}\t{b['rise']:.2f}\t{b['area']:.0f}\t{','.join(map(str, b['planes']))}\t"
                     f"{','.join(map(str, b['flood_planes']))}\t{fords}\t{roads}\n")
    with open(ppath, 'w', encoding='utf-8', newline='') as fh:
        for cx, cy, sx, sy, z, nm in fplanes:
            fh.write(f'{cx:.3f}\t{cy:.3f}\t{z:.3f}\t{sx:.3f}\t{sy:.3f}\t{nm}\n')
    rivers = [b for b in bodies if b['kind'] == 'river']
    flooded = [b for b in rivers if b['rise'] > 0]
    rises = np.array([b['rise'] for b in flooded] or [0.0])
    km = sum(x[3] for b in bodies for x in b['roads']) / 1000
    log(f'river floods: {len(rivers)} river reaches, {len(flooded)} flood (rise p50 {np.median(rises):.2f} m, max {rises.max():.2f}; '
        f'{sum(b["rise"] < b["target"] - 0.01 for b in flooded)} held lower by their rim), {len(fplanes)} flood planes, '
        f'{sum(len(b["fords"]) for b in rivers)} fords and {km:.1f} km of road under a flood; '
        f'{sum(len(b["fords"]) for b in bodies if b["kind"] == "settlement")} fords across settlement water -> {os.path.basename(path)}')
    return bodies, fplanes
