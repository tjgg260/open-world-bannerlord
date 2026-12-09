"""False-alarm sample sheets (R-132 M2: "false alarms on vc11 are counted per rule"): for each rule, n seeded findings drawn as orbit
views (the flagged thing in red, trees and flora hidden, so footings show), four to a sheet, with a legend file a reviewer
answers per tile: real (a player would see a fault) or false (the rule's measure is wrong or the thing looks right).

  python -I fa_sheets.py <module> <world> <findings.tsv> [--rules S1,S4,...] [--n 8] [--seed 3] [--out DIR]   (a no-game slot)"""
import math
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import findings as fz  # noqa: E402
import grounds  # noqa: E402
import kit  # noqa: E402
import tracer  # noqa: E402
import views  # noqa: E402

NL, TAB = chr(10), chr(9)
SHAPE_RULES = 'S1,S1c,S1s,S2,S2s,S3,S4,S5,S6,S7,S8,R1,R2,W4,W5,W6,W7,W8,W8t,W8s'


def main():
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('module'); ap.add_argument('world'); ap.add_argument('findings')
    ap.add_argument('--rules', default=SHAPE_RULES)
    ap.add_argument('--n', type=int, default=8)
    ap.add_argument('--seed', type=int, default=3)
    ap.add_argument('--out', default=os.path.join(kit.CACHE, 'm2', 'fa'))
    a = ap.parse_args()
    from PIL import Image, ImageDraw
    os.makedirs(a.out, exist_ok=True)
    W = wi.Loaded(a.world)
    lib = kit.Library()
    cls = views.instance_class(W)
    key_ix = {}
    for k in range(W.n_base):
        key_ix.setdefault(W.rows[k][2], []).append(k)
    for k in range(W.n_base, len(W.rows)):          # (flora keys only when a rule names them: W8t)
        pass
    G = grounds.fine(a.module, a.world)
    F = fz.read_tsv(a.findings)
    rng = np.random.default_rng(a.seed)
    legend = []
    for rule in a.rules.split(','):
        fs = [f for f in F if f['rule'] == rule and f['sev'] in ('finding', 'fail')]
        if not fs:
            continue
        pick = [fs[i] for i in sorted(rng.choice(len(fs), size=min(a.n, len(fs)), replace=False))]
        tiles = []
        for j, f in enumerate(pick):
            xy = fz.place_xy(f['place'])
            key = f['id'].split(':', 1)[1] if ':' in f['id'] else ''
            key = re.sub(r'^(chain|support|clip|roof|huge|border|scale|stretch|double|off):', '', key).split('|')[0]
            hl = key_ix.get(key, [])
            if hl:
                P = W.M[hl[0]][:, 3]
                tx, ty, tz = float(P[0]), float(P[1]), float(P[2])
            elif xy:
                tx, ty = xy
                g = float(G.at(np.array([tx]), np.array([ty]))[0])
                tz = g if g == g else 30.0
            else:
                continue
            if rule == 'W8t' and not hl:
                hl = []
            dist = 30.0 if rule in ('S2', 'S2s', 'S6', 'S7', 'S8', 'W8t', 'R2') else 60.0
            if rule in ('W5', 'W7', 'R1'):
                dist = 160.0
            if rule in ('S1', 'S1c', 'S1s', 'S2', 'S2s', 'S3', 'W8', 'W8s'):
                # a cut through the piece (east-west), what stands in front of it gone: a gap under it shows against what is behind
                rays, cam = tracer.section_rays(tx - 20.0, ty, tx + 20.0, ty, tz - 12.0, tz + 13.0, 640, 400), None
            else:
                rays, cam = tracer.orbit_rays(tx, ty, tz + 2.0, dist, 35.0 + 90 * (j % 4), 28.0, 45.0, 640, 400)
            box = (tx - 400, ty - 400, tx + 400, ty + 400)
            try:
                img, *_ = views.render(a.module, a.world, W, lib, rays, 640, 400, box, cam, 'fine', hl, cls=cls, hide=('tree', 'flora'), log=None)
            except ValueError:
                continue                                  # off the world's ground (a view box past the window)
            im = Image.fromarray(img)
            d = ImageDraw.Draw(im)
            tag = f'{rule} #{j + 1}'
            d.rectangle((0, 0, 640, 14), fill=(255, 255, 255))
            d.text((4, 1), f"{tag}: {f['obj'][:60]} {f['place'][:30]}", fill=(0, 0, 0))
            tiles.append(im)
            legend.append(TAB.join([tag, f['sev'], f['obj'], f['place'], f['text'][:240]]))
        for s in range(0, len(tiles), 4):
            sheet = Image.new('RGB', (1280, 800), (255, 255, 255))
            for q, im in enumerate(tiles[s:s + 4]):
                sheet.paste(im, ((q % 2) * 640, (q // 2) * 400))
            sheet.save(os.path.join(a.out, f'fa_{rule}_{s // 4 + 1}.jpg'), quality=85)
        print(f'{rule}: {len(fs)} findings, {len(tiles)} drawn', flush=True)
    open(os.path.join(a.out, f'legend_{a.rules.split(",")[0]}.tsv'), 'w', encoding='utf-8', newline='').write('tile\tseverity\tobject\tplace\twhat' + NL + NL.join(legend) + NL)


if __name__ == '__main__':
    main()
