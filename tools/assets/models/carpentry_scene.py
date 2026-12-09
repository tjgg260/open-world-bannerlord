"""The wayside carpentry's picture scene: python -I tools/assets/models/carpentry_scene.py <patch dir> [--cache C]

Builds every carpentry.py asset into <patch dir>/assets, then a patch (tools/assets/flora/patch_data.build) that stands
them on short grass beside what the game draws today: the October models (RuntimeAssets) and the native pieces
Signposts.cs and NoticeBoards.cs instantiate. Draw it with tools/assets/flora/patch_render.py; one view a piece from
6 m at eye height, and two close views. A composition picture with the diffuse textures only: not the engine's
shader, normal maps or light.
"""
import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'flora'))
sys.path.insert(0, HERE)
import carpentry  # noqa: E402
import patch_data as pd  # noqa: E402

RUNTIME = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('out')
    ap.add_argument('--cache', default=r'C:\Users\tjgg2\cwe_fb2\r127\flora_cache')
    a = ap.parse_args()
    adir = os.path.join(a.out, 'assets')
    for n, fn in carpentry.ASSETS.items():
        fn().write(adir)
    new = lambda n: os.path.join(adir, f'cwe_{n}.json')          # noqa: E731
    old = lambda n: os.path.join(RUNTIME, f'cwe_{n}.json')       # noqa: E731
    Y = 14.0
    xs = [6.0 + 5.0 * k for k in range(8)]
    S = xs[-1] + 6.0
    assets = [(old('wayside_cross_vlandia'), xs[0], Y, 0.0, 0.0), (new('wayside_cross_oak'), xs[1], Y, 0.0, 0.0), (new('wayside_cross_plain'), xs[2], Y, 0.0, 0.25),
              (old('signpost'), xs[3], Y, 0.0, 0.0), (new('signpost_oak'), xs[4], Y, 0.0, 0.0), (new('notice_board_timber'), xs[6], Y, 0.0, 0.0)]
    # today's run-time signpost (Signposts.Make: a pole 0.2 m down, a board a road 0.3 m out, 2.7 m up and 0.3 m apart) and
    # today's notice board (NoticeBoards.Place)
    prefabs = [('bd_pole_3m', xs[5], Y, -0.2, 0.0, 1.0)]
    for i, yaw in enumerate((0.2, 2.3, 4.1)):
        d = (math.cos(yaw), math.sin(yaw))
        prefabs.append(('shop_sign__a', xs[5] + d[0] * 0.3, Y + d[1] * 0.3, 2.7 - 0.3 * i, yaw - math.pi / 2, 1.0))
    prefabs += [('shop_sign_base_a1', xs[7], Y, 0.0, 0.0, 1.0), ('shop_sign__a', xs[7], Y, 0.0, 0.0, 1.0)]
    # each asset's footing stones (its fx_stone_* anchors), as CustomAssets instantiates them
    import json
    for path, x_, y_, z_, yaw in list(assets):
        cs, sn = math.cos(yaw), math.sin(yaw)
        for an in json.load(open(path, encoding='utf-8')).get('anchors', []):
            if an['name'].startswith('fx_stone_'):
                prefabs.append((carpentry.FOOT_PREFABS[an['name'][-1]], x_ + cs * an['x'] - sn * an['y'], y_ + sn * an['x'] + cs * an['y'], z_ + an['z'],
                                yaw + an['yaw'], an.get('scale', 1.0)))
    views = [(f'v{k}', (x, Y - 6.0, 1.7), 88.0, 0.0) for k, x in enumerate(xs)]
    views += [('close_cross', (xs[1] - 1.2, Y - 2.6, 1.9), 96.0, -24.0), ('close_board', (xs[6] + 0.9, Y - 2.3, 1.65), 90.0, 20.0),
              ('close_post', (xs[4] + 1.0, Y - 2.6, 1.8), 100.0, 20.0), ('close_box', (xs[1] + 0.5, Y - 1.3, 1.55), 88.0, 20.0), ('close_foot', (xs[1] + 0.3, Y - 2.2, 1.5), 62.0, 6.0),
              ('board_low', (xs[6] + 0.4, Y - 2.6, 1.0), 88.0, 8.0)]
    xml = pd.role_layer('short_grass', True)
    pd.build(a.out, xml, 'summer', S, 7, a.cache, 'wayside carpentry', asset_inst=assets, prefab_inst=prefabs, views=views)


if __name__ == '__main__':
    main()
