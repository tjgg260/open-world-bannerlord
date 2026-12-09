"""Diff the live atmosphere blocks the pair harness dumps beside each shot (pair_<id>_<spot>_<hour>_<half>.atmo).

Usage: python -I tools/pairs/diff_atmo.py <screens dir> <stem without _native/_world> [--all]
Prints every 4-byte field of the block (scene+0x33F0..0x3740) whose float differs between the native and the world half
by more than 5% (or, with --all, every field), with the names known so far (tools/re/DAYNIGHT_SEASONS.md,
CULTURE_ATMOSPHERES.md, Gameplay/World/*).
"""
import os
import sys

# Offsets from the block start (scene+0x33F0). Scene-relative offsets in the notes are these + 0x33F0.
NAMES = {
    0x0bc: 'sky brightness',
    0x1b8: 'environment multiplier (scene+0x35A8)',
    0x1dc: 'sun shafts strength',
    0x02c: 'time of day (scene+0x341C)',
    0x030: 'winter factor (scene+0x3420)',
    0x034: 'dryness (scene+0x3424)',
    0x03c: 'season (scene+0x342C)',
    0x09c: 'sun altitude (scene+0x348C)',
    0x0a0: 'sun angle (scene+0x3490)',
    0x0ac: 'sun rotation (scene+0x349C)',
    0x2f0: 'cloud shadow amount', 0x2f4: 'cloud shadow contrast', 0x2f8: 'cloud shadow scale',
    0x2fc: 'cloud shadow speed', 0x300: 'cloud shadow height min', 0x304: 'cloud shadow height max',
}


def read(path):
    out = {}
    for line in open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        off, f, raw = line.rstrip('\n').split('\t')
        out[int(off, 16)] = (float(f), raw)
    return out


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 1
    d, stem = sys.argv[1], sys.argv[2]
    show_all = '--all' in sys.argv
    n = read(os.path.join(d, stem + '_native.atmo'))
    w = read(os.path.join(d, stem + '_world.atmo'))
    print(f'{"offset":>8} {"native":>14} {"world":>14}  name')
    for off in sorted(n):
        a, b = n[off][0], w.get(off, (float('nan'), ''))[0]
        if a != a or b != b or abs(a) > 1e7 or abs(b) > 1e7:
            differ = n[off][1] != w.get(off, (0, ''))[1]
        else:
            differ = abs(a - b) > 0.05 * max(abs(a), abs(b), 1e-6)
        if show_all or differ:
            print(f'   0x{off:03x} {a:14.5g} {b:14.5g}  {NAMES.get(off, "")}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
