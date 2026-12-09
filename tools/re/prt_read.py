"""Reads a native prt_data.bin (tools/re/PRT_BAKED_GI.md has the format) into arrays, for the baked-light builder stage.

    python -I tools/re/prt_read.py <prt_data.bin> [variant index]     prints a summary and per-channel ranges

read(path, variant) -> dict(name, dims, spacing, min, max, active [N] bool, visibility [N] bool (cells in the shader's
order: z + dz * (x + dx * y)), positions [A, 3], sky [N, 6] (+X, +Y, -X, -Y, down, up; 0..1), transfer [N, 6, 4, 3]
(direction, SH L0 / L1y / L1z / L1x, RGB; signed), colour [N, 6, 3] (direction, RGB), colour_scale). PRT3 decode only.
"""
import io
import struct
import sys

import numpy as np
from PIL import Image


def variants(f):
    _, magic, n = struct.unpack_from('<I4sI', f, 0)
    o, out = 12, []
    for _ in range(n):
        L = struct.unpack_from('<I', f, o)[0]; o += 4
        name = f[o:o + L].decode('latin1').strip(); o += L
        off = struct.unpack_from('<I', f, o)[0]; o += 4
        out.append((name, off))
    return magic.decode('latin1'), o, out


def _pngs(f, p, end):
    ims = []
    while p < end:
        L = struct.unpack_from('<I', f, p)[0]
        ims.append(np.asarray(Image.open(io.BytesIO(f[p + 4:p + 4 + L]))).astype(np.float32))
        p += 4 + L
    return ims


def read(path, variant=0):
    f = open(path, 'rb').read()
    magic, base, vs = variants(f)
    if magic != 'PRT3':
        raise ValueError(f'{path}: {magic}: only PRT3 is decoded (PRT4 uses other block-0 constants: 3999 / 999, loader 0x43D370)')
    name, off = vs[variant]
    b = base + off
    size = struct.unpack_from('<I', f, b)[0]
    end = b + 4 + size
    dx, dy, dz = struct.unpack_from('<3I', f, b + 4)
    sp = struct.unpack_from('<3f', f, b + 16); mn = struct.unpack_from('<3f', f, b + 28); mx = struct.unpack_from('<3f', f, b + 40)
    N = dx * dy * dz
    p = b + 4 + 48 + 8
    def chunk(es):
        nonlocal p
        L = struct.unpack_from('<I', f, p)[0]; a = p + 4; p = a + L * es
        return L, a
    L0, a0 = chunk(1); L1, a1 = chunk(1); L2, a2 = chunk(4)
    active = np.unpackbits(np.frombuffer(f, np.uint8, L0, a0), bitorder='little')[:N].astype(bool)
    vis = np.unpackbits(np.frombuffer(f, np.uint8, L1, a1), bitorder='little')[:N].astype(bool)
    pos = np.frombuffer(f, np.float32, L2, a2).reshape(-1, 3).copy()
    L = struct.unpack_from('<I', f, p)[0]; blk0 = _pngs(f, p + 4, p + 4 + L); p += 4 + L
    scale = struct.unpack_from('<f', f, p)[0]; p += 4
    L = struct.unpack_from('<I', f, p)[0]; blk1 = _pngs(f, p + 4, p + 4 + L); p += 4 + L
    assert p == end, (p, end)
    i = np.arange(N); Z = i % dz; X = i // dz % dx; Y = i // dz // dx
    small = [x for k, x in enumerate(blk0) if k % 9 < 6]; big = [x for k, x in enumerate(blk0) if k % 9 >= 6]
    sky = np.stack([np.stack([small[z * 6 + d] for z in range(dz)]).reshape(-1)[Y + dy * (X + dx * Z)] for d in range(6)], -1) / 10000.0
    tr = np.stack([np.stack([big[z * 3 + c] for z in range(dz)]) for c in range(3)], -1)          # [dz, dy*4, dx*6, 3]
    tr = tr.reshape(dz, dy, 4, dx, 6, 3).transpose(0, 1, 3, 4, 2, 5)[Z, Y, X] / 10000.0 - 2.0      # [N, 6, 4, 3]
    col = np.stack([np.stack([blk1[z * 18 + k] for z in range(dz)]).reshape(-1) for k in range(18)], -1).reshape(N, 6, 3) / 2000.0
    return dict(magic=magic, name=name, dims=(dx, dy, dz), spacing=sp, min=mn, max=mx, active=active, visibility=vis,
                positions=pos, sky=sky.astype(np.float32), transfer=tr.astype(np.float32), colour=col.astype(np.float32), colour_scale=scale)


if __name__ == '__main__':
    d = read(sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 0)
    a = d['active']
    print(f"{d['magic']} variant '{d['name']}': dims {d['dims']} spacing {d['spacing']} box {d['min']} .. {d['max']}")
    print(f"active probes {a.sum()} of {a.size} cells, visibility-tested {d['visibility'].sum()}, colour scale {d['colour_scale']:g}")
    print('sky visibility (active, per direction):', np.round(d['sky'][a].mean(0), 3))
    print('transfer L0 mean (active, per direction, R):', np.round(d['transfer'][a][:, :, 0, 0].mean(0), 4))
    print('static colour max (active, per direction, R):', np.round(d['colour'][a][:, :, 0].max(0), 3))
