"""Unit tests for the interiors reader and I1 (interiors.py, R-135). python -I test_interiors.py"""
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import interiors  # noqa: E402

# the placement: scale, then yaw (about z), then the origin
Mq = interiors.room_matrix(10.0, 20.0, 5.0, math.pi / 2, 2.0)
p = Mq @ np.array([1.0, 0.0, 0.0, 1.0])
check('room_matrix: (1,0,0) scaled 2, turned a quarter (to +y), moved to (10,20,5)', np.allclose(p[:3], [10.0, 22.0, 5.0]), p)
check('room_matrix: a unit scale and no turn is a pure move', np.allclose(interiors.room_matrix(1, 2, 3, 0.0, 1.0)[:3, 3], [1, 2, 3]))

with tempfile.TemporaryDirectory() as d:
    t = os.path.join(d, 'interiors_in_buildings_w.tsv')
    open(t, 'w', encoding='utf-8').write('# head\ntown_V1\ttavern\t1.0\t2.0\t3.0\t0.5\t1.00\troom_a\n'
                                          'town_V1\tlordshall\t4.0\t5.0\t6.0\t0.0\t1.00\troom_b\n')
    e = os.path.join(d, 'interiors_in_buildings_extra_w.tsv')
    open(e, 'w', encoding='utf-8').write('town_V1\ttavern\t9.0\t9.0\t9.0\t0.0\t1.00\textra_tavern\n'
                                          'town_V1\tdungeon\t7.0\t7.0\t7.0\t0.0\t1.00\textra_dungeon\n')
    rs = interiors.read_rooms(t)
    check('read_rooms: two rows, fields parsed, the comment skipped', len(rs) == 2 and rs[0]['scene'] == 'room_a'
          and rs[1]['z'] == 6.0 and rs[0]['yaw'] == 0.5, rs)
    m = interiors.rooms(d, 'w', extra=False)
    check('rooms without the extra flag: the world table only', [r['scene'] for r in m] == ['room_a', 'room_b'])
    m2 = interiors.rooms(d, 'w', extra=True)
    check('rooms with the extra flag: the extra tavern is NOT read (the world has a tavern row), the extra dungeon is',
          [r['scene'] for r in m2] == ['room_a', 'room_b', 'extra_dungeon'], [r['scene'] for r in m2])
    m3 = interiors.rooms(d, 'w', extra=True, off=[('town_V1', 'lordshall')])
    check('rooms off: a row listed in rooms_off is left out (a pocket)', [r['scene'] for r in m3] == ['room_a', 'extra_dungeon'])

# a synthetic stream pack: two records, each a scene root holding one game_entity with a meta mesh component
xml1 = ('<scene><entities><game_entity name="a"><transform position="1, 0, 0" rotation_euler="0, 0, 0" scale="1, 1, 1"/>'
        '<components><meta_mesh_component name="wall_x" position="0, 0, 0" rotation="0, 0, 0" scale="1, 1, 1"/></components>'
        '</game_entity></entities></scene>').encode()
xml2 = ('<scene><entities><game_entity name="b"><transform position="0, 2, 0" rotation_euler="0, 0, 0" scale="1, 1, 1"/>'
        '<components><meta_mesh_component name="floor_y" position="0, 0, 0" rotation="0, 0, 0" scale="1, 1, 1"/></components>'
        '</game_entity></entities></scene>').encode()
with tempfile.TemporaryDirectory() as d:
    pk = os.path.join(d, 'room.pack')
    with open(pk, 'wb') as f:
        for nm, x in (('rec_a', xml1), ('rec_b', xml2)):
            f.write(nm.encode() + b'\n' + str(len(x)).encode() + b'\n' + x)
    recs = interiors.read_pack(pk)
    check('read_pack: two records, in order, each parsed', [n for n, _ in recs] == ['rec_a', 'rec_b']
          and recs[0][1].find('entities') is not None)

# the hull and the outside distance: a 4 x 4 square; 0.2 m past its east side is 0.2 outside; inside is 0
H = interiors.hull2([(0, 0), (4, 0), (4, 4), (0, 4), (2, 2)])
check('hull2: the square, five points (the centre is not a corner)', len(H) == 4, H)
d_ = interiors.outside_by(H, np.array([[2.0, 2.0], [4.2, 2.0], [-0.5, 1.0]]))
check('outside_by: inside 0; 0.2 m past the east side 0.2; 0.5 m past the west side 0.5',
      abs(d_[0]) < 1e-9 and abs(d_[1] - 0.2) < 1e-6 and abs(d_[2] - 0.5) < 1e-6, d_)


# I1's footprint: a house whose pieces stand at (2..6, 2..6) in the world
class _Lib:
    def __init__(self, shapes):
        self.S = shapes

    def shape(self, name):
        return self.S.get(name, np.zeros((0, 3, 3), np.float32))


box = np.array([[[0, 0, 0], [4, 0, 0], [0, 4, 0]], [[4, 0, 0], [4, 4, 0], [0, 4, 0]]], np.float32)
lib = _Lib({'house': box})


class _W:
    def __init__(self):
        self.M = np.array([np.hstack([np.eye(3), [[2.0], [2.0], [0.0]]])])
        self.shape = np.array([0])
        self.shapes = [('house', None)]
        self.rows = [[0, 's', 'k', '', 'building', 'house']]


W = _W()
hull, top = interiors.building_footprint(W, lib, np.array([2.0, 2.0, 0.0]))
check('building_footprint: the house pieces (their hull) and their top height', len(hull) >= 3 and abs(top - 0.0) < 1e-9, (hull, top))
d2 = interiors.outside_by(hull, np.array([[6.2, 4.0], [5.0, 3.0]]))
check('I1 geometry: a wall vertex 0.2 m past the house outside (0.2), one inside the house not (0)',
      abs(d2[0] - 0.2) < 1e-6 and abs(d2[1]) < 1e-9, d2)

# own_building: the house whose footprint holds the door, not the nearest one
class _W2:
    def __init__(self):
        A = np.hstack([np.eye(3), [[2.0], [2.0], [0.0]]])
        B = np.hstack([np.eye(3), [[20.0], [2.0], [0.0]]])
        self.M = np.array([A, B])
        self.shape = np.array([0, 0])
        self.shapes = [('house', None)]
        self.rows = [[0, 's', 'k', '', 'town_V', 'house_a'], [1, 's', 'k', '', 'town_V', 'house_b']]


W2 = _W2()
b, why = interiors.own_building(W2, lib, np.array([4.0, 4.0, 0.0]), 'tavern')
check('own_building: the door inside house A is A, not the nearer-looking B', b is not None and b['contains'] and abs(b['gap']) < 1e-9, (why, b and b['gap']))
b2, why2 = interiors.own_building(W2, lib, np.array([12.0, 4.0, 0.0]), 'tavern')
check('own_building: a door in neither house is unjudged, the nearest shell named', b2 is None and 'nearest' in why2, why2)

done()
