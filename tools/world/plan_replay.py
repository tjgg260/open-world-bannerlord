"""Replay the river plan offline (rivers.plan) on the builder's own plan-time input: a --river-plan-dump pickle (build with
--river-plan-dump PATH --river-plan-stop for a short run). The dump's settings are applied; --budget etc. override them.

Guard (2026-11-04: a replay on rivers.py's height cache from 2026-10-13, 40 % of vertices over 1 m off the builder's heights,
mis-sized A7_3's budget): heights from anywhere but a plan dump (--heights NPY) are first compared with a fill dump of a
recent build (--against fill.pkl, after its carve) away from every river band. More than 1 % of those vertices over 1 m apart
and the replay stops.

  python -I plan_replay.py <plan dump.pkl> [--budget 28] [--near x,y[,r]] [--heights H.npy --against fill.pkl]
Prints the plan line (navigable km, heads, cut), the heads, and per line near a point its open / closed points and bed."""
import argparse
import os
import pickle
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import rivers  # noqa: E402
import water_fill  # noqa: E402,F401  (fill dumps' classes)


def guard(H, against):
    """Stop unless H agrees with a recent build's heights away from the rivers (a fill dump's H is after the carve, which only
    lowers the river bands)."""
    d = pickle.load(open(against, 'rb'))
    Hb, Wl = d['H'], d.get('Wl')
    if Hb.shape != H.shape:
        sys.exit(f'guard: heights {H.shape} against {Hb.shape}: not the same grid')
    band = np.isfinite(Wl) if Wl is not None else np.zeros(H.shape, bool)
    m = band.copy()
    for _ in range(6):
        m2 = m.copy()
        m2[1:] |= m[:-1]; m2[:-1] |= m[1:]; m2[:, 1:] |= m[:, :-1]; m2[:, :-1] |= m[:, 1:]
        m = m2
    dd = np.abs(Hb - H)[~m]
    off = float((dd > 1.0).mean())
    print(f'guard: against {os.path.basename(against)} away from the rivers: {100 * off:.1f} % of {dd.size} vertices over 1 m apart, p95 {np.percentile(dd, 95):.2f} m')
    if off > 0.01:
        sys.exit('guard: these heights are not the builder\'s -- replay on a --river-plan-dump instead')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dump')
    ap.add_argument('--budget', type=float)
    ap.add_argument('--ridge', default='', metavar='X,L', help='the ridge pass (--river-ridge-pass), over the dump\'s own setting')
    ap.add_argument('--near', default='')
    ap.add_argument('--heights', default='', help='other heights (npy) instead of the dump\'s: needs --against')
    ap.add_argument('--against', default='', help='a recent build\'s fill dump (--water-fill-dump) for the guard')
    a = ap.parse_args()
    d = pickle.load(open(a.dump, 'rb'))
    H, sp, sea, lines = d['H'], d['sp'], d['sea'], d['lines']
    if a.heights:
        if not a.against:
            sys.exit('--heights needs --against (the guard)')
        H = np.load(a.heights).astype(np.float32)
        guard(H, a.against)
    p = d.get('plan') or {}
    if not p:
        print('(an old dump without its plan settings: the lines may lack their battle widths; defaults used)')
    rivers.NAV_RELINK[0] = bool(p.get('relink', False))
    rivers.UPLAND[0] = float(p.get('upland', 0.0))
    rivers.MAX_TRENCH[0] = float(p.get('max_trench', 0.0))
    ridge = a.ridge or p.get('ridge_pass', '')
    rivers.RIDGE_PASS[:] = [float(v) for v in ridge.split(',')] if ridge else [0.0, 0.0]
    budget = a.budget if a.budget is not None else float(p.get('budget', 15.0))
    reaches, heads = rivers.plan(lines, H, sp, sea, d['sites'], budget=budget, origin=(d.get('cx0', 0.0), d.get('cy0', 0.0)),
                                 pools=bool(p.get('pools', False)), bridge_heads=bool(p.get('bridge_heads', True)))
    print('heads:', '; '.join(f'line {h[0]} ({h[3][0]:.0f},{h[3][1]:.0f}) {h[2]}' for h in heads))
    if a.near:
        v = [float(x) for x in a.near.split(',')]
        px, py, r = v[0], v[1], (v[2] if len(v) > 2 else 900.0)
        for ln in lines:
            q = ln['pts']
            if np.hypot(q[:, 0] - px, q[:, 1] - py).min() > r:
                continue
            nav = ln['nav']
            print(f'  line {ln["id"]} {ln["kind"]}: [{"".join("N" if x else "p" for x in nav)}] bed {ln["bed"].min():.1f}..{ln["bed"].max():.1f}, '
                  f'lowering at its highest closed point {float(ln["bed"][~nav].max() - (sea - rivers.DEPTH)) if (~nav).any() else 0:.1f} m')


if __name__ == '__main__':
    main()
