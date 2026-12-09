"""Draws a flora patch (patch_data.py's folder) from eye height, headless in Blender 4.4:

    blender --background --factory-startup --python tools/assets/flora/patch_render.py -- <patch dir> <out prefix> [eevee|cycles]

Writes <out prefix>_eye.png (a rider's-eye view along the patch, 1.7 m) and <out prefix>_near.png (0.9 m, looking down at
the sward). Each instance is the game's own mesh with its diffuse texture through its alpha, tinted by the layer entry's
albedo multiplier, under a clear noon sky. Not the engine's grass shader, wind, light or fog: a composition picture.
"""
import json
import math
import os
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:]
PATCH, OUT = argv[0], argv[1]
ENGINE = argv[2] if len(argv) > 2 else 'eevee'
P = json.load(open(os.path.join(PATCH, 'patch.json'), encoding='utf-8'))
S = P['size']

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def material(tex, ground=False):
    m = bpy.data.materials.new(tex or 'plain')
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes['Principled BSDF']
    bsdf.inputs['Roughness'].default_value = 0.85
    bsdf.inputs['Specular IOR Level'].default_value = 0.15
    if tex is None:
        bsdf.inputs['Base Color'].default_value = (0.25, 0.24, 0.22, 1)
        return m
    img = bpy.data.images.load(os.path.join(PATCH, P['textures'][tex]['file']))
    t = nt.nodes.new('ShaderNodeTexImage')
    t.image = img
    if ground:
        co = nt.nodes.new('ShaderNodeTexCoord')
        mp = nt.nodes.new('ShaderNodeMapping')
        mp.inputs['Scale'].default_value = (1 / 4.0, 1 / 4.0, 1)     # (one tile every 4 m: the layer's own scale is not modelled)
        nt.links.new(co.outputs['Object'], mp.inputs['Vector'])
        nt.links.new(mp.outputs['Vector'], t.inputs['Vector'])
        nt.links.new(t.outputs['Color'], bsdf.inputs['Base Color'])
        return m
    if P['textures'][tex].get('wet'):                                 # (native's puddles: standing water, the sky in it)
        bsdf.inputs['Roughness'].default_value = 0.40
        bsdf.inputs['Specular IOR Level'].default_value = 0.4
    info = nt.nodes.new('ShaderNodeObjectInfo')                       # the entry's albedo multiplier, as the object's colour
    mul = nt.nodes.new('ShaderNodeMix')
    mul.data_type = 'RGBA'
    mul.blend_type = 'MULTIPLY'
    mul.inputs['Factor'].default_value = 1.0
    nt.links.new(t.outputs['Color'], mul.inputs['A'])
    nt.links.new(info.outputs['Color'], mul.inputs['B'])
    if P['textures'][tex].get('wet'):
        mul.inputs['B'].default_value = (0.62, 0.60, 0.58, 1.0)        # (the material's modulate: it darkens the ground under it)
        nt.links.remove(mul.inputs['B'].links[0])
    nt.links.new(mul.outputs['Result'], bsdf.inputs['Base Color'])
    # alpha TEST, as the engine draws foliage: a texel is leaf or it is not. (Blending the mip's averaged alpha thinned the
    # shrubs' fine sprigs to bare twigs: flora_shrub_summer_d covers 5.5 % of its sheet.)
    cut = nt.nodes.new('ShaderNodeMath')
    cut.operation = 'GREATER_THAN'
    cut.inputs[1].default_value = 0.12
    nt.links.new(t.outputs['Alpha'], cut.inputs[0])
    nt.links.new(cut.outputs['Value'] if not P['textures'][tex].get('wet') else t.outputs['Alpha'], bsdf.inputs['Alpha'])
    # light through the blades: a share of the colour as translucency, as leaves have
    bsdf.inputs['Subsurface Weight'].default_value = 0.0
    m.blend_method = 'HASHED'
    m.use_backface_culling = False
    try:
        m.surface_render_method = 'DITHERED'
    except AttributeError:
        pass
    return m


mats, datas = {}, {}
for name, info in P['meshes'].items():
    if info is None:
        continue
    z = np.load(os.path.join(PATCH, info['file']))
    me = bpy.data.meshes.new(name)
    me.from_pydata(z['pos'].tolist(), [], z['tri'].tolist())
    uv = z['uv']
    layer = me.uv_layers.new(name='uv')
    loops = np.array([l.vertex_index for l in me.loops])
    flat = np.empty((len(loops), 2), np.float32)
    flat[:, 0] = uv[loops, 0]
    flat[:, 1] = 1.0 - uv[loops, 1]                                    # (the packs' v runs down)
    layer.data.foreach_set('uv', flat.ravel())
    for poly in me.polygons:
        poly.use_smooth = not info.get('flat')   # (a run-time asset's corners carry face normals)
    tex = info['texture']
    if tex not in mats:
        mats[tex] = material(tex)
    me.materials.append(mats[tex])
    datas[name] = me

coll = bpy.data.collections.new('flora')
scene.collection.children.link(coll)
for mname, x, y, yaw, sx, sy, sz, r, g, b, *zz in P['instances']:
    ob = bpy.data.objects.new(mname, datas[mname])
    ob.location = (x, y, zz[0] if zz else 0.0)   # (a prop's pivot height over the flat ground)
    ob.rotation_euler = (0.0, 0.0, yaw)
    ob.scale = (sx, sy, sz)
    ob.color = (r, g, b, 1.0)
    coll.objects.link(ob)

bpy.ops.mesh.primitive_plane_add(size=1200.0, location=(S / 2, S / 2, 0.0))
ground = bpy.context.object
ground.data.materials.append(material(P['ground'], ground=True))
if P.get('water'):
    # still water past y0 (a flat sheet a hand over the flat ground: the patch has no bed), dark and glossy
    y0 = P['water']['y0']
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(S / 2, y0 + 300.0, 0.02))
    wp = bpy.context.object
    wp.scale = (1200.0, 600.0, 1.0)
    wm = bpy.data.materials.new('water')
    wm.use_nodes = True
    wb = wm.node_tree.nodes['Principled BSDF']
    wb.inputs['Base Color'].default_value = (0.035, 0.05, 0.04, 1.0)
    wb.inputs['Roughness'].default_value = 0.08
    wb.inputs['Specular IOR Level'].default_value = 0.6
    wp.data.materials.append(wm)
if P.get('ground_baked'):
    # the patch's own ground as patch_data painted it (a road's cover over the land's texture), a hair over the plain ground
    bpy.ops.mesh.primitive_plane_add(size=S, location=(S / 2, S / 2, 0.003))
    gb = bpy.context.object
    m = bpy.data.materials.new('baked')
    m.use_nodes = True
    t = m.node_tree.nodes.new('ShaderNodeTexImage')
    t.image = bpy.data.images.load(os.path.join(PATCH, P['ground_baked']))
    b = m.node_tree.nodes['Principled BSDF']
    b.inputs['Roughness'].default_value = 0.9
    b.inputs['Specular IOR Level'].default_value = 0.1
    m.node_tree.links.new(t.outputs['Color'], b.inputs['Base Color'])
    gb.data.materials.append(m)

world = bpy.data.worlds.new('sky')
scene.world = world
world.use_nodes = True
nt = world.node_tree
sky = nt.nodes.new('ShaderNodeTexSky')
sky.sky_type = 'NISHITA'
sky.sun_elevation = math.radians(52.0)
sky.sun_rotation = math.radians(215.0)
sky.sun_disc = False
nt.links.new(sky.outputs['Color'], nt.nodes['Background'].inputs['Color'])
nt.nodes['Background'].inputs['Strength'].default_value = 0.35
sun = bpy.data.lights.new('sun', 'SUN')
sun.energy = 4.0
sun.angle = math.radians(1.0)
so = bpy.data.objects.new('sun', sun)
so.rotation_euler = (math.radians(38.0), 0.0, math.radians(215.0 - 180.0))
scene.collection.objects.link(so)

cam = bpy.data.cameras.new('cam')
cam.lens = 24.0
cam.clip_end = 2000.0
co = bpy.data.objects.new('cam', cam)
scene.collection.objects.link(co)
scene.camera = co

scene.render.resolution_x, scene.render.resolution_y = 1280, 720
scene.render.image_settings.file_format = 'PNG'
scene.view_settings.view_transform = 'Standard'
scene.view_settings.exposure = -0.6
if ENGINE == 'cycles':
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
else:
    scene.render.engine = 'BLENDER_EEVEE_NEXT'
    scene.eevee.taa_render_samples = 48

VIEWS = P.get('views') or ((('eye', (S / 2, 1.5, 1.7), 84.0, 0.0), ('near', (S / 2 + 3.0, S * 0.35, 0.9), 68.0, 0.0)) if not P.get('props_view')
                           else (('eye', (S / 2, 1.5, 1.7), 82.0, 0.0),))
for tag, loc, pitch, turn in VIEWS:
    co.location = loc
    co.rotation_euler = (math.radians(pitch), 0.0, math.radians(turn))   # looking along +y, a little down; turn: degrees to the left
    scene.render.filepath = f'{OUT}_{tag}.png'
    bpy.ops.render.render(write_still=True)
    print('wrote', scene.render.filepath)
