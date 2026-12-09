"""Road proof renders (road phase 2, D067 reopened 11-26): an eye-level picture of a built world's ground at a camera, before any
game run, for judging a road change side by side with the KCD2 references (coordinator notes kcd2_refs).

What it draws, from the files the engine loads:
  - the ground: the fine heights (terrain_fine_<scene>, 1.59 m), ray-marched from the eye;
  - its colour: each slot's coverage (WGHT, higher slots over lower) x that slot's texture in that node (the palette's extra
    material or the scene's own layer), tiled at the material's scale, with its albedo factor, mip by distance;
  - the road decals: the stream packs' road_part decal_components (their quads, the decal texture's colour and alpha);
  - the flora: the side masks' grass as blades of each kind's height (short, meadow, boost, town blades), z-tested;
  - light: the noon sun (elevation 61, from the south) on the fine normals, distance haze, a plain sky. No trees, no props.
It is a judging aid, not the game: textures' detail maps, parallax and the engine's lighting are left out.

Phase-2 options read a node painted elsewhere (--nodes-from, native_ground CWE_NG_DUMP), other fine heights (--fine-dir),
the road slot's texture (--road-tex), decals computed by road_decals.py from the road tables (--decals graph).
    python road_proof_render.py --module <M> --scene <S> --cams cams.txt --out <dir> [--only a,b] [--ref name=path ...]
"""
import argparse
import glob
import math
import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import road_shot_gate as rg  # noqa: E402

GAME = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
SUN = np.array([0.0, -math.cos(math.radians(61.0)), math.sin(math.radians(61.0))])
SKY = np.array([0.62, 0.72, 0.86])
HAZE = np.array([0.70, 0.75, 0.80])
BLADES = {'short_grass': (0.15, (0.33, 0.42, 0.18)), 'meadow_grass': (0.45, (0.42, 0.48, 0.20)), 'flora_boost': (0.40, (0.50, 0.47, 0.25)),
          'town_blades': (0.50, (0.45, 0.50, 0.22)), 'dry_grass': (0.35, (0.58, 0.52, 0.30))}


class Textures:
    """Diffuse textures from the game's packages, as mip pyramids (float RGBA 0..1), cached under cache_dir."""

    def __init__(self, modules_dir, cache_dir):
        self.mods, self.cache = modules_dir, cache_dir
        os.makedirs(cache_dir, exist_ok=True)
        self._index = None
        self._pyr = {}

    def _idx(self):
        if self._index is None:
            import tpac
            self._index = tpac.index([os.path.join(self.mods, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
        return self._index

    def pyramid(self, name):
        if name in self._pyr:
            return self._pyr[name]
        p = os.path.join(self.cache, name + '.npy')
        a = None
        if os.path.exists(p):
            a = np.load(p)
        else:
            import tpac
            e = self._idx().get(name)
            if e is not None:
                mip = 0
                while mip < e['mips'] - 1 and max(e.get('w', 2048), e.get('h', 2048)) >> mip > 512:
                    mip += 1
                a = np.asarray(tpac.read(e, mip))
                if a.ndim == 2:
                    a = np.stack([a, a, a, np.full_like(a, 255)], -1)
                if a.shape[-1] == 3:
                    a = np.concatenate([a, np.full(a.shape[:2] + (1,), 255, a.dtype)], -1)
                a = a.astype(np.uint8)
                np.save(p, a)
        if a is None:
            self._pyr[name] = None
            return None
        lv = [a.astype(np.float32) / 255.0]
        while lv[-1].shape[0] > 4:
            b = lv[-1]
            h, w = b.shape[0] // 2 * 2, b.shape[1] // 2 * 2
            lv.append(b[:h, :w].reshape(h // 2, 2, w // 2, 2, 4).mean((1, 3)))
        self._pyr[name] = lv
        return lv


def sample_tiled(lv, u, v, foot):
    """lv: a pyramid; u, v: texture coordinates (tiles, any real); foot: the screen footprint in texels of level 0."""
    out = np.zeros(u.shape + (4,), np.float32)
    lvl = np.clip(np.log2(np.maximum(foot, 1.0)).astype(int), 0, len(lv) - 1)
    for k in np.unique(lvl):
        m = lvl == k
        t = lv[k]
        h, w = t.shape[:2]
        x = np.mod(u[m], 1.0) * w
        y = np.mod(v[m], 1.0) * h
        out[m] = t[y.astype(int) % h, x.astype(int) % w]
    return out


class World:
    def __init__(self, module, scene, nodes_from=None, fine_dir=None, road_tex=None):
        import ground_layers as gl
        self.M, self.scene = module, scene
        self.B = rg.Built(module, scene, nodes_from)
        self.fx, self.fy = rg.frame_of(module, scene)
        self.S = rg.settlements_of(module, scene)
        xs = open(os.path.join(module, 'SceneObj', scene, 'scene.xscene'), encoding='utf-8').read()
        self.layers = gl._layer_blocks(xs)
        del xs
        self.road_tex = road_tex
        fd = fine_dir or os.path.join(module, f'terrain_fine_{scene}')
        meta = dict(l.split(' ', 1) for l in open(os.path.join(fd, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
        self.fd, self.V, self.quad = fd, int(meta['V']), float(meta['quad'])
        self.hmin, self.hmax = float(meta['hmin']), float(meta['hmax'])
        self.ox, self.oy = (float(v) for v in meta['origin'].split())       # map metres
        self.nsz = float(meta['node_size'])
        pal = open(os.path.join(module, f'terrain_palettes_{scene}.txt'), encoding='utf-8').read().splitlines()
        self.extras = [l.split()[1] for l in pal if l.startswith('extra ')]
        self.pals = {int(l.split()[1]): l.split()[2:] for l in pal if l.startswith('palette ')}
        self.node_pal = {(int(l.split()[1]), int(l.split()[2])): int(l.split()[3]) for l in pal if l.startswith('node ')}
        self.mats = self._materials(set(self.extras))

    def _materials(self, names):
        """{extra: (diffuse, scale, albedo factor)} from the module's terrain_materials.xml (season 0: <name>_0)."""
        out = {}
        p = os.path.join(self.M, 'ModuleData', 'terrain_materials.xml')
        if not os.path.exists(p):
            return out
        txt = open(p, encoding='utf-8', errors='replace').read()
        for m in re.finditer(r'<terrain_material [^>]*name="(cwe_t[0-9a-f]+)_0"[^>]*>(.*?)</terrain_material>', txt, re.S):
            if m.group(1) not in names:
                continue
            head = m.group(0)[:m.group(0).find('>')]
            sc = re.search(r'scale="([\d.]+)', head)
            af = re.search(r'albedo_factor_color="([\d., ]+)"', head)
            mode = re.search(r'albedo_factor_mode="(\d+)"', head)
            d = re.search(r'<texture type="diffusemap" name="([^"]+)"', m.group(2))
            fac = np.array([float(v) for v in af.group(1).split(',')]) if af else np.ones(3)
            fac = fac * 2.0 if (mode and mode.group(1) == '2') else (fac if mode and mode.group(1) != '0' else np.ones(3))
            out[m.group(1)] = (d.group(1) if d else '', float(sc.group(1)) if sc else 5.0, fac)
        return out

    def slot_material(self, node, slot):
        """(diffuse, scale m, albedo factor rgb) of a slot in a node."""
        p = self.pals.get(self.node_pal.get(node, -1))
        e = p[slot] if p and slot < len(p) else '-'
        if e != '-' and e.startswith('e'):
            name = self.extras[int(e[1:])]
            if name in self.mats:
                return self.mats[name]
        L = self.layers[slot]
        if slot == self.B.R and self.road_tex:
            return self.road_tex
        sc = re.search(r'scale="([\d.]+)', L['xml'])
        return L['tex'], float(sc.group(1)) if sc else 5.0, np.ones(3)

    def height_raster(self, cx, cy, half, step):
        """Heights around a map point on a regular grid (map metres): (H [ny, nx], x0, y0, step)."""
        xs = np.arange(cx - half, cx + half + step / 2, step)
        ys = np.arange(cy - half, cy + half + step / 2, step)
        X, Y = np.meshgrid(xs, ys)
        Hh = np.full(X.shape, np.nan, np.float32)
        nxs = ((X - self.ox) // self.nsz).astype(int)
        nys = ((Y - self.oy) // self.nsz).astype(int)
        for kx, ky in set(zip(nxs.ravel().tolist(), nys.ravel().tolist())):
            p = os.path.join(self.fd, f'{kx}_{ky}.u16')
            if not os.path.exists(p):
                continue
            a = np.memmap(p, dtype='<u2', mode='r', shape=(self.V, self.V))
            m = (nxs == kx) & (nys == ky)
            fxx = np.clip((X[m] - self.ox - kx * self.nsz) / self.quad, 0, self.V - 1.001)
            fyy = np.clip((Y[m] - self.oy - ky * self.nsz) / self.quad, 0, self.V - 1.001)
            i0, j0 = fxx.astype(int), fyy.astype(int)
            tx, ty = fxx - i0, fyy - j0
            A = np.asarray(a, np.float32)
            v = (A[i0, j0] * (1 - tx) + A[i0 + 1, j0] * tx) * (1 - ty) + (A[i0, j0 + 1] * (1 - tx) + A[i0 + 1, j0 + 1] * tx) * ty
            Hh[m] = self.hmin + v / 65535.0 * (self.hmax - self.hmin)
        if np.isnan(Hh).any():
            Hh[np.isnan(Hh)] = np.nanmean(Hh)
        return Hh, float(xs[0]), float(ys[0]), step

    def weights(self, sx, sy):
        """Per point (scene metres): ({slot: coverage}, node id per point), coverage higher slots over lower, bilinear weights."""
        B = self.B
        ix = np.clip((sx // B.ns).astype(int), 0, B.nx - 1)
        iy = np.clip((sy // B.ns).astype(int), 0, B.ny - 1)
        cov = {}
        for kx, ky in set(zip(ix.tolist(), iy.tolist())):
            m = (ix == kx) & (iy == ky)
            W = B.W[ky * B.nx + kx]
            v = next(iter(W.values())).shape[0] - 1
            fx = np.clip((sx[m] / B.ns - kx) * v, 0, v - 1.001)
            fy = np.clip((sy[m] / B.ns - ky) * v, 0, v - 1.001)
            j0, i0 = fx.astype(int), fy.astype(int)
            tx, ty = fx - j0, fy - i0
            above = np.ones(int(m.sum()), np.float32)
            for s in sorted(W, reverse=True):
                a = W[s].astype(np.float32) / 255.0
                w = (a[i0, j0] * (1 - tx) + a[i0, j0 + 1] * tx) * (1 - ty) + (a[i0 + 1, j0] * (1 - tx) + a[i0 + 1, j0 + 1] * tx) * ty
                c = w * above
                above *= 1 - w
                cov.setdefault((kx, ky, s), (m, c))
        return cov

    def flora(self, sx, sy):
        """{kind: density} per point from the side masks (nearest)."""
        out = {}
        B = self.B
        ix = np.clip((sx // B.ns).astype(int), 0, B.nx - 1)
        iy = np.clip((sy // B.ns).astype(int), 0, B.ny - 1)
        for kx, ky in set(zip(ix.tolist(), iy.tolist())):
            m = (ix == kx) & (iy == ky)
            masks = B.side_over.get((kx, ky)) if (kx, ky) in B.side_over else (B._gl.flora_side_masks(B.side, kx, ky) if B.side is not None else {})
            for s, img in (masks or {}).items():
                name = B.names[s]
                if name not in BLADES:
                    continue
                v = img.shape[0] - 1
                i = np.clip(np.round((sy[m] / B.ns - ky) * v).astype(int), 0, v)
                j = np.clip(np.round((sx[m] / B.ns - kx) * v).astype(int), 0, v)
                d = out.setdefault(name, np.zeros(sx.shape, np.float32))
                d[m] = img[i, j] / 255.0
        return out


def pack_decals(module, scene, cx, cy, reach):
    """[(material, corners 4x2 scene metres, width)] of the stream packs' road_part decals within reach of (cx, cy) scene metres."""
    out = []
    for f in glob.glob(os.path.join(module, 'StreamPacks', scene, '*')):
        try:
            data = open(f, 'rb').read()
        except OSError:
            continue
        if b'road_part' not in data:
            continue
        txt = data.decode('utf-8', 'replace')
        for m in re.finditer(r'<decal_component material="([^"]+)"[^>]*?boundary_p0="([-\d.]+), ([-\d.]+)" boundary_p1="([-\d.]+), ([-\d.]+)" '
                             r'boundary_p2="([-\d.]+), ([-\d.]+)" boundary_p3="([-\d.]+), ([-\d.]+)"[^>]*?width="([\d.]+)"', txt):
            c = np.array([float(v) for v in m.groups()[1:9]]).reshape(4, 2)
            if np.hypot(c[:, 0].mean() - cx, c[:, 1].mean() - cy) < reach:
                out.append((m.group(1), c, float(m.group(10))))
    return out


def rut_decals(path, cx, cy, reach):
    """road_ruts_<scene>.tsv's pieces within reach of (cx, cy) scene metres, as decal entries (RoadRuts' frames: u along the way)."""
    out = []
    for ln in open(path, encoding='utf-8'):
        if ln.startswith('#') or not ln.strip():
            continue
        f = ln.rstrip('\n').split('\t')
        x, y, yaw, hl, hw = (float(v) for v in f[1:6])
        if math.hypot(x - cx, y - cy) > reach:
            continue
        uv = tuple(float(v) for v in f[7:11]) if len(f) >= 11 else (1.0, 1.0, 0.0, 0.0)
        a = math.radians(yaw)
        u = np.array([math.cos(a), math.sin(a)])
        n = np.array([-u[1], u[0]])
        c = np.array([x, y])
        corners = np.array([c - u * hl - n * hw, c + u * hl - n * hw, c + u * hl + n * hw, c - u * hl + n * hw])
        out.append((f[6], corners, uv, None, float(f[11]) if len(f) >= 12 else 1.0, float(f[12]) if len(f) >= 13 else 1.0))
    return out


def render(world, tex, cam, size=(960, 600), fov=45.0, pitch=-3.0, eye_h=1.7, decals=(), seed=7):
    name, mx, my, yaw = cam
    W_, H_ = size
    Hr, hx0, hy0, hst = world.height_raster(mx, my, 900.0, 2 * world.quad)

    def hgt(x, y):
        fx = np.clip((x - hx0) / hst, 0, Hr.shape[1] - 1.001)
        fy = np.clip((y - hy0) / hst, 0, Hr.shape[0] - 1.001)
        j0, i0 = fx.astype(int), fy.astype(int)
        tx, ty = fx - j0, fy - i0
        return (Hr[i0, j0] * (1 - tx) + Hr[i0, j0 + 1] * tx) * (1 - ty) + (Hr[i0 + 1, j0] * (1 - tx) + Hr[i0 + 1, j0 + 1] * tx) * ty

    ez = float(hgt(np.array([mx]), np.array([my]))[0]) + eye_h
    yr, pr = math.radians(yaw), math.radians(pitch)
    fwd = np.array([math.sin(yr) * math.cos(pr), math.cos(yr) * math.cos(pr), math.sin(pr)])
    right = np.array([math.cos(yr), -math.sin(yr), 0.0])
    up = np.cross(right, fwd)
    th = math.tan(math.radians(fov) / 2)
    px = (np.arange(W_) + 0.5) / W_ * 2 - 1
    py = 1 - (np.arange(H_) + 0.5) / H_ * 2
    PX, PY = np.meshgrid(px * th * W_ / H_, py * th)
    D = fwd[None, None, :] + PX[..., None] * right[None, None, :] + PY[..., None] * up[None, None, :]
    D /= np.linalg.norm(D, axis=-1, keepdims=True)
    D = D.reshape(-1, 3)
    n = len(D)
    T = np.full(n, np.inf, np.float32)
    live = np.nonzero(D[:, 2] < 0.02)[0]
    t = np.full(len(live), 0.3)
    prev = np.full(len(live), 0.0)
    while len(live):
        x = mx + D[live, 0] * t
        y = my + D[live, 1] * t
        z = ez + D[live, 2] * t
        below = z <= hgt(x, y)
        if below.any():
            # bisection between the last step above and this one
            a, b = prev[below], t[below]
            dl = D[live[below]]
            for _ in range(10):
                mid = (a + b) / 2
                zb = ez + dl[:, 2] * mid <= hgt(mx + dl[:, 0] * mid, my + dl[:, 1] * mid)
                b = np.where(zb, mid, b)
                a = np.where(zb, a, mid)
            T[live[below]] = b
        keep = ~below & (t < 880.0)
        live, prev, t = live[keep], t[keep], t[keep] + (0.03 * t[keep] + 0.05)
    hit = np.isfinite(T)
    hx = mx + D[:, 0] * np.where(hit, T, 0)
    hy = my + D[:, 1] * np.where(hit, T, 0)
    img = np.tile(SKY, (n, 1)).astype(np.float32)
    img[:, :] = SKY * (0.85 + 0.15 * np.clip(D[:, 2:3] * 4, 0, 1)) if True else SKY
    hi = np.nonzero(hit)[0]
    if len(hi):
        X, Y, Tt = hx[hi], hy[hi], T[hi]
        sx, sy = X - world.fx, Y - world.fy
        foot = Tt * (2 * th / H_)        # m per pixel at the hit
        cov = world.weights(sx, sy)
        col = np.zeros((len(hi), 3), np.float32)
        tot = np.zeros(len(hi), np.float32)
        for (kx, ky, s), (m, c) in cov.items():
            if not (c > 0.003).any():
                continue
            dname, scale, fac = world.slot_material((kx, ky), s)
            lv = tex.pyramid(dname) if dname else None
            idx = np.nonzero(m)[0]
            if lv is None:
                rgb = np.full((len(idx), 3), 0.45, np.float32)
            else:
                rgb = sample_tiled(lv, X[idx] / scale, Y[idx] / scale, foot[idx] / scale * lv[0].shape[0])[:, :3]
            col[idx] += c[:, None] * np.clip(rgb * fac[None, :], 0, 1)
            tot[idx] += c
        col /= np.maximum(tot, 1e-3)[:, None]
        # road decals: the topmost quad a point lies in, the decal's colour over the ground by its alpha
        if decals:
            # entries (diffuse texture, corners 4x2 scene metres, (u scale, v scale, u offset, v offset), metres per u repeat or None)
            for dtex, c4, uv, rep, dal, dti in decals:
                lvd = tex.pyramid(dtex)
                if lvd is None:
                    continue
                a0, b0, b1, a1 = c4[0], c4[1], c4[2], c4[3]
                o = a0
                eu = b0 - a0
                ev = a1 - a0
                Lu, Lv = np.hypot(*eu), np.hypot(*ev)
                if Lu < 0.1 or Lv < 0.05:
                    continue
                pu = ((sx - o[0]) * eu[0] + (sy - o[1]) * eu[1]) / (Lu * Lu)
                pv = ((sx - o[0]) * ev[0] + (sy - o[1]) * ev[1]) / (Lv * Lv)
                inq = (pu >= 0) & (pu <= 1) & (pv >= 0) & (pv <= 1)
                if not inq.any():
                    continue
                k = np.nonzero(inq)[0]
                # the decal's texture runs along the road (u), across it (v); the mesh vector argument picks a band (RoadRuts)
                uu = pu[k] * Lu / rep if rep else pu[k]
                s_ = sample_tiled(lvd, uv[2] + uv[0] * uu, uv[3] + uv[1] * pv[k], foot[k] / Lv * lvd[0].shape[0] * abs(uv[1]))
                al = s_[:, 3:4] * dal
                col[k] = col[k] * (1 - al) + np.clip(s_[:, :3] * dti, 0, 1) * al
        # light: the fine normal, noon sun, haze
        e = 0.8
        nxv = hgt(X - e, Y) - hgt(X + e, Y)
        nyv = hgt(X, Y - e) - hgt(X, Y + e)
        N = np.stack([nxv, nyv, np.full_like(nxv, 2 * e)], -1)
        N /= np.linalg.norm(N, axis=-1, keepdims=True)
        lam = np.clip(N @ SUN, 0, 1)
        col = col * (0.32 + 0.58 * lam[:, None])     # (calibrated against the game: vc8 d067b_road_12)
        hz = np.clip((Tt - 60.0) / 900.0, 0, 0.8)[:, None]
        img[hi] = col * (1 - hz) + HAZE * hz
    pic = Image.fromarray((np.clip(img.reshape(H_, W_, 3), 0, 1) * 255).astype(np.uint8))
    depth = T.reshape(H_, W_)
    # flora blades within 45 m: scatter on the ground, density from the side masks, z-tested against the ground's depth
    rng = np.random.default_rng(seed)
    gx, gy = np.meshgrid(np.arange(-45.0, 45.0, 0.22), np.arange(-45.0, 45.0, 0.22))
    gx = gx.ravel() + rng.uniform(-0.11, 0.11, gx.size)
    gy = gy.ravel() + rng.uniform(-0.11, 0.11, gy.size)
    wx, wy = mx + gx, my + gy
    rel = np.stack([gx, gy], -1)
    ahead = rel @ fwd[:2] > 1.0
    wx, wy = wx[ahead], wy[ahead]
    fl = world.flora(wx - world.fx, wy - world.fy)
    dr = ImageDraw.Draw(pic)
    blades = []
    for kind, dens in fl.items():
        hgt_, colr = BLADES[kind]
        # (thinning with distance, so the 45 m edge of the scatter does not stand as a wall; the ground's tint carries the far grass)
        dist_ = np.hypot(wx - mx, wy - my)
        keep = rng.random(len(dens)) < dens * 0.55 * np.clip(1.15 - dist_ / 45.0, 0.0, 1.0)
        if not keep.any():
            continue
        bx, by = wx[keep], wy[keep]
        bz = hgt(bx, by)
        hh = hgt_ * rng.uniform(0.6, 1.3, len(bx))
        for z_off_lo, z_off_hi in ((0.0, 1.0),):
            pass
        blades.append((bx, by, bz, hh, np.array(colr), kind))

    def proj(x, y, z):
        v = np.stack([x - mx, y - my, z - ez], -1)
        zc = v @ fwd
        u_ = (v @ right) / np.maximum(zc, 1e-3) / th / (W_ / H_)
        w_ = (v @ up) / np.maximum(zc, 1e-3) / th
        return (u_ + 1) / 2 * W_, (1 - w_) / 2 * H_, zc
    segs = []
    for bx, by, bz, hh, colr, kind in blades:
        u0, v0, z0 = proj(bx, by, bz)
        u1, v1, _ = proj(bx + rng.uniform(-0.05, 0.05, len(bx)), by + rng.uniform(-0.05, 0.05, len(bx)), bz + hh)
        ok = (z0 > 0.5) & (u0 >= 0) & (u0 < W_) & (v0 >= 0) & (v0 < H_)
        for k in np.nonzero(ok)[0]:
            ui, vi = int(u0[k]), int(v0[k])
            dg = depth[min(vi, H_ - 1), min(ui, W_ - 1)]
            if np.isfinite(dg) and z0[k] > dg * 1.05 + 0.3:
                continue
            shade = colr * rng.uniform(0.75, 1.15)
            segs.append((z0[k], (u0[k], v0[k], u1[k], v1[k]), tuple(int(c) for c in np.clip(shade * 255, 0, 255)), max(1, int(round(6.0 / max(z0[k], 1.0))))))
    for _, xy, c, wdt in sorted(segs, key=lambda s: -s[0]):
        dr.line(xy, fill=c, width=wdt)
    return pic


def side_by_side(pic, ref_path, label):
    ref = Image.open(ref_path).convert('RGB')
    h = pic.height
    ref = ref.resize((int(ref.width * h / ref.height), h))
    out = Image.new('RGB', (pic.width + ref.width + 12, h + 28), (16, 16, 16))
    out.paste(pic, (0, 28))
    out.paste(ref, (pic.width + 12, 28))
    d = ImageDraw.Draw(out)
    d.text((6, 6), label, fill=(255, 255, 255))
    d.text((pic.width + 18, 6), 'reference: ' + os.path.basename(ref_path), fill=(255, 255, 255))
    return out


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True)
    ap.add_argument('--scene', required=True)
    ap.add_argument('--cams', required=True)
    ap.add_argument('--only')
    ap.add_argument('--out', required=True)
    ap.add_argument('--tag', default='built')
    ap.add_argument('--nodes-from')
    ap.add_argument('--fine-dir')
    ap.add_argument('--road-tex', help='DIFFUSE:SCALE for the road slot (phase 2: ground_path_d:5)')
    ap.add_argument('--decals', default='none', help="none (what a built world shows: its road_part components draw nothing, decalab "
                    "20261126_224854), pack (those components anyway), or ruts:<road_ruts_<scene>.tsv> (road phase 2's mesh decals)")
    ap.add_argument('--ref', action='append', default=[], help='camera=path: the reference beside its render')
    ap.add_argument('--cache', default=os.path.join(os.path.expanduser('~'), 'cwe_s5', 'tex_cache'))
    ap.add_argument('--size', default='960x600')
    a = ap.parse_args(argv)
    rt = None
    if a.road_tex:
        n_, s_ = a.road_tex.split(':')
        rt = (n_, float(s_), np.ones(3))
    world = World(a.module, a.scene, a.nodes_from, a.fine_dir, rt)
    tex = Textures(os.path.dirname(os.path.normpath(a.module)), a.cache)
    cams = rg.read_cams(a.cams)
    if a.only:
        keep = set(a.only.split(','))
        cams = [c for c in cams if c[0] in keep]
    refs = dict(r.split('=', 1) for r in a.ref)
    W_, H_ = (int(v) for v in a.size.split('x'))
    os.makedirs(a.out, exist_ok=True)
    for cam in cams:
        sx, sy = cam[1] - world.fx, cam[2] - world.fy
        if a.decals == 'pack':
            dec = [(m_ + '_decal_d', c_, (1.0, 1.0, 0.0, 0.0), 8.0, 1.0, 1.0) for m_, c_, _w in pack_decals(a.module, a.scene, sx, sy, 200.0)]
        elif a.decals.startswith('ruts:'):
            dec = rut_decals(a.decals[5:], sx, sy, 200.0)
        else:
            dec = []
        pic = render(world, tex, cam, (W_, H_), decals=dec)
        p = os.path.join(a.out, f'{cam[0]}_{a.tag}.png')
        pic.save(p)
        if cam[0] in refs:
            side_by_side(pic, refs[cam[0]], f'{cam[0]} ({a.tag}, proof render)').save(os.path.join(a.out, f'{cam[0]}_{a.tag}_vs_ref.png'))
        print(f'{cam[0]}: {p} ({len(dec)} road decals within 200 m)')


if __name__ == '__main__':
    main()
