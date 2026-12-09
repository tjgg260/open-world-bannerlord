"""Settlement interiors (tavern, lord's hall, dungeon) streamed into the open world as "pockets".

Native towns and castles keep their interiors (and arena, houses, War Sails port) as separate scenes: Location entries
of the settlement's LocationComplex (settlements.xml <Locations>: tavern scene_name, lordshall scene_name_1..3 by wall
level, prison, arena, house_1..3, port scene_name), entered through the town centre's passage doors
(_barrier_passage_tavern / _castle / _prison / _arena / _port, _barrier_house_1..3 prefabs, whose passage_use_point child
carries PassageUsePoint{ToLocationId}). Arena and port scenes are outdoor ones standing on terrain, rebuilt like the
dungeon floors. Each distinct interior scene is cut here like a settlement
(stream_settlements.py): its civilian entities, in small piece scenes packed into one file, around a local origin at
the scene's sp_player (where the player arrives). At runtime Gameplay/Interiors/InteriorLoader.cs unpacks and copies
a settlement's interiors high above the settlement's own centre (hidden until the player is inside), so the campaign
party, terrain cells and settlement streaming -- which all follow the player's x, y -- stay where they are.

Written (new names only; nothing of the world's own streaming data is touched):
  StreamPacks/<world>_interiors/<scene>.pack     piece scenes ("<name>\\n<length>\\n" + scene.xscene bytes each)
  StreamPacks/<world>_interiors/<scene>.floor    scenes on terrain: their floor is scene terrain, which can't be copied
                                                 into another scene -- a height grid the loader turns into a mesh
                                                 with collision (CellStreamer's way)
  NavMeshPrefabs/cwe_in_<scene>.bin              the interior's navmesh in the same local frame (all faces id 1)
  SceneObj/<world>_interiors__prewarm/scene.xscene      one bare copy of every resource entity of every interior
  native_interiors_<world>.tsv                   the manifest, one record per line, first column the kind:
    S scene  pieces entities navmesh-prefab floor(0/1) anchor(x,y,z in the source scene) size(x,y,z)
    P scene  piece-scene group x y xml-entities                                  (local x, y of the piece centre)
    M scene  marker  x y z rotz  prefab-or-name  tags(,)                          (spawn props, exits, usable points)
    T scene  x y z  facing-x facing-y  tags(,)  prefab  spot entity            (spawn spots, prefab tags resolved)
    A scene  key=value;...                                         (its atmosphere.xml values: InteriorLighting)
    L settlement location scene_level0 scene_level1 scene_level2 scene_level3  door: x y z fx fy fz  (world scene)
      the door frame is the passage prefab's own: position and its forward axis (the use point stands on the -f side)

  python -I stream_interiors.py <module_dir> <world scene> [--naval] [--keep-usables] [--only id,id] [--set=interiors2]
--keep-usables keeps AnimationPoint / Chair / UsablePlace scripts (the native cast's usable points); by default they go
the way bake_entities strips them from settlements.
"""
import math
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import numpy as np  # noqa: E402

import bake_entities as be  # noqa: E402
import settlement_nav  # noqa: E402
import settlements as stl  # noqa: E402
import settlement_spots as sps  # noqa: E402
import stream_settlements as ss  # noqa: E402

NL = chr(10)
TAB = chr(9)
LOCATIONS = ('tavern', 'lordshall', 'prison', 'arena', 'house_1', 'house_2', 'house_3', 'port')
DOOR_PREFABS = {'_barrier_passage_tavern': 'tavern', '_barrier_passage_castle': 'lordshall', '_barrier_passage_prison': 'prison',
                '_barrier_passage_arena': 'arena', '_barrier_house_1': 'house_1', '_barrier_house_2': 'house_2',
                '_barrier_house_3': 'house_3', '_barrier_passage_port': 'port'}
# The scene's own atmosphere.xml values the loader switches to while the player is inside an indoor scene
# (InteriorLighting.cs): <values>, <sun>, <fog>, <postfx> entries and the global ambient.
ATMO_KEYS = ('is_indoor', 'time_of_day', 'color_grade_name', 'middle_gray', 'fall_density', 'snow_density',
             'global_envmap_multiplier', 'sun_altitude', 'sun_angle', 'sun_intesity', 'sun_color', 'sky_brightness',
             'fog_density', 'fog_falloff', 'fog_color', 'fog_falloff_offset', 'fog_falloff_minfog', 'fog_start_distance',
             'min_exposure', 'max_exposure', 'target_exposure', 'bloom_strength', 'bloom_amount')
# Mission-type markers that only mean something in their own mission (siege defence of the hall, stealth patrols).
INTERIOR_STRIP = re.compile(r'^(FightAreaMarker|PatrolPoint|DynamicPatrolAreaParent|StealthIndoorMissionArea|StealthAreaMarker)$')
USABLES = re.compile(r'^(AnimationPoint|ChairUsePoint|Chair|UsablePlace)$')
# Untagged effects (in every level) that dress a siege set: a fire and smoke among the barricades and burned wood of a
# siege-only corner (empire_castle_keep_a_l2_interior: battleground_fire_smoke_square in the middle of the hall floor).
SIEGE_EFFECT = re.compile(r'(fire|smoke|burn|flame|ember)', re.I)
EFFECT_KEEP = re.compile(r'(torch|candle|lamp|lantern|brazier|fireplace|hearth|oven|forge|stove)', re.I)
# Untagged siege props round an effect: a fire standing among rubble, burned wood or the hall's defender spawns is the
# siege set's too (empire_castle_keep_a_l2_interior: a burning_campfire on the upper gallery beside a damaged wall heap,
# ashes and sp_defender_infantry_lords_hall -- playtest round 2, snap 019).
# (wall rubble and the siege's spawn points only: wood, sack and basket heaps and a hearth's burned logs are civilian)
SIEGE_PROP = re.compile(r'(_damaged_.*heap|ruinous_.*heap|^sp_defender|^sp_attacker)', re.I)
FIRE_EMITTER = re.compile(r'(fire|smoke|flame|ember)', re.I)       # (not burned_wood: logs, kept)
FIRE_KEEP = re.compile(r'(burned_wood|blacksmith)', re.I)
SPOT_DEFS = None        # prefab name -> definition (settlement_spots.prefab_defs), set by main
COMBINED_DZ = 100.0     # combined navmesh prefab: scene k sits (k + 10) * this many metres below its local frame


def scene_dir(scene, dirs):
    return next((os.path.join(d, scene) for d in dirs if os.path.exists(os.path.join(d, scene, 'scene.xscene'))), None)


def level_filter(bits, level='level_3', mode='civilian'):
    """mask -> kept, for a visit in peacetime: an entity tagged with levels must include `level` (or the scene's
    highest), one tagged with any other named level (civilian, siege, prison_break, ...) must include `mode`."""
    lv_names = ('base', 'level_1', 'level_2', 'level_3')
    levels = [bits[n] for n in ('level_3', 'level_2', 'level_1', 'base') if n in bits]
    lvl = bits.get(level, levels[0] if levels else 0)
    lmask = sum(bits[n] for n in lv_names if n in bits)
    mmask = sum(v for n, v in bits.items() if n not in lv_names)
    md_bit = bits.get(mode, 0)

    def ok(m):
        if m == -1:
            return True
        lv, md = m & lmask, m & mmask
        return (not lv or not lvl or bool(lv & lvl)) and (not md or bool(md & md_bit))
    return ok


def _tags(e):
    t = e.find('tags')
    return [x.get('name') for x in t] if t is not None else []


def _frame(e):
    tr = e.find('transform')
    if tr is None:
        return (0.0, 0.0, 0.0), (0.0, 0.0, 0.0)
    p = tuple(float(v) for v in tr.get('position', '0,0,0').split(','))
    r = tuple(float(v) for v in tr.get('rotation_euler', '0,0,0').split(','))
    return p, r


def _split_group(e, x, y, rz, target):
    """[(x, y, entity)]: a plain container group (no prefab, nothing of its own but a transform) with many children is
    split into several copies of itself holding a few children each, so no piece carries hundreds of entities (a
    nord_keep_interior_lv3 'scene_assets' group holds 418)."""
    ch = e.find('children')
    if e.get('prefab') or ch is None or any(c.tag not in ('transform', 'children', 'tags', 'flags') for c in e) or \
            sum(1 for _ in e.iter('game_entity')) <= 2 * target:
        return [(x, y, e)]
    c_, s_ = math.cos(rz), math.sin(rz)
    kids = []
    for k in ch:
        (lx, ly, _), _r = _frame(k)
        kids.append((int((y + s_ * lx + c_ * ly) // 8), int((x + c_ * lx - s_ * ly) // 8), x + c_ * lx - s_ * ly, y + s_ * lx + c_ * ly, k))
    kids.sort(key=lambda it: (it[0], it[1]))
    out, cur, n = [], [], 0

    def flush():
        g = ET.Element('game_entity', dict(e.attrib, name=f'{e.get("name", "group")}_s{len(out)}'))
        for c in e:
            if c.tag != 'children':
                g.append(c)
        sub = ET.SubElement(g, 'children')
        for it in cur:
            sub.append(it[4])
        out.append((sum(it[2] for it in cur) / len(cur), sum(it[3] for it in cur) / len(cur), g))
    for it in kids:
        size = sum(1 for _ in it[4].iter('game_entity'))
        if cur and n + size > target:
            flush()
            cur, n = [], 0
        cur.append(it)
        n += size
    if cur:
        flush()
    return out


def cut_scene(scene, d, keep_usables, target=12, cell=8.0):
    """-> dict(pieces=[(xml body, cx, cy, n)], markers, anchor, size, levels, nav faces kept, stubs)."""
    root = ET.parse(os.path.join(d, 'scene.xscene')).getroot()
    lv = root.find('levels')
    bits = {l.get('name'): int(l.get('mask')) for l in lv} if lv is not None else {}
    keep = level_filter(bits)
    ents = [e for e in (root.find('entities') if root.find('entities') is not None else []) if e.tag == 'game_entity']
    sp = next((e for e in ents if e.get('prefab') == 'sp_player'), None)
    anchor = _frame(sp)[0] if sp is not None else (0.0, 0.0, 0.0)
    stats = Counter()
    stats_be = dict(bits=bits, gates=0, nested_dropped=0)
    kept, markers, spots = [], [], []
    # Tagged entities by position, and whether a peacetime visit keeps them (for SIEGE_EFFECT).
    tagged = [(_frame(e)[0], keep(be._mask(e, bits))) for e in ents if be._mask(e, bits) != -1]
    props = [_frame(e)[0] for e in ents if SIEGE_PROP.search(e.get('prefab') or e.get('name') or '')]

    def near_props(x, y, z):
        return sum(1 for p in props if (p[0] - x) ** 2 + (p[1] - y) ** 2 < 9.0 and abs(p[2] - z) < 3.0)

    def emitter(name):
        return FIRE_EMITTER.search(name) and not EFFECT_KEEP.search(name) and not FIRE_KEEP.search(name)
    # fires among the rubble (and so each fire of such a cluster: one left would still burn on the floor)
    rubble_fires = [_frame(e)[0] for e in ents if be._mask(e, bits) == -1 and emitter(e.get('prefab') or e.get('name') or '')
                    and near_props(*_frame(e)[0]) >= 2]

    def siege_dressing(e):
        name = e.get('prefab') or e.get('name') or ''
        if be._mask(e, bits) != -1 or not SIEGE_EFFECT.search(name) or EFFECT_KEEP.search(name):
            return False
        if name.startswith(('battleground_', 'siege_fire')) and 'arena' not in scene:
            return True   # battle smoke and fire: never a peacetime room's (an arena's open-air smoke stays)
        (x, y, z), _ = _frame(e)
        if emitter(name) and any((p[0] - x) ** 2 + (p[1] - y) ** 2 + (p[2] - z) ** 2 < 4.0 for p in rubble_fires):
            return True   # a fire among the siege set's wall rubble and defender spawns
        near = [k for (p, k) in tagged if (p[0] - x) ** 2 + (p[1] - y) ** 2 < 9.0 and abs(p[2] - z) < 3.0]
        siege = sum(1 for k in near if not k)
        return siege >= 5 and siege >= 0.85 * len(near)   # (a civilian torch or pot at the corner's edge is fine)

    for e in ents:
        if not keep(be._mask(e, bits)):
            stats['other_variant'] += 1
            continue
        if siege_dressing(e):
            stats['siege_effect'] += 1
            continue
        if be._drop(e):
            stats['dropped'] += 1
            continue
        (x, y, z), (rx, ry, rz) = _frame(e)
        name = e.get('prefab') or e.get('name') or ''
        scripts = [s.get('name') for s in e.iter('script')]
        if name.startswith(('sp_', '_barrier_passage')) or any(USABLES.match(s or '') for s in scripts) or \
                any(t.startswith(('sp_', 'npc_', 'spawnpoint')) for t in _tags(e)):
            markers.append((name, x - anchor[0], y - anchor[1], z - anchor[2], rz, _tags(e)))
        # Spawn spots through the prefab definition (its tags are not in the scene file): sp_tavernkeeper, ...
        if SPOT_DEFS is not None:
            c_, s_ = math.cos(rz), math.sin(rz)
            R = [[c_, -s_, 0.0], [s_, c_, 0.0], [0.0, 0.0, 1.0]]
            found = []
            sps.spots(SPOT_DEFS.get(e.get('prefab')) if e.get('prefab') in SPOT_DEFS else e, R,
                      [x - anchor[0], y - anchor[1], z - anchor[2]], found)
            spots.extend((p_, fw, tags, nm, name) for (p_, fw, tags, nm) in found)
        be._clean(e, keep, stats_be)
        sc = e.find('scripts')
        if sc is not None:
            for s in list(sc):
                n = s.get('name', '')
                if INTERIOR_STRIP.match(n):
                    sc.remove(s)
            if not len(sc):
                e.remove(sc)
        for x_ in e.iter():
            x_.text = None if x_.text is not None and not x_.text.strip() else x_.text
            x_.tail = None
        kept.extend(_split_group(e, x, y, rz, target))
    # Pieces: compact patches of the interior (a few metres across), ~target xml entities each.
    items = sorted(((int(y // cell), int(x // cell), x, y, e) for x, y, e in kept), key=lambda it: (it[0], it[1]))
    chunks, cur, n = [], [], 0
    for it in items:
        size = sum(1 for _ in it[4].iter('game_entity'))
        if cur and (n + size > target or (it[0], it[1]) != (cur[-1][0], cur[-1][1]) and n >= target // 2):
            chunks.append(cur)
            cur, n = [], 0
        cur.append(it)
        n += size
    if cur:
        chunks.append(cur)
    pieces = []
    for part in chunks:
        body = ''.join(ET.tostring(it[4], encoding='unicode') for it in part)
        cx = sum(it[2] for it in part) / len(part) - anchor[0]
        cy = sum(it[3] for it in part) / len(part) - anchor[1]
        pieces.append((body, cx, cy, sum(1 for it in part for _ in it[4].iter('game_entity'))))
    stubs = {}
    holder = ET.Element('game_entity')
    ch = ET.SubElement(holder, 'children')
    for _, _, e in kept:
        ch.append(e)
    ss._prewarm_stubs(holder, stubs)
    terrain = root.find('terrain')
    return dict(pieces=pieces, markers=markers, spots=spots, anchor=anchor, bits=bits, keep=keep, stubs=stubs, stats=stats,
                terrain=terrain if terrain is not None and terrain.get('enabled') == 'true' else None,
                entities=sum(p[3] for p in pieces), xml_head=_head(os.path.join(d, 'scene.xscene')))


def _head(path):
    """The scene file up to <entities>, without its environment / terrain blocks (a piece is just entities)."""
    with open(path, encoding='utf-8') as fh:
        xs = fh.read(4_000_000)
    i = xs.find('<entities>')
    head = xs[:i + len('<entities>')]
    head = re.sub(r'<environment_properties.*?</environment_properties>', '', head, flags=re.S)
    head = re.sub(r'<terrain\b.*?</terrain>', '', head, flags=re.S)
    return head


def nav_prefab(d, keep, anchor, into=None, fid=1, dz=0.0):
    """The interior navmesh (civilian variant) shifted to the local frame: (prefab bytes, faces, bbox) or None.
    into=(mesh, vmap, emap): also append its faces to that (combined) mesh with face id fid, dz metres lower."""
    import nmg
    import rnm
    p = os.path.join(d, 'navmesh.bin')
    if not os.path.exists(p):
        return None
    nav = nmg.read(rnm.read(p), prefixed=False)
    faces = [f for f in nav.faces if keep(f['ints'][4])]
    m, vmap, emap = settlement_nav._new(nmg, nav.trailer), {}, {}
    ids = Counter()
    for f in faces:
        ints = list(f['ints'])
        ids[ints[2]] += 1
        ints[2] = 1          # one id for the whole interior: the loader attaches it unconnected (no world navmesh here)
        ints[4] = -1
        pts = [(nav.vertices[i][0] - anchor[0], nav.vertices[i][1] - anchor[1], nav.vertices[i][2] - anchor[2]) for i in f['verts']]
        settlement_nav._add_face(m, pts, vmap, emap, tuple(ints), keys=[('a', i) for i in f['verts']])
        if into is not None:
            ints[2] = fid
            settlement_nav._add_face(into[0], [(x, y, z - dz) for x, y, z in pts], into[1], into[2], tuple(ints),
                                     keys=[(fid, i) for i in f['verts']])
    v = np.array([nav.vertices[i] for f in faces for i in f['verts']]) - np.array(anchor)
    return nmg.write(m), len(m.faces), (v.min(0), v.max(0)), ids, (nav, faces)


def floor_grid(d, terrain, anchor, navinfo, step=1.0, pad=3, near=1.5):
    """Scenes standing on terrain (dungeons, arenas, shipyards): the scene's terrain under its navmesh, as a local-frame
    height grid. NaN = no floor there. With `near`, only where the terrain lies within that many metres of the navmesh
    face above it (a shipyard's navmesh runs over docks on the water, whose terrain is the sea bed); grown by `pad` points."""
    import terrain_bin as tb
    nx, ny = int(terrain.get('node_dimension_x')), int(terrain.get('node_dimension_y'))
    ns, mn, mx = float(terrain.get('node_size')), float(terrain.get('min_height')), float(terrain.get('max_height'))
    T = tb.read(os.path.join(d, 'terrain.bin'), nx * ny)
    imgs = [np.array(tb.node_pngs(b), dtype=np.float64) for b in T['chunks']['HGHT']['nodes']]
    V = imgs[0].shape[0]
    nav, faces = navinfo
    vs = np.array(nav.vertices)
    used = np.array(sorted({i for f in faces for i in f['verts']}))
    x0, y0 = vs[used, 0].min() - pad * step, vs[used, 1].min() - pad * step
    x1, y1 = vs[used, 0].max() + pad * step, vs[used, 1].max() + pad * step
    gx, gy = int(math.ceil((x1 - x0) / step)) + 1, int(math.ceil((y1 - y0) / step)) + 1
    xs, ys = x0 + np.arange(gx) * step, y0 + np.arange(gy) * step
    # Mask: grid points inside a navmesh face (2D), grown by `pad` points.
    inside = np.zeros((gy, gx), bool)
    navz = np.full((gy, gx), np.nan)
    X, Y = np.meshgrid(xs, ys)
    for f in faces:
        P = vs[f['verts'], :2]
        Pz = vs[f['verts'], 2]
        i0, i1 = max(0, int((P[:, 0].min() - x0) / step)), min(gx - 1, int((P[:, 0].max() - x0) / step) + 1)
        j0, j1 = max(0, int((P[:, 1].min() - y0) / step)), min(gy - 1, int((P[:, 1].max() - y0) / step) + 1)
        sx, sy = X[j0:j1 + 1, i0:i1 + 1], Y[j0:j1 + 1, i0:i1 + 1]
        ok = np.ones(sx.shape, bool)
        n = len(P)
        area = sum(P[k, 0] * P[(k + 1) % n, 1] - P[(k + 1) % n, 0] * P[k, 1] for k in range(n))
        sgn = 1.0 if area >= 0 else -1.0
        for k in range(n):
            ax, ay = P[k]
            bx, by = P[(k + 1) % n]
            ok &= sgn * ((bx - ax) * (sy - ay) - (by - ay) * (sx - ax)) >= -1e-6
        inside[j0:j1 + 1, i0:i1 + 1] |= ok
        # The face's plane height at the grid points (from its first three corners).
        q = vs[f['verts'][:3]]
        nrm = np.cross(q[1] - q[0], q[2] - q[0])
        if abs(nrm[2]) > 1e-6:
            fz = q[0][2] - (nrm[0] * (sx - q[0][0]) + nrm[1] * (sy - q[0][1])) / nrm[2]
            sub = navz[j0:j1 + 1, i0:i1 + 1]
            sub[ok] = np.where(np.isnan(sub[ok]), fz[ok], np.fmax(sub[ok], fz[ok]))
    def h(px, py):
        i, j = min(nx - 1, max(0, int(px // ns))), min(ny - 1, max(0, int(py // ns)))
        im = imgs[j * nx + i]
        u = min(V - 1.0, max(0.0, (px - i * ns) / ns * (V - 1)))
        v = min(V - 1.0, max(0.0, (py - j * ns) / ns * (V - 1)))
        u0, v0 = int(u), int(v)
        u1, v1 = min(V - 1, u0 + 1), min(V - 1, v0 + 1)
        fu, fv = u - u0, v - v0
        q = (im[v0, u0] * (1 - fu) + im[v0, u1] * fu) * (1 - fv) + (im[v1, u0] * (1 - fu) + im[v1, u1] * fu) * fv
        return mn + q / 65535.0 * (mx - mn)
    for j, i in zip(*np.nonzero(inside)) if near is not None else ():
        if not abs(h(xs[i], ys[j]) - navz[j, i]) <= near:
            inside[j, i] = False
    grown = inside.copy()
    for _ in range(pad):
        g = grown.copy()
        g[1:, :] |= grown[:-1, :]; g[:-1, :] |= grown[1:, :]; g[:, 1:] |= grown[:, :-1]; g[:, :-1] |= grown[:, 1:]
        grown = g
    H = np.full((gy, gx), np.nan, np.float32)
    for j in range(gy):
        for i in range(gx):
            if grown[j, i]:
                H[j, i] = h(xs[i], ys[j]) - anchor[2]
    # Texture of the terrain's first (default) layer: the stone / soil the floor is painted with.
    tex = {}
    lay = terrain.find('layers')
    first = lay.find('layer') if lay is not None else None
    summer = first.find('summer') if first is not None else None
    for t in (summer.find('textures') if summer is not None and summer.find('textures') is not None else []):
        if t.get('name') and t.get('name') != 'none':
            tex[t.get('type')] = t.get('name')
    scale = summer.get('scale', '7.000, 7.000') if summer is not None else '7.000, 7.000'
    texline = ';'.join(f'{k}={v}' for k, v in tex.items()) + f';tile={scale.split(",")[0].strip()}'
    data = b'CWEF' + struct.pack('<2i3f', gx, gy, x0 - anchor[0], y0 - anchor[1], step) + H.tobytes()
    tb_ = texline.encode('utf-8')
    data += struct.pack('<i', len(tb_)) + tb_
    return data, int(grown.sum()), texline


def atmosphere(d):
    """{key: value} of the scene's own atmosphere.xml (ATMO_KEYS; fog_ambient_color from <global_ambient>), or {}."""
    p = os.path.join(d, 'atmosphere.xml')
    if not os.path.exists(p):
        return {}
    root = ET.parse(p).getroot()
    out = {v.get('name'): v.get('value') for v in root.iter('value') if v.get('name') in ATMO_KEYS}
    ga = root.find('global_ambient')
    if ga is not None and ga.get('fog_ambient_color'):
        out['fog_ambient_color'] = ga.get('fog_ambient_color')
    return {k: v.replace(' ', '') for k, v in out.items()}


def doors(module_dir, world):
    """settlement -> {location: (x, y, z, fx, fy, fz)} from the world's prop rows (the passage prefabs, world frame)."""
    out = defaultdict(dict)
    with open(os.path.join(module_dir, f'native_props_{world}.tsv'), encoding='utf-8') as fh:
        for line in fh:
            if '_barrier_' not in line:
                continue
            f = line.rstrip('\r\n').split('\t')
            loc = DOOR_PREFABS.get(f[1])
            if loc is None or len(f) < 16 or 'c' not in (f[16] if len(f) > 16 else 'cs'):
                continue
            fv = np.array([float(v) for v in f[8:11]])
            fv /= max(1e-6, np.linalg.norm(fv))
            out[f[15]][loc] = (float(f[2]), float(f[3]), float(f[4]), *map(float, fv))
    return out


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    module_dir, world = args[0], args[1]
    naval = '--naval' in sys.argv
    keep_usables = '--keep-usables' in sys.argv
    only = None
    # --set=NAME: every file under that name (StreamPacks/<world>_NAME, native_NAME_<world>.tsv, NavMeshPrefabs/cwe_in<suffix>_*),
    # so a new build never overwrites a set other code still reads; the loader takes the newest set it finds.
    iset = next((a[6:] for a in sys.argv if a.startswith('--set=')), 'interiors')
    navp = 'cwe_in' + iset[len('interiors'):]
    for a in sys.argv:
        if a.startswith('--only='):
            only = set(a[7:].split(','))
    game_modules = os.path.dirname(os.path.abspath(module_dir))
    dirs = stl.scene_obj_dirs_for(game_modules, naval)
    if keep_usables:
        names = [n for n in be.STRIP_SCRIPTS.pattern[2:-2].split('|') if not USABLES.match(n)]
        be.STRIP_SCRIPTS = re.compile('^(' + '|'.join(names) + ')$')
    be.KNOWN_PREFABS = None      # interiors load with the modules their scenes come from (run with -Naval)
    global SPOT_DEFS
    SPOT_DEFS = sps.prefab_defs(game_modules, naval)
    ids = [l.split(TAB)[0] for l in open(os.path.join(module_dir, f'native_settlements_{world}.tsv'), encoding='utf-8') if l.strip()]
    xml_path = os.path.join(game_modules, 'NavalDLC' if naval else 'SandBox', 'ModuleData', 'settlements.xml')
    root = ET.parse(xml_path).getroot()
    door_rows = doors(module_dir, world)
    L, scenes = [], set()
    for s in root.iter('Settlement'):
        sid = s.get('id')
        if sid not in ids or (only and sid not in only):
            continue
        locs = s.find('Locations')
        if locs is None:
            continue
        for l in locs:
            lid = l.get('id')
            if lid not in LOCATIONS:
                continue
            names = [l.get('scene_name') or ''] + [l.get(f'scene_name_{k}') or '' for k in (1, 2, 3)]
            names = [(n or names[0]).replace(' ', '_') for n in names]   # Location.GetSceneName falls back to level 0
            scenes.update(n for n in names if n)
            dr = door_rows.get(sid, {}).get(lid)
            L.append((sid, lid, names, dr))
    print(f'{len({x[0] for x in L})} settlements, {len(L)} interior locations ({sum(1 for x in L if x[3])} with a door in the world), '
          f'{len(scenes)} distinct interior scenes')
    packs = os.path.join(module_dir, 'StreamPacks', world + '_' + iset)
    os.makedirs(packs, exist_ok=True)
    for f in os.listdir(packs):
        os.remove(os.path.join(packs, f))
    pre = os.path.join(module_dir, 'NavMeshPrefabs')
    # The interiors depend on the world only through the door rows (the L lines): everything else is one build-cache
    # product (World Architecture v2 part 5), keyed by the interior scenes' files, the prefabs and the options.
    import build_cache
    import glob
    stamp = lambda f: (f, os.path.getsize(f), os.path.getmtime(f))
    sdirs = {sc: scene_dir(sc, dirs) for sc in sorted(scenes)}
    stage = build_cache.Stage('interiors', build_cache.digest(
        build_cache.code_of('stream_interiors.py', 'bake_entities.py', 'settlement_spots.py', 'settlement_nav.py', 'stream_settlements.py'),
        sorted(stamp(f) for m in ('Native', 'SandBoxCore', 'SandBox') + (('NavalDLC',) if naval else ())
               for f in glob.glob(os.path.join(game_modules, m, 'Prefabs', '**', '*.xml'), recursive=True)),
        be.STRIP_SCRIPTS.pattern, keep_usables), compress=True)
    key = stage.key(world, iset, navp, [(sc, d, sorted(stamp(os.path.join(d, f)) for f in os.listdir(d) if os.path.isfile(os.path.join(d, f))) if d else None)
                                        for sc, d in sdirs.items()])
    prod = stage.get(key)
    if prod is not None:
        for rel, data in prod['files']:
            f = os.path.join(module_dir, rel)
            os.makedirs(os.path.dirname(f), exist_ok=True)
            with open(f, 'wb') as fh:
                fh.write(data)
        lines = list(prod['lines'])
        print(prod['log'], end='')
    else:
        import io
        import contextlib
        log = io.StringIO()
        with contextlib.redirect_stdout(_Tee(sys.stdout, log)):
            lines, written = _cut_interiors(module_dir, world, iset, navp, scenes, dirs, keep_usables, packs, pre)
        stage.put(key, dict(lines=lines, log=log.getvalue(),
                            files=[(os.path.relpath(f, module_dir), open(f, 'rb').read()) for f in written]), label=iset)
    stage.report()
    for sid, lid, names, dr in L:
        door = '\t'.join(f'{v:.3f}' for v in dr) if dr else '\t'.join(['nan'] * 6)
        lines.append(TAB.join(['L', sid, lid] + names) + TAB + door)
    with open(os.path.join(module_dir, f'native_{iset}_{world}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(lines) + NL)


class _Tee:
    def __init__(self, *outs):
        self.outs = outs

    def write(self, x):
        for o in self.outs:
            o.write(x)

    def flush(self):
        for o in self.outs:
            o.flush()


def _cut_interiors(module_dir, world, iset, navp, scenes, dirs, keep_usables, packs, pre):
    """Every interior scene cut into its pack, navmesh prefabs and floor; the prewarm scene. Returns (manifest lines
    but the L lines, the files written)."""
    lines, all_stubs, totals = [], {}, Counter()
    written = []
    # Combined navmesh prefabs: importing one prefab costs ~1 s on the whole-map navmesh (3.5M faces) whatever its size,
    # so the loader imports every interior's navmesh in one go as the mission starts: up to 49 scenes per prefab (one
    # dynamic id block holds 50 ids), scene k with face id k, kept COMBINED_DZ * k metres below the world until the
    # loader attaches it to its pocket entity (whose frame then carries it up).
    import nmg
    combined, combined_n, combined_rows = [], 0, []
    for scene in sorted(scenes):
        d = scene_dir(scene, dirs)
        if d is None:
            print(f'  {scene}: NOT FOUND')
            continue
        c = cut_scene(scene, d, keep_usables)
        atmo = atmosphere(d)
        if atmo:
            lines.append(TAB.join(['A', scene, ';'.join(f'{k}={v}' for k, v in sorted(atmo.items()))]))
        all_stubs.update(c['stubs'])
        prefix = f'{world}_{iset}__{scene}__'
        pack = os.path.join(packs, scene + '.pack')
        written.append(pack)
        ax, ay, az = c['anchor']
        with open(pack, 'wb') as fh:
            for k, (body, cx, cy, n) in enumerate(c['pieces']):
                name, group = f'{prefix}{k:04d}', f'cwe_in_{scene}_{k:04d}'
                xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{name}"', c['xml_head'], count=1) + NL +
                       f'<game_entity name="{group}" mobility="0"><transform position="{-ax:.3f}, {-ay:.3f}, {-az:.3f}" />'
                       f'<children>{body}</children></game_entity>' + NL + '</entities>' + NL + '</scene>' + NL)
                data = xml.encode('utf-8')
                fh.write(f'{name}{NL}{len(data)}{NL}'.encode('utf-8') + data)
                lines.append(TAB.join(['P', scene, name, group, f'{cx:.2f}', f'{cy:.2f}', str(n)]))
        if combined_n % 49 == 0:
            combined.append((settlement_nav._new(nmg, b''), {}, {}))
        k = combined_n % 49 + 1
        dz = COMBINED_DZ * (k + 10)
        nav = nav_prefab(d, c['keep'], c['anchor'], into=combined[-1], fid=k, dz=dz)
        if nav:
            combined[-1][0].trailer = nav[4][0].trailer
            combined_rows.append(TAB.join(['N', f'{navp}__all_{len(combined) - 1}', scene, str(k), f'{dz:.1f}']))
            combined_n += 1
        navname, size, floor = '-', (0, 0, 0), 0
        if nav:
            data, nfaces, (lo, hi), fids, navinfo = nav
            navname = f'{navp}_{scene}'
            open(os.path.join(pre, navname + '.bin'), 'wb').write(data)
            written.append(os.path.join(pre, navname + '.bin'))
            size = hi - lo
            totals['faces'] += nfaces
        if c['terrain'] is not None and nav:
            # Outdoor scenes (arenas, shipyards) get a wider apron of ground around their navmesh.
            fdata, cells, tex = floor_grid(d, c['terrain'], c['anchor'], navinfo, **(dict(pad=3, near=None) if atmo.get('is_indoor') == 'true' else dict(pad=10, near=1.5)))
            open(os.path.join(packs, scene + '.floor'), 'wb').write(fdata)
            written.append(os.path.join(packs, scene + '.floor'))
            floor = 1
            print(f'    floor: {cells} grid points from its terrain, {tex}')
        for (name, x, y, z, rz, tags) in c['markers']:
            lines.append(TAB.join(['M', scene, name, f'{x:.3f}', f'{y:.3f}', f'{z:.3f}', f'{rz:.4f}', ','.join(tags)]))
        for (p_, fw, tags, nm, prefab) in c['spots']:
            lines.append(TAB.join(['T', scene, f'{p_[0]:.3f}', f'{p_[1]:.3f}', f'{p_[2]:.3f}', f'{fw[0]:.3f}', f'{fw[1]:.3f}',
                                   ','.join(tags), prefab, nm]))
        lines.append(TAB.join(['S', scene, str(len(c['pieces'])), str(c['entities']), navname, str(floor),
                               f'{ax:.3f},{ay:.3f},{az:.3f}', f'{size[0]:.1f},{size[1]:.1f},{size[2]:.1f}']))
        totals['pieces'] += len(c['pieces'])
        totals['entities'] += c['entities']
        print(f'  {scene}: {len(c["pieces"])} pieces, {c["entities"]} xml entities, {len(c["markers"])} markers, '
              f'navmesh {nav[1] if nav else 0} faces (authored ids {dict(nav[3]) if nav else {}}), size {size[0]:.0f} x {size[1]:.0f} x {size[2]:.0f} m, '
              f'{os.path.getsize(pack) / 1e3:.0f} kB; {dict(c["stats"])}')
    for i, (m, _, _) in enumerate(combined):
        open(os.path.join(pre, f'{navp}__all_{i}.bin'), 'wb').write(nmg.write(m))
        written.append(os.path.join(pre, f'{navp}__all_{i}.bin'))
    lines.extend(combined_rows)
    print(f'combined navmesh prefabs: {len(combined)} ({combined_n} scenes, {sum(len(m.faces) for m, _, _ in combined)} faces)')
    # Prewarm scene: every interior resource once, far below the world (read once at mission start if asked for).
    obj = os.path.join(module_dir, 'SceneObj', f'{world}_{iset}__prewarm')
    os.makedirs(obj, exist_ok=True)
    head = re.sub(r'<scene name="[^"]+"', f'<scene name="{world}_{iset}__prewarm"', c['xml_head'], count=1)
    body = ''.join(f'<game_entity name="cwe_ipw_{i}"{"".join(f" {k}=\"{v}\"" for k, v in s.attrib.items())}>'
                   f'<transform position="0.000, 0.000, -2000.000" />' + ''.join(ET.tostring(x, encoding='unicode') for x in s) +
                   '</game_entity>' for i, s in enumerate(ET.fromstring(k_) for k_ in all_stubs))
    with open(os.path.join(obj, 'scene.xscene'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(head + NL + f'<game_entity name="cwe_inprewarm" mobility="0"><transform position="0.000, 0.000, 0.000" />'
                 f'<children>{body}</children></game_entity>' + NL + '</entities>' + NL + '</scene>' + NL)
    written.append(os.path.join(obj, 'scene.xscene'))
    print(f'interiors: {len(scenes)} scenes -> {totals["pieces"]} pieces, {totals["entities"]} xml entities, '
          f'{totals["faces"]} navmesh faces; prewarm {len(all_stubs)} distinct resource entities; manifest native_{iset}_{world}.tsv')
    return lines, written


if __name__ == '__main__':
    main()
