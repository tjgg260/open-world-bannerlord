"""Road kit (R-127 asset 4, --road-kit, off by default): what stands beside and lies on a road that the paint cannot give.

  the verge fringe  an extra flora role (native_ground.ROAD_VERGE, on the free flat host slot 'road': its coverage in that
                    slot's flora side mask, as the wheat, the flower drifts and the wood margin). Tall seeding grass, dark
                    clumps, cow parsley and dock in broken runs along a road's and a highway's edge (kcd2_refs 01), never a
                    track's or a footpath's: those keep S5's short verge so the line reads (D067). fringe() is its mask.
  the puddles       (never where ways meet, JUNCTION_CLEAR) native's own puddle MESHES (prefabs puddles_a/b/c, material 'puddles': a plain mesh entity, in 571
                    native scenes), not a decal: D079's decals drew as planks and native's decal_puddle_a draws nothing in a
                    built world. They lie only where water would stand: in a hollow of the road's own profile, on ground that
                    is flat under the whole mesh, tilted to it. The long one (puddles_c, 2.9 x 1.2 m) lies along a wheel line,
                    near its own shape (the first picture drew it out to a 5 m x 0.6 m rut: the texture's rim smeared and it
                    read as a sliver); a hollow holds one or two of them and, on a road, every other time a round pool.

puddles() gives the rows, xml() the entities, add() puts them into the scene. All coordinates are scene metres.
"""
import math
import zlib

import numpy as np

# --- the verge fringe ------------------------------------------------------------------------------------------------
FRINGE_OUT = 1.0        # m the fringe reaches past a way's verge half-width (native_ground.WAYS: a road's 5.5 -> 6.5)
FRINGE_COVER = 0.50     # the fringe starts where the road's cover falls under this: tufts stand in the worn margin's outer half
FRINGE_SHARE = 0.60     # of the band's length: runs of tall growth with gaps of the short verge between
FRINGE_RUN = 9.0        # m, the runs' noise wavelength
FRINGE_KINDS = ('highway', 'road')


def fringe(band, cover, land, noise):
    """The fringe's mask: band = the fringe line's raster (0..1, a road's or highway's centre line drawn to its verge half +
    FRINGE_OUT), cover = the ways' summed ground cover there (any kind: no fringe on a track that joins), land = bool,
    noise = a 0..1 uniform field (noise_cdf of a FRINGE_RUN m value noise)."""
    return (np.asarray(band) > 0.5) & (np.asarray(cover) < FRINGE_COVER) & np.asarray(land, bool) & (np.asarray(noise) < FRINGE_SHARE)


# --- the puddles -------------------------------------------------------------------------------------------------------
# prefab: (half length along its own x, half width), from the meshes (patch_data.Packs.mesh: 8 vertices, 7 triangles, z 0.01)
PUDDLE = {'puddles_a': (1.30, 0.84), 'puddles_b': (1.09, 0.75), 'puddles_c': (1.47, 0.58)}
STEP = 2.0              # m between profile samples
HOLLOW_REACH = 16.0     # m each way a hollow's rims are looked for
HOLLOW_DEPTH = 0.12     # m both rims stand over the low point: water has nowhere to run
HOLLOW_APART = 55.0     # m of way between two wet hollows
GAUGE = 1.55            # m between a cart's wheels (road_decals.RUT_GAUGE)
FLAT_TOL = 0.05         # m the ground may leave the puddle's own plane under its rim, or it is left out (no floating edge)
TILT_MAX = math.radians(3.0)   # a puddle on a steeper plane is not standing water
LIFT = 0.02             # m over the plane (native's own sit 0.01-0.03 over their ground)
SETTLEMENT_PAD = 15.0   # m past a settlement's outer radius: its streets are native's own
JUNCTION_CLEAR = 9.0    # m from any other way's centre line: where ways meet the ground is two ways', and a pool would lie across the narrower
TIERS = (1, 2, 3)
# R-138 (VALLEY_VARIETY.md): native has three puddle meshes, so a puddle's look is its mesh and its own stretch. The R-127 plan's
# 170 puddles took the other props' score from 93.3 to 88.7 (puddles_c 159 copies). Now: on a road a wheel line's pool is also a
# round pool drawn long (WHEEL_ROUND of them), the two lines of one hollow never one size (the second takes the other half of the
# length range), and a round pool is an oval, its length and width each its own.
WHEEL_ROUND = 0.40      # of a road's wheel-line pools: puddles_a or puddles_b drawn along the line, not puddles_c
POOL_SC = (0.55, 1.0)   # a round pool's length and width, each its own
POOL_OVAL = 1.45        # its length over its width at most (under R-132 S6's 1.5 once the scales round)


def _hash(*v):
    return (zlib.crc32(repr(v).encode()) & 0xFFFFFF) / float(0x1000000)


def _resample(pts, step):
    p = np.asarray(pts, np.float64)[:, :2]
    d = np.hypot(*np.diff(p, axis=0).T)
    keep = np.concatenate([[True], d > 1e-6])
    p, d = p[keep], d[keep[1:]]
    if len(p) < 2:
        return None, None
    s = np.concatenate([[0.0], np.cumsum(d)])
    t = np.arange(0.0, s[-1] + 1e-9, step)
    return np.stack([np.interp(t, s, p[:, 0]), np.interp(t, s, p[:, 1])], 1), t


def hollows(z, step=STEP):
    """Indices of a profile's wet hollows: a sample that is the lowest within HOLLOW_REACH each way, with the highest ground
    on each side at least HOLLOW_DEPTH over it; never the profile's two ends (a way that runs on downhill drains)."""
    z = np.asarray(z, np.float64)
    r = max(1, int(round(HOLLOW_REACH / step)))
    out = []
    for i in range(1, len(z) - 1):
        a, b = max(0, i - r), min(len(z), i + r + 1)
        if z[i] > z[a:b].min() + 1e-9 or (i > a and z[i - 1] <= z[i] and (i - 1) in out):
            continue
        if z[a:i].max() - z[i] >= HOLLOW_DEPTH and z[i + 1:b].max() - z[i] >= HOLLOW_DEPTH:
            out.append(i)
    return out


def seat(x, y, yaw, hl, hw, ground):
    """(z, roll, pitch) of a flat mesh of half length hl (along yaw) and half width hw laid on the ground's own plane under
    it, or None where the ground is not flat enough to hold water under all of it."""
    c, s = math.cos(yaw), math.sin(yaw)
    ring = [(u, v) for u in (-1.0, -0.5, 0.0, 0.5, 1.0) for v in (-1.0, 0.0, 1.0)]
    A = np.array([[u * hl, v * hw, 1.0] for u, v in ring])
    z = np.array([ground(x + c * u * hl - s * v * hw, y + s * u * hl + c * v * hw) for u, v in ring])
    (gu, gv, z0), *_ = np.linalg.lstsq(A, z, rcond=None)
    if np.abs(A @ np.array([gu, gv, z0]) - z).max() > FLAT_TOL or math.hypot(gu, gv) > math.tan(TILT_MAX):
        return None
    # (rotation_euler as the builder reads it, settlements._euler_matrix: Rz Rx Ry -- about the mesh's own x a positive angle
    # lifts its +y side, about its y a positive angle lowers its +x end)
    return float(z0 + LIFT), float(math.atan(gv)), float(-math.atan(gu))


STRETCH_MAX = 1.48     # a puddle's length at most this times its width scale: under R-132 S6's 1.5 once the scene's 3-decimal scales round (vc11 plans 11-29: 100 at 1.50-1.65, then 39 at 1.501-1.506)
STRETCH = (1.04, 1.44) # the wheel lines' stretch, drawn inside STRETCH_MAX (R-138: a cap would clamp most pools to one look)


def puddles(segments, ground, settlements=(), water_at=None, log=print):
    """[(prefab, x, y, z, roll, pitch, yaw, scale x, scale y)]: the puddles of every wet hollow on the roads and tracks.
    settlements: [(x, y, radius)] in scene metres; water_at(x, y) -> a river's level or nan (a hollow at a stream is a ford's
    or a bridge's, not a puddle's)."""
    out, stats = [], dict(hollows=0, at_settlement=0, at_water=0, at_junction=0, not_flat=0)
    cell, grid = 16.0, {}
    for sg in segments:                                   # every way's points, 3 m apart, for JUNCTION_CLEAR
        q, _ = _resample(sg['pts'], 3.0)
        for x, y in (q if q is not None else ()):
            grid.setdefault((int(x // cell), int(y // cell)), []).append((x, y, sg.get('id')))
    for sg in segments:
        tier = sg.get('tier', 2)
        flags = set(sg.get('flags', ()))
        if tier not in TIERS or flags & {'bridge', 'ford', 'footpath'} or sg.get('surface') in ('pebbles', 'earth_steppe'):
            continue
        narrow = tier >= 3 or bool(flags & {'track', 'lane'})    # (painted as a track: native_ground.way_kind)
        p, t = _resample(sg['pts'], STEP)
        if p is None or len(p) < 5:
            continue
        z = np.array([ground(x, y) for x, y in p])
        k = max(1, int(round(4.0 / STEP)))
        zs = np.convolve(np.pad(z, k, mode='edge'), np.ones(2 * k + 1) / (2 * k + 1), mode='valid')   # (4 m each way: the road's lie, not a texel's)
        last = -1e9
        for i in hollows(zs):
            if t[i] - last < HOLLOW_APART:
                continue
            x, y = p[i]
            if any(math.hypot(x - sx, y - sy) < r + SETTLEMENT_PAD for sx, sy, r in settlements):
                stats['at_settlement'] += 1
                continue
            gx, gy = int(x // cell), int(y // cell)
            if any(oid != sg.get('id') and math.hypot(x - qx, y - qy) < JUNCTION_CLEAR for a_ in (-1, 0, 1) for b_ in (-1, 0, 1)
                   for qx, qy, oid in grid.get((gx + a_, gy + b_), ())):
                stats['at_junction'] += 1
                continue
            if water_at is not None:
                lvl = water_at(x, y)
                if lvl == lvl:
                    stats['at_water'] += 1
                    continue
            j0, j1 = max(0, i - 1), min(len(p) - 1, i + 1)
            yaw = math.atan2(p[j1][1] - p[j0][1], p[j1][0] - p[j0][0])
            nx, ny = -math.sin(yaw), math.cos(yaw)
            sid = sg.get('id', 0)
            got = 0
            # the wheel lines' pools: the long puddle along the way; one line always, the other two times in three
            u_len = _hash(sid, i, 'l')
            for side in (-1.0, 1.0):
                if side > 0 and _hash(sid, i, 'two') > 0.66:
                    continue
                along = (_hash(sid, i, side, 'a') - 0.5) * 3.0
                off = side * GAUGE / 2 * (0.85 if narrow else 1.0)
                u = u_len if side < 0 else (u_len + 0.5) % 1.0       # the second line: the other half of the range, never one size
                name = 'puddles_c'
                if not narrow and _hash(sid, i, side, 'round') < WHEEL_ROUND:
                    # a round pool drawn along the line: 1.0-1.2 m wide, its own shape stretched 1.04-1.44 times
                    name = 'puddles_a' if _hash(sid, i, side, 'ab') < 0.5 else 'puddles_b'
                    hl0, hw0 = PUDDLE[name]
                    sy_ = (1.0 + 0.2 * _hash(sid, i, side, 'w')) / (2 * hw0)
                else:
                    sy_ = 0.78 + 0.22 * _hash(sid, i, side, 'w')     # 0.9-1.2 m wide
                    if narrow:
                        # a track's carriageway is 1.3 m a side (native_ground.WAYS): a narrower pool, so its rim stays inside it
                        sy_ = 0.68 + 0.14 * _hash(sid, i, side, 'w')     # 0.8-0.95 m wide
                # the length as a stretch of the width, inside STRETCH_MAX (S6), the two lines from the two halves of the range
                sx_ = sy_ * (STRETCH[0] + (STRETCH[1] - STRETCH[0]) * u)
                px, py = x + math.cos(yaw) * along + nx * off, y + math.sin(yaw) * along + ny * off
                hl, hw = PUDDLE[name][0] * sx_, PUDDLE[name][1] * sy_
                fyaw = yaw + (math.pi if _hash(sid, i, side, 'f') < 0.5 else 0.0)   # (either end first: the mesh is not symmetric)
                st = seat(px, py, fyaw, hl, hw, ground)
                if st is None:
                    stats['not_flat'] += 1
                    continue
                out.append((name, px, py, st[0], st[1], st[2], fyaw, sx_, sy_))
                got += 1
            # a round pool between or beside the lines, on a road only (a track is two lines wide), every other hollow
            if not narrow and _hash(sid, i, 'pool') < 0.50:
                name = 'puddles_a' if _hash(sid, i, 'which') < 0.5 else 'puddles_b'
                sx_ = POOL_SC[0] + (POOL_SC[1] - POOL_SC[0]) * _hash(sid, i, 'ps')
                sy_ = POOL_SC[0] + (POOL_SC[1] - POOL_SC[0]) * _hash(sid, i, 'pw')
                sx_, sy_ = min(sx_, sy_ * POOL_OVAL), min(sy_, sx_ * POOL_OVAL)       # an oval, never a sliver
                off = (_hash(sid, i, 'po') - 0.5) * 1.2
                along = 2.5 + 2.0 * _hash(sid, i, 'pa')
                px, py = x + math.cos(yaw) * along + nx * off, y + math.sin(yaw) * along + ny * off
                pyaw = yaw + (_hash(sid, i, 'py') - 0.5) * 1.2
                st = seat(px, py, pyaw, PUDDLE[name][0] * sx_, PUDDLE[name][1] * sy_, ground)
                if st is None:
                    stats['not_flat'] += 1
                else:
                    out.append((name, px, py, st[0], st[1], st[2], pyaw, sx_, sy_))
                    got += 1
            if got:
                stats['hollows'] += 1
                last = t[i]
    log(f"road kit: {len(out)} puddles in {stats['hollows']} wet hollows (left out: {stats['at_settlement']} hollows at settlements, "
        f"{stats['at_water']} at a river, {stats['at_junction']} where ways meet, {stats['not_flat']} puddles on ground not flat under them)")
    return out


def xml(rows):
    kids = ''.join(f'<game_entity name="{n}" prefab="{n}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                   f'rotation_euler="{roll:.4f}, {pitch:.4f}, {yaw:.4f}" scale="{sx:.3f}, {sy:.3f}, 1.000"/></game_entity>'
                   for n, x, y, z, roll, pitch, yaw, sx, sy in rows)
    return (f'<game_entity name="cwe_road_puddles" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')


def add(xs, rows):
    """The scene's xml with the puddles' group before </entities> (nothing changes without rows)."""
    if not rows:
        return xs
    end = xs.rfind('</entities>')
    return xs[:end] + xml(rows) + '\n' + xs[end:]
