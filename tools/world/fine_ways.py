"""Rivers and roads into the fine heights (PLAN_LOOKS_FIDELITY_KCD2 Phase 0, S1): the 12.7 m grid holds a 3 m track as
a smear and a river bank as one slope; the fine data (3.18 m, fine_heights.py) gets them again at its own spacing.

  rivers  the coarse carve's own target surface (rivers.carve: channel, shelving bed, bank, 18 degree climb back to the
          land), evaluated on the fine grid and taken where it is lower -- only where the coarse carve lowered the
          ground (weight = the carved mask, upsampled), so settlements' locks, road causeways at fords and the cut limit
          stay exactly as the coarse grid decided.
  roads   each segment's along-road profile, sampled from the final coarse heights and smoothed and grade-limited as
          roads._lay does, eased into at fine spacing within the tier's corridor (at most its cut): a flat carriageway
          and its shoulders instead of a 12.7 m smear. Profiles are global, so neighbouring nodes agree at their edges.
          Bridge spans are left out (gaps, not joins: the deck is the bridge's, the channel stays carved under it).

Applied per node between the upsample (and any relief) and the settlements' own ground, which overrides both where
it owns the ground. All coordinates here are the builder's local frame (vertex (i, j) of H at (j, i) x sp).
"""
import math

import numpy as np

import rivers as rv
import roads as rd

# --road-bed (road phase 2, D067 reopened 11-26; 0 = off): the carriageway sunk under its verges, so a way catches the light
# and reads as a worn bed (kcd2_refs 01 / 07), not as a painted patch on flat ground (rm89vc8: "just areas where there's not
# wheat"). Per kind: (depth under the eased profile at the carriageway's edge, crown: how much higher its middle stands, the
# soft shoulder past the edge over which the sink eases back to the profile). Land growth's footpaths are trodden, not sunk.
ROAD_BED = [0]
BED = {1: (0.18, 0.06, 1.5), 2: (0.18, 0.06, 1.5), 3: (0.10, 0.03, 1.0)}


def bed_sink(d, half, depth, crown, shoulder):
    """How far below the eased profile the ground goes at distance d (m) from a way's centre line: depth - crown at the
    middle rising to the full depth at the carriageway's edge (half), then easing (cosine) back to 0 over the shoulder."""
    d = np.asarray(d, np.float64)
    inner = depth - crown * (1.0 - np.clip(d / max(half, 1e-3), 0.0, 1.0) ** 2)
    t = np.clip((d - half) / max(shoulder, 1e-3), 0.0, 1.0)
    outer = depth * 0.5 * (1.0 + np.cos(np.pi * t))
    return np.where(d <= half, inner, outer)


class Ways:
    def __init__(self, H_pre, H, sp, river_lines=(), sea=0.0, carved=None, road_segments=(), bridge_spans=None, bridges=(), floor=None):
        """H_pre: the heights the rivers were carved into (their 'land' around each point), H: the final coarse
        heights, carved: bool mask of the vertices the coarse carve lowered; road_segments: roads.build segments
        (pts, tier); bridge_spans: {segment index: [(k0, k1)]} point ranges a bridge carries; bridges: the bridges
        (bridges.choose, with 'deck'): the road parts meeting one are pinned to its approach ramp (bridges.ramp_target),
        so the fine road climbs to the deck instead of the smoothed profile pulling the ramp's top down; floor: the carve's
        deepest allowed height per coarse vertex (rivers.carve's stats, with --river-floodplain or --river-cut-taper), or None."""
        self.sp, self.H, self.floor = sp, H, floor
        self.carved = carved.astype(np.float32) if carved is not None else None
        n0, n1 = H.shape
        pts = []
        for ln in river_lines:
            if 'W' not in ln:
                continue
            for k, ((x, y), wb, W, nav) in enumerate(zip(ln['pts'], ln['w'], ln['W'], ln['nav'])):
                if not np.isfinite(W):
                    continue
                wide, bed, wat = rv.point_water(ln, k, sea)
                half = rv.channel_width(wb, wide, ln['wbt'][k] if 'wbt' in ln else None) / 2
                top = wat + rv.BANK_H
                fw, fr = rv.shelf(half, wb, nav)
                lr = rv.LAND_R + fw
                wj0, wj1 = max(0, int((x - lr) / sp)), min(n1, int((x + lr) / sp) + 2)
                wi0, wi1 = max(0, int((y - lr) / sp)), min(n0, int((y + lr) / sp) + 2)
                land = float(H_pre[wi0:wi1, wj0:wj1].max()) if wi0 < wi1 and wj0 < wj1 else top
                reach = half + rv.BANK + fw + float(np.clip((land - top - fr) / rv.MAX_SLOPE, 30.0, 250.0))
                pts.append((x, y, half, bed, wat, top, reach, fw, fr))
        self.rpts = np.array(pts, np.float64).reshape(-1, 9)
        # Road profiles: (x, y, profile z) every 2 m, per part between bridge spans; with the tier's settings.
        self.roads = []
        for si, s in enumerate(road_segments or ()):
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 2:
                continue
            cuts = sorted((bridge_spans or {}).get(si, ()))
            decks = {(b_['k0'], b_['k1']): b_['deck'] for b_ in (bridges or ()) if b_.get('seg') == si and b_.get('deck') is not None}
            parts, k, pin_start = [], 0, None
            for k0, k1 in cuts:
                if k0 - k >= 1:
                    parts.append((p[k:k0 + 1], pin_start, decks.get((k0, k1))))
                pin_start = decks.get((k0, k1))
                k = k1 + 1
            if len(p) - k >= 2:
                parts.append((p[k:], pin_start, None))
            cfg = rd.TIERS[s['tier']]
            bed = None
            if ROAD_BED[0] and s.get('surface') not in ('pebbles', 'earth_steppe') and 'footpath' not in (s.get('flags') or ()):
                bed = BED.get(int(s['tier']))
            for q, d_start, d_end in parts:
                prof = self._profile(q, cfg)
                if prof is None:
                    continue
                cx, cy, z = prof
                if d_start is not None or d_end is not None:
                    import bridges as bm
                    along = np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(cx), np.diff(cy)))])
                    if d_start is not None:
                        z = np.maximum(z, bm.ramp_target(along, d_start))
                    if d_end is not None:
                        z = np.maximum(z, bm.ramp_target(along[-1] - along, d_end))
                # (no bed on a bridge's ramp: the deck's height is the bridge's)
                self.roads.append((cx, cy, z, cfg, bed if (d_start is None and d_end is None) else None))

    def _profile(self, pts, cfg):
        seg = np.hypot(*np.diff(pts, axis=0).T)
        s = np.concatenate([[0], np.cumsum(seg)])
        if s[-1] < 1.0:
            return None
        n = max(2, int(s[-1] / 2.0))
        ss = np.linspace(0, s[-1], n)
        cx, cy = np.interp(ss, s, pts[:, 0]), np.interp(ss, s, pts[:, 1])
        H, sp = self.H, self.sp
        fx = np.clip(cx / sp, 0, H.shape[1] - 1.001); fy = np.clip(cy / sp, 0, H.shape[0] - 1.001)
        j0, i0 = fx.astype(int), fy.astype(int)
        tx, ty = fx - j0, fy - i0
        prof = ((H[i0, j0] * (1 - tx) + H[i0, j0 + 1] * tx) * (1 - ty) + (H[i0 + 1, j0] * (1 - tx) + H[i0 + 1, j0 + 1] * tx) * ty).astype(np.float64)
        win = max(1, int(cfg['window'] / 2.0 / 2.0))
        prof = np.convolve(np.pad(prof, win, mode='edge'), np.ones(2 * win + 1) / (2 * win + 1), mode='valid')
        gm = cfg['gmax'] * 1.25 * (ss[1] - ss[0])
        for _ in range(2):
            for i in range(1, n):
                prof[i] = min(max(prof[i], prof[i - 1] - gm), prof[i - 1] + gm)
            for i in range(n - 2, -1, -1):
                prof[i] = min(max(prof[i], prof[i + 1] - gm), prof[i + 1] + gm)
        return cx, cy, prof

    def apply(self, fine, x0, y0, spf):
        """Rivers then roads into one node's fine heights (rows y from y0, columns x from x0, spacing spf), in place.
        Returns (river samples lowered, road samples eased)."""
        ny, nx = fine.shape
        x1, y1 = x0 + (nx - 1) * spf, y0 + (ny - 1) * spf
        n_r = n_d = 0
        if len(self.rpts) and self.carved is not None:
            P = self.rpts
            near = (P[:, 0] + P[:, 6] >= x0) & (P[:, 0] - P[:, 6] <= x1) & (P[:, 1] + P[:, 6] >= y0) & (P[:, 1] - P[:, 6] <= y1)
            if near.any():
                T = np.full(fine.shape, np.inf, np.float32)
                for x, y, half, bed, wat, top, reach, fw, fr in P[near]:
                    j0, j1 = max(0, int((x - reach - x0) / spf)), min(nx, int((x + reach - x0) / spf) + 2)
                    i0, i1 = max(0, int((y - reach - y0) / spf)), min(ny, int((y + reach - y0) / spf) + 2)
                    if j0 >= j1 or i0 >= i1:
                        continue
                    jj, ii = np.meshgrid(np.arange(j0, j1), np.arange(i0, i1))
                    d = np.hypot(x0 + jj * spf - x, y0 + ii * spf - y)
                    z = rv.bank_z(d, half, bed, wat, top, fw, fr)
                    sub = T[i0:i1, j0:j1]
                    np.minimum(sub, z.astype(np.float32), out=sub)
                # Where the coarse carve lowered the ground (its mask at the fine samples, bilinear).
                gx, gy = (x0 + np.arange(nx) * spf) / self.sp, (y0 + np.arange(ny) * spf) / self.sp
                C = self.carved
                gx = np.clip(gx, 0, C.shape[1] - 1.001); gy = np.clip(gy, 0, C.shape[0] - 1.001)
                jx, iy = gx.astype(int), gy.astype(int)
                tx, ty = (gx - jx)[None, :], (gy - iy)[:, None]
                m = (C[iy][:, jx] * (1 - tx) + C[iy][:, jx + 1] * tx) * (1 - ty) + (C[iy + 1][:, jx] * (1 - tx) + C[iy + 1][:, jx + 1] * tx) * ty
                if self.floor is not None:
                    # The coarse carve's depth limits (MAX_CUT under the ground it carved into, the taper's eased cut).
                    P0 = self.floor
                    hp = (P0[iy][:, jx] * (1 - tx) + P0[iy][:, jx + 1] * tx) * (1 - ty) + (P0[iy + 1][:, jx] * (1 - tx) + P0[iy + 1][:, jx + 1] * tx) * ty
                    T = np.maximum(T, hp.astype(np.float32))
                low = np.isfinite(T) & (T < fine) & (fine - T <= rv.MAX_CUT) & (m > 0)
                fine[low] += m[low] * (T[low] - fine[low])
                n_r = int(low.sum())
        sinks = None
        for cx, cy, prof, cfg, bed in self.roads:
            half, corr, cut = cfg['half'], cfg['corridor'], cfg['cut']
            pad = corr + spf
            if cx.max() + pad < x0 or cx.min() - pad > x1 or cy.max() + pad < y0 or cy.min() - pad > y1:
                continue
            ks = np.nonzero((cx >= x0 - pad) & (cx <= x1 + pad) & (cy >= y0 - pad) & (cy <= y1 + pad))[0]
            if not len(ks):
                continue
            r = int(math.ceil(corr / spf)) + 1
            # The window the corridor touches, in node samples.
            wa0 = max(0, int((cy[ks].min() - y0) / spf) - r); wa1 = min(ny, int((cy[ks].max() - y0) / spf) + r + 2)
            wb0 = max(0, int((cx[ks].min() - x0) / spf) - r); wb1 = min(nx, int((cx[ks].max() - x0) / spf) + r + 2)
            if wa0 >= wa1 or wb0 >= wb1:
                continue
            D = np.full((wa1 - wa0, wb1 - wb0), np.inf)
            Tg = np.zeros_like(D)
            for k in ks:
                xi, yi = int(round((cx[k] - x0) / spf)), int(round((cy[k] - y0) / spf))
                a0, a1 = max(wa0, yi - r), min(wa1, yi + r + 1)
                b0, b1 = max(wb0, xi - r), min(wb1, xi + r + 1)
                if a0 >= a1 or b0 >= b1:
                    continue
                gy_, gx_ = np.mgrid[a0:a1, b0:b1]
                d = np.hypot(x0 + gx_ * spf - cx[k], y0 + gy_ * spf - cy[k])
                sub = D[a0 - wa0:a1 - wa0, b0 - wb0:b1 - wb0]
                closer = d < sub
                sub[closer] = d[closer]
                Tg[a0 - wa0:a1 - wa0, b0 - wb0:b1 - wb0][closer] = prof[k]
            w = np.clip((corr + spf - D) / max(corr + spf - half, 1e-3), 0, 1)
            on = w > 0
            if not on.any():
                continue
            blk = fine[wa0:wa1, wb0:wb1]
            blk[on] += np.clip(Tg[on] - blk[on], -cut, cut) * w[on]
            if bed is not None:
                # --road-bed: the carriageway under the eased profile, a crown, a soft shoulder (never deeper than the tier's cut);
                # the deepest of the ways at each sample, taken after every way has eased the ground (a junction sinks once)
                if sinks is None:
                    sinks = np.zeros(fine.shape, np.float32)
                sb = sinks[wa0:wa1, wb0:wb1]
                sb[on] = np.maximum(sb[on], np.minimum(bed_sink(D[on], half, *bed), cut).astype(np.float32))
            n_d += int(on.sum())
        if sinks is not None:
            fine -= sinks.astype(fine.dtype)
        return n_r, n_d
