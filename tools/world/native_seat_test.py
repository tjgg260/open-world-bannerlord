"""Offline tests for native_seat (--native-seat): no game, no world. python -I native_seat_test.py -> PASS lines, ALL PASS / exit 1."""
import math
import os
import sys
import tempfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import native_seat as ns  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def fine_world(td, V=129, node=256.0, nodes=2, h=lambda X, Y: 40.0 + 0 * X, hmin=0.0, hmax=200.0, origin=(1000.0, 2000.0)):
    """A 2 x 2 node fine grid (x-major u16 files) of heights h(map x, map y)."""
    d = os.path.join(td, 'terrain_fine_t')
    os.makedirs(d)
    q = node / (V - 1)
    with open(os.path.join(d, 'meta.txt'), 'w', encoding='utf-8') as f:
        f.write(f'level 7\nV {V}\nhmin {hmin}\nhmax {hmax}\norder x-major\nquad {q}\nnode_size {node}\nnodes {nodes}\norigin {origin[0]} {origin[1]}\n')
    for nx in range(nodes):
        for ny in range(nodes):
            xs = origin[0] + nx * node + np.arange(V) * q
            ys = origin[1] + ny * node + np.arange(V) * q
            Xg, Yg = np.meshgrid(xs, ys, indexing='ij')           # [x, y]: x-major on disk
            np.round((h(Xg, Yg) - hmin) / (hmax - hmin) * 65535).astype('<u2').tofile(os.path.join(d, f'{nx}_{ny}.u16'))
    return d


try:
    with tempfile.TemporaryDirectory() as td:
        fine_world(td, h=lambda X, Y: 40.0 + 0.0 * X + 0.0 * Y, node=256.0)
        F = ns.Fine(td, 't')
        g, (x0, y0), q, ij0 = F.window(1120.0, 2120.0, 1380.0, 2380.0)
        check('window: flat 40 m across the node seam (x 1256)', np.allclose(g, 40.0, atol=0.01) and abs(x0 - 1120.0) < q)
        # a house floating 6 m over flat ground at (1250, 2250), its hillock
        n0, n1 = g.shape
        X, Y = np.meshgrid(x0 + np.arange(n1) * q, y0 + np.arange(n0) * q)
        con = np.zeros(g.shape, bool)
        surf, d = ns.hillock(1250.0, 2250.0, 45.9, 6.0, X, Y, g, con, q)
        top = float(surf[d <= ns.PAD].min())
        slope = np.degrees(np.arctan(np.hypot(*np.gradient(surf, q))))
        check('hillock: the pad at the base less 0.1 m', abs(top - 45.9) < 0.05)
        check('hillock: open ground, its steepest part near GENTLE (under 20 deg)', float(slope[d > ns.PAD + 1].max()) < 20.0)
        check('hillock: back to the ground within its run and fade', float(surf[d > ns.PAD + 1.6 * 1.35 * 1.18 * (math.pi / 2) * 6.1 / math.tan(math.radians(ns.GENTLE)) + 2].max()) < 40.05)
        # a street 15 m east of the house: the rise steepens toward it
        con2 = np.abs(X - 1265.0) <= 1.5
        surf2, _ = ns.hillock(1250.0, 2250.0, 45.9, 6.0, X, Y, g, con2, q)
        east = (np.abs(Y - 2250.0) < 2.0) & (X > 1257.0) & (X < 1264.0)
        check('hillock: a street within the gentle run steepens that side (faster fall east than west)',
              float(surf2[east].mean()) < float(surf[east].mean()) - 0.3)
        h1 = ns.hillock(1250.0, 2250.0, 45.9, 6.0, X, Y, g, con, q)[0]
        check('hillock: deterministic (same piece, same rise)', np.array_equal(surf, h1))
        # write back and read again
        changed = surf > g + 0.02
        t = F.write_window(surf, ij0, changed)
        F2 = ns.Fine(td, 't')
        g2, _, _, _ = F2.window(1120.0, 2120.0, 1380.0, 2380.0)
        F2.close(); F.close()
        check('write_window: the rise is in the node files (both nodes at the seam)', abs(float(np.nanmax(g2)) - 45.9) < 0.05 and len(t) >= 2)
    check('kinds: houses, huts, barns are buildings; walls, roofs, fences, sacks, keep parts are not',
          all(ns.is_building(k) for k in ('european_city_house_b', 'hut_b_fishing', 'european_castle_barn_b', 'pict_houses_m'))
          and not any(ns.is_building(k) for k in ('european_castle_wall_a_l2', 'european_castle_corner_c_roof', 'barn_fence_c',
                                                   'bd_mill_flour_sack', 'european_castle_keep_part_a')))
    tri = np.array([[[0, 0, 5.0], [10, 0, 5.0], [0, 10, 5.0]]])
    Xs, Ys = np.meshgrid(np.arange(0, 12, 1.0), np.arange(0, 12, 1.0))
    z = ns.raster_tris(tri, Xs, Ys)
    check('raster_tris: inside the triangle its height, outside inf', z[2, 2] == 5.0 and np.isinf(z[11, 11]))
    # --native-seat-spur: castle_village_EW4_2's case (a fishing hut, floor 40.9, on its village's lakeshore at 41.4, a lake bed 36 to
    # the north; our land a 55 m hump over it; its village's own ground 150 m east)
    Xs, Ys = np.meshgrid(np.arange(-250.0, 250.0, 1.6), np.arange(-250.0, 250.0, 1.6))
    hump = 42.0 + 14.0 * np.exp(-((Xs - 0.0) ** 2 + Ys ** 2) / (2 * 70.0 ** 2))
    native = np.where(Ys > 25.0, 36.0, 41.4 + 0.004 * Xs)
    gs, w = ns.spur_surface(Xs, Ys, hump, native, 150.0, 0.0, 0.0, 0.0, 40.9)
    body = np.hypot(Xs, Ys) <= ns.BODY
    check('spur (cut): the ground under the hut is its village\'s own (41.4, within 0.6 m of its floor), was 56',
          float(np.abs(gs[body] - 41.4).max()) < 0.1 and float(hump[body].min()) > 55.0)
    lobe = w > 0.999
    check('spur (cut): never dug under the hut\'s floor (the native lake bed beside it stays at the floor or ours)',
          float(gs[lobe].min()) >= 40.8 - 1e-6)
    gy_, gx_ = np.gradient(gs, 1.6)
    st_ = np.degrees(np.arctan(np.hypot(gx_, gy_)))
    check('spur (cut): its banks no steeper than 32 deg (a 14 m cut eased over 40 m)', float(st_.max()) <= 32.0)
    far = np.hypot(Xs - 75.0, Ys) > 75.0 + ns.SPUR_HALF + ns.SPUR_BLEND + 2.0
    far &= np.hypot(Xs, Ys) > ns.SPUR_AROUND + ns.SPUR_BLEND + 2.0
    check('spur: ours untouched past the lobe and its blend', np.allclose(gs[far], hump[far]))
    line = (np.abs(Ys) < 1.0) & (Xs > 0) & (Xs < 150)
    check('spur (cut): a lane of the village\'s ground from its own ground to the hut (41.4-42 along the line)',
          float(np.abs(gs[line] - native[line]).max()) < 0.05)
    low = 46.0 + 0.0 * Xs
    gr, _ = ns.spur_surface(Xs, Ys, low, 60.0 + 0.0 * Xs, 150.0, 0.0, 0.0, 0.0, 60.3)
    check('spur (raise, the R1 hut): our 46 m brought up to its village\'s 60 under it', float(np.abs(gr[body] - 60.0).max()) < 0.05)
    nan_g = hump.copy(); nan_g[:5] = np.nan
    gn, _ = ns.spur_surface(Xs, Ys, nan_g, native, 150.0, 0.0, 0.0, 0.0, 40.9)
    check('spur: no ground (no node) stays no ground', bool(np.isnan(gn[:5]).all()))
    # the neighbour guard (vc12 plan gate 11-29): a change may not move the ground under another settlement piece
    Xg, Yg = np.meshgrid(np.arange(0.0, 200.0, 1.6), np.arange(0.0, 200.0, 1.6))
    dg = np.where(np.hypot(Xg - 100, Yg - 100) < 30, 2.0, 0.0)
    G = ns.Guard([(100.0, 100.0, ns.GUARD_BIG), (120.0, 100.0, ns.GUARD_SMALL), (180.0, 180.0, ns.GUARD_BIG)],
                 ['the target', 'a barrel', 'a far house'])
    check('guard: a raise over a neighbour\'s barrel (20 m off) is blocked by it, not by the target itself',
          G.blocker(Xg, Yg, dg, 100.0, 100.0) == 'a barrel')
    G2 = ns.Guard([(100.0, 100.0, ns.GUARD_BIG), (180.0, 180.0, ns.GUARD_BIG)], ['the target', 'a far house'])
    check('guard: no piece in the moved ground, no blocker', G2.blocker(Xg, Yg, dg, 100.0, 100.0) is None)
    check('guard: a change under GUARD_TOL moves nothing', G.blocker(Xg, Yg, dg * 0.04, 100.0, 100.0) is None)
    dg2 = np.where(np.hypot(Xg - 100, Yg - 100) < 4, 2.0, 0.0)
    check('guard: a change inside the target\'s own free disc is its own', G.blocker(Xg, Yg, dg2, 100.0, 100.0) is None)
    check('guard: a big piece\'s ground reaches GUARD_BIG m round it',
          ns.Guard([(136.0, 100.0, ns.GUARD_BIG)], ['a house']).blocker(Xg, Yg, dg, 100.0, 100.0) == 'a house'
          and ns.Guard([(136.0, 100.0, ns.GUARD_SMALL)], ['a sack']).blocker(Xg, Yg, dg, 100.0, 100.0) is None)
    check('spur: a lift past SPUR_LIFT_MAX (16) is left, the steep cap 35 deg (vc12 run 2: 79 m walls at 73 deg)',
          ns.SPUR_LIFT_MAX == 16.0 and ns.SPUR_STEEP == 35.0 and abs(65.1) > ns.SPUR_LIFT_MAX)
    class _St:   # a settlement whose own scene is flat at 31.4 (map = scene + 100 m east, dz 0)
        dz = 0.0
        def to_scene(self, X, Y):
            return np.asarray(X) - 100.0, np.asarray(Y)
        def scene_height(self, SX, SY):
            return 31.4 + 0.0 * np.asarray(SX)
    pts_ = [(200.0, 50.0), (205.0, 50.0), (195.0, 50.0)]
    check('authored_float: a port house on a foundation, pivot 2.8 m over its own scene\'s ground (vc12 gate)',
          abs(ns.authored_float(_St(), pts_, 34.2) - 2.8) < 1e-6)
    check('authored_float: a house in its ground as authored is 0; no scene ground is None',
          ns.authored_float(_St(), pts_, 30.0) == 0.0 and ns.authored_float(object(), pts_, 30.0) is None)
    check('kinds: the backdrop\'s fake houses are FAKE (never seated)', bool(ns.FAKE.search('empire_house_fake_c')) and not ns.FAKE.search('hut_b_fishing'))
    # --native-seat-back (relay 11-30, D050): village_V1_1's hut_b_fishing, floor 60.3 on its scene's 60.0 ground, ours 46 (14 m in the sky)
    Xb, Yb = np.meshgrid(np.arange(-120.0, 120.0, 1.6), np.arange(-120.0, 120.0, 1.6))
    ours_b = 46.0 + 0.0 * Xb
    nat_b = np.where(np.hypot(Xb, Yb) <= ns.BODY, 60.0 + 0.05 * Xb, np.nan)
    nb, db = ns.back_surface(Xb, Yb, ours_b, nat_b, 0.0, 0.0, ns.BODY, 59.65, 46.0)
    bb = db <= ns.BODY
    check('back: under the hut its own scene\'s ground again (60 - 0.1, within 0.4 m), was 46',
          float(np.abs(nb[bb] - (nat_b[bb] - 0.1)).max()) < 0.4 and float(nb[bb].min()) > 59.0)
    sy_, sx_ = np.gradient(nb, 1.6)
    sl_b = np.degrees(np.arctan(np.hypot(sx_, sy_)))
    check('back: its skirt no steeper than BACK_GRADE (32) + the grid\'s 2 deg (S3 finds 45)', float(sl_b[db > ns.BODY + 1.6].max()) <= ns.BACK_GRADE + 2.0)
    run_b = ns.BODY + (math.pi / 2) * 13.65 / math.tan(math.radians(ns.BACK_GRADE)) + 2.0
    check('back: our ground untouched past its run (about 39 m for a 14 m lift)', np.allclose(nb[db > run_b], 46.0) and float(nb[db < run_b - 8].min()) > 46.5)
    check('back: raise only (a hill of ours higher than the skirt stays)',
          bool((ns.back_surface(Xb, Yb, ours_b + np.where(np.abs(Xb - 30) < 5, 20.0, 0.0), nat_b, 0.0, 0.0, ns.BODY, 59.65, 46.0)[0] >= ours_b - 1e-9).all()))
    Gz = ns.Guard([(20.0, 0.0, ns.GUARD_BIG), (-24.0, 0.0, ns.GUARD_BIG)], ['a hut beside it, floating at 58', 'a house on our ground at 46'], Z=[58.0, 46.0])
    check('back guard: a neighbour floating over the raise is no blocker; one on our ground the raise would bury is',
          ns.raise_blocker(Gz, Xb, Yb, nb, ours_b, 0.0, 0.0, ns.BODY + 1.0) == 'a house on our ground at 46'
          and ns.raise_blocker(ns.Guard([(20.0, 0.0, ns.GUARD_BIG)], ['f'], Z=[58.0]), Xb, Yb, nb, ours_b, 0.0, 0.0, ns.BODY + 1.0) is None)
    # vc12 plan: the D050 hut was held by log_bench_pine_d, a bench on its scene's ground lower than the hut's (the skirt over it)
    # the scene's ground: the hut's under it, falling 0.4 m/m past it (the bench's pivot on it, its disc's uphill side higher)
    nat_all = 60.0 + 0.05 * Xb - np.clip(np.hypot(Xb, Yb) - ns.BODY, 0.0, None) * 0.4
    nc = ns.back_cap(nb, ours_b, nat_all)
    Gb = ns.Guard([(ns.BODY + 8.0, 0.0, 1.0)], ['log_bench_pine_d'], Z=[float(60.0 + 0.05 * (ns.BODY + 8.0) - 8.0 * 0.4)])
    Gh = ns.Guard([(ns.BODY + 8.0, 0.0, 1.0)], ['a house on our ground'], Z=[46.0])
    check('back cap: the skirt never over its own scene\'s ground, so a bench on that ground is met, not buried',
          ns.raise_blocker(Gb, Xb, Yb, nb, ours_b, 0.0, 0.0, ns.BODY + 1.0) == 'log_bench_pine_d'
          and ns.raise_blocker(Gb, Xb, Yb, ns.back_judged(nc, ours_b, nat_all), ours_b, 0.0, 0.0, ns.BODY + 1.0) is None
          and ns.raise_blocker(Gh, Xb, Yb, ns.back_judged(nc + np.where(np.abs(Xb - ns.BODY - 8) < 2, 3.0, 0.0), ours_b, nat_all),
                               ours_b, 0.0, 0.0, ns.BODY + 1.0) == 'a house on our ground'
          and bool((nc <= np.maximum(ours_b, nat_all + ns.BACK_OVER) + 1e-9).all()) and bool((nc >= ours_b - 1e-9).all())
          and float(np.abs(nc[bb] - nb[bb]).max()) < 1e-9)
    # D050 re-proof 11-30: the coarse vertices were raised by the uncapped skirt (town_B1: a plank backed 0.1 m on the fine, the
    # coarse 4-7 m over the scene's ground at the walls 10-20 m below it). Coarse grid 12.7 m; the scene's ground falls 0.5 m/m past
    # the body to a wall foot; ours 2 m under the plank's scene ground everywhere.
    spc = 12.71875
    CXc, CYc = np.meshgrid(np.arange(-8, 9) * spc, np.arange(-8, 9) * spc)
    natc_all = 190.0 - np.clip(np.hypot(CXc, CYc) - ns.BACK_BODY_SMALL, 0.0, None) * 0.5
    Hc = np.minimum(188.0 + 0.0 * CXc, natc_all + 1.0)
    args_ = (CXc, CYc, Hc, natc_all, 0.0, 0.0, ns.BACK_BODY_SMALL, 189.9, 188.0, 190.0)
    free_ = ns.back_coarse(*args_)
    check('back coarse: held to its own scene\'s ground (+ BACK_OVER), raise only',
          bool((free_ <= np.maximum(Hc, natc_all + ns.BACK_OVER) + 1e-9).all()) and bool((free_ >= Hc - 1e-9).all()))
    # the fine rose 0.1 m (town_B1's plank): the vertex under it rose 1.9 m without the limit, 0.1 m with it
    Xf, Yf = np.meshgrid(np.arange(-60.0, 60.0, 1.6), np.arange(-60.0, 60.0, 1.6))
    dr_ = np.where(np.hypot(Xf, Yf) <= 3.0, 0.1, 0.0)
    lim_ = ns.fine_raise_near(CXc, CYc, Xf, Yf, dr_, spc)
    held_ = ns.back_coarse(*args_, lim_)
    o_ = (8, 8)
    check('back coarse: no vertex rises more than the fine did within a coarse cell (0.1 m, was 1.9 m); far vertices not at all',
          free_[o_] - Hc[o_] > 1.5 and abs((held_ - Hc)[o_] - 0.1) < 1e-6 and float((held_ - Hc).max()) <= 0.1 + 1e-9
          and float(lim_[0, 0]) == 0.0)
    check('back coarse: a 14 m fine raise (the D050 hut) leaves the coarse as the surface has it',
          np.allclose(ns.back_coarse(*args_, np.full(CXc.shape, 14.3)), free_))
    check('back kinds: buildings, structures and rocks; markers, banners, lights, fake houses never',
          ns.back_kind('hut_b_fishing hut_b') == 'building' and ns.back_kind('rock_cliff_a') == 'rock' and ns.back_kind('battania_castle_corner_c') == 'structure'
          and all(ns.back_kind(k) is None for k in ('sp_npc', 'banner_a', 'light_torch', 'empire_house_fake_c', 'market_apple_crate')))
finally:
    pass

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
