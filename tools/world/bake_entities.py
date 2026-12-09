"""Bakes the settlements into the open-world scene itself: each settlement's own scene.xscene entities are copied,
whole subtrees and all (nested groups, child overrides, scripts, lights, physics), under one parent entity per
settlement whose transform places the settlement in the world. The engine then loads every wall, gate and prop
natively with the scene -- nothing is spawned at runtime.

Kept: root entities of the peacetime variant (civilian, highest upgrade level; tagged cwe_c / cwe_cs) inside the
settlement footprint. Siege-only props stay out (NativeSettlementLoader spawns them when a siege starts).
Dropped: far backdrop / horizon / editor helpers (settlements.FAR_BACKDROP), entities whose scripts need the
settlement scene's own paths (barrier_builder & co.), and <levels> tags (the open world has no upgrade levels; the
variant is chosen here). CastleGate navmesh ids are pointed at an unused id: the gate passage faces are baked into
the world navmesh under their own ids, which the loader switches.
"""
import collections
import math
import os
import pickle
import re
import zlib
import xml.etree.ElementTree as ET

import settlements as stl

NL = chr(10)
CACHE_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache')
UNUSED_FACE_ID = '999999'
# Scripts that build themselves from the source scene's paths / spline data, or run the source scene's own mission
# logic: without those they fail or do nothing.
DROP_SCRIPTS = re.compile(r'barrier_builder|path_|_path|spline|road_builder|scene_border', re.I)
# Script components taken off baked entities (the entity and its meshes stay): battle/siege AI markers, town-mission
# markers and usable points, and NavigationMeshDeactivator (it switches off navmesh face ids of the settlement's own
# scene, which mean other faces in the world). Natively loaded they all start; the custom battle's deployment
# crashed on them.
STRIP_SCRIPTS = re.compile(
    r'^(StrategicArea|TacticalPosition|TacticalRegion|WallSegment|NavigationMeshDeactivator|SpawnPointDebugView|SceneLeveler|'
    r'StandingPointWithWeaponRequirement|StandingPointWithVolumeBox|StonePile|TrajectoryVisualizer|PatrolArea|WorkshopAreaMarker|'
    r'CommonAreaMarker|AnimationPoint|ChairUsePoint|UsablePlace|Chair|VolumeBox|PlayMusicPoint|AnimalSpawnSettings|MusicianGroup|'
    r'SynchedMissionObject)$')


def _xscene(scene, scene_obj_dirs):
    return next((os.path.join(d, scene, 'scene.xscene') for d in scene_obj_dirs
                 if os.path.exists(os.path.join(d, scene, 'scene.xscene'))), None)


_ROOTS = {}   # scene -> (stamp, bits, roots): each scene's pickle read once per process


def scene_roots(scene, scene_obj_dirs):
    """(level bits, [root <game_entity> as XML text]) of a settlement scene, cached on disk (xscene parsing costs
    seconds) and in memory: a build asked ~800 times for ~230 scenes (apply_supports, the bake's 568 settlements, the
    siege and wall-ground ids), and every pickle open can wait seconds behind Defender's scan queue (2026-10-20). The
    callers only read the list."""
    xp = _xscene(scene, scene_obj_dirs)
    if xp is None:
        return {}, []
    stamp = (os.path.getsize(xp), os.path.getmtime(xp))
    hit = _ROOTS.get(scene)
    if hit is not None and hit[0] == stamp:
        return hit[1], hit[2]
    bits, roots = _scene_roots_read(scene, xp, stamp)
    _ROOTS[scene] = (stamp, bits, roots)
    return bits, roots


def _scene_roots_read(scene, xp, stamp):
    cp = os.path.join(CACHE_DIR, scene + '.entities.pkl')
    if os.path.exists(cp):
        try:
            with open(cp, 'rb') as fh:
                c = pickle.load(fh)
            if c['stamp'] == stamp:
                return c['bits'], c['roots']
        except Exception:
            pass
    root = ET.parse(xp).getroot()
    lv = root.find('levels')
    bits = {l.get('name'): int(l.get('mask')) for l in lv} if lv is not None else {}
    ents = root.find('entities')
    roots = [ET.tostring(e, encoding='unicode') for e in (ents if ents is not None else []) if e.tag == 'game_entity']
    os.makedirs(CACHE_DIR, exist_ok=True)
    with open(cp, 'wb') as fh:
        pickle.dump(dict(stamp=stamp, bits=bits, roots=roots), fh, protocol=pickle.HIGHEST_PROTOCOL)
    return bits, roots


def _mask(e, bits):
    lv = e.find('levels')
    if lv is None or not len(lv):
        return -1
    return sum(bits.get(l.get('name'), 0) for l in lv)


def _pos(e):
    tr = e.find('transform')
    if tr is None:
        return 0.0, 0.0, 0.0, 0.0
    p = [float(x) for x in tr.get('position', '0,0,0').split(',')]
    rz = float(tr.get('rotation_euler', '0,0,0').split(',')[2])
    return p[0], p[1], p[2], rz


def _meshes(e):
    comps = e.find('components')
    return ' '.join(c.get('name', '') for c in comps if c.tag == 'meta_mesh_component') if comps is not None else ''


# Prefabs that exist in the loaded modules (set by bake): seen instantiated in a harvested scene, or defined in a
# module's Prefabs xml. A reference to any other (e.g. a War Sails prefab such as ship_connection_plank_no_physics in a
# build without the DLC) crashes the engine when it sits in a prefab file -- the "prefab not found" error message
# dereferences a scene that does not exist yet.
KNOWN_PREFABS = None
# Prefabs whose own definition carries a script that only works inside its kind of mission: siege deployment points
# (DeploymentPoint.AfterMissionStart looks up a siege tower and crashes the battle when there is none), siege engines
# and their spawners, conversation/character spawners. Entities using them are left out.
MISSION_ONLY_SCRIPTS = re.compile(r'^(DeploymentPoint|SiegeTower|SiegeLadder|BatteringRam|Ballista|Mangonel|Trebuchet|'
                                  r'FireBallista|FireMangonel|FireTrebuchet|\w*Spawner|StonePile)$')
MISSION_ONLY_PREFABS = set()
# Each prefab's own root tags (e.g. outer_gate, sp_* spawn tags). A <tags> element on an instance replaces them, so the
# tag the bake adds (cwe_c / cwe_cs) must carry them along.
PREFAB_TAGS = {}
# Reflection / GI probes: the engine keeps every probe's cube map in one texture array, capped by D3D11 at 2048
# slices (~341 cubes); all settlements' probes together exceed it ("create_texture_array failed"). The world keeps
# its own global probe.
PROBE_PREFABS = re.compile(r'^(envmap_prop|local_envmap_prop|prt_border_probe|partial_gi_baker)$')


def own_prefabs(module_dir):
    """The prefabs our own module defines (module_dir/Prefabs/**/*.xml), e.g. G3's cwe_rocks_prefabs.xml. known_prefabs reads the
    native modules only, so a check against it alone found none of the rock pilot's boulders (build 45)."""
    import glob
    out = set()
    for f in glob.glob(os.path.join(module_dir, 'Prefabs', '**', '*.xml'), recursive=True):
        try:
            out.update(top.get('name') for top in ET.parse(f).getroot() if top.tag == 'game_entity' and top.get('name'))
        except ET.ParseError:
            print(f'own prefabs: {f} does not parse, left out')
    return out


def known_prefabs(module_dir, naval=False):
    """Every prefab the loaded modules have (defined in a module Prefabs xml, or seen instantiated in a harvested scene
    -- asset-package prefabs); also fills MISSION_ONLY_PREFABS. naval: the scene will load with the War Sails DLC
    (run_autotest.ps1 -Naval), so its prefabs count too; otherwise harvests made with the DLC loaded (summary.txt
    modules=...NavalDLC...) are not trusted, they can name DLC prefabs."""
    import glob
    seen = set()
    modules = os.path.dirname(module_dir)
    for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle') + (('NavalDLC',) if naval else ()):
        for f in glob.glob(os.path.join(modules, m, 'Prefabs', '**', '*.xml'), recursive=True):
            for top in ET.parse(f).getroot():
                if top.tag != 'game_entity':
                    continue
                seen.add(top.get('name'))
                tg = top.find('tags')
                if tg is not None and top.get('name') not in PREFAB_TAGS:
                    PREFAB_TAGS[top.get('name')] = [t.get('name') for t in tg.findall('tag') if t.get('name')]
                if any(MISSION_ONLY_SCRIPTS.match(sc.get('name', '')) for sc in top.iter('script')):
                    MISSION_ONLY_PREFABS.add(top.get('name'))
    for f in glob.glob(os.path.join(module_dir, 'harvest', '*', 'entities.tsv')):
        if not naval and _harvested_with_dlc(os.path.dirname(f)):
            continue
        with open(f, encoding='utf-8') as fh:
            seen.update(p for p in (line.split(chr(9), 1)[0] for line in fh) if p)
    return seen


def grids_sea(water):
    """The sea level a water sampler compares with (build_native_scene's water_t carries it), for the bake's key."""
    return getattr(water, 'sea', None)


def _harvested_with_dlc(harvest_dir):
    try:
        with open(os.path.join(harvest_dir, 'summary.txt'), encoding='utf-8') as fh:
            return any(line.startswith('modules=') and 'NavalDLC' in line for line in fh)
    except OSError:
        return False


def _ring(e):
    return stl.edge_ring(e.get('prefab')) or stl.edge_ring(e.get('name')) or stl.edge_ring(_meshes(e))


def _drop(e):
    key = (e.get('prefab') or '') + ' ' + (e.get('name') or '')
    if e.get('name', '').startswith('__') or stl.FAR_BACKDROP.search(key) or stl.FAR_BACKDROP.search(_meshes(e)):
        return True
    if _ring(e):
        return True
    if e.get('prefab') and KNOWN_PREFABS is not None and e.get('prefab') not in KNOWN_PREFABS:
        return True
    if e.get('prefab') in MISSION_ONLY_PREFABS or PROBE_PREFABS.match(e.get('prefab') or ''):
        return True
    for sc in e.iter('script'):
        if DROP_SCRIPTS.search(sc.get('name', '')):
            return True
    return False


def _clean(e, civ, stats):
    """In place: drop excluded / other-variant children, strip <levels>, neutralise CastleGate navmesh ids."""
    lv = e.find('levels')
    if lv is not None:
        e.remove(lv)
    scripts = e.find('scripts')
    if scripts is not None:
        for sc in list(scripts):
            if STRIP_SCRIPTS.match(sc.get('name', '')) or sc.get('name') in ('ReflectionCapturer', 'gi_partial_bake_probe'):
                scripts.remove(sc)
                stats['scripts_stripped'] = stats.get('scripts_stripped', 0) + 1
        if not len(scripts):
            e.remove(scripts)
    for sc in e.iter('script'):
        if sc.get('name') == 'CastleGate':
            for v in sc.iter('variable'):
                if v.get('name') in ('NavigationMeshId', 'NavigationMeshIdToDisableOnOpen'):
                    v.set('value', UNUSED_FACE_ID)
            stats['gates'] += 1
    ch = e.find('children')
    if ch is not None:
        for c in list(ch):
            if c.tag != 'game_entity':
                continue
            if c.get('_index_') is None and (_drop(c) or not civ(_mask(c, stats['bits']))):
                ch.remove(c)
                stats['nested_dropped'] += 1
            else:
                _clean(c, civ, stats)


# Floating props (float_scan.py): kinds that hang from or lean on other things by design, kinds that can carry other
# props, and kept kinds never judged (rocks and cliffs -- carriers themselves, often half buried -- and invisible helpers).
HANGING = re.compile(r'torch|banner|flag|lamp|lantern|sign|beam|rope|chain|cloth|curtain|shelf|window|candle|light|'
                     r'chandelier|hook|net|decal|particle|smoke|fire|sound|bird|vine|ivy|moss', re.I)
STRUCTURE = re.compile(r'wall|tower|keep|gate|house|castle|building|rock|cliff|stone|platform|stair|bridge|floor|roof|'
                       r'pier|dock|scaffold|palisade|fence|barrier|hill|ground|terrain|mound|base|foundation|ruin|'
                       r'arch|column|pillar|crag|outcrop|boulder|heap|pile|deck|ship|boat|tent|hut|shed|barn|mill|'
                       r'well|market|stall|cart|table|_a$|_b$', re.I)
# --float-native (D078, 2026-11-27, default off; build_native_scene sets FLOAT_NATIVE). The plain HANGING above matches
# inside words: 'rope' in 'european', so every european_* piece (2,670 in rm89vc9) was skipped as hanging and never
# counted as support, and Sargot's houses stood 24-34 m over the valley road. Under the switch: the hanging kinds match
# whole name parts only (a word between non-letters, an optional plural s); support must chain down to the ground; and a
# building with nothing under it is seated or dropped whether or not a dropped carrier was under it.
FLOAT_NATIVE = False
HANGING_WORDS = HANGING.pattern
HANGING_PARTS = re.compile(r'(?<![a-z])(?:' + HANGING_WORDS + r')s?(?![a-z])', re.I)
FLOAT_GROUNDED = 3.0   # m: a structure this close to its scene's ground stands on it (the chain's start; a wall on a slope)
FLOAT_GATE_M = 6.0     # m: the gate -- a kept building this far up with no grounded structure under it fails the build
# Under --float-native, names that only look like structures (cwe_fb2\d078\NAME_AUDIT.md on rm89vc9): markers and
# props matched by STRUCTURE / FLOAT_DROPPABLE words inside longer words (arch in strategic_archer_point, 2,332
# pieces; table in sp_notables_parent; keep in tavernkeeper_knife; hut in window_shutter; ground in
# battleground_fire_smoke; pile in market_melonPile; well in inkwell). They neither carry nor are dropped as buildings.
NOT_STRUCTURE = re.compile(r'^sp_|(^|_)(strategic|tactical)_|spawn|archer|archery|notable|unsittable|tavernkeeper|shutter|'
                           r'battleground|inkwell|market_\w*pile', re.I)


def structure(key):
    return bool(STRUCTURE.search(key)) and not hanging(key) and not (FLOAT_NATIVE and NOT_STRUCTURE.search(key))


# Under --float-native only whole buildings are seated or dropped for having nothing under them: never the stacked parts
# of a wall, keep, tower or roof (their supports are often big pieces whose origin is far off; the first census on
# rm89vc9 seated upper wall levels and dropped Sargot's keep parts).
NATIVE_BUILDING = re.compile(r'(?<![a-z])(house|houses|barn|hut|shed|mill|tent|building|cottage|stable|storehouse)(?![a-z])', re.I)
NATIVE_KINDS = ('town', 'castle')
NATIVE_PART = re.compile(r'wall|keep|tower|roof|corner|part|interior|door|window|stair|platform|grandstand|gate|arena', re.I)


def droppable(key):
    """A kind the float passes may move: under --float-native, whole buildings only (seated 1-6 m; higher ones get
    their ground raised by settlements.apply_footings, never dropped)."""
    if not FLOAT_NATIVE:
        return bool(FLOAT_DROPPABLE.search(key)) and not FLOAT_KEEP.search(key)
    return (bool(NATIVE_BUILDING.search(key)) and not NATIVE_PART.search(key) and not FLOAT_KEEP.search(key)
            and not NOT_STRUCTURE.search(key))


def hanging(key):
    return bool((HANGING_PARTS if FLOAT_NATIVE else HANGING).search(key))
INERT = re.compile(r'^_barrier|_barrier_|^rock|^cliff|boulder|^stone_|invisible|collider|^_', re.I)
FLOAT_DROP = 6.0     # m above the scene's own ground with nothing kept under it: dropped (it rested on a dropped carrier)
FLOAT_DROP_WALLED = 20.0   # the same inside the walled radius, above roof and wall-walk height
# Structures that natively stand on something the bake drops (an outer mesh's crag, a backdrop mountain) and that
# nothing kept carries are SEATED on the scene's ground when they float FLOAT_SEAT_MIN..FLOAT_SEAT_MAX m (their origin
# on it, FLOAT_SEAT_SINK m into it, as a foundation): Seonon (battania_town_b) kept 18 such roots 1-16 m in the air
# -- ruinous walls, a gatehouse, a storehouse, a castle wall (S5's float scan, 2026-10-24). Higher ones are dropped.
FLOAT_SEAT_MIN, FLOAT_SEAT_MAX, FLOAT_SEAT_SINK = 1.0, 20.0, 0.3
# Footings (coordinator 2026-10-24, decision C): the world's fine ground (3.18 m) cannot hold the scene's 0.78 m steps,
# so under a wall, stair or bridge end it can lie lower than the native base (Epicrotea: 126 of 280 walls more than
# 0.3 m, the gate bridge's end slabs 1.35-1.52 m). Such a piece is lowered onto our ground -- its foundation sinks, its
# feet are never in the air -- by the deepest gap over a FOOTING_HALF m square round its origin, when that gap is over
# FOOTING_GAP m (at most FOOTING_MAX). Houses wait for the finer ground (level 11/12 on town nodes).
FOOTING = re.compile(r'wall|tower|gate|corner|battlement|rampart|stair|steps|ramp|bridge_end|bridge_wide_extension', re.I)
FOOTING_NOT = re.compile(r'house|torch|banner|decal|_barrier|sp_|spawn|wallpaper|ladder', re.I)
FOOTING_HALF, FOOTING_GAP, FOOTING_MAX = 4.0, 0.3, 3.5
# Only built scenery is ever dropped for floating (spawn sets, landing points, cameras, levellers, ships stay).
FLOAT_DROPPABLE = re.compile(r'ruin|house|wall|tower|keep|castle|corner|scaffold|fence|palisade|heap|structure|hut|'
                             r'shed|barn|mill|tent|arena|bridge|gate|stair|platform|building|debris|rubble', re.I)
FLOAT_KEEP = re.compile(r'^sp_|(^|\s)sp_|landing|icon_|camera|leveler|_set\b|spawn|ship|dromon|boat', re.I)
# Dropped kinds that can carry props, and how far sideways one may be from a prop it carries (outer meshes are big).
CARRIER = re.compile(r'outer_?mesh|rock|cliff|stone|crag|outcrop|boulder|terrain|ground|hill|mound|mountain', re.I)
OUTER = re.compile(r'outer_?mesh', re.I)


def carrier_under(carriers, x, y, z, reach=12.0, outer_reach=600.0):
    """The nearest dropped carrier (key, x, y, z) lower than z and within reach sideways (outer meshes: outer_reach)."""
    best = None
    for c in carriers:
        if c[3] > z + 0.5:
            continue
        d = math.hypot(c[1] - x, c[2] - y)
        if d < (outer_reach if OUTER.search(c[0]) else reach) and (best is None or d < best[0]):
            best = (d, c)
    return best


def entity_key(e):
    return ' '.join(x for x in (e.get('prefab') or '', e.get('name') or '', _meshes(e)) if x)


# --float-native's ground (the user, 11-27: "Why did you remove buildings?" -- settlements keep their native look):
# nothing is dropped; under a building floating more than FLOAT_DROP m, settlements.apply_footings raises the
# settlement's own ground to meet its footing -- a flat pad FOOT_PLATEAU m round its origin, FOOT_BELOW m under it,
# graded down at FOOT_GRADE degrees to the old ground. Houses lifted over FOOT_FLAG_LIFT m or left on ground steeper
# than FOOT_FLAG_SLOPE degrees are flagged in the census (float_native_ground_<world>.tsv) as shots to judge.
FOOT_PLATEAU, FOOT_BELOW, FOOT_GRADE = 7.0, 0.1, 45.0
FOOT_FLAG_LIFT, FOOT_FLAG_SLOPE = 30.0, 45.0


def footing_items(st, scene_obj_dirs):
    """A town's or castle's roots as settlement_group judges them -- its own wall level, not dropped by kind, inside
    its own ground -- as unsupported() items (key, x, y, z, judged), before any ground or bake (apply_footings)."""
    bits, roots = scene_roots(st.scene, scene_obj_dirs)
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
    out = []
    for text in roots:
        e = ET.fromstring(text)
        if not civ(_mask(e, bits)) or _drop(e) or e.find('transform') is None:
            continue
        x, y, z, _ = _pos(e)
        leaf = bool(e.get('prefab') or e.find('children') is None)
        if leaf and not _inside(st, x, y):
            continue
        out.append((entity_key(e), x, y, z, leaf))
    return out


def grounded(k, lift, structural, reach=12.0):
    """--float-native: which structural items stand on the ground through a chain of structures -- on their scene's
    ground (within FLOAT_GROUNDED m) or with a grounded structure under them (origin within `reach` m sideways and
    between 40 m below and 0.5 m above), lowest first. A floating house held only by another floating house is not."""
    import numpy as np
    n = len(k)
    g = np.zeros(n, dtype=bool)
    g[structural & (lift <= FLOAT_GROUNDED)] = True
    order = np.argsort(k[:, 2], kind='stable')
    for _ in range(8):   # lowest first; repeated for supports at the same height met in the other order
        changed = False
        for i in order:
            if g[i] or not structural[i]:
                continue
            d = np.hypot(k[:, 0] - k[i, 0], k[:, 1] - k[i, 1])
            under = g & (d < reach) & (k[:, 2] <= k[i, 2] + 0.5) & (k[:, 2] >= k[i, 2] - 40.0)
            under[i] = False
            if under.any():
                g[i] = changed = True
        if not changed:
            break
    return g


def unsupported(st, items, min_lift, reach=12.0, beyond=None):
    """Indices of items (key, x, y, z, judged) standing more than min_lift m above the settlement scene's own ground
    (st.scene_height) with no structural kept item under them -- origin within `reach` m sideways and between 40 m
    below and 0.5 m above -- and not of a hanging or inert kind. beyond: only items farther than that from the centre
    (the walled interior's roofs, walls and platforms carry props whose ground is far below). judged False: a carrier
    for others but never judged itself (plain groups)."""
    import numpy as np
    if not items:
        return []
    k = np.array([[it[1], it[2], it[3]] for it in items], dtype=np.float64)
    lift = k[:, 2] - st.scene_height(k[:, 0], k[:, 1])
    structural = np.array([structure(it[0]) for it in items])
    if FLOAT_NATIVE:
        structural = structural & grounded(k, lift, structural, reach)
    out = []
    for i, it in enumerate(items):
        if not it[4] or lift[i] <= min_lift or hanging(it[0]) or INERT.search(it[0]):
            continue
        if beyond is not None and math.hypot(k[i, 0] - st.center[0], k[i, 1] - st.center[1]) <= beyond:
            continue
        d = np.hypot(k[:, 0] - k[i, 0], k[:, 1] - k[i, 1])
        below = (d < reach) & (k[:, 2] <= k[i, 2] + 0.5) & (k[:, 2] >= k[i, 2] - 40.0) & structural
        below[i] = False
        if not below.any():
            out.append(i)
    return out


# A hideout's raid and stealth markers (left to a raid layer, HIDEOUTS_RESEARCH B7) and its barrier walls (the world has
# its own edges; they would make the camp enterable one way only).
HIDEOUT_DROP = re.compile(r'^(stealth_box|dynamic_patrol_area|common_area|stealth_area|_barrier|barrier_builder|'
                          r'hideout_boss_fight|sp_hideout|sp_attacker|patrol_point)', re.I)


# Sea gates native blocks (its port is a menu scene; ours are physical, so the gate must lead to the quay): per scene,
# circles (scene x, y, r) whose blocking clutter and invisible barriers are left out (coordinator 2026-10-21, the user's
# Epicrotea playtest: a cart, sacks, barrels, tables, crates, planks and two _barrier_04x04m filled the sea-gate arch).
SEA_GATE_CLEAR = {'empire_town_g': [(474.8, 491.0, 3.5)]}
SEA_GATE_JUNK = re.compile(r'^(_barrier_04x04m|crate|bd_cart|bd_table|bd_sack|bd_barrel|wooden_platform_2_plank_[a-e]$)', re.I)


def _sea_gate_junk(st, e, x, y):
    for cx, cy, r in SEA_GATE_CLEAR.get(st.scene, ()):
        if math.hypot(x - cx, y - cy) <= r and SEA_GATE_JUNK.match(e.get('prefab') or e.get('name') or ''):
            return True
    return False


# --bake-group-origin (D050, audit 11-27; default off; build_native_scene sets it): a root with its own meshes and children
# is judged by its own origin like any piece (settlement_group).
GROUP_OWN_ORIGIN = False


# --boulder-rule DEG (audit 11-27 (d), looks finding 8; default off; build_native_scene sets it): a settlement's big rock (a
# cliff rock, a big terrain or map rock) stays only where the world's final ground is rocky -- steeper than DEG somewhere within
# BOULDER_R m -- and sinks there to BOULDER_SINK m under the lowest ground round its origin (at most BOULDER_SINK_MAX); on flat
# ground it goes (rm89vc11: 226 native cliff rocks on pasture, town_V1's rock_cliff_b on the R1 road's verge). Not in hideouts
# (their rocks are the camp's cover and its cliff).
BOULDER_RULE = []
BIG_ROCK = re.compile(r'rock_cliff|cliff_rock|terrain_\w*rock_big|map_rock_big|rock_big|boulder|crag|outcrop|mountain_rock|rock_huge|big_rock', re.I)
BIG_ROCK_NOT = re.compile(r'bridge|decal|_small|pebble|floorstone|ground_rock', re.I)
BOULDER_R, BOULDER_CONTACT, BOULDER_SINK, BOULDER_SINK_MAX = 12.0, 4.0, 0.3, 3.0


def boulder_fate(st, p_, ground, cx0, cy0):
    """--boulder-rule: None (drop: flat all round) or the change to the rock's z (<= 0: sunk into its slope), from the world's
    ground round its origin (p_: scene frame position)."""
    wx, wy = st.to_world(p_[0], p_[1])
    gx, gy = float(wx) - cx0, float(wy) - cy0
    g0 = ground(gx, gy)
    steep, low = 0.0, g0
    for k in range(16):
        c, s_ = math.cos(k * math.pi / 8), math.sin(k * math.pi / 8)
        for r in (BOULDER_CONTACT, 8.0, BOULDER_R):
            h = ground(gx + r * c, gy + r * s_)
            steep = max(steep, math.degrees(math.atan(abs(h - g0) / r)))
            if r == BOULDER_CONTACT:
                low = min(low, h)
    if steep <= float(BOULDER_RULE[0]):
        return None
    z = p_[2] + st.dz
    return -min(max(z - (low - BOULDER_SINK), 0.0), BOULDER_SINK_MAX)


# (vc12 plan gate 11-30: the rule sank rocks that houses stand on -- 2 under town_B5's pict_houses, 1 under castle_B1's barn,
# left 1.3-3.0 m in the air.) A rock with a building or structure's origin within BOULDER_SUPPORT_R m of it and from
# BOULDER_SUPPORT_DZ[0] to [1] m over its own origin is a support: neither sunk nor dropped.
BOULDER_SUPPORT_R, BOULDER_SUPPORT_DZ = 9.0, (-1.0, 20.0)


def boulder_loads(roots):
    """Scene positions (x, y, z) of the settlement's buildings and structures (GROUP_KEEP, not rocks), roots and the members
    of plain groups: what a rock may carry (--boulder-rule)."""
    out = []
    for text in roots:
        try:
            e = ET.fromstring(text)
        except ET.ParseError:
            continue
        x, y, z, rz = _pos(e)
        k_ = entity_key(e)
        if GROUP_KEEP.search(k_) and not BIG_ROCK.search(k_):
            out.append((x, y, z))
        ch = e.find('children')
        if ch is None:
            continue
        c_, s_ = math.cos(rz), math.sin(rz)
        for c in ch:
            if c.tag != 'game_entity':
                continue
            kc = entity_key(c)
            if GROUP_KEEP.search(kc) and not BIG_ROCK.search(kc):
                lx, ly, lz, _ = _pos(c)
                out.append((x + c_ * lx - s_ * ly, y + s_ * lx + c_ * ly, z + lz))
    return out


def boulder_supports(p_, loads):
    """--boulder-rule: True when a building or structure stands on the rock at scene position p_ (boulder_loads)."""
    for x, y, z in loads:
        if (math.hypot(x - p_[0], y - p_[1]) <= BOULDER_SUPPORT_R
                and BOULDER_SUPPORT_DZ[0] <= z - p_[2] <= BOULDER_SUPPORT_DZ[1]):
            return True
    return False


def _inside(st, x, y):
    return math.hypot(x - st.center[0], y - st.center[1]) <= float(st.outer_at_scene(x, y))


# A building is never cut (the user, 11-28, option B: the outlying native buildings stay and the land is brought to them):
# --bake-group-origin cuts only what is not one -- heaps, carts, debug_lod_mesh pieces.
GROUP_KEEP = re.compile(r'(?<![a-z])(house|houses|hut|huts|barn|shed|mill|tent|building|cottage|stable|storehouse|storage|'
                        r'granary|tavern|smithy|chapel|church|shrine)(?![a-z])|wall|tower|keep|gate|door|castle|ruin|bridge', re.I)


def group_root_outside(st, e, x, y):
    """--bake-group-origin: a root with children that carries its own meshes, standing past the settlement's own ground, and
    not a building (GROUP_KEEP)."""
    return GROUP_OWN_ORIGIN and bool(_meshes(e)) and not GROUP_KEEP.search(entity_key(e)) and not _inside(st, x, y)


# A settlement's own river props (boats, ships, jetties, piers, docks) where its water is not in the world (inland, no
# settlement water planes): left high and dry on the grass (playtest 1, Epicrotea).
WATER_PROPS = re.compile(r'ship|boat|longship|dromon|jetty|dock|pier|wharf|harbou?r|mooring|rowboat|fishnet|fishing_net|'
                         r'oar_|_oar|paddle', re.I)
# Ground cover: stands on the scene's 1 m ground, but the world under it is that ground resampled on its 12.7 m grid --
# metres off on ridges, so grass, turf, bushes and loose rocks floated or sank (playtest 1). Re-seated by the local
# difference between the world's ground and the scene's; buildings and walls keep the scene's heights (they must meet).
# Boat hulls only, by exact prefab (a loose 'ship_|boat' pattern took 1,033 shipyard scaffolds, shipyard walls and the
# naval spawn points sp_*ship* at the water line out of build 20).
BOATS = re.compile(r'^(ship_[a-z]|ship_fishing|fishing_boat|dromon|longship|rowboat)$', re.I)
GROUND_COVER = re.compile(r'grass|turf|bush|shrub|tree|plant|flower|weed|fern|moss|bramble|nettle|reed|ivy|clover|'
                          r'rock|stone|boulder|pebble|decal|dirt|mud|straw|hay|leaves|leaf|stump|branch|_log|log_|twig', re.I)
GROUND_COVER_NOT = re.compile(r'wall|house|tower|gate|keep|castle|fence|palisade|bridge|platform|stair|building|ruin|'
                              r'roof|floor|arch|column|pillar|well|statue|bench|table|road|path', re.I)
# Loose clutter on the ground (sacks, barrels, carts, a market table): where the world's 12.7 m ground stands above the
# scene's own under it, it was buried up to a metre (towns lane outdoors check, 2026-10-20: Epicrotea 8, Quyaz 15).
# Lifted (never lowered: paving and floors keep the scene's heights) by that difference when it rests on the scene's
# ground, capped at LOOSE_LIFT_MAX; what stands on a lifted piece (a pot on the table) goes up with it.
LOOSE = re.compile(r'(^|_)(sack|barrel|bucket|basket|crate|cart|wheel|table|tablecloth|chair|stool|bench|pot|pottery|jar|'
                   r'amphora|bottle|bowl|plate|cup|anvil|bale|firewood|woodpile|heap|pile|chest|trough|bag|box|'
                   r'merchandise|goods|cloth|rug|carpet|urn|shop_prop|armor|armour|rack|target|ladder|torch_outdoors|'
                   r'torch_long|wood_heap|stand)', re.I)
LOOSE_NOT = re.compile(r'(^|_)(wall|house|tower|gate|keep|castle|fence|palisade|bridge|platform|stair|building|roof|'
                       r'floor|arch|column|pillar|well|statue|road|path|ship|boat)|^sp_|^bo_', re.I)
LOOSE_REST = (-0.6, 0.4)      # its height over the scene's ground for "resting on it", m
LOOSE_LIFT_MAX = 4.0           # 1.5 left Quyaz's baskets and Marunath's sack heaps 0.4-2 m under (ground 2-3.5 m above)
# Lowered too, where the world's ground lies under the scene's (Epicrotea, user's playtest on build 32: crates, sacks,
# armoury racks, a ladder, pots and standing torches 0.5-1.5 m in the air): by at most LOOSE_LOWER_MAX, and not where a
# floor-like piece (FLOOR_NEAR) has its origin within LOOSE_FLOOR_REACH m and just under it -- the piece may stand on it.
LOOSE_LOWER_MAX = 2.0
FLOOR_NEAR = re.compile(r'floor|platform|deck|pier|dock|stall|bazaar|market|bridge|stair', re.I)
LOOSE_FLOOR_REACH = 6.0
LOOSE_CARRY = (1.5, 2.0)      # a carried piece: within 1.5 m across of a lifted one and up to 2 m above it
# Native as authored off its own scene's ground (towns lane outdoors check, 2026-10-20: platform fences, wall buckets,
# log piles, a cart heap in a cellar): beyond these, a root is listed in native_offground_<scene>.tsv.
OFFGROUND_UP, OFFGROUND_DOWN = 0.4, 0.1
OFFGROUND_KINDS = ('town', 'castle', 'village')   # where the tests look (409,819 rows over every settlement was too many)


def settlement_group(st, scene_obj_dirs, cx0, cy0, stats, ground=None, water=None):
    """XML text of one settlement's parent entity (placed in the world) holding its baked entities."""
    bits, roots = scene_roots(st.scene, scene_obj_dirs)
    if getattr(st, 'hybrid', None):   # the core edit layer (hybrid_build.py, HYBRID_WORLD.md); absent in today's world
        import hybrid_build
        roots = hybrid_build.edit_roots(st, roots)
    stats['bits'] = bits
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)   # (its own wall level)
    siege = stl.variant_filter(bits, stl.variant_for(st.id, 'siege')) if bits else (lambda m: True)
    hideout = st.kind == 'hideout'
    if hideout:
        # A hideout's group is the abandoned camp (loader state c); the occupied camp's own props (fires, loot, tents
        # ...: settlements.hideout_variant 's') come from its prop rows when the loader's second state is set.
        civ = siege = stl.hideout_filter(bits) if bits else (lambda m: True)
    kids = []
    loose = []      # (kids index, scene x, y, z, height over the scene's ground, world ground - scene ground there)
    offground = []  # (kids index, key, native z, height over the scene's ground) beyond OFFGROUND_UP / _DOWN
    carriers = []   # dropped roots that can carry props (float test below)
    b_loads = None  # --boulder-rule: the settlement's buildings and structures (boulder_loads), read once when a rock needs it
    for text in roots:
        e = ET.fromstring(text)
        m = _mask(e, bits)
        if not civ(m):
            stats['other_variant'] += 1
            continue
        if hideout and HIDEOUT_DROP.match(e.get('prefab') or e.get('name') or ''):
            stats['hideout_markers'] = stats.get('hideout_markers', 0) + 1
            continue
        if hideout and 'c' not in stl.hideout_variant(entity_key(e)):
            stats['hideout_occupied_only'] = stats.get('hideout_occupied_only', 0) + 1
            continue
        if _sea_gate_junk(st, e, *_pos(e)[:2]):
            stats['sea_gate_cleared'] = stats.get('sea_gate_cleared', 0) + 1
            continue
        if _drop(e):
            stats['dropped'] += 1
            if CARRIER.search(entity_key(e)) and not _ring(e):   # (the ring's origin carries nothing)
                carriers.append((entity_key(e), *_pos(e)[:3]))
            continue
        x, y, _, rz = _pos(e)
        if e.get('prefab') or e.find('children') is None:
            if not _inside(st, x, y):
                stats['outside'] += 1
                if CARRIER.search(entity_key(e)):
                    carriers.append((entity_key(e), *_pos(e)[:3]))
                continue
        else:
            # A plain group (often at the origin): keep the members inside the footprint.
            if group_root_outside(st, e, x, y):
                # --bake-group-origin (D050): a root with its own mesh AND children is a piece, not a plain group: its own
                # origin is tested. Before, its children were cut and the root kept, standing on ground the settlement no
                # longer holds (hut_b_fishing 279 m out of village_V1_1, 14 m over the fields: 40 roots in rm89vc11).
                stats['outside'] += 1
                stats['group_origin_outside'] = stats.get('group_origin_outside', 0) + 1
                if CARRIER.search(entity_key(e)):
                    carriers.append((entity_key(e), *_pos(e)[:3]))
                continue
            ch = e.find('children')
            c_, s_ = math.cos(rz), math.sin(rz)
            for c in list(ch):
                if c.tag != 'game_entity' or c.get('_index_') is not None:
                    continue
                lx, ly, _, _ = _pos(c)
                if not _inside(st, x + c_ * lx - s_ * ly, y + s_ * lx + c_ * ly):
                    ch.remove(c)
                    stats['outside'] += 1
            if not len(ch) and not _meshes(e):
                continue
        if (water is not None and BOATS.match(e.get('prefab') or '') and getattr(st, 'water', None) is not None and st.water > -50
                and -2.5 <= _pos(e)[2] - st.water <= 1.5):
            # Afloat in its own scene, but the world has no water at its level there (a harbour the fill left out: its
            # scene's water stands metres over the valley around it): no boat on dry ground (naval lane, 144 boats).
            wx_, wy_ = st.to_world(x, y)
            if water(float(wx_) - cx0, float(wy_) - cy0) < st.water + st.dz - 1.0:
                stats['boats_without_water'] = stats.get('boats_without_water', 0) + 1
                continue
        if (st.kind != 'port' and not getattr(st, 'coastal', False) and not getattr(st, 'water_plane', None)
                and getattr(st, 'water', None) is not None and st.water > -50 and WATER_PROPS.search(entity_key(e))):
            stats['stranded_water_props'] = stats.get('stranded_water_props', 0) + 1
            continue
        if ground is not None and st.kind in OFFGROUND_KINDS and e.find('transform') is not None:
            # Off its own scene's ground as authored (on a platform, a wall, a pile; in a cellar): listed for the
            # tests' floating / buried checks (OFFGROUND_*), with where it ends up in the world.
            p_ = [float(v) for v in e.find('transform').get('position', '0,0,0').split(',')]
            rest_ = p_[2] - float(st.scene_height(p_[0], p_[1]))
            if rest_ > OFFGROUND_UP or rest_ < -OFFGROUND_DOWN:
                offground.append((len(kids), e.get('prefab') or e.get('name') or '', p_[2], rest_))   # matched by name in the tests
        if ground is not None:
            # Loose clutter, also as a plain group of its own (Marunath's bd_sack_heap_c: a group with its sacks as
            # children, 3.5 m into the world's ground).
            k_ = entity_key(e)
            if (LOOSE.search(k_) and not LOOSE_NOT.search(k_) and not (GROUND_COVER.search(k_) and not GROUND_COVER_NOT.search(k_))
                    and e.find('transform') is not None):
                p_ = [float(v) for v in e.find('transform').get('position', '0,0,0').split(',')]
                sh_ = float(st.scene_height(p_[0], p_[1]))
                wx_, wy_ = st.to_world(p_[0], p_[1])
                loose.append((len(kids), p_[0], p_[1], p_[2], p_[2] - sh_, ground(float(wx_) - cx0, float(wy_) - cy0) - (sh_ + st.dz)))
        if ground is not None and (e.get('prefab') or e.find('children') is None):
            k_ = entity_key(e)
            if GROUND_COVER.search(k_) and not GROUND_COVER_NOT.search(k_):
                tr = e.find('transform')
                if tr is not None:
                    p_ = [float(v) for v in tr.get('position', '0,0,0').split(',')]
                    wx_, wy_ = st.to_world(p_[0], p_[1])
                    delta = ground(float(wx_) - cx0, float(wy_) - cy0) - (float(st.scene_height(p_[0], p_[1])) + st.dz)
                    if abs(delta) > 0.05:
                        p_[2] += max(-8.0, min(8.0, delta))
                        tr.set('position', f'{p_[0]:.3f}, {p_[1]:.3f}, {p_[2]:.3f}')
                        stats['ground_cover_reseated'] = stats.get('ground_cover_reseated', 0) + 1
        if ground is not None and e.find('transform') is not None:
            k_ = entity_key(e)
            if FOOTING.search(k_) and not FOOTING_NOT.search(k_):
                tr = e.find('transform')
                p_ = [float(v) for v in tr.get('position', '0,0,0').split(',')]
                if math.hypot(p_[0] - st.center[0], p_[1] - st.center[1]) <= float(st.outer_at_scene(p_[0], p_[1])):
                    gap = 0.0
                    for dx in (-FOOTING_HALF, -FOOTING_HALF / 2, 0.0, FOOTING_HALF / 2, FOOTING_HALF):
                        for dy in (-FOOTING_HALF, -FOOTING_HALF / 2, 0.0, FOOTING_HALF / 2, FOOTING_HALF):
                            wx_, wy_ = st.to_world(p_[0] + dx, p_[1] + dy)
                            d_ = ground(float(wx_) - cx0, float(wy_) - cy0) - (float(st.scene_height(p_[0] + dx, p_[1] + dy)) + st.dz)
                            gap = min(gap, d_)
                    if gap < -FOOTING_GAP:
                        p_[2] += max(gap, -FOOTING_MAX)
                        tr.set('position', f'{p_[0]:.3f}, {p_[1]:.3f}, {p_[2]:.3f}')
                        stats['footings_sunk'] = stats.get('footings_sunk', 0) + 1
        if BOULDER_RULE and ground is not None and not hideout and e.find('transform') is not None:
            k_ = entity_key(e)
            if BIG_ROCK.search(k_) and not BIG_ROCK_NOT.search(k_):
                tr = e.find('transform')
                p_ = [float(v) for v in tr.get('position', '0,0,0').split(',')]
                if b_loads is None:
                    b_loads = boulder_loads(roots)
                sup_ = boulder_supports(p_, b_loads)
                fate = 0.0 if sup_ else boulder_fate(st, p_, ground, cx0, cy0)
                if sup_:
                    stats['boulders_supporting_kept'] = stats.get('boulders_supporting_kept', 0) + 1
                if fate is None:   # flat all round: a cliff rock whose cliff the world does not have
                    stats['boulders_flat_dropped'] = stats.get('boulders_flat_dropped', 0) + 1
                    carriers.append((k_, *_pos(e)[:3]))
                    continue
                if fate < -0.01:
                    p_[2] += fate
                    tr.set('position', f'{p_[0]:.3f}, {p_[1]:.3f}, {p_[2]:.3f}')
                    stats['boulders_sunk'] = stats.get('boulders_sunk', 0) + 1
        _clean(e, civ, stats)
        tags = e.find('tags')
        if tags is None:
            # The instance had the prefab's own tags; the element added here replaces them unless they are copied in.
            tags = ET.SubElement(e, 'tags')
            for t in PREFAB_TAGS.get(e.get('prefab') or '', ()):
                ET.SubElement(tags, 'tag', name=t)
                stats['prefab_tags'] = stats.get('prefab_tags', 0) + 1
        ET.SubElement(tags, 'tag', name='cwe_cs' if siege(m) and (not hideout or 's' in stl.hideout_variant(entity_key(e))) else 'cwe_c')
        for x in e.iter():   # the source indentation is ~a third of the bytes the engine must parse
            x.text = None if x.text is not None and not x.text.strip() else x.text
            x.tail = None
        kids.append((e, entity_key(e), *_pos(e)[:3], bool(e.get('prefab') or e.find('children') is None)))
        stats['kept'] += 1
    # Loose clutter re-seated on the world's ground (LOOSE): its own lift (or drop) where it rests on the scene's ground,
    # else the move of the nearest piece under it (LOOSE_CARRY).
    floors = [(k[2], k[3], k[4]) for k in kids if FLOOR_NEAR.search(k[1]) and not LOOSE.search(k[1])]

    def on_floor(x, y, z):
        return any(math.hypot(x - fx, y - fy) <= LOOSE_FLOOR_REACH and z - 1.0 <= fz <= z + 0.3 for fx, fy, fz in floors)
    own = {}
    for i, x, y, z, rest, d in loose:
        if not LOOSE_REST[0] <= rest <= LOOSE_REST[1]:
            continue
        if d > 0.05:
            own[i] = min(LOOSE_LIFT_MAX, d)
        elif d < -0.05 and not on_floor(x, y, z):
            own[i] = max(-LOOSE_LOWER_MAX, d)
    lifts = dict(own)
    if own:
        base = [(x, y, z, own[i]) for i, x, y, z, rest, d in loose if i in own]
        for i, x, y, z, rest, d in loose:
            if i in own or rest <= LOOSE_REST[1]:   # on the ground itself: its own move or none
                continue
            up = [(math.hypot(x - bx, y - by), -l_, l_) for bx, by, bz, l_ in base
                  if math.hypot(x - bx, y - by) <= LOOSE_CARRY[0] and 0.0 < z - bz <= LOOSE_CARRY[1]]
            if up:
                lifts[i] = min(up)[2]
    for i, l_ in lifts.items():
        tr = kids[i][0].find('transform')
        p_ = [float(v) for v in tr.get('position', '0,0,0').split(',')]
        tr.set('position', f'{p_[0]:.3f}, {p_[1]:.3f}, {p_[2] + l_:.3f}')
    if lifts:
        stats['loose_lifted'] = stats.get('loose_lifted', 0) + len(lifts)
        stats['loose_carried'] = stats.get('loose_carried', 0) + len(lifts) - len(own)
        stats['loose_lowered'] = stats.get('loose_lowered', 0) + sum(1 for v in lifts.values() if v < 0)
    # Floating structures over a dropped carrier: seated (FLOAT_SEAT_*); the drop below takes those still higher.
    items0 = [k[1:] for k in kids]
    seated = 0
    for i in unsupported(st, items0, FLOAT_SEAT_MIN):
        e_, key = kids[i][0], kids[i][1]
        if not droppable(key) or not (FLOAT_NATIVE or carrier_under(carriers, *kids[i][2:5])):
            continue
        x_, y_, z_ = kids[i][2:5]
        lift = z_ - float(st.scene_height(x_, y_))
        if lift > FLOAT_SEAT_MAX:
            continue
        if FLOAT_NATIVE and lift > FLOAT_DROP:   # --float-native: only a low one is seated; higher ones stand on raised ground
            continue
        tr = e_.find('transform')
        p_ = [float(v) for v in tr.get('position', '0,0,0').split(',')]
        tr.set('position', f'{p_[0]:.3f}, {p_[1]:.3f}, {p_[2] - lift - FLOAT_SEAT_SINK:.3f}')
        kids[i] = kids[i][:4] + (z_ - lift - FLOAT_SEAT_SINK,) + kids[i][5:]
        seated += 1
    if seated:
        stats['floating_seated'] = stats.get('floating_seated', 0) + seated
        stats.setdefault('seated_names', {})[st.id] = seated
    offrows = []
    for i, key, z0, rest in offground:
        p_ = [float(v) for v in kids[i][0].find('transform').get('position', '0,0,0').split(',')]
        wx_, wy_ = st.to_world(p_[0], p_[1])
        offrows.append((i, '\t'.join((st.id, key.replace('\t', ' '), f'{float(wx_) - cx0:.2f}', f'{float(wy_) - cy0:.2f}',
                                      f'{p_[2] + st.dz:.2f}', f'{rest:.2f}', f'{p_[2] - z0:.2f}'))))
    kids = [(ET.tostring(k[0], encoding='unicode'),) + k[1:] for k in kids]
    # Props that natively rest on something the bake drops (an outer mesh's crag, a cliff outside the footprint) would
    # hang in the air: beyond the walled interior, those clear of their ground by FLOAT_DROP with nothing kept under
    # them and a dropped carrier below go too (settlements.apply_supports first lays a dropped crag's surface into the ground where its geometry is
    # known, which keeps them).
    items = [k[1:] for k in kids]
    # --float-native drops nothing (the user, 11-27): settlements.apply_footings raised the ground under them first; the
    # gate below fails the build on any building still left in the air.
    drop = set() if FLOAT_NATIVE else {
        i for i in set(unsupported(st, items, FLOAT_DROP, beyond=st.radius)) | set(unsupported(st, items, FLOAT_DROP_WALLED))
        if droppable(kids[i][1]) and carrier_under(carriers, *kids[i][2:5])}
    if FLOAT_NATIVE:
        for i in sorted(drop):   # the census: what the switch drops, per settlement (stats 'float_native_dropped')
            x_, y_, z_ = kids[i][2:5]
            stats.setdefault('float_native_dropped', []).append(
                (st.id, kids[i][1][:80], round(z_ - float(st.scene_height(x_, y_)), 1),
                 round(math.hypot(x_ - st.center[0], y_ - st.center[1]), 1)))
        # The gate: a kept building with no grounded structure under it more than FLOAT_GATE_M up outside the walls or
        # FLOAT_DROP_WALLED inside them (the drop's own limits: guards the classes, e.g. a building kind FLOAT_KEEP spares).
        # Kept ones 6-20 m up inside the walls are listed (KEPT rows of the census) for the before/after shots.
        left = [k[1:] for i, k in enumerate(kids) if i not in drop]
        gate = set(unsupported(st, left, FLOAT_GATE_M, beyond=st.radius)) | set(unsupported(st, left, FLOAT_DROP_WALLED))
        for j in sorted(gate):
            if droppable(left[j][0]):
                stats.setdefault('float_gate', []).append((st.id, left[j][0][:80]))
        for j in unsupported(st, left, FLOAT_GATE_M):
            if j not in gate and droppable(left[j][0]):
                x_, y_, z_ = left[j][1:4]
                stats.setdefault('float_native_dropped', []).append(
                    (st.id, 'KEPT ' + left[j][0][:74], round(z_ - float(st.scene_height(x_, y_)), 1),
                     round(math.hypot(x_ - st.center[0], y_ - st.center[1]), 1)))
    if drop:
        stats['floating_dropped'] = stats.get('floating_dropped', 0) + len(drop)
        stats['kept'] -= len(drop)
        names = stats.setdefault('floating_names', {})
        for i in drop:
            names[st.id] = names.get(st.id, 0) + 1
    kids = [k[0] for i, k in enumerate(kids) if i not in drop]
    stats.setdefault('offground', []).extend(r for i, r in offrows if i not in drop)
    wp = getattr(st, 'water_plane', None)
    if wp:   # settlement water (settlements.water_plane): the scene's own rivers and moats, dry in the world otherwise
        kids.append(stl.water_plane_xml(wp))
        stats['water_planes'] = stats.get('water_planes', 0) + 1
    # Parent frame: world = W + R(theta) (scene - C)  =>  position W - R C, rotation theta about up.
    c_, s_ = math.cos(st.theta), math.sin(st.theta)
    px = float(st.world[0]) - cx0 - (c_ * st.center[0] - s_ * st.center[1])
    py = float(st.world[1]) - cy0 - (s_ * st.center[0] + c_ * st.center[1])
    name = f'cwe_set_{st.id}'
    frame = f'<transform position="{px:.3f}, {py:.3f}, {st.dz:.3f}" rotation_euler="0.000, 0.000, {st.theta:.6f}"/>'
    return (f'<game_entity name="{name}" mobility="0"><tags><tag name="cwe_settlement"/></tags>{frame}<children>'
            + ''.join(kids) + '</children></game_entity>')


class _Probe:
    """Wraps a world sampler f(x, y) (scene coordinates) and keeps the box of points it was asked for: what of the
    world's grids a settlement's bake read, for its build-cache product."""

    def __init__(self, f):
        self.f, self.box = f, None

    def __call__(self, x, y):
        b = self.box
        self.box = (x, y, x, y) if b is None else (min(b[0], x), min(b[1], y), max(b[2], x), max(b[3], y))
        return self.f(x, y)


def _window_digest(box, grids, sp):
    """Digest of the grids' values a probe box reads (bilinear: the cells round it, a cell's margin)."""
    import build_cache
    if box is None:
        return None, None
    out = []
    for g in grids:
        if hasattr(g, 'window'):   # fine_heights.FineGrid: the fine samples the box reads
            out.append(g.window(box))
            continue
        n0, n1 = g.shape
        i0, i1 = max(0, int(box[1] // sp) - 1), min(n0, int(box[3] // sp) + 3)
        j0, j1 = max(0, int(box[0] // sp) - 1), min(n1, int(box[2] // sp) + 3)
        out.append((i0, i1, j0, j1, g[i0:i1, j0:j1]))
    return box, build_cache.digest(out)


def _merge_stats(stats, part):
    for k, v in part.items():
        if k == 'bits':
            continue
        if k in ('floating_names', 'seated_names'):
            stats.setdefault(k, {}).update(v)
        elif k in ('offground', 'float_native_dropped', 'float_gate'):
            stats.setdefault(k, []).extend(v)
        else:
            stats[k] = stats.get(k, 0) + v


def ring_census(xml):
    """How many entities or meshes of the baked xml are a scene-edge ring (settlements.EDGE_RING)."""
    return len(re.findall(r'<game_entity\b[^>]*\b(?:prefab|old_prefab_name)="mountain_border_a"|<meta_mesh_component\b[^>]*\bname="mountain_border_a"', xml))


def bake(xs, towns, scene_obj_dirs, cx0, cy0, module_dir, naval=False, ground=None, water=None, scene_name=None, grids=None):
    """Inserts every settlement's entities into the scene.xscene text (inside <entities>), one placed group per
    settlement. The result (~190 MB) only loads with XmlPoolPatch (CalradiaWorldEngine/src/XmlPoolPatch.cs): the
    engine parses each xml file into a fixed 32 MB pool. (One prefab file per settlement does not work either: the
    engine does not resolve prefab references inside prefab files -- vanilla never nests them.)
    With scene_name: native_offground_<scene>.tsv in module_dir, the baked root entities that stand off their own
    scene's ground as authored (more than OFFGROUND_UP above it or OFFGROUND_DOWN below): settlement, entity (prefab or
    name), world x, y, z (where it stands in this world), its height over its own scene's ground (natively), and how far
    the bake moved it up or down (clutter lift, ground-cover reseat).
    Each settlement's group is a build-cache product (World Architecture v2 part 5) with grids=(sp, ground grid, water
    grid or None): its scene, placement and the prefab tables key it, and the parts of the world's grids its props read
    (the probes' box) are checked on reuse."""
    global KNOWN_PREFABS, FLOAT_NATIVE
    native_on = FLOAT_NATIVE
    import build_cache
    KNOWN_PREFABS = known_prefabs(module_dir, naval)
    stats = dict(kept=0, other_variant=0, dropped=0, outside=0, nested_dropped=0, gates=0)
    groups = []
    stage = build_cache.Stage('settlement_bake', build_cache.digest(
        build_cache.code_of('bake_entities.py', fn=(stl.variant_filter, stl.hideout_filter, stl.hideout_variant, stl.water_plane_xml)),
        stl.VARIANT, stl.SIEGE_VARIANT, stl.MODES, stl.backdrop_key(), sorted(KNOWN_PREFABS), sorted(MISSION_ONLY_PREFABS),
        PREFAB_TAGS, cx0, cy0, FLOAT_NATIVE) + ("|group_origin" if GROUP_OWN_ORIGIN else "")
        + (f"|boulders {BOULDER_RULE[0]} supports {BOULDER_SUPPORT_R} {BOULDER_SUPPORT_DZ}" if BOULDER_RULE else ""), compress=True)
    for i, st in enumerate(towns):
        key = stage.key(st.id, stl.variant_for(st.id), st.kind, st.scene, st.scene_stamp, getattr(st, 'h_digest', None), _xscene(st.scene, scene_obj_dirs) and os.path.getmtime(_xscene(st.scene, scene_obj_dirs)),
                        st.world, st.center, st.R, float(st.theta), float(st.dz), float(st.radius), float(getattr(st, 'outer', st.radius)),
                        getattr(st, 'outer_dir', None), st.water, bool(getattr(st, 'coastal', False)), getattr(st, 'water_plane', None),
                        ground is not None, water is not None)
        prod = stage.get(key) if grids is not None else None
        if prod is not None:
            gsp, gH, gW = grids
            if (_window_digest(prod['gbox'], list(gH) if isinstance(gH, tuple) else [gH], gsp)[1] != prod['gdig'] or
                    _window_digest(prod['wbox'], ([gW] if gW is not None else []) + (list(gH) if isinstance(gH, tuple) else [gH]), gsp)[1] != prod['wdig'] or prod['sea'] != grids_sea(water)):
                prod = None
                stage.hits -= 1; stage.misses += 1
        if prod is None:
            part = dict(kept=0, other_variant=0, dropped=0, outside=0, nested_dropped=0, gates=0, bits={})
            gp = _Probe(ground) if ground is not None else None
            wp = _Probe(water) if water is not None else None
            FLOAT_NATIVE = native_on and st.kind in NATIVE_KINDS   # towns and castles only (hideouts sit on cliffs)
            xml = settlement_group(st, scene_obj_dirs, cx0, cy0, part, gp, wp)
            FLOAT_NATIVE = native_on
            part.pop('bits')
            prod = dict(xml=xml, stats=part)
            if grids is not None:
                gsp, gH, gW = grids
                prod['gbox'], prod['gdig'] = _window_digest(gp.box if gp else None, list(gH) if isinstance(gH, tuple) else [gH], gsp)
                prod['wbox'], prod['wdig'] = _window_digest(wp.box if wp else None, ([gW] if gW is not None else []) + (list(gH) if isinstance(gH, tuple) else [gH]), gsp)
                prod['sea'] = grids_sea(water)
                stage.put(key, prod, label=st.id)
        groups.append(prod['xml'])
        _merge_stats(stats, prod['stats'])
        if (i + 1) % 25 == 0:
            print(f'  baked {i + 1}/{len(towns)} settlements')
    stage.report()
    offrows = stats.pop('offground', [])
    if scene_name:
        with open(os.path.join(module_dir, f'native_offground_{scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
            fh.write(''.join(r + '\n' for r in offrows))
        print(f'off their own ground as authored: {len(offrows)} baked entities -> native_offground_{scene_name}.tsv')
    marker = '<game_entity name="cwe_baked"><tags><tag name="cwe_baked"/></tags><transform position="0, 0, 0"/></game_entity>'
    body = NL.join([marker] + groups)
    rings = ring_census(body)
    print(f'scene-edge rings baked: {rings} (--drop-edge-ring {"on" if stl.DROP_EDGE_RING[0] else "off"})')
    if rings and stl.DROP_EDGE_RING[0]:
        raise SystemExit(f'CENSUS: {rings} scene-edge rings (mountain_border_a) are in the bake with --drop-edge-ring on')
    end = xs.rfind('</entities>')
    fn_drop = stats.pop('float_native_dropped', [])
    fn_gate = stats.pop('float_gate', [])
    if FLOAT_NATIVE:
        per = {}
        kept = sum(1 for r in fn_drop if r[1].startswith('KEPT '))
        for sid, _k, _l, _r in fn_drop:
            if not _k.startswith('KEPT '):
                per[sid] = per.get(sid, 0) + 1
        print(f'float-native: {len(fn_drop) - kept} floating buildings dropped in {len(per)} settlements '
              f'({kept} kept 6-20 m up inside the walls: KEPT rows): ' +
              ', '.join(f'{k} {v}' for k, v in sorted(per.items(), key=lambda kv: -kv[1])))
        if scene_name:
            with open(os.path.join(module_dir, f'float_native_{scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
                fh.write('settlement\tpiece\tlift_m\tfrom_centre_m\n' + ''.join('\t'.join(map(str, r)) + '\n' for r in fn_drop))
        if fn_gate:
            print(f'FLOAT GATE FAIL: {len(fn_gate)} kept buildings more than {FLOAT_GATE_M:g} m up with nothing grounded under them: ' +
                  ', '.join(f'{s} {k}' for s, k in fn_gate[:20]))
            raise SystemExit(f'float-native gate: {len(fn_gate)} floating buildings kept')
        print('float-native gate: no kept building floats more than %g m' % FLOAT_GATE_M)
    floating = stats.pop('floating_names', {})
    seated_n = stats.pop('seated_names', {})
    print(f'baked settlement entities: {stats}, {len(body) / 1e6:.0f} MB of xml')
    if floating:
        print(f'floating props dropped (resting on dropped carriers) in {len(floating)} settlements: ' +
              ', '.join(f'{k} {v}' for k, v in sorted(floating.items(), key=lambda kv: -kv[1])[:20]))
    if seated_n:
        print(f'floating structures seated on their ground (over dropped carriers) in {len(seated_n)} settlements: ' +
              ', '.join(f'{k} {v}' for k, v in sorted(seated_n.items(), key=lambda kv: -kv[1])[:20]))
    return xs[:end] + body + NL + xs[end:]


# Battle-scene entities that only mean something in a battle: spawn/flee points, tactical markers, scene-border
# helpers, the scene's distant landscape meshes.
BATTLE_ONLY = re.compile(r'^(sp_|flee|tactical|strategic|border|landscape|attacker_|defender_|editor_|_)', re.I)


# --tile-rock-rule (R-127 asset 3, 2026-11-28; the 11-27 audit: "boulders that look dropped"; the bar: kcd2_refs 06 and 17 --
# rocks that grow out of the ground, in groups, grassed in at the foot). bake_tiles re-seats a battle tile's rocks on the world's
# ground at their native height above ground, with no rule for the world's land. rm89vc11 (the world inspector's rock_query.py):
# 914 tile rocks over 0.8 m outside the settlements, 431 on ground under 8 deg, 764 with no other rock within 8 m, buried 3-30 %
# of their height (the Nord mossy rocks sit on the ground), and 146 of them rock_new_a, native's pale desert sandstone, in a
# Vlandian valley. With the rule a tile rock (a name in rock_shapes.tsv, tools/assets/rock_shapes.py: its mesh's lowest and
# highest vertex and reach at scale 1):
# - goes where the land is worked (worked_at: the land-growth run's arable, pasture, meadow, garden and a settlement's own
#   ground): the plough and the scythe took the stones off it long ago (they are the field corners' heaps);
# - else is seated so ROCK_BURY[0]..ROCK_BURY[1] of its height (by a hash of its place) lies under the lowest ground at
#   its contact ring -- never raised, at most ROCK_SINK_MAX down;
# - a desert rock takes a grey one's place (ROCK_SWAP), size for size;
# - and one over ROCK_LONE_H m with no other rock within ROCK_LONE_R m gets 2-4 small companions round its foot, as deep.
TILE_ROCK_RULE = [False]
ROCK_BURY = (0.30, 0.40)
ROCK_SINK_MAX = 2.5
ROCK_LONE_H, ROCK_LONE_R = 1.5, 8.0
ROCK_SWAP = {'rock_new_a': 'terrain_rock_small_c', 'rock_new_b': 'terrain_rock_small_b', 'rock_new_c': 'terrain_rock_small_a'}
ROCK_COMPANIONS = ('terrain_rock_small_a', 'terrain_rock_small_b', 'rock_new_green_b', 'rock_new_green_c')
_ROCK_SHAPES = {}


def rock_shapes():
    """{rock prefab: (zmin, zmax, radius)} at scale 1 (rock_shapes.tsv beside this file)."""
    if not _ROCK_SHAPES:
        with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'rock_shapes.tsv'), encoding='utf-8') as fh:
            for line in fh:
                if line.strip() and not line.startswith('#'):
                    n, a, b, r = line.rstrip(NL).split('\t')[:4]
                    _ROCK_SHAPES[n] = (float(a), float(b), float(r))
    return _ROCK_SHAPES


def _rock_hash(x, y, salt):
    return (zlib.crc32(f'{salt}:{round(x * 4)}:{round(y * 4)}'.encode()) & 0xFFFFFF) / float(1 << 24)


def tile_rock_fate(name, x, y, z, scale, ground, worked):
    """--tile-rock-rule for one tile rock at scene (x, y), pivot height z, uniform scale: None (it goes: worked land), or
    (name to stand, new z, its height in m). ground(x, y) -> the world's ground; worked: the land is worked there."""
    if worked:
        return None
    name2 = ROCK_SWAP.get(name, name)
    zmin, zmax, rad = rock_shapes()[name2]
    h = (zmax - zmin) * scale
    ring = max(0.3, 0.6 * rad * scale)
    low = min([ground(x, y)] + [ground(x + ring * math.cos(k * math.pi / 4), y + ring * math.sin(k * math.pi / 4)) for k in range(8)])
    share = ROCK_BURY[0] + (ROCK_BURY[1] - ROCK_BURY[0]) * _rock_hash(x, y, 'bury')
    target = low - share * h - zmin * scale            # the pivot height at which `share` of the rock is under `low`
    return name2, max(min(z, target), z - ROCK_SINK_MAX), h


def rock_companions(rocks, ground):
    """[(prefab, x, y, z, yaw, scale)] for the kept rocks [(x, y, height)]: small stones round the foot of each rock over
    ROCK_LONE_H with no other kept rock within ROCK_LONE_R, seated as the rocks are."""
    out = []
    cell = collections.defaultdict(list)
    for i, (x, y, _) in enumerate(rocks):
        cell[(int(x // ROCK_LONE_R), int(y // ROCK_LONE_R))].append(i)
    shapes = rock_shapes()
    for i, (x, y, h) in enumerate(rocks):
        if h < ROCK_LONE_H:
            continue
        cx, cy = int(x // ROCK_LONE_R), int(y // ROCK_LONE_R)
        if any(j != i and math.hypot(rocks[j][0] - x, rocks[j][1] - y) < ROCK_LONE_R
               for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in cell.get((cx + dx, cy + dy), ())):
            continue
        n = 2 + int(_rock_hash(x, y, 'n') * 3)
        a0 = _rock_hash(x, y, 'a') * 2 * math.pi
        for k in range(n):
            a = a0 + k * 2 * math.pi / n + (_rock_hash(x + k, y, 'ja') - 0.5) * 1.2
            d = 1.5 + 2.0 * _rock_hash(x, y + k, 'd')
            px, py = x + d * math.cos(a), y + d * math.sin(a)
            name = ROCK_COMPANIONS[int(_rock_hash(px, py, 'kind') * len(ROCK_COMPANIONS)) % len(ROCK_COMPANIONS)]
            sc = 0.35 + 0.30 * _rock_hash(px, py, 'size')
            zmin, zmax, _ = shapes[name]
            z = ground(px, py) - 0.40 * (zmax - zmin) * sc - zmin * sc
            out.append((name, px, py, z, _rock_hash(px, py, 'yaw') * 2 * math.pi, sc))
    return out


TILE_PIECE_GAP = 3.0   # m a battle tile's prop keeps from a land-growth piece's footprint (bake_tiles avoid=)


def bake_tiles(xs, tiles, scene_obj_dirs, module_dir, ground, settlements, tile_spacing=600.0, origin=(0.0, 0.0),
               min_ground=None, water_at=None, worked_at=None, avoid=()):
    """Battle tiles' props (rocks, trees, ruins placed as entities in the battle scene) into the scene xml: for each
    tile the root entities of its battle scene inside the playable area, turned with the tile, each kept only where
    this tile is the nearest one (no doubles where tiles overlap) and outside every settlement's own ground, and
    re-seated on the world's ground at the same height above ground as in the battle scene.
    tiles = [(x, y, angle, scene, centre_x, centre_y, half)] in world coordinates (like settlements' .world);
    origin = the scene's world corner (cx0, cy0); ground(x, y) -> height at scene coordinates.
    worked_at(x, y) -> the land is worked there (scene coordinates), for --tile-rock-rule.
    avoid: footprints (convex polygons, scene coordinates) of the land-growth pieces: a prop whose origin is within TILE_PIECE_GAP of
    one is left out (R-132 asset kits 11-29: tile crops and an olive stood 0.6-2.7 m inside a farm's huts, S4)."""
    ox, oy = origin
    import numpy as np
    av = [(np.asarray(q, np.float64), np.asarray(q, np.float64).min(0) - TILE_PIECE_GAP, np.asarray(q, np.float64).max(0) + TILE_PIECE_GAP)
          for q in avoid or ()]
    if av:
        import nav_obstacles as nob_t
    rule = bool(TILE_ROCK_RULE[0])
    kept_rocks, frames = [], {}
    import ground_layers
    D = tile_spacing
    hash_ = collections.defaultdict(list)
    for k, t in enumerate(tiles):
        hash_[(int(t[0] // D), int(t[1] // D))].append(k)
    roots_cache, h_cache = {}, {}
    cstats = {'bits': {}, 'gates': 0, 'nested_dropped': 0}
    stats = collections.Counter()
    groups = []
    for k, (tx, ty, ang, sid, scx, scy, half) in enumerate(tiles):
        if sid not in roots_cache:
            bits, roots = scene_roots(sid, scene_obj_dirs)
            roots_cache[sid] = [ET.fromstring(r) for r in roots]
            try:
                h_cache[sid] = ground_layers.harvest_heights(module_dir, sid)
            except Exception:
                h_cache[sid] = None
        hs = h_cache[sid]
        c_, s_ = math.cos(ang), math.sin(ang)
        near = [tiles[j] for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in hash_.get((int(tx // D) + dx, int(ty // D) + dy), []) if j != k]
        kids = []
        for e0 in roots_cache[sid]:
            # A battle scene's own lake planes (water_plane with a water_body script, up to 644 x 398 m at the battle
            # scene's water level) hung as sheets 10 m over the world's ground; the world has its own water (water_fill).
            if (e0.get('prefab') is None or _drop(e0) or BATTLE_ONLY.match(e0.get('prefab', ''))
                    or e0.get('prefab') == 'water_plane' or e0.find("scripts/script[@name='water_body']") is not None):
                stats['dropped'] += 1
                continue
            x, y, z, _ = _pos(e0)
            if abs(x - scx) > half or abs(y - scy) > half:
                stats['outside_playable'] += 1
                continue
            wx = tx + c_ * (x - scx) - s_ * (y - scy)
            wy = ty + s_ * (x - scx) + c_ * (y - scy)
            d0 = (wx - tx) ** 2 + (wy - ty) ** 2
            if any((wx - t[0]) ** 2 + (wy - t[1]) ** 2 < d0 for t in near):
                stats['other_tile'] += 1
                continue
            if any(math.hypot(wx - st.world[0], wy - st.world[1]) < float(st.outer_at_scene(*st.to_scene(wx, wy))) + 30.0 for st in settlements
                   if abs(wx - st.world[0]) < 1200 and abs(wy - st.world[1]) < 1200):
                stats['in_settlement'] += 1
                continue
            if min_ground is not None and ground(wx - ox, wy - oy) < min_ground:
                stats['under_sea'] += 1                                 # battle scenes are land: nothing on the sea floor
                continue
            if av:
                q_ = np.array([[wx - ox, wy - oy]])
                if any(lo[0] <= q_[0, 0] <= hi[0] and lo[1] <= q_[0, 1] <= hi[1] and float(nob_t._dist(q_, poly)[0]) < TILE_PIECE_GAP
                       for poly, lo, hi in av):
                    stats['by_farm_piece'] += 1
                    continue
            if water_at is not None:
                lvl = water_at(wx - ox, wy - oy)
                if lvl == lvl and ground(wx - ox, wy - oy) < lvl - 0.1:   # (nan: no river here)
                    stats['under_river'] = stats.get('under_river', 0) + 1
                    continue
            above = 0.0
            if hs is not None:
                h, sp = hs
                above = z - float(h[min(h.shape[0] - 1, max(0, int(y / sp))), min(h.shape[1] - 1, max(0, int(x / sp)))])
            e = ET.fromstring(ET.tostring(e0, encoding='unicode'))
            tr = e.find('transform')
            p = [float(v) for v in tr.get('position').split(',')]
            p[2] = ground(wx - ox, wy - oy) + max(-2.0, min(above, 8.0))
            if rule and e.get('prefab') in rock_shapes():
                sc = [float(v) for v in (tr.get('scale') or '1, 1, 1').split(',')]
                fate = tile_rock_fate(e.get('prefab'), wx - ox, wy - oy, p[2], sc[2], ground, bool(worked_at and worked_at(wx - ox, wy - oy)))
                if fate is None:
                    stats['rocks_off_worked_land'] += 1
                    continue
                if fate[0] != e.get('prefab'):
                    stats['rocks_desert_to_grey'] += 1
                    e.set('prefab', fate[0])
                stats['rocks_seated'] += 1
                stats['rocks_sunk_cm'] += int(round((p[2] - fate[1]) * 100))
                p[2] = fate[1]
                kept_rocks.append((wx - ox, wy - oy, fate[2], k))
            tr.set('position', f'{p[0]:.3f}, {p[1]:.3f}, {p[2]:.3f}')
            _clean(e, lambda m: True, cstats)   # no level variants in battle scenes; strips battle-AI scripts
            for x_ in e.iter():
                x_.tail = None
            kids.append(ET.tostring(e, encoding='unicode'))
            stats['kept'] += 1
        if not kids:
            continue
        frames[k] = (tx, ty, c_, s_, scx, scy, len(groups))
        # Group frame: world = T + R(ang) (scene - C); props carry world heights directly (group z = 0).
        px = tx - ox - (c_ * scx - s_ * scy)
        py = ty - oy - (s_ * scx + c_ * scy)
        groups.append(f'<game_entity name="cwe_tile_{k}" mobility="0"><tags><tag name="cwe_tile"/></tags>'
                      f'<transform position="{px:.3f}, {py:.3f}, 0.000" rotation_euler="0.000, 0.000, {ang:.6f}"/>'
                      f'<children>{"".join(kids)}</children></game_entity>')
    if rule and kept_rocks:
        # Companions join their rock's tile group, in that group's frame (scene = C + R(-ang) (world - T))
        by_place = {(round(r[0], 3), round(r[1], 3)): r[3] for r in kept_rocks}
        lone = set()
        for name, px, py, pz, yaw, sc in rock_companions([r[:3] for r in kept_rocks], ground):
            host = min(kept_rocks, key=lambda r: (r[0] - px) ** 2 + (r[1] - py) ** 2)
            lone.add((host[0], host[1]))
            tx, ty, c_, s_, scx, scy, gi = frames[by_place[(round(host[0], 3), round(host[1], 3))]]
            dx, dy = px + ox - tx, py + oy - ty
            lx, ly = scx + c_ * dx + s_ * dy, scy - s_ * dx + c_ * dy
            ent = (f'<game_entity prefab="{name}"><transform position="{lx:.3f}, {ly:.3f}, {pz:.3f}" '
                   f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{sc:.3f}, {sc:.3f}, {sc:.3f}"/></game_entity>')
            groups[gi] = groups[gi].replace('</children></game_entity>', ent + '</children></game_entity>')
            stats['rock_companions'] += 1
        stats['rocks_lone_grouped'] = len(lone)
    end = xs.rfind('</entities>')
    print(f'battle tile props: {dict(stats)} in {len(groups)} tiles')
    return xs[:end] + NL.join(groups) + NL + xs[end:]
