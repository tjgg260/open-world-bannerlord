"""Bridges where the roads cross the carved rivers (ROADS_DESIGN.md R4 / RIVERS_DESIGN V5, first version).

The roads are routed before the rivers are carved, and every crossing of a river channel is a causeway ford unless it
becomes a bridge here: a crossing within SITE_REACH m of one of the campaign's native bridge sites (the roads route
through them). At a bridge the channel is carved under the road too, and native bridge pieces span it:
- stone_bridge_wide spans (T1, T2 and long T3 crossings): the arched span with its piers, repeated along the span and
  stretched to fit it (stone_bridge_wide_extension is only the flat approach slab: z +-0.04 m in the meshdump);
- bd_village_bridge (T3 tracks, when one piece spans the crossing).
The deck lies at the higher bank's road height; the lower bank's approach is raised to it as an embankment ramp
(ramps(): RAMP_GRADE along the road, the crest RAMP_HALF m to each side, sides falling 1 in RAMP_SIDE). Each piece is
scaled vertically so its piers reach the new bed. The grid navmesh carries the deck at that height (build_native_scene.py,
the navmesh step). No bridge inside a settlement's own ground (choose(lock)): the channel is never carved there.

Piece sizes come from the meshes themselves: support_meshes/<meta mesh>.tsv, written by the in-game meshdump mode
(MeshExport.cs). Without a dump, a bridge kind is not used.
"""
import collections
import math
import os

import numpy as np

SITE_REACH = 300.0
TIMBER_CHAIN = 60.0  # m: --bridges-every's longest timber bridge (42 m lost both candidates on the whole map: build 59's T2 stood at about 42.4 m)
RAMP_GRADE = 0.08     # an approach ramp's slope along the road (1 in 12.5)
RAMP_HALF = 4.0       # m: the ramp's crest each side of the road centreline
RAMP_SIDE = 1.5       # the embankment's sides: 1 m down per RAMP_SIDE m out
RAMP_MAX = 150.0      # m of ramp at most
BANK = 8.0            # m of deck beyond the channel on each side
PARAPET = 1.0         # m from a piece's top to its deck
# Meta meshes (and their physics bodies bo_<mesh>): the repeatable stone span, and the timber village bridge.
KINDS = {'stone': 'stone_bridge_wide', 'timber': 'bd_village_bridge'}
# Deck height above a piece's pivot where the native scenes show it: empire_town_g (town_EN1) sets stone_bridge_wide at
# z -2.256 and its extension and end slabs at the deck, z 4.49. Kinds not listed: PARAPET below the mesh top.
DECK = {'stone': 6.745}
# --long-bridges (s5_long_bridges_design.md; the user, 2026-11-01: "lowered masts should be the approach - you don't want giant
# arches. I want the most realistic"): over navigable water (the battle-width channels, 172-372 m) every road crossing is a bridge,
# no ford -- stone on T1 / T2, a timber trestle on T3 -- with its deck at least DECK_CLEAR over the water (stone_bridge_wide's
# crown is 1.85 m under its deck, its springing about 3.3 m: 5.1 / 3.7 m over the water for hulls with masts lowered; the
# hulls' freeboard isn't dumped yet), its pieces at their native length (an arcade, one arch per about 11 m, as Old London
# Bridge's 19 on 270 m) and the one over the middle of the water NAV_ARCH times as long: the navigation arch, 18 m clear.
LONG = [False]
DECK_CLEAR = 7.0
NAV_ARCH = 2.0


# --long-bridges, square crossings (the coordinator, 2026-11-03: real bridges crossed square): roads.build turns a road square
# to a navigable channel over its span before laying it. At battle width a road meeting the water at a shallow angle spanned up
# to 887 m (22 crossings, whole map: 256 / 337 / 506 m p10 / 50 / 90). Each end of the span lies SQUARE_BANK m beyond the
# channel on the river's normal through the centreline point the road crossed nearest; the road leaves its line SQUARE_OUT m
# off the channel on each side and runs to the span's end on a cubic curve arriving square.
SQUARE_BANK = BANK
SQUARE_OUT = 40.0     # m off the channel at least where the road leaves its own line (its curve stays outside the channel)
SQUARE_SHIFT = 1.5    # ... and this times its distance to the side of the square line (an S as long as it is wide)
SQUARE_OUT_MAX = 250.0
SQUARE_SKEW = 20.0    # deg: a crossing nearer square than this keeps its line (its span at most 6 % longer)


def _bezier(p0, d0, p1, d1, n):
    t = np.linspace(0.0, 1.0, n)[:, None]
    c0, c1 = p0 + d0, p1 - d1
    return (1 - t) ** 3 * p0 + 3 * (1 - t) ** 2 * t * c0 + 3 * (1 - t) * t ** 2 * c1 + t ** 3 * p1


def _grade(H, sp, pts, sea):
    """(steepest grade over 20 m along pts on H, smoothed over 40 m; whether any point lies under sea + 0.5)."""
    n0, n1 = H.shape
    j = np.clip(pts[:, 0] / sp, 0, n1 - 1.001); i = np.clip(pts[:, 1] / sp, 0, n0 - 1.001)
    j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
    z = (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
    wet = bool((z < sea + 0.5).any())
    if len(z) < 16:
        return 0.0, wet
    z = np.convolve(np.pad(z, 5, mode='edge'), np.ones(11) / 11, mode='valid')
    return float(np.abs(z[5:] - z[:-5]).max() / 20.0), wet


def square_roads(segments, lines, sp, shape, origin=(0.0, 0.0), lock=None, log=print, H=None, sea=None, gmax=None):
    """--long-bridges: each road run across a navigable channel (lines after rivers.plan, world coords; segments' pts in scene
    coords on the H grid, shape) turned square to the channel: [pts] replaced in place, 4 m apart. A run that leaves on the
    side it entered (a road along a bend), one nearer square than SQUARE_SKEW, one with no room for its curves before its
    segment's ends, one whose new line touches `lock` (the settlements' own ground) and, with H (the ground before the roads
    are laid) and sea, one whose curves dip under sea + 0.5 or climb steeper than both its old line and gmax[tier] x 1.25 (the
    road was routed over the ground; the curves are not) keep their line. Returns the number squared."""
    import rivers
    n0, n1 = shape
    # The navigable centreline points on the grid: for each vertex the nearest such point within its half width.
    P, Tn, Hw = [], [], []
    for ln in lines:
        if 'nav' not in ln:
            continue
        pts = np.asarray(ln['pts'], np.float64) - origin
        wbt = ln.get('wbt')
        for k in np.nonzero(ln['nav'])[0]:
            a, b = pts[max(0, k - 2)], pts[min(len(pts) - 1, k + 2)]
            d = b - a
            L = float(np.hypot(*d))
            if L < 1e-6:
                continue
            P.append(pts[k]); Tn.append(d / L)
            Hw.append(rivers.channel_width(ln['w'][k], True, None if wbt is None else wbt[k]) / 2)
    if not P:
        log('square crossings: no navigable channel')
        return 0
    P, Tn, Hw = np.array(P), np.array(Tn), np.array(Hw)
    near = np.full(shape, -1, np.int32)
    best = np.full(shape, np.inf, np.float32)
    for q in range(len(P)):
        r = int(Hw[q] / sp) + 1
        i, j = int(round(P[q, 1] / sp)), int(round(P[q, 0] / sp))
        i0, i1, j0, j1 = max(0, i - r), min(n0, i + r + 1), max(0, j - r), min(n1, j + r + 1)
        if i0 >= i1 or j0 >= j1:
            continue
        ii, jj = np.mgrid[i0:i1, j0:j1]
        d = np.hypot(jj * sp - P[q, 0], ii * sp - P[q, 1])
        sub, sb = near[i0:i1, j0:j1], best[i0:i1, j0:j1]
        w = (d <= Hw[q]) & (d < sb)
        sub[w] = q
        sb[w] = d[w]

    def edge_dist(p):
        """m from p to the channel's edge (negative inside), by the nearest centreline point."""
        dd = np.hypot(*(P - p).T) - Hw
        return float(dd.min())

    done, kept = 0, collections.Counter()
    for s in segments:
        p = np.asarray(s['pts'], np.float64)
        if len(p) < 3:
            continue
        ii = np.clip(np.round(p[:, 1] / sp).astype(int), 0, n0 - 1)
        jj = np.clip(np.round(p[:, 0] / sp).astype(int), 0, n1 - 1)
        q_at = near[ii, jj]
        runs, k = [], 0
        while k < len(p):
            if q_at[k] < 0:
                k += 1
                continue
            k1 = k
            while k1 + 1 < len(p) and q_at[k1 + 1] >= 0:
                k1 += 1
            runs.append((k, k1))
            k = k1 + 1
        if not runs:
            continue
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
        out, last = [], 0
        for k, k1 in runs:
            if k < last:
                continue
            # The centreline point the road passes nearest, its normal, and the road's sides of it at the run's ends.
            dc = best[ii[k:k1 + 1], jj[k:k1 + 1]]
            q = int(q_at[k + int(np.argmin(dc))])
            C, t, h = P[q], Tn[q], Hw[q]
            nrm = np.array([-t[1], t[0]])
            pa, pb = p[max(0, k - 1)], p[min(len(p) - 1, k1 + 1)]
            sa, sb_ = float(np.dot(pa - C, nrm)), float(np.dot(pb - C, nrm))
            if sa * sb_ >= 0:
                kept['same side'] += 1
                continue
            along = np.dot(p[k:k1 + 1] - C, t)
            if float(np.ptp(along)) < math.tan(math.radians(SQUARE_SKEW)) * 2 * h:
                kept['already square'] += 1
                continue
            sg = 1.0 if sa < 0 else -1.0          # the road enters on the -sg x nrm side
            E1, E2 = C - sg * nrm * (h + SQUARE_BANK), C + sg * nrm * (h + SQUARE_BANK)
            # Where the road leaves its line: walking out from the run along the road, until it is SQUARE_OUT m off the channel
            # and as far off it as it lies to the side of the square line (an S as long as its shift), at most SQUARE_OUT_MAX.
            def far(x):
                return edge_dist(x) >= min(SQUARE_OUT_MAX, max(SQUARE_OUT, SQUARE_SHIFT * abs(float(np.dot(x - C, t)))))
            ka = k
            while ka > last and not far(p[ka]):
                ka -= 1
            kb = k1
            while kb < len(p) - 1 and not far(p[kb]):
                kb += 1
            if edge_dist(p[ka]) < SQUARE_OUT * 0.5 or edge_dist(p[kb]) < SQUARE_OUT * 0.5:
                kept['no room'] += 1
                continue
            new = []
            for (P0, k0, E, inward) in ((p[ka], ka, E1, 1.0), (p[kb], kb, E2, -1.0)):
                d0 = p[min(len(p) - 1, k0 + 1)] - p[max(0, k0 - 1)]
                d0 = d0 / (float(np.hypot(*d0)) or 1.0) * inward          # along the road, towards the river
                gap = float(np.hypot(*(E - P0)))
                # Control lengths keep the curve's hull off the channel: the road's tangent approaches the water at
                # angle th, so L0 x sin(th) < the clearance at P0.
                th = abs(float(np.dot(d0, nrm)))
                L0 = min(gap / 2.5, 0.8 * edge_dist(P0) / max(th, 0.1))
                L1 = gap / 2.5          # (its control point lies further off the channel, square to it)
                cv = _bezier(P0, d0 * L0, E, sg * nrm * L1 * inward, max(4, int(gap / 2.0)))
                new.append(cv if inward > 0 else cv[::-1])
            span = np.linspace(E1, E2, max(2, int(np.hypot(*(E2 - E1)) / 4.0) + 1))
            seg_pts = np.vstack([new[0], span[1:-1], new[1]])
            if lock is not None:
                si = np.clip(np.round(seg_pts[:, 1] / sp).astype(int), 0, n0 - 1)
                sj = np.clip(np.round(seg_pts[:, 0] / sp).astype(int), 0, n1 - 1)
                if lock[si, sj].any():
                    kept['settlement ground'] += 1
                    continue
            if H is not None and sea is not None:
                gn = [_grade(H, sp, cv_, sea) for cv_ in new]
                go = max(_grade(H, sp, p[max(0, ka - 2):k + 1], sea)[0], _grade(H, sp, p[k1:kb + 3], sea)[0])
                if any(w_ for _, w_ in gn):
                    kept['water on a curve'] += 1
                    continue
                if max(g_ for g_, _ in gn) > max(go, (gmax or {}).get(s['tier'], 0.1)) * 1.25:
                    kept['too steep'] += 1
                    continue
            out.append((ka, kb, seg_pts, (E1 + E2) / 2, float(cum[kb] - cum[ka]), float(np.hypot(*(E2 - E1)))))
            last = kb + 1
        if not out:
            continue
        parts, at = [], 0
        for ka, kb, seg_pts, _, _, _ in out:
            parts += [p[at:ka], seg_pts]
            at = kb + 1
        parts.append(p[at:])
        q = np.vstack([x for x in parts if len(x)])
        sd = np.hypot(*np.diff(q, axis=0).T)
        q = q[np.concatenate([[True], sd > 1e-6])]
        cs = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
        ss = np.linspace(0.0, cs[-1], max(2, int(round(cs[-1] / 4.0)) + 1))
        s['pts'] = np.column_stack([np.interp(ss, cs, q[:, 0]), np.interp(ss, cs, q[:, 1])])
        done += len(out)
        for _, _, _, mid, was, sq in out:
            log(f'square crossings: ({mid[0] + origin[0]:.0f},{mid[1] + origin[1]:.0f}) T{s["tier"]}: {was:.0f} m of road replaced, span {sq:.0f} m')
    log(f'square crossings: {done} road runs over navigable channels turned square'
        + (' (kept their line: ' + ', '.join(f'{v} {k_}' for k_, v in sorted(kept.items())) + ')' if kept else ''))
    return done


def piece_dims(module_dir):
    """{kind: dict(length, width, zmin, zmax, long_axis 0 = x / 1 = y)} for the dumped bridge meshes."""
    out = {}
    for kind, mesh in KINDS.items():
        p = os.path.join(module_dir, 'support_meshes', mesh + '.tsv')
        if not os.path.exists(p) or os.path.getsize(p) == 0:
            continue
        v = np.loadtxt(p, dtype=np.float64, ndmin=2)
        lo, hi = v.min(0), v.max(0)
        ext = hi - lo
        ax = 0 if ext[0] >= ext[1] else 1
        out[kind] = dict(length=float(ext[ax]), width=float(ext[1 - ax]), zmin=float(lo[2]), zmax=float(hi[2]), long_axis=ax,
                         centre=((lo + hi) / 2)[:2])
    return out


def find(segments, channel, sp, sites, origin=(0.0, 0.0)):
    """Road crossings of the channel mask (H grid): [dict(seg, k0, k1, a, b, span, tier, culture, site m)]."""
    n0, n1 = channel.shape
    sx = np.array([[s['x'] - origin[0], s['y'] - origin[1]] for s in sites]) if sites else np.zeros((0, 2))
    out = []
    for si, s in enumerate(segments):
        p = np.asarray(s['pts'], dtype=np.float64)
        ii = np.clip(np.round(p[:, 1] / sp).astype(int), 0, n0 - 1)
        jj = np.clip(np.round(p[:, 0] / sp).astype(int), 0, n1 - 1)
        inn = channel[ii, jj]
        k = 0
        while k < len(inn):
            if not inn[k]:
                k += 1
                continue
            k1 = k
            while k1 + 1 < len(inn) and inn[k1 + 1]:
                k1 += 1
            # Out to BANK m beyond the channel on both sides (along the road).
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
            ka = int(np.searchsorted(cum, cum[k] - BANK)); ka = max(0, min(ka, k))
            kb = int(np.searchsorted(cum, cum[k1] + BANK)); kb = min(len(p) - 1, max(kb, k1))
            mid = p[(k + k1) // 2]
            site = float(np.hypot(*(sx - mid).T).min()) if len(sx) else 1e9
            out.append(dict(seg=si, k0=ka, k1=kb, a=p[ka].copy(), b=p[kb].copy(), span=float(np.hypot(*(p[kb] - p[ka]))),
                            tier=s['tier'], culture=s['culture'], site=site))
            k = k1 + 1
    return out


def mark_nav(crossings, navmask, sp):
    """--long-bridges: each crossing's 'nav', whether any of its span lies over a navigable channel (navmask on the H grid)."""
    for c in crossings:
        pts = [c['a'] + (c['b'] - c['a']) * s for s in np.linspace(0.0, 1.0, max(2, int(c['span'] / sp) + 2))]
        ii = [min(max(int(round(p[1] / sp)), 0), navmask.shape[0] - 1) for p in pts]
        jj = [min(max(int(round(p[0] / sp)), 0), navmask.shape[1] - 1) for p in pts]
        c['nav'] = bool(navmask[ii, jj].any())
    return crossings


def choose(crossings, dims, lock=None, sp=None, every=False):
    """The crossings that get a bridge, each with its kind; the rest stay fords. lock: the settlements' own ground on
    the height grid (spacing sp): no bridge with its span or an end there (the channel is never carved inside it, so the
    bridge stood buried in the scene's ground: Epicrotea's north bridge, playtest 2026-10-24).
    every (--bridges-every): crossings away from the map's bridge sites too: T1 always, T2 always (timber when it spans it), T3
    timber on about half of those it spans by a hash of the place, the rest stay fords."""
    out = []
    for c in crossings:
        off_site = c['site'] > SITE_REACH
        long_nav = LONG[0] and c.get('nav')
        if c['span'] < 6.0 or (off_site and not every and not long_nav):
            continue
        if lock is not None and sp:
            pts = [c['a'] + (c['b'] - c['a']) * s for s in np.linspace(0.0, 1.0, max(2, int(c['span'] / sp) + 2))]
            ii = [min(max(int(round(p[1] / sp)), 0), lock.shape[0] - 1) for p in pts]
            jj = [min(max(int(round(p[0] / sp)), 0), lock.shape[1] - 1) for p in pts]
            if lock[ii, jj].any():
                continue
        if long_nav:
            # No ford on navigable water: stone for the main roads, a timber trestle for the tracks.
            kind = 'stone' if (c['tier'] in (1, 2) and 'stone' in dims) or 'timber' not in dims else 'timber'
            if kind in dims:
                out.append(dict(c, kind=kind))
            continue
        kind = None
        # (A crossing's span includes its banks, so one 10.5 m piece never reached one: build 57 had no timber at all. A chain does.)
        short = 'timber' in dims and c['span'] <= (TIMBER_CHAIN if every else dims['timber']['length'] * 1.3)
        if off_site:
            mid = (c['a'] + c['b']) / 2
            if c['tier'] == 3 and (not short or int(abs(mid[0]) // 7 + abs(mid[1]) // 7) % 2):
                continue
        if short and (c['tier'] == 3 or (off_site and c['tier'] == 2)):
            kind = 'timber'
        elif 'stone' in dims:
            kind = 'stone'
        if kind:
            out.append(dict(c, kind=kind))
    return out


def ramp_lines(bridge, segments):
    """The road beyond each end of a bridge, walking away from it: [(end point, [points...])] (a side, b side)."""
    p = np.asarray(segments[bridge['seg']]['pts'], dtype=np.float64)
    return [(p[bridge['k0']], p[bridge['k0']::-1]), (p[bridge['k1']], p[bridge['k1']:])]


def ramp_target(dist, deck):
    return deck - RAMP_GRADE * dist


def round_cells(br, sp, shape):
    """Vertex indices (ii, jj) within half the span plus one cell of a bridge's middle: the channel under its deck and beside it,
    where its ends' embankments reach."""
    a, b = np.asarray(br['a'], np.float64), np.asarray(br['b'], np.float64)
    m, r = (a + b) / 2, float(np.hypot(*(b - a))) / 2 + sp
    j0, j1 = max(0, int((m[0] - r) / sp)), min(shape[1], int((m[0] + r) / sp) + 2)
    i0, i1 = max(0, int((m[1] - r) / sp)), min(shape[0], int((m[1] + r) / sp) + 2)
    jj, ii = np.meshgrid(np.arange(j0, j1), np.arange(i0, i1))
    k = np.hypot(jj * sp - m[0], ii * sp - m[1]) <= r
    return ii[k], jj[k]


def channel_cut(H, sp, bridge_list, Wl, nav, sea, lock=None, log=print, upland=None):
    """--bridge-channels: round each deck (round_cells) the planned channel at the carve's own bed (W - UP_DEPTH on an upper reach,
    sea - NAV_DEPTH on a navigable one; H in place, only lowering, never on `lock`). The carve skips a vertex its cut would take
    deeper than MAX_CUT, and the ramps raised the channel round each lower end: build 62 had 7 of 27 decks over ground 6-20 m
    above their plan with the carved bed 25-72 m off. Returns (vertices lowered, the bridges with no planned channel under
    them: a road that only touched the lines' mask)."""
    import rivers
    cut, off = 0, []
    for br in bridge_list:
        ii, jj = round_cells(br, sp, H.shape)
        if not ii.size:
            off.append(br)
            continue
        w = Wl[ii, jj]
        up_d = np.where(upland[ii, jj], rivers.NAV_DEPTH, rivers.UP_DEPTH) if upland is not None else rivers.UP_DEPTH   # (--river-upland: as deep as navigable)
        bed = np.where(np.isfinite(w), w - up_d, np.where(nav[ii, jj], sea - rivers.NAV_DEPTH, np.inf))
        if not np.isfinite(bed).any():
            off.append(br)
            continue
        low = np.isfinite(bed) & (H[ii, jj] > bed)
        if lock is not None:
            low &= ~lock[ii, jj]
        H[ii[low], jj[low]] = bed[low]
        cut += int(low.sum())
    log(f'bridge channels: {cut} vertices under {len(bridge_list) - len(off)} decks cut to the bed of their plan; '
        f'{len(off)} bridges over no planned channel' + (': ' + ', '.join(f'({(o["a"][0] + o["b"][0]) / 2:.0f},{(o["a"][1] + o["b"][1]) / 2:.0f})' for o in off[:8]) if off else ''))
    return cut, off


def ramps(H, sp, bridge_list, segments, lock=None, log=print, keep=None):
    """Raises each bridge's lower approaches into embankment ramps up to its deck (H in place, only raising, never on
    `lock`): along the road away from the end, the crest at deck - RAMP_GRADE x distance until it meets the ground.
    keep (--bridge-channels): the planned channel, never raised either (an end's embankment filled the channel under a
    short span). Returns the number of vertices raised."""
    n0, n1 = H.shape
    G = H.copy()                  # the ground before any ramp: where a ramp meets it
    raised = np.zeros(H.shape, bool)
    worst = []
    for br in bridge_list:
        deck = br.get('deck')
        if deck is None:
            continue
        for end, line in ramp_lines(br, segments):
            if len(line) < 2:
                continue
            seg = np.hypot(*np.diff(line, axis=0).T)
            s = np.concatenate([[0.0], np.cumsum(seg)])
            n = max(2, int(min(s[-1], RAMP_MAX) / 2.0))
            ss = np.linspace(0.0, min(s[-1], RAMP_MAX), n)
            cx, cy = np.interp(ss, s, line[:, 0]), np.interp(ss, s, line[:, 1])
            gap = 0.0
            for k in range(n):
                t = ramp_target(ss[k], deck)
                i, j = int(round(cy[k] / sp)), int(round(cx[k] / sp))
                if not (0 <= i < n0 and 0 <= j < n1):
                    break
                if t <= G[i, j] + 0.05 and k > 0:
                    break
                if k == 0:
                    gap = t - float(G[i, j])
                reach = RAMP_HALF + max(0.0, t - float(G[i, j])) * RAMP_SIDE + sp
                r = int(reach / sp) + 1
                i0, i1, j0, j1 = max(0, i - r), min(n0, i + r + 1), max(0, j - r), min(n1, j + r + 1)
                jj, ii = np.meshgrid(np.arange(j0, j1), np.arange(i0, i1))
                d = np.hypot(jj * sp - cx[k], ii * sp - cy[k])
                z = t - np.maximum(0.0, d - RAMP_HALF) / RAMP_SIDE
                sub = H[i0:i1, j0:j1]
                up = z > sub
                if lock is not None:
                    up &= ~lock[i0:i1, j0:j1]
                if keep is not None:
                    up &= ~keep[i0:i1, j0:j1]
                sub[up] = z[up]
                raised[i0:i1, j0:j1] |= up
            if gap > 0.5:
                worst.append((gap, float(end[0]), float(end[1])))
    worst.sort(reverse=True)
    log(f'bridge ramps: {int(raised.sum())} vertices raised; {len(worst)} lower approaches more than 0.5 m under their deck '
        f'were ramped up (largest ' + ', '.join(f'{g:.1f} m at ({x:.0f},{y:.0f})' for g, x, y in worst[:5]) + ')')
    return int(raised.sum())


def pieces(bridge, dims, deck_z, bed_at):
    """[(prefab, x, y, z, yaw, scale (sx, sy, sz))] for one bridge. bed_at(x, y): the carved ground under it."""
    d = dims[bridge['kind']]
    a, b = bridge['a'], bridge['b']
    v = b - a
    span = float(np.hypot(*v)) or 1.0
    u = v / span
    if LONG[0] and bridge.get('nav') and span > (NAV_ARCH + 1) * d['length']:
        # The arcade at the pieces' own length, the middle one NAV_ARCH long (the navigation arch): n pieces of length L x s with
        # one of them NAV_ARCH x that, s within about 10 % of 1.
        n = max(2, int(round(span / d['length'] - (NAV_ARCH - 1))))
        base = span / ((n - 1 + NAV_ARCH) * d['length'])
        lens = [base * (NAV_ARCH if k == n // 2 else 1.0) for k in range(n)]
    else:
        n = max(1, int(round(span / d['length'])))
        # A crossing shorter than one piece keeps the piece's own length and overhangs the banks (squashed arches looked wrong).
        lens = [max(1.0, span / d['length']) if n == 1 else span / (n * d['length'])] * n
    yaw = math.atan2(u[1], u[0]) - (0.0 if d['long_axis'] == 0 else math.pi / 2)
    out = []
    done = 0.0
    for k in range(n):
        stretch = lens[k]
        piece = stretch * d['length'] if n > 1 or stretch > 1.0 else span
        c = a + u * (done + piece / 2) if n > 1 else a + u * (span / 2)
        done += piece
        bed = bed_at(c[0], c[1])
        top = DECK.get(bridge['kind'], d['zmax'] - PARAPET)
        reach = top - d['zmin']
        sz = max(1.0, (deck_z - bed + 0.5) / reach) if reach > 0.5 else 1.0
        z = deck_z - sz * top
        # The mesh's centre may sit off its pivot: shift the pivot so the centre lies on the road line.
        off = d['centre']
        cy, sy = math.cos(yaw), math.sin(yaw)
        sl = (stretch, 1.0) if d['long_axis'] == 0 else (1.0, stretch)
        ox, oy = off[0] * sl[0], off[1] * sl[1]
        px, py = c[0] - (cy * ox - sy * oy), c[1] - (sy * ox + cy * oy)
        scale = (sl[0], sl[1], sz)
        out.append((KINDS[bridge['kind']], px, py, z, yaw, scale))
    return out


def xml(pieces_all):
    kids = ''.join(f'<game_entity name="cwe_bridge_{mesh}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                   f'rotation_euler="0.000, 0.000, {yaw:.6f}" scale="{s[0]:.3f}, {s[1]:.3f}, {s[2]:.3f}"/>'
                   f'<physics shape="bo_{mesh}"/><components><meta_mesh_component name="{mesh}"/></components></game_entity>'
                   for mesh, x, y, z, yaw, s in pieces_all)
    return (f'<game_entity name="cwe_bridges" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')
