"""Concept-sheet blockouts for NEW_ASSETS.md (6 buildings, 3 animals), rendered headless with Blender's Workbench.

    "C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe" --background --factory-startup --python tools/design/new_assets/blockouts.py -- <out dir>

Each asset is built from primitives at its real size (metres, Z up, the ground at z = 0) next to a 1.8 m human for scale,
then rendered twice: a 3/4 perspective and an orthographic front. sheets.py (plain Python + Pillow) lays the two renders
and the asset's notes out as one concept sheet per asset. Blockouts only: proportions, silhouette and material zones,
not the final meshes.
"""
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector

OUT = sys.argv[sys.argv.index("--") + 1] if "--" in sys.argv else os.path.join(os.path.dirname(__file__), "renders")
os.makedirs(OUT, exist_ok=True)

# Material zones (sRGB-ish albedo, as native Bannerlord's palette: desaturated, warm, weathered).
PALETTE = {
    "timber": (0.36, 0.25, 0.16), "timber_dark": (0.22, 0.15, 0.10), "plaster": (0.80, 0.74, 0.62),
    "stone": (0.55, 0.53, 0.49), "stone_warm": (0.66, 0.58, 0.46), "thatch": (0.66, 0.55, 0.32),
    "tile": (0.62, 0.32, 0.20), "shingle": (0.30, 0.26, 0.22), "water": (0.22, 0.36, 0.42),
    "rope": (0.58, 0.50, 0.35), "cloth_blue": (0.20, 0.35, 0.62), "cloth_red": (0.55, 0.15, 0.12),
    "iron": (0.20, 0.20, 0.21), "ground": (0.42, 0.40, 0.30), "human": (0.70, 0.70, 0.72),
    "fur_deer": (0.47, 0.30, 0.18), "fur_wolf": (0.45, 0.42, 0.38), "fur_boar": (0.25, 0.20, 0.16),
    "antler": (0.78, 0.70, 0.55), "ivory": (0.88, 0.85, 0.75), "plaster_white": (0.88, 0.86, 0.80),
}
_mats = {}


def mat(name):
    if name not in _mats:
        m = bpy.data.materials.new(name)
        c = PALETTE[name]
        m.diffuse_color = (c[0], c[1], c[2], 1.0)
        _mats[name] = m
    return _mats[name]


def _finish(obj, m):
    obj.data.materials.append(mat(m))
    return obj


def box(sx, sy, sz, x=0.0, y=0.0, z=0.0, m="timber", rz=0.0, rx=0.0, ry=0.0):
    """A box sx x sy x sz with its base centre at (x, y, z)."""
    bpy.ops.mesh.primitive_cube_add(size=1, location=(x, y, z + sz / 2))
    o = bpy.context.active_object
    o.scale = (sx, sy, sz)
    o.rotation_euler = (rx, ry, rz)
    return _finish(o, m)


def beam(p0, p1, t=0.2, m="timber"):
    """A square beam of thickness t from p0 to p1."""
    a, b = Vector(p0), Vector(p1)
    d = b - a
    bpy.ops.mesh.primitive_cube_add(size=1, location=(a + b) / 2)
    o = bpy.context.active_object
    o.scale = (t, t, d.length)
    o.rotation_mode = "QUATERNION"
    o.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    return _finish(o, m)


def cyl(r, h, x=0.0, y=0.0, z=0.0, m="stone", verts=16, rx=0.0, ry=0.0, rz=0.0, r2=None):
    """A cylinder (or cone, r2) of height h; base centre at (x, y, z) when upright."""
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=h, location=(x, y, z + h / 2))
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r2, depth=h, location=(x, y, z + h / 2))
    o = bpy.context.active_object
    o.rotation_euler = (rx, ry, rz)
    return _finish(o, m)


def ball(rx_, ry_, rz_, x=0.0, y=0.0, z=0.0, m="fur_deer", rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=20, ring_count=12, radius=1, location=(x, y, z))
    o = bpy.context.active_object
    o.scale = (rx_, ry_, rz_)
    o.rotation_euler = rot
    bpy.ops.object.shade_smooth()
    return _finish(o, m)


def gable(sx, sy, h, x=0.0, y=0.0, z=0.0, m="thatch", over=0.4, rz=0.0):
    """A gable roof over an sx (along x) by sy footprint, ridge along x, h tall, eaves overhang `over`."""
    hx, hy = sx / 2 + over, sy / 2 + over
    verts = [(-hx, -hy, 0), (hx, -hy, 0), (hx, hy, 0), (-hx, hy, 0), (-hx, 0, h), (hx, 0, h)]
    faces = [(0, 1, 5, 4), (2, 3, 4, 5), (0, 4, 3), (1, 2, 5), (0, 3, 2, 1)]
    me = bpy.data.meshes.new("gable")
    me.from_pydata(verts, [], faces)
    o = bpy.data.objects.new("gable", me)
    bpy.context.collection.objects.link(o)
    o.location = (x, y, z)
    o.rotation_euler = (0, 0, rz)
    # A little thickness so the eaves read.
    mod = o.modifiers.new("t", "SOLIDIFY")
    mod.thickness = 0.15
    return _finish(o, m)


def pyramid(s, h, x=0.0, y=0.0, z=0.0, m="shingle"):
    return cyl(s / math.sqrt(2), h, x, y, z, m, verts=4, rz=math.pi / 4, r2=0.0)


def human(x, y, rz=0.0):
    """The scale figure: 1.8 m."""
    cyl(0.22, 1.45, x, y, 0, "human", verts=12)
    ball(0.13, 0.13, 0.15, x, y, 1.62, "human")


def ground(size=60):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0, 0, -0.01))
    return _finish(bpy.context.active_object, "ground")


# ---- buildings ---------------------------------------------------------------------------------------------------

def watchtower():
    """Timber watchtower (Vlandia / Sturgia / Nord variants): 4 posts, braced, a fighting platform, a shed roof."""
    s, top = 4.0, 8.0
    for ix in (-1, 1):
        for iy in (-1, 1):
            beam((ix * s / 2, iy * s / 2, 0), (ix * s / 2.6, iy * s / 2.6, top + 2.6), 0.32, "timber_dark")
    for z0, z1 in ((0.4, 3.6), (3.6, 7.0)):
        for a, b in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
            k0 = s / 2 - (z0 / (top + 2.6)) * (s / 2 - s / 2.6)
            k1 = s / 2 - (z1 / (top + 2.6)) * (s / 2 - s / 2.6)
            beam((a[0] * k0, a[1] * k0, z0), (b[0] * k1, b[1] * k1, z1), 0.16)
    box(5.2, 5.2, 0.25, z=top, m="timber")                      # platform
    for i, (dx, dy, sx, sy) in enumerate(((0, -2.5, 5.2, 0.12), (0, 2.5, 5.2, 0.12), (-2.5, 0, 0.12, 5.2), (2.5, 0, 0.12, 5.2))):
        box(sx, sy, 1.1, dx, dy, top + 0.25, "timber")          # parapet boards
    pyramid(6.4, 2.4, z=top + 2.6, m="shingle")                  # roof
    for z in range(0, 8):
        beam((-0.5, -s / 2 - 0.4, z), (0.5, -s / 2 - 0.4, z), 0.08)   # ladder rungs
    beam((-0.5, -s / 2 - 0.6, 0), (-0.5, -s / 2 + 0.1, top), 0.1)
    beam((0.5, -s / 2 - 0.6, 0), (0.5, -s / 2 + 0.1, top), 0.1)
    cyl(0.45, 0.6, 1.6, 1.6, top + 0.25, "iron", verts=10, r2=0.6)   # fire basket (beacon variant)
    human(-3.5, -3.0)


def chapel():
    """Wayside chapel (Vlandia) with a timber wayside cross by the road."""
    box(5.0, 7.0, 4.2, m="stone_warm")
    gable(7.0, 5.0, 2.6, z=4.2, m="shingle", over=0.35, rz=math.pi / 2)
    box(1.4, 1.4, 1.6, 0, -3.0, 6.0, "timber")                   # bell-cote
    pyramid(1.8, 1.2, 0, -3.0, 7.6, "shingle")
    box(1.3, 0.3, 2.2, 0, -3.55, 0, "timber_dark")              # door
    box(5.6, 1.2, 0.3, 0, -4.1, 0, "stone")                     # step
    beam((-4.5, -5.5, 0), (-4.5, -5.5, 3.4), 0.25, "timber_dark")      # wayside cross
    beam((-5.3, -5.5, 2.5), (-3.7, -5.5, 2.5), 0.22, "timber_dark")
    box(0.6, 0.15, 0.25, -4.5, -5.6, 3.0, "timber")             # little roof board
    box(1.4, 1.4, 0.5, -4.5, -5.5, 0, "stone")
    human(3.8, -5.0)


def inn():
    """Coaching inn (Vlandia): a two-storey hall with a jettied timber upper floor, a stable wing, a walled yard."""
    box(16, 9, 3.4, 0, 6, 0, "stone_warm")                       # ground floor
    box(16.6, 9.6, 3.0, 0, 6, 3.4, "plaster")                    # jettied upper floor
    for i in range(9):
        x = -8.3 + i * 2.075
        beam((x, 1.2, 3.4), (x, 1.2, 6.4), 0.2, "timber_dark")  # timber framing on the front
    beam((-8.3, 1.2, 4.9), (8.3, 1.2, 4.9), 0.18, "timber_dark")
    gable(16.6, 9.6, 4.2, 0, 6, 6.4, "thatch", over=0.6)
    box(1.2, 1.2, 2.2, 5, 6, 10.0, "stone")                      # chimney
    box(6, 14, 3.2, 11.5, -3, 0, "timber")                       # stable wing
    gable(14, 6, 2.4, 11.5, -3, 3.2, "thatch", over=0.4, rz=math.pi / 2)
    for x0, y0, x1, y1 in ((-12, -10, 8.5, -10), (-12, -10, -12, 10.5)):   # yard wall
        d = math.hypot(x1 - x0, y1 - y0)
        box(d if y0 == y1 else 0.6, d if x0 == x1 else 0.6, 2.2, (x0 + x1) / 2, (y0 + y1) / 2, 0, "stone")
    box(3.2, 0.8, 3.4, 2, -10, 0, "timber_dark")                 # gate
    beam((-4, 1.0, 3.6), (-4, -0.8, 3.6), 0.12, "iron")         # sign bracket
    box(1.0, 0.08, 0.8, -4, -0.8, 2.7, "cloth_red")             # sign board
    box(4, 1, 0.8, -6, -5, 0, "timber")                          # trough
    human(-2, -7)


def watermill():
    """Watermill (Empire): a stone mill house with a tiled roof and an undershot wheel in its leat."""
    box(9, 7, 5.0, 0, 0, 0, "stone_warm")
    box(9.2, 7.2, 0.3, 0, 0, 5.0, "plaster_white")
    gable(9, 7, 2.8, 0, 0, 5.3, "tile", over=0.5)
    box(0.3, 1.2, 2.3, -4.55, 1.5, 0, "timber_dark")            # door (gable end)
    box(14, 2.4, 0.8, 0, -4.9, -0.6, "stone")                    # leat walls (on the camera's side)
    box(14, 1.8, 0.4, 0, -4.9, -0.5, "water")
    for k in range(12):
        a = k * math.pi / 6
        beam((1.5, -4.9, 2.4), (1.5 + 2.5 * math.cos(a), -4.9, 2.4 + 2.5 * math.sin(a)), 0.14)   # spokes
        a2 = a + math.pi / 6
        beam((1.5 + 2.5 * math.cos(a), -4.9, 2.4 + 2.5 * math.sin(a)), (1.5 + 2.5 * math.cos(a2), -4.9, 2.4 + 2.5 * math.sin(a2)), 0.2)  # rim
        box(0.12, 0.7, 0.5, 1.5 + 2.6 * math.cos(a), -4.9, 2.15 + 2.6 * math.sin(a), "timber_dark", ry=-a)   # paddles
    beam((1.5, -3.4, 2.4), (1.5, -5.6, 2.4), 0.3, "iron")       # axle
    box(2.5, 2.5, 1.2, -6.5, -2, 0, "timber")                    # sack store
    human(-4, -5)


def ferry():
    """Ferry landing: a jetty on piles, a cable raft on a rope line, the ferryman's hut."""
    box(14, 22, 0.03, 0, 9, 0.0, "water")                       # the river (over the ground plane)
    box(3.0, 12, 0.3, 0, -1, 0.6, "timber")                      # jetty deck
    for y in range(-7, 6, 3):
        for x in (-1.3, 1.3):
            cyl(0.18, 2.2, x, y, -1.4, "timber_dark", verts=8)
    box(5.0, 9.0, 0.5, 0, 10, 0.0, "timber")                     # raft
    for x, y in ((-2.2, 6), (2.2, 6), (-2.2, 14), (2.2, 14)):
        cyl(0.12, 1.1, x, y, 0.5, "timber_dark", verts=8)        # raft rails' posts
    box(0.1, 9.0, 0.1, -2.2, 10, 1.4, "timber")
    box(0.1, 9.0, 0.1, 2.2, 10, 1.4, "timber")
    cyl(0.3, 3.0, 3.5, -6, 0, "timber_dark", verts=8)            # rope post
    beam((3.5, -6, 2.6), (3.5, 17, 2.6), 0.05, "rope")           # the rope across (to the far bank)
    box(4, 4, 2.6, -5.5, -8, 0, "timber")                         # hut
    gable(4, 4, 1.8, -5.5, -8, 2.6, "thatch", over=0.4)
    box(1.4, 0.6, 1.1, 1.0, 9, 0.5, "cloth_red")                 # cargo
    human(0.5, -4)


def markers():
    """Roadside markers: a Roman milestone, a Nord rune stone, a Khuzait ovoo, an Aserai domed tomb (qubba)."""
    box(1.2, 1.2, 0.35, -6.5, 0, 0, "stone")                     # milestone
    cyl(0.32, 2.0, -6.5, 0, 0.35, "stone_warm", verts=16)
    box(1.1, 0.5, 2.3, -3.5, 0, 0, "stone", ry=0.05)             # rune stone
    cyl(1.6, 1.6, 0, 0, 0, "stone", verts=10, r2=0.4)            # ovoo cairn
    cyl(0.06, 3.6, 0, 0, 1.2, "timber")                          # its pole
    for k, c in enumerate(("cloth_blue", "cloth_blue", "plaster_white", "cloth_blue")):
        a = k * math.pi / 2
        beam((0, 0, 4.2), (1.5 * math.cos(a), 1.5 * math.sin(a), 1.3), 0.03, c)   # khadag cloth strings
    box(4, 4, 3.0, 4.5, 0, 0, "plaster_white")                   # qubba
    box(4.4, 4.4, 0.3, 4.5, 0, 3.0, "plaster")
    ball(1.9, 1.9, 1.5, 4.5, 0, 3.3, "plaster_white")            # dome (half sunk)
    box(1.0, 0.2, 1.9, 4.5, -2.05, 0, "timber_dark")
    human(-5, -2)


# ---- animals -----------------------------------------------------------------------------------------------------

def legs(xs, ys, h, t, m):
    for x in xs:
        for y in ys:
            cyl(t, h, x, y, 0, m, verts=8, r2=t * 0.6)


def deer():
    """Red deer stag: 1.2 m at the shoulder, ~2 m long; would share the horse skeleton, scaled (skeleton_scales)."""
    ball(0.9, 0.3, 0.34, 0, 0, 1.28, "fur_deer")                 # body
    legs((-0.65, 0.65), (-0.18, 0.18), 1.0, 0.07, "fur_deer")
    ball(0.14, 0.13, 0.42, 0.9, 0, 1.68, "fur_deer", rot=(0, 0.55, 0))     # neck, leaning forward
    ball(0.28, 0.13, 0.14, 1.25, 0, 2.0, "fur_deer", rot=(0, 0.35, 0))     # head
    ball(0.08, 0.2, 0.04, 1.12, 0, 2.15, "fur_deer")             # ears
    for side in (-1, 1):                                         # antlers: a beam with tines
        beam((1.12, side * 0.08, 2.12), (0.95, side * 0.45, 2.95), 0.05, "antler")
        for k, (dx, dy, dz) in enumerate(((0.25, 0.1, 0.25), (0.2, 0.15, 0.3), (0.1, 0.2, 0.25))):
            z = 2.3 + k * 0.22
            p = (1.12 - (z - 2.12) * 0.2, side * (0.08 + (z - 2.12) * 0.45), z)
            beam(p, (p[0] + dx, p[1] + side * dy, p[2] + dz), 0.03, "antler")
    ball(0.1, 0.06, 0.08, -0.95, 0, 1.4, "plaster_white")       # rump patch / tail
    human(-1.5, 1.6)


def wolf():
    """Grey wolf: 0.8 m at the shoulder, 1.4 m nose to rump; would share the dog skeleton, scaled 1.3x."""
    ball(0.62, 0.22, 0.26, 0, 0, 0.72, "fur_wolf")
    legs((-0.42, 0.45), (-0.12, 0.12), 0.6, 0.045, "fur_wolf")
    ball(0.2, 0.16, 0.2, 0.62, 0, 0.88, "fur_wolf")             # ruff
    ball(0.24, 0.1, 0.1, 0.85, 0, 0.86, "fur_wolf", rot=(0, 0.15, 0))      # muzzle
    for side in (-1, 1):
        cyl(0.05, 0.12, 0.72, side * 0.07, 0.95, "fur_wolf", verts=4, r2=0.0)   # ears
    ball(0.38, 0.07, 0.07, -0.85, 0, 0.62, "fur_wolf", rot=(0, 0.6, 0))    # tail
    human(-1.4, 1.2)


def boar():
    """Wild boar: 0.9 m at the shoulder, 1.5 m long, a bristled hump and tusks; the native hog skeleton (and its
    'boar' sound class)."""
    ball(0.75, 0.33, 0.42, 0, 0, 0.62, "fur_boar")
    ball(0.45, 0.2, 0.18, 0.15, 0, 1.0, "fur_boar")            # bristled hump
    legs((-0.45, 0.45), (-0.16, 0.16), 0.32, 0.06, "fur_boar")
    ball(0.38, 0.2, 0.22, 0.82, 0, 0.62, "fur_boar", rot=(0, 0.35, 0))     # head
    cyl(0.1, 0.12, 1.18, 0, 0.42, "fur_boar", verts=10, ry=math.pi / 2)    # snout disc
    for side in (-1, 1):
        beam((1.05, side * 0.1, 0.5), (1.12, side * 0.16, 0.64), 0.03, "ivory")   # tusks
    human(-1.4, 1.2)


ASSETS = [
    ("watchtower", watchtower, "Timber watchtower"),
    ("chapel", chapel, "Wayside chapel and cross"),
    ("inn", inn, "Coaching inn"),
    ("watermill", watermill, "Watermill"),
    ("ferry", ferry, "Ferry landing"),
    ("markers", markers, "Roadside markers"),
    ("deer", deer, "Red deer"),
    ("wolf", wolf, "Grey wolf"),
    ("boar", boar, "Wild boar"),
]


def clear():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete()
    for c in (bpy.data.meshes, bpy.data.cameras, bpy.data.lights):
        for b in list(c):
            if b.users == 0:
                c.remove(b)


def bounds():
    lo, hi = Vector((1e9,) * 3), Vector((-1e9,) * 3)
    for o in bpy.context.scene.objects:
        if o.type != "MESH" or o.name.startswith("Plane"):
            continue
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, w))
            hi = Vector(map(max, hi, w))
    return lo, hi


def setup_render(w, h):
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_WORKBENCH"
    sc.render.resolution_x, sc.render.resolution_y = w, h
    sc.render.film_transparent = False
    sh = sc.display.shading
    sh.light = "STUDIO"
    sh.color_type = "MATERIAL"
    sh.show_cavity = True
    sh.cavity_type = "BOTH"
    sh.show_shadows = True
    sh.shadow_intensity = 0.45
    sh.show_object_outline = True
    sh.object_outline_color = (0.12, 0.10, 0.08)
    sc.display.light_direction = (0.45, -0.35, 0.85)
    sc.view_settings.view_transform = "Standard"
    if sc.world is None:
        sc.world = bpy.data.worlds.new("w")
    sc.world.color = (0.86, 0.84, 0.78)
    sh.background_type = "WORLD"


def shoot(path, persp=True):
    lo, hi = bounds()
    centre = (lo + hi) / 2
    size = max((hi - lo).x, (hi - lo).y, (hi - lo).z)
    cam_data = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    if persp:
        d = Vector((1.0, -1.35, 0.62)).normalized()
        cam_data.lens = 50
        cam.location = centre + d * size * 2.3
    else:
        d = Vector((0, -1, 0.04)).normalized()
        cam_data.type = "ORTHO"
        cam_data.ortho_scale = size * 1.25
        cam.location = centre + d * size * 3
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (centre - cam.location).to_track_quat("-Z", "Y")
    cam_data.clip_end = 1000
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


meta = {}
for key, build, title in ASSETS:
    clear()
    ground(80 if key in ("inn", "ferry", "markers") else 40)
    build()
    lo, hi = bounds()
    setup_render(1400, 1000)
    shoot(os.path.join(OUT, f"{key}_persp.png"), True)
    setup_render(900, 640)
    shoot(os.path.join(OUT, f"{key}_front.png"), False)
    meta[key] = {"title": title, "size": [round(v, 1) for v in (hi - lo)], "doc": (build.__doc__ or "").strip()}
    print(f"blockouts: {key} rendered, {meta[key]['size']}")

with open(os.path.join(OUT, "meta.json"), "w") as f:
    json.dump(meta, f, indent=1)
print("blockouts: done")
