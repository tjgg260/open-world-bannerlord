"""Offline tests for --land-growth-farm-variety (R-138: farm_variety.farm) and the catalogue it reads.
Run: python -I tools/world/tests/test_farm_variety.py"""
import collections
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import farm_variety as fv  # noqa: E402
import pb_pieces as pbp  # noqa: E402
import variety_catalogue as vc  # noqa: E402


def farms(culture, n=200, kind='farmstead', cause='holder'):
    return [fv.farm(f'{kind}_{k}', kind, culture, cause, (k * 37) % 200, (0.5, 1.4, 2.6)[k % 3]) for k in range(n)]


class Catalogue(unittest.TestCase):
    def test_every_piece_is_measured_and_safe(self):
        cat = fv.catalogue()
        for p in sorted(fv.all_prefabs()):
            self.assertIn(p, cat)
            r = cat[p]
            # a native piece is one mesh; ours (PB's farm pieces, pb_pieces.py) may be many, all native meshes with bodies
            self.assertEqual((r['hazards'], r['parts'] if r['source'] == 'native' else '1', r['body']), ('', '1', 'body'), p)
            self.assertEqual(r['source'], 'ours' if p.startswith('cwe_pb_') else 'native', p)

    def test_families_and_cultures_by_name(self):
        self.assertEqual([vc.family(n) for n in ('european_village_house_b', 'pict_houses_e', 'hut_d', 'fence_old_a4', 'bd_cart_c', 'empire_house_a_interior')],
                         ['house', 'house', 'hut', 'fence', 'cart', None])
        self.assertEqual([vc.culture(n) for n in ('european_village_house_b', 'pict_houses_e', 'roman_houses_a', 'hut_d')], ['vlandia', 'battania', 'empire', ''])

    def test_the_catalogue_lists_pieces_never_placed(self):
        cat = fv.catalogue()
        never = [p for p, r in cat.items() if r['placed'] == '0']
        self.assertGreater(len(never), 200)
        self.assertIn('pict_houses_f', never)


class Farm(unittest.TestCase):
    def test_the_same_site_gives_the_same_farm(self):
        self.assertEqual(fv.farm('farmstead_3', 'farmstead', 'battania', 'holder', 150, 1.2), fv.farm('farmstead_3', 'farmstead', 'battania', 'holder', 150, 1.2))

    def test_the_house_is_first_and_of_the_culture(self):
        for cu in fv.HOUSES:
            own = {h for v in fv.HOUSES[cu].values() for h in v}
            for kit, _ in farms(cu, 60):
                self.assertIn(kit[0][0], own)
                self.assertEqual(kit[0][1:], (0.0, 0.0, 0.0))

    def test_an_unknown_culture_builds_vlandian(self):
        kit, _ = fv.farm('farmstead_1', 'farmstead', None, 'holder', 10, 0.5)
        self.assertIn(kit[0][0], {h for v in fv.HOUSES['vlandia'].values() for h in v})

    def test_many_different_farms_from_few_meshes(self):
        for cu in ('vlandia', 'battania', 'empire'):
            sig = {fv.signature(k) + fv.signature(y) for k, y in farms(cu)}
            self.assertGreater(len(sig), 150, cu)
            self.assertGreaterEqual(len({k[0][0] for k, _ in farms(cu)}), 4, cu)

    def test_no_piece_of_a_kit_stands_in_another(self):
        for cu in fv.HOUSES:
            for kit, _ in farms(cu, 80) + farms(cu, 80, 'cottage', 'carter'):
                P = [fv.poly(p, x, y, yaw) for p, x, y, yaw in kit]
                for a in range(len(P)):
                    for b in range(a + 1, len(P)):
                        self.assertTrue(fv.apart(P[a], P[b]), (cu, kit))

    def test_a_farm_grows_with_its_age(self):
        young = [len(fv.farm(f'farmstead_{k}', 'farmstead', 'vlandia', 'holder', 10, 0.5)[0]) for k in range(60)]
        old = [len(fv.farm(f'farmstead_{k}', 'farmstead', 'vlandia', 'holder', 180, 0.5)[0]) for k in range(60)]
        self.assertEqual(set(young), {2})
        self.assertGreater(sum(old) / 60, 3.5)

    def test_standing_picks_the_house(self):
        big = set(fv.HOUSES['vlandia']['big'])
        self.assertTrue(all(fv.farm(f'f{k}', 'farmstead', 'vlandia', 'holder', 100, 2.5)[0][0][0] in big for k in range(30)))
        self.assertTrue(all(fv.farm(f'f{k}', 'farmstead', 'vlandia', 'holder', 20, 2.5)[0][0][0] in fv.HOUSES['vlandia']['mid'] for k in range(30)))
        self.assertTrue(all(fv.farm(f'c{k}', 'cottage', 'vlandia', 'cottager', 100, 0.0)[0][0][0] in fv.HOUSES['vlandia']['cot'] for k in range(30)))
        self.assertTrue(all(fv.farm(f'c{k}', 'cottage', 'vlandia', 'carter', 100, 0.0)[0][0][0] in fv.HOUSES['vlandia']['small'] for k in range(30)))

    def test_a_farm_avoids_its_neighbours_house(self):
        for k in range(40):
            first = fv.farm(f'farmstead_{k}', 'farmstead', 'battania', 'holder', 100, 2.5)[0][0][0]
            second = fv.farm(f'farmstead_{k}', 'farmstead', 'battania', 'holder', 100, 2.5, collections.Counter({first: 1}))[0][0][0]
            self.assertNotEqual(first, second)
            every = collections.Counter({h: 2 for h in fv.HOUSES['battania']['big']})
            self.assertIn(fv.farm(f'farmstead_{k}', 'farmstead', 'battania', 'holder', 100, 2.5, every)[0][0][0], fv.HOUSES['battania']['mid'])
        hut = collections.Counter({h: 9 for h in fv.HOUSES['vlandia']['cot']})
        self.assertIn(fv.farm('cottage_1', 'cottage', 'vlandia', 'cottager', 10, 0.0, hut)[0][0][0], fv.HOUSES['vlandia']['cot'])     # a cottager never borrows a house

    def test_the_yard_follows_the_farm(self):
        carts = collections.Counter()
        for k in range(200):
            _, y = fv.farm(f'farmstead_{k}', 'farmstead', 'vlandia', 'holder', 180, 0.5)
            carts.update(fv.base(p) for p, _, _, _ in y if 'cart' in p)
            self.assertTrue(all(fv.base(p).startswith('bd_') for p, _, _, _ in y))      # (PB's pieces only with their roles on)
        self.assertGreater(sum(v for c, v in carts.items() if 'broken' in c), 60)       # an old farm keeps a broken cart, most of the time
        young = [p for k in range(200) for p, _, _, _ in fv.farm(f'farmstead_{k}', 'farmstead', 'vlandia', 'holder', 20, 0.5)[1]]
        self.assertFalse([p for p in young if 'broken' in p])
        cot = [fv.farm(f'cottage_{k}', 'cottage', 'vlandia', 'cottager', 60, 0.0)[1] for k in range(100)]
        self.assertFalse([p for y in cot for p, _, _, _ in y if 'cart' in p or 'manure' in p])    # a cottager keeps no cart and no dung heap

    def test_r138_pb_pieces_off_change_nothing_on_join_by_role(self):
        sites = [(f'{kind}_{k}', kind, cu, cause, (k * 37) % 200, (0.5, 1.4, 2.6)[k % 3])
                 for k in range(150) for kind, cause in (('farmstead', 'holder'), ('cottage', 'cottager'))
                 for cu in ('vlandia', 'battania', 'empire', 'aserai')]
        was = pbp.ON[0]
        try:
            pbp.ON[0] = frozenset()
            off = [fv.farm(*a) for a in sites]
            self.assertFalse([p for kit, y in off for p, *_ in kit + y if 'cwe_pb_' in p])
            pbp.ON[0] = pbp.parse_roles('all')
            on = [fv.farm(*a) for a in sites]
            self.assertEqual(on, [fv.farm(*a) for a in sites])                       # the same site, the same farm
            self.assertEqual([k for k, _ in on], [k for k, _ in off])               # the kits (house and outbuildings) as before
            got = collections.Counter(fv.base(p) for (_, y), a in zip(on, sites) for p, *_ in y if 'cwe_pb_' in p)
            for piece in pbp.PIECES:
                self.assertIn(piece, got, f'{piece} never placed in 1,200 farms')
            for (_, y), a in zip(on, sites):
                for p, *_ in y:
                    b = fv.base(p)
                    if b.startswith('cwe_pb_'):
                        self.assertTrue(any(b in v.get(a[2], ()) for v in pbp.ROLES.values()), (b, a[2]))   # of the farm's culture
                        if b in pbp.ROLES['sheds'][a[2]] if a[2] in pbp.ROLES['sheds'] else False:
                            self.assertEqual(a[1], 'farmstead')                     # a cattle shed is a holder's
            self.assertGreater(got['cwe_pb_hen_run'], 100)
            pbp.ON[0] = pbp.parse_roles('goods')
            only = collections.Counter(fv.base(p) for a in sites for p, *_ in fv.farm(*a)[1] if 'cwe_pb_' in p)
            self.assertTrue(only and all(b in {q for v in pbp.ROLES['goods'].values() for q in v} for b in only))   # one role, its pieces only
            with self.assertRaises(SystemExit):
                pbp.parse_roles('goods,pens')                                       # (pens were cut 11-29)
        finally:
            pbp.ON[0] = was

    def test_r138_goods_stand_clear_of_their_house(self):
        # the placer leaves out a yard piece within YARD_OWN_GAP (0.5 m) of its own farm's pieces: plan 2 lost 546 that way
        was = pbp.ON[0]
        try:
            pbp.ON[0] = pbp.parse_roles('goods')
            n = 0
            for k in range(200):
                kit, y = fv.farm(f'farmstead_{k}', 'farmstead', ('vlandia', 'empire', 'battania')[k % 3], 'holder', 90, 1.4)
                house = fv.poly(kit[0][0], 0.0, 0.0, 0.0, grow=0.26)
                goods = [g for g in y if fv.base(g[0]) in fv.GOODS or fv.base(g[0]) in pbp.PIECES and 'shed' not in g[0] and 'hen' not in g[0] and 'cart' not in g[0]]
                for i, (g, dx, dy, yaw) in enumerate(goods):
                    P = fv.poly(g, dx, dy, yaw, grow=0.26)
                    self.assertTrue(fv.apart(P, house), (k, g))
                    n += 1
            self.assertGreater(n, 250)
        finally:
            pbp.ON[0] = was

    def test_r138_pb_prefab_copy_is_clean(self):
        import xml.etree.ElementTree as ET
        root = ET.parse(pbp.OUT).getroot()
        self.assertEqual([e.get('name') for e in root.findall('game_entity')], list(pbp.PIECES))
        txt = open(pbp.OUT, encoding='utf-8').read().split('-->', 1)[1]
        for bad in ('VolumeBox', 'volume_box', '"barrier"', '"moveable"', 'mobility=', 'prefab=', '<script'):
            self.assertNotIn(bad, txt)
        self.assertEqual([t.get('name') for t in root.iter('tag') if (t.get('name') or '').startswith('pb_')], [])
        for e in root.findall('game_entity'):
            tr = e.find('transform')
            self.assertEqual((tr.get('position'), tr.get('rotation_euler')), ('0.000, 0.000, 0.000', '0.000, 0.000, 0.000'), e.get('name'))
        built = pbp.build()                     # the file is what pb_pieces.py makes from R-139's copy of PB now
        for e in root.findall('game_entity'):
            ET.indent(built[e.get('name')], '	', level=1)
            self.assertEqual(ET.tostring(e).strip(), ET.tostring(built[e.get('name')]).strip(), e.get('name'))

    def test_feet_scale_and_cap_the_foundation(self):
        (x0, y0, x1, y1), z0 = fv.foot('hut_a@0.92')
        (a0, b0, a1, b1), w0 = fv.foot('hut_a')
        self.assertAlmostEqual(x1 - x0, (a1 - a0) * 0.92, places=5)
        self.assertTrue(all(-fv.FOUNDATION_MAX <= z <= 0.2 for _, z in fv.feet().values()))


if __name__ == '__main__':
    unittest.main(verbosity=0)
