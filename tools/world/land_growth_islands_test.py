"""Offline tests for --land-growth-islands (the relay 11-22: small patches of crop in gaps between trees): the pieces are found right,
a small piece goes only when it touches neither a field nor a road, kept crop is never taken, and off changes nothing.
    python -I tools/world/land_growth_islands_test.py"""
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_build as lgb  # noqa: E402
import land_growth_fields as lgf  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def brute(m):
    """8-connected labels by flood fill."""
    lab, k = np.full(m.shape, -1), 0
    for i, j in zip(*np.nonzero(m)):
        if lab[i, j] >= 0:
            continue
        st = [(i, j)]
        lab[i, j] = k
        while st:
            a, b = st.pop()
            for p in range(max(0, a - 1), min(m.shape[0], a + 2)):
                for q in range(max(0, b - 1), min(m.shape[1], b + 2)):
                    if m[p, q] and lab[p, q] < 0:
                        lab[p, q] = k
                        st.append((p, q))
        k += 1
    return lab, k


rng = np.random.default_rng(11)
same = 0
for share in (0.05, 0.2, 0.35, 0.45, 0.6, 0.9):
    for _ in range(6):
        m = rng.random((37, 53)) < share
        lab, size = lgf.components(m)
        ref, k = brute(m)
        pairs = set(zip(lab[m].tolist(), ref[m].tolist()))
        same += len(size) == k and len(pairs) == k and (lab[~m] == -1).all() and size.sum() == m.sum() and (np.bincount(lab[m], minlength=k) == size).all()
check('components agree with a flood fill on 36 random masks', same == 36, f'{same}')
lab, size = lgf.components(np.zeros((9, 9), bool))
check('no crop: no pieces', len(size) == 0 and (lab == -1).all())
u = np.zeros((6, 7), bool)
u[0:5, 1] = u[0:5, 5] = u[5, 2:5] = True          # a U joined at its corners only
check('a U joined at the bottom by corners is one piece', len(lgf.components(u)[1]) == 1)

T, n = 4.0, 200
f = np.zeros((n, n), bool)
f[20:100, 20:100] = True                             # the field: 10.24 ha
f[40:48, 103:111] = True                             # 0.1 ha, 3 cells (12 m) past it: an island
f[60:68, 101:109] = True                             # 0.1 ha, 1 cell (4 m gap -> 8 m reach) past it: part of it
f[120:128, 120:128] = True                           # 0.1 ha, far: an island
f[150:158, 40:48] = True                             # 0.1 ha beside the road: stays
f[150:158, 80:88] = True                             # 0.1 ha 7 cells off the road: an island
f[170:182, 150:162] = True                           # 0.23 ha, far: over the size, stays
road = np.zeros((n, n), bool)
road[159:162, :60] = True
road[164:166, 60:] = True
d, c = lgf.islands(f, T, road, 0.2)
gone = f & d
check('dropped: the far one, the one past the touch distance, the one off the road', c['dropped'] == 3 and gone[120:128, 120:128].all()
      and gone[40:48, 103:111].all() and gone[150:158, 80:88].all(), str(c))
check('kept: the field, the one that touches it, the one by the road, the one over the size',
      not (gone[20:100, 20:100].any() or gone[60:68, 101:109].any() or gone[150:158, 40:48].any() or gone[170:182, 150:162].any()))
check('the rim goes one cell out of an island, corners too, and takes no kept crop', d[119, 124] and d[124, 119] and d[119, 119] and not d[118, 124]
      and gone.sum() == 3 * 64, f'{int(gone.sum())}')
d0, c0 = lgf.islands(f, T, road, 0.05)
check('a size none is under drops nothing', c0['dropped'] == 0 and not d0.any())

# the painter's masks: a flat window that is all one land use (arable) with every furlong a field; water cuts an island out of it
with tempfile.TemporaryDirectory() as td:
    sp, N = 8.0, 129
    lu = np.full((N, N), lgb.LU.index('water'), np.uint8)
    lu[4:60, 4:60] = lgb.LU.index('arable')          # 20 ha
    lu[90:94, 90:94] = lgb.LU.index('arable')        # 0.1 ha, alone
    H = np.full((N, N), 40.0)
    ii, jj = np.mgrid[0:N, 0:N]
    fi, fj = lgf.furlong_of(jj * sp, ii * sp)
    key = np.unique(lgf._key(fi, fj))
    k = len(key)
    tab = dict(key=key, field=np.ones(k, bool), crop=np.zeros(k, np.int8), ang=np.zeros(k, np.float32), wdt=np.full(k, 15.0, np.float32),
               share=np.ones(k, np.float32), owner=np.zeros(k, np.int32))
    np.save(os.path.join(td, 'land_growth_landuse.npy'), lu)
    lgf.save(os.path.join(td, 'land_growth_furlongs.npz'), tab)
    cfg = dict(dir=td, cx0=1000.0, cy0=2000.0, sp=sp)
    said = []
    plan = lgb.plan_islands(cfg, H, None, (), 0.2, log=said.append)
    check('plan_islands finds the island on the whole window', '1 of 2 crop pieces dropped' in said[0], said[0])
    plan_r = lgb.plan_islands(cfg, H, None, [dict(tier=2, pts=[(600.0, 737.0), (900.0, 737.0)])], 0.2, log=said.append)
    check('a road through it keeps it', '0 of 2 crop pieces dropped' in said[1] and not plan_r['islands'].any(), said[1])
    plan_t = lgb.plan_islands(cfg, H, None, [dict(tier=3, flags=['footpath'], pts=[(600.0, 737.0), (900.0, 737.0)]),
                                             dict(tier=3, flags=['land_growth', 'track'], pts=[(600.0, 737.0), (900.0, 737.0)])], 0.2, log=said.append)
    check('a footpath or a track through it does not', np.array_equal(plan_t['islands'], plan['islands']), said[2])
    plan_l = lgb.plan_islands(cfg, H, None, [dict(tier=3, flags=['land_growth', 'lane'], pts=[(600.0, 737.0), (900.0, 737.0)])], 0.2, log=said.append)
    check("a land-growth lane does", not plan_l['islands'].any())
    res = 400
    t = np.linspace(0.0, (N - 1) * sp, res)
    X, Y = np.meshgrid(1000.0 + t, 2000.0 + t)
    roles = list(lgb.GROUND) + list(lgb.TREES)
    s = {r: q for q, r in enumerate(roles)}
    land = np.ones((res, res), bool)

    def run(c_):
        cov = np.zeros((len(roles), res, res), np.float32)
        cov[s['grass_flat']] = 1.0
        return cov, lgb.paint(cov, s, X, Y, land, c_), lgb.masks(X, Y, land, c_)
    cov_off, o_off, m_off = run(cfg)
    cov_on, o_on, m_on = run(dict(cfg, **plan))
    isl = m_off['field'] & ~m_on['field']
    yy, xx = np.mgrid[0:res, 0:res]
    box = (xx * t[1] > 700) & (yy * t[1] > 700)
    check('painted: the island is crop without the switch and none with it', m_off['field'][box].any() and not m_on['field'][box].any(),
          f"{int(m_off['field'][box].sum())} -> {int(m_on['field'][box].sum())} pixels")
    check('painted: nothing else lost its crop, none gained any', (isl & ~box).sum() == 0 and not (m_on['field'] & ~m_off['field']).any())
    check('the island grazes: short grass as the pasture beside a field, no soil', m_on['past'][isl].all() and cov_on[s['short_grass']][isl].min() >= 1.0
          and cov_on[s['dry_grass']][isl].max() == 0 and cov_on[s['base_soil']][isl].max() == 0)
    check('everything outside the island is painted as before', np.array_equal(cov_on[:, ~isl], cov_off[:, ~isl]))
    cov_0, _, _ = run(dict(cfg, islands=None))
    check('off (no islands in the cfg): the same bytes', np.array_equal(cov_0, cov_off))
    check('the digest is of the drop mask', lgb.islands_digest(plan) != lgb.islands_digest(plan_r) and len(lgb.islands_digest(plan)) == 8)
    # a painter window in the middle of the map and one node beside it read the same mask (no per-node pieces)
    q = slice(260, 360)
    sub = lgb.masks(X[q, q], Y[q, q], land[q, q], dict(cfg, **plan))['field']
    check('a part window agrees with the whole', np.array_equal(sub, m_on['field'][q, q]))
    again = lgb.plan_islands(dict(cfg, **plan), H, None, (), 0.2, log=lambda *_: None)
    check('planned again over its own result: the same', np.array_equal(again['islands'], plan['islands']))
    lgb._CACHE.clear()            # (the land use is memory-mapped: Windows keeps the file)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
