"""Interiors-in-buildings rooms table against the world it ships with (HOTFIX row 2: the shipped world's Sargot rooms sat 2.785 m
too high because its table was a copy of an older world's). A post-build gate and its fix:
    python -I tools/world/checks/interiors_table_check.py --ref <module> <scene> --built <module> <scene> [--table FILE]
                                                          [--radius 40] [--gate] [--write FILE]
--ref: a world whose rooms table is right for it (its interiors_in_buildings_<scene>.tsv). --built: the new world; its table is
--table FILE, else its own interiors_in_buildings_<scene>.tsv. For each room of the ref table: every native prop of that
settlement within --radius m of the room in the ref world's native_props table, matched in the built world's by (kind, name,
x, y within 0.05 m). A rigid shift (every matched prop's dz equal to the settlement's level change, within 1 cm) gives the
room's height in the built world: ref z + dz. A room whose props did not move rigidly is listed and left as it is.
--write FILE: the built table with those heights. --gate: exit 1 when a room of the built table is more than 0.25 m off, or when it could not be checked
(BLIND: a room of the built table with no reference, or whose props did not match; --allow-unchecked lets those pass).
Frames: a window build's tables are in scene metres (its rooms table's header "# frame scene X Y", window_tables.py: scene = map - (X, Y)) while the full world's
are in map metres, so the two worlds' props were never at the same x, y and a window build matched nothing and passed ("4 unchecked -> PASS": the valley's
Sargot rooms stood 2.785 m high, 24 Nov). Both worlds are put into map metres first (the header of each rooms table; none = 0, 0; --ref-frame / --built-frame DX DY override).
Read-only on both worlds (FILE is written only where told)."""
import argparse
import math
import re
import os
import sys
from collections import defaultdict

ap = argparse.ArgumentParser()
ap.add_argument('--ref', nargs=2, required=True, metavar=('MODULE', 'SCENE'))
ap.add_argument('--built', nargs=2, required=True, metavar=('MODULE', 'SCENE'))
ap.add_argument('--table', default='')
ap.add_argument('--radius', type=float, default=40.0)
ap.add_argument('--ref-frame', nargs=2, type=float, metavar=('DX', 'DY'), default=None,
                help="the ref world's scene = map - (DX, DY); default: its rooms table's '# frame scene' header, else 0 0")
ap.add_argument('--built-frame', nargs=2, type=float, metavar=('DX', 'DY'), default=None, help='the same for the built world')
ap.add_argument('--allow-unchecked', action='store_true', help='--gate passes although rooms of the built table could not be checked')
ap.add_argument('--gate', action='store_true')
ap.add_argument('--write', default='')
a = ap.parse_args()
TOL = 0.25


def settlements(mod, scene):
    out = {}
    for line in open(os.path.join(mod, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        try:
            out[c[0]] = float(c[-1])
        except (ValueError, IndexError):
            pass
    return out


def frame_of(table, override):
    """(DX, DY) of a world: scene metres = map metres - (DX, DY). From --ref-frame / --built-frame, else the rooms table's header comment
    "# frame scene X Y" (window_tables.py), else (0, 0): a full world's tables are in map metres."""
    if override is not None:
        return override[0], override[1]
    try:
        with open(table, encoding='utf-8') as fh:
            for line in fh:
                if not line.startswith('#'):
                    break
                m = re.match(r'#\s*frame scene\s+(-?[0-9.]+)\s+(-?[0-9.]+)', line)
                if m:
                    return float(m.group(1)), float(m.group(2))
    except OSError:
        pass
    return 0.0, 0.0


def rooms(path, off=(0.0, 0.0)):
    """The rooms table's rows (settlement, location, x, y, z), x and y in map metres."""
    out = []
    for line in open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        c = line.rstrip('\n').split('\t')
        out.append((c[0], c[1], float(c[2]) + off[0], float(c[3]) + off[1], float(c[4])))
    return out


def props(mod, scene, want, off=(0.0, 0.0)):
    """The native props of these settlements, in map metres (the world's own x, y plus its frame's offset)."""
    by = defaultdict(list)
    for line in open(os.path.join(mod, f'native_props_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        if len(c) < 16 or c[15] not in want:
            continue
        try:
            by[c[15]].append((c[0], c[1], float(c[2]) + off[0], float(c[3]) + off[1], float(c[4])))
        except ValueError:
            pass
    return by


(RM, RS), (BM, BS) = a.ref, a.built
table = a.table or os.path.join(BM, f'interiors_in_buildings_{BS}.tsv')
ref_table = os.path.join(RM, f'interiors_in_buildings_{RS}.tsv')
rf, bf = frame_of(ref_table, a.ref_frame), frame_of(table, a.built_frame)
rr = rooms(ref_table, rf)
rb = {(r[0], r[1]): r[4] for r in rooms(table, bf)}
names = {r[0] for r in rr}
sr, sb = settlements(RM, RS), settlements(BM, BS)
pr, pb = props(RM, RS, names, rf), props(BM, BS, names, bf)
want, worst, unchecked = {}, 0.0, []
print(f'rooms table check: ref {RS} ({RM}), built {BS} ({BM}), table {table}; {len(rr)} rooms in {len(names)} settlements; '
      f'frames (scene = map - d): ref {rf}, built {bf}')
for s in sorted(names):
    if s not in sr or s not in sb:
        print(f'{s}: not in both worlds\' settlement tables -- its rooms unchecked')
        unchecked += [(s, r[1]) for r in rr if r[0] == s]
        continue
    dl = sb[s] - sr[s]
    print(f'{s}: level ref {sr[s]:.3f} -> built {sb[s]:.3f} (dz {dl:+.3f}); props ref {len(pr[s])}, built {len(pb[s])}')
    idx = defaultdict(list)
    for p in pb[s]:
        idx[(p[0], p[1], round(p[2], 1), round(p[3], 1))].append(p)
    for (_, loc, x, y, z) in [r for r in rr if r[0] == s]:
        near = [p for p in pr[s] if math.hypot(p[2] - x, p[3] - y) < a.radius]
        dzs, lost = [], 0
        for p in near:
            q = idx.get((p[0], p[1], round(p[2], 1), round(p[3], 1))) or \
                [h for h in pb[s] if h[0] == p[0] and h[1] == p[1] and abs(h[2] - p[2]) < 0.05 and abs(h[3] - p[3]) < 0.05]
            if not q:
                lost += 1
                continue
            dzs.append(min((h[4] - p[4] for h in q), key=lambda d: abs(d - dl)))
        off = [d for d in dzs if abs(d - dl) > 0.01]
        if not dzs or off:
            print(f'  {loc:<10} at ({x:.1f},{y:.1f}): {len(near)} ref props within {a.radius:.0f} m, matched {len(dzs)}, no twin {lost}; '
                  f'{len(off)} not at the level change -- NOT A RIGID SHIFT, left as it is')
            unchecked.append((s, loc))
            continue
        want[(s, loc)] = z + dl
        built = rb.get((s, loc))
        verdict = 'not in the built table' if built is None else ('OK' if abs(built - (z + dl)) <= TOL else f'OFF BY {built - (z + dl):+.3f} m')
        if built is not None:
            worst = max(worst, abs(built - (z + dl)))
        print(f'  {loc:<10} at ({x:.1f},{y:.1f}): {len(dzs)} props moved rigidly by {dl:+.3f} -> z {z + dl:.3f}; built table '
              f'{"-" if built is None else format(built, ".3f")}: {verdict}')

if a.write:
    out = []
    for line in open(table, encoding='utf-8', newline=''):
        c = line.split('\t')
        if not line.startswith('#') and len(c) > 4 and (c[0], c[1]) in want:
            c[4] = f'{want[(c[0], c[1])]:.3f}'
        out.append('\t'.join(c))
    with open(a.write, 'w', encoding='utf-8', newline='') as fh:
        fh.write(''.join(out))
    print(f'wrote {a.write} ({len(want)} heights from the rigid shift)')
# A room of the built table that was not checked is a room the gate cannot vouch for: no twin props (a frame that was not allowed for), props that did not
# move rigidly, a room the ref table does not list. The gate used to count them and pass.
ref_keys = {(r[0], r[1]) for r in rr}
blind = sorted({k for k in unchecked if k in rb} | {k for k in rb if k not in ref_keys})
checked = sum(1 for k in rb if k in want)
ok = worst <= TOL
verdict = 'FAIL' if not ok else 'BLIND' if blind and not a.allow_unchecked else 'PASS'
print(f'interiors in buildings gate: worst room {worst:.3f} m off its building, {checked} of {len(rb)} rooms of the built table checked, '
      f'{len(blind)} unchecked ({", ".join(s + " " + l for s, l in blind) or "none"}) -> {verdict}')
if a.gate and verdict != 'PASS':
    sys.exit(1)
