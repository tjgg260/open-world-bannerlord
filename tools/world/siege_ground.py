"""The world's coarse terrain pinned to each walled settlement's own ground where siege engines and ladders meet it.

Inside a settlement's own ground every 12.7 m terrain vertex is the scene's ground + its level offset (a 3 x 3 median,
settlements.apply_terrain), but between vertices the bilinear surface cannot hold a wall-foot slope or a bridge
abutment: at Epicrotea (build 29, the user's siege) the ground at the stone bridge's ends lay 0.6-0.8 m below native's
and the ram stuck on the step; two ladder feet stood 1.1-1.7 m higher over our ground than natively.

Here, for every town and castle, the points that matter:
  * its siege-engine paths (the paths its siege-variant spawners name: rams, towers), sampled every 2 m where the
    path runs on the scene's ground (no more than PATH_ON_GROUND m above it: bridge spans are left alone);
  * its ladders' feet (the two lowest corners of each ladder's climb face: the OnWallNavMeshId faces);
and the vertices of the terrain cells they fall in are solved (least squares, ridge-regularised) so the bilinear
terrain there equals the scene's own ground + level offset. Nothing beyond those cells changes. The points of a scene
are a build-cache product (they need its xscene and navmesh).
"""
import math
import os
import re
import xml.etree.ElementTree as ET

import numpy as np

PATH_ON_GROUND = 1.5   # m: a path sample this far above the scene's ground or less runs on it
SAMPLE = 2.0           # m between path samples
RIDGE = 0.2            # regularisation (vertex change per metre of miss): 0.2 fits Epicrotea's bridge ends and ladder feet within
#                        0.23 m with vertex changes <= 2.6 m (0.05 fitted 0.4 m with 4.7 m spikes; 0.5 left 0.64 m)
MAX_MISS = 3.5         # m: a point the world misses by more is not on this scene's ground any more (the blend ring at its
#                        own ground's edge, a neighbour's ground): left out (town_K3's path end, 9.3 m: a 13.8 m vertex spike)
MAX_CHANGE = 4.0       # m: the most a vertex is moved
NAV_VARS = re.compile(r'navmesh|navigationmesh', re.I)


def scene_points(t, scene_obj_dirs):
    """(paths [[(x, y, z) scene coords]], ladder feet [(x, y, z)]) of a town's or castle's siege variant within its own
    ground (and siege_layer's 60 m margin)."""
    import bake_entities as be
    import settlements as stl
    bits, roots = be.scene_roots(t.scene, scene_obj_dirs)
    siege = stl.variant_filter(bits, stl.variant_for(t.id, 'siege')) if bits else (lambda m: True)   # (its own wall level)
    xp = be._xscene(t.scene, scene_obj_dirs)
    xs = open(xp, encoding='utf-8').read() if xp else ''
    paths = {m.group(1): m.group(0) for m in re.finditer(r'<path name="([^"]+)".*?</path>', xs, re.S)}
    reach = float(getattr(t, 'outer', t.radius)) + 60.0
    used, ladder_ids = [], set()
    for text in roots:
        if '<script' not in text:
            continue
        e = ET.fromstring(text)
        if not siege(be._mask(e, bits)):
            continue
        x, y, _, _ = be._pos(e)
        if math.hypot(x - t.center[0], y - t.center[1]) > reach:
            continue
        for sc in e.iter('script'):
            engine = (sc.get('name') or '').endswith('Spawner')   # rams, towers, ladders (not sound or barrier paths)
            for v in sc.iter('variable'):
                val = v.get('value', '')
                if engine and val in paths and val not in used:
                    used.append(val)
                elif v.get('name') == 'OnWallNavMeshId' and val.lstrip('-').isdigit():
                    ladder_ids.add(int(val))
    out_paths = []
    for name in used:
        pts = [tuple(float(c) for c in m.group(1).split(',')) for m in re.finditer(r'<point position="([^"]+)"', paths[name])]
        if len(pts) >= 2:
            out_paths.append(pts)
    feet = []
    nav = t.nav
    if ladder_ids and nav is not None:
        for f in nav.faces:
            if f['ints'][2] in ladder_ids and len(f['verts']) == 4:
                c = sorted((nav.vertices[i] for i in f['verts']), key=lambda p: p[2])[:2]
                feet += [tuple(map(float, p)) for p in c]
    return out_paths, feet


def samples(t, paths, feet):
    """(x, y) world points and the scene's ground + level offset there, for the pin."""
    pts = []
    for P in paths:
        for a, b in zip(P, P[1:]):
            n = max(1, int(math.dist(a[:2], b[:2]) / SAMPLE))
            for k in range(n):
                s = k / n
                pts.append(tuple(a[i] + (b[i] - a[i]) * s for i in range(3)) + (True,))
        pts.append(tuple(P[-1]) + (True,))
    pts += [tuple(p) + (False,) for p in feet]
    if not pts:
        return np.zeros((0, 2)), np.zeros(0)
    a = np.array([p[:3] for p in pts], dtype=np.float64)
    on_path = np.array([p[3] for p in pts])
    g = np.asarray(t.scene_height(a[:, 0], a[:, 1]), dtype=np.float64)
    d = np.hypot(a[:, 0] - t.center[0], a[:, 1] - t.center[1])
    keep = (d <= t.outer_at_scene(a[:, 0], a[:, 1])) & (~on_path | (a[:, 2] - g <= PATH_ON_GROUND))
    wx, wy = t.to_world(a[keep, 0], a[keep, 1])
    return np.stack([np.asarray(wx), np.asarray(wy)], -1), g[keep] + float(t.dz)


def pin(H, sp, cx0, cy0, xy, target):
    """Solves the vertices of the cells the points fall in so the bilinear H there equals target (points missed by more
    than MAX_MISS left out, vertex changes capped at MAX_CHANGE). In place; returns (points used, vertices changed,
    largest miss before, after, largest vertex change)."""
    if not len(xy):
        return 0, 0, 0.0, 0.0, 0.0
    fx, fy = (xy[:, 0] - cx0) / sp, (xy[:, 1] - cy0) / sp
    j0 = np.clip(np.floor(fx).astype(int), 0, H.shape[1] - 2); i0 = np.clip(np.floor(fy).astype(int), 0, H.shape[0] - 2)
    tx, ty = fx - j0, fy - i0
    corners = [(i0, j0, (1 - tx) * (1 - ty)), (i0, j0 + 1, tx * (1 - ty)), (i0 + 1, j0, (1 - tx) * ty), (i0 + 1, j0 + 1, tx * ty)]
    keys = sorted({(int(i), int(j)) for ii, jj, _ in corners for i, j in zip(ii, jj)})
    col = {k: n for n, k in enumerate(keys)}
    A = np.zeros((len(xy), len(keys)))
    for ii, jj, w in corners:
        for r, (i, j, ww) in enumerate(zip(ii, jj, w)):
            A[r, col[(int(i), int(j))]] += ww
    hv = np.array([H[i, j] for i, j in keys], dtype=np.float64)
    miss = A @ hv - target
    ok = np.abs(miss) <= MAX_MISS
    if not ok.all():
        A, target, miss = A[ok], target[ok], miss[ok]
        used = A.any(axis=0)
        A, hv, keys = A[:, used], hv[used], [k for k, u in zip(keys, used) if u]
        if not len(target):
            return 0, 0, 0.0, 0.0, 0.0
    lhs = np.vstack([A, RIDGE * np.eye(len(keys))])
    rhs = np.concatenate([-miss, np.zeros(len(keys))])
    delta = np.clip(np.linalg.lstsq(lhs, rhs, rcond=None)[0], -MAX_CHANGE, MAX_CHANGE)
    for (i, j), dv in zip(keys, delta):
        H[i, j] += dv
    after = A @ (hv + delta) - target
    return len(target), len(keys), float(np.abs(miss).max()), float(np.abs(after).max()), float(np.abs(delta).max())


def apply(H, sp, cx0, cy0, towns, scene_obj_dirs, log=print):
    """Pins the terrain at every town's and castle's siege paths and ladder feet."""
    import build_cache
    import settlements as stl
    stage = build_cache.Stage('siege_points', build_cache.digest(
        build_cache.code_of('siege_ground.py', fn=(stl.variant_filter, stl._scene_nav)), stl.SIEGE_VARIANT, stl.MODES))
    tot = [0, 0, 0.0, 0.0, 0.0]
    worst = []
    for t in towns:
        if t.kind not in ('town', 'castle'):
            continue
        key = stage.key(t.scene, stl.variant_for(t.id, 'siege'), t.scene_stamp, t.center, float(t.radius), float(getattr(t, 'outer', t.radius)))
        got = stage.get(key)
        if got is None:
            got = scene_points(t, scene_obj_dirs)
            stage.put(key, got, label=t.id)
        xy, target = samples(t, *got)
        n, nv, before, after, dmax = pin(H, sp, cx0, cy0, xy, target)
        tot[0] += n; tot[1] += nv
        tot[2] = max(tot[2], before); tot[3] = max(tot[3], after); tot[4] = max(tot[4], dmax)
        if n:
            worst.append((before, t.id, after))
    stage.report(log)
    worst.sort(reverse=True)
    log(f'siege ground: {tot[0]} points (siege paths on the ground, ladder feet) pinned to their scenes\' ground over {tot[1]} '
        f'terrain vertices; largest miss {tot[2]:.2f} m -> {tot[3]:.2f} m, largest vertex change {tot[4]:.2f} m; worst before: ' +
        ', '.join(f'{sid} {b:.2f}->{a:.2f}' for b, sid, a in worst[:8]))
