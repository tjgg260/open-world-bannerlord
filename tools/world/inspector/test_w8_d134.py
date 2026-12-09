"""D134 (2026-11-30): W8 counts water a player sees, and a native whole building standing in it blocks the gate, old or new.
The cases are vc11's own numbers (cwe_fb2\\r133\\d134_probe.py, d134_trees.py). python -I test_w8_d134.py"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import findings as fz  # noqa: E402
import rules  # noqa: E402


def in_water(lo, lv, gs):
    under, wet = rules.w8_judge(lo, lv, gs)
    return under > rules.W8_UNDER and wet >= rules.W8_WET, under, wet


# B1, false: hut_b (castle_village_V7_1) at (2622,6725): water 63.71, its foundation 1.7 m under it, the ground at the hut 65.4 m
# (a settlement water square running on under the ground; 2 of 25 footprint points at the bank's foot, 63.6 m).
b1, u, w = in_water(63.71 - 1.7, 63.71, [65.4] * 23 + [63.6] * 2)
check('B1: hut_b V7_1, 1.7 m of foundation under water hidden by 1.7 m of ground, is not in water', not b1, (u, w))
# B1, false: the town_B5 barn: water 112.15, ground 113.77 (111.5 at one corner).
check('B1: the town_B5 barn over a buried square is not in water', not in_water(112.15 - 1.2, 112.15, [113.77] * 24 + [111.5])[0])
# C, false: pict_houses_e (village_B4_2) at (9088,8079): a level of 157.98 carried 3 m under the bank, ground 159.9-161.4.
check('C: pict_houses_e B4_2 over a level carried under the bank is not in water',
      not in_water(157.98 - 1.2, 157.98, [159.9 + 0.06 * i for i in range(25)])[0])
# B2, true: pict_houses_e_burned (village_B2_1) at (6651,8525): water 155.29, ground 154.5-155.3, 155.06 at the house.
b2, u, w = in_water(155.29 - 3.4, 155.29, [155.06] * 20 + [154.5] * 3 + [155.3] * 2)
check('B2: the burned house in village_B2_1 stands in water a player sees', b2 and w >= 0.9, (u, w))
check('B2: the burned house in village_B4_2 (water 157.98, ground 157.66) too',
      in_water(157.98 - 3.4, 157.98, [157.66] * 22 + [158.3] * 3)[0])
# D, true: tree_birch_summer_3 (flora:r_2_6) at (2976,6909): water 57.99 over ground 54.31: in water. False: (3274,6632), water
# 52.54 over ground 52.68 (the water is under the ground at its foot).
check('D: a tree in r_2_6 with 3.7 m of water over its ground is in water', rules.w8_tree_wet(57.99, 54.31))
check('D: a tree whose ground stands over the water is not', not rules.w8_tree_wet(52.54, 52.68))
check('no ground under the footprint: not wet (C6 counts it elsewhere)', rules.w8_judge(1.0, 5.0, [float('nan')] * 4)[1] == 0.0)


# B2 as authored (relay 11-30: the native look wins): vc11's burned house in village_B2_1, 28 % of its footprint wet in our world,
# about 28 % in battania_village_j itself, 0.2-0.5 m deep in both. Explained. The same house 10 points wetter: blocked. As wet but
# deeper than its scene: blocked. No scene data: not explained.
check('B2: the burned house as wet as its own scene is explained (as authored)', rules.w8_as_authored(0.28, 0.45, 0.28, 0.46))
check('B2: within 5 points of its scene still explained', rules.w8_as_authored(0.32, 0.45, 0.28, 0.46))
check('B2: the same house 10 points wetter than its scene blocks', not rules.w8_as_authored(0.38, 0.45, 0.28, 0.46))
check('B2: as wet but 0.3 m deeper than its scene blocks', not rules.w8_as_authored(0.28, 0.76, 0.28, 0.46))
check('B2: no scene to compare: not explained', not rules.w8_as_authored(0.28, 0.45, None, None))


# The gate: W8 on a native whole building with water over a quarter of its footprint blocks, old or new.
def f(size, rule='W8', sev='fail'):
    return dict(rule=rule, sev=sev, size=size, obj='pict_houses_e_burned (village_B2_1)', sid='W8:x@1,2', text='x', place='(1,2)')


check('gate: a native building standing in water blocks (old fails too)', fz.visible(f('m=3.40 h=6.0 b=1 w=0.96')))
check('gate: a finding (0.2-1 m under) blocks too', fz.visible(f('m=0.40 h=6.0 b=1 w=0.50', sev='finding')))
check('gate: a piece that is not a whole building does not block', not fz.visible(f('m=3.40 h=2.5 b=0 w=0.96')))
check('gate: a W8 row with no wet share (written before D134) does not block', not fz.visible(f('m=3.40 h=6.0 b=1')))
check('gate: old_blocking picks the W8 building', len(fz.old_blocking([f('m=3.40 h=6.0 b=1 w=0.96'), f('m=1 h=1 b=0 w=1')])) == 1)
check('S1 rows unchanged: a building floating 1.2 m still blocks', fz.visible(f('m=1.20 h=5.0 b=1', rule='S1')))
done()
