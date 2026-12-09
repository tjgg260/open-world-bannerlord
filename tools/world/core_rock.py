"""--core-rock DEG (D142, S5 2026-12-01; 0 = off): rock on the steep faces of the native settlements' own ground.

vc13 run 2's ring_town_V7_near: under town_V7's lower wall the native scene's own shore climbs 22.7 m in 10 m (66 deg) from its
harbour floor, painted with its grass, which the terrain's planar mapping stretched into streaks. Inside each settlement scene's
own ground (the conversion its window is cut from, native_ground._sw_scene), where the scene's ground is steeper than DEG, the grass
and soil the native paint has there go to rock: the roles' coverage to the 'rock' role, and on palette nodes (the global texture
ids) to the scene's own rock texture, the one its ground uses most; a scene with no rock texture of its own keeps its ids there
(the roles still turn). The move ramps in over RAMP degrees below DEG, so a face's edge blends. Roads, rock, settlement paving and
the flora masks are left as native has them."""
import numpy as np

RAMP = 10.0
GRASS_SOIL = ('base_soil', 'grass_flat', 'earth_steppe', 'sand', 'forest_floor', 'dry_grass', 'short_grass', 'meadow_grass')
CORE_ROCK = [0.0]       # --core-rock DEG (0 = off); the pool's workers get it through native_ground's _SW context
# --core-rock-fallback (S5 12-02, vc15 shot review: town_V7's shore stayed streaked grass -- vlandia_town_g, like town_V1 and V6, has
# no rock texture of its own, so on palette nodes its ids were kept): a scene with none takes the palette's flat 'rock' texture
FALLBACK = [0]


def slope_deg(h, spacing, SX, SY):
    """The scene ground's slope (deg) at scene points SX, SY: h [ny, nx] heights at `spacing` (h[y, x], as Settlement.scene_height)."""
    gy, gx = np.gradient(np.asarray(h, np.float32), spacing)
    s = np.degrees(np.arctan(np.hypot(gx, gy)))
    ny, nx = s.shape
    ix = np.clip(np.round(np.asarray(SX) / spacing).astype(int), 0, nx - 1)
    iy = np.clip(np.round(np.asarray(SY) / spacing).astype(int), 0, ny - 1)
    return s[iy, ix]


def weight(slope, deg, ramp=RAMP):
    """The share moved to rock: 0 under deg - ramp, 1 from deg, smooth between."""
    t = np.clip((np.asarray(slope, np.float32) - (deg - ramp)) / max(ramp, 1e-6), 0, 1)
    return t * t * (3 - 2 * t)


def roles(cov, role_names, w):
    """cov [R, ...] (uint8 0-255 or float) in place-safe copy: w of each grass / soil role's coverage moved to 'rock'. -> (cov, moved texels
    = where anything moved)."""
    names = list(role_names)
    if 'rock' not in names:
        return cov, np.zeros(np.shape(w), bool)
    rk = names.index('rock')
    gs = [names.index(r) for r in GRASS_SOIL if r in names]
    out = cov.astype(np.float32).copy()
    moved = np.zeros(out.shape[1:], np.float32)
    for k in gs:
        m = out[k] * w
        out[k] -= m
        moved += m
    out[rk] += moved
    if np.issubdtype(cov.dtype, np.integer):
        out = np.clip(np.round(out), 0, np.iinfo(cov.dtype).max).astype(cov.dtype)
    return out, moved > (0.5 if np.issubdtype(cov.dtype, np.integer) else 1e-3)


def ids(ids_, cov, info, w, fallback=None):
    """The palette nodes' texture ids (cov [K, ...] float summing to 1; info {id: dict(role=...)}): w of the grass / soil ids moved to
    the scene's own most-used rock id. -> (ids, cov, rock id or None when the scene has none). fallback (id, info dict): with no rock of
    the scene's own, that id joins the list (a zero row) and takes the move (--core-rock-fallback)."""
    if not len(ids_):
        return ids_, cov, None
    rock = [k for k, i in enumerate(ids_) if info.get(i, {}).get('role') == 'rock']
    if not rock and fallback is not None:
        fid, finfo = fallback
        ids_ = list(ids_) + [fid]
        info[fid] = finfo
        cov = np.concatenate([np.asarray(cov, np.float32), np.zeros((1,) + np.shape(cov)[1:], np.float32)])
        rock = [len(ids_) - 1]
    if not rock:
        return ids_, cov, None
    rk = max(rock, key=lambda k: float(cov[k].sum()))
    out = cov.astype(np.float32).copy()
    moved = np.zeros(out.shape[1:], np.float32)
    for k, i in enumerate(ids_):
        if info.get(i, {}).get('role') in GRASS_SOIL:
            m = out[k] * w
            out[k] -= m
            moved += m
    out[rk] += moved
    return ids_, out, ids_[rk]
