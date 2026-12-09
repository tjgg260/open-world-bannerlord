"""A town scene seen for drawing its district plan (CITIES_1200.md 4.4): the scene's own ground against its water level
inside the scene, the deployed world's ground beyond (fine heights), the world's roads turned into the scene frame, the
walled hull, the gate passages, the native roots outside the walls (houses red), the plan if one exists (districts,
streets, landmarks), and rings every 100 m from the centre. 1 px = 1 m, grid every 50 m (labelled every 100 m).

    python -I city_map.py <Modules> <module dir> town_EN2 [--world cwe_naval_full] [--half 800] [--out map.png]

Prints the centre, the gates and the passage doors (lord's hall, tavern, arena ...) in the scene frame.
"""
import argparse
import math
import os
import re

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
PASSAGE = re.compile(r'passage|_door|lordshall|lords_hall|keep|tavern|arena|prison', re.I)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('settlement')
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--half', type=float, default=800.0)
    ap.add_argument('--out', default='')
    a = ap.parse_args()
    import sys
    sys.path[:0] = [HERE, os.path.join(HERE, '..', 'navmesh')]
    from PIL import Image, ImageDraw
    import nmg
    import rnm
    import settlements as stl
    import city_extent as ce
    import fine_heights as fh
    st = stl.load(a.game_modules, a.module_dir, 50.0, stl.scene_obj_dirs_for(a.game_modules, True), nmg, rnm, only={a.settlement}, naval=True)[0]
    placed = ce.read_placed(a.module_dir, a.world)
    if a.settlement in placed:
        st.world = np.array([placed[a.settlement]['x'], placed[a.settlement]['y']], np.float64)   # as deployed (relaxed)
    own = placed.get(a.settlement, {}).get('outer', float('inf'))   # the town's own ground: the scene's; beyond, the world's
    sea = None
    mp = os.path.join(a.module_dir, 'world_meta_cells_naval_full.txt')
    if os.path.exists(mp):
        meta = dict(l.split('=', 1) for l in open(mp, encoding='utf-8').read().splitlines() if '=' in l)
        sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
    C = np.asarray(st.center, np.float64)
    w = ce.walled(st)
    S = int(2 * a.half)
    X0, Y0 = C[0] - a.half, C[1] - a.half
    img = Image.new('RGB', (S, S), (255, 255, 255))
    px = img.load()
    try:
        fg = fh.FineGrid(a.module_dir, a.world)
    except Exception:  # noqa: BLE001 -- no fine heights: the scene only
        fg = None
    lim = ((st.nx - 1) * st.spacing, (st.ny - 1) * st.spacing)
    water = st.water if st.water is not None and st.water > -50 else None
    step = 3
    for i in range(0, S, step):
        for j in range(0, S, step):
            sx, sy = X0 + i, Y0 + (S - 1 - j)
            if 0 <= sx < lim[0] - 1 and 0 <= sy < lim[1] - 1 and math.hypot(sx - C[0], sy - C[1]) <= own:
                hh = float(st.scene_height(sx, sy))
                if water is not None and hh < water:
                    col = (80, 130, 210)
                else:
                    d = hh - (water if water is not None else 0.0)
                    col = (min(255, 150 + int(d * 3)), min(255, 190 + int(d * 1.5)), 120)
            else:
                wx, wy = st.to_world(np.array([sx]), np.array([sy]))
                g = fg.height(float(wx[0]), float(wy[0])) if fg is not None else None
                if g is None:
                    col = (230, 230, 230)
                elif sea is not None and g < sea:
                    col = (60, 100, 180)   # the world's sea
                else:
                    d = g - (sea if sea is not None else 0.0)
                    col = (min(255, 170 + int(d * 2)), min(255, 200 + int(d)), 110)
            for u in range(step):
                for v in range(step):
                    if i + u < S and j + v < S:
                        px[i + u, j + v] = col
    dr = ImageDraw.Draw(img)
    T = lambda x, y: (x - X0, S - 1 - (y - Y0))   # noqa: E731
    for g_ in range(0, S + 1, 50):
        c = (205, 205, 205) if g_ % 100 else (150, 150, 150)
        dr.line([T(X0 + g_, Y0), T(X0 + g_, Y0 + S)], fill=c)
        dr.line([T(X0, Y0 + g_), T(X0 + S, Y0 + g_)], fill=c)
        if g_ % 100 == 0:
            dr.text(T(X0 + g_ + 2, Y0 + 12), f'{X0 + g_:.0f}', fill=(0, 0, 0))
            dr.text(T(X0 + 2, Y0 + g_ + 12), f'{Y0 + g_:.0f}', fill=(0, 0, 0))
    if own < a.half:
        dr.ellipse([T(C[0] - own, C[1] + own), T(C[0] + own, C[1] - own)], outline=(255, 120, 0), width=2)
    for r in range(100, int(a.half) + 1, 100):
        dr.ellipse([T(C[0] - r, C[1] + r), T(C[0] + r, C[1] - r)], outline=(110, 110, 110))
    if w is not None:
        dr.polygon([T(x, y) for x, y in w[0]], outline=(220, 0, 0))
    for e in st.entities if getattr(st, 'entities', None) is not None else []:
        if e.get('parent_is_root') != '1':
            continue
        x, y = float(e['ox']), float(e['oy'])
        pf = e.get('prefab') or e.get('name') or ''
        dr.point(T(x, y), fill=(200, 40, 40) if 'house' in pf else (60, 60, 60))
    # the world's roads, world -> scene
    gpath = os.path.join(a.module_dir, f'native_road_graph_{a.world}.tsv')
    if os.path.exists(gpath):
        for line in open(gpath, encoding='utf-8'):
            f = line.rstrip('\n').split('\t')
            if len(f) < 8 or line.startswith('#'):
                continue
            p = np.array([[float(v) for v in q.split(',')[:2]] for q in f[7].split()])
            if np.hypot(p[:, 0] - st.world[0], p[:, 1] - st.world[1]).min() > a.half * 1.5:
                continue
            sx, sy = st.to_scene(p[:, 0], p[:, 1])
            dr.line([T(x, y) for x, y in zip(sx, sy)], fill=(150, 70, 20), width=3)
    # gate passages
    gates = []
    if st.nav is not None:
        V = np.asarray(st.nav.vertices)
        for a_, b_ in st.gate_ids:
            fs = [f for f in st.nav.faces if f['ints'][2] == a_]
            if fs:
                g = np.vstack([V[f['verts'], :2] for f in fs]).mean(0)
                gates.append((a_, g))
                q = T(*g)
                dr.ellipse([q[0] - 6, q[1] - 6, q[0] + 6, q[1] + 6], outline=(0, 0, 0), width=2)
    # the plan, if drawn
    try:
        import city_plan as cp
        plan = cp.load(a.settlement)
    except (OSError, ValueError):
        plan = None
    if plan:
        for d in plan.get('districts', []):
            dr.polygon([T(x, y) for x, y in d['outline']], outline=(0, 120, 0))
            c = d['outline'].mean(0)
            dr.text(T(*c), d['name'], fill=(0, 90, 0))
        for s in plan.get('streets', []):
            dr.line([T(x, y) for x, y in s['line']], fill=(90, 90, 90), width=max(1, int(s['width'] / 2)))
        for lm in plan.get('landmarks', []):
            q = T(*lm['at'])
            dr.rectangle([q[0] - 4, q[1] - 4, q[0] + 4, q[1] + 4], outline=(130, 0, 160), width=2)
        for v in (plan.get('triumph') or {}).get('route', []):
            q = T(*v['at'])
            dr.ellipse([q[0] - 3, q[1] - 3, q[0] + 3, q[1] + 3], fill=(230, 160, 0))
    out = a.out or os.path.join(HERE, '.cache', f'city_map_{a.settlement}.png')
    img.save(out)
    print(f'{a.settlement} ({st.scene}): centre {C.round(1).tolist()}, scene {lim[0]:.0f} x {lim[1]:.0f} m, water {water}, '
          f'theta {math.degrees(getattr(st, "theta", 0.0)):.1f} deg; walled {None if w is None else round(w[1] / 1e4, 2)} ha')
    for gid, g in gates:
        print(f'  gate {gid}: {g.round(1).tolist()} ({math.hypot(*(g - C)):.0f} m from the centre)')
    for e in st.entities if getattr(st, 'entities', None) is not None else []:
        k = ' '.join(filter(None, (e.get('prefab'), e.get('name'))))
        if e.get('parent_is_root') == '1' and PASSAGE.search(k) and not re.search(r'house_door|door_a\b|_door_[a-z]$', k):
            print(f'  {k}: {float(e["ox"]):.1f}, {float(e["oy"]):.1f}, {float(e.get("oz", 0) or 0):.1f}')
    print('map:', out)


if __name__ == '__main__':
    main()
