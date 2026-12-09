"""--way-no-bush (S5 2026-11-29, the relay after R-132's rule R4): no bushes or tall clumps on a way's carriageway.

R4 (inspector paint.py) samples every way's carriageway (road_rules.HALF by kind; a track's middle 0.8 of it, a path's 0.6) and
sums each layer's bush density (its flora of big and far kinds, ground_stats.mesh_vector) times its visible weight; over 1 is a
bush. On vc11 342 of 905 valley ways failed: the painter's carriageway is narrower than R4's (a road's full core 2.25 m against
2.5 m, the margin at 0.55), and a track's or footpath's cover (0.85 / 0.8 times a 0.55..1 noise) leaves short grass over a third of
its weight -- and short grass draws shrubs at density 3, the meadow grass at 57, the forest floor at 39 (vc11's layers).

On: the painter draws each way's no-bush band (HALF[kind] + MARGIN either side of its centre line) and, after step 4g (and the
relay), takes the bush-bearing roles off it: ZERO roles to 0, CAP roles capped (short grass at 0.25: density 0.75 under R4's 1).
Never on a settlement's own ground (its blend T 0): that ground is the settlement's own, as authored."""
import numpy as np

WAY_NO_BUSH = [0]
# R4's carriageway half by the painter's way kinds (road_rules.HALF: road_paved 3.0, road 2.5; track 1.75 x 0.8; path 1.0 x 0.6)
HALF = {'highway': 3.0, 'road': 2.5, 'track': 1.4, 'footpath': 0.6, 'lane': 2.5}   # (a lane paints as a track; R4 judges it at 2.5)
MARGIN = 2.5           # m either side past R4's band: half a texel's diagonal at weight level 9 (3.18 m texels; vc11 stores 18 nodes
#                        there), as R4 reads the nearest texel
ZERO = ('forest_floor', 'meadow_grass', 'flora_boost', 'town_blades')
CAP = {'short_grass': 0.25}


def band_half(kind, band=None):
    """The band's half width: R4's carriageway for the kind (or band, a road's own: --graph-roads gives the graph's) + MARGIN."""
    return (band if band is not None else HALF.get(kind, HALF['road'])) + MARGIN


def apply(cov, s, band, T=None):
    """Take the bush-bearing roles off the no-bush band (band >= 0.5), outside settlements' own ground (T > 0, or everywhere
    without T). cov [roles, rows, cols] in place; s {role: index}. Returns the texels changed."""
    m = band >= 0.5
    if T is not None:
        m &= T > 0.0
    if not m.any():
        return 0
    before = None
    idx = [s[r] for r in ZERO if r in s] + [s[r] for r in CAP if r in s]
    if idx:
        before = cov[idx][:, m].copy()
    for r in ZERO:
        if r in s:
            cov[s[r]][m] = 0.0
    for r, c in CAP.items():
        if r in s:
            cov[s[r]][m] = np.minimum(cov[s[r]][m], c)
    if before is None:
        return 0
    return int((np.abs(cov[idx][:, m] - before) > 1e-6).any(0).sum())
