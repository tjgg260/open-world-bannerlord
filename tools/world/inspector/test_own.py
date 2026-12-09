"""Unit tests for our own models (own.py): placement as CustomAssets.Place draws it (z auto = the lowest ground under the turned
footprint and the origin; auto+dz; the yaw), moving parts on their anchor, anchors as markers, the JSON triangles in the library
with their lods. python -I test_own.py -> ALL PASS / exit 1."""
import json
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kit  # noqa: E402
import own  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


quad = dict(material='m', v=[0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0], i=[0, 1, 2, 0, 2, 3])
with tempfile.TemporaryDirectory() as M:
    os.makedirs(os.path.join(M, 'RuntimeAssets'))
    mill = dict(name='mill', footprint=[[-2, -2], [2, -2], [2, 2], [-2, 2]], parts=[quad, quad],
                lods=[dict(dist=40, parts=[quad])],
                anchors=[dict(name='sail_axis', x=0, y=-3, z=9, yaw=0.0), dict(name='fx_smoke', x=1, y=0, z=5, yaw=0.0),
                         dict(name='sp_miller', x=0, y=5, z=0, yaw=0.0)],
                moving=[dict(asset='sails', anchor='sail_axis', axis=[0, 1, 0], rpm=9)])
    json.dump(mill, open(os.path.join(M, 'RuntimeAssets', 'mill.json'), 'w'))
    json.dump(dict(name='sails', parts=[quad]), open(os.path.join(M, 'RuntimeAssets', 'sails.json'), 'w'))
    with open(os.path.join(M, 'custom_assets_w.tsv'), 'w') as f:
        f.write('mill\t100\t200\tauto\t90\n')
        f.write('mill\t300\t200\tauto+2.5\t0\n')
        f.write('ghost\t0\t0\tauto\t0\n')

    def ground(xs, ys):                     # a slope rising 0.5 m a metre east: the lowest corner is the west one
        return 10.0 + 0.5 * (np.asarray(xs) - 100.0)
    inst, markers, notes = own.place(M, 'w', ground)
    base = [i for i in inst if i['kind'] == 'ours_asset']
    check('two placed, the unknown asset counted', len(base) == 2 and notes['no_json'] == 1)
    # yaw 90: the footprint's corners turn but span x 98..102 all the same: the lowest ground is at x 98 -> 9.0
    check('z auto: the lowest ground under the turned footprint', abs(base[0]['M'][2, 3] - 9.0) < 1e-9)
    check('z auto+2.5 raised', abs(base[1]['M'][2, 3] - (10.0 + 0.5 * 198.0 + 2.5)) < 1e-9)
    R = base[0]['M'][:3, :3]
    check('the yaw turns the frame about up (90 deg: x to y)', np.allclose(R @ [1, 0, 0], [0, 1, 0]))
    sails = [i for i in inst if i['kind'] == 'ours_asset_part']
    # the anchor (0, -3, 9) turned 90 deg -> (3, 0, 9) from the mill's origin
    check('moving parts hang on their anchor, turned with the asset', len(sails) == 2
          and np.allclose(sails[0]['M'][:3, 3], [100 + 3, 200, 9.0 + 9]))
    fx = [m for m in markers if m['kind'] == 'effect']
    check('anchors become markers: fx_ as effects, the rest as markers', len(fx) == 2 and len(markers) == 6
          and np.allclose(fx[0]['pos'], [100, 201, 14.0]))
    lib = kit.Library(cache=os.path.join(M, 'lib'))
    n = own.register(lib, M, ['mill', 'sails', 'ghost'], log=None)
    T0, T1 = lib.shape('rt:mill'), lib.shape('rt:mill', coarse=True)
    check('the library holds the JSON triangles: lod 0 both parts (4), the coarsest lod one part (2)',
          n == 2 and len(T0) == 4 and len(T1) == 2 and lib.has('rt:sails') and not lib.has('rt:ghost'))
    del T0, T1
    lib._mm = None                          # (release the memory map before the folder goes)

# the siege layer: SiegeLayers/<w>/<id>.pack (the stream pack format) resolves as its own layer; native_props rows do not place it
with tempfile.TemporaryDirectory() as M2:
    os.makedirs(os.path.join(M2, 'SiegeLayers', 'w'))
    xml = ('<scene><entities><game_entity name="cwe_siege_town_X_0000"><transform position="100.0, 0.0, 0.0"/><children>'
           '<game_entity name="pile"><transform position="10.0, 20.0, 5.0"/><components><meta_mesh_component name="mangonel_rock_pile"/>'
           '</components></game_entity></children></game_entity></entities></scene>').encode()
    with open(os.path.join(M2, 'SiegeLayers', 'w', 'town_X.pack'), 'wb') as f:
        f.write(b'w_siege__town_X__0000' + bytes([10]) + str(len(xml)).encode() + bytes([10]) + xml)
    w = kit.World(M2, 'w').resolve(log=None, scene_xscene=False)
    sg = [i for i in w.inst if i['src'] == 'siege:town_X']
    check('siege layer: the pack prop resolved in its own layer, under its piece root frame (110, 20, 5)', len(sg) == 1 and len(w.inst) == 1
          and sg[0]['shape'][0] == 'mangonel_rock_pile' and np.allclose(sg[0]['M'][:3, 3], [110, 20, 5]) and sg[0]['key'] == 'siege/w_siege__town_X__0000/0/+0')
import views  # noqa: E402
rows = [('0', 'siege:town_X', 'siege/0', 'town_X', 'siege', 'pile'), ('1', 'town_X', 'k/0/0', 'town_X', 'mesh', 'house')]
C = {'town_X': (0.0, 0.0)}
check('views: the siege layer drawn only in a siege view', list(views.drawn_by_distance(rows, [0, 1], C, (10.0, 0.0))) == [False, True]
      and list(views.drawn_by_distance(rows, [0, 1], C, (10.0, 0.0), siege=True)) == [True, True])

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAIL')
sys.exit(1 if FAILS else 0)
