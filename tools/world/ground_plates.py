"""Settlement ground plates (PLAN_LOOKS_FIDELITY_KCD2 Phase 2, builder side; spike on Epicrotea): a settlement's own
ground -- its native layer textures blended by its own weights -- baked into images the runtime lays over the fine
terrain as decals (S2: decal entities with runtime materials, streamed with the settlement's pack).

The world terrain has one 16-slot palette and a weight array capped by D3D11, so it cannot carry every scene's own
layers; a decal projects onto whatever ground is under it (no z-fight, lit and shadowed as terrain), so the scene's
ground can ride on top of the world's. Two variants, both written so the runtime spike can try each:

  composite  one RGBA image per PLATE x PLATE m tile of the settlement's ground: the summer layers (flora masks left
             out) composited bottom to top by their weights, each layer's diffuse tiled at its own scale, a straw-like
             layer's diffuse alpha thinning it (use_transparency_of_diffuse_alpha), the alpha = the blend ring (1 on
             the own ground, easing to 0 over EDGE m beyond it, as the fine heights do). Softer than native up close:
             a plate holds PX_PER_M texels a metre, native tiles ~200.
  masks      per textured layer one 8-bit mask over the whole settlement at the scene's own weight spacing, plus the
             layer's texture names and tiling, for "masked layer plates": one decal per layer with the native texture
             at native tiling and the mask as its alpha -- native sharpness, if the decal material can take a mask with
             a separate tiling (S2's question). The masks are draw-order alphas (over_alphas): decals drawn in the
             manifest's order with plain alpha blending give exactly the scene's blend, faded into the world's ground
             over the ring.

Shipped form (S2's projection runtime, GroundPlates.cs, 2026-10-24): composites only (its decal shader samples a mask at
the diffuse's coordinate, so masked layers cannot be drawn; masks=True still writes them), as DDS BC3 with a full mip
chain beside the manifest's .png name (the runtime loads the .dds when there is one; no PNG is written), over each
settlement's inner ground only, fading out over FADE m beyond its radius (a low-resolution ring plate would draw blurrier
than the native terrain under it), at KIND_PX texels a metre: towns, ports and castles 16 (1024 px plates), villages 8
(512 px); hideouts none. Every settlement: about 13,300 plates and 10.5 GB on build 42's world.

Plates are laid out in the scene's own frame (axis-aligned there) and rotated into the world by the settlement's
theta. Outputs, in the module folder: ground_plates_<scene>/<settlement>/{composite_<i>_<j>.png, mask_<layer>.png}
and ground_plates_<scene>.tsv, one row per image:
  settlement kind file centre_x centre_y z_min z_max yaw_deg size_x size_y textures(diffuse,normal,specular) tile_m
(centre in world metres; z_min/z_max the ground under the plate, from the fine heights, so a decal box encloses it;
image row 0 is the plate's +y edge in the scene frame, column 0 its -x edge; texture u runs along the scene's x).

Not modelled yet (the pair decides if they matter): the bigdetailmap (an area map multiplied in at another tiling),
height-based layer blending (the _h maps), ground-slope transparency, normal plates.
"""
import math
import os
import re
import shutil

import numpy as np
from PIL import Image

import ground_layers as gl
import tpac

PLATE = 64.0      # m a side
PX_PER_M = 16     # composite texels a metre (6.25 cm)
EDGE = 12.7       # m of blend ring beyond the own ground (fine_heights.EDGE)
Z_MARGIN = 3.0    # m above and below the ground the decal box reaches
FADE = 24.0       # m beyond the settlement's radius over which its plates fade into the world's ground
KIND_PX = {'town': 16, 'port': 16, 'castle': 16, 'village': 8}   # texels a metre by kind (S2: 1024 px / 512 px plates)
MIN_FREE_GB = 8.0  # the stage stops baking below this much free disk (the rest of the build needs its room)
# Grass ground (Sargot polish, 2026-10-26, Stathymos): native paints the soil UNDER its grass -- empire_village_k's meadow
# is ground_forest_b_d (beige) under flora_grass_a/b and grass_terrain at 154 a unit -- and the grass hides it. A plate
# draws that soil and no grass, and past the streamed grass's reach a village read as a flat beige disc in green
# country. Where the scene's ground is grass (a layer whose own small flora, crops left out, is GRASS_MIN a unit or more;
# a grass flora layer by its raw weight) the plate eases out by GRASS_CUT, so the terrain's flora roles -- the same
# ground converted, green textures and their grass -- show there; soil, paths, yards and fields keep the plate.
GRASS_MIN = 30.0
GRASS_CUT = 0.85
CROPS = re.compile(r'wheat|crop|barley|cabbage|vineyard|grape', re.I)
# Base ground (Sargot town pairs, 2026-10-26): vlandia_town_e is 97 % one layer, ground_grass_a_d -- 4,096 px over a
# 6 m tile, ~680 texels a metre: its pebbles, dirt and grass tufts live INSIDE that texture. A plate at 16 px/m samples
# it at mip 5 (21 texels a metre) and draws a flat olive average over the terrain's own role texture, which the engine
# shows at full resolution with its normal map and close in tone (the town's ground converted to the palette). Where one
# layer covers BASE_MIN of the own ground or more, the plate eases out by BASE_CUT over that layer, so the terrain shows
# there; paths, earth, yards and every other layer keep the plate.
BASE_MIN = 0.6
BASE_CUT = 0.85


def layer_info(L):
    """Summer parameters of a scene <layer>: textures, tiling (m per repeat), flags."""
    s = re.search(r'<summer\b.*?</summer>', L['xml'], re.S)
    s = s.group(0) if s else L['xml']
    head = re.search(r'<summer [^>]*>', s)
    head = head.group(0) if head else ''

    def attr(k, d=None):
        m = re.search(k + r'="([^"]*)"', head)
        return m.group(1) if m else d
    tex = dict(re.findall(r'<texture type="(\w+)" name="([^"]*)"', s))
    flags = dict(re.findall(r'<flag name="(\w+)" value="(\w+)"', s))
    sc = [float(v) for v in (attr('scale', '10, 10')).split(',')]
    off = [float(v) for v in (attr('position_offset', '0, 0')).split(',')]
    yaw = float((attr('pitch_roll_yaw', '0, 0, 0')).split(',')[2])
    return dict(name=L['name'], diffuse=tex.get('diffusemap', ''), normal=tex.get('normalmap', ''),
                specular=tex.get('specularmap', ''), area=tex.get('areamap', ''), scale=(sc[0], sc[1]), offset=off, yaw=yaw,
                alpha=flags.get('use_transparency_of_diffuse_alpha') == 'true', flora=L['flora'])


class Tex:
    """A layer's diffuse at the mip that matches the plate's texel size, tiled over the scene."""

    def __init__(self, entry, tile_m, px_per_m):
        ratio = entry['w'] / tile_m / px_per_m              # texture texels a metre / plate texels a metre
        level = int(min(max(round(math.log2(max(ratio, 1.0))), 0), entry['mips'] - 1))
        a = tpac.read(entry, level)
        if a.ndim == 2:
            a = np.repeat(a[..., None], 4, -1)
        if a.shape[-1] == 3:
            a = np.concatenate([a, np.full(a.shape[:2] + (1,), 255, np.uint8)], -1)
        self.img = a.astype(np.float32) / 255.0
        self.h, self.w = a.shape[:2]
        self.tile = tile_m

    def sample(self, sx, sy, info):
        """RGBA at scene points: u along x, v along y, wrapping (bilinear)."""
        c, s = math.cos(math.radians(info['yaw'])), math.sin(math.radians(info['yaw']))
        x, y = sx + info['offset'][0], sy + info['offset'][1]
        u, v = (c * x + s * y) / info['scale'][0], (-s * x + c * y) / info['scale'][1]
        fx, fy = np.mod(u, 1.0) * self.w - 0.5, np.mod(v, 1.0) * self.h - 0.5
        x0, y0 = np.floor(fx).astype(np.int64), np.floor(fy).astype(np.int64)
        tx, ty = (fx - x0)[..., None], (fy - y0)[..., None]
        x0, y0 = x0 % self.w, y0 % self.h
        x1, y1 = (x0 + 1) % self.w, (y0 + 1) % self.h
        I = self.img
        return (I[y0, x0] * (1 - tx) + I[y0, x1] * tx) * (1 - ty) + (I[y1, x0] * (1 - tx) + I[y1, x1] * tx) * ty


def ring(t, sx, sy):
    """Plate alpha at scene points: 1 on the settlement's own ground, easing to 0 over EDGE m beyond it."""
    d = np.hypot(sx - t.center[0], sy - t.center[1])
    tt = np.clip((d - t.outer_at_scene(sx, sy)) / EDGE, 0.0, 1.0)
    return 1.0 - tt * tt * (3 - 2 * tt)


def inner(t, sx, sy):
    """Plate alpha factor: 1 within the settlement's radius, easing to 0 over FADE m beyond it."""
    d = np.hypot(sx - t.center[0], sy - t.center[1])
    tt = np.clip((d - t.radius) / FADE, 0.0, 1.0)
    return 1.0 - tt * tt * (3 - 2 * tt)


_map_bake = None
DDS_THREADS = 6   # BC3 encoding (~1 s a 1024 px plate in Pillow) releases the GIL: plates encode side by side


def _dds(rgba, path):
    """RGBA uint8 image (rows y down, as written) -> BC3 DDS with a full mip chain: map_prototype/bake.py's level encoder
    and header, the mips by halving (box) -- the Lanczos chain cost as much as the encoding."""
    import struct
    global _map_bake
    if _map_bake is None:
        import importlib.util
        spec = importlib.util.spec_from_file_location(
            'cwe_map_bake', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'map_prototype', 'bake.py'))
        _map_bake = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(_map_bake)
    mb = _map_bake
    img = Image.fromarray(rgba, 'RGBA')
    levels = [img]
    while levels[-1].size[0] > 1:
        levels.append(levels[-1].reduce(2))
    data = [mb._level_bytes(lv, 'DXT5') for lv in levels]
    w, h = img.size
    flags = mb.DDSD_CAPS | mb.DDSD_HEIGHT | mb.DDSD_WIDTH | mb.DDSD_PIXELFORMAT | mb.DDSD_MIPMAPCOUNT | mb.DDSD_LINEARSIZE
    head = (struct.pack('<4s7I44x', b'DDS ', 124, flags, h, w, max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * 16, 0, len(data)) +
            struct.pack('<2I4s5I', 32, mb.DDPF_FOURCC, b'DXT5', 0, 0, 0, 0, 0) +
            struct.pack('<4I4x', mb.DDSCAPS_COMPLEX | mb.DDSCAPS_TEXTURE | mb.DDSCAPS_MIPMAP, 0, 0, 0))
    with open(path, 'wb') as fh:
        fh.write(head)
        for d in data:
            fh.write(d)


def _bilinear(grid, fx, fy):
    fx = np.clip(fx, 0, grid.shape[1] - 1.001); fy = np.clip(fy, 0, grid.shape[0] - 1.001)
    x0, y0 = fx.astype(int), fy.astype(int)
    tx, ty = fx - x0, fy - y0
    return (grid[y0, x0] * (1 - tx) + grid[y0, x0 + 1] * tx) * (1 - ty) + (grid[y0 + 1, x0] * (1 - tx) + grid[y0 + 1, x0 + 1] * tx) * ty


def over_alphas(cov, rg, order):
    """{layer: alpha} for decals drawn in `order` (bottom to top) with plain alpha blending, so that the result is
    (1 - rg) x what lies below + rg x sum(cov_k x layer_k): from the top down, a_k = rg c_k / (1 - rg c_above)."""
    over, above = {}, np.zeros_like(rg)
    for k in reversed(order):
        over[k] = np.where(rg * cov[k] > 0, rg * cov[k] / np.maximum(1 - rg * above, 1e-6), 0.0)
        above = above + cov[k]
    return over


class Ground:
    """A placed settlement's own ground, renderable at any texel size: its summer layers (flora masks and the editor
    grid left out), their weights and their diffuse textures out of the packages."""

    def __init__(self, t, scene_obj_dirs, tex_roots):
        self.t = t
        self.g = gl.scene_ground(t.scene, scene_obj_dirs, t.h, t.spacing, keep_flora=True)   # (grass flora layers: grass())
        if self.g is None:
            return
        self.index = tpac.index(tex_roots)
        self.infos = [layer_info(L) for L in self.g['layers']]
        self.W = self.g['weights'].astype(np.float32)        # [L, rows y, cols x], slot order, each over the ones below
        self.sp = self.g['spacing']
        used = [k for k, i in enumerate(self.infos) if not i['flora'] and self.W[k].max() > 0.004 and
                i['diffuse'] not in ('', 'none', 'editor_grid_8')]
        self.missing = sorted({self.infos[k]['diffuse'] for k in used if self.infos[k]['diffuse'] not in self.index})
        self.used = [k for k in used if self.infos[k]['diffuse'] in self.index]
        self._tex = {}
        import ground_stats as gs
        fk = gs.flora_kinds(os.path.dirname(os.path.dirname(os.path.abspath(scene_obj_dirs[0]))))
        self.grassy = [gs.mesh_vector([m for m in gs.layer_meshes(L['xml']) if not CROPS.search(m['name'])], fk)['small'] >= GRASS_MIN
                       for L in self.g['layers']]
        # The dominant base layer (BASE_MIN of the own ground by composited share, sampled every 4 m within the radius).
        self.base, self.base_cover = None, 0.0
        cx, cy, r = (float(t.center[0]), float(t.center[1]), float(t.radius)) if hasattr(t, 'center') else (None, None, None)
        if self.used:
            ny, nx = self.W.shape[1:]
            if cx is None:
                cx, cy, r = nx * self.sp / 2, ny * self.sp / 2, min(nx, ny) * self.sp / 2
            g_ = np.arange(-r, r + 0.1, 4.0)
            SX, SY = np.meshgrid(cx + g_, cy + g_)
            keep = np.hypot(SX - cx, SY - cy) <= r
            SX, SY = SX[keep], SY[keep]
            shares = {k: self.share(k, SX, SY).mean() for k in self.used}
            k_ = max(shares, key=shares.get)
            if shares[k_] >= BASE_MIN:
                self.base, self.base_cover = k_, float(shares[k_])

    def share(self, layer, SX, SY):
        """0..1 at scene points: how much of the drawn ground is this layer (composited in slot order as render() does)."""
        fx, fy = SX / self.sp, SY / self.sp
        g = np.zeros(np.shape(SX), np.float32)
        acc = np.zeros(np.shape(SX), np.float32)
        for k in self.used:
            w = _bilinear(self.W[k], fx, fy)
            g = g * (1 - w) + w * float(k == layer)
            acc = acc * (1 - w) + w
        return g / np.maximum(acc, 1e-3)

    def grass(self, SX, SY):
        """0..1 at scene points: how much of the ground is grass-covered natively (the textured layers composited in
        slot order as render() does, a grass flora layer by its raw weight)."""
        fx, fy = SX / self.sp, SY / self.sp
        g = np.zeros(SX.shape, np.float32)
        for k in self.used:
            w = _bilinear(self.W[k], fx, fy)
            g = g * (1 - w) + w * float(self.grassy[k])
        for k, i in enumerate(self.infos):
            if i['flora'] and self.grassy[k]:
                g = np.maximum(g, np.clip(_bilinear(self.W[k], fx, fy), 0, 1))
        return g

    def tex(self, k, px_per_m):
        if (k, px_per_m) not in self._tex:
            self._tex[k, px_per_m] = Tex(self.index[self.infos[k]['diffuse']], self.infos[k]['scale'][0], px_per_m)
        return self._tex[k, px_per_m]

    def render(self, ox, oy, w_m, h_m, px_per_m):
        """(RGB [rows y up from oy, cols x], SX, SY) of the scene box (ox, oy, w_m, h_m) at px_per_m: the layers
        composited bottom to top by their weights, a diffuse-alpha layer (straw) thinned by its alpha."""
        nx, ny = int(round(w_m * px_per_m)), int(round(h_m * px_per_m))
        SX, SY = np.meshgrid(ox + (np.arange(nx) + 0.5) / px_per_m, oy + (np.arange(ny) + 0.5) / px_per_m)
        col = np.zeros((ny, nx, 3), np.float32)
        acc = np.zeros((ny, nx), np.float32)
        fx, fy = SX / self.sp, SY / self.sp
        for k in self.used:
            w = _bilinear(self.W[k], fx, fy)
            if w.max() < 0.004:
                continue
            c = self.tex(k, px_per_m).sample(SX, SY, self.infos[k])
            if self.infos[k]['alpha']:
                w = w * c[..., 3]
            col = col * (1 - w[..., None]) + c[..., :3] * w[..., None]
            acc = acc * (1 - w) + w
        return col / np.maximum(acc, 1e-3)[..., None], SX, SY  # ground no layer covers: the layers' own colours


def bake(t, M, scene, scene_obj_dirs, tex_roots, fine=None, plate=PLATE, px_per_m=None, composite=True, masks=False, log=print):
    """Plates (and with masks=True the layer masks) for one placed settlement t (settlements.Settlement after
    set_surroundings and apply_terrain). fine: fine_heights.FineGrid for the decal boxes (None: the scene's own heights +
    t.dz); px_per_m: None = KIND_PX by kind (a kind without one gets none). Returns the manifest rows."""
    px_per_m = px_per_m or KIND_PX.get(t.kind)
    if not px_per_m:
        return []
    gd = Ground(t, scene_obj_dirs, tex_roots)
    if gd.g is None:
        log(f'ground plates: {t.id}: no terrain for {t.scene}')
        return []
    out = os.path.join(M, f'ground_plates_{scene}', t.id)
    if os.path.isdir(out):
        shutil.rmtree(out)
    os.makedirs(out)
    infos, W, sp, used = gd.infos, gd.W, gd.sp, gd.used
    od = getattr(t, 'outer_dir', None)
    reach = min((float(np.max(od)) if od is not None else float(getattr(t, 'outer', t.radius))) + EDGE, t.radius + FADE)
    deg = math.degrees(getattr(t, 'theta', 0.0))
    rows = []

    def z_range(sx, sy):
        if fine is not None:
            wx, wy = t.to_world(sx, sy)
            z = [fine.height(float(a), float(b)) for a, b in zip(np.ravel(wx), np.ravel(wy))]
            z = [v for v in z if v is not None]
            if z:
                return min(z) - Z_MARGIN, max(z) + Z_MARGIN
        z = t.scene_height(sx, sy) + getattr(t, 'dz', 0.0)
        return float(np.min(z)) - Z_MARGIN, float(np.max(z)) + Z_MARGIN

    def row(kind, fn, csx, csy, size_x, size_y, z0, z1, texs='', tile=''):
        wx, wy = t.to_world(np.array(csx), np.array(csy))
        rows.append('\t'.join([t.id, kind, fn, f'{float(wx):.2f}', f'{float(wy):.2f}', f'{z0:.2f}', f'{z1:.2f}', f'{deg:.3f}',
                               f'{size_x:.2f}', f'{size_y:.2f}', texs, tile]))

    # Plates of PLATE m over the own ground and its ring, each with its own decal box (z of the ground under it): the
    # composite, and per layer a mask at the scene's own weight spacing as a draw-order alpha (over_alphas).
    n = int(math.ceil(2 * reach / plate))
    x_start, y_start = t.center[0] - n * plate / 2, t.center[1] - n * plate / 2
    nm = max(2, int(round(plate / sp)))
    gm = (np.arange(nm) + 0.5) * plate / nm
    n_plates = n_masks = 0
    from concurrent.futures import ThreadPoolExecutor
    pool, jobs = ThreadPoolExecutor(DDS_THREADS), []
    for pj in range(n):
        for pi in range(n):
            ox, oy = x_start + pj * plate, y_start + pi * plate
            # Skip plates the ring never reaches (nearest point beyond the settlement's reach).
            nx_, ny_ = min(max(t.center[0], ox), ox + plate), min(max(t.center[1], oy), oy + plate)
            if math.hypot(nx_ - t.center[0], ny_ - t.center[1]) > reach:
                continue
            SXm, SYm = np.meshgrid(ox + gm, oy + gm)
            rg = ring(t, SXm, SYm) * inner(t, SXm, SYm)
            if rg.max() < 0.01:
                continue
            zr = z_range(SXm[::8, ::8], SYm[::8, ::8])
            cx_, cy_ = ox + plate / 2, oy + plate / 2
            fx, fy = SXm / sp, SYm / sp
            alpha = np.zeros((len(infos),) + SXm.shape, np.float32)
            for k in used:
                alpha[k] = _bilinear(W[k], fx, fy)
            cov = gl.coverage(alpha)
            cov = cov / np.maximum(cov.sum(0), 1e-6)    # ground no used layer covers: shared out (as the composite does)
            over = over_alphas(cov, rg, used)
            for k in (used if masks else ()):                # bottom to top: the draw order
                if over[k].max() < 0.02:
                    continue
                fn = f'mask_{pj}_{pi}_{infos[k]["name"]}.png'
                Image.fromarray((np.clip(over[k], 0, 1)[::-1] * 255 + 0.5).astype(np.uint8)).save(os.path.join(out, fn))
                i = infos[k]
                row('mask', f'{t.id}/{fn}', cx_, cy_, plate, plate, *zr, f'{i["diffuse"]},{i["normal"]},{i["specular"]}',
                    f'{i["scale"][0]:g}')
                n_masks += 1
            if composite:
                col, SXp, SYp = gd.render(ox, oy, plate, plate, px_per_m)
                a_ = ring(t, SXp, SYp) * inner(t, SXp, SYp) * (1.0 - GRASS_CUT * gd.grass(SXp, SYp))
                if gd.base is not None:
                    a_ = a_ * (1.0 - BASE_CUT * gd.share(gd.base, SXp, SYp))
                img = np.concatenate([col, a_[..., None]], -1)
                fn = f'composite_{pj}_{pi}.png'   # (the manifest's name; the file is the .dds beside it)
                jobs.append(pool.submit(_dds, (np.clip(img, 0, 1)[::-1] * 255 + 0.5).astype(np.uint8), os.path.join(out, fn[:-4] + '.dds')))
                row('composite', f'{t.id}/{fn}', cx_, cy_, plate, plate, *zr)
                n_plates += 1
    for j in jobs:
        j.result()                                           # (an encoding error fails the build here)
    pool.shutdown()
    size = sum(os.path.getsize(os.path.join(out, f)) for f in os.listdir(out))
    log(f'ground plates: {t.id} ({t.scene}): {n_plates} composite plates of {plate:g} m at {px_per_m} px/m, '
        f'{n_masks} layer masks at {plate / nm:.2f} m; {size / 1e6:.1f} MB' +
        (f'; base {infos[gd.base]["diffuse"]} {100 * gd.base_cover:.0f}% eased out' if gd.base is not None else '') +
        (f'; textures not found: {", ".join(gd.missing)}' if gd.missing else ''))
    return rows


def bake_all(towns, M, scene, scene_obj_dirs, tex_roots, fine=None, px_per_m=None, log=print):
    """bake() for each settlement, through the build cache (stage ground_plates: a settlement's rows under the hash of
    its scene, placement, the fine heights its boxes read, the packages and this code; its images beside the entry as
    <key>.d/, hard-linked into the module, so the plates are on the disk once); then the manifest. Below MIN_FREE_GB of
    free disk the remaining settlements get no plates (logged)."""
    import time
    import build_cache
    stage = build_cache.Stage('ground_plates', code=build_cache.code_of('ground_plates.py', 'tpac.py', 'ground_layers.py',
                                                                       'map_prototype/bake.py'))
    root = os.path.join(M, f'ground_plates_{scene}')
    if os.path.isdir(root):
        shutil.rmtree(root)
    tex_stamp = [(os.path.basename(f), s, m) for f, s, m in tpac.stamp(tex_roots)]
    rows = []
    t0, baked, skipped = time.time(), 0, []
    for t in towns:
        if not (px_per_m or KIND_PX.get(t.kind)):
            continue
        if shutil.disk_usage(M).free / 1e9 < MIN_FREE_GB:
            skipped.append(t.id)
            continue
        od = getattr(t, 'outer_dir', None)
        reach = (float(np.max(od)) if od is not None else float(getattr(t, 'outer', t.radius))) + EDGE
        r = reach * 1.5                                          # covers the rotated plate grid's corners
        box = (float(t.world[0]) - r, float(t.world[1]) - r, float(t.world[0]) + r, float(t.world[1]) + r)
        key = stage.key(t.id, t.scene, t.scene_stamp, t.center, float(getattr(t, 'theta', 0.0)), t.world,
                        float(getattr(t, 'outer', t.radius)), float(t.radius), od, float(getattr(t, 'dz', 0.0)),
                        px_per_m or KIND_PX.get(t.kind), PLATE, EDGE, FADE, tex_stamp, fine.window(box) if fine is not None else None)
        got = stage.get(key)
        out = os.path.join(root, t.id)
        keep = stage._path(key)[:-4] + '.d'
        if got is not None:
            try:
                os.makedirs(out, exist_ok=True)
                for f in got['files']:
                    os.link(os.path.join(keep, f), os.path.join(out, f))
            except OSError:
                got = None                                   # the entry's images are gone: baked again
                shutil.rmtree(out, ignore_errors=True)
        if got is None:
            r_ = bake(t, M, scene, scene_obj_dirs, tex_roots, fine=fine, px_per_m=px_per_m, log=log)
            baked += 1
            files = sorted(os.listdir(out)) if os.path.isdir(out) else []
            shutil.rmtree(keep, ignore_errors=True)
            os.makedirs(keep, exist_ok=True)
            for f in files:
                os.link(os.path.join(out, f), os.path.join(keep, f))
            got = dict(rows=r_, files=files)
            stage.put(key, got, label=t.id)
        rows += got['rows']
    stage.report(log)
    log(f'ground plates: {len(rows)} plates, {baked} settlements baked in {time.time() - t0:.0f} s' +
        (f'; DISK UNDER {MIN_FREE_GB:g} GB: no plates for {len(skipped)} settlements ({", ".join(skipped[:8])})' if skipped else ''))
    write_manifest(M, scene, rows)
    return rows


HEADER = '# settlement kind file centre_x centre_y z_min z_max yaw_deg size_x size_y textures tile_m (ground_plates.py)'


def remove(M, scene):
    shutil.rmtree(os.path.join(M, f'ground_plates_{scene}'), ignore_errors=True)
    p = os.path.join(M, f'ground_plates_{scene}.tsv')
    if os.path.exists(p):
        os.remove(p)


def write_manifest(M, scene, rows):
    with open(os.path.join(M, f'ground_plates_{scene}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write(HEADER + '\n' + ''.join(r + '\n' for r in rows))
