"""Shared building blocks for the new assets' production models (tools/design/NEW_ASSETS.md), Blender 4.4 headless.

An asset is built from primitives, each tagged with:
- a material key (mapped onto a native material by name: the game textures it; the beauty render uses a procedural
  stand-in, since native textures live in the game's tpac packages);
- the detail levels it is in: lod=k means LOD0..k (lod=0: LOD0 only, lod=3: every LOD), lod=(a, b) means LODa..b
  (a simpler stand-in for coarser levels, e.g. a deck slab at (2, 3) for planks at 1). LODs are authored, not
  decimated: small parts drop out level by level.

Outputs (Asset.write):
- <out>/<name>.fbx: one object per LOD and material (<name>_lod<k>_<key>), the collision hull (<name>_collision),
  anchors as empties (<name>_<anchor>), metres, Z up: the Modding Kit editor's import route (AssetSources);
- <out>/<name>.json: the runtime asset, schema v1 of tools/design/NEW_ASSETS_PIPELINE.md (name, parts [LOD0],
  collision, footprint, height), plus lods [{dist, parts}] (LOD1-3, swapped in beyond `dist` m) and anchors
  [{name, x, y, z, yaw}] (both agreed with the pipeline's runtime, CustomAssets.cs);
- <out>/<name>_beauty.png and <name>_lods.png: renders.
"""
import json
import math
import os

import bmesh
import bpy
from mathutils import Matrix, Vector

# key: (native material, fallbacks, metres per texture repeat, preview colour, preview kind)
MATERIALS = {
    "stone": ("stone_wall_2a_noparallax", ["stone_wall_2a", "natural_stone_wall_noparallax", "empire_wall_b"], 3.0, (0.46, 0.43, 0.39), "stone"),
    "stone_dressed": ("stone_wall_new_b", ["stone_wall_new_a", "stone_wall_2a_noparallax"], 3.0, (0.55, 0.51, 0.45), "ashlar"),
    "plank": ("plank_b2", ["plank_b", "planks_3", "interior_wood_a"], 1.5, (0.40, 0.29, 0.19), "plank"),
    "beam": ("interior_wood_a", ["plank_c", "plank_b2"], 2.0, (0.24, 0.16, 0.10), "wood"),
    "log": ("plank_c_trunk", ["bark_pine_no_anim", "plank_c"], 2.0, (0.33, 0.24, 0.16), "log"),
    "plaster": ("stucco_9", ["stucco_7", "loam_wall", "empire_wall_a"], 3.0, (0.66, 0.59, 0.47), "plaster"),
    "thatch": ("thatched_roof_b", ["straw_a", "straw_b"], 3.0, (0.55, 0.45, 0.26), "thatch"),
    "tile": ("roman_roof", ["roman_brick", "thatched_roof_b"], 2.0, (0.55, 0.27, 0.17), "tile"),
    "iron": ("crude_iron", ["metal", "siege_metal"], 1.0, (0.16, 0.16, 0.17), "metal"),
    "rope": ("ship_ropes_a", ["plank_stake_a_rope_pile", "bd_fabric_a"], 1.0, (0.55, 0.46, 0.32), "wood"),
    "cloth": ("bd_fabric_a", ["bd_fabric_b", "awning_cloth_a"], 1.0, (0.50, 0.12, 0.10), "plaster"),
    "earth": ("ground_soil_b", ["ground_earth", "dirt_a"], 4.0, (0.30, 0.25, 0.18), "earth"),
    # culture sets (all in the native meshdump, tools/assets/native_materials.tsv on claude/assets-pipeline)
    "empire_wall": ("empire_wall_a", ["empire_wall_b", "stucco_9"], 3.0, (0.70, 0.64, 0.53), "plaster"),
    "brick": ("empire_wall_brick", ["roman_brick", "stone_wall_new_b"], 2.0, (0.52, 0.31, 0.21), "ashlar"),
    "slate": ("roof_normal", ["roman_roof", "thatched_roof_b"], 2.0, (0.30, 0.31, 0.33), "tile"),
    "sturgia_wood": ("sturgia_wall_a", ["planks_nord_a", "plank_b2"], 2.0, (0.34, 0.26, 0.19), "plank"),
    "log_wall": ("nord_log_wall_lvl2_mat_noparallax", ["nord_log_wall_lvl2_mat", "plank_c_trunk"], 2.0, (0.35, 0.26, 0.17), "log"),
    "nord_roof": ("roof_wood_nord_a", ["planks_nord_a", "plank_b2"], 2.0, (0.28, 0.22, 0.17), "plank"),
    "nord_wood": ("wood_nord_detail_a", ["planks_nord_a", "interior_wood_a"], 2.0, (0.30, 0.22, 0.15), "wood"),
    "thatch_heavy": ("thatched_roof", ["thatched_roof_b", "straw_a"], 3.0, (0.50, 0.42, 0.25), "thatch"),
    "wattle": ("battania_walls_inside", ["loam_wall", "stucco_9"], 3.0, (0.52, 0.44, 0.33), "plaster"),
    "fieldstone": ("natural_stone_wall_noparallax", ["natural_stone_wall", "stone_wall_2a_noparallax"], 3.0, (0.44, 0.43, 0.40), "stone"),
    "felt": ("khuzait_tent_a", ["tent_vlandia_a", "tents_pict_a"], 3.0, (0.80, 0.74, 0.62), "plaster"),
    "mudbrick": ("khuzait_brick_a", ["adobe_stone_wall", "adobe_wall_4"], 2.0, (0.62, 0.50, 0.37), "ashlar"),
    "adobe": ("adobe_wall_white", ["adobe_wall_4", "stucco_9"], 3.0, (0.84, 0.79, 0.69), "plaster"),
    "tent_cloth": ("tent_vlandia_a", ["vlandia_tent_cloth", "tents_pict_a"], 3.0, (0.80, 0.74, 0.60), "plaster"),
    "tent_pict": ("tents_pict_a", ["tent_vlandia_a"], 3.0, (0.52, 0.43, 0.31), "plaster"),
    "awning": ("awning_cloth_a", ["vlandia_tent_cloth_2sided", "tent_vlandia_a"], 2.0, (0.66, 0.30, 0.20), "plaster"),
    "carpet": ("khuzait_carpets", ["sturgian_carpets", "carpets_new_a"], 1.5, (0.55, 0.18, 0.12), "plaster"),
    "fence_wood": ("fence_old_b", ["plank_b2"], 1.5, (0.38, 0.30, 0.22), "plank"),
    "sign": ("shop_sign", ["signs", "plank_b2"], 1.0, (0.42, 0.30, 0.18), "plank"),
    "ship_rope": ("ship_ropes_a", ["plank_stake_a_rope_pile", "bd_fabric_a"], 1.0, (0.55, 0.46, 0.32), "wood"),
    "water": ("water_plane_dirty", ["water_plane_pool_a"], 4.0, (0.16, 0.25, 0.27), "metal"),
    "moss": ("moss_b_mat", ["moss_wall_a"], 2.0, (0.25, 0.30, 0.15), "earth"),
    "rock": ("rock_1_plain", ["rock_1", "natural_stone_wall"], 3.0, (0.47, 0.46, 0.43), "stone"),
    # (the faith set, catalogue_d.py) lead sheet for Byzantine domes; native's only lead is a ship's hull plating
    "lead": ("hull_plate_lead", ["roof_normal", "roman_roof"], 2.0, (0.45, 0.47, 0.50), "metal"),
}


# The palette materials (and fallbacks) that Native's own packages name (native_editor_materials.txt, from a scan of
# Modules/Native/AssetPackages): the editor loads Native and the import module only, so a NavalDLC material
# (hull_plate_lead, the Nord log woods, ship ropes) would come in unbound. Absent the file, every key keeps its first.
_NATIVE_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "native_editor_materials.txt")
NATIVE_MATERIALS = set(l.strip() for l in open(_NATIVE_PATH, encoding="utf-8") if l.strip() and not l.startswith("#")) if os.path.exists(_NATIVE_PATH) else None


def editor_material(key):
    """The material a key gets in the editor FBX: its first of [material] + fallbacks that Native has."""
    mat, fallbacks = MATERIALS[key][0], MATERIALS[key][1]
    if NATIVE_MATERIALS is None:
        return mat
    return next((m for m in [mat] + list(fallbacks) if m in NATIVE_MATERIALS), mat)


def _uv(p, n, tile):
    ax = max(range(3), key=lambda k: abs(n[k]))
    if ax == 2:
        return (p[0] / tile, p[1] / tile)
    if ax == 0:
        return (p[1] / tile, p[2] / tile)
    return (p[0] / tile, p[2] / tile)


class Asset:
    LOD_DIST = (40.0, 120.0, 400.0)   # metres from which LOD1, LOD2, LOD3 are shown

    def __init__(self, name, height):
        self.name = name
        self.height = height
        self.geo = {}            # (lod_max, key) -> bmesh
        self.collision = bmesh.new()
        self.anchors = []        # (name, origin, yaw)
        self.footprint = []
        self.moving = []         # [{asset, anchor, axis, rpm}]: assets CustomAssets hangs on an anchor and turns (sails)

    # ---- geometry -----------------------------------------------------------------------------------------------

    def _bm(self, key, lod):
        k = (lod if isinstance(lod, tuple) else (0, lod), key)
        if k not in self.geo:
            self.geo[k] = bmesh.new()
        return self.geo[k]

    def box(self, key, sx, sy, sz, at=(0, 0, 0), rz=0.0, rx=0.0, ry=0.0, lod=3, bevel=0.0):
        """A box sx x sy x sz, its base centre at `at`, turned rz about z (then rx, ry), with an optional bevel."""
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        if bevel > 0:
            bmesh.ops.bevel(bm, geom=bm.verts[:] + bm.edges[:], offset=bevel / max(min(sx, sy, sz), 1e-3), segments=1, affect="EDGES")
        m = Matrix.Translation(Vector(at) + Vector((0, 0, sz / 2))) @ Matrix.Rotation(rz, 4, "Z") @ Matrix.Rotation(ry, 4, "Y") @ \
            Matrix.Rotation(rx, 4, "X") @ Matrix.Diagonal((sx, sy, sz, 1))
        self._merge(bm, key, lod, m)

    def beam(self, key, p0, p1, t=0.2, t2=None, lod=3, roll=0.0):
        """A square beam t x t2 from p0 to p1 (centreline)."""
        a, b = Vector(p0), Vector(p1)
        d = b - a
        L = d.length
        if L < 1e-4:
            return
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        q = Vector((0, 0, 1)).rotation_difference(d.normalized())
        m = Matrix.Translation((a + b) / 2) @ q.to_matrix().to_4x4() @ Matrix.Rotation(roll, 4, "Z") @ Matrix.Diagonal((t, t2 or t, L, 1))
        self._merge(bm, key, lod, m)

    def cyl(self, key, r, h, at=(0, 0, 0), axis=(0, 0, 1), verts=12, lod=3, r2=None):
        """A cylinder (a cone with r2) of radius r, length h, from `at` along `axis`."""
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=True, segments=verts, radius1=r, radius2=r if r2 is None else r2, depth=h)
        ax = Vector(axis).normalized()
        q = Vector((0, 0, 1)).rotation_difference(ax)
        m = Matrix.Translation(Vector(at) + ax * (h / 2)) @ q.to_matrix().to_4x4()
        self._merge(bm, key, lod, m)

    def prism_roof(self, key, length, width, rise, at=(0, 0, 0), rz=0.0, over=0.4, thick=0.18, lod=3, hip=0.0, ends=True):
        """A gable roof (hip=0) or hipped roof (hip = how far the hips run in at each end): ridge along local x."""
        hx, hy = length / 2 + over, width / 2 + over
        r = hx - hip
        top = [(-r, 0, rise), (r, 0, rise)]
        bot = [(-hx, -hy, 0), (hx, -hy, 0), (hx, hy, 0), (-hx, hy, 0)]
        bm = bmesh.new()
        V = [bm.verts.new(v) for v in bot + top]
        # outer skin
        faces = [(V[0], V[1], V[5], V[4]), (V[2], V[3], V[4], V[5])]
        if ends or hip > 0:
            faces += [(V[1], V[2], V[5]), (V[3], V[0], V[4])]
        for f in faces:
            bm.faces.new(f)
        # thickness: a second, lower skin
        bm.normal_update()   # (solidify offsets along the face normals: without this it adds no thickness)
        bmesh.ops.solidify(bm, geom=bm.faces[:], thickness=thick)
        m = Matrix.Translation(Vector(at)) @ Matrix.Rotation(rz, 4, "Z")
        self._merge(bm, key, lod, m)

    def gable_end(self, key, width, rise, thick, at=(0, 0, 0), rz=0.0, lod=3):
        """The triangular wall under a gable, `width` wide at its base (local y), `rise` tall, in the plane x = 0."""
        bm = bmesh.new()
        hy, hx = width / 2, thick / 2
        V = [bm.verts.new(v) for v in ((-hx, -hy, 0), (-hx, hy, 0), (-hx, 0, rise), (hx, -hy, 0), (hx, hy, 0), (hx, 0, rise))]
        for f in ((0, 1, 2), (3, 5, 4), (0, 3, 4, 1), (1, 4, 5, 2), (2, 5, 3, 0)):
            bm.faces.new([V[i] for i in f])
        self._merge(bm, key, lod, Matrix.Translation(Vector(at)) @ Matrix.Rotation(rz, 4, "Z"))

    def dome(self, key, r, at=(0, 0, 0), rz_scale=1.0, segments=16, lod=3):
        """A half sphere of radius r (its height r * rz_scale) standing on `at`."""
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=segments, v_segments=max(6, segments // 2), radius=r)
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -1e-4], context="VERTS")
        bmesh.ops.transform(bm, matrix=Matrix.Diagonal((1, 1, rz_scale, 1)), verts=bm.verts)
        self._merge(bm, key, lod, Matrix.Translation(Vector(at)))

    def cone(self, key, r, rise, at=(0, 0, 0), r_top=0.0, segments=16, lod=3):
        """A cone (or a frustum, r_top) from `at` up: round roofs, yurts' crowns, cairns, mounds."""
        self.cyl(key, r, rise, at=at, verts=segments, lod=lod, r2=r_top)

    def ring_posts(self, key, r, n, h, t=0.18, at=(0, 0, 0), lod=3):
        """n posts on a circle (a yurt's lattice line, a round fence)."""
        for k in range(n):
            a = 2 * math.pi * k / n
            x, y = at[0] + r * math.cos(a), at[1] + r * math.sin(a)
            self.beam(key, (x, y, at[2]), (x, y, at[2] + h), t=t, lod=lod)

    def pyramid_roof(self, key, side, rise, at=(0, 0, 0), over=0.4, thick=0.18, lod=3):
        s = side / 2 + over
        bm = bmesh.new()
        V = [bm.verts.new(v) for v in ((-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0), (0, 0, rise))]
        for a, b in ((0, 1), (1, 2), (2, 3), (3, 0)):
            bm.faces.new((V[a], V[b], V[4]))
        bm.normal_update()
        bmesh.ops.solidify(bm, geom=bm.faces[:], thickness=thick)
        self._merge(bm, key, lod, Matrix.Translation(Vector(at)))

    def wall_with_openings(self, key, length, height, thick, openings, at=(0, 0, 0), rz=0.0, lod=3, reveal_key=None):
        """A straight wall along local x (centred), its base at `at`, with rectangular openings
        [(x_centre, width, sill, head)]: built as the solid pieces between the openings (no booleans)."""
        cuts = sorted(openings, key=lambda o: o[0])
        x = -length / 2
        segs = []
        for (cx, w, sill, head) in cuts:
            x0, x1 = cx - w / 2, cx + w / 2
            if x0 > x:
                segs.append((x, x0, 0, height))
            if sill > 0:
                segs.append((x0, x1, 0, sill))
            if head < height:
                segs.append((x0, x1, head, height))
            x = x1
        if x < length / 2:
            segs.append((x, length / 2, 0, height))
        R = Matrix.Translation(Vector(at)) @ Matrix.Rotation(rz, 4, "Z")
        for (a, b, z0, z1) in segs:
            c = R @ Vector(((a + b) / 2, 0, z0))
            self.box(key, b - a, thick, z1 - z0, at=tuple(c), rz=rz, lod=lod)
        # timber lintels and sills over the openings, flush with the outer face
        for (cx, w, sill, head) in cuts:
            if reveal_key:
                c = R @ Vector((cx, -thick / 2 + 0.06, head))
                self.box(reveal_key, w + 0.3, 0.14, 0.2, at=tuple(c), rz=rz, lod=1)

    def _merge(self, bm, key, lod, m):
        bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
        tmp = bpy.data.meshes.new("tmp")
        bm.to_mesh(tmp)
        bm.free()
        target = self._bm(key, lod)
        target.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)

    def hull_box(self, sx, sy, sz, at=(0, 0, 0), rz=0.0):
        """A collision box (the hull is boxes only: cheap and convex)."""
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        m = Matrix.Translation(Vector(at) + Vector((0, 0, sz / 2))) @ Matrix.Rotation(rz, 4, "Z") @ Matrix.Diagonal((sx, sy, sz, 1))
        bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
        tmp = bpy.data.meshes.new("tmp")
        bm.to_mesh(tmp)
        bm.free()
        self.collision.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)

    def transform(self, m, yaw=0.0):
        """Move the whole asset (every part, the hull, anchors, footprint) by the matrix m (yaw: m's turn about z, added to
        the anchors' yaws): for conventions a placer needs, e.g. the ferry's origin at its landing with the water at -y."""
        for bm in self.geo.values():
            bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
        bmesh.ops.transform(self.collision, matrix=m, verts=self.collision.verts)
        self.anchors = [(n, tuple(m @ Vector(at)), y + yaw) for (n, at, y) in self.anchors]
        self.footprint = [[round((m @ Vector((x, y, 0)))[0], 3), round((m @ Vector((x, y, 0)))[1], 3)] for x, y in self.footprint]

    def anchor(self, name, at, yaw=0.0):
        self.anchors.append((name, tuple(at), yaw))

    # ---- output -------------------------------------------------------------------------------------------------

    def lod_meshes(self, lod):
        """material key -> bmesh for one LOD (every part whose lod_max >= lod)."""
        out = {}
        for ((lmin, lmax), key), bm in self.geo.items():
            if not lmin <= lod <= lmax:
                continue
            tmp = bpy.data.meshes.new("t")
            bm.to_mesh(tmp)
            out.setdefault(key, bmesh.new()).from_mesh(tmp)
            bpy.data.meshes.remove(tmp)
        return out

    def _part(self, key, bm):
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.normal_update()
        mat, fallbacks, tile = MATERIALS[key][:3]
        part = {"material": mat, "fallbacks": fallbacks, "v": [], "n": [], "uv": [], "i": []}
        for f in bm.faces:
            for l in f.loops:
                p = l.vert.co
                part["i"].append(len(part["v"]) // 3)
                part["v"].extend(round(c, 4) for c in p)
                part["n"].extend(round(c, 4) for c in f.normal)
                part["uv"].extend(round(c, 4) for c in _uv(p, f.normal, tile))
        return part, len(bm.faces)

    def write(self, out_dir, render=True, beauty_cam=None):
        os.makedirs(out_dir, exist_ok=True)
        bpy.ops.wm.read_factory_settings(use_empty=True)
        lods, counts = [], []
        for lod in range(4):
            parts, tris = [], 0
            for key, bm in sorted(self.lod_meshes(lod).items()):
                p, n = self._part(key, bm.copy())
                parts.append(p)
                tris += n
                self._object(f"{self.name}_lod{lod}_{key}", bm, key, hide=lod > 0)
            lods.append(parts)
            counts.append(tris)
        # the collision hull
        cm = bmesh.new()
        tmp = bpy.data.meshes.new("c")
        self.collision.to_mesh(tmp)
        cm.from_mesh(tmp)
        bmesh.ops.triangulate(cm, faces=cm.faces[:])
        cv, ci = [], []
        for f in cm.faces:
            for l in f.loops:
                ci.append(len(cv) // 3)
                cv.extend(round(c, 4) for c in l.vert.co)
        col = bpy.data.objects.new(f"{self.name}_collision", tmp)
        bpy.context.scene.collection.objects.link(col)
        col.hide_render = True
        col.display_type = "WIRE"
        for (aname, at, yaw) in self.anchors:
            e = bpy.data.objects.new(f"{self.name}_{aname}", None)
            e.empty_display_type = "ARROWS"
            e.location = at
            e.rotation_euler = (0, 0, yaw)
            bpy.context.scene.collection.objects.link(e)
        asset = {
            "name": self.name, "height": self.height, "footprint": self.footprint,
            "parts": lods[0], "lods": [{"dist": d, "parts": p} for d, p in zip(self.LOD_DIST, lods[1:])], "lod_triangles": counts,
            "collision": {"v": cv, "i": ci},
            "anchors": [{"name": a, "x": round(at[0], 3), "y": round(at[1], 3), "z": round(at[2], 3), "yaw": round(y, 4)} for a, at, y in self.anchors],
        }
        if self.moving:
            asset["moving"] = self.moving
        with open(os.path.join(out_dir, self.name + ".json"), "w", encoding="utf-8") as fh:
            json.dump(asset, fh, separators=(",", ":"))
        bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, self.name + ".fbx"), apply_scale_options="FBX_SCALE_UNITS",
                                 axis_forward="Y", axis_up="Z", bake_space_transform=True, mesh_smooth_type="FACE",
                                 use_mesh_modifiers=False, use_selection=False)
        print(f"ASSET {self.name}: LOD triangles {counts}, collision {len(ci) // 3} triangles, {len(self.anchors)} anchors")
        if render:
            import render as R
            R.beauty(self, out_dir, cam=beauty_cam)
            R.lod_strip(self, out_dir, counts)
        return counts

    def write_editor_fbx(self, path):
        """The FBX for the Modding Kit editor's import, in native's naming (read from Native's archhitecture_shared.tpac):
        the mesh <name> with its LODs <name>.lod1-3, one object per LOD carrying every material (the editor splits the
        sub-meshes by material), and the physics body bo_<name> from the collision hull (import with "Import physics
        shapes"). Materials are named as the native ones, so the editor binds them (editor_material: the first of a key's
        chain that Native has, since the editor loads Native alone); a white vertex colour layer, since
        native's shaders weather by vertex colour. Engine space, as tools/assets/editor/testbox.py proved: Z up, metres,
        no object transform; import with unit m and Convert to Z-up off. Anchors are not exported (they are the
        runtime's)."""
        bpy.ops.wm.read_factory_settings(use_empty=True)
        sc = bpy.context.scene
        for lod in range(4):
            obs = [self._object(f"{self.name}_tmp{lod}_{key}", bm, key, mat_name=editor_material(key)) for key, bm in sorted(self.lod_meshes(lod).items())]
            if not obs:
                continue
            bpy.ops.object.select_all(action="DESELECT")
            for ob in obs:
                ob.select_set(True)
            bpy.context.view_layer.objects.active = obs[0]
            if len(obs) > 1:
                bpy.ops.object.join()
            ob = bpy.context.view_layer.objects.active
            ob.name = self.name if lod == 0 else f"{self.name}.lod{lod}"
            ob.data.name = ob.name
            col = ob.data.color_attributes.new("Col", "BYTE_COLOR", "CORNER")
            for d in col.data:
                d.color = (1.0, 1.0, 1.0, 1.0)
        cm = bpy.data.meshes.new(f"bo_{self.name}")
        b2 = self.collision.copy()
        bmesh.ops.triangulate(b2, faces=b2.faces[:])
        b2.to_mesh(cm)
        b2.free()
        bo = bpy.data.objects.new(f"bo_{self.name}", cm)
        sc.collection.objects.link(bo)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        bpy.ops.export_scene.fbx(filepath=path, axis_forward="Y", axis_up="Z", apply_scale_options="FBX_SCALE_ALL",
                                 mesh_smooth_type="FACE", use_mesh_modifiers=False, use_selection=False,
                                 object_types={"MESH"})
        names = sorted(o.name for o in sc.objects)
        print(f"EDITOR_FBX {self.name}: {path} objects {names}")
        return names

    def _object(self, oname, bm, key, hide=False, mat_name=None):
        me = bpy.data.meshes.new(oname)
        b2 = bm.copy()
        bmesh.ops.triangulate(b2, faces=b2.faces[:])
        b2.to_mesh(me)
        b2.free()
        uvl = me.uv_layers.new(name="UVMap")
        tile = MATERIALS[key][2]
        for poly in me.polygons:
            for li in poly.loop_indices:
                uvl.data[li].uv = _uv(me.vertices[me.loops[li].vertex_index].co, poly.normal, tile)
        mat_name = mat_name or MATERIALS[key][0]
        mat = bpy.data.materials.get(mat_name) or bpy.data.materials.new(mat_name)
        me.materials.append(mat)
        ob = bpy.data.objects.new(oname, me)
        bpy.context.scene.collection.objects.link(ob)
        ob.hide_render = hide
        ob["cwe_key"] = key
        return ob
