"""catalogue.py's third part: the NEW_ASSETS.md pieces the first two left (placement.py's "not modelled yet" list and
NEW_ASSETS 1.1-1.3): the beacons, the Nord shore tower, the relay posts (the Vlandian alehouse, the Empire mutatio, the
Aserai well station), toll booths, the Vlandian post mill and the Aserai animal mill, working sites (charcoal clamp,
beehives, mine mouth, salt pans, olive press), the Empire bath house, the monastery, the zawiya, the Battanian beehive
cell, and prop sets for the workshop interiors (wine press, potter's wheel and kiln, tanning vats). Native first: native
has a Sturgian and a Battanian windmill (sturgia_windmill_a with sturgia_windmill_fan_a_open, battania_windmill), huts
(hut_a..d) and a loom (bd_weavery_loom_a), so none of those is made here.
Each function returns an assetlib.Asset; ASSETS_C maps a name to (function, group). Same conventions as the rest:
origin on the ground at the centre, fronts and doors toward -y, foundations sunk 1 m.

Moving parts: the windmill's sails are an asset of their own (cwe_windmill_sails: its origin on the windshaft, the sails
in the x-z plane, turning about y). A mill lists it in `moving` with the anchor it hangs on; CustomAssets attaches it
there and turns it. Effects: an anchor named fx_<kind> is where CustomAssets puts a native prefab of that kind
(fx_smoke: prt_smoke_flue_tall, a chimney; fx_smoulder: prt_outdoor_smoke_medium; fx_bees: detail_beehive_sound;
fx_well: detail_well_sound). Beacons have none: WildernessLife lights them when an enemy army is near."""
import math

import assetlib

PI = math.pi


def _footing(A, sx, sy, at=(0, 0), key="stone"):
    A.box(key, sx, sy, 1.05, at=(at[0], at[1], -1.0), lod=3)


def _door(A, x, y, w=1.2, h=2.2, rz=0.0, key="beam", z=0.0):
    A.box(key, w, 0.1, h, at=(x, y, z), rz=rz, lod=1)


def _window(A, x, y, z, w=0.7, h=0.8, rz=0.0, key="beam"):
    A.box(key, w, 0.08, h, at=(x, y, z), rz=rz, lod=1)


def _barrel(A, x, y, z=0.0, r=0.32, h=0.85, lod=1):
    A.cyl("plank", r, h, at=(x, y, z), verts=10, lod=lod)
    if lod >= 1:
        for f in (0.18, 0.82):
            A.cyl("iron", r + 0.015, 0.05, at=(x, y, z + h * f), verts=10, lod=0)


def _logpile(A, x, y, length=2.4, rows=3, rz=0.0, lod=1):
    """A stack of split logs along local x, `rows` high (a woodpile, a charcoal burner's cord)."""
    ux, uy = math.cos(rz), math.sin(rz)
    vx, vy = -uy, ux
    for k in range(rows):
        n = rows - k + 2
        for i in range(n):
            o = (i - (n - 1) / 2) * 0.27
            cx, cy = x + vx * o - ux * length / 2, y + vy * o - uy * length / 2
            A.cyl("log", 0.13, length, at=(cx, cy, 0.13 + k * 0.23), axis=(ux, uy, 0), verts=7, lod=lod)
    A.box("log", length, (rows + 2) * 0.27, rows * 0.23 + 0.05, at=(x, y, 0), rz=rz, lod=(lod + 1, 3))


def _ladder(A, x0, y0, z0, x1, y1, z1, w=0.8, key="beam", lod=1):
    """Two stiles and rungs every 0.3 m from (x0, y0, z0) to (x1, y1, z1), across local x."""
    L = math.dist((x0, y0, z0), (x1, y1, z1))
    for s in (-w / 2, w / 2):
        A.beam(key, (x0 + s, y0, z0), (x1 + s, y1, z1), t=0.08, lod=lod)
    n = int(L / 0.3)
    for k in range(1, n):
        f = k / n
        p = (x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, z0 + (z1 - z0) * f)
        A.beam(key, (p[0] - w / 2, p[1], p[2]), (p[0] + w / 2, p[1], p[2]), t=0.045, lod=0)


# ---- beacons ---------------------------------------------------------------------------------------------------------

def beacon_pyre():
    """A hill beacon (Battania's hill fire, and any culture without its own): a log pyre built crib-fashion in a ring of
    stones and topped with brushwood, a tar barrel and a woodpile, the watchman's wattle hut with a thatched roof."""
    A = assetlib.Asset("cwe_beacon_pyre", height=4.6)
    for k in range(14):
        a = 2 * PI * k / 14
        A.box("fieldstone", 0.9, 0.6, 0.55, at=(2.1 * math.cos(a), 2.1 * math.sin(a), -0.25), rz=a + PI / 2, lod=2)
    A.cyl("fieldstone", 2.4, 0.3, at=(0, 0, -0.05), verts=10, lod=(3, 3))
    for k in range(8):                                                              # the crib, shorter as it rises
        z = 0.13 + k * 0.25
        L = 3.0 - k * 0.2
        for s in (-1, 1):
            o = s * (L / 2 - 0.25)
            if k % 2 == 0:
                A.cyl("log", 0.13, L, at=(-L / 2, o, z), axis=(1, 0, 0), verts=7, lod=1)
            else:
                A.cyl("log", 0.13, L, at=(o, -L / 2, z), axis=(0, 1, 0), verts=7, lod=1)
    A.box("log", 2.6, 2.6, 2.1, rz=PI / 4, lod=(2, 3))
    A.cone("thatch", 1.2, 1.3, at=(0, 0, 2.05), r_top=0.15, segments=9, lod=3)     # brushwood
    hx, hy = 5.4, 2.6                                                               # the watchman's hut
    _footing(A, 3.1, 3.1, (hx, hy), key="fieldstone")
    A.box("wattle", 3.0, 3.0, 1.9, at=(hx, hy, 0), lod=3)
    for sx in (-1.5, 1.5):
        for sy in (-1.5, 1.5):
            A.beam("beam", (hx + sx, hy + sy, 0), (hx + sx, hy + sy, 1.95), t=0.16, lod=1)
    A.prism_roof("thatch", 3.0, 3.0, 1.7, at=(hx, hy, 1.9), over=0.45, thick=0.3, lod=3)
    _door(A, hx, hy - 1.53, w=0.9, h=1.75)
    _barrel(A, 2.6, -1.4)
    _logpile(A, 2.2, 3.4, length=2.2, rows=3, rz=0.2)
    A.hull_box(2.6, 2.6, 2.1, rz=PI / 4)
    A.hull_box(3.0, 3.0, 1.9, at=(hx, hy, 0))
    A.footprint = [[-2.6, -2.6], [7.0, -2.6], [7.0, 4.2], [-2.6, 4.2]]
    A.anchor("beacon_fire", (0, 0, 2.4))
    A.anchor("sp_watchman", (hx - 1.0, hy - 2.2, 0), yaw=PI)
    A.anchor("passage_hut", (hx, hy - 2.0, 0), yaw=PI)
    return A


def beacon_varda():
    """The Nord varða: a fieldstone cairn with a cone of logs stood on it, bound with withies and ready to light, and the
    watch's low stone shelter under a turf roof."""
    A = assetlib.Asset("cwe_beacon_varda", height=6.2)
    A.cone("fieldstone", 2.6, 1.6, at=(0, 0, -0.8), r_top=1.9, segments=12, lod=3)
    for k in range(10):
        a = 2 * PI * (k + 0.5) / 10
        A.box("fieldstone", 0.8, 0.55, 0.5, at=(2.35 * math.cos(a), 2.35 * math.sin(a), -0.1), rz=a, lod=1)
    n = 14
    for k in range(n):
        a = 2 * PI * k / n
        A.beam("log", (1.75 * math.cos(a), 1.75 * math.sin(a), 0.8), (0.1 * math.cos(a), 0.1 * math.sin(a), 6.0), t=0.17, lod=1)
    A.cone("log", 1.8, 5.2, at=(0, 0, 0.8), r_top=0.08, segments=8, lod=(2, 3))
    for z, r in ((2.0, 1.4), (3.6, 0.92)):
        A.cyl("rope", r, 0.08, at=(0, 0, z), verts=12, lod=0)
    sx, sy = 4.8, 1.6                                                               # the shelter
    for (x, y, w, d) in ((sx, sy + 1.25, 3.6, 0.6), (sx - 1.5, sy, 0.6, 3.1), (sx + 1.5, sy, 0.6, 3.1)):
        A.box("fieldstone", w, d, 1.4, at=(x, y, -0.4), lod=3)
    A.box("fieldstone", 1.0, 0.6, 1.4, at=(sx - 1.0, sy - 1.25, -0.4), lod=3)
    A.box("fieldstone", 1.0, 0.6, 1.4, at=(sx + 1.0, sy - 1.25, -0.4), lod=3)
    A.prism_roof("moss", 3.6, 3.1, 1.0, at=(sx, sy, 1.0), over=0.25, thick=0.35, lod=3)
    A.hull_box(3.4, 3.4, 1.0, at=(0, 0, -0.2))
    A.hull_box(1.6, 1.6, 5.0, at=(0, 0, 0.8))
    A.hull_box(3.6, 3.1, 1.4, at=(sx, sy, -0.4))
    A.footprint = [[-2.6, -2.6], [6.8, -2.6], [6.8, 3.4], [-2.6, 3.4]]
    A.anchor("beacon_fire", (0, 0, 2.6))
    A.anchor("sp_watchman", (sx, sy - 2.2, 0), yaw=PI)
    return A


def watchtower_nord():
    """The Nord shore tower: four tarred log posts on a fieldstone plinth, braced in two tiers, a plank platform at 8 m
    with a parapet, a steep gable roof whose bargeboards cross above the ridge as carved dragon heads; a ladder."""
    A = assetlib.Asset("cwe_watchtower_nord", height=15.2)
    S, P = 4.2, 8.0
    _footing(A, S + 0.9, S + 0.9, key="fieldstone")
    A.box("fieldstone", S + 0.7, S + 0.7, 0.6, lod=3)
    c = [(-1, -1), (1, -1), (1, 1), (-1, 1)]
    for sx, sy in c:
        A.cyl("log", 0.2, P + 2.6, at=(sx * S / 2, sy * S / 2, 0.6), verts=8, lod=3)
    for z0, z1 in ((0.8, 4.4), (4.4, P - 0.1)):
        for i in range(4):
            a, b = c[i], c[(i + 1) % 4]
            A.beam("nord_wood", (a[0] * S / 2, a[1] * S / 2, z0), (b[0] * S / 2, b[1] * S / 2, z1), t=0.15, lod=1)
            A.beam("nord_wood", (b[0] * S / 2, b[1] * S / 2, z0), (a[0] * S / 2, a[1] * S / 2, z1), t=0.15, lod=0)
    for i in range(4):                                                              # the girts between the tiers
        a, b = c[i], c[(i + 1) % 4]
        A.beam("nord_wood", (a[0] * S / 2, a[1] * S / 2, 4.4), (b[0] * S / 2, b[1] * S / 2, 4.4), t=0.2, lod=1)
    A.box("nord_wood", S + 1.3, S + 1.3, 0.16, at=(0, 0, P), lod=3)
    for k in range(5):                                                              # joist ends
        o = -S / 2 + k * S / 4
        A.box("nord_wood", 0.16, S + 1.5, 0.18, at=(o, 0, P - 0.18), lod=0)
    for side in range(4):
        a = side * PI / 2
        A.box("nord_roof", S + 1.3, 0.1, 1.1, at=((S / 2 + 0.65) * math.sin(a), -(S / 2 + 0.65) * math.cos(a), P + 0.16), rz=a, lod=3)
    R0, rise = P + 2.6 + 0.6, 3.0
    A.box("nord_wood", S + 0.5, S + 0.5, 0.22, at=(0, 0, R0 - 0.22), lod=1)         # wall plate
    A.prism_roof("nord_roof", S + 0.4, S + 0.4, rise, at=(0, 0, R0), over=0.6, thick=0.2, lod=3)
    hy = (S + 0.4) / 2 + 0.6
    for x in (-(S / 2 + 0.2 + 0.62), S / 2 + 0.2 + 0.62):                          # bargeboards crossing as dragon heads
        for s in (-1, 1):
            p0 = (x, s * hy, R0)
            p1 = (x, -s * 0.7, R0 + rise + 0.72)
            A.beam("nord_wood", p0, p1, t=0.1, t2=0.32, lod=2)
            A.box("nord_wood", 0.14, 0.55, 0.3, at=(x, -s * 0.95, R0 + rise + 0.6), rx=s * 0.5, lod=0)
    _ladder(A, 0, -S / 2 - 1.3, 0, 0, -S / 2 - 0.55, P + 0.3, key="nord_wood")
    A.hull_box(S + 0.7, S + 0.7, 0.6)
    A.hull_box(S + 1.3, S + 1.3, 0.16, at=(0, 0, P))
    for side in range(4):
        a = side * PI / 2
        A.hull_box(S + 1.3, 0.12, 1.1, at=((S / 2 + 0.65) * math.sin(a), -(S / 2 + 0.65) * math.cos(a), P + 0.16), rz=a)
    for sx, sy in c:
        A.hull_box(0.4, 0.4, P, at=(sx * S / 2, sy * S / 2, 0.6))
    A.footprint = [[-2.8, -3.6], [2.8, -3.6], [2.8, 2.8], [-2.8, 2.8]]
    A.anchor("ladder_bottom", (0, -S / 2 - 1.5, 0))
    A.anchor("sp_guard_1", (1.3, -1.3, P + 0.16), yaw=PI)
    A.anchor("sp_guard_2", (-1.3, 1.3, P + 0.16), yaw=0.0)
    A.anchor("beacon_fire", (1.5, 1.5, P + 0.16))
    A.anchor("lookout_view", (0, 0, P + 1.8))
    return A


# ---- relay posts -------------------------------------------------------------------------------------------------------

def alehouse_vlandia():
    """The Vlandian alehouse (the relay post): one storey 8 x 6 m of timber frame and daub on a stone sill, a hipped
    thatch roof, a lean-to stable for three horses at its east end, the alestake (a pole with a bush) over the door,
    a bench, a trough and barrels."""
    A = assetlib.Asset("cwe_alehouse_vlandia", height=7.0)
    L, W, H, z0 = 8.0, 6.0, 2.7, 0.5
    _footing(A, L + 0.3, W + 0.3)
    A.box("stone", L + 0.2, W + 0.2, z0, lod=3)
    A.box("plaster", L, W, H, at=(0, 0, z0), lod=3)
    for k in range(6):                                                              # the frame on the long walls
        x = -L / 2 + k * L / 5
        for y in (-W / 2 - 0.03, W / 2 + 0.03):
            A.box("beam", 0.16, 0.06, H, at=(x, y, z0), lod=1)
    for y in (-W / 2 - 0.04, W / 2 + 0.04):
        A.box("beam", L + 0.2, 0.08, 0.2, at=(0, y, z0 + H - 0.2), lod=1)
        A.box("beam", L + 0.2, 0.08, 0.16, at=(0, y, z0 + 1.1), lod=0)
        for k in range(5):
            x0 = -L / 2 + k * L / 5
            A.beam("beam", (x0 + 0.1, y, z0 + 1.1), (x0 + L / 5 - 0.1, y, z0 + H - 0.2), t=0.1, t2=0.06, lod=0)
    for x in (-L / 2 - 0.03, L / 2 + 0.03):
        for k in range(4):
            A.box("beam", 0.06, 0.16, H, at=(x, -W / 2 + k * W / 3, z0), lod=1)
    A.prism_roof("thatch", L, W, 3.2, at=(0, 0, z0 + H), over=0.7, thick=0.4, lod=3, hip=1.4)
    _door(A, -1.6, -W / 2 - 0.05, w=1.1, h=2.0, z=z0)
    for x in (0.9, 2.7, -3.2):
        _window(A, x, -W / 2 - 0.05, z0 + 1.2)
    A.box("beam", 0.2, 0.2, 0.25, at=(-1.6, -W / 2 - 0.4, 0.0), lod=1)            # the step
    # the alestake: a pole out from the wall over the door, a bush hung from its end
    A.beam("beam", (-1.0, -W / 2, z0 + 2.3), (-1.0, -W / 2 - 1.9, z0 + 2.45), t=0.1, lod=1)
    A.beam("rope", (-1.0, -W / 2 - 1.8, z0 + 2.45), (-1.0, -W / 2 - 1.8, z0 + 1.95), t=0.02, lod=0)
    A.cone("moss", 0.35, 0.7, at=(-1.0, -W / 2 - 1.8, z0 + 1.35), r_top=0.12, segments=8, lod=1)
    # the stable: a lean-to on the east end, open to the front
    sx0, sx1 = L / 2, L / 2 + 3.4
    for y in (-W / 2, 0.0, W / 2):
        A.beam("beam", (sx1, y, 0), (sx1, y, 2.2), t=0.16, lod=2)
    A.box("plank", 0.08, W, 2.1, at=(sx1, 0, 0), lod=3)                           # back (outer) wall
    A.box("plank", 3.4, 0.08, 1.4, at=((sx0 + sx1) / 2, W / 2, 0), lod=3)
    A.box("thatch", 3.9, W + 0.8, 0.25, at=((sx0 + sx1) / 2, 0, 2.55), ry=0.32, lod=3)
    for y in (-1.0, 1.0):
        A.box("plank", 2.2, 0.06, 1.2, at=(sx1 - 1.1, y, 0), lod=1)                # stall partitions
    A.box("plank", 0.5, W - 0.6, 0.5, at=(sx1 - 0.3, 0, 0.6), lod=1)             # the manger
    A.box("plank", 2.0, 0.55, 0.5, at=(sx1 - 0.6, -W / 2 - 1.2, 0), lod=1)       # the trough
    A.box("water", 1.85, 0.42, 0.02, at=(sx1 - 0.6, -W / 2 - 1.2, 0.45), lod=0)
    A.box("plank", 2.2, 0.38, 0.45, at=(-1.6 + 2.6, -W / 2 - 0.55, 0), lod=1)     # the bench
    _barrel(A, -3.6, -W / 2 - 0.6)
    _barrel(A, -3.0, -W / 2 - 0.9)
    _logpile(A, -L / 2 - 0.7, 1.0, length=2.0, rows=2, rz=PI / 2)
    A.hull_box(L + 0.2, W + 0.2, z0 + H)
    A.hull_box(0.12, W, 2.1, at=(sx1, 0, 0))
    A.hull_box(3.4, 0.12, 1.4, at=((sx0 + sx1) / 2, W / 2, 0))
    A.footprint = [[-4.2, -3.2], [7.5, -3.2], [7.5, 3.2], [-4.2, 3.2]]
    A.anchor("passage_taproom", (-1.6, -W / 2 - 0.7, 0), yaw=PI)
    A.anchor("sign", (-1.0, -W / 2 - 1.8, z0 + 1.6))
    A.anchor("sp_alewife", (-2.4, -W / 2 - 0.9, 0), yaw=PI)
    A.anchor("sp_guest_bench", (1.0, -W / 2 - 0.9, 0), yaw=PI)
    for k, y in enumerate((-2.0, 0.0, 2.0)):
        A.anchor(f"sp_horse_{k + 1}", (sx1 - 1.3, y, 0), yaw=-PI / 2)
    A.anchor("use_trough", (sx1 - 0.6, -W / 2 - 1.8, 0))
    return A


def relay_empire():
    """The Empire mutatio (a relay post): a single-storey house of rendered stone under red tile, a portico of five
    columns on the road side, a stable range behind with an open front, a stone trough and a mounting block."""
    A = assetlib.Asset("cwe_relay_empire", height=6.8)
    L, W, H = 10.0, 7.0, 3.6
    _footing(A, L + 0.3, W + 0.3)
    A.box("empire_wall", L, W, H, lod=3)
    A.box("stone_dressed", L + 0.25, W + 0.25, 0.45, lod=1)
    A.prism_roof("tile", L, W, 2.2, at=(0, 0, H), over=0.45, thick=0.2, lod=3)
    py = -W / 2 - 1.9                                                              # the portico
    for k in range(5):
        x = -L / 2 + 0.6 + k * (L - 1.2) / 4
        A.cyl("stone_dressed", 0.2, 2.9, at=(x, py, 0.25), verts=10, lod=2)
        A.box("stone_dressed", 0.5, 0.5, 0.25, at=(x, py, 0), lod=1)
    A.box("stone_dressed", L, 2.3, 0.25, at=(0, -W / 2 - 1.15, 0), lod=3)
    A.box("beam", L + 0.2, 0.3, 0.3, at=(0, py, 3.15), lod=2)
    A.box("tile", L + 0.6, 2.7, 0.18, at=(0, -W / 2 - 1.1, 3.3), rx=-0.2, lod=3)
    _door(A, 0, -W / 2 - 0.05, w=1.3, h=2.3)
    for x in (-3.2, 3.2):
        _window(A, x, -W / 2 - 0.05, 1.5, w=0.6, h=0.7)
    # the stable range behind, its open front toward the yard (+x)
    bx, by = 0.0, W / 2 + 3.6
    A.box("empire_wall", L, 0.5, 2.8, at=(bx, by + 2.0, 0), lod=3)
    A.box("empire_wall", 0.5, 4.5, 2.8, at=(-L / 2 + 0.25, by, 0), lod=3)
    for k in range(4):
        A.box("beam", 0.22, 0.22, 2.6, at=(-L / 2 + 2.5 + k * 2.4, by - 2.0, 0), lod=2)
    A.box("tile", L + 0.6, 5.0, 0.18, at=(bx, by, 2.75), rx=0.16, lod=3)
    for k in range(4):
        A.box("plank", 0.06, 3.4, 1.3, at=(-L / 2 + 1.4 + k * 2.4, by + 0.2, 0), lod=1)
    A.box("stone_dressed", 2.4, 0.7, 0.6, at=(L / 2 + 1.6, -1.0, 0), lod=2)       # trough
    A.box("water", 2.2, 0.5, 0.02, at=(L / 2 + 1.6, -1.0, 0.56), lod=0)
    A.box("stone_dressed", 0.8, 0.8, 0.5, at=(L / 2 + 1.0, -W / 2 - 2.6, 0), lod=1)    # mounting block
    A.box("stone_dressed", 0.5, 0.5, 0.25, at=(L / 2 + 1.0, -W / 2 - 3.15, 0), lod=0)
    A.hull_box(L, W, H)
    A.hull_box(L, 0.5, 2.8, at=(bx, by + 2.0, 0))
    A.hull_box(0.5, 4.5, 2.8, at=(-L / 2 + 0.25, by, 0))
    A.hull_box(2.4, 0.7, 0.6, at=(L / 2 + 1.6, -1.0, 0))
    A.footprint = [[-5.2, -5.6], [5.2, -5.6], [5.2, 9.0], [-5.2, 9.0]]
    A.anchor("passage_taproom", (0, -W / 2 - 0.6, 0), yaw=PI)
    A.anchor("sp_stationmaster", (1.6, -W / 2 - 1.4, 0), yaw=PI)
    A.anchor("sp_guest_bench", (-3.0, -W / 2 - 1.2, 0), yaw=PI)
    for k in range(4):
        A.anchor(f"sp_horse_{k + 1}", (-L / 2 + 1.4 + k * 2.4 + 1.2, by + 0.6, 0), yaw=PI)
    A.anchor("use_trough", (L / 2 + 1.6, -1.6, 0))
    return A


def well_station_aserai():
    """The Aserai well station: a whitewashed flat-roofed house with a parapet, a stone well with a shaduf (a sweep on a
    post, a stone counterweight), a trough, a shade of palm timber and fronds for the camels and their men."""
    A = assetlib.Asset("cwe_well_station_aserai", height=5.0)
    L, W, H = 6.0, 5.0, 3.0
    hx, hy = -3.5, 1.5
    _footing(A, L + 0.3, W + 0.3, (hx, hy), key="mudbrick")
    A.box("adobe", L, W, H, at=(hx, hy, 0), lod=3)
    A.box("adobe", L + 0.1, W + 0.1, 0.2, at=(hx, hy, H), lod=3)
    for (dx, dy, w, d) in ((0, -W / 2, L + 0.1, 0.25), (0, W / 2, L + 0.1, 0.25), (-L / 2, 0, 0.25, W), (L / 2, 0, 0.25, W)):
        A.box("adobe", w, d, 0.6, at=(hx + dx, hy + dy, H + 0.2), lod=2)
    for k in range(5):                                                              # roof beam ends
        A.cyl("log", 0.09, 0.4, at=(hx - L / 2 + 0.6 + k * 1.2, hy - W / 2 - 0.35, H - 0.25), axis=(0, 1, 0), verts=6, lod=0)
    _door(A, hx + 1.2, hy - W / 2 - 0.05, w=1.0, h=2.0)
    _window(A, hx - 1.5, hy - W / 2 - 0.05, 1.5, w=0.5, h=0.5)
    # the well and its shaduf
    A.cyl("stone_dressed", 1.0, 0.8, at=(2.5, -1.0, 0), verts=14, lod=3)
    A.cyl("water", 0.75, 0.02, at=(2.5, -1.0, 0.55), verts=14, lod=1)
    A.beam("log", (3.9, -1.0, 0), (3.9, -1.0, 2.6), t=0.22, lod=3)
    A.beam("log", (1.9, -1.0, 3.6), (7.0, -1.0, 2.0), t=0.12, lod=2)                # the sweep
    A.box("rock", 0.7, 0.6, 0.55, at=(6.8, -1.0, 1.55), lod=2)                     # its counterweight
    A.beam("rope", (2.05, -1.0, 3.55), (2.3, -1.0, 1.4), t=0.025, lod=0)
    A.cyl("plank", 0.2, 0.3, at=(2.3, -1.0, 1.1), verts=8, lod=0)
    A.box("stone_dressed", 3.0, 0.6, 0.55, at=(2.5, -3.0, 0), lod=2)              # the trough
    A.box("water", 2.8, 0.42, 0.02, at=(2.5, -3.0, 0.5), lod=0)
    # the palm shade
    sx, sy = 2.5, 3.4
    for dx in (-2.0, 2.0):
        for dy in (-1.6, 1.6):
            A.beam("log", (sx + dx, sy + dy, 0), (sx + dx, sy + dy, 2.6), t=0.2, lod=3)
    for dy in (-1.6, 1.6):
        A.beam("log", (sx - 2.2, sy + dy, 2.6), (sx + 2.2, sy + dy, 2.6), t=0.16, lod=1)
    A.box("thatch", 4.8, 3.8, 0.18, at=(sx, sy, 2.68), lod=3)
    A.box("carpet", 2.4, 1.6, 0.03, at=(sx, sy, 0.01), lod=0)
    for k in range(3):
        A.cyl("brick", 0.22, 0.6, at=(hx + 3.4, hy + 1.2 + k * 0.5, 0), verts=8, lod=0, r2=0.12)
    A.hull_box(L, W, H + 0.8, at=(hx, hy, 0))
    A.hull_box(2.0, 2.0, 0.8, at=(2.5, -1.0, 0))
    A.hull_box(3.0, 0.6, 0.55, at=(2.5, -3.0, 0))
    A.footprint = [[-6.6, -3.4], [5.0, -3.4], [5.0, 5.2], [-6.6, 5.2]]
    A.anchor("passage_house", (hx + 1.2, hy - W / 2 - 0.6, 0), yaw=PI)
    A.anchor("sp_keeper", (1.0, -2.0, 0), yaw=PI)
    A.anchor("use_well", (2.5, -2.2, 0))
    A.anchor("fx_well", (2.5, -1.0, 0.8))
    A.anchor("use_trough", (2.5, -3.7, 0))
    for k, x in enumerate((1.2, 3.8)):
        A.anchor(f"sp_camel_{k + 1}", (x, 3.4, 0), yaw=PI / 2)
    return A


# ---- tolls -----------------------------------------------------------------------------------------------------------
# The barrier stands raised (the pole up at 70 degrees on its pivot, the counterweight down): wilderness.py puts a toll
# 14 m off the road at a fort's gate or 30 m from a bridge, so a lowered pole would bar nothing. The pivot is an anchor
# (barrier_pivot, its yaw the lowered pole's direction) for a barrier that moves one day.

def _barrier(A, px, py, key_post="beam", key_weight="stone"):
    A.beam(key_post, (px, py, 0), (px, py, 1.25), t=0.24, lod=3)
    up = math.radians(70.0)
    a0 = (px, py - 0.25, 1.15)
    tip = (px, py - 0.25 - 6.0 * math.cos(up), 1.15 + 6.0 * math.sin(up))
    tail = (px, py - 0.25 + 0.9 * math.cos(up), 1.15 - 0.9 * math.sin(up))
    A.beam("beam", tail, tip, t=0.14, lod=2)
    A.box(key_weight, 0.45, 0.45, 0.45, at=(tail[0], tail[1], max(0.0, tail[2] - 0.3)), lod=2)
    A.beam(key_post, (px, py - 6.6, 0), (px, py - 6.6, 1.0), t=0.18, lod=2)      # the rest post across the way
    A.box(key_post, 0.35, 0.12, 0.12, at=(px, py - 6.6, 1.0), lod=0)
    A.anchor("barrier_pivot", (px, py - 0.25, 1.15), yaw=PI)


def toll_booth():
    """A timber toll booth: a plank hut 3 x 3 m on a stone footing with a counter at its window, a shingled roof, a
    counterweighted pole barrier (raised), a lantern on a post and a board for the tariff."""
    A = assetlib.Asset("cwe_toll_booth", height=4.6)
    _footing(A, 3.2, 3.2)
    A.box("stone", 3.2, 3.2, 0.3, lod=3)
    A.wall_with_openings("plank", 3.0, 2.2, 0.12, [(0.3, 1.1, 0.9, 1.8)], at=(0, -1.44, 0.3), lod=3, reveal_key="beam")
    A.box("plank", 3.0, 0.12, 2.2, at=(0, 1.44, 0.3), lod=3)
    A.box("plank", 0.12, 2.76, 2.2, at=(-1.44, 0, 0.3), lod=3)
    A.box("plank", 0.12, 2.76, 2.2, at=(1.44, 0, 0.3), lod=3)
    _door(A, 1.5, 0.3, w=0.9, h=1.9, rz=PI / 2, z=0.3)
    for sx in (-1.5, 1.5):
        for sy in (-1.5, 1.5):
            A.beam("beam", (sx, sy, 0.3), (sx, sy, 2.55), t=0.15, lod=1)
    A.box("plank", 1.3, 0.45, 0.06, at=(0.3, -1.65, 1.2), lod=1)                  # the counter
    A.prism_roof("nord_roof", 3.0, 3.0, 1.4, at=(0, 0, 2.5), over=0.5, thick=0.16, lod=3)
    _barrier(A, 2.4, -1.4)
    A.beam("beam", (-2.0, -1.9, 0), (-2.0, -1.9, 2.4), t=0.12, lod=2)              # the lantern post
    A.beam("beam", (-2.0, -1.9, 2.3), (-2.0, -2.4, 2.3), t=0.07, lod=1)
    A.box("iron", 0.22, 0.22, 0.32, at=(-2.0, -2.4, 1.92), lod=0)
    A.box("sign", 0.9, 0.06, 0.6, at=(-0.9, -1.56, 1.25), lod=0)                  # the tariff board
    A.hull_box(3.2, 3.2, 2.5)
    A.footprint = [[-1.6, -1.6], [1.6, -1.6], [1.6, 1.6], [-1.6, 1.6]]
    A.anchor("sp_tollman", (0.3, -2.1, 0), yaw=PI)
    A.anchor("use_counter", (0.3, -2.0, 0))
    A.anchor("passage_booth", (2.1, 0.3, 0), yaw=PI / 2)
    return A


def toll_empire():
    """The Empire customs post: a dressed-stone office 5 x 4 m under a hipped tile roof, its arched door and a barred
    window on the road, a stone barrier pier with the pole raised, a bench, an inscribed stele of the tariff."""
    A = assetlib.Asset("cwe_toll_empire", height=5.2)
    L, W, H = 5.0, 4.0, 3.0
    _footing(A, L + 0.3, W + 0.3)
    A.box("stone_dressed", L, W, H, lod=3)
    A.box("stone_dressed", L + 0.25, W + 0.25, 0.35, lod=1)
    A.box("stone_dressed", L + 0.2, W + 0.2, 0.25, at=(0, 0, H - 0.25), lod=1)
    A.prism_roof("tile", L, W, 1.6, at=(0, 0, H), over=0.4, thick=0.18, lod=3, hip=1.2)
    _door(A, -1.2, -W / 2 - 0.05, w=1.1, h=2.1)
    A.cyl("stone_dressed", 0.55, 0.12, at=(-1.2, -W / 2 - 0.06, 2.1), axis=(0, 1, 0), verts=12, lod=1)
    _window(A, 1.1, -W / 2 - 0.05, 1.2, w=0.8, h=0.7)
    for k in range(4):
        A.beam("iron", (0.8 + k * 0.2, -W / 2 - 0.1, 1.2), (0.8 + k * 0.2, -W / 2 - 0.1, 1.9), t=0.03, lod=0)
    _barrier(A, L / 2 + 1.2, -1.2, key_post="stone_dressed")
    A.box("stone_dressed", 0.7, 0.7, 1.3, at=(L / 2 + 1.2, -1.2, 0), lod=3)          # the pivot pier
    A.box("stone_dressed", 1.8, 0.45, 0.45, at=(-0.2, -W / 2 - 0.5, 0), lod=1)       # the bench
    A.box("stone_dressed", 0.8, 0.3, 1.7, at=(-3.6, -1.6, 0), lod=2)               # the stele
    A.box("stone_dressed", 1.0, 0.5, 0.25, at=(-3.6, -1.6, 0), lod=1)
    A.hull_box(L, W, H)
    A.hull_box(0.7, 0.7, 1.3, at=(L / 2 + 1.2, -1.2, 0))
    A.footprint = [[-2.6, -2.2], [2.6, -2.2], [2.6, 2.2], [-2.6, 2.2]]
    A.anchor("sp_tollman", (1.1, -W / 2 - 0.8, 0), yaw=PI)
    A.anchor("passage_office", (-1.2, -W / 2 - 0.6, 0), yaw=PI)
    return A


# ---- mills -------------------------------------------------------------------------------------------------------------

def windmill_sails():
    """The four sails of the windmills: stocks through a hub, each sail a lattice frame with its cloth spread, 17 m tip
    to tip. The origin is on the windshaft; the sails lie in the x-z plane and turn about y (CustomAssets)."""
    A = assetlib.Asset("cwe_windmill_sails", height=8.5)
    R, r0, w = 8.5, 1.6, 1.9
    A.cyl("beam", 0.4, 0.6, at=(0, -0.3, 0), axis=(0, 1, 0), verts=10, lod=3)
    for k in range(4):
        a = PI / 4 + k * PI / 2
        ux, uz = math.cos(a), math.sin(a)
        vx, vz = -uz, ux
        A.beam("beam", (0, -0.15, 0), (R * ux, -0.15, R * uz), t=0.2, lod=3)        # the stock (whip)
        for f in range(7):                                                         # sail bars
            d = r0 + f * (R - r0) / 6
            A.beam("beam", (d * ux, -0.2, d * uz), (d * ux + w * vx, -0.2, d * uz + w * vz), t=0.06, lod=1)
        A.beam("beam", (r0 * ux + w * vx, -0.2, r0 * uz + w * vz), (R * ux + w * vx, -0.2, R * uz + w * vz), t=0.07, lod=1)
        c = ((r0 + R) / 2 * ux + w / 2 * vx, (r0 + R) / 2 * uz + w / 2 * vz)
        A.box("tent_cloth", R - r0, 0.03, w * 0.92, at=(c[0], -0.24, c[1] - w * 0.46), ry=-a, lod=3)   # (box turns about its centre)
    return A


def windmill_vlandia():
    """The Vlandian post mill: the buck (a plank mill body 4 x 5 m) turns on a great post held by a trestle of crossed
    sills and quarter bars on four stone piers; a ladder and the tail pole behind, the windshaft in front carrying the
    sails (cwe_windmill_sails, turned by CustomAssets)."""
    A = assetlib.Asset("cwe_windmill_vlandia", height=18.5)
    for (x, y) in ((2.8, 0), (-2.8, 0), (0, 2.8), (0, -2.8)):
        A.box("stone", 0.9, 0.9, 1.2, at=(x, y, -0.6), lod=3)
    A.beam("beam", (-3.0, 0, 0.75), (3.0, 0, 0.75), t=0.32, lod=3)                  # the crosstrees
    A.beam("beam", (0, -3.0, 0.95), (0, 3.0, 0.95), t=0.32, lod=3)
    A.cyl("log", 0.38, 4.6, at=(0, 0, 0.6), verts=10, lod=3)                         # the post
    for (x, y) in ((2.8, 0), (-2.8, 0), (0, 2.8), (0, -2.8)):
        A.beam("beam", (x * 0.92, y * 0.92, 1.0), (x * 0.1, y * 0.1, 3.6), t=0.22, lod=2)
    Z0, Z1 = 5.0, 10.6                                                              # the buck
    A.box("plank", 4.0, 5.0, Z1 - Z0, at=(0, 0, Z0), lod=3)
    A.box("beam", 4.2, 5.2, 0.3, at=(0, 0, Z0), lod=1)
    for k in range(4):
        x = -2.0 + k * 4.0 / 3
        A.box("beam", 0.14, 5.1, 0.14, at=(x, 0, Z0 + 2.6), lod=0)
        A.box("beam", 0.16, 0.06, Z1 - Z0, at=(x, -2.53, Z0), lod=0)
    A.prism_roof("nord_roof", 5.0, 4.0, 1.7, at=(0, 0, Z1), rz=PI / 2, over=0.3, thick=0.15, lod=3)
    A.box("plank", 1.6, 0.9, 0.9, at=(0, -2.9, Z1 - 1.6), lod=1)                    # the windshaft's hood
    A.beam("beam", (0, -1.0, Z1 - 1.1), (0, -3.5, Z1 - 1.0), t=0.36, lod=3)        # the windshaft
    _door(A, 0, 2.55, w=1.0, h=1.9, z=Z0 + 0.3)
    _window(A, 1.3, -2.55, Z0 + 2.4, w=0.5, h=0.5)
    _ladder(A, 0, 6.6, 0, 0, 2.7, Z0 + 0.3, w=0.9)
    A.beam("beam", (0, 2.6, Z0 + 0.4), (0, 8.4, 0.5), t=0.26, lod=2)                # the tail pole
    A.box("plank", 0.9, 0.9, 0.12, at=(0, 2.95, Z0 + 0.2), lod=1)                    # the porch
    A.hull_box(0.8, 0.8, Z0, at=(0, 0, 0))
    for (x, y) in ((2.8, 0), (-2.8, 0), (0, 2.8), (0, -2.8)):
        A.hull_box(0.9, 0.9, 1.2, at=(x, y, -0.6))
    A.hull_box(4.0, 5.0, Z1 - Z0, at=(0, 0, Z0))
    A.footprint = [[-3.0, -3.0], [3.0, -3.0], [3.0, 3.0], [-3.0, 3.0]]
    A.anchor("sail_axis", (0, -3.5, Z1 - 1.0))
    A.anchor("sp_miller", (0, 6.9, 0), yaw=0.0)
    A.anchor("passage_mill", (0, 6.9, 0), yaw=0.0)
    A.moving.append({"asset": "cwe_windmill_sails", "anchor": "sail_axis", "axis": [0, 1, 0], "rpm": 9.0})
    return A


def animal_mill_aserai():
    """The Aserai animal mill: a mud-brick yard 11 x 11 m with its gate on the road, the round track where a donkey walks
    the sweep, the millstones on a plinth, a palm-frond shade over the sacks, jars and a water trough."""
    A = assetlib.Asset("cwe_animal_mill_aserai", height=4.0)
    S, H, T = 11.0, 2.3, 0.5
    _footing(A, S + 0.3, S + 0.3, key="mudbrick")
    A.box("mudbrick", S, T, H, at=(0, S / 2 - T / 2, 0), lod=3)
    A.box("mudbrick", T, S, H, at=(-S / 2 + T / 2, 0, 0), lod=3)
    A.box("mudbrick", T, S, H, at=(S / 2 - T / 2, 0, 0), lod=3)
    g = 2.4
    for sgn in (-1, 1):
        w = (S - g) / 2
        A.box("mudbrick", w, T, H, at=(sgn * (g / 2 + w / 2), -S / 2 + T / 2, 0), lod=3)
    A.box("mudbrick", g + 0.6, T + 0.1, 0.5, at=(0, -S / 2 + T / 2, H + 0.3), lod=2)  # the gate lintel
    for sgn in (-1, 1):
        A.box("mudbrick", 0.3, T + 0.1, 0.3, at=(sgn * (g / 2 + 0.15), -S / 2 + T / 2, H), lod=2)
    A.cyl("earth", 4.2, 0.06, at=(0, 0, 0), verts=20, lod=1)                       # the beaten track
    A.cyl("stone_dressed", 1.1, 0.7, at=(0, 0, 0), verts=14, lod=3)                 # the plinth and stones
    A.cyl("stone", 0.9, 0.3, at=(0, 0, 0.7), verts=14, lod=2)
    A.cyl("log", 0.16, 2.6, at=(0, 0, 0.7), verts=8, lod=3)                        # the shaft
    A.beam("log", (0, 0, 1.25), (3.9, 0, 1.1), t=0.15, lod=2)                       # the sweep
    A.beam("rope", (3.7, 0, 1.1), (3.7, -0.4, 0.9), t=0.03, lod=0)
    for dx in (-4.3, 0.0, 4.3):                                                     # the shade along the back wall
        A.beam("log", (dx, S / 2 - 2.6, 0), (dx, S / 2 - 2.6, 2.4), t=0.18, lod=2)
    A.box("thatch", S - 1.0, 2.6, 0.16, at=(0, S / 2 - 1.55, 2.35), rx=-0.08, lod=3)
    for k in range(6):
        A.box("tent_cloth", 0.55, 0.4, 0.6, at=(-3.6 + k * 0.7, S / 2 - 1.2, 0), lod=0)  # sacks
    for k in range(3):
        A.cyl("brick", 0.25, 0.75, at=(3.2 + k * 0.55, S / 2 - 1.0, 0), verts=8, r2=0.13, lod=0)
    A.box("stone_dressed", 2.0, 0.6, 0.5, at=(S / 2 + 1.0, -2.0, 0), lod=1)
    A.box("water", 1.8, 0.42, 0.02, at=(S / 2 + 1.0, -2.0, 0.46), lod=0)
    A.hull_box(S, T, H, at=(0, S / 2 - T / 2, 0))
    A.hull_box(T, S, H, at=(-S / 2 + T / 2, 0, 0))
    A.hull_box(T, S, H, at=(S / 2 - T / 2, 0, 0))
    for sgn in (-1, 1):
        w = (S - g) / 2
        A.hull_box(w, T, H, at=(sgn * (g / 2 + w / 2), -S / 2 + T / 2, 0))
    A.hull_box(2.2, 2.2, 0.9)
    A.footprint = [[-5.6, -5.6], [5.6, -5.6], [5.6, 5.6], [-5.6, 5.6]]
    A.anchor("gate", (0, -S / 2 - 0.6, 0), yaw=PI)
    A.anchor("sp_miller", (1.6, -1.6, 0), yaw=PI * 0.75)
    A.anchor("sp_donkey", (3.8, -0.6, 0), yaw=PI)
    A.anchor("use_millstone", (1.4, 0, 0), yaw=PI / 2)
    return A


# ---- working sites -----------------------------------------------------------------------------------------------------

def charcoal_clamp():
    """A charcoal burner's clearing: the clamp (a 5 m dome of turf over stacked billets, smoking), the cords of wood
    waiting, the collier's conical hut of poles and turf, a ladder and a rake."""
    A = assetlib.Asset("cwe_charcoal_clamp", height=3.0)
    A.dome("earth", 2.6, at=(0, 0, -0.35), rz_scale=0.62, segments=16, lod=3)
    A.dome("moss", 2.62, at=(0, 0, -0.5), rz_scale=0.5, segments=12, lod=1)        # turf patches low on the flanks
    for k in range(10):
        a = 2 * PI * k / 10
        A.cyl("log", 0.12, 0.9, at=(2.45 * math.cos(a), 2.45 * math.sin(a), 0.05), axis=(-math.sin(a), math.cos(a), 0), verts=6, lod=0)
    A.cyl("earth", 0.35, 0.25, at=(0, 0, 1.25), verts=8, lod=1)                     # the vent
    _logpile(A, -4.6, -1.6, length=2.6, rows=3, rz=0.3)
    _logpile(A, -4.2, 1.8, length=2.6, rows=2, rz=-0.2)
    hx, hy = 4.4, 2.6                                                              # the collier's hut
    n = 12
    for k in range(n):
        a = 2 * PI * k / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < 0.35:
            continue
        A.beam("log", (hx + 1.6 * math.cos(a), hy + 1.6 * math.sin(a), 0), (hx, hy, 3.0), t=0.1, lod=1)
    A.cone("moss", 1.62, 2.75, at=(hx, hy, 0), r_top=0.12, segments=10, lod=3)
    _door(A, hx, hy - 1.25, w=0.8, h=1.4, rz=0.0)
    _ladder(A, 0.0, -2.6, 0, 0.0, -1.0, 1.2, w=0.6, key="log", lod=0)
    A.beam("log", (2.0, -2.2, 0.05), (3.6, -3.4, 0.05), t=0.05, lod=0)            # the rake
    A.hull_box(3.8, 3.8, 1.2)
    A.hull_box(2.2, 2.2, 2.0, at=(hx, hy, 0))
    A.footprint = [[-5.8, -3.0], [6.0, -3.0], [6.0, 4.2], [-5.8, 4.2]]
    A.anchor("fx_smoulder", (0, 0, 1.5))
    A.anchor("sp_collier", (1.6, -3.0, 0), yaw=0.0)
    A.anchor("passage_hut", (hx, hy - 1.9, 0), yaw=PI)
    return A


def beehives():
    """A bee garden: five straw skeps on a bench under a little pent roof, two log hives with plank lids, a smoker on
    a stool. Small; collision only on the bench."""
    A = assetlib.Asset("cwe_beehives", height=2.1)
    A.box("plank", 3.2, 0.6, 0.06, at=(0, 0, 0.55), lod=3)
    for x in (-1.4, 0.0, 1.4):
        A.beam("beam", (x, 0, 0), (x, 0, 0.55), t=0.1, lod=2)
    for k in range(5):
        x = -1.2 + k * 0.6
        A.dome("thatch", 0.26, at=(x, 0, 0.61), rz_scale=1.3, segments=10, lod=3)
        A.box("beam", 0.08, 0.04, 0.05, at=(x, -0.25, 0.61), lod=0)
    for dx in (-1.7, 1.7):
        for y, h in ((-0.5, 1.75), (0.5, 2.0)):
            A.beam("beam", (dx, y, 0), (dx, y, h), t=0.09, lod=2)
    A.box("plank", 3.8, 1.4, 0.06, at=(0, 0, 1.85), rx=0.18, lod=3)
    for x in (2.6, 3.3):
        A.cyl("log", 0.28, 0.85, at=(x, 0.3, 0), verts=10, lod=2)
        A.box("plank", 0.7, 0.7, 0.05, at=(x, 0.3, 0.85), lod=1)
    A.cyl("plank", 0.2, 0.45, at=(-2.4, -0.6, 0), verts=8, lod=0)
    A.cyl("iron", 0.08, 0.25, at=(-2.4, -0.6, 0.45), verts=8, lod=0)
    A.hull_box(3.2, 0.6, 0.6)
    A.footprint = [[-1.9, -0.8], [3.6, -0.8], [3.6, 0.8], [-1.9, 0.8]]
    A.anchor("sp_beekeeper", (0, -1.0, 0), yaw=0.0)
    A.anchor("fx_bees", (0, 0, 0.9))
    return A


def mine_mouth():
    """A mine mouth: an adit timbered with three sets driven into a rock face, rails out to a spoil heap, an ore cart,
    a lean-to shed for tools, a windlass over a trial shaft. The rock mass stands at +y; the builder sinks it into the
    slope where it can."""
    A = assetlib.Asset("cwe_mine_mouth", height=7.0)
    rocks = [(-4.0, 3.0, 4.8, 5.5, 6.2, 0.1), (4.0, 3.2, 4.6, 5.2, 5.6, -0.12), (0.0, 4.6, 3.6, 3.4, 7.0, 0.0),
             (0.0, 2.2, 3.4, 2.6, 3.4, 0.0), (-6.4, 4.0, 2.6, 4.0, 3.6, 0.3), (6.3, 4.2, 2.4, 3.6, 3.2, -0.25)]
    for (x, y, sx, sy, sz, rz) in rocks:
        if (x, y) == (0.0, 2.2):
            A.box("rock", sx, sy, sz - 2.6, at=(x, y, 2.6), rz=rz, lod=3)          # above the adit
        else:
            A.box("rock", sx, sy, sz, at=(x, y, -1.0), rz=rz, lod=3)
    for y in (0.6, 1.6, 2.6):                                                       # timber sets
        for x in (-1.1, 1.1):
            A.beam("log", (x, y, 0), (x * 0.92, y, 2.45), t=0.2, lod=2)
        A.beam("log", (-1.3, y, 2.5), (1.3, y, 2.5), t=0.22, lod=2)
    for k in range(6):
        A.box("plank", 2.6, 0.32, 0.06, at=(0, 0.6 + k * 0.4, 2.62), lod=0)        # lagging
    for x in (-0.45, 0.45):
        A.beam("iron", (x, 3.4, 0.08), (x, -6.5, 0.08), t=0.06, lod=1)
    for k in range(10):
        A.box("beam", 1.3, 0.16, 0.08, at=(0, 3.0 - k * 1.0, 0), lod=0)
    cy = -3.0                                                                       # the ore cart
    A.box("plank", 1.0, 1.4, 0.7, at=(0, cy, 0.32), lod=2)
    for x in (-0.45, 0.45):
        for dy in (-0.45, 0.45):
            A.cyl("plank", 0.22, 0.08, at=(x + (0.02 if x > 0 else -0.1), cy + dy, 0.22), axis=(1, 0, 0), verts=10, lod=0)
    A.box("rock", 0.8, 1.1, 0.25, at=(0, cy, 1.0), lod=0)
    A.cone("earth", 3.2, 1.7, at=(5.2, -4.6, -0.2), r_top=0.8, segments=12, lod=3)  # the spoil heap
    A.cone("rock", 2.0, 0.9, at=(4.6, -4.0, 0.9), r_top=0.4, segments=8, lod=1)
    sx, sy = -5.4, -3.2                                                             # the lean-to shed
    for dx in (-1.5, 1.5):
        A.beam("beam", (sx + dx, sy - 1.2, 0), (sx + dx, sy - 1.2, 2.0), t=0.14, lod=2)
    A.box("plank", 3.2, 0.1, 2.6, at=(sx, sy + 1.2, 0), lod=3)
    A.box("plank", 3.4, 2.8, 0.08, at=(sx, sy, 2.25), rx=-0.2, lod=3)
    A.box("plank", 1.6, 0.6, 0.8, at=(sx, sy + 0.7, 0), lod=0)
    wx, wy = -2.8, -1.4                                                             # the windlass over a trial shaft
    A.box("plank", 1.4, 1.4, 0.3, at=(wx, wy, -0.1), lod=1)
    for dx in (-0.8, 0.8):
        A.beam("beam", (wx + dx, wy, 0), (wx + dx, wy, 1.1), t=0.12, lod=1)
    A.cyl("log", 0.14, 1.7, at=(wx - 0.85, wy, 1.05), axis=(1, 0, 0), verts=8, lod=1)
    A.beam("rope", (wx, wy, 1.0), (wx, wy, 0.2), t=0.03, lod=0)
    A.hull_box(4.8, 5.5, 6.2, at=(-4.0, 3.0, -1.0), rz=0.1)
    A.hull_box(4.6, 5.2, 5.6, at=(4.0, 3.2, -1.0), rz=-0.12)
    A.hull_box(3.6, 3.4, 7.0, at=(0.0, 4.6, -1.0))
    A.hull_box(3.4, 2.6, 0.8, at=(0.0, 2.2, 2.6))
    A.hull_box(3.2, 0.1, 2.6, at=(sx, sy + 1.2, 0))
    A.footprint = [[-6.6, -6.0], [6.6, -6.0], [6.6, 5.6], [-6.6, 5.6]]
    A.anchor("passage_adit", (0, 3.0, 0), yaw=0.0)
    A.anchor("sp_miner_1", (1.0, -2.0, 0), yaw=0.0)
    A.anchor("sp_miner_2", (-2.8, -2.4, 0), yaw=0.0)
    A.anchor("use_cart", (0, -4.0, 0), yaw=0.0)
    return A


def salt_pans():
    """Salt works: six shallow pans 4 x 4 m behind clay banks, four holding brine and two crusted white, salt heaps on
    the drying floor, the boiling house (wattle and thatch over an iron pan, smoking) and rakes."""
    A = assetlib.Asset("cwe_salt_pans", height=4.2)
    P, b = 4.0, 0.3
    for i in range(3):
        for j in range(2):
            cx, cy = -4.4 + i * (P + b), 0.6 + j * (P + b)
            A.box("earth", P + b, P + b, 0.06, at=(cx, cy, -0.04), lod=(2, 3))
            for (dx, dy, w, d) in ((0, -P / 2, P + b, b), (0, P / 2, P + b, b), (-P / 2, 0, b, P), (P / 2, 0, b, P)):
                A.box("earth", w, d, 0.24, at=(cx + dx, cy + dy, -0.02), lod=1)
            if (i + j) % 3 == 2:
                A.box("adobe", P - 0.1, P - 0.1, 0.04, at=(cx, cy, 0.0), lod=1)
            else:
                A.box("water", P - 0.1, P - 0.1, 0.02, at=(cx, cy, 0.06), lod=1)
    for k, (x, y) in enumerate(((-4.6, -2.8), (-2.8, -3.1), (-1.0, -2.7))):
        A.cone("adobe", 0.8 - 0.1 * k, 0.9 - 0.1 * k, at=(x, y, -0.05), r_top=0.05, segments=10, lod=2)
    hx, hy = 6.6, 1.4                                                               # the boiling house
    _footing(A, 4.2, 3.2, (hx, hy), key="fieldstone")
    A.box("wattle", 4.0, 3.0, 2.1, at=(hx, hy, 0), lod=3)
    A.prism_roof("thatch", 4.0, 3.0, 1.7, at=(hx, hy, 2.1), over=0.45, thick=0.3, lod=3)
    A.box("stone", 0.7, 0.7, 4.0, at=(hx + 1.5, hy + 1.1, 0), lod=2)                # the flue
    _door(A, hx - 0.8, hy - 1.53, w=0.9, h=1.8)
    A.box("iron", 1.6, 1.2, 0.1, at=(hx, hy - 2.6, 0.6), lod=1)                     # a pan cooling outside on stones
    for dx in (-0.6, 0.6):
        A.box("fieldstone", 0.3, 1.0, 0.6, at=(hx + dx, hy - 2.6, 0), lod=1)
    for k in range(2):
        A.beam("beam", (1.8 + k * 0.4, -2.6, 0.05), (2.6 + k * 0.4, -4.4, 0.05), t=0.04, lod=0)
    A.hull_box(4.0, 3.0, 2.1, at=(hx, hy, 0))
    A.footprint = [[-6.8, -3.6], [8.8, -3.6], [8.8, 5.2], [-6.8, 5.2]]
    A.anchor("fx_smoke", (hx + 1.5, hy + 1.1, 4.1))
    A.anchor("sp_salter_1", (-2.4, -1.8, 0), yaw=0.0)
    A.anchor("sp_salter_2", (hx - 0.8, hy - 2.2, 0), yaw=PI)
    A.anchor("passage_boiling_house", (hx - 0.8, hy - 2.1, 0), yaw=PI)
    return A


def _olive_press_parts(A, ox, oy, lod_small=1):
    A.cyl("stone_dressed", 1.1, 0.7, at=(ox, oy, 0), verts=14, lod=3)               # the crushing basin
    A.cyl("stone", 0.95, 0.04, at=(ox, oy, 0.7), verts=14, lod=1)
    A.cyl("beam", 0.1, 1.3, at=(ox, oy, 0.7), verts=8, lod=2)
    A.cyl("stone", 0.5, 0.32, at=(ox + 0.05, oy - 0.45, 1.2), axis=(0, 1, 0), verts=14, lod=2)  # the runner stone on edge
    A.beam("beam", (ox, oy, 1.2), (ox, oy - 1.9, 1.2), t=0.1, lod=lod_small)
    px, py = ox + 2.6, oy                                                           # the beam press
    A.box("stone_dressed", 1.3, 1.3, 0.45, at=(px, py, 0), lod=3)
    for k in range(4):
        A.cyl("thatch", 0.42, 0.14, at=(px, py, 0.45 + k * 0.15), verts=10, lod=lod_small)
    for dy in (-0.75, 0.75):
        A.beam("beam", (px - 0.9, py + dy, 0), (px - 0.9, py + dy, 2.4), t=0.2, lod=2)
    A.beam("beam", (px - 1.1, py, 1.6), (px + 3.4, py, 1.15), t=0.24, lod=2)       # the lever
    A.box("rock", 0.6, 0.6, 0.55, at=(px + 3.3, py, 0.0), lod=2)                    # the weight stone
    A.beam("rope", (px + 3.3, py, 0.55), (px + 3.3, py, 1.1), t=0.04, lod=0)
    for k in range(3):
        A.cyl("brick", 0.24, 0.8, at=(px + 1.2 + k * 0.55, py + 1.3, 0), verts=8, r2=0.12, lod=0)


def olive_press():
    """An olive press under a tiled shelter (the olive groves' working site): an edge-runner stone in its crushing basin,
    a lever press with its weight stone, baskets of pulp, jars."""
    A = assetlib.Asset("cwe_olive_press", height=4.2)
    _olive_press_parts(A, -2.0, 0.0)
    for dx in (-4.0, 0.0, 4.0):
        for dy in (-2.4, 2.4):
            A.beam("log", (dx, dy, 0), (dx, dy, 2.9), t=0.18, lod=2)
    A.prism_roof("tile", 8.4, 5.2, 1.2, at=(0, 0, 2.9), over=0.35, thick=0.16, lod=3)
    A.box("fieldstone", 8.4, 0.5, 1.2, at=(0, 2.6, 0), lod=2)                       # the back wall
    for dx in (-4.0, 0.0, 4.0):
        for dy in (-2.4, 2.4):
            A.hull_box(0.25, 0.25, 2.9, at=(dx, dy, 0))
    A.hull_box(8.4, 0.5, 1.2, at=(0, 2.6, 0))
    A.hull_box(2.2, 2.2, 0.7, at=(-2.0, 0, 0))
    A.footprint = [[-4.5, -2.8], [4.5, -2.8], [4.5, 2.9], [-4.5, 2.9]]
    A.anchor("use_mill", (-2.0, -1.9, 0), yaw=0.0)
    A.anchor("use_press", (3.6, -1.0, 0), yaw=0.0)
    A.anchor("sp_presser", (1.6, -1.4, 0), yaw=0.0)
    return A


# ---- buildings missing from native (NEW_ASSETS 1.3) ---------------------------------------------------------------------

def bath_house_empire():
    """The Empire bath house: a brick hall 8 x 8 m under a dome on a drum (the caldarium), an apse for the hot pool, a
    lower tiled wing with the furnace (the praefurnium) and its chimney, small high windows, a stepped door."""
    A = assetlib.Asset("cwe_bath_house_empire", height=9.4)
    hx = -2.0
    _footing(A, 12.4, 8.4, (0, 0), key="stone")
    A.box("brick", 8.0, 8.0, 4.6, at=(hx, 0, 0), lod=3)
    A.box("stone_dressed", 8.3, 8.3, 0.5, at=(hx, 0, 0), lod=1)
    A.box("stone_dressed", 8.2, 8.2, 0.25, at=(hx, 0, 4.6), lod=2)
    A.cyl("brick", 3.4, 1.0, at=(hx, 0, 4.85), verts=16, lod=3)
    A.dome("tile", 3.5, at=(hx, 0, 5.85), rz_scale=0.75, segments=16, lod=3)
    A.cyl("stone_dressed", 0.5, 0.4, at=(hx, 0, 8.45), verts=10, lod=1)            # the oculus lantern
    A.cyl("brick", 2.0, 3.6, at=(hx - 4.0, 0, 0), verts=14, lod=3)                 # the apse
    A.dome("tile", 2.05, at=(hx - 4.0, 0, 3.6), rz_scale=0.6, segments=12, lod=3)
    A.box("empire_wall", 4.0, 7.0, 3.4, at=(4.0, 0, 0), lod=3)                     # the furnace wing
    A.prism_roof("tile", 7.0, 4.0, 1.4, at=(4.0, 0, 3.4), rz=PI / 2, over=0.35, thick=0.16, lod=3)
    A.box("brick", 0.9, 0.9, 6.6, at=(5.4, 2.8, 0), lod=3)                          # the chimney
    A.box("brick", 0.4, 1.4, 1.2, at=(6.15, 0, 0), lod=1)
    A.box("iron", 0.8, 0.1, 0.6, at=(6.38, 0, 0.3), rz=PI / 2, lod=1)              # the furnace mouth
    _logpile(A, 7.2, 2.4, length=2.4, rows=3, rz=PI / 2)
    _door(A, hx, -4.05, w=1.4, h=2.6, z=0.5)
    A.cyl("stone_dressed", 0.7, 0.12, at=(hx, -4.06, 3.1), axis=(0, 1, 0), verts=12, lod=1)
    for k in range(3):                                                             # the steps
        A.box("stone_dressed", 2.4, 0.4, 0.17, at=(hx, -4.25 - k * 0.4, 0.5 - (k + 1) * 0.17), lod=1)
    for x in (hx - 2.6, hx + 2.6):
        _window(A, x, -4.05, 3.2, w=0.6, h=0.9)
    for y in (-2.0, 2.0):
        _window(A, hx - 4.05, y, 3.0, w=0.5, h=0.7, rz=PI / 2)
    A.hull_box(8.0, 8.0, 5.0, at=(hx, 0, 0))
    A.hull_box(2.8, 2.8, 3.6, at=(hx - 4.0, 0, 0))
    A.hull_box(4.0, 7.0, 3.4, at=(4.0, 0, 0))
    A.hull_box(0.9, 0.9, 6.6, at=(5.4, 2.8, 0))
    A.footprint = [[-8.0, -5.6], [6.4, -5.6], [6.4, 4.0], [-8.0, 4.0]]
    A.anchor("passage_bath", (hx, -5.6, 0), yaw=PI)
    A.anchor("sp_attendant", (hx + 1.6, -5.2, 0), yaw=PI)
    A.anchor("use_furnace", (6.8, 0, 0), yaw=-PI / 2)
    A.anchor("fx_smoke", (5.4, 2.8, 6.7))
    return A


def monastery(culture):
    """A monastery guesthouse round a cloister (the pilgrims' hostel at a pass): the church range on the north side with
    a bell tower, the refectory on the east, the two-storey guest range on the west, a gatehouse in the south wall, a
    cloister walk on columns round a garth with a well. Vlandia: rubble stone and slate. Empire: rendered walls and
    tile, an apse."""
    A = assetlib.Asset(f"cwe_monastery_{culture}", height=14.5)
    wall, roof, trim = ("stone", "slate", "stone_dressed") if culture == "vlandia" else ("empire_wall", "tile", "stone_dressed")
    _footing(A, 20.4, 20.4)
    # the church (north, +y)
    A.box(wall, 20.0, 6.0, 6.5, at=(0, 7.0, 0), lod=3)
    A.prism_roof(roof, 20.0, 6.0, 3.4, at=(0, 7.0, 6.5), over=0.4, thick=0.2, lod=3)
    for k in range(5):
        _window(A, -6.0 + k * 3.0, 3.95, 3.6, w=0.6, h=1.6)
    if culture == "empire":
        A.cyl(wall, 2.4, 5.0, at=(10.0, 7.0, 0), verts=14, lod=3)
        A.dome(roof, 2.45, at=(10.0, 7.0, 5.0), rz_scale=0.5, segments=12, lod=2)
    tx, ty = -8.5, 7.0                                                              # the bell tower
    A.box(wall, 3.2, 3.2, 12.0, at=(tx, ty, 0), lod=3)
    A.box(trim, 3.4, 3.4, 0.3, at=(tx, ty, 9.0), lod=1)
    for side in range(4):
        a = side * PI / 2
        A.box("beam", 1.0, 0.1, 1.6, at=(tx + 1.62 * math.sin(a), ty - 1.62 * math.cos(a), 9.8), rz=a, lod=1)
    A.pyramid_roof(roof, 3.2, 2.6, at=(tx, ty, 12.0), over=0.3, thick=0.18, lod=3)
    # the refectory (east) and the guest range (west, two storeys)
    A.box(wall, 5.0, 10.0, 4.6, at=(7.5, -1.0, 0), lod=3)
    A.prism_roof(roof, 10.0, 5.0, 2.6, at=(7.5, -1.0, 4.6), rz=PI / 2, over=0.35, thick=0.18, lod=3)
    A.box(wall, 5.0, 10.0, 6.4, at=(-7.5, -1.0, 0), lod=3)
    A.prism_roof(roof, 10.0, 5.0, 2.8, at=(-7.5, -1.0, 6.4), rz=PI / 2, over=0.35, thick=0.18, lod=3)
    for k in range(4):
        y = -4.6 + k * 2.4
        _window(A, 10.05, y, 2.0, rz=PI / 2)
        _window(A, -10.05, y, 1.6, rz=PI / 2)
        _window(A, -10.05, y, 4.2, rz=PI / 2)
    A.box("beam", 0.1, 1.4, 2.4, at=(-10.05, 1.2, 0), lod=1)                         # the guests' outer door
    A.box(trim, 0.6, 1.0, 0.25, at=(-10.3, 1.2, 0), lod=1)
    # the south wall and its gatehouse
    g = 2.6
    for sgn in (-1, 1):
        w = (20.0 - 4.0) / 2
        A.box(wall, w, 0.8, 3.2, at=(sgn * (2.0 + w / 2), -9.6, 0), lod=3)
    for sgn in (-1, 1):
        A.box(wall, (4.0 - g) / 2, 4.0, 4.8, at=(sgn * (g / 2 + (4.0 - g) / 4), -8.4, 0), lod=3)
    A.box(wall, 4.0, 4.0, 2.0, at=(0, -8.4, 2.8), lod=3)
    A.prism_roof(roof, 4.0, 4.0, 1.6, at=(0, -8.4, 4.8), over=0.3, thick=0.16, lod=3)
    for sgn in (-1, 1):                                                             # the gate leaves, open
        A.box("beam", 0.1, g / 2, 2.6, at=(sgn * (g / 2 - 0.08), -10.4 + g / 4, 0), lod=1)
    for sgn in (-1, 1):                                                             # the yard walls between ranges and gate wall
        A.box(wall, 0.8, 3.2, 3.2, at=(sgn * 9.6, -7.6, 0), lod=3)
    # the cloister walk on three sides, the garth and the well
    for (x0, y0, x1, y1) in ((-4.6, 3.6, 4.6, 3.6), (4.6, -5.6, 4.6, 3.6), (-4.6, -5.6, -4.6, 3.6)):
        n = 6
        for k in range(n + 1):
            f = k / n
            A.cyl(trim, 0.15, 2.4, at=(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, 0), verts=8, lod=1)
    A.box(roof, 10.8, 1.6, 0.14, at=(0, 3.95 + 0.0, 2.55), rx=0.25, lod=2)
    A.box(roof, 1.6, 10.6, 0.14, at=(4.95, -1.0, 2.55), ry=-0.25, lod=2)
    A.box(roof, 1.6, 10.6, 0.14, at=(-4.95, -1.0, 2.55), ry=0.25, lod=2)
    A.box("moss", 8.6, 8.6, 0.03, at=(0, -1.0, 0.0), lod=1)
    A.cyl(trim, 0.7, 0.8, at=(0, -1.0, 0), verts=12, lod=2)
    A.cyl("water", 0.55, 0.02, at=(0, -1.0, 0.6), verts=12, lod=0)
    A.hull_box(20.0, 6.0, 6.5, at=(0, 7.0, 0))
    A.hull_box(3.2, 3.2, 12.0, at=(tx, ty, 0))
    A.hull_box(5.0, 10.0, 4.6, at=(7.5, -1.0, 0))
    A.hull_box(5.0, 10.0, 6.4, at=(-7.5, -1.0, 0))
    for sgn in (-1, 1):
        w = (20.0 - 4.0) / 2
        A.hull_box(w, 0.8, 3.2, at=(sgn * (2.0 + w / 2), -9.6, 0))
        A.hull_box((4.0 - g) / 2, 4.0, 4.8, at=(sgn * (g / 2 + (4.0 - g) / 4), -8.4, 0))
    A.hull_box(4.0, 4.0, 2.0, at=(0, -8.4, 2.8))
    for sgn in (-1, 1):
        A.hull_box(0.8, 3.2, 3.2, at=(sgn * 9.6, -7.6, 0))
    A.footprint = [[-10.2, -10.4], [10.2, -10.4], [10.2, 10.2], [-10.2, 10.2]]
    A.anchor("gate", (0, -11.0, 0), yaw=PI)
    A.anchor("passage_church", (0, 3.4, 0), yaw=0.0)
    A.anchor("passage_refectory", (4.6, -1.0, 0), yaw=-PI / 2)
    A.anchor("passage_guesthouse", (-10.8, 1.2, 0), yaw=PI / 2)
    A.anchor("sp_porter", (1.6, -11.0, 0), yaw=PI)
    for k, (x, y) in enumerate(((-3.6, 2.6), (3.6, -4.0), (-2.0, -5.0))):
        A.anchor(f"sp_monk_{k + 1}", (x, y, 0), yaw=k * 1.7)
    A.anchor("use_well", (0, -2.0, 0))
    A.anchor("fx_well", (0, -1.0, 0.8))
    A.anchor("bell", (tx, ty, 10.2))
    return A


def zawiya_aserai():
    """The Aserai zawiya (a roadside lodge of a Sufi order): a whitewashed courtyard 14 x 14 m, an arched gate, rooms
    along two sides under flat roofs with parapets, the domed prayer room, a slender minaret at the gate corner, a well
    and a palm in the court."""
    A = assetlib.Asset("cwe_zawiya_aserai", height=10.5)
    S, H, T = 14.0, 3.2, 0.6
    _footing(A, S + 0.3, S + 0.3, key="mudbrick")
    A.box("adobe", T, S, H, at=(-S / 2 + T / 2, 0, 0), lod=3)
    g = 2.4
    for sgn in (-1, 1):
        w = (S - g) / 2
        A.box("adobe", w, T, H, at=(sgn * (g / 2 + w / 2), -S / 2 + T / 2, 0), lod=3)
    A.box("adobe", g + 1.2, T + 0.3, 1.4, at=(0, -S / 2 + T / 2, H - 0.2), lod=3)   # the gate's raised frame
    A.cyl("adobe", g / 2, T + 0.32, at=(0, -S / 2 - 0.02, H - 0.4), axis=(0, 1, 0), verts=12, lod=1)
    for sgn in (-1, 1):                                                             # the gate leaves, open
        A.box("beam", 0.1, g / 2, 2.6, at=(sgn * (g / 2 - 0.08), -S / 2 + T + g / 4, 0), lod=1)
    A.box("adobe", S, 4.0, H + 0.2, at=(0, S / 2 - 2.0, 0), lod=3)                  # the rooms (north, +y)
    A.box("adobe", 4.0, S - 4.0, H + 0.2, at=(S / 2 - 2.0, -2.0, 0), lod=3)          # and east
    for (x, y, w, d) in ((0, S / 2 - 0.1, S, 0.2), (0, S / 2 - 3.9, S - 4.0, 0.2), (S / 2 - 0.1, -2.0, 0.2, S - 4.0), (S / 2 - 3.9, -4.0, 0.2, S - 8.0)):
        A.box("adobe", w, d, 0.5, at=(x, y, H + 0.2), lod=1)
    for k in range(4):
        _door(A, -4.5 + k * 2.6, S / 2 - 4.05, w=0.9, h=2.0)
        _door(A, S / 2 - 4.05, -6.0 + k * 2.2, w=0.9, h=2.0, rz=PI / 2)
    dx, dy = -4.0, 2.2                                                              # the prayer room
    A.box("adobe", 5.0, 5.0, 4.4, at=(dx, dy, 0), lod=3)
    for k in range(4):
        a = k * PI / 2 + PI / 4
        A.box("adobe", 1.0, 1.0, 0.6, at=(dx + 2.1 * math.cos(a) * 1.0, dy + 2.1 * math.sin(a), 4.4), rz=a, lod=1)
    A.cyl("adobe", 2.0, 0.8, at=(dx, dy, 4.4), verts=16, lod=3)
    A.dome("adobe", 2.0, at=(dx, dy, 5.2), rz_scale=1.0, segments=16, lod=3)
    A.cyl("iron", 0.05, 0.8, at=(dx, dy, 7.15), verts=6, lod=0)
    _door(A, dx + 0.8, dy - 2.55, w=1.0, h=2.2)
    mx, my = -S / 2 + 1.2, -S / 2 + 1.2                                             # the minaret
    A.box("adobe", 2.0, 2.0, 7.8, at=(mx, my, 0), lod=3)
    A.box("adobe", 2.4, 2.4, 0.3, at=(mx, my, 7.8), lod=2)
    A.cyl("adobe", 0.75, 1.4, at=(mx, my, 8.1), verts=10, lod=3)
    A.dome("adobe", 0.78, at=(mx, my, 9.5), rz_scale=1.1, segments=10, lod=2)
    for k in range(4):
        a = k * PI / 2
        _window(A, mx + 1.02 * math.sin(a), my - 1.02 * math.cos(a), 6.0, w=0.3, h=0.7, rz=a)
    A.cyl("stone_dressed", 0.8, 0.8, at=(1.0, -2.0, 0), verts=12, lod=2)            # the well
    A.cyl("water", 0.62, 0.02, at=(1.0, -2.0, 0.6), verts=12, lod=0)
    px, py = -1.8, -4.4                                                             # the palm
    A.beam("log", (px, py, 0), (px + 0.4, py + 0.2, 6.0), t=0.28, lod=3)
    for k in range(9):
        a = 2 * PI * k / 9
        A.beam("moss", (px + 0.4, py + 0.2, 6.0), (px + 0.4 + 2.2 * math.cos(a), py + 0.2 + 2.2 * math.sin(a), 5.0 + 0.4 * math.sin(3 * a)), t=0.5, t2=0.05, lod=2,
               roll=a)
    A.box("carpet", 3.0, 1.2, 0.03, at=(3.0, 2.0, 0.01), lod=0)
    A.hull_box(T, S, H, at=(-S / 2 + T / 2, 0, 0))
    for sgn in (-1, 1):
        w = (S - g) / 2
        A.hull_box(w, T, H, at=(sgn * (g / 2 + w / 2), -S / 2 + T / 2, 0))
    A.hull_box(S, 4.0, H + 0.7, at=(0, S / 2 - 2.0, 0))
    A.hull_box(4.0, S - 4.0, H + 0.7, at=(S / 2 - 2.0, -2.0, 0))
    A.hull_box(5.0, 5.0, 4.4, at=(dx, dy, 0))
    A.hull_box(2.0, 2.0, 7.8, at=(mx, my, 0))
    A.hull_box(1.6, 1.6, 0.8, at=(1.0, -2.0, 0))
    A.footprint = [[-7.2, -7.2], [7.2, -7.2], [7.2, 7.2], [-7.2, 7.2]]
    A.anchor("gate", (0, -S / 2 - 0.8, 0), yaw=PI)
    A.anchor("passage_prayer", (dx + 0.8, dy - 3.0, 0), yaw=PI)
    A.anchor("sp_shaykh", (dx + 2.0, dy - 3.2, 0), yaw=PI)
    A.anchor("sp_traveller_1", (3.0, 1.6, 0), yaw=PI)
    A.anchor("sp_traveller_2", (4.0, -4.0, 0), yaw=PI / 2)
    A.anchor("use_well", (1.0, -3.0, 0))
    A.anchor("fx_well", (1.0, -2.0, 0.8))
    return A


def clochan_battania():
    """The Battanian beehive cell (the island cell hermitage): a corbelled dome of dry stone 4.4 m across with a low
    lintelled door, inside a ring wall (a cashel) with a gap, and a carved cross slab."""
    A = assetlib.Asset("cwe_clochan_battania", height=3.2)
    A.dome("fieldstone", 2.2, at=(0, 0, -0.2), rz_scale=1.45, segments=14, lod=3)
    A.box("fieldstone", 1.3, 0.6, 1.6, at=(0, -2.1, -0.2), lod=2)                   # the door's porch
    A.box("beam", 0.7, 0.08, 1.2, at=(0, -2.43, 0), lod=1)
    A.box("stone_dressed", 1.1, 0.7, 0.18, at=(0, -2.1, 1.25), lod=1)              # the lintel
    n, R = 22, 5.0
    for k in range(n):
        a = 2 * PI * (k + 0.5) / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < 0.3:
            continue
        A.box("fieldstone", 1.5, 0.8, 1.0, at=(R * math.cos(a), R * math.sin(a), -0.15), rz=a + PI / 2, lod=2)
    A.box("stone_dressed", 0.5, 0.18, 1.6, at=(2.4, -3.2, 0), rz=0.2, lod=1)       # the cross slab
    A.box("stone_dressed", 0.9, 0.18, 0.2, at=(2.4, -3.2, 1.05), rz=0.2, lod=0)
    A.hull_box(3.2, 3.2, 2.6, at=(0, 0, 0))
    for k in range(n):
        a = 2 * PI * (k + 0.5) / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < 0.3:
            continue
        A.hull_box(1.5, 0.8, 0.85, at=(R * math.cos(a), R * math.sin(a), 0), rz=a + PI / 2)
    A.footprint = [[-2.2, -2.4], [2.2, -2.4], [2.2, 2.2], [-2.2, 2.2]]
    A.anchor("passage_cell", (0, -2.9, 0), yaw=PI)
    A.anchor("sp_hermit", (1.2, -3.0, 0), yaw=PI)
    return A


# ---- workshop props (NEW_ASSETS 1.2: the prop sets for the workshop interiors, Towns' properties) -----------------------

def prop_wine_press():
    """A wine press: a screw press (two uprights, a crossbeam, an iron screw with its bar) over a slatted basket on a
    plank tray with a spout, a treading vat beside it."""
    A = assetlib.Asset("cwe_prop_wine_press", height=2.6)
    A.box("plank", 2.0, 2.0, 0.35, lod=3)
    A.box("plank", 0.3, 0.5, 0.1, at=(0, -1.15, 0.2), lod=1)                       # the spout
    for k in range(12):
        a = 2 * PI * k / 12
        A.box("plank", 0.22, 0.05, 0.75, at=(0.58 * math.cos(a), 0.58 * math.sin(a), 0.35), rz=a + PI / 2, lod=1)
    A.cyl("plank", 0.6, 0.75, at=(0, 0, 0.35), verts=12, lod=(2, 3))
    A.cyl("plank", 0.5, 0.12, at=(0, 0, 1.0), verts=12, lod=1)                     # the follower
    for x in (-0.9, 0.9):
        A.beam("beam", (x, 0, 0.35), (x, 0, 2.5), t=0.2, lod=3)
    A.beam("beam", (-1.1, 0, 2.4), (1.1, 0, 2.4), t=0.26, lod=3)
    A.cyl("iron", 0.07, 1.3, at=(0, 0, 1.1), verts=8, lod=1)
    A.beam("beam", (-0.7, 0, 1.6), (0.7, 0, 1.6), t=0.06, lod=1)
    A.cyl("plank", 0.65, 0.8, at=(1.9, 0.6, 0), verts=12, lod=2)                   # the treading vat
    A.cyl("water", 0.6, 0.02, at=(1.9, 0.6, 0.72), verts=12, lod=0)
    A.hull_box(2.0, 2.0, 0.35)
    A.hull_box(2.0, 0.3, 2.5, at=(0, 0, 0.35))
    A.footprint = [[-1.0, -1.0], [2.6, -1.0], [2.6, 1.3], [-1.0, 1.3]]
    A.anchor("use_press", (0, -1.4, 0), yaw=0.0)
    return A


def prop_pottery():
    """A potter's corner: a kick wheel with its seat, a domed brick kiln with the firebox mouth, a plank shelf of pots
    drying, a clay bin."""
    A = assetlib.Asset("cwe_prop_pottery", height=2.2)
    A.cyl("beam", 0.5, 0.1, at=(0, 0, 0.12), verts=14, lod=2)                       # the kick wheel
    A.cyl("beam", 0.06, 0.75, at=(0, 0, 0.2), verts=6, lod=1)
    A.cyl("beam", 0.35, 0.06, at=(0, 0, 0.92), verts=14, lod=2)
    A.cyl("brick", 0.12, 0.2, at=(0, 0, 0.98), verts=8, r2=0.08, lod=0)
    A.box("plank", 0.5, 0.35, 0.5, at=(0, 0.75, 0), lod=1)
    kx, ky = 2.4, 0.4                                                               # the kiln
    A.cyl("brick", 1.1, 0.6, at=(kx, ky, 0), verts=14, lod=3)
    A.dome("brick", 1.1, at=(kx, ky, 0.6), rz_scale=1.0, segments=14, lod=3)
    A.box("iron", 0.55, 0.1, 0.45, at=(kx, ky - 1.08, 0.08), lod=1)
    A.cyl("brick", 0.18, 0.4, at=(kx, ky, 1.65), verts=8, lod=1)
    sx, sy = -1.6, 0.9                                                              # the shelf
    for dx in (-0.8, 0.8):
        A.beam("plank", (sx + dx, sy, 0), (sx + dx, sy, 1.8), t=0.08, lod=1)
    for z in (0.5, 1.1, 1.7):
        A.box("plank", 1.8, 0.4, 0.05, at=(sx, sy, z), lod=1)
        for k in range(4):
            A.cyl("brick", 0.12, 0.28, at=(sx - 0.6 + k * 0.4, sy, z + 0.05), verts=8, r2=0.08, lod=0)
    A.box("plank", 0.8, 0.6, 0.6, at=(0.9, -0.9, 0), lod=1)                        # the clay bin
    A.box("earth", 0.7, 0.5, 0.05, at=(0.9, -0.9, 0.56), lod=0)
    A.hull_box(2.2, 2.2, 1.7, at=(kx, ky, 0))
    A.hull_box(1.8, 0.4, 1.8, at=(sx, sy, 0))
    A.footprint = [[-2.5, -1.2], [3.5, -1.2], [3.5, 1.5], [-2.5, 1.5]]
    A.anchor("use_wheel", (0, 0.75, 0), yaw=PI)
    A.anchor("use_kiln", (kx, ky - 1.6, 0), yaw=0.0)
    return A


def prop_tanning_vats():
    """A tanner's yard set: six round vats of liquor in two rows, a fleshing beam on its legs, a drying frame with two
    hides stretched on it."""
    A = assetlib.Asset("cwe_prop_tanning_vats", height=2.3)
    for i in range(3):
        for j in range(2):
            x, y = -1.3 + i * 1.3, -0.65 + j * 1.3
            A.cyl("plank", 0.55, 0.9, at=(x, y, 0), verts=12, lod=3)
            A.cyl("earth", 0.5, 0.02, at=(x, y, 0.82), verts=12, lod=0)
            A.cyl("iron", 0.565, 0.05, at=(x, y, 0.7), verts=12, lod=0)
    A.beam("log", (2.2, -1.0, 0.25), (3.6, -1.0, 1.0), t=0.3, lod=2)               # the fleshing beam
    for dx in (2.4, 2.9):
        A.beam("beam", (dx, -1.15, 0), (dx, -1.0, 0.45), t=0.07, lod=1)
    fx, fy = 2.8, 0.8                                                               # the drying frame
    for dx in (-1.0, 1.0):
        A.beam("beam", (fx + dx, fy, 0), (fx + dx, fy, 2.2), t=0.12, lod=2)
    A.beam("beam", (fx - 1.1, fy, 2.1), (fx + 1.1, fy, 2.1), t=0.1, lod=2)
    for dx in (-0.48, 0.48):
        A.box("tent_pict", 0.8, 0.03, 1.2, at=(fx + dx, fy, 0.85), lod=1)
    A.hull_box(4.0, 2.6, 0.9, at=(0, 0, 0))
    A.footprint = [[-2.0, -1.4], [3.9, -1.4], [3.9, 1.4], [-2.0, 1.4]]
    A.anchor("use_vat", (0, -1.6, 0), yaw=0.0)
    A.anchor("use_beam", (3.0, -1.6, 0), yaw=0.0)
    return A


ASSETS_C = {
    "beacon_pyre": (beacon_pyre, "beacons"),
    "beacon_varda": (beacon_varda, "beacons"),
    "watchtower_nord": (watchtower_nord, "towers"),
    "alehouse_vlandia": (alehouse_vlandia, "relay"),
    "relay_empire": (relay_empire, "relay"),
    "well_station_aserai": (well_station_aserai, "relay"),
    "toll_booth": (toll_booth, "tolls"),
    "toll_empire": (toll_empire, "tolls"),
    "windmill_sails": (windmill_sails, "mills"),
    "windmill_vlandia": (windmill_vlandia, "mills"),
    "animal_mill_aserai": (animal_mill_aserai, "mills"),
    "charcoal_clamp": (charcoal_clamp, "work"),
    "beehives": (beehives, "work"),
    "mine_mouth": (mine_mouth, "work"),
    "salt_pans": (salt_pans, "work"),
    "olive_press": (olive_press, "work"),
    "bath_house_empire": (bath_house_empire, "special"),
    "monastery_vlandia": (lambda: monastery("vlandia"), "special"),
    "monastery_empire": (lambda: monastery("empire"), "special"),
    "zawiya_aserai": (zawiya_aserai, "special"),
    "clochan_battania": (clochan_battania, "huts"),
    "prop_wine_press": (prop_wine_press, "props"),
    "prop_pottery": (prop_pottery, "props"),
    "prop_tanning_vats": (prop_tanning_vats, "props"),
}
