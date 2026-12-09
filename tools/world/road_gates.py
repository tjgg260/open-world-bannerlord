"""--road-gate-join (S5 2026-11-29, roadmap/S5_ROADS_TO_GATES.md; default off): our roads run to each settlement's gate by its own
native way, and join that way without a seam; nothing of ours is laid on a settlement's own ground.

vc11 (built with --road-through-settlements): the router ends a settlement's road END_OUT m past its footprint toward the gate and
the network then skirts the settlement just outside its own ground, so no road turns in (Sargot's passes ~100 m outside its gate);
inside a window our road slot is 0 because 4g lays the native ground through its own textures. The native scenes carry their own
ways from the gate out (castle_V1's `road` layer west from its gate, village_V1_1's `pathway`s, Sargot's `dirt`). So:
- exits(): where a settlement's own native ways (layers named as ways, not by physics material: 'path' also marks fields) cross
  the edge of its own ground, with their outward heading and width; the ones whose way connects to the gate are 'main';
- joins(): for each settlement, a painted way from each chosen exit out along the native way's heading through the blend ring
  and on to the nearest road of ours (paint only: the painter's road list, nothing else of the network sees it), at that road's
  tier and kind, so 4f paints it, 4g fades the native way over it across the ring, and the relay (with GATE_JOIN) lays ours again
  only where T > 0 -- the ring and beyond -- weighted by the ring (relay_weight) so the hand-over to the native way has no seam.
Pure: numpy only (the caller reads the scene ground). Tests: road_gates_test.py."""
import math
import re

import numpy as np

WAY_NAME = re.compile(r'road|path|street|pav|cobble|dirt|trail|track', re.I)
WAY_MIN = 0.4          # native way weight that counts as a way
EDGE_IN = 6.0          # m inside the own ground's edge where the exits are read
MIN_WIDTH = 2.5        # m: an arc narrower than this is a stray texel, not a way
MAX_JOINS = 2          # per settlement: the main exits nearest our network
JOIN_REACH = 450.0     # m from an exit to the road it joins, at most
NEAR_OURS = 20.0       # m: an exit with a road of ours this close needs no join
RING_FADE = 0.05       # the relay's weight eases in over T 0..RING_FADE (the native way's weight is 1 - T there); 0.3 left
#                        a village's 15-20 m join faint (its gate sits 9-12 m inside the edge) and dimmed roads vc11 relayed at full


def way_layers(layers):
    """Indices of a scene's ground layers that are ways, by the layer's own name or its texture's name."""
    return [i for i, L in enumerate(layers) if WAY_NAME.search(L.get('name', '')) or WAY_NAME.search(L.get('tex', ''))]


def way_weight(weights, idx):
    """The ways' weight [y, x] (scene grid), 0..1."""
    if not idx:
        return None
    return np.clip(sum(np.asarray(weights[i], np.float32) for i in idx), 0.0, 1.0)


def _at(W, sp, x, y):
    j, i = int(round(x / sp)), int(round(y / sp))
    if 0 <= i < W.shape[0] and 0 <= j < W.shape[1]:
        return float(W[i, j])
    return 0.0


def connected_to(W, sp, x, y, thr=WAY_MIN * 0.75, reach=40.0):
    """The way texels connected to (x, y) (within reach m of it, the nearest way texel), as a bool mask; None when none near."""
    from collections import deque
    m = W >= thr
    r = int(math.ceil(reach / sp))
    i0, j0 = int(round(y / sp)), int(round(x / sp))
    a0, a1, b0, b1 = max(0, i0 - r), min(W.shape[0], i0 + r + 1), max(0, j0 - r), min(W.shape[1], j0 + r + 1)
    ii, jj = np.nonzero(m[a0:a1, b0:b1])
    if not len(ii):
        return None
    k = int(np.argmin((ii + a0 - i0) ** 2 + (jj + b0 - j0) ** 2))
    seed = (int(ii[k] + a0), int(jj[k] + b0))
    out = np.zeros(m.shape, bool)
    out[seed] = True
    q = deque([seed])
    ny, nx = m.shape
    while q:                                   # (8-connected, over the way texels only)
        i, j = q.popleft()
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                a, b = i + di, j + dj
                if 0 <= a < ny and 0 <= b < nx and m[a, b] and not out[a, b]:
                    out[a, b] = True
                    q.append((a, b))
    return out


def exits(W, sp, center, outer_at, gate=None, step_deg=1.0):
    """Where the ways cross the own ground's edge: [dict(x, y (scene, on the edge), heading (radians, outward along the way),
    width m, main (its way reaches the gate))], widest first. outer_at(theta) -> the own ground's reach on that bearing."""
    cx, cy = center
    th = np.radians(np.arange(0.0, 360.0, step_deg))
    on = np.zeros(len(th), bool)
    R = np.array([float(outer_at(t)) for t in th])
    for k, t in enumerate(th):
        on[k] = any(_at(W, sp, cx + (R[k] - EDGE_IN + d) * math.cos(t), cy + (R[k] - EDGE_IN + d) * math.sin(t)) >= WAY_MIN
                    for d in (-2.0, 0.0, 2.0))
    if on.all() or not on.any():
        return []
    # arcs, starting after a gap so none wraps
    k0 = int(np.argmin(on))
    order = [(k0 + i) % len(th) for i in range(len(th))]
    arcs, cur = [], []
    for k in order:
        if on[k]:
            cur.append(k)
        elif cur:
            arcs.append(cur); cur = []
    if cur:
        arcs.append(cur)
    comp = connected_to(W, sp, *gate) if gate is not None else None
    out = []
    for a in arcs:
        tm = th[a[len(a) // 2]]
        Rm = R[a[len(a) // 2]]
        width = len(a) * math.radians(step_deg) * Rm
        if width < MIN_WIDTH:
            continue
        ex, ey = cx + Rm * math.cos(tm), cy + Rm * math.sin(tm)
        # the way's heading at the edge: the weighted centroid of its texels just outside vs just inside, along its own line
        pts_in, pts_out = [], []
        for d, bag in ((-18.0, pts_in), (18.0, pts_out)):
            for dt in np.radians(np.arange(-12.0, 12.1, 1.0)):
                x, y = cx + (Rm + d) * math.cos(tm + dt), cy + (Rm + d) * math.sin(tm + dt)
                w = _at(W, sp, x, y)
                if w >= WAY_MIN * 0.75:
                    bag.append((x, y, w))
        if pts_in and pts_out:
            pi_ = np.average(np.array(pts_in)[:, :2], axis=0, weights=np.array(pts_in)[:, 2])
            po_ = np.average(np.array(pts_out)[:, :2], axis=0, weights=np.array(pts_out)[:, 2])
            hd = math.atan2(po_[1] - pi_[1], po_[0] - pi_[0])
            if math.cos(hd - tm) < 0.2:          # (a way along the edge, not out of it: take the radial)
                hd = tm
        else:
            hd = tm
        main = False
        if comp is not None:
            ii, jj = int(round((cy + (Rm - EDGE_IN) * math.sin(tm)) / sp)), int(round((cx + (Rm - EDGE_IN) * math.cos(tm)) / sp))
            r_ = 2
            sub = comp[max(0, ii - r_):ii + r_ + 1, max(0, jj - r_):jj + r_ + 1]
            main = bool(sub.any())
        out.append(dict(x=ex, y=ey, heading=hd, width=min(width, 12.0), main=main, bearing=tm))
    out.sort(key=lambda e: -e['width'])
    return out


def gate_side_exit(center, outer_at, gate_bearing):
    """No native way crosses the own ground's edge (or none is named as one): the edge point on the gate's bearing, heading out
    radially -- our road comes to the gate's side; main False (G1 names it)."""
    R = float(outer_at(gate_bearing))
    return dict(x=center[0] + R * math.cos(gate_bearing), y=center[1] + R * math.sin(gate_bearing), heading=gate_bearing, width=4.0,
                main=False, bearing=gate_bearing, gate_side=True)


def choose(exs, gate_bearing):
    """The exits to join: the main ones (their way reaches the gate), else the one nearest the gate's bearing."""
    m = [e for e in exs if e['main']]
    if m:
        return m
    if not exs:
        return []
    return [min(exs, key=lambda e: abs(math.atan2(math.sin(e['bearing'] - gate_bearing), math.cos(e['bearing'] - gate_bearing))))]


AHEAD_COS = 0.2        # a join's road point lies ahead of the way's heading (cos of the angle over this), when one is in reach
SECOND_MAX = 150.0     # m: a second join only when this short
SECOND_APART = 30.0    # deg: and its exit this far round the edge from the first's
JOIN_MIN_TIER = 2      # a join is at least a T2 road (kind 'road'), whatever it meets: the gate's approach


def nearest_road(roads, x, y, keep_out=None, heading=None):
    """(distance, road index, point index) of the nearest road vertex to (x, y); keep_out(x, y) -> True skips a vertex; heading
    (radians): only vertices ahead of it (AHEAD_COS), else none."""
    best = (1e18, None, None)
    for k, r in enumerate(roads):
        p = r['pts']
        d = np.hypot(p[:, 0] - x, p[:, 1] - y)
        if heading is not None:
            c = ((p[:, 0] - x) * math.cos(heading) + (p[:, 1] - y) * math.sin(heading)) / np.maximum(d, 1e-6)
            d = np.where(c > AHEAD_COS, d, 1e18)
        if keep_out is not None:
            ok = np.array([not keep_out(px, py) for px, py in p])
            if not ok.any():
                continue
            d = np.where(ok, d, 1e18)
        j = int(np.argmin(d))
        if d[j] < best[0]:
            best = (float(d[j]), k, j)
    return best


def joins(exits_world, roads, ring, inside=None, max_joins=MAX_JOINS):
    """Painted ways from exits (world frame: dict(x, y, heading, width, main, sid)) to our nearest road: [road dicts] for the
    painter's list (pts (n, 2) map metres, tier, surface, kind, gate_join=sid). ring: metres the native way is followed outward
    before turning to the road (the settlement's blend ring). inside(x, y) -> True on a settlement's own ground (no vertex of
    ours there is a target). One settlement's exits come as one list; the max_joins nearest our network are joined."""
    cand = []
    for e in exits_world:
        if nearest_road(roads, e['x'], e['y'], inside)[0] <= NEAR_OURS:
            continue                                # (a road of ours already meets this exit)
        d, k, j = nearest_road(roads, e['x'], e['y'], inside, heading=e['heading'])
        if k is None or d > JOIN_REACH:
            d, k, j = nearest_road(roads, e['x'], e['y'], inside)
        if k is None or d > JOIN_REACH:
            continue
        cand.append((d, e, k, j))
    cand.sort(key=lambda c: c[0])
    out, chosen = [], []
    for d, e, k, j in cand:
        if len(chosen) >= max_joins:
            break
        if chosen:
            b0 = chosen[0].get('bearing', math.atan2(chosen[0]['y'], chosen[0]['x']))
            b1 = e.get('bearing', math.atan2(e['y'], e['x']))
            if d > SECOND_MAX or abs(math.degrees(math.atan2(math.sin(b1 - b0), math.cos(b1 - b0)))) < SECOND_APART:
                continue
        chosen.append(e)
        r = roads[k]
        tx, ty = float(r['pts'][j, 0]), float(r['pts'][j, 1])
        run = min(ring, 0.6 * d)
        ax, ay = e['x'] + run * math.cos(e['heading']), e['y'] + run * math.sin(e['heading'])
        # a gentle curve from the way's line to the road: a quadratic through the far end of the run
        pts = [(e['x'] - 3.0 * math.cos(e['heading']), e['y'] - 3.0 * math.sin(e['heading'])), (e['x'], e['y'])]
        n = max(3, int(math.hypot(tx - e['x'], ty - e['y']) / 8.0))
        for s in np.linspace(0.0, 1.0, n)[1:]:
            bx = (1 - s) ** 2 * e['x'] + 2 * (1 - s) * s * ax + s * s * tx
            by = (1 - s) ** 2 * e['y'] + 2 * (1 - s) * s * ay + s * s * ty
            pts.append((bx, by))
        # (a gate's approach carries all of its settlement's traffic: at least a road, whatever it meets -- a track's 2.6 m light
        # stroke read 0.0-0.8 under the 3.18 m texels of a level-9 node, G1's two fails on the vc11 plan, 11-29)
        tier_ = min(int(r.get('tier', 2)), JOIN_MIN_TIER)
        kind_ = r.get('kind') if r.get('kind') in ('highway', 'road') else 'road'
        out.append(dict(pts=np.asarray(pts, np.float64), tier=tier_, surface=r.get('surface', 'road'),
                        kind=kind_, gate_join=e.get('sid', ''), main=e['main'], dist=round(d, 1)))
    return out


def relay_weight(T):
    """--road-gate-join: the relay's weight by the window's blend T (0 on the settlement's own ground, 1 past its ring): nothing
    on its own ground, full from RING_FADE on, a smooth ease between (the native way there weighs 1 - T)."""
    s = np.clip(np.asarray(T, np.float32) / RING_FADE, 0.0, 1.0)
    return np.where(np.asarray(T) > 0.0, s * s * (3 - 2 * s), 0.0).astype(np.float32)
