"""inn_rooms (R-88, tools/design/ROADSIDE_INNS.md "Rooms inside the valley's inns"): the inside of our own inn assets, as runtime assets in the JSON form
CustomAssets.cs reads (parts: material, fallbacks, v, n, uv, i; collision: v, i; footprint; anchors).

Our inn models are drawn from outside only (their walls and roof face out), so a room needs its own inside: walls facing in, timber studs on them, a
ceiling with tie-beams, a chimney breast round any stack, and a plank floor. Two assets per room, both in the house's own frame:
  cwe_room_<model>        the walls, studs, beams, ceiling and chimney breast, with collision facing in (the camera and missiles stay inside);
                          placed at the house's frame (its base), the walls reaching from below any floor up to the ceiling boards;
  cwe_room_<model>_floor  the plank floor and its collision, at local z 0; placed at the floor's height (InnRoomRules.FloorRise).
The inner box and blocks come from ModuleData/cwe_inn_rooms.tsv (its house and block rows); the rest is per model below.

    python -I tools/assets/rooms/inn_room_lining.py            (writes CalradiaWorldEngine/RuntimeAssets/cwe_room_*.json)
    python -I tools/assets/rooms/inn_room_lining_test.py       (the checks)
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
TABLE = os.path.join(REPO, 'CalradiaWorldEngine', 'ModuleData', 'cwe_inn_rooms.tsv')
OUT = os.path.join(REPO, 'CalradiaWorldEngine', 'RuntimeAssets')

# Native materials (each with fallbacks, as our other runtime assets): whitewashed plaster between timber, plank floors and boards, a stone stack.
PLASTER = ('stucco_9', ['interior_wood_a', 'plank_b2'])
TIMBER = ('interior_wood_a', ['plank_c', 'plank_b2'])
FLOOR = ('plank_c', ['plank_b2', 'interior_wood_a'])
BOARDS = ('plank_b2', ['plank_c', 'interior_wood_a'])
STONE = ('stone_wall_2a_noparallax', ['stone_wall_new_b', 'stucco_9'])

# Per model: the walls' foot (below any floor: the ground can rise 1.7 m inside, and the floor stands on it), the ceiling boards' height, the tie-beams
# (their underside is the table's ceiling column: the headroom limit) and the studs' spacing.
SPEC = {
    # the coaching inn's own model already has the ground floor's inside (survey.py): stone walls with inner faces, the plaster ceiling at 3.40, door and
    # windows closed by timber panels. Its room gets only collision on those faces (the camera stays in; the model's own collision is the house's outer box),
    # a stone breast round the chimney column its collision has inside, and the floor.
    'cwe_inn_vlandia': dict(foot=-0.5, boards=3.4, shown=False, beam_under=None, beam=None, beams_along='x', beam_at=(), stud_every=None),
    # the alehouse's model is drawn from outside only: walls, studs, a wall plate, loft boards at 3.15 and three beams whose underside (3.0) is the headroom
    'cwe_alehouse_vlandia': dict(foot=-0.5, boards=3.15, shown=True, beam_under=3.0, beam=(0.18, 0.15), beams_along='x', beam_at=(-1.9, 0.0, 1.9), stud_every=1.6),
}
UVS = 0.5   # uv units a metre (our other assets' scale)


def read_table(path=TABLE):
    rooms = {}
    for line in open(path, encoding='utf-8'):
        line = line.rstrip('\n')
        if not line or line.startswith('#'):
            continue
        f = line.split('\t')
        if f[0] == 'house':
            rooms[f[1]] = dict(model=f[1], inner=tuple(float(v) for v in f[2:6]), ceiling=float(f[6]), lining=f[7], floor=f[8], blocks=[],
                               floor_min=float(f[9]) if len(f) > 9 and f[9] else 0.05)
        elif f[0] == 'block':
            rooms[f[1]]['blocks'].append((tuple(float(v) for v in f[2:6]), f[6] if len(f) > 6 else ''))
    return rooms


class Mesh:
    """Triangles by material, each quad given by its corners in counter-clockwise order seen from the side it faces (our assets' winding: the right-hand
    cross of the first two edges is the normal)."""

    def __init__(self):
        self.parts = {}     # material -> dict(v, n, uv, i)
        self.coll_v, self.coll_i = [], []

    def quad(self, mat, corners, uv_axes, collide=False):
        p = self.parts.setdefault(mat[0], dict(material=mat[0], fallbacks=mat[1], v=[], n=[], uv=[], i=[]))
        a, b, c = corners[0], corners[1], corners[2]
        u = [b[k] - a[k] for k in range(3)]
        w = [c[k] - a[k] for k in range(3)]
        n = [u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0]]
        L = math.sqrt(sum(t * t for t in n)) or 1.0
        n = [round(t / L, 4) for t in n]
        base = len(p['v']) // 3
        for q in corners:
            p['v'] += [round(t, 4) for t in q]
            p['n'] += n
            p['uv'] += [round(q[uv_axes[0]] * UVS, 4), round(q[uv_axes[1]] * UVS, 4)]
        p['i'] += [base, base + 1, base + 2, base, base + 2, base + 3]
        if collide:
            cb = len(self.coll_v) // 3
            for q in corners:
                self.coll_v += [round(t, 4) for t in q]
            self.coll_i += [cb, cb + 1, cb + 2, cb, cb + 2, cb + 3]

    def collide_quad(self, corners):
        cb = len(self.coll_v) // 3
        for q in corners:
            self.coll_v += [round(t, 4) for t in q]
        self.coll_i += [cb, cb + 1, cb + 2, cb, cb + 2, cb + 3]

    def box(self, mat, x0, y0, z0, x1, y1, z1, collide=False, skip=()):
        """A solid box seen from outside (its faces face out): -x +x -y +y -z +z, any named in skip left out."""
        faces = {
            '-x': [(x0, y1, z0), (x0, y0, z0), (x0, y0, z1), (x0, y1, z1)],
            '+x': [(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)],
            '-y': [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)],
            '+y': [(x1, y1, z0), (x0, y1, z0), (x0, y1, z1), (x1, y1, z1)],
            '-z': [(x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0)],
            '+z': [(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)],
        }
        axes = {'-x': (1, 2), '+x': (1, 2), '-y': (0, 2), '+y': (0, 2), '-z': (0, 1), '+z': (0, 1)}
        for k, c in faces.items():
            if k not in skip:
                self.quad(mat, c, axes[k], collide)

    def json(self, name, footprint, height):
        return dict(name=name, height=height, footprint=[list(p) for p in footprint], parts=list(self.parts.values()),
                    collision=dict(v=self.coll_v, i=self.coll_i), anchors=[])


def lining(room, spec):
    x0, y0, x1, y1 = room['inner']
    zf, zc = spec['foot'], spec['boards']
    m = Mesh()
    if not spec['shown']:
        # collision only on the model's own inner faces: the walls, facing in, and the ceiling, facing down
        for c in ([(x1, y0, zf), (x0, y0, zf), (x0, y0, zc), (x1, y0, zc)], [(x0, y1, zf), (x1, y1, zf), (x1, y1, zc), (x0, y1, zc)],
                  [(x0, y0, zf), (x0, y1, zf), (x0, y1, zc), (x0, y0, zc)], [(x1, y1, zf), (x1, y0, zf), (x1, y0, zc), (x1, y1, zc)],
                  [(x0, y0, zc), (x0, y1, zc), (x1, y1, zc), (x1, y0, zc)]):
            m.collide_quad(c)
        for (bx0, by0, bx1, by1), note in room['blocks']:
            m.box(STONE, bx0, by0, zf, bx1, by1, zc, collide=True, skip=('-z', '+z'))
        return m
    # the four walls, facing in (counter-clockwise seen from inside the room)
    m.quad(PLASTER, [(x1, y0, zf), (x0, y0, zf), (x0, y0, zc), (x1, y0, zc)], (0, 2), True)   # front, faces +y
    m.quad(PLASTER, [(x0, y1, zf), (x1, y1, zf), (x1, y1, zc), (x0, y1, zc)], (0, 2), True)   # back, faces -y
    m.quad(PLASTER, [(x0, y0, zf), (x0, y1, zf), (x0, y1, zc), (x0, y0, zc)], (1, 2), True)   # west, faces +x
    m.quad(PLASTER, [(x1, y1, zf), (x1, y0, zf), (x1, y0, zc), (x1, y1, zc)], (1, 2), True)   # east, faces -x
    # the ceiling boards, facing down
    m.quad(BOARDS, [(x0, y0, zc), (x0, y1, zc), (x1, y1, zc), (x1, y0, zc)], (0, 1), True)
    # timber studs on the walls (5 cm proud, 18 cm wide), a sill beam at the floor's highest reach and a wall plate under the boards
    t, w = 0.05, 0.09
    n = max(1, int((x1 - x0) / spec['stud_every']))
    for k in range(1, n):
        x = x0 + (x1 - x0) * k / n
        m.box(TIMBER, x - w, y0, zf, x + w, y0 + t, zc, skip=('-y', '-z', '+z'))
        m.box(TIMBER, x - w, y1 - t, zf, x + w, y1, zc, skip=('+y', '-z', '+z'))
    n = max(1, int((y1 - y0) / spec['stud_every']))
    for k in range(1, n):
        y = y0 + (y1 - y0) * k / n
        m.box(TIMBER, x0, y - w, zf, x0 + t, y + w, zc, skip=('-x', '-z', '+z'))
        m.box(TIMBER, x1 - t, y - w, zf, x1, y + w, zc, skip=('+x', '-z', '+z'))
    plate = zc - 0.25
    m.box(TIMBER, x0, y0, plate, x1, y0 + 0.1, zc, skip=('-y', '+z'))
    m.box(TIMBER, x0, y1 - 0.1, plate, x1, y1, zc, skip=('+y', '+z'))
    m.box(TIMBER, x0, y0, plate, x0 + 0.1, y1, zc, skip=('-x', '+z'))
    m.box(TIMBER, x1 - 0.1, y0, plate, x1, y1, zc, skip=('+x', '+z'))
    # tie-beams across the room, their underside at the headroom limit
    bw, bh = spec['beam']
    for at in spec['beam_at']:
        if spec['beams_along'] == 'x':
            m.box(TIMBER, at - bw / 2, y0, spec['beam_under'], at + bw / 2, y1, spec['beam_under'] + bh, collide=True, skip=('-y', '+y'))
        else:
            m.box(TIMBER, x0, at - bw / 2, spec['beam_under'], x1, at + bw / 2, spec['beam_under'] + bh, collide=True, skip=('-x', '+x'))
    # a chimney breast round each block, its faces out into the room (stone)
    for (bx0, by0, bx1, by1), note in room['blocks']:
        m.box(STONE, bx0, by0, zf, bx1, by1, zc, collide=True, skip=('-z', '+z'))
    return m


def floor(room):
    x0, y0, x1, y1 = room['inner']
    m = Mesh()
    m.quad(FLOOR, [(x0, y0, 0.0), (x1, y0, 0.0), (x1, y1, 0.0), (x0, y1, 0.0)], (0, 1), True)   # faces +z
    # a skirting board along the walls hides the seam where the floor meets the plaster
    for b in ((x0, y0, x1, y0 + 0.04), (x0, y1 - 0.04, x1, y1), (x0, y0, x0 + 0.04, y1), (x1 - 0.04, y0, x1, y1)):
        m.box(TIMBER, b[0], b[1], 0.0, b[2], b[3], 0.15, skip=('-z',))
    return m


def build(rooms=None, out=OUT, log=print):
    rooms = rooms or read_table()
    written = []
    for model, spec in SPEC.items():
        room = rooms[model]
        x0, y0, x1, y1 = room['inner']
        fp = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
        for name, mesh, height in ((room['lining'], lining(room, spec), spec['boards']), (room['floor'], floor(room), 0.15)):
            j = mesh.json(name, fp, height)
            path = os.path.join(out, name + '.json')
            with open(path, 'w', encoding='utf-8', newline='\n') as fh:
                json.dump(j, fh, separators=(',', ':'))
            tris = sum(len(p['i']) // 3 for p in j['parts'])
            log(f'{name}: {tris} triangles in {len(j["parts"])} parts, collision {len(j["collision"]["i"]) // 3} triangles -> {os.path.relpath(path, REPO)}')
            written.append(path)
    return written


if __name__ == '__main__':
    build()
