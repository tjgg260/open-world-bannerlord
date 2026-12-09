"""R-122: a land run as a map in plain words (review only, never read by the builder).
    python -I land_growth_sheet.py <run dir> <heights npz (H)> <road graph TSV> <cx0> <cy0> <out.png> [x0 y0 x1 y1] [title]"""
import json
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth as lg   # noqa: E402

COL = {'untouched': (190, 186, 150), 'wood': (92, 122, 74), 'rough': (184, 186, 138), 'garden': (196, 150, 120), 'arable': (226, 206, 140), 'pasture': (174, 200, 128),
       'meadow': (150, 192, 150), 'managed_wood': (124, 152, 92), 'scrub': (158, 150, 112), 'water': (120, 160, 190), 'own_ground': (170, 160, 150)}
CROP = {1: (164, 110, 150), 2: (150, 160, 90), 3: (150, 180, 200), 4: (150, 200, 120), 5: (200, 170, 90)}
MARK = {'farmstead': ((176, 60, 40), 'farm'), 'cottage': ((214, 120, 80), 'cottage'), 'deserted': ((90, 90, 90), 'left in the hard century'), 'inn': ((40, 60, 170), 'inn'),
        'alehouse': ((90, 120, 220), 'alehouse'), 'mill': ((0, 120, 130), 'watermill'), 'windmill': ((0, 160, 160), 'windmill'), 'smithy': ((20, 20, 20), 'smithy'),
        'cross': ((150, 0, 150), 'cross where someone died'), 'lurk': ((120, 30, 120), None)}


def font(size):
    for f in ('georgia.ttf', 'segoeui.ttf'):
        try:
            return ImageFont.truetype(os.path.join(os.environ.get('WINDIR', r'C:\Windows'), 'Fonts', f), size)
        except OSError:
            pass
    return ImageFont.load_default()


def main():
    run, hz, graph, cx0, cy0, out = sys.argv[1:7]
    cx0, cy0 = float(cx0), float(cy0)
    d = json.load(open(os.path.join(run, 'land_growth.json')))
    lu = np.load(os.path.join(run, 'land_growth_landuse.npy'))
    crop = np.load(os.path.join(run, 'land_growth_crop.npy')) if os.path.exists(os.path.join(run, 'land_growth_crop.npy')) else np.zeros_like(lu)
    sp = float(json.load(open(os.path.join(run, 'land_growth_landuse.json')))['sp'])
    H = np.load(hz)['H'].astype(np.float32)
    box = [float(v) for v in sys.argv[7:11]] if len(sys.argv) > 10 else [0, 0, lu.shape[1] * sp, lu.shape[0] * sp]
    title = sys.argv[11] if len(sys.argv) > 11 else ''
    x0, y0, x1, y1 = box
    m = 4.0                                        # metres a pixel
    W, Hp = int((x1 - x0) / m), int((y1 - y0) / m)
    X, Y = np.meshgrid(x0 + (np.arange(W) + 0.5) * m, y1 - (np.arange(Hp) + 0.5) * m)           # north up
    i, j = np.clip((Y / sp).astype(int), 0, lu.shape[0] - 1), np.clip((X / sp).astype(int), 0, lu.shape[1] - 1)
    rgb = np.array([COL[n] for n in lg.LU], np.float32)[lu[i, j]]
    for k, c in CROP.items():
        rgb[crop[i, j] == k] = c
    gy, gx = np.gradient(H, sp)
    shade = np.clip(0.85 + 0.5 * (gx - gy) / np.maximum(np.sqrt(1 + gx * gx + gy * gy), 1e-6), 0.55, 1.15)
    rgb = np.clip(rgb * shade[i, j][..., None], 0, 255).astype(np.uint8)
    im = Image.fromarray(rgb)
    dr = ImageDraw.Draw(im)
    P = lambda x, y: ((x - x0) / m, (y1 - y) / m)
    for c in json.load(open(os.path.join(run, 'land_growth_paths.json'))):
        w = {1: 1, 2: 2, 3: 4, 4: 5}[c['rank']]
        dr.line([P(*p) for p in c['pts']], fill=((150, 120, 90), (140, 100, 60), (190, 120, 40), (200, 90, 20))[c['rank'] - 1], width=w)
    for l in open(graph, encoding='utf-8'):
        f = l.rstrip('\n').split('\t')
        if len(f) > 7 and not l.startswith('#'):
            dr.line([P(float(a) - cx0, float(b) - cy0) for a, b in (q.split(',')[:2] for q in f[7].split())], fill=(250, 244, 226), width=3)
    for f in d['features']:
        if f['kind'] in MARK:
            x, y = P(f['x'], f['y'])
            r = 3 if f['kind'] in ('cottage', 'deserted') else 4
            dr.ellipse((x - r, y - r, x + r, y + r), fill=MARK[f['kind']][0], outline=(255, 255, 255))
    fo, big = font(15), font(26)
    for s in d['seeds']:
        if s.get('kind') in ('town', 'castle', 'village') and x0 < s['x'] < x1 and y0 < s['y'] < y1:
            x, y = P(s['x'], s['y'])
            dr.text((x + 6, y - 8), f"{s['id']} {(s.get('makes') or '').replace('_', ' ')}", font=fo, fill=(20, 20, 20), stroke_width=2, stroke_fill=(255, 255, 255))
    dr.text((10, 8), title, font=big, fill=(20, 20, 20), stroke_width=3, stroke_fill=(255, 255, 255))
    y = 46
    for k, (c, name) in MARK.items():
        if name:
            dr.ellipse((12, y, 22, y + 10), fill=c, outline=(255, 255, 255))
            dr.text((28, y - 5), name, font=fo, fill=(20, 20, 20), stroke_width=2, stroke_fill=(255, 255, 255))
            y += 19
    for c, name in (((250, 244, 226), 'road there today'), ((200, 90, 20), 'new road or lane the trips ask for')):
        dr.line((12, y + 5, 24, y + 5), fill=c, width=4)
        dr.text((28, y - 5), name, font=fo, fill=(20, 20, 20), stroke_width=2, stroke_fill=(255, 255, 255))
        y += 19
    im.save(out)
    print(out, im.size)


if __name__ == '__main__':
    main()
