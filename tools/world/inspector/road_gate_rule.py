"""R-132 rule G1, "road reaches its gate" (S5 2026-11-29, roadmap/S5_ROADS_TO_GATES.md). A settlement's gate is reached by its
own native way inside its own ground (the builder never paints there); our part is the road from that way's exit at the own
ground's edge out to our network. G1 judges our part on the BUILT road weight (road_shot_gate.Built: the road slot under the
slots above it), and takes the native part from the builder's own record (road_gates_<world>.tsv, --road-gate-join: each chosen
exit, whether its way reaches the gate, and the join's line):
- with a record: each join, sampled every 2 m from where the blend ring has eased ours in (the own ground's edge + RING_IN m) to
  our road: its longest stretch under WAY_MIN must be at most GAP m (fail over 3 x GAP); a settlement whose chosen exit is not
  'main' (its way was not found to reach the gate) is a finding; 'no_exit' (no native way crosses its own ground's edge) too;
- without one (a world built without --road-gate-join): on the gate's side (its bearing +- 45 deg), how far past the own ground's
  edge our nearest road lies; over NEAR m is a finding (vc11 today: every road skirts its settlement).
The native way's own paint inside the ground is not read back from the build (the palette names its textures by hash only)."""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
WAY_MIN, GAP, RING_IN, NEAR = 0.4, 8.0, 15.0, 30.0


def settlements(M, scene):
    out = []
    for ln in open(grounds.mpath(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if ln.startswith('#') or len(f) < 8 or f[1] == 'hideout':
            continue
        out.append(dict(id=f[0], kind=f[1], cx=float(f[2]), cy=float(f[3]), gx=float(f[4]), gy=float(f[5]), radius=float(f[6]), outer=float(f[7])))
    return out


def records(M, scene):
    p = os.path.join(M, f'road_gates_{scene}.tsv')
    if not os.path.exists(p):
        return None
    out = {}
    for k, ln in enumerate(open(p, encoding='utf-8')):
        if not k:
            continue
        f = ln.rstrip('\n').split('\t')
        pts = np.array([[float(v) for v in xy.split(',')] for xy in f[6].split()]) if len(f) > 6 and f[6] else None
        out.setdefault(f[0], []).append(dict(what=f[1], main=f[2] == '1', x=float(f[3]), y=float(f[4]), dist=float(f[5]), pts=pts))
    return out


def longest_gap(road, pts, start_r, cx, cy, step=2.0):
    """(longest run under WAY_MIN in m, metres sampled) along a polyline, from where it is start_r m from the centre on."""
    gap = run = total = 0.0
    for a, b in zip(pts[:-1], pts[1:]):
        L = float(np.hypot(*(b - a)))
        for t in np.arange(0.0, L, step):
            x, y = a + (b - a) * (t / max(L, 1e-9))
            if math.hypot(x - cx, y - cy) < start_r:
                continue
            total += step
            if road(float(x), float(y)) < WAY_MIN:
                run += step
                gap = max(gap, run)
            else:
                run = 0.0
    return gap, total


def nearest_on_gate_side(road, s, reach=300.0, step=3.0):
    """Metres past the own ground's edge to our nearest road texel on the gate's side (inf: none within reach)."""
    gb = math.atan2(s['gy'] - s['cy'], s['gx'] - s['cx'])
    best = float('inf')
    for da in np.radians(np.arange(-45.0, 45.1, 5.0)):
        t = gb + da
        for r in np.arange(0.0, reach, step):
            R = s['outer'] + r
            if road(s['cx'] + R * math.cos(t), s['cy'] + R * math.sin(t)) >= WAY_MIN:
                best = min(best, r)
                break
    return best


def g1(M, scene, built=None):
    from rules import Result
    import road_shot_gate as rsg
    r = Result('G1', 'road reaches its gate: our road from the native way\'s exit to our network (built road weight)')
    B = built or rsg.Built(M, scene)
    rec = records(M, scene)
    for s in settlements(M, scene):
        r.cov['eligible'] += 1
        place = f"({s['cx']:.0f},{s['cy']:.0f})"
        if rec is None:
            r.cov['judged'] += 1
            d = nearest_on_gate_side(B.road, s)
            if d > NEAR:
                r.add('finding', f"{s['id']} ({s['kind']})", place, 'no road of ours on its gate side within '
                      f'{NEAR:g} m of its own ground\'s edge ({"none within 300 m" if d == float("inf") else f"nearest {d:.0f} m out"}; '
                      'no road_gates record: built without --road-gate-join)', key=s['id'])
            continue
        rows = rec.get(s['id'])
        if not rows:
            r.cant(f"{s['id']} ({s['kind']})", place, 'not in road_gates_<world>.tsv (no ground read, or no road of ours within 450 m)', key=s['id'])
            continue
        r.cov['judged'] += 1
        if any(x['what'] == 'no_exit' for x in rows):
            r.add('finding', f"{s['id']} ({s['kind']})", place, 'no native way crosses its own ground\'s edge: nothing for a road to join', key=s['id'])
            continue
        joins = [x for x in rows if x['what'] == 'join']
        exits = [x for x in rows if x['what'] in ('exit', 'gate_side')]
        if any(x['what'] == 'gate_side' for x in rows):
            r.add('finding', f"{s['id']} ({s['kind']})", place, 'no native way named in its own ground crosses its edge: our road comes '
                  'only to its gate\'s side (the way on to the gate is not known)', key=s['id'] + '/main')
        elif not any(x['main'] for x in exits):
            r.add('finding', f"{s['id']} ({s['kind']})", place, 'its chosen exit\'s way was not found to reach the gate '
                  '(the exit nearest the gate\'s bearing was taken)', key=s['id'] + '/main')
        if not joins:
            # (every chosen exit had a road of ours within 20 m, or none within 450 m)
            near = min((nearest_on_gate_side(B.road, dict(s, gx=e['x'], gy=e['y']), reach=60.0) for e in exits), default=float('inf'))
            if near > NEAR:
                r.add('finding', f"{s['id']} ({s['kind']})", place, f'no join and no road of ours within {NEAR:g} m past its exit', key=s['id'])
            else:
                r.explain(f"{s['id']} ({s['kind']})", place, f'our road already meets its exit ({near:.0f} m past the edge)', key=s['id'])
            continue
        for k, j in enumerate(joins):
            gap, total = longest_gap(B.road, j['pts'], s['outer'] + RING_IN, s['cx'], s['cy'])
            if gap > GAP:
                r.add('fail' if gap > 3 * GAP else 'finding', f"{s['id']} ({s['kind']}) join {k}", f"({j['x']:.0f},{j['y']:.0f})",
                      f'our road along the join has a {gap:.0f} m gap under {WAY_MIN:g} ({total:.0f} m judged, {j["dist"]:.0f} m to our road)',
                      key=f"{s['id']}/{k}")
    return r
