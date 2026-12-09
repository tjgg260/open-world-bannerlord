"""Offline tests for yard_table_plan.py (no game): python -I yard_table_plan_test.py -> PASS lines and ALL PASS, exit 1 on a failure."""
import math
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import yard_table_plan as yp   # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS  ' if cond else 'FAIL  ') + name)
    if not cond:
        FAILS.append(name)


DOOR = (100.0, 200.0, 87.9)
OUT = (1.0, 0.0)   # outward east: left = north (0, 1)


def grid(xmin, xmax, ymin, ymax, z=87.7, step=0.5, holes=()):
    pts = []
    x = xmin
    while x <= xmax + 1e-9:
        y = ymin
        while y <= ymax + 1e-9:
            if not any(h[0] <= x <= h[1] and h[2] <= y <= h[3] for h in holes):
                pts.append((x, y, z))
            y += step
        x += step
    return pts


# 1. an open floor east of the door: the table is planned near 7 m out, clear of the board table
floor = grid(101, 115, 188, 206)
best, tested, mid = yp.plan(floor, DOOR, OUT)
check('an open floor takes a table', best is not None)
cx, cy, z, f, s = best
check("...near 7 m out and near the door's axis", abs(f - 7.0) <= 1.0 and abs(s) <= 3.0)
check("...at the floor's height", abs(z - 87.7) < 1e-6)
check("...3.5 m or more from the board game's table", math.hypot(f - yp.BOARD_F, s - yp.BOARD_S) >= yp.BOARD_CLEAR - 1e-6)

# 2. furniture holes: the table keeps its margin from them
holes = [(105.0, 109.0, 196.0, 204.0)]   # a block of furniture in the way of the best places
best2, _, _ = yp.plan(grid(101, 115, 188, 206, holes=holes), DOOR, OUT)
check('a hole in the way moves the table', best2 is not None and (best2[0], best2[1]) != (cx, cy))
bx, by = best2[0], best2[1]
touching = any(h[0] - 0.5 < px < h[1] + 0.5 and h[2] - 0.5 < py < h[3] + 0.5 for h in holes for (px, py) in yp.footprint(bx, by, OUT[0], OUT[1]))
check('...and no point of the footprint within the margin of the hole', not touching)

# 3. a floor at another level (an upper deck) is not the door's level
deck = grid(101, 115, 188, 206, z=92.0)
check('a floor 4 m over the door takes no table', yp.plan(deck, DOOR, OUT)[0] is None)

# 4. a floor that steps (0.6 m) inside the footprint is refused; flat parts are taken
step_floor = [(x, y, 87.7 if x < 108 else 88.3) for (x, y, _) in grid(101, 115, 188, 206)]
b4 = yp.plan(step_floor, DOOR, OUT)[0]
pts4 = yp.footprint(b4[0], b4[1], OUT[0], OUT[1]) + yp.ring(b4[0], b4[1], 0.5) if b4 is not None else []
check('a table is not planned across a 0.6 m step', b4 is not None and (all(px < 108 for px, _ in pts4) or all(px > 108 for px, _ in pts4)))

# 5. a patch too small for the table plans nothing, and says why (exit 1 from the command line)
tiny = grid(106.0, 108.0, 197.0, 199.0)
check('a patch too small for the table plans nothing', yp.plan(tiny, DOOR, OUT)[0] is None)
with tempfile.TemporaryDirectory() as d_:
    sp = os.path.join(d_, 's.tsv')
    with open(sp, 'w', encoding='utf-8', newline='') as fh:
        fh.write('# x y z face\n' + ''.join(f'{x:.3f}\t{y:.3f}\t{zz:.3f}\t7\n' for x, y, zz in tiny))
    p = subprocess.run([sys.executable, '-I', os.path.join(HERE, 'yard_table_plan.py'), '--samples', sp, '--door', '100', '200', '87.9', '--outward', '1', '0',
                        '--settlement', 'town_X'], capture_output=True, text=True)
    check('the command exits 1 with NO TABLE FITS when nothing fits', p.returncode == 1 and 'NO TABLE FITS' in p.stdout)
    sp2 = os.path.join(d_, 's2.tsv')
    with open(sp2, 'w', encoding='utf-8', newline='') as fh:
        fh.write(''.join(f'{x:.3f}\t{y:.3f}\t{zz:.3f}\t7\n' for x, y, zz in floor))
    out = os.path.join(d_, 'yard_tables_x.tsv')
    p2 = subprocess.run([sys.executable, '-I', os.path.join(HERE, 'yard_table_plan.py'), '--samples', sp2, '--door', '100', '200', '87.9', '--outward', '1', '0',
                         '--settlement', 'town_X', '--out', out], capture_output=True, text=True)
    rows = [l.rstrip('\n').split('\t') for l in open(out, encoding='utf-8', newline='') if not l.startswith('#')]
    check('the command writes one row: settlement, location, door x y, table x y, note',
          p2.returncode == 0 and len(rows) == 1 and len(rows[0]) == 7 and rows[0][0] == 'town_X' and rows[0][1] == 'tavern'
          and rows[0][2] == '100.000' and rows[0][3] == '200.000')
    check('...whose table lies on the floor, east of the door', 102.0 < float(rows[0][4]) < 115.0 and 188.0 < float(rows[0][5]) < 206.0)

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
