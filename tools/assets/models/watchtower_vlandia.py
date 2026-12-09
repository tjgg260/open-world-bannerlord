"""The Vlandian timber watchtower (NEW_ASSETS.md 1.1, priority 3): production model, LOD0-LOD3, collision, anchors.

    "C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe" --background --factory-startup --python tools/assets/models/watchtower_vlandia.py -- <out dir> [--no-render]

Four tapered oak posts on stone pads, braced in three tiers; a plank fighting platform at 8 m behind a parapet of
upright boards with embrasures; a hipped thatch roof on the corner posts; a ladder through a hatch; an iron fire basket
for the beacon variant. The front (the ladder) faces -y. Origin: the ground at the tower's centre.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(args[0] if args else os.path.join(os.path.dirname(__file__), "out"))
RENDER = "--no-render" not in args

A = assetlib.Asset("cwe_watchtower_vlandia", height=13.8)
BASE, TOP = 2.05, 1.8          # post centres: half-spacing at the ground and at the platform
DECK, ROOF = 8.0, 10.9         # platform deck and the roof's wall plate
PAD = 0.45


def post_xy(sx, sy, z):
    k = BASE + (TOP - BASE) * min(z, DECK) / DECK
    return (sx * k, sy * k)


corners = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
# stone pads and posts (posts taper to the deck, then rise straight to the roof)
for sx, sy in corners:
    A.box("stone", 0.95, 0.95, PAD + 1.0, at=(sx * BASE, sy * BASE, -1.0), lod=2, bevel=0.05)   # sunk 1 m: slopes
    A.beam("beam", (*post_xy(sx, sy, 0), PAD), (*post_xy(sx, sy, DECK), DECK), t=0.34, lod=3)
    A.beam("beam", (*post_xy(sx, sy, DECK), DECK), (*post_xy(sx, sy, DECK), ROOF + 0.15), t=0.28, lod=3)

# girts (horizontal) and X braces between them, three tiers
tiers = [PAD + 0.25, 3.0, 5.6, DECK - 0.3]
for i in range(len(corners)):
    a, b = corners[i], corners[(i + 1) % 4]
    for z in tiers[1:]:
        A.beam("beam", (*post_xy(*a, z), z), (*post_xy(*b, z), z), t=0.2, lod=2)
    for z0, z1 in zip(tiers[:-1], tiers[1:]):
        A.beam("beam", (*post_xy(*a, z0), z0), (*post_xy(*b, z1), z1), t=0.15, lod=1)
        A.beam("beam", (*post_xy(*b, z0), z0), (*post_xy(*a, z1), z1), t=0.15, lod=0)

# the platform: joists, then deck boards across them leaving a hatch over the ladder; a slab for the coarse LODs
S = 2.6                         # the deck's half-size
for k in range(-2, 3):
    A.beam("beam", (k * 1.2, -S, DECK - 0.14), (k * 1.2, S, DECK - 0.14), t=0.2, t2=0.26, lod=1)
hatch_x, hatch_y = (-0.6, 0.35), (-S, -S + 1.0)
w, gap = 0.26, 0.015
y = -S
while y < S - 1e-3:
    y1 = min(S, y + w)
    yc = (y + y1) / 2
    if hatch_y[0] <= yc <= hatch_y[1]:
        # boards either side of the hatch
        A.box("plank", hatch_x[0] + S, y1 - y - gap, 0.06, at=((-S + hatch_x[0]) / 2, yc, DECK), lod=1)
        A.box("plank", S - hatch_x[1], y1 - y - gap, 0.06, at=((S + hatch_x[1]) / 2, yc, DECK), lod=1)
    else:
        A.box("plank", 2 * S, y1 - y - gap, 0.06, at=(0, yc, DECK), lod=1)
    y = y1
A.box("plank", 2 * S, 2 * S, 0.12, at=(0, 0, DECK - 0.06), lod=(2, 3))
A.box("beam", 1.0, 0.9, 0.05, at=(-0.1, -S + 0.5, DECK + 0.06), rx=-1.2, lod=0)   # the hatch lid, propped open

# the parapet: upright boards with embrasures, a top rail; walls for the coarse LODs
PH = 1.25
for side in range(4):
    ang = side * math.pi / 2
    cs, sn = math.cos(ang), math.sin(ang)
    x = -S
    k = 0
    while x < S - 1e-3:
        x1 = min(S, x + 0.24)
        xc = (x + x1) / 2
        k += 1
        h = PH if k % 6 != 0 else 0.55          # every sixth board stops low: an embrasure
        px, py = xc * cs - (-S) * sn, xc * sn + (-S) * cs
        A.box("plank", x1 - x - 0.012, 0.06, h, at=(px, py, DECK + 0.06), rz=ang, lod=1)
        x = x1
    A.beam("beam", (-S * cs + S * sn, -S * sn - S * cs, DECK + PH + 0.1), (S * cs + S * sn, S * sn - S * cs, DECK + PH + 0.1), t=0.14, lod=1)
    A.box("plank", 2 * S, 0.1, PH, at=(S * sn, -S * cs, DECK + 0.06), rz=ang, lod=(2, 3))

# wall plate and the hipped thatch roof, a finial
for i in range(4):
    a, b = corners[i], corners[(i + 1) % 4]
    A.beam("beam", (a[0] * TOP, a[1] * TOP, ROOF), (b[0] * TOP, b[1] * TOP, ROOF), t=0.22, lod=2)
A.pyramid_roof("thatch", 2 * TOP, 2.7, at=(0, 0, ROOF + 0.1), over=1.05, thick=0.32, lod=3)
A.beam("beam", (0, 0, ROOF + 2.5), (0, 0, ROOF + 3.05), t=0.16, lod=0)

# the ladder: two rails from the ground to the hatch, rungs every 0.32 m
lx0, lx1 = -0.55, 0.3
foot_y, top_y = -S - 0.9, -S + 0.55
for lx in (lx0, lx1):
    A.beam("beam", (lx, foot_y, 0), (lx, top_y, DECK + 0.9), t=0.08, t2=0.11, lod=1)
n = int((DECK + 0.6) / 0.32)
for i in range(1, n):
    f = i / n
    yy, zz = foot_y + (top_y - foot_y) * f, (DECK + 0.9) * f
    A.beam("beam", (lx0, yy, zz), (lx1, yy, zz), t=0.05, lod=0)

# the beacon's iron fire basket on a pole at the back corner, and a spear rack
A.beam("beam", (1.9, 1.9, DECK + 0.06), (1.9, 1.9, DECK + 2.3), t=0.12, lod=1)
A.cyl("iron", 0.32, 0.55, at=(1.9, 1.9, DECK + 2.3), verts=10, r2=0.55, lod=1)
for k in range(5):
    A.beam("beam", (-2.2 + k * 0.2, 2.35, DECK + 0.06), (-2.2 + k * 0.2, 2.3, DECK + 2.1), t=0.03, lod=0)
A.beam("beam", (-2.35, 2.35, DECK + 0.9), (-1.25, 2.35, DECK + 0.9), t=0.06, lod=0)

# collision: posts, platform, parapet, roof block (agents walk on the deck; the ladder is decor)
for sx, sy in corners:
    A.hull_box(0.5, 0.5, ROOF, at=(sx * 1.95, sy * 1.95, 0))
A.hull_box(2 * S, 2 * S, 0.12, at=(0, 0, DECK - 0.06))
for side in range(4):
    ang = side * math.pi / 2
    A.hull_box(2 * S, 0.15, PH, at=(S * math.sin(ang), -S * math.cos(ang), DECK + 0.06), rz=ang)
A.hull_box(2 * TOP + 1.2, 2 * TOP + 1.2, 1.2, at=(0, 0, ROOF + 0.2))
A.footprint = [[-2.6, -3.6], [2.6, -3.6], [2.6, 2.6], [-2.6, 2.6]]

# anchors: where people stand and what links to the game
A.anchor("ladder_bottom", (-0.12, foot_y - 0.5, 0), yaw=0.0)
A.anchor("ladder_top", (-0.12, -S + 1.3, DECK + 0.06), yaw=0.0)
A.anchor("sp_guard_1", (1.6, -1.6, DECK + 0.06), yaw=math.pi)
A.anchor("sp_guard_2", (-1.6, 1.6, DECK + 0.06), yaw=0.0)
A.anchor("beacon_fire", (1.9, 1.9, DECK + 2.6))
A.anchor("lookout_view", (0, 0, DECK + 1.7))

A.write(OUT, render=RENDER, beauty_cam={"direction": (1.0, -1.25, 0.32), "lens": 40, "fill": 1.3})
