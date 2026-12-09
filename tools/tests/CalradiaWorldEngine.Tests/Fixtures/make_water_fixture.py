"""The water field test fixture: a small CWWF v2 field (2 x 2 tiles) and its CWWV v1 vectors, written by the builder's own
encoder (tools/world/water_field.py encode) and its expected answers from the builder's reference reader (Reader.at), so the C#
reader (WaterFieldReader.Lookup, the engine cave WL's twin) is held to the reference bit for bit.

    python -I tools/tests/CalradiaWorldEngine.Tests/Fixtures/make_water_fixture.py

Writes water_field_fixture.bin and water_field_fixture_vectors.bin next to this file. Deterministic (fixed seed): rerun only when
the format or the reference reader changes, and commit both files.

The tiles (row by row from the origin):
  0 uniform SEA; 1 uniform DRY;
  2 full: sloping L water, a DRY patch, a SEA patch, and one L cell with a corner left without a level (65535);
  3 full: G water with waves, L water, and a block of L cells with the step bit set (nearest corner, no blending).
"""
import math
import os
import random
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..', '..', '..'))
sys.path.insert(0, os.path.join(ROOT, 'tools', 'world'))
import water_field as wf  # noqa: E402

OX, OY = -100.5, 37.25          # a non-zero origin, so origin handling is tested
SEA_LEVEL = 0.0


def field():
    n = 2 * wf.TILE
    cls = np.zeros((n, n), np.uint8)
    lev = np.full((n + 1, n + 1), np.nan, np.float32)
    T = wf.TILE
    cls[0:T, T:2 * T] = wf.DRY                                    # tile 1
    # tile 2 (rows T.., cols 0..T)
    cls[T:2 * T, 0:T] = wf.L
    cls[T + 20:T + 28, 4:12] = wf.DRY
    cls[T + 2:T + 6, 24:30] = wf.SEA
    for r in range(T, 2 * T + 1):
        for c in range(0, T + 1):
            lev[r, c] = 3.0 + 0.0517 * (r - T) + 0.0311 * c + 0.4 * math.sin(c * 0.7)
    # tile 3 (rows T.., cols T..)
    cls[T:2 * T, T:2 * T] = wf.G
    cls[T + 8:2 * T, T + 16:2 * T] = wf.L
    for r in range(T, 2 * T + 1):
        for c in range(T, 2 * T + 1):
            lev[r, c] = 1.25 + 0.002 * (r - T) * (c - T) + (0.9 if c - T >= 16 and r - T >= 8 else 0.0)
    return dict(cls=cls, lev=lev, sea=SEA_LEVEL, n=n)


def main():
    f = field()
    data = bytearray(wf.encode(f, OX, OY))
    T = wf.TILE
    # tile 2: one L cell's corner without a level (cell (li 10, lj 10): sample (10, 10) of the tile's 33 x 33 levels)
    kind, _, _, base, off2, _ = struct.unpack_from('<BBHfII', data, 64 + 16 * 2)
    assert kind == 1
    npal = data[off2]
    struct.pack_into('<H', data, off2 + 4 + 8 * npal + 2 * (10 * (T + 1) + 10), wf.NO_LEVEL)
    # tile 3: the step bit on a block of its L cells
    kind, _, _, base, off3, _ = struct.unpack_from('<BBHfII', data, 64 + 16 * 3)
    assert kind == 1
    npal = data[off3]
    idx = off3 + 4 + 8 * npal + 2 * (T + 1) ** 2
    for li in range(12, 20):
        for lj in range(18, 26):
            data[idx + li * T + lj] |= 0x80
    data = bytes(data)
    r = wf.Reader(data)

    pts = []
    lat = wf.LATTICE
    size = 2 * T * lat
    # every cell at its centre; cell corners and edges exactly
    for i in range(2 * T):
        for j in range(2 * T):
            pts.append((OX + (j + 0.5) * lat, OY + (i + 0.5) * lat))
    for i in range(0, 2 * T + 1, 3):
        for j in range(0, 2 * T + 1, 5):
            pts.append((OX + j * lat, OY + i * lat))
    # outside: west, south, east, north, and far away
    pts += [(OX - 0.01, OY + 10), (OX + 10, OY - 0.01), (OX + size, OY + 10), (OX + 10, OY + size),
            (OX + size + 500, OY + size + 500), (OX - 1e6, OY - 1e6)]
    rng = random.Random(7)
    for _ in range(2000):
        pts.append((OX + rng.uniform(-20, size + 20), OY + rng.uniform(-20, size + 20)))

    vec = []
    for x, y in pts:
        x, y = struct.unpack('<ff', struct.pack('<ff', x, y))     # the C# reader gets f32 inputs
        c, lv = r.at(x, y)
        vec.append((x, y, float('nan') if lv is None else lv, c))
    with open(os.path.join(HERE, 'water_field_fixture.bin'), 'wb') as fh:
        fh.write(data)
    wf.write_vectors(os.path.join(HERE, 'water_field_fixture_vectors.bin'), vec)
    by = [0] * 5
    for v in vec:
        by[v[3]] += 1
    nolevel = sum(1 for v in vec if v[3] not in (wf.SEA, wf.DRY) and math.isnan(v[2]))
    print(f'{len(data)} B field, {len(vec)} vectors: SEA {by[0]}, G {by[1]}, L {by[2]}, DRY {by[4]}; {nolevel} with no level')


if __name__ == '__main__':
    main()
