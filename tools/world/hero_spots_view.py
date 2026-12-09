r"""Massing preview of the hero spots (R-121; no game): each piece of a spot's kit drawn as a block of its real footprint and height on the
real ground, with the road, from the rider's eye. Not a render of the game (no meshes, no trees, no light): it shows the scene's scale,
silhouette, spacing and fit to the slope and the road, which is what a spot's placement gets wrong.

  python -I tools/world/hero_spots_view.py <module dir> <scene> --out <folder> [--spots tools/world/hero_spots_sargot.tsv] [--only W1,N2]

Per spot, three pictures: `<id>_ride.png` (on the road 60 m before the spot, a rider's eye 2.6 m up, looking at it), `<id>_near.png` (12 m from
it) and `<id>_over.png` (a three-quarter view from 55 m out and 28 m up); and `sheet_<branch>.jpg`, a row for each spot of a branch.
"""
import argparse
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, 'preview'))
import hero_spots as hs   # noqa: E402
import preview as pv      # noqa: E402

GATE = (15606.0, 20872.0)       # Sargot's gate cluster (map metres): the side a rider comes from
RIDER_EYE = 2.6


def colour_of(prefab):
    p = prefab
    if p.startswith('brushwood') or 'forest_ruinous' in p:
        return (0.24, 0.34, 0.16)
    if 'straw' in p or 'hay' in p and 'cart' not in p:
        return (0.82, 0.72, 0.30)
    if any(k in p for k in ('stone', 'wall', 'statue', 'fire_stones', 'obelisk', 'heap_b')):
        return (0.62, 0.62, 0.60)
    if any(k in p for k in ('sack', 'basket', 'tent', 'clay_pot')):
        return (0.78, 0.68, 0.52)
    if any(k in p for k in ('barrel', 'bucket')):
        return (0.34, 0.24, 0.14)
    if 'waterwell' in p:
        return (0.55, 0.55, 0.52)
    return (0.46, 0.30, 0.17)      # wood: carts, logs, benches, fences, huts, troughs, gallows, ploughs


def build_scene(M, scene, spot, roads, reach=170.0, step=1.0):
    sc = pv.Scene(M, scene, spot.x, spot.y, reach=reach, step=step, log=lambda *a: None)
    n = sc.n
    # road strip: the roads within the box, 6 m wide
    mask = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(mask)
    for tier, poly in roads.values():
        pts = [((x - sc.x0) / sc.step, (y - sc.y0) / sc.step) for x, y in poly]
        if any(-20 < u < n + 20 and -20 < v < n + 20 for u, v in pts):
            d.line(pts, fill=255, width=max(1, int(round(6.0 / sc.step))))
    road = np.asarray(mask) > 0
    # the pieces: blocks of their footprint, as high as the piece, on the ground at the piece's centre
    ground0 = sc.ground.copy()
    blocks = np.zeros((n, n, 3), np.float32)
    has = np.zeros((n, n), bool)
    ii, jj = np.mgrid[0:n, 0:n]
    X = sc.x0 + jj * sc.step
    Y = sc.y0 + ii * sc.step
    for prefab, x, y, yaw, scale, tag in hs.layout(spot):
        w, dep, h = hs.SIZES.get(prefab, (1.0, 1.0, 1.0))
        c, s = math.cos(yaw), math.sin(yaw)
        u = (X - x) * c + (Y - y) * s
        v = -(X - x) * s + (Y - y) * c
        inside = (np.abs(u) <= max(w, sc.step) / 2) & (np.abs(v) <= max(dep, sc.step) / 2)
        if not inside.any():
            continue
        base = sc.ground_at(x, y)
        if prefab in hs.EFFECTS:           # a flame or smoke column: a thin pale column as high as the plume reads
            col_ = (np.abs(u) <= 0.7) & (np.abs(v) <= 0.7)
            base = sc.ground_at(x, y)
            sc.ground[col_] = np.maximum(sc.ground[col_], base + h)
            blocks[col_] = (0.78, 0.78, 0.80)
            has |= col_
            continue
        if prefab in hs.OPEN_FRAME:       # a frame: only the corner posts (1 m square), the platform's floor
            post = np.zeros_like(inside)
            for cu, cv in ((-1, -1), (-1, 1), (1, -1), (1, 1)):
                post |= (np.abs(u - cu * (w / 2 - 0.5)) <= 0.6) & (np.abs(v - cv * (dep / 2 - 0.5)) <= 0.6)
            sc.ground[inside] = np.maximum(sc.ground[inside], base + 1.3)
            sc.ground[post] = np.maximum(sc.ground[post], base + h)
            blocks[inside] = np.array(colour_of(prefab)) * 0.9
            has |= inside
            continue
        sc.ground[inside] = np.maximum(sc.ground[inside], base + h)
        blocks[inside] = colour_of(prefab)
        has |= inside
    sc.top = np.where(sc.wet, sc.water, sc.ground).astype(np.float32)
    orig = sc.colours

    def colours(sun=(-0.45, -0.35, 0.82)):
        col = orig(sun)
        lum = (col.sum(axis=2) / 1.22)[..., None]
        col = np.where(road[..., None] & ~has[..., None], np.array([0.58, 0.47, 0.34]) * np.clip(lum, 0.6, 1.2), col)
        col = np.where(has[..., None], blocks * np.clip(lum, 0.55, 1.15), col)
        return np.clip(col, 0, 1)

    sc.colours = colours
    return sc, ground0


def cameras(spot, roads):
    tier, poly = roads[spot.road]
    d, pt, ang, along = hs.nearest_on(poly, spot.x, spot.y)
    # approach along the road from the gate's side: the tangent point 60 m back toward the gate
    cand = [hs.point_at(poly, along - 60.0), hs.point_at(poly, along + 60.0)]
    back = min(cand, key=lambda c: math.hypot(c[0] - GATE[0], c[1] - GATE[1]))
    # what the cameras look at: the kit's main piece (its first, the house, the gallows, the hearth), not a fixed 9 m behind the anchor: run 20261122_113804's E3_near
    # looked 9 m in and had the house (20 m in) and its smoke off the right edge of the picture
    cx, cy = hs.layout(spot)[0][1], hs.layout(spot)[0][2]

    def yaw_to(fx, fy, tx, ty):
        return math.degrees(math.atan2(tx - fx, ty - fy)) % 360.0

    leg = max(1.0, math.hypot(back[0] - pt[0], back[1] - pt[1]))

    def clear(dist):
        # the camera `dist` m back along the line from the road's foot point toward the approach; stepped out 4 m at a time while a piece would fill the picture
        for k in range(0, 40):
            t_ = (dist + 4.0 * k) / leg
            x_, y_ = pt[0] + (back[0] - pt[0]) * t_, pt[1] + (back[1] - pt[1]) * t_
            if hs.blocking_piece(spot, x_, y_) is None:
                return x_, y_
        raise SystemExit(f'{spot.id}: no clear camera position {dist:g} m or more back along the road')

    nx, ny = clear(16.0)
    back = clear(leg)
    # over: three-quarter from 55 m out on the approach side, away from the kit's side of the road
    ox, oy = cx + (back[0] - cx) * 0.8, cy + (back[1] - cy) * 0.8
    L = math.hypot(ox - cx, oy - cy) or 1.0
    ox, oy = cx + (ox - cx) / L * 55.0, cy + (oy - cy) / L * 55.0
    return dict(
        ride=(back[0], back[1], RIDER_EYE, yaw_to(back[0], back[1], cx, cy), -1.5, 70.0),
        near=(nx, ny, RIDER_EYE, yaw_to(nx, ny, cx, cy), -4.0, 75.0),
        over=(ox, oy, 28.0, yaw_to(ox, oy, cx, cy), -22.0, 60.0))


def font(size):
    for name in ('arial.ttf', 'DejaVuSans.ttf'):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            pass
    return ImageFont.load_default()


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--out', required=True)
    ap.add_argument('--spots', default=os.path.join(HERE, 'hero_spots_sargot.tsv'))
    ap.add_argument('--only', default='')
    ap.add_argument('--size', default='960x540')
    ap.add_argument('--tour', metavar='FILE', help='also write a game tour list (pairs rows: prefix name x y g+N yaw pitch fov, map metres) of the --views cameras')
    ap.add_argument('--views', default='ride', help='which cameras the tour list gets: ride, near, over (comma-separated)')
    ap.add_argument('--prefix', default='hero@w', help='the tour list rows prefix')
    a = ap.parse_args()
    W, H = (int(v) for v in a.size.lower().split('x'))
    spots = hs.read_spots(a.spots)
    if a.only:
        keep = set(a.only.split(','))
        spots = [s for s in spots if s.id in keep]
    roads = hs.read_roads(os.path.join(a.module, f'native_road_graph_{a.scene}.tsv'))
    os.makedirs(a.out, exist_ok=True)
    if a.tour:
        views = a.views.split(',')
        T, NL = chr(9), chr(10)
        with open(a.tour, 'w', encoding='utf-8', newline='') as fh:
            fh.write('# hero spots game tour (hero_spots_view.py --tour): prefix, name, x, y, height, yaw, pitch, vertical fov; map metres' + NL)
            for s in sorted(spots, key=lambda r: (r.branch, r.at)):
                cams = cameras(s, roads)
                for v in views:
                    cx, cy, eye, yaw, pitch, fov = cams[v]
                    fh.write(T.join([a.prefix, f'{s.id}_{v}', f'{cx:.2f}', f'{cy:.2f}', f'g+{eye:g}', f'{yaw:.1f}', f'{pitch:g}', str(45 if v != 'over' else 40)]) + NL)
        print(f'hero view: tour list {a.tour}')
    rows = {}
    for s in spots:
        sc, ground0 = build_scene(a.module, a.scene, s, roads)
        cams = cameras(s, roads)
        imgs = []
        for name, (cx, cy, eye, yaw, pitch, fov) in cams.items():
            z = ground0[int(round((cy - sc.y0) / sc.step)), int(round((cx - sc.x0) / sc.step))] + (eye if name != 'over' else eye)
            img = pv.render(sc, cx, cy, z, yaw, pitch, fov, W, H, reach=170.0)
            path = os.path.join(a.out, f'{s.id}_{name}.png')
            pv.save(img, path)
            imgs.append(Image.fromarray(img))
        rows.setdefault(s.branch, []).append((s, imgs))
        print(f'hero view: {s.id} {s.kind}', flush=True)
    f = font(22)
    for b, items in rows.items():
        items.sort(key=lambda t: t[0].at)
        sheet = Image.new('RGB', (3 * W // 2, len(items) * H // 2), (20, 20, 20))
        for r, (s, imgs) in enumerate(items):
            for c, im in enumerate(imgs):
                t = im.resize((W // 2, H // 2), Image.LANCZOS)
                d = ImageDraw.Draw(t)
                d.text((8, 6), f'{s.id} {s.kind} @{s.at:.0f} m: ' + ('rider, 60 m out', 'near, 12 m', 'over, 55 m / 28 m up')[c], fill=(255, 255, 255), font=f,
                       stroke_width=2, stroke_fill=(0, 0, 0))
                sheet.paste(t, (c * W // 2, r * H // 2))
        sheet.save(os.path.join(a.out, f'sheet_{b}.jpg'), quality=88)
    print(f'hero view: {len(spots)} spots -> {a.out}')


if __name__ == '__main__':
    main()
