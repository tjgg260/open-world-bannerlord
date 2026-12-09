"""R-132 M1 done-when (a): Sargot's tall clusters, its rock_cliff pieces and the R1 hut as real shapes, from the D078 cameras (beside
the game's shots of run 20261127_215207) and from S5's crag views (orbits from outside each cluster), plus a plan of Sargot with its
rock pieces and floating houses marked. Output: C:\\Users\\tjgg2\\cwe_inspect\\m1\\views\\ and sheets; a table of seconds and MB.
python -I m1_views.py"""
import math
import os
import sys
import time

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import kit  # noqa: E402
import tracer  # noqa: E402
import views  # noqa: E402
import wi  # noqa: E402

M = os.path.join(kit.GAME, 'CalradiaWorldEngineHybrid')
SC = 'cwe_naval_rm89vc11'
OUT = os.path.join(kit.CACHE, 'm1', 'views')
SHOTS = r'C:\Users\tjgg2\cwe_fb2\rm89vc11\r2\shots_20261127_215207'
SCREENS = os.path.join(M, 'screens')
OX, OY = grounds.window_origin(M, SC)
W_, H_ = 1280, 800
SARGOT = (4382.55, 4425.8)
# the D078 cameras (map metres, compass yaw, pitch, vertical fov 45: rm89vc11/r2/d078_cams.txt and the tour's spots)
CAMS = [('d078_sargot_se', 16059.0, 20798.8, 251.6, 6), ('d078_sargot_e', 16071.9, 20569.6, 294.9, 6),
        ('d078_v7_houses', 15338.9, 18666.9, 18.7, 4), ('d078_b5_tent', 16643.4, 24443.8, 55.2, 8),
        ('valley_sargot_from_road', 16165.4, 21088.7, 233.0, -3), ('stilt_hut_wheat', 14746.5, 20556.8, 249.3, -3)]
HUT = (3327.99, 4405.62, 60.31)
RIDE = [('grasspop_012_a', 3388.0, 4291.0), ('grasspop_012_b', 3350.5, 4276.8), ('grasspop_012_c', 3310.2, 4261.5)]
TALL = r'C:\Users\tjgg2\cwe_s5\audit\seat\step_a3_pad7_bury0.3.tsv'


def ground_at(x, y):
    return float(grounds.fine(M, SC, (x - 4, y - 4, x + 4, y + 4)).at(np.array([x]), np.array([y]))[0])


def side_by_side(a_path, b_path, out, label_a, label_b):
    a = Image.open(a_path).convert('RGB').resize((640, 400))
    b = Image.open(b_path).convert('RGB').resize((640, 400)) if b_path and os.path.exists(b_path) else Image.new('RGB', (640, 400), (60, 60, 60))
    s = Image.new('RGB', (1280, 420), (255, 255, 255))
    s.paste(a, (0, 20)); s.paste(b, (640, 20))
    d = ImageDraw.Draw(s)
    d.text((4, 3), label_a, fill=(0, 0, 0)); d.text((644, 3), label_b, fill=(0, 0, 0))
    s.save(out)
    return out


def stack(paths, out):
    ims = [Image.open(p) for p in paths]
    s = Image.new('RGB', (max(i.width for i in ims), sum(i.height for i in ims)), (255, 255, 255))
    y = 0
    for i in ims:
        s.paste(i, (0, y)); y += i.height
    s.save(out, quality=88)
    return out


def match(W, sid, name, x, y, tol=3.0):
    best = None
    for k, r in enumerate(W.rows):
        if (r[3] or r[1]) == sid and r[5] == name and not r[1].startswith(('farshell:', 'flora:')):
            d = math.hypot(W.M[k][0, 3] - x, W.M[k][1, 3] - y)
            if d < tol and (best is None or d < best[0]):
                best = (d, k)
    return best[1] if best else None


def main():
    os.makedirs(OUT, exist_ok=True)
    W = wi.Loaded(SC)
    lib = kit.Library()
    cls = views.instance_class(W)
    times = []
    # the tall clusters (step a, lift over 8 m) and their instances
    rows = [l.split('\t') for l in open(TALL, encoding='utf-8').read().splitlines()[1:]]
    tall = [(r[1], r[2], float(r[3]), float(r[4]), float(r[5]), float(r[6])) for r in rows if float(r[6]) > 8.0 and not (r[1] == 'town_B5' and 'tent' in r[2])]
    hl_all = [k for k in (match(W, s, n, x, y) for s, n, x, y, z, l in tall) if k is not None]
    clusters = []
    for t in tall:
        for c in clusters:
            if c[0][0] == t[0] and any(math.hypot(t[2] - u[2], t[3] - u[3]) < 35 for u in c):
                c.append(t); break
        else:
            clusters.append([t])
    rocks_v1 = [k for k in range(W.n_base) if (W.rows[k][3] or W.rows[k][1]) == 'town_V1' and not W.rows[k][1].startswith('farshell:') and 'rock_cliff' in W.shapes[int(W.shape[k])][0]]
    sheets = []
    # 1. the D078 cameras beside the game's shots
    for name, mx, my, yaw, pitch in CAMS:
        x, y = mx - OX, my - OY
        z = ground_at(x, y) + 1.7
        t0 = time.time()
        rays = tracer.eye_rays(x, y, z, yaw, pitch, 45.0, W_, H_)
        img, ident, kind, t, st = views.render(M, SC, W, lib, rays, W_, H_, (x - 900, y - 900, x + 900, y + 900), (x, y, z), 'fine',
                                               hl_all + rocks_v1, cls=cls)
        times.append((f'eye {name}', time.time() - t0, st['tracer']))
        p = os.path.join(OUT, f'{name}.png')
        views.save(img, p, f'inspector: {name} (fine ground; tall floaters and Sargot rock_cliff red)')
        # the trees-hidden twin (plan 3: a faithful picture hides faults)
        img2, *_r2 = views.render(M, SC, W, lib, rays, W_, H_, (x - 900, y - 900, x + 900, y + 900), (x, y, z), 'fine',
                                  hl_all + rocks_v1, cls=cls, hide=('tree', 'flora'))
        views.save(img2, os.path.join(OUT, f'{name}_notrees.png'), f'inspector: {name}, trees and flora hidden')
        sheets.append(side_by_side(p, os.path.join(SHOTS, f'{name}.png'), os.path.join(OUT, f'pair_{name}.png'),
                                   f'inspector {name}', f'game, run 20261127_215207 {name}'))
    stack(sheets, os.path.join(OUT, 'sheet_d078_cameras.jpg'))
    # 2. the R1 hut from the ride's three cameras, beside the game's grasspop_012 shots
    pairs = []
    k_hut = match(W, 'village_V1_1', 'hut_b_fishing', HUT[0], HUT[1])
    for name, x, y in RIDE:
        z = ground_at(x, y) + 2.6
        yaw = math.degrees(math.atan2(HUT[0] - x, HUT[1] - y)) % 360
        pitch = math.degrees(math.atan2(HUT[2] + 3 - z, math.hypot(HUT[0] - x, HUT[1] - y)))
        t0 = time.time()
        img, *_rest, st = views.render(M, SC, W, lib, tracer.eye_rays(x, y, z, yaw, pitch, 45.0, W_, H_), W_, H_,
                                       (x - 900, y - 900, x + 900, y + 900), (x, y, z), 'fine', [k_hut] if k_hut is not None else [], cls=cls)
        times.append((f'eye {name}', time.time() - t0, st['tracer']))
        p = os.path.join(OUT, f'r1_hut_{name}.png')
        views.save(img, p, f'inspector: the R1 hut from {name} (red), aimed at it')
        pairs.append(side_by_side(p, os.path.join(SCREENS, f'{name}.png'), os.path.join(OUT, f'pair_r1_{name}.png'),
                                  f'inspector, aimed at the hut', f'game {name} (its own yaw)'))
    stack(pairs, os.path.join(OUT, 'sheet_r1_hut.jpg'))
    # 3. each tall cluster from outside its settlement (S5's crag view), and a section through it
    tiles = []
    cen = {'town_V1': SARGOT}
    for c in clusters:
        sid = c[0][0]
        cx, cy = sum(u[2] for u in c) / len(c), sum(u[3] for u in c) / len(c)
        cz = max(u[4] for u in c)
        sx, sy = cen.get(sid, (cx - 1, cy - 1))
        az = math.degrees(math.atan2(cx - sx, cy - sy)) % 360
        ks = [k for k in (match(W, sid, u[1], u[2], u[3]) for u in c) if k is not None]
        t0 = time.time()
        rays, cam = tracer.orbit_rays(cx, cy, cz - 10, 140.0, az, 12.0, 45.0, 640, 400)
        img, *_rest, st = views.render(M, SC, W, lib, rays, 640, 400, (cx - 600, cy - 600, cx + 600, cy + 600), cam, 'fine', ks + rocks_v1, cls=cls)
        times.append((f'orbit {sid}', time.time() - t0, st['tracer']))
        p = os.path.join(OUT, f'cluster_{sid}_{int(cx)}_{int(cy)}.png')
        views.save(img, p, f'{sid}: {len(c)} tall pieces, lifts {min(u[5] for u in c):.0f}-{max(u[5] for u in c):.0f} m (red), from outside')
        # the section: a vertical cut through the cluster, square on, across the bearing from the centre
        L = 80.0
        nx_, ny_ = math.cos(math.radians(az)), -math.sin(math.radians(az))
        t0 = time.time()
        srays = tracer.section_rays(cx - nx_ * L, cy - ny_ * L, cx + nx_ * L, cy + ny_ * L, cz - 60, cz + 20, 640, 400)
        simg, *_rest, st = views.render(M, SC, W, lib, srays, 640, 400, (cx - 400, cy - 400, cx + 400, cy + 400), None, 'fine', ks, cls=cls)
        times.append((f'section {sid}', time.time() - t0, st['tracer']))
        sp = os.path.join(OUT, f'section_{sid}_{int(cx)}_{int(cy)}.png')
        views.save(simg, sp, 'section through it (80 m each side, the cluster red)')
        tiles.append(side_by_side(p, sp, os.path.join(OUT, f'pair_cluster_{sid}_{int(cx)}_{int(cy)}.png'), f'{sid} cluster, orbit', 'section'))
    stack(tiles, os.path.join(OUT, 'sheet_tall_clusters.jpg'))
    # 4. Sargot from above: its rock_cliff pieces and its floating houses in red
    t0 = time.time()
    box = (SARGOT[0] - 330, SARGOT[1] - 330, SARGOT[0] + 330, SARGOT[1] + 330)
    img, *_rest, st = views.render(M, SC, W, lib, tracer.plan_rays(*box, 600.0, 1000, 1000), 1000, 1000, box, None, 'fine', hl_all + rocks_v1, cls=cls)
    times.append(('plan Sargot', time.time() - t0, st['tracer']))
    views.save(img, os.path.join(OUT, 'plan_sargot.png'), f'Sargot from above: {len(rocks_v1)} rock_cliff pieces and the tall floaters red')
    # 5. Sargot's skyline from 4 km (its far shell stands in, past StreamIn), and from 9 km (the map model), small flora hidden
    for dist in (4000.0, 9000.0):
        ang = math.radians(225.0)
        x, y = SARGOT[0] + dist * math.sin(ang), SARGOT[1] + dist * math.cos(ang)
        x, y = min(max(x, 50.0), 9700.0), min(max(y, 50.0), 9700.0)
        z = ground_at(x, y) + 40.0
        d = math.hypot(SARGOT[0] - x, SARGOT[1] - y)
        yaw = math.degrees(math.atan2(SARGOT[0] - x, SARGOT[1] - y)) % 360
        pitch = math.degrees(math.atan2(ground_at(*SARGOT) + 20 - z, d))
        t0 = time.time()
        img, *_rest, st = views.render(M, SC, W, lib, tracer.eye_rays(x, y, z, yaw, pitch, 20.0, W_, H_), W_, H_,
                                       (min(x, SARGOT[0]) - 600, min(y, SARGOT[1]) - 600, max(x, SARGOT[0]) + 600, max(y, SARGOT[1]) + 600),
                                       (x, y, z), 'fine', [], cls=cls, hide=('flora',))
        times.append((f'skyline {dist:.0f} m', time.time() - t0, st['tracer']))
        views.save(img, os.path.join(OUT, f'skyline_sargot_{int(d)}m.png'), f'Sargot from {d:.0f} m (fov 20): its far shell inside 8 km, its map model past it')
    with open(os.path.join(kit.CACHE, 'm1', 'view_times.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write('view\tseconds\ttracer line\n')
        for v, s, line in times:
            f.write(f'{v}\t{s:.1f}\t{line}\n')
    print(f'm1 views: {len(times)} views; {len(clusters)} tall clusters ({len(tall)} pieces, {len(hl_all)} matched), {len(rocks_v1)} Sargot rock_cliff pieces; '
          f'seconds a view: median {np.median([s for _, s, _ in times]):.1f}, max {max(s for _, s, _ in times):.1f} -> {OUT}')


if __name__ == '__main__':
    main()
