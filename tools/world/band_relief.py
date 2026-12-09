"""Mid-band relief from the named battle scenes into the coarse heights (S1_battle_relief_design.md, coordinator
2026-10-26: "I want our map to look like the battle maps, not like the campaign map").

Measured on build 47 round Sargot: the relief under 50 m is already native (tile_relief.py stamps the < 12.7 m residual;
13-50 m is at parity), but the 50-600 m band -- the knolls, terraces, dells and banks a battle map is made of -- is a
third to a fifth of native: p90 4.9 m (50-200 m) and 6.7 m (200-600 m) against 5.7-15.9 and 8.5-38.9 m in the six
battle scenes that tile Sargot's 3 km. The campaign heightmap, 20x upsampled, has no such band.

For each battle tile (battle_tiles_naval.tsv: world x, y, angle, scene, the scene's centre x, y, half; the tiles the
ground painter and tile_relief use), the scene's band lowpass(h, BAND_LO) - lowpass(h, BAND_HI) from its harvested
heights -- the 600 m low-pass removes the scene's own macro shape, so ours stays -- over its playable middle (the outer
sixth of each side tapered by a cosine: battle scenes end in backdrop slopes), turned and placed as tile_relief places
the residual, overlapping tiles blended by the same exp(-K d^2 / D^2) weights. It goes into the coarse heights right
after the base heights, before settlements, roads, rivers and the water fill, so all of those adapt as they do today.

Faded to nothing: at and below the sea (SEA_FADE m over it: no new islands or pits), on campaign rivers, lakes and sea
and WATER_FADE m round them, on cliffs (coarse slope over CLIFF_DEG), and -- for a pilot -- beyond a radius round a
centre (the last RADIUS_FADE m). Scaled by AMP, clamped to +-CLAMP m.
"""
import math
import os

import numpy as np

BAND_LO, BAND_HI = 50.0, 600.0   # m: the band kept (wavelengths between)
AMP = 0.7                        # share of the native band added
CLAMP = 20.0                     # m either way at most
TILE_K = 12.0                    # tile blend weight exp(-K d^2 / D^2), as tile_relief and the painter ...
W_POW = 3.0                      # ... raised to this power: a place's own tile rules its middle, seams blend over ~100 m (S5)
MARGIN = 1.0 / 6.0               # of each scene side tapered to 0 (backdrop slopes)
SEA_FADE = 6.0                   # m above the sea over which the band fades in
WATER_FADE = 60.0                # m round campaign water over which it fades in
CLIFF_DEG, CLIFF_RAMP = 30.0, 10.0
SKIP_FADE = 150.0                # m over which a skipped place's band fades back in (--band-relief-skip)
RADIUS_FADE = 500.0              # m: a pilot's edge

_BAND = {}


def scene_band(M, sid):
    """(band [ny, nx] float32, taper [ny, nx] float32, spacing) of a harvested battle scene, or None (not harvested)."""
    if sid in _BAND:
        return _BAND[sid]
    import ground_layers as gl
    import native_ground as ng
    try:
        h, sp = gl.harvest_heights(M, sid)
    except Exception:  # noqa: BLE001 -- not harvested: no band from this scene
        _BAND[sid] = None
        return None
    h = h.astype(np.float32)
    h[~np.isfinite(h)] = float(np.nanmedian(h)) if np.isfinite(h).any() else 0.0
    lo = ng.box_blur(h, max(1, int(round(BAND_LO / sp / 2))))
    hi = ng.box_blur(h, max(1, int(round(BAND_HI / sp / 2))))
    band = (lo - hi).astype(np.float32)
    ny, nx = h.shape

    def ramp(n):
        m = max(1, int(round(n * MARGIN)))
        t = np.ones(n, np.float32)
        e = 0.5 - 0.5 * np.cos(np.linspace(0.0, math.pi, m, dtype=np.float32))
        t[:m] = e
        t[n - m:] = e[::-1]
        return t
    taper = np.outer(ramp(ny), ramp(nx)).astype(np.float32)
    _BAND[sid] = (band, taper, float(sp))
    return _BAND[sid]


def _bilinear(a, fx, fy):
    ny, nx = a.shape
    fx = np.clip(fx, 0, nx - 1.001); fy = np.clip(fy, 0, ny - 1.001)
    x0 = fx.astype(int); y0 = fy.astype(int); tx = fx - x0; ty = fy - y0
    return (a[y0, x0] * (1 - tx) + a[y0, x0 + 1] * tx) * (1 - ty) + (a[y0 + 1, x0] * (1 - tx) + a[y0 + 1, x0 + 1] * tx) * ty


def _grow(mask, n):
    """Steps (0..n) from a boolean mask by 8-way dilation: 0 on it, n beyond n cells."""
    d = np.where(mask, 0, n).astype(np.int16)
    cur = mask.copy()
    for k in range(1, n):
        g = cur.copy()
        g[1:, :] |= cur[:-1, :]; g[:-1, :] |= cur[1:, :]; g[:, 1:] |= cur[:, :-1]; g[:, :-1] |= cur[:, 1:]
        g[1:, 1:] |= cur[:-1, :-1]; g[:-1, :-1] |= cur[1:, 1:]; g[1:, :-1] |= cur[:-1, 1:]; g[:-1, 1:] |= cur[1:, :-1]
        d[g & ~cur] = k
        cur = g
    return d


def band_field(M, H, sp, cx0, cy0, tiles, rows, cols, tile_spacing=600.0):
    """The blended native band over H[rows, cols] (world grid cx0 + j * sp, cy0 + i * sp), before fades and amplitude."""
    i0, i1 = rows.start, rows.stop
    j0, j1 = cols.start, cols.stop
    X, Y = np.meshgrid(cx0 + np.arange(j0, j1) * sp, cy0 + np.arange(i0, i1) * sp)
    num = np.zeros(X.shape, np.float32)
    den = np.zeros(X.shape, np.float32)
    cov = np.zeros(X.shape, np.float32)   # coverage by the plain weights (the sharpened ones vanish between tiles)
    D = tile_spacing
    xa, xb, ya, yb = float(X.min()), float(X.max()), float(Y.min()), float(Y.max())
    used = set()
    for tx, ty, ang, sid, scx, scy, half in tiles:
        if tx < xa - half * 1.5 or tx > xb + half * 1.5 or ty < ya - half * 1.5 or ty > yb + half * 1.5:
            continue
        sb = scene_band(M, sid)
        if sb is None:
            continue
        band, taper, ssp = sb
        a_ = max(0, int((ty - half * 1.5 - cy0) / sp) - i0); b_ = min(i1 - i0, int((ty + half * 1.5 - cy0) / sp) + 2 - i0)
        c_ = max(0, int((tx - half * 1.5 - cx0) / sp) - j0); d_ = min(j1 - j0, int((tx + half * 1.5 - cx0) / sp) + 2 - j0)
        if a_ >= b_ or c_ >= d_:
            continue
        Xs, Ys = X[a_:b_, c_:d_], Y[a_:b_, c_:d_]
        d2 = (Xs - tx) ** 2 + (Ys - ty) ** 2
        w0 = np.exp(-TILE_K * d2 / (D * D)).astype(np.float32)
        c, s = math.cos(-ang), math.sin(-ang)
        lx = scx + c * (Xs - tx) - s * (Ys - ty)
        ly = scy + s * (Xs - tx) + c * (Ys - ty)
        inside = (np.abs(lx - scx) <= half) & (np.abs(ly - scy) <= half)
        w0 *= inside * _bilinear(taper, lx / ssp, ly / ssp)
        if not w0.any():
            continue
        w = w0 ** W_POW
        num[a_:b_, c_:d_] += w * _bilinear(band, lx / ssp, ly / ssp).astype(np.float32)
        den[a_:b_, c_:d_] += w
        cov[a_:b_, c_:d_] += w0
        used.add(sid)
    field = np.where(den > 1e-6, num / np.maximum(den, 1e-6), 0.0).astype(np.float32)
    # Where only a sliver of a tile reaches (the map's edge, gaps), fade with the weight itself.
    field *= np.clip(cov / 0.25, 0.0, 1.0)
    return field, used


def stamp(M, H, sp, cx0, cy0, tiles, sea, water=None, centre=None, radius=None, amp=AMP, log=print, skip=None):
    """In place on the coarse heights H [rows = y, cols = x] (world cx0 + j * sp, cy0 + i * sp): the native mid band of
    the battle tiles, faded at the sea, campaign water (water: bool mask like H, or None) and cliffs, and outside a pilot
    (centre (x, y), radius m). skip: [(x, y, r)] places left as they are (no band within r m, back over SKIP_FADE m beyond:
    harbours, bridge approaches; --band-relief-skip). Returns {'cells', 'p90_added', 'max_added', 'scenes'} or None."""
    n0, n1 = H.shape
    if centre is not None and radius:
        r_ = radius + sp
        rows = slice(max(0, int((centre[1] - r_ - cy0) / sp)), min(n0, int((centre[1] + r_ - cy0) / sp) + 2))
        cols = slice(max(0, int((centre[0] - r_ - cx0) / sp)), min(n1, int((centre[0] + r_ - cx0) / sp) + 2))
    else:
        rows, cols = slice(0, n0), slice(0, n1)
    field, used = band_field(M, H, sp, cx0, cy0, tiles, rows, cols)
    if not used:
        log('band relief: no battle tiles in reach')
        return None
    win = H[rows, cols]
    fade = np.clip((win - (sea + 1.0)) / SEA_FADE, 0.0, 1.0).astype(np.float32)
    gy, gx = np.gradient(win.astype(np.float64), sp)
    slope = np.degrees(np.arctan(np.hypot(gx, gy)))
    fade *= np.clip((CLIFF_DEG + CLIFF_RAMP - slope) / CLIFF_RAMP, 0.0, 1.0).astype(np.float32)
    if water is not None:
        n = max(1, int(math.ceil(WATER_FADE / sp)))
        fade *= (_grow(water[rows, cols], n + 1).astype(np.float32) / (n + 1)).clip(0.0, 1.0)
    if centre is not None and radius:
        X, Y = np.meshgrid(cx0 + np.arange(cols.start, cols.stop) * sp, cy0 + np.arange(rows.start, rows.stop) * sp)
        fade *= np.clip((radius - np.hypot(X - centre[0], Y - centre[1])) / RADIUS_FADE, 0.0, 1.0).astype(np.float32)
    for (sx_, sy_, sr_) in (skip or ()):
        r_ = sr_ + SKIP_FADE
        i0, i1 = max(rows.start, int((sy_ - r_ - cy0) / sp)), min(rows.stop, int((sy_ + r_ - cy0) / sp) + 2)
        j0, j1 = max(cols.start, int((sx_ - r_ - cx0) / sp)), min(cols.stop, int((sx_ + r_ - cx0) / sp) + 2)
        if i0 >= i1 or j0 >= j1:
            continue
        Xs, Ys = np.meshgrid(cx0 + np.arange(j0, j1) * sp, cy0 + np.arange(i0, i1) * sp)
        sub = fade[i0 - rows.start:i1 - rows.start, j0 - cols.start:j1 - cols.start]
        np.minimum(sub, np.clip((np.hypot(Xs - sx_, Ys - sy_) - sr_) / SKIP_FADE, 0.0, 1.0).astype(np.float32), out=sub)
    add = np.clip(amp * field * fade, -CLAMP, CLAMP)
    # A dell never takes land under the sea + 1 m: the fade sees the height before the band, and on the first test
    # (Sargot's 3 km) 1,250 coastal vertices went under -- new sea ponds, the very pits fine_heights.lift_pits removes.
    add = np.maximum(add, np.where(win >= sea + 1.0, sea + 1.0 - win, 0.0)).astype(np.float32)
    win += add
    a = np.abs(add[fade > 0.5]) if (fade > 0.5).any() else np.zeros(1)
    st = dict(cells=int((np.abs(add) > 0.05).sum()), p90_added=float(np.percentile(a, 90)), max_added=float(np.abs(add).max()),
              scenes=len(used))
    log(f'band relief: {st["cells"]} vertices moved, |added| p90 {st["p90_added"]:.1f} m, max {st["max_added"]:.1f} m '
        f'(band {BAND_LO:.0f}-{BAND_HI:.0f} m of {st["scenes"]} battle scenes x {amp:g}, clamp +-{CLAMP:g} m)')
    return st
