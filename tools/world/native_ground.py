"""Native-matched countryside ground for the open world (design and survey: NATIVE_GROUND_DESIGN.md).

The world's 16 terrain layer slots hold a fixed palette of ROLES. Each role's <layer> XML (all four seasons and their
flora meshes) is copied from a native battle scene. Slot 0 is a flora-free base, as in 39 of 40 native scenes. Every
texel of every node is painted at the weight-map resolution (1025 px per node), in these steps:

1. Region key: the battle scene that the campaign map names at the texel (export_naval/battle_index.bin), looked up
   at a position jittered by fBm noise, so that region borders are ragged rather than 51 m cell edges.
2. Native ground: the nearest battle tile of that region (battle_tiles*.tsv: rotated copies of the scene's playable
   area). Its own weight maps are sampled through a role conversion, which maps every native layer (flora layers
   included) to a role. Densities are matched by thinning crisp masks with noise, never by grey washes. Tiles never
   average: each texel takes one tile (ground_layers.tile_coverage).
3. Fallback recipes, by terrain group, where no tile of the region is in reach.
4. Overlays: sea floor, beach band, slope rock, campaign Mountain faces, forests from the campaign map's own trees
   (Main_map flora.bin), roads, settlements.
5. Per-node layer allocation within the D3D11 limit of 2048 weight slices: a cheap 129 px pass ranks the roles,
   and a dropped role folds into its nearest kept role.

ground_stats.py measures the result against the native scenes (the offline gate).
"""
import hashlib
import io
import json
import math
import os
import pickle
import re
import shutil
import struct
import sys
import time

import numpy as np
import bank_kit
import road_kit
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
sys.path.insert(0, HERE)
import ground_layers as gl  # noqa: E402
import ground_stats as gs  # noqa: E402

NL = chr(10)
ROLE_VERSION = 26  # 26: town_blades keeps native's two flora_grass_a entries (60 short and dark, 40 tall and bright: the market's knee-high grass), not one merged at 100 with the first's size and albedo; 25: --stamp-all (the battle stamp map-wide: campaign overlays off everywhere); 24: --big-tier fixed (build 52): no top-up under the campaign forests, its small flora not taken off the boost; 23: forest floor's big blades (z's flora_grass_a) at 0.55 of z's density, not 0.7 (forest rows over native's 23.3 once v22's sand under the forests became floor); 22: the desert sand (desert_floor_a, dune ripples) only in the desert and steppe groups: elsewhere desert / sand / beach textures and the beach band paint base soil (Sargot pairs: ripples on the Vlandian coast and on 020's dry ground); 21: native ground rocks in the meadow role (biome_034's grass layer: ground_rocks_group 11; the 49b pairs' featureless meadows); 20: road_paved's slot (0.0 % of the map: roads are decals) a texture-less town_blades mask (vlandia_town_e's flora_grass: native's tall flora_grass_a); inside the stamp pilots a settlement's native grass FLORA layers paint it instead of the textured meadow role (their dirt and paving show), its tree layers go to flora.bin instances (tile_flora); 19: battle-stamp pilot (BATTLE_STAMP_PILOT.md 1a/1e): campaign overlays off inside STAMP pilots, native olive / cypress / palm trees to trees_dry; 18: Sargot polish -- campaign Mountain faces keep their native ground below MTN_HILL deg, no Mediterranean share near a non-Empire town or castle (MED_KEEP); 17: no flora under inland water (the water fill's level above the ground + WATER_MARGIN: bare soil); 16: decor left out of our layers' vectors only, native's counted whole again (biome_085 bare); 15: variety at native density: an existing kind lowered by what the undergrowth added (build 44b's Nord regions went bare); 14: the pebbles fold fixed (build 44 zeroed base_soil: FOLD and 4d moved the aliased slot onto itself); 13: pebbles folded into base_soil, the slot a dry Mediterranean tree role (trees_dry) painted by RegionMaps.med; 12: undergrowth and species (LOOKS_AT_60 rows 4-5): same-name meshes merged, mesh_drop / mesh_density / meshes_extra; 11: native rock flora on forest_floor and dry_grass (NATIVE_GROUND_DESIGN 9); 10: forest_floor adds three forest-grass meshes only, 15 per season at most; 7: trees_conifer carries battle_terrain_z's spruce_forest and aspen; 8: forest_floor carries its forest grass; 9: at 0.7 (2026-10-24)

# Slot order = compositing order: flat (flora-free) roles first, flora-bearing roles above them, the two tree flora
# layers (is_flora_layer: masks that take no part in the texture blend) last. Options:
#   meshes_from=(scene, layer): that layer's meshes, season by season;  drop_trees: no tree meshes (understory only);
#   density: factor on every mesh density (set from the survey: role density close to the native layers it stands for).
ROLES = [
    ('base_soil', 'battle_terrain_biome_085', 'default', {}),
    ('rock', 'battle_terrain_029', 'base_rock', {}),
    # (road_paved: folded into road 2026-10-26 -- 0.0 % of build 47's map, the roads are decals; its slot is town_blades.
    # Palette.slot aliases it, so the roads' paved core and the towns' paving paint road.)
    # town_blades (Sargot polish, 2026-10-26): native's town grass is a FLORA layer -- blades with no texture over the
    # town's dirt and paving (vlandia_town_e flora_grass: flora_grass_a_non_shadow 60 + 40, 0.55 at the gate). Converted to
    # the textured meadow role, its green texture covered gate_out's dirt path. As a mask role (a flora layer, outside the
    # texture blend) the blades stand on whatever ground the town has, as native's do. Native's own layer, kinds and
    # densities: the tall flora_grass_a blades the town shots show (flora_boost's dry plants are another look).
    # keep_dups (2026-10-27, the coordinator's Sargot market shots, build 50): the layer lists flora_grass_a_non_shadow twice --
    # 60 short and dark (size to 1.05, albedo 0.48) and 40 tall and warm-bright (to 1.55 / 1.75 high, albedo 1.0 / 0.87 /
    # 0.77). Merged (as other roles' duplicates, to save the 15-mesh cap) it kept only the short dark blades at 100: grey dirt
    # with a few clumps where native's market is knee-high grass. Both entries as native's (the vector, the gate's, is the same).
    ('town_blades', 'vlandia_town_e', 'flora_grass', {'keep_dups': True}),
    # (pebbles: folded into base_soil 2026-10-25 -- its slot went to trees_dry; every painter rule that paints 'pebbles'
    # paints base_soil through Palette.slot's alias.)
    ('sand', 'battle_terrain_022', 'kum', {}),
    ('earth_steppe', 'battle_terrain_012', 'steppe', {}),
    ('road', 'battle_terrain_018', 'yol', {'winter_from': ('battania_castle_a', 'snow_printx')}),
    ('grass_flat', 'nord_battle_terrain_k', 'ground_soil', {}),
    ('settlement', None, None, {}),
    # The forest floor: battle_terrain_L's understorey (ferns, flora_green, shrubs, dry plants) plus battle_terrain_z's forest
    # grass (big-blade flora_grass_a, flora_green_j/k/g, brushwood, small rocks) at 0.4 x 0.6: the native forests keep big
    # blades under their trees (026: grass_a 25, z: 90), the gate's forest rows showed ours with none (2026-10-24); 0.4 gave
    # big blades 8-20 against 23 on build 40, so 0.7.
    # Rocks as flora (NATIVE_GROUND_DESIGN 9, 2026-10-25): native's own rock kinds at their native layers' densities, so the
    # forest floor and the dry ground carry stones the way native ground does -- engine-instanced, no entities, no bodies,
    # streamed with the grass round the camera. Forest: battle_terrain_z's forest grass carries rock_new_green 15 and
    # rocks_small 30, biome_005's flora ground_rocks_group 40. Dry ground (the Empire's hills): the dry layers' own yellow
    # rocks -- biome_083 rock_new_yellow 21, biome_089 valley_ground_rock 22, biome_012 rocks_small 35, biome_057
    # ground_rocks_group 30. Forest floor goes from 10-11 meshes a season to 13-14, dry grass from 1 to 6 (cap 15); a rock its source layer has only
    # in summer is taken in every season.
    # Undergrowth (LOOKS_AT_60 row 4, 2026-10-25): the native Battanian forest scenes' floors (biome_046, 044, 026, 034, z,
    # L) carry ferns (fern_a 20, fern_b 8), leaf litter (dry_leafs_mix_a 33), brushwood 30 and fallen beech branches; ours
    # had fern_a only. The duplicate flora_green_b entries merge into one and plant_g (density 3) goes to make room:
    # fern_b 8, leaf litter 25 and beech branches 10 come in, 15 meshes a season (the engine's cap). Fallen logs are
    # native log prefabs placed as merged entities (deadwood.py): the flora kinds can't carry them without their materials.
    ('forest_floor', 'battle_terrain_L', 'trees', {'drop_trees': True, 'density': 0.6,
                                                   # flora_grass_a at 0.55 (build 50's forest rows: big 29.7-30.0 vs 23.3)
                                                   'meshes_add': [('battle_terrain_z', 'grass', 0.55, ('flora_grass_a_non_shadow',)),
                                                                  ('battle_terrain_z', 'grass', 0.7, ('flora_green_g', 'brushwood')),
                                                                  ('battle_terrain_z', 'grass', 1.33, ('rock_new_green',)),     # x 0.6 below: 12
                                                                  ('battle_terrain_z', 'grass', 1.0, ('rocks_small',)),         # 18
                                                                  ('battle_terrain_biome_005', 'flora', 0.67, ('ground_rocks_group',))],
                                                   'mesh_drop': ('flora_plant_g',),
                                                   # variety, not density: dry_plant_f gives up what fern_b adds (the painter
                                                   # matches the role's density to native's and thinned its patches)
                                                   'mesh_density': {'flora_dry_plant_f': 22.0},
                                                   'meshes_extra': [('flora_fern_b', 8.0, ('summer', 'spring', 'fall'), 0.7, 1.2),
                                                                    ('dry_leafs_mix_a', 25.0, ('summer', 'spring', 'fall'), 0.8, 1.3),
                                                                    ('tree_forest_beech___mix_branches_a', 10.0, None, 0.8, 1.2)]}),   # 16
    ('dry_grass', 'battle_terrain_biome_083', 'dryglass_blend', {'meshes_add': [
        ('battle_terrain_biome_083', 'default_2', 0.8, ('rock_new_yellow',)),
        ('battle_terrain_biome_089', 'flow', 0.7, ('valley_ground_rock_a',)),
        ('battle_terrain_biome_012', 'soil', 0.5, ('rocks_small',)),
        ('battle_terrain_biome_057', 'sand', 0.5, ('ground_rocks_group',))]}),
    # Field edges (row 4): the meadow gets bracken, tall dry weeds and a little brushwood; the northern short grass the
    # native Sturgian green mix and big ferns -- all non-tree kinds (streamed with the grass), none of the tree-flagged
    # shrubs, which are placed map-wide at load.
    # (Variety at native density, build 44b's gate: the Nord regions went bare when the additions raised the role's density
    # and the painter thinned it to match native: dry_plant_f and the meadow's green mix give up what is added.)
    ('short_grass', 'nord_battle_terrain_g', 'ground_grass', {'meshes_from': ('nord_battle_terrain_f', 'flora_layer_grass_n_stone'),
                                                              'mesh_density': {'flora_dry_plant_f': 22.0},
                                                              'meshes_extra': [('flora_sturgiaGreen_mix', 15.0, ('summer', 'spring', 'fall'), 0.65, 1.2),
                                                                               ('flora_fern_b', 3.0, ('summer', 'spring', 'fall'), 0.7, 1.1)]}),
    # Stones in the meadow (Sargot pairs on 49b, 2026-10-27: our meadows read as a flat, featureless green where native's
    # carry scattered rocks): native's own ground_rocks_group at its native layer density, from biome_034's grass layer
    # (a meadow-grass layer: flora_grass_a 50, grass_b 25, green_g 22, ground_rocks_group 11). Rocks are decor (gs.DECOR),
    # left out of the role's vector: the painter's density matching and the gate are unchanged.
    ('meadow_grass', 'battle_terrain_021', 'fora', {'density': 0.86, 'mesh_density': {'flora_green__mix': 19.1},
                                                    'meshes_add': [('battle_terrain_biome_034', 'grass', 1.0 / 0.86, ('ground_rocks_group',))],
                                                    'meshes_extra': [('flora_fern_a', 3.0, ('summer', 'spring', 'fall'), 0.7, 1.2),
                                                                     ('flora_dry_plant__mix_big_volume', 6.0, ('summer', 'fall'), 0.7, 1.1),
                                                                     ('brushwood', 2.0, None, 0.8, 1.1)]}),
    ('flora_boost', 'nord_battle_terrain_f', 'flora_layer_grass_n_stone', {}),
    # The northern forest, calibrated to the native forest scenes the campaign names in Battania (2026-10-22): biome_044's
    # spruce_mix 25 plus battle_terrain_z's spruce_forest and field aspen (its 'default' tree layer, 25 + 25, at 0.3), so
    # a forest core carries ~40 trees per layer unit with an aspen share; the painter thins the forest edges (4e).
    # Species (LOOKS_AT_60 row 5): more native kinds per tree role, the role's total kept (the map-wide tree pass at load is
    # O(n^2) per bucket): conifer 41 = spruce mix 20, spruce forest 7, aspen 6, pines 5, young spruce 3; broadleaf 31 =
    # beech 8, high mix 6, poplar 7, birch 5, aspen 3, young poplar 2. The tree roles are scene-wide (16 layer slots, all
    # used), so a species shows wherever its role does: regional species (olive, cypress, palms) need a slot of their own.
    ('trees_conifer', 'battle_terrain_biome_044', 'trees', {'meshes_add': [('battle_terrain_z', 'default', 0.3)],
                                                            'mesh_density': {'flora_tree_spruce_mix': 20.0, 'flora_tree_spruce_forest': 7.0, 'flora_tree_aspen_field': 6.0},
                                                            'meshes_extra': [('flora_tree_pines_mix', 5.0, None, 0.8, 1.2),
                                                                             ('flora_tree_spruce_young_01', 3.0, None, 0.7, 1.1)]}),
    # The Mediterranean woods (coordinator 2026-10-25, the user's bar: Europe c. 1200): olive and the umbrella / Aleppo-type
    # pines of the Empire's villages, painted where RegionMaps.med says the land is Mediterranean (the Empire's south and its
    # coasts, the Aserai coast) and where the campaign map's trees are acacia. Native has no cypress kind; the War Sails
    # campaign map marks no palms (no oases to put native's palm prefabs at). 22 trees a unit: Mediterranean woods are open,
    # below the conifer (41) and broadleaf (31) they replace there, so the map-wide tree count at load goes down.
    ('trees_dry', 'empire_village_007', 'flora_forest', {'mesh_density': {'tree_high__mix_pine': 8.0},
                                                         'meshes_extra': [('flora_tree_olive_mix', 8.0, None, 0.8, 1.2),
                                                                          ('tree_olive__mix', 4.0, None, 0.8, 1.2),
                                                                          ('flora_tree_pines_mix', 2.0, None, 0.8, 1.2)]}),
    ('trees_broadleaf', 'battle_terrain_029', 'tree', {'density': 0.6,
                                                       'mesh_density': {'tree_forest_beech___mix': 8.0, 'tree_high__mix': 6.0, 'tree_high__mix_poplar': 7.0},
                                                       'meshes_extra': [('flora_tree_birch_mix', 5.0, None, 0.8, 1.2),
                                                                        ('flora_tree_aspen_mix', 3.0, None, 0.8, 1.2),
                                                                        ('tree_high__mix_poplar_sprout', 2.0, None, 0.7, 1.0)]}),
]
# Role densities ('density' factors) sit near the lower quartile of the native layers each role stands for (all
# harvested battle scenes on the War Sails index, weighted by layer area x map share; summer density x multiplier):
# meadow big blades 40/50/60 (q25/50/75), its other small flora 31/60/75; short grass 60/60/130; dry plants 36/80/108;
# forest understory 103/135/176; trees 3-28 (conifer), 5-10 (broadleaf). Denser native ground adds flora_boost: a
# flora layer (a mask outside the texture blend) of dry plants (+60) over any flora role, so every role has a dense
# tier and patches keep their native area instead of being thinned.
# --role-blades (S5 flora gap fix 4, 2026-11-02): short_grass's meshes come from nord_battle_terrain_f's stone layer (dry
# plants, rocks, no blades), but the Nord ground it stands for, nord_battle_terrain_g's ground_flora, carries flora_grass_b
# 50 beside its dry plants (native big 28.5 there), and the painter also puts short_grass under the Empire north's woods
# (build 59 woods spot: dry tufts only). Half of native's blades come in, and dry_plant_f gives up 10 so the role's
# density stays near native's (the painter matches it). Roles whose native layers have no blades (dry_grass, flora_boost,
# earth_steppe) are left alone; forest_floor already has battle_terrain_z's blades.
ROLE_BLADES_OPT = {
    'short_grass': lambda opt: {'meshes_add': list(opt.get('meshes_add', ())) + [('nord_battle_terrain_g', 'ground_flora', 0.5, ('flora_grass_b',))],
                                'mesh_density': {**opt.get('mesh_density', {}), 'flora_dry_plant_f': 12.0}},
}
# --meadow-native (S5, 2026-11-03, s5_density_question.md): the meadow's source, battle_terrain_021's fora, is a tall-grass
# scene (flora_grass_a 0.60-1.20, grass_b to 1.55), and the meadow role stands for the green plains, whose native layers are
# shorter: 004's flora grass_a and grass_b 0.65-0.80, biome_050's grass_f grass_aa 0.50-0.90 and grass_b 0.65-1.00,
# biome_128's grass_a 0.55-0.65. None of them carries brushwood, big-volume dry plants or dry_plant_i (to 2.5 m, Nord ground's).
# Build B's eyes counted fewer plants than native (0.4-0.8 x) yet read denser: taller, greener, bushier. On: the meadow's
# grass_a capped at 0.85, its grass_b and plant mix at 1.0, our brushwood and big-volume additions out, and flora_boost (every
# role's dense tier, from nord_battle_terrain_f) without dry_plant_i; the Nord ground keeps it through short_grass. Counts
# stay matched: the painter sets each role's coverage from its vector, so what leaves is made up by the rest.
MEADOW_NATIVE_OPT = {
    'meadow_grass': lambda opt: {'meshes_extra': [m for m in opt.get('meshes_extra', ())
                                                  if m[0] not in ('flora_dry_plant__mix_big_volume', 'brushwood')],
                                 'size_cap': {'flora_grass_a_non_shadow': 0.85, 'flora_grass_b_non_shadow': 1.0, 'flora_plant__mix': 1.0}},
    'flora_boost': lambda opt: {'mesh_drop': tuple(opt.get('mesh_drop', ())) + ('flora_dry_plant_i',)},
}
# --meadow-mix (R-127 asset 1, 2026-11-28; the 11-27 audit: "one grass colour", "large flat lawns with no grass or flowers:
# pasture ..."; the bar: kcd2_refs 10, a continuous knee-high sward with yellow and white flowers). vc11's layers as built:
# the meadow is one grass_a tone (albedo 1) capped at 0.85 with no flower kind, 0.43 plants a m2; the pasture role
# (short_grass: land growth's pasture, commons, verges, yards and olive ground) carries NO grass blade at all -- dark dry
# plants, stones, a shrub, the Sturgian green mix, 0.14 plants a m2. The offline patch preview (tools/assets/flora) shows
# both as tufts on a flat ground texture. Native's own means, from its own layers (tools/assets/flora/layer_flora.py: 3,865
# native layer-mesh rows): per-entry albedo_multiplier for tone (native grass_b at 0.774, 1.000, 0.632; town_blades' two
# grass_a entries) and its flower kinds -- flora_green__mix_flower (cow parsley and a mallow; 59 native layers, density
# 14 / 25 / 35 at q25 / 50 / 75), free_valley_flower__mix (yellow composites, daisies, sage, poppies; 9 layers, 17 / 24 /
# 37) and papaver (29 layers, 17 / 22 / 40).
# Colour (tools/assets/flora/grass_colour.py): the grass atlas's own mean is 74, 79, 46 sRGB and kcd2_refs 10's meadow
# 75, 81, 35 -- as bright, less blue. Every native green texture is as grey (green over blue 1.6-1.9, the reference
# 2.3), so the fresh yellow-green is a tint: blue cut to 0.74 gives 74, 79, 34. Native does the same (grass_b at 0.774,
# 1.000, 0.632).
# Meadow: grass_a in two tones (a deeper green beside a light yellow-green) at 0.70-1.15 (native
# meadows' own 021 runs to 1.20) and 1.9 x its count, a thin scatter of the three flower kinds. Pasture: a short grazed
# sward close enough that the ground reads as grass (grass_a at 0.45-0.72 in a light and a darker tone, 0.59 a m2), the
# brown dry_plant_f and the tall dark dry_plant_i (to 2.5 m) thinned to a few tussocks and thistles. Flowers in mass are
# the drifts' (FLOWER_DRIFTS below).
# Cost, said plainly: instances per m2 of role ground go with the sum of density^2 -- the meadow's from 2,705 to about
# 4,400 (6,300 inside a drift, 30 % of it), the pasture's from 945 to about 4,400 (6,300 in a drift, 14 %); the corn
# strips' wheat, which the R1 ride crosses inside the frame bar, is 4,900 (density 70). The added grass is grass_a's
# summer mesh, its light one (97 triangles). To be read in the combined build's ride before the flag goes into a build
# line for players.
# The role VECTORS stay the plain roles' (Palette: vec from the layer without the mix): the mix changes what grows
# where a role is painted, never how much of the land the conversion paints with it.
MEADOW_MIX_OPT = {
    'meadow_grass': lambda opt: {
        'mesh_tones': {**dict(opt.get('mesh_tones', {})),
                       'flora_grass_a_non_shadow': [(0.550, (0.800, 0.920, 0.600), 0.70, 1.15),      # share of the entry's count; a deeper green
                                                    (0.450, (1.000, 1.000, 0.740), 0.70, 1.15)]},    # light yellow-green: the atlas with its blue cut (see below)
        'mesh_count_scale': {**dict(opt.get('mesh_count_scale', {})), 'flora_grass_a_non_shadow': 1.900, 'flora_green__mix': 0.380},
        # a thin scatter everywhere; the masses of one kind are the drifts' (FLOWER_DRIFTS)
        'meshes_extra': list(opt.get('meshes_extra', ())) + [('flora_green__mix_flower', 10.0, None, 0.70, 1.05),
                                                             ('free_valley_flower__mix', 9.0, None, 0.75, 1.10),
                                                             ('papaver', 8.0, None, 0.70, 1.00)]},
    'short_grass': lambda opt: {
        'mesh_density': {**dict(opt.get('mesh_density', {})), 'flora_dry_plant_f': 7.0, 'flora_dry_plant_i': 4.0},
        'meshes_extra': list(opt.get('meshes_extra', ())) + [
            ('flora_grass_a_non_shadow', 50.0, None, 0.45, 0.72, (1.000, 1.000, 0.720)),   # (grass_a's summer mesh is its light one: 97 triangles; grass_b's is 952)
            ('flora_grass_a_non_shadow', 38.0, None, 0.40, 0.62, (0.780, 0.900, 0.580)),
            ('flora_green__mix_flower', 8.0, None, 0.50, 0.80)]},
}
# The drifts (the relay's eye on the first sheet beside kcd2_refs 10, 11-28: "too few and too scattered ... drifts, many of one
# kind together, mostly yellow and white, with gaps"): an extra role as the corn strips' wheat is (EXTRA_FLORA: its meshes
# on a flat host slot's layer, its coverage in that slot's flora side mask), painted by land_growth_build.paint where a
# low-frequency noise is high over meadow and pasture -- so a drift is a place on the map, 15-40 m across, with plain sward
# between. Kinds: valley_plant_b_only (a low yellow and orange cluster), artemis_white (white; 42 native layers, density
# 10 / 16 / 21 at q25 / 50 / 75), the valley flower mix and the cow parsley of flora_green__mix_flower. NOT artemis_yellow,
# native's one pure yellow kind (38 layers): its view distance is 5,000 m with no fading_out, which the builder and the
# engine treat as a far kind, and an extra role is proven for streamed kinds only (test_wood_edge.py holds every extra's
# kinds to that). The source layer only lends its shape (only_extra: none of its own meshes).
FLOWER_DRIFTS = 'flower_drifts'
FLOWER_DRIFTS_DEF = dict(host='grass_flat', src=('battle_terrain_021', 'fora'), rest='short',
                         opt={'only_extra': True,
                              'meshes_extra': [('valley_plant_b_only', 30.0, None, 0.90, 1.40),
                                               ('artemis_white', 26.0, None, 0.70, 1.10),
                                               ('free_valley_flower__mix', 14.0, None, 0.80, 1.15),
                                               ('flora_green__mix_flower', 14.0, None, 0.75, 1.10)]})
DRIFT_MEADOW = (0.30, 30.0)    # share of the meadow ground in drifts, the noise's wavelength in m
DRIFT_PASTURE = (0.14, 22.0)   # pasture: fewer and smaller (grazed)
MEADOW_MIX = [False]   # --meadow-mix: MEADOW_MIX_OPT (a palette-key change when on)
# --wood-edge (R-127 asset 2, 2026-11-28; the 11-27 audit: "walls of lime-green trees"; the bar: kcd2_refs 04, 07, 10, 12 --
# dark mixed woods whose edge steps down through bushes and bracken to the grass). Three parts, all native kinds:
# 1. Tone. The broadleaf leaf atlases are bright and yellow (tree_birch_summer_d 101, 107, 60; beech 106, 104, 73; high
#    96, 89, 51 sRGB: grass_colour.py), every entry at albedo 1; a vc11 wood wall reads 95, 106, 76 in a game shot where
#    kcd2_refs 10's trees read 62, 69, 56. Native tints its own trees where it wants them dark (112 of its 1,030 tree and
#    shrub layer entries; Battania's towns hold their pines at 0.45-0.75). The three main broadleaf kinds each go in three
#    tones -- half deep, three tenths mid, two tenths native's own for the sunlit crowns -- by count shares (mesh_tones), so
#    the stems a hectare are unchanged; birch and aspen stay light, the accents. Conifers are dark already and stay.
# 2. Bushes and saplings among the trees: shrub__mix at 5 and the poplar sprouts from 2 to 4 in the broadleaf role, so a
#    thinning edge's clumps (nature_woods lays the role in 6 m squares, sparser to the rim) stand in bushes. Under a closed
#    canopy the same bushes are understorey. Tree-flagged instances in broadleaf stands: + 20 % (sum of density^2 187 to 224).
# 3. The margin: an extra role wood_margin (EXTRA_FLORA, as the wheat and the flower drifts: non-tree kinds on a flat host
#    slot, coverage in its side mask), laid by nature_woods.paint in 4 m clumps over a wood's thin rim and the strip
#    between it and the worked land: bracken and ferns, the forest's tall herbs, dry stalks, brushwood, cow parsley.
# The roles' vectors stay the plain roles' (as --meadow-mix).
WOOD_EDGE_TONES = [(0.50, (0.620, 0.720, 0.700), None, None), (0.30, (0.800, 0.860, 0.800), None, None), (0.20, (1.000, 1.000, 1.000), None, None)]
WOOD_EDGE_OPT = {
    'trees_broadleaf': lambda opt: {
        'mesh_tones': {**dict(opt.get('mesh_tones', {})), **{k: WOOD_EDGE_TONES for k in ('tree_forest_beech___mix', 'tree_high__mix', 'tree_high__mix_poplar')}},
        'meshes_extra': [((n, 4.0) + tuple(r[1:])) if n == 'tree_high__mix_poplar_sprout' else (n,) + tuple(r) for n, *r in opt.get('meshes_extra', ())]
        + [('shrub__mix', 5.0, None, 0.80, 1.30, (0.800, 0.860, 0.800))]},
}
WOOD_EDGE = [False]   # --wood-edge: WOOD_EDGE_OPT and the wood_margin role (a palette-key change when on)
WOOD_MARGIN = 'wood_margin'
WOOD_MARGIN_DEF = dict(host='rock', src=('battle_terrain_021', 'fora'), rest='short',
                       opt={'only_extra': True,
                            'meshes_extra': [('flora_fern_a', 26.0, None, 1.00, 1.80, (0.800, 0.900, 0.700)),
                                             ('flora_green_j', 20.0, None, 1.20, 1.90),
                                             ('flora_fern_b', 12.0, None, 0.80, 1.30),
                                             ('flora_dry_plant__mix_big_volume', 9.0, None, 0.80, 1.20),
                                             ('brushwood', 9.0, None, 0.80, 1.10),
                                             ('flora_green__mix_flower', 10.0, None, 0.80, 1.20)]})
# --wood-edge-bushes (off; needs one game answer first): the storey that closes a wood's wall. Native's shrubs stand 3.2-5.3 m
# at these sizes (flora_shrub_summer is 3.95 m at 1.0) and its poplar sprouts a little higher: in the margin's clumps they hide
# the trunks, which the offline picture shows the tones and the bracken alone do not (the stand reads as bare stems you see
# through). They are tree-flagged kinds, placed over the whole map at load, and an extra role's side mask is proven for streamed
# kinds only: if the load-time pass ignores it they would stand wherever the host slot (rock) has weight. So: its own flag, one
# look at a wood rim and a rock face in the first build that carries it, then into --wood-edge or out.
WOOD_MARGIN_BUSHES = [('shrub__mix', 24.0, None, 0.80, 1.35, (0.740, 0.820, 0.740)),
                      ('tree_high__mix_poplar_sprout', 8.0, None, 0.70, 1.10, (0.800, 0.860, 0.800))]


def wood_margin_bushes(on):
    """--wood-edge-bushes: the margin role with (or without) its bushes and saplings; before the palette is built."""
    base = [m for m in WOOD_MARGIN_DEF['opt']['meshes_extra'] if m[0] not in {b[0] for b in WOOD_MARGIN_BUSHES}]
    WOOD_MARGIN_DEF['opt']['meshes_extra'] = base + (list(WOOD_MARGIN_BUSHES) if on else [])
FLORA_ROLES = ('forest_floor', 'dry_grass', 'short_grass', 'meadow_grass')
# --land-growth-olives (R-122, relay 11-23: no olive tree on the run's olive ground; every slot in use, S5's measure on rm89v5b):
# trees_dry, the Mediterranean woods, olive only -- the native pine of its source layer and our pines out, its 22 trees a unit
# kept, two olive kinds -- so the land-growth groves (land_growth_build.paint) and the woods round the Empire's villages are olive.
OLIVE_GROVES_OPT = {
    'trees_dry': lambda opt: {'mesh_drop': tuple(opt.get('mesh_drop', ())) + ('tree_high__mix_pine',), 'mesh_density': {},
                              'meshes_extra': [('flora_tree_olive_mix', 14.7, None, 0.8, 1.2), ('tree_olive__mix', 7.3, None, 0.8, 1.2)]},
}
OLIVE_GROVES = [False]   # --land-growth-olives: OLIVE_GROVES_OPT (a palette-key change when on)
# --flora-no-desert-rock (D061, relay 11-24: a pale sandstone boulder ~2.5 m high by the alehouse at Usanc, no entity): dry_grass's
# rocks came from the Empire's dry hills (ROLE_VERSION 11), among them biome_083's rock_new_yellow -- native's desert boulders
# (rock_new_a-e, material rocks_desert_a, bb radius 0.85-1.18 m), wherever dry grass is painted, a Vlandian valley too. The
# role keeps its small rocks (valley_ground_rock_a, rocks_small, ground_rocks_group); rocks are decor, the density matching unchanged.
NO_DESERT_ROCK_OPT = {
    'dry_grass': lambda opt: {'mesh_drop': tuple(opt.get('mesh_drop', ())) + ('rock_new_yellow',),
                              'meshes_add': [a_ for a_ in opt.get('meshes_add', ()) if tuple(a_[3:4]) != (('rock_new_yellow',),)]},
}
NO_DESERT_ROCK = [False]   # --flora-no-desert-rock: NO_DESERT_ROCK_OPT (a palette-key change when on)
# --flora-no-nord-rock (D061 found, relay 11-24: the pale boulder by the alehouse stood on in rm89vc5 without rock_new_yellow): the
# spot is the short-grass role (terrain_flora_masks slot 10, d061b_weights.py), whose one rock is War Sails' nord_small_rock_01
# (material nord_rock_set01, bb 0.52-0.64 m at size 0.65-1.5: up to ~2 m; a fixed seed_index, so it stood in the same place in vc1
# and vc5), taken with nord_battle_terrain_f's grass layer by short_grass and flora_boost. In its place native's grey wall stones
# (rocks_small_no_batch, material stone_wall_2a_rock, the dry grass's and forest floor's own rocks): same entry, density, seed, sizes
# and albedo, and not decor, so the role's flora vector (small 7) and the painter's density matching are unchanged.
NO_NORD_ROCK_OPT = {
    role: (lambda opt: {'mesh_swap': {**dict(opt.get('mesh_swap', {})), 'nord_small_rock_01': 'rocks_small_no_batch'}})
    for role in ('short_grass', 'flora_boost')
}
NO_NORD_ROCK = [False]   # --flora-no-nord-rock: NO_NORD_ROCK_OPT (a palette-key change when on)
# --dry-meadow (s5_dry_meadow_design.md, 2026-11-03): native has two kinds of big-blade ground, green meadows and dry swards, and
# convert() sent both to the green meadow (021's fora, ferns, brushwood): biome_085's dry field and the Nord swards came out
# lush. A big-blade layer whose dry plants outweigh its green ones DRY_RATIO times goes to a dry role of its own instead, at
# its native density, as the meadow does. The roles take no slot: each rides a flat role's layer (its meshes added there,
# season by season) with its coverage in that slot's flora side mask (terrain_flora_masks; a flat slot never had one, so its
# texture and palette use stay as they were). Their coverage travels as planes after the 16 (Palette.slot[name] = 16 + j).
# name -> (host slot's role, source scene, layer, options); the rest a dry sward leaves without big blades goes to `rest`.
EXTRA_FLORA = {'dry_meadow': dict(host='sand', src=('battle_terrain_biome_085', 'Grass'), opt={'keep_dups': True}, rest='dry'),
               'nord_dry': dict(host='earth_steppe', src=('nord_battle_terrain_g', 'ground_flora'), opt={}, rest='short'),
               # R-122 (--land-growth, faster-builds-2's palette call 11-21): the land-growth corn strips' wheat -- native's own
               # field layer (vlandia_village_h 'tarla': wheat_group_spring 55 / summer 70 / fall 60, the engine grows it by
               # season) riding base_soil's slot, its coverage in that slot's side mask; dry_role never routes native ground to it
               'field_wheat': dict(host='base_soil', src=('vlandia_village_h', 'tarla'), opt={}, rest='short')}
EXTRA_FLORA[FLOWER_DRIFTS] = FLOWER_DRIFTS_DEF   # (--meadow-mix: its flower drifts, defined with the mix above)
EXTRA_FLORA[WOOD_MARGIN] = WOOD_MARGIN_DEF       # (--wood-edge: the bracken and herb margin, defined above)
# --road-kit (R-127 asset 4, off; tools/design/VALLEY_ROAD_KIT.md): the verge fringe. A road's and a highway's edge in rm89vc11 is a
# ruler's line between a grey carriageway and a mown lawn (S5's verge keeps short grass only, so tracks and footpaths read: D067);
# kcd2_refs 01's road runs between ragged walls of tall yellowed grass with dark clumps. An extra role on the free flat host slot
# 'road' (EXTRA_FLORA: its coverage in that slot's flora side mask, as the wheat's), painted by step 4f in broken runs from the worn
# margin's outer edge to 1 m past the verge (road_kit.fringe), on roads and highways only. Streamed kinds only (test_wood_edge.py
# holds every extra to that): tall seeding grass in a yellowed tone, the meadow's dark clumps, cow parsley, brown dock, tall herbs.
# Sum of density^2 4,573 (the meadow mix's is 4,355, the corn strips' wheat 4,900), on about 60 % of two 3 m bands.
ROAD_KIT = [False]    # --road-kit: the road_verge role (a palette-key change when on) and road_kit.py's puddles
ROAD_VERGE = 'road_verge'
ROAD_VERGE_DEF = dict(host='road', src=('battle_terrain_021', 'fora'), rest='short',
                      opt={'only_extra': True,
                           'meshes_extra': [('flora_grass_a_non_shadow', 56.0, None, 1.05, 1.55, (1.000, 0.960, 0.640)),
                                            ('flora_grass_a_non_shadow', 30.0, None, 0.90, 1.30, (0.800, 0.920, 0.600)),
                                            ('flora_green__mix', 14.0, None, 0.90, 1.30),
                                            ('flora_green__mix_flower', 14.0, None, 0.80, 1.20),
                                            ('flora_dry_plant_f', 9.0, None, 0.70, 1.05),
                                            ('flora_green_j', 8.0, None, 0.90, 1.40)]})
EXTRA_FLORA[ROAD_VERGE] = ROAD_VERGE_DEF
# --bank-kit (R-127 asset 5, off; tools/design/VALLEY_BANK_KIT.md): reed beds at inland water's edge. rm89vc11's banks are lawn to
# the water with a lone reed every few metres (countryside.py); kcd2_refs 03 / 14 / 15 have a wall of reed and sedge with gaps.
# An extra role on the last free flat host slot, 'settlement', painted by step 4h (bank_kit.reed_band): the shallows to 0.35 m
# and 4.5 m of low bank, in beds with gaps, not on a settlement's own ground, in a road's corridor or on a steep bank. Native's
# streamed reeds (view 100 m, fading out) with tall sedge-green grass between. Sum of density^2 9,744: 1.5 clumps a m2, twice a
# corn strip's (the first picture at 4,688 was a thin scatter, not a bed). A bed is a strip, not a field: 8 m wide on 58 % of a
# bank is about 7 clumps a metre of bank, some 1,100 inside the reeds' 100 m view along a river.
BANK_KIT = [False]    # --bank-kit: the bank_reeds role (a palette-key change when on)
BANK_REEDS = 'bank_reeds'
BANK_REEDS_DEF = dict(host='settlement', src=('battle_terrain_021', 'fora'), rest='short',
                      opt={'only_extra': True,
                           'meshes_extra': [('flora_reed_a', 60.0, None, 0.75, 1.75),
                                            ('flora_reed_c', 46.0, None, 0.70, 1.60),
                                            ('flora_reed_d', 40.0, None, 0.70, 1.60),
                                            ('flora_reed_f', 30.0, None, 0.60, 1.40),
                                            ('flora_reed_e', 22.0, None, 0.60, 1.30),
                                            ('flora_grass_a_non_shadow', 30.0, None, 1.10, 1.60, (0.740, 0.900, 0.560)),
                                            ('flora_green__mix', 12.0, None, 0.90, 1.30)]})
EXTRA_FLORA[BANK_REEDS] = BANK_REEDS_DEF
DRY_MEADOW = []   # --dry-meadow: the EXTRA_FLORA roles built (names; needs the side masks); a palette-key change when on
DRY_RATIO = 1.5
DRY_KINDS = re.compile(r'dry_plant|dry_grass|dryglass|steppe|thorn', re.I)
GREEN_KINDS = re.compile(r'green|plant__mix|plant_mix|fern|sturgia|clover|flower|papaver', re.I)
TREE_ROLES = ('trees_conifer', 'trees_broadleaf', 'trees_dry')
ROAD_ROLES = ('road',)
MASK_ROLES = ('flora_boost', 'town_blades') + TREE_ROLES   # flora layers: masks outside the texture blend
FLAT_ROLES = tuple(r[0] for r in ROLES if r[0] not in FLORA_ROLES + MASK_ROLES)
CLASS_ROLE = dict(short='short_grass', dry='dry_grass', forest='forest_floor')
FLAT_OF = dict(forest_floor='base_soil', dry_grass='earth_steppe', short_grass='grass_flat', meadow_grass='grass_flat')
# A role dropped from a node (slice budget) folds into the nearest kept one; None = dropped (trees).
FOLD = dict(sand='earth_steppe', town_blades=None, dry_grass='short_grass', earth_steppe='base_soil',
            road='base_soil', rock='base_soil', grass_flat='base_soil', settlement='base_soil',
            forest_floor='grass_flat', short_grass='grass_flat', meadow_grass='short_grass', flora_boost=None,
            trees_conifer=None, trees_broadleaf=None, trees_dry=None)
TERRAIN = dict(Plain=1, Desert=2, Snow=3, Forest=4, Steppe=5, Fording=6, Mountain=7, Lake=8, Water=10, River=11,
               Canyon=13, RuralArea=14, Swamp=15, Dune=16, Bridge=17, CoastalSea=18, OpenSea=19, Beach=20, Cliff=21,
               NonNavigableRiver=22, LandRestriction=23, SeaRestriction=24, UnderBridge=25)
GROUPS = ('plain', 'nord', 'steppe', 'desert', 'swamp')

# Fallback recipes per terrain group (NATIVE_GROUND_DESIGN.md 3.3 step 4): flora roles with their area shares, patch
# width (m), and the flora-free ground by share.
RECIPES = {
    'plain': dict(flora=(('meadow_grass', 0.45), ('short_grass', 0.25)), patch=30.0,
                  flat=(('grass_flat', 0.45), ('base_soil', 0.4), ('pebbles', 0.15))),
    'nord': dict(flora=(('short_grass', 0.62),), patch=15.0, flat=(('grass_flat', 0.55), ('base_soil', 0.3), ('pebbles', 0.15))),
    'steppe': dict(flora=(('dry_grass', 0.55),), patch=12.0, flat=(('earth_steppe', 0.6), ('base_soil', 0.25), ('pebbles', 0.15))),
    'desert': dict(flora=(('dry_grass', 0.12),), patch=12.0, flat=(('sand', 0.6), ('earth_steppe', 0.3), ('pebbles', 0.1))),
    'swamp': dict(flora=(('short_grass', 0.55),), patch=20.0, flat=(('grass_flat', 0.5), ('base_soil', 0.5))),
}
FOREST_T = 0.42        # map-tree coverage (plus fBm) above which the countryside is forest
FOREST_BARE = 0.22     # share of the forest floor left as bare soil patches (the native forests' litter and soil)
# Battle-stamp pilots (BATTLE_STAMP_PILOT.md 1a; user 2026-10-26: "look like the battle maps, not like the campaign map"):
# inside a pilot (x, y, r: the builder's --stamp-pilot, in the settlements' .world frame) the ground is the named battle scenes'
# tiles alone -- no campaign forests (4e), Mountain highland (4d), Mediterranean share or 24 deg slope rock (4c rock only
# above STAMP_ROCK deg, cliffs our terrain really has) -- the overlays easing back in over STAMP_EASE m beyond r.
STAMP_EASE = 300.0
STAMP_ROCK = 35.0
# Native tree kinds of the dry Mediterranean woods (trees_dry, BATTLE_STAMP_PILOT.md 1e): a native tree layer's olive /
# cypress / palm meshes paint trees_dry where they stand, as its spruces paint trees_conifer.
DRY_TREES = re.compile(r'olive|cypress|palm', re.I)
GROUND_PALETTES = [False]    # --ground-palettes (TERRAIN_PER_PLACE.md section 11): every flora role a mask, textured slots texture-only, on the whole map; a palette-key change when on
BIG_TIER = [False]    # convert(): town_blades as the meadow's big-blade upper tier (see convert); a palette-key change when on
TOWN_TREES = [True]   # pilot settlements' tree layers left out of the conversion: tile_flora places them (--town-trees); set by the builder
MTN_HILL = (10.0, 18.0)   # deg: a campaign Mountain face is a mountainside (4d's highland ground) above this slope (noisy between)
WATER_MARGIN = 0.1    # m: ground this little above an inland water level counts as under it (no flora)
PAINT_FINE_LAND = [False]     # --paint-fine-land: the painter's land / sea / beach / water tests on min(coarse, fine ground), see fine_land_grid
HYBRID_FIELD_STOP = [False]   # --hybrid-field-stop (L2d): past a hybrid core's edge, native's field textures give way to our ground
HYBRID_CORES = {}             # {settlement id: 1} for the hybrid cores (the builder fills it after hybrid_build.prepare)
KEEP_WORK = [False]           # --keep-ng-work: build_ground leaves its painter folder (ctx.pkl, arrays) for an offline dump
LAND_GROWTH = {}              # --land-growth DIR (R-122): {dir, cx0, cy0, sp, digest}; the run's fields, pasture and meadow
                              # painted after the forests (land_growth_build.paint); empty = off
# --paint-node-keys (S5, builder speed 11-26; relay's (a)): the painted-ground cache keys a node on what of LAND_GROWTH can reach
# it (lgnode_digest), not on the window-wide LAND_GROWTH['digest'] that every node shared: a land-growth change repaints the
# nodes it touches, not all 36. Off: the window-wide digest, as before.
PAINT_NODE_KEYS = [0]
LG_NODE_MARGIN = 200.0        # m round a node within which a land-growth element counts as reaching it (radii added)


def _lg_bbox(item):
    """(x0, y0, x1, y1) of a land-growth element -- a point (x, y[, r ...]), a polyline or polygon of points, a dict holding
    points -- or None when it holds no coordinates (it then counts for every node)."""
    if isinstance(item, dict):
        bs = [b for b in (_lg_bbox(v) for v in item.values()) if b is not None]
        return (min(b[0] for b in bs), min(b[1] for b in bs), max(b[2] for b in bs), max(b[3] for b in bs)) if bs else None
    if isinstance(item, np.ndarray):
        a = item
        if a.ndim == 1 and a.size >= 2 and np.issubdtype(a.dtype, np.number):
            r = abs(float(a[2])) if a.size >= 3 else 0.0
            return (float(a[0]) - r, float(a[1]) - r, float(a[0]) + r, float(a[1]) + r)
        if a.ndim == 2 and a.shape[1] >= 2 and np.issubdtype(a.dtype, np.number) and len(a):
            return (float(a[:, 0].min()), float(a[:, 1].min()), float(a[:, 0].max()), float(a[:, 1].max()))
        return None
    if isinstance(item, (list, tuple)) and item:
        if len(item) >= 2 and all(isinstance(v, (int, float, np.floating, np.integer)) and not isinstance(v, bool) for v in item[:2]):
            r = abs(float(item[2])) if len(item) >= 3 and isinstance(item[2], (int, float, np.floating, np.integer)) and not isinstance(item[2], bool) else 0.0
            return (float(item[0]) - r, float(item[1]) - r, float(item[0]) + r, float(item[1]) + r)
        bs = [b for b in (_lg_bbox(v) for v in item) if b is not None]
        return (min(b[0] for b in bs), min(b[1] for b in bs), max(b[2] for b in bs), max(b[3] for b in bs)) if bs else None
    return None


def _lg_reaches(b, boxes):
    return b is None or any(b[2] >= x0 and b[0] <= x1 and b[3] >= y0 and b[1] <= y1 for x0, y0, x1, y1 in boxes)


def _lg_canon(v):
    """A digestible form: numpy arrays as (dtype, shape, bytes), floats rounded to 1 mm, containers recursively."""
    if isinstance(v, np.ndarray):
        return ('nd', str(v.dtype), v.shape, np.ascontiguousarray(v).tobytes())
    if isinstance(v, dict):
        return ('d', tuple((k, _lg_canon(v[k])) for k in sorted(v, key=str)))
    if isinstance(v, (list, tuple)):
        return ('l', tuple(_lg_canon(x) for x in v))
    if isinstance(v, (float, np.floating)):
        return round(float(v), 3)
    if isinstance(v, (np.integer,)):
        return int(v)
    return v


def lgnode_digest(cfg, x0, y0, size, margin=None):
    """--paint-node-keys: the digest of what of the land-growth config `cfg` can reach the node (x0, y0, size; map metres, the
    painter's frame): each list's elements whose box meets the node grown by `margin` in the map frame OR the window frame (map
    minus cx0, cy0: some tables are window metres; either way a reaching element counts), the islands raster cropped to the
    node's cells, every element without coordinates and every scalar whole. The run itself ('dir') by its whole digest, the
    window's own 'digest' left out (that is what this replaces)."""
    import build_cache
    m = LG_NODE_MARGIN if margin is None else margin
    ox, oy = float(cfg.get('cx0', 0.0)), float(cfg.get('cy0', 0.0))
    boxes = [(x0 - m, y0 - m, x0 + size + m, y0 + size + m), (x0 - ox - m, y0 - oy - m, x0 - ox + size + m, y0 - oy + size + m)]
    parts = []
    for k in sorted(cfg, key=str):
        v = cfg[k]
        if k == 'digest':
            continue
        if k == 'dir':
            parts.append((k, _LG_RUN_DIGEST.setdefault(v, __import__('land_growth_build').digest(v))))
        elif k == 'islands' and isinstance(v, np.ndarray) and v.ndim == 2:
            st_ = float(cfg.get('islands_step', 4.0))
            r0, r1 = int(np.floor((y0 - oy - m) / st_)), int(np.ceil((y0 - oy + size + m) / st_)) + 1
            c0, c1 = int(np.floor((x0 - ox - m) / st_)), int(np.ceil((x0 - ox + size + m) / st_)) + 1
            sub = v[max(0, r0):max(0, min(v.shape[0], r1)), max(0, c0):max(0, min(v.shape[1], c1))]
            parts.append((k, v.shape, (r0, r1, c0, c1), np.packbits(sub).tobytes()))
        elif isinstance(v, np.ndarray) and v.ndim == 2 and v.shape[1] >= 2 and np.issubdtype(v.dtype, np.number):
            r_ = np.abs(v[:, 2]) if v.shape[1] >= 3 else 0.0
            keep = np.zeros(len(v), bool)
            for bx0, by0, bx1, by1 in boxes:
                keep |= (v[:, 0] + r_ >= bx0) & (v[:, 0] - r_ <= bx1) & (v[:, 1] + r_ >= by0) & (v[:, 1] - r_ <= by1)
            parts.append((k, 'rows', v.shape[1], _lg_canon(v[keep])))
        elif isinstance(v, (list, tuple)):
            parts.append((k, 'items', _lg_canon([e for e in v if _lg_reaches(_lg_bbox(e), boxes)])))
        else:
            parts.append((k, _lg_canon(v)))
    return build_cache.digest(*parts)


_LG_RUN_DIGEST = {}


def code_reach(path, roots):
    """--paint-node-keys: the digest of the part of a module the painter can run -- the functions reachable from `roots`
    through names in their bodies, the module-level names they read (constants, tables, lambdas), and every import -- so a
    change to the builder-side functions of the same file (pieces, garths, vine plots ...) repaints nothing."""
    import ast
    import build_cache
    src = open(path, encoding='utf-8').read()
    tree = ast.parse(src)
    defs, assigns, imports = {}, {}, []
    for n in tree.body:
        if isinstance(n, (ast.FunctionDef, ast.ClassDef)):
            defs[n.name] = n
        elif isinstance(n, (ast.Assign, ast.AnnAssign)):
            for t in (n.targets if isinstance(n, ast.Assign) else [n.target]):
                for nm in ast.walk(t):
                    if isinstance(nm, ast.Name):
                        assigns.setdefault(nm.id, []).append(n)
        elif isinstance(n, (ast.Import, ast.ImportFrom)):
            imports.append(n)
    seen, todo, out = set(), list(roots), []
    while todo:
        nm = todo.pop()
        if nm in seen:
            continue
        seen.add(nm)
        nodes = ([defs[nm]] if nm in defs else []) + assigns.get(nm, [])
        for node in nodes:
            out.append(ast.get_source_segment(src, node) or ast.dump(node))
            todo += [x.id for x in ast.walk(node) if isinstance(x, ast.Name)]
    missing = [r for r in roots if r not in defs]
    if missing:
        raise SystemExit(f'--paint-node-keys: {os.path.basename(path)} has no {missing}')
    # a module imported inside a reachable function: its whole source counts (a sibling .py file; others are the library's)
    local = sorted({a.name.split('.')[0] for nm in seen if nm in defs for x in ast.walk(defs[nm]) if isinstance(x, ast.Import) for a in x.names}
                   | {x.module.split('.')[0] for nm in seen if nm in defs for x in ast.walk(defs[nm]) if isinstance(x, ast.ImportFrom) and x.module})
    sib = [os.path.join(os.path.dirname(os.path.abspath(path)), m + '.py') for m in local
           if os.path.exists(os.path.join(os.path.dirname(os.path.abspath(path)), m + '.py'))]
    return build_cache.digest(sorted(set(out)), [ast.dump(i) for i in imports], *([build_cache.code_of(*sib)] if sib else []))
# --ring-mask-meet N (S5, look-qa's D008 13-11, the hybrid lane's reading): paint_towns switches a mask role (town_blades,
# flora_boost, the tree roles) from the settlement's to the world's across the blend ring, and between T 0.5 and 0.999 gave
# NEITHER -- a band with no blades or boost all round every settlement (Sargot's 20-30 m 'plastic lawn' past its cut core).
# N = 1: for hybrid cores, N = 2: for every settlement, the blade masks no longer leave the band: a hybrid core's ring takes
# the world's from the core edge on (T > 0), any other settlement's meets at the ring's middle (the settlement's below T 0.5,
# the world's from it; masks can't blend). The tree roles keep the gap (no trees pressed to the walls).
# 0 (default): as before, byte for byte. A palette-key change when on.
RING_MASK_MEET = [0]
NATURE_WOODS = {}             # --nature-woods (R-122, dense woods): nature_woods.config(...); empty = off
HYBRID_TREE_BAND = {}         # --hybrid-village-trees (L2e): {village id: band} (hybrid_build.tree_band_paint); empty = off
FIELD_TEX = re.compile(r'plow|plough|furrow|tilled|tarla|crop|wheat|barley|vineyard', re.I)   # (Echarfurd's field: layer tarla, plowed_field_a_d)
SEA_FLOOR_PAINT = [False]  # --sea-floor-paint: the sea floor takes the beach band's culture paint (pebbles; sand on desert and steppe coasts), not bare soil
TREES_NOT_UNDER_SEA = [0.0]   # --trees-not-under-sea M: no tree role on ground under the sea + M (0: off). The painter's land reaches 1 m
                              # under the sea (land = Hs > sea - 1), so harbour and channel-side texels grew pines in the sea (V3, builds 63-65)
# --flora-fine-dry M (audit 11-27, land finding 5; default off): the last word on a node's tree roles, in _write_node after every
# painter step and overlay -- texel by texel on the node's own FINE heights (terrain_fine_<scene>, what the game draws; the B5
# gate's own sampling), no tree on ground under the sea + M or under the inland water's level + WATER_MARGIN. Step 4i tests a
# bilinear blend of coarse cells, which stands above the fine ground at a steep coast: rm89vc11 kept 622 tree texels in the
# water (coarse a median 0.44 m over the sea, fine 1.07 m under it). [M, fine dir] when on.
FLORA_FINE_DRY = []
TREE_LINE_OFF = 2.5    # m beyond the road's cleared corridor where the Empire highways' tree line stands
TREE_LINE_WIDTH = 3.0  # m: the band the tree line's trees fall in
TREE_RADIUS2 = 5000.0  # m^2 of forest per campaign-map tree (about 40 m radius at the 50x scale)
WEIGHT_LISTS_EXACT = [False]   # --weight-lists-exact
TERRAIN_LIST_LIMIT = 32   # registers t96 to t127
PALETTE_TEXTURE_BUDGET = [0.0]   # --palette-texture-budget-mb: the least useful textures per MB fold until a palette set's extras fit in any season; the build stops if they can't; 0 = no limit
REGION_FINE = [0.0]   # --region-fine-jitter: m of fine jitter on the region key, so region borders don't show the campaign map's 51 m cells as a stair; 0 = off
FLORA_SIDE_HOST_ZERO = [False]  # --flora-side-host-zero: with the side masks, an extra's host slot (field_wheat rides base_soil's) gets an
                                # all-zero flora mask in a node where none of its extras has coverage; without one the engine plants the
                                # slot's flora (the field wheat) by its weight map, on all the node's base soil: beaches, sea floor, bare
                                # ground (rm89v1 / v2: 5 of 36 nodes, B5's 290 + 184 texels of wheat on drowned land)
FLORA_SNAP = [False]  # --flora-snap (S5 flora gap fix 3): with the side masks, where the flora roles blend and none passes placement's 0.5 but they sum to it, the strongest takes the sum
NATIVE_STEP = [False]  # --native-step: convert() takes a native layer's flora where the engine places it, not by its visible weight (a palette-key change when on)
ROLE_BLADES = [False]  # --role-blades (S5 flora gap fix 4): short_grass carries native's Nord grass blades (a palette-key change when on)
FLORA_COUNT = [False]  # --flora-count-match: the conversion matches flora by instance count (density squared), not density (a palette-key change when on)
MEADOW_NATIVE = [False]  # --meadow-native: the meadow's sizes and kinds as the native green plains', flora_boost without dry_plant_i (MEADOW_NATIVE_OPT; a palette-key change when on)
# --palette-under-forest (the coordinator, 2026-11-03, from S1's B2 / C2 census: fp004's and fpt's eyes stood under a campaign
# forest overlay, whose floor replaced the tile's own grass, where the battle scene the game loads there is open grass with scattered
# trees): on tile ground under a campaign forest the tile's native layers stay and the forest adds its trees, except where its trees
# close the canopy -- their coverage over CANOPY_R m at CANOPY or more of a forest core's (the tree roles are calibrated to the native
# forest scenes' cores, so full coverage is a native forest's density) -- where the forest floor wins, as under native's own woods.
PALETTE_UNDER_FOREST = [False]
CANOPY, CANOPY_R = 0.6, 30.0
FLORA_PALETTE_RES = [129]  # --flora-palette-res N (R-155 gap 1): the per-node grass masks' side (flora_palettes.RES); 129 = 12.7 m blocks
FLORA_PALETTES_SPLIT = [0.0]  # --flora-palettes-split D: a list record denser than D written as several of the same instances (flora_palettes.write_records)
FLORA_PALETTES = [False]  # --flora-palettes (flora_palettes.py): on tile ground each native grass layer grows as its own slot, the flora roles step aside; with the side masks; a palette-key change when on
FLORA_SIDE = [False]  # --flora-side-masks (TERRAIN_PER_PLACE.md section 15): every scene layer textured, flora read from terrain_flora_masks_<world>.bin by TerrainFloraMasks.cs
PALETTE_LOOK = [4]    # of 16 slots, how many a palette node picks by what a fold would look like, not by area: a patch of grey rock before a fifth green (halves what changes visibly, for 1 point of exact ground)
LOOK_HUE = [2.0, 1.0]  # how much more red-green and yellow-blue count than lightness in the look distance (1, 1: plain sRGB distance); tan and green are close in sRGB but sit either side of R = G
LOOK_ROCK = [0.12]    # a further step between rock and anything else: by mean colour a grey rock field folded to brown soil, and the eye catches that first
LOOK_BUSY = [6.0]     # --look-busy: per unit of texture_busy, what folding to a blotchier texture costs in the look distance (0 = off). Mean colour can't see pattern: a calm grass went to a soil with big blots, and a 128 m border band showed its tile as a grid at 8.3 m. Whole map at 3256 m, 0 against 6: calm-to-blotchy bands 211 to 26, folded ground 0.58 % to 0.04 %; exact ground 91.2 % both, by diffuse 95.5 % to 95.4 %
TEX_BUSY = {}         # {texture: texture_busy}, set by the builder before it solves
SLOPE_CURVES = {}     # --slope-curves: {palette id: k}, a slope-alpha extra's weights w' = clip(0.5 + (w - 0.5) k) towards its native source's (slope_curves.py)
LOOK_SHADER = [True]  # --look-shader: a layer's colour as the terrain shader draws it (big-detail map, albedo factor by its mode); off = the diffuse times the albedo colour, whatever the mode
LOOK_SHINE = [0.0]    # --look-shine: the look distance's fourth axis, per unit of gloss (the specular map's G, the shader's specularity.y; layer_gloss). Albedo can't see shine: build 60 put native's earth (gloss 0.26) under road mud (0.43), near in albedo, and it drew cool grey against brown (99,104,98 for 67,70,56 at Sargot's market); 0 = off
LOOK_TEX, LOOK_ROLE, LOOK_PHYS = 0.04, 0.03, 0.02   # the palette solver's steps (mean colour distance, sRGB 0..1) for another texture, role, physics
PALETTE_BAND = 64.0    # m: inside a palette node, a texture its neighbour folds eases to that fold over this band, so both sides show the same at the line
PALETTE_HARD = [4]    # of 16 slots, how many a palette node may give so that its fields, roads and rock each have a texture of their own hue to fold to, however little ground they hold: hard-edged shapes show what they turned into (a brown field went blue-grey, a pink outcrop grey). Mini world: at most 3 a node, about 0.5 on average
HARD_TEX = re.compile(r'plowed|field|crop|farm', re.I)
HARD_ROLES = ('road', 'rock')
HARD_EXACT = [0]      # --hard-exact: 1 = a field or road takes one of PALETTE_HARD's slots for its own native material, whatever stands near it in colour (rock still only where nothing kept is near). Build 60 folded castle_EN3's plowed field to a soil the colour model called near; the furrows and the shine went. 2 = the same, but one road material per diffuse: build 62 gave 323 slots on 213 nodes to second materials of a road diffuse already kept (node 16,17: four of ground_roads_a_d), and the ground they crowded out folded onto the road
PALETTE_CORE = [0]    # --palette-core-slots: of 16 slots, how many go first (after the road) to the native textures of the settlement cores on the node (within each settlement's radius), most ground first: the player judges a town by its own streets (build 60's Sargot market showed road mud for native's earth)
PALETTE_CORE_MIN = [1e-4]    # --palette-core-min: the least core ground (share of the node) for a texture to take a core slot
PALETTE_OWN_ROCK = [0]       # --palette-own-rock: of 16 slots, how many go first (after the cores) to the settlements' own rock textures on the node (their whole own ground, the carried banks too), most ground first; 0 = off
PALETTE_OWN_ROCK_MIN = [2e-4]   # --palette-own-rock-min: the least own rock (share of the node) for a texture to take one of those slots
PALETTE_SPLAT_MEAN = [False]    # --palette-splat-mean: extras with a splatting map written with its native mean as an albedo factor (terrain_materials.drawn; D033's black ground)
OWN_ROCK_PICKS = {}             # (the last solve's own-rock slots per node, for the builder's log line)
PALETTE_PLAN_ONLY = [False]     # --palette-plan-only: stop after the palette solve and the weight-list check
PALETTE_CORE_WEIGHT = [1.0]  # --palette-core-weight: how much more a settlement core's ground counts than the rest when a palette node ranks its textures by area (1 = the same)
NO_ROAD_FOLD = [0]    # --palette-no-road-fold: 1 = ground of any other role never folds onto a road's texture (the road role's, which every palette keeps first, or a native road layer's), in a node or a border's band; 2 = in a node only, a band may still ease to a road both sides keep. Build 62 folded native pebbles and soil onto ground_roads_a_d where a node had no slot for them: ruts over open hills, 4.6 km2 of off-road land drawn mostly as road
NO_ROAD_STEP = 10.0     # (the look-distance step that bars it: more than any real distance, so a road stands in only where a node keeps nothing else)
NEVER_BARE = [0.0]    # --ground-never-bare C (audit 12-01 VIS-3, R155 notes 3c; 0 = off): with --flora-side-masks, a last pass in the node writer: a land texel of tile ground that is not road, water, beach, steep rock, forest floor, a settlement's own half (T < 0.5), a land-growth field, nor already carrying small flora (roles or grass lists), gets short_grass in natural clumps of NEVER_BARE_CLUMP m covering C of it. vc14: d078_v7_houses 100 % bare to 80 m (base_soil, a town ring's flora-free band), abbey_V3_track 99 % (pasture texture, the tile's lists empty there)
NEVER_BARE_CLUMP = 8.0
WAYS_KEEP_COVER, WAYS_KEEP_MARGIN = 0.2, 1.5   # (never-bare and the patches: off any way cover from 0.2 and every way's core, + 1.5 m)
NEVER_BARE_MIN = 0.05   # (small flora under this, roles summed 0..1 and no grass list on, is bare)
NEVER_BARE_STATS = {}   # (the last node's counts, for the log: bare texels found, given grass, skipped for want of a short_grass slot)


FAR_TINT = [0.0]      # --ground-far-tint A (audit 12-01 VIS-1, R155 notes 3c; 0 = off): past ~130 m no flora is drawn and a grassy hill shows its soil textures as tan-and-green blots. In a palette node, where small flora (roles, grass lists, --ground-never-bare's grass) covers the ground, A of each soil-like kept texture's weight (FAR_TINT_SOIL by diffuse, not road, field, settlement or rock) goes to the node's grass texture, in proportion to the cover, on the ground --ground-never-bare may grass (needs it on)
FAR_TINT_SOIL = re.compile(r'soil|earth|dirt|mud', re.I)     # (never a diffuse with 'grass' in it: ground_grass_soil is grass_flat's own; dry grass stays tan)
FAR_TINT_NOT = re.compile(r'grass|road|plowed|field|crop|farm|rock|cliff|stone|sand|beach|snow|manure|straw|forest|leaf', re.I)


def far_tint_ids(ids, id_info):
    """--ground-far-tint: dict(soil: the soil-like kept ids, grass: the id they tint to) of a palette node. The grass id is the
    grass_flat role's own texture if the node keeps it, else the first kept green-grass diffuse (not dry grass); None: no tint."""
    tex = lambda i: str(id_info[i].get('tex', ''))
    grass = [i for i in ids if id_info[i].get('role') == 'grass_flat']
    if not grass:
        grass = [i for i in ids if re.search(r'grass', tex(i), re.I) and not re.search(r'dry|steppe|desert|snow', tex(i), re.I)]
    g = grass[0] if grass else None
    soil = [i for i in ids if i != g and FAR_TINT_SOIL.search(tex(i)) and not FAR_TINT_NOT.search(tex(i))
            and id_info[i].get('role') not in ('road', 'road_paved', 'settlement', 'rock')]
    return dict(soil=soil, grass=g)


def far_tint(cov, chans_soil, chan_grass, flora, ok):
    """--ground-far-tint, in place on a palette node's channels: FAR_TINT[0] x the small flora cover (0..1) of each soil channel's weight
    moves to the grass channel, only where ok. Returns the weight moved (summed)."""
    a = (FAR_TINT[0] * np.clip(flora, 0.0, 1.0) * ok).astype(np.float32)
    moved = 0.0
    for c in chans_soil:
        m_ = cov[c] * a
        cov[c] -= m_
        cov[chan_grass] += m_
        moved += float(m_.sum())
    return moved


GROUND_PATCHES = [0.0]   # --ground-patches S (R-155 gap 1b; the idea of Bloc's ProceduralScenes 1.0.2 detail overlays, credited, our own fields and numbers; 0 = off): in a palette node, on ground --ground-never-bare's mask allows, the green-grass host textures give weight to the node's own kept soil, stony grass, mud and dry grass in metre-scale patches gathered over ~50 m, by our wetness (hollows, water nearness), slope, crests and south-facing; S scales every kind's top weight. Native's luma variation under 12 m was 2-7x ours in 5 of 6 R-155 pairs
# kind: (diffuse pattern, top weight, clump m, seed)
PATCH_KINDS = {'soil': (re.compile(r'soil|earth|dirt', re.I), 0.40, 6.0, 211),
               'stony': (re.compile(r'grass_rock|grass_stone|stony|rocky|pebble|gravel', re.I), 0.50, 5.0, 223),
               'mud': (re.compile(r'mud', re.I), 0.45, 7.0, 227),
               'dry': (re.compile(r'drygrass|dry_grass', re.I), 0.30, 8.0, 229)}
PATCH_NOT = re.compile(r'road|plowed|field|crop|farm|cliff|sand|beach|snow|manure|straw|forest|leaf|desert', re.I)
PATCH_GATHER = 50.0      # m: the noise that gathers the patches (where they crowd, where the sward is clean)
PATCH_MAX = 0.8          # of a texel's host weight at most given to all kinds together


def patch_fields(P, X, Y, Hs, slope, lap, sea):
    """--ground-patches: dict(p_slope deg, p_wet 0..1 from hollows and water nearness, p_crest 0..1 convex ground, p_south 0..1
    south-facing) on the painter's grid, from what it reads (heights, slope, the 40 m hollows lap, the water levels)."""
    step = float(abs(X[0, 1] - X[0, 0])) if X.shape[1] > 1 else 1.0
    near = Hs < sea + 1.5
    if P.W is not None:
        ny_, nx_ = P.W.shape
        ii = np.clip(np.round((Y - P.cy0) / P.sp).astype(np.int64), 0, ny_ - 1)
        jj = np.clip(np.round((X - P.cx0) / P.sp).astype(np.int64), 0, nx_ - 1)
        wl = np.asarray(P.W)[ii, jj]
        near = near | ((wl > -1e8) & (Hs < wl + 2.0))
    wnear = np.clip(box_blur(near.astype(np.float32), max(1, int(round(20.0 / step)))) * 3.0, 0.0, 1.0)
    lap = np.asarray(lap, np.float32)
    wet = np.clip(0.55 * np.clip(lap / 1.5, 0.0, 1.0) + 0.7 * wnear, 0.0, 1.0).astype(np.float32)
    gy, gx = np.gradient(np.asarray(Hs, np.float32), step)
    g = np.hypot(gx, gy)
    south = (np.clip(gy / np.maximum(g, 1e-6), 0.0, 1.0) * np.clip(np.asarray(slope, np.float32) / 10.0, 0.0, 1.0)).astype(np.float32)
    return dict(p_slope=np.asarray(slope, np.float32), p_wet=wet, p_crest=np.clip(-lap / 1.0, 0.0, 1.0).astype(np.float32), p_south=south)


def patch_ids(ids, id_info):
    """--ground-patches: dict(hosts: the node's kept green-grass ids, kinds: {kind: the first kept id of that kind}) -- only textures
    the node already holds (no new slots, no fold: the abbey cobbles, R155 3f)."""
    tex = lambda i: str(id_info[i].get('tex', ''))
    role = lambda i: id_info[i].get('role')
    stony = PATCH_KINDS['stony'][0]
    hosts = [i for i in ids if (role(i) == 'grass_flat' or re.search('grass', tex(i), re.I)) and not stony.search(tex(i))
             and not re.search(r'dry|steppe|desert|snow', tex(i), re.I) and role(i) not in ('road', 'road_paved', 'settlement')]
    kinds = {}
    for k, (pat, _, _, _) in PATCH_KINDS.items():
        for i in ids:
            if i in hosts or role(i) in ('road', 'road_paved', 'settlement', 'rock'):
                continue
            if pat.search(tex(i)) and not PATCH_NOT.search(tex(i)) and (k == 'stony' or not (k != 'dry' and re.search('grass', tex(i), re.I))):
                kinds[k] = i
                break
    return dict(hosts=hosts, kinds=kinds)


def patch_weights(f, X, Y, scale):
    """--ground-patches: {kind: weight 0..1 of the host weight it takes} from the fields f (patch_fields) and the noise: each kind's
    condition (soil where not wet, more on south slopes; stony on 8-30 deg banks and crests; mud where wet; dry grass on dry
    south-facing crests) times metre-scale clumps gathered over PATCH_GATHER m; at most PATCH_MAX together."""
    wet, sl, cr, so = f['p_wet'], f['p_slope'], f['p_crest'], f['p_south']
    cond = {'soil': np.clip((0.8 - wet) / 0.1, 0, 1) * (0.6 + 0.4 * so),
            'stony': np.clip(0.7 * np.clip((sl - 8) / 4, 0, 1) * np.clip((30 - sl) / 4, 0, 1) + 0.6 * cr, 0, 1),
            'mud': np.clip((wet - 0.45) / 0.15, 0, 1),
            'dry': np.clip((0.4 - wet) / 0.1, 0, 1) * so * np.maximum(cr, 0.3)}
    out = {}
    for k, (_, top, clump, seed) in PATCH_KINDS.items():
        g = vnoise(X, Y, PATCH_GATHER, seed + 1)
        c = fbm(X, Y, clump, seed, octaves=2)
        p = np.clip((c * (0.5 + g) - 0.62) / 0.08, 0.0, 1.0)
        out[k] = (top * scale * cond[k] * p).astype(np.float32)
    tot = sum(out.values())
    over = tot > PATCH_MAX
    if over.any():
        f_ = np.where(over, PATCH_MAX / np.maximum(tot, 1e-6), 1.0)
        out = {k: v * f_ for k, v in out.items()}
    return out


def ground_patches(cov, host_chans, kind_chans, weights, ok):
    """--ground-patches, in place: where ok, each kind's channel takes weights[kind] x the texel's host weight; the hosts give it up in
    proportion. Returns {kind: weight moved (summed)}. Weight only moves."""
    host = sum(cov[c] for c in host_chans)
    take = np.zeros(host.shape, np.float32)
    moved = {}
    for k, c in kind_chans.items():
        m_ = weights[k] * host * ok
        cov[c] += m_
        take += m_
        moved[k] = float(m_.sum())
    keep = np.where(host > 1e-6, 1.0 - take / np.maximum(host, 1e-6), 1.0)
    for c in host_chans:
        cov[c] *= keep
    return moved


def lg_field_mask(X, Y, cfg):
    """--ground-never-bare: where land growth lays field furlongs (their strips, ploughed or sown; their balks too), read with land
    growth's own lookups (land_growth_build._tables, land_growth_fields.furlong_of / lookup / field_mask) without its painting."""
    import land_growth_build as lgb
    import land_growth_fields as lgf_
    lu, tab = lgb._tables(cfg)
    fi, fj = lgf_.furlong_of(X - cfg['cx0'], Y - cfg['cy0'])
    return np.asarray(lgf_.field_mask(tab, lgf_.lookup(tab, fi, fj)), bool)


def never_bare(small, lists_on, ok, X, Y, seed=97):
    """--ground-never-bare: (the short_grass weight 0..1 to add, the bare mask) for a node. small: the small flora roles' summed
    coverage; lists_on: where a grass list is on (or None); ok: where bare ground may take grass (land, off road / water / rock /
    forest floor / a settlement's own half / fields). Clumps of NEVER_BARE_CLUMP m over NEVER_BARE[0] of the bare ground, soft-edged."""
    bare = ok & (small < NEVER_BARE_MIN)
    if lists_on is not None:
        bare &= ~lists_on
    if not bare.any():
        return np.zeros(small.shape, np.float32), bare
    q = noise_cdf(vnoise(X, Y, NEVER_BARE_CLUMP, seed), 1)
    w = np.clip((NEVER_BARE[0] - q) / 0.12 + 0.5, 0.0, 1.0).astype(np.float32)
    return np.where(bare, w, 0.0).astype(np.float32), bare
# --road-paint-tiers (D067, 2026-11-25): roads, tracks and footpaths painted at their true widths with the carriageway at full
# weight, so the road is the top of the stack there (every role above it, grass and forest floor included, goes to 0) and the
# flora on it goes; a worn margin either side; a verge where the tall flora (meadow grass, the boost's dry plants and shrubs)
# turns to short grass. rm89vc6 measured the old strips at 0.46 coverage on a T2's centre and 0.08 on a T3's under the 6.36 m
# texel, with grass on both carriageways. Off (0): ROAD_STRIPS as before.
ROAD_TIERS = [0]
# kind: (carriageway half m, its weight, worn margin half m, the margin's weight, verge half m, noise floor of the weight,
# the flora the verge keeps: with the palettes' flora masks, the flora's density there x this -- trodden and grazed)
WAYS = {'highway': (3.5, 1.0, 4.5, 0.6, 6.5, 1.0, 0.6),
        'road': (2.25, 1.0, 3.5, 0.55, 5.5, 1.0, 0.6),
        'track': (1.3, 0.85, 2.05, 0.4, 3.0, 0.9, 0.4),   # (0.4: the D067 proof's ruin track was ~40 % hidden by the verge's tufts at 1.0)
        'footpath': (0.8, 0.8, 0.8, 0.0, 2.0, 0.75, 0.7)}   # (1.1 m at 0.6 reached 0.43 at 1.59 m texels and did not read: D067 proof)
# --way-cover-strong (D067 b, 11-26): rm89vc8 in game: tracks and footpaths read faint. At their vertices outside settlements
# their road coverage was 0.58 and 0.44, grass_flat (the slot above the road) keeping 0.2-0.3 of the ground step 4f leaves
# under a cover of 0.85 (a track) or 0.6-0.8 (a footpath: weight 0.8 times a 0.75..1 noise). On: both carriageways at full
# weight and the footpath's noise floor 0.9, so 4f thins the ground under them to (nearly) nothing. Applied to WAYS by the builder.
WAYS_STRONG = {'track': (1.3, 1.0, 2.05, 0.5, 3.0, 0.9, 0.4),
               'footpath': (1.1, 1.0, 1.1, 0.0, 2.3, 0.9, 0.7)}   # (2.2 m: a 1.6 m stroke is one 1.59 m texel and paints 0.25-1.0 by where it falls; fix proof 11-26 lg_877 0.55)
# --track-two-lines (road phase 2, with --road-ruts): a track painted light (0.35, no worn margin, the verge's grass mostly kept), so its
# middle stays a grass crown between the two wheel lines RoadRuts lays (kcd2_refs 07: two bare lines in the grass, not a brown strip).
WAYS_TWO_LINES = {'track': (1.3, 0.35, 1.3, 0.0, 3.0, 0.9, 0.7)}
# --road-readable (R-154 step 2, the user on rm89p17 in play 12-02: "still don't think roads are clear enough"): ways by rank, wide
# and full enough to read from horseback at 50-250 m: a road 5.5 m of packed dirt at full weight with a trodden margin to 7.5 m, a
# lane its own 3 m way (was painted as a track), a track a worn 1.9 m strip under its wheel ruts (not the two-lines' light 0.35);
# every verge thinned to the rough grass the fringe lines (road_kit.fringe also on lanes and tracks). After --way-cover-strong and
# --track-two-lines in the builder, so it wins.
ROAD_READABLE = [False]
WAYS_READABLE = {'road': (2.75, 1.0, 3.75, 0.6, 6.0, 1.0, 0.6),
                 'lane': (1.5, 1.0, 2.25, 0.5, 3.75, 0.9, 0.5),
                 'track': (0.95, 0.8, 1.4, 0.35, 2.6, 0.9, 0.5)}
READABLE_FRINGE_KINDS = ('lane', 'track')
PAVE_GATES = []       # --road-kit-place: [(x, y)] map metres, the Imperial towns' gates; an Imperial road or highway is paved (road_paved) within PAVE_REACH of one
PAVE_REACH = 1000.0   # m (road_kits.tsv: 'within 1000 m of a town gate')
ROAD_EDGES = [False]   # --road-edges (R-154, the Relay 12-03; the user: "there isn't really a clear road system"): clean junctions (each
# way's carriageway only within JUNCTION_R m of a cluster of 3+ way ends, never-bare's guard one texel there), a short trodden margin and
# no verge thinning (WAYS_EDGES), and a dense, broken, region-appropriate rough fringe at the carriageway's edge (EDGE_FRINGE_*)
# (the verge half reaches 2-3 m past the margin: the fringe band, margin to verge + road_kit.FRINGE_OUT, must be two 1.59 m weight
# texels wide or it vanishes in the paint -- p17f had it 1 m wide and road_verge fell from 0.1 % of the map to 0.0 %; with keep 1.0
# the verge thins nothing, it only turns the meadow's tall grass short under the fringe)
WAYS_EDGES = {'highway': (3.5, 1.0, 4.0, 0.6, 7.0, 1.0, 1.0),
              'road': (2.25, 1.0, 2.75, 0.6, 6.0, 1.0, 1.0),
              'lane': (1.5, 1.0, 2.0, 0.5, 4.5, 0.9, 1.0),
              'track': (0.95, 0.8, 1.45, 0.35, 3.75, 0.9, 1.0)}
# (p17g, the first world where the fringe reached the ground: it stood from the first texel past the road texture -- the ways' cover
# under 0.5 on 1.59 m texels is the carriageway's own edge -- and its 1.3-1.9 m grass closed roads to a wheel strip. A trodden
# shoulder EDGE_SHOULDER m past the worn margin now stays clear of the fringe and of never-bare's grass; the verge halves above
# keep the band past it 2.3-3.3 m)
EDGE_SHOULDER = 1.0
JUNCTION_ENDS, JUNCTION_CLUSTER, JUNCTION_R = 3, 20.0, 18.0
EDGE_FRINGE_SHARE, EDGE_FRINGE_GAP, EDGE_FRINGE_GAP_SHARE = 0.85, 45.0, 0.12   # the fringe's share of the edge; its natural breaks
# (a slow noise: m wavelength, share of the edge), the short runs' noise (road_kit.FRINGE_RUN) taking the rest to the share
EDGE_KIND_RUN, EDGE_REGION_SHARE, EDGE_WEIGHT_MIN = 5.0, 0.45, 0.7   # the kinds change every few m: the region's own grass on
# 45 % of the fringe (meadow_grass where it is damp, dry_grass where it is dry), the verge's tall mix on the rest; each tuft's weight
# (its density) 0.7..1 by a third noise, so the heights and gaps vary along the edge too
EDGE_SIZE = 1.25   # the road_verge role's mesh sizes x this (a palette-key change, 'road_edges'): 1.3-1.9 m for the tall seeding grass


def apply_road_edges():
    """--road-edges: the road_verge role's meshes EDGE_SIZE larger (once)."""
    opt = ROAD_VERGE_DEF['opt']
    if opt.get('road_edges'):
        return
    opt['meshes_extra'] = [m[:3] + (round(m[3] * EDGE_SIZE, 3), round(m[4] * EDGE_SIZE, 3)) + m[5:] for m in opt['meshes_extra']]
    opt['road_edges'] = True


def edge_fringe(band, cover, land, run, gap, kind_noise, weight_noise, wet, dry, shoulder=None):
    """--road-edges: the fringe's tufts (bool), the region's grass among them (bool) and each tuft's weight. band = the fringe's
    stroke (0..1), cover = the ways' summed cover, land = bool, run / gap / kind_noise / weight_noise = 0..1 uniform fields (the
    short runs, the slow breaks, the kind and the weight), wet / dry = the stroke of a damp / dry region's way (0..1)."""
    run_share = min(1.0, EDGE_FRINGE_SHARE / (1.0 - EDGE_FRINGE_GAP_SHARE))
    eff = np.where(np.asarray(gap) >= EDGE_FRINGE_GAP_SHARE, np.asarray(run) * (road_kit.FRINGE_SHARE / run_share), 1.0)
    fm = road_kit.fringe(band, cover, land, eff)
    if shoulder is not None:
        fm &= ~(np.asarray(shoulder) > 0.5)   # (the trodden shoulder past the margin: no fringe on it)
    region = fm & (np.asarray(kind_noise) < EDGE_REGION_SHARE) & ((np.asarray(wet) > 0.5) | (np.asarray(dry) > 0.5))
    w = (EDGE_WEIGHT_MIN + (1.0 - EDGE_WEIGHT_MIN) * np.asarray(weight_noise)).astype(np.float32)
    return fm, region, w
EDGE_WET = ('battania', 'sturgia', 'nord')        # the fringe with lush meadow grass in it
EDGE_DRY = ('empire', 'aserai', 'khuzait')         # dry grass in place of the verge's tall green growth


def placed_sums(v, texels):
    """A node's placing layers' output for the build log's 'placed layers' line (placed_gate.py fails a build whose switch is on
    and whose layer came out empty): shares of the node's texels (the flora extras are in the coverage sums already)."""
    out = {}
    v = v or {}
    if v.get('fringe_region') is not None:
        out['fringe_region'] = float(np.mean(v['fringe_region']))
    if NEVER_BARE[0] > 0 and NEVER_BARE_STATS.get('texels'):
        out['never_bare_grass'] = NEVER_BARE_STATS.get('grass', 0) / NEVER_BARE_STATS['texels']
        if 'patches' in NEVER_BARE_STATS:
            out['ground_patches'] = sum(NEVER_BARE_STATS['patches'].values()) / max(texels, 1)
        if 'bank' in NEVER_BARE_STATS:
            out['bank_band'] = sum(NEVER_BARE_STATS['bank'].values()) / max(texels, 1)
    return out


def place_flora(v, mask):
    """A flora layer we place on tile ground (the road fringe, the reed beds): its texels off the flora palettes' keep, where
    _write_node zeroes every flora role and extra for the native layers' own slots (see Painter._palette_keep)."""
    m = np.asarray(mask, bool)
    v['placed'] = m if v.get('placed') is None else (v['placed'] | m)


def junction_centres(roads):
    """--road-edges: the centres of clusters of JUNCTION_ENDS or more way ends within JUNCTION_CLUSTER m (map metres)."""
    ends = np.array([p for r in roads if len(r['pts']) >= 2 for p in (r['pts'][0], r['pts'][-1])], np.float64).reshape(-1, 2)
    if not len(ends):
        return np.zeros((0, 2))
    cell = {}
    for i, (x, y) in enumerate(ends):
        cell.setdefault((int(x // JUNCTION_CLUSTER), int(y // JUNCTION_CLUSTER)), []).append(i)
    out, used = [], np.zeros(len(ends), bool)
    for i, (x, y) in enumerate(ends):
        if used[i]:
            continue
        cx, cy = int(x // JUNCTION_CLUSTER), int(y // JUNCTION_CLUSTER)
        near = [j for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in cell.get((cx + dx, cy + dy), ())
                if not used[j] and math.hypot(ends[j, 0] - x, ends[j, 1] - y) <= JUNCTION_CLUSTER]
        if len(near) >= JUNCTION_ENDS:
            used[near] = True
            out.append(ends[near].mean(0))
    return np.array(out, np.float64).reshape(-1, 2)


def runs_off(pts, centres, r):
    """--road-edges: the runs of a way's points (map metres) farther than r from every centre."""
    p = np.asarray(pts, np.float64)
    if not len(centres):
        return [p]
    if len(p) > 1:
        # (resampled every 2 m: a way's vertices can lie far apart, and a run is cut where it enters the disc, not at a vertex)
        seg = np.hypot(*np.diff(p, axis=0).T)
        t = np.concatenate([[0.0], np.cumsum(seg)])
        tt = np.union1d(t, np.arange(0.0, t[-1], 2.0))
        p = np.stack([np.interp(tt, t, p[:, 0]), np.interp(tt, t, p[:, 1])], 1)
    far = np.hypot(p[:, None, 0] - centres[None, :, 0], p[:, None, 1] - centres[None, :, 1]).min(1) > r
    out, i = [], 0
    while i < len(p):
        if not far[i]:
            i += 1
            continue
        j = i
        while j + 1 < len(p) and far[j + 1]:
            j += 1
        if j > i:
            out.append(p[i:j + 1])
        i = j + 1
    return out


ROAD_OVER_OUTSKIRTS = [False]   # --road-over-outskirts (R-154; the Relay 12-02, option b): with --road-through-settlements and --road-gate-join, our ways laid on over a settlement window's own ground outside its core (+ OUTSKIRT_START), eased in over OUTSKIRT_FADE m; the core keeps native's streets -- AIMED AT A READER ARTEFACT (12-03): the 'town ground covers the road' / 'bare apron' readings came from paint.Paint's V, flora placement visibility, not texture; the raw weights show our road at full there (a junction plaza). Leave off; remove at the next cleanup if nothing uses it
OUTSKIRT_START, OUTSKIRT_FADE = 20.0, 40.0   # (also --never-bare-outskirts)
BANK_EDGE = [False]   # --bank-edge (D145, the Relay 12-03): at the inland water's edge a wet band (the node's own mud, else stony grass, else
# soil: BANK_SHARE of the land's weight) BANK_BAND m out from the water plane's edge, reed beds in places only, and countryside's bank
# stones in irregular clusters instead of its 12 m rhythm; off fords, bridges and settlements
BANK_BAND, BANK_SHARE, BANK_MAX_SLOPE = 1.2, 0.85, 30.0
BANK_REED_GAP, BANK_REED_SHARE = 60.0, 0.55   # m wavelength, share of the edge where a reed bed may stand


def bank_band(under, ok, texel):
    """--bank-edge: the land within BANK_BAND m of the water (under), at least one texel, where ok."""
    n = max(1, int(round(BANK_BAND / max(texel, 1e-3))))
    g = under.copy()
    for _ in range(n):
        h = g.copy()
        h[1:] |= g[:-1]; h[:-1] |= g[1:]; h[:, 1:] |= g[:, :-1]; h[:, :-1] |= g[:, 1:]
        g = h
    return g & ~under & ok


def bank_ids(ids, id_info):
    """--bank-edge: dict(target: the node's kept mud, else stony grass, else soil id; hosts: its green grasses and other soils)."""
    pi = patch_ids(ids, id_info)
    k = pi['kinds']
    tgt = k.get('mud') or k.get('stony') or k.get('soil')
    soils = [i for i in ids if i != tgt and PATCH_KINDS['soil'][0].search(str(id_info[i].get('tex', '')))
             and not PATCH_NOT.search(str(id_info[i].get('tex', ''))) and id_info[i].get('role') not in ('road', 'road_paved', 'settlement', 'rock')]
    return dict(target=tgt, hosts=[i for i in pi['hosts'] if i != tgt] + soils)


NEVER_BARE_OUTSKIRTS = [False]   # --never-bare-outskirts (R-154, the Relay 12-03: p17d's Sargot shots, a wide dirt apron on both sides of the road): never-bare's grass and the road's rough verge on a settlement's own ground past its core, off the town's own paths, paving, fields and yards -- PROVEN in game 12-03 (run 20261203_035123, fork_V1_node38: grass back round the track by Sargot where vc17 / p17d had a bare apron); the junction plaza at d067b is lever (1), --road-edges
TOWN_OWN_TEX = re.compile(r'road|path|paving|paved|cobble|stone_floor|street|plow|plough|tarla|field|crop|garden|straw|manure|earth|soil_b|mud', re.I)   # m past a core's radius where our way starts to show, and over which it comes to full


def outskirt_weight(X, Y, cores):
    """--road-over-outskirts: 0 inside every core's radius + OUTSKIRT_START, rising (smoothstep) to 1 over OUTSKIRT_FADE m."""
    w = np.ones(np.shape(X), np.float32)
    for cx, cy, r in cores:
        d = np.hypot(np.asarray(X) - cx, np.asarray(Y) - cy) - r - OUTSKIRT_START
        s = np.clip(d / OUTSKIRT_FADE, 0.0, 1.0)
        w = np.minimum(w, (s * s * (3 - 2 * s)).astype(np.float32))
    return w


ROAD_TREE_LINE = [False]   # --road-tree-line (R-154, the Relay 12-02: a tree-lined highway reads from far away): the Empire highways' roadside rows (road_mask's tree_line), which never fired before -- the painter's road dicts carried no culture -- and the tile-tree overlay would have cleared them


def pave_runs(pts):
    """--road-kit-place: the runs of a way's points (map metres) within PAVE_REACH of an Imperial gate, each with its next point."""
    p = np.asarray(pts, np.float64)
    if not PAVE_GATES or len(p) < 2:
        return []
    g = np.asarray(PAVE_GATES, np.float64)
    near = (np.hypot(p[:, None, 0] - g[None, :, 0], p[:, None, 1] - g[None, :, 1]).min(1) <= PAVE_REACH)
    out, i = [], 0
    while i < len(p):
        if not near[i]:
            i += 1
            continue
        j = i
        while j + 1 < len(p) and near[j + 1]:
            j += 1
        run = p[max(0, i - 1):min(len(p), j + 2)]
        if len(run) >= 2:
            out.append(run)
        i = j + 1
    return out
# --road-through-settlements (D067 c, 11-26): the painter's step 4g (paint_towns) lays each settlement's own harvested ground
# over its window -- its outer reach and blend ring -- after the roads (4f), so our roads stop where a window begins: rm89vc8's
# Sargot gate approach had 0.00 road weight on four T2 roads within 150 m of the gate, in vc7 as well; the user rode out of
# Sargot and "didn't see any roads". On: 4f's road cover is laid again after 4g wherever a window put its ground (T < 1),
# except inside a walled settlement's keep (a town's or castle's disc reaching ROAD_KEEP_SHARE of the way from its centre to
# its gate), so the native town paving stays and our roads run up to the gate.
SETTLE_ROADS = [0]
ROAD_KEEP_SHARE = 0.95
# --road-gate-join (S5 11-29, road_gates.py, roadmap/S5_ROADS_TO_GATES.md; needs SETTLE_ROADS): our roads join each settlement's own
# native way where it leaves its own ground (painted joins in the painter's road list), and the relay lays ours again only where
# T > 0 -- the blend ring and beyond, eased in by road_gates.relay_weight -- never on a settlement's own ground (the keeps go).
GATE_JOIN = [0]
# --way-no-bush (S5 11-29, way_bush.py; R-132 rule R4): no bushes or tall clumps on a way's carriageway -- each way's no-bush band
# (R4's carriageway + a margin) loses its bush-bearing roles after 4g, never on a settlement's own ground.
WAY_NO_BUSH = [0]
GATE_RECORDS = []     # --road-gate-join: (settlement, 'exit' | 'join', main, x, y, dist, pts) map metres, for road_gates_<world>.tsv
# --road-surface SCENE:LAYER (road phase 2, D067 reopened 11-26): the road role's native layer. battle_terrain_018's 'yol' is
# ground_roads_a_d: pale, stony, rocks scattered on it -- the user on rm89vc8's road shots: "don't really show as roads, just
# areas where there's not wheat". The trodden earth of KCD2's roads is native's ground_mud_b_d: warm, with dry crusts, unlike the
# plough's ground_soil_b_d; full diffuse / normal / specular / height maps (battle_terrain_005 'default_2', soil; battania_village_h
# 'road', mud). Not ground_path_d: dark humus, a forest path (assets-hunt 11-26). None: battle_terrain_018 'yol' as before.
ROAD_SURFACE = [None]
ROAD_SURFACE_MATCH = [None]   # --road-surface-match-flags SCENE:LAYER (the Relay 12-03): the --road-surface layer takes that native
# layer's blend flags (is_mesh_blend_layer, use_transparency_of_ground_slope / _diffuse_alpha) -- the road layer of the world it is
# judged against (p17f: battle_terrain_005:default_2) -- so a colour trial changes the colour only
ROAD_SURFACE_FLAGS = ('is_mesh_blend_layer', 'use_transparency_of_ground_slope', 'use_transparency_of_diffuse_alpha')


def _match_flags_block(xml, base_xml, names):
    for n in names:
        m = re.search(r'\b%s="([^"]*)"' % n, base_xml)
        if m:
            xml = re.sub(r'\b%s="[^"]*"' % n, '%s="%s"' % (n, m.group(1)), xml)
        m = re.search(r'name="%s" value="([^"]*)"' % n, base_xml)
        if m:
            xml = re.sub(r'name="%s" value="[^"]*"' % n, 'name="%s" value="%s"' % (n, m.group(1)), xml)
    return xml


def match_layer_flags(xml, base_xml, names=ROAD_SURFACE_FLAGS):
    """xml with each named blend flag set to base_xml's value, season by season (a native layer's seasons differ: default_2 is a
    mesh-blend layer in summer, fall and spring, mud_foodsteps in winter and spring): attributes (name="v") and parameter rows
    (name="n" value="v"). A season base_xml lacks keeps its own flags."""
    for season in ('summer', 'fall', 'winter', 'spring'):
        mb, mx = _season_block(base_xml, season), _season_block(xml, season)
        if mb and mx:
            xml = xml[:mx.start()] + _match_flags_block(mx.group(0), mb.group(0), names) + xml[mx.end():]
    return xml
# --road-edge-break A (road phase 2; relay on proof sheet 1: "edges are ruler-straight"): the road cover's soft edge moved by A x a
# ~4 m noise (A 1.2: up to +-0.3 at the half-covered texels), so grass tufts and patches bleed into the carriageway. 0 = off.
ROAD_EDGE_BREAK = [0.0]


def gate_join_roads(towns, scene_obj_dirs, roads, log=print):
    """--road-gate-join: each settlement's native way exits (road_gates.exits, from its own scene ground as 4g reads it) joined to
    our nearest road: painted ways appended to the painter's road list only. Logged per settlement; the joins also go to
    road_gates_<scene>.tsv by the caller's flag file (write_gate_joins)."""
    import road_gates as rg
    out, n_ex = [], 0
    del GATE_RECORDS[:]
    for t in towns or ():
        if getattr(t, 'kind', None) == 'hideout' or getattr(t, 'h', None) is None:
            continue
        try:
            g = gl.scene_ground(t.scene, scene_obj_dirs, t.h, t.spacing, keep_flora=True)
        except Exception as ex:
            log(f'road gate join: {t.id}: ground not read ({type(ex).__name__}: {ex})')
            continue
        if g is None or not len(g['weights']):
            continue
        W = rg.way_weight(g['weights'], rg.way_layers(g['layers']))
        sg = getattr(t, 'scene_gate', None)
        if sg is None and getattr(t, 'gate_world', None) is not None:
            sg = tuple(float(v) for v in t.to_scene(np.float64(t.gate_world[0]), np.float64(t.gate_world[1])))
        cx, cy = float(t.center[0]), float(t.center[1])
        outer_ = lambda th: float(t.outer_at_scene(cx + math.cos(th), cy + math.sin(th)))  # noqa: E731
        ex = rg.exits(W, g['spacing'], (cx, cy), outer_, gate=(float(sg[0]), float(sg[1])) if sg is not None else None) if W is not None else []
        gb = math.atan2(float(sg[1]) - cy, float(sg[0]) - cx) if sg is not None else 0.0
        ch = rg.choose(ex, gb)
        if not ch:
            # (no way layer named in its own ground, or none crossing its edge: our road comes to its gate's side)
            ch = [rg.gate_side_exit((cx, cy), outer_, gb)]
            log(f'road gate join: {t.id} ({t.scene}): ' + ('no way layer in its own ground' if W is None else 'no native way crosses its edge')
                + ': joined on the gate\'s side')
        n_ex += len(ex)
        th_ = float(getattr(t, 'theta', 0.0))
        ew = []
        for e in ch:
            wx, wy = (float(v) for v in t.to_world(np.float64(e['x']), np.float64(e['y'])))
            ew.append(dict(x=wx, y=wy, heading=e['heading'] + th_, bearing=e['bearing'] + th_, width=e['width'], main=e['main'], sid=t.id,
                           gate_side=bool(e.get('gate_side'))))

        def inside(x, y, t=t):
            sx, sy = t.to_scene(np.float64(x), np.float64(y))
            return math.hypot(float(sx) - cx, float(sy) - cy) <= float(t.outer_at_scene(float(sx), float(sy))) + 2.0
        j = rg.joins(ew, roads, float(getattr(t, 'blend', 60.0)), inside)
        out += j
        for e in ew:
            GATE_RECORDS.append((t.id, 'gate_side' if e['gate_side'] else 'exit', int(e['main']), e['x'], e['y'], 0.0, None))
        for r in j:
            GATE_RECORDS.append((t.id, 'join', int(r['main']), float(r['pts'][1, 0]), float(r['pts'][1, 1]), r['dist'], r['pts']))
        log(f'road gate join: {t.id}: {len(ex)} way exits ({sum(1 for e in ex if e["main"])} reach the gate), '
            f'{len(j)} joined' + (': ' + ', '.join(f'{"main" if r["main"] else "nearest the gate"} {r["dist"]:.0f} m' for r in j) if j else ''))
    log(f'road gate join: {len(out)} joins painted, {n_ex} way exits read (--road-gate-join)')
    return out


def write_gate_records(M, scene_name, cx0, cy0):
    """road_gates_<world>.tsv (--road-gate-join): per settlement its chosen exits (main: its own way reaches the gate) and its
    joins (from the exit to our road), window metres -- inspector rule G1 reads it with the built road weight."""
    T = chr(9)
    with open(os.path.join(M, f'road_gates_{scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
        fh.write(T.join(('settlement', 'what', 'main', 'x', 'y', 'dist_m', 'pts')) + NL)
        for sid, what, main, x, y, d, pts in GATE_RECORDS:
            ps = ' '.join(f'{px - cx0:.1f},{py - cy0:.1f}' for px, py in pts) if pts is not None else ''
            fh.write(T.join((sid, what, str(main), f'{x - cx0:.1f}', f'{y - cy0:.1f}', f'{d:.1f}', ps)) + NL)


def town_keep(towns):
    """--road-through-settlements: the walled settlements' keeps [(x, y, r)] in map metres, r ROAD_KEEP_SHARE of the way from
    the centre to the gate: inside it the settlement's own paving stays as 4g laid it."""
    out = []
    for t in towns or ():
        g = getattr(t, 'gate_world', None)
        if getattr(t, 'kind', None) in ('town', 'castle') and g is not None:
            r = ROAD_KEEP_SHARE * math.hypot(g[0] - t.world[0], g[1] - t.world[1])
            if r > 1.0:
                out.append((float(t.world[0]), float(t.world[1]), float(r)))
    return out


def way_kind(seg):
    """A road segment's kind for --road-paint-tiers: land growth's own ranks by their flags (a lane paints as a track), the rest
    by tier (T1 highway, T2 road, T3 track)."""
    fl = set(seg.get('flags') or ())
    if 'footpath' in fl:
        return 'footpath'
    if ROAD_READABLE[0] and 'lane' in fl:
        return 'lane'                     # (--road-readable: a lane is its own 3 m way, not a track)
    if fl & {'track', 'lane'}:
        return 'track'
    return {1: 'highway', 2: 'road'}.get(int(seg.get('tier', 2)), 'track')


def painter_roads(road_segments, road_lines, cx0, cy0):
    """The painter's roads (map metres, each with its tier, surface and way kind) from the build's road segments, or from plain
    polylines (no tiers: trade roads, T2). The plan's --graph-roads census reads the same list (build_native_scene.plan_stop)."""
    if road_segments:
        return [dict(pts=np.asarray(r['pts'], np.float64) + (cx0, cy0), tier=r['tier'], surface=r.get('surface', 'road'), kind=way_kind(r),
                     **({'culture': r.get('culture', '')} if (PAVE_GATES or ROAD_TREE_LINE[0] or ROAD_EDGES[0]) else {}))
                for r in road_segments if len(r['pts']) >= 2]
    return [dict(pts=np.array([(x + cx0, y + cy0) for x, y in pts], np.float64), tier=2, surface='road') for pts in (road_lines or ()) if len(pts) >= 2]
HARD_NEAR = (10.0, 16.0, 35.0)   # of 255: red-green, yellow-blue and lightness within which a field, road or rock may stand in for another
LOOK_HARD = [0.5]     # the step in the look distance outside that
PALETTE_TOWN = [1.0]  # how much more a settlement's own ground counts than the countryside's when a palette node picks its textures: a disc is small on the map, and it's where the player stands
PALETTE_TOWN_SLOTS = [0]   # of 16 slots, how many go first to the top textures of the settlements on the node, by the whole settlement, however little of it lies on this node: both sides of a border through a disc then keep its colours (weighing area alone cut the rust disc with a straight line)
PALETTE_MEET = [2]    # of 16 slots, how many a palette node may give to textures a neighbour keeps, where a border's band would pull far from native (two nodes sharing only the road gave a 3.2 km road-coloured strip; the seam figure can't see that)
PALETTE_PULL_OK = [6.0]   # of 255: a border whose band shifts the mean colour less than this takes no slots
PALETTE_MARGIN = 64.0  # m a palette node paints past its borders, more than the painter's widest blur (the forest core's 45 m): a blur sees only its window, so the two sides differed along the line


# ---------------------------------------------------------------------------------------------------------------------
# Noise (deterministic, in world or scene metres)

def _hash(ix, iy, seed):
    h = (ix * 374761393 + iy * 668265263 + (seed * 2246822519 & 0xffffffff)) & 0xffffffff
    h = ((h ^ (h >> 13)) * 1274126177) & 0xffffffff
    h ^= h >> 16
    return (h & 0xffffff).astype(np.float32) / np.float32(0x1000000)


def vnoise(X, Y, wl, seed):
    """Value noise in [0, 1) with wavelength wl metres (smoothstep interpolation)."""
    fx = np.asarray(X, np.float64) / wl
    fy = np.asarray(Y, np.float64) / wl
    ix = np.floor(fx)
    iy = np.floor(fy)
    tx = (fx - ix).astype(np.float32)
    ty = (fy - iy).astype(np.float32)
    ix = ix.astype(np.int64) + 1000000
    iy = iy.astype(np.int64) + 1000000
    tx = tx * tx * (3 - 2 * tx)
    ty = ty * ty * (3 - 2 * ty)
    a = _hash(ix, iy, seed); b = _hash(ix + 1, iy, seed)
    c = _hash(ix, iy + 1, seed); d = _hash(ix + 1, iy + 1, seed)
    return (a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty


def fbm(X, Y, wl, seed, octaves=3):
    tot, amp, norm = 0.0, 1.0, 0.0
    for o in range(octaves):
        tot = tot + amp * vnoise(X, Y, wl / 2 ** o, seed * 7 + o)
        norm += amp
        amp *= 0.5
    return tot / norm


_QTAB = {}


def noise_quantile(q, octaves=2):
    """Quantile of the value noise used by the fallback recipes: one octave, or the two-octave mix (0.65 + 0.35 at
    2.5x the frequency). Value noise is not uniform, so shares are set through its quantiles."""
    if octaves not in _QTAB:
        g = np.mgrid[0:512, 0:512].astype(np.float64)
        n = vnoise(g[1], g[0], 10.0, 901)
        if octaves == 2:
            n = 0.65 * n + 0.35 * vnoise(g[1], g[0], 4.0, 902)
        _QTAB[octaves] = np.sort(n.ravel())
    t = _QTAB[octaves]
    return float(t[min(len(t) - 1, max(0, int(q * len(t))))])


def noise_cdf(n, octaves=2):
    """Inverse of noise_quantile: the share of the noise below n (so a threshold on it gives a known area)."""
    noise_quantile(0.5, octaves)
    t = _QTAB[octaves]
    return np.searchsorted(t, np.asarray(n, np.float32)).astype(np.float32) / len(t)


def box_blur(a, r):
    """Box blur over the last two axes, radius r texels, edges clamped. A stack is blurred one 2-D slice at a time, the same sums: the
    whole stack's float64 running sums took about 48 bytes a texel at once, 6 GB on a level-10 palette node's channels (build 62's peak,
    15.0 GB at 384/1024 nodes, against 5.2 bytes a texel a slice)."""
    if r <= 0:
        return a
    if a.ndim > 2:
        out = np.empty(a.shape, np.float32)
        for idx in np.ndindex(*a.shape[:-2]):
            out[idx] = box_blur(a[idx], r)
        return out
    out = a.astype(np.float32)
    for ax in (-1, -2):
        n = out.shape[ax]
        pad = [(0, 0)] * out.ndim
        pad[ax] = (r + 1, r)
        c = np.cumsum(np.pad(out, pad, mode='edge'), axis=ax, dtype=np.float64)
        hi = np.take(c, np.arange(2 * r + 1, n + 2 * r + 1), axis=ax)
        lo = np.take(c, np.arange(0, n), axis=ax)
        out = ((hi - lo) / (2 * r + 1)).astype(np.float32)
    return out


def bilinear(grid, fx, fy):
    """Bilinear sample of grid [rows, cols] at fractional (col, row) indices, clamped."""
    h, w = grid.shape
    fx = np.clip(fx, 0, w - 1.001)
    fy = np.clip(fy, 0, h - 1.001)
    x0 = fx.astype(np.int64); y0 = fy.astype(np.int64)
    tx = (fx - x0).astype(np.float32); ty = (fy - y0).astype(np.float32)
    g00 = grid[y0, x0]; g01 = grid[y0, x0 + 1]; g10 = grid[y0 + 1, x0]; g11 = grid[y0 + 1, x0 + 1]
    return (g00 * (1 - tx) + g01 * tx) * (1 - ty) + (g10 * (1 - tx) + g11 * tx) * ty


# ---------------------------------------------------------------------------------------------------------------------
# Scenes: groups, layer sources

_SCENE_INFO = {}


def battle_scene_info(modules):
    """{scene: dict(terrain, forest, naval, indices)} from SandBox and NavalDLC sp_battle_scenes.xml."""
    if modules in _SCENE_INFO:
        return _SCENE_INFO[modules]
    import xml.etree.ElementTree as ET
    info = {}
    for m in ('SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'sp_battle_scenes.xml')
        if not os.path.exists(p):
            continue
        for s in ET.parse(p).getroot().iter('Scene'):
            info[s.get('id')] = dict(terrain=s.get('terrain') or '', forest=s.get('forest_density') or '',
                                     naval=s.get('is_naval') == 'true',
                                     indices=[int(k) for k in (s.get('map_indices') or '').replace(' ', '').split(',') if k])
    _SCENE_INFO[modules] = info
    return info


_GROUP_MODULES = [None]


def scene_group(sid, modules=None):
    """Terrain group of a battle or settlement scene: plain, nord, steppe, desert, swamp."""
    s = sid.lower()
    if s.startswith(('nord', 'sturgia')) or '_nord' in s:
        return 'nord'
    if s.startswith('aserai'):
        return 'desert'
    if s.startswith('khuzait'):
        return 'steppe'
    if s.startswith(('vlandia', 'empire', 'battania')):
        return 'plain'
    modules = modules or _GROUP_MODULES[0]
    if modules:
        t = battle_scene_info(modules).get(sid, {}).get('terrain', '')
        return {'Steppe': 'steppe', 'Desert': 'desert', 'Swamp': 'swamp'}.get(t, 'plain')
    return 'plain'


_XS = {}


def scene_xml(modules, sid):
    if sid not in _XS:
        sd = gs.scene_dir(modules, sid)
        if sd is None:
            raise SystemExit(f'native ground: palette source scene {sid} not found')
        _XS[sid] = open(os.path.join(sd, 'scene.xscene'), encoding='utf-8').read()
    return _XS[sid]


def source_layer(modules, sid, name):
    xs = scene_xml(modules, sid)
    for L in gl._layer_blocks(xs):
        if L['name'] == name:
            return L
    raise SystemExit(f'native ground: layer {name} not in {sid}')


SEASONS = ('summer', 'fall', 'winter', 'spring')


def _season_block(xml, season):
    return re.search(r'<%s\b[^>]*?(/>|>.*?</%s>)' % (season, season), xml, re.S)


def _meshes_of(xml, season):
    sb = _season_block(xml, season)
    if not sb:
        return None
    m = re.search(r'<meshes>.*?</meshes>|<meshes/>', sb.group(0), re.S)
    return m.group(0) if m else None


MAX_LAYER_MESHES = 15   # the most meshes any native layer season carries (vlandia_city_a forest, summer); more drew a sheet (build 40)


def _cap_meshes(meshes_xml, role):
    """At most MAX_LAYER_MESHES <mesh> entries in one season block: the lowest densities go first (the near-tier clones
    come later and are capped by add_near_trees' own count)."""
    tags = re.findall(r'\s*<mesh [^>]*/>', meshes_xml)
    if len(tags) <= MAX_LAYER_MESHES:
        return meshes_xml
    dens = [(float(re.search(r'density="([-\d.]+)"', t).group(1)), i) for i, t in enumerate(tags)]
    drop = {i for _, i in sorted(dens)[:len(tags) - MAX_LAYER_MESHES]}
    print(f'native ground: {role}: {len(tags)} meshes in a season, {len(drop)} lowest dropped (cap {MAX_LAYER_MESHES}): '
          + ', '.join(re.search(r'name="([^"]+)"', tags[i]).group(1) for i in sorted(drop)))
    kept = ''.join(t for i, t in enumerate(tags) if i not in drop)
    return _renumber('<meshes>' + kept + '</meshes>')


def _renumber(meshes_xml):
    k = iter(range(1000))
    return re.sub(r'(<mesh name="[^"]+" index=")\d+', lambda m: m.group(1) + str(next(k)), meshes_xml)


def transform_layer(xml, role, opt, modules, flat):
    """Copy of a native <layer> block as palette role `role`."""
    nm = 'ng_' + role
    xml = re.sub(r'<layer name="[^"]+">', f'<layer name="{nm}">', xml, count=1)
    xml = re.sub(r'(<(?:summer|fall|winter|spring) is_enabled="[^"]*" name=")[^"]*', r'\g<1>' + nm, xml)
    if opt.get('winter_from'):
        # Winter look from another native layer (its first season with textures): e.g. roads under snow get the
        # footprint-trodden snow of the towns' snow_printx layer (snow_a_footprint_d), as Sturgian towns' winter roads.
        src = source_layer(modules, *opt['winter_from'])['xml']
        tex = None
        for season in SEASONS:
            sb_ = _season_block(src, season)
            m_ = re.search(r'<textures>.*?</textures>', sb_.group(0), re.S) if sb_ else None
            if m_:
                tex = m_.group(0)
                break
        wb = _season_block(xml, 'winter')
        if tex and wb and wb.group(1) != '/>':
            body = wb.group(0)
            old = re.search(r'<textures>.*?</textures>', body, re.S)
            if old:
                body2 = body[:old.start()] + tex + body[old.end():]
            else:
                head = body.index('>') + 1
                body2 = body[:head] + NL + '					' + tex + body[head:]
            xml = xml[:wb.start()] + body2 + xml[wb.end():]
    if flat:
        xml = re.sub(r'\s*<meshes>.*?</meshes>', '', xml, flags=re.S)
        xml = re.sub(r'\s*<meshes/>', '', xml)
        return xml if xml.endswith(NL) else xml + NL
    if opt.get('meshes_from'):
        src = source_layer(modules, *opt['meshes_from'])['xml']
        for season in SEASONS:
            sb = _season_block(xml, season)
            if not sb:
                continue
            body = sb.group(0)
            new = _meshes_of(src, season)
            old = re.search(r'<meshes>.*?</meshes>|<meshes/>', body, re.S)
            if old:
                body2 = body[:old.start()] + (new or '<meshes/>') + body[old.end():]
            elif new and body.endswith('</%s>' % season):
                body2 = body[:-len('</%s>' % season)] + new + NL + '\t\t\t\t</%s>' % season
            else:
                continue
            xml = xml[:sb.start()] + body2 + xml[sb.end():]
    for add_ in opt.get('meshes_add', ()):
        # Meshes of another native layer added at a factor, season by season (a species mix no single native layer has);
        # an optional fourth item names the meshes to take. No native layer season carries more than MAX_LAYER_MESHES
        # meshes (vlandia_city_a's forest, 15): build 40's ng_forest_floor had 17 and its terrain drew as a reflective
        # sheet (S1's smoke, 2026-10-24), so the count is capped below, the lowest-density additions dropped first.
        sid_, lname_, fac_ = add_[0], add_[1], add_[2]
        pick_ = set(add_[3]) if len(add_) > 3 else None
        src = source_layer(modules, sid_, lname_)['xml']
        for season in SEASONS:
            sb = _season_block(xml, season)
            add = _meshes_of(src, season)
            if pick_ is not None and not any(f'name="{n}"' in (add or '') for n in pick_):
                add = _meshes_of(src, 'summer')   # a picked mesh the source has only in summer (rocks): every season
            if not sb or not add or add == '<meshes/>':
                continue
            extra = re.sub(r'(<mesh name="[^"]+"[^>]*?density=")([-\d.]+)', lambda m: f'{m.group(1)}{float(m.group(2)) * fac_:.3f}',
                           re.sub(r'</?meshes/?>', '', add))
            if pick_ is not None:
                extra = ''.join(t for t in re.findall(r'\s*<mesh [^>]*/>', extra) if re.search(r'name="([^"]+)"', t).group(1) in pick_)
            body = sb.group(0)
            old = re.search(r'<meshes>.*?</meshes>|<meshes/>', body, re.S)
            if old:
                body2 = body[:old.start()] + '<meshes>' + re.sub(r'</?meshes/?>', '', old.group(0)) + extra + '</meshes>' + body[old.end():]
            elif body.endswith('</%s>' % season):
                body2 = body[:-len('</%s>' % season)] + '<meshes>' + extra + '</meshes>' + NL + '\t\t\t\t</%s>' % season
            else:
                continue
            xml = xml[:sb.start()] + body2 + xml[sb.end():]
    if opt.get('drop_trees'):
        fk = gs.flora_kinds(modules)

        def keep(m):
            f = fk.get(m.group(1))
            return '' if (f and f['vd'] > 300 and f['bb'] >= gs.TREE_BB) else m.group(0)
        xml = re.sub(r'\s*<mesh name="([^"]+)"[^>]*/>', keep, xml)
    if opt.get('density', 1.0) != 1.0:
        f = opt['density']
        xml = re.sub(r'(<mesh name="[^"]+"[^>]*?density=")([-\d.]+)', lambda m: f'{m.group(1)}{float(m.group(2)) * f:.3f}', xml)
    xml = _mesh_ops(xml, opt)
    xml = re.sub(r'<meshes>.*?</meshes>', lambda m: _cap_meshes(_renumber(m.group(0)), role), xml, flags=re.S)
    return xml if xml.endswith(NL) else xml + NL


MESH_TAG = ('<mesh name="{n}" index="0" density="{d:.3f}" seed_index="{seed}" colony_radius="0.000" colony_threshold="0.000" '
            'size_min="{a:.3f}, {a:.3f}, {a:.3f}" size_max="{b:.3f}, {b:.3f}, {b:.3f}" albedo_multiplier="{alb}" '
            'weight_offset="0.500"/>')


def _alb(rgb):
    return ', '.join(f'{v:.3f}' for v in rgb)


def _mesh_ops(xml, opt):
    """Per season: same-name meshes merged (densities summed: a layer listing one kind twice; keep_dups: each entry kept,
    its own size and albedo -- native's variants of one kind), mesh_drop's kinds left out,
    mesh_density's kinds set to that final density, meshes_extra's kinds added at their final density (name, density,
    seasons or None for all, size_min, size_max, and optionally an albedo (r, g, b)), size_cap's kinds no bigger than their cap
    (size_min and size_max, each axis). mesh_count_scale: a kind's instance count (density^2) times that factor, after
    mesh_density. mesh_tones: a kind's one entry written as several, [(share of its count, albedo (r, g, b), size_min or
    None, size_max or None)]: each entry's density is the kind's times sqrt(share), so the entries place the kind's
    instances between them (the engine places by density^2), each with its own seed and tone."""
    drop = set(opt.get('mesh_drop', ()))
    dens = dict(opt.get('mesh_density', {}))
    cap = dict(opt.get('size_cap', {}))
    swap = dict(opt.get('mesh_swap', {}))   # kind -> another kind in its place (its density, seed, sizes and albedo kept)
    tones = dict(opt.get('mesh_tones', {}))
    cscale = dict(opt.get('mesh_count_scale', {}))

    def toned(t, n, d):
        """The entry's tags: itself, or one per tone of its kind."""
        if n not in tones:
            return [t]
        seed0 = int(re.search(r'seed_index="(-?\d+)"', t).group(1))
        out_ = []
        for j, (share, alb, a_, b_) in enumerate(tones[n]):
            u = re.sub(r'density="[-\d.]+"', f'density="{d * share ** 0.5:.3f}"', t, count=1)
            u = re.sub(r'seed_index="-?\d+"', f'seed_index="{seed0 + 53 * j}"', u, count=1)
            u = re.sub(r'albedo_multiplier="[^"]*"', f'albedo_multiplier="{_alb(alb)}"', u, count=1)
            if a_ is not None:
                u = re.sub(r'size_min="[^"]*"', f'size_min="{_alb((a_,) * 3)}"', u, count=1)
            if b_ is not None:
                u = re.sub(r'size_max="[^"]*"', f'size_max="{_alb((b_,) * 3)}"', u, count=1)
            out_.append(u)
        return out_

    def capped(t, n):
        if n not in cap:
            return t
        return re.sub(r'(size_(?:min|max)=")([^"]+)"', lambda m: m.group(1) + ', '.join(f'{min(float(v), cap[n]):.3f}' for v in m.group(2).split(',')) + '"', t)
    extra = list(opt.get('meshes_extra', ()))
    keep_dups = bool(opt.get('keep_dups'))
    only_extra = bool(opt.get('only_extra'))   # none of the source layer's own meshes (FLOWER_DRIFTS)
    for season in SEASONS:
        sb = _season_block(xml, season)
        if not sb:
            continue
        body = sb.group(0)
        old = re.search(r'<meshes>.*?</meshes>|<meshes/>', body, re.S)
        tags = re.findall(r'<mesh [^>]*/>', old.group(0)) if old and not only_extra else []
        merged, order = {}, []
        for t in tags:
            n = re.search(r'name="([^"]+)"', t).group(1)
            if n in swap:
                t = t.replace(f'name="{n}"', f'name="{swap[n]}"', 1)
                n = swap[n]
            if n in drop:
                continue
            d = float(re.search(r'density="([-\d.]+)"', t).group(1))
            if keep_dups:
                k_ = (n, len(order))
                merged[k_] = (t, d)
                merged.setdefault(n, None)                 # (meshes_extra: the kind is present)
                order.append(k_)
            elif n in merged:
                merged[n] = (merged[n][0], merged[n][1] + d)
            else:
                merged[n] = (t, d)
                order.append(n)
        out = []
        for n in order:
            t, d = merged[n]
            kind = n[0] if keep_dups else n
            d = dens.get(kind, d) * cscale.get(kind, 1.0) ** 0.5
            out.extend(toned(capped(re.sub(r'density="[-\d.]+"', f'density="{d:.3f}"', t, count=1), kind), kind, d))
        for k, (n, d, seasons, a, b, *more) in enumerate(extra):
            if (seasons is None or season in seasons) and n not in merged:
                out.append(MESH_TAG.format(n=n, d=d, seed=31 + 7 * k, a=a, b=b, alb=_alb(more[0] if more else (1.0, 1.0, 1.0))))
        if not out and not old:
            continue
        new = '<meshes>' + ''.join(out) + '</meshes>' if out else '<meshes/>'
        if old:
            body2 = body[:old.start()] + new + body[old.end():]
        elif body.endswith('</%s>' % season):
            body2 = body[:-len('</%s>' % season)] + new + NL + '\t\t\t\t</%s>' % season
        else:
            continue
        xml = xml[:sb.start()] + body2 + xml[sb.end():]
    return xml


def _add_meshes(xml, src):
    """A layer block with another's meshes, season by season (--dry-meadow: a flat host carries its dry role's flora); a season the
    source has none in stays bare."""
    for season in SEASONS:
        sb = _season_block(xml, season)
        new = _meshes_of(src, season)
        if not sb or not new or new == '<meshes/>':
            continue
        body = sb.group(0)
        old = re.search(r'<meshes>.*?</meshes>|<meshes/>', body, re.S)
        if old:
            body2 = body[:old.start()] + new + body[old.end():]
        elif body.endswith('</%s>' % season):
            body2 = body[:-len('</%s>' % season)] + new + NL + '\t\t\t\t</%s>' % season
        else:
            continue
        xml = xml[:sb.start()] + body2 + xml[sb.end():]
    return xml


# --flora-count-match (S5, 2026-11-03; S1's dry census pairs): the engine places PLACE_C x density^2 instances a km^2 of a mesh
# (native's own near records follow it: dnk's density-15 kind holds 113 against 476 for its density-30 ones), and the conversion
# matched roles to native by plain density. A role whose kinds are denser than the native layer it stands for was thinned by
# area to the density ratio and still placed that ratio more plants: nord_dry (nord_battle_terrain_g's sward, 50 / 50 / 25)
# on nord_k's ground (30 / 30 / 15) by 50/30 = 1.67 x after thinning, 2.8 x where it covers. On, every flora vector the conversion
# compares (its roles', the extras', native layers') counts each mesh as density^2 / COUNT_REF, so the thinning, the dense tier
# (flora_boost) and the rest classes match instance counts; COUNT_REF keeps a density-30 kind at 30. The gate's figures stay
# plain density (ground_stats), as its thresholds are.
COUNT_REF = 30.0
# Each role denser than the native layers it stands for scaled to their median count (count_survey.py, S5's scratchpad: every
# harvested battle scene's layers as convert() routes them), so it covers its ground whole rather than in thinned patches;
# median count / the role's: dry_meadow 72 / 214 (biome_085's sward is the third densest of 16), nord_dry 149 / 195, meadow
# 90 / 109, dry_grass 41 / 53. The factor is on density (count goes with its square). Sparser roles (short_grass 31 against 62)
# are left: the dense tier tops them up.
COUNT_SCALE = dict(dry_meadow=0.58, nord_dry=0.87, meadow_grass=0.90, dry_grass=0.88)


def flora_vec(meshes, fk, skip=()):
    """gs.mesh_vector, with --flora-count-match each mesh counted by instances (density^2 / COUNT_REF)."""
    if FLORA_COUNT[0]:
        meshes = [dict(m, density=m['density'] ** 2 / COUNT_REF) for m in meshes]
    return gs.mesh_vector(meshes, fk, skip)


def dry_role(pal, L, group, fk):
    """--dry-meadow: the dry role a native big-blade layer goes to (its dry plants over DRY_RATIO times its green ones; on Nord ground
    to nord_dry, elsewhere -- the plains and the steppe's swards -- to dry_meadow), or None (the green meadow, as before)."""
    if not pal.extras:
        return None
    ms = gs.layer_meshes(L['xml'])
    green = sum(m['density'] for m in ms if GREEN_KINDS.search(m['name']))
    dry = sum(m['density'] for m in ms if DRY_KINDS.search(m['name']))
    if dry <= DRY_RATIO * green:
        return None
    # (by ground, not by blade kind: biome_040's steppe sward has grass_b without grass_a and went to the Nord role)
    e = 'nord_dry' if group == 'nord' else 'dry_meadow'
    return e if e in pal.extras else None


def flora_view(pal, cov):
    """cov's first 16 planes with each --dry-meadow role's plane in its host slot: the flora the world's slots grow (the side file
    gives a host slot its role's mask, the scene its role's meshes), for flora_maps over the palette's blocks."""
    if not pal.extras:
        return cov[:len(pal.roles)]
    out = np.array(cov[:len(pal.roles)], dtype=np.float32, copy=True)
    for e in pal.extras:
        out[pal.host[e]] = cov[pal.slot[e]]
    return out


# ---------------------------------------------------------------------------------------------------------------------
# Palette

def role_opt(role, opt, mix=None):
    """A role's options with the build's switches applied, in the palette's order (mix: the look options --meadow-mix and
    --wood-edge on or off whatever their switches say; None = as the switches)."""
    if ROLE_BLADES[0] and role in ROLE_BLADES_OPT:
        opt = {**opt, **ROLE_BLADES_OPT[role](opt)}
    if MEADOW_NATIVE[0] and role in MEADOW_NATIVE_OPT:
        opt = {**opt, **MEADOW_NATIVE_OPT[role](opt)}
    if OLIVE_GROVES[0] and role in OLIVE_GROVES_OPT:
        opt = {**opt, **OLIVE_GROVES_OPT[role](opt)}
    if NO_DESERT_ROCK[0] and role in NO_DESERT_ROCK_OPT:
        opt = {**opt, **NO_DESERT_ROCK_OPT[role](opt)}
    if NO_NORD_ROCK[0] and role in NO_NORD_ROCK_OPT:
        opt = {**opt, **NO_NORD_ROCK_OPT[role](opt)}
    if (MEADOW_MIX[0] if mix is None else mix) and role in MEADOW_MIX_OPT:
        opt = {**opt, **MEADOW_MIX_OPT[role](opt)}
    if (WOOD_EDGE[0] if mix is None else mix) and role in WOOD_EDGE_OPT:
        opt = {**opt, **WOOD_EDGE_OPT[role](opt)}
    if FLORA_COUNT[0] and role in COUNT_SCALE:
        opt = {**opt, 'density': opt.get('density', 1.0) * COUNT_SCALE[role]}
    return opt


class Palette:
    """The 16 role slots: their <layer> XML, diffuse textures, flora vectors; and the native layer classifier."""
    _default = {}

    def __init__(self, modules, settlement_layer=None):
        self.modules = modules
        self.roles = [r[0] for r in ROLES]
        self.slot = {r: k for k, r in enumerate(self.roles)}
        self.slot['pebbles'] = self.slot['base_soil']   # folded (ROLE_VERSION 13)
        self.slot['road_paved'] = self.slot['road']        # folded (ROLE_VERSION 20): the paved core and town paving paint road
        self.blocks, self.tex, self.vec, self.flora_layer = {}, {}, {}, {}
        fk = gs.flora_kinds(modules)
        for role, sid, lname, opt in ROLES:
            opt, plain = role_opt(role, opt), role_opt(role, opt, mix=False)
            if role == 'road' and ROAD_SURFACE[0]:
                sid, lname = ROAD_SURFACE[0].split(':', 1)
            if role == 'settlement':
                src = settlement_layer if settlement_layer is not None else source_layer(modules, ROLES[0][1], ROLES[0][2])
            else:
                src = source_layer(modules, sid, lname)
            if role == 'road' and ROAD_SURFACE[0] and ROAD_SURFACE_MATCH[0]:
                src = dict(src, xml=match_layer_flags(src['xml'], source_layer(modules, *ROAD_SURFACE_MATCH[0].split(':', 1))['xml']))
            xml = transform_layer(src['xml'], role, opt, modules, flat=role in FLAT_ROLES)
            if GROUND_PALETTES[0] and role in FLORA_ROLES:
                xml = xml.replace('is_flora_layer="false"', 'is_flora_layer="true"')
            self.blocks[role] = xml
            tex = re.search(r'<texture type="diffusemap" name="([^"]*)"', xml)
            self.tex[role] = tex.group(1) if tex else ''
            vxml = xml
            if (MEADOW_MIX[0] and role in MEADOW_MIX_OPT) or (WOOD_EDGE[0] and role in WOOD_EDGE_OPT):   # (a look: the conversion sees the plain role)
                vxml = transform_layer(src['xml'], role, plain, modules, flat=role in FLAT_ROLES)
            self.vec[role] = flora_vec(gs.layer_meshes(vxml), fk, gs.DECOR)   # our decor (rocks, litter) takes none of the plants
            self.flora_layer[role] = bool(re.search(r'<summer [^>]*is_flora_layer="true"', xml))
        # --dry-meadow: the dry roles' planes after the 16, their meshes on their host slots' layers (their vectors stay the hosts' own,
        # none: a host's flora is its role's, read through flora_view).
        self.extras = [e for e in EXTRA_FLORA if e in DRY_MEADOW]
        self.host, self.extra_of = {}, {}
        for j, e in enumerate(self.extras):
            d = EXTRA_FLORA[e]
            opt_e = {**d['opt'], 'density': d['opt'].get('density', 1.0) * COUNT_SCALE[e]} if FLORA_COUNT[0] and e in COUNT_SCALE else d['opt']
            xml = transform_layer(source_layer(modules, *d['src'])['xml'], e, opt_e, modules, flat=False)
            self.slot[e] = len(self.roles) + j
            self.host[e] = self.slot[d['host']]
            self.extra_of[d['host']] = e
            self.blocks[d['host']] = _add_meshes(self.blocks[d['host']], xml)
            self.vec[e] = flora_vec(gs.layer_meshes(xml), fk, gs.DECOR)
        wild = ''.join(self.blocks[r] for r in self.roles if r != 'settlement')
        import inspect
        # (flora_vec is gs.mesh_vector unless --flora-count-match, whose own token below changes the key: hashed as the call it
        # replaced, so the caches stay valid with the switch off)
        code = inspect.getsource(convert).replace('flora_vec(', 'gs.mesh_vector(') + inspect.getsource(Palette.texture_role) + inspect.getsource(Palette.flora_class) + (inspect.getsource(dry_role) if self.extras else '')
        self.key = hashlib.md5((str(ROLE_VERSION) + wild + code + ('|big_tier' if BIG_TIER[0] else '') + ('|role_blades' if ROLE_BLADES[0] else '') + ('|meadow_native' if MEADOW_NATIVE[0] else '') + ('|olive_groves' if OLIVE_GROVES[0] else '') + ('|no_desert_rock' if NO_DESERT_ROCK[0] else '') + ('|no_nord_rock' if NO_NORD_ROCK[0] else '') + ('|meadow_mix' if MEADOW_MIX[0] else '') + ('|wood_edge' if WOOD_EDGE[0] else '') + ('|road_kit' if ROAD_KIT[0] else '') + ('|road_edges' if ROAD_KIT[0] and ROAD_EDGES[0] else '') + ('|bank_kit' if BANK_KIT[0] else '') + ('|flora_count' if FLORA_COUNT[0] else '') + ('|native_step' if NATIVE_STEP[0] else '')
                                + ('|flora_palettes' if FLORA_PALETTES[0] else '') + ('|palette_under_forest' if PALETTE_UNDER_FOREST[0] else '') + ('|dry_meadow:' + ','.join(self.extras) if self.extras else '')).encode()).hexdigest()[:10]
        self.textured = [k for k, r in enumerate(self.roles) if not self.flora_layer[r]]
        self.pm = bool(GROUND_PALETTES[0])
        self.masks = [self.slot[r] for r in MASK_ROLES] + ([self.slot[r] for r in FLORA_ROLES] if self.pm else [])
        self.trees = [self.slot[r] for r in TREE_ROLES]
        assert sorted(self.masks) == [k for k, r in enumerate(self.roles) if self.flora_layer[r]], 'mask roles must be flora layers'

    @classmethod
    def default(cls, modules):
        k = (modules, ROAD_SURFACE[0], ROAD_SURFACE_MATCH[0])    # (a palette made before --road-surface was set is not the road's)
        if k not in cls._default:
            cls._default[k] = Palette(modules)
        return cls._default[k]

    def xml(self):
        return ''.join(self.side_block(r) if FLORA_SIDE[0] else self.blocks[r] for r in self.roles)

    def side_block(self, role):
        """A role's layer with the flora side masks: textured like every other (native's textured layers carry meshes the same way), its
        flora planted from the side file and not from a weight map. A mask with no texture of its own takes base_soil's; no node draws it."""
        xml = self.blocks[role].replace('is_flora_layer="true"', 'is_flora_layer="false"')
        if self.tex[role] in ("", "none", "editor_grid_8"):
            own = re.search(r'<textures>.*?</textures>', xml, re.S)
            base = re.search(r'<textures>.*?</textures>', self.blocks['base_soil'], re.S).group(0)
            xml = xml[:own.start()] + base + xml[own.end():] if own else xml
        return xml

    def texture_role(self, L, group, allow_settlement=False):
        """Slot of the flora-free role that stands for a textured native layer: the same texture if a flat role has it,
        else by texture name (grass textures without flora become grass_flat)."""
        tex = L['tex']
        dry = group in ('steppe', 'desert')
        for r in FLAT_ROLES:
            if r in ('road', 'road_paved') and ROAD_SURFACE_MATCH[0]:   # (road_paved is folded onto the road slot)
                # (--road-surface-match-flags, a road colour trial: only our ways fill the road slot. A native layer drawing the
                # trial's diffuse is not a road: p17g's ground_earth took native earth patches 0.5-1.5 km from any way into it,
                # 1.05 -> 1.35 % of the map; it goes on by name as it did before the trial)
                continue
            if (r != 'settlement' or allow_settlement) and self.tex[r] == tex:
                if r == 'sand' and not dry:
                    return self.slot['base_soil']   # the dune sand only in the desert and steppe (ROLE_VERSION 22)
                return self.slot[r]
        t = tex.lower().replace('vtstt_', '')
        s = self.slot
        if allow_settlement:
            # A settlement's own ground: paving to the paved road, packed soil, earth, straw and manure to the
            # settlement role (its texture is the most-used of those), not the countryside's grassy base soil.
            if TOWN_PAVING.search(t):
                return s['road_paved']
            if TOWN_GROUND.search(t) and 'settlement' in s and self.tex.get('settlement'):
                return s['settlement']
        if 'ground_roads_c' in t or 'roman' in t:
            return s['road_paved']
        if 'plowed' in t and self.tex.get('settlement'):
            # Ploughed fields (plowed_field_a_d, lum 58) to the settlement's dark soil (ground_soil_b_d, 94), not base soil
            # (ground_soil_a_d, 173): Stathymos's fields went from dark under its plates to pale past them (2026-10-26).
            return s['settlement']
        if 'nord' in t and ('rock' in t or 'stone' in t):
            return s['rock']
        if 'snow' in t or 'black_terrain' in t:
            return s['base_soil']
        if 'mud' in t or 'manure' in t or 'swamp' in t:
            return s['base_soil']
        if 'road' in t or t in ('yol', 'ground_path') or 'path' in t:
            return s['road']
        if 'cliff_sand' in t or 'beach' in t:
            return s['sand'] if dry else s['base_soil']
        if 'cliff_soil' in t:
            return s['base_soil']
        if 'pebble' in t or 'gravel' in t or 'rubble' in t or 'stone_desert' in t:
            return s['pebbles']
        if 'rock' in t or 'cliff' in t or 'mountain' in t or 'stone' in t and 'grass' not in t:
            return s['rock']
        if 'desert_floor_b' in t:
            return s['earth_steppe']
        if 'desert' in t or 'sand' in t:
            # Desert sand (our sand role: desert_floor_a, dune ripples) where the ground is desert or steppe; elsewhere the
            # nearest soil (020's own desert_floor_c_d, lum 169, against ground_soil_a_d's 173: Sargot pairs, 2026-10-27).
            return s['sand'] if dry else s['base_soil']
        if 'drygrass' in t or 'dry_grass' in t:
            return s['earth_steppe']
        if 'grass' in t:
            return s['grass_flat']
        if 'earth' in t:
            return s['earth_steppe'] if group in ('steppe', 'desert') else s['base_soil']
        return s['base_soil']

    @staticmethod
    def flora_class(L, group):
        """Flora role class of a native layer's (non big-blade) flora: by its texture first, then by terrain group."""
        t = L['tex'].lower()
        if 'forest' in t or 'forest' in L['name'].lower():
            return 'forest'
        if 'drygrass' in t or 'dry_grass' in t or 'desert' in t or 'sand' in t:
            return 'dry'
        if 'grass' in t:
            return 'short'
        return 'dry' if group in ('steppe', 'desert') else 'short'


def native_placed(layers, A):
    """[L, ...] raw weights -> 1 where each layer's flora is placed, else 0: the engine keeps a layer's meshes only where its raw
    weight passes 1 - weight_offset (0x3E6950, compared at 0x3E78F6), at full density; slot 0 counts as weight 1 (gs.placed's rule)."""
    thr = np.array([gs.layer_threshold(L['xml']) for L in layers], np.float32).reshape((-1,) + (1,) * (A.ndim - 1))
    R = np.array(A[:len(layers)], dtype=np.float32, copy=True)
    R[0] = 1.0
    return (R > thr).astype(np.float32)


def convert(pal, layers, A, SX, SY, group, seed, allow_settlement=False, walled=None, blades=False, no_trees=False, flora_masks=False,
            big_tier=None):
    """A native scene's ground -> role coverage (uint8 [R, ...]; the textured roles sum to 255, the mask roles are flora
    layers). Textured layers give their flora-free role. Flora keeps the native SHAPE: a flora role covers what the
    native flora-bearing layers cover (their coverage, or a flora layer's raw weight, soft edges included). Only the
    density ratio inside that shape is made crisp: where the native layer is sparser than the role, noise thins it in
    patches; where it is denser, flora_boost is added in patches. So instance density matches without grey washes
    inside the patches. walled: a settlement's walled interior (0..1 over the lattice), where countryside grass and soil
    textures take the settlement role instead. blades (a settlement in a battle-stamp pilot): its grass FLORA layers paint the
    texture-less town_blades mask (thinned in patches to their density) instead of the textured flora roles, so the ground
    texture under them stays; no_trees: its tree layers are left out (tile_flora carries them as instances). Returns
    (coverage, substituted texture share)."""
    R = len(pal.roles)
    town_from = {pal.slot[r] for r in ('grass_flat', 'base_soil') if r in pal.slot} if walled is not None and pal.tex.get('settlement') else set()
    fk = gs.flora_kinds(pal.modules)
    fl = np.array([L['flora'] for L in layers], bool)
    V = gs.visibility(fl, A)
    # The flora's weight per layer: its visible weight, or with --native-step where the engine places it (a step at
    # 1 - weight_offset on the layer's raw weight, 0x3E6950; slot 0 counts as 1), so the roles cover what native grows.
    F = native_placed(layers, A) if NATIVE_STEP[0] else V
    shape = A.shape[1:]
    z = lambda: np.zeros(shape, np.float32)
    G = np.zeros((R,) + shape, np.float32)
    sm, B, So = z(), z(), z()                     # meadow shape, its big blades, its other small flora
    sc = {c: z() for c in CLASS_ROLE}             # class shapes and their small flora
    S = {c: z() for c in CLASS_ROLE}
    st, Tc, Tb, Td = z(), z(), z(), z()           # tree shape, conifer, broadleaf and dry (olive, cypress, palm) density
    bl, Sb = z(), z()                             # town_blades: native grass flora layers' shape and small flora
    bo, Sbo = z(), z()                            # flora_masks: native non-blade flora layers -> the flora_boost mask
    ex = {e: (z(), z(), z()) for e in pal.extras}  # --dry-meadow: each dry role's shape, big blades, other small flora
    for k, L in enumerate(layers):
        if not L['flora']:
            role = pal.texture_role(L, group, allow_settlement)
            if role in town_from:
                # Inside the walls (playtest 2, snap 012: Epicrotea's market was countryside grass): 58% of a town's own
                # ground is generic grass, forest-floor and soil textures, which fall to the countryside roles.
                G[role] += V[k] * (1.0 - walled)
                G[pal.slot['settlement']] += V[k] * walled
            else:
                G[role] += V[k]
        v = flora_vec(gs.layer_meshes(L['xml']), fk)
        if (blades or flora_masks) and L['flora'] and v['small'] > 0 and 'town_blades' in pal.slot:
            # A native FLORA layer (blades with no texture over the ground's own): a texture-less mask role of ours, so the
            # ground's texture pattern stays under it -- big-blade grass to town_blades, the rest to flora_boost.
            if v['big'] > 0 or not flora_masks:
                bl += F[k]                        # (a flora layer's V is its raw weight)
                Sb += F[k] * v['small']
            else:
                bo += F[k]
                Sbo += F[k] * v['small']
            if v['tree'] > 0 and not no_trees:
                st += F[k]
                dry = flora_vec([m for m in gs.layer_meshes(L['xml']) if DRY_TREES.search(m['name'])], fk)['tree']
                Tc += F[k] * v['conifer']
                Tb += F[k] * (v['tree'] - v['conifer'] - dry)
                Td += F[k] * dry
            continue
        if no_trees and v['tree'] > 0 and v['small'] == 0:
            continue
        if v['big'] > 0:
            e = dry_role(pal, L, group, fk)
            se_, Be_, Soe_ = ex[e] if e else (sm, B, So)
            se_ += F[k]
            Be_ += F[k] * v['big']
            Soe_ += F[k] * (v['small'] - v['big'])
        elif v['small'] > 0:
            c = pal.flora_class(L, group)
            sc[c] += F[k]
            S[c] += F[k] * v['small']
        if v['tree'] > 0:
            st += F[k]
            dry = flora_vec([m for m in gs.layer_meshes(L['xml']) if DRY_TREES.search(m['name'])], fk)['tree']
            Tc += F[k] * v['conifer']
            Tb += F[k] * (v['tree'] - v['conifer'] - dry)
            Td += F[k] * dry
    vm = pal.vec['meadow_grass']
    rho_m, beta = vm['small'], max(pal.vec['flora_boost']['small'], 1e-6)
    u1, u2, u3 = vnoise(SX, SY, 6.0, seed), vnoise(SX, SY, 6.0, seed + 7), vnoise(SX, SY, 5.0, seed + 13)
    cov = np.zeros((R + len(pal.extras),) + shape, np.float32)
    boost = z()
    smc = np.minimum(sm, 1.0)
    inner = lambda a, sh: a / np.maximum(sh, 1e-3)
    # Meadow: big blades matched by thinning; inside its shape the rest of the flora goes to flora_boost (selected
    # texels) or to short grass (texels left without big blades).
    am = np.clip(inner(B, sm) / max(vm['big'], 1e-6), 0, 1)
    tm = inner(B + So, sm)
    sel_m = (u1 < am) & (smc > 0)
    cov[pal.slot['meadow_grass']] = smc * sel_m
    big_t = None
    if (BIG_TIER[0] if big_tier is None else big_tier) and 'town_blades' in pal.slot:
        # The big blades' upper tier (BIG_TIER): where native's big blades inside the meadow are denser than the meadow role's
        # (60), the texture-less town_blades mask (native's flora_grass_a, big 100) on the difference in patches -- as
        # flora_boost is every role's dense tier for the small flora (003 / t / z: big 46 / 34 / 34 against 68 / 46 / 51).
        vb = pal.vec['town_blades']
        pb = np.clip((inner(B, sm) - vm['big']) / max(vb['big'], 1e-6), 0, 1)
        big_t = smc * sel_m * (vnoise(SX, SY, 6.0, seed + 29) < pb)
        # (its small flora is NOT taken off the boost's: build 52 lost small that way -- forest in 021 81.9 -> 78.1 against 109;
        # the lush meadows it tops up are short of small flora too: 003 126 / 152, z 78 / 145)
    boost += smc * sel_m * (u3 < np.clip((tm - rho_m) / beta, 0, 1))
    rest = np.where(am < 0.999, np.maximum(0.0, tm - am * rho_m) / np.maximum(1 - am, 1e-3), 0.0)
    sc['short'] += smc * ~sel_m
    S['short'] += smc * ~sel_m * rest
    for j, e in enumerate(pal.extras):
        # A dry sward, as the meadow: its big blades matched by thinning, the rest of its flora to flora_boost inside its patches and
        # to its rest class (dry plants; the Nord short grass) where it is thinned.
        se_, Be_, Soe_ = ex[e]
        if not se_.any():
            continue
        ve = pal.vec[e]
        sec = np.minimum(se_, 1.0)
        te = inner(Be_ + Soe_, se_)
        # Big blades matched, unless that puts the role's small flora over native's (a layer with fewer dry plants a blade than
        # the source: 031's 78.9 small went to 114.5 at its big 52); then halfway, by the ratios' geometric mean (95 and 43).
        ab = np.clip(inner(Be_, se_) / max(ve['big'], 1e-6), 0, 1)
        at = np.clip(te / max(ve['small'], 1e-6), 0, 1)
        ae = np.where(at < ab, np.sqrt(ab * at), ab)
        sel_e = (vnoise(SX, SY, 6.0, seed + 37 + 2 * j) < ae) & (sec > 0)
        cov[pal.slot[e]] = sec * sel_e
        boost += sec * sel_e * (u3 < np.clip((te - ve['small']) / beta, 0, 1))
        rest_e = np.where(ae < 0.999, np.maximum(0.0, te - ae * ve['small']) / np.maximum(1 - ae, 1e-3), 0.0)
        c = EXTRA_FLORA[e]['rest']
        sc[c] += sec * ~sel_e
        S[c] += sec * ~sel_e * rest_e
    del ex
    for c in ('short', 'dry', 'forest'):
        role = CLASS_ROLE[c]
        rho = max(pal.vec[role]['small'], 1e-6)
        shp = np.minimum(sc[c], 1.0)
        d = inner(S[c], sc[c])
        on = (u2 < np.clip(d / rho, 0, 1)) & (shp > 0)
        cov[pal.slot[role]] += shp * on
        boost += shp * on * (u3 < np.clip((d - rho) / beta, 0, 1))
    del u1, u2, u3, sm, B, So, sc, S
    flo = [pal.slot[r] for r in FLORA_ROLES + tuple(pal.extras)]
    fsum = cov[flo].sum(0)
    over = fsum > 1.0
    if over.any():
        cov[flo] *= np.where(over, 1.0 / np.maximum(fsum, 1e-6), 1.0)
        fsum = np.minimum(fsum, 1.0)
    gsum = G.sum(0)
    if pal.pm:
        # The flora roles are masks: the ground under them keeps its whole texture.
        cov[:R] += G / np.maximum(gsum, 1e-6)
        cov[pal.slot['base_soil']] += gsum <= 1e-6
    else:
        cov[:R] += G * ((1.0 - fsum) / np.maximum(gsum, 1e-6))
    cov[pal.slot['flora_boost']] = np.minimum(boost, 1.0)
    ut = vnoise(SX, SY, 12.0, seed + 1)
    tc = np.clip(inner(Tc, st) / max(pal.vec['trees_conifer']['tree'], 1e-6), 0, 1)
    tb = np.clip(inner(Tb, st) / max(pal.vec['trees_broadleaf']['tree'], 1e-6), 0, 1)
    td = np.clip(inner(Td, st) / max(pal.vec['trees_dry']['tree'], 1e-6), 0, 1)
    stc = np.minimum(st, 1.0)
    cov[pal.slot['trees_conifer']] = stc * (ut < tc)
    cov[pal.slot['trees_broadleaf']] = stc * ((ut >= tc) & (ut < tc + tb))
    cov[pal.slot['trees_dry']] = stc * ((ut >= tc + tb) & (ut < tc + tb + td))
    if big_t is not None:
        cov[pal.slot['town_blades']] = np.maximum(cov[pal.slot['town_blades']], big_t)
    if (blades or flora_masks) and 'town_blades' in pal.slot and bl.max() > 0:
        rho_b = max(pal.vec['town_blades']['small'], 1e-6)
        shb = np.minimum(bl, 1.0)
        db = inner(Sb, bl)
        cov[pal.slot['town_blades']] = shb * (vnoise(SX, SY, 6.0, seed + 17) < np.clip(db / rho_b, 0, 1))
        if flora_masks:   # denser than the blades: flora_boost on the rest, as every role's dense tier
            cov[pal.slot['flora_boost']] = np.maximum(cov[pal.slot['flora_boost']],
                                                      shb * (vnoise(SX, SY, 5.0, seed + 19) < np.clip((db - rho_b) / beta, 0, 1)))
    if flora_masks and bo.max() > 0:
        sho = np.minimum(bo, 1.0)
        cov[pal.slot['flora_boost']] = np.maximum(cov[pal.slot['flora_boost']],
                                                  sho * (vnoise(SX, SY, 6.0, seed + 23) < np.clip(inner(Sbo, bo) / beta, 0, 1)))
    # Substituted share: the native textured ground whose final texture here is not its own.
    tex_ids = {}
    final = np.array([tex_ids.setdefault(pal.tex[pal.roles[k]], len(tex_ids)) for k in pal.textured])[np.argmax(cov[pal.textured], 0)]
    subst = tex_total = 0.0
    for k, L in enumerate(layers):
        if not L['flora']:
            tex_total += float(V[k].sum())
            subst += float(V[k][final != tex_ids.get(L['tex'], -1)].sum())
    del V
    return np.round(cov * 255).astype(np.uint8), (subst / tex_total if tex_total else 0.0)


def _seed(name):
    return int(hashlib.md5(name.encode()).hexdigest()[:6], 16)


def scene_role_cov(sid, g, pal, win):
    """Role coverage (uint8) of a battle scene's ground inside the index window `win` (for the stats)."""
    sp = g['spacing']
    A = g['weights'][(slice(None),) + win].astype(np.float32)
    ys = ((win[0].start or 0) + np.arange(A.shape[1]) * (win[0].step or 1)) * sp
    xs = ((win[1].start or 0) + np.arange(A.shape[2]) * (win[1].step or 1)) * sp
    SX, SY = np.meshgrid(xs, ys)
    cov, _ = convert(pal, g['layers'], A, SX, SY, scene_group(sid, pal.modules), _seed(sid))
    return cov


def scene_roles(M, sid, pal, margin=80.0, max_spacing=1.6):
    """(path of the role coverage .npy [R, h, w] uint8, meta dict(spacing, x0, y0)) of a battle scene's playable area
    plus a margin, at <= max_spacing metres; cached in .cache/roles."""
    modules = os.path.dirname(os.path.abspath(M))
    sd = gs.scene_dir(modules, sid)
    if sd is None:
        return None
    tbp = os.path.join(sd, 'terrain.bin')
    stamp = f'{pal.key}:{os.path.getsize(tbp)}:{int(os.path.getmtime(tbp))}'
    d = os.path.join(gl.CACHE_DIR, 'roles')
    os.makedirs(d, exist_ok=True)
    npy, mj = os.path.join(d, f'{sid}.npy'), os.path.join(d, f'{sid}.json')
    if os.path.exists(npy) and os.path.exists(mj):
        meta = json.load(open(mj))
        if meta.get('stamp') == stamp:
            return npy, meta
    g = gs.native_ground(M, sid)
    if g is None or not len(g['weights']):
        return None
    sp = g['spacing']
    win = gs.playable_window(sd, sp, g['weights'].shape[1:], margin=margin)
    st = max(1, int(round(max_spacing / sp - 0.25)))
    A = g['weights'][(slice(None), slice(win[0].start, win[0].stop, st), slice(win[1].start, win[1].stop, st))].astype(np.float32)
    y0 = (win[0].start or 0) * sp
    x0 = (win[1].start or 0) * sp
    SX, SY = np.meshgrid(x0 + np.arange(A.shape[2]) * sp * st, y0 + np.arange(A.shape[1]) * sp * st)
    cov, _ = convert(pal, g['layers'], A, SX, SY, scene_group(sid, modules), _seed(sid))
    np.save(npy, cov)
    meta = dict(stamp=stamp, spacing=sp * st, x0=x0, y0=y0, shape=list(cov.shape))
    json.dump(meta, open(mj, 'w'))
    return npy, meta


def texture_id_of(xml):
    """A palette texture's global id: its textures and settings (terrain_materials.texture_id), not its flora or name."""
    import terrain_materials as tm
    return hashlib.md5(repr(tm.texture_id(xml)).encode()).hexdigest()[:10]


def flat_ids(pal):
    """{flat role: its global texture id}, and {id: its info} of those."""
    ids, info = {}, {}
    for r in FLAT_ROLES:
        i = texture_id_of(pal.blocks[r])
        ids[r] = i
        info.setdefault(i, _id_info(pal.blocks[r], r, pal.tex[r]))
    return ids, info


def _id_info(xml, role, tex):
    phys = re.search(r'physics_material="([^"]*)"', xml)
    return dict(xml=re.sub(r'\s*<meshes>.*?</meshes>|\s*<meshes/>', '', xml, flags=re.S), role=role, tex=tex, phys=phys.group(1) if phys else '')


def ids_of(layers, A, pal, group, flat, allow_settlement=False):
    """A scene's textured layers by global id: (ids, float32 [K, ...] summing to 1 where the ground has a textured layer, {id: info})."""
    fl = np.array([L['flora'] for L in layers], bool)
    V = gs.visibility(fl, A)
    by, info = {}, {}
    for k, L in enumerate(layers):
        if L['flora']:
            continue
        role = pal.roles[pal.texture_role(L, group, allow_settlement)]
        i = texture_id_of(L['xml']) if L['tex'] and L['tex'] != 'none' else flat[role]     # (a layer with no texture of its own: its flat role)
        by[i] = by.get(i, 0.0) + V[k]
        info.setdefault(i, _id_info(L['xml'], role, L['tex']))
    ids = sorted(by)
    if not ids:
        return [], np.zeros((0,) + A.shape[1:], np.float32), {}
    cov = np.stack([by[i] for i in ids]).astype(np.float32)
    cov /= np.maximum(cov.sum(0), 1e-6)
    return ids, cov, info


def scene_ids(M, sid, pal, flat, margin=80.0, max_spacing=1.6):
    """scene_roles' companion for the palette nodes: the scene's textured ground by global id, on the same lattice. (path of the
    .npy [K, h, w] uint8, meta dict(ids, info)); cached in .cache/roles."""
    modules = os.path.dirname(os.path.abspath(M))
    sd = gs.scene_dir(modules, sid)
    if sd is None:
        return None
    tbp = os.path.join(sd, 'terrain.bin')
    stamp = f'{pal.key}:{os.path.getsize(tbp)}:{int(os.path.getmtime(tbp))}'
    d = os.path.join(gl.CACHE_DIR, 'roles')
    npy, mj = os.path.join(d, f'{sid}.ids.npy'), os.path.join(d, f'{sid}.ids.json')
    if os.path.exists(npy) and os.path.exists(mj):
        meta = json.load(open(mj, encoding='utf-8'))
        if meta.get('stamp') == stamp:
            return npy, meta
    g = gs.native_ground(M, sid)
    if g is None or not len(g['weights']):
        return None
    sp = g['spacing']
    win = gs.playable_window(sd, sp, g['weights'].shape[1:], margin=margin)
    st = max(1, int(round(max_spacing / sp - 0.25)))
    A = g['weights'][(slice(None), slice(win[0].start, win[0].stop, st), slice(win[1].start, win[1].stop, st))].astype(np.float32)
    ids, cov, info = ids_of(g['layers'], A, pal, scene_group(sid, modules), flat)
    np.save(npy, np.round(cov * 255).astype(np.uint8))
    meta = dict(stamp=stamp, ids=ids, info=info)
    with open(mj, 'w', encoding='utf-8') as fh:
        json.dump(meta, fh)
    return npy, meta


def look_areamaps(info):
    """The big-detail maps' area textures layer_colour reads, and the specular maps layer_gloss reads when LOOK_SHINE is on."""
    import terrain_materials as tm
    names = {tm.merged(v['xml'], 'summer')[1].get('areamap', 'none') for v in info.values()}
    if LOOK_SHINE[0]:
        names |= {tm.merged(v['xml'], 'summer')[1].get('specularmap', 'none') for v in info.values()}
    return names - {'none', ''}


def texture_means(modules, names):
    """{texture name: mean sRGB of its diffuse}, from the game's packages at a small mip; cached by name in .cache/texture_means.json."""
    import tpac
    cp = os.path.join(gl.CACHE_DIR, 'texture_means.json')
    means = json.load(open(cp, encoding='utf-8')) if os.path.exists(cp) else {}
    missing = sorted(set(names) - set(means))
    if missing:
        index = tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
        for t in missing:
            e = index.get(t)
            if e is None:
                means[t] = None
                continue
            a = tpac.read(e, max(0, e['mips'] - 5)).astype(np.float32) / 255.0
            means[t] = [float(v) for v in a.reshape(-1, a.shape[-1]).mean(0)[:3]] if a.ndim == 3 else [float(a.mean())] * 3
        with open(cp, 'w', encoding='utf-8') as fh:
            json.dump(means, fh)
    return means


def texture_busy(modules, names):
    """{texture name: how blotchy its tile looks}: the deviation of its lightness at the 64 px mip, where grain has averaged out and blots haven't. Cached by name in
    .cache/texture_busy.json."""
    import tpac
    cp = os.path.join(gl.CACHE_DIR, 'texture_busy.json')
    busy = json.load(open(cp, encoding='utf-8')) if os.path.exists(cp) else {}
    missing = sorted(set(names) - set(busy))
    if missing:
        index = tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
        for t in missing:
            e = index.get(t)
            if e is None:
                busy[t] = 0.0
                continue
            a = tpac.read(e, max(0, e['mips'] - 7)).astype(np.float32) / 255.0
            busy[t] = float((a[..., :3].mean(-1) if a.ndim == 3 else a).std())
        with open(cp, 'w', encoding='utf-8') as fh:
            json.dump(busy, fh)
    return busy


def _hue_near(C):
    """[N, N]: which mean colours are close enough in hue and lightness to stand in for each other (HARD_NEAR)."""
    a, y, l_ = 255 * (C[:, 0] - C[:, 1]), 255 * ((C[:, 0] + C[:, 1]) / 2 - C[:, 2]), 255 * C.mean(1)
    return (np.abs(a[:, None] - a[None]) <= HARD_NEAR[0]) & (np.abs(y[:, None] - y[None]) <= HARD_NEAR[1]) & (np.abs(l_[:, None] - l_[None]) <= HARD_NEAR[2])


def layer_colour(xml, tex, means):
    """A layer's mean sRGB as the terrain shader draws it (Shaders/Sources/terrain_pixel_functions.rsh, get_terrain_material_col): the diffuse
    in linear; the big-detail map's area texture if bigdetailmap_mode isn't 0, mode 2 a lerp to the product (0x2179cf sets the multiply flag at
    mode 2), else a lerp to the area texture, by bigdetailmap_weight; then the albedo factor, mode 1 added, mode 2 multiplied, saturated.
    Means of products are taken as products of means."""
    import terrain_materials as tm
    attrs, texs, _ = tm.merged(xml, 'summer')
    m = (means or {}).get(tex) or [0.4, 0.4, 0.4]
    lin = np.array([max(c, 0.0) ** 2.2 for c in m], np.float64)
    if not LOOK_SHADER[0]:
        x = attrs.get('albedo_factor_color')
        f = np.array([float(v) for v in x.split(',')][:3]) if x else np.ones(3)
        return lin * f
    bd = attrs.get('bigdetailmap_mode', '0').strip()
    area = (means or {}).get(texs.get('areamap', 'none'))
    if bd not in ('0', '') and area:
        big = np.array([max(c, 0.0) ** 2.2 for c in area], np.float64)
        w = float(attrs.get('bigdetailmap_weight', '0') or 0)
        lin = lin + (lin * big - lin if bd == '2' else big - lin) * w
    mode = attrs.get('albedo_factor_mode', '0').strip()
    x = attrs.get('albedo_factor_color')
    if mode in ('1', '2') and x:
        f = np.array([float(v) for v in x.split(',')][:3])
        lin = np.clip(lin + f if mode == '1' else lin * f, 0.0, 1.0)
    return lin


def layer_gloss(xml, tex, means):
    """A layer's mean gloss as the terrain shader reads it (terrain_pixel_functions.rsh, calculate_terrain_specular_for_layer): the
    specular map's G (specularity.y; R is the specular amount, 0 on the ground maps, B ambient occlusion); with no specular map the
    shader takes the albedo's mean (linear) for it."""
    import terrain_materials as tm
    spec = tm.merged(xml, 'summer')[1].get('specularmap', 'none')
    m = (means or {}).get(spec) if spec not in ('', 'none') else None
    if m:
        return float(m[1] if len(m) > 1 else m[0])
    return float(layer_colour(xml, tex, means).mean())


def _look(info, means):
    """(ids, sRGB [N, 3], how far apart each pair looks [N, N]): mean colour as the shader draws the layer (layer_colour), and a step for another
    texture, role or physics, so a tint of the same texture stands in before a look-alike of another."""
    ids = sorted(info)
    C = np.zeros((len(ids), 3), np.float64)
    for k, i in enumerate(ids):
        C[k] = layer_colour(info[i]['xml'], info[i]['tex'], means) ** (1 / 2.2)
    tex, role, phys = (np.array([info[i][n] for i in ids]) for n in ('tex', 'role', 'phys'))
    # (an orthonormal lightness and two opponent axes, so 1 is the sRGB distance)
    O = np.stack([C.sum(1) / 3 ** 0.5, LOOK_HUE[0] * (C[:, 0] - C[:, 1]) / 2 ** 0.5, LOOK_HUE[1] * (C[:, 0] + C[:, 1] - 2 * C[:, 2]) / 6 ** 0.5], 1)
    if LOOK_SHINE[0]:
        # (a fourth axis: a glossier ground mirrors the sky, lighter and bluer than its albedo says)
        O = np.concatenate([O, LOOK_SHINE[0] * np.array([[layer_gloss(info[i]['xml'], info[i]['tex'], means)] for i in ids])], 1)
    D = np.linalg.norm(O[:, None] - O[None], axis=2)
    D = D + LOOK_ROLE * (role[:, None] != role[None]) + LOOK_PHYS * (phys[:, None] != phys[None]) + LOOK_TEX * (tex[:, None] != tex[None])
    rock = role == 'rock'
    D = D + LOOK_ROCK[0] * (rock[:, None] != rock[None])
    hard = np.array([bool(HARD_TEX.search(info[i]['tex'])) or info[i]['role'] in HARD_ROLES for i in ids])
    D = D + LOOK_HARD[0] * (hard[:, None] & ~_hue_near(C))
    if LOOK_BUSY[0] and TEX_BUSY:
        # (from row to column: only going to the blotchier one costs, so D is no longer symmetric)
        b_ = np.array([TEX_BUSY.get(info[i]['tex'], 0.0) for i in ids])
        D = D + LOOK_BUSY[0] * np.maximum(b_[None] - b_[:, None], 0.0)
    if NO_ROAD_FOLD[0] == 1:
        # (from row to column: another role's ground going to a road texture)
        rd = np.isin(role, ROAD_ROLES)
        D = D + NO_ROAD_STEP * (~rd[:, None] & rd[None])
    np.fill_diagonal(D, 0.0)
    return ids, C, D


def _band_pull(C, D, ix, shared, src_ix, mass):
    """How far a border's band shifts the mean colour, 0..1: each source goes to the nearest texture both sides keep. mass: what lies along the border."""
    at = [ix[i] for i in shared]
    t_ = np.array(at)[np.argmin(D[np.ix_(src_ix, at)], axis=1)]
    return float((mass * np.linalg.norm(C[src_ix] - C[t_], axis=1)).sum())


def _border_mass(nd, side, other, rank_ids, strips):
    """{id: share of the ground} along a border, from both sides: the ranks' strips, or the nodes' means without them."""
    opposite = {'W': 'E', 'E': 'W', 'S': 'N', 'N': 'S'}
    if strips and strips.get(nd) and strips.get(other):
        a_, b_ = strips[nd][side], strips[other][opposite[side]]
    else:
        a_, b_ = ({i: v[0] for i, v in rank_ids[n_].items()} for n_ in (nd, other))
    mass = {i: (a_.get(i, 0.0) + b_.get(i, 0.0)) / 2 for i in set(a_) | set(b_)}
    total = max(sum(mass.values()), 1e-9)
    return {i: m / total for i, m in mass.items()}


def band_report(plan, rank_ids, strips, info, means):
    """The gate the seam figure can't be: both sides of a border can agree on the wrong ground."""
    ids, C, D = _look(info, means)
    ix = {i: k for k, i in enumerate(ids)}
    pulls = []
    for nd, pl in plan.items():
        for side, o in (('E', (nd[0] + 1, nd[1])), ('N', (nd[0], nd[1] + 1))):
            if o not in plan:
                continue
            shared = [i for i in pl['ids'] if i in plan[o]['ids']]
            if not shared:
                pulls.append((255.0, nd, side))
                continue
            mass = _border_mass(nd, side, o, rank_ids, strips)
            src = sorted(mass)
            pulls.append((255 * _band_pull(C, D, ix, shared, [ix[i] for i in src], np.array([mass[i] for i in src])), nd, side))
    if not pulls:
        return 'palette bands: no shared borders'
    v = np.array([p_[0] for p_ in pulls])
    top = sorted(pulls, reverse=True)[:8]
    return (f'palette bands shift the ground by {v.mean():.1f} of 255 on average, 90 % {np.percentile(v, 90):.1f}, worst {v.max():.1f} at {max(pulls)[1:]}; '
            f'over 10: {int((v > 10).sum())}, over 20: {int((v > 20).sum())}, over 30: {int((v > 30).sum())} of {len(v)} borders; '
            f'largest: ' + ', '.join(f'{p_[1][0]},{p_[1][1]} {p_[2]} {p_[0]:.1f}' for p_ in top))


def solve_palettes(nodes, rank_ids, info, flat, slots, means=None, strips=None):
    """Each palette node's textures (at most `slots`: a road first, then its largest; PALETTE_LOOK of them where area x how far the fold
    would look cuts most; up to PALETTE_MEET where a neighbour's textures cut a band's pull most; any left, the next largest)
    and where the rest fold, then the border bands: {node: dict(ids, to, bands)};
    bands: [(side, source, target)]: towards `side` a native texture the neighbour hasn't kept eases to the closest one both have. The
    choice depends only on the two palettes, so both sides show the same at the line."""
    ids, C, D = _look(info, means)
    ix = {i: k for k, i in enumerate(ids)}
    OWN_ROCK_PICKS.clear()
    Dn = D
    if NO_ROAD_FOLD[0] == 2:
        # (a node's own folds only: a border's band may still ease to a road both sides keep)
        rd = np.array([info[i]['role'] in ROAD_ROLES for i in ids])
        Dn = D + NO_ROAD_STEP * (~rd[:, None] & rd[None])
    near_ok = _hue_near(C) if PALETTE_HARD[0] else None
    sides = {'W': (-1, 0), 'E': (1, 0), 'S': (0, -1), 'N': (0, 1)}
    plan = {}
    picks, wanted, sizes = {}, {}, {}
    settlement = {}
    for nd in nodes:
        for k, held in ((strips or {}).get(nd) or {}).get('T', {}).items():
            for i, v in held.items():
                settlement.setdefault(k, {})[i] = settlement.setdefault(k, {}).get(i, 0.0) + v
    for nd in nodes:
        stats = rank_ids[nd]
        n_slots = slots[nd] if isinstance(slots, dict) else slots
        town, score = {}, {}
        for k, held in ((strips or {}).get(nd) or {}).get('T', {}).items():
            for i, v in held.items():
                town[i] = town.get(i, 0.0) + v
            if sum(held.values()) >= 1e-3:
                for i, v in settlement[k].items():
                    if stats.get(i, (0.0, 0.0))[1] > 0.0:
                        score[i] = max(score.get(i, 0.0), v)
        # The settlement cores' own ground (PALETTE_CORE, PALETTE_CORE_WEIGHT).
        core = {}
        if PALETTE_CORE[0] or PALETTE_CORE_WEIGHT[0] != 1.0:
            for held in ((strips or {}).get(nd) or {}).get('C', {}).values():
                for i, v in held.items():
                    core[i] = core.get(i, 0.0) + v
        worth = {i: v[0] + (PALETTE_TOWN[0] - 1.0) * town.get(i, 0.0) + (PALETTE_CORE_WEIGHT[0] - 1.0) * core.get(i, 0.0) for i, v in stats.items()}
        road = flat['road']
        want = sorted((i for i, (mean, mx) in stats.items() if mx >= 0.04 and mean >= 2e-5), key=lambda i: (i != road, -worth[i], i))
        n_meet = n_slots * PALETTE_MEET[0] // 16
        lead = [i for i in want if i == road]
        lead += sorted((i for i in want if i not in lead and core.get(i, 0.0) >= PALETTE_CORE_MIN[0]), key=lambda i: (-core[i], i))[:n_slots * PALETTE_CORE[0] // 16]
        if PALETTE_OWN_ROCK[0]:
            # A settlement's own rock (PALETTE_OWN_ROCK): the banks native paints with rock under and behind its rim cliffs
            # folded to grass when fields and grass-stone took the slots (castle_village_V7_2's south ridge, 2026-11-09).
            # (stats[i][1] > 0: not a diffuse the texture budget has barred -- the budget keeps the first solve's own rock, and
            # one that becomes own rock only in a later solve must not come back past its bar: rk1's ground_grass_rock_b_d)
            own_rock = sorted((i for i in town if i not in lead and i in stats and stats[i][1] > 0.0 and info[i]['role'] == 'rock' and town[i] >= PALETTE_OWN_ROCK_MIN[0]),
                              key=lambda i: (-town[i], i))[:n_slots * PALETTE_OWN_ROCK[0] // 16]
            lead += own_rock
            if own_rock:
                OWN_ROCK_PICKS[nd] = [(info[i]['tex'], round(town[i], 5)) for i in own_rock]
        lead += sorted((i for i in score if i not in lead and i != road and score[i] >= 1e-3), key=lambda i: (-score[i], i))[:n_slots * PALETTE_TOWN_SLOTS[0] // 16]
        want = lead + [i for i in want if i not in lead]
        kept = want[:max(len(lead), n_slots - n_meet - n_slots * PALETTE_LOOK[0] // 16)]
        # A field, road or rock nothing here can stand in for takes a slot, the one that serves most of the others first;
        # with HARD_EXACT a field or road takes one for its own material whatever stands near it, before any rock (at 2 one road
        # material per diffuse, the node's largest: the rest of that diffuse fold to it like any other ground).
        road_first = {}
        for i in want:
            if info[i]['role'] == 'road':
                road_first.setdefault(info[i]['tex'], i)
        own = lambda i: HARD_EXACT[0] and bool(HARD_TEX.search(info[i]['tex']) or (info[i]['role'] == 'road' and (HARD_EXACT[0] < 2 or road_first[info[i]['tex']] == i)))
        left = {i for i in want if near_ok is not None and i not in kept and (HARD_TEX.search(info[i]['tex']) or info[i]['role'] in HARD_ROLES)
                and stats[i][0] >= 2e-4 and (own(i) or not any(near_ok[ix[i], ix[k]] for k in kept))}
        for _ in range(n_slots * PALETTE_HARD[0] // 16):
            if not left or len(kept) >= n_slots - n_meet:
                break
            best = max(sorted(left), key=lambda c: (own(c), stats[c][0] if own(c) else 0.0, sum(near_ok[ix[j], ix[c]] for j in left), stats[c][0]))
            kept.append(best)
            left = {j for j in left if j != best and (own(j) or not near_ok[ix[j], ix[best]])}
        if kept and len(kept) < min(n_slots - n_meet, len(want)):
            src = sorted(stats)
            area = np.array([worth[i] for i in src])
            to_want = Dn[np.ix_([ix[i] for i in src], [ix[i] for i in want])]
            at_want = {i: k for k, i in enumerate(want)}
            near = to_want[:, [at_want[i] for i in kept]].min(1)
            while len(kept) < min(n_slots - n_meet, len(want)):
                rest = [i for i in want if i not in kept]
                best = rest[int(np.argmax((area[:, None] * np.maximum(near[:, None] - to_want[:, [at_want[i] for i in rest]], 0)).sum(0)))]
                kept.append(best)
                near = np.minimum(near, to_want[:, at_want[best]])
        picks[nd], wanted[nd], sizes[nd] = kept or [flat['base_soil']], want, n_slots
    for nd, kept in picks.items():
        beside = []
        for side, (dx, dy) in sides.items():
            o = (nd[0] + dx, nd[1] + dy)
            if o in picks:
                mass = _border_mass(nd, side, o, rank_ids, strips)
                src = sorted(mass)
                beside.append((o, [ix[i] for i in src], np.array([mass[i] for i in src])))
        for _ in range(sizes[nd] * PALETTE_MEET[0] // 16):
            if len(kept) >= sizes[nd]:
                break
            now = {o: _band_pull(C, D, ix, [i for i in kept if i in picks[o]] or [flat['road']], si, m_) for o, si, m_ in beside}
            if not now or 255 * max(now.values()) <= PALETTE_PULL_OK[0]:
                break
            best, gain = None, 1e-9
            for i in sorted({i for o, _, _ in beside for i in picks[o]} - set(kept)):
                # (squared: one band far off counts for more than several a little off)
                g = sum(now[o] ** 2 - _band_pull(C, D, ix, [j for j in kept + [i] if j in picks[o]] or [flat['road']], si, m_) ** 2 for o, si, m_ in beside if i in picks[o])
                if g > gain:
                    best, gain = i, g
            if best is None:
                break
            kept.append(best)
        kept += [i for i in wanted[nd] if i not in kept][:sizes[nd] - len(kept)]
    for nd, kept in picks.items():
        at = [ix[i] for i in kept]
        plan[nd] = dict(ids=kept, to={i: kept[int(np.argmin(Dn[ix[i], at]))] for i in rank_ids[nd] if i not in kept}, bands=[], borders=[])
    for nd, pl in plan.items():
        for side, (dx, dy) in sides.items():
            other = plan.get((nd[0] + dx, nd[1] + dy))
            if other is None:
                continue
            shared = sorted(i for i in pl['ids'] if i in other['ids'])
            if shared:
                pl['borders'].append(side)
                at = [ix[i] for i in shared]
                pl['bands'] += [(side, i, shared[int(np.argmin(D[ix[i], at]))]) for i in rank_ids[nd] if i not in shared]
    return plan


def palette_report(plan, rank_ids, info, means):
    """The palette nodes' numbers, by area: ground keeping its exact native texture, its diffuse, and how far off the rest looks."""
    ids, C, _ = _look(info, means)
    ix = {i: k for k, i in enumerate(ids)}
    tot = exact = same = off = 0.0
    worst = (2.0, None)    # (a node that keeps everything ties at 1.0)
    for nd, pl in plan.items():
        have = {info[i]['tex'] for i in pl['ids']}
        a = e = 0.0
        for i, (mean, _mx) in rank_ids[nd].items():
            a += mean
            e += mean * (i in pl['ids'])
            same += mean * (info[i]['tex'] in have)
            off += mean * float(np.linalg.norm(C[ix[i]] - C[ix[pl['to'].get(i, i)]]))
        tot += a
        exact += e
        worst = min(worst, (e / max(a, 1e-9), nd))
    tot = max(tot, 1e-9)
    bands = sum(len(p['bands']) for p in plan.values())
    return (f'palettes keep {100 * exact / tot:.1f} % of the palette nodes\' ground exactly and {100 * same / tot:.1f} % by diffuse, worst node '
            f'{100 * worst[0]:.1f} % at {worst[1]}; mean colour off by {255 * off / tot:.1f} of 255; {bands} border bands')


def seam_report(plan, edges):
    """The gate on palette nodes' shared borders: how far apart the two sides' textures are along them (mean |difference| by id, 0..1)."""
    tot = n = 0.0
    worst = (0.0, None)
    for nd, ed in edges.items():
        if ed is None:
            continue
        other = edges.get((nd[0] + 1, nd[1]))
        up = edges.get((nd[0], nd[1] + 1))
        # (edge order: x = 0 and x = end as columns, y = 0 and y = end as rows)
        for o, mine_i, theirs_i, name in ((other, 1, 0, 'E'), (up, 3, 2, 'N')):
            if not o:
                continue
            ids = set(ed) | set(o)
            d = 0.0
            for i in ids:
                a = ed[i][mine_i] if i in ed else None
                b = o[i][theirs_i] if i in o else None
                la, lb = len(a) if a is not None else len(b), len(b) if b is not None else len(a)
                m = min(la, lb)
                a_ = np.zeros(m) if a is None else np.asarray(a, np.float32)[np.linspace(0, la - 1, m).astype(int)]
                b_ = np.zeros(m) if b is None else np.asarray(b, np.float32)[np.linspace(0, lb - 1, m).astype(int)]
                d += float(np.abs(a_ - b_).mean())
            d /= 2.0     # (a texel that changes texture counts once)
            tot += d
            n += 1
            if d > worst[0]:
                worst = (d, (nd, name))
    return f'palette seams: mean {100 * tot / max(n, 1):.2f} % of the border differs across {int(n)} shared borders, worst {100 * worst[0]:.2f} % at {worst[1]}'


def palette_words(plan, pal, flat, info):
    """Which texture each node's textured slots hold: a role's own texture stays in its slot. Sets plan[nd]['slot'] ({id: slot});
    returns (extras [id], {node: 16 words})."""
    slot_id = {pal.slot[r]: i for r, i in flat.items()}
    extras, words = [], {}
    for nd, pl in plan.items():
        free = [k for k in pal.textured if slot_id.get(k) not in pl['ids']] + (sorted(pal.masks) if FLORA_SIDE[0] else [])
        slot = {slot_id[k]: k for k in pal.textured if slot_id.get(k) in pl['ids']}
        for i in pl['ids']:
            if i not in slot:
                slot[i] = free.pop(0)
        pl['slot'] = slot
        w = ['-'] * 16
        for i, k in slot.items():
            if slot_id.get(k) == i:
                continue
            if i in slot_id.values():
                w[k] = 's' + str(next(s for s, v in slot_id.items() if v == i))
            else:
                if i not in extras:
                    extras.append(i)
                w[k] = 'e' + str(extras.index(i))
        # A textured slot this node doesn't paint keeps the world's text: no weight map, nothing draws from it.
        words[nd] = w
    return extras, words


def module_data_dir(module_dir):
    """Where a build's ModuleData files go. A shadow module's ModuleData is a junction to the live module's, and a file written
    through it reaches the live module (terrain_materials.xml changed the live stamp and dropped its shader cache, 2026-11-01), so
    a linked ModuleData gets ModuleData_build beside it; whoever deploys that world copies those files over."""
    d = os.path.join(module_dir, 'ModuleData')
    if os.path.islink(d) or os.path.isjunction(d):
        d = os.path.join(module_dir, 'ModuleData_build')
        print(f'native ground: {os.path.join(module_dir, "ModuleData")} is a link; this build\'s files go in {d}')
    return d


def write_flora_side(path, nodes, side):
    """terrain_flora_masks_<world>.bin, read by TerrainFloraMasks.cs and gl.read_flora_side: 'CWFM', u32 version 1, nodes x, nodes y; then for
    x, y (x * ny + y) and slots 0-15, u32 size and u64 offset (size 0: no mask); at an offset 64 bytes of the 8 x 8 coarse map the engine
    keeps beside a weight image (0x419470: each cell the largest texel in it), then size x size bytes as the node's PNG rows would be."""
    table, pos, blobs = [], 16 + nodes * nodes * 16 * 12, []
    for x in range(nodes):
        for y in range(nodes):
            s = side.get((x, y)) or {}
            for k in range(16):
                a = s.get(k)
                if a is None:
                    table.append(struct.pack('<IQ', 0, 0))
                    continue
                size = a.shape[0]
                ci = np.arange(size) * 8 // size
                coarse = np.zeros((8, 8), np.uint8)
                np.maximum.at(coarse, (ci[:, None].repeat(size, 1), ci[None, :].repeat(size, 0)), a)
                table.append(struct.pack('<IQ', size, pos))
                blobs.append(coarse.tobytes())
                blobs.append(a.tobytes())
                pos += 64 + size * size
    tmp = path + '.tmp'
    with open(tmp, 'wb') as fh:
        fh.write(b'CWFM' + struct.pack('<III', 1, nodes, nodes))
        for t in table:
            fh.write(t)
        for bl in blobs:
            fh.write(bl)
    os.replace(tmp, path)
    return pos


def palette_texture_bytes(extras, pal, info, modules):
    """What a palette set's extra textures take in the texture arrays, full mip chains, without the files the world's own layers already hold:
    (largest season's bytes, its name, files, {type: bytes}). One season's materials are registered at a time."""
    import terrain_materials as tm
    import tpac
    index = tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
    own = set()
    for r_ in pal.roles:
        for s in tm.SEASONS:
            own.update(tm.merged(pal.blocks[r_], s)[1].values())
    best = (0, 'summer', 0, {})
    for s in tm.SEASONS:
        seen, by = set(), {}
        for i in extras:
            for ty, n in tm.merged(info[i]['xml'], s)[1].items():
                if n in ('', 'none') or n in own or n in seen or n not in index:
                    continue
                seen.add(n)
                by[ty] = by.get(ty, 0) + tpac._chain_bytes(index[n])
        if sum(by.values()) >= best[0]:
            best = (sum(by.values()), s, len(seen), by)
    return best


def _split_lists(n):
    """How many lists 0x450800 makes of n same-sized textures of 1024 px or more: a power of two off the top while more is left, none at 2 or under."""
    k = 1
    while n > 0:
        top = 1 << (n.bit_length() - 1)
        if top <= 2 or n - top <= 0:
            break
        n -= top
        k += 1
    return k


def texture_index(modules):
    import tpac
    return tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])


def palette_censuses(extras, pal, info, modules):
    """[{texture: (format, w, h)}] of the four seasons, as the engine files a world's layers and the palettes' extras."""
    import terrain_materials as tm
    index = texture_index(modules)
    low = len(extras) > tm.LOW_QUALITY_EXTRAS
    if PALETTE_SPLAT_MEAN[0]:
        names = {tm.merged(info[i]['xml'], s)[1].get(t) for i in extras for s in tm.SEASONS for t in ('areamap', 'splattingmap')
                 if tm.merged(info[i]['xml'], s)[1].get('splattingmap') not in ('', 'none', None)} - {'', 'none', None}
        tm.SPLAT_MEAN[0] = texture_means(modules, names)
    return [tm.season_census([tm.merged(pal.blocks[r_], s)[:2] for r_ in pal.roles], [tm.drawn(info[i]['xml'], s)[:2] for i in extras], index, low) for s in tm.SEASONS]


def round_weight_list(filed, centre, others):
    """Nodes that round a weight list of 1024 px or more up to a power of two, so 0x450800 leaves it one list: real maps rather than blank ones, the nearest to
    centre. filed: maps in the list now; others: {node: maps it would file} outside the level. -> ([nodes], maps added), or (None, maps needed) if none add up."""
    need = (1 << filed.bit_length()) - filed if filed & (filed - 1) else 0
    if not need:
        return [], 0
    best = {0: (0.0, [])}   # sum -> least total distance, its nodes
    for nd, f in others.items():
        if not 0 < f <= need:
            continue
        d = max(abs(nd[0] - centre[0]), abs(nd[1] - centre[1]))
        for s, (c, nds) in sorted(best.items(), reverse=True):
            if s + f <= need and (s + f not in best or best[s + f][0] > c + d):
                best[s + f] = (c + d, nds + [nd])
    return (best[need][1], need) if need in best else (None, need)


def palettes_to_budget(nodes, rank_ids, info, flat, slots, means, pal, modules, budget_mb, strips=None):
    """solve_palettes, then, while the extras take more than budget_mb, bar the diffuse that holds least ground per MB only it needs and
    solve again. Returns (plan, diffuses barred). Whole-map curve (2026-11-01): 922 MB -> 600 MB costs 0.1 point of exact ground, 500 MB 1 point,
    and 400 MB falls off a cliff."""
    import terrain_materials as tm
    import tpac
    index = tpac.index([os.path.join(modules, m) for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC')])
    own = {n for r_ in pal.roles for s in tm.SEASONS for n in tm.merged(pal.blocks[r_], s)[1].values()}
    memo = {}

    def files_of(i, s):
        if (i, s) not in memo:
            memo[i, s] = {n: tpac._chain_bytes(index[n]) for n in tm.merged(info[i]['xml'], s)[1].values() if n not in ('', 'none') and n not in own and n in index}
        return memo[i, s]

    if os.environ.get('CWE_PALETTE_DUMP'):
        # (offline replays of this solve: tools/world/palette_budget_replay.py)
        with open(os.environ['CWE_PALETTE_DUMP'], 'wb') as fh:
            pickle.dump(dict(nodes=nodes, rank_ids=rank_ids, info=info, flat=flat, slots=slots, means=means, pal=pal, modules=modules,
                             budget_mb=budget_mb, strips=strips, switches=_switches()), fh, protocol=pickle.HIGHEST_PROTOCOL)
        print(f'native ground: palette solve inputs written to {os.environ["CWE_PALETTE_DUMP"]} (CWE_PALETTE_DUMP)')
    roles = set(flat.values())
    fixed = {info[i]['tex'] for i in roles} | {v['tex'] for v in info.values() if v['role'] == 'road' or HARD_TEX.search(v['tex'])}   # (a road or field keeps its surface: the user's clear road hierarchy)
    barred, gone = set(), []
    while True:
        rank = {nd: {i: (m, 0.0 if info[i]['tex'] in barred else x) for i, (m, x) in rank_ids[nd].items()} for nd in nodes} if barred else rank_ids
        plan = solve_palettes(nodes, rank, info, flat, slots, means, strips)
        if PALETTE_OWN_ROCK[0] and not barred:
            # A settlement's own rock (--palette-own-rock) keeps its diffuse: solve_palettes takes it whatever the budget bars,
            # so barring it never shrank the extras and the loop barred it again forever (the alpha's g2 rebuild, 2026-11-10:
            # 62 min in this loop; the budget bars cliff_a_d, cliff_b_d, terrain_cliff_a_d and vtstt_rock_cliff_b_d map-wide).
            kept_rock = {t for p in OWN_ROCK_PICKS.values() for t, _ in p}
            fixed |= kept_rock
            if kept_rock and budget_mb:
                print(f'native ground: the texture budget keeps the settlements\' own rock: {", ".join(sorted(kept_rock))}')
        if not budget_mb:
            return plan, gone
        use = {i for p in plan.values() for i in p['ids']}
        size, season = 0, None
        for s in tm.SEASONS:
            all_ = {}
            for i in use:
                all_.update(files_of(i, s))
            if sum(all_.values()) >= size:
                size, season, files = sum(all_.values()), s, all_
        if size / 1048576 <= budget_mb:
            return plan, gone
        held = {}
        for i in use:
            for n in files_of(i, season):
                held.setdefault(n, set()).add(info[i]['tex'])
        only = {}
        for n, ts in held.items():
            if len(ts) == 1:
                t = next(iter(ts))
                only[t] = only.get(t, 0) + files[n]
        area = {}
        for nd in nodes:
            for i in plan[nd]['ids']:
                area[info[i]['tex']] = area.get(info[i]['tex'], 0.0) + rank_ids[nd].get(i, (0.0,))[0]
        # (never a diffuse already barred: if one is still in use, barring it again changes nothing and would loop)
        can = sorted(t for t in only if t not in fixed and t not in barred)
        if not can:
            return plan, gone     # (the check after writing stops the build)
        t = min(can, key=lambda t: area.get(t, 0.0) / only[t])
        barred.add(t)
        gone.append(t)


def write_palettes(M, scene_name, nodes, node_size, plan, pal, flat, info):
    """terrain_palettes_<world>.txt (TerrainPalettes.cs) and ModuleData/terrain_materials.xml, the second keeping the materials it
    already has: a world put back after a failed build still finds its own. Returns the report's counts."""
    import terrain_materials as tm
    extras, words = palette_words(plan, pal, flat, info)
    ids, rows = {}, []
    for nd, w in sorted(words.items()):
        k = ' '.join(w)
        pid = ids.setdefault(k, len(ids) + 1)
        rows.append(f'node {nd[0]} {nd[1]} {pid}')
    modules = os.path.dirname(os.path.abspath(M))
    fills, short = tm.pick_fill(palette_censuses(extras, pal, info, modules), texture_index(modules))
    print(f'native ground: {len(fills)} fillers for the texture lists' + ''.join(f'; {s}' for s in short))
    lines = [f'world {nodes} {nodes} {node_size:g}'] + [f'extra cwe_t{i}' for i in extras] + [f'fill {f} {px} cwe_fill_{n}' for f, px, n in fills] + [f'palette {pid} {k}' for k, pid in ids.items()] + rows
    with open(os.path.join(M, f'terrain_palettes_{scene_name}.txt'), 'w', encoding='utf-8', newline='') as fh:
        fh.write(NL.join(lines) + NL)
    if PALETTE_SPLAT_MEAN[0]:
        n_ = [i for i in extras if tm.drawn(info[i]['xml'], 'summer')[1] != tm.merged(info[i]['xml'], 'summer')[1]]
        print(f'native ground: --palette-splat-mean: {len(n_)} extras with a splatting map written with its native mean: ' + ', '.join(
            f"cwe_t{i} {tm.drawn(info[i]['xml'], 'summer')[0]['albedo_factor_color']}" for i in n_))
    tm.update_materials(os.path.join(module_data_dir(M), 'terrain_materials.xml'), [(f'cwe_t{i}', info[i]['xml']) for i in extras] + [(f'cwe_fill_{n}', tm.fill_layer(n)) for _, _, n in fills])
    return len(extras), len(ids)


# ---------------------------------------------------------------------------------------------------------------------
# Campaign-map rasters

class RegionMaps:
    """Campaign map data in world metres: battle scene per spot (battle_index.bin), terrain type (Main_map navmesh),
    map-tree coverage per kind (Main_map flora.bin), and how Nordic the surroundings are."""

    @classmethod
    def load(cls, M, modules=None, naval=True, scale=None):
        """scale: metres a campaign map unit of the world being built (its cells' world_meta 'scale'; 75 for the 1.5x
        cwe_naval_x15). None = world_meta_naval.txt's (50), as before. The cache is per scale."""
        modules = modules or os.path.dirname(os.path.abspath(M))
        export = 'export_naval' if naval else 'export'
        main_map = os.path.join(modules, 'NavalDLC' if naval else 'SandBox', 'SceneObj', 'Main_map')
        meta_f = os.path.join(M, 'world_meta_naval.txt' if naval else 'world_meta.txt')
        srcs = [os.path.join(M, export, 'battle_index.bin'), os.path.join(main_map, 'navmesh.bin'), os.path.join(main_map, 'flora.bin'), meta_f]
        stamp = '|'.join(f'{os.path.getsize(p)}:{int(os.path.getmtime(p))}' for p in srcs) + f':{ROLE_VERSION}' + (f':scale{scale:g}:trees2' if scale and abs(scale - 50.0) > 1e-6 else '')   # trees2: forest area scales (2026-10-25)
        cp = os.path.join(gl.CACHE_DIR, f'regionmaps_{export}' + (f'_s{scale:g}' if scale and abs(scale - 50.0) > 1e-6 else '') + '.pkl')
        if os.path.exists(cp):
            with open(cp, 'rb') as fh:
                r = pickle.load(fh)
            if r.stamp == stamp:
                return r
        r = cls()
        r.stamp = stamp
        r.build(M, modules, export, main_map, meta_f, scale=scale)
        os.makedirs(gl.CACHE_DIR, exist_ok=True)
        with open(cp, 'wb') as fh:
            pickle.dump(r, fh, protocol=pickle.HIGHEST_PROTOCOL)
        return r

    def build(self, M, modules, export, main_map, meta_f, scale=None):
        import nmg
        import rnm
        _GROUP_MODULES[0] = modules
        meta = dict(l.strip().split('=', 1) for l in open(meta_f) if '=' in l)
        self.scale = float(scale) if scale else float(meta.get('scale', 50))
        tmeta = dict(l.strip().split('=', 1) for l in open(os.path.join(M, export, 'terrain_meta.txt')) if '=' in l)
        nd = tmeta['node'].split(',')
        self.map_size = (int(nd[2]) - 1) * float(nd[3])
        self.world = self.map_size * self.scale
        bm = dict(l.strip().split('=') for l in open(os.path.join(M, export, 'battle_index_meta.txt')) if '=' in l)
        bw, bh = int(bm['width']), int(bm['height'])
        raw = np.fromfile(os.path.join(M, export, 'battle_index.bin'), np.uint8).reshape(bh, bw, 2)
        info = battle_scene_info(modules)
        idx_scene = {}
        for sid, i in info.items():
            if i['naval']:
                continue
            for k in i['indices']:
                idx_scene[k] = sid
        self.scenes = sorted(set(idx_scene.values()))
        code_of = {sid: k + 1 for k, sid in enumerate(self.scenes)}
        lut = np.zeros(256, np.uint16)
        for k, sid in idx_scene.items():
            if 0 <= k < 256:
                lut[k] = code_of[sid]
        self.code = lut[raw[..., 0]]
        self.cell = self.world / bw
        # Filled: sea and naval cells take the nearest land region (beaches, islands, coastal fallback).
        filled = self.code.copy()
        for _ in range(400):
            z = filled == 0
            if not z.any():
                break
            for sh in ((0, 1), (0, -1), (1, 0), (-1, 0)):
                nb = np.roll(filled, sh, axis=(0, 1))
                put = z & (nb > 0)
                filled[put] = nb[put]
                z &= ~put
        self.filled = filled
        self.groups = [scene_group(s, modules) for s in self.scenes]
        nord = np.array([0.0] + [1.0 if g == 'nord' else 0.0 for g in self.groups], np.float32)
        self.nordic_map = box_blur(nord[filled][None], 20)[0]
        # Terrain types: the campaign navmesh faces rasterised at 25 m.
        self.tstep = 25.0
        n = int(math.ceil(self.world / self.tstep))
        img = Image.new('L', (n, n), 0)
        dr = ImageDraw.Draw(img)
        nm = nmg.read(rnm.read(os.path.join(main_map, 'navmesh.bin')), prefixed=False)
        k = self.scale / self.tstep
        for f in nm.faces:
            pts = [(nm.vertices[v][0] * k, nm.vertices[v][1] * k) for v in f['verts']]
            if len(pts) >= 3:
                dr.polygon(pts, fill=int(f['ints'][2]) & 255)
        self.ttype = np.array(img, np.uint8)
        self.med = mediterranean(modules, main_map, self.scale, self.world, self.tstep, self.ttype)
        # Map trees: FLR2 records (u32 name length, name, u32 1, 20 floats; position = floats 12-14, map units).
        b = open(os.path.join(main_map, 'flora.bin'), 'rb').read()
        cnt = struct.unpack_from('<I', b, 8)[0]
        o = 12
        pos = {'conifer': [], 'broadleaf': [], 'acacia': []}
        for _ in range(cnt):
            ln = struct.unpack_from('<I', b, o)[0]
            name = b[o + 4:o + 4 + ln].decode('utf-8', 'replace')
            o += 4 + ln + 4
            f = struct.unpack_from('<20f', b, o)
            o += 80
            kind = 'conifer' if ('spruce' in name or 'pine' in name or 'fir' in name) else ('acacia' if 'acacia' in name else 'broadleaf')
            pos[kind].append((f[12], f[13]))
        self.trees = {}
        # A map tree stands for a patch of forest that grows with the map: TREE_RADIUS2 and the 75 m smoothing are for
        # 50 m a map unit, so at 75 m (the 1.5x cwe_naval_x15) a tree covers 2.25x the area over a 1.5x wider blur, and
        # the forests keep the campaign map's shape and share of the land (they were a third thinner in x15's pass 1).
        ks = self.scale / 50.0
        for kind, p in pos.items():
            a = np.array(p, np.float64).reshape(-1, 2) * self.scale
            h2, _, _ = np.histogram2d(a[:, 1], a[:, 0], bins=n, range=[[0, n * self.tstep], [0, n * self.tstep]])
            dens = gauss_blur(h2.astype(np.float32), 75.0 * ks / self.tstep) / (self.tstep * self.tstep)
            self.trees[kind] = (1.0 - np.exp(-dens * TREE_RADIUS2 * ks * ks)).astype(np.float16)
        print(f'region maps: {len(self.scenes)} battle scenes on the index, terrain types and {cnt} map trees '
              f'(conifer {len(pos["conifer"])}, broadleaf {len(pos["broadleaf"])}, acacia {len(pos["acacia"])})')

    def _cells(self, X, Y):
        h, w = self.code.shape
        return (np.clip((Y / self.cell).astype(np.int64), 0, h - 1), np.clip((X / self.cell).astype(np.int64), 0, w - 1))

    def region_code(self, X, Y):
        i, j = self._cells(X, Y)
        return self.code[i, j]

    def filled_code(self, X, Y):
        i, j = self._cells(X, Y)
        return self.filled[i, j]

    def nordic(self, X, Y):
        return bilinear(self.nordic_map, X / self.cell - 0.5, Y / self.cell - 0.5)

    def terrain(self, X, Y):
        n = self.ttype.shape[0]
        return self.ttype[np.clip((Y / self.tstep).astype(np.int64), 0, n - 1), np.clip((X / self.tstep).astype(np.int64), 0, n - 1)]

    def tree_cov(self, X, Y):
        fx, fy = X / self.tstep - 0.5, Y / self.tstep - 0.5
        return {k: bilinear(v, fx, fy).astype(np.float32) for k, v in self.trees.items()}

    def med_cov(self, X, Y):
        """How Mediterranean the land is (0..1): see mediterranean()."""
        m = getattr(self, 'med', None)
        if m is None:
            return np.zeros(np.shape(X), np.float32)
        k = m.shape[0] / (self.world / self.tstep)
        return bilinear(m, X / self.tstep * k - 0.5, Y / self.tstep * k - 0.5).astype(np.float32)


MED_SOUTH = (380.0, 330.0)   # campaign map y: the Empire's land turns Mediterranean from the first (0) to the second (1)
MED_COAST_Y = 520.0           # the Empire's coasts are Mediterranean south of this map y
MED_COAST = (3500.0, 1500.0)  # m from the sea: no coast share beyond the first, full within the second
MED_CELL = 250.0              # m: the share's grid
MED_KEEP = (4000.0, 6000.0)   # m at 50 m a map unit: no share within the first of a non-Empire, non-Aserai town or castle, full past the second


def mediterranean(modules, main_map, scale, world, tstep, ttype):
    """The Mediterranean share of the land on a MED_CELL m grid (float16): the Empire's south (its nearest settlement
    Empire, south of MED_SOUTH), the Empire's coasts (south of MED_COAST_Y) and the Aserai coast (within MED_COAST of the
    campaign's sea), blurred over 1.5 km."""
    import xml.etree.ElementTree as ET
    mod = os.path.basename(os.path.dirname(os.path.dirname(main_map)))
    sx = os.path.join(modules, mod, 'ModuleData', 'settlements.xml')
    pts, cus, forts = [], [], []
    if os.path.exists(sx):
        for st in ET.parse(sx).getroot().iter('Settlement'):
            sid = st.get('id') or ''
            if sid.startswith(('town_', 'castle_', 'village_')) and st.get('posX'):
                pts.append((float(st.get('posX')), float(st.get('posY'))))
                cus.append((st.get('culture') or '').split('.')[-1])
                forts.append(not sid.startswith('village_'))
    n = int(math.ceil(world / MED_CELL))
    if not pts:
        return np.zeros((n, n), np.float16)
    P = np.array(pts, np.float64) * scale
    emp = np.array([c == 'empire' for c in cus])
    ase = np.array([c == 'aserai' for c in cus])
    gx = (np.arange(n) + 0.5) * MED_CELL
    GX, GY = np.meshgrid(gx, gx)
    near = np.zeros((n, n), np.int64)
    best = np.full((n, n), np.inf)
    for k in range(len(P)):
        d = (GX - P[k, 0]) ** 2 + (GY - P[k, 1]) ** 2
        m = d < best
        best[m], near[m] = d[m], k
    ymap = GY / scale
    south = np.clip((MED_SOUTH[0] - ymap) / (MED_SOUTH[0] - MED_SOUTH[1]), 0, 1)
    # distance to the campaign's sea (CoastalSea / OpenSea faces), cell steps
    st_ = max(1, int(round(MED_CELL / tstep)))
    t = ttype[:n * st_:st_, :n * st_:st_]
    sea = np.isin(t, [TERRAIN['CoastalSea'], TERRAIN['OpenSea']])
    sea = np.pad(sea, ((0, n - sea.shape[0]), (0, n - sea.shape[1])))
    dist = np.where(sea, 0.0, np.inf)
    reach = int(MED_COAST[0] / MED_CELL) + 1
    cur = sea.copy()
    for k in range(1, reach + 1):
        grow = cur.copy()
        grow[1:] |= cur[:-1]; grow[:-1] |= cur[1:]; grow[:, 1:] |= cur[:, :-1]; grow[:, :-1] |= cur[:, 1:]
        new = grow & ~cur
        dist[new] = k * MED_CELL
        cur = grow
    coast = np.clip((MED_COAST[0] - dist) / (MED_COAST[0] - MED_COAST[1]), 0, 1)
    e, a = emp[near], ase[near]
    med = np.where(e, np.maximum(south, coast * (ymap < MED_COAST_Y)), 0.0) + np.where(a, coast, 0.0)
    med = np.clip(gauss_blur(med.astype(np.float32), 1500.0 / MED_CELL / 2.0), 0, 1)
    # Another culture's towns and castles keep their own land's look: the Empire's border villages and coasts reached
    # Vlandian ground (Sargot, 2026-10-26: Mediterranean 0.14 within 3 km, from castle_EW5 and castle_village_EW4_2 across
    # Right Whale Bay, where the battle scenes the campaign names are all green plains).
    other = np.array([f and c not in ('empire', 'aserai') for f, c in zip(forts, cus)])
    if other.any():
        k_ = scale / 50.0
        dmin = np.full((n, n), np.inf)
        for px, py in P[other]:
            dmin = np.minimum(dmin, np.hypot(GX - px, GY - py))
        med *= np.clip((dmin - MED_KEEP[0] * k_) / ((MED_KEEP[1] - MED_KEEP[0]) * k_), 0, 1)
    print(f'region maps: Mediterranean share on {float((med > 0.5).mean()):.1%} of the map ({float((med > 0.5)[~sea].mean()):.1%} of its land)')
    return med.astype(np.float16)


def parse_stamp(specs, towns):
    """--stamp-pilot values -> [(x, y, r)] in the settlements' .world frame: 'town_V1:3000' (a settlement's centre) or 'x,y,r';
    'none' drops them all."""
    out = []
    by_id = {t.id: t for t in towns or ()}
    for spec in specs or ():
        for part in str(spec).split(';'):
            part = part.strip()
            if not part or part == 'none':
                continue
            if ':' in part:
                sid, r = part.split(':', 1)
                t = by_id.get(sid.strip())
                if t is None:
                    print(f'native ground: stamp pilot {sid}: no such settlement in this build (skipped)')
                    continue
                out.append((float(t.world[0]), float(t.world[1]), float(r)))
            else:
                x, y, r = (float(v) for v in part.split(','))
                out.append((x, y, r))
    return [] if any(str(s).strip() == 'none' for s in specs or ()) else out


FLAGS_FILE = 'native_ground_flags.txt'   # the conversion's switches for the gate (ground_stats reads it): one per line


def write_flags(M):
    with open(os.path.join(M, FLAGS_FILE), 'w', encoding='utf-8') as fh:
        fh.write(f'big_tier {int(bool(BIG_TIER[0]))}{NL}ground_palettes {int(bool(GROUND_PALETTES[0]))}{NL}' + (f'role_blades 1{NL}' if ROLE_BLADES[0] else '')
                 + (f'meadow_native 1{NL}' if MEADOW_NATIVE[0] else '') + (f'olive_groves 1{NL}' if OLIVE_GROVES[0] else '') + (f'no_desert_rock 1{NL}' if NO_DESERT_ROCK[0] else '') + (f'no_nord_rock 1{NL}' if NO_NORD_ROCK[0] else '') + (f'meadow_mix 1{NL}' if MEADOW_MIX[0] else '') + (f'wood_edge 1{NL}' if WOOD_EDGE[0] else '') + (f'road_kit 1{NL}' if ROAD_KIT[0] else '') + (f'road_edges 1{NL}' if ROAD_KIT[0] and ROAD_EDGES[0] else '') + (f'bank_kit 1{NL}' if BANK_KIT[0] else '') + (f'flora_count 1{NL}' if FLORA_COUNT[0] else '') + (f'native_step 1{NL}' if NATIVE_STEP[0] else '') + (f'dry_meadow {",".join(DRY_MEADOW)}{NL}' if DRY_MEADOW else ''))


def read_flags(M):
    """The world's conversion switches (as its build wrote them) into this process, so the gate converts native ground the
    way the world was painted."""
    p = os.path.join(M, FLAGS_FILE)
    if os.path.exists(p):
        for line in open(p, encoding='utf-8'):
            k, _, v = line.strip().partition(' ')
            if k == 'big_tier':
                BIG_TIER[0] = v == '1'
            elif k == 'ground_palettes':
                GROUND_PALETTES[0] = v == '1'
            elif k == 'role_blades':
                ROLE_BLADES[0] = v == '1'
            elif k == 'meadow_native':
                MEADOW_NATIVE[0] = v == '1'
            elif k == 'olive_groves':
                OLIVE_GROVES[0] = v == '1'
            elif k == 'no_desert_rock':
                NO_DESERT_ROCK[0] = v == '1'
            elif k == 'no_nord_rock':
                NO_NORD_ROCK[0] = v == '1'
            elif k == 'meadow_mix':
                MEADOW_MIX[0] = v == '1'
            elif k == 'wood_edge':
                WOOD_EDGE[0] = v == '1'
            elif k == 'road_kit':
                ROAD_KIT[0] = v == '1'
            elif k == 'road_edges':
                ROAD_EDGES[0] = v == '1'
                if ROAD_EDGES[0]:
                    apply_road_edges()
            elif k == 'bank_kit':
                BANK_KIT[0] = v == '1'
            elif k == 'flora_count':
                FLORA_COUNT[0] = v == '1'
            elif k == 'native_step':
                NATIVE_STEP[0] = v == '1'
            elif k == 'dry_meadow':
                DRY_MEADOW[:] = [e for e in v.split(',') if e in EXTRA_FLORA]


def gauss_blur(a, sigma):
    r = int(math.ceil(3 * sigma))
    x = np.arange(-r, r + 1)
    k = np.exp(-x * x / (2 * sigma * sigma))
    k /= k.sum()
    a = np.apply_along_axis(lambda v: np.convolve(np.pad(v, r, mode='edge'), k, 'valid'), 0, a)
    return np.apply_along_axis(lambda v: np.convolve(np.pad(v, r, mode='edge'), k, 'valid'), 1, a)


# ---------------------------------------------------------------------------------------------------------------------
# Painter

class Painter:
    """Paints the role coverage of any window of the world (world metres) at any resolution."""

    def __init__(self, ctx):
        self.ctx = ctx
        self.pal = ctx['pal']
        self.R = len(self.pal.roles) + len(self.pal.extras)   # (--dry-meadow: the dry roles' planes after the 16, then a palette node's channels)
        self.ex = [self.pal.slot[e] for e in self.pal.extras]
        self.s = self.pal.slot
        with open(ctx['regionmaps'], 'rb') as fh:
            self.rm = pickle.load(fh)
        _GROUP_MODULES[0] = ctx['modules']
        self.H = np.load(ctx['H'], mmap_mode='r')
        self.slope = np.load(ctx['slope'], mmap_mode='r')
        self.lap = np.load(ctx['lap'], mmap_mode='r')
        self.W = np.load(ctx['water'], mmap_mode='r') if ctx.get('water') else None
        self.Hl = np.load(ctx['Hland'], mmap_mode='r') if ctx.get('Hland') else None   # (--paint-fine-land: fine_land_grid)
        self.sp, self.cx0, self.cy0, self.sea = ctx['sp'], ctx['cx0'], ctx['cy0'], ctx['sea']
        self.stamp = [tuple(map(float, p)) for p in ctx.get('stamp') or ()]
        self.tile_trees = bool(ctx.get('tile_trees'))
        self.stamp_all = bool(ctx.get('stamp_all'))       # --stamp-all: the campaign overlays off on every region
        # ... but the campaign forests kept outside the pilots (unless --stamp-all-no-forests): the battle index names forest
        # scenes for few of them (17 % of the wooded cells sit in a region whose scene has trees on 15 % of its ground or
        # more), so without them most of the map's woods would go; they stay as their own stamp of the native forest
        # scenes (the gate's "forest in" rows).
        self.stamp_forests = bool(ctx.get('stamp_forests', True))
        # --stamp-all-rock: the slope rock's start outside the pilots with --stamp-all (STAMP_ROCK = the pilot's 35 deg; the
        # campaign rule was 24, 16 on Mountain). 35 leaves the 16-35 deg ridges (about 60 km2, 4 % of the land) green.
        self.stamp_all_rock = float(ctx.get('stamp_all_rock') or STAMP_ROCK)
        self.roles_meta = ctx['scene_roles']        # sid -> (npy, meta)
        self.slot_maps = ctx.get('slot_maps') or {}  # --flora-palettes: sid -> (npy raw weights of its slot layers, meta, [slot ids])
        self._slot_arrays = {}
        self._v = None                              # --flora-palettes: what the last paint gave tile ground (see _palette_keep)
        self.tiles = ctx['tiles']                   # sampling centres in the file (build_stitched_world --tile-spread)
        code_of = {sid: k + 1 for k, sid in enumerate(self.rm.scenes)}
        self.tile_codes = np.array([code_of.get(t[3], -1) for t in self.tiles], np.int32)
        self.tile_xy = np.array([(t[0], t[1]) for t in self.tiles], np.float64).reshape(-1, 2)
        self._roles = {}
        self.towns = ctx['towns']                   # [(id, x0, y0, step, npy cov, npy tt, rows, cols, digest)]
        self._towns = {}
        self.roads = ctx['roads']                   # [dict(pts=array (n, 2) world metres, tier, surface)]
        self.road_bb = [(r['pts'][:, 0].min(), r['pts'][:, 1].min(), r['pts'][:, 0].max(), r['pts'][:, 1].max()) for r in self.roads]
        self.flora_scale = ctx.get('flora_scale', 1.0)
        self.D = ctx.get('tile_spacing', 600.0)
        self.group_code = np.array([0] + [GROUPS.index(g) for g in self.rm.groups], np.int8)
        self.pm = self.pal.pm
        self.flat_id = ctx.get('flat_ids') or {}
        self.ids_meta = ctx.get('scene_ids') or {}   # sid -> (npy, meta): the palette nodes' scenes
        self.town_ids = ctx.get('town_ids') or {}    # index in towns -> (npy, ids)
        self.town_keep = ctx.get('town_keep') or []  # --road-through-settlements: walled keeps [(x, y, r)], map metres
        self.cores = ctx.get('cores') or {}          # index in towns -> (x, y, radius): the settlement cores (PALETTE_CORE)
        self.palette_nodes = set(ctx.get('palette_nodes') or ())
        self.side = bool(ctx.get('flora_side'))
        self.region_fine = float(ctx.get('region_fine') or 0.0)
        self._ids, self._town_id_arrays = {}, {}
        self._plan = None

    def ids_near(self, x0, y0, size):
        """The global ids a window can show: its tiles' scenes, its settlements and the flat roles."""
        out = set(self.flat_id.values())
        r_ = 1.3 * self.D
        near = np.nonzero((self.tile_xy[:, 0] > x0 - r_) & (self.tile_xy[:, 0] < x0 + size + r_) &
                          (self.tile_xy[:, 1] > y0 - r_) & (self.tile_xy[:, 1] < y0 + size + r_))[0] if len(self.tiles) else ()
        for k in near:
            m = self.ids_meta.get(self.tiles[k][3])
            if m:
                out.update(m[1]['ids'])
        for k, (npy, ids) in self.town_ids.items():
            tid, wx0, wy0, step, _, _, nr, nc, _ = self.towns[k]
            if not (wx0 + (nc - 1) * step < x0 or wx0 > x0 + size or wy0 + (nr - 1) * step < y0 or wy0 > y0 + size):
                out.update(ids)
        return sorted(out)

    def channel_of(self, i):
        plan = self._plan
        if 'kept' in plan:
            return plan['chan'].get(i)     # (a node with its bands: every source apart until _merge_flats)
        return plan['chan'].get(plan['to'].get(i, i))

    def palette_plan(self, pl, x0, y0, size):
        """The painter's plan for a palette node: its kept textures' channels first, then a channel for each other source, so a band can
        ease each source on its own."""
        chan = {i: self.R + j for j, i in enumerate(pl['ids'])}
        for i in self.ids_near(x0, y0, size):
            if i not in chan:
                chan[i] = self.R + len(chan)
        return dict(chan=chan, to=pl['to'], bands=pl['bands'], borders=pl['borders'], kept=len(pl['ids']))

    # -- samplers
    def overlay(self, X, Y):
        """The campaign overlays' strength (0 inside a battle-stamp pilot, easing to 1 over STAMP_EASE beyond it; 0
        everywhere with --stamp-all), or None where no pilot reaches (full strength, the old painting)."""
        if self.stamp_all:
            return np.zeros(X.shape, np.float32)
        return self.pilot_overlay(X, Y)

    def pilot_overlay(self, X, Y):
        """0 inside the pilots (the tile flora's and tile trees' area, whatever --stamp-all does), easing to 1, or None."""
        if not self.stamp:
            return None
        lx, ly = X, Y                                     # (the settlements' world frame, as paint_towns compares)
        x0, x1, y0, y1 = float(lx.min()), float(lx.max()), float(ly.min()), float(ly.max())
        near = [(sx, sy, r) for sx, sy, r in self.stamp
                if math.hypot(max(x0 - sx, 0, sx - x1), max(y0 - sy, 0, sy - y1)) < r + STAMP_EASE]
        if not near:
            return None
        o = np.ones(X.shape, np.float32)
        for sx, sy, r in near:
            o = np.minimum(o, np.clip((np.hypot(lx - sx, ly - sy) - r) / STAMP_EASE, 0, 1).astype(np.float32))
        return o

    def _grid(self, grid, X, Y):
        return bilinear(grid, (X - self.cx0) / self.sp, (Y - self.cy0) / self.sp)

    def scene_cov(self, sid, sx, sy):
        if sid not in self._roles:
            npy, meta = self.roles_meta[sid]
            self._roles[sid] = (np.load(npy, mmap_mode='r'), meta)
        cov, m = self._roles[sid]
        h, w = cov.shape[1:]
        iy = np.clip(np.round((sy - m['y0']) / m['spacing']).astype(np.int64), 0, h - 1)
        ix = np.clip(np.round((sx - m['x0']) / m['spacing']).astype(np.int64), 0, w - 1)
        if self._plan is None:
            return cov[:, iy, ix].astype(np.float32) / 255.0
        # A palette node: the masks from the roles, the ground from the scene's own textures.
        out = np.zeros((self.R + len(self._plan['chan']),) + iy.shape, np.float32)
        for k_ in self.pal.masks + self.ex:
            out[k_] = cov[k_][iy, ix].astype(np.float32) / 255.0
        if sid not in self._ids:
            npy, meta_ = self.ids_meta[sid]
            self._ids[sid] = (np.load(npy, mmap_mode='r'), meta_['ids'])
        arr, ids = self._ids[sid]
        for j, i in enumerate(ids):
            ch = self.channel_of(i)
            if ch is not None:
                out[ch] += arr[j][iy, ix].astype(np.float32) / 255.0
        return out

    def tile_noise(self, X, Y, k):
        return vnoise(X, Y, 25.0, 1000 + int(k)) * 2 - 1

    def town_window(self, k):
        if k not in self._towns:
            tid, x0, y0, step, npy, tnpy, _, _, _ = self.towns[k]
            self._towns[k] = (np.load(npy, mmap_mode='r'), np.load(tnpy, mmap_mode='r'))
        return self._towns[k]

    # -- painting
    def paint(self, x0, y0, size, res, fold=None, plan=None):
        """Role coverage [R, res, res]. plan (a palette node): dict(chan {id: channel from R up}, to {dropped id: kept id}, bands): the
        textured ground comes back in those channels, the flat roles' channels empty."""
        self._plan = plan
        try:
            if plan and 'kept' in plan:
                # (the bands keep to the node's own window, which a caller painting part of a node sets)
                plan.setdefault('win', (x0, y0, size))
                step = size / (res - 1)
                m = int(np.ceil(PALETTE_MARGIN / step))
                cov = self._paint(x0 - m * step, y0 - m * step, size + 2 * m * step, res + 2 * m, fold, plan)[:, m:m + res, m:m + res]
                if self._v is not None:
                    self._v = {k: (v[m:m + res, m:m + res] if isinstance(v, np.ndarray) else v) for k, v in self._v.items()}
                return cov
            return self._paint(x0, y0, size, res, fold, plan)
        finally:
            self._plan = None

    def _merge_flats(self, cov, plan, X, Y, x0, y0, size):
        """A palette node's overlays (road, rock, beach, soil ...) join their textures' channels; then the border bands."""
        s = self.s
        s_r = self.R
        for r, i in self.flat_id.items():
            ch = self.channel_of(i)
            if ch is not None:
                cov[ch] += cov[s[r]]
            cov[s[r]] = 0
        if 'kept' not in plan:
            return
        x0, y0, size = plan['win']
        # Each source goes to its node's own choice, or within a band to what the two sides agreed on for that border. Near a corner the
        # nearer border goes first, so each border's line is wholly its own; a source both sides of a border keep stays itself towards it.
        fade = {side: np.clip(1.0 - d_ / PALETTE_BAND, 0, 1).astype(np.float32) for side, d_ in
                (('W', X - x0), ('E', x0 + size - X), ('S', Y - y0), ('N', y0 + size - Y)) if side in plan['borders']}
        share = {}
        for side, f_ in fade.items():
            w_ = f_.copy()
            for other, g_ in fade.items():
                if other != side:
                    w_ *= np.where((g_ > f_) | ((g_ == f_) & (other < side)), 1.0 - g_, 1.0).astype(np.float32)
            share[side] = w_
        targets = {}
        for side, i, t in plan['bands']:
            targets.setdefault(i, {})[side] = plan['chan'][t]
        n = plan['kept']
        out = np.zeros((n,) + X.shape, np.float32)
        for i, ch in plan['chan'].items():
            src = cov[ch]
            if not src.any():
                continue
            own = plan['chan'].get(plan['to'].get(i, i))
            mine = targets.get(i, {})
            left = src.copy()
            for side, w_ in share.items():
                moved = src * w_
                left -= moved
                to_ch = mine.get(side, own)
                if to_ch is not None and to_ch - s_r < n:
                    out[to_ch - s_r] += moved
            if own is not None and own - s_r < n:
                out[own - s_r] += left
        cov[s_r:s_r + n] = out
        cov[s_r + n:] = 0

    def _paint(self, x0, y0, size, res, fold, plan):
        s, pal, R = self.s, self.pal, self.R
        self._v = None
        t = np.linspace(0.0, size, res)
        X, Y = np.meshgrid(x0 + t, y0 + t)
        step = size / (res - 1)
        Hs = self._grid(self.H, X, Y)
        if self.Hl is not None:
            # --paint-fine-land: the land, sea floor, beach, inland-water and tree-under-sea tests below on the lower of the coarse
            # ground and the fine ground the game draws (fine_land_grid)
            Hs = np.minimum(Hs, self._grid(self.Hl, X, Y))
        slope = self._grid(self.slope, X, Y)
        lap = self._grid(self.lap, X, Y)
        sea = self.sea
        K = len(plan['chan']) if plan else 0
        cov = np.zeros((R + K, res, res), np.float32)
        land = Hs > sea - 1.0
        if not land.any():
            cov[s['base_soil']] = 1.0      # all sea floor
            if plan:
                self._merge_flats(cov, plan, X, Y, x0, y0, size)
            return cov
        # 1. Region key, jittered.
        jx = (fbm(X, Y, 200.0, 11) - 0.5) * 180.0
        jy = (fbm(X, Y, 200.0, 12) - 0.5) * 180.0
        if self.region_fine:
            jx = jx + (fbm(X, Y, 40.0, 13) - 0.5) * 2.0 * self.region_fine
            jy = jy + (fbm(X, Y, 40.0, 14) - 0.5) * 2.0 * self.region_fine
        key = self.rm.filled_code(X + jx, Y + jy).astype(np.int32)
        del jx, jy
        # 2. Native tiles.
        assigned = np.zeros((res, res), bool)
        if len(self.tiles):
            r_ = 1.3 * self.D
            near = np.nonzero((self.tile_xy[:, 0] > x0 - r_) & (self.tile_xy[:, 0] < x0 + size + r_) &
                              (self.tile_xy[:, 1] > y0 - r_) & (self.tile_xy[:, 1] < y0 + size + r_))[0]
            near = [k for k in near if self.tiles[k][3] in self.roles_meta]
            if near:
                tc, assigned, tidx = gl.tile_coverage(X, Y, key, [self.tiles[k] for k in near], self.tile_codes[near],
                                                      self.scene_cov, R + K, self.D, noise=self.tile_noise, tile_ids=near)
                cov += tc
                del tc
                if FLORA_PALETTES[0]:
                    # What the overlays below leave of the tile's ground, for _palette_keep (each rule that takes flora off
                    # the roles takes it off here too).
                    self._v = dict(idx=tidx, near=near, X=X, Y=Y, assigned=assigned, clear=np.ones(X.shape, np.float32),
                                   town=np.ones(X.shape, np.float32), ff0=cov[s['forest_floor']].copy())
        # 3. Fallback recipes.
        rest = land & ~assigned
        if rest.any():
            fb = self.fallback(X[rest], Y[rest], key[rest], lap[rest])
            if self.pm:
                for rr, fl_ in FLAT_OF.items():       # (a recipe's flora role is a mask: its ground under it)
                    fb[s[fl_]] += fb[s[rr]]
            cov[:R, rest] = fb
            del fb
        # Seams between tiles and recipes: the flat ground roles are smoothed over 2 texels; flora stays crisp.
        flat = [s[r] for r in FLAT_ROLES] + list(range(R, R + K))
        flo = [s[r] for r in FLORA_ROLES]
        rad = max(0, int(round(2 * 3.2 / step)))
        if rad:
            fc = box_blur(cov[flat], rad)
            fsum = fc.sum(0)
            room = 1.0 if self.pm else np.clip(1.0 - cov[flo].sum(0), 0, 1)
            cov[flat] = fc * (room / np.maximum(fsum, 1e-6))
            del fc
        nordic = self.rm.nordic(X, Y) > 0.5
        textured = pal.textured + list(range(R, R + K))
        # What a texture overlay thins: with the flora roles on masks they are thinned as they were among the textures.
        thinned = textured + (flo + self.ex if self.pm else [])
        # 4a. Sea floor: bare ground (rock where steep), no flora.
        wet = ~land
        cov[:, wet] = 0.0
        cov[s['base_soil'], wet] = 1.0
        if SEA_FLOOR_PAINT[0]:
            # --sea-floor-paint (S5 W7, 2026-11-10): the beach band's culture paint under the water too -- pebbles in the north and
            # on the temperate coasts, sand on the desert and steppe coasts. Native's clear water shows its bed: Aserai sand
            # (river_bt_aserai_01), Vlandian pebbles (river_bt_vlandia_01); ours showed soil and grass (Mabwaz, g2). 'pebbles' is
            # base_soil's alias (no pebble slot since 2026-10-25), so only the desert and steppe floors change, to sand; a Vlandian
            # pebble bed would need a texture slot of its own.
            dry_w = np.isin(self.group_code[key], [GROUPS.index('steppe'), GROUPS.index('desert')])
            cov[s['base_soil'], wet] = 0.0
            cov[s['sand'], wet & dry_w] = 1.0
            cov[s['pebbles'], wet & ~dry_w] = 1.0
        # 4b. Beach band: pebbles in the north, sand in the south, no flora.
        beach = land & (Hs < sea + 2.5 + 2.0 * (vnoise(X, Y, 40.0, 31) - 0.5))
        if self._v is not None:
            self._v['clear'][wet | beach] = 0.0
        cov[:, beach] = 0.0
        cov[s['pebbles'], beach & nordic] = 1.0
        # Sand (the desert dune texture) on the desert and steppe coasts only; elsewhere soil (ROLE_VERSION 22: the
        # Vlandian coast showed dune ripples where native's beaches are dark pebbles -- a beach texture needs a slot).
        dry_ = np.isin(self.group_code[key], [GROUPS.index('steppe'), GROUPS.index('desert')])
        cov[s['sand'], beach & ~nordic & dry_] = 1.0
        cov[s['base_soil'], beach & ~nordic & ~dry_] = 1.0
        # 4c. Slope: rock (24-38 deg; 16-30 on campaign mountains), no flora above 35 deg.
        tt = self.rm.terrain(X, Y)
        mtn = (tt == TERRAIN['Mountain']) & land & ~beach
        lo = np.where(mtn, 16.0, 24.0)
        ov = self.overlay(X, Y)
        if ov is not None:
            srock = STAMP_ROCK
            if self.stamp_all and self.stamp_all_rock != STAMP_ROCK:
                po = self.pilot_overlay(X, Y)           # the pilots keep STAMP_ROCK, the rest of the map --stamp-all-rock
                srock = self.stamp_all_rock if po is None else STAMP_ROCK * (1 - po) + self.stamp_all_rock * po
            lo = lo * ov + srock * (1 - ov)               # a battle-stamp pilot: rock on its cliffs only
        r = np.clip((slope - lo) / 14.0, 0, 1).astype(np.float32)
        for k in thinned:
            cov[k] *= 1 - r
        cov[s['rock']] += r
        steep = slope > 35.0
        self._deflora(cov, steep)
        cov[pal.masks] *= ~steep
        if self._v is not None:
            self._v['clear'] *= (1 - r) * ~steep
        if self.pm and not self.stamp_all:
            raise RuntimeError('--ground-palettes needs --stamp-all: the campaign Mountain rule moves flora coverage onto textures')
        # 4d. Campaign mountains: short grass only, at half density; flat ground towards pebbles and rock -- on the
        # mountainsides only (MTN_HILL, a noisy slope threshold). The campaign's Mountain faces are mostly gentle hills
        # (median slope 6-7 deg, 93 % under 16, a third of the land), and the battle scenes the campaign names there are
        # lush (round Sargot: 003 meadow and conifers, biome_030 short grass, t woodland, bare 0-3 %): the rule left a
        # quarter of Sargot's countryside half bare (Sargot polish, 2026-10-26).
        mtn = mtn & (slope > MTN_HILL[0] + (MTN_HILL[1] - MTN_HILL[0]) * vnoise(X, Y, 30.0, 43))
        if ov is not None:
            mtn &= vnoise(X, Y, 40.0, 44) < ov
        if mtn.any():
            for rr in ('meadow_grass', 'dry_grass', 'forest_floor') + tuple(pal.extras):
                m = mtn & (cov[s[rr]] > 0)
                cov[s['short_grass'], m] += cov[s[rr], m]
                cov[s[rr], m] = 0
            cov[s['flora_boost']] *= ~mtn
            half = mtn & (vnoise(X, Y, 10.0, 41) < 0.5) & (cov[s['short_grass']] > 0)
            cov[s['pebbles'], half] += cov[s['short_grass'], half]
            cov[s['short_grass'], half] = 0
            peb = mtn & (fbm(X, Y, 60.0, 42) > 0.56)
            for rr in ('grass_flat', 'base_soil', 'earth_steppe'):
                if s[rr] == s['pebbles']:
                    continue   # (pebbles is base_soil's slot since ROLE_VERSION 13)
                cov[s['pebbles'], peb] += cov[s[rr], peb]
                cov[s[rr], peb] = 0
        # 4e. Forests from the campaign map's trees, with glades; forest floor under them.
        trees = self.rm.tree_cov(X, Y)
        tot = trees['conifer'] + trees['broadleaf'] + trees['acacia']
        if (tot > 0.05).any():
            # Forest share follows the map-tree coverage; a two-octave noise (about 90 m) places it, so thin map
            # forests become groves and glades rather than a smaller solid blob.
            n = 0.65 * vnoise(X, Y, 90.0, 21) + 0.35 * vnoise(X, Y, 36.0, 24)
            fmask = (noise_cdf(n) < np.clip((tot - FOREST_T * 0.5) / (1 - FOREST_T * 0.5), 0, 0.92)) & land & ~beach & ~steep & (Hs > sea + 2.0)
            del n
            # (--stamp-all: the forests, and the Mediterranean share of their woods, eased out at the pilots only.)
            ovf = (self.pilot_overlay(X, Y) if (self.stamp_all and self.stamp_forests) else ov)
            if ovf is not None:
                fmask &= noise_cdf(vnoise(X, Y, 50.0, 45), 1) < ovf    # a pilot: the battle scenes' own trees only
            acac = trees['acacia'] > trees['conifer'] + trees['broadleaf']
            # The Mediterranean woods (trees_dry): where the land is Mediterranean (RegionMaps.med, a ~60 m noise at its share)
            # and where the map trees are acacia.
            med_ = self.rm.med_cov(X, Y)
            if ovf is not None:
                med_ = med_ * ovf
            drym = acac | (noise_cdf(vnoise(X, Y, 60.0, 29), 1) < med_)
            del med_
            us = vnoise(X, Y, 40.0, 22)
            gaps = vnoise(X, Y, 15.0, 25) < 0.8               # small openings between tree clumps
            # Edge structure (PLAN_LOOKS_FIDELITY_KCD2 section 4 item 2, 2026-10-22): the outer ~45 m of a forest and the
            # rims of its glades carry a third of the core's trees (the native forest scenes' thinning towards the open),
            # so a forest has a readable edge instead of a wall; the forest floor runs out under the whole band.
            texel = size / max(res - 1, 1)
            core = box_blur(fmask.astype(np.float32), max(1, int(round(45.0 / texel)))) > 0.72
            edge = fmask & ~core
            gaps &= ~edge | (vnoise(X, Y, 7.0, 27) < 0.35)
            del core, edge
            conif = fmask & gaps & ~drym & (us < trees['conifer'] / np.maximum(tot, 1e-6))
            dryt = fmask & gaps & drym
            broad = fmask & gaps & ~conif & ~dryt
            cov[s['trees_conifer']] = np.maximum(cov[s['trees_conifer']], conif)
            cov[s['trees_broadleaf']] = np.maximum(cov[s['trees_broadleaf']], broad)
            cov[s['trees_dry']] = np.maximum(cov[s['trees_dry']], dryt)
            under = fmask & ~drym
            if self.pm:
                for rr in ('short_grass', 'meadow_grass', 'dry_grass') + tuple(pal.extras):
                    cov[s[rr], under] = 0
                cov[s['forest_floor'], under] = 1.0
            else:
                for rr in ('base_soil', 'grass_flat', 'earth_steppe', 'short_grass', 'meadow_grass', 'dry_grass'):
                    cov[s['forest_floor'], under] += cov[s[rr], under]
                    cov[s[rr], under] = 0
            if 'town_blades' in s:
                # The meadow's big-blade tier (--big-tier) goes with the meadow it topped up (build 52: forest in t big 26.7 -> 30.9).
                cov[s['town_blades'], fmask] = 0
            # Bare patches: the native forests (battle_terrain_026, z, L, biome_128) keep about a quarter of their floor
            # bare -- needle litter and soil between the plants -- where ours was green throughout (gate, 2026-10-24:
            # bare 4-17 % against 23 %, dense 80-93 % against 72 %). Patches of ~15 m, FOREST_BARE of the floor.
            bare_ = under & (noise_cdf(vnoise(X, Y, 15.0, 28), 1) < FOREST_BARE)
            if not self.pm:
                cov[s['base_soil'], bare_] += cov[s['forest_floor'], bare_]
            cov[s['forest_floor'], bare_] = 0
            dry = fmask & drym                                # maquis: dry plants under the Mediterranean woods
            for rr in ('meadow_grass', 'short_grass') + tuple(pal.extras):
                cov[s['dry_grass'], dry] += cov[s[rr], dry]
                cov[s[rr], dry] = 0
        if LAND_GROWTH:
            # R-122 (--land-growth): the land-growth run's open fields, pasture, wet meadow and gardens over today's ground; not on
            # the beach band (4b: no flora there -- the run's grass and copse repainted it, rm89v1's B5 flora over fine water 797)
            import land_growth_build
            lg_keep_ = {}
            land_growth_build.paint(cov, s, X, Y, land & ~beach, LAND_GROWTH, extras=tuple(pal.extras), flat_of=FLAT_OF if self.pm else None,
                                    slope=slope, keep=lg_keep_)
            lg_trees_ = [(s[r_], m_) for r_, m_ in lg_keep_.get('trees', ()) if r_ in s and m_.any()]
            if (NEVER_BARE[0] > 0 or GROUND_PATCHES[0] > 0) and self._v is not None:
                self._v['lg_field'] = lg_field_mask(X, Y, LAND_GROWTH)
        else:
            lg_trees_ = []
        # Performance knob: fewer flora patches.
        if self.flora_scale < 1.0:
            self._deflora(cov, noise_cdf(vnoise(X, Y, 12.0, 51), 1) >= self.flora_scale)   # keeps that share of the patches
        # 4f. Roads, per tier (roads.py): T1 a paved core in gravel margins, T2 road, T3 trodden tracks (thinned),
        # caravan routes as pebbles / earth_steppe streaks. Flora goes from the carriageway, trees from beside it.
        self._nobush = None
        rm_ = self.road_mask(x0, y0, size, res)
        road_clear = None
        relay_ = None    # (--road-through-settlements: 4f's road cover, laid again after 4g)
        if rm_ is not None:
            cover, clear = rm_
            if ROAD_EDGE_BREAK[0] and 'road' in cover:
                # --road-edge-break: the road's soft edge (cover between 0 and 1) pushed in and out by a ~4 m noise, so the verge's
                # grass bleeds into the carriageway in tufts and patches instead of a ruler-straight edge; the full core stays.
                # Roads only, before the tracks' and footpaths' lines join the cover: a 2.2 m footpath is all edge, and the
                # break beaded it into dots (proof pass 2, d067c_footpath, 11-27).
                c_ = cover['road']
                e_ = 4.0 * c_ * (1.0 - c_)
                n_ = noise_cdf(vnoise(X, Y, 4.0, 97), 1) - 0.5
                cover['road'] = np.clip(c_ + ROAD_EDGE_BREAK[0] * n_ * e_, 0.0, 1.0).astype(c_.dtype)
            if 'road_track' in cover:
                tr = cover.pop('road_track') * (0.55 + 0.45 * noise_cdf(vnoise(X, Y, 9.0, 61), 1))
                cover['road'] = np.maximum(cover.get('road', 0.0), tr)
            if 'road_foot' in cover:
                # --road-paint-tiers: a footpath's trodden line, worn more in some places than others
                nf_ = WAYS['footpath'][5]
                tr = cover.pop('road_foot') * (nf_ + (1 - nf_) * noise_cdf(vnoise(X, Y, 7.0, 63), 1))
                cover['road'] = np.maximum(cover.get('road', 0.0), tr)
            vg_ = getattr(self, '_verge', None)
            self._verge = None
            if vg_ is not None:
                vg_, thin_ = vg_
            if vg_ is not None and 'short_grass' in s:
                # --road-paint-tiers: the verge keeps short grass only; the meadow's tall grass and shrubs and the boost's dry
                # plants step back from the way (a footpath reads as a line of short grass through the meadow); with the flora
                # on masks (palettes) the verge's grass also thins to WAYS' keep (a track's to 0.4)
                if self.pm and thin_ is not None:
                    for r_ in ('short_grass', 'meadow_grass', 'dry_grass', 'flora_boost'):
                        if r_ in s:
                            cov[s[r_]] *= 1 - thin_
                if 'meadow_grass' in s:
                    mv_ = cov[s['meadow_grass']] * vg_
                    cov[s['meadow_grass']] -= mv_
                    cov[s['short_grass']] += mv_
                if 'flora_boost' in s:
                    cov[s['flora_boost']] *= 1 - vg_
            tot = np.clip(sum(cover.values()), 0, 1)
            if self._v is not None:
                self._v['clear'] *= 1 - tot
                if NEVER_BARE[0] > 0 or GROUND_PATCHES[0] > 0:
                    # (--ground-never-bare / --ground-patches keep off every way: any way cover from 0.2 and every way's core, so a
                    # footpath's line under 0.5 stays a readable track -- the user on rm89p17, 12-02: "you can see roads")
                    ways_ = tot >= WAYS_KEEP_COVER
                    if getattr(self, '_wcore', None) is not None:
                        ways_ = ways_ | (self._wcore >= 0.5)
                    if ROAD_EDGES[0] and getattr(self, '_shoulder', None) is not None:
                        ways_ = ways_ | (self._shoulder > 0.5)   # (--road-edges: the trodden shoulder stays clear of their grass)
                    self._v['ways'] = ways_
                if FLORA_PALETTE_RES[0] != 129:
                    self._v['road'] = tot >= 0.5    # (R-154: the grass lists' blocks off a road's core, flora_palettes.downsample hard)
                    wc_ = getattr(self, '_wcore', None)
                    if wc_ is not None:
                        self._v['road'] = self._v['road'] | (wc_ >= 0.5)   # every way's core (road_mask 'wcore')
            for k in thinned:
                cov[k] *= 1 - tot
            for role, m in cover.items():
                cov[s[role]] += m
            # (the flora roles only thin on the surface, as they did among the textures; the rest clears from the corridor)
            cov[[k for k in pal.masks if k not in flo] if self.pm else pal.masks] *= clear < 0.5
            road_clear = clear
            fr_ = getattr(self, '_fringe', None)
            self._fringe = None
            if fr_ is not None and ROAD_VERGE in s:
                # --road-kit: the verge fringe, tall growth in broken runs at a road's edge (road_kit.fringe); a settlement's own
                # ground (4g) and the water (4h) take it back as they do every flora role's
                if ROAD_EDGES[0]:
                    # --road-edges: on 85 % of the edge with slow natural breaks; the region's own grass in among the verge's
                    # tall mix (damp meadow grass in Battania / Sturgia, dry grass in the Empire, Aserai, Khuzait), weights 0.7..1
                    fk_ = getattr(self, '_fringe_kind', None) or {}
                    z_ = np.zeros(X.shape, np.float32)
                    wet_ = fk_.get('fringe_wet', z_) if 'meadow_grass' in s else z_
                    dry_ = fk_.get('fringe_dry', z_) if 'dry_grass' in s else z_
                    fm_, reg_, ew_ = edge_fringe(fr_, tot, land & ~beach, noise_cdf(vnoise(X, Y, road_kit.FRINGE_RUN, 4131), 1),
                                                 noise_cdf(vnoise(X, Y, EDGE_FRINGE_GAP, 4133), 1),
                                                 noise_cdf(vnoise(X, Y, EDGE_KIND_RUN, 4135), 1),
                                                 noise_cdf(vnoise(X, Y, EDGE_KIND_RUN * 0.6, 4137), 1), wet_, dry_,
                                                 shoulder=getattr(self, '_shoulder', None))
                    if self._v is not None:
                        place_flora(self._v, fm_)   # (_palette_keep takes it out of the flora palettes' keep: see there)
                        self._v['fringe_region'] = reg_   # (the placed-layers line: the region's grass in the fringe)
                    vg_ = fm_ & ~reg_
                    cov[s[ROAD_VERGE]] = np.where(vg_, np.maximum(ew_, cov[s[ROAD_VERGE]]), cov[s[ROAD_VERGE]]).astype(cov.dtype)
                    for rr_, m_ in (('meadow_grass', reg_ & (wet_ > 0.5)), ('dry_grass', reg_ & (dry_ > 0.5) & ~(wet_ > 0.5))):
                        if rr_ in s and m_.any():
                            cov[s[rr_]] = np.where(m_, np.maximum(ew_, cov[s[rr_]]), cov[s[rr_]]).astype(cov.dtype)
                            cov[s[ROAD_VERGE]] = np.where(m_, 0.0, cov[s[ROAD_VERGE]]).astype(cov.dtype)
                else:
                    fm_ = road_kit.fringe(fr_, tot, land & ~beach, noise_cdf(vnoise(X, Y, road_kit.FRINGE_RUN, 4131), 1))
                    cov[s[ROAD_VERGE]] = np.where(fm_, 1.0, cov[s[ROAD_VERGE]]).astype(cov.dtype)
                self._fringe_m = fm_ if NEVER_BARE_OUTSKIRTS[0] else None
            sh_ = getattr(self, '_shoulder', None) if ROAD_EDGES[0] else None
            if sh_ is not None:
                # --road-edges: the trodden shoulder grows nothing -- our flora roles and extras off it here, the native layers'
                # grass by keep (_palette_keep), never-bare's by its ways guard (the Relay 12-03: ways flora-free whatever the texture)
                sh_ = sh_ > 0.5
                for r_ in FLORA_ROLES + ('flora_boost',) + tuple(self.pal.extras):
                    if r_ in s:
                        cov[s[r_]][sh_] = 0.0
                if self._v is not None:
                    self._v['shoulder'] = sh_
            if SETTLE_ROADS[0]:
                relay_ = (cover, tot, clear)
            tl = getattr(self, '_tree_line', None)
            if tl is not None and 'trees_broadleaf' in s:
                # The Empire highways' tree line: a row of broadleaf trees either side, every other 10 m or so (noise), where
                # the ground is land and not water or a settlement's own.
                row = (tl > 0.3) & land & (clear < 0.5) & (vnoise(X, Y, 10.0, 71) < 0.55)
                # On the Mediterranean stretches (RegionMaps.med) the Roman way: umbrella pines (trees_dry), else poplar and beech.
                medr = row & (self.rm.med_cov(X, Y) > 0.5)
                cov[s['trees_broadleaf']] = np.maximum(cov[s['trees_broadleaf']], (row & ~medr).astype(np.float32))
                cov[s['trees_dry']] = np.maximum(cov[s['trees_dry']], medr.astype(np.float32))
                # (--road-tree-line: the line stands again after the tile-tree overlay, which clears every painter tree layer under
                # --stamp-all --tile-trees, as the land growth's own trees do)
                lg_trees_ = list(lg_trees_) + [(s['trees_broadleaf'], row & ~medr), (s['trees_dry'], medr)]
                self._tree_line = None
        # A pilot with --tile-trees: the tiles' trees are flora.bin instances of their own kinds at native density
        # (tile_flora); the tree roles go there, easing back over the pilot's edge.
        ovt = self.pilot_overlay(X, Y) if (self.tile_trees and self.stamp_all) else ov
        if self.tile_trees and ovt is not None:
            # (land growth's own trees -- the olive rows, a ruin's lone tree -- stand again after it, as the roads left them: the
            # overlay is for the tiles' native trees; rm89vc1 11-24's olive camera showed none)
            lg_back_ = [(k_, m_, cov[k_][m_].copy()) for k_, m_ in lg_trees_]
            for r_ in TREE_ROLES:
                cov[s[r_]] *= ovt
            for k_, m_, v_ in lg_back_:
                cov[k_][m_] = np.maximum(cov[k_][m_], v_)
        if NATURE_WOODS and LAND_GROWTH:
            # R-122 --nature-woods: the land-growth run's woods and ungrazed commons as dense stands on the tree layers (after the
            # tile-tree overlay, which clears these layers map-wide under --stamp-all --tile-trees, and after the roads, whose
            # corridor they keep out of); settlements, hybrid bands, inland water and the sea guard still clear them below.
            import nature_woods
            allowed = nature_woods.allowed(X, Y, land & ~beach & (Hs > sea + 2.0), slope, LAND_GROWTH, road_clear)
            nature_woods.paint(cov, s, X, Y, NATURE_WOODS, slope, allowed, self.pm, extras=tuple(pal.extras),
                               noise=noise_cdf(vnoise(X, Y, 120.0, 81), 1), floor_noise=noise_cdf(vnoise(X, Y, 10.0, 82), 1),
                               bare_noise=noise_cdf(vnoise(X, Y, 15.0, 83), 1))
        # 4g. Settlements: their own ground, eased into the world over their blend ring.
        nb_ = getattr(self, '_nobush', None) if WAY_NO_BUSH[0] else None
        self._town_T = np.ones(X.shape, np.float32) if (relay_ is not None or BANK_REEDS in s or nb_ is not None) else None
        self.paint_towns(cov, X, Y, x0, y0, size, res, textured, plan)
        fm_o_ = getattr(self, '_fringe_m', None)
        self._fringe_m = None
        if NEVER_BARE_OUTSKIRTS[0] and fm_o_ is not None and getattr(self, 'cores', None) and ROAD_VERGE in s:
            # --never-bare-outskirts: the road's rough verge (road_kit.fringe) stands again past a core, as 4g took it back
            own_o_ = (self._v or {}).get('town_own')
            back_ = fm_o_ & (outskirt_weight(X, Y, self.cores.values()) >= 0.5) & (~own_o_ if own_o_ is not None else True)
            cov[s[ROAD_VERGE]] = np.where(back_, 1.0, cov[s[ROAD_VERGE]]).astype(cov.dtype)
        if relay_ is not None:
            self._relay_roads(cov, X, Y, relay_, thinned, flo)
        if nb_ is not None:
            # --way-no-bush: the bush-bearing roles off each way's carriageway, outside the settlements' own ground (T 0)
            import way_bush
            way_bush.apply(cov, s, nb_, self._town_T)
        self._nobush = None
        town_T_ = self._town_T   # (1 = none of a settlement's own ground here; --bank-kit keeps its reeds off the rest)
        self._town_T = None
        if HYBRID_TREE_BAND:
            self._hybrid_tree_band(cov, X, Y)
        if GROUND_PATCHES[0] > 0 and self._v is not None:
            # --ground-patches: what the writer's patch pass reads (slope, hollows, wetness, south-facing), on this grid
            self._v.update(patch_fields(self, X, Y, Hs, slope, lap, sea))
        # 4h. Inland water (the water fill's bodies: settlement rivers and moats, river reaches): bare soil, no grass or trees
        # under it -- native grows none under its water, and ours stood up through 0-1 m deep sheets (town_EN1, 44c).
        if self.W is not None:
            ny_, nx_ = self.W.shape
            ii = np.clip(np.round((Y - self.cy0) / self.sp).astype(np.int64), 0, ny_ - 1)
            jj = np.clip(np.round((X - self.cx0) / self.sp).astype(np.int64), 0, nx_ - 1)
            wl = np.asarray(self.W)[ii, jj]
            under = (wl > -1e8) & (Hs < wl + WATER_MARGIN) & land
            if under.any():
                cov[:, under] = 0.0
                cov[s['base_soil'], under] = 1.0
                if self._v is not None:
                    self._v['clear'][under] = 0.0
                if BANK_REEDS in s:
                    # --bank-kit: reed beds in the shallows and on the low bank beside them (bank_kit.reed_band); not on a
                    # settlement's own ground (its moat and quay are native's), not in a road's corridor (fords, bridge heads)
                    rb_ = bank_kit.reed_band(under, np.where(wl > -1e8, wl - Hs, np.nan), slope,
                                             noise_cdf(vnoise(X, Y, bank_kit.BED, 4133), 1), float(X[0, 1] - X[0, 0]),
                                             vary=noise_cdf(vnoise(X, Y, bank_kit.VARY, 4135), 1), clump=noise_cdf(vnoise(X, Y, bank_kit.CLUMP, 4137), 1))
                    rb_ &= land & ~beach & (town_T_ >= 0.999)
                    if road_clear is not None:
                        rb_ &= road_clear < 0.5
                    # beds in places, never a continuous fringe: long gaps on a slow noise (D145; the Relay 12-03: with the beds now
                    # reaching the world, under --bank-kit itself, so they don't arrive as a wall)
                    rb_ &= noise_cdf(vnoise(X, Y, BANK_REED_GAP, 4141), 1) < BANK_REED_SHARE
                    cov[s[BANK_REEDS]] = np.where(rb_, 1.0, cov[s[BANK_REEDS]]).astype(cov.dtype)
                    if self._v is not None:
                        # the bed's low-bank half is tile ground the flora palettes keep, where the writer zeroed it (bank_reeds 0.0 % of
                        # the map in every --bank-kit build to p17g, placed_gate's first FAIL); the shallows' half is under water, off keep
                        place_flora(self._v, rb_)
                if BANK_EDGE[0] and self._v is not None:
                    # --bank-edge (D145): a wet band of the land along the water plane's edge as drawn (keyed to `under`, the
                    # water field's level, so it follows the waterline wherever r133's carve leaves it); not on a settlement's
                    # own ground, a road's corridor (fords, bridge heads) or a steep face; the writer gives it the node's mud
                    band_ = bank_band(under, land & ~beach & (town_T_ >= 0.999) & (slope < BANK_MAX_SLOPE)
                                      & ((road_clear < 0.5) if road_clear is not None else True), float(X[0, 1] - X[0, 0]))
                    self._v['bank_band'] = band_
        if TREES_NOT_UNDER_SEA[0] > 0:
            # 4i. --trees-not-under-sea: the tree roles' weight on ground under the sea + M goes to base soil (the rest of the
            # texel's roles, its grass and sand, stay as painted).
            wet = land & (Hs < sea + TREES_NOT_UNDER_SEA[0])
            if wet.any():
                for r_ in TREE_ROLES:
                    if r_ in s and s[r_] != s['base_soil']:
                        w_ = cov[s[r_]][wet]
                        cov[s['base_soil']][wet] += w_
                        cov[s[r_]][wet] = 0.0
        if self._v is not None:
            self._palette_keep(cov)
        if fold:
            for r_, tgt in fold.items():
                if r_ not in s or (tgt is not None and s[tgt] == s[r_]):
                    continue   # an alias (pebbles -> base_soil's slot): folding it onto itself zeroed it (build 44)
                if plan and r_ in FLAT_ROLES:
                    continue   # (a palette node's textures fold by id)
                # (a flora role on a mask folds onto another flora role or goes: its ground already has its texture)
                if tgt is not None and not (self.pm and r_ in FLORA_ROLES and tgt not in FLORA_ROLES):
                    cov[s[tgt]] += cov[s[r_]]
                cov[s[r_]] = 0
        if plan:
            self._merge_flats(cov, plan, X, Y, x0, y0, size)
        return cov

    def _hybrid_tree_band(self, cov, X, Y):
        """--hybrid-village-trees (L2e, Echarfurd's toft): past a hybrid village's core edge (scene frame, its edge per
        direction) the tree roles go within the band's CLEAR m, and trees_conifer moves to trees_broadleaf out to BAND m --
        native's villages stand in open grass and light broadleaf. Inside the core (native's own ground) nothing changes."""
        s = self.s
        roles = [s[r_] for r_ in TREE_ROLES if r_ in s and s[r_] != s.get('base_soil')]
        if not roles:
            return
        xa, xb, ya, yb = float(X.min()), float(X.max()), float(Y.min()), float(Y.max())
        for b in HYBRID_TREE_BAND.values():
            wx, wy = b['world']
            r_ = b['reach']
            if wx + r_ < xa or wx - r_ > xb or wy + r_ < ya or wy - r_ > yb:
                continue
            m = (np.abs(X - wx) <= r_) & (np.abs(Y - wy) <= r_)
            if not m.any():
                continue
            dx, dy = X[m] - wx, Y[m] - wy
            (a, c), (e, f) = b['Rinv']
            sx, sy = a * dx + c * dy, e * dx + f * dy               # scene offset from the core's centre
            od = np.asarray(b['edge'], np.float64)
            ang = np.mod(np.arctan2(sy, sx), 2 * np.pi)
            d = np.hypot(sx, sy) - np.interp(ang, np.linspace(0, 2 * np.pi, len(od) + 1), np.append(od, od[0]))
            zap = np.zeros(X.shape, bool)
            zap[m] = (d >= 0.0) & (d < b['clear'])
            swap = np.zeros(X.shape, bool)
            swap[m] = (d >= b['clear']) & (d < b['band'])
            for k in roles:
                cov[k][zap] = 0.0
            kc, kb = s.get('trees_conifer'), s.get('trees_broadleaf')
            if kc is not None and kb is not None and kc != kb and swap.any():
                cov[kb][swap] = np.maximum(cov[kb][swap], cov[kc][swap])
                cov[kc][swap] = 0.0

    def _palette_keep(self, cov):
        """--flora-palettes: the tile ground where the native layers' own slots grow and the flora roles step aside: land a tile
        painted, whose flora the overlays kept (sea, beach, slope rock, a road's surface and inland water take it), outside a
        settlement's own ground and its blend ring, and not under a campaign forest (where its floor was added)."""
        v = self._v
        no_floor = cov[self.s['forest_floor']] <= v['ff0'] + 0.05
        if PALETTE_UNDER_FOREST[0] and not no_floor.all():
            s = self.s
            trees_ = np.minimum(cov[s['trees_conifer']] + cov[s['trees_broadleaf']] + cov[s['trees_dry']], 1.0)
            texel = float(abs(v['X'][0, 1] - v['X'][0, 0])) if v['X'].shape[1] > 1 else 1.0
            open_ = box_blur(trees_.astype(np.float32), max(1, int(round(CANOPY_R / max(texel, 1e-3))))) < CANOPY
            no_floor |= open_
        v['keep'] = v['assigned'] & (v['clear'] >= 0.5) & (v['town'] >= 0.999) & no_floor
        if v.get('shoulder') is not None:
            v['keep'] &= ~v['shoulder']   # (--road-edges: no native grass on the trodden shoulder either)
        if v.get('placed') is not None:
            # --road-edges: the road's fringe stands where the ways' cover is under 0.5, ground keep holds; there the writer zeroed
            # every flora role and extra (road_verge, the region's meadow / dry grass) for the native layers' slots, so the fringe
            # never reached the world (road_verge 0.0-0.1 % of the map vc13-p17g). Off keep there: the fringe in place of native grass.
            # (--bank-edge: the reed beds' low bank the same way; any placed flora layer goes through place_flora)
            v['keep'] &= ~v['placed']
        if NEVER_BARE[0] > 0 or GROUND_PATCHES[0] > 0:
            # --ground-never-bare (and --ground-patches, the same ground): where bare ground may take grass (the writer's last pass): tile ground the overlays left clear
            # (no road, water, beach or steep rock), past a settlement's own half and its forest floor, not a land-growth field
            v['bare_ok'] = v['assigned'] & (v['clear'] >= 0.5) & (v['town'] >= 0.5) & no_floor
            if os.environ.get('CWE_NG_DUMP'):
                # (profile dumps only: never-bare's tests per texel, to find which one drops a patch of ground)
                v['dbg_town'], v['dbg_assigned'], v['dbg_clear'] = v['town'].copy(), v['assigned'].copy(), v['clear'].copy()
                v['dbg_no_floor'] = np.broadcast_to(no_floor, v['town'].shape).copy()
                if getattr(self, 'cores', None):
                    v['dbg_ow'] = outskirt_weight(v['X'], v['Y'], self.cores.values())
            if NEVER_BARE_OUTSKIRTS[0] and getattr(self, 'cores', None):
                # --never-bare-outskirts: a settlement's own ground past its core (+ OUTSKIRT_START, eased over OUTSKIRT_FADE) may
                # take grass too, off the town's own paths, paving, fields and yards (town_own)
                ow_ = outskirt_weight(v['X'], v['Y'], self.cores.values()) >= 0.5
                own_ = v.get('town_own')
                v['bare_ok'] = v['bare_ok'] | (v['assigned'] & (v['clear'] >= 0.5) & no_floor & ow_ & (~own_ if own_ is not None else True))
            if v.get('lg_field') is not None:
                v['bare_ok'] &= ~v['lg_field']
            if v.get('ways') is not None and v['ways'].any():
                texel = float(abs(v['X'][0, 1] - v['X'][0, 0])) if v['X'].shape[1] > 1 else 1.0
                guard_ = box_blur(v['ways'].astype(np.float32), max(1, int(round(WAYS_KEEP_MARGIN / max(texel, 1e-3))))) > 0.0
                if ROAD_EDGES[0] and getattr(self, '_junc', None) is None:
                    self._junc = junction_centres(getattr(self, 'roads', None) or [])
                junc_ = getattr(self, '_junc', None)
                if ROAD_EDGES[0] and junc_ is not None and len(junc_):
                    # --road-edges: at a junction the grass comes to the carriageway (one texel), no 1.5 m bare guard round it
                    near_ = np.zeros(v['X'].shape, bool)
                    for jx_, jy_ in junc_:
                        near_ |= (v['X'] - jx_) ** 2 + (v['Y'] - jy_) ** 2 <= JUNCTION_R ** 2
                    guard_ = np.where(near_, box_blur(v['ways'].astype(np.float32), 1) > 0.0, guard_)
                v['bare_ok'] &= ~guard_
        for k in ('clear', 'town', 'ff0', 'assigned'):
            del v[k]

    def palette_masks(self):
        """--flora-palettes: {slot: uint8 [res, res]} of the last paint: each native layer's raw weight, sampled through the tile
        that painted the texel (as gl.tile_coverage samples the roles), where _palette_keep holds."""
        v = self._v
        out = {}
        if v is None or 'keep' not in v or not v['keep'].any():
            return out
        keep, idx, X, Y = v['keep'], v['idx'], v['X'], v['Y']
        for j in np.unique(idx[keep]):
            tx, ty, ang, sid, scx, scy, half = self.tiles[v['near'][j]]
            if sid not in self.slot_maps:
                continue
            if sid not in self._slot_arrays:
                npy, meta, slots = self.slot_maps[sid]
                self._slot_arrays[sid] = (np.load(npy, mmap_mode='r'), meta, slots)
            arr, m, slots = self._slot_arrays[sid]
            sel = keep & (idx == j)
            lx, ly = X[sel] - tx, Y[sel] - ty
            c_, s_ = math.cos(-ang), math.sin(-ang)
            sx, sy = scx + c_ * lx - s_ * ly, scy + s_ * lx + c_ * ly
            h, w = arr.shape[1:]
            iy = np.clip(np.round((sy - m['y0']) / m['spacing']).astype(np.int64), 0, h - 1)
            ix = np.clip(np.round((sx - m['x0']) / m['spacing']).astype(np.int64), 0, w - 1)
            for li, slot in enumerate(slots):
                vals = arr[li][iy, ix]
                if not vals.any():
                    continue
                a = out.get(slot)
                if a is None:
                    a = out[slot] = np.zeros(keep.shape, np.uint8)
                a[sel] = np.maximum(a[sel], vals)
        return out

    def _deflora(self, cov, m):
        s = self.s
        cov[s['flora_boost']] *= ~m
        for k in self.ex:                     # (--dry-meadow: masks over their hosts' ground, as the flora roles' with palettes)
            cov[k] *= ~m
        for rr, flat in FLAT_OF.items():
            mm = m & (cov[s[rr]] > 0)
            if not self.pm:
                cov[s[flat], mm] += cov[s[rr], mm]
            cov[s[rr], mm] = 0

    def fallback(self, X, Y, key, lap):
        """Group recipes for land without a native tile: [R, n] coverage."""
        s = self.s
        out = np.zeros((self.R, X.size), np.float32)
        grp = self.group_code[np.clip(key, 0, len(self.group_code) - 1)]
        for gi, gname in enumerate(GROUPS):
            m = grp == gi
            if not m.any():
                continue
            rec = RECIPES[gname]
            x, y, lp = X[m], Y[m], lap[m]
            p = rec['patch']
            n = 0.65 * vnoise(x, y, p, 301 + gi) + 0.35 * vnoise(x, y, p / 2.5, 311 + gi)
            n = n - np.clip(lp * 0.05, -0.12, 0.12)         # hollows (lp: metres below the 40 m mean) carry less grass
            dense = sum(f for _, f in rec['flora'])
            flora = n > noise_quantile(1 - dense)
            u = vnoise(x, y, p * 0.7, 321 + gi)
            idx = np.nonzero(m)[0]
            acc = 0.0
            sel = np.full(x.size, -1, np.int16)
            for role, share in rec['flora']:
                lo_ = acc
                acc += share / dense
                sel[flora & (u >= noise_quantile(lo_, 1)) & (u < (noise_quantile(acc, 1) if acc < 0.999 else 2.0))] = s[role]
            sel[flora & (sel < 0)] = s[rec['flora'][0][0]]
            v = vnoise(x, y, p * 1.3, 331 + gi)
            flow = (~flora) & (lp > 1.5)                    # flow ground (pebbles) in hollows over 1.5 m deep
            acc = 0.0
            for role, share in rec['flat']:
                lo_ = acc
                acc += share
                pick = (~flora) & (sel < 0) & (v >= noise_quantile(lo_, 1)) & (v < (noise_quantile(acc, 1) if acc < 0.999 else 2.0))
                sel[pick] = s[role]
            sel[flow] = s['pebbles']
            sel[sel < 0] = s[rec['flat'][0][0]]
            out[sel, idx] = 1.0
        return out

    # Road painting per tier: (role, half width m, weight) strips; trees cleared to `clear` m from the centre line.
    ROAD_STRIPS = {1: (('road', 3.5, 0.6), ('road_paved', 2.5, 1.0)), 2: (('road', 2.0, 0.8),), 3: (('road_track', 1.4, 0.5),)}
    ROAD_CLEAR = {1: 11.5, 2: 10.0, 3: 5.5}

    def road_mask(self, x0, y0, size, res):
        """({role: weight map}, tree-clearing map) for a window, or None without roads there."""
        hits = [k for k, (a, b, c, d) in enumerate(self.road_bb) if c > x0 - 20 and a < x0 + size + 20 and d > y0 - 20 and b < y0 + size + 20]
        if not hits:
            return None
        ss = 3
        n = res * ss
        k = (n - 1) / size
        imgs = {}

        def layer(key):
            if key not in imgs:
                im = Image.new('L', (n, n), 0)
                imgs[key] = (im, ImageDraw.Draw(im))
            return imgs[key][1]
        for h in hits:
            r = self.roads[h]
            pts = [((x - x0) * k, (y - y0) * k) for x, y in r['pts']]
            tier = r.get('tier', 2)
            strips = self.ROAD_STRIPS.get(tier, self.ROAD_STRIPS[2])
            if r.get('surface') in ('pebbles', 'earth_steppe'):
                strips = ((r['surface'], 2.0, 0.5),)
            elif ROAD_TIERS[0]:
                kind_ = r.get('kind') or way_kind(r)
                ch_, cw_, mh_, mw_, vh_, _, keep_ = WAYS[kind_]
                core_ = 'road_paved' if tier == 1 else ('road_foot' if kind_ == 'footpath' else 'road')
                strips = ((core_, ch_, cw_),) + ((('road', mh_, mw_),) if mh_ > ch_ and mw_ > 0 else ())
                edge_runs_ = None
                if ROAD_EDGES[0]:
                    # --road-edges: the margin, verge and fringe only off the junctions; there the carriageways meet alone
                    if getattr(self, '_junc', None) is None:
                        self._junc = junction_centres(self.roads)
                    edge_runs_ = [[((x - x0) * k, (y - y0) * k) for x, y in q] for q in runs_off(r['pts'], self._junc, JUNCTION_R)]
                    strips = strips[:1]
                    for q_ in edge_runs_:
                        if mh_ > ch_ and mw_ > 0:
                            layer(('road', mw_)).line(q_, fill=255, width=max(1, int(round(2 * mh_ * k))), joint='curve')
                        layer(('verge', round(1.0 - keep_, 3))).line(q_, fill=255, width=max(1, int(round(2 * vh_ * k))), joint='curve')
                        layer(('shoulder', 1.0)).line(q_, fill=255, width=max(1, int(round(2 * (mh_ + EDGE_SHOULDER) * k))), joint='curve')
                else:
                    layer(('verge', round(1.0 - keep_, 3))).line(pts, fill=255, width=max(1, int(round(2 * vh_ * k))), joint='curve')
                if FLORA_PALETTES[0] and FLORA_PALETTE_RES[0] != 129:
                    # (vc16 review 12-02: the grass lists' hard mask is road cover >= 0.5, which a footpath's 1.6 m line at 0.8
                    # weight and its wear noise seldom reach: abbey_V2's track went under the lists' tall grass. Every way's core,
                    # at least two texels wide (ss px a texel), joins the hard mask whatever its paint weight.)
                    layer(('wcore', 1.0)).line(pts, fill=255, width=max(2 * ss, int(round(2 * ch_ * k))), joint='curve')
                if PAVE_GATES and kind_ in ('road', 'highway') and r.get('culture') == 'empire':
                    # --road-kit-place (R-154, road_kits.tsv's Imperial paving): the carriageway paved within PAVE_REACH m of an
                    # Imperial town's gate, as the highways' paved cores (road_paved), in runs along the way
                    for run_ in pave_runs(r['pts']):
                        layer(('road_paved', 1.0)).line([((x - x0) * k, (y - y0) * k) for x, y in run_], fill=255,
                                                        width=max(1, int(round(2 * ch_ * k))), joint='curve')
                if ROAD_EDGES[0] and ROAD_KIT[0] and kind_ in ('highway', 'road', 'lane', 'track'):
                    # --road-edges: the fringe on every carriageway kind, off the junctions, its kind by the way's culture
                    cul_ = r.get('culture') or ''
                    fk_ = 'fringe_dry' if cul_ in EDGE_DRY else ('fringe_wet' if cul_ in EDGE_WET else 'fringe')
                    for q_ in (edge_runs_ or []):
                        layer((fk_, 1.0)).line(q_, fill=255, width=max(1, int(round(2 * (vh_ + road_kit.FRINGE_OUT) * k))), joint='curve')
                elif ROAD_KIT[0] and (kind_ in road_kit.FRINGE_KINDS or (ROAD_READABLE[0] and kind_ in READABLE_FRINGE_KINDS)):
                    layer(('fringe', 1.0)).line(pts, fill=255, width=max(1, int(round(2 * (vh_ + road_kit.FRINGE_OUT) * k))), joint='curve')
            for role, half, w in strips:
                layer((role, w)).line(pts, fill=255, width=max(1, int(round(2 * half * k))), joint='curve')
            if WAY_NO_BUSH[0]:
                import way_bush
                layer(('nobush', 1.0)).line(pts, fill=255, width=max(1, int(round(2 * way_bush.band_half('lane' if 'lane' in set(r.get('flags') or ()) else (r.get('kind') or way_kind(r)), r.get('band')) * k))),
                                            joint='curve')
            layer(('clear', 1.0)).line(pts, fill=255, width=max(1, int(round(2 * self.ROAD_CLEAR.get(tier, 10.0) * k))), joint='curve')
            if ROAD_TREE_LINE[0] and tier == 1 and r.get('culture') == 'empire' and len(r['pts']) > 2:
                # A roadside tree line along the Empire highways (PLAN_LOOKS_FIDELITY_KCD2 section 4 item 4): the broadleaf
                # tree layer in a TREE_LINE_WIDTH m band either side, just beyond the cleared corridor, thinned by noise
                # downstream (4f keeps 'tree_line' out of the clearing). Poplars and beeches at the role's density.
                p_ = np.asarray(r['pts'], np.float64)
                d_ = np.gradient(p_, axis=0)
                n_ = np.stack([-d_[:, 1], d_[:, 0]], -1) / np.maximum(np.hypot(d_[:, 0], d_[:, 1]), 1e-6)[:, None]
                off_ = self.ROAD_CLEAR.get(tier, 11.5) + TREE_LINE_OFF
                for sg in (-1, 1):
                    q = p_ + sg * off_ * n_
                    layer(('tree_line', 1.0)).line([((x - x0) * k, (y - y0) * k) for x, y in q], fill=255, width=max(1, int(round(TREE_LINE_WIDTH * k))), joint='curve')
        cover, clear, tree_line, verge, fringe = {}, None, None, None, None
        self._fringe_kind = {}
        self._shoulder = None
        self._nobush = None
        self._wcore = None
        for (role, w), (im, _) in imgs.items():
            a = np.clip(np.array(im.resize((res, res), Image.BOX), np.float32) / 255.0 * 1.25, 0, 1)
            if role == 'clear':
                clear = a
            elif role == 'nobush':
                self._nobush = a
            elif role == 'tree_line':
                tree_line = a
            elif role == 'shoulder':
                self._shoulder = a
            elif role in ('fringe', 'fringe_dry', 'fringe_wet'):
                fringe = a if fringe is None else np.maximum(fringe, a)
                if role != 'fringe':
                    self._fringe_kind[role] = a
            elif role == 'wcore':
                self._wcore = a
            elif role == 'verge':
                # (every kind's verge moves the tall flora; each thins it by its own 1 - keep, the strongest where they meet)
                verge = (a, a * w) if verge is None else (np.maximum(verge[0], a), np.maximum(verge[1], a * w))
            else:
                cover[role] = np.maximum(cover.get(role, 0.0), a * w)
        self._tree_line = tree_line
        self._verge = verge
        self._fringe = fringe
        if 'road_paved' in cover and 'road' in cover:
            cover['road'] = cover['road'] * (1 - cover['road_paved'])   # the core is paved, the rest gravel
        return cover, (clear if clear is not None else np.zeros((res, res), np.float32))

    def paint_towns(self, cov, X, Y, x0, y0, size, res, textured=None, plan=None):
        s, pal = self.s, self.pal
        textured = pal.textured if textured is None else textured
        flo = [s[r] for r in FLORA_ROLES] + self.ex if self.pm else []
        for k, (tid, wx0, wy0, step, npy, tnpy, nr, nc, _) in enumerate(self.towns):
            shp = (nr, nc)
            wx1, wy1 = wx0 + (shp[1] - 1) * step, wy0 + (shp[0] - 1) * step
            if wx1 < x0 or wx0 > x0 + size or wy1 < y0 or wy0 > y0 + size:
                continue
            tc, tt = self.town_window(k)
            cols = np.nonzero((X[0] >= wx0 - step / 2) & (X[0] <= wx1 + step / 2))[0]
            rows = np.nonzero((Y[:, 0] >= wy0 - step / 2) & (Y[:, 0] <= wy1 + step / 2))[0]
            if not len(cols) or not len(rows):
                continue
            ci = np.clip(np.round((X[0, cols] - wx0) / step).astype(np.int64), 0, shp[1] - 1)
            ri = np.clip(np.round((Y[rows, 0] - wy0) / step).astype(np.int64), 0, shp[0] - 1)
            win = (slice(rows[0], rows[-1] + 1), slice(cols[0], cols[-1] + 1))
            Cs = tc[:, ri][:, :, ci].astype(np.float32) / 255.0
            T = tt[ri][:, ci].astype(np.float32) / 255.0
            sub = cov[(slice(None),) + win]
            if self._v is not None:
                self._v['town'][win] = np.minimum(self._v['town'][win], T)
            if plan:
                # A palette node: the settlement's own textures, when its window has them.
                C2 = np.zeros((cov.shape[0],) + Cs.shape[1:], np.float32)
                C2[:self.R] = Cs
                if k in self.town_ids:
                    if k not in self._town_id_arrays:
                        self._town_id_arrays[k] = np.load(self.town_ids[k][0], mmap_mode='r')
                    arr = self._town_id_arrays[k]
                    C2[pal.textured] = 0
                    for j, i in enumerate(self.town_ids[k][1]):
                        ch = self.channel_of(i)
                        if ch is not None:
                            C2[ch] += arr[j][ri][:, ci].astype(np.float32) / 255.0
                    if HYBRID_FIELD_STOP[0] and tid in HYBRID_CORES and len(self.town_ids[k]) > 2:
                        # --hybrid-field-stop (L2d, Echarfurd's field up our bank): past a hybrid core's edge (its blend ring,
                        # T > 0) native's field textures give their weight to our ground, so a cut field ends at the core edge
                        # with the ring's fade and our grass takes the eased bank. Inside the core (T = 0) nothing changes.
                        info_k = self.town_ids[k][2] or {}
                        fj = [j for j, i in enumerate(self.town_ids[k][1]) if FIELD_TEX.search(str((info_k.get(i) or {}).get('tex', '')))]
                        if fj:
                            F = np.clip(sum(arr[j][ri][:, ci].astype(np.float32) for j in fj) / 255.0, 0.0, 1.0)
                            T = np.where(T > 0.0, T + (1.0 - T) * F, T)
                if NEVER_BARE_OUTSKIRTS[0] and self._v is not None and k in self.town_ids and len(self.town_ids[k]) > 2:
                    # --never-bare-outskirts: where the town scene paints its own paths, paving, fields or yard ground, never-bare
                    # keeps off (its yards and work ground stay natural, not lawn)
                    info_k = self.town_ids[k][2] or {}
                    oj = [j for j, i in enumerate(self.town_ids[k][1]) if TOWN_OWN_TEX.search(str((info_k.get(i) or {}).get('tex', '')))]
                    if oj:
                        own_ = np.clip(sum(arr[j][ri][:, ci].astype(np.float32) for j in oj) / 255.0, 0.0, 1.0) > 0.3
                        to_ = self._v.setdefault('town_own', np.zeros(self._v['town'].shape, bool))
                        to_[win] |= own_
                Cs = C2
            tT_ = getattr(self, '_town_T', None)
            if tT_ is not None:
                tT_[win] = np.minimum(tT_[win], T)
            for kk in list(textured) + flo:
                sub[kk] = Cs[kk] * (1 - T) + sub[kk] * T
            meet = RING_MASK_MEET[0] == 2 or (RING_MASK_MEET[0] == 1 and tid in HYBRID_CORES)
            trees = {s[r] for r in TREE_ROLES if r in s}
            for kk in pal.masks:
                if kk not in flo:
                    if meet and kk not in trees:
                        # (--ring-mask-meet) no empty band: a hybrid core's ring takes the world's mask from its core edge on (T > 0:
                        # past the cut core is our countryside, and the settlement's cut outskirts there are often flora-free
                        # 'settlement' ground); any other settlement's ring meets at its middle (T 0.5)
                        sub[kk] = np.where((T > 0.0) if tid in HYBRID_CORES else (T >= 0.5), sub[kk], Cs[kk])
                    else:
                        sub[kk] = np.where(T < 0.5, Cs[kk], np.where(T >= 0.999, sub[kk], 0.0))
            cov[(slice(None),) + win] = sub

    def _relay_roads(self, cov, X, Y, relay, thinned, flo):
        """--road-through-settlements: 4f's road cover laid again where 4g put a settlement's own ground (T < 1), outside the
        walled keeps: the ground under it thins by the cover, the road roles take it, the tree masks clear from the corridor."""
        cover, tot, clear = relay
        tT = self._town_T
        if tT is None or not (tT < 0.999).any():
            return 0
        Mw = tT < 0.999
        if GATE_JOIN[0]:
            # --road-gate-join: nothing of ours on a settlement's own ground (T = 0), the ring eased in (the native way weighs 1 - T)
            import road_gates
            rw = road_gates.relay_weight(tT)
            if ROAD_OVER_OUTSKIRTS[0] and self.cores:
                # --road-over-outskirts: past a settlement's core (its walls and own streets, native's look) our ways run on over
                # the window's own ground at full weight, eased in over OUTSKIRT_FADE m from the core's edge (12-02: p17b's
                # Sargot approach, 380 m from the gate, drew the town scene's ground2 over the road: its own slot 0.1 %)
                rw = np.maximum(rw, outskirt_weight(X, Y, self.cores.values()))
            Mw &= rw > 0.0
            cover = {role: m * rw for role, m in cover.items()}
            tot = tot * rw
        for kx, ky, kr in (() if GATE_JOIN[0] else self.town_keep):
            if (X.min() - kr < kx < X.max() + kr) and (Y.min() - kr < ky < Y.max() + kr):
                Mw &= (X - kx) ** 2 + (Y - ky) ** 2 >= kr * kr
        M = Mw & (tot > 0.0)
        if M.any():
            t_ = tot[M]
            for k in thinned:
                cov[k][M] *= 1 - t_
            for role, m in cover.items():
                cov[self.s[role]][M] += m[M]
        # (as 4f: the masks other than the flora roles clear from the whole corridor)
        C = Mw & (clear >= 0.5)
        mk = [k for k in self.pal.masks if k not in flo] if self.pm else list(self.pal.masks)
        if C.any():
            for k in mk:
                cov[k][C] = 0.0
        return int(M.sum())


# ---------------------------------------------------------------------------------------------------------------------
# Worker processes

_P = [None]


def _switches():
    """The module's switches (its public upper-case lists and dicts, which the builder sets), for the painter's workers;
    a constant that won't pickle (a recipe's lambda) stays as the worker imports it."""
    out = {}
    for k, v in globals().items():
        if k[:1] != '_' and k.isupper() and isinstance(v, (list, dict)):
            try:
                pickle.dumps(v)
            except Exception:
                continue
            out[k] = v
    import land_growth_fields
    out['lgf.FAST_DISCS'] = list(land_growth_fields.FAST_DISCS)   # (--land-growth-fast-discs: another module's switch)
    return out


def _init_worker(ctx_path):
    with open(ctx_path, 'rb') as fh:
        ctx = pickle.load(fh)
    # A spawned worker imports this module afresh, every switch at its default: --flora-palettes and --flora-snap, read in
    # _write_node, were off in every --ground-workers > 1 build (the mini grass test's world C: 0 masks). Set in place, in
    # workers only: in the main process (one worker) this runs late and would put back switches set since (TEX_BUSY).
    import multiprocessing
    for k, v in ((ctx.get('switches') or {}) if multiprocessing.current_process().name != 'MainProcess' else {}).items():
        if k == 'lgf.FAST_DISCS':
            import land_growth_fields
            land_growth_fields.FAST_DISCS[:] = v
            continue
        g = globals().get(k)
        if isinstance(g, list):
            g[:] = v
        elif isinstance(g, dict):
            g.clear()
            g.update(v)
    _P[0] = Painter(ctx)


def _png(a):
    buf = io.BytesIO()
    Image.fromarray(a, mode='L').save(buf, format='PNG')
    d = buf.getvalue()
    return struct.pack('<I', len(d)) + d


def _rank_node(job):
    """Pass 1: (node, {role: (mean coverage, max)}) at low resolution."""
    (x, y), x0, y0, size, res = job
    P = _P[0]
    plan = None
    if (x, y) in P.palette_nodes:
        plan = dict(chan={i: P.R + j for j, i in enumerate(P.ids_near(x0, y0, size))}, to={}, bands=[])
    cov = P.paint(x0, y0, size, res, plan=plan)
    ids = {i: (float(cov[ch].mean()), float(cov[ch].max())) for i, ch in plan['chan'].items()} if plan else None
    roles = {r: (float(cov[k].mean()), float(cov[k].max())) for k, r in enumerate(P.pal.roles)}
    if not plan:
        return (x, y), (roles, ids)
    # What lies along each border, for the picks: about the bands' 64 m.
    t_ = max(1, int(round(PALETTE_BAND / (size / (res - 1)))))
    strips = {}
    for side, cut in (('W', (slice(None), slice(0, t_))), ('E', (slice(None), slice(-t_, None))), ('S', (slice(0, t_), slice(None))), ('N', (slice(-t_, None), slice(None)))):
        strips[side] = {i: float(cov[ch][cut].mean()) for i, ch in plan['chan'].items() if cov[ch][cut].any()}
    # And what the settlements' own ground holds, as a share of the node.
    s_ = size / (res - 1)
    strips['T'] = {}
    for k, (_npy, tids) in P.town_ids.items():
        _tid, wx0, wy0, step, _, _, nr, nc, _ = P.towns[k]
        wx1, wy1 = wx0 + (nc - 1) * step, wy0 + (nr - 1) * step
        if wx1 < x0 or wx0 > x0 + size or wy1 < y0 or wy0 > y0 + size:
            continue
        c0, c1 = max(0, int((wx0 - x0) / s_)), min(res, int((wx1 - x0) / s_) + 1)
        r0, r1 = max(0, int((wy0 - y0) / s_)), min(res, int((wy1 - y0) / s_) + 1)
        held = {i: float(cov[plan['chan'][i]][r0:r1, c0:c1].sum()) / res ** 2 for i in tids if i in plan['chan'] and cov[plan['chan'][i]][r0:r1, c0:c1].any()}
        if held:
            strips['T'][k] = held
    # The settlement cores' (PALETTE_CORE): their own textures within each settlement's radius.
    if P.cores:
        strips['C'] = {}
        gx, gy = x0 + np.arange(res) * s_, y0 + np.arange(res) * s_
        for k, (cx, cy, r) in P.cores.items():
            if k not in P.town_ids or cx + r < x0 or cx - r > x0 + size or cy + r < y0 or cy - r > y0 + size:
                continue
            disc = (gx[None, :] - cx) ** 2 + (gy[:, None] - cy) ** 2 <= r * r
            held = {i: float(cov[plan['chan'][i]][disc].sum()) / res ** 2 for i in P.town_ids[k][1] if i in plan['chan'] and cov[plan['chan'][i]][disc].any()}
            if held:
                strips['C'][k] = held
    return (x, y), (roles, ids, strips)


def snap_flora(cov, slots):
    """--flora-snap: placement grows a role's meshes only where its own weight passes 1 - weight_offset (0.5 for every built
    layer; 0x3E6950, S5 flora gap 3), so where the flora roles blend, each under 0.5 though together at least 0.5, nothing
    grows (build 59: 8 % of the ground meant to carry flora). There the strongest role takes the sum (at most 1); texels
    where a role already passes are left as they are. A copy of cov; the texture weights are not read from it."""
    if len(slots) < 2:
        return cov
    F = cov[slots]
    S, M = F.sum(0), F.max(0)
    blend = (S >= 0.5) & (M <= 128 / 255.0)
    if not blend.any():
        return cov
    cov = cov.copy()
    win = np.argmax(F, 0)
    for j, k in enumerate(slots):
        m = blend & (win == j)
        cov[k][m] = np.minimum(S[m], 1.0)
    return cov


def _fine_node(fine_dir, x, y, res):
    """The node's fine heights at the painter's texels, [y, x] as cov (B5's sampling), or None without the node."""
    fp = os.path.join(fine_dir, f'{x}_{y}.u16')
    mp = os.path.join(fine_dir, 'meta.txt')
    if not (os.path.exists(fp) and os.path.exists(mp)):
        return None
    meta = dict(l.split(' ', 1) for l in open(mp, encoding='utf-8').read().splitlines() if ' ' in l)
    V, fmin, fmax = int(meta['V']), float(meta['hmin']), float(meta['hmax'])
    fa = np.memmap(fp, dtype='<u2', mode='r', shape=(V, V))
    ix = np.round(np.linspace(0, V - 1, res)).astype(int)
    return fmin + fa[np.ix_(ix, ix)].T.astype(np.float32) / 65535.0 * (fmax - fmin)


def _fine_dry(cov, P, x, y, x0, y0, size, res):
    """--flora-fine-dry: the tree roles' weight on wet fine texels goes to base soil, as step 4i moves it."""
    s = P.s
    f = _fine_node(FLORA_FINE_DRY[1], x, y, res)
    if f is None or f.shape != cov.shape[1:]:
        return cov
    wet = f < P.sea + float(FLORA_FINE_DRY[0])
    if P.W is not None:
        t = np.linspace(0.0, size, res)
        X, Y = np.meshgrid(x0 + t, y0 + t)
        ny_, nx_ = P.W.shape
        ii = np.clip(np.round((Y - P.cy0) / P.sp).astype(np.int64), 0, ny_ - 1)
        jj = np.clip(np.round((X - P.cx0) / P.sp).astype(np.int64), 0, nx_ - 1)
        wl = np.asarray(P.W)[ii, jj]
        wet |= (wl > -1e8) & (f < wl + WATER_MARGIN)
    if wet.any():
        for r_ in TREE_ROLES:
            if r_ in s and s[r_] != s['base_soil']:
                w_ = cov[s[r_]][wet]
                cov[s['base_soil']][wet] += w_
                cov[s[r_]][wet] = 0.0
    return cov


def _write_node(job):
    """Pass 2: the node's WGHT block (16 slots), PHYM material indices and coverage sums."""
    (x, y), x0, y0, size, res, keep, fold, transposed, hverts, flora_scale, pplan = job
    P = _P[0]
    P.flora_scale = flora_scale
    plan = None
    if pplan:
        plan = P.palette_plan(pplan, x0, y0, size)
    cov = P.paint(x0, y0, size, res, fold=fold, plan=plan)
    if FLORA_FINE_DRY:
        cov = _fine_dry(cov, P, x, y, x0, y0, size, res)
    pal = P.pal
    tex = pal.textured
    vside = None
    tint_flora_ = tint_ok_ = None   # (--ground-far-tint: set by --ground-never-bare's pass)
    if P.side and FLORA_PALETTES[0]:
        # The native layers' own slots on the tile ground, and the flora roles off it (they stood for the same layers).
        import flora_palettes as fp
        vm = P.palette_masks()
        keep_ = (P._v or {}).get('keep')
        if keep_ is not None and keep_.any():
            for r_ in FLORA_ROLES + ('flora_boost',) + tuple(pal.extras):
                cov[pal.slot[r_]][keep_] = 0.0
        # (each slot's own noise, per node: neighbouring layers and nodes don't share one pattern)
        hard_ = (P._v or {}).get('road') if FLORA_PALETTE_RES[0] != 129 else None
        if hard_ is not None and transposed:
            hard_ = hard_.T
        vside = {k: np.ascontiguousarray(fp.downsample(a.T if transposed else a, res=FLORA_PALETTE_RES[0], seed=(x * 7919 + y) * 131 + k,
                                                       hard=hard_))
                 for k, a in vm.items()}
    edges = None
    drawn = None   # with the side masks: the slots this node's weight maps draw
    way_flora_ = None
    side = None
    ex_sums = {e: float(cov[pal.slot[e]].mean()) for e in pal.extras}   # (before a palette node's cov becomes its 16 slots)
    if P.side:
        # The flora's masks go to the side file; the weight maps hold only what the node draws.
        side = {}
        if FLORA_SNAP[0]:
            cov = snap_flora(cov, [pal.slot[r] for r in FLORA_ROLES if r in keep] + P.ex)
        if NEVER_BARE[0] > 0:
            # --ground-never-bare: the last pass, after the grass lists (vside's source vm) and the flora roles are settled
            ok_ = (P._v or {}).get('bare_ok')
            NEVER_BARE_STATS.clear()
            if ok_ is not None and 'short_grass' in pal.slot:
                small_ = sum(cov[k] for k in pal.masks if pal.roles[k] not in TREE_ROLES) + sum(cov[pal.slot[e]] for e in pal.extras)
                lists_ = None
                if P.side and FLORA_PALETTES[0] and vm:
                    lists_ = np.zeros(ok_.shape, bool)
                    for a_ in vm.values():
                        lists_ |= np.asarray(a_) > 0
                add_, bare_ = never_bare(np.asarray(small_, np.float32), lists_, ok_, P._v['X'], P._v['Y'])
                NEVER_BARE_STATS.update(bare=int(bare_.sum()), grass=int((add_ > 0).sum()), texels=int(ok_.size))
                if 'short_grass' in keep:
                    k_sg = pal.slot['short_grass']
                    cov[k_sg] = np.maximum(cov[k_sg], add_)
                else:
                    NEVER_BARE_STATS['no_slot'] = int(bare_.sum())
                    add_ = np.zeros_like(add_)
                if FAR_TINT[0] > 0:
                    # (--ground-far-tint, below: how much small flora covers each texel now, the grass lists counted whole)
                    tint_flora_ = np.clip(np.asarray(small_, np.float32) + add_ + (lists_ if lists_ is not None else 0.0), 0.0, 1.0)
                    tint_ok_ = ok_
        for k in pal.masks:
            if pal.roles[k] in keep:
                w8 = np.clip(np.round(cov[k] * 255), 0, 255).astype(np.uint8)
                side[k] = np.ascontiguousarray(w8.T if transposed else w8)
        for e in pal.extras:
            # --dry-meadow: a dry role's mask in its host slot (a flat role: no mask of its own), where the node has any.
            w8 = np.clip(np.round(cov[pal.slot[e]] * 255), 0, 255).astype(np.uint8)
            if w8.any():
                side[pal.host[e]] = np.ascontiguousarray(w8.T if transposed else w8)
        if FLORA_SIDE_HOST_ZERO[0]:
            for e in pal.extras:
                if pal.host[e] not in side:
                    side[pal.host[e]] = np.zeros(cov.shape[1:], np.uint8)
        drawn = {pal.slot[r] for r in keep if pal.slot[r] in tex}
        ways_g_ = (P._v or {}).get('ways')
        if ways_g_ is not None and side:
            # (placed_gate's way_flora: the densest flora mask on each way texel -- carriageway, margin and the shoulder -- averaged)
            wg_ = ways_g_.T if transposed else ways_g_
            if wg_.any():
                fl_ = np.max(np.stack([np.asarray(a, np.float32) for a in side.values()]), 0) / 255.0
                way_flora_ = float(fl_[wg_].mean())
    phys_cov = None
    if plan:
        # The channels go to their slots, in slot order as to_weights composites them; what the node's borders show, by id, for the seam gate.
        by_slot = sorted(pplan['ids'], key=lambda i: pplan['slot'][i])
        chs = [plan['chan'][i] for i in by_slot]
        tint_ = pplan.get('tint')
        if FAR_TINT[0] > 0 and tint_ and tint_.get('grass') in plan['chan'] and tint_.get('soil') and tint_flora_ is not None:
            # --ground-far-tint: under grass, soil-like textures towards the node's grass texture (what reads past the flora radius)
            NEVER_BARE_STATS['tinted'] = far_tint(cov, [plan['chan'][i] for i in tint_['soil'] if i in plan['chan']],
                                                  plan['chan'][tint_['grass']], tint_flora_, tint_ok_)
        pt_ = pplan.get('patch')
        v_ = P._v or {}
        if GROUND_PATCHES[0] > 0 and pt_ and pt_.get('kinds') and v_.get('p_wet') is not None and v_.get('bare_ok') is not None:
            # --ground-patches: after the tint (it moves soil to grass under grass; the patches then lay theirs on top)
            hc_ = [plan['chan'][i] for i in pt_['hosts'] if i in plan['chan']]
            kc_ = {k: plan['chan'][i] for k, i in pt_['kinds'].items() if i in plan['chan']}
            if hc_ and kc_:
                pw_ = patch_weights(v_, v_['X'], v_['Y'], GROUND_PATCHES[0])
                NEVER_BARE_STATS['patches'] = ground_patches(cov, hc_, kc_, pw_, v_['bare_ok'])
        bk_ = pplan.get('bank')
        if BANK_EDGE[0] and bk_ and bk_.get('target') in plan['chan'] and v_.get('bank_band') is not None:
            # --bank-edge: the wet band takes the node's mud (or stony grass, or soil) from its grasses and soils
            hb_ = [plan['chan'][i] for i in bk_['hosts'] if i in plan['chan']]
            if hb_:
                NEVER_BARE_STATS['bank'] = ground_patches(cov, hb_, {'bank': plan['chan'][bk_['target']]},
                                                          {'bank': np.full(v_['bank_band'].shape, BANK_SHARE, np.float32)}, v_['bank_band'])
        total = np.maximum(cov[chs].sum(0), 1e-6)
        edges = {i: (cov[plan['chan'][i], :, 0] / total[:, 0], cov[plan['chan'][i], :, -1] / total[:, -1],
                     cov[plan['chan'][i], 0, :] / total[0, :], cov[plan['chan'][i], -1, :] / total[-1, :]) for i in pplan['ids']}
        edges = {i: tuple(a.astype(np.float16) for a in v) for i, v in edges.items()}
        full = np.zeros((P.R,) + cov.shape[1:], np.float32)
        full[pal.masks] = cov[pal.masks]
        W_tex = gl.to_weights(cov[chs])
        # A slope-alpha layer's mid weights show its displacement tile as a grid; native paints most of them nearly on or off.
        for j, i in enumerate(by_slot):
            k_ = (pplan.get('curve') or {}).get(i)
            if k_:
                W_tex[j] = np.clip(0.5 + (W_tex[j] - 0.5) * k_, 0.0, 1.0)
        W = np.zeros_like(full)
        W[pal.masks] = full[pal.masks]
        cov_slots = np.zeros_like(full)
        cov_slots[pal.masks] = full[pal.masks]
        phys_cov = np.zeros_like(full)
        for j, i in enumerate(by_slot):
            k = pplan['slot'][i]
            W[k] = W_tex[j]
            phys_cov[k] = cov[chs[j]]
            if k not in pal.masks:
                cov_slots[k] = cov[chs[j]]
        cov = cov_slots
        if P.side:
            drawn = set(pplan['slot'].values())
    else:
        W = np.zeros_like(cov)
        W[tex] = gl.to_weights(cov[tex])
        W[pal.masks] = cov[pal.masks]
    block = bytearray()
    for k in range(16):
        if k < len(pal.roles) and (pal.roles[k] in keep if drawn is None else k in drawn):
            w8 = np.clip(np.round(W[k] * 255), 0, 255).astype(np.uint8)
            if transposed:
                w8 = w8.T
            block += struct.pack('<I', 1) + _png(np.ascontiguousarray(w8))
        else:
            block += struct.pack('<I', 0)
    st = (res - 1) // (hverts - 1)
    phys_slots = sorted(set(tex) | set(pplan['slot'].values())) if pplan and P.side else tex
    sub = (phys_cov if phys_cov is not None else cov)[phys_slots][:, ::st, ::st][:, :hverts, :hverts]
    phys = np.array(pplan['phys'] if pplan else tex, np.int8)[np.argmax(sub, axis=0)]
    if transposed:
        phys = phys.T
    sums = {r: float(cov[k].mean()) for k, r in enumerate(pal.roles)}
    sums.update(ex_sums)
    sums.update({'_placed:' + k: v for k, v in placed_sums(P._v, cov[0].size).items()})
    if way_flora_ is not None:
        sums['_placed:way_flora'] = way_flora_
    return (x, y), bytes(block), np.ascontiguousarray(phys).tobytes(), sums, edges, side, vside


def _file_digest(path):
    """sha1 of a file's bytes (a fine node: what --flora-fine-dry reads), 'none' without it."""
    import hashlib
    if not os.path.exists(path):
        return 'none'
    h = hashlib.sha1()
    with open(path, 'rb') as fh:
        for b in iter(lambda: fh.read(1 << 20), b''):
            h.update(b)
    return h.hexdigest()


def node_keys(all_nodes, job0, node_size, paths, sp, cx0, cy0, sea, rm, pal, tiles, roles_meta, town_win, roads, flora_scale,
              tile_spacing, stamp=()):
    """Per node the digest of everything Painter.paint reads for it (its heights, slope and hollows with a margin, the
    tiles, settlement windows and roads that reach it, in their order), plus 'code': the stages' code and globals."""
    import build_cache
    code_args = (build_cache.code_of('native_ground.py', 'ground_layers.py', 'ground_stats.py',
                                                  *(('flora_palettes.py',) if FLORA_PALETTES[0] else ())), pal_digest(pal),
                              rm.stamp, sp, cx0, cy0, sea, flora_scale, tile_spacing, *([list(stamp)] if stamp else []),
                              *([('trees_not_under_sea', TREES_NOT_UNDER_SEA[0])] if TREES_NOT_UNDER_SEA[0] else []),
                              *([('flora_fine_dry', FLORA_FINE_DRY[0])] if FLORA_FINE_DRY else []),
                              *([('sea_floor_paint', 1)] if SEA_FLOOR_PAINT[0] else []),
                              *([('flora_palette_res', FLORA_PALETTE_RES[0], 'way cores')] if FLORA_PALETTES[0] and FLORA_PALETTE_RES[0] != 129 else []),
                              *([('hybrid_field_stop', sorted(HYBRID_CORES))] if HYBRID_FIELD_STOP[0] else []),
                              *([('ways_keep', WAYS_KEEP_COVER, WAYS_KEEP_MARGIN)] if NEVER_BARE[0] > 0 or GROUND_PATCHES[0] > 0 else []),
                              *([('never_bare', NEVER_BARE[0], NEVER_BARE_CLUMP, NEVER_BARE_MIN,
                                  build_cache.code_of('land_growth_fields.py'))] if NEVER_BARE[0] > 0 else []),
                              *([('far_tint', FAR_TINT[0], FAR_TINT_SOIL.pattern, FAR_TINT_NOT.pattern)] if FAR_TINT[0] > 0 else []),
                              *([('ground_patches', GROUND_PATCHES[0], {k: (v[0].pattern,) + v[1:] for k, v in PATCH_KINDS.items()},
                                  PATCH_NOT.pattern, PATCH_GATHER, PATCH_MAX, build_cache.code_of('land_growth_fields.py'))]
                                if GROUND_PATCHES[0] > 0 else []),
                              *([('land_growth', 'per node', code_reach(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'land_growth_build.py'),
                                                                         ('paint', 'masks')), build_cache.code_of('land_growth_fields.py'))]
                                if LAND_GROWTH and PAINT_NODE_KEYS[0] else
                                [('land_growth', LAND_GROWTH['digest'], build_cache.code_of('land_growth_build.py', 'land_growth_fields.py'))]
                                if LAND_GROWTH else []),
                              *([('nature_woods', NATURE_WOODS['digest'], build_cache.code_of('nature_woods.py'))]
                                if NATURE_WOODS else []),
                              *([('ring_mask_meet', RING_MASK_MEET[0], sorted(HYBRID_CORES))] if RING_MASK_MEET[0] else []),
                              *([('hybrid_village_trees', [(k, v['world'], v['edge'], v['clear'], v['band'])
                                                           for k, v in sorted(HYBRID_TREE_BAND.items())])] if HYBRID_TREE_BAND else []))
    code = build_cache.digest(*code_args)
    parts_dump = os.environ.get('CWE_NG_KEY_PARTS')   # (diagnosis: each part of the code key and of every node key, then stop)
    out = dict(code=code)
    Hf, slope, lap = (np.load(paths[k], mmap_mode='r') for k in ('H', 'slope', 'lap'))   # what the painters read
    Wf = np.load(paths['water'], mmap_mode='r') if paths.get('water') else None
    Hlf = np.load(paths['Hland'], mmap_mode='r') if paths.get('Hland') else None   # (--paint-fine-land: what the land tests read)
    txy = np.array([(t[0], t[1]) for t in tiles], np.float64).reshape(-1, 2)
    rstamp = {sid: (os.path.getsize(v[0]), os.path.getmtime(v[0]), v[1]) if os.path.exists(v[0]) else v for sid, v in roles_meta.items()}
    rbb = [(r['pts'][:, 0].min(), r['pts'][:, 1].min(), r['pts'][:, 0].max(), r['pts'][:, 1].max()) for r in roads]
    D = tile_spacing
    for nd in all_nodes:
        x0, y0 = job0(nd)
        c0, c1 = max(0, int((x0 - cx0) / sp) - 3), min(Hf.shape[1], int((x0 + node_size - cx0) / sp) + 4)
        r0, r1 = max(0, int((y0 - cy0) / sp) - 3), min(Hf.shape[0], int((y0 + node_size - cy0) / sp) + 4)
        w = (slice(r0, r1), slice(c0, c1))
        r_ = 1.3 * D
        near = np.nonzero((txy[:, 0] > x0 - r_) & (txy[:, 0] < x0 + node_size + r_) & (txy[:, 1] > y0 - r_) & (txy[:, 1] < y0 + node_size + r_))[0] if len(txy) else []
        tl = [(int(k), tiles[k], rstamp.get(tiles[k][3])) for k in near]
        tw = []
        for tid, wx0, wy0, step, _, _, nr, nc, dg in town_win:
            wx1, wy1 = wx0 + (nc - 1) * step, wy0 + (nr - 1) * step
            if not (wx1 < x0 or wx0 > x0 + node_size or wy1 < y0 or wy0 > y0 + node_size):
                tw.append((tid, dg))
        rl = [(r['pts'], r['tier'], r.get('surface')) + ((r.get('kind'),) if ROAD_TIERS[0] else ()) for r, (a, b, c, d) in zip(roads, rbb)
              if c > x0 - 20 and a < x0 + node_size + 20 and d > y0 - 20 and b < y0 + node_size + 20]
        nargs = (nd, x0, y0, node_size, np.asarray(Hf[w]), np.asarray(slope[w]), np.asarray(lap[w]), tl, tw, rl,
                 np.asarray(Wf[w]) if Wf is not None else None,
                 *([np.asarray(Hlf[w])] if Hlf is not None else []),
                 *([('land_growth', lgnode_digest(LAND_GROWTH, x0, y0, node_size))] if PAINT_NODE_KEYS[0] and LAND_GROWTH else []),
                 *([('fine_dry', _file_digest(os.path.join(FLORA_FINE_DRY[1], f'{nd[0]}_{nd[1]}.u16')))] if FLORA_FINE_DRY else []))
        out[nd] = build_cache.digest(*nargs)
        if parts_dump:
            out.setdefault('_parts', {})[f'{nd[0]},{nd[1]}'] = [build_cache.digest(v) for v in nargs]
    if parts_dump:
        import json
        lgp = {}
        if LAND_GROWTH:
            x0, y0 = job0(all_nodes[0])
            lgp = {str(k): build_cache.digest(_lg_canon(v) if k not in ('dir',) else v) for k, v in LAND_GROWTH.items()}
        with open(parts_dump, 'w', encoding='utf-8') as fh:
            json.dump(dict(code=code, code_parts=[build_cache.digest(v) for v in code_args],
                           code_names=['code_of', 'pal_digest', 'rm.stamp', 'sp', 'cx0', 'cy0', 'sea', 'flora_scale', 'tile_spacing', '...rest'],
                           stamp=[repr(s)[:300] for s in stamp], lg_keys=lgp, nodes=out['_parts'],
                           roles_meta={k: repr(v)[:200] for k, v in roles_meta.items()}), fh, indent=1)
        raise SystemExit(f'CWE_NG_KEY_PARTS: the key parts -> {parts_dump}; stopped')
    return out


def allocate(rank, budget, nodes_all, max_roles=None):
    """Per-node role sets within the slice budget. Roles are ranked by coverage + 10 x flora share; a node keeps every
    role with a visible share until the budget runs out, then the lowest-ranked (node, role) pairs are dropped first.
    max_roles: {node: most roles it keeps, base_soil included} (the rest dropped first, whatever the budget).
    Returns ({node: set(roles)}, slices, dropped)."""
    cand = []
    keep = {}
    capped = 0
    for node in nodes_all:
        rr = rank[node]
        keep[node] = {ROLES[0][0]}
        mine = []
        for role, (mean, mx) in rr.items():
            if role == ROLES[0][0]:
                continue
            if mx < 0.04 or mean < 2e-5:
                continue
            fl = role in FLORA_ROLES or role in TREE_ROLES
            score = mean * (11.0 if fl else 1.0)
            if role in ROAD_ROLES:
                score = 1e9   # a road never folds into base_soil (ROADS_DESIGN 5.6)
            mine.append((score, node, role))
        cap = (max_roles or {}).get(node)
        if cap is not None and len(mine) > cap - 1:
            mine.sort(reverse=True)
            capped += len(mine) - (cap - 1)
            mine = mine[:cap - 1]
        cand += mine
    total = len(nodes_all) + len(cand)
    cand.sort()
    dropped = 0
    i = 0
    while total > budget and i < len(cand):
        total -= 1
        dropped += 1
        i += 1
    for score, node, role in cand[i:]:
        keep[node].add(role)
    return keep, total, dropped + capped


def fold_for(keep_set):
    """{dropped role: the kept role it folds into (None = dropped trees)}."""
    out = {}
    for role in FOLD:
        if role in keep_set:
            continue
        t = FOLD[role]
        seen = set()
        while t is not None and t not in keep_set and t not in seen:
            seen.add(t)
            t = FOLD.get(t, ROLES[0][0])
        out[role] = t if (t is None or t in keep_set) else ROLES[0][0]
    return out


# ---------------------------------------------------------------------------------------------------------------------
# Settlements

TOWN_GROUND = re.compile(r'soil_b|earth|manure|straw|dirt|mud', re.I)
TOWN_PAVING = re.compile(r'road_floor|paving|paved|cobble|stone_floor|street', re.I)


def settlement_extra(towns, scene_obj_dirs, pal):
    """The settlement ground texture covering most area that no wilderness role has: its <layer> block, or None.
    Areas per (scene, footprint radius) are cached."""
    area = {}
    d = os.path.join(gl.CACHE_DIR, 'texarea')
    os.makedirs(d, exist_ok=True)
    have = set(pal.tex.values())
    by_scene = {}
    for t in towns:
        by_scene.setdefault(t.scene, []).append(t)
    for scene, group in by_scene.items():
        t = group[0]
        cp = os.path.join(d, f'{scene}_{int(t.radius)}.json')
        a = None
        if os.path.exists(cp):
            a = json.load(open(cp))
        else:
            try:
                g = gl.scene_ground(t.scene, scene_obj_dirs, t.h, t.spacing)
            except Exception:
                g = None
            a = {}
            if g is not None and len(g['weights']):
                r = int(t.radius / g['spacing'])
                cy, cx = int(t.center[1] / g['spacing']), int(t.center[0] / g['spacing'])
                W = g['weights'][:, max(0, cy - r):cy + r:2, max(0, cx - r):cx + r:2].astype(np.float32)
                W[0] = 1.0
                C = gl.coverage(W)
                for k, L in enumerate(g['layers']):
                    if L['summer'] and not L['flora'] and L['tex'] not in ('', 'editor_grid_8'):
                        a[L['tex']] = a.get(L['tex'], 0.0) + float(C[k].sum()) * (2 * g['spacing']) ** 2
                a = {'areas': a, 'layers': {L['tex']: L['xml'] for L in g['layers'] if L['tex'] in a}}
                del g, W, C
            json.dump(a, open(cp, 'w'))
        if not a:
            continue
        for tex, v in a['areas'].items():
            if tex in have:
                continue
            tot, xml = area.get(tex, (0.0, a['layers'][tex]))
            area[tex] = (tot + v * len(group), xml)
    if not area:
        return None, []
    ranked = sorted(area.items(), key=lambda kv: -kv[1][0])
    # Town ground first (playtest 2: Epicrotea's market was the countryside's grassy soil): the most-used packed soil,
    # earth, straw or manure texture, else the largest area (village grass won that, and towns got no ground of their own).
    town = [kv for kv in ranked if TOWN_GROUND.search(kv[0])]
    tex, (_, xml) = (town or ranked)[0]
    return dict(xml=xml, tex=tex), [(t, a_) for t, (a_, _) in ranked[:6]]


WALL_EDGE = 8.0   # m: the walled-interior ground ramps over this width at the footprint radius


def walled_interior(t, scene, SX, SY):
    """0..1 over a scene's lattice: inside a town's or castle's walls (its footprint radius around the scene centre),
    a WALL_EDGE ramp at the radius. None for villages and Battanian settlements (their native ground inside is grass)."""
    if getattr(t, 'kind', '') not in ('town', 'castle') or scene.lower().startswith('battania'):
        return None
    d = np.hypot(SX - t.center[0], SY - t.center[1])
    return np.clip((t.radius - d) / WALL_EDGE + 0.5, 0.0, 1.0).astype(np.float32)


_SW = [None]   # settlement_windows' worker context: (pal, scene_obj_dirs, step, workdir, modules)


def _sw_init(ctx):
    _SW[0] = ctx
    _GROUP_MODULES[0] = ctx[4]
    if len(ctx) > 6:                     # --core-rock (D142): the pool's workers do not inherit the parent's globals
        import core_rock
        core_rock.CORE_ROCK[0] = float(ctx[6])
        if len(ctx) > 7:
            core_rock.FALLBACK[0] = int(ctx[7])


def _sw_scene(job):
    """One settlement scene's ground converted to roles, cut out for each settlement placed from it whose window the
    build cache does not hold (want): [(id, x0, y0, step, coverage uint8, blend uint8)], {id: substituted share}, message
    (a pool job)."""
    scene, h, spacing, group, want, pilot, trees_out = job[:7]
    pal, scene_obj_dirs, step0, workdir, modules, flat = _SW[0][:6]
    steps = job[7] if len(job) > 7 else {}            # {id: window step} for settlements on finer weight nodes
    id_towns = job[8] if len(job) > 8 else frozenset()  # settlements on palette nodes: their own textures by global id too
    out, subst, msg = [], {}, None
    try:
        g = gl.scene_ground(scene, scene_obj_dirs, h, spacing, keep_flora=True)
    except Exception as ex:
        msg = f'  ground of {scene} not read ({type(ex).__name__}: {ex})'
        g = None
    if g is None or not len(g['weights']):
        return out, subst, msg
    sp = g['spacing']
    st = max(1, int(round(1.6 / sp - 0.25)))
    A = g['weights'][:, ::st, ::st].astype(np.float32)
    SX, SY = np.meshgrid(np.arange(A.shape[2]) * sp * st, np.arange(A.shape[1]) * sp * st)
    cov, sub = convert(pal, g['layers'], A, SX, SY, scene_group(scene, modules), _seed(scene), allow_settlement=True,
                       walled=walled_interior(group[0], scene, SX, SY), blades=pilot, no_trees=trees_out)
    ids, idc, info = ids_of(g['layers'], A, pal, scene_group(scene, modules), flat, True) if any(t.id in id_towns for t in group) else ([], None, {})
    import core_rock
    if core_rock.CORE_ROCK[0] > 0 and h is not None:
        # --core-rock (D142): the scene's grass and soil on faces over DEG turn rock, before each settlement's window is cut
        w_ = core_rock.weight(core_rock.slope_deg(h, spacing, SX, SY), core_rock.CORE_ROCK[0])
        cov, mv_ = core_rock.roles(cov, pal.roles, w_)
        rid_ = None
        if idc is not None and len(ids):
            fb_ = None
            if core_rock.FALLBACK[0] and isinstance(flat, dict) and flat.get('rock') is not None:
                fb_ = (flat['rock'], _id_info(pal.blocks['rock'], 'rock', pal.tex['rock']))
            ids, idc, rid_ = core_rock.ids(ids, idc, info, w_, fallback=fb_)
        a_ = float(mv_.sum()) * (sp * st) ** 2
        msg = ((msg + '\n') if msg else '') + (f'  core rock: {scene} ({", ".join(t.id for t in group)}): {a_:,.0f} m2 of grass / soil over '
                                               f'{core_rock.CORE_ROCK[0]:g} deg to rock' + ('' if idc is None or not len(ids) else
                                               f'; ids: {"own rock " + str(rid_) if rid_ is not None else "no own rock texture, ids kept"}'))
    del A, SX, SY, g
    for t in group:
        if t.id not in want:
            continue
        step = steps.get(t.id, step0)
        R_ = getattr(t, 'outer', t.radius) + getattr(t, 'blend', 60.0) + step
        i0 = int(math.floor((t.world[0] - R_) / step)); i1 = int(math.ceil((t.world[0] + R_) / step))
        j0 = int(math.floor((t.world[1] - R_) / step)); j1 = int(math.ceil((t.world[1] + R_) / step))
        X, Y = np.meshgrid(np.arange(i0, i1 + 1) * step, np.arange(j0, j1 + 1) * step)
        Cs, tt = gl.settlement_coverage(X, Y, t, cov, sp * st)
        extra_ = None
        if t.id in id_towns:
            Is, _ = gl.settlement_coverage(X, Y, t, np.round(idc * 255).astype(np.uint8), sp * st)
            extra_ = (ids, np.round(Is * 255).astype(np.uint8), info)
        out.append((t.id, i0 * step, j0 * step, step, np.round(Cs * 255).astype(np.uint8), np.round(tt * 255).astype(np.uint8), extra_))
        subst[t.id] = sub
    return out, subst, msg


# Settlement fields a _sw_scene job does without: the scene's entity list (MBs) and its heights (sent once per scene).
_SW_HEAVY = ('entities', 'h', '_siege')


def pal_digest(pal):
    """What a palette changes in the painted ground: roles, textures, layer blocks and the conversion's own key."""
    import build_cache
    return build_cache.digest(pal.key, pal.roles, pal.tex, pal.blocks, pal.vec, pal.flora_layer)


def _ground_stamp(scene, scene_obj_dirs):
    """scene_ground's own stamp of a scene's ground (its terrain.bin and scene.xscene), or None."""
    sd = next((os.path.join(d, scene) for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'terrain.bin'))), None)
    if sd is None:
        return None
    tbp, xsp = os.path.join(sd, 'terrain.bin'), os.path.join(sd, 'scene.xscene')
    return (os.path.getsize(tbp), os.path.getmtime(tbp), os.path.getsize(xsp))


def settlement_windows(towns, scene_obj_dirs, pal, step, workdir, modules, workers=4, blades_scenes=frozenset(), trees_out=False,
                       trees_scenes=None, steps=None, id_towns=frozenset(), flat=None):
    """Every settlement's own ground at the world texel lattice (spacing `step`), converted to roles: coverage and
    blend saved per settlement for the painters. Returns ([(id, x0, y0, step, cov npy, tt npy, rows, cols, digest)],
    substitution shares). One pool job per scene (199 scenes took ~140 s in one process); results kept in scene order.
    Each settlement's window is a build-cache product (World Architecture v2 part 5): its scene's ground, the palette and
    its placement; only scenes with a window not held are converted. steps: {id: step} for settlements whose window
    reaches finer weight nodes (--weight-level-nodes), converted at that node's texel instead of `step`. id_towns: those on
    palette nodes, their textured ground by global id as well. Returns a third value then: {index in the list: (npy, ids)}."""
    steps = steps or {}
    import build_cache
    # The scenes whose tree layers leave the roles (flora.bin instances instead, tile_flora.plan_settlements): the
    # pilots' only, also when --town-blades-all gives every settlement the blades.
    tsc = blades_scenes if trees_scenes is None else trees_scenes
    by_scene = {}
    for t in towns:
        by_scene.setdefault(t.scene, []).append(t)

    def light(t):
        p = object.__new__(type(t))
        p.__dict__ = {k: v for k, v in t.__dict__.items() if k not in _SW_HEAVY}
        return p
    import core_rock
    stage = build_cache.Stage('ground_window', build_cache.digest(
        build_cache.code_of('native_ground.py', 'ground_layers.py', 'ground_stats.py', 'core_rock.py'), pal_digest(pal),
        *((('core_rock', float(core_rock.CORE_ROCK[0])),) if core_rock.CORE_ROCK[0] > 0 else ()),
        *((('core_rock_fallback', 1),) if core_rock.CORE_ROCK[0] > 0 and core_rock.FALLBACK[0] else ())))
    keys, got = {}, {}
    for scene, group in by_scene.items():
        g0 = group[0]
        sk = (scene, _ground_stamp(scene, scene_obj_dirs), g0.scene_stamp, getattr(g0, 'h_digest', None), g0.kind, g0.center, float(g0.radius),
              scene_group(scene, modules), step, scene in blades_scenes, scene in tsc and trees_out)
        for t in group:
            keys[t.id] = stage.key(sk, t.id, t.world, t.center, t.R, t.Rinv, float(t.radius), float(getattr(t, 'outer', t.radius)),
                                   getattr(t, 'outer_dir', None), float(getattr(t, 'blend', 60.0)),
                                   *((('step', float(steps[t.id])),) if t.id in steps else ()), *((('ids',),) if t.id in id_towns else ()))
            v = stage.get(keys[t.id])
            if v is not None:
                got[t.id] = v
    jobs = [(scene, group[0].h, group[0].spacing, [light(t) for t in group], {t.id for t in group if t.id not in got}, scene in blades_scenes,
             scene in tsc and trees_out, {t.id: steps[t.id] for t in group if t.id in steps}, frozenset(t.id for t in group if t.id in id_towns))
            for scene, group in by_scene.items() if any(t.id not in got for t in group)]
    import core_rock
    ctx = (pal, scene_obj_dirs, step, workdir, modules, flat, core_rock.CORE_ROCK[0], core_rock.FALLBACK[0])
    import multiprocessing as mp
    pool = mp.Pool(workers, initializer=_sw_init, initargs=(ctx,)) if workers > 1 and jobs else None
    if pool is None:
        _sw_init(ctx)
    try:
        for n, (o, s, msg) in enumerate((pool.imap if pool else map)(_sw_scene, jobs)):
            if msg:
                print(msg)
            for tid, x0, y0, st_, cov8, tt8, ex_ in o:
                got[tid] = dict(x0=x0, y0=y0, step=st_, cov=cov8, tt=tt8, sub=s[tid], extra=ex_,
                                digest=build_cache.digest(x0, y0, st_, cov8, tt8, ex_[:2] if ex_ else None))
                stage.put(keys[tid], got[tid], label=tid)
            if (n + 1) % 25 == 0:
                print(f'  settlement ground: {n + 1}/{len(jobs)} scenes converted')
    finally:
        if pool:
            pool.close()
            pool.join()
    stage.report()
    out, subst = [], {}
    town_ids = {}
    for scene, group in by_scene.items():
        for t in group:
            v = got.get(t.id)
            if v is None:
                continue
            if v.get('extra'):
                p3 = os.path.join(workdir, f'town_{t.id}_ids.npy')
                np.save(p3, v['extra'][1])
                town_ids[len(out)] = (p3, v['extra'][0], v['extra'][2])
            p1 = os.path.join(workdir, f'town_{t.id}_cov.npy')
            p2 = os.path.join(workdir, f'town_{t.id}_tt.npy')
            np.save(p1, v['cov'])
            np.save(p2, v['tt'])
            out.append((t.id, v['x0'], v['y0'], v['step'], p1, p2, v['cov'].shape[1], v['cov'].shape[2], v['digest']))
            subst[t.id] = v['sub']
    return (out, subst, town_ids) if id_towns else (out, subst)


# ---------------------------------------------------------------------------------------------------------------------
# Builder entry

# The engine prepares every flora instance of the WHOLE terrain when the scene loads, short-view grass included, so
# the flora must fit a memory budget (2026-10-14, cwe_naval_full: native density over 1,444 km^2 of land needed more
# than 35 GB). Instances grow with the SQUARE of a mesh's density: about PLACE_C per km^2 of visible weight per
# density^2, the same for every measured kind ('Placed tree count, N, kind' in rgl_log: spruce 150, shrub__mix 152,
# shrub_d 153, tree_high__mix 147, beech 123, poplar 117 at native density; density x0.1 placed 1 % of them).
# Memory, livingnew town_EN1 1 on cwe_naval_full with 512^2 weights: peak private 16.6 GB with grass at density x0.1,
# 18.35 GB at x0.3, i.e. ~21.7 GB x factor^2 on top of ~16.4 GB.
PLACE_C = 150.0
NOT_PLACED = {'rock_new_green'}     # far-view, but never in the placed counts


def flora_instances(pal, area, far, trees_only=False):
    """{kind: expected instances} of the far-view (far=True) or short-view flora, from each role's visible area (m^2).
    trees_only: the far-view kinds with the tree flag alone (a streamed world: the rest are placed only near the camera)."""
    fk = gs.flora_kinds(pal.modules)
    out = {}
    for r in pal.roles:
        for m in gs.layer_meshes(pal.blocks[r]):
            f = fk.get(m['name'])
            if f and (f['vd'] > 300) == far and m['name'] not in NOT_PLACED and not (trees_only and not f['tree']):
                out[m['name']] = out.get(m['name'], 0.0) + PLACE_C * area[r] / 1e6 * m['density'] ** 2
    return out


def fit_flora(xs, pal, area, budget, far, trees_only=False):
    """Scales the far-view (or short-view) flora densities so the expected instances fit the budget (instances go
    with density^2, so the density factor is sqrt(budget / expected)); prints the counts. Returns (xs, report).
    trees_only (--far-budget-trees, streamed worlds): the far budget counts and scales only the tree-flagged kinds. The
    others (rock_new_yellow, dry_leafs_mix_a: view 5000 m, no tree flag) obey the flora rect, so the engine places them only
    in the near square; counted, they took about 70 % of build 59's 1.8 M and cut its trees to x0.227."""
    counts = flora_instances(pal, area, far, trees_only=trees_only)
    total = sum(counts.values())
    factor = min(1.0, math.sqrt(budget / total)) if (budget and total > 0) else 1.0
    if factor < 1.0:
        xs = scale_flora(xs, pal.modules, factor, far=far, trees_only=trees_only)
    kind = ('far-view trees and shrubs (tree flag)' if trees_only else 'far-view flora (trees, shrubs)') if far else 'short-view flora (grass, plants)'
    flag = '--far-flora-budget' if far else '--near-flora-budget'
    print(f'native ground: {kind} {total / 1e6:.2f} M instances at native density' +
          (f'; densities x{factor:.3f} for {total * factor * factor / 1e6:.2f} M ({flag} {budget / 1e6:.2f} M)' if factor < 1.0 else '') +
          ': ' + ', '.join(f'{k} {v * factor * factor / 1e3:.0f}k' for k, v in sorted(counts.items(), key=lambda kv: -kv[1])[:8]))
    return xs, dict(total=total, factor=factor, counts=counts)


def scale_flora(xs, modules, factor, far=True, trees_only=False):
    """Every far-view (or, far=False, short-view) mesh density in the scene's <layers> times factor (all seasons);
    trees_only: the tree-flagged ones alone."""
    fk = gs.flora_kinds(modules)
    i0, i1 = xs.find('<layers'), xs.find('</layers>')

    def sc(m):
        f = fk.get(m.group(2))
        return f'{m.group(1)}{float(m.group(3)) * factor:.3f}' if (f and (f['vd'] > 300) == far and not (trees_only and not f['tree'])) else m.group(0)
    return xs[:i0] + re.sub(r'(<mesh name="([^"]+)"[^>]*?density=")([-\d.]+)', sc, xs[i0:i1]) + xs[i1:]


def tree_kinds(modules):
    """Flora kinds flagged "tree" (kind flag 0x400000): the engine places them over the whole terrain, ignoring the
    scene's flora bounding rect."""
    import xml.etree.ElementTree as ET
    out = set()
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            if any(f.get('name') == 'tree' and f.get('value') == 'true' for f in k.iter('flag')):
                out.add(k.get('name'))
    return out


NEAR_TREE_PREFIX = 'cwe_near_'
NEAR_TREE_VIEW = 800.0   # m; FloraStream.cs: tree kinds under 2000 m obey the flora rect (the stock ones are 5000 m)


def add_near_trees(xs, modules, far_factor):
    """Near tier for trees and shrubs: every tree-flagged mesh of every layer and season gets a clone named
    cwe_near_<kind> at native density (its density / far_factor). The clone kinds (write_near_kinds) keep the tree flag
    but see 800 m, so the patched engine limits them to the flora rect: none at load, native density around the
    camera once FloraStream rebuilds them. Returns (xs, base kind names cloned)."""
    if far_factor >= 1.0:
        return xs, set()
    trees = tree_kinds(modules)
    used = set()
    i0, i1 = xs.find('<layers'), xs.find('</layers>')

    def meshes(m):
        body = m.group(1)
        found = re.findall(r'<mesh [^>]*/>', body)
        add = []
        for t in found:
            name = re.search(r'name="([^"]+)"', t).group(1)
            if name not in trees:
                continue
            used.add(name)
            d = float(re.search(r'density="([-\d.]+)"', t).group(1)) / far_factor
            c = t.replace(f'name="{name}"', f'name="{NEAR_TREE_PREFIX}{name}"', 1)
            c = re.sub(r'density="[-\d.]+"', f'density="{d:.3f}"', c, count=1)
            c = re.sub(r'index="\d+"', f'index="{len(found) + len(add)}"', c, count=1)
            c = re.sub(r'seed_index="(\d+)"', lambda s: f'seed_index="{int(s.group(1)) + 7}"', c, count=1)
            add.append(c)
        return '<meshes>' + body + ''.join(add) + '</meshes>'
    return xs[:i0] + re.sub(r'<meshes>(.*?)</meshes>', meshes, xs[i0:i1], flags=re.S) + xs[i1:], used


FAR_GRASS_PREFIX = 'cwe_far_'


def grass_kinds(modules):
    """Flora kinds flagged "is_grass" (the streamed grass FloraStream rebuilds round the camera)."""
    import xml.etree.ElementTree as ET
    out = set()
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if not os.path.exists(p):
            continue
        for k in ET.parse(p).getroot().iter('flora_kind'):
            if any(f.get('name') == 'is_grass' and f.get('value') == 'true' for f in k.iter('flag')):
                out.add(k.get('name'))
    return out


def add_far_grass(xs, modules, density, size):
    """The grass far band (--grass-far-band; the user 2026-11-10: "sparser, shorter grass from 150 to 300 m that fades in"):
    every is_grass mesh of every layer and season gets a clone cwe_far_<kind> at `density` x its density and `size` x its
    sizes. The clone kinds (write_near_kinds with FAR_GRASS_PREFIX) see the band's far edge and fade out there; FloraStream
    (grass_far_band_m) builds their records over the square grown to that edge, while the dense kinds keep the grass
    square. Returns (xs, base kind names cloned)."""
    grass = grass_kinds(modules)
    used = set()
    i0, i1 = xs.find('<layers'), xs.find('</layers>')

    def scale3(t, attr):
        m = re.search(attr + r'="([^"]+)"', t)
        if not m:
            return t
        vals = [float(v) * size for v in m.group(1).split(',')]
        return t.replace(m.group(0), f'{attr}="' + ', '.join(f'{v:.3f}' for v in vals) + '"', 1)

    def meshes(m):
        body = m.group(1)
        found = re.findall(r'<mesh [^>]*/>', body)
        add = []
        for t in found:
            name = re.search(r'name="([^"]+)"', t).group(1)
            if name not in grass:
                continue
            used.add(name)
            d = float(re.search(r'density="([-\d.]+)"', t).group(1)) * density
            c = t.replace(f'name="{name}"', f'name="{FAR_GRASS_PREFIX}{name}"', 1)
            c = re.sub(r'density="[-\d.]+"', f'density="{d:.3f}"', c, count=1)
            c = re.sub(r'index="\d+"', f'index="{len(found) + len(add)}"', c, count=1)
            c = re.sub(r'seed_index="(\d+)"', lambda s: f'seed_index="{int(s.group(1)) + 11}"', c, count=1)
            c = scale3(scale3(c, 'size_min'), 'size_max')
            add.append(c)
        return '<meshes>' + body + ''.join(add) + '</meshes>'
    return xs[:i0] + re.sub(r'<meshes>(.*?)</meshes>', meshes, xs[i0:i1], flags=re.S) + xs[i1:], used


def write_near_kinds(modules, module_dir, names, prefix=NEAR_TREE_PREFIX, view=NEAR_TREE_VIEW):
    """The module's ModuleData/flora_kinds.xml: a cwe_near_ clone (view distance NEAR_TREE_VIEW, fading out) of each kind
    (or `prefix` / `view`: the grass far band's cwe_far_ clones). The engine reads every module's ModuleData/flora_kinds.xml
    (War Sails ships one the same way)."""
    import copy
    import xml.etree.ElementTree as ET
    defs = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'flora_kinds.xml')
        if os.path.exists(p):
            for k in ET.parse(p).getroot().iter('flora_kind'):
                defs[k.get('name')] = k
    path = os.path.join(module_data_dir(module_dir), 'flora_kinds.xml')
    root = ET.Element('flora_kinds')
    for n in sorted(names):
        if n in defs:
            k = copy.deepcopy(defs[n])
            k.set('name', prefix + n)
            k.set('view_distance', f'{view:.3f}')
            # The engine reads view_distance only for kinds flagged fading_out (0x20000000; else 5000 m, 0x2F0279).
            flags = k.find('flags')
            if flags is None:
                flags = ET.SubElement(k, 'flags')
            for f in flags.findall('flag'):
                if f.get('name') == 'fading_out':
                    flags.remove(f)
            ET.SubElement(flags, 'flag', name='fading_out', value='true')
            root.append(k)
    old = set()
    if os.path.exists(path):   # other worlds built with other kinds keep theirs
        for k in ET.parse(path).getroot().iter('flora_kind'):
            if k.get('name') not in {e.get('name') for e in root}:
                root.append(k)
                old.add(k.get('name'))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as fh:   # the declaration as the native files write it
        fh.write('<?xml version="1.0" encoding="utf-8"?>' + NL + ET.tostring(root, encoding='unicode') + NL)
    return len(root) - len(old)


def stream_layers(modules, layer_names, xs):
    """Slots of the scene's layers with flora that the flora rect limits (any mesh not flagged "tree")."""
    trees = tree_kinds(modules)
    blocks = {L['name']: L for L in gl._layer_blocks(xs)}
    out = []
    for k, nm in enumerate(layer_names):
        L = blocks.get(nm)
        if L and any(m['name'] not in trees for m in gs.layer_meshes(L['xml'])):
            out.append(k)
    return out


def check_layers(pal, names, kept):
    """Build gate (2026-10-19, red countryside): every node's layers are palette layers, and every textured palette layer
    has a diffuse texture in each season it enables. Raises on the first problem (a node drawing a layer that is not
    there, or one with no texture, would draw the engine's missing texture)."""
    bad = []
    for r in pal.roles:
        if pal.flora_layer[r]:
            continue
        for season in SEASONS:
            # Summer must name its diffuse texture; fall / winter / spring keep summer's for any texture type they leave
            # out (native layers too), so only a diffuse they do name is checked.
            sb = _season_block(pal.blocks[r], season)
            if season != 'summer' and (not sb or 'type="diffusemap"' not in sb.group(0)):
                continue
            m = re.search(r'<texture type="diffusemap" name="([^"]*)"', sb.group(0)) if sb else None
            if not m or not m.group(1).strip() or m.group(1).strip() == 'none':
                bad.append(f'layer ng_{r} has no diffuse texture in {season}')
    known = set(names)
    for nd, ls in kept.items():
        miss = sorted(ls - known)
        if miss:
            bad.append(f'node {nd} uses layers not in the palette: {", ".join(miss)}')
        if not ls:
            bad.append(f'node {nd} has no layer')
    if bad:
        raise RuntimeError('native ground: layer check failed: ' + '; '.join(bad[:12]) + (f' (+{len(bad) - 12} more)' if len(bad) > 12 else ''))
    print(f'native ground: layer check ok ({len(names)} palette layers, {len(kept)} nodes)')


def replace_layers(xs, pal):
    start = xs.find('<layers')
    start = xs.find('>', start) + 1
    end = xs.find('</layers>')
    body = pal.xml()
    return xs[:start] + NL + body + '\t\t' + xs[end:]


def fine_land_grid(M, scene_name, H, nodes, node_size):
    """--paint-fine-land: the painter's heights for its land tests, on H's grid -- min(the coarse H, the lowest FINE ground within half
    a cell of each vertex). The game draws the fine ground (terrain_fine_<scene>, 1.59 m), which fine_ways cuts lower than the coarse
    grid in channels; the painter tested the coarse, so texels it called land were drawn under water with flora on them
    (flora_fine_water.py: live 69 10,332 small + 1,043 tree texels in the wild, 70 14,983 + 2,513; the bridge by Talivel). None if the
    fine heights aren't there."""
    fd = os.path.join(M, f'terrain_fine_{scene_name}')
    mp = os.path.join(fd, 'meta.txt')
    if not os.path.exists(mp):
        return None
    meta = dict(l.split(' ', 1) for l in open(mp, encoding='utf-8').read().splitlines() if ' ' in l)
    V, fmin, fmax = int(meta['V']), float(meta['hmin']), float(meta['hmax'])
    per = (H.shape[0] - 1) // nodes                         # coarse cells per node
    k = (V - 1) // per                                       # fine samples per coarse cell
    half = k // 2
    out = H.astype(np.float32).copy()
    n_ = 0
    for ny in range(nodes):
        for nx in range(nodes):
            p = os.path.join(fd, f'{nx}_{ny}.u16')
            if not os.path.exists(p):
                continue
            a = np.memmap(p, dtype='<u2', mode='r', shape=(V, V)).T          # x-major on disk -> [y, x]
            f = fmin + a.astype(np.float32) / 65535.0 * (fmax - fmin)
            pad = np.pad(f, half, mode='edge')
            # the min over a (2 half + 1)^2 window round every k-th sample: rows then columns
            r = np.stack([pad[i * k:i * k + 2 * half + 1].min(axis=0) for i in range(per + 1)])
            c = np.stack([r[:, j * k:j * k + 2 * half + 1].min(axis=1) for j in range(per + 1)], axis=1)
            win = out[ny * per:ny * per + per + 1, nx * per:nx * per + per + 1]
            np.minimum(win, c[:win.shape[0], :win.shape[1]], out=win)
            n_ += 1
    print(f'native ground: --paint-fine-land: the land tests on min(coarse, fine) over {n_} fine nodes; '
          f'{int((out < H - 0.5).sum())} vertices lower by over 0.5 m (p50 {float(np.median((H - out)[out < H - 0.5])) if (out < H - 0.5).any() else 0:.1f} m)')
    return out


def build_ground(M, modules, xs, H, sp, cx0, cy0, sea, nodes, node_size, wverts, hverts, towns, scene_obj_dirs,
                 road_lines, tiles, naval, transposed, slice_budget=1900, flora_scale=1.0, workers=4, tile_spacing=600.0, road_segments=None,
                 previews=(), preview_only=False, bake_settlements=True, far_budget=0, near_budget=0, map_scale=None, water_level=None,
                 stamp=(), node_wverts=None, node_max_roles=None, level_budgets=None, town_blades=True, tile_trees=False,
                 stamp_all=False, stamp_forests=True, stamp_all_rock=None, town_blades_all=False, palette_nodes=None, scene_name=None,
                 far_trees_only=False):
    """Native ground for the whole terrain. Returns (scene xml with the palette, layer names, {node: set(layer names)},
    WGHT blocks by (x, y), PHYM arrays by (x, y), report dict). far_budget: most far-view flora instances (trees,
    shrubs) for the whole terrain (0 = native densities)."""
    t0 = time.time()
    _GROUP_MODULES[0] = modules
    pal0 = Palette.default(modules)
    extra, ranked = (None, [])
    if towns and bake_settlements:
        extra, ranked = settlement_extra(towns, scene_obj_dirs, pal0)
    pal = Palette(modules, extra) if extra else pal0
    print('native ground palette: ' + ', '.join(f'{k}:{r} ({pal.tex[r]})' for k, r in enumerate(pal.roles)))
    if ranked:
        print('  settlement textures without a wilderness role (m2): ' + ', '.join(f'{t} ({a / 1e3:.0f}k)' for t, a in ranked))
    xs = replace_layers(xs, pal)
    rm = RegionMaps.load(M, modules, naval, scale=map_scale)
    work = os.path.join(gl.CACHE_DIR, f'ng_work_{os.getpid()}')
    if os.path.isdir(work):
        shutil.rmtree(work, ignore_errors=True)
    os.makedirs(work)
    try:
        sids = sorted({t[3] for t in tiles})
        roles_meta = {}
        for n, sid in enumerate(sids):
            r = scene_roles(M, sid, pal)
            if r is not None:
                roles_meta[sid] = r
        print(f'native ground: {len(roles_meta)} of {len(sids)} tile scenes converted to roles ({time.time() - t0:.0f} s)')
        palette_slots, slot_maps = [], {}
        if FLORA_PALETTES[0]:
            import flora_palettes as fp
            palette_slots = fp.slots_for(M, modules, [sid for sid in sids if sid in roles_meta])
            by_sid = {}
            for i, (sid_, k_, _, _) in enumerate(palette_slots):
                by_sid.setdefault(sid_, []).append((k_, i))
            for sid_, ki in by_sid.items():
                r_ = fp.scene_slot_maps(M, sid_, [k_ for k_, _ in ki])
                if r_ is not None:
                    slot_maps[sid_] = (r_[0], r_[1], [i for _, i in ki])
            print(f'native ground: flora palettes: {len(palette_slots)} native grass layers of {len(slot_maps)} scenes as slots, '
                  + ', '.join(f'{fp.SEASONS[si]} {sum(len(rec.get(si, ())) for *_, rec in palette_slots)}' for si in range(4)) + ' records')
        step = node_size / (wverts - 1)
        # Palette nodes (--ground-palettes): the global texture ids of the scenes that reach them, and of their settlements.
        palette_nodes = set(palette_nodes or ())
        flat, id_info, ids_meta, id_towns, town_ids = {}, {}, {}, frozenset(), {}
        if palette_nodes:
            flat, id_info = flat_ids(pal)
            r_ = 1.3 * tile_spacing + node_size
            for t in tiles:
                if t[3] not in ids_meta and any(abs(cx0 + (x_ + 0.5) * node_size - t[0]) < r_ and abs(cy0 + (y_ + 0.5) * node_size - t[1]) < r_ for x_, y_ in palette_nodes):
                    m_ = scene_ids(M, t[3], pal, flat)
                    if m_ is not None:
                        ids_meta[t[3]] = m_
                        id_info.update(m_[1]['info'])
            for t in towns or ():
                R_ = getattr(t, 'outer', t.radius) + getattr(t, 'blend', 60.0) + step
                if any(cx0 + x_ * node_size - R_ < t.world[0] < cx0 + (x_ + 1) * node_size + R_ and cy0 + y_ * node_size - R_ < t.world[1] < cy0 + (y_ + 1) * node_size + R_ for x_, y_ in palette_nodes):
                    id_towns |= {t.id}
            print(f'native ground: palettes on {len(palette_nodes)} nodes: {len(ids_meta)} scenes, {len(id_towns)} settlements with their own textures')
        town_win, subst, cores = ([], {}, {})
        if towns and bake_settlements:
            # Settlements inside a battle-stamp pilot: native blades (town_blades) and tree layers as instances (tile_flora).
            bsc = frozenset(t.scene for t in towns if town_blades and any(math.hypot(t.world[0] - px, t.world[1] - py) < r_
                                                                          for px, py, r_ in stamp))
            if bsc:
                print(f'native ground: town_blades in {len(bsc)} pilot settlement scenes ({", ".join(sorted(bsc)[:6])}{"..." if len(bsc) > 6 else ""})'
                      + ('; their tree layers carried as flora.bin instances' if TOWN_TREES[0] else ''))
            # --town-blades-all: every settlement's native blades as town_blades (a ground pass, no instances); the tree
            # layers leave the roles in the pilots only. Up to ~90 more level-9 slices (130 nodes hold settlement ground, 42
            # carry the slot already through --big-tier), folded by the allocator.
            allb = frozenset(t.scene for t in towns) if (town_blades and town_blades_all) else bsc
            if allb != bsc:
                print(f'native ground: town_blades in every settlement ({len(allb)} scenes, --town-blades-all); tree layers out in the pilots only')
            # A settlement whose window reaches a finer weight node (node_wverts: Sargot's) is converted at that node's texel:
            # paint_towns samples a window by nearest texel, so a 6.4 m window on a 3.2 or 1.6 m node only repeated its
            # texels (Sargot's gate_out road, 2026-10-27: blurred into a patch on build 50's level-10 node).
            fine_steps = {}
            if node_wverts:
                for t in towns:
                    R_ = getattr(t, 'outer', t.radius) + getattr(t, 'blend', 60.0) + step
                    nx0, nx1 = int((t.world[0] - R_ - cx0) // node_size), int((t.world[0] + R_ - cx0) // node_size)
                    ny0, ny1 = int((t.world[1] - R_ - cy0) // node_size), int((t.world[1] + R_ - cy0) // node_size)
                    wv_ = max(node_wverts.get((x_, y_), wverts) for x_ in range(nx0, nx1 + 1) for y_ in range(ny0, ny1 + 1))
                    if wv_ > wverts:
                        fine_steps[t.id] = node_size / (wv_ - 1)
                if fine_steps:
                    print(f'native ground: {len(fine_steps)} settlement windows at their finer nodes\' texel ('
                          + ', '.join(f'{k} {v:.2f} m' for k, v in sorted(fine_steps.items())[:6]) + ('...' if len(fine_steps) > 6 else '') + ')')
            sw_ = settlement_windows(towns, scene_obj_dirs, pal, step, work, modules, workers=workers, blades_scenes=allb,
                                     trees_out=TOWN_TREES[0], trees_scenes=bsc, steps=fine_steps, id_towns=id_towns, flat=flat)
            town_win, subst = sw_[:2]
            if len(sw_) > 2:
                for k_, (p_, ids_, info_) in sw_[2].items():
                    town_ids[k_] = (p_, ids_)
                    id_info.update(info_)
            if (PALETTE_CORE[0] or PALETTE_CORE_WEIGHT[0] != 1.0) and town_ids:
                by_id = {t.id: t for t in towns}
                cores = {k_: (float(by_id[town_win[k_][0]].world[0]), float(by_id[town_win[k_][0]].world[1]), float(by_id[town_win[k_][0]].radius))
                         for k_ in town_ids if town_win[k_][0] in by_id}
                print(f'native ground: {len(cores)} settlement cores: up to {PALETTE_CORE[0]} of 16 palette slots first for textures with {PALETTE_CORE_MIN[0]:g} of a node '
                      f'there and more (--palette-core-slots, --palette-core-min), core ground x{PALETTE_CORE_WEIGHT[0]:g} in the area ranking (--palette-core-weight)')
            if subst:
                v = np.array(list(subst.values()))
                worst = sorted(subst.items(), key=lambda kv: -kv[1])[:5]
                print(f'native ground: {len(town_win)} settlements; own ground texture substituted by role: mean {100 * v.mean():.0f}%, '
                      f'worst ' + ', '.join(f'{k} {100 * s_:.0f}%' for k, s_ in worst) + f' ({time.time() - t0:.0f} s)')
        gy, gx = np.gradient(H, sp)
        slope = np.degrees(np.arctan(np.hypot(gx, gy))).astype(np.float32)
        del gx, gy
        # Concavity: > 0 in hollows (ground below its surroundings), metres.
        lap = (box_blur(H[None], max(1, int(round(40.0 / sp))))[0] - H).astype(np.float32)
        paths = {}
        arrays = [('H', H.astype(np.float32)), ('slope', slope), ('lap', lap)]
        if water_level is not None and water_level.shape == H.shape:
            # The water fill's level per vertex (settlement water, river reaches; -inf none): no flora under it (WATER_MARGIN).
            arrays.append(('water', np.where(np.isfinite(water_level), water_level, -1e9).astype(np.float32)))
        if PAINT_FINE_LAND[0] and scene_name:
            hl_ = fine_land_grid(M, scene_name, H, nodes, node_size)
            if hl_ is not None:
                arrays.append(('Hland', hl_))
        for nm, arr in arrays:
            paths[nm] = os.path.join(work, nm + '.npy')
            np.save(paths[nm], arr)
        del arrays
        del slope, lap
        rmp = os.path.join(work, 'regionmaps.pkl')
        with open(rmp, 'wb') as fh:
            pickle.dump(rm, fh, protocol=pickle.HIGHEST_PROTOCOL)
        roads = painter_roads(road_segments, road_lines, cx0, cy0)
        import graph_roads
        if graph_roads.GRAPH_ROADS[0] and scene_name:
            # --graph-roads: the stretches of road graph edges the painter does not paint (the parties travel them), graded by their
            # traffic; none beside a painted way (D067: the build stops on a doubled road)
            add_, line_, _ = graph_roads.paint_plan(os.path.join(M, f'native_road_graph_{scene_name}.tsv'), roads)
            roads = roads + add_
            print(line_)
        gate_joins_ = []
        if GATE_JOIN[0] and roads:
            gate_joins_ = gate_join_roads(towns, scene_obj_dirs, roads)
            roads = roads + gate_joins_
            if scene_name:
                write_gate_records(M, scene_name, cx0, cy0)
        ctx = dict(pal=pal, modules=modules, regionmaps=rmp, H=paths['H'], slope=paths['slope'], lap=paths['lap'], water=paths.get('water'), Hland=paths.get('Hland'), sp=sp,
                   cx0=cx0, cy0=cy0, sea=sea, tiles=tiles, scene_roles=roles_meta, slot_maps=slot_maps, towns=town_win, roads=roads,
                   flora_scale=flora_scale, tile_spacing=tile_spacing, stamp=[tuple(p) for p in stamp], tile_trees=bool(tile_trees),
                   stamp_all=bool(stamp_all), stamp_forests=bool(stamp_forests), stamp_all_rock=stamp_all_rock,
                   flat_ids=flat, scene_ids=ids_meta, town_ids=town_ids, palette_nodes=sorted(palette_nodes), flora_side=bool(FLORA_SIDE[0]), region_fine=REGION_FINE[0],
                   cores=cores, switches=_switches(), town_keep=town_keep(towns))
        write_flags(M)
        if BIG_TIER[0]:
            print("native ground: the meadow's big-blade upper tier on (town_blades, --big-tier)")
        if stamp:
            print('native ground: battle-stamp pilots (campaign overlays off): ' + ', '.join(f'({x:.0f}, {y:.0f}) r {r:.0f} m' for x, y, r in stamp))
        # For the gate (ground_stats): inside a pilot no campaign forest or Mountain overlay is painted, so it is core ground.
        # (One world per module: x y r ease per line, in the settlements' world frame; empty = no pilot.)
        with open(os.path.join(M, 'native_stamp_pilots.txt'), 'w', encoding='utf-8') as fh:
            fh.write(''.join(f'{x:.2f} {y:.2f} {r:.1f} {STAMP_EASE:.1f}{NL}' for x, y, r in stamp) + (f'tile_trees 1{NL}' if tile_trees else '')
                     + (f'stamp_all 1{NL}' if stamp_all else '') + (f'stamp_forests 1{NL}' if stamp_all and stamp_forests else ''))
        if stamp_all:
            print('native ground: the battle stamp on every region (--stamp-all): '
                  + ('' if stamp_forests else 'campaign forests and the Mediterranean share, ')
                  + f'Mountain highland and slope rock under {stamp_all_rock or STAMP_ROCK:.0f} deg off map-wide'
                  + ('; the campaign forests (and their Mediterranean woods) kept outside the pilots' if stamp_forests else ''))
        ctxp = os.path.join(work, 'ctx.pkl')
        with open(ctxp, 'wb') as fh:
            pickle.dump(ctx, fh, protocol=pickle.HIGHEST_PROTOCOL)
        for name, (px, py, psz) in previews:
            _init_worker(ctxp)
            preview(_P[0], name, px, py, psz, M)
        if preview_only:
            return xs, None, None, None, None, None
        all_nodes = [(x, y) for y in range(nodes) for x in range(nodes)]
        job0 = lambda node: (cx0 + node[0] * node_size, cy0 + node[1] * node_size)
        # Each node's ranking and painting are build-cache products (World Architecture v2 part 5), keyed by what its
        # painter reads there: heights, slope and hollows, the battle tiles, settlement windows and roads reaching it.
        import build_cache
        nk = node_keys(all_nodes, job0, node_size, paths, sp, cx0, cy0, sea, rm, pal, tiles, roles_meta, town_win, roads,
                       flora_scale, tile_spacing, stamp=[tuple(p) for p in stamp] + ([('tile_trees',)] if tile_trees else [])
                       + ([('stamp_all', bool(stamp_forests), float(stamp_all_rock or STAMP_ROCK))] if stamp_all else [])
                       + ([('flora_side',)] if FLORA_SIDE[0] else []) + ([('flora_snap',)] if FLORA_SNAP[0] else []) + ([('flora_side_host_zero',)] if FLORA_SIDE_HOST_ZERO[0] else []) + ([('region_fine', REGION_FINE[0])] if REGION_FINE[0] else [])
                       # (D067 11-26: what the ways paint at is set at run time by --way-cover-strong, the re-laid roads by --road-through-settlements)
                       + ([('road_tiers_ways', sorted(WAYS.items()))] if ROAD_TIERS[0] else [])
                       + ([('road_readable', READABLE_FRINGE_KINDS)] if ROAD_READABLE[0] else [])
                       + ([('bank_reeds_placed', BANK_REED_GAP, BANK_REED_SHARE)] if BANK_KIT[0] else [])
                       + ([('road_edges', 'off_keep', ('shoulder', EDGE_SHOULDER), JUNCTION_ENDS, JUNCTION_CLUSTER, JUNCTION_R, EDGE_FRINGE_SHARE, EDGE_FRINGE_GAP, EDGE_FRINGE_GAP_SHARE,
                            EDGE_KIND_RUN, EDGE_REGION_SHARE, EDGE_WEIGHT_MIN, EDGE_SIZE, EDGE_WET, EDGE_DRY)] if ROAD_EDGES[0] else [])
                       + ([('pave_gates', [tuple(round(float(v), 1) for v in g) for g in PAVE_GATES], PAVE_REACH)] if PAVE_GATES else [])
                       + ([('road_tree_line', TREE_LINE_OFF, TREE_LINE_WIDTH)] if ROAD_TREE_LINE[0] else [])
                       + ([('road_over_outskirts', OUTSKIRT_START, OUTSKIRT_FADE)] if ROAD_OVER_OUTSKIRTS[0] else [])
                       + ([('never_bare_outskirts', OUTSKIRT_START, OUTSKIRT_FADE, TOWN_OWN_TEX.pattern)] if NEVER_BARE_OUTSKIRTS[0] else [])
                       + ([('bank_edge', BANK_BAND, BANK_SHARE, BANK_MAX_SLOPE, BANK_REED_GAP, BANK_REED_SHARE)] if BANK_EDGE[0] else [])
                       + ([('road_edge_break', ROAD_EDGE_BREAK[0], 'roads only')] if ROAD_EDGE_BREAK[0] else [])
                       + ([('settle_roads', ROAD_KEEP_SHARE, town_keep(towns))] if SETTLE_ROADS[0] else [])
                       + ([('gate_join', 1)] if GATE_JOIN[0] else [])
                       + ([('way_no_bush', 1)] if WAY_NO_BUSH[0] else [])
                       + ([('graph_roads', 1)] if __import__('graph_roads').GRAPH_ROADS[0] else [])
                       + ([('palettes', sorted(palette_nodes), {k: v[1]['stamp'] for k, v in ids_meta.items()}, sorted((k, v[1]) for k, v in town_ids.items()))] if palette_nodes else []))
        rank_stage = build_cache.Stage('ground_rank', nk['code'])
        node_stage = build_cache.Stage('ground_node', nk['code'])
        import multiprocessing as mp
        pool = [None]

        def imap(f, it):
            it = list(it)
            if not it:
                return iter(())
            if pool[0] is None:
                pool[0] = mp.Pool(workers, initializer=_init_worker, initargs=(ctxp,)) if workers > 1 else False
                if pool[0] is False:
                    _init_worker(ctxp)
            return pool[0].imap_unordered(f, it) if pool[0] else map(f, it)
        rank, rk, rank_ids, rank_strips = {}, {}, {}, {}
        for nd in all_nodes:
            rk[nd] = (rank_stage.key(nk[nd], 129, 'strips3', *((('cores', sorted(cores.items())),) if cores else ())) if nd in palette_nodes
                      else rank_stage.key(nk[nd], 129))
            v = rank_stage.get(rk[nd])
            if v is not None:
                rank[nd], rank_ids[nd] = v[:2]
                rank_strips[nd] = v[2] if len(v) > 2 else None
        for node, rr in imap(_rank_node, [(nd,) + job0(nd) + (node_size, 129) for nd in all_nodes if nd not in rank]):
            rank[node], rank_ids[node] = rr[:2]
            rank_strips[node] = rr[2] if len(rr) > 2 else None
            rank_stage.put(rk[node], rr)
        rank_stage.report()
        pplan = {}
        if palette_nodes:
            means_ = texture_means(os.path.dirname(os.path.abspath(M)), {v['tex'] for v in id_info.values()} | look_areamaps(id_info))
            if LOOK_BUSY[0]:
                TEX_BUSY.update(texture_busy(os.path.dirname(os.path.abspath(M)), {v['tex'] for v in id_info.values()}))
            pplan, gone_ = palettes_to_budget(sorted(palette_nodes), rank_ids, id_info, flat, len(pal.textured) + (len(pal.masks) if FLORA_SIDE[0] else 0), means_, pal,
                                              os.path.dirname(os.path.abspath(M)), PALETTE_TEXTURE_BUDGET[0], rank_strips)
            print('native ground: ' + palette_report(pplan, rank_ids, id_info, means_))
            if PALETTE_OWN_ROCK[0]:
                print(f'native ground: settlements\' own rock kept on {len(OWN_ROCK_PICKS)} palette nodes'
                      + ''.join(f'; {nd}: ' + ', '.join(f'{t} {v:g}' for t, v in p) for nd, p in sorted(OWN_ROCK_PICKS.items())[:12]))
            print('native ground: ' + band_report(pplan, rank_ids, rank_strips, id_info, means_))
            if gone_:
                print(f'native ground: texture budget folds {len(gone_)} diffuses: ' + ', '.join(gone_))
        # Weight slices are one D3D11 texture array per weight level (S2's TERRAIN_LAYERS.md): the nodes painted at another
        # resolution (node_wverts: e.g. Sargot's 3x3 at level 10) are budgeted on their own list (level_budgets[verts]).
        nwv = node_wverts or {}
        groups = {}
        for nd in all_nodes:
            groups.setdefault(nwv.get(nd, wverts), []).append(nd)
        if pplan:
            # A node files a map for each layer but its first, and 0x450800 cuts a list of 1024 px or more into its powers of two, a register each.
            maps_ = {nd: max(0, len(pl['ids']) - 1) for nd, pl in pplan.items()}
            if scene_name:
                # (12-06: the whole map's run 1 lost 7.5 h to --weight-lists-exact below) each node's maps, whatever its level:
                # check_build_flags.py --maps sums them over the next line's --weight-level-nodes before that build claims
                with open(os.path.join(M, f'weight_maps_{scene_name}.tsv'), 'w', encoding='utf-8', newline='\n') as fh_:
                    fh_.write('# x\ty\tmaps (the palette plan: a map for each layer but the first)\n')
                    for nd in sorted(maps_):
                        fh_.write(f'{nd[0]}\t{nd[1]}\t{maps_[nd]}\n')
            short = []
            for wv, nds in sorted(groups.items()):
                filed_ = sum(maps_.get(nd, 0) for nd in nds)
                if wv - 1 >= 1024 and filed_ & (filed_ - 1):
                    centre = tuple(sum(nd[i] for nd in nds) / len(nds) for i in (0, 1))
                    add, need = round_weight_list(filed_, centre, {nd: f for nd, f in maps_.items() if nd not in nds})
                    level_ = int(round(math.log2(wv - 1)))
                    print(f'native ground: weight level {level_}: {filed_} maps make {_split_lists(filed_)} lists, {filed_ + need} would make one: '
                          + (f'no nodes add up to {need}' if add is None else 'add ' + ';'.join(f'{nd[0]},{nd[1]}:{level_}' for nd in add) + ' to --weight-level-nodes'))
                    short.append(level_)
            if short and WEIGHT_LISTS_EXACT[0]:
                raise SystemExit(f'--weight-lists-exact: weight level(s) {short} not a power of two')
        keep, slices, dropped = {}, 0, 0
        for wv, nds in sorted(groups.items()):
            b_ = (level_budgets or {}).get(wv, slice_budget)
            k_, s_, d_ = allocate(rank, b_, nds, node_max_roles)
            for nd in nds:
                if nd in pplan:   # its slices: the masks it keeps, and a slot for each of its textures (set below); base_soil's isn't kept for itself
                    s_ += len(pplan[nd]['ids']) - 1
            keep.update(k_)
            slices, dropped = slices + s_, dropped + d_
            print(f'native ground: weight level {int(round(math.log2(wv - 1)))} ({len(nds)} nodes): {s_} weight slices '
                  f'(budget {b_}, engine limit 2048 a level), {d_} node-roles folded ({time.time() - t0:.0f} s)')
        if PALETTE_PLAN_ONLY[0]:
            # --palette-plan-only: the palette solve, its texture budget and the weight-list check are what a palette change
            # risks (the alpha's own-rock stall; --weight-lists-exact stops a build whose list is no power of two). Stop
            # here, before any node is painted or the world written.
            print(f'native ground: --palette-plan-only: palettes solved and weight lists checked ({time.time() - t0:.0f} s); stopping')
            raise SystemExit(0)
        wnodes, phym, sums = {}, {}, {}
        jobs, wk = [], {}
        edges = {}
        side_masks = {}
        palette_masks = {}
        if pplan:
            palette_words(pplan, pal, flat, id_info)
            # PHYM indexes scene-wide layers: each palette texture's physics by the first slot of the palette holding its material.
            phys_of = {}
            for k, r in enumerate(pal.roles):
                m_ = re.search(r'physics_material="([^"]*)"', pal.blocks[r])
                if m_:
                    phys_of.setdefault(m_.group(1), k)
            for nd, pl in pplan.items():
                by_slot = {k: i for i, k in pl['slot'].items()}
                slots_ = sorted(set(pal.textured) | set(by_slot)) if FLORA_SIDE[0] else pal.textured
                pl['phys'] = [phys_of.get(id_info[by_slot[k]]['phys'], k) if k in by_slot else k for k in slots_]
                keep[nd] = {r for r in keep[nd] if r not in FLAT_ROLES} | {pal.roles[k] for k in by_slot}
                if FAR_TINT[0] > 0:
                    # (--ground-far-tint: the writer moves soil-like kept textures' weight to the node's grass texture)
                    pl['tint'] = far_tint_ids(pl['ids'], id_info)
                if GROUND_PATCHES[0] > 0:
                    # (--ground-patches: the node's grass hosts and its kept soil / stony / mud / dry-grass textures)
                    pl['patch'] = patch_ids(pl['ids'], id_info)
                if BANK_EDGE[0]:
                    pl['bank'] = bank_ids(pl['ids'], id_info)
        for nd, pl in pplan.items():
            curve_ = {i: SLOPE_CURVES[i] for i in pl['ids'] if i in SLOPE_CURVES}
            if curve_:
                pl['curve'] = curve_
        # CWE_NG_PROFILE_NODES="x,y;x,y" (S5 11-26, env only, no flag: the builder profile and the D067 fix proof): paint just these
        # nodes, past the cache and storing nothing, timed one by one; with CWE_NG_DUMP=<dir> each node's WGHT block and flora
        # side masks go to <dir>/node_<x>_<y>.pkl. Then the build stops before anything of the world is written.
        prof_nodes_ = [tuple(int(v_) for v_ in s_.split(',')) for s_ in os.environ.get('CWE_NG_PROFILE_NODES', '').split(';') if s_.strip()]
        for nd in all_nodes:
            job = (nd,) + job0(nd) + (node_size, nwv.get(nd, wverts), keep[nd], fold_for(keep[nd]), transposed, hverts, flora_scale, pplan.get(nd))
            if prof_nodes_:
                if nd in prof_nodes_:
                    jobs.append(job)
                continue
            wk[nd] = node_stage.key(nk[nd], job[3:])
            v = node_stage.get(wk[nd])
            if v is not None:
                wnodes[nd], phym[nd], sums[nd], edges[nd] = v[:4]
                side_masks[nd] = v[4] if len(v) > 4 else None
                palette_masks[nd] = v[5] if len(v) > 5 else None
            else:
                jobs.append(job)
        if prof_nodes_:
            if _P[0] is None:
                _init_worker(ctxp)   # (every rank from the cache: no worker was set up in this process)
            dump_ = os.environ.get('CWE_NG_DUMP')
            for job in jobs:
                t_ = time.time()
                res_ = _write_node(job)
                print(f'native ground: profile node {job[0]} at {job[4]} px: {time.time() - t_:.1f} s painted and encoded')
                if dump_:
                    os.makedirs(dump_, exist_ok=True)
                    # (the node's palette plan with its ids' info: which slot holds which extra, so a reader names the slots)
                    pl_ = pplan.get(job[0])
                    try:
                        plan_ = dict(slot=dict(pl_['slot']), ids=list(pl_['ids']), info={i: dict(id_info[i]) for i in pl_['ids'] if i in id_info},
                                     # (where each source folds, and which id each flat role stands for: the road's paint lands on its
                                     # fold's channel, 12-02: p17b's roads near Sargot drew ground2, not their own ground_mud_b_d)
                                     to=dict(pl_.get('to') or {}), flat={r_: i_ for r_, i_ in getattr(_P[0], 'flat_id', {}).items()},
                                     to_info={i: {k_: v_ for k_, v_ in id_info[i].items() if k_ != 'xml'} for i in set((pl_.get('to') or {}).keys())
                                              | set((pl_.get('to') or {}).values()) | set(getattr(_P[0], 'flat_id', {}).values()) if i in id_info}) if pl_ else None
                        pickle.dumps(plan_)
                    except Exception:   # noqa: BLE001
                        plan_ = None
                    with open(os.path.join(dump_, f'node_{job[0][0]}_{job[0][1]}.pkl'), 'wb') as fh:
                        v_dbg_ = {k_: v_ for k_, v_ in ((_P[0]._v or {}) if _P[0] is not None else {}).items()
                                  if isinstance(v_, np.ndarray) and (k_.startswith('dbg_') or k_ in ('bare_ok', 'town_own', 'bank_band', 'ways', 'lg_field'))}
                        pickle.dump(dict(node=res_[0], block=res_[1], side=res_[5], pal=res_[6] if len(res_) > 6 else None, plan=plan_,
                                         roles=list(getattr(locals().get('pal'), 'roles', None) or []), dbg=v_dbg_, stats=dict(NEVER_BARE_STATS)),
                                    fh, protocol=pickle.HIGHEST_PROTOCOL)
            print(f'native ground: CWE_NG_PROFILE_NODES: {len(jobs)} nodes painted; stopping before the world is written')
            raise SystemExit(0)
        done = 0
        for node, block, phys, sm, ed, sd, vsd in imap(_write_node, jobs):
            wnodes[node] = block
            phym[node] = phys
            sums[node] = sm
            edges[node] = ed
            side_masks[node] = sd
            palette_masks[node] = vsd
            node_stage.put(wk[node], (block, phys, sm, ed) + ((sd,) if sd is not None else ()) + ((vsd,) if vsd is not None else ()), label=node)
            done += 1
            if done % 16 == 0:
                print(f'  native ground: {done}/{len(jobs)} nodes painted ({time.time() - t0:.0f} s)', end='\r')
        print()
        node_stage.report()
        if pool[0]:
            pool[0].close()
            pool[0].join()
        pal_file = os.path.join(M, f'terrain_palettes_{scene_name}.txt') if scene_name else None
        if pplan:
            print('native ground: ' + seam_report(pplan, edges))
            n_ex, n_pal = write_palettes(M, scene_name, nodes, node_size, pplan, pal, flat, id_info)
            print(f'native ground: {n_ex} extra textures, {n_pal} palettes on {len(pplan)} nodes -> {pal_file}')
            tb_, ts_, tn_, ty_ = palette_texture_bytes(palette_words(pplan, pal, flat, id_info)[0], pal, id_info, os.path.dirname(os.path.abspath(M)))
            print(f'native ground: extra textures take {tb_ / 1048576:.0f} MB of video memory at most ({ts_}): {tn_} files, '
                  + ', '.join(f'{k} {v / 1048576:.0f}' for k, v in sorted(ty_.items())) + (f'; budget {PALETTE_TEXTURE_BUDGET[0]:.0f} MB' if PALETTE_TEXTURE_BUDGET[0] else ''))
            if PALETTE_TEXTURE_BUDGET[0] and tb_ / 1048576 > PALETTE_TEXTURE_BUDGET[0]:
                raise SystemExit(f'palette textures over budget: {tb_ / 1048576:.0f} MB > {PALETTE_TEXTURE_BUDGET[0]:.0f} MB')
        elif pal_file and os.path.exists(pal_file):
            os.remove(pal_file)
        side_file = os.path.join(M, f'terrain_flora_masks_{scene_name}.bin') if scene_name else None
        if FLORA_SIDE[0]:
            n_b = write_flora_side(side_file, nodes, side_masks)
            print(f'native ground: flora side masks: {sum(len(v or ()) for v in side_masks.values())} masks, {n_b / 1048576:.0f} MB -> {side_file}')
            # A node's layer usage and slices are what it draws: the masks need neither.
            for nd in all_nodes:
                pl = pplan.get(nd)
                keep[nd] = {pal.roles[k] for k in pl['slot'].values()} if pl else {r for r in keep[nd] if pal.slot[r] in pal.textured}
            slices = sum(len(v) for v in keep.values())
            print(f'native ground: {slices} weight slices with the masks on the side (engine limit 2048 a list; over it needs terrain_weight_lists.txt)')
            if pplan:
                # A node's first layer files no map.
                filed = {wv - 1: sum(max(0, len(keep[nd]) - 1) for nd in nds) for wv, nds in groups.items()}
                import terrain_materials as tm
                n_w = sum(_split_lists(n) if px >= 1024 else (n + 2047) // 2048 for px, n in filed.items() if n)
                worst_ = 0
                parts_ = []
                for s_, c_ in zip(tm.SEASONS, palette_censuses(palette_words(pplan, pal, flat, id_info)[0], pal, id_info, os.path.dirname(os.path.abspath(M)))):
                    kinds_ = {}
                    for k_ in c_.values():
                        kinds_[k_] = kinds_.get(k_, 0) + 1
                    now_, padded_ = tm.lists_of(kinds_)
                    worst_ = max(worst_, padded_ + n_w)
                    parts_.append(f'{s_} {now_ + n_w} -> {padded_ + n_w}')
                print(f'native ground: terrain lists before and after the fill ({n_w} of weights): ' + ', '.join(parts_) + f'; worst registers to about t{95 + worst_} of t{95 + TERRAIN_LIST_LIMIT}')
                # Over the limit the engine's compile stops at a modal Retry/Cancel box (three season loads, 2026-11-02).
                if worst_ > TERRAIN_LIST_LIMIT:
                    raise SystemExit(f'terrain lists: {worst_} in the worst season, limit {TERRAIN_LIST_LIMIT}')
        elif side_file and os.path.exists(side_file):
            os.remove(side_file)
        # (After the side masks' block, not inside it: nested there, the layer usage, the list gate and the side file's
        # removal hung off --flora-palettes, and build 61 deleted the masks it had just written.)
        for ext in ('bin', 'txt'):
            old_ = os.path.join(M, f'terrain_flora_palette_{scene_name}.{ext}') if scene_name else None
            if old_ and os.path.exists(old_) and not FLORA_PALETTES[0]:
                os.remove(old_)
        if FLORA_PALETTES[0] and scene_name:
            import flora_palettes as fp
            pb = os.path.join(M, f'terrain_flora_palette_{scene_name}.bin')
            n_p = fp.write_masks(pb, nodes, len(palette_slots), palette_masks)
            # The node grid's origin in the scene's own coordinates (0, 0), which FloraPalettes.Near gets the camera in;
            # cx0, cy0 (the plan's) put a window world's slots kilometres away: none was ever near (the mini grass test, C bare).
            fp.write_records(os.path.join(M, f'terrain_flora_palette_{scene_name}.txt'), palette_slots, node_size, 0.0, 0.0, split=FLORA_PALETTES_SPLIT[0])
            per = [len(v or ()) for v in palette_masks.values()]
            print(f'native ground: flora palettes: {sum(per)} masks on {sum(1 for c in per if c)} nodes (at most {max(per or [0])} a node), '
                  f'{n_p / 1048576:.0f} MB -> {pb}')
        names = ['ng_' + r for r in pal.roles]
        kept = {nd: {'ng_' + r for r in keep[nd]} for nd in all_nodes}
        check_layers(pal, names, kept)
        cover = {r: float(np.mean([sums[nd][r] for nd in all_nodes])) for r in list(pal.roles) + pal.extras}
        print('native ground: coverage ' + ', '.join(f'{r} {100 * v:.1f}%' for r, v in cover.items()) + f' ({time.time() - t0:.0f} s)')
        # (placed_gate.py reads this line: each placing layer's output, to 4 decimals; a key counts only the nodes that reported it,
        # as a node from the build cache made before the line existed has none -- 'of N nodes' says how many did)
        pk_ = sorted({k for nd in all_nodes for k in sums[nd] if k.startswith('_placed:')})
        pl_ = [(e, cover[e], len(all_nodes)) for e in pal.extras]
        for k_ in pk_:
            have_ = [sums[nd][k_] for nd in all_nodes if k_ in sums[nd]]
            # (way_flora: the mean over the nodes with ways; the shares: over the whole map)
            pl_.append((k_[len('_placed:'):], float(np.mean(have_)) if k_ == '_placed:way_flora' else float(np.sum(have_)) / len(all_nodes),
                        len(have_)))
        print('native ground: placed layers: ' + ', '.join(f'{k} {100 * v:.4f}% of {n} nodes' for k, v, n in pl_)
              + f' ({len(all_nodes)} nodes)')
        area = {r: cover[r] * len(all_nodes) * node_size * node_size for r in cover}
        for h_, e_ in pal.extra_of.items():
            area[h_] = area[e_]   # (a host slot's meshes are its dry role's: grown on that role's mask, not the host's texture)
        # Flora budgets: the engine prepares every instance of the whole terrain at load.
        xs, near = fit_flora(xs, pal, area, near_budget, far=False)
        xs, far = fit_flora(xs, pal, area, far_budget, far=True, trees_only=far_trees_only)
        return xs, names, kept, wnodes, phym, dict(slices=slices, subst=subst, cover=cover, far=far, near=near)
    finally:
        # A painter in this process (one ground worker, or a preview) still maps H, slope, lap and the settlement windows from the
        # folder, and Windows deletes no mapped file: rmtree(ignore_errors) left each build's folder behind (38, 10.5 GB by build 62).
        pool_ = locals().get('pool')
        if pool_ and pool_[0]:
            pool_[0].terminate()
        _P[0] = None
        import gc
        gc.collect()
        if KEEP_WORK[0]:
            # --keep-ng-work: the painter's folder kept for an offline dump (ctx.pkl through _init_worker: R-122's painter_dump.py)
            print(f'native ground: --keep-ng-work: the painter folder kept at {work}')
        else:
            shutil.rmtree(work, ignore_errors=True)
        if os.path.isdir(work) and not KEEP_WORK[0]:
            left = [f for _, _, fs in os.walk(work) for f in fs]
            print(f'native ground: {len(left)} files left in {work} ({", ".join(left[:4])}{"..." if len(left) > 4 else ""})')


def preview(P, name, x0, y0, size, M, px=1024):
    """--ground-preview: the painter's roles and flora density for a window, as a PNG in the module folder."""
    res = min(2049, max(257, int(size / 3.2)))
    cov = P.paint(x0, y0, size, res)
    pal = P.pal
    fk = gs.flora_kinds(P.ctx['modules'])
    vecs = [pal.vec[pal.extra_of.get(r, r)] for r in pal.roles]   # (--dry-meadow: a host slot grows its dry role)
    fm = gs.flora_maps(vecs, flora_view(pal, cov))
    t = np.linspace(0.0, size, res)
    X, Y = np.meshgrid(x0 + t, y0 + t)
    wet = P._grid(P.H, X, Y) < P.sea
    img = gs.render_maps(pal.roles, cov[:len(pal.roles)], [pal.flora_layer[r] for r in pal.roles], fm['small'], fm['tree'], wet=wet)
    img = gs.label(img, f'painter {name}: {size / 1000:.1f} km at ({x0:.0f}, {y0:.0f})')
    out = os.path.join(M, f'ground_paint_{name}.png')
    Image.fromarray(img).save(out)
    _ = fk
    print(f'ground preview {name}: {out}')
