"""Weirs at the steps between upland reaches (rivers.py --river-upland; s5_inland_nav_design.md part 2, the coordinator
2026-11-03: a step a ship can't pass gets a weir piece now, a lock or portage is sailing-stage gameplay).

Native has no weir (Native/Prefabs and NavalDLC's packed prefabs, 2026-11-03), so a weir is a row of native timber
walls (castle_plank_wall_a) straight across the channel at the step: its crest at the upper reach's water, its foot
down to the lower reach's bed. The wall's size comes from its vertex dump (support_meshes/castle_plank_wall_a.tsv, the
game's "meshdump castle_plank_wall_a"); with no dump there are no weirs, and the log says so.
"""
import math
import os

import numpy as np

MESH = 'castle_plank_wall_a'
OVERLAP = 0.92          # pieces overlap a little so the row shows no gaps
EMBED = 3.0             # m: each end runs this far into the bank
MIN_DROP = 0.3          # m: a smaller step is left to the water (no wall)


def dims(module_dir, mesh=MESH):
    """dict(length, width, zmin, zmax, long_axis, centre) of the dumped mesh, or None."""
    p = os.path.join(module_dir, 'support_meshes', mesh + '.tsv')
    if not os.path.exists(p) or os.path.getsize(p) == 0:
        return None
    v = np.loadtxt(p, dtype=np.float64, ndmin=2)
    lo, hi = v.min(0), v.max(0)
    ext = hi - lo
    ax = 0 if ext[0] >= ext[1] else 1
    return dict(length=float(ext[ax]), width=float(ext[1 - ax]), zmin=float(lo[2]), zmax=float(hi[2]), long_axis=ax,
                centre=((lo + hi) / 2)[:2])


def place(reaches, lines, d, half_at, level_at=None, origin=(0.0, 0.0), log=print):
    """[(mesh, x, y, z, yaw, (sx, sy, sz))] in scene metres: one row of walls per upland reach that steps down (weir or
    fall) to the next. half_at(line, k): the channel's half width at a point; level_at(x, y): the drawn water there (the
    fill's; NaN: the plan's levels are used)."""
    if d is None:
        log(f'weirs: no {MESH} dump (support_meshes/{MESH}.tsv: run the game with "meshdump {MESH}"), none placed')
        return []
    by = {ln['id']: ln for ln in lines}
    import rivers
    out, n, falls = [], 0, 0
    for r in reaches:
        if r['kind'] != 'upland' or r['step'][0] not in ('weir', 'fall') or r['step'][1] < MIN_DROP:
            continue
        ln = by[r['line']]
        p = np.asarray(ln['pts'], np.float64)
        k = r['k1']
        a = p[k]
        b = p[k + 1] if k + 1 < len(p) else (by[ln['down']]['pts'][0] if ln['down'] in by else a + (a - p[max(0, k - 1)]))
        c = (a + b) / 2 - np.asarray(origin, np.float64)
        f = b - a if np.hypot(*(b - a)) > 1e-6 else a - p[max(0, k - 1)]
        f = f / (np.hypot(*f) or 1.0)
        u = np.array([-f[1], f[0]])                       # across the channel
        up, down = r['W'], r['W'] - r['step'][1]
        if level_at is not None:
            lu = level_at(*(a - np.asarray(origin) - f * 6.0))
            ld = level_at(*(b - np.asarray(origin) + f * 6.0))
            if np.isfinite(lu) and np.isfinite(ld) and lu > ld + MIN_DROP:
                up, down = lu, ld
        span = 2.0 * (half_at(ln, k) + EMBED)
        step_len = d['length'] * OVERLAP
        m = max(1, int(math.ceil(span / step_len)))
        sx = span / (m * step_len)                        # a few % stretch so the row spans exactly
        reach_z = d['zmax'] - d['zmin']
        foot = down - rivers.NAV_DEPTH - 0.5
        sz = max(1.0, (up - foot) / reach_z) if reach_z > 0.2 else 1.0
        z = up - sz * d['zmax']                           # the crest at the upper reach's water
        yaw = math.atan2(u[1], u[0]) - (0.0 if d['long_axis'] == 0 else math.pi / 2)
        cy_, sy_ = math.cos(yaw), math.sin(yaw)
        sl = (sx, 1.0) if d['long_axis'] == 0 else (1.0, sx)
        ox, oy = d['centre'][0] * sl[0], d['centre'][1] * sl[1]
        for q in range(m):
            e = c + u * ((q + 0.5) * span / m - span / 2)
            px, py = e[0] - (cy_ * ox - sy_ * oy), e[1] - (sy_ * ox + cy_ * oy)
            out.append((MESH, float(px), float(py), float(z), float(yaw), (sl[0], sl[1], float(sz))))
        n += 1
        falls += r['step'][0] == 'fall'
    log(f'weirs: {n} rows of {MESH} ({len(out)} pieces) at the upland steps, {falls} of them falls over the weir height'
        + (f'; first at ' + ', '.join(f'({x:.0f},{y:.0f})' for _, x, y, *_ in out[:3]) if out else ''))
    return out


def xml(pieces):
    kids = ''.join(f'<game_entity name="cwe_weir_{mesh}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                   f'rotation_euler="0.000, 0.000, {yaw:.6f}" scale="{s[0]:.3f}, {s[1]:.3f}, {s[2]:.3f}"/>'
                   f'<physics shape="bo_{mesh}"/><components><meta_mesh_component name="{mesh}"/></components></game_entity>'
                   for mesh, x, y, z, yaw, s in pieces)
    return (f'<game_entity name="cwe_weirs" mobility="0"><transform position="0.000, 0.000, 0.000" '
            f'rotation_euler="0.000, 0.000, 0.000"/><children>{kids}</children></game_entity>')
