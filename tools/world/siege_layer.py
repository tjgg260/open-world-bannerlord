"""Siege layers: each walled settlement's siege-only data as an extra pack, loaded only while that settlement is
besieged (CalradiaWorldEngine/src/Gameplay/Sieges/SiegeLayer.cs), so peacetime memory and the world's own packs are
unchanged.

The world's settlement packs (stream_settlements.py) hold the peacetime variant only: the civilian level_3 entities,
with the mission-only prefabs (siege-engine spawners, deployment points) dropped and siege scripts stripped, and the
settlement's navmesh baked without its ladder faces. A siege layer adds back, for one settlement:
  * entities  every root entity of the scene's "level_3 siege" variant that the peacetime bake does not show (siege
              only), whole subtrees with their scripts and script variables (DeploymentPoint, *Spawner, StrategicArea,
              TacticalPosition, spawn sets, barricades, plank ramps), within the settlement's own ground plus a margin
              (attackers deploy outside the walls). Also, as replacements, the peacetime roots whose siege scripts the
              bake stripped (the WallSegment walls that ladders and towers target): 'replace' lines name their peacetime
              copies, which the runtime hides while the layer is loaded. Placed under the settlement's own frame, read from its peacetime
              pack, so they sit exactly where the bake put the rest of the scene.
  * paths     the scene paths those entities name (siege tower and ram paths), renamed <id>__<name> so several
              settlements' paths can coexist in the one world scene; added at runtime with Scene.AddPath.
  * breaches  W2 (tools/re/SIEGE_WISHLIST.md 3, SIEGE_WISHLIST_PLAN W2): one 'breach' line per wall piece of the siege
              variant (the culture's castle_wall straights, not towers, gates or corners) within the settlement's ground:
              its prefab and world origin, its broken variant (the prefab's own '_broken' sibling where the modules
              define one, else the culture's 'a' / 'd' broken straight of its level), the direction into the town, and
              its rubble ramp's three points read off the native scene's navmesh along the piece's cross axis: the
              ground just past its outer face, the wall walk on top, the ground just past its inner face. The runtime
              (Gameplay/Sieges/Breach/WallBreaches, siege_wall_baked_breaches) breaks a piece from its line instead of
              probing the world at the moment of the breach.
  * navmesh   the ladder faces (each SiegeLadderSpawner's OnWallNavMeshId) as a navmesh prefab in world-scene
              coordinates, vertices snapped onto the world navmesh's own (so a connected attach joins them to the wall
              top and the ground). Local groups 3..49 (local_ids: an id's 'inside the castle' residue kept); the runtime rewrites OnWallNavMeshId in the
              entity xml to the imported id before the entities load.

Output (in the module copy that runs the sieges, never in the world's own folders):
  <out>/SiegeLayers/<world>/<id>.pack        pieces, same format as StreamPacks (scene name, byte length, xml)
  <out>/SiegeLayers/<world>/<id>.tsv         manifest: piece / path / nav / climb / breach / replace / retag / tags / centre /
                                             baked lines
  <out>/NavMeshPrefabs/cwe_siege_<id>.bin    ladder faces

Usage: python -I siege_layer.py <game Modules dir> <world module dir> <world> <out module dir> [--only ids] [--cache DIR]
       [--margin 60]
"""
import argparse
import collections
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import bake_entities  # noqa: E402
import settlements as stl  # noqa: E402
import siege_audit  # noqa: E402

NL = chr(10)
TAB = chr(9)
# Scripts that would act on the source scene's own navmesh / helpers and mean nothing (or something else) in the world.
STRIP = re.compile(r'^(NavigationMeshDeactivator|SceneLeveler|SpawnPointDebugView|TrajectoryVisualizer|ReflectionCapturer|'
                   r'gi_partial_bake_probe)$')
NAV_VARS = re.compile(r'navmesh|navigationmesh', re.I)
UNUSED_FACE_ID = bake_entities.UNUSED_FACE_ID


def settlement_frame(pack_path):
    """(px, py, pz, theta) of the settlement's group frame, from its first peacetime piece."""
    xml = siege_audit.read_pack(pack_path)[0]
    m = re.search(r'<game_entity name="cwe_piece_[^"]*" mobility="0"><transform position="([^"]+)"(?: rotation_euler="([^"]+)")?', xml)
    p = [float(v) for v in m.group(1).split(',')]
    th = float(m.group(2).split(',')[2]) if m.group(2) else 0.0
    return p[0], p[1], p[2], th, xml[:xml.find('<entities>') + len('<entities>')]


def _strip_levels(e, keep):
    """In place: drop nested children not in the variant, strip <levels>, unwanted scripts and CastleGate face ids."""
    lv = e.find('levels')
    if lv is not None:
        e.remove(lv)
    sc = e.find('scripts')
    if sc is not None:
        for s in list(sc):
            if STRIP.match(s.get('name', '')):
                sc.remove(s)
            elif s.get('name') == 'CastleGate':
                for v in s.iter('variable'):
                    if v.get('name') in ('NavigationMeshId', 'NavigationMeshIdToDisableOnOpen'):
                        v.set('value', UNUSED_FACE_ID)
        if not len(sc):
            e.remove(sc)
    ch = e.find('children')
    if ch is not None:
        for c in list(ch):
            if c.tag != 'game_entity':
                continue
            if c.get('_index_') is None and not keep(bake_entities._mask(c, _BITS[0])):
                ch.remove(c)
            else:
                _strip_levels(c, keep)


_BITS = [{}]


_RAW = {}   # navmesh.bin path -> decompressed body (world_vertices and world_edges read it once)


def _world_raw(module_dir, world):
    import rnm
    p = os.path.join(module_dir, 'SceneObj', world, 'navmesh.bin')
    if p not in _RAW:
        _RAW.clear()
        _RAW[p] = rnm.read(p)
    return _RAW[p]


def world_vertices(module_dir, world):
    """The world navmesh's vertices (N x 3 float32), read straight from the NMG body (no faces parsed)."""
    import struct
    raw = _world_raw(module_dir, world)
    nv, = struct.unpack_from('<I', raw, 4)
    return np.frombuffer(raw, dtype='<f4', count=nv * 3, offset=8).reshape(nv, 3).copy()


def world_edges(module_dir, world):
    """The world navmesh's edges as (E x 2) vertex indices, read straight from the NMG body (NMG8: 5 ints an edge, the
    two vertices at 1 and 2; NMG9: 6)."""
    import struct
    raw = _world_raw(module_dir, world)
    ew = 6 if raw[:4] == b'NMG9' else 5
    nv, = struct.unpack_from('<I', raw, 4)
    o = 8 + 12 * nv
    ne, = struct.unpack_from('<I', raw, o)
    e = np.frombuffer(raw, dtype='<i4', count=ne * ew, offset=o + 4).reshape(ne, ew)
    return e[:, 1:3].copy()


def snap_edges(points, verts, edges, tol=1.0, ztol=1.5):
    """Each point not already on a world vertex moved onto the nearest point of a world navmesh edge within tol metres
    (horizontally, ztol vertically). A connected attach joins imported faces to the world only where their vertices
    lie on the world's faces (breach session, 2026-10-18: generated ladders joined, ours stayed an island once the
    world rebuild moved the vertices our 0.15 m vertex snap expected)."""
    if len(edges) == 0:
        return list(points), 0
    a = verts[edges[:, 0]].astype(np.float64)
    b = verts[edges[:, 1]].astype(np.float64)
    ab = b - a
    ll = np.maximum((ab[:, :2] ** 2).sum(1), 1e-9)
    out, moved = [], 0
    for p in points:
        q = np.asarray(p, dtype=np.float64)
        t = np.clip(((q[:2] - a[:, :2]) * ab[:, :2]).sum(1) / ll, 0.0, 1.0)
        c = a + ab * t[:, None]
        dh = np.sqrt(((c[:, :2] - q[:2]) ** 2).sum(1))
        ok = (dh < tol) & (np.abs(c[:, 2] - q[2]) < ztol)
        if not ok.any():
            out.append(tuple(p))
            continue
        k = np.where(ok)[0][np.argmin(dh[ok])]
        if dh[k] < 1e-4:
            out.append(tuple(p))
            continue
        out.append(tuple(float(v) for v in c[k]))
        moved += 1
    return out, moved


def snap(points, verts, tol=0.15):
    """Each point moved onto the nearest world navmesh vertex within tol metres (else kept): bucketed by 1 m cells."""
    cell = collections.defaultdict(list)
    for k, (x, y, _) in enumerate(verts):
        cell[(int(math.floor(x)), int(math.floor(y)))].append(k)
    out, snapped = [], 0
    for p in points:
        best, bd = None, tol
        cx, cy = int(math.floor(p[0])), int(math.floor(p[1]))
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for k in cell.get((cx + dx, cy + dy), ()):
                    d = math.dist(p, verts[k])
                    if d < bd:
                        best, bd = k, d
        if best is None:
            out.append(tuple(p))
        else:
            out.append(tuple(float(v) for v in verts[best]))
            snapped += 1
    return out, snapped


def local_ids(authored, inside_ids=None):
    """Local navmesh group (3..49, what one imported prefab holds) per authored scripted face id. Native siege AI reads
    face id % 10 == 1 as "inside the castle", and the runtime id is Mission.GetNextDynamicNavMeshIdStart() + local (a
    multiple of 10: SiegeLayer.ImportNav logs it). Numbering 3, 4, 5, ... put local 11, 21, 31 and 41 -- wall-walk or
    ladder faces -- "inside". Here each authored id keeps its residue class (1 or not 1) when the slots allow
    (sieges round 3)."""
    free = list(range(3, 50))
    out = {}
    for aid in sorted(authored):
        # Inside the castle by the scripts' own word (a WallSegment's ..._Inside_... faces), not by the authored id's last
        # digit: ids ending in 1 also name the ground strips OUTSIDE breachable walls, and native counted the men at
        # the ladder foot as over the wall (round 3, rebuilt world).
        inside = aid in inside_ids if inside_ids is not None else aid % 10 == 1
        pick = next((v for v in free if (v % 10 == 1) == inside), None)
        if pick is None:
            pick = free[0]
            print(f'  warning: scripted face id {aid} gets local {pick} ({"not " if inside else ""}inside the castle by its id)')
        free.remove(pick)
        out[aid] = pick
    return out


SIEGE_SCRIPTS = {'WallSegment', 'StrategicArea', 'TacticalPosition', 'DeploymentPoint'}
PRIMARY = ('SiegeLadderSpawner', 'SiegeTowerSpawner', 'BatteringRamSpawner')
_PREFABS = [None]
_EDGES = [None]   # the world navmesh's edges (main), for snap_edges


def _scripts(e):
    """Script names on the entity, its children and (recursively) the prefabs they instantiate."""
    names = {s.get('name') for s in e.iter('script')}
    for x in e.iter('game_entity'):
        if x.get('prefab'):
            names |= set(_PREFABS[0].summary(x.get('prefab'))[0])
    return names


def primary_engines_only(kept, stats):
    """Only the engines an assault must have: ladders, siege towers and the ram, and the deployment points that hold
    them. Ranged engines (ballistas, mangonels, trebuchets and their fire variants: 20 spawners a town, two engines
    each) cost 1.5-3 s apiece to initialise in the whole-map world (each imports and attaches its own navmesh), and a
    deployment point with no engine in reach throws natively (DeploymentPoint.SetBreachSideDeploymentPoint). The
    campaign decides which ranged engines exist; they are added per deployed slot (GAMEPLAY_PLAN, Phase 2)."""
    info = []
    for e in kept:
        sc = _scripts(e)
        x, y, _, _ = bake_entities._pos(e)
        r = 3.0
        for s in e.iter('script'):
            if s.get('name') == 'DeploymentPoint':
                for v in s.iter('variable'):
                    if v.get('name') == 'Radius':
                        r = float(v.get('value'))
        info.append((e, sc, x, y, r))
    spawner = lambda sc: any(s.endswith('Spawner') and s != 'SpawnerBase' for s in sc)
    primary = [(x, y) for e, sc, x, y, r in info if sc & set(PRIMARY)]
    out = []
    for e, sc, x, y, r in info:
        if spawner(sc) and not sc & set(PRIMARY):
            stats['ranged_spawner_dropped'] += 1
            continue
        if 'DeploymentPoint' in sc and not sc & set(PRIMARY):
            if not any(math.hypot(px - x, py - y) < r for px, py in primary):
                stats['deployment_point_without_primary_dropped'] += 1
                continue
        out.append(e)
    return out


def build_layer(sid, scene, dirs, module_dir, world, out_dir, cx, cy, radius, outer, margin, verts, engines='primary', nav='ladders'):
    pack = os.path.join(module_dir, 'StreamPacks', world, sid + '.pack')
    px, py, pz, th, head = settlement_frame(pack)
    c_, s_ = math.cos(th), math.sin(th)
    # Scene point (sx, sy) -> world scene: (px, py) + R(th) (sx, sy); the settlement centre in scene coordinates:
    dx, dy = cx - px, cy - py
    C = (c_ * dx + s_ * dy, -s_ * dx + c_ * dy)
    bits, roots = bake_entities.scene_roots(scene, dirs)
    _BITS[0] = bits
    civ = stl.variant_filter(bits, stl.variant_for(sid, 'civilian'))   # (its own wall level: native_wall_levels_<world>.tsv)
    siege = stl.variant_filter(bits, stl.variant_for(sid, 'siege'))
    xp = bake_entities._xscene(scene, dirs)
    xs = open(xp, encoding='utf-8').read()
    paths = {m.group(1): m.group(0) for m in re.finditer(r'<path name="([^"]+)".*?</path>', xs, re.S)}
    stats = collections.Counter()
    kept, replaced, retag, hidden = [], [], [], []
    for text in roots:
        e = ET.fromstring(text)
        m = bake_entities._mask(e, bits)
        if not siege(m):
            # Shown in peacetime but not in the siege variant (market clutter, tables, sidewalk stones by the gate, civilian
            # props on the approach): hidden while the layer is loaded, as native's siege scene leaves them out (user's
            # town_EN1 siege, 2026-10-21). A 'replace' line with no siege copy behind it.
            if civ(m) and not bake_entities._drop(e):
                hx, hy, hz, _ = bake_entities._pos(e)
                if math.hypot(hx - C[0], hy - C[1]) <= outer + margin:
                    hidden.append(TAB.join(['replace', e.get('name') or e.get('prefab') or '', e.get('prefab') or '',
                                            f'{px + c_ * hx - s_ * hy:.2f}', f'{py + s_ * hx + c_ * hy:.2f}', f'{hz + pz:.2f}']))
                    stats['civilian_only_hidden'] += 1
            continue
        replace = False
        if civ(m):
            # In the peacetime bake too -- but the bake strips scene-level siege scripts (WallSegment on the very
            # walls ladders and towers target, StrategicArea, TacticalPosition) and drops '__' helper roots, so such
            # a root comes again in its siege form, and the runtime hides its peacetime copy while besieged.
            scripts = {s.get('name') for s in e.iter('script')}
            if not scripts & SIEGE_SCRIPTS or 'CastleGate' in scripts:
                stats['in_peacetime_bake'] += 1
                # The bake gave every root a <tags> element (cwe_c / cwe_cs), and a scene-level <tags> replaces the
                # prefab's own: a prefab instance root without tags of its own in the scene lost its prefab's tags in
                # the world -- e.g. the outer gate its 'outer_gate' (TeamAISiegeComponent.OuterGate, the ram's target).
                # 'retag' lines give them back while the layer is loaded.
                pf = e.get('prefab')
                if pf and e.find('tags') is None and _PREFABS[0] is not None and pf in _PREFABS[0].defs:
                    ptags = _PREFABS[0].defs[pf].find('tags')
                    names = [x.get('name') for x in (ptags if ptags is not None else []) if x.get('name')]
                    ex, ey, ez, _ = bake_entities._pos(e)
                    if names and math.hypot(ex - C[0], ey - C[1]) <= outer + margin:
                        retag.append(TAB.join(['retag', pf, f'{px + c_ * ex - s_ * ey:.2f}', f'{py + s_ * ex + c_ * ey:.2f}',
                                               f'{ez + pz:.2f}', ','.join(names)]))
                        stats['retag_roots'] += 1
                continue
            replace = True
        if not replace and bake_entities._drop(e) and e.get('prefab') not in bake_entities.MISSION_ONLY_PREFABS:
            stats['dropped'] += 1
            continue
        x, y, _, _ = bake_entities._pos(e)
        if math.hypot(x - C[0], y - C[1]) > outer + margin:
            stats['outside'] += 1
            continue
        if replace and e.get('prefab') and bake_entities.KNOWN_PREFABS is not None and e.get('prefab') not in bake_entities.KNOWN_PREFABS:
            stats['dropped'] += 1
            continue
        if replace:
            # The peacetime copy, as the runtime finds it: entity name (prefab instances carry the prefab's), world-scene
            # position of its origin.
            stats['replaces_peacetime_root'] += 1
            ex, ey, ez, _ = bake_entities._pos(e)
            replaced.append((e, TAB.join(['replace', e.get('name') or e.get('prefab') or '', e.get('prefab') or '',
                                      f'{px + c_ * ex - s_ * ey:.2f}', f'{py + s_ * ex + c_ * ey:.2f}', f'{ez + pz:.2f}'])))
        _strip_levels(e, siege)
        for x_ in e.iter():
            x_.text = None if x_.text is not None and not x_.text.strip() else x_.text
            x_.tail = None
        kept.append(e)
    if engines == 'primary':
        kept = primary_engines_only(kept, stats)
    # Paths and navmesh ids named by the kept entities' scripts.
    used_paths, nav_ids, inside_ids, ladder_ids = set(), [], set(), set()
    for e in kept:
        for sc in e.iter('script'):
            for v in sc.iter('variable'):
                val = v.get('value', '')
                if val in paths:
                    used_paths.add(val)
                    v.set('value', f'{sid}__{val}')
                elif sc.get('name') != 'CastleGate' and NAV_VARS.search(v.get('name', '')) and val.lstrip('-').isdigit() and int(val) >= 100                         and (nav == 'all' or v.get('name') == 'OnWallNavMeshId'
                                  or (nav == 'walls' and sc.get('name') == 'WallSegment' and not v.get('name', '').startswith('_properGround'))):
                    # Ladder faces (OnWallNavMeshId), siege-tower ditch / soil / ground faces, breach debris faces:
                    # scripted faces the peacetime bake left out of the world navmesh.
                    nav_ids.append(int(val))
                    if v.get('name') == 'OnWallNavMeshId':
                        ladder_ids.add(int(val))
                    stats['nav_var_' + v.get('name')] += 1
                    if 'inside' in v.get('name', '').lower():
                        inside_ids.add(int(val))
    tags = sorted({t.get('name') for e in kept for t in e.iter('tag')})
    # Pieces: the kept roots in spatially compact groups of ~target xml entities, each under the settlement frame.
    target = 24
    tr_xml = f'<transform position="{px:.3f}, {py:.3f}, {pz:.3f}" rotation_euler="0.000, 0.000, {th:.6f}"/>'
    lean = re.sub(r'<environment_properties.*?</environment_properties>', '', head, flags=re.S)
    kept.sort(key=lambda e: (int(bake_entities._pos(e)[1] // 24), int(bake_entities._pos(e)[0] // 24)))
    chunks, cur, n = [], [], 0
    for e in kept:
        size = sum(1 for _ in e.iter('game_entity'))
        if cur and n + size > target:
            chunks.append(cur)
            cur, n = [], 0
        cur.append(e)
        n += size
    if cur:
        chunks.append(cur)
    lay = os.path.join(out_dir, 'SiegeLayers', world)
    os.makedirs(lay, exist_ok=True)
    manifest = []
    with open(os.path.join(lay, sid + '.pack'), 'wb') as fh:
        for k, part in enumerate(chunks):
            name = f'{world}_siege__{sid}__{k:04d}'
            group = f'cwe_siege_{sid}_{k:04d}'
            body = ''.join(ET.tostring(e, encoding='unicode') for e in part)
            xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{name}"', lean, count=1) + NL +
                   f'<game_entity name="{group}" mobility="0">{tr_xml}<children>{body}</children></game_entity>' + NL +
                   '</entities>' + NL + '</scene>' + NL)
            data = xml.encode('utf-8')
            fh.write(f'{name}{NL}{len(data)}{NL}'.encode('utf-8') + data)
            manifest.append(TAB.join(['piece', name, group, str(sum(1 for e in part for _ in e.iter('game_entity')))]))
    # Paths, points in world-scene coordinates with their frames (s, f, u axes from the authored quaternion).
    for pname in sorted(used_paths):
        pts = []
        for pm in re.finditer(r'<point position="([^"]+)"[^>]*?rotation="([^"]+)"', paths[pname]):
            x, y, z = (float(v) for v in pm.group(1).split(','))
            qx, qy, qz, qw = (float(v) for v in pm.group(2).split(','))
            R = np.array([[1 - 2 * (qy * qy + qz * qz), 2 * (qx * qy - qz * qw), 2 * (qx * qz + qy * qw)],
                          [2 * (qx * qy + qz * qw), 1 - 2 * (qx * qx + qz * qz), 2 * (qy * qz - qx * qw)],
                          [2 * (qx * qz - qy * qw), 2 * (qy * qz + qx * qw), 1 - 2 * (qx * qx + qy * qy)]])
            Rz = np.array([[c_, -s_, 0], [s_, c_, 0], [0, 0, 1]])
            W = Rz @ R
            wx, wy = px + c_ * x - s_ * y, py + s_ * x + c_ * y
            pts.append(','.join(f'{v:.5f}' for v in (wx, wy, z + pz, *W[:, 0], *W[:, 1], *W[:, 2])))
        manifest.append(TAB.join(['path', f'{sid}__{pname}'] + pts))
    # Ladder navmesh.
    nav_note = ''
    if nav_ids:
        import nmg
        import rnm
        np_ = next((os.path.join(d, scene, 'navmesh.bin') for d in dirs if os.path.exists(os.path.join(d, scene, 'navmesh.bin'))), None)
        src = nmg.read(rnm.read(np_), prefixed=False)
        present = collections.Counter(f['ints'][2] for f in src.faces if f['ints'][2] in set(nav_ids))
        stats['nav_ids_without_faces'] = len(set(nav_ids) - set(present))
        assert len(present) <= 47, 'more scripted ids than one imported navmesh piece holds'
        local = local_ids(present, inside_ids)
        faces = [f for f in src.faces if f['ints'][2] in local]
        vids = sorted({i for f in faces for i in f['verts']})
        pts = []
        for i in vids:
            x, y, z = src.vertices[i]
            pts.append((px + c_ * x - s_ * y, py + s_ * x + c_ * y, z + pz))
        near = verts[(np.abs(verts[:, 0] - cx) < outer + 200) & (np.abs(verts[:, 1] - cy) < outer + 200)] if verts is not None else np.zeros((0, 3))
        pts, snapped = snap(pts, near)
        # Then onto the world's edges, for the vertices no world vertex was near.
        edged = 0
        edges = _EDGES[0]
        if verts is not None and edges is not None:
            box = (np.abs(verts[:, 0] - cx) < outer + 60) & (np.abs(verts[:, 1] - cy) < outer + 60)
            near_e = edges[box[edges[:, 0]] & box[edges[:, 1]]]
            on_vertex = set()
            for k, p in enumerate(pts):
                if any(np.allclose(p, v, atol=1e-4) for v in near[(np.abs(near[:, 0] - p[0]) < 0.01) & (np.abs(near[:, 1] - p[1]) < 0.01)]):
                    on_vertex.add(k)
            rest = [k for k in range(len(pts)) if k not in on_vertex]
            moved, edged = snap_edges([pts[k] for k in rest], verts, near_e)
            for k, q in zip(rest, moved):
                pts[k] = q
        m = nmg.NavMesh()
        m.trailer = src.trailer
        remap = {i: k for k, i in enumerate(vids)}
        m.vertices = [tuple(p) for p in pts]
        emap = {}
        for f in faces:
            vs = [remap[i] for i in f['verts']]
            es = []
            for k in range(len(vs)):
                a, b = vs[k], vs[(k + 1) % len(vs)]
                key = (a, b) if a < b else (b, a)
                if key not in emap:
                    emap[key] = len(m.edges)
                    m.edges.append((-1, a, b, -1, -1, 0))
                es.append(emap[key])
            ints = list(f['ints'])
            ints[2] = local[ints[2]]
            ints[4] = -1
            m.faces.append(dict(verts=vs, edges=es, ints=tuple(ints), flag=f['flag']))
        pre = os.path.join(out_dir, 'NavMeshPrefabs')
        os.makedirs(pre, exist_ok=True)
        pname = f'cwe_siege_{sid}'
        with open(os.path.join(pre, pname + '.bin'), 'wb') as fh:
            fh.write(nmg.write(m))
        manifest.append(TAB.join(['nav', pname] + [f'{lo}={aid}' for aid, lo in sorted(local.items(), key=lambda kv: kv[1])]))
        # The ladders' own climb faces as authored (one quad from the foot up past the parapet), in world-scene
        # coordinates and NOT snapped: the runtime builds each ladder's climb on this quad (NativeClimbs).
        for f in src.faces:
            if f['ints'][2] in ladder_ids and len(f['verts']) == 4:
                q = []
                for i in f['verts']:
                    x, y, z = src.vertices[i]
                    q += [px + c_ * x - s_ * y, py + s_ * x + c_ * y, z + pz]
                manifest.append(TAB.join(['climb', str(f['ints'][2])] + [f'{v:.3f}' for v in q]))
                stats['ladder_climb_quads'] += 1
        nav_note = f', scripted navmesh {len(m.faces)} faces for ids {sorted(local)} ({snapped}/{len(pts)} vertices snapped to world vertices, {edged} onto world edges)'
        stats['ladder_faces'] = len(m.faces)
        stats['ladder_vertices_snapped'] = snapped
        stats['ladder_vertices_on_edges'] = edged
        stats['ladder_vertices'] = len(pts)
    # W2: every wall piece's breach (its broken variant and rubble ramp), off the native scene's navmesh.
    np_w = next((os.path.join(d, scene, 'navmesh.bin') for d in dirs if os.path.exists(os.path.join(d, scene, 'navmesh.bin'))), None)
    if np_w is not None:
        import nmg
        import rnm
        manifest.extend(wall_breaches(roots, bits, siege, C, outer + margin, (px, py, pz, c_, s_),
                                      nmg.read(rnm.read(np_w), prefixed=False), _PREFABS[0].defs if _PREFABS[0] is not None else None, stats))
    manifest.extend(line for e, line in replaced if any(e is k for k in kept))
    manifest.extend(hidden)
    manifest.extend(retag)
    manifest.append(TAB.join(['tags'] + tags))
    manifest.append(TAB.join(['centre', f'{cx:.2f}', f'{cy:.2f}', f'{radius:.1f}', f'{outer:.1f}']))   # x, y, walled interior + 30 m, own ground
    # The world bake's copy of these faces (build_native_scene.py, native_siege_nav_<world>.tsv): when present the runtime
    # rewrites the nav variables to the baked ids and skips the 'nav' import (sieges Q3).
    baked = os.path.join(module_dir, f'native_siege_nav_{world}.tsv')
    if os.path.exists(baked):
        for l in open(baked, encoding='utf-8'):
            f = l.rstrip(NL).split(TAB)
            if f[0] == sid and len(f) >= 6:
                manifest.append(TAB.join(['baked'] + f[1:6]))   # lo, hi, first face, faces, authored=baked,...
    with open(os.path.join(lay, sid + '.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(manifest) + NL)
    stats['entities'] = len(kept)
    stats['pieces'] = len(chunks)
    stats['paths'] = len(used_paths)
    _LAST_LINE[0] = f'{sid}: {len(kept)} siege-only roots in {len(chunks)} pieces, {len(used_paths)} paths{nav_note}; {dict(stats)}'
    print(_LAST_LINE[0], flush=True)
    return stats


_LAST_LINE = [None]   # build_layer's report line, kept with its build-cache product

WALL_PIECE = re.compile(r'^([a-z]+)_castle_wall.*_l(\d)', re.I)   # as WallBreaches.CultureLevel


def _wall_piece(prefab):
    """(culture, None, level) of a castle wall straight, or None for towers, gates, corners and broken pieces."""
    n = (prefab or '').lower()
    if not n or any(w in n for w in ('tower', 'gate', 'corner', 'broken', 'stairs')):
        return None
    m = WALL_PIECE.match(n)
    return (m.group(1), None, int(m.group(2))) if m else None


def _broken_of(prefab, culture, level, defs):
    """The piece's broken variant: its own '_broken' sibling, else the culture's straight of its level, else empire's."""
    for cand, sibling in ((prefab + '_broken', 1), (f'{culture}_castle_wall_a_l{level}_broken', 0),
                          (f'{culture}_castle_wall_d_l{level}_broken', 0), (f'{culture}_castle_wall_a_l3_broken', 0),
                          ('empire_castle_wall_a_l3_broken', 0)):
        if defs is None or cand in defs:
            return cand, sibling
    return None, 0


class _FaceIndex:
    """The native scene's navmesh faces in 2D for point queries: which faces lie under (x, y), at what height."""

    def __init__(self, src):
        self.v = np.array(src.vertices, dtype=np.float64)
        self.polys = [np.array(f['verts'], dtype=np.int64) for f in src.faces]
        lo = np.array([self.v[p, :2].min(0) for p in self.polys]) if self.polys else np.zeros((0, 2))
        hi = np.array([self.v[p, :2].max(0) for p in self.polys]) if self.polys else np.zeros((0, 2))
        self.lo, self.hi = lo, hi
        self.z = np.array([self.v[p, 2].mean() for p in self.polys]) if self.polys else np.zeros(0)

    def heights(self, x, y):
        """Heights of the faces whose polygon holds (x, y)."""
        cand = np.nonzero((self.lo[:, 0] <= x) & (self.hi[:, 0] >= x) & (self.lo[:, 1] <= y) & (self.hi[:, 1] >= y))[0]
        out = []
        for k in cand:
            pv = self.v[self.polys[k], :2]
            inside = False
            j = len(pv) - 1
            for i in range(len(pv)):
                (xi, yi), (xj, yj) = pv[i], pv[j]
                if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / ((yj - yi) or 1e-12) + xi:
                    inside = not inside
                j = i
            if inside:
                out.append(float(self.z[k]))
        return out


def wall_breaches(roots, bits, siege, C, reach, frame, src, defs, stats):
    """W2: a 'breach' line per wall piece (see the module docstring), in world-scene coordinates."""
    px, py, pz, c_, s_ = frame
    idx = _FaceIndex(src)
    lines = []

    def world(x, y, z):
        return px + c_ * x - s_ * y, py + s_ * x + c_ * y, z + pz

    for text in roots:
        e = ET.fromstring(text)
        if not siege(bake_entities._mask(e, bits)):
            continue
        pf = e.get('prefab')
        piece = _wall_piece(pf)
        if piece is None:
            continue
        hx, hy, hz, rz = bake_entities._pos(e)
        if math.hypot(hx - C[0], hy - C[1]) > reach:
            continue
        stats['wall_pieces'] += 1
        # The cross axis: the piece's horizontal axis most nearly towards the settlement's centre, signed inward.
        a1, a2 = (math.cos(rz), math.sin(rz)), (-math.sin(rz), math.cos(rz))
        tc = (C[0] - hx, C[1] - hy)
        d1, d2 = a1[0] * tc[0] + a1[1] * tc[1], a2[0] * tc[0] + a2[1] * tc[1]
        ax, dd = (a1, d1) if abs(d1) >= abs(d2) else (a2, d2)
        inw = (ax[0] * (1 if dd >= 0 else -1), ax[1] * (1 if dd >= 0 else -1))
        # The wall walk: the topmost face over the piece's line, at least 2.5 m over its foot.
        walk = None
        for t in (0.0, 0.5, -0.5, 1.0, -1.0, 1.5, -1.5, 2.0, -2.0):
            x, y = hx + inw[0] * t, hy + inw[1] * t
            zs = [z for z in idx.heights(x, y) if z > hz + 2.5]
            if zs and (walk is None or max(zs) > walk[2]):
                walk = (x, y, max(zs))
        if walk is None:
            stats['wall_pieces_no_walk'] += 1
            continue
        # The ground just past each face: walking out (and in) along the cross axis, the first face well below the walk.
        def ground(sign):
            for k in range(1, 25):
                t = 0.5 * k
                x, y = walk[0] + sign * inw[0] * t, walk[1] + sign * inw[1] * t
                zs = [z for z in idx.heights(x, y) if z < walk[2] - 2.5]
                if zs:
                    return t, (x, y, max(zs))
            return None, None
        t_out, outside = ground(-1)
        t_in, inside = ground(1)
        if outside is None or inside is None:
            stats['wall_pieces_no_ground'] += 1
            continue
        broken, sibling = _broken_of(pf, piece[0], piece[2], defs)
        if broken is None:
            stats['wall_pieces_no_broken'] += 1
            continue
        ox, oy, oz = world(*outside)
        wx, wy, wz = world(*walk)
        ix, iy, iz = world(*inside)
        gx, gy, gz = world(hx, hy, hz)
        inw_w = (c_ * inw[0] - s_ * inw[1], s_ * inw[0] + c_ * inw[1])
        lines.append(TAB.join(['breach', pf, f'{gx:.2f}', f'{gy:.2f}', f'{gz:.2f}', broken, str(sibling),
                               f'{inw_w[0]:.4f}', f'{inw_w[1]:.4f}', f'{ox:.2f}', f'{oy:.2f}', f'{oz:.2f}',
                               f'{wx:.2f}', f'{wy:.2f}', f'{wz:.2f}', f'{ix:.2f}', f'{iy:.2f}', f'{iz:.2f}',
                               f'{max(0.5, t_out + t_in - 1.0):.2f}']))
        stats['wall_breaches'] += 1
        stats['wall_breaches_sibling'] += sibling
    return lines


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('world')
    ap.add_argument('out_dir')
    ap.add_argument('--only', default=None)
    ap.add_argument('--cache', default=None)
    ap.add_argument('--margin', type=float, default=60.0)
    ap.add_argument('--no-snap', action='store_true')
    ap.add_argument('--nav', choices=('walls', 'ladders', 'all'), default='walls',
                    help="walls (default): the ladders' faces and every wall segment's own (the wall walk on a breachable section, the ground beside it, its rubble ramps: the world bake leaves scripted faces out, so a ladder on a breachable section led to a hole); ladders: only the ladders' faces; all: also siege-tower ditch / soil / ground and breach "
                         "faces -- those overlap each other as alternative states, and attached together they sent the "
                         "ladder queue's navmesh walk (native 0x6E73E0, no depth cap) into a stack overflow")
    ap.add_argument('--engines', choices=('primary', 'all'), default='primary',
                    help='primary: ladders, towers and the ram only (default); all: every engine spawner')
    a = ap.parse_args()
    if a.cache:
        bake_entities.CACHE_DIR = stl.CACHE_DIR = a.cache
    naval = 'naval' in a.world
    dirs = stl.scene_obj_dirs_for(a.game_modules, naval)
    stl.load_wall_levels(a.module_dir, a.world)   # the build's own wall levels (none: level_3 everywhere)
    bake_entities.KNOWN_PREFABS = bake_entities.known_prefabs(a.module_dir, naval)
    info = siege_audit.settlement_info(a.game_modules, naval)
    rows = [l.split('\t') for l in open(os.path.join(a.module_dir, f'native_settlements_{a.world}.tsv'), encoding='utf-8').read().splitlines() if l]
    rows = [r for r in rows if r[1] in ('town', 'castle') and (not a.only or r[0] in a.only.split(','))]
    verts = None if a.no_snap else world_vertices(a.module_dir, a.world)
    _EDGES[0] = None if a.no_snap else world_edges(a.module_dir, a.world)
    _RAW.clear()
    _PREFABS[0] = siege_audit.Prefabs(a.game_modules)
    # Each settlement's layer is a build-cache product (World Architecture v2 part 5): its scene, its frame and head
    # from its peacetime pack, its row, the world navmesh's vertices and edges round it (coordinates), the baked ids.
    import build_cache
    import glob
    pf = sorted((f, os.path.getsize(f), os.path.getmtime(f)) for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC')
                for f in glob.glob(os.path.join(a.game_modules, m, 'Prefabs', '**', '*.xml'), recursive=True))
    stage = build_cache.Stage('siege_layer', build_cache.digest(
        build_cache.code_of('siege_layer.py', 'siege_audit.py', 'bake_entities.py', fn=(stl.variant_filter,)), stl.VARIANT, stl.SIEGE_VARIANT,
        stl.MODES, pf, sorted(bake_entities.KNOWN_PREFABS), sorted(bake_entities.MISSION_ONLY_PREFABS), a.margin, a.engines, a.nav, a.no_snap),
        compress=True)
    baked = os.path.join(a.module_dir, f'native_siege_nav_{a.world}.tsv')
    baked_rows = [l for l in open(baked, encoding='utf-8')] if os.path.exists(baked) else []
    lay = os.path.join(a.out_dir, 'SiegeLayers', a.world)
    pre = os.path.join(a.out_dir, 'NavMeshPrefabs')
    total = collections.Counter()
    for r in rows:
        sid = r[0]
        scenes, _ = info.get(sid, ([None] * 4, 0))
        scene = (scenes[3] or scenes[0]) if scenes else None
        if not scene or not os.path.exists(os.path.join(a.module_dir, 'StreamPacks', a.world, sid + '.pack')):
            print(f'{sid}: skipped (no scene or no peacetime pack)')
            continue
        cx, cy, radius = float(r[2]), float(r[3]), float(r[6])
        outer = float(r[7]) if len(r) > 7 else radius
        stamp = [(f, os.path.getsize(f), os.path.getmtime(f)) for f in
                 (os.path.join(d, scene, n) for d in dirs for n in ('scene.xscene', 'navmesh.bin')) if os.path.exists(f)]
        near = box = None
        if verts is not None:
            near = verts[(np.abs(verts[:, 0] - cx) < outer + 200) & (np.abs(verts[:, 1] - cy) < outer + 200)]
            bx = (np.abs(verts[:, 0] - cx) < outer + 60) & (np.abs(verts[:, 1] - cy) < outer + 60)
            ne_ = _EDGES[0][bx[_EDGES[0][:, 0]] & bx[_EDGES[0][:, 1]]] if _EDGES[0] is not None else np.zeros((0, 2), np.int32)
            box = np.concatenate([verts[ne_[:, 0]], verts[ne_[:, 1]]], 1)
        key = stage.key(sid, stl.variant_for(sid, 'siege'), scene, stamp, settlement_frame(os.path.join(a.module_dir, 'StreamPacks', a.world, sid + '.pack')),
                        cx, cy, radius, outer, near, box, [l for l in baked_rows if l.split(TAB, 1)[0] == sid])
        prod = stage.get(key)
        if prod is None:
            st_ = build_layer(sid, scene, dirs, a.module_dir, a.world, a.out_dir, cx, cy, radius, outer, a.margin, verts, a.engines, a.nav)
            navp = os.path.join(pre, f'cwe_siege_{sid}.bin')
            prod = dict(stats=dict(st_), line=_LAST_LINE[0], pack=open(os.path.join(lay, sid + '.pack'), 'rb').read(),
                        tsv=open(os.path.join(lay, sid + '.tsv'), 'rb').read(),
                        nav=open(navp, 'rb').read() if st_.get('ladder_faces') is not None and os.path.exists(navp) else None)
            stage.put(key, prod, label=sid)
        else:
            os.makedirs(lay, exist_ok=True)
            with open(os.path.join(lay, sid + '.pack'), 'wb') as fh:
                fh.write(prod['pack'])
            with open(os.path.join(lay, sid + '.tsv'), 'wb') as fh:
                fh.write(prod['tsv'])
            if prod['nav'] is not None:
                os.makedirs(pre, exist_ok=True)
                with open(os.path.join(pre, f'cwe_siege_{sid}.bin'), 'wb') as fh:
                    fh.write(prod['nav'])
            print(prod['line'], flush=True)
        total.update(prod['stats'])
    stage.report()
    print('total', dict(total))


if __name__ == '__main__':
    main()
