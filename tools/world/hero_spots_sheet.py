r"""Plan sheet for the hero spots (R-121, tools/design/HERO_SPOTS.md): a top-down picture of a stretch of a built world with the roads,
the land use, the water and the spots, so a spot is placed by eye on the real ground (no game, a few seconds).

  python -I tools/world/hero_spots_sheet.py <module dir> <scene> --at X,Y --radius 3500 --px 4 --out sheet.png
        [--landuse <land growth run dir>] [--spots hero_spots_<scene>.tsv] [--paths <land_growth_paths.json>] [--grid 500]

Everything in map metres, north up (+y is up the picture). Layers: hillshade of the fine heights, water (the field and the ribbons, as
the world preview reads them), the land-growth land use when given (R-122: wood, managed wood, arable, pasture, meadow, rough),
the native road graph (tiers 1-3, paved or not), the land-growth paths when given (window metres: the run's origin is added), and the
spots as numbered rings. The ring is the spot, the thin line is the road point it is snapped to.
"""
import argparse
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), 'preview'))
import preview as pv   # noqa: E402  (Scene: heights, water field, ribbons)

CLASS_COLOURS = {   # land growth classes (land_growth_landuse.json)
    'untouched': (70, 96, 52), 'wood': (46, 78, 44), 'rough': (150, 138, 96), 'garden': (120, 150, 70), 'arable': (214, 192, 96),
    'pasture': (146, 176, 96), 'meadow': (170, 190, 110), 'managed_wood': (74, 110, 60), 'scrub': (104, 120, 70), 'water': (60, 110, 160),
    'own_ground': (150, 150, 146)}
TIER_STYLE = {1: ((200, 40, 30), 3), 2: ((230, 120, 40), 2), 3: ((240, 190, 120), 2)}


def read_roads(path):
    """[(tier, kind, [(x, y)...])] from native_road_graph_<scene>.tsv (map metres)."""
    out = []
    for ln in open(path, encoding='utf-8'):
        p = ln.rstrip('\n').split('\t')
        if len(p) < 8 or not p[1].startswith('T'):
            continue
        pts = [tuple(float(v) for v in q.split(',')) for q in p[7].split()]
        out.append((int(p[1][1:]), p[3], pts))
    return out


def read_spots(path):
    """The spots of hero_spots_<scene>.tsv (hero_spots.read_spots) as the sheet's rows."""
    if not path:
        return []
    import hero_spots as hs
    return hs.read_spots(path)


def font(size):
    for name in ('arial.ttf', 'DejaVuSans.ttf'):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


FEATURE_GLYPH = {'shrine': ('S', (255, 255, 255)), 'gallows': ('G', (255, 80, 80)), 'boundary_stone': ('B', (230, 230, 120)), 'mill': ('M', (120, 220, 255)),
                 'farmstead': ('F', (255, 200, 120)), 'bridge': ('=', (255, 255, 255)), 'ford': ('~', (140, 230, 255)), 'inn': ('I', (255, 150, 220))}


def draw_sheet(M, scene, cx, cy, radius, px, landuse=None, spots=(), paths=None, grid=500.0, features=None):
    n = int(2 * radius * px)
    # one square box sampled at one sample a pixel (1 / px m)
    sc = pv.Scene(M, scene, cx, cy, reach=radius, step=1.0 / px, log=lambda *a: None)
    col = sc.colours()                               # (n, n, 3) in [iy, ix], iy up = +y
    img = Image.fromarray((np.flipud(col) * 255).astype(np.uint8)).resize((n, n), Image.BILINEAR)
    if landuse:
        meta = json.load(open(os.path.join(landuse, 'land_growth_landuse.json')))
        lu = np.load(os.path.join(landuse, 'land_growth_landuse.npy'))
        sp, (ox, oy) = meta['sp'], meta['origin']
        names = meta['classes']
        xs = cx - radius + (np.arange(n) + 0.5) / px
        ys = cy - radius + (np.arange(n) + 0.5) / px
        ix = np.clip(((xs - ox) / sp).astype(int), 0, lu.shape[1] - 1)
        iy = np.clip(((ys - oy) / sp).astype(int), 0, lu.shape[0] - 1)
        cls = lu[np.ix_(iy, ix)]                     # [iy, ix]
        tint = np.zeros((n, n, 3), np.float32)
        have = np.zeros((n, n), bool)
        for i, nm in enumerate(names):
            m = cls == i
            if m.any() and nm in CLASS_COLOURS:
                tint[m] = CLASS_COLOURS[nm]
                have |= m
        base = np.asarray(img, np.float32)
        shade = (base.mean(axis=2, keepdims=True) / 140.0).clip(0.55, 1.35)
        out = np.where(have[..., None], tint[::-1] * shade, base)
        img = Image.fromarray(out.clip(0, 255).astype(np.uint8))
    d = ImageDraw.Draw(img, 'RGBA')

    def P(x, y):
        return ((x - (cx - radius)) * px, (radius * 2 - (y - (cy - radius))) * px - 0)

    if grid:
        g0x = math.ceil((cx - radius) / grid) * grid
        g0y = math.ceil((cy - radius) / grid) * grid
        f = font(14)
        x = g0x
        while x < cx + radius:
            d.line([P(x, cy - radius), P(x, cy + radius)], fill=(255, 255, 255, 40), width=1)
            d.text((P(x, cy - radius)[0] + 3, 3), f'{x - cx:+.0f}', fill=(255, 255, 255, 160), font=f)
            x += grid
        y = g0y
        while y < cy + radius:
            d.line([P(cx - radius, y), P(cx + radius, y)], fill=(255, 255, 255, 40), width=1)
            d.text((3, P(cx - radius, y)[1] + 2), f'{y - cy:+.0f}', fill=(255, 255, 255, 160), font=f)
            y += grid
    if paths:
        origin = paths['origin']
        for p in paths['paths']:
            c = (255, 255, 255, 120) if p['rank'] <= 2 else (255, 240, 200, 170)
            w = 1 if p['rank'] <= 2 else 2
            pts = [P(a + origin[0], b + origin[1]) for a, b in p['pts']]
            if any(-50 < q[0] < n + 50 and -50 < q[1] < n + 50 for q in pts):
                d.line(pts, fill=c, width=w)
    for tier, kind, pts in read_roads(os.path.join(M, f'native_road_graph_{scene}.tsv')):
        c, w = TIER_STYLE.get(tier, ((170, 120, 80), 2))
        q = [P(a, b) for a, b in pts]
        if any(-50 < u[0] < n + 50 and -50 < u[1] < n + 50 for u in q):
            d.line(q, fill=c + (255,), width=max(1, int(round(w * min(1.0, px * 2)))))
    if features:
        fo = font(15)
        for ft in features['features']:
            g = FEATURE_GLYPH.get(ft['kind'])
            if not g:
                continue
            x, y = P(ft['x'] + features['origin'][0], ft['y'] + features['origin'][1])
            if 0 <= x < n and 0 <= y < n:
                d.rectangle([x - 8, y - 8, x + 8, y + 8], fill=(0, 0, 0, 150))
                d.text((x - 5, y - 9), g[0], fill=g[1] + (255,), font=fo)
    f = font(18)
    import hero_spots as hs
    for s in spots:
        for prefab, mx, my, yaw, _, _ in hs.layout(s):          # the kit's footprints
            d.polygon([P(u, v) for u, v in hs.footprint(prefab, mx, my, yaw)], fill=(255, 60, 40, 150), outline=(255, 255, 255, 220))
        x, y = P(s.x, s.y)
        d.ellipse([x - 10, y - 10, x + 10, y + 10], outline=(255, 255, 0, 255), width=3)
        d.text((x + 12, y - 28), f'{s.id} {s.kind}', fill=(255, 255, 255, 255), font=f, stroke_width=2, stroke_fill=(0, 0, 0, 255))
    return img, sc, P


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--at', required=True)
    ap.add_argument('--radius', type=float, default=3500.0)
    ap.add_argument('--px', type=float, default=0.5, help='pixels a metre (0.5 = 2 m a pixel)')
    ap.add_argument('--out', required=True)
    ap.add_argument('--landuse', help='land growth run dir (land_growth_landuse.json/.npy)')
    ap.add_argument('--paths', help='land_growth_paths.json (window metres)')
    ap.add_argument('--origin', default='11396,16280', help='window origin, map metres, for --paths')
    ap.add_argument('--features', help='land_growth.json (shrines, gallows, stones, mills, farmsteads, fords: window metres)')
    ap.add_argument('--spots')
    ap.add_argument('--grid', type=float, default=500.0)
    a = ap.parse_args()
    cx, cy = (float(v) for v in a.at.split(','))
    paths = None
    if a.paths:
        ox, oy = (float(v) for v in a.origin.split(','))
        paths = dict(origin=(ox, oy), paths=json.load(open(a.paths)))
    feats = None
    if a.features:
        ox, oy = (float(v) for v in a.origin.split(','))
        feats = dict(origin=(ox, oy), features=json.load(open(a.features))['features'])
    img, _, _ = draw_sheet(a.module, a.scene, cx, cy, a.radius, a.px, a.landuse, read_spots(a.spots), paths, a.grid, feats)
    img.save(a.out)
    print(f'hero sheet: {img.size[0]} x {img.size[1]} -> {a.out}')


if __name__ == '__main__':
    main()
