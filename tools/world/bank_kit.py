"""Bank and pond kit (R-127 asset 5, --bank-kit, off by default): reed beds where inland water meets the land.

rm89vc11's banks are a mown lawn down to the water, with one reed or stone pile every BANK_STEP m a side
(countryside.py's bank dressing, which stays). kcd2_refs 03, 14 and 15: the water's edge is a wall of reed and sedge
with gaps where people and cattle come down. The kit is an extra flora role (native_ground.BANK_REEDS, on the last free
flat host slot 'settlement': its coverage in that slot's flora side mask, as the wheat, the flower drifts, the wood
margin and the road fringe), painted by the ground painter's inland-water step (4h) with reed_band() below.

Streamed native kinds only (flora_reed_a/c/d/e/f, view 100 m, fading out): the water plants native keeps for its own
banks (flora_water_typha_a, _juncus_*, _rumex_a, flora_water_reed_mix) are far kinds (view 5,000 m, no fade), and an
extra role is proven for streamed kinds only.
"""
import numpy as np

REACH = 4.5         # m of dry bank from the water's edge that a bed may take
SHALLOW = 0.35      # m of water a reed stands in; deeper water stays clear
BANK_RISE = 0.9     # m over the water: higher ground is a dry bank, not a reed bed
SLOPE_MAX = 28.0    # degrees: a cut bank or a cliff foot carries none
SHARE = 0.58        # of the water's edge: beds with gaps (the watering places, the fishermen's gaps)
BED = 16.0          # m, the beds' noise wavelength
NO_DEPTH = -1e8     # (the water raster's 'no water here')
# A bed is not one even wall (the relay on the first sheet): along the edge a slow field (VARY m) makes it deep and solid in
# places and a thin straggle of clumps in others, so its top line and its weight change as you ride past.
REACH_MIN = 1.2     # m of bank a bed takes where it is thinnest
VARY = 38.0         # m, the slow field's wavelength
CLUMP = 2.6         # m, the clumps' wavelength
THIN_UNDER = 0.45   # of the slow field: under it the bed is clumps only (CLUMP_SHARE of it)
CLUMP_SHARE = 0.5
WADE_OVER = 0.30    # of the slow field: over it the bed also stands in the shallows


def _dilate(m, n):
    """m grown by n texels (a square reach; the band's own noise and the slope test round it)."""
    out = m.copy()
    for _ in range(max(0, int(n))):
        g = out.copy()
        g[1:] |= out[:-1]; g[:-1] |= out[1:]; g[:, 1:] |= out[:, :-1]; g[:, :-1] |= out[:, 1:]
        out = g
    return out


def reed_band(under, depth, slope, noise, texel, vary=None, clump=None):
    """Where a reed bed stands on the painter's grid.
    under: ground under an inland water level (4h's own mask); depth: water level - ground (m, > 0 under water; nan or
    under NO_DEPTH where the raster has no level); slope: degrees; noise: a 0..1 uniform field (BED m); texel: m a texel."""
    # vary, clump: 0..1 uniform fields (VARY and CLUMP m). None: the even bed (REACH everywhere, no thinning).
    under = np.asarray(under, bool)
    depth = np.asarray(depth, np.float64)
    known = np.isfinite(depth) & (depth > NO_DEPTH / 2)
    shallows = under & known & (depth <= SHALLOW)
    n_max = int(round(REACH / max(texel, 1e-6)))
    if vary is None:
        near = _dilate(under, n_max) & ~under
    else:
        vary = np.asarray(vary, np.float64)
        reach = REACH_MIN + (REACH - REACH_MIN) * vary              # m, by place
        near, grown = np.zeros(under.shape, bool), under.copy()
        for k in range(1, n_max + 1):                               # ring k lies (k - 0.5) texels from the water
            nxt = _dilate(grown, 1)
            near |= (nxt & ~grown) & ((k - 0.5) * texel <= reach)
            grown = nxt
        shallows &= vary >= WADE_OVER
    bank = near & (~known | (depth >= -BANK_RISE))
    bed = (shallows | bank) & (np.asarray(slope) <= SLOPE_MAX) & (np.asarray(noise) < SHARE)
    if vary is not None and clump is not None:
        bed &= (vary >= THIN_UNDER) | (np.asarray(clump) < CLUMP_SHARE)
    return bed
