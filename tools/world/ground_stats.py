"""Ground statistics: what the native battle scenes' ground is made of, and whether a built world matches it.

Per texel, following the survey of NATIVE_GROUND_DESIGN.md section 1. A textured layer's flora counts by its
coverage: textured layers composite in slot order, and flora layers take no part. A flora layer (is_flora_layer) counts
by its raw weight. Each mesh counts as density x the summer density_multiplier of its flora kind (flora_kinds.xml):
- small: all short-view flora (view_distance <= 300 m): grass, dry plants, flowers, small rocks;
- big: the large-blade grass among them (bb_radius >= 2 m);
- over: density x bb_radius^2, a screen-area proxy;
- trees: trees (view_distance > 300 m, bb_radius >= 4 m);
- dense / bare: the share of the area whose small-flora density is above 20 / below 5;
- patch: the width of the dense patches, 4 x area / boundary.

The native numbers come from each battle scene's playable area (its navmesh bounding box). The world numbers come
from the written terrain.bin (exactly what the engine reads), per region (the battle scene the campaign map names
at that spot), on land outside the settlements.

Usage:
  python -I ground_stats.py native <module_dir> <scene> [<scene> ...]
  python -I ground_stats.py world <module_dir> <world scene> [--preview name=x,y,size ...] [--margin 3]
  python -I ground_stats.py places <module_dir> <world scene> <x,y,r | settlement:r>   (the per-place gate)
Any mode takes --engine-step: flora counted as the engine places it (a step at 1 - weight_offset on each layer's raw
weight, layer_threshold) instead of linearly in visible weight; native's cached numbers are kept apart.
"""
import io
import json
import math
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
sys.path.insert(0, HERE)
import ground_layers as gl  # noqa: E402
import terrain_bin as tb  # noqa: E402

NL = chr(10)
TAB = chr(9)
STATS_VERSION = 5
WORLD_TEXEL = 3256.0 / 1024   # the whole-map world's weight texel, m (3256 m nodes, 1025 px)
DENSE, BARE = 20.0, 5.0
TREE_BB = 4.0
CONIFER = re.compile(r'spruce|pine|fir|larch|conifer', re.I)

# Offline gate (NATIVE_GROUND_DESIGN.md section 4, Validation 1).
# Roles below role_min of the region are compared in absolute points (their relative error is noise).
GATE = dict(rel=0.25, points=0.10, patch=(0.5, 2.0), role_min=0.10, role_abs=0.03, big_min=2.0, area_km2=1.0, major_km2=5.0)


def scene_obj_dirs(modules):
    return [os.path.join(modules, m, 'SceneObj') for m in ('SandBoxCore', 'SandBox', 'Native', 'NavalDLC')]


def scene_dir(modules, sid):
    return next((os.path.join(d, sid) for d in scene_obj_dirs(modules) if os.path.exists(os.path.join(d, sid, 'scene.xscene'))), None)


_FK = {}


def flora_kinds(modules):
    """{flora kind: dict(vd view distance, dm summer density multiplier, bb summer bb radius, tree flag)} from flora_kinds.xml.
    The tree flag is the engine's 0x400000: such kinds ignore the flora rect, so on a streamed world (FloraStream) only they
    are placed over the whole map; the rest only inside the near square."""
    if modules in _FK:
        return _FK[modules]
    fk = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            var = []
            for sk in k.iter('seasonal_kind'):
                if sk.get('season') == 'summer':
                    var = [(float(v.get('density_multiplier', 1)), float(v.get('bb_radius', 1))) for v in sk.iter('flora_variation')]
            flags = k.find('flags')
            fk[k.get('name')] = dict(vd=float(k.get('view_distance', 0) or 0),
                                     dm=sum(v[0] for v in var) / len(var) if var else 1.0,
                                     bb=sum(v[1] for v in var) / len(var) if var else 1.0,
                                     tree=flags is not None and any(f.get('name') == 'tree' and f.get('value') == 'true' for f in flags.iter('flag')))
    _FK[modules] = fk
    return fk


def layer_meshes(xml, season='summer'):
    """Meshes of one season of a <layer> block: [dict(name, density, colony_r, colony_t, woff)]."""
    s = re.search(r'<%s\b[^>]*>(.*?)</%s>' % (season, season), xml, re.S)
    if not s:
        return []
    out = []
    for m in re.finditer(r'<mesh name="([^"]+)"([^>]*)/>', s.group(1)):
        a = dict(re.findall(r'(\w+)="([^"]*)"', m.group(2)))
        out.append(dict(name=m.group(1), density=float(a.get('density', 0)), colony_r=float(a.get('colony_radius', 0)),
                        colony_t=float(a.get('colony_threshold', 0)), woff=float(a.get('weight_offset', 0.5))))
    return out


# Decor kinds the builder ADDED to our roles (native_ground ROLES, NATIVE_GROUND_DESIGN 9-10): stones and ground litter.
# Left out of OUR layers' flora vectors only -- the palette's and the built world's -- so adding them takes nothing from
# a role's plants; native layers are counted whole, as before (build 44b: leaving rocks out of native's too lowered the
# native density the painter matches to, thinned our dry and meadow patches and left biome_085 bare 17 % vs 3 %).
DECOR = frozenset({'rock_new_green', 'rocks_small', 'ground_rocks_group', 'rock_new_yellow', 'valley_ground_rock_a',
                   'dry_leafs_mix_a', 'tree_forest_beech___mix_branches_a'})


def mesh_vector(meshes, fk, skip=()):
    """Flora of one layer per unit of visible weight: small, big, over, tree (all), conifer, far (shrubs, big rocks);
    the kinds in skip left out (DECOR, for our own layers)."""
    v = dict(small=0.0, big=0.0, over=0.0, tree=0.0, conifer=0.0, far=0.0)
    for m in meshes:
        f = fk.get(m['name'])
        if f is None or m['name'] in skip:
            continue
        d = m['density'] * f['dm']
        if f['vd'] <= 300:
            v['small'] += d
            v['over'] += d * f['bb'] ** 2
            if f['bb'] >= 2.0:
                v['big'] += d
        elif f['bb'] >= TREE_BB:
            v['tree'] += d
            if CONIFER.search(m['name']):
                v['conifer'] += d
        else:
            v['far'] += d
    return v


def visibility(flora_flags, A):
    """[L, ...] raw weights -> how much of each layer shows: coverage for textured layers (slot 0 = 1 underneath,
    flora layers left out of the stack), raw weight for flora layers."""
    fl = np.asarray(flora_flags, bool)
    Ag = np.array(A, dtype=np.float32, copy=True)
    Ag[fl] = 0.0
    Ag[0] = 1.0
    V = gl.coverage(Ag)
    if fl.any():
        V[fl] = np.clip(A[fl], 0, 1)
    return V


ENGINE_STEP = [False]   # --engine-step: flora counted as the engine places it (placed); off = linear in visible weight, as before


def layer_threshold(xml):
    """The weight a layer's meshes need: placement (0x3E6950) keeps a candidate only where the layer's own weight image
    (raw, 0-1) is above 1 - weight_offset (0x3E7044, compared at 0x3E78F6), at full density; a step, no ramp. Mixed
    offsets in one layer: the density-weighted mean (exact for every built layer, all 0.5; native's are mostly uniform)."""
    ms = layer_meshes(xml)
    w = sum(m['density'] for m in ms)
    return float(np.clip(sum((1.0 - m['woff']) * m['density'] for m in ms) / w, 0.0, 1.0)) if w else 0.5


def placed(layers, A, V):
    """What flora_maps should weigh each layer's vector by: V (visible weight, linear) unless ENGINE_STEP, then 1 where the
    layer's raw weight passes its threshold (slot 0 counts as weight 1 everywhere) and 0 elsewhere."""
    if not ENGINE_STEP[0]:
        return V
    thr = np.array([layer_threshold(L['xml']) for L in layers], np.float32).reshape((-1,) + (1,) * (A.ndim - 1))
    R = np.array(A[:len(layers)], dtype=np.float32, copy=True)
    R[0] = 1.0
    return (R > thr).astype(np.float32)


def flora_maps(vecs, V):
    """Per-texel small, big, over, tree from layer vectors and visibility."""
    out = {k: np.zeros(V.shape[1:], np.float32) for k in ('small', 'big', 'over', 'tree')}
    for k, v in enumerate(vecs):
        if v['small'] or v['tree']:
            for key in out:
                if v[key]:
                    out[key] += V[k] * v[key]
    return out


class RegionAcc:
    """Per-region sums of the survey metrics (regions = integer ids)."""

    def __init__(self, n, roles):
        self.n, self.roles = n, roles
        z = lambda: np.zeros(n, np.float64)
        self.area, self.small, self.big, self.over, self.tree = z(), z(), z(), z(), z()
        self.dense, self.bare, self.edge = z(), z(), z()
        self.role = np.zeros((len(roles), n), np.float64)
        self.sp = None

    def add(self, region, mask, fm, role_cov, sp):
        """region: int map, mask: bool map of counted texels, fm: flora_maps, role_cov: [R, ...] coverage."""
        self.sp = sp
        r = region[mask]
        bc = lambda w=None: np.bincount(r, weights=w, minlength=self.n)[:self.n]
        self.area += bc()
        for key in ('small', 'big', 'over', 'tree'):
            getattr(self, key)[:] += bc(fm[key][mask])
        d = fm['small'] > DENSE
        self.dense += bc(d[mask].astype(np.float64))
        self.bare += bc((fm['small'] < BARE)[mask].astype(np.float64))
        for k in range(len(self.roles)):
            self.role[k] += bc(role_cov[k][mask])
        # Boundary of the dense patches between neighbouring counted texels of the same region.
        for a, b in ((np.s_[:, 1:], np.s_[:, :-1]), (np.s_[1:, :], np.s_[:-1, :])):
            both = mask[a] & mask[b] & (region[a] == region[b]) & (d[a] != d[b])
            self.edge += np.bincount(region[a][both], minlength=self.n)[:self.n]

    def summary(self, k):
        a = self.area[k]
        if a <= 0:
            return None
        dense = self.dense[k]
        return dict(area_km2=a * self.sp * self.sp / 1e6, small=self.small[k] / a, big=self.big[k] / a, over=self.over[k] / a,
                    tree=self.tree[k] / a, dense=dense / a, bare=self.bare[k] / a,
                    patch=(4 * dense * self.sp / self.edge[k]) if self.edge[k] > 0 else float('inf'),
                    roles={r: self.role[i, k] / a for i, r in enumerate(self.roles)})


def playable_window(sd, sp, shape, margin=0.0):
    """Index window of a scene's playable area (its navmesh bounding box) on its ground grid."""
    import nmg
    import rnm
    try:
        m = nmg.read(rnm.read(os.path.join(sd, 'navmesh.bin')), prefixed=False)
        v = np.array(m.vertices, dtype=np.float32)
        x0, x1, y0, y1 = v[:, 0].min() - margin, v[:, 0].max() + margin, v[:, 1].min() - margin, v[:, 1].max() + margin
        return (slice(max(0, int(y0 / sp)), min(shape[0], int(y1 / sp) + 1)),
                slice(max(0, int(x0 / sp)), min(shape[1], int(x1 / sp) + 1)))
    except Exception:
        return (slice(None), slice(None))


def native_ground(M, sid):
    """A battle scene's ground with its flora layers ({layers, weights, spacing}), or None."""
    modules = os.path.dirname(os.path.abspath(M))
    try:
        h, hsp = gl.harvest_heights(M, sid)
        return gl.scene_ground(sid, scene_obj_dirs(modules), h, hsp, keep_flora=True)
    except Exception as ex:
        print(f'  ground of {sid} not read ({type(ex).__name__}: {ex})')
        return None


def native_stats(M, sids, refresh=False):
    """{scene: survey metrics over its playable area, plus role coverage of its role conversion}, cached."""
    import native_ground as ng
    modules = os.path.dirname(os.path.abspath(M))
    cp = os.path.join(gl.CACHE_DIR, 'ground_stats_native.json')
    cache = {}
    if os.path.exists(cp) and not refresh:
        try:
            cache = json.load(open(cp, encoding='utf-8'))
        except Exception:
            cache = {}
    fk = flora_kinds(modules)
    ng.read_flags(M)
    pal = ng.Palette.default(modules)
    out, dirty = {}, False
    for sid in sids:
        sd = scene_dir(modules, sid)
        if sd is None:
            continue
        stamp = f"{STATS_VERSION}{':step' if ENGINE_STEP[0] else ''}:{pal.key}:{os.path.getsize(os.path.join(sd, 'terrain.bin'))}:{int(os.path.getmtime(os.path.join(sd, 'terrain.bin')))}"
        if sid in cache and cache[sid].get('stamp') == stamp:
            out[sid] = cache[sid]
            continue
        g = native_ground(M, sid)
        if g is None or not len(g['weights']):
            continue
        sp = g['spacing']
        win = playable_window(sd, sp, g['weights'].shape[1:])
        # Sampled at the world's texel spacing, as the world samples it: patch widths measured on a 0.8 m grid and on a
        # 3.2 m grid differ by the grid alone (the coarse grid cannot hold the finest edges).
        st = max(1, int(round(WORLD_TEXEL / sp)))
        win = (slice(win[0].start, win[0].stop, st), slice(win[1].start, win[1].stop, st))
        A = g['weights'][(slice(None),) + win].astype(np.float32)
        layers = g['layers']
        V = visibility([L['flora'] for L in layers], A)
        vecs = [mesh_vector(layer_meshes(L['xml']), fk) for L in layers]
        fm = flora_maps(vecs, placed(layers, A, V))
        roles = ng.scene_role_cov(sid, g, pal, win)
        R = len(pal.roles)
        acc = RegionAcc(1, pal.roles)
        region = np.zeros(A.shape[1:], np.int64)
        # Like the world's gated core: ground below 24 deg (the world paints rock on steeper ground itself).
        h, hsp = gl.harvest_heights(M, sid)
        hy, hx = np.gradient(h.astype(np.float32), hsp)
        slope = np.degrees(np.arctan(np.hypot(hx, hy)))
        ys = ((win[0].start or 0) + np.arange(A.shape[1]) * st) * sp
        xs = ((win[1].start or 0) + np.arange(A.shape[2]) * st) * sp
        flat = slope[np.clip((ys / hsp).astype(int), 0, h.shape[0] - 1)][:, np.clip((xs / hsp).astype(int), 0, h.shape[1] - 1)] < 24.0
        acc.add(region, flat, fm, roles.astype(np.float32) / 255.0, sp * st)
        s = acc.summary(0)
        s['stamp'] = stamp
        s['spacing'] = sp * st
        out[sid] = cache[sid] = s
        dirty = True
        print(f"  native {sid}: small {s['small']:.1f} big {s['big']:.1f} dense {100 * s['dense']:.0f}% bare {100 * s['bare']:.0f}% "
              f"patch {s['patch']:.0f} m, trees {s['tree']:.2f}; roles " +
              ', '.join(f'{r} {100 * v:.0f}%' for r, v in sorted(s['roles'].items(), key=lambda kv: -kv[1]) if v >= 0.02))
        del g, A, V, fm, roles
        _ = R
    if dirty:
        os.makedirs(gl.CACHE_DIR, exist_ok=True)
        json.dump(cache, open(cp, 'w', encoding='utf-8'), indent=1)
    return out


# ---------------------------------------------------------------------------------------------------------------------
# Built worlds


def read_world(M, scene):
    """The built scene: layers, node grid, node order, heights range, sea level, scene <-> world offset."""
    modules = os.path.dirname(os.path.abspath(M))
    sd = os.path.join(M, 'SceneObj', scene)
    xs = open(os.path.join(sd, 'scene.xscene'), encoding='utf-8').read()
    t = re.search(r'<terrain [^>]*>', xs).group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    nx, ny, node_size = int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))
    hmin, hmax = float(g('min_height')), float(g('max_height'))
    layers = gl._layer_blocks(xs)
    sea = float(re.search(r'<property name="water_level" value="([-\d.]+)"', xs).group(1)) + 0.3
    sm = os.path.join(M, f'native_scene_map_{scene}.txt')     # a whole-map world (hyw) has none: its frame is the map's
    smap = dict(l.strip().split('=', 1) for l in open(sm) if '=' in l) if os.path.exists(sm) else {}
    d = tb.read(os.path.join(sd, 'terrain.bin'), nx * ny)
    import build_native_scene as bns
    order = bns.node_order(d, nx, ny)
    index = (lambda x, y: y * nx + x) if order[1] == 'row-major' else (lambda x, y: x * ny + y)
    masks = {}
    for m in re.finditer(r'<node idx="(\d+)" idy="(\d+)"[^>]*layer_is_used_mask_summer="(\d+)"', xs):
        masks[(int(m.group(1)), int(m.group(2)))] = int(m.group(3))
    # Each node's weight level (its first layer's weightmap_levels entry): the 2,048-slice cap is per level's list (S2).
    wlev = {}
    for m in re.finditer(r'<node idx="(\d+)" idy="(\d+)".*?<variable layer="0" value="(\d+)"', xs, re.S):
        wlev[(int(m.group(1)), int(m.group(2)))] = int(m.group(3))
    side = gl.read_flora_side(os.path.join(M, f'terrain_flora_masks_{scene}.bin'))
    if side:
        # Placement samples these masks raw, whatever the layer's flag says (0x3E6950 reads no layer flag): flora layers, as in a world without the file.
        for x_, y_, k_ in side[2]:
            layers[k_]['flora'] = True
    return dict(wlev=wlev, modules=modules, xs=xs, nx=nx, ny=ny, node_size=node_size, hmin=hmin, hmax=hmax, layers=layers, sea=sea,
                cx0=float(smap.get('cx0', 0)), cy0=float(smap.get('cy0', 0)), scale=float(smap.get('scale', 50)),
                d=d, index=index, transposed=order[2], masks=masks, side=side)


def world_node(w, x, y):
    """(heights [res, res] at weight resolution, raw weights [16, res, res]) of node (x, y), y down the rows."""
    k = w['index'](x, y)
    hb = w['d']['chunks']['HGHT']['nodes'][k]
    h = np.array(tb.node_pngs(hb), dtype=np.float32) / 65535 * (w['hmax'] - w['hmin']) + w['hmin']
    ws = gl._node_weights(w['d']['chunks']['WGHT']['nodes'][k])
    if w.get('side'):
        ws.update(gl.flora_side_masks(w['side'], x, y))   # the flora's masks, over a texture a palette node draws in that slot
    res = max([im.shape[0] for im in ws.values()] + [h.shape[0]])
    if w['transposed']:
        h = h.T
        ws = {s: im.T for s, im in ws.items()}
    if h.shape[0] != res:
        h = np.array(Image.fromarray(h).resize((res, res), Image.BILINEAR))
    A = np.zeros((16, res, res), np.float32)
    for s, im in ws.items():
        if im.shape[0] != res:
            im = np.array(Image.fromarray(im).resize((res, res), Image.BILINEAR))
        A[s] = im / 255.0
    return h, A


def settlement_discs(M, scene):
    p = os.path.join(M, f'native_settlements_{scene}.tsv')
    out = []
    if os.path.exists(p):
        for line in open(p, encoding='utf-8'):
            f = line.rstrip().split(TAB)
            if len(f) >= 7:
                out.append((float(f[2]), float(f[3]), float(f[7]) if len(f) > 7 else float(f[6])))
    return out


def settlement_points(M, scene):
    """(id, x, y) of every settlement in native_settlements_<scene>.tsv (scene metres, as settlement_discs)."""
    p = os.path.join(M, f'native_settlements_{scene}.tsv')
    out = []
    if os.path.exists(p):
        for line in open(p, encoding='utf-8'):
            f = line.rstrip().split(TAB)
            if len(f) >= 7 and not line.startswith('#'):
                try:
                    out.append((f[0], float(f[2]), float(f[3])))
                except ValueError:
                    pass
    return out


def patches(mask):
    """4-connected patches of a boolean grid: [(texels, mean row, mean col)]. A BFS over the set texels only (the masks it
    is used on -- flora on the sea floor -- are sparse; no scipy here)."""
    pts = np.argwhere(mask)
    if not len(pts):
        return []
    left = set(map(tuple, pts.tolist()))
    out = []
    while left:
        seed = left.pop()
        stack, n, si, sj = [seed], 0, 0.0, 0.0
        while stack:
            i, j = stack.pop()
            n += 1; si += i; sj += j
            for q in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                if q in left:
                    left.remove(q)
                    stack.append(q)
        out.append((n, si / n, sj / n))
    return out


def water_planes(M, scene):
    """The water fill's planes (water_planes_<scene>.tsv: cx, cy, z, sx, sy, scene metres), binned by 1 km cell."""
    p = os.path.join(M, f'water_planes_{scene}.tsv')
    bins = {}
    if not os.path.exists(p):
        return bins
    for line in open(p, encoding='utf-8'):
        f = line.split('	')
        if len(f) < 5:
            continue
        cx, cy, z, sx, sy = (float(v) for v in f[:5])
        for ix in range(int((cx - sx / 2) // 1000), int((cx + sx / 2) // 1000) + 1):
            for iy in range(int((cy - sy / 2) // 1000), int((cy + sy / 2) // 1000) + 1):
                bins.setdefault((ix, iy), []).append((cx, cy, z, sx, sy))
    return bins


def inland_water(bins, X, Y, h):
    """Texels under a water plane (ground below its level), scene coordinates; None when no plane is near."""
    if not bins:
        return None
    x0, x1, y0, y1 = float(X.min()), float(X.max()), float(Y.min()), float(Y.max())
    seen, out = set(), None
    for ix in range(int(x0 // 1000), int(x1 // 1000) + 1):
        for iy in range(int(y0 // 1000), int(y1 // 1000) + 1):
            for pl in bins.get((ix, iy), ()):
                if pl in seen:
                    continue
                seen.add(pl)
                cx, cy, z, sx, sy = pl
                m = (np.abs(X - cx) <= sx / 2) & (np.abs(Y - cy) <= sy / 2) & (h < z)
                if m.any():
                    out = m if out is None else (out | m)
    return out


def stamp_pilots(M):
    """[(x, y, r, ease)] of the world's battle-stamp pilots (native_ground writes native_stamp_pilots.txt), or []."""
    p = os.path.join(M, 'native_stamp_pilots.txt')
    if not os.path.exists(p):
        return []
    return [tuple(float(v) for v in l.split()) for l in open(p, encoding='utf-8') if len(l.split()) == 4]


def stamp_all(M):
    """True when the world was built with --stamp-all: no campaign overlay anywhere (every texel is core ground)."""
    p = os.path.join(M, 'native_stamp_pilots.txt')
    return os.path.exists(p) and any(l.split() == ['stamp_all', '1'] for l in open(p, encoding='utf-8'))


def stamp_forests(M):
    """With --stamp-all: True when the campaign forests were kept outside the pilots (the default)."""
    p = os.path.join(M, 'native_stamp_pilots.txt')
    return os.path.exists(p) and any(l.split() == ['stamp_forests', '1'] for l in open(p, encoding='utf-8'))


def stamp_tile_trees(M):
    """True when the pilots' trees are flora.bin instances (--tile-trees): the terrain carries no tree roles there."""
    p = os.path.join(M, 'native_stamp_pilots.txt')
    return os.path.exists(p) and any(l.split() == ['tile_trees', '1'] for l in open(p, encoding='utf-8'))


def in_pilots(pilots, X, Y):
    """bool map: inside a pilot's radius (the overlays fully off there; the ease band is left to the overlays' side), or
    None when no pilot reaches the window."""
    if not pilots:
        return None
    out = None
    for x, y, r, _ in pilots:
        if np.hypot(max(float(X.min()) - x, 0, x - float(X.max())), max(float(Y.min()) - y, 0, y - float(Y.max()))) > r:
            continue
        m = np.hypot(X - x, Y - y) <= r
        out = m if out is None else (out | m)
    return out


def role_names(layers):
    """World palette layer names (ng_<role>) -> roles; other layers keep their names."""
    return [L['name'][3:] if L['name'].startswith('ng_') else L['name'] for L in layers]


def flora_budget(M, scene):
    p = os.path.join(M, f'native_flora_budget_{scene}.txt')
    out = dict(near=1.0, far=1.0, far_trees_only=0.0)
    if os.path.exists(p):
        for line in open(p):
            k, _, v = line.strip().partition('=')
            if k in out and v:
                out[k] = float(v)
    return out


def unbudget(v, budget):
    """A layer's flora vector at native density (the budget factors divided out)."""
    n, f = max(budget['near'], 1e-6), max(budget['far'], 1e-6)
    return dict(small=v['small'] / n, big=v['big'] / n, over=v['over'] / n, tree=v['tree'] / f, conifer=v['conifer'] / f,
                far=v['far'] / f)


ROLES_MEANT = [None]   # the roles the gate compares, None for all (set by world_stats)


def world_stats(M, scene, margin=3.0, previews=(), out_tsv=True):
    """The gate: per region, the world's metrics against its native scene's. Returns (rows, hard checks).

    Counted: wilderness land (outside settlements, above the beach band). Gated: its core, the ground sampled from the
    region's native scene alone, i.e. without the overlays a battle scene does not have (slope rock above 24 deg,
    campaign Mountain faces, forests from the campaign map's trees). The overlay share is reported per region."""
    import native_ground as ng
    w = read_world(M, scene)
    # With palettes a textured slot holds whatever its node picked, so only the flora and tree roles still say what they are.
    ROLES_MEANT[0] = set(ng.FLORA_ROLES) | set(ng.TREE_ROLES) if os.path.exists(os.path.join(M, f'terrain_palettes_{scene}.txt')) else None
    modules = w['modules']
    fk = flora_kinds(modules)
    layers = w['layers']
    roles = role_names(layers)
    fl = [L['flora'] for L in layers]
    vecs = [mesh_vector(layer_meshes(L['xml']), fk, DECOR) for L in layers]   # the world's layers: our decor left out
    # A flora budget (build_native_scene --near/--far-flora-budget) scales every density by a whole-map factor; the gate
    # compares patterns with the native scenes, so densities are read back at native scale.
    budget = flora_budget(M, scene)
    if budget['near'] < 1.0 or budget['far'] < 1.0:
        print(f"flora budget: short-view densities x{budget['near']:.3f}, far-view x{budget['far']:.3f} (compared at native scale)")
        # What the gate's native scale hides: the whole map's terrain-layer trees and shrubs stand at the budget's density
        # (instances x factor^2); only the near-tree clones are native, round the camera. Without far_trees_only the budget
        # also counted the non-tree far kinds the engine places only near the camera (--far-budget-trees).
        print(f"  far-view trees and shrubs as placed past the near-tree square: x{budget['far'] ** 2:.3f} of native's count"
              + ('' if budget['far_trees_only'] else ' (budget counted with the near-only decor: --far-budget-trees)'))
        vecs = [unbudget(v, budget) for v in vecs]
    rm = ng.RegionMaps.load(M, modules, scale=w.get('scale'))
    nreg = len(rm.scenes) + 1
    acc = RegionAcc(nreg, roles)        # all counted land
    core = RegionAcc(nreg, roles)       # native-sampled core (the gate)
    core_np = RegionAcc(nreg, roles)    # the core outside --tile-trees pilots: their trees are flora.bin instances, not terrain
    tile_trees = stamp_tile_trees(M)
    forest = RegionAcc(nreg, roles)     # the forest overlay, gated against the native forest battle scenes (FOREST_SCENES)
    towns = settlement_discs(M, scene)
    planes = water_planes(M, scene)   # inland water: not counted (inland_water)
    pilots = stamp_pilots(M)          # battle-stamp pilots: no campaign forest or Mountain overlay painted inside
    everywhere = stamp_all(M)          # --stamp-all: none painted anywhere (but the forests, unless -no-forests)
    keep_forests = everywhere and stamp_forests(M)
    by_lv = slices_by_level(w)
    hard = dict(slot0_meshes=bool(layer_meshes(layers[0]['xml'])) if layers else False,
                slices=max(by_lv.values()) if by_lv else 0, slices_by_level=by_lv,
                sea_flora=0.0, sea_texels=0, beach_flora=0.0, beach_texels=0, sea_patches=[], town_sea_flora=0, town_sea_patches=[])
    for y in range(w['ny']):
        for x in range(w['nx']):
            h, A = world_node(w, x, y)
            res = h.shape[0]
            step = w['node_size'] / (res - 1)
            xs_ = w['cx0'] + x * w['node_size'] + np.arange(res) * step
            ys_ = w['cy0'] + y * w['node_size'] + np.arange(res) * step
            X, Y = np.meshgrid(xs_, ys_)
            V = visibility(fl, A[:len(layers)])
            fm = flora_maps(vecs, placed(layers, A, V))
            # Wilderness only: settlements keep their own ground (harbour shores, town greens) and are not gated.
            wild = np.ones((res, res), bool)
            for tx, ty, r in towns:
                tx_, ty_ = tx + w['cx0'], ty + w['cy0']
                if abs(tx_ - xs_.mean()) < w['node_size'] / 2 + r + 150 and abs(ty_ - ys_.mean()) < w['node_size'] / 2 + r + 150:
                    wild &= np.hypot(X - tx_, Y - ty_) > r + 120.0
            wet = (h < w['sea'] - 1.0) & wild
            beach = (h >= w['sea'] - 1.0) & (h < w['sea'] + 1.5) & wild
            fl_any = (fm['small'] + fm['tree']) > 0.5
            hard['sea_flora'] += float(fl_any[wet].sum()); hard['sea_texels'] += int(wet.sum())
            # (S5 / the coordinator 2026-11-05: a share rounds a whole patch -- the trees in the channel under the bridge near
            # Verecsand and Talivel -- to 0.00 %: the patches themselves, world position and texels, the largest kept)
            for n_, ri_, cj_ in patches(fl_any & wet):
                hard['sea_patches'].append((n_, float(xs_[0] + cj_ * step), float(ys_[0] + ri_ * step), step))
            hard['sea_patches'] = sorted(hard['sea_patches'], reverse=True)[:5]
            # The same on settlement ground (not gated: the scenes' own layers), where paint_towns lays a scene's tree layers
            # back over carved channel floor (S5 2026-11-05)
            town_wet = (h < w['sea'] - 1.0) & ~wild & fl_any
            if town_wet.any():
                hard['town_sea_flora'] += int(town_wet.sum())
                for n_, ri_, cj_ in patches(town_wet):
                    hard['town_sea_patches'].append((n_, float(xs_[0] + cj_ * step), float(ys_[0] + ri_ * step), step))
                hard['town_sea_patches'] = sorted(hard['town_sea_patches'], reverse=True)[:5]
            hard['beach_flora'] += float(fl_any[beach].sum()); hard['beach_texels'] += int(beach.sum())
            land = (h > w['sea'] + margin) & wild
            # Inland water (the water fill's planes, water_planes_<scene>.tsv): its bed is not ground anyone sees -- the
            # painters leave it bare soil (native_ground 4h) -- so it is not counted, as the sea floor is not.
            iw = inland_water(planes, X - w['cx0'], Y - w['cy0'], h)
            if iw is not None:
                hard['inland_water_texels'] = hard.get('inland_water_texels', 0) + int((iw & land).sum())
                land &= ~iw
            if not land.any():
                continue
            region = rm.region_code(X, Y).astype(np.int64)
            land &= region > 0
            acc.add(region, land, fm, V, step)
            gy, gx = np.gradient(h, step)
            trees = rm.tree_cov(X, Y)
            gentle = (np.degrees(np.arctan(np.hypot(gx, gy))) < 24.0) & (rm.terrain(X, Y) != ng.TERRAIN['Mountain'])
            wooded = trees['conifer'] + trees['broadleaf'] + trees['acacia'] >= ng.FOREST_T * 0.5
            inside = in_pilots(pilots, X, Y)   # (the painter's frame: its X, as paint_towns and the pilots compare)
            stamped = np.ones(X.shape, bool) if everywhere else inside
            if stamped is not None:
                # Inside a pilot the painter lays the battle scenes' tiles alone (native_ground.STAMP_*): no campaign forest,
                # no Mountain highland -- its ground is core ground, gated against its own scene.
                gentle |= stamped & (np.degrees(np.arctan(np.hypot(gx, gy))) < 24.0)
                # (--stamp-all keeps the campaign forests outside the pilots by default: their rows stay forest rows.)
                drop = inside if keep_forests else stamped
                if drop is not None:
                    wooded &= ~drop
            core.add(region, land & gentle & ~wooded, fm, V, step)
            if tile_trees:
                core_np.add(region, land & gentle & ~wooded & (~inside if inside is not None else True), fm, V, step)
            forest.add(region, land & gentle & wooded, fm, V, step)
        print(f'  world stats: row {y + 1}/{w["ny"]}', end='\r')
    print()
    hard['sea_flora_texels'] = int(round(hard['sea_flora']))
    hard['sea_flora'] = hard['sea_flora'] / max(1, hard['sea_texels'])
    pts_ = settlement_points(M, scene)
    for key_ in ('sea_patches', 'town_sea_patches'):
        named = []
        for n_, px_, py_, st_ in hard[key_]:
            near = min(pts_, key=lambda q: math.hypot(q[1] + w['cx0'] - px_, q[2] + w['cy0'] - py_)) if pts_ else None
            named.append((n_, px_, py_, st_, near[0] if near else '-', math.hypot(near[1] + w['cx0'] - px_, near[2] + w['cy0'] - py_) if near else 0.0))
        hard[key_] = named
    hard['beach_flora'] = hard['beach_flora'] / max(1, hard['beach_texels'])
    sids = [rm.scenes[k - 1] for k in range(1, nreg) if acc.area[k] > 0]
    nat = native_stats(M, sids)
    rows = []
    for k in range(1, nreg):
        s = core.summary(k)
        if s is None or s['area_km2'] < GATE['area_km2']:
            continue
        sid = rm.scenes[k - 1]
        n_ = nat.get(sid)
        if tile_trees and core_np.area[k] < core.area[k]:
            # Pilot core cells with --tile-trees carry their trees as flora.bin instances, which terrain.bin does not hold:
            # the tree roles are compared over the region's core outside the pilots, or not at all when that is too small.
            snp = core_np.summary(k)
            tr_ = ('trees_conifer', 'trees_broadleaf', 'trees_dry')
            if snp is not None and snp['area_km2'] >= GATE['area_km2'] * 0.5:
                for r_ in tr_:
                    s['roles'][r_] = snp['roles'].get(r_, 0.0)
            else:
                for r_ in tr_:
                    s['roles'].pop(r_, None)
                if n_ is not None:
                    n_ = dict(n_, roles={x: v for x, v in n_['roles'].items() if x not in tr_})
        row = gate_row(sid, s, n_)
        row['all'] = acc.summary(k)
        row['overlay'] = 1.0 - s['area_km2'] / row['all']['area_km2']
        rows.append(row)
    rows.sort(key=lambda r: -r['world']['area_km2'])
    # The forest: the campaign picks a forest_density="High" scene for a battle in the woods, so the world's forest overlay
    # is compared with those scenes' mean, region by region (rows "forest in <scene>"), not with the spot's open scene.
    fnat = forest_native(M)
    frows = []
    for k in range(1, nreg):
        s = forest.summary(k)
        if s is None or s['area_km2'] < GATE['area_km2'] or fnat is None:
            continue
        row = gate_row('forest in ' + rm.scenes[k - 1], s, fnat, forest=True)
        row['all'] = s
        row['overlay'] = 0.0
        frows.append(row)
    frows.sort(key=lambda r: -r['world']['area_km2'])
    rows += frows
    if out_tsv:
        write_gate_tsv(os.path.join(M, f'native_ground_{scene}.tsv'), rows)
    print_gate(rows, hard)
    for name, (px, py, psz) in previews:
        render_world_preview(M, scene, w, name, px, py, psz, nat, rm)
    return rows, hard


# The native scenes that are forests: tree layers over most of their area at a forest's density (tree 13-23: spruce_forest
# 25-50 per layer unit with aspen, ferns, big-blade grass and brushwood under them). The scenes sp_battle_scenes.xml marks
# forest_density="High" (battle_terrain_001, 004, k, h) are open woodland instead (tree 2-6, half meadow grass, a quarter
# bare): the look of a forest EDGE, not its core (measured 2026-10-24 on the Seonon mini world).
FOREST_SCENES = ('battle_terrain_026', 'battle_terrain_z', 'battle_terrain_L', 'battle_terrain_biome_128')


def forest_native(M):
    """The mean survey of the native forest battle scenes (FOREST_SCENES), the forest overlay's gate target; None without any."""
    nat = native_stats(M, list(FOREST_SCENES))
    vals = [v for v in nat.values() if v and v.get('area_km2')]
    if not vals:
        return None
    out = {}
    for key in ('area_km2', 'small', 'big', 'over', 'tree', 'dense', 'bare'):
        out[key] = float(np.mean([v[key] for v in vals]))
    fin = [v['patch'] for v in vals if math.isfinite(v.get('patch', float('inf')))]
    out['patch'] = float(np.mean(fin)) if fin else float('inf')
    out['roles'] = {r: float(np.mean([v['roles'].get(r, 0.0) for v in vals])) for r in vals[0]['roles']}
    out['scenes'] = [k for k, v in nat.items() if v and v.get('area_km2')]
    return out


def gate_row(sid, s, n, forest=False):
    """forest: the forest overlay against FOREST_SCENES' mean -- the tree density is gated (rel 0.35) and the role split is
    not (the native forests keep their understorey in grass layers; ours is the forest_floor role)."""
    row = dict(scene=sid, world=s, native=n, checks={})
    if n is None:
        return row
    c = row['checks']
    rel = lambda a, b: abs(a - b) / max(b, 1e-6)
    if forest:
        c['tree'] = rel(s['tree'], n['tree']) <= 0.35
    c['small'] = rel(s['small'], n['small']) <= GATE['rel'] or abs(s['small'] - n['small']) <= 2.0
    c['big'] = (rel(s['big'], n['big']) <= GATE['rel']) if n['big'] >= GATE['big_min'] else s['big'] <= GATE['big_min'] * 1.5
    c['dense'] = abs(s['dense'] - n['dense']) <= GATE['points']
    c['bare'] = abs(s['bare'] - n['bare']) <= GATE['points']
    if math.isfinite(n['patch']) and n['patch'] > 0 and math.isfinite(s['patch']):
        c['patch'] = GATE['patch'][0] <= s['patch'] / n['patch'] <= GATE['patch'][1]
    bad = []
    for r, nv in (() if forest else n['roles'].items()):
        if ROLES_MEANT[0] is not None and r not in ROLES_MEANT[0]:
            continue
        wv = s['roles'].get(r, 0.0)
        ok = rel(wv, nv) <= GATE['rel'] if nv >= GATE['role_min'] else abs(wv - nv) <= GATE['role_abs']
        if not ok:
            bad.append(r)
    if not forest:
        c['roles'] = not bad
    row['bad_roles'] = bad
    return row


def write_gate_tsv(path, rows):
    keys = ('small', 'big', 'over', 'tree', 'dense', 'bare', 'patch')
    with open(path, 'w', encoding='utf-8') as fh:
        fh.write(TAB.join(['scene', 'area_km2'] + [f'world_{k}' for k in keys] + [f'native_{k}' for k in keys] + ['pass', 'failed']) + NL)
        for r in rows:
            n = r['native'] or {}
            failed = [k for k, v in r['checks'].items() if not v]
            fh.write(TAB.join([r['scene'], f"{r['world']['area_km2']:.1f}"] + [f"{r['world'][k]:.3f}" for k in keys] +
                              [f"{n[k]:.3f}" if k in n else '' for k in keys] +
                              ['' if not r['checks'] else ('1' if not failed else '0'), ','.join(failed + [f'role:{x}' for x in r.get('bad_roles', [])])]) + NL)


def slices_by_level(w):
    """{weight level: slices}: a node's used layers count in its own level's texture list (S2, TERRAIN_LAYERS.md)."""
    out = {}
    for k, m in w['masks'].items():
        lv = w.get('wlev', {}).get(k, 0)
        out[lv] = out.get(lv, 0) + bin(m).count('1')
    return out


def print_gate(rows, hard):
    print(f"{'region (battle scene)':28s} {'core km2':>8s} {'ovl':>4s} | {'small w/n':>11s} {'big w/n':>11s} {'dense w/n':>9s} {'bare w/n':>9s} {'patch w/n':>9s} | result")
    total = passed = 0
    area_all = sum(r['world']['area_km2'] for r in rows)
    for r in rows:
        s, n = r['world'], r['native']
        if n is None:
            print(f"{r['scene'][:28]:28s} {s['area_km2']:8.1f} {100 * r.get('overlay', 0):3.0f}% | small {s['small']:5.1f} big {s['big']:5.1f} dense {100 * s['dense']:3.0f}% (no native survey: not gated)")
            continue
        failed = [k for k, v in r['checks'].items() if not v]
        total += 1
        passed += not failed
        pw = f"{s['patch']:.0f}/{n['patch']:.0f}" if math.isfinite(s['patch']) and math.isfinite(n['patch']) else '-'
        print(f"{r['scene'][:28]:28s} {s['area_km2']:8.1f} {100 * r.get('overlay', 0):3.0f}% | {s['small']:5.1f}/{n['small']:5.1f} {s['big']:5.1f}/{n['big']:5.1f} "
              f"{100 * s['dense']:3.0f}/{100 * n['dense']:3.0f}% {100 * s['bare']:3.0f}/{100 * n['bare']:3.0f}% {pw:>9s} | "
              + (f"trees {s['tree']:.1f}/{n['tree']:.1f} " if 'tree' in r['checks'] else '')
              + ('PASS' if not failed else 'FAIL ' + ','.join(failed) + (' [' + ', '.join(
                  f"{x} {100 * s['roles'].get(x, 0):.0f}/{100 * n['roles'].get(x, 0):.0f}" for x in r.get('bad_roles', [])) + ']' if r.get('bad_roles') else '')))
    print(f'gate: {passed}/{total} gated regions pass ({area_all:.0f} km2 of native-sampled core land in {len(rows)} regions; '
          f'columns world/native, ovl = share of the region land under overlays, not gated)')
    lv_txt = ', '.join(f'level {k}: {v}' for k, v in sorted(hard.get('slices_by_level', {}).items())) or str(hard['slices'])
    print(f"hard checks: slot 0 meshes {'YES (FAIL)' if hard['slot0_meshes'] else 'none'}; weight slices {lv_txt} (limit 2048 a level); "
          f"flora on sea floor {hard.get('sea_flora_texels', 0)} texels ({100 * hard['sea_flora']:.2f}% of {hard['sea_texels']}), on the beach band {100 * hard['beach_flora']:.2f}%; "
          f"{hard.get('inland_water_texels', 0)} texels under inland water not counted")
    for key_, what_ in (('sea_patches', 'wilderness'), ('town_sea_patches', 'settlement ground (within r + 120 m; not in the share above)')):
        if key_ == 'town_sea_patches' and 'town_sea_flora' in hard:
            print(f"sea-floor flora on settlement ground: {hard['town_sea_flora']} texels")
        if hard.get(key_):
            print(f'sea-floor flora, {what_}: the largest patches (per node; a patch over a node edge counts as two): ' + '; '.join(
                f'({px_:.0f},{py_:.0f}) {n_} texels ({n_ * st_ * st_:.0f} m2), near {nm_} {d_:.0f} m' for n_, px_, py_, st_, nm_, d_ in hard[key_]))


# ---------------------------------------------------------------------------------------------------------------------
# Previews

ROLE_COLOURS = {
    'base_soil': (128, 98, 70), 'rock': (120, 120, 125), 'nord_rock': (90, 95, 110), 'road_paved': (205, 190, 160), 'pebbles': (170, 165, 150),
    'sand': (225, 205, 150), 'earth_steppe': (190, 160, 105), 'flora_boost': (255, 255, 0), 'road': (210, 120, 60),
    'grass_flat': (120, 160, 80), 'settlement': (200, 60, 160), 'forest_floor': (60, 90, 40), 'dry_grass': (200, 190, 80),
    'short_grass': (80, 170, 90), 'meadow_grass': (30, 200, 40), 'trees_conifer': (10, 70, 50), 'trees_broadleaf': (40, 110, 20),
    'trees_dry': (120, 130, 60),
}


def role_colour(name):
    if name in ROLE_COLOURS:
        return ROLE_COLOURS[name]
    h = abs(hash(name)) % 360
    return tuple(int(c) for c in Image.new('HSV', (1, 1), (int(h * 255 / 360), 160, 200)).convert('RGB').getpixel((0, 0)))


def render_maps(roles, V, flora_flags, small, tree, wet=None):
    """False-colour dominant textured role (trees drawn as dark dots) + flora heatmap, side by side, as one RGB image."""
    fl = np.asarray(flora_flags, bool)
    Vt = V.copy()
    Vt[fl] = -1
    dom = np.argmax(Vt, axis=0)
    pal = np.array([role_colour(r) for r in roles], np.uint8)
    img = pal[dom]
    if wet is not None:
        img[wet] = (img[wet] * 0.45 + np.array([20, 60, 140]) * 0.55).astype(np.uint8)
    tm = tree > 0.5
    img[tm] = (img[tm] * 0.4).astype(np.uint8)
    # Flora heat: black (none) -> yellow (small 60) -> white (120+); trees tinted green.
    s = np.clip(small / 120.0, 0, 1)
    heat = np.stack([np.clip(s * 2, 0, 1), np.clip(s * 2 - 0.3, 0, 1), np.clip(s * 2 - 1, 0, 1)], -1)
    heat[tm] = heat[tm] * 0.5 + np.array([0, 0.5, 0])
    heat = (heat * 255).astype(np.uint8)
    gap = np.full((img.shape[0], 6, 3), 255, np.uint8)
    return np.concatenate([img, gap, heat], 1)


def label(img, text):
    from PIL import ImageDraw
    im = Image.fromarray(img)
    d = ImageDraw.Draw(im)
    d.rectangle([0, 0, 8 * len(text) + 8, 14], fill=(0, 0, 0))
    d.text((4, 2), text, fill=(255, 255, 255))
    return np.array(im)


def world_window(M, w, x0, y0, size, px=1024):
    """Heights and raw weights of a world window (world coords), resampled to px x px from the nodes."""
    step = size / px
    xs_ = x0 + (np.arange(px) + 0.5) * step - w['cx0']
    ys_ = y0 + (np.arange(px) + 0.5) * step - w['cy0']
    ns = w['node_size']
    H = np.zeros((px, px), np.float32)
    A = np.zeros((16, px, px), np.float32)
    nxs = range(max(0, int(xs_.min() // ns)), min(w['nx'], int(xs_.max() // ns) + 1))
    nys = range(max(0, int(ys_.min() // ns)), min(w['ny'], int(ys_.max() // ns) + 1))
    for ny_ in nys:
        for nx_ in nxs:
            h, Aw = world_node(w, nx_, ny_)
            res = h.shape[0]
            cols = np.nonzero((xs_ >= nx_ * ns) & (xs_ < (nx_ + 1) * ns))[0]
            rows = np.nonzero((ys_ >= ny_ * ns) & (ys_ < (ny_ + 1) * ns))[0]
            if not len(cols) or not len(rows):
                continue
            ci = np.clip(np.round((xs_[cols] - nx_ * ns) / ns * (res - 1)).astype(int), 0, res - 1)
            ri = np.clip(np.round((ys_[rows] - ny_ * ns) / ns * (res - 1)).astype(int), 0, res - 1)
            H[np.ix_(rows, cols)] = h[np.ix_(ri, ci)]
            A[:, rows[0]:rows[-1] + 1, cols[0]:cols[-1] + 1] = Aw[:, ri][:, :, ci]
    return H, A


def render_world_preview(M, scene, w, name, x0, y0, size, nat, rm, px=1024):
    """PNG: the world window (roles | flora) above its dominant region's native scene at the same scale."""
    import native_ground as ng
    modules = w['modules']
    fk = flora_kinds(modules)
    layers = w['layers']
    roles = role_names(layers)
    fl = [L['flora'] for L in layers]
    H, A = world_window(M, w, x0, y0, size, px)
    V = visibility(fl, A[:len(layers)])
    fm = flora_maps([mesh_vector(layer_meshes(L['xml']), fk, DECOR) for L in layers], placed(layers, A, V))
    top = label(render_maps(roles, V, fl, fm['small'], fm['tree'], wet=H < w['sea']), f'{scene} {name}: {size / 1000:.1f} km at ({x0:.0f}, {y0:.0f})')
    step = size / px
    X, Y = np.meshgrid(x0 + (np.arange(px) + 0.5) * step, y0 + (np.arange(px) + 0.5) * step)
    codes = rm.region_code(X, Y)
    land = H > w['sea'] + 3
    vals, counts = np.unique(codes[land & (codes > 0)], return_counts=True)
    panels = [top]
    for code in vals[np.argsort(-counts)][:2]:
        sid = rm.scenes[int(code) - 1]
        nimg = render_native_panel(M, sid, step, px, fk)
        if nimg is not None:
            panels.append(nimg)
    width = max(p.shape[1] for p in panels)
    panels = [np.pad(p, ((0, 6), (0, width - p.shape[1]), (0, 0)), constant_values=255) for p in panels]
    out = os.path.join(M, f'ground_preview_{scene}_{name}.png')
    Image.fromarray(np.concatenate(panels, 0)).save(out)
    print(f'preview {name}: {out}')
    return out


def render_native_panel(M, sid, step, px, fk):
    """A native battle scene's playable area at the world preview's metres per pixel: its own layers (roles)."""
    import native_ground as ng
    modules = os.path.dirname(os.path.abspath(M))
    g = native_ground(M, sid)
    if g is None or not len(g['weights']):
        return None
    sd = scene_dir(modules, sid)
    win = playable_window(sd, g['spacing'], g['weights'].shape[1:])
    A = g['weights'][(slice(None),) + win].astype(np.float32)
    k = max(1, int(round(step / g['spacing'])))
    A = A[:, ::k, ::k][:, :px, :px]
    layers = g['layers']
    ng.read_flags(M)
    pal = ng.Palette.default(modules)
    fl = [L['flora'] for L in layers]
    V = visibility(fl, A)
    fm = flora_maps([mesh_vector(layer_meshes(L['xml']), fk) for L in layers], placed(layers, A, V))
    names = [pal.roles[pal.texture_role(L, ng.scene_group(sid))] if not L['flora'] else 'trees_broadleaf' for L in layers]
    return label(render_maps(names, V, fl, fm['small'], fm['tree']), f'native {sid} (playable area, same scale)')


def place_stats(M, scene, x, y, r):
    """The per-place gate (BATTLE_STAMP_PILOT.md, the battle-stamp pilots): each battle tile within r m of (x, y)
    against ITS OWN scene at the same, aligned points -- the tile's domain (its turned playable square, where it is the
    nearest tile and the campaign index names its scene; land outside settlements and inland water, below 24 deg in both
    the world and the scene) sampled in the world's terrain.bin and at the matching scene coordinates in the native
    scene's own survey (its flora by layer) and role conversion. Per scene the gate's checks on the sums; per tile the
    small / bare / rock pairs and how often the visible top role is native's."""
    import native_ground as ng
    import tile_plates
    w = read_world(M, scene)
    modules = w['modules']
    fk = flora_kinds(modules)
    layers = w['layers']
    roles = role_names(layers)
    fl = [L['flora'] for L in layers]
    vecs = [mesh_vector(layer_meshes(L['xml']), fk, DECOR) for L in layers]
    budget = flora_budget(M, scene)
    if budget['near'] < 1.0 or budget['far'] < 1.0:
        vecs = [unbudget(v, budget) for v in vecs]
    ng.read_flags(M)
    pal = ng.Palette.default(modules)
    assert list(pal.roles) == list(roles), 'the world was painted with another palette'
    rm = ng.RegionMaps.load(M, modules, scale=w.get('scale'))
    towns = settlement_discs(M, scene)
    planes = water_planes(M, scene)
    tiles = [(float(f[0]), float(f[1]), float(f[2]), f[3], float(f[4]), float(f[5]), float(f[6]))
             for f in (l.rstrip(NL).split(TAB) for l in open(os.path.join(M, 'battle_tiles_naval.tsv'), encoding='utf-8')) if len(f) >= 7]
    mine = [k for k, t in enumerate(tiles) if math.hypot(t[0] - x, t[1] - y) <= r]
    ns = w['node_size']
    node_cache = {}

    def node(nx_, ny_):
        if (nx_, ny_) not in node_cache:
            h, A = world_node(w, nx_, ny_)
            V = visibility(fl, A[:len(layers)])
            res = h.shape[0]
            step = ns / (res - 1)
            gy, gx = np.gradient(h, step)
            node_cache[(nx_, ny_)] = (h, flora_maps(vecs, placed(layers, A, V)), (V * 255).astype(np.uint8), np.degrees(np.arctan(np.hypot(gx, gy))), step)
        return node_cache[(nx_, ny_)]
    by_scene = {}
    for k in mine:
        by_scene.setdefault(tiles[k][3], []).append(k)
    acc_w, acc_n, acc_c = RegionAcc(1, roles), RegionAcc(1, roles), RegionAcc(1, roles)
    rows, rows_c, per_tile = [], [], []
    import collections as _c
    confusion = _c.defaultdict(_c.Counter)   # scene -> (native top role, world top role) texels where they differ
    pvecs = [mesh_vector(layer_meshes(pal.blocks[x_]), fk, DECOR) for x_ in pal.roles]
    for sid, ks in sorted(by_scene.items(), key=lambda kv: -len(kv[1])):
        g = native_ground(M, sid)
        rmeta = ng.scene_roles(M, sid, pal)
        if g is None or rmeta is None or sid not in rm.scenes:
            print(f'  {sid}: no native ground or roles (skipped)')
            continue
        code = rm.scenes.index(sid) + 1
        nsp = g['spacing']
        nA = g['weights']
        nV = visibility([L['flora'] for L in g['layers']], nA.astype(np.float32))
        nfm = flora_maps([mesh_vector(layer_meshes(L['xml']), fk) for L in g['layers']], placed(g['layers'], nA, nV))
        del nV
        hN, hsp = gl.harvest_heights(M, sid)
        gyN, gxN = np.gradient(hN.astype(np.float32), hsp)
        slN = np.degrees(np.arctan(np.hypot(gxN, gyN)))
        rcov = np.load(rmeta[0], mmap_mode='r')
        rm_ = rmeta[1]
        aw, an, ac = RegionAcc(1, roles), RegionAcc(1, roles), RegionAcc(1, roles)
        for k in ks:
            tx, ty, ang, _, scx, scy, half = tiles[k]
            near_ix = [j for j in range(len(tiles)) if abs(tiles[j][0] - tx) < 2 * half + 800 and abs(tiles[j][1] - ty) < 2 * half + 800]
            agree = cnt = 0
            tw, tn = RegionAcc(1, roles), RegionAcc(1, roles)
            for nx_ in range(max(0, int((tx - half * 1.5) // ns)), min(w['nx'], int((tx + half * 1.5) // ns) + 1)):
                for ny_ in range(max(0, int((ty - half * 1.5) // ns)), min(w['ny'], int((ty + half * 1.5) // ns) + 1)):
                    h, fm, V8, sl, step = node(nx_, ny_)
                    res = h.shape[0]
                    xs_ = w['cx0'] + nx_ * ns + np.arange(res) * step
                    ys_ = w['cy0'] + ny_ * ns + np.arange(res) * step
                    X, Y = np.meshgrid(xs_, ys_)
                    lx, ly = X - tx, Y - ty
                    c_, s_ = math.cos(-ang), math.sin(-ang)
                    SX, SY = scx + c_ * lx - s_ * ly, scy + s_ * lx + c_ * ly
                    m = (np.abs(SX - scx) <= half) & (np.abs(SY - scy) <= half) & (h > w['sea'] + 3.0) & (sl < 24.0)
                    if not m.any():
                        continue
                    # The texels the painter gave this tile (its jittered region key and noisy weights: tile_plates.assign).
                    m &= tile_plates.assign(X, Y, tiles, rm, near_ix) == k
                    for txx, tyy, rr in towns:
                        if abs(txx - xs_.mean()) < ns / 2 + rr + 150 and abs(tyy - ys_.mean()) < ns / 2 + rr + 150:
                            m &= np.hypot(X - txx - w['cx0'], Y - tyy - w['cy0']) > rr + 120.0
                    iw = inland_water(planes, X - w['cx0'], Y - w['cy0'], h)
                    if iw is not None:
                        m &= ~iw
                    jx = np.clip((SX / nsp).astype(np.int64), 0, nfm['small'].shape[1] - 1)
                    iy = np.clip((SY / nsp).astype(np.int64), 0, nfm['small'].shape[0] - 1)
                    m &= slN[np.clip((SY / hsp).astype(np.int64), 0, slN.shape[0] - 1), np.clip((SX / hsp).astype(np.int64), 0, slN.shape[1] - 1)] < 24.0
                    if not m.any():
                        continue
                    nfmw = {key: v[iy, jx] for key, v in nfm.items()}
                    ri = np.clip(np.round((SY - rm_['y0']) / rm_['spacing']).astype(np.int64), 0, rcov.shape[1] - 1)
                    rj = np.clip(np.round((SX - rm_['x0']) / rm_['spacing']).astype(np.int64), 0, rcov.shape[2] - 1)
                    nR = np.asarray(rcov)[:, ri, rj].astype(np.float32) / 255.0
                    nVr = nR   # (the conversion's output is coverage already -- textured roles sum to 1, masks raw -- as native_stats reads it)
                    Vw = V8.astype(np.float32) / 255.0
                    zero = np.zeros(h.shape, np.int64)
                    fc = flora_maps(pvecs, ng.flora_view(pal, nVr))   # the tiles' conversion alone: what the stamp gives with no overlays (--dry-meadow: its roles in their host slots)
                    for acc, f_, v_ in ((aw, fm, Vw), (an, nfmw, nVr), (tw, fm, Vw), (tn, nfmw, nVr), (acc_w, fm, Vw), (acc_n, nfmw, nVr),
                                        (ac, fc, nVr), (acc_c, fc, nVr)):
                        acc.add(zero, m, f_, v_, step)
                    tex = [i for i, x_ in enumerate(roles) if not pal.flora_layer[x_]]
                    tw_, tn_ = np.argmax(Vw[tex], 0), np.argmax(nVr[tex], 0)
                    agree += int((tw_ == tn_)[m].sum())
                    dif = m & (tw_ != tn_)
                    for a_, b_ in zip(tn_[dif].tolist(), tw_[dif].tolist()):
                        confusion[sid][(roles[tex[a_]], roles[tex[b_]])] += 1
                    cnt += int(m.sum())
            sw, sn = tw.summary(0), tn.summary(0)
            if sw and sn:
                per_tile.append((sid, k, sw, sn, agree / max(1, cnt)))
        sw, sn, sc = aw.summary(0), an.summary(0), ac.summary(0)
        if sw and sn and stamp_tile_trees(M):
            # --tile-trees: the pilot's trees are flora.bin instances (not in terrain.bin): the tree roles are not compared.
            for s_ in (sw, sn, sc):
                for r_ in ('trees_conifer', 'trees_broadleaf', 'trees_dry'):
                    s_['roles'].pop(r_, None)
        if sw and sn:
            rows.append(gate_row(sid, sw, sn))
            rows_c.append(gate_row(sid, sc, sn))
        del nA, nfm, rcov
    print(f'per-place gate: {len(mine)} battle tiles within {r:.0f} m of ({x:.0f}, {y:.0f}); each against its own scene at the same points')
    for sid, k, sw, sn, ag in per_tile:
        print(f"  tile {k:5d} {sid:28s} {sw['area_km2']:5.2f} km2 | small {sw['small']:5.1f}/{sn['small']:5.1f} bare {100 * sw['bare']:3.0f}/{100 * sn['bare']:3.0f}% "
              f"rock {100 * sw['roles'].get('rock', 0):3.0f}/{100 * sn['roles'].get('rock', 0):3.0f}% | top role as native {100 * ag:3.0f}%")
    print('role shares, world/native (points; the roles off by 1 point or more):')
    for r_ in rows:
        sw_, sn_ = r_['world']['roles'], r_['native']['roles']
        print(f"  {r_['scene']:28s} " + ', '.join(f'{x_} {100 * sw_.get(x_, 0):.0f}/{100 * sn_.get(x_, 0):.0f}' for x_ in roles
                                                 if abs(sw_.get(x_, 0) - sn_.get(x_, 0)) >= 0.01))
    print('where the top role differs (native -> world: texels):')
    for sid in by_scene:
        c = confusion.get(sid)
        if c:
            print(f'  {sid:28s} ' + ', '.join(f'{a_}->{b_} {v}' for (a_, b_), v in c.most_common(6)))
    by_lv_ = slices_by_level(w)
    print_gate(rows, dict(slot0_meshes=False, slices=max(by_lv_.values()) if by_lv_ else 0, slices_by_level=by_lv_, sea_flora=0.0, sea_texels=0,
                          beach_flora=0.0, beach_texels=0))
    hz = dict(slot0_meshes=False, slices=0, sea_flora=0.0, sea_texels=0, beach_flora=0.0, beach_texels=0)
    def pooled(a_, b_):
        # (as the per-scene rows: with --tile-trees the pilot's trees are flora.bin instances, the tree roles not compared)
        sa, sb = a_.summary(0), b_.summary(0)
        if sa is None or sb is None:
            return None
        if stamp_tile_trees(M):
            for s_ in (sa, sb):
                for r_ in ('trees_conifer', 'trees_broadleaf', 'trees_dry'):
                    s_['roles'].pop(r_, None)
        return gate_row('all places', sa, sb)
    tot = pooled(acc_w, acc_n)
    if tot:
        print_gate([tot], hz)
    print('the stamp alone (each place the tile conversion of its own scene, no overlays: the pilot without relief and seams):')
    pc = pooled(acc_c, acc_n)
    print_gate(rows_c + ([pc] if pc else []), hz)
    return rows, per_tile


def main():
    if len(sys.argv) < 4:
        print(__doc__)
        sys.exit(1)
    if '--engine-step' in sys.argv:
        ENGINE_STEP[0] = True
        sys.argv.remove('--engine-step')
        print("flora counted as placed (--engine-step): each layer's meshes where its raw weight passes 1 - weight_offset, at full density")
    mode, M = sys.argv[1], sys.argv[2]
    if mode == 'native':
        for sid, s in native_stats(M, sys.argv[3:], refresh='--refresh' in sys.argv).items():
            print(sid, json.dumps({k: (round(v, 3) if isinstance(v, float) else v) for k, v in s.items() if k != 'roles'}))
    elif mode == 'world':
        scene = sys.argv[3]
        previews = []
        margin = 3.0
        args = sys.argv[4:]
        i = 0
        while i < len(args):
            if args[i] == '--preview':
                nm, _, v = args[i + 1].partition('=')
                previews.append((nm, tuple(float(t) for t in v.split(','))))
                i += 2
            elif args[i] == '--margin':
                margin = float(args[i + 1])
                i += 2
            else:
                i += 1
        world_stats(M, scene, margin=margin, previews=previews)
    elif mode == 'places':
        scene, spec = sys.argv[3], sys.argv[4]
        if ':' in spec:
            sid, r = spec.split(':', 1)
            t = next(t for t in (l.rstrip(NL).split(TAB) for l in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8')) if t[0] == sid)
            x, y, r = float(t[2]), float(t[3]), float(r)
        else:
            x, y, r = (float(v) for v in spec.split(','))
        place_stats(M, scene, x, y, r)


if __name__ == '__main__':
    main()
