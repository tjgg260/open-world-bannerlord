"""S9: a native wall's foot on the ground the engine draws (R-132, D129 11-30).

A town or castle wall is authored on its own scene's ground: its foundation runs metres under that ground and is meant to be
hidden. In the world the engine draws the coarse terrain (terrain.bin, a 12.7 m grid of two triangles a square) at the wall, and
across a scarp (the town's raised ground inside, the field outside) its triangles average the two: the drawn ground stands metres
under the town's ground at the wall's outer face, so the foundation shows, with the coarse triangles cutting across it as humps
(D129: town_V7's lower wall, vc11 run 20261128_191715 and vc12 run 20261130_065020, rays: the engine's terrain at the wall equal
to the coarse grid to 0.1 m, ~30 m against the native ~37 m). S2 never saw it: walls are not whole buildings (kinds.tsv), and
the fine heights carry the native ground exactly. Where the drawn ground stands over the native one the wall is buried instead.

Per native wall piece (WALL, not WALL_NOT, not a far-shell copy) of a settlement with a native scene: points on its outer face
(the outer quarter of its mesh, radially from the settlement's centre) stepped FACE_OUT out, the coarse ground there against the
settlement's own terrain carried through the pack's root frame (baseline.native_ground, baseline.root_frame)."""
import os
import re

import numpy as np

import baseline
import grounds
import rules

WALL = re.compile(r'(?<![a-z])(wall|walls|tower|gatehouse|gate|palisade|rampart|bastion)(?![a-z])|_wall|wall_|tower_|gatehouse_')
WALL_NOT = re.compile(r'interior|door|stair|ladder|torch|banner|flag|_set|decal|ivy|roof|window|detail|sign|light|garden|arena|'
                      r'bazaar|(?<![a-z])house|map_icon|^mi_|fence|^bd_|cloth|heap')
FACE_OUT = 1.0        # m past the outer face
FACE_SHARE = 0.2      # a wall is judged by the worst fifth of its face (D129's humps cover part of it)
S9_SHOW = 1.5         # the drawn ground over 1.5 m under its own ground: the foundation shows (finding)
S9_SHOW_FAIL = 3.0    # over 3 m: fail
S9_BURY = 1.5         # the drawn ground over 1.5 m above its own ground: the wall buried (finding)
S9_BURY_FAIL = 3.0
MAX_POINTS = 300


def face_points(V, c):
    """The outer face of a wall's mesh (world vertices V, n x 3) from the settlement centre c: the outer quarter by radius, stepped
    FACE_OUT outward."""
    d = V[:, :2] - c
    r = np.hypot(d[:, 0], d[:, 1])
    keep = r >= np.percentile(r, 75)
    d, r, P = d[keep], r[keep], V[keep, :2]
    P = P + FACE_OUT * d / np.maximum(r, 1e-6)[:, None]
    if len(P) > MAX_POINTS:
        P = P[::len(P) // MAX_POINTS]
    return P


def judge(dz):
    """(sev, what, metres) from the drawn ground minus the native ground along a face, or None."""
    dz = dz[~np.isnan(dz)]
    if not len(dz):
        return None
    lo, hi = float(np.percentile(dz, 100 * FACE_SHARE)), float(np.percentile(dz, 100 * (1 - FACE_SHARE)))
    if lo < -S9_SHOW:
        return ('fail' if lo < -S9_SHOW_FAIL else 'finding', 'its foundation shows: the drawn ground', -lo)
    if hi > S9_BURY:
        return ('fail' if hi > S9_BURY_FAIL else 'finding', 'buried: the drawn ground', hi)
    return None


def centres(M, world):
    out = {}
    p = baseline.mpath(M, f'native_settlements_{world}.tsv')   # (the plan's own where it wrote one: D147)
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip('\n').split('\t')
        if len(f) > 6 and f[0] != 'id' and not f[0].startswith('#'):
            try:
                out[f[0]] = np.array([float(f[2]), float(f[3])])
            except ValueError:
                pass
    return out


def s9(M, scene, W, lib, ground='coarse', log=print):
    r = rules.Result('S9' if ground == 'coarse' else 'S9f', f"a native wall's outer face on the {ground} ground against its own scene's ground "
                     f"(foundation shows over {S9_SHOW:g} m, buried over {S9_BURY:g} m; worst fifth)")
    G = grounds.coarse(M, scene) if ground == 'coarse' else grounds.fine(M, scene)
    C = centres(M, scene)
    scenes = dict(baseline.settlements(M, scene))
    native, frames = {}, {}
    seen = set()
    for k, row in enumerate(W.rows[:getattr(W, 'n_base', len(W.rows))]):
        sid, name = row[3], row[5]
        if sid not in scenes or (rules.OWNERS[0] is not None and sid not in rules.OWNERS[0]) or rules.is_copy(row) or not WALL.search(name) or WALL_NOT.search(name):
            continue
        x, y, z = (float(v) for v in W.M[k][:, 3])
        dup = (sid, name, round(x, 1), round(y, 1), round(z, 1))
        if dup in seen:
            continue                                      # (a wall piece listed twice at one spot: judged once)
        seen.add(dup)
        r.cov['eligible'] += 1
        if sid not in native:
            _, sd = baseline.scene_dir(scenes[sid])
            F = baseline.root_frame(M, scene, sid)
            native[sid] = baseline.native_ground(sd) if (sd and F is not None) else None
            frames[sid] = (F, np.linalg.inv(F)) if F is not None else None
        GN, fr = native[sid], frames[sid]
        if GN is None or fr is None or sid not in C:
            r.cant(f'{name} ({sid})', f'({x:.0f},{y:.0f})', 'no native scene ground or root frame for its settlement', key=row[2])
            continue
        meta, meshes = W.shapes[int(W.shape[k])]
        T = lib.shape(meta, list(meshes) if meshes else None)
        if not len(T):
            r.cant(f'{name} ({sid})', f'({x:.0f},{y:.0f})', f'{meta}: no mesh in the library', key=row[2])
            continue
        V = T.reshape(-1, 3) @ W.M[k][:, :3].T + W.M[k][:, 3]
        P = face_points(V, C[sid])
        F, Fi = fr
        Q = Fi @ np.stack([P[:, 0], P[:, 1], np.zeros(len(P)), np.ones(len(P))])
        dz = G.at(P[:, 0], P[:, 1]) - (GN.at(Q[0], Q[1]) + F[2, 3])
        if np.isnan(dz).all():
            r.cant(f'{name} ({sid})', f'({x:.0f},{y:.0f})', 'its face is off its own scene or the world', key=row[2])
            continue
        r.cov['judged'] += 1
        j = judge(dz)
        if j:
            r.add(j[0], f'{name} ({sid})', f'({x:.0f},{y:.0f},{z:.1f})',
                  f"{j[1]} {j[2]:.1f} m {'under' if 'shows' in j[1] else 'over'} its own scene's ground at its outer face "
                  f"(worst fifth of {int((~np.isnan(dz)).sum())} points {FACE_OUT:g} m out)", key=row[2])
    return r
