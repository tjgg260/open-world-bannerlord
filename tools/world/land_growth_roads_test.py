"""Offline tests for land_growth_roads.py: the game's rule for taking a road, and the run's lanes as edges that meet something at both ends.
    python -I tools/world/land_growth_roads_test.py"""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_roads as lr  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def line(*pts):
    return np.array(pts, np.float64)


def graph():
    # a road from A (0,0) east to B (6000,0); a castle C off to the north with no road
    e = dict(culture='', surface='road', flags='', more=[])
    return lr.Graph({0: dict(e, tier=2, a=0, b=1, pts=line((0, 0), (3000, 0), (6000, 0)))},
                    {0: ('gate:A', 0.0, 0.0), 1: ('gate:B', 6000.0, 0.0), 2: ('gate:C', 3000.0, 2500.0)})


r = lr.Router(graph())
ids, pts, t, off, why = r.route((10, 50), (5990, 60), 'villagers', 6000.0)
check('a trip along the road takes it', ids == [0] and why == '', why)
check('the road time is the walk to the road, the stretch along it over 1.12, the walk from it', abs(t - (50 + 5980 / 1.12 + 60)) < 1e-6, f'{t:.1f}')
check('the polyline runs from end to end', np.allclose(pts[0], (10, 50)) and np.allclose(pts[-1], (5990, 60)) and np.allclose(pts[1], (10, 0)))
check('under 200 m never takes a road', r.route((0, 5), (190, 5), 'villagers', 190.0)[4] == 'short')
check('a trip of 600 m beside the road takes it (no floor of 1500 m any more)', r.route((1000, 30), (1600, 30), 'villagers', 600.0)[4] == '')
check('but joins within a third of the trip only', r.route((1000, 250), (1600, 30), 'villagers', 640.0)[4] == 'no road near')
check('a long trip joins within 1500 m', r.route((1000, 1400), (5000, 30), 'villagers', 4300.0)[4] == '')
check('past 1500 m it takes none', r.route((1000, 1600), (5000, 30), 'villagers', 4300.0)[4] == 'no road near')
check('too far round at 1.5 for villagers', r.route((10, 50), (5990, 60), 'villagers', 2000.0)[4] == 'too far round')
check('and at 2.0 a caravan takes what villagers do not', r.route((10, 50), (5990, 60), 'villagers', 2300.0)[4] == 'too far round' and r.route((10, 50), (5990, 60), 'caravan', 2300.0)[4] == '')

g = graph()
lanes = [dict(rank=3, pts=[(3010, 20), (3000, 1200), (3000, 2300)]),            # from the middle of the road to C's gate (200 m short of it)
         dict(rank=3, pts=[(1000, 10), (1000, 900)])]                              # out into a field
added, left = lr.add_lanes(g, lanes, log=lambda *_: None)
check('the lane to C is an edge, the one into a field is not', len(added) == 1 and len(left) == 1, f'{added} {left}')
check('the road was cut where the lane meets it', len(g.edges) == 3 and sum(n[0] == 'junction' for n in g.nodes.values()) == 1, f'{len(g.edges)} edges {len(g.nodes)} nodes')
e = g.edges[0]
check('the first half keeps its number and runs from A to the junction', e['a'] == 0 and abs(e['pts'][-1][0] - 3010) < 1 and abs(e['pts'][-1][1]) < 1e-6)
L = sum(float(np.hypot(*np.diff(x['pts'], axis=0).T).sum()) for i, x in g.edges.items() if i not in added)
n_ = g.nodes[e['b']]
check('the junction lies on both halves', any(np.allclose(x['pts'][0], n_[1:]) for i, x in g.edges.items() if i not in added and i != 0) and np.allclose(e['pts'][-1], n_[1:]))
check('ids run from 0 with none skipped', sorted(g.edges) == list(range(len(g.edges))) and sorted(g.nodes) == list(range(len(g.nodes))) and all(v < len(g.nodes) for x in g.edges.values() for v in (x['a'], x['b'])))
check('cutting loses no length', abs(L - 6000) < 1e-6, f'{L:.3f}')
r2 = lr.Router(g)
v = r2.route((0, 0), (3000, 2500), 'villagers', 4000.0)
check('C is joined now, over the first half and the lane', v[4] == '' and len(v[0]) == 2 and v[0][0] == 0, str(v[0]))
deg = {}
for x in g.edges.values():
    for v in (x['a'], x['b']):
        deg[v] = deg.get(v, 0) + 1
check('no road ends in a field', all(deg[n] > 1 or g.nodes[n][0].startswith('gate:') for n in deg))
with tempfile.TemporaryDirectory() as td:
    a, b = os.path.join(td, 'g.tsv'), os.path.join(td, 'n.tsv')
    g.write(a, b, 11396.0, 16280.0)
    h = lr.Graph.read(a, b, 11396.0, 16280.0)
    check('written and read back the same', set(h.edges) == set(g.edges) and all(np.abs(h.edges[i]['pts'] - g.edges[i]['pts']).max() < 0.06 for i in g.edges) and set(h.nodes) == set(g.nodes))
# a second lane that meets the first in the middle
g = graph()
added, left = lr.add_lanes(g, [dict(rank=3, pts=[(3000, 5), (3000, 2400)]), dict(rank=3, pts=[(3005, 1500), (4500, 1500), (4500, 5)])], log=lambda *_: None)
check('a lane may end on another lane', len(added) == 2 and not left, f'{added} {left}')
# the rim and the tier raster
g = graph()
g.edges[1] = dict(g.edges[0], a=1, b=3, pts=line((6000, 0), (9700, 40)))
g.nodes[3] = ('junction', 9700.0, 40.0)
check('a road that leaves the window ends in an "end" node, a gate never', g.rim(9768.0) == [3] and g.nodes[3][0] == 'end' and g.nodes[0][0] == 'gate:A')
with tempfile.TemporaryDirectory() as td:
    from PIL import Image
    p = os.path.join(td, 't.png')
    im = Image.new('L', (900, 900), 0)
    im.putpixel((456 + 20, 651), 2)
    im.save(p)
    g = graph()
    added, _ = lr.add_lanes(g, [dict(rank=3, pts=[(3010, 20), (3000, 1200), (3000, 2300)])], log=lambda *_: None)
    n = lr.stamp_tier(p, g, added, 11396.0, 16280.0)
    a = np.array(Image.open(p))
    check('the lane is on the raster in map metres', n > 80 and a[int((16280 + 1200) / 25), int((11396 + 3000) / 25)] == 3 and a[651, 476] == 2, str(n))


# D067 near joins (with --graph-roads): joins from the lane's nearest point, folds left out, gate joins on the gate's own road
def plen(q):
    return float(np.hypot(*np.diff(q, axis=0).T).sum())


def ring():
    # road y=0 A-B; a second road D-J-E along y=500 with a junction J at (3000, 500)
    e = dict(culture='', surface='road', flags='', more=[], tier=2)
    return lr.Graph({0: dict(e, a=0, b=1, pts=line((0, 0), (6000, 0))), 1: dict(e, a=2, b=4, pts=line((0, 500), (3000, 500))),
                     2: dict(e, a=4, b=3, pts=line((3000, 500), (6000, 500)))},
                    {0: ('gate:A', 0.0, 0.0), 1: ('gate:B', 6000.0, 0.0), 2: ('gate:D', 0.0, 500.0), 3: ('gate:E', 6000.0, 500.0),
                     4: ('junction', 3000.0, 500.0)})


past = [dict(rank=3, pts=[(3000, 10), (3000, 500), (3025.5, 525.5)])]      # the lane runs on 36 m past the junction it meets
g = ring()
added, _ = lr.add_lanes(g, past, log=lambda *_: None)
q = g.edges[added[0]]['pts']
check('near joins off: the edge runs 36 m past J and back (the vc13 zigzag, kept bit for bit)', abs(plen(q) - (10 + 490 + 36 + 36)) < 1, f'{plen(q):.1f}')
g = ring()
msgs = []
added, _ = lr.add_lanes(g, past, log=msgs.append, near_joins=True)
q = g.edges[added[0]]['pts']
check('near joins: the join leaves the lane at its point nearest J, nothing past it', abs(plen(q) - 500) < 1 and np.allclose(q[-1], (3000, 500))
      and q[:, 1].max() <= 500 + 1e-6, f'{plen(q):.1f} {q.tolist()}')
check('near joins: the log says so', 'near joins (D067)' in msgs[-1], msgs[-1])


def fold_graph():
    # an edge P (0,-500) -> (0,0) -> (500,0) with a vertex at the lane's start, and a node N1 36 m from it
    e = dict(culture='', surface='road', flags='', more=[], tier=3)
    return lr.Graph({0: dict(e, a=0, b=1, pts=line((0, -500), (0, 0), (500, 0))), 1: dict(e, a=2, b=3, pts=line((25.4, 25.4), (25.4, 900)))},
                    {0: ('gate:P', 0.0, -500.0), 1: ('gate:Q', 500.0, 0.0), 2: ('junction', 25.4, 25.4), 3: ('gate:R', 25.4, 900.0)})


zig = [dict(rank=4, pts=[(0, 0), (-25.5, 25.4)])]   # start meets N1 (36 m), end meets the edge at the lane's own start
g = fold_graph()
added, left = lr.add_lanes(g, zig, log=lambda *_: None)
q = g.edges[added[0]]['pts'] if added else line((0, 0), (0, 0))
check('near joins off: the lane is an edge from N1 out and back to its own start', len(added) == 1 and plen(q) > 100, f'{plen(q):.1f}')
g = fold_graph()
added, left = lr.add_lanes(g, zig, log=lambda *_: None, near_joins=True)
check('near joins: a lane whose joins leave it at one point folds: no edge, reported', not added and [w for _, _, w in left] == ['folds onto its joins'],
      f'{added} {left}')


def gate_graph():
    # gate G with its road east to gate B; gate C to the north with no road
    e = dict(culture='', surface='road', flags='', more=[], tier=2)
    return lr.Graph({0: dict(e, a=0, b=1, pts=line((0, 0), (3000, 0)))},
                    {0: ('gate:G', 0.0, 0.0), 1: ('gate:B', 3000.0, 0.0), 2: ('gate:C', 150.0, 700.0)})


toG = [dict(rank=3, pts=[(150, 400), (150, 60)])]     # its south end 60 m from G's road, 162 m from G
g = gate_graph()
added, _ = lr.add_lanes(g, toG, log=lambda *_: None)
check('near joins off: the end goes on to the gate, a 162 m chord beside its road', len(added) == 1 and g.nodes[g.edges[added[0]]['b']][0] == 'gate:G')
g = gate_graph()
msgs = []
added, _ = lr.add_lanes(g, toG, log=msgs.append, near_joins=True)
e = g.edges[added[0]]
check('near joins: the end joins the gate\'s own road square to it (cut there), the parties follow the road to the gate',
      g.nodes[e['b']][0] == 'junction' and np.allclose(e['pts'][-1], (150, 0)) and abs(plen(e['pts']) - 340 - 60 - 300) < 1
      and len(g.edges) == 3 and '1 gate joins' in msgs[-1], f'{e["pts"].tolist()} {msgs[-1]}')
g = gate_graph()
added, _ = lr.add_lanes(g, [dict(rank=3, pts=[(150, 400), (20, 100)])], log=lambda *_: None, near_joins=True)   # road 100 m, gate 102 m
check('near joins: a road not MERGE_GAIN nearer than the gate leaves the join to the gate', g.nodes[g.edges[added[0]]['b']][0] == 'gate:G'
      and len(g.edges) == 2)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
