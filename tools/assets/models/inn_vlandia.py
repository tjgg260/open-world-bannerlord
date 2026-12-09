"""The Vlandian coaching inn (NEW_ASSETS.md 1.1, priority 1): production model, LOD0-LOD3, collision, anchors.

    "C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe" --background --factory-startup --python tools/assets/models/inn_vlandia.py -- <out dir> [--no-render]

A two-storey hall (a rubble-stone ground floor, a jettied, timber-framed and plastered upper floor, a steep thatch
roof with framed gable ends and a stone chimney), a stable wing open to the yard, a walled yard with a gated arch, the
inn's hanging sign, a trough, benches and barrels. The road side (the gate and the hall's front) faces -y.

Interiors: the taproom door is the link to the Vlandian tavern interior pocket (native scene), the back door to the
upstairs rooms (a new pocket). Anchors carry the passages, the use points and the people's spots.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(args[0] if args else os.path.join(os.path.dirname(__file__), "out"))
RENDER = "--no-render" not in args

A = assetlib.Asset("cwe_inn_vlandia", height=12.8)

# ---- the hall ------------------------------------------------------------------------------------------------------
X0, X1, Y0, Y1 = -8.0, 8.0, 0.0, 9.0          # the ground floor's outer faces (front at Y0)
G, T = 3.4, 0.6                               # ground floor height, wall thickness
U = 3.0                                       # upper floor height
J = 0.45                                      # the jetty: the upper floor oversails the front by this much
W, L = X1 - X0, Y1 - Y0
cx, cy = (X0 + X1) / 2, (Y0 + Y1) / 2

# ground floor, stone, with its openings (door, windows), the same walls without openings for LOD2+
front_open = [(-2.0, 1.5, 0.0, 2.45), (-5.6, 1.0, 1.0, 2.1), (1.6, 1.0, 1.0, 2.1), (5.4, 1.0, 1.0, 2.1)]
back_open = [(3.0, 1.2, 0.0, 2.3), (-4.0, 0.9, 1.1, 2.0)]
side_open = [(0.0, 0.9, 1.1, 2.0)]
A.wall_with_openings("stone", W, G, T, front_open, at=(cx, Y0 + T / 2, 0), lod=1, reveal_key="beam")
A.wall_with_openings("stone", W, G, T, back_open, at=(cx, Y1 - T / 2, 0), rz=math.pi, lod=1, reveal_key="beam")
A.wall_with_openings("stone", L - 2 * T, G, T, side_open, at=(X0 + T / 2, cy, 0), rz=-math.pi / 2, lod=1, reveal_key="beam")
A.wall_with_openings("stone", L - 2 * T, G, T, side_open, at=(X1 - T / 2, cy, 0), rz=math.pi / 2, lod=1, reveal_key="beam")
A.box("stone", W, L, G, at=(cx, cy, 0), lod=(2, 3))
# the openings' dark insides (the door and shutters) at LOD0-1
for (x, w, sill, head) in front_open:
    A.box("beam", w, 0.08, head - sill, at=(cx + x, Y0 + T - 0.1, sill), lod=1)
for (x, w, sill, head) in back_open:
    A.box("beam", w, 0.08, head - sill, at=(cx - x, Y1 - T + 0.1, sill), lod=1)
A.box("stone_dressed", W + 0.3, L + 0.3, 0.35, at=(cx, cy, -0.05), lod=1)          # plinth course
A.box("stone", W + 0.3, L + 0.3, 1.0, at=(cx, cy, -1.0), lod=3)                     # foundation, sunk 1 m (slopes)
A.box("stone", 0.7, 12.0, 1.0, at=(-11.0, -6.0, -1.0), lod=3)                     # yard wall footings
A.box("stone", 20.0, 0.7, 1.0, at=(-1.0, -12.0, -1.0), lod=3)
A.box("stone", 6.2, 11.8, 1.0, at=(12.0, -6.2, -1.0), lod=3)                         # the stable's footing
A.box("stone_dressed", 2.0, 1.1, 0.22, at=(cx - 2.0, Y0 - 0.5, 0), lod=0)            # the door step

# the jetty's joist ends along the front, a bressumer beam across them
for k in range(17):
    x = X0 + 0.5 + k * (W - 1.0) / 16
    A.box("beam", 0.16, J + 0.2, 0.22, at=(x, Y0 - J / 2 + 0.05, G - 0.22), lod=0)
A.box("beam", W + 0.2, 0.26, 0.28, at=(cx, Y0 - J + 0.13, G - 0.05), lod=1)

# the upper floor: plaster panels between a timber frame (sill, studs, a mid rail, the wall plate, corner braces)
UY0 = Y0 - J
UL = Y1 - UY0
A.box("plaster", W + 0.2, UL, U, at=(cx, (UY0 + Y1) / 2, G), lod=3)


def frame_side(x0, y0, x1, y1, out, windows):
    """Timber framing on a wall face from (x0, y0) to (x1, y1) (z from G to G + U); `out` is the outward normal
    (nx, ny); windows: positions along the side (0..1) with a shutter."""
    dx, dy = x1 - x0, y1 - y0
    length = math.hypot(dx, dy)
    ux, uy = dx / length, dy / length
    off = 0.06
    ox, oy = out[0] * off, out[1] * off

    def p(s, z):
        return (x0 + ux * s + ox, y0 + uy * s + oy, z)

    A.beam("beam", p(0, G + 0.1), p(length, G + 0.1), t=0.2, lod=2)            # sill beam
    A.beam("beam", p(0, G + U - 0.1), p(length, G + U - 0.1), t=0.2, lod=2)    # wall plate
    A.beam("beam", p(0, G + 1.45), p(length, G + 1.45), t=0.14, lod=1)         # mid rail
    n = max(2, int(round(length / 1.05)))
    for i in range(n + 1):
        s = length * i / n
        A.beam("beam", p(s, G + 0.1), p(s, G + U - 0.1), t=0.16, lod=1 if 0 < i < n else 2)
    for s0, s1 in ((0.0, length * 1.5 / n), (length, length - length * 1.5 / n)):    # corner braces
        A.beam("beam", p(s0, G + 0.2), p(s1, G + 1.45), t=0.13, lod=0)
        A.beam("beam", p(s1, G + 1.45), p(s0, G + U - 0.2), t=0.13, lod=0)
    for f in windows:
        s = length * f
        A.box("beam", 0.95, 0.1, 0.9, at=(p(s, 0)[0], p(s, 0)[1], G + 1.6), rz=math.atan2(uy, ux), lod=1)


frame_side(X0 - 0.1, UY0, X1 + 0.1, UY0, (0, -1), [0.18, 0.39, 0.61, 0.82])
frame_side(X1 + 0.1, Y1, X0 - 0.1, Y1, (0, 1), [0.3, 0.7])
frame_side(X0 - 0.1, Y1, X0 - 0.1, UY0, (-1, 0), [0.5])
frame_side(X1 + 0.1, UY0, X1 + 0.1, Y1, (1, 0), [0.5])

# the roof: steep thatch, gable ends framed and plastered, a ridge, the chimney
RISE = 5.2
RZ = G + U
A.prism_roof("thatch", W + 0.2, UL, RISE, at=(cx, (UY0 + Y1) / 2, RZ), over=0.7, thick=0.4, lod=3, ends=False)
for x in (X0 - 0.1, X1 + 0.1):
    A.gable_end("plaster", UL, RISE, 0.2, at=(x, (UY0 + Y1) / 2, RZ), lod=3)
    A.beam("beam", (x, UY0, RZ), (x, (UY0 + Y1) / 2, RZ + RISE - 0.2), t=0.16, lod=1)
    A.beam("beam", (x, Y1, RZ), (x, (UY0 + Y1) / 2, RZ + RISE - 0.2), t=0.16, lod=1)
    A.beam("beam", (x, (UY0 + Y1) / 2, RZ), (x, (UY0 + Y1) / 2, RZ + RISE - 0.3), t=0.16, lod=0)
A.beam("thatch", (X0 - 0.8, (UY0 + Y1) / 2, RZ + RISE + 0.1), (X1 + 0.8, (UY0 + Y1) / 2, RZ + RISE + 0.1), t=0.5, t2=0.4, lod=2)
A.box("stone", 1.3, 1.1, RZ + RISE + 1.4, at=(4.2, 5.6, 0), lod=3)                  # chimney stack
A.box("stone_dressed", 1.5, 1.3, 0.25, at=(4.2, 5.6, RZ + RISE + 1.4), lod=1)

# the sign: an iron bracket from the front, a board hanging from it
A.beam("iron", (-3.6, UY0, G + 0.6), (-3.6, UY0 - 1.3, G + 0.6), t=0.06, lod=1)
A.beam("iron", (-3.6, UY0, G + 0.1), (-3.6, UY0 - 0.9, G + 0.6), t=0.04, lod=0)
A.box("plank", 0.08, 0.95, 0.75, at=(-3.6, UY0 - 1.0, G - 0.35), lod=1)

# ---- the stable wing (east of the yard, open to it) -----------------------------------------------------------------
SX0, SX1, SY0, SY1 = 9.0, 15.0, -12.0, -0.4
SH = 3.0
A.box("plank", 0.14, SY1 - SY0, SH, at=(SX1, (SY0 + SY1) / 2, 0), lod=3)            # back wall
A.box("plank", SX1 - SX0, 0.14, SH, at=((SX0 + SX1) / 2, SY0, 0), lod=3)            # ends
A.box("plank", SX1 - SX0, 0.14, SH, at=((SX0 + SX1) / 2, SY1, 0), lod=3)
for k in range(6):                                                                   # the open front's posts
    y = SY0 + 0.2 + k * (SY1 - SY0 - 0.4) / 5
    A.beam("beam", (SX0, y, 0), (SX0, y, SH), t=0.22, lod=2)
A.beam("beam", (SX0, SY0, SH - 0.1), (SX0, SY1, SH - 0.1), t=0.22, lod=2)
for k in range(1, 5):                                                                # stall partitions
    y = SY0 + k * (SY1 - SY0) / 5
    A.box("plank", SX1 - SX0 - 1.6, 0.08, 1.4, at=((SX0 + SX1) / 2 + 0.8, y, 0), lod=0)
    A.box("thatch", 1.4, 1.2, 0.5, at=(SX1 - 0.9, y - 1.1, 0), lod=0)               # hay in the rack
A.prism_roof("thatch", SY1 - SY0, SX1 - SX0, 2.5, at=((SX0 + SX1) / 2, (SY0 + SY1) / 2, SH), rz=math.pi / 2, over=0.6, thick=0.35, lod=3, ends=False)
for y in (SY0, SY1):
    A.gable_end("plank", SX1 - SX0, 2.5, 0.12, at=((SX0 + SX1) / 2, y, SH), rz=math.pi / 2, lod=3)

# ---- the yard: a stone wall with coping, a gated arch ----------------------------------------------------------------
WY, WX = -12.0, -11.0
WH = 2.3
GATE_X, GATE_W = -1.0, 3.4
A.box("stone", (GATE_X - GATE_W / 2) - WX, 0.6, WH, at=((WX + GATE_X - GATE_W / 2) / 2, WY, 0), lod=3)
A.box("stone", SX0 - (GATE_X + GATE_W / 2), 0.6, WH, at=((GATE_X + GATE_W / 2 + SX0) / 2, WY, 0), lod=3)
A.box("stone", 0.6, Y0 - WY, WH, at=(WX, (WY + Y0) / 2, 0), lod=3)
A.box("stone", 3.0, 0.6, WH, at=((WX + X0) / 2, Y0 + 0.3, 0), lod=3)               # closes the yard to the hall
for (sx, sy, l, rz) in (((WX + GATE_X - GATE_W / 2) / 2, WY, (GATE_X - GATE_W / 2) - WX, 0), ((GATE_X + GATE_W / 2 + SX0) / 2, WY, SX0 - (GATE_X + GATE_W / 2), 0),
                        (WX, (WY + Y0) / 2, Y0 - WY, math.pi / 2)):
    A.box("stone_dressed", l + 0.1, 0.75, 0.18, at=(sx, sy, WH), rz=rz, lod=1)     # coping
for x in (GATE_X - GATE_W / 2 - 0.45, GATE_X + GATE_W / 2 + 0.45):                 # gate piers
    A.box("stone_dressed", 0.9, 0.9, 3.4, at=(x, WY, 0), lod=3)
A.beam("beam", (GATE_X - GATE_W / 2 - 0.9, WY, 3.5), (GATE_X + GATE_W / 2 + 0.9, WY, 3.5), t=0.32, lod=2)
A.prism_roof("thatch", GATE_W + 2.2, 1.4, 0.8, at=(GATE_X, WY, 3.66), over=0.25, thick=0.2, lod=2)
for side in (-1, 1):                                                                 # gate leaves, open inwards
    hx = GATE_X + side * GATE_W / 2
    A.box("plank", GATE_W / 2 - 0.05, 0.1, 2.6, at=(hx - side * 0.2, WY + GATE_W / 4 + 0.2, 0), rz=side * math.pi / 2.2, lod=1)

# ---- yard props ------------------------------------------------------------------------------------------------------
A.box("plank", 3.2, 0.9, 0.75, at=(7.0, -5.0, 0), lod=0)                                 # the trough
A.box("beam", 2.0, 0.4, 0.45, at=(-5.6, Y0 - 0.9, 0), lod=0)                              # a bench by the door
for i, (x, y) in enumerate(((-7.2, -1.2), (-6.6, -1.5), (6.3, -1.0))):
    A.cyl("log", 0.33, 0.95, at=(x, y, 0), verts=10, lod=0)                               # barrels
A.box("thatch", 2.4, 1.8, 1.1, at=(13.2, -11.0, 0), lod=0)                                # hay stack in the stable
A.beam("log", (-9.0, -9.0, 0.45), (-6.0, -10.5, 0.45), t=0.35, lod=0)                     # a log by the wall

# ---- collision (boxes) and the navmesh blockers ------------------------------------------------------------------------
A.hull_box(W, L, G + U, at=(cx, cy, 0))
A.hull_box(W + 0.2, J, U, at=(cx, Y0 - J / 2, G))
A.hull_box(W + 1.0, UL + 1.0, RISE * 0.6, at=(cx, (UY0 + Y1) / 2, RZ))
A.hull_box(1.3, 1.1, RZ + RISE + 1.4, at=(4.2, 5.6, 0))
A.hull_box(0.2, SY1 - SY0, SH, at=(SX1, (SY0 + SY1) / 2, 0))
A.hull_box(SX1 - SX0, 0.2, SH, at=((SX0 + SX1) / 2, SY0, 0))
A.hull_box(SX1 - SX0, 0.2, SH, at=((SX0 + SX1) / 2, SY1, 0))
A.hull_box(SX1 - SX0 + 1.2, SY1 - SY0 + 1.2, 1.2, at=((SX0 + SX1) / 2, (SY0 + SY1) / 2, SH))
A.hull_box((GATE_X - GATE_W / 2) - WX, 0.6, WH, at=((WX + GATE_X - GATE_W / 2) / 2, WY, 0))
A.hull_box(SX0 - (GATE_X + GATE_W / 2), 0.6, WH, at=((GATE_X + GATE_W / 2 + SX0) / 2, WY, 0))
A.hull_box(0.6, Y0 - WY, WH, at=(WX, (WY + Y0) / 2, 0))
A.hull_box(3.0, 0.6, WH, at=((WX + X0) / 2, Y0 + 0.3, 0))
for x in (GATE_X - GATE_W / 2 - 0.45, GATE_X + GATE_W / 2 + 0.45):
    A.hull_box(0.9, 0.9, 3.4, at=(x, WY, 0))
A.hull_box(3.2, 0.9, 0.75, at=(7.0, -5.0, 0))
# footprint: the hall (the runtime's navmesh cut); the yard stays walkable
A.footprint = [[X0, Y0 - J], [X1, Y0 - J], [X1, Y1], [X0, Y1]]

# ---- anchors -------------------------------------------------------------------------------------------------------------
A.anchor("passage_taproom", (cx - 2.0, Y0 - 0.6, 0), yaw=0.0)         # -> the Vlandian tavern interior pocket
A.anchor("passage_rooms", (cx - 3.0, Y1 + 0.6, 0), yaw=math.pi)       # -> the upstairs rooms pocket (new)
A.anchor("sign", (-3.6, UY0 - 1.0, G - 0.35))
A.anchor("gate", (GATE_X, WY, 0), yaw=0.0)
A.anchor("sp_innkeeper", (cx - 3.2, Y0 - 1.2, 0), yaw=math.pi)
A.anchor("sp_stablehand", (7.0, -3.6, 0), yaw=math.pi / 2)
A.anchor("sp_guest_bench", (-5.6, Y0 - 0.9, 0.45), yaw=math.pi)
for k in range(5):
    A.anchor(f"sp_horse_{k + 1}", (SX0 + 3.0, SY0 + (k + 0.5) * (SY1 - SY0) / 5, 0), yaw=math.pi / 2)
A.anchor("use_trough", (7.0, -5.7, 0), yaw=0.0)
A.anchor("sp_cart", (-5.0, -7.0, 0), yaw=0.0)

A.write(OUT, render=RENDER, beauty_cam={"direction": (-0.55, -1.25, 0.55), "lens": 38, "fill": 1.05})
