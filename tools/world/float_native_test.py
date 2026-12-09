"""Offline tests for bake_entities' --float-native (D078; no game, no world): python -I float_native_test.py
-> PASS lines and ALL PASS, exit 1 on a failure."""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bake_entities as be  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class St:
    """A settlement whose scene ground is flat at 0 m, walls 100 m round (0, 0)."""
    id = 'town_T'
    center = (0.0, 0.0)
    radius = 100.0

    @staticmethod
    def scene_height(x, y):
        return np.zeros_like(np.asarray(x, dtype=np.float64))


def item(key, x, y, z):
    return (key, float(x), float(y), float(z), True)


try:
    # Off: the old substring rule stays exactly as it was (european is "hanging" through its 'rope').
    be.FLOAT_NATIVE = False
    check('off: european_city_house_b is hanging (the D078 trap, unchanged when off)', be.hanging('european_city_house_b'))
    check('off: a strategic archer point is structure (unchanged when off)', be.structure('strategic_archer_point'))
    check('off: a window shutter is droppable (unchanged when off)', be.droppable('empire_castle_keep_a_l3_interior_window_shutter_close'))

    be.FLOAT_NATIVE = True
    check('on: european_city_house_b is not hanging', not be.hanging('european_city_house_b'))
    check('on: torch_a, banners, wall_lamp_b and rope_bridge_a are hanging',
          all(be.hanging(k) for k in ('torch_a', 'banners', 'wall_lamp_b', 'rope_bridge_a')))
    check('on: vineyard_b1, fishnet_a and burning_campfire are not hanging',
          not any(be.hanging(k) for k in ('vineyard_b1', 'fishnet_a', 'burning_campfire')))
    check('on: european_city_house_b is structure and droppable',
          be.structure('european_city_house_b') and be.droppable('european_city_house_b'))
    check('on: markers and props are not structure (strategic_archer_point, sp_notables_parent, battleground_fire_smoke)',
          not any(be.structure(k) for k in ('strategic_archer_point', 'sp_notables_parent', 'battleground_fire_smoke')))
    check('on: tavernkeeper_knife and a window shutter are not droppable',
          not be.droppable('tavernkeeper_knife') and not be.droppable('empire_castle_keep_a_l3_interior_window_shutter_close'))

    # Two houses floating 30 and 32 m up, 10 m apart: on, neither holds the other up.
    st = St()
    float_pair = [item('european_city_house_b', 50, 0, 30), item('european_city_house_a', 60, 0, 32)]
    check('on: two floating houses do not hold each other up', sorted(be.unsupported(st, float_pair, 6.0)) == [0, 1])
    be.FLOAT_NATIVE = False
    check('off: both are skipped as hanging (the bug)', be.unsupported(st, float_pair, 6.0) == [])
    be.FLOAT_NATIVE = True

    # A house on a grounded wall stack: wall at 0, wall at 8 on it, a house at 15 on that -- all supported.
    stack = [item('city_wall_a', 50, 0, 0.2), item('city_wall_a', 52, 0, 8), item('city_house_a', 54, 0, 15)]
    check('on: a house on a chain of walls down to the ground is supported', be.unsupported(st, stack, 6.0) == [])

    # The chain is broken: the lowest wall is itself 30 m up.
    broken = [item('city_wall_a', 50, 0, 30), item('city_house_a', 54, 0, 37)]
    check('on: a house on a floating wall is unsupported, and so is the wall', sorted(be.unsupported(st, broken, 6.0)) == [0, 1])

    # A floating house held up only by a strategic archer point marker under it.
    marker = [item('strategic_archer_point', 50, 0, 0.0), item('city_house_a', 50, 2, 25)]
    check('on: a marker does not hold a house up', be.unsupported(st, marker, 6.0) == [1])

    # grounded() on the raw arrays: the start of the chain is within FLOAT_GROUNDED of the ground.
    k = np.array([[0, 0, 0.5], [5, 0, 6], [200, 0, 4]], dtype=np.float64)
    g = be.grounded(k, k[:, 2], np.array([True, True, True]))
    check('grounded: on the ground, on top of it, and a lone piece 4 m up', list(g) == [True, True, False])

    # apply_footings (the user, 11-27: nothing removed, the ground raised): a 1 m grid, flat at 0, own ground 150 m.
    import settlements as stl

    class Nav:
        def __init__(self, v):
            self.vertices = v

    class G:
        kind = 'town'
        id = 'town_G'
        scene = 'test_scene'
        center = (100.0, 100.0)
        radius = 80.0
        spacing = 1.0
        nx = ny = 201

        def __init__(self, nav=None):
            self.h = np.zeros((self.ny, self.nx))
            self.nav = nav

        def outer_at_scene(self, sx, sy, level=False):
            return np.full(np.shape(sx), 150.0)

        scene_height = stl.Settlement.scene_height

    def footings(st, its):
        real = be.footing_items
        be.footing_items = lambda s, d: its
        try:
            rows = []
            n = stl.apply_footings([st], None, rows)
        finally:
            be.footing_items = real
        return n, rows

    be.FLOAT_NATIVE = False   # apply_footings turns it on itself, and back
    st = G()
    its = [item('european_city_house_b', 100, 100, 25), item('torch_a', 140, 100, 25), item('city_wall_a', 60, 100, 0.0)]
    n, rows = footings(st, its)
    sh = lambda x, y: float(st.scene_height(x, y))
    check('footings: one settlement changed, one row (the house; not the torch, not the grounded wall)',
          n == 1 and len(rows) == 1 and rows[0][1] == 'european_city_house_b')
    check('footings: the pad meets the house 0.1 m under its origin, 7 m round', abs(sh(100, 100) - 24.9) < 1e-6 and abs(sh(107, 100) - 24.9) < 1e-6)
    check('footings: graded down at 45 deg (10 m out from the pad, 10 m lower) and the old ground beyond',
          abs(sh(117, 100) - 14.9) < 1e-6 and sh(140, 100) == 0.0)
    check('footings: the switch is left as it was (off)', be.FLOAT_NATIVE is False)
    be.FLOAT_NATIVE = True
    check('footings: the house now stands on its ground (unsupported finds nothing)', not be.unsupported(st, its[:1], be.FLOAT_SEAT_MIN))
    be.FLOAT_NATIVE = False
    check('footings: lift 24.9 m, steepest about 45 deg, not flagged',
          rows[0][2] == 24.9 and 44.0 < rows[0][3] < 46.5 and rows[0][7] in ('-', 'STEEP'))

    st = G()
    n, rows = footings(st, [item('european_city_house_a', 100, 100, 40)])
    check('footings: a 40 m lift is flagged LIFT', 'LIFT' in rows[0][7])

    # A street (authored navmesh at 0 m) 12 m from the house: its ground is not raised.
    st = G(Nav([(112.0, 100.0, 0.0), (112.0, 110.0, 0.0)]))
    footings(st, [item('european_city_house_b', 100, 100, 25)])
    check('footings: no ground raised over an authored street', sh(112, 100) == 0.0 and abs(sh(100, 100) - 24.9) < 1e-6)

    # Low pieces (1-6 m) are the seat pass's: no ground raised.
    st = G()
    n, rows = footings(st, [item('european_city_house_b', 100, 100, 4)])
    check('footings: a house 4 m up raises no ground (seated by the bake)', n == 0 and not rows and sh(100, 100) == 0.0)

    # A village is not touched.
    st = G()
    st.kind = 'village'
    n, rows = footings(st, [item('european_city_house_b', 100, 100, 25)])
    check('footings: villages are not touched', n == 0 and sh(100, 100) == 0.0)
finally:
    be.FLOAT_NATIVE = False

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
