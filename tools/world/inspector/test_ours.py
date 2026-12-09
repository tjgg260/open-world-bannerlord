"""Unit tests for O1, our buildings in the countryside (ours.py), and the plan's coarse heights in own.engine_ground.
python -I test_ours.py -> ALL PASS / exit 1."""
import json
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
import own  # noqa: E402
import ours  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def frame(x, y, z):
    Mk = np.zeros((3, 4))
    Mk[:3, :3] = np.eye(3)
    Mk[:, 3] = (x, y, z)
    return Mk


class FakeW:
    def __init__(self, base, trees=()):
        # rows: [index, src, key, owner, kind, name]
        self.rows = [[str(i), 'custom_assets', f'custom_assets/{i}', '', 'ours_asset', n] for i, (n, _x, _y, _z) in enumerate(base)]
        self.M = [frame(x, y, z) for _n, x, y, z in base]
        self.n_base = len(self.rows)
        for j, (x, y, z) in enumerate(trees):
            self.rows.append([str(self.n_base + j), 'flora:r_0_0', f'flora/{j}', '', 'flora_tree', 'tree_oak_a'])
            self.M.append(frame(x, y, z))


class Ground:
    """A slope rising 0.2 m a metre east."""

    def at(self, x, y):
        return 10.0 + 0.2 * (np.asarray(x, np.float64) - 100.0)


with tempfile.TemporaryDirectory() as M:
    os.makedirs(os.path.join(M, 'RuntimeAssets'))
    for n, a, b in (('cwe_inn_vlandia', 8.0, 4.7), ('cwe_chapel_vlandia', 2.5, 3.5), ('cwe_motte', 5.0, 5.0), ('cwe_timber_keep', 4.3, 4.3),
                    ('cwe_fence_rail', 2.0, 0.2)):
        json.dump(dict(name=n, height=8.0, footprint=[[-a, -b], [a, -b], [a, b], [-a, b]]), open(os.path.join(M, 'RuntimeAssets', n + '.json'), 'w'))
    G = Ground()
    # the inn on the slope, its base at its lowest corner (CustomAssets' auto): its east wall 3.2 m in the ground
    inn = ('cwe_inn_vlandia', 100.0, 100.0, float(G.at(92.0, 0)))
    # a chapel 0.5 m from the inn's east wall; a motte and its keep stacked; a fence (not a building) through the inn
    chapel = ('cwe_chapel_vlandia', 100.0 + 8.0 + 0.5 + 2.5, 100.0, float(G.at(108.5, 0)) + 2.0)
    motte, keep = ('cwe_motte', 300.0, 300.0, float(G.at(300.0, 0)) + 5.0), ('cwe_timber_keep', 300.0, 300.0, float(G.at(300.0, 0)) + 10.0)
    fence = ('cwe_fence_rail', 100.0, 100.0, 0.0)
    W = FakeW([inn, chapel, motte, keep, fence], trees=[(150.0, 50.0, 0.0), (101.0, 101.0, 10.0)])
    r = ours.o1(M, 'w', W, lib=None, ground=G)
    ids = {f['id'].split(':')[1] for f in r.findings}
    yard = [f for f in r.findings if f['id'].startswith('O1:yard:custom_assets/0')]
    check('the sunk inn: a yard fail', len(yard) == 1 and yard[0]['sev'] == 'fail' and '3.2 m in the ground' in yard[0]['text'])
    check('the fence is not judged (not one of our buildings)', r.cov['eligible'] == 4)
    close = [f for f in r.findings if f['id'].startswith('O1:close:')]
    check('the chapel 0.5 m from the inn: too close', len(close) == 1 and 'cwe_chapel_vlandia' in close[0]['text'] + close[0]['obj'])
    check('the keep on its motte: a stack, exempt', r.exempt_by.get('ours_stack') == 1)
    tree = [f for f in r.findings if f['id'].startswith('O1:tree:')]
    check('the tree inside the inn found, the one in the field not', len(tree) == 1 and tree[0]['id'] == 'O1:tree:custom_assets/0')
    # the same inn on a levelled yard: no yard finding
    class Flat:
        def at(self, x, y):
            return np.full(np.shape(x), 12.0)
    r2 = ours.o1(M, 'w', FakeW([('cwe_inn_vlandia', 100.0, 100.0, 12.0)]), lib=None, ground=Flat())
    check('on a levelled yard: nothing', not r2.findings and r2.cov['judged'] == 1)
    # a watermill set into its bank: 2.1 m on the slope is a finding (allowed to 3 m), 4.2 m a fail
    json.dump(dict(name='cwe_watermill_vlandia', height=9.5, footprint=[[-3.5, -4.5], [3.5, -4.5], [3.5, 4.5], [-3.5, 4.5]]),
              open(os.path.join(M, 'RuntimeAssets', 'cwe_watermill_vlandia.json'), 'w'))
    for sl, sev in ((0.3, 'finding'), (0.6, 'fail')):
        class Bank:
            def at(self, x, y, sl=sl):
                return 10.0 + sl * (np.asarray(x, np.float64) - 100.0)
        r3 = ours.o1(M, 'w', FakeW([('cwe_watermill_vlandia', 100.0, 100.0, 10.0 - sl * 3.5)]), lib=None, ground=Bank())
        check(f'a watermill {sl * 7:.1f} m into its bank: a {sev}', len(r3.findings) == 1 and r3.findings[0]['sev'] == sev)
    check('separating axes: a 1 m gap', abs(ours.gap(np.array([[0, 0], [1, 0], [1, 1], [0, 1]], float),
                                               np.array([[2, 0], [3, 0], [3, 1], [2, 1]], float)) - 1.0) < 1e-9)
    # a plan's coarse heights: own.engine_ground reads them where the plan has no terrain.bin
    H = np.arange(12, dtype=np.float32).reshape(3, 4)
    np.save(os.path.join(M, 'terrain_coarse_plan_w.npy'), np.stack([H, np.full_like(H, 10.0)]))
    g = own.engine_ground(M, 'w', fallback=Flat())
    check("a plan's coarse heights, at their own step", isinstance(g, grounds.Grid) and abs(float(g.at(np.array([15.0]), np.array([10.0]))[0]) - 5.5) < 1e-5)

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED: {FAILS}')
sys.exit(1 if FAILS else 0)
