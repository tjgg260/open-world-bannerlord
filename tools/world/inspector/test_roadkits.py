"""P8 (region road kits, R-154) on a stub world, and road_kits.tsv's own rules. python -I test_roadkits.py (from inspector)."""
import os
import sys
import unittest

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
import road_kits  # noqa: E402
import roadkits  # noqa: E402


def row(culture, rank, role, piece, src='native', analogue='', spacing='every junction', line=1):
    r = dict(culture=culture, rank=rank, role=role, piece=piece, src=src, native_analogue=analogue, spacing=spacing, where='',
             line=line)
    r['ranks'] = tuple(rank.split(','))
    r['spacing_kind'], r['spacing_n'] = road_kits.spacing(spacing)
    return r


class W:
    def __init__(self, pieces):
        """pieces: [(name, x, y, key)]"""
        self.rows = [[str(k), 'scene.xscene', key, '', 'prop', n] for k, (n, x, y, key) in enumerate(pieces)]
        self.M = np.zeros((len(pieces), 3, 4))
        for k, (n, x, y, key) in enumerate(pieces):
            self.M[k] = np.eye(3, 4)
            self.M[k][0, 3], self.M[k][1, 3] = x, y
        self.n_base = len(pieces)


def net():
    """Two roads: an empire main road along y=0 (0..3000) and a battania lane along x=0 (0..-2000), meeting at a junction
    (node 0) with a third, empire main, stub (0..-500 along y)."""
    nodes = [dict(id=0, kind='j', pos=(0, 0), segs=[0, 1, 2]), dict(id=1, kind='end', pos=(3000, 0), segs=[0]),
             dict(id=2, kind='end', pos=(0, -2000), segs=[1]), dict(id=3, kind='end', pos=(-500, 0), segs=[2])]
    segs = [dict(i=0, tier=1, culture='empire', flags='rank=main', a=0, b=1, pts=[(0, 0), (3000, 0)], length=3000.0),
            dict(i=1, tier=2, culture='battania', flags='rank=lane', a=0, b=2, pts=[(0, 0), (0, -2000)], length=2000.0),
            dict(i=2, tier=1, culture='empire', flags='rank=main', a=0, b=3, pts=[(0, 0), (-500, 0)], length=500.0)]
    return nodes, segs


ROWS = [row('empire', 'main', 'milestone', 'cwe_milestone_empire', 'own', spacing='1500 m'),
        row('empire', 'main,lane', 'junction_marker', 'empire_statue_bust_place_a'),
        row('battania', 'main,lane', 'junction_marker', 'battania_stone_a'),
        row('battania', 'main,lane', 'junction_marker', 'cwe_standing_stone_battania', 'own'),
        row('empire', 'main,lane', 'bridge', 'stone_bridge_wide', spacing='spot'),
        row('battania', 'track,footpath', 'causeway', 'need new', 'new', 'log_beech_group_a', spacing='spot')]


def run(pieces, rows=ROWS, bbox=None, parts=None):
    return roadkits.p8('M', 'scene', W(pieces), rows=rows, net=net(), bbox=bbox, parts={} if parts is None else parts)


GOOD = [('cwe_milestone_empire', 1500, 4, 'road_kit:empire:milestone:0'),
        ('cwe_milestone_empire', 3000, -4, 'road_kit:empire:milestone:1'),
        ('empire_statue_bust_place_a', 6, 6, 'road_kit:empire:junction_marker:0'),
        ('battania_stone_a', -6, -8, 'road_kit:battania:junction_marker:0')]


def sev(r):
    return sorted((f['sev'], f['id']) for f in r.findings)


class P8(unittest.TestCase):
    def test_good_world_passes(self):
        r = run(GOOD)
        self.assertEqual(r.findings, [], r.findings)
        self.assertEqual(r.cov['judged'], 4)

    def test_wrong_region_fails(self):
        r = run(GOOD + [('battania_stone_a', 2000, 5, 'road_kit:x')])
        self.assertIn(('fail', 'P8:road_kit:x'), sev(r))

    def test_wrong_rank_is_a_finding(self):
        rows = ROWS + [row('empire', 'lane', 'shrine', 'empire_house_shrine_a', spacing='1 in 3 junctions')]
        r = run(GOOD + [('empire_house_shrine_a', 800, 20, 'road_kit:y')], rows)
        self.assertIn(('finding', 'P8:road_kit:y'), sev(r))

    def test_silent_role_fails(self):
        r = run([p for p in GOOD if 'battania' not in p[3]])
        self.assertIn(('fail', 'P8:silent:battania:junction_marker'), sev(r))

    def test_spot_rows_not_silent(self):
        r = run(GOOD)
        self.assertFalse(any('bridge' in f['id'] or 'causeway' in f['id'] for f in r.findings))

    def test_thin_spacing_is_a_finding(self):
        # 3500 m of empire main asks ~2.3 milestones at 1500 m; one is under half
        r = run([p for p in GOOD if p[3] != 'road_kit:empire:milestone:1'][:1] + GOOD[2:])
        self.assertIn(('finding', 'P8:thin:empire:milestone'), sev(r))

    def test_alternates_counted_once(self):
        # one junction: battania_stone_a or the standing stone; one of either is enough
        rs = roadkits.Roads(*net())
        self.assertEqual(roadkits.expected([ROWS[2], ROWS[3]], rs, 'battania'), 1)

    def test_land_growth_stone_not_judged(self):
        r = run(GOOD + [('battania_stone_a', 2000, 5, 'lg/rubble/3')])
        self.assertEqual(r.findings, [])

    def test_no_kit_not_judged(self):
        r = run([('stone_pile_a', 10, 10, 'lg/rubble/1')])
        self.assertEqual(r.cov['judged'], 0)
        self.assertEqual(r.findings, [])

    def test_off_road_piece_unjudged(self):
        r = run(GOOD + [('cwe_milestone_empire', 1500, 400, 'road_kit:z')])
        self.assertEqual(len(r.unjudged), 1)

    def test_new_piece_size(self):
        rows = ROWS[:-1] + [row('battania', 'track,footpath', 'causeway', 'cwe_causeway_battania', 'new', 'log_beech_group_a',
                                spacing='spot')]
        sizes = {'cwe_causeway_battania': (4.0, 3.0, 0.5), 'log_beech_group_a': (4.0, 2.5, 0.6)}
        self.assertEqual(run(GOOD, rows, sizes.get).findings, [])
        sizes['cwe_causeway_battania'] = (12.0, 3.0, 0.5)
        self.assertIn(('finding', 'P8:size:cwe_causeway_battania'), sev(run(GOOD, rows, sizes.get)))

    def test_composed_piece_by_its_key(self):
        rows = ROWS[:-1] + [row('battania', 'lane', 'causeway', 'cwe_causeway_battania', 'new', 'log_beech_group_a', spacing='spot')]
        parts = [('log_beech_d', 0.5, -1500 + 0.5 * j, f'road_kit:battania:causeway:7/{j}') for j in range(8)]
        r = run(GOOD + parts, rows, parts={'cwe_causeway_battania': {}})
        self.assertEqual(r.findings, [])
        self.assertEqual(r.cov['judged'], 5, 'eight parts are one piece')
        # the same parts on the empire road: a Battanian causeway out of its region
        wrong = [('log_beech_d', 1000 + 0.5 * j, 3, f'road_kit:battania:causeway:8/{j}') for j in range(8)]
        self.assertIn(('fail', 'P8:road_kit:battania:causeway:8/0'), sev(run(GOOD + wrong, rows, parts={'cwe_causeway_battania': {}})))

    def test_parse_key(self):
        self.assertEqual(roadkits.parse_key('road_kit:sturgia:waymark:12/1'), ('sturgia', 'waymark', 'road_kit:sturgia:waymark:12'))
        self.assertEqual(roadkits.parse_key('tile_c/road_kit:nord:waymark:3'), ('nord', 'waymark', 'road_kit:nord:waymark:3'))
        self.assertIsNone(roadkits.parse_key('road_kit:x'))
        self.assertIsNone(roadkits.parse_key('lg/rubble/1'))

    def test_shipped_parts_pass(self):
        rows, parts = road_kits.load(), road_kits.load_parts()
        self.assertEqual(len(parts), 5)
        prefabs = {p['part'] for vs in parts.values() for ps in vs.values() for p in ps}
        self.assertEqual(road_kits.part_faults(parts, rows, prefabs, set()), [])
        bad = {'cwe_x': {'a': [dict(part='log_beech_d', scale=0.3, line=2, dx=0, dy=0, dz=0, yaw=0, pitch=0, roll=0)]}}
        f = road_kits.part_faults(bad, rows, prefabs, set())
        self.assertTrue(any('scale' in x for x in f) and any('no new row' in x for x in f))

    def test_rank_of(self):
        self.assertIsNone(roadkits.rank_of(dict(tier=1, flags='')), 'the tier is no rank (S5 12-02)')
        self.assertIsNone(roadkits.rank_of(dict(tier=3, flags='footpath')))
        self.assertEqual(roadkits.rank_of(dict(tier=2, flags='rank=main')), 'main')
        self.assertEqual(roadkits.rank_of(dict(tier=3, flags='lg;rank=footpath')), 'footpath')

    def test_unranked_graph_judges_region_and_silence_only(self):
        n, s = net()
        for x in s:
            x['flags'] = ''
        W_ = W(GOOD[:1] + GOOD[2:] + [('empire_house_shrine_a', 800, 20, 'road_kit:y'), ('battania_stone_a', 2000, 5, 'road_kit:x')])
        rows = ROWS + [row('empire', 'lane', 'shrine', 'empire_house_shrine_a', spacing='1 in 3 junctions')]
        r = roadkits.p8('M', 'scene', W_, rows=rows, net=(n, s))
        self.assertEqual(sev(r), [('fail', 'P8:road_kit:x')], 'region still fails; no rank or thin findings')
        self.assertTrue(any('no rank=' in x for x in r.notes))
        W2 = W([p for p in GOOD if 'battania' not in p[3]])
        self.assertIn(('fail', 'P8:silent:battania:junction_marker'), sev(roadkits.p8('M', 'scene', W2, rows=ROWS, net=net_unranked())))


def net_unranked():
    n, s = net()
    for x in s:
        x['flags'] = ''
    return n, s


class Table(unittest.TestCase):
    def test_shipped_table_loads_and_keeps_its_rules(self):
        rows = road_kits.load()
        self.assertGreaterEqual(len(rows), 40)
        self.assertEqual(road_kits.rule_faults(rows), [])

    def test_spacing_forms(self):
        self.assertEqual(road_kits.spacing('350 m'), ('metres', 350.0))
        self.assertEqual(road_kits.spacing('1 in 4 milestones'), ('one_in_milestones', 4.0))
        self.assertEqual(road_kits.spacing('every junction of 3+ ways and gate')[0], 'every_junction')
        self.assertEqual(road_kits.spacing('each field gate')[0], 'each')
        with self.assertRaises(ValueError):
            road_kits.spacing('now and then')

    def test_rules_catch_bad_rows(self):
        bad = [row('empire', 'main', 'bridge', 'stone_bridge_wide', spacing='spot'),
               row('empire', 'main', 'bridge', 'need new', 'new', '', spacing='spot'),
               row('atlantis', 'highway', 'x', 'y')]
        f = road_kits.rule_faults(bad)
        self.assertTrue(any('native analogue' in x for x in f))
        self.assertTrue(any('native first' in x for x in f))
        self.assertTrue(any('culture' in x for x in f))
        self.assertTrue(any('rank' in x for x in f))

    def test_name_faults(self):
        rows = [row('empire', 'main', 'p', 'no_such_prefab'), row('empire', 'main', 'q', 'cwe_nothing', 'own')]
        f = road_kits.name_faults(rows, {'empire_road_floor_a'}, {'cwe_signpost'})
        self.assertEqual(len(f), 2)


if __name__ == '__main__':
    unittest.main()
