"""The world builder's scene navmesh grid as arrays (tools/design/BIGGER_MAP_PLAN.md step 1: a builder that fits the
laptop's RAM).

gen_tile.grid_to_navmesh keeps every grid face as a dict with two lists, every vertex and edge as a tuple, and two
dicts to find them again: about 850 bytes a face held (1.1 KB at peak) and ~60 s per million faces. The whole War Sails
map's grid is ~1.15 M faces, 1.5x scale ~2.6 M, and the settlement bake then builds whole-map vertex and edge dicts on
top. GridMesh holds the same grid in NumPy arrays (~60 bytes a face) and builds it in seconds; faces, vertices and edges
added later (the settlement and siege-layer bake: settlement_nav._add_face) go to plain lists after the grid, exactly
as they do on a NavMesh. The bytes written are identical to nmg.write of gen_tile.grid_to_navmesh plus the same
appends (same vertex, edge and face order) -- test_grid_mesh.py checks that.

API used by build_native_scene: GridMesh.build(...); .vertices / .edges / .faces (len, append, indexing, iteration);
.vertex_at(i, j) and .edge_between(a, b) for the bake's grid lookups; .edge_face_counts(); .to_bytes(version,
prefixed) (nmg.write calls it).
"""
import math, struct
from array import array
import numpy as np

FACE_NMG8 = np.dtype([('n', '<i4'), ('v', '<i4', (4,)), ('e', '<i4', (4,)), ('ints', '<i4', (5,)), ('flag', 'u1')])


class _Seq:
    """A grid prefix (built on access from arrays) followed by a list of appended items."""

    def __init__(self, count, item):
        self._count, self._item, self.extra = count, item, []

    def __len__(self):
        return self._count + len(self.extra)

    def append(self, x):
        self.extra.append(x)

    def __getitem__(self, k):
        if isinstance(k, slice):
            return [self[i] for i in range(*k.indices(len(self)))]
        if k < 0:
            k += len(self)
        return self._item(k) if k < self._count else self.extra[k - self._count]

    def __iter__(self):
        for k in range(self._count):
            yield self._item(k)
        yield from self.extra


class _PackedVertices(_Seq):
    """Appended vertices as doubles, three a vertex (exactly the values the old lists held): 24 B instead of ~100."""

    def __init__(self, count, item):
        super().__init__(count, item)
        self.extra = _Packed(array('d'), 3, lambda a, o: (a[o], a[o + 1], a[o + 2]))

    def append(self, x):
        self.extra.data.extend(x)
        self.extra.n += 1


class _PackedEdges(_Seq):
    """Appended edges as six ints: 24 B instead of ~110."""

    def __init__(self, count, item):
        super().__init__(count, item)
        self.extra = _Packed(array('i'), 6, lambda a, o: tuple(a[o:o + 6]))

    def append(self, e):
        e = tuple(e)
        self.extra.data.extend(e[:6] + (0,) * (6 - len(e)))
        self.extra.n += 1


class _PackedFaces(_Seq):
    """Appended faces (the settlement and siege bake: ~3.8 M on the whole map) as one int array -- n, verts, edges, the
    5 ints, flag -- plus offsets: ~70 B a face instead of ~850 for dict + lists + tuple."""

    def __init__(self, count, item):
        super().__init__(count, item)
        self.extra = _FaceStore()

    def append(self, f):
        self.extra.add(f)


class _Packed:
    """Fixed-width records in one typed array, read back as tuples."""

    def __init__(self, data, width, read):
        self.data, self.width, self.read, self.n = data, width, read, 0

    def __len__(self):
        return self.n

    def __getitem__(self, k):
        if k < 0:
            k += self.n
        if not 0 <= k < self.n:
            raise IndexError(k)
        return self.read(self.data, k * self.width)

    def __iter__(self):
        for k in range(self.n):
            yield self.read(self.data, k * self.width)


class _FaceStore:
    def __init__(self):
        self.data, self.start = array('i'), array('q')

    def add(self, f):
        self.start.append(len(self.data))
        v, e = f['verts'], f['edges']
        self.data.append(len(v))
        self.data.extend(v)
        self.data.extend(e)
        self.data.extend(f['ints'])
        self.data.append(f['flag'])

    def __len__(self):
        return len(self.start)

    def __getitem__(self, k):
        if k < 0:
            k += len(self.start)
        o = self.start[k]
        n = self.data[o]
        d = self.data
        return dict(verts=list(d[o + 1:o + 1 + n]), edges=list(d[o + 1 + n:o + 1 + 2 * n]),
                    ints=tuple(d[o + 1 + 2 * n:o + 6 + 2 * n]), flag=d[o + 6 + 2 * n])

    def __iter__(self):
        for k in range(len(self.start)):
            yield self[k]

    def edge_ids(self):
        d = self.data
        for o in self.start:
            n = d[o]
            yield from d[o + 1 + n:o + 1 + 2 * n]

    def records(self):
        """Each face's bytes as the navmesh file has them."""
        d = self.data
        for o in self.start:
            n = d[o]
            rec = d[o:o + 6 + 2 * n]
            yield rec.tobytes() + bytes([d[o + 6 + 2 * n]])


class GridMesh:
    """A NavMesh-compatible scene navmesh whose grid part lives in arrays."""

    @staticmethod
    def kept_quads(heights, quad, walkable=None, max_slope_deg=40.0):
        """(res, res) bool per quad (j, i): the quads build() makes faces of -- walkable and not steeper than
        max_slope_deg. The settlements' bridge strips use the same mask, so their grid side lands on real grid edges
        (a quad dropped for its slope left 'hole edges' that were not in the grid: ~130 settlements an island, 2026-10-21)."""
        H = np.asarray(heights, dtype=np.float64)
        max_rise = math.tan(math.radians(max_slope_deg)) * quad
        c00, c10, c11, c01 = H[:-1, :-1], H[:-1, 1:], H[1:, 1:], H[1:, :-1]
        rise = np.maximum(np.maximum(c00, c10), np.maximum(c11, c01)) - np.minimum(np.minimum(c00, c10), np.minimum(c11, c01))
        keep = ~(rise > max_rise * 1.42)
        if walkable is not None:
            keep &= np.asarray(walkable, dtype=bool)
        return keep

    @classmethod
    def build(cls, heights, quad, walkable=None, max_slope_deg=40.0, group_id=0, border_group=None, trailer=b''):
        """heights: (res+1, res+1) array, rows y, columns x (as gen_tile.grid_to_navmesh's row-major list). walkable:
        (res, res) bool per quad (j, i), or None. Same faces, order and ids as gen_tile.grid_to_navmesh."""
        H = np.asarray(heights, dtype=np.float64)
        n = H.shape[0]
        res = n - 1
        keep = cls.kept_quads(H, quad, walkable, max_slope_deg)
        jj, ii = np.nonzero(keep)                      # j-major, i inner: the old loop's order
        k00 = jj.astype(np.int64) * n + ii
        corners = np.stack([k00, k00 + 1, k00 + n + 1, k00 + n], 1)   # CCW: (i,j) (i+1,j) (i+1,j+1) (i,j+1)
        F = len(jj)
        m = cls()
        m.trailer = trailer
        m.n, m.quad = n, quad
        # Vertices numbered by first use, as vid() did.
        flat = corners.ravel()
        uniq, first, inv = np.unique(flat, return_index=True, return_inverse=True)
        order = np.argsort(first, kind='stable')
        vid_of = np.empty(len(uniq), np.int32)
        vid_of[order] = np.arange(len(uniq), dtype=np.int32)
        fv = vid_of[inv].reshape(F, 4)
        vkey = uniq[order]                             # grid key of each vertex id
        vi, vj = vkey % n, vkey // n
        m.gv = np.stack([vi * quad, vj * quad, H.ravel()[vkey]], 1).astype(np.float32)
        m.grid_vid = np.full(n * n, -1, np.int32)
        m.grid_vid[vkey] = np.arange(len(vkey), dtype=np.int32)
        # Edges numbered by first use, oriented as first used, as eid() did.
        a = fv
        b = np.roll(fv, -1, axis=1)
        lo, hi = np.minimum(a, b).astype(np.int64), np.maximum(a, b).astype(np.int64)
        ekey = (lo * len(vkey) + hi).ravel()
        euniq, efirst, einv = np.unique(ekey, return_index=True, return_inverse=True)
        eorder = np.argsort(efirst, kind='stable')
        eid_of = np.empty(len(euniq), np.int32)
        eid_of[eorder] = np.arange(len(euniq), dtype=np.int32)
        fe = eid_of[einv].reshape(F, 4)
        firsts = efirst[eorder]
        ge = np.full((len(euniq), 6), -1, np.int32)
        ge[:, 1] = a.ravel()[firsts]
        ge[:, 2] = b.ravel()[firsts]
        ge[:, 5] = 0
        m.ge = ge
        ekey_by_id = ekey[firsts]                      # edge id -> key, for edge_between (kept sorted)
        srt = np.argsort(ekey_by_id, kind='stable')
        m._ekeys, m._eids = ekey_by_id[srt], srt.astype(np.int32)
        del flat, uniq, first, inv, order, ekey, euniq, efirst, einv, eorder, ekey_by_id, srt, corners, lo, hi
        m.gfv, m.gfe = fv.astype(np.int32), fe
        g = np.full(F, group_id, np.int32)
        if border_group is not None:
            g[(ii == 0) | (ii == res - 1) | (jj == 0) | (jj == res - 1)] = border_group
        m.gfints = np.zeros((F, 5), np.int32)
        m.gfints[:, 0] = 2
        m.gfints[:, 2] = g
        m.gfints[:, 4] = -1
        m.vertices = _PackedVertices(len(m.gv), lambda k: tuple(float(x) for x in m.gv[k]))
        m.edges = _PackedEdges(len(m.ge), lambda k: tuple(int(x) for x in m.ge[k]))
        m.faces = _PackedFaces(F, lambda k: dict(verts=[int(x) for x in m.gfv[k]], edges=[int(x) for x in m.gfe[k]],
                                         ints=tuple(int(x) for x in m.gfints[k]), flag=0))
        return m

    # ---- lookups the settlement bake needs (they replace its whole-map dicts)

    def vertex_at(self, i, j):
        """The vertex id at grid point (i, j), or None."""
        if not (0 <= i < self.n and 0 <= j < self.n):
            return None
        v = int(self.grid_vid[j * self.n + i])
        return v if v >= 0 else None

    def edge_between(self, a, b):
        """The grid edge id between vertex ids a and b (either order), or None."""
        if a is None or b is None or a >= len(self.gv) or b >= len(self.gv):
            return None
        lo, hi = (a, b) if a < b else (b, a)
        key = lo * len(self.gv) + hi
        k = int(np.searchsorted(self._ekeys, key))
        return int(self._eids[k]) if k < len(self._ekeys) and self._ekeys[k] == key else None

    def edge_face_counts(self):
        """Faces per edge (the bake's np.bincount over every face's edges)."""
        counts = np.bincount(self.gfe.ravel(), minlength=len(self.edges)).astype(np.int64)
        if len(counts) < len(self.edges):
            counts = np.concatenate([counts, np.zeros(len(self.edges) - len(counts), np.int64)])
        for e in self.faces.extra.edge_ids():
            counts[e] += 1
        return counts

    # ---- writing (nmg.write delegates here)

    def to_bytes(self, version=b'NMG9', prefixed=True):
        ew = 6 if version == b'NMG9' else 5
        out = bytearray(version)
        out += struct.pack('<I', len(self.vertices))
        out += self.gv.astype('<f4').tobytes()
        if self.vertices.extra.n:
            out += np.frombuffer(self.vertices.extra.data, np.float64).astype('<f4').tobytes()
        out += struct.pack('<I', len(self.edges))
        out += np.ascontiguousarray(self.ge[:, :ew]).astype('<i4').tobytes()
        if self.edges.extra.n:
            out += np.frombuffer(self.edges.extra.data, np.int32).reshape(-1, 6)[:, :ew].astype('<i4').tobytes()
        out += struct.pack('<I', len(self.faces))
        if ew == 5:
            rec = np.zeros(len(self.gfv), FACE_NMG8)
            rec['n'] = 4
            rec['v'] = self.gfv
            rec['e'] = self.gfe
            rec['ints'] = self.gfints
            out += rec.tobytes()
        else:
            for k in range(len(self.gfv)):
                out += struct.pack('<i', 4) + self.gfv[k].astype('<i4').tobytes() + self.gfe[k].astype('<i4').tobytes()
                out += self.gfints[k].astype('<i4').tobytes() + b'\x00'
        for rec in self.faces.extra.records():
            out += rec
        out += self.trailer
        return struct.pack('<I', len(out)) + bytes(out) if prefixed else bytes(out)
