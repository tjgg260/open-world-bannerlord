"""Props made by game code, run offline (R-132 M7, plan 8.1 T1): the fixed-place spawners of spawners.tsv (class fixed), each
ported from its C# method line for line, so their props are judged like any placed piece (S1, S2, W8, S4-S8).

A port returns placements: dict(prefab, M (4 x 4 world frame, scene metres), key, owner, spawner, note). The layer resolves
each prefab with the kit's own resolver (its components and children, as kit.World._entity does for a pack's entity), as an
instance of src 'spawn:<spawner>', kind 'spawned', owner the site's id, so every rule sees them as pieces the mod placed.

Settings: the shipping profile the DLL embeds (CalradiaWorldEngine/battle_settings.shipping.txt), with --set key=value
overrides; a variant tag (e.g. 'wild_hitch_fence=0') names a layer made with overrides, saved beside the base layer.

Layer files in the world's folder (wi.world_dir): spawned[@<variant>].npz (shape ids, 3 x 4 matrices), .tsv (#, src, key,
owner, kind, name, note), .json (shapes), _markers.tsv; wi.Loaded(spawned='' or a variant) appends them after the pack rows.

  python -I spawned.py <module> <world> [--set k=v ...]      (writes the layer; prints the counts per spawner)"""
import json
import math
import os
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import grounds  # noqa: E402
REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
PROFILE = os.path.join(REPO, 'CalradiaWorldEngine', 'battle_settings.shipping.txt')
NL, TAB = chr(10), chr(9)
GOLDEN = 2.399           # WildernessLife.Props: each prop a golden angle on from the last


# ---------------------------------------------------------------------------------------------------------------- settings

# A batch's settings file over the shipping profile (wi --settings; coordinator-3 11-30, D137): vc13 ran with 145 keys at 1 and
# the gate judged it with the profile only (worksite_ground=0), so the work-site roots were judged 0.35 m up: a game-off
# judgement of a game-on batch. Set once per process by use_overlay; settings() and the spawned layer's name follow it.
OVERLAY = [None]


def use_overlay(path):
    if path and not os.path.isfile(path):
        raise SystemExit(f'--settings {path}: no such file')
    OVERLAY[0] = os.path.abspath(path) if path else None


def overlay_tag():
    """'' with no overlay, else 'settings=<file stem>-<sha1 of its bytes, 8>' (the spawned layer's tag and the gate's label)."""
    if not OVERLAY[0]:
        return ''
    import hashlib
    h = hashlib.sha1(open(OVERLAY[0], 'rb').read()).hexdigest()[:8]
    return f"settings={os.path.splitext(os.path.basename(OVERLAY[0]))[0]}-{h}"


def overlay_label():
    return f'{OVERLAY[0]} ({overlay_tag()})' if OVERLAY[0] else 'shipping profile only'


def _read_kv(path, S):
    for l in open(path, encoding='utf-8').read().splitlines():
        l = l.strip()
        if not l or l.startswith('#') or '=' not in l:
            continue
        k, _, v = l.partition('=')
        S[k.strip()] = v.strip()


def settings(path=PROFILE, overrides=()):
    """{key: value string}: the profile's key=value lines (comments and blanks skipped), then the batch's settings file (OVERLAY,
    over the shipping profile only), then the overrides ('k=v')."""
    S = {}
    _read_kv(path, S)
    if OVERLAY[0] and path == PROFILE:
        _read_kv(OVERLAY[0], S)
    for o in overrides:
        k, _, v = o.partition('=')
        S[k.strip()] = v.strip()
    return S


def on(S, key, default=0):
    try:
        return int(float(S.get(key, default))) != 0
    except ValueError:
        return False


def yaw_frame(x, y, z, yaw):
    """The C# frame: MatrixFrame.Identity, rotation.RotateAboutUp(yaw), origin (x, y, z)."""
    c, s = math.cos(yaw), math.sin(yaw)
    M = np.eye(4)
    M[:3, :3] = [[c, -s, 0.0], [s, c, 0.0], [0.0, 0.0, 1.0]]
    M[:3, 3] = (x, y, z)
    return M


# ---------------------------------------------------------------------------------------------------------------- WildernessLife

def wild_sites(M, scene):
    """wilderness_sites_<world>.tsv (WildSites.Load): id, kind, culture, owner, x, y, z, heading, radius, flags, template."""
    p = os.path.join(M, f'wilderness_sites_{scene}.tsv')
    out = []
    for l in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
        if not l.strip() or l.startswith('#'):
            continue
        f = l.split(TAB)
        if len(f) < 11:
            continue
        out.append(dict(id=f[0], kind=f[1], culture=f[2], owner=f[3], x=float(f[4]), y=float(f[5]), z=float(f[6]),
                        heading=float(f[7]), radius=float(f[8]), flags=set(x for x in f[9].split(',') if x), template=f[10]))
    return out


def _tent(cult, i=0):
    if cult == 'khuzait':
        return 'khuzait_tent_a' if i % 2 == 0 else 'khuzait_tent_b'
    if cult == 'aserai':
        return 'aserai_street_tent_a' if i % 2 == 0 else 'arabian_tower_tent_a'
    if cult == 'battania':
        return 'battania_street_tent_a'
    if cult in ('sturgia', 'nord'):
        return 'sturgia_village_tent_a'
    return 'empire_street_tent_0' + str(1 + i % 6)


def _banner(cult):
    return 'sturgia' if cult == 'nord' else cult


def wild_props(s, first, prefabs, ground_at, note=''):
    """WildernessLife.Props: prop i at the site's heading + (first + i) golden angles, min(radius, 4 + 3.5 (first + i)) m out, on the
    engine terrain (scene.GetTerrainHeight(p, true): engine_terrain), turned about up by its angle + pi."""
    out = []
    base = s['heading'] * math.pi / 180.0
    for i, pf in enumerate(prefabs):
        if not pf:
            continue
        a = base + (first + i) * GOLDEN
        r = min(s['radius'], 4.0 + (first + i) * 3.5)
        x, y = s['x'] + math.cos(a) * r, s['y'] + math.sin(a) * r
        z = float(ground_at(np.array([x]), np.array([y]))[0])
        out.append(dict(prefab=pf, M=yaw_frame(x, y, z, a + math.pi), key=f"{s['id']}/{first + i}", owner=s['id'],
                        spawner='WildernessLife', note=note))
    return out


# Kinds whose props depend on run-time state (WildernessLife.Show / Update): outside, by kind.
WILD_STATE = {'campground': 'a camp pitched by an army gathering, a fair or refugees (CampAt)',
              'beacon': 'lit only while an enemy army is near (Threat), or by the beacon chain',
              'ruin': 'no props; a cache on a cooldown'}


def wilderness(M, scene, S, ground_at):
    """WildernessLife.Show (the props as the site comes into view), the inn yard (alive_inn_yard) and its night torches
    (NightYard, while it is dark). The culture is the site's own column (Show takes the owner's culture, which a campaign does
    not change for a settlement's own sites before the player can see them). Forts: as held (Show's burnt branch is state).
    -> placements, notes {kind: sites}."""
    if not on(S, 'wilderness', 1):
        return [], {'off': 1}
    hitch = 'fence_a' if on(S, 'wild_hitch_fence') else 'horse_barrier_a'
    out, notes = [], {}
    for s in wild_sites(M, scene):
        k, cult = s['kind'], s['culture']
        notes[k] = notes.get(k, 0) + 1
        if k == 'inn':
            out += wild_props(s, 0, [_tent(cult), 'burning_campfire', 'bd_barrel_a', 'bd_barrel_b', f'banner_{_banner(cult)}_village',
                                     'bd_hay_cart_a'], ground_at)
            if on(S, 'alive_inn_yard'):
                out += wild_props(s, 6, ['bd_table_a', 'bd_chair_c', 'bd_chair_c', 'bd_table_a', 'bd_chair_c', hitch, hitch, 'trough',
                                         'bd_sack_a'], ground_at, note='yard')
                out += wild_props(s, 16, ['torch', 'torch', 'burning_campfire'], ground_at, note='night')
        elif k == 'relay_post':
            out += wild_props(s, 0, ['campfire', 'bd_barrel_c', hitch], ground_at)
        elif k == 'trading_post':
            out += wild_props(s, 0, [_tent(cult), _tent(cult), 'bd_barrel_heap_a', f'banner_{_banner(cult)}_village'], ground_at)
        elif k == 'fort':
            out += wild_props(s, 0, [f'banner_{_banner(cult)}_keep', 'burning_campfire', 'campfire', 'bd_barrel_heap_b'], ground_at)
        elif k == 'tower':
            out += wild_props(s, 0, [f'banner_{_banner(cult)}_village', 'campfire'], ground_at)
        elif k == 'toll':
            out += wild_props(s, 0, ['horse_barrier_a', 'campfire'], ground_at)
        elif k == 'hermitage':
            out += wild_props(s, 0, ['campfire'], ground_at)
        elif k in ('mill', 'working_site', 'shieling'):
            out += wild_props(s, 0, [_tent(cult) if k == 'shieling' else 'bd_hay_cart_b', 'bd_barrel_d'], ground_at)
    return out, notes


# ---------------------------------------------------------------------------------------------------------------- Signposts

SIGN_POST, SIGN_BOARD, SIGN_OFFSET = 'bd_pole_3m', 'shop_sign__a', 4.0


def road_network(M, scene):
    """RoadNetwork.Load: nodes (id -> kind, pos) and segments (tier, flags, from, to, points, length), less the window's corner
    (-MapToScene(0): native_scene_map's cx0, cy0). -> (nodes {id: dict}, segs [dict]) or None."""
    import grounds
    gp, np_ = os.path.join(M, f'native_road_graph_{scene}.tsv'), os.path.join(M, f'native_road_nodes_{scene}.tsv')
    if not (os.path.exists(gp) and os.path.exists(np_)):
        return None
    ox, oy = grounds.window_origin(M, scene)
    nodes = {}
    for l in open(np_, encoding='utf-8').read().splitlines():
        f = l.split(TAB)
        if len(f) < 4:
            continue
        try:
            nodes[int(f[0])] = dict(id=int(f[0]), kind=f[1], pos=(float(f[2]) - ox, float(f[3]) - oy), segs=[])
        except ValueError:
            continue
    for i in range(max(nodes) + 1 if nodes else 0):      # RoadNetwork.Load: an id the table skips is an 'end' with no place
        nodes.setdefault(i, dict(id=i, kind='end', pos=None, segs=[]))
    segs = []
    for l in open(gp, encoding='utf-8').read().splitlines():
        f = l.split(TAB)
        if len(f) < 8:
            continue
        pts = [p.split(',') for p in f[7].split()]
        if len(pts) < 2:
            continue
        try:
            poly = [(float(x) - ox, float(y) - oy) for x, y in pts]
            a, b = int(f[5]), int(f[6])
        except ValueError:
            continue
        if a not in nodes or b not in nodes:
            continue
        t = f[1].lstrip('T')
        s = dict(i=len(segs), tier=int(t) if t.isdigit() else 3, flags=f[4], a=a, b=b, pts=poly,
                 length=sum(math.dist(poly[k], poly[k - 1]) for k in range(1, len(poly))), ferry='ferry' in f[4])
        segs.append(s)
        nodes[a]['segs'].append(s['i'])
        nodes[b]['segs'].append(s['i'])
    return nodes, segs


def settlements_known(M, scene):
    """The settlements the campaign can find (Settlement.Find): the world's settlement table's ids."""
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    return {l.split(TAB)[0] for l in open(p, encoding='utf-8').read().splitlines() if l and not l.startswith('#')} if os.path.exists(p) else set()


def _gate(n):
    return n['kind'][5:] if n['kind'].startswith('gate:') else None


def _sett(sid, known):
    if sid is None:
        return None
    if sid in known:
        return sid
    return sid[:-5] if sid.endswith('_port') and sid[:-5] in known else None


def _walk(nodes, segs, frm, start, start_len, here, known):
    """Signposts.Walk: Dijkstra from the road's far end (not back through the node) to the first settlement and the first
    town or castle. -> (first, fortification)."""
    import heapq
    dist, done, heap = {start: start_len}, {frm}, [(start_len, start)]
    first = fort = None
    while heap and (first is None or fort is None):
        d, n = heapq.heappop(heap)
        if n in done or dist.get(n) != d:
            continue
        done.add(n)
        if d > 60000.0:
            break
        s = _sett(_gate(nodes[n]), known)
        if s is not None and s != here:
            first = first or s
            if fort is None and s.startswith(('town_', 'castle_')):
                fort = s
        for si in nodes[n]['segs']:
            sg = segs[si]
            if sg['ferry']:
                continue
            o = sg['b'] if sg['a'] == n else sg['a']
            if o in done:
                continue
            nd = d + sg['length']
            if o in dist and dist[o] <= nd:
                continue
            dist[o] = nd
            heapq.heappush(heap, (nd, o))
    return first, fort


def signposts(M, scene, S, ground_at):
    """Signposts.Make for every signpost node (a junction of 3 or more roads, a settlement's gate): the post 4 m right of its first
    branch (a gate's 15 m out along it) at the engine terrain - 0.2 m, a board per branch (at most 3) 0.3 m along it, 2.7 - 0.3 i m
    up, turned along its road. -> placements, notes."""
    if not on(S, 'roads_signposts'):
        return [], {'off': 1}
    net = road_network(M, scene)
    if net is None:
        return [], {'no_graph': 1}
    nodes, segs = net
    known = settlements_known(M, scene)
    out, notes = [], dict(posts=0, no_branch=0)
    for n in nodes.values():
        gate = _sett(_gate(n), known)
        if n['pos'] is None or not n['segs'] or not ((n['kind'] == 'junction' and len(n['segs']) >= 3) or gate is not None):
            continue
        here = gate
        branches = []
        for si in sorted(n['segs'], key=lambda si: (segs[si]['tier'], -segs[si]['length'])):
            s = segs[si]
            if s['ferry']:
                continue
            fh = s['a'] == n['id']
            a = s['pts'][0] if fh else s['pts'][-1]
            b = s['pts'][min(len(s['pts']) - 1, 6)] if fh else s['pts'][max(0, len(s['pts']) - 7)]
            L = math.dist(a, b) or 1.0
            first, fort = _walk(nodes, segs, n['id'], s['b'] if fh else s['a'], s['length'], here, known)
            if first is None or any(o[1] == first and o[2] == fort for o in branches):
                continue
            branches.append(((( b[0] - a[0]) / L, (b[1] - a[1]) / L), first, fort))
            if len(branches) == 3:
                break
        if not branches:
            notes['no_branch'] += 1
            continue
        mx, my = branches[0][0]
        rx, ry = my, -mx                                   # Vec2.RightVec: (y, -x)
        g = 15.0 if _gate(n) is not None else 0.0
        x, y = n['pos'][0] + mx * g + rx * SIGN_OFFSET, n['pos'][1] + my * g + ry * SIGN_OFFSET
        z = float(ground_at(np.array([x]), np.array([y]))[0])
        key = f"node{n['id']}"
        out.append(dict(prefab=SIGN_POST, M=yaw_frame(x, y, z - 0.2, 0.0), key=key, owner=key, spawner='Signposts', note=''))
        for i, ((dx, dy), _f, _t) in enumerate(branches[:3]):
            out.append(dict(prefab=SIGN_BOARD, M=yaw_frame(x + dx * 0.3, y + dy * 0.3, z + 2.7 - i * 0.3, math.atan2(-dx, dy)),
                            key=f'{key}/{i}', owner=key, spawner='Signposts', note='board', part=True))
        notes['posts'] += 1
    return out, notes


# ---------------------------------------------------------------------------------------------------------------- TavernLife

# CultureObject.BoardGame (SandBoxCore/ModuleData/spcultures.xml board_game_type); a culture with none (the Nord) sets out no board.
BOARD_GAME = {'empire': 'Tablut', 'aserai': 'Seega', 'sturgia': 'Konane', 'vlandia': 'MuTorere', 'battania': 'BaghChal', 'khuzait': 'Puluc'}


def campaign_settlements():
    """{id: dict(culture, pos (x, y), gate (x, y) or None)} in map units from the campaign's settlements.xml (War Sails' NavalDLC
    file, which the naval campaign loads, else SandBox's)."""
    import kit
    if _CAMPAIGN:
        return _CAMPAIGN
    for mod in ('NavalDLC', 'SandBox'):
        p = os.path.join(kit.GAME, mod, 'ModuleData', 'settlements.xml')
        if not os.path.exists(p):
            continue
        for e in ET.parse(p).getroot().iter('Settlement'):
            num = lambda k: float(e.get(k)) if e.get(k) not in (None, '') else None  # noqa: E731
            gx, gy = num('gate_posX'), num('gate_posY')
            _CAMPAIGN[e.get('id')] = dict(culture=(e.get('culture') or '').replace('Culture.', ''), pos=(num('posX'), num('posY')),
                                          gate=(gx, gy) if gx is not None and gy is not None else None)
        break
    return _CAMPAIGN


_CAMPAIGN = {}


def map_to_scene(M, scene, v):
    """LivingWorld.MapToScene: v * scale - the window's corner (native_scene_map: scale, cx0, cy0)."""
    o = {}
    p = os.path.join(M, f'native_scene_map_{scene}.txt')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        k, _, val = line.strip().partition('=')
        o[k] = val
    sc = float(o.get('scale', 1.0))
    return (v[0] * sc - float(o.get('cx0', 0.0)), v[1] * sc - float(o.get('cy0', 0.0)))


def _left(v):
    return (-v[1], v[0])                                   # Vec2.LeftVec


def _tavern_table(table, side, yaw, ground_at, key, owner, cult, note, ground_z=None):
    """TavernLife's table, its two chairs (1 m to each side, turned +-1.57) and the culture's board (BoardCore: the table's frame
    0.78 m up, then the board prefab's own frame)."""
    def z_at(p):
        return ground_z(p) if ground_z else float(ground_at(np.array([p[0]]), np.array([p[1]]))[0])
    out = [dict(prefab='bd_table_a', M=yaw_frame(table[0], table[1], z_at(table), yaw), key=key + '/table', owner=owner, spawner='TavernLife', note=note)]
    for k, sgn in (('npc', 1.0), ('me', -1.0)):
        c = (table[0] + side[0] * sgn, table[1] + side[1] * sgn)
        out.append(dict(prefab='bd_chair_c', M=yaw_frame(c[0], c[1], z_at(c), yaw + 1.57 * sgn), key=f'{key}/chair_{k}', owner=owner,
                        spawner='TavernLife', note=note))
    game = BOARD_GAME.get(cult)
    if game:
        out.append(dict(prefab=f'BoardGame{game}_FullSetup', M=yaw_frame(table[0], table[1], z_at(table) + 0.78, yaw), key=key + '/board',
                        owner=owner, spawner='TavernLife', note=note, part=True, keep_root=True))
    return out


def tavern_inns(M, scene, S, ground_at):
    """TavernLife.SetupInn without a room (inn_rooms off or none): the inn's yard at (heading |id hash| % 628 / 100 rad) radius + 7 m
    out; the musicians' point 5 m left of it, the table 4 m right, its chairs and board (BoardCore). Shown for the nearest inn within
    140 m; each inn in the layer once."""
    import rng
    if not (on(S, 'alive_tavern') and on(S, 'alive_tavern_inns')):
        return [], {'off': 1}
    out, notes = [], dict(inns=0)
    for s in wild_sites(M, scene):
        if s['kind'] != 'inn':
            continue
        h = rng.string_hash(s['id'])
        ang = (abs(h) % 628) / 100.0
        d = (math.cos(ang), math.sin(ang))
        side = _left(d)
        yard = (s['x'] + d[0] * (s['radius'] + 7.0), s['y'] + d[1] * (s['radius'] + 7.0))
        mus = (yard[0] + side[0] * 5.0, yard[1] + side[1] * 5.0)
        z = float(ground_at(np.array([mus[0]]), np.array([mus[1]]))[0])
        out.append(dict(prefab='sp_npc_musicians_a', M=yaw_frame(mus[0], mus[1], z, ang + 3.14), key=s['id'] + '/musicians', owner=s['id'],
                        spawner='TavernLife', note='inn'))
        table = (yard[0] - side[0] * 4.0, yard[1] - side[1] * 4.0)
        out += _tavern_table(table, side, ang, ground_at, s['id'], s['id'], s['culture'], 'inn')
        notes['inns'] += 1
    return out, notes


def tavern_yards(M, scene, S, ground_at):
    """TavernLife.SetupYard: a shut tavern's yard (interiors_closed, the tavern not in its building): its door (the catalog's L row)
    + 6 m out + 5 m left; the table turned to the outward direction (RotationInRadians), its chairs and the town's board. The game
    stands them on GetGroundHeightAtPosition (pieces too) unless that is over 3 m off the door's height; offline: the drawn ground,
    with the same 3 m rule (a street piece over the terrain is not modelled). yard_tables (yard_planned_table) is not read: off."""
    import m7
    if not (on(S, 'alive_tavern') and on(S, 'alive_tavern_yard') and on(S, 'interiors_closed')):
        return [], {'off': 1}
    placed = {k for k, _r, _s in m7.room_rows(M, scene, S)} if on(S, 'interiors_in_buildings') else set()
    cat, _set = m7.catalog(M, scene)
    cult = {k: v['culture'] for k, v in campaign_settlements().items()}       # town.Culture
    fw = _catalog_forward(M, scene)
    out, notes = [], dict(yards=0)
    for sett, locs in cat.items():
        if not sett.startswith('town_') or f'{sett}|tavern' in placed:
            continue
        door = dict(locs).get('tavern')
        fv = fw.get((sett, 'tavern'))
        if door is None or fv is None:
            continue
        n = math.hypot(*fv) or 1.0
        o = (-fv[0] / n, -fv[1] / n)
        side = _left(o)
        table = (door[0] + o[0] * 6.0 + side[0] * 5.0, door[1] + o[1] * 6.0 + side[1] * 5.0)
        yaw = math.atan2(-o[0], o[1])

        def gz(q, dz=door[2]):
            g = float(ground_at(np.array([q[0]]), np.array([q[1]]))[0])
            return dz if (g != g or abs(g - dz) > 3.0) else g
        out += _tavern_table(table, side, yaw, ground_at, f'{sett}/yard', sett, cult.get(sett, ''), 'yard', ground_z=gz)
        notes['yards'] += 1
    return out, notes


def _catalog_forward(M, scene):
    """{(settlement, location): the door's forward (x, y)} from the catalog's L rows (columns 10, 11)."""
    out = {}
    for setname in ('interiors4', 'interiors'):
        p = os.path.join(M, f'native_{setname}_{scene}.tsv')
        if not os.path.exists(p):
            continue
        for l in open(p, encoding='utf-8').read().splitlines():
            f = l.split(TAB)
            if len(f) >= 12 and f[0] == 'L':
                try:
                    v = (float(f[10]), float(f[11]))
                    if v[0] == v[0]:
                        out[(f[1], f[2])] = v
                except ValueError:
                    pass
        return out
    return out


# ---------------------------------------------------------------------------------------------------------------- LandLookouts

CAIRN = {'battania': 'stone_pile_green_a', 'sturgia': 'stone_pile_green_b', 'nord': 'nord_rock_pile_03', 'empire': 'stone_pile_b',
         'aserai': 'stone_pile_desert_a', 'khuzait': 'stone_pile_c'}           # LookoutRules.CairnPrefab (else stone_pile_a)


def cairn_pieces(pid):
    """LookoutRules.Cairn: an FNV-1a hash of the id (uint), then Unit(k) = a mix of h + k * 2654435761; a big heap on top and three
    lesser 1.2-2.0 m out. -> [(dx, dy, yaw, scale)]. (C#'s float32 rounding is not modelled: under a millimetre.)"""
    h = 2166136261
    for u in [pid.encode('utf-16-le')[i] | (pid.encode('utf-16-le')[i + 1] << 8) for i in range(0, len(pid) * 2, 2)]:
        h = ((h ^ u) * 16777619) & 0xFFFFFFFF

    def unit(k):
        x = (h + k * 2654435761) & 0xFFFFFFFF
        x ^= x >> 15
        x = (x * 2246822519) & 0xFFFFFFFF
        x ^= x >> 13
        return (x & 0xFFFFFF) / float(0x1000000)
    out = [(0.0, 0.0, unit(0) * 6.2832, 1.15 + 0.2 * unit(1))]
    a0 = unit(2) * 6.2832
    for i in range(1, 4):
        a, d = a0 + i * 2.0944 + (unit(10 + i) - 0.5) * 0.6, 1.2 + 0.8 * unit(20 + i)
        out.append((math.cos(a) * d, math.sin(a) * d, unit(30 + i) * 6.2832, 0.55 + 0.25 * unit(40 + i)))
    return out


def lookout_rows(M, scene):
    """LookoutRules.Parse: 9 or 14 columns, a unique id, 0 < radius <= 60, x and y not negative."""
    p = os.path.join(M, f'land_lookouts_{scene}.tsv')
    out, seen = [], set()
    for l in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
        if not l.strip() or l[0] == '#':
            continue
        f = l.split(TAB)
        try:
            x, y, r = float(f[1]), float(f[2]), float(f[4])
            [float(v) for v in f[3:9]]
            if len(f) >= 14:
                [float(v) for v in f[9:14]]
        except (ValueError, IndexError):
            continue
        if not f[0].strip() or f[0] in seen or r <= 0 or r > 60 or x < 0 or y < 0:
            continue
        seen.add(f[0])
        out.append((f[0].strip(), x, y))
    return out


def land_lookouts(M, scene, S, ground_at):
    """LandLookouts.Raise for every lookout (raised within 320 m of the player): its nearest town, castle or village (campaign position)
    gives the culture's stone heap; four heaps at the engine terrain - 0.05 m, turned and scaled as LookoutRules.Cairn."""
    if not on(S, 'alive_places_land_lookouts'):
        return [], {'off': 1}
    camp = campaign_settlements()
    setts = [(k, map_to_scene(M, scene, v['pos']), v['culture']) for k, v in camp.items()
             if k.startswith(('town_', 'castle_', 'village_')) and v['pos'][0] is not None]
    out = []
    rows = lookout_rows(M, scene)
    for pid, x, y in rows:
        if not pid.startswith('lk_'):                 # LandLookouts.Is: the IdPrefix
            continue
        near = min(setts, key=lambda s: (s[1][0] - x) ** 2 + (s[1][1] - y) ** 2) if setts else None
        prefab = CAIRN.get(near[2] if near else '', 'stone_pile_a')
        for k, (dx, dy, yaw, sc) in enumerate(cairn_pieces(pid)):
            px, py = x + dx, y + dy
            z = float(ground_at(np.array([px]), np.array([py]))[0])
            Mk = yaw_frame(px, py, z - 0.05, yaw)
            Mk[:3, :3] *= sc
            out.append(dict(prefab=prefab, M=Mk, key=f'{pid}/{k}', owner=pid, spawner='LandLookouts', note=near[0] if near else ''))
    return out, dict(lookouts=len(rows))


# ---------------------------------------------------------------------------------------------------------------- NoticeBoards

def notice_boards(M, scene, S, ground_at):
    """NoticeBoards.Place for each town (and village, alive_jobs_boards_more) of the world: its gate (JobsBehavior.GateIn: with
    alive_real_gate the world's own gate, native_settlements columns 4-5; else the campaign's gate_posX/Y), inward to its campaign
    position; the board 14 m in and 6 m to the left, at the engine terrain, turned atan2(-side.y, -side.x) - pi/2. Shown for the
    nearest settlement; each in the layer once."""
    if not on(S, 'alive_jobs'):
        return [], {'off': 1}
    camp = campaign_settlements()
    own = {}
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
        f = l.split(TAB)
        try:
            own[f[0]] = (f[1], (float(f[4]), float(f[5])))
        except (ValueError, IndexError):
            pass
    more = on(S, 'alive_jobs_boards_more')
    out, n = [], 0
    for sid, (kind, real_gate) in sorted(own.items()):
        c = camp.get(sid)
        if c is None or c['pos'][0] is None or not (kind == 'town' or (more and kind == 'village')):
            continue
        if on(S, 'alive_real_gate'):
            gate = real_gate
        elif c['gate'] is not None:
            gate = map_to_scene(M, scene, c['gate'])
        else:
            continue
        centre = map_to_scene(M, scene, c['pos'])
        L = math.dist(centre, gate)
        inward = ((centre[0] - gate[0]) / L, (centre[1] - gate[1]) / L) if L > 1e-6 else (1.0, 0.0)
        side = _left(inward)
        at = (gate[0] + inward[0] * 14.0 + side[0] * 6.0, gate[1] + inward[1] * 14.0 + side[1] * 6.0)
        z = float(ground_at(np.array([at[0]]), np.array([at[1]]))[0])
        yaw = math.atan2(-side[1], -side[0]) - math.pi / 2
        for pf in ('shop_sign_base_a1', 'shop_sign__a'):
            out.append(dict(prefab=pf, M=yaw_frame(at[0], at[1], z, yaw), key=f'{sid}/board/{pf}', owner=sid, spawner='NoticeBoards', note='',
                            part=pf == 'shop_sign__a'))   # (the sign hangs on the base: a part)
        n += 1
    return out, dict(boards=n)


# ---------------------------------------------------------------------------------------------------------------- Ambushes

def land_places(M, scene):
    """LandPlaceTable.Parse of land_places_<w>.tsv: the first commented line with a tab names the columns; a row needs id, kind, x,
    y, z (numbers), a unique id. -> [dict(id, kind, x, y, facing or None, flow (NaN when not a number))] in file order."""
    p = os.path.join(M, f'land_places_{scene}.tsv')
    col, out, seen = None, [], set()
    for line in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
        if not line:
            continue
        if line[0] == '#':
            if 'run_year=' in line:
                continue
            if col is None and line.find(TAB) > 0:
                col = {n.strip().lower(): i for i, n in enumerate(line.lstrip('# ').split(TAB))}
            continue
        if col is None:
            return out
        f = line.split(TAB)

        def S(n):
            return f[col[n]].strip() if n in col and col[n] < len(f) else ''

        def num(n):
            try:
                return float(S(n))
            except ValueError:
                return None
        if any(not S(n) for n in ('id', 'kind', 'x', 'y', 'z')) or S('id') in seen:
            continue
        x, y, z = num('x'), num('y'), num('z')
        if x is None or y is None or z is None:
            continue
        seen.add(S('id'))
        fa = num('facing')
        fa = fa if fa is not None else num('heading')
        fl = num('flow')
        out.append(dict(id=S('id'), kind=S('kind').lower(), x=x, y=y, facing=fa, flow=fl if fl is not None else float('nan')))
    return out


def _road_index(segs, cell=100.0):
    """RoadNetwork._index: every segment point by its 100 m cell, in load order."""
    idx = {}
    for s in segs:
        for k, (x, y) in enumerate(s['pts']):
            idx.setdefault((math.floor(x / cell), math.floor(y / cell)), []).append((s['i'], k))
    return idx


def nearest_road(segs, idx, p, radius, cell=100.0):
    """RoadNetwork.NearestRoad: the nearest segment point within radius over the cells round p (the first strictly nearer wins,
    cells by dx then dy). -> (segment, point index) or None."""
    r = int(math.ceil(radius / cell))
    cx, cy = math.floor(p[0] / cell), math.floor(p[1] / cell)
    best, bd = None, radius
    for dx in range(-r, r + 1):
        for dy in range(-r, r + 1):
            for si, pi in idx.get((cx + dx, cy + dy), ()):
                d = math.dist(segs[si]['pts'][pi], p)
                if d < bd:
                    bd, best = d, (segs[si], pi)
    return best


AMBUSH_PROPS = ('bd_cartbroken_a', 'bd_cartbroken_c', 'crate_a', 'crate_a_empty', 'fire_stones_bonfire')


def ambush_sites(M, scene, ground_at):
    """AmbushSites.Lurks (ambush_lurks): the land simulation's lurks on a built road (within 60 m), the cover to the higher side
    (a rise of 1 m or more) else the place's own side; sorted by flow, busiest first (List.Sort: .NET's order of ties); the id is the
    index. -> [dict(id, at, along, cover)] or None (no lurk on a road: the ground scan, not ported)."""
    import rng
    net = road_network(M, scene)
    if net is None:
        return None
    _nodes, segs = net
    idx = _road_index(segs)

    def g(q):
        return float(ground_at(np.array([q[0]]), np.array([q[1]]))[0])
    sites = []
    for l in land_places(M, scene):
        if l['kind'] != 'lurk':
            continue
        hit = nearest_road(segs, idx, (l['x'], l['y']), 60.0)
        if hit is None:
            continue
        s, pt = hit
        P = s['pts']
        p, back, ahead = P[pt], P[max(pt - 2, 0)], P[min(pt + 2, len(P) - 1)]
        d = (ahead[0] - back[0], ahead[1] - back[1])
        L = math.hypot(*d)
        along = (d[0] / L, d[1] / L) if L * L > 0.01 else (1.0, 0.0)
        left = (-along[1], along[0])
        h0, best = g(p), 0.0
        if l['facing'] is not None:
            w = math.radians(l['facing'])
            to = (math.cos(w), math.sin(w))
        else:
            to = (l['x'] - p[0], l['y'] - p[1])
        cover = left if to[0] * left[0] + to[1] * left[1] >= 0 else (-left[0], -left[1])
        for side in (left, (-left[0], -left[1])):
            rise = 0.0
            for r in (20.0, 30.0, 40.0):
                rise = max(rise, g((p[0] + side[0] * r, p[1] + side[1] * r)) - h0)
            if rise > best:
                best = rise
                if rise >= 1.0 and l['facing'] is None:
                    cover = side
        sites.append(dict(at=p, along=along, cover=cover, score=0.0 if l['flow'] != l['flow'] else l['flow'], lurk=l['id']))
    if not sites:
        return None
    rng.list_sort(sites, lambda a, b: (b['score'] > a['score']) - (b['score'] < a['score']))
    for i, s in enumerate(sites):
        s['id'] = i
    return sites


def ambushes(M, scene, S, ground_at):
    """Ambushes.Dress for every site (dressed within 450 m): Random(id * 7919); 3 or 4 props, a wreck first, crates, a bonfire last,
    4 + 2.5 i + 2 u m toward the cover and (u - 0.5) * 12 m along the road, turned u * 2 pi, at the engine terrain."""
    import rng
    if not on(S, 'ambushes'):
        return [], {'off': 1}
    if not on(S, 'ambush_lurks'):
        return [], {'ground_scan': 'not ported (ambush_lurks=0)'}
    sites = ambush_sites(M, scene, ground_at)
    if sites is None:
        return [], {'no_lurks': 'the ground scan, not ported'}
    out = []
    for s in sites:
        R = rng.Random(s['id'] * 7919)
        n = 3 + R.next(2)
        for i in range(n):
            pf = AMBUSH_PROPS[R.next(2)] if i == 0 else 'fire_stones_bonfire' if i == n - 1 else AMBUSH_PROPS[2 + R.next(2)]
            d = 4.0 + i * 2.5 + R.next_double() * 2.0
            sd = (R.next_double() - 0.5) * 12.0
            x = s['at'][0] + s['cover'][0] * d + s['along'][0] * sd
            y = s['at'][1] + s['cover'][1] * d + s['along'][1] * sd
            yaw = R.next_double() * 2 * math.pi
            z = float(ground_at(np.array([x]), np.array([y]))[0])
            out.append(dict(prefab=pf, M=yaw_frame(x, y, z, yaw), key=f"ambush{s['id']}/{i}", owner=s['lurk'], spawner='Ambushes', note=''))
    return out, dict(sites=len(sites))


# ---------------------------------------------------------------------------------------------------------------- WorkLife

def work_labours(src=None):
    """WorkCalendar.Spots (prefab -> labour), read from the C# source itself so the port never falls behind it."""
    import re
    p = src or os.path.join(REPO, 'CalradiaWorldEngine', 'src', 'Gameplay', 'Alive', 'WorkCalendar.cs')
    s = open(p, encoding='utf-8-sig').read()
    i = s.index('Spots = new Dictionary<string, Labour>')
    body = s[i:s.index('};', i)]
    return {m.group(1): m.group(2) for m in re.finditer(r'\["([^"]+)"\]\s*=\s*Labour\.(\w+)', body)}


SEASONS = ('Spring', 'Summer', 'Autumn', 'Winter')       # CampaignTime.Seasons
WORK_PROPS = {'bd_cloth_hanging_a': 'Laundry', 'bd_plough_a': 'Digging', 'bd_hay_cart_b': 'Harvest'}


def work_share(labour, season, day, h):
    """WorkCalendar.Share(l, s, day, h), line for line: the share of a labour's spots at work at hour h on day (0-based) of the
    season. h is a float32 in the C#; the bounds are whole or half hours, so a double gives the same answers."""
    s = SEASONS.index(season) if isinstance(season, str) else int(season)
    spring, summer, autumn, winter = s == 0, s == 1, s == 2, s == 3
    late_summer, early_autumn = summer and day >= 10, autumn and day < 10

    def In(a, b):
        return a <= h < b
    if labour == 'Digging':
        return (1.0 if spring or autumn else 0.33 if summer else 0.0) if In(6, 18) else 0.0
    if labour == 'Harvest':
        return (1.0 if late_summer or early_autumn else 0.0) if In(6, 19) else 0.0
    if labour == 'Hedging':
        return (1.0 if autumn or winter else 0.0) if In(8, 16) else 0.0
    if labour == 'Wood':
        return (1.0 if autumn or winter else 0.5) if In(7, 17) else 0.0
    if labour == 'Fishing':
        if winter:
            return 0.0
        return 1.0 if In(5, 8) or In(17, 20) else 0.4 if In(8, 17) else 0.0
    if labour == 'Nets':
        return (1.0 if winter else 0.3) if In(8, 16) else 0.0
    if labour == 'Laundry':
        return ((0.3 if day < 14 else 0.0) if winter else 1.0) if In(8, 14) else 0.0
    if labour == 'Cleaning':
        return 0.8 if In(8, 16) else 0.0
    if labour == 'Smith':
        return 1.0 if In(7, 19) else 0.0
    if labour == 'Craft':
        return 0.8 if In(8, 18) else 0.0
    if labour == 'Grooming':
        return 1.0 if In(7, 10) or In(16, 19) else 0.0
    if labour == 'Site':
        return (0.6 if winter else 1.0) if In(7, 17) else 0.0
    if labour == 'Rest':
        return 0.7 if In(12, 13.5) or In(18, 21) else 0.0
    return 0.0


_LABOURS = {}


def work_at(prefab, key, clock, labours=None):
    if key.startswith('site'):
        return site_at(prefab, key, clock, labours)
    """A WorkLife instance at a clock (season, day 0-based, hour): 'idle' when the calendar puts nobody at its spot then (share 0,
    or a plough out of spring and autumn: PlaceProp), else 'drawn?' (WorkLife.Plan draws a spot by WorkCalendar.Drawn on the
    campaign day, times the settlement's thrift (hearth or prosperity), unless weather, a holy day or a siege stops it, the
    nearest per settlement first; PlaceProp only where nobody sees it: campaign state, never certain offline)."""
    season, day, h = clock
    if key.endswith('/prop'):
        labour = WORK_PROPS.get(prefab)
        if labour == 'Digging' and season in ('Summer', 'Winter', 1, 3):
            return 'idle'
    else:
        if labours is None:
            if not _LABOURS:
                _LABOURS.update(work_labours())
            labours = _LABOURS
        labour = labours.get(prefab)
    if labour is None:
        return 'drawn?'
    return 'idle' if work_share(labour, season, day, h) <= 0.0 else 'drawn?'


def work_life(M, scene, S, ground_at):
    """WorkLife.Instantiate and PlaceProp for every settlement work spot that the calendar ever draws (the union of hours and seasons:
    a native_spots row whose set is its own name and a WorkCalendar labour). The spot's prefab at the table's point, turned
    atan2(-fx, fy); with work_props, in a village, its labour's prop at the engine terrain: washing 2.4 m right (turned a further
    pi/2), a plough 3 m back and 1 m right (spring and autumn), a hay cart 3.5 m back and 1.5 m right. The field work sites
    (WorkSites.Layout, laid on the streamed ground) are work_sites' (below)."""
    if not on(S, 'alive_work'):
        return [], {'off': 1}
    lab = work_labours()
    kinds = {}
    p = grounds.mpath(M, f'native_settlements_{scene}.tsv')
    for l in (open(p, encoding='utf-8').read().splitlines() if os.path.exists(p) else ()):
        f = l.split(TAB)
        if len(f) > 1:
            kinds[f[0]] = f[1]
    sp = os.path.join(M, f'native_spots_{scene}.tsv')
    out, n = [], 0
    props = on(S, 'work_props')
    for k, l in enumerate(open(sp, encoding='utf-8').read().splitlines() if os.path.exists(sp) else ()):
        f = l.split(TAB)
        if len(f) < 9:
            continue
        try:
            at = (float(f[1]), float(f[2]), float(f[3]))
            fx, fy = float(f[4]), float(f[5])
        except ValueError:
            continue
        if f[7] != f[8] or f[7] not in lab:
            continue
        L = math.hypot(fx, fy)
        face = (fx / L, fy / L) if L * L > 0.01 else (0.0, 1.0)
        yaw = math.atan2(-face[0], face[1])
        out.append(dict(prefab=f[7], M=yaw_frame(at[0], at[1], at[2], yaw), key=f'spot{k}', owner=f[0], spawner='WorkLife', note=lab[f[7]]))
        n += 1
        if not props or kinds.get(f[0]) != 'village':
            continue
        right, back = (face[1], -face[0]), (-face[0], -face[1])
        labour = lab[f[7]]
        if labour == 'Laundry':
            pf, off, turn = 'bd_cloth_hanging_a', (right[0] * 2.4, right[1] * 2.4), math.pi / 2
        elif labour == 'Digging':
            pf, off, turn = 'bd_plough_a', (back[0] * 3 + right[0], back[1] * 3 + right[1]), 0.0
        elif labour == 'Harvest':
            pf, off, turn = 'bd_hay_cart_b', (back[0] * 3.5 + right[0] * 1.5, back[1] * 3.5 + right[1] * 1.5), 0.0
        else:
            continue
        x, y = at[0] + off[0], at[1] + off[1]
        z = float(ground_at(np.array([x]), np.array([y]))[0])
        out.append(dict(prefab=pf, M=yaw_frame(x, y, z, yaw + turn), key=f'spot{k}/prop', owner=f[0], spawner='WorkLife',
                        note=labour + (' (spring and autumn)' if labour == 'Digging' else '')))
    return out, dict(spots=n)


# ---------------------------------------------------------------------------------------------------------------- WorkSites

def _cs(name):
    return open(os.path.join(REPO, 'CalradiaWorldEngine', 'src', 'Gameplay', 'Alive', name), encoding='utf-8-sig').read()


def site_prefabs(src=None, rules_src=None):
    """WorkSites.Prefabs (kind -> spot prefabs), CropPrefabs (crop -> spot prefabs) and RestPrefab, read from the C# source itself
    (as work_labours), FieldRules' crop names resolved from FieldRules.cs."""
    import re
    s = src if src is not None else _cs('WorkSites.cs')
    fr = rules_src if rules_src is not None else _cs('FieldRules.cs')
    consts = {m.group(1): m.group(2) for m in re.finditer(r'(\w+) = "([a-z_]+)"', fr)}

    def block(head):
        i = s.index(head)
        body = s[i:s.index('};', i)]
        out = {}
        for m in re.finditer(r'\[(?:"([^"]+)"|FieldRules\.(\w+))\]\s*=\s*new\[\]\s*\{([^}]*)\}', body):
            out[m.group(1) or consts[m.group(2)]] = re.findall(r'"([^"]+)"', m.group(3))
        return out
    rest = re.search(r'RestPrefab = "([^"]+)"', s).group(1)
    return block('Prefabs = new Dictionary<string, string[]>'), block('CropPrefabs = new Dictionary<string, string[]>'), rest


PLAN_ONLY = ('vine', 'olive', 'flax', 'garden', 'meadow')      # FieldRules.PlanOnly
CROPS = ('winter_corn', 'spring_corn', 'fallow', 'grass') + PLAN_ONLY   # FieldRules.ParseCrop
WORKERS_PER_FURLONG = 6                                       # FieldRules.WorkersPerFurlong
DAYS_PER_SEASON = 21                                          # LandWorkPlan.DaysPerSeason


def site_rows(M, scene, S):
    """WorkSites.Of: the scene's sites in their numbering ({number, kind, at, facing, village, radius, crop, furlong}): a row parsed
    by WorkSiteRows.TryParse, pasture rows skipped, field rows only with field_work (a plan-only crop also with field_work_plan),
    an unknown kind unreadable (not numbered)."""
    prefabs, _crop, _rest = site_prefabs()
    p = os.path.join(M, f'native_worksites_{scene}.tsv')
    out = []
    fw, fwp = on(S, 'field_work'), on(S, 'field_work_plan')
    for line in (open(p, encoding='utf-8').read().split('\n') if os.path.exists(p) else ()):
        line = line.rstrip('\r')
        if not line or line[0] == '#':
            continue
        f = line.split(TAB)
        try:
            x, y, z, deg = float(f[1]), float(f[2]), float(f[3]), float(f[4])
        except (ValueError, IndexError):
            continue
        if len(f) < 6:
            continue
        kind = f[0].strip().lower()
        try:
            r = float(f[6]) if len(f) > 6 and float(f[6]) > 1.0 else 7.0
        except ValueError:
            r = 7.0
        crop = f[7].strip().lower() if len(f) > 7 else ''
        crop = crop if crop in CROPS else ''
        furlong = f[8].strip() if len(f) > 8 else ''
        if kind == 'pasture' or (kind == 'field' and not fw) or (kind == 'field' and crop in PLAN_ONLY and not fwp):
            continue
        if kind not in prefabs or (kind == 'field' and not fw):
            continue
        a = math.radians(deg)
        out.append(dict(number=len(out), kind=kind, at=(x, y, z), facing=(-math.sin(a), math.cos(a)), village=f[5].strip(), radius=r,
                        crop=crop, furlong=furlong))
    return out


def site_layout(site, ground_at, prefabs=None, on_ground=False):
    """WorkSites.Layout without the navmesh: [(prefab, (x, y, z), (fx, fy), index i)]. The kind's prefabs (a plan-only crop's own) on
    a ring round the site (an arc of 140 deg before a quarry's or a mine's face), each facing the site's middle, the rest spot
    radius + 5 m out at 135 deg; the ground the engine terrain + 0.3 (Ambush.Hiding.OnNavmesh's probe at the point itself), a spot
    more than 3 m from the site's height left out, its origin AlivePeople.Ground: 0.05 over the probe (0.35 m over the terrain), or the
    terrain itself with worksite_ground (WorkSiteGround.SpotZ, on_ground). The navmesh's 2-8 m search
    ring (where the point itself has no face) is not ported: such a spot stands elsewhere in the game (compared where held)."""
    P, C, rest_pf = prefabs or site_prefabs()
    kinds = C[site['crop']] if site['kind'] == 'field' and site['crop'] in C else P[site['kind']]
    face = site['kind'] in ('quarry', 'mine')
    fx, fy = site['facing']
    L = math.hypot(fx, fy)
    f = (fx / L, fy / L) if L * L > 0.01 else (0.0, 1.0)
    base = math.atan2(f[1], f[0])
    n = len(kinds)
    out = []
    for i in range(n + 1):
        rest = i == n
        pf = rest_pf if rest else kinds[i]
        ang = base + (i / max(1, n - 1) - 0.5) * 2.44 if face else base + i * math.pi * 2 / n
        r = site['radius'] + 5.0 if rest else site['radius'] * (0.6 + 0.4 * ((i * 7 + 3) % 5) / 4.0)
        if rest:
            ang = base + math.pi * 0.75
        x, y = site['at'][0] + math.cos(ang) * r, site['at'][1] + math.sin(ang) * r
        gz = float(ground_at(np.array([x]), np.array([y]))[0])
        if gz != gz:
            continue
        g = gz + 0.3
        if abs(g - site['at'][2]) > 3.0:
            continue
        h = gz                                                          # AlivePeople.Ground: h > g.z + 3 ? h : g.z + 0.05
        z = h if on_ground or h > g + 3.0 else g + 0.05                # worksite_ground: GetTerrainHeight
        lx, ly = site['at'][0] - x, site['at'][1] - y
        Ll = math.hypot(lx, ly)
        look = (lx / Ll, ly / Ll) if Ll * Ll > 0.01 else f
        out.append((pf, (x, y, z), look, i))
    return out


def site_key(site, i):
    """'site<number>.<kind>.<furlong or ->.<crop or ->/<i>': what site_at needs to judge a spot at a clock without the table."""
    return f"site{site['number']}.{site['kind']}.{site['furlong'] or '-'}.{site['crop'] or '-'}/{i}"


def work_sites(M, scene, S, ground_at):
    """WorkLife's countryside work sites (WorkLife.Sites, WorkSites.Of / Layout; field_work's furlongs too): every site's spots, the
    spot prefab at its point turned atan2(-fx, fy) (WorkLife.Instantiate). Which are staffed is the player's (the nearest
    FurlongsNear furlongs, NearMetres) and the day's (WorkCalendar.Drawn, the land plan): site_at says what a clock rules out, the
    referee compares the rest where the game holds them. field_work_vine_rows' vine furlongs (VineRowSpots) are not ported."""
    if not on(S, 'alive_work'):
        return [], {'off': 1}
    pre = site_prefabs()
    out, n, rows, vine = [], 0, 0, 0
    for site in site_rows(M, scene, S):
        if site['kind'] == 'field' and site['crop'] == 'vine' and on(S, 'field_work_vine_rows'):
            vine += 1
            continue
        rows += 1
        for pf, (x, y, z), look, i in site_layout(site, ground_at, pre, on(S, 'worksite_ground')):
            out.append(dict(prefab=pf, M=yaw_frame(x, y, z, math.atan2(-look[0], look[1])), key=site_key(site, i), owner=site['village'],
                            spawner='WorkLife', note=f"{site['kind']} site {site['number']}" + (f" (furlong {site['furlong']})" if site['furlong'] else '')))
            n += 1
    return out, dict(sites=rows, spots=n, vine_rows_not_ported=vine)


class LandPlan:
    """LandWorkPlan: land_work_<scene>.tsv by furlong; active(furlong, day of year, hour, cap, kind) as LandWorkPlan.Active."""
    def __init__(self, lines):
        self.by, self.rows, self.bad = {}, 0, 0
        col = None
        for raw in lines:
            if not raw:
                continue
            line = raw.rstrip('\r')
            if line[0] == '#':
                if col is None and TAB in line:
                    col = {h.strip(): i for i, h in enumerate(line[1:].strip().split(TAB))}
                continue
            if col is None or 'furlong' not in col or 'op' not in col:
                self.bad += 1
                continue
            f = line.split(TAB)

            def get(name):
                i = col.get(name)
                return f[i].strip() if i is not None and i < len(f) else ''
            try:
                fur, d0, d1, h0, h1, people = get('furlong'), int(get('day_from')), int(get('day_to')), float(get('hour_from')), float(get('hour_to')), int(get('people'))
            except ValueError:
                self.bad += 1
                continue
            if not fur or d1 < d0 or h1 <= h0 or people < 0:
                self.bad += 1
                continue
            self.by.setdefault(fur, []).append(dict(kind=get('kind').lower(), op=get('op'), d0=d0, d1=d1, h0=h0, h1=h1, people=people))
            self.rows += 1

    @staticmethod
    def day_of_year(season, day):
        s = SEASONS.index(season) if isinstance(season, str) else int(season)
        return ((s % 4 + 4) % 4) * DAYS_PER_SEASON + max(0, min(DAYS_PER_SEASON - 1, int(day)))

    def active(self, furlong, day, hour, cap=WORKERS_PER_FURLONG, kind=None):
        """(active, people, op) as LandWorkPlan.Active."""
        people, best = 0, None
        for r in self.by.get(furlong or '', ()):
            if day < r['d0'] or day > r['d1'] or hour < r['h0'] or hour >= r['h1'] or r['people'] <= 0:
                continue
            if kind is not None and r['kind'] != kind:
                continue
            people += r['people']
            if best is None or r['people'] > best['people']:
                best = r
        if best is None:
            return False, 0, ''
        people = min(people, cap)
        return people > 0, people, best['op']


# ---------------------------------------------------------------------------------------------------------------- R-142 land marks

def fnv(s):
    """WoodChopRules.Hash: FNV-1a over the string's UTF-16 code units (ASCII keys here)."""
    h = 2166136261
    for c in s:
        h = ((h ^ ord(c)) * 16777619) & 0xFFFFFFFF
    return h


def mix(h):
    """LandMarksRules.Mix (murmur3's finaliser)."""
    h ^= h >> 16
    h = (h * 0x85ebca6b) & 0xFFFFFFFF
    h ^= h >> 13
    h = (h * 0xc2b2ae35) & 0xFFFFFFFF
    h ^= h >> 16
    return h


def hash01(key):
    """LandMarksRules.Hash01."""
    return mix(fnv(key)) / 4294967295.0


KILN_SLOT, MINE_SLOT = (0.0, -12.0), (14.0, 4.0)                                   # LandMarksRules.KilnSlot, MineSlot
SPOIL_SLOTS = [(-13.0, 3.0), (-14.0, -5.0), (-11.0, 14.0), (-17.0, 0.0), (-16.0, 7.0), (-13.0, -10.0)]   # LandMarksRules.SpoilSlots
SPOIL_PREFABS = ['nord_rock_pile_03', 'nord_rock_pile_06', 'nord_rock_pile_08', 'nord_rock_pile_09', 'nord_rock_pile_05_edge',
                 'nord_rock_pile_07']                                               # LandMarksView.SpoilPrefabs


def site_piece(site, dx, dy, key, ground_at):
    """LandMarksView.Put: (x, y, z, yaw) of a piece at (dx, dy) in the site's frame (+x its facing), on the terrain, turned by
    LandMarksRules.SiteYaw(facing, 'site:<n>' + key)."""
    fx, fy = site['facing']
    L = math.hypot(fx, fy) or 1.0
    fx, fy = fx / L, fy / L
    x, y = site['at'][0] + fx * dx - fy * dy, site['at'][1] + fy * dx + fx * dy
    z = float(ground_at(np.array([x]), np.array([y]))[0])
    yaw = math.atan2(fy, fx) - math.pi / 2 + (hash01(f"site:{site['number']}{key}") - 0.5) * 0.6
    return x, y, z, yaw


def land_marks(M, scene, S, ground_at):
    """LandMarksView (R-142; land_marks with land_marks_kilns / land_marks_mines): PB's charcoal kiln at each charcoal camp, PB's mine
    face at each mine, and the spoil heaps at mines and quarries, all six (the most the days worked ever give: the worst case for the
    ground rules), each at its scale (LandMarksRules.SpoilScale). The face's ore comes from the village's production in the game
    (VillageType): offline it is taken as iron (pb_iron_mine; every PB face has the same footprint). The kiln's and face's state
    (which child shows) is the day's; the pieces stand the same in all of them."""
    if not on(S, 'land_marks') or not (on(S, 'land_marks_kilns') or on(S, 'land_marks_mines')):
        return [], {'off': 1}
    out, kilns, faces, spoil = [], 0, 0, 0
    for site in site_rows(M, scene, S):   # WorkSites.Of's numbering (field rows count with field_work), whatever alive_work says
        k = site['kind']
        own = f"site:{site['number']}"
        if k == 'charcoal' and on(S, 'land_marks_kilns'):
            x, y, z, yaw = site_piece(site, KILN_SLOT[0], KILN_SLOT[1], '#kiln', ground_at)
            out.append(dict(prefab='pb_charcoal_kiln', M=yaw_frame(x, y, z, yaw), key=own + '#kiln', owner=site['village'], spawner='LandMarks', note=f'kiln, site {site["number"]}'))
            kilns += 1
        if k in ('mine', 'quarry') and on(S, 'land_marks_mines'):
            if k == 'mine':
                x, y, z, yaw = site_piece(site, MINE_SLOT[0], MINE_SLOT[1], '#face', ground_at)
                out.append(dict(prefab='pb_iron_mine', M=yaw_frame(x, y, z, yaw), key=own + '#face', owner=site['village'], spawner='LandMarks', note=f'mine face, site {site["number"]}'))
                faces += 1
            for i, (dx, dy) in enumerate(SPOIL_SLOTS):
                x, y, z, yaw = site_piece(site, dx, dy, f'#spoil{i}', ground_at)
                Mf = yaw_frame(x, y, z, yaw)
                s = 0.8 + 0.4 * hash01(f'{own}#spoil{i}')
                Mf[:3, :3] = Mf[:3, :3] * s
                out.append(dict(prefab=SPOIL_PREFABS[i % len(SPOIL_PREFABS)], M=Mf, key=f'{own}#spoil{i}', owner=site['village'], spawner='LandMarks', note=f'spoil {i}, {k} site {site["number"]}'))
                spoil += 1
    return out, dict(kilns=kilns, faces=faces, spoil=spoil)


_SITE_PREFABS = [None]   # site_prefabs(), read once for site_at
LAND_PLAN = [None]       # the referee's world: use_land_plan(M, scene) before judging WorkSites spots at a clock


def use_land_plan(M, scene, S=None):
    """Loads land_work_<scene>.tsv for site_at (field_work_plan on: WorkLife.LandPlan; off or no file: None, the calendar's)."""
    S = settings() if S is None else S
    p = os.path.join(M, f'land_work_{scene}.tsv')
    LAND_PLAN[0] = LandPlan(open(p, encoding='utf-8').read().split('\n')) if (on(S, 'field_work') and on(S, 'field_work_plan') and os.path.exists(p)) else None
    return LAND_PLAN[0]


def site_at(prefab, key, clock, labours=None):
    """A WorkSites spot at a clock: 'idle' when nobody can be at it then -- a furlong the land plan does not work at that day and hour
    (WorkLife.Sites: not a candidate), or a spot whose labour's share is 0 (LabourOf: a plain site's spots bar its rest keep the
    site's working day, Labour.Site; a furlong's keep their own) -- else 'drawn?' (the nearest furlongs to the player, the day's
    draw and the thrift decide)."""
    season, day, h = clock
    head = key.split('/')[0].split('.')
    kind = head[1] if len(head) > 1 else ''
    furlong = head[2] if len(head) > 2 and head[2] != '-' else ''
    crop = head[3] if len(head) > 3 and head[3] != '-' else ''
    if kind == 'field' and LAND_PLAN[0] is not None:
        ok, _n, _op = LAND_PLAN[0].active(furlong, LandPlan.day_of_year(season, day), h, WORKERS_PER_FURLONG, crop if crop in PLAN_ONLY else 'field')
        if not ok:
            return 'idle'
        return 'drawn?'
    if labours is None:
        if not _LABOURS:
            _LABOURS.update(work_labours())
        labours = _LABOURS
    # the spot's own prefab from the key (a spot's children -- a cart's barrel and baskets -- carry their own names): the site's
    # kind's (or crop's) prefabs by the spot's index, the rest spot past them (referee run 3 footpath: the cart's 8 pieces were idle)
    if _SITE_PREFABS[0] is None:
        _SITE_PREFABS[0] = site_prefabs()
    P_, C_, rest_ = _SITE_PREFABS[0]
    try:
        kinds = C_[crop] if kind == 'field' and crop in C_ else P_[kind]
        i = int(key.split('/')[1])
        prefab = rest_ if i == len(kinds) else kinds[i]
    except (KeyError, IndexError, ValueError):
        pass
    labour = labours.get(prefab)
    if labour is None:
        return 'idle'                                  # (WorkCalendar.Of false: LabourOf false, never wanted)
    if kind != 'field' and labour != 'Rest':
        labour = 'Site'
    return 'idle' if work_share(labour, season, day, h) <= 0.0 else 'drawn?'


# ---------------------------------------------------------------------------------------------------------------- the layer

PORTS = {'wilderness': wilderness, 'signposts': signposts, 'tavern_inns': tavern_inns, 'tavern_yards': tavern_yards,
         'land_lookouts': land_lookouts, 'notice_boards': notice_boards, 'ambushes': ambushes,
         'work_life': work_life, 'work_sites': work_sites, 'wayside': lambda M, scene, S, g: _wayside().wayside(M, scene, S, g),
         'shore': lambda M, scene, S, g: _wayside().shore(M, scene, S, g), 'land_marks': land_marks}


def _wayside():
    import wayside
    return wayside


FINE_PORTS = ('work_sites', 'land_marks')   # spot_fine_ground: the ports that stand on the fine ground (FineGround.Spot)


def place_all(M, scene, S, ground_at, only=None, log=print, fine_at=None):
    """fine_at: the fine ground (spot_fine_ground), for FINE_PORTS."""
    out, notes = [], {}
    for name, fn in PORTS.items():
        if only and name not in only:
            continue
        p, n = fn(M, scene, S, fine_at if (fine_at is not None and name in FINE_PORTS) else ground_at)
        out += p
        notes[name] = dict(n, props=len(p))
    if log:
        log(f'spawned: {notes}')
    return out, notes


def resolve(Mod, scene, placements, log=print, overlay=None):
    """The placements through the kit's resolver: -> (inst dicts, marker dicts, ledger). A prefab the game data lacks is the
    ledger's 'unresolved' (C2 counts it), as for a pack's entity."""
    import kit
    w = kit.World(Mod, scene, overlay)
    for p in placements:
        e = ET.Element('game_entity', prefab=p['prefab'])
        if not p.get('keep_root'):          # SetGlobalFrame replaces the root's own frame; keep_root: frame @ its own (BoardCore)
            ET.SubElement(e, 'transform', position='0,0,0', rotation_euler='0,0,0', scale='1,1,1')
        n0, m0 = len(w.inst), len(w.markers)
        w._entity(e, p['M'], 'spawn:' + p['spawner'], p['key'], p['owner'], 'spawned')
        for i in w.inst[n0:]:
            i['note'] = p.get('note', '')
            i['kind'] = 'spawned_part' if p.get('part') else 'spawned'   # a child of another prop (a post's board): hangs by design
        for m in w.markers[m0:]:
            m['note'] = p.get('note', '')
    if log:
        log(f'spawned: {len(placements)} props -> {len(w.inst)} instances, {len(w.markers)} markers; ledger {w.ledger.totals()}')
    return w.inst, w.markers, w.ledger


SLOPE_MAX_STEP = 0.25     # WorkSiteGround.SlopeMaxStep


def settle_work(placements, inst, markers, ground_at, S):
    """worksite_slope (with worksite_ground; WorkLife.SettleOnSlope): a work spot's children with no standing point (the barrel,
    the baskets; a child holding one of the spot's markers is left) each move by the ground's rise between the spot's origin
    and the child's (WorkSiteGround.SettleChildren); a spot where any move is over 0.25 m is refused, its instances and markers
    dropped. -> (inst, markers, {'settled': props moved, 'steep': spots refused})."""
    if not (on(S, 'worksite_slope') and on(S, 'worksite_ground')):
        return inst, markers, {}
    roots = {p['key']: p for p in placements if p.get('spawner') == 'WorkLife' and p['key'].startswith('site')}
    if not roots:
        return inst, markers, {'settled': 0, 'steep': 0}

    def split(key):
        """(the spot's key, its child's segment) for a key under a work spot, else (None, None)."""
        k = key
        while '/' in k:
            k = k.rpartition('/')[0]
            if k in roots:
                return k, key[len(k) + 1:].split('/')[0]
        return None, None
    by = {}
    for n, i in enumerate(inst):
        pk, j = split(i['key'])
        if pk is not None:
            by.setdefault(pk, {}).setdefault(j, []).append(n)
    held = set()
    for m in markers:
        pk, j = split(m.get('key', ''))
        if pk is not None:
            held.add((pk, j))
    drop, settled, steep = set(), 0, 0
    for pk, kids in by.items():
        R = np.asarray(roots[pk]['M'], dtype=float)
        root = float(ground_at(np.array([R[0, 3]]), np.array([R[1, 3]]))[0])
        moves = {}
        ok = root == root
        for j, ns in kids.items():
            if (pk, j) in held:
                continue
            own = [n for n in ns if inst[n]['key'] == pk + '/' + j]
            M0 = np.asarray(inst[(own or ns)[0]]['M'], dtype=float)
            d = float(ground_at(np.array([M0[0, 3]]), np.array([M0[1, 3]]))[0]) - root
            if d != d or abs(d) > SLOPE_MAX_STEP + 1e-6:
                ok = False
            moves[j] = d
        if not ok:
            steep += 1
            drop |= {n for ns in kids.values() for n in ns}
            continue
        for j, d in moves.items():
            for n in kids[j]:
                M = np.array(inst[n]['M'], dtype=float)
                M[2, 3] += d
                inst[n] = dict(inst[n], M=M if isinstance(inst[n]['M'], np.ndarray) else M.tolist())
                settled += 1
    gone = {pk for pk in by if any(n in drop for ns in by[pk].values() for n in ns)}
    inst = [i for n, i in enumerate(inst) if n not in drop]
    markers = [m for m in markers if split(m.get('key', ''))[0] not in gone]
    return inst, markers, {'settled': settled, 'steep': steep}


def layer_name(variant=''):
    """spawned[@variant]; with a settings file the tag leads (a layer made with the profile only is never read for a batch's)."""
    variant = ','.join(t for t in (overlay_tag(), variant) if t)
    return 'spawned' + ('@' + variant if variant else '')


def save(d, inst, markers, variant=''):
    base = os.path.join(d, layer_name(variant))
    shapes = sorted({(i['shape'][0], i['shape'][1] or ()) for i in inst})
    sid = {s: k for k, s in enumerate(shapes)}
    n = len(inst)
    np.savez_compressed(base + '.npz', shape=np.array([sid[(i['shape'][0], i['shape'][1] or ())] for i in inst], np.int32),
                        M=np.array([i['M'][:3, :].reshape(12) for i in inst], np.float32).reshape(n, 12))
    with open(base + '.tsv', 'w', encoding='utf-8', newline='') as f:
        f.write('#\tsrc\tkey\towner\tkind\tname\tnote' + NL)
        for k, i in enumerate(inst):
            f.write(f"{k}\t{i['src']}\t{i['key']}\t{i['owner']}\t{i['kind']}\t{i['name']}\t{i.get('note', '')}{NL}")
    json.dump([[m, list(ms)] for m, ms in shapes], open(base + '.json', 'w', encoding='utf-8'))
    with open(base + '_markers.tsv', 'w', encoding='utf-8', newline='') as f:
        f.write('kind\tname\tx\ty\tz\tsrc\tkey\towner' + NL)
        for m in markers:
            f.write(f"{m['kind']}\t{m['name']}\t{m['pos'][0]:.2f}\t{m['pos'][1]:.2f}\t{m['pos'][2]:.2f}\t{m['src']}\t{m['key']}\t{m['owner']}{NL}")


def load(d, variant=''):
    """-> (shape ids, M (n, 3, 4), shapes [(meta, meshes or None)], rows [[#, src, key, owner, kind, name]], markers) or None."""
    base = os.path.join(d, layer_name(variant))
    if not os.path.exists(base + '.npz'):
        return None
    z = np.load(base + '.npz')
    shapes = [(m, tuple(ms) or None) for m, ms in json.load(open(base + '.json', encoding='utf-8'))]
    rows = [l.split(TAB)[:6] for l in open(base + '.tsv', encoding='utf-8').read().splitlines()[1:]]
    mk = [l.split(TAB) for l in open(base + '_markers.tsv', encoding='utf-8').read().splitlines()[1:]]
    return z['shape'], z['M'].reshape(-1, 3, 4), shapes, rows, mk


def fine_terrain(Mod, scene):
    """spot_fine_ground: the fine ground FineGround reads (terrain_fine_<scene>, the coarse heights where a node has none, as
    FineGround.Height falls back to GetTerrainHeight)."""
    import grounds
    return grounds.fine(Mod, scene)


def settle_marks(placements, inst, ground_at, max_step=5.0):
    """LandMarks.SettleRocks (spot_fine_ground, D150): each direct child of a spoil heap (and what it holds) moved by the fine
    ground's rise between the heap's origin and the child (LandMarks.SpoilMaxStep: further off, it stays). -> (inst, rocks moved)."""
    roots = {p['key']: p for p in placements if p.get('spawner') == 'LandMarks' and '#spoil' in p['key']}
    by = {}
    for n, i in enumerate(inst):
        k = i['key']
        rk, _, rest = k.partition('/')
        if rk in roots and rest:
            by.setdefault((rk, rest.split('/')[0]), []).append(n)
    moved = 0
    for (rk, j), ns in by.items():
        R = np.asarray(roots[rk]['M'], dtype=float)
        own = [n for n in ns if inst[n]['key'] == rk + '/' + j]
        M0 = np.asarray(inst[(own or ns)[0]]['M'], dtype=float)
        d = float(ground_at(np.array([M0[0, 3]]), np.array([M0[1, 3]]))[0]) - float(R[2, 3])
        if d != d or abs(d) > max_step:
            continue
        for n in ns:
            M = np.array(inst[n]['M'], dtype=float)
            M[2, 3] += d
            inst[n] = dict(inst[n], M=M if isinstance(inst[n]['M'], np.ndarray) else M.tolist())
        moved += 1
    return inst, moved


def engine_terrain(Mod, scene):
    """The ground every ported spawner stands its props on: Scene.GetTerrainHeight(at, true), which every one of them calls
    (WildernessLife, Signposts, TavernLife.InnGround, LandLookouts, NoticeBoards, Ambushes, WorkLife). In a hybrid world it
    answers from the scene's terrain, the COARSE heights (terrain.bin, two triangles a quad), not the fine ground drawn over
    it: referee run 20261128_191715, the 11 signposts it held stand at coarse - 0.2 m to 0.5-2.4 cm (game lower), against
    fine - 0.2 m off by up to 0.84 m (V7). The props then float or sink against the fine ground the player sees, which S1
    judges as before."""
    import grounds
    return grounds.coarse(Mod, scene)


def build(Mod, scene, overrides=(), variant=None, log=print, overlay=None):
    """Places, resolves and saves the layer of a kitted world; the library gets the props' meshes. -> (inst, markers).
    overlay: a plan's folder (M5): the spawners read the plan's tables and ground, and the layer is the plan's (wi.world_dir with the
    overlay), so a plan pass judges the props game code would make in the planned world (vc11 asset-kit plan 11-29: without it 803
    of the build's findings, the spawned props', were never judged on a plan)."""
    import grounds
    import kit
    import wi
    S = settings(overrides=overrides)
    Mt = overlay or Mod
    G = engine_terrain(Mt, scene)
    Fg = fine_terrain(Mt, scene) if on(S, 'spot_fine_ground') else None
    pl, _notes = place_all(Mt, scene, S, G.at, log=log, fine_at=Fg.at if Fg is not None else None)
    inst, markers, _led = resolve(Mod, scene, pl, log=log, overlay=overlay)
    inst, markers, _sl = settle_work(pl, inst, markers, (Fg or G).at, S)
    if _sl and log:
        log(f'spawned: worksite_slope {_sl}')
    if Fg is not None:
        inst, _sm = settle_marks(pl, inst, Fg.at)
        if log:
            log(f'spawned: spot_fine_ground: spoil rocks {_sm}')
    lib = kit.Library()
    lib.extract(sorted({i['shape'][0] for i in inst}))
    tag = variant if variant is not None else ','.join(overrides)
    save(wi.world_dir(scene, overlay), inst, markers, tag)
    return inst, markers


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('module')
    ap.add_argument('world')
    ap.add_argument('--set', action='append', default=[])
    ap.add_argument('--variant', default=None, help='the tag of the layer (default: the --set overrides joined)')
    a = ap.parse_args()
    inst, markers = build(a.module, a.world, a.set, variant=a.variant)
    by = {}
    for i in inst:
        by[i['src']] = by.get(i['src'], 0) + 1
    print(f'spawned layer{" @" + ",".join(a.set) if a.set else ""}: {len(inst)} instances {by}, {len(markers)} markers')


if __name__ == '__main__':
    main()
