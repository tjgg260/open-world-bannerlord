"""R-122 previews of a land-growth run (land_growth.py): a map-sheet overview of the window and close-ups at 2 m a pixel with
strip fields, hedges, tree crowns, farm buildings and the worn paths at their widths. Pictures for review only: the builder
reads the land_growth tables, never these."""
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFont

LU = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']
COL = {'untouched': (196, 188, 146), 'wood': (88, 112, 70), 'rough': (176, 180, 122), 'garden': (176, 150, 102),
       'arable': (214, 190, 128), 'pasture': (168, 184, 116), 'meadow': (150, 180, 138), 'managed_wood': (116, 138, 84),
       'scrub': (160, 152, 106), 'water': (122, 156, 168), 'own_ground': (158, 146, 132)}
CROPS = [(212, 180, 92), (196, 196, 112), (184, 172, 122)]    # winter corn, spring corn, grazed fallow (the three fields)
PLOUGHED = (168, 138, 98)
PATH_W = {1: 1.5, 2: 3.0, 3: 4.5, 4: 6.0}                      # m: footpath, track, lane, road
PATH_C = {1: (172, 148, 108), 2: (150, 118, 80), 3: (132, 100, 64), 4: (112, 84, 54)}
TRUNK_W = {1: 7.0, 2: 6.0, 3: 5.0}


def _font(size, bold=False):
    for f in (('georgiab.ttf' if bold else 'georgia.ttf'), 'segoeui.ttf'):
        try:
            return ImageFont.truetype(os.path.join(os.environ.get('WINDIR', r'C:\Windows'), 'Fonts', f), size)
        except OSError:
            pass
    return ImageFont.load_default()


def _h(*a):
    """A small stable hash in [0, 1) of integers (numpy arrays welcome)."""
    v = np.uint64(1469598103934665603)
    with np.errstate(over='ignore'):
        for x in a:
            v = (v ^ np.asarray(x, np.int64).astype(np.uint64)) * np.uint64(1099511628211)
            v = v ^ (v >> np.uint64(29))
    return (v % np.uint64(1 << 24)).astype(np.float64) / float(1 << 24)


def _bilinear(A, fi, fj):
    n0, n1 = A.shape
    fi = np.clip(fi, 0, n0 - 1.001); fj = np.clip(fj, 0, n1 - 1.001)
    i0, j0 = fi.astype(int), fj.astype(int)
    di, dj = fi - i0, fj - j0
    return (A[i0, j0] * (1 - di) * (1 - dj) + A[i0 + 1, j0] * di * (1 - dj) + A[i0, j0 + 1] * (1 - di) * dj + A[i0 + 1, j0 + 1] * di * dj)


def _value_noise(X, Y, cell, seed):
    gi, gj = np.floor(Y / cell), np.floor(X / cell)
    fy, fx = Y / cell - gi, X / cell - gj
    fy, fx = fy * fy * (3 - 2 * fy), fx * fx * (3 - 2 * fx)
    a, b = _h(gi, gj, seed), _h(gi, gj + 1, seed)
    c, d = _h(gi + 1, gj, seed), _h(gi + 1, gj + 1, seed)
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def chaikin(pts, it=3):
    p = np.asarray(pts, np.float64)
    for _ in range(it):
        if len(p) < 3:
            break
        q = 0.75 * p[:-1] + 0.25 * p[1:]
        r = 0.25 * p[:-1] + 0.75 * p[1:]
        p = np.vstack([p[:1], np.column_stack([q, r]).reshape(-1, 2), p[-1:]])
    return p


class View:
    """Pixel grid over window metres (x0, y0)-(x1, y1) at px_m a pixel, north up."""

    def __init__(self, x0, y0, x1, y1, px_m):
        self.x0, self.y0, self.x1, self.y1, self.m = x0, y0, x1, y1, px_m
        self.w, self.h = int(round((x1 - x0) / px_m)), int(round((y1 - y0) / px_m))
        c = np.arange(self.w); r = np.arange(self.h)
        self.X = x0 + (c[None, :] + 0.5) * px_m + np.zeros((self.h, 1))
        self.Y = y1 - (r[:, None] + 0.5) * px_m + np.zeros((1, self.w))

    def px(self, x, y):
        return (x - self.x0) / self.m, (self.y1 - y) / self.m


def land_classes(world, st, v, wobble=0.18):
    """Land-use class per pixel: each class's indicator sampled bilinearly from the 12.7 m cells, wobbled by low noise, argmax.
    Smooth, organic edges instead of the cell staircase."""
    sp = world['sp']
    fi, fj = v.Y / sp, v.X / sp
    best = np.full(v.X.shape, -1.0)
    cls = np.zeros(v.X.shape, np.int8)
    lu = st['lu']
    present = np.unique(lu[max(0, int(v.y0 / sp) - 2):int(v.y1 / sp) + 3, max(0, int(v.x0 / sp) - 2):int(v.x1 / sp) + 3])
    for k in present:
        val = _bilinear((lu == k).astype(np.float32), fi, fj)
        if LU[k] not in ('water', 'own_ground'):
            val = val + wobble * (_value_noise(v.X, v.Y, 45.0, 11 + int(k)) - 0.5)
        m = val > best
        best[m] = val[m]; cls[m] = k
    return cls


def hillshade(world, v):
    sp = world['sp']
    Hs = _bilinear(world['H'], v.Y / sp, v.X / sp)
    gy, gx = np.gradient(Hs, v.m)
    gy = -gy                                    # rows run south
    nx, ny, nz = -gx, -gy, np.ones_like(gx)
    n = np.sqrt(nx * nx + ny * ny + nz * nz)
    lx, ly, lz = -0.5, 0.5, 0.7                 # light from the north-west
    ll = math.sqrt(lx * lx + ly * ly + lz * lz)
    return np.clip((nx * lx + ny * ly + nz * lz) / (n * ll), 0, 1), Hs


def furlongs(world, st):
    """The run's furlong table (land_growth_fields.table), computed once per state."""
    if 'furlongs' not in st:
        import land_growth_fields as lgf
        st['furlongs'] = lgf.table(world['H'], world['sp'], st['lu'], st['lab'], st['seeds'])
    return st['furlongs']


def strip_fields(world, st, v):
    """Open-field strips (land_growth_fields, the same table the ground painter reads): the furlongs that are fields, strips
    11-19 m wide along the contour in the owner's great field (winter corn / spring corn / fallow), a tone per strip, balks."""
    import land_growth_fields as lgf
    tab = furlongs(world, st)
    fi, fj = lgf.furlong_of(v.X, v.Y)
    idx = lgf.lookup(tab, fi, fj)
    field = lgf.field_mask(tab, idx)
    sid, frac, crop, ploughed, balk = lgf.strips(v.X, v.Y, tab, idx, fi, fj)
    base = np.array(CROPS, np.float64)[crop]
    tone = 0.92 + 0.14 * lgf.hsh(fi, fj, sid)[..., None]
    rgb = np.where(ploughed[..., None], np.array(PLOUGHED, np.float64), base) * tone
    rgb = np.where(balk[..., None], rgb * 0.86, rgb)
    return rgb, field, (fi, fj)


def base_image(world, st, v, fine=True):
    cls = land_classes(world, st, v)
    shade, Hs = hillshade(world, v)
    rgb = np.zeros(cls.shape + (3,))
    for k, name in enumerate(LU):
        rgb[cls == k] = COL[name]
    tex = _value_noise(v.X, v.Y, 9.0 if fine else 30.0, 3)[..., None]
    rgb *= 0.94 + 0.12 * tex
    srgb, field, fid = strip_fields(world, st, v)
    gy_, gx_ = np.gradient(Hs, v.m)
    field = field & (np.degrees(np.arctan(np.hypot(gx_, gy_))) <= 8.0)   # as land_growth_build.FIELD_MAX_SLOPE: no strips on steep pixels
    # whole furlongs (decided once per furlong in the table): a field furlong is all strips over grazing, rough and scrub; the
    # arable pixels of a furlong that is not a field go to pasture -- field edges follow the furlongs, a patchwork
    ar = cls == LU.index('arable')
    soft = np.isin(cls, [LU.index('pasture'), LU.index('rough'), LU.index('scrub'), LU.index('meadow')])
    ar_new = field & (ar | soft)
    verge = head = trod = None
    if world.get('verges'):
        # hero spots (window metres): a grass verge round each anchor and a headland where the strips end, as the painter
        import land_growth_fields as lgf
        verge, head, trod = lgf.verges(v.X, v.Y, world['verges'])
        own = np.isin(cls, [LU.index('own_ground'), LU.index('water')])
        head &= ar_new & ~own
        verge &= ~own
        ar_new = ar_new & ~(verge | head)
        field = field & ~(verge | head)
    cls = np.where(ar & ~field, LU.index('pasture'), np.where(ar_new, LU.index('arable'), cls)).astype(np.int8)
    rgb[cls == LU.index('pasture')] = COL['pasture']
    rgb = np.where(ar_new[..., None], srgb, rgb)
    if verge is not None:
        rgb[verge] = COL['pasture']
        rgb[verge & trod] = 0.6 * np.array(COL['pasture'], np.float64) + 0.4 * np.array(PLOUGHED, np.float64)
        rgb[head] = COL['meadow']
    if world.get('hero_yards'):
        import land_growth_fields as lgf
        hy = lgf.discs(v.X, v.Y, world['hero_yards']) & ~np.isin(cls, [LU.index('own_ground'), LU.index('water')])
        rgb[hy] = COL['pasture']
    water = cls == LU.index('water')
    rgb *= np.where(water, 1.0, 0.72 + 0.4 * shade)[..., None]
    return np.clip(rgb, 0, 255).astype(np.uint8), cls, fid


def _poly(dr, v, cx, cy, w, h, ang_deg, fill, outline=None):
    a = math.radians(ang_deg)
    ca, sa = math.cos(a), math.sin(a)
    pts = []
    for ux, uy in ((-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2)):
        x, y = cx + ux * ca - uy * sa, cy + ux * sa + uy * ca
        pts.append(v.px(x, y))
    dr.polygon(pts, fill=fill, outline=outline)


def _lines(dr, v, pts, width_m, col, min_px=1):
    p = [v.px(x, y) for x, y in pts]
    dr.line(p, fill=col, width=max(min_px, int(round(width_m / v.m))), joint='curve')


def draw_view(world, st, pw, feats, v, path, title=None, fine=True, legend=True, drape=False):
    """drape: the ground only (land, strips, hedges, paths), for faster-builds-2's 3D preview: no crowns, marks or words."""
    img, cls, fid = base_image(world, st, v, fine)
    im = Image.fromarray(img)
    dr = ImageDraw.Draw(im, 'RGBA')
    rng = np.random.default_rng(5)
    if fine:
        # hedges (north-west culture, open fields): not round the strips, but along the lanes, on the parish boundaries
        # through farmland and round the closes (gardens, paddocks); broken, a bush every ~2.5 m
        no_hedge = np.isin(cls, [LU.index('own_ground'), LU.index('water')])

        def bushes(px_pts):
            for x, y in px_pts:
                xi, yi = int(x), int(y)
                if not (0 <= xi < v.w and 0 <= yi < v.h) or no_hedge[yi, xi]:
                    continue        # never in a native settlement's own ground (the user: keep them native) nor in water
                if rng.random() < 0.8:
                    r = (1.3 + rng.random() * 1.2) / v.m * 1.6
                    dr.ellipse([x - r, y - r, x + r, y + r], fill=(64, 86, 46, 255))
        step = 2.5
        for c in pw['chains']:
            if c['rank'] < 3:
                continue
            p = chaikin(c['pts'])
            for side in (-1, 1):
                off = PATH_W[c['rank']] / 2 + 2.5
                seg = np.diff(p, axis=0)
                ln = np.hypot(seg[:, 0], seg[:, 1])
                for (x0, y0), (dx, dy), L_ in zip(p[:-1], seg, ln):
                    if L_ < 1e-6:
                        continue
                    nx, ny = -dy / L_ * side * off, dx / L_ * side * off
                    for t in np.arange(0, L_, step):
                        bushes([v.px(x0 + dx * t / L_ + nx, y0 + dy * t / L_ + ny)])
        sp = world['sp']
        lab = st['lab']
        own = lab[np.clip((v.Y / sp).astype(int), 0, lab.shape[0] - 1), np.clip((v.X / sp).astype(int), 0, lab.shape[1] - 1)]
        farm = np.isin(cls, [LU.index('arable'), LU.index('pasture'), LU.index('meadow')])
        bnd = farm & ((np.roll(own, 1, 0) != own) | (np.roll(own, 1, 1) != own))
        gard = cls == LU.index('garden')
        fence = gard & ~(np.roll(gard, 1, 0) & np.roll(gard, -1, 0) & np.roll(gard, 1, 1) & np.roll(gard, -1, 1)) & ~no_hedge
        hy, hx = np.nonzero(bnd)
        keep = (_h(hy // max(1, int(step / v.m)), hx // max(1, int(step / v.m)), 13) < 0.5)
        bushes(zip(hx[keep] + 0.5, hy[keep] + 0.5))
        img_a = np.asarray(im).copy()            # garden closes: wattle fences, a thin brown line
        img_a[fence] = (120, 92, 58)
        im.paste(Image.fromarray(img_a))
        # tree crowns: wood dense, managed wood (coppice) smaller, scrub sparse
        dens = {LU.index('wood'): (0.012, 4.5), LU.index('managed_wood'): (0.009, 3.2), LU.index('scrub'): (0.002, 2.5),
                LU.index('garden'): (0.002, 3.0)}
        for k_, (d, rm) in (dens.items() if not drape else ()):
            ys, xs = np.nonzero(cls == k_)
            if not len(ys):
                continue
            n = int(len(ys) * d * v.m * v.m)
            pick = rng.choice(len(ys), size=min(n, len(ys)), replace=False)
            for q in pick:
                x, y = xs[q] + rng.random(), ys[q] + rng.random()
                r = (rm * (0.7 + 0.6 * rng.random())) / v.m
                g = 0.8 + 0.3 * rng.random()
                dr.ellipse([x - r + 1, y - r + 1, x + r + 1, y + r + 1], fill=(40, 50, 30, 110))
                dr.ellipse([x - r, y - r, x + r, y + r], fill=(int(70 * g), int(98 * g), int(52 * g), 255))
    # paths: the worn network, smoothed, at their widths (thinner first), then the trunk roads
    for c in sorted(pw['chains'], key=lambda c: c['rank']):
        p = chaikin(c['pts'])
        _lines(dr, v, p, PATH_W[c['rank']] * (1.0 if fine else 2.2), PATH_C[c['rank']] + (255,))
    for r in world['roads']:
        _lines(dr, v, chaikin(r['pts'], 2), TRUNK_W.get(r['tier'], 5.0) * (1.0 if fine else 2.0), (98, 70, 44, 255), 2)
    fn = _font(max(11, int(13 if not fine else 15)))
    fb = _font(max(12, int(15 if not fine else 18)), True)
    # features
    for f in (feats if not drape else ()):
        x, y = v.px(f['x'], f['y'])
        if not (0 <= x < v.w and 0 <= y < v.h):
            continue
        k = f['kind']
        s_ = max(3.0, 6.0 / v.m) if fine else 3.5
        if k == 'farmstead':
            if fine:
                a = f.get('facing', 0)
                _poly(dr, v, f['x'], f['y'], 34, 28, a, None, (120, 96, 60, 255))              # the yard's fence
                _poly(dr, v, f['x'] - 6, f['y'] + 5, 15, 7, a, (118, 92, 70, 255), (60, 44, 30, 255))   # house
                _poly(dr, v, f['x'] + 8, f['y'] - 4, 11, 7, a + 90, (136, 108, 78, 255), (60, 44, 30, 255))  # barn
                dr.text((x + 22 / v.m, y - 8), 'farmstead', fill=(70, 30, 10, 255), font=fn)
            else:
                dr.rectangle([x - 3, y - 3, x + 3, y + 3], fill=(150, 60, 40, 255), outline=(40, 20, 10, 255))
        elif k == 'mill':
            if fine:
                dr.text((x + s_ + 4, y - 8), 'mill', fill=(30, 30, 80, 255), font=fn)
            dr.ellipse([x - s_, y - s_, x + s_, y + s_], fill=(240, 236, 220, 255), outline=(40, 40, 90, 255), width=2)
            dr.line([x - s_, y, x + s_, y], fill=(40, 40, 90, 255), width=2); dr.line([x, y - s_, x, y + s_], fill=(40, 40, 90, 255), width=2)
        elif k == 'ford':
            dr.ellipse([x - s_, y - s_ * 0.6, x + s_, y + s_ * 0.6], fill=(200, 196, 170, 255), outline=(60, 110, 150, 255), width=2)
        elif k == 'bridge':
            dr.rectangle([x - s_, y - s_ * 0.45, x + s_, y + s_ * 0.45], fill=(90, 80, 70, 255))
        elif k == 'shrine':
            dr.line([x, y - s_ * 1.2, x, y + s_ * 1.2], fill=(120, 20, 20, 255), width=2); dr.line([x - s_ * 0.6, y - s_ * 0.4, x + s_ * 0.6, y - s_ * 0.4], fill=(120, 20, 20, 255), width=2)
        elif k == 'inn':
            dr.rectangle([x - s_, y - s_, x + s_, y + s_], fill=(170, 40, 30, 255), outline=(40, 10, 10, 255))
            dr.text((x + s_ + 3, y - 7), 'inn', fill=(60, 20, 10, 255), font=fn)
        elif k == 'gallows':
            dr.line([x, y + s_, x, y - s_], fill=(20, 20, 20, 255), width=2); dr.line([x, y - s_, x + s_, y - s_], fill=(20, 20, 20, 255), width=2)
        elif k == 'boundary_stone':
            dr.ellipse([x - 2, y - 2, x + 2, y + 2], fill=(235, 235, 225, 255), outline=(60, 60, 60, 255))
    # settlements: the native ones (unchanged: their own ground stays as the game has it), the hamlets the run founded
    live_h = [s for s in st['seeds'] if s['alive']]
    for s in (st['seeds'] if not drape else ()):
        if not s['alive'] and any(math.hypot(o['x'] - s['x'], o['y'] - s['y']) < 250 for o in live_h):
            continue        # a deserted site settled again: draw the living hamlet only
        x, y = v.px(s['x'], s['y'])
        if not (-20 <= x < v.w + 20 and -20 <= y < v.h + 20):
            continue
        if s['kind'] == 'hamlet':
            if fine:
                for q in range(5):
                    a = q * 72 + 20 * _h(q, 3)
                    hx_, hy_ = s['x'] + 26 * math.cos(math.radians(a)), s['y'] + 26 * math.sin(math.radians(a))
                    _poly(dr, v, hx_, hy_, 13, 7, a + 90, (118, 92, 70, 255) if s['alive'] else (130, 125, 115, 160), (60, 44, 30, 255))
            else:
                r = 4
                dr.ellipse([x - r, y - r, x + r, y + r], fill=(220, 160, 40, 255) if s['alive'] else (140, 130, 110, 255), outline=(50, 30, 10, 255))
            if fine:
                dr.text((x + 34 / v.m, y - 8), ('hamlet' if s['alive'] else 'deserted hamlet') + f" (yr {s['born'] * 25})", fill=(50, 30, 10, 255), font=fn)
        else:
            r = {'town': 9, 'castle': 7, 'village': 6, 'port': 5}.get(s['kind'], 5)
            dr.ellipse([x - r, y - r, x + r, y + r], fill=(250, 246, 232, 255), outline=(40, 30, 20, 255), width=2)
            if fine or s['kind'] in ('town', 'castle'):
                dr.text((x + r + 3, y - 9), s['id'], fill=(40, 30, 20, 255), font=fb if s['kind'] == 'town' else fn)
    if title:
        dr.rectangle([0, 0, v.w, 30], fill=(244, 236, 214, 230))
        dr.text((8, 5), title, fill=(40, 30, 20, 255), font=fb)
    if legend:
        _legend(dr, v, fn, fine)
    if drape:
        # water transparent: the land-use grid's 12.7 m water runs 1-2 cells wide of the water field's (faster-builds-2,
        # 11-21: 41 % of the drape's water on dry ground); the preview draws its own water from the field
        im = im.convert('RGBA')
        im.putalpha(Image.fromarray(np.where(cls == LU.index('water'), 0, 255).astype(np.uint8)))
    im.save(path, quality=90) if path.lower().endswith('.jpg') else im.save(path)
    return im


def _legend(dr, v, fn, fine):
    items = [('arable strips (3 fields)', CROPS[0]), ('pasture', COL['pasture']), ('wet meadow', COL['meadow']),
             ('managed wood', COL['managed_wood']), ('wood', COL['wood']), ('common grazing / heath', COL['rough']),
             ('native settlement ground', COL['own_ground'])]
    pts = [('footpath', 1), ('track', 2), ('lane', 3), ('road', 4)]
    x0, y0 = v.w - 214, v.h - 18 * (len(items) + len(pts) + 1) - 12
    dr.rectangle([x0 - 8, y0 - 8, v.w - 4, v.h - 4], fill=(244, 236, 214, 225), outline=(90, 70, 50, 255))
    y = y0
    for name, c in items:
        dr.rectangle([x0, y + 3, x0 + 16, y + 13], fill=tuple(c) + (255,)); dr.text((x0 + 22, y), name, fill=(40, 30, 20, 255), font=fn); y += 18
    for name, r in pts:
        dr.line([x0, y + 8, x0 + 16, y + 8], fill=PATH_C[r] + (255,), width=r + 1); dr.text((x0 + 22, y), name, fill=(40, 30, 20, 255), font=fn); y += 18
    dr.line([x0, y + 8, x0 + 16, y + 8], fill=(98, 70, 44, 255), width=5); dr.text((x0 + 22, y), "today's trunk roads", fill=(40, 30, 20, 255), font=fn)


def overview(world, st, pw, feats, path, px_m=None):
    n0, n1 = world['H'].shape
    sp = world['sp']
    v = View(0, 0, (n1 - 1) * sp, (n0 - 1) * sp, px_m or sp * 0.66)
    return draw_view(world, st, pw, feats, v, path, title='R-122 land growth, 300 years: Sargot window (rm89), 9.8 km', fine=False)


def closeup(world, st, pw, feats, cx, cy, half, path, title=None, px_m=2.0, drape=False):
    v = View(cx - half, cy - half, cx + half, cy + half, px_m)
    return draw_view(world, st, pw, feats, v, path, title=None if drape else title, fine=True, legend=not drape, drape=drape)
