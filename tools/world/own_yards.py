"""--own-yards (R-134, default off): a levelled yard under each of our own buildings that wild_build stands in a window (its
inns, alehouses, mills, chapels, churches, clamps, towers, tolls: wplan['polys']), on the FINAL fine heights, right after
native_seat. Native buildings are never moved or cut: the land is brought to ours.

The player moment: an alehouse on a hillside stands on a flat yard, its uphill wall not sunk into the slope, its door at the
ground, the yard falling away to the field in a soft bank, not a cliff.

Per building (its footprint rectangle, map metres):
- the pad's level is the HIGHEST drawn ground under the footprint (so no wall is buried; a fall over FILL_MAX m is listed, not
  touched: wild_build's fit_site keeps falls under 1.8 m, so this is a guard);
- the footprint and YARD m round it are filled up to that level (fill only, never cut);
- past the yard the fill eases down on a cosine profile over (pi/2) L / tan(GENTLE) m (native_seat's 14 degree bank; L the drop
  to the lowest ground the bank reaches), then keeps falling at GENTLE and, where the land falls away steeper, fades out by
  YARD + 2 runs; nothing is filled where water stands (the water level grid) or by the sea;
- the coarse heights are raised where the fine ground rose (the game's GetTerrainHeight reads them), and every runtime-asset row
  standing in a yard gets 'auto+dz' so CustomAssets.Spawn's lowest-coarse-ground rule puts its base on the pad's level.

Census: own_yards_<scene>.tsv (id, x, y, level, fall, filled to, samples raised, what). The inspector's O1 (inspector/ours.py)
judges the result: the relief of the drawn ground under each of our buildings."""
import json
import math
import os

import numpy as np

YARD, FILL_MAX, GENTLE = 2.0, 3.0, 14.0
LIFT_MAX = 1.0                     # vc13 a75b50d6: the drawn ground is lifted to the coarse round a yard by at most this much
ROAD_KEEP, ROAD_EASE = 1.0, 8.0   # vc13 R1 g201: no fill within a carriageway's half + 1 m; it eases in over the next 8 m
# D144 (--own-yards-feet, 12-01): the wall foot. Fill only left the uphill ground at the footprint's edge, and the coarse lift
# raised the first fine node past it (the 12.7 m coarse straddles the pad and the slope), so the drawn ground climbed from the
# wall line and every fine triangle touching the footprint's edge read 0.3-0.6 m over the base (O1, plan dd4b9365: gate tower,
# chapel, clamps, press, windmill, bath house, motte, watchtower, monastery). A strip FOOT_CELLS fine quads wide round the yard
# stays at its level: cut down to it (by at most CUT_MAX m; never in water or on a carriageway) and never lifted. One quad
# clears them all; the plan's spawned props in such a strip: 0 floats at 1.0-1.2 quads, 2 at 1.42 (d144_sim on plan 1f1b6882).
FOOT_CELLS, CUT_MAX = 1.2, 1.0
_KINDS = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'inspector', 'kinds.tsv')


def ours_building_rx(path=_KINDS):
    """The inspector's 'ours_building' pattern (kinds.tsv): which runtime assets are our buildings (O1 judges them)."""
    import re
    for l in open(path, encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if f and f[0] == 'ours_building' and len(f) > 2:
            return re.compile(f[2])
    raise KeyError('ours_building')


def road_weight(X, Y, roads):
    """[0..1] per sample (window-metre X, Y): 0 on a carriageway (roads [(pts, half)]) and ROAD_KEEP m round it, 1 from ROAD_EASE m
    further out (smoothstep between), so a yard's bank never changes a road's own surface or its grade."""
    w = np.ones(X.shape)
    if not roads:
        return w
    x0, x1, y0, y1 = float(X.min()), float(X.max()), float(Y.min()), float(Y.max())
    for pts, half in roads:
        P = np.asarray(pts, np.float64)
        if len(P) < 2:
            continue
        m = float(half) + ROAD_KEEP + ROAD_EASE
        if P[:, 0].max() < x0 - m or P[:, 0].min() > x1 + m or P[:, 1].max() < y0 - m or P[:, 1].min() > y1 + m:
            continue
        for (ax, ay), (bx, by) in zip(P[:-1], P[1:]):
            if max(ax, bx) < x0 - m or min(ax, bx) > x1 + m or max(ay, by) < y0 - m or min(ay, by) > y1 + m:
                continue
            dx, dy = bx - ax, by - ay
            L = dx * dx + dy * dy
            t = np.zeros(X.shape) if L <= 0 else np.clip(((X - ax) * dx + (Y - ay) * dy) / L, 0.0, 1.0)
            d = np.hypot(X - (ax + t * dx), Y - (ay + t * dy))
            s = np.clip((d - float(half) - ROAD_KEEP) / ROAD_EASE, 0.0, 1.0)
            w = np.minimum(w, s * s * (3 - 2 * s))
    return w


def is_watermill(pid):
    """wild_build's id for a watermill on its river (lp_mill_N); windmills (lp_windmill_N) get yards."""
    return pid.startswith('lp_mill_')


def rect_frame(fp):
    """(centre, unit u, unit v, half a, half b) of a footprint rectangle given as its 4 corners in order."""
    P = np.asarray(fp, np.float64)[:4, :2]
    c = P.mean(0)
    u, v = P[1] - P[0], P[3] - P[0]
    a, b = np.linalg.norm(u) / 2, np.linalg.norm(v) / 2
    return c, u / max(2 * a, 1e-9), v / max(2 * b, 1e-9), a, b


def rect_dist(X, Y, frame):
    """Signed distance from the rectangle (negative inside), m."""
    c, u, v, a, b = frame
    dx, dy = X - c[0], Y - c[1]
    qx, qy = np.abs(dx * u[0] + dy * u[1]) - a, np.abs(dx * v[0] + dy * v[1]) - b
    out = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
    return out + np.minimum(np.maximum(qx, qy), 0)


def yard_surface(g0, d, level, wet=None, keep=None):
    """(new heights, L, run): the yard over the ground g0 (window samples), d the samples' distance from the footprint.
    keep: [0..1] per sample, the share of the fill allowed there (road_weight)."""
    tg = math.tan(math.radians(GENTLE))
    ok = ~np.isnan(g0)
    reach = YARD
    for _ in range(3):              # the bank's drop: down to the lowest ground it reaches (two passes settle it)
        near = (d <= reach) & ok
        low = float(np.nanmin(g0[near])) if near.any() else level
        L = min(max(level - low, 0.0), FILL_MAX) + 0.1     # a crag's foot is not the bank's: plan 8 banked 12-33 m down cliffs
        R = (math.pi / 2) * L / tg
        reach = YARD + R
    t = np.clip((d - YARD) / R, 0.0, 1.0)
    hill = level - L * (1.0 - 0.5 * (1.0 + np.cos(math.pi * t))) - np.maximum(d - YARD - R, 0.0) * tg
    hill = np.where(d <= YARD, level, hill)
    # where the land falls away steeper than the bank, the fill stops by YARD + 2 R, fading over its last half run
    s = np.clip((d - YARD - 1.5 * R) / (0.5 * R), 0.0, 1.0)
    w = 1.0 - s * s * (3 - 2 * s)
    # fill never more than FILL_MAX: the pad needs at most that (a steeper footprint is left), and past it the bank follows the
    # land down instead of building an embankment over a cliff (plan 8, 11-30: ob_toll_8 filled 33 m, crag towers 12-23 m)
    add = np.minimum(np.maximum(hill - np.nan_to_num(g0, nan=1e9), 0.0), FILL_MAX) * w
    if wet is not None:
        add = np.where(wet, 0.0, add)
    if keep is not None:
        add = add * np.where(d <= YARD, 1.0, keep)   # (the pad and yard keep their fill: a footprint may stand 1.5 m off a road)
    return np.where(np.isnan(g0), g0, g0 + add), L, R


def _bilinear(H, sp, x, y):
    j = min(max(x / sp, 0.0), H.shape[1] - 1.001)
    i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
    j0, i0 = int(j), int(i)
    tj, ti = j - j0, i - i0
    return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)


def coarse_tri(H, sp, X, Y):
    """The coarse heights as the engine draws and queries them (window metres, arrays): each quad two triangles split along
    (0,0)-(1,1) (build_native_scene.coarse_at, inspector grounds.Grid.at)."""
    ny, nx = H.shape
    fx = np.clip(np.asarray(X, np.float64) / sp, 0.0, nx - 1.001)
    fy = np.clip(np.asarray(Y, np.float64) / sp, 0.0, ny - 1.001)
    i = np.minimum(fx.astype(int), nx - 2)
    j = np.minimum(fy.astype(int), ny - 2)
    u, v = fx - i, fy - j
    a, b, c, e = H[j, i], H[j, i + 1], H[j + 1, i], H[j + 1, i + 1]
    return np.where(u >= v, a + (b - a) * u + (e - b) * v, a + (c - a) * v + (e - c) * u)


def asset_footprint(repo_assets, name, _c={}):
    if name not in _c:
        p = os.path.join(repo_assets, name + '.json')
        _c[name] = [tuple(q[:2]) for q in json.load(open(p, encoding='utf-8')).get('footprint', ())] if os.path.exists(p) else []
    return _c[name]


BASE_DZ = 0.5    # a mesh vertex this close above the asset's base (z 0, or its lowest if that is higher) touches the ground


def asset_base(repo_assets, name, _c={}):
    """(x0, y0, x1, y1) local metres: the rectangle over which the asset's mesh meets the ground. An inn's forecourt and annex
    reach 12-14 m past its declared footprint (the building alone), a motte's bank 9 m (vc13 plan 29e282ae: lp_inn_4's
    forecourt hung 0.8 m over the road-side ground once the yard's bank eased off the road). None without mesh data."""
    if name not in _c:
        p = os.path.join(repo_assets, name + '.json')
        b = None
        if os.path.exists(p):
            parts = json.load(open(p, encoding='utf-8')).get('parts') or ()
            V = [np.asarray(q['v'], np.float64).reshape(-1, 3) for q in parts if q.get('v')]
            if V:
                V = np.concatenate(V)
                lo = V[V[:, 2] <= max(float(V[:, 2].min()), 0.0) + BASE_DZ]
                b = (float(lo[:, 0].min()), float(lo[:, 1].min()), float(lo[:, 0].max()), float(lo[:, 1].max()))
        _c[name] = b
    return _c[name]


def base_frames(custom, repo_assets):
    """rect frames (map metres) of where each runtime-asset row (asset, x, y, yaw, dz) meets the ground."""
    out = []
    for row in custom:
        b = asset_base(repo_assets, row[0])
        if b is None:
            continue
        x, y, yaw = float(row[1]), float(row[2]), float(row[3])
        c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
        out.append(rect_frame([(x + c * px - s * py, y + s * px + c * py)
                               for px, py in ((b[0], b[1]), (b[2], b[1]), (b[2], b[3]), (b[0], b[3]))]))
    return out


def loose_polys(custom, polys, cx0, cy0, repo_assets, is_building):
    """Yards for our buildings that stand outside every site's yard (D144: the motte's gate tower is 'nonav', so wild_build's
    site rectangle leaves it out and it stood on the bare slope, 0.65 m in on its uphill side). One (id, footprint window
    metres, disc) per custom row (asset, x, y, yaw, dz; map metres) whose asset is_building, has a footprint and does not
    stand within YARD of a site's footprint: its rectangle covers its declared footprint and where its mesh meets the ground
    (asset_base: the gate tower's footprint is one leg, its base both)."""
    frs = [rect_frame(fp) for _pid, fp, _disc in polys]
    out = []
    for asset, x, y, yaw, _dz in custom:
        if not is_building(asset):
            continue
        fp = asset_footprint(repo_assets, asset)
        if len(fp) < 3:
            continue
        xw, yw = float(x) - cx0, float(y) - cy0
        if any(float(rect_dist(np.array([xw]), np.array([yw]), f_)[0]) <= YARD for f_ in frs):
            continue
        b = asset_base(repo_assets, asset)
        xs, ys = [p[0] for p in fp], [p[1] for p in fp]
        r = (min(xs), min(ys), max(xs), max(ys))
        if b is not None:
            r = (min(r[0], b[0]), min(r[1], b[1]), max(r[2], b[2]), max(r[3], b[3]))
        c, s = math.cos(math.radians(float(yaw))), math.sin(math.radians(float(yaw)))
        P = [(xw + c * px - s * py, yw + s * px + c * py) for px, py in ((r[0], r[1]), (r[2], r[1]), (r[2], r[3]), (r[0], r[3]))]
        fr = rect_frame(P)
        frs.append(fr)
        out.append((f'own:{asset}@{float(x):.0f},{float(y):.0f}', P, (xw, yw, math.hypot(fr[3], fr[4]))))
    return out


def runtime_z(H, sp, cx0, cy0, x, y, yaw_deg, fp):
    """CustomAssets.Spawn's 'auto' height: the lowest coarse ground at the footprint's corners and the origin (map metres in)."""
    c, s = math.cos(math.radians(yaw_deg)), math.sin(math.radians(yaw_deg))
    pts = [(x, y)] + [(x + c * px - s * py, y + s * px + c * py) for px, py in fp]
    return min(_bilinear(H, sp, px - cx0, py - cy0) for px, py in pts)


def level(fine, polys, H, sp, cx0, cy0, water_level=None, sea=None, log=print, roads=(), bases=(), feet=0.0):
    """Lay every yard. fine: native_seat.Fine on the written fine heights; polys: wplan['polys'] (window metres); H the coarse
    heights (window metres, raised in place); water_level: the coarse water grid (nan / -inf where dry) or None; roads: the
    carriageways [(pts, half)] window metres, which no fill touches (road_weight), except under bases (base_frames, map
    metres: where our assets meet the ground) and YARD m round them. feet: the wall-foot strip in fine quads (FOOT_CELLS with
    --own-yards-feet; 0 off): the ground that far round the footprint is cut to the yard's level and not lifted.
    Returns (rows, {id: (frame map metres, level)}, coarse vertices raised, fine nodes rewritten)."""
    rows, yards, raised_c, nodes_t = [], {}, 0, set()
    for pid, fp, _disc in polys:
        fpm = [(px + cx0, py + cy0) for px, py in fp]
        fr = rect_frame(fpm)
        if is_watermill(pid):
            # a watermill is set into its bank, its wheel on the river (wild_build seats it there): a yard lifts the wheel
            # side over the water (plan 7, 11-29: lp_mill_2 levelled, S1 "a support that floats" 1.5 m). O1 takes its
            # uphill side in the bank up to FILL_MAX m.
            rows.append((pid, fr[0][0] - cx0, fr[0][1] - cy0, float('nan'), 0.0, 0.0, 0, 'a watermill: set into its bank'))
            continue
        reach = max(fr[3], fr[4]) + YARD + (math.pi / 2) * (FILL_MAX + 0.1) / math.tan(math.radians(GENTLE)) * 1.5 + 4.0
        g0, (wx0, wy0), q, ij0 = fine.window(fr[0][0] - reach, fr[0][1] - reach, fr[0][0] + reach, fr[0][1] + reach)
        n0, n1 = g0.shape
        X, Y = np.meshgrid(wx0 + np.arange(n1) * q, wy0 + np.arange(n0) * q)
        d = rect_dist(X, Y, fr)
        under = (d <= 0.0) & ~np.isnan(g0)
        if not under.any():
            rows.append((pid, fr[0][0] - cx0, fr[0][1] - cy0, float('nan'), 0.0, 0.0, 0, 'no fine ground'))
            continue
        lv, lo = float(np.nanmax(g0[under])), float(np.nanmin(g0[under]))
        if lv - lo > FILL_MAX:
            rows.append((pid, fr[0][0] - cx0, fr[0][1] - cy0, lv, lv - lo, 0.0, 0, 'too steep: left'))
            continue
        wet = None
        if water_level is not None or sea is not None:
            wet = np.zeros(g0.shape, bool)
            if water_level is not None:
                ii = np.clip(np.round((Y - cy0) / sp).astype(int), 0, water_level.shape[0] - 1)
                jj = np.clip(np.round((X - cx0) / sp).astype(int), 0, water_level.shape[1] - 1)
                wv = water_level[ii, jj]
                wet |= np.isfinite(wv) & (wv > np.nan_to_num(g0, nan=-1e9) - 0.5)
            if sea is not None:
                wet |= np.nan_to_num(g0, nan=-1e9) < sea + 0.3
        if wet is not None and wet[under].any():
            # a building over the water (a watermill on its bank) keeps its seat: fill stops at the water, so a yard level with
            # the bank top lifted three mills 1.5 m over their river (plan 6, 11-29: S1 "a support that floats")
            rows.append((pid, fr[0][0] - cx0, fr[0][1] - cy0, lv, lv - lo, 0.0, 0, 'at the water: left'))
            continue
        keep = road_weight(X - cx0, Y - cy0, roads) if roads else None
        if keep is not None:
            # the road eases no fill under any of our assets' real ground contact (an inn's forecourt) nor YARD m round it
            for bf in bases:
                if abs(bf[0][0] - fr[0][0]) <= reach + bf[3] + bf[4] and abs(bf[0][1] - fr[0][1]) <= reach + bf[3] + bf[4]:
                    keep = np.where(rect_dist(X, Y, bf) <= YARD, 1.0, keep)
        g, L, R = yard_surface(g0, d, lv, wet, keep)
        changed = np.isfinite(g) & (g > g0 + 0.02)
        strip = np.zeros(g.shape, bool)
        if feet > 0:
            # D144: the wall foot. The strip's ground over the yard's level is cut to it (at most CUT_MAX; a carriageway's
            # surface keeps its own, as road_weight eases fill off it)
            strip = (d > 0.0) & (d <= feet * q) & np.isfinite(g)
            if wet is not None:
                strip &= ~wet
            over = strip & (g > lv + 0.005)
            cut = np.minimum(g - lv, CUT_MAX) * (1.0 if keep is None else keep)
            g = np.where(over, g - cut, g)
            changed |= over & (cut > 0.005)
        yards[pid] = (fr, lv)
        rows.append((pid, fr[0][0] - cx0, fr[0][1] - cy0, lv, lv - lo, float(np.nanmax(g - g0)) if changed.any() else 0.0,
                     int(changed.sum()), 'levelled' if changed.any() else 'level already'))
        if not changed.any():
            continue
        c0 = coarse_tri(H, sp, X - cx0, Y - cy0)
        jr = range(max(0, int((wx0 - cx0) / sp)), min(H.shape[1], int((wx0 + n1 * q - cx0) / sp) + 1))
        ir = range(max(0, int((wy0 - cy0) / sp)), min(H.shape[0], int((wy0 + n0 * q - cy0) / sp) + 1))
        for i in ir:
            for j in jr:
                r_, c_ = int(round((cy0 + i * sp - wy0) / q)), int(round((cx0 + j * sp - wx0) / q))
                if 0 <= r_ < n0 and 0 <= c_ < n1 and changed[r_, c_] and g[r_, c_] > H[i, j] + 0.02:
                    H[i, j] = g[r_, c_]
                    raised_c += 1
        # the props the game spawns round our buildings (WildernessLife) stand on the coarse ground: where a cell straddles the
        # flat pad and the higher natural ground, or a raised vertex lifts a triangle past the fill, the coarse stands over the
        # drawn ground (vc13 plan a75b50d6: a hay cart 0.6 m up at ob_press_village_V6_1). Outside the footprint the drawn
        # ground is filled up to the coarse wherever this yard changed either (fill only; never in water).
        c1 = coarse_tri(H, sp, X - cx0, Y - cy0)
        # (a gap over LIFT_MAX is a cliff the 12.7 m grid cannot draw, not a yard's: left; never over FILL_MAX on the ground)
        c1 = np.minimum(c1, g0 + FILL_MAX)
        lift = np.isfinite(g) & (d > 0.0) & (changed | (c1 > c0 + 0.01)) & (c1 > g + 0.02) & (c1 - g <= LIFT_MAX) & ~strip
        if wet is not None:
            lift &= ~wet
        if keep is not None:
            lift &= keep > 0.0                       # a carriageway keeps its own surface (road_weight eases the lift too)
            g = np.where(lift, g + (c1 - g) * keep, g)
        else:
            g = np.where(lift, c1, g)
        changed |= lift
        nodes_t |= fine.write_window(g, ij0, changed)
    if log:
        by = {}
        for r in rows:
            by[r[7]] = by.get(r[7], 0) + 1
        log('own yards: ' + ', '.join(f'{k} {v}' for k, v in sorted(by.items())) + f'; {len(nodes_t)} fine nodes and {raised_c} coarse vertices raised')
    return rows, yards, raised_c, nodes_t


def seat_rows(custom, yards, H, sp, cx0, cy0, repo_assets):
    """custom rows (asset, x, y, yaw, dz: map metres) with dz set so that each row standing in a yard (its origin within YARD
    of the footprint) has its base on the yard's level under CustomAssets' lowest-coarse-ground rule. A row's own dz (a keep
    on its motte) is kept on top. Returns (rows, how many changed)."""
    out, n = [], 0
    for asset, x, y, yaw, dz in custom:
        hit = None
        for fr, lv in yards.values():
            if float(rect_dist(np.array([x]), np.array([y]), fr)[0]) <= YARD:
                hit = lv
                break
        if hit is None:
            out.append((asset, x, y, yaw, dz))
            continue
        z = runtime_z(H, sp, cx0, cy0, x, y, yaw, asset_footprint(repo_assets, asset))
        nd = round(dz + hit - z, 2)
        n += abs(nd - dz) > 0.005
        out.append((asset, x, y, yaw, nd))
    return out, n


def write_census(M, scene, rows):
    with open(os.path.join(M, f'own_yards_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# id\tx\ty\tlevel\tfall\tfilled_to\traised\twhat\n')
        for r in rows:
            fh.write('\t'.join([r[0], f'{r[1]:.1f}', f'{r[2]:.1f}', f'{r[3]:.2f}', f'{r[4]:.2f}', f'{r[5]:.2f}', str(r[6]), r[7]]) + '\n')
