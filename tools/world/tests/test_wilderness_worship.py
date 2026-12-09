"""R-134: the whole map's worship by its settlements (wilderness.worship). python -I tools/world/tests/test_wilderness_worship.py"""
import math
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import wilderness as wd  # noqa: E402


class FakeS:
    def __init__(self, places, camp, bad=()):
        self.places, self.camp, self.rows, self.bad = places, camp, [], bad

    def ok(self, kind, x, y, min_to_same=None, radius=None):
        if any(math.hypot(x - bx, y - by) < 50.0 for bx, by in self.bad):
            return False
        return not (min_to_same and any(r['kind'] == kind and math.hypot(r['x'] - x, r['y'] - y) < min_to_same for r in self.rows))

    def add(self, kind, x, y, heading=0.0, culture=None, owner=None, flags=(), template=None, radius=None):
        self.rows.append(dict(kind=kind, x=x, y=y, culture=culture, owner=owner, template=template or kind, radius=radius))
        return self.rows[-1]


class Ground:
    def highest_near(self, x, y, r):
        return x + r, y


def place(kind, x, y, outer=100.0):
    return dict(kind=kind, x=x, y=y, outer=outer)


class Worship(unittest.TestCase):
    def test_every_kind_once_by_its_cause(self):
        places = dict(town_S=place('town', 0.0, 0.0), village_S1=place('village', 2000.0, 0.0), village_S2=place('village', 2500.0, 0.0),
                      town_A=place('town', 20000.0, 0.0), village_A1=place('village', 22000.0, 0.0),
                      village_K1=place('village', 40000.0, 0.0), castle_N=place('castle', 60000.0, 0.0), village_X=place('village', 80000.0, 0.0))
        camp = dict(town_S=dict(culture='sturgia'), village_S1=dict(culture='sturgia', bound='town_S'), village_S2=dict(culture='sturgia', bound='town_S'),
                    town_A=dict(culture='aserai'), village_A1=dict(culture='aserai', bound='town_A'), village_K1=dict(culture='khuzait'),
                    castle_N=dict(culture='nord'), village_X=dict(culture='battania'))
        S = FakeS(places, camp)
        n = wd.worship(S, Ground(), camp)
        self.assertEqual(n, dict(church=1, musalla=1, shrine=2, varda=1))
        by = {(r['kind'], r['template']): r for r in S.rows}
        ch = by[('hermitage', 'parish_church')]
        self.assertEqual(ch['owner'], 'village_S1')                              # S2's is within CHURCH_APART: one parish
        self.assertAlmostEqual(ch['x'], 2000.0 - wd.CHURCH_OUT, places=6)        # on the way to its town
        mu = by[('hermitage', 'musalla')]
        self.assertAlmostEqual(math.hypot(mu['x'] - 20000.0, mu['y']), wd.MUSALLA_OUT + 100.0, places=6)
        self.assertEqual(mu['radius'], wd.MUSALLA_R)
        self.assertIn(('shrine', 'shrine'), by)                                  # the Aserai saint's qubba
        self.assertIn(('hermitage', 'spirit_shrine'), by)
        self.assertEqual(by[('beacon', 'vardha')]['x'], 60000.0 + wd.VARDA_NEAR)

    def test_turns_aside_when_the_way_is_blocked(self):
        places = dict(town_V=place('town', 0.0, 0.0), village_V=place('village', 1000.0, 0.0))
        camp = dict(town_V=dict(culture='vlandia'), village_V=dict(culture='vlandia', bound='town_V'))
        S = FakeS(places, camp, bad=[(1000.0 - wd.CHURCH_OUT, 0.0)])
        wd.worship(S, Ground(), camp)
        r = S.rows[0]
        self.assertAlmostEqual(math.hypot(r['x'] - 1000.0, r['y']), wd.CHURCH_OUT, places=6)
        self.assertGreater(abs(r['y']), 100.0)

    def test_templates_have_rows(self):
        with open(os.path.join(HERE, '..', '..', 'assets', 'models', 'placement.tsv'), encoding='utf-8') as fh:
            rows = [l.split('\t') for l in fh.read().splitlines()[1:]]
        have = {(r[0], r[1], r[2]): r[4] for r in rows if len(r) > 4}
        for c in wd.CHURCH_CULTURES:
            self.assertEqual(have[('hermitage', c, 'parish_church')], f'cwe_church_{c}')
        self.assertTrue({'cwe_mosque_aserai', 'cwe_minaret_aserai'} <= {r[4] for r in rows if r[:3] == ['hermitage', 'aserai', 'musalla']})
        self.assertEqual(have[('shrine', 'aserai', '*')], 'cwe_qubba_aserai')
        self.assertEqual(have[('hermitage', 'khuzait', 'spirit_shrine')], 'cwe_shrine_khuzait')
        self.assertEqual(have[('beacon', 'nord', 'vardha')], 'cwe_beacon_varda')


if __name__ == '__main__':
    unittest.main()
