"""The coarse ground as the engine draws and queries it (S5 2026-11-29, after R-132's referee run 20261128_140307): each grid
square is two triangles split along its (0,0)-(1,1) diagonal, not a bilinear patch. The game's terrain heights match the
triangles to 2 cm; bilinear was off by up to 0.5 m on slopes (inspector grounds.Grid.at).

ENGINE[0] (builder --coarse-engine-tris, default 0): countryside's and hybrid_build's coarse lookups read the triangles; at 0 they
keep their bilinear heights byte for byte."""
import numpy as np

ENGINE = [0]


def at(H, sp, x, y):
    """Heights of H [i = y / sp, j = x / sp] at points x, y (scalars or arrays), clamped to the grid as the old lookups were."""
    x = np.asarray(x, np.float64)
    y = np.asarray(y, np.float64)
    j = np.clip(x / sp, 0.0, H.shape[1] - 1.001)
    i = np.clip(y / sp, 0.0, H.shape[0] - 1.001)
    j0, i0 = j.astype(int), i.astype(int)
    u, v = j - j0, i - i0
    a, b, c, d = H[i0, j0], H[i0, j0 + 1], H[i0 + 1, j0], H[i0 + 1, j0 + 1]
    if not ENGINE[0]:
        return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v
    return np.where(u >= v, a + (b - a) * u + (d - b) * v, a + (c - a) * v + (d - c) * u)
