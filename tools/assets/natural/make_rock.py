"""A scanned rock (Poly Haven's FBX, read as data by path) into an editor-ready asset, Blender 4.4 headless:

    blender -b --factory-startup -P make_rock.py -- <scan.fbx> <out dir> <name> --mm <largest side> [--mat <material>] [--body] [--split] [--preview [--tex <diffuse.png>]]

- scaled so its largest side is the --mm Poly Haven lists for it (api.polyhaven.com/info/<asset> "dimensions", in
  millimetres: the FBX's own unit is not relied on; a factor far from a power of ten is reported);
- the scan's meshes joined (or with --split, its loose parts as separate rocks <name>_1.._n, largest first, parts under
  0.15 m dropped), transforms applied, the origin at the bottom centre;
- four LODs by triangle budget for the rock's size (largest side): boulders >= 1.2 m 4000 / 1500 / 500 / 150,
  stones 0.5-1.2 m 2000 / 800 / 300 / 100, small < 0.5 m 600 / 250 / 100 / 40 (Blender's collapse decimation, UVs kept,
  so the scan's own diffuse and normal maps still fit);
- the flora layers' size class (S5, NATIVE_GROUND_DESIGN 9): small (< 0.5 m) and medium (< 3 m) are walk-through
  flora kinds without a body, faded at 150-300 m; big (3-10 m) are tree-flagged kinds seen from afar with a body, the
  convex hull of their extreme points along 26 directions (at most 48 triangles), bo_<name>; the bounding radius
  bb_radius (the farthest vertex from the bounding box's centre) as native's flora variations carry it;
- out: <out dir>/<name>/<name>.fbx in native's naming (<name>, <name>.lod1-3, bo_<name>; the material <name>_mat), engine
  space as the editor import wants (Z up, metres, no object transform: unit m, Z-up off, physics shapes on), a white
  vertex colour layer (--mat names the material, else <name>_mat), and <name>.txt (size, triangles per LOD, body or not); --preview renders <name>_preview.png.
Textures are make_textures.py's.
"""
import math
import os
import re
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
SCAN, OUT, NAME = os.path.abspath(argv[0]), os.path.abspath(argv[1]), argv[2]
SPLIT, PREVIEW = '--split' in argv, '--preview' in argv
MM = float(argv[argv.index('--mm') + 1])
TEX = argv[argv.index('--tex') + 1] if '--tex' in argv else None   # the preview's diffuse (make_textures.py's _d.png)
FORCE_BODY = '--body' in argv   # a body whatever the class (S5: the two boulders placed as prefabs as well)
MAT = argv[argv.index('--mat') + 1] if '--mat' in argv else None   # (a split set's rocks share the scan's one texture)
BUDGETS = ((1.2, (4000, 1500, 500, 150)), (0.5, (2000, 800, 300, 100)), (0.0, (600, 250, 100, 40)))
BIG = 3.0   # metres: the big class, the only one with a body


def tris(me):
    return sum(len(p.vertices) - 2 for p in me.polygons)


def load():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=SCAN)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    # a scan that carries its own LOD chain (boulder_01_LOD0..LOD3): only its finest level, the rest would be
    # overlapping shells in the join
    lods = {o: int(re.search(r'_LOD(\d+)$', o.name).group(1)) for o in meshes if re.search(r'_LOD(\d+)$', o.name)}
    if lods:
        finest = min(lods.values())
        for o in [o for o in meshes if lods.get(o, finest) != finest]:
            bpy.data.objects.remove(o, do_unlink=True)
        meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
        print(f'SCAN LODS: kept LOD{finest} ({len(meshes)} object(s)) of {len(lods)}', flush=True)
    for o in bpy.context.scene.objects:
        o.select_set(o.type == 'MESH')
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    # the FBX's custom split normals would ride through the decimation broken (the moss set came out mottled) and
    # override the recomputed ones: dropped, the normals come from the geometry, the normal map gives the detail
    if bpy.context.view_layer.objects.active.data.has_custom_normals:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    ob = bpy.context.view_layer.objects.active
    for o in [o for o in bpy.context.scene.objects if o is not ob]:
        bpy.data.objects.remove(o, do_unlink=True)
    f = (MM / 1000.0) / max(ob.dimensions)
    ob.data.transform(__import__('mathutils').Matrix.Scale(f, 4))
    p10 = 10 ** round(math.log10(f))
    print(f'SCALE {f:.6g}' + ('' if abs(f / p10 - 1) < 0.05 else f' (not a power of ten: check the scan; nearest {p10:g})'), flush=True)
    return ob


def parts(ob):
    if not SPLIT:
        return [ob]
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.mesh.separate(type='LOOSE')
    obs = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    keep = sorted((o for o in obs if max(o.dimensions) >= 0.15), key=lambda o: -max(o.dimensions))
    for o in obs:
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    return keep


def ground(ob):
    """The origin at the bottom centre of the bounding box."""
    vs = [ob.matrix_world @ v.co for v in ob.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    c = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    ob.data.transform(__import__('mathutils').Matrix.Translation(-c))
    ob.location = (0, 0, 0)
    return hi - lo


def lod_copy(src, target, name):
    me = src.data.copy()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    t = tris(me)
    if t > target:
        mod = ob.modifiers.new('dec', 'DECIMATE')
        mod.decimate_type = 'COLLAPSE'
        mod.ratio = target / t
        mod.use_collapse_triangulate = True
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.select_all(action='DESELECT')
        ob.select_set(True)
        bpy.ops.object.modifier_apply(modifier=mod.name)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])   # outward (the scans and the collapse leave some faces turned in)
    for f in bm.faces:
        f.smooth = True                                     # smooth: the scan's normal map carries the detail
    bm.to_mesh(ob.data)
    bm.free()
    return ob


def body(lod3, name):
    """The convex hull of the rock's extreme points along 26 directions (the cube's faces, edges and corners): convex by
    construction, at most 48 triangles."""
    dirs = [Vector((x, y, z)).normalized() for x in (-1, 0, 1) for y in (-1, 0, 1) for z in (-1, 0, 1) if (x, y, z) != (0, 0, 0)]
    vs = [v.co.copy() for v in lod3.data.vertices]
    pts = {tuple(max(vs, key=lambda v: v.dot(d))) for d in dirs}
    bm = bmesh.new()
    for p in pts:
        bm.verts.new(p)
    bmesh.ops.convex_hull(bm, input=bm.verts[:])
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def export(name, objs, size, counts, has_body):
    d = os.path.join(OUT, name)
    os.makedirs(d, exist_ok=True)
    keep = set(objs)
    for o in list(bpy.context.scene.objects):
        if o not in keep:
            o.hide_set(True)
            o.hide_render = True
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.hide_set(False)
        o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(d, name + '.fbx'), use_selection=True, axis_forward='Y', axis_up='Z',
                             apply_scale_options='FBX_SCALE_ALL', mesh_smooth_type='FACE', use_mesh_modifiers=False,
                             object_types={'MESH'})
    cls = 'big' if max(size) >= BIG else 'medium' if max(size) >= 0.5 else 'small'
    info = (f'{name}: {size.x:.2f} x {size.y:.2f} x {size.z:.2f} m; class {cls}; bb_radius {BB[name]:.4f}; '
            f'LOD triangles {"/".join(map(str, counts))}; body {"bo_" + name if has_body else "none"}')
    open(os.path.join(d, name + '.txt'), 'w', encoding='utf-8').write(info + '\n')
    print('ROCK', info, flush=True)
    return d


def preview(name, ob, size, d):
    sc = bpy.context.scene
    if TEX and os.path.exists(TEX):
        m = ob.data.materials[0]
        m.use_nodes = True
        nt = m.node_tree
        tex = nt.nodes.new('ShaderNodeTexImage')
        tex.image = bpy.data.images.load(TEX)
        nt.links.new(tex.outputs['Color'], nt.nodes['Principled BSDF'].inputs['Base Color'])
    sc.render.engine = 'BLENDER_EEVEE_NEXT'
    sc.render.resolution_x, sc.render.resolution_y = 640, 480
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
    sc.collection.objects.link(cam)
    r = max(size) * 1.6 + 0.5
    cam.location = (r * 0.8, -r, r * 0.55 + size.z * 0.4)
    cam.rotation_euler = (math.radians(68), 0, math.radians(38))
    sc.camera = cam
    if not sc.world:
        sc.world = bpy.data.worlds.new('w')
    sc.world.use_nodes = True
    sc.world.node_tree.nodes['Background'].inputs[0].default_value = (0.55, 0.58, 0.62, 1.0)   # sky fill: shading reads apart from shadow
    sc.world.node_tree.nodes['Background'].inputs[1].default_value = 0.8
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    sun.rotation_euler = (math.radians(50), 0, math.radians(30))
    sc.collection.objects.link(sun)
    sc.render.filepath = os.path.join(d, name + '_preview.png')
    bpy.ops.render.render(write_still=True)


BB = {}
src = load()
rocks = parts(src)
for k, ob in enumerate(rocks):
    name = NAME if len(rocks) == 1 else f'{NAME}_{k + 1}'
    size = ground(ob)
    budget = next(b for lim, b in BUDGETS if max(size) >= lim)
    lods = [lod_copy(ob, t, name if i == 0 else f'{name}.lod{i}') for i, t in enumerate(budget)]
    mat = bpy.data.materials.get(MAT or name + '_mat') or bpy.data.materials.new(MAT or name + '_mat')
    for l in lods:
        l.data.materials.clear()
        l.data.materials.append(mat)
        col = l.data.color_attributes.new('Col', 'BYTE_COLOR', 'CORNER')
        for c in col.data:
            c.color = (1.0, 1.0, 1.0, 1.0)
    objs = list(lods)
    has_body = max(size) >= BIG or FORCE_BODY
    cen = Vector((0.0, 0.0, size.z / 2))
    BB[name] = max((v.co - cen).length for v in lods[0].data.vertices)
    if has_body:
        objs.append(body(lods[3], 'bo_' + name))
    d = export(name, objs, size, [tris(l.data) for l in lods], has_body)
    if PREVIEW:
        for o in objs[1:]:
            o.hide_render = True        # LOD0 alone (the LODs and the body sit in the same place)
        preview(name, lods[0], size, d)
    for o in objs:
        o.hide_set(True)
        o.hide_render = True
    ob.hide_set(True)
    ob.hide_render = True
