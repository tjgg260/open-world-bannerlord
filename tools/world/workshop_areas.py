"""The workshop areas of every streamed town, in world coordinates (workshops as real places).

A town scene marks each workshop's quarter with a `workshop_N` prefab (sp_editor_spawnpoints.xml): a WorkshopAreaMarker
(AreaIndex N, AreaRadius, tag `workshop_area_marker`). Native WorkshopMissionHandler (SandBox) takes every `shop_prop`
entity (kinds a-f) inside a marker's radius and swaps it for the prop mesh of that workshop's type (WorkshopType.PropMeshName1..6),
and every `shop_sign` entity for the type's sign mesh, so a town's quarters show what its workshops make. The bake keeps
the markers as rows of native_props_<world>.tsv (prefab + world frame) -- and the shop_prop / shop_sign rows -- but the
radius is lost: the prefab's default is 4 m, the scene's instances override it (Epicrotea's: 25 m), and the bake's strip of
script components (bake_entities.STRIP_SCRIPTS) takes the instance's script block with it. This reads the radius back from
each settlement's own scene.xscene (a text scan, a second a scene), and lists the markers.

Writes native_workshops_<world>.tsv: settlement, area index, x, y, z, radius (the scene's AreaRadius times the row's scale).
Read at run time by Gameplay/Alive/WorkshopLook.cs (switch workshop_look). The bake itself is not touched: its entities keep
no running WorkshopAreaMarker (the custom battle's deployment crashed on the markers natively loaded).

  python -I workshop_areas.py <module dir> <world scene> [--naval]
"""
import glob
import math
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import settlement_spots as sps  # noqa: E402

NL, TAB = chr(10), chr(9)
ENTITY = re.compile(r'<game_entity\s+prefab="(workshop_\d+)"[^>]*>(.*?)</game_entity>', re.S)
VAR = re.compile(r'<variable\s+name="(AreaRadius|AreaIndex)"\s+value="([^"]*)"')


def default_of(defn, name, fallback):
    for s in defn.iter('script'):
        if s.get('name') == 'WorkshopAreaMarker':
            for v in s.iter('variable'):
                if v.get('name') == name:
                    return float(v.get('value'))
    return fallback


def xscene_of(game_modules, scene):
    for p in glob.glob(os.path.join(game_modules, '*', 'SceneObj', scene, 'scene.xscene')):
        return p
    return None


def overrides(path):
    """{prefab: (index or None, radius or None)} of the scene's workshop markers' instance overrides."""
    out = {}
    with open(path, encoding='utf-8', errors='replace') as fh:
        text = fh.read()
    for m in ENTITY.finditer(text):
        got = {k: float(v) for k, v in VAR.findall(m.group(2))}
        out[m.group(1)] = (int(got['AreaIndex']) if 'AreaIndex' in got else None, got.get('AreaRadius'))
    return out


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    module_dir, world = args[0], args[1]
    naval = '--naval' in sys.argv
    game_modules = os.path.dirname(os.path.abspath(module_dir))
    defs = sps.prefab_defs(game_modules, naval)
    markers = {n: (int(default_of(d, 'AreaIndex', -1)), default_of(d, 'AreaRadius', 4.0)) for n, d in defs.items()
               if re.fullmatch(r'workshop_\d+', n) and default_of(d, 'AreaIndex', -1) >= 0}
    scene_of = {}
    with open(os.path.join(module_dir, f'native_settlements_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\r\n').split(TAB)
            if len(f) > 8:
                scene_of[f[0]] = f[8]
    over, lines, towns, missing = {}, [], set(), 0
    with open(os.path.join(module_dir, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\r\n').split(TAB)
            if len(f) < 16 or f[0] != 'prefab' or f[1] not in markers:
                continue
            if 'c' not in (f[16] if len(f) > 16 else 'cs'):
                continue                               # siege-only
            town = f[15]
            if town not in over:
                p = xscene_of(game_modules, scene_of.get(town, ''))
                over[town] = overrides(p) if p else {}
            index, radius = markers[f[1]]
            o_index, o_radius = over[town].get(f[1], (None, None))
            if o_radius is None:
                missing += 1
            v = [float(x) for x in f[2:14]]
            scale = math.sqrt(sum(x * x for x in v[3:6])) or 1.0
            lines.append(TAB.join([town, str(o_index if o_index is not None else index), f'{v[0]:.3f}', f'{v[1]:.3f}', f'{v[2]:.3f}',
                                   f'{(o_radius if o_radius is not None else radius) * scale:.2f}']))
            towns.add(town)
    lines.sort()
    with open(os.path.join(module_dir, f'native_workshops_{world}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(lines) + NL)
    print(f'{len(lines)} workshop areas in {len(towns)} settlements ({missing} without an instance radius: the prefab default)')


if __name__ == '__main__':
    main()
