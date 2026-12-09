"""Our deer, boar and wolf on the native skeletons, for the one-time editor import (tools/assets/EDITOR_IMPORT_GUIDE.md,
"Animals"; the game side: CalradiaWorldEngine/src/Gameplay/Wildlife, ModuleData/cwe_animals.xml). Blender 4.4 headless:

    blender -b --factory-startup -P tools/assets/animals/build_animals.py -- <out AssetSources dir> <previews dir> [deer boar wolf]

1. The rig, as TaleWorlds ships one. The deer uses the game's own modding_resources/skeletons/horse_skeleton.fbx as it
   is. The wolf (dog_skeleton) and the boar (hog_skeleton) have no shipped FBX: their armatures are rebuilt from the
   in-game rest frames (tools/assets/models/skeletons_dump.json) in the horse file's exact convention, checked on the
   horse itself: the armature object at scale 0.01 turned +90 degrees about X (a Y-up file in centimetres), bones in
   metres in armature space = engine model space (x right, y forward, z up) taken to (x, z, -y), each bone's rest
   matrix the engine frame with Blender's X, Y, Z on the engine's s, f, u, and the names "<engine name>_<index>"
   (horsepelvis_0 ...), which is how the shipped file names them.
2. The body, modelled in engine space on the bones' joints: metaballs (ellipsoids for the trunk, haunches and skull,
   chains of balls tapering along the limbs, neck and tail), polygonised at 1.2 cm and decimated to about 6000
   triangles; ears, antlers and tusks as rigid parts on their bones.
3. Skin weights by region: every metaball element belongs to a body region (trunk, neck, head, each leg, tail), a
   vertex takes the region of the element it lies in, and its weights go to the nearest two or three bone segments
   of that region (joint to child joint), by inverse distance to the fourth power, then smoothed over the mesh twice
   and limited to four bones. Nothing bleeds from a leg into the belly. Rigid parts are 100 % on their bone.
4. One material per animal (cwe_<animal>_mat) with a baked 1024 diffuse map (<name>_d.png: coat zones by anatomy,
   fur noise) and a tangent normal map (<name>_n.png: fur strands), UVs by smart projection.
5. Out: <out>/cwe_<animal>/cwe_<animal>.fbx (the armature and the mesh "cwe_<animal>") and the two PNGs beside it; a
   preview render in the rest pose and one with the legs and neck bent (the weights under a pose) in <previews>. The
   FBX is written in engine space (Z up, metres, the armature's turn and scale applied: the bones keep their names and
   rest frames), the convention the editor imports right with "Convert to unit: m" and "Convert to Z-up" off.
"""
import json
import math
import os
import re
import sys

import bmesh
import bpy
from mathutils import Matrix, Quaternion, Vector

_ELEMENTS = []
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(args[0]) if len(args) > 0 else os.path.join(ROOT, "CalradiaWorldEngine", "AssetSources")
PREV = os.path.abspath(args[1]) if len(args) > 1 else os.path.join(HERE, "previews")
WANT = [a for a in args[2:] if not a.startswith("-")] or ["deer", "boar", "wolf"]
DUMP = os.path.join(ROOT, "tools", "assets", "models", "skeletons_dump.json")
HORSE_FBX = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\modding_resources\skeletons\horse_skeleton.fbx"
RES = 0.012          # metaball polygonisation (m)
TRIS = 6000          # the body's triangle budget
SURF = 0.575         # an isolated metaball's surface radius / its radius (threshold 0.6, stiffness 2)

# engine model space (x right, y forward, z up) -> the shipped FBX's armature space (x, z, -y)
P = Matrix(((1, 0, 0), (0, 0, 1), (0, -1, 0)))
ARM_WORLD = Matrix(((0.01, 0, 0, 0), (0, 0, -0.01, 0), (0, 0.01, 0, 0), (0, 0, 0, 1)))


# ---------------------------------------------------------------------------------------------------------- the rig
class Rig:
    """The native skeleton's rest joints in engine space, by engine bone name."""

    def __init__(self, skeleton):
        self.bones = json.load(open(DUMP, encoding="utf-8"))[skeleton]
        self.by = {b["name"]: b for b in self.bones}
        self.by_i = {b["i"]: b for b in self.bones}
        self.joints = {}   # joints read from the armature instead (the shipped horse file: model on its own bones)

    def j(self, name):
        return self.joints.get(name) or Vector(self.by[name]["entity"]["o"])

    def frame(self, name):
        e = self.by[name]["entity"]
        return Vector(e["s"]), Vector(e["f"]), Vector(e["u"])

    def children(self, name):
        i = self.by[name]["i"]
        return [b["name"] for b in self.bones if b["parent"] == i]


def build_armature(rig, skeleton):
    """An armature in the shipped horse FBX's convention (module docstring, 1)."""
    arm = bpy.data.armatures.new(skeleton)
    ob = bpy.data.objects.new(skeleton + "_notused", arm)   # (the root's name in TaleWorlds' own file: horse_skeleton_notused)
    bpy.context.scene.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    eb = {}
    for b in rig.bones:
        s, f, u = rig.frame(b["name"])
        head = P @ rig.j(b["name"])
        kids = [rig.j(c) for c in rig.children(b["name"])]
        length = max(0.03, min(((k - rig.j(b["name"])).length for k in kids), default=0.08))
        rot = Matrix(((0, 0, 0), (0, 0, 0), (0, 0, 0)))
        cols = [P @ s.normalized(), P @ f.normalized(), P @ u.normalized()]
        for c in range(3):
            for r in range(3):
                rot[r][c] = cols[c][r]
        e = arm.edit_bones.new(f"{b['name']}_{b['i']}")
        e.head = head
        e.tail = head + cols[1] * length
        m = rot.to_4x4()
        m.translation = head
        e.matrix = m
        e.length = length
        eb[b["i"]] = e
    for b in rig.bones:
        if b["parent"] >= 0:
            eb[b["i"]].parent = eb[b["parent"]]
    bpy.ops.object.mode_set(mode="OBJECT")
    ob.matrix_world = ARM_WORLD
    return ob


def import_horse():
    bpy.ops.import_scene.fbx(filepath=HORSE_FBX, automatic_bone_orientation=False, ignore_leaf_bones=False)
    return next(o for o in bpy.context.scene.objects if o.type == "ARMATURE")


def bone_map(arm):
    """Engine bone name -> the armature's bone name (the shipped "<name>_<index>")."""
    m = {}
    for b in arm.data.bones:
        mm = re.match(r"(.*)_(\d+)$", b.name)
        if mm and "notused" not in b.name:
            m[mm.group(1)] = b.name
    return m


# ------------------------------------------------------------------------------------------------------ modelling
class Body:
    """Metaball elements in engine space, each tagged with a body region."""

    def __init__(self, name):
        self.mb = bpy.data.metaballs.new(name)
        self.mb.resolution = RES
        self.mb.render_resolution = RES
        self.mb.threshold = 0.6
        self.elements = []   # (centre, rotation, surface half-extents, region)

    def blob(self, at, r, region, size=(1, 1, 1), along=None, stiff=2.0, reach=1.0):
        """An ellipsoid of surface half-extents r * size (x, y, z), its y axis turned onto `along` if given (reach: how
        much bigger it really ends up, for the region test: a tube's balls swell each other)."""
        e = self.mb.elements.new(type="ELLIPSOID")
        e.co = at
        e.radius = r / SURF
        e.size_x, e.size_y, e.size_z = size
        e.stiffness = stiff
        q = Quaternion()
        if along is not None:
            q = Vector((0, 1, 0)).rotation_difference(Vector(along).normalized())
            e.rotation = q
        self.elements.append((Vector(at), q, Vector(size) * (r * reach), region))

    def tube(self, pts, radii, region, step=0.35, squash=(1.0, 1.0)):
        """Balls along a polyline, the radius tapering point to point (step: spacing / radius)."""
        for k in range(len(pts) - 1):
            a, b = Vector(pts[k]), Vector(pts[k + 1])
            ra, rb = radii[k], radii[k + 1]
            d = (b - a).length
            n = max(1, int(d / (step * min(ra, rb))))
            for t in range(n + (1 if k == len(pts) - 2 else 0)):
                x = t / n
                r = ra + (rb - ra) * x
                # neighbouring balls add their fields: a chain swells by about 1/0.62 over one ball, so each is shrunk
                self.blob(a.lerp(b, x), r * 0.62, region, size=(squash[0], 1, squash[1]), along=b - a, reach=1 / 0.62)

    def to_mesh(self, name):
        _ELEMENTS.append(list(self.elements))   # (the mesh no longer knows them: assign_regions reads them here)
        ob = bpy.data.objects.new(name + "_mb", self.mb)
        bpy.context.scene.collection.objects.link(ob)
        bpy.ops.object.select_all(action="DESELECT")
        bpy.context.view_layer.objects.active = ob
        ob.select_set(True)
        bpy.context.view_layer.update()
        bpy.ops.object.convert(target="MESH")
        me = bpy.context.view_layer.objects.active
        me.name = name
        me.data.name = name
        return me


def decimate(ob, tris):
    have = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    if have > tris:
        d = ob.modifiers.new("dec", "DECIMATE")
        d.ratio = tris / have
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.modifier_apply(modifier="dec")
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.quads_convert_to_tris()
    bpy.ops.object.mode_set(mode="OBJECT")
    for p in ob.data.polygons:
        p.use_smooth = True


def part_mesh(name, build):
    """A rigid part built with bmesh in engine space."""
    bm = bmesh.new()
    build(bm)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    for p in ob.data.polygons:
        p.use_smooth = True
    return ob


def cone(bm, a, b, ra, rb, seg=8):
    a, b = Vector(a), Vector(b)
    d = b - a
    t = bmesh.new()
    bmesh.ops.create_cone(t, cap_ends=True, segments=seg, radius1=ra, radius2=rb, depth=d.length)
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    bmesh.ops.transform(t, matrix=Matrix.Translation((a + b) / 2) @ q.to_matrix().to_4x4(), verts=t.verts)
    tmp = bpy.data.meshes.new("t")
    t.to_mesh(tmp)
    t.free()
    bm.from_mesh(tmp)
    bpy.data.meshes.remove(tmp)


def curve_tube(bm, pts, ra, rb, seg=7):
    for k in range(len(pts) - 1):
        x0, x1 = k / (len(pts) - 1), (k + 1) / (len(pts) - 1)
        cone(bm, pts[k], pts[k + 1], ra + (rb - ra) * x0, ra + (rb - ra) * x1, seg)


def leaf(bm, base, tip, width, normal, thick=0.008):
    """An ear: a pointed leaf from base to tip, `width` across, facing `normal`, with a little thickness."""
    base, tip, normal = Vector(base), Vector(tip), Vector(normal).normalized()
    ax = (tip - base)
    side = ax.cross(normal).normalized()
    rows = [(0.0, 0.45), (0.3, 0.5), (0.65, 0.36), (1.0, 0.0)]
    front, back = [], []
    for t, w in rows:
        c = base + ax * t
        for s in (-1, 1):
            off = side * s * width * w
            front.append(bm.verts.new(c + off + normal * thick))
            back.append(bm.verts.new(c + off - normal * thick))
    n = len(rows)
    for k in range(n - 1):
        for vs in ((front, False), (back, True)):
            v = vs[0]
            q = [v[2 * k], v[2 * k + 1], v[2 * k + 3], v[2 * k + 2]]
            bm.faces.new(q[::-1] if vs[1] else q)
    for k in range(n - 1):
        for s in (0, 1):
            bm.faces.new((front[2 * k + s], back[2 * k + s], back[2 * k + 2 + s], front[2 * k + 2 + s])[::(-1 if s else 1)])


# ---------------------------------------------------------------------------------------------------------- species
def deer(rig):
    """A red deer stag on the horse rig: slimmer than the horse, a deep chest, long thin legs, a short tail, a light
    rump patch, ears and antlers."""
    j = rig.j
    B = Body("cwe_deer")
    # the trunk, rump to brisket: a deep chest behind the forelegs, the belly tucked up towards the flank (the spine sits
    # ~10 cm under the back line)
    for y, z, rx, ry, rz in ((-0.55, 1.27, 0.14, 0.16, 0.17), (-0.38, 1.28, 0.165, 0.2, 0.19), (-0.12, 1.24, 0.18, 0.22, 0.2),
                             (0.15, 1.21, 0.19, 0.24, 0.25), (0.45, 1.21, 0.17, 0.2, 0.27), (0.75, 1.14, 0.12, 0.16, 0.2)):
        B.blob((0, y, z), 1.0, "trunk", size=(rx, ry, rz))
    for s in (-1, 1):
        B.blob((s * 0.06, 0.55, 1.36), 1.0, "trunk", size=(0.1, 0.14, 0.12))   # withers and shoulder blades
    # the neck: from the chest up to the poll, thick at the base (a stag's), the throat in front
    n1, n2, hd = j("horseneck1"), j("horseneck2"), j("horse_head")
    B.tube([n1 + Vector((0, 0.06, -0.03)), n2 + Vector((0, 0.03, -0.03)), hd + Vector((0, 0.01, -0.06))], [0.16, 0.115, 0.085], "neck", squash=(0.85, 1.1))
    # the head: the skull behind the eyes, a wedge of a muzzle forward and down, a blunt nose
    fwd = Vector((0, 0.75, -0.66)).normalized()
    skull = hd + Vector((0, 0.07, -0.06))
    B.blob(skull, 1.0, "head", size=(0.075, 0.1, 0.085), along=fwd)
    B.tube([skull + fwd * 0.08, skull + fwd * 0.18, skull + fwd * 0.27], [0.066, 0.055, 0.045], "head", squash=(0.82, 1.0))
    B.blob(skull + fwd * 0.29, 0.042, "head", size=(1.0, 0.8, 0.85), along=fwd)
    for s, side in ((-1, "l"), (1, "r")):
        L = lambda n: j(f"horse{side}{n}")
        inset = Vector((-s * 0.03, 0, 0))
        # the forelegs: the upper arm inside the chest, a muscled forearm, thin cannons, the fetlock and the hoof
        B.tube([L("leg2") + inset, L("leg3") + inset * 0.5 + Vector((0, 0, 0.04))], [0.075, 0.062], "fl" + side)
        B.tube([L("leg3") + Vector((0, 0, 0.04)), L("leg4"), L("legankle"), L("fronthoof")], [0.056, 0.03, 0.023, 0.022], "fl" + side)
        B.blob(L("fronthoof") + Vector((0, 0.01, -0.03)), 0.03, "fl" + side, size=(0.8, 1.15, 0.75))
        # the hindlegs: the haunch from the hip to the stifle, the gaskin, the hock, the cannon
        fem, tib = j(f"horse{side}femur"), j(f"horse{side}tibia")
        B.blob(fem.lerp(tib, 0.45) + Vector((-s * 0.03, -0.06, 0.0)), 1.0, "bl" + side, size=(0.1, 0.17, 0.22), along=Vector((0, 0.3, 1)))
        hoof = j(f"horse{side}rear{'t' if side == 'r' else ''}hoof")
        B.tube([tib + Vector((0, -0.03, 0.04)), j(f"horse{side}largecannon"), j(f"horse{side}phalanx"), hoof], [0.064, 0.03, 0.023, 0.022], "bl" + side)
        B.blob(hoof + Vector((0, 0.01, -0.03)), 0.03, "bl" + side, size=(0.8, 1.15, 0.75))
    # the tail: a short flag hanging from the rump
    t1 = j("horsetail1")
    B.tube([t1 + Vector((0, 0.03, -0.02)), t1 + Vector((0, -0.04, -0.08)), t1 + Vector((0, -0.05, -0.17))], [0.04, 0.035, 0.02], "tail", squash=(1.2, 0.7))
    body = B.to_mesh("cwe_deer")

    def ears(bm):
        for s in (-1, 1):
            base = hd + Vector((s * 0.05, 0.02, 0.02))
            leaf(bm, base, base + Vector((s * 0.14, -0.05, 0.10)), 0.085, Vector((0, 0.6, 0.2)))

    def antlers(bm):
        for s in (-1, 1):
            b0 = hd + Vector((s * 0.045, 0.05, 0.05))
            beam = [b0, b0 + Vector((s * 0.09, -0.05, 0.16)), b0 + Vector((s * 0.19, -0.13, 0.33)), b0 + Vector((s * 0.24, -0.16, 0.50)),
                    b0 + Vector((s * 0.22, -0.10, 0.64))]
            curve_tube(bm, beam, 0.026, 0.012)
            for k, (dx, dy, dz, ln) in enumerate(((0.02, 0.9, 0.35, 0.16), (0.05, 0.85, 0.5, 0.15), (0.12, 0.6, 0.75, 0.12), (-0.1, 0.4, 0.9, 0.1))):
                a = beam[k] + (beam[k + 1] - beam[k]) * 0.35
                tip = a + Vector((s * dx, dy, dz)).normalized() * ln
                curve_tube(bm, [a, a.lerp(tip, 0.5) + Vector((0, 0, 0.01)), tip], 0.016, 0.005, seg=6)

    parts = [(part_mesh("ears", ears), "horse_head", "ear"), (part_mesh("antlers", antlers), "horse_head", "antler")]
    regions = {
        "trunk": ["horsepelvis", "horsespine1", "horsespine2", "horsespine3", "horselleg1", "horserleg1", "horselfemur", "horserfemur", "horseneck1"],
        "neck": ["horseneck1", "horseneck2", "horse_head", "horsespine3"],
        "head": ["horse_head", "horseneck2"],
        "tail": ["horsetail1", "horsetail2", "horsepelvis"],
        "fll": ["horselleg1", "horselleg2", "horselleg3", "horselleg4", "horsellegankle", "horselfronthoof"],
        "flr": ["horserleg1", "horserleg2", "horserleg3", "horserleg4", "horserlegankle", "horserfronthoof"],
        "bll": ["horselfemur", "horseltibia", "horsellargecannon", "horselphalanx", "horselrearhoof", "horsepelvis"],
        "blr": ["horserfemur", "horsertibia", "horserlargecannon", "horserphalanx", "horserrearthoof", "horsepelvis"],
    }

    def zone(p, n, region):
        """The coat (sRGB): red-brown above, a paler belly and throat, a cream rump patch, darker legs, black hooves
        and nose, bone-brown antlers with pale tips."""
        if region == "antler":
            return (0.45, 0.36, 0.26) if p.z < hd.z + 0.4 else (0.86, 0.81, 0.70)
        if region == "ear":
            return (0.45, 0.32, 0.22)
        if p.z < 0.11:
            return (0.09, 0.08, 0.07)
        if region == "head" and (p - (skull + fwd * 0.29)).length < 0.05:
            return (0.09, 0.08, 0.07)
        eye = skull + fwd * 0.05 + Vector((math.copysign(0.072, p.x), 0, 0.01))
        if region == "head" and (p - eye).length < 0.02:
            return (0.04, 0.04, 0.04)
        if region == "tail" and n.y > 0.2:
            return (0.30, 0.18, 0.10)
        if p.y < -0.5 and p.z > 1.04 and abs(p.x) < 0.14 or region == "tail":
            return (0.88, 0.82, 0.70)
        if n.z < -0.5 and region in ("trunk", "neck") or region == "head" and n.z < -0.6:
            return (0.72, 0.62, 0.50)
        if region.startswith(("fl", "bl")) and p.z < 0.75:
            return (0.40, 0.30, 0.22)
        return (0.50, 0.30, 0.17)

    return body, parts, regions, zone, {"rest": "horse_skeleton", "fur": 0.9}


def boar(rig):
    """A wild boar on the hog rig: the weight in the front, a high shoulder ridge with a bristly mane, a long wedge of a
    head with a snout disc and tusks, short legs, a thin tail."""
    j = rig.j
    B = Body("cwe_boar")
    for y, z, rx, ry, rz in ((-0.40, 0.58, 0.14, 0.13, 0.17), (-0.25, 0.59, 0.165, 0.2, 0.2), (-0.03, 0.60, 0.19, 0.24, 0.235),
                             (0.15, 0.62, 0.2, 0.2, 0.265), (0.27, 0.64, 0.18, 0.14, 0.25)):
        B.blob((0, y, z), 1.0, "trunk", size=(rx, ry, rz))
    B.tube([(0, -0.2, 0.80), (0, 0.05, 0.86), (0, 0.25, 0.89), (0, 0.34, 0.84)], [0.05, 0.07, 0.075, 0.06], "trunk", squash=(0.55, 1.0))   # the ridge
    hd, n1, n2 = j("hog_head_joint"), j("hog_nose_1_joint"), j("hog_nose_2_joint")
    B.tube([j("hog_neck_1_joint") + Vector((0, 0, 0.03)), j("hog_neck_2_joint"), hd + Vector((0, 0.02, 0.02)), n1 + Vector((0, 0, 0.01)), n2], [0.2, 0.17, 0.12, 0.065, 0.05], "head", squash=(0.85, 1.05))
    B.blob(n2 + Vector((0, 0.02, 0.0)), 0.048, "head", size=(1.0, 0.45, 0.9))   # the snout disc
    jaw = [j("hog_jaw_1_joint"), j("hog_jaw_2_joint"), j("hog_jaw_3_joint")]
    B.tube([jaw[0] + Vector((0, 0, 0.03)), jaw[1] + Vector((0, 0, 0.02)), jaw[2] + Vector((0, 0, 0.03))], [0.08, 0.055, 0.035], "head")
    for s, side in ((-1, "left"), (1, "right")):
        sc, sc1, fl, fa, fh = (j(f"hog_{side}_{n}_joint") for n in ("scapula", "scapula_1", "front_leg", "front_ankle", "front_hoof"))
        B.blob(sc1 + Vector((-s * 0.02, -0.03, 0.06)), 1.0, "fl" + side[0], size=(0.08, 0.1, 0.13))
        B.tube([sc1, fl, fa, fh], [0.075, 0.05, 0.032, 0.028], "fl" + side[0])
        B.blob(fh + Vector((0, 0.012, -0.012)), 0.03, "fl" + side[0], size=(0.85, 1.2, 0.7))
        hip, bl, bl1, bh = (j(f"hog_{side}_{n}_joint") for n in ("hip", "back_leg", "back_leg_1", "back_hoof"))
        B.blob(bl + Vector((-s * 0.02, -0.02, 0.07)), 1.0, "bl" + side[0], size=(0.085, 0.12, 0.15))   # the ham
        B.tube([bl, bl1, bh], [0.07, 0.036, 0.028], "bl" + side[0])
        B.blob(bh + Vector((0, 0.012, -0.012)), 0.03, "bl" + side[0], size=(0.85, 1.2, 0.7))
    tails = [j(f"hog_tail_{k}_joint") for k in range(1, 6)]
    B.tube([tails[0] + Vector((0, 0.02, 0)), tails[2], tails[4] + Vector((0, 0, -0.05))], [0.025, 0.015, 0.012], "tail")
    body = B.to_mesh("cwe_boar")

    def ears(bm):
        for s, side in ((-1, "left"), (1, "right")):
            e1 = j(f"hog_{side}_ear_1_joint")
            base = Vector((e1.x * 0.55, e1.y - 0.01, e1.z - 0.04))
            tip = base.lerp(j(f"hog_{side}_ear_2_joint") + Vector((s * 0.005, -0.015, 0.035)), 0.65)
            leaf(bm, base, tip, 0.06, Vector((0, 1, 0.2)), thick=0.01)

    def tusks(bm):
        for s in (-1, 1):
            a = n1.lerp(n2, 0.55) + Vector((s * 0.045, 0, -0.03))
            curve_tube(bm, [a, a + Vector((s * 0.025, 0.02, 0.03)), a + Vector((s * 0.035, 0.0, 0.065))], 0.011, 0.003, seg=6)

    parts = [(part_mesh("ears", ears), None, "ear"), (part_mesh("tusks", tusks), "hog_nose_1_joint", "tusk")]
    regions = {
        "trunk": ["hog_root_joint", "hog_spine_1_joint", "hog_spine_2_joint", "hog_spine_3_joint", "hog_spine_4_joint", "hog_neck_1_joint",
                  "hog_left_scapula_joint", "hog_right_scapula_joint", "hog_left_hip_joint", "hog_right_hip_joint"],
        "head": ["hog_neck_1_joint", "hog_neck_2_joint", "hog_head_joint", "hog_nose_1_joint", "hog_nose_2_joint", "hog_jaw_1_joint", "hog_jaw_2_joint", "hog_jaw_3_joint"],
        "tail": ["hog_tail_1_joint", "hog_tail_2_joint", "hog_tail_3_joint", "hog_tail_4_joint", "hog_root_joint"],
        "fll": ["hog_left_scapula_joint", "hog_left_scapula_1_joint", "hog_left_front_leg_joint", "hog_left_front_ankle_joint", "hog_left_front_hoof_joint"],
        "flr": ["hog_right_scapula_joint", "hog_right_scapula_1_joint", "hog_right_front_leg_joint", "hog_right_front_ankle_joint", "hog_right_front_hoof_joint"],
        "bll": ["hog_left_hip_joint", "hog_left_back_leg_joint", "hog_left_back_leg_1_joint", "hog_left_back_hoof_joint", "hog_root_joint"],
        "blr": ["hog_right_hip_joint", "hog_right_back_leg_joint", "hog_right_back_leg_1_joint", "hog_right_back_hoof_joint", "hog_root_joint"],
    }
    def zone(p, n, region):
        """Grizzled dark brown (sRGB), near black on the legs, the snout and the mane; pale tusks."""
        if region == "tusk":
            return (0.90, 0.86, 0.76)
        if region == "ear":
            return (0.18, 0.15, 0.13)
        if p.z < 0.07:
            return (0.08, 0.07, 0.06)
        if region == "head" and (p - n2).length < 0.06:
            return (0.30, 0.22, 0.20)
        if region == "head" and abs(p.x) > 0.07 and (p - (hd + Vector((0, 0.1, 0.0)))).length < 0.1 and p.z > hd.z - 0.02:
            return (0.03, 0.03, 0.03) if (p - (hd + Vector((math.copysign(0.085, p.x), 0.1, 0.02)))).length < 0.018 else (0.24, 0.20, 0.17)
        if p.z > 0.8 and abs(p.x) < 0.06:
            return (0.14, 0.12, 0.10)
        if region.startswith(("fl", "bl")) and p.z < 0.32:
            return (0.16, 0.13, 0.11)
        if n.z < -0.6:
            return (0.36, 0.30, 0.25)
        return (0.30, 0.25, 0.21)

    return body, parts, regions, zone, {"rest": "hog_skeleton", "fur": 1.3, "ears": {"l": "hog_left_ear_1_joint", "r": "hog_right_ear_1_joint"}}


def wolf(rig):
    """A grey wolf on the dog rig: a deep narrow chest, a thick ruff, long legs, upright ears, a long muzzle, a bushy
    tail, the grizzled grey-brown coat with a dark saddle and a pale belly, legs and muzzle."""
    j = rig.j
    B = Body("cwe_wolf")
    for y, z, rx, ry, rz in ((-0.30, 0.65, 0.095, 0.12, 0.125), (-0.13, 0.64, 0.105, 0.15, 0.135), (0.06, 0.62, 0.115, 0.16, 0.16),
                             (0.24, 0.61, 0.125, 0.14, 0.185), (0.38, 0.62, 0.11, 0.1, 0.17)):
        B.blob((0, y, z), 1.0, "trunk", size=(rx, ry, rz))
    hd = j("Rig_Head")
    B.tube([j("Neck_01") + Vector((0, -0.02, 0.02)), j("Neck_02"), j("Neck_03"), hd + Vector((0, -0.01, -0.02))], [0.15, 0.14, 0.115, 0.085], "neck", squash=(0.9, 1.05))   # the ruff
    fwd = Vector((0, 0.95, -0.3)).normalized()
    skull = hd + Vector((0, 0.035, 0.0))
    B.blob(skull, 1.0, "head", size=(0.09, 0.085, 0.078), along=fwd)
    for s in (-1, 1):
        B.blob(skull + Vector((s * 0.045, -0.02, -0.03)), 1.0, "head", size=(0.045, 0.05, 0.05))   # the cheek ruff
    B.tube([skull + fwd * 0.05, skull + fwd * 0.11, skull + fwd * 0.16], [0.06, 0.048, 0.038], "head", squash=(0.95, 0.88))
    B.blob(skull + fwd * 0.17, 0.032, "head", size=(1.0, 0.9, 0.8))
    jaw = j("Rig_jaw")
    B.tube([jaw + Vector((0, -0.01, -0.02)), jaw + Vector((0, 0.08, -0.035)), jaw + Vector((0, 0.15, -0.04))], [0.035, 0.025, 0.016], "head")
    for s, side in ((-1, "L"), (1, "R")):
        sc, hu, ra, ca, mc, ph = (j(f"{side}_{n}") for n in ("Scapula", "humerus", "Radius", "Carpus", "Metacarpus", "Phalange"))
        B.blob(hu + Vector((-s * 0.01, -0.02, 0.04)), 1.0, "fl" + side.lower(), size=(0.05, 0.07, 0.1), along=hu - ra)
        B.tube([hu, ra, ca, mc, ph], [0.046, 0.03, 0.021, 0.02, 0.019], "fl" + side.lower())
        B.blob(ph + Vector((0, 0.008, 0.0)), 0.024, "fl" + side.lower(), size=(0.9, 1.3, 0.65))
        pa, ti, ta, mt, pb = (j(f"{side}_{n}") for n in ("Patella", "Tibia", "Tarsus", "metatarsus", "Phalange_back"))
        B.blob(pa.lerp(ti, 0.45) + Vector((-s * 0.01, -0.01, 0.01)), 1.0, "bl" + side.lower(), size=(0.06, 0.1, 0.15), along=Vector((0, 0.25, 1)))   # the thigh
        B.tube([ti, ta, mt, pb], [0.045, 0.024, 0.02, 0.019], "bl" + side.lower())
        B.blob(pb + Vector((0, 0.012, 0.0)), 0.024, "bl" + side.lower(), size=(0.9, 1.3, 0.65))
    tails = [j(n) for n in ("Tail_root", "Tail_01", "Tail_02", "Tail_03", "Tail_04")]
    B.tube(tails, [0.04, 0.055, 0.062, 0.055, 0.03], "tail")   # a bushy brush
    body = B.to_mesh("cwe_wolf")

    def ears(bm):
        for s, side in ((-1, "left"), (1, "right")):
            base = j(f"ear_{side}_01") + Vector((-s * 0.02, -0.005, -0.01))
            leaf(bm, base, base + Vector((s * 0.02, -0.01, 0.085)), 0.06, Vector((0, 1, 0.15)), thick=0.008)

    parts = [(part_mesh("ears", ears), None, "ear")]
    regions = {
        "trunk": ["Dog_root", "Spine_01", "Spine_02", "Spine_03", "Spine_04", "Chest_01", "L_Scapula", "R_Scapula", "L_Patella", "R_Patella", "Tail_root"],
        "neck": ["Chest_01", "Neck_01", "Neck_02", "Neck_03", "Rig_Head"],
        "head": ["Neck_03", "Rig_Head", "Rig_jaw"],
        "tail": ["Tail_root", "Tail_01", "Tail_02", "Tail_03", "Tail_04"],
        "fll": ["L_Scapula", "L_humerus", "L_Radius", "L_Carpus", "L_Metacarpus", "L_Phalange"],
        "flr": ["R_Scapula", "R_humerus", "R_Radius", "R_Carpus", "R_Metacarpus", "R_Phalange"],
        "bll": ["L_Patella", "L_Tibia", "L_Tarsus", "L_metatarsus", "L_Phalange_back", "Dog_root"],
        "blr": ["R_Patella", "R_Tibia", "R_Tarsus", "R_metatarsus", "R_Phalange_back", "Dog_root"],
    }

    def zone(p, n, region):
        """Grizzled grey-brown (sRGB) with a dark saddle, pale chest, belly, legs and muzzle underside."""
        if region == "ear":
            return (0.42, 0.36, 0.30)
        if p.z < 0.035:
            return (0.10, 0.09, 0.08)
        if region == "head" and (p - (skull + fwd * 0.17)).length < 0.03 and p.z > skull.z - 0.08:
            return (0.05, 0.05, 0.05)
        eye = skull + fwd * 0.045 + Vector((math.copysign(0.05, p.x), 0, 0.014))
        if region == "head" and (p - eye).length < 0.014:
            return (0.30, 0.24, 0.08)
        if region == "tail" and (p - tails[4]).length < 0.06:
            return (0.12, 0.11, 0.10)
        if region == "head" and n.z < -0.3 or n.z < -0.55 and region in ("trunk", "neck"):
            return (0.76, 0.72, 0.64)
        if region.startswith(("fl", "bl")):
            return (0.66, 0.60, 0.50) if p.z < 0.3 else (0.55, 0.50, 0.42)
        if p.z > 0.68 and region in ("trunk", "neck", "tail") and n.z > 0.25:
            return (0.26, 0.24, 0.21)   # the dark saddle
        return (0.50, 0.46, 0.40)

    return body, parts, regions, zone, {"rest": "dog_skeleton", "fur": 1.6, "ears": {"l": "ear_left_01", "r": "ear_right_01"}}


SPECIES = {"deer": (deer, "horse_skeleton"), "boar": (boar, "hog_skeleton"), "wolf": (wolf, "dog_skeleton")}


# ------------------------------------------------------------------------------------------------------- skinning
def segments(rig, names):
    """Each bone's anatomical segment: its joint to its child joint in the chain (the child nearest its own line), a
    short stub for a leaf."""
    segs = []
    for n in names:
        a = rig.j(n)
        kids = [c for c in rig.children(n) if (rig.j(c) - a).length > 0.01]
        if kids:
            b = min((rig.j(c) for c in kids), key=lambda q: (q - a).length)
        else:
            par = rig.by_i.get(rig.by[n]["parent"])
            d = (a - Vector(par["entity"]["o"])) if par else Vector((0, 0, -1))
            b = a + d.normalized() * 0.06
        segs.append((n, a, b))
    return segs


def skin(body, rig, regions, region_of, rigid, bmap):
    """Region-limited weights (module docstring, 3)."""
    groups = {}

    def group(name):
        g = groups.get(name)
        if g is None:
            g = groups[name] = body.vertex_groups.new(name=bmap[name])
        return g

    segs = {r: segments(rig, names) for r, names in regions.items()}
    for v in body.data.vertices:
        p = v.co
        reg = region_of[v.index]
        if reg in rigid:
            group(rigid[reg]).add([v.index], 1.0, "REPLACE")
            continue
        ds = []
        for n, a, b in segs.get(reg, segs["trunk"]):
            ab = b - a
            t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
            ds.append(((p - (a + ab * t)).length, n))
        ds.sort()
        ws = [(1.0 / (d ** 4 + 1e-7), n) for d, n in ds[:3]]
        tot = sum(w for w, _ in ws)
        for w, n in ws:
            if w / tot > 0.04:
                group(n).add([v.index], w / tot, "ADD")
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="WEIGHT_PAINT")
    bpy.ops.object.vertex_group_smooth(group_select_mode="ALL", factor=0.5, repeat=2)
    bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
    bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
    bpy.ops.object.mode_set(mode="OBJECT")
    return sum(1 for v in body.data.vertices if not v.groups)


# ------------------------------------------------------------------------------------------------------ the coat
def coat(body, name, zone, region_of, fur_scale):
    """Coat colours per vertex (zone rules), then a baked diffuse map with fur noise and a baked normal map of fur
    strands, on smart-projected UVs. Returns the export material."""
    me = body.data
    col = me.color_attributes.new("zone", "FLOAT_COLOR", "POINT")
    lin = lambda c: ((c / 12.92) if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)   # (the zone colours are sRGB)
    for v in me.vertices:
        c = zone(v.co, v.normal, region_of[v.index])
        col.data[v.index].color = (lin(c[0]), lin(c[1]), lin(c[2]), 1.0)
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.006)
    bpy.ops.object.mode_set(mode="OBJECT")
    # the bake material: the zone colour, varied by two noises (flecks and patches), and a strand bump
    bake = bpy.data.materials.new(name + "_bake")
    bake.use_nodes = True
    nt = bake.node_tree
    nodes, links = nt.nodes, nt.links
    bsdf = nodes["Principled BSDF"]
    attr = nodes.new("ShaderNodeAttribute")
    attr.attribute_name = "zone"
    coord = nodes.new("ShaderNodeTexCoord")
    mapping = nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (140 * fur_scale, 35 * fur_scale, 140 * fur_scale)   # strands run along the body
    links.new(coord.outputs["Object"], mapping.inputs["Vector"])
    strands = nodes.new("ShaderNodeTexNoise")
    strands.inputs["Detail"].default_value = 6
    links.new(mapping.outputs["Vector"], strands.inputs["Vector"])
    patches = nodes.new("ShaderNodeTexNoise")
    patches.inputs["Scale"].default_value = 9
    patches.inputs["Detail"].default_value = 3
    links.new(coord.outputs["Object"], patches.inputs["Vector"])
    vary = nodes.new("ShaderNodeMath")
    vary.operation = "MULTIPLY_ADD"
    links.new(strands.outputs["Fac"], vary.inputs[0])
    vary.inputs[1].default_value = 0.5
    vary.inputs[2].default_value = 0.63
    vary2 = nodes.new("ShaderNodeMath")
    vary2.operation = "MULTIPLY_ADD"
    links.new(patches.outputs["Fac"], vary2.inputs[0])
    vary2.inputs[1].default_value = 0.25
    links.new(vary.outputs[0], vary2.inputs[2])
    mul = nodes.new("ShaderNodeMix")
    mul.data_type = "RGBA"
    mul.blend_type = "MULTIPLY"
    mul.inputs["Factor"].default_value = 1.0
    links.new(attr.outputs["Color"], mul.inputs["A"])
    comb = nodes.new("ShaderNodeCombineColor")
    for k in ("Red", "Green", "Blue"):
        links.new(vary2.outputs[0], comb.inputs[k])
    links.new(comb.outputs["Color"], mul.inputs["B"])
    links.new(mul.outputs["Result"], bsdf.inputs["Base Color"])
    bump = nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.45
    bump.inputs["Distance"].default_value = 0.004
    links.new(strands.outputs["Fac"], bump.inputs["Height"])
    links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    me.materials.clear()
    me.materials.append(bake)
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.device = "CPU"
    sc.cycles.samples = 4
    sc.render.bake.margin = 6
    imgs = {}
    for kind, typ in (("d", "DIFFUSE"), ("n", "NORMAL")):
        img = bpy.data.images.new(f"{name}_{kind}", 1024, 1024, alpha=False, float_buffer=False)
        if kind == "n":
            img.colorspace_settings.name = "Non-Color"
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = img
        nodes.active = tex
        if typ == "DIFFUSE":
            bpy.ops.object.bake(type="DIFFUSE", pass_filter={"COLOR"}, use_clear=True)
        else:
            bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT", use_clear=True)
        nodes.remove(tex)
        imgs[kind] = img
    # the export material: the two maps
    mat = bpy.data.materials.new(name + "_mat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 0.92
    td = nt.nodes.new("ShaderNodeTexImage")
    td.image = imgs["d"]
    nt.links.new(td.outputs["Color"], bsdf.inputs["Base Color"])
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = imgs["n"]
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    me.materials.clear()
    me.materials.append(mat)
    me.color_attributes.remove(me.color_attributes["zone"])
    return mat, imgs


# -------------------------------------------------------------------------------------------------------- previews
def preview(arm, body, path, posed=False):
    sc = bpy.context.scene
    for o in list(sc.objects):
        if o.name.startswith("pv_"):
            bpy.data.objects.remove(o)
    if posed:
        # weights under a pose: legs folded and stretched, the neck lowered as if grazing, the tail lifted
        for pb in arm.pose.bones:
            n = pb.name.lower()
            ang = 0.0
            if re.search(r"(lleg2|rleg2|humerus|scapula_1)", n):
                ang = 0.45
            elif re.search(r"(lleg3|rleg3|radius|front_leg_joint)", n):
                ang = -0.8
            elif re.search(r"(tibia|back_leg_joint)", n):
                ang = 0.6
            elif re.search(r"(largecannon|tarsus|back_leg_1)", n):
                ang = -0.7
            elif re.search(r"(neck1|neck_01|neck_1_joint)", n):
                ang = 0.5
            elif re.search(r"(tail1|tail_root|tail_1_joint)", n):
                ang = -0.4
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (ang, 0, 0)
    else:
        for pb in arm.pose.bones:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0, 0, 0)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(deps)
    pts = [ev.matrix_world @ v.co for v in ev.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    ctr = (lo + hi) / 2
    size = max(hi - lo)
    bpy.ops.mesh.primitive_plane_add(size=size * 8, location=(ctr.x, ctr.y, lo.z))
    g = bpy.context.active_object
    g.name = "pv_ground"
    gm = bpy.data.materials.new("pv_ground")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.25, 0.28, 0.18, 1)
    g.data.materials.append(gm)
    if not any(o.type == "LIGHT" for o in sc.objects):
        sun = bpy.data.objects.new("pv_sun", bpy.data.lights.new("sun", "SUN"))
        sun.data.energy = 3.5
        sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(140))
        sc.collection.objects.link(sun)
    world = bpy.data.worlds.new("pv") if sc.world is None else sc.world
    sc.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.55, 0.62, 0.72, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.8
    cam = bpy.data.objects.new("pv_cam", bpy.data.cameras.new("cam"))
    cam.data.lens = 50
    cam.data.clip_start = 0.05
    sc.collection.objects.link(cam)
    sc.camera = cam
    view = Vector((-0.85, 0.75, 0.42)).normalized()   # front-left, a little above (the animal faces +y)
    cam.location = ctr + view * size * 1.75
    cam.rotation_euler = (ctr - cam.location).to_track_quat("-Z", "Y").to_euler()
    sc.render.engine = "CYCLES"
    sc.cycles.samples = 48
    sc.render.resolution_x, sc.render.resolution_y = 1200, 800
    sc.render.image_settings.file_format = "JPEG"
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.exposure = -0.6
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("PREVIEW", path)


# ------------------------------------------------------------------------------------------------------------- main
def build(kind):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    make, skeleton = SPECIES[kind]
    rig = Rig(skeleton)
    name = f"cwe_{kind}"
    arm = import_horse() if skeleton == "horse_skeleton" else build_armature(rig, skeleton)
    bmap = bone_map(arm)
    if skeleton == "horse_skeleton":
        # TaleWorlds' file and the compiled rig differ by up to 9 cm at a joint: the body is modelled on the file's
        # bones, the ones it is bound to (as the native horse meshes are)
        inv = P.inverted()
        rig.joints = {n: inv @ arm.data.bones[b].head_local for n, b in bmap.items()}
    body, parts, regions, zone, info = make(rig)   # (engine space, at the world origin)
    decimate(body, TRIS)
    region_of = assign_regions(body)
    # rigid parts: joined once the body's regions are known; their vertices take the part's region and bone
    rigid = {}
    head = regions["head"][0] if regions["head"][0] in bmap else regions["head"][1]
    n0 = len(body.data.vertices)
    for ob, bone, region in parts:
        cnt = len(ob.data.vertices)
        bpy.ops.object.select_all(action="DESELECT")
        ob.select_set(True)
        body.select_set(True)
        bpy.context.view_layer.objects.active = body
        bpy.ops.object.join()
        if bone:
            for k in range(n0, n0 + cnt):
                region_of[k] = region
            rigid[region] = bone
        else:
            # ears on their own bones where the rig has them, left and right
            ears = info.get("ears", {})
            for k in range(n0, n0 + cnt):
                region_of[k] = f"{region}_{'l' if body.data.vertices[k].co.x < 0 else 'r'}"
            rigid[f"{region}_l"] = ears.get("l", head)
            rigid[f"{region}_r"] = ears.get("r", head)
        n0 += cnt
    unweighted = skin(body, rig, regions, region_of, rigid, bmap)
    mat, imgs = coat(body, name, lambda p, n, r: zone(p, n, "ear" if r.startswith("ear") else r), region_of, info["fur"])
    # into armature space, under the armature (the TaleWorlds file's transform)
    body.data.transform(P.to_4x4())
    body.parent = arm
    body.matrix_parent_inverse = Matrix.Identity(4)
    body.matrix_basis = Matrix.Identity(4)
    mod = body.modifiers.new("arm", "ARMATURE")
    mod.object = arm
    body.name = name
    body.data.name = name
    tris = sum(len(p.vertices) - 2 for p in body.data.polygons)
    out = os.path.join(OUT, name)
    os.makedirs(out, exist_ok=True)
    for k, img in imgs.items():
        img.filepath_raw = os.path.join(out, f"{name}_{k}.png")
        img.file_format = "PNG"
        img.save()
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = arm
    # The file the editor imports right (found on 2026-10-25 with a test box in the Modding Kit's Model Viewer): Z up, in
    # metres, its root without a turn or a scale, so the bones' rest frames and the body are in engine model space;
    # imported with "Convert to unit: m" and "Convert to Z-up" off, meshes only. The shipped horse file's convention
    # (centimetres, Y up, the root at 0.01 turned +90 degrees about X) came in ten times too big and pitched 90 degrees.
    arm.matrix_world = P.inverted().to_4x4()
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    fbx = os.path.join(out, f"{name}.fbx")
    bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"ARMATURE", "MESH"}, add_leaf_bones=False,
                             bake_anim=False, primary_bone_axis="Y", secondary_bone_axis="X", armature_nodetype="NULL",
                             mesh_smooth_type="FACE", path_mode="STRIP", use_armature_deform_only=False,
                             axis_forward="Y", axis_up="Z", apply_scale_options="FBX_SCALE_ALL")
    # previews: the armature is in engine space now, upright at full size
    arm.matrix_world = Matrix.Identity(4)
    os.makedirs(PREV, exist_ok=True)
    preview(arm, body, os.path.join(PREV, f"{name}.jpg"))
    preview(arm, body, os.path.join(PREV, f"{name}_posed.jpg"), posed=True)
    groups = sorted({g.name for g in body.vertex_groups})
    print(f"ANIMAL {name} on {skeleton}: {tris} triangles, {len(groups)} bone groups, unweighted {unweighted}, -> {fbx}")
    return {"name": name, "skeleton": skeleton, "triangles": tris, "groups": groups, "unweighted": unweighted}


def assign_regions(body):
    """The region of the metaball element each vertex lies deepest in (its distance in the element's own frame over
    the element's half-extents)."""
    out = {}
    els = [(c, q.inverted(), ext, reg) for c, q, ext, reg in _ELEMENTS[-1]]
    for v in body.data.vertices:
        p = v.co
        best, bd = "trunk", 1e9
        for c, qi, ext, reg in els:
            l = qi @ (p - c)
            d = Vector((l.x / ext.x, l.y / ext.y, l.z / ext.z)).length
            if d < bd:
                bd, best = d, reg
        out[v.index] = best
    return out


if __name__ == "__main__":
    report = [build(k) for k in WANT]
    with open(os.path.join(PREV, "animals.json"), "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
