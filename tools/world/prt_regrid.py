"""A native town's baked GI (prt_data.bin) re-gridded into our world's axes (B4.4, the Sargot pilot; tools/re/PRT_BAKED_GI.md).

    python -I tools/world/prt_regrid.py --scene vlandia_town_e --variant "civilian level_2 " \
        --frame 100.5182,17439.856,19682.663,-254.660 --out <dir>/prt_data.bin
    python -I tools/world/prt_regrid.py --scene vlandia_town_e --variant "civilian level_2 " --roundtrip

The layouts, checked on vlandia_town_e (PRT4) on 2026-10-27:
- **Masks and positions.** The active and visibility-tested masks (1 bit a cell, LSB first) and the active probes'
  positions are in the shader's cell order i = z + dz * (x + dx * y).
- **Block 0, per z slice, 9 PNGs.**
  - 6 sky-visibility images (directions +X, +Y, -X, -Y, down, up), each holding dx * dy values x-major (flat
    x * dy + y). Every inactive cell is 0.
  - 3 transfer images (R, G, B) of (dy * 4) x (dx * 6): row y * 4 + k (SH L0, L1y, L1z, L1x), column x * 6 + d. Inactive
    cells sit at the encoding's zero, which is +2.0 in the -2..4 range (PRT3 20000, PRT4 about 1998). It is taken from
    the file's own inactive cells.
- **The colour scale:** f32.
- **Block 1, 18 PNGs a group (direction-major: d0 R, G, B, d1 ...).** Each component's group images, concatenated, are
  the values in shader cell order: z fastest.
- **Header:** u32 header size, magic, u32 count, then (u32 length, name, u32 offset from the header's end) a variant.
  Each variant: u32 size, dims, spacing, min, max, u32 32, u32 cells, the masks, the positions, block 0 (u32 bytes, then
  length-prefixed PNGs), the colour scale, block 1.

The re-grid:
- **Cells.** The new grid is axis-aligned in world metres, at the same spacing over the rotated box. Each new cell takes
  the source probe whose cell contains its centre mapped back (scene = R(-theta) (world - t), z - dz).
- **Directions.** For the sky, the transfer columns and the colour, the four horizontal directions are re-projected
  between the two nearest source axes; up and down stay.
- **The transfer.** Each column's L1 x/y is rotated by theta about the encoding's zero (L0 and L1z stay).
- **Positions** are transformed exactly.
- **The fallback probe** for the world (scene+0x784) is an inactive cell whose neighbourhood is all inactive: outside the
  box the shader then falls back to the envmap ambient, today's look.
"""
import argparse
import io
import math
import os
import re
import struct
import sys

import numpy as np
from PIL import Image

GAME = r"C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules"


def find_scene(scene):
    for mod in ('SandBoxCore', 'SandBox', 'NavalDLC', 'Native'):
        p = os.path.join(GAME, mod, 'SceneObj', scene, 'prt_data.bin')
        if os.path.exists(p):
            return p
    raise FileNotFoundError(f'no prt_data.bin for {scene}')


def table(f):
    hs, magic, n = struct.unpack_from('<I4sI', f, 0)
    o, out = 12, []
    for _ in range(n):
        L = struct.unpack_from('<I', f, o)[0]; o += 4
        name = f[o:o + L].decode('latin1'); o += L
        off = struct.unpack_from('<I', f, o)[0]; o += 4
        out.append((name, off))
    return magic.decode('latin1'), o, out


def _pngs(f, p, end):
    ims = []
    while p < end:
        L = struct.unpack_from('<I', f, p)[0]
        ims.append(np.asarray(Image.open(io.BytesIO(f[p + 4:p + 4 + L]))).astype(np.int64))
        p += 4 + L
    return ims


def read(path, variant):
    """One variant as raw per-cell arrays (cells in the shader's order)."""
    f = open(path, 'rb').read()
    magic, base, vs = table(f)
    names = [n for n, _ in vs]
    k = names.index(variant) if isinstance(variant, str) else variant
    b = base + vs[k][1]
    size = struct.unpack_from('<I', f, b)[0]
    end = b + 4 + size
    dx, dy, dz = struct.unpack_from('<3I', f, b + 4)
    sp = np.array(struct.unpack_from('<3f', f, b + 16)); mn = np.array(struct.unpack_from('<3f', f, b + 28)); mx = np.array(struct.unpack_from('<3f', f, b + 40))
    w32, cells = struct.unpack_from('<2I', f, b + 52)
    N = dx * dy * dz
    assert cells == N, (cells, N)
    p = b + 60

    def chunk(es):
        nonlocal p
        L = struct.unpack_from('<I', f, p)[0]; a = p + 4; p = a + L * es
        return L, a
    L0, a0 = chunk(1); L1, a1 = chunk(1); L2, a2 = chunk(4)
    active = np.unpackbits(np.frombuffer(f, np.uint8, L0, a0), bitorder='little')[:N].astype(bool)
    vis = np.unpackbits(np.frombuffer(f, np.uint8, L1, a1), bitorder='little')[:N].astype(bool)
    pos = np.frombuffer(f, np.float32, L2, a2).reshape(-1, 3).astype(np.float64)
    L = struct.unpack_from('<I', f, p)[0]; blk0 = _pngs(f, p + 4, p + 4 + L); p += 4 + L
    scale = struct.unpack_from('<f', f, p)[0]; p += 4
    L = struct.unpack_from('<I', f, p)[0]; blk1 = _pngs(f, p + 4, p + 4 + L); p += 4 + L
    assert p == end, (p, end)
    assert len(blk0) == dz * 9 and len(blk1) % 18 == 0
    i = np.arange(N); Z = i % dz; X = (i // dz) % dx; Y = i // dz // dx
    sky = np.stack([np.stack([blk0[z * 9 + d].reshape(-1) for z in range(dz)])[Z, X * dy + Y] for d in range(6)], -1)            # [N, 6]
    big = np.stack([np.stack([blk0[z * 9 + 6 + c] for z in range(dz)]) for c in range(3)], -1)                                    # [dz, dy*4, dx*6, 3]
    tr = big.reshape(dz, dy, 4, dx, 6, 3)[Z, Y, :, X, :, :].transpose(0, 2, 1, 3)                                               # [N, 6 dirs, 4 coefs, 3]
    groups = len(blk1) // 18
    col = np.stack([np.concatenate([blk1[g * 18 + k].reshape(-1) for g in range(groups)])[:N] for k in range(18)], -1).reshape(N, 6, 3)
    vals, counts = np.unique(tr[~active], return_counts=True) if (~active).any() else (np.array([1998]), np.array([1]))
    zero = int(vals[np.argmax(counts)])
    return dict(magic=magic, name=vs[k][0], names=names, dims=(dx, dy, dz), spacing=sp, min=mn, max=mx, w32=w32, active=active,
                visibility=vis, positions=pos, sky=sky, transfer=tr, colour=col, colour_scale=scale, zero=zero,
                maxraw=3999 if magic == 'PRT4' else 65535)


def _png(a):
    a = np.clip(np.rint(a), 0, 65535).astype('<u2')
    im = Image.fromarray(a)   # uint16 little-endian: Pillow's I;16
    b = io.BytesIO(); im.save(b, format='PNG')
    return b.getvalue()


def variant_bytes(g):
    dx, dy, dz = g['dims']
    N = dx * dy * dz
    i = np.arange(N); Z = i % dz; X = (i // dz) % dx; Y = i // dz // dx
    out = bytearray()
    out += struct.pack('<3I', dx, dy, dz) + struct.pack('<3f', *g['spacing']) + struct.pack('<3f', *g['min']) + struct.pack('<3f', *g['max'])
    out += struct.pack('<2I', g.get('w32', 32), N)
    for m in (g['active'], g['visibility']):
        bits = np.packbits(m.astype(np.uint8), bitorder='little').tobytes()
        out += struct.pack('<I', len(bits)) + bits
    pos = g['positions'].astype('<f4').reshape(-1)
    out += struct.pack('<I', pos.size) + pos.tobytes()
    blk0 = bytearray()
    for z in range(dz):
        m = Z == z
        for d in range(6):
            img = np.zeros(dx * dy, np.int64); img[X[m] * dy + Y[m]] = g['sky'][m, d]
            p = _png(img.reshape(dy, dx)); blk0 += struct.pack('<I', len(p)) + p
        for c in range(3):
            img = np.full((dy, 4, dx, 6), g['zero'], np.int64)
            img[Y[m], :, X[m], :] = g['transfer'][m][:, :, :, c].transpose(0, 2, 1)
            p = _png(img.reshape(dy * 4, dx * 6)); blk0 += struct.pack('<I', len(p)) + p
    out += struct.pack('<I', len(blk0)) + blk0
    out += struct.pack('<f', g['colour_scale'])
    blk1 = bytearray()
    flat = g['colour'].reshape(N, 18)
    per = dx * dy
    groups = (N + per - 1) // per
    for gi in range(groups):
        for k in range(18):
            seg = np.zeros(per, np.int64); s = flat[gi * per:(gi + 1) * per, k]; seg[:len(s)] = s
            p = _png(seg.reshape(dy, dx)); blk1 += struct.pack('<I', len(p)) + p
    out += struct.pack('<I', len(blk1)) + blk1
    return struct.pack('<I', len(out)) + bytes(out)


def write(path, magic, named):
    """named: [(variant name, grid dict)]. Names given the same grid object share one copy of its data: the loader
    (0x43BEE0) seeks to the matched name's offset + header size + 4, so the offsets may repeat."""
    blocks, entries, off, at = [], bytearray(), 0, {}
    for name, g in named:
        if id(g) not in at:
            vb = variant_bytes(g)
            at[id(g)] = off
            blocks.append(vb); off += len(vb)
        nb = name.encode('latin1')
        entries += struct.pack('<I', len(nb)) + nb + struct.pack('<I', at[id(g)])
    head = magic.encode('latin1') + struct.pack('<I', len(named)) + bytes(entries)
    with open(path, 'wb') as fh:
        fh.write(struct.pack('<I', len(head)) + head)
        for vb in blocks:
            fh.write(vb)


def _dirs(v, theta):
    """v [..., 6, ...] along axis 1 (directions +X, +Y, -X, -Y, down, up): the horizontal four re-projected into world
    axes (world direction j at angle 90 j degrees is scene angle 90 j - theta)."""
    out = v.copy()
    for j in range(4):
        a = (90.0 * j - theta) % 360.0
        k0 = int(math.floor(a / 90.0)) % 4; fr = a / 90.0 - math.floor(a / 90.0)
        out[:, j] = (1.0 - fr) * v[:, k0] + fr * v[:, (k0 + 1) % 4]
    return out


def regrid(g, theta, tx, ty, dzw):
    th = math.radians(theta); c, s = math.cos(th), math.sin(th)
    dx, dy, dz = g['dims']; sp, mn, mx = g['spacing'], g['min'], g['max']
    corners = np.array([[mn[0], mn[1]], [mx[0], mn[1]], [mn[0], mx[1]], [mx[0], mx[1]]])
    wc = np.stack([tx + c * corners[:, 0] - s * corners[:, 1], ty + s * corners[:, 0] + c * corners[:, 1]], 1)
    wmin = np.array([wc[:, 0].min(), wc[:, 1].min(), mn[2] + dzw]); wmax = np.array([wc[:, 0].max(), wc[:, 1].max(), mx[2] + dzw])
    ndx, ndy = int(math.ceil((wmax[0] - wmin[0]) / sp[0])), int(math.ceil((wmax[1] - wmin[1]) / sp[1]))
    wmax = np.array([wmin[0] + ndx * sp[0], wmin[1] + ndy * sp[1], wmax[2]])
    N2 = ndx * ndy * dz
    i = np.arange(N2); Z = i % dz; X = (i // dz) % ndx; Y = i // dz // ndx
    cw = np.stack([wmin[0] + (X + 0.5) * sp[0], wmin[1] + (Y + 0.5) * sp[1]], 1)
    rx, ry = cw[:, 0] - tx, cw[:, 1] - ty
    sx, sy = c * rx + s * ry, -s * rx + c * ry                       # R(-theta)
    ix = np.floor((sx - mn[0]) / sp[0]).astype(np.int64); iy = np.floor((sy - mn[1]) / sp[1]).astype(np.int64)
    inside = (ix >= 0) & (ix < dx) & (iy >= 0) & (iy < dy)
    src = np.where(inside, Z + dz * (np.clip(ix, 0, dx - 1) + dx * np.clip(iy, 0, dy - 1)), 0)
    active = inside & g['active'][src]
    vis = active & g['visibility'][src]
    # positions: each active source probe's stored position, transformed
    src_rank = np.cumsum(g['active']) - 1
    sp_pos = g['positions'][src_rank[src[active]]]
    pw = np.stack([tx + c * sp_pos[:, 0] - s * sp_pos[:, 1], ty + s * sp_pos[:, 0] + c * sp_pos[:, 1], sp_pos[:, 2] + dzw], 1)
    sky = np.where(active[:, None], _dirs(g['sky'][src].astype(np.float64), theta), 0.0)
    z0 = g['zero']
    tr = g['transfer'][src].astype(np.float64) - z0                  # [N2, 6, 4, 3], about zero
    tr = _dirs(tr, theta)
    l1y, l1x = tr[:, :, 1, :].copy(), tr[:, :, 3, :].copy()
    tr[:, :, 3, :] = c * l1x - s * l1y
    tr[:, :, 1, :] = s * l1x + c * l1y
    tr = np.where(active[:, None, None, None], tr + z0, z0)
    tr = np.clip(tr, 0, g['maxraw'])
    col = np.where(active[:, None, None], _dirs(g['colour'][src].astype(np.float64), theta), 0.0)
    out = dict(g)
    out.update(dims=(ndx, ndy, dz), min=wmin, max=wmax, active=active, visibility=vis, positions=pw, sky=sky, transfer=tr, colour=col)
    return out


def level_targets(xs):
    """Every variant name the engine can look for in this scene. 0x1B6790 builds it from the scene's active levels
    (0x1C6BF0: the names in the scene's level table whose bit is in the active mask, scene+0x98BE8), sorted, "base" left
    out, each followed by a space (0x386FF0), and 0x43BEE0 takes the first variant with exactly that name. So one name
    per subset of the scene's own table (its first <levels> block) covers any mask: our world's base, level_1..3 give
    "", "level_1 ", ..., "level_1 level_2 level_3 ". Native's "civilian level_2 " can never match there, since the
    world's table has no civilian or siege level (build 51's file had only those and "")."""
    m = re.search(r'<levels>(.*?)</levels>', xs, re.S)
    lv = sorted({n for n in re.findall(r'<level name="([^"]+)"', m.group(1)) if n != 'base'}) if m else []
    if len(lv) > 8:
        print(f'prt pilot: {len(lv)} levels in the scene table; names for the first 8 only')
        lv = lv[:8]
    return [''.join(n + ' ' for i, n in enumerate(lv) if k >> i & 1) for k in range(1 << len(lv))]


def gi_off(xs):
    """The xscene text with gi_data_exists false (replaced, or placed after prt_multiplier): the engine then loads no
    grid at scene load (scene+0x790 is read only by the load 0x1B6790)."""
    key = 'gi_data_exists'
    nl = '\r\n' if '\r\n' in xs else '\n'
    if re.search(r'<property name="' + key + r'" value="[^"]*"', xs):
        return re.sub(r'(<property name="' + key + r'" value=")[^"]*"', lambda m: m.group(1) + 'false"', xs, count=1)
    xs, n = re.subn(r'(\n(\s*)<property name="prt_multiplier" value="[^"]*"/>)', lambda m: m.group(1) + nl + m.group(2) + f'<property name="{key}" value="false"/>', xs, count=1)
    if n != 1:
        raise SystemExit('prt pilot: no prt_multiplier property to place gi_data_exists after; the engine would load the grid at scene load')
    return xs


def open_sky_fallback(g):
    """The fallback cell for the world outside the grid: the most open corner of 8 active probes. Outside the box the
    shader (get_ambient_from_prt_grid) lights every pixel from the probes at cells idx - 1 .. idx around this index, not
    from the envmap; with none active it reads the cell's colour index anyway, 0 for an inactive cell, so probe 0. Scored
    on the 8 probes' lowest sky visibility, up plus the least open side. Returns (x, y, z)."""
    dx, dy, dz = g['dims']
    i = np.arange(dx * dy * dz); Y, X, Z = i // dz // dx, (i // dz) % dx, i % dz
    A = np.zeros((dy, dx, dz), bool); A[Y, X, Z] = g['active']
    S = np.zeros((dy, dx, dz, 6)); S[Y, X, Z] = g['sky'] / (999.0 if g['magic'] == 'PRT4' else 10000.0)
    corners = [(a, b, c) for a in (0, 1) for b in (0, 1) for c in (0, 1)]
    cut = lambda v, a, b, c: v[a:dy - 1 + a, b:dx - 1 + b, c:dz - 1 + c]
    ok = np.logical_and.reduce([cut(A, *k) for k in corners])
    low = np.stack([cut(S, *k) for k in corners]).min(0)
    score = np.where(ok, low[..., 5] + low[..., :4].min(-1), -1.0)
    y, x, z = np.unravel_index(np.argmax(score), score.shape)
    if score[y, x, z] < 0:
        raise SystemExit('prt pilot: no corner of 8 active probes for the fallback')
    return (int(x) + 1, int(y) + 1, int(z) + 1)


def keep_visibility(g, n):
    """Only the first n probes keep their visibility test (0xFFF for the rest: no depth render, no atlas sampling). The
    loader's zero-size buffer path is untested, so a file keeps at least 1 (LIGHTING_OWN_BAKER.md E4)."""
    out = dict(g)
    vis = g['visibility'].copy()
    on = np.flatnonzero(vis)
    vis[on[max(1, n):]] = False
    out['visibility'] = vis
    return out


def pad(g, dims):
    """The grid inside a larger one of dims, centred, the new cells inactive (LIGHTING_OWN_BAKER.md E5: shader and load
    cost at window size). Probe data and positions are unchanged; only the cell order and the box move."""
    dx, dy, dz = g['dims']; nx, ny, nz = dims
    ox, oy, oz = (nx - dx) // 2, (ny - dy) // 2, (nz - dz) // 2
    if min(ox, oy, oz) < 0:
        raise SystemExit('prt pad: dims smaller than the grid')
    N2 = nx * ny * nz
    i = np.arange(dx * dy * dz); Z, X, Y = i % dz, (i // dz) % dx, i // dz // dx
    new = (Z + oz) + nz * ((X + ox) + nx * (Y + oy))
    out = dict(g)
    for key, zero in (('active', False), ('visibility', False), ('sky', 0), ('transfer', g['zero']), ('colour', 0)):
        v = g[key]
        w = np.full((N2,) + v.shape[1:], zero, dtype=(bool if v.dtype == bool else np.int32))
        w[new] = v
        out[key] = w
    sp = np.asarray(g['spacing'], dtype=np.float64)
    out['dims'] = (nx, ny, nz)
    out['min'] = np.asarray(g['min']) - sp * (ox, oy, oz)
    out['max'] = out['min'] + sp * (nx, ny, nz)
    return out


def install(out_dir, xs, towns, ids, variant_for, scene_obj_dirs=None, frames_tsv=None):
    """The builder's stage (build_native_scene.py --prt-pilot): the first listed settlement's baked GI, at the level the
    build bakes it (variant_for), re-gridded with the build's own placement (world = t.world + R (scene - t.center),
    z + t.dz) into out_dir/prt_data.bin, one copy under every name the loader can look for (level_targets).
    - The xscene gets gi_data_exists=false and nothing else. scene+0x790 is read only by the load (0x1B6790), so the
      engine loads no grid and baked_gi=0 is the pilot-less world's state exactly. Without the property the scene
      constructor's default 1 applies (0x19F639), which is what every build so far had.
    - baked_gi=1 loads the grid at runtime (BakedGi.cs, the engine's own reload calls). It takes the fallback probe (an
      open-sky corner of active probes: outside the grid the shader uses it, not the envmap; open_sky_fallback) and native
      Sargot's prt_multiplier from out_dir/prt_pilot.txt, so the xscene keeps the template's values.
    One grid per scene: further ids are reported and skipped. Returns the xscene text."""
    ids = [i for i in ids if i]
    if not ids:
        return xs
    if len(ids) > 1:
        print(f'prt pilot: one grid per scene; {ids[1:]} skipped')
    sid = ids[0]
    t = next((t for t in towns if t.id == sid), None)
    if t is None:
        print(f'prt pilot: no settlement {sid} in this build; skipped')
        return xs
    level, mode = variant_for(sid)
    name = f'{mode} {level} '
    src = None
    for d in (scene_obj_dirs or []) + [os.path.join(GAME, m, 'SceneObj') for m in ('SandBoxCore', 'SandBox', 'NavalDLC')]:
        q = os.path.join(d, t.scene, 'prt_data.bin')
        if os.path.exists(q):
            src = q
            break
    if src is None:
        print(f'prt pilot: {t.scene} has no prt_data.bin; skipped')
        return xs
    g = read(src, name)
    theta = math.degrees(float(t.theta))
    c0 = np.asarray(t.R) @ np.asarray(t.center, dtype=np.float64)
    tx, ty, dzw = float(t.world[0] - c0[0]), float(t.world[1] - c0[1]), float(t.dz)
    if frames_tsv and os.path.exists(frames_tsv):
        for line in open(frames_tsv, encoding='utf-8'):
            f = line.rstrip('\n').split('\t')
            if f[0] == sid:
                print(f'prt pilot: frame check against {os.path.basename(frames_tsv)}: theta {theta:.3f} / {float(f[2]):.3f}, '
                      f't ({tx:.1f}, {ty:.1f}) / ({float(f[3]):.1f}, {float(f[4]):.1f}), dz {dzw:.2f} / {float(f[5]):.2f}')
    w = regrid(g, theta, tx, ty, dzw)
    names = level_targets(xs)
    path = os.path.join(out_dir, 'prt_data.bin')
    write(path, g['magic'], [(n, w) for n in names])
    import prt_window   # light_window's probes in raw form (Gameplay/World/PrtWindow.cs): unused while it is 0
    print('prt pilot: ' + prt_window.write(w, os.path.join(out_dir, 'prt_window.bin')))
    fb = open_sky_fallback(w)
    with open(os.path.join(out_dir, 'prt_pilot.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(f'settlement {sid}\nsource {t.scene} {name.strip()}\nfallback {fb[0]} {fb[1]} {fb[2]}\nmultiplier 1.000\n'
                 f'dims {w["dims"][0]} {w["dims"][1]} {w["dims"][2]}\n')
    xs = gi_off(xs)
    print(f"prt pilot: {sid} ({t.scene} '{name}', {g['magic']}) re-gridded to world axes: dims {w['dims']}, {int(w['active'].sum())} active probes, "
          f"box {tuple(np.round(w['min'], 1))} .. {tuple(np.round(w['max'], 1))}; {path} ({os.path.getsize(path) / 1e6:.1f} MB) under {len(names)} names "
          f"{names}; fallback probe {fb[0]}, {fb[1]}, {fb[2]} (prt_pilot.txt); gi_data_exists false (baked_gi=1 loads it at runtime)")
    return xs


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--gi-off', nargs=2, metavar=('IN', 'OUT'), help='only write a copy of the xscene IN with gi_data_exists false to OUT '
                    '(a test on a built world: the engine then loads no grid, baked_gi=1 loads it)')
    ap.add_argument('--pilot', metavar='FALLBACK', help='with --out: also write prt_pilot.txt beside it, "x,y,z" the fallback probe ("auto": '
                    'the sky corner) and multiplier 1.000')
    ap.add_argument('--fallback-of', metavar='BIN', help='only print the open-sky fallback cell of a built grid (the "" variant)')
    ap.add_argument('--from-file', metavar='BIN', help='start from a grid already in world axes (a built world\'s prt_data.bin, its "" variant) instead of '
                    '--scene, --variant and --frame; with --out, and --keep-visibility and --pad, a test file for that world')
    ap.add_argument('--keep-visibility', type=int, metavar='N', help='only the first N probes keep their visibility test (at least 1)')
    ap.add_argument('--pad', metavar='X,Y,Z', help='the grid centred in a larger one of these dims')
    ap.add_argument('--scene')
    ap.add_argument('--variant', help='the source variant name, e.g. "civilian level_2 " (trailing space as stored)')
    ap.add_argument('--frame', help='theta,tx,ty,dz (frames.tsv / settlement_frames.py)')
    ap.add_argument('--out')
    ap.add_argument('--names', default='|level_1 |level_2 |level_1 level_2 |level_3 |level_1 level_3 |level_2 level_3 |level_1 level_2 level_3 ',
                    help='variant names to write, "|"-separated (one copy of the grid under each; the default is level_targets '
                         'for a scene table of base, level_1..3, as our world has)')
    ap.add_argument('--roundtrip', action='store_true', help='read, write back unchanged, read again and compare every value')
    a = ap.parse_args()
    if a.gi_off:
        xs = open(a.gi_off[0], encoding='utf-8', newline='').read()
        open(a.gi_off[1], 'w', encoding='utf-8', newline='').write(gi_off(xs))
        print(f'{a.gi_off[1]}: gi_data_exists false')
        return 0
    if a.from_file:
        w = read(a.from_file, '')
        if a.keep_visibility is not None:
            w = keep_visibility(w, a.keep_visibility)
        fb = open_sky_fallback(w)
        if a.pad:
            before = w['dims']
            w = pad(w, tuple(int(v) for v in a.pad.split(',')))
            fb = (fb[0] + (w['dims'][0] - before[0]) // 2, fb[1] + (w['dims'][1] - before[1]) // 2, fb[2] + (w['dims'][2] - before[2]) // 2)
        names = a.names.split('|')
        write(a.out, w['magic'], [(n, w) for n in names])
        with open(os.path.join(os.path.dirname(os.path.abspath(a.out)), 'prt_pilot.txt'), 'w', encoding='utf-8', newline='\n') as fh:
            fh.write(f'settlement -\nsource {os.path.basename(a.from_file)}\nfallback {fb[0]} {fb[1]} {fb[2]}\nmultiplier 1.000\n'
                     f'dims {w["dims"][0]} {w["dims"][1]} {w["dims"][2]}\n')
        print(f"{a.out}: dims {w['dims']}, {int(np.count_nonzero(w['active']))} active, {int(np.count_nonzero(w['visibility']))} tested, fallback {fb}, "
              f"{os.path.getsize(a.out) / 1e6:.1f} MB")
        return 0
    if a.fallback_of:
        print(open_sky_fallback(read(a.fallback_of, '')))
        return 0
    if not a.scene or not a.variant:
        ap.error('--scene and --variant are required')
    src = find_scene(a.scene)
    g = read(src, a.variant)
    dx, dy, dz = g['dims']
    print(f"{a.scene} '{g['name']}' ({g['magic']}): dims {g['dims']} spacing {tuple(g['spacing'])} box {tuple(np.round(g['min'], 1))} .. {tuple(np.round(g['max'], 1))}, "
          f"{g['active'].sum()} active, transfer zero {g['zero']}")
    if a.roundtrip:
        tmp = (a.out or os.path.join(os.environ.get('TEMP', '.'), 'prt_roundtrip.bin'))
        write(tmp, g['magic'], [(g['name'], g)])
        h = read(tmp, 0)
        ok = all(np.array_equal(g[k], h[k]) for k in ('active', 'visibility', 'sky', 'transfer', 'colour')) and np.allclose(g['positions'], h['positions'])
        print(f"round trip: {'IDENTICAL' if ok else 'DIFFERENT'} ({os.path.getsize(tmp) / 1e6:.1f} MB written, source variant {os.path.getsize(src) / 1e6:.1f} MB file)")
        for k in ('active', 'visibility', 'sky', 'transfer', 'colour'):
            if not np.array_equal(g[k], h[k]):
                print(f'  {k} differs: {np.sum(g[k] != h[k])} values')
        return 0 if ok else 1
    th, tx, ty, dzw = (float(x) for x in a.frame.split(','))
    w = regrid(g, th, tx, ty, dzw)
    names = a.names.split('|')
    write(a.out, g['magic'], [(n, w) for n in names])
    fb = open_sky_fallback(w)
    print(f"world grid: dims {w['dims']} box {tuple(np.round(w['min'], 1))} .. {tuple(np.round(w['max'], 1))}, {w['active'].sum()} active "
          f"({w['active'].sum() / g['active'].sum():.2f}x the source), written as {len(names)} variants {names} to {a.out} ({os.path.getsize(a.out) / 1e6:.1f} MB)")
    print(f"fallback probe for the world (scene+0x784, prt_fallback_probe_index): {fb}")
    if a.pilot:
        p = fb if a.pilot == 'auto' else tuple(int(v) for v in a.pilot.split(','))
        with open(os.path.join(os.path.dirname(os.path.abspath(a.out)), 'prt_pilot.txt'), 'w', encoding='utf-8', newline='\n') as fh:
            fh.write(f'settlement -\nsource {a.scene} {a.variant.strip()}\nfallback {p[0]} {p[1]} {p[2]}\nmultiplier 1.000\n'
                     f'dims {w["dims"][0]} {w["dims"][1]} {w["dims"][2]}\n')
        print(f'prt_pilot.txt: fallback {p}, multiplier 1.000')
    return 0


if __name__ == '__main__':
    sys.exit(main())
