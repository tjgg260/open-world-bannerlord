"""Relief from the native battle tiles into the fine heights (PLAN_LOOKS_FIDELITY_KCD2.md section 4 item 1; S1 handed the
stage to S5 on 2026-10-24): the campaign map's 20x heightmap is smooth, so the land between settlements is a golf course.
Each battle tile's 1 m heights are high-passed (the tile minus its own 12.7 m box average: what the coarse grid threw
away) and that residual is stamped into the fine data where the tile lies, blended between overlapping tiles as the
ground painter blends their weights (exp(-K d^2 / D^2)), scaled by the slope class of the coarse ground (flats keep
half, hillsides a third more: banks and hollows in valleys, outcrops on hills), and faded to nothing at settlements
(their own ground and blend ring are laid in by fine_heights.write), on roads (their corridors stay as the roads were
laid), under water and on the beach. Native relief, no noise.

Amplitude is clamped to +-AMP m: until the near navmesh is rebuilt from the fine grid (Phase 0, S1), agents stand on the
coarse ground, so the fine relief must stay within a step they can absorb. One build_cache stage per node, keyed by
the tiles in reach, the coarse block, the roads and settlements in reach.
"""
import math
import os

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
HP = 12.71875        # m: the coarse grid's spacing (3256 m / 256), the wavelength the high-pass removes -- the default;
                     # node_relief passes the world's own coarse spacing (9.54 m in the 1.5x cwe_naval_x15: 4884 m / 512)
AMP = 1.5            # m: relief clamp (see the module note)
TILE_K = 12.0        # tile blend, as ground_layers.tile_coverage
SLOPE_SCALE = ((3.0, 0.5), (10.0, 1.0), (22.0, 1.3), (90.0, 0.9))   # coarse slope deg upper bound -> residual factor
ROAD_HALF = {1: 11.5, 2: 10.0, 3: 5.5}                              # m: no relief within the roads' worked corridors (+ a ramp)
ROAD_RAMP = 8.0
SETTLEMENT_RAMP = 120.0
_RES = {}


def tile_residual(M, sid, hp=HP):
    """(residual heights [ny, nx] float32, spacing) of a harvested battle scene: its heights minus their box average over
    hp m (the coarse grid's spacing: what that grid cannot hold)."""
    key = (sid, round(hp, 4))
    if key in _RES:
        return _RES[key]
    import ground_layers as gl
    import native_ground as ng
    try:
        h, sp = gl.harvest_heights(M, sid)
    except Exception:  # noqa: BLE001 -- not harvested: no relief from this scene
        _RES[key] = None
        return None
    r = max(1, int(round(hp / sp / 2)))
    res = (h.astype(np.float32) - ng.box_blur(h.astype(np.float32), r)).astype(np.float32)
    res[~np.isfinite(res)] = 0.0
    _RES[key] = (res, float(sp))
    return _RES[key]


def _bilinear(a, fx, fy):
    ny, nx = a.shape
    fx = np.clip(fx, 0, nx - 1.001); fy = np.clip(fy, 0, ny - 1.001)
    j0 = fx.astype(np.int64); i0 = fy.astype(np.int64)
    tx = fx - j0; ty = fy - i0
    return (a[i0, j0] * (1 - tx) + a[i0, j0 + 1] * tx) * (1 - ty) + (a[i0 + 1, j0] * (1 - tx) + a[i0 + 1, j0 + 1] * tx) * ty


def node_relief(M, x0, y0, node_size, V, blk, sp_c, tiles, towns, road_lines, water=None, sea=-1e9, tile_spacing=600.0, amp=AMP):
    """The relief to add to one fine node ((V, V) float32 [y, x] from the node's south-west corner), or None.
    blk: the node's coarse block (verts x verts); tiles: [(x, y, angle, scene, centre_x, centre_y, half)] world m;
    towns: settlements (world, outer/radius, blend); road_lines: polylines (world m); water(x, y) -> level or nan."""
    D = tile_spacing
    near = [t for t in tiles if abs(t[0] - (x0 + node_size / 2)) < node_size / 2 + D and abs(t[1] - (y0 + node_size / 2)) < node_size / 2 + D]
    if not near:
        return None
    q = node_size / (V - 1)
    xs = x0 + np.arange(V) * q
    ys = y0 + np.arange(V) * q
    X, Y = np.meshgrid(xs, ys)
    num = np.zeros((V, V), np.float32)
    den = np.zeros((V, V), np.float32)
    for tx, ty, ang, sid, scx, scy, half in near:
        rs = tile_residual(M, sid, sp_c)
        if rs is None:
            continue
        res, sp = rs
        d2 = (X - tx) ** 2 + (Y - ty) ** 2
        w = np.exp(-TILE_K * d2 / (D * D)).astype(np.float32)
        w[d2 > (half * 1.05) ** 2] = 0.0
        if not w.any():
            continue
        c, s = math.cos(-ang), math.sin(-ang)
        lx = scx + c * (X - tx) - s * (Y - ty)
        ly = scy + s * (X - tx) + c * (Y - ty)
        inside = (np.abs(lx - scx) <= half) & (np.abs(ly - scy) <= half)
        w *= inside
        num += w * _bilinear(res, lx / sp, ly / sp).astype(np.float32)
        den += w
    rel = np.where(den > 1e-6, num / np.maximum(den, 1e-6), 0.0).astype(np.float32)
    if not rel.any():
        return None
    # Slope class of the coarse ground.
    gy, gx = np.gradient(blk.astype(np.float64), sp_c)
    sl = np.degrees(np.arctan(np.hypot(gx, gy)))
    f = (V - 1) // (blk.shape[0] - 1)
    ti = np.minimum((np.arange(V) / f).astype(int), blk.shape[0] - 2)
    slf = sl[np.ix_(ti, ti)]
    scale = np.full((V, V), SLOPE_SCALE[-1][1], np.float32)
    for lim, fac in reversed(SLOPE_SCALE):
        scale[slf < lim] = fac
    rel *= scale
    # Fades: settlements, roads, water, the beach.
    fade = np.ones((V, V), np.float32)
    for t in towns or []:
        r0 = float(getattr(t, 'outer', t.radius)) + float(getattr(t, 'blend', 60.0)) + 30.0
        if abs(t.world[0] - (x0 + node_size / 2)) > node_size / 2 + r0 + SETTLEMENT_RAMP or abs(t.world[1] - (y0 + node_size / 2)) > node_size / 2 + r0 + SETTLEMENT_RAMP:
            continue
        d = np.hypot(X - t.world[0], Y - t.world[1])
        fade *= np.clip((d - r0) / SETTLEMENT_RAMP, 0.0, 1.0)
    if road_lines:
        from PIL import Image, ImageDraw
        ss = 2
        n = V * ss
        k = (n - 1) / node_size
        im = Image.new('L', (n, n), 0)
        dr = ImageDraw.Draw(im)
        hit = False
        for ln in road_lines:
            p = np.asarray(ln['pts'] if isinstance(ln, dict) else ln, np.float64)
            if len(p) < 2 or p[:, 0].max() < x0 - 30 or p[:, 0].min() > x0 + node_size + 30 or p[:, 1].max() < y0 - 30 or p[:, 1].min() > y0 + node_size + 30:
                continue
            tier = ln.get('tier', 2) if isinstance(ln, dict) else 2
            half = ROAD_HALF.get(tier, 10.0) + ROAD_RAMP
            dr.line([((x - x0) * k, (y - y0) * k) for x, y in p], fill=255, width=max(1, int(round(2 * half * k))), joint='curve')
            hit = True
        if hit:
            a = np.array(im.resize((V, V), Image.BOX), np.float32) / 255.0
            # Inside the corridor 0, over the ramp up to 1 (the box resize blurs the edge over about a ramp's width).
            fade *= np.clip(1.0 - a * 1.6, 0.0, 1.0)
    up = np.repeat(np.repeat(blk.astype(np.float32), f, 0), f, 1)[:V, :V]
    fade[up < sea + 1.5] = 0.0
    if water is not None:
        wl = np.array([[water(float(x), float(y)) for x in xs[::8]] for y in ys[::8]], np.float32)
        wl = np.repeat(np.repeat(wl, 8, 0), 8, 1)[:V, :V]
        fade[np.isfinite(wl) & (up < wl + 1.0)] = 0.0
    rel = np.clip(rel * fade, -amp, amp)
    return rel.astype(np.float32)


def stage(M, scene, tiles, towns, road_lines, water, sea, sp_c, log=print, water_grids=None):
    """A relief(x, y, x0, y0, node_size, V, blk) callable for fine_heights.write, caching each node in the build cache.
    water_grids: the grids water reads (build_native_scene.river_water_grids, at spacing sp_c): a node's product is checked
    on a hit against the water windows it read (the relief fades under water; the key held no water, so a water-only change
    kept a stale relief). None with a water sampler: the product is not kept (rebuilt every time)."""
    import bake_entities as be
    import build_cache
    st = build_cache.Stage('tile_relief', build_cache.digest(build_cache.code_of('tile_relief.py'), AMP, SLOPE_SCALE, TILE_K, 'water windows'),
                           compress=True)
    stats = dict(nodes=0, stamped=0)
    keepable = water is None or water_grids is not None
    wgs = list(water_grids or [])

    def wdig(box):
        return be._window_digest(box, wgs, sp_c)[1]

    def relief(x, y, x0, y0, node_size, V, blk):
        D = 600.0
        near = sorted((t[3], round(t[0], 1), round(t[1], 1), round(t[2], 4)) for t in tiles
                      if abs(t[0] - (x0 + node_size / 2)) < node_size / 2 + D and abs(t[1] - (y0 + node_size / 2)) < node_size / 2 + D)
        if not near:
            return None
        tn = sorted((t.id, round(float(t.world[0]), 1), round(float(t.world[1]), 1), round(float(getattr(t, 'outer', t.radius)), 1)) for t in towns or []
                    if abs(t.world[0] - (x0 + node_size / 2)) < node_size and abs(t.world[1] - (y0 + node_size / 2)) < node_size)
        rl = [np.asarray(ln['pts'] if isinstance(ln, dict) else ln, np.float64) for ln in (road_lines or [])]
        rl = [p for p in rl if len(p) > 1 and p[:, 0].max() > x0 - 30 and p[:, 0].min() < x0 + node_size + 30 and p[:, 1].max() > y0 - 30 and p[:, 1].min() < y0 + node_size + 30]
        key = st.key(x, y, round(x0, 2), round(y0, 2), node_size, V, np.ascontiguousarray(blk, np.float32).tobytes(), near, tn,
                     [np.round(p, 1).tobytes() for p in rl], round(sea, 2))
        got = st.get(key) if keepable else None
        if got is not None and water is not None and got.get('wdig') != wdig(got.get('wbox')):
            st.hits -= 1
            st.misses += 1
            got = None
        if got is None:
            wp = be._Probe(water) if water is not None else None
            got = dict(rel=node_relief(M, x0, y0, node_size, V, blk, sp_c, tiles, towns, road_lines, water=wp, sea=sea))
            if wp is not None:
                got.update(wbox=wp.box, wdig=wdig(wp.box))
            if keepable:
                st.put(key, got, label=f'{x}_{y}')
            else:
                st.misses += 1      # (not looked up: counted as built)
        stats['nodes'] += 1
        stats['stamped'] += got['rel'] is not None
        return got['rel']

    def report():
        st.report()
        log(f'tile relief: {stats["stamped"]} of {stats["nodes"]} land nodes stamped with native tile relief (clamp +-{AMP} m)')
    relief.report = report
    return relief
