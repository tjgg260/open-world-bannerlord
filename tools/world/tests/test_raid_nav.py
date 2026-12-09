"""Offline tests for the raid-scene navmesh keep (settlements.raid_bits, raid_nav_keep, stacked_alternatives; R-140).
Run: python -I tools/world/tests/test_raid_nav.py

The masks are the real ones: vlandia_village_b_navalraid (base 1, land_raid 2, naval_raid 4; its faces -14, -12, -6, -4,
2, 4, -22) and empire_village_r_navalraid (naval_raid 16; faces 14, 28, -18, -4, -16, -30), read 2026-11-29."""
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import settlements as stl  # noqa: E402

VLANDIA = {'base': 1, 'land_raid': 2, 'naval_raid': 4}
EMPIRE = {'base': 1, 'land_raid': 2, 'naval_raid': 16}


def quad(x, y, mask, s=1.0):
    """A unit face at (x, y): (face dict, its 4 vertices)."""
    return [(x, y, 0.0), (x + s, y, 0.0), (x + s, y + s, 0.0), (x, y + s, 0.0)], mask


def mesh(*quads):
    verts, faces = [], []
    for vs, mask in quads:
        faces.append(dict(verts=list(range(len(verts), len(verts) + 4)), ints=(2, 0, 0, 0, mask)))
        verts += vs
    return faces, verts


class RaidKeep(unittest.TestCase):
    def test_raid_bits(self):
        self.assertEqual(stl.raid_bits(VLANDIA), (6, 2))
        self.assertEqual(stl.raid_bits(EMPIRE), (18, 2))
        self.assertEqual(stl.raid_bits({'base': 1, 'level_1': 2}), (0, 0))

    def test_the_variant_filter_still_keeps_both_raid_sets(self):
        # The level filter alone passes every raid face (the defect); the raid keep is what drops one set.
        ok = stl.variant_filter(VLANDIA, stl.SIEGE_VARIANT)
        self.assertTrue(all(ok(m) for m in (-14, -12, -6, -4, 2, 4)))
        self.assertEqual(ok.raid, (6, 2))

    def test_land_set_kept_naval_set_dropped(self):
        r = stl.raid_bits(VLANDIA)
        self.assertEqual([m for m in (-14, -12, -6, -4, 2, 4, -22, -1) if stl.raid_nav_keep(m, r)], [-14, -6, 2, -22, -1])
        r = stl.raid_bits(EMPIRE)
        self.assertEqual([m for m in (14, 28, -18, -4, -16, -30, -1) if stl.raid_nav_keep(m, r)], [14, -18, -30, -1])

    def test_scene_without_raid_levels_is_untouched(self):
        self.assertTrue(all(stl.raid_nav_keep(m, (0, 0)) for m in (-15, 1, 2, 28, -1)))
        self.assertFalse(hasattr(stl.hideout_filter({'base': 1}), 'raid'))   # _scene_nav reads it with getattr(.., (0, 0))


class Stacked(unittest.TestCase):
    def test_two_sets_one_over_the_other_are_found(self):
        faces, verts = mesh(quad(0, 0, -14), quad(1, 0, -14), quad(0, 0, -12), quad(1, 0, -12), quad(5, 5, -14))
        self.assertEqual(stl.stacked_alternatives(faces, verts), 2)
        r = stl.raid_bits(VLANDIA)
        kept = [f for f in faces if stl.raid_nav_keep(f['ints'][4], r)]
        self.assertEqual(stl.stacked_alternatives(kept, verts), 0)
        self.assertEqual(len(kept), 3)

    def test_same_mask_neighbours_are_not_stacked(self):
        faces, verts = mesh(quad(0, 0, -1), quad(0.5, 0, -1), quad(0, 0.03, -1))
        self.assertEqual(stl.stacked_alternatives(faces, verts), 0)

    def test_tolerance(self):
        faces, verts = mesh(quad(0, 0, 14), quad(0.05, 0, 28))
        self.assertEqual(stl.stacked_alternatives(faces, verts), 0)
        faces, verts = mesh(quad(0, 0, 14), quad(0.004, 0, 28))
        self.assertEqual(stl.stacked_alternatives(faces, verts), 1)


if __name__ == '__main__':
    unittest.main()
