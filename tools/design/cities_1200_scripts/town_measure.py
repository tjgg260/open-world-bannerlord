import sys, os, pickle, math, json
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools\world')
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools\navmesh')
sys.path.insert(0, r'C:\Users\tjgg2\Openworldbannerlord\tools')
import numpy as np
import settlements as S
CACHE = r'C:\Users\tjgg2\cwe_world_cache'
rows = json.load(open('settl.json'))
scenes = sorted({r['scene'] for r in rows if r['kind'] in ('town',) and r['scene']})
only = sys.argv[1:] or scenes

def hull(pts):
    pts = sorted(set(map(tuple, pts)))
    def cross(o, a, b): return (a[0]-o[0])*(b[1]-o[1]) - (a[1]-o[1])*(b[0]-o[0])
    lo, up = [], []
    for p in pts:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0: lo.pop()
        lo.append(p)
    for p in reversed(pts):
        while len(up) >= 2 and cross(up[-2], up[-1], p) <= 0: up.pop()
        up.append(p)
    return lo[:-1] + up[:-1]

def poly_area(P):
    P = np.asarray(P); x, y = P[:, 0], P[:, 1]
    return 0.5 * abs(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))

def perim(P):
    P = np.asarray(P); return float(np.hypot(*(np.roll(P, -1, 0) - P).T).sum())

out = {}
for sc in only:
    sp, npth = os.path.join(CACHE, sc + '.src.pkl'), os.path.join(CACHE, sc + '.nav.pkl')
    if not os.path.exists(sp) or not os.path.exists(npth):
        print(sc, 'missing cache'); continue
    src = pickle.load(open(sp, 'rb'))
    nav = pickle.load(open(npth, 'rb'))['nav']
    if nav is None or src.get('levels') is None:
        print(sc, 'no nav/levels'); continue
    bits, masks, gates = src['levels']
    siege = S.variant_filter(bits, S.SIEGE_VARIANT)
    gate_ids = sorted({(a, b) for m, a, b in gates if siege(m) and a >= 0})
    nav.faces = [f for f in nav.faces if siege(f['ints'][4])]
    ents = src['entities']
    people = np.array([(float(e['ox']), float(e['oy'])) for e in ents if e.get('parent_is_root') == '1' and
                       (e.get('prefab') or '').startswith(('sp_npc', 'sp_merchant', 'sp_notable', 'sp_guard', 'sp_shop',
                                                           'sp_customer', 'sp_tavern', 'sp_villager', 'sp_common'))])
    r = S._interior_region(nav, {a for a, _ in gate_ids}, people) if gate_ids else None
    V = np.array(nav.vertices)
    allv = V[:, :2]
    res = dict(scene=sc, nx=src['nx'], ny=src['ny'], spacing=src['spacing'], scene_w=(src['nx']-1)*src['spacing'],
               nav_all_hull_ha=poly_area(V[hull(allv.round(1))][:, :2]) / 1e4 if False else None,
               people=len(people), ents=len(ents))
    H = hull([tuple(p) for p in allv.round(1)])
    res['nav_all_hull_ha'] = poly_area(H) / 1e4
    if r is not None:
        F, lab, inner, cen = r
        fi = [F[k] for k in range(len(F)) if lab[k] == inner]
        vi = np.unique(np.concatenate([f['verts'] for f in fi]))
        P = V[vi][:, :2]
        H = hull([tuple(p) for p in P.round(2)])
        walk = sum(poly_area(V[f['verts']][:, :2]) for f in fi)
        res.update(inner_faces=len(fi), hull_ha=poly_area(H) / 1e4, hull_perim_m=perim(H), walk_ha=walk / 1e4,
                   span_m=float(max(np.hypot(*(np.array(H)[:, None] - np.array(H)[None]).transpose(2, 0, 1)).ravel())),
                   bbox=[float(x) for x in (P.max(0) - P.min(0))])
        # buildings inside: root entities inside hull bbox
    else:
        res['interior'] = None
    out[sc] = res
    print(json.dumps(res))
json.dump(out, open('town_measure.json', 'w'), indent=1)
