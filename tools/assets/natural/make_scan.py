"""A scanned prop or plant (Poly Haven's FBX and its textures, read as data by path) into an editor-ready asset,
Blender 4.4 headless. The rocks' make_rock.py, generalised for set 2 (props with several materials, alpha-cut plants,
EXR maps):

    blender -b --factory-startup -P make_scan.py -- <scan.fbx> <out dir> <name> --mm <largest side>
        [--split objects|loose] [--body none|hull|mesh] [--plant] [--min-part <m>] [--preview]

- scaled so the whole scan's largest side is --mm (Poly Haven's listed dimensions; a factor far from 1 is reported);
- its own LOD chain (`_LOD1..`) dropped, transforms applied; joined into one asset, or with --split one asset per
  top-level mesh object (`objects`, a set of props) or per loose part (`loose`, a rock set), largest first, parts under
  --min-part (0.15 m) dropped; the origin at the bottom centre;
- four LODs by triangle budget for its largest side (collapse decimation, UVs and materials kept); --plant (alpha-cut
  leaves) keeps more at each step, since the collapse eats thin cards first;
- a body bo_<name>: `hull` the convex hull of its extreme points along 26 directions (barrels, crates, boulders),
  `mesh` LOD3 itself (at most ~300 triangles: trunks, tables, the pier, rock faces), `none` (plants, tools, food);
  default `hull` from 0.5 m up, `none` below;
- textures per material, in Blender (it reads the EXR normals and roughness): <material>_d.png (the diffuse, with the
  plant's alpha or the glass's opacity in its alpha channel) and <material>_n.png (OpenGL normal, renormalized), at
  2048 from 1.2 m, 1024 from 0.3 m, else 512; materials renamed <name>_mat (one) or <name>_<k>_mat;
- out: <out dir>/<name>/<name>.fbx (native naming <name>, <name>.lod1-3, bo_<name>; engine space: Z up, metres; import
  with unit m, Z-up off, physics shapes on), <name>.json (size, class, bb_radius, LOD triangles, body, materials and
  their textures, alpha) and with --preview <name>_preview.png (LOD0, textured) and <name>_lods.png (LOD0-3 side by side).
"""
import json
import math
import os
import re
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
SCAN, OUT, NAME = os.path.abspath(argv[0]), os.path.abspath(argv[1]), argv[2]
SRC_DIR = os.path.dirname(SCAN)


def opt(k, default=None):
    return argv[argv.index(k) + 1] if k in argv else default


MM = float(opt('--mm'))
SPLIT = opt('--split')
BODY = opt('--body')
PLANT = '--plant' in argv
JOIN_BY_MAT = '--join-by-material' in argv   # a set's pieces sharing one material become one asset (the barrel set's staves)
PREVIEW = '--preview' in argv
MIN_PART = float(opt('--min-part', '0.15'))
BUDGETS = ((3.0, (6000, 2500, 800, 250)), (1.2, (4000, 1500, 500, 150)), (0.5, (2000, 800, 300, 100)),
           (0.0, (1000, 400, 150, 60)))
PLANT_BUDGETS = ((1.2, (8000, 4000, 1600, 500)), (0.0, (4000, 2000, 800, 250)))


def tris(me):
    return sum(len(p.vertices) - 2 for p in me.polygons)


def select_only(objs, active=None):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active or objs[0]


def load():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=SCAN, use_image_search=True)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    # the listed size spans the whole file as laid out, LOD rows included: the factor is taken before they go
    lo = Vector([min(min((o.matrix_world @ v.co)[i] for v in o.data.vertices) for o in meshes) for i in range(3)])
    hi = Vector([max(max((o.matrix_world @ v.co)[i] for v in o.data.vertices) for o in meshes) for i in range(3)])
    f = (MM / 1000.0) / max(hi - lo)
    lods = {o: int(re.search(r'_LOD(\d+)$', o.name).group(1)) for o in meshes if re.search(r'_LOD(\d+)$', o.name)}
    if lods:
        finest = min(lods.values())
        for o in [o for o in meshes if lods.get(o, finest) != finest]:
            bpy.data.objects.remove(o, do_unlink=True)
        print(f'SCAN LODS: kept LOD{finest}', flush=True)
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    # transforms into the meshes, parents (empties) gone
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = mw
    for o in [o for o in bpy.context.scene.objects if o.type != 'MESH']:
        bpy.data.objects.remove(o, do_unlink=True)
    select_only(meshes)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    for o in meshes:
        if o.data.has_custom_normals:
            select_only([o])
            bpy.ops.mesh.customdata_custom_splitnormals_clear()
    for o in meshes:
        o.data.transform(Matrix.Scale(f, 4))
    if 0.8 < f < 1.25:   # Poly Haven's FBX are in metres; a listing a few per cent off (shrub_02: 1.086) is the listing's
        print(f'SCALE 1 (metres; the listed size would give {f:.4g})', flush=True)
        f = 1.0
    else:
        print(f'SCALE {f:.6g} (the FBX was not in metres at the listed size: check)', flush=True)
    return meshes


def parts(meshes):
    if SPLIT == 'objects' and JOIN_BY_MAT:
        by = {}
        for o in meshes:
            by.setdefault(tuple(sorted(m.name for m in o.data.materials if m)), []).append(o)
        meshes = []
        for objs in by.values():
            if len(objs) > 1:
                select_only(objs)
                bpy.ops.object.join()
            meshes.append(objs[0])
    if SPLIT == 'objects':
        groups = meshes
    else:
        select_only(meshes)
        if len(meshes) > 1:
            bpy.ops.object.join()
        ob = bpy.context.view_layer.objects.active
        if SPLIT == 'loose':
            select_only([ob])
            bpy.ops.mesh.separate(type='LOOSE')
            groups = [o for o in bpy.context.scene.objects if o.type == 'MESH']
        else:
            groups = [ob]
    keep = sorted((o for o in groups if len(groups) == 1 or max(o.dimensions) >= MIN_PART), key=lambda o: -max(o.dimensions))
    for o in groups:
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)
    return keep


def ground(ob):
    vs = [v.co for v in ob.data.vertices]
    lo = Vector([min(v[i] for v in vs) for i in range(3)])
    hi = Vector([max(v[i] for v in vs) for i in range(3)])
    ob.data.transform(Matrix.Translation(-Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))))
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
        select_only([ob])
        bpy.ops.object.modifier_apply(modifier=mod.name)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    if not PLANT:   # leaf cards are two-sided: their winding is the scan's
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    for f in bm.faces:
        f.smooth = True
    bm.to_mesh(ob.data)
    bm.free()
    return ob


def hull(src, name):
    dirs = [Vector((x, y, z)).normalized() for x in (-1, 0, 1) for y in (-1, 0, 1) for z in (-1, 0, 1) if (x, y, z) != (0, 0, 0)]
    vs = [v.co.copy() for v in src.data.vertices]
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


def mesh_body(src, name):
    ob = lod_copy(src, 300, name)
    ob.data.materials.clear()
    return ob


# ---- textures --------------------------------------------------------------------------------------------------

def find_map(base_img, kind):
    """The sibling map of a diffuse file: <prefix>_diff_2k.jpg -> <prefix>_<kind>_2k.<ext> in the scan's folder."""
    m = re.match(r'(.*)_diff_2k\.\w+$', base_img)
    if not m:
        return None
    for ext in ('png', 'exr', 'jpg'):
        p = os.path.join(SRC_DIR, f'{m.group(1)}_{kind}_2k.{ext}')
        if os.path.exists(p):
            return p
    return None


def pixels(path, size, data):
    im = bpy.data.images.load(path, check_existing=False)
    if data:
        im.colorspace_settings.name = 'Non-Color'
    if tuple(im.size) != (size, size):
        im.scale(size, size)
    a = np.empty(size * size * 4, dtype=np.float32)
    im.pixels.foreach_get(a)
    is_float = im.is_float
    bpy.data.images.remove(im)
    a = a.reshape(size, size, 4)
    if is_float and not data:
        # a 16-bit PNG or EXR colour map comes in as linear floats (pine_roots came out black): back to sRGB values
        c = np.clip(a[..., :3], 0.0, 1.0)
        a[..., :3] = np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(c, 1 / 2.4) - 0.055)
    return a


def save_png(a, path):
    h, w = a.shape[:2]
    im = bpy.data.images.new(os.path.basename(path), w, h, alpha=True)
    im.colorspace_settings.name = 'Non-Color'   # the buffer is written as it is (the diffuse's values are sRGB already)
    im.pixels.foreach_set(np.ascontiguousarray(a, dtype=np.float32).ravel())
    im.filepath_raw = path
    im.file_format = 'PNG'
    im.save()
    bpy.data.images.remove(im)


def diffuse_of(mat):
    if not (mat and mat.use_nodes):
        return None
    bsdf = next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    if bsdf and bsdf.inputs['Base Color'].is_linked:
        n = bsdf.inputs['Base Color'].links[0].from_node
        if n.type == 'TEX_IMAGE' and n.image:
            return os.path.basename(n.image.filepath)
    imgs = [os.path.basename(n.image.filepath) for n in mat.node_tree.nodes if n.type == 'TEX_IMAGE' and n.image]
    return next((i for i in imgs if '_diff_' in i), None)


def textures(mat, newname, size, d):
    base = diffuse_of(mat)
    if not base:   # a material without its diffuse wired: the folder's only diffuse, if there is one
        diffs = [f for f in os.listdir(SRC_DIR) if re.search(r'_diff_2k\.\w+$', f)]
        own = [f for f in diffs if re.match(re.escape(os.path.basename(SRC_DIR)) + r'_diff_2k\.\w+$', f)]
        base = diffs[0] if len(diffs) == 1 else own[0] if own else None
    if not base or not os.path.exists(os.path.join(SRC_DIR, base)):
        print(f'TEXTURES {newname}: no diffuse found (material {mat.name})', flush=True)
        return {'material': newname, 'diffuse': None}
    dif = pixels(os.path.join(SRC_DIR, base), size, False)
    alpha_src = find_map(base, 'alpha') or find_map(base, 'opacity')
    if alpha_src:
        dif[..., 3] = pixels(alpha_src, size, True)[..., 0]
    else:
        dif[..., 3] = 1.0
    save_png(dif, os.path.join(d, newname + '_d.png'))
    info = {'material': newname, 'diffuse': base, 'alpha': os.path.basename(alpha_src) if alpha_src else None,
            'size': size, 'd': newname + '_d.png'}
    nor_src = find_map(base, 'nor_gl')
    if nor_src:
        n = pixels(nor_src, size, True)
        v = n[..., :3] * 2.0 - 1.0
        v /= np.maximum(np.linalg.norm(v, axis=2, keepdims=True), 1e-6)
        n[..., :3] = (v + 1.0) * 0.5
        n[..., 3] = 1.0
        save_png(n, os.path.join(d, newname + '_n.png'))
        info.update(normal=os.path.basename(nor_src), n=newname + '_n.png', normal_mean=[round(float(x), 3) for x in n[..., :3].reshape(-1, 3).mean(0)])
    print(f'TEXTURES {newname}: {base}{" + alpha" if alpha_src else ""}{" + normal" if nor_src else " (no normal)"} at {size}', flush=True)
    return info


# ---- out -------------------------------------------------------------------------------------------------------

def preview_materials(d):
    """The previews show our own output textures (what the editor will import), not the scan's: diffuse with its alpha
    cut, the normal map."""
    for mat, (newname, info) in renamed.items():
        if not info.get('d'):
            continue
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        out = nt.nodes.new('ShaderNodeOutputMaterial')
        bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
        bsdf.inputs['Roughness'].default_value = 0.8
        nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
        dp = os.path.join(d, info['d'])
        if not os.path.exists(dp):
            dp = next((os.path.join(OUT, o, info['d']) for o in os.listdir(OUT) if os.path.exists(os.path.join(OUT, o, info['d']))), dp)
        tex = nt.nodes.new('ShaderNodeTexImage')
        tex.image = bpy.data.images.load(dp, check_existing=True)
        nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
        if info.get('alpha'):
            nt.links.new(tex.outputs['Alpha'], bsdf.inputs['Alpha'])
            mat.surface_render_method = 'DITHERED'
        if info.get('n'):
            ntex = nt.nodes.new('ShaderNodeTexImage')
            ntex.image = bpy.data.images.load(os.path.join(os.path.dirname(dp), info['n']), check_existing=True)
            ntex.image.colorspace_settings.name = 'Non-Color'
            nm = nt.nodes.new('ShaderNodeNormalMap')
            nt.links.new(ntex.outputs['Color'], nm.inputs['Color'])
            nt.links.new(nm.outputs['Normal'], bsdf.inputs['Normal'])


def render(objs, path, size, spread=False):
    sc = bpy.context.scene
    for o in sc.objects:
        o.hide_render = o not in objs
    sc.render.engine = 'BLENDER_EEVEE_NEXT'
    sc.render.resolution_x, sc.render.resolution_y = (1280, 400) if spread else (640, 480)
    sc.render.film_transparent = False
    cam = bpy.data.objects.get('cam') or bpy.data.objects.new('cam', bpy.data.cameras.new('cam'))
    if cam.name not in sc.collection.objects:
        sc.collection.objects.link(cam)
    cam.hide_render = False
    s = max(size)
    if spread:
        for i, o in enumerate(objs):
            o.location = (i * s * 1.25, 0, 0)
        cx = (len(objs) - 1) * s * 1.25 / 2
        cam.data.type = 'ORTHO'
        cam.data.ortho_scale = len(objs) * s * 1.3
        cam.location = (cx, -s * 6, size.z * 0.5 + s * 1.2)
        cam.rotation_euler = (math.radians(78), 0, 0)
    else:
        cam.data.type = 'PERSP'
        r = s * 1.6 + 0.3
        cam.location = (r * 0.8, -r, r * 0.55 + size.z * 0.4)
        cam.rotation_euler = (math.radians(68), 0, math.radians(38))
    sc.camera = cam
    if not sc.world:
        sc.world = bpy.data.worlds.new('w')
    sc.world.use_nodes = True
    sc.world.node_tree.nodes['Background'].inputs[0].default_value = (0.55, 0.58, 0.62, 1.0)
    sc.world.node_tree.nodes['Background'].inputs[1].default_value = 0.8
    sun = bpy.data.objects.get('sun') or bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    if sun.name not in sc.collection.objects:
        sc.collection.objects.link(sun)
    sun.hide_render = False
    sun.rotation_euler = (math.radians(50), 0, math.radians(30))
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    for o in objs:
        o.location = (0, 0, 0)


BB = {}
src = load()
assets = parts(src)
renamed = {}   # source material -> (new name, texture info), shared across a split set
for k, ob in enumerate(assets):
    name = NAME if len(assets) == 1 else f'{NAME}_{k + 1}'
    size = ground(ob)
    s = max(size)
    budget = next(b for lim, b in (PLANT_BUDGETS if PLANT else BUDGETS) if s >= lim)
    d = os.path.join(OUT, name)
    os.makedirs(d, exist_ok=True)
    tex_size = 2048 if s >= 1.2 else 1024 if s >= 0.3 else 512
    mats = []
    for slot_mat in list(ob.data.materials):
        if slot_mat is None:
            continue
        if slot_mat not in renamed:   # keyed by the material itself: a split set's variants share the scan's materials
            n_src = len({m for o in assets for m in o.data.materials if m})
            newname = f'{NAME}_mat' if n_src == 1 else f'{NAME}_{len(renamed) + 1}_mat'
            renamed[slot_mat] = (newname, textures(slot_mat, newname, tex_size, d))
            slot_mat.name = newname
        mats.append(renamed[slot_mat][1])
    # a set's shared textures: copy them next to each asset that uses them (each asset folder stands on its own)
    for m in mats:
        for key in ('d', 'n'):
            f = m.get(key)
            if f and not os.path.exists(os.path.join(d, f)):
                for other in os.listdir(OUT):
                    p = os.path.join(OUT, other, f)
                    if os.path.exists(p):
                        open(os.path.join(d, f), 'wb').write(open(p, 'rb').read())
                        break
    lods = [lod_copy(ob, t, name if i == 0 else f'{name}.lod{i}') for i, t in enumerate(budget)]
    for l in lods:
        col = l.data.color_attributes.new('Col', 'BYTE_COLOR', 'CORNER')
        for c in col.data:
            c.color = (1.0, 1.0, 1.0, 1.0)
    cen = Vector((0.0, 0.0, size.z / 2))
    bb = max((v.co - cen).length for v in lods[0].data.vertices)
    kind = BODY or ('hull' if s >= 0.5 and not PLANT else 'none')
    objs = list(lods)
    if kind == 'hull':
        objs.append(hull(lods[3], 'bo_' + name))
    elif kind == 'mesh':
        objs.append(mesh_body(ob, 'bo_' + name))
    for o in bpy.context.scene.objects:
        o.hide_set(o not in objs)
    select_only(objs)
    bpy.ops.export_scene.fbx(filepath=os.path.join(d, name + '.fbx'), use_selection=True, axis_forward='Y', axis_up='Z',
                             apply_scale_options='FBX_SCALE_ALL', mesh_smooth_type='FACE', use_mesh_modifiers=False,
                             object_types={'MESH'}, path_mode='STRIP')
    cls = 'big' if s >= 3.0 else 'medium' if s >= 0.5 else 'small'
    counts = [tris(l.data) for l in lods]
    meta = {'name': name, 'scan': os.path.basename(SCAN), 'size_m': [round(x, 3) for x in size], 'class': cls,
            'bb_radius': round(bb, 4), 'lod_triangles': counts, 'source_triangles': tris(ob.data),
            'body': ('bo_' + name) if kind != 'none' else None, 'body_kind': kind,
            'body_triangles': tris(objs[-1].data) if kind != 'none' else 0, 'plant': PLANT, 'materials': mats}
    json.dump(meta, open(os.path.join(d, name + '.json'), 'w', encoding='utf-8', newline='\n'), indent=1)
    print(f'ASSET {name}: {size.x:.2f} x {size.y:.2f} x {size.z:.2f} m; {cls}; LOD {"/".join(map(str, counts))} '
          f'(from {meta["source_triangles"]}); body {kind}; {len(mats)} material(s)', flush=True)
    if PREVIEW:
        preview_materials(d)
        render([lods[0]], os.path.join(d, name + '_preview.png'), size)
        render(lods, os.path.join(d, name + '_lods.png'), size, spread=True)
    for o in objs + [ob]:
        o.hide_set(True)
        o.hide_render = True
