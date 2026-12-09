"""People's places and paths (R-140; design: shared notes roadmap/R140_DESIGN.md). Computed checks on a built world's own
files, no pictures and no game:

  P1  walkable: every people spot of native_spots_<w>.tsv passes the game's own navmesh test (SettlementPeople.UsableSpots:
      a face at z + 0.5 with |nz - z| <= 1.2; a role-bearing sp_* spot off the mesh is moved to a face within 3 m, the
      others are dropped: the post, seat or work spot is never used).
  N3  islands and stacked copies: a spot on a face that is not the land's component has no path to the road or its home;
      a component lying 0-5 cm over the land's faces with no shared vertex is a stacked copy (the raid scenes' two
      navmeshes, 2026-11-29: 7 villages on vc11, fixed in the builder on claude/r-140-raid-nav).

The walk graph is the scene navmesh (SceneObj/<w>/navmesh.bin) as faces joined by shared edges, as the engine paths over
it. Runtime navmesh (interior rooms, breaches) is not in the file: spots that need it are counted apart.

  python -I people.py <module dir> <world> [--seed] [--out people_findings.tsv]

--seed runs the seeded faults (each rule must catch every one it is given) before the rules, and exits 1 on a miss."""
import argparse
import collections
import math
import os
import struct
import sys
from array import array

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import gate_scan  # noqa: E402
import rnm  # noqa: E402
from rules import Result  # noqa: E402

NL, TAB = chr(10), chr(9)

# SettlementPeople.UsableSpots (SettlementPeople.cs:1052-1100): the face test and the role spots' 3 m move.
PROBE_UP, PROBE_DZ, MOVE_R = 0.5, 1.2, 3.0
# Role-less tags (SettlementPeople.cs:1084): off the mesh they are dropped, not moved.
ROLELESS = ('sp_guard', 'sp_guard_unarmed', 'sp_notable', 'sp_npc_wait')
STACK_TOL = 0.02          # m, 2D: a face centroid on a land face's centroid
STACK_SHARE = 0.5         # a component with at least this share of its faces on land faces is a stacked copy
STACK_MIN = 20            # faces: smaller components are judged as islands only


class Nav:
    """The scene navmesh as arrays (vertices, per face its corners in CSR, face ids), with the edge adjacency, the
    components and the land component (the largest). Built from a raw navmesh body or from arrays (tests, seeds)."""

    GRID = gate_scan.Mesh.GRID
    near = gate_scan.Mesh.near

    def __init__(self, v, count, fv, fe, ids):
        self.v = np.asarray(v, dtype=np.float64).reshape(-1, 3)
        self.count = np.asarray(count, dtype=np.int64)
        self.fv = np.asarray(fv, dtype=np.int64)
        self.fe = np.asarray(fe, dtype=np.int64)
        self.id = np.asarray(ids, dtype=np.int64)
        self.nf = len(self.count)
        self.start = np.concatenate([[0], np.cumsum(self.count)[:-1]]).astype(np.int64)
        face_of = np.repeat(np.arange(self.nf), self.count)
        self.face_of = face_of
        self.c = np.zeros((self.nf, 3))
        np.add.at(self.c, face_of, self.v[self.fv])
        self.c /= self.count[:, None]
        order = np.argsort(self.fe, kind='stable')
        e_sorted, f_sorted = self.fe[order], face_of[order]
        same = e_sorted[1:] == e_sorted[:-1]
        a, b = f_sorted[:-1][same], f_sorted[1:][same]
        src, dst = np.concatenate([a, b]), np.concatenate([b, a])
        o2 = np.argsort(src, kind='stable')
        self.nb = dst[o2]
        self.nb_start = np.searchsorted(src[o2], np.arange(self.nf + 1))
        self.comp = gate_scan.components(self)
        cnt = collections.Counter(self.comp.tolist())
        self.sizes = cnt
        self.land = cnt.most_common(1)[0][0] if cnt else -1

    @classmethod
    def from_raw(cls, raw):
        m = gate_scan.Mesh(raw)
        return cls(m.v, m.count, m.fv, m.fe, m.id)

    @classmethod
    def read(cls, module_dir, world):
        return cls.from_raw(rnm.read(os.path.join(module_dir, 'SceneObj', world, 'navmesh.bin')))

    def corners(self, f):
        return self.v[self.fv[self.start[f]:self.start[f] + self.count[f]]]

    def under(self, x, y, z, r=6.0):
        """Every face whose 2D outline holds (x, y), as (face, z - plane z), nearest in height first."""
        out = []
        for f in self.near((x, y), r):
            vs = self.corners(f)
            a = vs[:, :2]
            b = np.roll(a, -1, 0)
            cr = (b[:, 0] - a[:, 0]) * (y - a[:, 1]) - (b[:, 1] - a[:, 1]) * (x - a[:, 0])
            if not ((cr >= -1e-6).all() or (cr <= 1e-6).all()):
                continue
            n = np.cross(vs[1] - vs[0], vs[2] - vs[0])
            if abs(n[2]) < 1e-9:
                continue
            out.append((int(f), float(z - (vs[0][2] - (n[0] * (x - vs[0][0]) + n[1] * (y - vs[0][1])) / n[2]))))
        out.sort(key=lambda t: abs(t[1]))
        return out

    def near_face(self, x, y, z, r, dz=2.0):
        """A face (its centroid) within r m in 2D and dz in height, or None: the move a role spot gets."""
        best = None
        for f in self.near((x, y), r + 6.0):
            d = math.hypot(self.c[f, 0] - x, self.c[f, 1] - y)
            if d <= r + 2.0 and abs(self.c[f, 2] - z) <= dz and (best is None or d < best[1]):
                best = (int(f), d)
        return best

    def stacked(self, tol=STACK_TOL):
        """{component: (faces, faces on a land face)} for every component but the land's: how much of it lies on the
        land's own faces (centroids within tol in 2D, z within 0.3 m)."""
        k = lambda c: np.round(c[:, 0] / tol).astype(np.int64) * 1_000_000_007 + np.round(c[:, 1] / tol).astype(np.int64)
        land = np.nonzero(self.comp == self.land)[0]
        lk = k(self.c[land])
        order = np.argsort(lk)
        lks = lk[order]
        out = {}
        for comp, n in self.sizes.items():
            if comp == self.land:
                continue
            fs = np.nonzero(self.comp == comp)[0]
            ik = k(self.c[fs])
            pos = np.clip(np.searchsorted(lks, ik), 0, max(0, len(lks) - 1))
            hit = (lks[pos] == ik) if len(lks) else np.zeros(len(fs), bool)
            if hit.any():
                hz = np.abs(self.c[land[order[pos[hit]]], 2] - self.c[fs[hit], 2]) < 0.3
                hit[np.nonzero(hit)[0][~hz]] = False
            out[comp] = (int(n), int(hit.sum()))
        return out

    def with_copy(self, faces):
        """A new Nav with the given faces copied in place on fresh vertices and edges (no shared vertex): the seeded
        stacked copy (N3)."""
        faces = np.asarray(sorted(set(int(f) for f in faces)), dtype=np.int64)
        idx = np.concatenate([np.arange(self.start[f], self.start[f] + self.count[f]) for f in faces])
        old_v = np.unique(self.fv[idx])
        vmap = {int(o): len(self.v) + i for i, o in enumerate(old_v)}
        old_e = np.unique(self.fe[idx])
        emap = {int(o): int(self.fe.max()) + 1 + i for i, o in enumerate(old_e)}
        v = np.concatenate([self.v, self.v[old_v]])
        fv = np.concatenate([self.fv, np.array([vmap[int(x)] for x in self.fv[idx]], dtype=np.int64)])
        fe = np.concatenate([self.fe, np.array([emap[int(x)] for x in self.fe[idx]], dtype=np.int64)])
        return Nav(v, np.concatenate([self.count, self.count[faces]]), fv, fe, np.concatenate([self.id, self.id[faces]]))


def read_spots(module_dir, world):
    """native_spots_<w>.tsv rows: dict(sid, x, y, z, fx, fy, tags, set, name, row)."""
    out = []
    for i, line in enumerate(open(os.path.join(module_dir, f'native_spots_{world}.tsv'), encoding='utf-8')):
        f = line.rstrip(NL).split(TAB)
        if len(f) < 9:
            continue
        try:
            out.append(dict(sid=f[0], x=float(f[1]), y=float(f[2]), z=float(f[3]), fx=float(f[4]), fy=float(f[5]),
                            tags=f[6], set=f[7], name=f[8], row=i))
        except ValueError:
            continue
    return out


def is_parent(s):
    """A set's parent row (the set's own entity, not a place anyone stands): named as its set and ending _set."""
    return s['name'] == s['set'] and s['name'].endswith('_set')


def kind_of(name):
    return name.rstrip('0123456789_')


def p1(spots, nav):
    """P1 walkable, by the game's own test. Severity 'finding' until the native baseline (each settlement's own TaleWorlds
    scene, the same test) says which spots were authored off the mesh."""
    r = Result('P1', "people spots on the navmesh (the game's own test: a face within 1.2 m, role spots moved up to 3 m)")
    for s in spots:
        if is_parent(s):
            r.exempt('set parent')
            continue
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        key = f"{s['sid']}:{s['row']}"
        place = f"({s['x']:.1f},{s['y']:.1f},{s['z']:.1f})"
        u = [t for t in nav.under(s['x'], s['y'], s['z'] + PROBE_UP) if abs(t[1] - PROBE_UP) <= PROBE_DZ]
        if u:
            continue
        name = s['name']
        if name.startswith('sp_') and kind_of(name) not in ROLELESS:
            mv = nav.near_face(s['x'], s['y'], s['z'], MOVE_R)
            if mv is not None:
                r.add('finding', f"{name} ({s['sid']})", place, f'off the navmesh: the game moves it {mv[1]:.1f} m to a face', key=key)
                continue
        r.add('finding', f"{name} ({s['sid']})", place, 'off the navmesh: the game drops it (never used)', key=key)
    r.notes.append('severity finding, not fail: the native baseline (R140_DESIGN.md P1) is not in yet')
    return r


def n3(spots, nav):
    """N3: stacked copies (fail) and spots whose every face under them is off the land component (fail; one face of a
    stacked pair under a spot: the engine may pick either, so the spot fails too)."""
    r = Result('N3', 'people spots joined to the land; no navmesh stacked over itself')
    st = nav.stacked()
    copies = {c for c, (n, on) in st.items() if n >= STACK_MIN and on >= STACK_SHARE * n}
    for c in sorted(copies, key=lambda c: -st[c][0]):
        fs = np.nonzero(nav.comp == c)[0]
        lo, hi = nav.c[fs].min(0), nav.c[fs].max(0)
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        r.add('fail', f'navmesh component {c} ({st[c][0]} faces)', f'({lo[0]:.0f}-{hi[0]:.0f},{lo[1]:.0f}-{hi[1]:.0f})',
              f'a stacked copy: {st[c][1]} of its {st[c][0]} faces lie on the land\'s own faces, sharing no edge', key=f'stack:{int(lo[0])},{int(lo[1])}')
    for s in spots:
        if is_parent(s):
            r.exempt('set parent')
            continue
        u = [t for t in nav.under(s['x'], s['y'], s['z'] + PROBE_UP) if abs(t[1] - PROBE_UP) <= PROBE_DZ]
        if not u:
            r.exempt('off the navmesh (P1)')
            continue
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        comps = {int(nav.comp[f]) for f, _ in u}
        if nav.land in comps and not comps & copies:
            continue
        place = f"({s['x']:.1f},{s['y']:.1f},{s['z']:.1f})"
        key = f"{s['sid']}:{s['row']}"
        if comps & copies:
            r.add('fail', f"{s['name']} ({s['sid']})", place, 'on a stacked navmesh copy: the engine may put the person on '
                  'faces that lead nowhere', key=key)
        else:
            c = min(comps, key=lambda c: -nav.sizes[c])
            r.add('fail', f"{s['name']} ({s['sid']})", place, f'on a navmesh island of {nav.sizes[c]} faces: no path to the land', key=key)
    return r


def seed(spots, nav, n=40, rng_seed=140):
    """Seeded faults with known answers; returns [(rule, given, caught, line)].
    - P1: n spots that pass lifted 5 m (no face within reach): each must become a 'drops it' finding.
    - N3: one settlement's faces copied in place (the raid-scene defect): a stacked-copy fail, and its spots fail."""
    out = []
    rng = np.random.default_rng(rng_seed)
    ok = [s for s in spots if not is_parent(s)
          and any(abs(t[1] - PROBE_UP) <= PROBE_DZ for t in nav.under(s['x'], s['y'], s['z'] + PROBE_UP))]
    pick = [ok[i] for i in rng.choice(len(ok), min(n, len(ok)), replace=False)]
    lifted = [dict(s, z=s['z'] + 5.0, row=f"seed{s['row']}") for s in pick]
    r = p1(lifted, nav)
    caught = sum(1 for f in r.findings if 'drops it' in f['text'])
    out.append(('P1', len(lifted), caught, f'P1 seeded: {caught} of {len(lifted)} lifted spots caught'))
    # N3: the land faces under one settlement's spots, copied.
    by = collections.defaultdict(list)
    for s in ok:
        by[s['sid']].append(s)
    sid = sorted(by, key=lambda k: -len(by[k]))[min(3, len(by) - 1)] if by else None
    if sid:
        xs = np.array([[s['x'], s['y']] for s in by[sid]])
        cx, cy = xs.mean(0)
        rad = float(np.max(np.hypot(xs[:, 0] - cx, xs[:, 1] - cy))) + 5.0
        fs = [f for f in nav.near((cx, cy), rad) if nav.comp[f] == nav.land and math.hypot(nav.c[f, 0] - cx, nav.c[f, 1] - cy) <= rad]
        seeded = nav.with_copy(fs)
        r3 = n3(by[sid], seeded)
        before = {f['id'] for f in n3([], nav).findings}            # the world's own copies are not the seed's
        stacks = sum(1 for f in r3.findings if f['id'].startswith('N3:stack:') and f['id'] not in before)
        on = sum(1 for f in r3.findings if 'stacked navmesh copy' in f['text'])
        out.append(('N3', 1, min(1, stacks), f'N3 seeded: {sid} faces copied ({len(fs)}): {stacks} stacked copy found, '
                    f'{on} of {len(by[sid])} of its spots on it'))
    return out


def write_findings(path, results):
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(TAB.join(('rule', 'sev', 'id', 'obj', 'place', 'text')) + NL)
        for r in results:
            for f in r.findings + r.unjudged:
                fh.write(TAB.join(str(f[k]) for k in ('rule', 'sev', 'id', 'obj', 'place', 'text')) + NL)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('world')
    ap.add_argument('--seed', action='store_true')
    ap.add_argument('--out', default=None)
    a = ap.parse_args()
    nav = Nav.read(a.module_dir, a.world)
    spots = read_spots(a.module_dir, a.world)
    print(f'{a.world}: {nav.nf:,} navmesh faces, {len(nav.sizes)} components (land {nav.sizes[nav.land]:,}); {len(spots):,} spots', flush=True)
    miss = 0
    if a.seed:
        for rule, given, caught, line in seed(spots, nav):
            print(('PASS ' if caught == given else 'MISS ') + line, flush=True)
            miss += caught != given
    results = [p1(spots, nav), n3(spots, nav)]
    for r in results:
        print(r.line())
        kinds = collections.Counter((f['sev'], f['text'].split(':')[0]) for f in r.findings)
        for (sev, t), c in kinds.most_common(6):
            print(f'    {c:6d} {sev:8s} {t}')
    out = a.out or os.path.join(os.getcwd(), f'people_findings_{a.world}.tsv')
    write_findings(out, results)
    print(f'-> {out}')
    return 1 if miss else 0


if __name__ == '__main__':
    sys.exit(main())
