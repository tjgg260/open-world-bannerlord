"""Offline tests for --meadow-mix (R-127 asset 1, native_ground.MEADOW_MIX_OPT): the meadow and pasture roles' layer XML as
the builder writes it, from the game's own scenes, with vc11's switches. Run: python -I tools/world/tests/test_meadow_mix.py
(needs the installed game's SceneObj and flora_kinds; skips without it)."""
import os
import re
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import ground_stats as gs  # noqa: E402
import native_ground as ng  # noqa: E402

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
SWITCHES = ('MEADOW_NATIVE', 'NO_DESERT_ROCK', 'NO_NORD_ROCK', 'FLORA_COUNT')   # vc11's (rm89vc11_window.ps1)


def role_xml(role, mix):
    old = {k: getattr(ng, k)[0] for k in SWITCHES + ('MEADOW_MIX',)}
    try:
        for k in SWITCHES:
            getattr(ng, k)[0] = True
        ng.MEADOW_MIX[0] = mix
        _, sid, lname, opt = next(r for r in ng.ROLES if r[0] == role)
        return ng.transform_layer(ng.source_layer(GAME, sid, lname)['xml'], role, ng.role_opt(role, opt), GAME, flat=False)
    finally:
        for k, v in old.items():
            getattr(ng, k)[0] = v


def entries(xml, season='summer'):
    body = re.search(r'<%s\b.*?</%s>' % (season, season), xml, re.S).group(0)
    return [dict(re.findall(r'(\w+)="([^"]*)"', t)) for t in re.findall(r'<mesh ([^>]*)/>', body)]


def count(es, fk):
    """Instances per km2 / PLACE_C: sum of density^2 x the kind's multiplier, DECOR left out (as the role vectors do)."""
    return sum(float(e['density']) ** 2 * fk[e['name']]['dm'] for e in es if e['name'] in fk and e['name'] not in gs.DECOR)


@unittest.skipUnless(os.path.isdir(os.path.join(GAME, 'Native', 'ModuleData')), 'the game is not installed here')
class MeadowMix(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.fk = gs.flora_kinds(GAME)
        cls.xml = {(r, m): role_xml(r, m) for r in ('meadow_grass', 'short_grass') for m in (False, True)}

    def test_off_is_vc11s_layer(self):
        es = entries(self.xml[('meadow_grass', False)])
        self.assertEqual([e['name'] for e in es].count('flora_grass_a_non_shadow'), 1)
        self.assertFalse(any('flower' in e['name'] or e['name'] == 'papaver' for e in es))
        self.assertAlmostEqual(float(es[0]['density']), 42.57, delta=0.05)   # the world's own scene.xscene (rm89vc11)
        self.assertFalse(any('grass' in e['name'] for e in entries(self.xml[('short_grass', False)])))

    def test_the_plant_counts_are_the_ones_the_design_states(self):
        """Sum of density^2 (instances a km2 / PLACE_C): the cost the switch's comment and the design doc give."""
        wheat = 70.0 ** 2     # the corn strips' wheat_group_summer (vlandia_village_h tarla), inside the frame bar on the R1 ride
        m0, m1 = (count(entries(self.xml[('meadow_grass', m)]), self.fk) for m in (False, True))
        p0, p1 = (count(entries(self.xml[('short_grass', m)]), self.fk) for m in (False, True))
        d = ng.FLOWER_DRIFTS_DEF
        drift = count(entries(ng.transform_layer(ng.source_layer(GAME, *d['src'])['xml'], ng.FLOWER_DRIFTS, d['opt'], GAME, flat=False)), self.fk)
        print(f'meadow count: {m0:.0f} off, {m1:.0f} on; pasture {p0:.0f} off, {p1:.0f} on; a drift adds {drift:.0f}; wheat {wheat:.0f}')
        self.assertAlmostEqual(m0, 2705, delta=30)
        self.assertAlmostEqual(p0, 945, delta=10)
        for name, c, share in (('meadow', m1, ng.DRIFT_MEADOW[0]), ('pasture', p1, ng.DRIFT_PASTURE[0])):
            self.assertLess(c, wheat, f'{name}: the sward alone stays under a corn strip')
            self.assertLess(c + share * drift, 1.05 * wheat, f'{name}: with its drifts, on average about a corn strip')
        self.assertGreater(m1, 1.5 * m0)

    def test_the_drifts_are_native_single_colour_kinds_and_nothing_of_the_source_layer(self):
        d = ng.FLOWER_DRIFTS_DEF
        es = entries(ng.transform_layer(ng.source_layer(GAME, *d['src'])['xml'], ng.FLOWER_DRIFTS, d['opt'], GAME, flat=False))
        self.assertEqual([e['name'] for e in es], ['valley_plant_b_only', 'artemis_white', 'free_valley_flower__mix', 'flora_green__mix_flower'])
        self.assertTrue(all(e['name'] in self.fk for e in es))
        self.assertIn(ng.FLOWER_DRIFTS, ng.EXTRA_FLORA)
        self.assertNotIn(d['host'], [x['host'] for k, x in ng.EXTRA_FLORA.items() if k != ng.FLOWER_DRIFTS], 'one extra a host slot')
        self.assertIn(d['host'], ng.FLAT_ROLES)

    def test_the_conversion_sees_the_plain_role(self):
        """Palette takes a mixed role's vector from role_opt(mix=False): the mix must not change what the painter matches."""
        old = ng.MEADOW_MIX[0]
        try:
            ng.MEADOW_MIX[0] = True
            for role in ng.MEADOW_MIX_OPT:
                opt = next(r for r in ng.ROLES if r[0] == role)[3]
                plain, mixed = ng.role_opt(role, opt, mix=False), ng.role_opt(role, opt)
                self.assertNotIn('mesh_tones', plain)
                self.assertNotEqual(plain.get('meshes_extra'), mixed.get('meshes_extra'))
        finally:
            ng.MEADOW_MIX[0] = old
        with open(ng.__file__, encoding='utf-8') as fh:
            self.assertIn("vxml = transform_layer(src['xml'], role, plain, modules", fh.read())

    def test_the_meadow_has_two_grass_tones_and_three_flower_kinds(self):
        es = entries(self.xml[('meadow_grass', True)])
        ga = [e for e in es if e['name'] == 'flora_grass_a_non_shadow']
        self.assertEqual(len(ga), 2)
        self.assertEqual(len({e['seed_index'] for e in ga}), 2, 'two entries of one seed place their blades at the same spots')
        self.assertEqual(len({e['albedo_multiplier'] for e in ga}), 2)
        self.assertEqual({e['size_max'] for e in ga}, {'1.150, 1.150, 1.150'})
        for k in ('flora_green__mix_flower', 'free_valley_flower__mix', 'papaver'):
            e = [x for x in es if x['name'] == k]
            self.assertEqual(len(e), 1, k)
            self.assertLessEqual(float(e[0]['density']), 12.0, 'a thin scatter: the masses are the drifts')

    def test_the_pasture_gets_a_short_sward(self):
        es = entries(self.xml[('short_grass', True)])
        blades = [e for e in es if e['name'] == 'flora_grass_a_non_shadow']
        self.assertEqual(len(blades), 2)
        self.assertEqual(len({e['seed_index'] for e in blades}), 2)
        self.assertTrue(all(float(e['size_max'].split(',')[0]) <= 0.75 for e in blades), 'grazed: short')
        self.assertGreater(sum(float(e['density']) ** 2 for e in blades) * 150 / 1e6, 0.55, 'turf a m2: the ground reads as grass')
        dry = {e['name']: float(e['density']) for e in es if 'dry_plant' in e['name']}
        self.assertLessEqual(max(dry.values()), 9.0, 'the brown tussocks are few')

    def test_every_season_keeps_to_the_layer_cap_and_known_kinds(self):
        for key, xml in self.xml.items():
            for season in ng.SEASONS:
                if not re.search(r'<%s\b[^>]*[^/]>' % season, xml):
                    continue
                es = entries(xml, season)
                self.assertLessEqual(len(es), ng.MAX_LAYER_MESHES, (key, season))
                for e in es:
                    self.assertIn(e['name'], self.fk, (key, season))
                    self.assertEqual(len(e['albedo_multiplier'].split(',')), 3)

    def test_the_switch_is_in_the_palette_key_line_and_the_flags_file(self):
        with open(ng.__file__, encoding="utf-8") as fh:
            src = fh.read()
        self.assertIn("'|meadow_mix' if MEADOW_MIX[0]", src)
        self.assertIn("meadow_mix 1{NL}", src)
        self.assertIn("elif k == 'meadow_mix'", src)


if __name__ == '__main__':
    unittest.main()
