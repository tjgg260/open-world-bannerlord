"""python -I tools/design/things_to_do/ride_meetings_test.py   (R-125; no game, a second)

The ride's counter, its rule against the C# source, and the offline plan on a made-up world.
"""
import os
import re
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import ride_meetings as rm      # noqa: E402

CS = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'src', 'Gameplay', 'Logic', 'MeetingRules.cs')

LOG = """17:46:20.459 autotest:   ridetour: 5 settlements, 4391 m at 12 m/s (~366 s); private 13888 MB
17:46:30.000 wildlife: 6 deer (stand-in) for cell 4_4 at (3000,4000)
17:47:20.459 foraging: a rider told of mushrooms at (3635,5018)
17:47:40.459 foraging: a rider told of wild greens at (3112,4382)
17:48:50.459 worksite: told a rider of field site 262 (Rodetan) at 59 m
17:49:50.286 wayside: a rider told of w_3047_3576 (camp), a tale: poachers
17:50:00.000 wayside: a rider told of w_1_1 (cart)
17:52:26.334 autotest:   ridetour done: 4391 m, leg 6/5; 234 frames
17:53:00.000 foraging: a rider told of berries at (1,1)
"""


# LandPresence.Unit of two texts, the same in the C# test
PRESENCE = (0.5084872841835022, 0.6964163184165955)


class Counting(unittest.TestCase):
    def test_a_ride_is_read_from_its_start_to_its_end(self):
        meet, maybe, ride_s, metres, speed = rm.read_log(LOG.splitlines())
        self.assertEqual([k for _, k, _ in meet], ['herbs', 'herbs', 'work:field', 'tale', 'wayside:cart'])     # the one after the end is not counted
        self.assertEqual((metres, speed), (4391.0, 12.0))
        self.assertAlmostEqual(meet[0][0], 60.0, 2)
        self.assertAlmostEqual(ride_s, 365.875, 2)
        self.assertEqual(maybe, {'game': 1})

    def test_a_log_without_a_ride(self):
        self.assertIsNone(rm.read_log(['17:00:00.000 nothing here']))

    def test_a_ride_past_midnight(self):
        lines = ['23:59:50.000 ridetour: 1 settlements, 100 m at 8 m/s (~12 s)', '00:00:10.000 foraging: a rider told of herbs at (1,2)', '00:00:20.000 ridetour done: 100 m']
        meet, _, ride_s, _, _ = rm.read_log(lines)
        self.assertAlmostEqual(meet[0][0], 20.0, 3)
        self.assertAlmostEqual(ride_s, 30.0, 3)

    def test_the_bar(self):
        good = [(float(t), k, str(t)) for t, k in zip(range(60, 360, 60), ['mill', 'shrine', 'mill', 'shrine', 'farmstead'])]
        s = rm.summary(good, 360.0)
        self.assertTrue(s['ok'])
        self.assertEqual(s['repeats'], 0)
        self.assertFalse(rm.summary(good, 900.0)['ok'])                                             # too few for so long a ride
        self.assertFalse(rm.summary([(60.0, 'mill', 'a'), (120.0, 'mill', 'b')], 180.0)['ok'])       # two of a kind in a row
        self.assertFalse(rm.summary([], 360.0)['ok'])
        self.assertEqual(rm.summary([(60.0, 'mill', 'a')], 360.0)['worst_gap'], 300.0)               # the ride's end counts

    def test_the_whole_retained_table_counts_the_same_way_each_time(self):
        a = rm.summary(rm.read_log(LOG.splitlines())[0], 365.875)
        self.assertEqual(a, rm.summary(rm.read_log(LOG.splitlines())[0], 365.875))


class SameRuleAsTheGame(unittest.TestCase):
    def setUp(self):
        with open(CS, encoding='utf-8') as fh:
            self.src = fh.read()

    def number(self, name):
        m = re.search(r'\b' + name + r' = ([\d.]+)f', self.src)
        self.assertIsNotNone(m, name)
        return float(m[1])

    def test_constants(self):
        for py, cs in ((rm.GAP_DAY, 'GapDay'), (rm.GAP_NIGHT, 'GapNight'), (rm.SAME_KIND, 'SameKind'), (rm.NIGHT_FROM, 'NightFrom'), (rm.NIGHT_TO, 'NightTo'),
                       (rm.GAP_OVER, 'GapOver')):
            self.assertEqual(py, self.number(cs), cs)
        self.assertEqual(rm.OVER, int(re.search(r'const int Over = (\d+);', self.src)[1]))

    def test_tables(self):
        tells = dict((k, float(v)) for k, v in re.findall(r'\["(\w+)"\] = ([\d.]+)f', self.src))
        self.assertEqual(rm.TELL, tells)
        weights = dict((k, int(v)) for k, v in re.findall(r'\["(\w+)"\] = (\d+)[,\s]', self.src))
        self.assertEqual(rm.WEIGHT, weights)


class EveryCountedLineIsReal(unittest.TestCase):
    """A counted line that the game never writes is counted never (inn telling: was first guessed as 'inn: a rider told of')."""

    SRC = os.path.join(HERE, '..', '..', '..', 'CalradiaWorldEngine', 'src', 'Gameplay')
    # the text each TOLD pattern keys on, the file that writes it
    LINES = {
        'wayside: a rider told of {f.Id} ({f.Kind})': 'Alive/Wayside.cs', 'foraging: a rider told of {Describe(': 'Survival/Gathering.cs',
        'fishing: a rider told of the pitch at (': 'Alive/Fishing.cs', 'worksite: told ': 'Alive/WorkSiteTasks.cs',
        'places: sighted {pl.Id} ({pl.Class}, {pl.Template})': 'Alive/Places.cs', 'places: found {pl.Id} ({pl.Class}, {pl.Template})': 'Alive/Places.cs',
        'happenings: {kind} built at (': 'Alive/Happenings.cs', 'inn telling: {s.Id} ({s.Kind}, {s.Template}) at ': 'Wilderness/InnTelling.cs',
    }
    SAMPLES = [
        ('wayside: a rider told of w_1_1 (cart)', 'wayside:cart'), ('wayside: a rider told of w_1_1 (camp), a tale: poachers', 'tale'),
        ('foraging: a rider told of wild greens at (10,-20)', 'herbs'), ('fishing: a rider told of the pitch at (10,20)', 'fishing'),
        ('worksite: told a rider of field site 262 (Rodetan) at 59 m', 'work:field'), ('worksite: told on foot of quarry site 3 (Calioc) at 5 m', 'work:quarry'),
        ('places: sighted wild_tower_1 (lookout, tower) at 120 m, ahead', 'place:lookout'), ('places: found wild_ruin_1 (ruin, keep): old', 'place:ruin'),
        ('happenings: pilgrims built at (1,2), 551 m from the player, near X: 3 people', 'scene:pilgrims'),
        ('inn telling: wild_inn_1 (inn, inn_a) at 240 m, ahead', 'inn'), ('inn telling: wild_relay_post_1 (relay_post, r) at 200 m, ahead', 'place:relay_post'),
        ('meeting: farmstead lp_farmstead_3', 'farmstead'),
    ]

    def test_every_line_is_written_by_the_source(self):
        for text, where in self.LINES.items():
            with open(os.path.join(self.SRC, where), encoding='utf-8') as fh:
                self.assertIn(text, fh.read(), where)

    def test_every_pattern_reads_its_sample_and_nothing_else(self):
        used = set()
        for line, want in self.SAMPLES:
            hits = [i for i, (rx, _) in enumerate(rm.TOLD) if rx.search(line)]
            self.assertEqual(len(hits), 1, line)
            rx, made = rm.TOLD[hits[0]]
            self.assertEqual(made(rx.search(line))[0], want)
            used.add(hits[0])
        self.assertEqual(used, set(range(len(rm.TOLD))))


class Arbiter(unittest.TestCase):
    def test_the_gap_and_the_kind(self):
        # b is 10 s after a; d is 10 s after c; e is a mill 50 s after the mill c; f, the same second, is a shrine and 50 s after c
        c = [(0.0, 'shrine', 'a'), (10.0, 'mill', 'b'), (50.0, 'mill', 'c'), (60.0, 'shrine', 'd'), (100.0, 'mill', 'e'), (100.0, 'shrine', 'f')]
        self.assertEqual([i for _, _, i in rm.arbitrate(c, 12.0)], ['a', 'c', 'f'])

    def test_a_much_rarer_thing_does_not_wait_the_gap(self):
        self.assertEqual([i for _, _, i in rm.arbitrate([(0.0, 'herbs', 'a'), (14.0, 'inn', 'b'), (16.0, 'inn', 'c'), (17.0, 'shrine', 'd')], 12.0)], ['a', 'c'])

    def test_the_same_sequence_as_the_c_sharp_test(self):
        kinds = ['farmstead', 'shrine', 'field', 'mill', 'pasture', 'gallows']
        out = rm.arbitrate([(i * 30.0, kinds[i % 6], f'p{i}') for i in range(24)], 12.0)
        self.assertEqual([(t, k) for t, k, _ in out[:3]], [(0.0, 'farmstead'), (60.0, 'field'), (90.0, 'mill')])
        for (t0, k0, _), (t1, k1, _) in zip(out, out[1:]):
            self.assertNotEqual(k0, k1)
            self.assertLessEqual(t1 - t0, 120.0)
            if t1 - t0 < rm.GAP_DAY:
                self.assertGreaterEqual(t1 - t0, rm.GAP_OVER)
                self.assertGreaterEqual(rm.WEIGHT[k1], rm.WEIGHT[k0] + rm.OVER)

    def test_the_same_kind_waits_four_minutes(self):
        c = [(0.0, 'shrine', 'a'), (100.0, 'shrine', 'b'), (241.0, 'shrine', 'c')]
        self.assertEqual([i for _, _, i in rm.arbitrate(c, 12.0)], ['a', 'c'])

    def test_night_is_quieter(self):
        c = [(t * 45.0, k, str(t)) for t, k in enumerate(['shrine', 'mill', 'farmstead', 'gallows', 'inn', 'hamlet'])]
        self.assertEqual(len(rm.arbitrate(c, 12.0)), 6)
        self.assertLess(len(rm.arbitrate(c, 23.0)), 6)

    def test_the_rarer_goes_first_at_the_same_moment(self):
        self.assertEqual(rm.arbitrate([(5.0, 'field', 'f'), (5.0, 'inn', 'i')], 12.0)[0][2], 'i')

    def test_two_finer_kinds_are_two_kinds(self):
        c = [(0.0, 'wayside:cart', 'a'), (60.0, 'wayside:cart', 'b'), (60.0, 'wayside:trough', 'c')]
        self.assertEqual([i for _, _, i in rm.arbitrate(c, 12.0)], ['a', 'c'])

    def test_one_place_speaks_once(self):
        self.assertEqual(len(rm.arbitrate([(0.0, 'mill', 'm'), (500.0, 'mill', 'm')], 12.0)), 1)


class PlannedRide(unittest.TestCase):
    """A made-up 1.6 km road along x with a place each 400 m, and one far off it."""

    ROAD = [(float(x), 0.0) for x in range(0, 1601, 100)]

    def test_points_in_reach_and_not(self):
        pts = [('shrine', 's', 400.0, 30.0), ('mill', 'm', 800.0, 100.0), ('farmstead', 'f', 1200.0, 90.0), ('hamlet', 'far', 800.0, 2000.0)]
        told, cands, unseen, ride_s = rm.plan_ride(pts, self.ROAD, 8.0, 12.0)
        self.assertEqual([k for _, k, _ in told], ['shrine', 'mill', 'farmstead'])
        self.assertEqual(dict(unseen), {'hamlet': 1})
        self.assertEqual(ride_s, 200.0)

    def test_a_place_held_back_speaks_later_while_it_is_still_in_reach(self):
        # the mill (reach 140) is told at 660 m, 82 s; the smithy (reach 90) comes into reach at 910 m, 114 s, 31 s after it: held back (not
        # much rarer), asked again, told once the 40 s have passed at 123 s, and it is still in reach (until 136 s). A smithy at 840 m would be
        # ridden past at 116 s, before its 40 s were up: never told, as the rule has it.
        told, cands, _, _ = rm.plan_ride([('mill', 'm', 800.0, 0.0), ('smithy', 's', 1000.0, 0.0)], self.ROAD, 8.0, 12.0)
        self.assertEqual([k for _, k, _ in told], ['mill', 'smithy'])
        self.assertGreaterEqual(told[1][0] - told[0][0], rm.GAP_DAY)
        self.assertLess(told[1][0] - told[0][0], rm.GAP_DAY + 3.0)
        self.assertEqual(len(cands), 2)
        told, _, _, _ = rm.plan_ride([('mill', 'm', 800.0, 0.0), ('smithy', 's', 840.0, 0.0)], self.ROAD, 8.0, 12.0)
        self.assertEqual([k for _, k, _ in told], ['mill'])

    def test_a_place_passed_twice_can_speak_on_the_way_back(self):
        # out and back along the same road: the second pass asks again
        road = self.ROAD + self.ROAD[::-1][1:]
        pts = [('mill', 'm', 800.0, 0.0), ('smithy', 's', 830.0, 0.0)]
        told, _, _, ride_s = rm.plan_ride(pts, road, 8.0, 12.0)
        self.assertEqual([k for _, k, _ in told], ['mill', 'smithy'])
        self.assertLess(told[-1][0], ride_s)

    def test_one_place_speaks_once_on_a_whole_ride(self):
        road = self.ROAD + self.ROAD[::-1][1:] + self.ROAD[1:]
        told, _, _, _ = rm.plan_ride([('mill', 'm', 800.0, 0.0)], road, 8.0, 12.0)
        self.assertEqual(len(told), 1)

    def test_presence_is_the_c_sharps(self):
        # (the same numbers are in LandMeetTests.PresenceIsTheSameAsThePlanners)
        self.assertAlmostEqual(rm.unit('lp_lurk_3|land_company|10'), PRESENCE[0], places=6)
        self.assertAlmostEqual(rm.unit('a|b|0'), PRESENCE[1], places=6)
        n = sum(rm.here(f'lp_lurk_{i}', 'land_company', w * 3.0 + 1.0, 0.2) for i in range(49) for w in range(200))
        self.assertAlmostEqual(n / (49 * 200), 0.2, delta=0.02)
        self.assertEqual(rm.here('p', 'e', 30.0, 0.5), rm.here('p', 'e', 32.9, 0.5))

    def test_people_along_a_road_are_those_who_are_there_now(self):
        places = [dict(id='l1', kind='lurk', x='500', y='5', flow='40', built='0', founded=''), dict(id='l2', kind='lurk', x='900', y='5', flow='40', built='0', founded=''),
                  dict(id='far', kind='lurk', x='500', y='400', flow='40', built='0', founded='')]
        events = [('e', {'lurk'}, 'flow>=10', (5.0, 21.0), 1.0)]
        def holds(cond, row, year):
            return float(row['flow']) >= 10
        rides, near, possible, _ = rm.meet_rides(places, events, holds, self.ROAD, 8.0, 1, (12.0,), 300)
        self.assertEqual([r['id'] for r, _ in near], ['l1', 'l2'])
        self.assertEqual([i for _, _, i in rides[0]], ['l1'])                      # the second, the same kind, is 50 s on: held back
        rides, *_ = rm.meet_rides(places, [('e', {'lurk'}, 'flow>=10', (5.0, 21.0), 0.0)], holds, self.ROAD, 8.0, 3, (12.0,), 300)
        self.assertEqual(sum(map(len, rides)), 0)                                  # nobody is there
        rides, *_ = rm.meet_rides(places, events, holds, self.ROAD, 8.0, 2, (1.0,), 300)
        self.assertEqual(sum(map(len, rides)), 0)                                  # not at night

    def test_the_place_is_met_where_the_road_first_comes_within_its_reach(self):
        told, _, _, _ = rm.plan_ride([('shrine', 's', 800.0, 0.0)], self.ROAD, 8.0, 12.0)
        self.assertAlmostEqual(told[0][0], (800.0 - rm.TELL['shrine']) / 8.0, 0)

    def test_the_road_graph_route(self):
        with tempfile.TemporaryDirectory() as d:
            for name, text in (('native_road_nodes_t.tsv', '0\tgate:a\t1000.0\t1000.0\n1\tend\t1500.0\t1000.0\n2\tgate:b\t2000.0\t1000.0\n'),
                               ('native_road_graph_t.tsv', '0\tT2\tv\tr\t\t0\t1\t1000.0,1000.0 1500.0,1000.0\n'
                                                           '1\tT2\tv\tr\t\t1\t2\t1500.0,1000.0 2000.0,1000.0\n')):
                with open(os.path.join(d, name), 'w', encoding='utf-8') as fh:
                    fh.write(text)
            nodes, adj = rm.road_graph(d, 't', 1000.0, 1000.0)
            pts = rm.route(nodes, adj, 0, 2)
            self.assertEqual(pts[0], (0.0, 0.0))
            self.assertEqual(pts[-1], (1000.0, 0.0))        # map metres less the window's origin
            self.assertIsNone(rm.route(nodes, adj, 0, 99))


if __name__ == '__main__':
    unittest.main()
