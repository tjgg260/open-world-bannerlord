"""Offline terrain budget for a bigger map (tools/design/BIGGER_MAP_PLAN.md, approach A). Reads a built world's
scene.xscene (per-node used layers, min/max height) and projects memory, VRAM and the engine's hard limits for a
scaled build, against today's measured whole map.

Usage: python -I terrain_budget.py [--scene <SceneObj/name/scene.xscene>] [--scale 1.5] [--nodes 16]
       [--levels sea=5,coast=9,hilly=9,rugged=9 | --level 9] [--weight-level 9] [--navmesh-coarse 0.6]
       [--height-scale 0.01] [--vertical 1.0]

Model (bytes per height vertex, resident after load; terrain_node_notes.md 5 and 7.1: the engine frees the CPU copies
after load):
  GPU height R16 + GPU normal RGBA8, with mips (x 4/3)   8.0 B  (VRAM)
  two PhysX heightfields (worlds 1 and 2)                 8.0 B
  physics record material index                           1.0 B
  -> 17 B resident; the load peak adds the CPU copies     ~19 B (u16 heights, RGBA8 normals, 8 B material pointers,
     float heights for cooking) for a moment.
Weights: one D3D11 texture-array slice per (node, used layer), (2^level)^2 bytes x 4/3 (mips), VRAM; at most 2048 slices.
Navmesh: today's cwe_naval_full has about 4.7 M faces, 3.55 M of them the baked settlement navmesh (the same at any
scale: same settlements); the countryside rest grows with land area and shrinks 4x where the grid is coarsened from 16 m
to 32 m (--navmesh-coarse = share of countryside coarsened). About 420 B of RAM a face (the settlement navmesh's
measured +1.5 GB for 3.55 M faces).
Today's measured whole map: 17.2-18.1 GB private (memory notes, 2026-10-14); GPU dedicated ~5.1 GB (memprofile.ps1,
2026-10-17, a running test). The projection adds the terrain and navmesh deltas to those.
"""
import argparse, os, re, sys
from collections import Counter, defaultdict

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'
DEFAULT_SCENE = os.path.join(GAME, 'Modules', 'CalradiaWorldEngine', 'SceneObj', 'cwe_naval_full', 'scene.xscene')

RESIDENT_B, PEAK_EXTRA_B, VRAM_HEIGHT_B = 17.0, 19.0, 8.0
MIPS = 4.0 / 3.0
SLICE_CAP, LEVEL_CAP, NODE_CAP = 2048, 10, 32
NAV_FACES_SETTLEMENT, NAV_FACES_COUNTRY, NAV_B_PER_FACE = 3.55e6, 1.15e6, 420.0
TODAY_PRIVATE_GB, TODAY_VRAM_GB = (17.2, 18.1), 5.1


def read_scene(path):
    s = open(path, encoding='utf-8', errors='replace').read()
    t = re.search(r'<terrain [^>]*node_dimension_x="(\d+)" node_dimension_y="(\d+)" node_size="([\d.]+)"[^>]*min_height="([-\d.]+)" max_height="([-\d.]+)"', s)
    nx, ny, size, tmin, tmax = int(t.group(1)), int(t.group(2)), float(t.group(3)), float(t.group(4)), float(t.group(5))
    water = re.search(r'name="water_level" value="([-\d.]+)"', s)
    sea = float(water.group(1)) if water else 0.0
    blk = s[s.find('<nodes>'):s.find('</nodes>')]
    nodes = []
    for m in re.finditer(r'<node idx="(\d+)" idy="(\d+)"[^>]*?layer_is_used_mask_summer="(\d+)"[^>]*?min_height="([-\d.]+)" max_height="([-\d.]+)">(.*?)</node>', blk, re.S):
        x, y, mask, lo, hi, body = int(m.group(1)), int(m.group(2)), int(m.group(3)), float(m.group(4)), float(m.group(5)), m.group(6)
        hl = re.search(r'name="heightmap_level" value="(\d+)"', body)
        wl = re.findall(r'<variable layer="\d+" value="(\d+)"/>', body)
        nodes.append(dict(x=x, y=y, layers=bin(mask).count('1'), lo=lo, hi=hi,
                          hlevel=int(hl.group(1)) if hl else 8, wlevel=int(wl[0]) if wl else 9))
    return dict(nx=nx, ny=ny, size=size, tmin=tmin, tmax=tmax, sea=sea, nodes=nodes)


def category(n, sea):
    if n['hi'] < sea + 1: return 'sea'
    if n['lo'] < sea: return 'coast'
    relief = n['hi'] - n['lo']
    return 'flat' if relief < 40 else 'hilly' if relief < 150 else 'rugged'


def project(scene, nodes_side, scale, levels, weight_level, coarse, vertical):
    """One build's numbers: nodes x nodes over the scaled map, each node's level from its category."""
    nx = scene['nx']
    side_km = nx * scene['size'] * scale / 1000.0
    node_size = side_km * 1000.0 / nodes_side
    # Each new node takes the category and layer count of the old node under its centre (the map is stretched).
    old = {(n['x'], n['y']): n for n in scene['nodes']}
    rows = []
    for x in range(nodes_side):
        for y in range(nodes_side):
            ox, oy = min(nx - 1, int((x + 0.5) * nx / nodes_side)), min(scene['ny'] - 1, int((y + 0.5) * scene['ny'] / nodes_side))
            n = old[(ox, oy)]
            cat = category(n, scene['sea'])
            lv = levels.get(cat, levels.get('*', 9))
            rows.append(dict(cat=cat, level=lv, layers=n['layers']))
    verts = sum(((1 << r['level']) + 1) ** 2 for r in rows)
    slices = sum(r['layers'] for r in rows)
    slice_b = (1 << weight_level) ** 2 * MIPS
    land_share = sum(1 for r in rows if r['cat'] != 'sea') / len(rows)
    nav_country = NAV_FACES_COUNTRY * scale * scale * (1 - coarse + coarse / 4.0)
    spacing = {cat: node_size / (1 << lv) for cat, lv in levels.items()}
    return dict(side_km=side_km, nodes=nodes_side, node_size=node_size, verts=verts, slices=slices,
                heights_gb=verts * RESIDENT_B / 1e9, peak_extra_gb=verts * PEAK_EXTRA_B / 1e9,
                height_vram_gb=verts * VRAM_HEIGHT_B / 1e9, weights_gb=slices * slice_b / 1e9,
                weight_texel=node_size / (1 << weight_level), nav_faces=NAV_FACES_SETTLEMENT + nav_country,
                nav_gb=(NAV_FACES_SETTLEMENT + nav_country) * NAV_B_PER_FACE / 1e9, spacing=spacing,
                cats=Counter(r['cat'] for r in rows), max_level=max(r['level'] for r in rows), land_share=land_share,
                height_max=max(abs(scene['tmin']), abs(scene['tmax'])) * vertical)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--scene', default=DEFAULT_SCENE)
    ap.add_argument('--scale', type=float, default=1.5)
    ap.add_argument('--nodes', type=int, default=None, help='nodes per side (default: as built)')
    ap.add_argument('--levels', default=None, help='heightmap level per node category: sea,coast,flat,hilly,rugged,* (e.g. sea=5,coast=9,*=9)')
    ap.add_argument('--level', type=int, default=None, help='one heightmap level for every node')
    ap.add_argument('--weight-level', type=int, default=None, help='weight map level (default: as built)')
    ap.add_argument('--navmesh-coarse', type=float, default=0.0, help='share of the countryside navmesh coarsened 16 -> 32 m')
    ap.add_argument('--height-scale', type=float, default=0.01, help='PhysX height scale (memprofile H1 reads the real one)')
    ap.add_argument('--vertical', type=float, default=1.0, help='vertical scale of the heights (1 = mountains only wider)')
    a = ap.parse_args()
    sc = read_scene(a.scene)
    built_levels = Counter(n['hlevel'] for n in sc['nodes'])
    built_w = Counter(n['wlevel'] for n in sc['nodes']).most_common(1)[0][0]
    today = project(sc, sc['nx'], 1.0, {'*': built_levels.most_common(1)[0][0]}, built_w, 0.0, 1.0)
    if a.level is not None:
        levels = {'*': a.level}
    elif a.levels:
        levels = {k: int(v) for k, v in (kv.split('=') for kv in a.levels.split(','))}
    else:
        levels = {'*': built_levels.most_common(1)[0][0]}
    new = project(sc, a.nodes or sc['nx'], a.scale, levels, a.weight_level or built_w, a.navmesh_coarse, a.vertical)

    def row(name, f, unit=''):
        print(f'  {name:<34} {f(today):>14} {f(new):>14} {unit}')
    print(f"scene {os.path.basename(os.path.dirname(a.scene))}: {sc['nx']} x {sc['ny']} nodes of {sc['size']:.0f} m, water {sc['sea']:.1f} m, "
          f"heights {sc['tmin']:.1f} .. {sc['tmax']:.1f} m; built height levels {dict(built_levels)}, weight level {built_w}")
    print(f"  node categories (as built): {dict(Counter(category(n, sc['sea']) for n in sc['nodes']))}; "
          f"layers per category: " + ', '.join(f"{c} {sum(n['layers'] for n in sc['nodes'] if category(n, sc['sea']) == c) / max(1, sum(1 for n in sc['nodes'] if category(n, sc['sea']) == c)):.1f}" for c in ('sea', 'coast', 'flat', 'hilly', 'rugged')))
    print(f"\n  {'':<34} {'today':>14} {'scaled x' + str(a.scale):>14}")
    row('map side', lambda p: f"{p['side_km']:.1f} km")
    row('nodes', lambda p: f"{p['nodes']}x{p['nodes']} @ {p['node_size']:.0f} m")
    row('height spacing (by category)', lambda p: ', '.join(f"{k} {v:.1f}" for k, v in p['spacing'].items()), 'm')
    row('height vertices', lambda p: f"{p['verts'] / 1e6:.1f} M")
    row('heights resident (RAM+VRAM)', lambda p: f"{p['heights_gb']:.2f} GB")
    row('  of it VRAM', lambda p: f"{p['height_vram_gb']:.2f} GB")
    row('load peak extra (CPU copies)', lambda p: f"+{p['peak_extra_gb']:.2f} GB")
    row('weight slices (cap 2048)', lambda p: f"{p['slices']}")
    row('weights (VRAM)', lambda p: f"{p['weights_gb']:.2f} GB")
    row('material texel', lambda p: f"{p['weight_texel']:.1f} m")
    row('navmesh faces', lambda p: f"{p['nav_faces'] / 1e6:.2f} M")
    row('navmesh RAM', lambda p: f"{p['nav_gb']:.2f} GB")
    d_ram = (new['heights_gb'] - new['height_vram_gb'] - (today['heights_gb'] - today['height_vram_gb'])) + (new['nav_gb'] - today['nav_gb'])
    d_vram = (new['height_vram_gb'] - today['height_vram_gb']) + (new['weights_gb'] - today['weights_gb'])
    print(f"\n  projected private: {TODAY_PRIVATE_GB[0] + d_ram:.1f}-{TODAY_PRIVATE_GB[1] + d_ram:.1f} GB (today {TODAY_PRIVATE_GB[0]}-{TODAY_PRIVATE_GB[1]}; "
          f"terrain + navmesh {d_ram:+.2f} GB); load peak +{new['peak_extra_gb']:.1f} GB for a moment")
    print(f"  projected GPU dedicated: {TODAY_VRAM_GB + d_vram:.1f} GB (today ~{TODAY_VRAM_GB}; {d_vram:+.2f} GB) on an 8 GB RTX 4070 Laptop")
    warn = []
    if new['slices'] > SLICE_CAP: warn.append(f"{new['slices']} weight slices > {SLICE_CAP} (D3D11 texture-array cap): the scene will not load")
    if new['max_level'] > LEVEL_CAP: warn.append(f"heightmap level {new['max_level']} > {LEVEL_CAP} (engine clamp)")
    if new['nodes'] > NODE_CAP: warn.append(f"{new['nodes']} nodes a side > {NODE_CAP} (NodeCapPatch)")
    limit = 32767 * a.height_scale
    if new['height_max'] >= limit: warn.append(f"heights reach {new['height_max']:.0f} m >= ±{limit:.0f} m (PhysX int16 at scale {a.height_scale}): they wrap")
    if TODAY_VRAM_GB + d_vram > 7.0: warn.append(f"GPU dedicated {TODAY_VRAM_GB + d_vram:.1f} GB leaves under 1 GB of the 8 GB card")
    if new['side_km'] > 200: warn.append('map wider than the patched 200 km position limit')
    print('\n'.join(['  WARNING: ' + w for w in warn]) if warn else '  limits: all within (slices, levels, nodes, heights, positions)')


if __name__ == '__main__':
    main()
