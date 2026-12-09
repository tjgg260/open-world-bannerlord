"""The alleys of every streamed town, in world coordinates (VC4: alleys in place).

A town's alleys are areas of its centre scene: `common_area_N` prefabs (sp_editor_spawnpoints.xml) holding a
CommonAreaMarker (AreaIndex N, AreaRadius). Native MissionAgentHandler takes every npc_common / npc_common_limited /
sp_guard / sp_guard_unarmed / sp_notable point within a marker's radius for that alley (Settlement.Alleys[N - 1], tag
`alley_N`): the gang stands there. The bake keeps the markers only as rows of native_props_<world>.tsv (prefab + world
frame); this lists them.

Writes native_alleys_<world>.tsv: settlement, area index, x, y, z, radius (the prefab's AreaRadius times the row's scale).

  python -I alley_areas.py <module dir> <world scene> [--naval]
"""
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import settlement_spots as sps  # noqa: E402

NL, TAB = chr(10), chr(9)


def marker_radius(defn, default=12.0):
    for s in defn.iter('script'):
        if s.get('name') == 'CommonAreaMarker':
            for v in s.iter('variable'):
                if v.get('name') == 'AreaRadius':
                    return float(v.get('value'))
    return default


def marker_index(defn):
    for s in defn.iter('script'):
        if s.get('name') == 'CommonAreaMarker':
            for v in s.iter('variable'):
                if v.get('name') == 'AreaIndex':
                    return int(float(v.get('value')))
    return None


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    module_dir, world = args[0], args[1]
    naval = '--naval' in sys.argv
    defs = sps.prefab_defs(os.path.dirname(os.path.abspath(module_dir)), naval)
    markers = {n: (marker_index(d), marker_radius(d)) for n, d in defs.items()
               if n.startswith('common_area_') and marker_index(d) is not None}
    lines, towns = [], set()
    with open(os.path.join(module_dir, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\r\n').split(TAB)
            if len(f) < 16 or f[0] != 'prefab' or f[1] not in markers:
                continue
            if 'c' not in (f[16] if len(f) > 16 else 'cs'):
                continue                               # siege-only
            v = [float(x) for x in f[2:14]]
            scale = math.sqrt(sum(x * x for x in v[3:6])) or 1.0
            index, radius = markers[f[1]]
            lines.append(TAB.join([f[15], str(index), f'{v[0]:.3f}', f'{v[1]:.3f}', f'{v[2]:.3f}', f'{radius * scale:.2f}']))
            towns.add(f[15])
    lines.sort()
    with open(os.path.join(module_dir, f'native_alleys_{world}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(lines) + NL)
    print(f'{len(lines)} alley areas in {len(towns)} settlements')


if __name__ == '__main__':
    main()
