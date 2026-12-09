"""Add the texture lists' fillers to a world already built (TERRAIN_PER_PLACE.md section 16; a new build writes them itself).

python -I palette_fill.py <module with terrain_palettes_<scene>.txt and ModuleData/terrain_materials.xml> <folder holding SceneObj/<scene>> <scene> [modules folder, if not the module's parent]

Prints each season's list counts before and after, as season_census reads them. Touching these files drops the module's compiled terrain
shaders (its .cwe_stamp), so the next load of each season compiles cold. Stop if a game is running with that module.
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import ground_layers as gl
import terrain_materials as tm
import tpac

NL = chr(10)


def main(module, scene_root, scene, modules=None):
    modules = modules or os.path.dirname(os.path.abspath(module))
    index = tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
    with open(os.path.join(scene_root, 'SceneObj', scene, 'scene.xscene'), encoding='utf-8', errors='replace') as fh:
        layers = gl._layer_blocks(fh.read())
    pal_path = os.path.join(module, f'terrain_palettes_{scene}.txt')
    with open(pal_path, encoding='utf-8', newline='') as fh:
        lines = fh.read().split(NL)
    extras = [ln.split()[1] for ln in lines if ln.startswith('extra ')]
    mat_path = os.path.join(module, 'ModuleData', 'terrain_materials.xml')
    with open(mat_path, encoding='utf-8', errors='replace', newline='') as fh:
        mats = fh.read()
    blocks = {}
    for m in re.finditer(r'<terrain_material ([^>]*name="([^"]+)_(\d)"[^>]*)>(.*?)</terrain_material>', mats, re.S):
        blocks[m.group(2), int(m.group(3))] = (dict(re.findall(r'(\w+)="([^"]*)"', m.group(1))), dict(re.findall(r'<texture type="(\w+)" name="([^"]*)"', m.group(4))))
    low = len(extras) > tm.LOW_QUALITY_EXTRAS
    censuses = [tm.season_census([tm.merged(ly['xml'], s)[:2] for ly in layers], [blocks[b, k] for b in extras], index, low) for k, s in enumerate(tm.SEASONS)]
    for s, c in zip(tm.SEASONS, censuses):
        kinds = {}
        for k in c.values():
            kinds[k] = kinds.get(k, 0) + 1
        print(s, 'texture lists, now and filled:', *tm.lists_of(kinds))
    fills, short = tm.pick_fill(censuses, index)
    for f, px, n in fills:
        print('fill', f, px, n)
    for s in short:
        print('short:', s)
    lines = [ln for ln in lines if not ln.startswith('fill ')]
    at = max(k for k, ln in enumerate(lines) if ln.startswith('extra ')) + 1
    lines[at:at] = [f'fill {f} {px} cwe_fill_{n}' for f, px, n in fills]
    with open(pal_path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(NL.join(lines))
    tm.update_materials(mat_path, [(f'cwe_fill_{n}', tm.fill_layer(n)) for _, _, n in fills])
    print(f'{len(fills)} fillers -> {pal_path}, {mat_path}')


if __name__ == '__main__':
    main(*sys.argv[1:5])
