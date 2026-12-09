"""Where each sea port moors its ships, on water that reaches the open sea (D102, naval lane 12-01).

The game moors a port's ships (and a ship the player just bought there) at PortQuays.Berth: NavalSpikeTest.FindSea's first spot
on rings out from the quay with 6 m of water all round. It cannot see whether that water reaches the sea: on cwe_naval_rm89vc13
Lageta's (town_EW1) ships sit in a lake 600 m from its quay, shut in by 11.6 m of land (oddity_gate B9b). This writes, per sea
port, the same ring walk's first spot whose water also joins the open sea at a ship's depth (B9's rule), and the heading with the
most water 400 m out (FindSea's). The game reads it first with naval_berth_table=1.

python -I port_berths.py <module dir> <scene> [--out DIR] -> port_berths_<scene>.tsv: id, x, y, heading x, y, depth (m).
Ports with no such spot within 1.5 km are left out (the game keeps its own search) and named on stdout."""
import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import oddity_gate as og  # noqa: E402

DEEP = (og.BERTH_DEEP, 4.0, og.B9_SHIP_DEPTH + 1.0)    # FindSea's 6 m first, then 4 m; a harbour no deeper than 3 m still moors its ships


def joined_test(H, hs, sea, depth=None, open_km2=25.0):
    """f(x, y): whether the water at (x, y) joins the open sea at a ship's depth (B9's labelling: a component of ground under
    sea - depth over open_km2 or touching the grid's edge)."""
    import numpy as np
    depth = og.B9_SHIP_DEPTH if depth is None else depth
    comp, rows, size, border = og.label_runs(H < sea - depth)
    good = {c for c, n in size.items() if n > open_km2 * 1e6 / (hs * hs)} | set(border)

    def joined(x, y):
        i, j = int(round(y / hs)), int(round(x / hs))
        if not (0 <= i < len(rows)):
            return False
        st, en, ids = rows[i]
        k = np.searchsorted(st, j, side='right') - 1
        return bool(k >= 0 and j < en[k] and int(comp[ids[k]]) in good)
    return joined


def find_joined_berth(H, hs, x, y, sea, joined, deep, reach):
    """FindSea's ring walk from the quay (x, y), keeping only spots whose water and the 8 points 40 m round them are over `deep` m
    under the sea AND join the open sea; (x, y) or None."""
    def ok(px, py):
        return sea - og.height_at(H, hs, px, py) > deep and joined(px, py)
    r = 60.0
    while r < reach:
        n = max(8, int(2.0 * math.pi * r / 30.0))
        for i in range(n):
            a = 2.0 * math.pi * i / n
            px, py = x + math.cos(a) * r, y + math.sin(a) * r
            if ok(px, py) and all(ok(px + math.cos(2.0 * math.pi * k / 8) * 40.0, py + math.sin(2.0 * math.pi * k / 8) * 40.0)
                                  for k in range(8)):
                return px, py
        r += 30.0
    return None


def heading(H, hs, x, y, sea):
    """FindSea's heading: of 16 directions, the one with the most water (at most 30 m a sample) 100..400 m out."""
    best, hd = -math.inf, (1.0, 0.0)
    for k in range(16):
        b = 2.0 * math.pi * k / 16
        d = (math.cos(b), math.sin(b))
        depth = sum(min(30.0, sea - og.height_at(H, hs, x + d[0] * 100.0 * s, y + d[1] * 100.0 * s)) for s in range(1, 5))
        if depth > best:
            best, hd = depth, d
    return hd


def berths(H, hs, quays, sea):
    """{port id: (x, y, heading x, heading y, depth) or None} for quays [(id, x, y)]: 6 m water first, then 4 m, then 3 m; 600 m, then 1.5 km."""
    joined = joined_test(H, hs, sea)
    out = {}
    for pid, x, y in quays:
        out[pid] = None
        for deep in DEEP:
            for reach in og.BERTH_REACH:
                b = find_joined_berth(H, hs, x, y, sea, joined, deep, reach)
                if b:
                    out[pid] = (b[0], b[1]) + heading(H, hs, b[0], b[1], sea) + (deep,)
                    break
            if out[pid]:
                break
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument('module_dir')
    ap.add_argument('scene')
    ap.add_argument('--out', default='', help='where to write the table (default: the module dir)')
    ap.add_argument('--sea', type=float, default=og.SEA_DEFAULT)
    ap.add_argument('--cache', default=os.path.join(HERE, '.cache'))
    ap.add_argument('--logs', default=os.path.join(HERE, '..', 'handoff'), help="the build log's folder: its river ports are skipped")
    a = ap.parse_args()
    import ship_lanes
    H, hs = ship_lanes.heights(a.module_dir, a.scene, a.cache, target=ship_lanes.PLAN_STEP)
    build = og.read(os.path.join(a.logs, f'build_{a.scene}.log')) or ''
    river = og.river_ports(build, og.window_origin(a.module_dir, a.scene))
    quays = []
    for line in open(os.path.join(a.module_dir, f'native_settlements_{a.scene}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) > 6 and f[1] == 'port' and f[0] not in river:
            quays.append((f[0], float(f[2]), float(f[3])))
    found = berths(H, hs, quays, a.sea)
    path = os.path.join(a.out or a.module_dir, f'port_berths_{a.scene}.tsv')
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# port_berths.py (D102): sea ports\' berths on water joined to the open sea at a ship\'s depth\n')
        for pid, b in sorted(found.items()):
            if b:
                fh.write(f'{pid}\t{b[0]:.1f}\t{b[1]:.1f}\t{b[2]:.4f}\t{b[3]:.4f}\t{b[4]:g}\n')
    for pid, b in sorted(found.items()):
        print(f'{pid}: ' + (f'berth ({b[0]:.0f},{b[1]:.0f}), {b[4]:g} m water, heading ({b[2]:.2f},{b[3]:.2f})' if b else
                            'no water joined to the open sea within 1.5 km: left to the game\'s own search'))
    print(f'wrote {path}: {sum(1 for b in found.values() if b)} of {len(found)} sea ports ({len(river)} river ports skipped)')


if __name__ == '__main__':
    main()
