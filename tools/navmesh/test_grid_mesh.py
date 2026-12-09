"""GridMesh writes the same bytes as gen_tile.grid_to_navmesh + nmg.write, with faces appended the settlement-bake way.

Usage: python -I test_grid_mesh.py [--big]   (--big also times a 1,500 x 1,500 grid both ways)
"""
import os, random, sys, time, tracemalloc
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
import gen_tile, nmg, grid_mesh  # noqa: E402
import settlement_nav  # noqa: E402


def grid(res, seed, holes=True, steep=True):
    rng = np.random.default_rng(seed)
    H = rng.random((res + 1, res + 1)) * 2.0
    if steep:
        H[res // 3, :] += 80.0                 # a cliff row: its quads are left out by the slope rule
    dry = np.ones((res + 1, res + 1), bool)
    if holes:
        dry[res // 2:res // 2 + 7, res // 4:res // 4 + 9] = False   # a lake
        dry[rng.random((res + 1, res + 1)) < 0.02] = False          # scattered wet points
    return H.astype(np.float32), dry


def appends(m, nq, vget, eget, seed):
    """A few faces the bake's way: pre-seeded vertex / edge maps for a window of grid points, then _add_face with keys."""
    rng = random.Random(seed)
    key = lambda i, j: ('p', round(i * nq, 3), round(j * nq, 3))
    vmap, emap = {}, {}
    for j in range(2, 12):
        for i in range(2, 12):
            a = vget(i, j)
            if a is None:
                continue
            vmap[key(i, j)] = a
            for i2, j2 in ((i + 1, j), (i, j + 1)):
                b = vget(i2, j2)
                k = eget(a, b) if b is not None else None
                if k is not None:
                    emap[tuple(sorted((key(i, j), key(i2, j2))))] = k
    m._edge_faces, m._face_keys = {}, set()
    added = 0
    for t in range(40):
        i, j = rng.randrange(2, 11), rng.randrange(2, 11)
        # A triangle from two grid points and a new point beside them; its grid edge may already have two faces.
        pts = [(i * nq, j * nq, 1.0), ((i + 1) * nq, j * nq, 1.0), ((i + 0.5) * nq, (j - 0.4) * nq, 1.5 + t * 0.01)]
        keys = [key(i, j), key(i + 1, j), ('n', t)]
        if settlement_nav._add_face(m, pts, vmap, emap, (2, 0, 7, 0, -1), keys=keys):
            added += 1
    del m._edge_faces, m._face_keys
    return added


def compare(res, seed, nq=16.0, border=None, version=b'NMG8', with_appends=True):
    H, dry = grid(res, seed)
    walk_mask = dry[:-1, :-1] & dry[:-1, 1:] & dry[1:, :-1] & dry[1:, 1:]
    walk = lambda i, j: bool(dry[j, i] and dry[j, i + 1] and dry[j + 1, i] and dry[j + 1, i + 1])
    old = gen_tile.grid_to_navmesh(H.astype(np.float64).ravel().tolist(), res, nq, 0, walkable=walk, border_group=border)
    new = grid_mesh.GridMesh.build(H, nq, walkable=walk_mask, border_group=border, trailer=old.trailer)
    n_old = n_new = 0
    if with_appends:
        vidx = {(int(round(x / nq)), int(round(y / nq))): k for k, (x, y, z) in enumerate(old.vertices)}
        eidx = {(min(e[1], e[2]), max(e[1], e[2])): k for k, e in enumerate(old.edges)}
        n_old = appends(old, nq, lambda i, j: vidx.get((i, j)), lambda a, b: eidx.get((min(a, b), max(a, b))), seed)
        n_new = appends(new, nq, new.vertex_at, new.edge_between, seed)
    b_old = nmg.write(old, version=version, prefixed=False)
    b_new = nmg.write(new, version=version, prefixed=False)
    counts_old = np.bincount([e for f in old.faces for e in f['edges']], minlength=len(old.edges))
    counts_new = new.edge_face_counts()
    ok = b_old == b_new and n_old == n_new and np.array_equal(counts_old, counts_new)
    print(f"  res {res} seed {seed} {version.decode()} border {border}: {len(old.faces)} faces, {n_old}/{n_new} appended -> "
          f"{'IDENTICAL' if ok else 'DIFFERENT'} ({len(b_old)} / {len(b_new)} bytes)")
    if not ok and len(b_old) == len(b_new):
        d = next(k for k in range(len(b_old)) if b_old[k] != b_new[k])
        print(f"    first difference at byte {d}")
    return ok


def main():
    ok = True
    for res, seed in ((20, 1), (64, 2), (150, 3)):
        ok &= compare(res, seed)
    ok &= compare(40, 4, border=9)
    ok &= compare(40, 5, version=b'NMG9')
    ok &= compare(80, 6, with_appends=False)
    if '--big' in sys.argv:
        res = 1500
        H, dry = grid(res, 7)
        walk_mask = dry[:-1, :-1] & dry[:-1, 1:] & dry[1:, :-1] & dry[1:, 1:]
        tracemalloc.start()
        t = time.time()
        g = grid_mesh.GridMesh.build(H, 16.0, walkable=walk_mask)
        b = nmg.write(g, version=b'NMG8', prefixed=False)
        cur, peak = tracemalloc.get_traced_memory()
        print(f"  big: {len(g.faces)} faces in {time.time() - t:.1f} s; {cur / len(g.faces):.0f} B/face held, peak {peak / 1e6:.0f} MB "
              f"({peak / len(g.faces):.0f} B/face); {len(b) / 1e6:.0f} MB written")
    print('ALL IDENTICAL' if ok else 'SOME DIFFERENT')
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
