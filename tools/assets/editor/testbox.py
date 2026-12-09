"""Test FBX for the editor's importer: a box 1 (x) x 2 (y) x 3 (z) m standing on z = 0, with a marker cube at +x, top
end, and a thin plate at +y, bottom: exported in a given convention."""
import sys
import bpy
import bmesh
from mathutils import Matrix

args = sys.argv[sys.argv.index("--") + 1:]
out, conv = args[0], args[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
bm = bmesh.new()


def box(sx, sy, sz, c):
    r = bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.transform(bm, matrix=Matrix.Translation(c) @ Matrix.Diagonal((sx, sy, sz, 1)), verts=r["verts"])


box(1, 2, 3, (0, 0, 1.5))
box(0.6, 0.6, 0.6, (0.8, 0, 2.7))     # +x marker, top
box(0.4, 1.0, 0.2, (0, 1.5, 0.1))     # +y plate, bottom
me = bpy.data.meshes.new(conv)
bm.to_mesh(me)
ob = bpy.data.objects.new(conv, me)
bpy.context.scene.collection.objects.link(ob)
mat = bpy.data.materials.new("cwe_test_mat")
me.materials.append(mat)
if conv.endswith("zup"):
    bpy.ops.export_scene.fbx(filepath=out, axis_forward="Y", axis_up="Z", apply_scale_options="FBX_SCALE_ALL", mesh_smooth_type="FACE")
else:   # Blender's defaults (Y up, cm with the 100 on the objects)
    bpy.ops.export_scene.fbx(filepath=out, mesh_smooth_type="FACE")
print("wrote", out)
