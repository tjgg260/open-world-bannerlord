"""The 2D water bake on the ribbon corridors (R-133 step 4; the user 2026-11-29: "D", water from real water physics).

Player moment: "I stop on the bridge below Sargot. The current runs smooth and slow in the pool, quickens and wrinkles through the
narrows, breaks white over the weir, and the stones at the waterline are dark and wet."

Per ribbon reach (water_ribbons_<scene>.tsv, the sections as drawn):
  1. the corridor: every cell (DX m) inside the ribbon's quads, plus an apron upstream of its head and past its tail;
  2. the bed: the built coarse heights (terrain.bin, carved) at each cell;
  3. swe2d (the 2D shallow-water solver) to a steady state: the reach's discharge Q enters over the apron at its head along
     its first section's direction, the tail is held at the last section's level (the water it runs into);
  4. per cell: depth, velocity, Froude number, strain rate, a white-water mask (Froude over 0.8, strain over STRAIN0, carried
     downstream as a fading trail), eddies (flow against the reach), and wet banks (dry ground within RUNUP of the water's
     level and WET_REACH of its edge: dark wet stones at the waterline);
  5. per ribbon vertex (5 across a section, as drawn): the flow in the ribbon's own texture frame (u downstream, v across from
     the left bank), its speed, the foam, packed into the vertex colour our river shader reads (step 5), and the depth and
     the 2D level for the gates.

Q: from water_hydraulics_<scene>.tsv (the builder's --river-hydraulics, step 3) where it lists the reach's line, else
hydraulics' Hack law on the reach's own length (logged: a window's reach loses its upstream catchment).

The rules on the bake's own output (the inspector's W13-W18, WATER_PHYSICS.md):
  W13 steady and conserved: converged (max |d eta / dt| under 1 mm/s), each section's discharge within 2 % of Q.
  W14 plausible speed: section mean speeds 0.1-4 m/s; no cell over 4 m/s.
  W15 runs downhill: 95 % of the channel's moving water flows downstream (cos over 0.5), eddies allowed in pools.
  W16 foam where physics says: every fall's foot white; no foam on calm water away from a source.
  W17 no spills: the water stays inside the ribbon (no wet cell on the corridor's wall standing over its bed).
  W18 wet banks: only where the water reaches (within RUNUP over it and WET_REACH of its edge).

    python -I tools/world/water_bake.py <module dir> <scene> [--out dir] [--reach N] [--dx 2] [--hydraulics tsv]
writes water_flow_<scene>.tsv (per section: the 5 vertex colours and the numbers), water_bake_<scene>_gates.txt and
water_bake_<scene>.npz (the rasters, for the previewer); exit 1 if a gate fails. Off unless run: the builder never calls it
on its own, and WaterRibbons only reads water_flow_ with water_ribbons_flow=1."""
import argparse
import math
import os
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import swe2d  # noqa: E402
import hydraulics as hy  # noqa: E402

DX = 2.0                 # m: the bake's cell
APRON = 8.0              # m: the inflow apron above a reach's head and the sponge past its tail
STEADY = 1.0e-4          # m/s: the settling run stops early when max |d eta / dt| stays under this
T_MIN, T_SETTLE = 600.0, 2400.0   # s: simulated time to settle, at least / at most (then the averaging window)
T_AVG = 1200.0           # s: the averaging window the bake's numbers come from (W13 judges its two halves)
FALL_MIN = 1.0           # m: a planned fall this high gets a plunge pool across its whole wetted width
JUMP_LEN = 6.0           # x the pool's depth: a hydraulic jump's length (hydraulics.JUMP_LEN)
POOL_MIN = 8.0           # m: a plunge pool at least this long
WALL_MAX = 900.0         # s: a reach's wall-clock cap
FR0, FR1 = 0.8, 1.5      # Froude: white water from FR0, full at FR1 (hydraulics.FOAM_FR0 / FR1)
STRAIN0, STRAIN1 = 0.6, 1.5   # 1/s: strain rate of white water around stones and narrows
TRAIL_M = 24.0           # m: foam fades over this far downstream of its source
PLUNGE0, PLUNGE1 = 0.3, 1.0   # m: a bed drop under the flow white from PLUNGE0, full at PLUNGE1 (a weir's plunge pool)
PLUNGE_LOOK, PLUNGE_LOOK0, PLUNGE_LOOK1 = 8.0, 0.8, 1.5   # m: and over PLUNGE_LOOK m up the flow (a carved fall), 10 -> 19 %
INFLOW_V = 2.0           # m/s: the inflow's own speed at most (a jet off the apron otherwise: 23-39 m/s at vc11's heads)
N_STEEP_A, N_STEEP_B, N_MAX = 0.32, 0.38, 0.10   # Jarrett (1984): n = 0.32 S^0.38 R^-0.16 on steep beds (R ~ 1 m here)
WET_H = 0.02             # m: a cell this deep is wet
RECARVE_TOL = 0.05       # m: the re-carve loop's aim: the 2D level within this of the drawn W, and no water on the ribbon's edge
RECARVE_STEP = 1.0       # m: the most a vertex is lowered in one pass
RECARVE_MAX = 3.0        # m: the most a vertex is lowered in all
CREST_KEEP = 0.5         # m: a fall's crest is never re-carved under the water below it + this
GUARD_RESPONSE = 0.2     # a pair's lowering stays only if its need fell by at least this x its mean lowering (the guard)
GUARD_Q = 0.02           # ... and the undo stands only if the worst section discharge misses Q by at most this more than before
RECARVE_RELAX = 1.5      # x the excess lowered per pass (the level answers a deeper bed at ~0.65 to 1: the synthetic throat, 2026-11-29)
RUNUP, WET_REACH = 0.15, 3.0   # m: wet banks: ground within RUNUP over the water's level, within WET_REACH of its edge
ACROSS = 5
# the gates
W13_RATE, W13_Q, W13_Q_FAIL = 1.0e-3, 0.02, 0.10
W14_LO, W14_HI = 0.1, 4.0
W14_FALL_MARGIN = 1.0    # m/s: over the free-fall bound sqrt(v_top^2 + 2 g drop) on a fall's face and pool
W15_SHARE, W15_COS = 0.95, 0.5
W16_FALL_FOAM = 0.5
W17_H = 0.05
W18_ABOVE = 1.0
REGIME_A = 4.5           # m / (m3/s)^0.5: bankfull width = REGIME_A sqrt(Q) (Leopold and Maddock; 4-5 for gravel rivers)
SHALLOW = 0.4            # m: the study's risk 2: km of channel whose 2D centre depth is under this


# ------------------------------------------------------------------------------------------------------------ geometry

def reaches(secs):
    out = {}
    for s in secs:
        out.setdefault(s['reach'], []).append(s)
    return out


def is_cap(a, b):
    """Two neighbouring sections of a reach where the outer one is an end cap: water_slopes draws the ribbon on past its last
    (or before its first) carved point to where the ground stands over the water, at the same level and the same line point.
    The cap closes the river on its bank, so it is not channel (vc11, 2026-11-30: every reach has one at each end; reach 0's
    tail cap lies 32 m out over ground rising from 3 m under the water to its level)."""
    return a['k'] == b['k'] and a['line'] == b['line'] and not a['fall'] and not b['fall'] and abs(a['W'] - b['W']) < 1e-3


def core(S):
    """A reach's sections without its end caps -> (sections, i0: the first one's place in the reach). The bake models the
    carved channel: its inflow apron and its outflow sponge lie over the caps."""
    i0, i1 = 0, len(S)
    if len(S) >= 4 and is_cap(S[0], S[1]):
        i0 = 1
    if len(S) - i0 >= 4 and is_cap(S[-1], S[-2]):
        i1 = len(S) - 1
    return S[i0:i1], i0


def section_frames(S):
    """Per section: centre c, left l, right r (2-vectors), the downstream tangent t and the across unit a (left -> right)."""
    c = np.array([[s['x'], s['y']] for s in S], float)
    l = np.array([[s['lx'], s['ly']] for s in S], float)
    r = np.array([[s['rx'], s['ry']] for s in S], float)
    t = np.zeros_like(c)
    if len(c) > 1:
        t[1:-1] = c[2:] - c[:-2]
        t[0] = c[1] - c[0]
        t[-1] = c[-1] - c[-2]
    else:
        t[:] = (1.0, 0.0)
    t /= np.maximum(1e-9, np.hypot(t[:, 0], t[:, 1]))[:, None]
    a = r - l
    a /= np.maximum(1e-9, np.hypot(a[:, 0], a[:, 1]))[:, None]
    return c, l, r, t, a


def _in_tri(px, py, a, b, c):
    d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
    if abs(d) < 1e-12:
        return np.zeros(px.shape, bool)
    w0 = ((b[1] - c[1]) * (px - c[0]) + (c[0] - b[0]) * (py - c[1])) / d
    w1 = ((c[1] - a[1]) * (px - c[0]) + (a[0] - c[0]) * (py - c[1])) / d
    return (w0 >= -1e-9) & (w1 >= -1e-9) & (w0 + w1 <= 1 + 1e-9)


def corridor(S, dx=DX, apron=APRON):
    """The reach's grid: origin, shape, the active mask (inside its quads, the head apron and the tail sponge), each cell's
    quad index (the section pair it lies between; -1 apron, len(S) - 1 sponge) and the apron / sponge masks."""
    c, l, r, t, a = section_frames(S)
    L0, R0 = l[0] - t[0] * apron, r[0] - t[0] * apron
    L1, R1 = l[-1] + t[-1] * apron, r[-1] + t[-1] * apron
    pts = np.vstack([l, r, [L0, R0, L1, R1]])
    x0, y0 = np.floor(pts.min(0) / dx) * dx - dx
    x1, y1 = np.ceil(pts.max(0) / dx) * dx + dx
    nx, ny = int(round((x1 - x0) / dx)), int(round((y1 - y0) / dx))
    X = x0 + (np.arange(nx) + 0.5) * dx
    Y = y0 + (np.arange(ny) + 0.5) * dx
    quad = np.full((ny, nx), -2, np.int32)

    def paint(p0, p1, p2, p3, val):
        q = np.array([p0, p1, p2, p3])
        j0 = max(0, int((q[:, 0].min() - x0) / dx) - 1)
        j1 = min(nx, int((q[:, 0].max() - x0) / dx) + 2)
        i0 = max(0, int((q[:, 1].min() - y0) / dx) - 1)
        i1 = min(ny, int((q[:, 1].max() - y0) / dx) + 2)
        if j1 <= j0 or i1 <= i0:
            return
        PX, PY = np.meshgrid(X[j0:j1], Y[i0:i1])
        inside = _in_tri(PX, PY, p0, p1, p2) | _in_tri(PX, PY, p0, p2, p3)
        sub = quad[i0:i1, j0:j1]
        sub[inside & (sub == -2)] = val
    for k in range(len(S) - 1):
        paint(l[k], r[k], r[k + 1], l[k + 1], k)
    paint(L0, R0, r[0], l[0], -1)
    paint(l[-1], r[-1], R1, L1, len(S) - 1)
    active = quad > -2
    return dict(origin=(float(x0), float(y0)), shape=(ny, nx), X=X, Y=Y, quad=quad, active=active,
                apron=quad == -1, sponge=quad == len(S) - 1, c=c, l=l, r=r, t=t, a=a)


def bilinear(F, origin, dx, x, y, centred=True):
    """F (rows = y) sampled at (x, y); centred: F's samples are cell centres (origin + (j + .5) dx)."""
    off = 0.5 if centred else 0.0
    fx = np.clip((np.asarray(x, float) - origin[0]) / dx - off, 0, F.shape[1] - 1.001)
    fy = np.clip((np.asarray(y, float) - origin[1]) / dx - off, 0, F.shape[0] - 1.001)
    j0 = fx.astype(np.int64)
    i0 = fy.astype(np.int64)
    tx, ty = fx - j0, fy - i0
    return (F[i0, j0] * (1 - tx) + F[i0, j0 + 1] * tx) * (1 - ty) + (F[i0 + 1, j0] * (1 - tx) + F[i0 + 1, j0 + 1] * tx) * ty


# ------------------------------------------------------------------------------------------------------------ the bake

def drawn_width(S, bed_at, step=0.5):
    """Per section: the width (m) of the drawn water, the length of its line where the bed lies under its level W (a fall's
    top section is left out: nan)."""
    out = np.full(len(S), np.nan)
    for k, s in enumerate(S):
        if s['fall']:
            continue
        L = math.hypot(s['rx'] - s['lx'], s['ry'] - s['ly'])
        n = max(4, int(L / step))
        f = (np.arange(n) + 0.5) / n
        z = bed_at(s['lx'] + (s['rx'] - s['lx']) * f, s['ly'] + (s['ry'] - s['ly']) * f)
        out[k] = float((z < s['W'] - 0.05).sum()) * L / n
    return out


def roughness(z, active, dx):
    """Manning's n per cell: hydraulics.MANNING_N on gentle beds, Jarrett's steep-stream law n = 0.32 S^0.38 on steep ones
    (S the bed slope over 5 cells; R taken as 1 m), capped at N_MAX. They meet at S ~ 0.3 %: a cobble and boulder bed at 2-3 %
    runs at 2-3 m/s, not the 4-7 m/s a smooth channel's n gives (the vc11 bake, 2026-11-29)."""
    zz = np.where(active, z, np.nan)
    pad = 2
    zp = np.pad(zz, pad, mode='edge')
    sx = (zp[pad:-pad, 2 * pad:] - zp[pad:-pad, :-2 * pad]) / (2 * pad * dx)
    sy = (zp[2 * pad:, pad:-pad] - zp[:-2 * pad, pad:-pad]) / (2 * pad * dx)
    S = np.nan_to_num(np.hypot(sx, sy), nan=0.0)
    return np.clip(N_STEEP_A * np.maximum(S, 1e-6) ** N_STEEP_B, hy.MANNING_N, N_MAX)


def reach_discharge(S, hyd, mode='width', bed_at=None, log=print):
    """Q m^3/s for a reach.
    width (the default): the channel as drawn sets it. Hydraulic geometry (Leopold and Maddock 1953) gives a river's bankfull
      width as about REGIME_A Q^0.5, so Q = (w / REGIME_A)^2 on the reach's median drawn width: the water then fills the carved
      channel to about the planner's depth, and the drawn river and the simulated one agree (W10).
    catchment: the hydraulics tsv's largest Q on the reach's line (it never falls downstream), else the Hack law on the reach's
      own length. On the valley this gives 0.01-0.07 m3/s (the mapped network is short), a few cm of water over a 40 m bed."""
    if mode == 'width':
        if bed_at is None:
            raise ValueError('width mode needs the bed')
        w = drawn_width(S, bed_at)
        w = w[np.isfinite(w) & (w > 1.0)]
        if len(w):
            return float((np.median(w) / REGIME_A) ** 2), f'bankfull for {np.median(w):.0f} m drawn'
        mode = 'catchment'
    if hyd:
        line = S[0]['line']
        ks = {s['k'] for s in S}
        qs = [q for (ln, k), q in hyd.items() if ln == line and k in ks]
        if qs:
            return float(max(qs)), 'hydraulics'
    c = np.array([[s['x'], s['y']] for s in S], float)
    L = float(np.hypot(*np.diff(c, axis=0).T).sum()) if len(c) > 1 else 0.0
    Q = float(hy.discharge(hy.hack_area(L / 1000.0 + hy.HEAD_KM)))
    return Q, 'hack on the reach'


def bake_reach(S, bed_at, Q, dx=DX, log=print, t_settle=T_SETTLE, t_avg=T_AVG, wall_max=WALL_MAX, init_eta=None, t_min=T_MIN):
    """One reach: the corridor, the solver settled (to t_settle, or earlier if strictly steady), then t_avg s averaged; the
    rasters and the per-vertex samples are of the time-averaged flow (a jump under a fall oscillates as long as the river
    runs: the baked flow is its mean). bed_at(X, Y) -> heights; init_eta: a previous pass's mean level (a warm start).
    -> dict(grid, cor, ras, vert, run, avg, Q)."""
    cor = corridor(S, dx)
    PX, PY = np.meshgrid(cor['X'], cor['Y'])
    z = bed_at(PX, PY).astype(np.float64)
    act = cor['active']
    # The tail sponge lies past the ribbon's last section, on ground the builder never carved: there its bed stood at the drawn
    # level (vc11 reach 0, 2026-11-29: +0.05 m, a narrow low gap), a sill that backed the whole 1.4 km tail pool up ~1.7 m, which
    # no re-carve could move (the sponge is not the river's). The model's boundary carries the last quad's cross-section on
    # instead (banks and all, so it widens nothing): each sponge cell no higher than the last quad's lowest bed at its offset
    # across the channel.
    tail_ = cor['sponge'] & act
    last_ = (cor['quad'] == len(S) - 2) & act
    if tail_.any() and last_.any():
        tx_, ty_ = cor['t'][-1]
        cx_, cy_ = cor['c'][-1]
        off = (PX - cx_) * -ty_ + (PY - cy_) * tx_               # the lateral offset from the last section's centre
        bins = np.round(off / dx).astype(np.int64)
        lo = int(bins[last_].min())
        prof = np.full(int(bins[last_].max()) - lo + 1, np.inf)
        np.minimum.at(prof, bins[last_] - lo, z[last_])
        k_ = np.clip(bins[tail_] - lo, 0, len(prof) - 1)
        z[tail_] = np.minimum(z[tail_], prof[k_])
    g = swe2d.Grid(z, dx, act, n=roughness(z, act, dx), origin=cor['origin'])
    W = np.array([s['W'] for s in S], float)
    # the start: each cell at its quad's planner level (the pools full), the apron at the head's, the sponge at the tail's
    q = np.clip(cor['quad'], 0, len(S) - 1)
    eta0 = np.where(cor['quad'] < 0, W[0], W[q])
    if init_eta is not None and init_eta.shape == eta0.shape:
        eta0 = np.where(np.isfinite(init_eta), init_eta, eta0)
    g.set_level(eta0)
    # the inflow: Q over the apron along the head's direction, at the speed of the head's water
    wet0 = act & (g.h > WET_H)
    w_head = max(dx, float((cor['apron'] & wet0).sum()) * dx * dx / APRON)
    d_head = float(np.median(g.h[cor['apron'] & wet0])) if (cor['apron'] & wet0).any() else 0.5
    g.inflow(cor['apron'], Q, cor['t'][0], min(INFLOW_V, Q / max(0.05, w_head * d_head)))
    g.outflow(cor['sponge'], float(W[-1]))
    res = g.run(t_end=t_settle, steady=STEADY, check_every=300, min_time=t_min, wall_max=wall_max)
    avg = g.average(t_avg, wall_max=max(60.0, wall_max - res['wall']))
    # (the analysis reads the mean state; the solver's own last state is not used again)
    g.h, g.hu, g.hv = avg['h'], avg['hu'], avg['hv']
    wetm = act & (avg['h'] > WET_H) & avg['interior']
    drift = np.abs(avg['eta2'] - avg['eta1']) / max(avg['half'], 1e-9)
    drift = np.where(wetm, drift, 0.0)
    run = dict(t=g.t, steps=g.steps, rate=g.last_rate, converged=res['converged'], wall=res['wall'] + avg['wall'], cells=int(act.sum()),
               grid=int(act.size), q_in=g.q_in_vol / max(g.t, 1e-9), window=avg['window'],
               drift_max=float(drift.max()) if wetm.any() else 0.0, drift_p99=float(np.percentile(drift[wetm], 99)) if wetm.any() else 0.0,
               osc_p99=float(np.percentile(avg['eta_std'][wetm], 99)) if wetm.any() else 0.0,
               osc_max=float(avg['eta_std'][wetm].max()) if wetm.any() else 0.0)
    ras = rasters(g, cor, S)
    verts = vertices(S, g, cor, ras)
    return dict(grid=g, cor=cor, ras=ras, vert=verts, run=run, Q=Q, avg=avg)


def arclength(c):
    return np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(c, axis=0).T))]) if len(c) > 1 else np.zeros(len(c))


def fall_zones(S, g, cor):
    """The planned falls of FALL_MIN or more: per fall, its face quad and its plunge pool (the quads from the foot down to
    JUMP_LEN x the pool's mean depth, at least POOL_MIN). The falling sheet spans the channel, so the pool is the whole wetted
    width. -> list of dict(k, drop, mask (face + pool cells), pool (pool cells), v_top, bound)."""
    out = []
    sarc = arclength(cor['c'])
    u, v = g.velocity()
    spd = np.hypot(u, v)
    quad = cor['quad']
    for k in range(len(S) - 1):
        if not S[k]['fall']:
            continue
        drop = S[k]['W'] - S[k + 1]['W']
        if drop < FALL_MIN:
            continue
        foot = (quad == k + 1) & (g.h > WET_H)
        d = float(np.median(g.h[foot])) if foot.any() else 1.0
        L = max(POOL_MIN, JUMP_LEN * d)
        pool = np.zeros(quad.shape, bool)
        q = k + 1
        while q < len(S) and sarc[q] - sarc[k + 1] < L:
            pool |= quad == q
            q += 1
        top = (quad == max(0, k - 1)) & (g.h > WET_H)
        v_top = float(np.median(spd[top])) if top.any() else 0.0
        out.append(dict(k=k, drop=drop, mask=(quad == k) | pool, pool=pool, v_top=v_top,
                        bound=math.sqrt(v_top * v_top + 2.0 * swe2d.G * drop) + W14_FALL_MARGIN))
    return out


def rasters(g, cor, S=None):
    """Depth, velocity, Froude, strain, white water (with its downstream trail), eddies and wet banks on the reach's cells."""
    dx = g.dx
    h = g.h
    u, v = g.velocity()
    wet = g.active & (h > WET_H)
    spd = np.hypot(u, v)
    Fr = np.where(wet, spd / np.sqrt(swe2d.G * np.maximum(h, 1e-6)), 0.0)
    dudy, dudx = np.gradient(u, dx)
    dvdy, dvdx = np.gradient(v, dx)
    strain = np.sqrt(dudx ** 2 + dvdy ** 2 + 0.5 * (dudy + dvdx) ** 2)
    vort = dvdx - dudy
    # (a wet cell beside a dry one has a one-sided gradient against zero speed: the bank's own shear, not white water)
    inner = wet.copy()
    inner[1:, :] &= wet[:-1, :]
    inner[:-1, :] &= wet[1:, :]
    inner[:, 1:] &= wet[:, :-1]
    inner[:, :-1] &= wet[:, 1:]
    src = np.maximum(np.clip((Fr - FR0) / (FR1 - FR0), 0, 1), np.where(inner, np.clip((strain - STRAIN0) / (STRAIN1 - STRAIN0), 0, 1), 0.0))
    with np.errstate(divide='ignore', invalid='ignore'):
        ux = np.where(spd > 0.02, u / spd, 0.0)
        uy = np.where(spd > 0.02, v / spd, 0.0)
    PX, PY = np.meshgrid(cor['X'], cor['Y'])
    bx, by = PX - ux * dx, PY - uy * dx
    # the plunge: the shallow-water equations carry no falling sheet, so a fall's drop passes from one cell to the next and its
    # energy is lost in the step without a fast cell to show it. Water arriving over a bed drop of more than PLUNGE0 (from the
    # cell one step up its own flow) is white: the plunge pool under a weir.
    zc = np.where(g.active, g.z, np.nan)
    zf = np.where(np.isfinite(zc), zc, np.nanmax(zc) if np.isfinite(zc).any() else 0.0)
    actf = g.active.astype(float)
    up_ok = bilinear(actf, cor['origin'], dx, bx, by) > 0.999
    drop = np.where(up_ok, bilinear(zf, cor['origin'], dx, bx, by) - zf, 0.0)
    plunge = np.clip((drop - PLUNGE0) / (PLUNGE1 - PLUNGE0), 0, 1)
    # (a carved fall spreads its drop over a few cells: the bed PLUNGE_LOOK m up the flow, against a steeper bar)
    lx, ly = PX - ux * PLUNGE_LOOK, PY - uy * PLUNGE_LOOK
    up_ok = bilinear(actf, cor['origin'], dx, lx, ly) > 0.999
    drop = np.where(up_ok, bilinear(zf, cor['origin'], dx, lx, ly) - zf, 0.0)
    plunge = np.maximum(plunge, np.clip((drop - PLUNGE_LOOK0) / (PLUNGE_LOOK1 - PLUNGE_LOOK0), 0, 1))
    src = np.where(wet, np.maximum(src, np.where(spd > 0.05, plunge, 0.0)), 0.0)
    # the plunge pools under the planned falls: white across the whole wetted width (the sheet lands across the channel)
    falls = fall_zones(S, g, cor) if S is not None else []
    fallzone = np.zeros(h.shape, bool)
    vbound = np.full(h.shape, W14_HI)
    for f in falls:
        src = np.where(wet & f['mask'], 1.0, src)
        fallzone |= f['mask']
        vbound = np.where(f['mask'], np.maximum(vbound, f['bound']), vbound)
    foam = src.copy()
    # the trail: semi-Lagrangian steps of one cell along the flow, fading to nothing over TRAIL_M
    steps = int(math.ceil(TRAIL_M / dx))
    fade = 1.0 - 1.0 / steps
    for _ in range(steps):
        up = bilinear(foam, cor['origin'], dx, bx, by)
        foam = np.where(wet, np.maximum(src, np.maximum(foam, up * fade)), 0.0)
    # eddies: moving water against its reach's direction
    q = np.clip(cor['quad'], 0, len(cor['t']) - 1)
    tx, ty = cor['t'][q, 0], cor['t'][q, 1]
    cosd = np.where(spd > 0.05, (u * tx + v * ty) / np.maximum(spd, 1e-9), 1.0)
    eddy = wet & (spd > 0.05) & (cosd < 0.0)
    # wet banks: dry cells whose ground is within RUNUP of the nearest water's level, within WET_REACH of it
    eta = np.where(wet, h + g.z, -np.inf)
    near = eta.copy()
    r = max(1, int(round(WET_REACH / dx)))
    for _ in range(r):
        n2 = near.copy()
        n2[1:, :] = np.maximum(n2[1:, :], near[:-1, :])
        n2[:-1, :] = np.maximum(n2[:-1, :], near[1:, :])
        n2[:, 1:] = np.maximum(n2[:, 1:], near[:, :-1])
        n2[:, :-1] = np.maximum(n2[:, :-1], near[:, 1:])
        near = n2
    wetbank = g.active & ~wet & np.isfinite(near) & (g.z <= near + RUNUP)
    return dict(h=h, u=u, v=v, spd=spd, Fr=Fr, strain=strain, vort=vort, src=src, foam=foam, wet=wet, eddy=eddy, cosd=cosd,
                wetbank=wetbank, near=near, eta=np.where(wet, h + g.z, np.nan), falls=falls, fallzone=fallzone, vbound=vbound)


def encode_colour(along, across, speed, foam):
    """The vertex colour our river shader reads (0xAARRGGBB, as Mesh.AddFaceCorner takes it): r = 0.5 + 0.5 along, g = 0.5 - 0.5
    across (the shader keeps native's flow decode: x negated, y not, so the pattern moves with the water both ways), b the
    strength (WaterRibbons' speed-to-strength law, faded to nothing in still water), a the white water."""
    n = math.hypot(along, across)
    if n > 1e-6:
        along, across = along / n, across / n
    else:
        along, across = 1.0, 0.0
    strength = min(1.0, max(0.0, 0.425 + 0.25 * speed)) * min(1.0, speed / 0.1)
    to8 = lambda f: int(round(255 * min(1.0, max(0.0, f))))
    return (to8(foam) << 24) | (to8(0.5 + 0.5 * along) << 16) | (to8(0.5 - 0.5 * across) << 8) | to8(strength)


def decode_colour(c):
    a, r, g_, b = (c >> 24) & 255, (c >> 16) & 255, (c >> 8) & 255, c & 255
    return dict(along=(r / 255.0 - 0.5) * 2, across=-(g_ / 255.0 - 0.5) * 2, strength=b / 255.0, foam=a / 255.0)


def vertices(S, g, cor, ras):
    """Per section, per vertex (left to right, at 0, .25, .5, .75, 1 of the way): the 2D numbers there."""
    c, l, r, t, a = cor['c'], cor['l'], cor['r'], cor['t'], cor['a']
    o, dx = cor['origin'], g.dx
    out = []
    for k in range(len(S)):
        row = []
        for m in range(ACROSS):
            f = m / (ACROSS - 1)
            x, y = l[k] + (r[k] - l[k]) * f
            h = float(bilinear(ras['h'], o, dx, x, y))
            u = float(bilinear(ras['u'], o, dx, x, y))
            v = float(bilinear(ras['v'], o, dx, x, y))
            foam = float(bilinear(ras['foam'], o, dx, x, y))
            Fr = float(bilinear(ras['Fr'], o, dx, x, y))
            eta = float(bilinear(np.where(ras['wet'], ras['h'] + g.z, g.z), o, dx, x, y))
            spd = math.hypot(u, v)
            along = u * t[k, 0] + v * t[k, 1]
            across = u * a[k, 0] + v * a[k, 1]
            wet = h > WET_H
            row.append(dict(h=h, spd=spd if wet else 0.0, along=along, across=across, foam=foam if wet else 0.0, Fr=Fr, eta=eta,
                            wet=wet, colour=encode_colour(along, across, spd if wet else 0.0, foam if wet else 0.0)))
        out.append(row)
    return out


def section_discharge(g, cor, k, n=None):
    """Discharge (m^3/s) through section k's line, left to right, sampled every half cell: integral of (hu, hv) . t."""
    l, r, t = cor['l'][k], cor['r'][k], cor['t'][k]
    L = float(np.hypot(*(r - l)))
    n = n or max(4, int(L / (0.5 * g.dx)))
    f = (np.arange(n) + 0.5) / n
    xs, ys = l[0] + (r[0] - l[0]) * f, l[1] + (r[1] - l[1]) * f
    hu = bilinear(g.hu, cor['origin'], g.dx, xs, ys)
    hv = bilinear(g.hv, cor['origin'], g.dx, xs, ys)
    # (the flux through a line: (hu, hv) . its normal; the section's normal is its across unit turned to point downstream)
    a = (r - l) / max(L, 1e-9)
    nrm = np.array([a[1], -a[0]])
    if nrm @ t < 0:
        nrm = -nrm
    return float(((hu * nrm[0] + hv * nrm[1]) * (L / n)).sum())


# ------------------------------------------------------------------------------------------------------------ the gates

class Result:
    """The inspector's Result shape (tools/world/inspector/rules.py on claude/r-132-world-inspector): findings with a severity,
    an object, a place, the text and an id; coverage counts."""

    def __init__(self, rule, title):
        self.rule, self.title = rule, title
        self.findings = []
        self.cov = dict(eligible=0, judged=0, exempt=0, unjudged=0)
        self.notes = []

    def add(self, sev, obj, place, text, key=None):
        self.findings.append(dict(rule=self.rule, sev=sev, obj=obj, place=place, text=text, id=f'{self.rule}:{key or obj}'))

    @property
    def fails(self):
        return [f for f in self.findings if f['sev'] == 'fail']

    def line(self):
        n_f = len(self.fails)
        return (f'{self.rule} {self.title}: {"FAIL" if n_f else "PASS"}, {len(self.findings)} findings ({n_f} fail), '
                f'{self.cov["judged"]} judged' + (('; ' + '; '.join(self.notes)) if self.notes else ''))


def gates(baked):
    """W13-W18 over the baked reaches ({reach: bake_reach's dict} with the sections under 'S'). -> [Result]."""
    R = {k: Result(k, t) for k, t in (('W13', 'steady and conserved'), ('W14', 'plausible speed'), ('W15', 'runs downhill'),
                                      ('W16', 'foam where physics says'), ('W17', 'no spills'), ('W18', 'wet banks'))}
    for rid, b in sorted(baked.items()):
        S, g, cor, ras, run, Q = b['S'], b['grid'], b['cor'], b['ras'], b['run'], b['Q']
        place = lambda k: f"({S[k]['x']:.0f},{S[k]['y']:.0f})"
        # W13
        r = R['W13']
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        # (steady on the mean: the mean level over the window's second half against its first, per wet cell, under 1 mm/s; a
        # jump under a fall oscillates about a fixed mean, which is steady flow, and its oscillation is reported, not failed)
        if run['drift_max'] > W13_RATE:
            r.add('fail', f'reach {rid}', place(0), f"not steady on the mean: the {run['window']:.0f} s window's halves differ by up to "
                  f"{run['drift_max'] * 1000:.2f} mm/s (p99 {run['drift_p99'] * 1000:.3f})", key=f'steady/{rid}')
        r.notes.append(f"reach {rid}: mean drift max {run['drift_max'] * 1000:.3f} mm/s, oscillation p99 {run['osc_p99'] * 100:.1f} cm "
                       f"(max {run['osc_max'] * 100:.1f} cm)")
        worst = 0.0
        for k in range(1, len(S) - 1):
            if S[k]['fall'] or S[k - 1]['fall']:
                continue      # (a line on a fall's face cuts the step: bilinear fluxes there are not the discharge)
            qk = section_discharge(g, cor, k)
            e = abs(qk - Q) / max(Q, 1e-9)
            worst = max(worst, e)
            if e > W13_Q:
                r.add('fail' if e > W13_Q_FAIL else 'finding', f'reach {rid} section {S[k]["k"]}', place(k),
                      f'discharge {qk:.3f} m3/s, {e * 100:.0f} % off Q {Q:.3f}', key=f'q/{rid}/{S[k]["k"]}')
        r.notes.append(f'reach {rid}: Q {Q:.3f} m3/s, worst section {worst * 100:.1f} % off')
        # W14
        r = R['W14']
        in_fall = set()
        for f in ras['falls']:
            q = f['k']
            in_fall.update({q, q + 1})
            for qq in range(q + 1, len(S)):
                if not (f['pool'] & (cor['quad'] == qq)).any():
                    break
                in_fall.add(qq + 1)
        for k, row in enumerate(b['vert']):
            r.cov['eligible'] += 1
            sp = [p['spd'] for p in row if p['wet']]
            if not sp:
                continue
            r.cov['judged'] += 1
            m = float(np.mean(sp))
            if m > W14_HI and k in in_fall:
                continue      # (on a fall's face or in its pool: judged against the free fall below)
            if m < W14_LO or m > W14_HI:
                r.add('finding', f'reach {rid} section {S[k]["k"]}', place(k), f'mean speed {m:.2f} m/s (plausible {W14_LO}-{W14_HI})',
                      key=f'speed/{rid}/{S[k]["k"]}')
        # (off the falls: over 4 m/s fails; on a fall's face and in its pool the water may be as fast as a free fall of its drop
        # from the speed above it, sqrt(v_top^2 + 2 g drop), plus W14_FALL_MARGIN -- a 5.5 m fall lands at 10.4 m/s, and the
        # solver caps every speed at swe2d.V_CAP)
        fast = int((ras['wet'] & ~ras['fallzone'] & (ras['spd'] > W14_HI)).sum())
        if fast:
            r.add('fail', f'reach {rid}', place(0), f'{fast} cells off the falls over {W14_HI} m/s', key=f'fast/{rid}')
        over = ras['wet'] & ras['fallzone'] & (ras['spd'] > ras['vbound'])
        if over.any():
            r.add('fail', f'reach {rid}', place(0), f'{int(over.sum())} cells on a fall over its free-fall speed', key=f'freefall/{rid}')
        nf = int((ras['wet'] & ras['fallzone'] & (ras['spd'] > W14_HI)).sum())
        if nf:
            r.notes.append(f"reach {rid}: {nf} fall cells over {W14_HI} m/s, all within their free-fall bound "
                           f"({', '.join(f'{f_["drop"]:.1f} m: {f_["bound"]:.1f}' for f_ in ras['falls'])} m/s)")
        # W15
        r = R['W15']
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        moving = ras['wet'] & (ras['spd'] > 0.05) & ~cor['apron'] & ~cor['sponge']
        if moving.any():
            share = float((ras['cosd'][moving] > W15_COS).mean())
            eddy = float(ras['eddy'][moving].mean())
            r.notes.append(f'reach {rid}: {share * 100:.1f} % downstream, {eddy * 100:.1f} % eddies')
            if share < W15_SHARE:
                r.add('fail', f'reach {rid}', place(0), f'only {share * 100:.1f} % of the moving water runs downstream', key=f'down/{rid}')
        # W16
        r = R['W16']
        for k, s in enumerate(S[:-1]):
            if not s['fall']:
                continue
            drop = s['W'] - S[k + 1]['W']
            if drop < 1.0:
                continue
            r.cov['eligible'] += 1
            r.cov['judged'] += 1
            # (the foot section stands on the step's last cells; the jump below it is its next section: a vertex is white if
            # either is)
            nxt = b['vert'][min(k + 2, len(S) - 1)]
            white = sum(1 for p, q in zip(b['vert'][k + 1], nxt) if (p['wet'] or q['wet']) and max(p['foam'], q['foam']) >= W16_FALL_FOAM)
            wet = sum(1 for p, q in zip(b['vert'][k + 1], nxt) if p['wet'] or q['wet'])
            if wet and white < wet:
                r.add('fail', f'reach {rid} fall {s["k"]}', place(k + 1), f'a {drop:.1f} m fall with {white} of {wet} wet foot vertices white',
                      key=f'fall/{rid}/{s["k"]}')
        calm = ras['wet'] & (ras['foam'] > 0.5) & (ras['Fr'] < 0.3) & (ras['strain'] < 0.2)
        # (a trail is foam carried from a source; calm white water further than TRAIL_M from any source is a defect)
        far = calm & ~_near(ras['src'] > 0.2, int(math.ceil(TRAIL_M / g.dx)))
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        if far.any():
            r.add('fail', f'reach {rid}', place(0), f'{int(far.sum())} calm cells white with no source within {TRAIL_M:.0f} m', key=f'calm/{rid}')
        r.notes.append(f'reach {rid}: white water {float((ras["foam"][ras["wet"]] > 0.5).mean()) * 100:.1f} % of the wet area')
        # W17: water against the corridor's wall (an active wet cell beside a wall cell, standing over its bed): it would run on
        r = R['W17']
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        wall = ~g.active
        edge = np.zeros_like(wall)
        edge[1:, :] |= wall[:-1, :]
        edge[:-1, :] |= wall[1:, :]
        edge[:, 1:] |= wall[:, :-1]
        edge[:, :-1] |= wall[:, 1:]
        edge[0, :] = edge[-1, :] = True
        edge[:, 0] = edge[:, -1] = True
        spill = g.active & edge & (g.h > W17_H) & ~cor['apron'] & ~cor['sponge']
        if spill.any():
            ii, jj = np.nonzero(spill)
            x, y = cor['X'][jj[0]], cor['Y'][ii[0]]
            r.add('finding', f'reach {rid}', f'({x:.0f},{y:.0f})', f'{int(spill.sum())} cells of water against the ribbon\'s edge '
                  f'(deepest {float(g.h[spill].max()):.2f} m): the bank is missing there', key=f'spill/{rid}')
        # W18
        r = R['W18']
        r.cov['eligible'] += 1
        r.cov['judged'] += 1
        bad = ras['wetbank'] & (g.z > ras['near'] + W18_ABOVE)
        if bad.any():
            r.add('fail', f'reach {rid}', place(0), f'{int(bad.sum())} wet-bank cells over {W18_ABOVE} m above the water', key=f'bank/{rid}')
        r.notes.append(f'reach {rid}: {float(ras["wetbank"].sum()) * g.dx * g.dx:.0f} m2 of wet bank')
    return list(R.values())


def _near(mask, r):
    out = mask.copy()
    for _ in range(r):
        o = out.copy()
        o[1:, :] |= out[:-1, :]
        o[:-1, :] |= out[1:, :]
        o[:, 1:] |= out[:, :-1]
        o[:, :-1] |= out[:, 1:]
        out = o
    return out



# ------------------------------------------------------------------------------------------------------------ the re-carve loop

def section_excess(S, b):
    """Per section: the 2D mean level at the centre vertex over the drawn W (nan where the centre is dry)."""
    out = np.full(len(S), np.nan)
    for k, (s, row) in enumerate(zip(S, b['vert'])):
        p = row[ACROSS // 2]
        if p['wet']:
            out[k] = p['eta'] - s['W']
    return out


def spill_quads(b):
    """The quads whose cells press water on the ribbon's edge (W17's cells), with the depth there."""
    g, cor = b['grid'], b['cor']
    wall = ~g.active
    edge = np.zeros_like(wall)
    edge[1:, :] |= wall[:-1, :]
    edge[:-1, :] |= wall[1:, :]
    edge[:, 1:] |= wall[:, :-1]
    edge[:, :-1] |= wall[:, 1:]
    spill = g.active & edge & (g.h > W17_H) & ~cor['apron'] & ~cor['sponge']
    return {int(q): float(g.h[spill & (cor['quad'] == q)].max()) for q in np.unique(cor['quad'][spill]) if q >= 0}


def recarve_step(S, b, H, D, sp, tol=RECARVE_TOL):
    """One pass's bed change on the coarse height grid H (+ D so far): every channel vertex (its own height under the drawn W)
    of a section pair whose 2D level stands over W + tol, or which presses water on the ribbon's edge, is lowered by
    RECARVE_RELAX x that excess (at most RECARVE_STEP a pass, RECARVE_MAX in all). Deepening is the one change: the drawn level
    W stays, so W10 (drawn = played) is untouched; the bed under it gives the river the room its bankfull flow needs.
    -> (the step, an array like D, <= 0; the number of section pairs over tol; the worst excess)."""
    e = section_excess(S, b)
    sp_q = spill_quads(b)
    cor, g = b['cor'], b['grid']
    W = np.array([s['W'] for s in S], float)
    want = np.zeros(len(S))
    for k in range(len(S) - 1):
        ek = np.nanmax([e[k], e[k + 1]]) if np.isfinite([e[k], e[k + 1]]).any() else np.nan
        if S[k]['fall']:
            # (a fall's crest holds the pool above it: water over a weir stands ~1.5 critical depths over its crest, 1.1 m over
            # the drawn W at vc11's 106 m3/s -- the 2026-11-29 run lowered reach 0's bed 3 m and its pools stayed up. The crest
            # is lowered by the pool's excess, but never under the water below + CREST_KEEP: the fall stays a fall)
            ek = e[k] if np.isfinite(e[k]) else np.nan
        x = ek if np.isfinite(ek) and ek > tol else 0.0
        if k in sp_q:
            x = max(x, sp_q[k])
        want[k] = min(RECARVE_STEP, RECARVE_RELAX * x)
    over = int((want > 0).sum())
    worst = float(np.nanmax(np.where(np.isfinite(e), e, -np.inf))) if np.isfinite(e).any() else 0.0
    step = np.zeros_like(D)
    if not over:
        return step, 0, worst
    quad = cor['quad']
    sel = (quad >= 0) & (quad < len(S) - 1) & g.active
    qq = quad[sel]
    dz = want[qq]
    ii, jj = np.nonzero(sel)
    keep = dz > 0
    xs, ys, dz, qq = cor['X'][jj[keep]], cor['Y'][ii[keep]], dz[keep], qq[keep]
    vi = np.clip(np.rint(ys / sp).astype(np.int64), 0, H.shape[0] - 1)
    vj = np.clip(np.rint(xs / sp).astype(np.int64), 0, H.shape[1] - 1)
    np.maximum.at(step, (vi, vj), dz)
    # only channel vertices: the vertex's own (re-carved) height under its section pair's drawn level
    fall = np.array([bool(s_['fall']) for s_ in S] + [False])
    # a channel vertex: under its pair's lower drawn level -- or, on a fall's face, under the TOP's level (the crest)
    wq = np.where(fall[qq], W[qq], np.minimum(W[qq], W[np.minimum(qq + 1, len(S) - 1)]))
    wl = np.full(D.shape, -np.inf)
    np.maximum.at(wl, (vi, vj), wq)
    under = (H + D) < wl
    step = np.where(under, step, 0.0)
    # a crest vertex never goes under the water below it + CREST_KEEP
    # (the quad just above a fall's top is its crest too: a coarse vertex there spans the brink)
    floor = np.full(D.shape, -np.inf)
    n_s = len(S)
    for fq, foot in ((fall[qq], np.minimum(qq + 1, n_s - 1)), (fall[np.minimum(qq + 1, n_s)], np.minimum(qq + 2, n_s - 1))):
        if fq.any():
            np.maximum.at(floor, (vi[fq], vj[fq]), W[foot[fq]] + CREST_KEEP)
    step = np.minimum(step, np.maximum((H + D) - floor, 0.0))
    room = RECARVE_MAX + D            # (D <= 0: what is left of RECARVE_MAX)
    return -np.minimum(step, np.maximum(room, 0.0)), over, worst


def recarve_reach(S, H, sp, Q, dx=DX, passes=4, log=print, wall_max=WALL_MAX):
    """carve -> simulate -> re-carve (the study's loop): bake, lower the bed where the 2D water stands over its drawn level,
    bake again from the last mean level, until no section pair is over RECARVE_TOL and nothing presses on the ribbon's edge, or
    `passes` re-carves. H: the coarse heights (not changed). -> (D, the bed change on H's grid, <= 0; the last bake; history)."""
    import water_field as wf
    D = np.zeros(H.shape, np.float32)
    hist = []
    init = None
    b = None
    for it in range(passes + 1):
        Hd = H + D
        b = bake_reach(S, lambda X, Y: wf.bilinear_grid(Hd, sp, X, Y), Q, dx, init_eta=init, wall_max=wall_max,
                       t_min=T_MIN if it == 0 else 300.0, t_settle=T_SETTLE if it == 0 else 1200.0)
        step, over, worst = recarve_step(S, b, H, D, sp)
        n_sp = len(spill_quads(b))
        hist.append(dict(it=it, over=over, worst=worst, spill_quads=n_sp, lowered=int((D < 0).sum()), dmin=float(D.min())))
        log(f"water bake: re-carve pass {it}: {over} section pairs over {RECARVE_TOL * 100:.0f} cm or on the edge, worst +{max(worst, 0):.2f} m, "
            f"{n_sp} quads on the edge; {int((D < 0).sum())} vertices lowered so far (most {-float(D.min()):.2f} m)")
        if it == 0:
            need0 = pair_need(S, b)
        if not over or it == passes or not (step < 0).any():
            break
        D = D + step.astype(np.float32)
        init = np.where(np.isfinite(b['ras']['eta']), b['ras']['eta'], np.nan)
    # The guard (the relay, 2026-11-30): keep only the lowerings the water answered. A pair whose need (its level over the drawn
    # W, or its water on the ribbon's edge) fell by less than GUARD_RESPONSE x its mean lowering was not the cause: something
    # else holds that water up (vc11 reach 0: the tail pool taken 3 m deeper stood +1.13 -> +1.08 m). Its vertices go back,
    # unless a pair that did answer shares them, and the reach is baked once more on the bed that stays. Lowerings can answer
    # together what none answers alone (the synthetic throat: undone, its worst went +0.08 -> +0.20 m), so the undo is itself
    # proven: kept only if that bake's worst excess is no more than RECARVE_TOL over the loop's, and its worst section discharge
    # misses Q by no more than GUARD_Q over the loop's (vc11 reach 1, 2026-11-30: 31 vertices undone at +0.01 against +0.02 m,
    # but the water then left the drawn width above its last fall: 5.1 -> 10.0 % off Q, a W13 fail).
    if (D < 0).any():
        need1 = pair_need(S, b)
        verts = pair_vertices(S, b, H.shape, sp)
        keep = np.zeros(D.shape, bool)
        undo = np.zeros(D.shape, bool)
        n_undo = 0
        for k, (vi, vj) in verts.items():
            low = -D[vi, vj]
            if not (low > 0).any():
                continue
            lowered = float(low[low > 0].mean())
            answered = need0[k] - need1[k]
            if answered >= GUARD_RESPONSE * lowered:
                keep[vi, vj] = True
            else:
                undo[vi, vj] = True
                n_undo += 1
        undo &= ~keep & (D < 0)
        if undo.any():
            def worst_of(b_):
                e_ = section_excess(S, b_)
                return float(np.nanmax(np.where(np.isfinite(e_), e_, -np.inf))) if np.isfinite(e_).any() else 0.0
            def qmiss(b_):
                cor_, g_ = b_['cor'], b_['grid']
                m = 0.0
                for k in range(1, len(S) - 1):
                    if not (S[k]['fall'] or S[k - 1]['fall']):
                        m = max(m, abs(section_discharge(g_, cor_, k) - Q) / max(Q, 1e-9))
                return m
            w_loop, q_loop = worst_of(b), qmiss(b)
            D2 = np.where(undo, 0.0, D).astype(np.float32)
            Hd = H + D2
            init = np.where(np.isfinite(b['ras']['eta']), b['ras']['eta'], np.nan)
            b2 = bake_reach(S, lambda X, Y: wf.bilinear_grid(Hd, sp, X, Y), Q, dx, init_eta=init, wall_max=wall_max,
                            t_min=300.0, t_settle=1200.0)
            w2, q2 = worst_of(b2), qmiss(b2)
            ok = w2 <= w_loop + RECARVE_TOL and q2 <= q_loop + GUARD_Q
            if ok:
                D, b = D2, b2
            hist.append(dict(it='guard', over=n_undo if ok else 0, worst=w2 if ok else w_loop, spill_quads=len(spill_quads(b)),
                             lowered=int((D < 0).sum()), dmin=float(D.min())))
            log(f"water bake: re-carve guard: {n_undo} section pairs' lowering ({int(undo.sum())} vertices) did not move their level; "
                f"undone, the worst is +{max(w2, 0):.2f} m against the loop's +{max(w_loop, 0):.2f} m, the worst discharge "
                f"{q2 * 100:.1f} % off Q against {q_loop * 100:.1f} %: "
                + ("undone" if ok else "kept (they answered together)")
                + f"; {int((D < 0).sum())} vertices lowered (most {-float(D.min()):.2f} m)")
    return D, b, hist


def pair_need(S, b):
    """Per section pair: what the re-carve answers -- the higher of its two sections' 2D level over the drawn W and the
    depth its water presses on the ribbon's edge (0 where neither)."""
    e = section_excess(S, b)
    sp_q = spill_quads(b)
    out = np.zeros(len(S) - 1)
    for k in range(len(S) - 1):
        pair = [v for v in (e[k], e[k + 1]) if np.isfinite(v)]
        out[k] = max([0.0] + pair + [sp_q.get(k, 0.0)])
    return out


def pair_vertices(S, b, shape, sp):
    """Per section pair: the coarse grid vertices its cells map to (recarve_step's own mapping) -> {k: (vi, vj)}."""
    cor, g = b['cor'], b['grid']
    quad = cor['quad']
    sel = (quad >= 0) & (quad < len(S) - 1) & g.active
    ii, jj = np.nonzero(sel)
    qq = quad[sel]
    vi = np.clip(np.rint(cor['Y'][ii] / sp).astype(np.int64), 0, shape[0] - 1)
    vj = np.clip(np.rint(cor['X'][jj] / sp).astype(np.int64), 0, shape[1] - 1)
    out = {}
    for k in np.unique(qq):
        m = qq == k
        out[int(k)] = (vi[m], vj[m])
    return out


RECARVE_HEADER = ('# water_recarve v1 (R-133, water_bake.py --recarve): bed lowerings on the coarse height grid, for the builder\'s '
                  '--river-recarve (applied after the carve and the bank rule, never on locked vertices).\n')


def write_recarve(path, D, sp):
    ii, jj = np.nonzero(D < 0)
    with open(path, 'w', newline='\n', encoding='utf-8') as fh:
        fh.write(RECARVE_HEADER + f'# grid {D.shape[0]} {D.shape[1]} {sp:.6f}\n# i\tj\tx\ty\tdz m\n')
        for i, j in zip(ii, jj):
            fh.write(f'{i}\t{j}\t{j * sp:.2f}\t{i * sp:.2f}\t{float(D[i, j]):.3f}\n')
    return len(ii)


def read_recarve(path):
    """-> (shape, sp, [(i, j, dz)])."""
    shape, sp, rows = None, None, []
    for line in _lines(path):
        if line.startswith('# grid '):
            f = line.split()
            shape, sp = (int(f[2]), int(f[3])), float(f[4])
        elif line and not line.startswith('#'):
            f = line.split('\t')
            rows.append((int(f[0]), int(f[1]), float(f[4])))
    return shape, sp, rows


def apply_recarve(H, sp, path, lock=None, log=print):
    """The builder's --river-recarve: the file's lowerings applied to H in place (only lowerings; a locked vertex is left).
    The file must be for this grid (its shape and spacing), or nothing is applied. -> vertices lowered."""
    shape, fsp, rows = read_recarve(path)
    if shape != tuple(H.shape) or fsp is None or abs(fsp - sp) > 1e-3:
        log(f'river recarve: {path} is for a {shape} grid at {fsp} m, this build is {tuple(H.shape)} at {sp:.4f} m: NOT applied')
        return 0
    n = held = 0
    for i, j, dz in rows:
        if dz >= 0:
            continue
        if lock is not None and lock[i, j]:
            held += 1
            continue
        H[i, j] += dz
        n += 1
    log(f'river recarve: {n} vertices lowered from {os.path.basename(path)}' + (f', {held} locked left' if held else ''))
    return n

def numbers(baked):
    """The bake's numbers for the log and the design doc: per reach and overall."""
    lines = []
    shallow_m = total_m = 0.0
    for rid, b in sorted(baked.items()):
        S, run = b['S'], b['run']
        c = b['cor']['c']
        seg = np.hypot(*np.diff(c, axis=0).T) if len(c) > 1 else np.zeros(0)
        mid = np.array([row[ACROSS // 2]['h'] for row in b['vert']])
        Wd = np.array([row[ACROSS // 2]['eta'] - s['W'] for row, s in zip(b['vert'], S)])
        sh = float(seg[(mid[:-1] < SHALLOW)].sum()) if len(seg) else 0.0
        shallow_m += sh
        total_m += float(seg.sum())
        spd = np.array([row[ACROSS // 2]['spd'] for row in b['vert']])
        lines.append(f"reach {rid} (line {S[0]['line']}): {len(S)} sections, {float(seg.sum()):.0f} m, Q {b['Q']:.3f} m3/s ({b.get('q_from', '')}); "
                     f"{run['cells']} wet-able cells of {run['grid']}, {run['steps']} steps, {run['t']:.0f} s simulated in {run['wall']:.1f} s, "
                     f"{run['window']:.0f} s averaged: mean drift max {run['drift_max'] * 1000:.3f} mm/s, oscillation p99 {run['osc_p99'] * 100:.1f} cm; centre depth p10/50/90 "
                     f"{np.percentile(mid, 10):.2f}/{np.percentile(mid, 50):.2f}/{np.percentile(mid, 90):.2f} m, centre speed p10/50/90 "
                     f"{np.percentile(spd, 10):.2f}/{np.percentile(spd, 50):.2f}/{np.percentile(spd, 90):.2f} m/s; 2D level minus drawn W "
                     f"p10/50/90 {np.percentile(Wd, 10):+.2f}/{np.percentile(Wd, 50):+.2f}/{np.percentile(Wd, 90):+.2f} m; {sh:.0f} m under {SHALLOW} m deep")
    lines.append(f'all reaches: {total_m / 1000:.2f} km, {shallow_m / 1000:.2f} km with the centre under {SHALLOW} m deep (the study\'s risk 2)')
    return lines


# ------------------------------------------------------------------------------------------------------------ files

FLOW_HEADER = ('# water_flow v2 (R-133 step 4, water_bake.py): the 2D bake per ribbon section, scene metres; join to water_ribbons_ by '
               '(reach, i): i is the section\'s place in its reach in the ribbon file, 0 at the head (v1 joined by the line point k, '
               'which a fall\'s face and foot and an end cap share with their neighbours). The end caps (the ribbon closing on its '
               'bank) have no row.\n# reach\ti\tc0..c4: vertex colours 0xAARRGGBB left to right (r along, g across, b strength, a foam; '
               'water_bake.encode_colour)\tspeed0..4 m/s\tfoam0..4\tdepth0..4 m\n')


def write_flow(path, baked):
    with open(path, 'w', newline='\n', encoding='utf-8') as fh:
        fh.write(FLOW_HEADER)
        for rid, b in sorted(baked.items()):
            for i, (s, row) in enumerate(zip(b['S'], b['vert'])):
                f = [str(rid), str(b.get('i0', 0) + i)] + [f"{p['colour']:08X}" for p in row] + [f"{p['spd']:.3f}" for p in row] + \
                    [f"{p['foam']:.2f}" for p in row] + [f"{p['h']:.3f}" for p in row]
                fh.write('\t'.join(f) + '\n')


def _lines(path):
    with open(path, encoding='utf-8') as fh:
        return fh.read().split('\n')


def read_flow(path):
    """-> {(reach, i): row}; a v1 file (joined by k) raises: rebake it."""
    out = {}
    for line in _lines(path):
        if line.startswith('# water_flow v1'):
            raise ValueError(f'{path}: water_flow v1 joins by the line point k, which sections share: rebake (water_bake.py)')
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip('\n').split('\t')
        out[(int(f[0]), int(f[1]))] = dict(colours=[int(v, 16) for v in f[2:7]], speed=[float(v) for v in f[7:12]],
                                           foam=[float(v) for v in f[12:17]], depth=[float(v) for v in f[17:22]])
    return out


def read_hydraulics(path):
    """water_hydraulics_<scene>.tsv -> {(line, k): Q}."""
    out = {}
    if not path or not os.path.exists(path):
        return out
    for line in _lines(path):
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip('\n').split('\t')
        out[(int(f[0]), int(f[1]))] = float(f[6])
    return out


def load_heights(M, scene):
    """The built world's coarse heights (terrain.bin's vertex grid, carved), as water_field.main reads them. -> (H, sp)."""
    import ground_stats as gs
    w = gs.read_world(M, scene)
    size = w['nx'] * w['node_size']
    sp = w['node_size'] / 128.0
    nv = int(round(size / sp)) + 1
    H = np.zeros((nv, nv), np.float32)
    CH = 513
    for i0 in range(0, nv, CH - 1):
        for j0 in range(0, nv, CH - 1):
            ni, nj = min(CH, nv - i0), min(CH, nv - j0)
            m = max(ni, nj)
            h, _ = gs.world_window(M, w, w['cx0'] + j0 * sp - sp / 2, w['cy0'] + i0 * sp - sp / 2, m * sp, m)
            H[i0:i0 + ni, j0:j0 + nj] = h[:ni, :nj]
    return H, sp


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--out', default=None, help='where the files go (default: the module)')
    ap.add_argument('--ribbons', default=None, help='the ribbon file (default: the module\'s water_ribbons_<scene>.tsv)')
    ap.add_argument('--hydraulics', default=None, help='water_hydraulics_<scene>.tsv (default: the module\'s, if present)')
    ap.add_argument('--reach', type=int, action='append', default=None, help='only this reach (repeatable)')
    ap.add_argument('--dx', type=float, default=DX)
    ap.add_argument('--q-from', choices=('width', 'catchment'), default='width', help="each reach's discharge: from its drawn width "
                    "(bankfull hydraulic geometry, the default) or from its catchment (the hydraulics tsv, else Hack's law)")
    ap.add_argument('--recarve', type=int, default=0, metavar='N', help='carve -> simulate -> re-carve: up to N passes lowering the bed '
                    'where the 2D water stands over its drawn level or on the ribbon edge; writes water_recarve_<scene>.tsv for the '
                    'builder --river-recarve, and the flow of the re-carved bed (0 = off)')
    ap.add_argument('--q-scale', type=float, default=1.0, help='every reach\'s Q times this (a tuning check: Q_SPEC is one knob)')
    a = ap.parse_args()
    import water_slopes
    import water_field as wf
    M = a.module
    rp = a.ribbons or os.path.join(M, f'water_ribbons_{a.scene}.tsv')
    secs = water_slopes.read(rp)
    hp = a.hydraulics or os.path.join(M, f'water_hydraulics_{a.scene}.tsv')
    hyd = read_hydraulics(hp)
    t0 = time.time()
    H, sp = load_heights(M, a.scene)
    print(f'water bake: {len(secs)} sections from {rp}; heights {H.shape} at {sp:.2f} m in {time.time() - t0:.1f} s; '
          f'Q from {"the hydraulics " + hp if hyd else "the Hack law on each reach (no water_hydraulics_ file)"}')
    bed_at = lambda X, Y: wf.bilinear_grid(H, sp, X, Y)
    baked = {}
    Dall = np.zeros(H.shape, np.float32)
    import tracemalloc
    tracemalloc.start()
    for rid, S in sorted(reaches(secs).items()):
        if a.reach and rid not in a.reach:
            continue
        S, i0 = core(S)
        if len(S) < 3:
            continue
        Q, how = reach_discharge(S, hyd, a.q_from, bed_at)
        Q *= a.q_scale
        if a.recarve:
            D, b, hist = recarve_reach(S, H, sp, Q, a.dx, passes=a.recarve)
            Dall = np.minimum(Dall, D)
            b['recarve'] = hist
        else:
            b = bake_reach(S, bed_at, Q, a.dx)
        b['S'], b['q_from'], b['i0'] = S, how, i0
        baked[rid] = b
        print('water bake: ' + numbers({rid: b})[0], flush=True)
    peak = tracemalloc.get_traced_memory()[1] / 2 ** 20
    tracemalloc.stop()
    res = gates(baked)
    out = a.out or M
    os.makedirs(out, exist_ok=True)
    write_flow(os.path.join(out, f'water_flow_{a.scene}.tsv'), baked)
    if a.recarve:
        nr = write_recarve(os.path.join(out, f'water_recarve_{a.scene}.tsv'), Dall, sp)
        print(f'water bake: re-carve: {nr} vertices lowered (most {-float(Dall.min()):.2f} m) -> water_recarve_{a.scene}.tsv')
    np.savez_compressed(os.path.join(out, f'water_bake_{a.scene}.npz'), **{
        f'r{rid}_{k}': v for rid, b in baked.items() for k, v in (
            ('origin', np.array(b['cor']['origin'])), ('dx', np.array(b['grid'].dx)), ('h', b['ras']['h'].astype(np.float32)),
            ('u', b['ras']['u'].astype(np.float32)), ('v', b['ras']['v'].astype(np.float32)), ('foam', b['ras']['foam'].astype(np.float16)),
            ('wetbank', b['ras']['wetbank']), ('bed', b['grid'].z.astype(np.float32)))})
    lines = numbers(baked) + [f'time {time.time() - t0:.0f} s, numpy peak {peak:.0f} MB'] + [r.line() for r in res]
    for r in res:
        lines += [f"  {f['sev']} {f['obj']} {f['place']}: {f['text']}" for f in r.findings[:40]]
    with open(os.path.join(out, f'water_bake_{a.scene}_gates.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines) + '\n')
    for l_ in lines[len(baked):]:
        print('water bake: ' + l_)
    ok = not any(r.fails for r in res)
    print(f'water bake: gates {"PASS" if ok else "FAIL"}')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
