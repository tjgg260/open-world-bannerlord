"""New wildlife on native skeletons (NEW_ASSETS.md 2.2): the deer on horse_skeleton, the wolf and the fox on
dog_skeleton, the boar on hog_skeleton. Blender 4.4 headless.

    "C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe" --background --factory-startup --python tools/assets/models/animal.py -- <species> <skeletons_dump.json> <out dir> [--no-render]

1. The native armature, bone for bone, from the game's own rest frames (play:skeletons writes skeletons_dump.json):
   each bone's rest matrix is the native frame exactly (Blender's bone Y along the frame's f, Z along its u, so X = s),
   with the native names and parents. A mesh bound to it binds the same way to the game's skeleton by name.
2. The body: a skin-modifier mesh grown along the bones, radii by bone (a species profile), subdivided once, then
   rigid parts (antlers, tusks, ears) on their bones.
3. Skinning: automatic (bone heat) weights; rigid parts weighted 100 % to their bone.
4. LODs: LOD0 and three decimated copies (organic shapes decimate well), each with the same weights.
5. Out: <name>.fbx (the armature and the four LOD meshes, native bone names, metres, Z up: the editor's skinned-mesh
   import), <name>_scales.xml (the skeleton_scales entry that gives the species its proportions on the native rig),
   <name>_beauty.png (posed with those bone scales) and <name>.json (bones, LOD triangle counts).
"""
import json
import math
import os
import re
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SPECIES = args[0] if args else "deer"
DUMP = os.path.abspath(args[1]) if len(args) > 1 else os.path.join(os.path.dirname(__file__), "skeletons_dump.json")
OUT = os.path.abspath(args[2]) if len(args) > 2 else os.path.join(os.path.dirname(__file__), "out")
RENDER = "--no-render" not in args
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

# ---- species profiles ------------------------------------------------------------------------------------------------
# radius rules: (regex on the bone name, (side radius, vertical radius) in metres at the native rig's size). The first
# match wins; bones matching nothing get no skin vertex (fingers, face details, helpers). `scales`: the skeleton_scales
# entry (bone regex -> uniform scale) that turns the native animal into this one; `colour`: the fur's preview colour.
PROFILES = {
    "deer": {
        "skeleton": "horse_skeleton", "name": "cwe_red_deer",
        "radii": [
            (r"^horsepelvis$", (0.27, 0.31)), (r"^horsespine1$", (0.29, 0.34)), (r"^horsespine2$", (0.30, 0.36)),
            (r"^horsespine3$", (0.27, 0.35)), (r"^horseneck1$", (0.15, 0.20)), (r"^horseneck2$", (0.11, 0.14)),
            (r"^horse_head$", (0.10, 0.12)),
            (r"^horse[lr]leg1$", (0.11, 0.15)), (r"^horse[lr]leg2$", (0.07, 0.08)), (r"^horse[lr]leg3$", (0.045, 0.05)),
            (r"^horse[lr]leg4$", (0.035, 0.035)), (r"ankle$", (0.032, 0.032)), (r"fronthoof$", (0.034, 0.03)),
            (r"femur$", (0.12, 0.17)), (r"tibia$", (0.065, 0.075)), (r"largecannon$", (0.04, 0.042)),
            (r"phalanx$", (0.035, 0.035)), (r"rear+t?hoof$", (0.034, 0.03)),
            (r"^horsetail1$", (0.035, 0.03)), (r"^horsetail[23]$", (0.018, 0.014)),
        ],
        "scales": [(r".*", 0.78), (r"neck", 0.92), (r"horse_head", 0.85), (r"tail", 0.5)],
        # the head: the native head bone sits at the poll; the skull and muzzle run forward and down from it
        "extend": [(r"^horse_head$", [(0.07, -0.03, 0.12, 0.13), (0.18, -0.10, 0.09, 0.095), (0.28, -0.16, 0.058, 0.062), (0.33, -0.19, 0.036, 0.036)])],
        "ears": [(r"^horse_head$", (0.07, -0.02, 0.08), (0.16, -0.06, 0.20), (0.03, 0.035), (0.012, 0.02))],
        "colour": (0.30, 0.18, 0.10), "belly": (0.55, 0.45, 0.33), "rigid": "antlers",
    },
    "wolf": {
        "skeleton": "dog_skeleton", "name": "cwe_grey_wolf",
        "radii": [
            (r"^Dog_root$", (0.13, 0.15)), (r"^Spine_01$", (0.135, 0.16)), (r"^Spine_0[23]$", (0.145, 0.18)), (r"^Spine_04$", (0.15, 0.19)),
            (r"^Chest_01$", (0.155, 0.2)), (r"Scapula$", (0.07, 0.1)),
            (r"humerus$", (0.055, 0.07)), (r"Radius$", (0.032, 0.036)), (r"Carpus$|Metacarpus$", (0.024, 0.026)),
            (r"^[LR]_Phalange$", (0.026, 0.018)),
            (r"^Neck_01$", (0.1, 0.12)), (r"^Neck_0[23]$", (0.085, 0.1)), (r"^Rig_Head$", (0.075, 0.08)),
            (r"^Rig_jaw$", (0.035, 0.032)), (r"^ear_(left|right)_01$", (0.02, 0.026)), (r"^ear_(left|right)_0[23]$", (0.008, 0.016)),
            (r"Patella$", (0.075, 0.1)), (r"Tibia$", (0.042, 0.05)), (r"Tarsus$|metatarsus$", (0.024, 0.026)),
            (r"Phalange_back$", (0.026, 0.018)),
            (r"^Tail_root$", (0.04, 0.045)), (r"^Tail_0[12]$", (0.055, 0.06)), (r"^Tail_0[34]$", (0.04, 0.045)),
        ],
        "scales": [(r".*", 1.05)],   # the native dog rig is already wolf-sized (1.44 m nose to tail tip)
        "extend": [(r"^Rig_Head$", [(0.06, -0.01, 0.06, 0.065), (0.13, -0.03, 0.038, 0.04), (0.19, -0.05, 0.025, 0.025)])],
        "colour": (0.30, 0.28, 0.25), "belly": (0.58, 0.54, 0.48), "rigid": None,
    },
    "fox": {
        "skeleton": "dog_skeleton", "name": "cwe_red_fox",
        "radii": None,   # the wolf's, slimmer (below)
        "scales": [(r".*", 0.55), (r"^Tail", 0.62)],
        "extend": [(r"^Rig_Head$", [(0.07, -0.01, 0.05, 0.055), (0.15, -0.03, 0.028, 0.03), (0.21, -0.05, 0.016, 0.016)])],
        "colour": (0.55, 0.24, 0.07), "belly": (0.85, 0.80, 0.72), "rigid": None,
    },
    "boar": {
        "skeleton": "hog_skeleton", "name": "cwe_wild_boar",
        "radii": [
            (r"^hog_root_joint$", (0.20, 0.24)), (r"^hog_spine_[12]_joint$", (0.23, 0.29)), (r"^hog_spine_[34]_joint$", (0.25, 0.32)),
            (r"^hog_neck_1_joint$", (0.21, 0.26)), (r"^hog_neck_2_joint$", (0.17, 0.2)), (r"^hog_head_joint$", (0.15, 0.17)),
            (r"^hog_nose_1_joint$", (0.06, 0.06)), (r"^hog_nose_2_joint$", (0.045, 0.042)),
            (r"ear_1_joint$", (0.014, 0.022)), (r"ear_[23]_joint$", (0.006, 0.012)),
            (r"scapula_1_joint$", (0.065, 0.075)), (r"front_leg_joint$", (0.045, 0.05)),
            (r"front_ankle_joint$", (0.032, 0.032)), (r"front_hoof_joint$", (0.03, 0.026)),
            (r"back_leg_joint$", (0.065, 0.08)), (r"back_leg_1_joint$", (0.035, 0.038)),
            (r"back_hoof_joint$", (0.03, 0.026)), (r"^hog_tail_[1-5]_joint$", (0.016, 0.016)),
        ],
        "scales": [(r".*", 1.0), (r"hog_spine_[34]|hog_neck", 1.06)],
        "colour": (0.16, 0.12, 0.09), "belly": (0.26, 0.20, 0.15), "rigid": "tusks",
    },
}
PROFILES["fox"]["radii"] = [(rx, (a * 0.8, b * 0.78)) for rx, (a, b) in PROFILES["wolf"]["radii"]]

P = PROFILES[SPECIES]
dump = json.load(open(DUMP, encoding="utf-8"))
if P["skeleton"] not in dump:
    raise SystemExit(f"{P['skeleton']} not in {DUMP} (have {', '.join(dump)})")
bones = dump[P["skeleton"]]


def frame_matrix(fr):
    s, f, u, o = (Vector(fr[k]) for k in ("s", "f", "u", "o"))
    m = Matrix((s, f, u)).transposed().to_4x4()
    m.translation = o
    return m


def radius_of(name):
    for rx, r in P["radii"]:
        if re.search(rx, name, re.I):
            return r
    return None


def along_axis():
    """Which native frame axis points from a bone to its child, by majority over the bones (the rig's convention),
    with its sign; and the axis Blender's bone Z takes."""
    votes = {}
    by_i = {b["i"]: b for b in bones}
    for b in bones:
        if b["parent"] < 0:
            continue
        p = by_i[b["parent"]]
        d = Vector(b["entity"]["o"]) - Vector(p["entity"]["o"])
        if d.length < 0.02:
            continue
        d.normalize()
        best = max(((k, sg) for k in "sfu" for sg in (1, -1)), key=lambda ks: Vector(p["entity"][ks[0]]).normalized().dot(d) * ks[1])
        votes[best] = votes.get(best, 0) + 1
    (axis, sign) = max(votes, key=votes.get)
    z = "u" if axis != "u" else "f"
    return axis, sign, z, votes


AXIS, SIGN, ZAX, VOTES = along_axis()


def build_armature():
    arm = bpy.data.armatures.new(P["skeleton"])
    ob = bpy.data.objects.new(P["skeleton"], arm)
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    eb = {}
    children = {}
    for b in bones:
        children.setdefault(b["parent"], []).append(b)
    for b in bones:
        m = frame_matrix(b["entity"])
        head = m.translation
        f = Vector(b["entity"][AXIS]).normalized() * SIGN   # the rig's bone direction (along_axis)
        u = Vector(b["entity"][ZAX]).normalized()
        kids = [c for c in children.get(b["i"], []) if (Vector(c["entity"]["o"]) - head).length > 1e-3]
        length = min((Vector(c["entity"]["o"]) - head).length for c in kids) if kids else 0.08
        length = max(0.03, length)
        e = arm.edit_bones.new(b["name"])
        e.head = head
        e.tail = head + f * length        # Blender bone Y = the native axis the bones run along ...
        e.align_roll(u)                   # ... Z = the next native axis: the rest matrix is the native frame, its axes permuted
        eb[b["i"]] = e
    for b in bones:
        if b["parent"] >= 0:
            eb[b["i"]].parent = eb[b["parent"]]
    bpy.ops.object.mode_set(mode="OBJECT")
    return ob


def animal_frame():
    """The animal's own axes: forward from the pelvis to the head (level), up +z, right = forward x up."""
    pel = next((b for b in bones if re.search(r"pelvis|root", b["name"], re.I)), bones[0])
    fwd = Vector(head_bone()["entity"]["o"]) - Vector(pel["entity"]["o"])
    fwd.z = 0
    fwd.normalize()
    up = Vector((0, 0, 1))
    return fwd.cross(up), fwd, up


def build_body(arm_ob):
    """A skin-modifier body: a vertex per bone that has a radius, edges along the bone tree (skipping bones without
    one, so a chain of helpers still connects); the profile's extensions (a muzzle grown forward from the head bone,
    ears) as extra chains; short stubs at the other leaf ends (hooves, tail tips)."""
    me = bpy.data.meshes.new(P["name"])
    bm = bmesh.new()
    vid, rad = {}, {}
    by_i = {b["i"]: b for b in bones}
    for b in bones:                       # (the dump lists parents before their children)
        r = radius_of(b["name"])
        if r is None:
            continue
        o = Vector(b["entity"]["o"])
        p = b["parent"]
        while p >= 0 and p not in vid:
            p = by_i[p]["parent"]
        if p >= 0 and (vid[p].co - o).length < 0.06:
            # almost on its skinned ancestor (a chest node and the spine end): share its vertex, or the skin
            # modifier tears the surface between them
            v = vid[p]
            vid[b["i"]] = v
            rad[v] = (max(rad[v][0], r[0]), max(rad[v][1], r[1]))
            continue
        v = bm.verts.new(o)
        vid[b["i"]] = v
        rad[v] = r
    edges = set()

    def link(a, b):
        key = tuple(sorted((id(a), id(b))))   # (new verts' .index is -1 until indexed)
        if key not in edges and (a.co - b.co).length > 1e-3:
            edges.add(key)
            bm.edges.new((a, b))

    for b in bones:
        if b["i"] not in vid:
            continue
        p = b["parent"]
        while p >= 0 and p not in vid:
            p = by_i[p]["parent"]
        if p >= 0:
            link(vid[p], vid[b["i"]])
    right, fwd, up = animal_frame()
    extended = set()
    for rx, chain in P.get("extend", []):
        for b in bones:
            if b["i"] in vid and re.search(rx, b["name"]):
                prev = vid[b["i"]]
                for (df, du, r0, r1) in chain:          # forward and up offsets in the animal's frame, radii
                    v = bm.verts.new(vid[b["i"]].co + fwd * df + up * du)
                    rad[v] = (r0, r1)
                    link(prev, v)
                    prev = v
                extended.add(b["i"])
    for (rx, base, tip, r0, r1) in P.get("ears", []):
        for b in bones:
            if b["i"] in vid and re.search(rx, b["name"]):
                o = vid[b["i"]].co
                for side in (-1, 1):
                    v0 = bm.verts.new(o + right * side * base[0] + fwd * base[1] + up * base[2])
                    v1 = bm.verts.new(o + right * side * tip[0] + fwd * tip[1] + up * tip[2])
                    rad[v0], rad[v1] = r0, r1
                    link(vid[b["i"]], v0)
                    link(v0, v1)
    for b in bones:
        if b["i"] in vid and b["i"] not in extended and not any(c["parent"] == b["i"] and c["i"] in vid for c in bones):
            f = Vector(b["entity"][AXIS]).normalized() * SIGN
            v = bm.verts.new(vid[b["i"]].co + f * 0.06)
            r = rad[vid[b["i"]]]
            rad[v] = (r[0] * 0.7, r[1] * 0.7)
            link(vid[b["i"]], v)
    bm.verts.index_update()
    radii = {v.index: rad[v] for v in bm.verts}
    root_v = next((vid[b["i"]] for b in bones if b["i"] in vid and re.search(r"pelvis|root", b["name"], re.I)), next(iter(vid.values())))
    root_index = root_v.index
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(P["name"] + "_lod0", me)
    bpy.context.scene.collection.objects.link(ob)
    mod = ob.modifiers.new("skin", "SKIN")
    mod.use_smooth_shade = True
    sv = me.skin_vertices[0].data
    for k in range(len(me.vertices)):
        sv[k].radius = radii.get(k, (0.02, 0.02))
    sv[root_index].use_root = True
    sub = ob.modifiers.new("sub", "SUBSURF")
    sub.levels = 1
    sub.render_levels = 1
    bpy.context.view_layer.objects.active = ob
    for m in list(ob.modifiers):
        bpy.ops.object.modifier_apply(modifier=m.name)
    return ob


def assign_weights(body, arm):
    """Deterministic skin weights: each vertex to its two nearest skinned bone segments (head to tail), blended by
    inverse distance to the fourth power. Only bones that carry skin (a radius) take weight, so helpers (the tongue,
    the mouth corners) stay out. Reproducible run to run, unlike bone heat, which fails silently on skin meshes."""
    segs = []
    for b in arm.data.bones:
        if radius_of(b.name) is None:
            continue
        segs.append((b.name, arm.matrix_world @ b.head_local, arm.matrix_world @ b.tail_local))
    groups = {name: body.vertex_groups.get(name) or body.vertex_groups.new(name=name) for name, _, _ in segs}
    for v in body.data.vertices:
        if v.groups:          # the rigid parts are weighted already
            continue
        p = body.matrix_world @ v.co
        ds = []
        for name, a, b in segs:
            ab = b - a
            tt = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
            ds.append(((p - (a + ab * tt)).length, name))
        ds.sort()
        (d0, n0), (d1, n1) = ds[0], ds[1]
        w0, w1 = 1.0 / (d0 ** 4 + 1e-6), 1.0 / (d1 ** 4 + 1e-6)
        s = w0 + w1
        groups[n0].add([v.index], w0 / s, "REPLACE")
        if w1 / s > 0.05:
            groups[n1].add([v.index], w1 / s, "ADD")
    m = body.modifiers.new("arm", "ARMATURE")
    m.object = arm
    body.parent = arm


def head_bone():
    hs = [b for b in bones if re.search(r"head", b["name"], re.I) and not re.search(r"ear|jaw|eye|nose", b["name"], re.I)]
    return hs[0] if hs else bones[-1]


def rigid_parts():
    """Antlers (deer) or tusks (boar) on the head bone, in the head's frame."""
    kind = P.get("rigid")
    if not kind:
        return None
    hb = head_bone()
    hp = Vector(hb["entity"]["o"])
    right, fwd, up = animal_frame()
    m = Matrix((right, fwd, up)).transposed().to_4x4()
    m.translation = hp
    bm = bmesh.new()

    def tube(p0, p1, r0, r1):
        a, b = Vector(p0), Vector(p1)
        d = b - a
        t = bmesh.new()
        bmesh.ops.create_cone(t, cap_ends=True, segments=6, radius1=r0, radius2=r1, depth=d.length)
        q = Vector((0, 0, 1)).rotation_difference(d.normalized())
        bmesh.ops.transform(t, matrix=Matrix.Translation((a + b) / 2) @ q.to_matrix().to_4x4(), verts=t.verts)
        tmp = bpy.data.meshes.new("t")
        t.to_mesh(tmp)
        t.free()
        bm.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)

    # in the head frame: s right, f forward (along the head bone), u up
    if kind == "antlers":
        for side in (-1, 1):
            base = Vector((side * 0.06, 0.02, 0.10))
            pts = [base, base + Vector((side * 0.18, -0.08, 0.30)), base + Vector((side * 0.32, -0.18, 0.62)), base + Vector((side * 0.30, -0.10, 0.92))]
            for a, b in zip(pts[:-1], pts[1:]):
                tube(a, b, 0.028, 0.02)
            for k, tip in enumerate(((0.04, 0.22, 0.10), (0.10, 0.12, 0.22), (0.12, 0.05, 0.25), (0.02, 0.10, 0.20))):
                a = pts[min(k, 2)] + (pts[min(k, 2) + 1] - pts[min(k, 2)]) * 0.4
                tube(a, a + Vector((side * tip[0], tip[1], tip[2])), 0.018, 0.006)
    else:
        for side in (-1, 1):
            a = Vector((side * 0.04, 0.12, -0.03))
            tube(a, a + Vector((side * 0.03, 0.03, 0.06)), 0.009, 0.002)
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    me = bpy.data.meshes.new(kind)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(kind, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob, hb["name"]


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    arm = build_armature()
    body = build_body(arm)
    rp = rigid_parts()
    if rp:
        ob, bone_name = rp
        vg = ob.vertex_groups.new(name=bone_name)
        vg.add(list(range(len(ob.data.vertices))), 1.0, "REPLACE")
        mark = ob.vertex_groups.new(name="cwe_rigid")          # (LOD3 leaves the rigid parts out; dropped before export)
        mark.add(list(range(len(ob.data.vertices))), 1.0, "REPLACE")
    if rp:
        # join the rigid part into the body first (its vertices keep their 100 % head weight)
        bpy.ops.object.select_all(action="DESELECT")
        rp[0].select_set(True)
        body.select_set(True)
        bpy.context.view_layer.objects.active = body
        bpy.ops.object.join()
    assign_weights(body, arm)
    how = "nearest two bone segments, inverse distance^4 (deterministic)"
    unweighted = sum(1 for v in body.data.vertices if not v.groups)
    # LODs: decimated copies (the vertex groups survive the collapse)
    lods = [body]
    for k, ratio in ((1, 0.4), (2, 0.12), (3, 0.03)):
        c = body.copy()
        c.data = body.data.copy()
        c.name = f"{P['name']}_lod{k}"
        bpy.context.scene.collection.objects.link(c)
        if k == 3 and c.vertex_groups.get("cwe_rigid"):
            gi = c.vertex_groups["cwe_rigid"].index
            bm = bmesh.new()
            bm.from_mesh(c.data)
            dl = bm.verts.layers.deform.active
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if dl and gi in v[dl]], context="VERTS")
            bm.to_mesh(c.data)
            bm.free()
            ratio = 0.08
        d = c.modifiers.new("dec", "DECIMATE")
        d.ratio = ratio
        bpy.context.view_layer.objects.active = c
        bpy.ops.object.modifier_apply(modifier="dec")
        c.hide_render = True
        lods.append(c)
    for o in lods:
        g = o.vertex_groups.get("cwe_rigid")
        if g:
            o.vertex_groups.remove(g)
    tris = [sum(len(p.vertices) - 2 for p in o.data.polygons) for o in lods]
    os.makedirs(OUT, exist_ok=True)
    # the skeleton_scales entry: the native rig scaled bone by bone into this species
    scale_of = {}
    for b in bones:
        s = 1.0
        for rx, v in P["scales"]:
            if re.search(rx, b["name"], re.I):
                s = v
        scale_of[b["name"]] = s
    with open(os.path.join(OUT, P["name"] + "_scales.xml"), "w", encoding="utf-8") as fh:
        fh.write(f'<!-- skeleton_scales entry for {P["name"]} on {P["skeleton"]} (NEW_ASSETS.md 2.2) -->\n')
        fh.write(f'<Scale_for_skeleton id="{P["name"]}" skeleton="{P["skeleton"]}">\n')
        for name, s in scale_of.items():
            if abs(s - 1.0) > 1e-3:
                fh.write(f'  <bone name="{name}" scale="{s:.3f}, {s:.3f}, {s:.3f}"/>\n')
        fh.write("</Scale_for_skeleton>\n")
    bpy.ops.export_scene.fbx(filepath=os.path.join(OUT, P["name"] + ".fbx"), apply_scale_options="FBX_SCALE_UNITS", axis_forward="Y",
                             axis_up="Z", bake_space_transform=False, add_leaf_bones=False, primary_bone_axis="Y", secondary_bone_axis="X",
                             use_armature_deform_only=False, mesh_smooth_type="FACE")
    info = {"name": P["name"], "skeleton": P["skeleton"], "bones": len(bones), "lod_triangles": tris, "weights": how,
            "unweighted_vertices": unweighted, "head_bone": head_bone()["name"],
            "bone_axes": {"blender_y": f"{'+' if SIGN > 0 else '-'}{AXIS}", "blender_z": ZAX, "votes": {f"{k[1] > 0 and '+' or '-'}{k[0]}": v for k, v in VOTES.items()}}}
    with open(os.path.join(OUT, P["name"] + ".json"), "w", encoding="utf-8") as fh:
        json.dump(info, fh, indent=1)
    print(f"ANIMAL {P['name']} on {P['skeleton']}: {len(bones)} bones, LOD triangles {tris}, weights {how}, unweighted {unweighted}")
    if RENDER:
        import render_animal
        render_animal.beauty(arm, body, P, scale_of, OUT, animal_frame())


main()
