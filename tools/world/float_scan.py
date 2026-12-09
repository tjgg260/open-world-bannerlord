"""Floating props after the world bake: per settlement, the kept root entities that stand clear of their scene's own
ground with nothing kept under them, and the dropped entities that probably held them up.

The bake (bake_entities.settlement_group) keeps a settlement's peacetime roots inside its own-ground footprint and drops
far backdrops (settlements.FAR_BACKDROP: outer meshes, horizon, editor helpers), mission-only prefabs and roots outside
the footprint. A prop that natively rests on one of those -- castle_B8's ruins on its outer_mesh_a crag -- is left in
the air. Offline, without mesh geometry, "resting on" is a guess from origins:

  float       a kept root whose origin is more than --min-float m above the scene's own terrain (harvest heights)
  supported   a kept root with a structural kept neighbour under it: origin within --reach m sideways and between 40 m
              below and 0.5 m above (walls, towers, houses, rocks, platforms ...), or itself a hanging / wall-mounted
              kind (torches, banners, lamps, signs, beams) -- those float by design
  suspect     a float that is not supported; its likely support is the nearest dropped entity below it whose class
              can carry props: an outer mesh / backdrop within --outer-reach m, or a dropped rock, cliff or terrain
              piece within --reach m

  python -I float_scan.py <game Modules dir> <world module dir> [--only id,id] [--min-float 1] [--tsv out.tsv]

Writes float_scan_<world>.tsv (one line per suspect) next to the module data unless --tsv says otherwise, and prints
a per-settlement summary sorted by suspects.
"""
import argparse
import math
import os
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import bake_entities as be  # noqa: E402
import settlements as stl  # noqa: E402



def classify(st, scene_obj_dirs):
    """Every root of the settlement's scene: (state, key, x, y, z) with state kept / dropped / outside / variant."""
    bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)   # (its own wall level)
    out = []
    for text in roots:
        e = ET.fromstring(text)
        x, y, z, _ = be._pos(e)
        key = be.entity_key(e)
        if not civ(be._mask(e, bits)):
            state = 'variant'
        elif be._drop(e):
            state = 'dropped'
        elif (e.get('prefab') or e.find('children') is None) and not be._inside(st, x, y):
            state = 'outside'
        else:
            state = 'kept'
        out.append((state, key, x, y, z, bool(e.get('prefab') or e.find('children') is None)))
    return out


def scan(st, rows, min_float, reach, outer_reach):
    """Suspects (bake_entities.unsupported over min_float m, anywhere) and what the bake drops of them (over
    FLOAT_DROP m beyond the walled radius), each with its likely dropped carrier."""
    kept = [r for r in rows if r[0] == 'kept']
    gone = [r for r in rows if r[0] in ('dropped', 'outside')]
    stats = Counter(kept=len(kept), dropped=sum(1 for r in gone if r[0] == 'dropped'),
                    outside=sum(1 for r in gone if r[0] == 'outside'))
    items = [(r[1], r[2], r[3], r[4], r[5]) for r in kept]
    sus = be.unsupported(st, items, min_float, reach)
    carriers = [(g[1], g[2], g[3], g[4], g[0]) for g in gone if be.CARRIER.search(g[1])]
    baked_out = {i for i in set(be.unsupported(st, items, be.FLOAT_DROP, reach, beyond=st.radius)) |
                 set(be.unsupported(st, items, be.FLOAT_DROP_WALLED, reach))
                 if be.FLOAT_DROPPABLE.search(kept[i][1]) and not be.FLOAT_KEEP.search(kept[i][1])
                 and be.carrier_under(carriers, kept[i][2], kept[i][3], kept[i][4], reach, outer_reach)}
    suspects = []
    for i in sus:
        r = kept[i]
        lift = float(r[4] - st.scene_height(r[2], r[3]))
        b = be.carrier_under(carriers, r[2], r[3], r[4], reach, outer_reach)
        best = (b[0], (b[1][4], b[1][0])) if b else None
        stats['suspect'] += 1
        stats['suspect_6m'] += lift > 6.0
        stats['bake_drops'] += i in baked_out
        stats['suspect_on_dropped'] += best is not None
        suspects.append(dict(key=r[1], x=r[2], y=r[3], z=r[4], lift=lift, dropped_by_bake=i in baked_out,
                             support=(f'{best[1][0]} {best[1][1]} at {best[0]:.0f} m' if best else '')))
    return suspects, stats


def load_towns(G, M, naval):
    """The settlements as build_native_scene places them for the whole War Sails map (cwe_naval_full's flags)."""
    import nmg
    import rnm
    meta_file = 'world_meta_cells_naval_full.txt' if os.path.exists(os.path.join(M, 'world_meta_cells_naval_full.txt')) else 'world_meta_naval.txt'
    meta = dict(l.strip().split('=', 1) for l in open(os.path.join(M, meta_file)) if '=' in l)
    dirs = stl.scene_obj_dirs_for(G, naval)
    stl.load_wall_levels(M, 'cwe_naval_full')   # the build's own wall levels, so the scan reads the variant that was baked
    towns = stl.load(G, M, float(meta.get('scale', 10)), dirs, nmg, rnm, None, naval=naval, ports=naval,
                     naval_positions='dlc' if naval else 'base')   # the War Sails map's own positions, as the build
    stl.relax(towns, blend=300.0)
    size = 16 * 3256.0
    towns = [t for t in towns if t.radius < t.world[0] < size - t.radius and t.radius < t.world[1] < size - t.radius]
    placed = []
    for t in sorted(towns, key=lambda t: {'town': 0, 'castle': 1, 'village': 2, 'port': 3}[t.kind]):
        if all(np.hypot(t.world[0] - o.world[0], t.world[1] - o.world[1]) > t.radius + o.radius + 80.0 for o in placed):
            placed.append(t)
    stl.set_surroundings(placed, max_blend=120.0)
    return placed, dirs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--only', default=None)
    ap.add_argument('--min-float', type=float, default=1.0)
    ap.add_argument('--reach', type=float, default=12.0)
    ap.add_argument('--outer-reach', type=float, default=600.0)
    ap.add_argument('--tsv', default=None)
    ap.add_argument('--no-naval', action='store_true')
    a = ap.parse_args()
    naval = not a.no_naval
    be.KNOWN_PREFABS = be.known_prefabs(a.module_dir, naval)
    towns, dirs = load_towns(a.game_modules, a.module_dir, naval)
    n_sup = stl.apply_supports(towns, a.module_dir, dirs)   # as the builder does: known crags laid into the ground first
    if n_sup:
        print(f'outer-mesh ground laid into {n_sup} settlements (support_meshes/)')
    if a.only:
        want = set(a.only.split(','))
        towns = [t for t in towns if t.id in want]
    lines, summary = [], []
    total = Counter()
    for t in towns:
        sus, stats = scan(t, classify(t, dirs), a.min_float, a.reach, a.outer_reach)
        total.update(stats)
        summary.append((stats['suspect'], t, stats, sus))
        for s in sus:
            lines.append(f"{t.id}\t{t.scene}\t{s['key']}\t{s['x']:.1f}\t{s['y']:.1f}\t{s['z']:.1f}\t{s['lift']:.1f}\t{'dropped' if s['dropped_by_bake'] else 'kept'}\t{s['support']}")
    out = a.tsv or os.path.join(a.module_dir, f'float_scan_{a.world}.tsv')
    with open(out, 'w', encoding='utf-8', newline='') as fh:
        fh.write('settlement\tscene\tentity\tx\ty\tz\tabove_ground\tbake\tlikely_support\n' + ''.join(l + '\n' for l in lines))
    print(f'{len(towns)} settlements: {total["kept"]} kept roots, {total["suspect"]} suspects (over {a.min_float:.0f} m '
          f'above their ground, nothing kept under them) ({total["suspect_6m"]} over 6 m), '
          f'{total["suspect_on_dropped"]} of them over a dropped carrier, {total["bake_drops"]} dropped by the bake (> '
          f'{be.FLOAT_DROP:.0f} m beyond the walls, > {be.FLOAT_DROP_WALLED:.0f} m inside, over a dropped carrier); {sum(1 for s in summary if s[0])} settlements with suspects -> {out}')
    for n, t, stats, sus in sorted(summary, key=lambda s: -s[0])[:40]:
        if not n:
            break
        sup = Counter(s['support'].split(' at ')[0] for s in sus if s['support'])
        print(f'  {t.id:28s} {t.scene:34s} suspects {n:4d} (over 6 m {stats["suspect_6m"]}, bake drops {stats["bake_drops"]}, on dropped {stats["suspect_on_dropped"]}), worst '
              f'{max(s["lift"] for s in sus):.0f} m; carriers: {", ".join(f"{k} x{v}" for k, v in sup.most_common(3))}')


if __name__ == '__main__':
    main()
