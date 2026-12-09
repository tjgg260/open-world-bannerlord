"""python -I tools/world/makeb_lift_estimate.py  (read only, ~1 min). Offline estimate of the Makeb lift (--settlement-sea-floor M --settlement-sea-floor-pct P --settlement-sea-floor-ids town_K3) from
the shipped world's built heights (read only): within Makeb's radius, built ground = own ground + level, so the rise the rule needs
is sea + M - (P-th percentile). Also the ground round it (radius..radius+300 m) for the bank it leaves."""
import os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ground_stats as gs
M = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaWorldEngineHyMap'
w = gs.read_world(M, 'cwe_naval_hyw')
sea = float(w['sea'])
cx, cy, r = 41864.32, 26870.50, 197.9
half = r + 320.0
n = 520
h, _ = gs.world_window(M, w, cx - half, cy - half, 2 * half, n)
sp = 2 * half / n
yy, xx = np.mgrid[0:h.shape[0], 0:h.shape[1]]
X = cx - half + (xx + 0.5) * sp; Y = cy - half + (yy + 0.5) * sp
d = np.hypot(X - cx, Y - cy)
own = h[d <= r]
print(f'sea {sea:.2f}; Makeb disc r {r} m: {own.size} samples, under the sea {100 * (own < sea).mean():.0f} %, '
      f'p0 {own.min():.1f}, p2 {np.percentile(own, 2):.1f}, p5 {np.percentile(own, 5):.1f}, p25 {np.percentile(own, 25):.1f}, '
      f'p50 {np.percentile(own, 50):.1f}, max {own.max():.1f}')
for pct in (2, 5, 10, 25):
    rise = sea + 1.0 - float(np.percentile(own, pct))
    print(f'  M 1, pct {pct}: rise {rise:.1f} m -> centre ~{np.percentile(own, 50) + rise:.1f} m, still under the sea {100 * (own + rise < sea).mean():.1f} %')
for a0, a1 in ((r, r + 100), (r + 100, r + 300)):
    ring = h[(d > a0) & (d <= a1)]
    print(f'  ground {a0:.0f}-{a1:.0f} m out: p5 {np.percentile(ring, 5):.1f}, p50 {np.percentile(ring, 50):.1f}, p95 {np.percentile(ring, 95):.1f}, '
          f'under the sea {100 * (ring < sea).mean():.0f} %')
