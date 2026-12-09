"""catalogue.py's second half: the roadside set (mills, chapels, the ferry, markers), fences and signposts, the
trading post, the fort kit and the camp tents. Each function returns an assetlib.Asset; ASSETS_B maps a name to
(function, group)."""
import math

import assetlib

PI = math.pi


def _footing(A, sx, sy, at=(0, 0), key="stone"):
    A.box(key, sx, sy, 1.05, at=(at[0], at[1], -1.0), lod=3)


def _door(A, x, y, w=1.2, h=2.2, rz=0.0, key="beam"):
    A.box(key, w, 0.1, h, at=(x, y, 0), rz=rz, lod=1)


# ---- mills -------------------------------------------------------------------------------------------------------------

def _wheel(A, cx, cy, cz, r=2.5, width=0.8):
    """An undershot wheel in the x-z plane at y = cy: rims, spokes, paddles, an axle."""
    for dy in (-width / 2, width / 2):
        for k in range(16):
            a0, a1 = 2 * PI * k / 16, 2 * PI * (k + 1) / 16
            A.beam("plank", (cx + r * math.cos(a0), cy + dy, cz + r * math.sin(a0)), (cx + r * math.cos(a1), cy + dy, cz + r * math.sin(a1)), t=0.16, lod=1)
    for k in range(8):
        a = PI * k / 4
        A.beam("beam", (cx, cy, cz), (cx + r * math.cos(a), cy, cz + r * math.sin(a)), t=0.12, lod=1)
    for k in range(16):
        a = 2 * PI * k / 16
        A.box("plank", 0.1, width + 0.1, 0.55, at=(cx + (r + 0.1) * math.cos(a), cy, cz + (r + 0.1) * math.sin(a) - 0.27), ry=-a, lod=0)
    A.cyl("beam", r + 0.1, width, at=(cx, cy - width / 2, cz), axis=(0, 1, 0), verts=12, lod=(2, 3))
    A.beam("iron", (cx, cy - width / 2 - 1.4, cz), (cx, cy + width / 2 + 0.4, cz), t=0.28, lod=2)


def watermill(culture):
    """A watermill on a leat with an undershot wheel (the native WindMill rotating script turns the wheel part).
    Empire: rendered stone and tiles. Vlandia: timber frame over a stone ground floor, thatch."""
    A = assetlib.Asset(f"cwe_watermill_{culture}", height=9.5)
    _footing(A, 9.4, 7.4)
    if culture == "empire":
        A.box("empire_wall", 9, 7, 5.2, lod=3)
        A.box("stone_dressed", 9.3, 7.3, 0.5, lod=1)
        A.prism_roof("tile", 9, 7, 2.4, at=(0, 0, 5.2), over=0.5, thick=0.22, lod=3)
    else:
        A.box("stone", 9, 7, 2.6, lod=3)
        A.box("plaster", 9.2, 7.2, 2.6, at=(0, 0, 2.6), lod=3)
        for k in range(9):
            x = -4.5 + k * 9 / 8
            for y in (-3.62, 3.62):
                A.box("beam", 0.16, 0.06, 2.6, at=(x, y, 2.6), lod=1)
        A.box("beam", 9.3, 0.08, 0.2, at=(0, -3.64, 3.8), lod=1)
        A.prism_roof("thatch", 9.2, 7.2, 3.6, at=(0, 0, 5.2), over=0.7, thick=0.4, lod=3)
    _door(A, -4.55, 1.0, rz=PI / 2)
    for x in (-2.0, 2.5):
        A.box("beam", 0.8, 0.08, 0.9, at=(x, -3.55, 3.4), lod=1)
    # the leat on the wheel side (-y): stone walls, water
    A.box("stone_dressed", 15, 0.5, 1.4, at=(0, -4.2, -1.0), lod=3)
    A.box("stone_dressed", 15, 0.5, 1.4, at=(0, -6.6, -1.0), lod=3)
    A.box("water", 15, 1.9, 0.05, at=(0, -5.4, -0.25), lod=3)
    _wheel(A, 1.2, -5.4, 2.0)
    A.box("plank", 2.6, 1.8, 0.12, at=(-6.0, -5.4, 0.15), lod=1)                     # a sluice board walk
    A.box("plank", 2.4, 2.0, 1.4, at=(-6.6, 1.5, 0), lod=0)                          # the sack store
    A.hull_box(9, 7, 5.5)
    A.hull_box(15, 0.5, 0.4, at=(0, -4.2, 0))
    A.hull_box(15, 0.5, 0.4, at=(0, -6.6, 0))
    A.footprint = [[-4.5, -3.5], [4.5, -3.5], [4.5, 3.5], [-4.5, 3.5]]
    A.anchor("passage_mill", (-5.2, 1.0, 0), yaw=-PI / 2)
    A.anchor("sp_miller", (-5.4, -1.0, 0), yaw=PI / 2)
    A.anchor("wheel_axis", (1.2, -5.4, 2.0))
    # the placer's convention (wild_build.py): the wheel over the water at the +x edge, the mill turned so +x faces the
    # river channel
    from mathutils import Matrix
    A.transform(Matrix.Rotation(PI / 2, 4, "Z"), PI / 2)
    return A


# ---- chapels -------------------------------------------------------------------------------------------------------------

def chapel(culture):
    """A wayside chapel. Vlandia: stone, a bell-cote, slate. Sturgia: log, an onion cupola on a drum. Empire: a small
    basilica, rendered, with an apse and tiles. Each with a one-room interior (a pocket) behind its door."""
    A = assetlib.Asset(f"cwe_chapel_{culture}", height=9.0)
    W, L = 5.0, 7.0
    _footing(A, W + 0.4, L + 0.4)
    if culture == "vlandia":
        A.box("stone", W, L, 4.2, at=(0, 0, 0), lod=3)
        A.prism_roof("slate", L, W, 2.7, at=(0, 0, 4.2), rz=PI / 2, over=0.35, thick=0.2, lod=3, ends=False)
        for y in (-L / 2, L / 2):
            A.gable_end("stone", W, 2.7, 0.6, at=(0, y, 4.2), rz=PI / 2, lod=3)
        A.box("stone_dressed", 1.3, 0.9, 1.9, at=(0, -L / 2 + 0.2, 6.2), lod=2)      # bell-cote
        A.prism_roof("slate", 1.6, 1.2, 0.8, at=(0, -L / 2 + 0.2, 8.1), rz=PI / 2, over=0.15, thick=0.12, lod=2)
        A.box("iron", 0.35, 0.35, 0.4, at=(0, -L / 2 - 0.3, 6.8), lod=0)             # the bell
        for y in (-1.2, 1.4):
            for x in (-W / 2 - 0.01, W / 2 + 0.01):
                A.box("beam", 0.08, 0.5, 1.3, at=(x, y, 1.8), lod=1)
        _door(A, 0, -L / 2 - 0.03, w=1.2, h=2.3)
        # the wayside cross by the road
        A.box("stone", 1.3, 1.3, 1.5, at=(-4.0, -5.5, -1.0), lod=3)
        A.beam("beam", (-4.0, -5.5, 0.5), (-4.0, -5.5, 3.8), t=0.24, lod=3)
        A.beam("beam", (-4.8, -5.5, 2.9), (-3.2, -5.5, 2.9), t=0.2, lod=2)
        A.box("plank", 0.7, 0.4, 0.06, at=(-4.0, -5.6, 3.6), rx=0.4, lod=0)
        A.hull_box(0.4, 0.4, 3.8, at=(-4.0, -5.5, 0))
    elif culture == "sturgia":
        for z in [k * 0.33 + 0.16 for k in range(12)]:
            for (x, y, l, rz) in ((0, -L / 2, W + 0.5, 0), (0, L / 2, W + 0.5, 0), (-W / 2, 0, L + 0.5, PI / 2), (W / 2, 0, L + 0.5, PI / 2)):
                ax = (math.cos(rz), math.sin(rz), 0)
                A.cyl("log_wall", 0.17, l, at=(x - ax[0] * l / 2, y - ax[1] * l / 2, z), axis=ax, verts=8, lod=1)
        A.box("log_wall", W, L, 4.0, lod=(2, 3))
        A.prism_roof("nord_roof", L, W, 2.8, at=(0, 0, 4.0), rz=PI / 2, over=0.5, thick=0.2, lod=3)
        A.cyl("sturgia_wood", 0.8, 1.6, at=(0, 0, 6.6), verts=12, lod=3)              # the drum
        A.dome("nord_roof", 1.05, at=(0, 0, 8.2), rz_scale=1.1, segments=14, lod=3)  # the onion
        A.cone("nord_roof", 0.55, 1.1, at=(0, 0, 9.3), r_top=0.0, segments=12, lod=2)
        A.beam("iron", (0, 0, 10.3), (0, 0, 11.2), t=0.06, lod=0)
        A.beam("iron", (-0.3, 0, 10.9), (0.3, 0, 10.9), t=0.05, lod=0)
        _door(A, 0, -L / 2 - 0.2, w=1.1, h=2.1, key="nord_wood")
        A.box("nord_wood", 2.0, 1.6, 0.15, at=(0, -L / 2 - 0.9, 0), lod=1)            # the porch step
    else:   # empire
        A.box("empire_wall", W, L, 5.0, lod=3)
        A.prism_roof("tile", L, W, 1.8, at=(0, 0, 5.0), rz=PI / 2, over=0.4, thick=0.2, lod=3)
        A.cyl("empire_wall", 2.3, 4.2, at=(0, L / 2, 0), verts=16, lod=3)           # the apse (half in the wall)
        A.dome("tile", 2.4, at=(0, L / 2, 4.2), rz_scale=0.6, segments=16, lod=3)
        for y in (-2.0, 0.0, 2.0):
            for x in (-W / 2 - 0.01, W / 2 + 0.01):
                A.box("brick", 0.08, 0.6, 1.2, at=(x, y, 3.2), lod=1)
        A.box("stone_dressed", 2.0, 0.4, 3.0, at=(0, -L / 2 - 0.05, 0), lod=2)
        _door(A, 0, -L / 2 - 0.27, w=1.2, h=2.4)
        A.box("stone_dressed", W + 1.0, 1.4, 0.3, at=(0, -L / 2 - 0.8, 0), lod=1)
    A.hull_box(W, L, 4.4)
    A.footprint = [[-W / 2, -L / 2], [W / 2, -L / 2], [W / 2, L / 2], [-W / 2, L / 2]]
    A.anchor("passage_chapel", (0, -L / 2 - 0.7, 0), yaw=0.0)
    A.anchor("sp_priest", (1.6, -L / 2 - 1.4, 0), yaw=PI)
    A.anchor("use_pray", (0, -L / 2 - 1.6, 0), yaw=0.0)
    return A


# ---- the ferry ------------------------------------------------------------------------------------------------------------

def ferry():
    """A ferry landing: a jetty on piles, the cable raft on its rope line, the ferryman's hut, a bell post."""
    A = assetlib.Asset("cwe_ferry_landing", height=4.5)
    for k in range(13):                                                              # jetty deck boards
        A.box("plank", 3.0, 0.9, 0.08, at=(0, -6.6 + k * 0.95, 0.55), lod=1)
    A.box("plank", 3.0, 12.4, 0.12, at=(0, -0.9, 0.5), lod=(2, 3))
    for y in range(-7, 6, 3):
        for x in (-1.35, 1.35):
            A.cyl("log", 0.16, 2.8, at=(x, y, -2.2), verts=8, lod=2)
    A.beam("beam", (-1.35, -7.0, 0.45), (-1.35, 5.2, 0.45), t=0.18, lod=1)
    A.beam("beam", (1.35, -7.0, 0.45), (1.35, 5.2, 0.45), t=0.18, lod=1)
    # the raft: logs, a plank deck, rails
    for k in range(10):
        A.cyl("log", 0.22, 9.0, at=(-2.25 + k * 0.5, 6.0, 0.05), axis=(0, 1, 0), verts=8, lod=1)
    A.box("plank", 5.0, 9.0, 0.1, at=(0, 10.5, 0.27), lod=3)
    for x in (-2.3, 2.3):
        for y in (6.6, 10.5, 14.4):
            A.beam("beam", (x, y, 0.35), (x, y, 1.4), t=0.12, lod=1)
        A.beam("beam", (x, 6.6, 1.35), (x, 14.4, 1.35), t=0.1, lod=1)
    A.box("cloth", 1.4, 0.8, 0.9, at=(1.0, 9.0, 0.37), lod=0)
    A.box("water", 16, 24, 0.04, at=(0, 9, -0.35), lod=3)                            # the river surface (preview)
    # the rope line and its posts
    A.cyl("log", 0.3, 4.0, at=(3.6, -6.0, -1.0), verts=10, lod=3)
    A.beam("ship_rope", (3.6, -6.0, 2.8), (3.6, 24.0, 2.8), t=0.05, lod=2)
    A.beam("ship_rope", (2.3, 10.5, 1.4), (3.6, 10.5, 2.8), t=0.04, lod=1)
    # the hut and the bell post
    A.box("plank", 4, 4, 2.6, at=(-5.5, -8, 0), lod=3)
    _footing(A, 4.2, 4.2, (-5.5, -8))
    A.prism_roof("thatch", 4, 4, 1.8, at=(-5.5, -8, 2.6), over=0.45, thick=0.3, lod=3)
    _door(A, -5.5, -10.03)
    A.beam("beam", (-2.4, -7.6, -0.6), (-2.4, -7.6, 3.0), t=0.16, lod=2)
    A.beam("beam", (-2.4, -7.6, 2.9), (-1.8, -7.6, 2.9), t=0.1, lod=1)
    A.cone("iron", 0.18, 0.3, at=(-1.8, -7.6, 2.45), r_top=0.08, segments=10, lod=0)
    A.hull_box(3.0, 12.4, 0.62, at=(0, -0.9, 0))
    A.hull_box(5.0, 9.0, 0.37, at=(0, 10.5, 0))
    A.hull_box(4, 4, 2.6, at=(-5.5, -8, 0))
    A.footprint = [[-7.6, -10.1], [-3.4, -10.1], [-3.4, -5.9], [-7.6, -5.9]]
    A.anchor("raft_deck", (0, 10.5, 0.37))
    A.anchor("jetty_end", (0, 5.2, 0.6))
    A.anchor("sp_ferryman", (1.6, 12.0, 0.37), yaw=PI)
    A.anchor("use_bell", (-2.4, -8.2, 0))
    A.anchor("passage_hut", (-5.5, -10.6, 0))
    # the placer's convention (roads.py's ferry sites): the origin at the landing (the jetty's shore end), the water at -y
    from mathutils import Matrix
    A.transform(Matrix.Rotation(PI, 4, "Z") @ Matrix.Translation((0, 7.1, 0)), PI)
    return A


# ---- markers -------------------------------------------------------------------------------------------------------------

def _small(name, h):
    return assetlib.Asset(name, height=h)


def milestone():
    """A Roman milestone: a dressed plinth and a column with its inscription band."""
    A = _small("cwe_milestone_empire", 2.6)
    A.box("stone_dressed", 1.1, 1.1, 1.4, at=(0, 0, -1.0), lod=3)
    A.cyl("stone_dressed", 0.32, 2.1, at=(0, 0, 0.4), verts=14, lod=3)
    A.cyl("empire_wall", 0.335, 0.5, at=(0, 0, 1.6), verts=14, lod=1)                # the inscription band
    A.cyl("stone_dressed", 0.36, 0.12, at=(0, 0, 2.5), verts=14, lod=1)
    A.hull_box(0.7, 0.7, 2.5)
    A.footprint = [[-0.55, -0.55], [0.55, -0.55], [0.55, 0.55], [-0.55, 0.55]]
    A.anchor("read_point", (0, -1.2, 0))
    return A


def runestone():
    """A Nord rune stone: a tall slab, its carved band a shallow relief, set in a little cairn."""
    A = _small("cwe_runestone_nord", 2.5)
    A.box("rock", 1.15, 0.45, 3.3, at=(0, 0, -1.0), ry=0.04, lod=3)
    A.box("moss", 1.05, 0.47, 0.6, at=(0, 0, 0), lod=1)
    A.box("stone_dressed", 0.12, 0.48, 1.6, at=(-0.38, 0, 0.6), lod=0)               # the carved serpent band
    A.box("stone_dressed", 0.12, 0.48, 1.6, at=(0.38, 0, 0.6), lod=0)
    for k in range(6):
        a = k * PI / 3
        A.cone("rock", 0.25, 0.3, at=(0.9 * math.cos(a), 0.7 * math.sin(a), 0), r_top=0.1, segments=6, lod=0)
    A.hull_box(1.15, 0.45, 2.3)
    A.footprint = [[-0.7, -0.4], [0.7, -0.4], [0.7, 0.4], [-0.7, 0.4]]
    A.anchor("read_point", (0, -1.1, 0))
    return A


def ovoo():
    """A Khuzait ovoo: a stone cairn with a birch pole and blue khadag cloths tied to strings."""
    A = _small("cwe_ovoo_khuzait", 4.8)
    A.cone("rock", 1.7, 1.7, at=(0, 0, -0.3), r_top=0.45, segments=10, lod=3)
    A.beam("beam", (0, 0, 0.8), (0, 0, 4.8), t=0.08, lod=3)
    for k in range(8):
        a = k * PI / 4
        A.beam("cloth", (0, 0, 4.6), (1.6 * math.cos(a), 1.6 * math.sin(a), 1.1), t=0.03, lod=1)
        for j in range(3):                                                        # the cloths on the strings
            f = 0.3 + 0.2 * j
            x, y, z = 1.6 * math.cos(a) * f, 1.6 * math.sin(a) * f, 4.6 - 3.5 * f
            A.box("awning", 0.08, 0.2, 0.3, at=(x, y, z - 0.3), rz=a, lod=0)
    A.hull_box(2.4, 2.4, 1.4)
    A.footprint = [[-1.7, -1.7], [1.7, -1.7], [1.7, 1.7], [-1.7, 1.7]]
    A.anchor("use_circle", (0, -2.3, 0))
    return A


def qubba():
    """An Aserai domed tomb (qubba) by the road: a whitewashed cube, a drum, a dome, a niche door."""
    A = _small("cwe_qubba_aserai", 5.5)
    _footing(A, 4.4, 4.4, key="adobe")
    A.box("adobe", 4.2, 4.2, 3.2, lod=3)
    A.box("adobe", 4.5, 4.5, 0.25, at=(0, 0, 3.2), lod=1)
    A.cyl("adobe", 1.8, 0.6, at=(0, 0, 3.45), verts=16, lod=2)
    A.dome("adobe", 1.85, at=(0, 0, 4.05), rz_scale=0.85, segments=16, lod=3)
    A.box("beam", 1.0, 0.12, 1.9, at=(0, -2.12, 0), lod=1)
    A.box("adobe", 1.4, 0.3, 2.3, at=(0, -2.2, 0), lod=0)
    A.hull_box(4.2, 4.2, 3.5)
    A.footprint = [[-2.1, -2.1], [2.1, -2.1], [2.1, 2.1], [-2.1, 2.1]]
    A.anchor("use_pray", (0, -3.0, 0))
    return A


def wayside_cross():
    A = _small("cwe_wayside_cross_vlandia", 3.6)
    A.box("stone", 1.2, 1.2, 1.5, at=(0, 0, -1.0), lod=3)
    A.beam("beam", (0, 0, 0.5), (0, 0, 3.6), t=0.22, lod=3)
    A.beam("beam", (-0.75, 0, 2.7), (0.75, 0, 2.7), t=0.18, lod=3)
    A.box("plank", 0.7, 0.45, 0.06, at=(0, -0.1, 3.45), rx=0.45, lod=0)
    A.hull_box(0.4, 0.4, 3.6)
    A.footprint = [[-0.6, -0.6], [0.6, -0.6], [0.6, 0.6], [-0.6, 0.6]]
    return A


def standing_stone():
    A = _small("cwe_standing_stone_battania", 3.2)
    A.box("rock", 1.0, 0.7, 4.2, at=(0, 0, -1.0), ry=0.08, rz=0.3, lod=3)
    A.box("moss", 1.02, 0.72, 1.0, at=(0, 0, 0), rz=0.3, lod=1)
    A.box("rock", 0.9, 0.6, 1.8, at=(2.2, 0.8, -0.6), ry=-0.12, rz=1.1, lod=2)       # a fallen companion
    A.hull_box(1.0, 0.7, 3.2, rz=0.3)
    A.footprint = [[-0.7, -0.6], [0.7, -0.6], [0.7, 0.6], [-0.7, 0.6]]
    return A


def idol_sturgia():
    """A Sturgian roadside idol: a carved oak post with a four-faced head under a hat, on a stone ring."""
    A = _small("cwe_idol_sturgia", 3.4)
    for k in range(8):
        a = k * PI / 4
        A.cone("rock", 0.28, 0.35, at=(1.1 * math.cos(a), 1.1 * math.sin(a), 0), r_top=0.12, segments=6, lod=1)
    A.cyl("log", 0.32, 4.2, at=(0, 0, -1.0), verts=10, lod=3)
    A.cyl("nord_wood", 0.36, 0.9, at=(0, 0, 2.2), verts=8, lod=2)                   # the carved head
    A.cone("nord_roof", 0.45, 0.4, at=(0, 0, 3.1), r_top=0.05, segments=8, lod=2)    # the hat
    for k in range(4):
        a = k * PI / 2
        A.box("beam", 0.14, 0.05, 0.12, at=(0.37 * math.sin(a), -0.37 * math.cos(a), 2.7), rz=a, lod=0)
    A.hull_box(0.6, 0.6, 3.4)
    A.footprint = [[-1.3, -1.3], [1.3, -1.3], [1.3, 1.3], [-1.3, 1.3]]
    A.anchor("use_offering", (0, -1.6, 0))
    return A


# ---- fences and signposts --------------------------------------------------------------------------------------------------

def fence(kind):
    """A 4 m fence section, its ends at x = -2 and x = +2 (they chain): wattle, plank, post-and-rail, dry-stone wall,
    palisade. A hitching rail is a short one with rings."""
    A = assetlib.Asset(f"cwe_fence_{kind}", height=2.0)
    if kind == "wattle":
        for x in (-2.0, -1.0, 0.0, 1.0, 2.0):
            A.cyl("log", 0.06, 2.0, at=(x, 0, -0.6), verts=6, lod=3)
        for k in range(9):
            z = 0.15 + k * 0.13
            A.box("fence_wood", 4.0, 0.08, 0.1, at=(0, 0.04 * (1 if k % 2 else -1), z), lod=1)
        A.box("fence_wood", 4.0, 0.1, 1.2, at=(0, 0, 0.12), lod=(2, 3))
        A.hull_box(4.0, 0.15, 1.3)
    elif kind == "plank":
        for x in (-2.0, 0.0, 2.0):
            A.beam("beam", (x, 0, -0.6), (x, 0, 1.9), t=0.14, lod=3)
        for k in range(16):
            A.box("fence_wood", 0.23, 0.05, 1.6 + 0.08 * (k % 2), at=(-1.88 + k * 0.25, 0.08, 0.1), lod=1)
        A.box("fence_wood", 4.0, 0.06, 1.7, at=(0, 0.08, 0.1), lod=(2, 3))
        A.hull_box(4.0, 0.2, 1.8)
    elif kind == "rail":
        for x in (-2.0, 0.0, 2.0):
            A.beam("log", (x, 0, -0.6), (x, 0, 1.3), t=0.13, lod=3)
        for z in (0.5, 1.05):
            A.beam("log", (-2.0, 0, z), (2.0, 0, z), t=0.09, lod=3)
        A.hull_box(4.0, 0.15, 1.2)
    elif kind == "drystone":
        A.box("fieldstone", 4.0, 0.7, 1.15, at=(0, 0, -0.3), lod=3)
        A.box("moss", 4.02, 0.75, 0.12, at=(0, 0, 0.85), lod=1)
        for k in range(8):                                                       # the coping's upright stones
            A.box("rock", 0.18, 0.6, 0.28, at=(-1.75 + k * 0.5, 0, 0.85), ry=0.2 * ((-1) ** k), lod=0)
        A.hull_box(4.0, 0.7, 1.1)
    elif kind == "palisade":
        for k in range(16):
            x = -1.875 + k * 0.25
            A.cyl("log", 0.13, 4.6, at=(x, 0, -1.0), verts=8, lod=1)
            A.cone("log", 0.13, 0.35, at=(x, 0, 3.6), r_top=0.0, segments=8, lod=0)
        A.box("log", 4.0, 0.26, 4.6, at=(0, 0, -1.0), lod=(2, 3))
        A.beam("beam", (-2.0, 0.2, 2.6), (2.0, 0.2, 2.6), t=0.14, lod=1)
        A.box("plank", 4.0, 1.1, 0.08, at=(0, 0.75, 2.2), lod=1)                  # the walkway behind
        A.hull_box(4.0, 0.3, 3.6)
    elif kind == "hitching":
        for x in (-1.5, 1.5):
            A.beam("beam", (x, 0, -0.6), (x, 0, 1.1), t=0.15, lod=3)
        A.beam("log", (-1.7, 0, 1.0), (1.7, 0, 1.0), t=0.1, lod=3)
        for x in (-0.8, 0.0, 0.8):
            A.cyl("iron", 0.06, 0.02, at=(x, -0.06, 0.92), axis=(0, 1, 0), verts=8, lod=0)
        A.hull_box(3.4, 0.2, 1.1)
        for k, x in enumerate((-0.8, 0.0, 0.8)):
            A.anchor(f"sp_horse_{k + 1}", (x, -1.0, 0), yaw=0.0)
    A.footprint = [[-2.0, -0.4], [2.0, -0.4], [2.0, 0.4], [-2.0, 0.4]]
    A.anchor("chain_left", (-2.0, 0, 0), yaw=0.0)
    A.anchor("chain_right", (2.0, 0, 0), yaw=0.0)
    return A


def signpost():
    """A signpost at a fork: a post with three arm boards (the place names are decals on them: ROADS_DESIGN 6), a little
    roof, a stone at its foot."""
    A = assetlib.Asset("cwe_signpost", height=3.6)
    A.beam("beam", (0, 0, -0.9), (0, 0, 3.2), t=0.16, lod=3)
    for k, (a, z) in enumerate(((0.2, 2.6), (2.3, 2.25), (4.1, 1.9))):
        dx, dy = math.cos(a), math.sin(a)
        A.box("sign", 1.1, 0.05, 0.24, at=(0.62 * dx, 0.62 * dy, z), rz=a, lod=2)
        A.cone("sign", 0.17, 0.2, at=(1.22 * dx, 1.22 * dy, z + 0.02), r_top=0.0, segments=3, lod=1)
        A.anchor(f"board_{k + 1}", (0.62 * dx, 0.62 * dy, z + 0.12), yaw=a)
    A.prism_roof("plank", 0.5, 0.36, 0.22, at=(0, 0, 3.2), over=0.05, thick=0.05, lod=1)
    A.box("rock", 0.6, 0.5, 0.35, at=(0.25, -0.2, 0), rz=0.4, lod=1)
    A.hull_box(0.2, 0.2, 3.2)
    A.footprint = [[-0.3, -0.3], [0.3, -0.3], [0.3, 0.3], [-0.3, 0.3]]
    return A


# ---- the trading post ------------------------------------------------------------------------------------------------------

def trading_post():
    """A trading post: a timber storehouse on stilts with a loading porch, three market stalls under awnings, a
    weighing beam, goods (crates, sacks, barrels), a corral for traders' beasts, a fenced lot."""
    A = assetlib.Asset("cwe_trading_post", height=8.0)
    # the storehouse: a raised plank building, a porch
    for x in (-5.5, -2.0, 1.5, 5.0):
        for y in (4.0, 10.0):
            A.cyl("log", 0.2, 1.8, at=(x, y, -1.0), verts=8, lod=2)
    A.box("plank", 12, 7, 3.4, at=(-0.25, 7.0, 0.8), lod=3)
    A.prism_roof("thatch", 12, 7, 2.6, at=(-0.25, 7.0, 4.2), over=0.6, thick=0.35, lod=3)
    A.box("plank", 12, 2.0, 0.12, at=(-0.25, 2.5, 0.8), lod=2)
    for k in range(4):
        A.box("plank", 2.0, 0.32, 0.2 * (k + 1), at=(3.5, 1.0 - k * 0.32, 0), lod=1)
    _door(A, -2.5, 3.47, w=2.0, h=2.4)
    _door(A, 1.5, 3.47, w=2.0, h=2.4)
    # three stalls under awnings
    for i, x in enumerate((-7.5, -1.5, 4.5)):
        A.box("plank", 3.0, 1.2, 0.95, at=(x, -4.0, 0), lod=2)
        for sx in (-1.5, 1.5):
            for sy in (-4.6, -2.6):
                A.beam("beam", (x + sx, sy, -0.5), (x + sx, sy, 2.4 if sy > -3 else 2.0), t=0.1, lod=2)
        A.box("awning", 3.3, 2.4, 0.06, at=(x, -3.6, 2.1), rx=0.17, lod=3)
        for k in range(3):                                                         # goods on the counter
            A.box("cloth" if k == 1 else "plank", 0.6, 0.5, 0.35, at=(x - 0.9 + k * 0.9, -4.0, 0.95), lod=0)
    # the weighing beam
    A.beam("beam", (8.5, -1.0, -0.5), (8.5, -1.0, 2.6), t=0.16, lod=2)
    A.beam("beam", (7.5, -1.0, 2.5), (9.5, -1.0, 2.5), t=0.1, lod=1)
    A.cyl("iron", 0.3, 0.06, at=(7.6, -1.0, 1.3), verts=10, lod=0)
    A.beam("ship_rope", (7.6, -1.0, 1.36), (7.6, -1.0, 2.45), t=0.02, lod=0)
    # goods: crates, sacks, barrels
    for i, (x, y) in enumerate(((-8.0, 1.5), (-7.2, 1.0), (-7.6, 2.2), (6.8, 2.4), (7.5, 1.6))):
        if i < 3:
            A.box("plank", 0.8, 0.8, 0.7, at=(x, y, 0), rz=0.3 * i, lod=0)
        else:
            A.cyl("log", 0.33, 0.95, at=(x, y, 0), verts=10, lod=0)
    # the corral and the lot's fence
    for k in range(7):
        a = PI * (0.15 + 0.7 * k / 6)
        x, y = 13.0 + 5.0 * math.cos(a + PI / 2), 2.0 + 5.0 * math.sin(a + PI / 2)
        A.beam("log", (x, y, -0.5), (x, y, 1.4), t=0.12, lod=2)
    A.cyl("log", 5.0, 0.12, at=(13.0, 2.0, 1.2), verts=16, lod=1)
    for (x0, y0, x1, y1) in ((-11, -8, 11, -8), (-11, -8, -11, 12), (-11, 12, 8, 12)):
        L = math.hypot(x1 - x0, y1 - y0)
        A.box("fence_wood", L, 0.08, 1.3, at=((x0 + x1) / 2, (y0 + y1) / 2, 0), rz=math.atan2(y1 - y0, x1 - x0), lod=2)
    A.hull_box(12, 7, 4.2, at=(-0.25, 7.0, 0))
    for x in (-7.5, -1.5, 4.5):
        A.hull_box(3.0, 1.2, 0.95, at=(x, -4.0, 0))
    A.footprint = [[-6.25, 3.5], [5.75, 3.5], [5.75, 10.5], [-6.25, 10.5]]
    A.anchor("passage_store", (-0.5, 2.0, 0.92), yaw=0.0)
    for i, x in enumerate((-7.5, -1.5, 4.5)):
        A.anchor(f"sp_trader_{i + 1}", (x, -3.0, 0), yaw=PI)
        A.anchor(f"use_stall_{i + 1}", (x, -5.2, 0), yaw=0.0)
    A.anchor("use_scales", (8.5, -2.0, 0))
    for k in range(4):
        A.anchor(f"sp_beast_{k + 1}", (13.0 + 2.0 * math.cos(k * 1.5), 2.0 + 2.0 * math.sin(k * 1.5), 0))
    return A


# ---- the fort kit ------------------------------------------------------------------------------------------------------------

def palisade_corner():
    """A palisade corner post cluster with a fighting platform (joins two fence_palisade runs at a right angle)."""
    A = assetlib.Asset("cwe_palisade_corner", height=5.6)
    for k in range(7):
        a = PI / 2 * k / 6
        x, y = 1.0 * math.cos(a) - 1.0, 1.0 * math.sin(a) - 1.0
        A.cyl("log", 0.16, 5.0, at=(x, y, -1.0), verts=8, lod=2)
        A.cone("log", 0.16, 0.4, at=(x, y, 4.0), r_top=0.0, segments=8, lod=0)
    A.cyl("log", 1.25, 5.0, at=(-1.0, -1.0, -1.0), verts=12, lod=(3, 3))
    A.box("plank", 2.0, 2.0, 0.1, at=(-1.4, -1.4, 2.4), lod=1)
    for (x, y) in ((-2.3, -2.3), (-0.5, -2.3), (-2.3, -0.5)):
        A.beam("beam", (x, y, -0.6), (x, y, 2.4), t=0.14, lod=2)
    A.hull_box(1.5, 1.5, 4.0, at=(-0.4, -0.4, 0))
    A.footprint = [[-1.2, -1.2], [0.4, -1.2], [0.4, 0.4], [-1.2, 0.4]]
    A.anchor("sp_guard", (-1.4, -1.4, 2.5))
    return A


def gate_tower():
    """A timber gate tower for a palisade: two storeys over a gate passage, a fighting gallery with a pent roof, the
    gate leaves, a ladder."""
    A = assetlib.Asset("cwe_gate_tower", height=10.5)
    W, D = 6.0, 5.0
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("log", (sx * W / 2, sy * D / 2, -1.0), (sx * W / 2, sy * D / 2, 8.0), t=0.36, lod=3)
    for sx in (-1, 1):                                                           # side walls of the passage (planks)
        A.box("plank", 0.14, D, 4.0, at=(sx * W / 2, 0, 0), lod=3)
    A.box("beam", W + 0.4, D + 0.4, 0.4, at=(0, 0, 4.0), lod=3)                  # the floor over the passage
    A.box("plank", W, D, 3.4, at=(0, 0, 4.4), lod=3)                              # the guard room
    for z in (4.6, 5.9):
        for x in (-1.8, 0.0, 1.8):
            A.box("beam", 0.3, 0.06, 0.7, at=(x, -D / 2 - 0.03, z), lod=1)        # loopholes
    A.box("plank", W + 1.6, D + 1.6, 0.12, at=(0, 0, 7.8), lod=2)                # the fighting gallery
    for side in range(4):
        a = side * PI / 2
        A.box("plank", (W if side % 2 == 0 else D) + 1.6, 0.06, 1.1, at=((W / 2 + 0.8) * math.sin(a) if side % 2 else 0, -(D / 2 + 0.8) * math.cos(a) if side % 2 == 0 else 0, 7.92), rz=a, lod=1)
    A.pyramid_roof("plank", W + 1.2, 2.2, at=(0, 0, 9.0), over=0.6, thick=0.18, lod=3)
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("beam", (sx * (W / 2 + 0.7), sy * (D / 2 + 0.7), 7.9), (sx * (W / 2 + 0.7), sy * (D / 2 + 0.7), 9.0), t=0.14, lod=2)
    for side in (-1, 1):                                                         # gate leaves, half open
        A.box("plank", 2.0, 0.14, 3.6, at=(side * 2.4, -D / 2 + 1.0, 0), rz=side * 1.1, lod=2)
    A.hull_box(0.4, D, 4.0, at=(-W / 2, 0, 0))
    A.hull_box(0.4, D, 4.0, at=(W / 2, 0, 0))
    A.hull_box(W + 0.4, D + 0.4, 3.8, at=(0, 0, 4.0))
    A.hull_box(W + 1.6, D + 1.6, 0.12, at=(0, 0, 7.8))
    A.footprint = [[-W / 2 - 0.3, -D / 2], [-W / 2 + 0.3, -D / 2], [-W / 2 + 0.3, D / 2], [-W / 2 - 0.3, D / 2]]
    A.anchor("gate_passage", (0, 0, 0))
    A.anchor("chain_left", (-W / 2 - 0.2, 0, 0), yaw=0.0)
    A.anchor("chain_right", (W / 2 + 0.2, 0, 0), yaw=0.0)
    A.anchor("sp_guard_1", (-1.5, 0, 7.92))
    A.anchor("sp_guard_2", (1.5, 0, 7.92))
    A.anchor("passage_guardroom", (W / 2 - 0.5, D / 2 + 0.6, 0))
    return A


def timber_keep():
    """A timber keep for the motte: a two-storey hall-tower of planks on a stone base, a hoarding gallery, a steep plank
    roof, an outside stair to its first-floor door."""
    A = assetlib.Asset("cwe_timber_keep", height=14.0)
    S = 8.0
    _footing(A, S + 0.6, S + 0.6)
    A.box("stone", S + 0.6, S + 0.6, 2.4, lod=3)
    A.box("plank", S, S, 6.0, at=(0, 0, 2.4), lod=3)
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("log", (sx * S / 2, sy * S / 2, 2.4), (sx * S / 2, sy * S / 2, 9.6), t=0.34, lod=2)
    for side in range(4):
        a = side * PI / 2
        A.box("plank", S + 1.4, 0.08, 1.4, at=((S / 2 + 0.7) * math.sin(a), -(S / 2 + 0.7) * math.cos(a), 8.4), rz=a, lod=2)
        for z in (4.5, 6.6):
            A.box("beam", 0.35, 0.06, 0.7, at=((S / 2 + 0.03) * math.sin(a), -(S / 2 + 0.03) * math.cos(a), z), rz=a, lod=1)
    A.box("plank", S + 1.4, S + 1.4, 0.12, at=(0, 0, 8.4), lod=2)
    A.pyramid_roof("plank", S + 0.6, 4.2, at=(0, 0, 9.8), over=0.9, thick=0.2, lod=3)
    for k in range(10):                                                            # the outside stair
        A.box("plank", 1.2, 0.4, 0.28 * (k + 1), at=(-2.5, -S / 2 - 0.6 - (9 - k) * 0.4, 0), lod=1)
    A.box("plank", 3.0, 1.4, 0.12, at=(-1.4, -S / 2 - 0.7, 2.75), lod=1)
    _door(A, -0.8, -S / 2 - 0.05, w=1.2, h=2.2)
    A.box("beam", 1.2, 0.1, 2.2, at=(-0.8, -S / 2 - 0.05, 2.8), lod=1)
    A.hull_box(S + 0.6, S + 0.6, 8.4)
    A.hull_box(S + 1.4, S + 1.4, 0.12, at=(0, 0, 8.4))
    A.footprint = [[-S / 2 - 0.3, -S / 2 - 0.3], [S / 2 + 0.3, -S / 2 - 0.3], [S / 2 + 0.3, S / 2 + 0.3], [-S / 2 - 0.3, S / 2 + 0.3]]
    A.anchor("stair_bottom", (-2.5, -S / 2 - 4.6, 0))
    A.anchor("passage_keep", (-0.8, -S / 2 - 0.7, 2.8), yaw=0.0)
    for k in range(4):
        a = k * PI / 2
        A.anchor(f"sp_guard_{k + 1}", ((S / 2 + 0.4) * math.sin(a), -(S / 2 + 0.4) * math.cos(a), 8.55), yaw=a)
    return A


def motte():
    """The motte: an earth mound 28 m across at its foot and 10 m on top, 5 m high, turf on its flanks (the world
    builder may stamp it into the terrain instead; this mesh is the stand-in)."""
    A = assetlib.Asset("cwe_motte", height=5.0)
    A.cone("earth", 14.0, 1.5, at=(0, 0, -1.5), r_top=14.0, segments=28, lod=3)
    A.cone("earth", 14.0, 5.0, at=(0, 0, 0), r_top=5.2, segments=28, lod=3)
    A.cone("moss", 14.05, 2.0, at=(0, 0, 0), r_top=11.2, segments=28, lod=1)
    A.hull_box(10.4, 10.4, 5.0)
    A.footprint = [[-5, -5], [5, -5], [5, 5], [-5, 5]]
    A.anchor("keep_seat", (0, 0, 5.0))
    return A


# ---- camp tents -------------------------------------------------------------------------------------------------------------

def tent(kind):
    """Camp tents by culture. Vlandia: a ridge (wall) tent and a round pavilion with a pennant. Battania: a low A-frame
    of hides. Sturgia: a wall tent on a log ridge. Khuzait: a ger. Aserai: a long, low goat-hair tent, open at the
    front."""
    A = assetlib.Asset(f"cwe_tent_{kind}", height=4.0)
    if kind == "vlandia":
        A.box("tent_cloth", 4.0, 3.2, 1.1, lod=3)
        A.prism_roof("tent_cloth", 4.0, 3.2, 1.3, at=(0, 0, 1.1), over=0.15, thick=0.05, lod=3)
        for x in (-2.15, 2.15):
            A.beam("beam", (x, 0, -0.3), (x, 0, 2.6), t=0.07, lod=1)
        for x in (-2.2, 0.0, 2.2):
            for side in (-1, 1):
                A.beam("rope", (x, side * 1.75, 1.1), (x, side * 3.0, 0), t=0.02, lod=0)
                A.beam("beam", (x, side * 3.0, -0.2), (x, side * 3.0, 0.25), t=0.05, lod=0)
        A.box("beam", 0.9, 0.06, 1.6, at=(0, -1.62, 0), lod=1)
        A.hull_box(4.0, 3.2, 2.2)
        A.footprint = [[-2, -1.6], [2, -1.6], [2, 1.6], [-2, 1.6]]
    elif kind == "pavilion":
        A.cyl("tent_cloth", 2.8, 1.6, verts=18, lod=3)
        A.cone("tent_cloth", 3.0, 2.0, at=(0, 0, 1.6), r_top=0.06, segments=18, lod=3)
        A.beam("beam", (0, 0, -0.3), (0, 0, 4.4), t=0.09, lod=2)
        A.box("awning", 0.04, 0.9, 0.45, at=(0, 0.47, 3.9), lod=0)
        for k in range(8):
            a = k * PI / 4
            A.beam("rope", (2.9 * math.cos(a), 2.9 * math.sin(a), 1.6), (4.2 * math.cos(a), 4.2 * math.sin(a), 0), t=0.02, lod=0)
        A.box("awning", 1.0, 0.06, 1.7, at=(0, -2.82, 0), lod=1)
        A.hull_box(4.8, 4.8, 2.4)
        A.footprint = [[-2.8, -2.8], [2.8, -2.8], [2.8, 2.8], [-2.8, 2.8]]
    elif kind == "battania":
        A.prism_roof("tent_pict", 3.6, 2.8, 1.8, over=0.15, thick=0.06, lod=3)
        A.gable_end("tent_pict", 2.8, 1.8, 0.05, at=(1.95, 0, 0), lod=3)
        for x in (-1.95, 1.95):
            A.beam("log", (x, -1.4, 0), (x, 0, 1.95), t=0.07, lod=1)
            A.beam("log", (x, 1.4, 0), (x, 0, 1.95), t=0.07, lod=1)
        A.beam("log", (-2.1, 0, 1.9), (2.1, 0, 1.9), t=0.07, lod=1)
        A.hull_box(3.6, 2.8, 1.5)
        A.footprint = [[-1.8, -1.4], [1.8, -1.4], [1.8, 1.4], [-1.8, 1.4]]
    elif kind == "sturgia":
        A.box("tent_cloth", 4.4, 3.0, 0.9, lod=3)
        A.prism_roof("tent_cloth", 4.4, 3.0, 1.5, at=(0, 0, 0.9), over=0.2, thick=0.05, lod=3)
        A.cyl("log", 0.12, 5.2, at=(-2.6, 0, 2.45), axis=(1, 0, 0), verts=8, lod=2)
        for x in (-2.4, 2.4):
            A.beam("log", (x, -0.5, -0.3), (x, 0, 2.5), t=0.1, lod=2)
            A.beam("log", (x, 0.5, -0.3), (x, 0, 2.5), t=0.1, lod=2)
        A.box("carpet", 1.6, 1.1, 0.03, at=(0, -2.3, 0.01), lod=0)
        A.hull_box(4.4, 3.0, 2.2)
        A.footprint = [[-2.2, -1.5], [2.2, -1.5], [2.2, 1.5], [-2.2, 1.5]]
    elif kind == "khuzait":
        A.cyl("felt", 3.0, 1.7, verts=20, lod=3)
        A.cone("felt", 3.12, 1.25, at=(0, 0, 1.7), r_top=0.45, segments=20, lod=3)
        A.cyl("beam", 0.5, 0.18, at=(0, 0, 2.9), verts=12, lod=1)
        A.box("cloth", 0.9, 0.1, 1.4, at=(0, -3.02, 0), lod=1)
        for z in (0.6, 1.35):
            A.cyl("rope", 3.03, 0.06, at=(0, 0, z), verts=20, lod=0)
        A.hull_box(5.4, 5.4, 2.9)
        A.footprint = [[-3, -3], [3, -3], [3, 3], [-3, 3]]
    else:   # aserai: the long, low black tent
        for x in (-3.0, 0.0, 3.0):
            for y in (-1.2, 1.2):
                A.beam("beam", (x, y, -0.3), (x, y, 1.9 if y > 0 else 1.6), t=0.07, lod=2)
        A.box("tent_pict", 6.4, 3.0, 0.06, at=(0, 0, 1.75), rx=0.1, lod=3)
        A.box("tent_pict", 6.4, 0.06, 1.8, at=(0, 1.5, 0), lod=3)                   # the back wall
        A.box("tent_pict", 0.06, 3.0, 1.6, at=(-3.2, 0, 0), lod=3)
        for x in (-3.2, 0.0, 3.2):
            for side in (-1, 1):
                A.beam("rope", (x, side * 1.5, 1.75), (x, side * 3.4, 0), t=0.02, lod=0)
        A.box("carpet", 4.0, 2.2, 0.03, at=(0, 0, 0.01), lod=0)
        A.hull_box(6.4, 0.1, 1.8, at=(0, 1.5, 0))
        A.footprint = [[-3.2, -1.5], [3.2, -1.5], [3.2, 1.5], [-3.2, 1.5]]
    A.anchor("passage_tent", (0, -2.0, 0), yaw=0.0)
    A.anchor("sp_sleeper", (0, 0.3, 0), yaw=0.0)
    return A


ASSETS_B = {
    "watermill_empire": (lambda: watermill("empire"), "roadside"),
    "watermill_vlandia": (lambda: watermill("vlandia"), "roadside"),
    "chapel_vlandia": (lambda: chapel("vlandia"), "roadside"),
    "chapel_sturgia": (lambda: chapel("sturgia"), "roadside"),
    "chapel_empire": (lambda: chapel("empire"), "roadside"),
    "ferry": (ferry, "roadside"),
    "milestone": (milestone, "roadside"),
    "runestone": (runestone, "roadside"),
    "ovoo": (ovoo, "roadside"),
    "qubba": (qubba, "roadside"),
    "wayside_cross": (wayside_cross, "roadside"),
    "standing_stone": (standing_stone, "roadside"),
    "idol_sturgia": (idol_sturgia, "roadside"),
    "fence_wattle": (lambda: fence("wattle"), "fences"),
    "fence_plank": (lambda: fence("plank"), "fences"),
    "fence_rail": (lambda: fence("rail"), "fences"),
    "fence_drystone": (lambda: fence("drystone"), "fences"),
    "fence_palisade": (lambda: fence("palisade"), "fort"),
    "fence_hitching": (lambda: fence("hitching"), "fences"),
    "signpost": (signpost, "fences"),
    "trading_post": (trading_post, "trade"),
    "palisade_corner": (palisade_corner, "fort"),
    "gate_tower": (gate_tower, "fort"),
    "timber_keep": (timber_keep, "fort"),
    "motte": (motte, "fort"),
    "tent_vlandia": (lambda: tent("vlandia"), "camp"),
    "tent_pavilion": (lambda: tent("pavilion"), "camp"),
    "tent_battania": (lambda: tent("battania"), "camp"),
    "tent_sturgia": (lambda: tent("sturgia"), "camp"),
    "tent_khuzait": (lambda: tent("khuzait"), "camp"),
    "tent_aserai": (lambda: tent("aserai"), "camp"),
}
