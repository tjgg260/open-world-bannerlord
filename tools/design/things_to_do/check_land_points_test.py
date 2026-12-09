"""python -I tools/design/things_to_do/check_land_points_test.py"""
import importlib.util
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
spec = importlib.util.spec_from_file_location('clp', ROOT / 'tools' / 'check_land_points.py')
clp = importlib.util.module_from_spec(spec)
spec.loader.exec_module(clp)

HEAD = '# id\tkind\tx\ty\tz\tfacing\towner\tculture\tcause_code\tfounded\thouseholds\tflow\tbuilt\tlinks\troles\troad'


def row(**kw):
    cells = dict(id='a', kind='inn', x='0', y='0', z='0', facing='', owner='', culture='', cause_code='custom', founded='100', households='', flow='20', built='1', links='', roles='', road='5')
    cells.update(kw)
    return '\t'.join(cells[c] for c in HEAD.lstrip('# ').split('\t'))


def run(*rows, year='# run_year=300', known=frozenset({'town_V1', 'village_V1_1'}), **kw):
    with tempfile.NamedTemporaryFile('w', suffix='.tsv', delete=False, encoding='utf-8') as f:
        f.write('\n'.join([year, HEAD, *rows]) + '\n')
    rows_, y = clp.read(f.name)
    Path(f.name).unlink()
    return clp.check(rows_, y, known=set(known), **kw)


class Tests(unittest.TestCase):
    def problem(self, text, *rows, **kw):
        p, _ = run(*rows, **kw)
        self.assertTrue(any(text in x for x in p), (text, p))

    def test_a_good_table_has_no_problem(self):
        p, r = run(row(), row(id='b', kind='lurk', x='900', flow='40', built='0', cause_code='lonely'))
        self.assertEqual(p, [])
        self.assertTrue(any(x.startswith('inn: 1, 1 stand, 1 an event') for x in r), r)
        self.assertTrue(any(x.startswith('lurk: 1, 1 stand, 1 an event') for x in r), r)

    def test_rows_the_game_leaves_out(self):
        self.problem('no id', row(id=''))
        self.problem('not a number', row(x='nan'))
        self.problem('id used 2 times', row(), row(x='500'))
        self.problem('run_year', row(), year='# nothing')

    def test_things_the_campaign_does_not_have(self):
        self.problem('culture elvish', row(culture='elvish'))
        self.problem('no settlement', row(owner='town_X9'))
        self.problem('leads nowhere', row(links='market:town_X9'))
        self.problem('not role:id', row(links='market'))
        self.problem('role', row(roles='alewife'))
        p, _ = run(row(links='market:town_V1;shrine:b', roles='alewife:8-22', owner='town_V1', culture='vlandia'), row(id='b', kind='cross', x='800', cause_code='cart_over'))
        self.assertEqual(p, [])

    def test_two_of_a_kind_at_one_spot_are_a_duplicate_but_two_kinds_are_not(self):
        self.problem('two of a kind', row(), row(id='b', x='12'))
        self.problem('two of a kind', row(x='29'), row(id='b', x='31'))
        p, _ = run(row(), row(id='b', kind='alehouse', x='12'))
        self.assertEqual(p, [])

    def test_anchors_causes_and_trips(self):
        self.problem('anchor of no place', row(), anchors=[{'point_id': 'zz', 'role': 'approach'}])
        self.problem('no sentence', row(), causes={'grain'})
        self.problem("src 'x'", row(), trips=[{'from': 'a', 'to': 'b', 'src': 'x'}])

    def test_a_house_not_built_is_said_to_come_later(self):
        _, r = run(row(built='0'))
        self.assertTrue(any('land_house' in x and 'will when they are built' in x for x in r), r)

    def test_a_kind_or_cause_without_an_event_is_said(self):
        _, r = run(row(kind='windmill', households='20', cause_code='grain'), row(id='b', kind='gallows', x='800'), row(id='c', kind='cross', x='1600', cause_code='lightning'))
        self.assertTrue(any('gallows' in x and 'NO EVENT' in x for x in r), r)
        self.assertTrue(any('cause lightning' in x and 'NO EVENT ANSWERS' in x for x in r), r)
        self.assertTrue(any(x.startswith('windmill: 1') and '0 an event' in x for x in r), r)   # (too few households: its state doesn't come up)

    def test_crosses_within_memory_are_counted(self):
        _, r = run(row(id='a', kind='cross', cause_code='cart_over', founded='264'), row(id='b', kind='cross', x='900', cause_code='cart_over', founded='113'))
        self.assertTrue(any('1 within 40 years, 1 within 90' in x for x in r), r)

    def test_a_stretch_off_the_road_is_said(self):
        _, r = run(row(id='a', kind='lurk', cause_code='lonely', road='400'), row(id='b', kind='lurk', x='900', cause_code='lonely', road='10'))
        self.assertTrue(any('1 of 2 over 60 m' in x for x in r), r)

    def test_what_only_play_knows_counts_as_possible(self):
        self.assertIsNone(clp.holds('robbed<=3', {}, 300))
        self.assertFalse(clp.holds('robbed<=3;flow>=10', {'flow': '5'}, 300))
        self.assertTrue(clp.holds('flow>=10', {'flow': '12'}, 300))
        self.assertFalse(clp.holds('age<=40', {'founded': '100'}, None))


if __name__ == '__main__':
    unittest.main()
