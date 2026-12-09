"""R-122, the land grows organically (tools/design/LAND_GROWTH_SIM.md): a prototype of the settlement-history simulation, run
offline on a window's plan dump (the builder's --river-plan-dump: heights before the carve, river lines, road segments, the
settlements and their own ground). No builder output yet: maps, a stats file and feature tables for review.

    python -I land_growth.py <plan_dump.pkl> <Modules dir> <out dir> [--steps 12] [--seed 7]

Frames: the dump's heights are a window grid (row = y) from (cx0, cy0); river line points and settlements are in map metres,
road segments in window metres. Everything here is window metres. Least-cost travel by numpy relaxation (no scipy here)."""
import argparse
import json
import math
import os
import pickle
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import road_data as rd   # noqa: E402

# ---- tuning (LAND_GROWTH_SIM.md 3) ----
# households at year 0, scaled to our crowded land (villages ~1 km apart, ~1 km2 each, against 2-3 km in the research): a
# village fills its land in the 2nd-3rd century (x2.1 by year 200), so daughter hamlets come late, as the land fills
HOUSEHOLDS = {'village': 12, 'castle': 6, 'town': 30, 'port': 0, 'hamlet': 4}
GROWTH, HARD_STEP, HARD_CUT = 1.10, 8, 0.6           # per 25-year step; the hard century
# The hard century as a slow decline (run 8, the relay 11-23: all 132 deserted houses left in year 200 was one shock, not a century):
# its four steps (years 200 to 275, the run ends at 300) each lose the same share, together what run 7 had by its end (the shock
# HARD_CUT and three steps of GROWTH after it, so today's people are as before), and the weakest hamlets fail a tenth at a time.
HARD_STEPS = (8, 9, 10, 11)
HARD_TOTAL = HARD_CUT * GROWTH ** 3
HARD_STEP_CUT = HARD_TOTAL ** (1.0 / len(HARD_STEPS))
HAMLET_FAIL = 0.1                                        # of the hamlets alive when the century began, each of its steps
ARABLE_HA, PASTURE_HA, WOOD_HA, GARDEN_HA = 9.0, 5.0, 3.0, 0.15   # per household (arable with fallow)
GARDEN_REACH = 330.0        # cost-m from the centre (own ground ~120-180 m round): gardens and orchards at the gate
FAR_ARABLE = 1700.0         # cost-m: arable needed farther than this founds a hamlet
HAMLET_GAP = 600.0          # m from any seed
ARABLE_MAX_SLOPE, ARABLE_MIN = 7.5, 0.3   # degrees; the least arable score ploughed (trial 1: 5.2 degrees, 0.35)
HAMLET_UNMET = 0.35         # share of a settlement's arable demand it cannot find in its own land
FARM_GAP, FARM_SEED_GAP = 650.0, 450.0   # farmsteads: m from each other, from any settlement
SOIL = {'Plain': 1.0, 'RuralArea': 1.0, 'Steppe': 0.7, 'Forest': 0.85, 'Swamp': 0.3, 'Mountain': 0.25, 'Snow': 0.0,
        'Desert': 0.2, 'Dune': 0.0, 'Canyon': 0.1, 'Beach': 0.2, 'Cliff': 0.0, 'Fording': 0.4, 'Bridge': 0.5}
LU = ['untouched', 'wood', 'rough', 'garden', 'arable', 'pasture', 'meadow', 'managed_wood', 'scrub', 'water', 'own_ground']
LU_RGB = {'untouched': (150, 160, 120), 'wood': (40, 85, 40), 'rough': (165, 150, 95), 'garden': (230, 120, 60),
          'arable': (225, 200, 90), 'pasture': (140, 190, 90), 'meadow': (110, 170, 150), 'managed_wood': (85, 130, 60),
          'scrub': (140, 120, 80), 'water': (60, 110, 190), 'own_ground': (120, 110, 110)}
RANKS = [('footpath', 2.0), ('track', 8.0), ('lane', 25.0), ('road', 70.0)]   # wear thresholds (trip weight crossings)


def relax(cost, seeds, label=None, max_pass=4000):
    """Least-cost distance (cost per cell crossed, times the step length in cells) from seed cells, 8-neighbour, by repeated
    vectorised relaxation until nothing improves. seeds: bool mask or int labels (>= 0 seeds; -1 not). Returns (dist, lab)."""
    n0, n1 = cost.shape
    D = np.full(cost.shape, np.inf)
    lab = np.full(cost.shape, -1, np.int32)
    if label is None:
        D[seeds] = 0.0
        lab[seeds] = 0
    else:
        s = label >= 0
        D[s] = 0.0
        lab[s] = label[s]
    steps = [(-1, 0, 1.0), (1, 0, 1.0), (0, -1, 1.0), (0, 1, 1.0), (-1, -1, 1.4142), (-1, 1, 1.4142), (1, -1, 1.4142), (1, 1, 1.4142)]
    for _ in range(max_pass):
        changed = False
        for di, dj, ln in steps:
            a0, a1 = max(di, 0), n0 + min(di, 0)
            b0, b1 = max(dj, 0), n1 + min(dj, 0)
            src = D[a0 - di:a1 - di, b0 - dj:b1 - dj]
            w = 0.5 * (cost[a0:a1, b0:b1] + cost[a0 - di:a1 - di, b0 - dj:b1 - dj]) * ln
            cand = src + w
            tgt = D[a0:a1, b0:b1]
            better = cand < tgt - 1e-9
            if better.any():
                changed = True
                tgt[better] = cand[better]
                lab[a0:a1, b0:b1][better] = lab[a0 - di:a1 - di, b0 - dj:b1 - dj][better]
        if not changed:
            break
    return D, lab


def trace(D, i, j, max_len=100000):
    """Steepest descent on a distance field from (i, j) back to a seed: the least-cost path's cells."""
    n0, n1 = D.shape
    path = [(i, j)]
    for _ in range(max_len):
        if D[i, j] <= 0:
            break
        best, bi, bj = D[i, j], i, j
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                a, b = i + di, j + dj
                if (di or dj) and 0 <= a < n0 and 0 <= b < n1 and D[a, b] < best:
                    best, bi, bj = D[a, b], a, b
        if (bi, bj) == (i, j):
            break
        i, j = bi, bj
        path.append((i, j))
    return path


def coarse(a, k, how='mean'):
    n0, n1 = (a.shape[0] // k) * k, (a.shape[1] // k) * k
    v = a[:n0, :n1].reshape(n0 // k, k, n1 // k, k)
    return v.mean(axis=(1, 3)) if how == 'mean' else (v.max(axis=(1, 3)) if how == 'max' else v.min(axis=(1, 3)))


def load(dump, modules):
    d = pickle.load(open(dump, 'rb'))
    H = np.asarray(d['H'], np.float64)
    sp, sea, ox, oy = float(d['sp']), float(d['sea']) + 0.3, float(d['cx0']), float(d['cy0'])
    n = H.shape[0]
    T = rd.terrain_raster(modules, sp, n, scale=50.0, origin=(ox, oy), naval=True)[:H.shape[0], :H.shape[1]]
    names = {v: k for k, v in rd.TERRAIN.items()}
    sets = [dict(id=t[0], kind=t[1], x=float(t[2]) - ox, y=float(t[3]) - oy) for t in d['towns']]
    river = []
    for ln in d['lines']:
        pts = np.asarray(ln['pts'], np.float64) - (ox, oy)
        w = np.asarray(ln['w'], np.float64)
        wbt = ln.get('wbt')
        river.append(dict(id=ln['id'], pts=pts, w=w, kind=ln.get('kind', ''),
                          wbt=None if wbt is None else np.asarray(wbt, np.float64)))
    roads = [dict(tier=int(s['tier']), pts=np.asarray(s['pts'], np.float64)) for s in d.get('segments') or []]
    lock = d.get('lock')
    lock = np.zeros(H.shape, bool) if lock is None else np.asarray(lock, bool)
    return dict(H=H, sp=sp, sea=sea, T=T, names=names, sets=sets, river=river, roads=roads, lock=lock, ox=ox, oy=oy)


def rasterise_river(world):
    H, sp = world['H'], world['sp']
    n0, n1 = H.shape
    water = np.zeros(H.shape, bool)
    width = np.zeros(H.shape)
    nav = np.zeros(H.shape, bool)
    for r in world['river']:
        wbt = r.get('wbt')
        for k, ((x, y), wb) in enumerate(zip(r['pts'], r['w'])):
            ww = float(np.clip(0.25 * wb, 12.0, 45.0)) if r['kind'] != 'navigable' else float(np.clip(0.3 * wb, 40.0, 60.0))
            if r['kind'] == 'navigable' and wbt is not None and k < len(wbt) and np.isfinite(wbt[k]):
                ww = max(40.0, float(wbt[k]))      # the builder's width from the battle maps (rivers.channel_width; rm89: median ~300 m)
            rr = max(1, int(round(ww / 2 / sp)))
            i, j = int(round(y / sp)), int(round(x / sp))
            i0, i1, j0, j1 = max(0, i - rr), min(n0, i + rr + 1), max(0, j - rr), min(n1, j + rr + 1)
            if i0 < i1 and j0 < j1:
                yy, xx = np.mgrid[i0:i1, j0:j1]
                m = (yy - i) ** 2 + (xx - j) ** 2 <= rr * rr
                water[i0:i1, j0:j1] |= m
                if r['kind'] == 'navigable':
                    nav[i0:i1, j0:j1] |= m
                width[i0:i1, j0:j1] = np.where(m, np.maximum(width[i0:i1, j0:j1], ww), width[i0:i1, j0:j1])
    world['nav'] = nav
    return water, width


def field_wet(path, H, sp, ox, oy):
    """Water the built world draws, from its water field (CWWF v2) on our cells: L / G water
    over the ground, and the sea over ground under it (ox, oy: our cells' corner in map metres; a field of 2026-11-22 or later is in scene metres with its map corner at header 44, an older window's origin is that corner: both read). The plan's river lines miss the fill planes, ponds and settlement water
    (rm89lg round 4: paths 0.1-0.2 % under water, the same over rm89 without land growth)."""
    import water_field as wf
    R = wf.Reader(open(path, 'rb').read())
    mx, my = struct.unpack_from('<ff', R.d, 44)
    wet = np.zeros(H.shape, bool)
    for i in range(H.shape[0]):
        for j in range(H.shape[1]):
            cls, lev = R.at(j * sp + ox - mx, i * sp + oy - my)
            if cls == wf.SEA:
                wet[i, j] = H[i, j] < R.sea
            elif cls != wf.DRY and lev is not None:
                wet[i, j] = lev > H[i, j] + 0.05
    return wet


def simulate(world, steps=12, seed=7, log=print):
    rng = np.random.default_rng(seed)
    H, sp, sea, T, names = world['H'], world['sp'], world['sea'], world['T'], world['names']
    n0, n1 = H.shape
    cell_ha = sp * sp / 10000.0
    big = H.size > 4e6                        # the whole map: single precision and the compiled travel kernel (gridcost)
    river, rwidth = rasterise_river(world)
    if 'water_mask' in world:
        # a built world's own water (land_growth_map): its inland water fordable like a stream where a way crosses; the sea and the sea's rivers not
        world['nav'] = np.zeros(H.shape, bool)          # (what is too deep is in sea_mask)
        river, rwidth = world['water_mask'].copy(), np.where(world['water_mask'], np.float32(20.0), np.float32(0.0))
    fw = world.get('field_wet')
    if fw is not None:
        # the built water the river lines miss: fordable like a stream (a ford where a path crosses), never fields
        extra = fw & ~river & (H >= sea)
        river = river | extra
        rwidth = np.where(extra & (rwidth == 0), 20.0, rwidth)
        log(f'water field: {int(extra.sum())} more water cells than the river lines ({100.0 * extra.mean():.2f} %)')
    sea_m = (H < sea) & ~river if 'sea_mask' not in world else world['sea_mask'] & ~river
    water = river | sea_m
    gy, gx = np.gradient(H, sp)
    slope = np.degrees(np.arctan(np.hypot(gx, gy)))
    fname = [names.get(v, 'none') for v in range(256)]
    # (no campaign face: outside the campaign's land, nobody ploughs or goes there)
    soil = np.array([SOIL.get(v, 0.4) if v != 'none' or not big else 0.0 for v in fname], np.float32 if big else np.float64)[T]
    forest, swamp = T == fname.index('Forest') if 'Forest' in fname else T > 255, T == fname.index('Swamp') if 'Swamp' in fname else T > 255
    soft = ~np.isin(T, [q for q, v in enumerate(fname) if v in ('Mountain', 'Cliff', 'Canyon', 'Snow')])
    # wetness: near water, gentle and low (a crude flood plain)
    D_w, _ = relax(np.ones(H.shape), water, max_pass=60) if not big else __import__('gridcost').multi(np.ones(H.shape, np.float32), np.where(water, 0, -1), 60.0)
    dist_w = D_w * sp
    wet = (dist_w < 90) & (slope < 4) & ~water | swamp
    one = np.float32(1.0) if big else 1.0
    own = world['lock']
    # ploughable up to ARABLE_MAX_SLOPE (strips along the contour; 6-7.5 degrees are lynchet ground), best when flat
    arable_s = soil * np.clip(1 - slope / 12.0, 0, 1) * (slope <= ARABLE_MAX_SLOPE) * np.where(wet, 0.2 * one, one)
    pasture_s = np.maximum(soil, 0.3) * np.clip(1 - slope / 18.0, 0, 1)
    # travel cost per cell (cost-metres a metre): slope, wet, wood, rivers (fordable: dear), sea (none)
    cost = (1.0 + 3.0 * np.tan(np.radians(slope)) ** 2 * 25 + np.where(wet, 0.6, 0) + np.where(forest, 0.5, 0)
            + np.where(river & (rwidth <= 30), 12.0, 0) + np.where(river & (rwidth > 30), 60.0, 0))
    # the sea and navigable water: no crossing of their own (river rules: ships pass; a village lane gets no high bridge
    # -- rm89lg 11-21: a lane over the river mouth was given a 56 m timber bridge); only today's trunk roads cross them
    cost = np.where(sea_m | world['nav'], 1e6, cost)
    if big:
        cost = np.where(T == 0, 1e6, cost).astype(np.float32)
    # trunk roads (the builder's T1-T3) are cheap from the start
    trunk = np.zeros(H.shape, np.int8)
    for r in world['roads']:
        pts = r['pts']
        for (xa, ya), (xb, yb) in zip(pts[:-1], pts[1:]):
            k = max(1, int(math.hypot(xb - xa, yb - ya) / (sp * 0.5)))
            for t in np.linspace(0, 1, k + 1):
                i, j = int((ya + t * (yb - ya)) / sp), int((xa + t * (xb - xa)) / sp)
                if 0 <= i < n0 and 0 <= j < n1:
                    trunk[i, j] = max(trunk[i, j], 4 - r['tier'])
    cost = np.where(trunk > 0, np.minimum(cost, 0.5), cost)
    # seeds: every settlement but hideouts; ports go with their towns
    seeds = []
    for s in world['sets']:
        if s['kind'] == 'hideout' or not (0 <= s['x'] < n1 * sp and 0 <= s['y'] < n0 * sp):
            continue
        seeds.append(dict(s, hh=float(HOUSEHOLDS.get(s['kind'], 30)), alive=True, born=0, parent=None))
    lu = np.zeros(H.shape, np.int8)
    ppl = world.get('people')                 # run 7's causes (land_growth_people): what a village makes shapes its land
    if ppl:
        import land_growth_people as lgp
        sun_ = lgp.sun(H, sp)
        crop = np.zeros(H.shape, np.int8)
    history, findings = [], []
    ham0 = None
    for step in range(steps):
        if step in HARD_STEPS:
            ham = [k for k, s in enumerate(seeds) if s['kind'] == 'hamlet' and s['alive']]
            if ham0 is None:
                ham0 = len(ham)
            ham.sort(key=lambda k: seeds[k].get('score', 0))
            for k in ham[:max(1, int(HAMLET_FAIL * ham0))] if ham else ():
                seeds[k]['alive'] = False
                seeds[k]['abandoned'] = step
            for s in seeds:
                s['hh'] *= HARD_STEP_CUT
        else:
            for s in seeds:
                if s['alive']:
                    s['hh'] *= GROWTH
        live = [k for k, s in enumerate(seeds) if s['alive']]
        lab0 = np.full(H.shape, -1, np.int32)
        for k in live:
            i, j = int(seeds[k]['y'] / sp), int(seeds[k]['x'] / sp)
            lab0[max(0, i - 1):i + 2, max(0, j - 1):j + 2] = k
        D, lab = relax(cost, None, label=lab0) if not big else __import__('gridcost').multi(np.where(cost < 1e5, cost, np.inf), lab0)
        tdist = D * sp
        if step == 0:
            # households at the start are at most half what the settlement's own arable-grade land feeds: the land fills
            # as they grow (x2.1 by year 200), so the daughter hamlets come when it is full, not at once
            good = arable_s > ARABLE_MIN
            for k in live:
                cap = float((good & (lab == k)).sum()) * cell_ha / ARABLE_HA
                seeds[k]['hh'] = max(3.0, min(seeds[k]['hh'], 0.5 * cap))
                seeds[k]['cap0'] = round(cap, 1)
        lu[:] = 0
        lu[water] = LU.index('water')
        lu[own] = LU.index('own_ground')
        free = (lu == 0)
        new_seeds = []
        if ppl:
            crop[:] = 0
            findings = []
            newly = np.zeros(H.shape, bool)          # land a hamlet founded this step will take
        order_ = np.argsort(lab.ravel(), kind='stable')
        bound_ = np.searchsorted(lab.ravel()[order_], np.arange(len(seeds) + 1))
        free_ = free.ravel()
        for k in live:
            s = seeds[k]
            all_ = order_[bound_[k]:bound_[k + 1]]                # its land's cells, row by row
            ii = np.unravel_index(all_[free_[all_]], H.shape)
            if not len(ii[0]):
                continue
            t = tdist[ii]
            order = np.argsort(t)
            need_g = int(s['hh'] * GARDEN_HA / cell_ha)
            g_pick = order[:need_g * 3]
            g_pick = g_pick[t[g_pick] < GARDEN_REACH][:need_g]
            lu[ii[0][g_pick], ii[1][g_pick]] = LU.index('garden')
            A_HA, P_HA, W_HA, sp_crop, C_HA = lgp.needs(s, ppl) if ppl else (ARABLE_HA, PASTURE_HA, WOOD_HA, None, 0)
            if sp_crop:
                # what the village sells, on the ground that bears it, before its corn
                crop_v = lgp.crop_score(sp_crop, slope[ii], soil[ii], wet[ii], dist_w[ii], sun_[ii])
                scv = crop_v - t / 4000.0
                need_c = int(s['hh'] * C_HA / cell_ha)
                cc = np.argsort(-scv)[:need_c * 4]
                cc = cc[(crop_v[cc] > 0.15) & (lu[ii[0][cc], ii[1][cc]] == 0)][:need_c]
                lu[ii[0][cc], ii[1][cc]] = LU.index('arable' if sp_crop == 'flax' else 'garden')
                crop[ii[0][cc], ii[1][cc]] = lgp.CROPS.index(sp_crop)
                if need_c and len(cc) < 0.5 * need_c:
                    findings.append(dict(place=s['id'], makes=s['makes'], crop=sp_crop, wants_ha=round(need_c * cell_ha, 1), found_ha=round(len(cc) * cell_ha, 1), year=step * 25))
            # arable: best score first, nearer first among equals
            sc = arable_s[ii] - t / 1500.0      # the infield: good ground near the village first, so the fields cluster
            need_a = int(s['hh'] * A_HA / cell_ha)
            cand = np.argsort(-sc)
            cand = cand[(arable_s[ii][cand] > ARABLE_MIN) & (lu[ii[0][cand], ii[1][cand]] == 0)][:need_a]
            far = t[cand]
            lu[ii[0][cand], ii[1][cand]] = LU.index('arable')
            s['score'] = float(np.mean(arable_s[ii][cand])) if len(cand) else 0.0
            # meadow on wet ground, pasture on the rest that grazes, managed wood at the edge
            need_p = int(s['hh'] * P_HA / cell_ha)
            scp = np.where(wet[ii], 0.9, pasture_s[ii]) - t / 3000.0
            pk = np.argsort(-scp)
            pk = pk[(lu[ii[0][pk], ii[1][pk]] == 0) & (scp[pk] >= 0.05)][:max(1, need_p)]
            lu[ii[0][pk], ii[1][pk]] = np.where(wet[ii[0][pk], ii[1][pk]], LU.index('meadow'), LU.index('pasture'))
            need_w = int(s['hh'] * W_HA / cell_ha)
            wk = order[(lu[ii[0][order], ii[1][order]] == 0) & (forest[ii[0][order], ii[1][order]] | (slope[ii[0][order], ii[1][order]] > 15))][:max(1, need_w)]
            lu[ii[0][wk], ii[1][wk]] = LU.index('managed_wood')
            # a hamlet when the arable it needs lies too far, or is not there at all (the land is full: the outfield is split
            # off to a daughter hamlet on its best far site; one a step a settlement, not from hamlets)
            s['unmet'] = 1.0 - len(cand) / max(1, need_a)
            if s['kind'] in ('village', 'castle') and ((len(far) and np.percentile(far, 90) > FAR_ARABLE) or s['unmet'] > HAMLET_UNMET):
                kk_ = np.unravel_index(all_, H.shape)
                okc = ~water[kk_] & ~own[kk_] & (arable_s[kk_] > 0.5) & (slope[kk_] < 5) & (tdist[kk_] > 600) & (tdist[kk_] < 3500) & (dist_w[kk_] < 500)
                ci, cj = kk_[0][okc], kk_[1][okc]
                if len(ci):
                    px, py = cj * sp, ci * sp
                    d_near = np.full(len(ci), np.inf)
                    for o in seeds + new_seeds:
                        if o['alive']:
                            d_near = np.minimum(d_near, np.hypot(px - o['x'], py - o['y']))
                    if ppl:
                        # room for its first households' corn within 400 m: the mother village's outfield, over 500 m's walk from it and not another hamlet's
                        a0, a1, b0, b1 = kk_[0].min(), kk_[0].max() + 1, kk_[1].min(), kk_[1].max() + 1
                        bx = np.s_[a0:a1, b0:b1]
                        un = _box_sum((arable_s[bx] > ARABLE_MIN) & ~np.isin(lu[bx], [9, 10]) & ~newly[bx] & (lab[bx] == k) & (tdist[bx] > 500), int(400 / sp))[ci - a0, cj - b0] * cell_ha
                        good = (un >= HOUSEHOLDS['hamlet'] * A_HA) & (d_near >= 150.0)
                    else:
                        good = d_near >= HAMLET_GAP
                    if good.any():
                        q = int(np.argmax(np.where(good, un if ppl else arable_s[ci, cj] + rng.random(len(ci)) * 0.05, -1)))
                        if ppl:
                            a_, b_, r_ = ci[q], cj[q], int(400 / sp)
                            newly[max(0, a_ - r_):a_ + r_ + 1, max(0, b_ - r_):b_ + r_ + 1] = True
                        new_seeds.append(dict(id=f"hamlet_{len(seeds) + len(new_seeds)}", kind='hamlet', x=float(px[q]), y=float(py[q]),
                                              hh=float(HOUSEHOLDS['hamlet']), alive=True, born=step, parent=s['id']))
        seeds += new_seeds
        if ppl:
            history.append(lu.astype(np.uint8))
        log(f'step {step} (year {step * 25}): {sum(s["alive"] for s in seeds)} settlements alive, {len(new_seeds)} hamlets founded'
            + (', the hard century' if step in HARD_STEPS else ''))
    # what is left: wood on forest ground, rough / heath on open ground; abandoned hamlets' land: scrub
    rest = lu == 0
    lu[rest & forest] = LU.index('wood')
    lu[rest & ~forest] = LU.index('rough')
    for s in seeds:
        if not s['alive']:
            i, j = int(s['y'] / sp), int(s['x'] / sp)
            r = int(350 / sp)
            sub = lu[max(0, i - r):i + r, max(0, j - r):j + r]
            sub[(sub == LU.index('rough')) | (sub == LU.index('pasture'))] = LU.index('scrub')
    more = {}
    if ppl:
        h_ = [np.where((h == 0) & forest, LU.index('wood'), np.where(h == 0, LU.index('rough'), h)).astype(np.uint8) for h in history]
        more = dict(crop=crop, findings=findings, history=h_ + [lu.astype(np.uint8)])
    return dict(more, lu=lu, lab=lab, tdist=tdist, seeds=seeds, water=water, river=river, rwidth=rwidth, slope=slope, cost=cost,
                trunk=trunk, sea_m=sea_m, wet=wet, soil=soil, dist_w=dist_w, forest=forest, soft=soft, sp=sp)


def wear_paths(world, st, rounds=3, k=2, log=print):
    """Trips wear least-effort paths on a 2x coarser graph; the wear lowers the cost for the next round."""
    sp = world['sp'] * k
    cost0 = coarse(st['cost'], k, 'max')
    lu_c = st['lu'][::k, ::k][:cost0.shape[0], :cost0.shape[1]]
    seeds = [s for s in st['seeds'] if s['alive']]
    wear = np.zeros(cost0.shape)
    n0, n1 = cost0.shape

    def ij(x, y):
        return min(n0 - 1, max(0, int(y / sp))), min(n1 - 1, max(0, int(x / sp)))
    # arable furlongs: one target per 250 m tile with arable, weighted by its cells
    targets = {}
    tile = int(250 / sp)
    ar = (lu_c == LU.index('arable'))
    lab_c = st['lab'][::k, ::k][:n0, :n1]
    for a in range(0, n0, tile):
        for b in range(0, n1, tile):
            m = ar[a:a + tile, b:b + tile]
            if m.sum() > 4:
                owner = np.bincount(lab_c[a:a + tile, b:b + tile][m].clip(0)).argmax()
                ci, cj = np.nonzero(m)
                targets.setdefault(owner, []).append((a + int(np.median(ci)), b + int(np.median(cj)), m.sum() / 20.0))
    idx = {id(s): kk for kk, s in enumerate(st['seeds'])}
    last = []
    for rd_ in range(rounds):
        cost = cost0 / (1.0 + wear / 8.0)
        for s in seeds:
            i, j = ij(s['x'], s['y'])
            trips = [(a, b, w) for a, b, w in targets.get(idx[id(s)], [])]
            others = sorted((o for o in seeds if o is not s), key=lambda o: math.hypot(o['x'] - s['x'], o['y'] - s['y']))
            for o in others[:3]:
                trips.append(ij(o['x'], o['y']) + (3.0,))
            for kind, wt in (('castle', 2.0), ('town', 5.0)):
                cand = [o for o in others if o['kind'] == kind]
                if cand:
                    trips.append(ij(cand[0]['x'], cand[0]['y']) + (wt,))
            # least effort from the seed on a sub-window round it and its trips' ends (paths detour: 1 km margin)
            mg = int(1000 / sp)
            a0 = max(0, min([i] + [t[0] for t in trips]) - mg); a1 = min(n0, max([i] + [t[0] for t in trips]) + mg + 1)
            b0 = max(0, min([j] + [t[1] for t in trips]) - mg); b1 = min(n1, max([j] + [t[1] for t in trips]) + mg + 1)
            seedm = np.zeros((a1 - a0, b1 - b0), bool)
            seedm[i - a0, j - b0] = True
            D, _ = relax(cost[a0:a1, b0:b1], seedm)
            for a, b, w in trips:
                if D[a - a0, b - b0] < 1e5:      # (a trip only the sea or a navigable reach would carry: not walked)
                    tr = [(p + a0, q + b0) for p, q in trace(D, a - a0, b - b0)]
                    for (p, q) in tr:
                        wear[p, q] += w / rounds
                    if rd_ == rounds - 1:
                        last.append(tr)
        log(f'wear round {rd_ + 1}: {int((wear > RANKS[0][1]).sum())} cells worn to a footpath or more')
    rank = np.zeros(wear.shape, np.int8)
    for r_, (_, th) in enumerate(RANKS):
        rank[wear >= th] = r_ + 1
    return dict(wear=wear, rank=rank, k=k, sp=sp, chains=chains_of(last, rank, sp))


def chains_of(traces, rank, sp, drop=None):
    """The worn network as polylines: the edges the last round's trips used (on cells worn to a footpath or more), cut into
    chains between junctions and ends; each chain's rank is its median cell's. Points are cell centres in window metres."""
    adj = {}
    for tr in traces:
        for u, v in zip(tr[:-1], tr[1:]):
            if rank[u] >= 1 and rank[v] >= 1 and not (drop is not None and drop[u] and drop[v]):      # (drop: a built road runs there)
                adj.setdefault(u, set()).add(v)
                adj.setdefault(v, set()).add(u)
    seen, out = set(), []

    def walk(a, b):
        cells = [a, b]
        seen.add((a, b)); seen.add((b, a))
        while len(adj[cells[-1]]) == 2:
            nx = [c for c in adj[cells[-1]] if c != cells[-2]][0]
            if (cells[-1], nx) in seen:
                break
            seen.add((cells[-1], nx)); seen.add((nx, cells[-1]))
            cells.append(nx)
        return cells
    for u in adj:
        if len(adj[u]) != 2:
            for v in adj[u]:
                if (u, v) not in seen:
                    out.append(walk(u, v))
    for u in adj:                     # closed loops with no junction
        for v in adj[u]:
            if (u, v) not in seen:
                out.append(walk(u, v))
    res = []
    for cells in out:
        rk = sorted(int(rank[c]) for c in cells)[len(cells) // 2]
        res.append(dict(rank=rk, pts=[((j + 0.5) * sp, (i + 0.5) * sp) for i, j in cells]))
    return res


def _spaced(cands, gap, taken=None):
    """Greedy pick of (score, x, y, extra) candidates, best first, at least `gap` m apart (and from `taken`)."""
    taken = list(taken or [])
    out = []
    for c in sorted(cands, key=lambda c: -c[0]):
        if all(math.hypot(c[1] - u, c[2] - v) >= gap for u, v in taken):
            taken.append((c[1], c[2]))
            out.append(c)
    return out


def _box_sum(m, r):
    """Sum of m over a (2r+1)^2 box round each cell (summed-area table)."""
    c = np.pad(np.cumsum(np.cumsum(m.astype(np.float64), 0), 1), ((1, 0), (1, 0)))
    n0, n1 = m.shape
    i0 = np.clip(np.arange(n0) - r, 0, n0); i1 = np.clip(np.arange(n0) + r + 1, 0, n0)
    j0 = np.clip(np.arange(n1) - r, 0, n1); j1 = np.clip(np.arange(n1) + r + 1, 0, n1)
    return c[i1][:, j1] - c[i0][:, j1] - c[i1][:, j0] + c[i0][:, j0]


def features(world, st, pw, causes=None):
    """Points of a lived-in land from the final land and paths (LAND_GROWTH_SIM.md 3): farmsteads, mills, fords and bridges,
    inns, shrines, gallows, boundary stones; holloway flags on the path chains."""
    sp_f, H = world['sp'], world['H']
    k, sp = pw['k'], pw['sp']
    rank = pw['rank']
    n0, n1 = rank.shape
    lu, slope, seeds = st['lu'], st['slope'], st['seeds']
    alive = [s for s in seeds if s['alive']]
    river_c = (st['water'] & ~st['sea_m'])[::k, ::k][:n0, :n1]
    width_c = st['rwidth'][::k, ::k][:n0, :n1]
    lab_c = st['lab'][::k, ::k][:n0, :n1]
    out = []
    # (a built road has its own bridges)
    road_c = coarse(st['trunk'].astype(np.float32), k, 'max')[:n0, :n1] > 0 if causes is not None else np.zeros(rank.shape, bool)

    def near_seed(x, y, d):
        return any(math.hypot(s['x'] - x, s['y'] - y) < d for s in alive)
    # fords and bridges: worn paths over river cells, one a 150 m reach; a ford on narrow water, else a bridge
    cr = [(1.0 + rank[a, b], (b + 0.5) * sp, (a + 0.5) * sp, (a, b)) for a, b in np.argwhere((rank >= 1) & river_c & ~road_c)]
    for sc, x, y, (a, b) in _spaced(cr, 150.0):
        wide = width_c[a, b] > 30
        out.append(dict(kind='bridge' if wide or rank[a, b] >= 4 else 'ford', x=x, y=y, rank=int(rank[a, b]), width=float(width_c[a, b])))
    if causes is None:
        # mills: the steepest short reach of a stream within 1.5 km of a village or hamlet, one a 1.2 km, on a worn path's reach
        mills = []
        for r in world['river']:
            pts = r['pts']
            if len(pts) < 4:
                continue
            ii = np.clip((pts[:, 1] / sp_f).astype(int), 0, H.shape[0] - 1)
            jj = np.clip((pts[:, 0] / sp_f).astype(int), 0, H.shape[1] - 1)
            hs = H[ii, jj]
            seg = np.hypot(*np.diff(pts, axis=0).T)
            grad = np.abs(np.diff(hs)) / np.maximum(seg, 1)
            for q in np.argsort(-grad)[:12]:
                x, y = map(float, pts[q])
                if world['lock'][ii[q], jj[q]] or near_seed(x, y, 200.0):
                    continue
                if grad[q] > 0.008 and any(s['kind'] in ('village', 'hamlet') and math.hypot(s['x'] - x, s['y'] - y) < 1500 for s in alive):
                    # on the bank, not in the stream: half the width plus 8 m out, on the side of the nearest village
                    q2 = min(q + 1, len(pts) - 1)
                    tx, ty = pts[q2] - pts[max(q2 - 1, 0)]
                    tl = math.hypot(tx, ty) or 1.0
                    nx, ny = -ty / tl, tx / tl
                    vil = min((s for s in alive if s['kind'] in ('village', 'hamlet')), key=lambda s: math.hypot(s['x'] - x, s['y'] - y))
                    side = 1.0 if (vil['x'] - x) * nx + (vil['y'] - y) * ny >= 0 else -1.0
                    off = float(np.clip(0.25 * float(r['w'][min(q, len(r['w']) - 1)]), 12.0, 45.0)) / 2 + 8.0
                    mills.append((float(grad[q]), x + side * nx * off, y + side * ny * off, r['id']))
        for g, x, y, rid in _spaced(mills, 1200.0):
            out.append(dict(kind='mill', x=x, y=y, grad=round(g, 4), river=rid))
        # farmsteads: outfield farms on gentle farmland by a worn path and near water, best arable round them first, a cap of
        # one per km2 of farmland
        farmland = np.isin(lu, [4, 5, 6])          # arable, pasture, meadow
        path_near = _box_sum(rank >= 1, 3) > 0     # within ~75 m of a path (coarse grid)
        path_f = np.kron(path_near, np.ones((k, k), bool))
        pf = np.zeros(lu.shape, bool); pf[:path_f.shape[0], :path_f.shape[1]] = path_f[:lu.shape[0], :lu.shape[1]]
        ok = farmland & (slope < 5) & pf & (st['dist_w'] < 400) & ~st['wet']
        score = _box_sum(lu == 4, int(300 / sp_f))
        ci, cj = np.nonzero(ok)
        cand = [(float(score[a, b]) + 0.01 * ((a * 7919 + b * 104729) % 97), (b + 0.5) * sp_f, (a + 0.5) * sp_f, (a, b))
                for a, b in zip(ci, cj) if not near_seed((b + 0.5) * sp_f, (a + 0.5) * sp_f, FARM_SEED_GAP)]
        cap = int(farmland.sum() * sp_f * sp_f / 1e6)
        gy, gx = np.gradient(H, sp_f)
        for sc, x, y, (a, b) in _spaced(cand, FARM_GAP)[:cap]:
            owner = seeds[int(st['lab'][a, b])]['id'] if st['lab'][a, b] >= 0 else None
            out.append(dict(kind='farmstead', x=x, y=y, facing=round(math.degrees(math.atan2(-gy[a, b], -gx[a, b])), 0), of=owner))
        # inns: one by each town, on its busiest trunk road 0.5-1.5 km out (a crossroads by the gate), at most 2 a window
        inns = []
        tc = np.argwhere(st['trunk'] >= 2)
        tsum = _box_sum(st['trunk'] >= 1, 2)
        for s in alive:
            if s['kind'] != 'town' or not len(tc):
                continue
            d = np.hypot((tc[:, 1] + 0.5) * sp_f - s['x'], (tc[:, 0] + 0.5) * sp_f - s['y'])
            m = (d > 500) & (d < 1500)
            if m.any():
                q = np.argmax(np.where(m, tsum[tc[:, 0], tc[:, 1]], -1))
                inns.append((float(tsum[tc[q, 0], tc[q, 1]]), (tc[q, 1] + 0.5) * sp_f, (tc[q, 0] + 0.5) * sp_f, s['id']))
        for sc, x, y, of in _spaced(inns, 4000.0)[:2]:
            out.append(dict(kind='inn', x=x, y=y, of=of))
        # shrines: junctions where two tracks or more meet, and fords; one a 700 m, away from settlements
        deg = {}
        for c in pw['chains']:
            if c['rank'] >= 2:
                for e in (c['pts'][0], c['pts'][-1]):
                    deg[e] = deg.get(e, 0) + 1
        sh = [(float(v), x, y, 'crossroads') for (x, y), v in deg.items() if v >= 3 and not near_seed(x, y, 350)]
        sh += [(2.5, f['x'], f['y'], 'ford') for f in out if f['kind'] == 'ford' and not near_seed(f['x'], f['y'], 350)]
        for sc, x, y, at in _spaced(sh, 700.0):
            out.append(dict(kind='shrine', x=x, y=y, at=at))
    # boundary stones: where a lane or more crosses from one settlement's land to another's; one a 400 m
    cross = np.zeros(rank.shape, bool)
    cross[1:, 1:] = (rank[1:, 1:] >= 3) & (lab_c[1:, 1:] >= 0) & ((lab_c[1:, 1:] != lab_c[:-1, 1:]) | (lab_c[1:, 1:] != lab_c[1:, :-1]))
    bs = [(float(rank[a, b]), (b + 0.5) * sp, (a + 0.5) * sp, (a, b)) for a, b in np.argwhere(cross)]
    if causes is None:
        for sc, x, y, _ in _spaced(bs, 400.0):
            out.append(dict(kind='boundary_stone', x=x, y=y))
    else:
        # one stone where a way leaves one settlement's land for another's: the cells of one crossing (within 80 m, the same two lands) are one
        by_pair = {}
        for sc, x, y, (a, b) in bs:
            o = lab_c[a - 1, b] if lab_c[a - 1, b] != lab_c[a, b] else lab_c[a, b - 1]
            if o >= 0:
                by_pair.setdefault(tuple(sorted((int(lab_c[a, b]), int(o)))), []).append((sc, x, y, None))
        for (p, q), v in sorted(by_pair.items()):
            for sc, x, y, _ in _spaced(v, 80.0):
                out.append(dict(kind='boundary_stone', x=x, y=y, owner=seeds[p]['id'], owner2=seeds[q]['id'], cause_code='boundary',
                                cause=f"the way leaves {seeds[p]['id']}'s land for {seeds[q]['id']}'s here"))
    # gallows: on a castle's / town's land boundary, by its busiest lane or road out
    edge_ = (rank >= 3) & ((np.roll(lab_c, 1, 0) != lab_c) | (np.roll(lab_c, 1, 1) != lab_c) | (np.roll(lab_c, -1, 0) != lab_c) | (np.roll(lab_c, -1, 1) != lab_c))
    for kk, s in enumerate(seeds):
        if not s['alive'] or s['kind'] not in ('castle', 'town'):
            continue
        ci, cj = np.nonzero(edge_ & (lab_c == kk))
        if len(ci):
            q = int(np.argmax(pw['wear'][ci, cj]))
            out.append(dict(kind='gallows', x=float((cj[q] + 0.5) * sp), y=float((ci[q] + 0.5) * sp), of=s['id']))
    out += causes or []
    # holloways: lane-or-more chains over soft ground on slopes > 6 degrees (flag per chain, the length that sinks)
    soft = st['soft'] if 'soft' in st else ~np.isin(st['tname'], ['Mountain', 'Cliff', 'Canyon', 'Snow'])
    for c in pw['chains']:
        c['holloway_m'] = 0.0
        if c['rank'] < 3:
            continue
        for (x0, y0), (x1, y1) in zip(c['pts'][:-1], c['pts'][1:]):
            a, b = min(H.shape[0] - 1, int(y0 / sp_f)), min(H.shape[1] - 1, int(x0 / sp_f))
            if slope[a, b] > 6 and soft[a, b]:
                c['holloway_m'] += math.hypot(x1 - x0, y1 - y0)
    return out


HERO_KINDS = ('shrine', 'gallows', 'boundary_stone')
HERO_CLEAR = 70.0


def read_hero_spots(path):
    """R-121's hero spots (tools/world/hero_spots_sargot.tsv on claude/r-121-hero-spots): [(id, kind, x, y, facing)] in map
    metres, facing in compass degrees towards the spot's road (None when the table has no facing column)."""
    out, head = [], None
    for ln in open(path, encoding='utf-8'):
        if not ln.strip() or ln.startswith('#'):
            continue
        t = ln.rstrip('\n').split('\t')
        if head is None:
            head = t
            continue
        r = dict(zip(head, t))
        out.append((r['id'], r['kind'], float(r['x']), float(r['y']), float(r['facing']) if r.get('facing') else None))
    return out


def hero_clear(feats, spots, ox, oy, r=HERO_CLEAR):
    """Drop the shrines, gallows and boundary stones within r m of a hero spot's anchor (the hero spot is the shrine / gallows
    there, placed by hand on the native road graph). Features are window metres, spots map metres. Returns (kept, dropped)."""
    kept, dropped = [], []
    for f in feats:
        near = [s for s in spots if f['kind'] in HERO_KINDS and math.hypot(f['x'] + ox - s[2], f['y'] + oy - s[3]) < r]
        if near:
            dropped.append(dict(f, hero=near[0][0]))
        else:
            kept.append(f)
    return kept, dropped


def draw(world, st, pw, feats, path, crop=None, scale=1):
    from PIL import Image, ImageDraw
    H, sp = world['H'], world['sp']
    gy, gx = np.gradient(H, sp)
    shade = np.clip(0.75 + 0.6 * (-gx * 0.7 - gy * 0.7) / np.maximum(np.hypot(gx, gy) + 0.3, 0.3), 0.35, 1.15)
    rgb = np.zeros(H.shape + (3,))
    for k_, name in enumerate(LU):
        m = st['lu'] == k_
        rgb[m] = LU_RGB[name]
    rgb *= shade[..., None]
    img = np.clip(rgb, 0, 255).astype(np.uint8)
    k = pw['k']
    up = np.kron(pw['rank'], np.ones((k, k), np.int8))[:H.shape[0], :H.shape[1]]
    pad = np.zeros(H.shape, np.int8); pad[:up.shape[0], :up.shape[1]] = up
    cols = {1: (200, 190, 160), 2: (150, 110, 60), 3: (110, 70, 30), 4: (70, 40, 20)}
    for r_, c in cols.items():
        img[pad == r_] = c
    img[st['trunk'] > 0] = (60, 30, 15)
    im = Image.fromarray(img[::-1])   # north up
    dr = ImageDraw.Draw(im)
    n0 = H.shape[0]
    mark = {'mill': (30, 30, 200), 'ford': (0, 160, 220), 'bridge': (90, 90, 90), 'shrine': (220, 0, 220), 'gallows': (0, 0, 0),
            'boundary_stone': (255, 255, 255)}
    for f in feats:
        x, y = f['x'] / sp, n0 - 1 - f['y'] / sp
        dr.rectangle([x - 2, y - 2, x + 2, y + 2], fill=mark.get(f['kind'], (255, 0, 0)))
    for s in st['seeds']:
        x, y = s['x'] / sp, n0 - 1 - s['y'] / sp
        r = 6 if s['kind'] == 'town' else (5 if s['kind'] in ('castle', 'village') else 3)
        col = (255, 255, 255) if s['alive'] else (120, 120, 120)
        dr.ellipse([x - r, y - r, x + r, y + r], outline=(0, 0, 0), fill=col if s['kind'] != 'hamlet' else (250, 200, 0) if s['alive'] else (110, 90, 60))
    if crop:
        x0, y0, x1, y1 = crop
        im = im.crop((int(x0 / sp), int(n0 - y1 / sp), int(x1 / sp), int(n0 - y0 / sp)))
    if scale != 1:
        im = im.resize((im.width * scale, im.height * scale), Image.NEAREST)
    im.save(path)


def hedge_km(st, pw, sp):
    """Hedge length as the pictures lay it (north-west, open fields): both sides of lanes and up, parish boundaries through
    farmland (garden closes: wattle fences, apart); and per km2 of farmland (enclosed lowland England today ~4-8 km/km2; open fields far less)."""
    lanes = 2.0 * sum(math.hypot(x1 - x0, y1 - y0) for c in pw['chains'] if c['rank'] >= 3
                      for (x0, y0), (x1, y1) in zip(c['pts'][:-1], c['pts'][1:]))
    lu, lab = st['lu'], st['lab']
    farm = np.isin(lu, [4, 5, 6])
    b = ((lab[1:, :] != lab[:-1, :]) & farm[1:, :] & farm[:-1, :]).sum() + ((lab[:, 1:] != lab[:, :-1]) & farm[:, 1:] & farm[:, :-1]).sum()
    g = lu == 3
    gp = ((g[1:, :] != g[:-1, :]).sum() + (g[:, 1:] != g[:, :-1]).sum())
    tot = (lanes + float(b) * sp) / 1000.0          # garden closes are wattle fences, counted apart
    fkm2 = float(farm.sum()) * sp * sp / 1e6
    return dict(lanes=round(lanes / 1000.0, 1), parish=round(float(b) * sp / 1000.0, 1), garden_fences=round(float(gp) * sp / 1000.0, 1),
                total=round(tot, 1), per_km2_farmland=round(tot / max(fkm2, 1e-6), 2))


def stats(world, st, pw, feats):
    sp = world['sp']
    lu = st['lu']
    land = ~np.isin(lu, [LU.index('water'), LU.index('own_ground')])
    share = {name: round(100.0 * float(((lu == k) & land).sum()) / max(1, int(land.sum())), 1) for k, name in enumerate(LU) if name not in ('water', 'own_ground')}
    kind_n = {}
    for f in feats:
        kind_n[f['kind']] = kind_n.get(f['kind'], 0) + 1
    seeds = st['seeds']
    ham = [s for s in seeds if s['kind'] == 'hamlet']
    rank = pw['rank']
    km = {name: round(float((rank == r_ + 1).sum()) * pw['sp'] / 1000.0, 1) for r_, (name, _) in enumerate(RANKS)}
    vill = [s for s in seeds if s['kind'] in ('village', 'hamlet') and s['alive']]
    nn = sorted(min(math.hypot(a['x'] - b['x'], a['y'] - b['y']) for b in vill if b is not a) for a in vill) if len(vill) > 1 else []
    return dict(land_share_pct=share, paths_km_by_rank=km, features=kind_n,
                hamlets=dict(founded=len(ham), alive=sum(s['alive'] for s in ham), abandoned=sum(not s['alive'] for s in ham)),
                village_or_hamlet_nearest_m=dict(p10=round(nn[len(nn) // 10]) if nn else None, median=round(nn[len(nn) // 2]) if nn else None,
                                                  p90=round(nn[9 * len(nn) // 10]) if nn else None),
                fields_on_steep_cells=int(((lu == LU.index('arable')) & (st['slope'] > 8)).sum()),
                holloway_km=round(sum(c.get('holloway_m', 0.0) for c in pw['chains']) / 1000.0, 2),
                hedge_km=hedge_km(st, pw, sp),
                farmland_km2=round(float(np.isin(lu, [4, 5, 6]).sum()) * sp * sp / 1e6, 1),
                unmet_arable_median=round(float(np.median([s.get('unmet', 0.0) for s in seeds if s['alive'] and s['kind'] != 'hamlet'])), 2))


def save_parish(out, world, st):
    """LAND_MODEL step 0b (S5, the ledger keeper): the run's own claim raster as the parish raster, and its hamlets as Ends.
    - ledger_parish_8m.npz: sid (u16, 1 + index into `sids`, 0 = no root) and use (u8, LU index) per run cell, `sids` (the roots in
      seed order), sp, origin (map metres of cell (0, 0)'s corner), rows y. lab holds the settlement seeds' labels only (it is
      relaxed once from them, before any hamlet), so every claimed cell's label is a root.
    - ledger_ends.tsv (ledger_schema 'ends'): each hamlet, its root found up its parent chain; x, y in the run's frame (map minus
      origin: ledger_frame.json); fate lived / deserted.
    Writes beside the run's tables; nothing the builder reads today changes."""
    import ledger_schema as ls
    seeds = st['seeds']
    by_id = {s['id']: s for s in seeds}
    roots = [s for s in seeds if s.get('parent') is None]
    idx = {s['id']: k for k, s in enumerate(roots)}
    lab = np.asarray(st['lab'])
    sid_of_label = np.array([idx.get(seeds[k]['id'], -1) + 1 for k in range(len(seeds))] + [0], np.uint16)
    sid = sid_of_label[np.where(lab >= 0, lab, len(seeds))].astype(np.uint16)
    np.savez_compressed(os.path.join(out, 'ledger_parish_8m.npz'), sid=sid, use=np.asarray(st['lu'], np.uint8),
                        sids=np.array([s['id'] for s in roots]), uses=np.array(LU), sp=float(world['sp']),
                        origin=np.array([float(world['ox']), float(world['oy'])]))

    def root_of(s):
        seen = set()
        while s.get('parent') is not None and s['id'] not in seen:
            seen.add(s['id'])
            s = by_id.get(s['parent'], s)
        return s['id'] if s.get('parent') is None else ''
    rows = [dict(eid=ls.stable_id('end', root_of(s), s['id'], round(s['x']), round(s['y'])), settlement=root_of(s), way='', form='',
                 fate='lived' if s.get('alive', True) else 'deserted', x=float(s['x']), y=float(s['y']), cells='')
            for s in seeds if s.get('parent') is not None]
    ls.write(os.path.join(out, 'ledger_ends.tsv'), 'ends', rows, made_by='land_growth.save_parish')
    json.dump(dict(frame='run', origin_map=[float(world['ox']), float(world['oy'])], note='scene metres = run + origin_map - the window\'s '
                   'native_scene_map cx0 / cy0'), open(os.path.join(out, 'ledger_frame.json'), 'w'))
    claimed = int((sid > 0).sum())
    print(f'ledger 0b: parish raster {sid.shape[1]} x {sid.shape[0]} at {world["sp"]:g} m, {len(roots)} roots, '
          f'{100 * claimed / max(1, sid.size):.0f} % of cells claimed; {len(rows)} ends ({sum(r["fate"] == "deserted" for r in rows)} deserted)')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dump'); ap.add_argument('modules'); ap.add_argument('out')
    ap.add_argument('--steps', type=int, default=12); ap.add_argument('--seed', type=int, default=7)
    ap.add_argument('--heights', default='', help="the builder's --land-growth-dump (post-carve heights) in place of the plan "
                    "dump's pre-carve ones: paths and fields on the ground as built (channels, shelves, settlement ground)")
    ap.add_argument('--water-field', default='', help="the built window's water field (water_field_<scene>.bin): its ponds, fill planes "
                    'and settlement water as water (best with --heights of the same build)')
    ap.add_argument('--hero-spots', default='', help="R-121's hero spots TSV (map metres): no shrine, gallows or boundary stone "
                    'within 70 m of an anchor (the hero spot is the one there)')
    ap.add_argument('--hero-yards', default='', help="R-121's hero yards (hero_spots_check.py --yards: id, x, y, r map metres): "
                    'the ground each hero scene needs clear, painted short grass with no strips and no trees')
    ap.add_argument('--trade', default='', help="the cause 'trade and travel' (land_growth_trade.py): the whole map's road graph TSV (its nodes table "
                    'beside it); writes land_growth_trade.json and land_growth_traffic.npz, nothing else changes')
    ap.add_argument('--people', default='', help="run 7's causes (land_growth_people.py; needs --trade): the native houses table (native_houses.tsv); village "
                    'types in the land, households outside the villages, paths worn by the traffic, the history for the nature run')
    ap.add_argument('--built', default='', metavar='MODULE,SCENE', help="a built window whose fine heights and water field the run stands on (with the plan dump of the same window)")
    ap.add_argument('--window-graph', default='', help='the built window\'s native_road_graph TSV (nodes beside it): with --campaign-log its parties take the road by the game\'s rule')
    ap.add_argument('--homes-rule', default='hearths', choices=('hearths', 'weighted'))
    ap.add_argument('--campaign-log', default='', help='the trips of a logged campaign (campaign_log.py) in place of the trade cause\'s own villagers and caravans')
    ap.add_argument('--trade-rates', default='', help='rate=factor,... multiplies a rate of the trade cause (a sensitivity run)')
    ap.add_argument('--reuse', action='store_true', help='reuse the cached simulation state in <out> (drawing and features only)')
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    world = load(a.dump, a.modules)
    if a.heights:
        z = np.load(a.heights)
        if abs(float(z['cx0']) - world['ox']) > 0.5 or abs(float(z['cy0']) - world['oy']) > 0.5 or abs(float(z['sp']) - world['sp']) > 1e-6 or \
                z['H'].shape != world['H'].shape:
            raise SystemExit(f'--heights: another window ({float(z["cx0"]):.1f},{float(z["cy0"]):.1f} sp {float(z["sp"])} {z["H"].shape})')
        dH = z['H'].astype(np.float64) - world['H']
        print(f'heights: post-carve from {a.heights} (moved by more than 1 m on {100.0 * float((np.abs(dH) > 1).mean()):.1f} % of the cells, '
              f'lowest change {dH.min():.1f} m)')
        world['H'] = z['H'].astype(np.float64)
    if a.built:
        import land_growth_map as lgm
        lgm.use_built(world, *a.built.rsplit(',', 1))
    if a.water_field:
        world['field_wet'] = field_wet(a.water_field, world['H'], world['sp'], world['ox'], world['oy'])
    print(f'window {world["H"].shape} at {world["sp"]:.2f} m, sea {world["sea"]:.2f}, {len(world["sets"])} settlements, '
          f'{len(world["river"])} river lines, {len(world["roads"])} road segments')
    if a.people:
        if not a.trade:
            raise SystemExit('--people needs --trade')
        import land_growth_trade as lgt, native_houses
        import land_growth_people as lgp_
        lgp_.RULE = a.homes_rule
        world['people'] = dict(camp=lgt.campaign(a.modules), native=native_houses.read(a.people))
    import time
    t0 = time.time()
    cache = os.path.join(a.out, f'state_{a.steps}_{a.seed}.pkl')
    if a.reuse and os.path.exists(cache):
        st, pw = pickle.load(open(cache, 'rb'))
    else:
        st = simulate(world, a.steps, a.seed)
        print(f'simulation {time.time() - t0:.0f} s', flush=True)
        pw = wear_paths(world, st)
        print(f'paths {time.time() - t0:.0f} s', flush=True)
        pickle.dump((st, pw), open(cache, 'wb'))
    if a.window_graph:
        import land_growth_roads as lgr
        world['road_graph'] = lgr.Graph.read(a.window_graph, a.window_graph.replace('native_road_graph_', 'native_road_nodes_'), world['ox'], world['oy'])
    if a.campaign_log:
        import campaign_log as cl
        world['log'] = cl.rates(cl.read(a.campaign_log)[0])
    if a.trade:
        import land_growth_trade as lgt
        r = lgt.run(world, st, pw, a.modules, (a.trade, a.trade.replace('native_road_graph_', 'native_road_nodes_')), seed=a.seed,
                    rates={k: float(v) for k, v in (q.split('=') for q in a.trade_rates.split(',') if q)})
        lgt.save(a.out, r)
        if 'pw' in r:
            pw = r['pw']
        if a.people:
            import land_growth_tables as lgtab
            lgtab.write(a.out, 'window', world, r)
    feats = features(world, st, pw, [p for p in r['places'] if p['kind'] != 'lurk'] if a.people else None)
    hero_dropped, heroes, hero_yards = [], [], []
    if a.hero_yards:
        import land_growth_fields as lgf_
        hero_yards = lgf_.read_yards(a.hero_yards)
        world['hero_yards'] = [(x - world['ox'], y - world['oy'], r) for _, x, y, r in hero_yards]
    if a.hero_spots:
        heroes = read_hero_spots(a.hero_spots)
        feats, hero_dropped = hero_clear(feats, heroes, world['ox'], world['oy'])
        world['verges'] = [(h[2] - world['ox'], h[3] - world['oy'], h[4]) for h in heroes]   # the pictures' verges, as the painter's
        print(f'hero spots: {len(hero_dropped)} features dropped within {HERO_CLEAR:.0f} m of an anchor: '
              + ', '.join(f"{f['kind']} for {f['hero']}" for f in hero_dropped))
    if a.people:
        def ground_(x, y):
            return float(world['H'][min(world['H'].shape[0] - 1, max(0, int(y / world['sp']))), min(world['H'].shape[1] - 1, max(0, int(x / world['sp'])))])
        lgtab.places(a.out, 'window', world, r, feats + [p for p in r['places'] if p['kind'] == 'lurk'], ground_, st['seeds'])
    s = stats(world, st, pw, feats)
    print(json.dumps(s, indent=1))
    json.dump(dict(stats=s, features=feats, hero_dropped=hero_dropped, hero_spots=heroes, hero_yards=hero_yards, seeds=[{k: v for k, v in x.items() if k in ('id', 'kind', 'x', 'y', 'hh', 'alive', 'born', 'parent', 'abandoned', 'culture', 'makes', 'market', 'out_homes', 'scene_houses')} for x in st['seeds']]),
              open(os.path.join(a.out, 'land_growth.json'), 'w'), indent=1, default=float)
    json.dump([dict(rank=c['rank'], kind=RANKS[c['rank'] - 1][0], holloway_m=round(c.get('holloway_m', 0.0), 1),
                    pts=[[round(x, 1), round(y, 1)] for x, y in c['pts']]) for c in pw['chains']],
              open(os.path.join(a.out, 'land_growth_paths.json'), 'w'))
    # the land-use raster on the window's cells (rows = y from cy0; class ids = LU order) for the builder trial and the preview
    np.save(os.path.join(a.out, 'land_growth_landuse.npy'), st['lu'])
    json.dump(dict(classes=LU, sp=world['sp'], origin=[world['ox'], world['oy']], rows='y'),
              open(os.path.join(a.out, 'land_growth_landuse.json'), 'w'))
    if a.people:
        np.save(os.path.join(a.out, 'landuse_history.npy'), np.stack(st['history']))
        np.save(os.path.join(a.out, 'land_growth_crop.npy'), st['crop'])
        json.dump(dict(years=[25 * k for k in range(len(st['history']))], classes=LU, crops=__import__('land_growth_people').CROPS, findings=st['findings'],
                       mill_heads=[dict(x=p['x'], y=p['y'], fall_m=p['fall'], kw=p['kw'], households=p['homes']) for p in r['places'] if p['kind'] == 'mill'],
                       abandoned=[dict(id=x['id'], x=x['x'], y=x['y'], year=25 * x['abandoned'], cause='the hard century') for x in st['seeds'] if 'abandoned' in x]),
                  open(os.path.join(a.out, 'land_events.json'), 'w'), indent=1, default=float)
    save_parish(a.out, world, st)
    draw(world, st, pw, feats, os.path.join(a.out, 'land_growth_cells.png'))
    import land_growth_draw as lgd
    import land_growth_fields as lgf
    lgf.save(os.path.join(a.out, 'land_growth_furlongs.npz'), lgd.furlongs(world, st))   # what --land-growth paints
    lgd.overview(world, st, pw, feats, os.path.join(a.out, 'lg_overview.jpg'))
    rows = ['name\twin_x0\twin_y0\twin_x1\twin_y1\tmap_x0\tmap_y0\tmap_x1\tmap_y1\tpx_m\tfile']
    for name, cx, cy, half, title in spots(st, feats):
        lgd.closeup(world, st, pw, feats, cx, cy, half, os.path.join(a.out, f'lg_{name}.jpg'), title=title)
        # the drape for the 3D preview: ground only, north up (row 0 = the bounds' max y), 2 m a pixel
        lgd.closeup(world, st, pw, feats, cx, cy, half, os.path.join(a.out, f'lg_drape_{name}.png'), drape=True)
        b = (cx - half, cy - half, cx + half, cy + half)
        rows.append('\t'.join([name] + [f'{x:.1f}' for x in b] + [f'{b[0] + world["ox"]:.1f}', f'{b[1] + world["oy"]:.1f}',
                                                                f'{b[2] + world["ox"]:.1f}', f'{b[3] + world["oy"]:.1f}', '2.0', f'lg_drape_{name}.png']))
        print('close-up', name, round(cx), round(cy))
    open(os.path.join(a.out, 'drape_bounds.tsv'), 'w').write('\n'.join(rows) + '\n')
    if a.people:
        import land_growth_labour as lgl
        _, _, rows_, _ = lgl.plan(a.out)
        lgl.write(a.out, 'window', rows_)
    print('->', a.out)


def _median_slope(st, x, y, r_m):
    sp = st.get('sp', 12.71875)
    i, j, r = int(y / sp), int(x / sp), int(r_m / sp)
    w = st['slope'][max(0, i - r):i + r + 1, max(0, j - r):j + r + 1]
    return float(np.median(w)) if w.size else 90.0


def spots(st, feats):
    """Close-up spots: Sargot's fields, and the first of each of the KCD2 matches (a farmstead, a hamlet, a mill, a ford)."""
    out = []
    for s in st['seeds']:
        if s['id'] == 'town_V1':
            out.append(('sargot', s['x'], s['y'], 1400.0, 'Round Sargot: strip fields, lanes, hedges (2 m a pixel)'))
    seeds_alive = [s for s in st['seeds'] if s['alive'] and s['kind'] == 'village']
    farms = [f for f in feats if f['kind'] == 'farmstead']
    if farms:   # the farmstead with the most arable round it: the first in the list (best score first)
        f = farms[0]
        out.append(('farmstead', f['x'], f['y'], 700.0, f"An outfield farmstead of {f.get('of')} (2 m a pixel)"))
    c0 = 769 * 12.71875 / 2           # spots nearest the window's middle first (whole close-ups, not cut by the edge)
    hams = sorted((s for s in st['seeds'] if s['kind'] == 'hamlet'), key=lambda s: max(abs(s['x'] - c0), abs(s['y'] - c0)))
    feats = sorted(feats, key=lambda f: max(abs(f['x'] - c0), abs(f['y'] - c0)) if f['kind'] in ('mill', 'ford') else 0)
    live = [s for s in hams if s['alive']]
    for alive_ in (True, False):
        h = [s for s in hams if s['alive'] == alive_ and (alive_ or not any(math.hypot(o['x'] - s['x'], o['y'] - s['y']) < 250 for o in live))]
        # gentle surroundings first (median slope within 150 m under 6 degrees): a hamlet on a knoll among 20-45 degree breaks
        # made a tour spot of bare steep ground (rm89lg 5c 'deserted'); then nearest the window's middle, as before
        h.sort(key=lambda s: _median_slope(st, s['x'], s['y'], 150.0) >= 6.0)
        if h:
            out.append(('hamlet' if alive_ else 'deserted', h[0]['x'], h[0]['y'], 800.0,
                        ('A daughter hamlet' if alive_ else 'A hamlet deserted in the hard century') + f", founded year {h[0]['born'] * 25} (2 m a pixel)"))
    for kind, title in (('mill', 'A mill on a falling stream (2 m a pixel)'), ('ford', 'A ford where a track meets a stream (2 m a pixel)')):
        f = [x for x in feats if x['kind'] == kind]
        if f:
            out.append((kind, f[0]['x'], f[0]['y'], 600.0, title))
    if seeds_alive:
        v = max(seeds_alive, key=lambda s: s.get('score', 0))
        out.append(('village', v['x'], v['y'], 1000.0, f"{v['id']}'s lands (2 m a pixel)"))
    return out


if __name__ == '__main__':
    main()
