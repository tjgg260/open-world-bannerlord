"""Offline tests for rooms_carry_check (D166, 2026-12-02).  python -I tools/world/checks/rooms_carry_check_test.py"""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rooms_carry_check as rc  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def w(d, name, rows):
    with open(os.path.join(d, name), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# frame scene 1 2\n' + ''.join('\t'.join(r) + '\n' for r in rows))


def room(s, l):
    return (s, l, '1.0', '2.0', '3.0', '0', '1.00', 'x')


with tempfile.TemporaryDirectory() as td:
    w(td, 'native_settlements_old.tsv', [('town_V1', 'town', '1', '2'), ('village_A', 'village', '1', '2')])
    w(td, 'native_settlements_new.tsv', [('town_V1', 'town', '1', '2')])
    w(td, 'interiors_in_buildings_old.tsv', [room('town_V1', 'arena'), room('village_A', 'house')])
    w(td, 'interiors_in_buildings_extra_old.tsv', [room('town_V1', 'tavern')])
    w(td, 'interiors_in_buildings_new.tsv', [room('town_V1', 'arena')])
    check('vc12\'s case: the tavern of the old extra file is lost', rc.lost_rooms(td, 'new', td, 'old') == [('town_V1', 'tavern')])
    check('a settlement the new world no longer has is not a loss', ('village_A', 'house') not in rc.lost_rooms(td, 'new', td, 'old'))
    check('--allow lets a room go on purpose', rc.lost_rooms(td, 'new', td, 'old', {'town_V1:tavern'}) == [])
    w(td, 'interiors_in_buildings_extra_new.tsv', [room('town_V1', 'tavern')])
    check('carried in the new extra file: nothing lost', rc.lost_rooms(td, 'new', td, 'old') == [])
    os.remove(os.path.join(td, 'interiors_in_buildings_extra_new.tsv'))
    w(td, 'interiors_in_buildings_new.tsv', [room('town_V1', 'arena'), room('town_V1', 'tavern')])
    check('or in the world\'s own table: nothing lost', rc.lost_rooms(td, 'new', td, 'old') == [])
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
