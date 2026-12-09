"""Rooms turned off in a built world (tools/world/rooms_off.tsv): they go back to sky pockets, since a room with no row in
interiors_in_buildings_<world>.tsv is a pocket (CalradiaWorldEngine Gameplay/Interiors/InBuildings.cs).

    python -I rooms_off.py <interiors_in_buildings_<world>.tsv> [<rooms_off.tsv>]            drop the listed rows (line endings kept)
    python -I rooms_off.py --assert <interiors_in_buildings_<world>.tsv> [<rooms_off.tsv>]   exit 1 if a listed room still has a row

The off list defaults to rooms_off.tsv beside this file. A build runs the drop after its rooms table is set (the hybrid lane's
post_rooms.ps1, the release wrapper) and the assert after the rooms gate: the gate then reads each listed room "not in the built
table", and the assert fails the build if one of them is still there (D021, 2026-11-16).
Exit 0 = done / every listed room off; 1 = (--assert) a listed room is still in the table; 2 = an input missing."""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def read_off(path):
    off = {}
    for ln in open(path, encoding='utf-8'):
        if ln.strip() and not ln.startswith('#'):
            c = ln.rstrip('\r\n').split('\t')
            if len(c) >= 2:
                off[(c[0], c[1])] = c[2] if len(c) > 2 else ''
    return off


def split_rows(raw, off):
    """(kept lines, dropped (settlement, location) pairs) of a rooms table's text, line endings kept."""
    keep, dropped = [], []
    for ln in raw.splitlines(keepends=True):
        c = ln.rstrip('\r\n').split('\t')
        if not ln.startswith('#') and len(c) > 1 and (c[0], c[1]) in off:
            dropped.append((c[0], c[1]))
        else:
            keep.append(ln)
    return keep, dropped


def main(argv):
    check = '--assert' in argv
    args = [a for a in argv if a != '--assert']
    if not args:
        print(__doc__)
        return 2
    tab = args[0]
    offp = args[1] if len(args) > 1 else os.path.join(HERE, 'rooms_off.tsv')
    for p in (tab, offp):
        if not os.path.exists(p):
            print('rooms off: missing', p)
            return 2
    off = read_off(offp)
    raw = open(tab, 'rb').read().decode('utf-8')
    keep, dropped = split_rows(raw, off)
    if check:
        for k in off:
            print(f'rooms off: {k[0]} {k[1]} {"STILL BUILT -- FAIL" if k in dropped else "not built: OK"}')
        return 1 if dropped else 0
    open(tab, 'wb').write(''.join(keep).encode('utf-8'))
    for s, l in dropped:
        print(f'rooms off: {s} {l} dropped -> a sky pocket ({off[(s, l)][:90]})')
    for k in off:
        if k not in dropped:
            print(f'rooms off: {k[0]} {k[1]} listed but not in the table (already a pocket)')
    rooms = sum(1 for ln in keep if ln.strip() and not ln.startswith('#'))
    print(f'rooms off: {len(dropped)} of {len(off)} listed rows dropped; {rooms} rooms left')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
