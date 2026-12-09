"""Per slope-alpha palette extra, a contrast for its weights so their mid share matches its native source (--slope-curves, TERRAIN_PER_PLACE section 18).

The shader's slope alpha (use_transparency_of_ground_slope) cuts a mid weight with the layer's displacement texture, so wide mid-weight areas show
the texture's tile as a grid. Native paints most such layers almost on or off; our resampling, folds and bands spread some into wide mid weights.

python -I slope_curves.py <module dir with a built world> <scene> <out.json>

Reads the built world's palettes, materials and weights, matches each slope-alpha extra to its native source layers by texture_id_of (the extra's
name), and for those whose share of mid weights (0.2-0.8 where present) is over the sources' by 15 points fits k in w' = clip(0.5 + (w - 0.5) k).
"""
import collections
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))

import numpy as np  # noqa: E402

import ground_layers as gl  # noqa: E402
import ground_stats as gs  # noqa: E402
import native_ground as ng  # noqa: E402

SLOPE = re.compile(r'name="use_transparency_of_ground_slope" value="true"')
OVER = 0.15
V8 = np.arange(256) / 255.0


def mid_share(hist, k):
    c = np.clip(0.5 + (V8 - 0.5) * k, 0, 1)
    return hist[(c > 0.2) & (c < 0.8)].sum() / max(hist[c > 0.02].sum(), 1)


def main(M, scene, out):
    modules = os.path.dirname(os.path.abspath(M))
    w = gs.read_world(M, scene)
    pal, nodes, extras = {}, {}, []
    for line in open(os.path.join(M, f'terrain_palettes_{scene}.txt'), encoding='utf-8'):
        p = line.split()
        if not p:
            continue
        if p[0] == 'extra':
            extras.append(p[1])
        elif p[0] == 'palette':
            pal[int(p[1])] = p[2:]
        elif p[0] == 'node':
            nodes[int(p[1]), int(p[2])] = int(p[3])
    mats = open(os.path.join(ng.module_data_dir(M), 'terrain_materials.xml'), encoding='utf-8', errors='replace').read()
    slope, diff = set(), {}
    for m in re.finditer(r'<terrain_material [^>]*name="cwe_t(\w+?)_0"[^>]*>(.*?)</terrain_material>', mats, re.S):
        if SLOPE.search(m.group(2)):
            slope.add(m.group(1))
        d = re.search(r'<texture type="diffusemap" name="([^"]*)"', m.group(2))
        diff[m.group(1)] = d.group(1) if d else '?'
    hist = collections.defaultdict(lambda: np.zeros(256, np.int64))
    for (x, y), pid in sorted(nodes.items()):
        for s, a in gl._node_weights(w['d']['chunks']['WGHT']['nodes'][w['index'](x, y)]).items():
            word = pal[pid][s] if s < 16 else '-'
            if word[0] == 'e' and extras[int(word[1:])][5:] in slope:
                hist[extras[int(word[1:])][5:]] += np.bincount(a.ravel(), minlength=256)
    src = collections.defaultdict(collections.Counter)
    scenes = sorted({os.path.basename(os.path.dirname(p)) for mod in ('SandBoxCore', 'SandBox', 'Native', 'NavalDLC')
                     for p in glob.glob(os.path.join(modules, mod, 'SceneObj', '*', 'terrain.bin'))})
    for sid in scenes:
        if sid.startswith('mp_') or 'conversation' in sid:
            continue
        try:
            g = gs.native_ground(M, sid)
        except Exception:
            continue
        if g is None or not len(g['weights']):
            continue
        for k, L in enumerate(g['layers']):
            if L.get('flora') or not L.get('tex') or L['tex'] == 'none':
                continue
            h = ng.texture_id_of(L['xml'])
            if h not in hist:
                continue
            a = g['weights'][k].astype(np.float32)
            a = a / 255.0 if a.max() > 1.5 else a
            src[h]['present'] += int((a > 0.02).sum())
            src[h]['mid'] += int(((a > 0.2) & (a < 0.8)).sum())
    curves = {}
    for h, hh in sorted(hist.items()):
        if not src[h]['present']:
            continue
        s = src[h]['mid'] / src[h]['present']
        if mid_share(hh, 1.0) <= s + OVER:
            continue
        k = float(min((abs(mid_share(hh, k) - s), k) for k in np.arange(1.0, 8.01, 0.25))[1])
        curves[h] = k
        print(f'{h} {diff.get(h, "?"):30s} mid {100 * mid_share(hh, 1.0):3.0f} % -> {100 * mid_share(hh, k):3.0f} % (source {100 * s:3.0f} %), k {k:.2f}')
    with open(out, 'w', encoding='utf-8', newline='') as fh:
        json.dump(curves, fh, indent=1)
    print(f'{len(curves)} of {len(hist)} slope-alpha extras get a curve -> {out}')


if __name__ == '__main__':
    main(*sys.argv[1:4])
