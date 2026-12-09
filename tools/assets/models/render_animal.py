"""The beauty render of an animal.py animal (Blender 4.4, Cycles CPU): posed on its native rig with the species'
bone scales (the skeleton_scales entry), a procedural fur stand-in (the game's own textures come with the editor
import), a 1.8 m figure for scale."""
import math
import os

import bpy
from mathutils import Vector

import render as R


def fur_material(P):
    mat = bpy.data.materials.new("preview_fur")
    nt, bsdf, coord = R._nodes(mat)
    n = nt.nodes.new("ShaderNodeTexNoise")
    n.inputs["Scale"].default_value = 18.0
    n.inputs["Detail"].default_value = 10.0
    nt.links.new(R._scaled(nt, coord, (1, 1, 3)), n.inputs["Vector"])
    col = R._mix_col(nt, n.outputs["Fac"], tuple(c * 0.7 for c in P["colour"]), tuple(min(1, c * 1.2) for c in P["colour"]))
    # a paler belly: by the surface normal (downward faces)
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(geo.outputs["Normal"], sep.inputs["Vector"])
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -0.2
    mr.inputs["From Max"].default_value = -0.75
    nt.links.new(sep.outputs["Z"], mr.inputs["Value"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    nt.links.new(mr.outputs["Result"], mix.inputs["Factor"])
    nt.links.new(col, mix.inputs["A"])
    mix.inputs["B"].default_value = (*P["belly"], 1)
    nt.links.new(mix.outputs["Result"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.95
    try:
        bsdf.inputs["Sheen Weight"].default_value = 0.4
    except KeyError:
        pass
    R._bump(nt, bsdf, n.outputs["Fac"], 0.25, 0.01)
    return mat


def beauty(arm, body, P, scale_of, out_dir, frame, samples=int(os.environ.get("CWE_SAMPLES", "64"))):
    right, fwd, up = frame
    body.data.materials.clear()
    body.data.materials.append(fur_material(P))
    for p in body.data.polygons:
        p.use_smooth = True
    # the species' proportions: the common factor on the armature, the per-bone extras on the bones
    vals = sorted(scale_of.values())
    overall = vals[len(vals) // 2]
    arm.scale = (overall,) * 3
    for pb in arm.pose.bones:
        rel = scale_of.get(pb.name, overall) / overall
        if abs(rel - 1) > 1e-3:
            pb.scale = (rel, rel, rel)
    bpy.context.view_layer.update()
    lo = min((body.matrix_world @ Vector(c)).z for c in body.bound_box)
    arm.location.z -= lo
    bpy.context.view_layer.update()
    R._ground()
    R._world()
    bb = [body.matrix_world @ Vector(c) for c in body.bound_box]
    lo_v = Vector((min(p.x for p in bb), min(p.y for p in bb), min(p.z for p in bb)))
    hi_v = Vector((max(p.x for p in bb), max(p.y for p in bb), max(p.z for p in bb)))
    centre = (lo_v + hi_v) / 2
    length = max((hi_v - lo_v).x, (hi_v - lo_v).y)
    # the scale figure: beside and a little behind the animal, on the far side from the camera
    at = Vector((centre.x, centre.y, 0)) + right * (length * 0.9 + 0.6) - fwd * (length * 0.55)
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.22, depth=1.45, location=(at.x, at.y, 0.725))
    fig = bpy.context.active_object
    bpy.ops.mesh.primitive_uv_sphere_add(radius=0.14, location=(at.x, at.y, 1.63))
    head = bpy.context.active_object
    grey = bpy.data.materials.new("preview_figure")
    grey.diffuse_color = (0.5, 0.5, 0.53, 1)
    for o in (fig, head):
        o.data.materials.append(grey)
    R._setup(1600, 1100, samples)
    bpy.context.scene.view_settings.exposure = -0.8
    view = -right * 1.0 + fwd * 0.55 + up * 0.28
    R._camera(lo_v, hi_v, direction=tuple(view), lens=55, fill=1.45)
    bpy.context.scene.render.filepath = os.path.join(out_dir, f"{P['name']}_beauty.jpg")
    bpy.ops.render.render(write_still=True)
    print(f"RENDER {bpy.context.scene.render.filepath}")
