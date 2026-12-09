"""One Water Field, step S0 (s5_region1/WATER_SYSTEM_REPORT.md 2.3; the user 2026-11-10: "put water wherever we want, have
it work properly, and have it slope downwards naturally"): the builder's water field, field v1 = exactly today's drawn
water -- the sea (native), the water fill's flat planes (local water at their own levels), dry hollows below the sea -- on an
8 m lattice, with the reference lookup (the engine cave WL mirrors it), test vectors and the offline gates.

Classes (per cell, through a per-tile palette):
  SEA 0     a miss: the engine's own sea level and waves (the cave runs native).
  G 1       perched water with the War Sails look (field v2 / S7; not produced by v1).
  L 2       local water at its own level, no waves (today's fill planes).
  VISUAL 3  decorative, treated as the surrounding class (not produced by v1).
  DRY 4     no water at all: the lookup returns -10000 (campaign land under the sea: the dry_land rule).

File CWWF v2 (little-endian):
  header (64 B): 'CWWF', u32 2, f32 sea, f32 lattice (8), u32 cells a tile (32), u32 tiles_x, u32 tiles_y,
                 f32 origin x, f32 origin y, u32 full tiles, u32 test-vector count (0: they are in their own file),
                 f32 map x, f32 map y, pad to 64. The origin is the scene's corner, 0, 0: the engine asks in scene metres. map x,
                 map y: that corner in map metres (a window build's cx0, cy0; 0 on a full map), for offline readers only. Window
                 files before 2026-11-22 carry map metres in the origin (the game never found their water): Reader.at_map /
                 at_scene read both.
  directory: tiles_x * tiles_y entries of 16 B, row by row from origin y:
                 u8 kind (0 uniform, 1 full), u8 uniform class, u16 pad, f32 base level (uniform: its level), u32 data offset
                 (full: from the file start), u32 pad
  full tile data (aligned to 16):
                 u8 palette count (<= 64), 3 pad, then 8 B entries (u8 class, u8 wave scale S (0..255 = 0..1), u16 flood slot,
                 u8 flags (1 swim, 2 wade, 4 ships), 3 pad);
                 then 33 * 33 u16 levels in cm above the tile's base (sample (r, c) at origin + (tile*32 + c, tile*32 + r) * 8 m;
                 65535 = no level);
                 then 32 * 32 u8 cell indices (low 7 bits the palette entry; bit 7 the step bit: no blending across it).
Lookup at (x, y): tile, cell; SEA -> miss (None); DRY -> -10000; L / G / VISUAL -> the bilinear of the cell's four corner levels
(nearest corner when the step bit is set). Levels under the banks are carried on below the ground (rule 5), so a lookup at
a bank reads below ground, i.e. dry, and never jumps to a sentinel.

    python -I tools/world/water_field.py <module dir> <scene> [--build-log path] [--out dir]
writes water_field_<scene>.bin, water_field_vectors_<scene>.bin ('CWWV' v1: u32 n, then n x (f32 x, f32 y, f32 level,
u8 class, 3 pad)), water_field_<scene>_{class,level}.png and water_field_<scene>_gates.txt; exit 1 if a gate fails.
The builder calls build() with its own arrays (--water-field).
"""
import argparse
import math
import os
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

SEA, G, L, VISUAL, DRY = 0, 1, 2, 3, 4
CLASS_NAMES = ('SEA', 'G', 'L', 'VISUAL', 'DRY')
DRY_LEVEL = -10000.0
JUNCTION_OWN = 0.3       # m: v2, a cell with a corner within this of a drawn vertex's level is that vertex's own water
LATTICE = 8.0
TILE = 32
NO_LEVEL = 65535
BANK_UNDER = 0.3        # m: levels carried under a bank stand this far below its ground (report 2.3 rule 5)
L_ABOVE_SEA = 0.3       # a fill plane this little over the sea is the sea's own water (SEA)
MAX_NATIVE_MB = 64.0
DRY_GROW = [0.0]        # --dry-grow M: DRY grown this far into campaign land beside the dry hollows (0 = off, field as before)
DRY_GROW_ABOVE = 20.0   # m: ... only where the coarse ground stands under the sea + this
DRY_FILL = [0.0]        # --dry-fill H: DRY flooded from the dry hollows over campaign land under the sea + H (0 = off)
BURIED_LEVEL = [False] # --ribbon-buried-level: a ribbon vertex under its bank is drawn at its section's W (R-133 step 1)
SEA_END = [False]      # --sea-end-flat: a ribbon's last section at the sea is drawn at the sea (R-121 D036: 9-12 cm over it at the mouth)
MOUTH_FLOOR = [False]  # --mouth-floor: no corner of a river's last cells carried under the sea's level (S5 11-22)
SHORE_GATE = [0.0]      # --shore-gate PCT: FAIL when more than PCT % of the visible shoreline is a stepped clip (0 = report only)
SHORE_TOL = 0.1         # m: a neighbour's ground this far under a water's level counts as the water clipped over it


# ---------------------------------------------------------------------------------------------------------------- inputs

def bilinear_grid(H, sp, xs, ys):
    """Coarse heights H (rows = y, spacing sp, origin 0) at world-local (xs, ys) arrays (broadcast)."""
    fx = np.clip(xs / sp, 0, H.shape[1] - 1.001)
    fy = np.clip(ys / sp, 0, H.shape[0] - 1.001)
    j0 = fx.astype(np.int64); i0 = fy.astype(np.int64)
    tx = fx - j0; ty = fy - i0
    return ((H[i0, j0] * (1 - tx) + H[i0, j0 + 1] * tx) * (1 - ty) + (H[i0 + 1, j0] * (1 - tx) + H[i0 + 1, j0 + 1] * tx) * ty)


def flat_planes(planes_tsv):
    """The fill's flat planes from water_planes_<scene>.tsv (cx, cy, z, sx, sy; tilted sheets and falls left out)."""
    out = []
    for line in open(planes_tsv, encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) < 5:
            continue
        if len(f) >= 10 and f[5] == 'NaN':   # a sloped sheet or a fall (yaw / pitch in columns 9-10)
            continue
        try:
            cx, cy, z, sx, sy = (float(v) for v in f[:5])
        except ValueError:
            continue
        out.append((cx, cy, sx, sy, z))
    return out


# ----------------------------------------------------------------------------------------------------------------- build

FALL_STEP_PAD = 6.0     # m: v2, a fall face's cells for the step bit reach this far up and down the river from the face


def ribbon_tris(ribbons):
    """v2: the ribbons as drawn (water_ribbons_*.tsv sections, world-local): water triangles [((x, y, z) x 3)] -- two a section
    pair, as WaterRibbons.cs meshes them -- and fall faces [(top, foot)] (no water stands on a face)."""
    tris, faces = [], []
    for a, b in zip(ribbons, ribbons[1:]):
        if a['reach'] != b['reach']:
            continue
        if a['fall']:
            faces.append((a, b))
            continue
        q = [(a['lx'], a['ly'], a['W']), (a['rx'], a['ry'], a['W']), (b['rx'], b['ry'], b['W']), (b['lx'], b['ly'], b['W'])]
        tris += [(q[0], q[1], q[2]), (q[0], q[2], q[3])]
    return tris, faces


def tri_cells(lev_cell, tri, k=4, combine=np.fmax):
    """Every cell a water triangle overlaps (tested at k x k points a cell, so a sliver no cell centre or corner lies in still
    counts) takes the triangle's highest level among those points (the higher winning over what the cell holds)."""
    (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = tri
    den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
    if abs(den) < 1e-9:
        return
    n0, n1 = lev_cell.shape
    j0, j1 = max(0, int(min(x0, x1, x2) // LATTICE)), min(n1 - 1, int(max(x0, x1, x2) // LATTICE))
    i0, i1 = max(0, int(min(y0, y1, y2) // LATTICE)), min(n0 - 1, int(max(y0, y1, y2) // LATTICE))
    if j0 > j1 or i0 > i1:
        return
    f = (np.arange(k) + 0.5) / k
    X = (np.arange(j0, j1 + 1)[None, :, None, None] + f[None, None, None, :]) * LATTICE
    Y = (np.arange(i0, i1 + 1)[:, None, None, None] + f[None, None, :, None]) * LATTICE
    l0 = ((y1 - y2) * (X - x2) + (x2 - x1) * (Y - y2)) / den
    l1 = ((y2 - y0) * (X - x2) + (x0 - x2) * (Y - y2)) / den
    l2 = 1 - l0 - l1
    inside = (l0 >= -1e-6) & (l1 >= -1e-6) & (l2 >= -1e-6)
    z = np.where(inside, l0 * z0 + l1 * z1 + l2 * z2, -np.inf).max(axis=(2, 3)).astype(np.float32)
    hit = np.isfinite(z)
    sub = lev_cell[i0:i1 + 1, j0:j1 + 1]
    sub[hit] = combine(sub[hit], z[hit])


def ribbons_into(ribbons, lev_cell, lev, n, H=None, sp=None):
    """v2 (R-50 stage 3): the ribbons' water into the cell levels (cell centres inside a ribbon triangle) and the corner levels
    (corners inside one), the higher winning where water overlaps (v1's rule for planes); the step bit on the cells round each
    fall face (FALL_STEP_PAD m up and down the river), so a lookup never blends across a fall. -> step mask [n, n]."""
    import water_slopes as ws
    tris, faces = ribbon_tris(ribbons)
    # Where ribbons overlap (a tributary's end over its trunk, two campaign lines side by side in one wide band) the LOWER water
    # stands there: water can't stand on water. (The planes keep v1's highest-wins against them.) The drawn heights are the
    # field's, so the drawing follows. rc_hi keeps the highest, to find those overlaps for the gates.
    rc = np.full(lev.shape, np.nan, np.float32)          # the ribbons' own corner levels (lowest)
    rc_hi = np.full(lev.shape, np.nan, np.float32)
    rcell = np.full(lev_cell.shape, np.nan, np.float32)  # the ribbons' own cell levels (lowest)
    for t in tris:
        tri_cells(rcell, t, combine=np.fmin)
        ws.raster_tri(rc, t, LATTICE, (0.0, 0.0), np.fmin, offset=0.0)
        ws.raster_tri(rc_hi, t, LATTICE, (0.0, 0.0), np.fmax, offset=0.0)
    ribbons_into.overlap = np.isfinite(rc) & (rc_hi - rc > 0.05)
    # Junctions the triangles miss: a drawn vertex over its water (ground under W) in a cell whose four corners are all another
    # ribbon's water, none within JUNCTION_OWN of its own level (one reach's edge reaching into its neighbour's cells: cwe_naval_hw3,
    # 11-16, a tributary's 37.36 m over the trunk's 34.82 m at (42487,15969)). The lower water stands there, as where triangles
    # overlap, and the corners count as an overlap (the gate reports them apart).
    if H is not None:
        n_j = 0
        for k_, m_, x_, y_ in ribbon_vertices(ribbons):
            i_, j_ = int(y_ // LATTICE), int(x_ // LATTICE)
            if not (0 <= i_ < n and 0 <= j_ < n):
                continue
            c4 = rc[i_:i_ + 2, j_:j_ + 2]
            w_ = float(ribbons[k_]['W'])
            if not np.isfinite(c4).all():
                continue
            d4 = np.abs(c4 - w_)
            if float(d4.min()) <= JUNCTION_OWN:
                if float(d4.min()) <= 0.05 and float(d4.max()) >= JUNCTION_OWN and \
                        float(bilinear_grid(H, sp, np.array(x_), np.array(y_))) < w_ - 0.05:
                    # (a cell where its own water meets another's: some corners at its level, some JUNCTION_OWN or more off --
                    # a junction too, reported apart; the levels stay as they are)
                    ribbons_into.overlap[i_:i_ + 2, j_:j_ + 2] = True
                continue
            if float(bilinear_grid(H, sp, np.array(x_), np.array(y_))) >= w_ - 0.05:
                continue
            np.fmin(c4, np.float32(w_), out=c4)
            ribbons_into.overlap[i_:i_ + 2, j_:j_ + 2] = True
            rcell[i_, j_] = min(float(rcell[i_, j_]), w_) if np.isfinite(rcell[i_, j_]) else w_
            n_j += 1
        ribbons_into.junctions = n_j
    np.fmax(lev_cell, rcell, out=lev_cell)
    np.fmax(lev, rc, out=lev)
    # A cell whose centre lies outside every ribbon but a corner inside one (the water's edge runs through it) is ribbon water
    # too, at its highest ribbon corner, so a lookup over drawn water is never the sea (v1's S0b rule for small planes).
    cm = np.fmax(np.fmax(rc[:-1, :-1], rc[:-1, 1:]), np.fmax(rc[1:, :-1], rc[1:, 1:]))
    add = np.isnan(lev_cell) & np.isfinite(cm)
    lev_cell[add] = cm[add]
    # A cell holding a drawn ribbon vertex but neither a triangle-covered centre nor corner (a sliver where the ribbon's edge
    # crosses the cell) is ribbon water too, at that section's W: cwe_naval_hww, 11-15, 28 drawn vertices over their water
    # looked the sea up (the gate's 1e9). Only vertices over their water (ground under W, the gate's own test): every edge vertex
    # made the Sargot replay's floating water 12 -> 33 (a cell's area past the drawn edge stood under W).
    for k_, m_, x_, y_ in ribbon_vertices(ribbons):
        i_, j_ = int(y_ // LATTICE), int(x_ // LATTICE)
        if not (0 <= i_ < n and 0 <= j_ < n and np.isnan(lev_cell[i_, j_])):
            continue
        if H is not None and float(bilinear_grid(H, sp, np.array(x_), np.array(y_))) >= ribbons[k_]['W'] - 0.05:
            continue
        lev_cell[i_, j_] = np.float32(ribbons[k_]['W'])
        add[i_, j_] = True
    ribbons_into.corner = np.isfinite(rc)
    ribbons_into.cells = np.isfinite(rcell) | add       # (palette flag 8: these cells' water is drawn by the ribbons)
    step = np.zeros((n, n), np.float32) * np.nan
    for a, b in faces:
        dx, dy = b['x'] - a['x'], b['y'] - a['y']
        L = max(math.hypot(dx, dy), 1e-6)
        ux, uy = dx / L * FALL_STEP_PAD, dy / L * FALL_STEP_PAD
        # (a band as wide as the wider of top and foot on each side: the foot's lower water has the narrower edges, and a band
        # tapering to it left the top's outer cells blending over the fall)
        def side(s, e):
            return (s[e + 'x'] - s['x'], s[e + 'y'] - s['y'])
        def wider(v):        # (one more cell out: the band's edge on the ribbon's own edge left that edge's cells out)
            h = max(math.hypot(*v), 1e-6)
            return (v[0] * (h + LATTICE) / h, v[1] * (h + LATTICE) / h)
        lv = wider(max(side(a, 'l'), side(b, 'l'), key=lambda v: math.hypot(*v)))
        rv = wider(max(side(a, 'r'), side(b, 'r'), key=lambda v: math.hypot(*v)))
        q = [(a['x'] + lv[0] - ux, a['y'] + lv[1] - uy, 1.0), (a['x'] + rv[0] - ux, a['y'] + rv[1] - uy, 1.0),
             (b['x'] + rv[0] + ux, b['y'] + rv[1] + uy, 1.0), (b['x'] + lv[0] + ux, b['y'] + lv[1] + uy, 1.0)]
        for t in ((q[0], q[1], q[2]), (q[0], q[2], q[3])):
            ws.raster_tri(step, t, LATTICE, (0.0, 0.0), np.fmax, offset=0.5)
    # A lateral fall: a cell whose ribbon corners span STEP_MIN or more without a fall face across it -- a bend folding its upper
    # water beside its own lower reach past a fall (the Sargot replay, 11-14: line 6 at (15129, 22500), 58.3 m beside 53.1 m),
    # two ribbons side by side at different levels. Bilinear there tilts a 5 m sheet across 8 m; the step bit keeps each corner's
    # own level (nearest corner), as at a fall.
    hi = np.fmax(np.fmax(rc[:-1, :-1], rc[:-1, 1:]), np.fmax(rc[1:, :-1], rc[1:, 1:]))
    lo = np.fmin(np.fmin(rc[:-1, :-1], rc[:-1, 1:]), np.fmin(rc[1:, :-1], rc[1:, 1:]))
    span = hi - lo
    lateral = np.isfinite(span) & (span >= ws.STEP_MIN[0])
    ribbons_into.lateral = int((lateral & ~np.isfinite(step)).sum())
    return np.isfinite(step) | lateral


def build(H, sp, sea, planes, dry_cells, size, log=print, ribbons=None, land_cells=None):
    """The field v1 on the 8 m lattice over a map `size` m a side (origin 0).
    H: coarse heights (rows = y, spacing sp); planes: [(cx, cy, sx, sy, z)] flat fill planes (world-local);
    dry_cells(xc, yc) -> bool array: True where a cell centre is campaign land under the sea (the dry_land rule).
    ribbons (v2, R-50 stage 3; None = v1 exactly): water_ribbons sections, world-local -- the sloped rivers as drawn.
    Returns dict(cls [n, n] u8 per cell, lev [n+1, n+1] f32 per sample (NaN none), sea, n, cells; v2: step, ribbons)."""
    n = int(math.ceil(size / LATTICE / TILE)) * TILE           # cells a side, whole tiles
    xc = (np.arange(n) + 0.5) * LATTICE                         # cell centres
    xs = np.arange(n + 1) * LATTICE                             # samples (cell corners)
    cls = np.zeros((n, n), np.uint8)                            # SEA everywhere to start
    # Local water: each flat plane over the sea + L_ABOVE_SEA, rasterised on cells (centre inside the box) and samples
    # (corner inside the box); the highest wins where boxes overlap (as open_edges' cover).
    lev_cell = np.full((n, n), np.nan, np.float32)
    lev = np.full((n + 1, n + 1), np.nan, np.float32)
    touch = np.full((n + 1, n + 1), np.nan, np.float32)        # S0b: corners of the cells a box touches (no box covering them)
    n_l = 0
    for cx, cy, sx, sy, z in planes:
        if z <= sea + L_ABOVE_SEA:
            continue
        n_l += 1
        j0, j1 = int(math.ceil((cx - sx / 2) / LATTICE - 0.5)), int(math.floor((cx + sx / 2) / LATTICE - 0.5))
        i0, i1 = int(math.ceil((cy - sy / 2) / LATTICE - 0.5)), int(math.floor((cy + sy / 2) / LATTICE - 0.5))
        j0, i0 = max(j0, 0), max(i0, 0); j1, i1 = min(j1, n - 1), min(i1, n - 1)
        if j0 <= j1 and i0 <= i1:
            w = lev_cell[i0:i1 + 1, j0:j1 + 1]
            np.fmax(w, np.float32(z), out=w)
        else:
            # S0b: a plane holding no cell centre (under ~8 m a side, or a thin strip between centres) takes the cell under its
            # own centre, so a lookup there is local water at its level, not the sea or a neighbour's (rebuild B: 1.9 m low).
            jc, ic = int(min(max(cx // LATTICE, 0), n - 1)), int(min(max(cy // LATTICE, 0), n - 1))
            lev_cell[ic, jc] = np.fmax(lev_cell[ic, jc], np.float32(z))
        # S0b: the corners of every cell the box touches, where no box covers them: the box's level (carried under the ground
        # below if the ground there is under it, as rule 5), so a plane narrower than the lattice still reads its own level.
        t0, t1 = int(max(math.floor((cx - sx / 2) / LATTICE), 0)), int(min(math.floor((cx + sx / 2) / LATTICE) + 1, n))
        u0, u1 = int(max(math.floor((cy - sy / 2) / LATTICE), 0)), int(min(math.floor((cy + sy / 2) / LATTICE) + 1, n))
        w = touch[u0:u1 + 1, t0:t1 + 1]
        np.fmax(w, np.float32(z), out=w)
        k0, k1 = int(math.ceil((cx - sx / 2) / LATTICE)), int(math.floor((cx + sx / 2) / LATTICE))
        r0, r1 = int(math.ceil((cy - sy / 2) / LATTICE)), int(math.floor((cy + sy / 2) / LATTICE))
        k0, r0 = max(k0, 0), max(r0, 0); k1, r1 = min(k1, n), min(r1, n)
        if k0 <= k1 and r0 <= r1:
            w = lev[r0:r1 + 1, k0:k1 + 1]
            np.fmax(w, np.float32(z), out=w)
    step = None
    if ribbons:
        step = ribbons_into(ribbons, lev_cell, lev, n, H=H, sp=sp)
    wet_l = np.isfinite(lev_cell)
    cls[wet_l] = L
    if step is not None:
        step &= wet_l
    # Dry hollows: campaign land under the sea (cells not already local water).
    dry = np.zeros((n, n), bool)
    CH = 1024
    for i0 in range(0, n, CH):
        X, Y = np.meshgrid(xc, xc[i0:i0 + CH])
        dry[i0:i0 + CH] = dry_cells(X, Y)
    dry &= ~wet_l
    if DRY_GROW[0] > 0 and land_cells is not None and dry.any():
        # --dry-grow M (S5 16-11): DRY grown up to M m into SEA cells of campaign land (the dry rule's no-water mask, height left
        # out) whose coarse ground is under the sea + DRY_GROW_ABOVE. V1's in-game pair (chain4c): at hideout_mountain_1 / _14 /
        # steppe_18 the native cores' fine ground lies under the sea past the patch the 12.7 m heights call under it -- those
        # cells stayed SEA and the sea stood over them, a wall of water beside the DRY floor. DRY over ground above the sea draws
        # nothing different (no water there either way).
        k = int(math.ceil(DRY_GROW[0] / LATTICE))
        g = dry.copy()
        for di in range(-k, k + 1):              # (a disc: 4-neighbour steps grew a diamond -- the staircase again)
            for dj in range(-k, k + 1):
                if (di or dj) and (di * di + dj * dj) * LATTICE * LATTICE <= DRY_GROW[0] * DRY_GROW[0]:
                    g[max(di, 0):n + min(di, 0), max(dj, 0):n + min(dj, 0)] |= dry[max(-di, 0):n - max(di, 0), max(-dj, 0):n - max(dj, 0)]
        cand = g & ~dry & ~wet_l & (cls == SEA)
        ci, cj = np.nonzero(cand)
        if len(ci):
            X, Y = xc[cj], xc[ci]
            ok_ = land_cells(X, Y) & (bilinear_grid(H, sp, X, Y) < sea + DRY_GROW_ABOVE)
            dry[ci[ok_], cj[ok_]] = True
            log(f'water field: --dry-grow {DRY_GROW[0]:g} m -- {int(ok_.sum())} cells of campaign land beside the dry hollows made DRY')
    if DRY_FILL[0] > 0 and land_cells is not None and dry.any():
        # --dry-fill H (S5 16-11): DRY flooded from the dry hollows through 4-connected SEA cells of campaign land whose coarse
        # ground is under the sea + H. chain4e's probe: round hideout_mountain_14 / steppe_18 the ground beside the hollows is
        # coast_fix's flats at the sea + 0.1 m (27.30); left SEA, the sea's waves wash over them and stop in a staircase at the
        # DRY cells. The dry rule's water (campaign wet faces grown 40 m, lanes, planes, ports) is never filled, so a beach
        # keeps its waves.
        cand = np.zeros((n, n), bool)
        for i0 in range(0, n, CH):
            X, Y = np.meshgrid(xc, xc[i0:i0 + CH])
            cand[i0:i0 + CH] = land_cells(X, Y) & (bilinear_grid(H, sp, X, Y) < sea + DRY_FILL[0])
        cand &= ~wet_l & (cls == SEA)
        import oddity_gate as og_
        comp, rows, _, _ = og_.label_runs(cand | dry)
        seed = set()
        for i in range(n):
            st, en, ids = rows[i]
            for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
                if dry[i, s_:e_].any():
                    seed.add(int(comp[k]))
        fill = np.zeros((n, n), bool)
        for i in range(n):
            st, en, ids = rows[i]
            for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
                if int(comp[k]) in seed:
                    fill[i, s_:e_] = True
        fill &= cand & ~dry
        dry |= fill
        log(f'water field: --dry-fill {DRY_FILL[0]:g} m -- {int(fill.sum())} cells of low campaign land joined to the dry hollows made DRY')
    cls[dry] = DRY
    # Rule 5: every corner of an L cell has a level. A corner no box covers takes its cell's level, carried under the bank:
    # min(that level, ground - BANK_UNDER), so a bilinear lookup on the bank reads below ground.
    need = np.zeros((n + 1, n + 1), bool)
    for di in (0, 1):
        for dj in (0, 1):
            need[di:di + n, dj:dj + n] |= wet_l
    miss = need & ~np.isfinite(lev)
    if miss.any():
        # the highest adjacent L cell's level
        adj = np.full((n + 1, n + 1), -np.inf, np.float32)
        lc = np.where(wet_l, lev_cell, -np.inf).astype(np.float32)
        for di in (0, 1):
            for dj in (0, 1):
                w = adj[di:di + n, dj:dj + n]
                np.maximum(w, lc, out=w)
        r, c = np.nonzero(miss)
        g = bilinear_grid(H, sp, c * LATTICE, r * LATTICE).astype(np.float32)
        # (S0b: a corner a box touches takes that box's level where the ground stands over it -- a rim, dry by the level
        # test -- and is carried under the ground where it doesn't, so water never shows outside a drawn box)
        t = touch[r, c]
        own = np.isfinite(t) & (g >= t)
        under = np.minimum(np.where(np.isfinite(t), np.maximum(t, adj[r, c]), adj[r, c]), g - BANK_UNDER)
        if MOUTH_FLOOR[0]:
            # --mouth-floor: a corner in the open sea (ground under it, a SEA cell beside it, no DRY one) is never carried under the
            # sea's own level -- "under the ground" there is the sea bed, and the river's last cells dropped to it: rm89d1 at
            # the mouth (18925,21060), 13 cells up to 3.3 m under the sea, the ribbon's end drawn down with them (S5, 11-22)
            at_sea = np.zeros((n + 1, n + 1), bool)
            at_dry = np.zeros((n + 1, n + 1), bool)
            for di in (0, 1):
                for dj in (0, 1):
                    at_sea[di:di + n, dj:dj + n] |= cls == SEA
                    at_dry[di:di + n, dj:dj + n] |= cls == DRY
            low = at_sea[r, c] & ~at_dry[r, c] & (g < sea) & (under < sea)
            under = np.where(low, np.float32(sea), under)
            log(f'water field: --mouth-floor -- {int(low.sum())} corners at river mouths kept at the sea (the sea bed is no bank)')
        lev[r, c] = np.where(own, t, under)
    log(f'water field v1: {n} x {n} cells of {LATTICE:.0f} m; {n_l} fill planes as L ({int(wet_l.sum())} cells), '
        f'{int(dry.sum())} DRY cells ({dry.sum() * LATTICE * LATTICE / 1e6:.1f} km2), {int(miss.sum())} bank corners carried under')
    if ribbons:
        log(f'water field v2: {len(ribbons)} ribbon sections as L, {int(step.sum())} cells with the step bit (round '
            f'{sum(1 for a in ribbons if a["fall"])} fall faces; {getattr(ribbons_into, "lateral", 0)} more on lateral falls, where '
            f'ribbon corners {__import__("water_slopes").STEP_MIN[0]:g} m or more apart meet in one cell)')
        return dict(cls=cls, lev=lev, lev_cell=lev_cell, sea=float(sea), n=n, step=step, ribbons=ribbons, rib_corner=ribbons_into.corner, rib_overlap=ribbons_into.overlap,
                    rib_cells=ribbons_into.cells & (cls == L))
    return dict(cls=cls, lev=lev, lev_cell=lev_cell, sea=float(sea), n=n)


# ---------------------------------------------------------------------------------------------------------------- encode

def encode(field, ox=0.0, oy=0.0, map_x=0.0, map_y=0.0):
    """CWWF v2 bytes of a field. ox, oy: what the engine's coordinates lose to become the field's (0 for every scene); map_x,
    map_y: the scene's corner in map metres."""
    cls, lev, sea, n = field['cls'], field['lev'], field['sea'], field['n']
    tn = n // TILE
    header = bytearray(64)
    struct.pack_into('<4sIffIIIff', header, 0, b'CWWF', 2, sea, LATTICE, TILE, tn, tn, ox, oy)
    struct.pack_into('<ff', header, 44, map_x, map_y)
    directory = bytearray(16 * tn * tn)
    blobs = []
    off = 64 + len(directory)
    full = 0
    for ty in range(tn):
        for tx in range(tn):
            k = ty * tn + tx
            c = cls[ty * TILE:(ty + 1) * TILE, tx * TILE:(tx + 1) * TILE]
            u = np.unique(c)
            if len(u) == 1 and u[0] in (SEA, DRY):
                struct.pack_into('<BBHfII', directory, 16 * k, 0, int(u[0]), 0, DRY_LEVEL if u[0] == DRY else 0.0, 0, 0)
                continue
            full += 1
            s = lev[ty * TILE:(ty + 1) * TILE + 1, tx * TILE:(tx + 1) * TILE + 1]
            fin = np.isfinite(s)
            base = float(np.floor(np.min(s[fin]) * 100) / 100) if fin.any() else 0.0
            q = np.full(s.shape, NO_LEVEL, np.uint16)
            if fin.any():
                cm = np.round((s[fin] - base) * 100)
                if cm.max() >= NO_LEVEL:
                    raise ValueError(f'tile ({tx},{ty}): levels span {cm.max() / 100:.1f} m, over u16 cm')
                q[fin] = cm.astype(np.uint16)
            # v1: one palette entry per class present. v2 (ribbons): an L cell the ribbons draw gets its own entry with flag 8
            # ("drawn by ribbons": S5's V2 leaves it to them), keyed class * 2 + ribbon.
            rib = field.get('rib_cells')
            key = c.astype(np.int32) * 2 + (rib[ty * TILE:(ty + 1) * TILE, tx * TILE:(tx + 1) * TILE].astype(np.int32) if rib is not None else 0)
            pal = sorted(int(v) for v in np.unique(key))
            if len(pal) > 64:
                raise ValueError('palette over 64')
            idx = np.zeros(c.shape, np.uint8)
            for p, kv in enumerate(pal):
                idx[key == kv] = p
            if field.get('step') is not None:   # (v2: the step bit, bit 7, on the cells round a fall)
                idx[field['step'][ty * TILE:(ty + 1) * TILE, tx * TILE:(tx + 1) * TILE]] |= 0x80
            blob = bytearray(struct.pack('<B3x', len(pal)))
            for kv in pal:
                cl = kv // 2
                flags = (0 if cl in (SEA, DRY) else 1 | 2 | 4) | (8 if kv % 2 else 0)
                blob += struct.pack('<BBHB3x', cl, 255 if cl in (SEA, G) else 0, 0, flags)
            blob += q.astype('<u2').tobytes()
            blob += idx.tobytes()
            while len(blob) % 16:
                blob += b'\0'
            struct.pack_into('<BBHfII', directory, 16 * k, 1, 0, 0, base, off, 0)
            blobs.append(bytes(blob))
            off += len(blob)
    struct.pack_into('<I', header, 36, full)
    return bytes(header) + bytes(directory) + b''.join(blobs)


# ---------------------------------------------------------------------------------------------------------------- lookup

def encode_scene(field, cx0, cy0):
    """The bytes a built scene gets: origin 0, 0 (the engine asks in scene metres); cx0, cy0, its corner in map metres, beside."""
    return encode(field, 0.0, 0.0, cx0, cy0)


class Reader:
    """The reference lookup on a CWWF v2 file's bytes: what the engine cave WL and the C# reader must return."""

    def __init__(self, data):
        self.d = data
        (magic, ver, self.sea, self.lat, self.tile, self.tx, self.ty, self.ox, self.oy, self.full) = struct.unpack_from('<4sIffIIIffI', data, 0)
        if magic != b'CWWF' or ver != 2:
            raise ValueError('not a CWWF v2 field')
        mx, my = struct.unpack_from('<ff', data, 44)
        # the scene's corner in map metres: the header's map x, y, or (a window file of before 2026-11-22) its origin
        self.map_x, self.map_y = self.ox + mx, self.oy + my

    def at_scene(self, x, y):
        """at() for scene metres (a full map's are its map metres), files of both kinds."""
        return self.at(x + self.ox, y + self.oy)

    def at_map(self, x, y):
        """at() for map metres, files of both kinds."""
        return self.at(x - self.map_x + self.ox, y - self.map_y + self.oy)

    def at(self, x, y):
        """The raw lookup, as the engine makes it (its x, y are scene metres): (class, level): level None for SEA (a miss), DRY_LEVEL for DRY, else the bilinear water level."""
        fx, fy = (x - self.ox) / self.lat, (y - self.oy) / self.lat
        if fx < 0 or fy < 0:
            return SEA, None
        ci, cj = int(fy), int(fx)
        t_i, t_j = ci // self.tile, cj // self.tile
        if t_i >= self.ty or t_j >= self.tx:
            return SEA, None
        kind, ucls, _, base, off, _ = struct.unpack_from('<BBHfII', self.d, 64 + 16 * (t_i * self.tx + t_j))
        if kind == 0:
            return (DRY, DRY_LEVEL) if ucls == DRY else (SEA, None)
        npal = self.d[off]
        li, lj = ci - t_i * self.tile, cj - t_j * self.tile
        lev_off = off + 4 + 8 * npal
        idx_off = lev_off + 2 * (self.tile + 1) ** 2
        b = self.d[idx_off + li * self.tile + lj]
        cls = self.d[off + 4 + 8 * (b & 0x7F)]
        if cls == SEA:
            return SEA, None
        if cls == DRY:
            return DRY, DRY_LEVEL
        w = self.tile + 1
        q = [struct.unpack_from('<H', self.d, lev_off + 2 * ((li + di) * w + lj + dj))[0] for di in (0, 1) for dj in (0, 1)]
        if NO_LEVEL in q:
            return cls, None                                   # (a builder error: the gates catch it)
        h = [base + v / 100.0 for v in q]
        tx_, ty_ = fx - cj, fy - ci
        if b & 0x80:   # step bit: nearest corner
            return cls, h[(1 if ty_ >= 0.5 else 0) * 2 + (1 if tx_ >= 0.5 else 0)]
        return cls, (h[0] * (1 - tx_) + h[1] * tx_) * (1 - ty_) + (h[2] * (1 - tx_) + h[3] * tx_) * ty_


# ----------------------------------------------------------------------------------------------------------------- gates

ACROSS = 5              # v2: ribbon vertices across a section (left edge to right edge), as WaterRibbons.cs meshes them


def ribbon_vertices(ribbons):
    """[(section index, m, x, y)]: each section's ACROSS vertices, left (m 0) to right."""
    out = []
    for k, s in enumerate(ribbons):
        for m in range(ACROSS):
            f = m / (ACROSS - 1)
            out.append((k, m, s['lx'] + (s['rx'] - s['lx']) * f, s['ly'] + (s['ry'] - s['ly']) * f))
    return out


def sea_end_vertices(ribbons, sea, H, sp):
    """The drawn vertices (section, m) of every reach's last section that the plan puts AT the sea (2 cm), where its water shows
    (ground 5 cm under it: an edge vertex under the bank is tucked there by design and is not a lip)."""
    ends = {k for k, s in enumerate(ribbons) if (k + 1 == len(ribbons) or ribbons[k + 1]['reach'] != s['reach']) and abs(s['W'] - sea) <= 0.02}
    return {(k, m) for k, m, x, y in ribbon_vertices(ribbons) if k in ends and float(bilinear_grid(H, sp, np.array(x), np.array(y))) < ribbons[k]['W'] - 0.05}


def buried_vertices(ribbons, H, sp):
    """(R-133 step 1, --ribbon-buried-level) The drawn vertices (section, m) under their bank: ground at or over the section's W
    less 5 cm, the v2 gate's own test for a vertex whose water does not show. The field's lookup there can be another water's
    level (a fall's top, a tributary beside its trunk, a steep reach's upstream corners on the 8 m lattice); drawn at it, the
    sheet climbed the bank (vc11: 146 such vertices, up to 5.5 m). Drawn at W the section stays level across, and no gate
    changes: W10 and the v2 gate judge only vertices whose water shows."""
    return {(k, m) for k, m, x, y in ribbon_vertices(ribbons)
            if float(bilinear_grid(H, sp, np.array(x), np.array(y))) >= ribbons[k]['W'] - 0.05}


def flat_vertices(ribbons, sea, H, sp):
    """The vertices drawn at their section's W instead of the field's lookup: --sea-end-flat's and --ribbon-buried-level's."""
    out = set(sea_end_vertices(ribbons, sea, H, sp)) if SEA_END[0] else set()
    if BURIED_LEVEL[0]:
        out |= buried_vertices(ribbons, H, sp)
    return out


def ribbon_heights(ribbons, rd, sea_ends=()):
    """Each ribbon vertex's height from the field itself (the lookup the engine makes), so the drawn water and the water
    gameplay feels are one surface; a vertex the lookup has no level for (beyond the field's water) keeps its section's W.
    sea_ends (--sea-end-flat): vertices drawn at their section's W instead, the sea's level: the field's 8 m lattice rounds the
    kink where the slope meets the flat sea, and the ribbon ended over it (9-12 cm at the Sargot mouth, rm89d3).
    -> {(section, m): z} for writing into the ribbon file."""
    z = {}
    for k, m, x, y in ribbon_vertices(ribbons):
        c, v = rd.at_scene(x, y)
        z[(k, m)] = v if (v is not None and c == L and (k, m) not in sea_ends) else ribbons[k]['W']
    return z


def write_ribbon_heights(path, z):
    """The ribbon file with the ACROSS vertex heights as its last columns (replacing any a previous run wrote)."""
    rows = [l.rstrip('\n') for l in open(path, encoding='utf-8')]
    out, k = [], 0
    for r in rows:
        if r.startswith('#') or not r.strip():
            out.append(r)
            continue
        f = r.split('\t')[:14]
        f += [f'{z[(k, m)]:.3f}' for m in range(ACROSS)]
        out.append('\t'.join(f))
        k += 1
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(out) + '\n')


class RibbonIndex:
    """v2 gates: the drawn ribbon level at a point (the highest water triangle holding it, None outside every ribbon)."""

    B = 64.0

    def __init__(self, ribbons):
        self.tris, self.faces = ribbon_tris(ribbons)
        self.bins = {}
        for k, t in enumerate(self.tris):
            xs, ys = [p[0] for p in t], [p[1] for p in t]
            for bi in range(int(min(ys) // self.B), int(max(ys) // self.B) + 1):
                for bj in range(int(min(xs) // self.B), int(max(xs) // self.B) + 1):
                    self.bins.setdefault((bi, bj), []).append(k)

    def at(self, x, y):
        best = None
        for k in self.bins.get((int(y // self.B), int(x // self.B)), ()):
            (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = self.tris[k]
            den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
            if abs(den) < 1e-9:
                continue
            l0 = ((y1 - y2) * (x - x2) + (x2 - x1) * (y - y2)) / den
            l1 = ((y2 - y0) * (x - x2) + (x0 - x2) * (y - y2)) / den
            l2 = 1 - l0 - l1
            if l0 >= -1e-6 and l1 >= -1e-6 and l2 >= -1e-6:
                z = l0 * z0 + l1 * z1 + l2 * z2
                best = z if best is None else max(best, z)
        return best


def shore_gate(field, H, sp, sea_drawn, png=None, log=print):
    """The shoreline jaggedness gate (S5 2026-11-16; the user: "a natural smooth bank on rivers, lakes, ponds, beaches ... A lot
    of the pictures you showed looked quite jagged"). On the 8 m lattice: a cell shows water when its level (the drawn sea for
    SEA, its own level for L / G / VISUAL) stands over its ground (the coarse heights at its centre). Every cell edge between a
    showing cell and one that doesn't is shoreline; it is a natural edge when the neighbour's ground stands over the water (the
    terrain draws the line there, at the terrain's own resolution) and a STEPPED CLIP when the neighbour's ground is lower: the
    water ends in mid-air at a cell edge -- the field's DRY next to SEA, a plane's tile edge, a ribbon's side. Two showing cells
    at levels apart by more than 0.3 m are a level step (falls, a ribbon over the sea: info). Returns (ok, lines, stats);
    png: a heat map of the stepped clips per 1 km tile. Turning angle per metre needs the contour tracer (shore stage 2): n/a."""
    cls, n = field['cls'], field['n']
    lev_cell = field.get('lev_cell')
    xc = (np.arange(n) + 0.5) * LATTICE
    CH = 512
    tile = int(round(1000.0 / LATTICE))
    nt = (n + tile - 1) // tile
    heat = np.zeros((nt, nt), np.int64)
    shore = stepped = steps = 0
    prev = None   # (the last row of the previous chunk: level, show, ground)
    for i0 in range(0, n, CH):
        i1 = min(n, i0 + CH)
        X, Y = np.meshgrid(xc, xc[i0:i1])
        g = bilinear_grid(H, sp, X, Y).astype(np.float32)
        c = cls[i0:i1]
        lv = np.full(c.shape, np.nan, np.float32)
        lv[c == SEA] = sea_drawn
        if lev_cell is not None:
            own = (c == L) | (c == G) | (c == VISUAL)
            lv[own] = lev_cell[i0:i1][own]
        show = np.isfinite(lv) & (lv > g + 0.02)
        pairs = [(show[:, :-1], lv[:, :-1], show[:, 1:], lv[:, 1:], g[:, 1:], g[:, :-1], (slice(None), slice(0, -1))),
                 (show[:-1, :], lv[:-1, :], show[1:, :], lv[1:, :], g[1:, :], g[:-1, :], (slice(0, -1), slice(None)))]
        if prev is not None:
            pl, ps, pg = prev
            pairs.append((ps[None, :], pl[None, :], show[:1, :], lv[:1, :], g[:1, :], pg[None, :], None))
        for sa, la, sb, lb, gb, ga, where in pairs:
            for s1, l1, s2, l2, g2 in ((sa, la, sb, lb, gb), (sb, lb, sa, la, ga)):
                edge = s1 & ~s2
                shore += int(edge.sum())
                clip = edge & (g2 < l1 - SHORE_TOL)
                stepped += int(clip.sum())
                if where is not None and clip.any():
                    ii, jj = np.nonzero(clip)
                    np.add.at(heat, ((ii + i0) // tile, jj // tile), 1)
            both = sa & sb & (np.abs(la - lb) > 0.3)
            steps += int(both.sum())
        prev = (lv[-1].copy(), show[-1].copy(), g[-1].copy())
    share = 100.0 * stepped / max(shore, 1)
    worst = np.argsort(heat.ravel())[::-1][:8]
    top = '; '.join(f'({(k % nt) * 1000 + 500:.0f},{(k // nt) * 1000 + 500:.0f}) {heat.ravel()[k] * LATTICE:.0f} m'
                    for k in worst if heat.ravel()[k] > 0)
    ok = SHORE_GATE[0] <= 0 or share <= SHORE_GATE[0]
    word = 'info' if SHORE_GATE[0] <= 0 else ('PASS' if ok else 'FAIL')
    lines = [f'{word} shoreline jaggedness: {shore * LATTICE / 1000:.1f} km of visible shoreline on the 8 m lattice, {stepped * LATTICE / 1000:.2f} km of it '
             f'stepped clips ({share:.2f} %: water ending over lower ground at a cell edge; gate {SHORE_GATE[0]:g} %, 0 = report only); '
             f'{steps * LATTICE / 1000:.2f} km of level steps between waters; turning angle per metre n/a (needs the contour tracer); '
             f'worst 1 km tiles: {top or "none"}']
    if png:
        try:
            from PIL import Image
            h = heat.astype(np.float64)
            img = (255 * np.clip(h / max(1.0, np.percentile(h[h > 0], 99) if (h > 0).any() else 1.0), 0, 1)).astype(np.uint8)
            Image.fromarray(img[::-1]).resize((nt * 4, nt * 4), Image.NEAREST).save(png)
            lines.append(f'info shoreline jaggedness heat map (stepped clips per 1 km tile, north up) -> {png}')
        except Exception as e:   # (the map is a convenience; the numbers stand without it)
            lines.append(f'info shoreline heat map not written: {e}')
    return ok, lines, dict(shore_m=shore * LATTICE, stepped_m=stepped * LATTICE, share=share, steps_m=steps * LATTICE)


def gates_v2(field, rd, H, sp, rng, log=print):
    """The v2 gates (R-50 stage 3) on the ribbons: drawn = field within 2 cm wherever the water shows, W never rising downstream,
    the bank rule on ribbon edges by place, step bits only round fall faces. -> (ok, lines)."""
    ribs, step, cls, n = field['ribbons'], field['step'], field['cls'], field['n']
    ri = RibbonIndex(ribs)
    out, ok = [], True
    # (a) the ribbon vertices as drawn (their heights taken from the field: ribbon_heights) against the field, where the water
    # shows (ground 5 cm under the section's W); and (a2) how far that drawn surface stands off the planned W -- the 8 m
    # lattice's bilinear can't follow every change of grade or the edge of a step cell, so this is the honest shape error.
    sea_v = sea_end_vertices(ribs, field['sea'], H, sp)
    flat = sea_v if SEA_END[0] else set()
    zs = ribbon_heights(ribs, rd, flat_vertices(ribs, field['sea'], H, sp))
    flat_off = 0.0               # (--sea-end-flat: how far the drawn end stands off the field's own level there)
    checked, bad, worst, dev, in_step, shore_dev, join_dev = 0, 0, 0.0, [], 0, [], []
    bad_at, dev_at = [], []      # (where: the first misses and the worst surface vertices, for the gate lines)
    for k, m, x, y in ribbon_vertices(ribs):
        W = ribs[k]['W']
        g = float(bilinear_grid(H, sp, np.array(x), np.array(y)))
        if g >= W - 0.05:
            continue
        c, v_ = rd.at_scene(x, y)
        err = abs(v_ - zs[(k, m)]) if (v_ is not None and c == L) else 1e9
        if (k, m) in flat:
            flat_off = max(flat_off, err if err < 1e8 else 0.0)
            continue
        checked += 1
        worst = max(worst, err)
        bad += err > 0.02
        if err > 0.02 and len(bad_at) < 8:
            bad_at.append(f'({x + rd.map_x:.0f},{y + rd.map_y:.0f}) sec {k} v {m} {CLASS_NAMES[c] if c is not None else "?"} W {W:.2f}')
        i, j = int(y // LATTICE), int(x // LATTICE)
        if 0 <= i < n and 0 <= j < n and step[i, j]:
            in_step += 1
        elif 0 <= i < n and 0 <= j < n and field['rib_overlap'][i:i + 2, j:j + 2].any():
            join_dev.append(abs(zs[(k, m)] - W))     # (where two ribbons overlap the lower water stands: reported apart)
        elif 0 <= i < n and 0 <= j < n and field['rib_corner'][i:i + 2, j:j + 2].all():
            dev.append(abs(zs[(k, m)] - W))
            if dev[-1] > 0.10:
                dev_at.append((dev[-1], f'({x + rd.map_x:.0f},{y + rd.map_y:.0f}) sec {k} v {m} W {W:.2f} field {zs[(k, m)]:.2f} corners '
                               + ' '.join(f'{v:.2f}' for v in field['lev'][i:i + 2, j:j + 2].ravel())))
        else:
            # (a shore cell: a corner on the bank is carried at ground - BANK_UNDER (rule 5), so the lookup dips towards the
            # shore and tucks the ribbon's edge under the bank -- the field's design, reported apart, not the surface's shape)
            shore_dev.append(abs(zs[(k, m)] - W))
    g_a = checked > 0 and bad <= max(1, checked // 1000)
    ok &= g_a
    out.append(f'{"PASS" if g_a else "FAIL"} drawn ribbons = field: {checked} ribbon vertices over their water, {bad} off the field '
               f'by more than 2 cm (worst {worst:.3f} m; the drawn heights are the field\'s own, so this checks the lookup and the file)'
               + (' -- ' + '; '.join(bad_at) if bad_at else ''))
    dv = np.array(dev) if dev else np.zeros(1)
    g_a2 = float((dv > 0.10).mean()) <= 0.001
    ok &= g_a2
    out.append(f'{"PASS" if g_a2 else "FAIL"} drawn surface vs the plan: off W by p50 {np.percentile(dv, 50) * 100:.1f} cm, p99 '
               f'{np.percentile(dv, 99) * 100:.1f} cm, worst {dv.max() * 100:.1f} cm; {int((dv > 0.02).sum())} of {len(dv)} vertices over 2 cm, '
               f'{int((dv > 0.10).sum())} over 10 cm (gate: at most 0.1 %); cells whose four corners are ribbon water; {in_step} vertices in '
               f'step cells (nearest corner, not counted)'
               + (' -- worst: ' + '; '.join(s for _, s in sorted(dev_at, reverse=True)[:8]) if dev_at else ''))
    jd = np.array(join_dev) if join_dev else np.zeros(1)
    n_ov = int(field['rib_overlap'].sum())
    out.append(f'info ribbons overlapping (a tributary over its trunk, parallel campaign lines in one band): {n_ov} corners where '
               f'the lower water stands; {len(join_dev)} visible vertices there, off their own W by p50 {np.percentile(jd, 50) * 100:.1f} cm, '
               f'worst {jd.max() * 100:.1f} cm')
    sd = np.array(shore_dev) if shore_dev else np.zeros(1)
    out.append(f'info drawn surface at the shores: {len(shore_dev)} visible vertices in cells with a bank corner, off W by p50 '
               f'{np.percentile(sd, 50) * 100:.1f} cm, p99 {np.percentile(sd, 99) * 100:.1f} cm, worst {sd.max() * 100:.1f} cm, '
               f'{int((sd > 0.30).sum())} over 30 cm (the bank rule\'s open edges show here)')
    # (b) W never rises downstream: the field at each section's centre line, along each ribbon (fall faces included: the foot is
    # lower); a junction where a higher tributary's water overlaps reads the higher level, so a rise is listed by place.
    rises, n_s, prev = [], 0, None
    rcn = field['rib_corner']
    for s in ribs:
        i, j = int(s['y'] // LATTICE), int(s['x'] // LATTICE)
        if not (0 <= i < n and 0 <= j < n) or not rcn[i:i + 2, j:j + 2].all() or field["rib_overlap"][i:i + 2, j:j + 2].any():
            continue       # (a ribbon's ends: a cell whose corners lie partly beyond it blends into the bank by design)
        c, v_ = rd.at_scene(s['x'], s['y'])
        if v_ is None or c != L:
            prev = None
            continue
        n_s += 1
        if prev is not None and prev[0] == s['reach'] and v_ > prev[1] + 0.02:
            rises.append((s['x'], s['y'], v_ - prev[1]))
        prev = (s['reach'], v_)
    g_b = len(rises) <= max(1, n_s // 1000)
    ok &= g_b
    out.append(f'{"PASS" if g_b else "FAIL"} W never rises downstream: {len(rises)} rises over 2 cm in {n_s} section centres' +
               (' (' + '; '.join(f'({x + rd.map_x:.0f},{y + rd.map_y:.0f}) +{d:.2f} m' for x, y, d in sorted(rises, key=lambda r: -r[2])[:6]) + ')' if rises else ''))
    # (c) the bank rule on the ribbons' L cells: an edge to a non-L cell whose ground is under the water, km by 1 km place
    lc = np.where(cls == L, field['lev_cell'], np.nan)
    rib_cells = np.zeros((n, n), bool)
    for s in ribs:
        for f in np.linspace(0.0, 1.0, 9):
            x, y = s['lx'] + (s['rx'] - s['lx']) * f, s['ly'] + (s['ry'] - s['ly']) * f
            i, j = int(y // LATTICE), int(x // LATTICE)
            if 0 <= i < n and 0 <= j < n:
                rib_cells[max(0, i - 1):i + 2, max(0, j - 1):j + 2] = True
    places = {}
    for di, dj in ((0, 1), (1, 0), (0, -1), (-1, 0)):
        a = lc[max(0, -di):n - max(0, di), max(0, -dj):n - max(0, dj)]
        rb = rib_cells[max(0, -di):n - max(0, di), max(0, -dj):n - max(0, dj)]
        nb_cls = cls[max(0, di):n + min(0, di), max(0, dj):n + min(0, dj)]
        rr, cc = np.nonzero(np.isfinite(a) & rb & (nb_cls != L))
        if len(rr):
            ni, nj = rr + max(0, di), cc + max(0, dj)
            g = bilinear_grid(H, sp, (nj + 0.5) * LATTICE, (ni + 0.5) * LATTICE)
            low = g < a[rr, cc] - 0.05
            for i_, j_ in zip(ni[low], nj[low]):
                key = (int(i_ * LATTICE // 1000), int(j_ * LATTICE // 1000))
                places[key] = places.get(key, 0) + 1
    km = sum(places.values()) * LATTICE / 1000
    out.append(f'info bank rule on the ribbons: {km:.2f} km of ribbon L edges with lower ground beside them' +
               (' -- by 1 km place: ' + '; '.join(f'({(j + 0.5) * 1000 + rd.map_x:.0f},{(i + 0.5) * 1000 + rd.map_y:.0f}) {c * LATTICE:.0f} m'
                                                  for (i, j), c in sorted(places.items(), key=lambda kv: -kv[1])[:10]) if places else ''))
    # (d) step bits only round fall faces (by construction: the cells ribbons_into marks), and none on SEA
    n_step = int(step.sum())
    sea_step = int((step & (cls == SEA)).sum())
    g_d = sea_step == 0
    ok &= g_d
    out.append(f'{"PASS" if g_d else "FAIL"} step bits: {n_step} cells, all round the {len(ri.faces)} fall faces; {sea_step} on SEA '
               f'(navigable water is the sea: step-free)')
    # (e) S5: no corner without a level on any ribbon cell (a lookup there would fall back to the sea)
    rib = field['rib_cells']
    lv = field['lev']
    corner_nan = ~np.isfinite(lv[:-1, :-1]) | ~np.isfinite(lv[:-1, 1:]) | ~np.isfinite(lv[1:, :-1]) | ~np.isfinite(lv[1:, 1:])
    n_nan = int((rib & corner_nan).sum())
    g_e = n_nan == 0
    ok &= g_e
    out.append(f'{"PASS" if g_e else "FAIL"} ribbon cells with a corner without a level: {n_nan} of {int(rib.sum())}')
    # (g) the user, 11-16 (hw3's river mouth: "way too angular and square"): the drawn water edge should never show -- the ground
    # draws the waterline. Exposed edge: ribbon edge vertices standing over the ground (ground under W + 0.05), as metres of edge;
    # edge jumps: neighbouring sections (one reach, not across a fall face) whose edge distance changes faster than 0.6 m per m.
    exp_m, jumps, exp_at = 0.0, 0, []
    for a, b in zip(ribs, ribs[1:]):
        if a['reach'] != b['reach']:
            continue
        ds_ = math.hypot(b['x'] - a['x'], b['y'] - a['y'])
        for ex, ey in (('lx', 'ly'), ('rx', 'ry')):
            g_ = float(bilinear_grid(H, sp, np.array(a[ex]), np.array(a[ey])))
            if g_ < a['W'] - 0.05:
                exp_m += ds_
                if len(exp_at) < 6:
                    exp_at.append(f'({a[ex] + rd.map_x:.0f},{a[ey] + rd.map_y:.0f})')
            if not a['fall'] and ds_ > 0.5:
                da = math.hypot(a[ex] - a['x'], a[ey] - a['y'])
                db = math.hypot(b[ex] - b['x'], b[ey] - b['y'])
                jumps += abs(da - db) / ds_ > 0.6
    out.append(f'info ribbon edges: {exp_m / 1000:.2f} km of drawn edge over lower ground (exposed; wanted ~0)'
               + (f' e.g. {", ".join(exp_at)}' if exp_at else '') + f'; {jumps} edge jumps between neighbouring sections (over 0.6 m per m)')
    # (f) S5: where a ribbon ends at the sea (its last section within 1 m of the sea's level), it ends AT the sea (2 cm): no lip
    sea = field['sea']
    ends = [a for a, b in zip(ribs, ribs[1:] + [None]) if b is None or b['reach'] != a['reach']]
    at_sea = [a for a in ends if abs(a['W'] - sea) <= 1.0]
    lips = [a for a in at_sea if abs(a['W'] - sea) > 0.02]
    g_f = not lips
    ok &= g_f
    out.append(f'{"PASS" if g_f else "FAIL"} ribbons meeting the sea: {len(at_sea)} ends within 1 m of the sea, {len(lips)} of them off it by '
               f'more than 2 cm' + (' (' + '; '.join(f'({a["x"] + rd.map_x:.0f},{a["y"] + rd.map_y:.0f}) {a["W"] - sea:+.2f} m' for a in lips[:6]) + ')' if lips else ''))
    # (f2) the same on the DRAWN vertices: (f) reads the plan's W, and passed rm89d3's mouth 12 cm over the sea (D036)
    up = sorted(((zs[v] - sea, v) for v in sea_v if abs(zs[v] - sea) > 0.02), key=lambda t: -abs(t[0]))
    g_f2 = not up or not SEA_END[0]
    ok &= g_f2
    where = '; '.join(f'({ribs[k]["x"] + rd.map_x:.0f},{ribs[k]["y"] + rd.map_y:.0f}) v {m} {d:+.2f} m' for d, (k, m) in up[:6])
    out.append(f'{("PASS" if g_f2 else "FAIL") if SEA_END[0] else "info"} drawn ribbon ends at the sea: {len(sea_v)} visible vertices, {len(up)} of them drawn off the sea '
               f'by more than 2 cm' + (f' ({where})' if where else '') + (f'; --sea-end-flat moved them up to {flat_off:.2f} m off the field' if SEA_END[0] else ''))
    for l_ in out:
        log('water field gate: ' + l_)
    return ok, out


def gates(field, data, H, sp, planes, rng_seed=7, n_vec=10000, log=print):
    """The offline gates (report 2.3) and the test vectors. Returns (ok, lines, vectors[(x, y, level, cls)])."""
    rd = Reader(data)
    cls, lev, sea, n = field['cls'], field['lev'], field['sea'], field['n']
    ri = RibbonIndex(field['ribbons']) if field.get('ribbons') else None
    lines, ok = [], True
    mb = len(data) / 2 ** 20
    g_size = mb <= MAX_NATIVE_MB
    ok &= g_size
    lines.append(f'{"PASS" if g_size else "FAIL"} size: {mb:.1f} MB native (gate {MAX_NATIVE_MB:.0f}); {rd.full} full tiles of {rd.tx * rd.ty}')
    # (1) every drawn L plane matches the field to 2 cm where its water shows (ground under its level), at its box's
    # inner lattice points (a box edge sample may sit on a bank cell, which the carried corners blend by design)
    rng = np.random.default_rng(rng_seed)
    worst, checked, bad = 0.0, 0, 0
    step_n, step_bad, step_worst = 0, 0, 0.0
    lp = [p for p in planes if p[4] > sea + L_ABOVE_SEA]
    for cx, cy, sx, sy, z in lp:
        # (a plane no wider than two cells has one inner point, its centre: sampled once, not six times)
        tries = 1 if sx <= 2 * LATTICE and sy <= 2 * LATTICE else 6
        for _ in range(tries):
            x = cx + (rng.random() - 0.5) * max(sx - 2 * LATTICE, 0.0)
            y = cy + (rng.random() - 0.5) * max(sy - 2 * LATTICE, 0.0)
            g = float(bilinear_grid(H, sp, np.array(x), np.array(y)))
            if g >= z - 0.05:
                continue
            c, v = rd.at_scene(x, y)
            # the field holds the highest plane where boxes overlap
            top = max(zz for (px, py, psx, psy, zz) in lp if abs(x - px) <= psx / 2 and abs(y - py) <= psy / 2)
            if ri is not None:
                rz = ri.at(x, y)
                if rz is not None and rz > top + 0.02:
                    continue          # (v2: a sloped river's water stands over the plane here: the ribbon gate checks it)
            err = abs(v - top) if v is not None else 1e9
            # A pool's edge or a step between two pools lies anywhere, the lattice's corners every 8 m: in a cell whose four
            # corners do not all lie in boxes at this level, the field reads the corners' blend (or the nearest one) -- field
            # v1's stated limit, until S5's sloped water. Counted and reported on their own line, not in this gate.
            j_, i_ = math.floor(x / LATTICE), math.floor(y / LATTICE)
            near_step = False
            for X_, Y_ in ((j_ * LATTICE, i_ * LATTICE), ((j_ + 1) * LATTICE, i_ * LATTICE), (j_ * LATTICE, (i_ + 1) * LATTICE), ((j_ + 1) * LATTICE, (i_ + 1) * LATTICE)):
                tc = [zz for (px, py, psx, psy, zz) in lp if abs(X_ - px) <= psx / 2 and abs(Y_ - py) <= psy / 2]
                if not tc or abs(max(tc) - top) >= 0.02:
                    near_step = True
                    break
            if near_step:
                step_n += 1
                step_worst = max(step_worst, err)
                step_bad += err > 0.02
                continue
            checked += 1
            worst = max(worst, err)
            if err > 0.02:
                bad += 1
    g1 = bad <= max(1, checked // 1000)
    ok &= g1
    lines.append(f'{"PASS" if g1 else "FAIL"} drawn planes: {checked} points over their water, {bad} off by more than 2 cm (worst {worst:.3f} m)')
    lines.append(f'info pool edges and steps (v1 limit, 8 m lattice): {step_n} points in cells whose corners leave the box or lie '
                 f'under another level, {step_bad} off by more than 2 cm (worst {step_worst:.3f} m)')
    # (2) W never rises downstream: v2 only (field v1 has no sloped water)
    if ri is None:
        lines.append('n/a  W never rises downstream (field v1: flat pools only)')
    # (3) no floating water: at fine spacing (2 m) in L cells, a level over the ground only where a drawn plane box covers
    # the point (outside every box the carried levels must stay under the ground)
    wl = np.argwhere(cls == L)
    pick = wl[rng.choice(len(wl), size=min(len(wl), 4000), replace=False)] if len(wl) else []
    floating, tried, step_float, sea_over = 0, 0, 0, 0
    for i, j in pick:
        for _ in range(3):
            x = (j + rng.random()) * LATTICE; y = (i + rng.random()) * LATTICE
            c, v = rd.at_scene(x, y)
            g = float(bilinear_grid(H, sp, np.array(x), np.array(y)))
            tried += 1
            if v is not None and v > g + 0.05 and not any(abs(x - px) <= psx / 2 and abs(y - py) <= psy / 2 for (px, py, psx, psy, zz) in planes if zz > sea + L_ABOVE_SEA) \
                    and (ri is None or ri.at(x, y) is None):
                if MOUTH_FLOOR[0] and v <= sea + 0.05:
                    sea_over += 1            # (--mouth-floor: at a mouth, at the sea level: the sea itself stands there)
                elif field.get('step') is not None and field['step'][i, j]:
                    step_float += 1          # (v2: a fall line on the lattice lies up to half a cell off the drawn face)
                else:
                    floating += 1
    g3 = floating <= max(1, tried // 500)
    ok &= g3
    lines.append(f'{"PASS" if g3 else "FAIL"} no floating water: {floating} of {tried} fine points in L cells hold water over the ground outside every drawn box')
    if MOUTH_FLOOR[0]:
        lines.append(f'info mouths: {sea_over} more fine points stand at the sea level (--mouth-floor): the sea itself is there')
    if field.get('step') is not None:
        lines.append(f'info falls on the lattice: {step_float} more fine points in step cells read the fall\'s top level up to half a cell '
                     f'(4 m) past its drawn face (the step bit snaps a fall line to the 8 m cells; S5\'s finer lattice (V4) narrows it)')
    # (4) the bank rule: L-cell edges whose neighbour (not L) has ground under the L level -- the water ends in mid-air
    lc = np.where(cls == L, field['lev_cell'], np.nan)
    deficit = 0
    for di, dj in ((0, 1), (1, 0), (0, -1), (-1, 0)):
        a = lc[max(0, -di):n - max(0, di), max(0, -dj):n - max(0, dj)]
        nb_cls = cls[max(0, di):n + min(0, di), max(0, dj):n + min(0, dj)]
        rr, cc = np.nonzero(np.isfinite(a) & (nb_cls != L))
        if len(rr):
            ni, nj = rr + max(0, di), cc + max(0, dj)
            g = bilinear_grid(H, sp, (nj + 0.5) * LATTICE, (ni + 0.5) * LATTICE)
            deficit += int((g < a[rr, cc] - 0.05).sum())
    lines.append(f'info bank rule: {deficit * LATTICE / 1000:.2f} km of L edges with lower ground beside them (water ending in mid-air; '
                 f'field v1 carries today\'s drawn planes as they are, so this is today\'s open-edge length on the 8 m lattice)')
    # (5) lane depth: needs the lanes (S1's ships); listed, not gated in v1
    lines.append('n/a  lane depth >= hull draft (the ship lanes come with S1)')
    if ri is not None:
        ok2, l2 = gates_v2(field, rd, H, sp, rng, log=lambda *_: None)
        ok &= ok2
        lines += l2
    # Test vectors: random points + every class's cells; expected values from the field's own arrays (independent of the
    # encoding), the lookup must equal them.
    vec = []
    pts = list(zip(rng.random(n_vec // 2) * n * LATTICE, rng.random(n_vec // 2) * n * LATTICE))
    for cl in (L, DRY):
        cells = np.argwhere(cls == cl)
        if len(cells):
            sel = cells[rng.choice(len(cells), size=min(len(cells), n_vec // 4), replace=False)]
            pts += [((j + rng.random()) * LATTICE, (i + rng.random()) * LATTICE) for i, j in sel]
    mism = 0
    for x, y in pts:
        i, j = int(y // LATTICE), int(x // LATTICE)
        c = int(cls[i, j]) if i < n and j < n else SEA
        if c == SEA:
            e = float('nan')
        elif c == DRY:
            e = DRY_LEVEL
        else:
            tx_, ty_ = x / LATTICE - j, y / LATTICE - i
            h = lev[i:i + 2, j:j + 2].astype(np.float64)
            if field.get('step') is not None and field['step'][i, j]:   # (v2: the step bit, the nearest corner)
                e = float(h[1 if ty_ >= 0.5 else 0, 1 if tx_ >= 0.5 else 0])
            else:
                e = float((h[0, 0] * (1 - tx_) + h[0, 1] * tx_) * (1 - ty_) + (h[1, 0] * (1 - tx_) + h[1, 1] * tx_) * ty_)
        rc, rv = rd.at_scene(x, y)
        got = float('nan') if rv is None else rv
        same = (rc == c) and ((math.isnan(e) and math.isnan(got)) or abs(e - got) <= 0.011)   # (1 cm quantisation)
        if not same:
            mism += 1
        vec.append((x + rd.ox, y + rd.oy, e, c))   # (world coordinates, as the engine asks)
    g6 = mism == 0
    ok &= g6
    lines.append(f'{"PASS" if g6 else "FAIL"} lookup = vectors: {len(vec) - mism} of {len(vec)} (1 cm quantisation)')
    sea_cells = int((cls == SEA).sum())
    lines.append(f'info classes: SEA {sea_cells} cells (exact by construction: a miss runs native), L {int((cls == L).sum())}, DRY {int((cls == DRY).sum())}')
    for l_ in lines:
        log('water field gate: ' + l_)
    return ok, lines, vec


FRAME_SHARE = 0.9       # of the drawn spots (river section centres, fill planes' middles) that must be local water to the engine's lookup


def frame_gate(data, planes, ribbons, vec=()):
    """Is the field in the frame the game asks in? The drawn rivers and planes come in scene metres (their files are what the game
    draws), so each one's middle goes to the raw lookup, as the engine's query does, with no origin added by us; and the test
    vectors of local water must lie where the drawn water lies. (Every rm89 window's field stood 11-16 km off, 2026-11-21 / 22: all
    other gates add the header's own origin and passed.) -> (ok, line)."""
    rd = Reader(data)
    spots = [(s['x'], s['y']) for s in ribbons or []] + [(p[0], p[1]) for p in planes if p[4] > rd.sea + L_ABOVE_SEA]
    hits = sum(rd.at(x, y)[0] in (L, G) for x, y in spots)
    size = rd.lat * rd.tile * max(rd.tx, rd.ty)
    out = sum(not (0 <= x <= size and 0 <= y <= size) for x, y, *_ in vec)
    ok = rd.ox == 0 and rd.oy == 0 and hits >= FRAME_SHARE * len(spots) and out == 0
    return ok, (f'{"PASS" if ok else "FAIL"} the game\'s frame: {hits} of {len(spots)} drawn rivers and planes are local water to the raw lookup in scene '
                f'metres (gate {FRAME_SHARE:.0%}); origin ({rd.ox:.0f}, {rd.oy:.0f}) (gate 0, 0), map corner ({rd.map_x:.0f}, {rd.map_y:.0f}); {out} vectors outside the scene')


def write_vectors(path, vec):
    with open(path, 'wb') as fh:
        fh.write(b'CWWV' + struct.pack('<II', 1, len(vec)))
        for x, y, e, c in vec:
            fh.write(struct.pack('<fffB3x', x, y, e, c))


def images(field, out_prefix):
    try:
        from PIL import Image
    except ImportError:
        return
    cls, n = field['cls'], field['n']
    pal = np.array([(40, 70, 140), (120, 60, 200), (60, 170, 230), (200, 200, 60), (220, 40, 40)], np.uint8)
    step = max(1, n // 4096)
    ci = pal[cls[::step, ::step]]
    if field.get('step') is not None:
        # v2: the ribbons' centre lines in white, the step-bit cells (falls) in orange
        ci[field['step'][::step, ::step]] = (255, 140, 0)
        for s in field['ribbons']:
            i, j = int(s['y'] // LATTICE) // step, int(s['x'] // LATTICE) // step
            if 0 <= i < ci.shape[0] and 0 <= j < ci.shape[1] and not field['step'][i * step, j * step]:
                ci[i, j] = (255, 255, 255)
    Image.fromarray(ci[::-1]).save(out_prefix + '_class.png')
    lc = field['lev_cell'][::step, ::step]
    fin = np.isfinite(lc)
    img = np.zeros(lc.shape + (3,), np.uint8)
    if fin.any():
        lo, hi = np.percentile(lc[fin], (1, 99))
        v = np.clip((lc - lo) / max(hi - lo, 1e-3), 0, 1)
        img[fin] = (np.stack([v, 1 - np.abs(v - 0.5) * 2, 1 - v], -1)[fin] * 255).astype(np.uint8)
    Image.fromarray(img[::-1]).save(out_prefix + '_level.png')


# ------------------------------------------------------------------------------------------------------- offline (S0)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--build-log', default=None, help="the world's build log (settlements levelled onto the sea, for the dry rule)")
    ap.add_argument('--out', default=None)
    ap.add_argument('--v1', action='store_true', help='ignore water_ribbons_<scene>.tsv (field v1 exactly)')
    ap.add_argument('--ribbons-out', default=None, help="v2: write the ribbon file with the field's vertex heights here (default: "
                    "the module's own water_ribbons_<scene>.tsv, in place) -- a check run on a built world leaves the module untouched")
    ap.add_argument('--shore-gate', type=float, default=0.0, metavar='PCT', help='the shoreline jaggedness gate: FAIL when more than PCT %% of the visible shoreline is a stepped clip (water ending over lower ground at an 8 m cell edge); 0 = report only (the default)')
    ap.add_argument('--dry-fill', type=float, default=0.0, metavar='H', help='DRY flooded from the dry hollows over 4-connected campaign land whose coarse ground is under the sea + H (coast_fix flats at the sea + 0.1 m beside the hollows: waves washed over them); 0 = off')
    ap.add_argument('--mouth-floor', action='store_true', help="a river's last cells keep their open-sea corners at the sea's level "
                    '(off: carried under the sea bed, up to 3.3 m under the sea on rm89d1)')
    ap.add_argument('--ribbon-buried-level', action='store_true', help="R-133: a ribbon vertex under its bank (ground at or over its section's W) is drawn at W, not at the field's lookup there (another water's level: a sheet climbing the bank)")
    ap.add_argument('--sea-end-flat', action='store_true', help="a ribbon's last section at the sea is drawn at the sea's level, not at the field's lattice level (up to 12 cm over it)")
    ap.add_argument('--dry-plan-half', action='store_true', help="dry_land's river-plan discs read pt[2] as the half width it is (off: halved again, as since 11-10; dry_land.plan_radius)")
    ap.add_argument('--dry-grow', type=float, default=0.0, metavar='M', help='DRY grown up to M m into campaign land beside the dry hollows (native cores whose fine ground lies under the sea past the coarse patch: V1 drew a wall of water there); 0 = off')
    a = ap.parse_args()
    import ground_stats as gs
    import dry_land
    M = a.module
    w = gs.read_world(M, a.scene)
    sea = float(w['sea']) - 0.3
    size = w['nx'] * w['node_size']
    sp = w['node_size'] / 128.0
    nv = int(round(size / sp)) + 1
    # the coarse heights terrain.bin holds (vertex grid), by chunks
    H = np.zeros((nv, nv), np.float32)
    CH = 513
    for i0 in range(0, nv, CH - 1):
        for j0 in range(0, nv, CH - 1):
            ni, nj = min(CH, nv - i0), min(CH, nv - j0)
            m = max(ni, nj)
            h, _ = gs.world_window(M, w, w['cx0'] + j0 * sp - sp / 2, w['cy0'] + i0 * sp - sp / 2, m * sp, m)
            H[i0:i0 + ni, j0:j0 + nj] = h[:ni, :nj]
    # (water_planes_ and water_ribbons_<scene>.tsv are in scene metres -- the world's own frame, origin 0 at its corner -- not map
    # coordinates: on a window build (faster-builds-2, rm89, 21-11) subtracting cx0 / cy0 put every lake and river 11-16 km off and
    # the field came out SEA. On the full map cx0 = cy0 = 0, so it never showed. The ship-lane plan IS in map coordinates.)
    planes = [(cx, cy, sx, sy, z) for cx, cy, sx, sy, z in flat_planes(os.path.join(M, f'water_planes_{a.scene}.tsv'))]
    rule = dry_land.DryRule(M, a.scene, w, sea, a.build_log, plan_is_half=a.dry_plan_half)
    ribbons = None
    rp = os.path.join(M, f'water_ribbons_{a.scene}.tsv')
    if os.path.exists(rp) and not a.v1:
        # v2 (R-50 stage 3, --river-slope-reaches): the sloped rivers as drawn, in the planes' frame
        import water_slopes
        ribbons = [dict(s) for s in water_slopes.read(rp)]   # (scene metres already: see planes above)
        print(f'water field v2: {len(ribbons)} ribbon sections from {rp}')
    DRY_GROW[0] = max(0.0, float(a.dry_grow))
    DRY_FILL[0] = max(0.0, float(a.dry_fill))
    MOUTH_FLOOR[0] = bool(a.mouth_floor)
    SEA_END[0] = bool(a.sea_end_flat)
    BURIED_LEVEL[0] = bool(a.ribbon_buried_level)
    field = build(H, sp, sea, planes, lambda X, Y: rule.dry(X + w['cx0'], Y + w['cy0'], bilinear_grid(H, sp, X, Y)), size, ribbons=ribbons,
                  land_cells=lambda X, Y: rule.dry(X + w['cx0'], Y + w['cy0'], np.full(np.shape(X), -1e9)))
    data = encode_scene(field, w['cx0'], w['cy0'])
    out = a.out or M
    path = os.path.join(out, f'water_field_{a.scene}.bin')
    with open(path, 'wb') as fh:
        fh.write(data)
    if ribbons:
        # (v2: the drawn ribbon vertices take the field's own heights, so what is drawn is what the engine's lookup returns)
        rout = a.ribbons_out or rp
        if rout != rp:
            import shutil
            shutil.copyfile(rp, rout)
        write_ribbon_heights(rout, ribbon_heights(ribbons, Reader(data), flat_vertices(ribbons, sea, H, sp)))
        print(f'water field v2: ribbon vertex heights ({ACROSS} a section) written into {rout}')
    ok, lines, vec = gates(field, data, H, sp, planes)
    with open(path, 'rb') as fh:
        ok_f, l_f = frame_gate(fh.read(), planes, ribbons, vec)
    ok &= ok_f
    lines.append(l_f)
    print("water field gate: " + l_f)
    SHORE_GATE[0] = max(0.0, float(a.shore_gate))
    ok_s, l_s, _ = shore_gate(field, H, sp, sea + 0.3, png=os.path.join(out, f'water_field_{a.scene}_shore.png'))
    ok &= ok_s
    lines += l_s
    for l_ in l_s:
        print("water field gate: " + l_)
    write_vectors(os.path.join(out, f'water_field_vectors_{a.scene}.bin'), vec)
    images(field, os.path.join(out, f'water_field_{a.scene}'))
    with open(os.path.join(out, f'water_field_{a.scene}_gates.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines) + '\n')
    print(f'-> {path} ({len(data) / 2 ** 20:.1f} MB); gates {"PASS" if ok else "FAIL"}')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
