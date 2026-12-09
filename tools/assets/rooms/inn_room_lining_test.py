"""Checks of inn_room_lining.py (no game): run `python -I tools/assets/rooms/inn_room_lining_test.py`. Builds into a temporary folder and checks each room's
lining and floor: every vertex inside the house's inner box (so nothing pokes through the walls: the exterior stays as it is), the walls and ceiling facing into
the room, the floor at z 0 facing up, collision indices sound, and the files in RuntimeAssets the same as a fresh build (no stale lining)."""
import json
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import inn_room_lining as L  # noqa: E402

fails = []


def check(cond, what):
    if not cond:
        fails.append(what)


def tris(part):
    v, i = part['v'], part['i']
    for t in range(0, len(i), 3):
        yield [tuple(v[3 * i[t + k]:3 * i[t + k] + 3]) for k in range(3)]


def normal(tri):
    a, b, c = tri
    u = [b[k] - a[k] for k in range(3)]
    w = [c[k] - a[k] for k in range(3)]
    return (u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0])


rooms = L.read_table()
with tempfile.TemporaryDirectory() as tmp:
    written = L.build(rooms, out=tmp, log=lambda s: None)
    check(len(written) == 2 * len(L.SPEC), f'{len(written)} files written, {2 * len(L.SPEC)} wanted')
    for model, spec in L.SPEC.items():
        room = rooms[model]
        x0, y0, x1, y1 = room['inner']
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        lin = json.load(open(os.path.join(tmp, room['lining'] + '.json')))
        flo = json.load(open(os.path.join(tmp, room['floor'] + '.json')))
        for j in (lin, flo):
            check(set(j) >= {'name', 'footprint', 'parts', 'collision', 'anchors'}, f'{j.get("name")}: keys {sorted(j)}')
            for p in j['parts']:
                check(len(p['v']) % 3 == 0 and len(p['n']) == len(p['v']) and len(p['uv']) * 3 == len(p['v']) * 2, f'{j["name"]} {p["material"]}: array lengths')
                check(all(0 <= k < len(p['v']) // 3 for k in p['i']), f'{j["name"]} {p["material"]}: an index out of range')
                check(p['fallbacks'], f'{j["name"]} {p["material"]}: no fallbacks')
                for q in zip(p['v'][0::3], p['v'][1::3], p['v'][2::3]):
                    inside = x0 - 1e-3 <= q[0] <= x1 + 1e-3 and y0 - 1e-3 <= q[1] <= y1 + 1e-3
                    check(inside, f'{j["name"]} {p["material"]}: vertex {q} outside the inner box {room["inner"]}')
            c = j['collision']
            check(len(c['i']) > 0 and len(c['i']) % 3 == 0 and all(0 <= k < len(c['v']) // 3 for k in c['i']), f'{j["name"]}: collision indices')
        # the lining: z from the foot to the boards; the plaster walls and the boards face into the room
        zs = [z for p in lin['parts'] for z in p['v'][2::3]]
        check(min(zs) >= spec['foot'] - 1e-3 and max(zs) <= spec['boards'] + 1e-3, f'{model}: lining z {min(zs):.2f}..{max(zs):.2f}')
        for p in lin['parts']:
            if p['material'] not in (L.PLASTER[0], L.BOARDS[0]):
                continue
            for tri in tris(p):
                n = normal(tri)
                m = [sum(t[k] for t in tri) / 3 for k in range(3)]
                if p['material'] == L.BOARDS[0]:
                    check(n[2] < 0, f'{model}: a ceiling triangle faces up {n}')
                else:
                    to_mid = (cx - m[0]) * n[0] + (cy - m[1]) * n[1]
                    check(to_mid > 0, f'{model}: a wall triangle at {m} faces out {n}')
        head = spec['beam_under'] if spec['beam_under'] is not None else spec['boards']
        check(head == room['ceiling'], f'{model}: the lowest beam or ceiling ({head}) is not the table\'s ceiling column {room["ceiling"]}')
        # gate 7: the house's own model has nothing inside the room's space (between its floor's lowest and its ceiling), or it would show in the room
        ext = json.load(open(os.path.join(L.OUT, model + '.json')))
        inside = []
        for p in ext['parts']:
            for tri in tris(p):
                m = [sum(t[k] for t in tri) / 3 for k in range(3)]
                if x0 + 0.02 < m[0] < x1 - 0.02 and y0 + 0.02 < m[1] < y1 - 0.02 and room['floor_min'] + 0.01 < m[2] < room['ceiling'] - 0.02:
                    inside.append((p['material'], [round(c, 2) for c in m]))
        check(not inside, f'{model}: {len(inside)} triangles of the house\'s own model stand inside the room (first {inside[:3]})')
        # the floor: at z 0, its planks face up
        for p in flo['parts']:
            if p['material'] == L.FLOOR[0]:
                check(all(abs(z) < 1e-6 for z in p['v'][2::3]), f'{model}: floor planks off z 0')
                check(all(normal(t)[2] > 0 for t in tris(p)), f'{model}: a floor triangle faces down')
        # the shipped files are this build
        for name in (room['lining'], room['floor']):
            shipped = os.path.join(L.OUT, name + '.json')
            check(os.path.exists(shipped), f'{name}.json is not in RuntimeAssets (run inn_room_lining.py)')
            if os.path.exists(shipped):
                check(open(shipped, 'rb').read() == open(os.path.join(tmp, name + '.json'), 'rb').read(), f'{name}.json in RuntimeAssets is stale (run inn_room_lining.py)')

for f in fails:
    print('FAIL', f)
print(f'inn_room_lining_test: {"FAIL" if fails else "PASS"} ({len(fails)} problems)')
sys.exit(1 if fails else 0)
