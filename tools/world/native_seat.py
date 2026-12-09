"""--native-seat (S5 seating plan, roadmap/S5_SEATING_PLAN.md and the Relay's 11-28 decisions; default off): every native settlement
building is brought its ground, judged against the world's FINAL ground -- the fine heights just written (terrain_fine_<scene>,
what the game draws), not the scene's own ground the bake's float pass reads. Nothing is moved, removed or resized.

Per settlement (not hideouts: their camps sit on their own cliffs), per whole building inside its own ground (house, hut, barn,
shed, mill, tent, stable, storehouse, granary; not walls, keeps, roofs, platforms, interiors; not fences or sacks):
- floating: its base more than FLOAT m over the highest drawn ground under its body (a 5 m disc), with no structural part of its
  settlement (any depth of the scene's tree: a keep's walls and roofs count) whose origin lies 0.5-12 m under its base within 6 m;
- LOW (lift up to LIFT_MAX m): seated on a hillock. A pad PAD m round it at its base less 0.1 m, then the ground eases down its lift
  on a cosine profile whose steepest part is GENTLE deg in open ground, steepening toward STEEP only on a bearing where an authored
  street (the settlement's navmesh, + STREET_TOL m), a door (0) or a neighbour's body lies within the gentle run; the run stretched
  along the local contour and varied by a low-frequency noise seeded by the building's position (deterministic); past the run the
  rise keeps falling at the bearing's grade and fades out over half a run more. The raise anywhere is at most the lift + 1 m over
  the drawn ground (where the land falls away the skirt follows it), never over a street + STREET_TOL or a door, except under the
  building's own body. Where a street or door stops the grade, the drop that is left is a rock step (counted; the painter's own
  slope rock paints it);
- TALL (lift over LIFT_MAX): listed, not touched (the tall clusters wait for their own rule: --native-seat-tall);
- the fine nodes are rewritten in place, the coarse heights raised to match (the caller re-encodes the terrain nodes), and the
  census goes to native_seat_<scene>.tsv. oddity_gate B11 (--footprints) is the judge.
--native-seat-spur (case 2 of the plan): the buildings past their own ground get a lobe of their settlement's own native ground,
  up or down (spur); its rows join the same census (spur_cut / spur_raise; max_raise_m is the deepest cut or highest raise, the
  last column the steepest changed sample in degrees). The inspector's S2 (buried) and S1 (floating) judge it."""
import math
import os
import re
import xml.etree.ElementTree as ET

import numpy as np

FLOAT, LIFT_MAX, PAD, BODY = 1.0, 8.0, 7.0, 5.0
GENTLE, STEEP, NB = 14.0, 32.0, 72
STREET_TOL, AUTH = 0.3, 150.0
WHOLE = re.compile(r'(?<![a-z])(house|houses|hut|barn|shed|mill|tent|building|cottage|stable|storehouse|storage|granary)(?![a-z])', re.I)
NOT_WHOLE = re.compile(r'wall|keep|tower|roof|corner|part|interior|door|window|stair|platform|grandstand|gate|arena|fence|sack|'
                       r'bridge|^sp_|spawn|icon', re.I)
STRUCT = re.compile(r'wall|tower|keep|gate|house|castle|roof|floor|platform|stair|corner|battlement|rampart|arena|deck|pier|'
                    r'building|terrace|retaining', re.I)
STRUCT_NOT = re.compile(r'banner|flag|torch|ladder|rope|decal|sound|light|_occ|barrier|volume|^sp_', re.I)
DOOR = re.compile(r'door|passage', re.I)
# The neighbour guard (vc12 plan gate, 11-29: the spur moved ground under 469 town pieces, the hillocks buried their neighbours):
# a building's change may not move the ground by over GUARD_TOL m within GUARD_BIG m of any other building or structure, nor
# within GUARD_SMALL m of any other piece (a prop, a spawn spot, an animation point), of any settlement, at any depth of its tree
# -- outside the target's own GUARD_FREE m. A seat blocked on its gentle rise tries the steep one; still blocked, it is left
# as it is (census 'blocked' / 'spur_blocked'). The backdrop's fake houses (FAKE) are never seated (dressing for far views).
GUARD_TOL, GUARD_BIG, GUARD_SMALL, GUARD_FREE = 0.1, 8.0, 2.5, BODY + 1.0
SEA_CLEAR = 1.0          # a spur's cut never takes the ground under the sea + this (or under ours where ours is lower)
FAKE = re.compile(r'fake', re.I)


def is_building(key):
    return bool(WHOLE.search(key)) and not NOT_WHOLE.search(key)


# ------------------------------------------------------------------------------------------------------------ the fine grid

class Fine:
    """The written fine heights (terrain_fine_<scene>, x-major u16 nodes, map metres), read and written by windows."""

    def __init__(self, M, scene):
        self.dir = os.path.join(M, f'terrain_fine_{scene}')
        meta = dict(l.split(' ', 1) for l in open(os.path.join(self.dir, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
        self.V, self.quad, self.node = int(meta['V']), float(meta['quad']), float(meta['node_size'])
        self.nodes, self.hmin, self.hmax = int(meta['nodes']), float(meta['hmin']), float(meta['hmax'])
        self.ox, self.oy = (float(v) for v in meta['origin'].split())
        self._n = {}

    def _node(self, nx, ny):
        k = (nx, ny)
        if k not in self._n:
            p = os.path.join(self.dir, f'{nx}_{ny}.u16')
            self._n[k] = np.memmap(p, dtype='<u2', mode='r+', shape=(self.V, self.V)) if os.path.exists(p) else None
        return self._n[k]

    def window(self, x0, y0, x1, y1):
        """(heights [rows y, cols x] as float64, nan where no node; the sample grid's map x, y of [0, 0]; step)."""
        q = self.quad
        i0, i1 = int(math.floor((x0 - self.ox) / q)), int(math.ceil((x1 - self.ox) / q))
        j0, j1 = int(math.floor((y0 - self.oy) / q)), int(math.ceil((y1 - self.oy) / q))
        out = np.full((j1 - j0 + 1, i1 - i0 + 1), np.nan)
        per = self.V - 1
        for nx in range(max(0, i0 // per), min(self.nodes - 1, i1 // per) + 1):
            for ny in range(max(0, j0 // per), min(self.nodes - 1, j1 // per) + 1):
                a = self._node(nx, ny)
                if a is None:
                    continue
                gi0, gi1 = max(i0, nx * per), min(i1, nx * per + per)
                gj0, gj1 = max(j0, ny * per), min(j1, ny * per + per)
                blk = np.asarray(a[gi0 - nx * per:gi1 - nx * per + 1, gj0 - ny * per:gj1 - ny * per + 1], dtype=np.float64)
                out[gj0 - j0:gj1 - j0 + 1, gi0 - i0:gi1 - i0 + 1] = (self.hmin + blk / 65535.0 * (self.hmax - self.hmin)).T
        return out, (self.ox + i0 * q, self.oy + j0 * q), q, (i0, j0)

    def close(self):
        for k in list(self._n):
            a = self._n.pop(k)
            if a is not None:
                a.flush()
                del a

    def write_window(self, h, ij0, changed):
        """Write the window's changed samples back (every node holding them; shared node edges written in both)."""
        i0, j0 = ij0
        per = self.V - 1
        q16 = np.clip(np.round((np.nan_to_num(h, nan=self.hmin) - self.hmin) / (self.hmax - self.hmin) * 65535), 0, 65535).astype(np.uint16)
        touched = set()
        for r, c in zip(*np.nonzero(changed)):
            gi, gj = i0 + c, j0 + r
            for nx, li in {divmod(gi, per), (gi // per - 1, per)} if gi % per == 0 else {divmod(gi, per)}:
                for ny, lj in {divmod(gj, per), (gj // per - 1, per)} if gj % per == 0 else {divmod(gj, per)}:
                    if 0 <= nx < self.nodes and 0 <= ny < self.nodes:
                        a = self._node(nx, ny)
                        if a is not None:
                            a[li, lj] = q16[r, c]
                            touched.add((nx, ny))
        for k in touched:
            self._n[k].flush()
        return touched


# ------------------------------------------------------------------------------------------------------------ the hillock

def hillock(x, y, target, L, X, Y, g0, constraint, step):
    """The surface a building's rise lays over the drawn ground g0 (window arrays X, Y map metres)."""
    d = np.hypot(X - x, Y - y)
    ang = np.arctan2(Y - y, X - x)
    n0, n1 = g0.shape
    i0, j0 = int(round((y - Y[0, 0]) / step)), int(round((x - X[0, 0]) / step))
    k = max(1, int(round(10.0 / step)))
    ok = 0 <= i0 < n0 and 0 <= j0 < n1
    gx = (g0[i0, min(j0 + k, n1 - 1)] - g0[i0, max(j0 - k, 0)]) / (2 * k * step) if ok else 0.0
    gy = (g0[min(i0 + k, n0 - 1), j0] - g0[max(i0 - k, 0), j0]) / (2 * k * step) if ok else 0.0
    contour = math.atan2(gx if gx == gx else 0.0, -(gy if gy == gy else 0.0))
    h = (int(abs(x) * 73856093) ^ int(abs(y) * 19349663)) & 0xFFFF
    a1, a2 = (h % 628) / 100.0, ((h // 7) % 628) / 100.0
    run_g = (math.pi / 2) * L / math.tan(math.radians(GENTLE))
    run_s = (math.pi / 2) * L / math.tan(math.radians(STEEP))
    th = np.linspace(-math.pi, math.pi, NB, endpoint=False)
    run, tail = np.empty(NB), np.full(NB, math.tan(math.radians(GENTLE)))
    for b, t in enumerate(th):
        want = run_g * (1.0 + 0.35 * math.cos(t - contour) ** 2) * (1.0 + 0.18 * (math.sin(2 * t + a1) * 0.6 + math.sin(3 * t + a2) * 0.4))
        rc = float('inf')
        for r in np.arange(PAD, PAD + want + (L + 1.0) / math.tan(math.radians(GENTLE)) + 2.0, step):
            ii, jj = int(round(i0 + r * math.sin(t) / step)), int(round(j0 + r * math.cos(t) / step))
            if not (0 <= ii < n0 and 0 <= jj < n1):
                break
            if constraint[ii, jj]:
                rc = r - PAD
                break
        run[b] = max(min(want, rc - 1.0), run_s)
        if rc < float('inf'):
            tail[b] = math.tan(math.radians(STEEP))

    def circ(a, w=3):
        return np.mean([np.roll(a, s) for s in range(-w, w + 1)], axis=0)
    run, tail = circ(run), circ(tail)
    f = (ang + math.pi) / (2 * math.pi) * NB
    b0 = np.floor(f).astype(int) % NB
    b1 = (b0 + 1) % NB
    u = f - np.floor(f)
    R = run[b0] * (1 - u) + run[b1] * u
    T = tail[b0] * (1 - u) + tail[b1] * u
    t_ = np.clip((d - PAD) / R, 0.0, 1.0)
    hill = target - L * (1.0 - 0.5 * (1.0 + np.cos(math.pi * t_))) - np.maximum(d - PAD - R, 0.0) * T
    s = np.clip((d - PAD - R) / (0.5 * R), 0.0, 1.0)
    w = 1.0 - s * s * (3 - 2 * s)
    return np.where(np.isnan(g0), g0, g0 + np.maximum(hill - np.nan_to_num(g0, nan=-1e9), 0.0) * w), d


def raster_tris(tris, X, Y):
    """Lowest triangle height per window sample (inf: none); tris [n, 3, 3] map metres."""
    z = np.full(X.shape, np.inf)
    if not len(tris):
        return z
    x0, y0, s = X[0, 0], Y[0, 0], X[0, 1] - X[0, 0]
    n0, n1 = X.shape
    for a, b, c in tris:
        j0, j1 = max(0, int((min(a[0], b[0], c[0]) - x0) / s)), min(n1 - 1, int((max(a[0], b[0], c[0]) - x0) / s) + 1)
        i0, i1 = max(0, int((min(a[1], b[1], c[1]) - y0) / s)), min(n0 - 1, int((max(a[1], b[1], c[1]) - y0) / s) + 1)
        if j1 < j0 or i1 < i0:
            continue
        xx, yy = X[i0:i1 + 1, j0:j1 + 1], Y[i0:i1 + 1, j0:j1 + 1]
        dd = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if abs(dd) < 1e-9:
            continue
        l1 = ((b[1] - c[1]) * (xx - c[0]) + (c[0] - b[0]) * (yy - c[1])) / dd
        l2 = ((c[1] - a[1]) * (xx - c[0]) + (a[0] - c[0]) * (yy - c[1])) / dd
        l3 = 1 - l1 - l2
        ins = (l1 >= -0.05) & (l2 >= -0.05) & (l3 >= -0.05)
        zz = l1 * a[2] + l2 * b[2] + l3 * c[2]
        sub = z[i0:i1 + 1, j0:j1 + 1]
        z[i0:i1 + 1, j0:j1 + 1] = np.where(ins, np.minimum(sub, zz), sub)
    return z


# ------------------------------------------------------------------------------------------------------------ a settlement

def _walk(e, ox, oy, oz, rz, out):
    tr = e.find('transform')
    p = [float(v) for v in tr.get('position', '0,0,0').split(',')] if tr is not None else [0.0, 0.0, 0.0]
    r = float(tr.get('rotation_euler', '0,0,0').split(',')[2]) if tr is not None else 0.0
    c, s = math.cos(rz), math.sin(rz)
    x, y, z = ox + c * p[0] - s * p[1], oy + s * p[0] + c * p[1], oz + p[2]
    k = e.get('prefab') or e.get('old_prefab_name') or e.get('name') or ''
    out.append((k, x, y, z))
    ch = e.find('children')
    for kk in (ch.findall('game_entity') if ch is not None else ()):
        _walk(kk, x, y, z, rz + r, out)


def settlement_pieces(st, scene_obj_dirs, outside=False):
    """(buildings [(key, sx, sy, z)], structures at any depth [(key, sx, sy, z)], doors [(sx, sy, z)]): the settlement's roots
    as the bake keeps them (its own wall level, not dropped by kind, inside its own ground), scene frame."""
    import bake_entities as be
    import settlements as stl
    bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
    builds, structs, doors = [], [], []
    for text in roots:
        e = ET.fromstring(text)
        if not civ(be._mask(e, bits)) or be._drop(e) or e.find('transform') is None:
            continue
        x, y, z, _ = be._pos(e)
        if be._inside(st, x, y) == outside:      # (outside: only the roots past its own ground, the spur's)
            continue
        key = be.entity_key(e)
        allp = []
        _walk(e, 0.0, 0.0, 0.0, 0.0, allp)
        # (_walk's first row is the root at its own transform from 0: its world is (x, y, z))
        for k, px, py, pz in allp:
            if STRUCT.search(k) and not STRUCT_NOT.search(k):
                structs.append((k, px, py, pz))
            if DOOR.search(k):
                doors.append((px, py, pz))
        if is_building(key):
            builds.append((key, x, y, z))
    return builds, structs, doors


class Guard:
    """Every settlement piece as (x, y, r) map metres on a hash; blocker() names the first one a change moves the ground under."""

    def __init__(self, P, K, cell=64.0, Z=None):
        self.P, self.K, self.cell, self.h = np.asarray(P, np.float64).reshape(-1, 3), list(K), cell, {}
        self.Z = None if Z is None else np.asarray(Z, np.float64)     # (each piece's base, map metres: the backing's guard)
        for i, (x, y, _r) in enumerate(self.P):
            self.h.setdefault((int(x // cell), int(y // cell)), []).append(i)

    def blocker(self, X, Y, dg, tx, ty, free=GUARD_FREE, tol=GUARD_TOL):
        moved = (np.abs(np.nan_to_num(dg)) > tol) & (np.hypot(X - tx, Y - ty) > free)
        if not moved.any():
            return None
        n0, n1 = X.shape
        q, x0, y0 = X[0, 1] - X[0, 0], X[0, 0], Y[0, 0]
        ii, jj = np.nonzero(moved)
        xa, xb, ya, yb = x0 + jj.min() * q, x0 + jj.max() * q, y0 + ii.min() * q, y0 + ii.max() * q
        c = self.cell
        for cx in range(int((xa - GUARD_BIG) // c), int((xb + GUARD_BIG) // c) + 1):
            for cy in range(int((ya - GUARD_BIG) // c), int((yb + GUARD_BIG) // c) + 1):
                for i in self.h.get((cx, cy), ()):
                    x, y, r = self.P[i]
                    if x < xa - r or x > xb + r or y < ya - r or y > yb + r or math.hypot(x - tx, y - ty) <= free:
                        continue
                    j0, j1 = max(0, int((x - r - x0) / q)), min(n1 - 1, int((x + r - x0) / q) + 1)
                    i0, i1 = max(0, int((y - r - y0) / q)), min(n0 - 1, int((y + r - y0) / q) + 1)
                    if j1 < j0 or i1 < i0:
                        continue
                    sub = moved[i0:i1 + 1, j0:j1 + 1]
                    if sub.any() and (sub & (np.hypot(X[i0:i1 + 1, j0:j1 + 1] - x, Y[i0:i1 + 1, j0:j1 + 1] - y) <= r)).any():
                        return self.K[i]
        return None


def guard_pieces(towns, scene_obj_dirs):
    """The Guard over every piece of every settlement (roots in and past its own ground, any depth, as the bake keeps them)."""
    import bake_entities as be
    import settlements as stl
    P, K, Z = [], [], []
    for st in towns:
        try:
            bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
        except Exception:
            continue
        civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
        for text in roots:
            e = ET.fromstring(text)
            if not civ(be._mask(e, bits)) or be._drop(e) or e.find('transform') is None:
                continue
            allp = []
            _walk(e, 0.0, 0.0, 0.0, 0.0, allp)
            for k, px, py, pz in allp:
                wx, wy = st.to_world(px, py)
                big = is_building(k) or bool(STRUCT.search(k) and not STRUCT_NOT.search(k))
                P.append((float(wx), float(wy), GUARD_BIG if big else GUARD_SMALL))
                K.append(f'{k} ({st.id})')
                Z.append(float(pz) + float(getattr(st, 'dz', 0.0) or 0.0))
    return Guard(P, K, Z=Z)


def authored_float(st, pts, z):
    """How far a piece's floor z (map metres) stands over its own scene's ground under its body as authored: z less the
    highest native ground at pts (map metres: the body's centre and rim), 0 if it is on or in it, None if not known."""
    try:
        P = np.array(pts, dtype=np.float64)
        SX, SY = st.to_scene(P[:, 0], P[:, 1])
        nat = np.asarray(st.scene_height(SX, SY), dtype=np.float64).reshape(-1) + st.dz
    except Exception:
        return None
    nat = nat[np.isfinite(nat)]
    return max(0.0, float(z - nat.max())) if len(nat) else None


def seat(M, scene, towns, scene_obj_dirs, H, sp, cx0, cy0, log=print, lift_max=LIFT_MAX, guard=None):
    """Seat every low floating native building on its final ground (module doc). H [y, x] coarse heights (window metres:
    vertex (i, j) at map (cx0 + j sp, cy0 + i sp)) are raised where the fine ground rose. Returns (census rows, coarse vertices
    raised, the fine nodes rewritten)."""
    fine = Fine(M, scene)
    rows, raised_c, nodes_t, blocked = [], 0, set(), []
    for st in towns:
        if st.kind == 'hideout':
            continue
        try:
            builds, structs, doors = settlement_pieces(st, scene_obj_dirs)
        except Exception as e_:
            log(f'native seat: {st.id}: {type(e_).__name__}: {e_}')
            continue
        if not builds:
            continue
        to_w = lambda sx, sy: tuple(float(v) for v in st.to_world(sx, sy))   # noqa: E731
        Bw = [(k, *to_w(x, y), z + st.dz) for k, x, y, z in builds]
        Sw = np.array([(*to_w(x, y), z + st.dz) for k, x, y, z in structs]).reshape(-1, 3)
        Dw = np.array([(*to_w(x, y), z + st.dz) for x, y, z in doors]).reshape(-1, 3)
        # the window over all its buildings, with the longest rise's reach round them
        xs, ys = [b[1] for b in Bw], [b[2] for b in Bw]
        m = PAD + (math.pi / 2) * (lift_max + 0.1) / math.tan(math.radians(GENTLE)) * 1.6 + 30.0
        g0, (wx0, wy0), q, ij0 = fine.window(min(xs) - m, min(ys) - m, max(xs) + m, max(ys) + m)
        n0, n1 = g0.shape
        X, Y = np.meshgrid(wx0 + np.arange(n1) * q, wy0 + np.arange(n0) * q)
        # its streets: the settlement's own authored navmesh (scene frame -> map metres)
        tris = []
        nav = getattr(st, 'nav', None)
        if nav is not None and nav.vertices:
            V = np.array(nav.vertices, dtype=np.float64)
            W = np.stack([*st.to_world(V[:, 0], V[:, 1]), V[:, 2] + st.dz], -1)
            for f in nav.faces:
                p = W[f['verts']]
                for kk in range(1, len(p) - 1):
                    tri = np.array([p[0], p[kk], p[kk + 1]])
                    ar = 0.5 * abs((tri[1, 0] - tri[0, 0]) * (tri[2, 1] - tri[0, 1]) - (tri[2, 0] - tri[0, 0]) * (tri[1, 1] - tri[0, 1]))
                    if ar < AUTH:
                        tris.append(tri)
        street = raster_tris(np.array(tris).reshape(-1, 3, 3), X, Y)
        ring = street.copy()
        for di, dj in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            ring = np.minimum(ring, np.roll(np.roll(street, di, 0), dj, 1))
        cap = ring + STREET_TOL
        constraint = np.isfinite(ring)
        for dx, dy, dz in Dw:
            near = np.hypot(X - dx, Y - dy) <= 1.5
            cap = np.where(near, np.minimum(cap, dz), cap)
            constraint |= near
        for _k, bx, by, bz in Bw:
            constraint |= np.hypot(X - bx, Y - by) <= 6.0
        g = g0.copy()
        for k, x, y, z in Bw:
            ang = np.linspace(0, 2 * math.pi, 9)[:-1]
            pts = [(x, y)] + [(x + BODY * math.cos(a_), y + BODY * math.sin(a_)) for a_ in ang]
            hs = [float(g0[int(round((py - wy0) / q)), int(round((px - wx0) / q))]) for px, py in pts
                  if 0 <= int(round((py - wy0) / q)) < n0 and 0 <= int(round((px - wx0) / q)) < n1]
            hs = [h_ for h_ in hs if h_ == h_]
            if not hs:
                continue
            lift = z - max(hs)
            if lift <= FLOAT:
                continue
            # as authored: a house on a foundation or posts stands over its own scene's ground too (the vc12 gate's port
            # houses, pivot 2.8 m up); only the float our ground adds to that is seated
            authored = authored_float(st, pts, z)
            if authored is not None and lift - authored <= FLOAT:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'as_authored', 0.0, 0))
                continue
            zp = z - (authored or 0.0)            # the ground its own scene gives it, not its floor
            lift -= authored or 0.0
            if len(Sw):
                dd = np.hypot(Sw[:, 0] - x, Sw[:, 1] - y)
                if np.any((dd <= 6.0) & (Sw[:, 2] <= z - 0.5) & (Sw[:, 2] >= z - 12.0)):
                    rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'held', 0.0, 0))
                    continue
            if lift > lift_max:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'TALL', 0.0, 0))
                continue
            if FAKE.search(k):
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'fake_left', 0.0, 0))
                continue
            L = lift + 0.1
            how = 'seated'
            for cons in (constraint, np.ones_like(constraint)):    # the gentle rise; blocked, the steep one (every bearing at STEEP)
                surf, d = hillock(x, y, zp - 0.1, L, X, Y, g0, cons, q)
                body = d <= BODY
                new = np.where(body, np.maximum(g, surf), np.maximum(g, np.minimum(surf, cap)))
                new = np.maximum(g, np.minimum(new, g0 + lift + 1.0))
                blk = guard.blocker(X, Y, new - g, x, y) if guard is not None else None
                if blk is None:
                    break
                how = 'seated_steep'
            if blk is not None:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'blocked', 0.0, 0))
                blocked.append((st.id, k, blk))
                continue
            step = (~body) & (surf > cap + 0.5) & np.isfinite(cap) & (d < PAD + 4 * L)
            g = new
            rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), how, round(float(np.nanmax(new - g0)), 1), int(step.sum())))
        changed = np.isfinite(g) & (g > g0 + 0.02)
        if not changed.any():
            continue
        nodes_t |= fine.write_window(g, ij0, changed)
        # the coarse heights under the raised ground: vertices take the raised fine ground where it rose
        jj = np.arange(max(0, int((wx0 - cx0) / sp)), min(H.shape[1], int((wx0 + n1 * q - cx0) / sp) + 1))
        ii = np.arange(max(0, int((wy0 - cy0) / sp)), min(H.shape[0], int((wy0 + n0 * q - cy0) / sp) + 1))
        for i in ii:
            for j in jj:
                r_, c_ = int(round((cy0 + i * sp - wy0) / q)), int(round((cx0 + j * sp - wx0) / q))
                if 0 <= r_ < n0 and 0 <= c_ < n1 and changed[r_, c_] and g[r_, c_] > H[i, j] + 0.02:
                    H[i, j] = g[r_, c_]
                    raised_c += 1
    if blocked:
        log(f'native seat: {len(blocked)} left as they are (a neighbour\'s ground would move): '
            + ', '.join(f'{s_} {k_} by {b_}' for s_, k_, b_ in blocked[:40]))
    return rows, raised_c, nodes_t


# ------------------------------------------------------------------------------------------------------------ the spur

SPUR_HALF, SPUR_BLEND, SPUR_IN, SPUR_REACH, SPUR_AROUND = 11.0, 40.0, 20.0, 400.0, 14.0
SPUR_LIFT_MAX, SPUR_STEEP = 16.0, 35.0   # past these the piece is left as it is (listed): no earth walls


def spur_surface(X, Y, g0, native, ex, ey, hx, hy, base):
    """S5_SEATING_PLAN.md case 2: the settlement's own native ground (native, sampled on X, Y) laid into the drawn ground g0 as a
    lobe from (ex, ey) (SPUR_IN m inside its own ground's edge) out to the building at (hx, hy): full native ground within
    SPUR_HALF m of that line and SPUR_AROUND m round the building, blended into ours over SPUR_BLEND m (smoothstep), up or down. The
    lobe never digs under the building's floor (base - 0.1): a native hollow beside it (a lake bed with no water in the world) stays
    at our ground or at the floor, whichever is higher. Returns (the new ground, the lobe weight)."""
    vx, vy = hx - ex, hy - ey
    t = np.clip(((X - ex) * vx + (Y - ey) * vy) / max(vx * vx + vy * vy, 1e-9), 0.0, 1.0)
    d = np.hypot(X - (ex + t * vx), Y - (ey + t * vy))
    d = np.minimum(np.maximum(d - SPUR_HALF, 0.0), np.maximum(np.hypot(X - hx, Y - hy) - SPUR_AROUND, 0.0))
    s_ = np.clip(d / SPUR_BLEND, 0.0, 1.0)
    w = 1.0 - s_ * s_ * (3 - 2 * s_)
    target = np.maximum(native, np.minimum(g0, base - 0.1))
    ok = np.isfinite(g0) & np.isfinite(target)
    w = np.where(ok, w, 0.0)
    return np.where(ok, g0 * (1 - w) + np.nan_to_num(target) * w, g0), w


def spur(M, scene, towns, scene_obj_dirs, H, sp, cx0, cy0, log=print, only=None, guard=None, sea=None):
    """--native-seat-spur: every whole native building standing past its settlement's own ground (within SPUR_REACH m of it),
    floating over the drawn ground (by more than FLOAT) or buried in it (its floor more than FLOAT under the highest drawn ground
    under its body), brought its settlement's own native ground as a lobe (spur_surface). Nothing is moved. The fine nodes are
    rewritten, the coarse vertices set to the new fine ground where it changed (up or down). Returns (census rows, coarse vertices
    changed, the fine nodes rewritten). only: a set of settlement ids (tests, proofs)."""
    fine = Fine(M, scene)
    rows, ch_c, nodes_t, blocked = [], 0, set(), []
    for st in towns:
        if st.kind == 'hideout' or (only and st.id not in only):
            continue
        try:
            builds = settlement_pieces(st, scene_obj_dirs, outside=True)[0]
        except Exception as e_:
            log(f'native seat spur: {st.id}: {type(e_).__name__}: {e_}')
            continue
        cw = tuple(float(v) for v in st.to_world(*st.center))
        for k, sx, sy, z0 in builds:
            r_own = float(st.outer_at_scene(sx, sy))
            dist = math.hypot(sx - st.center[0], sy - st.center[1])
            if dist - r_own > SPUR_REACH:
                continue
            hx, hy = (float(v) for v in st.to_world(sx, sy))
            z = z0 + st.dz
            ux, uy = (hx - cw[0]) / max(dist, 1e-6), (hy - cw[1]) / max(dist, 1e-6)
            ex, ey = cw[0] + ux * max(r_own - SPUR_IN, 0.0), cw[1] + uy * max(r_own - SPUR_IN, 0.0)
            m = SPUR_AROUND + SPUR_BLEND + 4.0
            g0, (wx0, wy0), q, ij0 = fine.window(min(ex, hx) - m - SPUR_HALF, min(ey, hy) - m - SPUR_HALF,
                                                 max(ex, hx) + m + SPUR_HALF, max(ey, hy) + m + SPUR_HALF)
            n0, n1 = g0.shape
            X, Y = np.meshgrid(wx0 + np.arange(n1) * q, wy0 + np.arange(n0) * q)
            body = np.hypot(X - hx, Y - hy) <= BODY
            if not np.isfinite(g0[body]).any():
                rows.append((st.id, k, hx - cx0, hy - cy0, z, 0.0, 'no_ground', 0.0, 0))   # (off the window's nodes: named, not skipped)
                continue
            under = g0[body][np.isfinite(g0[body])]
            top, low = float(under.max()), float(np.percentile(under, 25))
            # floating: over the highest ground under its body; buried: under three quarters of it (a house on a slope sunk at its
            # uphill side, as native houses are, is neither)
            lift = z - top if z - top > FLOAT else (z - low if z - low < -FLOAT else 0.0)
            if lift == 0.0:
                rows.append((st.id, k, hx - cx0, hy - cy0, z, round(z - top, 1), 'seated_already', 0.0, 0))
                continue
            if FAKE.search(k):
                rows.append((st.id, k, hx - cx0, hy - cy0, z, round(lift, 1), 'fake_left', 0.0, 0))
                continue
            if abs(lift) > SPUR_LIFT_MAX:
                # (vc12 gate run 2: two hilltop houses 65-73 m over our ground spurred into 79 m earth walls at 73 deg)
                rows.append((st.id, k, hx - cx0, hy - cy0, z, round(lift, 1), 'spur_too_far', 0.0, 0))
                continue
            SX, SY = st.to_scene(X, Y)
            native = np.asarray(st.scene_height(SX, SY), dtype=np.float64) + st.dz
            g, w = spur_surface(X, Y, g0, native, ex, ey, hx, hy, z)
            if sea is not None:
                g = np.where(g < g0, np.maximum(g, np.minimum(g0, sea + SEA_CLEAR)), g)
            moved = np.isfinite(g) & (np.abs(g - g0) > 0.02)
            if moved.any():
                gy0, gx0 = np.gradient(np.where(np.isfinite(g), g, np.nanmean(g)), q)
                sl0 = np.degrees(np.arctan(np.hypot(gx0, gy0)))
                gy1, gx1 = np.gradient(np.where(np.isfinite(g0), g0, np.nanmean(g0)), q)
                was = np.degrees(np.arctan(np.hypot(gx1, gy1)))
                if float((sl0 - was)[moved].max()) > 1.0 and float(sl0[moved].max()) > SPUR_STEEP:
                    rows.append((st.id, k, hx - cx0, hy - cy0, z, round(lift, 1), 'spur_steep', 0.0, int(round(float(sl0[moved].max())))))
                    continue
            blk = guard.blocker(X, Y, g - g0, hx, hy) if guard is not None else None
            if blk is not None:
                rows.append((st.id, k, hx - cx0, hy - cy0, z, round(lift, 1), 'spur_blocked', 0.0, 0))
                blocked.append((st.id, k, blk))
                continue
            changed = np.isfinite(g) & (np.abs(g - g0) > 0.02)
            if not changed.any():
                continue
            nodes_t |= fine.write_window(g, ij0, changed)
            dg = g - g0
            gy_, gx_ = np.gradient(np.where(np.isfinite(g), g, np.nanmean(g)), q)
            steep = float(np.degrees(np.arctan(np.hypot(gx_, gy_)))[changed].max())
            rows.append((st.id, k, hx - cx0, hy - cy0, z, round(lift, 1), 'spur_cut' if lift < 0 else 'spur_raise',
                         round(float(np.nanmin(dg) if lift < 0 else np.nanmax(dg)), 1), int(round(steep))))
            jj = np.arange(max(0, int((wx0 - cx0) / sp)), min(H.shape[1], int((wx0 + n1 * q - cx0) / sp) + 1))
            ii = np.arange(max(0, int((wy0 - cy0) / sp)), min(H.shape[0], int((wy0 + n0 * q - cy0) / sp) + 1))
            for i in ii:
                for j in jj:
                    r_, c_ = int(round((cy0 + i * sp - wy0) / q)), int(round((cx0 + j * sp - wx0) / q))
                    if 0 <= r_ < n0 and 0 <= c_ < n1 and changed[r_, c_] and abs(g[r_, c_] - H[i, j]) > 0.02:
                        H[i, j] = g[r_, c_]
                        ch_c += 1
    fine.close()
    if blocked:
        log(f'native seat spur: {len(blocked)} left as they are (a neighbour\'s ground would move): '
            + ', '.join(f'{s_} {k_} by {b_}' for s_, k_, b_ in blocked[:40]))
    return rows, ch_c, nodes_t


# ------------------------------------------------------------------------------------------------------------ the backing

# --native-seat-back (relay 11-30, D050: the user saw village_V1_1's hut_b_fishing in the sky in the vc12 runs; "fix every old
# S1/S1c float of a native piece in the window ... by the ground, not by moving the piece (native look stays)"). Every native
# piece the bake keeps (a whole building, a structure or a rock, at any depth of its scene's tree, in or past its own ground)
# whose own scene's ground under its body stands more than FLOAT m over ours, while the piece stands over ours, gets its own
# scene's ground back under its body and a skirt round it, eased down at most BACK_GRADE deg (S3 finds 45, fails 60) to our
# ground. Nothing is moved; raise only. The guard: the raise may pass under another piece only up to that piece's own base (a
# floating neighbour is backed with it, a seated one is never buried).
BACK_LIFT_MAX, BACK_GRADE, BACK_STEEP_MAX = 35.0, 32.0, 40.0
BACK_BODY_SMALL = 2.0       # m: the body of a structure or rock (a building's is BODY)
BACK_OVER = 0.05            # m the backed ground may stand over its own scene's ground, anywhere in the backing's reach
ROCKISH = re.compile(r'rock|cliff|crag|boulder|outcrop', re.I)
BACK_NOT = re.compile(r'^sp_|spawn|icon|camera|leveler|landing|light|sound|decal|banner|flag|torch|rope|ladder|barrier|volume|_occ|'
                      r'^_|navmesh|fake', re.I)


def back_kind(key):
    """'building', 'structure', 'rock' or None: what the backing judges (BACK_NOT never)."""
    if BACK_NOT.search(key):
        return None
    if is_building(key):
        return 'building'
    if ROCKISH.search(key):
        return 'rock'
    if STRUCT.search(key) and not STRUCT_NOT.search(key):
        return 'structure'
    return None


def back_pieces(st, scene_obj_dirs):
    """[(key, kind, sx, sy, z)] scene frame: the pieces the bake keeps that back_kind names -- inside its own ground every root and
    its children; past it only plain-group roots with their own meshes (bake_entities.settlement_group keeps those, cuts their
    children past the ground and every leaf there) -- at any depth, each child at its parents' summed transform."""
    import bake_entities as be
    import settlements as stl
    bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
    out = []
    for text in roots:
        e = ET.fromstring(text)
        if not civ(be._mask(e, bits)) or be._drop(e) or e.find('transform') is None:
            continue
        x, y, _z, _ = be._pos(e)
        leaf = bool(e.get('prefab') or e.find('children') is None)
        inside = be._inside(st, x, y)
        if not inside and (leaf or not be._meshes(e) or be.group_root_outside(st, e, x, y)):
            continue
        allp = []
        _walk(e, 0.0, 0.0, 0.0, 0.0, allp)
        for n, (k, px, py, pz) in enumerate(allp):
            if n and not be._inside(st, px, py):
                continue                       # (a child past the ground: the bake cut it)
            kind = back_kind(k)
            if kind is not None:
                out.append((k, kind, px, py, pz))
    return out


def back_surface(X, Y, g, native, hx, hy, body, lo, top):
    """The backed ground: its own scene's ground (native - 0.1) under the body (lo where that is unknown), and past it a skirt from
    lo down to our ground g: a cosine run whose steepest part is BACK_GRADE deg over the lift lo - top, then on at that grade.
    Raise only (never under g)."""
    d = np.hypot(X - hx, Y - hy)
    L = max(lo - top, 0.0)
    tan = math.tan(math.radians(BACK_GRADE))
    R = max((math.pi / 2) * L / tan, 1e-6)
    t_ = np.clip((d - body) / R, 0.0, 1.0)
    skirt = lo - L * (1.0 - 0.5 * (1.0 + np.cos(math.pi * t_))) - np.maximum(d - body - R, 0.0) * tan
    inner = np.where(np.isfinite(native), native - 0.1, lo)
    want = np.where(d <= body, np.maximum(inner, skirt), skirt)
    ok = np.isfinite(g)
    return np.where(ok, np.maximum(g, np.where(ok, want, -1e9)), g), d


def back_cap(new, g, native_all):
    """The backed ground never over its own scene's ground (+ BACK_OVER) anywhere it reaches; raise only (never under g)."""
    return np.minimum(new, np.maximum(g, native_all + BACK_OVER))


def back_judged(new, g, native_all):
    """What the guard judges: only a raise over its own scene's ground. Ground back at the scene's own height buries nothing the
    scene did not (a neighbour authored on that ground stands on it again)."""
    return np.where(new > native_all + BACK_OVER + 1e-6, new, g)


def fine_raise_near(CX, CY, Xs, Ys, dr, r):
    """For each coarse vertex: the most the fine ground rose (dr) within r m of it (0 where it did not)."""
    out = np.zeros(CX.shape)
    q = Xs[0, 1] - Xs[0, 0]
    x0, y0 = Xs[0, 0], Ys[0, 0]
    n0, n1 = dr.shape
    for idx in np.ndindex(CX.shape):
        cx, cy = CX[idx], CY[idx]
        j0, j1 = max(0, int((cx - r - x0) / q)), min(n1 - 1, int((cx + r - x0) / q) + 1)
        i0, i1 = max(0, int((cy - r - y0) / q)), min(n0 - 1, int((cy + r - y0) / q) + 1)
        if j1 < j0 or i1 < i0:
            continue
        w = dr[i0:i1 + 1, j0:j1 + 1]
        if w.size:
            out[idx] = max(float(np.nanmax(np.where(np.isfinite(w), w, 0.0))), 0.0)
    return out


def back_coarse(CX, CY, Hs, natc_all, hx, hy, body, lo, top, nat_hi, lim=None):
    """The coarse vertices round a backed piece: the fine's surface (back_surface) over the coarse ground, raise only, held to its
    own scene's ground (+ BACK_OVER) as the fine is (back_cap), and (lim) no vertex raised more than the fine rose within a coarse
    cell of it: a vertex 12.7 m from its neighbours lifts every triangle it is in. Before (D050 re-proof 11-30) a plank backed 0.1 m
    on the fine raised the coarse 3.5-6.7 m over the scene's ground at the town_B1 / B5 / castle_EW1 walls below it (S9) and
    buried two pict houses (S2c)."""
    natc = np.where(np.hypot(CX - hx, CY - hy) <= body, natc_all, np.nan)
    cn, _ = back_surface(CX, CY, Hs, natc, hx, hy, body, lo, top)
    cn = np.minimum(cn, np.maximum(Hs, nat_hi + 0.5))
    cn = back_cap(cn, Hs, natc_all)
    if lim is not None:
        cn = np.minimum(cn, Hs + lim)
    return cn


def raise_blocker(guard, X, Y, new, g, tx, ty, free, tol=GUARD_TOL):
    """The first piece of the guard a raise (new over g) would bury: a moved sample within its reach that ends over its own base
    (+ tol), outside the target's free disc. guard.Z: each piece's base, map metres."""
    moved = ((new - g) > tol) & (np.hypot(X - tx, Y - ty) > free)
    if not moved.any():
        return None
    n0, n1 = X.shape
    q, x0, y0 = X[0, 1] - X[0, 0], X[0, 0], Y[0, 0]
    ii, jj = np.nonzero(moved)
    xa, xb, ya, yb = x0 + jj.min() * q, x0 + jj.max() * q, y0 + ii.min() * q, y0 + ii.max() * q
    c = guard.cell
    Z = getattr(guard, 'Z', None)
    for cx in range(int((xa - GUARD_BIG) // c), int((xb + GUARD_BIG) // c) + 1):
        for cy in range(int((ya - GUARD_BIG) // c), int((yb + GUARD_BIG) // c) + 1):
            for i in guard.h.get((cx, cy), ()):
                x, y, r = guard.P[i]
                if x < xa - r or x > xb + r or y < ya - r or y > yb + r or math.hypot(x - tx, y - ty) <= free:
                    continue
                j0, j1 = max(0, int((x - r - x0) / q)), min(n1 - 1, int((x + r - x0) / q) + 1)
                i0, i1 = max(0, int((y - r - y0) / q)), min(n0 - 1, int((y + r - y0) / q) + 1)
                if j1 < j0 or i1 < i0:
                    continue
                sl = (slice(i0, i1 + 1), slice(j0, j1 + 1))
                near = moved[sl] & (np.hypot(X[sl] - x, Y[sl] - y) <= r)
                if not near.any():
                    continue
                zb = Z[i] if Z is not None else -np.inf
                if (new[sl][near] > zb + tol).any():
                    return guard.K[i]
    return None


def back(M, scene, towns, scene_obj_dirs, H, sp, cx0, cy0, log=print, guard=None, sea=None, lift_max=BACK_LIFT_MAX, only=None,
         sea_ok=frozenset()):
    """--native-seat-back (above): the fine nodes rewritten where the ground rose, the coarse vertices raised to the same surface
    (where there is no fine node the coarse ground is the drawn one). Returns (census rows, coarse vertices raised, fine nodes
    rewritten). only: a set of settlement ids (tests, proofs)."""
    fine = Fine(M, scene)
    rows, raised_c, nodes_t, blocked = [], 0, set(), []
    tan = math.tan(math.radians(BACK_GRADE))
    for st in towns:
        if st.kind == 'hideout' or (only and st.id not in only):
            continue
        try:
            pcs = back_pieces(st, scene_obj_dirs)
        except Exception as e_:
            log(f'native seat back: {st.id}: {type(e_).__name__}: {e_}')
            continue
        if not pcs:
            continue
        W_ = [(k, kind, *(float(v) for v in st.to_world(x, y)), z + st.dz) for k, kind, x, y, z in pcs]
        m = BODY + (math.pi / 2) * lift_max / tan + lift_max / tan + 10.0
        xs, ys = [w[2] for w in W_], [w[3] for w in W_]
        g0, (wx0, wy0), q, ij0 = fine.window(min(xs) - m, min(ys) - m, max(xs) + m, max(ys) + m)
        n0, n1 = g0.shape
        X, Y = np.meshgrid(wx0 + np.arange(n1) * q, wy0 + np.arange(n0) * q)
        g = g0.copy()
        hit = []
        for k, kind, x, y, z in W_:
            body = BODY if kind == 'building' else BACK_BODY_SMALL
            ang = np.linspace(0, 2 * math.pi, 9)[:-1]
            pts = np.array([(x, y)] + [(x + body * math.cos(a_), y + body * math.sin(a_)) for a_ in ang])
            r_ = np.round((pts[:, 1] - wy0) / q).astype(int)
            c_ = np.round((pts[:, 0] - wx0) / q).astype(int)
            okp = (r_ >= 0) & (r_ < n0) & (c_ >= 0) & (c_ < n1)
            if not okp.any():
                continue
            ours = g[r_[okp], c_[okp]]
            if not np.isfinite(ours).any():
                rows.append((st.id, k, x - cx0, y - cy0, z, 0.0, 'back_no_fine', 0.0, 0))
                continue
            top = float(np.nanmax(ours))
            if z - top <= FLOAT:
                continue                             # (it stands on or in our ground)
            try:
                SX, SY = st.to_scene(pts[:, 0], pts[:, 1])
                nat = np.asarray(st.scene_height(SX, SY), dtype=np.float64).reshape(-1) + st.dz
            except Exception:
                continue
            nat = nat[np.isfinite(nat)]
            if not len(nat) or float(nat.max()) - top <= FLOAT:
                continue                             # (our ground holds it as its own scene does: its float is authored)
            hit.append((k, kind, x, y, z, body, top, float(nat.max()), float(nat.min())))
        for k, kind, x, y, z, body, top0, nat_hi, nat_lo in sorted(hit, key=lambda h_: h_[4]):   # lowest first
            # (an earlier backing in this settlement may have raised it already: measure again)
            sub = np.hypot(X - x, Y - y) <= body
            if not np.isfinite(g[sub]).any():
                continue
            top = float(np.nanmax(g[sub]))
            lift = nat_hi - top
            if lift <= FLOAT or z - top <= FLOAT:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'back_held', 0.0, 0))
                continue
            if lift > lift_max:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'back_too_far', 0.0, 0))
                continue
            if sea is not None and top < sea and st.id not in sea_ok:
                # (--native-seat-back-sea-ids: D141, the user's yes for village_V6_3 12-01 -- its lifted fishing hut stands over the
                # campaign's sea, on its own scene's land; that land is brought back under it as for any other piece)
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'back_sea', 0.0, 0))
                continue
            reach = body + (math.pi / 2) * lift / tan + lift / tan + 4.0
            win = (np.abs(X - x) <= reach) & (np.abs(Y - y) <= reach)
            rr, cc = np.nonzero(win.any(1))[0], np.nonzero(win.any(0))[0]
            sl = (slice(rr.min(), rr.max() + 1), slice(cc.min(), cc.max() + 1))
            Xs, Ys, gs = X[sl], Y[sl], g[sl].copy()
            SX, SY = st.to_scene(Xs, Ys)
            native_all = np.asarray(st.scene_height(SX, SY), dtype=np.float64) + st.dz
            native = np.where(np.hypot(Xs - x, Ys - y) <= body, native_all, np.nan)
            lo = nat_lo - 0.1 if nat_lo - 0.1 > top else nat_hi - 0.1   # (the skirt starts at the lowest native rim)
            new, d = back_surface(Xs, Ys, gs, native, x, y, body, lo, top)
            # never over its own scene's ground, anywhere: a neighbour that stands on that ground (a bench, a fence by the hut)
            # is met, not buried (D050, vc12 plan: village_V1_1's hut was held by log_bench_pine_d under the skirt)
            new = back_cap(new, gs, native_all)
            moved = np.isfinite(new) & (new > gs + 0.02)
            if not moved.any():
                continue
            gy0, gx0 = np.gradient(np.where(np.isfinite(new), new, np.nanmean(new)), q)
            gy1, gx1 = np.gradient(np.where(np.isfinite(gs), gs, np.nanmean(gs)), q)
            s_new = np.degrees(np.arctan(np.hypot(gx0, gy0)))
            s_was = np.degrees(np.arctan(np.hypot(gx1, gy1)))
            judge = moved & (d > body + q)                                 # (under the body: its own scene's ground, as authored)
            steep = float(s_new[judge].max()) if judge.any() else 0.0
            if judge.any() and float((s_new - s_was)[judge].max()) > 1.0 and steep > BACK_STEEP_MAX:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'back_steep', 0.0, int(round(steep))))
                continue
            blk = raise_blocker(guard, Xs, Ys, back_judged(new, gs, native_all), gs, x, y, body + 1.0) if guard is not None else None
            if blk is not None:
                rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'back_blocked', 0.0, 0))
                blocked.append((st.id, k, blk))
                continue
            g[sl] = np.where(moved, new, gs)
            rows.append((st.id, k, x - cx0, y - cy0, z, round(lift, 1), 'backed', round(float(np.nanmax(new - gs)), 1), int(round(steep))))
            # the coarse vertices round it: the same surface over the coarse ground (raise only)
            jj = np.arange(max(0, int(math.floor((x - reach - cx0) / sp))), min(H.shape[1], int(math.ceil((x + reach - cx0) / sp)) + 1))
            ii = np.arange(max(0, int(math.floor((y - reach - cy0) / sp))), min(H.shape[0], int(math.ceil((y + reach - cy0) / sp)) + 1))
            if len(ii) and len(jj):
                CX, CY = np.meshgrid(cx0 + jj * sp, cy0 + ii * sp)
                Hs = H[np.ix_(ii, jj)].astype(np.float64)
                sxc, syc = st.to_scene(CX, CY)
                natc_all = np.asarray(st.scene_height(sxc, syc), dtype=np.float64) + st.dz
                lim = fine_raise_near(CX, CY, Xs, Ys, np.where(moved, new - gs, 0.0), sp)
                cn = back_coarse(CX, CY, Hs, natc_all, x, y, body, lo, top, nat_hi, lim)
                up = cn > Hs + 0.02
                if up.any():
                    H[np.ix_(ii, jj)] = np.where(up, cn, Hs)
                    raised_c += int(up.sum())
        changed = np.isfinite(g) & (g > g0 + 0.02)
        if changed.any():
            nodes_t |= fine.write_window(g, ij0, changed)
    fine.close()
    if blocked:
        log(f'native seat back: {len(blocked)} left as they are (the raise would bury a neighbour): '
            + ', '.join(f'{s_} {k_} by {b_}' for s_, k_, b_ in blocked[:40]))
    return rows, raised_c, nodes_t


def write_census(M, scene, rows):
    p = os.path.join(M, f'native_seat_{scene}.tsv')
    with open(p, 'w', encoding='utf-8', newline='') as fh:
        fh.write('settlement\tpiece\tx\ty\tz\tlift_m\taction\tmax_raise_m\trock_step_samples\n')
        for r in rows:
            fh.write('\t'.join(f'{v:.2f}' if isinstance(v, float) else str(v) for v in r) + '\n')
    return p
