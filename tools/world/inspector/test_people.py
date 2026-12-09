"""Unit tests for people.py (R-140 P1, N3 and their seeded faults): synthetic navmeshes with known answers.
python -I test_people.py"""
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import people  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def grid(n, x0=0.0, y0=0.0, z=10.0, s=2.0, v0=0, e0=0):
    """An n x n grid of s m quads joined by shared edges: (vertices, counts, corners, edges)."""
    v = [(x0 + i * s, y0 + j * s, z) for j in range(n + 1) for i in range(n + 1)]
    vid = lambda i, j: v0 + j * (n + 1) + i
    edges = {}

    def e(a, b):
        k = (min(a, b), max(a, b))
        if k not in edges:
            edges[k] = e0 + len(edges)
        return edges[k]
    cnt, fv, fe = [], [], []
    for j in range(n):
        for i in range(n):
            q = [vid(i, j), vid(i + 1, j), vid(i + 1, j + 1), vid(i, j + 1)]
            cnt.append(4)
            fv += q
            fe += [e(q[k], q[(k + 1) % 4]) for k in range(4)]
    return v, cnt, fv, fe, e0 + len(edges)


def nav_of(*parts):
    v, cnt, fv, fe = [], [], [], []
    for pv, pc, pfv, pfe, _ in parts:
        v += pv
        cnt += pc
        fv += pfv
        fe += pfe
    return people.Nav(v, cnt, fv, fe, [0] * len(cnt))


def spot(name, x, y, z, sid='village_T', row=0, set_=None):
    return dict(sid=sid, x=x, y=y, z=z, fx=0.0, fy=1.0, tags='', set=set_ or name, name=name, row=row)


def main():
    land = grid(20)                                              # 40 x 40 m at z 10, faces 0..399
    isl = grid(3, x0=100.0, y0=100.0, v0=len(land[0]), e0=land[4])
    nav = nav_of(land, isl)
    check('components: land of 400 faces and one island of 9', nav.sizes[nav.land] == 400 and sorted(nav.sizes.values()) == [9, 400])
    u = nav.under(5.0, 5.0, 10.5)
    check('under: one face, 0.5 m below the probe', len(u) == 1 and abs(u[0][1] - 0.5) < 1e-6)

    spots = [spot('sp_npc', 5, 5, 10.0, row=1),                  # on: passes
             spot('sp_npc', 5, 5, 12.5, row=2),                  # 2.5 m up: off; sp_npc moves... but no face within 2 m in height: drops
             spot('sp_npc', 41.5, 5, 10.0, row=3),               # 1.5 m past the edge: moved
             spot('sp_npc_wait', 41.5, 5, 10.0, row=4),          # the same, role-less: dropped
             spot('sp_npc_hangout_set', 7, 7, 30.0, row=5),      # a set parent: exempt
             spot('sp_npc', 101, 101, 10.0, row=6),              # on the island
             spot('bd_chair_b', 60, 60, 10.0, row=7)]            # nowhere: dropped
    r = people.p1(spots, nav)
    txt = {f['id'].split(':')[-1]: f['text'] for f in r.findings}
    check('P1: the spot on a face passes', '1' not in txt)
    check('P1: a spot 2.5 m over the face is dropped', 'drops' in txt.get('2', ''))
    check('P1: a role spot 1.5 m off the edge is moved', 'moves it' in txt.get('3', ''))
    check('P1: a role-less spot there is dropped', 'drops' in txt.get('4', ''))
    check('P1: a set parent is exempt, not judged', r.exempt_by.get('set parent') == 1 and r.cov['judged'] == 6)
    check('P1: the island spot is on a face (N3 judges it)', '6' not in txt)
    check('P1: a chair with no face is dropped', 'drops' in txt.get('7', ''))

    r3 = people.n3(spots, nav)
    t3 = {f['id']: f for f in r3.findings}
    check('N3: the island spot fails', 'island of 9 faces' in t3.get('N3:village_T:6', {}).get('text', ''))
    check('N3: the land spot passes', 'N3:village_T:1' not in t3)
    check('N3: no stacked copy in a clean mesh', not any(k.startswith('N3:stack:') for k in t3))

    # The raid-scene defect: a 5 x 5 patch of the land copied in place, sharing no vertex or edge.
    patch = [j * 20 + i for j in range(2, 7) for i in range(2, 7)]
    bad = nav.with_copy(patch)
    check("with_copy: 25 more faces, a new component of 25", bad.nf == nav.nf + 25 and 25 in bad.sizes.values())
    st = bad.stacked()
    copy = [c for c, (n, on) in st.items() if n == 25]
    check('stacked: every face of the copy lies on a land face', copy and st[copy[0]] == (25, 25))
    check('stacked: the island does not', any(v == (9, 0) for v in st.values()))
    r4 = people.n3([spot('sp_npc', 9, 9, 10.0, row=8), spot('sp_npc', 30, 30, 10.0, row=9)], bad)
    t4 = {f['id']: f for f in r4.findings}
    check('N3: the stacked copy is a fail', sum(1 for k in t4 if k.startswith('N3:stack:')) == 1 and
          all(f['sev'] == 'fail' for k, f in t4.items() if k.startswith('N3:stack:')))
    check('N3: a spot over the copy fails, one off it passes', 'stacked navmesh copy' in t4.get('N3:village_T:8', {}).get('text', '')
          and 'N3:village_T:9' not in t4)
    # A copy 1 m above (a bridge deck, a second storey) is not a stacked copy.
    up = people.Nav(np.concatenate([bad.v[:len(nav.v)], bad.v[len(nav.v):] + [0, 0, 1.0]]), bad.count, bad.fv, bad.fe, bad.id)
    check('stacked: a copy 1 m up is not on the land', all(on == 0 for n, on in up.stacked().values()))

    # Seeded faults on the synthetic world: every one caught.
    many = [spot('sp_npc', 1 + (i % 19) * 2, 1 + (i // 19) * 2, 10.0, sid=f'village_{i % 5}', row=100 + i) for i in range(300)]
    res = people.seed(many, nav, n=25)
    for rule, given, caught, line in res:
        check('seed ' + line, caught == given)
    check('seed: both rules seeded', sorted(r[0] for r in res) == ['N3', 'P1'])

    print(f'{len(FAILS)} failed' if FAILS else 'all passed')
    return 1 if FAILS else 0


if __name__ == '__main__':
    sys.exit(main())
