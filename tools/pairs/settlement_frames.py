"""Each settlement's native-scene -> open-world frame, recovered from the built world's own data (the pair harness).

The builder places a settlement's native scene in the world with a rotation theta about its navmesh centre and a level
offset dz (tools/world/settlements.py: Settlement.place / to_world, entity_rows), but writes neither into the module's
native_settlements_<world>.tsv. This recovers them without the builder: every root prop of the settlement is a row of
native_props_<world>.tsv (prefab + world frame, column 16 = owning settlement) and the same prop is a row of the
scene's harvest (harvest/<scene>/entities.tsv: prefab + scene frame). Pairing rows by prefab name, the rotation is the
mode of the per-pair axis-angle differences and the translation the mode of the per-pair offsets (mismatched pairs
scatter, matched ones agree), both refined as medians over the agreeing pairs.

Convention (the same as settlements.py: R = [[c, -s], [s, c]], counter-clockwise by theta):
    world_xy = (tx, ty) + R(theta) . scene_xy        world_z = scene_z + dz
which is to_world with (tx, ty) = world_centre - R . scene_centre. The C# side (src/AutoTestPair.cs) reads the
output and applies the same formula; a camera yaw given as a compass bearing in the scene becomes yaw - theta in the
world.

Writes frames.tsv (next to this file unless --out): settlement_id, scene, theta_deg, tx, ty, dz, pairs, rms_xy_m, rms_z_m.

  python -I tools/pairs/settlement_frames.py --world cwe_naval_full [--only town_EN1,...] [--module <dir>] [--out <file>]
"""
import argparse
import math
import os
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord'
TAB, NL = chr(9), chr(10)


def settlement_scenes(game):
    """settlement id -> centre scene, the DLC's settlements.xml over SandBox's (the naval world uses the DLC map)."""
    scenes = {}
    for module in ('SandBox', 'NavalDLC'):
        path = os.path.join(game, 'Modules', module, 'ModuleData', 'settlements.xml')
        if not os.path.exists(path):
            continue
        for s in ET.parse(path).getroot().iter('Settlement'):
            locs = s.find('Locations')
            for loc in (locs if locs is not None else []):
                if loc.get('id') in ('center', 'village_center', 'hideout_center'):
                    name = loc.get('scene_name') or loc.get('scene_name_1')
                    if name:
                        scenes[s.get('id')] = name
                    break
    return scenes


def world_props(module, world):
    """owner -> [(prefab, wx, wy, wz, ax, ay)] for root prefab rows; (ax, ay) the longest of the row's s/f axes."""
    rows = defaultdict(list)
    with open(os.path.join(module, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip(NL).split(TAB)
            if len(f) < 16 or f[0] != 'prefab':
                continue
            s = (float(f[5]), float(f[6]))
            fw = (float(f[8]), float(f[9]))
            ax = s if math.hypot(*s) >= math.hypot(*fw) else fw
            if math.hypot(*ax) < 0.2:
                continue
            rows[f[15]].append((f[1], float(f[2]), float(f[3]), float(f[4]), ax[0], ax[1], s if ax is s else fw))
    return rows


def scene_props(module, scene):
    """prefab -> [(ox, oy, oz, sx, sy, fx, fy)] for the harvest's root entities."""
    path = os.path.join(module, 'harvest', scene, 'entities.tsv')
    if not os.path.exists(path):
        return None
    by = defaultdict(list)
    with open(path, encoding='utf-8') as fh:
        header = fh.readline().rstrip(NL).split(TAB)
        col = {name: i for i, name in enumerate(header)}
        for line in fh:
            f = line.rstrip(NL).split(TAB)
            if len(f) < len(header) or not f[col['prefab']] or f[col['parent_is_root']] != '1':
                continue
            by[f[col['prefab']]].append(tuple(float(f[col[k]]) for k in ('ox', 'oy', 'oz', 'sx', 'sy', 'fx', 'fy')))
    return by


def wrap(a):
    return (a + math.pi) % (2 * math.pi) - math.pi


def solve(wrows, srows, max_instances=40):
    """(theta, tx, ty, dz, pairs, rms_xy, rms_z) or None."""
    cands = []   # (dtheta, wx, wy, wz, ox, oy, oz)
    for prefab, wx, wy, wz, ax, ay, axis in wrows:
        inst = srows.get(prefab)
        if not inst or len(inst) > max_instances:
            continue
        use_s = axis is not None and True
        for ox, oy, oz, sx, sy, fx, fy in inst:
            # The world row's longest axis was s or f; compare with the scene's same axis.
            hx, hy = (sx, sy) if abs(math.hypot(sx, sy) - math.hypot(ax, ay)) <= abs(math.hypot(fx, fy) - math.hypot(ax, ay)) else (fx, fy)
            if math.hypot(hx, hy) < 0.2:
                continue
            cands.append((wrap(math.atan2(ay, ax) - math.atan2(hy, hx)), wx, wy, wz, ox, oy, oz))
    if len(cands) < 3:
        return None
    # Rotation: the mode over 0.5 degree bins.
    bins = defaultdict(int)
    for c in cands:
        bins[round(math.degrees(c[0]) * 2)] += 1
    best = max(bins.items(), key=lambda kv: kv[1])[0] / 2.0
    th0 = math.radians(best)
    near = [c for c in cands if abs(wrap(c[0] - th0)) < math.radians(1.0)]
    theta = th0 + sorted(wrap(c[0] - th0) for c in near)[len(near) // 2]
    co, si = math.cos(theta), math.sin(theta)
    # Translation: the mode of world - R.scene over 0.5 m bins, then medians over the agreeing pairs.
    offs = []
    for _, wx, wy, wz, ox, oy, oz in near:
        offs.append((wx - (co * ox - si * oy), wy - (si * ox + co * oy), wz - oz))
    tb = defaultdict(int)
    for tx, ty, _ in offs:
        tb[(round(tx * 2), round(ty * 2))] += 1
    (bx, by), _ = max(tb.items(), key=lambda kv: kv[1])
    agree = [o for o in offs if abs(o[0] - bx / 2.0) < 0.6 and abs(o[1] - by / 2.0) < 0.6]
    if len(agree) < 3:
        return None
    med = lambda v: sorted(v)[len(v) // 2]
    tx, ty, dz = med([o[0] for o in agree]), med([o[1] for o in agree]), med([o[2] for o in agree])
    rms_xy = math.sqrt(sum((o[0] - tx) ** 2 + (o[1] - ty) ** 2 for o in agree) / len(agree))
    rms_z = math.sqrt(sum((o[2] - dz) ** 2 for o in agree) / len(agree))
    return theta, tx, ty, dz, len(agree), rms_xy, rms_z


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--module', default=os.path.join(GAME, 'Modules', 'CalradiaWorldEngine'))
    ap.add_argument('--game', default=GAME)
    ap.add_argument('--only', default='')
    ap.add_argument('--out', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), 'frames.tsv'))
    a = ap.parse_args()
    scenes = settlement_scenes(a.game)
    props = world_props(a.module, a.world)
    only = set(a.only.split(',')) if a.only else None
    lines = ['# settlement_id\tscene\ttheta_deg\ttx\tty\tdz\tpairs\trms_xy_m\trms_z_m',
             f'# world {a.world}: world_xy = (tx, ty) + R(theta) . scene_xy, world_z = scene_z + dz (tools/pairs/settlement_frames.py)']
    scene_cache = {}
    done = failed = 0
    for sid in sorted(props):
        if only and sid not in only:
            continue
        scene = scenes.get(sid)
        if scene is None:
            print(f'{sid}: no centre scene in settlements.xml', file=sys.stderr)
            failed += 1
            continue
        if scene not in scene_cache:
            scene_cache[scene] = scene_props(a.module, scene)
        srows = scene_cache[scene]
        if srows is None:
            print(f'{sid}: no harvest for {scene}', file=sys.stderr)
            failed += 1
            continue
        r = solve(props[sid], srows)
        if r is None:
            print(f'{sid} ({scene}): too few agreeing props', file=sys.stderr)
            failed += 1
            continue
        theta, tx, ty, dz, n, rxy, rz = r
        lines.append(f'{sid}\t{scene}\t{math.degrees(theta):.4f}\t{tx:.3f}\t{ty:.3f}\t{dz:.3f}\t{n}\t{rxy:.3f}\t{rz:.3f}')
        done += 1
    with open(a.out, 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(lines) + NL)
    print(f'{done} frames written to {a.out}' + (f', {failed} failed' if failed else ''))


if __name__ == '__main__':
    main()
