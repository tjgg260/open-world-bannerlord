"""The world lane's bridge_try.py for ports: settlement_nav.build offline at each port's deployed placement on a 32 m
grid from H_final, old (grid cut over the whole footprint) vs new (port_nav.hole_mask + no strip over water).
  python port_try.py <H_final.npy> [--new] town_EN2_port ..."""
import math, os, re, sys, collections
import numpy as np
W = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, W); sys.path.insert(0, os.path.join(os.path.dirname(W), 'navmesh'))
import settlements as stl, nmg, rnm, settlement_nav, grid_mesh, port_nav
import gate_scan as gs
G = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
M = os.path.join(G, 'CalradiaWorldEngine')
H = np.load(sys.argv[1]); sp = 12.71875
NEW = '--new' in sys.argv
X = open(os.path.join(M, 'SceneObj', 'cwe_naval_full', 'scene.xscene.baked'), encoding='utf-8', errors='replace').read()
dirs = stl.scene_obj_dirs_for(G, True)
nq = 32.0
meta = dict(l.strip().split('=', 1) for l in open(os.path.join(M, 'world_meta_cells_naval_full.txt')) if '=' in l)
sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
ids = [a for a in sys.argv[2:] if not a.startswith('--')]
loaded = {t.id: t for t in stl.load(G, M, 50.0, dirs, nmg, rnm, set(ids) | {i.replace('_port', '') for i in ids}, naval=True, ports=True, naval_positions='dlc', hideouts=True)}
for sid in ids:
    m = re.search(r'name="cwe_set_' + sid + r'" mobility="0"><tags><tag name="cwe_settlement"/></tags><transform position="([^"]+)" rotation_euler="([^"]+)"', X)
    if not m or sid not in loaded:
        print(sid, 'not placed / not loaded', flush=True); continue
    px, py, dz = [float(v) for v in m.group(1).split(',')]; th = float(m.group(2).split(',')[2])
    st = loaded[sid]
    c, s = math.cos(th), math.sin(th)
    st.theta, st.dz = th, dz
    st.world = np.array([px + c * st.center[0] - s * st.center[1], py + s * st.center[0] + c * st.center[1]])
    st.R = np.array([[c, -s], [s, c]]); st.Rinv = st.R.T
    r = int((st.radius + 16 * nq) / nq)
    ci, cj = int(st.world[0] / nq), int(st.world[1] / nq)
    n = int(52096 / nq) + 1
    NH = np.zeros((n, n), np.float32)
    I, J = np.meshgrid(np.arange(ci - r, ci + r + 1), np.arange(cj - r, cj + r + 1))
    hx, hy = I * nq / sp, J * nq / sp
    NH[cj - r:cj + r + 1, ci - r:ci + r + 1] = H[np.clip(np.round(hy).astype(int), 0, H.shape[0] - 1), np.clip(np.round(hx).astype(int), 0, H.shape[1] - 1)]
    gx, gy = np.meshgrid(np.arange(n) * nq, np.arange(n) * nq)
    if NEW:
        port_nav.SEA, port_nav.GRID = sea, (NH, nq)
        cut = port_nav.hole_mask(st, gx, gy, NH > sea + 0.3)
    else:
        port_nav.SEA = port_nav.GRID = None
        cut = np.hypot(gx - st.world[0], gy - st.world[1]) <= st.radius
    dry = ~cut & (NH > sea + 0.3)
    wq = dry[:-1, :-1] & dry[:-1, 1:] & dry[1:, :-1] & dry[1:, 1:]
    gq = grid_mesh.GridMesh.kept_quads(NH, nq, wq)
    out, _, stats = settlement_nav.build(st, nmg, 0.0, 0.0, NH, nq, dry, grid_quads=gq)
    raw = out['all']; raw = raw if raw[:3] == b'NMG' else raw[4:]; mesh = gs.Mesh(raw)
    parent = list(range(mesh.nf))
    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]; x = parent[x]
        return x
    for f in range(mesh.nf):
        for g in mesh.neighbours(f):
            a_, b_ = find(f), find(int(g))
            if a_ != b_: parent[a_] = b_
    comp = [find(f) for f in range(mesh.nf)]
    town = collections.Counter(comp[:stats['faces']]).most_common(1)[0][0] if stats['faces'] else None
    lat = lambda v: abs(mesh.v[v, 0] / 32 - round(mesh.v[v, 0] / 32)) < 1e-3 and abs(mesh.v[v, 1] / 32 - round(mesh.v[v, 1] / 32)) < 1e-3
    grid_tris = [f for f in range(stats['faces'], mesh.nf) if sum(lat(int(v)) for v in mesh.fv[mesh.start[f]:mesh.start[f] + mesh.count[f]]) >= 2]
    gt_town = sum(1 for f in grid_tris if comp[f] == town)
    kept_dry = int((~cut & (NH > sea + 0.3) & (np.hypot(gx - st.world[0], gy - st.world[1]) <= st.radius)).sum())
    print(f"{sid} {'new' if NEW else 'old'}: grid points kept in the footprint {kept_dry}; outer {stats['outer_edges']} bridge {stats['bridge_faces']} "
          f"grid sides {stats.get('grid_sides')} loops {stats.get('loops')} rejected {stats.get('rejected')}; JOINED {gt_town} of {len(grid_tris)} grid-side triangles", flush=True)
