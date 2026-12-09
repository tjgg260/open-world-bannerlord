"""Where each activity sits along the valley's roads, offline (R-125, the relay's valley RPG brief 2026-11-24; tools/design/VALLEY_ACTIVITIES.md).

    python -I valley_census.py <module dir> <scene> <landuse.npy> <landuse.json> --work <land_work.tsv> [--from town_V1] [--md out.md]

For every road out of a town (the road table's roads) and the R1 loop, ridden at 8 m/s, per activity:
  share     of the road's length with the activity within its reach
  longest   the longest stretch of road with none of it in reach, in seconds
  woods     the painted woods (woods_table.py) within 150 m: game (deer, boar), hunters, and the wolves at dusk
  water     S5's water, the module's river ribbons and water planes within 140 m: Fishing.PitchFar, a fisher's pitch is looked for 70-140 m ahead
  ruins     a deserted house or hamlet within 60 m (an old holder's ruin: land_left), a pass each
  shrines   a cross, shrine or chapel within 60 m (land cross, custom_assets)
  work      a gang at work within 150 m on Summer 2 at 08, 12 and 17 h (S5's land_work)
A census, not a count of what a ride was told: what the game finds depends on the hour, the season and the arbiter; the retained rides give that.
Reaches are the game's own numbers, named in the code that uses them. Nothing is placed: where an activity is missing the question is for the model.
"""
import argparse
import collections
import importlib.util
import json
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


rt = load('rt', os.path.join(HERE, 'road_table.py'))
rm, clp = rt.rm, rt.clp
PACE = 8.0
WOODS, WATER = 150.0, 140.0
NEAR = 60.0
SHRINE_NAMES = ('cwe_wayside_cross', 'cwe_idol', 'cwe_runestone', 'cwe_ovoo', 'cwe_standing_stone', 'cwe_chapel', 'cwe_zawiya')


def within(mask, sp, samples, reach):
    """For each sample, is any cell of mask within reach metres? The raster's rows are y, columns x, a cell's centre at ((j + .5) sp, (i + .5) sp)."""
    n = int(math.ceil(reach / sp))
    h, w = mask.shape
    offs = [(di, dj) for di in range(-n, n + 1) for dj in range(-n, n + 1) if math.hypot(di, dj) * sp <= reach + sp * 0.5]
    out = []
    for sx, sy, _ in samples:
        j, i = int(sx // sp), int(sy // sp)
        hit = False
        for di, dj in offs:
            a, b = i + di, j + dj
            if 0 <= a < h and 0 <= b < w and mask[a, b]:
                hit = True
                break
        out.append(hit)
    return out


def stats(flags, samples, total_m):
    """(share, longest empty stretch in seconds, patches) of a road's samples with the activity in reach."""
    if not samples:
        return 0.0, 0.0, 0
    step = total_m / max(1, len(samples) - 1)
    share = sum(flags) / len(flags)
    longest = run = 0.0
    patches, prev = 0, False
    for f in flags:
        if f:
            run = 0.0
            if not prev:
                patches += 1
        else:
            run += step / PACE
            longest = max(longest, run)
        prev = f
    return share, longest, patches


def point_flags(samples, points, reach):
    """Is a point within reach of the ride at each sample (a point of the table, any pass); and how many passes are there."""
    flags = [False] * len(samples)
    passes = 0
    for x, y in points:
        ats = rt.passes(samples, x, y, reach)
        passes += len(ats)
        for sx, sy, at in samples:
            pass
    for x, y in points:
        for k, (sx, sy, _) in enumerate(samples):
            if abs(sx - x) <= reach and abs(sy - y) <= reach and math.hypot(sx - x, sy - y) <= reach:
                flags[k] = True
    return flags, passes


def read_woods(path):
    """The woods table (woods_table.py) as a boolean mask and its cell: row i the strip of y, column j of x."""
    rows, cell = [], 25.0
    for ln in open(path, encoding='utf-8'):
        ln = ln.strip()
        if ln.startswith('# land_woods'):
            cell = float(ln.split('cell=')[1].split()[0])
        elif ln and not ln.startswith('#'):
            rows.append([c == '1' for c in ln])
    return np.array(rows, dtype=bool), cell


def read_water(module, scene):
    """The module's own water: the river ribbons' cross-sections (a point and a half width) and the planes (a body of water, sampled every 20 m)."""
    pts = []
    path = os.path.join(module, f'water_ribbons_{scene}.tsv')
    if os.path.exists(path):
        for ln in open(path, encoding='utf-8'):
            f = ln.rstrip(chr(10)).split(chr(9))
            if ln.startswith('#') or len(f) < 6:
                continue
            try:
                pts.append((float(f[3]), float(f[4]), float(f[5]) / 2.0))
            except ValueError:
                pass
    path = os.path.join(module, f'water_planes_{scene}.tsv')
    if os.path.exists(path):
        for ln in open(path, encoding='utf-8'):
            f = ln.rstrip(chr(10)).split(chr(9))
            if ln.startswith('#') or len(f) < 5:
                continue
            try:
                x, y, w, h = float(f[0]), float(f[1]), float(f[3]), float(f[4])
            except ValueError:
                continue
            for i in range(int(w // 20) + 1):
                for j in range(int(h // 20) + 1):
                    pts.append((x - w / 2 + i * 20.0, y - h / 2 + j * 20.0, 10.0))
    return pts


def water_flags(samples, pts, reach):
    """Is water within reach of a sample: a ribbon or plane point, its own half width added."""
    flags = [False] * len(samples)
    for x, y, half in pts:
        r = reach + half
        for k, (sx, sy, _) in enumerate(samples):
            if not flags[k] and abs(sx - x) <= r and abs(sy - y) <= r and math.hypot(sx - x, sy - y) <= r:
                flags[k] = True
    return flags


def read_shrines(module, scene):
    out = []
    path = os.path.join(module, f'custom_assets_{scene}.tsv')
    if not os.path.exists(path):
        return out
    for ln in open(path, encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if ln.startswith('#') or len(f) < 3:
            continue
        if any(f[0] == n or f[0].startswith(n + '_') for n in SHRINE_NAMES):
            try:
                out.append((float(f[1]), float(f[2])))
            except ValueError:
                pass
    return out


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('landuse')
    ap.add_argument('landuse_json')
    ap.add_argument('--work')
    ap.add_argument('--woods', help='the woods table (woods_table.py): the painted woods, what the wildlife planner will see; else the land use classes wood and managed_wood')
    ap.add_argument('--from', dest='town', default='town_V1')
    ap.add_argument('--valley', default='1046,2115,5283,7467')
    ap.add_argument('--only-valley', action='store_true')
    ap.add_argument('--md')
    a = ap.parse_args(argv)
    meta = json.load(open(a.landuse_json, encoding='utf-8'))
    classes = meta['classes']
    sp = float(meta['sp'])
    lu = np.load(a.landuse)
    wood = np.isin(lu, [classes.index('wood'), classes.index('managed_wood')])
    water = lu == classes.index('water')
    woods_mask, woods_cell = read_woods(a.woods) if a.woods else (wood, sp)
    mp = dict(kv.split('=') for kv in rm.rows(os.path.join(a.module, f'native_scene_map_{a.scene}.txt')) if '=' in kv)
    nodes, adj = rt.graph_ids(a.module, a.scene, float(mp['cx0']), float(mp['cy0']))
    places, _ = clp.read(os.path.join(a.module, f'land_places_{a.scene}.tsv'))
    ruins = [(float(r['x']), float(r['y'])) for r in places if r['kind'] in ('deserted', 'deserted_hamlet')]
    crosses = [(float(r['x']), float(r['y'])) for r in places if r['kind'] == 'cross'] + read_shrines(a.module, a.scene)
    work = rt.read_work(a.work) if a.work else []
    ribbons = read_water(a.module, a.scene)
    gate = {}
    for n, (x, y, s) in nodes.items():
        if s:
            gate.setdefault(s, (n, x, y))
    tx, ty = gate[a.town][1:]
    v = tuple(float(x) for x in a.valley.split(','))
    rows = []

    def measure(name, legs, outside=False):
        pts = [p for _, _, pl in legs for p in pl]
        samples, total = rm.sample(pts, 10.0)
        wf = within(woods_mask, woods_cell, samples, WOODS)
        af = [x or y for x, y in zip(within(water, sp, samples, WATER), water_flags(samples, ribbons, WATER))]
        rf, rpass = point_flags(samples, ruins, NEAR)
        cf, cpass = point_flags(samples, crosses, NEAR)
        gangs, wk = 0.0, [False] * len(samples)
        if work:
            hits = []
            for day in (22, 24):
                for hour in rt.WORK_HOURS:
                    m, g = rt.work_marks(samples, work, day, hour)
                    hits.append(m)
                    gangs += len(g)
            wk = [any(h[i] for h in hits) for i in range(len(samples))]
            gangs /= len(hits)
        rows.append(dict(name=name + (' (outside the valley)' if outside else ''), km=total / 1000.0, minutes=total / PACE / 60.0,
                         woods=stats(wf, samples, total), water=stats(af, samples, total), ruins=stats(rf, samples, total) + (rpass,),
                         shrines=stats(cf, samples, total) + (cpass,), work=stats(wk, samples, total) + (gangs,)))

    for s, (n, x, y) in sorted(gate.items(), key=lambda kv: math.hypot(kv[1][1] - tx, kv[1][2] - ty)):
        if s == a.town or s.endswith('_port') or math.hypot(x - tx, y - ty) > 7000.0:
            continue
        inside = v[0] <= x <= v[2] and v[1] <= y <= v[3]
        if a.only_valley and not inside:
            continue
        legs = rt.route_with_ids(nodes, adj, gate[a.town][0], n)
        if legs:
            measure(s, legs, not inside)
    ids = ['town_V1', 'village_V6_2', 'village_V1_1', 'town_V1']
    legs = []
    for s0, s1 in zip(ids, ids[1:]):
        legs += rt.route_with_ids(nodes, adj, gate[s0][0], gate[s1][0]) or []
    if legs:
        measure('R1 (village_V6_2, village_V1_1, town_V1)', legs)

    def cell(t, extra=None):
        share, longest, patches = t[0], t[1], t[2]
        return f"{share * 100:.0f} % / {longest:.0f} s" + (f" / {t[3]}" if extra == 'passes' else '') + (f" / {t[3]:.1f} gangs" if extra == 'gangs' else '')

    head = ['road from Sargot to', 'km', 'woods: share / longest empty', 'water', 'ruins (every pass)', 'shrines, crosses', 'work gangs']
    lines = ['| ' + ' | '.join(head) + ' |', '|' + '---|' * len(head)]
    for r in sorted(rows, key=lambda r: (r['name'].startswith('R1'), r['km'])):
        lines.append('| ' + ' | '.join([r['name'], f"{r['km']:.1f}", cell(r['woods']), cell(r['water']), cell(r['ruins'], 'passes'), cell(r['shrines'], 'passes'), cell(r['work'], 'gangs')]) + ' |')
    text = '\n'.join(lines)
    print(text)
    for key in ('woods', 'water', 'ruins', 'shrines', 'work'):
        none = [r['name'] for r in rows if r[key][0] == 0.0]
        print(f"{key}: {len(rows) - len(none)} of {len(rows)} roads have it in reach somewhere; none on: {', '.join(none) or '-'}")
    if a.md:
        open(a.md, 'w', encoding='utf-8', newline='\n').write(text + '\n')
    return 0


if __name__ == '__main__':
    sys.exit(main())
