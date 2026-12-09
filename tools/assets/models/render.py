"""Beauty and LOD renders for assetlib assets (Blender 4.4, Cycles on the CPU, headless).

The game textures the assets with native materials by name; those textures sit in the game's tpac packages, which we
don't unpack. The renders use procedural stand-ins in the same palette (NEW_ASSETS.md 3): stone blocks, planks, plaster,
thatch, tiles. They show the model, its UV scale and its material zones -- not the final in-game look.
"""
import math
import os

import bpy
from mathutils import Vector

import assetlib


def _nodes(mat):
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    coord = nt.nodes.new("ShaderNodeTexCoord")
    return nt, bsdf, coord


def _mix_col(nt, fac, a, b):
    m = nt.nodes.new("ShaderNodeMix")
    m.data_type = "RGBA"
    nt.links.new(fac, m.inputs["Factor"])
    m.inputs["A"].default_value = (*a, 1)
    m.inputs["B"].default_value = (*b, 1)
    return m.outputs["Result"]


def _bump(nt, bsdf, height, strength=0.3, dist=0.02):
    b = nt.nodes.new("ShaderNodeBump")
    b.inputs["Strength"].default_value = strength
    b.inputs["Distance"].default_value = dist
    nt.links.new(height, b.inputs["Height"])
    nt.links.new(b.outputs["Normal"], bsdf.inputs["Normal"])


def _scaled(nt, coord, s):
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = s
    nt.links.new(coord.outputs["Object"], mp.inputs["Vector"])
    return mp.outputs["Vector"]


def preview_material(key):
    """A procedural stand-in for the native material behind `key`."""
    name = f"preview_{key}"
    if name in bpy.data.materials:
        return bpy.data.materials[name]
    base = assetlib.MATERIALS[key][3]
    kind = assetlib.MATERIALS[key][4]
    mat = bpy.data.materials.new(name)
    nt, bsdf, coord = _nodes(mat)
    dark = tuple(c * 0.6 for c in base)
    light = tuple(min(1, c * 1.25) for c in base)
    bsdf.inputs["Roughness"].default_value = 0.85
    if kind in ("stone", "ashlar"):
        if kind == "stone":
            v = nt.nodes.new("ShaderNodeTexVoronoi")
            v.feature = "DISTANCE_TO_EDGE"
            v.inputs["Scale"].default_value = 2.2
            nt.links.new(_scaled(nt, coord, (1, 1, 1.6)), v.inputs["Vector"])
            edge = v.outputs["Distance"]
        else:
            v = nt.nodes.new("ShaderNodeTexBrick")
            v.inputs["Scale"].default_value = 1.0
            v.inputs["Brick Width"].default_value = 0.6
            v.inputs["Row Height"].default_value = 0.3
            v.inputs["Mortar Size"].default_value = 0.012
            nt.links.new(_scaled(nt, coord, (1, 1, 1)), v.inputs["Vector"])
            edge = v.outputs["Fac"]
        ramp = nt.nodes.new("ShaderNodeValToRGB")
        ramp.color_ramp.elements[0].position = 0.0
        ramp.color_ramp.elements[0].color = (*dark, 1)
        ramp.color_ramp.elements[1].position = 0.08 if kind == "stone" else 0.5
        ramp.color_ramp.elements[1].color = (*base, 1)
        nt.links.new(edge, ramp.inputs["Fac"])
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = 3.0
        nt.links.new(_scaled(nt, coord, (1, 1, 1)), n.inputs["Vector"])
        col = _mix_col(nt, n.outputs["Fac"], dark, light)
        mul = nt.nodes.new("ShaderNodeMix")
        mul.data_type = "RGBA"
        mul.blend_type = "MULTIPLY"
        mul.inputs["Factor"].default_value = 0.55
        nt.links.new(ramp.outputs["Color"], mul.inputs["A"])
        nt.links.new(col, mul.inputs["B"])
        nt.links.new(mul.outputs["Result"], bsdf.inputs["Base Color"])
        _bump(nt, bsdf, edge, 0.5, 0.05)
    elif kind in ("plank", "wood", "log"):
        w = nt.nodes.new("ShaderNodeTexNoise")
        w.inputs["Scale"].default_value = 3.0
        w.inputs["Detail"].default_value = 6.0
        w.inputs["Roughness"].default_value = 0.6
        nt.links.new(_scaled(nt, coord, (9, 9, 0.6)), w.inputs["Vector"])   # long streaks: the grain
        col = _mix_col(nt, w.outputs["Fac"], dark, light)
        nt.links.new(col, bsdf.inputs["Base Color"])
        if kind == "plank":
            br = nt.nodes.new("ShaderNodeTexBrick")
            br.inputs["Scale"].default_value = 1.0
            br.inputs["Brick Width"].default_value = 0.25
            br.inputs["Row Height"].default_value = 3.0
            br.inputs["Mortar Size"].default_value = 0.008
            nt.links.new(_scaled(nt, coord, (1, 1, 1)), br.inputs["Vector"])
            _bump(nt, bsdf, br.outputs["Fac"], 0.4, 0.02)
        else:
            _bump(nt, bsdf, w.outputs["Fac"], 0.15, 0.01)
    elif kind == "plaster":
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = 4.0
        n.inputs["Detail"].default_value = 8.0
        nt.links.new(_scaled(nt, coord, (1, 1, 1)), n.inputs["Vector"])
        col = _mix_col(nt, n.outputs["Fac"], tuple(c * 0.85 for c in base), light)
        # damp and dirt towards the foot of the wall
        sep = nt.nodes.new("ShaderNodeSeparateXYZ")
        nt.links.new(coord.outputs["Object"], sep.inputs["Vector"])
        mr = nt.nodes.new("ShaderNodeMapRange")
        mr.inputs["From Min"].default_value = 3.4
        mr.inputs["From Max"].default_value = 4.4
        nt.links.new(sep.outputs["Z"], mr.inputs["Value"])
        dirt = nt.nodes.new("ShaderNodeMix")
        dirt.data_type = "RGBA"
        nt.links.new(mr.outputs["Result"], dirt.inputs["Factor"])
        dirt.inputs["A"].default_value = (*dark, 1)
        nt.links.new(col, dirt.inputs["B"])
        nt.links.new(dirt.outputs["Result"], bsdf.inputs["Base Color"])
        _bump(nt, bsdf, n.outputs["Fac"], 0.15, 0.02)
    elif kind == "thatch":
        w = nt.nodes.new("ShaderNodeTexWave")
        w.wave_type = "BANDS"
        w.bands_direction = "X"
        w.inputs["Scale"].default_value = 40.0
        w.inputs["Distortion"].default_value = 12.0
        w.inputs["Detail"].default_value = 4.0
        nt.links.new(_scaled(nt, coord, (0.3, 1, 1)), w.inputs["Vector"])
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = 1.5
        nt.links.new(_scaled(nt, coord, (1, 1, 1)), n.inputs["Vector"])
        a = _mix_col(nt, w.outputs["Fac"], dark, light)
        b = _mix_col(nt, n.outputs["Fac"], (0.30, 0.27, 0.18), base)
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        mix.blend_type = "MULTIPLY"
        mix.inputs["Factor"].default_value = 0.6
        nt.links.new(a, mix.inputs["A"])
        nt.links.new(b, mix.inputs["B"])
        nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
        _bump(nt, bsdf, w.outputs["Fac"], 0.6, 0.04)
    elif kind == "tile":
        br = nt.nodes.new("ShaderNodeTexBrick")
        br.inputs["Scale"].default_value = 1.0
        br.inputs["Brick Width"].default_value = 0.3
        br.inputs["Row Height"].default_value = 0.22
        br.inputs["Mortar Size"].default_value = 0.01
        br.inputs["Color1"].default_value = (*base, 1)
        br.inputs["Color2"].default_value = (*dark, 1)
        nt.links.new(_scaled(nt, coord, (1, 1, 1)), br.inputs["Vector"])
        nt.links.new(br.outputs["Color"], bsdf.inputs["Base Color"])
        _bump(nt, bsdf, br.outputs["Fac"], 0.5, 0.03)
    elif kind == "metal":
        bsdf.inputs["Base Color"].default_value = (*base, 1)
        bsdf.inputs["Metallic"].default_value = 0.8
        bsdf.inputs["Roughness"].default_value = 0.55
    else:
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = 2.0
        nt.links.new(_scaled(nt, coord, (1, 1, 1)), n.inputs["Vector"])
        nt.links.new(_mix_col(nt, n.outputs["Fac"], dark, light), bsdf.inputs["Base Color"])
    return mat


def _ground():
    bpy.ops.mesh.primitive_plane_add(size=400, location=(0, 0, -0.02))
    g = bpy.context.active_object
    mat = bpy.data.materials.new("preview_ground")
    nt, bsdf, coord = _nodes(mat)
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 0.4
    n.inputs["Detail"].default_value = 10
    nt.links.new(coord.outputs["Object"], n.inputs["Vector"])
    nt.links.new(_mix_col(nt, n.outputs["Fac"], (0.17, 0.19, 0.09), (0.33, 0.30, 0.17)), bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 1.0
    g.data.materials.append(mat)
    return g


def _world():
    sc = bpy.context.scene
    if sc.world is None:
        sc.world = bpy.data.worlds.new("w")
    w = sc.world
    w.use_nodes = True
    nt = w.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    sky = nt.nodes.new("ShaderNodeTexSky")
    sky.sky_type = "NISHITA"
    sky.sun_elevation = math.radians(32)
    sky.sun_rotation = math.radians(215)
    sky.sun_disc = False
    bg = nt.nodes.new("ShaderNodeBackground")
    bg.inputs["Strength"].default_value = 0.22
    out = nt.nodes.new("ShaderNodeOutputWorld")
    nt.links.new(sky.outputs["Color"], bg.inputs["Color"])
    nt.links.new(bg.outputs["Background"], out.inputs["Surface"])
    sun = bpy.data.lights.new("sun", "SUN")
    sun.energy = 3.0
    sun.angle = math.radians(1.5)
    sun.color = (1.0, 0.95, 0.86)
    so = bpy.data.objects.new("sun", sun)
    sc.collection.objects.link(so)
    so.rotation_euler = (math.radians(58), 0, math.radians(215 - 180))


def _setup(w, h, samples):
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = samples
    sc.cycles.use_denoising = True
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.look = "AgX - Medium High Contrast"
    sc.view_settings.exposure = -0.45
    sc.render.image_settings.file_format = "JPEG"   # (PNG renders were ~2 MB each: 175 MB for the set)
    sc.render.image_settings.quality = 90


def _bounds(objs):
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in objs:
        for c in o.bound_box:
            p = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, p))
            hi = Vector(map(max, hi, p))
    return lo, hi


def _camera(lo, hi, direction=(1.0, -1.3, 0.42), lens=40, fill=1.0):
    centre = (lo + hi) / 2
    size = (hi - lo).length
    cd = bpy.data.cameras.new("cam")
    cd.lens = lens
    cam = bpy.data.objects.new("cam", cd)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    d = Vector(direction).normalized()
    cam.location = centre + d * size * 1.25 * fill
    target = centre
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (target - cam.location).to_track_quat("-Z", "Y")
    cd.clip_end = 2000
    return cam


def _apply_previews():
    for o in bpy.context.scene.objects:
        key = o.get("cwe_key")
        if key and o.type == "MESH":
            o.data.materials.clear()
            o.data.materials.append(preview_material(key))
            # smooth-looking shading isn't wanted on hard surfaces: keep flat, but a little edge rounding reads better
            for p in o.data.polygons:
                p.use_smooth = False


def beauty(asset, out_dir, cam=None, samples=int(os.environ.get("CWE_SAMPLES", "64"))):
    _apply_previews()
    _ground()
    _world()
    lod0 = [o for o in bpy.context.scene.objects if o.name.startswith(f"{asset.name}_lod0_")]
    for o in bpy.context.scene.objects:
        if o.name.startswith(f"{asset.name}_lod") and not o.name.startswith(f"{asset.name}_lod0_"):
            o.hide_render = True
    lo, hi = _bounds(lod0)
    _setup(1600, 1100, samples)
    c = _camera(lo, hi, **(cam or {}))
    bpy.context.scene.render.filepath = os.path.join(out_dir, f"{asset.name}_beauty.jpg")
    bpy.ops.render.render(write_still=True)
    print(f"RENDER {bpy.context.scene.render.filepath}")


def lod_strip(asset, out_dir, counts, samples=24):
    """Each LOD alone, the same camera (sheet step stitches them)."""
    objs = {k: [o for o in bpy.context.scene.objects if o.name.startswith(f"{asset.name}_lod{k}_")] for k in range(4)}
    _setup(800, 600, samples)
    for k in range(4):
        for j in range(4):
            for o in objs[j]:
                o.hide_render = j != k
        bpy.context.scene.render.filepath = os.path.join(out_dir, f"{asset.name}_lod{k}.jpg")
        bpy.ops.render.render(write_still=True)
    print(f"RENDER LODs {counts}")
