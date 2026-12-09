"""Offline tests for rooms_off.py (no game, no world): python -I rooms_off_test.py  -> PASS lines and ALL PASS, exit 1 on a failure."""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rooms_off  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS  ' if cond else 'FAIL  ') + name)
    if not cond:
        FAILS.append(name)


TABLE = ('# settlement\tlocation\tx\ty\tz\tyaw\tscale\tscene\n'
         'town_V1\ttavern\t15732.282\t20657.680\t87.837\t4.56582\t1.00\tvlandia_tavern_interior_a\n'
         'town_V1\tlordshall\t15824.915\t20670.474\t92.326\t3.53900\t1.00\teuropean_castle_keep_a_l2_interior\n'
         'town_V1\tarena\t15862.869\t20599.264\t86.643\t2.05090\t1.00\t-\tring=-19.53,3.61,0.778,20.0\n')
OFF = '# settlement\tlocation\twhy\ntown_V1\ttavern\tD021\n'

with tempfile.TemporaryDirectory() as d:
    tab, offp = os.path.join(d, 't.tsv'), os.path.join(d, 'off.tsv')
    open(offp, 'w', encoding='utf-8', newline='\n').write(OFF)

    open(tab, 'w', encoding='utf-8', newline='\n').write(TABLE)
    check('the assert fails while the listed room is still in the table', rooms_off.main(['--assert', tab, offp]) == 1)
    check('the drop runs', rooms_off.main([tab, offp]) == 0)
    out = open(tab, 'rb').read().decode('utf-8')
    check('the listed room is gone', '\ttavern\t' not in out)
    check('the other rooms and the header are kept, in order',
          out == TABLE.replace('town_V1\ttavern\t15732.282\t20657.680\t87.837\t4.56582\t1.00\tvlandia_tavern_interior_a\n', ''))
    check('the assert passes once it is dropped', rooms_off.main(['--assert', tab, offp]) == 0)
    check('a second drop changes nothing', rooms_off.main([tab, offp]) == 0 and open(tab, 'rb').read().decode('utf-8') == out)

    open(tab, 'wb').write(TABLE.replace('\n', '\r\n').encode('utf-8'))
    rooms_off.main([tab, offp])
    crlf = open(tab, 'rb').read().decode('utf-8')
    check('CRLF line endings are kept', '\r\n' in crlf and '\ttavern\t' not in crlf and crlf.count('\r\n') == 3)

    open(offp, 'w', encoding='utf-8', newline='\n').write('# none\n')
    open(tab, 'w', encoding='utf-8', newline='\n').write(TABLE)
    check('an empty off list drops nothing', rooms_off.main([tab, offp]) == 0 and open(tab, encoding='utf-8').read() == TABLE)

    check('a missing table is exit 2', rooms_off.main([os.path.join(d, 'none.tsv'), offp]) == 2)

check("the repo's own list names D021's room", ('town_V1', 'tavern') in rooms_off.read_off(os.path.join(rooms_off.HERE, 'rooms_off.tsv')))
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
