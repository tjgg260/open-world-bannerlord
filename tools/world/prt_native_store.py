"""Native's baked probes for every settlement, on the window's lattice (LIGHTING_OWN_BAKER.md step 3, light_native_probes,
Gameplay/World/ProbeTiles.cs). Run after a world build, offline:

    python -I tools/pairs/settlement_frames.py --world cwe_naval_full --out <frames.tsv>
    python -I tools/world/prt_native_store.py --world cwe_naval_full --frames <frames.tsv> --out <cache>/prt_native_cwe_naval_full.bin

The settlement of prt_window.bin (prt_pilot.txt) stays out: its probes are in that file. Each settlement is written as it's read, so
memory stays at one settlement's probes however large the store. Little-endian:
- 'CWEN', i32 version 1, u32 stamp (FNV-1a of native_settlements_<world>.tsv; another build's file isn't used), f32 tile,
  f32 lattice min x, y, z, f32 spacing x, y, z, i32 blocks, i64 where the index starts.
- The blocks, each deflated (raw, no header), arrays in turn so like values sit together, n probes:
  u8 x[n], y[n], z[n] (cell = base + value), f16 offset[n][3] (position - cell centre), f16 w[n][6], T[n][72], static[n][18].
  Directions +X, +Y, -X, -Y, down, up; coefficients L0, L1y, L1z, L1x, as prt_window.py.
- The index, a block: i32 tile x, tile y, probes, compressed bytes, base cell x, y, z, i64 offset.

A settlement's T is multiplied by its scene's prt_multiplier, because the runtime's colours use one multiplier, the world's.
"""
import argparse
import io
import math
import os
import re
import struct
import sys
import time
import zlib

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import prt_regrid  # noqa: E402

MODULE = os.path.join(prt_regrid.GAME, 'CalradiaWorldEngine')
TILE = 64.0
STATIC_DIV = 2000.0
FAR_PROBE = 16.0
# A column whose lowest probe is this far under the world's ground is dropped, so the bake fills it. Inside a settlement's own
# ground native's probes start 0.3-1 m above ours (build 59: p5 0.3, median 0.7-1.0); in a scene's margins, where the world's
# ground isn't the scene's, a tenth of all columns start 2-50 m under it, and their cells at our surface held native's open-air
# values, blind to our hills and trees.
UNDER_GROUND = 2.0


class Ground:
    """The world's fine heights (terrain_fine_<world>/, fine_heights.py), or None where a node has none."""
    def __init__(self, module, world):
        self.dir = os.path.join(module, f'terrain_fine_{world}')
        meta = dict(l.split(None, 1) for l in open(os.path.join(self.dir, 'meta.txt'), encoding='utf-8'))
        self.lo, self.hi, self.V, self.size = float(meta['hmin']), float(meta['hmax']), int(meta['V']), float(meta['node_size'])
        self.nodes = {}

    def at(self, x, y):
        out = np.full(x.shape, np.nan, np.float32)
        nx, ny = np.floor(x / self.size).astype(np.int64), np.floor(y / self.size).astype(np.int64)
        for k in set(zip(nx.tolist(), ny.tolist())):
            if k not in self.nodes:
                p = os.path.join(self.dir, f'{k[0]}_{k[1]}.u16')
                self.nodes[k] = np.fromfile(p, '<u2').reshape(self.V, self.V) if os.path.exists(p) else None
            a = self.nodes[k]
            if a is None:
                continue
            m = (nx == k[0]) & (ny == k[1])
            u = np.clip(np.rint((x[m] - k[0] * self.size) / self.size * (self.V - 1)).astype(np.int64), 0, self.V - 1)
            v = np.clip(np.rint((y[m] - k[1] * self.size) / self.size * (self.V - 1)).astype(np.int64), 0, self.V - 1)
            out[m] = a[u, v].astype(np.float32) / 65535 * (self.hi - self.lo) + self.lo   # x-major
        return out


def above_ground(got, ground):
    """got without the columns whose lowest probe is UNDER_GROUND or more under the world's ground; and how many went."""
    cells, pos = got[0], got[1]
    key = cells[:, 0] * 1000003 + cells[:, 1]
    _, inv = np.unique(key, return_inverse=True)
    low = np.full(inv.max() + 1, np.inf)
    np.minimum.at(low, inv, pos[:, 2])
    first = np.zeros(inv.max() + 1, np.int64)
    first[inv[::-1]] = np.arange(len(inv))[::-1]
    g = ground.at(pos[first, 0], pos[first, 1])
    keep = ~(low - g < -UNDER_GROUND)   # (no fine heights there: kept)
    m = keep[inv]
    return tuple(a[m] for a in got), int((~keep).sum()), keep.size
INDEX = struct.Struct('<7iq')


def fnv(path):
    h = 0x811C9DC5
    for b in open(path, 'rb').read():
        h = ((h ^ b) * 0x01000193) & 0xFFFFFFFF
    return h


def _png(f, p):
    L = struct.unpack_from('<I', f, p)[0]
    return np.asarray(Image.open(io.BytesIO(f[p + 4:p + 4 + L]))), p + 4 + L


def read_active(path, name):
    """prt_regrid.read's values for active cells only, a slice at a time: the largest grid's whole cells are 14 GB as int64."""
    f = open(path, 'rb').read()
    magic, base, vs = prt_regrid.table(f)
    b = base + dict(vs)[name]
    dx, dy, dz = struct.unpack_from('<3I', f, b + 4)
    sp = np.array(struct.unpack_from('<3f', f, b + 16)); mn = np.array(struct.unpack_from('<3f', f, b + 28))
    N = dx * dy * dz
    p = b + 60

    def chunk(es):
        nonlocal p
        L = struct.unpack_from('<I', f, p)[0]; a = p + 4; p = a + L * es
        return L, a
    L0, a0 = chunk(1); chunk(1); L2, a2 = chunk(4)
    active = np.unpackbits(np.frombuffer(f, np.uint8, L0, a0), bitorder='little')[:N].astype(bool)
    pos = np.frombuffer(f, np.float32, L2, a2).reshape(-1, 3).astype(np.float64)
    at = np.flatnonzero(active)
    n = at.size
    Z, X, Y = at % dz, (at // dz) % dx, at // dz // dx
    sky = np.zeros((n, 6), np.uint16); tr = np.zeros((n, 6, 4, 3), np.uint16); col = np.zeros((n, 18), np.uint16)
    p += 4   # block 0's size
    counts = np.zeros(65536, np.int64)
    for z in range(dz):
        m = Z == z
        for d in range(6):
            im, p = _png(f, p)
            sky[m, d] = im.reshape(-1)[X[m] * dy + Y[m]]
        for c in range(3):
            im, p = _png(f, p)
            cube = im.reshape(dy, 4, dx, 6)
            tr[m, :, :, c] = cube[Y[m], :, X[m], :].transpose(0, 2, 1)
            if z == 0 and c == 0:   # the encoding's zero: the commonest value of this slice's inactive cells
                mask = np.ones((dy, dx), bool); mask[Y[m], X[m]] = False
                counts += np.bincount(cube.transpose(0, 2, 1, 3)[mask].reshape(-1), minlength=65536)
    zero = int(np.argmax(counts)) if counts.sum() else 1998
    p += 4   # the colour scale (unused, as prt_window.py)
    L = struct.unpack_from('<I', f, p)[0]; p += 4; end = p + L
    first, k = 0, 0
    while p < end:
        im, p = _png(f, p)
        im = im.reshape(-1)
        s, e = np.searchsorted(at, [first, first + im.size])
        col[s:e, k] = im[at[s:e] - first]
        k += 1
        if k == 18:
            k = 0; first += im.size
    return dict(magic=magic, dims=(dx, dy, dz), spacing=sp, min=mn, active=active, positions=pos, sky=sky, transfer=tr, colour=col, zero=zero)


def on_lattice(g, theta, tx, ty, dzw, lat_min, lat_sp, multiplier):
    """(cells [n, 3], positions, w, T, static): every lattice cell whose centre falls in an active source cell takes that probe."""
    th = math.radians(theta); c, s = math.cos(th), math.sin(th)
    dx, dy, dz = g['dims']; sp, mn = g['spacing'], g['min']
    mx = mn + sp * (dx, dy, dz)
    corners = np.array([[mn[0], mn[1]], [mx[0], mn[1]], [mn[0], mx[1]], [mx[0], mx[1]]])
    wx = tx + c * corners[:, 0] - s * corners[:, 1]; wy = ty + s * corners[:, 0] + c * corners[:, 1]
    cx0, cx1 = int(math.floor((wx.min() - lat_min[0]) / lat_sp[0])), int(math.ceil((wx.max() - lat_min[0]) / lat_sp[0]))
    cy0, cy1 = int(math.floor((wy.min() - lat_min[1]) / lat_sp[1])), int(math.ceil((wy.max() - lat_min[1]) / lat_sp[1]))
    cz0, cz1 = int(math.floor((mn[2] + dzw - lat_min[2]) / lat_sp[2])), int(math.ceil((mx[2] + dzw - lat_min[2]) / lat_sp[2]))
    CX, CY = np.meshgrid(np.arange(cx0, cx1), np.arange(cy0, cy1), indexing='xy')
    CX, CY = CX.reshape(-1), CY.reshape(-1)
    rx = lat_min[0] + (CX + 0.5) * lat_sp[0] - tx; ry = lat_min[1] + (CY + 0.5) * lat_sp[1] - ty
    ix = np.floor((c * rx + s * ry - mn[0]) / sp[0]).astype(np.int64); iy = np.floor((-s * rx + c * ry - mn[1]) / sp[1]).astype(np.int64)
    inside = (ix >= 0) & (ix < dx) & (iy >= 0) & (iy < dy)
    CX, CY, ix, iy = CX[inside], CY[inside], ix[inside], iy[inside]
    rank = np.cumsum(g['active'], dtype=np.int32) - 1
    cells, src = [], []
    for cz in range(cz0, cz1):
        iz = int(math.floor((lat_min[2] + (cz + 0.5) * lat_sp[2] - dzw - mn[2]) / sp[2]))
        if iz < 0 or iz >= dz:
            continue
        i = iz + dz * (ix + dx * iy)
        m = g['active'][i]
        if m.any():
            cells.append(np.stack([CX[m], CY[m], np.full(int(m.sum()), cz)], 1))
            src.append(rank[i[m]])
    if not cells:
        return None
    cells, src = np.concatenate(cells), np.concatenate(src)
    p = g['positions'][src]
    pos = np.stack([tx + c * p[:, 0] - s * p[:, 1], ty + s * p[:, 0] + c * p[:, 1], p[:, 2] + dzw], 1)
    # A few of native's probes stand far from any cell (179 of 18.9 M over 16 m); a cell can't use them.
    near = np.abs(pos - (lat_min + (cells + 0.5) * lat_sp)).max(1) <= FAR_PROBE
    cells, src, pos = cells[near], src[near], pos[near]
    div = 999.0 if g['magic'] == 'PRT4' else 10000.0
    w = prt_regrid._dirs(g['sky'][src].astype(np.float32) / div, theta)
    t = prt_regrid._dirs((g['transfer'][src].astype(np.float32) - g['zero']) / div, theta) * multiplier
    l1y, l1x = t[:, :, 1, :].copy(), t[:, :, 3, :].copy()
    t[:, :, 3, :] = c * l1x - s * l1y
    t[:, :, 1, :] = s * l1x + c * l1y
    st = prt_regrid._dirs(g['colour'][src].reshape(-1, 6, 3).astype(np.float32) / STATIC_DIV, theta)
    return cells, pos, w, t, st


def blocks(cells, pos, w, t, st, lat_min, lat_sp):
    """Yields (tile x, tile y, n, base, deflated bytes)."""
    centre = lat_min + (cells + 0.5) * lat_sp
    tx, ty = np.floor(centre[:, 0] / TILE).astype(np.int64), np.floor(centre[:, 1] / TILE).astype(np.int64)
    key = (tx << 32) | (ty & 0xFFFFFFFF)
    order = np.argsort(key, kind='stable')
    cuts = np.flatnonzero(np.diff(key[order])) + 1
    for part in np.split(order, cuts):
        base = cells[part].min(0)
        small = cells[part] - base
        if small.max() > 255:
            raise SystemExit(f'a tile spans {small.max(0)} cells')
        raw = small[:, 0].astype(np.uint8).tobytes() + small[:, 1].astype(np.uint8).tobytes() + small[:, 2].astype(np.uint8).tobytes()
        for a in ((pos[part] - centre[part]), w[part], t[part].reshape(part.size, 72), st[part].reshape(part.size, 18)):
            raw += a.astype('<f2').tobytes(order='F')
        z = zlib.compressobj(6, zlib.DEFLATED, -15)
        yield int(tx[part[0]]), int(ty[part[0]]), part.size, base, z.compress(raw) + z.flush()


def variant_name(path, wanted):
    with open(path, 'rb') as fh:
        _, _, vs = prt_regrid.table(fh.read(1 << 16))
    names = [n for n, _ in vs]
    return wanted if wanted in names else ('' if '' in names else None)


def multiplier_of(path):
    xs = os.path.join(os.path.dirname(path), 'scene.xscene')
    if os.path.exists(xs):
        m = re.search(r'prt_multiplier" value="([^"]+)"', open(xs, encoding='utf-8', errors='replace').read(1 << 18))
        if m:
            return float(m.group(1))
    return 1.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--world', default='cwe_naval_full')
    ap.add_argument('--module', default=MODULE)
    ap.add_argument('--frames', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--only', default='', help='settlement ids, comma-separated; the pilot settlement is taken too if named')
    x = ap.parse_args()
    scene_dir = os.path.join(x.module, 'SceneObj', x.world)
    ground = Ground(x.module, x.world) if os.path.exists(os.path.join(x.module, f'terrain_fine_{x.world}', 'meta.txt')) else None
    dropped = columns = 0
    head = open(os.path.join(scene_dir, 'prt_window.bin'), 'rb').read(48)
    lat_sp, lat_min = np.array(struct.unpack_from('<3f', head, 20), np.float64), np.array(struct.unpack_from('<3f', head, 32), np.float64)
    pilot = next((l.split()[1] for l in open(os.path.join(scene_dir, 'prt_pilot.txt'), encoding='utf-8') if l.startswith('settlement ')), '')
    only = set(i for i in x.only.split(',') if i)
    levels = {}
    for line in open(os.path.join(x.module, f'native_wall_levels_{x.world}.tsv'), encoding='utf-8'):
        if not line.startswith('#'):
            f = line.split()
            levels[f[0]] = f[1]
    rows = [l.rstrip('\n').split('\t') for l in open(x.frames, encoding='utf-8') if not l.startswith('#')]
    stamp = fnv(os.path.join(x.module, f'native_settlements_{x.world}.tsv'))
    temp = x.out + '.part'
    index, probes, done, started = bytearray(), 0, 0, time.time()
    with open(temp, 'wb') as out:
        fixed = b'CWEN' + struct.pack('<iIf6f', 1, stamp, TILE, *lat_min, *lat_sp)
        out.write(fixed + struct.pack('<iq', 0, 0))
        count = 0
        for r in rows:
            sid, scene = r[0], r[1]
            if '@' in sid or (only and sid not in only) or (sid == pilot and sid not in only):
                continue
            try:
                path = prt_regrid.find_scene(scene)
            except FileNotFoundError:
                continue
            name = variant_name(path, f"civilian {levels.get(sid, 'level_3')} ")
            if name is None:
                print(f'{sid}: {scene} has no variant for this level; skipped')
                continue
            m = multiplier_of(path)
            g = read_active(path, name)
            got = on_lattice(g, float(r[2]), float(r[3]), float(r[4]), float(r[5]), lat_min, lat_sp, m)
            if got is None:
                continue
            if ground is not None:
                got, d_, c_ = above_ground(got, ground)
                dropped += d_; columns += c_
                if not got[0].shape[0]:
                    continue
            for tx, ty, n, base, data in blocks(*got, lat_min, lat_sp):
                index += INDEX.pack(tx, ty, n, len(data), int(base[0]), int(base[1]), int(base[2]), out.tell())
                out.write(data)
                count += 1
            probes += got[0].shape[0]
            done += 1
            print(f'{sid} {scene} {name!r} x{m:.2f}: {g["positions"].shape[0]} probes in the scene, {got[0].shape[0]} on the lattice; '
                  f'{probes:,} so far, {out.tell() / 1e9:.2f} GB, {time.time() - started:.0f} s', flush=True)
            del g, got
        at = out.tell()
        out.write(index)
        out.seek(len(fixed))
        out.write(struct.pack('<iq', count, at))
    os.replace(temp, x.out)
    if ground is not None:
        print(f'columns starting {UNDER_GROUND:g} m or more under the world ground dropped: {dropped:,} of {columns:,}')
    else:
        print('no fine heights for this world: no columns dropped')
    print(f'{x.out}: {done} settlements, {probes:,} probes, {count} blocks, {os.path.getsize(x.out) / 1e9:.3f} GB, stamp {stamp:08x}, {time.time() - started:.0f} s')


if __name__ == '__main__':
    main()
