"""R-122, the land run on the whole map (or any built world): land_growth's world read from a built module's own tables, read only -- the fine
heights every 8th sample (12.71875 m, the run's grid), the water field, the settlements, the road graph. The builder's plan dump (river lines,
own-ground masks) is not needed; river lines come from the nature run later, own ground is a circle of the settlement's inner radius.

    python -I land_growth_map.py <module> <scene> <Modules>           what it reads, shares and memory (a check, seconds to a minute)
    python -I land_growth_map.py run <module> <scene> <Modules> <out> <road graph TSV> <native_houses.tsv> [campaign_log.tsv]      the people run on all of it"""
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(1, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'navmesh'))
import fine_heights   # noqa: E402
import road_data as rd   # noqa: E402
import water_field as wf   # noqa: E402

STRIDE = 8


def heights(M, scene, low=None):
    """(H float32 [y][x], spacing, (ox, oy)) at every STRIDE-th fine sample; a node without a file (open sea) is `low`."""
    g = fine_heights.FineGrid(M, scene)
    k = (g.V - 1) // STRIDE
    n = g.nodes * k
    H = np.full((n, n), np.float32(low if low is not None else g.hmin), np.float32)
    for nx in range(g.nodes):
        for ny in range(g.nodes):
            a = g._node(nx, ny)
            if a is not None:
                v = np.asarray(a[0:g.V - 1:STRIDE, 0:g.V - 1:STRIDE], np.float32)          # [x][y]
                H[ny * k:(ny + 1) * k, nx * k:(nx + 1) * k] = (g.hmin + v / 65535.0 * (g.hmax - g.hmin)).T
        g._n.clear()
    return H, g.quad * STRIDE, (g.ox, g.oy)


def field(path, n, sp):
    """(class uint8, level float32 (nan: none), sea) of the water field at the run's cells, tile by tile (water_field.Reader's lookup, the corner
    nearest below-left: 8 m against our 12.7)."""
    r = wf.Reader(open(path, 'rb').read())
    cls = np.full((n, n), wf.SEA, np.uint8)
    lev = np.full((n, n), np.nan, np.float32)
    cc = np.floor((np.arange(n) * sp - r.ox) / r.lat).astype(np.int64)
    rr = np.floor((np.arange(n) * sp - r.oy) / r.lat).astype(np.int64)
    T = r.tile
    for ti in range(r.ty):
        ii = np.nonzero((rr >= ti * T) & (rr < (ti + 1) * T))[0]
        if not len(ii):
            continue
        for tj in range(r.tx):
            kind, ucls, _, base, off, _ = struct.unpack_from('<BBHfII', r.d, 64 + 16 * (ti * r.tx + tj))
            if kind == 0 and ucls != wf.DRY:
                continue
            jj = np.nonzero((cc >= tj * T) & (cc < (tj + 1) * T))[0]
            if not len(jj):
                continue
            s = np.ix_(ii, jj)
            if kind == 0:
                cls[s] = wf.DRY
                continue
            npal = r.d[off]
            lo = off + 4 + 8 * npal
            io = lo + 2 * (T + 1) ** 2
            idx = np.frombuffer(r.d, np.uint8, T * T, io).reshape(T, T)[np.ix_(rr[ii] - ti * T, cc[jj] - tj * T)]
            pal = np.array([r.d[off + 4 + 8 * q] for q in range(npal)], np.uint8)
            c = pal[idx & 0x7F]
            L = np.frombuffer(r.d, '<u2', (T + 1) ** 2, lo).reshape(T + 1, T + 1)[np.ix_(rr[ii] - ti * T, cc[jj] - tj * T)]
            cls[s] = c
            lev[s] = np.where((L == wf.NO_LEVEL) | (c == wf.SEA) | (c == wf.DRY), np.nan, base + L / 100.0)
    return cls, lev, r.sea


HOUSE_REACH = 16.0  # m from a piece's middle to the far corner of its footprint (the longest house's half)
DEEP = 1.2          # m: deeper water nobody wades; only a built road crosses it


def lg_box(m, r):
    import land_growth as lg
    return lg._box_sum(m, r)


def use_built(world, M, scene, log=print):
    """A window's world (land_growth.load's, from the plan dump) put on what was built: the fine heights and the water field of a built window, in
    place of the plan's river lines at their widths (2026-11-22: 1.2 of 2.2 km2 of the valley's water in the run was dry ground in the window)."""
    H, sp, _ = heights(M, scene)
    cls, lev, sea = field(os.path.join(M, f'water_field_{scene}.bin'), H.shape[0], sp)
    n0, n1 = world['H'].shape
    if abs(sp - world['sp']) > 1e-3 or H.shape[0] > n0 or H.shape[0] < n0 - 2:
        raise SystemExit(f'--built: another grid ({H.shape} at {sp}, the plan {world["H"].shape} at {world["sp"]})')
    depth = np.where(cls == wf.SEA, np.maximum(0.0, sea - H), np.where((cls == wf.DRY) | np.isnan(lev), 0.0, np.maximum(0.0, np.nan_to_num(lev) - H)))
    pad = lambda a: np.pad(a, ((0, n0 - a.shape[0]), (0, n1 - a.shape[1])), mode='edge')
    wet, deep = pad(depth > 0.05), pad((depth > DEEP) | ((cls == wf.SEA) & (H < sea)))
    world['H'] = pad(H).astype(np.float64)
    world['water_mask'], world['sea_mask'] = wet & ~deep, deep
    # where the builder can stand nothing: the navmesh keep-out round the settlements (a piece there gets no cut), grown by a house's reach, and
    # for our own buildings (wild_build: three grid quads past a settlement)
    import types

    import nav_obstacles as nob
    towns, NQ = [], 32.0
    for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        c = l.rstrip('\n').split('\t')
        if not l.startswith('#') and len(c) > 6:
            towns.append(types.SimpleNamespace(id=c[0], kind=c[1], world=(float(c[2]), float(c[3])), radius=float(c[6] or 0), city_radius=0.0))
    nres = int(np.ceil(n0 * sp / NQ)) + 2
    ko = nob.keep_out_mask(nres, NQ, towns, 0.0, 0.0)
    q = (np.arange(n0) * sp // NQ).astype(int)
    near = lg_box(ko[np.ix_(q, q)], int(np.ceil((HOUSE_REACH + NQ) / sp))) > 0
    yy, xx = np.mgrid[0:n0, 0:n1]
    wild = np.zeros((n0, n1), bool)
    for t in towns:
        wild |= np.hypot(xx * sp - t.world[0], yy * sp - t.world[1]) < t.radius + 3 * NQ + 2 * HOUSE_REACH
    world['no_piece'], world['no_wild'] = near, wild
    log(f'built ground: {scene}: {wet.sum() * sp * sp / 1e6:.2f} km2 of water, {deep.sum() * sp * sp / 1e6:.2f} km2 too deep to wade')
    return world


def load(M, scene, modules, window=None):
    """The world dict land_growth.simulate reads. window: (x0, y0, x1, y1) in cells, to cut one out."""
    cls_path = os.path.join(M, f'water_field_{scene}.bin')
    H, sp, (ox, oy) = heights(M, scene)
    n = H.shape[0]
    kv = dict(l.strip().split('=') for l in open(os.path.join(M, f'native_scene_map_{scene}.txt'), encoding='utf-8') if '=' in l)
    cx0, cy0 = float(kv['cx0']), float(kv['cy0'])
    cls, lev, sea = field(cls_path, n, sp)
    wet = np.where(cls == wf.SEA, False, (cls != wf.DRY) & (lev > H + 0.05))
    del lev
    sea_m = (cls == wf.SEA) & (H < sea + 0.3)
    dry = cls == wf.DRY
    del cls
    T = rd.terrain_raster(modules, sp, n, scale=50.0, origin=(cx0, cy0), naval=True)
    sets = []
    lock = np.zeros(H.shape, bool)
    for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        c = l.rstrip('\n').split('\t')
        if l.startswith('#') or len(c) < 8 or c[1] in ('hideout',):
            continue
        x, y, r = float(c[2]), float(c[3]), float(c[6] or 0)
        sets.append(dict(id=c[0], kind=c[1], x=x, y=y))
        q = int(r / sp) + 1
        i, j = int(y / sp), int(x / sp)
        a0, a1, b0, b1 = max(0, i - q), min(n, i + q + 1), max(0, j - q), min(n, j + q + 1)
        if a0 < a1 and b0 < b1:
            yy, xx = np.mgrid[a0:a1, b0:b1]
            lock[a0:a1, b0:b1] |= (yy - i) ** 2 + (xx - j) ** 2 <= (r / sp) ** 2
    roads = []
    for l in open(os.path.join(M, f'native_road_graph_{scene}.tsv'), encoding='utf-8'):
        c = l.rstrip('\n').split('\t')
        if l.startswith('#') or len(c) < 8:
            continue
        roads.append(dict(tier=int(c[1][1:]), pts=np.array([[float(v) for v in p.split(',')[:2]] for p in c[7].split()]) - (cx0, cy0)))
    w = dict(H=H, sp=sp, sea=float(sea) + 0.3, T=T, names={v: k for k, v in rd.TERRAIN.items()}, sets=sets, river=[], roads=roads, lock=lock,
             ox=cx0, oy=cy0, water_mask=wet, sea_mask=sea_m, dry_mask=dry)
    return cut(w, window) if window else w


def cut(w, window):
    x0, y0, x1, y1 = window
    s = np.s_[y0:y1, x0:x1]
    sp = w['sp']
    d = np.array([x0 * sp, y0 * sp])
    out = dict(w, ox=w['ox'] + d[0], oy=w['oy'] + d[1])
    for k in ('H', 'T', 'lock', 'water_mask', 'sea_mask', 'dry_mask'):
        out[k] = w[k][s]
    out['sets'] = [dict(t, x=t['x'] - d[0], y=t['y'] - d[1]) for t in w['sets']]
    out['roads'] = [dict(r, pts=r['pts'] - d) for r in w['roads']]
    return out


def run(M, scene, modules, out, graph, native, clog='', steps=12, seed=7):
    """The whole map's people run: simulate -> trade -> households -> re-worn ways -> places; every stage saved, a stopped run goes on from it."""
    import json
    import pickle
    import time

    import land_growth as lg
    import land_growth_trade as lgt
    import native_houses
    os.makedirs(out, exist_ok=True)
    t0 = time.time()

    def say(*a):
        print(f'{time.time() - t0:6.0f} s', *a, flush=True)
    w = load(M, scene, modules)
    w['people'] = dict(camp=lgt.campaign(modules), native=native_houses.read(native))
    if clog:
        import campaign_log as cl
        w['log'] = cl.rates(cl.read(clog)[0])
    say('read', w['H'].shape)
    p = os.path.join(out, 'state.pkl')
    if os.path.exists(p):
        st = pickle.load(open(p, 'rb'))
        say('the simulated land of an earlier run')
    else:
        st = lg.simulate(w, steps, seed, log=say)
        np.save(os.path.join(out, 'landuse_history.npy'), np.stack(st.pop('history')))
        pickle.dump(st, open(p, 'wb'), protocol=4)
        say('the land is simulated and saved')
    n = st['lu'].shape[0] // 2
    pw = dict(k=2, sp=w['sp'] * 2, wear=np.zeros((n, n), np.float32), rank=np.zeros((n, n), np.int8), chains=[])
    r = lgt.run(w, st, pw, modules, (graph, graph.replace('native_road_graph_', 'native_road_nodes_')), seed=seed, log=say)
    lgt.save(out, r)
    pw = r['pw']
    feats = lg.features(w, st, pw, [q for q in r['places'] if q['kind'] != 'lurk'])
    np.save(os.path.join(out, 'land_growth_landuse.npy'), st['lu'])
    np.save(os.path.join(out, 'land_growth_crop.npy'), st['crop'])
    np.save(os.path.join(out, 'land_growth_label.npy'), st['lab'].astype(np.int16))
    seeds = [{k: v for k, v in x.items() if k in ('id', 'kind', 'x', 'y', 'hh', 'homes', 'ppl', 'alive', 'born', 'parent', 'abandoned', 'culture', 'makes', 'unmet', 'out_homes', 'scene_houses', 'market')} for x in st['seeds']]
    json.dump(dict(features=feats, seeds=seeds, findings=st['findings'], meta=r['meta'], sp=w['sp'], classes=lg.LU, origin=[w['ox'], w['oy']]),
              open(os.path.join(out, 'land_growth.json'), 'w'), default=float)
    json.dump([dict(rank=c['rank'], kind=lg.RANKS[c['rank'] - 1][0], holloway_m=round(c.get('holloway_m', 0.0), 1), pts=[[round(x, 1), round(y, 1)] for x, y in c['pts']]) for c in pw['chains']],
              open(os.path.join(out, 'land_growth_paths.json'), 'w'))
    say('written ->', out)
    try:
        import ctypes
        from ctypes import wintypes

        class C(ctypes.Structure):
            _fields_ = [('cb', wintypes.DWORD), ('pf', wintypes.DWORD)] + [(k, ctypes.c_size_t) for k in ('peak', 'ws', 'a', 'b', 'c', 'd', 'pagefile', 'peakpagefile')]
        c = C()
        c.cb = ctypes.sizeof(c)
        ctypes.windll.kernel32.GetCurrentProcess.restype = wintypes.HANDLE
        ctypes.windll.psapi.GetProcessMemoryInfo(wintypes.HANDLE(ctypes.windll.kernel32.GetCurrentProcess()), ctypes.byref(c), c.cb)
        say(f'peak memory {c.peak / 2 ** 30:.2f} GB')
    except OSError:
        pass


def main():
    if sys.argv[1] == 'run':
        return run(*sys.argv[2:9])
    M, scene, modules = sys.argv[1:4]
    w = load(M, scene, modules)
    H = w['H']
    land = ~w['sea_mask'] & ~w['water_mask']
    print(f'{scene}: {H.shape} cells of {w["sp"]:.4f} m, corner ({w["ox"]:.0f},{w["oy"]:.0f}), sea {w["sea"]:.2f}, land {land.sum() * w["sp"] ** 2 / 1e6:.0f} km2 '
          f'({100 * land.mean():.1f} %), inland water {w["water_mask"].sum() * w["sp"] ** 2 / 1e6:.1f} km2, own ground {w["lock"].sum() * w["sp"] ** 2 / 1e6:.1f} km2, '
          f'{len(w["sets"])} settlements, {sum(float(np.hypot(*np.diff(r["pts"], axis=0).T).sum()) for r in w["roads"]) / 1000:.0f} km of road')
    names = w['names']
    v, c = np.unique(w['T'][land], return_counts=True)
    print('face types on land, %:', {names.get(int(a), int(a)): round(100.0 * b / land.sum(), 1) for a, b in zip(v, c) if b > 0.002 * land.sum()})
    gy = np.diff(H, axis=0)[:, :-1] / w['sp']
    gx = np.diff(H, axis=1)[:-1] / w['sp']
    s = np.degrees(np.arctan(np.hypot(gx, gy)))[land[:-1, :-1]]
    print('land slope, degrees: p50 %.1f p90 %.1f, over 20: %.1f %%' % (np.percentile(s[::7], 50), np.percentile(s[::7], 90), 100 * (s > 20).mean()))


if __name__ == '__main__':
    main()
