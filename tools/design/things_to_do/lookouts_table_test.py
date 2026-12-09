"""Offline checks of lookouts_table.py (run: python -I lookouts_table_test.py). Synthetic hills, no game, no world."""
import importlib.util
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location('lookouts_table', os.path.join(HERE, 'lookouts_table.py'))
lt = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(lt)

SP = 12.5
N = 480          # 6 km


def land(hills=(), base=20.0):
    """A plain `base` m high with round hills (cx, cy, height m, radius m), scene metres."""
    ys, xs = np.mgrid[0:N, 0:N]
    X, Y = xs * SP, ys * SP
    H = np.full((N, N), base, dtype=np.float64)
    for cx, cy, h, r in hills:
        H += h * np.exp(-((X - cx) ** 2 + (Y - cy) ** 2) / (2 * (r / 2.0) ** 2))
    return H


def road_past(x, y, off):
    """A straight road along y at x + off, the whole window."""
    return np.array([(x + off, t) for t in np.arange(0, N * SP, 25.0)], dtype=np.float64)


def check(ok, what):
    print(('ok   ' if ok else 'FAIL ') + what)
    return ok


def main():
    good = True
    H = land([(3000, 3000, 60, 400)])
    # 1. a hill the road passes is a lookout, with a long sight
    got = lt.pick(H, SP, road_past(3000, 3000, 90.0))
    good &= check(len(got) == 1, f'one hill, a road 90 m off: one lookout ({len(got)})')
    if got:
        x, y, z, mean, short, road, rise, tx, ty, tm, px, py = got[0]
        good &= check(abs(x - 3000) < 40 and abs(y - 3000) < 40, f'it is on the top ({x:.0f},{y:.0f})')
        good &= check(60 < road < 120 and rise >= lt.RISE, f'road {road:.0f} m, rise {rise:.0f} m')
        good &= check(mean >= lt.SIGHT_MEAN, f'it sees far ({mean:.0f} m mean, {short:.0f} m least)')
        good &= check(abs(tx - 3090) < 1e-6 and lt.TOLD_NEAR <= tm <= lt.TOLD_REACH and tm > 150, f'told on the road, {tm:.0f} m out ({tx:.0f},{ty:.0f})')
        good &= check(abs(px - 3090) < 1e-6 and abs(py - y) <= 13, f'the road passes nearest at ({px:.0f},{py:.0f})')
    # 1b. a dome with a broad top and steep sides, the road at its foot 150 m out: its top is hidden by its own brow (vc9 lk_1): none.
    #     The same dome with the road 60 m out, up on its shoulder: seen, one.
    ys, xs = np.mgrid[0:N, 0:N]
    r = np.hypot(xs * SP - 3000, ys * SP - 3000)
    dome = 20.0 + np.where(r < 200, 60.0 * (1.0 - (r / 200.0) ** 4), 0.0)
    good &= check(len(lt.pick(dome, SP, road_past(3000, 3000, 150.0))) == 0, 'a steep dome, the road at its foot: none (the top is out of sight from the road)')
    seen, told, near = lt.told_from_road(dome, SP, 3000.0, 3000.0, float(dome[240, 240]), road_past(3000, 3000, 150.0))
    good &= check(seen == 0 and told is None, f'  (told_from_road: {seen} samples see it)')
    good &= check(len(lt.pick(dome, SP, road_past(3000, 3000, 60.0))) == 1, 'the same dome, the road on its shoulder 60 m out: one')
    # 1c. the road that passes nearest counts, not another: the hill's own road is a different edge from the one that sees it
    two_roads = np.vstack([road_past(3000, 3000, 150.0), road_past(3000, 3000, 60.0)])
    edges = np.array([0] * len(road_past(3000, 3000, 150.0)) + [1] * len(road_past(3000, 3000, 60.0)))
    good &= check(len(lt.pick(dome, SP, two_roads, edges=edges)) == 1, 'two roads past the dome: the nearer (60 m, on edge 1) sees it: one')
    near_hidden = np.vstack([road_past(3000, 3000, 150.0), road_past(3000, 3000, 1500.0)])
    good &= check(len(lt.pick(dome, SP, near_hidden, edges=np.array([0] * (len(near_hidden) // 2) + [1] * (len(near_hidden) // 2)))) == 0,
                  'the nearest road (150 m) does not see it, a far one cannot tell it: none')
    # 2. no road near: nothing (a rider could not be told of it)
    good &= check(len(lt.pick(H, SP, road_past(3000, 3000, 400.0))) == 0, 'a road 400 m off: none')
    # 3. a road over the top: not under it
    good &= check(len(lt.pick(H, SP, road_past(3000, 3000, 0.0))) == 0, 'the road over the very top: none (a cairn does not stand in the road)')
    # 4. a low rise is not a summit
    good &= check(len(lt.pick(land([(3000, 3000, 18, 400)]), SP, road_past(3000, 3000, 90.0))) == 0, 'a rise of 18 m: none')
    # 5. a hill in a ring of higher ground sees nothing: not a lookout
    ring = land([(3000, 3000, 45, 160)] + [(3000 + 700 * np.cos(a), 3000 + 700 * np.sin(a), 140, 300) for a in np.linspace(0, 2 * np.pi, 9)[:-1]])
    got = lt.pick(ring, SP, road_past(3000, 3000, 90.0))
    good &= check(all(abs(g[0] - 3000) > 100 or abs(g[1] - 3000) > 100 for g in got), 'a knoll walled in by hills is not chosen')
    # 6. two tops 800 m apart: the one with the longer sight, one only
    two = land([(2600, 3000, 60, 400), (3400, 3000, 62, 400)])
    got = lt.pick(two, SP, np.vstack([road_past(2600, 3000, 90.0), road_past(3400, 3000, 90.0)]))
    good &= check(len(got) == 1, f'two tops 800 m apart: one ({len(got)})')
    # 7. two tops 1.6 km apart: both
    two = land([(2000, 3000, 60, 400), (3600, 3000, 62, 400)])
    got = lt.pick(two, SP, np.vstack([road_past(2000, 3000, 90.0), road_past(3600, 3000, 90.0)]))
    good &= check(len(got) == 2, f'two tops 1.6 km apart: both ({len(got)})')
    # 8. something built on the top leaves it alone
    built = np.array([[3010.0, 3010.0]])
    good &= check(len(lt.pick(H, SP, road_past(3000, 3000, 90.0), built)) == 0, 'a building on the top: none')
    # 8b. a settlement near the top (250 m): none; one 400 m off: still one
    good &= check(len(lt.pick(H, SP, road_past(3000, 3000, 90.0), None, lt.MAX, np.array([[3150.0, 3100.0]]))) == 0, 'a settlement 180 m from the top: none')
    good &= check(len(lt.pick(H, SP, road_past(3000, 3000, 90.0), None, lt.MAX, np.array([[3400.0, 3100.0]]))) == 1, 'a settlement 410 m from the top: one')
    # 9. the window's rim
    edge = land([(100, 3000, 60, 300)])
    good &= check(len(lt.pick(edge, SP, road_past(100, 3000, 90.0))) == 0, 'a hill on the window\'s rim: none')
    # 10. the file: header, ids, the numbers in scene metres, read back
    rows = lt.pick(H, SP, road_past(3000, 3000, 90.0))
    with tempfile.TemporaryDirectory() as d:
        path = os.path.join(d, 'land_lookouts_x.tsv')
        lt.write(path, rows, 11396.0, 16280.0, SP, 'test')
        text = open(path, encoding='utf-8').read()
        good &= check('\r' not in text and text.startswith('# land_lookouts v2 frame scene 11396.000 16280.000'), 'the file is LF with its frame line')
        data = [ln.split('\t') for ln in text.splitlines() if ln and not ln.startswith('#')]
        good &= check(len(data) == len(rows) and data[0][0] == 'lk_0' and len(data[0]) == 14, f'{len(data)} rows of 14 columns, ids lk_N')
    # 11. a road file read: only the window's samples, in scene metres
    with tempfile.TemporaryDirectory() as d:
        path = os.path.join(d, 'g.tsv')
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            f.write('0\tT1\tempire\troad_paved\t\t0\t1\t11396.0,16380.0 11396.0,16480.0 11396.0,22000.0\n')
            f.write('1\tC9\tx\tx\t\t0\t1\t0,0 1,1\n')   # not a road tier
        r = lt.read_roads(path, 11396.0, 16280.0, 6000.0)
        good &= check(len(r) > 0 and abs(r[:, 0]).max() < 1e-6 and r[:, 1].min() >= 99.9 and r[:, 1].max() <= 6000.0, f'road samples in the window only ({len(r)}), x 0 y {r[:, 1].min():.0f}-{r[:, 1].max():.0f}')
        r2, e2 = lt.read_road_edges(path, 11396.0, 16280.0, 6000.0)
        good &= check(len(e2) == len(r2) == len(r) and set(e2.tolist()) == {0}, f'each sample names its edge (the file\'s line): {sorted(set(e2.tolist()))}')
    print('ALL OK' if good else 'SOME FAILED')
    return 0 if good else 1


if __name__ == '__main__':
    sys.exit(main())
