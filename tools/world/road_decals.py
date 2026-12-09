"""Road surface decals (ROADS_DESIGN.md R3b redo): native road decals (the road_builder's road_part entities: a
decal_component bent along the road's path, road_mud_02 / road_01) baked as static entities on the approaches to towns
and castles, where the road is seen most. The terrain paint (R2) carries the roads everywhere else. Static: nothing is
spawned while the player moves, so nothing rebuilds the occluder (the old runtime dirt patches cost ~2 ms, more while
they streamed in).

Each piece covers PIECE m of road: boundary_p0..p3 are its quad's corners, path_node0..2 the road points around it,
as the native road builder writes them.
"""
import math
import os

import numpy as np

PIECE = 8.0           # m of road per carriageway decal (6 m on the approaches before; a 16 km window had 42k pieces at 6 m)
# The whole network (PLAN_LOOKS_FIDELITY_KCD2 section 4 item 4, 2026-10-22): decals cost nothing measurable and stream with
# the nearest settlement, or in units of their own beyond 2 km of one (stream_settlements --tile-stream). REACH limits
# them to the approaches of towns and castles when set (the 350 m of the first version).
REACH = None
MATERIAL = {1: 'road_01', 2: 'road_mud_02', 3: 'road_mud_02'}
WIDTH = {1: 3.0, 2: 2.0, 3: 0.55}
RUT_OFFSET = 0.75     # m: a T3 track is two wheel ruts either side of a grassy crown (ROADS_DESIGN 5.2)
RUT_PIECE = 14.0      # m per rut piece (two ruts: one entity per 7 m of track)


def pieces(segments, towns, ground, cx0=0.0, cy0=0.0, log=print):
    """[(material, cx, cy, cz, yaw, corners 4x2, nodes 3x3, width)]: a carriageway decal along T1 and T2, two ruts along
    T3 (tracks and footpaths; not the fords' pebble beds)."""
    forts = [(t.world[0] - cx0, t.world[1] - cy0, getattr(t, 'outer', t.radius)) for t in towns if t.kind in ('town', 'castle')]
    out = []
    by_tier = {}
    for s in segments:
        if s['tier'] not in MATERIAL or s.get('surface') in ('pebbles', 'earth_steppe'):
            continue
        if 'land_growth' in s.get('flags', ()) and 'footpath' in s.get('flags', ()):
            continue        # R-122: a land-growth footpath is trodden ground (painted), not wagon ruts
        p = np.asarray(s['pts'], dtype=np.float64)
        if len(p) < 3:
            continue
        near = np.ones(len(p), bool)
        if REACH is not None:
            near[:] = False
            for fx, fy, r in forts:
                d = np.hypot(p[:, 0] - fx, p[:, 1] - fy)
                near |= (d > r - 10.0) & (d < r + REACH)
            if not near.any():
                continue
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
        w = WIDTH[s['tier']]
        piece = RUT_PIECE if s['tier'] == 3 else PIECE
        offsets = (-RUT_OFFSET, RUT_OFFSET) if s['tier'] == 3 else (0.0,)
        for t0 in np.arange(0.0, cum[-1] - piece, piece):
            k0 = int(np.searchsorted(cum, t0)); k1 = int(np.searchsorted(cum, t0 + piece))
            k0, k1 = min(k0, len(p) - 1), min(k1, len(p) - 1)
            if not near[k0] or k1 <= k0:
                continue
            a0, b0 = p[k0], p[k1]
            d = b0 - a0
            L = float(np.hypot(*d)) or 1.0
            u = d / L
            n = np.array([-u[1], u[0]])
            km, kp = max(0, k0 - 2), min(len(p) - 1, k1 + 2)
            for off in offsets:
                a, b = a0 + n * off, b0 + n * off
                corners = np.array([a - n * w, b - n * w, b + n * w, a + n * w])
                nodes = [(q[0], q[1], ground(q[0], q[1]) + 0.1) for q in (p[km] + n * off, (a + b) / 2, p[kp] + n * off)]
                c = (a + b) / 2
                out.append((MATERIAL[s['tier']], float(c[0]), float(c[1]), ground(c[0], c[1]), math.atan2(u[1], u[0]), corners, nodes, w))
                by_tier[s['tier']] = by_tier.get(s['tier'], 0) + 1
    log(f'road decals: {len(out)} pieces ' + ', '.join(f'T{t} {n}' for t, n in sorted(by_tier.items())) +
        (f' within {REACH:.0f} m of towns and castles' if REACH is not None else ' along the whole network (T3: two ruts)'))
    return out


def xml(decals):
    kids = []
    for mat, x, y, z, yaw, cr, nd, w in decals:
        b = ' '.join(f'boundary_p{k}="{cr[k][0]:.3f}, {cr[k][1]:.3f}"' for k in range(4))
        pn = ' '.join(f'path_node{k}="{nd[k][0]:.3f}, {nd[k][1]:.3f}, {nd[k][2]:.3f}"' for k in range(3))
        kids.append(f'<game_entity name="road_part" mobility="1"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                    f'rotation_euler="0.000, 0.000, {yaw:.6f}" scale="4.500, 3.375, 4.500"/><components>'
                    f'<decal_component material="{mat}" factor="4286348412" {b} {pn} width="{w:.3f}" height="{PIECE:.3f}" '
                    f'road_start_phase="0.000" road_start_offset="0.000" start_fadeout="0.000" end_fadeout="0.000" mip_m="5.000"/>'
                    f'</components></game_entity>')
    return (f'<game_entity name="cwe_road_decals" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{"".join(kids)}</children></game_entity>')




# --- Road ruts (road phase 2, D067 reopened 11-26) ------------------------------------------------------------------------
# The road_part decal_components above register and draw nothing: a Decal component samples the scene's decal atlas, and a
# built world's scene has none holding road_mud_02 (decalab A/B along g45 on rm89vc8, run 20261126_224854: the road looks the
# same with all 19 near decals hidden). Ruts go to deferred MESH decals spawned near the player (Gameplay/World/RoadRuts.cs,
# the GroundPlates route proven to draw): this table is what it lays, one row per piece:
#   kind  x  y  yaw_deg  half_length  half_width  texture  u_scale  v_scale  u_offset  v_offset  alpha  tint   (scene metres; yaw
#   from +x, counter-clockwise, the way the piece runs; the texture's u runs along it; alpha scales the piece's opacity, tint its
#   colour: the mesh's factor colour)
# Roads (T1, T2, land-growth roads; kcd2_refs 01; relay on proof sheet 1: "two deep wheel ruts, a third faint hoof line, a broken
# surface between", not road_mud_02's 8-12 even stripes across the whole carriageway): two ruts, each road_mud_02's whole strip
# squeezed to RUT_HALF_W (its own soft alpha edges, its grooves along the rut) and darkened, chained end to end along a middle that
# wanders and a gauge that varies; a faint hoof line between them; now and then a puddle in a rut and a faint damp patch (native
# decal_puddle_a's pick out of puddles_d, soft all round). (decal_dirt_d's bands, assets-hunt's pick, are opaque: hard-edged
# rectangles in the proof renders.) Tracks (T3, land-growth tracks and lanes; ref 07): two wheel lines, the same strip, chained,
# wandering a little. Footpaths: none (trodden paint). Deterministic: a hash of the way's first point seeds the phases, so a
# rebuild lays the same ruts. The heights come from the game's own terrain at spawn time (the fine ground, road bed and all).
RUT_ROAD_PIECE = 6.0
RUT_TRACK_PIECE = 6.0
RUT_GAUGE = 1.55              # m between a cart's wheels
RUT_GAUGE_VARY = 0.12
RUT_WANDER = (0.25, 63.0, 0.10, 17.0)   # the ruts' middle: amplitude m / wavelength m, two terms (a gentle drift: ref 01's ruts run nearly straight)
RUT_HALF_W = 0.15             # a rut decal's half width: 0.3 m with the strip's soft, churned edges (relay on sheet 2: ref 01's ruts are 0.25-0.35 m; 0.44 read as painted lanes)
RUT_TINT = 0.85               # a road rut darkened (the mesh factor colour)
RUT_HOOF_HALF_W = 0.25
RUT_HOOF_ALPHA = 0.45
RUT_HOOF_TINT = 0.75
RUT_EDGE_MARGIN = 0.25        # m a rut decal stays inside the carriageway's edge
RUT_PUDDLE_EVERY = 45.0       # m of road per puddle, on average
RUT_DAMP_EVERY = 28.0         # m of road per damp patch, on average
RUT_TRACK_GAUGE = 1.5
RUT_TRACK_HALF_W = 0.20
RUT_TRACK_TINT = 0.92
RUT_TRACK_WANDER = (0.20, 31.0, 0.0, 1.0)
RUT_OVERLAP = 0.15            # m each chained piece reaches past its ends, so a chain shows no seam
RUT_STRIP = ('road_mud_02_decal_d', (1.0, 1.0, 0.0, 0.0))
RUT_PUDDLE = ('puddles_d', (0.530, 0.350, 0.0, 0.650))    # native's decal_puddle_a pick out of its atlas
ROAD_HALF = {1: 3.0, 2: 2.0}


def _hash01(*v):
    """A deterministic 0..1 from numbers (the same way, the same ruts)."""
    h = 2166136261
    for x in v:
        for b in repr(round(float(x), 2)).encode():
            h = ((h ^ b) * 16777619) & 0xFFFFFFFF
    return h / 4294967296.0


def _wander(s, phase, terms):
    a1, w1, a2, w2 = terms
    return a1 * math.sin(2 * math.pi * s / w1 + phase) + a2 * math.sin(2 * math.pi * s / w2 + 2.3 * phase)


def _chain(kind, pts, half_w, tex, uv, alpha, tint):
    """Pieces end to end along a polyline of points (each straight from one point to the next, RUT_OVERLAP past both ends)."""
    out = []
    for a, b in zip(pts[:-1], pts[1:]):
        d = b - a
        L = float(np.hypot(*d))
        if L < 0.3:
            continue
        c = (a + b) / 2
        out.append((kind, float(c[0]), float(c[1]), math.degrees(math.atan2(d[1], d[0])), L / 2 + RUT_OVERLAP, half_w, tex, uv, alpha, tint))
    return out


def rut_rows(segments):
    """[(kind, x, y, yaw_deg, half_length, half_width, texture, (su, sv, ou, ov), alpha, tint)] along the window's ways (pts scene
    metres): two wandering ruts, a faint hoof line, puddles and damp patches on roads; two wheel lines on tracks; none on footpaths,
    fords' pebble beds or steppe streaks."""
    out = []
    for s in segments:
        fl = set(s.get('flags') or ())
        if s.get('surface') in ('pebbles', 'earth_steppe') or 'footpath' in fl:
            continue
        p = np.asarray(s['pts'], dtype=np.float64)
        if len(p) < 2:
            continue
        tier = int(s.get('tier') or 3)
        road = tier in (1, 2)
        piece = RUT_ROAD_PIECE if road else RUT_TRACK_PIECE
        cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
        if cum[-1] < piece:
            continue
        phase = 2 * math.pi * _hash01(p[0][0], p[0][1], tier)
        half = float(s.get('half') or ROAD_HALF.get(tier, 1.4))
        ss = np.arange(0.0, cum[-1] + 1e-6, piece)
        cx, cy = np.interp(ss, cum, p[:, 0]), np.interp(ss, cum, p[:, 1])
        # the way's direction at each point (from its neighbours), and the normal (left of the way)
        dx, dy = np.gradient(cx), np.gradient(cy)
        ln = np.maximum(np.hypot(dx, dy), 1e-9)
        nx, ny = -dy / ln, dx / ln
        C = np.stack([cx, cy], -1)
        N = np.stack([nx, ny], -1)
        if road:
            gauge = RUT_GAUGE + RUT_GAUGE_VARY * np.sin(2 * math.pi * ss / 29.0 + 1.7 * phase)
            room = np.maximum(0.0, half - RUT_EDGE_MARGIN - gauge / 2 - RUT_HALF_W)
            mid = np.clip(np.array([_wander(v, phase, RUT_WANDER) for v in ss]), -room, room)
            for side in (-1.0, 1.0):
                out += _chain('road', C + N * (mid + side * gauge / 2)[:, None], RUT_HALF_W, RUT_STRIP[0], RUT_STRIP[1], 1.0, RUT_TINT)
            out += _chain('hoof', C + N * mid[:, None], RUT_HOOF_HALF_W, RUT_STRIP[0], RUT_STRIP[1], RUT_HOOF_ALPHA, RUT_HOOF_TINT)
            for k in range(len(ss) - 1):
                m = (C[k] + C[k + 1]) / 2
                yaw = math.degrees(math.atan2(C[k + 1][1] - C[k][1], C[k + 1][0] - C[k][0]))
                nk = N[k]
                if _hash01(m[0], m[1], 7) < piece / RUT_PUDDLE_EVERY:
                    side = -1.0 if _hash01(m[0], m[1], 8) < 0.5 else 1.0
                    q = m + nk * (mid[k] + side * gauge[k] / 2)
                    out.append(('puddle', float(q[0]), float(q[1]), yaw + 20.0 * (_hash01(m[0], 9) - 0.5), 0.6 + 0.4 * _hash01(m[1], 10),
                                0.45 + 0.25 * _hash01(m[0], 11), RUT_PUDDLE[0], RUT_PUDDLE[1], 0.9, 1.0))
                if _hash01(m[0], m[1], 12) < piece / RUT_DAMP_EVERY:
                    q = m + nk * ((2 * _hash01(m[0], 13) - 1) * max(0.0, half - 1.0))
                    out.append(('damp', float(q[0]), float(q[1]), yaw + 40.0 * (_hash01(m[1], 16) - 0.5), 1.0 + 0.8 * _hash01(m[1], 14),
                                0.7 + 0.5 * _hash01(m[0], 15), RUT_PUDDLE[0], RUT_PUDDLE[1], 0.4, 0.8))
        else:
            mid = np.array([_wander(v, phase, RUT_TRACK_WANDER) for v in ss])
            for side in (-1.0, 1.0):
                out += _chain('track', C + N * (mid + side * RUT_TRACK_GAUGE / 2)[:, None], RUT_TRACK_HALF_W, RUT_STRIP[0], RUT_STRIP[1], 1.0,
                              RUT_TRACK_TINT)
    return out


def write_ruts(path, rows, log=print):
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# kind\tx\ty\tyaw_deg\thalf_length\thalf_width\ttexture\tu_scale\tv_scale\tu_offset\tv_offset\talpha\ttint (road_decals.rut_rows: '
                 'scene metres, yaw from +x counter-clockwise along the way; Gameplay/World/RoadRuts.cs lays them as deferred mesh decals)\n')
        for k, x, y, yaw, hl, hw, tex, uv, al, ti in rows:
            fh.write(f'{k}\t{x:.2f}\t{y:.2f}\t{yaw:.2f}\t{hl:.2f}\t{hw:.2f}\t{tex}\t' + '\t'.join(f'{v:.3f}' for v in uv) + f'\t{al:.2f}\t{ti:.2f}\n')
    kinds = {}
    for r in rows:
        kinds[r[0]] = kinds.get(r[0], 0) + 1
    log(f'road ruts: {len(rows)} pieces (' + ', '.join(f'{v} {k}' for k, v in sorted(kinds.items())) + f') -> {os.path.basename(path)}')
