"""Native-texture ground plates for the battle tiles of the battle-stamp pilots (BATTLE_STAMP_PILOT.md 1c, section 5).

The world's 16 terrain layers cannot carry the battle scenes' own textures (34 in Sargot's 11 scenes, 7 in our palette),
so near the player the scenes' own ground rides on top as deferred decals (S2's GroundPlates runtime, the "masked" rows):
- one COMPOSITE per battle scene: its summer layers composited by its own weights (ground_plates.Ground.render) over
  its playable square, at PX texels a metre, shared by every placement of the scene;
- one MASK per placement (each tile of battle_tiles_naval.tsv inside a pilot): where this placement is the ground --
  the painter's own tile assignment (the region key, the Gaussian weight x the per-tile noise, one tile per texel, so
  the plates meet on the terrain's own seams), eased over a texel; times the pilot's edge fade, the settlements' own
  ground and blend ring (their plates take over), roads, the sea and inland water, and the village grass rule (where
  native grass covers its soil the terrain's grass roles show: ground_plates.GRASS_CUT);
- the rows: the placement's square in 64 m-ish plates on the scene's own grid, each row the plate's box in the world
  (turned by the tile's angle) with its sub-rectangle of the composite and the mask.
A composite may be split into GxG sub-composites (a texture size cap); the masks are then split the same way, so every
row's one sub-rectangle applies to both its textures.
"""
import math
import os

import numpy as np
from PIL import Image

PX = 8               # composite texels a metre
MASK_PX = 256        # mask texels a side (per sub-box)
PLATE = 64.0         # m: the plates' nominal size (the square is cut into equal plates of about this)
EDGE_FADE = 100.0    # m: the pilot's plates fade out over this inside its radius
ROAD_HALF = {1: 11.5, 2: 10.0, 3: 5.5}   # m: road corridors kept clear (the terrain's road roles show), + ROAD_RAMP
ROAD_RAMP = 4.0
Z_MARGIN = 3.0
# The plates' most alpha (S1's finding, 2026-10-26: a composite at 8-16 px/m samples native textures made for ~680
# texels a metre at mip 4-5 -- a flat average, sharp only as a colour; over the terrain's full-resolution role textures
# an opaque plate would smear them). At ALPHA the plate tints: native's colour pattern and patch layout over our own
# texture detail. 1.0 = opaque (the native composite alone).
ALPHA = 0.4


def _smooth(t):
    t = np.clip(t, 0.0, 1.0)
    return t * t * (3 - 2 * t)


def _road_clear(WX, WY, segments):
    """0 on the roads' corridors, 1 off them (ramp ROAD_RAMP m)."""
    out = np.ones(WX.shape, np.float32)
    x0, x1, y0, y1 = float(WX.min()), float(WX.max()), float(WY.min()), float(WY.max())
    for r in segments:
        pts = np.asarray(r['pts'], np.float64)
        if len(pts) < 2:
            continue
        half = ROAD_HALF.get(int(r.get('tier', 2)), 8.0)
        reach = half + ROAD_RAMP
        if pts[:, 0].max() < x0 - reach or pts[:, 0].min() > x1 + reach or pts[:, 1].max() < y0 - reach or pts[:, 1].min() > y1 + reach:
            continue
        for a, b in zip(pts[:-1], pts[1:]):
            if max(a[0], b[0]) < x0 - reach or min(a[0], b[0]) > x1 + reach or max(a[1], b[1]) < y0 - reach or min(a[1], b[1]) > y1 + reach:
                continue
            d = b - a
            L2 = float(d @ d) or 1e-9
            t = np.clip(((WX - a[0]) * d[0] + (WY - a[1]) * d[1]) / L2, 0, 1)
            dist = np.hypot(WX - a[0] - t * d[0], WY - a[1] - t * d[1])
            out = np.minimum(out, _smooth((dist - half) / ROAD_RAMP).astype(np.float32))
    return out


def assign(WX, WY, tiles, rm, near):
    """The painter's tile assignment at world points (native_ground.Painter.paint 1-2, ground_layers.tile_coverage): the
    jittered region key, then of the tiles (indices `near` into `tiles`) of that region the one with the largest Gaussian
    weight x (1 + 0.6 x its 25 m noise). Returns the winning tile index per point (-1: none)."""
    import native_ground as ng
    import ground_layers as gl
    jx = (ng.fbm(WX, WY, 200.0, 11) - 0.5) * 180.0
    jy = (ng.fbm(WX, WY, 200.0, 12) - 0.5) * 180.0
    key = rm.filled_code(WX + jx, WY + jy).astype(np.int32)
    del jx, jy
    D = 600.0
    best = np.full(WX.shape, -1.0, np.float32)
    win = np.full(WX.shape, -1, np.int64)
    code = {s: i + 1 for i, s in enumerate(rm.scenes)}
    for j in near:
        t = tiles[j]
        cj = code.get(t[3], -1)
        s = np.exp(-gl.TILE_K * ((WX - t[0]) ** 2 + (WY - t[1]) ** 2) / (D * D)).astype(np.float32)
        s *= 1.0 + 0.6 * (ng.vnoise(WX, WY, 25.0, 1000 + int(j)) * 2 - 1)
        s = np.where((key == cj) & (s > 1e-4), s, -1.0)
        upd = s > best
        best[upd] = s[upd]
        win[upd] = j
    return win


def placement_mask(k, tiles, rm, pilots, towns, segments, ground, sea, water_at=None, grass=None, n=MASK_PX * 4):
    """[n, n] float32 alpha over placement k's playable square (row 0 = the square's +y edge in the scene frame, column 0
    its -x edge), and the world coordinates of its texels."""
    import native_ground as ng
    import ground_layers as gl
    tx, ty, ang, sid, scx, scy, half = tiles[k]
    cell = 2 * half / n
    u = (np.arange(n) + 0.5) * cell
    SX, SY = np.meshgrid(scx - half + u, scy + half - u)
    c_, s_ = math.cos(ang), math.sin(ang)
    WX = tx + c_ * (SX - scx) - s_ * (SY - scy)
    WY = ty + s_ * (SX - scx) + c_ * (SY - scy)
    near = [j for j, t in enumerate(tiles) if abs(t[0] - tx) <= 2 * half + 1.3 * 600.0 and abs(t[1] - ty) <= 2 * half + 1.3 * 600.0]
    win = assign(WX, WY, tiles, rm, near)
    m = (win == k).astype(np.float32)
    m = ng.box_blur(m[None], 1)[0]                       # the seam eased over a texel
    # The pilot's edge.
    d = np.min([np.hypot(WX - px, WY - py) - r for px, py, r in pilots], axis=0)
    m *= _smooth(-d / EDGE_FADE)
    # Settlements: their own ground and blend ring are theirs (their plates and the painter's blend).
    for t in towns:
        if abs(t.world[0] - tx) > 2 * half + 1500 or abs(t.world[1] - ty) > 2 * half + 1500:
            continue
        outer, blend = float(getattr(t, 'outer', getattr(t, 'radius', 0.0))), float(getattr(t, 'blend', 60.0))
        m *= _smooth((np.hypot(WX - t.world[0], WY - t.world[1]) - outer) / max(blend, 1.0)).astype(np.float32)
    m *= _road_clear(WX, WY, segments)
    G = np.vectorize(ground, otypes=[np.float64])(WX[::8, ::8], WY[::8, ::8])
    G = np.array(Image.fromarray(G.astype(np.float32)).resize((n, n), Image.BILINEAR))
    m *= _smooth((G - sea - 0.3) / 0.7)                     # no plate on the sea floor or the beach's wet edge
    if water_at is not None:
        Wl = np.vectorize(water_at, otypes=[np.float64])(WX[::8, ::8], WY[::8, ::8])
        Wl = np.array(Image.fromarray(np.nan_to_num(Wl, nan=-1e9).astype(np.float32)).resize((n, n), Image.NEAREST))
        m *= (G >= Wl).astype(np.float32)
    if grass is not None:
        import ground_plates as gp
        m *= 1.0 - gp.GRASS_CUT * grass(SX, SY)
    return np.clip(m, 0, 1), WX, WY


def scene_composite(sid, M, scene_obj_dirs, tex_roots, square, px=PX, log=print):
    """(RGB uint8 [n, n, 3], the ground_plates.Ground) of a battle scene's playable square (scx, scy, half): row 0 the
    square's +y edge. Rendered in 64 m chunks."""
    import ground_layers as gl
    import ground_plates as gp
    scx, scy, half = square
    h, hsp = gl.harvest_heights(M, sid)
    t = type('T', (), dict(scene=sid, h=h, spacing=hsp))()
    gd = gp.Ground(t, scene_obj_dirs, tex_roots)
    if gd.g is None:
        return None, None
    n = int(round(2 * half * px))
    img = np.zeros((n, n, 3), np.uint8)
    ch = int(64 * px)
    for i0 in range(0, n, ch):
        for j0 in range(0, n, ch):
            hi, wj = min(ch, n - i0), min(ch, n - j0)
            ox = scx - half + j0 / px
            oy = scy + half - (i0 + hi) / px
            col, _, _ = gd.render(ox, oy, wj / px, hi / px, px)    # rows y up from oy
            img[i0:i0 + hi, j0:j0 + wj] = (np.clip(col[::-1], 0, 1) * 255 + 0.5).astype(np.uint8)
    if gd.missing:
        log(f'tile plates: {sid}: textures not found: {", ".join(gd.missing)}')
    return img, gd


def bake(M, scene, tiles, pilots, towns, segments, ground, sea, rm, scene_obj_dirs, tex_roots, water_at=None, px=PX, split=1,
         log=print, alpha=ALPHA):
    """The pilots' tile plates: composites, masks and manifest rows (returned; ground_plates_<scene>.tsv is the caller's)."""
    import ground_plates as gp
    root = os.path.join(M, f'ground_plates_{scene}')
    os.makedirs(os.path.join(root, 'tile_scenes'), exist_ok=True)
    os.makedirs(os.path.join(root, 'tile_masks'), exist_ok=True)
    mine = [k for k, t in enumerate(tiles)
            if min(math.hypot(t[0] - px_, t[1] - py_) - r for px_, py_, r in pilots) < 1.5 * t[6]]
    rows, comp, size = [], {}, 0
    for k in mine:
        tx, ty, ang, sid, scx, scy, half = tiles[k]
        sq = (scx, scy, half)
        if (sid, sq) not in comp:
            img, gd = scene_composite(sid, M, scene_obj_dirs, tex_roots, sq, px, log)
            if img is None:
                comp[(sid, sq)] = None
                continue
            n = img.shape[0]
            names = {}
            for gi in range(split):
                for gj in range(split):
                    sub = img[gi * n // split:(gi + 1) * n // split, gj * n // split:(gj + 1) * n // split]
                    fn = f'tile_scenes/{sid}_{gi}_{gj}.png'
                    rgba = np.concatenate([sub, np.full(sub.shape[:2] + (1,), 255, np.uint8)], -1)
                    gp._dds(rgba, os.path.join(root, fn[:-4] + '.dds'))
                    size += os.path.getsize(os.path.join(root, fn[:-4] + '.dds'))
                    names[(gi, gj)] = fn
            comp[(sid, sq)] = (names, gd)
        if comp[(sid, sq)] is None:
            continue
        names, gd = comp[(sid, sq)]
        mask, _, _ = placement_mask(k, tiles, rm, pilots, towns, segments, ground, sea, water_at, gd.grass, n=MASK_PX * split)
        mask = mask * alpha
        if mask.max() < 0.01:
            continue
        deg = math.degrees(ang)
        c_, s_ = math.cos(ang), math.sin(ang)
        sub_m = 2 * half / split                                  # a sub-box's side, m
        npl = max(1, int(round(sub_m / PLATE)))
        pl = sub_m / npl
        for gi in range(split):
            for gj in range(split):
                mk = mask[gi * MASK_PX:(gi + 1) * MASK_PX, gj * MASK_PX:(gj + 1) * MASK_PX]
                if mk.max() < 0.01:
                    continue
                mfn = f'tile_masks/t{k}_{gi}_{gj}.png'
                a8 = (mk * 255 + 0.5).astype(np.uint8)
                Image.fromarray(np.dstack([np.full_like(a8, 255)] * 3 + [a8]), 'RGBA').save(os.path.join(root, mfn))
                size += os.path.getsize(os.path.join(root, mfn))
                for pi in range(npl):           # rows from the sub-box's +y edge
                    for pj in range(npl):
                        r0, r1 = int(pi * MASK_PX / npl), int((pi + 1) * MASK_PX / npl)
                        c0, c1 = int(pj * MASK_PX / npl), int((pj + 1) * MASK_PX / npl)
                        if mk[r0:r1, c0:c1].max() < 0.01:
                            continue
                        # the plate's centre in the scene frame, then the world
                        sx = scx - half + gj * sub_m + (pj + 0.5) * pl
                        sy = scy + half - gi * sub_m - (pi + 0.5) * pl
                        wx = tx + c_ * (sx - scx) - s_ * (sy - scy)
                        wy = ty + s_ * (sx - scx) + c_ * (sy - scy)
                        zs = [ground(wx + c_ * dx - s_ * dy, wy + s_ * dx + c_ * dy) for dx in (-pl / 2, 0, pl / 2) for dy in (-pl / 2, 0, pl / 2)]
                        rows.append('\t'.join([f'tile:{k}', 'masked', names[(gi, gj)], f'{wx:.2f}', f'{wy:.2f}',
                                               f'{min(zs) - Z_MARGIN:.2f}', f'{max(zs) + Z_MARGIN:.2f}', f'{deg:.3f}',
                                               f'{pl:.2f}', f'{pl:.2f}', mfn,
                                               f'{1 / npl:.6f},{1 / npl:.6f},{pj / npl:.6f},{pi / npl:.6f}']))
    log(f'tile plates: {len(rows)} plates over {len(mine)} placements of {len({s for s, _ in comp})} scenes in the pilots '
        f'({px} px/m composites, split {split}, alpha at most {alpha:g}); {size / 1e6:.0f} MB')
    return rows
