"""Wayside carpentry (R-127 asset 8): run-time assets made as a carpenter makes them, without Blender.

    python -I tools/assets/models/carpentry.py <out dir> [name ...]      (no name: every asset)
    python -I tools/assets/models/carpentry.py --contract                (its rows of tools/assets/asset_contract.tsv)

Writes <out>/<name>.json in CustomAssets.cs's schema (assetlib.Asset.write's: parts per native material, lods, a box
hull, footprint, anchors). What the October models lacked, and this kit has:
- every timber is a chamfered, slightly tapered and bowed baulk with its grain along its length (the UVs follow the
  piece, not a box projection), a random place on the texture for each piece, and end grain on its ends
  (native's `plank_end` sheet);
- joints are drawn: halved laps stand proud, tenons come through with their pegs, braces are let in;
- authored detail levels: pegs, nails and sheets drop first, chamfers at 120 m, small pieces at 400 m.

Front is -y (the catalogue's convention). Ground at z = 0; earth-fast posts go 0.9 m down. UV v runs down the image
(the packs' own convention; SkyMarkers.cs draws its image that way).
"""
import json
import math
import os
import sys

import numpy as np

# key: (native material, fallbacks, metres a repeat, grain axis: 'u', 'v' or None for a sheet read by rectangle)
MATERIALS = {
    'oak': ('plank_b2', ['plank_b', 'planks_3', 'interior_wood_a'], 1.5, 'u'),
    'oak_dark': ('plank_b', ['plank_b2', 'planks_3'], 1.5, 'u'),
    'board': ('interior_wood_a', ['plank_b2', 'plank_b'], 2.0, 'v'),
    'end': ('plank_end', ['plank_b2'], 1.0, None),
    'iron': ('crude_iron', ['metal', 'siege_metal'], 1.0, 'u'),
    'paper': ('books_pens_a', ['kitchen'], 1.0, None),
}
# plank_end: squares inside one sawn round, on the sheet's own middle line (so a flipped v reads the same round)
END_PATCHES = ((0.15, 0.50, 0.055), (0.20, 0.50, 0.06), (0.175, 0.49, 0.07))
# books_pens_a: (u0, v0, u1, v1) of its loose sheets
SHEETS = {
    'blank': (0.42, 0.515, 0.555, 0.725), 'page': (0.65, 0.635, 0.89, 0.985), 'figure': (0.335, 0.755, 0.53, 0.985),
    'written': (0.55, 0.26, 0.745, 0.485), 'bordered': (0.34, 0.26, 0.535, 0.49),
}
LOD_DIST = (40.0, 120.0, 400.0)
FOOT_KINDS = 'abc'
FOOT_PREFABS = {'a': 'rock_new_green_c', 'b': 'rock_new_green_b', 'c': 'rock_new_green_a'}   # CustomAssets.EffectPrefabs' stone_<k>


def _unit(v):
    v = np.asarray(v, float)
    n = np.linalg.norm(v)
    return v / n if n > 1e-9 else v


class Kit:
    def __init__(self, name, height, seed=1):
        self.name, self.height = name, height
        self.rng = np.random.default_rng(seed)
        self.tris = {}          # (lod lo, lod hi, key) -> [(3 corners x (pos 3, normal 3, uv 2))]
        self.hull = []          # boxes: (centre, half sizes, yaw)
        self.anchors = []
        self.footprint = []
        self.base = []          # contact points at z = 0 (the inspector's base ring)

    # ---- low level ------------------------------------------------------------------------------------------------

    def _add(self, key, lod, p, uv, n=None, out=None):
        """One triangle; its normal from its winding unless given (three normals). out: a point the face must look away from."""
        p = np.asarray(p, float)
        fn = np.cross(p[1] - p[0], p[2] - p[0])
        L = np.linalg.norm(fn)
        if L < 1e-12:
            return
        fn /= L
        uv = np.asarray(uv, float)
        if out is not None and np.dot(fn, p.mean(0) - np.asarray(out, float)) < 0:
            p, uv, fn = p[::-1], uv[::-1], -fn
            if n is not None:
                n = np.asarray(n, float)[::-1]
        nn = np.tile(fn, (3, 1)) if n is None else np.asarray(n, float)
        lo, hi = lod if isinstance(lod, tuple) else (0, lod)
        self.tris.setdefault((lo, hi, key), []).append(np.concatenate([p, nn, uv], 1))

    def _quad(self, key, lod, p, uv, out=None, n=None):
        for a, b, c in ((0, 1, 2), (0, 2, 3)):
            self._add(key, lod, [p[a], p[b], p[c]], [uv[a], uv[b], uv[c]], None if n is None else [n[a], n[b], n[c]], out)

    # ---- pieces ---------------------------------------------------------------------------------------------------

    def timber(self, key, p0, p1, w, h, face=(0, -1, 0), chamfer=0.012, taper=1.0, bow=0.0, tip0=None, tip1=None, lod=3,
               end='end', simple_from=2, caps=(True, True)):
        """A baulk from p0 to p1: w across, h along `face` (made square to the axis). chamfer: the arris taken off;
        taper: the far end's size; bow: how far its middle stands off the line (across); tip0 / tip1: (length, size) of
        a worked end (a weathered point, a chamfered arm end). From detail level `simple_from` it is a plain box."""
        p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
        a = _unit(p1 - p0)
        L = float(np.linalg.norm(p1 - p0))
        t = np.asarray(face, float)
        t = t - np.dot(t, a) * a
        if np.linalg.norm(t) < 1e-6:
            t = np.cross(a, (1.0, 0.0, 0.0))
        t = _unit(t)
        s = np.cross(a, t)
        mat, _, tile, grain = MATERIALS[key]
        u0, v0 = self.rng.random(2)
        lo, hi = lod if isinstance(lod, tuple) else (0, lod)

        def build(lod_range, c, segs, tips):
            ring = [(w / 2 - c, -h / 2), (w / 2, -h / 2 + c), (w / 2, h / 2 - c), (w / 2 - c, h / 2), (-w / 2 + c, h / 2), (-w / 2, h / 2 - c),
                    (-w / 2, -h / 2 + c), (-w / 2 + c, -h / 2)] if c > 0 else [(w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2), (-w / 2, -h / 2)]
            ring = np.array(ring)
            per = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.roll(ring, -1, 0) - ring, axis=1))])
            st = []                                                    # (d, size)
            if tips and tip0:
                st.append((0.0, tip0[1]))
                st.append((tip0[0], 1.0))
            else:
                st.append((0.0, 1.0))
            d0, d1 = (tip0[0] if tips and tip0 else 0.0), L - (tip1[0] if tips and tip1 else 0.0)
            for k in range(1, segs):
                st.append((d0 + (d1 - d0) * k / segs, 1.0))
            if tips and tip1:
                st.append((d1, 1.0))
                st.append((L, tip1[1]))
            else:
                st.append((L, 1.0))
            rings = []
            for d, size in st:
                f = d / L
                sc = size * (1.0 + (taper - 1.0) * f)
                c0 = p0 + a * d + s * (bow * math.sin(math.pi * f))
                rings.append((d, c0, [c0 + s * (x * sc) + t * (y * sc) for x, y in ring]))
            n = len(ring)
            for (da, ca, ra), (db, cb, rb) in zip(rings[:-1], rings[1:]):
                for k in range(n):
                    k2 = (k + 1) % n
                    pa, pb = per[k], per[k + 1]
                    if grain == 'v':
                        uv = [(pa / tile + u0, da / tile + v0), (pb / tile + u0, da / tile + v0), (pb / tile + u0, db / tile + v0), (pa / tile + u0, db / tile + v0)]
                    else:
                        uv = [(da / tile + u0, pa / tile + v0), (da / tile + u0, pb / tile + v0), (db / tile + u0, pb / tile + v0), (db / tile + u0, pa / tile + v0)]
                    self._quad(key, lod_range, [ra[k], ra[k2], rb[k2], rb[k]], uv, out=(ca + cb) / 2)
            m = max(w, h) / 2
            for which, (d, c0, r) in ((0, rings[0]), (1, rings[-1])):
                if not caps[which]:
                    continue
                ek = end if end in MATERIALS else key
                if MATERIALS[ek][3] is None:
                    eu, ev, eh = END_PATCHES[int(self.rng.integers(len(END_PATCHES)))]
                    cuv = lambda q: (eu + eh * np.dot(q - c0, s) / m, ev + eh * np.dot(q - c0, t) / m)   # noqa: E731
                else:
                    cuv = lambda q: (np.dot(q - c0, s) / tile + u0, np.dot(q - c0, t) / tile + v0)        # noqa: E731
                inner = p0 + a * (L / 2)
                for k in range(n):
                    k2 = (k + 1) % n
                    self._add(ek, lod_range, [c0, r[k], r[k2]], [cuv(c0), cuv(r[k]), cuv(r[k2])], out=inner)

        top = min(hi, simple_from - 1)
        if lo <= top:
            build((lo, top), chamfer, 3 if abs(bow) > 1e-6 else 1, True)
        if hi >= simple_from:
            build((max(lo, simple_from), hi), 0.0, 1, False)

    def slab(self, key, profile, y0, y1, lod=3):
        """A board cut to a profile: the polygon `profile` in (x, z), run from y0 to y1. Its grain runs along each face of the
        profile (a weatherboard: from eave to ridge)."""
        mat, _, tile, grain = MATERIALS[key]
        u0, v0 = self.rng.random(2)
        pr = [np.array([x, 0.0, z]) for x, z in profile]
        cen = sum(pr) / len(pr) + np.array([0.0, (y0 + y1) / 2, 0.0])
        ya, yb = np.array([0.0, y0, 0.0]), np.array([0.0, y1, 0.0])
        run = 0.0
        for k in range(len(pr)):
            a, b = pr[k], pr[(k + 1) % len(pr)]
            L = float(np.linalg.norm(b - a))
            g0, g1, c0, c1 = run / tile + v0, (run + L) / tile + v0, y0 / tile + u0, y1 / tile + u0
            uv = [(c0, g0), (c1, g0), (c1, g1), (c0, g1)] if grain == 'v' else [(g0, c0), (g0, c1), (g1, c1), (g1, c0)]
            self._quad(key, lod, [a + ya, a + yb, b + yb, b + ya], uv, out=cen)
            run += L
        for yy in (ya, yb):
            for k in range(1, len(pr) - 1):
                tri = [pr[0] + yy, pr[k] + yy, pr[k + 1] + yy]
                self._add(key, lod, tri, [(q[0] / tile + u0, q[2] / tile + v0) for q in tri], out=cen)

    def peg(self, p, direction, r=0.014, length=0.03, key='oak_dark', lod=0, sides=6):
        """A trenail's head standing out of a face at p."""
        a = _unit(direction)
        ref = (0.0, 0.0, 1.0) if abs(a[2]) < 0.9 else (1.0, 0.0, 0.0)
        s = _unit(np.cross(a, ref))
        t = np.cross(a, s)
        p = np.asarray(p, float)
        u0, v0 = self.rng.random(2)
        ring = [(math.cos(2 * math.pi * k / sides), math.sin(2 * math.pi * k / sides)) for k in range(sides)]
        b = [p + (s * x + t * y) * r for x, y in ring]
        e = [p + a * length + (s * x + t * y) * r * 0.85 for x, y in ring]
        nr = [_unit(s * x + t * y) for x, y in ring]
        for k in range(sides):
            k2 = (k + 1) % sides
            self._quad(key, lod, [b[k], b[k2], e[k2], e[k]], [(u0, v0), (u0 + 0.02, v0), (u0 + 0.02, v0 + 0.02), (u0, v0 + 0.02)], out=p + a * (length / 2),
                       n=[nr[k], nr[k2], nr[k2], nr[k]])
            eu, ev, eh = END_PATCHES[0]
            self._add('end', lod, [p + a * length, e[k], e[k2]], [(eu, ev), (eu + eh * ring[k][0], ev + eh * ring[k][1]), (eu + eh * ring[k2][0], ev + eh * ring[k2][1])], out=p)

    def nail(self, p, direction, r=0.009, lod=0):
        """A forged nail's head: a low four-sided point."""
        a = _unit(direction)
        ref = (0.0, 0.0, 1.0) if abs(a[2]) < 0.9 else (1.0, 0.0, 0.0)
        s = _unit(np.cross(a, ref))
        t = np.cross(a, s)
        p = np.asarray(p, float)
        c = [p + (s * x + t * y) * r for x, y in ((1, 1), (-1, 1), (-1, -1), (1, -1))]
        apex = p + a * (r * 0.7)
        u0, v0 = self.rng.random(2)
        for k in range(4):
            self._add('iron', lod, [apex, c[k], c[(k + 1) % 4]], [(u0, v0), (u0 + 0.01, v0), (u0, v0 + 0.01)], out=p - a * 0.01)

    def sheet(self, which, centre, w, h, normal=(0, -1, 0), turn=0.0, curl=0.012, lod=1, nails=True):
        """A pinned sheet w x h on a face: its foot curls off the board. turn: radians it hangs askew."""
        n = _unit(normal)
        up = np.array([0.0, 0.0, 1.0])
        right = _unit(np.cross(up, n))                                   # the reader's right is the face's left: flipped below
        right = -right
        ct, st = math.cos(turn), math.sin(turn)
        r2, u2 = right * ct + up * st, up * ct - right * st
        c = np.asarray(centre, float) + n * 0.004
        ua, va, ub, vb = SHEETS[which]
        rows = ((h / 2, 0.0, va), (-h * 0.15, 0.0, va + (vb - va) * 0.65), (-h / 2, curl, vb))
        for (ya, oa, v_a), (yb, ob, v_b) in zip(rows[:-1], rows[1:]):
            p = [c - r2 * (w / 2) + u2 * ya + n * oa, c + r2 * (w / 2) + u2 * ya + n * oa, c + r2 * (w / 2) + u2 * yb + n * ob, c - r2 * (w / 2) + u2 * yb + n * ob]
            self._quad('paper', lod, p, [(ua, v_a), (ub, v_a), (ub, v_b), (ua, v_b)], out=c - n)
        if nails:
            self.nail(c + u2 * (h / 2 - 0.02) + n * 0.001, n, r=0.007)

    def hull_box(self, sx, sy, sz, at=(0, 0, 0), rz=0.0):
        self.hull.append((np.asarray(at, float) + (0, 0, sz / 2), (sx / 2, sy / 2, sz / 2), rz))

    def anchor(self, name, at, yaw=0.0, scale=None):
        self.anchors.append((name, tuple(float(v) for v in at), float(yaw)) + ((float(scale),) if scale else ()))

    def footing(self, x, y, r=0.2, n=3):
        """Packing stones round an earth-fast post: native stones (CustomAssets' fx_stone_a/b/c anchors: rock_new_green_c, _b,
        _a) at a third of their size, partly in the ground, as a post is wedged when its hole is filled."""
        a0 = float(self.rng.uniform(0, 2 * math.pi))
        for k in range(n):
            a = a0 + 2 * math.pi * k / n + float(self.rng.uniform(-0.35, 0.35))
            d = r + float(self.rng.uniform(-0.02, 0.05))
            sc = (0.42, 0.36, 0.3)[k % 3] * float(self.rng.uniform(0.9, 1.1))
            self.anchor(f'fx_stone_{FOOT_KINDS[k % 3]}', (x + d * math.cos(a), y + d * math.sin(a), -0.07), yaw=float(self.rng.uniform(0, 6.28)), scale=sc)

    def earthfast(self, x, y, r=0.1):
        """A post stands in the ground here: a contact point of the base ring."""
        self.base.append([round(x, 3), round(y, 3)])

    # ---- output ---------------------------------------------------------------------------------------------------

    def parts(self, lod):
        by = {}
        for (lo, hi, key), tl in self.tris.items():
            if lo <= lod <= hi:
                by.setdefault(MATERIALS[key][0], [key, []])[1].extend(tl)
        out = []
        for mat in sorted(by):
            key, tl = by[mat]
            a = np.round(np.concatenate(tl, 0), 4) + 0.0                 # (+ 0.0: no negative zeros in the file)
            a, idx = np.unique(a, axis=0, return_inverse=True)             # corners two triangles share are written once
            out.append({'material': mat, 'fallbacks': MATERIALS[key][1], 'v': [float(x) for x in a[:, :3].ravel()],
                        'n': [float(x) for x in a[:, 3:6].ravel()], 'uv': [float(x) for x in a[:, 6:8].ravel()],
                        'i': [int(k) for k in np.asarray(idx).ravel()]})
        return out

    def triangles(self, lod):
        return sum(len(tl) for (lo, hi, _), tl in self.tris.items() if lo <= lod <= hi)

    def bounds(self):
        a = np.concatenate([np.concatenate(tl, 0)[:, :3] for (lo, _, _), tl in self.tris.items() if lo == 0], 0)
        return a.min(0), a.max(0)

    def asset(self):
        cv, ci = [], []
        for c, (hx, hy, hz), rz in self.hull:
            cs, sn = math.cos(rz), math.sin(rz)
            pts = [(c[0] + cs * x * hx - sn * y * hy, c[1] + sn * x * hx + cs * y * hy, c[2] + z * hz) for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
            for q in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)):
                for k in (q[0], q[1], q[2], q[0], q[2], q[3]):
                    ci.append(len(cv) // 3)
                    cv.extend(round(v, 4) for v in pts[k])
        lods = [self.parts(k) for k in range(4)]
        return {'name': self.name, 'height': self.height, 'footprint': self.footprint, 'base': self.base, 'parts': lods[0],
                'lods': [{'dist': d, 'parts': p} for d, p in zip(LOD_DIST, lods[1:])], 'lod_triangles': [self.triangles(k) for k in range(4)],
                'collision': {'v': cv, 'i': ci},
                'anchors': [dict({'name': a[0], 'x': round(a[1][0], 3), 'y': round(a[1][1], 3), 'z': round(a[1][2], 3), 'yaw': round(a[2], 4)},
                                 **({'scale': round(a[3], 3)} if len(a) > 3 else {})) for a in self.anchors]}

    def write(self, out_dir):
        os.makedirs(out_dir, exist_ok=True)
        a = self.asset()
        with open(os.path.join(out_dir, self.name + '.json'), 'w', encoding='utf-8', newline='\n') as fh:
            json.dump(a, fh, separators=(',', ':'))
        print(f"ASSET {self.name}: LOD triangles {a['lod_triangles']}, collision {len(a['collision']['i']) // 3} triangles, {len(self.anchors)} anchors")
        return a


# ------------------------------------------------------------------------------------------------------------ the pieces

def _post(K, x, y, top, w=0.2, h=0.18, key='oak', point=0.07, lod=3, taper=0.92, bow=0.012, face=(0, -1, 0), lean=(0.0, 0.0)):
    """An earth-fast post, 0.9 m in the ground, its head worked to a low weathering point."""
    K.timber(key, (x, y, -0.9), (x + lean[0], y + lean[1], top), w, h, face=face, chamfer=0.018, taper=taper, bow=bow, tip1=(point, 0.55), lod=lod)
    K.earthfast(x, y)


def _weather_roof(K, half, z_eave, z_ridge, depth, y0=0.0, key='board', thick=0.036, lod=2):
    """Two weatherboards from the eaves up to a ridge over x = 0, `depth` deep (y), with a ridge roll."""
    L = math.hypot(half, z_ridge - z_eave)
    drop = thick * L / half                                              # the board's depth on the plumb cut at the ridge
    px, pz = thick * (z_ridge - z_eave) / L, -thick * half / L           # its thickness, square to its face, at the eave
    for sx in (-1, 1):
        # top at the eave, top at the ridge, underside at the ridge (a plumb mitre: the two boards meet on x = 0), underside at the eave
        K.slab(key, [(sx * half, z_eave), (0.0, z_ridge), (0.0, z_ridge - drop), (sx * (half - px), z_eave + pz)], y0 - depth / 2, y0 + depth / 2, lod=lod)
    K.timber('oak_dark', (0, y0 - depth / 2 - 0.012, z_ridge + 0.006), (0, y0 + depth / 2 + 0.012, z_ridge + 0.006), 0.06, 0.04, face=(0, 0, 1), chamfer=0.014, lod=1)


def wayside_cross(plain=False):
    """A Vlandian wayside cross in oak, as a village carpenter makes one: a chamfered post, the arm halved in and pegged,
    let-in braces, a weatherboard roof from arm tips to head (the roofed cross of the western roads), a small votive box
    with a shelf at breast height. plain: the older kind at a parish bound: no roof or box, leaning, a worked head."""
    name = 'cwe_wayside_cross_plain' if plain else 'cwe_wayside_cross_oak'
    K = Kit(name, 2.7 if plain else 3.17, seed=11 if plain else 7)
    za = 2.02 if plain else 2.3                                          # the arm's middle
    top = 2.62 if plain else 2.98                                        # (roofed: the head carries the ridge)
    lean = (0.05, -0.03) if plain else (0.0, 0.0)
    _post(K, 0, 0, top, w=0.2 if plain else 0.22, h=0.18 if plain else 0.2, lean=lean, point=0.09 if plain else 0.0)
    lx = lean[0] * (za + 0.9) / (top + 0.9)
    ly = lean[1] * (za + 0.9) / (top + 0.9)
    half = 0.52 if plain else 0.62
    # the arm: halved over the post's face, standing 35 mm proud, its ends chamfered back
    K.timber('oak', (lx - half, ly - 0.035, za - (0.02 if plain else 0.0)), (lx + half, ly - 0.035, za + (0.02 if plain else 0.0)), 0.15, 0.17, face=(0, 0, 1),
             chamfer=0.016, tip0=(0.035, 0.8), tip1=(0.035, 0.8), bow=0.006, lod=3)
    for dx, dz in ((-0.045, 0.04), (0.045, -0.04)):
        K.peg((lx + dx, ly - 0.035 - 0.075, za + dz), (0, -1, 0))
    if not plain:
        # braces let into post and arm
        for sx in (-1, 1):
            K.timber('oak', (sx * 0.085, -0.02, 1.86), (sx * 0.43, -0.02, za - 0.07), 0.07, 0.075, face=(0, -1, 0), chamfer=0.008, lod=1)
            K.peg((sx * 0.105, -0.02 - 0.035, 1.895), (0, -1, 0), r=0.011)
            K.peg((sx * 0.405, -0.02 - 0.035, za - 0.105), (0, -1, 0), r=0.011)
        # the roof: its ridge a hand over the post's head, the head cut to the roof's pitch under it
        zr, ze, hr = top + 0.15, za + 0.1, half + 0.1
        _weather_roof(K, hr, ze, zr, 0.32, y0=-0.02)
        under = zr - 0.036 * math.hypot(hr, zr - ze) / hr
        K.slab('oak', [(-0.1, top - 0.004), (0.1, top - 0.004), (0.1, under - 0.1 * (zr - ze) / hr + 0.004), (0.0, under + 0.004),
                       (-0.1, under - 0.1 * (zr - ze) / hr + 0.004)], -0.09, 0.09, lod=1)
        # the roof's bearers: short blocks on the arm's ends
        for sx in (-1, 1):
            for dy in (-0.1, 0.07):
                K.nail((sx * (half - 0.03), -0.02 + dy, za + 0.1 + 0.13 * 0.59 + 0.022), (sx * 0.59, 0, 0.81))
                K.nail((sx * 0.07, -0.02 + dy, top + 0.15 - 0.07 * 0.59 / 0.81 + 0.002), (sx * 0.59, 0, 0.81))
        # the votive box: a back board, cheeks, a pent roof and a shelf, nailed to the post's face
        y, zb = -0.09, 1.3
        y = -0.1
        K.timber('oak_dark', (0, y - 0.012, zb), (0, y - 0.012, zb + 0.36), 0.26, 0.022, chamfer=0.004, lod=1, end=None)
        K.timber('oak', (0, y - 0.04, zb + 0.05), (0, y - 0.04, zb + 0.27), 0.028, 0.02, chamfer=0.004, lod=0, end=None)
        K.timber('oak', (-0.055, y - 0.045, zb + 0.2), (0.055, y - 0.045, zb + 0.2), 0.02, 0.028, face=(0, 0, 1), chamfer=0.004, lod=0, end=None)
        for sx in (-1, 1):
            K.timber('board', (sx * 0.119, y - 0.09, zb + 0.02), (sx * 0.119, y - 0.09, zb + 0.3), 0.022, 0.14, face=(0, -1, 0), chamfer=0.004, lod=1, end=None)
            K.timber('board', (sx * 0.2, y - 0.1, zb + 0.27), (sx * 0.008, y - 0.1, zb + 0.42), 0.24, 0.02, face=(sx * 0.15, 0, 0.192), chamfer=0.004, lod=1, end=None)
        K.timber('oak', (-0.17, y - 0.11, zb + 0.012), (0.17, y - 0.11, zb + 0.012), 0.2, 0.03, face=(0, 0, 1), chamfer=0.006, lod=1)
        for sx in (-1, 1):
            K.nail((sx * 0.08, y - 0.024, zb + 0.3), (0, -1, 0), r=0.006)
    K.footing(0, 0, r=0.21)
    K.hull_box(0.24, 0.24, top, at=(lx / 2, ly / 2, 0))
    K.hull_box(2 * half, 0.18, 0.2, at=(lx, ly - 0.03, za - 0.1))
    K.footprint = [[-0.35, -0.35], [0.35, -0.35], [0.35, 0.35], [-0.35, 0.35]]
    K.anchor('use_pray', (0, -1.3, 0), yaw=0.0)
    return K


def _arm(K, origin, yaw, z, length=0.95, key='oak', lod=2, anchor=None):
    """A finger board: tenoned through the post and pegged, its far end cut to a point, its lower edge chamfered."""
    d = np.array([math.cos(yaw), math.sin(yaw), 0.0])
    side = np.array([-d[1], d[0], 0.0])
    o = np.array([origin[0], origin[1], 0.0])
    a0, a1 = o - d * 0.17 + (0, 0, z), o + d * length + (0, 0, z)
    K.timber(key, a0, a1 - d * 0.16, 0.034, 0.2, face=(0, 0, 1), chamfer=0.006, lod=lod, end=None, caps=(True, False), simple_from=3)
    # the point: the board's last hand drawn to its middle
    K.timber(key, a1 - d * 0.16, a1, 0.034, 0.2, face=(0, 0, 1), chamfer=0.006, taper=0.12, lod=lod, end=None, caps=(False, True), simple_from=3)
    # the tenon's wedge through the stub behind the post, and two pegs through the post's cheek
    K.timber('oak_dark', a0 + d * 0.035 - (0, 0, 0.075), a0 + d * 0.035 + (0, 0, 0.075), 0.022, 0.03, face=tuple(d), chamfer=0.004, lod=0, taper=0.6)
    for dz in (-0.05, 0.05):
        for sg in (-1, 1):
            K.peg(o + (0, 0, z + dz) + side * (sg * 0.085), side * sg, r=0.009, length=0.018)
    if anchor:
        mid = o + d * (0.12 + (length - 0.12) / 2)
        K.anchor(anchor, (mid[0], mid[1], z), yaw=yaw)


def signpost(arms=((0.2, 2.5), (2.3, 2.2), (4.1, 1.9)), name='cwe_signpost_oak'):
    """A fingerpost at a fork: a stout chamfered oak post with a weathering cap, three boards tenoned through and wedged,
    each cut to a point (the names are decals on `board_1-3`, as on cwe_signpost)."""
    K = Kit(name, 3.05, seed=23)
    K.timber('oak', (0, 0, -0.9), (0, 0, 2.86), 0.17, 0.17, chamfer=0.02, taper=0.94, bow=0.008, lod=3)
    K.earthfast(0, 0)
    # the cap: a square board with a low point over it, shedding rain off the end grain
    K.timber('oak_dark', (0, 0, 2.86), (0, 0, 2.9), 0.25, 0.25, chamfer=0.008, lod=1, end=None)
    K.timber('oak_dark', (0, 0, 2.9), (0, 0, 2.99), 0.25, 0.25, chamfer=0.0, taper=0.08, lod=1, end=None, caps=(False, True))
    for k, (yaw, z) in enumerate(arms):
        _arm(K, (0, 0), yaw, z, anchor=f'board_{k + 1}')
    K.footing(0, 0, r=0.19)
    K.hull_box(0.22, 0.22, 2.9)
    K.footprint = [[-0.3, -0.3], [0.3, -0.3], [0.3, 0.3], [-0.3, 0.3]]
    return K


def signpost_post():
    """The fingerpost's post alone (Signposts.cs hangs an arm a road)."""
    K = signpost(arms=(), name='cwe_signpost_post')
    return K


def signpost_arm():
    """One finger board, pointing +y from the post's axis at its origin, its middle at z = 0."""
    K = Kit('cwe_signpost_arm', 0.2, seed=29)
    _arm(K, (0, 0), math.pi / 2, 0.0, lod=3, anchor='board')
    return K


def notice_board():
    """A town's notice board: two earth-fast posts, rails tenoned through and pegged, a face of five boards, a pent roof of
    lapped boards on bearers, sheets nailed up as they come."""
    K = Kit('cwe_notice_board_timber', 2.55, seed=31)
    hx = 0.78
    for sx in (-1, 1):
        _post(K, sx * hx, 0, 2.2, w=0.13, h=0.13, point=0.0, bow=0.006 * sx, face=(0, -1, 0), taper=0.96)
    # rails: through the posts, their ends standing 6 cm out with a peg
    for z in (0.98, 1.98):
        K.timber('oak', (-hx - 0.13, 0, z), (hx + 0.13, 0, z), 0.07, 0.085, face=(0, 0, 1), chamfer=0.008, tip0=(0.02, 0.8), tip1=(0.02, 0.8), lod=2)
        for sx in (-1, 1):
            K.peg((sx * hx, -0.065, z), (0, -1, 0), r=0.01)
    # the face: five boards of uneven width, a finger apart, nailed to the rails' front
    widths = (0.27, 0.31, 0.24, 0.3, 0.26)
    x = -sum(widths) / 2 - 0.012
    for k, wd in enumerate(widths):
        zt = 2.06 + (0.012, -0.008, 0.015, 0.0, -0.012)[k]
        K.timber('board', (x + wd / 2, -0.048, 0.9), (x + wd / 2, -0.048, zt), wd - 0.006, 0.026, face=(0, -1, 0),
                 chamfer=0.004, lod=1, end=None)
        for z in (0.98, 1.98):
            for dx in (-wd * 0.28, wd * 0.28):
                K.nail((x + wd / 2 + dx, -0.062, z), (0, -1, 0), r=0.006)
        x += wd + 0.006
    K.timber('board', (0, -0.04, 0.9), (0, -0.04, 2.06), 1.38, 0.02, face=(0, -1, 0), chamfer=0.0, lod=(2, 3), end=None, simple_from=2)
    # the roof: a ridge piece on the posts, two bearers, four lapped boards a side
    zr = 2.2
    for sx in (-1, 1):
        K.timber('oak', (sx * hx, -0.3, zr - 0.02), (sx * hx, 0.3, zr - 0.02), 0.07, 0.08, face=(0, 0, 1), chamfer=0.008, tip0=(0.03, 0.7), tip1=(0.03, 0.7), lod=1)
        K.timber('oak', (sx * hx, 0, zr + 0.02), (sx * hx, 0, zr + 0.2), 0.07, 0.07, face=(0, -1, 0), chamfer=0.008, lod=1)
    K.timber('oak', (-hx - 0.2, 0, zr + 0.2), (hx + 0.2, 0, zr + 0.2), 0.07, 0.07, face=(0, 0, 1), chamfer=0.01, lod=2)
    for sy in (-1, 1):
        for k in range(4):
            # each board lies along the ridge, lapping the one below
            y0, z0 = sy * (0.36 - 0.092 * k), zr + 0.035 + 0.058 * k
            y1, z1 = sy * (0.36 - 0.092 * k - 0.13), zr + 0.035 + 0.058 * k + 0.082
            jig = float(K.rng.uniform(-0.03, 0.03))
            K.timber('board', (-hx - 0.27 + jig, (y0 + y1) / 2, (z0 + z1) / 2 + 0.03), (hx + 0.27 + jig, (y0 + y1) / 2, (z0 + z1) / 2 + 0.03), 0.02, 0.155,
                     face=(0, y1 - y0, z1 - z0), chamfer=0.004, lod=1, end=None)
        K.timber('board', (-hx - 0.27, sy * 0.19, zr + 0.17), (hx + 0.27, sy * 0.19, zr + 0.17), 0.02, 0.44, face=(0, -sy * 0.36, 0.27), chamfer=0.0,
                 lod=(2, 3), end=None, simple_from=2)
    K.timber('oak_dark', (-hx - 0.29, 0, zr + 0.315), (hx + 0.29, 0, zr + 0.315), 0.06, 0.05, face=(0, 0, 1), chamfer=0.012, lod=1)
    # the sheets
    for which, cx, cz, w, h, turn in (('written', -0.42, 1.66, 0.2, 0.25, 0.03), ('blank', -0.12, 1.72, 0.17, 0.24, -0.05), ('bordered', 0.2, 1.62, 0.22, 0.27, 0.02),
                                      ('figure', 0.47, 1.7, 0.18, 0.22, -0.04), ('page', -0.3, 1.3, 0.21, 0.28, 0.06), ('written', 0.33, 1.27, 0.17, 0.2, -0.02),
                                      ('blank', 0.02, 1.36, 0.13, 0.17, 0.09)):
        K.sheet(which, (cx, -0.062, cz), w, h, turn=turn)
    K.hull_box(2 * hx + 0.2, 0.2, 2.2)
    K.hull_box(2 * hx + 0.6, 0.8, 0.3, at=(0, 0, 2.2))
    K.footprint = [[-hx - 0.3, -0.42], [hx + 0.3, -0.42], [hx + 0.3, 0.42], [-hx - 0.3, 0.42]]
    K.anchor('read', (0, -1.1, 0), yaw=0.0)
    K.anchor('board', (0, -0.07, 1.5), yaw=0.0)
    return K


ASSETS = {
    'wayside_cross_oak': wayside_cross,
    'wayside_cross_plain': lambda: wayside_cross(plain=True),
    'signpost_oak': signpost,
    'signpost_post': signpost_post,
    'signpost_arm': signpost_arm,
    'notice_board_timber': notice_board,
}


CONTRACT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'asset_contract.tsv')
CONTRACT_HEAD = ('name', 'kind', 'route', 'uses', 'aabb', 'footprint', 'base_ring', 'burial_m', 'max_slope_deg', 'habitat', 'in_water', 'scale',
                 'lod_dist_m', 'lod_triangles', 'texture_mb')
# kind, habitat, the slope it may stand on (an earth-fast post takes any ground a cart road takes; the board wants a level yard)
CONTRACT_KIND = {'wayside_cross_oak': ('marker', 'roadside,dry', 20), 'wayside_cross_plain': ('marker', 'roadside,dry', 20), 'signpost_oak': ('marker', 'roadside,dry', 20),
                 'signpost_post': ('marker', 'roadside,dry', 20), 'signpost_arm': ('part', 'on cwe_signpost_post', 0), 'notice_board_timber': ('marker', 'settlement gate,dry', 8)}


def contract_rows():
    """One row an asset for tools/assets/asset_contract.tsv (ASSET_PLAN section 2): what the inspector needs to judge a placement.
    base_ring: where it touches the ground at z = 0 (its posts); burial: how far it goes below z = 0; texture_mb 0: native materials only."""
    rows = []
    for n, fn in ASSETS.items():
        K = fn()
        lo, hi = K.bounds()
        kind, habitat, slope = CONTRACT_KIND[n]
        uses = sorted({MATERIALS[k][0] for (_, _, k) in K.tris} | {FOOT_PREFABS[a[0][-1]] for a in K.anchors if a[0].startswith('fx_stone_')})
        fmt = lambda pts: ';'.join(f'{x:g},{y:g}' for x, y in pts) or '-'   # noqa: E731
        rows.append((K.name, kind, 'C', ','.join(uses), ' '.join(f'{v:.3f}' for v in list(lo) + list(hi)), fmt(K.footprint), fmt(K.base), '0.00' if kind == 'part' else f'{max(0.0, -lo[2]):.2f}',
                     str(slope), habitat, 'no', '1', ','.join(f'{d:g}' for d in LOD_DIST), ','.join(str(K.triangles(k)) for k in range(4)), '0'))
    return rows


def write_contract(path=CONTRACT):
    """Writes this kit's rows, keeping every other row of the table."""
    mine = {r[0]: r for r in contract_rows()}
    keep = []
    if os.path.exists(path):
        with open(path, encoding='utf-8') as fh:
            keep = [l.rstrip('\n').split('\t') for l in fh if l.strip() and not l.startswith('#')]
        keep = [r for r in keep if r[0] not in mine and r[0] != 'name']
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# One row an asset we make (roadmap/ASSET_PLAN.md section 2): shape and bounds for the world inspector. Written by the\n'
                 '# asset\'s own script (tools/assets/models/carpentry.py --contract); a test fails a stale row.\n')
        for r in [CONTRACT_HEAD] + sorted(keep + list(mine.values())):
            fh.write('\t'.join(r) + '\n')


def main():
    if sys.argv[1] == '--contract':
        return write_contract(*sys.argv[2:3])
    out = sys.argv[1]
    for n in (sys.argv[2:] or list(ASSETS)):
        ASSETS[n]().write(out)


if __name__ == '__main__':
    main()
