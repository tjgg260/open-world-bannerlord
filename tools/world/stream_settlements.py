"""Settlements loaded within sight instead of baked into the world scene.

The world scene keeps terrain, battle tiles, stand-ins and the settlements' navmesh; each settlement's baked group
(cwe_set_<id> / cwe_setx_<id>, written by bake_entities.bake exactly as it would sit in the world) is cut into small
spatially compact pieces, each written as its own tiny scene (SceneObj/<world>__<id>__<k>/scene.xscene: one group
entity carrying the settlement's frame and some of its top-level pieces). At runtime NativeSettlementLoader reads
pieces into a scratch scene with the engine's own loader and copies them into the world a few per frame -- the same
engine data as baked (verified entity by entity), without holding every settlement in memory.

Manifest: native_stream_<world>.tsv, one line per piece: settlement id, scene name, group name, piece centre x, y
(world scene coordinates), xml entity count.

Prewarm scene: SceneObj/<world>__prewarm holds one bare copy of every distinct resource-bearing entity of every
settlement (its meshes, physics shape, occlusion body, decals; no children, scripts or edit data). Read once while the
mission loads, it puts every mesh, material and body the pieces use into the engine's caches, so streaming never waits
on a first-time resource load (67-149 ms pieces on first visits, 16-35 ms once cached).

Far shells (2026-10-25, the Looks lane): each town's and castle's own largest pieces -- walls, towers, the keep, gates,
big houses, cliffs, chosen by name from the same top-level entities, fortifications first, at most SHELL_MAX_XML -- are
also written as small chunk scenes of their own (SceneObj/<world>__<id>__far<k>, NOT in the packs: they are read from
kilometres away, long before a pack is unpacked) and listed in native_far_shells_<world>.tsv (id, scene, group, x, y,
entities). Gameplay/World/FarShells loads them without physics or scripts within a few kilometres and makes them the
settlement's stand-in on the skyline in place of the campaign map's 28x model.

Build-time entity cuts (opt-in, 2026-10-19; the engine walks every baked entity every frame): --road-stream puts the
road decals into their nearest settlement's pack, --tile-stream streams each battle tile as a unit of its own,
--water-stream moves the water-fill planes to water_planes_<world>.tsv for WaterStreamer.
"""
import math
import os
import re
import shutil
import sys
import xml.etree.ElementTree as ET

import numpy as np

NL = chr(10)
TAB = chr(9)
PLAN = [False]   # R-132 M5: set by preview_build.py --plan (the module's old pieces and packs are left as they are)


_TAG = re.compile(r'<game_entity\b[^>]*>|</game_entity>')
ROAD_REACH = 2000.0   # m: a road decal streams with the nearest settlement within this (they lie within ~700 m)
ROAD_CELL = 96.0      # m grid the decal pieces are gathered on
ROAD_TARGET = 48      # decals per piece (one entity each, no prefab expansion)
TILE_CELL = 64.0      # m grid battle-tile props are gathered on
TILE_TARGET = 24      # xml entities per battle-tile piece (rocks and rock piles)
SHELL_TARGET = 32     # xml entities per far-shell chunk
SHELL_MAX_XML = 600   # xml entities in one settlement's far shell at most (fortifications first; the runtime holds
                      # ~1500 xml of shells at once, the plan's ~4k engine entities within 8 km)
# Far shells: the top-level entities that shape a settlement from afar (by prefab or name), and the ones that never do.
SHELL_FORT = re.compile(r'wall|tower|keep|gate|castle|fortif|palisade|bastion|rampart|cliff|rock_big|big_rock', re.I)
SHELL_BUILDING = re.compile(r'house|palace|church|temple|hall|barn|bridge|mill|arena|hippodrome|grandstand|aqueduct|'
                            r'colonnade|stable|warehouse|dome|minaret|roof|mansion|tavern|shrine|basilica|lighthouse|'
                            r'harbo|dock|pier|bazaar', re.I)
SHELL_SKIP = re.compile(r'interior|door|window|_floor|floor_|stair|ladder|torch|barrier|^sp_|npc|decal|fence|garden_wall|'
                        r'sidewalk|road|banner|flag|sign|awning|tent|platform|plank|crate|barrel|sack|pottery|kitchen|'
                        r'^bd_|lamp|candle|light|cloth|carpet|curtain|shop_prop|merchandise|food|basket|chair|table|'
                        r'bed_|pot_|weapon|heap|cart|ramp|wood_|water|stonewall|_ground|retaining', re.I)


def _group_spans(xs, pattern=r'cwe_setx?_[^"]+'):
    """(start, end, name) of every top-level group whose name matches pattern (default: the cwe_set_ / cwe_setx_
    settlement groups) in the scene xml."""
    spans = []
    for m in re.finditer(r'<game_entity name="(' + pattern + ')"', xs):
        i, depth = m.start(), 0
        for t in _TAG.finditer(xs, i):
            tag = t.group(0)
            if tag.startswith('</'):
                depth -= 1
            elif not tag.endswith('/>'):
                depth += 1
            if depth == 0:
                spans.append((i, t.end(), m.group(1)))
                break
    return spans


# Elements of an entity that only edit the scene or run game logic: left out of its prewarm copy.
_PREWARM_DROP = ('children', 'scripts', 'transform', 'edit_mode_data', 'tags', 'flags')
_PREWARM_SKIP = ('cloth_simulator', 'light_component', 'particle_system_instanced_component')


def _prewarm_stubs(g, stubs):
    """Adds a bare copy of every entity under g that references a resource, keyed by its xml (deduplicated; the copy
    is made again from the key when the prewarm scene is written)."""
    for e in g.iter('game_entity'):
        keep = [c for c in e if c.tag not in _PREWARM_DROP]
        if not keep and not e.get('occlusion_body_name'):
            continue
        stub = ET.Element('game_entity', {k: v for k, v in e.attrib.items() if k in ('occlusion_body_name', 'mobility')})
        for c in keep:
            if c.tag == 'components' and len(c) > 1:
                # A merged entity (crop stages, the rock pilot, city blocks' meshes): each meta mesh once, at the origin --
                # prewarming needs the resources, not two hundred placed copies (each merged entity was a stub of its own).
                cc, seen = ET.Element('components'), set()
                for m in c:
                    k_ = (m.tag, m.get('name'))
                    if m.tag == 'meta_mesh_component' and m.get('name') is None:
                        cc.append(m)   # an inline mesh (no name attribute): kept as it is (None broke the xml, build 44b)
                    elif m.tag == 'meta_mesh_component' and k_ not in seen:
                        seen.add(k_)
                        ET.SubElement(cc, 'meta_mesh_component', {'name': m.get('name')})
                    elif m.tag != 'meta_mesh_component':
                        cc.append(m)
                c = cc
            stub.append(c)
        # Cloth (needs the full entity set-up: crashed Native+0x353A54 bare), lights and particles: left to load on
        # first use (35 cloths in the whole pilot).
        if any(x.tag in _PREWARM_SKIP for x in stub.iter()):
            continue
        key = ET.tostring(stub, encoding='unicode')
        if key not in stubs:
            stubs[key] = None


def _trim_far(xs):
    """Every cwe_far_<id> group through far_models.trim (no bodies, no bo_* bodies or market clutter): worlds built before
    the builder trimmed them get it here too. Idempotent. (xml, groups, entities dropped)."""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # python -I leaves the script's folder off the path
    import far_models
    out, last, n, dropped = [], 0, 0, 0
    for start, end, _ in _group_spans(xs, r'cwe_far_[^"]+'):
        g, d = far_models.trim(xs[start:end])
        out.append(xs[last:start])
        out.append(g)
        last = end
        n += 1
        dropped += d
    if not n:
        return xs, 0, 0
    out.append(xs[last:])
    return ''.join(out), n, dropped


def _drop_tile_water(xs):
    """The scene xml without the water_plane entities inside cwe_tile_<k> groups (count dropped)."""
    out, last, n = [], 0, 0
    for start, end, _ in _group_spans(xs, r'cwe_tile_[0-9]+'):
        g = xs[start:end]
        if 'water_plane' not in g:
            continue
        e = ET.fromstring(g)
        ch = e.find('children')
        if ch is None:
            continue
        drop = [c for c in ch if c.get('prefab') == 'water_plane']
        if not drop:
            continue
        for c in drop:
            ch.remove(c)
        n += len(drop)
        out.append(xs[last:start])
        out.append(ET.tostring(e, encoding='unicode'))
        last = end
    if not n:
        return xs, 0
    out.append(xs[last:])
    return ''.join(out), n


BODY_CAP = 25    # physics bodies a streamed piece: its entities' <physics shape=...> and their prefabs' own


def prefab_meshes(modules):
    """Prefab name -> the meshes (meta_mesh_component) it puts in the scene when read, nested prefabs and children
    included. A far-shell chunk's read time follows its expanded meshes, not its xml entries (rm89vc6 forest pair
    20261125_011516 / _015856: town_V6 far18, 32 xml entries, 126 meshes, read in 71-77 ms; far16, 82 meshes, 35 ms;
    town_V1 far14, 15 meshes; about 0.5 ms a mesh)."""
    import glob
    defs = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC'):
        for f in sorted(glob.glob(os.path.join(modules, m, 'Prefabs', '**', '*.xml'), recursive=True)):
            try:
                root = ET.parse(f).getroot()
            except ET.ParseError:
                continue
            for top in root:
                if top.tag == 'game_entity' and top.get('name') and top.get('name') not in defs:
                    defs[top.get('name')] = top
    out = {}

    def count(e, depth):
        n = len(e.findall('./components/meta_mesh_component'))
        p = e.get('prefab')
        if p and depth < 12 and p in defs:
            if p not in out:
                out[p] = 0               # (a prefab that names itself counts once)
                out[p] = count(defs[p], depth + 1)
            n += out[p]
        ch = e.find('children')
        for c in (ch if ch is not None else []):
            if c.tag == 'game_entity':
                n += count(c, depth + 1)
        return n
    for name, e in defs.items():
        if name not in out:
            out[name] = 0
            out[name] = count(e, 0)
    return out


def item_meshes(el, pmeshes):
    """The meshes one shell item puts in the scene when read: its own entities' and their prefabs'."""
    return sum(len(e.findall('./components/meta_mesh_component')) + pmeshes.get(e.get('prefab'), 0) for e in el.iter('game_entity'))


def _shell_chunks(picked, mesh_cap=0, pmeshes=None):
    """Cut a far shell's picked items (in cell order) into chunks: at most SHELL_TARGET xml entities each and, with
    mesh_cap > 0 (--shell-mesh-cap), at most mesh_cap expanded meshes; an item over the cap by itself is a chunk alone."""
    pmeshes = pmeshes or {}
    chunks, chunk, n, m = [], [], 0, 0
    for it in picked:
        el = it[1]
        size = sum(1 for _ in el.iter('game_entity'))
        meshes = item_meshes(el, pmeshes) if mesh_cap > 0 else 0
        if chunk and (n + size > SHELL_TARGET or (mesh_cap > 0 and m + meshes > mesh_cap)):
            chunks.append(chunk)
            chunk, n, m = [], 0, 0
        chunk.append(it)
        n += size
        m += meshes
    if chunk:
        chunks.append(chunk)
    return chunks


def prefab_bodies(modules):
    """Prefab name -> the <physics> bodies its definition carries (the loaded modules' Prefabs xml): a fence 1, a
    wall torch 5. In castle_EN9 the bodiest pieces (54-70) were all prefab bodies."""
    import glob
    out = {}
    for m in ('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC'):
        for f in sorted(glob.glob(os.path.join(modules, m, 'Prefabs', '**', '*.xml'), recursive=True)):
            try:
                root = ET.parse(f).getroot()
            except ET.ParseError:
                continue
            for top in root:
                if top.tag == 'game_entity' and top.get('name') not in out:
                    out[top.get('name')] = sum(1 for _ in top.iter('physics'))
    return out


def _bodiless(e):
    """A copy of a far-shell entity with no physics: its own <physics> removed and every prefab instance given the empty-shape
    override (far_models.trim's rule), so reading the chunk creates no physics shapes at all. The second load of a shell
    holding stone_bridge (bo_stone_bridge; cwe_naval_full__town_V7_port__far13) crashed at Native+0x331C00 with
    rglPhysics_shape on the stack, twice (perf lane, build 49b): shells are copied without bodies, and that path's shape
    lifetime is not what the engine expects. A shell is only seen from kilometres away."""
    import copy
    e = copy.deepcopy(e)
    for x in e.iter('game_entity'):
        for ph in x.findall('physics'):
            x.remove(ph)
        if x.get('prefab'):
            ph = ET.Element('physics', {'shape': ''})
            ET.SubElement(ph, 'body_flags')
            tr = x.find('transform')
            x.insert(list(x).index(tr) + 1 if tr is not None else 0, ph)
    return e


SHELL_KEEP = re.compile(r'keep|donjon|citadel', re.I)


def _shell_prune(e):
    """--shell-keeps (D062, light-4 2026-11-24): a copy of a far-shell item without the children the shell's own skip rule
    drops as top-level items (a dropped child drops its subtree). town_B5's keep battania_keep_a is 476 children, 399 of
    them wood stakes, fences, stairs and barrels: counted whole, it never fitted the 600-entity cap."""
    import copy
    e = copy.deepcopy(e)
    stack = [e]
    while stack:
        x = stack.pop()
        ch = x.find('children')
        if ch is None:
            continue
        for c in list(ch):
            if SHELL_SKIP.search((c.get('prefab') or '') + ' ' + (c.get('name') or '')):
                ch.remove(c)
            else:
                stack.append(c)
        if len(ch) == 0:
            x.remove(ch)
    return e


def _shell_pick(items, shell_keeps=False, cap=None):
    """The far shell's items (the builder's items: (row, col, x, y, element)), in their cell order, and the elements to
    write for them. Today's rule: fortifications first, then buildings, by xml entities up to the cap. --shell-keeps
    (D062): each item pruned by _shell_prune first and keeps (keep / donjon / citadel) first, biggest first; then as
    today. rm89vc2 census (cwe_fb2/light4/shellrulec2.py): the biggest keep in 23 of 23 towns and castles (20 today),
    entities 12,606 -> 12,427."""
    cap = SHELL_MAX_XML if cap is None else cap
    picked = []
    for it in items:
        e = it[4]
        nm = (e.get('prefab') or '') + ' ' + (e.get('name') or '')
        if SHELL_SKIP.search(nm):
            continue
        rank = 0 if SHELL_FORT.search(nm) else 1 if SHELL_BUILDING.search(nm) else -1
        if rank < 0:
            continue
        el = _shell_prune(e) if shell_keeps else e
        size = sum(1 for _ in el.iter('game_entity'))
        key = (0, -size) if shell_keeps and SHELL_KEEP.search(nm) else (rank + 1, 0) if shell_keeps else (rank, 0)
        picked.append((key, it, el, size))
    picked.sort(key=lambda r: r[0])
    kept, total = [], 0
    for _, it, el, size in picked:
        if total + size > cap:
            continue
        kept.append((it, el))
        total += size
    kept.sort(key=lambda r: (r[0][0], r[0][1]))
    return kept


def _cut_group(text, gname, lean, prefix, target, cell, pbodies=None, shell_keeps=False, shell_mesh_cap=0, pmeshes=None):
    """One settlement group's pieces: dict(sid, centre, pieces [(scene name, xscene bytes)], manifest rows, stubs (its
    prewarm keys, in order))."""
    sid = re.sub(r'^cwe_setx?_', '', gname)
    pbodies = pbodies or {}
    g = ET.fromstring(text)
    stubs = {}
    _prewarm_stubs(g, stubs)
    tr = g.find('transform')
    p = [float(v) for v in tr.get('position').split(',')]
    rz = float(tr.get('rotation_euler', '0,0,0').split(',')[2])
    c, s = math.cos(rz), math.sin(rz)
    kids = list(g.find('children')) if g.find('children') is not None else []
    tr_xml = ET.tostring(tr, encoding='unicode')
    # Each top-level piece's world position, then gathered by grid cell (row-major within the settlement).
    items = []
    for e in kids:
        t = e.find('transform')
        lx, ly = ([float(v) for v in t.get('position').split(',')[:2]] if t is not None else (0.0, 0.0))
        wx, wy = p[0] + c * lx - s * ly, p[1] + s * lx + c * ly
        items.append((int(wy // cell), int(wx // cell), wx, wy, e))
    items.sort(key=lambda it: (it[0], it[1]))
    # A piece's copy-in time is bound by its physics bodies (castle_EN9's slowest piece: 56 bodies, performance
    # session 2026-10-24): at most BODY_CAP a piece, besides the entity target.
    chunks, cur, n, nb = [], [], 0, 0
    for it in items:
        size = sum(1 for _ in it[4].iter('game_entity'))
        bodies = sum(1 for _ in it[4].iter('physics')) + sum(pbodies.get(e.get('prefab'), 0) for e in it[4].iter('game_entity'))
        if cur and (n + size > target or nb + bodies > BODY_CAP or (it[0], it[1]) != (cur[-1][0], cur[-1][1]) and n >= target // 2):
            chunks.append(cur)
            cur, n, nb = [], 0, 0
        cur.append(it)
        n += size
        nb += bodies
    if cur:
        chunks.append(cur)
    tag = 'x' if gname.startswith('cwe_setx_') else ''
    # The far shell (towns and castles): structural top-level entities, fortifications first, capped, cut in chunks.
    shell, shell_manifest = [], []
    if sid.startswith('town_') or sid.startswith('castle_'):
        picked = _shell_pick(items, shell_keeps)
        chunks_s = _shell_chunks(picked, shell_mesh_cap, pmeshes)
        for k, part in enumerate(chunks_s):
            name = f'{prefix}{sid}{tag}__far{k:02d}'
            group = f'cwe_shell_{sid}{tag}_{k:02d}'
            body = ''.join(ET.tostring(_bodiless(el), encoding='unicode') for _, el in part)
            xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{name}"', lean, count=1) + NL +
                   f'<game_entity name="{group}" mobility="0">{tr_xml}<children>{body}</children></game_entity>' + NL +
                   '</entities>' + NL + '</scene>' + NL)
            shell.append((name, xml.encode('utf-8')))
            cx = sum(it[2] for it, _ in part) / len(part)
            cy = sum(it[3] for it, _ in part) / len(part)
            shell_manifest.append(TAB.join([sid, name, group, f'{cx:.1f}', f'{cy:.1f}', str(sum(1 for _, el in part for _ in el.iter('game_entity')))]))
    pieces, manifest = [], []
    for k, part in enumerate(chunks):
        name = f'{prefix}{sid}{tag}__{k:04d}'
        group = f'cwe_piece_{sid}{tag}_{k:04d}'
        body = ''.join(ET.tostring(it[4], encoding='unicode') for it in part)
        xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{name}"', lean, count=1) + NL +
               f'<game_entity name="{group}" mobility="0">{tr_xml}<children>{body}</children></game_entity>' + NL +
               '</entities>' + NL + '</scene>' + NL)
        pieces.append((name, xml.encode('utf-8')))
        cx = sum(it[2] for it in part) / len(part)
        cy = sum(it[3] for it in part) / len(part)
        manifest.append(TAB.join([sid, name, group, f'{cx:.1f}', f'{cy:.1f}', str(sum(1 for it in part for _ in it[4].iter('game_entity')))]))
    return dict(sid=sid, centre=(p[0], p[1]), pieces=pieces, manifest=manifest, stubs=list(stubs), shell=shell,
                shell_manifest=shell_manifest)


def stream_out(xs, scene_name, module_dir, target=12, cell=24.0, pack=False, roads=False, tiles=False, water=False,
               shell_keeps=False, shell_mesh_cap=0):
    """Moves every settlement group out of the world scene xml into piece scenes; returns the reduced xml.
    target = xml entities per piece (prefab instances expand ~4x when loaded); cell = metres of the spatial grid
    pieces are gathered on (a piece is a compact patch of the settlement).
    pack = one pack file per settlement (StreamPacks/<world>/<id>.pack: per piece "<scene name>
<byte length>
" then
    its scene.xscene bytes) instead of one SceneObj folder per piece. The loader unpacks a settlement's pieces into
    SceneObj as the player approaches and deletes them when it unloads: a whole-map world's ~100k piece folders
    otherwise sit on disk permanently, and background scanners crawling them drove Windows' kernel memory up by ~9 GB.
    roads = the road decals (cwe_road_decals) go into their nearest settlement's pieces too; tiles = each battle tile
    (cwe_tile_<k>) is streamed as a unit of its own; water = the water-fill planes go to water_planes_<scene>.tsv."""
    head = xs[:xs.find('<entities>') + len('<entities>')]
    lean = re.sub(r'<environment_properties.*?</environment_properties>', '', head, flags=re.S)
    obj = os.path.join(module_dir, 'SceneObj')
    prefix = scene_name + '__'
    # The xml-only steps first: one that fails then leaves the deployed world's pieces and packs as they were (a
    # failed re-cut on 2026-10-20 had already deleted the packs, so no settlement loaded until the next re-cut).
    # Battle tiles' own lake planes (a battle scene's water_plane, up to 644 x 398 m) hang as sheets over the world's
    # ground: out of every tile group, also in worlds baked before bake_entities left them out.
    xs, n_tw = _drop_tile_water(xs)
    if n_tw:
        print(f'battle tiles: {n_tw} water planes of their battle scenes left out')
    xs, n_far, n_far_dropped = _trim_far(xs)
    if n_far:
        print(f'far stand-ins: {n_far} trimmed (no bodies; {n_far_dropped} collision-only or clutter entities left out)')
    # Old pieces are moved aside (a rename each) and deleted by a detached process: deleting ~100k piece folders in
    # place took over half an hour on Windows.
    # (R-132 M5, preview_build.py --plan: a plan leaves the module's pieces and packs alone; its new packs land in the plan's folder.)
    old = [] if PLAN[0] else [d for d in os.listdir(obj) if d.startswith(prefix)]
    if old:
        import subprocess, time
        trash = os.path.join(module_dir, f'_old_pieces_{int(time.time())}')
        os.makedirs(trash)
        for d in old:
            os.rename(os.path.join(obj, d), os.path.join(trash, d))
        if os.name == 'nt':
            subprocess.Popen(['cmd', '/c', 'rmdir', '/s', '/q', trash], creationflags=0x00000008 | 0x00000200,
                             stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        else:
            shutil.rmtree(trash)
    packs = os.path.join(module_dir, 'StreamPacks', scene_name)
    if os.path.isdir(packs):
        # (In a plan too: preview_build keeps the rmtree virtual, and the packs are appended to piece by piece -- without the clear,
        # each append began from the module's own pack and the plan held every piece twice, vc11 dry run 7.)
        shutil.rmtree(packs)
    if pack:
        os.makedirs(packs, exist_ok=PLAN[0])
    spans = _group_spans(xs)
    manifest, pieces_total = [], 0
    shell_manifest, shell_chunks = [], 0
    stubs = {}
    centres = {}
    # Each settlement's pieces are a build-cache product (World Architecture v2 part 5), keyed by its baked group's xml.
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import build_cache
    pbodies = prefab_bodies(os.path.dirname(os.path.abspath(module_dir)))
    pmeshes = prefab_meshes(os.path.dirname(os.path.abspath(module_dir))) if shell_mesh_cap > 0 else {}
    # (the shell flags are in the key: a --shell-keeps build after one without reused the cached shells of the first)
    stage = build_cache.Stage('stream_pieces', build_cache.digest(build_cache.code_of('stream_settlements.py'), lean, prefix, target, cell,
                                                                  sorted(pbodies.items()), shell_keeps, shell_mesh_cap,
                                                                  sorted(pmeshes.items())), compress=True)
    for start, end, gname in spans:
        text = xs[start:end]
        key = stage.key(gname, text)
        prod = stage.get(key)
        if prod is None:
            prod = _cut_group(text, gname, lean, prefix, target, cell, pbodies, shell_keeps, shell_mesh_cap, pmeshes)
            stage.put(key, prod, label=prod['sid'])
        sid = prod['sid']
        centres[sid] = prod['centre']
        for k_ in prod['stubs']:
            if k_ not in stubs:
                stubs[k_] = None
        if pack:
            with open(os.path.join(packs, sid + '.pack'), 'ab') as fh:
                fh.write(b''.join(f'{name}{NL}{len(data)}{NL}'.encode('utf-8') + data for name, data in prod['pieces']))
        else:
            for name, data in prod['pieces']:
                d = os.path.join(obj, name)
                os.makedirs(d, exist_ok=True)
                with open(os.path.join(d, 'scene.xscene'), 'wb') as fh:
                    fh.write(data)
        manifest += prod['manifest']
        pieces_total += len(prod['pieces'])
        # The far shell's chunks: their own SceneObj folders (read from afar, before the pack is unpacked).
        for name, data in prod.get('shell', []):
            d = os.path.join(obj, name)
            os.makedirs(d, exist_ok=True)
            with open(os.path.join(d, 'scene.xscene'), 'wb') as fh:
                fh.write(data)
        shell_manifest += prod.get('shell_manifest', [])
        shell_chunks += len(prod.get('shell', []))
    stage.report()
    # Road decals (road_decals.py: one cwe_road_decals root of ~31k road_part entities, all walked by the engine's
    # per-frame entity passes wherever the player is): each goes to its nearest settlement's pack as extra pieces
    # (group frame = identity, the decals keep their world positions), so they are in the world only while that
    # settlement is. After the settlement's own pieces: siege_layer.py reads its frame from the pack's first piece.
    replace, ngroups = {}, len(spans)
    far_decals, far_start = [], None

    def emit(owner, tag, tr_xml, items, target):
        """Writes one owner's extra pieces (items: (row, col, x, y, entity, size), sorted here); returns their count."""
        items.sort(key=lambda it: (it[0], it[1]))
        chunks, cur, n = [], [], 0
        for it in items:
            if cur and (n + it[5] > target or (it[0], it[1]) != (cur[-1][0], cur[-1][1]) and n >= target // 2):
                chunks.append(cur)
                cur, n = [], 0
            cur.append(it)
            n += it[5]
        if cur:
            chunks.append(cur)
        for k, part in enumerate(chunks):
            name = f'{prefix}{owner}{tag}__{k:04d}'
            group = f'cwe_piece_{owner}{tag}_{k:04d}'
            body = ''.join(ET.tostring(it[4], encoding='unicode') for it in part)
            xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{name}"', lean, count=1) + NL +
                   f'<game_entity name="{group}" mobility="0">{tr_xml}<children>{body}</children></game_entity>' + NL +
                   '</entities>' + NL + '</scene>' + NL)
            if pack:
                data = xml.encode('utf-8')
                with open(os.path.join(packs, owner + '.pack'), 'ab') as fh:
                    fh.write(f'{name}{NL}{len(data)}{NL}'.encode('utf-8') + data)
            else:
                d = os.path.join(obj, name)
                os.makedirs(d, exist_ok=True)
                with open(os.path.join(d, 'scene.xscene'), 'w', encoding='utf-8', newline=NL) as fh:
                    fh.write(xml)
            cx = sum(it[2] for it in part) / len(part)
            cy = sum(it[3] for it in part) / len(part)
            manifest.append(TAB.join([owner, name, group, f'{cx:.1f}', f'{cy:.1f}', str(sum(it[5] for it in part))]))
        return len(chunks)

    # Road decals (road_decals.py: one cwe_road_decals root of ~31k road_part entities, all walked by the engine's
    # per-frame entity passes wherever the player is): each goes to its nearest settlement's pack as extra pieces
    # (group frame = identity, the decals keep their world positions), so they are in the world only while that
    # settlement is. After the settlement's own pieces: siege_layer.py reads its frame from the pack's first piece.
    for start, end, gname in (_group_spans(xs, 'cwe_road_decals') if roads else []):
        root = ET.fromstring(xs[start:end])
        ch = root.find('children')
        kids = list(ch) if ch is not None else []
        ids = list(centres)
        cxy = np.array([centres[i] for i in ids], dtype=np.float64).reshape(-1, 2)
        owned, left = {}, []
        for e in kids:
            x, y = [float(v) for v in e.find('transform').get('position').split(',')[:2]]
            d2 = (cxy[:, 0] - x) ** 2 + (cxy[:, 1] - y) ** 2
            k = int(np.argmin(d2)) if len(ids) else -1
            if k < 0 or d2[k] > ROAD_REACH * ROAD_REACH:
                if tiles:
                    far_decals.append((e, x, y))
                else:
                    left.append(e)
            else:
                owned.setdefault(ids[k], []).append((int(y // ROAD_CELL), int(x // ROAD_CELL), x, y, e, 1))
        firsts = {}
        for e in kids:
            dc = e.find('components/decal_component')
            if dc is not None and dc.get('material') not in firsts:
                firsts[dc.get('material')] = e
        holder = ET.Element('game_entity')
        for e in firsts.values():
            holder.append(e)
        _prewarm_stubs(holder, stubs)                       # one stub per material: every decal's xml is unique
        ident = '<transform position="0.000, 0.000, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
        rp = sum(emit(sid_, 'r', ident, items, ROAD_TARGET) for sid_, items in owned.items())
        pieces_total += rp
        if left:
            ch[:] = left
            replace[start] = ET.tostring(root, encoding='unicode')
        else:
            replace[start] = ''
        far_start = start
        spans.append((start, end, gname))
        print(f'road decals streamed: {len(kids) - len(left) - len(far_decals)} of {len(kids)} decals -> {rp} pieces in the packs of '
              f'{len(owned)} settlements; {len(left)} left baked, {len(far_decals)} to units of their own (beyond {ROAD_REACH:.0f} m of any settlement)')
    # Battle-tile props (bake_entities.bake_tiles: ~69k entities under 651 cwe_tile_<k> roots, rocks and cliffs of the
    # native battle scenes): each tile becomes a streamed unit of its own, "tile_<k>" in the manifest with its own pack,
    # loaded and removed by NativeSettlementLoader like a settlement (its centre = its pieces' mean). The pieces keep
    # the tile group's frame. Most tile props lie 1-3 km from any settlement, too far to ride in a settlement's pack.
    # Countryside units (countryside.py: cwe_cs_<ix>_<iy>, one per 512 m cell of props on world coordinates, identity
    # frame) stream the same way, as "tile_c<ix>_<iy>": the loader takes any "tile_" id as a unit of its own.
    tiles_in, tile_ents = 0, 0
    # City district cells (city_build.py: cwe_cy_<town>_c<ix>_<iy>, one per 128 m cell in the town's frame) likewise, as
    # "city_<town>_c<ix>_<iy>" (the loader's city cells: their own stream radii; city_districts / city_districts_at).
    for start, end, gname in (_group_spans(xs, r'cwe_(?:tile_[0-9]+|cs_[0-9]+_[0-9]+|rk_[0-9]+_[0-9]+|f[nf]_[0-9]+_[0-9]+|cy_[A-Za-z0-9_]+?_c-?[0-9]+_-?[0-9]+)') if tiles else []):
        g = ET.fromstring(xs[start:end])
        _prewarm_stubs(g, stubs)
        tr = g.find('transform')
        p = [float(v) for v in tr.get('position').split(',')]
        c, s_ = math.cos(float(tr.get('rotation_euler', '0,0,0').split(',')[2])), math.sin(float(tr.get('rotation_euler', '0,0,0').split(',')[2]))
        items = []
        for e in (list(g.find('children')) if g.find('children') is not None else []):
            t = e.find('transform')
            lx, ly = ([float(v) for v in t.get('position').split(',')[:2]] if t is not None else (0.0, 0.0))
            wx, wy = p[0] + c * lx - s_ * ly, p[1] + s_ * lx + c * ly
            n = sum(1 for _ in e.iter('game_entity'))
            items.append((int(wy // TILE_CELL), int(wx // TILE_CELL), wx, wy, e, n))
            tile_ents += n
        tr.tail = None
        if items:
            unit = ('tile_' + gname[len('cwe_tile_'):] if gname.startswith('cwe_tile_') else
                    'city_' + gname[len('cwe_cy_'):] if gname.startswith('cwe_cy_') else
                    'tile_k' + gname[len('cwe_rk_'):] if gname.startswith('cwe_rk_') else
                    # the streamed flora cells (tile_flora.cells_xml): tile_fn (near kinds) and tile_ff (shrubs, trees), radii of their own
                    'tile_' + gname[len('cwe_'):] if gname.startswith(('cwe_fn_', 'cwe_ff_')) else 'tile_c' + gname[len('cwe_cs_'):])
            pieces_total += emit(unit, '', ET.tostring(tr, encoding='unicode'), items, TILE_TARGET)
        replace[start] = ''
        spans.append((start, end, gname))
        tiles_in += 1
    if tiles:
        print(f'battle tiles and countryside units streamed: {tiles_in} units, {tile_ents} entities -> packs of their own (tile_<k>, tile_c<ix>_<iy>)')
    # Road decals beyond ROAD_REACH of any settlement (the open country between settlements, now that the decals run the
    # whole network): units of their own by 512 m cell, "tile_d<ix>_<iy>", instead of staying baked in the world scene.
    if tiles and far_decals:
        ident = '<transform position="0.000, 0.000, 0.000" rotation_euler="0.000, 0.000, 0.000"/>'
        cells = {}
        for e, x, y in far_decals:
            cells.setdefault((int(x // 512.0), int(y // 512.0)), []).append((int(y // ROAD_CELL), int(x // ROAD_CELL), x, y, e, 1))
        n_ = sum(emit(f'tile_d{ix}_{iy}', '', ident, items, ROAD_TARGET) for (ix, iy), items in cells.items())
        pieces_total += n_
        replace[far_start] = ''
        print(f'road decals far from settlements streamed: {len(far_decals)} decals -> {n_} pieces in {len(cells)} units of their own (tile_d<ix>_<iy>)')
    # Water-fill planes (water_fill.py: ~40k water_plane entities under one cwe_water root): out of the scene into
    # water_planes_<scene>.tsv, created near the player by WaterStreamer (as build_native_scene.py --water-stream).
    # Without water=True a stale list goes, or the planes would be there twice.
    wtsv = os.path.join(module_dir, f'water_planes_{scene_name}.tsv')
    for start, end, gname in _group_spans(xs, 'cwe_water'):
        if not water:
            if os.path.exists(wtsv):
                os.remove(wtsv)
            break
        rows = []
        n_sheets = 0
        # A river plane is named cwe_rflow_<angle deg>_<speed cm/s>_<foam %> (rivers.flow_name): its flow goes to columns
        # 6-8 as water_fill.write_tsv writes them. Matching unnamed planes only dropped all 7,901 river planes (builds 44b, 44c).
        # A tilted sheet (--water-sloped, water_fill.xml: rotation_euler (0, pitch, yaw)) keeps its yaw and pitch in columns 9-10
        # (columns 6-8 NaN), as water_fill.write_tsv writes it: build 64's 12 sheets streamed flat, at their middle's height.
        for m in re.finditer(r'<game_entity(?: name="cwe_rflow_(\d+)_(\d+)_(\d+)")? prefab="water_plane"><transform position="([^"]+)"'
                             r'(?: rotation_euler="([^"]+)")?[^>]*? scale="([^"]+)"', xs[start:end]):
            x, y, z = (float(v) for v in m.group(4).split(','))
            sx, sy = (float(v) for v in m.group(6).split(',')[:2])
            row = TAB.join(f'{v:.3f}' for v in (x, y, z, sx, sy))
            rot = [float(v) for v in m.group(5).split(',')] if m.group(5) else [0.0, 0.0, 0.0]
            if m.group(1) is not None:
                row += f'{TAB}{float(m.group(1)):.1f}{TAB}{int(m.group(2)) / 100:.3f}{TAB}{int(m.group(3)) / 100:.3f}'
            elif abs(rot[1]) > 1e-6:
                row += f'{TAB}NaN{TAB}NaN{TAB}NaN{TAB}{rot[2]:.5f}{TAB}{rot[1]:.5f}'
                n_sheets += 1
            rows.append(row)
        n_in = len(re.findall(r'prefab="water_plane"', xs[start:end]))
        if n_in != len(rows):
            print(f'WARNING water planes streamed: {n_in - len(rows)} of {n_in} water_plane entities not matched (left out)')
        with open(wtsv, 'w', encoding='utf-8', newline=NL) as fh:
            fh.write(NL.join(rows) + NL)
        replace[start] = ''
        spans.append((start, end, gname))
        print(f'water planes streamed: {len(rows)} planes ({n_sheets} tilted sheets) -> {os.path.basename(wtsv)}')
    spans.sort()
    with open(os.path.join(module_dir, f'native_stream_{scene_name}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(NL.join(manifest) + NL)
    with open(os.path.join(module_dir, f'native_far_shells_{scene_name}.tsv'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write('# settlement scene group x y entities (stream_settlements.py far shells)' + NL + NL.join(shell_manifest) + NL)
    print(f'far shells: {len(set(r.split(TAB)[0] for r in shell_manifest))} towns and castles, {shell_chunks} chunks '
          f'({sum(int(r.split(TAB)[5]) for r in shell_manifest)} xml entities)')
    # The prewarm scene: every stub under one group, all at one point far below the world.
    pw = f'{prefix}prewarm'
    body = ''.join(f'<game_entity name="cwe_pw_{i}"{"".join(f" {k}=\"{v}\"" for k, v in s.attrib.items())}>'
                   f'<transform position="0.000, 0.000, -2000.000" />' + ''.join(ET.tostring(c, encoding='unicode') for c in s) +
                   '</game_entity>' for i, s in enumerate(ET.fromstring(k_) for k_ in stubs))
    xml = (re.sub(r'<scene name="[^"]+"', f'<scene name="{pw}"', lean, count=1) + NL +
           f'<game_entity name="cwe_prewarm" mobility="0"><transform position="0.000, 0.000, 0.000" /><children>{body}</children></game_entity>' + NL +
           '</entities>' + NL + '</scene>' + NL)
    os.makedirs(os.path.join(obj, pw), exist_ok=True)
    with open(os.path.join(obj, pw, 'scene.xscene'), 'w', encoding='utf-8', newline=NL) as fh:
        fh.write(xml)
    print(f'prewarm scene: {len(stubs)} distinct resource entities')
    out, last = [], 0
    for start, end, _ in spans:
        out.append(xs[last:start])
        out.append(replace.get(start, ''))
        last = end
    out.append(xs[last:])
    print(f'settlements streamed: {ngroups} groups -> {pieces_total} piece scenes (~{target} xml entities each)'
          f'{" in " + str(len(os.listdir(packs))) + " pack files" if pack else ""}, '
          f'world scene xml {len(xs) / 1e6:.0f} -> {sum(len(x) for x in out) / 1e6:.0f} MB')
    return ''.join(out)


if __name__ == '__main__':
    # Re-cut an already built world scene in place:
    # python -I stream_settlements.py <module_dir> <scene> [target] [--pack] [--road-stream] [--tile-stream] [--water-stream]
    import sys
    args = [x for x in sys.argv[1:] if not x.startswith('--')]
    mod, scene = args[0], args[1]
    tgt = int(args[2]) if len(args) > 2 else 12
    path = os.path.join(mod, 'SceneObj', scene, 'scene.xscene')
    text = open(path, encoding='utf-8').read()
    if not os.path.exists(path + '.baked'):
        shutil.copyfile(path, path + '.baked')
    text = open(path + '.baked', encoding='utf-8').read()
    out = stream_out(text, scene, mod, tgt, pack='--pack' in sys.argv, roads='--road-stream' in sys.argv,
                     tiles='--tile-stream' in sys.argv, water='--water-stream' in sys.argv,
                     shell_keeps='--shell-keeps' in sys.argv,
                     shell_mesh_cap=next((int(x.split('=', 1)[1]) for x in sys.argv if x.startswith('--shell-mesh-cap=')), 0))
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(out)
