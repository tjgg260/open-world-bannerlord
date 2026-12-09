"""The prison-break layer of every dungeon scene (VC4: the prison break in place).

A town's or castle's prison (settlements.xml Location id="prison": <culture>_dungeon_stealth) has a `prison_break`
scene level that SandBoxMissions.OpenPrisonBreakMission loads instead of the civilian one. stream_interiors.py cuts
the civilian level into the dungeon pocket; this lists what the break adds, in the same local frame (the scene's
sp_player at the origin, no rotation):
  P scene x y z rotz                        sp_prison_break: where the player comes in
  R scene x y z rotz                        sp_prison_break_prisoner: the prisoner's place
  G scene area point group x y z rotz wait  DynamicPatrolAreaParent > UsablePlace > PatrolPoint (SpawnGroupTag
                                            stealth_agent: the 8 guards; prison_break_reinforcement_point: phase 2);
                                            a guard walks its area's points in Index order, waiting `wait` s at each
  D scene prefab x y z                      a civilian-level door, bars or cell gate standing where the break level
                                            has an open one (the prisoner's cell): the pocket's copy is taken away

Writes <module dir>/native_prisonbreak.tsv (scene-local: one file for every world).

  python -I prison_break_spots.py <module dir> [--naval]
"""
import glob
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

NL, TAB = chr(10), chr(9)
DOORISH = re.compile(r'(door|bars|cell|gate)', re.I)


def frame(e):
    tr = e.find('transform')
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')] if tr is not None and tr.get('position') else [0.0, 0.0, 0.0]
    rz = float(tr.get('rotation_euler', '0,0,0').split(',')[2]) if tr is not None and tr.get('rotation_euler') else 0.0
    return p, rz


def levels(e):
    lv = e.find('levels')
    return [l.get('name') for l in lv] if lv is not None else []


def scripts(e):
    sc = e.find('scripts')
    return [(s.get('name'), {v.get('name'): v.get('value') for v in s.iter('variable')}) for s in (sc if sc is not None else [])]


def children(e):
    ch = e.find('children')
    return [c for c in (ch if ch is not None else []) if c.tag == 'game_entity']


def compose(p, rz, child):
    (cp, crz) = frame(child)
    c, s = math.cos(rz), math.sin(rz)
    return [p[0] + c * cp[0] - s * cp[1], p[1] + s * cp[0] + c * cp[1], p[2] + cp[2]], rz + crz


def scene_rows(scene, path):
    root = ET.parse(path).getroot()
    ents = [e for e in root.find('entities') if e.tag == 'game_entity']
    sp = next((e for e in ents if e.get('prefab') == 'sp_player'), None)
    if sp is None:
        return []
    a = frame(sp)[0]
    rows, pb_doors, civ_doors = [], [], []

    def loc(p):
        return [p[0] - a[0], p[1] - a[1], p[2] - a[2]]
    area = 0
    for e in ents:
        lv = levels(e)
        name = e.get('prefab') or e.get('name') or ''
        p, rz = frame(e)
        if e.get('prefab') == 'sp_prison_break':
            rows.append(['P', scene, *[f'{v:.3f}' for v in loc(p)], f'{rz:.4f}'])
        elif e.get('prefab') == 'sp_prison_break_prisoner':
            rows.append(['R', scene, *[f'{v:.3f}' for v in loc(p)], f'{rz:.4f}'])
        elif any(n == 'DynamicPatrolAreaParent' for n, _ in scripts(e)):
            area += 1
            for place in children(e):
                pp, prz = compose(p, rz, place)
                for pt in children(place):
                    q, qrz = compose(pp, prz, pt)
                    for n, var in scripts(pt):
                        if n != 'PatrolPoint':
                            continue
                        rows.append(['G', scene, str(area), var.get('Index', '0'), var.get('SpawnGroupTag', ''),
                                     *[f'{v:.3f}' for v in loc(q)], f'{qrz:.4f}', var.get('WaitDuration', '0')])
        elif DOORISH.search(name):
            if 'prison_break' in lv and 'civilian' not in lv:
                pb_doors.append(p)
            elif 'civilian' in lv and 'prison_break' not in lv:
                civ_doors.append((name, p))
    for (name, p) in civ_doors:
        if any((p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2 < 16.0 and abs(p[2] - q[2]) < 3.0 for q in pb_doors):
            rows.append(['D', scene, name, *[f'{v:.3f}' for v in loc(p)]])
    return rows


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    module_dir = args[0]
    game_modules = os.path.dirname(os.path.abspath(module_dir))
    mods = ('Native', 'SandBoxCore', 'SandBox') + (('NavalDLC',) if '--naval' in sys.argv else ())
    scenes = set()
    for m in mods:
        f = os.path.join(game_modules, m, 'ModuleData', 'settlements.xml')
        if os.path.exists(f):
            scenes.update(re.findall(r'id="prison"\s+scene_name="([^"]+)"', open(f, encoding='utf-8').read()))
    rows = []
    for scene in sorted(scenes):
        path = next((p for m in mods for p in glob.glob(os.path.join(game_modules, m, 'SceneObj', scene, 'scene.xscene'))), None)
        if path is None:
            print(f'{scene}: no scene file')
            continue
        r = scene_rows(scene, path)
        kinds = {k: sum(1 for x in r if x[0] == k) for k in 'PRGD'}
        print(f'{scene}: {kinds}')
        if kinds['P'] and kinds['R']:
            rows.extend(r)
    with open(os.path.join(module_dir, 'native_prisonbreak.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(TAB.join(r) for r in rows) + NL)
    print(f'{len(rows)} rows')


if __name__ == '__main__':
    main()
