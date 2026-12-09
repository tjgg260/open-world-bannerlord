"""Offline tests for land_growth_work (--land-growth-work): the furlong rows (contract columns, one kind a furlong, the point in the
painted crop, the ring on the navmesh, holes / roads / settlements / hero yards / woods avoided), who a row belongs to, the road
graph's rank column, the land paths, and the navmesh lookup against faces it should and shouldn't find.
    python -I tools/world/land_growth_work_test.py"""
import json
import math
import os
import sys
import tempfile
import types

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import grid_mesh  # noqa: E402
import land_growth as lg  # noqa: E402
import land_growth_build as lgb  # noqa: E402
import land_growth_fields as lgf  # noqa: E402
import land_growth_work as w  # noqa: E402
import nmg  # noqa: E402

ok = True
TAB, NL = chr(9), chr(10)


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


quiet = dict(log=lambda *_: None)
n, sp, CX0, CY0 = 96, 12.5, 1000.0, 2000.0
H = np.full((n, n), 40.0) + np.linspace(0, 3, n)[None, :]
yy, xx = np.mgrid[0:n, 0:n]
lock = np.zeros((n, n), bool)
for cx in (300.0, 900.0):
    lock |= (xx * sp - cx) ** 2 + (yy * sp - 600.0) ** 2 < 60.0 ** 2
world = dict(H=H.copy(), sp=sp, sea=5.0, T=np.full((n, n), 1, np.uint8), names={1: 'Plain'},
             sets=[dict(id='village_W', kind='village', x=300.0, y=600.0), dict(id='village_E', kind='village', x=900.0, y=600.0)],
             river=[], roads=[], lock=lock, ox=CX0, oy=CY0)
lg.HOUSEHOLDS['village'] = 30
st = lg.simulate(world, steps=3, log=lambda *_: None)
tab = lgf.table(H, sp, st['lu'], st['lab'], st['seeds'])
seeds = [dict(id=s['id'], kind=s['kind'], x=float(s['x']), y=float(s['y']), alive=True, parent=s.get('parent')) for s in st['seeds']]


def g(x, y):
    j = min(max(x / sp, 0.0), n - 1.001); i = min(max(y / sp, 0.0), n - 1.001)
    j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
    return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)


# --- the navmesh lookup
nq, nres = 32.0, int(n * sp // 32.0)
gx_ = np.arange(nres + 1) * nq
NH = np.array([[g(x, y) for x in gx_] for y in gx_])
full = np.ones((nres, nres), bool)          # (walkable: per quad, [row, column])


def nav_of(walk):
    return w.NavIndex.from_nmg(nmg.write(grid_mesh.GridMesh.build(NH, nq, walkable=walk), version=b'NMG8', prefixed=False))


nav = nav_of(full)
rng = np.random.default_rng(1)
pts = rng.uniform(40.0, (nres - 1) * nq, (300, 2))
err = [abs(nav.z(x, y) - g(x, y)) for x, y in pts]
check('navmesh lookup: every point of an open grid found, at the ground', all(e == e for e in err) and max(err) < 0.3, f'worst {np.nanmax(err):.2f} m')
hole = full.copy(); hole[10:13, 10:13] = False
nh = nav_of(hole)
check('navmesh lookup: a hole in the grid is no face, outside is none, the rest still found',
      math.isnan(nh.z(11.5 * nq, 11.5 * nq)) and math.isnan(nh.z(-50.0, 50.0)) and math.isnan(nh.z(1e5, 1e5)) and nh.z(5 * nq + 3, 5 * nq + 3) == nh.z(5 * nq + 3, 5 * nq + 3))
two = w.NavIndex([(0, 0, 0), (40, 0, 0), (40, 40, 0), (0, 40, 0), (0, 0, 9), (40, 0, 9), (40, 40, 9), (0, 40, 9)],
                 [(0, 1, 2), (0, 2, 3), (4, 5, 6), (4, 6, 7)])
check('navmesh lookup: a bridge over ground gives the face nearest the asked height', abs(two.z(10, 12, 8.0) - 9) < 1e-6 and abs(two.z(10, 12, 1.0)) < 1e-6)

# --- who a row belongs to
S = [dict(id='village_A', kind='village', parent=None), dict(id='castle_A', kind='castle', parent=None), dict(id='town_A', kind='town', parent=None),
     dict(id='town_A_port', kind='port', parent=None), dict(id='hamlet_1', kind='hamlet', parent='village_A'),
     dict(id='hamlet_2', kind='hamlet', parent='castle_A'), dict(id='hamlet_3', kind='hamlet', parent='hamlet_1'),
     dict(id='castle_village_A_1', kind='village', parent=None), dict(id='hamlet_4', kind='hamlet', parent='hamlet_4')]
check('owner: village and town as they are, port its town, hamlet (of a hamlet) its parent, castle and its hamlet empty, a loop empty',
      w.village_of(S) == ['village_A', '', 'town_A', 'town_A', 'village_A', '', 'village_A', 'castle_village_A_1', ''], str(w.village_of(S)))

with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    np.save(os.path.join(td, 'land_growth_landuse.npy'), st['lu'])
    lgf.save(os.path.join(td, 'land_growth_furlongs.npz'), tab)
    json.dump(dict(seeds=seeds, features=[]), open(os.path.join(td, 'land_growth.json'), 'w'))
    cfg = dict(dir=td, cx0=CX0, cy0=CY0, sp=sp, digest='t')
    towns = [types.SimpleNamespace(world=(CX0 + x, CY0 + 600.0), radius=60.0, kind='village', city_radius=0.0) for x in (300.0, 900.0)]
    rs, cnt = w.rows(cfg, w.read_seeds(td), H, 5.0, nav, g, towns, [], None, nq, **quiet)
    fl = [r for r in rs if r[0] == 'field']
    key = lambda x, y: int(lgf.lookup(tab, *lgf.furlong_of(np.array([x]), np.array([y])))[0])  # noqa: E731
    keys = [key(r[1], r[2]) for r in rs]
    check('rows: fields and pasture, one row a furlong, the fields first', len(fl) >= 3 and len(rs) > len(fl) and len(set(keys)) == len(keys)
          and [r[0] for r in rs] == ['field'] * len(fl) + ['pasture'] * (len(rs) - len(fl)), str(dict(cnt)))
    lines = w.row_lines(rs)
    c0 = [ln.split(TAB) for ln in lines]
    check('rows: 9 columns, the last the furlong id, crop of the furlong, facing 0-179, radius 8-25, the owner a village',
          all(len(c) == 9 and c[8] == '%d_%d' % tuple(int(v) for v in lgf.furlong_of(float(c[1]), float(c[2]))) and 0 <= int(c[4]) < 180 and 8 <= int(c[6]) <= 25 and c[5] in ('village_W', 'village_E') for c in c0)
          and all(c[7] == w.CROP_WORD[int(tab['crop'][k])] for c, k in zip(c0, keys) if c[0] == 'field') and all(c[7] == 'grass' for c in c0 if c[0] == 'pasture'))
    good = True
    for r, k in zip(rs, keys):
        if r[0] == 'field':
            a = math.radians(r[4]); d = np.array([-math.sin(a), math.cos(a)])          # the runtime's Facing
            nrm = np.array([math.cos(float(tab['ang'][k])), math.sin(float(tab['ang'][k]))])
            good &= abs(float(d @ nrm)) < 0.02                                          # along the strip, across its normal
    check('rows: facing runs along the strips', good)

    def painted(x, y, c=cfg):
        X, Y = np.array([[x + CX0, x + CX0 + 1]]), np.array([[y + CY0, y + CY0]])
        q = lgb.masks(X, Y, np.ones((1, 2), bool), c, np.zeros((1, 2)))
        return bool(q['field'][0, 0])
    check('rows: a field row stands in painted crop, its ring too',
          all(painted(r[1] + q * math.cos(a), r[2] + q * math.sin(a)) for r in fl for q in (0, 0.6 * r[6], r[6] - 3.0) for a in np.arange(8) * math.pi / 4))
    check("rows: none in a settlement's keep-out (its own ground covers the crop)",
          all(math.hypot(r[1] - x, r[2] - 600.0) > 100 for r in rs for x in (300.0, 900.0)))
    far = [types.SimpleNamespace(world=(CX0 + 900.0, CY0 + 600.0), radius=60.0, outer=250.0, kind='castle', city_radius=0.0)]
    qo, _ = w.rows(cfg, w.read_seeds(td), H, 5.0, nav, g, far, [], None, nq, **quiet)
    near_ = [r for r in rs if math.hypot(r[1] - 900.0, r[2] - 600.0) - r[6] < 290.0]
    check("rows: the ring 40 m outside a settlement's own-ground reach, not only its footprint", near_ and qo and
          all(math.hypot(r[1] - 900.0, r[2] - 600.0) - r[6] >= 290.0 - 0.1 for r in qo), f'{len(near_)} rows were nearer')
    check('check(): no faults on its own rows, on this navmesh', w.check(lines, nav) == [])
    # --land-growth-work-kinds: a vine planting on the arable 180-350 m from village_W gets field rows with 'vine' as the crop word
    lu_ = np.asarray(st['lu'])
    d_ = np.hypot(xx * sp - 300.0, yy * sp - 600.0)
    vine = (lu_ == lg.LU.index('arable')) & (d_ > 180.0) & (d_ < 350.0)
    np.save(os.path.join(td, 'land_growth_crop.npy'), np.where(vine, 1, 0).astype(np.int8))
    lgb._CACHE.clear()
    rk, ck = w.rows(cfg, w.read_seeds(td), H, 5.0, nav, g, towns, [], None, nq, kinds=w.LAND_KINDS, **quiet)
    vr = [r for r in rk if r[7] == 'vine']
    ci_ = lambda r: (min(n - 1, int(round(r[2] / sp))), min(n - 1, int(round(r[1] / sp))))  # noqa: E731
    check('kinds: the vine planting gets field rows with the crop word vine, each on a vine cell, ring 8-16 m', vine.any() and vr and
          all(r[0] == 'field' and vine[ci_(r)] and 8 <= r[6] <= 16 for r in vr), f'{len(vr)} vine rows; {dict(ck)}')
    check('kinds: the fields and pastures are as without kinds, the kinds after them', rk[:len(rs)] == rs, f'{len(rk)} rows')
    clash = [(a_, b_) for i_, a_ in enumerate(rk) for b_ in rk[i_ + 1:]
             if key(a_[1], a_[2]) == key(b_[1], b_[2]) and math.hypot(a_[1] - b_[1], a_[2] - b_[2]) < a_[6] + b_[6] + w.REST - 0.01]
    check("kinds: a furlong's rings stand apart (the rest place between)", not clash, str(clash[:1]))
    check('kinds: check() takes the kinds as crop words', w.check(w.row_lines(rk), nav) == [])
    rn, _ = w.rows(cfg, w.read_seeds(td), H, 5.0, nav, g, towns, [], None, nq, **quiet)
    check('kinds: off, no vine row (the crop file alone changes nothing)', rn == rs)
    # --land-growth-vine-work: a ring vine_plots() stood a plot in (here the first vine ring moved 3 m: not where the fit would lay it)
    # is taken first in its furlong, as given; one off the navmesh (the window's corner, no furlong) is ignored
    pv = (vr[0][1] + 3.0, vr[0][2] + 2.0, float(vr[0][6]))
    rv, cv = w.rows(dict(cfg, vine_rings=[pv, (-500.0, -500.0, 16.0)]), w.read_seeds(td), H, 5.0, nav, g, towns, [], None, nq,
                    kinds=w.LAND_KINDS, **quiet)
    vv = [r for r in rv if r[7] == 'vine']
    check('vine work: the plot\'s ring taken first in its furlong (its place and radius), the other vine rows as before, the rest as without',
          cv.get('vine: round its plot') == 1 and any(abs(r[1] - pv[0]) < 1e-6 and abs(r[2] - pv[1]) < 1e-6 and r[6] == pv[2] for r in vv)
          and len(vv) == len(vr) and rv[:len(rs)] == rs, f'{dict(cv)}')
    far_ = [types.SimpleNamespace(world=(CX0 - 5000.0, CY0 - 5000.0), radius=100.0, outer=0.0)]
    at_ = [types.SimpleNamespace(world=(CX0 + fl[0][1], CY0 + fl[0][2]), radius=1.0, outer=30.0)]
    check('check(): own ground at a row, a flood and a high sea are faults; far ground and dry are none',
          w.check(lines, nav, 5.0, lambda x, y: float('nan'), far_, (CX0, CY0)) == []
          and any('own ground' in b for b in w.check(lines, nav, None, None, at_, (CX0, CY0)))
          and len(w.check(lines, nav, None, lambda x, y: g(x, y) + 1.0)) == len(lines) and len(w.check(lines, nav, 1e4)) == len(lines))
    # the offline check's inputs, read back from what a build leaves
    pf = next(iter(lgb.FOOT))
    pc_ = dict(placed=[(pf, 200.0, 300.0, 0.0, 0.7, 's')])
    fp_ = lgb.flora_footprints(td, 't', '', pc_, [(CX0 + 1.0, CY0 + 2.0, 9.0)], CX0, CY0, **quiet)
    poly_ = lgb._piece_poly(pf, 200.0, 300.0, 0.7)
    want = (*(poly_.mean(0) + (CX0, CY0)), float(np.hypot(*(poly_ - poly_.mean(0)).T).max()) + lgb.YARD)
    by_ = w.built_yards(fp_)
    check("built_yards: a piece's yard as lgb.pieces makes it, the hero yard not among them",
          len(by_) == 1 and max(abs(p_ - q_) for p_, q_ in zip(by_[0], want)) < 0.02 and w.built_yards(fp_ + 'x') is None, f'{by_} {want}')
    td_ = os.path.join(td, 'flora'); os.makedirs(td_)
    rec = np.zeros(3, w.REC); rec['p'][:, 0] = (1.0, 2.0, 3.0); rec['p'][:, 1] = (4.0, 5.0, 6.0)
    co = __import__('zlib').compressobj(9, 8, -15)
    blob = co.compress(rec.tobytes()) + co.flush()
    idx_ = ('#kinds' + TAB + 'a,b' + NL + TAB.join(('0', '0', 'x', f'n:0:3,t:3:{len(blob)}')) + NL).encode()
    open(os.path.join(td_, 'r.bin'), 'wb').write((f'FPK1 {len(idx_)}' + NL).encode() + idx_ + b'abc' + blob)
    open(os.path.join(td_, 'other.bin'), 'wb').write(b'XXXX')
    bt_ = w.built_trees(td_)
    check('built_trees: the tree records of a region file, other files left', bt_.tolist() == [[1, 4], [2, 5], [3, 6]] and w.built_trees(td_ + 'x') is None, str(bt_))

    # things in the way of one field row: each moves it, shrinks it or drops it, and never leaves the ring in it
    r0 = fl[0]
    x0, y0, k0 = r0[1], r0[2], keys[0]

    def again(c=cfg, nav_=nav, segs=(), water=None):
        q, n_ = w.rows(c, w.read_seeds(td), H, 5.0, nav_, g, towns, segs, water, nq, **quiet)
        return [r for r in q if key(r[1], r[2]) == k0 and r[0] == 'field'], q, n_
    clear = lambda rr, d: all(math.hypot(r[1] - x0, r[2] - y0) >= d for r in rr)  # noqa: E731
    walk = full.copy()
    ci, cj = int(round(y0 / nq)), int(round(x0 / nq))
    walk[ci - 1:ci + 1, cj - 1:cj + 1] = False
    nw = nav_of(walk)
    a1, q1, _ = again(nav_=nw)
    check('gate: no row of the whole set leaves the navmesh when a hole opens under one', w.check(w.row_lines(q1), nw) == [] and w.check(lines, nw) != [],
          f'{len(q1)} rows; the first furlong {[(round(r[1]), round(r[2]), r[6]) for r in a1]}')
    held = [ln for ln in lines if any(' at 0 m' in b for b in w.check([ln], nw))]
    as_vine = [TAB.join(ln.split(TAB)[:7] + ['vine'] + ln.split(TAB)[8:]) for ln in held]
    check("gate: a vine ring's middle is not tested (its bays hole it; WorkSites.Layout stands nobody there), a crop row's is",
          held and not any(' at 0 m' in b for v in as_vine for b in w.check([v], nw)), f'{len(held)} rows with a hole at the middle')
    a2, _, _ = again(segs=[dict(tier=2, pts=[(x0 - 200, y0), (x0 + 200, y0)], half=3.0)])
    check('a road through it: the ring is off the carriageway', a2 and all(abs(r[2] - y0) >= r[6] + 3.0 - 2.1 for r in a2), str([(round(r[2] - y0), r[6]) for r in a2]))
    a3, _, _ = again(c=dict(cfg, hero_yards=[(x0 + CX0, y0 + CY0, 20.0)]))
    check('a hero yard on it: the ring is off the yard', a3 and clear(a3, 20.0 + 6.0), str([(round(math.hypot(r[1] - x0, r[2] - y0)), r[6]) for r in a3]))
    a4, _, _ = again(c=dict(cfg, pieces=[(x0 + CX0, y0 + CY0, 18.0)]))
    check('a farm piece on it: the ring is off its yard', a4 and clear(a4, 18.0 + 6.0), str([(round(math.hypot(r[1] - x0, r[2] - y0)), r[6]) for r in a4]))
    a5, _, _ = again(c=dict(cfg, woods=np.array([(x0, y0)], np.float32)))
    check('a tile tree on it: the ring is out of its crown and headland', a5 and clear(a5, lgf.CANOPY + lgf.WOOD_EDGE + 6.0 - 4.0), str([(round(math.hypot(r[1] - x0, r[2] - y0)), r[6]) for r in a5]))
    _, q6, n6 = again(water=lambda x, y: g(x, y) + 1.0)
    check('a flood over everything: no rows, and the log says why', not q6 and any('navmesh' in k for k in n6), str(dict(n6)))
    qs, _ = w.rows(cfg, w.read_seeds(td), H, 41.2, nav, g, towns, [], None, nq, **quiet)
    check('a sea at 41.2 m: rows only above it, rings too', 0 < len(qs) < len(rs) and all(g(r[1] - r[6], r[2]) >= 41.2 + 0.2 for r in qs), f'{len(qs)} of {len(rs)} rows')
    _, q7, _ = again(nav_=nav_of(np.zeros_like(full) | (np.arange(nres) < 3)[None, :]))
    check('navmesh on a 96 m strip only: every row inside it', len(q7) < len(rs) / 2 and all(r[1] + r[6] + w.REST <= 96.0 + 0.1 for r in q7), str([(round(r[1]), r[6]) for r in q7]))

    # --- the graph's rank, and the land paths
    P = [dict(rank=4, pts=[[100.0, 300.0], [500.0, 300.0]]), dict(rank=2, pts=[[500.0, 300.0], [1100.0, 300.0]]),
         dict(rank=4, pts=[[800.0, 100.0], [800.0, 900.0]]), dict(rank=3, pts=[[300.0, 600.0], [320.0, 640.0], [400.0, 900.0]])]
    gp = os.path.join(td, 'native_road_graph_t.tsv')
    seg = lambda a, b: ' '.join(f'{x + CX0:.1f},{y + CY0:.1f}' for x, y in zip(np.linspace(a[0], b[0], 40), np.linspace(a[1], b[1], 40)))  # noqa: E731
    E = [('0', 'T3', seg((100, 305), (500, 305))), ('1', 'T3', seg((520, 305), (1080, 305))), ('2', 'T1', seg((100, 800), (500, 800))),
         ('3', 'T3', seg((600, 700), (1000, 700))), ('4', 'T2', seg((520, 295), (1080, 295)))]
    open(gp, 'w', encoding='utf-8', newline='').write(''.join(TAB.join((i, t, 'vlandia', 'road', '', '0', '1', p)) + NL for i, t, p in E))
    before = [ln.split(TAB) for ln in open(gp, encoding='utf-8').read().split(NL) if ln]
    w.rank_graph(gp, P, CX0, CY0, **quiet)
    once = open(gp, 'rb').read()
    after = [ln.split(TAB) for ln in once.decode().split(NL) if ln]
    check('rank: the first eight columns as they were, a ninth word', all(a[:8] == b and len(a) == 9 for a, b in zip(after, before)))
    check('rank: the path along it, the tier floor, not a path that only crosses',
          [a[8] for a in after] == ['road', 'track', 'road', 'track', 'lane'], str([a[8] for a in after]))
    w.rank_graph(gp, P, CX0, CY0, **quiet)
    check('rank: writing it again changes nothing, LF endings', open(gp, 'rb').read() == once and b'\r' not in once)
    pl = [ln.split(TAB) for ln in w.path_lines(P, [dict(id='village_W', kind='village', x=300.0, y=600.0, alive=True),
                                                   dict(id='hamlet_1', kind='hamlet', x=1100.0, y=300.0, alive=True)], sp)]
    check('land paths: id rank from to polyline, scene metres; ends named where a settlement or hamlet is',
          all(len(p) == 5 and len(p[4].split()) >= 2 for p in pl) and [p[1] for p in pl] == ['road', 'track', 'road', 'lane']
          and pl[3][2] == 'village_W' and pl[1][3] == 'hamlet_1' and pl[0][2] == '' and abs(float(pl[0][4].split()[0].split(',')[0]) - 100.0) < 8, str([p[:4] for p in pl]))
    lgb._CACHE.clear()            # (the land use is memory-mapped: Windows keeps the file)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
