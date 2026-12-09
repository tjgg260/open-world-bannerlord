"""D134 D, --river-leak-kinds' count (water_surface.leak_kinds), on real miscounts: python -I tools/world/test_d134_leak_kinds.py

The rows are step C leak vertices of the vc13 base-arm plan (the bank rule's inputs dumped on 2026-11-30, r133\\d134_banks.pkl),
map metres: (want = the water + freeboard that wants the lip, Wg = its nearest channel's water, Low = the lowest water whose half
width covers it, the class). On that dump leak_kinds and the diagnosis' independent point-based rule (replay.py) agree on all 313
(157 junction, 15 fall, 141 open); the open ones are the real leaks (97 at sea-level reaches = the dry-draw item, 31 at line 10's
held points, the confluence heads)."""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import water_surface as wsf  # noqa: E402

INF = math.inf
REAL = [   # want, Wg, Low, class, x, y
    (43.55, 43.25, 26.9, 'junction', 21113, 18926),   # a sea-level reach's own bed beside a 43 m channel's lip
    (43.55, 27.28, 26.9, 'junction', 21126, 18926),
    (43.55, 43.25, 26.9, 'junction', 21113, 18938),
    (43.55, 27.28, 26.9, 'junction', 21126, 18938),
    (57.59, 41.63, INF, 'fall', 18976, 21902),         # nearest water 16 m under the water that wants the lip: a fall
    (58.32, 53.94, INF, 'fall', 15148, 22410),
    (58.32, 53.74, INF, 'fall', 15135, 22423),
    (64.75, 59.63, INF, 'fall', 15619, 22436),
    (27.2, 26.9, INF, 'open', 21062, 17018),           # sea-level water with low ground beside it: a real leak
    (27.2, 26.9, INF, 'open', 21062, 17030),
    (27.2, 26.9, INF, 'open', 21075, 17030),
    (27.2, 26.9, INF, 'open', 21088, 17030),
]
FAILS = []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f' -- {detail}' if detail else ''))
    if not ok:
        FAILS.append(name)


def kinds(rows):
    want = np.array([r[0] for r in rows], np.float32)
    Wg = np.array([r[1] for r in rows], np.float32)
    Low = np.array([r[2] for r in rows], np.float32)
    leak = np.ones(len(rows), bool)
    jn, fa, op = wsf.leak_kinds(leak, want, Wg, Low)
    return ['junction' if a else 'fall' if b else 'open' for a, b in zip(jn, fa)], (jn, fa, op)


def main():
    got, (jn, fa, op) = kinds(REAL)
    for r, g in zip(REAL, got):
        check(f'real leak at ({r[4]},{r[5]}) is {r[3]}', g == r[3], f'got {g}')
    check('the three kinds partition the leaks', bool(np.all(jn.astype(int) + fa.astype(int) + op.astype(int) == 1)))
    # the 1 m step at the edges: water just under 1 m below is still an open bank, just over is a fall / junction
    edge, _ = kinds([(30.0, 29.05 - wsf.FREEBOARD[0], INF, '', 0, 0), (30.0, 28.95 - wsf.FREEBOARD[0], INF, '', 0, 0),
                     (30.0, 29.9, 29.05, '', 0, 0), (30.0, 29.9, 28.95, '', 0, 0)])
    check('a nearest water under 1 m below the want is open, over 1 m a fall', edge[:2] == ['open', 'fall'], str(edge[:2]))
    check('a covering water under 1 m below is not a junction, over 1 m is', edge[2:] == ['open', 'junction'], str(edge[2:]))
    # only a non-leak vertex is never classed
    jn2, fa2, op2 = wsf.leak_kinds(np.zeros(2, bool), np.array([40.0, 40.0]), np.array([10.0, 39.9]), np.array([5.0, INF]))
    check('a vertex that is not a leak is never classed', not (jn2.any() or fa2.any() or op2.any()))
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    return 1 if FAILS else 0


if __name__ == '__main__':
    sys.exit(main())
