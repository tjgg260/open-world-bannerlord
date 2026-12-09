"""Offline tests for interiors_table_check.py (no game, no world): python -I interiors_table_check_test.py -> PASS lines and ALL PASS, exit 1 on a failure.

The escaped bug (24 Nov): a window build's rooms table and props are in scene metres (its table's header "# frame scene X Y"), the full world's in map metres;
the gate compared them at equal x, y, matched nothing and printed "4 unchecked -> PASS" while the valley's Sargot rooms stood 2.785 m high."""
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPT = os.path.join(HERE, 'interiors_table_check.py')
FAILS = []


def check(name, cond):
    print(('PASS  ' if cond else 'FAIL  ') + name)
    if not cond:
        FAILS.append(name)


OFF = (500.0, 1500.0)   # the window's frame: scene = map - OFF
LEVEL = -262.247


def prop(name, x, y, z, settlement):
    return '\t'.join(['prefab', name, f'{x:.3f}', f'{y:.3f}', f'{z:.3f}'] + ['0'] * 10 + [settlement]) + '\n'


def world(root, scene, rooms, off, settlement_level=LEVEL, header=True, rooms_at=None):
    """A module folder: its rooms table (rows in the world's own metres), native_settlements and native_props (a ring of props round each room)."""
    os.makedirs(root, exist_ok=True)
    lines = [f'# frame scene {off[0]:.3f} {off[1]:.3f} (window_tables.py)\n'] if header and off != (0.0, 0.0) else []
    lines.append('# settlement\tlocation\tx\ty\tz\tyaw\tscale\tscene\n')
    props = []
    for (s, loc, mx, my, z) in rooms:   # (map metres x, y)
        x, y = mx - off[0], my - off[1]
        lines.append(f'{s}\t{loc}\t{x:.3f}\t{y:.3f}\t{z:.3f}\t1.0\t1.00\tscene_{loc}\n')
        for i in range(6):
            props.append(prop(f'{loc}_piece_{i}', x + 3.0 * i - 7.0, y + 2.0 * i - 4.0, 80.0 + i, s))
    open(os.path.join(root, f'interiors_in_buildings_{scene}.tsv'), 'w', encoding='utf-8', newline='').write(''.join(lines))
    open(os.path.join(root, f'native_props_{scene}.tsv'), 'w', encoding='utf-8', newline='').write(''.join(props))
    open(os.path.join(root, f'native_settlements_{scene}.tsv'), 'w', encoding='utf-8', newline='').write(
        ''.join(f'{s}\ttown\t0\t0\t{settlement_level}\n' for s in sorted({r[0] for r in rooms})))


def run(ref, built, *extra):
    p = subprocess.run([sys.executable, '-I', SCRIPT, '--ref', ref, 'ref_scene', '--built', built, 'built_scene', '--gate', *extra],
                       capture_output=True, text=True)
    return p.returncode, p.stdout + p.stderr


REF_ROOMS = [('town_X', 'lordshall', 15824.0, 20670.0, 92.326), ('town_X', 'arena', 15862.0, 20599.0, 86.643)]

with tempfile.TemporaryDirectory() as d:
    ref = os.path.join(d, 'ref')
    world(ref, 'ref_scene', REF_ROOMS, (0.0, 0.0))

    # 1. A window build whose rooms stand where the corrected table has them: PASS, every room checked.
    good = os.path.join(d, 'good')
    world(good, 'built_scene', REF_ROOMS, OFF)
    code, out = run(ref, good)
    check('a window build with the right heights passes', code == 0 and '-> PASS' in out)
    check('...and its rooms were checked, not skipped', '2 of 2 rooms of the built table checked' in out and '0 unchecked' in out)
    check('...in the frame the table says (500, 1500)', 'built (500.0, 1500.0)' in out)

    # 2. The valley's fault: the built rooms 2.785 m too high. Before the frame was allowed for, this printed "unchecked -> PASS".
    high = os.path.join(d, 'high')
    world(high, 'built_scene', [(s, l, x, y, z + 2.785) for (s, l, x, y, z) in REF_ROOMS], OFF)
    code, out = run(ref, high)
    check('rooms 2.785 m too high in a window build FAIL (exit 1)', code == 1 and '-> FAIL' in out and 'OFF BY +2.785' in out)

    # 3. The frame left out (the old behaviour) matches nothing: BLIND, not PASS.
    code, out = run(ref, good, '--built-frame', '0', '0')
    check('props that match nothing are BLIND (exit 1), never PASS', code == 1 and '-> BLIND' in out and 'matched 0' in out)
    code, out = run(ref, good, '--built-frame', '0', '0', '--allow-unchecked')
    check('--allow-unchecked lets a blind room pass, and says so', code == 0 and '2 unchecked' in out)

    # 4. A built room the ref table does not list cannot be vouched for.
    extra = os.path.join(d, 'extra')
    world(extra, 'built_scene', REF_ROOMS + [('town_X', 'tavern', 15740.0, 20650.0, 87.8)], OFF)
    code, out = run(ref, extra)
    check('a built room with no reference is BLIND', code == 1 and '-> BLIND' in out and 'town_X tavern' in out)

    # 5. A ref room the build dropped on purpose (D021: Sargot's tavern) is not a fault.
    ref_t = os.path.join(d, 'ref_t')
    world(ref_t, 'ref_scene', REF_ROOMS + [('town_X', 'tavern', 15740.0, 20650.0, 87.837)], (0.0, 0.0))
    code, out = run(ref_t, good)
    check('a room only the ref table lists (dropped on purpose) is not a fault of the built table', code == 0 and '-> PASS' in out and '0 unchecked' in out)

    # 6. --write: the corrected heights, every other column byte for byte.
    fixed = os.path.join(d, 'fixed.tsv')
    code, out = run(ref, high, '--write', fixed)
    rows = [l.rstrip('\n').split('\t') for l in open(fixed, encoding='utf-8', newline='') if not l.startswith('#')]
    zs = {r[1]: r[4] for r in rows}
    check('--write puts the ref heights back in the built table', zs.get('lordshall') == '92.326' and zs.get('arena') == '86.643')
    check('...and keeps the frame header and the other columns', open(fixed, encoding='utf-8').readline().startswith('# frame scene 500.000 1500.000') and rows[0][5:] == ['1.0', '1.00', 'scene_lordshall'])

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
