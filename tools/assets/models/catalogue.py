"""The rest of the new building set (NEW_ASSETS.md 1, the priority order), as production models on native materials,
through assetlib (authored LOD0-3, box collision, anchors, FBX + runtime JSON, beauty renders).

    "C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe" --background --factory-startup --python tools/assets/models/catalogue.py -- <out dir> <asset|group|all> [...] [--no-render]

Groups: inns, towers, roadside, fences, trade, fort, camp (catalogue_b.py); beacons, relay, tolls, mills, work, special,
huts, props (catalogue_c.py); faith (catalogue_d.py). Assets: see ASSETS at the bottom. The Vlandian inn and
watchtower are their own scripts (inn_vlandia.py, watchtower_vlandia.py); the Aserai inn is native's caravanserai.
Every model: origin on the ground at its centre, +y its back (the road side, doors and fronts face -y), foundations
sunk 1 m for slopes.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(args[0]) if args else os.path.join(os.path.dirname(__file__), "out")
WANT = [a for a in args[1:] if not a.startswith("--")] or ["all"]
RENDER = "--no-render" not in args
# --editor=<AssetSources dir>: write only the editor import's FBX (<dir>/<name>/<name>.fbx, assetlib.write_editor_fbx)
EDITOR = next((a.split("=", 1)[1] for a in args if a.startswith("--editor=")), None)
PI = math.pi


def footing(A, sx, sy, at=(0, 0), key="stone"):
    A.box(key, sx, sy, 1.05, at=(at[0], at[1], -1.0), lod=3)


def rect_hull(A, sx, sy, h, at=(0, 0, 0), rz=0.0):
    A.hull_box(sx, sy, h, at=at, rz=rz)


def door(A, x, y, w=1.3, h=2.3, rz=0.0, key="beam", lod=1):
    A.box(key, w, 0.1, h, at=(x, y, 0), rz=rz, lod=lod)


def stone_wall_run(A, x0, y0, x1, y1, h, t=0.6, key="stone", coping="stone_dressed", lod=3):
    L = math.hypot(x1 - x0, y1 - y0)
    rz = math.atan2(y1 - y0, x1 - x0)
    c = ((x0 + x1) / 2, (y0 + y1) / 2)
    A.box(key, L, t, h, at=(c[0], c[1], 0), rz=rz, lod=lod)
    A.box(key, L, t, 1.0, at=(c[0], c[1], -1.0), rz=rz, lod=lod)
    if coping:
        A.box(coping, L + 0.05, t + 0.15, 0.16, at=(c[0], c[1], h), rz=rz, lod=1)
    A.hull_box(L, t, h, at=(c[0], c[1], 0), rz=rz)


def yurt(A, at=(0, 0), r=3.0, wall=1.7, lod=3):
    """A Khuzait ger: a felt drum, its roof cone up to the crown ring, a painted door."""
    x, y = at
    A.cyl("felt", r, wall, at=(x, y, 0), verts=20, lod=lod)
    A.cone("felt", r + 0.12, 1.25, at=(x, y, wall), r_top=0.45, segments=20, lod=lod)
    A.cyl("beam", 0.5, 0.18, at=(x, y, wall + 1.2), verts=12, lod=1)            # crown ring (toono)
    A.box("cloth", 0.9, 0.1, 1.4, at=(x, y - r - 0.02, 0), lod=1)                # painted door
    for k in range(6):                                                           # girth ropes
        z = 0.35 + k * 0.25
        if k in (1, 4):
            A.cyl("rope", r + 0.03, 0.06, at=(x, y, z), verts=20, lod=0)
    A.hull_box(2 * r * 0.9, 2 * r * 0.9, wall + 1.2, at=(x, y, 0))


def horse_line(A, x0, y0, x1, y1, posts=4, lod=1):
    for k in range(posts):
        f = k / (posts - 1)
        x, y = x0 + (x1 - x0) * f, y0 + (y1 - y0) * f
        A.beam("beam", (x, y, -0.6), (x, y, 1.5), t=0.14, lod=2)
    A.beam("rope", (x0, y0, 1.35), (x1, y1, 1.35), t=0.04, lod=lod)


# =====================================================================================================================
# inns
# =====================================================================================================================

def inn_empire():
    """The Empire mansio: a courtyard way station -- a tiled two-range building round a court (rendered walls, a
    colonnade on the court side), an arched gate, a small domed bath house, a well."""
    A = assetlib.Asset("cwe_inn_empire", height=8.5)
    # north range (the guest hall, two storeys) and the east range (stables, one storey) round a 20 x 16 court
    A.box("empire_wall", 20, 7, 6.0, at=(0, 9.5, 0), lod=3)
    footing(A, 20.4, 7.4, (0, 9.5))
    A.prism_roof("tile", 20, 7, 2.1, at=(0, 9.5, 6.0), over=0.6, thick=0.25, lod=3)
    A.box("empire_wall", 7, 14, 3.6, at=(13.5, 0, 0), lod=3)
    footing(A, 7.4, 14.4, (13.5, 0))
    A.prism_roof("tile", 14, 7, 1.6, at=(13.5, 0, 3.6), rz=PI / 2, over=0.5, thick=0.22, lod=3)
    # the colonnade along the hall's court side: columns, an architrave, a lean-to tile roof
    for k in range(9):
        x = -9 + k * 2.25
        A.cyl("stone_dressed", 0.2, 3.0, at=(x, 5.0, 0), verts=10, lod=2)
        A.box("stone_dressed", 0.5, 0.5, 0.2, at=(x, 5.0, 3.0), lod=1)
    A.box("stone_dressed", 20.2, 0.5, 0.35, at=(0, 5.0, 3.2), lod=2)
    A.box("tile", 20.6, 2.4, 0.15, at=(0, 4.9, 3.55), rx=-0.28, lod=3)
    # windows and doors (dark recesses) on the hall
    for k in range(6):
        x = -8 + k * 3.2
        A.box("beam", 0.8, 0.08, 1.1, at=(x, 5.97, 4.2), lod=1)
        if k % 2 == 0:
            door(A, x + 1.6, 5.97)
    # the court's south wall with an arched gate, the west wall
    stone_wall_run(A, -10, -8, -2, -8, 3.0, key="empire_wall", coping="tile")
    stone_wall_run(A, 2, -8, 10, -8, 3.0, key="empire_wall", coping="tile")
    stone_wall_run(A, -10, -8, -10, 6, 3.0, key="empire_wall", coping="tile")
    for x in (-2.4, 2.4):
        A.box("brick", 0.9, 0.9, 4.2, at=(x, -8, 0), lod=3)
    A.box("brick", 5.7, 0.9, 0.9, at=(0, -8, 4.2), lod=3)                     # the course over the arch
    for k in range(9):                                                          # the arch: voussoirs on a semicircle
        a = PI * (k + 0.5) / 9
        A.box("brick", 0.55, 0.9, 0.32, at=(1.95 * math.cos(a), -8, 2.25 + 1.95 * math.sin(a) - 0.16), ry=-(a - PI / 2), lod=1)
    # the bath house: a small drum with a dome, in the court's south-west corner
    A.cyl("brick", 2.6, 3.0, at=(-6.5, -4.5, 0), verts=18, lod=3)
    A.dome("tile", 2.75, at=(-6.5, -4.5, 3.0), rz_scale=0.75, segments=18, lod=3)
    A.box("brick", 0.6, 0.6, 2.2, at=(-6.5, -1.6, 3.0), lod=1)                 # the furnace flue
    # the well, a trough, amphorae
    A.cyl("stone_dressed", 0.75, 0.8, at=(3.0, -1.0, 0), verts=14, lod=1)
    A.beam("beam", (2.3, -1.0, 0.8), (2.3, -1.0, 2.3), t=0.12, lod=0)
    A.beam("beam", (3.7, -1.0, 0.8), (3.7, -1.0, 2.3), t=0.12, lod=0)
    A.beam("beam", (2.2, -1.0, 2.25), (3.8, -1.0, 2.25), t=0.12, lod=0)
    A.box("stone_dressed", 3.0, 0.8, 0.7, at=(9.6, -4.0, 0), lod=0)
    for i in range(4):
        A.cone("tile", 0.25, 0.9, at=(6.0 + i * 0.6, 4.4, 0), r_top=0.12, segments=10, lod=0)
    rect_hull(A, 20, 7, 6.0, at=(0, 9.5, 0))
    rect_hull(A, 7, 14, 3.6, at=(13.5, 0, 0))
    rect_hull(A, 5.4, 5.4, 4.5, at=(-6.5, -4.5, 0))
    A.footprint = [[-10.3, 6], [10, 6], [10, 13.2], [-10.3, 13.2]]
    A.anchor("passage_taproom", (-4.8, 5.4, 0), yaw=PI)
    A.anchor("passage_rooms", (1.6, 5.4, 0), yaw=PI)
    A.anchor("passage_bath", (-6.5, -1.7, 0), yaw=PI)
    A.anchor("gate", (0, -8, 0))
    A.anchor("sp_innkeeper", (-3.0, 4.0, 0), yaw=PI)
    for k in range(5):
        A.anchor(f"sp_horse_{k + 1}", (12.0, -5.5 + k * 2.6, 0), yaw=-PI / 2)
    A.anchor("use_well", (3.0, -2.0, 0))
    return A


def inn_sturgia():
    """The Sturgian posting house: a two-storey log house on a stone footing with an upper gallery, a steep plank roof
    with carved ridge ends, a log stable and a plank-fenced yard."""
    A = assetlib.Asset("cwe_inn_sturgia", height=11.5)
    W, D = 14.0, 10.0
    footing(A, W + 0.6, D + 0.6)
    A.box("stone", W + 0.6, D + 0.6, 0.6, at=(0, 0, 0), lod=3)
    # log walls: stacked logs for LOD0-1, a solid block beyond
    for z in [0.6 + k * 0.34 for k in range(17)]:
        for (x, y, L, rz) in ((0, -D / 2, W + 0.5, 0), (0, D / 2, W + 0.5, 0), (-W / 2, 0, D + 0.5, PI / 2), (W / 2, 0, D + 0.5, PI / 2)):
            ax = (math.cos(rz), math.sin(rz), 0)
            A.cyl("log_wall", 0.18, L, at=(x - ax[0] * L / 2, y - ax[1] * L / 2, z + 0.17), axis=ax, verts=8, lod=1)
    A.box("log_wall", W, D, 5.8, at=(0, 0, 0.6), lod=(2, 3))
    # the upper gallery along the front, on brackets
    A.box("nord_wood", W, 1.6, 0.14, at=(0, -D / 2 - 0.8, 3.4), lod=2)
    for k in range(8):
        x = -W / 2 + 0.3 + k * (W - 0.6) / 7
        A.beam("nord_wood", (x, -D / 2 - 1.5, 3.4), (x, -D / 2 - 1.5, 6.3), t=0.16, lod=1)
        A.beam("nord_wood", (x, -D / 2, 2.6), (x, -D / 2 - 1.5, 3.4), t=0.14, lod=0)
    A.beam("nord_wood", (-W / 2, -D / 2 - 1.5, 4.4), (W / 2, -D / 2 - 1.5, 4.4), t=0.1, lod=1)
    # windows with carved frames, the door
    for x in (-4.5, -1.5, 2.5, 5.0):
        A.box("nord_wood", 0.9, 0.14, 1.0, at=(x, -D / 2 - 0.12, 4.2), lod=1)
        A.box("nord_wood", 0.9, 0.14, 1.0, at=(x, -D / 2 - 0.12, 1.4), lod=1)
    door(A, 0.5, -D / 2 - 0.12, key="nord_wood")
    # the steep roof, its gable ends boarded, carved ridge boards
    A.prism_roof("nord_roof", W + 0.4, D + 1.6, 4.8, at=(0, -0.8, 6.4), over=0.7, thick=0.25, lod=3, ends=False)
    for x in (-W / 2 - 0.2, W / 2 + 0.2):
        A.gable_end("sturgia_wood", D + 1.6, 4.8, 0.16, at=(x, -0.8, 6.4), lod=3)
        A.beam("nord_wood", (x, -0.8, 11.0), (x, -0.8, 12.0), t=0.18, lod=0)
    A.box("stone", 1.2, 1.2, 13.0, at=(4.0, 2.0, 0), lod=3)                      # stove chimney
    # the log stable and the plank fence of the yard
    A.box("log_wall", 6, 12, 3.0, at=(12, -9, 0), lod=3)
    A.prism_roof("nord_roof", 12, 6, 2.0, at=(12, -9, 3.0), rz=PI / 2, over=0.5, thick=0.2, lod=3)
    for x in [-9 + k * 1.2 for k in range(16)]:
        A.box("fence_wood", 1.1, 0.08, 2.0, at=(x, -16, 0), lod=1)
    A.box("fence_wood", 19, 0.1, 2.0, at=(0.5, -16, 0), lod=(2, 3))
    A.box("fence_wood", 0.1, 11, 2.0, at=(-9, -10.5, 0), lod=3)
    rect_hull(A, W, D, 6.4, at=(0, 0, 0))
    rect_hull(A, W, 1.6, 0.3, at=(0, -D / 2 - 0.8, 3.3))
    rect_hull(A, 6, 12, 3.0, at=(12, -9, 0))
    rect_hull(A, 19, 0.2, 2.0, at=(0.5, -16, 0))
    A.footprint = [[-W / 2, -D / 2], [W / 2, -D / 2], [W / 2, D / 2], [-W / 2, D / 2]]
    A.anchor("passage_taproom", (0.5, -D / 2 - 0.8, 0), yaw=0.0)
    A.anchor("passage_rooms", (-3.0, -D / 2 - 1.6, 3.55), yaw=0.0)
    A.anchor("sp_innkeeper", (2.0, -D / 2 - 1.5, 0), yaw=PI)
    for k in range(4):
        A.anchor(f"sp_horse_{k + 1}", (10.5, -13.5 + k * 3, 0), yaw=PI / 2)
    return A


def inn_battania():
    """The Battanian hall-inn by a ford: a long low hall with a fieldstone footing course and wattle-and-daub walls
    under a deep thatch that comes nearly to the ground, a smoke hole, a round stone enclosure."""
    A = assetlib.Asset("cwe_inn_battania", height=8.6)
    L, W = 22.0, 8.0
    footing(A, L + 0.4, W + 0.4, key="fieldstone")
    A.box("fieldstone", L, W, 1.1, at=(0, 0, 0), lod=3)
    A.box("wattle", L - 0.4, W - 0.4, 1.6, at=(0, 0, 1.1), lod=3)
    for k in range(12):                                                          # the frame's posts in the wattle
        x = -L / 2 + 0.3 + k * (L - 0.6) / 11
        for y in (-W / 2 + 0.15, W / 2 - 0.15):
            A.box("beam", 0.22, 0.24, 1.6, at=(x, y, 1.1), lod=1)
    A.prism_roof("thatch_heavy", L, W, 5.6, at=(0, 0, 2.7), over=1.4, thick=0.55, lod=3, hip=3.0)
    A.box("thatch_heavy", 2.0, 1.0, 0.5, at=(2.0, 0, 8.2), lod=1)                # the smoke hole's hood
    # the porch at the front door
    A.box("beam", 2.6, 0.2, 0.2, at=(-3.0, -W / 2 - 1.6, 2.4), lod=1)
    for x in (-4.2, -1.8):
        A.beam("beam", (x, -W / 2 - 1.6, 0), (x, -W / 2 - 1.6, 2.5), t=0.2, lod=2)
    A.prism_roof("thatch_heavy", 3.2, 2.0, 1.1, at=(-3.0, -W / 2 - 0.8, 2.5), rz=0, over=0.3, thick=0.3, lod=2)
    door(A, -3.0, -W / 2 - 0.02, key="beam")
    # the round enclosure: a fieldstone wall, 34 m across, with a gap at the front
    R = 17.0
    segs = 28
    for k in range(segs):
        a0, a1 = 2 * PI * k / segs, 2 * PI * (k + 1) / segs
        am = (a0 + a1) / 2
        if abs(math.atan2(math.sin(am + PI / 2), math.cos(am + PI / 2))) < 0.12:
            continue                                                            # the gap facing -y
        x0, y0, x1, y1 = R * math.cos(a0), R * math.sin(a0), R * math.cos(a1), R * math.sin(a1)
        stone_wall_run(A, x0, y0, x1, y1, 1.4, t=0.9, key="fieldstone", coping="moss")
    rect_hull(A, L, W, 3.0, at=(0, 0, 0))
    rect_hull(A, L + 2, W + 2, 2.0, at=(0, 0, 3.0))
    A.footprint = [[-L / 2, -W / 2], [L / 2, -W / 2], [L / 2, W / 2], [-L / 2, W / 2]]
    A.anchor("passage_taproom", (-3.0, -W / 2 - 0.7, 0), yaw=0.0)
    A.anchor("gate", (0, -R, 0))
    A.anchor("sp_innkeeper", (-1.0, -W / 2 - 2.2, 0), yaw=PI)
    for k in range(4):
        A.anchor(f"sp_horse_{k + 1}", (-12 + k * 2.5, 8.5, 0), yaw=0.0)
    return A


def inn_khuzait():
    """The Khuzait yam station: a mud-brick post house with a flat roof and a parapet, two gers, horse lines and the
    station's horse-hair standard (sulde) on its pole."""
    A = assetlib.Asset("cwe_inn_khuzait", height=8.0)
    footing(A, 12.4, 7.4, key="mudbrick")
    A.box("mudbrick", 12, 7, 3.4, at=(0, 6, 0), lod=3)
    A.box("mudbrick", 12.4, 7.4, 0.5, at=(0, 6, 3.4), lod=3)                     # parapet course
    A.box("beam", 12.2, 7.2, 0.15, at=(0, 6, 3.3), lod=1)
    for k in range(9):                                                            # roof beam ends
        A.box("beam", 0.16, 0.6, 0.16, at=(-5.6 + k * 1.4, 2.4, 3.1), lod=0)
    door(A, -2.0, 2.45, key="cloth")
    for x in (1.5, 4.0):
        A.box("beam", 0.7, 0.1, 0.8, at=(x, 2.45, 1.6), lod=1)
    yurt(A, at=(-6.5, -4.0))
    yurt(A, at=(1.5, -6.0), r=3.4)
    horse_line(A, 6.0, -10.0, 13.0, -10.0, posts=5)
    horse_line(A, 6.0, -4.0, 13.0, -4.0, posts=5)
    A.beam("beam", (8.5, 2.0, -0.8), (8.5, 2.0, 7.5), t=0.14, lod=3)            # the sulde pole
    A.cone("cloth", 0.32, 0.7, at=(8.5, 2.0, 6.7), r_top=0.06, segments=10, lod=1)
    A.box("carpet", 2.4, 1.6, 0.04, at=(-6.5, -8.2, 0.02), lod=0)
    rect_hull(A, 12, 7, 3.9, at=(0, 6, 0))
    A.footprint = [[-6, 2.5], [6, 2.5], [6, 9.5], [-6, 9.5]]
    A.anchor("passage_taproom", (-2.0, 1.8, 0), yaw=0.0)
    A.anchor("passage_ger_1", (-6.5, -7.4, 0), yaw=0.0)
    A.anchor("passage_ger_2", (1.5, -9.8, 0), yaw=0.0)
    A.anchor("sp_station_master", (0.0, 1.2, 0), yaw=PI)
    for k in range(8):
        A.anchor(f"sp_horse_{k + 1}", (6.6 + (k % 4) * 1.8, -10.6 if k < 4 else -4.6, 0), yaw=PI / 2)
    return A


# =====================================================================================================================
# watchtowers
# =====================================================================================================================

def tower_empire():
    """The Empire burgus: a square stone tower on a plinth, slit windows, a door up a timber stair, a tiled pyramid
    roof over a timber gallery."""
    A = assetlib.Asset("cwe_watchtower_empire", height=15.0)
    S = 6.0
    footing(A, S + 1.0, S + 1.0, key="stone_dressed")
    A.box("stone_dressed", S + 1.0, S + 1.0, 0.6, at=(0, 0, 0), lod=3)
    A.box("stone", S, S, 11.0, at=(0, 0, 0.6), lod=3)
    A.box("brick", S + 0.15, S + 0.15, 0.3, at=(0, 0, 4.5), lod=1)               # brick lacing courses
    A.box("brick", S + 0.15, S + 0.15, 0.3, at=(0, 0, 8.5), lod=1)
    for side in range(4):
        a = side * PI / 2
        for z in (5.5, 9.2):
            A.box("beam", 0.25, 0.1, 1.0, at=((S / 2 + 0.01) * math.sin(a), -(S / 2 + 0.01) * math.cos(a), z), rz=a, lod=1)
    door(A, 0, -S / 2 - 0.03, w=1.1, h=2.0, key="beam")
    A.box("beam", 1.1, 0.1, 2.0, at=(0, -S / 2 - 0.03, 2.6), lod=1)
    for k in range(9):                                                            # timber stair up to the door
        A.box("plank", 1.1, 0.35, 0.28 * (k + 1), at=(-1.4, -S / 2 - 0.6 - (8 - k) * 0.35, 0), lod=1)
    A.box("plank", 3.0, 1.2, 0.12, at=(-0.4, -S / 2 - 0.6, 2.5), lod=1)
    # the gallery at the top: joists out, a plank deck and rail, posts to the roof
    A.box("plank", S + 1.6, S + 1.6, 0.15, at=(0, 0, 11.6), lod=2)
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("beam", (sx * (S / 2 + 0.7), sy * (S / 2 + 0.7), 11.75), (sx * (S / 2 + 0.7), sy * (S / 2 + 0.7), 13.4), t=0.2, lod=2)
    for side in range(4):
        a = side * PI / 2
        A.box("plank", S + 1.6, 0.06, 1.0, at=((S / 2 + 0.8) * math.sin(a), -(S / 2 + 0.8) * math.cos(a), 11.75), rz=a, lod=1)
    A.pyramid_roof("tile", S + 1.4, 2.6, at=(0, 0, 13.4), over=0.6, thick=0.22, lod=3)
    rect_hull(A, S, S, 11.6, at=(0, 0, 0))
    rect_hull(A, S + 1.6, S + 1.6, 0.15, at=(0, 0, 11.6))
    A.footprint = [[-3.5, -6.5], [3.5, -6.5], [3.5, 3.5], [-3.5, 3.5]]
    A.anchor("stair_bottom", (-1.4, -S / 2 - 3.9, 0))
    A.anchor("passage_tower", (0, -S / 2 - 0.4, 2.6), yaw=0.0)
    A.anchor("sp_guard_1", (S / 2 + 0.4, 0, 11.75), yaw=-PI / 2)
    A.anchor("sp_guard_2", (-S / 2 - 0.4, 0, 11.75), yaw=PI / 2)
    A.anchor("lookout_view", (0, -S / 2 - 0.4, 13.4))
    return A


def tower_sturgia():
    """The Sturgian log tower: a log crib to 4.5 m, an open timber stage, a plank parapet and a steep plank roof
    with a carved finial."""
    A = assetlib.Asset("cwe_watchtower_sturgia", height=15.5)
    S = 4.6
    footing(A, S + 0.6, S + 0.6, key="fieldstone")
    for k in range(13):                                                           # the crib: logs alternate by course
        z = k * 0.34 + 0.17
        L = S + 0.7
        if k % 2 == 0:
            for y in (-S / 2, S / 2):
                A.cyl("log_wall", 0.19, L, at=(-L / 2, y, z), axis=(1, 0, 0), verts=8, lod=1)
        else:
            for x in (-S / 2, S / 2):
                A.cyl("log_wall", 0.19, L, at=(x, -L / 2, z), axis=(0, 1, 0), verts=8, lod=1)
    A.box("log_wall", S, S, 4.4, at=(0, 0, 0), lod=(2, 3))
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("nord_wood", (sx * S / 2.3, sy * S / 2.3, 4.4), (sx * S / 2.3, sy * S / 2.3, 11.5), t=0.3, lod=3)
    for z0, z1 in ((4.6, 8.0),):
        for i in range(4):
            c = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
            a, b = c[i], c[(i + 1) % 4]
            A.beam("nord_wood", (a[0] * S / 2.3, a[1] * S / 2.3, z0), (b[0] * S / 2.3, b[1] * S / 2.3, z1), t=0.15, lod=1)
            A.beam("nord_wood", (b[0] * S / 2.3, b[1] * S / 2.3, z0), (a[0] * S / 2.3, a[1] * S / 2.3, z1), t=0.15, lod=0)
    A.box("nord_wood", S + 1.0, S + 1.0, 0.15, at=(0, 0, 8.2), lod=3)
    for side in range(4):
        a = side * PI / 2
        A.box("sturgia_wood", S + 1.0, 0.1, 1.2, at=((S / 2 + 0.5) * math.sin(a), -(S / 2 + 0.5) * math.cos(a), 8.35), rz=a, lod=3)
    A.pyramid_roof("nord_roof", S, 4.2, at=(0, 0, 11.5), over=1.1, thick=0.22, lod=3)
    A.beam("nord_wood", (0, 0, 15.5), (0, 0, 16.3), t=0.14, lod=0)
    for k in range(12):                                                           # ladder through the crib's top
        A.beam("nord_wood", (-0.4, -S / 2 - 0.5 + k * 0.03, k * 0.7), (0.4, -S / 2 - 0.5 + k * 0.03, k * 0.7), t=0.05, lod=0)
    for x in (-0.4, 0.4):
        A.beam("nord_wood", (x, -S / 2 - 0.5, 0), (x, -S / 2 - 0.15, 8.3), t=0.08, lod=1)
    rect_hull(A, S, S, 4.4)
    rect_hull(A, S + 1.0, S + 1.0, 0.15, at=(0, 0, 8.2))
    for side in range(4):
        a = side * PI / 2
        rect_hull(A, S + 1.0, 0.12, 1.2, at=((S / 2 + 0.5) * math.sin(a), -(S / 2 + 0.5) * math.cos(a), 8.35), rz=a)
    A.footprint = [[-2.8, -3.4], [2.8, -3.4], [2.8, 2.8], [-2.8, 2.8]]
    A.anchor("ladder_bottom", (0, -S / 2 - 1.0, 0))
    A.anchor("sp_guard_1", (1.4, -1.4, 8.35), yaw=PI)
    A.anchor("sp_guard_2", (-1.4, 1.4, 8.35), yaw=0.0)
    A.anchor("lookout_view", (0, 0, 10.0))
    return A


def tower_battania():
    """The Battanian round tower (broch-like): a dry fieldstone drum with a batter, a low door, a few lights, a conical
    thatch roof."""
    A = assetlib.Asset("cwe_watchtower_battania", height=13.0)
    A.cone("fieldstone", 4.0, 1.0, at=(0, 0, -1.0), r_top=4.0, segments=20, lod=3)
    A.cone("fieldstone", 4.0, 9.0, at=(0, 0, 0), r_top=3.3, segments=20, lod=3)   # battered drum
    A.cyl("moss", 4.05, 0.5, at=(0, 0, 0), verts=20, lod=1)
    door(A, 0, -3.95, w=1.1, h=1.9, key="beam")
    for (a, z) in ((0.6, 4.5), (2.4, 6.2), (4.0, 7.6)):
        r = 4.0 - 0.7 * z / 9
        A.box("beam", 0.5, 0.1, 0.8, at=(r * math.sin(a), -r * math.cos(a), z), rz=a, lod=1)
    A.cone("thatch_heavy", 3.9, 3.6, at=(0, 0, 9.0), r_top=0.2, segments=20, lod=3)
    A.cyl("beam", 0.18, 0.7, at=(0, 0, 12.5), verts=8, lod=0)
    rect_hull(A, 7.2, 7.2, 9.0)
    A.footprint = [[-4, -4], [4, -4], [4, 4], [-4, 4]]
    A.anchor("passage_tower", (0, -4.6, 0), yaw=0.0)
    A.anchor("lookout_view", (0, -3.4, 8.5))
    return A


def tower_khuzait():
    """The Khuzait lookout: four poles lashed into a tapering frame, a small platform at 6.5 m, a felt canopy, a
    ladder, a horse-hair standard."""
    A = assetlib.Asset("cwe_watchtower_khuzait", height=10.5)
    B, T, P = 2.4, 1.2, 6.5
    for sx in (-1, 1):
        for sy in (-1, 1):
            A.beam("beam", (sx * B, sy * B, -0.8), (sx * T, sy * T, P + 2.2), t=0.18, lod=3)
    for z in (2.0, 4.4):
        k = B + (T - B) * (z + 0.8) / (P + 3.0)
        for i in range(4):
            c = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
            a, b = c[i], c[(i + 1) % 4]
            A.beam("rope", (a[0] * k, a[1] * k, z), (b[0] * k, b[1] * k, z), t=0.06, lod=1)
    A.box("plank", 2 * T + 0.8, 2 * T + 0.8, 0.12, at=(0, 0, P), lod=3)
    for side in range(4):
        a = side * PI / 2
        A.beam("beam", ((T + 0.4) * (math.sin(a) - math.cos(a)), (T + 0.4) * (-math.cos(a) - math.sin(a)), P + 1.0),
               ((T + 0.4) * (math.sin(a) + math.cos(a)), (T + 0.4) * (-math.cos(a) + math.sin(a)), P + 1.0), t=0.07, lod=1)
    A.cone("felt", T + 0.9, 1.4, at=(0, 0, P + 2.2), r_top=0.1, segments=12, lod=3)
    for k in range(10):
        A.beam("beam", (-0.35, -B - 0.5 + k * 0.12, k * 0.65), (0.35, -B - 0.5 + k * 0.12, k * 0.65), t=0.05, lod=0)
    for x in (-0.35, 0.35):
        A.beam("beam", (x, -B - 0.5, 0), (x, -T - 0.2, P), t=0.07, lod=1)
    A.beam("beam", (T, T, P + 2.2), (T + 0.3, T + 0.3, P + 4.2), t=0.06, lod=1)
    A.cone("cloth", 0.18, 0.5, at=(T + 0.3, T + 0.3, P + 3.7), r_top=0.03, segments=8, lod=0)
    rect_hull(A, 2 * T + 0.8, 2 * T + 0.8, 0.12, at=(0, 0, P))
    for sx in (-1, 1):
        for sy in (-1, 1):
            rect_hull(A, 0.3, 0.3, P, at=(sx * (B + T) / 2, sy * (B + T) / 2, 0))
    A.footprint = [[-2.6, -3.0], [2.6, -3.0], [2.6, 2.6], [-2.6, 2.6]]
    A.anchor("ladder_bottom", (0, -B - 1.0, 0))
    A.anchor("sp_guard_1", (0.5, 0.5, P + 0.12), yaw=PI)
    A.anchor("lookout_view", (0, 0, P + 1.7))
    return A


# The rest of the set is in catalogue_b.py (roadside, fences, trade, fort, camp), imported below.
from catalogue_b import ASSETS_B  # noqa: E402
from catalogue_c import ASSETS_C  # noqa: E402
from catalogue_d import ASSETS_D  # noqa: E402

ASSETS = {
    "inn_empire": inn_empire, "inn_sturgia": inn_sturgia, "inn_battania": inn_battania, "inn_khuzait": inn_khuzait,
    "tower_empire": tower_empire, "tower_sturgia": tower_sturgia, "tower_battania": tower_battania, "tower_khuzait": tower_khuzait,
}
GROUPS = {"inns": [k for k in ASSETS if k.startswith("inn_")], "towers": [k for k in ASSETS if k.startswith("tower_")]}
for name, (fn, group) in list(ASSETS_B.items()) + list(ASSETS_C.items()) + list(ASSETS_D.items()):
    ASSETS[name] = fn
    GROUPS.setdefault(group, []).append(name)

CAMS = {
    "inn_battania": {"direction": (0.9, -1.25, 0.6), "lens": 38, "fill": 0.75},
    "inn_empire": {"direction": (0.75, -1.25, 0.65), "lens": 38, "fill": 0.95},
}


def main():
    names = []
    for w in WANT:
        names += list(ASSETS) if w == "all" else GROUPS.get(w, [w])
    done = []
    for n in names:
        A = ASSETS[n]()
        if EDITOR:
            done.append(f"{A.name}: {A.write_editor_fbx(os.path.join(EDITOR, A.name, A.name + '.fbx'))}")
            continue
        counts = A.write(OUT, render=RENDER, beauty_cam=CAMS.get(n, {"direction": (1.0, -1.3, 0.45), "lens": 40, "fill": 1.15}))
        done.append(f"{A.name}: {counts}")
    print("CATALOGUE " + " | ".join(done))


main()
