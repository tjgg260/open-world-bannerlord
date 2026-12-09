"""Offline tests for tools/world/river_lanes.py (R-133: ship lanes on the perched rivers). Run:
    python -I tools/world/tests/test_river_lanes.py
Synthetic ribbons, one section every 30 m: a gentle pool, a planned fall, rapids, a shallow riffle, a narrow throat and a
tributary. Lanes must stop at each, keep only runs long enough to turn a hull, join the tributary, find a mouth at the sea,
and write a file RiverLanes reads (ids, edges downstream -> upstream, the head flags)."""
import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
import river_lanes as rl  # noqa: E402

DX = 30.0


def reach(rid, x0, y0, levels, depths, widths=None, falls=(), dx=DX, dy=0.0):
    """Sections downstream along +x (or the given step), each W, depth and width; falls: indexes k whose next section is a
    fall's foot."""
    secs, flow = [], {}
    for k, (W, d) in enumerate(zip(levels, depths)):
        w = widths[k] if widths else 40.0
        x, y = x0 + k * dx, y0 + k * dy
        secs.append(dict(reach=rid, line=rid, k=k, x=x, y=y, W=W, lx=x, ly=y + w / 2, rx=x, ry=y - w / 2,
                         fall=1 if k in falls else 0, miss=0, speed=0.5, foam=0.0))
        flow[(rid, k)] = dict(colours=[0] * 5, speed=[0.5] * 5, foam=[0.0] * 5, depth=[d * 0.5, d * 0.8, d, d * 0.8, d * 0.5])
    return secs, flow


def gentle(n, W0, grade=0.0005):
    return [W0 - grade * DX * k for k in range(n)]


class RiverLanesTest(unittest.TestCase):
    def test_pool_is_one_lane_with_shallow_heads(self):
        s, f = reach(0, 0, 0, gentle(12, 50.0), [3.0] * 12)
        nodes, edges, rep = rl.lanes(s, f)
        self.assertEqual(len(edges), len(nodes) - 1)
        self.assertIn('head_shallow', nodes[0]['flags'])          # the reach's own head
        self.assertIn('head_shallow', nodes[-1]['flags'])         # its end, not the sea
        self.assertFalse(any('mouth' in n['flags'] for n in nodes))
        for d_, u_, L in edges:                                   # a is downstream of b: x grows downstream here
            self.assertGreater(nodes[d_]['x'], nodes[u_]['x'])
            self.assertGreater(L, 0)
        self.assertTrue(all(abs(n['flow'][0] - 1.0) < 1e-6 for n in nodes))

    def test_fall_and_rapids_break_the_lane(self):
        W = gentle(10, 60.0) + gentle(10, 55.0)                   # a 4.7 m fall after section 9
        s, f = reach(0, 0, 0, W, [3.0] * 20, falls=(9,))
        nodes, edges, _ = rl.lanes(s, f)
        self.assertEqual(len(edges), len(nodes) - 2)              # two runs, no edge over the fall
        self.assertEqual(sum('head_fall' in n['flags'] for n in nodes), 2)   # above and below it
        # rapids: a 2 % stretch with no planned fall
        W = gentle(8, 60.0) + [W_ - 0.02 * DX * k for k, W_ in enumerate([59.6] * 4)] + gentle(8, 57.0)
        s, f = reach(1, 0, 500, W, [3.0] * 20)
        nodes, edges, _ = rl.lanes(s, f)
        self.assertGreaterEqual(sum('head_fall' in n['flags'] for n in nodes), 2)
        self.assertLess(len(edges), len(nodes) - 1)

    def test_depth_width_and_short_runs(self):
        need = rl.DRAUGHT + rl.MARGIN
        d = [3.0] * 8 + [need - 0.1] + [3.0] * 8                  # one riffle too shallow
        s, f = reach(0, 0, 0, gentle(17, 50.0), d)
        nodes, edges, _ = rl.lanes(s, f)
        self.assertEqual(len(edges), len(nodes) - 2)
        w = [40.0] * 8 + [rl.MIN_WIDTH - 1] + [40.0] * 8          # a narrow throat
        s, f = reach(0, 0, 0, gentle(17, 50.0), [3.0] * 17, widths=w)
        nodes, edges, _ = rl.lanes(s, f)
        self.assertEqual(len(edges), len(nodes) - 2)
        s, f = reach(0, 0, 0, gentle(4, 50.0), [3.0] * 4)         # 90 m: no room to turn
        nodes, edges, rep = rl.lanes(s, f)
        self.assertEqual(nodes, [])
        self.assertIn('1 under', rep[-2])
        s, f = reach(0, 0, 0, gentle(12, 50.0), [2.0] * 12)       # deep enough to sail, under DEEP: shallow hulls only
        nodes, _, _ = rl.lanes(s, f)
        self.assertTrue(all('shallow' in n['flags'] for n in nodes))
        s, f = reach(0, 0, 0, gentle(12, 50.0), [2.0] * 12)       # a deeper hull's own draught closes it
        self.assertEqual(rl.lanes(s, f, draught=1.8)[0], [])

    def test_mouth_and_tributary_join(self):
        s0, f0 = reach(0, 0, 0, gentle(20, 27.3), [3.0] * 20)    # trunk, ends 0.1 m over a 26.9 m sea
        s1, f1 = reach(1, 300, 560, gentle(10, 27.3 + 0.0005 * DX * 11), [3.0] * 10, dx=0.0, dy=-DX * 2)   # ends 20 m off mid-trunk
        f0.update(f1)
        nodes, edges, rep = rl.lanes(s0 + s1, f0, sea=26.9)
        self.assertEqual(sum('mouth' in n['flags'] for n in nodes), 1)
        self.assertIn('joins 1', rep[-1])
        trib_end = max((i for i, n in enumerate(nodes) if n['reach'] == 1), key=lambda i: -nodes[i]['y'])
        self.assertTrue(any(u == trib_end and nodes[d]['reach'] == 0 for d, u, _ in edges))
        self.assertNotIn('head_shallow', nodes[trib_end]['flags'])

    def test_write_and_merge(self):
        s, f = reach(0, 0, 0, gentle(12, 50.0), [3.0] * 12)
        nodes, edges, _ = rl.lanes(s, f)
        with tempfile.TemporaryDirectory() as d:
            p = os.path.join(d, 'native_ship_lanes_x.tsv')
            with open(p, 'w', encoding='utf-8', newline='\n') as fh:   # an existing sea lane: two nodes, one edge
                fh.write('# old\nN\t0\t1.0\t2.0\t5.00\t80\t1.000\t0.000\tmouth\nN\t1\t30.0\t2.0\t5.00\t80\t1.000\t0.000\thead_shallow\n'
                         'E\t0\t1\t29.0\n')
            kn, ke = rl.read_lanes(p)
            rl.write(p, nodes, edges, kn, ke)
            N, E = rl.read_lanes(p)
            self.assertEqual(len(N), 2 + len(nodes))
            self.assertEqual(len(E), 1 + len(edges))
            self.assertEqual([int(r[1]) for r in N], list(range(len(N))))
            ids = {int(r[1]) for r in N}
            self.assertTrue(all(int(r[1]) in ids and int(r[2]) in ids for r in E))
            self.assertTrue(all(len(r) == 9 for r in N))
            self.assertIn('head_shallow', N[2][8])
            self.assertTrue(all('river' in r[8] for r in N[2:]))
            kn, ke, gone = rl.drop_river(N, E)                    # a second run (the bake after the build) replaces, not adds
            self.assertEqual((len(kn), len(ke), gone), (2, 1, len(nodes)))
            rl.write(p, nodes, edges, kn, ke)
            N2, E2 = rl.read_lanes(p)
            self.assertEqual((len(N2), len(E2)), (len(N), len(E)))

    def test_still_depth_from_the_bed(self):
        import numpy as np
        hs = 10.0
        H = np.full((40, 40), 49.0)                               # banks at 49 m
        H[:, 18:23] = 46.0                                         # a channel 3 m under a 50 m level, x 180-220
        s = [dict(reach=0, k=0, x=200.0, y=100.0, W=50.0, lx=160.0, ly=100.0, rx=240.0, ry=100.0)]
        d = rl.still_flow(s, H, hs)[(0, 0)]['depth']
        self.assertEqual(len(d), 5)
        self.assertAlmostEqual(d[2], 4.0, places=6)               # mid-channel: 50 - 46
        self.assertAlmostEqual(d[0], 1.0, places=6)               # bank: 50 - 49


if __name__ == '__main__':
    unittest.main()
