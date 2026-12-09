"""ledger_schema.py: the one schema file (LAND_MODEL 2.3). python -I ledger_schema_test.py"""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ledger_schema as ls  # noqa: E402

ok = True


def check(name, cond, info=''):
    global ok
    ok &= bool(cond)
    print(('PASS ' if cond else 'FAIL ') + name + (': ' + info if info else ''))


check('every table carries its root (sid or settlement) except the root table and the station / hook / history rows that name a building',
      all('settlement' in c or t in ('settlements', 'stations', 'hooks', 'history', 'bounds') for t, (c, _, _) in ls.TABLES.items()))
check('no column named twice in a table', all(len(set(c)) == len(c) for c, _, _ in ls.TABLES.values()))
a = ls.stable_id('house', 'village_V6_2', 'w12', 3)
check('stable ids: same cause, same id; another cause, another', a == ls.stable_id('house', 'village_V6_2', 'w12', 3)
      and a != ls.stable_id('house', 'village_V6_2', 'w12', 4) and a.startswith('ho_village_V6_2_'))
check('polylines round-trip', ls.parse_polyline(ls.polyline([(1.0, 2.0), (3.5, -4.25)])) == [(1.0, 2.0), (3.5, -4.25)])
with tempfile.TemporaryDirectory() as td:
    for t in ls.TABLES:
        ls.write(os.path.join(td, t + '.tsv'), t, [], made_by='x')
    check('an empty ledger written by the schema passes its check', ls.check(td) == [])
    n, md5 = ls.write(os.path.join(td, 'ways.tsv'), 'ways', [dict(wid='wa_1', rank='lane', polyline='0,0;1,1', settlement='village_V6_2')])
    head, rows = ls.read(os.path.join(td, 'ways.tsv'))
    check('rows read back by column name, missing columns empty', n == 1 and rows[0]['rank'] == 'lane' and rows[0]['carries_day'] == '')
    with open(os.path.join(td, 'ends.tsv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write('eid\tsettlement\tform\n')
    check('a header that differs is a fault', any(f.startswith('ends:') for f in ls.check(td)))
    os.remove(os.path.join(td, 'trips.tsv'))
    check('a missing table is a fault', 'trips: missing' in ls.check(td))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
