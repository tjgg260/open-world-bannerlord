"""Blender headless: import the game's human skeleton FBX and dump its bones (name, parent, rest head/tail/roll in armature
space, length), the armature's object transform and the scene's units. Usage:
  blender -b --factory-startup -P dump_skeleton.py -- <human_skeleton.fbx> <out.json>
"""
import bpy, sys, json, math
argv = sys.argv[sys.argv.index('--') + 1:]
src, out = argv[0], argv[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src, automatic_bone_orientation=False, ignore_leaf_bones=False)
arms = [o for o in bpy.context.scene.objects if o.type == 'ARMATURE']
meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
res = {'objects': [(o.name, o.type) for o in bpy.context.scene.objects], 'armatures': []}
for a in arms:
    d = {'name': a.name, 'matrix_world': [list(r) for r in a.matrix_world], 'scale': list(a.scale), 'bones': []}
    for b in a.data.bones:
        d['bones'].append({
            'name': b.name, 'parent': b.parent.name if b.parent else None,
            'head': [round(v, 5) for v in b.head_local], 'tail': [round(v, 5) for v in b.tail_local],
            'length': round(b.length, 5),
            'matrix_local': [[round(v, 5) for v in r] for r in b.matrix_local],
        })
    res['armatures'].append(d)
res['meshes'] = [(m.name, len(m.data.vertices)) for m in meshes]
res['unit'] = {'system': bpy.context.scene.unit_settings.system, 'scale_length': bpy.context.scene.unit_settings.scale_length}
res['fps'] = bpy.context.scene.render.fps
json.dump(res, open(out, 'w'), indent=1)
print('dumped', [(a['name'], len(a['bones'])) for a in res['armatures']], 'meshes', res['meshes'])
