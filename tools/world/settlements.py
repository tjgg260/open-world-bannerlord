"""Settlement placement for the stitched world: towns, castles and villages dropped into the landscape at their
campaign-map positions, using their own vanilla scenes (harvested in-game) so you can walk straight up to them.

For each settlement whose centre scene has been harvested:
  * anchor   world position = map position x scale; scene centre = centre of the scene's authored navmesh
  * rotation the scene is turned so its outer gate faces the same way as the settlement's gate on the campaign map
  * terrain  inside the footprint radius the ground is the scene's own terrain, levelled to the surrounding world;
             it blends back to the stitched terrain over the next `blend` metres
  * props    every root entity inside the footprint: prefab instances, or raw meshes + collision body by name
  * navmesh  the scene's authored navmesh (decoded from SceneObj/<scene>/navmesh.bin), clipped to the footprint,
             rotated into place and written as an NMG9 prefab; generated grid navmesh is removed under it
  * variant  town/castle scenes hold several overlapping variants (upgrade levels base/level_1..3 x siege/civilian/
             sally, scene.xscene <levels>): props and navmesh faces carry a level mask, and only the chosen
             variant is kept -- otherwise every variant is stacked on top of the others, and coincident navmesh
             layers corrupt the runtime navmesh. Props: VARIANT (peace) and SIEGE_VARIANT, tagged; navmesh: SIEGE_VARIANT
"""
import math, os, re

# Scenery and editor helpers of an enclosed scene that float or show as walls in the open world: distant
# billboards, the outer terrain skirt (outer_mesh_*), editor-only helper meshes (editor_cylinder at 200x scale draws
# as ribbons arching through the sky -- spawned as raw meshes they lose their editor-only flag), occluders, the
# battle-border strip.
FAR_BACKDROP = re.compile(r'(^|_)far(_|$)|tree_far|horizon|skybox|backdrop|vista|outer_?mesh|editor_|(^|_)plane_\d|border_soft|^_occ_|physics_body', re.I)
import xml.etree.ElementTree as ET
import numpy as np

# The enclosed scene's mountain ring (D035): one 4.8 km mesh, 3.4 km as placed in battania_castle_b, that FAR_BACKDROP misses: baked with
# castle_B2..B8 it stood as sheer, stretched cliffs 700-900 m from a farm. Only this mesh: mountain_border_b..e and _long_* are 70-110 m
# pieces. Not part of FAR_BACKDROP, which also decides which props hold a settlement's own ground (dropping it there would move terrain).
EDGE_RING = re.compile(r'(^|\s)mountain_border_a(\s|$)', re.I)
DROP_EDGE_RING = [False]   # --drop-edge-ring (default off)


def edge_ring(text):
    return DROP_EDGE_RING[0] and bool(EDGE_RING.search(text or ''))


def backdrop_key():
    """The drawn-props filter for the build-cache keys (unchanged with the switch off)."""
    return FAR_BACKDROP.pattern + (('|' + EDGE_RING.pattern) if DROP_EDGE_RING[0] else '')


# Adaptive blend reach (build 49; Sargot pairs' forest_edge: hideout_forest_6's ground 25-30 m above the world, ramped
# in 120 m): per direction the ring is at least REACH_PER_M x the edge mismatch wide, as far as the room to the next
# settlement's own ground allows (REACH_MAX at most).
ADAPTIVE_REACH = True
REACH_PER_M = 6.0
REACH_MAX = 600.0
HARMONIC_RING = True   # apply_terrain's blend ring as a harmonic fill (blend_fill.py), not per-direction ramps (build 49)
# Own ground stops inside the scene's terrain (build 49): past its border scene_height clamps, drawing the edge row out
# into stripes with a straight, right-angled edge (87 of 469 settlements ran past, by up to 188 m; castle_village_V1_1
# by 94 m). BORDER_MARGIN >= fine_heights.EDGE, so the fine heights' easing reads only real scene ground too.
# The harmonic ring starts from each own-ground edge vertex's real offset (RING_EDGE_EXACT), not the per-direction mismatch
# smoothed over +-9 deg: where the native edge is rugged (a border bank, a spoke) the smoothed start left a step between
# the last own vertex and the first ring vertex, which the fine heights' 12.7 m easing turned into a wall (village_S6_1:
# fine up to 100 m above coarse along its NW edge).
RING_EDGE_EXACT = False
BORDER_CAP = True
# --settlement-sea-floor M (S5 water plan step 1, 2026-11-09; -1 = off): apply_terrain raises a settlement that is not levelled onto the
# sea until the SEA_FLOOR_PCT percentile of its footprint (st.radius) stands M over the world's sea.
SEA_FLOOR = -1.0
# --hybrid-sea-guard REF.tsv[,PP] (look-qa A01 + OFFLINE_FLOOD_SUSPECTS, 2026-11-13): {'ref': {id: (dz, coastal)}, 'pp': PP} from a
# reference build (today's world). A settlement whose chosen level puts more of its own land (its scene's own water left out) under
# the world's sea than the reference level does, by more than PP points, keeps the reference level -- the hybrid's level decisions
# drowned hideout_mountain_1 (-44.1 m against g2's 5.7: its camp under a lake) and moved Ferkh, Lochana, Rodetan, ... down into
# the sea. None: off.
SEA_GUARD = [None]
SEA_FLOOR_PCT = 25.0   # --settlement-sea-floor-pct: which percentile of the footprint
# --settlement-sea-floor-ids ID[,ID...] (the user 2026-11-14, "Fix makeb" = lift it): the sea floor only for these settlements; empty
# (default) = every settlement not levelled onto the sea, as before. Makeb (town_K3): no scene water of its own, levelled to the land
# round it at -140.4 m, its centre 48 m under the sea, two-thirds of its field cells SEA (joined to the open sea), so the One Water
# Field's V1 can't dry it (FLOOD_DECISION_BRIEF option (a)).
SEA_FLOOR_IDS = frozenset()
# --settlement-sea-floor-keep-ports (S5, 2026-11-15; off = as before): a settlement the sea floor raised leaves its own port (<id>_port)
# where it was: the port's ground and a corridor from it to the open sea count as held ground (lock) for that settlement's own
# ground and ring only. The water build hww (11-15 04:13): Makeb +74.1 m, its ring bent the world over 89 m, and town_K3_port then
# "joins the open sea only once the water rises 12 m" (oddity gate B9) -- its harbour cut off from the sea.
SEA_FLOOR_KEEP_PORTS = [False]
# --settlement-reach-ids ID:M,... (S5, 2026-11-15; empty = as before): these settlements' base reach is at least M m, so the world
# bends to meet them over a wider ring (Makeb: 60 m, its port 320 m away set the gap). The adaptive reach still stops at a
# neighbour's own ground per direction (apply_terrain's room), and REACH_MAX still bounds it.
REACH_IDS = {}
# --settlement-sea-floor-bank S (S5, 2026-11-15; 0 = off): a settlement the sea floor raised gets a bank out into the sea at slope S
# where its own ground ends at the water (sea_bank.py; Makeb's 50-110 m sea wall in hw2's tour). Its port (<id>_port) and that
# port's way to the open sea are held (_port_keep's disc + corridor).
SEA_FLOOR_BANK = [0.0]
KEEP_PORT_HALF_W = 40.0     # m: the corridor's half width (a harbour mouth; War Sails' largest hulls are ~12 m wide)
KEEP_PORT_REACH = 600.0     # m: how far the corridor runs toward the sea when no sea ground lies in the window


def _port_keep(st, ports, wx, wy, hz, sea):
    """--settlement-sea-floor-keep-ports: the cells (wx / wy window) of each port's own disc and of a corridor from its centre to
    the nearest ground under the sea (hz < sea - 1) in the window -- or, with none there, KEEP_PORT_REACH m on away from the
    settlement it belongs to (a port lies on its town's seaward side)."""
    keep = np.zeros(hz.shape, bool)
    for p in ports:
        px, py = float(p.world[0]), float(p.world[1])
        keep |= np.hypot(wx - px, wy - py) <= float(getattr(p, 'outer', p.radius)) + 10.0
        wet = hz < sea - 1.0
        if wet.any():
            dw = np.where(wet, np.hypot(wx - px, wy - py), np.inf)
            k = np.unravel_index(int(np.argmin(dw)), dw.shape)
            tx, ty = float(wx[k]), float(wy[k])
        else:
            ux, uy = px - float(st.world[0]), py - float(st.world[1])
            n = max(1e-6, (ux * ux + uy * uy) ** 0.5)
            tx, ty = px + ux / n * KEEP_PORT_REACH, py + uy / n * KEEP_PORT_REACH
        vx, vy = tx - px, ty - py
        L2 = max(1e-6, vx * vx + vy * vy)
        t = np.clip(((wx - px) * vx + (wy - py) * vy) / L2, 0.0, 1.0)
        keep |= np.hypot(wx - (px + t * vx), wy - (py + t * vy)) <= KEEP_PORT_HALF_W
    return keep
# The own ground's "no spikes" smoothing kept only the props' and pieces' needs as its floor (SMOOTH_SPOKES; --smooth-spokes):
# the floor was the whole unsmoothed edge, so a direction the border-bank check missed reached `outer` between neighbours
# stopped at the banks -- thin spokes of native ground with knife edges (castle_village_V1_1's west).
SMOOTH_SPOKES = False
BORDER_MARGIN = 13.0
# What the cap may leave behind past the border: the scene's edge dressing (its cliffs, rocks, terrain pieces). Anything
# else standing there (town_EN4's walls, town_N3's shipyard) keeps its direction's own ground as before.
BORDER_DRESSING = re.compile(r'rock|cliff|crag|outcrop|boulder|terrain|(^|_)hill|mound|mountain|ambient|sound', re.I)
# Rim cliffs keep their bank (--cliff-backing M; 0 = off, as before). A native scene sets its rim cliffs into the bank
# that rises behind them -- the bowl wall round vlandia_village_i -- and they are shells with no backs. The own ground
# stopped at the cliff (the steep-bank cut, the prop's pivot + 12 m), so the world's lower ground lay behind it: from
# outside the settlement they stood as bare spires with the sky through their open backs (castle_village_V7_2's rim, seen
# from Sargot's gate, user 2026-11-08: "see-through rocks"). With M > 0, behind each kept cliff whose native ground rises
# behind it (CLIFF_RISE m within 20 m), the own ground runs on to the bank's crest within M m (or M m), inside the scene's
# terrain and the neighbours' room; the ring then eases the world up to it. The settlement's level (apply_terrain's dz)
# is still read from the band outside the edge as it was without the backing.
CLIFF_BACKING = 0.0
CLIFF_PROP = re.compile(r'cliff|crag', re.I)
CLIFF_KINDS = ('town', 'castle', 'village')
CLIFF_RISE = 5.0
# The world's water the backing must not run into (the builder's campaign raster: sea, lake, river faces): (bool mask, rows =
# y, step m, x0, y0) or None. castle_village_K9_2 (backing 100) stood a 27 m ridge 25-125 m into the river beside it, a
# steep straight-edged mound seen from the water (2026-11-09). The backing stops CLIFF_WATER_MARGIN m short of it.
CLIFF_WATER = None
CLIFF_WATER_MARGIN = 15.0
# --cliff-guard-past-reach (S5, from the coordinator's rim-cliff rule 2026-11-10 11:26): the guard trims a direction only where the
# campaign's water goes on past the unguarded backing (a river beyond the rim, K9_2); off = the guard as 0d6a676a.
CLIFF_GUARD_PAST_REACH = False
# Where the water guard stops a backing short of its crest, the world's lower ground lay behind the cliffs again: K9_2's
# rims stood free on the shoulder, one as an arch with the sky through it (k9g, 2026-11-09). CLIFF_BANK_SLOPE S > 0 (m per m;
# 0 = off): in those directions the blend ring beyond the own edge is held up to the native bank's crest height and comes
# down to the water's edge no steeper than S -- a bank under the cliffs, short of the water, never over it.
CLIFF_BANK_SLOPE = 0.0
# --cliff-backing-carvable (S5, 2026-11-10): the ground CLIFF_BACKING carries past a settlement's own reach is marked here
# (the builder's full vertex grid, or None), so the river carve may cut it: rivers are carved after the settlements and never
# under their lock, and the carried banks had filled river channels the water guard (the campaign face, 15 m short) missed --
# rebuild B's line 36 at village_A6_4 rose 24 -> 49 m, 6 km of river lane lost map-wide (twin pair a6b0 / a6b1: +17-19 m).
BACKED = [None]
# --cliff-blend-dry: in the directions CLIFF_BACKING carried a settlement's edge out, its blend ring never raises the world's
# water (CLIFF_WATER) -- the ring, not the bank, lifted village_A6_4's river (apply_terrain).
CLIFF_BLEND_DRY = 0   # 1: the backed directions; 2: every direction of a backed settlement's ring
VARIANT = ('level_3', 'civilian')        # props shown in peacetime
SIEGE_VARIANT = ('level_3', 'siege')    # props shown during a siege; also the navmesh, always (it has the gate faces)
MODES = ('siege', 'civilian', 'sally')
# Own wall levels (build 49, --own-wall-levels; user 2026-10-26: "why are Sargot's walls all stone?"): settlement id ->
# the level its scene is baked at ('level_1'..'level_3'), the campaign's starting fortification level from
# settlements.xml. Unlisted settlements keep VARIANT's level_3. The builder writes the map to
# native_wall_levels_<world>.tsv so the wrapper's later steps (sieges, interiors, gates) bake the same level.
WALL_LEVELS = {}


def variant_for(sid, mode='civilian'):
    """(level, mode) a settlement's scene is baked at: its own wall level if listed, else VARIANT's level."""
    return (WALL_LEVELS.get(sid, VARIANT[0]), mode)


def starting_wall_levels(game_modules, naval=True):
    """{settlement id: starting fortification level 1..3} from settlements.xml (towns and castles)."""
    path = os.path.join(game_modules, 'NavalDLC' if naval else 'SandBox', 'ModuleData', 'settlements.xml')
    out = {}
    for s_ in ET.parse(path).getroot().iter('Settlement'):
        for x in s_.iter():
            if x.get('id') in ('building_settlement_fortifications', 'building_castle_fortifications'):
                out[s_.get('id')] = min(3, max(1, int(x.get('level', '3') or 3)))
    return out


def wall_levels_path(module_dir, scene):
    return os.path.join(module_dir, f'native_wall_levels_{scene}.tsv')


def write_wall_levels(module_dir, scene):
    """The build's own-wall-level map for the later steps (none: the file goes, everything at level_3)."""
    p = wall_levels_path(module_dir, scene)
    if not WALL_LEVELS:
        if os.path.exists(p):
            os.remove(p)
        return
    with open(p, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# settlement level (settlements.WALL_LEVELS; build_native_scene --own-wall-levels)\n')
        fh.write(''.join(f'{k}\t{v}\n' for k, v in sorted(WALL_LEVELS.items())))


def load_wall_levels(module_dir, scene):
    """WALL_LEVELS from the build's file (the wrapper's later steps call this before baking anything)."""
    WALL_LEVELS.clear()
    p = wall_levels_path(module_dir, scene)
    if os.path.exists(p):
        for line in open(p, encoding='utf-8'):
            if line.strip() and not line.startswith('#'):
                k, v = line.split('\t')[:2]
                WALL_LEVELS[k.strip()] = v.strip()
    return dict(WALL_LEVELS)


VILLAGE_RADIUS = 130.0
# Hideouts (Components/Hideout, scene of the 'hideout_center' location; tools/re/HIDEOUTS_RESEARCH.md): their levels are
# layouts, not upgrades -- level_2 the assault layout, level_1 the stealth set (left to a raid layer), base the torches'
# parts and older markers. The world keeps untagged, base and level_2 entities and faces.
HIDEOUT_LEVELS = ('base', 'level_2')
HIDEOUT_RADIUS = 250.0
# A hideout is occupied or abandoned (GAMEPLAY_PLAN "Hideouts: physical places"). Its props split by name: the camp's
# bones (terrain pieces, rocks, cliffs, caves, ruins, fences, platforms and ramps -- the navmesh lies over them --, cold
# fire pits, the overhangs' negative lights) stay in both; fire and light, loot, bedding, food, weapons on display,
# tents and banners only while it is occupied. In the loader's two states (NativeSettlementLoader, variant c/s) the
# peacetime state 'c' is the abandoned camp and the second state 's' the occupied one.
_HIDE_DARK = re.compile(r'_dark_light|_dark_ambient|_negative_light|blackplane', re.I)
_HIDE_LIT = re.compile(r'torch|candle|campfire|bonfire|fire_light|burning|smoked_fire|fire_smoke|_fire\b|_fire_|'
                       r'(^|[\s_])light($|[\s_])|point_light|lantern|lamp', re.I)
_HIDE_COLD = re.compile(r'ashes|burned_wood|fire_stones|fire_pit|firepit', re.I)
_HIDE_BONES = re.compile(r'platform|ramp|fence|palisade|ruin|cave|cliff|rock|stone|wall|stair|ladder|bridge|hut|shack|'
                         r'_pier|pier_|dock|ship|boat|tree|bush|plant|grass|flora|terrain|ground|outer', re.I)
_HIDE_CAMP = re.compile(r'merchandise|barrel|sack|heap|crate|cart|basket|chest|straw|bed_|bedroll|food|meat|bread|fish|'
                        r'cook|cauldron|kitchen|weapon|sword|spear|axe|bow_|arrow|shield|armou?r|rack|tent|awning|banner|'
                        r'flag|loot|bottle|jug|cup_|plate|bowl|carcass|skewer|smoker|pot_|_pot\b|amphora|jar_|table|'
                        r'bench|stool|chair|carpet|rug|pillow|blanket|cloth|hide_|skin_|pelt', re.I)


def hideout_variant(key):
    """'s' (occupied only) or 'cs' (both) for a hideout root entity, by its prefab / name / mesh names."""
    if _HIDE_DARK.search(key):
        return 'cs'
    if _HIDE_LIT.search(key):
        return 's'
    if _HIDE_COLD.search(key) or _HIDE_BONES.search(key):
        return 'cs'
    return 's' if _HIDE_CAMP.search(key) else 'cs'


def hideout_filter(bits):
    """mask -> kept? for a hideout scene: untagged, base or level_2 (the assault layout)."""
    keep = sum(bits.get(n, 0) for n in HIDEOUT_LEVELS)
    return lambda m: m == -1 or bool(m & keep)


def scene_levels(xscene_path):
    """From scene.xscene: level name -> mask bit; {(prefab or name, rounded position): mask} for root entities; and
    [(mask, NavigationMeshId, NavigationMeshIdToDisableOnOpen)] for every CastleGate."""
    root = ET.parse(xscene_path).getroot()
    bits = {l.get('name'): int(l.get('mask')) for l in (root.find('levels') or [])}
    ents, gates = {}, []
    for e in (root.find('entities') or []):
        tr = e.find('transform')
        if tr is None:
            continue
        pos = tuple(round(float(x), 1) for x in tr.get('position', '0,0,0').split(','))
        lv = e.find('levels')
        m = sum(bits.get(l.get('name'), 0) for l in lv) if lv is not None and len(lv) else -1
        ents[(e.get('prefab') or e.get('name') or '', pos)] = m
        for sc in e.iter('script'):
            if sc.get('name') == 'CastleGate':
                v = {x.get('name'): x.get('value') for x in sc.iter('variable')}
                gates.append((m, int(v.get('NavigationMeshId', -1)), int(v.get('NavigationMeshIdToDisableOnOpen', -1))))
    return bits, ents, gates


def variant_filter(bits, variant=VARIANT):
    """mask -> kept? for one variant: a mask with level bits must include the variant's level, one with mode bits
    must include its mode (-1 = all levels). Falls back to the highest level the scene has."""
    levels = [bits[n] for n in ('level_3', 'level_2', 'level_1', 'base') if n in bits]
    lvl = bits.get(variant[0], levels[0] if levels else 0)
    lmask = sum(bits[n] for n in ('base', 'level_1', 'level_2', 'level_3') if n in bits)
    mmask = sum(bits[n] for n in MODES if n in bits)
    mode = bits.get(variant[1], 0)

    def ok(m):
        if m == -1:
            return True
        lv, md = m & lmask, m & mmask
        return (not lv or not lvl or lv & lvl) and (not md or not mode or md & mode)
    ok.variant = tuple(variant)   # (_scene_nav keys its shared navmesh by scene and variant: own wall levels differ)
    ok.raid = raid_bits(bits)
    return ok


# War Sails' raid village scenes (vlandia_village_b_navalraid, empire_village_r_navalraid, battania_village_d_raid, ...)
# carry two whole alternative navmeshes, one per raid kind: every face is tagged land_raid or naval_raid, none 'base'.
# The level filter above knows only base / level_1-3, so both passed and were baked one over the other (0-5 cm apart,
# no shared vertex); the bridge strip joined one, and the other was an island under the villagers' feet: 1,299 of
# vc11's 13,442 people spots, in 7 villages (R-140, 2026-11-29). The navmesh keeps one: RAID_NAV.
RAID_LEVELS = ('land_raid', 'naval_raid')
RAID_NAV = 'land_raid'      # peacetime: the village as reached by land (each set covers the whole village)
STACKED = []                # scenes whose kept navmesh still has stacked alternatives (_scene_nav); the bake refuses them


def raid_bits(bits, keep=RAID_NAV):
    """(mask of the scene's raid levels, the kept raid level's bit); (0, 0) for a scene without raid levels."""
    raid = [n for n in RAID_LEVELS if n in bits]
    if not raid:
        return 0, 0
    return sum(bits[n] for n in raid), bits.get(keep, bits[raid[0]])


def raid_nav_keep(m, raid):
    """Is a navmesh face with level mask m kept under raid = raid_bits(...)? Faces of another raid level are dropped."""
    rmask, rkeep = raid
    return not rmask or m == -1 or not (m & rmask) or bool(m & rkeep)


def stacked_alternatives(faces, verts, tol=0.02):
    """How many kept faces lie on another kept face with a different level mask (centroids within tol m in 2D):
    alternative navmeshes baked one over the other. The builder refuses a scene with any (an edge joins at most two
    faces, so the second set is an island)."""
    seen, n = {}, 0
    for f in faces:
        vs = [verts[i] for i in f['verts']]
        k = (round(sum(v[0] for v in vs) / len(vs) / tol), round(sum(v[1] for v in vs) / len(vs) / tol))
        m = f['ints'][4]
        if seen.setdefault(k, m) != m:
            n += 1
    return n


def _rot(theta):
    c, s = math.cos(theta), math.sin(theta)
    return np.array([[c, -s], [s, c]])


CACHE_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache')


_SOURCES = {}
_NAVS = {}       # (scene, variant) -> its navmesh's siege variant, the NAV_KEEP most recently used (insertion order = use order)
NAV_KEEP = 3


def _scene_sources(scene, harvest_dir, scene_obj_dirs, nmg, rnm):
    """A settlement scene's raw inputs: harvested heights + entities, scene.xscene levels/gates, authored navmesh.
    Opening files under the game folder costs seconds each (scene.xscene ~10 s), so the parsed result is cached per
    scene in tools/world/.cache, invalidated when a source file's size or mtime changes. Settlements sharing a scene
    share one loaded copy (read-only): a whole-map build loaded every settlement's own copy and peaked at 23 GB.
    The navmesh is not kept here: parsed, one is ~200 MB (the rest ~30 MB), and a whole map has ~110 settlement
    scenes, so it is read again from the cache (~0.4 s) when used (_scene_nav)."""
    if scene in _SOURCES:
        return _SOURCES[scene]
    src = dict(_scene_sources_load(scene, harvest_dir, scene_obj_dirs, nmg, rnm))
    src['nav'] = None
    src['load_args'] = (harvest_dir, scene_obj_dirs, nmg, rnm)
    _SOURCES[scene] = src
    return src


def _scene_nav(scene, siege):
    """The scene's authored navmesh, siege variant (faces filtered by `siege`), shared read-only by the settlements
    of that scene; only the NAV_KEEP most recently used stay loaded."""
    key = (scene, getattr(siege, 'variant', None))   # settlements of one scene at different wall levels: their own faces
    if key in _NAVS:
        _NAVS[key] = _NAVS.pop(key)
        return _NAVS[key]
    while len(_NAVS) >= NAV_KEEP:
        del _NAVS[next(iter(_NAVS))]
    nav = _scene_sources_load(scene, *_SOURCES[scene]['load_args'], with_nav=True)['nav']
    if nav is not None:
        # One navmesh for peace and siege alike: the siege variant. It covers 95-99.6% of the civilian one and
        # carries the gate faces (CastleGate NavigationMeshId), so gates can block AI; a second, alternative
        # navmesh could not be joined to the countryside (an edge joins at most two faces).
        kept = [f for f in nav.faces if siege(f['ints'][4])]
        if not kept and nav.faces:
            # The variant keeps none of the faces: the scene's whole navmesh carries one level the variant lacks
            # (vlandia_village_b, khuzait_village_j: every face 'base' only, mask -15, while villages bake at level_3).
            # That is the level the game runs the scene at, so the navmesh is kept as authored: filtered, these 5
            # villages baked no faces and were never joined to the grid (build 68's log, finish-list item 15).
            masks = sorted({f['ints'][4] for f in nav.faces})
            print(f'settlement navmesh: {scene} variant {getattr(siege, "variant", None)} keeps none of its '
                  f'{len(nav.faces)} faces (level masks {masks[:6]}): kept as authored')
            kept = nav.faces
        raid = getattr(siege, 'raid', (0, 0))
        if raid[0]:
            n0 = len(kept)
            kept = [f for f in kept if raid_nav_keep(f['ints'][4], raid)]
            print(f'settlement navmesh: {scene} has raid levels: kept {RAID_NAV} ({len(kept)} of {n0} faces)')
        stacked = stacked_alternatives(kept, nav.vertices)
        if stacked:
            # Named here, refused once every settlement is through (bake_settlement_navmesh): one build names them all.
            line = (f'{scene} variant {getattr(siege, "variant", None)} keeps {stacked} faces lying on a face of another level '
                    f'mask (masks {sorted({f["ints"][4] for f in kept})[:8]})')
            STACKED.append(line)
            print('SETTLEMENT NAVMESH STACKED: ' + line)
        nav.faces = kept
    _NAVS[key] = nav
    return nav


def _scene_sources_load(scene, harvest_dir, scene_obj_dirs, nmg, rnm, with_nav=False):
    """The scene's parsed sources, cached in <scene>.src.pkl; its navmesh (~200 MB parsed) in <scene>.nav.pkl, read
    only with_nav (loading all 568 settlements unpickled it ~1,190 times: 82 of 124 s). <scene>.pkl, the old single
    file other worktrees' tools still read, is left as it is."""
    import pickle
    paths = [os.path.join(harvest_dir, n) for n in ('summary.txt', 'heights.bin', 'entities.tsv')]
    xp = next((os.path.join(d, scene, 'scene.xscene') for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'scene.xscene'))), None)
    np_ = next((os.path.join(d, scene, 'navmesh.bin') for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'navmesh.bin'))), None)
    stamp = [(p, os.path.getsize(p), os.path.getmtime(p)) for p in paths + [xp, np_] if p]
    cp = os.path.join(CACHE_DIR, scene + '.src.pkl')
    navp = os.path.join(CACHE_DIR, scene + '.nav.pkl')
    old = os.path.join(CACHE_DIR, scene + '.pkl')

    def save(src, nav):
        os.makedirs(CACHE_DIR, exist_ok=True)
        with open(navp, 'wb') as fh:
            pickle.dump(dict(stamp=stamp, nav=nav), fh, protocol=pickle.HIGHEST_PROTOCOL)
        with open(cp, 'wb') as fh:
            pickle.dump(src, fh, protocol=pickle.HIGHEST_PROTOCOL)
    try:
        if os.path.exists(cp):
            with open(cp, 'rb') as fh:
                cached = pickle.load(fh)
            if cached.get('stamp') == stamp:
                cached['nav'] = None
                if not with_nav or not cached.get('has_nav'):
                    return cached
                with open(navp, 'rb') as fh:
                    n_ = pickle.load(fh)
                if n_.get('stamp') == stamp:
                    cached['nav'] = n_['nav']
                    return cached
        elif os.path.exists(old):
            with open(old, 'rb') as fh:
                cached = pickle.load(fh)
            if cached.get('stamp') == stamp:
                nav = cached.pop('nav', None)
                cached['has_nav'] = nav is not None
                save(cached, nav)
                cached['nav'] = nav if with_nav else None
                return cached
    except Exception:
        pass
    summary = {}
    for line in open(paths[0], encoding='utf-8'):
        for part in line.strip().split(' | '):
            k, _, v = part.partition('=')
            summary[k.strip()] = v.strip()
    dims, rest = summary['heights'].split(' spacing=')
    nx, ny = map(int, dims.split('x'))
    lines = open(paths[2], encoding='utf-8').read().splitlines()
    head = lines[0].split('\t')
    src = dict(stamp=stamp, nx=nx, ny=ny, spacing=float(rest.split(' ')[0]),
               h=np.fromfile(paths[1], dtype='<f4').reshape(ny, nx),
               entities=[dict(zip(head, l.split('\t'))) for l in lines[1:]],
               levels=scene_levels(xp) if xp else None)
    nav = nmg.read(rnm.read(np_), prefixed=False) if np_ else None
    src['has_nav'] = nav is not None
    save(src, nav)
    src['nav'] = nav if with_nav else None
    return src


def walled_interior(nav, passage_ids, people):
    """(centre, radius) of the region a settlement's gates shut off: with the gate passage faces removed, of the
    regions touching them the one holding most of the people if that is decisive, else of the two largest the one
    staying closer to the gate (the other is the land around, out to the scene edge). None if the gates don't split
    the navmesh."""
    r = _interior_region(nav, passage_ids, people)
    if r is None:
        return None
    F, lab, inner, cen = r
    pts = cen[lab == inner][:, :2]
    box = (pts.min(0) + pts.max(0)) / 2
    c = pts[np.argmin(np.hypot(*(pts - box).T))]   # an interior face, not just the box middle (an L-shaped bailey)
    return (c.tolist(), float(np.hypot(*(pts - c).T).max()))


def walled_interior_faces(nav, passage_ids, people):
    """The faces of the walled interior (walled_interior's region) as vertex tuples, or None if the gates don't split
    the navmesh. Native siege AI's "inside the castle" test is face id % 10 == 1: authored faces just outside the
    walls carry such ids too, and only these keep them in the world bake."""
    r = _interior_region(nav, passage_ids, people)
    if r is None:
        return None
    F, lab, inner, _ = r
    return {tuple(F[k]['verts']) for k in range(len(F)) if lab[k] == inner}


def _interior_region(nav, passage_ids, people):
    from collections import defaultdict, deque, Counter
    V = np.array(nav.vertices)
    F = [f for f in nav.faces if f['ints'][2] < 100 or f['ints'][2] in passage_ids]
    ids = [f['ints'][2] for f in F]
    cen = np.array([V[f['verts']].mean(0) for f in F])
    edge = defaultdict(list)
    for k, f in enumerate(F):
        n = len(f['verts'])
        for a in range(n):
            edge[tuple(sorted((f['verts'][a], f['verts'][(a + 1) % n])))].append(k)
    adj = defaultdict(set)
    for ks in edge.values():
        for a in ks:
            adj[a].update(b for b in ks if b != a)
    lab = -np.ones(len(F), int); n_lab = 0
    for s0 in range(len(F)):
        if lab[s0] >= 0 or ids[s0] in passage_ids:
            continue
        q = deque([s0]); lab[s0] = n_lab
        while q:
            x = q.popleft()
            for y in adj[x]:
                if lab[y] < 0 and ids[y] not in passage_ids:
                    lab[y] = n_lab; q.append(y)
        n_lab += 1
    sizes = Counter(lab[lab >= 0])
    touching = [r for r in {lab[y] for k in range(len(F)) if ids[k] in passage_ids for y in adj[k] if lab[y] >= 0} if sizes[r] >= 100]
    if len(touching) < 2:
        return None
    touching.sort(key=lambda r: -sizes[r])
    a, b = touching[0], touching[1]
    pc = Counter(lab[int(np.argmin(np.hypot(cen[:, 0] - x, cen[:, 1] - y)))] for x, y in people) if len(people) else Counter()
    if pc[a] + pc[b] >= 10 and max(pc[a], pc[b]) >= 0.8 * (pc[a] + pc[b]):
        inner = a if pc[a] > pc[b] else b
    else:
        # The land outside runs to the edge of the scene; the interior stays close to its gate.
        gate = cen[[k for k in range(len(F)) if ids[k] in passage_ids]][:, :2].mean(0)
        reach = lambda r: float(np.hypot(*(cen[lab == r][:, :2] - gate).T).max())
        inner = a if reach(a) < reach(b) else b
    return F, lab, inner, cen


def _cache_update(scene, **values):
    import pickle
    cp = os.path.join(CACHE_DIR, scene + '.src.pkl')
    try:
        with open(cp, 'rb') as fh:
            cached = pickle.load(fh)
        cached.update(values)
        with open(cp, 'wb') as fh:
            pickle.dump(cached, fh, protocol=pickle.HIGHEST_PROTOCOL)
    except Exception:
        pass


class Settlement:
    def __init__(self, sid, name, kind, scene, pos, gate, harvest_dir, scene_obj_dirs, nmg, rnm):
        self.id, self.name, self.kind, self.scene = sid, name, kind, scene
        self.pos_map = pos
        self.gate_map = gate
        src = _scene_sources(scene, harvest_dir, scene_obj_dirs, nmg, rnm)
        self.nx, self.ny, self.spacing = src['nx'], src['ny'], src['spacing']
        self.h = src['h']
        # The scene's own water level (harvest summary.txt): a coastal scene -- a harbour town, a fjord, a shipyard --
        # is levelled so its water meets the world's sea (apply_terrain, when the build sets world_sea).
        self.water = None
        try:
            for line in open(os.path.join(harvest_dir, 'summary.txt'), encoding='utf-8'):
                if line.startswith('water_level='):
                    self.water = float(line.split('=', 1)[1])
        except (OSError, ValueError):
            pass
        self.entities = src['entities']
        # Authored navmesh -> centre and footprint.
        civ = siege = lambda m: True
        self.variant_dropped = 0
        self.gate_ids = []
        if src['levels'] is not None:
            bits, masks, gates = src['levels']
            civ, siege = variant_filter(bits, variant_for(sid, 'civilian')), variant_filter(bits, variant_for(sid, 'siege'))
            if kind == 'hideout':
                civ = siege = hideout_filter(bits)
            # Root props are tagged with the variants they belong to: c = peacetime, s = siege, cs = both; props of
            # neither (other wall levels, sally-out sets) are dropped.
            n0 = len(self.entities)
            kept = []
            for e in self.entities:
                if e.get('parent_is_root') == '1':
                    m = masks.get((e.get('prefab') or e.get('name', ''), tuple(round(float(e[c]), 1) for c in ('ox', 'oy', 'oz'))), -1)
                    e['variant'] = ('c' if civ(m) else '') + ('s' if siege(m) else '')
                    if not e['variant']:
                        continue
                    if kind == 'hideout':
                        e['variant'] = hideout_variant(' '.join(e.get(c) or '' for c in ('prefab', 'name', 'meshes')))
                kept.append(e)
            self.entities = kept
            self.variant_dropped = n0 - len(self.entities)
            self.gate_ids = sorted({(a, b) for m, a, b in gates if siege(m) and a >= 0})
        self._nav_scene = scene if src['has_nav'] else None
        self._siege = siege
        # The settlement proper: for a walled one, the region its gates shut off (the scene's navmesh also covers
        # the fields around it); otherwise where its people are (townsfolk / merchant / guard spawn points). The
        # footprint must contain all of it, or the bridge to the countryside lands inside the walls.
        people = np.array([(float(e['ox']), float(e['oy'])) for e in self.entities if e.get('parent_is_root') == '1' and
                           (e.get('prefab') or '').startswith(('sp_npc', 'sp_merchant', 'sp_notable', 'sp_guard', 'sp_shop',
                                                               'sp_customer', 'sp_tavern', 'sp_villager', 'sp_common'))])
        self.people = people
        # The parsed sources' stamp (file names, sizes, mtimes; not their folders, so a shadow module's build and the
        # deployed module's share products): what the build cache keys a settlement's scene by.
        self.scene_stamp = [(os.path.basename(p), size, mtime) for p, size, mtime in src['stamp']]
        # The interior and the navmesh box below are kept in the scene's cache (None too: the navmesh, ~200 MB parsed,
        # is then not loaded at all).
        inner = src.get('interior')
        if 'interior' not in src and self.gate_ids and self.nav is not None:
            inner = walled_interior(self.nav, {a for a, _ in self.gate_ids}, people)
            src['interior'] = inner
            _cache_update(scene, interior=inner)
        if inner is not None:
            self.center, self.radius = np.array(inner[0]), float(min(max(inner[1] + 30.0, 80.0), 420.0))
        elif len(people) >= 10:
            self.center = np.median(people, axis=0)
            spread = float(np.percentile(np.hypot(*(people - self.center).T), 95))
            self.radius = float(min(max(spread + 70.0, 80.0), 360.0))
        elif self._nav_scene is not None and self._nav_box(src) is not None:
            # No people: where the navmesh is dense, the 5th-95th percentile box to ignore outliers.
            lo, hi = self._nav_box(src)
            self.center = (lo + hi) / 2
            self.radius = float(min(max((hi - lo).max() / 2, 80.0), 360.0))
        else:
            self.center = np.array([self.nx * self.spacing / 2, self.ny * self.spacing / 2])
            self.radius = 150.0
        if kind == 'hideout':
            self.radius = min(self.radius, HIDEOUT_RADIUS)
        if kind == 'village' and inner is None:
            # Unwalled: the houses, not every far field (the farmers' spawn points spread a village to 250-360 m,
            # and at that size only 29 of 273 villages fit beside the towns and castles).
            self.radius = min(self.radius, VILLAGE_RADIUS)
        # Scene gate: the outer gate entity, else any gate reference.
        gates = [e for e in self.entities if 'outer_gate' in e.get('tags', '')] or \
                [e for e in self.entities if 'gate' in e.get('tags', '').split()]
        self.scene_gate = np.array([float(gates[0]['ox']), float(gates[0]['oy'])]) if gates else None

    def _nav_box(self, src):
        """The 5th and 95th percentile corners of the navmesh's vertices (None: no vertices), kept in the scene's cache."""
        if 'nav_box' not in src:
            box = None
            if self.nav is not None and self.nav.vertices:
                v = np.array(self.nav.vertices, dtype=np.float64)
                box = (np.percentile(v[:, :2], 5, axis=0), np.percentile(v[:, :2], 95, axis=0))
            src['nav_box'] = box
            _cache_update(self.scene, nav_box=box)
        return src['nav_box']

    @property
    def nav(self):
        """The authored navmesh (siege variant, read-only, shared with other settlements of the scene), or None."""
        return _scene_nav(self._nav_scene, self._siege) if self._nav_scene is not None else None

    def place(self, scale):
        self.world = np.array(self.pos_map) * scale
        if self.scene_gate is not None and self.gate_map is not None:
            a_scene = math.atan2(*(self.scene_gate - self.center)[::-1])
            a_map = math.atan2(*(np.array(self.gate_map) - np.array(self.pos_map))[::-1])
            self.theta = a_map - a_scene
        else:
            self.theta = 0.0
        self.R = _rot(self.theta)
        self.Rinv = _rot(-self.theta)
        if self.scene_gate is not None:
            gx, gy = self.to_world(self.scene_gate[0], self.scene_gate[1])
            self.gate_world = (float(gx), float(gy))
        else:
            d = np.array(self.gate_map) - np.array(self.pos_map) if self.gate_map else np.array([0.0, -1.0])
            d = d / (np.linalg.norm(d) or 1.0)
            self.gate_world = (float(self.world[0] + d[0] * self.radius), float(self.world[1] + d[1] * self.radius))

    def outer_at_scene(self, sx, sy, level=False):
        """How far this settlement's own ground reaches in the direction of scene point(s) (sx, sy): per-direction
        `outer_dir` (set_surroundings) -- the scene's gentle land, stopping before its border banks -- else `outer`.
        level: the reach before CLIFF_BACKING (what apply_terrain levels the settlement by)."""
        od = getattr(self, 'outer_dir_level', None) if level else None
        if od is None:
            od = getattr(self, 'outer_dir', None)
        if od is None:
            return np.full(np.shape(sx), getattr(self, 'outer', self.radius), dtype=np.float64)
        return self.reach_at(od, sx, sy)

    def reach_at(self, od, sx, sy):
        """A per-direction reach array `od` (scene frame) at scene point(s) (sx, sy), as outer_at_scene reads its own."""
        ang = np.mod(np.arctan2(np.asarray(sy) - self.center[1], np.asarray(sx) - self.center[0]), 2 * np.pi)
        return np.interp(ang, np.linspace(0, 2 * np.pi, len(od) + 1), np.append(od, od[0]))

    def to_scene(self, wx, wy):
        d = np.stack([wx - self.world[0], wy - self.world[1]], -1) @ self.Rinv.T
        return self.center[0] + d[..., 0], self.center[1] + d[..., 1]

    def to_world(self, sx, sy):
        d = np.stack([np.asarray(sx) - self.center[0], np.asarray(sy) - self.center[1]], -1) @ self.R.T
        return self.world[0] + d[..., 0], self.world[1] + d[..., 1]

    def scene_height_robust(self, sx, sy, r=4.0):
        """The scene's ground at a world grid vertex: the median of a 3 x 3 patch of samples r m apart. A single sample
        hits the scene's narrow 1 m features (a cellar hole, a pinnacle under a rock) and the 12.7 m world grid turned
        them into pits and pyramids tens of metres wide (playtest 2, Epicrotea)."""
        sx, sy = np.asarray(sx, dtype=np.float64), np.asarray(sy, dtype=np.float64)
        s = np.stack([self.scene_height(sx + dx, sy + dy) for dx in (-r, 0.0, r) for dy in (-r, 0.0, r)])
        return np.median(s, axis=0)

    def scene_height(self, sx, sy):
        xs = np.clip(np.asarray(sx) / self.spacing, 0, self.nx - 1.001); ys = np.clip(np.asarray(sy) / self.spacing, 0, self.ny - 1.001)
        x0 = xs.astype(int); y0 = ys.astype(int); tx = xs - x0; ty = ys - y0
        h = self.h
        return ((h[y0, x0] * (1 - tx) + h[y0, x0 + 1] * tx) * (1 - ty) + (h[y0 + 1, x0] * (1 - tx) + h[y0 + 1, x0 + 1] * tx) * ty)


def scene_obj_dirs_for(game_modules, naval=False):
    """Where settlement scenes live: the vanilla modules, and the War Sails DLC's own scenes (Nord towns, castles,
    villages, shipyards) when building with it. A scene in both would come from the first listed."""
    return [os.path.join(game_modules, m, 'SceneObj') for m in (('NavalDLC',) if naval else ()) + ('SandBoxCore', 'SandBox', 'Native')]


def _kind(s):
    comps = s.find('Components')
    if comps is None:
        return None
    town = comps.find('Town')
    return 'castle' if town is not None and town.get('is_castle') == 'true' else \
           'town' if town is not None else 'village' if comps.find('Village') is not None else None


def _location_scene(s, ids):
    locs = s.find('Locations')
    for l in (locs if locs is not None else []):
        if l.get('id') in ids:
            return l.get('scene_name') or l.get('scene_name_1')
    return None


def _xy(s, key):
    return (float(s.get(key + 'X')), float(s.get(key + 'Y'))) if s.get(key + 'X') else None


def naval_to_base(base_root, naval_root, k=6):
    """War Sails moves the campaign map: its Main_map is enlarged and reworked (shared settlements move 90-150 map
    units, unevenly -- no global warp fits better than ~40 units rms) and adds Nordvyg in the north. The open world is
    built on the base map, so a DLC-only settlement is placed relative to its k nearest shared towns/castles/villages
    (the distance-weighted mean of their shifts), which keeps its place relative to its neighbours. Returns
    f(x, y) -> base map (x, y). Hideouts are left out of the fit: the DLC moved them arbitrarily."""
    def pts(root):
        return {s.get('id'): _xy(s, 'pos') for s in root.iter('Settlement')
                if s.get('posX') and _kind(s) is not None}
    b, n = pts(base_root), pts(naval_root)
    common = [i for i in b if i in n]
    B = np.array([b[i] for i in common]); N = np.array([n[i] for i in common])

    def f(x, y):
        d = np.hypot(N[:, 0] - x, N[:, 1] - y)
        idx = np.argsort(d)[:k]
        shift = np.average(N[idx] - B[idx], axis=0, weights=1.0 / (d[idx] + 5.0))
        return float(x - shift[0]), float(y - shift[1])
    return f


def load(game_modules, module_dir, scale, scene_obj_dirs, nmg, rnm, only=None, naval=False, naval_positions='base', ports=False,
         hideouts=False):
    """All settlements whose centre scene was harvested into module_dir/harvest.

    naval: the War Sails DLC's settlement list (NavalDLC/ModuleData/settlements.xml: Nordvyg's 4 towns, 9 castles and
    their villages, and the DLC's own choice of scene for shared settlements, e.g. the *_navalraid villages).
    naval_positions: 'base' (the open world is built on the base campaign map: shared settlements keep their base
    positions, DLC-only ones are placed by naval_to_base) or 'dlc' (the DLC map's own positions, for a world built from
    the DLC's Main_map). ports: also each settlement's port (its 'port' location scene, a shipyard) at its port_pos, as
    a settlement of kind 'port' with id <settlement>_port. hideouts: also the bandit hideout spots (kind 'hideout', the
    scene of their 'hideout_center' location), at their own positions (the DLC moved them: no base-map shift)."""
    out = []
    base_root = ET.parse(os.path.join(game_modules, 'SandBox', 'ModuleData', 'settlements.xml')).getroot()
    root, to_base, base_pos = base_root, None, {}
    if naval:
        root = ET.parse(os.path.join(game_modules, 'NavalDLC', 'ModuleData', 'settlements.xml')).getroot()
        if naval_positions == 'base':
            to_base = naval_to_base(base_root, root)
            base_pos = {s.get('id'): _xy(s, 'pos') for s in base_root.iter('Settlement') if s.get('posX')}

    def harvested(scene):
        hd = os.path.join(module_dir, 'harvest', scene)
        return hd if os.path.exists(os.path.join(hd, 'entities.tsv')) else None

    for s in root.iter('Settlement'):
        kind = _kind(s)
        if hideouts and kind is None and s.find('Components') is not None and s.find('Components').find('Hideout') is not None:
            if s.get('posX') and not (only and s.get('id') not in only):
                scene = _location_scene(s, ('hideout_center',))
                hd = harvested(scene) if scene else None
                if hd:
                    pos = _xy(s, 'pos')
                    pos = to_base(*pos) if to_base is not None else pos
                    st = Settlement(s.get('id'), s.get('name'), 'hideout', scene, pos, None, hd, scene_obj_dirs, nmg, rnm)
                    st.place(scale)
                    out.append(st)
            continue
        if kind is None or not s.get('posX') or (only and s.get('id') not in only):
            continue
        pos, gate, port = _xy(s, 'pos'), _xy(s, 'gate_pos'), _xy(s, 'port_pos')
        if to_base is not None:
            # Base-map frame: the settlement's own base position if it has one, else the warped DLC position; gate and
            # port keep their offsets from the settlement.
            bp = base_pos.get(s.get('id')) or to_base(*pos)
            gate = (gate[0] - pos[0] + bp[0], gate[1] - pos[1] + bp[1]) if gate else None
            port = (port[0] - pos[0] + bp[0], port[1] - pos[1] + bp[1]) if port else None
            pos = bp
        scene = _location_scene(s, ('center', 'village_center'))
        hd = harvested(scene) if scene else None
        if hd:
            st = Settlement(s.get('id'), s.get('name'), kind, scene, pos, gate, hd, scene_obj_dirs, nmg, rnm)
            st.place(scale)
            out.append(st)
        port_scene = _location_scene(s, ('port',)) if ports and port else None
        phd = harvested(port_scene) if port_scene else None
        if phd:
            # The port faces away from its settlement (its 'gate' is the side towards the town).
            st = Settlement(s.get('id') + '_port', s.get('name'), 'port', port_scene, port, pos, phd, scene_obj_dirs, nmg, rnm)
            st.place(scale)
            out.append(st)
    return out


CARVE_MAX = 3.0    # m a settlement's channel may be cut into the world's ground (water_fill.MAX_CUT)
PLANE_HALF = 0.5   # m: half the side of the native water_plane mesh (editor_plane_high) at scale 1: it is 1 m square
# (its world box equals its scale, measured in game 2026-10-19; at 1.0 every plane was half its size, so settlement water
# and the water fill showed as separate squares with dry ground between them)


def connected(mask, seed):
    """The cells of mask 4-connected (through mask) to the seed cells."""
    out = seed & mask
    while True:
        g = out.copy()
        g[1:, :] |= out[:-1, :]; g[:-1, :] |= out[1:, :]; g[:, 1:] |= out[:, :-1]; g[:, :-1] |= out[:, 1:]
        g &= mask
        if (g == out).all():
            return out
        out = g


WATER_LOG = {}   # settlement id -> why it has no planes, or what it kept (water_plane; the builder prints towns and castles)


def water_plane(st, world_height, step=4.0, tile=32.0, min_wet=0.15, max_spill=0.10):
    """Settlement water (RIVERS_DESIGN V2a): an inland settlement's own rivers, moats and ponds lie below its scene's
    water level, which only the native scene's global water filled; in the world they are dry hollows. Local water
    planes (the native water_plane + water_body, as battle scenes use) at the scene's water level (+ dz): tile x tile m
    squares over the settlement's own ground that are at least min_wet under water, each kept only where at most
    max_spill of it lies over dry world ground lower than the water (where the plane would show), merged into runs
    along x. Returns None (no own water; coastal or ports: the sea fills it) or dict(planes [(cx, cy, sx, sy)] scene
    frame, z, wet (share of own ground), dropped (tiles left out for spill))."""
    if getattr(st, 'water', None) is None or st.water < -50 or getattr(st, 'coastal', False) or st.kind in ('hideout', 'port'):
        WATER_LOG[st.id] = 'no own water (none, coastal, hideout or port)'
        return None
    k = int(tile / step)
    nx_, ny_ = int((st.nx - 1) * st.spacing / tile), int((st.ny - 1) * st.spacing / tile)
    gx, gy = np.meshgrid(np.arange(nx_ * k) * step + step / 2, np.arange(ny_ * k) * step + step / 2)
    own = np.hypot(gx - st.center[0], gy - st.center[1]) <= st.outer_at_scene(gx, gy)
    if not own.any():
        return None
    # Wet: under the water (at most 10 m) and joined through wet ground to the water outside the walled interior --
    # native's global water. A radius alone left Epicrotea's gate channel dry (87 m from the centre, outside the gate
    # 76 m out; playtest 2026-10-24); pits under the town's buildings (playtest 2) stay dry, joined to nothing.
    sh_ = st.scene_height(gx, gy)
    wet0 = own & (sh_ < st.water) & (sh_ > st.water - 10.0)
    wet = connected(wet0, wet0 & (np.hypot(gx - st.center[0], gy - st.center[1]) > st.radius - 30.0))
    share = float(wet.sum()) / float(own.sum())
    if share < 0.01:
        WATER_LOG[st.id] = f'wet {share:.3f} of its own ground (under 1%; {int(wet0.sum())} cells under the water, {int(wet.sum())} joined)'
        return None
    W = st.water + st.dz
    wx, wy = st.to_world(gx, gy)
    # Ground within carve_water's reach of the wet ground is meant to be under the water (the channel widened to a grid
    # cell): only lower ground beyond that counts as spill.
    near = wet.copy()
    for _ in range(2):
        g = near.copy()
        g[1:, :] |= near[:-1, :]; g[:-1, :] |= near[1:, :]; g[:, 1:] |= near[:, :-1]; g[:, :-1] |= near[:, 1:]
        near = g
    # Spill: over the ground the player sees -- the scene's own (+ dz) on the own ground (the fine heights near the
    # player are exactly that), the world's beyond it.
    seen = np.where(own, sh_ + st.dz, world_height(wx, wy))
    low = (seen < W - 0.05) & ~near
    tw = wet.reshape(ny_, k, nx_, k).mean(axis=(1, 3))
    ts = low.reshape(ny_, k, nx_, k).mean(axis=(1, 3))
    keep = (tw >= min_wet) & (ts <= max_spill)
    dropped = int(((tw >= min_wet) & ~keep).sum())
    planes = []
    for r in range(ny_):
        c = 0
        while c < nx_:
            if not keep[r, c]:
                c += 1
                continue
            c1 = c
            while c1 + 1 < nx_ and keep[r, c1 + 1]:
                c1 += 1
            planes.append(((c + c1 + 1) * tile / 2, (r + 0.5) * tile, (c1 - c + 1) * tile, tile))
            c = c1 + 1
    WATER_LOG[st.id] = f'wet {share:.3f}; {len(planes)} plane runs, {dropped} wet tiles dropped for spill'
    if not planes:
        return None
    return dict(planes=planes, z=float(st.water), wet=share, dropped=dropped)


BOAT_PREFABS = re.compile(r'^(ship_[a-z]|ship_fishing|fishing_boat|dromon|longship|rowboat)$', re.I)
BOAT_WET = 9.0   # m round a natively afloat boat's origin that carve_water treats as wet
BOAT_COAST_MAX = 15.0   # m a settlement's level may move to put its boats' water on the sea


def afloat_boats(st):
    """Scene (x, y) of the settlement's boat hulls that float on its own water natively (hull origin -2.5..+1.5 m about it:
    the naval audit's band)."""
    if getattr(st, 'water', None) is None or st.water < -50:
        return []
    return [(float(e['ox']), float(e['oy'])) for e in (st.entities or []) if BOAT_PREFABS.match(e.get('prefab') or '')
            and -2.5 <= float(e['oz']) - st.water <= 1.5]


def carve_water(st, wx, wy, hz, reach=6.0, depth=1.0, bank=0.4, deep_out=None):
    """Settlement water's channels in the world's ground (RIVERS_DESIGN V2a, playtest 1): the scene's rivers and moats
    are often narrower than the world's 12.7 m height grid, so on it they were dry dips at single vertices and the
    water showed in patches. In place on hz (world heights at wx, wy), inside the settlement's own ground only: a vertex
    on the scene's wet ground is lowered to at least `depth` m under the water, one within `reach` m of it to `bank` m
    under, so each channel is at least a grid cell wide and continuous. Returns the vertices lowered."""
    if getattr(st, 'water', None) is None or st.water < -50:
        return 0
    harbour_only = getattr(st, 'coastal', False) or st.kind in ('hideout', 'port')   # their water is the sea: boats' floor only
    if harbour_only and not afloat_boats(st):
        return 0
    sx, sy = st.to_scene(wx, wy)
    dc = np.hypot(sx - st.center[0], sy - st.center[1])
    own = dc <= st.outer_at_scene(sx, sy)
    if not own.any():
        return 0
    W = st.water + st.dz
    # Only rivers and moats: shallow wet ground (at most 10 m under the water) outside the walled interior. The scene's
    # ground under the town also dips below its water level where buildings hide it; widening those into channels (a
    # 6 m bank rule) opened a pit in Epicrotea and laid planes over dry flats (playtest 2), so there is no widening.
    sh = st.scene_height_robust(sx, sy)
    wet_here = own & (sh < st.water) & (sh > st.water - 10.0) & (dc > st.radius - 30.0) & (not harbour_only)
    # Natively afloat boats mark water too: at a harbour's edge the robust ground under a boat can sit above the
    # water (town_B5's four ship_e stood 2-34 m off its fill plane, naval audit 2026-10-21). Their footprint is wet.
    for bx, by in afloat_boats(st):
        wet_here |= own & (np.hypot(sx - bx, sy - by) <= BOAT_WET)
    # A wet vertex whose world ground stands far above the water is not water in the world (the scene's channel was
    # narrower than the grid, or its ground was eased): carving it cut a one-vertex trench 15 m deep through
    # Epicrotea's plateau, which read as a faceted pit (after-snaps 2026-10-19, (25440, 25770)). water_fill's
    # MAX_CUT rule, applied before it.
    wet_here &= hz <= W - depth + CARVE_MAX
    before = hz.copy()
    hz[wet_here] = np.minimum(hz[wet_here], W - depth)
    if deep_out is not None:   # water over 0.8 m deep here: no walkable grid navmesh (people waded through rivers)
        deep_out |= own & (sh < st.water) & (dc > st.radius - 30.0) & (hz < W - 0.8)
    return int((hz < before - 1e-3).sum())


def water_plane_xml(wp):
    """The planes as baked child entities of the settlement's group (scene frame)."""
    return ''.join(
        f'<game_entity prefab="water_plane"><transform position="{cx:.3f}, {cy:.3f}, {wp["z"]:.3f}" '
        f'rotation_euler="0.000, 0.000, 0.000" scale="{sx / (2 * PLANE_HALF):.3f}, {sy / (2 * PLANE_HALF):.3f}, 1.000"/>'
        '<physics shape=""><body_flags/></physics><components><meta_mesh_component><mesh name="editor_plane_high" '
        'material="wat_canal_clear_2" argument="10.000, 0.130, 0.420, 0.900" argument2="6.000, 0.180, 0.140, 0.090"/>'
        '</meta_mesh_component></components><scripts><script name="water_body"><variables>'
        '<variable name="Water Prefab" value="Clear Puddle"/></variables></script></scripts>'
        '<tags><tag name="cwe_cs"/><tag name="cwe_water"/></tags></game_entity>' for cx, cy, sx, sy in wp['planes'])


def orient_hideout(st, world_height, angles=36, ring=None):
    """A hideout has no gate and no rotation in the campaign data: turn it to the angle whose border ring (its own
    scene's heights around the camp, levelled) best matches the world's ground there, so the cliffs and gullies run on
    into the land around it. world_height(x, y) -> world heights. Returns the rms mismatch in metres."""
    r = ring or st.radius + 40.0
    a = np.linspace(0, 2 * np.pi, 72, endpoint=False)
    sx, sy = st.center[0] + r * np.cos(a), st.center[1] + r * np.sin(a)
    ok = (sx > 0) & (sy > 0) & (sx < (st.nx - 1) * st.spacing) & (sy < (st.ny - 1) * st.spacing)
    hs = st.scene_height(sx[ok], sy[ok])
    hs = hs - np.median(hs)
    best = (np.inf, 0.0)
    for th in np.linspace(0, 2 * np.pi, angles, endpoint=False):
        R = _rot(th)
        d = np.stack([sx[ok] - st.center[0], sy[ok] - st.center[1]], -1) @ R.T
        hw = world_height(st.world[0] + d[:, 0], st.world[1] + d[:, 1])
        err = float(np.sqrt(np.mean((hs - (hw - np.median(hw))) ** 2)))
        if err < best[0]:
            best = (err, float(th))
    st.theta = best[1]
    st.R, st.Rinv = _rot(st.theta), _rot(-st.theta)
    gx, gy = st.to_world(st.center[0], st.center[1] - st.radius)
    st.gate_world = (float(gx), float(gy))
    return best[0]


OUTER_CAP = {'town': 700.0, 'castle': 500.0, 'village': 350.0, 'hideout': 300.0}


_EXTENT = {}   # (scene, centre) -> the authored navmesh's 95th percentile reach; also on disk (extents.json)


def _nav_reach(st):
    """The 95th percentile distance of the scene's authored navmesh vertices from the centre (None: no navmesh).
    Each call used to load the scene's parsed navmesh (~200 MB, only 3 kept): relax and set_surroundings asked for
    all 568 settlements, ~1,100 loads for ~110 scenes, the bulk of the builder's 12.5 min settlement step. Memoised
    per scene and centre, on disk keyed by the scene cache's mtime."""
    import json
    cp = os.path.join(CACHE_DIR, st.scene + '.src.pkl')
    key = f'{st.scene}|{st.center[0]:.3f},{st.center[1]:.3f}|{os.path.getmtime(cp) if os.path.exists(cp) else 0:.0f}'
    if not _EXTENT:
        try:
            _EXTENT.update(json.load(open(os.path.join(CACHE_DIR, 'extents.json'), encoding='utf-8')))
        except (OSError, ValueError):
            _EXTENT[''] = None
    if key not in _EXTENT:
        r = None
        if st.nav is not None and st.nav.vertices:
            v = np.array(st.nav.vertices, dtype=np.float64)[:, :2]
            r = float(np.percentile(np.hypot(*(v - st.center).T), 95))
        _EXTENT[key] = r
        try:
            with open(os.path.join(CACHE_DIR, 'extents.json'), 'w', encoding='utf-8') as fh:
                json.dump(_EXTENT, fh)
        except OSError:
            pass
    return _EXTENT[key]


def scene_extent(st):
    """How far the settlement's own scene reaches from its centre: where its authored navmesh (the playable area)
    reaches, 95th percentile, capped per kind -- at least the walled interior."""
    r = _nav_reach(st)
    extent = st.radius if r is None else r
    return min(max(extent, st.radius), OUTER_CAP.get(st.kind, 300.0))


def relax(settlements, blend=150.0, iterations=300):
    """Eases crowded settlements apart so each has room for its whole native scene plus a blend ring: pairs closer
    than extent_i + extent_j + blend are pushed apart along the line between them (towns move least, villages
    most). Far-apart settlements and the overall map layout are untouched. Returns {id: (dx, dy)} offsets."""
    weight = {'town': 0.25, 'castle': 0.5, 'village': 1.0}
    ext = np.array([scene_extent(st) for st in settlements])
    # A city (city_build.prepare: st.city_radius) keeps its districts' ground clear: its extent is the city's, except
    # against ports (place_ports puts those on the coast after this; a city's harbour quarter meets its own port).
    cext = np.array([max(e, float(getattr(st, 'city_radius', 0.0) or 0.0)) for e, st in zip(ext, settlements)])
    port = np.array([st.kind == 'port' for st in settlements])
    cities = bool((cext > ext).any())
    w = np.array([weight.get(st.kind, 1.0) for st in settlements])
    pos = np.array([st.world for st in settlements], dtype=np.float64)
    start = pos.copy()
    for _ in range(iterations):
        moved = 0.0
        d = pos[:, None, :] - pos[None, :, :]
        dist = np.hypot(d[..., 0], d[..., 1])
        if cities:
            need = np.where(port[:, None] | port[None, :], ext[:, None] + ext[None, :], cext[:, None] + cext[None, :]) + blend
        else:
            need = ext[:, None] + ext[None, :] + blend   # without --cities: exactly as before
        np.fill_diagonal(dist, np.inf)
        over = np.maximum(need - dist, 0.0)
        if not over.any():
            break
        unit = d / np.maximum(dist, 1e-6)[..., None]
        share = w[:, None] / (w[:, None] + w[None, :])
        push = (unit * (over * share)[..., None]).sum(axis=1)
        pos += push * 0.5
        moved = float(np.abs(push).max())
        if moved < 0.5:
            break
    offsets = {}
    for st, p0, p1 in zip(settlements, start, pos):
        dx, dy = float(p1[0] - p0[0]), float(p1[1] - p0[1])
        st.world = p1.copy()
        st.gate_world = (st.gate_world[0] + dx, st.gate_world[1] + dy)
        offsets[st.id] = (dx, dy)
    return offsets


PORT_SEA_MASK = None   # --port-sea-from-map: (place_ports' seamask, spacing, cx0, cy0) for apply_terrain's coastal test


def place_ports(settlements, seamask, sp, cx0, cy0, offsets, spacing=40.0, reach=800.0, step=25.0, leash=150.0, log=print):
    """Ports onto their coast, after relax (2026-10-21): relax pushes a port 270-520 m off its campaign spot (its
    footprint overlaps its town's), some inland (EW6_port, N4_port, EW1_port) and 17 onto islets of quay with water all
    round (naval lane). Each port is shifted, within `reach` m on a `step` m grid, to where its scene's own wet and dry
    ground (scene height under / over its water level) best lands on the world's sea and land (seamask: the sea as
    coast_fix will make it -- the campaign's sea faces, and low ground the campaign does not call land -- on the height
    grid, spacing sp), keeping every footprint `spacing` m clear of the others (the build's placement rule) and no more
    than `leash` m further from its town than relax left it; small moves preferred. Rotation unchanged. Updates world,
    gate_world and offsets in place; returns {id: (shift m, match before, match after)}."""
    others = [o for o in settlements if o.kind != 'port']
    ports = [t for t in settlements if t.kind == 'port' and getattr(t, 'water', None) is not None and t.water > -50]
    ny_, nx_ = seamask.shape
    town_of = {o.id: o for o in settlements}

    def sea_at(wx, wy):
        j = np.clip(np.round((wx - cx0) / sp).astype(int), 0, nx_ - 1); i = np.clip(np.round((wy - cy0) / sp).astype(int), 0, ny_ - 1)
        return seamask[i, j]
    moved = {}
    k = int(reach // step)
    grid = np.array([(a * step, b * step) for a in range(-k, k + 1) for b in range(-k, k + 1) if math.hypot(a, b) * step <= reach])
    for t in ports:
        r = t.radius
        gx, gy = np.meshgrid(np.arange(-r, r + 1, 8.0), np.arange(-r, r + 1, 8.0))
        keep = np.hypot(gx, gy) <= r
        sx = t.center[0] + gx[keep]; sy = t.center[1] + gy[keep]
        wet = t.scene_height(sx, sy) < t.water
        if wet.all() or not wet.any():
            continue
        wx0, wy0 = t.to_world(sx, sy)
        pos = np.array([o.world for o in settlements if o is not t], dtype=np.float64)
        rad = np.array([o.radius for o in settlements if o is not t], dtype=np.float64)
        town = town_of.get(t.id[:-len('_port')]) if t.id.endswith('_port') else None
        d_town = math.hypot(t.world[0] - town.world[0], t.world[1] - town.world[1]) if town is not None else None
        best, best_v, here = -1.0, (0.0, 0.0), None
        ox_, oy_ = offsets.get(t.id, (0.0, 0.0))
        camp = (t.world[0] - ox_, t.world[1] - oy_)
        for vx, vy in grid:
            c = np.array(t.world) + (vx, vy)
            if d_town is not None and math.hypot(c[0] - town.world[0], c[1] - town.world[1]) > d_town + leash:
                continue
            if len(pos) and (np.hypot(pos[:, 0] - c[0], pos[:, 1] - c[1]) <= t.radius + rad + 2 * spacing).any() and (vx, vy) != (0.0, 0.0):
                continue
            score = float((sea_at(wx0 + vx, wy0 + vy) == wet).mean())
            if (vx, vy) == (0.0, 0.0):
                here = score
            # nearest to the campaign's port position (where relax found it, less its relax offset)
            val = score - 0.15 * math.hypot(c[0] - camp[0], c[1] - camp[1]) / reach
            if val > best:
                best, best_v = val, (float(vx), float(vy))
        if here is None or best_v == (0.0, 0.0) or best - here < 0.05:
            continue
        vx, vy = best_v
        t.world = np.array(t.world, dtype=np.float64) + (vx, vy)
        t.gate_world = (t.gate_world[0] + vx, t.gate_world[1] + vy)
        dx, dy = offsets.get(t.id, (0.0, 0.0))
        offsets[t.id] = (dx + vx, dy + vy)
        moved[t.id] = (math.hypot(vx, vy), here, float((sea_at(wx0 + vx, wy0 + vy) == wet).mean()))
    if moved:
        log(f'ports placed on their coast: {len(moved)} moved; ' + ', '.join(f'{k_} {d:.0f} m (match {a:.2f} -> {b:.2f})' for k_, (d, a, b) in sorted(moved.items())))
    return moved


def ease_hideouts(hideouts, fixed, blend=80.0, iterations=300):
    """Hideouts eased out of the way of the already placed (relaxed) settlements, which never move: a hideout closer
    than its scene extent + the settlement's + blend is pushed away (relax had put 3 villages on hideout spots);
    hideouts crowding each other share the move. Returns {id: (dx, dy)}."""
    if not hideouts:
        return {}
    eh = np.array([scene_extent(h) for h in hideouts])
    ef = np.array([scene_extent(t) for t in fixed]) if fixed else np.zeros(0)
    pf = np.array([t.world for t in fixed], dtype=np.float64) if fixed else np.zeros((0, 2))
    pos = np.array([h.world for h in hideouts], dtype=np.float64)
    start = pos.copy()
    for _ in range(iterations):
        push = np.zeros_like(pos)
        if len(pf):
            d = pos[:, None, :] - pf[None, :, :]
            dist = np.hypot(d[..., 0], d[..., 1])
            over = np.maximum(eh[:, None] + ef[None, :] + blend - dist, 0.0)
            push += (d / np.maximum(dist, 1e-6)[..., None] * over[..., None]).sum(axis=1)
        d = pos[:, None, :] - pos[None, :, :]
        dist = np.hypot(d[..., 0], d[..., 1])
        np.fill_diagonal(dist, np.inf)
        over = np.maximum(eh[:, None] + eh[None, :] + blend - dist, 0.0)
        push += (d / np.maximum(dist, 1e-6)[..., None] * (over * 0.5)[..., None]).sum(axis=1)
        if np.abs(push).max() < 0.5:
            break
        pos += push * 0.5
    out = {}
    for h, p0, p1 in zip(hideouts, start, pos):
        dx, dy = float(p1[0] - p0[0]), float(p1[1] - p0[1])
        h.world = p1.copy()
        h.gate_world = (h.gate_world[0] + dx, h.gate_world[1] + dy)
        out[h.id] = (dx, dy)
    return out


BOX_CACHE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache', 'boxes')
BOX_SKIP = re.compile(r'torch|fire|smoke|particle|^sp_|light|sound|emitter|decal|(^|_)fx(_|$)|empty_object|camera', re.I)
_box_mem = {}


def harvest_boxes(settlements, module_dir, scene_name, cx0, cy0):
    """The game's real outlines of every settlement piece (native_boxes_<scene>.tsv, written by the nativetest
    autotest from the engine's bounding boxes) -> per native scene, in that scene's own coordinates
    (.cache/boxes/<scene>.tsv), so every later build of any world knows how far each scene's walls and cliffs really
    reach -- a 200 m wall is pivoted at one end. Only settlements still placed exactly where that build put them
    (native_settlements_<scene>.tsv centre within 1 m) are read. Returns pieces added."""
    boxes = os.path.join(module_dir, f'native_boxes_{scene_name}.tsv')
    centres = os.path.join(module_dir, f'native_settlements_{scene_name}.tsv')
    if not (os.path.exists(boxes) and os.path.exists(centres)):
        return 0
    then = {f[0]: (float(f[2]), float(f[3])) for f in (l.rstrip('\n').split('\t') for l in open(centres, encoding='utf-8')) if len(f) > 3}
    by_id = {st.id: st for st in settlements}
    rows = {}
    for line in open(boxes, encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        st = by_id.get(f[0])
        if st is None or f[0] not in then or BOX_SKIP.search(f[1]):
            continue
        if math.hypot(then[f[0]][0] - (st.world[0] - cx0), then[f[0]][1] - (st.world[1] - cy0)) > 1.0:
            continue
        x0, y0, x1, y1 = float(f[2]) + cx0, float(f[3]) + cy0, float(f[5]) + cx0, float(f[6]) + cy0
        if max(x1 - x0, y1 - y0) > 400.0:
            continue                                                    # unbounded / backdrop-sized: not a building
        sx, sy = st.to_scene(np.array([x0, x1, x0, x1]), np.array([y0, y0, y1, y1]))
        rows.setdefault(st.scene, set()).add(f[1] + '\t' + '\t'.join(f'{v:.1f}' for v in np.concatenate([sx, sy])))
    os.makedirs(BOX_CACHE, exist_ok=True)
    added = 0
    for scene, new in rows.items():
        path = os.path.join(BOX_CACHE, scene + '.tsv')
        old = set(l.rstrip('\n') for l in open(path, encoding='utf-8')) if os.path.exists(path) else set()
        if new - old:
            added += len(new - old)
            with open(path, 'w', encoding='utf-8') as fh:
                fh.write('\n'.join(sorted(old | new)) + '\n')
        _box_mem.pop(scene, None)
    return added


def scene_boxes(scene):
    """Corner points (scene coordinates, N x 2) of every cached piece outline of a native scene (harvest_boxes)."""
    if scene not in _box_mem:
        path = os.path.join(BOX_CACHE, scene + '.tsv')
        pts = []
        if os.path.exists(path):
            for line in open(path, encoding='utf-8'):
                v = [float(x) for x in line.rstrip('\n').split('\t')[1:9]]
                pts.extend(zip(v[:4], v[4:]))
        _box_mem[scene] = np.array(pts, dtype=np.float64).reshape(-1, 2)
    return _box_mem[scene]


def border_reach(st, ang):
    """How far the scene's terrain reaches from its centre in each direction `ang` (radians, scene frame)."""
    W, H = (st.nx - 1) * st.spacing, (st.ny - 1) * st.spacing
    c, s = np.cos(ang), np.sin(ang)
    with np.errstate(divide='ignore', invalid='ignore'):
        tx = np.where(c > 1e-9, (W - st.center[0]) / c, np.where(c < -1e-9, -st.center[0] / c, np.inf))
        ty = np.where(s > 1e-9, (H - st.center[1]) / s, np.where(s < -1e-9, -st.center[1] / s, np.inf))
    return np.minimum(tx, ty)


def set_surroundings(settlements, min_blend=60.0, max_blend=250.0):
    """Each settlement brings its scene's surroundings too, not just the walled interior: its own terrain and props
    out to `outer` (the playable area of its scene -- where the authored navmesh reaches -- capped per kind and kept
    to its share of the gap to the nearest neighbour), then a `blend` ring easing into the world's terrain, as wide
    as the gap allows. The interior `radius` stays the footprint for navmesh and gates."""
    pos = np.array([st.world for st in settlements], dtype=np.float64)
    for i, st in enumerate(settlements):
        d = np.hypot(*(pos - pos[i]).T)
        d[i] = np.inf
        avail = float(d.min()) / 2 if len(settlements) > 1 else 2000.0
        extent = scene_extent(st)
        st.outer = float(max(st.radius, min(extent, avail - min_blend)))
        st.blend = float(min(max(avail - st.outer, 25.0), max_blend))
        # Per direction, the scene's ground is used only while it stays walkable: scene edges rise into steep border
        # banks (vanilla dresses them with cliff meshes beyond the playable area); stop just before them.
        n = 180
        ang = np.linspace(0, 2 * np.pi, n, endpoint=False)
        rs = np.arange(st.radius, st.outer + 2.0, 2.0)
        od = np.full(n, st.outer)
        for k, a_ in enumerate(ang):
            hx = st.center[0] + rs * math.cos(a_); hy = st.center[1] + rs * math.sin(a_)
            h = st.scene_height(hx, hy)
            steep = np.abs(np.diff(h)) / 2.0 > 1.0                     # > 45 degrees
            run = steep[:-1] & steep[1:]                                # sustained over 4 m
            idx = np.nonzero(run & (rs[1:-1] > st.radius + 10.0))[0]
            if len(idx):
                od[k] = max(st.radius, float(rs[idx[0]]) - 6.0)
        # Never cut ground that carries the settlement's own buildings, walls or rocks: in each direction the edge
        # reaches at least just past the farthest prop (a castle on a rocky hill keeps its hill and the rocks on it).
        own = [e for e in st.entities
               if e.get('parent_is_root') == '1' and (e.get('prefab') or e.get('meshes'))
               and not FAR_BACKDROP.search((e.get('prefab') or '') + ' ' + e.get('name', '') + ' ' + (e.get('meshes') or ''))
               and not (e.get('prefab') or '').startswith(('sp_', 'editor_'))]
        pts = np.array([(float(e['ox']), float(e['oy'])) for e in own], dtype=np.float64).reshape(-1, 2)
        built = np.array([not BORDER_DRESSING.search((e.get('prefab') or '') + ' ' + e.get('name', '')) for e in own], bool)
        need_built = np.zeros(n)   # what the border cap leaves alone: buildings past the scene's terrain (town_EN4, town_N3)
        floor = np.zeros(n)        # what the props and pieces need (SMOOTH_SPOKES: the floor under the smoothing)
        if len(pts):
            rr = np.hypot(pts[:, 0] - st.center[0], pts[:, 1] - st.center[1])
            keep = rr <= st.outer
            if keep.any():
                pa = np.mod(np.arctan2(pts[:, 1] - st.center[1], pts[:, 0] - st.center[0]), 2 * np.pi)
                kk = np.minimum((pa / (2 * np.pi) * n).astype(int), n - 1)
                need = np.zeros(n)
                np.maximum.at(need, kk[keep], rr[keep] + 12.0)
                np.maximum.at(need_built, kk[keep & built], rr[keep & built] + 12.0)
                for s_ in (-2, -1, 1, 2):                               # props have width: neighbouring directions too
                    need = np.maximum(need, np.roll(need, s_) - 6.0)
                    need_built = np.maximum(need_built, np.roll(need_built, s_) - 6.0)
                floor = np.maximum(floor, np.minimum(need, st.outer))
                od = np.maximum(od, floor)
        # The pieces' real outlines (harvest_boxes): a long wall or cliff pivoted near the centre still needs its whole
        # length on its own ground -- even past `outer`, as far as the neighbour allows.
        bp = scene_boxes(st.scene)
        if len(bp):
            rr = np.hypot(bp[:, 0] - st.center[0], bp[:, 1] - st.center[1])
            pa = np.mod(np.arctan2(bp[:, 1] - st.center[1], bp[:, 0] - st.center[0]), 2 * np.pi)
            kk = np.minimum((pa / (2 * np.pi) * n).astype(int), n - 1)
            need = np.zeros(n)
            np.maximum.at(need, kk, rr + 12.0)
            for s_ in (-2, -1, 1, 2):
                need = np.maximum(need, np.roll(need, s_) - 6.0)
            floor = np.maximum(floor, np.minimum(need, max(st.outer, avail - min_blend)))
            od = np.maximum(od, floor)
        w = 3                                                           # no spikes: circular min, then mean
        od_raw = od.copy()
        od = np.min(np.stack([np.roll(od, s_) for s_ in range(-w, w + 1)]), 0)
        od = np.mean(np.stack([np.roll(od, s_) for s_ in range(-w, w + 1)]), 0)
        props = len(pts) or len(bp)
        smoothed = np.maximum(np.maximum(od, floor if props else od), st.radius)
        unsmoothed = np.maximum(np.maximum(od, od_raw if props else od), st.radius)   # (the smoothing undone wherever a prop stands)
        st.spokes_cut = float((unsmoothed - smoothed).max())   # what SMOOTH_SPOKES trims (or would): the builder's log line
        st.outer_dir = smoothed if SMOOTH_SPOKES else unsmoothed
        st.outer = max(st.outer, float(st.outer_dir.max()))
        limit = np.maximum(np.maximum(border_reach(st, ang) - BORDER_MARGIN, need_built), st.radius)
        st.border_cut = float(np.maximum(st.outer_dir - limit, 0.0).max())   # past the scene's terrain (cut by BORDER_CAP)
        if BORDER_CAP:   # (after `outer`: the reach and the neighbours' room stay as they were)
            st.outer_dir = np.minimum(st.outer_dir, limit)
        st.outer_dir_level = st.outer_dir.copy()
        st.cliff_backed = 0
        st.cliff_water_cut = 0
        st.cliff_bank = None
        if CLIFF_BACKING > 0 and st.kind in CLIFF_KINDS:
            back = cliff_backing(st, ang, avail - min_blend)
            if back is not None:
                new = np.maximum(st.outer_dir, back)
                # No knife-edge notches between carried banks: a closing over +-3 directions, inside the carried sectors only.
                w = 3
                shut = np.min(np.stack([np.roll(np.max(np.stack([np.roll(new, s_) for s_ in range(-w, w + 1)]), 0), s_)
                                        for s_ in range(-w, w + 1)]), 0)
                near_back = np.max(np.stack([np.roll(back > 0, s_) for s_ in range(-w, w + 1)]), 0)
                new = np.where(near_back, np.maximum(new, shut), new)
                if CLIFF_WATER is not None:
                    # Never into the world's water (CLIFF_WATER): per direction no farther than the margin short of it.
                    wr = water_reach(st, ang, float(new.max()) + CLIFF_WATER_MARGIN)
                    cut = np.maximum(st.outer_dir, wr - CLIFF_WATER_MARGIN)
                    trimmed = (new > cut + 1.0) & (new > st.outer_dir + 1.0)
                    if CLIFF_GUARD_PAST_REACH and trimmed.any():
                        # Only where the campaign's water goes on past the unguarded backing (a river or sea beyond the
                        # rim: castle_village_K9_2's arch rocks). Where it ends on land by then, it is the campaign face
                        # overlapping the scene's own rim land, and the rim keeps its full backing (castle_village_V7_1's
                        # coast: the guard broke native's rock wall into boulders and a grass bank, v71_close_3way).
                        past = wet_at(st, ang, new + 20.0) | wet_at(st, ang, new + 40.0)
                        trimmed &= past
                        cut = np.where(trimmed, cut, np.maximum(cut, new))
                    st.cliff_water_cut = int(trimmed.sum())
                    if CLIFF_BANK_SLOPE > 0 and trimmed.any():
                        cliff_bank(st, ang, trimmed, cut, new, wr)
                    new = np.minimum(new, cut)
                st.cliff_backed = int((new > st.outer_dir + 1.0).sum())
                st.cliff_backing_added = float(np.maximum(new - st.outer_dir, 0.0).max())
                st.outer_dir = new
                st.outer = max(st.outer, float(st.outer_dir.max()))
        # Terrain reach: how far the world bends to meet this settlement -- up to the nearest neighbour's edge.
        gaps = [float(dd) - st.outer - getattr(o, 'outer', o.radius) for dd, o in zip(d, settlements) if o is not st]
        st.reach = float(min(max(min(gaps) if gaps else max_blend, 60.0), 600.0))
        if st.id in REACH_IDS:
            st.reach = float(min(max(st.reach, REACH_IDS[st.id]), REACH_MAX))
    # The neighbours' own ground round each settlement (apply_terrain's per-direction room for an adaptive reach), once
    # every settlement's outer is final; reach_max bounds the window the builder hands apply_terrain.
    for i, st in enumerate(settlements):
        d = np.hypot(*(pos - pos[i]).T)
        st.neigh = [(float(o.world[0]), float(o.world[1]), float(getattr(o, 'outer', o.radius)))
                    for dd, o in zip(d, settlements) if o is not st and dd < st.outer + REACH_MAX + getattr(o, 'outer', o.radius)]
        st.reach_max = float(max(st.reach, REACH_MAX)) if ADAPTIVE_REACH else st.reach


def cliff_bank(st, ang, trimmed, cut, full, wr):
    """CLIFF_BANK_SLOPE: per direction `ang` (scene frame) where the water guard trimmed the backing, the native bank's crest
    height (scene heights between the guarded edge and the unguarded reach) and the water's distance from the centre;
    NaN elsewhere. apply_terrain holds its ring up to that crest and down to the water at the slope (st.cliff_bank)."""
    n = len(ang)
    top = np.full(n, np.nan)
    water = np.full(n, np.nan)
    for k in np.nonzero(trimmed)[0]:
        rs = np.arange(float(cut[k]), float(full[k]) + 0.5, 2.0)
        if not len(rs) or not np.isfinite(wr[k]) or wr[k] < cut[k] + 2.0:
            continue   # (no room: the own edge already stands at the water -- a coastal scene's own harbour)
        h = st.scene_height(st.center[0] + rs * math.cos(ang[k]), st.center[1] + rs * math.sin(ang[k]))
        top[k] = float(np.max(h))
        water[k] = float(wr[k])
    st.cliff_bank = (top, water) if np.isfinite(top).any() else None


def wet_at(st, ang, r):
    """Per direction `ang` (scene frame): is the world's water (CLIFF_WATER) at distance r[k] from the centre."""
    m, step, x0, y0 = CLIFF_WATER
    wx, wy = st.to_world(st.center[0] + r * np.cos(ang), st.center[1] + r * np.sin(ang))
    i = np.round((np.asarray(wy) - y0) / step).astype(np.int64)
    j = np.round((np.asarray(wx) - x0) / step).astype(np.int64)
    ok = (i >= 0) & (i < m.shape[0]) & (j >= 0) & (j < m.shape[1])
    out = np.zeros(len(ang), bool)
    out[ok] = m[i[ok], j[ok]]
    return out


def water_reach(st, ang, rmax):
    """Per direction `ang` (scene frame), the distance from the settlement's centre to the first of the world's water
    (CLIFF_WATER) between its radius and rmax, or inf where there is none."""
    m, step, x0, y0 = CLIFF_WATER
    rs = np.arange(st.radius, rmax + 2.0, 2.0)
    out = np.full(len(ang), np.inf)
    for k, a_ in enumerate(ang):
        wx, wy = st.to_world(st.center[0] + rs * math.cos(a_), st.center[1] + rs * math.sin(a_))
        i = np.round((np.asarray(wy) - y0) / step).astype(np.int64)
        j = np.round((np.asarray(wx) - x0) / step).astype(np.int64)
        ok = (i >= 0) & (i < m.shape[0]) & (j >= 0) & (j < m.shape[1])
        wet = np.zeros(len(rs), bool)
        wet[ok] = m[i[ok], j[ok]]
        if wet.any():
            out[k] = float(rs[int(np.argmax(wet))])
    return out


def cliff_backing(st, ang, room):
    """set_surroundings' CLIFF_BACKING: per direction `ang` (scene frame) the own-ground reach that carries each kept rim
    cliff's bank (the bank's crest within CLIFF_BACKING m behind its pivot), or None where no cliff needs one. Kept =
    inside the own ground as it stands (st.outer_dir), not a far backdrop; a rim cliff = native ground at least
    CLIFF_RISE m higher within 20 m behind it. Stays inside the scene's terrain (BORDER_MARGIN) and `room` m."""
    n = len(ang)
    cap = np.minimum(border_reach(st, ang) - BORDER_MARGIN, room)
    back = np.zeros(n)
    hit = False
    for e in st.entities:
        if e.get('parent_is_root') != '1':
            continue
        key = (e.get('prefab') or '') + ' ' + e.get('name', '') + ' ' + (e.get('meshes') or '')
        if not CLIFF_PROP.search(key) or FAR_BACKDROP.search(key):
            continue
        x, y = float(e['ox']), float(e['oy'])
        rc = math.hypot(x - st.center[0], y - st.center[1])
        if rc < st.radius or rc > float(st.outer_at_scene(x, y)):
            continue
        a = math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)
        k = min(int(a / (2 * math.pi) * n), n - 1)
        rs = np.arange(rc, min(rc + CLIFF_BACKING, float(cap[k])) + 0.5, 2.0)
        if len(rs) < 3:
            continue
        h = st.scene_height(st.center[0] + rs * math.cos(a), st.center[1] + rs * math.sin(a))
        if float(h[rs <= rc + 20.0].max()) < float(h[0]) + CLIFF_RISE:
            continue                                                    # free-standing: nothing behind it to carry
        reach = float(rs[int(np.argmax(h))])                            # the bank's crest (or as far as allowed)
        # A cliff is some 20-40 m wide: its neighbouring directions too, tapering off at the sides.
        half = max(1, int(math.ceil(20.0 / max(rc, 1.0) / (2 * math.pi / n))))
        for s_ in range(-half - 2, half + 3):
            kk = (k + s_) % n
            back[kk] = max(back[kk], min(reach - max(0, abs(s_) - half) * 6.0, float(cap[kk])))
        hit = True
    return back if hit else None


def _euler_matrix(rx, ry, rz):
    """Rotation of a scene entity's rotation_euler (radians): about z (yaw) after x and y (outer meshes are yaw only)."""
    cx, sx, cy, sy, cz, sz = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    return Rz @ Rx @ Ry


def support_surface(verts, nx, ny, spacing, fill=2):
    """Height grid (ny, nx; NaN = no surface) of a mesh's vertices in scene coordinates: the highest vertex per coarse
    cell (as wide as the vertices are apart, so each cell holds one), empty cells filled from their neighbours `fill`
    times, then interpolated onto the scene grid (spacing)."""
    lo, hi = verts[:, :2].min(0), verts[:, :2].max(0)
    area = max(float(np.prod(hi - lo)), 1.0)
    c = max(spacing, 1.5 * math.sqrt(area / max(len(verts), 1)))
    cn = (np.ceil((hi - lo) / c).astype(int) + 1)
    g = np.full((cn[1], cn[0]), np.nan)
    ix = np.round((verts[:, 0] - lo[0]) / c).astype(int)
    iy = np.round((verts[:, 1] - lo[1]) / c).astype(int)
    order = np.argsort(verts[:, 2])                 # highest last: wins the cell
    g[iy[order], ix[order]] = verts[order, 2]
    for _ in range(fill):
        miss = np.isnan(g)
        if not miss.any():
            break
        acc = np.zeros_like(g)
        cnt = np.zeros_like(g)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dx or dy:
                    sh = np.full_like(g, np.nan)
                    sh[max(dy, 0):g.shape[0] + min(dy, 0), max(dx, 0):g.shape[1] + min(dx, 0)] =                         g[max(-dy, 0):g.shape[0] + min(-dy, 0), max(-dx, 0):g.shape[1] + min(-dx, 0)]
                    v = ~np.isnan(sh)
                    acc[v] += sh[v]
                    cnt[v] += 1
        put = miss & (cnt >= 3)
        g[put] = acc[put] / cnt[put]
    # Bilinear onto the scene grid; NaN where any corner is NaN (outside the mesh).
    yy, xx = np.mgrid[0:ny, 0:nx] * spacing
    fx = (xx - lo[0]) / c
    fy = (yy - lo[1]) / c
    inside = (fx >= 0) & (fy >= 0) & (fx <= cn[0] - 1) & (fy <= cn[1] - 1)
    x0 = np.clip(np.floor(fx).astype(int), 0, cn[0] - 2 if cn[0] > 1 else 0)
    y0 = np.clip(np.floor(fy).astype(int), 0, cn[1] - 2 if cn[1] > 1 else 0)
    x1 = np.minimum(x0 + 1, cn[0] - 1)
    y1 = np.minimum(y0 + 1, cn[1] - 1)
    tx = np.clip(fx - x0, 0, 1)
    ty = np.clip(fy - y0, 0, 1)
    out = (g[y0, x0] * (1 - tx) + g[y0, x1] * tx) * (1 - ty) + (g[y1, x0] * (1 - tx) + g[y1, x1] * tx) * ty
    out[~inside] = np.nan
    return out


def _support_scene(st, be, scene_obj_dirs, meshes, clear):
    """apply_supports' per-scene part: (the outer-mesh surface on the scene's height grid or None, the vertices more
    than `clear` m from the authored navmesh)."""
    _, roots = be.scene_roots(st.scene, scene_obj_dirs)
    surface = None
    for text in roots:
        if 'outer' not in text[:400]:
            continue
        e = ET.fromstring(text)
        names = be._meshes(e).split()
        if not re.search(r'outer_?mesh', ' '.join(names + [e.get('name') or '']), re.I):
            continue
        tr = e.find('transform')
        if tr is None:
            continue
        pos = np.array([float(v) for v in tr.get('position', '0,0,0').split(',')])
        rot = [float(v) for v in tr.get('rotation_euler', '0,0,0').split(',')]
        sc = np.array([float(v) for v in tr.get('scale', '1,1,1').split(',')])
        R = _euler_matrix(*rot)
        for nm in names:
            if nm not in meshes:
                continue
            w = (meshes[nm] * sc) @ R.T + pos
            g = support_surface(w, st.nx, st.ny, st.spacing)
            surface = g if surface is None else np.fmax(surface, g)
    if surface is None:
        return None, None
    free = np.ones(surface.shape, bool)
    nav = getattr(st, 'nav', None)
    if nav is not None and nav.vertices:
        v = np.array(nav.vertices, dtype=np.float64)
        r = max(1, int(round(clear / st.spacing)))
        ix = np.clip(np.round(v[:, 0] / st.spacing).astype(int), 0, st.nx - 1)
        iy = np.clip(np.round(v[:, 1] / st.spacing).astype(int), 0, st.ny - 1)
        for dy in range(-r, r + 1):
            for dx in range(-r, r + 1):
                free[np.clip(iy + dy, 0, st.ny - 1), np.clip(ix + dx, 0, st.nx - 1)] = False
    return surface, free


def apply_supports(settlements, module_dir, scene_obj_dirs, clear=3.0):
    """Ground the bake drops but props stand on: a settlement scene's outer mesh is a far backdrop in most scenes
    (dropped: it would ring the world with mountains), but in some it is a crag inside the settlement's own ground
    (battania_castle_b: a keep and ruins on outer_mesh_a, up to 90 m above the heightmap). Where the mesh's geometry is
    known -- support_meshes/<meta mesh>.tsv, vertices in the meta mesh's own frame (autotest meshdump) -- its surface is laid
    into the settlement's own height grid (st.h) inside its own ground (outer_at_scene), where it is above the
    heightmap and more than `clear` m from the authored navmesh (walkable ground stays as authored). The world
    terrain then carries the crag and the props stay on it. Returns the number of settlements changed."""
    import bake_entities as be
    sup = os.path.join(module_dir, 'support_meshes')
    if not os.path.isdir(sup):
        return 0
    meshes = {}
    for f in os.listdir(sup):   # <meta mesh>.tsv: x y z per vertex (MeshExport.cs, autotest meshdump)
        if f.endswith('.tsv') and os.path.getsize(os.path.join(sup, f)) > 0:
            meshes[f[:-4]] = np.loadtxt(os.path.join(sup, f), dtype=np.float64, ndmin=2)
    if not meshes:
        return 0
    changed = 0
    # The outer-mesh surface and the navmesh-clear mask depend on the scene only: built once per scene (settlements share
    # scenes, ~110 for 568; each one re-rasterised the meshes and reloaded the navmesh -- ~7 min of the builder).
    per_scene = {}
    for st in settlements:
        if st.scene not in per_scene:
            per_scene[st.scene] = _support_scene(st, be, scene_obj_dirs, meshes, clear)
        surface, free = per_scene[st.scene]
        if surface is None:
            continue
        yy, xx = np.mgrid[0:st.ny, 0:st.nx] * st.spacing
        own = np.hypot(xx - st.center[0], yy - st.center[1]) <= st.outer_at_scene(xx, yy)
        up = own & free & ~np.isnan(surface) & (surface > st.h)
        if up.any():
            rise = float((surface - st.h)[up].max())
            st.h = np.where(up, surface, st.h)
            changed += 1
            print(f'settlement {st.id} ({st.scene}): outer-mesh ground laid in over {up.sum() * st.spacing ** 2 / 1e4:.1f} ha, '
                  f'up to {rise:.0f} m above its heightmap')
    return changed


def _nav_floor(st, clear=3.0):
    """The lowest authored navmesh vertex within `clear` m of each cell of the settlement's height grid (inf where none):
    apply_footings never raises ground over a walkable street or floor."""
    cap = np.full((st.ny, st.nx), np.inf)
    nav = getattr(st, 'nav', None)
    if nav is None or not nav.vertices:
        return cap
    v = np.array(nav.vertices, dtype=np.float64)
    r = max(1, int(round(clear / st.spacing)))
    ix = np.round(v[:, 0] / st.spacing).astype(int)
    iy = np.round(v[:, 1] / st.spacing).astype(int)
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            jx, jy = ix + dx, iy + dy
            ok = (jx >= 0) & (jx < st.nx) & (jy >= 0) & (jy < st.ny)
            np.minimum.at(cap, (jy[ok], jx[ok]), v[ok, 2])
    return cap


def apply_footings(settlements, scene_obj_dirs, rows=None):
    """--float-native (D078; the user, 11-27: "Why did you remove buildings?"): every building where TaleWorlds put it,
    and the ground raised to meet it. In a town or castle, a whole building (bake_entities.droppable) more than
    FLOAT_DROP m over its scene's own ground with nothing grounded under it (it stood on a crag the bake drops) gets a
    flat pad FOOT_PLATEAU m round its origin, FOOT_BELOW m under it, graded down at FOOT_GRADE degrees to the old ground,
    inside the settlement's own ground (outer_at_scene) and never over an authored navmesh (_nav_floor). Pieces 1-6 m
    up stay the bake's seat pass. rows (a list): one census row per raised building (settlement, piece, lift m, steepest
    slope deg within its graded reach, raised ha, map-free scene x, y, flag). Returns the settlements changed."""
    import bake_entities as be
    was = be.FLOAT_NATIVE
    be.FLOAT_NATIVE = True
    tan = math.tan(math.radians(be.FOOT_GRADE))
    changed = 0
    try:
        for st in settlements:
            if st.kind not in be.NATIVE_KINDS:
                continue
            items = be.footing_items(st, scene_obj_dirs)
            need = [i for i in be.unsupported(st, items, be.FLOAT_DROP) if be.droppable(items[i][0])]
            if not need:
                continue
            h = st.h.copy()
            yy, xx = np.mgrid[0:st.ny, 0:st.nx] * st.spacing
            own = np.hypot(xx - st.center[0], yy - st.center[1]) <= st.outer_at_scene(xx, yy)
            cap = _nav_floor(st)
            spots = []
            for i in need:
                key, x, y, z, _ = items[i]
                target = z - be.FOOT_BELOW
                lift = target - float(st.scene_height(x, y))
                reach = be.FOOT_PLATEAU + max(lift, 0.0) / tan + 2 * st.spacing
                j0, j1 = max(0, int((x - reach) / st.spacing)), min(st.nx, int((x + reach) / st.spacing) + 2)
                i0, i1 = max(0, int((y - reach) / st.spacing)), min(st.ny, int((y + reach) / st.spacing) + 2)
                win = (slice(i0, i1), slice(j0, j1))
                d = np.hypot(xx[win] - x, yy[win] - y)
                cone = np.minimum(target - np.maximum(d - be.FOOT_PLATEAU, 0.0) * tan, cap[win])
                put = own[win] & (cone > h[win])
                h[win] = np.where(put, cone, h[win])
                spots.append((key, x, y, lift, win))
            raised = h > st.h + 1e-6
            st.h = h
            changed += 1
            gy, gx = np.gradient(h, st.spacing)
            slope = np.degrees(np.arctan(np.hypot(gx, gy)))
            for key, x, y, lift, win in spots:
                sw = np.where(own[win], slope[win], 0.0)
                steep = float(sw.max()) if sw.size else 0.0
                ha = float(raised[win].sum()) * st.spacing ** 2 / 1e4
                flag = ' '.join(f for f, on in (('LIFT', lift > be.FOOT_FLAG_LIFT), ('STEEP', steep > be.FOOT_FLAG_SLOPE)) if on)
                if rows is not None:
                    rows.append((st.id, key.split(' ')[0][:80], round(lift, 1), round(steep, 1), round(ha, 2),
                                 round(x, 1), round(y, 1), flag or '-'))
            left = [i for i in be.unsupported(st, items, be.FLOAT_DROP) if be.droppable(items[i][0])]
            print(f'settlement {st.id} ({st.scene}): ground raised under {len(spots)} floating buildings, '
                  f'{raised.sum() * st.spacing ** 2 / 1e4:.2f} ha, up to {max(s[3] for s in spots):.0f} m'
                  + (f'; {len(left)} still floating' if left else ''), flush=True)
    finally:
        be.FLOAT_NATIVE = was
    return changed


def _edge_ring(st, wx, wy, hz):
    """A settlement's edge every degree (scene frame) -- outer_at_scene, its own ground's reach -- in the world, and the
    world's height there (bilinear on hz): (ang, rk, px, py, world_edge). apply_terrain's edge mismatch and the level fit."""
    ang = np.linspace(0, 2 * np.pi, 360, endpoint=False)
    rk = st.outer_at_scene(st.center[0] + np.cos(ang), st.center[1] + np.sin(ang))
    px, py = st.to_world(st.center[0] + rk * np.cos(ang), st.center[1] + rk * np.sin(ang))
    x0, y0 = float(wx[0, 0]), float(wy[0, 0])
    dxg = float(wx[0, 1] - wx[0, 0]) if wx.shape[1] > 1 else 1.0
    dyg = float(wy[1, 0] - wy[0, 0]) if wy.shape[0] > 1 else 1.0
    fi = np.clip((py - y0) / dyg, 0, hz.shape[0] - 1.001); fj = np.clip((px - x0) / dxg, 0, hz.shape[1] - 1.001)
    i0 = fi.astype(int); j0 = fj.astype(int); ti = fi - i0; tj = fj - j0
    world_edge = ((hz[i0, j0] * (1 - tj) + hz[i0, j0 + 1] * tj) * (1 - ti) +
                  (hz[i0 + 1, j0] * (1 - tj) + hz[i0 + 1, j0 + 1] * tj) * ti)
    return ang, rk, px, py, world_edge


def _ring_smooth(res, k=9):
    """The edge mismatch's smoothing: a +-k degree box, wrapping round (linear: smoothing res + c is smoothing res, + c)."""
    return np.convolve(np.concatenate([res[-k:], res, res[:k]]), np.ones(2 * k + 1) / (2 * k + 1), 'same')[k:-k]


def apply_terrain(settlements, wx, wy, hz, blend, lock=None, backed=None):
    """Settlement terrain in the world, in place. Inside `outer` the ground is the settlement scene's own terrain
    (levelled: its centre ring sits at the world's median height there). Outside, the world terrain bends to meet it:
    the height difference along the edge (per direction, smoothed) is added to the world and eased to nothing over
    `reach` metres -- no seam at the edge, no cliff. `lock` (same shape as hz) marks ground that belongs to a
    settlement already placed; it is never moved. Returns the mask of this call's settlement interiors."""
    core = np.zeros(hz.shape, bool)
    if lock is None:
        lock = np.zeros(hz.shape, bool)
    for st in settlements:
        outer = getattr(st, 'outer', st.radius)
        reach = getattr(st, 'reach', getattr(st, 'blend', blend))
        d = np.hypot(wx - st.world[0], wy - st.world[1])
        if d.min() > outer + max(reach, getattr(st, 'reach_max', reach)):
            continue
        sx, sy = st.to_scene(wx, wy)
        sh = st.scene_height_robust(sx, sy)
        od_v = st.outer_at_scene(sx, sy)
        if getattr(st, 'dz', None) is None:
            od_l = st.outer_at_scene(sx, sy, level=True)   # (CLIFF_BACKING: the level as without the backing)
            band = (d > od_l) & (d < od_l + 40.0)
            st.dz = float(np.median(hz[band] - sh[band])) if band.any() else float(np.median(hz - sh))
            # --hybrid-level-core's census and guard (the coordinator 2026-11-12: castle_village_V7_1's level moved 2.7 -> 46.0 m
            # in the lc0 / lc1 twin). The level band's spread (5-95 % of world minus scene: how unevenly the world meets this
            # ground round it), and for a core levelled at its edge (hybrid_build.prepare) the level today's reach gives, as
            # without the switch. The guard (--hybrid-level-core-guard MOVE,SPREAD[,any]) keeps today's level where the core's
            # moves it more than MOVE m and (any: or) its band spreads more than SPREAD m: a core edge met by sea on one side
            # and land on the other has no one level to match.
            ws_ = getattr(st, 'world_sea', None)
            if band.any():
                q5_, q95_ = np.percentile(hz[band] - sh[band], (5, 95))
                st.level_band = (float(q5_), float(q95_), int(band.sum()))
                st.level_band_sea = float((hz[band] < ws_).mean()) if ws_ is not None else 0.0   # (its share under the world's sea)
            lt = getattr(st, 'level_today', None)
            if lt is not None:
                od_t = st.reach_at(lt, sx, sy)
                band_t = (d > od_t) & (d < od_t + 40.0)
                st.dz_today = float(np.median(hz[band_t] - sh[band_t])) if band_t.any() else float(np.median(hz - sh))
                if band_t.any():
                    t5_, t95_ = np.percentile(hz[band_t] - sh[band_t], (5, 95))
                    st.level_band_today = (float(t5_), float(t95_), int(band_t.sum()))
                    st.level_band_today_sea = float((hz[band_t] < ws_).mean()) if ws_ is not None else 0.0
                g = getattr(st, 'level_guard_cfg', None)
                if g is not None and g[0] == 'fit':
                    # The fit guard ('fit[,M]'): the level whose seam fits better -- the edge mismatch's p95 (below, as the
                    # builder's line reports it) at each of the two levels, exact here: hz is still the world before this
                    # settlement (hz0 below), and the mismatch is linear in dz. Today's is kept when it fits more than M m better.
                    _a, _r, gpx, gpy, gwe = _edge_ring(st, wx, wy, hz)
                    gsx, gsy = st.to_scene(gpx, gpy)
                    r0 = _ring_smooth(st.scene_height(gsx, gsy) - gwe)
                    pc, pt = (float(np.percentile(np.abs(r0 + v), 95)) for v in (st.dz, st.dz_today))
                    st.level_fit = (pc, pt)
                    if pt + g[1] < pc:
                        st.level_guarded = (st.dz, abs(st.dz - st.dz_today), (st.level_band[1] - st.level_band[0]) if band.any() else 0.0)
                        st.dz = st.dz_today
                elif g is not None and band.any():
                    move, spread = abs(st.dz - st.dz_today), st.level_band[1] - st.level_band[0]
                    sea_pct = 100.0 * getattr(st, 'level_band_sea', 0.0)
                    # (g[3], sea=P: a core band more than P % under the world's sea counts as past the spread bound too --
                    # a shore edge has no one level to match)
                    uneven = spread > g[1] or (g[3] is not None and sea_pct > g[3])
                    past = (move > g[0] or uneven) if g[2] == 'any' else (move > g[0] and uneven)
                    if past:
                        st.level_guarded = (st.dz, move, spread)
                        st.dz = st.dz_today
            if st.kind == 'hideout' and band.any():
                # A hideout has no gate to match: the level that minimises its worst edge mismatch (the band's 5-95 %
                # midrange), not the median -- hideout_forest_6 stood 25-30 m above the world on one side (Sargot pairs).
                q5, q95 = np.percentile(hz[band] - sh[band], (5, 95))
                st.dz = float(0.5 * (q5 + q95))
            # Coastal: the scene has its own water over part of its ground, and the world has sea next to it. Matching
            # the land around would sink a fjord town (its harbour 200 m under the world's sea); its water must lie
            # on the sea instead.
            ws, sw = getattr(st, 'world_sea', None), getattr(st, 'water', None)
            if ws is not None and sw is not None:
                # (--hybrid-coast-today: a hybrid core is judged over today's own ground, hybrid_build.prepare's coast_today --
                # cut to its core, a coastal village lost its harbour water and boats to the cut and was levelled to the
                # land instead: castle_village_V3_1 98 % under the world's sea, its kept quays 23 m under, build hyw 2026-11-12)
                ct_ = getattr(st, 'coast_today', None)
                od_c = st.reach_at(ct_, sx, sy) if ct_ is not None else od_v   # (only for this test: the core stays od_v)
                own = d <= od_c
                # Natively afloat boats make it coastal too, unless putting its water on the sea moves its level more than
                # BOAT_COAST_MAX m from matching the land round it (castle_village_EN2_1 went 117 m up, build 27).
                afloat = bool(afloat_boats(st)) and abs((ws - sw) - st.dz) <= BOAT_COAST_MAX
                sea_near = bool((hz[d < od_c + reach] < ws).any())
                if not sea_near and st.kind == 'port' and PORT_SEA_MASK is not None:
                    # --port-sea-from-map (finish item 21): a port's coast as place_ports saw it -- the campaign's sea and
                    # navigable river faces -- not only this ground, which coast_fix and the river carve have not cut yet
                    # (Askar, Lageta, Rhotae, Hargard, Pravend: 430-630 m of ground over the sea here, the sea at their
                    # edge in the finished world; levelled to the land, their harbours stood 24-60 m over it).
                    pm, psp, pcx, pcy = PORT_SEA_MASK
                    near_ = d < od_c + reach
                    jj = np.clip(np.round((wx[near_] - pcx) / psp).astype(int), 0, pm.shape[1] - 1)
                    ii = np.clip(np.round((wy[near_] - pcy) / psp).astype(int), 0, pm.shape[0] - 1)
                    sea_near = bool(pm[ii, jj].any())
                    st.sea_from_map = sea_near
                if own.any() and (float((sh[own] < sw).mean()) > 0.02 or afloat) and sea_near:
                    st.dz = float(ws - sw)
                    st.coastal = True
            sg_ = SEA_GUARD[0]
            if sg_ is not None and ws is not None and st.id in sg_['ref']:
                ref_dz, ref_coastal = sg_['ref'][st.id]
                land_ = (d <= od_v) & ((sh > sw + 0.5) if sw is not None else True)
                if land_.any() and abs(ref_dz - st.dz) > 0.05:
                    f_now = float((sh[land_] + st.dz < ws).mean())
                    f_ref = float((sh[land_] + ref_dz < ws).mean())
                    st.sea_check = (f_now, f_ref)
                    if f_now > f_ref + sg_['pp'] / 100.0:
                        st.sea_guarded = (st.dz, float(ref_dz), f_now, f_ref)
                        st.dz = float(ref_dz)
                        st.coastal = bool(ref_coastal) or getattr(st, 'coastal', False)
            if SEA_FLOOR >= 0 and ws is not None and not getattr(st, 'coastal', False) and (not SEA_FLOOR_IDS or st.id in SEA_FLOOR_IDS):
                # --settlement-sea-floor (S5 water plan step 1): levelled to the land round it, a settlement whose land the river
                # carve and the sea then took stood with its fields under the world's sea (village_V2_1 in g2: -3.0 m, its
                # fields 3.3-3.9 m under, the sea over them and its trees in it). Its footprint (the built land, inside its own
                # ground; the scene's own water left out) has its SEA_FLOOR_PCT percentile at least SEA_FLOOR over the sea (world_sea is
                # the sea less 0.3). Not all its own land: V2_1's scene runs down to its own river valley, and lifting that
                # dry would have raised the village 13.9 m.
                land = (d <= np.minimum(od_v, st.radius)) & ((sh > sw + 0.5) if sw is not None else True)
                if land.any():
                    need = (ws + 0.3 + SEA_FLOOR) - (float(np.percentile(sh[land], SEA_FLOOR_PCT)) + st.dz)
                    if need > 0:
                        st.dz = float(st.dz + need)
                        st.sea_floor_rise = float(need)
        hz0 = hz.copy()
        if SEA_FLOOR_KEEP_PORTS[0] and getattr(st, 'sea_floor_rise', 0.0) > 0 and getattr(st, 'sea_floor_ports', None) \
                and getattr(st, 'world_sea', None) is not None:
            # (--settlement-sea-floor-keep-ports: this settlement's own ground and ring leave its port and the way to the sea; a
            # local lock -- the caller's is not changed, so the port is placed later as it would be)
            keep_ = _port_keep(st, st.sea_floor_ports, wx, wy, hz, float(st.world_sea) + 0.3)
            st.sea_floor_port_kept = int(keep_.sum())
            lock = lock | keep_
        inner = (d <= od_v) & ~lock
        hz[inner] = sh[inner] + st.dz
        core |= d <= od_v
        if backed is not None and getattr(st, 'cliff_backed', 0):
            # (--cliff-backing-carvable: own ground only through the backing -- past the reach it levels by)
            backed |= (d <= od_v) & (d > st.outer_at_scene(sx, sy, level=True)) & ~lock
        # Edge mismatch per direction (scene frame): scene ground minus world ground on the edge, smoothed.
        ang, rk, px, py, world_edge = _edge_ring(st, wx, wy, hz0)
        esx, esy = st.to_scene(px, py)
        res = _ring_smooth(st.scene_height(esx, esy) + st.dz - world_edge)
        # The seam this settlement's ring has to bend away (per 1 degree, scene frame) and where its edge lies (world): the
        # builder's line reads max / p95; hybrid_build.write_features writes them for the offline seam check.
        st.edge_mismatch = res.copy()
        st.edge_world = (np.asarray(px, np.float64).copy(), np.asarray(py, np.float64).copy())
        phi_all = np.mod(np.arctan2(sy - st.center[1], sx - st.center[0]), 2 * np.pi)
        reach_c = reach
        if ADAPTIVE_REACH:
            # Per direction: wide enough for the mismatch (REACH_PER_M m a metre), as far as the room to the neighbours' own
            # ground allows, never narrower than the old reach where it fits; smoothed over +-10 degrees.
            room = np.full(360, REACH_MAX)
            wa = ang + float(getattr(st, 'theta', 0.0))
            cw, sw_ = np.cos(wa), np.sin(wa)
            for ox, oy, orad in getattr(st, 'neigh', ()):
                vx, vy = ox - float(st.world[0]), oy - float(st.world[1])
                tp = vx * cw + vy * sw_
                pp = vx * vx + vy * vy - tp * tp
                hit = (tp > 0) & (pp < orad * orad)
                room = np.minimum(room, np.where(hit, tp - np.sqrt(np.maximum(orad * orad - pp, 0.0)) - rk, np.inf))
            room = np.maximum(room, 25.0)
            reach_d = np.minimum(np.maximum(reach, REACH_PER_M * np.abs(res)), room)
            reach_d = np.maximum(reach_d, np.minimum(reach, room))
            k2 = 10
            reach_d = np.convolve(np.concatenate([reach_d[-k2:], reach_d, reach_d[:k2]]), np.ones(2 * k2 + 1) / (2 * k2 + 1), 'same')[k2:-k2]
            reach_c = np.interp(phi_all, np.append(ang, 2 * np.pi), np.append(reach_d, reach_d[0]))
            st.reach_widened = float(max(reach_d.max() - reach, 0.0))   # (the builder's log line)
        out = (d > od_v) & (d < od_v + reach_c) & ~lock
        if out.any():
            r_all = np.interp(phi_all, np.append(ang, 2 * np.pi), np.append(res, res[0]))
            u = np.clip((d - od_v) / reach_c, 0, 1)
            ramp = r_all * (1 - u * u * (3 - 2 * u))
            if HARMONIC_RING:
                # The ring's offset as a harmonic fill (blend_fill.py): the edge mismatch on the own edge, 0 at the rim and
                # on ground another settlement holds. The per-direction ramp carried every wiggle of the edge straight out
                # as a radial ridge or furrow -- the "sunburst" round almost every settlement (build 47's hillshade).
                import blend_fill
                fixed = ~out
                value = np.where(d <= od_v, (hz - hz0) if RING_EDGE_EXACT else r_all, 0.0)
                ramp = blend_fill.harmonic_ring(np.where(out, ramp, value), fixed, value)
                st.harmonic_filled = True
            if CLIFF_BLEND_DRY and CLIFF_WATER is not None and getattr(st, 'cliff_backed', 0):
                # --cliff-blend-dry: where the backing carried the own edge out (a direction past its levelling reach), the ring
                # eases down from the raised edge over `reach` m -- 15 m past the guard's stop it still lifted the water by
                # nearly all of it (twin a6b1: village_A6_4's river +18 m, the lane's joins refused). There the ring never
                # raises the world's water (CLIFF_WATER); it may still lower it.
                m_, step_, x0_, y0_ = CLIFF_WATER
                ii_ = np.clip(np.round((wy - y0_) / step_).astype(np.int64), 0, m_.shape[0] - 1)
                jj_ = np.clip(np.round((wx - x0_) / step_).astype(np.int64), 0, m_.shape[1] - 1)
                wet_ = m_[ii_, jj_]
                backed_dir = od_v > st.outer_at_scene(sx, sy, level=True) + 1.0
                # (--cliff-blend-dry 2: every direction of a backed settlement's ring. The harmonic ring carries a raised edge
                # sideways into directions the backing did not carry out: batch 1's line 36 at village_A6_4 still stood 32.8 m
                # on a join build 71 had at 24.1, all of it inside the guard's mask, with builds 71 and batch 1's code equal
                # without backing -- twins a6b5 = a6b6.)
                hold = out & wet_ & (ramp > 0) & (backed_dir if CLIFF_BLEND_DRY < 2 else True)
                if hold.any():
                    ramp = np.where(hold, 0.0, ramp)
                    st.cliff_blend_held = int(hold.sum())
            hz[out] = hz0[out] + ramp[out]
        if CLIFF_BANK_SLOPE > 0 and getattr(st, 'cliff_bank', None) is not None:
            bank_under_cliffs(st, hz, hz0, wx, wy, d, od_v, phi_all, lock)
        # (--settlement-sea-floor-bank no longer runs here: sea_bank_after_coast, once rivers.coast_fix has cut the ring back)
    return core


def sea_bank_after_coast(st, H, wx, wy, lock, sea, keep=None):
    """--settlement-sea-floor-bank, after rivers.coast_fix (S5, 15-11). mkS: run inside apply_terrain from the own disc's edge, the
    bank built 19 cells -- Makeb's face is not there. The ring raised the world over the campaign's sea 200-320 m out, and coast_fix
    then lowered every campaign-sea vertex outside the own ground back to sea - 1.5 m: the face is the campaign coastline, cut
    straight down. So the source here is the ground this settlement changed (st.bank_win: its window and changed cells, kept by the
    builder's settlement loop) still standing over the sea; the bank goes out from where that ground meets the water. In place on H.
    -> sea_bank.bank's report, also kept as st.sea_bank."""
    import sea_bank
    i0, i1, j0, j1, changed = st.bank_win
    hw, wxw, wyw = H[i0:i1, j0:j1], wx[i0:i1, j0:j1], wy[i0:i1, j0:j1]
    src = changed & (hw >= sea)
    hold_ = lock[i0:i1, j0:j1].copy() if lock is not None else np.zeros(hw.shape, bool)
    hold_ &= ~src   # (the settlement's own locked ground is the source, not held water)
    if getattr(st, 'sea_floor_ports', None):
        hold_ |= _port_keep(st, st.sea_floor_ports, wxw, wyw, hw, sea)
    if keep is not None:
        hold_ |= keep[i0:i1, j0:j1]   # (--coast-keep-port-ways: the sea ports' ways out coast_fix kept)
    st.sea_bank =sea_bank.bank(hw, wxw, wyw, src, sea, SEA_FLOOR_BANK[0], hold=hold_)
    return st.sea_bank


def bank_under_cliffs(st, hz, hz0, wx, wy, d, od_v, phi_all, lock):
    """apply_terrain's CLIFF_BANK_SLOPE: in the directions the water guard trimmed, the ground beyond the own edge and short
    of the water is raised (never lowered) to min(the native crest + dz, the water's edge ground + S x its distance to the
    water). The water's edge ground is the world's own (hz0) there; the water itself is never built on."""
    top, water = st.cliff_bank
    n = len(top)
    k = np.round(phi_all / (2 * np.pi) * n).astype(np.int64) % n   # (set_surroundings' directions: k * 2 pi / n)
    t_c, w_c = top[k], water[k]
    zone = np.isfinite(t_c) & (d > od_v) & (d < w_c) & ~lock
    if not zone.any():
        st.cliff_banked, st.cliff_bank_raise = 0, 0.0
        return
    # the world's ground at the water's edge, per direction (the window's cells nearest that point)
    ang = np.arange(n) * 2 * np.pi / n
    edge = np.full(n, np.nan)
    x0, y0 = float(wx[0, 0]), float(wy[0, 0])
    dxg = float(wx[0, 1] - wx[0, 0]) if wx.shape[1] > 1 else 1.0
    dyg = float(wy[1, 0] - wy[0, 0]) if wy.shape[0] > 1 else 1.0
    for kk in np.nonzero(np.isfinite(top))[0]:
        px, py = st.to_world(st.center[0] + water[kk] * math.cos(ang[kk]), st.center[1] + water[kk] * math.sin(ang[kk]))
        i = int(round((float(py) - y0) / dyg)); j = int(round((float(px) - x0) / dxg))
        if 0 <= i < hz0.shape[0] and 0 <= j < hz0.shape[1]:
            edge[kk] = float(hz0[i, j])
    e_c = edge[k]
    zone &= np.isfinite(e_c)
    floor = np.minimum(t_c + st.dz, e_c + CLIFF_BANK_SLOPE * (w_c - d))
    raise_ = np.where(zone, np.maximum(floor - hz, 0.0), 0.0)
    hz += raise_
    st.cliff_banked = int((raise_ > 0.5).sum())
    st.cliff_bank_raise = float(raise_.max())


def entity_rows(st, cell_x0, cell_y0, cell, scale_unused=None):
    """Props of this settlement inside one cell, as streamer rows: kind, name, x, y, z, s, f, u, body, variant."""
    rows = []
    th = st.theta
    c, s = math.cos(th), math.sin(th)
    for e in st.entities:
        if e.get('parent_is_root') != '1':
            continue
        name = e.get('prefab') or ''
        kind = 'prefab'
        if FAR_BACKDROP.search(name or e.get('name', '')) or FAR_BACKDROP.search(e.get('meshes', '') or ''):
            continue   # distant billboard backdrop for the enclosed scene; floats in the open world
        if edge_ring(name) or edge_ring(e.get('name', '')) or edge_ring(e.get('meshes', '')):
            continue
        if not name:
            meshes = e.get('meshes', '')
            if not meshes or e.get('name', '').startswith('__'):
                continue
            kind, name = 'mesh', meshes
        ox, oy = float(e['ox']), float(e['oy'])
        if math.hypot(ox - st.center[0], oy - st.center[1]) > float(st.outer_at_scene(ox, oy)):
            continue
        wx, wy = st.to_world(ox, oy)
        wx, wy = float(wx), float(wy)
        if not (cell_x0 <= wx < cell_x0 + cell and cell_y0 <= wy < cell_y0 + cell):
            continue
        z = float(e['oz']) + st.dz

        def rot(vx, vy, vz):
            return (c * vx - s * vy, s * vx + c * vy, vz)
        sv = rot(float(e['sx']), float(e['sy']), float(e['sz']))
        fv = rot(float(e['fx']), float(e['fy']), float(e['fz']))
        uv = rot(float(e['ux']), float(e['uy']), float(e['uz']))
        rows.append('\t'.join([kind, name, f'{wx:.3f}', f'{wy:.3f}', f'{z:.3f}',
                               *[f'{x:.5f}' for x in (*sv, *fv, *uv)], e.get('body', ''), e.get('variant', 'cs')]))
    return rows


def navmesh_tiles(st, nmg, tile=64.0, ring_width=8.0, seam=1.0):
    """The settlement's authored navmesh cut into tile x tile metre pieces (by face centroid), all in settlement-local
    coordinates. In each piece, group 2 = faces touching the piece's edge or the footprint edge (attached *connected*,
    so pieces join each other and the countryside), group 1 = the rest (attached unconnected). One huge prefab stalls
    the engine for minutes; pieces of a few thousand faces load like cells. Returns [(suffix, bytes, faces)]."""
    nav = st.nav
    v = np.array(nav.vertices, dtype=np.float64)
    wx, wy = st.to_world(v[:, 0], v[:, 1])
    ox, oy = float(st.world[0]), float(st.world[1])
    lx, ly = wx - ox, wy - oy
    inside_fp = np.hypot(v[:, 0] - st.center[0], v[:, 1] - st.center[1]) <= st.radius
    near_edge_fp = np.hypot(v[:, 0] - st.center[0], v[:, 1] - st.center[1]) > st.radius - ring_width
    buckets = {}
    for f in nav.faces:
        if not all(inside_fp[i] for i in f['verts']):
            continue
        cx = float(np.mean([lx[i] for i in f['verts']])); cy = float(np.mean([ly[i] for i in f['verts']]))
        buckets.setdefault((int(np.floor(cx / tile)), int(np.floor(cy / tile))), []).append(f)
    out = []
    for (ix, iy), faces in sorted(buckets.items()):
        x0, y0 = ix * tile, iy * tile
        m = nmg.NavMesh(); m.trailer = nav.trailer
        remap, edge_map = {}, {}
        for f in faces:
            vs = []
            for i in f['verts']:
                if i not in remap:
                    remap[i] = len(m.vertices)
                    m.vertices.append((float(lx[i]), float(ly[i]), float(v[i, 2] + st.dz)))
                vs.append(remap[i])
            es = []
            for k in range(len(vs)):
                a, b = vs[k], vs[(k + 1) % len(vs)]
                key = (a, b) if a < b else (b, a)
                if key not in edge_map:
                    edge_map[key] = len(m.edges)
                    m.edges.append((-1, a, b, -1, -1, 0))
                es.append(edge_map[key])
            on_ring = any(near_edge_fp[i] or not (x0 + seam < lx[i] < x0 + tile - seam and y0 + seam < ly[i] < y0 + tile - seam)
                          for i in f['verts'])
            ints = list(f['ints']); ints[2] = 2 if on_ring else 1
            m.faces.append(dict(verts=vs, edges=es, ints=tuple(ints), flag=f['flag']))
        out.append((f'{ix}_{iy}', nmg.write(m), len(m.faces)))
    return out


def navmesh_prefab(st, nmg, ring_width=8.0):
    """The settlement's authored navmesh, clipped to its footprint and moved into world space, as an NMG9 prefab
    (group 1, so the streamer can shift/attach it like a cell tile). Returns (bytes, origin_xy)."""
    nav = st.nav
    v = np.array(nav.vertices, dtype=np.float64)
    keep_v = np.hypot(v[:, 0] - st.center[0], v[:, 1] - st.center[1]) <= st.radius
    out = nmg.NavMesh(); out.trailer = nav.trailer
    remap = {}
    wx, wy = st.to_world(v[:, 0], v[:, 1])
    ox, oy = float(st.world[0]), float(st.world[1])
    edge_map = {}
    for f in nav.faces:
        if not all(keep_v[i] for i in f['verts']):
            continue
        vs = []
        for i in f['verts']:
            if i not in remap:
                remap[i] = len(out.vertices)
                out.vertices.append((float(wx[i] - ox), float(wy[i] - oy), float(v[i, 2] + st.dz)))
            vs.append(remap[i])
        es = []
        for k in range(len(vs)):
            a, b = vs[k], vs[(k + 1) % len(vs)]
            key = (a, b) if a < b else (b, a)
            if key not in edge_map:
                edge_map[key] = len(out.edges)
                out.edges.append((-1, a, b, -1, -1, 0))
            es.append(edge_map[key])
        # Group 1 = interior (attached unconnected), group 2 = outer ring within ring_width of the footprint edge
        # (attached connected, so only these few faces are searched for joins to the countryside navmesh).
        ring = any(np.hypot(v[i, 0] - st.center[0], v[i, 1] - st.center[1]) > st.radius - ring_width for i in f['verts'])
        ints = list(f['ints']); ints[2] = 2 if ring else 1
        out.faces.append(dict(verts=vs, edges=es, ints=tuple(ints), flag=f['flag']))
    return nmg.write(out), (ox, oy)


def _cone(H, step, upper):
    """Exact slope envelope of H along both grid axes: upper = min over q of H(q) + step*(|di|+|dj|) (the highest
    ground no steeper than step per cell under every point), lower = the max counterpart. Separable, so one forward
    and one backward running min/max per axis is exact -- however tall the cliff. +-inf entries mean 'no constraint'."""
    out = H.astype(np.float64)
    acc = np.minimum.accumulate if upper else np.maximum.accumulate
    sgn = 1.0 if upper else -1.0
    for axis in (0, 1):
        o = np.moveaxis(out, axis, -1)
        ramp = np.arange(o.shape[-1], dtype=np.float64) * step * sgn
        fwd = acc(o - ramp, axis=-1) + ramp
        bwd = (acc((o + ramp)[..., ::-1], axis=-1))[..., ::-1] - ramp
        out = np.moveaxis(np.minimum(fwd, bwd) if upper else np.maximum(fwd, bwd), -1, axis)
    return out


def limit_slopes(H, sp, lock, max_deg=50.0):
    """Safety net for the world terrain (in place): no ground outside the settlements ends up steeper than max_deg
    along either grid axis (so at most ~59 deg diagonally) -- removes sheer walls left by seams, fjord walls, river
    trenches or tile joins, however tall. A cliff is cut back from the top and built up from the bottom by the same
    amount (mean of the upper and lower slope envelopes); ground that already obeys the limit does not move.
    Locked ground (settlement interiors, exactly their native scenes) never moves; free ground is held inside the
    slope cone of every locked cell, so it adapts to the settlements. Returns vertices changed."""
    step = np.tan(np.radians(max_deg)) * sp
    H0 = H.astype(np.float64)
    if lock.any():
        ub = _cone(np.where(lock, H0, np.inf), step, True)
        lb = _cone(np.where(lock, H0, -np.inf), step, False)
        squeezed = lb > ub     # two settlements too close for their height difference: meet half way
        mid = 0.5 * (lb + ub)
        ub = np.where(squeezed, mid, ub)
        lb = np.where(squeezed, mid, lb)
    else:
        ub, lb = np.full(H.shape, np.inf), np.full(H.shape, -np.inf)
    Hc = np.clip(H0, lb, ub)
    E = 0.5 * (_cone(Hc, step, True) + _cone(Hc, step, False))
    out = np.where(lock, H0, np.clip(E, lb, ub))
    changed = int((np.abs(out - H0) > 0.01).sum())
    H[...] = out
    return changed
