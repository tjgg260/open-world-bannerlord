"""--bank-edge (D145): native_ground.bank_band (the land along the water plane's edge) and bank_ids (the node's mud, else stony grass,
else soil; from its grasses and soils), and the move through ground_patches. Off, nothing.
    python bank_edge_test.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng
import countryside as cs

FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


check(ng.BANK_EDGE[0] is False and cs.BANK_CLUSTERS[0] is False, 'off by default')
under = np.zeros((40, 40), bool)
under[:, :15] = True                                 # the river west of x 15 (texels)
ok = np.ones((40, 40), bool)
ok[30:] = False                                      # a road corridor / settlement / steep: no band
band = ng.bank_band(under, ok, 1.59)
check(not (band & under).any(), 'never on the water itself')
check(bool(band[:30, 15].all()) and not band[:30, 16:].any(), f'one texel of land along the edge at 1.59 m ({ng.BANK_BAND:g} m)')
check(not band[30:].any(), 'not where the ground is not ok (fords, bridges, settlements, steep)')
band2 = ng.bank_band(under, np.ones((40, 40), bool), 0.5)
check(int(band2[0].sum()) == int(round(ng.BANK_BAND / 0.5)), f'at 0.5 m texels, {ng.BANK_BAND:g} m of band ({int(band2[0].sum())} texels)')
# it follows the waterline: move the water and the band moves with it
under3 = np.zeros((40, 40), bool)
under3[:, :22] = True
check(bool(ng.bank_band(under3, ok, 1.59)[:30, 22].all()), 'the band follows the water plane\'s edge (keyed to it, not to a height)')

INFO = {'g': dict(role='grass_flat', tex='ground_grass_soil_a_d'), 's': dict(role='base_soil', tex='ground_soil_a_d'),
        'm': dict(role='base_soil', tex='ground_mud_a_d'), 'st': dict(role='grass_flat', tex='ground_grass_rock_a_d'),
        'r': dict(role='road', tex='ground_mud_b_d')}
b = ng.bank_ids(list(INFO), INFO)
check(b['target'] == 'm' and 'r' not in b['hosts'] and 'g' in b['hosts'] and 's' in b['hosts'],
      f'the node\'s own mud, from its grass and soil; never the road\'s ({b})')
b2 = ng.bank_ids(['g', 's', 'st'], INFO)
check(b2['target'] == 'st', 'no mud kept: stony grass')
b3 = ng.bank_ids(['g', 's'], INFO)
check(b3['target'] == 's' and 's' not in b3['hosts'], 'neither: the soil, which then is no host')
cov = np.zeros((3, 40, 40), np.float32)
cov[0] = 1.0
ng.ground_patches(cov, [0], {'bank': 2}, {'bank': np.full((40, 40), ng.BANK_SHARE, np.float32)}, band)
check(abs(float(cov[2][5, 15]) - ng.BANK_SHARE) < 1e-6 and float(cov[2][5, 20]) == 0.0, 'the band takes BANK_SHARE of the land\'s weight, nothing past it')
check(abs(1 / cs.BANK_CLUSTER_P * cs.BANK_STEP - 55) < 1 and set(cs.BANK_STONES) <= {'stone_pile_a', 'stone_pile_d', 'stone_pile_e'},
      'stones: one cluster in ~55 m of bank, native stone piles')
# the reed beds' low bank is tile ground the flora palettes keep, where _write_node zeroed every extra (bank_reeds 0.0 % of the map in
# every --bank-kit build): under --bank-edge the painter places them through place_flora, off keep
Xk, Yk = np.meshgrid(np.arange(0.0, 40.0, 2.0), np.arange(0.0, 20.0, 2.0))
bed = np.zeros(Xk.shape, bool)
bed[:, 2:4] = True


def keep_with(placed):
    pk = object.__new__(ng.Painter)
    pk.s = {'forest_floor': 0, 'trees_conifer': 1, 'trees_broadleaf': 2, 'trees_dry': 3}
    pk._v = dict(X=Xk, Y=Yk, assigned=np.ones(Xk.shape, bool), clear=np.ones(Xk.shape, np.float32),
                 town=np.ones(Xk.shape, np.float32), ff0=np.zeros(Xk.shape, np.float32))
    if placed:
        ng.place_flora(pk._v, bed)
        ng.place_flora(pk._v, np.zeros(Xk.shape, bool))   # (a second layer adds, it doesn't replace)
    sv = (ng.NEVER_BARE[0], ng.GROUND_PATCHES[0])
    try:
        ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = 0, 0
        pk._palette_keep(np.zeros((4,) + Xk.shape, np.float32))
    finally:
        ng.NEVER_BARE[0], ng.GROUND_PATCHES[0] = sv
    return pk._v['keep']


check(keep_with(False)[bed].all(), 'without place_flora the low-bank reeds lie on keep (where the writer zeroed them)')
k_ = keep_with(True)
check(not k_[bed].any() and k_[~bed].all(), 'placed: the reed bed is off keep, the rest of the ground keeps its native flora')
import re as _re  # noqa: E402
src_ = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'native_ground.py'), encoding='utf-8').read()
blk_ = src_[src_.index('if BANK_REEDS in s:'):src_.index('place_flora(self._v, rb_)') + 30]
check('BANK_EDGE' not in blk_ and 'BANK_REED_GAP' in blk_,
      'under --bank-kit itself (the Relay 12-03): the reed beds take the long gaps and go off keep without --bank-edge')
print('bank_edge_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
