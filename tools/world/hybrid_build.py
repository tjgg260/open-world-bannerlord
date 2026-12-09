r"""The hybrid world (tools/design/HYBRID_WORLD.md; build_native_scene --hybrid all|<ids>|region:<id>:<m>): native settlement
CORES, everything outside them ours.

  prepare()   right after settlements.set_surroundings: for every settlement in scope its own ground (outer_dir / outer,
              which every stage reads -- the bake's inside test, the fine heights, the paint, the flora cells, the siege
              pins) is cut to its CORE edge, never further out than today's:
                town / castle  the walled footprint (radius), the wall, tower and gate pieces, the siege engines' paths and
                               ladder feet (siege_ground.scene_points), and a gate apron, each plus a margin;
                village        the houses' cluster: buildings and people spots within VILLAGE_RADIUS (the farm dressing --
                               fences, vineyards, straw, carts, crops -- is ours to re-make), plus a margin;
                hideout, port  unchanged.
              The plan file's core_edits (the edit layer: remove / move / add / ground / edge) are applied to the
              settlement's entities and height grid, and the plan's digest joins its scene stamp, so every per-settlement
              build-cache product of a hybrid settlement is its own, beside today's.
Positions are not changed (relax() is today's), so a hybrid world compares spot for spot with the live one.

Off (no --hybrid): this module is not imported and nothing changes.

Offline report: prepare() logs per settlement the core edge against today's own ground and the native roots cut, and with
maps_dir set draws one plan map per settlement (PNG, scene frame).
"""
import collections
import hashlib
import json
import math
import os
import re

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
PLANS = os.path.join(HERE, 'hybrid')
N_DIR = 180                 # directions of a core edge (as settlements.set_surroundings' outer_dir)
CORE_MARGIN = 12.0          # m past the furthest piece or siege point that defines the core
WALL_MARGIN = 15.0          # m past a wall, tower or gate piece's pivot (modular wall pieces are ~10-20 m long)
GATE_APRON = 40.0           # m kept along the gate's axis outside it
VILLAGE_MIN = 45.0          # m: a village core at least this
SPREAD = 6.0                # m a direction's need falls off to its neighbours' (props have width)
SMOOTH = 10                 # directions (20 deg) of the circular closing that makes an edge a hull, not a star
WALL_REACH = 150.0          # m past the footprint a fortification piece may hold the core out (an outwork further: an edge edit)
# Fortification pieces (walls, towers, gatehouses, keeps, stairs, palisades). Not the plank walls and ramps of scaffolds
# and camps, invisible path barriers, market and garden walls, village bridges (region one, 2026-11-06: those set 300-400 m
# lobes at castle_V7 and castle_EW4).
WALLISH = re.compile(r'castle_wall|city_wall|town_wall|_wall_[a-z0-9]*_?l\d|wall_tower|_tower_|tower_|gatehouse|siege_gate|'
                     r'castle_gate|_keep|keep_|castle_stairs|bastion|rampart|palisade|battlement|barbican|curtain|'
                     r'module_wall|castle_bridge', re.I)
WALLISH_NOT = re.compile(r'plank|ramp|barrier|bazaar|garden|village_bridge|house|fence|roof', re.I)
FARM_DRESSING = re.compile(r'fence|vineyard|straw|hay|cart|plough|plow|wheat|crop|field|tree|bush|shrub|flora|grass|rock|'
                           r'stone_pile|log_|stump|brushwood|barrel|crate|sack|basket|heap|scarecrow|trough', re.I)
# Never removed or moved by an edit: native's wiring.
PROTECTED = re.compile(r'^sp_|navigation|navmesh|_barrier|passage|spawner|siege|ladder|_gate|gate_|door|editor_', re.I)


# --- scope and plans --------------------------------------------------------------------------------------------------

def in_scope(towns, scope):
    """The settlements of `scope`: 'all', comma-separated ids, or region:<id>:<m> (everything within m of a settlement)."""
    scope = (scope or '').strip()
    if not scope:
        return []
    if scope == 'all':
        return list(towns)
    if scope.startswith('region:'):
        _, sid, r = scope.split(':')
        c = next((t for t in towns if t.id == sid), None)
        if c is None:
            raise SystemExit(f'--hybrid {scope}: no settlement {sid} in this world')
        r = float(r)
        return [t for t in towns if math.hypot(t.world[0] - c.world[0], t.world[1] - c.world[1]) <= r]
    ids = {s.strip() for s in scope.split(',') if s.strip()}
    return [t for t in towns if t.id in ids]


def load_plan(sid):
    """The settlement's plan (tools/world/hybrid/<id>.json), {} when it has none; its digest under 'digest'."""
    p = os.path.join(PLANS, sid + '.json')
    if not os.path.exists(p):
        return {'digest': 'none'}
    raw = open(p, 'rb').read()
    plan = json.loads(raw.decode('utf-8'))
    plan['digest'] = hashlib.sha1(raw).hexdigest()[:16]
    return plan


# --- the core edge ----------------------------------------------------------------------------------------------------

def _label(e):
    return ' '.join(filter(None, (e.get('prefab'), e.get('name'), e.get('meshes'))))


def _roots(st):
    return [e for e in st.entities if e.get('parent_is_root') == '1']


def _need(st, pts, margin):
    """Per direction (N_DIR, scene frame round st.center): the reach of the farthest point there, plus margin; 0 where none."""
    need = np.zeros(N_DIR)
    if len(pts) == 0:
        return need
    pts = np.asarray(pts, np.float64).reshape(-1, 2)
    rr = np.hypot(pts[:, 0] - st.center[0], pts[:, 1] - st.center[1])
    pa = np.mod(np.arctan2(pts[:, 1] - st.center[1], pts[:, 0] - st.center[0]), 2 * np.pi)
    kk = np.minimum((pa / (2 * np.pi) * N_DIR).astype(int), N_DIR - 1)
    np.maximum.at(need, kk, rr + margin)
    for s_ in (-2, -1, 1, 2):
        need = np.maximum(need, np.roll(need, s_) - SPREAD * abs(s_))
    return need


def _today(st):
    od = getattr(st, 'outer_dir', None)
    return np.asarray(od, np.float64) if od is not None else np.full(N_DIR, float(getattr(st, 'outer', st.radius)))


_AUX = {}   # settlement id -> the wall, siege and gate-apron points core_edge found (the moat plan reads them)


def core_edge(st, scene_obj_dirs=(), log=print):
    """(edge per direction, what set it) for a town, castle or village; None for kinds kept whole."""
    import settlements as stl
    today = _today(st)
    roots = _roots(st)
    if st.kind in ('town', 'castle'):
        base = np.full(N_DIR, float(st.radius))
        walls = [(float(e['ox']), float(e['oy'])) for e in roots
                 if WALLISH.search(_label(e)) and not WALLISH_NOT.search(_label(e)) and not stl.FAR_BACKDROP.search(_label(e))
                 and math.hypot(float(e['ox']) - st.center[0], float(e['oy']) - st.center[1]) <= float(st.radius) + WALL_REACH]
        siege = []
        try:
            import siege_ground
            paths, feet = siege_ground.scene_points(st, scene_obj_dirs)
            siege = [(p[0], p[1]) for path in paths for p in path] + [(f[0], f[1]) for f in feet]
        except Exception as ex:   # a scene without siege data, or its xscene not found: the walls and the footprint decide
            log(f'hybrid {st.id}: no siege points ({type(ex).__name__}: {ex})')
        apron = []
        if st.scene_gate is not None:
            g = np.asarray(st.scene_gate, np.float64)
            u = g - st.center
            u = u / (np.linalg.norm(u) or 1.0)
            apron = [tuple(g + u * k) for k in np.arange(0.0, GATE_APRON + 0.1, 5.0)]
        parts = dict(footprint=base, walls=_need(st, walls, WALL_MARGIN), siege=_need(st, siege, CORE_MARGIN),
                     gate=_need(st, apron, 0.0))
        rocks = []
        if WALL_ROCKS[0] > 0 and walls:
            # L2c (Talivel's tower foot, 2026-11-10): a fortification set on rock keeps the rock its foot stands on -- the native
            # rocks and cliffs within WALL_ROCKS m of a wall, tower or gate piece. Cut away, the foot (made for its rock, or for
            # water at a coastal castle) floats over our ground.
            wp = np.asarray(walls, np.float64)
            for e in roots:
                lab = _label(e)
                # Not stl.BORDER_DRESSING: it names rock|cliff|crag|boulder too, so it dropped every rock (census 2,
                # 2026-11-12: no core anywhere took a 'rocks' part; Talivel has 69 rock_cliff roots within 25 m of its walls).
                if not ROCKISH.search(lab) or ROCKISH_NOT.search(lab) or stl.FAR_BACKDROP.search(lab):
                    continue
                x, y = float(e['ox']), float(e['oy'])
                if math.hypot(x - st.center[0], y - st.center[1]) > float(st.radius) + WALL_REACH:
                    continue
                if float(np.hypot(wp[:, 0] - x, wp[:, 1] - y).min()) <= WALL_ROCKS[0]:
                    rocks.append((x, y))
            parts['rocks'] = _need(st, rocks, CORE_MARGIN)
        _AUX[st.id] = dict(walls=walls, siege=siege, apron=apron, rocks=rocks)
    elif st.kind == 'village':
        built = [(float(e['ox']), float(e['oy'])) for e in roots
                 if (e.get('prefab') or e.get('meshes')) and not (e.get('prefab') or '').startswith(('sp_', 'editor_'))
                 and not stl.FAR_BACKDROP.search(_label(e)) and not stl.BORDER_DRESSING.search(_label(e))
                 and not FARM_DRESSING.search(_label(e))
                 and math.hypot(float(e['ox']) - st.center[0], float(e['oy']) - st.center[1]) <= stl.VILLAGE_RADIUS]
        people = [tuple(p) for p in np.asarray(st.people).reshape(-1, 2)
                  if math.hypot(p[0] - st.center[0], p[1] - st.center[1]) <= stl.VILLAGE_RADIUS]
        # Never inside the navmesh footprint (radius): the authored navmesh is cut there, and native props removed inside it
        # would leave its holes standing over empty ground (nav_obstacles, 2026-11-07).
        parts = dict(footprint=np.full(N_DIR, max(VILLAGE_MIN, float(st.radius))), houses=_need(st, built, CORE_MARGIN),
                     people=_need(st, people, CORE_MARGIN))
    else:
        return None, None
    if KEEP_QUAYS[0]:
        # The census (2026-11-11): 58 villages and 3 castles stood their quays, piers, docks or shipyards past the core
        # (aserai_village_l's shipyard_a / _b at 142-349 m): cut, a fishing village loses its waterfront. With the switch they
        # stay in the core, with the native ground under them -- every one on the settlement's own ground today.
        quays = []
        for e in roots:
            lab = _label(e)
            if not QUAYISH.search(lab) or stl.FAR_BACKDROP.search(lab):
                continue
            x, y = float(e['ox']), float(e['oy'])
            a = math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)
            k = min(int(a / (2 * math.pi) * N_DIR), N_DIR - 1)
            if math.hypot(x - st.center[0], y - st.center[1]) <= today[k]:
                quays.append((x, y))
        if quays:
            parts['quays'] = _need(st, quays, CORE_MARGIN)
    stack = np.stack(list(parts.values()))
    edge = stack.max(0)
    which = np.array(list(parts))[stack.argmax(0)]
    edge = np.minimum(_hull(edge), today)
    return edge, which


def _hull(edge, w=SMOOTH):
    """A circular closing (max over +-w directions, then min) fills the gaps between the spokes that single houses or
    pieces set, then a +-3 mean: a hull round the core, never inside what any direction needed."""
    sh = range(-w, w + 1)
    closed = np.min(np.stack([np.roll(np.max(np.stack([np.roll(edge, s) for s in sh]), 0), s) for s in sh]), 0)
    closed = np.maximum(closed, edge)
    return np.maximum(np.mean(np.stack([np.roll(closed, s) for s in range(-3, 4)]), 0), edge)


def roots_cut(st, edge):
    """How many of the settlement's native roots stood on its own ground today and lie past the core edge (the budget
    the outskirts may spend, HYBRID_WORLD.md section 3)."""
    import settlements as stl
    today = _today(st)
    n = 0
    for e in _roots(st):
        if (e.get('prefab') or '').startswith(('sp_', 'editor_')) or stl.FAR_BACKDROP.search(_label(e)):
            continue
        x, y = float(e['ox']), float(e['oy'])
        a = math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)
        k = min(int(a / (2 * math.pi) * N_DIR), N_DIR - 1)
        r = math.hypot(x - st.center[0], y - st.center[1])
        if edge[k] < r <= today[k]:
            n += 1
    return n


# --- the edit layer ---------------------------------------------------------------------------------------------------

class EditError(SystemExit):
    pass


def _matches(st, ed):
    rx = re.compile(ed['match'], re.I)
    x, y = ed['at'][:2]
    r = float(ed.get('r', 2.0))
    return [e for e in _roots(st) if rx.search(_label(e)) and math.hypot(float(e['ox']) - x, float(e['oy']) - y) <= r]


def apply_edits(st, edits, log=print):
    """The plan's core_edits on the settlement (scene frame). An edit that matches nothing, more pieces than its `count`
    (default 1), or one of native's wiring pieces stops the build, naming the edit."""
    n = dict(remove=0, move=0, add=0, ground=0, edge=0)
    for i, ed in enumerate(edits or ()):
        op = ed.get('op')
        tag = f'hybrid {st.id}: core_edits[{i}] ({op})'
        if op in ('remove', 'move'):
            hit = _matches(st, ed)
            want = int(ed.get('count', 1))
            if not hit or len(hit) > want:
                raise EditError(f'{tag}: matched {len(hit)} pieces, expected {want}')
            for e in hit:
                if PROTECTED.search(_label(e)):
                    raise EditError(f'{tag}: {_label(e)!r} is native wiring and stays as it is')
            if op == 'remove':
                gone = {id(e) for e in hit}
                st.entities = [e for e in st.entities if id(e) not in gone]
            else:
                for e in hit:
                    to = ed['to']
                    e['ox'], e['oy'] = str(to[0]), str(to[1])
                    if len(to) > 2:
                        e['oz'] = str(to[2])
                    if 'yaw' in ed:
                        a = math.radians(float(ed['yaw']))
                        e['fx'], e['fy'], e['fz'] = str(-math.sin(a)), str(math.cos(a)), '0'
                        e['sx'], e['sy'], e['sz'] = str(math.cos(a)), str(math.sin(a)), '0'
            n[op] += len(hit)
        elif op == 'add':
            x, y = ed['at'][:2]
            z = ed['at'][2] if len(ed['at']) > 2 else float(st.scene_height(x, y))
            a = math.radians(float(ed.get('yaw', 0.0)))
            s = float(ed.get('scale', 1.0))
            st.entities.append({'prefab': ed['prefab'], 'name': ed['prefab'], 'ox': str(x), 'oy': str(y), 'oz': str(z),
                                'sx': str(s * math.cos(a)), 'sy': str(s * math.sin(a)), 'sz': '0',
                                'fx': str(-s * math.sin(a)), 'fy': str(s * math.cos(a)), 'fz': '0',
                                'ux': '0', 'uy': '0', 'uz': str(s), 'tags': 'cwe_core_edit', 'parent_is_root': '1',
                                'meshes': '', 'body': '', 'variant': 'cs'})
            n['add'] += 1
        elif op == 'ground':
            _ground_edit(st, ed)
            n['ground'] += 1
        elif op == 'edge':
            pass   # applied to the edge by prepare()
        else:
            raise EditError(f'{tag}: unknown op')
    return n


def edit_roots(st, roots):
    """The edit layer on the scene's raw root XML texts, as bake_entities.settlement_group reads them (it bakes from the
    xscene, not from st.entities): remove / move / add, matched as apply_edits matched the harvest. Today's world never
    calls this (st.hybrid is absent)."""
    import xml.etree.ElementTree as ET
    import bake_entities as be
    edits = [ed for ed in (getattr(st, 'hybrid', None) or {}).get('plan', {}).get('core_edits', ())
             if ed.get('op') in ('remove', 'move', 'add')]
    if not edits:
        return roots
    out = list(roots)
    for i, ed in enumerate(edits):
        op = ed['op']
        if op == 'add':
            x, y = ed['at'][:2]
            z = ed['at'][2] if len(ed['at']) > 2 else float(st.scene_height(x, y))
            s = float(ed.get('scale', 1.0))
            out.append(f'<game_entity name="{ed["prefab"]}" prefab="{ed["prefab"]}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                       f'rotation_euler="0.000, 0.000, {math.radians(float(ed.get("yaw", 0.0))):.6f}" '
                       f'scale="{s:.3f}, {s:.3f}, {s:.3f}"/><tags><tag name="cwe_core_edit"/></tags></game_entity>')
            continue
        rx = re.compile(ed['match'], re.I)
        ax, ay = ed['at'][:2]
        r = float(ed.get('r', 2.0))
        hit = []
        for k, text in enumerate(out):
            e = ET.fromstring(text)
            lab = ' '.join(filter(None, (e.get('prefab'), e.get('name'), be._meshes(e))))
            x, y, _, _ = be._pos(e)
            if rx.search(lab) and math.hypot(x - ax, y - ay) <= r:
                hit.append((k, e))
        want = int(ed.get('count', 1))
        if not hit or len(hit) > want:
            raise EditError(f'hybrid {st.id}: core_edits {op} {ed["match"]!r} at {ed["at"]}: matched {len(hit)} roots in the '
                            f'scene, expected {want}')
        if op == 'remove':
            gone = {k for k, _ in hit}
            out = [t for k, t in enumerate(out) if k not in gone]
            continue
        for k, e in hit:
            tr = e.find('transform')
            if tr is None:
                tr = ET.SubElement(e, 'transform')
            to = ed['to']
            z = to[2] if len(to) > 2 else float(tr.get('position', '0,0,0').split(',')[2])
            tr.set('position', f'{to[0]:.3f}, {to[1]:.3f}, {z:.3f}')
            if 'yaw' in ed:
                rot = [float(v) for v in tr.get('rotation_euler', '0,0,0').split(',')]
                tr.set('rotation_euler', f'{rot[0]:.6f}, {rot[1]:.6f}, {math.radians(float(ed["yaw"])):.6f}')
            out[k] = ET.tostring(e, encoding='unicode')
    return out


def _ground_edit(st, ed):
    """A polygon of the settlement's own height grid set to `level` (or moved by `dz`), eased back over `ease` m."""
    import city_blocks as cb
    import city_place as cpl
    poly = np.asarray(ed['poly'], np.float64)
    ease = float(ed.get('ease', 6.0))
    yy, xx = np.mgrid[0:st.ny, 0:st.nx] * st.spacing
    lo, hi = poly.min(0) - ease, poly.max(0) + ease
    box = (xx >= lo[0]) & (xx <= hi[0]) & (yy >= lo[1]) & (yy <= hi[1])
    px, py = xx[box], yy[box]
    inside = cb.point_in_poly(px, py, poly)
    d = np.where(inside, 0.0, cpl.poly_dist(np.stack([px, py], -1), np.vstack([poly, poly[:1]])))
    w = np.clip(1.0 - d / max(ease, 1e-3), 0.0, 1.0)
    w = w * w * (3 - 2 * w)
    h = st.h[box]
    target = np.full_like(h, float(ed['level'])) if 'level' in ed else h + float(ed.get('dz', 0.0))
    st.h = st.h.copy()
    st.h[box] = h + (target - h) * w


def _edge_edits(st, edge, edits):
    for ed in edits or ():
        if ed.get('op') != 'edge':
            continue
        a = math.radians(float(ed['dir'])) % (2 * math.pi)
        k = min(int(a / (2 * math.pi) * N_DIR), N_DIR - 1)
        half = int(ed.get('width_deg', 10) / 360.0 * N_DIR / 2)
        for j in range(k - half, k + half + 1):
            edge[j % N_DIR] = float(ed['reach'])
    return edge


# --- the stage --------------------------------------------------------------------------------------------------------

def prepare(towns, scope, scene_obj_dirs=(), maps_dir='', log=print):
    """Cuts every settlement in scope to its core and applies its edits; {id: report row}. Call right after
    settlements.set_surroundings (and before apply_supports: crags past the core are ours to make)."""
    import build_cache
    code = build_cache.digest(build_cache.code_of('hybrid_build.py'))
    SCENE_DIRS[0] = tuple(scene_obj_dirs or ())
    rows = {}
    for st in in_scope(towns, scope):
        plan = load_plan(st.id)
        if plan.get('scene') and plan['scene'] != st.scene:
            log(f'hybrid {st.id}: plan drawn for scene {plan["scene"]}, the settlement uses {st.scene}: plan ignored')
            plan = {'digest': 'none'}
        edits = plan.get('core_edits', [])
        today = _today(st).copy()
        roots0 = len(_roots(st))
        n_ed = apply_edits(st, edits, log=log)
        edge, which = core_edge(st, scene_obj_dirs, log=log)
        if edge is None:
            rows[st.id] = dict(kind=st.kind, kept='whole')
            continue
        edge = _edge_edits(st, edge, edits)
        cut = roots_cut(st, edge)
        st.hybrid = dict(today=today, edge=edge, which=which, plan=plan, roots_cut=cut)
        if MOATS[0] and st.kind in ('town', 'castle') and st.id in _AUX and plan.get('moat', True):
            moat = moat_plan(st, _AUX[st.id], edge, scene_obj_dirs)
            if moat:
                carve_moat(st, moat)
                st.hybrid['moat'] = moat
                log(f'hybrid {st.id}: moat in {len(moat)} runs, {sum(float(np.hypot(*np.diff(m["pts"], axis=0).T).sum()) for m in moat):.0f} m')
        st.outer_dir = edge
        st.outer = float(edge.max())
        if LEVEL_CORE[0]:
            # --hybrid-level-core: apply_terrain matches a settlement's level (dz) to the world in a 40 m band past
            # outer_at_scene(level=True), i.e. outer_dir_level -- which set_surroundings has kept since --cliff-backing
            # (2026-11-08) as today's own ground, before the backing. Untouched here, a cut settlement was levelled 40 m past
            # ground it no longer has. Levelled at its core edge instead: the seam with our ground, as prepare did before
            # 11-08 (S5's note, 2026-11-12). Never past the pre-backing reach. cliff_backed stays: --cliff-blend-dry 2 still
            # keeps the ring of a backed settlement off the world's water (mode 1 holds nothing here: the core is no backing).
            lv = getattr(st, 'outer_dir_level', None)
            lv = edge if lv is None else np.asarray(lv, np.float64)
            st.outer_dir_level = np.minimum(lv, edge) if lv.shape == edge.shape else edge.copy()
            # The level census and guard (the coordinator 2026-11-12: castle_village_V7_1's level moved 2.7 -> 46.0 m in the
            # lc0 / lc1 twin): apply_terrain also levels at today's reach, logs both and the bands' spread, and with
            # --hybrid-level-core-guard keeps today's level where the move and the core band's spread pass their bounds.
            st.level_today = lv.copy() if lv.shape == edge.shape else None
            st.level_guard_cfg = LEVEL_GUARD[0]
        if COAST_TODAY[0]:
            # --hybrid-coast-today: apply_terrain decides 'its water on the sea' over today's own ground, not the core -- the
            # cut took a coastal village's harbour water and boats, and levelled to the land it drowned (build hyw 2026-11-12:
            # 35 settlements lost the sea level, castle_village_V3_1 98 % of its ground under the world's sea, kept quays
            # 13-52 m off it). The core itself is unchanged; only the level of a settlement coastal today follows today's.
            st.coast_today = today.copy()
        if FLORA_STANDOFF[0] > 0:
            # --hybrid-flora-standoff M (look-qa D008, 2026-11-13): the battle tiles' grass, bushes and ground cover come to M m of
            # this core's edge instead of tile_flora's 30 m stand-off (trees keep 30 m). Cut to its core, a settlement's own
            # flora stops at the core edge, so the 30 m ring past it had neither: Sargot's bare 20-30 m lawn.
            st.flora_standoff = float(FLORA_STANDOFF[0])
        if VILLAGE_TREES[1] > 0 and st.kind == 'village':
            # --hybrid-village-trees (L2e): the tree band past this core's edge (tile_flora.plan, native_ground's painter)
            st.tree_band = (float(VILLAGE_TREES[0]), float(VILLAGE_TREES[1]))
        st.scene_stamp = list(st.scene_stamp) + [('hybrid', plan['digest'], code, MOATS[0])] + \
            ([('wall_rocks', WALL_ROCKS[0])] if WALL_ROCKS[0] > 0 else []) + \
            ([('keep_quays', 1)] if KEEP_QUAYS[0] else []) + \
            ([('level_core', 1)] if LEVEL_CORE[0] else []) + \
            ([('level_guard',) + tuple(LEVEL_GUARD[0])] if LEVEL_CORE[0] and LEVEL_GUARD[0] else []) + \
            ([('coast_today', 1)] if COAST_TODAY[0] else [])   # off: the stamp as before
        area0 = float(np.mean(today ** 2)) * math.pi / 1e4
        area1 = float(np.mean(edge ** 2)) * math.pi / 1e4
        what = {str(k): int((which == k).sum()) for k in sorted(set(which))}
        rows[st.id] = dict(kind=st.kind, scene=st.scene, today_ha=area0, core_ha=area1, edge_min=float(edge.min()),
                           edge_max=float(edge.max()), roots=roots0, roots_cut=cut, edits=n_ed, set_by=what)
        log(f'hybrid {st.id} ({st.kind}, {st.scene}): own ground {area0:.1f} ha -> core {area1:.1f} ha '
            f'(edge {edge.min():.0f}-{edge.max():.0f} m, today up to {today.max():.0f}); {cut} of {roots0} native roots cut; '
            f'edge set by {what}' + (f'; edits {n_ed}' if any(n_ed.values()) else ''))
        if maps_dir:
            try:
                plan_map(st, os.path.join(maps_dir, f'hybrid_{st.id}.png'))
            except Exception as ex:
                log(f'hybrid {st.id}: no map ({type(ex).__name__}: {ex})')
    if rows:
        cut = sum(r.get('roots_cut', 0) for r in rows.values())
        log(f'hybrid: {len(rows)} settlements in scope {scope!r}; {cut} native roots past their cores')
        if maps_dir:
            try:
                census(towns, rows, os.path.join(maps_dir, 'hybrid_census.tsv'), log=log)
            except Exception as ex:
                log(f'hybrid: no census ({type(ex).__name__}: {ex})')
    return rows


def tree_band_paint(towns):
    """--hybrid-village-trees: {settlement id: band} for native_ground.HYBRID_TREE_BAND (the painter's workers get it pickled):
    world centre, the world -> scene turn, the core edge per scene direction, CLEAR and BAND, and the reach to test against."""
    out = {}
    for t in towns:
        tb = getattr(t, 'tree_band', None)
        if not tb or getattr(t, 'hybrid', None) is None:
            continue
        edge = [float(v) for v in np.asarray(t.outer_dir, np.float64)]
        out[t.id] = dict(world=(float(t.world[0]), float(t.world[1])), Rinv=np.asarray(t.Rinv, np.float64).tolist(), edge=edge,
                         clear=float(tb[0]), band=float(tb[1]), reach=max(edge) + float(tb[1]) + 2.0)
    return out


# --- the whole-map census (HYBRID_MAIN_PLAN step 1, offline: written beside the plan maps) ---------------------------

QUAYISH = re.compile(r'quay|pier|jetty|dock|harbo|wharf|boardwalk|shipyard|slipway|pontoon|mooring', re.I)
CENSUS_FLAGS = dict(
    core_over_today='the core reaches past today\'s own ground somewhere (should never)',
    quay_cut='a quay / pier / dock root falls past the core edge',
    siege_far='siege points reach over 60 m past the walls\' footprint (the core stays large)',
    no_siege='a town or castle with no siege points (walls and footprint decide)',
    edge_at_reach='the edge sits at the wall-reach cap somewhere (an outwork may be cut)',
    village_small='a village core under 2 ha',
    cut_most='over 60 % of the native roots fall past the core',
)


def census(towns, rows, path, log=print):
    """One row per settlement in scope: today's own ground against the core, roots kept and cut, what set the edge, the
    siege points' reach past the footprint, the quay-like roots kept and cut, and the flags (CENSUS_FLAGS) for the odd ones."""
    import settlements as stl
    by = {st.id: st for st in towns}
    out, counts = [], collections.Counter()
    hdr = ['id', 'kind', 'scene', 'today_ha', 'core_ha', 'keep_pct', 'edge_min_m', 'edge_max_m', 'today_max_m', 'roots',
           'roots_cut', 'cut_pct', 'set_by', 'siege_pts', 'siege_reach_m', 'quays', 'quays_cut', 'flags']
    for sid, r in sorted(rows.items()):
        st = by.get(sid)
        if st is None or r.get('kept') == 'whole' or not getattr(st, 'hybrid', None):
            out.append([sid, r.get('kind', ''), getattr(st, 'scene', ''), '', '', '', '', '', '', '', '', '', 'kept whole', '', '', '', '', ''])
            continue
        edge, today = st.hybrid['edge'], st.hybrid['today']
        aux = _AUX.get(sid, {})
        siege = aux.get('siege', [])
        reach = ''
        if siege:
            p = np.asarray(siege, np.float64).reshape(-1, 2)
            reach = float(np.hypot(p[:, 0] - st.center[0], p[:, 1] - st.center[1]).max() - float(st.radius))
        quays = quays_cut = 0
        for e in _roots(st):
            if not QUAYISH.search(_label(e)) or stl.FAR_BACKDROP.search(_label(e)):
                continue
            x, y = float(e['ox']), float(e['oy'])
            a = math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)
            k = min(int(a / (2 * math.pi) * N_DIR), N_DIR - 1)
            rr = math.hypot(x - st.center[0], y - st.center[1])
            if rr > today[k]:
                continue   # never on its own ground today
            quays += 1
            if rr > edge[k]:
                quays_cut += 1
        flags = []
        if float((edge - today).max()) > 0.5:
            flags.append('core_over_today')
        if quays_cut:
            flags.append('quay_cut')
        if st.kind in ('town', 'castle'):
            if reach == '':
                flags.append('no_siege')
            elif reach > 60.0:
                flags.append('siege_far')
            if float(edge.max()) >= float(st.radius) + WALL_REACH + WALL_MARGIN - 0.5:
                flags.append('edge_at_reach')
        if st.kind == 'village' and r['core_ha'] < 2.0:
            flags.append('village_small')
        if r['roots'] and r['roots_cut'] / r['roots'] > 0.6:
            flags.append('cut_most')
        counts.update(flags)
        out.append([sid, st.kind, st.scene, f"{r['today_ha']:.1f}", f"{r['core_ha']:.1f}", f"{100 * r['core_ha'] / max(r['today_ha'], 1e-6):.0f}",
                    f"{r['edge_min']:.0f}", f"{r['edge_max']:.0f}", f'{float(today.max()):.0f}', str(r['roots']), str(r['roots_cut']),
                    f"{100 * r['roots_cut'] / max(r['roots'], 1):.0f}", ','.join(f'{k}:{v}' for k, v in r['set_by'].items()),
                    str(len(siege)), '' if reach == '' else f'{reach:.0f}', str(quays), str(quays_cut), ','.join(flags)])
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\t'.join(hdr) + '\n')
        for row in out:
            f.write('\t'.join(row) + '\n')
    log(f'hybrid census: {len(out)} settlements to {path}; flags ' + (', '.join(f'{k} {v}' for k, v in counts.most_common()) or 'none'))
    return out


# --- the outskirts (first slice: tofts and crofts, crag skirts) -------------------------------------------------------

TOFT = 32.0                 # m: a village's croft ring this far past its core edge (house plots and gardens behind them); two 16 m wattle runs a divider
PLOT = 45.0                 # m of ring between two plot dividers (30 m gave ~650 fence pieces a village)
WATTLE = dict(nord=('fence_old_a4', 3.18))              # woven fences per culture; the rest fence_old_a5
WATTLE_DEFAULT = ('fence_old_a5', 3.08)                 # (pitches measured: countryside.FENCE)
ROAD_GAP = 5.0              # m kept clear of a road's centre line by a fence piece
FENCE_SLOPE = 16.0          # deg: no fence on steeper ground
CRAG_RING = (0.0, 90.0)     # m past a castle's core edge where its crag skirt is dressed
CRAG_SLOPE = 24.0           # deg: steeper ground there gets rock
CRAG_STEP = 9.0             # m between crag samples
CRAG_ROCKS = ['terrain_green_rock_a', 'terrain_green_rock_b', 'rock_new_a', 'terrain_rock_small_a', 'terrain_rock_small_b']
HAY = ['stand_straw_a', 'stand_straw_b', 'bd_straw_c', 'bd_straw_a']


def _hh(*a):
    return int(hashlib.sha1(repr(a).encode()).hexdigest()[:8], 16) / 0xFFFFFFFF


# --- farmsteads: the native hut clusters of the cut rings, kept where the village scene had them -----------------------

SCENE_DIRS = [()]         # prepare() keeps the scene folders here for outskirts_xml
FARM_BUILD = re.compile(r'house|barn|hut|shed|stable|granary|cowshed|pigsty', re.I)
FARM_SKIP = re.compile(r'sound|ambient|flee|common_area|barrier|envmap|flow_|torch|fire|smoke|light|particle|^sp_|editor_|'
                       r'navigation|fence|vineyard|wheat|crop', re.I)   # (the fences and crops are the outskirts' own to make)
FARM_JOIN = 14.0          # m between two buildings of one farmstead
FARM_LINK = 9.0           # m from a farmstead's building that its yard's pieces (barrels, sacks, straw, benches) belong to it
FARM_CLEAR = 10.0         # m kept from a road's centre line, the croft ring's band and the pond


def farmsteads(st):
    """The cut ring's farmsteads of a hybrid village: [dict(x, y, members=[(element, x, y, z_above, rz)])] in its scene frame.
    A farmstead is the cut ring's buildings within FARM_JOIN of each other, with every other piece within FARM_LINK of one of
    them; pieces with scripts and the markers, sounds, lights, fences and crops are left out."""
    import xml.etree.ElementTree as ET
    import bake_entities as be
    import settlements as stl
    hy = getattr(st, 'hybrid', None)
    if not hy or st.kind != 'village':
        return []
    bits, roots = be.scene_roots(st.scene, SCENE_DIRS[0])
    civ = stl.variant_filter(bits, stl.variant_for(st.id, 'civilian')) if bits else (lambda m: True)
    cut = []
    for text in roots:
        e = ET.fromstring(text)
        pf = e.get('prefab') or ''
        if not pf or FARM_SKIP.search(pf) or e.find('scripts') is not None or not civ(be._mask(e, bits)) or be._drop(e):
            continue
        x, y, z, rz = be._pos(e)
        k = min(int((math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)) / (2 * math.pi) * N_DIR), N_DIR - 1)
        r = math.hypot(x - st.center[0], y - st.center[1])
        if hy['edge'][k] < r <= hy['today'][k]:
            cut.append((e, x, y, z - float(st.scene_height(x, y)), rz, bool(FARM_BUILD.search(pf))))
    builds = [c for c in cut if c[5]]
    group = list(range(len(builds)))

    def root(i):
        while group[i] != i:
            group[i] = group[group[i]]
            i = group[i]
        return i
    for i in range(len(builds)):
        for j in range(i + 1, len(builds)):
            if math.hypot(builds[i][1] - builds[j][1], builds[i][2] - builds[j][2]) <= FARM_JOIN:
                group[root(i)] = root(j)
    clusters = collections.defaultdict(list)
    for i, b in enumerate(builds):
        clusters[root(i)].append(b)
    out = []
    for bs in clusters.values():
        mem = list(bs) + [c for c in cut if not c[5] and min(math.hypot(c[1] - b[1], c[2] - b[2]) for b in bs) <= FARM_LINK]
        out.append(dict(x=float(np.mean([b[1] for b in bs])), y=float(np.mean([b[2] for b in bs])),
                        members=[(c[0], c[1], c[2], max(-1.0, min(c[3], 6.0)), c[4]) for c in mem]))
    return out


# --- the outskirts' ground: village ponds ------------------------------------------------------------------------------

POND_RING = (TOFT + 12.0, 120.0)   # m past a village's core edge where its pond may lie (outside the crofts)
POND_R = (6.0, 9.0)                # m: the coarse vertices within this dip (the shore lands ~2-5 m further out, mid-cell)
POND_ONE_VERTEX = True             # one dipped vertex per pond (POND_R unused): see pond_cells
POND_STRIPS = True                 # the water as strips over the under-water ground (pond_strips), not the cells' square
STRIP_W = 0.5                      # m deep, one water plane a row
REED_STEP = 0.8                    # m between reeds along the shore, two staggered rows (the belt hides the grid's straight shore)
POND_DEPTH = 1.2                   # m of water at the middle
POND_SLOPE = 6.0                   # deg: only on gentle ground
POND_RIM = 1.45                    # the water plane is a square: the ground out to R x RIM stays over the water
POND_UNDER = 0.3                   # m the water stands under the lowest ground round it


def _bilinear(H, sp, x, y):
    # (ground_tri.at: bilinear, or with --coarse-engine-tris the engine's two triangles a square)
    import ground_tri
    return ground_tri.at(H, sp, x, y)


def pond_cells(H, sp, x, y, r):
    """(cells, dipped vertices, water level) of a pond at (x, y) radius r on the coarse grid H [i = y / sp, j = x / sp]:
    dipped = the vertices within r (the nearest one at least); cells = the cells (ci, cj: vertices ci..ci+1, cj..cj+1)
    with a dipped corner; the level POND_UNDER under the lowest of the cells' other corners."""
    ni, nj = H.shape
    if POND_ONE_VERTEX:
        # One dipped vertex: the shore is the grid's own contour round it (the game draws the 12.7 m grid; a pond
        # over two vertices read as a trapezoid, hy3 2026-11-08), the roundest a cell-sized pond gets.
        dipped = {(min(max(int(round(y / sp)), 1), ni - 2), min(max(int(round(x / sp)), 1), nj - 2))}
    else:
        i0, i1 = max(1, int(math.floor((y - r) / sp))), min(ni - 2, int(math.ceil((y + r) / sp)))
        j0, j1 = max(1, int(math.floor((x - r) / sp))), min(nj - 2, int(math.ceil((x + r) / sp)))
        dipped = {(i, j) for i in range(i0, i1 + 1) for j in range(j0, j1 + 1) if math.hypot(j * sp - x, i * sp - y) < r}
    if not dipped:
        dipped = {(min(max(int(round(y / sp)), 1), ni - 2), min(max(int(round(x / sp)), 1), nj - 2))}
    cells = {(i + di, j + dj) for i, j in dipped for di in (-1, 0) for dj in (-1, 0)}
    ring = {(ci + a, cj + b) for ci, cj in cells for a in (0, 1) for b in (0, 1)} - dipped
    w = float(min(H[i, j] for i, j in ring)) - POND_UNDER
    return cells, dipped, w


def pond_shore(H, sp, p, a):
    """m from the pond's centre to its shore at bearing a (radians, math angle): the first point outward where the coarse
    ground stands 5 cm over the water."""
    t = np.arange(0.0, p['r'] + 3.0 * sp, 0.25)
    g = _bilinear(H, sp, p['x'] + t * math.cos(a), p['y'] + t * math.sin(a))
    k = np.nonzero(g >= p['w'] + 0.05)[0]
    return float(t[k[0]]) if len(k) else float(t[-1])


def pond_strips(H, sp, p, cells, row=None, step=0.25):
    """The pond's water as strips (cx, cy, sx, sy): rows STRIP_W deep over its cells, each spanning where the coarse ground
    under the row's middle stands under the water. At eye height a water plane shows to its own edges whatever the ground
    above it (hy2-hy4, 2026-11-08; water-plane-grazing-overdraw), so the planes' outline is the shore."""
    row = row or STRIP_W
    x0, x1 = min(c[1] for c in cells) * sp, (max(c[1] for c in cells) + 1) * sp
    y0, y1 = min(c[0] for c in cells) * sp, (max(c[0] for c in cells) + 1) * sp
    xs = np.arange(x0, x1, step) + step / 2
    out = []
    for yc in np.arange(y0, y1, row) + row / 2:
        wet = _bilinear(H, sp, xs, np.full_like(xs, yc)) < p['w'] - 0.02
        k = 0
        while k < len(xs):
            if not wet[k]:
                k += 1
                continue
            e = k
            while e + 1 < len(xs) and wet[e + 1]:
                e += 1
            xa, xb = xs[k] - step / 2, xs[e] + step / 2
            out.append(((xa + xb) / 2, float(yc), xb - xa, row))
            k = e + 1
    return out


def pond_planes(cells, sp):
    """The cells as a few water planes (cx, cy, sx, sy; scene m): runs along each row, merged with the same run below."""
    runs = {}
    for ci in sorted({c[0] for c in cells}):
        js = sorted(cj for c_i, cj in cells if c_i == ci)
        k = 0
        while k < len(js):
            e = k
            while e + 1 < len(js) and js[e + 1] == js[e] + 1:
                e += 1
            runs.setdefault((js[k], js[e]), []).append(ci)
            k = e + 1
    out = []
    for (a, b), rows in runs.items():
        rows = sorted(rows)
        k = 0
        while k < len(rows):
            e = k
            while e + 1 < len(rows) and rows[e + 1] == rows[e] + 1:
                e += 1
            x0, x1, y0, y1 = a * sp, (b + 1) * sp, rows[k] * sp, (rows[e] + 1) * sp
            out.append(((x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0))
            k = e + 1
    return out


def layout(towns, H, sp, cx0, cy0, sea, water_level, P, road_segments=(), log=print):
    """The outskirts' ground, after the last water fill and before the coarse heights become terrain nodes: for every
    hybrid village a pond on its lowest gentle ground POND_RING past the core edge, off roads and every core. The pond's
    coarse vertices dip under the water and its level is marked in water_level (the painter and the flora leave it bare);
    the fine heights carve its bowl (PondWays). Returns the ponds' footpaths (tier-3 painter segments) from the core edge
    to the shore. Each pond is st.hybrid['pond'] = dict(x, y, r, w) in scene coordinates. Off unless PONDS[0]."""
    if not PONDS[0]:
        log('hybrid layout: ponds off (--hybrid-ponds)')
        return []
    roads, camp = (P or {}).get('roads'), (P or {}).get('camp') or {}
    gy_, gx_ = np.gradient(np.asarray(H, np.float64), sp)
    slope = np.degrees(np.arctan(np.hypot(gx_, gy_)))
    ang = np.linspace(0, 2 * np.pi, N_DIR, endpoint=False)
    paths, n = [], 0
    for st in towns:
        hy = getattr(st, 'hybrid', None)
        if not hy or st.kind != 'village':
            continue
        edge = hy['edge']
        best = None
        for k in range(0, N_DIR, 3):
            for off in np.arange(POND_RING[0], POND_RING[1] + 1, 12.0):
                sx_ = st.center[0] + (edge[k] + off) * math.cos(ang[k])
                sy_ = st.center[1] + (edge[k] + off) * math.sin(ang[k])
                wx, wy = st.to_world(np.array([sx_]), np.array([sy_]))
                x, y = float(wx[0]) - cx0, float(wy[0]) - cy0
                i, j = int(round(y / sp)), int(round(x / sp))
                if not (1 <= i < H.shape[0] - 1 and 1 <= j < H.shape[1] - 1) or slope[i, j] > POND_SLOPE:
                    continue
                if H[i, j] < sea + 1.0 or (water_level is not None and np.isfinite(water_level[i - 1:i + 2, j - 1:j + 2]).any()):
                    continue
                if roads is not None and roads.dist(x, y, 40.0) < 25.0:
                    continue
                if any(o is not st and math.hypot(x + cx0 - o.world[0], y + cy0 - o.world[1]) < float(getattr(o, 'outer', o.radius)) + 60.0
                       for o in towns if abs(x + cx0 - o.world[0]) < 1500 and abs(y + cy0 - o.world[1]) < 1500):
                    continue
                # A hollow: the ground here against the mean round it.
                ring = _bilinear(H, sp, x + 40.0 * np.cos(ang[::12]), y + 40.0 * np.sin(ang[::12]))
                score = float(H[i, j] - ring.mean())
                if best is None or score < best[0]:
                    best = (score, x, y, k)
        if best is None:
            continue
        _, x, y, k = best
        r = POND_R[0] + (POND_R[1] - POND_R[0]) * _hh('pond', st.id)
        # The pond in the coarse grid, the ground the game draws (terrain_ring is off live, so the fine heights' bowl and
        # bank never showed: hy2's ponds were flat square sheets over the grass, the user 2026-11-07 "the weird square of
        # water"). The vertices within r dip. The water covers exactly the cells with a dipped corner (cell-aligned planes).
        # Its level stands POND_UNDER under the lowest other corner of those cells, so every outer edge of the planes runs
        # between two vertices over the water and stays under the bank, and the shore is where the terrain meets the water.
        cells, dipped, w = pond_cells(H, sp, x, y, r)
        for i, j in dipped:
            H[i, j] = min(H[i, j], w - POND_DEPTH)
            if water_level is not None:
                water_level[i, j] = max(water_level[i, j], w)
        if len(dipped) == 1:
            # The pond's middle is its vertex; its radius the mean distance to the shore the grid draws.
            (i, j), = dipped
            x, y = j * sp, i * sp
            hy['pond'] = dict(x=x, y=y, r=1.0, w=w)
            r = float(np.mean([pond_shore(H, sp, hy['pond'], a) for a in np.linspace(0, 2 * np.pi, 24, endpoint=False)]))
        hy['pond'] = dict(x=x, y=y, r=r, w=w, cells=sorted(cells))
        hy['pond']['planes'] = pond_strips(H, sp, hy['pond'], cells) if POND_STRIPS else pond_planes(cells, sp)
        # The footpath: from the core edge in the pond's direction to its shore, a little wandering.
        ex = st.center[0] + (edge[k] + 2.0) * math.cos(ang[k]); ey = st.center[1] + (edge[k] + 2.0) * math.sin(ang[k])
        wx, wy = st.to_world(np.array([ex]), np.array([ey]))
        a0 = np.array([float(wx[0]) - cx0, float(wy[0]) - cy0])
        u = np.array([x, y]) - a0
        L = float(np.hypot(*u)) or 1.0
        shore = pond_shore(H, sp, hy['pond'], math.atan2(-u[1], -u[0]))     # the shore on the path's side
        b0 = a0 + u * max(0.0, (L - shore - 1.0) / L)
        m = max(2, int(L / 12.0))
        nrm = np.array([-u[1], u[0]]) / L
        pts = [a0 + (b0 - a0) * t + nrm * (math.sin(t * math.pi) * (_hh('pp', st.id) - 0.5) * 8.0) for t in np.linspace(0.0, 1.0, m + 1)]
        cu = (camp.get(st.id, {}) or {}).get('culture') or ''
        hy['pond_path'] = np.array(pts)
        paths.append(dict(id=f'hy_{st.id}_pond', tier=3, flags=['footpath'], pts=np.array(pts), links=[], culture=cu, surface='road'))
        n += 1
    log(f'hybrid layout: {n} village ponds' + (', '.join(f' {t.id} r {t.hybrid["pond"]["r"]:.1f} m at {t.hybrid["pond"]["w"]:.1f} m'
                                                 for t in towns if getattr(t, 'hybrid', None) and 'pond' in t.hybrid)[:400] if n else ''))
    return paths


# --- moats: a wet ditch along the wall foot, inside the core (--hybrid-moats) ---------------------------------------------

MOATS = [False]       # --hybrid-moats
WALL_ROCKS = [0.0]    # --hybrid-wall-rocks M: native rock / cliff roots within M of a wall, tower or gate piece stay in the core (L2c); 0 = off
ROCKISH = re.compile(r'rock|cliff|crag|boulder', re.I)
# Siege ammunition (throwable_rock_pile, mangonel_rock_pile) and sound / ambient emitters are not ground a foot stands on.
ROCKISH_NOT = re.compile(r'rock_pile|throwable|mangonel|trebuchet|catapult|ammo|ambient|sound', re.I)
VILLAGE_TREES = [0.0, 0.0]   # --hybrid-village-trees CLEAR,BAND (L2e): past a hybrid village's core edge no trees within
FLORA_STANDOFF = [0.0]   # --hybrid-flora-standoff M: non-tree tile flora to M m of a cut core (0: tile_flora's 30 m, as before)
#                              CLEAR m, no conifers within BAND m (broadleaf stays); 0,0 = off
KEEP_QUAYS = [False]  # --hybrid-keep-quays: quay / pier / dock / shipyard roots on a settlement's own ground stay in its core (the census's quay_cut)
LEVEL_CORE = [False]  # --hybrid-level-core: a cut settlement is levelled at its core edge, not today's (see prepare)
COAST_TODAY = [False]  # --hybrid-coast-today: a cut settlement's 'water on the sea' level judged over today's own ground (see prepare)
LEVEL_GUARD = [None]  # --hybrid-level-core-guard MOVE,SPREAD[,any]: (move m, spread m, 'all' | 'any') or None (see apply_terrain)
PONDS = [False]       # --hybrid-ponds (off since 2026-11-08: the square sheet in game; see layout)
MOAT_HALF = 3.0       # m half width of the water
MOAT_DEPTH = 1.3      # m of water at the middle
MOAT_CLEAR = 25.0     # m kept dry round the siege engines' paths, the ladder feet and the gate apron: causeways
MOAT_SLOPE = 6.0      # deg: only where the wall foot is flat
MOAT_VAR = 1.2        # m: one run's bank heights vary at most this (one water level)
MOAT_MIN = 24.0       # m: shorter runs are left dry
MOAT_PROP = 6.0       # m kept from any other built piece's pivot (houses, sheds, stairs at the wall foot)


def _poly_dist(P, pts):
    """Distance from points P (n, 2) to the polyline pts (m, 2)."""
    a, b = pts[:-1], pts[1:]
    ab = b - a
    L2 = np.maximum((ab * ab).sum(1), 1e-9)
    t = np.clip(((P[:, None, 0] - a[None, :, 0]) * ab[None, :, 0] + (P[:, None, 1] - a[None, :, 1]) * ab[None, :, 1]) / L2[None], 0.0, 1.0)
    qx, qy = a[None, :, 0] + t * ab[None, :, 0], a[None, :, 1] + t * ab[None, :, 1]
    return np.hypot(P[:, None, 0] - qx, P[:, None, 1] - qy).min(1)


MOAT_WALL = 6.0       # m kept from a wall, tower or gate piece's pivot (tower bases stand out past the wall line)
MOAT_STEP = 5.0       # m between the moat line's points
MOAT_FOOT = 6.0       # m from the wall's outer face out to the moat's centre line
MOAT_WALL_HALF = 3.0  # m from a wall segment's pivot to its outer face (an estimate: native walls are ~4-6 m thick)
MOAT_GAP = 14.0       # m between two neighbours that still joins them (gates and towers carry no WallSegment: gaps)
# (Tried first and dropped, 2026-11-07: the outermost wall piece per direction from the centre ran the moat through Sargot,
# its arena and keep towers counting as walls; the walled interior's edge is not the outer circuit there either; the
# WallSegments' named ground strips are set on only 6 of Sargot's 34.)


def _wall_foot(st, scene_obj_dirs):
    """The outer wall foot from native's own WallSegments (the siege variant's breachable wall pieces): each segment's pivot
    pushed out square to it (the side away from the centre) by MOAT_WALL_HALF + MOAT_FOOT, at three points along it.
    Returns (points (n, 2), outward normals (n, 2)) ordered round the centre, with a NaN row wherever two neighbours are more
    than MOAT_GAP apart; None if it has none. Region one, 2026-11-07: Sargot's, Charas' and the castles' wall feet are all
    on slopes over MOAT_SLOPE or by siege paths, so the rule leaves them dry (terracing them is a design question)."""
    import xml.etree.ElementTree as ET
    import bake_entities as be
    import settlements as stl
    bits, roots = be.scene_roots(st.scene, scene_obj_dirs)
    siege = stl.variant_filter(bits, stl.variant_for(st.id, 'siege')) if bits else (lambda m: True)
    pts, nrm = [], []
    for text in roots:
        if 'WallSegment' not in text:
            continue
        e = ET.fromstring(text)
        if not siege(be._mask(e, bits)) or not any(sc.get('name') == 'WallSegment' for sc in e.iter('script')):
            continue
        # The segment's own frame: its forward axis is square to the wall; outward is the side away from the centre.
        x, y, _, rz = be._pos(e)
        f_ = np.array([-math.sin(rz), math.cos(rz)])
        s_ = np.array([math.cos(rz), math.sin(rz)])
        if f_ @ (np.array([x, y]) - st.center) < 0:
            f_ = -f_
        for t in (-6.0, 0.0, 6.0):
            pts.append(np.array([x, y]) + f_ * (MOAT_WALL_HALF + MOAT_FOOT) + s_ * t)
            nrm.append(f_)
    if len(pts) < 3:
        return None
    pts, nrm = np.array(pts), np.array(nrm)
    order = np.argsort(np.arctan2(pts[:, 1] - st.center[1], pts[:, 0] - st.center[0]))
    pts, nrm = pts[order], nrm[order]
    # Thin to about MOAT_STEP apart, then break where neighbours are far apart.
    keep = [0]
    for k in range(1, len(pts)):
        if np.hypot(*(pts[k] - pts[keep[-1]])) >= MOAT_STEP * 0.8:
            keep.append(k)
    pts, nrm = pts[keep], nrm[keep]
    P, N = [], []
    for k in range(len(pts)):
        if k and np.hypot(*(pts[k] - pts[k - 1])) > MOAT_GAP:
            P.append((np.nan, np.nan))
            N.append((0.0, 0.0))
        P.append(tuple(pts[k]))
        N.append(tuple(nrm[k]))
    if np.hypot(*(pts[0] - pts[-1])) > MOAT_GAP:
        P.append((np.nan, np.nan))
        N.append((0.0, 0.0))
    return np.array(P), np.array(N)


def moat_plan(st, aux, edge, scene_obj_dirs=()):
    """A walled settlement's moat in its scene frame: [dict(pts (n, 2), w)] -- runs along the outer wall foot (_wall_foot:
    native's own outside ground strips) where the ground is flat, clear of the siege paths, ladder feet, gate apron, wall and
    other built pieces, inside the core; each run one water level (its lowest bank less 0.3 m)."""
    import settlements as stl
    foot = _wall_foot(st, scene_obj_dirs)
    if foot is None:
        return []
    P, NRM = foot
    n = len(P)
    walls = np.asarray(aux.get('walls') or [], np.float64).reshape(-1, 2)
    keep_off = np.asarray(list(aux.get('siege') or []) + list(aux.get('apron') or []), np.float64).reshape(-1, 2)
    built = np.array([(float(e['ox']), float(e['oy'])) for e in _roots(st)
                      if (e.get('prefab') or e.get('meshes')) and not (e.get('prefab') or '').startswith(('sp_', 'editor_'))
                      and not stl.FAR_BACKDROP.search(_label(e)) and not (WALLISH.search(_label(e)) and not WALLISH_NOT.search(_label(e)))
                      and not FARM_DRESSING.search(_label(e))], np.float64).reshape(-1, 2)
    gy, gx = np.gradient(np.asarray(st.h, np.float64), st.spacing)
    slope = np.degrees(np.arctan(np.hypot(gx, gy)))
    W_, H_ = (st.nx - 1) * st.spacing, (st.ny - 1) * st.spacing
    real = ~np.isnan(P[:, 0])
    Pz = np.where(real[:, None], P, 0.0)
    ang_p = np.mod(np.arctan2(Pz[:, 1] - st.center[1], Pz[:, 0] - st.center[0]), 2 * np.pi)
    edge_p = np.interp(ang_p, np.linspace(0, 2 * np.pi, N_DIR + 1), np.append(edge, edge[0]))
    ok = real & (np.hypot(Pz[:, 0] - st.center[0], Pz[:, 1] - st.center[1]) + MOAT_HALF + 2.0 < edge_p)
    for k in np.nonzero(ok)[0]:
        x, y = P[k]
        if not (8 < x < W_ - 8 and 8 < y < H_ - 8):
            ok[k] = False
            continue
        if slope[int(round(y / st.spacing)), int(round(x / st.spacing))] > MOAT_SLOPE:
            ok[k] = False
            continue
        if len(keep_off) and np.hypot(keep_off[:, 0] - x, keep_off[:, 1] - y).min() < MOAT_CLEAR:
            ok[k] = False
            continue
        if len(walls) and np.hypot(walls[:, 0] - x, walls[:, 1] - y).min() < MOAT_WALL:
            ok[k] = False
            continue
        if len(built) and np.hypot(built[:, 0] - x, built[:, 1] - y).min() < MOAT_PROP:
            ok[k] = False
    if ok.all():
        ok[0] = False   # (a ring with no gap: one causeway)
    # Runs of consecutive good points (the loop is closed), each split where its banks vary more than MOAT_VAR.
    start = int(np.argmin(ok)) if not ok.all() else 0
    order = [(start + i) % n for i in range(n)]
    runs, cur = [], []
    for k in order + [order[0]]:
        if ok[k]:
            cur.append(k)
        elif cur:
            runs.append(cur)
            cur = []
    out = []
    for run in runs:
        seg = []
        lo = hi = None
        for k in run:
            nx_, ny_ = NRM[k]
            bank = [float(st.scene_height(P[k, 0] + s * nx_ * (MOAT_HALF + 1.5), P[k, 1] + s * ny_ * (MOAT_HALF + 1.5))) for s in (-1, 1)]
            lo2 = min(bank) if lo is None else min(lo, min(bank))
            hi2 = max(bank) if hi is None else max(hi, max(bank))
            if seg and hi2 - lo2 > MOAT_VAR:
                out.append((seg, lo))
                seg, lo2, hi2 = [], min(bank), max(bank)
            seg.append(k)
            lo, hi = lo2, hi2
        if seg:
            out.append((seg, lo))
    moat = []
    for seg, lo in out:
        pts = P[seg]
        if len(pts) < 2 or float(np.hypot(*np.diff(pts, axis=0).T).sum()) < MOAT_MIN:
            continue
        moat.append(dict(pts=pts, w=float(lo) - 0.3))
    return moat


def carve_moat(st, moat):
    """The moat's channel into the settlement's own height grid (scene frame): inside MOAT_HALF of a run's line the ground
    drops under its water, deepest along the line."""
    h = np.asarray(st.h, np.float64).copy()
    for m in moat:
        lo, hi = m['pts'].min(0) - MOAT_HALF - 1, m['pts'].max(0) + MOAT_HALF + 1
        j0, j1 = max(0, int(lo[0] / st.spacing)), min(st.nx, int(hi[0] / st.spacing) + 2)
        i0, i1 = max(0, int(lo[1] / st.spacing)), min(st.ny, int(hi[1] / st.spacing) + 2)
        X, Y = np.meshgrid(np.arange(j0, j1) * st.spacing, np.arange(i0, i1) * st.spacing)
        d = _poly_dist(np.stack([X.ravel(), Y.ravel()], -1), m['pts']).reshape(X.shape)
        bowl = m['w'] - 0.05 - MOAT_DEPTH * np.clip(1.0 - (d / MOAT_HALF) ** 2, 0.0, 1.0)
        blk = h[i0:i1, j0:j1]
        wet = d < MOAT_HALF
        blk[wet] = np.minimum(blk[wet], bowl[wet])
    st.h = h.astype(np.asarray(st.h).dtype)


def moat_mask(st, P):
    """Which points (scene frame, (n, 2)) lie on the moat's water (+0.4 m): settlement_nav leaves the authored faces there out."""
    P = np.asarray(P, np.float64).reshape(-1, 2)
    out = np.zeros(len(P), bool)
    for m in (getattr(st, 'hybrid', None) or {}).get('moat') or ():
        lo, hi = m['pts'].min(0) - MOAT_HALF - 1, m['pts'].max(0) + MOAT_HALF + 1
        near = (P[:, 0] >= lo[0]) & (P[:, 0] <= hi[0]) & (P[:, 1] >= lo[1]) & (P[:, 1] <= hi[1])
        if near.any():
            idx = np.nonzero(near)[0]
            out[idx[_poly_dist(P[idx], m['pts']) < MOAT_HALF + 0.4]] = True
    return out


def moat_planes(st, cx0, cy0):
    """The moat's water planes in scene coordinates: [(x, y, z, length, width, yaw)], one per two segments of a run."""
    out = []
    for m in (getattr(st, 'hybrid', None) or {}).get('moat') or ():
        pts = m['pts']
        for a in range(0, len(pts) - 1, 2):
            b = min(a + 2, len(pts) - 1)
            p, q = pts[a], pts[b]
            c = (p + q) / 2
            wx, wy = st.to_world(np.array([c[0]]), np.array([c[1]]))
            yaw = math.atan2(q[1] - p[1], q[0] - p[0]) + float(getattr(st, 'theta', 0.0))
            out.append((float(wx[0]) - cx0, float(wy[0]) - cy0, m['w'] + float(st.dz), float(np.hypot(*(q - p))) + 1.0, 2.0 * MOAT_HALF, yaw))
    return out


class PondWays:
    """fine_ways.Ways (or None) with the hybrid ponds laid into the fine heights after it, node by node in
    fine_heights.write. With H and sp (the coarse grid; ponds with 'cells', laid out by layout): over the pond's water
    cells the fine ground is the coarse grid's own (bilinear, no tile relief), so the fine and coarse shores agree and
    the planes' outer edges stay under the bank whichever the game draws; inside r it may drop deeper (the bowl).
    Without (older ponds): the bowl, and a lifted bank out to R x RIM + 1 m."""

    def __init__(self, inner, ponds, H=None, sp=None):
        self.inner, self.ponds, self.H, self.sp = inner, list(ponds), H, sp

    def apply(self, fine, x0, y0, fsp):
        got = self.inner.apply(fine, x0, y0, fsp) if self.inner is not None else (0, 0)
        n = fine.shape[0]
        for p in self.ponds:
            if self.H is not None and p.get('cells'):
                sp = self.sp
                for ci, cj in p['cells']:
                    # (the cell's border samples included: 1e-6 keeps a border that lands on a sample from rounding off)
                    j0, j1 = int(math.ceil((cj * sp - x0) / fsp - 1e-6)), int(math.floor(((cj + 1) * sp - x0) / fsp + 1e-6))
                    i0, i1 = int(math.ceil((ci * sp - y0) / fsp - 1e-6)), int(math.floor(((ci + 1) * sp - y0) / fsp + 1e-6))
                    j0, i0, j1, i1 = max(0, j0), max(0, i0), min(n - 1, j1), min(n - 1, i1)
                    if j1 < j0 or i1 < i0:
                        continue
                    X, Y = np.meshgrid(x0 + np.arange(j0, j1 + 1) * fsp, y0 + np.arange(i0, i1 + 1) * fsp)
                    g = _bilinear(self.H, sp, X, Y)
                    d = np.hypot(X - p['x'], Y - p['y'])
                    bowl = p['w'] - 0.05 - POND_DEPTH * np.clip(1.0 - (d / p['r']) ** 2, 0.0, 1.0)
                    # The bowl only deepens ground already under the water (a cell edge can pass within r between two
                    # vertices over it: there the coarse ground is the bank).
                    fine[i0:i1 + 1, j0:j1 + 1] = np.where((d < p['r']) & (g < p['w']), np.minimum(g, bowl), g)
                continue
            reach = p['r'] * POND_RIM + 1.0
            j0, j1 = int((p['x'] - reach - x0) / fsp) - 1, int((p['x'] + reach - x0) / fsp) + 2
            i0, i1 = int((p['y'] - reach - y0) / fsp) - 1, int((p['y'] + reach - y0) / fsp) + 2
            j0, i0, j1, i1 = max(0, j0), max(0, i0), min(n, j1), min(n, i1)
            if j1 <= j0 or i1 <= i0:
                continue
            X, Y = np.meshgrid(x0 + np.arange(j0, j1) * fsp, y0 + np.arange(i0, i1) * fsp)
            d = np.hypot(X - p['x'], Y - p['y'])
            blk = fine[i0:i1, j0:j1]
            bowl = p['w'] - 0.05 - POND_DEPTH * np.clip(1.0 - (d / p['r']) ** 2, 0.0, 1.0)
            inside = d < p['r']
            blk[inside] = np.minimum(blk[inside], bowl[inside])
            # The bank: out to the square's corners at least 0.15 m over the water (the coarse dip and the relief's hollows sag
            # it), then easing down to the ground at ~19 degrees -- on a downhill side a low dam, as real village ponds have.
            bank = d >= p['r']
            lift = p['w'] + 0.15 - np.clip(d - reach, 0.0, None) * 0.35
            blk[bank] = np.maximum(blk[bank], lift[bank])
        return got


def outskirts_xml(towns, P, ground, H, sp, cx0, cy0, sea, known=None, log=print, collect=None):
    """The hybrid outskirts round every cut settlement, on the final ground, as countryside cells (countryside.CELL m,
    scene coordinates = world less the origin): {(ix, iy): [entity xml]}, counts. P is the countryside plan (its road
    distances and the campaign's cultures); merged into countryside's groups, they stream as its units.
      village  a croft ring TOFT m past the core edge, woven fences, dividers every PLOT m back to the core, gaps at
               roads, a haystack in some crofts;
      castle   rock on the steep ground of its crag skirt (CRAG_RING past the core edge, over CRAG_SLOPE)."""
    import countryside as cs
    groups, counts = {}, {}
    roads, camp = P.get('roads'), P.get('camp') or {}
    ok = (lambda pf: known is None or pf in known)
    gy_, gx_ = np.gradient(np.asarray(H, np.float64), sp)
    slope = np.degrees(np.arctan(np.hypot(gx_, gy_)))

    def sl(x, y):
        i, j = int(round(y / sp)), int(round(x / sp))
        if not (0 <= i < H.shape[0] and 0 <= j < H.shape[1]):
            return 90.0
        return float(slope[i, j])

    def put(prefab, x, y, yaw, tag, scale=1.0, z=None):
        if not ok(prefab):
            counts['unknown prefab ' + prefab] = counts.get('unknown prefab ' + prefab, 0) + 1
            return
        zz = ground(x, y) if z is None else z
        if zz < sea + 0.4:
            counts['wet, left out'] = counts.get('wet, left out', 0) + 1
            return
        groups.setdefault((int(x // cs.CELL), int(y // cs.CELL)), []).append(
            f'<game_entity prefab="{prefab}"><tags><tag name="cwe_hybrid"/></tags><transform position="{x:.3f}, {y:.3f}, {zz:.3f}" '
            f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/></game_entity>')
        counts[tag] = counts.get(tag, 0) + 1
        if collect is not None:
            collect.append((prefab, x, y, yaw, scale, tag))

    gaps = [h['pond_path'] for h in (getattr(t, 'hybrid', None) for t in towns) if h and h.get('pond_path') is not None]

    def on_path(x, y, r=2.5):
        for p in gaps:
            a, b = p[:-1], p[1:]
            ab = b - a
            t = np.clip(((x - a[:, 0]) * ab[:, 0] + (y - a[:, 1]) * ab[:, 1]) / np.maximum((ab * ab).sum(1), 1e-9), 0.0, 1.0)
            if (np.hypot(x - a[:, 0] - t * ab[:, 0], y - a[:, 1] - t * ab[:, 1]) < r).any():
                return True
        return False

    def put_mesh(mesh, x, y, yaw, tag, scale=1.0):
        zz = ground(x, y)
        groups.setdefault((int(x // cs.CELL), int(y // cs.CELL)), []).append(
            f'<game_entity name="cwe_{mesh}" mobility="0"><tags><tag name="cwe_hybrid"/></tags><transform position="{x:.3f}, {y:.3f}, {zz:.3f}" '
            f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/>'
            f'<components><meta_mesh_component name="{mesh}"/></components></game_entity>')
        counts[tag] = counts.get(tag, 0) + 1

    farm_discs = []   # (x, y, r): the kept farmsteads' yards, which the croft fences go round

    def clear(x, y):
        return ((roads is None or roads.dist(x, y, ROAD_GAP + 1.0) > ROAD_GAP) and sl(x, y) <= FENCE_SLOPE and not on_path(x, y)
                and not any(math.hypot(x - fx, y - fy) < fr for fx, fy, fr in farm_discs))

    def other_core(st, x, y):
        wx, wy = x + cx0, y + cy0
        for o in towns:
            if o is st or math.hypot(wx - o.world[0], wy - o.world[1]) > 900.0:
                continue
            sx, sy = o.to_scene(np.array([wx]), np.array([wy]))
            if math.hypot(sx[0] - o.center[0], sy[0] - o.center[1]) <= float(np.ravel(o.outer_at_scene(sx, sy))[0]) + 6.0:
                return True
        return False

    def run(st, pts, prefab, pitch, tag):
        """Fence pieces along a polyline (scene-of-world coordinates), each centred on its pitch, turned along it."""
        pts = np.asarray(pts, np.float64)
        seg = np.hypot(*np.diff(pts, axis=0).T)
        s_all = np.concatenate([[0.0], np.cumsum(seg)])
        for s in np.arange(pitch / 2, s_all[-1], pitch):
            k = min(int(np.searchsorted(s_all, s)) - 1, len(seg) - 1)
            k = max(k, 0)
            t = (s - s_all[k]) / (seg[k] or 1.0)
            x, y = pts[k] + (pts[k + 1] - pts[k]) * t
            if clear(x, y) and not other_core(st, x, y):
                yaw = math.atan2(pts[k + 1][1] - pts[k][1], pts[k + 1][0] - pts[k][0])
                put(prefab, float(x), float(y), yaw, tag)

    ang = np.linspace(0, 2 * np.pi, N_DIR, endpoint=False)
    for st in towns:
        hy = getattr(st, 'hybrid', None)
        if not hy:
            continue
        edge = hy['edge']
        cu = (camp.get(st.id, {}) or {}).get('culture') or ''

        def ring(r_off, st=st, edge=edge):
            sx = st.center[0] + (edge + r_off) * np.cos(ang)
            sy = st.center[1] + (edge + r_off) * np.sin(ang)
            wx, wy = st.to_world(sx, sy)
            return np.stack([np.asarray(wx) - cx0, np.asarray(wy) - cy0], -1)
        if st.kind == 'village':
            # The cut ring's farmsteads first (native hut clusters, where the village scene had them, on our ground): each is a
            # toft of its own, so the croft fences go round its yard.
            import xml.etree.ElementTree as ET
            p = hy.get('pond')
            hy['farms'] = []
            farm_discs.clear()
            for fs in farmsteads(st):
                wx, wy = st.to_world(np.array([fs['x']]), np.array([fs['y']]))
                fx, fy = float(wx[0]) - cx0, float(wy[0]) - cy0
                if (roads is not None and roads.dist(fx, fy, 40.0) < FARM_CLEAR) or other_core(st, fx, fy) or \
                        (p and math.hypot(fx - p['x'], fy - p['y']) < p['r'] + FARM_CLEAR + 15.0):
                    counts['farmstead on a road, core or pond, left out'] = counts.get('farmstead on a road, core or pond, left out', 0) + 1
                    continue
                yard = 0.0
                for e, x, y, above, rz in fs['members']:
                    wx, wy = st.to_world(np.array([x]), np.array([y]))
                    px, py = float(wx[0]) - cx0, float(wy[0]) - cy0
                    e2 = ET.fromstring(ET.tostring(e, encoding='unicode'))
                    tr = e2.find('transform')
                    if tr is None:
                        continue
                    rot = [float(v) for v in tr.get('rotation_euler', '0,0,0').split(',')]
                    yaw = rz + float(getattr(st, 'theta', 0.0))
                    tr.set('position', f'{px:.3f}, {py:.3f}, {ground(px, py) + above:.3f}')
                    tr.set('rotation_euler', f'{rot[0]:.6f}, {rot[1]:.6f}, {yaw:.6f}')
                    tags = e2.find('tags')
                    if tags is None:
                        tags = ET.SubElement(e2, 'tags')
                    ET.SubElement(tags, 'tag', name='cwe_hybrid')
                    groups.setdefault((int(px // cs.CELL), int(py // cs.CELL)), []).append(ET.tostring(e2, encoding='unicode'))
                    counts['farmstead pieces'] = counts.get('farmstead pieces', 0) + 1
                    yard = max(yard, math.hypot(px - fx, py - fy))
                    if collect is not None:
                        sc = float((tr.get('scale') or '1').split(',')[0])
                        collect.append((e2.get('prefab'), px, py, yaw, sc, 'farmstead'))
                counts['farmsteads'] = counts.get('farmsteads', 0) + 1
                hy['farms'].append((fx, fy))
                farm_discs.append((fx, fy, yard + 5.0))
            pf, pitch = WATTLE.get(cu, WATTLE_DEFAULT)
            outer = ring(TOFT)
            run(st, np.vstack([outer, outer[:1]]), pf, pitch, 'croft ring')
            inner = ring(4.0)
            L = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(np.vstack([outer, outer[:1]]), axis=0).T))])
            for s in np.arange(_hh('plot0', st.id) * PLOT, L[-1], PLOT):
                k = min(int(np.searchsorted(L, s)), N_DIR - 1)
                run(st, [inner[k], outer[k]], pf, pitch, 'croft divider')
                if _hh('hay', st.id, k) < 0.3:
                    mid = (inner[k] + outer[k]) / 2 + (outer[(k + 2) % N_DIR] - outer[k]) * 0.5
                    if clear(*mid) and not other_core(st, *mid):
                        put(HAY[int(_hh('hayk', st.id, k) * len(HAY))], float(mid[0]), float(mid[1]), _hh('hy', st.id, k) * 6.28, 'croft haystack')
            p = hy.get('pond')
            if p:
                # The water (the native water body settlements' own water uses), reeds round its shore with gaps, stones by
                # the path's end.
                import settlements as stl
                planes = p.get('planes') or [(p['x'], p['y'], 2.0 * p['r'], 2.0 * p['r'])]
                groups.setdefault((int(p['x'] // cs.CELL), int(p['y'] // cs.CELL)), []).append(
                    stl.water_plane_xml(dict(planes=planes, z=p['w'])))
                counts['pond water'] = counts.get('pond water', 0) + 1
                counts['pond water planes'] = counts.get('pond water planes', 0) + len(planes)
                end = hy['pond_path'][-1]
                # A reed belt along the real shore (cells: the grid's own contour; older ponds: the circle): two staggered
                # rows REED_STEP apart, one just in the water and one on the bank, a gap at the path and a few short ones.
                # The grid draws the shore in straight cell-long runs (hy3, 2026-11-08); the belt hides them.
                n_r = max(12, int(2 * math.pi * p['r'] / REED_STEP))
                for m in range(n_r):
                    if _hh('reedgap', st.id, m // 5) < 0.12:
                        continue
                    for row, (off, spread) in enumerate(((-0.45, 0.35), (0.35, 0.6))):
                        a = 2 * math.pi * (m + 0.5 * row) / n_r
                        s_ = pond_shore(H, sp, p, a) if p.get('cells') else p['r']
                        d = s_ + off + spread * (_hh('reedd', st.id, m, row) - 0.5)
                        x, y = p['x'] + d * math.cos(a), p['y'] + d * math.sin(a)
                        if math.hypot(x - end[0], y - end[1]) < 3.0:
                            continue
                        put_mesh('flora_reed_b' if _hh('reedk', st.id, m, row) < 0.4 else 'flora_reed_a', x, y,
                                 _hh('reedy', st.id, m, row) * 6.28, 'pond reeds', scale=0.9 + 0.5 * _hh('reeds', st.id, m, row))
                # Small grassy stone piles by the path's end (terrain_rock_small_a/b at 0.7 read as two big white boulders
                # at castle_village_V7_2's pond, hy2 2026-11-07).
                for m, (dx, dy) in enumerate(((2.2, 1.4), (-2.0, 1.8), (2.6, -1.2))):
                    put(('stone_pile_green_a', 'stone_pile_d', 'stone_pile_e')[m], float(end[0] + dx), float(end[1] + dy),
                        _hh('pst', st.id, m) * 6.28, 'pond stones', scale=0.6)
        if st.kind in ('town', 'castle') and hy.get('moat'):
            # The moat's water (rotated native water planes along each run) and reeds on its banks with gaps.
            for x, y, z, L, Wd, yaw in moat_planes(st, cx0, cy0):
                groups.setdefault((int(x // cs.CELL), int(y // cs.CELL)), []).append(
                    f'<game_entity prefab="water_plane"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" rotation_euler="0.000, 0.000, {yaw:.5f}" '
                    f'scale="{L:.3f}, {Wd:.3f}, 1.000"/><physics shape=""><body_flags/></physics><components><meta_mesh_component>'
                    '<mesh name="editor_plane_high" material="wat_canal_clear_2" argument="10.000, 0.130, 0.420, 0.900" '
                    'argument2="6.000, 0.180, 0.140, 0.090"/></meta_mesh_component></components><scripts><script name="water_body">'
                    '<variables><variable name="Water Prefab" value="Clear Puddle"/></variables></script></scripts>'
                    '<tags><tag name="cwe_cs"/><tag name="cwe_water"/><tag name="cwe_hybrid"/></tags></game_entity>')
                counts['moat water'] = counts.get('moat water', 0) + 1
            for mi, m in enumerate(hy['moat']):
                pts = m['pts']
                for k in range(len(pts) - 1):
                    p, q = pts[k], pts[k + 1]
                    t_ = q - p
                    L = float(np.hypot(*t_)) or 1.0
                    nrm = np.array([-t_[1], t_[0]]) / L
                    for s in (-1, 1):
                        if _hh('mreed', st.id, mi, k, s) < 0.55:
                            continue
                        c = (p + q) / 2 + nrm * s * (MOAT_HALF + 0.4)
                        wx, wy = st.to_world(np.array([c[0]]), np.array([c[1]]))
                        put_mesh('flora_reed_b' if _hh('mreedk', st.id, mi, k, s) < 0.4 else 'flora_reed_a', float(wx[0]) - cx0, float(wy[0]) - cy0,
                                 _hh('mreedy', st.id, mi, k, s) * 6.28, 'moat reeds', scale=0.8 + 0.5 * _hh('mreeds', st.id, mi, k, s))
        if st.kind == 'castle':
            for r_off in np.arange(CRAG_RING[0] + 4.0, CRAG_RING[1], CRAG_STEP):
                pts = ring(r_off)
                for k in range(0, N_DIR, 2):
                    x, y = pts[k] + (_hh('cj', st.id, k, r_off) - 0.5) * CRAG_STEP
                    if sl(x, y) >= CRAG_SLOPE and not other_core(st, x, y) and (roads is None or roads.dist(x, y, 8.0) > 7.0):
                        pf_ = CRAG_ROCKS[int(_hh('ck', st.id, k, r_off) * len(CRAG_ROCKS))]
                        put(pf_, float(x), float(y), _hh('cy', st.id, k, r_off) * 6.28, 'crag rock', scale=0.8 + 0.9 * _hh('cs', st.id, k, r_off),
                            z=ground(float(x), float(y)) - 0.6)
    if counts:
        log('hybrid outskirts: ' + ', '.join(f'{k} {v}' for k, v in sorted(counts.items(), key=lambda kv: -kv[1])))
    return groups, counts


def write_features(path, towns, P, H, sp, cx0, cy0):
    """hybrid_features_<scene>.tsv, scene coordinates, for the screenshot spots (tools/world/hybrid/shots_sargot.py):
      pond     <village> x y r w            (the water)
      pond_end <village> x y                (where its footpath meets the shore)
      croft    <village> x y angle          (8 m past the croft ring, every 30 degrees; angle: towards the village, rad)
      field    <village> x y yaw kind       (the countryside's crop strips and orchards by a hybrid village)
      meadow   <castle>  x y ground         (220 m out, every 15 degrees: the coarse ground there)"""
    ang = np.linspace(0, 2 * np.pi, N_DIR, endpoint=False)
    rows = []
    hyb = {t.id: t for t in towns if getattr(t, 'hybrid', None)}
    for st in hyb.values():
        hy = st.hybrid
        ew, em = getattr(st, 'edge_world', None), getattr(st, 'edge_mismatch', None)
        if ew is not None and em is not None:
            # edge <id> <deg> x y mismatch: the core edge every 2 degrees and what the ring bent away there (apply_terrain);
            # level <id> dz: the level offset (the offline seam check, --hybrid-level-core twins 2026-11-12)
            rows.append(f"level\t{st.id}\t{float(st.dz):.3f}")
            for k in range(0, len(em), 2):
                rows.append(f"edge\t{st.id}\t{k}\t{float(ew[0][k]) - cx0:.2f}\t{float(ew[1][k]) - cy0:.2f}\t{float(em[k]):.3f}")
        if st.kind == 'village':
            p = hy.get('pond')
            if p:
                rows.append(f"pond\t{st.id}\t{p['x']:.2f}\t{p['y']:.2f}\t{p['r']:.2f}\t{p['w']:.2f}")
                e = hy['pond_path'][-1]
                rows.append(f"pond_end\t{st.id}\t{e[0]:.2f}\t{e[1]:.2f}")
            for fx, fy in hy.get('farms') or ():
                rows.append(f"farm\t{st.id}\t{fx:.2f}\t{fy:.2f}")
            for k in range(0, N_DIR, 15):
                r = hy['edge'][k] + TOFT + 8.0
                wx, wy = st.to_world(np.array([st.center[0] + r * math.cos(ang[k])]), np.array([st.center[1] + r * math.sin(ang[k])]))
                x, y = float(wx[0]) - cx0, float(wy[0]) - cy0
                rows.append(f"croft\t{st.id}\t{x:.2f}\t{y:.2f}\t{math.atan2(st.world[1] - cy0 - y, st.world[0] - cx0 - x):.4f}")
        elif st.kind == 'castle':
            for k in range(0, N_DIR, 7):
                wx, wy = st.to_world(np.array([st.center[0] + 220.0 * math.cos(ang[k])]), np.array([st.center[1] + 220.0 * math.sin(ang[k])]))
                x, y = float(wx[0]) - cx0, float(wy[0]) - cy0
                rows.append(f"meadow\t{st.id}\t{x:.2f}\t{y:.2f}\t{float(_bilinear(H, sp, x, y)):.2f}")
    for f in (P or {}).get('farm', ()):
        v = f.get('village')
        if f.get('kind') in ('crops', 'orchard') and v in hyb:
            rows.append(f"field\t{v}\t{f['x']:.2f}\t{f['y']:.2f}\t{f.get('yaw', 0.0):.4f}\t{f['kind']}")
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# kind\tsettlement\tx\ty\t... (hybrid_build.write_features; scene coordinates)\n' + '\n'.join(rows) + '\n')
    return len(rows)


def plan_map(st, path, px=1.0):
    """The settlement in its scene frame: its ground (hillshade), today's own-ground edge (grey), the core edge (red), the
    native roots kept (black) and cut (orange), the gate (blue)."""
    from PIL import Image, ImageDraw
    h = np.asarray(st.h, np.float64)
    gy, gx = np.gradient(h, st.spacing)
    shade = np.clip(0.75 + (gx - gy) * 0.6, 0.2, 1.0)
    img = Image.fromarray((shade[::-1] * 235).astype(np.uint8)).convert('RGB')
    s = 1.0 / st.spacing
    H_ = h.shape[0]

    def P(x, y):
        return (x * s, (H_ - 1) - y * s)
    d = ImageDraw.Draw(img)
    hy = st.hybrid
    ang = np.linspace(0, 2 * np.pi, N_DIR, endpoint=False)
    for arr, col in ((hy['today'], (120, 120, 120)), (hy['edge'], (220, 30, 30))):
        pts = [P(st.center[0] + r * math.cos(a), st.center[1] + r * math.sin(a)) for r, a in zip(arr, ang)]
        d.line(pts + pts[:1], fill=col, width=2)
    k_of = lambda x, y: min(int((math.atan2(y - st.center[1], x - st.center[0]) % (2 * math.pi)) / (2 * math.pi) * N_DIR), N_DIR - 1)
    for e in _roots(st):
        if (e.get('prefab') or '').startswith(('sp_', 'editor_')):
            continue
        x, y = float(e['ox']), float(e['oy'])
        r = math.hypot(x - st.center[0], y - st.center[1])
        k = k_of(x, y)
        if r > hy['today'][k]:
            continue
        col = (0, 0, 0) if r <= hy['edge'][k] else (240, 140, 0)
        cx, cy = P(x, y)
        d.rectangle([cx - 1, cy - 1, cx + 1, cy + 1], fill=col)
    for x, y in (_AUX.get(st.id) or {}).get('walls') or ():
        cx, cy = P(x, y)
        d.rectangle([cx - 2, cy - 2, cx + 2, cy + 2], fill=(160, 40, 160))
    for x, y in (_AUX.get(st.id) or {}).get('siege') or ():
        cx, cy = P(x, y)
        d.point((cx, cy), fill=(0, 170, 0))
    for m in hy.get('moat') or ():
        d.line([P(x, y) for x, y in m['pts']], fill=(20, 120, 255), width=4)
    if st.scene_gate is not None:
        cx, cy = P(*st.scene_gate)
        d.ellipse([cx - 5, cy - 5, cx + 5, cy + 5], outline=(30, 60, 230), width=2)
    r0 = float(np.max(hy['today'])) + 40
    c0 = P(st.center[0] - r0, st.center[1] + r0)
    c1 = P(st.center[0] + r0, st.center[1] - r0)
    img = img.crop((int(max(c0[0], 0)), int(max(c0[1], 0)), int(min(c1[0], img.width)), int(min(c1[1], img.height))))
    d = ImageDraw.Draw(img)
    d.text((6, 6), f'{st.id} ({st.scene}): core {np.mean(hy["edge"]):.0f} m mean, today {np.mean(hy["today"]):.0f} m; '
                   f'{hy["roots_cut"]} roots cut', fill=(0, 0, 0))
    os.makedirs(os.path.dirname(path) or '.', exist_ok=True)
    img.save(path)
