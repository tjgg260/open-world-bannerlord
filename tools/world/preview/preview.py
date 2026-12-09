r"""Offline 3D preview of a built world (the user 2026-11-16: "Is there no way for you to 'see' a world as you're building it?").
A PNG from any camera in seconds, no game: the builder's own outputs read back and drawn by a height-field ray marcher.

What it reads (module dir M, scene S; all in scene metres, origin 0,0):
  terrain_fine_S/        the fine heights (meta.txt + <nx>_<ny>.u16 nodes, x-major, fine_heights.FineGrid's format)
  water_field_S.bin      the water field (CWWF v2: local water levels, DRY cells; water_field.py's format)
  water_ribbons_S.tsv    the sloped rivers as drawn (sections: left / right edge and level W; falls)
Where there is no fine node, the ground is taken as 8 m under the sea (open sea floor); where the field is a miss (SEA), the sea
level from the field's header is the water.

What it shows, on purpose (the water list's defects):
  water edges      a white rim where water meets dry ground: square, stepped or jagged edges read at once
  exposed water    RED where drawn water stands over lower dry ground next to it (water hanging over a bank or a drop)
  cliffs / walls   ground shaded by its slope (grey and dark when steep), so carve walls and steps stand out
  holes            magenta where a fine node is missing inside the box (no ground at all)
No flora, no real lighting, no shaders.

    python -I tools/world/preview/preview.py <module dir> <scene> --at X,Y --eye 40 --yaw 182.8 --pitch -25 --fov 65 --out shot.png
    --eye N      metres over the ground under the camera (g+N, the tour lists' convention); --z Z for an absolute height
    --yaw        compass degrees the camera looks to: 0 north (+y), 90 east (+x)  [the tour lists' column 6]
    --size WxH   image size (default 1280x800, the game's 16:10); --reach M how far it draws (default 2000 m); --step M ground sample (default 2)
    --spots FILE a tour list (pairs_*.tsv: prefix, name, x, y, g+N | z=Z, yaw, pitch, fov): one PNG per row into --out (a folder),
                 plus index.tsv (per spot: wet, rim, exposed samples, exposed % of rim) and sheet.jpg; --only a,b; --no-sheet
"""
import argparse
import math
import os
import struct
import sys

import numpy as np

SEA, G, L, VISUAL, DRY = 0, 1, 2, 3, 4
NO_LEVEL = 65535


# ------------------------------------------------------------------------------------------------------------------- inputs

class Fine:
    """The fine heights in a box, stitched from their node files (no interpolation: the samples as written)."""

    def __init__(self, M, scene):
        self.dir = os.path.join(M, f'terrain_fine_{scene}')
        meta = dict(l.split(' ', 1) for l in open(os.path.join(self.dir, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
        self.V = int(meta['V']); self.quad = float(meta['quad']); self.node = float(meta['node_size']); self.nodes = int(meta['nodes'])
        self.hmin, self.hmax = float(meta['hmin']), float(meta['hmax'])
        self.ox, self.oy = (float(v) for v in meta['origin'].split())

    def grid(self, x0, y0, n, step):
        """(n, n) heights [iy, ix] at x0 + ix * step, y0 + iy * step; NaN where no node exists."""
        xs = x0 + np.arange(n) * step
        ys = y0 + np.arange(n) * step
        out = np.full((n, n), np.nan, np.float32)
        nx_ = np.floor((xs - self.ox) / self.node).astype(int)
        ny_ = np.floor((ys - self.oy) / self.node).astype(int)
        for a in np.unique(nx_):
            for b in np.unique(ny_):
                if not (0 <= a < self.nodes and 0 <= b < self.nodes):
                    continue
                p = os.path.join(self.dir, f'{a}_{b}.u16')
                if not os.path.exists(p):
                    continue
                arr = np.memmap(p, dtype='<u2', mode='r', shape=(self.V, self.V))   # [x index, y index]
                cx = np.nonzero(nx_ == a)[0]
                cy = np.nonzero(ny_ == b)[0]
                ix = np.clip(np.rint((xs[cx] - self.ox - a * self.node) / self.quad).astype(int), 0, self.V - 1)
                iy = np.clip(np.rint((ys[cy] - self.oy - b * self.node) / self.quad).astype(int), 0, self.V - 1)
                v = np.asarray(arr[np.ix_(ix, iy)], np.float32).T                  # -> [y, x]
                out[np.ix_(cy, cx)] = self.hmin + v / 65535.0 * (self.hmax - self.hmin)
        return out


class Field:
    """The water field (CWWF v2), read tile by tile: per sample (class, level)."""

    def __init__(self, path):
        self.d = open(path, 'rb').read()
        (magic, ver, self.sea, self.lat, self.tile, self.tx, self.ty, self.ox, self.oy, _) = struct.unpack_from('<4sIffIIIffI', self.d, 0)
        if magic != b'CWWF' or ver != 2:
            raise ValueError(f'{path}: not a CWWF v2 field')
        self._t = {}

    def _tile(self, ti, tj):
        k = (ti, tj)
        if k in self._t:
            return self._t[k]
        T = self.tile
        kind, ucls, _, base, off, _ = struct.unpack_from('<BBHfII', self.d, 64 + 16 * (ti * self.tx + tj))
        if kind == 0:
            cls = np.full((T, T), DRY if ucls == DRY else SEA, np.uint8)
            lev = np.full((T + 1, T + 1), np.nan, np.float32)
            step = np.zeros((T, T), bool)
        else:
            npal = self.d[off]
            pal = np.frombuffer(self.d, np.uint8, 8 * npal, off + 4).reshape(npal, 8)[:, 0]
            lev_off = off + 4 + 8 * npal
            q = np.frombuffer(self.d, '<u2', (T + 1) ** 2, lev_off).reshape(T + 1, T + 1)
            lev = np.where(q == NO_LEVEL, np.nan, base + q.astype(np.float32) / 100.0).astype(np.float32)
            idx = np.frombuffer(self.d, np.uint8, T * T, lev_off + 2 * (T + 1) ** 2).reshape(T, T)
            cls = pal[idx & 0x7F]
            step = (idx & 0x80) != 0
        self._t[k] = (cls, lev, step)
        return self._t[k]

    def sample(self, X, Y):
        """(class, level) arrays at the points X, Y: level NaN for SEA (a miss) and DRY; local water bilinear (nearest corner on a
        step cell), as the reference lookup (water_field.Reader.at)."""
        fx, fy = (X - self.ox) / self.lat, (Y - self.oy) / self.lat
        ci, cj = np.floor(fy).astype(int), np.floor(fx).astype(int)
        T = self.tile
        cls = np.full(X.shape, SEA, np.uint8)
        lev = np.full(X.shape, np.nan, np.float32)
        ti, tj = ci // T, cj // T
        ok = (fx >= 0) & (fy >= 0) & (ti < self.ty) & (tj < self.tx)
        for a, b in set(zip(ti[ok].tolist(), tj[ok].tolist())):
            m = ok & (ti == a) & (tj == b)
            tc, tl, ts = self._tile(a, b)
            li, lj = ci[m] - a * T, cj[m] - b * T
            c = tc[li, lj]
            cls[m] = c
            tx_, ty_ = fx[m] - cj[m], fy[m] - ci[m]
            h00, h01, h10, h11 = tl[li, lj], tl[li, lj + 1], tl[li + 1, lj], tl[li + 1, lj + 1]
            bil = (h00 * (1 - tx_) + h01 * tx_) * (1 - ty_) + (h10 * (1 - tx_) + h11 * tx_) * ty_
            near = np.where(ty_ >= 0.5, np.where(tx_ >= 0.5, h11, h10), np.where(tx_ >= 0.5, h01, h00))
            v = np.where(ts[li, lj], near, bil)
            lev[m] = np.where((c == SEA) | (c == DRY), np.nan, v)
        return cls, lev


def read_ribbons(path):
    """water_ribbons_*.tsv: one dict per section (reach, x, y, W, lx, ly, rx, ry, fall)."""
    out = []
    if not path or not os.path.exists(path):
        return out
    for ln in open(path, encoding='utf-8'):
        if not ln.strip() or ln.startswith('#'):
            continue
        c = ln.rstrip('\n').split('\t')
        try:
            out.append(dict(reach=int(c[0]), x=float(c[3]), y=float(c[4]), W=float(c[5]), lx=float(c[6]), ly=float(c[7]),
                            rx=float(c[8]), ry=float(c[9]), fall=c[10] == '1'))
        except (ValueError, IndexError):
            continue
    return out


def ribbon_levels(ribbons, x0, y0, n, step):
    """(n, n) [iy, ix]: the drawn ribbon water level (the highest triangle holding the sample; NaN outside), two triangles a
    section pair as WaterRibbons.cs meshes them; a fall's pair is a face, not water."""
    out = np.full((n, n), np.nan, np.float32)
    x1, y1 = x0 + n * step, y0 + n * step
    for a, b in zip(ribbons, ribbons[1:]):
        if a['reach'] != b['reach'] or a['fall']:
            continue
        q = [(a['lx'], a['ly'], a['W']), (a['rx'], a['ry'], a['W']), (b['rx'], b['ry'], b['W']), (b['lx'], b['ly'], b['W'])]
        for t in ((q[0], q[1], q[2]), (q[0], q[2], q[3])):
            xs, ys = [p[0] for p in t], [p[1] for p in t]
            if max(xs) < x0 or min(xs) > x1 or max(ys) < y0 or min(ys) > y1:
                continue
            j0, j1 = max(0, int((min(xs) - x0) // step)), min(n - 1, int((max(xs) - x0) // step) + 1)
            i0, i1 = max(0, int((min(ys) - y0) // step)), min(n - 1, int((max(ys) - y0) // step) + 1)
            if j1 < j0 or i1 < i0:
                continue
            X, Y = np.meshgrid(x0 + np.arange(j0, j1 + 1) * step, y0 + np.arange(i0, i1 + 1) * step)
            (ax, ay, az), (bx, by, bz), (cx, cy, cz) = t
            den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(den) < 1e-9:
                continue
            l0 = ((by - cy) * (X - cx) + (cx - bx) * (Y - cy)) / den
            l1 = ((cy - ay) * (X - cx) + (ax - cx) * (Y - cy)) / den
            l2 = 1 - l0 - l1
            inside = (l0 >= -1e-6) & (l1 >= -1e-6) & (l2 >= -1e-6)
            z = (l0 * az + l1 * bz + l2 * cz).astype(np.float32)
            sub = out[i0:i1 + 1, j0:j1 + 1]
            out[i0:i1 + 1, j0:j1 + 1] = np.where(inside, np.fmax(sub, z), sub)
    return out


# ----------------------------------------------------------------------------------------------------------------- the scene

class Scene:
    """Ground, water and the defect masks on one square box of samples round a point."""

    def __init__(self, M, scene, cx, cy, reach=2000.0, step=2.0, log=print):
        self.step = float(step)
        n = int(2 * reach / step) + 1
        self.x0, self.y0, self.n = cx - reach, cy - reach, n
        fine = Fine(M, scene)
        # A window build (--nodes N --center-x/y): its fine heights keep the map's coordinates (meta origin = the window's corner) and
        # so does the field (its header carries that origin), but its ribbons are window-local. Cameras are map coordinates (the
        # tour lists'): only the ribbons are shifted.
        self.off = (fine.ox, fine.oy)
        g = fine.grid(self.x0, self.y0, n, step)
        fp = os.path.join(M, f'water_field_{scene}.bin')
        field = Field(fp) if os.path.exists(fp) else None
        self.sea = field.sea if field else float('nan')
        self.hole = np.isnan(g)
        ground = np.where(self.hole, (self.sea if field else 0.0) - 8.0, g).astype(np.float32)
        X, Y = np.meshgrid(self.x0 + np.arange(n) * step, self.y0 + np.arange(n) * step)
        if field:
            cls, lev = field.sample(X, Y)
            sea_w = np.where(cls == SEA, np.float32(self.sea), np.nan)
            water = np.fmax(lev, sea_w)
        else:
            cls = np.full((n, n), SEA, np.uint8)
            water = np.full((n, n), np.nan, np.float32)
        rib = ribbon_levels(read_ribbons(os.path.join(M, f'water_ribbons_{scene}.tsv')), self.x0 - self.off[0], self.y0 - self.off[1], n, step)
        water = np.fmax(water, rib)
        wet = np.isfinite(water) & (water > ground + 0.02)
        self.ground, self.water, self.wet = ground, np.where(wet, water, np.nan).astype(np.float32), wet
        # The rim: wet samples with a dry 4-neighbour. Exposed: a rim sample whose dry neighbour's ground lies more than 0.3 m under
        # the water drawn there (water standing over lower ground: a hanging edge).
        rim = np.zeros_like(wet)
        exposed = np.zeros_like(wet)
        for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            nb_wet = np.roll(np.roll(wet, di, 0), dj, 1)
            nb_g = np.roll(np.roll(ground, di, 0), dj, 1)
            dry_nb = wet & ~nb_wet
            rim |= dry_nb
            exposed |= dry_nb & (nb_g < water - 0.3)
        rim[0, :] = rim[-1, :] = rim[:, 0] = rim[:, -1] = False
        exposed[0, :] = exposed[-1, :] = exposed[:, 0] = exposed[:, -1] = False
        self.rim, self.exposed = rim, exposed
        top = np.where(wet, water, ground)
        self.top = top.astype(np.float32)
        self.stats = {'holes': int(self.hole.sum()), 'wet': int(wet.sum()), 'rim': int(rim.sum()), 'exposed': int(exposed.sum()),
                      'ribbon': int(np.isfinite(rib).sum())}
        log(f'preview: box {n} x {n} samples at {step:g} m round ({cx:.0f},{cy:.0f}); holes {self.stats["holes"]}, wet '
            f'{self.stats["wet"]}, rim {self.stats["rim"]}, exposed {self.stats["exposed"]} (ribbons {self.stats["ribbon"]} samples)')

    def drape(self, tiles):
        """Paint the dry ground from top-down images instead of the grass/rock shade. tiles: [(png path, map x0, y0, x1, y1)],
        north up (row 0 = y1), later tiles on top. Light and slope shading still apply; water, rims and holes still win."""
        from PIL import Image
        n, s = self.n, self.step
        X = self.x0 + np.arange(n) * s
        Y = self.y0 + np.arange(n) * s
        if not hasattr(self, 'drape_rgb'):
            self.drape_rgb = np.full((n, n, 3), np.nan, np.float32)
        for path, x0, y0, x1, y1 in tiles:
            a = np.asarray(Image.open(path).convert('RGBA'), np.float32) / 255.0
            a[a[..., 3] < 0.5, :3] = np.nan     # transparent pixels (e.g. R-122's water) leave what lies under them
            a = a[..., :3]
            h, w = a.shape[:2]
            c = np.floor((X - x0) / (x1 - x0) * w).astype(int)
            r = np.floor((y1 - Y) / (y1 - y0) * h).astype(int)
            cj, ri = (c >= 0) & (c < w), (r >= 0) & (r < h)
            if not cj.any() or not ri.any():
                continue
            jj, ii = np.nonzero(cj)[0], np.nonzero(ri)[0]
            blk = a[np.ix_(r[ii], c[jj])]
            under = self.drape_rgb[np.ix_(ii, jj)]
            self.drape_rgb[np.ix_(ii, jj)] = np.where(np.isfinite(blk), blk, under)

    def ground_at(self, x, y):
        j = int(round((x - self.x0) / self.step)); i = int(round((y - self.y0) / self.step))
        if 0 <= i < self.n and 0 <= j < self.n:
            return float(self.ground[i, j])
        return float('nan')

    def colours(self, sun=(-0.45, -0.35, 0.82)):
        """(n, n, 3) float colours of the top surface."""
        s = self.step
        gy, gx = np.gradient(self.ground, s)
        nrm = np.dstack([-gx, -gy, np.ones_like(gx)])
        nrm /= np.linalg.norm(nrm, axis=2, keepdims=True)
        sun = np.asarray(sun, np.float32); sun /= np.linalg.norm(sun)
        lit = np.clip(nrm @ sun, 0.0, 1.0) * 0.75 + 0.25
        slope = np.degrees(np.arccos(np.clip(nrm[..., 2], -1, 1)))
        grass, rock = np.array([0.42, 0.52, 0.28]), np.array([0.52, 0.50, 0.47])
        t = np.clip((slope - 25.0) / 20.0, 0.0, 1.0)[..., None]
        col = (grass * (1 - t) + rock * t) * lit[..., None]
        if hasattr(self, 'drape_rgb'):
            dr = self.drape_rgb
            # the drape is lit as the ground; the lit factor is scaled so a flat, sunlit sample keeps the image's own colour
            col = np.where(np.isfinite(dr[..., :1]), np.nan_to_num(dr) * (lit / (0.75 * sun[2] + 0.25))[..., None], col)
        depth = np.where(self.wet, self.water - self.ground, 0.0)
        wcol = np.array([0.16, 0.36, 0.55]) * (1.0 - np.clip(depth / 12.0, 0.0, 0.6))[..., None] + np.array([0.04, 0.06, 0.08])
        col = np.where(self.wet[..., None], wcol, col)
        col = np.where(self.rim[..., None], np.array([0.92, 0.95, 0.97]), col)
        col = np.where(self.exposed[..., None], np.array([0.95, 0.12, 0.10]), col)
        col = np.where(self.hole[..., None], np.array([0.85, 0.10, 0.85]), col)
        return np.clip(col, 0.0, 1.0).astype(np.float32)


# ---------------------------------------------------------------------------------------------------------------- the camera

def render(sc, cam_x, cam_y, cam_z, yaw, pitch, fov, width=1280, height=720, reach=None, near=1.0):
    """A height-field ray march (one ray a column, front to back, the highest drawn row kept): (height, width, 3) uint8.
    yaw: compass degrees (0 = +y, 90 = +x); pitch: degrees, negative looks down; fov: VERTICAL degrees, as the game's camera and the
    tour lists (R-132: it was taken as horizontal, so a 45 deg tour shot drew 1.6 times too wide at 16:10)."""
    reach = reach or (sc.n * sc.step / 2.0)
    col = sc.colours()
    sky_top, sky_low = np.array([0.55, 0.70, 0.88]), np.array([0.82, 0.88, 0.94])
    img = np.zeros((height, width, 3), np.float32)
    rows = np.arange(height)[:, None]
    f = (height / 2.0) / math.tan(math.radians(fov) / 2.0)
    horizon = height / 2.0 + f * math.tan(math.radians(pitch))   # y-shearing: pitch moves the horizon
    img[:] = sky_low + (sky_top - sky_low) * np.clip(1.0 - rows / max(horizon, 1.0), 0.0, 1.0)[..., None]
    a = math.radians(yaw)
    fwd = np.array([math.sin(a), math.cos(a)])
    right = np.array([math.cos(a), -math.sin(a)])
    u = (np.arange(width) - width / 2.0 + 0.5) / f          # per column: the ray's sideways slope
    dirx, diry = fwd[0] + right[0] * u, fwd[1] + right[1] * u
    ybuf = np.full(width, height, np.float64)               # the lowest screen row still free, per column
    d, dd = near, max(sc.step * 0.5, 0.25)
    cols = np.arange(width)
    fogc = np.array([0.80, 0.86, 0.92])
    while d < reach:
        px, py = cam_x + dirx * d, cam_y + diry * d          # d is the forward distance; the sample lies on the column's ray
        j = np.rint((px - sc.x0) / sc.step).astype(int)
        i = np.rint((py - sc.y0) / sc.step).astype(int)
        ok = (i >= 0) & (i < sc.n) & (j >= 0) & (j < sc.n)
        if not ok.any():
            break
        ii, jj = np.clip(i, 0, sc.n - 1), np.clip(j, 0, sc.n - 1)
        h = sc.top[ii, jj]
        ys = horizon - (h - cam_z) / d * f
        draw = ok & (ys < ybuf)
        if draw.any():
            fog = min(1.0, (d / reach) ** 1.5 * 0.85)
            c = col[ii[draw], jj[draw]] * (1 - fog) + fogc * fog
            y0 = np.clip(ys[draw], 0, height).astype(int)
            y1 = ybuf[draw].astype(int)
            for k, cc, a_, b_ in zip(cols[draw], c, y0, y1):
                if a_ < b_:
                    img[a_:b_, k] = cc
            ybuf[draw] = np.minimum(ybuf[draw], ys[draw])
        d += dd
        dd *= 1.004
    return (np.clip(img, 0, 1) * 255).astype(np.uint8)


def save(img, path):
    from PIL import Image
    os.makedirs(os.path.dirname(os.path.abspath(path)) or '.', exist_ok=True)
    Image.fromarray(img).save(path)


def shot(M, scene, x, y, yaw, pitch, fov, out, eye=40.0, z=None, size=(1280, 800), reach=2000.0, step=2.0, log=print, drape=None):
    import time
    t0 = time.time()
    if not all(math.isfinite(v) for v in (x, y, yaw, pitch, fov)):
        raise ValueError(f'camera not finite: ({x}, {y}) yaw {yaw} pitch {pitch} fov {fov}')
    sc = Scene(M, scene, x, y, reach=reach, step=step, log=log)
    if drape:
        sc.drape(drape)
    if z is None:
        g = sc.ground_at(x, y)
        w = sc.water[int(round((y - sc.y0) / sc.step)), int(round((x - sc.x0) / sc.step))]
        base = max(g, float(w)) if np.isfinite(w) else g
        z = base + eye
    img = render(sc, x, y, z, yaw, pitch, fov, size[0], size[1], reach=reach)
    save(img, out)
    dt = time.time() - t0
    log(f'preview: {out} -- camera ({x:.0f},{y:.0f},{z:.1f}) yaw {yaw:g} pitch {pitch:g} fov {fov:g}, {dt:.1f} s')
    return dict(sc.stats, out=out, z=z, seconds=dt)


# ---------------------------------------------------------------------------------------------------------------- tour lists

def read_spots(path):
    """A tour list (the pairs_*.tsv the game's pair: words read): prefix, name, x, y, height, yaw, pitch, fov, tab-separated.
    Height is g+N (N m over the ground or water under the camera), z=Z or a bare number (absolute). '#' lines and blank lines are
    skipped. Returns (spots, bad): spots as dicts, bad as (line number, text, reason) for rows that could not be read."""
    spots, bad, seen = [], [], {}
    for k, ln in enumerate(open(path, encoding='utf-8-sig'), 1):
        s = ln.rstrip('\r\n')
        if not s.strip() or s.lstrip().startswith('#'):
            continue
        c = s.split('\t')
        if len(c) < 8:
            bad.append((k, s, f'{len(c)} columns, want 8'))
            continue
        try:
            h = c[4].strip()
            if h.startswith('g+'):
                eye, z = float(h[2:]), None
            elif h.startswith('z='):
                eye, z = None, float(h[2:])
            else:
                eye, z = None, float(h)
            sp = dict(prefix=c[0], name=c[1].strip(), x=float(c[2]), y=float(c[3]), eye=eye, z=z, yaw=float(c[5]),
                      pitch=float(c[6]), fov=float(c[7]))
        except ValueError as e:
            bad.append((k, s, str(e)))
            continue
        # Two rows with one name would write one PNG over the other: the second gets _2.
        n = seen.get(sp['name'], 0) + 1
        seen[sp['name']] = n
        if n > 1:
            sp['name'] = f"{sp['name']}_{n}"
        sp['file'] = ''.join(ch if ch.isalnum() or ch in '-_.@' else '_' for ch in sp['name']) + '.png'
        spots.append(sp)
    return spots, bad


INDEX_COLS = ('name', 'x', 'y', 'z', 'yaw', 'pitch', 'fov', 'wet', 'rim', 'exposed', 'exposed_pct', 'holes', 'seconds', 'file')


def run_spots(M, scene, spots, outdir, eye=40.0, size=(1280, 800), reach=2000.0, step=2.0, sheet=True, log=print, drape=None):
    """One PNG per spot into outdir, an index.tsv (camera, wet / rim / exposed / hole sample counts per spot: the exposed share of
    the rim is the hanging-water figure to compare before and after a fix), and sheet.jpg (all shots labelled). A spot that fails
    is listed in the index with its error and the rest still run. Returns the index rows."""
    os.makedirs(outdir, exist_ok=True)
    rows = []
    for sp in spots:
        out = os.path.join(outdir, sp['file'])
        r = dict(name=sp['name'], x=sp['x'], y=sp['y'], yaw=sp['yaw'], pitch=sp['pitch'], fov=sp['fov'], file=sp['file'])
        try:
            st = shot(M, scene, sp['x'], sp['y'], sp['yaw'], sp['pitch'], sp['fov'], out,
                      eye=sp['eye'] if sp['eye'] is not None else eye, z=sp['z'], size=size, reach=reach, step=step, log=log, drape=drape)
            r.update(st)
            r['exposed_pct'] = 100.0 * st['exposed'] / st['rim'] if st['rim'] else 0.0
        except Exception as e:   # one bad spot (outside the world, a broken file) must not lose the others
            r['error'] = f'{type(e).__name__}: {e}'
            log(f"preview: {sp['name']} FAILED -- {r['error']}")
        rows.append(r)
    with open(os.path.join(outdir, 'index.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(f'# preview of {scene} in {M}: {len(rows)} spots; exposed_pct = exposed rim samples / rim samples (hanging water)\n')
        fh.write('\t'.join(INDEX_COLS + ('error',)) + '\n')
        for r in rows:
            vals = []
            for c in INDEX_COLS:
                v = r.get(c, '')
                vals.append(f'{v:.2f}' if isinstance(v, float) else str(v))
            fh.write('\t'.join(vals + [r.get('error', '')]) + '\n')
    done = [os.path.join(outdir, r['file']) for r in rows if 'error' not in r]
    if sheet and done:
        import importlib.util   # (python -I puts no script folder on the path: load the sibling by its file)
        spec = importlib.util.spec_from_file_location('preview_contact', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'contact.py'))
        contact = importlib.util.module_from_spec(spec); spec.loader.exec_module(contact)
        contact.sheet(done, os.path.join(outdir, 'sheet.jpg'),
                   labels=[f"{r['name']}  exposed {r['exposed']} ({r['exposed_pct']:.1f} % of rim)" for r in rows if 'error' not in r])
    failed = sum('error' in r for r in rows)
    log(f'preview: {len(rows) - failed} of {len(rows)} spots drawn into {outdir} (index.tsv{", sheet.jpg" if sheet and done else ""})')
    return rows


def read_drape(path):
    """A drape bounds TSV (header with map_x0, map_y0, map_x1, map_y1, file): [(png, x0, y0, x1, y1)], the largest tile first so
    smaller (finer, later) tiles land on top."""
    base = os.path.dirname(os.path.abspath(path))
    with open(path, encoding='utf-8') as fh:
        lines = [l.rstrip('\r\n').split('\t') for l in fh if l.strip() and not l.startswith('#')]
    hd = {k: i for i, k in enumerate(lines[0])}
    out = []
    for r in lines[1:]:
        x0, y0, x1, y1 = (float(r[hd[k]]) for k in ('map_x0', 'map_y0', 'map_x1', 'map_y1'))
        out.append((os.path.join(base, r[hd['file']]), x0, y0, x1, y1))
    return sorted(out, key=lambda t: -(t[3] - t[1]) * (t[4] - t[2]))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module'); ap.add_argument('scene')
    ap.add_argument('--at', help='X,Y (scene m)'); ap.add_argument('--eye', type=float, default=40.0); ap.add_argument('--z', type=float)
    ap.add_argument('--yaw', type=float, default=0.0); ap.add_argument('--pitch', type=float, default=-20.0); ap.add_argument('--fov', type=float, default=65.0)
    ap.add_argument('--size', default='1280x800'); ap.add_argument('--reach', type=float, default=2000.0); ap.add_argument('--step', type=float, default=2.0)
    ap.add_argument('--spots', help='a tour list (pairs_*.tsv): one PNG per row into --out (a folder)')
    ap.add_argument('--only', default='', help='with --spots: only these spot names (comma-separated)')
    ap.add_argument('--no-sheet', action='store_true', help='with --spots: no sheet.jpg')
    ap.add_argument('--drape', help='a bounds TSV (name, map_x0, map_y0, map_x1, map_y1, file; files beside it): top-down images painted '
                    'on the dry ground, north up, largest first')
    ap.add_argument('--out', required=True)
    a = ap.parse_args()
    size = tuple(int(v) for v in a.size.lower().split('x'))
    drape = read_drape(a.drape) if a.drape else None
    if a.spots:
        spots, bad = read_spots(a.spots)
        for k, s, why in bad:
            print(f'preview: {a.spots} line {k} skipped ({why}): {s[:80]}')
        if a.only:
            want = set(a.only.split(','))
            spots = [s for s in spots if s['name'] in want]
        if not spots:
            print('preview: no spots to draw'); sys.exit(2)
        rows = run_spots(a.module, a.scene, spots, a.out, eye=a.eye, size=size, reach=a.reach, step=a.step, sheet=not a.no_sheet, drape=drape)
        sys.exit(1 if any('error' in r for r in rows) else 0)
    x, y = (float(v) for v in a.at.split(','))
    shot(a.module, a.scene, x, y, a.yaw, a.pitch, a.fov, a.out, eye=a.eye, z=a.z, size=size, reach=a.reach, step=a.step, drape=drape)


if __name__ == '__main__':
    main()
