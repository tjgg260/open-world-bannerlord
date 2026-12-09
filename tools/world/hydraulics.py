"""1D open-channel hydraulics for the sloped rivers (R-133 step 3; the user 2026-11-29: "D", water from real water physics).

Given, per centreline point of a river line (downstream order): the water surface W from water_slopes' staircase, the wetted
width, the bend radius and the discharge Q, this computes what a river engineer's 1D model says the water does there:

  depth d     Manning's normal depth in a wide rectangular channel, d = (Q n / (w sqrt S))^(3/5)
  speed v     the depth-averaged speed, v = Q / (w d)
  Froude Fr   v / sqrt(g d): over 1 the flow is supercritical (rapids, white water); under ~0.5 it is calm
  banking     the superelevation across a bend, dz = v^2 w / (g r) (outer bank higher)
  y_c         critical depth (q^2 / g)^(1/3), q = Q / w: a drop smaller than this is drowned by its own flow (a ripple, not a
              fall); a fall's foot carries a hydraulic jump about 6 x its downstream depth long
  foam        white water 0..1: rising from Fr 0.8 to full at Fr 1.5, full on a fall's face and over its jump

The discharge comes from the catchment: the area A draining to a point, Q = Q_SPEC * A. A comes from catchment_area() over the
river network (the full map's lines, so a window build sees the rivers its window cuts off): Hack's law A = (L / HACK_C)^(1/HACK_H)
on the upstream length L of mapped river, summed over tributaries. The campaign map draws only the larger rivers, so L is the
mapped length; HACK_C is set for mapped rivers (one tuning knob, agreed on the valley: R-133 open question).

Pure numpy, no game, no files: tests in tools/world/tests/test_hydraulics.py. water_slopes calls it behind --river-hydraulics."""
import math

import numpy as np

G = 9.81
MANNING_N = 0.035        # s/m^(1/3): a clean natural channel with stones (Chow: 0.030-0.040)
Q_SPEC = 0.010           # m^3/s per km^2: a temperate river's mean flow (about 10 L/s/km^2; bankfull is 3-5x)
HACK_C, HACK_H = 1.4, 0.6  # Hack's law L = C A^H (L km, A km^2): the mapped main stream's length for an area
S_MIN = 2e-4             # m/m: the least slope the normal depth uses (a pool behind a weir is ponded, not this)
D_MIN, D_MAX = 0.15, 4.0  # m: normal depth clipped to what a drawn river can be
V_MAX = 5.0              # m/s
FOAM_FR0, FOAM_FR1 = 0.8, 1.5
HEAD_KM = 1.0            # km: the unmapped stream above a line's first point (its head has a catchment too)
JUMP_LEN = 6.0           # x the downstream depth: a hydraulic jump's length below a fall


def normal_depth(Q, w, S, n=MANNING_N):
    """Manning's normal depth (m) for discharge Q (m^3/s) in a wide rectangular channel w m wide on slope S (wide channel:
    hydraulic radius ~ depth). Arrays broadcast."""
    Q, w, S = np.asarray(Q, float), np.maximum(np.asarray(w, float), 1.0), np.maximum(np.asarray(S, float), S_MIN)
    return np.clip((Q * n / (w * np.sqrt(S))) ** 0.6, D_MIN, D_MAX)


def critical_depth(Q, w):
    q = np.asarray(Q, float) / np.maximum(np.asarray(w, float), 1.0)
    return (q * q / G) ** (1.0 / 3.0)


def banking(v, w, r):
    """Superelevation (m) across a bend of radius r (inf = straight), outer bank over inner."""
    r = np.asarray(r, float)
    with np.errstate(divide='ignore', invalid='ignore'):
        out = np.where(np.isfinite(r) & (r > 0), np.asarray(v, float) ** 2 * np.asarray(w, float) / (G * r), 0.0)
    return np.nan_to_num(out)


def foam_from_froude(Fr):
    return np.clip((np.asarray(Fr, float) - FOAM_FR0) / (FOAM_FR1 - FOAM_FR0), 0.0, 1.0)


def surface_slope(W, s, half=3):
    """The water surface's slope (m/m, >= 0) at each point over +-half points, ignoring the drop at a fall (a fall's step is
    not the reach's grade): the slope of a least-squares line through W after the steps are taken out."""
    W, s = np.asarray(W, float), np.asarray(s, float)
    n = len(W)
    out = np.zeros(n)
    for k in range(n):
        a, b = max(0, k - half), min(n, k + half + 1)
        if b - a < 2:
            continue
        x, y = s[a:b], W[a:b]
        dx = x - x.mean()
        den = float((dx * dx).sum())
        out[k] = max(0.0, -float((dx * (y - y.mean())).sum()) / den) if den > 0 else 0.0
    return out


def remove_steps(W, steps):
    """W with each step's drop added back to everything downstream of it (so surface_slope sees only the grade)."""
    W = np.array(W, float)
    for k, d in steps:
        W[k + 1:] += d
    return W


def line(W, s, width, radius, Q, steps=()):
    """Hydraulics along one line (arrays over its points, downstream). steps: [(k, drop)] falls between points k and k + 1.
    -> dict of arrays: d, v, Fr, S, yc, bank, foam, fall (1 where the step is a real fall: drop over 2 y_c and over the
    jump's own depth), jump (1 on points inside a fall's jump)."""
    W, s = np.asarray(W, float), np.asarray(s, float)
    n = len(W)
    w = np.maximum(np.asarray(width, float), 1.0)
    Q = np.broadcast_to(np.asarray(Q, float), (n,)).astype(float)
    S = surface_slope(remove_steps(W, steps), s)
    d = normal_depth(Q, w, S)
    v = np.minimum(Q / (w * d), V_MAX)
    Fr = v / np.sqrt(G * d)
    yc = critical_depth(Q, w)
    bank = banking(v, w, radius)
    foam = foam_from_froude(Fr)
    fall = np.zeros(n, np.int8)
    jump = np.zeros(n, np.int8)
    for k, drop in steps:
        if not (0 <= k < n - 1):
            continue
        if drop > 2.0 * yc[k + 1] and drop > d[k + 1]:
            fall[k] = 1
            foam[k] = foam[k + 1] = 1.0
            end = s[k + 1] + JUMP_LEN * d[k + 1]
            for q in range(k + 1, n):
                if s[q] > end:
                    break
                jump[q] = 1
                foam[q] = max(foam[q], 1.0 - (s[q] - s[k + 1]) / max(end - s[k + 1], 1e-6) * 0.5)
    return dict(d=d, v=v, Fr=Fr, S=S, yc=yc, bank=bank, foam=foam, fall=fall, jump=jump, Q=Q)


def hack_area(length_km):
    """Catchment area (km^2) of a mapped main stream length_km long (Hack's law, inverted)."""
    return (np.maximum(np.asarray(length_km, float), 0.0) / HACK_C) ** (1.0 / HACK_H)


def catchment_area(lines):
    """Per line, per point: the area (km^2) draining there. lines: [dict(id, pts (k, 2) m, down (id or -1), down_k (the point
    of the downstream line it joins, optional))] in downstream order along each line. Each point's area is the Hack area of
    the mapped river length upstream of it along its own line plus every tributary's whole area where it joins (areas add at
    a confluence; a tributary's own area is its last point's). -> {id: array (k,)}."""
    by_id = {ln['id']: ln for ln in lines}
    ups = {}
    for ln in lines:
        if ln.get('down', -1) >= 0 and ln['down'] in by_id:
            ups.setdefault(ln['down'], []).append(ln['id'])
    out, busy = {}, set()

    def seglen(pts):
        p = np.asarray(pts, float)
        return np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))]) if len(p) > 1 else np.zeros(len(p))

    def one(lid):
        if lid in out:
            return out[lid]
        if lid in busy:              # (a loop in the network: break it here)
            return None
        busy.add(lid)
        ln = by_id[lid]
        pts = np.asarray(ln['pts'], float)
        s = seglen(pts)
        A = hack_area(s / 1000.0 + HEAD_KM)
        for u in ups.get(lid, []):
            Au = one(u)
            if Au is None or not len(Au):
                continue
            up = by_id[u]
            if 'down_k' in up and up['down_k'] is not None:
                j = int(up['down_k'])
            else:
                j = int(np.argmin(np.hypot(*(pts - np.asarray(up['pts'], float)[-1]).T)))
            A[j:] += float(Au[-1])
        out[lid] = A
        busy.discard(lid)
        return A
    for ln in lines:
        one(ln['id'])
    return out


def discharge(area_km2, q_spec=Q_SPEC):
    return np.asarray(area_km2, float) * q_spec
