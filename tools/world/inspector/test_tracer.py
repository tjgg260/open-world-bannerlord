"""The tracer on a synthetic scene with known answers (R-132 WP2): python -I test_tracer.py -> PASS lines, ALL PASS / exit 1.
Needs tools/inspect_tracer built (dotnet build -c Release, in a no-game slot)."""
import math
import os
import struct
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import tracer  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def cube():
    c = np.array([[x, y, z] for z in (0, 1) for y in (-0.5, 0.5) for x in (-0.5, 0.5)], np.float32)
    q = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return np.array([t for a, b, d, e in q for t in ([c[a], c[b], c[d]], [c[a], c[d], c[e]])], np.float32)


class G:
    def __init__(self, H, x0, y0, step):
        self.H, self.x0, self.y0, self.step = H.astype(np.float32), x0, y0, step


def scene(path, insts, grids, sea, water):
    with open(path, 'wb') as f:
        f.write(b'WIS1'); f.write(struct.pack('<i', 1))
        t = cube().reshape(-1, 9).astype('<f4'); f.write(struct.pack('<i', len(t))); f.write(t.tobytes())
        f.write(struct.pack('<i', len(insts)))
        for iid, M in insts:
            f.write(struct.pack('<ii', 0, iid)); f.write(np.asarray(M, '<f4').reshape(12).tobytes())
        f.write(struct.pack('<i', len(grids)))
        for g in grids:
            ny, nx = g.H.shape
            f.write(struct.pack('<fffii', g.x0, g.y0, g.step, nx, ny)); f.write(g.H.astype('<f4').tobytes())
        f.write(struct.pack('<f', sea))
        w = np.asarray(water, '<f4').reshape(-1, 9); f.write(struct.pack('<i', len(w))); f.write(w.tobytes())


if not os.path.exists(tracer.EXE):
    print('FAIL the tracer is not built:', tracer.EXE)
    sys.exit(1)
with tempfile.TemporaryDirectory() as td:
    # a 10 m cube (scale 10) at (0, 0) standing on z 5; a 2 m cube turned 45 deg at (30, 0) on z 5; ground flat 5 m over x -50..50,
    # y -50..50 except a pit to -10 m at x 40..50 (the sea, 2 m, is drawn there: under the sea's level); a water triangle at z 6
    M1 = [[10, 0, 0, 0], [0, 10, 0, 0], [0, 0, 10, 5.0]]
    c, s = math.cos(math.pi / 4), math.sin(math.pi / 4)
    M2 = [[2 * c, -2 * s, 0, 30], [2 * s, 2 * c, 0, 0], [0, 0, 2, 5.0]]
    xs = np.arange(-50, 51, 1.0)
    H = np.full((len(xs), len(xs)), 5.0)
    H[:, xs >= 40] = -10.0
    sp = os.path.join(td, 's.bin')
    scene(sp, [(7, M1), (8, M2)], [G(H, -50.0, -50.0, 1.0)], 2.0, [[-5, 25, 6, 5, 25, 6, 0, 35, 6]])
    rays = np.array([
        [0, 0, 100, 0, 0, -1],        # onto the big cube's top: z 15 -> t 85, instance 7
        [30, 0, 100, 0, 0, -1],       # onto the small turned cube's top: z 7 -> t 93, instance 8
        [20, 20, 100, 0, 0, -1],      # bare ground at 5 m: t 95, kind 1
        [45, 0, 100, 0, 0, -1],       # the pit under the sea: t 98, kind 2
        [0, 30, 100, 0, 0, -1],       # the water triangle at z 6: t 94, kind 2
        [0, 0, 100, 0, 0, 1],         # up: sky
        [-40, 0, 10, 1, 0, 0],        # level at z 10 toward the big cube's west face (x -5): t 35, instance 7
        [31.2, 0, 100, 0, 0, -1],     # inside the turned cube's footprint corner (its corner reaches x 31.41): instance 8
        [31.6, 0, 100, 0, 0, -1],     # just past the turned cube's corner: ground
    ], np.float32)
    k, i, t, n, line = tracer.trace(sp, rays, threads=2, far=1000.0, log=print)
    for q in range(len(rays)):
        print("   ray", q, "kind", k[q], "id", i[q], "t", round(float(t[q]), 3), "n", np.round(n[q], 3))
    check('a scaled instance: its top at 15 m, its id', k[0] == 3 and i[0] == 7 and abs(t[0] - 85) < 1e-3)
    check('a turned, scaled instance: its top at 7 m, its id', k[1] == 3 and i[1] == 8 and abs(t[1] - 93) < 1e-3)
    check('bare ground at 5 m (the height field, bisected)', k[2] == 1 and abs(t[2] - 95) < 0.01 and n[2][2] > 0.99)
    check('the sea drawn over ground under its level', k[3] == 2 and abs(t[3] - 98) < 0.02)
    check('a water triangle over the ground', k[4] == 2 and abs(t[4] - 94) < 1e-3)
    check('up: sky', k[5] == 0)
    check('a level ray meets the west face, its normal facing the ray', k[6] == 3 and i[6] == 7 and abs(t[6] - 35) < 1e-3 and n[6][0] < -0.99)
    check('the turned cube: its corner caught, just past it the ground', k[7] == 3 and i[7] == 8 and k[8] == 1)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
