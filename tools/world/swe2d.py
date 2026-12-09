"""A 2D shallow-water solver for the sloped rivers (R-133 step 4; the user 2026-11-29: "D", water from real water physics).

The depth-averaged shallow-water equations on a uniform square grid, run to a steady state:

  dh/dt  + d(hu)/dx + d(hv)/dy = sources
  d(hu)/dt + d(hu^2 + g h^2 / 2)/dx + d(huv)/dy = -g h dz/dx - friction
  d(hv)/dt + d(huv)/dx + d(hv^2 + g h^2 / 2)/dy = -g h dz/dy - friction

Scheme (textbook, first order, explicit finite volume):
- HLL fluxes (Harten, Lax, van Leer) at every cell face;
- the hydrostatic reconstruction of Audusse et al. (2004) for the bed: well balanced (a lake at rest stays at rest to round-off)
  and depth-positive, so wet / dry fronts and banks need no special case;
- Manning friction, semi-implicit (it never reverses the flow);
- the time step from the CFL condition (0.45).
Cells off the corridor are walls: no flux through a wall face, and the wall's pressure g h^2 / 2 on the cell (a reflecting wall).

Boundaries are sources and sinks inside the grid, so the solver itself has no edge cases:
- inflow: a set of cells gets Q m^3/s of water, with momentum along a given direction at the given speed;
- outflow: a sponge of cells whose water level is relaxed to a given stage (the water downstream), the removed volume counted.

Pure numpy, no game, no files; tests in tools/world/tests/test_swe2d.py (lake at rest, the dam break against Ritter's
solution, uniform flow against Manning's normal depth, mass conservation). water_bake.py drives it on the ribbon corridors."""
import math

import numpy as np

G = 9.81
WALL_Z = 1.0e4           # m: a wall cell's bed
H_DRY = 1.0e-4           # m: under this a cell is dry (no velocity)
CFL = 0.45
H_EPS = 0.02             # m: under this depth velocities are desingularised (Kurganov-Petrova)
V_CAP = 8.0              # m/s: no river water is faster (a 3 m free fall lands at 7.7 m/s)



class Grid:
    """State on an (ny, nx) grid of cells dx m square; row = y, column = x; cell (i, j) centre at origin + ((j + .5) dx, (i + .5) dx).
    z: bed (m), active: bool mask (False = wall), h / hu / hv the state (full arrays: set them before run / step, read them after).
    n: Manning's n (scalar or per cell).
    Inside, the solver works on the active cells only (a river corridor is ~10 % of its bounding box): the cells as a flat list,
    the faces between two active cells as index pairs, and each cell's wall faces (an inactive neighbour or the grid's edge) as a
    pressure term. Scatter-adds are np.bincount."""

    def __init__(self, z, dx, active=None, n=0.035, origin=(0.0, 0.0)):
        z = np.asarray(z, np.float64)
        self.ny, self.nx = z.shape
        self.dx = float(dx)
        self.origin = (float(origin[0]), float(origin[1]))
        self.active = np.ones(z.shape, bool) if active is None else np.asarray(active, bool).copy()
        self.z = np.where(self.active, z, WALL_Z)
        self.h = np.zeros(z.shape)
        self.hu = np.zeros(z.shape)
        self.hv = np.zeros(z.shape)
        self.n = np.broadcast_to(np.asarray(n, np.float64), z.shape).copy()
        self.t = 0.0
        self.steps = 0
        self.src_cells = None        # (compact idx, Q, ux, uy): inflow
        self.sink_cells = None       # (compact idx, stage, tau): outflow sponge
        self.q_in_vol = 0.0          # m^3 added by the inflow
        self.q_out_vol = 0.0         # m^3 removed by the sponge (net)
        self.last_dt = 0.0
        self.last_rate = np.inf      # m/s: max |d eta / dt| over the interior wet cells at the last step
        self._topology()

    def _topology(self):
        act = self.active
        self._idx = np.flatnonzero(act)
        pos = np.full(act.size, -1, np.int64)
        pos[self._idx] = np.arange(len(self._idx))
        pos = pos.reshape(act.shape)
        self._n_c = len(self._idx)
        both = act[:, :-1] & act[:, 1:]
        self._xL, self._xR = pos[:, :-1][both], pos[:, 1:][both]
        both = act[:-1, :] & act[1:, :]
        self._yL, self._yR = pos[:-1, :][both], pos[1:, :][both]
        pad = np.pad(act, 1, constant_values=False)
        wl = ~pad[1:-1, :-2]
        wr = ~pad[1:-1, 2:]
        wd = ~pad[:-2, 1:-1]
        wu = ~pad[2:, 1:-1]
        # (a wall on a cell's low side pushes it +, on its high side -)
        self._cx = (wl.astype(np.int8) - wr.astype(np.int8))[act].astype(np.float64)
        self._cy = (wd.astype(np.int8) - wu.astype(np.int8))[act].astype(np.float64)
        self._zc = self.z.reshape(-1)[self._idx]
        self._interior = np.ones(self._n_c, bool)
        self._walls = (wl[act], wr[act], wd[act], wu[act])   # per compact cell: a wall on its -x, +x, -y, +y side
        self._open = None                                     # open outlet faces: (cells, axis 0 x / 1 y, side -1 / +1)

    def _compact(self, full_idx):
        pos = np.full(self.active.size, -1, np.int64)
        pos[self._idx] = np.arange(self._n_c)
        return pos[full_idx]

    # ---------------------------------------------------------------------------------------------------- set up
    def set_level(self, eta):
        """Water to the level eta (scalar or per cell) where the bed is under it; at rest."""
        self.h = np.where(self.active, np.maximum(0.0, np.asarray(eta, np.float64) - self.z), 0.0)
        self.hu = np.zeros(self.h.shape)
        self.hv = np.zeros(self.h.shape)

    def inflow(self, mask, Q, direction, speed):
        """Q m^3/s spread over the cells in mask, entering along direction (unit 2-vector) at speed m/s."""
        idx = np.flatnonzero(np.asarray(mask, bool) & self.active)
        if not len(idx):
            raise ValueError('inflow: no active cells')
        d = np.asarray(direction, np.float64)
        d = d / max(1e-12, float(np.hypot(*d)))
        self.src_cells = (self._compact(idx), float(Q), float(d[0] * speed), float(d[1] * speed))
        self._mark_interior()

    def outflow(self, mask, stage, tau=0.5):
        """The cells in mask relaxed to the water level stage (m) with time constant tau (s)."""
        idx = np.flatnonzero(np.asarray(mask, bool) & self.active)
        if not len(idx):
            raise ValueError('outflow: no active cells')
        c = self._compact(idx)
        self.sink_cells = (c, float(stage), float(tau), np.maximum(0.0, float(stage) - self._zc[c]))
        self._mark_interior()

    def open_outlet(self, mask, direction, cos_min=0.3):
        """The wall faces of the cells in mask that face `direction` (a unit 2-vector, cos over cos_min) become an open
        outlet: water moving out through them leaves with its own momentum (the physical flux of the cell's own state, a
        zero-gradient boundary); water moving in sees a wall. Without it, a sponge against a wall drains the river like a free
        overfall and draws it down into a critical drop (the vc11 bake, 2026-11-29: 1.1 m at reach 0's tail)."""
        c = self._compact(np.flatnonzero(np.asarray(mask, bool) & self.active))
        d = np.asarray(direction, float)
        d = d / max(1e-12, float(np.hypot(*d)))
        cells, axes, sides = [], [], []
        for w, axis, side, nrm in ((self._walls[0], 0, -1, (-1.0, 0.0)), (self._walls[1], 0, 1, (1.0, 0.0)),
                                   (self._walls[2], 1, -1, (0.0, -1.0)), (self._walls[3], 1, 1, (0.0, 1.0))):
            if nrm[0] * d[0] + nrm[1] * d[1] <= cos_min:
                continue
            sel = c[w[c]]
            cells.append(sel)
            axes.append(np.full(len(sel), axis))
            sides.append(np.full(len(sel), side))
        if cells and sum(len(x) for x in cells):
            self._open = (np.concatenate(cells), np.concatenate(axes), np.concatenate(sides).astype(float))
        return 0 if self._open is None else len(self._open[0])

    def _mark_interior(self):
        self._interior = np.ones(self._n_c, bool)
        for s in (self.src_cells, self.sink_cells):
            if s is not None:
                self._interior[s[0]] = False

    @property
    def eta(self):
        return np.where(self.active, self.h + self.z, np.nan)

    def velocity(self):
        wet = self.h > H_DRY
        with np.errstate(divide='ignore', invalid='ignore'):
            u = np.where(wet, self.hu / np.where(wet, self.h, 1.0), 0.0)
            v = np.where(wet, self.hv / np.where(wet, self.h, 1.0), 0.0)
        return u, v

    def volume(self):
        return float(self.h[self.active].sum() * self.dx * self.dx)

    # ---------------------------------------------------------------------------------------------------- stepping
    def _gather(self):
        i = self._idx
        return (self.h.reshape(-1)[i].copy(), self.hu.reshape(-1)[i].copy(), self.hv.reshape(-1)[i].copy())

    def _scatter(self, h, hu, hv):
        for full, c in ((self.h, h), (self.hu, hu), (self.hv, hv)):
            f = np.zeros(self.active.size)
            f[self._idx] = c
            full[...] = f.reshape(self.active.shape)

    def step(self, dt_max=None):
        st = self._gather()
        st, dt = self._step(st, dt_max)
        self._scatter(*st)
        return dt

    def _step(self, st, dt_max=None):
        h, hu, hv = st
        z, dx, nc = self._zc, self.dx, self._n_c
        # velocities, desingularised in thin water (Kurganov and Petrova 2007: u = 2 h hu / (h^2 + max(h^2, eps^2))) and capped at
        # V_CAP: a film a millimetre deep at a wet edge must not carry tens of m/s and drag the time step down (the vc11 bake,
        # 2026-11-29: reach 0 ran at dt 0.013 s). The momentum is made to agree, so what moves is what the fluxes carry.
        wet = h > H_DRY
        den = h * h + np.maximum(h * h, H_EPS * H_EPS)
        u = np.where(wet, 2.0 * h * hu / den, 0.0)
        v = np.where(wet, 2.0 * h * hv / den, 0.0)
        sp = np.hypot(u, v)
        over = sp > V_CAP
        if over.any():
            f = V_CAP / sp[over]
            u[over] *= f
            v[over] *= f
        hu = h * u
        hv = h * v
        smax = float(np.max(np.maximum(np.abs(u), np.abs(v)) + np.sqrt(G * h))) if nc else 0.0
        dt = CFL * dx / max(smax, 1e-6)
        if dt_max is not None:
            dt = min(dt, dt_max)
        eta = h + z
        p = 0.5 * G * h * h
        dh = np.zeros(nc)
        dhu = self._cx * p
        dhv = self._cy * p
        for L, R, axis in ((self._xL, self._xR, 1), (self._yL, self._yR, 0)):
            if not len(L):
                continue
            zf = np.maximum(z[L], z[R])
            hl = np.maximum(0.0, eta[L] - zf)
            hr = np.maximum(0.0, eta[R] - zf)
            if axis == 1:
                f0, f1, f2 = hll(hl, u[L], v[L], hr, u[R], v[R])
            else:
                f0, f1, f2 = hll(hl, v[L], u[L], hr, v[R], u[R])
            # left cell loses the face flux, right cell gains it; each side adds its own correction g/2 (h_i^2 - h*^2) (at rest
            # over a step both sides then feel g/2 h_i^2 from every face: balanced)
            pl = p[L] - 0.5 * G * hl * hl
            pr = p[R] - 0.5 * G * hr * hr
            fn, ft = (dhu, dhv) if axis == 1 else (dhv, dhu)
            dh -= np.bincount(L, f0, nc)
            dh += np.bincount(R, f0, nc)
            fn -= np.bincount(L, f1 + pl, nc)
            fn += np.bincount(R, f1 + pr, nc)
            ft -= np.bincount(L, f2, nc)
            ft += np.bincount(R, f2, nc)
        out_rate = 0.0
        if self._open is not None:
            # the open faces: the wall's pressure is already in dhu / dhv (part of the outgoing physical flux); the advective
            # part leaves when the water moves out
            oc, ax, sd = self._open
            un = np.where(ax == 0, u[oc], v[oc]) * sd
            go = np.maximum(un, 0.0) * h[oc]                 # outward mass flux per unit face (m^2/s)
            np.subtract.at(dh, oc, go)
            np.subtract.at(dhu, oc, go * u[oc])
            np.subtract.at(dhv, oc, go * v[oc])
            out_rate = float(go.sum()) * dx
        k = dt / dx
        h_new = np.maximum(h + k * dh, 0.0)
        hu_new = hu + k * dhu
        hv_new = hv + k * dhv
        dry = h_new <= H_DRY
        hu_new[dry] = 0.0
        hv_new[dry] = 0.0
        # Manning friction, semi-implicit: hu /= 1 + dt g n^2 |u| / h^(4/3)
        hw = np.where(dry, 1.0, h_new)
        spd = np.hypot(hu_new, hv_new) / hw
        nn = self.n.reshape(-1)[self._idx]
        fr = 1.0 + dt * G * nn * nn * spd / hw ** (4.0 / 3.0)
        hu_new /= fr
        hv_new /= fr
        if self.src_cells is not None:
            idx, Q, ux, uy = self.src_cells
            add = Q * dt / (len(idx) * dx * dx)
            h_new[idx] += add
            hu_new[idx] += add * ux
            hv_new[idx] += add * uy
            self.q_in_vol += Q * dt
        if self.sink_cells is not None:
            idx, stage, tau, target = self.sink_cells
            a = min(1.0, dt / tau)
            old = h_new[idx]
            new = old + (target - old) * a
            scale = np.where(old > H_DRY, new / np.where(old > H_DRY, old, 1.0), 0.0)
            h_new[idx] = new
            hu_new[idx] *= scale
            hv_new[idx] *= scale
            self.q_out_vol += float((old - new).sum()) * dx * dx
        wet_i = self._interior & ((h_new > 1e-3) | (h > 1e-3))
        self.last_rate = float(np.max(np.abs(h_new - h)[wet_i]) / dt) if wet_i.any() else 0.0
        self.q_out_vol += out_rate * dt
        self.t += dt
        self.steps += 1
        self.last_dt = dt
        return (h_new, hu_new, hv_new), dt

    def run(self, t_end=None, steps=None, steady=None, check_every=200, min_time=0.0, wall_max=None, log=None):
        """Steps until t_end (s), or `steps` steps, or (steady=rate m/s) until the interior's max |d eta / dt| has stayed under
        rate over `check_every` steps after min_time, or wall_max s of wall clock. -> dict(t, steps, rate, converged)."""
        import time
        conv = False
        below = 0
        clock = time.time()
        st = self._gather()
        while True:
            if t_end is not None and self.t >= t_end:
                break
            if steps is not None and self.steps >= steps:
                break
            if wall_max is not None and time.time() - clock > wall_max:
                break
            st, dt = self._step(st, None if t_end is None else max(1e-9, t_end - self.t))
            if steady is not None and self.t >= min_time:
                below = below + 1 if self.last_rate < steady else 0
                if below >= check_every:
                    conv = True
                    break
            if log and self.steps % 2000 == 0:
                log(f'swe2d: t {self.t:.0f} s, {self.steps} steps, dt {dt:.3f} s, rate {self.last_rate * 1000:.2f} mm/s')
        self._scatter(*st)
        return dict(t=self.t, steps=self.steps, rate=self.last_rate, converged=conv, wall=time.time() - clock)

    def average(self, window, wall_max=None):
        """Runs `window` s more and returns the time-averaged state: a hydraulic jump below a fall oscillates for as long as
        the river runs, so a settled river is judged on its mean, not on its last step. -> dict of full arrays: h, hu, hv
        (means over the window), eta1 / eta2 (the mean level over each half), eta_std (the level's standard deviation), the
        interior mask, and window / wall (s)."""
        import time
        clock = time.time()
        st = self._gather()
        nc = self._n_c
        acc = [np.zeros(nc) for _ in range(3)]
        half = [np.zeros(nc), np.zeros(nc)]
        wt = [0.0, 0.0]
        sq = np.zeros(nc)
        t0 = self.t
        while self.t - t0 < window:
            if wall_max is not None and time.time() - clock > wall_max:
                break
            st, dt = self._step(st)
            h, hu, hv = st
            k = 0 if self.t - t0 < 0.5 * window else 1
            eta = h + self._zc
            acc[0] += h * dt
            acc[1] += hu * dt
            acc[2] += hv * dt
            half[k] += eta * dt
            sq += eta * eta * dt
            wt[k] += dt
        self._scatter(*st)
        T = max(wt[0] + wt[1], 1e-12)
        mean_eta = (half[0] + half[1]) / T
        std = np.sqrt(np.maximum(sq / T - mean_eta ** 2, 0.0))
        full = self._full
        return dict(h=full(acc[0] / T), hu=full(acc[1] / T), hv=full(acc[2] / T),
                    eta1=full(half[0] / max(wt[0], 1e-12), np.nan), eta2=full(half[1] / max(wt[1], 1e-12), np.nan),
                    eta_std=full(std), interior=full(self._interior.astype(float)) > 0.5, window=T, half=0.5 * T,
                    wall=time.time() - clock)

    def _full(self, c, fill=0.0):
        f = np.full(self.active.size, fill)
        f[self._idx] = c
        return f.reshape(self.active.shape)


def hll(hl, ul, vl, hr, ur, vr):
    """HLL flux of the shallow-water equations across a face, normal velocity u, tangential v (Toro, ch. 10; Einfeldt's wave
    speeds with the dry-bed limits). -> (mass, normal momentum, tangential momentum) per unit face length."""
    cl, cr = np.sqrt(G * hl), np.sqrt(G * hr)
    sl = np.minimum(ul - cl, ur - cr)
    sr = np.maximum(ul + cl, ur + cr)
    # dry sides: the wave speeds of a dry front
    sl = np.where(hl <= H_DRY, ur - 2.0 * cr, sl)
    sr = np.where(hr <= H_DRY, ul + 2.0 * cl, sr)
    qL, qR = hl * ul, hr * ur
    FL0, FR0 = qL, qR
    FL1, FR1 = qL * ul + 0.5 * G * hl * hl, qR * ur + 0.5 * G * hr * hr
    FL2, FR2 = qL * vl, qR * vr
    UL2, UR2 = hl * vl, hr * vr
    den = sr - sl
    both_dry = (hl <= H_DRY) & (hr <= H_DRY)
    den = np.where(np.abs(den) < 1e-12, 1e-12, den)

    def mix(FL, FR, UL, UR):
        mid = (sr * FL - sl * FR + sl * sr * (UR - UL)) / den
        out = np.where(sl >= 0.0, FL, np.where(sr <= 0.0, FR, mid))
        return np.where(both_dry, 0.0, out)
    f0 = mix(FL0, FR0, hl, hr)
    f1 = mix(FL1, FR1, qL, qR)
    # the tangential momentum rides the mass flux, upwinded (a contact: HLL alone smears it)
    f2 = np.where(f0 >= 0.0, f0 * vl, f0 * vr)
    f2 = np.where(both_dry, 0.0, f2)
    del FL2, FR2, UL2, UR2
    return f0, f1, f2


def ritter(x, t, h0, x0=0.0):
    """Ritter's dam break on a dry flat bed: depth at x (m) t s after a dam at x0 holding h0 m (to its left) vanished."""
    c0 = math.sqrt(G * h0)
    xi = (np.asarray(x, np.float64) - x0) / max(t, 1e-12)
    return np.where(xi <= -c0, h0, np.where(xi >= 2 * c0, 0.0, (2 * c0 - xi) ** 2 / (9 * G)))
