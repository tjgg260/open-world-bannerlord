"""Fine terrain heights near the player (World Architecture v2 part 2, data side): per land node the heights at level 10
(1,025 a side, ~3.2 m) for the performance lane's TerrainLod ring, which swaps them in around the player.

The coarse world heights (exactly what terrain.bin holds) upsampled, then every settlement's own ground laid in at its
native shape: inside its own ground (outer_at_scene) the fine heights ARE the scene's 1 m ground + its level offset,
whatever the final coarse grid made of it (spikes eased, slopes limited, siege pins, a neighbour's lock), easing back to
the coarse grid over EDGE m beyond it -- where the stamping already bent the world to the scene's edge height
(settlements.apply_terrain: the ring beyond the own ground is the world's ground, not the scene's, so no scene detail
belongs there). Settlements are laid in the stamping order and the first one keeps ground it owns, as the stamping's
lock does. That puts back what the 12.7 m grid lost in towns: props sunk or floating, building feet, bridge aprons, the
grid's pyramids and pits. (Rivers and roads at 3.2 m come next.)

Format (agreed with the performance lane, 2026-10-21): terrain_fine_<scene>/<x>_<y>.u16 in the module folder, raw
little-endian u16, 1,025 x 1,025, x-major (h[xi * 1025 + yi] is the height at (x0 + xi * quad, y0 + yi * quad), from the
node's south-west corner), over the scene's terrain min/max height; node (x, y) in scene coordinates (x east, y north,
0, 0 at the scene origin); plus meta.txt. A missing file: that node never swaps.

FineGrid reads them back (the bake seats props and lifts clutter on this ground where a node exists).
"""
import math
import os
import shutil

import numpy as np

LEVEL = 10
EDGE = 12.7   # m beyond a settlement's own ground over which the fine heights ease back to the coarse grid
# EDGE_INSIDE: the easing runs over the last EDGE m INSIDE the own ground instead (never inside the walled radius unless
# the own ground ends within EDGE of it). Beyond the edge the scene's ground is not the settlement's -- often the border
# bank the edge stopped short of -- and easing over it mixed that bank into the fine heights: up to 25 m above the coarse
# grid along village_S6_1's edge (coordinator 2026-10-26: knife edges with the terrain ring on).
EDGE_INSIDE = False


def upsample(block, f):
    """Bilinear upsample of a (n, n) vertex block by integer factor f -> ((n - 1) * f + 1) a side (shared vertices kept)."""
    n = block.shape[0]
    m = (n - 1) * f + 1
    t = np.arange(m) / f
    i0 = np.minimum(t.astype(int), n - 2)
    w = (t - i0)[:, None]
    rows = block[i0] * (1 - w) + block[i0 + 1] * w                     # (m, n)
    w2 = (t - i0)[None, :]
    return rows[:, i0] * (1 - w2) + rows[:, i0 + 1] * w2               # (m, m)


def settlement_weight(t, X, Y):
    """1 on the settlement's own ground, easing to 0 over EDGE m beyond it (smoothstep)."""
    d = np.hypot(X - t.world[0], Y - t.world[1])
    sx, sy = t.to_scene(X, Y)
    od = t.outer_at_scene(sx, sy)
    if EDGE_INSIDE:
        start = np.maximum(od - EDGE, np.minimum(t.radius, od - 3.2))
        tt = np.clip((d - start) / (od - start), 0.0, 1.0)
    else:
        tt = np.clip((d - od) / EDGE, 0.0, 1.0)
    return 1.0 - tt * tt * (3 - 2 * tt), sx, sy


def detail(t, x0, y0, sp_c, nc, f):
    """The settlement's native ground over its window of a node: ((row slice, col slice) of the fine node, weight,
    native height + level offset), or None if it misses the node. x0, y0: the node's south-west corner (world); sp_c:
    coarse spacing; nc: coarse vertices a side; f: upsample factor."""
    reach = float(np.max(getattr(t, 'outer_dir', None))) if getattr(t, 'outer_dir', None) is not None else getattr(t, 'outer', t.radius)
    reach = max(reach, getattr(t, 'outer', t.radius)) + EDGE + sp_c
    c0 = max(0, int(math.floor((t.world[0] - reach - x0) / sp_c))); c1 = min(nc - 1, int(math.ceil((t.world[0] + reach - x0) / sp_c)))
    r0 = max(0, int(math.floor((t.world[1] - reach - y0) / sp_c))); r1 = min(nc - 1, int(math.ceil((t.world[1] + reach - y0) / sp_c)))
    if c1 - c0 < 1 or r1 - r0 < 1:
        return None
    sp_f = sp_c / f
    xf = x0 + np.arange(c0 * f, c1 * f + 1) * sp_f
    yf = y0 + np.arange(r0 * f, r1 * f + 1) * sp_f
    Xf, Yf = np.meshgrid(xf, yf)                                       # rows y, cols x
    w, sxf, syf = settlement_weight(t, Xf, Yf)
    if not (w > 1e-4).any():
        return None
    native = np.asarray(t.scene_height(sxf.ravel(), syf.ravel()), dtype=np.float64).reshape(Xf.shape) + float(t.dz)
    w = np.where(np.isfinite(native), w, 0.0)   # (before the NaNs are zeroed: no scene ground there, the world's stays)
    native[~np.isfinite(native)] = 0.0
    return (slice(r0 * f, r1 * f + 1), slice(c0 * f, c1 * f + 1)), w, native


PIT_LIFT = 0.3       # m above the sea a lifted pit is set
PIT_MAX_M2 = 5000.0  # a below-sea hollow larger than this is water the world means (a lake, a basin): never lifted


def _components(mask):
    """4-connected components of a boolean mask as lists of flat indices (iterative; the masks here are small pits)."""
    nr, nc = mask.shape
    left = set(np.flatnonzero(mask).tolist())
    out = []
    while left:
        s = left.pop()
        comp, stack = [s], [s]
        while stack:
            k = stack.pop()
            r, c = divmod(k, nc)
            for kk in ((k - nc) if r > 0 else -1, (k + nc) if r < nr - 1 else -1, (k - 1) if c > 0 else -1, (k + 1) if c < nc - 1 else -1):
                if kk >= 0 and kk in left:
                    left.remove(kk)
                    comp.append(kk)
                    stack.append(kk)
        out.append(comp)
    return out


def lift_pits(h, sea, keep=None, own=None, cell_m2=None):
    """In place on a window h [rows, cols]: samples below the sea that are not 4-connected through below-sea ground to the
    window's border are pits, and the scene-wide sea shows in them as a pond (build 46: town_V1's native ground, lowered
    254.7 m, left ~1,750 m2 down to 23.9 m 220 m from its gate, joined to nothing). They are raised to sea + PIT_LIFT.
    keep: samples left as they are (a settlement's own water). own: the settlement's ground and blend ring in the window
    (pit_area) -- with it, only a pit lying wholly on that ground and no larger than PIT_MAX_M2 (cell_m2 a sample) is lifted: a hollow of the
    settlement's lowered native ground, never a lake or basin of the world's (246 settlements' windows held those).
    Returns the samples lifted."""
    low = h < sea
    if keep is not None:
        low &= ~keep
    if not low.any():
        return 0
    out = np.zeros_like(low)
    out[0, :] = low[0, :]; out[-1, :] = low[-1, :]; out[:, 0] = low[:, 0]; out[:, -1] = low[:, -1]
    while True:   # below-sea ground joined to the border (settlements.connected, local to the window)
        g = out.copy()
        g[1:, :] |= out[:-1, :]; g[:-1, :] |= out[1:, :]; g[:, 1:] |= out[:, :-1]; g[:, :-1] |= out[:, 1:]
        g &= low
        if (g == out).all():
            break
        out = g
    pit = low & ~out
    if own is not None and pit.any():
        n = 0
        for comp in _components(pit):
            rr, cc = np.unravel_index(np.asarray(comp), h.shape)   # (h is a window view: index it, never reshape)
            if (cell_m2 is not None and len(comp) * cell_m2 > PIT_MAX_M2) or not own[rr, cc].all():
                continue
            h[rr, cc] = sea + PIT_LIFT
            n += len(comp)
        return n
    n = int(pit.sum())
    if n:
        h[pit] = sea + PIT_LIFT
    return n


def own_water_below(t, sea):
    """No pit lift in this settlement: its native scene has water of its own (a harbour, a moat, a river: a hollow there
    may be meant to hold it, and a channel narrower than the grid would read as a pit) or it is a port. Only scenes with
    no water at all (harvest water_level <= -50, town_V1's -100) are lifted: any below-sea hollow there is the world's
    sea showing where the native ground was dry. (sea: kept for the callers' signature.)"""
    w = getattr(t, 'water', None)
    return (w is not None and w > -50) or getattr(t, 'coastal', False) or getattr(t, 'kind', '') == 'port'


def window(t, x0, y0, sp_c, nc, f, extra=0.0):
    """The fine samples of a node (x0, y0: its south-west corner) that a settlement's ground reaches, as (rows, cols)
    slices -- detail()'s window (extra m wider) -- or None."""
    reach = float(np.max(getattr(t, 'outer_dir', None))) if getattr(t, 'outer_dir', None) is not None else getattr(t, 'outer', t.radius)
    reach = max(reach, getattr(t, 'outer', t.radius)) + EDGE + sp_c + extra
    c0 = max(0, int(math.floor((t.world[0] - reach - x0) / sp_c))); c1 = min(nc - 1, int(math.ceil((t.world[0] + reach - x0) / sp_c)))
    r0 = max(0, int(math.floor((t.world[1] - reach - y0) / sp_c))); r1 = min(nc - 1, int(math.ceil((t.world[1] + reach - y0) / sp_c)))
    if c1 - c0 < 1 or r1 - r0 < 1:
        return None
    return slice(r0 * f, r1 * f + 1), slice(c0 * f, c1 * f + 1)


def pit_ring(t):
    """How far beyond its own ground a settlement's pit lift reaches: its blend ring (where the world bends to meet it;
    town_V1's pit lay 259 m out, past its 208 m footprint, in that ring)."""
    return float(getattr(t, 'reach', getattr(t, 'blend', 60.0)))


def pit_area(t, X, Y):
    """The ground a settlement's pit lift may touch: its own ground and its blend ring (a disc, own extent + ring)."""
    return np.hypot(X - t.world[0], Y - t.world[1]) <= max(getattr(t, 'outer', t.radius), t.radius) + pit_ring(t)


def _lift_town_pits(arr, near, x0, y0, sp, verts, f, sea, lifted):
    """lift_pits over each near settlement's window of one node's fine heights; lifted: {settlement id: samples}."""
    for t in near:
        if own_water_below(t, sea):
            continue
        ring = pit_ring(t)
        sl = window(t, x0, y0, sp, verts, f, extra=ring)
        if sl is None:
            continue
        win = arr[sl]
        if not (win < sea).any():
            continue
        sp_f = sp / f
        Xf, Yf = np.meshgrid(x0 + np.arange(sl[1].start, sl[1].stop) * sp_f, y0 + np.arange(sl[0].start, sl[0].stop) * sp_f)
        own = pit_area(t, Xf, Yf)
        n = lift_pits(win, sea, own=own, cell_m2=sp_f * sp_f)
        if n:
            lifted[t.id] = lifted.get(t.id, 0) + n


def _lay_in(fine, near, x0, y0, sp, verts, f):
    """The settlements' own ground into one node's fine heights (in stamping order; the first keeps what it owns)."""
    owned = np.zeros(fine.shape, bool)   # fine samples an earlier settlement's own ground took (the stamping's lock)
    touched = 0
    for t in near:
        d = detail(t, x0, y0, sp, verts, f)
        if d is None:
            continue
        sl, w, native = d
        w = np.where(owned[sl], 0.0, w)
        fine[sl] += w * (native - fine[sl])
        owned[sl] |= w >= 0.999
        touched += 1
    return touched


def _write_meta(out, level, V, hmin, hmax, node_size, nodes, cx0, cy0):
    with open(os.path.join(out, 'meta.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(f'level {level}\nV {V}\nhmin {hmin:.3f}\nhmax {hmax:.3f}\norder x-major\nquad {node_size / (V - 1):.6f}\n'
                 f'node_size {node_size:.3f}\nnodes {nodes}\norigin {cx0:.3f} {cy0:.3f}\n')


def write(M, scene, H, sp, nodes, verts, hmin, hmax, towns, cx0, cy0, sea, level=LEVEL, log=print, relief=None, ways=None,
          extra=None):
    """terrain_fine_<scene>/ for every land node (any vertex above the sea, or a settlement on it). H: the final coarse
    heights [y, x] (what terrain.bin holds), sp its spacing, verts coarse vertices a node side; towns in stamping order.
    relief(x, y, x0, y0, node_size, V, blk) -> (V, V) array or None: native tile relief (tile_relief.py) added to the
    upsampled coarse heights before the settlements' own detail is laid in (it fades out at the settlements itself).
    ways: fine_ways.Ways, rivers and roads at the fine spacing, after the relief and before the settlements' own ground.
    extra: {(node x, node y): finer level}: those nodes also written at that level into terrain_fine_<scene>_L<level>/
    (the same format and meta), for the performance lane's level 11/12 trial on a town's node (coordinator 2026-10-24):
    the node's heights before the settlements' ground upsampled, then the settlements' ground laid in at that spacing."""
    out = os.path.join(M, f'terrain_fine_{scene}')
    if os.path.isdir(out):
        shutil.rmtree(out)
    os.makedirs(out)
    extra = dict(extra or {})
    for lv in set(extra.values()):
        d_ = os.path.join(M, f'terrain_fine_{scene}_L{lv}')
        if os.path.isdir(d_):
            shutil.rmtree(d_)
        os.makedirs(d_)
    V = 2 ** level + 1
    f = (V - 1) // (verts - 1)
    assert (verts - 1) * f == V - 1, (verts, V)
    node_size = (verts - 1) * sp
    written, touched, n_riv, n_road = 0, 0, 0, 0
    lifted = {}   # settlement id -> fine samples of below-sea pits raised (lift_pits)
    for y in range(nodes):
        for x in range(nodes):
            blk = H[y * (verts - 1): y * (verts - 1) + verts, x * (verts - 1): x * (verts - 1) + verts].astype(np.float64)
            x0, y0 = cx0 + x * node_size, cy0 + y * node_size
            near = [t for t in (towns or []) if abs(t.world[0] - (x0 + node_size / 2)) < node_size and abs(t.world[1] - (y0 + node_size / 2)) < node_size]
            if blk.max() <= sea + 0.3 and not near:
                continue
            fine = upsample(blk, f)
            if relief is not None:
                rel = relief(x, y, x0, y0, node_size, V, blk)
                if rel is not None:
                    fine += rel
            if ways is not None:
                r_, d_ = ways.apply(fine, x0 - cx0, y0 - cy0, sp / f)
                n_riv += r_
                n_road += d_
            if (x, y) in extra:
                lv = extra[(x, y)]
                mult = 2 ** (lv - level)
                hi = upsample(fine, mult)
                _lay_in(hi, near, x0, y0, sp, verts, f * mult)
                _lift_town_pits(hi, near, x0, y0, sp, verts, f * mult, sea, {})
                qh = np.clip(np.round((hi - hmin) / (hmax - hmin) * 65535), 0, 65535).astype('<u2')
                d_ = os.path.join(M, f'terrain_fine_{scene}_L{lv}')
                qh.T.tofile(os.path.join(d_, f'{x}_{y}.u16'))
                _write_meta(d_, lv, hi.shape[0], hmin, hmax, node_size, nodes, cx0, cy0)
                log(f'fine heights: node {x},{y} also at level {lv} ({hi.shape[0]} a side, {node_size / (hi.shape[0] - 1):.2f} m) -> {d_}')
                del hi, qh
            touched += _lay_in(fine, near, x0, y0, sp, verts, f)
            _lift_town_pits(fine, near, x0, y0, sp, verts, f, sea, lifted)
            q = np.clip(np.round((fine - hmin) / (hmax - hmin) * 65535), 0, 65535).astype('<u2')
            q.T.tofile(os.path.join(out, f'{x}_{y}.u16'))     # x-major: rows x
            written += 1
    _write_meta(out, level, V, hmin, hmax, node_size, nodes, cx0, cy0)
    log(f'fine heights: {written} land nodes of {nodes * nodes} at level {level} ({V} a side, {node_size / (V - 1):.2f} m) '
        f'-> {out}; settlements\' own ground laid in {touched} times' +
        (f'; rivers cut {n_riv} samples, roads eased {n_road}' if ways is not None else ''))
    if lifted:
        log(f'fine heights: below-sea pits lifted to sea + {PIT_LIFT} m in {len(lifted)} settlements, {sum(lifted.values())} samples: ' +
            ', '.join(f'{k} {v}' for k, v in sorted(lifted.items(), key=lambda kv: -kv[1])[:15]))
    if relief is not None and hasattr(relief, 'report'):
        relief.report()
    return written


class FineGrid:
    """The written fine heights, read back (memory-mapped node files): height(x, y) where a node exists, else None."""

    def __init__(self, M, scene):
        self.dir = os.path.join(M, f'terrain_fine_{scene}')
        meta = dict(l.split(' ', 1) for l in open(os.path.join(self.dir, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)
        self.V = int(meta['V']); self.quad = float(meta['quad']); self.node = float(meta['node_size']); self.nodes = int(meta['nodes'])
        self.hmin, self.hmax = float(meta['hmin']), float(meta['hmax'])
        self.ox, self.oy = (float(v) for v in meta['origin'].split())
        self._n = {}

    def _node(self, nx, ny):
        k = (nx, ny)
        if k not in self._n:
            p = os.path.join(self.dir, f'{nx}_{ny}.u16')
            self._n[k] = np.memmap(p, dtype='<u2', mode='r', shape=(self.V, self.V)) if os.path.exists(p) else None
        return self._n[k]

    def height(self, x, y):
        nx, ny = int((x - self.ox) // self.node), int((y - self.oy) // self.node)
        if not (0 <= nx < self.nodes and 0 <= ny < self.nodes):
            return None
        a = self._node(nx, ny)
        if a is None:
            return None
        fx = min(max((x - self.ox - nx * self.node) / self.quad, 0.0), self.V - 1.001)
        fy = min(max((y - self.oy - ny * self.node) / self.quad, 0.0), self.V - 1.001)
        i0, j0 = int(fx), int(fy)
        tx, ty = fx - i0, fy - j0
        v = (float(a[i0, j0]) * (1 - tx) + float(a[i0 + 1, j0]) * tx) * (1 - ty) + (float(a[i0, j0 + 1]) * (1 - tx) + float(a[i0 + 1, j0 + 1]) * tx) * ty
        return self.hmin + v / 65535.0 * (self.hmax - self.hmin)

    def window(self, box):
        """The raw samples a box (x0, y0, x1, y1) reads, per node it touches (for the build cache's checks)."""
        out = []
        for nx in range(int((box[0] - self.ox) // self.node), int((box[2] - self.ox) // self.node) + 1):
            for ny in range(int((box[1] - self.oy) // self.node), int((box[3] - self.oy) // self.node) + 1):
                a = self._node(nx, ny) if 0 <= nx < self.nodes and 0 <= ny < self.nodes else None
                if a is None:
                    out.append((nx, ny, None))
                    continue
                i0 = max(0, int((box[0] - self.ox - nx * self.node) / self.quad) - 1); i1 = min(self.V, int((box[2] - self.ox - nx * self.node) / self.quad) + 3)
                j0 = max(0, int((box[1] - self.oy - ny * self.node) / self.quad) - 1); j1 = min(self.V, int((box[3] - self.oy - ny * self.node) / self.quad) + 3)
                out.append((nx, ny, (i0, i1, j0, j1), np.asarray(a[i0:i1, j0:j1]) if i1 > i0 and j1 > j0 else None))
        return out
