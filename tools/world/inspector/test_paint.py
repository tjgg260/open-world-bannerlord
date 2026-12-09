"""M6 rules (paint.py) on synthetic worlds: R3, W9r, P1's classes and colours, P2's cells, P3, P4, P5. python -I test_paint.py"""
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import paint  # noqa: E402

NL, TAB = chr(10), chr(9)


class FakePaint:
    """A world of nx x ny nodes of ns m, res texels: road coverage, grass, small flora, tree weight and colour from functions of (x, y)."""

    def __init__(self, road=lambda x, y: 0.0, grass=lambda x, y: 0.0, tree=lambda x, y: 0.0, colour=lambda x, y: (0.2, 0.3, 0.1),
                 small=lambda x, y: 50.0, nx=2, ny=2, ns=512.0, res=257):
        self.f = dict(road=road, grass=grass, treew=tree, small=small)
        self.colour = colour
        self.nx, self.ny, self.ns, self.res = nx, ny, ns, res
        self.fl_tex = [False] * 4
        self.R = 1

    def sample(self, X, Y, keys=('road',)):
        X, Y = np.asarray(X, float), np.asarray(Y, float)
        inside = (X >= 0) & (Y >= 0) & (X < self.nx * self.ns) & (Y < self.ny * self.ns)
        out = {}
        for k in keys:
            v = np.array([self.f[k](x, y) for x, y in zip(X.ravel(), Y.ravel())], np.float32).reshape(X.shape)
            out[k] = np.where(inside, v, np.nan)
        return out

    def node(self, x, y):
        step = self.ns / (self.res - 1)
        T = np.zeros((4, self.res, self.res), np.float32)
        T[2] = 1.0
        return dict(res=self.res, step=step, T=T)

    def colour_node(self, x, y):
        step = self.ns / (self.res - 1)
        xs = x * self.ns + np.arange(self.res) * step
        ys = y * self.ns + np.arange(self.res) * step
        out = np.zeros((self.res, self.res, 3), np.float32)
        for i, yy in enumerate(ys):
            for j, xx in enumerate(xs[::16]):
                out[i, j * 16:(j + 1) * 16] = paint.lin(self.colour(xx, yy))
        return out

    def slot_material(self, x, y, s):
        return f'slot{s}', None, False


def module(roads=(), towns=()):
    d = tempfile.mkdtemp()
    with open(os.path.join(d, 'native_scene_map_w.txt'), 'w') as f:
        f.write('cx0=0' + NL + 'cy0=0' + NL)
    with open(os.path.join(d, 'native_road_graph_w.tsv'), 'w') as f:
        for i, (kind, pts) in enumerate(roads):
            f.write(TAB.join([str(i), 'T2', 'x', kind, '', '0', '1', ' '.join(f'{x},{y}' for x, y in pts)]) + NL)
    with open(os.path.join(d, 'native_settlements_w.tsv'), 'w') as f:
        for sid, x, y, rad, reach in towns:
            f.write(TAB.join([sid, 'town', str(x), str(y), str(x + rad), str(y), str(rad), str(reach)]) + NL)
    return d


# ---- R3
sev, share, g, n = paint.r3_edge(np.full(50, 0.8), np.zeros(50), np.ones(50, bool))
check('R3: a painted road reads', sev is None and share == 1.0 and n == 50)
sev, share, g, n = paint.r3_edge(np.r_[np.full(40, 0.8), np.full(10, 0.3)], np.zeros(50), np.ones(50, bool))
check('R3: 80 % reading is a finding (under 90 %)', sev == 'finding' and abs(share - 0.8) < 1e-6)
sev, *_ = paint.r3_edge(np.full(50, 0.2), np.zeros(50), np.ones(50, bool))
check('R3: a road at coverage 0.2 fails (D067: T3 at 0.08-0.2)', sev == 'fail')
sev, share, g, _ = paint.r3_edge(np.full(50, 0.8), np.r_[np.ones(20), np.zeros(30)], np.ones(50, bool))
check('R3: grass on 40 % of the carriageway is a finding though the paint reads', sev == 'finding' and abs(g - 0.4) < 1e-6)
sev, _, _, n = paint.r3_edge(np.full(50, 0.0), np.zeros(50), np.zeros(50, bool))
check('R3: an edge with no samples outside the settlements is not judged', sev is None and n == 0)
# R4 (the relay 11-29, referee run 3's track stop: bushes on the woodland track)
check('R4: a clean carriageway passes; bushes on 10 % a finding, on 40 % a fail; no samples outside the settlements not judged',
      paint.r4_edge(np.zeros(60), np.ones(60, bool))[0] is None
      and paint.r4_edge(np.r_[np.full(6, 20.0), np.zeros(54)], np.ones(60, bool))[0] == 'finding'
      and paint.r4_edge(np.r_[np.full(24, 20.0), np.zeros(36)], np.ones(60, bool))[0] == 'fail'
      and paint.r4_edge(np.full(60, 20.0), np.zeros(60, bool))[0] is None)
check('R4: bushes and tall clumps are named as such (shrubs, brushwood, saplings, reeds, the big grass clump); short grass and rocks not',
      all(paint.R4_PLACED.search(n) for n in ('flora_shrub_summer_2', 'brushwood_c', 'flora_reed_d', 'flora_grass_a_big'))
      and not any(paint.R4_PLACED.search(n) for n in ('flora_grass_a_small', 'ground_rock_1', 'flora_green_k')))

M = module(roads=[('road', [(100, 300), (900, 300)]), ('track', [(100, 700), (900, 700)])], towns=[('town_A', 500, 700, 50, 80)])
P = FakePaint(road=lambda x, y: 0.9 if abs(y - 300) < 5 else 0.1)
r = paint.r3(M, 'w', P)
ids = {f['obj'].split()[1]: f['sev'] for f in r.findings}
check('R3: the painted road passes, the unpainted track fails; the town on the track is exempt ground, not a gap',
      ids == {'g1': 'fail'} and r.cov['judged'] == 2, (ids, r.cov))

# ---- W9r
P = FakePaint(tree=lambda x, y: 0.9 if 400 < x < 450 and abs(y - 300) < 2 else 0.0)
r = paint.w9r(module(roads=[('road', [(100, 300), (900, 300)])]), 'w', P)
check('W9r: trees on 50 m of carriageway are a finding of that edge', len([f for f in r.findings if f['obj'] == 'road g0']) == 1, r.findings)
P = FakePaint(tree=lambda x, y: 0.9 if abs(y - 300) > 12 else 0.0)
r = paint.w9r(module(roads=[('road', [(100, 300), (900, 300)])]), 'w', P)
check('W9r: woods 12 m off a road (past half width, a texel and a crown) are not in the lane', not r.findings, r.findings)

# ---- P1 classes and colours
table = paint.load_classes()
A = dict(bigdetailmap_mode='2', bigdetailmap_weight='0.5', albedo_factor_mode='0')
splat = dict(diffusemap='d', areamap='a', splattingmap='s')
plain = dict(diffusemap='d', areamap='a', splattingmap='none')
check('P1: a splatting map with a big-detail mode is the splatting class, and bad (D033)',
      paint.terrain_class(A, splat, {}) == 'terrain:splat:albedo0' and paint.class_status('terrain:splat:albedo0', table)[0] == 'bad')
check('P1: a splatting map with mode 0 is not the splat branch (the shader skips it)',
      paint.terrain_class(dict(A, bigdetailmap_mode='0'), splat, {}) == 'terrain:detail0:albedo0')
check('P1: the plain classes are proven', paint.class_status(paint.terrain_class(A, plain, {}), table)[0] == 'proven')
check('P1: a flag that changes the path makes a class no row proves: look unverified',
      paint.class_status(paint.terrain_class(A, plain, {'use_transparency_of_ground_slope': 'true'}), table)[0] == 'unverified')
check('P1: the road ruts (deferred decals) are bad (D079); pack decals are proven absent',
      paint.class_status('mesh_decal:deferred_decal:stretched', table)[0] == 'bad' and paint.class_status('decal_component:decal', table)[0] == 'absent')
means = dict(d=[0.5, 0.5, 0.5], a=[0.25, 0.25, 0.25])
c0 = paint.material_colour(dict(bigdetailmap_mode='0'), plain, means)
c2 = paint.material_colour(A, plain, means)
cs = paint.material_colour(A, splat, means)
cm = paint.material_colour(dict(A, bigdetailmap_mode='0', albedo_factor_mode='2', albedo_factor_color='0.5, 0.5, 0.5'), plain, means)
check('P1: colours: the diffuse linearised; mode 2 lerps toward diffuse x area; albedo mode 2 multiplies; the splat branch is black',
      abs(c0[0] - 0.5 ** 2.2) < 1e-4 and abs(c2[0] - (0.5 * 0.5 ** 2.2 + 0.5 * 0.5 ** 2.2 * 0.25 ** 2.2)) < 1e-4
      and abs(cm[0] - 0.5 * 0.5 ** 2.2) < 1e-4 and float(cs.sum()) == 0.0, (c0, c2, cm, cs))
check('P1: an unknown diffuse has no colour', paint.material_colour({}, dict(diffusemap='zz'), means) is None)
d = tempfile.mkdtemp()
with open(os.path.join(d, 'terrain_palettes_w.txt'), 'w') as f:
    f.write('world 2 2 1628' + NL + 'extra cwe_ta' + NL + 'extra cwe_tb' + NL + 'palette 1 ' + ' '.join(['-'] * 16) + NL
            + 'palette 2 - e1 ' + ' '.join(['-'] * 13) + ' e0' + NL + 'node 0 0 1' + NL + 'node 1 0 2' + NL)
ex, pal = paint.read_palettes(d, 'w')
check('P1: palettes: a node draws the scene layer at "-" and the extra named by eN', ex == ['cwe_ta', 'cwe_tb'] and pal[(0, 0)][1] is None
      and pal[(1, 0)][1] == 'cwe_tb' and pal[(1, 0)][15] == 'cwe_ta', pal)
with open(os.path.join(d, 'tm.xml'), 'w') as f:
    f.write('<terrain_materials><terrain_material name="cwe_ta_0" bigdetailmap_mode="2"><textures><texture type="diffusemap" name="x"/>'
            '<texture type="splattingmap" name="y"/></textures><layer_flags><flag name="use_parallax" value="true"/></layer_flags>'
            '</terrain_material><terrain_material name="cwe_tb_0"></terrain_material></terrain_materials>')
mats = paint.read_materials(os.path.join(d, 'tm.xml'), {'cwe_ta_0'})
check('P1: a material file reads attributes, textures and flags, by name', list(mats) == ['cwe_ta_0']
      and paint.terrain_class(*mats['cwe_ta_0']) == 'terrain:splat:albedo0:parallax', mats)

# ---- P2 cells
bare = np.zeros((257, 257), bool)
bare[:64, :64] = True
b, js = paint.cells(bare, np.ones_like(bare), 8)
groups = paint.join((b >= paint.P2_SHARE) & (js >= paint.P2_JUDGED))
check('P2: a 64 x 64 texel bare square is one group of 8 x 8 cells', len(groups) == 1 and len(groups[0]) == 64, [len(g) for g in groups])
judged = np.ones_like(bare)
judged[:64, :64] = False
b, js = paint.cells(bare, judged, 8)
check('P2: bare ground that is not judged (road, water, rock by design) makes no cell', not ((b >= paint.P2_SHARE) & (js >= paint.P2_JUDGED)).any())
check('P2: a cell is 32 a node side at every weight level', paint.cell_texels(257) == 8 and paint.cell_texels(1025) == 32)
check('P2: a slot whose diffuse names soil or a street is bare by design', paint.bare_by_design('cwe_t1', ({}, {'diffusemap': 'ground_soil_a_d'}, {}))
      and not paint.bare_by_design('grass_flat', ({}, {'diffusemap': 'grass_a_d'}, {})))

# ---- P3
inner = np.tile(paint.lin([0.7, 0.6, 0.3]), (32, 1))
outer = np.tile(paint.lin([0.3, 0.45, 0.2]), (32, 1))
share, med = paint.ring_jump(inner, outer)
check('P3: an ochre disc against green countryside jumps at every angle (D028)', share == 1.0 and med > paint.P3_JUMP, (share, med))
check('P3: the same ground both sides does not', paint.ring_jump(outer, outer)[0] == 0.0)
M = module(towns=[('village_A', 512, 512, 100, 150), ('village_B', 850, 150, 60, 90)])
P = FakePaint(colour=lambda x, y: (0.7, 0.6, 0.3) if np.hypot(x - 512, y - 512) < 150 else (0.3, 0.45, 0.2))
r = paint.p3(M, 'w', P)
check('P3: on a world: the village whose edge is the disc is listed, one on even ground is not',
      [f['obj'] for f in r.findings] == ['village_A'], [f['obj'] for f in r.findings])

# ---- P4
P = FakePaint(colour=lambda x, y: (0.02, 0.02, 0.02) if 600 < x < 760 and 600 < y < 760 else (0.3, 0.45, 0.2))
r = paint.p4(module(), 'w', P)
check('P4: a black 160 m patch on green ground is one outlier group (D033)', len(r.findings) == 1 and 'darker' in r.findings[0]['text'], [f['text'] for f in r.findings])
P = FakePaint(colour=lambda x, y: (0.02, 0.02, 0.02) if 600 < x < 630 and 600 < y < 630 else (0.3, 0.45, 0.2))
r = paint.p4(module(), 'w', P)
check('P4: a single dark cell is a bush of paint, not a band: exempt', not r.findings and r.exempt_by, r.exempt_by)

# ---- P5
mk = [['particle_system', 'prt_wm_exponential_dust']] * 30 + [['particle_system_instanced', 'prt_torch_light']] * 30 + [['decal', 'x']] * 5
r = paint.p5('M', 'w', mk, 10.0)
check('P5: 30 haze emitters on 10 km2 (3 a km2) are over the mist bar; 30 torches are not; decals are not emitters',
      [f['obj'] for f in r.findings] == ['mist'] and r.cov['eligible'] == 60, ([f['obj'] for f in r.findings], r.cov))
r = paint.p5('M', 'w', [['particle_system', 'zzz_new']] * 25, 10.0)
check('P5: a new kind over 20 no row names is listed', [f['obj'] for f in r.findings] == ['zzz_new'])

done()
