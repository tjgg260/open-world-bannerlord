"""Gate check on a built world's navmesh: can an agent walk through each settlement gate?

For every gate passage the bake wrote (native_settlement_nav_<world>.tsv: static face id = authored passage id, and
the settlement's gates as passage/closed id pairs), the passage faces are found in the scene navmesh (face id), and
from their centre a local walk is searched (Dijkstra over face centroids, faces within --radius m) from the ground
15 m inside the gate to the ground 15 m outside, along the gate's own axis (the passage face's neighbours lie before
and after it; inward is the side towards the settlement centre). A gate is BROKEN when no such walk exists
within the radius, or it is more than --ratio x the straight distance (agents detour through another opening, or the
passage does not join the ground on one side). Passage faces are walkable while the gates are open (the loader's
default), so they count as open here.

  python -I gate_scan.py <world module dir> <world scene> [--radius 150] [--ratio 3] [--only ids]

Prints one line per gate and a summary; exits 1 when any gate is broken (for world checks). --write: the gates with
their own outward axis in native_gates_<world>.tsv (a gate need not face away from the settlement centre: town_B4's
opens north with its centre to the south-east, so a point 15 m out along centre -> gate lands beside it, outside
the wall, 1.6 km round by path).
"""
import argparse
import collections
import heapq
import math
import os
import struct
import sys
from array import array

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import rnm  # noqa: E402


class Mesh:
    """The scene navmesh as arrays: vertices (nv, 3), per face its corner vertices / edges (CSR: start, count), its
    face id (ints[2]) and centroid; adjacency through shared edges (CSR)."""

    def __init__(self, raw):
        magic = raw[:4]
        if magic not in (b'NMG8', b'NMG9'):
            raise ValueError(f'unsupported navmesh {magic!r}')
        ew = 6 if magic == b'NMG9' else 5
        o = 4
        nv, = struct.unpack_from('<I', raw, o); o += 4
        self.v = np.frombuffer(raw, dtype='<f4', count=3 * nv, offset=o).reshape(nv, 3).astype(np.float64); o += 12 * nv
        ne, = struct.unpack_from('<I', raw, o); o += 4
        o += 4 * ew * ne
        nf, = struct.unpack_from('<I', raw, o); o += 4
        counts = array('i'); verts = array('i'); edges = array('i'); ids = array('i')
        unpack_i = struct.Struct('<i').unpack_from
        for _ in range(nf):
            n, = unpack_i(raw, o); o += 4
            verts.frombytes(raw[o:o + 4 * n]); o += 4 * n
            edges.frombytes(raw[o:o + 4 * n]); o += 4 * n
            ids.append(unpack_i(raw, o + 8)[0]); o += 21
            counts.append(n)
        self.nf = nf
        self.count = np.frombuffer(counts, dtype=np.int32).astype(np.int64)
        self.start = np.concatenate([[0], np.cumsum(self.count)[:-1]])
        self.fv = np.frombuffer(verts, dtype=np.int32)
        self.fe = np.frombuffer(edges, dtype=np.int32)
        self.id = np.frombuffer(ids, dtype=np.int32)
        face_of = np.repeat(np.arange(nf), self.count)
        self.c = np.zeros((nf, 3))
        np.add.at(self.c, face_of, self.v[self.fv])
        self.c /= self.count[:, None]
        # Adjacency: faces sharing an edge index.
        order = np.argsort(self.fe, kind='stable')
        e_sorted = self.fe[order]
        f_sorted = face_of[order]
        same = e_sorted[1:] == e_sorted[:-1]
        a, b = f_sorted[:-1][same], f_sorted[1:][same]
        src = np.concatenate([a, b]); dst = np.concatenate([b, a])
        o2 = np.argsort(src, kind='stable')
        self.nb = dst[o2]
        self.nb_start = np.searchsorted(src[o2], np.arange(nf + 1))

    def neighbours(self, f):
        return self.nb[self.nb_start[f]:self.nb_start[f + 1]]

    GRID = 8.0

    def near(self, p, r):
        """Faces whose centroid may lie within r m of p (x, y), ascending: from a grid of GRID m cells built on first use
        (a scan of all 5M faces per query was ~85% of a whole-world scan)."""
        if not hasattr(self, '_cell_order'):
            cx, cy = np.floor(self.c[:, 0] / self.GRID).astype(np.int64), np.floor(self.c[:, 1] / self.GRID).astype(np.int64)
            self._cx0, self._cy0 = int(cx.min()), int(cy.min())
            self._cw = int(cx.max()) - self._cx0 + 1
            key = (cy - self._cy0) * self._cw + (cx - self._cx0)
            self._cell_order = np.argsort(key, kind='stable')
            self._cell_key = key[self._cell_order]
        i0, i1 = int(math.floor((p[0] - r) / self.GRID)), int(math.floor((p[0] + r) / self.GRID))
        j0, j1 = int(math.floor((p[1] - r) / self.GRID)), int(math.floor((p[1] + r) / self.GRID))
        parts = []
        for j in range(j0, j1 + 1):
            a = (j - self._cy0) * self._cw + (max(i0, self._cx0) - self._cx0)
            b = (j - self._cy0) * self._cw + (min(i1, self._cx0 + self._cw - 1) - self._cx0)
            if b < a:
                continue
            parts.append(self._cell_order[np.searchsorted(self._cell_key, a):np.searchsorted(self._cell_key, b, 'right')])
        return np.sort(np.concatenate(parts)) if parts else np.zeros(0, np.int64)


def local_walk(m, sources, targets, centre, radius):
    """Shortest centroid-to-centroid walk (m) from any source face to any target face, faces within radius of
    centre only; None if none."""
    targets = set(int(t) for t in targets)
    dist = {}
    heap = [(0.0, int(s)) for s in sources]
    for d, s in heap:
        dist[s] = 0.0
    heapq.heapify(heap)
    r2 = radius * radius
    while heap:
        d, f = heapq.heappop(heap)
        if d > dist.get(f, 1e18):
            continue
        if f in targets:
            return d
        cf = m.c[f]
        for g in m.neighbours(f):
            g = int(g)
            cg = m.c[g]
            if (cg[0] - centre[0]) ** 2 + (cg[1] - centre[1]) ** 2 > r2:
                continue
            nd = d + math.sqrt(((cg - cf) ** 2).sum())
            if nd < dist.get(g, 1e18):
                dist[g] = nd
                heapq.heappush(heap, (nd, g))
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('world')
    ap.add_argument('--radius', type=float, default=150.0)
    ap.add_argument('--ratio', type=float, default=3.0)
    ap.add_argument('--side', type=float, default=15.0, help='how far inside / outside the gate the walk starts / ends')
    ap.add_argument('--only', default=None)
    ap.add_argument('--navmesh-quad', type=float, default=32.0, help="the world grid's quad size (the builder's --navmesh-quad)")
    ap.add_argument('--write', action='store_true', help='also write native_gates_<world>.tsv in the module folder: settlement, '
                    'passage id, gate x y z, outward axis x y, ok/BROKEN (the gate own axis: tests and townsfolk walk through it)')
    a = ap.parse_args()
    M = a.module_dir
    print(f'reading {a.world} navmesh ...', flush=True)
    m = Mesh(rnm.read(os.path.join(M, 'SceneObj', a.world, 'navmesh.bin')))
    print(f'{m.nf} faces, {len(m.v)} vertices', flush=True)
    centres = {}
    for line in open(os.path.join(M, f'native_settlements_{a.world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) >= 4:
            centres[f[0]] = (float(f[2]), float(f[3]))
    by_id = {}
    order = np.argsort(m.id, kind='stable')
    ids_sorted = m.id[order]
    want = set(a.only.split(',')) if a.only else None
    gates, broken, gate_rows = 0, [], []
    for line in open(os.path.join(M, f'native_settlement_nav_{a.world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) < 5 or not f[4] or (want and f[0] not in want):
            continue
        sid = f[0]
        static = {}
        for kv in f[3].split('\t'):
            if kv.startswith('static:'):
                for pair in kv[7:].split(','):
                    if '=' in pair:
                        fid, auth = pair.split('=')
                        static.setdefault(int(auth), []).append(int(fid))
        cx, cy = centres.get(sid, (None, None))
        for g in f[4].split(','):
            passage = int(g.split('/')[0])
            gates += 1
            fids = static.get(passage, [])
            faces = np.concatenate([order[np.searchsorted(ids_sorted, i):np.searchsorted(ids_sorted, i, 'right')] for i in fids]) if fids else np.array([], int)
            if not len(faces):
                broken.append((sid, passage, 'no passage faces in the navmesh'))
                print(f'BROKEN {sid} gate {passage}: no passage faces in the navmesh')
                continue
            gc = m.c[faces].mean(0)
            # The gate's own axis, not the centre -> gate direction (a gatehouse can open sideways, e.g. town_B4's runs
            # north while its centre lies south-east): the passage face's neighbours lie before and after it.
            nbr = [int(g) for f_ in faces for g in m.neighbours(f_) if int(g) not in set(faces.tolist())]
            towards = np.array([cx - gc[0], cy - gc[1]]) if cx is not None else np.array([1.0, 0.0])
            axis = None
            if len(nbr) >= 2:
                pts = m.c[nbr, :2] - gc[:2]
                k = np.argmax(np.linalg.norm(pts[:, None] - pts[None], axis=2).ravel())
                p, q = pts[k // len(nbr)], pts[k % len(nbr)]
                if np.linalg.norm(q - p) > 0.5:
                    axis = (q - p) / np.linalg.norm(q - p)
            if axis is None:
                axis = towards / (np.linalg.norm(towards) or 1.0)
            d = axis if axis @ towards >= 0 else -axis   # inward
            def ground(p):
                """Faces near p at the passage's level (not wall tops): nearest few within 8 m."""
                near = m.near(p, 8.0)
                dd = np.hypot(m.c[near, 0] - p[0], m.c[near, 1] - p[1])
                cand = near[(dd < 8.0) & (np.abs(m.c[near, 2] - gc[2]) < 6.0)]
                dc = np.hypot(m.c[cand, 0] - p[0], m.c[cand, 1] - p[1])
                return cand[np.argsort(dc)[:6]]
            # Walk through at a few distances: one sample can land on a ramp or against a wall (castle_ES6 at 15 m).
            tries = []
            for side in (10.0, a.side, 25.0):
                inner, outer = ground(gc[:2] + d * side), ground(gc[:2] - d * side)
                if not len(inner) or not len(outer):
                    tries.append((side, None, 'no ground ' + ('inside' if not len(inner) else 'outside')))
                    continue
                walk = local_walk(m, outer, inner, gc, a.radius)
                tries.append((side, walk, None))
            good = [t for t in tries if t[1] is not None and t[1] <= a.ratio * 2 * t[0] + 20]
            if not good and len(faces) == 1:
                # The neighbours' centroids mislead beside a big ground face (castle_V5 gate 521's lay 50 m off along the wall, so it
                # walked beside the wall into the bank). A door is walked across its long side: try that before calling it broken.
                f_ = int(faces[0])
                vs = m.v[m.fv[m.start[f_]:m.start[f_] + m.count[f_]], :2]
                edge = np.roll(vs, -1, axis=0) - vs
                long_ = edge[int(np.argmax(np.linalg.norm(edge, axis=1)))]
                across = np.array([-long_[1], long_[0]]) / (np.linalg.norm(long_) or 1.0)
                d2 = across if across @ towards >= 0 else -across
                tries2 = []
                for side in (10.0, a.side, 25.0):
                    inner, outer = ground(gc[:2] + d2 * side), ground(gc[:2] - d2 * side)
                    if not len(inner) or not len(outer):
                        tries2.append((side, None, 'no ground ' + ('inside' if not len(inner) else 'outside')))
                        continue
                    tries2.append((side, local_walk(m, outer, inner, gc, a.radius), None))
                good2 = [t for t in tries2 if t[1] is not None and t[1] <= a.ratio * 2 * t[0] + 20]
                if good2:
                    d, tries, good = d2, tries2, good2
            desc = ', '.join(f'{2 * t[0]:.0f} m: ' + (t[2] if t[2] else 'none' if t[1] is None else f'{t[1]:.0f} m') for t in tries)
            msg = f'{sid} gate {passage}: {len(faces)} passage faces at ({gc[0]:.0f},{gc[1]:.0f}), axis out ({-d[0]:.2f},{-d[1]:.2f}); walks through for {desc}'
            gate_rows.append(f'{sid}\t{passage}\t{gc[0]:.2f}\t{gc[1]:.2f}\t{gc[2]:.2f}\t{-d[0]:.4f}\t{-d[1]:.4f}\t{"ok" if good else "BROKEN"}')
            if not good:
                broken.append((sid, passage, msg))
                print('BROKEN ' + msg)
            else:
                print('ok     ' + msg)
    with open(os.path.join(M, f'native_gates_{a.world}.tsv') if a.write else os.devnull, 'w', encoding='utf-8', newline='') as fh:
        fh.write(''.join(r + '\n' for r in gate_rows))
    print(f'{gates} gates, {len(broken)} broken')
    islanded = island_census(m, settlement_rows(M, a.world), a.navmesh_quad)
    corrupt = integrity(m)
    sys.exit(1 if broken or islanded or corrupt else 0)


def integrity(m, ne=None):
    """Edge integrity: every face's vertex (and, given ne, edge) indices in range, every edge on at most two faces
    (the engine's navmesh merge crashes at load on an edge with three: build 28, Native+0x3FFFC9). Returns the number
    of faults."""
    bad = 0
    if len(m.fv) and (m.fv.min() < 0 or m.fv.max() >= len(m.v)):
        bad += 1
        print(f'NAVMESH CORRUPT: face vertex indices out of range ({m.fv.min()}..{m.fv.max()}, {len(m.v)} vertices)')
    if ne is not None and len(m.fe) and (m.fe.min() < 0 or m.fe.max() >= ne):
        bad += 1
        print(f'NAVMESH CORRUPT: face edge indices out of range ({m.fe.min()}..{m.fe.max()}, {ne} edges)')
    use = np.bincount(m.fe[m.fe >= 0], minlength=int(m.fe.max()) + 1 if len(m.fe) else 0)
    over = np.nonzero(use > 2)[0]
    if len(over):
        bad += len(over)
        fs = np.nonzero(np.isin(m.fe, over))[0]
        face_of = np.repeat(np.arange(m.nf), m.count)
        print(f'NAVMESH CORRUPT: {len(over)} edges on more than two faces, at ' + ', '.join(
            f'({m.c[f, 0]:.0f},{m.c[f, 1]:.0f})' for f in sorted(set(face_of[fs].tolist()))[:12]))
    else:
        print('navmesh: every edge on at most two faces')
    return bad


def settlement_rows(M, world):
    """(id, kind, x, y, footprint radius) per settlement from native_settlements_<world>.tsv."""
    rows = []
    for line in open(os.path.join(M, f'native_settlements_{world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) >= 7:
            rows.append((f[0], f[1], float(f[2]), float(f[3]), float(f[6])))
    return rows


def components(m):
    """Connected component label per face over shared edges (union-find with pointer jumping, in numpy)."""
    src = np.repeat(np.arange(m.nf, dtype=np.int64), np.diff(m.nb_start)); dst = m.nb.astype(np.int64)
    keep = src < dst
    src, dst = src[keep], dst[keep]
    parent = np.arange(m.nf, dtype=np.int64)
    for _ in range(200):
        ra, rb = parent[src], parent[dst]
        lo, hi = np.minimum(ra, rb), np.maximum(ra, rb)
        if not (lo != hi).any():
            break
        np.minimum.at(parent, hi, lo)
        while True:
            pp = parent[parent]
            if (pp == parent).all():
                break
            parent = pp
    return parent


ISLAND_KINDS = ('town', 'castle', 'village', 'port')   # must be joined to their land's grid (ports from 2026-10-21); hideouts reported
JOINED_SHARE = 0.25                            # central faces on land for a settlement to count as joined
LAND_QUADS = 200                               # a component with this many 32 m grid quads is land (an island counts)


def island_census(m, rows, quad=32.0):
    """Every settlement's navmesh joined to its land's grid? (2026-10-21: ~130 settlements were islands -- their bridge
    strip joined nothing -- and gate_scan's 15 m gate walks never noticed.) A settlement's central authored faces must
    lie in a component holding at least LAND_QUADS grid quads; returns the towns, castles and villages that do not.
    rows: (id, kind, x, y, footprint radius) per settlement (settlement_rows); quad: the grid's quad size (--navmesh-quad),
    LAND_QUADS scaled to the same area."""
    comp = components(m)
    quad_size = float(quad)
    quad = (m.count == 4)
    if quad.any():
        q = np.nonzero(quad)[0]
        a_, c_ = m.v[m.fv[m.start[q]]], m.v[m.fv[m.start[q] + 2]]
        quad[q[np.abs(np.hypot(c_[:, 0] - a_[:, 0], c_[:, 1] - a_[:, 1]) - quad_size * 2 ** 0.5) > 1.0]] = False
    land = collections.Counter(comp[quad].tolist())
    land_quads = LAND_QUADS * (32.0 / quad_size) ** 2
    bad, warn = [], []
    for sid, kind, cx, cy, radius in rows:
        near = m.near((cx, cy), min(radius, 120.0))
        near = near[np.hypot(m.c[near, 0] - cx, m.c[near, 1] - cy) < min(radius, 120.0)]
        if not len(near):
            continue
        share = float(np.mean([land.get(int(c), 0) >= land_quads for c in comp[near]]))
        # Reachable when at least JOINED_SHARE of its central faces are on land: a scene's navmesh can be several pieces
        # (village_A8_2: two, half on land); a settlement cut off has none.
        if share < JOINED_SHARE:
            (bad if kind in ISLAND_KINDS else warn).append(f'{sid} ({kind}, {100 * share:.0f}% joined)')
    print(f'navmesh islands: {len(bad)} towns / castles / villages / ports cut off from their land' + (': ' + ', '.join(bad) if bad else '') +
          f'; {len(warn)} hideouts' + (': ' + ', '.join(warn) if warn else ''))
    return bad


if __name__ == '__main__':
    main()
