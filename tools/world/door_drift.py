"""Whether an interior set's door rows still match the world: each room's door (stream_interiors.py "L" rows, the
passage prefab's world frame when the set was written) against the current native_props_<world>.tsv passages.

The rooms themselves (P / M / T / S rows) are in the interior scene's own frame and never drift; the doors move when a
settlement's level or props move (Marunath's 8.17 m on 2026-10-14..19). Exit code 1 when a door of any set moved more
than 0.25 m or has no passage now: rerun stream_interiors.py for that set (offline, the game closed).

  python -I door_drift.py <module dir> <world> <set> [<set> ...]      e.g. ... cwe_naval_full interiors4
"""
import math
import os
import sys

DOOR = {'_barrier_passage_tavern': 'tavern', '_barrier_passage_castle': 'lordshall', '_barrier_passage_prison': 'prison',
        '_barrier_passage_arena': 'arena', '_barrier_house_1': 'house_1', '_barrier_house_2': 'house_2',
        '_barrier_house_3': 'house_3', '_barrier_passage_port': 'port'}
TOLERANCE = 0.25


def passages(module_dir, world):
    """(settlement, location) -> passage position, from the current prop rows (peacetime)."""
    out = {}
    with open(os.path.join(module_dir, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            if '_barrier_' not in line:
                continue
            f = line.rstrip('\r\n').split('\t')
            loc = DOOR.get(f[1])
            if loc is None or len(f) < 16 or 'c' not in (f[16] if len(f) > 16 else 'cs'):
                continue
            out[(f[15], loc)] = (float(f[2]), float(f[3]), float(f[4]))
    return out


def main():
    if len(sys.argv) < 4:
        print(__doc__)
        return 2
    module_dir, world, sets = sys.argv[1], sys.argv[2], sys.argv[3:]
    cur = passages(module_dir, world)
    bad = False
    for s in sets:
        path = os.path.join(module_dir, f'native_{s}_{world}.tsv')
        if not os.path.exists(path):
            print(f'{s}: no {os.path.basename(path)}')
            bad = True
            continue
        n = moved = gone = 0
        worst = []
        with open(path, encoding='utf-8') as fh:
            for line in fh:
                f = line.rstrip('\r\n').split('\t')
                if f[0] != 'L' or len(f) < 10 or f[7] == 'nan':
                    continue
                n += 1
                p = tuple(float(v) for v in f[7:10])
                c = cur.get((f[1], f[2]))
                if c is None:
                    gone += 1
                    continue
                d = math.dist(p, c)
                if d > TOLERANCE:
                    moved += 1
                    worst.append((d, f[1], f[2], p[2] - c[2]))
        worst.sort(reverse=True)
        print(f'{s}: {n} doors, {moved} moved more than {TOLERANCE} m, {gone} without a current passage' +
              ('; worst: ' + ', '.join(f'{sid}/{loc} {d:.2f} m (dz {dz:+.2f})' for d, sid, loc, dz in worst[:8]) if worst else ''))
        bad |= moved > 0 or gone > 0
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main())
