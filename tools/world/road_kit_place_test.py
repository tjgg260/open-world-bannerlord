"""--road-kit-place (R-154 step 3): road_kit_place on a made-up graph with the real road_kits.tsv, and on the installed vc16 road graph
when it is on this machine.
    python road_kit_place_test.py
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import road_kit_place as rkp
import road_kits

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


rows = road_kits.load()


def edge(i, cul, a, b, p0, p1, tier=2, flags=(), rank=None):
    n = max(2, int(math.hypot(p1[0] - p0[0], p1[1] - p0[1]) / 5))
    pts = np.stack([np.linspace(p0[0], p1[0], n), np.linspace(p0[1], p1[1], n)], 1)
    return dict(id=str(i), tier=tier, culture=cul, flags=list(flags), a=a, b=b, rank=rkp.rank_of(rank, tier, list(flags)), pts=pts)


# a Vlandian fork and a Battanian lane 2 km long
E = [edge(0, 'vlandia', 'n0', 'n1', (0, 0), (1000, 0)),
     edge(1, 'vlandia', 'n1', 'n2', (1000, 0), (2000, 0)),
     edge(2, 'vlandia', 'n1', 'n3', (1000, 0), (1000, 800), tier=3),
     edge(3, 'battania', 'b0', 'b1', (0, 5000), (2000, 5000), tier=3)]
flat = rkp.Ctx([(0.0, 0.0, 100.0)], lambda x, y: 10.0, sea=0.0)
P, C = rkp.place(rows, E, flat)
cross = [p for p in P if p['piece'] == 'cwe_wayside_cross_vlandia']
check(len(cross) == 1 and abs(math.hypot(cross[0]['x'] - 1000, cross[0]['y']) - rkp.JUNCTION_OFF) < 1e-6,
      f'a Vlandian cross at the fork, {rkp.JUNCTION_OFF:g} m from it ({len(cross)})')
check(cross[0]['y'] > 0, 'not in the widest gap, the signpost\'s (roads W, E and N: the post stands south, the cross NE or NW)')
check(not any(p['culture'] not in ('vlandia', 'all') for p in P if math.hypot(p['x'] - 1000, p['y'] - 400) < 1200),
      'nothing of another culture on Vlandia\'s roads')
way = [p for p in P if p['role'] == 'waymark' and p['culture'] == 'battania']
check(4 <= len(way) <= 7, f'Battanian waymarks every 350 m along the 2 km lane ({len(way)})')
check(len({p['piece'] for p in way}) == 2, 'the two waymark rows take turns (stone_pile_a, nord_rock_pile_06)')
offs = [abs(p['y'] - 5000) for p in way]
check(all(rkp.HALF['lane'] + 2.5 - 1e-6 <= o <= rkp.HALF['lane'] + 4.0 + 1e-6 for o in offs), f'2.5-4 m past the carriageway ({min(offs):.1f}-{max(offs):.1f} m off the centre)')
check(len({p['y'] > 5000 for p in way}) == 2, 'alternating sides')
check(not any(math.hypot(p['x'], p['y']) < 140 for p in P), 'nothing inside a settlement\'s radius + 40 m')
check(not any(p['piece'] in rkp.SKIP_PIECES for p in P), 'countryside\'s signposts and milestones are left to it')
check(all(r[0] == 'cwe_wayside_cross_vlandia' for r in rkp.custom_rows(cross)), 'our own pieces are CustomAssets rows')
wet = rkp.Ctx([], lambda x, y: -1.0, sea=0.0)
P2, C2 = rkp.place(rows, E, wet)
check(not P2 and C2.get('wet', 0) > 0, 'nothing on wet ground')
G, GC = rkp.xml(P, lambda x, y: 10.0, 0.0, 0.0)
xs = [e for v in G.values() for e in v]
check(any('name="road_kit:battania:waymark:' in e for e in xs), 'native pieces are named road_kit:<culture>:<role>:<n>')
check(not any('cwe_wayside_cross' in e for e in xs), 'own pieces are not scene entities')
# a composed piece: the Sturgian waymark post (a pole and a carved head), parts named .../<k>
S = [edge(9, 'sturgia', 's0', 's1', (0, 9000), (1000, 9000), tier=3, flags=('track',))]
P3, _ = rkp.place(rows, S, flat)
G3, _ = rkp.xml(P3, lambda x, y: 10.0, 0.0, 0.0)
x3 = [e for v in G3.values() for e in v]
check(any('road_kit:sturgia:waymark:1/1' in e for e in x3) and any('road_kit:sturgia:waymark:1/2' in e for e in x3),
      f'a composed piece places its parts as .../1, .../2 ({len(x3)} entities)')
check(road_kits.rule_faults(rows) == [], 'r132\'s table passes its own rules')

# Imperial paving near gates; the sunk milestones
EI = [edge(20, 'empire', 'g', 'x', (100, 0), (3000, 0)), edge(21, 'vlandia', 'h', 'y', (9000, 0), (12000, 0))]
gates = rkp.imperial_gates([(60.0, 0.0), (8960.0, 0.0), (5000.0, 5000.0)], EI)
check(gates == [(60.0, 0.0)], f'only the gate an Imperial way reaches is paved ({gates})')
import native_ground as ng  # noqa: E402
saved_g = list(ng.PAVE_GATES)
try:
    ng.PAVE_GATES[:] = gates
    runs = ng.pave_runs(EI[0]['pts'])
    reach = max(float(np.hypot(*(r[-1] - np.array(gates[0])))) for r in runs) if runs else 0.0
    check(len(runs) == 1 and ng.PAVE_REACH - 10 <= reach <= ng.PAVE_REACH + 10, f'one paved run to {ng.PAVE_REACH:g} m from the gate ({reach:.0f} m)')
    check(ng.pave_runs(EI[1]['pts']) == [], 'a way far from the gate: none')
finally:
    ng.PAVE_GATES[:] = saved_g
check(ng.PAVE_GATES == [], 'paving off by default')
ms = [('cwe_milestone_empire', 1000.0 * i, 7.0, 90.0, 0.0) for i in range(400)] + [('cwe_signpost', 0.0, 0.0, 0.0, 0.0)]
ms2, n_s = rkp.sink_milestones(ms)
check(70 <= n_s <= 130 and all(r[4] == rkp.SUNK_DZ for r in ms2 if r[4] != 0.0), f'about 1 in 4 milestones sunk {rkp.SUNK_DZ} m ({n_s} of 400)')
check(ms2[-1] == ms[-1], 'other runtime rows untouched')

# stiles and field gates where a way runs into a fence line (scene metres in, map metres out)
fence = [('fence_a', 5.47 * k, 100.0, 0.0) for k in range(10)]               # a Vlandian fence line along y = 100, x 0..49
segs = [dict(pts=[(13.0, 60.0), (13.0, 140.0)], tier=3, flags=['land_growth', 'footpath']),
        dict(pts=[(33.5, 60.0), (33.5, 140.0)], tier=3, flags=['land_growth', 'track']),
        dict(pts=[(0.0, 300.0), (50.0, 300.0)], tier=3, flags=['land_growth', 'track'])]
kept, gp, gc = rkp.fence_gaps(fence, segs, rows, cx0=1000.0, cy0=2000.0)
check(2 <= len(fence) - len(kept) <= 4, f'the pieces across the ways (or ending on them) left out ({len(fence) - len(kept)})')
st = [p for p in gp if p['role'] == 'stile']
gt = [p for p in gp if p['role'] == 'field_gate']
check(len(st) == 1 and st[0]['piece'] == 'cwe_stile_vlandia' and abs(st[0]['x'] - 1013.0) < 0.6, 'a Vlandian stile where the footpath meets the fence')
check(len(gt) == 1 and gt[0]['piece'] in ('barn_fence_a', 'fence_a') and abs(gt[0]['x'] - 1033.5) >= rkp.HALF['track'],
      f'an open field gate beside the track, off its carriageway ({gt[0]["x"] - 1033.5 if gt else 0:+.1f} m)')
k2, g2, c2 = rkp.fence_gaps([('fence_empire_a', 13.0, 100.0, 0.0)], segs[:1], rows)
check(len(k2) == 0 and not g2, 'an Imperial fence: the gap alone (no stile row for the Empire)')

HM = r'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules/CalradiaWorldEngineHybrid'
g = os.path.join(HM, 'native_road_graph_cwe_naval_rm89vc16.tsv')
if os.path.exists(g):
    edges = rkp.read_graph(g)
    PW, CW = rkp.place(rows, edges, rkp.Ctx([], lambda x, y: 10.0, sea=0.0))
    by = {}
    for p in PW:
        by[(p['culture'], p['role'])] = by.get((p['culture'], p['role']), 0) + 1
    print('   vc16 graph:', len(edges), 'edges,', len(rkp.junctions(edges)), 'junctions;', len(PW), 'pieces:',
          ', '.join(f'{c}/{r} {n}' for (c, r), n in sorted(by.items())))
    check(len(PW) > 20, f'the vc16 graph takes a real kit ({len(PW)} pieces, no settlement or ground filter)')
    # p17c paved no gate (12-03): the graph's edges end at a settlement's edge node, 93-144 m from the gates; the reach must span it
    cx0 = cy0 = 0.0
    for line in open(os.path.join(HM, 'native_scene_map_cwe_naval_rm89vc16.txt'), encoding='utf-8'):
        k_, _, v_ = line.strip().partition('=')
        cx0 = float(v_) if k_ == 'cx0' else cx0
        cy0 = float(v_) if k_ == 'cy0' else cy0
    gts = {}
    for ln in open(os.path.join(HM, 'native_gates_cwe_naval_rm89vc16.tsv'), encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if len(f) > 3 and f[0].startswith('town_'):
            gts.setdefault(f[0], (float(f[2]) + cx0, float(f[3]) + cy0))
    ig = rkp.imperial_gates(list(gts.values()), edges)
    emp = {t for t, g in gts.items() if g in ig}
    check(emp == {'town_EW1', 'town_EW4'}, f'the vc16 window\'s Imperial towns\' gates paved, no other ({sorted(emp)})')
print('road_kit_place_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
