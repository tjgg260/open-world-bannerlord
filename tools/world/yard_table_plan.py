"""Plan the drinkers' table of a shut tavern's yard (alive_tavern_yard, yard_planned_table) from the navmesh faces that exist before its door, offline.

    python -I tools/world/yard_table_plan.py --samples sargot_tavern_navmesh_vc5.tsv --door 4344.551 4370.304 87.913 --outward 0.989 -0.146
                                             --settlement town_V1 [--location tavern] [--out yard_tables_cwe_naval_rm89vc5.tsv] [--margin 0.5]

--samples: tab separated, x y z face_id per walkable point of a regular grid (any spacing; scene metres; # comments), one row per point that has a face.
A candidate place is a table centre in the door's frame (f out from the door along --outward, s to its left, left = (-oy, ox) as TaleWorlds' LeftVec) on a 0.25 m grid,
f 2.5-12 m, s -10..10 m. It is planned only where the table's whole footprint is walkable with --margin m to spare on every side: the middle, the two chairs (1.0 m to
each side, TavernLife.SetupDrinkers; 1.2 m as YardTableRules.Footprint) and the standing places (1.4-1.5 m out, up to 0.6 m aside), every one within --reach m of a
sample and at about the door's own height (the footprint's heights within 0.4 m of one another and 1.5 m of the door's). Clear of the board game's table (6 m out, 5 m
left: TavernLife.SetupYard) by 3.5 m. Best = nearest to 7 m out near the door's axis (YardTableRules.Candidates' order). Writes one row (the C# reader is
Logic/YardTableRows.cs): settlement, location, door x y, table x y, note. Exit 1 with the reason when nothing fits. Read-only except --out."""
import argparse
import math
import os
import sys

BOARD_F, BOARD_S, BOARD_CLEAR = 6.0, 5.0, 3.5


def read_samples(path):
    pts = []
    with open(path, encoding='utf-8') as fh:
        for line in fh:
            if line.startswith('#') or not line.strip():
                continue
            c = line.rstrip('\n').split('\t')
            try:
                pts.append((float(c[0]), float(c[1]), float(c[2])))
            except (ValueError, IndexError):
                continue
    return pts


class Ground:
    def __init__(self, pts, cell):
        self.cell = cell
        self.idx = {}
        for p in pts:
            self.idx.setdefault((int(math.floor(p[0] / cell)), int(math.floor(p[1] / cell))), []).append(p)

    def near(self, x, y, reach):
        """The z of the nearest sample within reach metres of (x, y), or None."""
        r = int(math.ceil(reach / self.cell))
        cx, cy = int(math.floor(x / self.cell)), int(math.floor(y / self.cell))
        best, bd = None, reach * reach
        for i in range(cx - r, cx + r + 1):
            for j in range(cy - r, cy + r + 1):
                for p in self.idx.get((i, j), ()):
                    d = (p[0] - x) ** 2 + (p[1] - y) ** 2
                    if d <= bd:
                        bd, best = d, p[2]
        return best


def footprint(cx, cy, ox, oy):
    """The points a table needs: its middle, both chairs, the standing places; (x, y)."""
    sx, sy = -oy, ox
    pts = [(cx, cy)]
    for k in (-1.2, -1.0, 1.0, 1.2):
        pts.append((cx + sx * k, cy + sy * k))
    for out in (1.4, 1.5):
        for aside in (-0.6, 0.0, 0.6):
            pts.append((cx + ox * out + sx * aside, cy + oy * out + sy * aside))
    return pts


def ring(cx, cy, margin):
    """Points `margin` m outside the footprint: 8 compass points at the chairs' reach plus the margin."""
    out = []
    for a in range(8):
        t = a * math.pi / 4
        out.append((cx + math.cos(t) * (1.2 + margin), cy + math.sin(t) * (1.2 + margin)))
    return out


def plan(pts, door, outward, margin=0.5, reach=0.35, cell=0.5):
    dx, dy, dz = door
    ol = math.hypot(*outward)
    ox, oy = (outward[0] / ol, outward[1] / ol) if ol > 1e-3 else (0.0, 1.0)
    sx, sy = -oy, ox
    g = Ground(pts, cell)
    cands = []
    f = 2.5
    while f <= 12.0 + 1e-6:
        s = -10.0
        while s <= 10.0 + 1e-6:
            if math.hypot(f - BOARD_F, s - BOARD_S) >= BOARD_CLEAR:
                cands.append((abs(f - 7.0) + 0.6 * abs(s), f, s))
            s += 0.25
        f += 0.25
    cands.sort()
    tested = mid = 0
    for _, f, s in cands:
        cx, cy = dx + ox * f + sx * s, dy + oy * f + sy * s
        tested += 1
        z0 = g.near(cx, cy, reach)
        if z0 is None:
            continue
        mid += 1
        zs = [z0]
        ok = True
        for (x, y) in footprint(cx, cy, ox, oy) + ring(cx, cy, margin):
            z = g.near(x, y, reach)
            if z is None:
                ok = False
                break
            zs.append(z)
        if not ok:
            continue
        if max(zs) - min(zs) > 0.4 or abs(z0 - dz) > 1.5:
            continue
        return (cx, cy, z0, f, s), tested, mid
    return None, tested, mid


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--samples', required=True)
    ap.add_argument('--door', nargs=3, type=float, required=True, metavar=('X', 'Y', 'Z'))
    ap.add_argument('--outward', nargs=2, type=float, required=True, metavar=('OX', 'OY'))
    ap.add_argument('--settlement', required=True)
    ap.add_argument('--location', default='tavern')
    ap.add_argument('--margin', type=float, default=0.5)
    ap.add_argument('--reach', type=float, default=0.35)
    ap.add_argument('--cell', type=float, default=0.5)
    ap.add_argument('--out', default='')
    a = ap.parse_args()
    pts = read_samples(a.samples)
    if not pts:
        print(f'no samples in {a.samples}')
        return 1
    best, tested, mid = plan(pts, tuple(a.door), tuple(a.outward), a.margin, a.reach, a.cell)
    print(f'{len(pts)} samples; {tested} places tried, {mid} with ground at the middle')
    if best is None:
        print(f'NO TABLE FITS with {a.margin} m to spare: try --margin 0.25, or the search tries stay the fallback')
        return 1
    cx, cy, z, f, s = best
    note = f'planned from {len(pts)} navmesh samples: {f:.2f} m out, {s:+.2f} m aside, floor z {z:.2f}, margin {a.margin} m'
    row = f'{a.settlement}\t{a.location}\t{a.door[0]:.3f}\t{a.door[1]:.3f}\t{cx:.3f}\t{cy:.3f}\t{note}\n'
    print(row.rstrip('\n'))
    if a.out:
        new = not os.path.exists(a.out)
        with open(a.out, 'a', encoding='utf-8', newline='') as fh:
            if new:
                fh.write("# yard_planned_table: the drinkers' table of a shut tavern's yard, planned from the navmesh (tools/world/yard_table_plan.py)\n"
                         '# settlement\tlocation\tdoor_x\tdoor_y\ttable_x\ttable_y\tnote (scene metres)\n')
            fh.write(row)
        print(f'wrote {a.out}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
