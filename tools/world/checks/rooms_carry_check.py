r"""Rooms carried from the previous world (D166, 2026-12-02): every room (settlement, location) the reference world has in its rooms tables
(interiors_in_buildings_<scene>.tsv and interiors_in_buildings_extra_<scene>.tsv) must be in the new world's, for each settlement the new world
still has. From vc12 to vc16 Sargot's tavern was lost so (its extra file was hand-placed for vc8-vc11 only): the tavern shut, its drinkers sat
in the yard. A room dropped on purpose is listed with --allow settlement:location.

    python -I rooms_carry_check.py --module <M> --scene <new> --ref-scene <old> [--ref-module <M2>] [--allow town_V1:tavern ...]
exit 1 when a room is lost; 0 otherwise.
"""
import argparse
import os
import sys


def rooms(M, scene):
    """{(settlement, location)} of a world's two rooms tables."""
    out = set()
    for name in (f'interiors_in_buildings_{scene}.tsv', f'interiors_in_buildings_extra_{scene}.tsv'):
        p = os.path.join(M, name)
        if not os.path.exists(p):
            continue
        for l in open(p, encoding='utf-8', errors='replace'):
            c = l.rstrip('\n').split('\t')
            if not l.startswith('#') and len(c) >= 7:
                out.add((c[0], c[1]))
    return out


def settlement_ids(M, scene):
    p = os.path.join(M, f'native_settlements_{scene}.tsv')
    if not os.path.exists(p):
        return None
    return {l.split('\t', 1)[0] for l in open(p, encoding='utf-8', errors='replace') if not l.startswith('#') and '\t' in l}


def lost_rooms(M, scene, ref_M, ref_scene, allow=()):
    """[(settlement, location)] the reference world had and the new world lacks (settlements the new world no longer has are skipped)."""
    have, ids = rooms(M, scene), settlement_ids(M, scene)
    return sorted(r for r in rooms(ref_M, ref_scene) - have if (ids is None or r[0] in ids) and f'{r[0]}:{r[1]}' not in allow)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--module', required=True)
    ap.add_argument('--scene', required=True)
    ap.add_argument('--ref-scene', required=True)
    ap.add_argument('--ref-module', default=None)
    ap.add_argument('--allow', nargs='*', default=[])
    a = ap.parse_args()
    ref_M = a.ref_module or a.module
    if not rooms(ref_M, a.ref_scene):
        print(f'rooms carry: the reference {a.ref_scene} has no rooms tables in {ref_M}')
        return 1
    lost = lost_rooms(a.module, a.scene, ref_M, a.ref_scene, set(a.allow))
    n = len(rooms(a.module, a.scene))
    if lost:
        print(f'rooms carry: FAIL, {a.scene} lost {len(lost)} room(s) {a.ref_scene} had: ' + ', '.join(f'{s} {l}' for s, l in lost))
        return 1
    print(f'rooms carry: PASS, {a.scene} has every room of {a.ref_scene} ({n} rooms)')
    return 0


if __name__ == '__main__':
    sys.exit(main())
