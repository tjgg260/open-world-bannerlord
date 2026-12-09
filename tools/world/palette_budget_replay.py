"""Replay the palette texture budget (native_ground.palettes_to_budget) offline on the inputs a build wrote with
CWE_PALETTE_DUMP=<file>, with any tree's native_ground.py, a budget of your choice and a cap on the solves.

    python -I palette_budget_replay.py <dump.pkl> [--code <tools/world dir>] [--budget MB] [--cap N] [--own-rock K]

Prints each solve's barred diffuse, the end (fits, nothing left to bar, or the cap: a loop) and where the settlements' own rock
stands in the final plan. Exit 0 when the solve ended by itself, 3 at the cap.
"""
import argparse
import os
import pickle
import sys
import time


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dump')
    ap.add_argument('--code', default=os.path.dirname(os.path.abspath(__file__)), help='the tools/world directory whose native_ground.py solves')
    ap.add_argument('--budget', type=float, default=None, help='MB (default: the dumped build\'s)')
    ap.add_argument('--cap', type=int, default=60, help='most solves before calling it a loop')
    ap.add_argument('--own-rock', type=int, default=None, help='PALETTE_OWN_ROCK for the replay (default: the dumped build\'s)')
    a = ap.parse_args()
    sys.path.insert(0, os.path.abspath(a.code))
    import native_ground as ng
    with open(a.dump, 'rb') as fh:
        d = pickle.load(fh)
    for k, v in (d.get('switches') or {}).items():
        g = getattr(ng, k, None)
        if isinstance(g, list):
            g[:] = v
        elif isinstance(g, dict):
            g.clear()
            g.update(v)
    if a.own_rock is not None:
        ng.PALETTE_OWN_ROCK[0] = a.own_rock
    budget = d['budget_mb'] if a.budget is None else a.budget
    print(f'code {os.path.abspath(a.code)}; {len(d["nodes"])} palette nodes; budget {budget:g} MB; own rock {ng.PALETTE_OWN_ROCK[0]}')
    solve, calls, t0 = ng.solve_palettes, [0], time.time()

    class Cap(Exception):
        pass

    def counted(*args, **kw):
        calls[0] += 1
        if calls[0] > a.cap:
            raise Cap()
        return solve(*args, **kw)
    ng.solve_palettes = counted

    try:
        plan, gone = ng.palettes_to_budget(d['nodes'], d['rank_ids'], d['info'], d['flat'], d['slots'], d['means'], d['pal'], d['modules'],
                                           budget, d['strips'])
    except Cap:
        print(f'LOOP: still solving after {a.cap} solves ({time.time() - t0:.0f} s)')
        return 3
    info = d['info']
    rep = {}
    for t_ in gone:
        rep[t_] = rep.get(t_, 0) + 1
    print(f'ended by itself after {calls[0]} solves ({time.time() - t0:.0f} s); barred {len(gone)}: ' + ', '.join(gone))
    if any(n > 1 for n in rep.values()):
        print('  barred more than once: ' + ', '.join(f'{t_} x{n}' for t_, n in rep.items() if n > 1))
    own = {t_ for p in ng.OWN_ROCK_PICKS.values() for t_, _ in p}
    if own:
        used = {info[i]['tex'] for p in plan.values() for i in p['ids']}
        print(f'own rock on {len(ng.OWN_ROCK_PICKS)} nodes, {len(own)} diffuses: ' + ', '.join(f'{t_} {"kept" if t_ in used else "GONE"}{" (barred)" if t_ in rep else ""}' for t_ in sorted(own)))
        held = sum(1 for nd, p in ng.OWN_ROCK_PICKS.items() for t_, _ in p if any(info[i]['tex'] == t_ for i in plan[nd]['ids']))
        print(f'  own-rock picks still in their node\'s palette: {held} of {sum(len(p) for p in ng.OWN_ROCK_PICKS.values())}')
    rocky = sorted({t_ for t_ in gone if any(v['tex'] == t_ and v['role'] == 'rock' for v in info.values())})
    print('rock diffuses barred: ' + (', '.join(rocky) or 'none'))
    return 0


if __name__ == '__main__':
    sys.exit(main())
