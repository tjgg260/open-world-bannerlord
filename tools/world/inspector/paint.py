"""The world inspector's paint, cover and material checks, M6 (R-132, roadmap/WORLD_PREVIEW_PLAN.md 5 and 8.1; thresholds in RULES.md):
R3 (a road that does not read), R4 (bushes and tall clumps on a way), W9r (scattered trees in lanes and doors), P1 (materials resolve; every (shader, flags) class in use is
proven or "look unverified"), P2 (bare lawns and banks), P3 (paint discs and rings), P4 (colour outliers), P5 (emitters against a list).

They read what the engine reads: the world's terrain.bin weights (slot order, higher slots drawn over lower; ground_stats.world_node and
visibility), the flora side masks, the palettes (terrain_palettes_<scene>.txt: per node, which slot draws a scene layer and which an
extra), the module's terrain_materials.xml (or --materials, an as-built copy for a replay), the road ruts table, and the kit's markers.

Colours are the shader's (terrain_pixel_functions.rsh get_terrain_material_col, TERRAIN_PER_PLACE.md 18): the diffuse's mean,
linearised; a big-detail map lerped in by its mode and weight; the albedo factor added (mode 1) or multiplied (mode 2). Means come from
each texture's 32 px mip (tpac), cached in cwe_inspect\\m6. Summer only.

  python -I wi.py rules <module> <world> --only R3,W9r,P1,P2,P3,P4,P5 [--materials <terrain_materials.xml>]"""
import json
import math
import os
import re
import sys
from collections import OrderedDict

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))
import grounds  # noqa: E402
import kit  # noqa: E402
from rules import Result  # noqa: E402

NL, TAB = chr(10), chr(9)
M6_CACHE = os.path.join(kit.CACHE, 'm6')
MATERIALS_FILE = [None]     # --materials: an as-built terrain_materials.xml (a replay of a world whose module file was rewritten since)

# R3: a road that does not read (D067). The road slot's coverage (its weight under every textured slot above it) on centre samples.
R3_STEP = 2.0            # m between centre samples
R3_READ = 0.6            # coverage a sample needs to read as road
R3_SHARE = 0.9           # share of an edge's samples that must read
R3_FAIL = 0.5            # under this share an edge fails (most of it is grass to the eye)
R3_GRASS = 0.5           # visible weight of grass-bearing layers on the centre over this: grass stands on the carriageway
R3_TOWN = 20.0           # m beyond a settlement's reach: its own ground replaces the paint there (exempt, counted)
R3_MIN = 10              # samples an edge needs outside the settlements to be judged (shorter: exempt as a stub)
# W9r: the tree layers' visible weight within a texel (6.36 m, half of it each side) plus a crown radius of a carriageway or a door.
# R4: bushes and tall clumps on a way (the relay 11-29, the user on referee run 3's track stop: bushes stand on the woodland track).
# On each way's carriageway (its half width by kind, road_rules.HALF; a track's and a path's middle R4_CORE of it), every R4_STEP m
# across and along: the density of bushes and tall clumps the layers draw there (each layer's flora of a summer bb radius of 2 m and
# more, and its far kinds -- shrubs --, ground_stats.mesh_vector's big + far, times its visible weight) over R4_BUSH is a sample with
# bushes on it (vc11, referee run 3's track stop: short grass's shrubs, density 3 at its full weight, fill the shot with bushes; on lg_35
# they stand where the road paint leaves short grass over a third of its weight); over R4_SHARE of an edge's samples a finding, over R4_FAIL
# a fail. And the placed undergrowth of those sorts (R4_PLACED) within the carriageway: a finding per edge (trees are R2's).
R4_STEP = 1.0
R4_CORE = {'track': 0.8, 'path': 0.6, 'footpath': 0.6}
R4_BUSH = 1.0
R4_SHARE, R4_FAIL = 0.05, 0.25
R4_PLACED = re.compile(r'shrub|bush|brushwood|sapling|young|reed|grass_a_big|tall_grass', re.I)
W9R_CROWN = 3.0
W9R_TREE = 0.5
W9R_DOOR = 8.0           # m round a settlement's gate
W9R_MAX = 200            # tree texels in lanes over the world: a fail
# P2: bare lawns and banks (D008, D034). A 8 x 8 texel cell (about 51 m) is bare when most of its judged texels carry no small flora.
P2_CELLS = 32           # cells a node side (about 51 m on 1,628 m nodes, whatever the node's weight level)
P2_BARE = 5.0            # small-flora density under this (ground_stats GATE 'bare': below 5)
P2_SHARE = 0.8           # bare share of a cell's judged texels
P2_JUDGED = 0.5          # judged share of a cell for it to count
P2_LAWN_HA = 0.5         # a lawn: bare cells joined over this area
P2_BANK_SLOPE = (20.0, 50.0)   # degrees: a bank between these, beside water, must carry a cover layer
P2_BANK_NEAR = 12.0      # m from the water's edge
P2_BANK_HA = 0.2
P2_RING = 60.0           # m beyond a settlement's reach: its own edge ground (the lawns D008 and D034 were in)
# P3: a paint class jump across a settlement's edge ring (D028, D013).
P3_IN, P3_OUT = 0.8, 40.0     # inside: 0.8 of the radius (its own ground); outside: m past the reach (the countryside)
P3_ANGLES = 32
P3_JUMP = 0.10           # sRGB distance (0-1 per channel, Euclidean) between the mean colours inside and outside
P3_SHARE = 0.6           # share of the angles that must jump
# P4: colour outliers among the ground's cells (51 m), against a ring of cells 4-8 cells (200-400 m) round them: a band as wide as
# D033's (300 m) is judged against the ground beyond it, not against itself.
P4_RING = (4, 8)
P4_DARK, P4_LIGHT = 0.45, 2.2  # luminance ratio to the neighbours' median
P4_MIN_CELLS = 4         # cells joined (about 1 ha): a band or a patch, not a single bush of paint
P4_MIN_LUM = 0.02        # neighbours darker than this are not judged (water, night) -- linear luminance
# P5: emitters per square km against emitters.tsv.


# ---------------------------------------------------------------------------------------------------------------- materials

def season_attrs(body):
    """(attributes, {texture type: name}, {flag: value}) of one terrain_material element (its open tag and body)."""
    head = re.match(r'<terrain_material\b([^>]*)>', body)
    attrs = dict(re.findall(r'([\w]+)="([^"]*)"', head.group(1))) if head else {}
    tex = dict(re.findall(r'<texture type="(\w+)" name="([^"]*)"', body))
    flags = dict(re.findall(r'<flag name="(\w+)" value="(\w+)"', body))
    return attrs, tex, flags


def read_materials(path, names=None):
    """{material name: (attrs, tex, flags)} of a terrain_materials.xml; names: only these (the file is 8.7 MB)."""
    out = {}
    if not path or not os.path.exists(path):
        return out
    xs = open(path, encoding='utf-8', errors='ignore').read()
    for m in re.finditer(r'<terrain_material\b[^>]*name="([^"]+)".*?</terrain_material>', xs, re.S):
        if names is None or m.group(1) in names:
            out[m.group(1)] = season_attrs(m.group(0))
    return out


def splat_branch(attrs, tex):
    """The shader's splatting branch: a splatting map with a big-detail mode (terrain_materials.drawn: diffuse x dot(area, splat), the
    splat sampled once over the whole terrain). D033: cwe_t98aa2f19b7's lookup came out empty, the slot black."""
    return tex.get('splattingmap') not in ('', 'none', None) and attrs.get('bigdetailmap_mode', '0').strip() not in ('', '0')


def terrain_class(attrs, tex, flags):
    """The (shader, flags) class of a terrain material: what changes the shader's path, not its numbers."""
    mode = attrs.get('bigdetailmap_mode', '0').strip() or '0'
    alb = attrs.get('albedo_factor_mode', '0').strip() or '0'
    parts = ['terrain', 'splat' if splat_branch(attrs, tex) else f'detail{mode}', f'albedo{alb}']
    for f in ('use_transparency_of_diffuse_alpha', 'use_transparency_of_ground_slope', 'use_parallax', 'use_displacement_mapping'):
        if flags.get(f) == 'true':
            parts.append(f.replace('use_', ''))
    return ':'.join(parts)


def load_classes(path=os.path.join(HERE, 'material_classes.tsv')):
    """[(regex, status, evidence)]: status proven | bad; a class matching no row is 'look unverified'."""
    out = []
    for l in open(path, encoding='utf-8'):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        out.append((re.compile(f[0] + '$'), f[1], f[2] if len(f) > 2 else ''))
    return out


def class_status(cls, table):
    for rx, st, ev in table:
        if rx.match(cls):
            return st, ev
    return 'unverified', ''


def texture_index(modules):
    import tpac
    tpac.CACHE = os.path.join(kit.CACHE, 'tpac_index.pkl')
    return tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])


def texture_means(modules, names, index=None):
    """{texture: mean sRGB (0-1) of its 32 px mip, or None (not in the packages)}; cached by name in cwe_inspect\\m6."""
    import tpac
    cp = os.path.join(M6_CACHE, 'texture_means.json')
    means = json.load(open(cp, encoding='utf-8')) if os.path.exists(cp) else {}
    missing = sorted(set(n for n in names if n) - set(means))
    if missing:
        index = index or texture_index(modules)
        for t in missing:
            e = index.get(t)
            if e is None:
                means[t] = None
                continue
            try:
                a = tpac.read(e, max(0, e['mips'] - 6)).astype(np.float32) / 255.0
                means[t] = [float(v) for v in a.reshape(-1, a.shape[-1]).mean(0)[:3]] if a.ndim == 3 else [float(a.mean())] * 3
            except (ValueError, OSError) as ex:
                means[t] = 'unread: ' + str(ex)[:60]
        os.makedirs(M6_CACHE, exist_ok=True)
        with open(cp, 'w', encoding='utf-8') as fh:
            json.dump(means, fh)
    return means


def lin(c):
    return np.power(np.clip(np.asarray(c, np.float32), 0, 1), 2.2)


def srgb(c):
    return np.power(np.clip(np.asarray(c, np.float32), 0, 1), 1 / 2.2)


def material_colour(attrs, tex, means):
    """Linear mean colour of a terrain material as the shader draws it (get_terrain_material_col), or None if its diffuse is unknown.
    The splatting branch (D033) is drawn black: its lookup is proven empty (material_classes.tsv)."""
    d = means.get(tex.get('diffusemap'))
    if not isinstance(d, list):
        return None
    c = lin(d)
    mode = attrs.get('bigdetailmap_mode', '0').strip() or '0'
    if splat_branch(attrs, tex):
        return np.zeros(3, np.float32)
    a = means.get(tex.get('areamap'))
    if mode != '0' and isinstance(a, list):
        k = float(attrs.get('bigdetailmap_weight', '0') or 0)
        c = c * (1 - k) + (c * lin(a) if mode == '2' else lin(a)) * k
    am = attrs.get('albedo_factor_mode', '0').strip() or '0'
    if am in ('1', '2') and attrs.get('albedo_factor_color'):
        f = np.array([float(v) for v in attrs['albedo_factor_color'].split(',')[:3]], np.float32)
        c = c + f if am == '1' else c * f
    return np.clip(c, 0, 1)


# ---------------------------------------------------------------------------------------------------------------- the world's paint

def read_palettes(M, scene):
    """(extras [names], {(node x, y): [16 slot entries: None = the scene's layer, else the extra's material name]}) or ([], {})."""
    p = os.path.join(M, f'terrain_palettes_{scene}.txt')
    extras, pals, nodes = [], {}, {}
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.split()
        if not f:
            continue
        if f[0] == 'extra':
            extras.append(f[1])
        elif f[0] == 'palette':
            pals[f[1]] = [None if s == '-' else extras[int(s[1:])] for s in f[2:]]
        elif f[0] == 'node':
            nodes[(int(f[1]), int(f[2]))] = f[3]
    return extras, {k: pals.get(v, [None] * 16) for k, v in nodes.items()}


class Paint:
    """A world's paint as the engine draws it, node by node (cached): coverage per slot, flora per texel, colour per slot."""

    def __init__(self, M, scene, materials=None, cache=8):
        import ground_stats as gs
        self.gs, self.M, self.scene = gs, M, scene
        self.w = gs.read_world(M, scene)
        L = self.w['layers']
        self.names = [b['name'][3:] if b['name'].startswith('ng_') else b['name'] for b in L]
        self.R = self.names.index('road') if 'road' in self.names else None
        self.ns, self.nx, self.ny = self.w['node_size'], self.w['nx'], self.w['ny']
        fk = gs.flora_kinds(self.w['modules'])
        self.fl = [b['flora'] for b in L]       # flora as placement reads it (read_world marks the slots the side masks cover)
        # textured as the shader draws it: only a scene layer flagged is_flora_layer draws no texture (a palette slot with side masks
        # still draws its extra's texture by its WGHT weight)
        self.fl_tex = [bool(re.search(r'is_flora_layer="true"', b['xml'])) for b in L]
        self.vecs = [gs.mesh_vector(gs.layer_meshes(b['xml']), fk, gs.DECOR) for b in L]
        self.grassy = np.array([v['small'] > 0 for v in self.vecs], bool)
        self.treey = np.array([v['tree'] > 0 for v in self.vecs], bool)
        self.bushd = np.array([(v['big'] + v['far']) if v['tree'] == 0 else 0.0 for v in self.vecs], np.float32)   # R4: bush density
        self.extras, self.pal = read_palettes(M, scene)
        self.mat_path = materials or MATERIALS_FILE[0] or os.path.join(M, 'ModuleData', 'terrain_materials.xml')
        want = {e + '_0' for e in self.extras}
        self.mats = {n[:-2]: v for n, v in read_materials(self.mat_path, want).items()}
        own = os.path.join(M, 'ModuleData', 'terrain_materials.xml')
        self.from_module = []     # an as-built copy lacking a name (made after it): taken from the module's file, and said so
        if os.path.abspath(self.mat_path) != os.path.abspath(own):
            rest = {n[:-2]: v for n, v in read_materials(own, {e + '_0' for e in self.extras if e not in self.mats}).items()}
            self.mats.update(rest)
            self.from_module = sorted(rest)
        import terrain_materials as tm
        self.layer_mats = [tm.merged(b['xml'], 'summer') for b in L]
        self.sea = grounds.sea_level(M, scene)
        self._cache, self._cap = OrderedDict(), cache
        self._colours = None

    # -- one node
    def node(self, x, y):
        k = (x, y)
        if k in self._cache:
            self._cache.move_to_end(k)
            return self._cache[k]
        gs = self.gs
        h, A = gs.world_node(self.w, x, y)
        nL = len(self.w['layers'])
        V = gs.visibility(self.fl, A[:nL])
        fm = gs.flora_maps(self.vecs, gs.placed(self.w['layers'], A, V))
        res = h.shape[0]
        T = self.textured(x, y, res, nL)
        d = dict(h=h, V=V, T=T, small=fm['small'], tree=fm['tree'], res=res, step=self.ns / (res - 1),
                 grass=(V * self.grassy[:, None, None]).sum(0), treew=(V * self.treey[:, None, None]).sum(0),
                 bushy=(V * self.bushd[:, None, None]).sum(0))
        self._cache[k] = d
        if len(self._cache) > self._cap:
            self._cache.popitem(last=False)
        return d

    def textured(self, x, y, res, nL):
        """[nL, res, res] texture coverage of node (x, y) from its WGHT weights alone (the side masks are flora, not paint)."""
        import ground_layers as gl
        from PIL import Image
        w = self.w
        ws = gl._node_weights(w['d']['chunks']['WGHT']['nodes'][w['index'](x, y)])
        A = np.zeros((nL, res, res), np.float32)
        for k, im in ws.items():
            if k >= nL:
                continue
            if w['transposed']:
                im = im.T
            if im.shape[0] != res:
                im = np.array(Image.fromarray(im).resize((res, res), Image.BILINEAR))
            A[k] = im / 255.0
        A[np.array(self.fl_tex, bool)] = 0.0
        A[0] = 1.0
        return gl.coverage(A)

    def slot_material(self, x, y, s):
        """(name, (attrs, tex, flags), is_extra) of slot s at node (x, y)."""
        p = self.pal.get((x, y))
        e = p[s] if p and s < len(p) else None
        if e:
            return e, self.mats.get(e), True
        return self.names[s] if s < len(self.names) else f'slot{s}', self.layer_mats[s] if s < len(self.layer_mats) else None, False

    def sample(self, X, Y, keys=('road', 'grass', 'small', 'treew', 'h')):
        """Values at scene metres (arrays): the nearest texel of each point's node."""
        X, Y = np.asarray(X, np.float64), np.asarray(Y, np.float64)
        out = {k: np.full(X.shape, np.nan, np.float32) for k in keys}
        ix = np.clip((X // self.ns).astype(int), 0, self.nx - 1)
        iy = np.clip((Y // self.ns).astype(int), 0, self.ny - 1)
        inside = (X >= 0) & (Y >= 0) & (X < self.nx * self.ns) & (Y < self.ny * self.ns)
        for nx_, ny_ in set(zip(ix[inside].tolist(), iy[inside].tolist())):
            sel = inside & (ix == nx_) & (iy == ny_)
            d = self.node(nx_, ny_)
            v = d['res'] - 1
            j = np.clip(np.round((X[sel] - nx_ * self.ns) / d['step']).astype(int), 0, v)
            i = np.clip(np.round((Y[sel] - ny_ * self.ns) / d['step']).astype(int), 0, v)
            for k in keys:
                if k == 'road':
                    road_ok = self.R is not None and not self.slot_material(nx_, ny_, self.R)[2]
                    out[k][sel] = d['T'][self.R][i, j] if road_ok else 0.0
                else:
                    out[k][sel] = d[k][i, j]
        return out

    # -- colour
    def colours(self):
        """{(node, slot): linear colour or None} for every slot drawn: the scene's layers and the palette's extras."""
        if self._colours is not None:
            return self._colours
        tex = set()
        for m in list(self.mats.values()) + self.layer_mats:
            if m:
                tex |= {m[1].get('diffusemap'), m[1].get('areamap')}
        self.means = texture_means(self.w['modules'], tex)
        self._colours = {}
        for y in range(self.ny):
            for x in range(self.nx):
                for s in range(len(self.names)):
                    _, m, _ = self.slot_material(x, y, s)
                    self._colours[(x, y, s)] = material_colour(m[0], m[1], self.means) if m else None
        return self._colours

    def colour_node(self, x, y):
        """[res, res, 3] linear ground colour of node (x, y): sum over textured slots of coverage x the slot's colour."""
        d = self.node(x, y)
        C = self.colours()
        out = np.zeros(d['T'].shape[1:] + (3,), np.float32)
        for s in range(d['T'].shape[0]):
            if self.fl_tex[s]:
                continue
            c = C.get((x, y, s))
            if c is not None:
                out += d['T'][s][..., None] * c
        return out


def settlements(M, scene):
    """[(id, x, y (scene m), radius, reach, gate x, gate y)]."""
    out = []
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        try:
            out.append((f[0], float(f[2]), float(f[3]), float(f[6]), float(f[7]), float(f[4]), float(f[5])))
        except (ValueError, IndexError):
            pass
    return out


def in_towns(X, Y, T, pad):
    m = np.zeros(np.shape(X), bool)
    for _, tx, ty, _, reach, _, _ in T:
        m |= np.hypot(X - tx, Y - ty) <= reach + pad
    return m


# ---------------------------------------------------------------------------------------------------------------- R3

def r3_edge(cov, grass, judged):
    """One edge's verdict from its centre samples: (sev or None, share reading as road, share with grass on it, samples judged)."""
    n = int(judged.sum())
    if n < R3_MIN:
        return None, float('nan'), float('nan'), n
    share = float((cov[judged] >= R3_READ).mean())
    gshare = float((grass[judged] > R3_GRASS).mean())
    sev = 'fail' if share < R3_FAIL else ('finding' if share < R3_SHARE or gshare > 1 - R3_SHARE else None)
    return sev, share, gshare, n


def r3(M, scene, P=None):
    """R3: every road graph edge and land path reads as road: road paint 0.6 or more (coverage, under the slots above it) on 90 % of
    its centre samples, and no grass-bearing layer over 0.5 on it. Samples inside a settlement's reach + 20 m are the settlement's
    ground (exempt, counted). An edge under 50 % fails."""
    import road_rules
    from geometry import polyline_points
    P = P or Paint(M, scene)
    r = Result('R3', 'roads read: road paint 0.6+ on 90 % of the centre, no grass on the carriageway')
    T = settlements(M, scene)
    tot = dict(n=0, read=0, grass=0)
    by_kind = {}
    for e in road_rules.edges(M, scene):
        r.cov['eligible'] += 1
        pts = np.array(polyline_points([tuple(p) for p in e['pts']], R3_STEP))
        s = P.sample(pts[:, 0], pts[:, 1], ('road', 'grass'))
        judged = ~in_towns(pts[:, 0], pts[:, 1], T, R3_TOWN) & ~np.isnan(s['road'])
        sev, share, gshare, n = r3_edge(s['road'], s['grass'], judged)
        if n < R3_MIN:
            r.exempt('inside a settlement or a stub (under 10 samples outside)')
            continue
        r.cov['judged'] += 1
        tot['n'] += n
        tot['read'] += int((s['road'][judged] >= R3_READ).sum())
        tot['grass'] += int((s['grass'][judged] > R3_GRASS).sum())
        k = by_kind.setdefault(e['kind'], [0, 0, 0])
        k[0] += 1
        k[1] += sev is not None
        k[2] += n
        if sev:
            mid = pts[judged][len(pts[judged]) // 2]
            r.add(sev, f"{e['kind']} {e['id']}", f'({mid[0]:.0f},{mid[1]:.0f}) scene',
                  f"{share:.0%} of {n} centre samples read as road (coverage median {np.median(s['road'][judged]):.2f}); "
                  f"grass on {gshare:.0%}", key=e['id'])
    if tot['n']:
        r.notes.append(f"{tot['n']} centre samples: {tot['read'] / tot['n']:.0%} read as road, grass on {tot['grass'] / tot['n']:.0%}; by kind (edges, "
                       f"not reading, samples): " + ', '.join(f'{k} {v[0]}/{v[1]}/{v[2]}' for k, v in sorted(by_kind.items())))
    if P.R is None:
        r.cant('the world', '-', 'no road layer among the scene layers')
    return r


# ---------------------------------------------------------------------------------------------------------------- R4

def r4_edge(bushy, judged):
    """One edge's verdict from its carriageway samples: (sev or None, share with bushes on it, samples judged)."""
    n = int(judged.sum())
    if n < R3_MIN:
        return None, float('nan'), n
    share = float((bushy[judged] > R4_BUSH).mean())
    return ('fail' if share > R4_FAIL else 'finding' if share > R4_SHARE else None), share, n


def r4(M, scene, P=None, W=None):
    """R4: no bushes or tall clumps on a way's carriageway, painted (the bush-bearing layers' visible weight) or placed (W's flora
    rows matching R4_PLACED). Inside a settlement's reach + R3_TOWN: exempt, counted."""
    import road_rules
    from geometry import polyline_points
    P = P or Paint(M, scene)
    r = Result('R4', 'bushes and tall clumps on roads, tracks and footpaths (painted and placed)')
    T = settlements(M, scene)
    Fx = None
    if W is not None:
        ks = [k for k in range(getattr(W, 'n_base', 0), len(W.rows)) if W.rows[k][4] == 'flora' and R4_PLACED.search(W.rows[k][5])]
        if ks:
            Fx = (np.array(ks), W.M[ks][:, :2, 3])
    by_kind = {}
    E = road_rules.edges(M, scene)
    laid = road_rules.lg_laid(E)
    for e in E:
        r.cov['eligible'] += 1
        if laid.get(e['id']):
            r.exempt('a land-growth connector: judged as its laid lg_ way (D067)')
            continue
        pts = np.array(polyline_points([tuple(p) for p in e['pts']], R4_STEP))
        if len(pts) < 2:
            r.exempt('a way of one point')
            continue
        half = e['half'] * R4_CORE.get(e['kind'], 1.0)
        d = np.gradient(pts, axis=0)
        nrm = np.stack([-d[:, 1], d[:, 0]], 1) / np.maximum(np.hypot(d[:, 0], d[:, 1]), 1e-6)[:, None]
        offs = np.arange(-half, half + 1e-6, R4_STEP) if half >= R4_STEP else np.array([0.0])
        X = (pts[:, None, 0] + nrm[:, None, 0] * offs[None]).ravel()
        Y = (pts[:, None, 1] + nrm[:, None, 1] * offs[None]).ravel()
        s = P.sample(X, Y, ('bushy',))
        judged = ~in_towns(X, Y, T, R3_TOWN) & ~np.isnan(s['bushy'])
        sev, share, n = r4_edge(s['bushy'], judged)
        placed = []
        if Fx is not None and n >= R3_MIN:
            lo, hi = pts.min(0) - half, pts.max(0) + half
            cand = np.nonzero((Fx[1][:, 0] >= lo[0]) & (Fx[1][:, 0] <= hi[0]) & (Fx[1][:, 1] >= lo[1]) & (Fx[1][:, 1] <= hi[1]))[0]
            if len(cand):
                Q = Fx[1][cand]
                a, b = pts[:-1], pts[1:]
                dd = b - a
                t = np.clip(((Q[:, None, :] - a[None]) * dd[None]).sum(-1) / np.maximum((dd * dd).sum(-1), 1e-9)[None], 0, 1)
                q = a[None] + t[..., None] * dd[None]
                dist = np.hypot(*(Q[:, None, :] - q).transpose(2, 0, 1)).min(1)
                on = cand[(dist <= half) & ~in_towns(Q[:, 0], Q[:, 1], T, R3_TOWN)]
                placed = [W.rows[int(Fx[0][i])][5] for i in on]
        if n < R3_MIN:
            r.exempt('inside a settlement or a stub (under 10 samples outside)')
            continue
        r.cov['judged'] += 1
        k = by_kind.setdefault(e['kind'], [0, 0, 0])
        k[0] += 1
        k[2] += n
        if sev or placed:
            k[1] += 1
            bad = judged & (s['bushy'] > R4_BUSH)
            at = (X[bad].mean(), Y[bad].mean()) if bad.any() else tuple(pts[len(pts) // 2])
            r.add(sev or 'finding', f"{e['kind']} {e['id']}", f'({at[0]:.0f},{at[1]:.0f}) scene',
                  f"bushes and tall clumps at a density over {R4_BUSH:g} on {share:.0%} of {n} carriageway samples (within {half:.2f} m of the centre)"
                  + (f"; {len(placed)} placed bushes or clumps on it ({', '.join(sorted(set(placed))[:4])})" if placed else ''), key=e['id'])
    r.notes.append('by kind (edges judged, with bushes, samples): ' + ', '.join(f'{k} {v[0]}/{v[1]}/{v[2]}' for k, v in sorted(by_kind.items())))
    if P.R is None:
        r.cant('the world', '-', 'no road layer among the scene layers')
    return r


# ---------------------------------------------------------------------------------------------------------------- W9r

def w9r(M, scene, P=None):
    """W9 in lanes and doors (plan 8.1 W9): the tree layers' visible weight is zero within half a texel plus a crown radius of every
    carriageway (its half width) and within 8 m of every settlement gate. Per edge with tree texels: a finding; the world's total over
    W9R_MAX: a fail."""
    import road_rules
    from geometry import polyline_points
    P = P or Paint(M, scene)
    r = Result('W9r', 'scattered trees in lanes and doors (tree layers within a texel and a crown of the carriageway)')
    T = settlements(M, scene)
    half_texel = P.ns / 256 / 2      # the coarsest weight level's texel (6.36 m), the worst case
    total = 0
    for e in road_rules.edges(M, scene):
        r.cov['eligible'] += 1
        pts = np.array(polyline_points([tuple(p) for p in e['pts']], R3_STEP))
        if len(pts) < 2:
            r.exempt('a road of one point')
            continue
        d = np.gradient(pts, axis=0)
        nrm = np.stack([-d[:, 1], d[:, 0]], 1) / np.maximum(np.hypot(d[:, 0], d[:, 1]), 1e-6)[:, None]
        reach = e['half'] + half_texel + W9R_CROWN
        offs = np.linspace(-reach, reach, max(3, int(2 * reach / 1.5) | 1))
        X = (pts[:, None, 0] + nrm[:, None, 0] * offs[None]).ravel()
        Y = (pts[:, None, 1] + nrm[:, None, 1] * offs[None]).ravel()
        keep = ~in_towns(X, Y, T, 0.0)
        if not keep.any():
            r.exempt('inside a settlement')
            continue
        r.cov['judged'] += 1
        s = P.sample(X[keep], Y[keep], ('treew',))
        bad = s['treew'] > W9R_TREE
        nb = int(bad.sum())
        if nb:
            texels = max(1, int(round(nb * (2 * reach / (len(offs) - 1)) * R3_STEP / (P.ns / 256) ** 2)))   # in 6.36 m texels
            total += texels
            r.add('finding', f"{e['kind']} {e['id']}", f'({X[keep][bad].mean():.0f},{Y[keep][bad].mean():.0f}) scene',
                  f'tree layers over {W9R_TREE} at {nb} lane samples (about {texels} texels) within {reach:.1f} m of the centre', key=e['id'])
    for sid, tx, ty, rad, reach, gx, gy in T:
        r.cov['eligible'] += 1
        a = np.linspace(0, 2 * np.pi, 24, endpoint=False)
        rr = np.linspace(0, W9R_DOOR, 5)
        X = (gx + np.outer(rr, np.cos(a))).ravel()
        Y = (gy + np.outer(rr, np.sin(a))).ravel()
        s = P.sample(X, Y, ('treew',))
        if np.isnan(s['treew']).all():
            r.exempt('gate outside the world')
            continue
        r.cov['judged'] += 1
        nb = int((s['treew'] > W9R_TREE).sum())
        if nb:
            r.add('finding', f'{sid} gate', f'({gx:.0f},{gy:.0f}) scene', f'tree layers over {W9R_TREE} at {nb} of {len(X)} samples within {W9R_DOOR:.0f} m of the gate', key=f'{sid}:gate')
    if total > W9R_MAX:
        r.add('fail', 'the world', '-', f'about {total} tree texels in lanes: over {W9R_MAX}', key='total')
    r.notes.append(f'about {total} tree texels in lanes')
    return r


# ---------------------------------------------------------------------------------------------------------------- P1

def ruts_rows(M, scene):
    """[(kind, texture, alpha)] of the road ruts table (RoadRuts.cs lays them as deferred mesh decals), or []."""
    p = os.path.join(M, f'road_ruts_{scene}.tsv')
    out = []
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        if len(f) >= 12:
            out.append((f[0], f[6], float(f[11]), float(f[4]), float(f[5])))
    return out


def p1(M, scene, P=None, markers=None, profile=None):
    """P1: every material the world draws resolves to textures that exist, and every (shader, flags) class in use is on
    material_classes.tsv as proven (by a game crop) or bad (a proven fault); else it is listed "look unverified".
    Terrain: the scene's layers and the palette's extras (with the texels they cover); decals: the road ruts table (when the profile
    draws it), the packs' decal components (the kit's markers)."""
    P = P or Paint(M, scene)
    r = Result('P1', 'materials resolve; every (shader, flags) class in use proven, else "look unverified"')
    table = load_classes()
    index = texture_index(P.w['modules'])
    use = {}                 # class -> dict(n materials, texels, examples)

    def add_use(cls, name, area, where):
        u = use.setdefault(cls, dict(n=set(), ha=0.0, where=[]))
        u['n'].add(name)
        u['ha'] += area
        if where and len(u['where']) < 6 and where not in u['where']:
            u['where'].append(where)

    missing = {}
    for y in range(P.ny):
        for x in range(P.nx):
            d = P.node(x, y)
            for s in range(d['T'].shape[0]):
                if P.fl_tex[s]:
                    continue
                cov = float(d['T'][s].sum())
                if cov < 1.0:
                    continue
                name, m, extra = P.slot_material(x, y, s)
                r.cov['eligible'] += 1
                if m is None:
                    r.cant(name, f'node {x}_{y} slot {s}', f'material {name} not in {os.path.basename(P.mat_path)}', key=f'{name}')
                    continue
                r.cov['judged'] += 1
                attrs, tex, flags = m
                for t in ('diffusemap', 'normalmap', 'areamap', 'splattingmap'):
                    v = tex.get(t)
                    if v and v != 'none' and v not in index:
                        missing.setdefault((name, t, v), []).append(f'{x}_{y}')
                add_use(terrain_class(attrs, tex, flags), name, cov * d['step'] ** 2 / 1e4, f'{x}_{y}' + ('' if not extra else f' slot {s}'))
    for (name, t, v), nodes in missing.items():
        r.add('fail', name, 'nodes ' + ' '.join(nodes[:5]), f'its {t} {v} is in no package: the slot draws black', key=f'{name}:{t}')
    ruts = ruts_rows(M, scene)
    on = (profile or {}).get('road_ruts')
    if ruts:
        k = {}
        for kind, tx, al, hl, hw in ruts:
            k.setdefault((kind, tx), []).append(hl / max(hw, 1e-3))
        for (kind, tx), asp in k.items():
            cls = 'mesh_decal:deferred_decal' + (':stretched' if np.median(asp) > 6 else '')
            add_use(cls, f'ruts {kind} {tx}', 0.0, f'{len(asp)} decals, length {np.median(asp):.0f}x width')
            if tx not in index:
                r.add('fail', f'ruts {kind}', '-', f'texture {tx} is in no package', key=f'ruts:{kind}')
        if on is not None and str(on) != '1':
            r.notes.append(f'road ruts table present ({len(ruts)} rows) but road_ruts={on} in the profile: the decals are not drawn')
    for mk in markers or ():
        if mk[0] in ('decal', 'road_part'):
            add_use('decal_component:' + mk[0], mk[1], 0.0, None)
    for cls, u in sorted(use.items()):
        st, ev = class_status(cls, table)
        r.notes.append(f'class {cls}: {st}; {len(u["n"])} materials, {u["ha"]:.0f} ha' + (f' ({ev})' if ev else ''))
        if st == 'proven':
            continue
        ex = ', '.join(sorted(u['n'])[:4])
        sev = 'fail' if st == 'bad' else 'finding'
        what = {'bad': 'a class proven to draw wrong: ' + ev, 'absent': 'a class proven to draw nothing: ' + ev}.get(
            st, 'look unverified: no game crop proves this class')
        r.add(sev, cls, ' '.join(u['where'][:4]) or '-', f"{what}; {len(u['n'])} materials ({ex}), {u['ha']:.1f} ha", key=cls)
    r.notes.append(f'materials from {P.mat_path}' + (f'; {len(P.from_module)} extras it lacks from the module file '
                                                      f'({", ".join(P.from_module[:4])})' if P.from_module else ''))
    return r


# ---------------------------------------------------------------------------------------------------------------- P2

def cell_texels(res):
    """Texels a cell side at a node of res texels (nodes differ: weight levels 8 to 10)."""
    return max(1, (res - 1) // P2_CELLS)


def cells(mask, judged, c):
    """Per c x c cell: (bare share of judged texels, judged share) from two [res, res] masks."""
    n = (mask.shape[0] - 1) // c
    a = mask[:n * c, :n * c].reshape(n, c, n, c)
    j = judged[:n * c, :n * c].reshape(n, c, n, c)
    jn = j.sum((1, 3)).astype(np.float32)
    bare = (a & j).sum((1, 3)) / np.maximum(jn, 1)
    return bare, jn / (c * c)


def join(cellmask):
    """Connected groups (4-neighbour) of True cells: [[(i, j), ...]]."""
    seen = np.zeros_like(cellmask, bool)
    out = []
    H, Wd = cellmask.shape
    for i0, j0 in zip(*np.nonzero(cellmask)):
        if seen[i0, j0]:
            continue
        stack, grp = [(i0, j0)], []
        seen[i0, j0] = True
        while stack:
            i, j = stack.pop()
            grp.append((i, j))
            for a, b in ((i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1)):
                if 0 <= a < H and 0 <= b < Wd and cellmask[a, b] and not seen[a, b]:
                    seen[a, b] = True
                    stack.append((a, b))
        out.append(grp)
    return out


BARE_ROLE = re.compile(r'rock|cliff|sand|beach|soil|mud|plough|field|farm|road|path|snow|gravel|dirt|town|street|paved|stone', re.I)


def bare_by_design(name, m):
    """A slot whose layer or diffuse names bare ground (rock, soil, field, road, street ...): no cover expected on it."""
    return bool(BARE_ROLE.search(name) or (m and BARE_ROLE.search(m[1].get('diffusemap', '') or '')))


def water_mask(M, scene, P, x, y, d):
    """[res, res] texels of node (x, y) under water the game draws: the coarse ground under the sea, or inside a river section (its
    centre, half the bank-to-bank width)."""
    res, step = d['res'], d['step']
    wet = d['h'] < P.sea
    if not hasattr(P, '_rib'):
        P._rib = _ribbon_secs(M, scene)
    x0, y0 = x * P.ns, y * P.ns
    for s in P._rib:
        rad = max(3.0, 0.5 * s['width'])
        if not (x0 - rad <= s['x'] <= x0 + P.ns + rad and y0 - rad <= s['y'] <= y0 + P.ns + rad):
            continue
        j0, j1 = max(0, int((s['x'] - rad - x0) / step)), min(res, int((s['x'] + rad - x0) / step) + 2)
        i0, i1 = max(0, int((s['y'] - rad - y0) / step)), min(res, int((s['y'] + rad - y0) / step) + 2)
        if j0 >= j1 or i0 >= i1:
            continue
        J, I = np.meshgrid(np.arange(j0, j1), np.arange(i0, i1))
        wet[i0:i1, j0:j1] |= np.hypot(x0 + J * step - s['x'], y0 + I * step - s['y']) <= rad
    return wet


def p2(M, scene, P=None):
    """P2, bare lawns and banks (D008, D034): land that should carry cover and carries none.
    - Lawns: 51 m cells where 80 % of the judged texels carry small flora under 5 (ground_stats' 'bare'), joined over 0.5 ha. Judged:
      land, off roads, out of settlement cores, under 35 degrees, in a layer whose name does not say it is bare by design (rock, soil,
      field, road, ...). Within 60 m of a settlement's reach a lawn is its edge ground (D008, D034's place).
    - Banks: texels 20-50 degrees within 12 m of water drawn, with neither small flora nor a tree layer: joined over 0.2 ha."""
    P = P or Paint(M, scene)
    r = Result('P2', 'bare lawns and banks: a cover floor per land use; banks of 20-50 degrees by water carry cover')
    T = settlements(M, scene)
    P._rib = _ribbon_secs(M, scene)
    lawns, banks = [], []
    tot = dict(cells=0, bare=0)
    for y in range(P.ny):
        for x in range(P.nx):
            r.cov['eligible'] += 1
            d = P.node(x, y)
            res, step = d['res'], d['step']
            xs = x * P.ns + np.arange(res) * step
            ys = y * P.ns + np.arange(res) * step
            X, Y = np.meshgrid(xs, ys)
            wet = water_mask(M, scene, P, x, y, d)
            gy, gx = np.gradient(d['h'], step)
            slope = np.degrees(np.arctan(np.hypot(gx, gy)))
            core = np.zeros_like(wet)
            edge = np.zeros_like(wet)
            for _, tx, ty, rad, reach, _, _ in T:
                if abs(tx - xs.mean()) < P.ns / 2 + reach + P2_RING and abs(ty - ys.mean()) < P.ns / 2 + reach + P2_RING:
                    dd = np.hypot(X - tx, Y - ty)
                    core |= dd <= rad
                    edge |= (dd > rad) & (dd <= reach + P2_RING)
            road = P.sample(X.ravel(), Y.ravel(), ('road',))['road'].reshape(X.shape) >= 0.3 if P.R is not None else np.zeros_like(wet)
            bare_slot = np.array([bare_by_design(*P.slot_material(x, y, k)[:2]) for k in range(d['T'].shape[0])])
            by_design = (d['T'] * bare_slot[:, None, None]).sum(0) > 0.5
            if not ((~wet).any()):
                r.exempt('a node under water')
                continue
            r.cov['judged'] += 1
            judged = ~wet & ~core & ~road & (slope < 35.0) & ~by_design
            bare = d['small'] < P2_BARE
            c = cell_texels(res)
            b, js = cells(bare, judged, c)
            cm = (b >= P2_SHARE) & (js >= P2_JUDGED)
            tot['cells'] += int((js >= P2_JUDGED).sum())
            tot['bare'] += int(cm.sum())
            cell_ha = (c * step) ** 2 / 1e4
            for g in join(cm):
                ha = len(g) * cell_ha
                if ha < P2_LAWN_HA:
                    continue
                ci = np.mean([p[0] for p in g]) * c + c / 2
                cj = np.mean([p[1] for p in g]) * c + c / 2
                px, py = x * P.ns + cj * step, y * P.ns + ci * step
                ii, jj = min(res - 1, int(ci)), min(res - 1, int(cj))
                where = next((sid for sid, tx, ty, rad, reach, _, _ in T if math.hypot(px - tx, py - ty) <= reach + P2_RING), None)
                lawns.append((ha, px, py, where, bool(edge[ii, jj])))
            # banks
            near = np.zeros_like(wet)
            k = max(1, int(round(P2_BANK_NEAR / step)))
            for di in range(-k, k + 1):
                for dj in range(-k, k + 1):
                    if di * di + dj * dj <= k * k:
                        near |= np.roll(np.roll(wet, di, 0), dj, 1)
            bank = near & ~wet & (slope >= P2_BANK_SLOPE[0]) & (slope <= P2_BANK_SLOPE[1]) & ~core & ~road
            nocover = bank & (d['small'] < P2_BARE) & (d['treew'] < 0.3)
            if nocover.any():
                b2, _ = cells(nocover, np.ones_like(nocover), c)
                for g in join(b2 > 0):
                    ha = sum(b2[p] for p in g) * (c * step) ** 2 / 1e4
                    if ha < P2_BANK_HA:
                        continue
                    ci = np.mean([p[0] for p in g]) * c + c / 2
                    cj = np.mean([p[1] for p in g]) * c + c / 2
                    banks.append((ha, x * P.ns + cj * step, y * P.ns + ci * step))
    lawns.sort(reverse=True)
    banks.sort(reverse=True)
    for ha, px, py, where, edge in lawns:
        r.add('finding', f'lawn {where or "countryside"}' + (' edge ground' if edge else ''), f'({px:.0f},{py:.0f}) scene',
              f'{ha:.1f} ha of judged land with small flora under {P2_BARE:g} on {P2_SHARE:.0%} of it', key=f'lawn:{px:.0f}:{py:.0f}')
    for ha, px, py in banks:
        r.add('finding', 'bare bank', f'({px:.0f},{py:.0f}) scene', f'{ha:.2f} ha of {P2_BANK_SLOPE[0]:.0f}-{P2_BANK_SLOPE[1]:.0f} degree bank within '
              f'{P2_BANK_NEAR:.0f} m of water with no cover layer', key=f'bank:{px:.0f}:{py:.0f}')
    r.notes.append(f"{tot['bare']} of {tot['cells']} judged cells bare; {len(lawns)} lawns ({sum(l[0] for l in lawns):.0f} ha, "
                   f"{sum(1 for l in lawns if l[3])} by a settlement), {len(banks)} bare banks ({sum(b[0] for b in banks):.1f} ha)")
    return r


def _ribbon_secs(M, scene):
    """River sections: centre, half width (from its two bank points) -- scene metres."""
    out = []
    p = os.path.join(M, f'water_ribbons_{scene}.tsv')
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        try:
            lx, ly, rx, ry = (float(v) for v in f[6:10])
            out.append(dict(x=float(f[3]), y=float(f[4]), width=math.hypot(lx - rx, ly - ry)))
        except (ValueError, IndexError):
            pass
    return out


# ---------------------------------------------------------------------------------------------------------------- P3, P4

def colour_at(P, X, Y):
    """Linear ground colour at scene points (nearest texel)."""
    X, Y = np.asarray(X, np.float64), np.asarray(Y, np.float64)
    out = np.full(X.shape + (3,), np.nan, np.float32)
    ix = np.clip((X // P.ns).astype(int), 0, P.nx - 1)
    iy = np.clip((Y // P.ns).astype(int), 0, P.ny - 1)
    inside = (X >= 0) & (Y >= 0) & (X < P.nx * P.ns) & (Y < P.ny * P.ns)
    for a, b in set(zip(ix[inside].tolist(), iy[inside].tolist())):
        sel = inside & (ix == a) & (iy == b)
        C = P.colour_node(a, b)
        d = P.node(a, b)
        v = d['res'] - 1
        j = np.clip(np.round((X[sel] - a * P.ns) / d['step']).astype(int), 0, v)
        i = np.clip(np.round((Y[sel] - b * P.ns) / d['step']).astype(int), 0, v)
        out[sel] = C[i, j]
    return out


def ring_jump(inner, outer):
    """(share of angles whose sRGB colours differ by over P3_JUMP, the median difference) from [n, 3] linear colours each side."""
    ok = ~np.isnan(inner).any(1) & ~np.isnan(outer).any(1)
    if not ok.any():
        return float('nan'), float('nan')
    dif = np.linalg.norm(srgb(inner[ok]) - srgb(outer[ok]), axis=1)
    return float((dif > P3_JUMP).mean()), float(np.median(dif))


def p3(M, scene, P=None):
    """P3, paint discs and rings (D028, D013): the ground's colour 15 m inside a settlement's reach against 15 m outside, at 32 angles;
    a jump over 0.12 (sRGB) at half of them is a finding (a disc seen from the air)."""
    P = P or Paint(M, scene)
    r = Result('P3', "paint discs and rings: the ground's colour across a settlement's edge")
    a = np.linspace(0, 2 * np.pi, P3_ANGLES, endpoint=False)
    for sid, tx, ty, rad, reach, _, _ in settlements(M, scene):
        r.cov['eligible'] += 1
        ri, ro = P3_IN * rad, reach + P3_OUT
        ci = colour_at(P, tx + ri * np.cos(a), ty + ri * np.sin(a))
        co = colour_at(P, tx + ro * np.cos(a), ty + ro * np.sin(a))
        share, med = ring_jump(ci, co)
        if math.isnan(share):
            r.exempt('outside the world')
            continue
        r.cov['judged'] += 1
        if share >= P3_SHARE:
            li = float(np.nanmean(srgb(ci), 0).mean())
            lo = float(np.nanmean(srgb(co), 0).mean())
            r.add('finding', sid, f'({tx:.0f},{ty:.0f}) scene r {reach:.0f} m', f'the ground jumps in colour across its edge at {share:.0%} of '
                  f'{P3_ANGLES} angles (median {med:.2f}; inside {li:.2f}, outside {lo:.2f} sRGB lightness): a disc', key=sid)
    return r


def lum(c):
    return c[..., 0] * 0.2126 + c[..., 1] * 0.7152 + c[..., 2] * 0.0722


def p4(M, scene, P=None):
    """P4, colour outliers (D033's black band, D033b's charcoal): a 51 m ground cell's luminance against the median of a ring of cells
    4 to 8 cells (200-400 m) round it; under 0.45 or over 2.2 times is a finding, with the slot material that covers most of it."""
    P = P or Paint(M, scene)
    r = Result('P4', "colour outliers: a ground cell against its neighbours' median")
    n = P2_CELLS
    G = np.full((P.ny * n, P.nx * n), np.nan, np.float32)
    for y in range(P.ny):
        for x in range(P.nx):
            c = cell_texels(P.node(x, y)['res'])
            C = lum(P.colour_node(x, y))[:n * c, :n * c].reshape(n, c, n, c).mean((1, 3))
            G[y * n:(y + 1) * n, x * n:(x + 1) * n] = C
    H, Wd = G.shape
    k0, k1 = P4_RING
    pad = np.pad(G, k1, constant_values=np.nan)
    offs = [(i, j) for i in range(-k1, k1 + 1, 2) for j in range(-k1, k1 + 1, 2) if max(abs(i), abs(j)) >= k0]
    stack = np.stack([pad[k1 + i:k1 + i + H, k1 + j:k1 + j + Wd] for i, j in offs])
    med = np.nanmedian(stack, 0)
    r.cov['eligible'] = int(G.size)
    ok = med > P4_MIN_LUM
    r.cov['judged'] = int(ok.sum())
    r.exempt('neighbours too dark to judge (water)', int((~ok).sum()))
    ratio = np.where(ok, G / np.maximum(med, 1e-6), 1.0)
    bad = (ratio < P4_DARK) | (ratio > P4_LIGHT)
    cm = P.ns / n
    for g in join(bad):
        if len(g) < P4_MIN_CELLS:
            r.exempt(f'an outlier under {P4_MIN_CELLS} cells (a bush of paint, not a band)')
            continue
        i = int(round(np.mean([p[0] for p in g])))
        j = int(round(np.mean([p[1] for p in g])))
        nx_, ny_ = j // n, i // n
        d = P.node(nx_, ny_)
        c = cell_texels(d['res'])
        ci, cj = (i % n) * c, (j % n) * c
        top = int(np.argmax(d['T'][:, ci:ci + c, cj:cj + c].mean((1, 2)) * ~np.array(P.fl_tex)))
        name = P.slot_material(nx_, ny_, top)[0]
        px, py = (j + 0.5) * cm, (i + 0.5) * cm
        rt = float(np.mean([ratio[p] for p in g]))
        r.add('finding', name, f'({px:.0f},{py:.0f}) scene', f"{len(g)} cells {'darker' if rt < 1 else 'lighter'} than their neighbours ({rt:.2f} times "
              f"the median luminance); mostly slot {top} ({name})", key=f'{name}:{px:.0f}:{py:.0f}')
    return r


# ---------------------------------------------------------------------------------------------------------------- P5

def load_emitters(path=os.path.join(HERE, 'emitters.tsv')):
    out = []
    for l in open(path, encoding='utf-8'):
        if l.startswith('#') or not l.strip():
            continue
        f = l.rstrip(NL).split(TAB)
        out.append(dict(label=f[0], rx=re.compile(f[1], re.I), per_km2=float(f[2]), hours=f[3], why=f[4] if len(f) > 4 else ''))
    return out


def p5(M, scene, markers, area_km2):
    """P5, fog banks: emitter markers (the kit's particle components) per kind and per square km against emitters.tsv; a kind no row names
    is listed (its hours unknown: the packs hold no hours, every emitter runs all day)."""
    r = Result('P5', 'emitters per kind and square km against a list')
    E = load_emitters()
    count, unknown = {}, {}
    for mk in markers:
        if not mk[0].startswith('particle'):
            continue
        r.cov['eligible'] += 1
        e = next((e for e in E if e['rx'].search(mk[1])), None)
        if e is None:
            unknown[mk[1]] = unknown.get(mk[1], 0) + 1
            continue
        r.cov['judged'] += 1
        count[e['label']] = count.get(e['label'], 0) + 1
    for e in E:
        n = count.get(e['label'], 0)
        dens = n / max(area_km2, 1e-6)
        r.notes.append(f"{e['label']}: {n} ({dens:.1f} per km2, bar {e['per_km2']:g}; hours {e['hours']})")
        if dens > e['per_km2']:
            r.add('finding', e['label'], '-', f"{n} emitters, {dens:.1f} per km2 over the bar of {e['per_km2']:g} ({e['why']})", key=e['label'])
    for name, n in sorted(unknown.items(), key=lambda kv: -kv[1]):
        r.cov['judged'] += n
        if n > 20:
            r.add('finding', name, '-', f'{n} emitters of a kind no emitters.tsv row names (hours unknown)', key=f'unknown:{name}')
        else:
            r.exempt('a kind under 20 emitters no row names', n)
    return r


def markers_of(world):
    import wi
    p = os.path.join(wi.world_dir(world), 'markers.tsv')
    return [l.split('\t') for l in open(p, encoding='utf-8').read().splitlines()[1:]] if os.path.exists(p) else []


def run(M, scene, want, world=None, profile=None, P=None, W=None):
    """The M6 rules in want, sharing one Paint (kept in _shared for the next call on the same world)."""
    global _shared
    if P is None or (P.M, P.scene) != (M, scene):
        P = Paint(M, scene)
    _shared = P
    mk = markers_of(world or scene)
    out = []
    for rule in want:
        if rule == 'R3':
            out.append(r3(M, scene, P))
        elif rule == 'R4':
            out.append(r4(M, scene, P, W))
        elif rule == 'W9r':
            out.append(w9r(M, scene, P))
        elif rule == 'P1':
            out.append(p1(M, scene, P, mk, profile))
        elif rule == 'P2':
            out.append(p2(M, scene, P))
        elif rule == 'P3':
            out.append(p3(M, scene, P))
        elif rule == 'P4':
            out.append(p4(M, scene, P))
        elif rule == 'P5':
            out.append(p5(M, scene, mk, P.nx * P.ny * (P.ns / 1000) ** 2))
    return out


# ---------------------------------------------------------------------------------------------------------------- the picture

def picture(P, path, results=(), px=128):
    """A top-down picture of the world's ground in its mean material colours (sRGB), px a node, north up, with the findings of
    results marked: R3 red, W9r orange, P2 lawns yellow and banks cyan, P3 magenta rings, P4 white boxes. -> path."""
    from PIL import Image, ImageDraw
    img = np.zeros((P.ny * px, P.nx * px, 3), np.uint8)
    for y in range(P.ny):
        for x in range(P.nx):
            C = srgb(P.colour_node(x, y))
            res = C.shape[0]
            idx = np.linspace(0, res - 1, px).round().astype(int)
            img[y * px:(y + 1) * px, x * px:(x + 1) * px] = (np.clip(C[np.ix_(idx, idx)], 0, 1) * 255).astype(np.uint8)
    im = Image.fromarray(img[::-1])         # scene y grows north: the first row is the south edge
    dr = ImageDraw.Draw(im)
    H = P.ny * px
    k = px / P.ns
    colour = dict(R3=(255, 40, 40), W9r=(255, 150, 0), P3=(255, 0, 255), P4=(255, 255, 255))
    for res_ in results:
        for f in res_.findings:
            m = re.match(r'\((-?[\d.]+),(-?[\d.]+)\)', f['place'])
            if not m:
                continue
            X, Y = float(m.group(1)) * k, H - float(m.group(2)) * k
            c = colour.get(res_.rule, (255, 255, 0))
            if res_.rule == 'P2':
                c = (0, 230, 255) if f['obj'] == 'bare bank' else (255, 255, 0)
            rr = 6 if res_.rule in ('P3', 'P4') else 2
            dr.ellipse((X - rr, Y - rr, X + rr, Y + rr), outline=c)
    im.save(path)
    return path
