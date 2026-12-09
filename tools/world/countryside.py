"""The Kingdom Come 2 countryside, map-wide rules (PLAN_LOOKS_FIDELITY_KCD2.md section 4, user 2026-10-22; the second
reference loop is Seonon - Mag Arba - Andurn - the stream crossing, STATE.md). Native assets first; everything keyed to
campaign data (production, culture, roads, rivers, the map's trees), deterministic (positions hashed from cells), so
the loop's rules are the map's rules.

  work sites    each village's production places its site 250-900 m out on the right ground, joined to the village gate
                by a footpath (a tier-3 road the ground painter wears in): quarry / clay pit / mine / lumber camp and a
                charcoal burners' camp in the forest / hunters' camp / fish huts on the shore / salt works / olive press /
                vineyard rows / folds and horse lines. A wilderness.py working_site row of the village is used where it
                passes the ground rule. Every kind goes to native_worksites_<world>.tsv for WorkSites.cs's workers;
  forest floor  fallen logs, stumps and broken trunks, mossy rocks and brushwood where the campaign map is forest
                (species by the map's tree kinds; one feature per ~60 m cell, hashed), off the roads;
  river banks   reeds and stones along the rivers, fords where a track crosses a river without a bridge: a pebble bed
                (a painter strip), stepping stones across the water, puddle decals at the edges;
  roads         signposts at junctions (our cwe_signpost runtime asset; the destinations and board headings go to
                native_signposts_<world>.tsv for the gameplay side to letter), milestones along the Empire highways
                (cwe_milestone_empire), fences beside the tracks at village fields (native fence pieces at their measured
                pitch), a bench and a cairn at viewpoints where a road crests a ridge;
  scenery       native kitbashes at the wilderness sites the runtime assets do not cover: ruins, shielings, a Battanian
                hermitage; (inns, towers, forts, standing stones, chapels and mills are wild_build.py's);
  farmland      round every village: crop strips (stubble decals, a field fence, a haystack, a plough), an orchard of
                young trees, an apiary, a hunting hide at the forest edge, a wayside marker by culture where its track
                leaves the main road, and tracks to near villages the roads do not join.

plan() runs once the heights are final (after the rivers and bridges) and returns the painter segments (footpaths, ford
beds) plus the plan; xml() places the props on the final ground at bake time as one group per CELL m square
(cwe_cs_<ix>_<iy>), which stream_settlements.py streams as units of their own (tile_c<ix>_<iy>). The runtime assets
(signposts, milestones) are rows for custom_assets_<world>.tsv (CustomAssets.cs). Scope: 'all' or settlement ids
(everything within RADIUS of each).
"""
import hashlib
import math

import numpy as np

RADIUS = 5000.0          # m round a scoped settlement
CELL = 512.0             # m, the streamed unit
FOREST_CELL = 60.0
# Battle-stamp pilots (native_ground.STAMP_EASE, BATTLE_STAMP_PILOT.md 1a): [(x, y, r)] settlement-local, set by the
# builder. Inside one the campaign map's forests are not painted, so their floor props (logs, stumps, rocks, brush) go too;
# the battle tiles bring the scenes' own props.
STAMP = []
STAMP_ALL = [False]   # --stamp-all-no-forests: the campaign forests are painted nowhere, so their floor props go everywhere
BANK_STEP = 12.0
BANK_CLUSTERS = [False]   # --bank-edge (D145): the banks' stones in irregular clusters at the waterline, not the 12 m reed / stone rhythm
BANK_CLUSTER_P = 0.22     # of the 12 m bank steps a side that take a cluster (2-5 stones): about one in 55 m, unevenly
BANK_STONES = ('stone_pile_d', 'stone_pile_e', 'stone_pile_a')
SITE_RING = dict(quarry=(250.0, 700.0), clay=(250.0, 700.0), mine=(300.0, 900.0), lumber=(250.0, 800.0), charcoal=(500.0, 1100.0),
                 hunters=(500.0, 1200.0), fish=(150.0, 700.0), salt=(250.0, 800.0), olive=(200.0, 600.0), vines=(150.0, 500.0),
                 fold=(250.0, 700.0), horses=(250.0, 700.0))
# Village type -> (site kind, WorkSites.cs kind or None). wilderness.WORK names the same sites by template.
PRODUCTION = dict(clay_mine=('clay', 'clay'), iron_mine=('mine', 'mine'), silver_mine=('mine', 'mine'), lumberjack=('lumber', 'lumber'),
                  trapper=('hunters', 'hunters'), fisherman=('fish', 'fish'), whaler=('fish', 'fish'), walrus_hunter=('fish', 'fish'),
                  salt_mine=('salt', 'salt'), olive_trees=('olive', 'olive'), vineyard=('vines', 'vines'), date_farm=('olive', 'olive'),
                  sheep_farm=('fold', 'fold'), cattle_farm=('fold', 'fold'), swine_farm=('fold', 'fold'), hog_farm=('fold', 'fold'),
                  europe_horse_ranch=('horses', 'horses'), battanian_horse_ranch=('horses', 'horses'), steppe_horse_ranch=('horses', 'horses'),
                  desert_horse_ranch=('horses', 'horses'))   # (site kind, WorkSites.cs kind: every kind has workers since 2026-10-24)
WILD_TEMPLATE = dict(quarry='clay', mine='mine', logging='lumber', hunters_camp='hunters', fish_huts='fish', salt_works='salt',
                     olive_press='olive', vineyard_huts='vines', fold='fold', horse_lines='horses', herders_camp='horses', date_grove='olive')
NORDIC = {'battania', 'sturgia', 'nord'}
ROAD_SITES = [False]     # --countryside-road-sites: a site within ROAD_NEAR m of a road wins over any farther one
QUARRIES = [False]       # --countryside-quarries: one for each town, within QUARRY_RING of it, at least QUARRY_GAP m apart
ROAD_NEAR = 150.0
QUARRY_RING = (500.0, 2500.0)
QUARRY_GAP = 1500.0

# Prop layouts: (prefab, dx, dy) in the site frame (+x = the site's facing). Native prefabs only (bake_entities.known_prefabs
# drops any the game lacks).
LAYOUTS = {
    'quarry': [('nord_rock_pile_06', 0, 0), ('nord_rock_pile_08', 7, 3), ('nord_rock_pile_03', -6, 5), ('nord_rock_pile_09', 3, -7),
               ('stone_pile_h', 4, 6), ('stone_pile_d', -3, -4), ('stone_pile_h', 9, -2), ('bd_pickaxe_a', 2, 2), ('bd_pickaxe_b', -2, 1),
               ('bd_cart_c', -9, -3), ('stone_pile_d', -10, 2)],
    'clay': [('stone_pile_e', 0, 0), ('stone_pile_d', 5, 3), ('bd_bucket_a', 2, -2), ('bd_bucket_b', -3, 2), ('clay_pot', -4, -3), ('clay_pot', -4.6, -2.4),
             ('bd_cart_c', -9, 1), ('wooden_platform_plank_a', 3, -6), ('bd_wood_heap_b', -8, -5), ('bd_sack_a', 6, -2), ('puddles_a', 2, 5)],
    'mine': [('nord_rock_pile_02', 0, 0), ('nord_rock_pile_04', 6, 4), ('nord_rock_pile_07', -6, 4), ('nord_rock_pile_01', 2, -6),
             ('wooden_platform_a', 3, 7), ('bd_pickaxe_a', 1, 2), ('bd_pickaxe_b', -3, 1), ('bd_cart_c', -9, -2), ('bd_barrel_a', -6, -4),
             ('bd_sack_heap_a', -7, -1), ('wood_storage_a', 8, -5), ('stone_pile_i', 10, 1)],
    'lumber': [('log_tree_high_group_a', 0, 0), ('log_tree_high_group_a', 6, 4), ('log_tree_high_a', -5, 3), ('log_tree_high_a', -3, -6),
               ('bd_log_and_axe', 2, -3), ('bd_log_and_axe', -7, -1), ('bd_wood_heap_b', 8, -4), ('bd_wood_heap_b', -9, 5),
               ('bd_wood_c', 3, 7), ('bd_wood_c', -1, 9), ('bd_cart_c', 11, 2)],
    'charcoal': [('burned_wood_a', 0, 0), ('burned_wood_b', 1.2, 0.8), ('burned_wood_c', -1.0, 1.1), ('burned_wood_d', 0.4, -1.3), ('burned_wood_e', -1.3, -0.6),
                 ('fire_stones_battania', 6, 2), ('bd_stacked_wood', -7, 3), ('bd_wood_heap_a', 7, -4), ('bd_wood_heap_c', -5, -5),
                 ('bd_log_and_axe', 4, 6), ('village_tent_c', -9, -1), ('bd_sack_b', -3, 5), ('bd_bucket_a', 3, -2),
                 ('burned_smoke_a', 0.2, 0.1), ('brushwood_c', 0.6, -0.4)],   # the kiln smoulders under its brushwood
    'hunters': [('tents_pict_a', 0, 0), ('tents_pict_b', 7, 3), ('fire_stones_battania', 3, -4), ('bd_roasting_spit_a', 3.2, -4.2),
                ('log_bench_pine_a', 1, -7), ('bd_sack_a', -3, 2), ('bd_wood_heap_a', -6, -2), ('bd_basket_a', 5, 1), ('bd_rope_a', -2, 5)],
    'fish': [('hut_b_fishing', 0, 0), ('hut_c_fishing', 12, 2), ('fishnet_a', 5, -5), ('fishnet_b', 8, -4), ('fish_smoker_a', -6, 1),
             ('bd_barrel_a', -4, -3), ('fish_basket', 3, -2), ('fishing_boat', 9, -11), ('bd_rope_b', 6, -7), ('crate_a', -3, 3)],
    'salt': [('stone_pile_h', 0, 0), ('stone_pile_h', 6, 2), ('merchandise_salt', 3, -3), ('merchandise_salt', 4, -3.6), ('bd_sack_heap_a', -4, -2),
             ('wooden_platform_a', -7, 3), ('bd_cart_c', 9, -3), ('bd_bucket_a', 1, 3), ('bd_sack_heap_b', 7, 5)],
    'olive': [('tree_olive_a', 0, 0), ('tree_olive_b', 8, 0), ('tree_olive_a', 16, 1), ('tree_olive_b', 0, 8), ('tree_olive_a', 8, 9), ('tree_olive_b', 16, 8),
              ('tree_olive_a', 1, 16), ('tree_olive_b', 9, 16), ('bd_stone_mill', 24, 4), ('olive_cart_a', 26, 10), ('bd_basket_heap_a', 22, 8), ('foods_basket_olive_a', 23, 5)],
    'vines': [('vineyard_a1', 0, 0), ('vineyard_a2', 6, 0), ('vineyard_a3', 12, 0), ('vineyard_end', 18, 0), ('vineyard_b1', 0, 5), ('vineyard_b2', 6, 5),
              ('vineyard_b3', 12, 5), ('vineyard_end', 18, 5), ('vineyard_a1', 0, 10), ('vineyard_a2', 6, 10), ('vineyard_a3', 12, 10), ('vineyard_end', 18, 10),
              ('hut_a', 24, 6), ('bd_basket_heap_a', 22, 2), ('kitchen_basket_grape', 21, 3), ('bd_cart_c', 26, 12)],
    'fold': [('bd_trough_a', 0, 0), ('bd_hay_cart_b', 7, 2), ('bd_wood_heap_a', -6, 3), ('bd_bucket_a', 1, 2), ('bd_sack_a', -2, -3),
             ('hut_d', -17, -6)],   # the shepherd's hut outside the fence ring (hut_d 5.0 x 4.4 m)
    'horses': [('bd_trough_a', 0, 0), ('bd_trough_a', 6, 0), ('bd_hay_cart_a', -6, 4), ('bd_hay_cart_b', 12, 3), ('wood_storage_a', -8, -4),
               ('bd_bucket_b', 3, 2), ('bd_sack_heap_a', 9, -3), ('hut_d', -20, 7)],
}
RING_FENCE = {'fold': 11.0, 'horses': 14.0}     # m radius of the fence ring round a fold or horse lines
FENCE = dict(battania=('fence_old_a5', 3.08), sturgia=('fence_old_a5', 3.08), vlandia=('fence_a', 5.47), nord=('fence_old_a4', 3.18),
             empire=('fence_empire_a', 5.77))   # piece, pitch (m): measured from runs in the native village scenes (2026-10-22)
FENCE_SHARE = 0.45       # of the track length at village fields that gets a fence (per 40 m run, hashed)
FENCE_REACH = 400.0      # m from a village's own ground
FENCE_OFF = 4.5          # m off the carriageway's centre
MILESTONE_GAP = 1480.0   # m (a Roman mile), Empire highways
SIGN_OFF = 4.0           # m off the road at a junction
CREST_PROM = 12.0        # m a road's crest must stand above its segment ends for a viewpoint
# A ford: river water on both sides of the road at one of these distances (m). The carve leaves the road's causeway dry over
# a 3x3 coarse-cell lock (about 19 m either side), so the water starts 20-30 m from the centre line; 48 m is still inside
# a 30 m half-band channel plus the lock, and a road running beside a river has water on one side only.
FORD_PROBES = (12.0, 24.0, 36.0, 48.0)

# Forest floor by species (the map's tree kinds) and by region: (prefab list, share of the cells).
LOGS = dict(conifer=['log_pine_a', 'log_pine_b', 'log_pine_c', 'log_pine_d', 'log_pine_e', 'log_pine_g', 'log_pine_h', 'log_tree_high_a', 'log_tree_high_b'],
            broadleaf=['log_beech_a', 'log_beech_b', 'log_beech_c', 'log_beech_d', 'log_tree_high_c', 'log_tree_high_d'])
STUMPS = dict(conifer=['forest_ruinous_pine_a', 'forest_ruinous_pine_b', 'forest_ruinous_pine_c', 'forest_ruinous_tree_a'],
              broadleaf=['forest_ruinous_tree_beech__cutted_a', 'forest_ruinous_tree_beech__cutted_b', 'forest_ruinous_tree_beech__broken_a',
                         'forest_ruinous_tree_beech__broken_c', 'forest_ruinous_tree_beech__broken_d'])
MOSSY = ['nord_mossy_forest_rock_a', 'nord_mossy_forest_rock_b', 'nord_mossy_forest_rock_c', 'nord_mossy_forest_rock_d', 'nord_mossy_forest_rock_e',
         'nord_mossy_forest_rock_f', 'nord_mossy_rock_a', 'nord_mossy_rock_b', 'rock_new_green_a', 'rock_new_green_b', 'rock_new_green_c']
PLAIN_ROCKS = ['terrain_rock_small_a', 'terrain_rock_small_b', 'terrain_rock_small_c', 'terrain_green_rock_a', 'terrain_green_rock_b', 'rock_new_a']
BRUSH = ['brushwood_a', 'brushwood_b', 'brushwood_c', 'brushwood_d', 'brushwood_e', 'brushwood_f']
FOREST_SHARES = dict(log=0.22, stump=0.10, rock=0.14, brush=0.08)   # of the forest cells, in this order of the cell's draw
STEP_STONES = dict(nordic=['nord_small_rock_01', 'nord_small_rock_02', 'nord_small_rock_03', 'nord_small_rock_04', 'nord_small_rock_05', 'nord_mossy_rock_c'],
                   other=['terrain_rock_small_a2', 'terrain_rock_small_b2', 'terrain_rock_small_c2', 'terrain_rock_small_d2', 'rock_new_b'])
BENCH = dict(battania='log_bench_pine_a', sturgia='log_bench_pine_b', nord='log_bench_pine_c', vlandia='vlandia_bench_a', empire='log_bench_beech_a',
             aserai='log_bench_default_a', khuzait='log_bench_default_b')
CAIRN = dict(battania='stone_pile_green_a', sturgia='stone_pile_green_b', nord='nord_rock_pile_03', vlandia='stone_pile_a', empire='stone_pile_b',
             aserai='stone_pile_desert_a', khuzait='stone_pile_c')
# Native kitbashes for wilderness sites the runtime assets leave out: (prefab, dx, dy, yaw_deg) in the site frame.
SCENERY = {
    ('ruin', 'battania'): [('ruinous_battania_castle_wall_a', 0, 0, 0), ('ruinous_battania_castle_wall_b', 9, 2, 95), ('ruinous_battania_castle_stone_heap_b', 4, -5, 30),
                           ('ruinous_battania_castle_stone_heap_b', -5, 6, 200), ('nord_mossy_forest_rock_c', 6, 7, 0), ('stone_pile_green_a', -7, -3, 0), ('bd_cartbroken_b', 12, -4, 160)],
    ('ruin', '*'): [('ruinous_battania_castle_wall_a', 0, 0, 0), ('ruinous_battania_castle_stone_heap_b', 5, -4, 30), ('stone_pile_c', -6, 4, 0), ('stone_pile_e', 7, 6, 0),
                    ('bd_cartbroken_a', 10, -3, 150)],
    ('shieling', 'battania'): [('tents_pict_c', 0, 0, 0), ('tents_pict_d', 8, 3, 40), ('fire_stones_battania', 4, -4, 0), ('bd_trough_a', -6, 2, 90), ('bd_wood_heap_a', -4, -5, 0)],
    ('shieling', 'sturgia'): [('hut_a', 0, 0, 0), ('hut_d', 10, 2, 30), ('bd_trough_a', 5, -5, 0), ('bd_wood_heap_b', -5, -4, 0)],
    ('shieling', 'nord'): [('hut_b', 0, 0, 0), ('bd_trough_a', 6, -4, 0), ('bd_wood_heap_d', -5, 3, 0), ('fish_smoker_a', 8, 3, 0)],
    ('shieling', 'vlandia'): [('bd_trough_a', 0, 0, 0), ('bd_hay_cart_a', 6, 3, 20), ('bd_wood_heap_a', -5, -3, 0)],
    ('shieling', 'empire'): [('bd_trough_a', 0, 0, 0), ('bd_hay_cart_b', 6, 3, 20), ('bd_wood_heap_a', -5, -3, 0)],
    ('hermitage', 'battania'): [('battania_stone_a', 0, 0, 0), ('battania_stone_b', 3, 2, 60), ('battania_stone_c', -2, 3, 120), ('battania_stone_a', -3, -2, 180),
                                ('battania_stone_b', 2, -3, 240), ('fire_stones_battania', 0.2, 0.3, 0), ('log_bench_pine_a', 5, -1, 90), ('bd_wood_heap_a', -6, 1, 0)],
}
SCENERY_FENCE_RING = {('shieling', 'battania'): 12.0, ('shieling', 'sturgia'): 13.0, ('shieling', 'nord'): 12.0, ('shieling', 'vlandia'): 11.0, ('shieling', 'empire'): 11.0}
SIGNPOST_ASSET, MILESTONE_ASSET = 'cwe_signpost', 'cwe_milestone_empire'

# Farmland round the villages (PLAN_LOOKS_FIDELITY_KCD2 section 4 items 4-6, for build 43; S5 2026-10-24). Native pieces;
# the runtime assets only where native has no piece (wayside markers of five cultures). Sizes from the engine's own
# boxes (native_boxes_cwe_world.tsv): stand_straw_a 8.5 x 9.4 x 8.2 m (a haystack on its stand), bd_straw_c 3.7 x 1.8,
# bd_plough_a 7.4 x 5.9, empire_statue_bust_place_a 1.4 x 2.3 x 3.4 (a Roman herm; empire_house_shrine_a is 15 m).
FARMLAND = True
ARABLE = {'wheat_farm', 'barley_farm', 'flax_plant', 'swine_farm', 'hog_farm', 'cattle_farm', 'europe_horse_ranch'}
TEMPERATE = {'empire', 'vlandia', 'battania', 'sturgia', 'nord'}
STRIP_LEN, STRIP_GAP, STRAW_STEP = 56.0, 11.0, 7.0     # m: a crop strip, the spacing of strips, of the stubble decals
# The crop calendar (Gameplay/World/CropCalendar.cs, PLAN_LOOKS_FIDELITY_KCD2 4.7): each crop strip carries native's
# wheat patches for every stage -- young (spring), growing (early summer), ripe (late summer) -- as one merged entity a
# stage a field, tagged cwe_crop_<stage>, and its stubble decals tagged cwe_crop_bare (autumn and winter); the runtime
# shows the season's. CROP_STEP m along a strip, CROP_ROWS across it.
CROP_CALENDAR = True
CROP_STAGES = (('spring', 'wheat_group_spring'), ('summer', 'wheat_group_summer'), ('ripe', 'wheat_group_fall'))
CROP_STEP, CROP_ROWS = 2.8, (-2.8, 0.0, 2.8)
ORCHARD_ROWS, ORCHARD_COLS, ORCHARD_STEP = 3, 5, 7.0
ORCHARD_TREES = ('flora_tree_forest_beech_young_c', 'flora_tree_forest_beech_young_e')
WAYSIDE = dict(empire=('native', 'empire_statue_bust_place_a'), aserai=('native', 'stone_pile_desert_a'),
               battania=('custom', 'cwe_standing_stone_battania'), sturgia=('custom', 'cwe_idol_sturgia'),
               nord=('custom', 'cwe_runestone_nord'), vlandia=('custom', 'cwe_wayside_cross_vlandia'),
               khuzait=('custom', 'cwe_ovoo_khuzait'))
TRACK_MAX = 2600.0       # m: villages this near with no road between them get a track
TRACK_DETOUR = 1.8       # a road route longer than this x the straight line counts as no road
WAYSIDE_OFF = 7.0        # m off the junction where a village's track leaves the main road
# Signposts are the runtime's (Gameplay/Roads/Signposts.cs, battle_settings roads_signposts: a post at every junction of
# three or more roads and every gate, readable, lettered from the road graph), found 2026-10-24 after this rule was
# written; the builder's copies would double them. Off here; the rule stays for a baked variant should the runtime's go.
SIGNPOSTS = False


def _h(*a):
    return int(hashlib.md5(repr(a).encode()).hexdigest()[:8], 16) / 0xFFFFFFFF


def _pick(lst, *a):
    return lst[int(_h(*a) * len(lst)) % len(lst)]


def _slope(H, sp):
    gy, gx = np.gradient(H, sp)
    return np.degrees(np.arctan(np.hypot(gx, gy)))


def _bilinear(H, sp, x, y):
    import ground_tri
    if ground_tri.ENGINE[0]:
        # (--coarse-engine-tris: the engine's two triangles a square)
        return float(ground_tri.at(H, sp, x, y))
    # (scalar arithmetic as before, byte for byte: a float32 H keeps float32 products here)
    j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
    j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
    return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)


class _Roads:
    """Distance queries against the road polylines on a coarse hash (cells of 64 m)."""

    def __init__(self, segments):
        self.cell = 64.0
        self.hash = {}
        self.segs = segments
        for k, s in enumerate(segments):
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 2:
                continue
            for i in range(len(p) - 1):
                for c in {(int(p[i, 0] // self.cell), int(p[i, 1] // self.cell)), (int(p[i + 1, 0] // self.cell), int(p[i + 1, 1] // self.cell))}:
                    self.hash.setdefault(c, []).append((k, i))

    def dist(self, x, y, reach=48.0, wide=False):
        """wide: look as far as reach; otherwise only the 3 x 3 cells round the point (as far as 64-128 m)."""
        best = reach
        cx, cy = int(x // self.cell), int(y // self.cell)
        k = int(math.ceil(reach / self.cell)) if wide else 1
        for dx in range(-k, k + 1):
            for dy in range(-k, k + 1):
                for k, i in self.hash.get((cx + dx, cy + dy), ()):
                    p = self.segs[k]['pts']
                    a, b = p[i], p[i + 1]
                    ab = b - a
                    L2 = float(ab[0] ** 2 + ab[1] ** 2) or 1e-9
                    t = min(1.0, max(0.0, ((x - a[0]) * ab[0] + (y - a[1]) * ab[1]) / L2))
                    d = math.hypot(x - a[0] - t * ab[0], y - a[1] - t * ab[1])
                    if d < best:
                        best = d
        return best


def _polyline_len(p):
    return float(np.hypot(*np.diff(np.asarray(p, np.float64), axis=0).T).sum()) if len(p) > 1 else 0.0


class _At:
    """A settlement seen in scene coordinates (its world position less the scene origin)."""

    def __init__(self, t, cx0, cy0):
        self.t, self.id, self.kind = t, t.id, t.kind
        self.world = (float(t.world[0]) - cx0, float(t.world[1]) - cy0)
        g = getattr(t, 'gate_world', None) or (float(t.world[0]), float(t.world[1]))
        self.gate_world = (float(g[0]) - cx0, float(g[1]) - cy0)
        # A city's districts (city_build.py) are its own ground here: no fields, work sites or paths inside them.
        self.outer = max(float(getattr(t, 'outer', t.radius)), float(getattr(t, 'city_radius', 0.0) or 0.0))
        self.radius = float(t.radius)


def plan(towns, scope, H, sp, sea, tree_cov=None, rivers=(), segments=(), nodes=None, camp=None, bridge_decks=(), wild_sites=(),
         water=None, known=None, cx0=0.0, cy0=0.0, log=print):
    """The countryside plan, in scene coordinates (world less the origin cx0, cy0; the whole-map world has them equal).
    towns: settlements.Settlement list; scope: 'all' or ids; tree_cov(X, Y) -> {kind: 0..1} in world coordinates;
    rivers: river_data lines (world; shifted here); segments: roads.build's segments (pts scene, tier, culture, flags, a, b); nodes: roads'
    {cell: kind}; camp: wilderness.campaign_data; bridge_decks: [(a, b, deck)] of bridged crossings (scene); wild_sites:
    wilderness_sites rows (dicts, world); water(x, y) -> river water level or nan (scene).
    Returns (painter segments, plan dict) or ([], None) out of scope."""
    camp = camp or {}
    if not towns:
        return [], None
    towns = [_At(t, cx0, cy0) for t in towns]
    wild_sites = [dict(w, x=w['x'] - cx0, y=w['y'] - cy0) for w in wild_sites]
    # river_data lines are in world metres (rivers.carve and planes take the origin themselves); the roads' segments are scene.
    rivers = [dict(r, pts=np.asarray(r['pts'], np.float64) - np.array([cx0, cy0])) for r in rivers if len(r.get('pts', ())) >= 2]
    if tree_cov is not None:
        tree_cov_w = tree_cov
        tree_cov = lambda X, Y: tree_cov_w(np.asarray(X, np.float64) + cx0, np.asarray(Y, np.float64) + cy0)   # noqa: E731
    centres = [t for t in towns if scope == 'all' or t.id in (scope if not isinstance(scope, str) else [scope])]
    if not centres:
        log(f'countryside: no settlement matches scope {scope}')
        return [], None
    cxy = np.array([[t.world[0], t.world[1]] for t in centres])
    all_ = scope == 'all'

    def in_scope(x, y):
        return all_ or bool((np.hypot(cxy[:, 0] - x, cxy[:, 1] - y) < RADIUS).any())
    slope = _slope(H, sp)
    feet = [(t.world[0], t.world[1], t.outer + 60.0) for t in towns]
    roads = _Roads(list(segments))
    P = dict(sites=[], paths=[], fords=[], signposts=[], milestones=[], fences=[], viewpoints=[], scenery=[], feet=feet, tree_cov=tree_cov,
             rivers=rivers, in_scope=in_scope, roads=roads, camp=camp, towns=towns, segments=list(segments), water=water, counts={},
             origin=(cx0, cy0))

    def free(x, y, margin=0.0):
        i, j = int(round(y / sp)), int(round(x / sp))
        if not (0 <= i < H.shape[0] and 0 <= j < H.shape[1]) or H[i, j] < sea + 1.0:
            return False
        return all(math.hypot(x - fx, y - fy) > r + margin for fx, fy, r in feet)

    def sl(x, y):
        return float(slope[min(max(int(round(y / sp)), 0), H.shape[0] - 1), min(max(int(round(x / sp)), 0), H.shape[1] - 1)])

    def wet_near(x, y, r):
        """Water (sea or a river) within r m: the lowest ground round the point lies under the sea or a river level."""
        for a in np.linspace(0, 2 * math.pi, 8, endpoint=False):
            px, py = x + r * math.cos(a), y + r * math.sin(a)
            i, j = int(round(py / sp)), int(round(px / sp))
            if 0 <= i < H.shape[0] and 0 <= j < H.shape[1]:
                if H[i, j] < sea + 0.5:
                    return True
                if water is not None:
                    w = water(px, py)
                    if w == w and H[i, j] < w + 0.5:
                        return True
        return False

    def cover(x, y):
        if tree_cov is None:
            return 0.0, 'conifer'
        tc = tree_cov(np.array([x]), np.array([y]))
        c, b = float(tc.get('conifer', [0])[0]), float(tc.get('broadleaf', [0])[0]) + float(tc.get('acacia', [0])[0])
        return c + b, 'conifer' if c >= b else 'broadleaf'

    # The ground rule of each site kind: a score (higher better) or None.
    def score(kind, x, y):
        s = sl(x, y)
        if kind in ('quarry',):
            return s if 18.0 <= s <= 35.0 else None
        if kind == 'mine':
            return s if 22.0 <= s <= 40.0 else None
        if kind == 'clay':
            return (3.0 - s) + (4.0 if wet_near(x, y, 60.0) else 0.0) if s < 6.0 else None
        if kind in ('lumber', 'charcoal', 'hunters'):
            if s > 14.0:
                return None
            c, _ = cover(x, y)
            return c if c > (0.3 if kind == 'lumber' else 0.45) else None
        if kind == 'fish':
            return (8.0 - s) if s < 8.0 and wet_near(x, y, 30.0) and not wet_near(x, y, 4.0) else None
        if kind == 'salt':
            return (6.0 - s) + (3.0 if wet_near(x, y, 120.0) else 0.0) if s < 6.0 else None
        if kind in ('olive', 'vines'):
            return (12.0 - s) + (2.0 if 3.0 < s < 10.0 else 0.0) if s < 12.0 else None
        if kind in ('fold', 'horses'):
            c, _ = cover(x, y)
            return (8.0 - s) - 3.0 * c if s < 8.0 else None
        return None

    def ring(t, lo, hi, kind):
        best = near = None
        for r in np.arange(lo, hi + 1, 25.0):
            for a in np.linspace(0, 2 * math.pi, max(8, int(2 * math.pi * r / 25.0)), endpoint=False):
                x, y = t.world[0] + r * math.cos(a), t.world[1] + r * math.sin(a)
                if not free(x, y) or roads.dist(x, y, 20.0) < 18.0:
                    continue
                v = score(kind, x, y)
                if v is not None:
                    v -= 0.002 * r   # nearer is a little better
                    if best is None or v > best[0]:
                        best = (v, x, y)
                    if ROAD_SITES[0] and (near is None or v > near[0]) and roads.dist(x, y, ROAD_NEAR + 1.0, True) <= ROAD_NEAR:
                        near = (v, x, y)
        return near or best

    # 1. Work sites from production (plus the wilderness.py row where it passes the rule).
    wild_by_owner = {}
    for w in wild_sites:
        if w.get('kind') == 'working_site':
            wild_by_owner[w.get('owner')] = w
    villages = [t for t in towns if t.kind == 'village' and in_scope(t.world[0], t.world[1])]
    for v in villages:
        c = camp.get(v.id, {})
        vt = c.get('vtype') or ''
        if vt not in PRODUCTION:
            continue
        kind, wkind = PRODUCTION[vt]
        kinds = [kind] + (['charcoal'] if kind == 'lumber' else [])
        for kk in kinds:
            pos = None
            w = wild_by_owner.get(v.id)
            if w is not None and kk == kind and WILD_TEMPLATE.get(w.get('template')) == kk and (not ROAD_SITES[0] or roads.dist(w['x'], w['y'], ROAD_NEAR + 1.0, True) <= ROAD_NEAR) and score(kk, w['x'], w['y']) is not None and free(w['x'], w['y']):
                pos = (w['x'], w['y'])
            if pos is None:
                b = ring(v, *SITE_RING[kk], kk)
                if b:
                    pos = (b[1], b[2])
            if pos is None:
                P['counts'][f'{kk} unplaced'] = P['counts'].get(f'{kk} unplaced', 0) + 1
                continue
            x, y = pos
            # Facing: a quarry or mine faces downhill (its face is the uphill side), the rest face the village.
            if kk in ('quarry', 'mine'):
                i, j = int(round(y / sp)), int(round(x / sp))
                gy, gx = np.gradient(H[max(0, i - 2):i + 3, max(0, j - 2):j + 3].astype(np.float64), sp)
                dx, dy = -float(gx[gx.shape[0] // 2, gx.shape[1] // 2]), -float(gy[gy.shape[0] // 2, gy.shape[1] // 2])
            else:
                dx, dy = v.gate_world[0] - x, v.gate_world[1] - y
            L = math.hypot(dx, dy) or 1.0
            site = dict(kind=kk, wkind=wkind if kk == kind else 'charcoal', village=v, x=x, y=y, ux=dx / L, uy=dy / L, culture=c.get('culture') or 'empire',
                        species=cover(x, y)[1])
            P['sites'].append(site)
            # The footpath: village gate -> site, a wandering tier-3 track for the painter (and the decals' ruts).
            gx_, gy_ = v.gate_world
            n = max(2, int(math.hypot(x - gx_, y - gy_) / 8.0))
            pts = []
            for k in range(n + 1):
                s_ = k / n
                wob = (_h(v.id, kk, k) - 0.5) * 6.0 * math.sin(math.pi * s_)
                ddx, ddy = x - gx_, y - gy_
                L2 = math.hypot(ddx, ddy) or 1.0
                pts.append((gx_ + ddx * s_ - ddy / L2 * wob, gy_ + ddy * s_ + ddx / L2 * wob))
            P['paths'].append(dict(id=f'cs_{v.id}_{kk}', tier=3, flags=['footpath'], pts=np.array(pts), links=[], culture=site['culture'], surface='road',
                                   a=(gx_, gy_), b=(x, y)))
    if QUARRIES[0]:
        # Stone for each town: no village type produces it, so the nearest village works the town's quarry. Its footpath leaves the village's gate.
        rings = dict(ROAD_SITES=ROAD_SITES[0])
        ROAD_SITES[0] = True
        made = []
        for t in towns:
            if t.kind != 'town' or not in_scope(t.world[0], t.world[1]) or not villages:
                continue
            b = ring(t, QUARRY_RING[0], QUARRY_RING[1], 'quarry')
            if not b or any(math.hypot(b[1] - x_, b[2] - y_) < QUARRY_GAP for x_, y_ in made):
                continue
            x, y = b[1], b[2]
            made.append((x, y))
            v = min(villages, key=lambda u: math.hypot(u.world[0] - x, u.world[1] - y))
            i, j = int(round(y / sp)), int(round(x / sp))
            gy, gx = np.gradient(H[max(0, i - 2):i + 3, max(0, j - 2):j + 3].astype(np.float64), sp)
            dx, dy = -float(gx[gx.shape[0] // 2, gx.shape[1] // 2]), -float(gy[gy.shape[0] // 2, gy.shape[1] // 2])
            L = math.hypot(dx, dy) or 1.0
            P['sites'].append(dict(kind='quarry', wkind='quarry', village=v, x=x, y=y, ux=dx / L, uy=dy / L, culture=camp.get(v.id, {}).get('culture') or 'empire', species=cover(x, y)[1]))
            gx_, gy_ = v.gate_world
            n = max(2, int(math.hypot(x - gx_, y - gy_) / 8.0))
            P['paths'].append(dict(id=f'cs_{t.id}_quarry', tier=3, flags=['footpath'], pts=np.array([(gx_ + (x - gx_) * k / n, gy_ + (y - gy_) * k / n) for k in range(n + 1)]), links=[],
                                   culture=camp.get(v.id, {}).get('culture') or 'empire', surface='road', a=(gx_, gy_), b=(x, y)))
        ROAD_SITES[0] = rings['ROAD_SITES']
        log(f'countryside: {len(made)} quarries for {sum(1 for t in towns if t.kind == "town")} towns')
    if P['sites']:
        dr_ = np.array([roads.dist(s_['x'], s_['y'], 1500.0, True) for s_ in P['sites']])
        log(f'countryside: work sites to the nearest road: median {np.median(dr_):.0f} m, within {ROAD_NEAR:.0f} m {100 * (dr_ <= ROAD_NEAR).mean():.0f} %, within 300 m {100 * (dr_ <= 300.0).mean():.0f} %')
    # 2. Fords: where a T2/T3 road crosses river water with no bridge there. Found from the water itself (water(x, y) and
    #    the ground: wet at one of FORD_PROBES m on both sides of the road, the causeway itself left dry by the carve's lock),
    #    since the river centre lines thin into pieces round a crossing (the mini world's ended 43 m from the loop's).
    decks = [((a[0] + b[0]) / 2, (a[1] + b[1]) / 2) for a, b, _ in bridge_decks]

    def wet(x, y):
        if water is None:
            return False
        wl = water(x, y)
        return wl == wl and _bilinear(H, sp, x, y) < wl - 0.05
    for s in segments:
        if s['tier'] < 2 or water is None:
            continue
        p = np.asarray(s['pts'], np.float64)
        if len(p) < 3 or not in_scope(float(p[len(p) // 2, 0]), float(p[len(p) // 2, 1])):
            continue
        hits = []
        for k in range(1, len(p) - 1):
            u = p[k + 1] - p[k - 1]
            L = float(np.hypot(*u)) or 1.0
            nx, ny = -u[1] / L, u[0] / L
            if all(any(wet(p[k, 0] + sg * nx * d, p[k, 1] + sg * ny * d) for d in FORD_PROBES) for sg in (-1, 1)):
                hits.append(k)
        if not hits:
            continue
        # Consecutive hits are one crossing.
        groups, cur = [], [hits[0]]
        for k in hits[1:]:
            if k - cur[-1] <= 3:
                cur.append(k)
            else:
                groups.append(cur); cur = [k]
        groups.append(cur)
        for g in groups:
            k = g[len(g) // 2]
            x, y = float(p[k, 0]), float(p[k, 1])
            if any(math.hypot(x - bx, y - by) < 60.0 for bx, by in decks) or any(math.hypot(x - f['x'], y - f['y']) < 80.0 for f in P['fords']):
                continue
            u = p[min(len(p) - 1, g[-1] + 1)] - p[max(0, g[0] - 1)]
            Lu = float(np.hypot(*u)) or 1.0
            half = max(4.0, min(40.0, (g[-1] - g[0] + 1) * 4.0 / 2 + 2.0))
            P['fords'].append(dict(x=x, y=y, ux=float(u[0] / Lu), uy=float(u[1] / Lu), half=float(half), tier=s['tier'], culture=s.get('culture', ''), river=None))
            ext = half + 6.0
            P['paths'].append(dict(id=f'cs_ford_{len(P["fords"])}', tier=3, flags=['ford'], surface='pebbles', culture=s.get('culture', ''), links=[],
                                   pts=np.array([(x - u[0] / Lu * ext, y - u[1] / Lu * ext), (x, y), (x + u[0] / Lu * ext, y + u[1] / Lu * ext)]), a=(x, y), b=(x, y)))
    if P['fords']:
        log('countryside fords (world): ' + ', '.join(f"({f['x'] + cx0:.0f},{f['y'] + cy0:.0f}) T{f['tier']} {2 * f['half']:.0f} m" for f in P['fords'][:12]))
    # 3. Signposts at junctions (3+ roads, one at least T3), milestones on T1, fences at village fields, viewpoints.
    if nodes:
        ends = {}
        for s in segments:
            for key, first, nxt in ((tuple(s['a']), 0, 1), (tuple(s['b']), -1, -2)):
                ends.setdefault(key, []).append((s, first, nxt))
        names = {t.id: getattr(t.t, 'name', t.id) for t in towns}
        gate_of = {}
        for cell, kind in nodes.items():
            if isinstance(kind, str) and kind.startswith('gate:'):
                gate_of[tuple(cell)] = kind[5:]
        adj = {}
        for s in segments:
            L = _polyline_len(s['pts'])
            adj.setdefault(tuple(s['a']), []).append((tuple(s['b']), L, s))
            adj.setdefault(tuple(s['b']), []).append((tuple(s['a']), L, s))

        def destination(start, via):
            """The nearest settlement gate reached from junction start along segment via (Dijkstra; the junction itself barred)."""
            import heapq
            other = tuple(via['b']) if tuple(via['a']) == start else tuple(via['a'])
            L0 = _polyline_len(via['pts'])
            dist = {other: L0, start: 0.0}
            pq = [(L0, other)]
            while pq:
                d, u = heapq.heappop(pq)
                if u in gate_of:
                    return gate_of[u], d
                if d > dist.get(u, 1e18) or d > 30000.0:
                    continue
                for v, L, s in adj.get(u, []):
                    if v == start:
                        continue
                    nd = d + L
                    if nd < dist.get(v, 1e18):
                        dist[v] = nd
                        heapq.heappush(pq, (nd, v))
            return None, None
        for cell, branches in (ends.items() if SIGNPOSTS else ()):
            if len(branches) < 3 or not isinstance(nodes.get(cell), str) or not nodes.get(cell).startswith('junction'):
                continue
            x, y = float(branches[0][0]['pts'][branches[0][1]][0]), float(branches[0][0]['pts'][branches[0][1]][1])
            if not in_scope(x, y) or not free(x, y, -40.0):
                continue
            dirs, boards = [], []
            for s, first, nxt in branches:
                p = np.asarray(s['pts'], np.float64)
                q = p[min(len(p) - 1, 7) if first == 0 else max(0, len(p) - 8)]
                ang = math.atan2(q[1] - y, q[0] - x)
                dirs.append(ang)
                dest, dist = destination(cell, s)
                if dest:
                    boards.append((names.get(dest, dest), dest, dist, ang))
            if not boards:
                continue
            # The post in the widest gap between the roads, SIGN_OFF m from the junction.
            da = sorted(a % (2 * math.pi) for a in dirs)
            gaps = [((da[(i + 1) % len(da)] - da[i]) % (2 * math.pi) or 2 * math.pi, da[i]) for i in range(len(da))]
            g, a0 = max(gaps)
            mid = a0 + g / 2
            px, py = x + SIGN_OFF * math.cos(mid), y + SIGN_OFF * math.sin(mid)
            boards.sort(key=lambda b: -b[2])
            P['signposts'].append(dict(x=px, y=py, yaw=mid, boards=boards[:3], culture=branches[0][0].get('culture', '')))
        # Milestones: along each T1 segment, every MILESTONE_GAP m from its first point (hashed phase), alternating sides.
        for s in segments:
            if s['tier'] != 1:
                continue
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 2:
                continue
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
            d = _h('mile', s['id']) * MILESTONE_GAP
            k = 0
            while d < cum[-1]:
                i = int(np.searchsorted(cum, d))
                i = min(max(i, 1), len(p) - 1)
                u = p[i] - p[i - 1]
                L = float(np.hypot(*u)) or 1.0
                n = np.array([-u[1], u[0]]) / L
                side = 1 if (k % 2 == 0) else -1
                x, y = float(p[i, 0] + side * n[0] * 5.5), float(p[i, 1] + side * n[1] * 5.5)
                if in_scope(x, y) and free(x, y, -20.0) and sl(x, y) < 15.0:
                    P['milestones'].append(dict(x=x, y=y, yaw=math.atan2(u[1], u[0]) + (math.pi / 2 if side > 0 else -math.pi / 2)))
                d += MILESTONE_GAP
                k += 1
        # Fences: beside T3 tracks within FENCE_REACH of a village, both sides, FENCE_SHARE of 40 m runs.
        vill = [(t.world[0], t.world[1], t.outer, t.id, camp.get(t.id, {}).get('culture') or '') for t in towns if t.kind == 'village']
        for s in segments:
            if s['tier'] != 3 or 'footpath' in s.get('flags', ()) or 'ford' in s.get('flags', ()):
                continue
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 3:
                continue
            cum = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(p, axis=0).T))])
            for side in (-1, 1):
                run = 0
                d = 0.0
                while d < cum[-1]:
                    i = min(max(int(np.searchsorted(cum, d)), 1), len(p) - 1)
                    x, y = float(np.interp(d, cum, p[:, 0])), float(np.interp(d, cum, p[:, 1]))
                    near = next(((vx, vy, r, vid, cu) for vx, vy, r, vid, cu in vill if math.hypot(x - vx, y - vy) < r + FENCE_REACH), None)
                    if near is None or math.hypot(x - near[0], y - near[1]) < near[2] + 20.0 or not in_scope(x, y):
                        d += 40.0; run += 1
                        continue
                    piece = FENCE.get(near[4])
                    if piece is None or _h('fence', s['id'], side, run) > FENCE_SHARE:
                        d += 40.0; run += 1
                        continue
                    pf, pitch = piece
                    e = d
                    while e < min(d + 40.0, cum[-1]) :
                        i = min(max(int(np.searchsorted(cum, e)), 1), len(p) - 1)
                        u = p[i] - p[i - 1]
                        L = float(np.hypot(*u)) or 1.0
                        n = np.array([-u[1], u[0]]) / L
                        fx = float(np.interp(e, cum, p[:, 0]) + side * n[0] * FENCE_OFF)
                        fy = float(np.interp(e, cum, p[:, 1]) + side * n[1] * FENCE_OFF)
                        if sl(fx, fy) < 16.0 and roads.dist(fx, fy, FENCE_OFF + 1.0) > FENCE_OFF - 1.5:
                            P['fences'].append((pf, fx, fy, math.atan2(u[1], u[0])))
                        e += pitch
                    d += 40.0; run += 1
        # Viewpoints: the crest of a segment that stands CREST_PROM m above both its ends, on gentle ground.
        for s in segments:
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 12 or 'footpath' in s.get('flags', ()):
                continue
            hs = np.array([_bilinear(H, sp, x, y) for x, y in p[::3]])
            k = int(hs.argmax())
            if hs[k] - max(hs[0], hs[-1]) < CREST_PROM or k in (0, len(hs) - 1):
                continue
            x, y = float(p[k * 3, 0]), float(p[k * 3, 1])
            if not in_scope(x, y) or not free(x, y, -20.0) or sl(x, y) > 10.0:
                continue
            # The bench 6 m off the road on the side that falls away more (the view), facing it.
            u = p[min(len(p) - 1, k * 3 + 1)] - p[max(0, k * 3 - 1)]
            L = float(np.hypot(*u)) or 1.0
            n = np.array([-u[1], u[0]]) / L
            drop = [_bilinear(H, sp, x + sg * n[0] * 40.0, y + sg * n[1] * 40.0) for sg in (-1, 1)]
            side = -1 if drop[0] < drop[1] else 1
            P['viewpoints'].append(dict(x=x + side * n[0] * 6.0, y=y + side * n[1] * 6.0, yaw=math.atan2(side * n[1], side * n[0]), culture=s.get('culture', '')))
    # 4. Scenery kitbashes at the wilderness sites without a runtime asset.
    for w in wild_sites:
        key = (w.get('kind'), w.get('culture'))
        pieces = SCENERY.get(key) or SCENERY.get((w.get('kind'), '*'))
        if not pieces or not in_scope(w['x'], w['y']):
            continue
        P['scenery'].append(dict(kind=w['kind'], culture=w.get('culture'), x=w['x'], y=w['y'], yaw=math.radians(w.get('heading', 0.0)), pieces=pieces,
                                 ring=SCENERY_FENCE_RING.get(key)))
    # 5. Farmland round the villages: crop strips with haystacks and a plough, an orchard, an apiary, a hunting hide at
    #    the forest edge, a wayside marker where the village's track leaves the main road, tracks to near villages.
    P['farm'] = []
    if FARMLAND:
        placed = [(st['x'], st['y'], 30.0) for st in P['sites']]

        def clear_spot(x, y, r):
            return (free(x, y, r) and roads.dist(x, y, r + 16.0) > r + 12.0 and not wet_near(x, y, r * 0.5 + 4.0)
                    and all(math.hypot(x - a, y - b) > r + c for a, b, c in placed))

        def find(v, lo, hi, r, ok, tag):
            for k in range(48):
                a = _h(tag, v.id, k) * 2 * math.pi
                d = lo + (hi - lo) * _h(tag, 'd', v.id, k)
                x, y = v.world[0] + d * math.cos(a), v.world[1] + d * math.sin(a)
                if clear_spot(x, y, r) and ok(x, y):
                    placed.append((x, y, r))
                    return x, y, a
            return None
        for v in villages:
            c = camp.get(v.id, {})
            vt, cu = c.get('vtype') or '', c.get('culture') or 'empire'
            o = v.outer
            n_strips = 3 if vt in ARABLE else (1 if cu in TEMPERATE else 0)
            if n_strips:
                f = find(v, o + 60.0, o + 380.0, 34.0, lambda x, y: sl(x, y) < 6.0 and cover(x, y)[0] < 0.3, 'crop')
                if f:
                    P['farm'].append(dict(kind='crops', x=f[0], y=f[1], yaw=f[2] + math.pi / 2, n=n_strips, culture=cu, village=v.id))
            if cu in TEMPERATE and vt not in ('olive_trees', 'date_farm', 'vineyard'):
                f = find(v, o + 40.0, o + 260.0, 22.0, lambda x, y: sl(x, y) < 10.0 and cover(x, y)[0] < 0.4, 'orch')
                if f:
                    P['farm'].append(dict(kind='orchard', x=f[0], y=f[1], yaw=f[2], culture=cu, village=v.id))
            if cu in TEMPERATE or cu == 'aserai':
                f = find(v, o + 30.0, o + 200.0, 6.0, lambda x, y: sl(x, y) < 10.0, 'hive')
                if f:
                    P['farm'].append(dict(kind='apiary', x=f[0], y=f[1], yaw=f[2], culture=cu, village=v.id))
            f = find(v, o + 300.0, o + 1200.0, 6.0, lambda x, y: 0.35 <= cover(x, y)[0] <= 0.6 and sl(x, y) < 14.0, 'hide')
            if f:
                # The hide looks out of the wood: towards the lowest tree cover round it.
                best = min((cover(f[0] + 25.0 * math.cos(b), f[1] + 25.0 * math.sin(b))[0], b) for b in np.linspace(0, 2 * math.pi, 8, endpoint=False))
                P['farm'].append(dict(kind='hide', x=f[0], y=f[1], yaw=float(best[1]), culture=cu, village=v.id))
        # Wayside markers: at the junction where a village's track leaves the road network.
        gate_cell, junction = {}, {}
        for cell, kind in (nodes or {}).items():
            if isinstance(kind, str) and kind.startswith('gate:'):
                gate_cell[kind[5:]] = tuple(cell)
            elif isinstance(kind, str) and kind.startswith('junction'):
                junction[tuple(cell)] = True
        vid = {t.id: t for t in villages}
        for s_ in segments:
            if s_['tier'] != 3:
                continue
            for end, other, pts in ((tuple(s_['a']), tuple(s_['b']), s_['pts']), (tuple(s_['b']), tuple(s_['a']), s_['pts'][::-1])):
                kind = (nodes or {}).get(end)
                if not (isinstance(kind, str) and kind.startswith('gate:') and kind[5:] in vid and other in junction):
                    continue
                v = vid[kind[5:]]
                p_ = np.asarray(pts, np.float64)      # from the gate to the junction
                if len(p_) < 3:
                    continue
                jx, jy = p_[-1]
                u = p_[-1] - p_[-3]
                L = float(np.hypot(*u)) or 1.0
                nx_, ny_ = -u[1] / L, u[0] / L
                for side in (1, -1):
                    x, y = jx - u[0] / L * 6.0 + side * nx_ * WAYSIDE_OFF, jy - u[1] / L * 6.0 + side * ny_ * WAYSIDE_OFF
                    if free(x, y, -40.0) and sl(x, y) < 15.0 and roads.dist(x, y, 10.0) > 4.0 and not wet_near(x, y, 3.0):
                        cu = camp.get(v.id, {}).get('culture') or 'empire'
                        w = WAYSIDE.get(cu)
                        if w:
                            P['farm'].append(dict(kind='wayside', x=float(x), y=float(y), yaw=math.atan2(-side * ny_, -side * nx_), culture=cu,
                                                  village=v.id, piece=w))
                        break
        # Tracks between near villages with no road between them (the road graph's route over TRACK_DETOUR x the line).
        import heapq
        adj = {}
        for s_ in segments:
            L_ = _polyline_len(s_['pts'])
            adj.setdefault(tuple(s_['a']), []).append((tuple(s_['b']), L_))
            adj.setdefault(tuple(s_['b']), []).append((tuple(s_['a']), L_))

        def road_dist(c0, c1, cap):
            dist, pq = {c0: 0.0}, [(0.0, c0)]
            while pq:
                d, u_ = heapq.heappop(pq)
                if u_ == c1:
                    return d
                if d > cap or d > dist.get(u_, 1e18):
                    continue
                for w_, L_ in adj.get(u_, ()):
                    if d + L_ < dist.get(w_, 1e18):
                        dist[w_] = d + L_
                        heapq.heappush(pq, (d + L_, w_))
            return None
        done = set()
        for v in villages:
            near = sorted(((math.hypot(w.world[0] - v.world[0], w.world[1] - v.world[1]), w.id, w) for w in villages if w is not v))[:2]
            for dvw, _, w in near:
                key = tuple(sorted((v.id, w.id)))
                if dvw > TRACK_MAX or key in done:
                    continue
                done.add(key)
                g0, g1 = gate_cell.get(v.id), gate_cell.get(w.id)
                rd_ = road_dist(g0, g1, dvw * TRACK_DETOUR) if g0 and g1 else None
                if rd_ is not None and rd_ <= dvw * TRACK_DETOUR:
                    continue
                (ax, ay), (bx, by) = v.gate_world, w.gate_world
                dx, dy = bx - ax, by - ay
                L_ = math.hypot(dx, dy) or 1.0
                n = max(2, int(L_ / 8.0))
                pts, ok_ = [], True
                for k in range(n + 1):
                    t = k / n
                    wob = (_h('trk', key, k // 6) - 0.5) * 14.0 * math.sin(math.pi * t)
                    x, y = ax + dx * t - dy / L_ * wob, ay + dy * t + dx / L_ * wob
                    # Off every other settlement's ground (the two villages' own are where the track starts and ends).
                    others = all(math.hypot(x - fx, y - fy) > r for (fx, fy, r), t_ in zip(feet, towns) if t_.id not in key)
                    if 30.0 < t * L_ < L_ - 30.0 and (sl(x, y) > 18.0 or wet_near(x, y, 2.0) or not others):
                        ok_ = False
                        break
                    pts.append((x, y))
                if ok_:
                    P['paths'].append(dict(id=f'cs_track_{key[0]}_{key[1]}', tier=3, flags=['track'], pts=np.array(pts), links=[],
                                           culture=camp.get(v.id, {}).get('culture') or '', surface='road', a=(ax, ay), b=(bx, by)))
                    P['farm'].append(dict(kind='track', village=v.id, other=w.id, km=round(dvw / 1000.0, 2)))
        kinds = {}
        for f_ in P['farm']:
            kinds[f_['kind']] = kinds.get(f_['kind'], 0) + 1
        log('countryside farmland: ' + ', '.join(f'{k} {n}' for k, n in sorted(kinds.items())))
    log(f'countryside: {len(P["sites"])} work sites ({", ".join(sorted({s["kind"] for s in P["sites"]}))}), {len(P["paths"])} painter segments '
        f'({len(P["fords"])} fords), {len(P["signposts"])} signposts, {len(P["milestones"])} milestones, {len(P["fences"])} fence pieces, '
        f'{len(P["viewpoints"])} viewpoints, {len(P["scenery"])} scenery sites' + (f'; {P["counts"]}' if P['counts'] else ''))
    return P['paths'], P


def worksite_rows(P, ground):
    """native_worksites_<world>.tsv rows (WorkSites.cs: kind x y z facing_deg village_id radius): the working ring 16 m in
    front of the props -- downhill of a quarry's rocks, towards the village of a camp -- facing the props."""
    rows = []
    for s in P['sites'] if P else []:
        if not s['wkind']:
            continue
        wx, wy = s['x'] + s['ux'] * 16.0, s['y'] + s['uy'] * 16.0
        fx, fy = s['x'] - wx, s['y'] - wy
        facing = math.degrees(math.atan2(-fx, fy)) % 360.0
        rows.append(f"{s['wkind']}\t{wx:.1f}\t{wy:.1f}\t{ground(wx, wy):.2f}\t{facing:.0f}\t{s['village'].id}\t7")
    return rows


def signpost_rows(P):
    """native_signposts_<world>.tsv: x y yaw_deg | board k: settlement id, name, distance m, heading deg (0 = +x, anticlockwise)."""
    rows = []
    for s in P['signposts'] if P else []:
        rows.append('\t'.join([f"{s['x']:.1f}", f"{s['y']:.1f}", f"{math.degrees(s['yaw']):.0f}"] +
                              [f"{sid}|{name}|{dist:.0f}|{math.degrees(ang):.0f}" for name, sid, dist, ang in s['boards']]))
    return rows


def custom_rows(P):
    """Runtime assets (CustomAssets.cs rows: asset, x, y, yaw_deg, dz): the signposts and milestones."""
    out = []
    ox, oy = P.get('origin', (0.0, 0.0)) if P else (0.0, 0.0)
    for s in P['signposts'] if P else []:
        out.append((SIGNPOST_ASSET, s['x'] + ox, s['y'] + oy, math.degrees(s['yaw']), 0.0))
    for m in P['milestones'] if P else []:
        out.append((MILESTONE_ASSET, m['x'] + ox, m['y'] + oy, math.degrees(m['yaw']), 0.0))
    for f in ((P.get('farm') or []) if P else []):
        if f['kind'] == 'wayside' and f['piece'][0] == 'custom':
            out.append((f['piece'][1], f['x'] + ox, f['y'] + oy, math.degrees(f['yaw']), 0.0))
    return out


def xml(P, ground, sp, H, sea, known=None, collect=None):
    """The props on the final ground, grouped per CELL m square: {(ix, iy): [entity xml]}, counts. ground(x, y) -> height.
    collect: a list that gets every placement as (prefab or mesh, x, y, yaw, scale, tag) (nav_obstacles' sources)."""
    if not P:
        return {}, {}
    groups, counts = {}, {}
    water = P.get('water')
    ok = (lambda pf: known is None or pf in known)

    def put(prefab, x, y, yaw, scale=1.0, z=None, mesh=None, tag=None, etag=None):
        if mesh is None and not ok(prefab):
            counts['unknown prefab ' + prefab] = counts.get('unknown prefab ' + prefab, 0) + 1
            return
        zz = ground(x, y) if z is None else z
        tags = f'<tags><tag name="{etag}"/></tags>' if etag else ''
        if mesh:
            e = (f'<game_entity name="cwe_{mesh}" mobility="0">{tags}<transform position="{x:.3f}, {y:.3f}, {zz:.3f}" '
                 f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/>'
                 f'<components><meta_mesh_component name="{mesh}"/></components></game_entity>')
        else:
            e = (f'<game_entity prefab="{prefab}">{tags}<transform position="{x:.3f}, {y:.3f}, {zz:.3f}" '
                 f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/></game_entity>')
        groups.setdefault((int(x // CELL), int(y // CELL)), []).append(e)
        t = tag or prefab or mesh
        counts[t] = counts.get(t, 0) + 1
        if collect is not None:
            collect.append((mesh or prefab, x, y, yaw, scale, t))

    def fence_ring(cx, cy, r, culture, tag):
        pf, pitch = FENCE.get(culture) or FENCE['battania']
        n = max(6, int(2 * math.pi * r / pitch))
        for k in range(n):
            if k == n // 2:
                continue   # the gap
            a = 2 * math.pi * k / n
            put(pf, cx + r * math.cos(a), cy + r * math.sin(a), a + math.pi / 2, tag=tag)
    # Work sites.
    for s in P['sites']:
        a = math.atan2(s['uy'], s['ux'])
        ca, sa = math.cos(a), math.sin(a)
        for k, (pf, dx, dy) in enumerate(LAYOUTS[s['kind']]):
            yaw = a + (_h(s['village'].id, s['kind'], k) - 0.5) * (0.6 if s['kind'] in ('vines', 'olive') else 6.28)
            put(pf, s['x'] + ca * dx - sa * dy, s['y'] + sa * dx + ca * dy, yaw, tag=f'site:{s["kind"]}')
        if s['kind'] in RING_FENCE:
            fence_ring(s['x'] + ca * 3.0, s['y'] + sa * 3.0, RING_FENCE[s['kind']], s['culture'], f'site:{s["kind"]} fence')
    # Forest floor.
    tree_cov, in_scope, roads, feet = P['tree_cov'], P['in_scope'], P['roads'], P['feet']
    slope = _slope(H, sp)
    if tree_cov is not None:
        g = np.arange(0.0, H.shape[1] * sp, FOREST_CELL)
        X, Y = np.meshgrid(g, g)
        X, Y = X.ravel(), Y.ravel()
        tc = tree_cov(X, Y)
        tot = sum(tc.values())
        conif = tc.get('conifer', np.zeros_like(tot))
        # The culture of the nearest settlement decides the rock set (mossy in the north).
        tx = np.array([t.world[0] for t in P['towns']]); ty = np.array([t.world[1] for t in P['towns']])
        tnord = np.array([(P['camp'].get(t.id, {}).get('culture') or '') in NORDIC for t in P['towns']])
        for x, y, f, cf in zip(X, Y, tot, conif):
            if f < 0.5 or not in_scope(float(x), float(y)):
                continue
            if STAMP_ALL[0] or (STAMP and any(math.hypot(x - sx, y - sy) < r + 0.5 * _h('fstamp', x, y) * 300.0 for sx, sy, r in STAMP)):
                continue
            region = 'nordic' if (len(tx) and tnord[int(np.argmin((tx - x) ** 2 + (ty - y) ** 2))]) else 'plain'
            u = _h('ff', x, y)
            x2, y2 = x + (_h('fx', x, y) - 0.5) * FOREST_CELL, y + (_h('fy', x, y) - 0.5) * FOREST_CELL
            i, j = int(round(y2 / sp)), int(round(x2 / sp))
            if not (0 <= i < H.shape[0] and 0 <= j < H.shape[1]) or slope[i, j] > 22.0 or H[i, j] < sea + 1.0:
                continue
            if not all(math.hypot(x2 - fx, y2 - fy) > r for fx, fy, r in feet) or roads.dist(x2, y2, 12.0) < 10.0:
                continue
            if water is not None:
                wl = water(x2, y2)
                if wl == wl and H[i, j] < wl + 0.3:
                    continue
            sp_ = 'conifer' if cf >= f * 0.5 else 'broadleaf'
            yaw = _h('fy2', x, y) * 6.28
            sc = 0.85 + 0.4 * _h('fs', x, y)
            if u < FOREST_SHARES['log']:
                put(_pick(LOGS[sp_], 'lp', x, y), x2, y2, yaw, sc, tag='forest log')
            elif u < FOREST_SHARES['log'] + FOREST_SHARES['stump']:
                put(_pick(STUMPS[sp_], 'st', x, y), x2, y2, yaw, 0.9 + 0.3 * _h('ss', x, y), tag='forest stump')
            elif u < FOREST_SHARES['log'] + FOREST_SHARES['stump'] + FOREST_SHARES['rock']:
                put(_pick(MOSSY if region == 'nordic' else PLAIN_ROCKS, 'rk', x, y), x2, y2, yaw, 0.7 + 0.8 * _h('rs', x, y), tag='forest rock')
            elif u < sum(FOREST_SHARES.values()):
                put(_pick(BRUSH, 'br', x, y), x2, y2, yaw, sc, tag='forest brushwood')
    # River banks: reeds and stones.
    free = lambda x, y: all(math.hypot(x - fx, y - fy) > r for fx, fy, r in feet)
    for r in P['rivers']:
        pts, w = np.asarray(r['pts'], np.float64), np.asarray(r['w'], np.float64)
        if len(pts) < 2:
            continue
        d = 0.0
        for k in range(1, len(pts)):
            seg = pts[k] - pts[k - 1]
            L = float(np.hypot(*seg))
            if L < 1e-6:
                continue
            d += L
            if d < BANK_STEP:
                continue
            d = 0.0
            x0, y0 = pts[k]
            if not in_scope(float(x0), float(y0)) or not free(x0, y0):
                continue
            # Only where the river is water here (upper reaches have a local level; the sea reaches are at sea level).
            wl = water(x0, y0) if water is not None else float('nan')
            nx, ny = -seg[1] / L, seg[0] / L
            for side in (-1, 1):
                # The bank: walk out from the centre line to the first dry point, then 1.5-3.5 m further.
                off = w[k] / 2 + 1.5 + 2.0 * _h('bo', k, side, r['id'])
                if water is not None:
                    # The centre line may run beside the water (thinned at a step), so: out to the water, then to the dry bank.
                    seen_wet, off = False, None
                    for dd in np.arange(0.0, w[k] / 2 + 24.0, 2.0):
                        px, py = x0 + side * nx * dd, y0 + side * ny * dd
                        wl_ = water(px, py)
                        is_wet = wl_ == wl_ and _bilinear(H, sp, px, py) < wl_ - 0.05
                        if is_wet:
                            seen_wet = True
                        elif seen_wet:
                            off = dd + 1.0 + 2.0 * _h('bo', k, side, r['id'])
                            break
                    if off is None:
                        continue
                x, y = x0 + side * nx * off, y0 + side * ny * off
                if roads.dist(x, y, 10.0) < 8.0:
                    continue
                u = _h('bank', k, side, r['id'])
                if BANK_CLUSTERS[0]:
                    # --bank-edge (D145): no even rhythm -- here and there a cluster of low native stones at the waterline
                    # (the wet band: the first dry point + 0.3-1.2 m), reeds left to the reed beds (--bank-kit), a log now and then
                    if u < BANK_CLUSTER_P:
                        wx, wy = x0 + side * nx * (off - 0.7), y0 + side * ny * (off - 0.7)   # (off is the dry point + 1-3 m)
                        ux_, uy_ = seg[0] / L, seg[1] / L
                        for c in range(2 + int(_h('bn', k, side, r['id']) * 4)):
                            along = (_h('ba', k, side, c) - 0.5) * 5.0
                            out_ = (_h('bo2', k, side, c) - 0.3) * 1.2
                            put(BANK_STONES[int(_h('bp', k, side, c) * len(BANK_STONES)) % len(BANK_STONES)],
                                wx + ux_ * along + side * nx * out_, wy + uy_ * along + side * ny * out_, _h('br', k, c) * 6.28,
                                0.35 + 0.45 * _h('bsc', k, side, c), tag='bank stones')
                    elif u > 0.96:
                        put(_pick(LOGS['conifer'], 'bl', k, side), x, y, u * 40.0 + math.atan2(seg[1], seg[0]), 0.9, tag='bank log')
                    continue
                if u < 0.62:
                    put(None, x, y, u * 40.0, 0.8 + 0.6 * _h('rs', k, side), mesh='flora_reed_b' if u < 0.35 else 'flora_reed_a', tag='bank reeds')
                elif u < 0.76:
                    put('stone_pile_d' if _h('bs', k) < 0.6 else 'stone_pile_e', x, y, u * 40.0, 0.6 + 0.6 * _h('ss', k, side), tag='bank stones')
                elif u < 0.81:
                    put(_pick(LOGS['conifer'], 'bl', k, side), x, y, u * 40.0 + math.atan2(seg[1], seg[0]), 0.9, tag='bank log')
    # Fords: stepping stones across the water, puddles at the edges.
    for f in P['fords']:
        nordic = f['culture'] in NORDIC
        stones = STEP_STONES['nordic' if nordic else 'other']
        wl = water(f['x'], f['y']) if water is not None else float('nan')
        n = max(3, int(2 * f['half'] / 1.7))
        for k in range(n + 1):
            t = -f['half'] + 2 * f['half'] * k / n
            jit = (_h('fj', f['x'], f['y'], k) - 0.5) * 0.8
            x = f['x'] + f['ux'] * t - f['uy'] * jit
            y = f['y'] + f['uy'] * t + f['ux'] * jit
            g = ground(x, y)
            z = max(g, (wl - 0.08) if wl == wl else g) if wl == wl else g
            put(_pick(stones, 'fs', f['x'], f['y'], k), x, y, _h('fa', k, f['x']) * 6.28, 0.6 + 0.3 * _h('fsc', k, f['x']), z=z - 0.15, tag='ford stone')
        for sgn in (-1, 1):
            for side in (-1, 1):
                x = f['x'] + f['ux'] * sgn * (f['half'] + 3.0) - f['uy'] * side * 2.2
                y = f['y'] + f['uy'] * sgn * (f['half'] + 3.0) + f['ux'] * side * 2.2
                put('decal_puddle_a' if _h('pd', x, y) < 0.6 else 'puddles_a', x, y, _h('pa', x, y) * 6.28, 1.0 + 0.6 * _h('ps', x, y), tag='ford puddle')
    # Fences, viewpoints, scenery.
    for pf, x, y, yaw in P['fences']:
        put(pf, x, y, yaw, tag='fence')
    for v in P['viewpoints']:
        cu = v['culture'] if v['culture'] in BENCH else 'empire'
        put(BENCH[cu], v['x'], v['y'], v['yaw'] + math.pi / 2, tag='viewpoint bench')
        put(CAIRN[cu], v['x'] - 2.6 * math.sin(v['yaw']), v['y'] + 2.6 * math.cos(v['yaw']), _h('cy', v['x']) * 6.28, 0.8, tag='viewpoint cairn')
    for s in P['scenery']:
        ca, sa = math.cos(s['yaw']), math.sin(s['yaw'])
        for k, (pf, dx, dy, dyaw) in enumerate(s['pieces']):
            put(pf, s['x'] + ca * dx - sa * dy, s['y'] + sa * dx + ca * dy, s['yaw'] + math.radians(dyaw), tag=f'scenery:{s["kind"]}')
        if s.get('ring'):
            fence_ring(s['x'] + ca * 2.0, s['y'] + sa * 2.0, s['ring'], s.get('culture') or 'battania', f'scenery:{s["kind"]} fence')
    # Farmland.
    for f in P.get('farm') or []:
        if f['kind'] == 'track':
            continue
        x0, y0, yaw = f['x'], f['y'], f['yaw']
        ca, sa = math.cos(yaw), math.sin(yaw)

        def at(dx, dy):
            return x0 + ca * dx - sa * dy, y0 + sa * dx + ca * dy    # (along, across) in the plot's frame
        if f['kind'] == 'crops':
            n = f['n']
            for i in range(n):
                off = (i - (n - 1) / 2.0) * STRIP_GAP
                for d in np.arange(-STRIP_LEN / 2, STRIP_LEN / 2 + 0.1, STRAW_STEP):
                    x, y = at(d, off)
                    put('_decal_straw_ground', x, y, yaw + (_h('sd', x, y) - 0.5) * 0.3, 2.6, tag='farm: stubble',
                        etag='cwe_crop_bare' if CROP_CALENDAR else None)
            if CROP_CALENDAR:
                # The season's wheat (CropCalendar.cs): one merged, physics-free entity a stage, its patches as components.
                for stage, mesh in CROP_STAGES:
                    comps = []
                    for i in range(n):
                        off = (i - (n - 1) / 2.0) * STRIP_GAP
                        for d in np.arange(-STRIP_LEN / 2 + CROP_STEP / 2, STRIP_LEN / 2, CROP_STEP):
                            for row in CROP_ROWS:
                                jx, jy = (_h('cx', d, row, i, x0) - 0.5) * 0.9, (_h('cy', d, row, i, y0) - 0.5) * 0.9
                                x, y = at(d + jx, off + row + jy)
                                sc = 0.85 + 0.3 * _h('cs', x, y)
                                comps.append(f'<meta_mesh_component name="{mesh}" position="{x - x0:.3f}, {y - y0:.3f}, {ground(x, y) - 0.05:.3f}" '
                                             f'rotation="0.000, 0.000, {_h("cr", x, y) * 6.283:.3f}" scale="{sc:.3f}, {sc:.3f}, {sc:.3f}"/>')
                    e = (f'<game_entity name="cwe_crop_{stage}" mobility="0"><tags><tag name="cwe_crop_{stage}"/></tags>'
                         f'<transform position="{x0:.3f}, {y0:.3f}, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
                         f'<components>{"".join(comps)}</components></game_entity>')
                    groups.setdefault((int(x0 // CELL), int(y0 // CELL)), []).append(e)
                    counts['farm: crop stage ' + stage] = counts.get('farm: crop stage ' + stage, 0) + 1
            # A fence along the outer side of the outermost strip, the native piece at its pitch.
            pf, pitch = FENCE.get(f['culture']) or FENCE['battania']
            side = ((n - 1) / 2.0) * STRIP_GAP + STRIP_GAP / 2
            for d in np.arange(-STRIP_LEN / 2, STRIP_LEN / 2, pitch):
                x, y = at(d + pitch / 2, side)
                put(pf, x, y, yaw, tag='farm: field fence')
            x, y = at(STRIP_LEN / 2 + 7.0, -side + 2.0)
            put('stand_straw_a', x, y, yaw + _h('hs', x) * 0.8, tag='farm: haystack')
            x, y = at(STRIP_LEN / 2 + 5.0, side - 5.0)
            put('bd_straw_c', x, y, yaw + 1.2, tag='farm: straw')
            x, y = at(-STRIP_LEN / 2 - 6.0, 0.0)
            put('bd_plough_a', x, y, yaw + math.pi, tag='farm: plough')
            if n > 1:
                x, y = at(-STRIP_LEN / 2 - 8.0, side + 4.0)
                put('bd_hay_cart_a', x, y, yaw + 0.4, tag='farm: hay cart')
        elif f['kind'] == 'orchard':
            for r_ in range(ORCHARD_ROWS):
                for c_ in range(ORCHARD_COLS):
                    x, y = at((c_ - (ORCHARD_COLS - 1) / 2.0) * ORCHARD_STEP, (r_ - (ORCHARD_ROWS - 1) / 2.0) * ORCHARD_STEP)
                    put(ORCHARD_TREES[(r_ + c_) % 2], x, y, _h('ot', x, y) * 6.28, 0.85 + 0.3 * _h('os', x, y), tag='farm: orchard tree')
            x, y = at(ORCHARD_COLS * ORCHARD_STEP / 2 + 2.0, 0.0)
            put('foods_basket_apple', x, y, yaw, tag='farm: orchard basket')
        elif f['kind'] == 'apiary':
            put(BENCH.get(f['culture'], 'log_bench_default_a'), x0, y0, yaw, tag='farm: apiary bench')
            for k in range(4):
                x, y = at(-2.4 + 1.6 * k, 1.6)
                put('bd_basket_a', x, y, _h('bk', k, x0) * 6.28, tag='farm: apiary skep')
            put('detail_beehive_sound', x0, y0, 0.0, tag='farm: apiary sound')
        elif f['kind'] == 'hide':
            put('log_bench_pine_a', x0, y0, yaw + math.pi / 2, tag='farm: hide bench')
            for k, (dx, dy) in enumerate(((2.2, -1.6), (2.4, 0.0), (2.2, 1.6), (-1.6, 2.0), (-1.6, -2.0))):
                x, y = at(dx, dy)
                put(_pick(BRUSH, 'hb', k, x0), x, y, yaw + k, tag='farm: hide brushwood')
            x, y = at(-1.0, 0.8)
            put('bd_rope_a', x, y, yaw, tag='farm: hide rope')
        elif f['kind'] == 'wayside' and f['piece'][0] == 'native':
            put(f['piece'][1], x0, y0, yaw, tag='farm: wayside ' + f['culture'])
    return groups, counts


def groups_xml(groups):
    """The per-cell groups as scene xml (one cwe_cs_<ix>_<iy> root each, identity frame; stream_settlements streams them)."""
    out = []
    for (ix, iy), ents in sorted(groups.items()):
        out.append(f'<game_entity name="cwe_cs_{ix}_{iy}" mobility="0"><transform position="0.000, 0.000, 0.000" '
                   f'rotation_euler="0.000, 0.000, 0.000"/><children>{"".join(ents)}</children></game_entity>')
    return chr(10).join(out)


def budget_report(groups, log=print):
    """Entity counts: total and the busiest 1 km square (four cells), against the live-slot budget."""
    if not groups:
        return
    n = {k: len(v) for k, v in groups.items()}
    busiest = 0
    for (ix, iy) in n:
        busiest = max(busiest, sum(n.get((ix + dx, iy + dy), 0) for dx in (0, 1) for dy in (0, 1)))
    log(f'countryside: {sum(n.values())} prop entities in {len(n)} units of {CELL:.0f} m; busiest 1 km square {busiest} '
        f'(the loader keeps live slots under 60k)')
