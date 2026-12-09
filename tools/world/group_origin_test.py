"""Offline tests for bake_entities' --bake-group-origin (D050) and the footprint-gap gate (checks/footprint_gap.py): no game,
no world. python -I group_origin_test.py -> PASS lines and ALL PASS, exit 1 on a failure."""
import os
import struct
import sys
import tempfile
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, 'checks'))
import bake_entities as be  # noqa: E402
import footprint_gap as fg  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class St:
    """A village whose own ground reaches 139 m round (0, 0) -- village_V1_1's hybrid core."""
    id = 'village_T'
    center = (0.0, 0.0)

    @staticmethod
    def outer_at_scene(x, y):
        return 139.0


HUT = ('<game_entity name="hut_b_fishing" old_prefab_name="hut_b_fishing"><transform position="{x}, 0, 59.5"/>'
       '<components><meta_mesh_component name="hut_b"/></components><children><game_entity prefab="fishnet_a">'
       '<transform position="2, 0, 0"/></game_entity></children></game_entity>')
GROUP = ('<game_entity name="group"><transform position="{x}, 0, 0"/><children><game_entity prefab="barrel_a">'
         '<transform position="2, 0, 0"/></game_entity></children></game_entity>')

try:
    st = St()
    hut_out, hut_in, grp_out = (ET.fromstring(HUT.format(x=279)), ET.fromstring(HUT.format(x=60)), ET.fromstring(GROUP.format(x=279)))
    be.GROUP_OWN_ORIGIN = False
    check('off: the fishing hut 279 m out is not cut by its own origin (as built: its children go, it stays)',
          not be.group_root_outside(st, hut_out, 279.0, 0.0))
    be.GROUP_OWN_ORIGIN = True
    check('on: the fishing hut 279 m out is a building: never cut (the user, 11-28: option B)', not be.group_root_outside(st, hut_out, 279.0, 0.0))
    heap = ET.fromstring(HUT.format(x=279).replace('hut_b_fishing', 'bd_heap_d').replace('"hut_b"', '"bd_heap_d"'))
    check('on: a heap 279 m out (own mesh, children) is cut by its own origin', be.group_root_outside(st, heap, 279.0, 0.0))
    check('on: walls, doors and carts: a broken castle wall stays, a cart heap goes',
          not be.group_root_outside(st, ET.fromstring(HUT.format(x=279).replace('hut_b_fishing', 'european_castle_wall_a_l3_broken')), 279.0, 0.0)
          and be.group_root_outside(st, ET.fromstring(HUT.format(x=279).replace('hut_b_fishing', 'bd_cart_heap_a').replace('"hut_b"', '"cart"')), 279.0, 0.0))
    check('on: the same hut 60 m out stays', not be.group_root_outside(st, hut_in, 60.0, 0.0))
    check('on: a plain group with no mesh of its own is still judged member by member', not be.group_root_outside(st, grp_out, 279.0, 0.0))
    be.GROUP_OWN_ORIGIN = False

    # The gate on a written world: one 6 x 6 node of fine heights flat at 40 m, a window at map (1000, 2000), a village
    # pack with a hut 14 m up (floating), a house on the ground, a hut 14 m up standing on a platform (supported), a torch
    # 14 m up (hanging kind: skipped), and a land-growth house 3 m up in the scene's cwe_lg_farms group.
    with tempfile.TemporaryDirectory() as M:
        sc = 'w_test'
        fd = os.path.join(M, f'terrain_fine_{sc}')
        os.makedirs(fd)
        V = 33
        with open(os.path.join(fd, 'meta.txt'), 'w', encoding='utf-8') as f:
            f.write(f'level 10\nV {V}\nhmin 0\nhmax 100\norder x-major\nquad 2.0\nnode_size 64\nnodes 1\norigin 1000 2000\n')
        np.full((V, V), int(0.4 * 65535), dtype='<u2').tofile(os.path.join(fd, '0_0.u16'))
        with open(os.path.join(M, f'native_scene_map_{sc}.txt'), 'w', encoding='utf-8') as f:
            f.write('cx0=1000\ncy0=2000\n')
        os.makedirs(os.path.join(M, 'SceneObj', sc))
        with open(os.path.join(M, 'SceneObj', sc, 'scene.xscene'), 'w', encoding='utf-8') as f:
            f.write('<scene><entities><game_entity name="cwe_lg_farms_0"><transform position="0, 0, 0"/><children>'
                    '<game_entity prefab="european_village_house_a"><transform position="50, 50, 43.0"/></game_entity>'
                    '</children></game_entity></entities></scene>')
        piece = ('<?xml version="1.0"?><scene name="p"><entities><game_entity name="cwe_piece_village_T_0000"><transform position="10, 10, 0"'
                 ' rotation_euler="0, 0, 0"/><children>'
                 '<game_entity name="hut_b_fishing"><transform position="5, 5, 54"/></game_entity>'
                 '<game_entity prefab="european_village_house_b"><transform position="20, 5, 40.2"/></game_entity>'
                 '<game_entity prefab="wooden_platform_a"><transform position="30, 30, 48"/></game_entity>'
                 '<game_entity name="hut_b_fishing"><transform position="31, 30, 54"/></game_entity>'
                 '<game_entity prefab="torch_a"><transform position="40, 40, 54"/></game_entity>'
                 '</children></game_entity></entities></scene>').encode('utf-8')
        os.makedirs(os.path.join(M, 'StreamPacks', sc))
        with open(os.path.join(M, 'StreamPacks', sc, 'village_T.pack'), 'wb') as f:
            f.write(b'cwe_piece\n' + str(len(piece)).encode() + b'\n' + piece)
        lines = []
        bad = fg.run(M, sc, 1.0, out=lambda *a: lines.append(' '.join(map(str, a))))
        v = lines[-1]
        print('   ' + v)
        check('gate: fails on the floating hut', bad)
        check('gate: the largest gap is the hut, 14.0 m', 'largest 14.0 m (hut_b_fishing in village_T' in v)
        check('gate: two unsupported roots (the hut and the land-growth house 3 m up), the house on the platform is held',
              '2 roots over 1 m unsupported' in v)
        check('gate: the torch (hanging) and the platform (a stacked part) are not judged, the platform still holds the hut', '2 roots not judged' in v)
        kn = os.path.join(M, 'known.tsv')
        with open(kn, 'w', encoding='utf-8') as f:
            f.write('village_T\thut_b_fishing\t15\t15\tS5\t2026-11-28\ncwe_lg_farms\teuropean_village_house_a\t50\t50\tS5\t2026-11-28\n')
        lines = []
        bad = fg.run(M, sc, 1.0, known=kn, out=lambda *a: lines.append(' '.join(map(str, a))))
        check('gate: both on the known-red list -> passes, and says so', not bad and '2 on the known-red list' in lines[-1])
finally:
    be.GROUP_OWN_ORIGIN = False

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
