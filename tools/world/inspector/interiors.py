"""Interiors (R-135, the previewer learns the rooms; brief BRIEF_INTERIORS_PREVIEW.md step 1).

A room the game places inside a building is a stream pack (StreamPacks/<world>_interiors/<scene>.pack: the room's own pieces,
in the room's frame) placed by one row of interiors_in_buildings_<world>.tsv (settlement, location, x, y, z, yaw, scale, scene).
This module reads those rows, places each room's pieces in the window frame the rest of the inspector uses, and judges the room
against the building it sits in:

  python -I interiors.py <module> <world>        the rooms as placed, the released D021 row and the v3 candidate, judged

Rules (each a finding with its margin; tol TOL_M):
  I1  the room's walls and floor, at the building's height, stay inside the building's footprint (the convex hull of the building's
      own pieces within REACH_M of the door), by TOL_M or more: a stitched room that crosses out of its house at street level
      (D021, R-98 run A 20261116_030718) is a finding.

Not yet (the brief's step 1, next): windows against the outside windows, the door and the step line up, the cast's spots, the
navmesh at the door, the room's own pieces dropped and kept (the 'kept/dropped' list of the amendment). Their checks need the
room's door marker and window pieces, which the pack reader here does not yet name."""
import math
import os
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import kit  # noqa: E402

TOL_M = 0.05          # a room's vertex this far outside the building's footprint is a finding (I1)
REACH_M = 12.0        # the building's pieces: those whose origin lies this near the room's origin
WINDOW = (11396.0, 16280.0)   # vc11's window corner, map metres (the older tables are in map metres; the window's own are not)
TAB = chr(9)
# a house's own piece: the kinds.tsv building names with the word boundary dropped (european_city_house_c is a house; the
# boundary rule in kinds.tsv misses it), the settlement's own scene pieces only (kind town_V or village_V, not the room's)
import re  # noqa: E402
HOUSE = re.compile(r'house|hut|barn|shed|mill|tent|building|cottage|stable|storehouse|storage|granary', re.I)
# D021's released row (interiors_in_buildings_cwe_naval_rm89*.tsv, map metres) and the v3 candidate (..._extra_..., window metres)
REPLAY = [('D021 released', 15732.282, 20657.680, 90.622, 4.56582)]


def room_matrix(x, y, z, yaw, scale):
    """The room's placement: scale, then turn by yaw (radians, about z), then move to (x, y, z)."""
    c, s = math.cos(yaw), math.sin(yaw)
    M = np.eye(4)
    M[:3, :3] = scale * np.array([[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]])
    M[:3, 3] = [x, y, z]
    return M


def read_rooms(path):
    """Rows of one interiors_in_buildings table: dict(settlement, location, x, y, z, yaw, scale, scene)."""
    out = []
    if not os.path.exists(path):
        return out
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = l.split(TAB)
        out.append(dict(settlement=f[0], location=f[1], x=float(f[2]), y=float(f[3]), z=float(f[4]), yaw=float(f[5]),
                        scale=float(f[6]), scene=f[7].strip()))
    return out


def rooms(M, world, extra=True, off=None):
    """The rooms the game places in this world, as the builder's tables give them: the world's own rows, then (with extra=True,
    the profile's interiors_extra_rows) the extra file's rows where the world's table has no row for that settlement and
    location. Rows in off (settlement, location) pairs (tools/world/rooms_off.tsv) are left out: they are pockets."""
    own = read_rooms(os.path.join(M, f'interiors_in_buildings_{world}.tsv'))
    have = {(r['settlement'], r['location']) for r in own}
    rows = list(own)
    if extra:
        for r in read_rooms(os.path.join(M, f'interiors_in_buildings_extra_{world}.tsv')):
            if (r['settlement'], r['location']) not in have:
                rows.append(r)
    off = set(off or ())
    return [r for r in rows if (r['settlement'], r['location']) not in off]


def read_pack(path):
    """The records of a stream pack: (name, the record's XML root)."""
    data = open(path, 'rb').read()
    out, i = [], 0
    while i < len(data):
        j = data.index(b'\n', i)
        name = data[i:j].decode('latin1')
        i = j + 1
        j = data.index(b'\n', i)
        nb = int(data[i:j])
        i = j + 1
        try:
            out.append((name, ET.fromstring(data[i:i + nb])))
        except ET.ParseError:
            pass
        i += nb
    return out


class _Pack(kit.World):
    """The kit's resolver for one room's pieces: the same entity walk (prefabs, transforms, meta meshes), with every floor kept (the
    shell's levels are a runtime choice; a room's walls are all its pieces)."""

    def __init__(self, M, world):
        self.M, self.scene, self.overlay = M, world, None
        self.inst, self.markers = [], []
        self.ledger = kit.Ledger()
        self.levels, self.mode = {}, None

    def _on(self, e, owner, mode='civilian'):
        return True


def room_pieces(M, world, scene, placement):
    """The room's meta-mesh instances in the window frame: dict(shape=(meta, None), M=4x4, name=...), placed by the room matrix."""
    path = os.path.join(M, 'StreamPacks', f'{world}_interiors', f'{scene}.pack')
    if not os.path.exists(path):
        return None
    w = _Pack(M, world)
    for name, root in read_pack(path):
        es = root.find('entities')
        for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
            w._entity(e, placement, f'room:{scene}', f'{name}/{k}', scene, 'interior')
    return w.inst


def room_vertices(M, lib, insts):
    """World vertices (n, 3) of the instances' meta meshes (the library's triangles, each in its own frame, then the instance)."""
    pts = []
    for it in insts:
        T = lib.shape(it['shape'][0])
        if len(T) == 0:
            continue
        V = T.reshape(-1, 3)
        pts.append(V @ it['M'][:3, :3].T + it['M'][:3, 3])
    return np.concatenate(pts) if pts else np.zeros((0, 3))


def hull2(P):
    """Convex hull (counter-clockwise) of 2-D points, monotone chain."""
    P = sorted({(round(float(x), 6), round(float(y), 6)) for x, y in P})
    if len(P) < 3:
        return P

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, up = [], []
    for p in P:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0:
            lo.pop()
        lo.append(p)
    for p in reversed(P):
        while len(up) >= 2 and cross(up[-2], up[-1], p) <= 0:
            up.pop()
        up.append(p)
    return lo[:-1] + up[:-1]


def outside_by(hull, P):
    """How far (m) each 2-D point lies outside a counter-clockwise convex hull (0 inside)."""
    if len(hull) < 3 or len(P) == 0:
        return np.zeros(len(P))
    H = np.asarray(hull)
    E = np.roll(H, -1, axis=0) - H
    n = np.stack([E[:, 1], -E[:, 0]], 1)          # outward normals of a ccw hull
    n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
    d = np.einsum('pkj,kj->pk', np.asarray(P)[:, None, :] - H[None, :, :], n)
    return np.maximum(d.max(axis=1), 0.0)


KEEP = re.compile(r'keep|castle|tower|gate|wall', re.I)   # a castle's shell, for the halls and dungeons (their shell is the keep)
LINK_M = 3.0          # pieces this close (origins) are one building
MARGIN_M = 1.0        # the room's door may lie this far outside its house's footprint and still be the house's door


def clusters(W, lib, at, reach, pattern):
    """The settlement's building clusters within reach of at: pieces whose names match pattern, linked when their origins are
    within LINK_M. Each: dict(hull, top, pieces, contains, gap): contains = at lies in its footprint (MARGIN_M), gap = how far
    outside it is otherwise."""
    sel = [k for k in range(len(W.M)) if np.hypot(*(W.M[k][:2, 3] - at[:2])) <= reach
           and pattern.search(str(W.rows[k][5]))]
    if not sel:
        return []
    O = np.array([W.M[k][:2, 3] for k in sel])
    par = list(range(len(sel)))

    def find(i):
        while par[i] != i:
            par[i] = par[par[i]]
            i = par[i]
        return i
    for i in range(len(sel)):
        d = np.hypot(*(O - O[i]).T)
        for j in np.nonzero(d <= LINK_M)[0]:
            par[find(i)] = find(int(j))
    groups = {}
    for i in range(len(sel)):
        groups.setdefault(find(i), []).append(sel[i])
    out = []
    for g in groups.values():
        pts, tops = [], []
        for k in g:
            T = lib.shape(W.shapes[int(W.shape[k])][0].replace('rt:', '', 1))
            if len(T) == 0:
                continue
            V = T.reshape(-1, 3) @ W.M[k][:, :3].T + W.M[k][:, 3]
            pts.append(V[:, :2])
            tops.append(V[:, 2].max())
        if not pts:
            continue
        hull = hull2(np.concatenate(pts))
        gap = float(outside_by(hull, np.asarray([at[:2]]))[0]) if len(hull) >= 3 else float('inf')
        out.append(dict(hull=hull, top=float(max(tops)), pieces=len(g), gap=gap, contains=gap <= MARGIN_M))
    return out


def own_building(W, lib, at, location):
    """The building a room belongs to: the house whose footprint holds the room's door (MARGIN_M), for a house room; the keep for a
    hall or a dungeon. None when no shell holds the door; the reason is returned with it."""
    if location in ('lordshall', 'prison'):
        cs = clusters(W, lib, at, 40.0, KEEP)
        why = 'no keep holds the room'
    else:
        cs = clusters(W, lib, at, REACH_M, HOUSE)
        why = 'no house holds the room\'s door'
    holding = [c for c in cs if c['contains']]
    if not holding:
        nearest = min((c['gap'] for c in cs), default=float('inf'))
        return None, f"{why} (nearest shell {nearest:.1f} m off)"
    return min(holding, key=lambda c: abs(_area(c['hull']))), ''


def _area(h):
    H = np.asarray(h)
    return 0.5 * float(np.sum(H[:, 0] * np.roll(H[:, 1], -1) - np.roll(H[:, 0], -1) * H[:, 1]))


def building_footprint(W, lib, at, reach=REACH_M):
    """The convex footprint (2-D ccw hull) and the top height of the building instances whose origin lies within reach of at."""
    sel = []
    for k in range(len(W.M)):
        o = W.M[k][:2, 3]
        if np.hypot(*(o - at[:2])) <= reach and (W.rows[k][4] == 'building' or HOUSE.search(str(W.rows[k][5]))):
            sel.append(k)
    pts, tops = [], []
    for k in sel:
        T = lib.shape(W.shapes[int(W.shape[k])][0].replace('rt:', '', 1))
        if len(T) == 0:
            continue
        V = T.reshape(-1, 3) @ W.M[k][:, :3].T + W.M[k][:, 3]
        pts.append(V[:, :2])
        tops.append(V[:, 2].max())
    if not pts:
        return [], None
    P = np.concatenate(pts)
    return hull2(P), float(max(tops))


def judge_i1(M, lib, W, world, row, tol=TOL_M):
    """I1 for one room: the room's vertices below its own building's top that lie outside its footprint by tol or more."""
    at = np.array([row['x'], row['y'], row['z']])
    placement = room_matrix(row['x'], row['y'], row['z'], row['yaw'], row['scale'])
    insts = room_pieces(M, world, row['scene'], placement)
    if insts is None:
        return dict(room=row['settlement'] + ' ' + row['location'], verdict='unjudged', why=f"no pack for {row['scene']}")
    V = room_vertices(M, lib, insts)
    b, why = own_building(W, lib, at, row['location'])
    if b is None:
        return dict(room=row['settlement'] + ' ' + row['location'], verdict='unjudged', why=why)
    hull, top = b['hull'], b['top']
    low = V[V[:, 2] <= top]
    d = outside_by(hull, low[:, :2])
    worst = float(d.max()) if len(d) else 0.0
    n_out = int((d >= tol).sum())
    return dict(room=row['settlement'] + ' ' + row['location'], pieces=len(insts), vertices=len(V), below_top=len(low),
                outside=n_out, worst_m=round(worst, 3), verdict='finding' if n_out else 'ok')


def main():
    import wi
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    M, world = sys.argv[1], sys.argv[2]
    W = wi.Loaded(world, flora=False)
    lib = kit.Library()
    rows = rooms(M, world, extra=True)
    print(f'{len(rows)} rooms as the tables place them')
    for r in rows:
        print(' ', r['settlement'], r['location'], r['scene'], round(r['x'], 2), round(r['y'], 2))
    for r in rows:
        print(judge_i1(M, lib, W, world, r))
    # the replay (D021): the row the released build placed (map metres in its table, rm89 files) and the v3 candidate, in window metres
    for name, x, y, z, yaw in REPLAY:
        row = dict(settlement='town_V1', location='tavern', x=x - WINDOW[0], y=y - WINDOW[1], z=z, yaw=yaw, scale=1.0,
                   scene='vlandia_tavern_interior_a')
        print('replay', name, judge_i1(M, lib, W, world, row))


if __name__ == '__main__':
    main()
