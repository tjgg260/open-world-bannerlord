"""A settlement's contribution to the world navmesh as a product the build cache keeps (World Architecture v2 part 5).

bake_settlement_navmesh adds each settlement's authored faces and bridge strip to the scene navmesh (a GridMesh) after
the grid. What one settlement adds depends only on its own scene and placement, the grid round it, and what earlier
neighbours' bridges changed on that grid (Carry). capture() records the vertices, edges and faces it appended in a
form free of the whole mesh's numbering: its own new items by local index, the grid's (and the carry's) by their
grid keys ('p', x, y, z). replay() appends them again -- numpy, no per-face Python -- with the same vertex, edge and
face order as building it, so the navmesh bytes are identical.
"""
import numpy as np

CELL = 512.0   # the carry's bucket size, m


class Carry:
    """What earlier settlements' bridges changed on the grid, the only state one settlement's bake hands the next:
    grid-keyed vertices and edges they made (v, e: key -> index) and the face counts of grid-keyed edges where they
    differ from the grid's own (n). A town and its port can share a grid hole edge: without the counts each gave it a
    face of its own -- a third (build 28's crash at load, Native+0x3FFFC9)."""

    def __init__(self):
        self.v, self.e, self.n = {}, {}, {}
        self._cells = {}

    @staticmethod
    def _cell(k):
        return int(k[1] // CELL), int(k[2] // CELL)

    def _index(self, kind, key, pkey):
        self._cells.setdefault(self._cell(pkey), set()).add((kind, key))

    def set_v(self, k, idx):
        if k not in self.v:
            self._index('v', k, k)
        self.v[k] = idx

    def set_e(self, ek, idx):
        if ek not in self.e:
            self._index('e', ek, ek[0])
        self.e[ek] = idx

    def set_n(self, ek, c):
        if ek not in self.n:
            self._index('n', ek, ek[0])
        self.n[ek] = c

    def within(self, x0, y0, x1, y1):
        """(v, e, n) entries whose grid keys lie in the box (both ends for edges)."""
        inside = lambda k: x0 - 1e-3 <= k[1] <= x1 + 1e-3 and y0 - 1e-3 <= k[2] <= y1 + 1e-3
        v, e, n = {}, {}, {}
        for cx in range(int(x0 // CELL) - 1, int(x1 // CELL) + 2):
            for cy in range(int(y0 // CELL) - 1, int(y1 // CELL) + 2):
                for kind, key in self._cells.get((cx, cy), ()):
                    if kind == 'v':
                        if inside(key):
                            v[key] = self.v[key]
                    elif inside(key[0]) and inside(key[1]):
                        (e if kind == 'e' else n)[key] = (self.e if kind == 'e' else self.n)[key]
        return v, e, n


def _is_p(k):
    return isinstance(k, tuple) and len(k) == 4 and k[0] == 'p'


def _is_pp(ek):
    return _is_p(ek[0]) and _is_p(ek[1])


def mark(navm):
    """Where the mesh's appended parts end now (before a settlement's bake)."""
    return len(navm.vertices), len(navm.edges), len(navm.faces)


def capture(navm, before, vseed, eseed, vmap, emap, edge_faces, counts0):
    """The settlement's appended items since `before` (mark()), as a product. vseed / eseed: the vertex and edge maps
    it was seeded with (grid window + carry); vmap / emap / edge_faces: the same after its bake; counts0: the grid's
    own face counts in its window. Returns None when something it appended refers to an item that has no grid key
    (then it is not cached)."""
    V0, E0, F0 = before
    gv, ge, gf = navm.vertices._count, navm.edges._count, navm.faces._count
    V1, E1, F1 = mark(navm)
    if V0 < gv or E0 < ge or F0 < gf:
        return None
    rev_v = {i: k for k, i in vseed.items() if _is_p(k)}
    rev_e = {i: k for k, i in eseed.items() if _is_pp(k)}
    newv = np.frombuffer(navm.vertices.extra.data, np.float64)[(V0 - gv) * 3:(V1 - gv) * 3].reshape(-1, 3).copy()
    newe = np.frombuffer(navm.edges.extra.data, np.int32)[(E0 - ge) * 6:(E1 - ge) * 6].reshape(-1, 6).copy()
    fs = navm.faces.extra
    if F1 > F0:
        s0 = fs.start[F0 - gf]
        data = np.frombuffer(fs.data, np.int32)[s0:].copy()
        starts = np.frombuffer(fs.start, np.int64)[F0 - gf:F1 - gf] - s0
    else:
        data, starts = np.zeros(0, np.int32), np.zeros(0, np.int64)
    vkeys, vk_index, ekeys, ek_index = [], {}, [], {}

    def enc_v(x):
        x = np.asarray(x, np.int64)
        out = x - V0
        old = np.nonzero(x < V0)[0]
        for k in old:
            key = rev_v.get(int(x[k]))
            if key is None:
                raise KeyError(int(x[k]))
            if key not in vk_index:
                vk_index[key] = len(vkeys); vkeys.append(key)
            out[k] = -1 - vk_index[key]
        return out

    def enc_e(x):
        x = np.asarray(x, np.int64)
        out = x - E0
        old = np.nonzero(x < E0)[0]
        for k in old:
            key = rev_e.get(int(x[k]))
            if key is None:
                raise KeyError(int(x[k]))
            if key not in ek_index:
                ek_index[key] = len(ekeys); ekeys.append(key)
            out[k] = -1 - ek_index[key]
        return out
    try:
        n = data[starts].astype(np.int64)
        lead = np.repeat(np.cumsum(n) - n, n)
        vpos = np.repeat(starts + 1, n) + (np.arange(int(n.sum())) - lead)
        epos = vpos + np.repeat(n, n)
        fdata = data.astype(np.int64)
        fdata[vpos] = enc_v(data[vpos])
        fdata[epos] = enc_e(data[epos])
        edata = newe.astype(np.int64)
        edata[:, 1] = enc_v(newe[:, 1])
        edata[:, 2] = enc_v(newe[:, 2])
        dv = {k: int(enc_v([i])[0]) for k, i in vmap.items() if _is_p(k) and k not in vseed}
        de = {k: int(enc_e([i])[0]) for k, i in emap.items() if _is_pp(k) and k not in eseed}
    except KeyError:
        return None
    dn = {k: c for k, c in edge_faces.items() if _is_pp(k) and c != counts0.get(k)}
    return dict(v=newv, e=edata.astype(np.int32), f=fdata.astype(np.int32), starts=starts, vpos=vpos, epos=epos,
                vkeys=vkeys, ekeys=ekeys, dv=dv, de=de, dn=dn)


def resolve(navm, prod, carry, nq):
    """The current vertex and edge ids of a product's grid keys (the carry's, else the grid's), or None if one is
    missing (the product is then rebuilt)."""
    vs = []
    for k in prod['vkeys']:
        i = carry.v.get(k)
        if i is None:
            i = navm.vertex_at(int(round(k[1] / nq)), int(round(k[2] / nq)))
        if i is None:
            return None
        vs.append(i)
    vid = {k: i for k, i in zip(prod['vkeys'], vs)}
    es = []
    for ek in prod['ekeys']:
        i = carry.e.get(ek)
        if i is None:
            a_, b_ = vid.get(ek[0]), vid.get(ek[1])
            if a_ is None:
                a_ = carry.v.get(ek[0], navm.vertex_at(int(round(ek[0][1] / nq)), int(round(ek[0][2] / nq))))
            if b_ is None:
                b_ = carry.v.get(ek[1], navm.vertex_at(int(round(ek[1][1] / nq)), int(round(ek[1][2] / nq))))
            i = navm.edge_between(a_, b_)
        if i is None:
            return None
        es.append(i)
    return np.asarray(vs, np.int64), np.asarray(es, np.int64)


def replay(navm, prod, ids, carry):
    """Appends a product's items (ids from resolve()) and hands its grid changes to the carry."""
    V0, E0, _ = mark(navm)
    vs, es = ids

    def dec(x, base, seed):
        x = np.asarray(x, np.int64)
        return np.where(x >= 0, x + base, seed[np.clip(-1 - x, 0, max(len(seed) - 1, 0))] if len(seed) else x + base)
    xv = navm.vertices.extra
    if len(prod['v']):
        xv.data.frombytes(np.ascontiguousarray(prod['v'], np.float64).tobytes())
        xv.n += len(prod['v'])
    xe = navm.edges.extra
    if len(prod['e']):
        e = prod['e'].astype(np.int64)
        e[:, 1] = dec(e[:, 1], V0, vs)
        e[:, 2] = dec(e[:, 2], V0, vs)
        xe.data.frombytes(e.astype('<i4').tobytes())
        xe.n += len(e)
    fs = navm.faces.extra
    if len(prod['starts']):
        f = prod['f'].astype(np.int64)
        f[prod['vpos']] = dec(f[prod['vpos']], V0, vs)
        f[prod['epos']] = dec(f[prod['epos']], E0, es)
        base = len(fs.data)
        fs.data.frombytes(f.astype('<i4').tobytes())
        fs.start.frombytes((prod['starts'] + base).astype('<i8').tobytes())
    for k, x in prod['dv'].items():
        carry.set_v(k, int(x + V0 if x >= 0 else vs[-1 - x]))
    for k, x in prod['de'].items():
        carry.set_e(k, int(x + E0 if x >= 0 else es[-1 - x]))
    for k, c in prod['dn'].items():
        carry.set_n(k, c)
