"""catalogue.py's fourth part: churches, mosques and minarets per culture (tools/design/CITIES_1200.md, decision 2: the
user wants our own, 2026-10-25; Calradia's only shrine is empire_house_shrine_a, so native has nothing to kitbash), as
runtime assets like the rest (no editor import needed):

- Empire: a Middle Byzantine cross-in-square church (brick with stone bands, a lead dome on a drum, an apse, a narthex);
- Vlandia: a Romanesque stone church (nave, chancel and apse, a west tower with a spire, a south porch);
- Sturgia: a wooden church (a log nave under a steep roof, the altar and refectory boxes, an onion cupola, a belfry);
- Aserai: a congregational mosque (prayer hall with a dome over the mihrab, an arcaded court with a fountain, a square
  minaret);
- Nord: a stave church (stacked roofs, dragon heads on the gables, a roof turret, a round apse);
- Battania: a holy well (a corbelled well-house over the spring, a rag tree, a cross slab, a ring wall);
- Khuzait: a sacred site (a great ovoo with its pole and cloth lines, deer stones, an offering altar, stone figures).

Each function returns an assetlib.Asset; ASSETS_D maps a name to (function, group). Origin on the ground at the
centre, the main door toward -y, foundations sunk 1 m. The town placement is the cities lane's (CITIES_1200 4)."""
import math

import assetlib
from catalogue_c import _door, _footing, _window

PI = math.pi


def _arched_window(A, x, y, z, w=0.6, h=1.4, rz=0.0, key="beam", lod=1):
    """A tall window with a round head, as a dark board and a disc set on the wall face."""
    A.box(key, w, 0.08, h, at=(x, y, z), rz=rz, lod=lod)
    ax = (math.sin(rz), -math.cos(rz), 0)
    A.cyl(key, w / 2, 0.08, at=(x - ax[0] * 0.04, y - ax[1] * 0.04, z + h), axis=(-ax[0], -ax[1], 0), verts=10, lod=0)


def _cross(A, x, y, z, h=1.2, key="iron"):
    A.beam(key, (x, y, z), (x, y, z + h), t=0.08, lod=1)
    A.beam(key, (x - h * 0.3, y, z + h * 0.7), (x + h * 0.3, y, z + h * 0.7), t=0.06, lod=0)


def _onion(A, x, y, z, r=1.0, key="nord_roof"):
    """An onion cupola standing on z: a swelling lower cone, a tapering upper cone, a cross."""
    A.cone(key, r * 0.75, r * 0.55, at=(x, y, z), r_top=r * 1.15, segments=12, lod=3)
    A.cone(key, r * 1.15, r * 1.55, at=(x, y, z + r * 0.55), r_top=0.06, segments=12, lod=3)
    _cross(A, x, y, z + r * 2.05, h=r * 1.1)


def _dragon_gable(A, x, y_half, z0, rise, s=1.0):
    """Bargeboards crossing above a gable at plane x, the ridge along y: carved dragon heads at the tips."""
    for sg in (-1, 1):
        A.beam("nord_wood", (x, sg * y_half, z0), (x, -sg * 0.55 * s, z0 + rise + 0.6 * s), t=0.1, t2=0.3, lod=2)
        A.box("nord_wood", 0.14, 0.5 * s, 0.3 * s, at=(x, -sg * 0.8 * s, z0 + rise + 0.45 * s), rx=sg * 0.5, lod=0)


def church_empire():
    """A Middle Byzantine cross-in-square church: a 12 m naos of brick banded with stone, its cross arms raised and
    gabled in tile, low corner bays, an octagonal drum with eight windows under a lead dome, the main apse and two small
    ones at the east, a narthex at the west door."""
    A = assetlib.Asset("cwe_church_empire", height=16.5)
    S, H = 12.0, 6.5
    _footing(A, S + 0.6, S + 7.6, at=(0, -0.8))
    A.box("brick", S, S, H, lod=3)
    for z in (1.0, 2.4, 3.8, 5.2):                                                  # stone bands (cloisonne courses)
        A.box("stone_dressed", S + 0.08, S + 0.08, 0.2, at=(0, 0, z), lod=1)
    A.box("stone_dressed", S + 0.3, S + 0.3, 0.45, lod=1)                          # plinth
    for arm in (0, 1):                                                              # the cross arms, raised and gabled
        sx, sy = (5.0, S) if arm else (S, 5.0)
        A.box("brick", sx, sy, 2.0, at=(0, 0, H), lod=3)
        A.prism_roof("tile", S, 5.0, 1.6, at=(0, 0, H + 2.0), rz=PI / 2 if arm else 0.0, over=0.3, thick=0.16, lod=3)
    for sx in (-1, 1):                                                              # the corner bays' low roofs
        for sy in (-1, 1):
            A.pyramid_roof("tile", 3.3, 0.9, at=(sx * 4.35, sy * 4.35, H), over=0.15, thick=0.14, lod=2)
    A.cyl("brick", 2.4, 3.3, at=(0, 0, H + 2.0), verts=8, lod=3)                    # the drum
    for k in range(8):
        a = 2 * PI * (k + 0.5) / 8
        _arched_window(A, 2.32 * math.cos(a), 2.32 * math.sin(a), H + 2.6, w=0.5, h=1.3, rz=a - PI / 2, lod=0)
    A.cyl("stone_dressed", 2.6, 0.22, at=(0, 0, H + 5.3), verts=8, lod=1)
    A.dome("lead", 2.45, at=(0, 0, H + 5.5), rz_scale=0.75, segments=16, lod=3)
    _cross(A, 0, 0, H + 7.3)
    A.cyl("brick", 2.6, 5.6, at=(0, S / 2, 0), verts=14, lod=3)                     # the apse
    A.dome("tile", 2.65, at=(0, S / 2, 5.6), rz_scale=0.55, segments=12, lod=2)
    for sx in (-1, 1):
        A.cyl("brick", 1.3, 4.2, at=(sx * 4.2, S / 2, 0), verts=10, lod=2)
        A.dome("tile", 1.35, at=(sx * 4.2, S / 2, 4.2), rz_scale=0.6, segments=10, lod=1)
    for k in range(3):
        a = PI / 2 + (k - 1) * 0.6
        _arched_window(A, 2.55 * math.cos(a), S / 2 + 2.55 * math.sin(a), 2.4, w=0.45, h=1.3, rz=a - PI / 2, lod=0)
    ny = -S / 2 - 2.0                                                               # the narthex
    A.box("brick", S, 4.0, 5.0, at=(0, ny, 0), lod=3)
    A.box("stone_dressed", S + 0.08, 4.08, 0.2, at=(0, ny, 2.4), lod=1)
    A.prism_roof("tile", S, 4.0, 1.3, at=(0, ny, 5.0), over=0.3, thick=0.16, lod=3)
    _door(A, 0, ny - 2.03, w=1.6, h=2.6)
    A.cyl("stone_dressed", 1.05, 0.1, at=(0, ny - 2.02, 2.6), axis=(0, -1, 0), verts=12, lod=1)
    for x in (-3.8, 3.8):
        _arched_window(A, x, ny - 2.03, 1.6, w=0.7, h=1.4, lod=1)
    for sx in (-1, 1):                                                              # the naos's side windows
        for y in (-3.0, 3.0):
            _arched_window(A, sx * (S / 2 + 0.03), y, 2.6, w=0.6, h=1.6, rz=sx * PI / 2, lod=1)
        _arched_window(A, sx * (S / 2 + 0.03), 0, H + 0.3, w=0.9, h=1.0, rz=sx * PI / 2, lod=0)
    A.hull_box(S, S, H + 2.0)
    A.hull_box(S, 4.0, 5.0, at=(0, ny, 0))
    A.hull_box(5.2, 2.6, 5.6, at=(0, S / 2 + 1.3, 0))
    A.footprint = [[-6.3, -10.3], [6.3, -10.3], [6.3, 8.7], [-6.3, 8.7]]
    A.anchor("passage_church", (0, ny - 2.6, 0), yaw=PI)
    A.anchor("sp_priest", (1.8, ny - 2.9, 0), yaw=PI)
    A.anchor("sp_faithful_1", (-2.0, ny - 3.4, 0), yaw=0.0)
    return A


def church_vlandia():
    """A Romanesque parish church of rubble stone with dressed quoins: an 18 m nave with pilaster buttresses and round-
    headed windows, a lower chancel ending in an apse, a west tower of four stages with paired belfry lights and a slate
    spire, a south porch."""
    A = assetlib.Asset("cwe_church_vlandia", height=27.0)
    L, W, H = 18.0, 8.0, 8.0
    _footing(A, W + 0.6, 36.0, at=(0, 2.5))
    A.box("stone", W, L, H, lod=3)
    A.box("stone_dressed", W + 0.25, L + 0.25, 0.5, lod=1)
    for k in range(5):                                                              # pilaster buttresses
        y = -L / 2 + 1.0 + k * (L - 2.0) / 4
        for sx in (-1, 1):
            A.box("stone_dressed", 0.5, 0.7, H - 1.2, at=(sx * (W / 2 + 0.25), y, 0), lod=1)
    for k in range(4):
        y = -L / 2 + 3.0 + k * 4.0
        for sx in (-1, 1):
            _arched_window(A, sx * (W / 2 + 0.03), y, 4.4, w=0.6, h=1.8, rz=sx * PI / 2)
    A.prism_roof("slate", L, W, 4.6, at=(0, 0, H), rz=PI / 2, over=0.4, thick=0.2, lod=3)
    A.gable_end("stone", W, 4.6, 0.6, at=(0, L / 2 - 0.3, H), rz=PI / 2, lod=2)
    cy = L / 2 + 4.0                                                                # the chancel and apse
    A.box("stone", 6.5, 8.0, 6.5, at=(0, cy, 0), lod=3)
    A.prism_roof("slate", 8.0, 6.5, 3.4, at=(0, cy, 6.5), rz=PI / 2, over=0.3, thick=0.18, lod=3)
    for sx in (-1, 1):
        _arched_window(A, sx * 3.28, cy, 3.4, w=0.5, h=1.5, rz=sx * PI / 2)
    A.cyl("stone", 3.25, 6.5, at=(0, cy + 4.0, 0), verts=14, lod=3)
    A.cone("slate", 3.5, 2.6, at=(0, cy + 4.0, 6.5), r_top=0.2, segments=14, lod=3)
    for k in range(3):
        a = PI / 2 + (k - 1) * 0.65
        _arched_window(A, 3.23 * math.cos(a), cy + 4.0 + 3.23 * math.sin(a), 3.0, w=0.45, h=1.4, rz=a - PI / 2, lod=0)
    ty = -L / 2 - 3.0                                                               # the west tower
    A.box("stone", 6.0, 6.0, 19.0, at=(0, ty, 0), lod=3)
    for z in (6.0, 11.5, 15.0):
        A.box("stone_dressed", 6.2, 6.2, 0.3, at=(0, ty, z), lod=1)
    for side in range(4):
        a = side * PI / 2
        ox, oy = 3.03 * math.sin(a), -3.03 * math.cos(a)
        for dx in (-0.9, 0.9):
            px, py = ox + dx * math.cos(a), ty + oy + dx * math.sin(a)
            _arched_window(A, px, py, 15.8, w=0.6, h=1.9, rz=a, lod=1)
    A.pyramid_roof("slate", 6.0, 7.5, at=(0, ty, 19.0), over=0.3, thick=0.2, lod=3)
    _cross(A, 0, ty, 26.4, h=1.0)
    _door(A, 0, ty - 3.03, w=1.6, h=3.0)
    A.cyl("stone_dressed", 1.0, 0.12, at=(0, ty - 3.04, 3.0), axis=(0, -1, 0), verts=12, lod=1)
    for k in range(3):
        A.box("stone_dressed", 2.6 - k * 0.4, 0.4, 0.17, at=(0, ty - 3.25 - k * 0.4, 0.5 - (k + 1) * 0.17), lod=1)
    px = W / 2 + 1.6                                                                # the south porch
    A.box("stone", 3.2, 3.0, 3.4, at=(px, -3.0, 0), lod=3)
    A.prism_roof("slate", 3.2, 3.0, 1.5, at=(px, -3.0, 3.4), over=0.25, thick=0.15, lod=3)
    _door(A, px + 1.63, -3.0, w=1.2, h=2.3, rz=PI / 2)
    A.hull_box(W, L, H)
    A.hull_box(6.5, 8.0, 6.5, at=(0, cy, 0))
    A.hull_box(4.6, 3.25, 6.5, at=(0, cy + 5.6, 0))
    A.hull_box(6.0, 6.0, 19.0, at=(0, ty, 0))
    A.hull_box(3.2, 3.0, 3.4, at=(px, -3.0, 0))
    A.footprint = [[-4.3, -15.2], [6.2, -15.2], [6.2, 20.5], [-4.3, 20.5]]
    A.anchor("passage_church", (0, ty - 3.7, 0), yaw=PI)
    A.anchor("passage_porch", (px + 2.3, -3.0, 0), yaw=PI / 2)
    A.anchor("bell", (0, ty, 16.5))
    A.anchor("sp_priest", (1.6, ty - 3.9, 0), yaw=PI)
    return A


def church_sturgia():
    """A Sturgian wooden church: a log nave (the 'klet') 7 m square under a steep plank roof with an onion cupola on a
    drum, the lower altar box at the east, the refectory and a gabled porch at the west, a small open belfry on the
    refectory roof."""
    A = assetlib.Asset("cwe_church_sturgia", height=17.0)
    _footing(A, 8.0, 19.5, at=(0, -1.6), key="fieldstone")

    def crib(cx, cy, sx, sy, h, lod_logs=1):
        n = int(h / 0.34)
        for k in range(n):
            z = k * 0.34 + 0.17
            if k % 2 == 0:
                for y in (cy - sy / 2, cy + sy / 2):
                    A.cyl("log_wall", 0.18, sx + 0.6, at=(cx - sx / 2 - 0.3, y, z), axis=(1, 0, 0), verts=8, lod=lod_logs)
            else:
                for x in (cx - sx / 2, cx + sx / 2):
                    A.cyl("log_wall", 0.18, sy + 0.6, at=(x, cy - sy / 2 - 0.3, z), axis=(0, 1, 0), verts=8, lod=lod_logs)
        # (a course has logs on two walls only, so a solid core stands behind them at every level)
        A.box("log_wall", sx - 0.24, sy - 0.24, n * 0.34, at=(cx, cy, 0), lod=(0, lod_logs))
        A.box("log_wall", sx, sy, n * 0.34, at=(cx, cy, 0), lod=(lod_logs + 1, 3))
        return n * 0.34

    hn = crib(0, 0, 7.0, 7.0, 6.2)                                                   # the nave
    A.prism_roof("nord_roof", 7.0, 7.0, 5.0, at=(0, 0, hn), rz=PI / 2, over=0.5, thick=0.18, lod=3)
    A.gable_end("log_wall", 7.0, 5.0, 0.3, at=(0, 3.5, hn), rz=PI / 2, lod=2)
    A.gable_end("log_wall", 7.0, 5.0, 0.3, at=(0, -3.5, hn), rz=PI / 2, lod=2)
    A.cyl("log_wall", 0.75, 1.5, at=(0, 0, hn + 4.3), verts=10, lod=3)              # the drum on the ridge
    _onion(A, 0, 0, hn + 5.8, r=1.0)
    ha = crib(0, 5.85, 5.0, 4.5, 4.4)                                               # the altar box
    A.prism_roof("nord_roof", 4.5, 5.0, 2.4, at=(0, 5.85, ha), rz=PI / 2, over=0.4, thick=0.16, lod=3)
    hr = crib(0, -6.8, 7.4, 6.0, 4.0)                                               # the refectory
    A.prism_roof("nord_roof", 6.0, 7.4, 2.6, at=(0, -6.8, hr), rz=PI / 2, over=0.4, thick=0.16, lod=3)
    for sx in (-1, 1):                                                              # the belfry on its roof
        for sy in (-1, 1):
            A.beam("nord_wood", (sx * 0.8, -8.2 + sy * 0.8, hr + 1.6), (sx * 0.8, -8.2 + sy * 0.8, hr + 4.0), t=0.14, lod=1)
    A.box("nord_wood", 2.0, 2.0, 0.15, at=(0, -8.2, hr + 1.6), lod=1)
    A.pyramid_roof("nord_roof", 1.8, 1.8, at=(0, -8.2, hr + 4.0), over=0.3, thick=0.12, lod=2)
    A.cone("iron", 0.35, 0.5, at=(0, -8.2, hr + 2.9), r_top=0.15, segments=8, lod=0)   # the bell
    _cross(A, 0, -8.2, hr + 5.8, h=0.8)
    py = -9.8 - 1.4                                                                 # the porch
    for sx in (-1, 1):
        A.beam("nord_wood", (sx * 1.1, py - 1.0, 0.4), (sx * 1.1, py - 1.0, 2.8), t=0.18, lod=1)
    A.box("nord_wood", 2.6, 2.8, 0.25, at=(0, py, 0.2), lod=2)
    A.prism_roof("nord_roof", 2.8, 2.6, 1.3, at=(0, py, 2.8), rz=PI / 2, over=0.25, thick=0.12, lod=3)
    for k in range(3):
        A.box("nord_wood", 2.0, 0.35, 0.15, at=(0, py - 1.6 - k * 0.35, 0.2 - (k + 1) * 0.15), lod=1)
    _door(A, 0, -9.85, w=1.1, h=2.0, key="nord_wood", z=0.4)
    for sx in (-1, 1):
        _window(A, sx * 3.55, 0.8, 3.2, w=0.5, h=0.6, rz=sx * PI / 2)
        _window(A, sx * 3.75, -6.8, 2.0, w=0.5, h=0.5, rz=sx * PI / 2)
    A.hull_box(7.0, 7.0, hn)
    A.hull_box(5.0, 4.5, ha, at=(0, 5.85, 0))
    A.hull_box(7.4, 6.0, hr, at=(0, -6.8, 0))
    A.footprint = [[-3.9, -12.5], [3.9, -12.5], [3.9, 8.2], [-3.9, 8.2]]
    A.anchor("passage_church", (0, -10.6, 0), yaw=PI)
    A.anchor("bell", (0, -8.2, hr + 2.9))
    A.anchor("sp_priest", (1.4, -11.0, 0), yaw=PI)
    return A


def _minaret(A, nx, ny):
    """The square minaret of three stages with a lantern (the Almohad ones of the 1190s), its foot at (nx, ny)."""
    A.box("mudbrick", 5.0, 5.0, 24.0, at=(nx, ny, 0), lod=3)
    for z in (8.0, 15.5, 22.5):
        A.box("brick", 5.15, 5.15, 0.35, at=(nx, ny, z), lod=1)
    for side in range(4):
        a = side * PI / 2
        for z in (11.0, 18.5):
            _arched_window(A, nx + 2.53 * math.sin(a), ny - 2.53 * math.cos(a), z, w=0.7, h=1.6, rz=a, lod=1)
    A.box("adobe", 5.8, 5.8, 0.4, at=(nx, ny, 24.0), lod=2)
    for k in range(4):
        a = k * PI / 2
        for d in (-2.0, 0.0, 2.0):
            A.box("adobe", 0.5, 0.5, 0.7, at=(nx + 2.65 * math.sin(a) + d * math.cos(a), ny - 2.65 * math.cos(a) + d * math.sin(a), 24.4), lod=0)
    A.box("mudbrick", 2.6, 2.6, 3.8, at=(nx, ny, 24.4), lod=3)
    A.dome("brick", 1.35, at=(nx, ny, 28.2), rz_scale=0.9, segments=12, lod=2)
    A.cyl("iron", 0.06, 1.3, at=(nx, ny, 29.4), verts=6, lod=0)
    for z, r in ((29.9, 0.22), (30.4, 0.17)):
        A.dome("iron", r, at=(nx, ny, z - r), rz_scale=2.0, segments=8, lod=0)


def mosque_aserai():
    """A congregational mosque: the prayer hall across the qibla side (+y) under a flat roof with merlons and a dome
    over the mihrab bay, its arcaded face on the court; arcaded side halls; the court with a fountain and two palms; the
    gate in the front wall; a square minaret of three stages with a lantern at the front corner (as the Almohad ones
    of the 1190s)."""
    A = assetlib.Asset("cwe_mosque_aserai", height=31.0)
    X, H = 30.0, 7.0
    _footing(A, X + 0.6, 29.6, at=(0, -0.2), key="mudbrick")
    A.box("adobe", X, 12.0, H, at=(0, 8.0, 0), lod=3)                               # the prayer hall
    A.box("adobe", X + 0.2, 12.2, 0.3, at=(0, 8.0, H), lod=3)
    for k in range(13):                                                             # merlons
        x = -X / 2 + 1.2 + k * (X - 2.4) / 12
        for y in (2.0, 14.0):
            A.box("adobe", 0.6, 0.35, 0.7, at=(x, y, H + 0.3), lod=1)
    for k in range(9):                                                              # its arcade on the court
        x = -X / 2 + 1.5 + k * (X - 3.0) / 8
        A.box("stone_dressed", 0.9, 0.5, 5.2, at=(x, 1.8, 0), lod=2)
    for k in range(8):
        x = -X / 2 + 1.5 + (k + 0.5) * (X - 3.0) / 8
        A.box("beam", 2.3, 0.06, 3.6, at=(x, 1.94, 0.6), lod=1)
        A.cyl("beam", 1.15, 0.06, at=(x, 1.97, 4.2), axis=(0, -1, 0), verts=10, lod=0)
    A.box("stone_dressed", X, 0.5, 0.6, at=(0, 1.8, 5.2), lod=2)
    mx, my = 0.0, 11.0                                                              # the dome over the mihrab bay
    A.box("adobe", 6.4, 6.4, 1.8, at=(mx, my, H + 0.3), lod=3)
    A.cyl("adobe", 3.0, 0.9, at=(mx, my, H + 2.1), verts=16, lod=3)
    A.dome("adobe", 3.0, at=(mx, my, H + 3.0), rz_scale=0.9, segments=16, lod=3)
    A.cyl("brick", 0.12, 1.0, at=(mx, my, H + 5.7), verts=6, lod=0)
    A.dome("brick", 0.3, at=(mx, my, H + 6.7), rz_scale=1.2, segments=8, lod=0)
    for sx in (-1, 1):                                                              # the side halls (riwaq)
        A.box("adobe", 4.0, 16.0, 5.0, at=(sx * 13.0, -6.0, 0), lod=3)
        A.box("adobe", 4.2, 16.2, 0.25, at=(sx * 13.0, -6.0, 5.0), lod=2)
        for k in range(6):
            y = -13.2 + k * 2.9
            A.box("stone_dressed", 0.5, 0.7, 3.8, at=(sx * 10.8, y, 0), lod=1)
        for k in range(5):
            y = -13.2 + (k + 0.5) * 2.9
            A.box("beam", 0.06, 2.2, 2.9, at=(sx * 10.94, y, 0.4), lod=1)
    for sx in (-1, 1):                                                              # the front wall and its gate
        A.box("adobe", 8.5, 0.8, 5.5, at=(sx * (2.0 + 4.25), -14.0, 0), lod=3)
    A.box("adobe", 4.0, 1.4, 8.0, at=(0, -14.0, 0), lod=3)
    A.box("beam", 2.2, 0.08, 3.4, at=(0, -14.75, 0), lod=1)
    A.cyl("beam", 1.1, 0.08, at=(0, -14.76, 3.4), axis=(0, -1, 0), verts=12, lod=0)
    A.box("brick", 3.2, 0.1, 0.5, at=(0, -14.78, 5.6), lod=0)
    A.cyl("stone_dressed", 1.6, 0.6, at=(0, -6.0, 0), verts=14, lod=2)              # the fountain
    A.cyl("water", 1.4, 0.02, at=(0, -6.0, 0.5), verts=14, lod=0)
    A.cyl("stone_dressed", 0.25, 1.1, at=(0, -6.0, 0.4), verts=8, lod=0)
    for px, py in ((-6.0, -9.0), (6.5, -3.5)):                                      # palms
        A.beam("log", (px, py, 0), (px + 0.4, py + 0.2, 6.5), t=0.3, lod=3)
        for k in range(9):
            a = 2 * PI * k / 9
            A.beam("moss", (px + 0.4, py + 0.2, 6.5), (px + 0.4 + 2.3 * math.cos(a), py + 0.2 + 2.3 * math.sin(a), 5.4 + 0.4 * math.sin(3 * a)),
                   t=0.5, t2=0.05, lod=2, roll=a)
    nx, ny = -13.0, -12.0                                                           # the minaret
    _minaret(A, nx, ny)
    A.hull_box(X, 12.0, H, at=(0, 8.0, 0))
    for sx in (-1, 1):
        A.hull_box(4.0, 16.0, 5.0, at=(sx * 13.0, -6.0, 0))
        A.hull_box(8.5, 0.8, 5.5, at=(sx * 6.25, -14.0, 0))
    A.hull_box(5.0, 5.0, 24.0, at=(nx, ny, 0))
    A.hull_box(3.2, 3.2, 0.6, at=(0, -6.0, 0))
    A.footprint = [[-15.3, -14.8], [15.3, -14.8], [15.3, 14.3], [-15.3, 14.3]]
    A.anchor("gate", (0, -15.4, 0), yaw=PI)
    A.anchor("passage_prayer_hall", (0, 1.2, 0), yaw=0.0)
    A.anchor("sp_imam", (0, 0.4, 0), yaw=PI)
    A.anchor("sp_muezzin", (nx, ny, 24.4), yaw=PI)
    A.anchor("use_fountain", (0, -7.9, 0))
    A.anchor("fx_well", (0, -6.0, 0.6))
    return A


def church_nord():
    """A stave church: the tall core of dark staves under a steep roof, the low aisle round it under its own roof, a roof
    turret with a spire on the ridge, dragon heads crossing above every gable, the chancel and its round apse with a
    pointed cap, a carved west portal."""
    A = assetlib.Asset("cwe_church_nord", height=18.0)
    _footing(A, 9.6, 17.0, at=(0, 1.8), key="fieldstone")
    A.box("fieldstone", 9.4, 11.4, 0.5, lod=2)
    A.box("nord_wood", 9.0, 11.0, 3.3, at=(0, 0, 0.5), lod=3)                        # the aisle
    for k in range(10):
        y = -5.0 + k * 10.0 / 9
        for sx in (-1, 1):
            A.box("nord_wood", 0.08, 0.14, 3.3, at=(sx * 4.53, y, 0.5), lod=0)
    A.prism_roof("nord_roof", 11.0, 9.0, 1.9, at=(0, 0, 3.8), rz=PI / 2, over=0.5, thick=0.14, lod=3, hip=1.2)
    A.box("nord_wood", 6.0, 8.0, 7.5, at=(0, 0, 0.5), lod=3)                         # the core
    A.prism_roof("nord_roof", 8.0, 6.0, 5.0, at=(0, 0, 8.0), rz=PI / 2, over=0.45, thick=0.14, lod=3)
    A.gable_end("nord_wood", 6.0, 5.0, 0.25, at=(0, 4.0, 8.0), rz=PI / 2, lod=2)
    A.gable_end("nord_wood", 6.0, 5.0, 0.25, at=(0, -4.0, 8.0), rz=PI / 2, lod=2)
    for y in (-4.5, 4.5):
        for sg in (-1, 1):                                                           # the dragon heads on the core's gables
            A.beam("nord_wood", (sg * 3.45, y, 8.0), (-sg * 0.55, y, 13.6), t=0.3, t2=0.1, lod=2)
            A.box("nord_wood", 0.5, 0.14, 0.3, at=(-sg * 0.8, y, 13.45), ry=sg * 0.5, lod=0)
    A.box("nord_wood", 2.0, 2.0, 2.4, at=(0, 0, 11.6), lod=3)                        # the roof turret
    A.prism_roof("nord_roof", 2.0, 2.0, 1.0, at=(0, 0, 14.0), over=0.2, thick=0.1, lod=2)
    A.pyramid_roof("nord_roof", 1.4, 3.2, at=(0, 0, 14.6), over=0.1, thick=0.1, lod=3)
    for sg in (-1, 1):
        A.beam("nord_wood", (sg * 1.1, 0, 14.0), (-sg * 0.2, 0, 15.3), t=0.18, t2=0.08, lod=0)
    A.box("nord_wood", 4.0, 4.0, 5.0, at=(0, 7.5, 0.5), lod=3)                       # the chancel
    A.prism_roof("nord_roof", 4.0, 4.0, 2.8, at=(0, 7.5, 5.5), rz=PI / 2, over=0.35, thick=0.12, lod=3)
    A.cyl("nord_wood", 1.6, 4.5, at=(0, 10.0, 0.5), verts=12, lod=3)                 # the apse
    A.cone("nord_roof", 1.85, 2.2, at=(0, 10.0, 5.0), r_top=0.4, segments=12, lod=3)
    A.cone("nord_roof", 0.6, 1.6, at=(0, 10.0, 7.2), r_top=0.05, segments=8, lod=2)
    for sg in (-1, 1):
        A.beam("nord_wood", (sg * 2.35, 9.6, 5.5), (-sg * 0.4, 9.6, 8.6), t=0.22, t2=0.08, lod=0)
    A.box("nord_wood", 2.4, 0.3, 3.4, at=(0, -5.6, 0.5), lod=2)                      # the portal
    _door(A, 0, -5.8, w=1.3, h=2.6, key="beam", z=0.5)
    for sx in (-1, 1):
        A.beam("nord_wood", (sx * 1.0, -5.85, 0.5), (sx * 0.7, -5.85, 3.6), t=0.12, lod=0)
    for k in range(3):
        A.box("fieldstone", 2.2, 0.4, 0.17, at=(0, -6.0 - k * 0.4, 0.5 - (k + 1) * 0.17), lod=1)
    A.hull_box(9.0, 11.0, 3.8)
    A.hull_box(6.0, 8.0, 8.0)
    A.hull_box(4.0, 4.0, 5.5, at=(0, 7.5, 0))
    A.hull_box(3.2, 1.8, 5.0, at=(0, 10.5, 0))
    A.footprint = [[-4.7, -6.8], [4.7, -6.8], [4.7, 11.7], [-4.7, 11.7]]
    A.anchor("passage_church", (0, -6.6, 0), yaw=PI)
    A.anchor("sp_priest", (1.6, -6.8, 0), yaw=PI)
    return A


def holy_well_battania():
    """A Battanian holy well: the spring under a small corbelled well-house of dry stone, a stone basin before it, a rag
    tree (a hawthorn hung with cloth strips), a cross slab, stepping stones, all in a low ring wall."""
    A = assetlib.Asset("cwe_holy_well_battania", height=4.0)
    A.dome("fieldstone", 1.6, at=(0, 1.2, -0.2), rz_scale=1.15, segments=12, lod=3)  # the well-house
    A.box("fieldstone", 1.4, 0.6, 1.3, at=(0, -0.2, -0.2), lod=2)
    A.box("beam", 0.6, 0.06, 0.8, at=(0, -0.52, 0.0), lod=1)
    A.box("stone_dressed", 1.2, 0.7, 0.16, at=(0, -0.2, 1.1), lod=1)
    A.cyl("fieldstone", 1.1, 0.4, at=(0, -1.6, -0.1), verts=12, lod=2)                # the basin
    A.cyl("water", 0.85, 0.02, at=(0, -1.6, 0.25), verts=12, lod=0)
    tx, ty = 3.0, 0.6                                                              # the rag tree
    A.beam("log", (tx, ty, 0), (tx + 0.3, ty - 0.2, 1.6), t=0.22, lod=3)
    for k, (dx, dy, dz) in enumerate(((1.0, 0.4, 2.6), (-0.8, 0.6, 2.8), (0.2, -1.0, 2.7), (0.9, -0.6, 2.2), (-0.6, -0.5, 2.3))):
        A.beam("log", (tx + 0.3, ty - 0.2, 1.6), (tx + dx, ty + dy, dz), t=0.1, lod=2)
        for r in range(2):
            f = 0.55 + 0.3 * r
            A.box("cloth", 0.08, 0.04, 0.45, at=(tx + 0.3 + (dx - 0.3) * f, ty - 0.2 + (dy + 0.2) * f, 1.6 + (dz - 1.6) * f - 0.5), lod=0)
    A.cone("moss", 1.3, 1.2, at=(tx + 0.2, ty - 0.1, 1.9), r_top=0.4, segments=8, lod=1)
    A.box("stone_dressed", 0.55, 0.2, 1.9, at=(-2.8, -0.8, 0), rz=-0.2, lod=2)       # the cross slab
    A.box("stone_dressed", 0.5, 0.24, 0.08, at=(-2.8, -0.8, 1.45), rz=-0.2, lod=0)
    A.box("stone_dressed", 0.08, 0.24, 0.6, at=(-2.8, -0.8, 1.15), rz=-0.2, lod=0)
    for k in range(4):                                                             # stepping stones
        A.cyl("fieldstone", 0.35, 0.12, at=(0.2 * (k % 2), -2.9 - k * 0.75, -0.05), verts=8, lod=1)
    n, R = 20, 4.6
    for k in range(n):                                                             # the ring wall
        a = 2 * PI * (k + 0.5) / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < 0.35:
            continue
        A.box("fieldstone", 1.4, 0.7, 0.8, at=(R * math.cos(a), R * math.sin(a), -0.15), rz=a + PI / 2, lod=2)
    A.hull_box(2.4, 2.4, 1.8, at=(0, 1.2, 0))
    A.hull_box(0.6, 0.3, 1.9, at=(-2.8, -0.8, 0), rz=-0.2)
    for k in range(n):
        a = 2 * PI * (k + 0.5) / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < 0.35:
            continue
        A.hull_box(1.4, 0.7, 0.65, at=(R * math.cos(a), R * math.sin(a), 0), rz=a + PI / 2)
    A.footprint = [[-1.6, -2.7], [1.6, -2.7], [1.6, 2.8], [-1.6, 2.8]]
    A.anchor("use_well", (0, -2.5, 0), yaw=0.0)
    A.anchor("sp_pilgrim", (1.2, -3.2, 0), yaw=0.0)
    A.anchor("fx_well", (0, -1.6, 0.3))
    return A


def shrine_khuzait():
    """A Khuzait sacred site: a great ovoo (a stone cairn round a birch pole, cloth lines run out to eight short posts),
    a row of carved deer stones, a stone offering table, a line of stone figures (balbal) facing east."""
    A = assetlib.Asset("cwe_shrine_khuzait", height=8.0)
    A.cone("fieldstone", 2.6, 2.4, at=(0, 0, -0.3), r_top=0.8, segments=12, lod=3)   # the ovoo
    A.beam("log", (0, 0, 0), (0, 0, 7.0), t=0.16, lod=3)
    A.beam("iron", (0, 0, 7.0), (0, 0, 7.6), t=0.05, lod=1)
    for dx in (-0.25, 0.25):
        A.beam("iron", (0, 0, 7.2), (dx, 0, 7.6), t=0.04, lod=0)
    for k in range(8):
        a = 2 * PI * k / 8
        px, py = 6.0 * math.cos(a), 6.0 * math.sin(a)
        A.beam("log", (px, py, 0), (px, py, 1.6), t=0.1, lod=2)
        A.beam("rope", (0, 0, 6.2), (px, py, 1.55), t=0.02, lod=1)
        for f in (0.35, 0.55, 0.75):
            A.box("awning", 0.25, 0.04, 0.35, at=(px * f, py * f, 6.2 - (6.2 - 1.55) * f - 0.4), rz=a + PI / 2, lod=0)
    for k in range(3):                                                             # the deer stones
        x = -2.4 + k * 2.4
        A.box("stone_dressed", 0.6, 0.3, 2.6, at=(x, 7.5, -0.2), lod=2)
        for z in (0.9, 1.6, 2.1):
            A.box("stone_dressed", 0.64, 0.34, 0.06, at=(x, 7.5, z), lod=0)
    A.box("stone_dressed", 1.6, 0.9, 0.8, at=(0, -3.8, 0), lod=2)                  # the offering table
    A.box("stone_dressed", 1.8, 1.1, 0.12, at=(0, -3.8, 0.8), lod=1)
    for k in range(3):
        A.cyl("brick", 0.15, 0.3, at=(-0.5 + k * 0.5, -3.8, 0.92), verts=8, r2=0.1, lod=0)
    for k in range(4):                                                             # the stone figures
        x = 6.5
        y = -3.0 + k * 1.6
        A.cyl("stone", 0.22, 1.0, at=(x, y, 0), verts=8, lod=2)
        A.dome("stone", 0.2, at=(x, y, 0.98), rz_scale=1.2, segments=8, lod=1)
    A.hull_box(3.6, 3.6, 1.6)
    A.hull_box(6.0, 0.4, 2.4, at=(0, 7.5, 0))
    A.hull_box(1.6, 0.9, 0.9, at=(0, -3.8, 0))
    A.footprint = [[-2.6, -2.6], [2.6, -2.6], [2.6, 2.6], [-2.6, 2.6]]
    A.anchor("use_altar", (0, -4.8, 0), yaw=0.0)
    A.anchor("sp_shaman", (1.4, -4.6, 0), yaw=0.0)
    return A


def minaret_aserai():
    """A free-standing minaret for the town skylines (CITIES_1200 decision 2): the mosque's three-stage tower with its
    lantern on a stepped plinth, the door to the stair toward -y."""
    A = assetlib.Asset("cwe_minaret_aserai", height=31.0)
    _footing(A, 6.6, 6.6, at=(0, 0), key="mudbrick")
    A.box("stone_dressed", 6.2, 6.2, 0.4, at=(0, 0, 0), lod=2)
    _minaret(A, 0.0, 0.0)
    A.box("beam", 1.1, 0.08, 2.1, at=(0, -2.54, 0.4), lod=1)                        # the stair door
    A.cyl("beam", 0.55, 0.08, at=(0, -2.55, 2.5), axis=(0, -1, 0), verts=10, lod=0)
    A.hull_box(5.0, 5.0, 24.0, at=(0, 0, 0))
    A.hull_box(2.6, 2.6, 3.8, at=(0, 0, 24.4))
    A.footprint = [[-3.3, -3.3], [3.3, -3.3], [3.3, 3.3], [-3.3, 3.3]]
    A.anchor("door", (0, -2.9, 0), yaw=PI)
    A.anchor("sp_muezzin", (0, 0, 24.4), yaw=PI)
    return A


ASSETS_D = {
    "church_empire": (church_empire, "faith"),
    "church_vlandia": (church_vlandia, "faith"),
    "church_sturgia": (church_sturgia, "faith"),
    "mosque_aserai": (mosque_aserai, "faith"),
    "minaret_aserai": (minaret_aserai, "faith"),
    "church_nord": (church_nord, "faith"),
    "holy_well_battania": (holy_well_battania, "faith"),
    "shrine_khuzait": (shrine_khuzait, "faith"),
}
