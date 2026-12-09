"""A settlement's blend ring as a harmonic fill (coordinator 2026-10-26: the "sunburst" fans round every settlement).

settlements.apply_terrain bends the world to meet a settlement's edge: the edge mismatch r(phi) (scene ground + level
offset minus world ground, per direction, smoothed over +-9 deg) was carried straight out along each direction times a
radial smoothstep, over the whole blend reach (497 m for town_V1). Every wiggle of r along the edge became a ridge or a
furrow running radially outward -- the hillshade shows a sunburst round almost every settlement.

Here the ring's offset d solves Laplace's equation instead: d = r(phi) on the settlement's own edge, 0 at the outer rim
(own edge + reach) and on ground another settlement already holds (the stamping's lock). A harmonic function damps an
angular wiggle of order m like (r_in / r) ** m away from the edge, so spokes die within a few tens of metres while the
mean offset still eases smoothly to nothing at the rim. Solved by red-black SOR on the coarse grid, started from the old
ramp (already close: a few hundred sweeps).
"""
import numpy as np

OMEGA = 1.9      # SOR over-relaxation
SWEEPS = 600     # at most; stops earlier below TOL
TOL = 0.005      # m: largest change in a sweep


def harmonic_ring(start, fixed, value, sweeps=SWEEPS, tol=TOL):
    """Solve Laplace on the free cells (~fixed) of a 2-D grid, fixed cells held at `value`. start: the first guess
    (same shape; the old ramp). The grid's border counts as fixed (callers pad their window). Returns the field."""
    u = np.where(fixed, value, start).astype(np.float64)
    free = ~fixed
    free[0, :] = free[-1, :] = free[:, 0] = free[:, -1] = False
    ii, jj = np.indices(u.shape)
    red = free & ((ii + jj) % 2 == 0)
    black = free & ((ii + jj) % 2 == 1)
    for _ in range(sweeps):
        delta = 0.0
        for m in (red, black):
            nb = np.zeros_like(u)
            nb[1:-1, 1:-1] = 0.25 * (u[:-2, 1:-1] + u[2:, 1:-1] + u[1:-1, :-2] + u[1:-1, 2:])
            step = OMEGA * (nb - u)
            delta = max(delta, float(np.abs(step[m]).max()) if m.any() else 0.0)
            u[m] += step[m]
        if delta < tol:
            break
    return u


def spoke_energy(field, cx, cy, sp, r0, r1, nphi=360):
    """Diagnostics: the RMS of a field's angular variation (minus its ring mean) between radii r0..r1 (m) round
    (cx, cy) in grid cells of sp m -- what reads as radial spokes."""
    ang = np.linspace(0, 2 * np.pi, nphi, endpoint=False)
    out = []
    for r in np.linspace(r0, r1, 6):
        x = cx + r / sp * np.cos(ang); y = cy + r / sp * np.sin(ang)
        x0 = np.clip(x.astype(int), 0, field.shape[1] - 2); y0 = np.clip(y.astype(int), 0, field.shape[0] - 2)
        tx = x - x0; ty = y - y0
        v = (field[y0, x0] * (1 - tx) + field[y0, x0 + 1] * tx) * (1 - ty) + (field[y0 + 1, x0] * (1 - tx) + field[y0 + 1, x0 + 1] * tx) * ty
        out.append(float(np.sqrt(np.mean((v - v.mean()) ** 2))))
    return out
