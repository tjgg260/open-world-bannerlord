"""Offline tests for rule G1 (road_gate_rule): no game, no world. python -I test_road_gate.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import road_gate_rule as g  # noqa: E402

FAILS = []
T = chr(9)
NL = chr(10)


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class Built:
    """A stand-in for road_shot_gate.Built: road weight 1 on the given segments (within 3 m), else 0."""
    def __init__(self, segs):
        self.segs = [np.array(s, float) for s in segs]

    def road(self, x, y):
        for s in self.segs:
            for a, b in zip(s[:-1], s[1:]):
                ab = b - a
                t = np.clip(np.dot((x, y) - a, ab) / max(np.dot(ab, ab), 1e-9), 0, 1)
                if np.hypot(*((a + t * ab) - (x, y))) <= 3.0:
                    return 1.0
        return 0.0


with tempfile.TemporaryDirectory() as M:
    # one village: centre (1000, 1000), gate south (1000, 870), own ground 140 m; our road east-west at y 700
    open(os.path.join(M, 'native_settlements_w.tsv'), 'w').write(T.join(['village_a', 'village', '1000', '1000', '1000', '870', '130', '140']) + NL)
    road = [(0, 700), (2000, 700)]
    r = g.g1(M, 'w', built=Built([road]))
    check('no record (built without --road-gate-join): our road 160 m past the edge on the gate side is a finding',
          len(r.findings) == 1 and any(f'nearest {d} m' in r.findings[0]['text'] for d in range(156, 166)))
    # with a record: a join from the exit (1000, 860) south to the road, painted (on the built ground) all the way
    join = [(1000, 863), (1000, 860), (1000, 780), (1000, 700)]
    rec = T.join(['settlement', 'what', 'main', 'x', 'y', 'dist_m', 'pts']) + NL
    rec += T.join(['village_a', 'exit', '1', '1000', '860', '0', '']) + NL
    rec += T.join(['village_a', 'join', '1', '1000', '860', '160', ' '.join(f'{x},{y}' for x, y in join)]) + NL
    open(os.path.join(M, 'road_gates_w.tsv'), 'w').write(rec)
    r = g.g1(M, 'w', built=Built([road, join]))
    check('a join painted all the way: no finding', not r.findings and r.cov['judged'] == 1)
    # the join painted only from y 760 down: a 60 m gap (past the ring's first 15 m) -> a fail
    r = g.g1(M, 'w', built=Built([road, [(1000, 760), (1000, 700)]]))
    check('a join with a 60 m gap under 0.4: a fail', len(r.findings) == 1 and r.findings[0]['sev'] == 'fail')
    # the gap inside the ring's first 15 m is not judged (ours eases in there)
    r = g.g1(M, 'w', built=Built([road, [(1000, 846), (1000, 700)]]))
    check('a gap within the ring\'s first 15 m past the edge: not judged', not r.findings)
    # the exit was not main: a finding
    open(os.path.join(M, 'road_gates_w.tsv'), 'w').write(rec.replace('exit' + T + '1', 'exit' + T + '0'))
    r = g.g1(M, 'w', built=Built([road, join]))
    check('the chosen exit\'s way not found to reach the gate: a finding', len(r.findings) == 1 and 'reach the gate' in r.findings[0]['text'])
    # no native way out
    open(os.path.join(M, 'road_gates_w.tsv'), 'w').write(T.join(['settlement', 'what', 'main', 'x', 'y', 'dist_m', 'pts']) + NL
                                                       + T.join(['village_a', 'no_exit', '0', '1000', '1000', '0', '']) + NL)
    r = g.g1(M, 'w', built=Built([road]))
    check('no native way crosses its own ground\'s edge: a finding', len(r.findings) == 1 and 'no native way' in r.findings[0]['text'])
    # no way named in its own ground: joined on the gate's side, and G1 names it
    gsr = T.join(['settlement', 'what', 'main', 'x', 'y', 'dist_m', 'pts']) + NL + T.join(['village_a', 'gate_side', '0', '1000', '860', '0', '']) + NL
    gsr += T.join(['village_a', 'join', '0', '1000', '860', '160', ' '.join(f'{x},{y}' for x, y in join)]) + NL
    open(os.path.join(M, 'road_gates_w.tsv'), 'w').write(gsr)
    r = g.g1(M, 'w', built=Built([road, join]))
    check('joined on the gate\'s side only (no way named): one finding naming it', len(r.findings) == 1 and 'gate\'s side' in r.findings[0]['text'])
    # a settlement missing from the record: named as unjudged
    open(os.path.join(M, 'road_gates_w.tsv'), 'w').write(T.join(['settlement', 'what', 'main', 'x', 'y', 'dist_m', 'pts']) + NL)
    r = g.g1(M, 'w', built=Built([road]))
    check('a settlement not in the record: unjudged, by name', r.cov['unjudged'] == 1 and not r.findings)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
