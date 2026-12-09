"""LAND_MODEL L3 (R-134): standalone kinds by cause. Each predicate passes on a seeded sound row and fails on its orphan.
python -I tools/world/tests/test_ledger_l3.py"""
import copy
import os
import sys
import tempfile
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import ledger_l3 as l3  # noqa: E402
import ledger_schema as ls  # noqa: E402
import watch_sight as ws  # noqa: E402


def b(bid, kind, sid, x, y, fronts, hh='', asset='', end=''):
    return dict(bid=bid, kind=kind, settlement=sid, household=hh, fronts=fronts, x=str(x), y=str(y), asset=asset, native='0', end=end)


def world():
    """A town (2000, 2000, gate at 2100, 2000), a castle at (6000, 2000), a village at (2000, 6000); a main way east-west at
    y = 2000 with a junction at x = 4000 and a ford at x = 5000; a lane north to the village; a fall reach of the village."""
    t = dict(
        settlements=[dict(sid='town_A', kind='town', culture='vlandia', x='2000', y='2000', gates='2100.00,2000.00', parish=''),
                     dict(sid='castle_A', kind='castle', culture='vlandia', x='6000', y='2000', gates='', parish=''),
                     dict(sid='village_A', kind='village', culture='empire', x='2000', y='6000', gates='', parish='')],
        ways=[dict(wid='w_main', rank='main', polyline='2100,2000;6000,2000', joins='w_lane'),
              dict(wid='w_lane', rank='lane', polyline='2000,2100;2000,6000', joins='w_main'),
              dict(wid='w_track', rank='track', polyline='3000,2010;3000,2600', joins='w_main')],
        nodes=[dict(nid='n_j', kind='junction', x='4000', y='2000', ways='w_main'),
               dict(nid='n_f', kind='ford', x='5000', y='2000', ways='w_main')],
        water=[dict(wfid='f1', kind='fall', x='2030', y='5000', settlement='village_A'),
               dict(wfid='s1', kind='spring', x='3050', y='2500', settlement='town_A')],
        trips=[dict(tid='t1', purpose='mill', settlement='village_A')],
        households=[dict(hid='h_mill', tenure='miller'), dict(hid='h_inn', tenure='innkeeper'), dict(hid='h_br', tenure='brother'),
                    dict(hid='h_k', tenure='keeper'), dict(hid='h_g', tenure='garrison'), dict(hid='h_cot', tenure='cottager')],
        buildings=[b('mill1', 'mill', 'village_A', 2020, 5010, 'w_lane', 'h_mill'),
                   b('inn1', 'inn', 'town_A', 4010, 2020, 'w_main', 'h_inn'),
                   b('toll1', 'toll', 'castle_A', 5020, 2015, 'w_main', 'h_k'),
                   b('relay1', 'relay', 'town_A', 3500, 2020, 'w_main', 'h_k'),
                   b('abbey1', 'abbey', 'town_A', 3000, 2600, 'w_track', 'h_br'),
                   b('bath1', 'bath', 'town_A', 2200, 2050, 'w_main', 'h_k'),
                   b('tower1', 'tower', 'castle_A', 5500, 2300, 'w_main', 'h_g', asset='cwe_timber_tower_mound')],
        stations=[dict(bid='tower1', owner='castle_A', watches='w_main', next_hop='owner', sight_ok='1', keeper='h_g', top_m='11.0')])
    return t


def faults(t):
    L = l3.Ledger(t)
    return {(bid, f.split(' ')[0]) for bid, _, f in l3.common(L) + l3.causes(L)}, l3.Ledger(t)


class Sound(unittest.TestCase):
    def test_a_sound_world_has_no_fault(self):
        L = l3.Ledger(world())
        self.assertEqual(l3.common(L), [])
        self.assertEqual(l3.causes(L), [])


class Orphans(unittest.TestCase):
    def broken(self, edit):
        t = world()
        edit(t)
        L = l3.Ledger(t)
        return l3.common(L) + l3.causes(L)

    def bld(self, t, bid):
        return next(x for x in t['buildings'] if x['bid'] == bid)

    def test_a_mill_off_its_fall_fails(self):
        f = self.broken(lambda t: self.bld(t, 'mill1').update(x='2600'))
        self.assertTrue(any(b == 'mill1' and 'fall' in m for b, _, m in f))

    def test_a_mill_whose_village_grinds_nothing_fails(self):
        f = self.broken(lambda t: t.__setitem__('trips', []))
        self.assertTrue(any(b == 'mill1' and 'no grain' in m for b, _, m in f))

    def test_a_windmill_where_a_stream_falls_fails(self):
        f = self.broken(lambda t: self.bld(t, 'mill1').update(kind='windmill'))
        self.assertTrue(any(b == 'mill1' and 'watermill' in m for b, _, m in f))

    def test_an_inn_off_any_crossing_fails(self):
        f = self.broken(lambda t: self.bld(t, 'inn1').update(x='3300'))
        self.assertTrue(any(b == 'inn1' and 'crossing or junction' in m for b, _, m in f))

    def test_an_inn_on_a_lane_fails(self):
        f = self.broken(lambda t: self.bld(t, 'inn1').update(fronts='w_lane'))
        self.assertTrue(any(b == 'inn1' and 'not a main way' in m for b, _, m in f))

    def test_a_toll_the_road_rides_round_fails(self):
        f = self.broken(lambda t: self.bld(t, 'toll1').update(x='4500'))
        self.assertTrue(any(b == 'toll1' and 'ride round' in m for b, _, m in f))

    def test_a_relay_on_a_track_fails(self):
        f = self.broken(lambda t: self.bld(t, 'relay1').update(fronts='w_track'))
        self.assertTrue(any(b == 'relay1' and 'not a main way' in m for b, _, m in f))

    def test_an_abbey_far_from_water_fails(self):
        f = self.broken(lambda t: t.__setitem__('water', [w for w in t['water'] if w['wfid'] != 's1']))
        self.assertTrue(any(b == 'abbey1' and 'water' in m for b, _, m in f))

    def test_a_bath_house_away_from_the_gate_fails(self):
        f = self.broken(lambda t: self.bld(t, 'bath1').update(x='3200'))
        self.assertTrue(any(b == 'bath1' and 'gate' in m for b, _, m in f))

    def test_a_blind_tower_fails(self):
        f = self.broken(lambda t: t['stations'][0].update(next_hop='', sight_ok='0'))
        self.assertTrue(any(b == 'tower1' and 'blind' in m for b, _, m in f))

    def test_a_tower_watching_nothing_fails(self):
        f = self.broken(lambda t: t['stations'][0].update(watches=''))
        self.assertTrue(any(b == 'tower1' and 'watches nothing' in m for b, _, m in f))

    def test_a_rootless_building_fails(self):
        f = self.broken(lambda t: self.bld(t, 'inn1').update(settlement='hamlet_9'))
        self.assertTrue(any(b == 'inn1' and 'no root' in m for b, _, m in f))

    def test_a_beacon_owned_by_a_village_fails(self):
        f = self.broken(lambda t: self.bld(t, 'tower1').update(settlement='village_A'))
        self.assertTrue(any(b == 'tower1' and 'serves a castle' in m for b, _, m in f))

    def test_a_building_fronting_no_way_fails(self):
        f = self.broken(lambda t: self.bld(t, 'relay1').update(fronts=''))
        self.assertTrue(any(b == 'relay1' and 'fronts no way' in m for b, _, m in f))

    def test_a_keeperless_mill_fails(self):
        f = self.broken(lambda t: self.bld(t, 'mill1').update(household='h_cot'))
        self.assertTrue(any(b == 'mill1' and 'no keeper' in m for b, _, m in f))

    def test_a_native_piece_is_never_judged(self):
        f = self.broken(lambda t: self.bld(t, 'inn1').update(native='1', fronts=''))
        self.assertFalse(any(b == 'inn1' for b, _, _ in f))


class Stations(unittest.TestCase):
    def test_station_rows_follow_the_sight_chain(self):
        t = world()
        t['stations'] = []
        L = l3.Ledger(t)
        g = ws.Ground(np.zeros((801, 801)), 12.5)
        rows = l3.station_rows(L, g)
        self.assertEqual([r['bid'] for r in rows], ['tower1'])
        r = rows[0]
        self.assertEqual((r['owner'], r['next_hop'], r['sight_ok'], r['keeper'], r['top_m']), ('castle_A', 'owner', 1, 'h_g', '11.0'))
        self.assertEqual(r['watches'], 'w_main')     # the main way it sees most of

    def test_a_ridge_makes_the_station_blind(self):
        t = world()
        t['stations'] = []
        H = np.zeros((801, 801))
        H[:, int(5750 / 12.5):int(5800 / 12.5)] = 80.0
        rows = l3.station_rows(l3.Ledger(t), ws.Ground(H, 12.5))
        self.assertEqual((rows[0]['next_hop'], rows[0]['sight_ok']), ('', 0))


class Hooks(unittest.TestCase):
    def test_hooks_carry_the_item_and_the_root(self):
        t = world()
        t['buildings'].append(b('grange1', 'grange', 'village_A', 2100, 6100, 'w_lane', 'h_br'))
        hs = l3.hook_rows(l3.Ledger(t))
        mill = [h for h in hs if h['bid'] == 'mill1']
        self.assertEqual({(h['model'], h['item']) for h in mill}, {('VillageProduction', 'grain'), ('Hearth', '')})
        self.assertTrue(all(h['target'] == 'village_A' and h['requires'] == 'not_raided' for h in mill))
        self.assertEqual([h['item'] for h in hs if h['bid'] == 'grange1'], ['olives'])    # an Imperial grange
        self.assertEqual(len({h['hook_id'] for h in hs}), len(hs))

    def test_hook_ids_are_stable(self):
        a = [h['hook_id'] for h in l3.hook_rows(l3.Ledger(world()))]
        bb = [h['hook_id'] for h in l3.hook_rows(l3.Ledger(copy.deepcopy(world())))]
        self.assertEqual(a, bb)

    def test_written_tables_pass_the_schema_check(self):
        with tempfile.TemporaryDirectory() as d:
            L = l3.Ledger(world())
            ls.write(os.path.join(d, 'hooks.tsv'), 'hooks', l3.hook_rows(L), made_by='test')
            ls.write(os.path.join(d, 'stations.tsv'), 'stations', l3.station_rows(L, ws.Ground(np.zeros((801, 801)), 12.5)), made_by='test')
            for t in ('hooks', 'stations'):
                head, rows = ls.read(os.path.join(d, t + '.tsv'))
                self.assertEqual(tuple(head), ls.columns(t))
                self.assertTrue(rows)


if __name__ == '__main__':
    unittest.main()
