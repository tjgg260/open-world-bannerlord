"""The window runtime's probe file (LIGHTING_OWN_BAKER.md step 2, Gameplay/World/PrtWindow.cs).

    python -I tools/world/prt_window.py --from-file <SceneObj>/cwe_naval_full/prt_data.bin --out <SceneObj>/cwe_naval_full/prt_window.bin

Takes a grid already in world axes (prt_regrid's "" variant) and writes its decoded values raw, because the game cannot read
the 16-bit PNGs cheaply. Little-endian:
- 'CWEW', i32 version 1, i32 dx, dy, dz, f32 spacing x, y, z, f32 min x, y, z, i32 probes.
- The open-sky probe, slot 0 of the colour buffer: w[6], T[6][4][3], static[6][3] (96 f32). Medians over the grid's most open
  probes, so open ground bounces as native's open ground does. Static is 0.
- i32 packed[dx * dy * dz], the shader's cell order and 0x43CB70's packing with colour indices from 1: bits 0-18 colour,
  19-30 visibility (0xFFF none), 31 active. An inactive cell is 0, so it reads slot 0 through the shader's fallback.
- Per probe, f32: position[3], w[6], T[6][4][3], static[6][3] (99 f32).

Decode (PRT_BAKED_GI.md, the loader 0x43D370, 0x43E090): w = v / 999 (PRT4) or v / 10000; T = (v - zero) / 999 or / 10000;
static = v / 2000. Directions +X, +Y, -X, -Y, down, up; coefficients L0, L1y, L1z, L1x.
"""
import argparse
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import prt_regrid  # noqa: E402

OPEN_UP = 0.95


def decoded(g):
    div = 999.0 if g['magic'] == 'PRT4' else 10000.0
    a = g['active']
    w = g['sky'][a].astype(np.float64) / div
    t = (g['transfer'][a].astype(np.float64) - g['zero']) / div
    s = g['colour'][a].astype(np.float64) / 2000.0
    return w, t, s


def open_probe(w, t):
    up = w[:, 5] >= OPEN_UP
    if up.sum() < 16:
        up = w[:, 5] >= np.percentile(w[:, 5], 99)
    return np.median(w[up], axis=0), np.median(t[up], axis=0), int(up.sum())


def packed(g):
    a, v = g['active'], g['visibility']
    out = np.zeros(a.size, np.uint32)
    idx = np.arange(1, a.sum() + 1, dtype=np.uint32) & 0x7FFFF
    vis = np.cumsum(a & v) - 1                                  # the tested probes' running count, in cell order
    vis_bits = np.where(v[a], (vis[a] & 0xFFF).astype(np.uint32), 0xFFF).astype(np.uint32)
    out[a] = idx | (vis_bits << 19) | 0x80000000
    return out


def write(g, out):
    """g as prt_regrid.read or regrid gives it. Returns a line for the build's log."""
    w, t, s = decoded(g)
    ow, ot, used = open_probe(w, t)
    dx, dy, dz = g['dims']
    n = w.shape[0]
    probes = np.concatenate([g['positions'].reshape(n, 3), w, t.reshape(n, 72), s.reshape(n, 18)], axis=1).astype('<f4')
    assert probes.shape[1] == 99
    with open(out, 'wb') as f:
        f.write(b'CWEW' + struct.pack('<4i', 1, dx, dy, dz) + struct.pack('<3f', *g['spacing']) + struct.pack('<3f', *g['min']) + struct.pack('<i', n))
        f.write(np.concatenate([ow, ot.reshape(72), np.zeros(18)]).astype('<f4').tobytes())
        f.write(packed(g).astype('<u4').tobytes())
        f.write(probes.tobytes())
    return f'{out}: {dx} x {dy} x {dz}, {n} probes, open-sky probe from {used}: w {np.round(ow, 3).tolist()}'


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--from-file', required=True)
    ap.add_argument('--out', required=True)
    x = ap.parse_args()
    print(write(prt_regrid.read(x.from_file, 0), x.out))


if __name__ == '__main__':
    main()
