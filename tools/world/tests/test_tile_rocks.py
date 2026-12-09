"""Offline tests for --tile-rock-rule (R-127 asset 3, bake_entities.tile_rock_fate / rock_companions / bake_tiles).
Run: python -I tools/world/tests/test_tile_rocks.py (no game needed: the rock shapes are tools/world/rock_shapes.tsv)."""
import math
import os
import re
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import bake_entities as be  # noqa: E402

FLAT = lambda x, y: 50.0                      # noqa: E731
SLOPE = lambda x, y: 50.0 + 0.3 * x           # noqa: E731  (about 17 deg)


def buried_share(name, z, scale, low):
    zmin, zmax, _ = be.rock_shapes()[name]
    return (low - (z + zmin * scale)) / ((zmax - zmin) * scale)


class Fate(unittest.TestCase):
    def test_the_table_holds_the_valleys_rocks_and_no_prop(self):
        sh = be.rock_shapes()
        for n in ('terrain_green_rock_a', 'terrain_rock_small_a', 'terrain_rock_small_b', 'terrain_rock_small_c', 'rock_new_a',
                  'nord_mossy_forest_rock_a', 'nord_mossy_rock_b') + be.ROCK_COMPANIONS + tuple(be.ROCK_SWAP.values()):
            self.assertIn(n, sh)
            self.assertLess(sh[n][0], sh[n][1])
        self.assertFalse([n for n in sh if re.search(r'pile|heap|ruin|wall|mill|bd_', n)], 'heaps, ruins and props are not rocks')

    def test_a_rock_on_worked_land_goes(self):
        self.assertIsNone(be.tile_rock_fate('terrain_green_rock_a', 10.0, 10.0, 50.3, 1.2, FLAT, True))

    def test_a_rock_on_flat_wild_ground_is_seated_three_to_four_tenths_deep(self):
        for k, name in enumerate(('terrain_green_rock_a', 'nord_mossy_forest_rock_a', 'terrain_rock_small_c')):
            for scale in (0.7, 1.0, 1.5):
                x = 100.0 + 13.7 * k
                name2, z, h = be.tile_rock_fate(name, x, 20.0, 50.0 + 0.4 * scale, scale, FLAT, False)
                self.assertEqual(name2, name)
                share = buried_share(name, z, scale, 50.0)
                self.assertGreaterEqual(share, be.ROCK_BURY[0] - 1e-6, (name, scale))
                self.assertLessEqual(share, be.ROCK_BURY[1] + 1e-6, (name, scale))
                zmin, zmax, _ = be.rock_shapes()[name]
                self.assertAlmostEqual(h, (zmax - zmin) * scale, places=5)

    def test_on_a_slope_the_share_is_under_the_lowest_ground_of_its_contact_ring(self):
        name, scale, x = 'terrain_green_rock_a', 1.0, 40.0
        _, z, _ = be.tile_rock_fate(name, x, 5.0, SLOPE(x, 5.0) + 0.5, scale, SLOPE, False)
        ring = 0.6 * be.rock_shapes()[name][2] * scale
        self.assertGreaterEqual(buried_share(name, z, scale, SLOPE(x - ring, 5.0)), be.ROCK_BURY[0] - 1e-6)

    def test_a_rock_is_never_raised_and_never_sunk_out_of_sight(self):
        _, z, _ = be.tile_rock_fate('terrain_rock_small_a', 3.0, 3.0, 48.0, 1.0, FLAT, False)
        self.assertEqual(z, 48.0, 'already deeper than the rule asks: left')
        _, z, _ = be.tile_rock_fate('terrain_rock_small_a', 3.0, 3.0, 58.0, 1.0, FLAT, False)
        self.assertEqual(z, 58.0 - be.ROCK_SINK_MAX, 'a rock far over the ground (on a native crag the world lacks) sinks its limit, no more')

    def test_desert_sandstone_takes_a_grey_rocks_place(self):
        name2, z, _ = be.tile_rock_fate('rock_new_a', 7.0, 9.0, 50.2, 1.0, FLAT, False)
        self.assertEqual(name2, 'terrain_rock_small_c')
        self.assertGreaterEqual(buried_share(name2, z, 1.0, 50.0), be.ROCK_BURY[0] - 1e-6)


class Companions(unittest.TestCase):
    def test_only_a_lone_big_rock_gets_them(self):
        rocks = [(100.0, 100.0, 2.4),                       # lone and big
                 (300.0, 100.0, 1.0),                       # lone but small
                 (500.0, 100.0, 2.4), (504.0, 102.0, 2.0)]  # a pair
        out = be.rock_companions(rocks, FLAT)
        self.assertTrue(2 <= len(out) <= 4)
        for name, x, y, z, yaw, sc in out:
            self.assertIn(name, be.ROCK_COMPANIONS)
            d = math.hypot(x - 100.0, y - 100.0)
            self.assertTrue(1.5 <= d <= 3.5, d)
            self.assertTrue(0.35 <= sc <= 0.65)
            self.assertAlmostEqual(buried_share(name, z, sc, 50.0), 0.40, places=5)

    def test_the_same_rocks_give_the_same_companions(self):
        rocks = [(12.5, 80.25, 3.0)]
        self.assertEqual(be.rock_companions(rocks, FLAT), be.rock_companions(rocks, FLAT))


class Bake(unittest.TestCase):
    """bake_tiles on one made-up tile: four rocks and a cart."""

    def setUp(self):
        def ent(prefab, x, y, z, s=1.0):
            return (f'<game_entity name="{prefab}" prefab="{prefab}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                    f'rotation_euler="0.000, 0.000, 0.300" scale="{s:.3f}, {s:.3f}, {s:.3f}"/></game_entity>')
        self.roots = [ent('terrain_green_rock_a', 100.0, 100.0, 0.3), ent('rock_new_a', 140.0, 100.0, 0.2, 0.8), ent('terrain_rock_small_b', 100.0, 160.0, 0.2),
                      ent('terrain_rock_small_a', 103.0, 162.0, 0.2), ent('bd_cart_a', 120.0, 120.0, 0.0)]
        self.old = be.scene_roots, be.TILE_ROCK_RULE[0]
        be.scene_roots = lambda sid, dirs: ({}, self.roots)
        self.tiles = [(1000.0, 2000.0, 0.5, 'made_up_scene', 128.0, 128.0, 128.0)]
        self.xs = '<scene><entities>\n</entities></scene>'

    def tearDown(self):
        be.scene_roots, be.TILE_ROCK_RULE[0] = self.old

    def bake(self, rule, worked=None):
        be.TILE_ROCK_RULE[0] = rule
        return be.bake_tiles(self.xs, self.tiles, (), 'no_module', FLAT, [], origin=(0.0, 0.0), worked_at=worked)

    def test_off_is_as_before(self):
        a = self.bake(False)
        self.assertEqual(len(re.findall(r'prefab="', a)), 5)
        self.assertIn('prefab="rock_new_a"', a)
        self.assertEqual(a, self.bake(False, worked=lambda x, y: True), 'the worked land is not read with the rule off')

    def test_on_seats_swaps_groups_and_leaves_the_cart(self):
        a = self.bake(True)
        self.assertNotIn('prefab="rock_new_a"', a)
        self.assertIn('prefab="bd_cart_a"', a)
        n = len(re.findall(r'prefab="', a))
        self.assertTrue(5 + 2 <= n <= 5 + 4, 'the one lone big rock (the green one) gets 2-4 stones; the pair and the small one none')
        zs = {m.group(1): float(m.group(2)) for m in re.finditer(r'prefab="(terrain_green_rock_a)"><transform position="[-\d.]+, [-\d.]+, ([-\d.]+)"', a)}
        self.assertTrue(be.ROCK_BURY[0] - 0.01 <= buried_share('terrain_green_rock_a', zs['terrain_green_rock_a'], 1.0, 50.0) <= be.ROCK_BURY[1] + 0.01)
        self.assertEqual(a.count('<game_entity name="cwe_tile_0"'), 1, 'companions join their rock\'s tile group')

    def test_companions_stand_by_their_rock_in_the_world(self):
        a = self.bake(True)
        tx, ty, ang, _, scx, scy, _ = self.tiles[0]
        c, s = math.cos(ang), math.sin(ang)
        world = lambda x, y: (tx + c * (x - scx) - s * (y - scy), ty + s * (x - scx) + c * (y - scy))   # noqa: E731
        rx, ry = world(100.0, 100.0)
        comp = [(float(m.group(2)), float(m.group(3))) for m in re.finditer(r'<game_entity prefab="(\w+)"><transform position="([-\d.]+), ([-\d.]+),', a)]
        self.assertTrue(comp)
        for x, y in comp:
            wx, wy = world(x, y)
            self.assertTrue(1.4 <= math.hypot(wx - rx, wy - ry) <= 3.6)

    def test_on_worked_land_the_rocks_go_and_the_cart_stays(self):
        a = self.bake(True, worked=lambda x, y: True)
        self.assertEqual(re.findall(r'prefab="(\w+)"', a), ['bd_cart_a'])

    def test_a_prop_by_a_farm_piece_is_left_out(self):
        # (R-132 asset kits 11-29: tile crops and an olive stood inside a farm's huts) avoid=: footprints in scene metres
        tx, ty, ang, _, scx, scy, _ = self.tiles[0]
        c, s = math.cos(ang), math.sin(ang)
        cx, cy = tx + c * (120.0 - scx) - s * (120.0 - scy), ty + s * (120.0 - scx) + c * (120.0 - scy)   # the cart, in the world
        hut = [(cx + 1.0, cy - 2.0), (cx + 4.0, cy - 2.0), (cx + 4.0, cy + 2.0), (cx + 1.0, cy + 2.0)]       # 1 m off it (CCW)
        far = [(cx + 10.0, cy - 2.0), (cx + 14.0, cy - 2.0), (cx + 14.0, cy + 2.0), (cx + 10.0, cy + 2.0)]  # 10 m off it
        be.TILE_ROCK_RULE[0] = False
        near_ = be.bake_tiles(self.xs, self.tiles, (), 'no_module', FLAT, [], origin=(0.0, 0.0), avoid=[hut])
        far_ = be.bake_tiles(self.xs, self.tiles, (), 'no_module', FLAT, [], origin=(0.0, 0.0), avoid=[far])
        self.assertNotIn('prefab="bd_cart_a"', near_)
        self.assertEqual(len(re.findall(r'prefab="', near_)), 4)
        self.assertEqual(far_, self.bake(False), 'a footprint over TILE_PIECE_GAP away changes nothing')


if __name__ == '__main__':
    unittest.main()
