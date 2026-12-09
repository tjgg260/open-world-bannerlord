"""Native spawn spots of every streamed settlement, in world coordinates: where its cast stands.

A town scene's people come from spawn-point prefabs (sp_editor_spawnpoints.xml: sp_tavernkeeper, sp_merchant,
sp_notables_parent, sp_npc_musicians_d, ...): each spot is an entity with a UsablePlace (or Chair) script and tags such
as `sp_notable_merchant`, `npc_common`, `spawnpoint_tavernkeeper`, often nested in sets. MissionAgentHandler finds them
by tag. In the streamed world those tags are gone -- the bake's cwe_c / cwe_cs `<tags>` element replaced the prefab
roots' tags (SIEGE_AUDIT.md item 9) and the bake strips UsablePlace / AnimationPoint / Chair -- but every spawn prop
is still a row of native_props_<world>.tsv (prefab + world frame). This expands each row through its prefab definition
into concrete spots.

Writes native_spots_<world>.tsv: settlement, x, y, z, facing x, facing y, tags (comma separated), prefab of the row,
spot entity name. (Interiors keep their own tags: InteriorInfo.Spots.)

  python -I settlement_spots.py <module dir> <world scene> [--naval]
"""
import glob
import math
import os
import sys
import xml.etree.ElementTree as ET

NL, TAB = chr(10), chr(9)
SPOT_SCRIPTS = ('UsablePlace', 'Chair', 'AnimationPoint', 'SmithingMachine', 'PatrolArea')


def prefab_defs(game_modules, naval):
    defs = {}
    for m in ('Native', 'SandBoxCore', 'SandBox') + (('NavalDLC',) if naval else ()):
        for f in glob.glob(os.path.join(game_modules, m, 'Prefabs', '**', '*.xml'), recursive=True):
            try:
                root = ET.parse(f).getroot()
            except ET.ParseError:
                continue
            for e in root:
                if e.tag == 'game_entity' and e.get('name'):
                    defs[e.get('name')] = e
    return defs


def _local(e):
    """3x3 rotation (columns s, f, u) and position of an entity's transform (euler applied z, then x, then y is not
    needed here: spawn prefabs only turn about z)."""
    tr = e.find('transform')
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')] if tr is not None and tr.get('position') else [0.0, 0.0, 0.0]
    rz = float(tr.get('rotation_euler', '0,0,0').split(',')[2]) if tr is not None and tr.get('rotation_euler') else 0.0
    c, s = math.cos(rz), math.sin(rz)
    return [[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]], p


def _mul(R, v):
    return [sum(R[i][k] * v[k] for k in range(3)) for i in range(3)]


def _mulm(A, B):
    return [[sum(A[i][k] * B[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def spots(e, R, p, out, top=True):
    """Every tagged spot under e (frame R, p in world)."""
    tags = [t.get('name') for t in (e.find('tags') if e.find('tags') is not None else [])]
    scripts = [s.get('name') for s in (e.find('scripts') if e.find('scripts') is not None else [])]
    if tags and any(s in SPOT_SCRIPTS for s in scripts):
        f = _mul(R, [0.0, 1.0, 0.0])
        n = math.hypot(f[0], f[1]) or 1.0
        out.append((p, (f[0] / n, f[1] / n), tags, e.get('name', '')))
    ch = e.find('children')
    for c in (ch if ch is not None else []):
        if c.tag != 'game_entity':
            continue
        Rc, pc = _local(c)
        spots(c, _mulm(R, Rc), [p[i] + _mul(R, pc)[i] for i in range(3)], out, False)


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    module_dir, world = args[0], args[1]
    naval = '--naval' in sys.argv
    defs = prefab_defs(os.path.dirname(os.path.abspath(module_dir)), naval)
    lines, per, kinds = [], {}, {}
    with open(os.path.join(module_dir, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\r\n').split(TAB)
            if len(f) < 16 or f[0] != 'prefab' or not f[1].startswith('sp_') or f[1] not in defs:
                continue
            if 'c' not in (f[16] if len(f) > 16 else 'cs'):
                continue                               # siege-only props
            v = [float(x) for x in f[2:14]]
            pos = v[0:3]
            cols = [v[3:6], v[6:9], v[9:12]]           # s, f, u axes (scaled)
            scale = [math.sqrt(sum(x * x for x in c)) or 1.0 for c in cols]
            R = [[cols[j][i] / scale[j] for j in range(3)] for i in range(3)]
            found = []
            spots(defs[f[1]], R, pos, found)
            for (p, fw, tags, name) in found:
                lines.append(TAB.join([f[15], f'{p[0]:.3f}', f'{p[1]:.3f}', f'{p[2]:.3f}', f'{fw[0]:.3f}', f'{fw[1]:.3f}',
                                       ','.join(tags), f[1], name]))
                per[f[15]] = per.get(f[15], 0) + 1
                for t in tags:
                    kinds[t] = kinds.get(t, 0) + 1
    # A city's block spots (city_build.py, CITIES_PEOPLE_CONTRACT.md 2): rows of their own with the district as a tenth column.
    city = os.path.join(module_dir, f'native_city_spots_{world}.tsv')
    if os.path.exists(city):
        with open(city, encoding='utf-8') as fh:
            rows = [ln.rstrip('\r\n') for ln in fh if ln.strip() and not ln.startswith('#')]
        lines += rows
        for r in rows:
            per[r.split(TAB)[0]] = per.get(r.split(TAB)[0], 0) + 1
        print(f'{len(rows)} city district spots appended ({os.path.basename(city)})')
    with open(os.path.join(module_dir, f'native_spots_{world}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(lines) + NL)
    print(f'{len(lines)} spots in {len(per)} settlements; town_EN1 {per.get("town_EN1", 0)}')
    print('most common tags:', ', '.join(f'{k} {v}' for k, v in sorted(kinds.items(), key=lambda kv: -kv[1])[:40]))


if __name__ == '__main__':
    main()
