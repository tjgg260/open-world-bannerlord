"""Offline tests for --wood-edge (R-127 asset 2, native_ground.WOOD_EDGE_OPT and WOOD_MARGIN, nature_woods.margin).
Run: python -I tools/world/tests/test_wood_edge.py (the layer tests need the installed game; they skip without it)."""
import os
import re
import sys
import unittest

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import ground_stats as gs  # noqa: E402
import native_ground as ng  # noqa: E402
import nature_woods as nw  # noqa: E402

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
SWITCHES = ('MEADOW_NATIVE', 'NO_DESERT_ROCK', 'NO_NORD_ROCK', 'FLORA_COUNT')   # vc11's
TONED = ('tree_forest_beech___mix', 'tree_high__mix', 'tree_high__mix_poplar')


def role_xml(role, on):
    old = {k: getattr(ng, k)[0] for k in SWITCHES + ('WOOD_EDGE',)}
    try:
        for k in SWITCHES:
            getattr(ng, k)[0] = True
        ng.WOOD_EDGE[0] = on
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)
    finally:
        for k, v in old.items():
            getattr(ng, k)[0] = v


def entries(xml, season='summer'):
    body = re.search(r'<%s\b.*?</%s>' % (season, season), xml, re.S).group(0)
    return [dict(re.findall(r'(\w+)="([^"]*)"', t)) for t in re.findall(r'<mesh ([^>]*)/>', body)]


def count(es, names):
    return sum(float(e['density']) ** 2 for e in es if e['name'] in names)


@unittest.skipUnless(os.path.isdir(os.path.join(GAME, 'Native', 'ModuleData')), 'the game is not installed here')
class Layers(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.fk = gs.flora_kinds(GAME)
        cls.off, cls.on = (entries(role_xml('trees_broadleaf', m)) for m in (False, True))

    def test_each_main_kind_stands_in_three_tones_at_its_old_count(self):
        for k in TONED:
            a, b = [e for e in self.off if e['name'] == k], [e for e in self.on if e['name'] == k]
            self.assertEqual((len(a), len(b)), (1, 3), k)
            self.assertAlmostEqual(count(b, {k}), count(a, {k}), delta=0.01 * count(a, {k}), msg='stems a hectare unchanged')
            self.assertEqual(len({e['seed_index'] for e in b}), 3, 'one seed would stand the tones on the same spots')
            self.assertEqual(len({e['albedo_multiplier'] for e in b}), 3)
            self.assertIn('1.000, 1.000, 1.000', {e['albedo_multiplier'] for e in b}, "native's own tone stays for the sunlit crowns")

    def test_birch_and_aspen_stay_light(self):
        for k in ('flora_tree_birch_mix', 'flora_tree_aspen_mix'):
            self.assertEqual([e['albedo_multiplier'] for e in self.on if e['name'] == k], ['1.000, 1.000, 1.000'])

    def test_bushes_and_saplings_come_in_and_the_cost_is_the_stated_one(self):
        self.assertEqual([float(e['density']) for e in self.on if e['name'] == 'shrub__mix'], [5.0])
        self.assertEqual([float(e['density']) for e in self.on if e['name'] == 'tree_high__mix_poplar_sprout'], [4.0])
        names = {e['name'] for e in self.on}
        a, b = count(self.off, names), count(self.on, names)
        print(f'broadleaf tree-flagged count (sum of density^2): {a:.0f} off, {b:.0f} on ({b / a - 1:+.0%})')
        self.assertAlmostEqual(a, 187, delta=2)
        self.assertLess(b / a, 1.22)
        self.assertLessEqual(len(self.on), ng.MAX_LAYER_MESHES)
        self.assertTrue(all(e['name'] in self.fk for e in self.on))

    def test_the_margin_holds_no_tree_flagged_kind(self):
        """An extra rides a flat host slot through its flora side mask; the wheat proved that for streamed kinds only. Trees and
        shrubs are placed map-wide at load, so none may ride an extra until that path is proven in game."""
        d = ng.WOOD_MARGIN_DEF
        es = entries(ng.transform_layer(ng.source_layer(GAME, *d['src'])['xml'], ng.WOOD_MARGIN, d['opt'], GAME, flat=False))
        self.assertEqual(len(es), len(d['opt']['meshes_extra']))
        for e in es:
            f = self.fk[e['name']]
            self.assertFalse(f['tree'] or f['vd'] > 300, e['name'])
        hosts = [x['host'] for x in ng.EXTRA_FLORA.values()]
        self.assertEqual(len(hosts), len(set(hosts)), 'one extra a host slot')
        self.assertIn(d['host'], ng.FLAT_ROLES)

    def test_bushes_come_into_the_margin_only_by_their_own_flag(self):
        try:
            ng.wood_margin_bushes(True)
            names = [m[0] for m in ng.WOOD_MARGIN_DEF['opt']['meshes_extra']]
            self.assertIn('shrub__mix', names)
            self.assertTrue(self.fk['shrub__mix']['vd'] > 300, 'a far kind: why it has its own flag')
            ng.wood_margin_bushes(True)
            self.assertEqual(len(ng.WOOD_MARGIN_DEF['opt']['meshes_extra']), len(names), 'setting it twice adds nothing')
        finally:
            ng.wood_margin_bushes(False)
        self.assertNotIn('shrub__mix', [m[0] for m in ng.WOOD_MARGIN_DEF['opt']['meshes_extra']])
        with open(os.path.join(os.path.dirname(ng.__file__), 'build_native_scene.py'), encoding='utf-8') as fh:
            self.assertIn('native_ground.wood_margin_bushes(bool(a.wood_edge and a.wood_edge_bushes))', fh.read())

    def test_the_drifts_hold_no_tree_flagged_kind_either(self):
        for n, *_ in ng.FLOWER_DRIFTS_DEF['opt']['meshes_extra']:
            self.assertFalse(self.fk[n]['tree'] or self.fk[n]['vd'] > 300, n)

    def test_the_switch_is_in_the_palette_key_line_and_the_flags_file(self):
        with open(ng.__file__, encoding='utf-8') as fh:
            src = fh.read()
        for t in ("'|wood_edge' if WOOD_EDGE[0]", "wood_edge 1{NL}", "elif k == 'wood_edge'"):
            self.assertIn(t, src)


class Margin(unittest.TestCase):
    """A wood 20 cells wide beside open worked land, on the stems raster: the margin lies on the rim and the strip beside it."""

    def setUp(self):
        sp, n = 12.72, 40
        t = np.zeros((n, n), np.float32)
        ramp = np.clip((np.arange(n) - 10) / 4.0, 0, 1) * 450.0      # worked land to x cell 10, a rim over 4 cells, closed beyond
        t[:] = ramp[None, :]
        self.cfg = dict(t=t, cx0=0.0, cy0=0.0, sp=sp, target=450.0)
        g = np.arange(0.5, n * sp - 0.5, 1.0)
        self.X, self.Y = np.meshgrid(g, g)
        self.slope = np.zeros(self.X.shape, np.float32)
        self.ok = self.X > 9 * sp                                      # (no tree, so no margin, on the worked land itself)
        self.sp = sp

    def test_the_margin_is_on_the_rim_fuller_to_the_open_side_and_nowhere_else(self):
        m = nw.margin(self.X, self.Y, self.cfg, self.slope, self.ok)
        col = m.mean(0)
        x = self.X[0] / self.sp
        self.assertEqual(float(col[x < 9].max()), 0.0, 'not on the worked land')
        self.assertEqual(float(col[x > 13].max()), 0.0, 'not in the closed stand')
        outer, inner = float(col[(x > 9.2) & (x < 10.5)].mean()), float(col[(x > 11.2) & (x < 11.9)].mean())
        self.assertGreater(outer, 0.75)
        self.assertGreater(outer, inner + 0.15)
        self.assertGreater(inner, 0.2)

    def test_paint_gives_way_to_the_forest_floor_and_steep_ground(self):
        s = {r: k for k, r in enumerate(('trees_conifer', 'trees_broadleaf', 'forest_floor', 'short_grass', 'wood_margin'))}
        cov = np.zeros((len(s),) + self.X.shape, np.float32)
        nw.paint(cov, s, self.X, self.Y, self.cfg, self.slope, self.ok, pm=True, extras=('wood_margin',),
                 floor_noise=np.full(self.X.shape, 0.3, np.float32))
        m = cov[s['wood_margin']] >= 0.5
        self.assertTrue(m.any())
        self.assertFalse((m & (cov[s['forest_floor']] >= 0.5)).any())
        steep = np.full(self.X.shape, nw.STEEP + 5.0, np.float32)
        self.assertFalse(nw.margin(self.X, self.Y, dict(self.cfg), steep, self.ok).any())


if __name__ == '__main__':
    unittest.main()
