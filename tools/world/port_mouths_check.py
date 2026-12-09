"""Offline proof for --port-mouths on a built world (read only: nothing is written to the module): the oddity gate's B9 (every
port's berth water joins the open sea within B9_SILL_M of the sea) on the world's own heights, then port_mouths.carve on the
ports that fail it, then B9 again -- per port: the rise before and after, the mouth's length and deepest cut, or why none.

    python -I tools/world/port_mouths_check.py <module dir> <scene> <cache dir>
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import oddity_gate as og        # noqa: E402
import port_mouths as pm        # noqa: E402
import ship_lanes               # noqa: E402
import ground_stats as gs       # noqa: E402

M, scene, cache = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(cache, exist_ok=True)
sea = float(gs.read_world(M, scene)['sea'])
H, hs = ship_lanes.heights(M, scene, cache, target=ship_lanes.PLAN_STEP)
pts = og.settlement_points(M, scene)
radius = {}
for line in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
    f = line.rstrip('\n').split('\t')
    if len(f) > 6 and not line.startswith('#'):
        try:
            radius[f[0]] = float(f[6])
        except ValueError:
            pass
ports = [(sid, x, y, radius.get(sid, 130.0)) for sid, x, y, kind in pts if kind == 'port']
held = [(x, y, radius.get(sid, 150.0)) for sid, x, y, kind in pts if kind != 'port']
print(f'{scene}: sea {sea:.2f}, heights {H.shape[1]} x {H.shape[0]} at {hs:.2f} m, {len(ports)} ports')
before = og.port_outlets(H, hs, ports, sea)
failing = [p for p in ports if before.get(p[0]) in ('dry', None) or (isinstance(before.get(p[0]), (int, float)) and before[p[0]] > og.B9_SILL_M)]
print(f'B9 before: {len(ports) - len(failing)} of {len(ports)} ports join within +{og.B9_SILL_M:g} m; failing: ' +
      ', '.join(f'{p[0]} ({before.get(p[0])})' for p in failing))
rows = pm.carve(H, hs, sea, failing, held=held)
after = og.port_outlets(H, hs, ports, sea)
# (the coordinator's limits: roads and bridge decks on a channel's line, ship lanes near it -- said, not refused)
roads = []
rp = os.path.join(M, f'native_roads_{scene}.tsv')
for line in (open(rp, encoding='utf-8') if os.path.exists(rp) else ()):
    for tok in line.split():
        try:
            a, b = tok.split(',')
            roads.append((float(a), float(b)))
        except ValueError:
            pass
bridges = []
bp = os.path.join(M, f'native_bridges_{scene}.tsv')
for line in (open(bp, encoding='utf-8') if os.path.exists(bp) else ()):
    f = line.rstrip('\n').split('\t')
    if len(f) > 6 and not line.startswith('#'):
        try:
            bridges.append(tuple(float(v) for v in f[3:7]))
        except ValueError:
            pass
lanes = []
lp = os.path.join(M, f'native_ship_lanes_{scene}.tsv')
for line in (open(lp, encoding='utf-8') if os.path.exists(lp) else ()):
    f = line.rstrip('\n').split('\t')
    if f and f[0] == 'N' and len(f) > 3:
        lanes.append((float(f[2]), float(f[3])))


def seg_dist(px, py, sx, sy, tx, ty):
    vx, vy = tx - sx, ty - sy
    t = max(0.0, min(1.0, ((px - sx) * vx + (py - sy) * vy) / max(1e-6, vx * vx + vy * vy)))
    return ((px - sx - t * vx) ** 2 + (py - sy - t * vy) ** 2) ** 0.5


def seg_cross(a, b, c, d):
    def o(p, q, r):
        return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])
    return o(a, b, c) * o(a, b, d) < 0 and o(c, d, a) * o(c, d, b) < 0


widest = deepest = 0.0
for r in rows:
    extra = ''
    if 'line' in r:
        sx, sy, tx, ty = r['line']
        nr = sum(1 for x, y in roads if seg_dist(x, y, sx, sy, tx, ty) <= pm.HALF_W)
        nb = sum(1 for ax, ay, bx, by in bridges if seg_cross((sx, sy), (tx, ty), (ax, ay), (bx, by)))
        nl = sum(1 for x, y in lanes if seg_dist(x, y, sx, sy, tx, ty) <= 300.0)
        extra = f'; road points on its bed {nr}, bridge decks crossed {nb}, ship-lane nodes within 300 m {nl}'
    if r['ok'] and r['why'] == 'cut':
        widest, deepest = max(widest, r.get('width', 0.0)), max(deepest, r['cut_max'])
    print(f"  {r['id']}: before {before.get(r['id'])}, after {after.get(r['id'])}; mouth: {r['why']}"
          f" (length {r['length']:.0f} m, deepest cut {r['cut_max']:.1f} m, width {r.get('width', 0.0):.0f} m, {r['cells']} cells){extra}")
print(f'widest cut {widest:.0f} m, deepest {deepest:.1f} m. The field: a mouth joins its berths to the open sea under the sea level, '
      f'so field v2 classes them SEA (connected), not DRY -- to confirm in the field built over the world with the mouths.')
worse = [p[0] for p in ports if p not in failing and after.get(p[0]) != before.get(p[0])]
print(f'B9 after: {sum(1 for p in ports if isinstance(after.get(p[0]), (int, float)) and after[p[0]] <= og.B9_SILL_M)} of {len(ports)}; '
      f'other ports changed: {worse or "none"}')
