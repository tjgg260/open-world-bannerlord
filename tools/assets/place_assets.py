"""Place runtime assets (RuntimeAssets/<name>.json, made by tools/assets/blender_*.py) in a world scene without a
rebuild: writes custom_assets_<scene>.tsv for CustomAssets.cs. No navmesh round them until the next world build
(build_native_scene.py --custom-assets / --wilderness bakes it; a runtime blocker did not cut the static navmesh).

    python -I place_assets.py <repo module dir> <game module dir> <scene> name,x,y,yaw[;name,x,y,yaw...]

z is left to the runtime ("auto": the lowest terrain under the footprint; the asset's base is sunk into the ground).
"""
import os
import sys


def main():
    repo_mod, game_mod, scene, spec = sys.argv[1:5]
    rows = []
    for item in spec.split(';'):
        name, x, y, yaw = item.split(',')
        if not os.path.exists(os.path.join(repo_mod, 'RuntimeAssets', name + '.json')):
            sys.exit(f'no RuntimeAssets/{name}.json')
        rows.append('\t'.join([name, f'{float(x):.2f}', f'{float(y):.2f}', 'auto', f'{float(yaw):.1f}']))
    path = os.path.join(game_mod, f'custom_assets_{scene}.tsv')
    with open(path, 'w', encoding='utf-8') as fh:
        fh.write('\n'.join(rows) + '\n')
    print(f'{len(rows)} placements -> {path}')


main()
