"""Offline proof for --port-mouths v2 on a built world (read only): the ship test (oddity_gate.port_ship_ways) per sea port, then
for each failing one the least-cost path round its own props (native_props), roads (native_roads) and other settlements (their
discs, outer from native_settlements: an approximation of the builder's lock) -- its land length, deepest cut, and whether a carve
of it (bed sea - 5 m, HALF_W either side) joins at a ship's depth. River ports (R-50's list) are left out.

    python -I tools/world/port_mouths_check_v2.py <module dir> <scene> <cache dir>
"""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import oddity_gate as og        # noqa: E402
import port_mouths as pm        # noqa: E402
import ship_lanes               # noqa: E402
import ground_stats as gs       # noqa: E402

RIVER = {'town_EW1_port', 'town_EW6_port', 'town_A7_port', 'town_V3_port', 'town_N4_port'}
M, scene, cache = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(cache, exist_ok=True)
sea = float(gs.read_world(M, scene)['sea'])
H, hs = ship_lanes.heights(M, scene, cache, target=ship_lanes.PLAN_STEP)
H = np.asarray(H, np.float64)
st = {}
for line in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
    f = line.rstrip('\n').split('\t')
    if len(f) > 7 and not line.startswith('#'):
        try:
            st[f[0]] = (f[1], float(f[2]), float(f[3]), float(f[6]), float(f[7] or f[6]))
        except ValueError:
            pass
props = {}
for line in open(os.path.join(M, f'native_props_{scene}.tsv'), encoding='utf-8'):
    f = line.rstrip('\n').split('\t')
    if len(f) > 15:
        try:
            props.setdefault(f[15], []).append((float(f[2]), float(f[3])))
        except ValueError:
            pass
roads = []
for line in open(os.path.join(M, f'native_roads_{scene}.tsv'), encoding='utf-8'):
    for tok in line.split():
        try:
            a, b = tok.split(',')
            roads.append((float(a), float(b)))
        except ValueError:
            pass
roads = np.array(roads) if roads else np.zeros((0, 2))
ports = [(sid, v[1], v[2], v[3]) for sid, v in st.items() if v[0] == 'port' and sid not in RIVER]
ways = og.port_ship_ways(H, hs, ports, sea)
failing = [p for p in ports if ways.get(p[0]) is not None]
print(f'{scene}: sea {sea:.2f}; {len(ports)} sea ports; the ship test fails {len(failing)}: ' +
      ', '.join(f'{p[0]} (top {ways[p[0]][0]:+.2f} at ({ways[p[0]][1]:.0f},{ways[p[0]][2]:.0f}))' for p in failing))
openm = pm._open_deep(H, hs, sea)
for pid, x, y, r in failing:
    own_r = max(r, st[pid][4])
    others = [(v[1], v[2], max(v[3], v[4])) for sid, v in st.items() if sid != pid and math.hypot(v[1] - x, v[2] - y) < 2000]

    def fb(X, Y, W, pid=pid, x=x, y=y, own_r=own_r, others=others):
        held = np.zeros(W.shape, bool)
        for ox, oy, orr in others:
            held |= np.hypot(X - ox, Y - oy) <= orr
        return pm.forbid_mask(X, Y, W, sea, props=props.get(pid, []), held=held, roads=roads, port_xy=(x, y), port_r=own_r)
    res = pm.mouth_path(H, hs, sea, x, y, r, openm, fb)
    if isinstance(res, str):
        print(f'  {pid}: NOT DONE: {res}')
        continue
    G = H.copy()
    k = int(math.ceil(pm.HALF_W / hs))
    for i, j in res['cells']:
        G[max(0, i - k):i + k + 1, max(0, j - k):j + k + 1] = np.minimum(G[max(0, i - k):i + k + 1, max(0, j - k):j + k + 1], sea - 5.0)
    after = og.port_ship_ways(G, hs, [(pid, x, y, r)], sea).get(pid)
    print(f'  {pid}: path {len(res["cells"])} cells, {res["length"]:.0f} m of land, deepest cut {res["cut_max"]:.1f} m; carved: '
          f'{"JOINS at a ship's depth" if after is None else f"still tops at {after[0]:+.2f} m"}; from ({res["path"][0][0]:.0f},{res["path"][0][1]:.0f}) '
          f'to ({res["path"][-1][0]:.0f},{res["path"][-1][1]:.0f})')
