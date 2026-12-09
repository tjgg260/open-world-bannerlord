"""Offline tests for graph_roads (--graph-roads). python -I graph_roads_test.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import graph_roads as gr  # noqa: E402
import way_bush as wb  # noqa: E402

FAILS = []


def check(name, cond, detail=''):
    print(('PASS ' if cond else 'FAIL ') + name + (f': {detail}' if detail and not cond else ''))
    if not cond:
        FAILS.append(name)


T = chr(9)
NL = chr(10)


def row(i, tier, surface, flags, pts, rank=None):
    return T.join([str(i), f'T{tier}', 'vlandia', surface, flags, '0', '1', ' '.join(f'{x},{y}' for x, y in pts)] + ([rank] if rank else [])) + NL


with tempfile.TemporaryDirectory() as d:
    p = os.path.join(d, 'native_road_graph_w.tsv')
    # 0: a routed road, painted; 1: a lane as a straight chord 20 m off the curved lane laid; 2: a busy chord nowhere painted;
    # 3: a little-used edge (rank track); 4: an edge 2.5 m off a painted road's centre (same way); 5: no rank, T3
    open(p, 'w').write(row(0, 2, 'road', '', [(0, 0), (500, 0)], 'road') + row(1, 3, 'road', 'land_growth', [(0, 100), (300, 100)], 'lane')
                       + row(2, 3, 'road', 'land_growth', [(0, 400), (200, 400)], 'road') + row(3, 3, 'road', 'land_growth', [(0, 600), (100, 600)], 'track')
                       + row(4, 3, 'road', 'land_growth', [(0, 2.5), (500, 2.5)], 'lane') + row(5, 3, 'road', '', [(0, 800), (100, 800)]))
    g = gr.read_graph(p)
    check('read_graph: six edges, rank and tier read', len(g) == 6 and g[1]['rank'] == 'lane' and g[5]['rank'] is None and g[5]['tier'] == 3)
    painted = [dict(pts=np.array([(0.0, 0.0), (500.0, 0.0)]), tier=2, kind='road'),
               dict(pts=np.array([(x, 100.0 + 20.0 * np.sin(x / 300 * np.pi)) for x in range(0, 301, 10)]), tier=3, kind='track')]
    add, census, merged = gr.missing(g, painted)
    ids = {a['graph_id']: a for a in add}
    check('the painted road and an edge within its carriageway + 3 m are not painted again', '0' not in ids and '4' not in ids)
    check('D067: a chord off the curved lane laid (4-20 m beside it) is that lane: merged, not a second road beside it',
          '1' not in ids and merged[0] >= 1 and merged[1] > 0.1, f'{sorted(ids)} {merged}')
    check('a busy chord nowhere painted is painted along its own line, whole', '2' in ids and np.allclose(ids['2']['pts'][[0, -1]], g[2]['pts']))
    check('graded by traffic: rank road a road, track a footpath; no rank by tier (T3 a track)',
          ids['2']['kind'] == 'road' and ids['3']['kind'] == 'footpath' and ids['5']['kind'] == 'track')
    check('a footpath carries the footpath flag (the painter\'s trodden line) and every added stretch the graph flag',
          'footpath' in ids['3']['flags'] and all('graph' in a['flags'] for a in add))
    check('the band: R4\'s carriageway of the graph\'s surface (road 2.5)', all(a['band'] == 2.5 for a in add))
    check('the census by kind', census['road'][0] == 1 and census['track'][0] == 1 and census['footpath'][0] == 1 and abs(census['road'][1] - 0.2) < 1e-3,
          str(census))
    check('D067: nothing missing() paints lies beside a painted way', gr.doubled(add, painted) == [])
    # the 11-29 rule painted the whole chord: doubled() finds it
    whole = [dict(pts=g[1]['pts'].copy(), graph_id='1')]
    dd = gr.doubled(whole, painted)
    check('D067: doubled() finds the chord painted whole beside the curved lane (the vc13 defect)', len(dd) == 1 and dd[0][0] == '1' and dd[0][1] >= 0.5, str(dd))
    # a gap in the middle of a painted way's line: only the gap, OVERLAP onto the way each side; a gap under MIN_RUN not at all
    open(p, 'w').write(row(0, 3, 'road', 'land_growth', [(0, 1000), (1000, 1000)], 'road') + row(1, 3, 'road', 'land_growth', [(0, 1200), (1000, 1200)], 'road'))
    g2 = gr.read_graph(p)
    painted2 = [dict(pts=np.array([(0.0, 1000.0), (400.0, 1000.0)]), kind='road'), dict(pts=np.array([(460.0, 1000.0), (1000.0, 1000.0)]), kind='road'),
                dict(pts=np.array([(0.0, 1200.0), (500.0, 1200.0)]), kind='road'), dict(pts=np.array([(504.0, 1200.0), (1000.0, 1200.0)]), kind='road')]
    add2, _, _ = gr.missing(g2, painted2)
    # (covered to 400 + 2.25 + 3 and from 460 - 5.25: the stretch starts and ends on those bands, OVERLAP past the first and last gap sample)
    check('a gap between two painted stretches: only the gap is painted, reaching OVERLAP onto each', len(add2) == 1 and add2[0]['graph_id'] == '0'
          and 406 - gr.OVERLAP - 0.01 <= add2[0]['pts'][0][0] <= 405.25 and 454.75 <= add2[0]['pts'][-1][0] <= 454 + gr.OVERLAP + 0.01,
          str([a['pts'][[0, -1]].tolist() for a in add2]))
    check('a gap under MIN_RUN (the laid line cutting a corner) is not painted', all(a['graph_id'] != '1' for a in add2))
    check('way_bush.band_half takes the road\'s own band over its kind\'s', wb.band_half('footpath', 2.5) == 2.5 + wb.MARGIN
          and wb.band_half('footpath') == wb.HALF['footpath'] + wb.MARGIN)
    check('no graph file: nothing', gr.read_graph(os.path.join(d, 'none.tsv')) == [])
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
