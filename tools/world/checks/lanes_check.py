"""Oddity check: the written ship lanes against the plan.

  python -I lanes_check.py <module dir> <scene> [--min-share 0.6]

Reads native_ship_lanes_<scene>.tsv (what the runtime uses) and, if the build wrote it, ship_lanes_plan_<scene>.json (the plan's
navigable points). Reports the lanes' km, nodes, mouths, bridge nodes, edges crossing ground (any 5 m sample of an edge on fine ground
over sea - 0.5 m), and the plan's navigable km within 150 m of a lane node (coverage). Verdict: "lanes: K km, coverage C % of the
plan's navigable centreline, E edges over ground"; exit 1 if coverage < --min-share (default 0.6) or over 1 % of the edges touch
ground. Build 70 with the plan lanes (main 304b5ec8): 34.1 km in 1292 nodes, coverage 64 %, 4 of 1313 edges touching ground."""
import json
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fine_util import FineHeights, sea_level  # noqa: E402


def run(M, scene, min_share=0.6, out=print):
    sea = sea_level(M, scene)
    fh = FineHeights(M, scene)
    nodes, edges = {}, []
    for l in open(os.path.join(M, f'native_ship_lanes_{scene}.tsv'), encoding='utf-8'):
        t = l.rstrip('\n').split('\t')
        if t[0] == 'N':
            nodes[int(t[1])] = (float(t[2]), float(t[3]), t[8] if len(t) > 8 else '')
        elif t[0] == 'E':
            edges.append((int(t[1]), int(t[2]), float(t[3])))
    km = sum(e[2] for e in edges) / 1000.0
    mouths = sum(1 for n in nodes.values() if 'mouth' in n[2])
    bridges = sum(1 for n in nodes.values() if 'bridge' in n[2].split(','))
    over = 0
    for a, b, L in edges:
        if a not in nodes or b not in nodes:
            continue
        (ax, ay, _), (bx, by, _) = nodes[a], nodes[b]
        t = np.linspace(0, 1, max(2, int(L / 5) + 1))
        f = fh.at(ax + (bx - ax) * t, ay + (by - ay) * t)
        if np.nanmax(f) > sea - 0.5:
            over += 1
    out(f'lanes: {km:.1f} km in {len(nodes)} nodes, {len(edges)} edges; {mouths} mouths, {bridges} bridge nodes; {over} edges touch ground over sea - 0.5 m')
    cov = None
    pj = os.path.join(M, f'ship_lanes_plan_{scene}.json')
    if os.path.exists(pj) and nodes:
        plan = json.load(open(pj, encoding='utf-8'))
        P = np.array([[n[0], n[1]] for n in nodes.values()])
        tot = near = 0.0
        for ln in plan['lines']:
            pts = [p for p in ln['pts'] if p[3]]
            for p, q in zip(pts, pts[1:]):
                seg = math.hypot(q[0] - p[0], q[1] - p[1])
                if seg > 100:
                    continue
                tot += seg
                if np.min(np.hypot(P[:, 0] - p[0], P[:, 1] - p[1])) < 150:
                    near += seg
        cov = near / tot if tot else None
        out(f"lanes cover {100 * cov:.0f} % of the plan's {tot / 1000:.1f} km navigable centreline (within 150 m of a node)" if cov is not None else 'no plan points')
    out(f'lanes verdict: {km:.1f} km, coverage {"-" if cov is None else f"{100 * cov:.0f} %"}, {over} edges over ground')
    return (cov is not None and cov < min_share) or over > 0.01 * max(1, len(edges))


if __name__ == '__main__':
    a = sys.argv[1:]
    ms = float(a[a.index('--min-share') + 1]) if '--min-share' in a else 0.6
    sys.exit(1 if run(a[0], a[1], ms) else 0)
