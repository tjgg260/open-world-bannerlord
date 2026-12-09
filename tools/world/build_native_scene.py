"""Native giant-scene builder: writes a real Bannerlord scene (scene.xscene + terrain.bin + navmesh/flora) whose
terrain is a large square of the stitched Calradia world, so the engine's own terrain renderer, layer blending,
grass/flora and LOD handle it (instead of our runtime terrain meshes).

Template: an existing battle scene supplies scene.xscene (layers, atmosphere, outer mesh), ground-layer weights,
physics materials, navmesh and flora. Terrain format: see tools/navmesh/terrain_bin.py.

Usage: python -I build_native_scene.py <module_dir> <scene_name> [--nodes 40] [--center-x 4240 --center-y 4240]
       [--template battle_terrain_001]
"""
import argparse, io, math, os, re, shutil, struct, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
sys.path.insert(0, HERE)
import terrain_bin as tb  # noqa: E402
import nmg, rnm, gen_tile, grid_mesh  # noqa: E402

VERTS = 65            # vertices per node side; replaced by the template's node resolution at run time
NL = chr(10)


def png_bytes(img):
    buf = io.BytesIO()
    img.save(buf, format='PNG')
    data = buf.getvalue()
    return struct.pack('<I', len(data)) + data


ROAD_LAYER = 'yol'
MEADOW_LAYER = 'cwe_meadow'
REPLACED_LAYER = 'grass_stone'
STATIC_SPECIAL_BASE = 10000    # settlement k's gate passage faces get ids BASE + 50 k + 3..49 (100000+ read as 0 faces)


SIEGE_NAV_BASE = 2000000   # settlement k's baked siege-layer faces: ids BASE + 100 k + local (native_siege_nav_<scene>.tsv)
NAV_VAR = re.compile(r'navmesh|navigationmesh', re.I)


def siege_nav_ids(scene, scene_obj_dirs, sid=None):
    """{authored face id: inside?} of a town or castle scene's siege-layer faces, as siege_layer.py exports them
    (--nav walls): each ladder's OnWallNavMeshId and every WallSegment navmesh variable but the intact ground strips
    (baked as plain faces), in the siege variant; CastleGate ids are the gate passages. Inside the castle by the
    variable's own name (..._Inside_...): ids ending in 1 also name ground outside breachable walls."""
    import bake_entities
    import settlements as stl
    import xml.etree.ElementTree as ET
    bits, roots = bake_entities.scene_roots(scene, scene_obj_dirs)
    siege = stl.variant_filter(bits, stl.variant_for(sid, 'siege')) if bits else (lambda m: True)   # (its own wall level)
    out = {}
    for text in roots:
        if 'avMesh' not in text and 'avmesh' not in text:
            continue
        e = ET.fromstring(text)
        if not siege(bake_entities._mask(e, bits)):
            continue
        for sc in e.iter('script'):
            name = sc.get('name')
            if name == 'CastleGate':
                continue
            for v in sc.iter('variable'):
                vn, val = v.get('name', ''), v.get('value', '')
                if not NAV_VAR.search(vn) or not val.lstrip('-').isdigit() or int(val) < 100:
                    continue
                if vn == 'OnWallNavMeshId' or (name == 'WallSegment' and not vn.startswith('_properGround')):
                    out[int(val)] = out.get(int(val), False) or 'inside' in vn.lower()
    return out


def siege_locals(ids):
    """Local slot (1..99) in a settlement's id block per authored id: 'inside' ids on slots ending in 1 (the block
    starts at a multiple of 100, so the baked id keeps native's id % 10 == 1 test), the others on the rest."""
    ins, outs = list(range(1, 100, 10)), [k for k in range(2, 100) if k % 10 != 1]
    out = {}
    for aid in sorted(ids):
        pool = ins if ids[aid] else outs
        if not pool:
            pool = outs or ins
        out[aid] = pool.pop(0)
    return out


def wall_ground_ids(scene, scene_obj_dirs):
    """The face ids of a settlement scene's WallSegment ground strips (intact state, inside and outside the wall)."""
    import bake_entities
    out = set()
    for text in bake_entities.scene_roots(scene, scene_obj_dirs)[1]:
        if 'WallSegment' in text:
            for m in re.finditer(r'<variable name="_properGround(?:Outside|Inside)NavmeshID" value="(-?\d+)"', text):
                if int(m.group(1)) >= 100:
                    out.add(int(m.group(1)))
    return out


class AxisGrid:
    """np.meshgrid(xs, ys)'s x (axis=1) or y (axis=0) array, made only for the window asked for: g[i0:i1, j0:j1] holds
    the same float64 values as the full grid's slice (BIGGER_MAP_PLAN step 1: the full pair is 2 x 8 B a vertex, 2.1 GB at
    1.5x with 513-vertex nodes, and it is only read round each settlement). From claude/bigger-map 37b9a128."""

    def __init__(self, xs, ys, axis):
        self.xs, self.ys, self.axis = np.asarray(xs), np.asarray(ys), axis
        self.shape = (len(self.ys), len(self.xs))

    def __getitem__(self, key):
        si, sj = key
        x, y = self.xs[sj], self.ys[si]
        X, Y = np.meshgrid(x, y)
        return X if self.axis == 1 else Y


def river_water_grids(river_water, kind, Wl, wl_fill, wl_riv):
    """The grids main()'s river_water reads ([] when there is none), for a build-cache product that probes it
    (nav_obstacles' flora plan); None when it is a kind this doesn't know (no cache then)."""
    if river_water is None:
        return []
    if kind == 'planned':
        return [Wl]
    if kind == 'fill':
        return [wl_fill] + ([wl_riv] if wl_riv is not None else [])
    return None


def flora_grids_(sp, H, fine_g, river_water, kind, Wl, wl_fill, wl_riv):
    """flora_cells.build's cache keys: the ground grids and every grid the trees' water test reads (D134: the fill's level too,
    which carries the ribbons). None (no cache) when the water is of a kind river_water_grids doesn't know."""
    wg = river_water_grids(river_water, kind, Wl, wl_fill, wl_riv)
    if wg is None:
        return None
    return (sp, [H, fine_g], wg or None)


def grid_lookups(navm, nq):
    """The grid navmesh's vertex at a grid point, edge between two vertices, and faces per edge."""
    if hasattr(navm, 'vertex_at'):
        # The array grid (grid_mesh.GridMesh): its own index arrays, not whole-map dicts (BIGGER_MAP_PLAN step 1).
        return (lambda ij: navm.vertex_at(*ij)), navm.edge_between, navm.edge_face_counts()
    vidx = {(int(round(x / nq)), int(round(y / nq))): k for k, (x, y, z) in enumerate(navm.vertices)}
    eidx = {(min(e[1], e[2]), max(e[1], e[2])): k for k, e in enumerate(navm.edges)}
    ecount = np.bincount([e for f in navm.faces for e in f['edges']], minlength=len(navm.edges))
    return vidx.get, (lambda a_, b_: eidx.get((min(a_, b_), max(a_, b_)))), ecount


def grid_maps(t, cx0, cy0, NH, nq, vget, eget, ecount):
    """Vertex and edge maps of the grid round a disc (t.world, t.radius) for settlement_nav.build(target=...): its
    bridge then reuses the grid's own hole-edge vertices and edges."""
    H, W = NH.shape
    r = int((t.radius + 14 * nq) / nq) + 1   # settlement_nav.build looks for hole edges up to radius + 12 quads
    ci, cj = int((t.world[0] - cx0) / nq), int((t.world[1] - cy0) / nq)
    key = lambda i, j: ('p', round(i * nq, 3), round(j * nq, 3), round(float(NH[j, i]), 3))
    vmap, emap, counts = {}, {}, {}
    for j in range(max(0, cj - r), min(H, cj + r + 1)):
        for i in range(max(0, ci - r), min(W, ci + r + 1)):
            a_ = vget((i, j))
            if a_ is None:
                continue
            vmap[key(i, j)] = a_
            for i2, j2 in ((i + 1, j), (i, j + 1)):
                b_ = vget((i2, j2))
                k = eget(a_, b_) if b_ is not None else None
                if k is not None:
                    ek = tuple(sorted((key(i, j), key(i2, j2))))
                    emap[ek] = k
                    counts[ek] = int(ecount[k])
    return vmap, emap, counts


def bake_obstacle_navmesh(navm, obstacles, cx0, cy0, NH, nq, ground, walkable=None):
    """Each building's fine cells and transition fans (wild_build.bake), joined to the grid's own edges."""
    import settlement_nav
    import wild_build
    if not obstacles:
        return
    vget, eget, ecount = grid_lookups(navm, nq)
    n, cells, fans = wild_build.bake(navm, obstacles, NH, nq, ground, lambda o: grid_maps(o, cx0, cy0, NH, nq, vget, eget, ecount),
                                     settlement_nav._add_face, settlement_nav._cw, walkable=walkable)
    print(f'building navmesh: {len(obstacles)} buildings, {n} faces baked ({cells} fine cells, {fans} transition triangles)')


def bake_settlement_navmesh(M, scene_name, navm, towns, cx0, cy0, NH, nq, dry, scene_obj_dirs=(), bake_siege_nav=False, grid_quads=None):
    """Every settlement's navmesh baked into the scene's static navmesh (runtime-imported navmesh is only routable
    after a 'connected' attach that costs minutes): its authored faces (face id 0, like the grid), its scripted faces
    under unique static ids, and the bridge strip, whose grid-side edges ARE the grid's hole edges. Writes the index
    native_settlement_nav_<scene>.tsv (id, no pieces, 0, static:<face id>=<authored id>,..., gates)."""
    import settlement_nav
    import settlements as stl
    import build_cache
    import nav_products as npd
    import port_nav
    vget, eget, ecount = grid_lookups(navm, nq)
    pre = os.path.join(M, 'NavMeshPrefabs')
    for f in os.listdir(pre):
        if f.startswith(('cwe_s_', 'cwe_b_')):
            os.remove(os.path.join(pre, f))
    lines, faces0, kept_ids, held = [], len(navm.faces), 0, []
    # What earlier settlements' bridges changed on the grid -- vertices, edges and faces on grid edges -- carried on:
    # neighbours (a town and its port, 2026-10-21) can share a grid hole edge, and each fresh from the grid gave it a
    # third face (build 28 crashed at load in the engine's navmesh merge, Native+0x3FFFC9).
    carry = npd.Carry()
    unjoined = []   # settlements whose bridge reached no grid edge: an island in the navmesh
    fallbacks = []  # settlements with no hole loop round them: their strip (settlement_nav's fallback) in figures
    H, W = NH.shape
    # Each settlement's contribution is a product of the build cache (World Architecture v2 part 5): the same scene,
    # placement, grid round it and neighbours' changes there give the same faces, replayed instead of rebuilt.
    cacheable = hasattr(navm, 'gv') and not bake_siege_nav
    stage = build_cache.Stage('settlement_nav', build_cache.digest(build_cache.code_of(
        'settlement_nav.py', 'port_nav.py', 'nav_products.py', os.path.join(HERE, '..', 'navmesh', 'grid_mesh.py'),
        fn=(bake_settlement_navmesh, bake_one_settlement, grid_maps, wall_ground_ids, stl.walled_interior_faces, stl._interior_region,
            stl._scene_nav, stl.variant_filter, stl.raid_bits, stl.raid_nav_keep, stl.stacked_alternatives)), stl.SIEGE_VARIANT, stl.MODES,
        stl.RAID_LEVELS, stl.RAID_NAV, STATIC_SPECIAL_BASE))
    blocks = id_blocks([t.id for t in towns])
    for n, t in enumerate(towns):
        if t._nav_scene is None:   # no authored navmesh (t.nav is None), without loading one
            continue
        n = blocks[t.id]
        base = STATIC_SPECIAL_BASE + n * settlement_nav.ID_BLOCK
        r_ = int((t.radius + 14 * nq) / nq) + 1   # grid_maps' window
        ci_, cj_ = int((t.world[0] - cx0) / nq), int((t.world[1] - cy0) / nq)
        j0_, j1_, i0_, i1_ = max(0, cj_ - r_), min(H, cj_ + r_ + 2), max(0, ci_ - r_), min(W, ci_ + r_ + 2)
        sub = carry.within(i0_ * nq, j0_ * nq, (i1_ - 1) * nq, (j1_ - 1) * nq)
        key = stage.key(t.id, stl.variant_for(t.id, 'siege'), t.kind, t.scene, t.scene_stamp, base, t.world, t.center, t.theta, t.R, float(t.dz), float(t.radius),
                        t.gate_ids, t.people, cx0, cy0, nq, port_nav.SEA, NH[j0_:j1_, i0_:i1_],
                        grid_quads[max(0, j0_ - 1):j1_, max(0, i0_ - 1):i1_] if grid_quads is not None else dry[j0_:j1_, i0_:i1_], sub,
                        port_nav.LAKE[0][j0_:j1_, i0_:i1_] if port_nav.LAKE is not None else None)
        prod = stage.get(key) if cacheable else None
        ids_ = npd.resolve(navm, prod, carry, nq) if prod is not None and 'skip' not in prod else None
        if prod is not None and (ids_ is not None or 'skip' in prod):
            if 'skip' not in prod:
                npd.replay(navm, prod, ids_, carry)
            st_ = prod['stats']
        else:
            st_, prod = bake_one_settlement(t, n, base, navm, cx0, cy0, NH, nq, dry, scene_obj_dirs, bake_siege_nav, grid_quads,
                                            vget, eget, ecount, carry, cacheable)
            if cacheable and prod is not None:
                stage.put(key, prod, label=t.id)
        if st_ is None:
            continue
        if st_.get('arc'):
            fallbacks.append(f"{t.id} {st_['arc']} grid {st_.get('grid_sides')}/{st_.get('joined_edges')} town {st_.get('joined_town')} "
                             f"bridge {st_.get('bridge_faces')} rejected {st_.get('rejected')}")
        if not st_.get('joined_edges'):
            # (loops: town loop and hole loop sizes, town loops, grid loops, grid loops round the centre -- 0 means the
            # per-2-degree fallback --, their median radii; then the strip's sides on grid hole edges and its rejects)
            unjoined.append(f"{t.id} ({t.kind}: inner {st_['inner_edges']}, outer {st_['outer_edges']}, bridge {st_['bridge_faces']}, "
                            f"loops {st_.get('loops')}, grid sides {st_.get('grid_sides')}, rejected {st_.get('rejected')})")
        sp = st_['specials'].get('all', {})
        kept_ids += st_['kept_ids']
        lines.append(f"{t.id}\t\t0\tstatic:" + ','.join(f'{base + lo}={au}' for lo, au in sorted(sp.items())) +
                     '\t' + ','.join(f'{x}/{y}' for x, y in t.gate_ids))
        if st_.get('held'):
            held.append(st_['held'])
    stage.report()
    if stl.STACKED:
        raise SystemExit(f'SETTLEMENT NAVMESH STACKED in {len(stl.STACKED)} scenes (alternative navmeshes baked one over the other, '
                         f'R-140; settlements.variant_filter / raid_nav_keep must keep one): ' + '; '.join(stl.STACKED))
    navm._edge_faces, navm._face_keys = {}, set()
    # Siege layers (sieges Q3, 2026-10-16): each town's and castle's siege-layer faces -- ladders, wall walk, breach
    # rubble -- go into the static navmesh as one contiguous block at its very end (attaching them at siege start
    # re-flooded the whole map's islands: 11-13 s frames), welded to the settlement's own faces through its vertex and
    # edge maps exactly as the authored navmesh joins them, under per-settlement ids. The runtime (BakedSiegeNav)
    # switches them off as the settlement comes near, through NavmeshImportPatch's block fast path.
    siege_lines, siege_faces, siege_skipped = [], 0, 0
    for n, t, vmap, emap, counts, fkeys, deferred, layer in held:
        lo = SIEGE_NAV_BASE + 100 * n
        loc = siege_locals(layer)
        navm._edge_faces, navm._face_keys = counts, fkeys
        first, added, present = len(navm.faces), 0, set()
        for pts, ints, keys in deferred:
            aid = ints[2]
            ints[2] = lo + loc[aid]
            ints[4] = -1
            if settlement_nav._add_face(navm, pts, vmap, emap, tuple(ints), keys=keys):
                added += 1
                present.add(aid)
            else:
                siege_skipped += 1
        siege_faces += added
        siege_lines.append(f"{t.id}\t{lo}\t{lo + 99}\t{first}\t{added}\t" + ','.join(f'{a}={lo + loc[a]}' for a in sorted(present)))
    del navm._edge_faces, navm._face_keys
    with open(os.path.join(M, f'native_siege_nav_{scene_name}.tsv'), 'w', encoding='utf-8') as fh:
        fh.write(NL.join(siege_lines) + NL)
    print(f'siege-layer navmesh baked: {siege_faces} faces for {len(siege_lines)} settlements in blocks at the navmesh end '
          f'({siege_skipped} skipped by the edge / duplicate guards) -> native_siege_nav_{scene_name}.tsv')
    with open(os.path.join(M, f'native_settlement_nav_{scene_name}.tsv'), 'w', encoding='utf-8') as fh:
        fh.write(NL.join(lines) + NL)
    print(f'settlement navmesh baked into the scene: {len(navm.faces) - faces0} faces for {len(lines)} settlements; '
          f'{kept_ids} keep their authored inside-the-castle id (id % 10 == 1)')
    if fallbacks:
        print(f'settlement strips without a hole loop ({len(fallbacks)}; [arc|full, span deg, town run, hole run]): ' + '; '.join(fallbacks))
    if unjoined:
        print(f'SETTLEMENT NAVMESH NOT JOINED to the grid ({len(unjoined)}): ' + ', '.join(unjoined))
    else:
        print('settlement navmesh: every settlement joined to the grid')


ID_BLOCKS = (100000 - STATIC_SPECIAL_BASE) // 50   # id blocks below 100000 (ids from 100000 read as 0 faces)


def id_blocks(ids):
    """Each settlement's id block (its static face ids are STATIC_SPECIAL_BASE + 50 k + 3..49, its baked siege ids
    SIEGE_NAV_BASE + 100 k): from a hash of its id, probing on in id order where two meet -- so adding or dropping a
    settlement leaves the others' ids (and their build-cache products) as they were, unlike a position in the list."""
    import hashlib
    taken, out = set(), {}
    for sid in sorted(set(ids)):
        k = int(hashlib.md5(sid.encode('utf-8')).hexdigest()[:8], 16) % ID_BLOCKS
        while k in taken:
            k = (k + 1) % ID_BLOCKS
        taken.add(k)
        out[sid] = k
    return out


def bake_one_settlement(t, n, base, navm, cx0, cy0, NH, nq, dry, scene_obj_dirs, bake_siege_nav, grid_quads, vget, eget, ecount,
                        carry, cacheable):
    """One settlement's authored faces and bridge strip baked into navm (bake_settlement_navmesh): (stats, product for
    the build cache or None). stats None: nothing baked (no navmesh)."""
    import settlement_nav
    import settlements as stl
    import nav_products as npd
    if t.nav is None:
        return None, dict(skip=True, stats=None)
    vmap, emap, counts = grid_maps(t, cx0, cy0, NH, nq, vget, eget, ecount)
    fresh_v, fresh_e, counts0 = set(vmap), set(emap), dict(counts)   # the grid's own, for the carry
    H, W = NH.shape
    r_ = int((t.radius + 14 * nq) / nq) + 1
    ci_, cj_ = int((t.world[0] - cx0) / nq), int((t.world[1] - cy0) / nq)
    j0_, j1_, i0_, i1_ = max(0, cj_ - r_), min(H, cj_ + r_ + 2), max(0, ci_ - r_), min(W, ci_ + r_ + 2)
    cv, ce, cn = carry.within(i0_ * nq, j0_ * nq, (i1_ - 1) * nq, (j1_ - 1) * nq)
    vmap.update(cv); emap.update(ce)
    counts.update(cn)
    vseed, eseed = (dict(vmap), dict(emap)) if cacheable else (None, None)
    before = npd.mark(navm)
    navm._edge_faces, navm._face_keys = counts, set()   # settlement_nav._add_face's degenerate/duplicate guards
    # Only the gate passage faces stay scripted (enabled = gate open, the default, so nothing is switched at
    # mission start; each SetAbilityOfFacesWithId scans every face of the scene). Ladder / siege-tower faces and
    # the faces that exist only while a gate is shut are left out until siege engines exist.
    passage = {x for x, _ in t.gate_ids}
    # Authored "inside the castle" faces (id % 10 == 1, what native siege AI and Formation counts look for) keep
    # their id; the other authored faces and the bridge are 0, the scripted gate passages unique static ids.
    # Each wall segment's intact ground strips (inside and outside) are scripted faces too; left out, the ground
    # beside breachable walls was a hole in peacetime. They are baked as plain faces (the siege layer carries the
    # wall walk and the breach rubble; siege_layer.py leaves these out).
    grounds = wall_ground_ids(t.scene, scene_obj_dirs)
    # "Inside the castle" ids (id % 10 == 1) only on the walled interior's faces: authored faces just outside the
    # walls carry them too, and native siege AI then counted attackers at a ladder's foot as inside (sieges round 2).
    inside = stl.walled_interior_faces(t.nav, passage, getattr(t, 'people', [])) if passage else None
    layer = siege_nav_ids(t.scene, scene_obj_dirs, t.id) if bake_siege_nav and t.kind in ('town', 'castle') else {}
    _, _, st_ = settlement_nav.build(t, nmg, cx0, cy0, NH, nq, dry, priority=passage, keep_only=passage, plain=grounds, defer=set(layer),
                                     target=(navm, vmap, emap), ids=lambda g, base=base: 0 if g in (1, 2) else base + g,
                                     keep_authored=lambda a, f, inside=inside: a % 10 == 1 and (inside is None or tuple(f['verts']) in inside),
                                     grid_quads=grid_quads)
    if st_['deferred']:
        st_['held'] = (n, t, vmap, emap, navm._edge_faces, navm._face_keys, st_['deferred'], layer)
    prod = npd.capture(navm, before, vseed, eseed, vmap, emap, navm._edge_faces, counts0) if cacheable and not st_['deferred'] else None
    # The carry: what this settlement's bridge changed on the grid, for the settlements after it.
    for k_, v_ in vmap.items():
        if npd._is_p(k_) and k_ not in fresh_v:
            carry.set_v(k_, v_)
    for ek_, ei_ in emap.items():
        if npd._is_pp(ek_) and ek_ not in fresh_e:
            carry.set_e(ek_, ei_)
    for ek_, c_ in navm._edge_faces.items():
        if npd._is_pp(ek_) and c_ != counts0.get(ek_):
            carry.set_n(ek_, c_)
    if prod is not None:
        prod['stats'] = {k: v for k, v in st_.items() if k not in ('deferred', 'held')}
    return st_, prod


def navmesh_checks(raw, n_edges, towns, cx0, cy0, quad=32.0):
    """The world navmesh's checks as soon as it is built (gate_scan's; the gates step runs them again at the end): edge
    integrity and the island census. A fault stops the build here (exit 1), minutes in instead of after the long steps
    (build 28's three-face edges crashed every load and were found only at load)."""
    import gate_scan
    m = gate_scan.Mesh(raw)
    rows = [(t.id, t.kind, round(float(t.world[0] - cx0), 2), round(float(t.world[1] - cy0), 2), round(float(t.radius), 1)) for t in towns]
    bad = gate_scan.integrity(m, ne=n_edges)
    islanded = gate_scan.island_census(m, rows, quad)
    if bad or islanded:
        print('NAVMESH CHECKS FAILED: the build stops here (the wrapper puts the previous world back)')
        sys.exit(1)


def watch_sight_step(a, M, H, sp, cx0, cy0, plan_only=False):
    """R-156 4b (--watch-sight): the watch chain by line of sight, on the coarse heights as this build leaves them. It reads the scene's
    native_settlements and (window metres) wilderness sites, so it runs after both are written; called before the settlements table
    exists it stops the build (12-02: at the terrain step a fresh scene crashed in watch_sight). A plan-only run skips it then."""
    if not a.watch_sight:
        return False
    if not (a.wilderness and (cx0 or cy0)):
        print('watch sight (R-156 4b): skipped (needs --wilderness on a window build)')
        return False
    if not os.path.exists(os.path.join(M, f'native_settlements_{a.scene_name}.tsv')):
        if plan_only:
            print('watch sight (R-156 4b): skipped in a plan-only run (no settlements table for this scene yet)')
            return False
        raise SystemExit(f'watch sight (R-156 4b): native_settlements_{a.scene_name}.tsv is not written yet: called out of order')
    import watch_sight
    watch_sight.run(M, a.scene_name, ground=(H, sp))
    return True


def write_settlement_props(M, scene_name, towns, cx0, cy0, size):
    """Settlement entities for NativeSettlementLoader (C#): kind, name, x, y, z (scene coords), s, f, u, body."""
    import settlements as stl
    import build_cache
    # Each settlement's rows are a build-cache product (World Architecture v2 part 5): its scene's props and placement.
    stage = build_cache.Stage('settlement_props', build_cache.digest(build_cache.code_of(fn=(write_settlement_props, stl.entity_rows)),
                                                                     stl.backdrop_key(), stl.VARIANT, stl.SIEGE_VARIANT, stl.MODES),
                              compress=True)
    rows = []
    for t in towns:
        key = stage.key(t.id, stl.variant_for(t.id), t.kind, t.scene, t.scene_stamp, float(t.theta), t.R, t.world, t.center, float(t.radius),
                        float(getattr(t, 'outer', t.radius)), getattr(t, 'outer_dir', None), float(t.dz), cx0, cy0, size)
        mine = stage.get(key)
        if mine is None:
            mine = []
            for r in stl.entity_rows(t, cx0, cy0, size):
                f = r.split('	')
                f[2] = f'{float(f[2]) - cx0:.3f}'; f[3] = f'{float(f[3]) - cy0:.3f}'
                while len(f) < 15:
                    f.append('')
                variant = f[15] if len(f) > 15 else 'cs'
                f = f[:15] + [t.id, variant]  # column 16: owning settlement (distance streaming); 17: c/s/cs peace/siege
                mine.append('	'.join(f))
            stage.put(key, mine, label=t.id)
        rows += mine
    stage.report()
    path = os.path.join(M, f'native_props_{scene_name}.tsv')
    with open(path, 'w', encoding='utf-8') as fh:
        fh.write(NL.join(rows) + NL)
    with open(os.path.join(M, f'native_settlements_{scene_name}.tsv'), 'w', encoding='utf-8') as fh:
        for t in towns:
            fh.write(f'{t.id}	{t.kind}	{t.world[0] - cx0:.2f}	{t.world[1] - cy0:.2f}	{t.gate_world[0] - cx0:.2f}	{t.gate_world[1] - cy0:.2f}	{t.radius:.1f}	{getattr(t, "outer", t.radius):.1f}' + NL)   # 8: own native ground reach
    print(f'settlement props: {len(rows)} entities -> {path}')


SCENE_LOOK = ('fog_start_distance', 'scene_fog_falloff_offset', 'enforced_color_grade', 'wind', 'north_angle')


def scene_look(scene, scene_obj_dirs):
    """A native scene's look properties (its scene.xscene head): fog start, fog falloff offset, enforced colour grade,
    wind (x, y), north angle; '' where absent."""
    p = next((os.path.join(d, scene, 'scene.xscene') for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'scene.xscene'))), None)
    head = open(p, encoding='utf-8', errors='replace').read(16384) if p else ''
    head = head[:head.find('<entities')] if '<entities' in head else head
    v = {k: (re.search(r'<property name="' + k + r'" value="([^"]*)"', head) or [None, ''])[1] for k in SCENE_LOOK}
    wind = [w.strip() for w in v['wind'].split(',')] if v['wind'] else ['', '']
    return [v['fog_start_distance'], v['scene_fog_falloff_offset'], v['enforced_color_grade'], wind[0], wind[1] if len(wind) > 1 else '',
            v['north_angle']]


def add_scene_look(M, scene_name, towns, scene_obj_dirs):
    """Columns 9-16 of native_settlements_<world>.tsv for the light session (S2, SceneLook.cs FromRow): the native
    scene's name, fog_start_distance, scene_fog_falloff_offset, enforced_color_grade, wind x, wind y, north_angle, and
    the level offset dz (world z - native scene z; the cloud shadow's height fade, SkyLevers.CloudShadows.TownHeights).
    A pass of its own after write_settlement_props, so that stage's cache keys stay as they are."""
    p = os.path.join(M, f'native_settlements_{scene_name}.tsv')
    rows = [l.rstrip(NL).split(chr(9)) for l in open(p, encoding='utf-8') if l.strip()]
    scenes = {t.id: t.scene for t in towns}
    dzs = {t.id: f'{float(t.dz):.3f}' for t in towns if getattr(t, 'dz', None) is not None}
    with open(p, 'w', encoding='utf-8') as fh:
        for f in rows:
            sc = scenes.get(f[0], '')
            fh.write(chr(9).join(f[:8] + [sc] + (scene_look(sc, scene_obj_dirs) if sc else [''] * 6) + [dzs.get(f[0], '')]) + NL)


def fix_scene_extents(xs, size, H, sp, spawn_x, spawn_y, flora_rect=None):
    """Template leftovers in scene.xscene that must cover our terrain: the flora placement rectangle, the physics
    world bounds, and the battle spawn paths (moved with the spawn area onto our land, points rested on the ground;
    the template's barrier paths are dropped)."""
    r = flora_rect or (0.0, 0.0, size, size)   # grass grows within this rect + half its view distance (non-tree kinds)
    xs = re.sub(r'<flora_bounding_rect min="[^"]*" max="[^"]*"/>', f'<flora_bounding_rect min="{r[0]:.3f}, {r[1]:.3f}" max="{r[2]:.3f}, {r[3]:.3f}"/>', xs, count=1)
    xs = re.sub(r'(<property name="physics_world_min" value=")[^"]*', r'\g<1>-200.000, -200.000', xs, count=1)
    xs = re.sub(r'(<property name="physics_world_max_" value=")[^"]*', rf'\g<1>{size + 200:.3f}, {size + 200:.3f}', xs, count=1)
    start = xs.find('<Paths>')
    if start < 0:
        return xs
    end = xs.find('</Paths>', start)
    seg = xs[start:end]
    pts = [tuple(map(float, m.group(1).split(','))) for m in re.finditer(r'<path name="spawn_path[^"]*".*?<point position="([^"]+)"', seg, re.S)]
    if not pts:
        return xs
    ox = sum(p[0] for p in pts) / len(pts); oy = sum(p[1] for p in pts) / len(pts)
    dx, dy = spawn_x - ox, spawn_y - oy
    nv = H.shape[0]

    def ground(x, y):
        return float(H[min(nv - 1, max(0, int(y / sp))), min(nv - 1, max(0, int(x / sp)))])

    def move_point(m):
        body = m.group(0)
        x, y, z = map(float, re.search(r'<point position="([^"]+)"', body).group(1).split(','))
        nx, ny = x + dx, y + dy
        nz = ground(nx, ny) + 0.5
        dz = nz - z

        def shift(mm):
            px, py, pz = map(float, mm.group(2).split(','))
            return f'{mm.group(1)}{px + dx:.3f}, {py + dy:.3f}, {pz + dz:.3f}"'
        return re.sub(r'((?:<point|<first_tangent|<second_tangent) position=")([^"]+)"', shift, body)
    paths = re.findall(r'<path name="[^"]*".*?</path>', seg, re.S)
    kept = []
    for p in paths:
        name = re.match(r'<path name="([^"]*)"', p).group(1)
        if name.startswith('barrier'):
            continue
        kept.append(re.sub(r'<point position=.*?</point>', move_point, p, flags=re.S))
    print(f'paths: kept {len(kept)} of {len(paths)}, spawn area moved by ({dx:.0f}, {dy:.0f})')
    return xs[:start] + '<Paths>\n\t\t' + '\n\t\t'.join(kept) + '\n\t' + xs[end:]


KEEP_ENTITY = re.compile(r'^(sp_|water_plane|envmap|local_envmap|.*_sound$|Tactical)')


def strip_template_entities(xs):
    """Drop the template's top-level entities that belong to its own terrain (cliffs, border mountains, barriers,
    boundary markers); keep spawn sets, water, env probes, ambient sound and tactical markers."""
    start = xs.find('<entities>')
    end = xs.rfind('</entities>')
    if start < 0 or end < 0:
        return xs
    body = xs[start + len('<entities>'):end]
    kept, removed, depth, i, cur = [], 0, 0, 0, None
    pos = 0
    for m in re.finditer(r'<game_entity\b[^>]*?(/?)>|</game_entity>', body):
        tag = m.group(0)
        if tag.startswith('</'):
            depth -= 1
            if depth == 0:
                kept.append((cur, body[cur_start:m.end()]))
        elif m.group(1) == '/':
            if depth == 0:
                kept.append((tag, tag))
        else:
            if depth == 0:
                cur, cur_start = tag, m.start()
            depth += 1
    out = []
    for head, text in kept:
        name = re.search(r'\bname="([^"]*)"', head)
        prefab = re.search(r'\bprefab="([^"]*)"', head)
        key = (prefab.group(1) if prefab else '') or (name.group(1) if name else '')
        if KEEP_ENTITY.match(key):
            out.append(text)
        else:
            removed += 1
    print(f'template entities: kept {len(out)}, removed {removed}')
    return xs[:start + len('<entities>')] + '\n' + '\n'.join(out) + '\n' + xs[end:]


def resample_weights(block, verts):
    """WGHT node: 16 slots, each u32 0 (absent) or u32 1, u32 len, PNG (verts x verts, L). Resize present layers."""
    out, o = bytearray(), 0
    while o + 4 <= len(block):
        flag = struct.unpack_from('<I', block, o)[0]; o += 4
        if flag == 0:
            out += struct.pack('<I', 0)
            continue
        n = struct.unpack_from('<I', block, o)[0]
        im = Image.open(io.BytesIO(block[o + 4:o + 4 + n])); o += 4 + n
        if im.size[0] != verts:
            im = im.resize((verts, verts), Image.BILINEAR)
        out += struct.pack('<I', 1) + png_bytes(im)
    return bytes(out)


def phym_block(tpl_block, arr, verts):
    """PHYM node from a per-vertex material array (bytes, verts^2 int8): the four season records with the template's
    record indices."""
    out, o = bytearray(), 0
    for k in range(4):
        idx, n = struct.unpack_from('<Ii', tpl_block, o)
        o += 8 + n
        out += struct.pack('<Ii', idx, verts * verts) + arr
    return bytes(out)


def strip_slot0_meshes(xs):
    """Legacy ground: no flora meshes on slot 0 (any season); the engine grows slot 0's flora everywhere."""
    i = xs.find('<layers')
    m = re.search(r'<layer name="[^"]+">.*?</layer>', xs[i:], re.S)
    body = re.sub(r'\s*<meshes>.*?</meshes>', '', m.group(0), flags=re.S)
    return xs[:i + m.start()] + body + xs[i + m.end():]


def add_meadow_layer(xs, modules):
    """Legacy ground: battle_terrain_021's 'fora' (grass texture with the native meadow flora) as layer MEADOW_LAYER."""
    if MEADOW_LAYER in xs[xs.find('<layers'):xs.find('</layers>')]:
        return xs
    src = next(os.path.join(modules, m_, 'SceneObj', 'battle_terrain_021', 'scene.xscene') for m_ in ('SandBoxCore', 'SandBox')
               if os.path.exists(os.path.join(modules, m_, 'SceneObj', 'battle_terrain_021', 'scene.xscene')))
    block = re.search(r'\t*<layer name="fora">.*?</layer>\n', open(src, encoding='utf-8').read(), re.S).group(0)
    block = block.replace('<layer name="fora">', f'<layer name="{MEADOW_LAYER}">')
    block = re.sub(r'(<(?:summer|fall|winter|spring) is_enabled="[^"]*" name=")fora', r'\g<1>' + MEADOW_LAYER, block)
    end = xs.find('</layers>')
    end = xs.rfind(NL, 0, end) + 1
    return xs[:end] + block + xs[end:]


def meadow_patches(x0, y0, size, res):
    """Legacy ground: crisp native-like grass patches (about 30 m wide, 70 % of the ground) at weight resolution."""
    import native_ground as ng
    t = np.linspace(0.0, size, res)
    X, Y = np.meshgrid(x0 + t, y0 + t)
    n = 0.65 * ng.vnoise(X, Y, 30.0, 301) + 0.35 * ng.vnoise(X, Y, 12.0, 311)
    return (n > ng.noise_quantile(0.3)).astype(np.float32)


def resample_phym(block, tverts, verts):
    """PHYM node: 4 records (one per season) of u32 index, u32 verts^2, verts^2 signed bytes = terrain physics
    material index per vertex (the engine indexes its layer table with it: a negative byte crashes the scene load).
    The template node's materials mean nothing at another place and size, so each record is filled with its most
    common material."""
    out, o = bytearray(), 0
    for k in range(4):
        idx, n = struct.unpack_from('<Ii', block, o)
        vals = np.frombuffer(block, np.int8, n, o + 8)
        o += 8 + n
        common = np.bincount(vals[vals >= 0].astype(np.int64)).argmax() if (vals >= 0).any() else 0
        out += struct.pack('<Ii', idx, verts * verts) + np.full(verts * verts, common, np.int8).tobytes()
    return bytes(out)


def template_geometry(tdir):
    xs = open(os.path.join(tdir, 'scene.xscene'), encoding='utf-8').read()
    t = re.search(r'<terrain [^>]*>', xs).group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    return xs, int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size')), float(g('min_height')), float(g('max_height'))


def node_order(d, nx, ny):
    """Check which node index/orientation makes neighbouring heightmap edges agree in the template."""
    hs = [np.array(tb.node_pngs(b), dtype=np.float64) for b in d['chunks']['HGHT']['nodes']]
    best = None
    for name, idx in (('row-major', lambda x, y: y * nx + x), ('col-major', lambda x, y: x * ny + y)):
        for flip in (False, True):
            err = 0.0
            for y in range(ny):
                for x in range(nx - 1):
                    a, b = hs[idx(x, y)], hs[idx(x + 1, y)]
                    if flip:
                        a, b = a.T, b.T
                    ea, eb = a[:, -1], b[:, 0]
                    if len(ea) != len(eb):   # a lowered node (bigmap/node_levels.py) is an exact subsample of its own grid
                        k = (max(len(ea), len(eb)) - 1) // (min(len(ea), len(eb)) - 1)
                        ea, eb = (ea[::k], eb) if len(ea) > len(eb) else (ea, eb[::k])
                    err += np.abs(ea - eb).mean()
            if best is None or err < best[0]:
                best = (err, name, flip)
    return best


def grid_heights(a, H, sp, nv, size, sea, towns, cx0, cy0, water=None):
    """Scene navmesh grid: heights at the --navmesh-quad grid points and the dry (walkable, outside settlements) mask.
    water: the water fill's level per height vertex (-inf dry): sampled to the grid for port_nav.over_lake."""
    nq = a.navmesh_quad
    nres = int(size // nq)
    gidx = np.arange(nres + 1) * nq / sp
    gyy, gxx = np.meshgrid(gidx, gidx, indexing='ij')
    gy0 = np.clip(gyy.astype(int), 0, nv - 2); gx0 = np.clip(gxx.astype(int), 0, nv - 2)
    ty = gyy - gy0; tx = gxx - gx0
    NH = (H[gy0, gx0] * (1 - tx) + H[gy0, gx0 + 1] * tx) * (1 - ty) + (H[gy0 + 1, gx0] * (1 - tx) + H[gy0 + 1, gx0 + 1] * tx) * ty
    dry = NH > sea + 0.3
    if towns:
        gcx = cx0 + np.arange(nres + 1) * nq
        gx2, gy2 = np.meshgrid(gcx, cy0 + np.arange(nres + 1) * nq)
        import settlement_nav
        import port_nav
        import build_cache
        port_nav.SEA, port_nav.GRID = sea, (NH, nq)
        # The fill's water at the grid points (nearest height vertex): no zipper strip over a lake (port_nav.over_lake).
        port_nav.LAKE = (water[np.clip(np.round(gyy).astype(int), 0, nv - 1), np.clip(np.round(gxx).astype(int), 0, nv - 1)], nq) \
            if water is not None else None
        # Per settlement only its own window of the grid (the whole grid per settlement took ~54 s); kept_faces and a
        # port's hole are build-cache products (they read the scene's navmesh, ~0.2-0.4 s to load).
        import settlements as stl
        kf = build_cache.Stage('kept_faces', build_cache.digest(build_cache.code_of(fn=(settlement_nav.kept_faces, stl.variant_filter, stl._scene_nav,
                                                                                        stl.raid_bits, stl.raid_nav_keep)),
                                                                 stl.SIEGE_VARIANT, stl.MODES, stl.RAID_LEVELS, stl.RAID_NAV))
        ph = build_cache.Stage('port_hole', build_cache.digest(build_cache.code_of('port_nav.py', fn=(stl._scene_nav, stl.variant_filter, stl.raid_bits,
                                                                                        stl.raid_nav_keep)), stl.SIEGE_VARIANT, stl.MODES, stl.RAID_NAV))
        for t in towns:
            if t._nav_scene is None:
                continue
            k_ = kf.key(t.scene, stl.variant_for(t.id, 'siege'), t.scene_stamp, t.center, float(t.radius))
            n_kept = kf.get(k_)
            if n_kept is None:
                n_kept = settlement_nav.kept_faces(t)
                kf.put(k_, n_kept)
            # The settlement's own navmesh replaces the grid -- where it has one: a scene whose authored faces all reach
            # past its footprint keeps none (castle_village_V4_1 and 4 more: a hole in the world's navmesh, 2026-10-21).
            if not n_kept:
                continue
            ci, cj = int(round((t.world[0] - cx0) / nq)), int(round((t.world[1] - cy0) / nq))
            R = int(math.ceil(t.radius / nq)) + (port_nav.REACH + 3 if t.kind == 'port' else 2)
            w = (slice(max(0, cj - R), min(nres + 1, cj + R + 1)), slice(max(0, ci - R), min(nres + 1, ci + R + 1)))
            if t.kind == 'port':   # a port's quay keeps the grid round its own navmesh (port_nav.py)
                k_ = ph.key(t.id, stl.variant_for(t.id, 'siege'), t.scene, t.scene_stamp, t.world, t.center, t.R, float(t.radius), gx2[w], gy2[w], dry[w])
                cut = ph.get(k_)
                if cut is None:
                    cut = port_nav.hole_mask(t, gx2[w], gy2[w], dry[w])
                    ph.put(k_, cut, label=t.id)
                dry[w] &= ~cut
            else:
                dry[w] &= np.hypot(gx2[w] - t.world[0], gy2[w] - t.world[1]) > t.radius
        kf.report(); ph.report()
    return nq, nres, NH, dry



def write_settlement_nav(M, scene_name, towns, cx0, cy0, NH, nq, dry):
    """Per-settlement navmesh loaded at runtime: authored tiles + a bridge to the grid hole (settlement_nav.py), and
    the index native_settlement_nav_<scene>.tsv: id, tiles, has bridge, scripted faces (tile:local=authored,...;...),
    gates (NavigationMeshId/NavigationMeshIdToDisableOnOpen,...)."""
    import settlement_nav
    pre = os.path.join(M, 'NavMeshPrefabs')
    for f in os.listdir(pre):
        if f.startswith(('cwe_s_', 'cwe_b_')):
            os.remove(os.path.join(pre, f))
    index_lines, totals = [], dict(tiles=0, bridges=0, faces=0)
    for t in towns:
        if t.nav is None:
            continue
        tiles, bridge, st_ = settlement_nav.build(t, nmg, cx0, cy0, NH, nq, dry, priority={x for pair in t.gate_ids for x in pair})
        for suffix, data in tiles.items():
            open(os.path.join(pre, f'cwe_s_{t.id}_{suffix}.bin'), 'wb').write(data)
        if bridge:
            open(os.path.join(pre, f'cwe_b_{t.id}.bin'), 'wb').write(bridge)
        sp_col = ';'.join(f"{k}:" + ','.join(f'{lo}={au}' for lo, au in sorted(v.items())) for k, v in st_['specials'].items())
        gate_col = ','.join(f'{x}/{y}' for x, y in t.gate_ids)
        index_lines.append(f"{t.id}\t{';'.join(tiles)}\t{1 if bridge else 0}\t{sp_col}\t{gate_col}")
        totals['tiles'] += len(tiles); totals['bridges'] += 1 if bridge else 0; totals['faces'] += st_['faces']
    with open(os.path.join(M, f'native_settlement_nav_{scene_name}.tsv'), 'w', encoding='utf-8') as fh:
        fh.write(NL.join(index_lines) + NL)
    print(f"settlement navmesh: {totals['tiles']} tiles ({totals['faces']} faces), {totals['bridges']} bridges")


def parse_node_levels(spec):
    """'X0,Y0..X1,Y1:L[;...]' -> {(x, y): L} (--weight-level-nodes, --normal-level-nodes)."""
    out = {}
    for part in (spec or '').split(';'):
        part = part.strip()
        if not part:
            continue
        rng_, lv_ = part.rsplit(':', 1)
        a_, _, b_ = rng_.partition('..')
        x0_, y0_ = (int(v) for v in a_.split(','))
        x1_, y1_ = (int(v) for v in (b_ or a_).split(','))
        for yy in range(min(y0_, y1_), max(y0_, y1_) + 1):
            for xx in range(min(x0_, x1_), max(x0_, x1_) + 1):
                out[(xx, yy)] = int(lv_)
    return out


def swap_scene(staged, final, old, tries=15, wait=2.0):
    """The staged scene folder in place of the deployed one: two renames, so a failed build never leaves half a scene.
    A rename of a folder fails while any file in it is open (build 35, 2026-10-24: Access denied just after the build
    wrote ~2.5 GB, Defender scanning them), so it is retried for ~30 s, then the staged files are copied over in place
    (the old way) and the deployed scene's files the staging lacks removed."""
    import time
    shutil.rmtree(old, ignore_errors=True)
    for k in range(tries):
        try:
            if os.path.exists(final):
                os.rename(final, old)
            os.rename(staged, final)
            shutil.rmtree(old, ignore_errors=True)
            return True
        except OSError as e:
            if os.path.exists(old) and not os.path.exists(final):
                os.rename(old, final)            # the first rename went through, the second not: put it back
            err = e
            time.sleep(wait)
    print(f'scene swap: rename refused {tries} times ({err}); copying the staged scene over in place')
    shutil.copytree(staged, final, dirs_exist_ok=True)
    keep = {os.path.relpath(os.path.join(dp, f), staged) for dp, _, fs in os.walk(staged) for f in fs}
    for dp, _, fs in os.walk(final):
        for f in fs:
            if os.path.relpath(os.path.join(dp, f), final) not in keep:
                try:
                    os.remove(os.path.join(dp, f))
                except OSError as e:
                    print(f'scene swap: stale {f} left ({e})')
    shutil.rmtree(staged, ignore_errors=True)
    return False


CLIFF_WATER_TYPES = ('Lake', 'Water', 'River', 'NonNavigableRiver', 'Fording', 'UnderBridge', 'CoastalSea', 'OpenSea', 'SeaRestriction')


def cliff_water_mask(modules, sp, nv, meta, cx0, cy0, naval, rivers_margin=0.0, module_dir=None):
    """--cliff-backing's water guard (settlements.CLIFF_WATER): the campaign's sea, lake and river faces on the build's
    vertex grid, (mask, step, x0, y0). (A function: the builder's main() takes no new locals.)"""
    import road_data as rd_w
    T_w = rd_w.terrain_raster(modules, sp, nv, scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=naval)
    wet = np.isin(T_w, [rd_w.TERRAIN[k] for k in CLIFF_WATER_TYPES])
    print(f'cliff backing water guard: {wet.mean() * 100:.1f} % of the scene is the campaign\'s sea, lake or river')
    if rivers_margin and rivers_margin > 0:
        # --cliff-guard-rivers M: the river channels the carve will cut, not only the campaign's river faces. The carried banks
        # are locked own ground and rivers are carved after the settlements, so a bank laid into the channel stands there
        # (rebuild B's line 36 at village_A6_4 24 -> 49 m). Each river line point marks a disc of its width / 2 (the larger of
        # the face width and the river battle map's, as the carve uses) plus M metres.
        import river_data as rvd
        lines_, _ = rvd.network(modules, sp, nv - 1, scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=naval)
        if module_dir:
            try:
                rvd.battle_widths(lines_, modules, module_dir, scale=float(meta.get('scale', 50)), naval=naval)
            except Exception as e:
                print(f'cliff backing water guard: river battle widths unread ({e}); the face widths only')
        before = int(wet.sum())
        for ln in lines_:
            w_ = np.asarray(ln['w'], np.float64)
            if ln.get('wbt') is not None:
                w_ = np.maximum(w_, np.nan_to_num(np.asarray(ln['wbt'], np.float64), nan=0.0))
            for (x_, y_), ww in zip(np.asarray(ln['pts']), w_):
                r_ = ww / 2 + rivers_margin
                k_ = int(math.ceil(r_ / sp))
                i_, j_ = int(round((y_ - cy0) / sp)), int(round((x_ - cx0) / sp))
                i0_, i1_ = max(0, i_ - k_), min(wet.shape[0], i_ + k_ + 1)
                j0_, j1_ = max(0, j_ - k_), min(wet.shape[1], j_ + k_ + 1)
                if i0_ >= i1_ or j0_ >= j1_:
                    continue
                ii_, jj_ = np.mgrid[i0_:i1_, j0_:j1_]
                wet[i0_:i1_, j0_:j1_] |= np.hypot((ii_ - i_) * sp, (jj_ - j_) * sp) <= r_
        print(f'cliff backing water guard: river channels (--cliff-guard-rivers {rivers_margin:g} m past their half width) add '
              f'{(int(wet.sum()) - before) * sp * sp / 1e6:.2f} km2 ({len(lines_)} lines)')
    return (wet, sp, cx0, cy0)


def backed_init(stl, shape, on):
    """--cliff-backing-carvable: settlements.BACKED on the builder's vertex grid (or None). (A function: main() takes no new locals.)"""
    stl.BACKED[0] = np.zeros(shape, bool) if on else None


def backed_window(stl, i0, i1, j0, j1):
    """apply_terrain's `backed` view of a settlement's window, or None."""
    return None if stl.BACKED[0] is None else stl.BACKED[0][i0:i1, j0:j1]


def river_lock(stl, lock, shape):
    """The river carve's lock: the settlements' own ground, less what --cliff-backing-carvable left the carve (logged)."""
    if lock is None:
        return np.zeros(shape, bool)
    out = lock.copy()
    if stl.BACKED[0] is not None:
        free = stl.BACKED[0] & out
        out &= ~stl.BACKED[0]
        print(f'cliff backing carvable: {int(free.sum())} vertices of carried bank left to the river carve')
    return out


def cliff_bank_log(stl, towns):
    """--cliff-bank-slope's log line (a function: the builder's main() takes no new locals)."""
    bk = sorted(((getattr(t, 'cliff_bank_raise', 0.0), getattr(t, 'cliff_banked', 0), t.id) for t in towns if getattr(t, 'cliff_banked', 0)), reverse=True)
    print(f'ground shape: cliff bank {"on, slope " + str(stl.CLIFF_BANK_SLOPE) if stl.CLIFF_BANK_SLOPE > 0 else "off"} -- {len(bk)} settlements '
          f'banked under their trimmed cliffs ({sum(b for _, b, _ in bk)} vertices raised)' + ''.join(f'; {i} {b} up to {r:.1f} m' for r, b, i in bk[:8]))


def mark_river_ports(towns, T, tt, sp, cx0, cy0, r_faces=600.0):
    """--port-river-level: a port whose campaign faces within r_faces m are river (River / UnderBridge) and none sea (CoastalSea /
    OpenSea) is a river port (t.river_port): its water is its river's, levelled after the river plan. Returns their ids."""
    river_codes = [tt[k] for k in ('River', 'UnderBridge') if k in tt]
    sea_codes = [tt[k] for k in ('CoastalSea', 'OpenSea') if k in tt]
    out = []
    for t in towns:
        if t.kind != 'port':
            continue
        x, y = t.world[0] - cx0, t.world[1] - cy0
        i0, i1 = max(0, int((y - r_faces) / sp)), min(T.shape[0], int((y + r_faces) / sp) + 1)
        j0, j1 = max(0, int((x - r_faces) / sp)), min(T.shape[1], int((x + r_faces) / sp) + 1)
        if i0 >= i1 or j0 >= j1:
            continue
        yy, xx = np.mgrid[i0:i1, j0:j1]
        vals = T[i0:i1, j0:j1][np.hypot(xx * sp - x, yy * sp - y) <= r_faces]
        if np.isin(vals, river_codes).any() and not np.isin(vals, sea_codes).any():
            t.river_port = True
            out.append(t.id)
    return out


def far_grass_band(a, native_ground, modules, M, xs):
    """--grass-far-band M,DENSITY,SIZE: the cwe_far_ grass clones in the scene's layers and the module's flora_kinds.xml.
    Returns the scene xml. (A function: main() takes no new locals.)"""
    if not a.grass_far_band:
        return xs
    m_, d_, s_ = (float(v) for v in a.grass_far_band.split(','))
    xs, cloned = native_ground.add_far_grass(xs, modules, d_, s_)
    if cloned:
        n_ = native_ground.write_near_kinds(modules, M, cloned, prefix=native_ground.FAR_GRASS_PREFIX, view=m_)
        print(f'flora stream: grass far band to {m_:.0f} m at {d_:g} x density, {s_:g} x size: {n_} cwe_far_ kinds ({", ".join(sorted(cloned))}); '
              f'set grass_far_band_m={m_:.0f} in battle_settings.txt to build them out that far')
    return xs


def river_net(modules, sp, n, scale, origin, a, M):
    """The river lines: the window's own network, or --river-network-full's (the full map's, cut to the window; FULL: the plan json whose
    navigable points a river leaving the window opens by, or 'relink' to leave it to the plan's own rule)."""
    import river_data
    if not a.river_network_full:
        lines, mask = river_data.network(modules, sp, n, scale=scale, origin=origin, naval=a.naval)
        if n < 4096 and abs(scale * 1040.0 / sp / 4096 - 1.0) < 0.02 and not getattr(river_net, 'checked', False):
            # (a window's own network against the full map's: printed on every window build, so a mismatch is seen; --river-network-check PCT
            # stops the build over it -- rm89's 57 % measured two weeks of gates on rivers that don't exist, 2026-11-22)
            river_net.checked = True
            full, _ = river_data.network(modules, sp, 4096, scale=scale, origin=(0.0, 0.0), naval=a.naval, log=lambda *a_: None)
            r = river_data.same_network(lines, full, origin, n * sp, sp)
            print(river_data.same_network_line(r) + (' -- WARNING: a window gate on these rivers is about water the full map has not' if r['share'] > 5.0 else ''))
            if a.river_network_check > 0 and r['share'] > a.river_network_check:
                raise SystemExit(f'--river-network-check {a.river_network_check:g}: the window\'s rivers differ from the full map\'s by {r["share"]:.1f} % (use --river-network-full)')
        return lines, mask
    plan = None if a.river_network_full == 'relink' else a.river_network_full
    if plan is not None and not os.path.exists(plan):
        raise SystemExit(f'--river-network-full: {plan} missing')
    return river_data.network_window(modules, sp, n, scale=scale, origin=origin, naval=a.naval, nav_plan=plan)


def water_slopes_flags(a, rivers):
    """--river-slope-reaches (R-50 stage 3): the switches rivers.plan and water_slopes read."""
    import water_slopes
    import water_surface
    if a.water_one_surface:
        a.river_slope_reaches = True     # (R-121: the ribbons and the field v2 path stay; steps C-D replace the bank rule's patches)
    rivers.SLOPES[0] = bool(a.river_slope_reaches or a.water_one_surface)
    water_slopes.ON[0] = bool(a.river_slope_reaches or a.water_one_surface)
    water_slopes.HYDRAULICS[0] = bool(a.river_hydraulics)
    water_slopes.OVERLAP_JOIN[0] = bool(a.river_overlap_join)
    water_slopes.CONFLUENCE_CAP[0] = bool(a.river_confluence_cap)
    water_surface.LEAK_KINDS[0] = bool(a.river_leak_kinds)
    rivers.ONE_SURFACE[0] = bool(a.water_one_surface)
    water_slopes.GRADE[0] = float(a.river_slope_reaches_grade)
    water_slopes.STEP_MIN[0] = float(a.river_slope_reaches_step)
    rivers.BANK_WANDER[0] = float(a.river_bank_wander)
    rivers.GRADED[0] = bool(a.river_graded_banks)


def water_slopes_banks(rlines, H, sp, cx0, cy0, rlock, rivers, bridge_list, sea=None):
    """--river-slope-reaches, after rivers.carve: the bank rule on the sloped channels (levees, or a lower level and its bed recut),
    never on rlock (settlements, roads); no levee under a bridge deck."""
    import water_slopes
    decks = water_slopes.deck_mask(H.shape, sp, [(b_['a'], b_['b']) for b_ in bridge_list or []])
    water_slopes.bank_fix(rlines, H, sp, (cx0, cy0), rivers.channel_width, lock=rlock, road=decks, bank=rivers.BANK, sea=sea)
    if rivers.ONE_SURFACE[0]:
        # (--water-one-surface step C: the bed under EVERY channel point whatever its level -- a mouth brought to the sea
        # is cut with it, rm89c3's 28.05 m sill -- and graded banks never over 45 deg by water; WATER_ONE_SURFACE.md 2.3)
        import water_surface
        water_surface.shape_ground(rlines, H, sp, (cx0, cy0), rivers.channel_width, lock=rlock)
        n = 0
    else:
        n = water_slopes.recut(rlines, H, sp, (cx0, cy0), rivers.channel_width, depth=rivers.UP_DEPTH, lock=rlock)
    print(f'water slopes: {n} channel vertices recut under lowered levels; {int(decks.sum())} vertices under bridge decks kept from levees')


def water_slopes_provisional(a, Wl, rlines, sp, cx0, cy0, H, water_level, water_deep):
    """--river-slope-reaches, right after the fill (and its redo): the sloped channels' planned water (the carve's Wl on them)
    merged into the fill's per-vertex water, so the steps before the ribbons (the countryside's fords and banks, watermills,
    the settlement pits, ship levels) see water there, as they did when those channels were fill bodies (the hybrid lane's
    review, 11-14). The end hook merges the ribbons on the final heights again."""
    if not a.river_slope_reaches or Wl is None:
        return
    import rivers
    import water_slopes
    un = water_slopes.unsloped(Wl, rlines, sp, (cx0, cy0), rivers.channel_width, bank=rivers.BANK)
    S = np.where(np.isfinite(Wl) & ~np.isfinite(un), Wl, np.nan).astype(np.float32)
    n = water_slopes.merge_into(water_level, water_deep, S, H)
    print(f'water slopes: the sloped channels\' planned water merged into the fill\'s ({n} vertices) until the ribbons are made')


def water_slopes_others(a, Wl, rlines, sp, cx0, cy0):
    """--river-slope-reaches: the sloped channels' planned water per vertex (NaN elsewhere) for water_fill.EXTRA_OTHERS, so a fill
    body ending against a ribbon channel within STEP_OK of its water is a step onto it, not a spill into its bed. None when off."""
    if not a.river_slope_reaches or Wl is None or rlines is None:
        return None
    import rivers
    import water_slopes
    un = water_slopes.unsloped(Wl, rlines, sp, (cx0, cy0), rivers.channel_width, bank=rivers.BANK)
    S = np.where(np.isfinite(Wl) & ~np.isfinite(un), Wl, np.nan).astype(np.float32)
    print(f'water slopes: {int(np.isfinite(S).sum())} sloped-channel vertices given to the fill as neighbour water')
    return S


def water_slopes_unsloped(a, Wl, rlines, sp, cx0, cy0, sea=None):
    """The upper-reach water the fill makes flat pools of: without the sloped channels when --river-slope-reaches is on."""
    if not a.river_slope_reaches:
        return Wl
    import rivers
    import water_slopes
    out = water_slopes.unsloped(Wl, rlines, sp, (cx0, cy0), rivers.channel_width, bank=rivers.BANK, sea=sea)
    print(f'water slopes: {int(np.isfinite(Wl).sum() - np.isfinite(out).sum())} upper-channel vertices left to the ribbons, '
          f'{int(np.isfinite(out).sum())} to the fill')
    return out


def water_slopes_end(a, M, H, sp, cx0, cy0, rlines, water_level, water_deep, falls_xml, sea=None):
    """--river-slope-reaches, after the fill and its redo: the ribbons on the final heights (water_ribbons_<scene>.tsv), their water in
    the fill's per-vertex arrays, their falls' props added to the fill's (water_falls_props_<scene>.tsv and the baked group).
    -> the falls' scene XML."""
    import rivers
    import water_fill
    import water_slopes
    _, props = water_slopes.finish(rlines, H, sp, (cx0, cy0), rivers.channel_width, rivers.line_flow, water_level, water_deep,
                                   os.path.join(M, f'water_ribbons_{a.scene_name}.tsv'), sea=sea)
    if not a.water_falls:
        print('water slopes: --water-falls is off, so the falls\' props are listed but not baked')
        return falls_xml
    for kind, x, y, z, yaw, sc in props:
        if kind == 'waterfall':
            # (falls_xml sets a waterfall half a cell back from the given point, a plane step's middle; ours is the fall
            # face's middle, so it is given half a cell less half a face forward and lands on the face's top)
            x, y = x + math.cos(yaw) * (sp / 2 - water_slopes.FALL_FACE / 2), y + math.sin(yaw) * (sp / 2 - water_slopes.FALL_FACE / 2)
        water_fill.FALL_PROPS.append((kind, x, y, z, yaw, sc))
    water_fill.write_falls_props(os.path.join(M, f'water_falls_props_{a.scene_name}.tsv'))
    return water_fill.falls_xml(sp)


def _port_channel(x, y, ln, k, level, i):
    """A straight channel line at `level` from a river port (x, y) to its river's point k on ln (relevel_river_ports)."""
    import rivers
    bx, by = (float(v) for v in ln['pts'][k])
    L = math.hypot(bx - x, by - y)
    n = max(2, int(L / 10.0) + 1)
    pts = np.stack([np.linspace(x, bx, n), np.linspace(y, by, n)], 1)
    nl = dict(id=900000 + i, pts=pts, w=np.full(n, float(ln['w'][k])), W=np.full(n, level), nav=np.zeros(n, bool),
              bed=np.full(n, level - rivers.UP_DEPTH), s=np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))]),
              sea=False, kind='upper', down=-1, mouth=False)
    if 'up' in ln:
        nl['up'] = np.zeros(n, bool)
    return nl


def relevel_river_ports(towns, rlines, H, wx, wy, sp, cx0, cy0, lock, sea, max_dist=1500.0, join=False):
    """--port-river-level, after rivers.plan: each river port's water to its river's planned level. The nearest planned point
    (finite W; a navigable one stands at the sea) gives the level; the difference to the port's water now is added to its own
    ground (its scene's outline) and eased to nothing over its bend ring (a smoothstep), never on other settlements' locked ground;
    t.dz follows (the props, fine heights and navmesh read it later), t.coastal goes (its water is its own body in the fill), and
    a straight channel line at that level from the port to the river point is returned for the carve and the fill."""
    import rivers
    new_lines, report = [], []
    for t in towns:
        if not getattr(t, 'river_port', False):
            continue
        x, y = float(t.world[0]), float(t.world[1])
        best = None
        for ln in rlines:
            if 'W' not in ln:
                continue
            P = np.asarray(ln['pts'], np.float64)
            d = np.hypot(P[:, 0] - x, P[:, 1] - y)
            k = int(np.argmin(d))
            if (np.isfinite(ln['W'][k]) or ln['nav'][k]) and (best is None or d[k] < best[0]):
                best = (float(d[k]), ln, k)
        if best is None or best[0] > max_dist:
            report.append(f'{t.id}: no planned river point within {max_dist:.0f} m (left at its level)')
            continue
        dist, ln, k = best
        level = float(sea) if ln['nav'][k] else float(ln['W'][k])
        delta = level - float(t.water + t.dz)
        sloped = 'slope' in ln and not ln['nav'][k]
        if sloped:
            # (--river-slope-reaches, R-50: the bank rule runs after this and may lower the river; a pin keeps the port's point at
            # this level -- cwe_naval_hww's Rhotae port levelled onto 33.2 m, its river then lowered to 29.7 m: no water at the port)
            ln.setdefault('pins', []).append(int(k))
        if abs(delta) < 0.5:
            joined = join and not ln['nav'][k]
            if joined:
                # (--port-river-join: the channel a re-level would cut; the port itself stays as it is)
                new_lines.append(_port_channel(x, y, ln, k, level, len(new_lines)))
            report.append(f'{t.id}: its river at {level:.1f} m, {dist:.0f} m off -- already there' +
                          (f' (sloped river: line {ln["id"]} point {k} pinned)' if sloped else '') +
                          (f'; a {dist:.0f} m channel joins them (--port-river-join)' if joined else ''))
            continue
        outer, reach = float(getattr(t, 'outer', t.radius)), float(getattr(t, 'reach', 100.0))
        R = outer + reach + sp
        i0, i1 = max(0, int((y - cy0 - R) / sp)), min(H.shape[0], int((y - cy0 + R) / sp) + 2)
        j0, j1 = max(0, int((x - cx0 - R) / sp)), min(H.shape[1], int((x - cx0 + R) / sp) + 2)
        X, Y = wx[i0:i1, j0:j1], wy[i0:i1, j0:j1]
        sx, sy = t.to_scene(X, Y)
        od = t.outer_at_scene(sx, sy)
        d = np.hypot(X - x, Y - y)
        own = d <= od
        u = np.clip((d - od) / max(reach, 1.0), 0.0, 1.0)
        wgt = np.where(own, 1.0, 1.0 - u * u * (3.0 - 2.0 * u))
        wgt[lock[i0:i1, j0:j1] & ~own] = 0.0
        H[i0:i1, j0:j1] += (delta * wgt).astype(H.dtype)
        t.dz = float(t.dz) + delta
        t.coastal = False
        t.river_level = level
        bx, by = (float(v) for v in ln['pts'][k])
        L = math.hypot(bx - x, by - y)
        new_lines.append(_port_channel(x, y, ln, k, level, len(new_lines)))
        report.append(f'{t.id}: re-levelled {delta:+.1f} m onto its river at {level:.1f} m at ({bx:.0f},{by:.0f}) ({dist:.0f} m off, line {ln["id"]} point {k}'
                      f'{" navigable" if ln["nav"][k] else ""}); a {L:.0f} m channel joins them')
    for r_ in report:
        print('river port: ' + r_)
    return new_lines


def water_shore_cut(a, M, wplanes, wflow, wnames, H, sp, sea_w, water_xml, towns, road_segments, bridge_decks, cx0, cy0):
    """--water-shore-cut (S5's water plan step 2, 2026-11-09): water_fill.shore_cut on the final coarse heights, after
    --water-sea-fine; the kept planes' flow and body names follow, the streamed tsv or the baked xml is made again, and the
    flood table (its rows index the planes) is written again on what is kept. -> (planes, flow, water_xml)."""
    import water_fill
    before = water_fill.open_edges(wplanes, H, sp, wnames)
    new, keep, st = water_fill.shore_cut(wplanes, H, sp, sea=sea_w)
    if wflow is not None:
        wflow = [wflow[k] for k in keep if k < len(wflow)]
    if wnames:
        wnames[:] = [wnames[k] for k in keep if k < len(wnames)]
    print(water_fill.open_report(before, 'before the shore cut'))
    print(water_fill.open_report(water_fill.open_edges(new, H, sp, wnames), 'after the shore cut'))
    if a.water_stream:
        water_fill.write_tsv(new, os.path.join(M, f'water_planes_{a.scene_name}.tsv'), wflow, wnames)
        water_xml = ''
    else:
        water_xml = water_fill.xml(new, wflow, wnames) if new else ''
    if wnames:
        import flood_table
        flood_table.write(M, a.scene_name, new, wnames, H, sp, road_segments or [], bridge_decks,
                          flood_table.owned_mask(towns, H.shape, sp, cx0, cy0), cx0, cy0)
    return new, wflow, water_xml


def stop_note(T, M=None, scene_name=None, H=None, sp=None):
    """--stop-after-water: the preview's end (its checks read this log). The coarse heights go to preview_heights_<scene>.npz
    beside the module's files -- preview_build.py redirects that write into its scratch folder -- for the gate's port water check."""
    if M is not None and H is not None:
        np.savez_compressed(os.path.join(M, f'preview_heights_{scene_name}.npz'), H=H.astype(np.float32), step=float(sp))
    T.lap('rivers, water and buildings (preview stop)')
    print('preview: stopped after the water (--stop-after-water); no fine heights, navmesh, ground or flora', flush=True)


def recorded_input(M, rel, plan):
    """A module file the builder reads and then writes again (its own last output fed back in: wilderness_sites_<world>.tsv). A build
    keeps a copy as it read it (<rel>.as_read) before it reads; a plan (--stop-after-plan) reads that copy, so plan and build read the
    same file (R-132 M5: vc11's plan read vc11's own sites, its build had read vc10's -- 4 fine nodes 0.5 m apart). -> the path to read."""
    p = os.path.join(M, rel)
    rec = p + '.as_read'
    if plan:
        if os.path.exists(rec):
            return rec
        print(f'plan: WARNING {rel} is read and then rewritten by the builder, and the last build kept no copy as it read it '
              f'({os.path.basename(rec)}): the plan reads the last build\'s own output there, and may differ from that build')
        return p
    if os.path.exists(p):
        with open(p, 'rb') as s, open(rec, 'wb') as d:
            d.write(s.read())
    elif os.path.exists(rec):
        os.remove(rec)
    return p


def bake_ground_fns(M, scene_name, H, sp, cx0, cy0, water_level, sea_w):
    """The bake's ground and water look-ups (R-132 M5: one copy for the build and for the plan). Props are seated on the fine
    heights where a fine node exists (the TerrainLod ring shows those near the player; PLAN_LOOKS_FIDELITY_KCD2 Phase 0): on the
    coarse grid they floated or sank wherever it missed the scene's ground. sea_w: the sea's surface (sea + 0.3), or -inf in a
    world with no sea. -> (fine_g, ground_t, water_t or None)."""
    import fine_heights   # (main() imports it for itself: a module-level function needs its own)
    ny_t, nx_t = H.shape
    fine_g = fine_heights.FineGrid(M, scene_name)

    def ground_t(x, y):
        h_ = fine_g.height(x + cx0, y + cy0)
        if h_ is not None:
            return h_
        # Bilinear, as the engine renders the terrain: the corner vertex alone (floor of x / sp) was up to a few
        # metres off on slopes over the 12.7 m grid, and battle-tile props floated or sank (user play notes).
        j = min(max(x / sp, 0.0), nx_t - 1.001); i = min(max(y / sp, 0.0), ny_t - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
    water_t = None
    if water_level is not None:
        wl_, sea_ = water_level, sea_w

        def water_t(x, y):
            # The world's water over a point: the fill's bodies (nearest vertex), else the sea where the ground lies under it.
            i = min(max(int(round(y / sp)), 0), ny_t - 1); j = min(max(int(round(x / sp)), 0), nx_t - 1)
            return max(float(wl_[i, j]), sea_ if ground_t(x, y) < sea_ else -np.inf)
        water_t.sea = sea_   # for the bake's build-cache key
    return fine_g, ground_t, water_t


def bake_pieces(a, xs, towns, tiles, scene_obj_dirs, M, H, sp, cx0, cy0, meta, sea, water_level, river_water, lg_run=None,
                road_segments=None, lg_pieces=None):
    """The settlements' and battle tiles' pieces baked into the scene text, seated on the world's ground and water, and the road
    kit's puddles (--road-kit-puddles) on the same ground (the build's props bake, and the plan's: --stop-after-plan). sea: the
    scene's water level (the sea's surface less 0.3). lg_run: the land-growth run, for --tile-rock-rule's worked land. lg_pieces:
    the settled farm pieces, whose footprints the tile props keep clear of (bake_tiles avoid=). ->
    (xs, fine_g, ground_t, water_t, water_level)."""
    import bake_entities
    has_sea = 'water' in meta
    fine_g, ground_t, water_t = bake_ground_fns(M, a.scene_name, H, sp, cx0, cy0, water_level, (sea + 0.3) if has_sea else -np.inf)
    # grids: what ground_t and water_t read, for the bake's build-cache products (the parts each settlement read).
    bake_entities.FLOAT_NATIVE = bool(a.float_native)   # D078: hanging kinds by whole name parts, support chained to the ground
    bake_entities.GROUP_OWN_ORIGIN = bool(getattr(a, 'bake_group_origin', False))   # D050: a meshed root with children is judged by its own origin
    br_ = getattr(a, 'boulder_rule', None)
    bake_entities.BOULDER_RULE[:] = [float(br_)] if br_ is not None else []   # audit (d)
    xs = bake_entities.bake(xs, towns, scene_obj_dirs, cx0, cy0, M, naval=a.naval, ground=ground_t, water=water_t, scene_name=a.scene_name,
                            grids=(sp, (H, fine_g), water_level if water_t is not None else None))
    if tiles and a.battle_tiles:
        rock_ = bool(getattr(a, 'tile_rock_rule', False))
        bake_entities.TILE_ROCK_RULE[0] = rock_
        worked_t = None
        if rock_ and lg_run:
            import land_growth as lg_
            lu_t = np.asarray(lg_run['lu'])
            worked_ids = [lg_.LU.index(k_) for k_ in ('garden', 'arable', 'pasture', 'meadow', 'own_ground')]

            def worked_t(x, y):
                i = min(max(int(round(y / sp)), 0), lu_t.shape[0] - 1); j = min(max(int(round(x / sp)), 0), lu_t.shape[1] - 1)
                return int(lu_t[i, j]) in worked_ids
        elif rock_:
            print('battle tile props: --tile-rock-rule without --land-growth: rocks seated and grouped, none taken off worked land')
        xs = bake_entities.bake_tiles(xs, tiles, scene_obj_dirs, M, ground_t, towns, a.tile_spacing, (cx0, cy0),
                                      min_ground=(sea + 0.3) if has_sea else None, water_at=river_water, worked_at=worked_t,
                                      avoid=[ob.poly for ob in (lg_pieces or {}).get('obs', ())])
    if getattr(a, 'road_kit_puddles', False) and road_segments:
        # R-127 asset 4: native's puddle meshes in the wet hollows of the roads' own profile, on the final (fine) ground
        import road_kit
        xs = road_kit.add(xs, road_kit.puddles(road_segments, ground_t, [(t.world[0] - cx0, t.world[1] - cy0, getattr(t, 'outer', t.radius)) for t in towns],
                                               water_at=river_water))
    return xs, fine_g, ground_t, water_t, water_level


def drop_top_entities(xs, prefixes):
    """The scene text without its top-level entities (inside <entities>) whose name starts with one of prefixes. -> (xs, n dropped)."""
    s, e = xs.find('<entities>'), xs.rfind('</entities>')
    if s < 0 or e < 0:
        return xs, 0
    s += len('<entities>')
    body, out, depth, start, keep, pos, n = xs[s:e], [], 0, 0, True, 0, 0
    for m in re.finditer(r'<game_entity\b([^>]*?)(/?)>|</game_entity>', body):
        if m.group(0).startswith('</'):
            depth -= 1
            if depth == 0:
                if keep:
                    out.append(body[start:m.end()])
                pos = m.end()
            continue
        if depth == 0:
            out.append(body[pos:m.start()])
            nm = re.search(r'name="([^"]*)"', m.group(1))
            keep = not (nm and nm.group(1).startswith(prefixes))
            n += 0 if keep else 1
            start = m.start()
            if m.group(2) == '/':
                if keep:
                    out.append(body[start:m.end()])
                pos = m.end()
                continue
        if m.group(2) != '/':
            depth += 1
    out.append(body[pos:])
    return xs[:s] + ''.join(out) + xs[e:], n


def hedge_sea(meta):
    """The scene's water level (the rivers' sea_w: the sea's surface less 0.3) for the hedges' sea test, None in a world with no sea."""
    if 'water' not in meta:
        return None
    return float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3


def lane_hedge_rows(road_segments, ground_t, towns, cx0, cy0, sp, river_water, lg_run=None, lg_pieces=None, other_ways=(), sea=None,
                    ways_from=None):
    """R-127 asset 6 (--lane-hedges): the hedges of the land-growth run's lanes as flora instances [(kind, var, 20 floats)], scene
    metres (hedge_kit.rows): none on the water or a settlement's own ground, open at a farm's yard. The build's flora cells and the
    plan's hedge overlay (R-132) both take them from here. sea: the scene's water level (the rivers' sea_w), None with no sea: no
    bush within hedge_kit.WATER_CLEAR of it or of river_water's water. ways_from: (module dir, scene name): no bush in the
    carriageway of any way in the written road graph and land paths either (D135: the graph holds a lane as a chord of its
    painted line, and parties and R2 go by the graph)."""
    import hedge_kit
    import native_ground as ng_h
    blocked_h, class_h = None, None
    if lg_run:
        import land_growth as lg_h
        lu_h = np.asarray(lg_run['lu'])
        no_h = [lg_h.LU.index(k_) for k_ in ('water', 'own_ground')]

        def blocked_h(x, y):
            i = min(max(int(round(y / sp)), 0), lu_h.shape[0] - 1); j = min(max(int(round(x / sp)), 0), lu_h.shape[1] - 1)
            return int(lu_h[i, j]) in no_h

        def class_h(x, y):
            i = min(max(int(round(y / sp)), 0), lu_h.shape[0] - 1); j = min(max(int(round(x / sp)), 0), lu_h.shape[1] - 1)
            return int(lu_h[i, j])
    # (a farm's yard discs, map metres: the hedge opens at a farm and no bush stands in a yard)
    open_h = [(x_ - cx0, y_ - cy0, r_ + 6.0) for x_, y_, r_ in ((lg_pieces or {}).get('yards') or ())]
    if ways_from:
        other_ways = list(other_ways) + hedge_kit.ways_as_judged(*ways_from, cx0, cy0)
    return hedge_kit.rows(road_segments, ground_t, lambda s_: ng_h.WAYS[ng_h.way_kind(s_)][4], others=other_ways,
                          settlements=[(t.world[0] - cx0, t.world[1] - cy0, getattr(t, 'outer', t.radius)) for t in towns],
                          water_at=river_water, blocked=blocked_h, openings=open_h, land_class=class_h, sea=sea)


def flora_road_clear(a, road_segments, ways_from=None):
    """--flora-clear-roads: [(pts, half width)] the flora cells clear (flora_cells.RoadClear), scene metres; None without the flag.
    ways_from: (module dir, scene name, cx0, cy0): the written road graph's and land paths' ways too, at R2's half widths (D135:
    the graph holds a lane as a chord of its painted line; parties, R2 and R4 go by the graph)."""
    if a.flora_clear_roads is None:
        return None
    extra = []
    if ways_from:
        import hedge_kit
        M_, scene_, cx0_, cy0_, towns_ = ways_from
        # (outside the settlements only, as R2 / R4 judge them -- a settlement's reach + 20 m: no native flora of a town's own
        # ground is cleared by a graph edge through its streets)
        T_ = [(t_.world[0] - cx0_, t_.world[1] - cy0_, getattr(t_, 'outer', t_.radius) + 20.0) for t_ in towns_]
        for w_ in hedge_kit.ways_as_judged(M_, scene_, cx0_, cy0_):
            for run_ in hedge_kit.outside(w_['pts'], T_):
                extra.append((run_, w_['clear'] - hedge_kit.JUDGED_PAD))
    if a.road_paint_tiers:
        # (D067: each way's own carriageway, the margin the flag gives beyond it)
        import native_ground as ng_
        return [(np.asarray(s_['pts'], np.float64), float(ng_.WAYS[ng_.way_kind(s_)][0])) for s_ in (road_segments or ())] + extra
    import roads as roads_m
    # (road segments and the cells' records are both in scene coordinates; flora_cells.Spool.add)
    return [(np.asarray(s_['pts'], np.float64), float(s_.get('half') or roads_m.TIERS[s_['tier']]['half']))
            for s_ in (road_segments or ())] + extra


def flora_feet(a, M, lg_run, lg_pieces, wplan, cx0, cy0, hero_yards='run'):
    """The flora cells' footprint table: --flora-footprints, with the farm pieces, hero yards and wild buildings added under
    --land-growth (R-122: no tile tree through a farm piece or in a hero yard; land_growth_build.flora_footprints)."""
    if not lg_run:
        return a.flora_footprints
    import land_growth_build as lgb_f
    hy_ = lgb_f.yards_of(lg_run, getattr(a, 'hero_spots', '') or '') if hero_yards == 'run' else hero_yards   # (the build's, from its paint)
    return lgb_f.flora_footprints(M, a.scene_name, a.flora_footprints, lg_pieces, hy_, cx0, cy0,
                                  wild=wplan['polys'] if wplan and (cx0 or cy0) else ())


def hedge_dir(M, scene_name, plan=False):
    """Where the lane hedges' own records lie: a build's positions beside its flora regions (StreamPacks/<w>_flora_hedges, read by
    the inspector to set them apart), a plan's regions and positions (StreamPacks/<w>_flora_plan, R-132)."""
    return os.path.join(M, 'StreamPacks', f'{scene_name}_flora_' + ('plan' if plan else 'hedges'))


def engine_coarse(H, sp):
    """(x, y) -> the coarse heights as the engine draws them (window metres): each quad split into two triangles along (0,0)-(1,1)
    (inspector grounds.Grid.at; the referee, run 20261128_140307: 2 cm at the 90th percentile on a slope, where bilinear -- g_lg --
    was off by up to 0.5 m; R-132 asset kits 11-29: settle judged yard pieces on the bilinear ground and passed 11 that float)."""
    ny, nx = H.shape

    def at(x, y):
        fx, fy = min(max(x / sp, 0.0), nx - 1.001), min(max(y / sp, 0.0), ny - 1.001)
        i, j = min(int(fx), nx - 2), min(int(fy), ny - 2)
        u, v = fx - i, fy - j
        a_, b_, c_, d_ = float(H[j, i]), float(H[j, i + 1]), float(H[j + 1, i]), float(H[j + 1, i + 1])
        return a_ + (b_ - a_) * u + (d_ - b_) * v if u >= v else a_ + (c_ - a_) * v + (d_ - c_) * u
    return at


def settle_lg_fine(lg_pieces, M, scene_name, cx0, cy0, g_lg, H=None, sp=None):
    """R-122: the farm pieces again on the final ground (the fine heights where a node has them, g_lg's coarse ground elsewhere):
    a site with a fall under a piece deeper than its foundation is left out whole (land_growth_build.settle; rm89c3: 4 of 186).
    In place. The build calls it before its navmesh cut, the plan before writing cwe_lg_farms."""
    import fine_heights
    import land_growth_build as lgb_s
    fg_ = fine_heights.FineGrid(M, scene_name)

    def g_fine(x, y):
        h_ = fg_.height(x + cx0, y + cy0)
        return h_ if h_ is not None else g_lg(x, y)
    # (coarse: the terrain's own heights as the engine draws them -- yard pieces and vine bays, R-132 asset kits 11-29)
    lgb_s.settle(lg_pieces, g_fine, coarse=engine_coarse(H, sp) if H is not None else g_lg)


def write_livestock(a, lg_pieces, lg_run, M, sp, g_lg, road_segments, river_water, sea):
    """R-145 (--livestock, off): each farm's beasts, their night place, day spot and drove (livestock.py) as
    native_livestock_<scene>.tsv for the game's farm_livestock. Needs the land growth's settled farm pieces."""
    if not getattr(a, 'livestock', False):
        return
    if not lg_pieces or not lg_run:
        raise SystemExit('--livestock: the beasts live at the land-growth farms (--land-growth)')
    import livestock
    out_ = livestock.plan(lg_pieces, lg_run['lu'], sp, g_lg, road_segments=road_segments, water=river_water, sea=sea)
    print(f'livestock: {livestock.write(M, a.scene_name, out_["rows"])}')


PLAN_GROUPS = ('cwe_set_', 'cwe_tile_', 'cwe_baked', 'cwe_rivers', 'cwe_water', 'cwe_falls', 'cwe_lg_farms',
               'cwe_road_puddles')   # what a plan bakes again: the rest is the build's


def plan_stop(a, T, M, xs, towns, tiles, scene_obj_dirs, H, sp, cx0, cy0, meta, water_level, river_water, water_groups=((), '', ''),
              lg_run=None, lg_pieces=None, g_lg=None, road_segments=None, wplan=None, other_ways=()):
    """--stop-after-plan (R-132 M5, inspect before the build): the world's plan, with no navmesh, ground paint or flora. The heights,
    fine heights and water tables are already written; here the settlements' and battle tiles' pieces are baked by the build's own
    bake_pieces onto them, and the world's water groups joined, into the last build's own scene before its stream cut
    (scene.xscene.baked) with its settlement, tile and water groups taken out (PLAN_GROUPS). So the header, the spawn sets, the far
    stand-ins, the roads' and countryside pieces are the build's (vc11 dry run 11: on the template's scene every pack's header differed and
    the template's spawn sets stood unmoved). Written as the world's scene.xscene and its .baked copy (preview_build.py --plan then cuts the
    stream packs from it). Run it only under preview_build.py: its writes under Modules go to the plan's folder. With no built scene
    (a new world) the template's is used, as before."""
    sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3   # as the scene's write sets it
    # the plan's coarse heights, the grid terrain.bin would take (no terrain.bin is written here): the inspector judges the plan's
    # pieces on them (inspector/grounds.PLAN_COARSE; R-132 asset kits 11-29: it read the last build's terrain.bin, a stale copy).
    # open() itself, so preview_build's redirect takes the write to the plan's folder.
    with open(os.path.join(M, f'plan_coarse_{a.scene_name}.npz'), 'wb') as fh_pc:
        np.savez(fh_pc, H=np.asarray(H, np.float32), sp=np.float64(sp))
    # the coarse heights as this plan leaves them (a plan writes no terrain.bin): the inspector's own.py seats our models' 'auto'
    # heights on them as CustomAssets does on the built world's (R-134: --own-yards raises them under our buildings' yards)
    with open(os.path.join(M, f'terrain_coarse_plan_{a.scene_name}.npy'), 'wb') as fh_cp:
        np.save(fh_cp, np.stack([H.astype(np.float32), np.full_like(H, sp, np.float32)]))
    baked = os.path.join(M, 'SceneObj', a.scene_name, 'scene.xscene.baked')
    if os.path.exists(baked):
        xs_, nd = drop_top_entities(open(baked, encoding='utf-8').read(), PLAN_GROUPS)
        print(f'plan: the last build\'s scene, {nd} settlement, tile and water groups taken out to be made again')
    else:
        xs_ = strip_template_entities(xs)
        print('plan: no built scene in the module (a new world): the plan\'s scene is the template\'s')
    n = 0
    lg_xml = ''
    if towns and a.bake_settlements:
        if lg_pieces and lg_pieces['placed']:
            # R-122 farm pieces (and --land-growth-farm-yard's): settled on the fine heights and written as the build does
            # (settle_lg_fine before its navmesh cut, then the props bake with their footprints, pieces_xml on the bake's ground),
            # so the plan's cwe_lg_farms and tile props are the build's.
            settle_lg_fine(lg_pieces, M, a.scene_name, cx0, cy0, g_lg, H, sp)
            write_livestock(a, lg_pieces, lg_run, M, sp, g_lg, list(road_segments or ()) + list(other_ways or ()), river_water, (sea + 0.3) if 'water' in meta else None)
        xs_, _, ground_t, _, _ = bake_pieces(a, xs_, towns, tiles, scene_obj_dirs, M, H, sp, cx0, cy0, meta, sea, water_level, river_water,
                                             lg_run=lg_run, road_segments=road_segments, lg_pieces=lg_pieces)
        n = len(towns)
        if lg_pieces and lg_pieces['placed']:
            if lg_pieces['placed']:
                import land_growth_build as lgb_p
                lg_xml = lgb_p.pieces_xml(lg_pieces, ground_t)
        if a.flora_cells_all:
            # R-127 asset 6, lane hedges: the flora stage's hedge instances alone (lane_hedge_rows, the same clears), as region files of
            # their own (hedge_dir plan=True) that the inspector reads in place of the build's hedges; no hedges: the folder empty.
            import flora_cells
            modules = os.path.dirname(os.path.abspath(M))
            res_ = flora_cells.Resolver(modules)
            rows_ = lane_hedge_rows(road_segments, ground_t, towns, cx0, cy0, sp, river_water, lg_run, lg_pieces, other_ways,
                                    hedge_sea(meta), ways_from=(M, a.scene_name)) \
                if (a.lane_hedges and road_segments) else []
            ha_ = flora_cells.extra_records(rows_, res_, modules, (cx0, cy0), roads=flora_road_clear(a, road_segments, ways_from=(M, a.scene_name, cx0, cy0, towns)),
                                            road_margin=a.flora_clear_roads or 0.0,
                                            footprints=flora_feet(a, M, lg_run, lg_pieces, wplan, cx0, cy0) if rows_ else None,
                                            footprint_margin=a.flora_footprint_margin)
            fs_ = flora_cells.write_extra(hedge_dir(M, a.scene_name, plan=True), a.scene_name, ha_, res_, trees_native=a.flora_trees_native)
            print(f'plan: lane hedges {len(ha_)} of {len(rows_)} instances in {len(fs_)} region files -> {hedge_dir(M, a.scene_name, plan=True)}')
            T.lap('plan hedges (plan stop)')
    # The world's water groups, joined as the scene's write joins them (the stream cut then writes water_planes_<world>.tsv from
    # them: without them the plan had none, and the water field read a deleted table).
    river_planes, water_xml, falls_xml = water_groups
    import rivers
    extra = ((lg_xml + NL if lg_xml else '') + (rivers.planes_xml(river_planes) + NL if river_planes else '') + (water_xml + NL if water_xml else '')
             + (falls_xml + NL if falls_xml else ''))
    end = xs_.rfind('</entities>')
    if extra and end >= 0:
        xs_ = xs_[:end] + extra + xs_[end:]
    d = os.path.join(M, 'SceneObj', a.scene_name)
    os.makedirs(d, exist_ok=True)
    for f in ('scene.xscene', 'scene.xscene.baked'):
        with open(os.path.join(d, f), 'w', encoding='utf-8', newline='') as fh:
            fh.write(xs_)
    T.lap('plan bake (plan stop)')
    if getattr(a, 'graph_roads', False) and road_segments:
        # --graph-roads (D067): the stretches the painter would add, from the plan's road graph and the painter's own roads (the plan
        # paints nothing); a doubled road stops the plan as it would the build. graph_roads_plan_<world>.tsv lists them.
        import graph_roads
        import native_ground as ng_gr
        _, line_, _ = graph_roads.paint_plan(os.path.join(M, f'native_road_graph_{a.scene_name}.tsv'), ng_gr.painter_roads(road_segments, (), cx0, cy0),
                                             table=os.path.join(M, f'graph_roads_plan_{a.scene_name}.tsv'))
        print('plan: ' + line_)
    print(f'plan: stopped after the fine heights, water and the props bake (--stop-after-plan): {n} settlements and '
          f'{len(tiles) if (tiles and a.battle_tiles) else 0} battle tiles baked; no navmesh, ground paint, terrain.bin or flora', flush=True)


def run_sight_raster(M, scene_name):
    """R-92 line of sight (tools/design/LINE_OF_SIGHT.md 3.1): the sight map beside the world's other tables, from the world
    just written. Its gates print GATE FAILED; any error costs the sight map, not the world (line_of_sight then answers as
    without it)."""
    try:
        import sight_raster
        import sight_gate
        rc = sight_raster.make(M, scene_name, os.path.join(HERE, '.cache'), M, make_heights=True)
        if rc == 0:
            rc = sight_gate.gate(M, scene_name, cache=os.path.join(HERE, '.cache'))
        print('sight map: ' + ('written, gates passed' if rc == 0 else 'written, but a GATE FAILED (see above)'))
    except (Exception, SystemExit) as e:   # (its gates and missing inputs raise SystemExit)
        print(f'sight map FAILED, line_of_sight will find none for this build: {type(e).__name__}: {e}')


def log_args(argv):
    """The command line, one line at the start of the log (the oddity gate's A9 checks that every switch on it ran)."""
    print('builder args: ' + ' '.join(argv), flush=True)


def level_guard_arg(text):
    """--hybrid-level-core-guard MOVE,SPREAD[,all|any][,sea=P] -> (move, spread, 'all' | 'any', sea % or None); '' -> None."""
    if not text:
        return None
    f = [x.strip() for x in text.split(',')]
    bad = f'--hybrid-level-core-guard wants MOVE,SPREAD[,all|any][,sea=P] (metres, percent) or fit[,M], got {text!r}'
    if f[0] == 'fit':
        # ('fit', M): the level whose seam fits better (settlements.apply_terrain); today's kept when it fits over M m better
        try:
            margin = float(f[1]) if len(f) > 1 else 1.0
        except ValueError:
            raise SystemExit(bad)
        if len(f) > 2 or margin < 0:
            raise SystemExit(bad)
        return ('fit', margin)
    try:
        move, spread = float(f[0]), float(f[1])
    except (ValueError, IndexError):
        raise SystemExit(bad)
    mode, sea = 'all', None
    for x in f[2:]:
        if x in ('all', 'any'):
            mode = x
        elif x.startswith('sea='):
            try:
                sea = float(x[4:])
            except ValueError:
                raise SystemExit(bad)
        else:
            raise SystemExit(bad)
    if move < 0 or spread < 0 or (sea is not None and sea < 0) or len(f) > 4:
        raise SystemExit(bad)
    return (move, spread, mode, sea)


def level_decision(path):
    """--hybrid-level-core-from FILE, read when the builder starts (the coordinator 2026-11-12: the whole-map build waits in the
    queue while the level census runs ahead of it; the census's decision is this file). Its first non-blank line: 'off', 'on',
    or 'on MOVE,SPREAD[,all|any][,sea=P]' (the guard). Missing, unreadable or anything else: off. -> (on, guard, why)."""
    try:
        line = next((l.strip() for l in open(path, encoding='utf-8-sig') if l.strip()), '')
    except OSError as e:
        return False, None, f'{path} not readable ({e.__class__.__name__}): off'
    w = line.split(None, 1)
    if not w or w[0].lower() == 'off':
        return False, None, f'{path} says {line!r}: off'
    if w[0].lower() != 'on':
        return False, None, f'{path} says {line!r} (not on / off): off'
    if len(w) == 1:
        return True, None, f'{path} says {line!r}: on, no guard'
    try:
        g = level_guard_arg(w[1])
    except SystemExit as e:
        return False, None, f'{path}: {e}: off'
    return True, g, f'{path} says {line!r}: on, guard {g}'


def sea_guard_arg(text):
    """--hybrid-sea-guard REF.tsv[,PP] -> {'ref': {id: (dz, coastal)}, 'pp': PP} (settlements.SEA_GUARD). REF.tsv: id, dz, coastal (0/1)
    per line ('#' comments), as tools/world/sea_guard_ref.py writes it from a build log."""
    path, _, pp = text.partition(',')
    ref = {}
    for line in open(path, encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        c = line.rstrip('\n').split('\t')
        ref[c[0]] = (float(c[1]), c[2].strip() == '1')
    if not ref:
        raise SystemExit(f'--hybrid-sea-guard: no levels in {path}')
    return dict(ref=ref, pp=float(pp) if pp else 2.0)


def village_trees_arg(text):
    """--hybrid-village-trees CLEAR,BAND -> [clear, band] (m); '' -> [0, 0] (off)."""
    if not text:
        return [0.0, 0.0]
    try:
        clear, band = (float(v) for v in text.split(','))
    except ValueError:
        raise SystemExit(f'--hybrid-village-trees wants CLEAR,BAND in metres, got {text!r}')
    if not 0.0 <= clear <= band or band <= 0.0:
        raise SystemExit(f'--hybrid-village-trees: need 0 <= CLEAR <= BAND and BAND > 0, got {text!r}')
    return [clear, band]


def ring_mask_meet_init(native_ground, towns, a):
    """--ring-mask-meet N: the painter's switch, and with N = 1 the hybrid cores it applies to (a function: main() takes no new
    locals; HYBRID_CORES is read by the painter only through the switches that use it, so filling it here changes nothing else)."""
    native_ground.RING_MASK_MEET[0] = int(getattr(a, 'ring_mask_meet', 0) or 0)
    if native_ground.RING_MASK_MEET[0]:   # (N = 2 too: a hybrid core's ring then starts the world's masks at its core edge)
        native_ground.HYBRID_CORES.update({t.id: 1 for t in towns if getattr(t, 'hybrid', None)})
    if native_ground.RING_MASK_MEET[0]:
        where = (f"{len(native_ground.HYBRID_CORES)} hybrid cores' blend rings" if native_ground.RING_MASK_MEET[0] == 1
                 else "every settlement's blend ring")
        print(f'native ground: --ring-mask-meet {native_ground.RING_MASK_MEET[0]}: blades and boost meet at the middle of {where} '
              f'(tree roles keep the gap)')


def coast_keep_port_ways(H, sp, towns, sea, T, lock, cx0, cy0):
    """--coast-keep-port-ways (S5 16-11: coast_fix lifted a bar at the sea + 0.1 m across 7 harbours' ways out in hyw): each sea
    port's way out of water, found and dredged before coast_fix (port_coast_keep.ways / apply). -> the mask coast_fix keeps."""
    import port_coast_keep as pck
    import road_data as rd
    ports_ = [(t_.id, float(t_.world[0]), float(t_.world[1]), float(getattr(t_, 'outer', t_.radius)))
              for t_ in towns if t_.kind == 'port' and not getattr(t_, 'river_port', False)]
    keep, dredge, rep = pck.ways(H, sp, ports_, sea, campaign_sea=np.isin(T, [rd.TERRAIN['CoastalSea'], rd.TERRAIN['OpenSea']]),
                                 lock=lock, origin=(cx0, cy0))
    n_dr = pck.apply(H, keep, dredge)
    kept = {k: v for k, v in rep.items() if v['status'] == 'kept'}
    print(f'ground shape: coast keeps port ways -- {len(kept)} of {len(ports_)} sea ports given a way out of water ({int(keep.sum())} '
          f'vertices, {n_dr} dredged to {pck.DREDGE:g} m under the sea); ' + '; '.join(f'{k} {v["length"]:.0f} m' for k, v in sorted(kept.items())))
    for k, v in sorted(rep.items()):
        if v['status'] not in ('kept', 'joined'):
            print(f'    {k}: {v["status"]}')
    return keep


def hybrid_tree_band_paint(native_ground, towns, a):
    """--hybrid-village-trees: the painter's band per hybrid village (the tile flora reads Settlement.tree_band itself)."""
    native_ground.HYBRID_TREE_BAND.clear()
    if not (a.hybrid and a.hybrid_village_trees):
        return
    import hybrid_build
    native_ground.HYBRID_TREE_BAND.update(hybrid_build.tree_band_paint(towns))
    print(f'native ground: --hybrid-village-trees {a.hybrid_village_trees} on {len(native_ground.HYBRID_TREE_BAND)} hybrid villages')


def wild_window_(a, H, sp, meta, road_segments):
    """wild_build.plan's window: the scene's size, the sea and the carriageways (window metres)."""
    import roads
    sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) if 'water' in meta else None
    return dict(size=(min(H.shape) - 1) * sp, sea=sea,
                roads=[(s['pts'], float(s.get('half') or roads.TIERS[s['tier']]['half'])) for s in road_segments or ()
                       if not {'footpath', 'track'} & set(s.get('flags') or ())])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir'); ap.add_argument('scene_name')
    ap.add_argument('--nodes', type=int, default=40)
    ap.add_argument('--max-layers', type=int, default=0, help='ground layers kept per node (0 = all); the engine holds at '
                    'most 2048 node-layer weight masks')
    ap.add_argument('--center-x', type=float, default=None); ap.add_argument('--center-y', type=float, default=None)
    ap.add_argument('--template', default='battle_terrain_001')
    ap.add_argument('--node-size', type=float, default=None, help='metres per node (default: template); vertex spacing is kept')
    ap.add_argument('--navmesh-quad', type=float, default=16.0, help='scene navmesh grid size in metres')
    ap.add_argument('--midx-px', type=int, default=256, help='MIDX map pixels per node (vanilla 256)')
    ap.add_argument('--verts', type=int, default=None, help='vertices per node side, 2^k+1 (default: keep template spacing)')
    ap.add_argument('--no-settlement-navmesh', action='store_true', help='grid navmesh only (settlement navmesh loaded at runtime)')
    ap.add_argument('--mem-profile', default=None, metavar='PATH', help='RAM of the build and its workers by printed stage, '
                    'every 0.5 s, into PATH.csv and PATH.summary.txt (bigmap/memprobe.py; BIGGER_MAP_PLAN step 1)')
    ap.add_argument('--no-prt-store', action='store_true', help='skip the native probe store stage (prt_native_stage.py, up to ~8 minutes)')
    ap.add_argument('--prt-pilot', default='', help='baked GI pilot (S2, B4.4): settlement ids, comma-separated (one grid per scene, '
                    'the first is used), whose native prt_data.bin is re-gridded into this world scene (tools/world/prt_regrid.py); '
                    'empty = none, as before')
    ap.add_argument('--no-river-flow', dest='river_flow', action='store_false',
                    help='river water planes without flow (rivers.plane_flow: direction, speed, foam per plane; RiverFlow.cs)')
    ap.add_argument('--water-stream', action='store_true', help='with --water-fill: the planes go to water_planes_<scene>.tsv '
                    'in the module folder (created near the player at runtime by WaterStreamer) instead of the scene')
    ap.add_argument('--water-fill', action='store_true', help='settlement water and river reaches as bodies on the final '
                    'terrain (water_fill.py): planes clipped to each bed, levels kept within their rim; replaces the S1/S2 planes')
    ap.add_argument('--long-bridges', action='store_true', help="bridges over navigable water as long, low, many-arch arcades (s5_long_bridges_design.md), "
                    "the roads turned square to the channel over their spans (bridges.square_roads, with --rivers): "
                    "every road crossing of a navigable channel a bridge (stone T1 / T2, timber T3), the deck at least bridges.DECK_CLEAR over the water, "
                    "the pieces at their native length with one navigation arch")
    ap.add_argument('--bridge-deck-clear', type=float, default=None, metavar='M', help="--long-bridges: a navigable bridge's deck at least M "
                    "over the water (default bridges.DECK_CLEAR, 7 m: an estimate until the War Sails hulls' freeboard is dumped)")
    ap.add_argument('--bridge-one-per-place', action='store_true', help='stop the build when two bridges share a place (bridge_places; off: the count is only printed)')
    ap.add_argument('--bridges-every', action='store_true', help='bridges.choose: crossings away from the campaign map\'s bridge sites too, with timber bridges on the small ones')
    ap.add_argument('--countryside-road-sites', action='store_true', help='countryside: work sites within 150 m of a road where their ground allows (47 %% were over 300 m away on build 57)')
    ap.add_argument('--countryside-quarries', action='store_true', help='countryside: a stone quarry for each town on steep rock near a road, with workers (none on build 57)')
    ap.add_argument('--mills-on-water', action='store_true', help='wild_build: watermills snap to the water the fill kept (a mill with none within its reach is left out)')
    ap.add_argument('--streams', type=float, default=0.0, metavar='KM2', help='streams.py: streams the map does not draw, draining at least KM2 (a prototype; 0 = none)')
    ap.add_argument('--river-budget', type=float, default=15.0, metavar='M', help='rivers.plan: how far a navigable reach may lower its valley floor (default 15)')
    ap.add_argument('--river-local-budget', default='', metavar='X,Y,R,B[;...]', help="rivers.plan: navigable points within R m of (X, Y) "
                    "are planned with budget max(--river-budget, B) -- Hargard's pass (coordinator-2 2026-11-16); with --river-nav-cut the carve "
                    "cuts them to the plan's depth; off by default")
    ap.add_argument('--river-network-check', type=float, default=0.0, metavar='PCT', help='a window build stops when its own river network differs from the full map\'s by more than PCT %% of its length '
                    '(sea link, kind, direction, missing or extra; 0 = only print, the default; no effect with --river-network-full)')
    ap.add_argument('--river-network-full', nargs='?', const='relink', default='', metavar='PLANJSON', help="a window build takes the full map's river network, cut to the "
                    "window (sea links, kinds and directions the window's own network gets wrong; rm89: 57 %% of its river length), instead of tracing the window alone. PLANJSON: the full "
                    "world's ship_lanes_plan json: a river leaving the window opens for navigation only where that plan is navigable at the cut. Off by default; no effect on a full-map build")
    ap.add_argument('--river-ridge-except', default='', metavar='NAME:X,Y,R[;...]', help='rivers.plan, exemptions from the ridge pass rule (the user, 2026-11-22: one river only, '
                    'mouth:18951,21277,150): a closed stretch with a point within R m of (X, Y) is not passed. Off (empty) by default; the rule itself is unchanged')
    ap.add_argument('--river-ridge-pass', default='', metavar='X,L', help='rivers.plan, the ridge pass rule (the user, 2026-11-04): navigation passes '
                    'a stretch over the budget when the bed comes back within it upstream on the same line, the stretch at most X m over and '
                    'L m long (A7_3\'s outlet ridge; build 68: 10,500). The plan log lists the ridges cut')
    ap.add_argument('--river-upland', type=float, default=0.0, metavar='STEP', help='rivers.plan: the campaign-navigable water left closed '
                    '(above the heads, inland) navigable at its own level, flat reaches stepping down at weirs of about STEP m, carved '
                    'as deep and wide as navigable; writes ship_levels_<scene>.bin for ShipLevelPatch (s5_inland_nav_design.md; 0 = off)')
    ap.add_argument('--river-nav-relink', action='store_true', help="rivers.plan: a sea-joined navigable line opens where the network "
                    "gave it no downstream line or a stream one (the campaign's ~127 km of navigable river against 7.5 km planned in build 64)")
    ap.add_argument('--river-past-bridges', action='store_true', help='rivers.plan: a bridge site does not end navigation')
    ap.add_argument('--ship-lanes-plan', action='store_true', help="write ship_lanes_plan_<scene>.json (the plan's navigable centreline points, "
                    "channel half widths, flow, and the bridges' spans and decks) for ship_lanes.py --plan: lanes from the build's own plan, "
                    "not the campaign's river lines (s5_ship_lanes_v2_design.md; 68's lanes kept 21.6 of the plan's 49.4 km)")
    ap.add_argument('--river-width-from-map', nargs='+', default=None, metavar='NAV UP | battle | battle-nav',
                    help="rivers.channel_width: a navigable channel NAV x the campaign river band's own width, an upper one UP x it "
                         '(at least 40 / 12 m; 0 = that kind as before, the clamped third / quarter). Build 62 drew 0.13-0.15 of the band. '
                         "'battle': each point the water width of the river battle map the game loads there (river_data.battle_widths; "
                         "the user, 2026-11-03), navigable at least 40 m; 'battle-nav': the navigable channels so, the upper ones as before "
                         "(a non-navigable river has no naval battle map)")
    ap.add_argument('--river-max-trench', type=float, default=0.0, metavar='M', help="rivers.plan: an upper reach's water at "
                    "most M m under its lower bank, the drop gathered at the raise's foot (0 = off; build 62: 20-25 m trenches)")
    ap.add_argument('--bridge-channels', action='store_true', help='with --rivers: under each bridge deck the planned channel cut to '
                    "the carve's bed, the approach ramps kept off the planned channel, and a bridge over no planned channel dropped "
                    '(bridges.channel_cut; build 62: 7 of 12 dry decks over ground 6-20 m above their plan)')
    ap.add_argument('--land-growth', default='', metavar='DIR', help='R-122 (off by default): a land-growth run of this window '
                    '(tools/world/land_growth.py on its --river-plan-dump): its lanes and roads laid with the roads, its tracks and '
                    'footpaths with the countryside paths, its fields / pasture / wet meadow / gardens painted over the ground')
    ap.add_argument('--land-growth-graph', action='store_true', help="R-122 / R-125 (off by default; with --land-growth): the run's lanes and roads as edges of "
                    "native_road_graph, joined to the roads and gates they meet, so the campaign's parties can take them (land_growth_roads.py)")
    ap.add_argument('--land-growth-places', action='store_true', help="R-122 (off by default; a window build with --land-growth of a run 7): the run's inns, alehouses, "
                    "mills and crosses built by wild_build, the game's wilderness_sites the run's own, and land_places / land_causes / land_trips written (land_growth_places.py)")
    ap.add_argument('--land-growth-own-buildings', action='store_true', help="R-134 (off by default; with --land-growth-places): our own buildings where the "
                    "land run gives a reason (land_growth_own.py): a chapel or a church at a grown hamlet, a charcoal clamp at a village's wood, a castle's "
                    "watchtower on its high ground, a toll at a town's great bridge; own_buildings_<scene>.tsv lists each with its cause")
    ap.add_argument('--own-yards', action='store_true', help="R-134 (off by default): a levelled yard under each of our own buildings "
                    "in a window (wild_build's polys), on the final fine heights after --native-seat: filled up to the highest ground under "
                    "the footprint, a 14 degree bank round it, the coarse heights raised and the asset rows given auto+dz (own_yards.py); "
                    "census own_yards_<scene>.tsv; the inspector's O1 judges it")
    ap.add_argument('--own-yards-feet', action='store_true', help="R-134 D144 (off by default; with --own-yards): the wall foot. A "
                    "strip own_yards.FOOT_CELLS fine quads round each yard stays at its level (the uphill ground cut to it, at most "
                    "CUT_MAX m, and not lifted to the coarse), so no wall stands in its slope; our buildings outside every site's yard "
                    "(the motte's nonav gate tower) get a yard of their own (own_yards.loose_polys)")
    ap.add_argument('--land-growth-pieces', action='store_true', help='R-122 (off by default; with --land-growth): farmsteads and '
                    "hamlet houses at the run's farmsteads and hamlets, native Vlandian pieces of measured size (land_growth_build.KITS), "
                    'baked static, each cut out of the navmesh (nav_obstacles), their yards painted')
    ap.add_argument('--land-growth-deserted', action='store_true', help='R-122 (off by default; with --land-growth-pieces): the run\'s '
                    'deserted houses as what is left of them, by cause, age and culture: low grassed footings of field stones, a chimney '
                    'stub, elder and bramble, a lone tree; a fallen gable when younger (land_growth_build.KITS deserted_*; the relay 11-23)')
    ap.add_argument('--land-growth-deserted-bare', action='store_true', help='with --land-growth-deserted: the ruins\' stones only, no '
                    'shrubs and no tree (D056: rm89v5 crashed at the start; the split)')
    ap.add_argument('--land-growth-olives', action='store_true', help='R-122 (off by default; with --land-growth): the olive ground of the run '
                    'a grove of olive trees in rows along the strips of its furlong, not strips of corn; trees_dry (the Mediterranean woods) '
                    'olive only, a palette-key change (native_ground.OLIVE_GROVES)')
    ap.add_argument('--land-growth-pieces-inline', action='store_true', help='R-122 / D056 step 3 (off by default; with --land-growth-pieces): '
                    'write each farm piece as its prefab\'s own entity (physics, components, children; nested prefab references too), '
                    'not a prefab="..." reference -- in case the load limit is on prefab instances as such (land_growth_build.inline_entity)')
    ap.add_argument('--land-growth-vine-work', action='store_true', help='R-125 (off by default; with --land-growth-vine-plots, --land-growth-work and --land-growth-work-kinds): a vine plot inside each vine gang\'s work ring first (the rings laid without the navmesh before the bays are cut, nearest a way first, the bays within 0.6 r - 2 m of the middle), then the plots by the ways with what is left of the budget; the furlong rows take those rings first (relay 11-24: at the vineyard gang the painted rows read as grass)')
    ap.add_argument('--land-growth-ruin-walls', action='store_true', help='R-122 (off by default; with --land-growth-deserted): the '
                    "ruins' walls as lines of the fallen-wall rubble heap at half size (1.0 m) and the chimney stub at 1.5, the growth "
                    "behind the back wall; with --land-growth-ruin-growth the floor and the weed ring on the house's own centre, every "
                    'texel the floor touches kept short, the undergrowth behind the house only (relay 11-24, rm89vc2: the old '
                    'footings hid in the grass; land_growth_build.RUIN_WALLS)')
    ap.add_argument('--land-growth-ruin-growth', action='store_true', help='R-122 (off by default; with --land-growth-deserted): each deserted '
                    'house\'s ground gone back -- tall grass, patches of undergrowth -- painted flora under the kit\'s shrubs and beech; '
                    'with --land-growth-deserted-bare a holder\'s lone tree painted instead (land_growth_build.ruin_grounds)')
    ap.add_argument('--land-growth-vines', action='store_true', help='R-122 (off by default; with --land-growth): the vine ground of the run '
                    'in rows of hoed soil every 2.2 m along the strips of its furlong, grass between, not strips of corn (land_growth_build.VINE_ROW)')
    ap.add_argument('--land-growth-crop-feather', type=int, default=0, metavar='N', help='S5 vc16 review (off by default: 0; with '
                    '--land-growth): the field wheat thins out over the N texels nearest its edge, with a per-metre value noise, so an '
                    'edge at an angle to the flora grid breaks up raggedly instead of standing as texel steps; base_soil stays under it '
                    '(land_growth_build.crop_feather; 2-3 suggested)')
    ap.add_argument('--land-growth-meadow-trees', action='store_true', help='R-155 gap 3 (off by default; with --land-growth): lone '
                    'trees (~0.45 a ha of open land) and copses of 3-7 broadleaf discs on the open grazed land -- pasture, meadow, rough, '
                    'scrub -- never on fields, verges, headlands, yards, garths, paths, groves, vines or ruins (land_growth_build.meadow_tree_discs)')
    ap.add_argument('--land-growth-vine-ground', action='store_true', help='D063 (off by default; with --land-growth-vines): the vine '
                    'ground hoed bare -- the region\'s earth (earth_steppe) with a little flat grass texture, no flora role -- instead of '
                    'rows the 6.36 m weight texel cannot hold (they read as short grass: tall tufts and shrubs through the vines; '
                    'base_soil\'s flora is wheat) (land_growth_build.VINE_EARTH)')
    ap.add_argument('--land-growth-vine-plot-r', type=float, default=None, metavar='M', help='D063 (default: '
                    'land_growth_build.VINE_PLOT_R, 10 m; with --land-growth-vine-plots N): a plot\'s reach round its anchor -- fewer, '
                    'bigger plots under the same instance budget (the vc6 plots read as garden patches)')
    ap.add_argument('--land-growth-vine-tinted', action='store_true', help='D063 (off by default; with --land-growth-vine-plots N): the '
                    'bays are the tinted cwe_vineyard_a1..b3 (CalradiaWorldEngine/Prefabs/cwe_vines.xml, claude/r-127-vines: native\'s bay, '
                    'its leaves from lime to the summer shrubs\' green), vineyard_end native; stops when the source tree has no such prefab')
    ap.add_argument('--land-growth-vine-plot-ground', action='store_true', help='D063 (off by default; with --land-growth-vine-ground '
                    'and --land-growth-vine-plots): each vine bay\'s bed (land_growth_build.VINE_BED_R round it) is vine ground too, so a '
                    'plot on a small patch of vine ground does not read as its neighbours\' grass on the 6.36 m texel (fb2 11-25: '
                    'rm89vc6\'s vine_plot stood on plain grass, earth 0.35 under its bays)')
    ap.add_argument('--land-growth-vine-plots', type=int, default=0, metavar='N', help='R-122 (off by default: 0; with --land-growth-pieces '
                    'and --land-growth-vines): native vineyard bays on the painted rows of the vine pieces nearest the ways, at most N prefab '
                    'instances (D056: the load-crash line), each cut from the navmesh (land_growth_build.vine_plots)')
    ap.add_argument('--land-growth-garths', action='store_true', help='R-122 (off by default; with --land-growth): every house the build '
                    'stands up keeps a garth sized from its household, a dwelling its kitchen garden, and a worn path to the nearest way; '
                    'the strips stop at their edge (land_growth_build.garths)')
    ap.add_argument('--land-growth-road-headland', type=float, default=0.0, metavar='M', help='road phase 2 (0 = off; with '
                    '--land-growth-garths): a headland of tall grass M m wide between a way\'s verge (short grass, then) and its crop, so the '
                    'plough stops at a grass strip, not at the road\'s edge (rm89vc8: the roads read as "areas where there\'s not wheat")')
    ap.add_argument('--land-growth-verge-texel', action='store_true', help='D059 / R-89 (off by default; with --land-growth-garths): the '
                    'road verge tested on each weight texel\'s whole square, not its centre -- the reach grown by half the texel\'s diagonal '
                    '(+4.5 m at 6.36 m a texel), so no crop texel paints onto a way (land_growth_build.masks, cfg verge_texel)')
    ap.add_argument('--land-growth-woods', action='store_true', help='R-122 (off by default; with --land-growth and --tile-flora): '
                    "the fields stop at the tile trees -- no crop under a crown, a headland of grass a few metres past it "
                    '(land_growth_build.tile_tree_points: where flora cells will put them, planned before the ground painter)')
    ap.add_argument('--nature-woods', action='store_true', help='R-122 dense woods (off by default; with --land-growth): the run\'s woods and the commons past the flocks\' reach as dense stands on the painter\'s tree layers (engine flora, no prefabs; '
                    'nature_woods.py, tools/design/NATURE_VALLEY.md)')
    ap.add_argument('--nature-woods-target', type=float, default=450.0, metavar='STEMS', help='--nature-woods: stems a hectare in '
                    'a closed stand (450: the user\'s look 300-600; native\'s wooded median 396)')
    ap.add_argument('--land-growth-islands', type=float, default=0.0, metavar='HA', help='R-122 (0 = off, the default; with --land-growth): '
                    'pieces of crop under HA hectares that touch no field and no road are not painted (gaps between trees; the relay '
                    '11-22; 0.2 is the size picked; land_growth_fields.islands)')
    ap.add_argument('--land-growth-work', action='store_true', help='R-121 week 5 / R-122 (off by default; with --land-growth and '
                    "--countryside): the people plan's data from the run -- a field / pasture row per furlong in native_worksites, the "
                    'rank column of native_road_graph, native_land_paths (land_growth_work.py; SARGOT_PEOPLE.md section 10)')
    ap.add_argument('--land-growth-work-kinds', action='store_true', help='with --land-growth-work (off by default): the other planned land '
                    '(vine, olive, flax, garden, meadow) gets field rows in native_worksites too, its kind as the crop word, for the game\'s '
                    'field_work_plan (land_growth_work.LAND_KINDS; S5 11-23: Sargot\'s market gardens and vines had no work site)')
    ap.add_argument('--keep-ng-work', action='store_true', help="leave the ground painter's work folder (ctx.pkl and its arrays, in the "
                    'cache as ng_work_<pid>) for an offline dump of what the painter assigns (R-122 painter_dump.py); off by default')
    ap.add_argument('--land-growth-dump', default='', metavar='PATH', help='R-122: save the heights after the rivers, water and '
                    'buildings (npz: H, cx0, cy0, sp) for land_growth.py --heights')
    ap.add_argument('--river-plan-dump', default='', metavar='PATH', help='pickle the river plan input to PATH, to try its rules offline '
                    '(the plan-time heights, before any carve; the lines with their widths; the plan settings)')
    ap.add_argument('--stop-after-water', action='store_true', help="the fast preview (tools/world/preview_build.py): stop after the "
                    "settlements, roads, rivers, water and buildings and their reports on the coarse heights, before the fine heights, navmesh, "
                    "ground and flora (~16 of ~50 min); nothing of the world is written past that point")
    ap.add_argument('--stop-after-plan', action='store_true', help="R-132 M5, the inspector's dry run (tools/world/preview_build.py --plan): "
                    "stop after the fine heights, the water tables and the settlements' and battle tiles' props bake (the build's own "
                    "bake_pieces), before the navmesh, ground paint and flora; the plan's scene holds only those pieces")
    ap.add_argument('--river-plan-stop', action='store_true', help='with --river-plan-dump: stop the build there (a short run for a plan replay)')
    ap.add_argument('--water-under-bridges', action='store_true', help="the water fill's road mask leaves out the bridge spans (as the river "
                    "carve's road lock does): the bed under a bridge is carved and its reach floods under it, not stopping at the road on "
                    "each side (build 60: town_N4's stone bridge over a dry gully, S1's water shots 2026-11-02)")
    ap.add_argument('--water-final-redo', action='store_true', help='the water fill again on the final coarse heights, after the passes '
                    "that move the ground after it (cities, siege paths, below-sea pits), just before terrain.bin's heights are taken; "
                    'prints the open water edges before and after on those heights (water_fill.open_edges)')
    ap.add_argument('--water-redo-settled', action='store_true', help='with --water-final-redo: each body the first fill kept starts the '
                    'redo at the level it settled to, not its planned one, so the drop limit counts from there (build 62: the redo, on '
                    'ground the first fill had carved and bank-eased, left out 533 bodies against 312)')
    ap.add_argument('--road-water-cap', type=float, default=0.0, metavar='M', help='water_fill.road_water: raise road ground under a plane so T2 and T3 wade at most M m and T1 stays dry (0 = off)')
    ap.add_argument('--sea-strength', type=float, default=None, metavar='S', help="the scene's water_strength, the sea's wave "
                    'strength (the template has 5.0; native wat_naval_sea_g scenes 1.0, ocean scenes mostly 2.0); unset = as the template has it')
    ap.add_argument('--river-nav-cut', action='store_true', help="rivers.carve: a navigable point's window may be cut to the plan's own "
                    "depth there (its bed over the navigable bed + 5 m), not MAX_CUT 25 m: the ridge passes and the 28 m budget's deep "
                    "reaches were left as sills (ridge_beds69.py: 6 of 7 ridges over 30 m closed on 69). The lock still holds; the builder "
                    "reports each ridge's built bed, what the lock held and the cut walls' slope")
    ap.add_argument('--river-floodplain', action='store_true', help="rivers.carve: a floodplain shelf between the 10 m bank and the 18 deg valley "
                    "side, 1.5 x the channel's width (20-120 m, inside the campaign band) at about 3 deg (s5_natural_banks_plan.md: native's banks are "
                    "2-8 m up 25-50 m out, ours 8.7 m)")
    ap.add_argument('--river-shelf-past-band', action='store_true', help="with --river-floodplain: the shelf may reach past the campaign "
                    "band's edge, at least 40 m beside navigable channels (s5_banks70_proposal.md: since battle-nav widths a navigable channel "
                    "fills the band and its shelf was 0; 68's navigable banks climbed at 18 deg from the 1 m lip). Settlements' own ground "
                    "and the roads stay locked; the builder reports what the shelf lowered near roads, settlements and bridges")
    ap.add_argument('--river-cut-taper', type=float, default=0.0, metavar='B', help="rivers.carve: where a vertex needs a cut deeper than "
                    "MAX_CUT (25 m), the cut eases from its cut neighbours' back to the ground over about B m instead of stopping in a wall "
                    "(45-55 deg steps in valleys steeper than 18 deg); try 100. 0 = off")
    ap.add_argument('--river-cut-spikes', action='store_true', help="rivers.carve: a vertex MAX_CUT leaves standing inside a carved channel "
                    "(5 of its 8 neighbours cut) is cut too (S1's river ship sheet: a 19 m grass wedge at castle_village_V8_1's reach)")
    ap.add_argument('--water-drop-under-sea', action='store_true', help="the water fill's planes below the sea level left out: the global sea "
                    "stands over all ground under it, so such a plane is under the sea (S1's sheet: reach_867 at 17.7 m in town_V3's mouth, "
                    "the camera on its bank under the sea's surface, and its 471 m rectangle the bay's straight shoreline)")
    ap.add_argument('--flora-clear-water', action='store_true', help="the tile and settlement trees test the water fill's own levels too, not only "
                    "the planned upper reaches (S1's sheet: pines standing in town_V3's harbour water)")
    ap.add_argument('--water-sea-fine', type=float, default=0.0, metavar='S', help='after the fine heights: a flat streamed water plane '
                    'more than 0.3 m over the sea with more than S of the fine ground at its fill vertices under the sea is left out '
                    '(0 = off; 0.15 drops 69\'s 11 perched planes, sea_share_sim.py)')
    ap.add_argument('--water-shore-cut', action='store_true', help='after --water-sea-fine: a flat plane whose edge stands over lower '
                    'ground no other water covers is lowered to its spill level, passes repeated (a body follows); one left with under 4 '
                    'wet vertices, or alone at its level with under 4, goes (S5 water plan step 2: floating squares, hanging sheets, crest lines)')
    ap.add_argument('--settlement-sea-floor', type=float, default=-1.0, metavar='M', help="a settlement not levelled onto the sea is raised "
                    "so a percentile (--settlement-sea-floor-pct) of its footprint (inside its own ground; the scene's own water left out) stands at "
                    "least M over the world's sea (-1 = off; S5 water plan step 1: village_V2_1's fields 3.3-3.9 m under the sea in g2)")
    ap.add_argument('--settlement-sea-floor-pct', type=float, default=25.0, metavar='P', help="--settlement-sea-floor's percentile of the "
                    "footprint's ground (25: a riverside village's own banks, V2_1's down to 12 m, don't count as its fields)")
    ap.add_argument('--coast-grade', default='', metavar='R[,D]', help="coast_fix's lifted flats graded: R m more at D m (default 30) from "
                    "campaign water, rising from the shore (the sea's waves washed over flats at the sea + 0.1 m; V1 cut them in 8 m steps); "
                    "never into kept port ways or locked ground; off by default")
    ap.add_argument('--coast-keep-port-ways', action='store_true', help="coast_fix lifts no campaign land under the sea on a sea port's way "
                    "out (B9's lowest way from its berths to the open sea, through water only) and dredges that way to 2.5 m under the sea "
                    "(port_coast_keep.py; hyw: 7 harbours shut by a bar at the sea + 0.1 m); off by default")
    ap.add_argument('--road-coast-aware', action='store_true', help="D149 (default off; needs --rivers): the roads are routed on the "
                    "coast as coast_fix will leave it -- campaign sea outside the settlements' own ground is no road ground even where "
                    "a settlement's ring lifted it over the sea, since coast_fix lowers it to the sea - 1.5 m after the roads "
                    "(roads.sunk_by_coast; village_V6_3's track ran 380 m through the sea to its south gate in vc11 and vc13)")
    ap.add_argument('--settlement-sea-floor-bank', type=float, default=0.0, metavar='S', help="with --settlement-sea-floor: a settlement it "
                    "raised gets a bank out into the sea at slope S where its own ground ends at the water (0.6 = 31 deg), down to 3 m "
                    "under the sea; its port and the port's way out held (sea_bank.py; Makeb's sea wall, hw2's tour); 0 = off")
    ap.add_argument('--settlement-reach-ids', default='', metavar='ID:M[,ID:M...]', help="the world bends to meet these settlements over at "
                    "least M m (their base reach; the adaptive reach still stops at a neighbour's own ground): a gentler slope round a "
                    "lifted town (Makeb, S5 2026-11-15); empty (default) = as before")
    ap.add_argument('--settlement-sea-floor-keep-ports', action='store_true', help="with --settlement-sea-floor: a settlement it raises "
                    "leaves its own port's ground and a corridor to the open sea as they were (Makeb, hww 11-15: its port joined the sea "
                    "only 12 m up after the lift); off = as before")
    ap.add_argument('--settlement-sea-floor-ids', default='', metavar='ID[,ID...]', help="--settlement-sea-floor only for these "
                    "settlements (the Makeb lift, 2026-11-14: --settlement-sea-floor 1 --settlement-sea-floor-pct 5 --settlement-sea-floor-ids "
                    "town_K3); empty (default) = every settlement not levelled onto the sea, as before")
    ap.add_argument('--water-sea-whole-body', action='store_true', help='water_fill.drop_over_sea: a body that loses a plane over the sea loses them all, so none hangs with an open edge')
    ap.add_argument('--river-pools', action='store_true', help='rivers.plan: one water level a pool, not one a point (fewer, longer water bodies)')
    ap.add_argument('--water-shore-raise', action='store_true', help='R-121 (tools/design/WATER_ONE_SURFACE.md): after the last fill and the ribbons, the ground is raised up to 3 m wherever water '
                    '(lakes, rivers, the sea) ends over lower ground, never on settlements\' ground or roads, never by a fall, never under water (water_shore.py). Off by default')
    ap.add_argument('--water-one-surface', action='store_true',
                    help='R-121 (the user 11-21, "Yes" to resetting the water work; tools/design/WATER_ONE_SURFACE.md): water and '
                    'ground as one surface. Step A so far: each river line, inside its campaign band, takes the least-cost '
                    'course over the heights (the valley floor, near the campaign course), smoothed; the river plan then works '
                    'on that course. Off by default')
    ap.add_argument('--river-graded-banks', action='store_true',
                    help='R-50 / R-121 (coordinator-3: "graded banks, so rivers sit under their banks"; the user 11-16 on a river '
                    'mouth: "way too angular and square"): the carve\'s bank rises from the water\'s edge at 8.5 deg for 25 m, then '
                    'steepens to the 18 deg valley side; no 1 m bank step and no flat shelf (--river-floodplain\'s shelf is off '
                    'with it). The ribbons\' edges, which go in to where the ground stands 1.5 m over the water, end ~10 m under '
                    'the bank. Off by default')
    ap.add_argument('--river-bank-wander', type=float, default=0.0, metavar='A',
                    help='R-50 (the user 11-16 on a river mouth: "way too angular and square"): each side of an upper channel '
                    'wanders by up to +-A of its half width along the river (two slow waves, phases per line and side), so the '
                    'ground draws a waterline that is not a ruler line. 0 = off (the carve as before)')
    ap.add_argument('--river-recarve', default=None, metavar='TSV', help="R-133 (water_bake.py --recarve on a built world): its "
                    "water_recarve_<scene>.tsv lowerings applied to the channel beds after the carve and the bank rule (never on settlements "
                    "or roads), so the river's bankfull flow fits under its drawn level; the file must be for this grid; off: as before")
    ap.add_argument('--river-hydraulics', action='store_true', help='R-133 step 3 (hydraulics.py, with --river-slope-reaches): the ribbons\' speed and foam from 1D hydraulics (catchment discharge, Manning depth, Froude, falls with their jumps) instead of rivers.line_flow, and water_hydraulics_<scene>.tsv beside the ribbons; off: exactly as before')
    ap.add_argument('--river-confluence-cap', action='store_true',
                    help="D134 D (off): a trunk capped at a tributary that ends in sloped water even far under it (vc13's line 23 "
                         "over lines 6 / 7's saddle) and the bank rule's water index rebuilt every pass; water_slopes.CONFLUENCE_CAP. "
                         "12-01 plan gate: worse at the D143 junction (W4 6 -> 27): not for vc14")
    ap.add_argument('--river-leak-kinds', action='store_true',
                    help="D134 D (off): step C's leak count without junctions and falls (water meeting water); a count only, "
                         "no ground changes; water_surface.LEAK_KINDS")
    ap.add_argument('--river-overlap-join', action='store_true',
                    help="D134 (off): in the bank rule, a sloped channel whose own cross-section reaches into a lower channel's half "
                         "width comes down to that water where they meet (held with no ribbon past BANK_CUT): step C would cut its bank")
    ap.add_argument('--river-slope-reaches', action='store_true', help='R-50 stage 3 (water_slopes.py): every upper channel at least 16 m wide is ONE '
                    'surface sloping to the sea, level across, with fall lines only where the valley really drops; drawn as ribbons '
                    '(water_ribbons_<scene>.tsv, WaterRibbons.cs) instead of flat pools; the bank rule fixed by levees or a lower level. Off: as before. '
                    'NOT --water-sloped (stepping narrow pools as tilted sheets): the two work on different water -- the sloped channels never '
                    'become fill bodies, so --water-sloped, --river-pools, --water-monotone(-floor) and --water-falls act only on the narrow '
                    'channels and settlement water left to the fill; where such a run meets a sloped reach the ribbon is capped or falls to it, '
                    'no tilted sheet joins them. The redo (--water-final-redo / --water-redo-settled) starts from the same masked bodies, so it '
                    'never re-flattens a sloped reach')
    ap.add_argument('--river-slope-reaches-grade', type=float, default=0.02, metavar='G', help='--river-slope-reaches: the steepest the surface slopes between falls (m/m, default 0.02)')
    ap.add_argument('--river-slope-reaches-step', type=float, default=1.0, metavar='M', help='--river-slope-reaches: the least drop drawn as a fall line (default 1 m; less is a rapid)')
    ap.add_argument('--water-fill-banks', action='store_true', help='water fill: ease the banks of a river whose level came down, so it is no one-vertex trench')
    ap.add_argument('--water-falls', action='store_true', help='water fill (WORLD_FINISH_LIST 11): a step over 2.5 m between two finished '
                    'planes (a straight plane edge hanging over the lower water) gets a tilted sheet across its cell, as native draws river '
                    'steps; foam, a river sound and (over 8 m) a waterfall_a listed in water_falls_props_<scene>.tsv')
    ap.add_argument('--water-plane-skirt', action='store_true', help='water fill: a one-cell strip past each plane edge whose bank rises over the water, '
                    "so the waterline is the ground's own contour, not the 12.7 m grid's stair-steps (water_fill.skirts; the log gives the stair km)")
    ap.add_argument('--water-sloped', action='store_true', help="water fill: a run of stream pools stepping down (each step up to 3 m, "
                    "none wider than 80 m) drawn as tilted sheets, as native's streams on a slope (S1's build 63 cascade_EN9: 29 flat pools "
                    "stepping down castle_EN9's valley); best with --water-monotone")
    ap.add_argument('--water-monotone', action='store_true', help="water fill: a river reach never settles higher than the touching reach "
                    "planned above it (S1's build 63 cascade_EN9: 3 of 29 pools stood 0.85-2.35 m over the pool upstream)")
    ap.add_argument('--water-monotone-floor', action='store_true', help="with --water-monotone: a capped reach is judged against its planned level "
                    "(at most MAX_DROP over the cap), not the cap, so it is carved as settled instead of dropped (N4's gorge, builds 64-66, "
                    "WORLD_FINISH_LIST 7). Use with --water-fill-passes 40: the caps' cascade needs ~40 passes to settle")
    ap.add_argument('--water-fill-passes', type=int, default=6, metavar='N', help="water fill: passes at most until the kept bodies and "
                    "levels hold (default 6; build 66's fill was still capping at 6, 24 settle the base and 40 --water-monotone-floor)")
    ap.add_argument('--water-river-sill', type=float, default=0.0, metavar='M', help="water fill: a reach's rim gap of at most its levee "
                    "vertices may be raised up to M m, a lake's sill at its outlet (A7_3's lake, builds 64-66: its outlet gully carved to "
                    "the sea, 11.5 m under it; default 0: the 3 m river levee as before)")
    ap.add_argument('--water-cover-max', action='store_true', help="water fill: each body's planes as the largest rectangles first, not by halving: "
                    "fewer seams between a body's own planes (S1's build 63 watermill: a straight line where two of village_B1_1's planes meet)")
    ap.add_argument('--water-fill-stop', action='store_true', help='with --water-fill-dump: stop the build there')
    ap.add_argument('--water-fill-drop', type=float, default=3.0, metavar='M', help='water fill: how far a level may come down to stay within its rim before the body is left out (default 3: 2,186 of 4,124 bodies dropped on build 57)')
    ap.add_argument('--water-fill-river-levee', type=int, default=0, metavar='N', help='water fill: a river reach may raise a rim gap of at most N vertices instead of lowering its level (default 0, settlements 80)')
    ap.add_argument('--water-fill-dump', default='', metavar='PATH', help='water fill: pickle its input (heights, bodies) to PATH, to try its rules offline')
    ap.add_argument('--sight-raster', action='store_true', help='after the scene is written, the R-92 sight map sight_<scene>.bin '
                    '(sight_raster.py: heights, trees, walls; its own gates; a failure costs the map, not the world)')
    ap.add_argument('--wilderness', action='store_true', help='build the wilderness sites (wilderness_sites_<scene>.tsv) that have '
                    'a building: native pieces baked, our runtime assets placed (custom_assets_<scene>.tsv), navmesh rings')
    ap.add_argument('--watch-site', action='store_true', help='R-156 4b-later (off by default; with --land-growth-own-buildings): '
                    'each castle tower, beacon and manor motte stands on the highest of its own candidate spots from which it sees its '
                    'owner\'s walls (watch_sight.sees on the coarse ground), not merely the highest (the user 12-02: "don\'t cut '
                    'watchtowers, make them make sense"; vc17 had 6 blind)')
    ap.add_argument('--watch-sight', action='store_true', help='R-156 4b (watch_sight.py): each tower, beacon and fort site\'s '
                    'line of sight to its owner and to the next station on the final coarse ground -> watch_chain_<scene>.tsv '
                    '(BeaconChain reads it with beacon_chain_sight=1); a window build with --wilderness only')
    ap.add_argument('--custom-assets', default='', help='extra runtime assets: name,x,y,yaw_deg;... (RuntimeAssets/<name>.json)')
    ap.add_argument('--navmesh-lists', action='store_true', help='the old grid navmesh path (gen_tile lists and dicts); the '
                    'default holds it in NumPy arrays (navmesh/grid_mesh.py): the same navmesh.bin bytes (A/B on cwe_naval_full, '
                    '2026-10-17), the builder at 6.7 GB instead of 13.9 GB')
    ap.add_argument('--settlements', default='', help='comma-separated settlement ids to build into the scene')
    ap.add_argument('--naval', action='store_true', help='War Sails DLC: its settlement list (Nordvyg etc.), scenes and '
                    'prefabs; the scene then loads only with the DLC (run_autotest.ps1 -Naval / explore.ps1 -Naval)')
    ap.add_argument('--naval-positions', choices=('base', 'dlc'), default='dlc',
                    help="with --naval: 'dlc' = the DLC campaign map's world (cells_naval/, world_meta_naval.txt from "
                    "build_stitched_world.py --naval) at the DLC's own positions; 'base' = the base map's world, shared "
                    "settlements at their base positions, DLC-only ones placed relative to their neighbours")
    ap.add_argument('--road-decals', action='store_true', help='native road decals on the T1/T2 approaches to towns and castles (R3b)')
    ap.add_argument('--road-ruts', action='store_true', help='off by default (road phase 2): road_ruts_<scene>.tsv, the rutted strips on roads '
                    'and the wheel lines on tracks that the game lays near the player as deferred mesh decals (set:road_ruts=1)')
    ap.add_argument('--roadside', action='store_true', help='roadside dressing: junction landmarks, pass towers, village wells (ROADS_DESIGN R5)')
    ap.add_argument('--rivers', action='store_true', help='the campaign map rivers carved and watered (RIVERS_DESIGN V2b)')
    ap.add_argument('--settlement-water', action='store_true', help="local water planes for inland settlements' own rivers and moats (RIVERS_DESIGN V2a)")
    # Off by default (2026-10-16 smoke): switching the baked ids off at runtime cost ~0.5 s per id (Scene.SetAbilityOfFacesWithId
    # on static faces), 20 s of 0.5-2 s frames as settlements came near. Until that is understood, the layers import as before.
    ap.add_argument('--bake-siege-nav', action='store_true', help="siege layers' navmesh faces baked into the static navmesh (sieges Q3)")
    ap.add_argument('--hideouts', action='store_true', help='with --settlements all: the bandit hideout spots too, in their own scenes')
    ap.add_argument('--port-river-join', action='store_true', help="with --port-river-level (R-50, off by default): a river port already at its "
                    "river's level whose river point is not navigable still gets its joining channel (cwe_naval_hww's Hargard: its river at the "
                    "sea's level 64 m off over ~50 m of land, nothing cut between; only a re-level cut the channel)")
    ap.add_argument('--port-mouths', action='store_true', help="with --rivers: a sea port whose berths don't join the open sea within "
                    "2 m (the oddity gate's B9) gets a straight navigable channel to the nearest open sea (at most 500 m, a 30 m cut), "
                    "carved like any channel under the settlements' / roads' / decks' lock (port_mouths.py; S5 2026-11-15: hww's Makeb, "
                    "Hvalvik, Thronderlag, Hargard); off = as before")
    ap.add_argument('--port-mouths-ids', default='', metavar='ID[,ID...]', help="--port-mouths only for these ports (Makeb's window "
                    "builds, 15-11: town_K5_port's 105 m mouth still left it +3 m, so the rebuild opens town_K3_port alone); empty = every "
                    "failing sea port")
    ap.add_argument('--port-mouths-smooth', action='store_true', help="D138 (R-133, off): with --port-mouths, the mouth's least-cost "
                    "cell path pulled taut and its corners rounded before the carve, so its banks are not straight lattice shores "
                    "(vc13's town_V7_port: 127 m due south on one cell column, W5's 113 m run; port_mouths.SMOOTH)")
    ap.add_argument('--port-river-level', action='store_true', help="with --ports: a port whose campaign faces within 600 m are river and none "
                    "sea is a river port: after the river plan its own ground is re-levelled (eased over its bend ring) so its water stands at "
                    "its river's planned level, and a channel at that level joins it to the river (finish item 21, option C: Rhotae and Hargard "
                    "sat at sea level 19 m under their rivers)")
    ap.add_argument('--port-sea-from-map', action='store_true', help="with --ports: a port whose own water place_ports put on "
                    "the campaign's sea or navigable river is levelled onto the sea even when the ground round it is not under the sea yet "
                    "(coast_fix and the river carve cut it later; finish item 21: five harbours 24-60 m over the sea in builds 68-69)")
    ap.add_argument('--ports', action='store_true', help="with --naval: each settlement's port (shipyard scene) at its port position")
    ap.add_argument('--settlement-blend', type=float, default=60.0, help='spacing margin between settlement footprints')
    ap.add_argument('--settlement-blend-max', type=float, default=250.0, help='widest terrain blend around a settlement')
    ap.add_argument('--relax-settlements', action='store_true', help='ease crowded settlements apart so each fits its whole scene')
    ap.add_argument('--battle-tiles', action='store_true', help='battle tiles (battle_tiles.tsv from build_stitched_world '
                    '--tiles): their painted ground and props over the wilderness')
    ap.add_argument('--tile-spacing', type=float, default=600.0)
    ap.add_argument('--no-town-blades', action='store_true', help="pilot settlements: their native grass flora layers paint the "
                    "textured meadow role again (default: the texture-less town_blades mask, native's own blades over the town's dirt)")
    ap.add_argument('--town-blades-all', action='store_true', help="every settlement's native grass flora layers as the "
                    "town_blades mask (the pilots' rule map-wide: a ground pass, no instances; up to ~90 more level-9 slices); "
                    "their tree layers stay roles outside the pilots")
    ap.add_argument('--no-town-trees', action='store_true', help="pilot settlements: their tree layers converted to the tree roles "
                    "again (default, with --tile-flora: flora.bin instances of native's own kinds at native density)")
    ap.add_argument('--stamp-all', action='store_true', help="the battle stamp on every region (BATTLE_STAMP_PILOT.md 1a map-wide): the "
                    "campaign overlays (forests from the map's trees, Mountain highland, the Mediterranean share, slope rock under 35 deg) off "
                    "everywhere; the tile flora, tile trees and their pilots stay as --stamp-pilot says")
    ap.add_argument('--slope-curves', default='', metavar='JSON', help='{palette id: k} from slope_curves.py: a slope-alpha extra\'s weights sharpened towards its native source\'s share of mid weights (off when empty)')
    ap.add_argument('--look-shader', type=int, default=1, help='1: the palette solver sees each layer\'s colour as the terrain shader draws it (big-detail map, albedo factor by its mode); 0: the diffuse times the albedo colour, as before build 60')
    ap.add_argument('--look-busy', type=float, default=None, help='what folding a texture to a blotchier one costs in the palette solver, per unit of texture_busy (default native_ground.LOOK_BUSY; 0 = off)')
    ap.add_argument('--look-shine', type=float, default=0.0, help='the palette solver\'s fourth look axis, per unit of gloss (the specular map\'s G): a glossier ground draws lighter and bluer than its albedo (0 = off)')
    ap.add_argument('--hard-exact', type=int, default=0, help='1: a field or road takes one of the hard slots for its own native material whatever stands near it in colour (0: only where nothing kept is near); 2: as 1 with one road material per diffuse')
    ap.add_argument('--palette-core-slots', type=int, default=0, help='of 16 palette slots, how many go first (after the road) to the native textures of the settlement cores on the node (0 = off)')
    ap.add_argument('--palette-core-min', type=float, default=1e-4, help='the least core ground (share of a node) for a texture to take a core slot')
    ap.add_argument('--palette-core-weight', type=float, default=1.0, help='how much more settlement core ground counts than the rest when a palette node ranks its textures by area (1 = the same)')
    ap.add_argument('--palette-own-rock', type=int, default=0, help='of 16 palette slots, how many go first (after the cores) to the settlements\' own rock textures on the node -- the banks native paints rock under its rim cliffs (0 = off)')
    ap.add_argument('--land-growth-fast-discs', action='store_true', help='off by default (builder speed 11-27): land_growth_fields.discs tests each disc (garths, vine beds, hero yards, ruins) on its own box of a regular grid, not the whole raster -- the same masks byte for byte (fast_discs_test.py); the overnight profile of rm89vc8\'s line: 631 s of 2184 s')
    ap.add_argument('--paint-node-keys', action='store_true', help='off by default (builder speed 11-26): the painted-ground cache keys a node on what of the land growth reaches it (native_ground.lgnode_digest), not on the window-wide land-growth digest, so a land change repaints only the nodes it touches')
    ap.add_argument('--road-paint-tiers', action='store_true', help='off by default (D067): roads, tracks and footpaths painted at their '
                    'true widths with the carriageway at full weight (the road on top of the stack, no grass on it), a worn margin, '
                    'and a verge of short grass (native_ground.WAYS); land growth\'s lanes paint as tracks and its footpaths as '
                    'footpaths, not all as T3; with --flora-clear-roads the cells clear to each way\'s carriageway')
    ap.add_argument('--way-cover-strong', action='store_true', help='off by default (D067 b, with --road-paint-tiers): tracks and '
                    'footpaths painted at full weight, the footpath\'s noise floor 0.9 (native_ground.WAYS_STRONG): rm89vc8\'s were '
                    'at 0.58 and 0.44 coverage under the grass the road step left')
    ap.add_argument('--graph-roads', action='store_true', help='off by default (S5 11-29, graph_roads.py): every stretch of a road graph '
                    'edge the painter does not paint painted along its own line, by its traffic rank: road a road, lane a track, track and '
                    'footpath a footpath; its no-bush band at R4\'s carriageway. D067 (things-todo-wild 12-01): a stretch beside a painted way '
                    'is that way (not painted), the land growth\'s lanes join the graph from their nearest point and a gate\'s own road '
                    '(land_growth_roads near_joins), and a doubled road stops the plan and the build')
    ap.add_argument('--way-no-bush', action='store_true', help='off by default (S5 11-29, way_bush.py; R-132 rule R4): no bushes or '
                    'tall clumps on a way\'s carriageway: the forest floor, meadow grass and boost off each way\'s band (R4\'s carriageway '
                    '+ 2.5 m), short grass capped at 0.25, after 4g; never on a settlement\'s own ground')
    ap.add_argument('--road-gate-join', action='store_true', help='off by default (S5 11-29, roadmap/S5_ROADS_TO_GATES.md; needs --road-through-settlements): our roads joined to each settlement\'s own native way where it leaves its own ground, and nothing of ours laid on a settlement\'s own ground (the relay eased in over the blend ring)')
    ap.add_argument('--road-through-settlements', action='store_true', help='off by default (D067 c): the roads laid again over the '
                    'settlements\' own ground (painter step 4g) up to a walled settlement\'s keep, so they run up to the gate '
                    '(rm89vc8: Sargot\'s approach roads were bare within 150 m of the gate)')
    ap.add_argument('--road-over-outskirts', action='store_true', help='off by default (R-154; with --road-through-settlements and '
                    '--road-gate-join): our ways laid on over a settlement window\'s own ground outside its core (the walls and its own '
                    'streets keep native\'s look), eased in over 40 m from 20 m past the core\'s radius: near Sargot the town scene\'s '
                    'ground covered the road (p17b)')
    ap.add_argument('--bank-edge', action='store_true', help='off by default (D145; the Relay 12-03): river and pond banks -- a wet band '
                    'of the node\'s own mud (else stony grass, else soil) along the water plane\'s edge, reed beds (--bank-kit) in places '
                    'only, and countryside\'s bank stones in irregular low clusters at the waterline instead of its 12 m reed / stone rhythm; '
                    'off fords, bridges and settlements. The cut bank itself is R-133\'s')
    ap.add_argument('--road-edges', action='store_true', help='off by default (R-154; with --road-paint-tiers and --road-kit; the '
                    'Relay 12-03): clean junctions -- within 18 m of a cluster of 3+ way ends only the carriageways, no worn margin, '
                    'verge or fringe, and never-bare grass to one texel of the way -- roads 4.5 m with a 0.5 m trodden margin and '
                    'no verge thinning (native_ground.WAYS_EDGES), and the rough fringe on every way kind on 85 %% of the edge with '
                    'slow natural breaks, its kinds by region (damp meadow grass in Battania / Sturgia, dry grass in the Empire, '
                    'Aserai, Khuzait) and the road_verge role meshes x1.25 (a palette-key change)')
    ap.add_argument('--never-bare-outskirts', action='store_true', help='off by default (R-154; with --ground-never-bare and '
                    '--palette-core-slots): never-bare\'s grass clumps and the roads\' rough verge (--road-kit) also on a settlement\'s own '
                    'ground past its core (+20 m, eased over 40 m), off the town scene\'s own paths, paving, fields and yards: p17d\'s '
                    'Sargot roads ran through a wide bare apron with no edge to read against')
    ap.add_argument('--road-tree-line', action='store_true', help='off by default (R-154; the Relay 12-02: a tree-lined highway reads '
                    'from far away): the Empire highways\' roadside rows of broadleaf trees (umbrella pines on the Mediterranean stretches) '
                    'past the cleared corridor; the painter now gets each road\'s culture, and the rows stand again after the tile-tree '
                    'overlay. Settlements\' own ground and water take them back as any tree layer')
    ap.add_argument('--road-kit-place', action='store_true', help='off by default (R-154 step 3, S5): the region road kits '
                    '(road_kits.tsv, R-132\'s gated table) placed along the road graph by culture and rank: junction markers, waymarks, '
                    'markers, troughs, a landmark and shrines per region (road_kit_place.py); native and composed pieces named '
                    'road_kit:<culture>:<role>:<n> for P8, our own as runtime rows. Needs the countryside step (--countryside)')
    ap.add_argument('--road-readable', action='store_true', help='off by default (R-154 step 2, with --road-paint-tiers; the user on '
                    'rm89p17 in play: "still don\'t think roads are clear enough"): roads 5.5 m of packed dirt with a trodden margin to '
                    '7.5 m, lanes their own 3 m way, tracks a worn 1.9 m strip under the ruts; with --road-kit the tall verge fringe on '
                    'lanes and tracks too (native_ground.WAYS_READABLE)')
    ap.add_argument('--track-two-lines', action='store_true', help='off by default (road phase 2, with --road-paint-tiers and --road-ruts): '
                    'tracks painted light (native_ground.WAYS_TWO_LINES) so a grass crown stays between the two wheel lines the game lays '
                    '(kcd2_refs 07); after --way-cover-strong, so the track takes this one')
    ap.add_argument('--road-edge-break', type=float, default=0.0, metavar='A', help='0 = off (road phase 2): the road cover\'s soft edge pushed '
                    'in and out by a ~4 m noise x A (1.2: up to +-0.3), so grass bleeds into the carriageway in tufts, not a ruler-straight edge')
    ap.add_argument('--road-bed', action='store_true', help='off by default (road phase 2): the fine heights sink a way\'s carriageway '
                    'under its verges (fine_ways.BED: T1/T2 0.18 m with a 0.06 m crown and a 1.5 m shoulder, T3 0.10 m; footpaths not), '
                    'so the road catches the light as a worn bed')
    ap.add_argument('--road-surface', default=None, metavar='SCENE:LAYER', help='off by default (road phase 2): the road role\'s native '
                    'layer instead of battle_terrain_018 yol (ground_roads_a_d, stony): e.g. battle_terrain_005:default_2 (ground_mud_b_d, '
                    'trodden earth) or vlandia_village_d:flow (the villages\' dirt streets)')
    ap.add_argument('--road-surface-match-flags', default=None, metavar='SCENE:LAYER', help='off by default (with --road-surface; the Relay 12-03): the '
                    '--road-surface layer takes the blend flags of this native layer (is_mesh_blend_layer and both '
                    'use_transparency_of_* flags): the road layer of the world it is judged against, so a road colour trial changes the colour only')
    ap.add_argument('--palette-splat-mean', action='store_true', help='off by default: palette extras with a splatting map are written without it, its native mean '
                    'as an albedo factor (terrain_materials.drawn): their ground drew black (D033, village_V1_1). Rewrites those materials in the module\'s shared '
                    'ModuleData/terrain_materials.xml, so the module\'s other worlds take them too')
    ap.add_argument('--palette-own-rock-min', type=float, default=2e-4, help='the least own rock (share of a node) for a texture to take one of --palette-own-rock\'s slots')
    ap.add_argument('--palette-plan-only', action='store_true', help='stop after the native ground\'s palette solve, its texture budget and the '
                    'weight-list check (exit 0): a palette change checked on the whole map before a rebuild; nothing past the ground step is written')
    ap.add_argument('--palette-no-road-fold', type=int, default=0, help="1: ground of any other role never folds onto a road's texture in the palette solve, in a node or a border's band; 2: in a node only "
                                                                         "(build 62 drew native pebbles and soil as road ruts over open hills)")
    ap.add_argument('--weight-lists-exact', action='store_true', help='stop if a weight level of 1024 px or more would be split into several lists, naming the nodes that would round it up (--weight-level-nodes)')
    ap.add_argument('--palette-texture-budget-mb', type=float, default=0.0, help="fold the textures that hold least ground per MB until the palettes' extras take no more video memory than this in any season; the build stops if they can't (0: no limit)")
    ap.add_argument('--region-fine-jitter', type=float, default=0.0, metavar='M', help="fine jitter on the region key, so region borders don't show the campaign map's 51 m cells as a stair (0: off)")
    ap.add_argument('--flora-side-masks', action='store_true', help="with --ground-palettes: all 16 layers textured, the flora's masks in terrain_flora_masks_<world>.bin (TerrainFloraMasks.cs; TERRAIN_PER_PLACE.md section 15)")
    ap.add_argument('--ground-palettes', default='', metavar='X0,Y0..X1,Y1|all', help="per-tile ground textures (TERRAIN_PER_PLACE.md sections 11 "
                    "and 12; needs --stamp-all): the four flora roles become masks on the whole map, and these nodes draw the native scenes' own "
                    "textures in their textured slots (terrain_palettes_<world>.txt, ModuleData/terrain_materials.xml, TerrainPalettes.cs)")
    ap.add_argument('--stamp-all-rock', type=float, default=None, metavar='DEG', help="with --stamp-all, the slope rock's start "
                    "outside the pilots (default 35, the pilot's: ridges of 16-35 deg go green; 28 keeps rock on the steeper ridges)")
    ap.add_argument('--stamp-all-no-forests', action='store_true', help="with --stamp-all, the campaign forests off map-wide too (the "
                    "pilot's rule); default: kept outside the pilots (few forest spots name a forest battle scene)")
    ap.add_argument('--tile-trees', action='store_true', help="inside the battle-stamp pilots, the battle tiles' tree LAYERS as flora.bin "
                    "instances of their own kinds at native density (tile_flora.layer_tree_instances), the painter's tree roles off there; "
                    "needs --tile-flora. flora_notrees.bin is written beside flora.bin for a load-test A/B")
    ap.add_argument('--big-tier', action='store_true', help="native ground: where native's big blades inside a meadow are denser than our "
                    "meadow role's (60), the texture-less town_blades mask (native's flora_grass_a) on the difference (003, t, z); the gate "
                    "reads it from native_ground_flags.txt")
    ap.add_argument('--flora-cells', action='store_true', help="the pilots' hand-placed and tree-layer flora as streamed merged entities "
                    "(FLORA_ENTITY_STREAMING.md, summer only): cwe_fn_ / cwe_ff_ cells (128 / 256 m), streamed as tile_fn / tile_ff units; "
                    "kinds without a meta mesh stay in flora.bin. Needs --tile-flora")
    ap.add_argument('--flora-clear-roads', type=float, default=None, metavar='M', help="with --flora-cells-all: the hand-placed flora "
                    "off our roads: anything centred on the carriageway, and trunks and big rocks (what flora_bodies gives a body) out to "
                    "half width + M m (flora_cells.RoadClear; build 60 had 3,279 on the roads). Off: kept as the native scenes have them")
    ap.add_argument('--flora-cells-all', action='store_true', help="every tile's and settlement's hand-placed flora as streamed cells with "
                    "their seasons (flora_cells.py, FLORA_ENTITY_STREAMING.md step 4): region files in StreamPacks/<world>_flora, read by "
                    "FloraRegions.cs; implies --tile-flora and replaces --flora-cells")
    ap.add_argument('--flora-workers', type=int, default=1, help="--flora-cells-all: plan the tiles and settlements and write the region "
                    "files in N processes (flora_cells._plan_job / _region_job; the ground and water samplers shared as memory-mapped "
                    "grids, grid_samplers.py). The same region files as with 1; each worker holds one scene at a time")
    ap.add_argument('--flora-footprints', default=None, metavar='TSV', help="--flora-cells-all: drop the tree-flagged flora cell records under a "
                    "building footprint (flora_cells.FootprintClear; S5's building_footprints_<world>.tsv: settlement, x, y, half_length, "
                    "half_width, yaw_deg), grown by --flora-footprint-margin; no trees in a house, or its interior room")
    ap.add_argument('--flora-footprint-margin', type=float, default=1.0, help='--flora-footprints: metres added round each footprint')
    ap.add_argument('--flora-settlement-sea', action='store_true', help="the settlements' own flora gets the tile flora's sea test (ground under sea + 0.3 m: dropped): rivers carved to the sea beside a settlement left its trees in the water (build 67, Mareiven's river)")
    ap.add_argument('--flora-piece-entities', action='store_true', help='--flora-cells-all (D125): each flora piece a child entity '
                    'carrying its transform, so the engine turns and sizes it (it drops a meta_mesh_component\'s own rotation and scale). '
                    'More entities: see the R-132 cost entry of 28 Nov')
    ap.add_argument('--flora-trees-native', action='store_true', help="--flora-cells-all: the tree-flagged kinds as raw records in each "
                    "cell's \"t\" blob instead of meta-mesh components, for FloraRegions to make native flora objects of (runtime switch "
                    "flora_cells_trees_native=1 needed, or the trees are missing). The fix for build 65's tree blink (s1_flora_renderer_scope.md)")
    ap.add_argument('--painter-trees-cells', action='store_true', help="R-137 Route A (off by default): with --flora-cells-all "
                    "--flora-trees-native, the painter's tree layers (ng_trees_*) scattered as cell 't' records at the engine's density "
                    "(painter_trees.py, calibrated per kind: painter_trees_keep.tsv) and their tree meshes taken out of the layers, so "
                    "every wood's trees can be felled. Needs the runtime's trees reach out to the view (ROUTE_A plan, tools/design/"
                    "TREE_FELLING_ROUTE_A.md): unproven in game")
    ap.add_argument('--flora-cell-components', type=int, default=0, help="flora cells: meta mesh components a merged entity at most "
                    "(tile_flora.MAX_COMPONENTS, 1000); 0 = as is. A diagnostic for build 65's tree blink: do 50-component entities blink too?")
    ap.add_argument('--tree-cap', type=int, default=0, help="the native tree-layer trees (--tile-trees, town trees) thinned evenly so no "
                    "kind holds more than N in one terrain node (the engine's O(n^2) tree pass at load); 0 = no cap")
    ap.add_argument('--tile-plates', action='store_true', help="the battle tiles' own ground as decal plates inside the "
                    "battle-stamp pilots (tile_plates.py, BATTLE_STAMP_PILOT.md 1c: S2's masked rows); needs --ground-plates")
    ap.add_argument('--tile-plates-px', type=int, default=8, help='tile plate composites: texels a metre')
    ap.add_argument('--tile-plates-alpha', type=float, default=0.4, help="tile plates' most alpha: a tint of native's colour "
                    "pattern over the terrain's own texture detail (a composite is a mip-level average of native's textures); 1 = opaque")
    ap.add_argument('--tile-plates-split', type=int, default=1, help='tile plate composites cut into NxN textures (a size cap)')
    ap.add_argument('--tile-flora', action='store_true', help="the battle scenes' hand-placed flora (their flora.bin: rocks, "
                    "brushwood, shrubs, a few trees) inside the battle-stamp pilots (tile_flora.py, BATTLE_STAMP_PILOT.md 1b); "
                    "off: the scene's flora.bin stays empty, as before")
    ap.add_argument('--boulder-rule', type=float, default=None, metavar='DEG', help='audit 11-27 (d), default off: a settlement\'s big '
                    'rock (cliff, big terrain or map rock) stays only where the world\'s final ground is steeper than DEG somewhere within 12 m, '
                    'sunk 0.3 m under the lowest ground round it (at most 3 m); on flat ground it goes; not in hideouts '
                    '(rm89vc11: 226 native cliff rocks on pasture; 12 as checks/boulders_check.py)')
    ap.add_argument('--tile-rock-rule', action='store_true', help="R-127 asset 3 (off by default): a battle tile's rocks go where the "
                    "land-growth run's land is worked, the rest are seated 30-40 %% of their height into the ground, native's desert "
                    "sandstone takes a grey rock's place, and a lone rock over 1.5 m gets 2-4 small stones at its foot "
                    "(bake_entities.tile_rock_fate; tools/design/VALLEY_ROCK_GROUPS.md)")
    ap.add_argument('--native-seat', action='store_true', help='S5_SEATING_PLAN.md (default off): every native settlement building more '
                    'than 1 m over the FINAL fine ground with nothing under it is brought its ground: a hillock eased at 14 deg in open ground, '
                    'steepening toward 32 only where a street (+0.3 m), a door or a neighbour is near, stretched along the contour, the raise '
                    'at most its lift + 1 m; up to --native-seat-lift-max m; taller ones listed. Runs after --float-native\'s footings (keep both on). Census '
                    'native_seat_<world>.tsv; oddity B11 judges')
    ap.add_argument('--coarse-engine-tris', action='store_true', help='(default off) countryside\'s and hybrid_build\'s coarse-ground '
                    'lookups (wet tests, slopes, the meadow heights) read the 12.7 m grid as the engine draws and queries it: two triangles a '
                    'square split along (0,0)-(1,1), not bilinear (off up to 0.5 m on slopes; R-132 referee run 20261128_140307)')
    ap.add_argument('--wild-ring-level', action='store_true', help='vc12 gate 11-30 (default off): a window\'s toll stands only where '
                    'the props WildernessLife sets round it (horse_barrier_a, the fire) find level ground; else wild_build moves it '
                    '(within 60 m) or leaves it out (ob_toll_8\'s barrier was 8 m over a bank)')
    ap.add_argument('--native-seat-spur', action='store_true', help='S5_SEATING_PLAN.md case 2 (default off): every native building past its settlement\'s own ground (within 400 m), floating or buried, brought its settlement\'s own native ground as a lobe, up or down (castle_village_EW4_2\'s buried fishing hut, the R1 hut). Rows in native_seat_<world>.tsv')
    ap.add_argument('--native-seat-lift-max', type=float, default=8.0, metavar='M', help='--native-seat: the highest lift it seats (8)')
    ap.add_argument('--ground-ledger', action='store_true', help='D130 (default off): ground_ledger_<world>.tsv, every whole native '
                    'building\'s ground under its body as loaded, after the hybrid cores, the supports and the footings, and on the final '
                    'fine and coarse heights (which step buries or floats it); nothing reads it')
    ap.add_argument('--native-seat-back-sea-ids', default='', metavar='IDS', help='D141 (S5 12-01; default none): with --native-seat-back, '
                    'these settlements\' pieces are backed also where our ground under them is below the sea (their own scene\'s land '
                    'brought back out of the sea under them; village_V6_3\'s lifted fishing hut, 30 m over the sea floor). Comma-separated ids')
    ap.add_argument('--native-seat-back', action='store_true', help='D050 / relay 11-30 (default off): every native piece the bake keeps (a '
                    'building, structure or rock, any depth, in or past its own ground) over our ground where its own scene\'s ground '
                    'stands more than 1 m higher gets that ground back under its body and a skirt eased down at most 32 deg (raise only, '
                    'up to 35 m; never over a neighbour\'s base). Nothing moved. Rows (back_*) in native_seat_<world>.tsv')
    ap.add_argument('--bake-group-origin', action='store_true', help='D050 (audit 11-27, default off): a settlement root with its own mesh and children is kept or cut by its own origin, like any piece; before, its children were cut and the root kept past the own ground (hut_b_fishing 279 m out of village_V1_1, 14 m over the fields; 40 such roots in rm89vc11)')
    ap.add_argument('--float-native', action='store_true', help='D078 (default off): the bake judges floating buildings by whole name parts (no rope in european), support must chain down to the ground, and a town or castle building with nothing under it is seated (1-6 m up) or, higher, stands on its settlement ground raised to its footing (graded 45 deg; nothing is dropped); a gate fails the build on any building still over 6 m up outside the walls or 20 m inside with nothing grounded under it; census float_native_ground_<world>.tsv (lift, slope, flags) and float_native_<world>.tsv')
    ap.add_argument('--own-wall-levels', default='', metavar='IDS|all',
                    help="towns and castles baked at their starting fortification level from settlements.xml (props, navmesh, "
                    "siege layer alike) instead of level_3; comma-separated ids or 'all' (user 2026-10-26: Sargot's walls)")
    ap.add_argument('--no-harmonic-ring', action='store_true', help="settlements' blend rings as the old per-direction ramps (the sunbursts), not the harmonic fill")
    ap.add_argument('--no-border-cap', action='store_true', help="settlements' own ground not stopped inside their scene's terrain (the clamped stripes past its border, as before build 49)")
    ap.add_argument('--ring-edge-exact', action='store_true', help="settlements' harmonic rings start from each own-ground edge vertex's real offset, not the mismatch smoothed per direction (no step at the own edge)")
    ap.add_argument('--fine-edge-inside', action='store_true', help="the fine heights ease from a settlement's own ground to the coarse grid over the last fine_heights.EDGE m inside its edge, not beyond it")
    ap.add_argument('--cliff-backing', type=float, default=0.0, metavar='M',
                    help="settlements' own ground carries the bank behind each kept rim cliff, to its crest within M m "
                    "(settlements.CLIFF_BACKING; 0 = off: the world's ground behind the cliffs, which then show their open "
                    "backs from outside -- castle_village_V7_2 from Sargot's gate, 2026-11-08); 60 suggested. It stops "
                    "settlements.CLIFF_WATER_MARGIN m short of the world's water (the campaign's sea, lake and river faces)")
    ap.add_argument('--cliff-guard-past-reach', action='store_true',
                    help="the --cliff-backing water guard trims a direction only where the campaign's water goes on past the "
                    "unguarded backing (+20 / +40 m): a river beyond the rim (K9_2) still stops it; where the campaign face only "
                    "overlaps the scene's own rim land and ends on land by then, the rim keeps its full backing (V7_1's coast)")
    ap.add_argument('--cliff-bank-slope', type=float, default=0.0, metavar='S',
                    help="where the water guard stops a cliff's backing short of its crest, the blend ring is held up to the "
                    "native crest and comes down to the water's edge no steeper than S m per m (settlements.CLIFF_BANK_SLOPE; "
                    "0 = off: K9_2's rims stood free with open backs, k9g 2026-11-09); 1.15 suggested (49 deg, under --max-slope 50)")
    ap.add_argument('--cliff-backing-into-water', action='store_true',
                    help="--cliff-backing without its water guard (as c02fce93/07cd4b59: castle_village_K9_2's bank ran 125 m into its river)")
    ap.add_argument('--cliff-guard-rivers', type=float, default=0.0, metavar='M',
                    help="the --cliff-backing water guard also stops short of the river channels the carve will cut: each campaign river "
                         "line at its width / 2 (the larger of the face's and the river battle map's) plus M m (twin a6b2: the carvable "
                         "backing alone left line 36's joins 9-11 m too high)")
    ap.add_argument('--cliff-blend-dry', type=int, nargs='?', const=1, default=0, metavar='MODE',
                    help="in the directions --cliff-backing carried a settlement's edge out, its blend ring never raises the world's "
                         "water (the guard's mask): the ring eased down from the raised edge over its reach and lifted village_A6_4's "
                         "river +18 m 15 m past the guard's stop (twin a6b1). 2: every direction of a backed settlement's ring (the "
                         "harmonic ring carries the raised edge sideways: batch 1's line 36)")
    ap.add_argument('--cliff-backing-carvable', action='store_true',
                    help="the ground --cliff-backing carries past a settlement's own reach is not locked against the river carve, so a river "
                         "cuts its channel through a carried bank (rebuild B: the banks filled line 36 at village_A6_4, 24 -> 49 m; 6 km of river lane lost)")
    ap.add_argument('--drop-edge-ring', action='store_true', help='off by default: the enclosed battle-map mountain ring of battania_castle_b '
                    '(mountain_border_a, 3.4 km across; castle_B2..B8) is not baked (D035: it stood as cliffs across the world). Terrain is unchanged')
    ap.add_argument('--smooth-spokes', action='store_true', help="settlements' own ground edge smoothed down to what its props and pieces need (no spokes past the border banks)")
    ap.add_argument('--band-relief', action='append', default=None, metavar='ID:R|X,Y,R',
                    help="the native battle scenes' 50-600 m relief band (band_relief.py, S1_battle_relief_design.md) stamped "
                    "into the heights within R m of a settlement or a point, before the settlements' ground; repeatable; "
                    "'all' = the whole map (default: none)")
    ap.add_argument('--band-relief-skip', default='', metavar='SPEC[,SPEC...]',
                    help="--band-relief: places left without the band (harbours, bridge approaches): 'ports:R' (every *_port "
                         "settlement, R m), 'bridges:R' (the campaign's bridge faces), 'bridges_last:R' (where the deployed world's "
                         "roads cross campaign water: the build then follows the last one), '<settlement id>:R'")
    ap.add_argument('--band-amp', type=float, default=None, help='--band-relief: share of the native band added (default band_relief.AMP)')
    ap.add_argument('--stamp-pilot', action='append', default=None, metavar='ID:R|X,Y,R',
                    help="battle-stamp pilot (BATTLE_STAMP_PILOT.md 1a): the countryside within R m of a settlement (or a point) "
                    "painted from its named battle scenes alone, the campaign overlays off; repeatable; 'none' = no pilot "
                    "(default: town_V1:3000, Sargot)"),
    ap.add_argument('--max-slope', type=float, default=50.0, help='world terrain outside settlements is eased to this')
    ap.add_argument('--relax-blend', type=float, default=150.0, help='blend ring kept between neighbouring settlement scenes')
    ap.add_argument('--no-roads', action='store_true', help='no roads between the settlements')
    ap.add_argument('--bake-settlements', action='store_true',
                    help='put the settlements own scene entities into this scene (one native scene, nothing streamed)')
    ap.add_argument('--min-heightmap-level', type=int, default=6, help='coarsest terrain LOD per node (2^k+1 vertices)')
    ap.add_argument('--weight-level-nodes', default='', metavar='X0,Y0..X1,Y1:L[;...]',
                    help="native ground: these nodes' weight maps at level L (2^L+1 px; S2's TERRAIN_LAYERS.md: each level is its "
                    "own 2,048-slice list), e.g. Sargot's 3x3 '3,5..5,7:10'")
    ap.add_argument('--normal-level-nodes', default='', metavar='X0,Y0..X1,Y1:L[;...]',
                    help="these nodes' normal maps at level L from their fine heights (terrain_fine_<scene>[_L<L>]), finer shading "
                    "than the heightmap level; e.g. Sargot's 3x3 '3,5..5,7:10' (off if the engine rejects a normal level above the heightmap's)")
    ap.add_argument('--node-max-layers', type=int, default=16, help='--weight-level-nodes: ground layers those nodes keep at most '
                    "(16: build 49 at 8 folded 52 roles on Sargot's 3x3 and failed battle_terrain_023/025 on grass_flat; 49b at 16 kept all, 124 slices)")
    ap.add_argument('--weight-level', type=int, default=None, help='terrain weight map level (2^k+1 px per node); default: the heightmap level')
    ap.add_argument('--assets-only', action='store_true',
                    help='only rewrite the runtime settlement assets (props, navmesh pieces); the scene must exist')
    ap.add_argument('--ground', choices=('legacy', 'native'), default=None,
                    help="countryside ground: 'native' = native battle scenes' own ground per region, painted per node at "
                    "weight-map resolution (native_ground.py; default with --naval); 'legacy' = the template's layers at "
                    "height-grid resolution, with a flora-free slot 0 and patchy grass")
    ap.add_argument('--slice-budget', type=int, default=1900, help='native ground: weight slices for the whole terrain '
                    '(sum over nodes of used layers; the engine holds at most 2048)')
    ap.add_argument('--flora-stream', action='store_true', help='native ground: grass at native density only around the '
                    'camera, rebuilt as it moves (FloraStream.cs): a tiny flora_bounding_rect, no short-view flora budget, and '
                    'native_flora_stream_<scene>.txt naming the grass layers')
    ap.add_argument('--flora-stream-radius', type=float, default=250.0, help='half size of the grass square around the camera, m')
    ap.add_argument('--grass-far-band', default=None, metavar='M,DENSITY,SIZE',
                    help="with --flora-stream: the grass far band (the user 2026-11-10): every is_grass mesh gets a cwe_far_ clone at DENSITY "
                         "x its density and SIZE x its sizes, seen to M m and fading out there (e.g. 300,0.15,0.6); FloraStream builds them out "
                         "to M with grass_far_band_m=M while the dense grass keeps flora_radius. Nothing changes without it")
    ap.add_argument('--near-flora-budget', type=float, default=0, help='native ground: most short-view flora instances (grass, '
                    'plants) for the whole terrain (the engine prepares them all at load; ~0.07 GB per million); densities are '
                    'scaled to fit (0 = native)')
    ap.add_argument('--far-flora-budget', type=float, default=0, help='native ground: most far-view flora instances (trees, '
                    'shrubs: the engine places them for the whole terrain at load); densities are scaled to fit (0 = native)')
    ap.add_argument('--flora-side-host-zero', action='store_true', help='with --flora-side-masks: an extra\'s host slot (field_wheat on '
                    "base_soil's) gets an all-zero flora mask in a node none of its extras covers, so its flora is not planted by the "
                    'weight map on all the node\'s base soil (rm89v1/v2: wheat on beaches and the sea floor, B5)')
    ap.add_argument('--ground-never-bare', type=float, default=0.0, help='with --flora-side-masks (audit 12-01 VIS-3, S5; default 0 = '
                    'off): the node writer\'s last pass gives bare land (no road, water, beach, steep rock, forest floor, settlement\'s '
                    'own half or land-growth field; no small flora in the roles or the grass lists) short grass in natural ~8 m clumps '
                    'over this share of it, e.g. 0.7')
    ap.add_argument('--ground-far-tint', type=float, default=0.0, help='with --ground-never-bare and --ground-palettes (audit 12-01 '
                    'VIS-1, S5; default 0 = off): in a palette node, this share of each soil-like kept texture\'s weight moves to the '
                    'node\'s grass texture, times the small flora cover there, so a grassy hill past the flora radius reads green, not '
                    'tan-and-green blots; e.g. 0.5')
    ap.add_argument('--ground-patches', type=float, default=0.0, help='with --ground-palettes and --flora-palettes (R-155 gap 1b, S5; '
                    'the idea of Bloc\'s ProceduralScenes detail overlays, our own fields and numbers; default 0 = off): in a palette '
                    'node the grass textures give weight to the node\'s own soil, stony grass, mud and dry grass in metre-scale patches, '
                    'by wetness (hollows, water), slope, crests and south-facing; the value scales the patches\' top weights, e.g. 1')
    ap.add_argument('--flora-snap', action='store_true', help='with --flora-side-masks: where the flora roles blend and none passes '
                    "placement's 0.5 though they sum to it, the strongest takes the sum (build 59: 8 %% of the flora ground grew nothing)")
    ap.add_argument('--role-blades', action='store_true', help="short_grass carries native's Nord grass blades (nord_battle_terrain_g "
                    'flora_grass_b at 0.5); bladeless roles (dry grass, steppe, flora boost) unchanged')
    ap.add_argument('--flora-count-match', action='store_true', help="native ground: the conversion matches each flora role to native by "
                    "instance count (density squared, as the engine places them), not plain density, and scales the dry roles to the native layers "
                    "they stand for (S1's dry census: ours 1.6-2.6 x native near the eye); a palette-key change")
    ap.add_argument('--flora-fine-dry', type=float, default=None, metavar='M', help='audit 11-27 (b), default off: the last word on '
                    "a node's tree roles, texel by texel on its fine heights (what the game draws, the B5 gate's sampling): no tree on "
                    'ground under the sea + M or under inland water (rm89vc11: 622 tree texels in the water; 0.3 as --trees-not-under-sea)')
    ap.add_argument('--trees-not-under-sea', type=float, default=0.0, metavar='M', help='native_ground: no tree role on ground under the sea + M m '
                    '(the painter counts ground down to 1 m under the sea as land: harbour pines stood in the sea, builds 63-65; 0 = off)')
    ap.add_argument('--sea-floor-paint', action='store_true', help="native_ground: the sea floor takes the beach band's culture paint "
                    "(sand on the desert and steppe coasts), not bare soil -- native's clear water shows a sandy bed (S5 W7, Mabwaz)")
    ap.add_argument('--paint-fine-land', action='store_true', help="native_ground: the painter's land / sea floor / beach / water / "
                    "tree-under-sea tests on min(coarse, fine ground): the game draws the fine heights, which fine_ways cuts lower in "
                    "channels, so the coarse test left flora standing in drawn water (flora_fine_water.py: 69 live 10,332 small + 1,043 tree "
                    "texels in the wild, 70 14,983 + 2,513)")
    ap.add_argument('--flora-no-desert-rock', action='store_true', help='D061 (off by default): the dry grass role without native '
                    'rock_new_yellow, the desert sandstone boulders (material rocks_desert_a, up to 2.4 m) it took from the Empire dry hills; '
                    'its small rocks stay (a palette-key change: native_ground.NO_DESERT_ROCK)')
    ap.add_argument('--flora-no-nord-rock', action='store_true', help="D061 (off by default): the short grass and flora boost roles "
                    "without War Sails' nord_small_rock_01 (material nord_rock_set01, up to ~2 m: the pale boulder by the alehouse); "
                    "native's grey wall stones rocks_small_no_batch in its entry, same density and seed (a palette-key change: "
                    "native_ground.NO_NORD_ROCK)")
    ap.add_argument('--wood-edge', action='store_true', help="R-127 asset 2 (off by default): the broadleaf woods in three leaf tones (half "
                    "deep, native's own bright for a fifth), bushes and saplings among their trees, and with --nature-woods a margin of bracken, "
                    "ferns and tall herbs over a wood's thin rim; a palette-key change (native_ground.WOOD_EDGE_OPT; "
                    "tools/design/VALLEY_WOOD_EDGE.md)")
    ap.add_argument('--wood-edge-bushes', action='store_true', help="with --wood-edge (off by default; unproven in game): native shrubs "
                    "and poplar sprouts in the margin's clumps, the storey that hides a wood's trunks. Tree-flagged kinds on an extra role: "
                    "look at a wood rim and at a rock face in the first build with it (native_ground.WOOD_MARGIN_BUSHES)")
    ap.add_argument('--farm-open-houses', action='store_true', help="D155 / D156 (off by default; with --land-growth-pieces): no farm takes the walled Vlandian shells european_village_house_a / _f (a gate passage onto a dark wall); the plain kit's house is european_village_house_b, farm variety's Vlandian houses the open b / c / d; with --land-growth-garths each dwelling's path starts at its house's door (farm_variety.DOORS) and goes round the house to the way")
    ap.add_argument('--land-growth-farm-variety', action='store_true', help="R-138 (off by default; with --land-growth-pieces): each farm "
                    "assembled from native houses, barns and sheds of its people's culture, by its standing and age, unlike its neighbours "
                    "(farm_variety.py, tools/design/VALLEY_VARIETY.md)")
    ap.add_argument('--land-growth-pb-pieces', default='', help="R-138 with R-139 (off by default; with --land-growth-farm-variety): "
                    "Persistent Bannerlord's farm pieces in the farms, copied into our module as cwe_pb_* (pb_pieces.py; the world then needs "
                    "CalradiaWorldEngine/Prefabs/cwe_pb_farm.xml in its module, as every DLL build copies it). A comma list of roles, each its "
                    "own switch: sheds (a cattle shed with its pen), hens (a hut with a hen run), pens (a paddock or a drystone fold), handcart, "
                    "goods (the farm's produce at the back wall); or all")
    ap.add_argument('--livestock', action='store_true', help="R-145 (off by default; with --land-growth): each farm's beasts (hens, "
                    "geese, cows, pigs) by its kind, culture, pieces and land, their night place, day spot and drove, judged clear of water, "
                    "roads and pieces, as native_livestock_<scene>.tsv for the game's farm_livestock (tools/design/LIVESTOCK.md)")
    ap.add_argument('--land-growth-kit-edge', action='store_true', help='D136 (off by default; with --land-growth-pieces): a farmstead '
                    "site whose own pieces (house, huts, storage) come within YARD_EDGE of the window's edge is laid elsewhere, as its "
                    'yard pieces already are (vc13: 6 houses 2-20 m past the north edge, C7 off the world)')
    ap.add_argument('--yard-ground-agree', type=float, default=0.0, help="D137 D (R-132; 0 = off): a farm-yard piece is left out where the fine and the coarse ground part by more than this (m, 75th percentile under it), as it would float or sink on the far coarse terrain (0.12: land_growth_build.YARD_AGREE)")
    ap.add_argument('--land-growth-farm-yard', action='store_true', help="R-127 asset 7 (off by default; with --land-growth): a living "
                    "farm's yard in native village pieces: a hay rick, a woodpile and chopping block, a dung heap, a cart and a barrow "
                    "(a cottager's: a small rick, a woodpile, a barrow), each placed on its own where its ground allows, so no farm is "
                    "lost to its yard (land_growth_build.YARD_KITS; tools/design/VALLEY_FARM_YARD.md)")
    ap.add_argument('--worksite-clear-pieces', action='store_true', help="S5 11-30 (off by default; with --countryside): a work site "
                    "whose spot ring (WorkSites.Layout) falls on a land-growth farm piece or one of our own buildings is turned until none "
                    "does, its number, point and radius kept (worksite_clear.py; vc13 gate: olive site 17's props in an lg farmhouse)")
    ap.add_argument('--lane-hedges', action='store_true', help="R-127 asset 6 (off by default; with --land-growth and --flora-cells-all): "
                    "the hedges the land-growth run counts, planted: native shrubs, young beech and aspen in rows on both sides of its lanes "
                    "and roads, a standard tree every 30-80 m, open at crossings, farms and where the land's use changes; flora-cell instances (hedge_kit.py; "
                    "tools/design/VALLEY_FIELD_EDGES.md)")
    ap.add_argument('--bank-kit', action='store_true', help="R-127 asset 5 (off by default; with --flora-side-masks): reed beds in the "
                    "shallows and on the low bank of inland water, in beds with gaps (an extra flora role on the settlement slot; a "
                    "palette-key change), not on a settlement's own ground or in a road's corridor (bank_kit.py; "
                    "tools/design/VALLEY_BANK_KIT.md)")
    ap.add_argument('--wayside-carpentry', action='store_true', help="R-127 asset 8 (off by default): a Vlandian wayside cross is the carpentry "
                    "kit's roofed oak cross (cwe_wayside_cross_oak; about one in four the plain old cross, cwe_wayside_cross_plain) and a baked "
                    "signpost its oak fingerpost (cwe_signpost_oak), each where the October marker stood (wild_build.carpentry; "
                    "tools/design/VALLEY_WAYSIDE_CARPENTRY.md). The game's own signposts and notice boards are battle_settings "
                    "signpost_carpentry and notice_board_timber")
    ap.add_argument('--road-kit-fringe', action='store_true', help='R-127 asset 4: the road kit verge fringe alone (see --road-kit)')
    ap.add_argument('--road-kit-puddles', action='store_true', help='R-127 asset 4: the road kit puddles alone (see --road-kit)')
    ap.add_argument('--road-kit', action='store_true', help="R-127 asset 4 (off by default; with --road-paint-tiers and --flora-side-masks): "
                    "a fringe of tall grass, cow parsley and dock in broken runs along the roads' and highways' edges (an extra flora role on "
                    "the road slot; a palette-key change), and native's puddle meshes (puddles_a/b/c, not decals) in the hollows of the "
                    "roads' and tracks' own profile, where the ground is flat under them (road_kit.py; tools/design/VALLEY_ROAD_KIT.md)")
    ap.add_argument('--meadow-mix', action='store_true', help="R-127 asset 1 (off by default): a fuller meadow in two grass tones with "
                    "native's flower kinds (flora_green__mix_flower, free_valley_flower__mix, papaver), and a short grazed sward with low "
                    "flowers on the pasture role (short_grass), which had no blades; more plants a m2 on both (about a corn strip's), the "
                    "roles' coverage unchanged; a palette-key change (native_ground.MEADOW_MIX_OPT; tools/design/VALLEY_MEADOW_MIX.md)")
    ap.add_argument('--meadow-native', action='store_true', help="the meadow role's sizes and kinds as the native green plains' (004, "
                    "biome_050, biome_128): grass_a to 0.85 m, grass_b and the plant mix to 1.0, no brushwood or big-volume dry plants; flora_boost "
                    "without dry_plant_i (to 2.5 m: Nord ground keeps it through short_grass); a palette-key change")
    ap.add_argument('--palette-under-forest', action='store_true', help="with --flora-palettes: under a campaign forest on tile ground the tile's "
                    "native layers stay and the forest adds its trees, the forest floor only where its trees close the canopy (coverage over "
                    "30 m at 0.6 of a forest core's or more); a palette-key change")
    ap.add_argument('--flora-palettes-split', type=float, default=0.0, metavar='D', help="with --flora-palettes: a list record denser than D "
                    "(no colony) written as k = ceil((d / D)^2) records at d / sqrt(k): the same instances, each about 1 / k of a stream build, so "
                    "the worst grass-rebuild frame drops (S1's C2: 38.1 ms against 16.1 on role ground); 0 = off")
    ap.add_argument('--flora-palettes', action='store_true', help="with --flora-side-masks: on the battle tiles' ground each native grass "
                    "layer grows as its own slot (its meshes, sizes, tints, densities; flora_palettes.py) and the flora roles step aside; "
                    "the engine files them per node (FloraPalettes.cs, flora_palettes=1); a palette-key change")
    ap.add_argument('--sea-hollow-floor', type=float, default=0.0, metavar='M',
                    help="with --sea-hollow-ids: a closed hollow under the sea in those settlements' ground (a patch below the sea that "
                    "reaches no open water) is floored M m under the sea, raise only, so the sea over it reads shallow and lit (sea_hollow.py; "
                    "town_V7's harbour trench under its lower wall, 14 m deep and drawn black; vc14 known issue 4). 0 = off")
    ap.add_argument('--sea-hollow-ids', default='', metavar='ID[,ID...]', help="--sea-hollow-floor's settlements (e.g. town_V7)")
    ap.add_argument('--flora-palette-res', type=int, default=129, metavar='N',
                    help="R-155 gap 1 (default 129 = as before): with --flora-palettes, the per-node grass masks' side in px (129, 257, 513, "
                         "1025). 129 over a 1628 m node is 12.7 m blocks (the meadows' squares beside native's 0.8-1.6 m); 513 is 3.2 m, "
                         "1025 a level-10 node's own texel (the native layer's raw weight, unblocked). The runtime reads any side "
                         "(TerrainFloraMasks.Table); the palette file grows ~16x at 513")
    ap.add_argument('--core-rock', type=float, default=0.0, metavar='DEG',
                    help="D142 (default 0 = off): inside the native settlements' own ground, the grass and soil the native paint has on faces "
                    "steeper than DEG (45) turn rock -- the 'rock' role, and on palette nodes the scene's own rock texture -- ramped in "
                    "over the 10 deg below (core_rock.py; town_V7's 66 deg shore under its lower wall read as stretched grass)")
    ap.add_argument('--core-rock-fallback', action='store_true',
                    help="S5 12-02 (default off; with --core-rock): a settlement scene with no rock texture of its own (town_V1, V6, V7) "
                    "takes the palette's flat 'rock' texture on its steep faces on palette nodes, instead of keeping its grass ids "
                    "(the vc15 shot review: V7's shore still streaked grass)")
    ap.add_argument('--dry-meadow', nargs='?', const='all', default=None, choices=('all', 'plain', 'nord'),
                    help="with --flora-side-masks: native's dry swards (big blades among dry plants) as dry roles of their own, not the green "
                         "meadow: biome_085's Grass (plain) and nord_battle_terrain_g's ground_flora (nord), each on a flat slot's layer and side "
                         "mask (s5_dry_meadow_design.md); 'all' (the default) builds both; a palette-key change")
    ap.add_argument('--native-step', action='store_true', help="the roles cover a native layer's flora where the engine places it (a step "
                    'at 1 - weight_offset on its raw weight, 0x3E6950), not by its visible weight; a palette-key change')
    ap.add_argument('--far-budget-trees', action='store_true', help='with --flora-stream: --far-flora-budget counts and scales only the '
                    'tree-flagged far-view kinds; the others (small rocks, leaf litter) are placed only near the camera, so they keep '
                    "native density (build 59: they took about 70 %% of the budget and cut its trees to x0.227)")
    ap.add_argument('--flora-scale', type=float, default=1.0, help='native ground: share of the flora patches kept (performance knob)')
    ap.add_argument('--ground-preview', action='append', default=[], metavar='NAME=X0,Y0,SIZE',
                    help='native ground: PNG of the painted roles and flora density of a world window (module folder)')
    ap.add_argument('--preview-only', action='store_true', help='native ground: write the previews and stop (no scene written)')
    ap.add_argument('--ground-workers', type=int, default=4, help='native ground: painting processes')
    ap.add_argument('--no-ground-stats', action='store_true', help='native ground: skip the offline gate (ground_stats.py) after the build')
    ap.add_argument('--tiles-file', default=None, help='battle tiles file in the module folder (default battle_tiles[_naval].tsv)')
    ap.add_argument('--cells-dir', default=None, help='heights folder (default cells[_naval]; see build_stitched_world.py --cells-dir)')
    ap.add_argument('--ground-tiles-file', default=None, help='native ground: battle tiles to paint from (default: --tiles-file)')
    ap.add_argument('--no-build-cache', action='store_true', help='build every settlement product afresh and keep none '
                    '(build_cache.py; the A/B for byte-identical worlds; also CWE_BUILD_CACHE=off)')
    ap.add_argument('--countryside', default='', metavar='SCOPE', help="the Kingdom Come 2 countryside (countryside.py): 'all', or "
                    'settlement ids (comma-separated; everything within 5 km of each): work sites from production with footpaths, '
                    'forest floor, river banks and fords, signposts, milestones, fences, viewpoints, scenery at the wilderness sites')
    ap.add_argument('--hero-spots', default='', metavar='FILE', help='with --countryside: the hand-placed hero spots (hero_spots.py, '
                    'tools/design/HERO_SPOTS.md; tools/world/hero_spots_sargot.tsv): roadside scenes of native pieces on the final ground, '
                    'baked into the countryside cells. Rows outside the window are skipped. Off by default (R-121)')
    ap.add_argument('--window-smoke', action='store_true', help='with --countryside: smoke (prt_outdoor_smoke_medium, a library effect) '
                    '60-300 m round each settlement, on dry flat ground off the roads and the doors (window_fx.py, tools/design/WINDOW_FX.md; '
                    'R-121). Off by default; each of the three switches is its own')
    ap.add_argument('--window-dust', action='store_true', help='with --countryside: dust (dust_spawner_a) on open dry ground, 40 m off the '
                    'roads and clear of the settlements (window_fx.py, tools/design/WINDOW_FX.md; R-121). Off by default')
    ap.add_argument('--window-mist', action='store_true', help='with --countryside: mist (prt_wm_exponential_dust, the fog / exponential-dust '
                    'family) in the hollows of the window, dry and off the roads and doors (window_fx.py, tools/design/WINDOW_FX.md; R-121). '
                    'Off by default')
    ap.add_argument('--cities', default='', metavar='SCOPE', help="bigger towns (CITIES_1200.md, city_build.py): 'all' (every "
                    "plan in tools/world/cities) or town ids; districts of native blocks round the walled core, their navmesh "
                    "zipped to the town's, streamed by 128 m cell (runtime: city_districts)")
    ap.add_argument('--hybrid', default='', metavar='SCOPE', help="the hybrid world (HYBRID_WORLD.md, hybrid_build.py): 'all', "
                    "settlement ids, or region:<id>:<m>; each settlement's own ground cut to its native core (walls, siege apron, "
                    "gate apron; a village's houses), its plan's core_edits applied (tools/world/hybrid/<id>.json); off = today's world")
    ap.add_argument('--hybrid-maps', default='', metavar='DIR', help='with --hybrid: a plan map per settlement (PNG) into DIR')
    ap.add_argument('--hybrid-moats', action='store_true', help="with --hybrid: a wet ditch along walled settlements' wall foot where it "
                    "is flat, causeways at the siege paths, ladder feet and gate (hybrid_build.moat_plan; a plan's \"moat\": false turns one off)")
    ap.add_argument('--hybrid-ponds', action='store_true', help="with --hybrid: a pond by each village (hybrid_build.layout). Off by "
                    "default since 2026-11-08: in game the water showed as a square sheet over the grass, though the written "
                    "heights hold a bowl (HYBRID_WORLD.md; a probe of the drawn ground pending)")
    ap.add_argument('--hybrid-field-stop', action='store_true', help="with --hybrid: past a hybrid core's edge (its paint blend "
                    "ring) native's field textures (plowed, crops, vineyards) give their weight to our ground, so a cut field ends at "
                    "the core edge and our grass takes the eased bank (L2d, Echarfurd). Palette nodes; inside cores nothing changes")
    ap.add_argument('--ring-mask-meet', type=int, default=0, metavar='N', help="the painter's mask roles (town blades, flora "
                    "boost) meet at the middle of a settlement's blend ring instead of leaving an empty band between T 0.5 and 1 "
                    "(look-qa D008, Sargot's bare ring): 1 = hybrid cores, 2 = every settlement; tree roles keep the gap. 0 = as before")
    ap.add_argument('--hybrid-keep-quays', action='store_true', help="with --hybrid: quay, pier, dock and shipyard roots on a "
                    "settlement's own ground stay in its core, with the native ground under them (the census, 2026-11-11: 58 "
                    "villages and 3 castles lost their waterfront otherwise). Off: the core is set as before")
    ap.add_argument('--hybrid-level-core', action='store_true', help="with --hybrid: a cut settlement's level (the world matched "
                    "in a 40 m band past its own ground) is taken at its core edge, the seam with our ground. Off: at today's own "
                    "ground (set_surroundings' outer_dir_level since --cliff-backing, 2026-11-08), as before")
    ap.add_argument('--hybrid-level-core-guard', default='', metavar='MOVE,SPREAD[,all|any][,sea=P]', help="with --hybrid-level-core: "
                    "keep today's level where the core edge's would move a settlement more than MOVE m and (',any': or) the core "
                    "band's world-minus-scene spread (5-95 %%) is over SPREAD m or (sea=P) over P %% of it lies under the world's "
                    "sea (the coordinator 2026-11-12: castle_village_V7_1 moved 2.7 -> 46.0 m). Every settlement's line logs both "
                    "levels and the bands either way. '' = no guard")
    ap.add_argument('--hybrid-level-core-from', default='', metavar='FILE', help="with --hybrid: --hybrid-level-core and its guard "
                    "as FILE says when the builder starts ('off' / 'on' / 'on MOVE,SPREAD[,all|any][,sea=P]'); missing or "
                    "unreadable = off. Overrides --hybrid-level-core / --hybrid-level-core-guard")
    ap.add_argument('--hybrid-coast-today', action='store_true', help="with --hybrid: a cut settlement is put with its water on "
                    "the sea when today's own ground (not only its core) makes it coastal -- the cut took the harbour water and boats "
                    "of 33 settlements, levelled to the land they drowned (castle_village_V3_1 98 %% under the sea, build hyw "
                    "2026-11-12). The core is unchanged. Off: judged over the core, as before")
    ap.add_argument('--hybrid-wall-rocks', type=float, default=0.0, metavar='M', help="with --hybrid: native rock and cliff roots "
                    "within M m of a wall, tower or gate piece stay in the core, so a fortification set on rock keeps its foot "
                    "(L2c, Talivel's tower floating over our ground). 0 = off: the walls, siege points, gate and footprint decide")
    ap.add_argument('--hybrid-flora-standoff', type=float, default=0.0, metavar='M', help="with --hybrid: the battle tiles' grass, "
                    "bushes and ground cover to M m of a cut core's edge instead of 30 m (trees keep 30 m); 0 (default): 30 m, as before")
    ap.add_argument('--hybrid-sea-guard', default='', metavar='REF.tsv[,PP]', help="with --hybrid: a settlement whose chosen level puts "
                    "more of its own land under the world's sea than the reference build's level (REF.tsv: id, dz, coastal) by more than "
                    "PP points (default 2) keeps the reference level; off by default")
    ap.add_argument('--hybrid-village-trees', default='', metavar='CLEAR,BAND', help="with --hybrid: past a hybrid village's core "
                    "edge no trees within CLEAR m and no conifers (pine, spruce) within BAND m -- the battle tiles' trees (flora cells, "
                    "the pilots' tree layers) and the painted tree roles (conifer weight to broadleaf); native's villages stand in "
                    "open grass and light broadleaf (L2e, Echarfurd's toft). Off: the tiles' trees stop 30 m past the core as before")
    ap.add_argument('--nav-obstacles', default='', metavar='SOURCES', help="holes in the world's grid navmesh round solid things "
                    "(nav_obstacles.py; the user 2026-11-07: AI walks into rocks): 'all' (= rocks,props,hybrid) or a list of rocks "
                    "(the flora cells' big rocks), trunks (their bodied trunks), props (the countryside's), hybrid (the hybrid "
                    "outskirts'); nothing within nav_obstacles.KEEP_OUT of a settlement's footprint; off = today's navmesh")
    ap.add_argument('--nav-obstacles-cut', default='outline', choices=('outline', 'rects'), help="with --nav-obstacles: how the "
                    "quads round obstacles are rebuilt -- outline (traced outlines, simplified on the free side, triangulated: "
                    "nav_outline.py) or rects (1 m rectangles and fans, the hy0n build of 2026-11-07: +41 %% faces)")
    ap.add_argument('--nav-obstacles-z', default='grid', choices=('grid', 'ground'), help="with --nav-obstacles: the rebuilt faces' "
                    "lattice points at the 32 m grid's bilinear height (grid) or at the terrain's (ground; the grid's own "
                    "corners and points by a raised one, a bridge deck, keep the grid's): the hill rock walk's jitter, 2026-11-08")
    ap.add_argument('--nav-obstacles-fit', default='', metavar='UP,DOWN', help="with --nav-obstacles (outline cut): the rebuilt "
                    "quads' faces follow the ground (implies --nav-obstacles-z ground), each rebuilt quad split into 16/8/4 m "
                    "squares until no face has ground more than UP m over its plane or DOWN m under it (e.g. 1.0,1.0: the engine "
                    "keeps an agent's face only within 1.5 m of it both ways; hill walks 2026-11-08). Off = the grid's flat faces")
    ap.add_argument('--bridge-deck-faces', action='store_true', help="each bridge deck its own navmesh faces (nav_obstacles.Deck, the "
                    "outline cut's quads): its footprint (the piece's width less 0.9 m a side) at its height and its ramps, nothing "
                    "beside it over the gap; grid points only over the deck take its height and there is no ford under it. Off = "
                    "today's band: every grid point within 0.75 quad of the road line at the deck's height (a median 17 m past "
                    "live's decks over their gorges: the walker that fell off site 49's bank, Mini 2026-11-08)")
    ap.add_argument('--rock-pilot', default='', metavar='TSV', help="the scanned-rock pilot (rock_pilot.py): G3's flora_rocks.tsv; "
                    "the rocks merged per countryside cell round Seonon's loop and Epicrotea's hills (runtime: rock_pilot)")
    ap.add_argument('--countryside-pilot', default='', metavar='SETTLEMENT', help='(old name) = --countryside <settlement>')
    ap.add_argument('--tile-relief', type=float, default=0.0, metavar='AMP_M', help='fine heights: native battle-tile relief between the '
                    'settlements (tile_relief.py), clamped to +-AMP_M m (1.5 while the near navmesh stays on the coarse grid); 0 = off')
    ap.add_argument('--tile-relief-flat', type=float, default=0.5, metavar='F',
                    help='R-155 gap 2 (default 0.5 = as before): with --tile-relief, the share of the native tiles\' relief kept on flat '
                         'coarse ground (under 3 deg; tile_relief.SLOPE_SCALE). 1.0 keeps it whole; the +-AMP clamp is unchanged')
    ap.add_argument('--no-siege-ground', action='store_true', help="leave the terrain at towns' and castles' siege paths and "
                    "ladder feet as the grid has it (siege_ground.py pins it to the scenes' own ground)")
    ap.add_argument('--ground-plates', default='', metavar='IDS', help="these settlements' own ground as decal plates, or "
                    "'all' (ground_plates.py: BC3 composites over each settlement's inner ground + ground_plates_<scene>.tsv)")
    ap.add_argument('--ground-plates-px', type=int, default=0, help='composite plate texels a metre for every kind '
                    '(--ground-plates; 0 = ground_plates.KIND_PX: towns, ports, castles 16, villages 8; hideouts --plates-hideouts-px)')
    ap.add_argument('--no-plates-hideouts', dest='plates_hideouts', action='store_false',
                    help='with --ground-plates: no plates for the hideouts (they get them by default)')
    ap.add_argument('--plates-hideouts-px', type=int, default=8, help="the hideouts' plate texels a metre (default 8, as villages)")
    ap.add_argument('--no-fine-ways', action='store_true', help='fine heights without the rivers and roads at the fine '
                    'spacing (fine_ways.py): the upsampled coarse grid and the settlements, as build 36 wrote them')
    ap.add_argument('--fine-extra', default='', metavar='X,Y:LEVEL;...', help='also write these fine nodes at a finer level '
                    '(terrain_fine_<scene>_L<level>/, the level 11/12 trial on a town node), e.g. 7,7:12')
    ap.add_argument('--no-navmesh-checks', action='store_true', help="skip the navmesh's edge integrity and island census "
                    'right after it is built (the gates step runs them again at the end)')
    a = ap.parse_args()
    a.road_kit_fringe = bool(a.road_kit or a.road_kit_fringe)     # (--road-kit: both parts)
    a.road_kit_puddles = bool(a.road_kit or a.road_kit_puddles)
    # R-134: our buildings always stand on their yards (vc13's line had --land-growth-own-buildings without --own-yards:
    # 23 of ours 1.0-1.8 m dug into their slopes, O1 fails, 11-30)
    a.own_yards = bool(a.land_growth_own_buildings or a.own_yards)
    log_args(sys.argv[1:])
    if a.painter_trees_cells and not (a.flora_cells_all and a.flora_trees_native):
        ap.error('--painter-trees-cells needs --flora-cells-all --flora-trees-native')
    if a.coarse_engine_tris:
        import ground_tri
        ground_tri.ENGINE[0] = 1
    if a.land_growth_fast_discs:
        import land_growth_fields as lgf_fd_
        lgf_fd_.FAST_DISCS[0] = True
    import build_cache
    if a.no_build_cache:
        build_cache.set_enabled(False)
    T = build_cache.Timer()
    if a.mem_profile:
        sys.path.insert(0, os.path.join(HERE, 'bigmap'))
        import memprobe
        memprobe.start(a.mem_profile)
    ground_mode = a.ground or ('native' if a.naval else 'legacy')
    M = a.module_dir
    modules = os.path.dirname(os.path.abspath(M))
    tdir = next(p for p in (os.path.join(modules, m, 'SceneObj', a.template) for m in ('SandBoxCore', 'SandBox', 'Native')) if os.path.isdir(p))
    xs, tnx, tny, node_size, tmin, tmax = template_geometry(tdir)
    tpl = tb.read(os.path.join(tdir, 'terrain.bin'), tnx * tny)
    global VERTS
    VERTS = tb.node_pngs(tpl['chunks']['HGHT']['nodes'][0]).size[0]
    order = node_order(tpl, tnx, tny)
    tverts = VERTS
    spacing = node_size / (VERTS - 1)
    if a.node_size:
        VERTS = int(round(a.node_size / spacing)) + 1
        node_size = a.node_size
    if a.verts:
        VERTS = a.verts          # must be 2^k + 1 (the engine reads heightmap_level = log2(verts - 1))
    print(f'template {a.template}: {tnx}x{tny} nodes of {node_size} m, {VERTS} verts/node; node order {order[1]} transposed={order[2]} (edge mismatch {order[0]:.1f})')
    transposed = order[2]
    index = (lambda x, y: y * a.nodes + x) if order[1] == 'row-major' else (lambda x, y: x * a.nodes + y)

    # Normal encoding fitted on the template: R ~ nx, G ~ ny (B = 63, A = 0).
    hs0 = np.array(tb.node_pngs(tpl['chunks']['HGHT']['nodes'][tnx * tny // 2]), dtype=np.float64) / 65535 * (tmax - tmin) + tmin
    n0 = np.array(tb.node_pngs(tpl['chunks']['NRML']['nodes'][tnx * tny // 2]).convert('RGBA'), dtype=np.float64)
    sp = node_size / (VERTS - 1)
    gy, gx = np.gradient(hs0.T if transposed else hs0, sp)
    if transposed:
        gy, gx = gy.T, gx.T
    nrm = np.stack([-gx, -gy, np.ones_like(gx)], -1); nrm /= np.linalg.norm(nrm, axis=-1, keepdims=True)
    fit_r = np.polyfit(nrm[..., 0].ravel(), n0[..., 0].ravel(), 1)
    fit_g = np.polyfit(nrm[..., 1].ravel(), n0[..., 1].ravel(), 1)
    print(f'normal encoding: R = {fit_r[0]:.1f}*nx + {fit_r[1]:.1f}, G = {fit_g[0]:.1f}*ny + {fit_g[1]:.1f}')

    # Heights from the stitched world (cells/h_cx_cy.bin at 4 m), bilinear onto the node vertex grid.
    # The world's heights: the base campaign map's (world_meta.txt, cells/) or the War Sails map's (*_naval).
    naval_world = a.naval and a.naval_positions == 'dlc'
    meta_file, cells_dir = ('world_meta_naval.txt', 'cells_naval') if naval_world else ('world_meta.txt', 'cells')
    if a.cells_dir:
        # Another heights folder (build_stitched_world.py --cells-dir), with its own world_meta_<dir>.txt.
        cells_dir = a.cells_dir
        meta_file = f'world_meta_{a.cells_dir}.txt' if os.path.exists(os.path.join(M, f'world_meta_{a.cells_dir}.txt')) else meta_file
    meta = dict(l.strip().split('=', 1) for l in open(os.path.join(M, meta_file)) if '=' in l)
    cell = float(meta['cell']); res = int(meta['res']); ncx, ncy = map(int, meta['cells'].split(','))
    world = ncx * cell
    size = a.nodes * node_size
    cx0 = (a.center_x if a.center_x is not None else world / 2) - size / 2
    cy0 = (a.center_y if a.center_y is not None else world / 2) - size / 2
    q = cell / res
    nv = a.nodes * (VERTS - 1) + 1
    coords = np.arange(nv) * sp
    wx, wy = AxisGrid(cx0 + coords, cy0 + coords, 1), AxisGrid(cx0 + coords, cy0 + coords, 0)   # (windows only: AxisGrid)
    H = np.zeros((nv, nv), np.float32)
    cache = {}

    def cell_h(i, j):
        if (i, j) not in cache:
            p = os.path.join(M, cells_dir, f'h_{i}_{j}.bin')
            cache[(i, j)] = np.fromfile(p, dtype='<f4').reshape(res + 1, res + 1) if os.path.exists(p) else np.zeros((res + 1, res + 1), np.float32)
        return cache[(i, j)]
    # The stitched heights sampled onto this window are cached (17,689 cell files take minutes to open).
    hkey = f"H{'N' if naval_world else ''}_{cx0:.0f}_{cy0:.0f}_{nv}_{sp:.5f}_{int(os.path.getmtime(os.path.join(M, meta_file)))}.npy"
    hcache = os.path.join(os.path.dirname(os.path.abspath(__file__)), '.cache', hkey)
    if os.path.exists(hcache):
        H[:] = np.load(hcache)
    else:
        # Cells are axis-aligned blocks of the vertex grid: sample each as a slice (a full-grid mask per cell took an hour).
        xs_w = cx0 + coords; ys_w = cy0 + coords
        ci = np.clip((xs_w // cell).astype(int), 0, ncx - 1); cj = np.clip((ys_w // cell).astype(int), 0, ncy - 1)
        col_runs = np.flatnonzero(np.diff(ci)) + 1; row_runs = np.flatnonzero(np.diff(cj)) + 1
        for r0, r1 in zip(np.r_[0, row_runs], np.r_[row_runs, nv]):
            j = int(cj[r0])
            for c0, c1 in zip(np.r_[0, col_runs], np.r_[col_runs, nv]):
                i = int(ci[c0])
                hh = cell_h(i, j)
                fx = np.clip((xs_w[c0:c1] - i * cell) / q, 0, res - 1.001); fy = np.clip((ys_w[r0:r1] - j * cell) / q, 0, res - 1.001)
                x0 = fx.astype(int); y0 = fy.astype(int); tx = (fx - x0)[None, :]; ty = (fy - y0)[:, None]
                Y0, X0 = np.meshgrid(y0, x0, indexing='ij')
                H[r0:r1, c0:c1] = (hh[Y0, X0] * (1 - tx) + hh[Y0, X0 + 1] * tx) * (1 - ty) + (hh[Y0 + 1, X0] * (1 - tx) + hh[Y0 + 1, X0 + 1] * tx) * ty
                cache.pop((i, j), None)
        os.makedirs(os.path.dirname(hcache), exist_ok=True)
        np.save(hcache, H)
    hmin, hmax = float(H.min()) - 10.0, float(H.max()) + 10.0
    print(f'world window x {cx0:.0f}..{cx0 + size:.0f}, y {cy0:.0f}..{cy0 + size:.0f}: heights {H.min():.1f}..{H.max():.1f}')
    T.lap('template and heights')

    # Settlements: their own terrain inside the footprint (levelled, rotated to the campaign gate), blended out.
    towns = []
    scene_obj_dirs = []
    if a.settlements:
        import settlements as stl
        scene_obj_dirs = stl.scene_obj_dirs_for(modules, a.naval)
        # Own wall levels (--own-wall-levels): each listed town or castle at its campaign starting level, written for the
        # wrapper's later steps (siege layers, float scans) as native_wall_levels_<world>.tsv.
        stl.WALL_LEVELS.clear()
        if a.own_wall_levels:
            lv_all = stl.starting_wall_levels(modules, a.naval)
            pick = lv_all.keys() if a.own_wall_levels.strip() == 'all' else [s_.strip() for s_ in a.own_wall_levels.split(',') if s_.strip()]
            for sid_ in pick:
                if sid_ in lv_all:
                    stl.WALL_LEVELS[sid_] = f'level_{lv_all[sid_]}'
                else:
                    print(f'own wall levels: {sid_} has no fortification level in settlements.xml (stays level_3)')
            print(f'own wall levels: {len(stl.WALL_LEVELS)} towns and castles at their own level: ' +
                  ', '.join(f'{k} {v}' for k, v in sorted(stl.WALL_LEVELS.items())[:12]) + (' ...' if len(stl.WALL_LEVELS) > 12 else ''))
        stl.write_wall_levels(M, a.scene_name)
        wanted = None if a.settlements == 'all' else set(a.settlements.split(','))
        towns = stl.load(modules, M, float(meta.get('scale', 10)), scene_obj_dirs, nmg, rnm, wanted,
                         naval=a.naval, naval_positions=a.naval_positions, ports=a.ports, hideouts=a.hideouts)
        T.lap('settlements loaded')
        cities = {}
        if a.cities:
            # Bigger towns (city_build.py): plans attached before relax, which moves neighbours out of a city's radius.
            import city_build
            cities = city_build.prepare(towns, a.cities, modules, M)
        if a.relax_settlements:
            # Room for every settlement's whole native scene: crowded ones eased apart (offsets saved for the
            # campaign <-> world mapping).
            # Hideouts never move a settlement (roads, siege layers, interiors and the map sheet are tuned to their
            # positions): the settlements are relaxed among themselves, then the hideouts eased out of their way.
            shifts = stl.relax([t for t in towns if t.kind != 'hideout'], blend=a.relax_blend)
            hshift = stl.ease_hideouts([t for t in towns if t.kind == 'hideout'], [t for t in towns if t.kind != 'hideout'])
            if hshift:
                big = sorted(hshift.items(), key=lambda kv: -np.hypot(*kv[1]))[:5]
                print(f'hideouts eased: {sum(1 for v in hshift.values() if np.hypot(*v) > 1)} of {len(hshift)} moved; largest ' +
                      ', '.join(f'{k} {np.hypot(*v):.0f} m' for k, v in big))
                with open(os.path.join(M, f'native_hideout_shift_{a.scene_name}.tsv'), 'w') as fh:
                    for k, (dx, dy) in hshift.items():
                        fh.write(f'{k}	{dx:.1f}	{dy:.1f}' + NL)
            big = sorted(shifts.items(), key=lambda kv: -np.hypot(*kv[1]))[:5]
            print(f'settlements relaxed: {sum(1 for v in shifts.values() if np.hypot(*v) > 1)} moved; largest ' +
                  ', '.join(f'{k} {np.hypot(*v):.0f} m' for k, v in big))
            if a.ports:
                # Shipyards onto their coast (coordinator 2026-10-21): relax left 17 on islets 300-700 m offshore and three
                # inland. The water as coast_fix will make it: the campaign's sea and navigable river faces, and low
                # ground the campaign does not call land.
                import road_data as rd_p
                T_p = rd_p.terrain_raster(modules, sp, nv, scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=a.naval)
                tt_p = rd_p.TERRAIN
                sea_p = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
                river_p = np.isin(T_p, [tt_p['River'], tt_p['UnderBridge'], tt_p['NonNavigableRiver']])
                sea_f_p = np.isin(T_p, [tt_p['CoastalSea'], tt_p['OpenSea']])
                land_p = (T_p > 0) & ~sea_f_p & ~river_p
                water_p = sea_f_p | np.isin(T_p, [tt_p['River']]) | ((H < sea_p) & ~land_p & ~river_p)
                stl.place_ports(towns, water_p, sp, cx0, cy0, shifts)
                stl.PORT_SEA_MASK = (water_p, sp, cx0, cy0) if a.port_sea_from_map else None
                if a.port_river_level:
                    rp_ = mark_river_ports(towns, T_p, tt_p, sp, cx0, cy0)
                    print(f'river ports (--port-river-level): {len(rp_)} -- ' + (', '.join(rp_) or 'none'))
                del T_p, water_p, river_p, sea_f_p, land_p
            with open(os.path.join(M, f'native_settlement_shift_{a.scene_name}.tsv'), 'w') as fh:
                for k, (dx, dy) in shifts.items():
                    fh.write(f'{k}	{dx:.1f}	{dy:.1f}' + NL)
        # Inside this scene only, and no overlapping footprints: towns first, then castles, then villages.
        towns = [t for t in towns if cx0 + t.radius < t.world[0] < cx0 + size - t.radius and cy0 + t.radius < t.world[1] < cy0 + size - t.radius]
        placed = []
        for t in sorted(towns, key=lambda t: {'town': 0, 'castle': 1, 'village': 2, 'port': 3, 'hideout': 4}[t.kind]):
            if all(np.hypot(t.world[0] - o.world[0], t.world[1] - o.world[1]) > t.radius + o.radius + 2 * a.settlement_blend for o in placed):
                placed.append(t)
            elif t.kind == 'hideout':
                print(f'hideout {t.id} left out: overlaps a settlement')
        print(f'settlements: {len(placed)} placed of {len(towns)} inside the scene ' +
              str({k: sum(1 for t in placed if t.kind == k) for k in ('town', 'castle', 'village', 'port', 'hideout')}))
        # Hideouts: no gate or rotation in the data; each is turned so its border meets the world's ground best.
        hid = [t for t in placed if t.kind == 'hideout']
        if hid:
            def world_height(x, y):
                j = np.clip((np.asarray(x) - cx0) / sp, 0, H.shape[1] - 1.001); i = np.clip((np.asarray(y) - cy0) / sp, 0, H.shape[0] - 1.001)
                j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
                return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
            errs = [stl.orient_hideout(t, world_height) for t in hid]
            print(f'hideouts: {len(hid)} turned to their best border fit, rms mismatch median {np.median(errs):.1f} m, worst {max(errs):.1f} m')
        towns = placed
        got = stl.harvest_boxes(towns, M, a.scene_name, cx0, cy0)   # the game's outlines from the last nativetest
        if got:
            print(f'settlement outlines: {got} new piece outlines cached from native_boxes_{a.scene_name}.tsv')
        stl.BORDER_CAP = not a.no_border_cap
        stl.SMOOTH_SPOKES = a.smooth_spokes
        stl.DROP_EDGE_RING[0] = a.drop_edge_ring
        stl.CLIFF_BACKING = float(a.cliff_backing)
        stl.CLIFF_BANK_SLOPE = float(a.cliff_bank_slope)
        stl.CLIFF_GUARD_PAST_REACH = bool(a.cliff_guard_past_reach)
        stl.CLIFF_BLEND_DRY = int(a.cliff_blend_dry or 0)
        stl.CLIFF_WATER = cliff_water_mask(modules, sp, nv, meta, cx0, cy0, a.naval, a.cliff_guard_rivers, M) if a.cliff_backing > 0 and not a.cliff_backing_into_water else None
        stl.SEA_FLOOR = float(a.settlement_sea_floor)
        stl.SEA_FLOOR_PCT = float(a.settlement_sea_floor_pct)
        stl.SEA_FLOOR_IDS = frozenset(i.strip() for i in a.settlement_sea_floor_ids.split(',') if i.strip())
        stl.SEA_FLOOR_KEEP_PORTS[0] = bool(a.settlement_sea_floor_keep_ports)
        stl.REACH_IDS.clear()
        for it_ in (v_.strip() for v_ in a.settlement_reach_ids.split(',') if v_.strip()):
            k_, _, m_ = it_.partition(':')
            stl.REACH_IDS[k_] = float(m_)
        stl.SEA_FLOOR_BANK[0] = max(0.0, float(a.settlement_sea_floor_bank))
        if stl.SEA_FLOOR_KEEP_PORTS[0] or stl.SEA_FLOOR_BANK[0] > 0:
            _ports = {t.id: t for t in towns if t.kind == 'port'}
            for t in towns:
                if t.id + '_port' in _ports:
                    t.sea_floor_ports = [_ports[t.id + '_port']]
        if stl.SEA_FLOOR_IDS:
            _unknown = sorted(stl.SEA_FLOOR_IDS - {t.id for t in towns})
            if _unknown:
                raise SystemExit(f'--settlement-sea-floor-ids: not in this build: {", ".join(_unknown)}')
        stl.RING_EDGE_EXACT = a.ring_edge_exact
        stl.set_surroundings(towns, max_blend=a.settlement_blend_max)
        g_ledger = None
        if a.ground_ledger:
            # D130 (relay 11-30): every whole native building's ground at each step that can change a settlement's ground
            import ground_ledger
            g_ledger = ground_ledger.Ledger(towns, scene_obj_dirs)
            g_ledger.snap('loaded')
        if a.hybrid:
            # The hybrid world (hybrid_build.py): own ground cut to each native core, the plans' core edits applied, the
            # plan digests in the scene stamps. Before the supports: crags past a core are the outskirts' to make.
            import hybrid_build
            hybrid_build.MOATS[0] = a.hybrid_moats
            hybrid_build.PONDS[0] = a.hybrid_ponds
            hybrid_build.WALL_ROCKS[0] = float(a.hybrid_wall_rocks)
            hybrid_build.KEEP_QUAYS[0] = bool(a.hybrid_keep_quays)
            hybrid_build.COAST_TODAY[0] = bool(a.hybrid_coast_today)
            hybrid_build.LEVEL_CORE[0] = bool(a.hybrid_level_core)
            hybrid_build.LEVEL_GUARD[0] = level_guard_arg(a.hybrid_level_core_guard) if a.hybrid_level_core else None
            if a.hybrid_level_core_from:
                on_, guard_, why_ = level_decision(a.hybrid_level_core_from)
                hybrid_build.LEVEL_CORE[0], hybrid_build.LEVEL_GUARD[0] = on_, (guard_ if on_ else None)
                print(f'hybrid level decision: {why_}', flush=True)
            hybrid_build.VILLAGE_TREES[:] = village_trees_arg(a.hybrid_village_trees)
            hybrid_build.FLORA_STANDOFF[0] = max(0.0, float(a.hybrid_flora_standoff))
            if a.hybrid_flora_standoff > 0:
                print(f'hybrid flora stand-off: non-tree tile flora to {a.hybrid_flora_standoff:g} m of a cut core (trees 30 m)', flush=True)
            if a.hybrid_sea_guard:
                stl.SEA_GUARD[0] = sea_guard_arg(a.hybrid_sea_guard)
                print(f"hybrid sea guard: {len(stl.SEA_GUARD[0]['ref'])} reference levels from {a.hybrid_sea_guard}, margin "
                      f"{stl.SEA_GUARD[0]['pp']:g} points", flush=True)
            hybrid_rows_ = hybrid_build.prepare(towns, a.hybrid, scene_obj_dirs, maps_dir=a.hybrid_maps)
            T.lap('hybrid cores')
        stl.HARMONIC_RING = not a.no_harmonic_ring
        if g_ledger is not None:
            g_ledger.snap('hybrid')
        # Crags the bake drops (outer meshes inside a settlement's own ground) laid into its ground where their geometry
        # is known (support_meshes/<meta mesh>.tsv, autotest meshdump): the props natively standing on them stay grounded.
        n_sup = stl.apply_supports(towns, M, scene_obj_dirs)
        if n_sup:
            print(f'settlement supports: outer-mesh ground laid into {n_sup} settlements')
        if g_ledger is not None:
            g_ledger.snap('supports')
        # (vc12 plan gate 11-30: --native-seat no longer turns this off. It raises a settlement's own ground under its floating
        # buildings (up to 35 m: B5's tent, V1's houses), past the seat's lift cap; without it those float again. The seat then
        # runs on the final ground and finds them seated.)
        if a.float_native:
            # D078: the ground raised under buildings that float (nothing dropped; the user, 11-27). Before the digest below.
            ft_rows = []
            n_ft = stl.apply_footings(towns, scene_obj_dirs, ft_rows)
            with open(os.path.join(M, f'float_native_ground_{a.scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
                fh.write('settlement\tpiece\tlift_m\tsteepest_deg\traised_ha\tscene_x\tscene_y\tflag\n')
                fh.write(''.join('\t'.join(map(str, r)) + '\n' for r in ft_rows))
            print(f'float-native ground: raised under {len(ft_rows)} buildings in {n_ft} settlements, '
                  f'{sum(1 for r in ft_rows if r[7] != "-")} flagged (lift over 30 m or slope over 45 deg)', flush=True)
        if g_ledger is not None:
            g_ledger.snap('footings')
        # Each settlement's own height grid as it now is (the supports above change some): what the build cache keys the
        # products that read a scene's ground by (the scene's stamp alone misses a new support mesh).
        import build_cache
        h_dig = {}
        for t in towns:
            if id(t.h) not in h_dig:
                h_dig[id(t.h)] = build_cache.digest(t.h)
            t.h_digest = h_dig[id(t.h)]
        del h_dig
        if a.naval:
            # Harbours and fjords: a coastal settlement's own water is laid on the world's sea (settlements.apply_terrain).
            for t in towns:
                t.world_sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
        if a.band_relief and 'water' in meta:
            # The native battle maps' 50-600 m band -- knolls, terraces, dells, banks -- that the campaign heightmap lacks
            # (band_relief.py; user 2026-10-26: "look like the battle maps"). Before the settlements' ground, the slope
            # limit, roads, rivers and the fill, so all of those meet the bumpier world as they meet ours today.
            import band_relief
            import river_data as rd_br
            import native_ground as ng_br
            bt_path = os.path.join(M, a.ground_tiles_file or a.tiles_file or ('battle_tiles_naval.tsv' if naval_world else 'battle_tiles.tsv'))
            br_tiles = []
            if os.path.exists(bt_path):
                for line in open(bt_path, encoding='utf-8'):
                    f_ = line.rstrip(NL).split(chr(9))
                    if len(f_) >= 7:
                        br_tiles.append((float(f_[0]), float(f_[1]), float(f_[2]), f_[3], float(f_[4]), float(f_[5]), float(f_[6])))
            br_water = rd_br.river_mask(modules, sp, H.shape[0], scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=a.naval) > 0
            br_sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
            br_amp = a.band_amp if a.band_amp is not None else band_relief.AMP
            # Places left as they are (--band-relief-skip; coordinator 2026-10-27, the map-wide roll-out): harbours, so a port's
            # quays and its sea stay level, and bridge approaches. 'bridges': the campaign's bridge faces (Bridge, UnderBridge),
            # the only places a road crosses a river but fords (roads.py): fixed data, so the same inputs give the same world.
            # 'bridges_last' (as before 2026-11-02): the deployed world's roads where they cross campaign water. That made each
            # build's heights, and so its roads, follow the build before (build 60 left out 460 places, its rerun 436, and a
            # junction moved 300 m).
            br_skip, br_counts = [], {}
            byid = {t.id: t for t in towns}
            for spec in [s_.strip() for s_ in (a.band_relief_skip or '').split(',') if s_.strip()]:
                what, _, rr = spec.partition(':')
                rr = float(rr or 300.0)
                if what == 'ports':
                    pts = [(float(t.world[0]), float(t.world[1])) for t in towns if t.id.endswith('_port')]
                elif what == 'bridges':
                    import road_data as rd_bd
                    import roads as roads_bd
                    T_bd = rd_bd.terrain_raster(modules, sp, H.shape[0], scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=a.naval)
                    ii_, jj_ = np.nonzero((T_bd == roads_bd.T_['Bridge']) | (T_bd == roads_bd.T_['UnderBridge']))
                    pts, seen = [], set()
                    for i_, j_ in zip(ii_.tolist(), jj_.tolist()):
                        x_, y_ = cx0 + j_ * sp, cy0 + i_ * sp
                        cell = (int(x_ // 100), int(y_ // 100))   # one point per 100 m
                        if cell not in seen:
                            seen.add(cell)
                            pts.append((x_, y_))
                    del T_bd
                elif what == 'bridges_last':
                    pts, seen = [], set()
                    rf = os.path.join(M, f'native_roads_{a.scene_name}.tsv')
                    for line in (open(rf, encoding='utf-8') if os.path.exists(rf) else ()):
                        for xy in line.split():
                            try:
                                x_, y_ = (float(v) for v in xy.split(','))
                            except ValueError:
                                continue
                            i_, j_ = int((y_ - cy0) / sp), int((x_ - cx0) / sp)
                            if 0 <= i_ < br_water.shape[0] and 0 <= j_ < br_water.shape[1] and br_water[i_, j_]:
                                cell = (int(x_ // 100), int(y_ // 100))   # one point per 100 m: a crossing, not every sample on it
                                if cell not in seen:
                                    seen.add(cell)
                                    pts.append((x_, y_))
                else:
                    t_ = byid.get(what)
                    pts = [(float(t_.world[0]), float(t_.world[1]))] if t_ is not None else []
                br_counts[what] = len(pts)
                br_skip += [(x_, y_, rr) for x_, y_ in pts]
            if br_counts:
                print('band relief: left out round ' + ', '.join(f'{k} {v}' for k, v in br_counts.items()) + f' ({len(br_skip)} places)')
            if any(str(s_).strip() == 'all' for s_ in a.band_relief):
                band_relief.stamp(M, H, sp, cx0, cy0, br_tiles, br_sea, water=br_water, amp=br_amp, skip=br_skip)
            else:
                for (bx, by, br_r) in ng_br.parse_stamp(a.band_relief, towns):
                    band_relief.stamp(M, H, sp, cx0, cy0, br_tiles, br_sea, water=br_water, centre=(bx, by), radius=br_r, amp=br_amp, skip=br_skip)
            del br_water
            T.lap('band relief')
        lock = np.zeros(H.shape, bool)   # ground already owned by a placed settlement: later ones never move it
        backed_init(stl, H.shape, a.cliff_backing > 0 and a.cliff_backing_carvable)
        stamped = np.zeros(H.shape, bool)   # every vertex a settlement's ground changed (own ground and blend ring)
        for t in towns:
            r = t.outer + max(t.reach, getattr(t, 'reach_max', t.reach))   # (the adaptive reach can reach past t.reach)
            i0 = max(0, int((t.world[1] - cy0 - r) / sp)); i1 = min(nv, int((t.world[1] - cy0 + r) / sp) + 2)
            j0 = max(0, int((t.world[0] - cx0 - r) / sp)); j1 = min(nv, int((t.world[0] - cx0 + r) / sp) + 2)
            if i0 >= i1 or j0 >= j1:
                continue
            sub = H[i0:i1, j0:j1]
            before = sub.copy()
            core = stl.apply_terrain([t], wx[i0:i1, j0:j1], wy[i0:i1, j0:j1], sub, a.settlement_blend, lock[i0:i1, j0:j1], backed=backed_window(stl, i0, i1, j0, j1))
            stamped[i0:i1, j0:j1] |= np.abs(sub - before) > 0.05
            if stl.SEA_FLOOR_BANK[0] > 0 and getattr(t, 'sea_floor_rise', 0.0) > 0:
                t.bank_win = (i0, i1, j0, j1, np.abs(sub - before) > 0.05)   # (--settlement-sea-floor-bank: built after coast_fix)
            lock[i0:i1, j0:j1] |= core
            print(f'settlement {t.id} ({t.kind}, {t.scene}): footprint r={t.radius:.0f} m, own scene to {t.outer:.0f} m, world bends to meet it over {t.reach:.0f} m, rotation {np.degrees(t.theta):.0f} deg, level offset {t.dz:.1f} m' +
                  (' (its water on the sea)' if getattr(t, 'coastal', False) else '') +
                  (' (coast from the map: --port-sea-from-map)' if getattr(t, 'sea_from_map', False) and getattr(t, 'coastal', False) else '') +
                  (f' (raised {t.sea_floor_rise:.1f} m: --settlement-sea-floor)' if getattr(t, 'sea_floor_rise', 0.0) else '') +
                  (f'; edge mismatch max {float(np.abs(t.edge_mismatch).max()):.1f} / p95 {float(np.percentile(np.abs(t.edge_mismatch), 95)):.1f} m'
                   if getattr(t, 'edge_mismatch', None) is not None and len(t.edge_mismatch) else '') +
                  (f'; level band {t.level_band[0]:.1f}..{t.level_band[1]:.1f} m (5-95 %, {t.level_band[2]} pts, '
                   f'{100 * getattr(t, "level_band_sea", 0.0):.0f} % under the sea)' if getattr(t, 'level_band', None) else '') +
                  (f'; at today\'s reach {t.dz_today:.1f} m' +
                   (f' (band {t.level_band_today[0]:.1f}..{t.level_band_today[1]:.1f}, {100 * getattr(t, "level_band_today_sea", 0.0):.0f} % under the sea)'
                    if getattr(t, 'level_band_today', None) else '') if getattr(t, 'dz_today', None) is not None else '') +
                  (f'; seam fit p95 at the core edge\'s level {t.level_fit[0]:.1f} / today\'s {t.level_fit[1]:.1f} m'
                   if getattr(t, 'level_fit', None) else '') +
                  (f'; LEVEL GUARD: today\'s level kept (the core edge\'s {t.level_guarded[0]:.1f} m moved it {t.level_guarded[1]:.1f} m, '
                   f'its band spread {t.level_guarded[2]:.1f} m)' if getattr(t, 'level_guarded', None) else '') +
                  (f'; SEA GUARD: the reference level {t.sea_guarded[1]:.1f} m kept (the chosen {t.sea_guarded[0]:.1f} m put '
                   f'{100 * t.sea_guarded[2]:.0f} % of its own land under the sea, the reference {100 * t.sea_guarded[3]:.0f} %)'
                   if getattr(t, 'sea_guarded', None) else '') +
                  (f'; own land under the sea {100 * t.sea_check[0]:.0f} % (reference level {100 * t.sea_check[1]:.0f} %)'
                   if getattr(t, 'sea_check', None) and not getattr(t, 'sea_guarded', None) else ''))
        if stl.SEA_GUARD[0] is not None:
            # (--hybrid-sea-guard: one line with every settlement it moved, for the census -- S5's review of f8d9e464)
            sg_moved = [t for t in towns if getattr(t, 'sea_guarded', None)]
            print(f'hybrid sea guard: {len(sg_moved)} settlements kept the reference level' + (': ' + ', '.join(
                f'{t.id} {t.sea_guarded[0]:.1f} -> {t.sea_guarded[1]:.1f} m ({100 * t.sea_guarded[2]:.0f} -> {100 * t.sea_guarded[3]:.0f} % '
                f'under the sea)' for t in sg_moved) if sg_moved else ''), flush=True)
        # The ground-shape switches, one line each with the settlements they touch (coordinator 2026-10-26: if 49's pairs
        # regress, 50 turns them off one at a time).
        def _shape(label, on, vals, what):
            v = [x for x in vals if x > 1.0]
            print(f'ground shape: {label} {"on" if on else "off"} -- {len(v)} settlements {what}' + (f' (up to {max(v):.0f} m)' if v else ''))
        n_h = sum(1 for t in towns if getattr(t, 'harmonic_filled', False))
        print(f'ground shape: harmonic ring {"on" if stl.HARMONIC_RING else "off"} -- {n_h} settlements with rings filled')
        print(f'ground shape: ring edge exact {"on" if stl.RING_EDGE_EXACT and stl.HARMONIC_RING else "off"} -- {n_h if stl.RING_EDGE_EXACT else 0} settlements with rings started at their own edge')
        _shape('adaptive reach', stl.ADAPTIVE_REACH, [getattr(t, 'reach_widened', 0.0) for t in towns], "rings widened past their reach")
        print(f'ground shape: settlement sea floor {"on (" + format(stl.SEA_FLOOR, "g") + " m, p" + format(stl.SEA_FLOOR_PCT, "g") + (", only " + ",".join(sorted(stl.SEA_FLOOR_IDS)) if stl.SEA_FLOOR_IDS else "") + ")" if stl.SEA_FLOOR >= 0 else "off"} -- '
              + ', '.join(f'{t.id} +{t.sea_floor_rise:.1f} m' + (f' (its port kept: {t.sea_floor_port_kept} cells)' if getattr(t, 'sea_floor_port_kept', 0) else '')
                          + (f' (sea bank at {stl.SEA_FLOOR_BANK[0]:g}: {t.sea_bank["cells"]} cells, {t.sea_bank["new_land"]} from sea to land, '
                             f'up to {t.sea_bank["max_raise"]:.1f} m, {t.sea_bank["width"]:.0f} m out, {t.sea_bank["held"]} held)' if getattr(t, 'sea_bank', None) else '')
                          for t in towns if getattr(t, 'sea_floor_rise', 0.0)))
        _shape('border cap', stl.BORDER_CAP, [getattr(t, 'border_cut', 0.0) for t in towns],
               "own ground " + ("stopped inside" if stl.BORDER_CAP else "running past") + " their scene's terrain")
        _shape('spoke smoothing', stl.SMOOTH_SPOKES, [getattr(t, 'spokes_cut', 0.0) for t in towns],
               "own-ground spokes " + ("trimmed" if stl.SMOOTH_SPOKES else "left (would trim)"))
        _shape('cliff backing', stl.CLIFF_BACKING > 0, [getattr(t, 'cliff_backing_added', 0.0) for t in towns],
               f"own ground carried over their rim cliffs' banks ({sum(getattr(t, 'cliff_backed', 0) for t in towns)} directions)")
        if stl.CLIFF_BACKING > 0:
            cut_ = sorted(((getattr(t, 'cliff_water_cut', 0), t.id) for t in towns if getattr(t, 'cliff_water_cut', 0)), reverse=True)
            print(f'ground shape: cliff backing water guard {"on" if stl.CLIFF_WATER is not None else "off"} -- {len(cut_)} settlements '
                  f'stopped short of the world\'s water ({sum(c for c, _ in cut_)} directions)' + ''.join(f'; {i} {c}' for c, i in cut_[:8]))
            cliff_bank_log(stl, towns)
            if stl.CLIFF_BLEND_DRY:
                held_ = sorted(((getattr(t, 'cliff_blend_held', 0), t.id) for t in towns if getattr(t, 'cliff_blend_held', 0)), reverse=True)
                print(f'ground shape: cliff blend dry -- {len(held_)} settlements\' rings kept off the world\'s water past their carried edge '
                      f'({sum(c for c, _ in held_)} vertices)' + ''.join(f'; {i} {c}' for c, i in held_[:8]))
        moved = stl.limit_slopes(H, sp, lock, max_deg=a.max_slope)
        # Despike the settlements' own ground (playtest 2, the grass pyramid NW of Epicrotea): a scene mound or hole only
        # one 12.7 m vertex wide becomes a pyramid or pit; a vertex more than 2.5 m off its 4 neighbours' mean is pulled
        # back (props on the ground are re-seated on the result).
        spikes = 0
        # Own ground and the blend ring outside the walled interiors (terraces inside the walls are real). The blend ring
        # carries the scene's narrow features too: the Epicrotea pyramid (25437, 25730) lies just beyond EN1's own
        # ground, so a lock-only mask missed it (round-3 build).
        open_ground = lock | stamped
        del stamped
        for t in towns:
            r = t.radius
            i0 = max(0, int((t.world[1] - cy0 - r) / sp)); i1 = min(nv, int((t.world[1] - cy0 + r) / sp) + 2)
            j0 = max(0, int((t.world[0] - cx0 - r) / sp)); j1 = min(nv, int((t.world[0] - cx0 + r) / sp) + 2)
            if i0 < i1 and j0 < j1:
                open_ground[i0:i1, j0:j1] &= np.hypot(wx[i0:i1, j0:j1] - t.world[0], wy[i0:i1, j0:j1] - t.world[1]) > r
        # Spikes and pits only, eased to the neighbours' median +- 1 m. Ridges, valleys and slopes continue along their own
        # line, so they never qualify (a 4-neighbour mean test eased 84k vertices of real ridges and crests, 2026-10-17).
        nb = np.stack([H[1 + di:H.shape[0] - 1 + di, 1 + dj:H.shape[1] - 1 + dj] for di in (-1, 0, 1) for dj in (-1, 0, 1)
                       if di or dj])
        c = H[1:-1, 1:-1]
        med = np.median(nb, axis=0)
        # A mound or hole one or two vertices wide (the grass pyramid NW of Epicrotea is two): more than 4 m off the
        # neighbours' median with at most ONE neighbour within 2 m of it. A ridge or valley has two (along its line).
        peak = (c - med > 4.0) & ((nb > c - 2.0).sum(axis=0) <= 1)
        pit = (med - c > 4.0) & ((nb < c + 2.0).sum(axis=0) <= 1)
        fix = np.zeros(H.shape, bool)
        fix[1:-1, 1:-1] = (peak | pit) & open_ground[1:-1, 1:-1]
        target = np.zeros(H.shape, H.dtype)
        target[1:-1, 1:-1] = np.where(peak, med + 1.0, med - 1.0)
        delta = np.where(fix, H - target, 0.0)
        spikes = int(fix.sum())
        if spikes:
            order = np.argsort(-np.abs(delta), axis=None)[:20]
            print('settlement ground: largest eased spikes / pits (x, y, metres): ' + ', '.join(
                f'({cx0 + (k % H.shape[1]) * sp:.0f},{cy0 + (k // H.shape[1]) * sp:.0f}) {float(delta.flat[k]):+.1f}' for k in order))
        H[fix] = target[fix]
        print(f'settlement ground: {spikes} spike / pit vertices eased')
        if a.settlement_water:
            # Settlement water (RIVERS_DESIGN V2a): inland settlements' own rivers, moats and ponds get a local water
            # planes at their scene's water level, tile by tile, left out where they would show over lower dry ground.
            def final_height(x, y):
                j = np.clip((np.asarray(x) - cx0) / sp, 0, H.shape[1] - 1.001); i = np.clip((np.asarray(y) - cy0) / sp, 0, H.shape[0] - 1.001)
                j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
                return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
            carved = 0
            water_deep = np.zeros(H.shape, bool)
            for t in towns:
                if getattr(t, 'water', None) is None or t.water < -50 or getattr(t, 'coastal', False) or t.kind in ('hideout', 'port'):
                    continue
                r = getattr(t, 'outer', t.radius) + 10.0
                i0 = max(0, int((t.world[1] - cy0 - r) / sp)); i1 = min(nv, int((t.world[1] - cy0 + r) / sp) + 2)
                j0 = max(0, int((t.world[0] - cx0 - r) / sp)); j1 = min(nv, int((t.world[0] - cx0 + r) / sp) + 2)
                if i0 < i1 and j0 < j1:
                    carved += stl.carve_water(t, wx[i0:i1, j0:j1], wy[i0:i1, j0:j1], H[i0:i1, j0:j1], deep_out=water_deep[i0:i1, j0:j1])
            print(f"settlement water: {carved} terrain vertices lowered into the settlements' own channels")
            got = []
            for t in towns:
                wp = stl.water_plane(t, final_height)
                if wp is not None:
                    t.water_plane = wp
                    got.append((t, wp))
            print('settlement water, towns and castles: ' + '; '.join(f'{k} {v}' for k, v in sorted(stl.WATER_LOG.items())
                                                                     if k.startswith(('town_', 'castle_E', 'castle_N'))))
            print(f'settlement water: {len(got)} settlements ({sum(1 for t, _ in got if t.kind == "village")} villages, '
                  f'{sum(1 for t, _ in got if t.kind == "town")} towns, {sum(1 for t, _ in got if t.kind == "castle")} castles), '
                  f'{sum(len(w["planes"]) for _, w in got)} planes; {sum(w["dropped"] for _, w in got)} wet tiles left dry (they would show over lower ground)')
        print(f'slope limit {a.max_slope:.0f} deg: {moved} terrain vertices eased (settlement ground untouched)')
        hmin, hmax = float(H.min()) - 10.0, float(H.max()) + 10.0
    T.lap('placement and settlement ground')
    if a.assets_only:
        # Same heights, placement and grid as the full build, so the bridges still meet the scene's grid navmesh.
        sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
        nq, nres, NH, dry = grid_heights(a, H, sp, nv, size, sea, towns, cx0, cy0)
        if towns:
            write_settlement_props(M, a.scene_name, towns, cx0, cy0, size)
            add_scene_look(M, a.scene_name, towns, scene_obj_dirs)
            write_settlement_nav(M, a.scene_name, towns, cx0, cy0, NH, nq, dry)
        return
    # Roads between the settlements (roads.py): laid into the heights now, painted with the 'yol' layer below.
    tiles = []
    tiles_file = os.path.join(M, a.tiles_file or ('battle_tiles_naval.tsv' if naval_world else 'battle_tiles.tsv'))
    if a.battle_tiles and not os.path.exists(tiles_file):
        raise SystemExit(f'--battle-tiles: {tiles_file} missing (run build_stitched_world.py --tiles first)')

    def read_tiles(path):
        out_ = []
        for line in open(path, encoding='utf-8'):
            f = line.rstrip(NL).split(chr(9))
            tx, ty = float(f[0]), float(f[1])
            if cx0 - 2 * a.tile_spacing <= tx <= cx0 + size + 2 * a.tile_spacing and cy0 - 2 * a.tile_spacing <= ty <= cy0 + size + 2 * a.tile_spacing:
                out_.append((tx, ty, float(f[2]), f[3], float(f[4]), float(f[5]), float(f[6])))
        return out_
    if a.battle_tiles:
        tiles = read_tiles(tiles_file)
        print(f'battle tiles: {len(tiles)} in this scene ({len(set(t[3] for t in tiles))} battle scenes)')
    # Native ground paints from battle tiles whether or not their props are baked (--battle-tiles); its own tiles file
    # (--ground-tiles-file) lets the ground cover the whole map while the props stay those of another build.
    ground_tiles = tiles
    if ground_mode == 'native':
        gt_file = os.path.join(M, a.ground_tiles_file) if a.ground_tiles_file else tiles_file
        if gt_file != tiles_file or not a.battle_tiles:
            ground_tiles = read_tiles(gt_file) if os.path.exists(gt_file) else []
        if not ground_tiles:
            print(f'native ground: no battle tiles ({gt_file}): every region uses its fallback recipe (build_stitched_world.py --tiles-only)')
        else:
            print(f'native ground: {len(ground_tiles)} battle tiles from {os.path.basename(gt_file)} ({len(set(t[3] for t in ground_tiles))} battle scenes)')
    R = np.zeros_like(H)
    road_lines, road_segments = [], None
    if towns and not a.no_roads:
        # The tiered network over the campaign's walkable ground (roads.py, ROADS_DESIGN.md R1): writes
        # native_roads_ / native_road_graph_ / native_road_nodes_<scene>.tsv and road_tier_<scene>.png.
        import roads
        sea_r = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
        square_, square_key_ = None, ''
        if a.long_bridges and a.rivers:
            # --long-bridges' square crossings (bridges.square_roads): the roads turn square to the navigable channels over
            # their spans before they are laid. The channels from the river plan on the ground before the roads (the plan
            # below, on the laid ground and after coast_fix, may differ by a few points at a reach's head).
            import hashlib, rivers, river_data, road_data as rd_sq
            wfm_sq = a.river_width_from_map or []
            rivers.WIDTH_BATTLE[0] = {'battle': 'all', 'battle-nav': 'nav'}.get(wfm_sq[0], '') if wfm_sq else ''
            rivers.WIDTH_FROM_MAP[:] = [0.0, 0.0] if (not wfm_sq or rivers.WIDTH_BATTLE[0]) else [float(wfm_sq[0]), float(wfm_sq[1] if len(wfm_sq) > 1 else wfm_sq[0])]
            sea_sq = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
            sq_lines, _ = river_net(modules, sp, nv - 1, float(meta.get('scale', 50)), (cx0, cy0), a, M)
            rivers.MAX_TRENCH[0] = float(a.river_max_trench or 0.0)
            rivers.NAV_RELINK[0] = bool(a.river_nav_relink)   # (set again below: the squared crossings are the relinked plan's)
            if rivers.WIDTH_BATTLE[0]:
                river_data.battle_widths(sq_lines, modules, M, scale=float(meta.get('scale', 50)), naval=a.naval)
            if a.water_one_surface:
                # (R-121 step A: the courses found here, before the roads, are cached and reused for the real plan below)
                import water_surface
                rivers.RIDGE_EXCEPT[:] = rivers.parse_ridge_except(a.river_ridge_except)
                rivers.RIDGE_PASS[:] = [float(v) for v in a.river_ridge_pass.split(',')] if a.river_ridge_pass else [0.0, 0.0]
                rivers.LOCAL_BUDGET[:] = [tuple(float(v) for v in c_.split(',')) for c_ in a.river_local_budget.split(';') if c_.strip()]
                water_surface.keep_navigation(sq_lines, H, sp, sea_sq, rd_sq.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval),
                                              a.river_budget, (cx0, cy0), a.river_pools, not a.river_past_bridges)
                water_surface.route_lines(sq_lines, H, sp, (cx0, cy0), lock=locals().get('lock'), ports=[tuple(t.world) for t in (towns or []) if t.kind == 'port'])
            rivers.plan(sq_lines, H.copy(), sp, sea_sq, rd_sq.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval), budget=a.river_budget,
                        origin=(cx0, cy0), pools=a.river_pools, bridge_heads=not a.river_past_bridges, log=lambda *_: None)
            import bridges as bridges_sq
            lock_sq = locals().get('lock')
            # (H: the ground as the roads see it when they call this, before they are laid)
            square_ = lambda segs: bridges_sq.square_roads(segs, sq_lines, sp, H.shape, (cx0, cy0), lock=lock_sq, H=H, sea=sea_r,
                                                           gmax={t_: c_['gmax'] for t_, c_ in roads.TIERS.items()})
            hq = hashlib.sha1(open(os.path.join(HERE, 'bridges.py'), 'rb').read())
            for ln in sq_lines:
                hq.update(np.asarray(ln['pts'], np.float64).tobytes()); hq.update(np.asarray(ln['nav']).tobytes())
                hq.update(repr([rivers.channel_width(w_, True, None if ln.get('wbt') is None else ln['wbt'][k_]) for k_, w_ in enumerate(ln['w'])]).encode())
            if lock_sq is not None:
                hq.update(np.packbits(lock_sq).tobytes())
            square_key_ = hq.hexdigest()
        # Hideouts are road obstacles (roads.py reads their spots itself), never road ends.
        coast_keep_ = None
        if a.road_coast_aware:
            # (D149: the ground coast_fix leaves alone, below -- its lock; with no settlement placed, none)
            if not a.rivers:
                raise SystemExit('--road-coast-aware: the coast is lowered by --rivers (coast_fix); without it there is nothing to avoid')
            coast_keep_ = locals().get('lock')
            coast_keep_ = np.zeros(H.shape, bool) if coast_keep_ is None else coast_keep_.copy()
        R, road_lines, rs = roads.build([t for t in towns if t.kind != 'hideout'], H, sp, cx0, cy0, sea_r, modules=modules, module_dir=M, scene_name=a.scene_name,
                                        hideouts_at={t.id: tuple(t.world) for t in towns if t.kind == 'hideout'},
                                        naval=naval_world, scale=float(meta.get('scale', 50)), square=square_, square_key=square_key_,
                                        coast_keep=coast_keep_)
        road_segments = rs['segments']
        if a.land_growth:
            # R-122: the land-growth run's lanes and roads, laid like the routed roads (the lines stay index-matched to the segments)
            import land_growth_build as lgb_
            lg_run = lgb_.load(a.land_growth, cx0, cy0, sp, H.shape)
            lg_major = lgb_.major_segments(lg_run, H, R, sp)
            road_segments = road_segments + lg_major
            road_lines = list(road_lines) + [s_['pts'] for s_ in lg_major]
            if a.land_growth_graph:
                # the lanes as edges the game's parties can take (until 2026-11-22 they were ground only), before the edges are ranked
                import land_growth_roads as lgr_
                gp_, np_ = (os.path.join(M, f'native_road_{k_}_{a.scene_name}.tsv') for k_ in ('graph', 'nodes'))
                g_ = lgr_.Graph.read(gp_, np_, cx0, cy0)
                # (--graph-roads: each join from the lane's nearest point, a gate's own road before the gate; D067 near joins)
                la_, _ = lgr_.add_lanes(g_, [c_ for c_ in lg_run['paths'] if c_['rank'] >= 3], near_joins=bool(a.graph_roads))
                # the lanes as the graph holds them, joined to the node each end meets (up to GATE m past the lane's own end): the pieces
                # keep ROAD_GAP from these too (R-132 asset kits 11-29: a chopping block 0.06 m from edge 235's joining stub, R2)
                lg_graph_ways_ = [dict(pts=np.asarray(g_.edges[i_]['pts'], np.float64), tier=int(g_.edges[i_]['tier'])) for i_ in la_]
                print(f'road graph: {len(g_.rim(H.shape[0] * sp))} roads leave the window')
                g_.write(gp_, np_, cx0, cy0)
                lgr_.stamp_tier(os.path.join(M, f'road_tier_{a.scene_name}.png'), g_, la_, cx0, cy0)
            if a.land_growth_work_kinds and not a.land_growth_work:
                raise SystemExit('--land-growth-work-kinds needs --land-growth-work')
            if a.land_growth_work:
                # the rank of each routed edge (roads.build wrote or restored the file just now, without the column)
                import land_growth_work as lgw_
                if not a.countryside:
                    raise SystemExit('--land-growth-work: the furlong rows go into native_worksites, which --countryside writes')
                lgw_.rank_graph(os.path.join(M, f'native_road_graph_{a.scene_name}.tsv'), lg_run['paths'], cx0, cy0)
                lg_seeds_ = lgw_.read_seeds(lg_run['dir'])
                lgw_.write_paths(os.path.join(M, f'native_land_paths_{a.scene_name}.tsv'), lg_run['paths'], lg_seeds_, sp)
        print(f"roads: {rs['routed']} of {rs['links']} links routed ({len(rs['failed'])} failed), {rs['km']:.0f} km in {rs['roads']} segments "
              f"(T1 {rs['km_by_tier'][1]:.0f}, T2 {rs['km_by_tier'][2]:.0f}, T3 {rs['km_by_tier'][3]:.0f} km), "
              f"{rs['settlements_connected']} of {rs['settlements']} settlements connected, {rs['seconds']:.0f} s")
    T.lap('roads')
    # Rivers (RIVERS_DESIGN V2b, user 2026-10-16: "the rivers and seas of Calradia in the right places"): the campaign's
    # big rivers carved into the ground before the roads are laid -- navigable reaches to under the sea (the global
    # water fills them, ships float), upper reaches as channels with local water planes; settlements' own ground locked.
    river_planes, river_water = [], None
    river_water_kind = None   # which river_water below is live ('planned' / 'fill'): --flora-workers sends its grid_samplers twin
    bridge_pieces, bridge_decks, bridge_deck_kinds = [], [], []
    if a.rivers:
        import rivers, river_data, road_data as rd
        sea_w = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
        T_c = rd.terrain_raster(modules, sp, nv, scale=float(meta.get('scale', 50)), origin=(cx0, cy0), naval=a.naval)
        keep_w = coast_keep_port_ways(H, sp, towns, sea_w + 0.3, T_c, locals().get('lock'), cx0, cy0) if a.coast_keep_port_ways else None
        rivers.COAST_GRADE[:] = [float(v) for v in a.coast_grade.split(',')] + ([30.0] if a.coast_grade and ',' not in a.coast_grade else []) if a.coast_grade else [0.0, 30.0]
        rivers.coast_fix(H, T_c, sea_w, lock=locals().get('lock'), keep=keep_w, sp=sp)
        del T_c
        for t_ in [t_ for t_ in towns if getattr(t_, 'bank_win', None) is not None]:
            sb_ = stl.sea_bank_after_coast(t_, H, wx, wy, locals().get('lock'), sea_w + 0.3, keep=keep_w)
            print(f'ground shape: sea bank (after the coast) {t_.id} at {stl.SEA_FLOOR_BANK[0]:g}: {sb_["cells"]} cells, {sb_["new_land"]} '
                  f'from sea to land, up to {sb_["max_raise"]:.1f} m, {sb_["width"]:.0f} m out, {sb_["held"]} held')
            t_.bank_win = None
        rlines, _ = river_net(modules, sp, nv - 1, float(meta.get('scale', 50)), (cx0, cy0), a, M)
        if a.streams > 0:
            # Streams the map doesn't draw, from the ground's own drainage (streams.py, a prototype).
            import streams as streams_mod
            rlines = rlines + streams_mod.network(H, sp, sea_w, streams_mod.blocked_mask(H, sp, rlines, towns, (cx0, cy0)), (cx0, cy0), a.streams)
        wfm_ = a.river_width_from_map or []
        rivers.WIDTH_BATTLE[0] = {'battle': 'all', 'battle-nav': 'nav'}.get(wfm_[0], '') if wfm_ else ''
        rivers.CUT_SPIKES[0] = bool(a.river_cut_spikes)
        rivers.CUT_TAPER[0] = float(a.river_cut_taper or 0.0)
        rivers.NAV_RELINK[0] = bool(a.river_nav_relink)
        rivers.UPLAND[0] = float(a.river_upland or 0.0)
        rivers.RIDGE_EXCEPT[:] = rivers.parse_ridge_except(a.river_ridge_except)
        rivers.RIDGE_PASS[:] = [float(v) for v in a.river_ridge_pass.split(',')] if a.river_ridge_pass else [0.0, 0.0]
        rivers.LOCAL_BUDGET[:] = [tuple(float(v) for v in c_.split(',')) for c_ in a.river_local_budget.split(';') if c_.strip()]
        rivers.FLOODPLAIN[0] = bool(a.river_floodplain)
        rivers.NAV_CUT[0] = bool(a.river_nav_cut)
        rivers.SHELF_PAST_BAND[0] = bool(a.river_shelf_past_band)
        if a.river_shelf_past_band and not a.river_floodplain:
            print('--river-shelf-past-band needs --river-floodplain: no shelf without it')
        water_slopes_flags(a, rivers)
        rivers.WIDTH_FROM_MAP[:] = [0.0, 0.0] if (not wfm_ or rivers.WIDTH_BATTLE[0]) else [float(wfm_[0]), float(wfm_[1] if len(wfm_) > 1 else wfm_[0])]
        if rivers.WIDTH_BATTLE[0]:
            river_data.battle_widths(rlines, modules, M, scale=float(meta.get('scale', 50)), naval=a.naval)
        rivers.MAX_TRENCH[0] = float(a.river_max_trench or 0.0)
        if a.water_one_surface:
            # (R-121 step A: each river inside its band on the way water would go; the same courses as the roads' plan above)
            import water_surface
            water_surface.keep_navigation(rlines, H, sp, sea_w, rd.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval),
                                          a.river_budget, (cx0, cy0), a.river_pools, not a.river_past_bridges)
            water_surface.route_lines(rlines, H, sp, (cx0, cy0), lock=locals().get('lock'), ports=[tuple(t.world) for t in (towns or []) if t.kind == 'port'])
        if a.river_plan_dump:
            # The plan's input exactly as rivers.plan gets it: the heights before any carve, and the lines after the battle
            # widths (--river-width-from-map changes their bands, which bed_along and so the budget read), with the plan's
            # settings. (Before 2026-11-04 the dump came before the widths; a replay on rivers.py's own height cache, from
            # 2026-10-13, was 40 % of vertices off by over 1 m and mis-sized A7_3's budget.)
            import pickle
            with open(a.river_plan_dump, 'wb') as fh:
                pickle.dump(dict(H=H, sp=sp, sea=sea_w, lines=rlines, sites=rd.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval), lock=locals().get('lock'), cx0=cx0, cy0=cy0,
                                 towns=[(t.id, t.kind, t.world[0], t.world[1]) for t in (towns or [])], segments=[dict(pts=s_['pts'], tier=s_['tier'], culture=s_.get('culture', '')) for s_ in (road_segments or [])],
                                 plan=dict(budget=a.river_budget, pools=a.river_pools, bridge_heads=not a.river_past_bridges, relink=rivers.NAV_RELINK[0],
                                           upland=rivers.UPLAND[0], max_trench=rivers.MAX_TRENCH[0], width_battle=rivers.WIDTH_BATTLE[0], ridge_pass=a.river_ridge_pass,
                                           local_budget=a.river_local_budget, ridge_except=a.river_ridge_except)), fh, protocol=4)
            print(f'river plan: input dumped to {a.river_plan_dump}')
            if a.river_plan_stop:
                print('river plan: --river-plan-stop, stopping')
                sys.exit(0)
        river_reaches, _ = rivers.plan(rlines, H, sp, sea_w, rd.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval), budget=a.river_budget, origin=(cx0, cy0), pools=a.river_pools, bridge_heads=not a.river_past_bridges)
        if a.port_river_level and towns:
            rlines += relevel_river_ports(towns, rlines, H, wx, wy, sp, cx0, cy0, lock, sea_w, join=a.port_river_join)
        if a.port_mouths and towns:
            import port_mouths
            port_mouths.SMOOTH[0] = bool(a.port_mouths_smooth)
            only_ = frozenset(i.strip() for i in a.port_mouths_ids.split(',') if i.strip())
            unknown_ = sorted(only_ - {t.id for t in towns if t.kind == 'port'})
            if unknown_:
                raise SystemExit(f'--port-mouths-ids: not a port of this build: {", ".join(unknown_)}')
            # (v2, 15-11: a least-cost path round the port's own props, roads and other settlements; verified after the carve)
            rlines += port_mouths.build_lines_v2(towns, H, sp, cx0, cy0, sea_w, lock=locals().get('lock'), road_lines=road_lines,
                                                 props_of=lambda t_: [(float(r_.split('\t')[2]), float(r_.split('\t')[3]))
                                                                      for r_ in stl.entity_rows(t_, cx0, cy0, size)], only=only_)
        # Roads cross on causeways (fords): the channels are not carved within ~13 m of a road, so the links the
        # roads made on the uncarved ground stay walkable (37 were lost when the rivers came first). Bridges: S4.
        # Bridges (bridges.py, R4): crossings near the native bridge sites; the channel is carved under them.
        import bridges as bridges_mod
        bdims = bridges_mod.piece_dims(M)
        crossing = bridges_mod.find(road_segments or [], rivers.channel_mask(rlines, H.shape, sp, (cx0, cy0), min_half=sp), sp,
                                    rd.bridge_sites(modules, scale=float(meta.get('scale', 50)), naval=a.naval), (cx0, cy0)) if road_segments else []
        bridges_mod.LONG[0] = bool(a.long_bridges)
        if a.bridge_deck_clear is not None:
            bridges_mod.DECK_CLEAR = float(a.bridge_deck_clear)
        if a.long_bridges and crossing:
            bridges_mod.mark_nav(crossing, rivers.channel_mask(rlines, H.shape, sp, (cx0, cy0), min_half=sp, only_nav=True), sp)
        bridge_list = bridges_mod.choose(crossing, bdims, lock=locals().get('lock'), sp=sp, every=a.bridges_every)
        bspan = {}
        for br in bridge_list:
            bspan.setdefault(br['seg'], []).append((br['k0'], br['k1']))

        def g_pre(x, y, Hs=H.copy()):
            j = min(max(x / sp, 0.0), Hs.shape[1] - 1.001); i = min(max(y / sp, 0.0), Hs.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((Hs[i0, j0] * (1 - tj) + Hs[i0, j0 + 1] * tj) * (1 - ti) + (Hs[i0 + 1, j0] * (1 - tj) + Hs[i0 + 1, j0 + 1] * tj) * ti)
        for br in bridge_list:
            br['deck'] = max(g_pre(*br['a']), g_pre(*br['b']))
            if a.long_bridges and br.get('nav'):
                br['deck'] = max(br['deck'], sea_w + bridges_mod.DECK_CLEAR)   # (sea_w is the scene's sea level, 26.9 on the War Sails map)
        if a.long_bridges:
            nb_ = [b_ for b_ in bridge_list if b_.get('nav')]
            print(f'long bridges: {len(nb_)} over navigable water, spans ' + (', '.join(f'{b_["span"]:.0f}' for b_ in sorted(nb_, key=lambda q: -q['span'])[:12]) or '-')
                  + f' m; decks at least {bridges_mod.DECK_CLEAR:g} m over the water; {sum(1 for c_ in crossing if c_.get("nav"))} navigable crossings in all')
        print(f'bridges: {len(crossing)} road crossings of the rivers, {len(bridge_list)} bridged '
              f'({sum(1 for b_ in bridge_list if b_["kind"] == "stone")} stone, {sum(1 for b_ in bridge_list if b_["kind"] == "timber")} timber), '
              f'the rest fords' + ('' if bdims else ' (no bridge meshes dumped: meshdump stone_bridge_wide_extension bd_village_bridge)'))
        rlock = river_lock(stl, locals().get('lock'), H.shape)
        for si_, ln in enumerate(road_lines):
            p_ = np.asarray(ln, dtype=np.float64)
            if len(p_) < 2:
                continue
            if road_segments and si_ < len(road_segments) and 'land_growth' in road_segments[si_].get('flags', ()):
                # R-122: the land-growth lanes follow the land; the carve and shelf may lower under them (locked, they
                # stood as 10-25 m mounds where the shelf lowered the ground round them: rm89lg, faster-builds-2 11-21)
                continue
            for k0_, k1_ in bspan.get(si_, ()):
                p_ = np.concatenate([p_[:k0_], p_[k1_ + 1:]]) if k1_ + 1 < len(p_) else p_[:k0_]
            if len(p_) == 0:
                continue
            ii = np.round(p_[:, 1] / sp).astype(int); jj = np.round(p_[:, 0] / sp).astype(int)
            for di in (-1, 0, 1):
                for dj in (-1, 0, 1):
                    a_, b_ = np.clip(ii + di, 0, H.shape[0] - 1), np.clip(jj + dj, 0, H.shape[1] - 1)
                    rlock[a_, b_] = True
        for ln_ in rlines:
            if ln_.get('unlock') is not None:
                rlock[ln_['unlock']] = False     # (--port-mouths: the port's own cells under its mouth, off its props and roads)
        H_pre_rivers = H.copy()
        Wl, river_stats = rivers.carve(rlines, H, sp, sea_w, origin=(cx0, cy0), lock=rlock)
        if a.river_slope_reaches:
            water_slopes_banks(rlines, H, sp, cx0, cy0, rlock, rivers, bridge_list, sea=sea_w)
        if a.river_recarve:
            # (R-133: the 2D bake's carve -> simulate -> re-carve lowerings, after the carve and the bank rule, never on rlock)
            import water_bake
            water_bake.apply_recarve(H, sp, a.river_recarve, lock=rlock)
        if a.port_mouths:
            import port_mouths
            port_mouths.verify(rlines, H, H_pre_rivers, Wl, sp, sea_w)   # (each mouth joins at a ship's depth, or is undone)
        if river_stats.get('nav_deep') is not None:
            # --river-nav-cut's report (the coordinator): each ridge pass's built bed, what the lock held (settlement / road), and
            # the walls the deep cuts leave (slope and height where the cut went past MAX_CUT).
            nd_ = river_stats['nav_deep']
            gy_, gx_ = np.gradient(H, sp)
            slope_ = np.degrees(np.arctan(np.hypot(gx_, gy_)))
            cut_ = (H_pre_rivers - H)[nd_]
            print(f'river nav cut: {int(nd_.sum())} vertices cut past {rivers.MAX_CUT:g} m (cut p50 {np.percentile(cut_, 50) if cut_.size else 0:.1f}, '
                  f'max {cut_.max() if cut_.size else 0:.1f} m); slope there p50 {np.percentile(slope_[nd_], 50) if cut_.size else 0:.0f}, '
                  f'p90 {np.percentile(slope_[nd_], 90) if cut_.size else 0:.0f} deg')
            sl_ = locals().get('lock')
            sl_ = sl_ if sl_ is not None else np.zeros(H.shape, bool)
            held_ = river_stats.get('nav_held')
            if rivers.LOCAL_BUDGET:
                lp_ = rivers.LOCAL_PASSED
                print(f'rivers: local budget {rivers.LOCAL_BUDGET} -- {len(lp_)} navigable points opened past the global budget'
                      + (f', lowering up to {max(p_[4] for p_ in lp_):.1f} m, lines {sorted({p_[0] for p_ in lp_})}' if lp_ else ''))
            for r_ in rivers.RIDGES:
                i_, j_ = int(round((r_['y'] - cy0) / sp)), int(round((r_['x'] - cx0) / sp))
                k_ = int(60.0 / sp)
                w_ = H[max(0, i_ - k_):i_ + k_ + 1, max(0, j_ - k_):j_ + k_ + 1]
                k2_ = int(150.0 / sp)
                hw_ = held_[max(0, i_ - k2_):i_ + k2_ + 1, max(0, j_ - k2_):j_ + k2_ + 1] if held_ is not None else None
                sw_ = sl_[max(0, i_ - k2_):i_ + k2_ + 1, max(0, j_ - k2_):j_ + k2_ + 1]
                rw_ = rlock[max(0, i_ - k2_):i_ + k2_ + 1, max(0, j_ - k2_):j_ + k2_ + 1]
                nh_s = int((hw_ & sw_).sum()) if hw_ is not None else 0
                nh_r = int((hw_ & rw_ & ~sw_).sum()) if hw_ is not None else 0
                nh_c = int((hw_ & ~rw_).sum()) if hw_ is not None else 0
                near_t = min(towns or [], key=lambda t_: (t_.world[0] - r_['x']) ** 2 + (t_.world[1] - r_['y']) ** 2, default=None)
                lo_ = float(w_.min()) if w_.size else float('nan')
                print(f'  ridge line {r_["line"]} ({r_["x"]:.0f},{r_["y"]:.0f}) cut {r_["cut"]:.1f} m: built bed {lo_:.1f} m '
                      f'({"open" if lo_ < sea_w - 2 else "CLOSED"}); held within 150 m: {nh_s} settlement, {nh_r} road vertices, {nh_c} by the '
                      f'settlements\' slope cone' + (f' (nearest settlement {near_t.id}, {float(np.hypot(near_t.world[0] - r_["x"], near_t.world[1] - r_["y"])):.0f} m)'
                                                      if near_t is not None else ''))
        if river_stats.get('shelf_extra') is not None:
            # --river-shelf-past-band (the coordinator's condition): what the wider shelf lowers, and what the lock held, within
            # 70 m of a navigable channel -- settlements' own ground, roads, bridges (fields and other countryside sites are
            # placed after the carve, on the final heights).
            ex_, held_ = river_stats['shelf_extra'], river_stats['shelf_held']
            near_ = river_stats['nav'].copy()
            for _ in range(max(1, int(70.0 / (sp * 0.8)))):
                n2_ = near_.copy()
                n2_[1:] |= near_[:-1]; n2_[:-1] |= near_[1:]; n2_[:, 1:] |= near_[:, :-1]; n2_[:, :-1] |= near_[:, 1:]
                near_ = n2_
            slock_ = locals().get('lock')
            slock_ = slock_ if slock_ is not None else np.zeros(H.shape, bool)
            road_ = rlock & ~slock_
            brm_ = np.zeros(H.shape, bool)
            for b_ in (locals().get('bridge_list') or []):
                pa_, pb_ = b_.get('a'), b_.get('b')
                if pa_ is None or pb_ is None:
                    continue
                for t_ in np.linspace(0.0, 1.0, max(2, int(float(np.hypot(*(np.asarray(pb_) - np.asarray(pa_)))) / (sp / 2)) + 1)):
                    px_, py_ = (np.asarray(pa_, np.float64) * (1 - t_) + np.asarray(pb_, np.float64) * t_)
                    i_, j_ = int(round(py_ / sp)), int(round(px_ / sp))   # (road and bridge points: the builder's local frame, as rlock)
                    r_ = int(40.0 / sp) + 1
                    brm_[max(0, i_ - r_):i_ + r_ + 1, max(0, j_ - r_):j_ + r_ + 1] = True
            print(f'river shelf past the band: {int(ex_.sum())} vertices lowered by the shelf, {int((ex_ & near_).sum())} within 70 m of a '
                  f'navigable channel; of those {int((ex_ & near_ & brm_).sum())} within 40 m of a bridge span; held by the lock within 70 m: '
                  f'{int((held_ & near_ & slock_).sum())} settlement, {int((held_ & near_ & road_).sum())} road vertices (never lowered); '
                  f'lowered settlement / road vertices {int((ex_ & slock_).sum())} / {int((ex_ & road_).sum())} (want 0 / 0)')
        if a.bridge_channels and locals().get('bridge_list'):
            # Under each deck the planned channel at the carve's bed, and a bridge over none dropped (build 62: 7 of 12 dry decks
            # stood over ground 6-20 m above their plan, the carved bed 25-72 m off; 3 over no planned water).
            _, off_ = bridges_mod.channel_cut(H, sp, bridge_list, Wl, river_stats['nav'], sea_w, lock=locals().get('lock'), upland=river_stats.get('upland'))
            if off_:
                bridge_list = [b_ for b_ in bridge_list if all(b_ is not o_ for o_ in off_)]
        if a.ship_lanes_plan:
            # The plan's navigable water for ship_lanes.py --plan (s5_ship_lanes_v2_design.md): per line its navigable points
            # (scene coordinates, downstream order as the plan keeps them), the channel's half width and the downstream flow;
            # the bridges' spans (the builder's local frame + origin) and decks. The lanes are measured on the built heights.
            import json
            sl_lines = []
            for li_, ln in enumerate(rlines):
                if 'W' not in ln or not np.any(ln['nav']):
                    continue
                fl_ = rivers.line_flow(ln)
                pts_ = []
                for k_, ((x_, y_), wb_, W_, nav_) in enumerate(zip(ln['pts'], ln['w'], ln['W'], ln['nav'])):
                    wide_, _, _ = rivers.point_water(ln, k_, sea_w) if np.isfinite(W_) or nav_ else (False, 0.0, 0.0)
                    half_ = rivers.channel_width(wb_, wide_, ln['wbt'][k_] if 'wbt' in ln else None) / 2
                    pts_.append([round(float(x_), 1), round(float(y_), 1), round(float(half_), 1), bool(nav_),
                                 round(float(fl_[k_][0]), 3), round(float(fl_[k_][1]), 3)])
                sl_lines.append(dict(line=li_, pts=pts_))
            sl_br = [dict(a=[float(b_['a'][0]) + cx0, float(b_['a'][1]) + cy0], b=[float(b_['b'][0]) + cx0, float(b_['b'][1]) + cy0],
                          deck=float(b_.get('deck', float('nan'))), nav=bool(b_.get('nav')), kind=b_.get('kind'))
                     for b_ in (locals().get('bridge_list') or []) if b_.get('a') is not None and b_.get('b') is not None]
            slp_ = os.path.join(M, f'ship_lanes_plan_{a.scene_name}.json')
            with open(slp_, 'w', encoding='utf-8', newline='\n') as fh:
                json.dump(dict(sea=float(sea_w), sp=float(sp), lines=sl_lines, bridges=sl_br), fh)
            print(f'ship lanes plan: {len(sl_lines)} lines with navigable points '
                  f'({sum(sum(1 for p_ in l_["pts"] if p_[3]) for l_ in sl_lines)} of them), {len(sl_br)} bridges -> {slp_}')
        elif os.path.exists(os.path.join(M, f'ship_lanes_plan_{a.scene_name}.json')):
            os.remove(os.path.join(M, f'ship_lanes_plan_{a.scene_name}.json'))   # (an older build's: the wrapper would read it)
        fine_rivers = dict(H_pre=H_pre_rivers, lines=rlines, sea=sea_w, carved=H < H_pre_rivers - 1e-4, bridge_spans=bspan,
                           bridges=bridge_list, floor=river_stats.get('floor'))
        del H_pre_rivers
        np.save(os.path.join(HERE, '.cache', f'Wl_{a.scene_name}.npy'), Wl.astype(np.float32))   # offline water-fill tests
        if 'water_deep' not in locals():
            water_deep = np.zeros(H.shape, bool)
        with np.errstate(invalid='ignore'):
            water_deep |= np.isfinite(Wl) & (H < Wl - 0.8)
        river_planes = rivers.planes(Wl, H, sp, origin=(cx0, cy0))

        def g_post(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
        bridge_pieces = [pc for br in bridge_list for pc in bridges_mod.pieces(br, bdims, br['deck'], g_post)]
        bridge_decks = [(br['a'], br['b'], br['deck']) for br in bridge_list]
        bridge_deck_kinds = [br.get('kind') for br in bridge_list]   # (--bridge-deck-faces: each deck's piece width)
        # The lower banks' approaches up to the decks (the deck is the higher bank's road height: 22 of 25 bridges
        # ended 4-8 m in the air on their lower bank, playtest 2026-10-24).
        bridges_mod.ramps(H, sp, bridge_list, road_segments or [], lock=locals().get('lock'),
                          keep=(np.isfinite(Wl) | river_stats['nav']) if a.bridge_channels else None)
        if bridge_pieces:
            print(f'bridges: {len(bridge_pieces)} pieces; first: ' + ', '.join(
                f'({(br["a"][0] + br["b"][0]) / 2:.0f},{(br["a"][1] + br["b"][1]) / 2:.0f}) {br["kind"]} {br["span"]:.0f} m' for br in bridge_list[:6]))
        # Every bridge, for the looks and checks (S1, build 64: the long bridges' sites; the scene's pieces carry no bridge or water).
        with open(os.path.join(M, f'native_bridges_{a.scene_name}.tsv'), 'w', encoding='utf-8', newline='\n') as fh_:
            fh_.write('# id\tcx\tcy\tax\tay\tbx\tby\tspan\tkind\tnav\ttier\tculture\tdeck\n')
            for k_, br in enumerate(sorted(bridge_list, key=lambda q: -q['span'])):
                deck_ = f'{br["deck"]:.2f}' if br.get('deck') is not None else ''
                fh_.write(f'{k_}\t{(br["a"][0] + br["b"][0]) / 2:.1f}\t{(br["a"][1] + br["b"][1]) / 2:.1f}\t{br["a"][0]:.1f}\t{br["a"][1]:.1f}\t'
                          f'{br["b"][0]:.1f}\t{br["b"][1]:.1f}\t{br["span"]:.1f}\t{br["kind"]}\t{int(bool(br.get("nav")))}\t{br.get("tier", "")}\t'
                          f'{br.get("culture", "")}\t{deck_}\n')
        print(f'bridges: {len(bridge_list)} listed in native_bridges_{a.scene_name}.tsv (by span; nav = over navigable water)')
        import bridge_places
        ok_pl, line_pl = bridge_places.check(bridge_list, (cx0, cy0))
        print(line_pl)
        if a.bridge_one_per_place and not ok_pl:
            raise SystemExit('--bridge-one-per-place: ' + line_pl)
        print(f'rivers: {len(river_planes)} local water planes on the upper reaches')

        def river_water(x, y):
            j, i = int(round(x / sp)), int(round(y / sp))
            return float(Wl[i, j]) if 0 <= i < Wl.shape[0] and 0 <= j < Wl.shape[1] else float('nan')
        river_water_kind = 'planned'
    roadside_xml = ''
    if a.roadside and road_segments:
        # Roadside dressing (ROADS_DESIGN R5, first set): junction landmarks, pass towers, village wells, baked static.
        import road_props, bake_entities as be_
        sea_rs = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
        gyr, gxr = np.gradient(H, sp)

        def g_rs(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)

        def idx(x, y):
            return min(max(int(round(y / sp)), 0), H.shape[0] - 1), min(max(int(round(x / sp)), 0), H.shape[1] - 1)

        def slope_ok(x, y):
            i, j = idx(x, y)
            return math.hypot(gxr[i, j], gyr[i, j]) < 0.27      # ~15 degrees

        def wet(x, y):
            i, j = idx(x, y)
            return H[i, j] < sea_rs + 0.3 or (river_water is not None and river_water(x, y) == river_water(x, y) and H[i, j] < river_water(x, y) + 0.3)
        known_ = be_.known_prefabs(M, a.naval)
        props = road_props.place(road_segments, towns, g_rs, slope_ok, wet, cx0, cy0, known=known_)
        ferry_asset = a.wilderness and os.path.exists(os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets', 'cwe_ferry_landing.json'))
        fl = [] if ferry_asset else road_props.ferry_landings(rs.get('ferry_landings', []), sea_rs, g_rs, known=known_)
        print(f'roadside: {len(fl)} ferry landing props ({len(rs.get("ferry_landings", []))} landings); first: ' +
              ', '.join(f'({x:.0f},{y:.0f}) {math.degrees(h):.0f} deg' for x, y, h in rs.get('ferry_landings', [])[:4]))
        props += fl
        roadside_xml = road_props.xml(props) if props else ''
        del gyr, gxr
    water_xml = ''
    falls_xml = ''                # (--water-falls: its props, baked as the roadside's are)
    if a.water_fill and (a.settlement_water or a.rivers):
        # Water that fills its bed (water_fill.py, playtest 3): settlement water and river reaches as bodies on the
        # final terrain, each flooding its own corridor up to its rim, covered by planes whose edges never show.
        import water_fill
        road_mask = np.zeros(H.shape, bool)
        for si_, ln in enumerate(road_lines):
            p_ = np.asarray(ln, dtype=np.float64)
            if a.water_under_bridges:
                for k0_, k1_ in (locals().get('bspan') or {}).get(si_, ()):
                    p_ = np.concatenate([p_[:k0_], p_[k1_ + 1:]]) if k1_ + 1 < len(p_) else p_[:k0_]
            if len(p_) < 2:
                continue
            ii = np.round(p_[:, 1] / sp).astype(int); jj = np.round(p_[:, 0] / sp).astype(int)
            for di in (-1, 0, 1):
                for dj in (-1, 0, 1):
                    road_mask[np.clip(ii + di, 0, H.shape[0] - 1), np.clip(jj + dj, 0, H.shape[1] - 1)] = True
        bodies = (water_fill.settlement_bodies(towns, H, sp, cx0, cy0, road_mask) if a.settlement_water and towns else []) +                  (water_fill.river_bodies(water_slopes_unsloped(a, Wl, rlines, sp, cx0, cy0, sea=locals().get('sea_w')), sp, road_mask) if a.rivers and locals().get('Wl') is not None else [])
        water_fill.MAX_DROP = a.water_fill_drop
        water_fill.BANK_SOFT[0] = a.water_fill_banks
        water_fill.COVER_MAX[0] = a.water_cover_max
        water_fill.MONOTONE[0] = a.water_monotone
        water_fill.MONOTONE_FLOOR[0] = a.water_monotone_floor
        water_fill.PASSES = a.water_fill_passes
        water_fill.RIVER_SILL[0] = a.water_river_sill
        water_fill.SLOPED[0] = a.water_sloped
        water_fill.SKIRT[0] = bool(a.water_plane_skirt)
        water_fill.EXTRA_OTHERS[0] = water_slopes_others(a, locals().get('Wl'), locals().get('rlines'), sp, cx0, cy0)
        if a.water_fill_river_levee:
            for b_ in bodies:
                if b_.name.startswith('reach_'):
                    b_.levee = a.water_fill_river_levee
        if a.water_fill_dump:
            import pickle
            with open(a.water_fill_dump, 'wb') as fh:
                pickle.dump(dict(H=H, sp=sp, bodies=bodies, Wl=Wl if a.rivers else None, road_mask=road_mask, cx0=cx0, cy0=cy0), fh, protocol=4)
            if a.water_fill_stop:
                print('water fill: input dumped, stopping')
                sys.exit(0)
        water_level = np.full(H.shape, -np.inf, np.float32)   # the fill's water per vertex (the bake drops dry boats)
        wnames = []                                           # each plane's body (flood_table.py)
        if a.water_final_redo:
            import copy
            fill_start = copy.deepcopy(bodies)                # (the fill changes its bodies; the redo starts from these)
        wplanes, water_deep, kept_bodies = water_fill.fill(H, sp, bodies, level_out=water_level, names_out=wnames)
        water_slopes_provisional(a, locals().get('Wl'), locals().get('rlines'), sp, cx0, cy0, H, water_level, water_deep)
        settled_w = {b_.name: b_.W for b_ in bodies if b_.name in kept_bodies}   # (--water-redo-settled)
        lock_w, bspan_w, rstats_w = locals().get('lock'), locals().get('bspan'), locals().get('river_stats')
        wtsv = os.path.join(M, f'water_planes_{a.scene_name}.tsv')

        def finish_water(wplanes, wnames):
            """The fill's planes as the world gets them: none over the sea, roads out of deep water, river flow, then
            streamed (water_planes_<scene>.tsv) or baked (water_xml). -> (planes, flow, xml)."""
            if 'water' in meta:
                # No plane over the sea (a second water layer at a ship's deck height, user's naval run on build 31).
                wplanes, n_sea = water_fill.drop_over_sea(wplanes, H, sp, float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3, names=wnames, whole_body=a.water_sea_whole_body)
                print(f'water fill: {n_sea} planes over the sea left out (above it where the ground under them is below it)')
                if a.water_drop_under_sea:
                    # (the scene's sea level is this expression, 26.9 on the War Sails map: sea_w; drop_over_sea's own rise is on top)
                    sea_l = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
                    keep_ = [k_ for k_, pl_ in enumerate(wplanes) if pl_[4] >= sea_l - 0.05]
                    n_under = len(wplanes) - len(keep_)
                    wplanes = [wplanes[k_] for k_ in keep_]
                    if wnames:
                        wnames[:] = [wnames[k_] for k_ in keep_]
                    print(f'water fill: {n_under} planes under the sea left out (the global sea stands over their ground)')
            if a.water_falls:
                # (WORLD_FINISH_LIST 11) the steps over STEP_OK between the finished planes: a tilted sheet across each, its props
                water_fill.FALLS[0] = True
                water_fill.falls(wplanes, H, sp, wnames)
                water_fill.write_falls_props(os.path.join(M, f'water_falls_props_{a.scene_name}.tsv'))
            if a.road_water_cap > 0 and road_segments:
                # After the planes are final: what a rider sees is the plane against the ground under the road.
                water_fill.road_water(H, sp, wplanes, road_lines, [s_['tier'] for s_ in road_segments], a.road_water_cap, lock=lock_w, skip=bspan_w)
            # River flow (LOOKS_AT_60 row 15): each plane over an upper channel gets the river's direction, speed and foam
            # (rivers.plane_flow); --no-river-flow leaves the planes as before.
            wflow = None
            if a.river_flow and rstats_w and rstats_w.get('flow') is not None and wplanes:
                import rivers
                wflow = rivers.plane_flow(wplanes, rstats_w['flow'], sp, origin=(cx0, cy0))
                fl_ = [f for f in wflow if f is not None]
                print(f'river flow: {len(fl_)} of {len(wplanes)} water planes flow' + (
                    f' (speed p50 {np.percentile([f[1] for f in fl_], 50):.2f} m/s, p90 {np.percentile([f[1] for f in fl_], 90):.2f}; '
                    f'{sum(1 for f in fl_ if f[2] > 0.3)} with foam)' if fl_ else ''))
            water_xml = water_fill.xml(wplanes, wflow, wnames) if wplanes else ''
            if a.water_stream and wplanes:
                # Out of the scene (2026-10-19 frame profile: 40k planes under one root, ticked and slot-copied every frame).
                water_fill.write_tsv(wplanes, wtsv, wflow, wnames)
                water_xml = ''
                print(f'water fill: {len(wplanes)} planes streamed from {wtsv}')
            elif os.path.exists(wtsv):
                os.remove(wtsv)   # baked planes: no runtime copies
            return wplanes, wflow, water_xml

        wplanes, wflow, water_xml = finish_water(wplanes, wnames)
        falls_xml = water_fill.falls_xml(sp) if a.water_falls else ''
        slp = os.path.join(M, f'ship_levels_{a.scene_name}.bin')

        def ship_levels(level):
            """--river-upland: the levels ships float on, from the fill's water on the upland channels (rivers.write_ship_levels)."""
            if rstats_w and rstats_w.get('upland') is not None:
                import rivers
                rivers.write_ship_levels(slp, level, rstats_w['upland'], sp)
            elif os.path.exists(slp):
                os.remove(slp)   # no upland water: no table
        ship_levels(water_level)
        river_planes = []
        town_water = {t.id for t in towns or [] if getattr(t, 'water_plane', None) is not None}   # (the redo sets them again)
        for t in towns or []:
            if getattr(t, 'water_plane', None) is not None:
                # The settlement's own planes are replaced; a body kept keeps its boats (bake_entities' stranded rule).
                t.water_plane = dict(planes=[], z=0.0, wet=0.0, dropped=0) if t.id in kept_bodies else None
        del road_mask
    # The countryside reads the water the fill made (water_level: the bodies' levels per vertex, the planes the player
    # sees), not the rivers' planned level: the fill leaves out bodies whose rim lies under their level.
    def cs_water(x, y):
        if locals_wl is None:
            return river_water(x, y) if river_water is not None else float('nan')
        i = min(max(int(round(y / sp)), 0), H.shape[0] - 1); j = min(max(int(round(x / sp)), 0), H.shape[1] - 1)
        v = float(locals_wl[i, j])
        return v if np.isfinite(v) else float('nan')
    locals_wl = locals().get('water_level')
    cs_plan = None
    cs_scope = a.countryside or a.countryside_pilot
    if cs_scope and road_segments is not None and towns:
        # The Kingdom Come 2 countryside (countryside.py, PLAN_LOOKS_FIDELITY_KCD2 section 4), after the water fill: work sites from each
        # village's production with footpaths (painted as tracks), fords (pebble beds painted, stepping stones baked),
        # forest floor, river banks, signposts and milestones (runtime assets), fences, viewpoints, scenery at the
        # wilderness sites. Planned here on the final heights; baked with the settlements below.
        import countryside
        import native_ground as ng_
        import wilderness as wild_
        import wild_build as wb_
        import bake_entities as be_
        sea_cp = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
        wsites_p = recorded_input(M, f'wilderness_sites_{a.scene_name}.tsv', a.stop_after_plan)   # (as the build read it: R-132 M5)
        countryside.STAMP = ng_.parse_stamp(a.stamp_pilot or ['town_V1:3000'], towns)   # (settlement-local, as its feet)
        countryside.STAMP_ALL[0] = bool(a.stamp_all and a.stamp_all_no_forests)
        countryside.ROAD_SITES[0] = a.countryside_road_sites
        countryside.QUARRIES[0] = a.countryside_quarries
        paths_cs, cs_plan = countryside.plan(
            towns, 'all' if cs_scope == 'all' else [x.strip() for x in cs_scope.split(',') if x.strip()], H, sp, sea_cp,
            tree_cov=ng_.RegionMaps.load(M, modules, a.naval, scale=float(meta.get('scale', 50))).tree_cov, rivers=locals().get('rlines') or (), segments=road_segments,
            nodes=rs.get('nodes'), camp=wild_.campaign_data(modules), bridge_decks=bridge_decks,
            wild_sites=wb_._read_sites(wsites_p) if os.path.exists(wsites_p) else (), water=cs_water, known=be_.known_prefabs(M, a.naval),
            cx0=cx0, cy0=cy0)
        road_segments = road_segments + paths_cs
        if a.rock_pilot:
            # The scanned-rock pilot (rock_pilot.py, NATIVE_GROUND_DESIGN 9): its own entities, the ground palette untouched.
            import rock_pilot
            rk_plan = rock_pilot.plan(cs_plan, rock_pilot.read_rows(a.rock_pilot), H, sp, sea_cp)
    if locals().get('lg_run') and road_segments is not None:
        road_segments = road_segments + lgb_.minor_segments(lg_run, sp)   # R-122: tracks and footpaths, as the countryside paths
    if locals().get('cities'):
        # The cities' districts on the final heights and water (city_build.layout), the roads through them as streets.
        import city_build
        city_build.layout(cities, H, sp, cx0, cy0, float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)),
                          water_level=locals().get('water_level'), road_segments=road_segments or ())
        T.lap('cities laid out')
    if locals().get('wnames'):
        # River floods for G2's weather (flood_table.py): each reach's planes (rows of water_planes_<scene>.tsv, the
        # same order), flood level and flood planes, and the fords and road stretches the flood covers.
        import flood_table
        flood_table.write(M, a.scene_name, wplanes, wnames, H, sp, road_segments or [], bridge_decks,
                          flood_table.owned_mask(towns, H.shape, sp, cx0, cy0), cx0, cy0)
    road_decals_xml = ''
    if a.road_decals and road_segments:
        # Road surface decals (R3b redo): native road_part decals, static, on the T1/T2 approaches to towns and castles.
        import road_decals

        def g_rd(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
        dl = road_decals.pieces(road_segments, towns, g_rd, cx0, cy0)
        road_decals_xml = road_decals.xml(dl) if dl else ''
    if a.road_ruts and road_segments:
        # road phase 2: the ruts as a table the game lays as deferred mesh decals near the player (RoadRuts.cs); the decal
        # components above draw nothing in a built world (no decal atlas holds their material)
        import road_decals
        road_decals.write_ruts(os.path.join(M, f'road_ruts_{a.scene_name}.tsv'), road_decals.rut_rows(road_segments))
    wild_xml, wild_obstacles, wplan = '', [], None
    if cs_plan and (cx0 != 0 or cy0 != 0) and not (a.wilderness or a.custom_assets):
        print('countryside: runtime assets (signposts, milestones) left out of this windowed world (wild_build works in scene coordinates)')
    if a.land_growth_places and locals().get('lg_run'):
        # R-122: the run's own inns, alehouses, mills and crosses are this window's wilderness sites (land_growth_places.py)
        a.wilderness = True
    if a.wilderness or a.custom_assets or (cs_plan and cx0 == 0 and cy0 == 0):
        # Buildings (wild_build.py): wilderness inns and towers, native where the game has a piece, our runtime assets
        # where it has none, plus explicit placements; each an obstacle with a navmesh ring.
        import wild_build
        wild_build.WILD_RING[0] = bool(a.wild_ring_level)
        wild_build.FACE_ROAD[0] = bool(a.land_growth_own_buildings)     # R-134: no two of ours at one yaw by default (vc13 gate)
        if a.wild_ring_level:
            print(f'wild ring level: {", ".join(wild_build.RING_KINDS)} sites stand where their props find level ground '
                  f'({wild_build.RING_RELIEF:g} m within {wild_build.RING_R:g} m)', flush=True)

        def g_wb(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
        wb_water = river_water
        if a.mills_on_water and locals().get('water_level') is not None:
            # Watermills by the water the fill kept, not the planned channels (4 of 7 stood by dry beds on build 57).
            wl_ = locals().get('water_level')

            def wb_water(x, y):
                j, i = int(round(x / sp)), int(round(y / sp))
                v = float(wl_[i, j]) if 0 <= i < wl_.shape[0] and 0 <= j < wl_.shape[1] else -math.inf
                return v if math.isfinite(v) else float('nan')
        wild_keep_ = None
        # (the builder reads its last build's sites and writes them again below: read them as the build that a plan follows read them)
        ws_in_ = recorded_input(M, f'wilderness_sites_{a.scene_name}.tsv', a.stop_after_plan)
        if (cx0 or cy0) and locals().get('lg_run'):
            wild_keep_ = lgb_.site_reasons(wild_build._read_sites(ws_in_), lg_run, cx0, cy0) if os.path.exists(ws_in_) else {}
        run_sites_ = __import__('land_growth_places').sites(lg_run['dir'], cx0, cy0) if a.land_growth_places and locals().get('lg_run') else None
        own_sites_ = []
        if a.land_growth_own_buildings and run_sites_ is not None:
            # R-134: our own buildings by cause, after the run's own places (which keep their ground where two would meet)
            import land_growth_own as lgo_
            if a.watch_site:
                import watch_sight as wsi_
                g_ws_ = wsi_.Ground(H, sp)
                lgo_.SIGHT[0] = (lambda p_, ha_, q_, hb_: math.hypot(q_[0] - p_[0], q_[1] - p_[1]) <= wsi_.SEE
                                 and wsi_.sees(g_ws_, p_, ha_, q_, hb_))
            own_sites_ = lgo_.sites(lg_run['dir'], cx0, cy0, ground=g_wb, size=(min(H.shape) - 1) * sp, bridges=locals().get('bridge_list') or (),
                                    roads=wild_window_(a, H, sp, meta, road_segments)['roads'], run_sites=run_sites_,
                                    discs=[(t_.world[0] - cx0, t_.world[1] - cy0, t_.radius) for t_ in towns or []],
                                    sea=wild_window_(a, H, sp, meta, road_segments).get('sea'))
            run_sites_ = run_sites_ + [s_ for s_ in own_sites_ if not s_.get('drop')]
        wplan = wild_build.plan(ws_in_ if a.wilderness else None,
                                os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets'), towns or [], cx0, cy0, a.custom_assets, nq=a.navmesh_quad,
                                placement_path=os.path.join(HERE, '..', 'assets', 'models', 'placement.tsv'),
                                ferries=rs.get('ferry_landings', []) if road_segments else [], water=wb_water, ground=g_wb,
                                window=dict(wild_window_(a, H, sp, meta, road_segments), keep=None if a.land_growth_places else wild_keep_,
                                            run_sites=run_sites_)
                                if cx0 or cy0 else None)
        if own_sites_:
            lgo_.write_causes(os.path.join(M, f'own_buildings_{a.scene_name}.tsv'), own_sites_, wplan.get('moved') or {}, cx0, cy0, wplan.get('why'))
            st_ = [s_ for s_ in own_sites_ if s_['id'] in (wplan.get('moved') or {})]
            print(f'own buildings: {len(st_)} of {len(own_sites_)} sites stand (' + ', '.join(
                f'{k_} {sum(1 for s_ in st_ if s_["id"].split("_")[1] == k_)}/{sum(1 for s_ in own_sites_ if s_["id"].split("_")[1] == k_)}'
                for k_ in ('church', 'chapel', 'clamp', 'tower', 'toll', 'abbey', 'bath', 'beacon', 'motte', 'watch', 'press'))
                + f'); own_buildings_{a.scene_name}.tsv has each with its cause')
            # The relay 11-30: an abbey's footpath to its nearest road (S5's hook: a land-growth footpath, in road_segments and
            # native_land_paths), and a plan that fails on a tower over 80 m from a road or an abbey with no path joined to one.
            stood_ = {s_['id']: tuple((wplan.get('moved') or {})[s_['id']][:2]) for s_ in st_}
            cw_ = wild_window_(a, H, sp, meta, road_segments)['roads']
            ab_paths_ = lgo_.abbey_paths(stood_, cw_, g_wb, H=H, sp=sp)
            ab_segs_, ab_rows_ = lgo_.path_rows(ab_paths_, sp)
            if ab_segs_ and road_segments is not None:
                road_segments = list(road_segments) + ab_segs_
            if ab_rows_:
                lp_ = os.path.join(M, f'native_land_paths_{a.scene_name}.tsv')
                new_ = not os.path.exists(lp_)
                with open(lp_, 'a', encoding='utf-8', newline='') as fh_:
                    if new_:
                        fh_.write('# id rank from to polyline (scene metres; from / to: the settlement or hamlet the end is at, or empty) (land_growth_work.py)\n')
                    fh_.write(''.join(r_ + '\n' for r_ in ab_rows_))
            print(f'own buildings: {len(ab_segs_)} abbey footpaths to the road '
                  f'({sum(float(np.hypot(*np.diff(np.asarray(s_["pts"]), axis=0).T).sum()) for s_ in ab_segs_):.0f} m)')
            own_gate_ = lgo_.gate_faults(stood_, cw_, {s_['own']: s_['pts'] for s_ in ab_segs_}) + \
                lgo_.paint_faults(ab_segs_, road_segments)
            if own_gate_:
                raise SystemExit('own buildings gate: ' + '; '.join(own_gate_))
        if cs_plan:
            # The countryside's runtime assets (signposts at junctions, milestones on the highways) ride the same table.
            wplan['custom'] += countryside.custom_rows(cs_plan)
        if a.road_kit_place:
            # R-154 step 3 (--road-kit-place): the region road kits along the road graph (road_kit_place.py, road_kits.tsv): our own
            # pieces ride the custom assets table here, the native and composed ones go to the countryside cells at the bake
            import road_kit_place as rkp_
            import road_kits as rks_
            rk_graph_ = os.path.join(M, f'native_road_graph_{a.scene_name}.tsv')
            if not os.path.exists(rk_graph_):
                raise SystemExit(f'--road-kit-place needs {rk_graph_} (roads.py writes it before the countryside step)')
            ny_k_, nx_k_ = H.shape

            def rk_ground_(x, y):   # map metres -> the coarse ground, bilinear (the filter only; the bake seats on the fine)
                j = min(max((x - cx0) / sp, 0.0), nx_k_ - 1.001)
                i = min(max((y - cy0) / sp, 0.0), ny_k_ - 1.001)
                j0, i0 = int(j), int(i)
                fj, fi = j - j0, i - i0
                return float((H[i0, j0] * (1 - fj) + H[i0, j0 + 1] * fj) * (1 - fi) + (H[i0 + 1, j0] * (1 - fj) + H[i0 + 1, j0 + 1] * fj) * fi)
            meta_k_ = locals().get('meta') or {}
            # (fb2 12-02, p17c's build: 'sea' is not bound yet on the full build's path -- UnboundLocalError. The sea level as the
            # scene's write sets it, from meta, as native_seat's ns_sea; road_kit_hook_test holds every name read here)
            # (main's sea is this less 0.3 (:1377), so the old 'sea + 0.3' was exactly this: fb2 12-02)
            rk_sea_ = (float(meta_k_.get('water', 0.2)) * float(meta_k_.get('vscale', 8)) - float(meta_k_.get('base', 0))
                       if 'water' in meta_k_ else -1e9)
            rk_place_, rk_counts_ = rkp_.place(rks_.load(), rkp_.read_graph(rk_graph_),
                                               rkp_.Ctx([(t_.world[0], t_.world[1], t_.radius) for t_ in towns], rk_ground_, rk_sea_))
            wplan['custom'] += rkp_.custom_rows(rk_place_)
            # Imperial paving: the towns whose gate the graph's Imperial ways reach get their last PAVE_REACH m paved (painter 4f)
            import native_ground as ng_pv
            rk_edges_ = rkp_.read_graph(rk_graph_)
            ng_pv.PAVE_GATES[:] = rkp_.imperial_gates([(t_.gate_world[0], t_.gate_world[1]) for t_ in towns if t_.kind == 'town'], rk_edges_)
            # The worn milestones (road_kits.tsv 'cwe_milestone_empire_worn', 1 in 4 milestones): a runtime row carries no pitch, so
            # of the composed variants only 'sunk' goes in -- countryside's own milestone, half its plinth under the ground
            wplan['custom'], n_sunk_ = rkp_.sink_milestones(wplan['custom'])
            if cs_plan and cs_plan.get('fences') and road_segments:
                # stiles and field gates: where a land-growth way runs into one of countryside's fence lines, a gap, and the
                # culture's stile (a footpath) or open field gate (a track or lane)
                cs_plan['fences'], rk_gates_, rk_gc_ = rkp_.fence_gaps(cs_plan['fences'], road_segments, rks_.load(), cx0, cy0)
                rk_place_ = rk_place_ + rk_gates_
                print('road kits: fence gaps ' + ', '.join(f'{k} {v}' for k, v in sorted(rk_gc_.items())), flush=True)
            print(f'road kits: {len(ng_pv.PAVE_GATES)} Imperial town gates paved to {ng_pv.PAVE_REACH:g} m; {n_sunk_} milestones sunk (1 in '
                  f'{rkp_.SUNK_EVERY})', flush=True)
            print(f'road kits: {len(rk_place_)} pieces placed ({len(rkp_.custom_rows(rk_place_))} of ours as runtime rows): '
                  + ', '.join(f'{k} {v}' for k, v in sorted(rk_counts_.items(), key=lambda kv: -kv[1])), flush=True)
        if a.wayside_carpentry:
            # R-127 asset 8: the carpentry kit's cross and fingerpost in place of the October markers (wild_build.carpentry)
            before_ = [r[0] for r in wplan['custom']]
            wplan['custom'] = wild_build.carpentry(wplan['custom'], os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets'))
            print(f"wayside carpentry: {sum(1 for b_, r_ in zip(before_, wplan['custom']) if b_ != r_[0])} of {len(before_)} runtime assets are the kit's "
                  f"({sum(1 for r_ in wplan['custom'] if r_[0] == 'cwe_wayside_cross_plain')} plain crosses)")
        # D068 (relay 11-25): every kind of wild building with sites to stand (inns, alehouses, towers, mills ...) got at least
        # one built; an empty kind stops the build here, before the land growth and the painter (batch 2's inn rooms need the inns)
        import land_growth_build as lgb_wg_
        kk_ = wplan.get('kinds') or {}
        empty_wg_ = lgb_wg_.gate([(f'wild_build: {k_} sites ({n_} to stand)', True, (kk_.get('built') or {}).get(k_, 0))
                                  for k_, n_ in sorted((kk_.get('asked') or {}).items())])
        if empty_wg_:
            raise SystemExit('wild build gate: asked for and built nothing: ' + '; '.join(empty_wg_) + ' (stopping before the land growth)')
        wild_build.write_custom(M, a.scene_name, wplan['custom'], cx0, cy0)
        wild_xml = wild_build.xml(wplan['native'], g_wb) if wplan['native'] else ''
        if cx0 or cy0:
            # a window: cut with the farm pieces (nav_obstacles), and the game's sites file in the frame it reads
            if a.wilderness:
                wild_build.write_window_sites(os.path.join(M, f'wilderness_sites_{a.scene_name}.tsv'), wplan['sites'], cx0, cy0, g_wb, wplan['moved'])
                print(f"wilderness: this window's {len(wplan['sites'])} sites written in scene metres")
        else:
            wild_obstacles = wplan['obstacles']
    lg_pieces = None
    if a.land_growth_pieces and locals().get('lg_run'):
        # R-122: the run's farmsteads and hamlets as native pieces (land_growth_build.pieces); their obstacles go to the
        # navmesh cut (nav_obstacles), their yards to the painter, their xml to the bake (on the final ground)
        import bake_entities as be_lg_
        if not (towns and a.bake_settlements):
            raise SystemExit('--land-growth-pieces: the pieces bake with the settlements (--bake-settlements), or their navmesh cut would '
                             'stand without them')

        def g_lg(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
        lgb_.DESERTED[0] = bool(a.land_growth_deserted)
        lgb_.DESERTED_BARE[0] = bool(a.land_growth_deserted_bare)
        lgb_.RUIN_WALLS[0] = bool(a.land_growth_ruin_walls)
        lgb_.FARM_YARD[0] = bool(a.land_growth_farm_yard)
        lgb_.KIT_EDGE[0] = bool(a.land_growth_kit_edge)
        lgb_.FARM_VARIETY[0] = bool(a.land_growth_farm_variety)
        lgb_.OPEN_HOUSES[0] = bool(a.farm_open_houses)
        import pb_pieces as pbp_
        pbp_.ON[0] = pbp_.parse_roles(a.land_growth_pb_pieces) if a.land_growth_farm_variety else frozenset()
        if pbp_.ON[0]:
            print(f'land growth PB pieces: roles {",".join(sorted(pbp_.ON[0]))} ({len(pbp_.PIECES)} cwe_pb_* prefabs from our module)')
        known_lg_ = be_lg_.known_prefabs(M, a.naval) | (set(pbp_.PIECES) if pbp_.ON[0] else set())
        lgb_.YARD_AGREE[0] = float(a.yard_ground_agree or 0.0)
        # D056 step 3: each piece its prefab's own entity, not a prefab reference
        lgb_.INLINE[0] = lgb_.prefab_defs(os.path.dirname(os.path.abspath(M)), a.naval) if a.land_growth_pieces_inline else None
        ways_lg_ = list(road_segments or []) + list(locals().get('lg_graph_ways_') or [])   # (the graph's joined lanes too)
        props_lg_ = []
        if locals().get('cs_plan'):
            # the countryside's props where its xml will put them (countryside.xml collect=: every placement, a crop strip as its
            # stubble decals), as discs the pieces keep off (land_growth_build.PROP_GAP)
            import countryside as cs_lg_
            col_ = []
            cs_lg_.xml(cs_plan, g_lg, sp, H, -1e9, collect=col_)
            props_lg_ = [(x_, y_, 3.5 if str(n_).startswith(('tree_', 'flora_tree')) else 1.5 * max(1.0, float(sc_)))
                         for n_, x_, y_, _yw, sc_, _t in col_]
            print(f'land growth pieces: {len(props_lg_)} countryside props kept clear of')
        lg_pieces = lgb_.pieces(lg_run, cx0, cy0, sp, g_lg, ways_lg_, towns or [], a.navmesh_quad, water=river_water, props=props_lg_,
                                avoid=[p[2] for p in wplan['polys']] if wplan else (),
                                sea=(float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))) if 'water' in meta else None,
                                known=known_lg_)
        if a.land_growth_vine_plots > 0:
            # vineyard bays on the vine rows nearest the ways, out of the garths the painter will lay (the same garths() call, its sites
            # a superset of what settle() keeps)
            if not a.land_growth_vines:
                raise SystemExit('--land-growth-vine-plots: the bays stand on the painted vine rows (--land-growth-vines)')
            if a.land_growth_vine_tinted:
                # D063 (assets 11-25): the tinted bays cwe_vineyard_a1..b3 (CalradiaWorldEngine/Prefabs/cwe_vines.xml) in place of native's
                miss_ = lgb_.vine_tint_missing(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
                if miss_:
                    raise SystemExit(f'--land-growth-vine-tinted: CalradiaWorldEngine/Prefabs defines no {", ".join(miss_)} (merge claude/r-127-vines)')
                lgb_.VINE_TINT[0] = 'cwe_'
                print('land growth vine plots: tinted bays cwe_vineyard_a1..b3 (vineyard_end native)')
            if a.land_growth_vine_plot_r is not None:
                # D063 (assets 11-25: "read as a garden patch"): fewer, bigger plots under the same instance budget
                lgb_.VINE_PLOT_R = float(a.land_growth_vine_plot_r)
                print(f'land growth vine plots: plot reach {lgb_.VINE_PLOT_R:g} m')
            wild_vp_ = [(id_, (x_, y_)) for id_, _, (x_, y_, _r) in (wplan['polys'] if wplan else ())]
            ga_vp_ = lgb_.garths(lg_run['dir'], lg_pieces['sites'], wild_vp_, road_segments, cx0, cy0) if a.land_growth_garths else None
            vrings_ = None
            if a.land_growth_vine_work:
                # the vine gangs' rings as the furlong rows will lay them (land_growth_work.rows, no navmesh yet: the fit only), so
                # each plot stands inside its gang's ring and rows() takes that ring first
                if not (a.land_growth_work and a.land_growth_work_kinds):
                    raise SystemExit('--land-growth-vine-work: the gangs\' rings are the vine furlong rows (--land-growth-work, --land-growth-work-kinds)')
                cfg_vw_ = dict(dir=lg_run['dir'], cx0=cx0, cy0=cy0, sp=sp, pieces=list(lg_pieces['yards']), vines=True)
                if ga_vp_:
                    cfg_vw_.update(ga_vp_)
                sea_vw_ = (float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) + 0.3) if 'water' in meta else None
                rows_vw_, _ = lgw_.rows(cfg_vw_, lg_seeds_, H, sea_vw_, None, g_lg, towns or [], road_segments, river_water, a.navmesh_quad,
                                        log=lambda *_: None, kinds=('vine',))
                vrings_ = [(r_[1], r_[2], r_[6]) for r_ in rows_vw_ if r_[7] == 'vine']
                print(f'land growth vine work: {len(vrings_)} vine gangs\' rings for the plots')
            lgb_.vine_plots(lg_pieces, lg_run, cx0, cy0, sp, g_lg, ways_lg_, towns or [], a.navmesh_quad, garths=ga_vp_, rings=vrings_,
                            water=river_water, sea=(float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)))
                            if 'water' in meta else None, known=be_lg_.known_prefabs(M, a.naval),
                            avoid=[p[2] for p in wplan['polys']] if wplan else (), budget=a.land_growth_vine_plots)
            # D068 gate (assets 11-25): plots asked for and none laid, whatever the cause, stops the build here, before any
            # painting (rm89vc7 shipped with no vines and nothing said so)
            n_vb_ = len(lgb_.vine_beds(lg_pieces, cx0, cy0))
            if n_vb_ == 0:
                raise SystemExit(f'--land-growth-vine-plots {a.land_growth_vine_plots}: no vine bay was placed (see the "land growth vine '
                                 f'plots" line above); stopping before the painter')
        elif a.land_growth_vine_tinted:
            # (after the whole block: 3978fb79 put this elif in its middle, and every build with --land-growth-vine-plots
            # placed no plot at all -- rm89vc7)
            raise SystemExit('--land-growth-vine-tinted: the bays of --land-growth-vine-plots N')
    T.lap('rivers, water and buildings')
    if a.land_growth_dump:
        # R-122: the heights after the carve, the water and the buildings, for land_growth.py --heights (paths planned on
        # pre-carve heights dipped into channels the carve made: rm89lg, faster-builds-2 11-21)
        np.savez(a.land_growth_dump, H=H.astype(np.float32), cx0=cx0, cy0=cy0, sp=sp)
        print(f'land growth: post-carve heights -> {a.land_growth_dump}')
    # The terrain at every town's and castle's siege paths and ladder feet pinned to its scene's own ground (siege_ground.py:
    # Epicrotea's ram stuck at a 0.7 m step at the bridge end, its ladders floated). The fine heights lay the scene's own
    # ground in over it.
    if towns and a.bake_settlements and not a.no_siege_ground:
        import siege_ground
        siege_ground.apply(H, sp, cx0, cy0, towns, scene_obj_dirs)
    if towns and 'water' in meta:
        # Below-sea pits round the settlements, joined to no sea: the scene-wide sea showed in them as a pond (town_V1's
        # native ground, lowered 254.7 m, left one 220 m from its gate, build 46). Raised to just above the sea, per
        # settlement window (fine_heights.lift_pits; the fine heights get the same at their spacing).
        import fine_heights
        sea_p = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
        lifted_p = {}
        for t in towns:
            if fine_heights.own_water_below(t, sea_p):
                continue
            r_ = max(getattr(t, 'outer', t.radius), t.radius) + fine_heights.pit_ring(t) + 2 * sp
            i0_ = max(0, int((t.world[1] - cy0 - r_) / sp)); i1_ = min(H.shape[0], int((t.world[1] - cy0 + r_) / sp) + 2)
            j0_ = max(0, int((t.world[0] - cx0 - r_) / sp)); j1_ = min(H.shape[1], int((t.world[0] - cx0 + r_) / sp) + 2)
            if i1_ - i0_ < 3 or j1_ - j0_ < 3:
                continue
            win_ = H[i0_:i1_, j0_:j1_]
            if not (win_ < sea_p).any():
                continue
            wd_ = locals().get('water_deep')
            own_ = fine_heights.pit_area(t, wx[i0_:i1_, j0_:j1_], wy[i0_:i1_, j0_:j1_])
            n_ = fine_heights.lift_pits(win_, sea_p, keep=wd_[i0_:i1_, j0_:j1_] if wd_ is not None else None, own=own_, cell_m2=sp * sp)
            if n_:
                lifted_p[t.id] = n_
        if lifted_p:
            print(f'settlement ground: below-sea pits lifted to sea + {fine_heights.PIT_LIFT} m round {len(lifted_p)} settlements, '
                  f'{sum(lifted_p.values())} vertices: ' + ', '.join(f'{k} {v}' for k, v in sorted(lifted_p.items(), key=lambda kv: -kv[1])[:15]))
    if locals().get('wplanes'):
        # The water's edges on the heights terrain.bin takes (S1's water shots, build 60: straight edges over dry ground and
        # sheets above it where the ground moved after the fill). --water-final-redo fills again on these heights.
        import water_fill
        import time
        t_rep = time.time()
        print(water_fill.open_report(water_fill.open_edges(wplanes, H, sp, wnames), 'on the final heights'))
        print(f'water edges on the final heights: {water_fill.stair_edges(wplanes, H, sp):.2f} km of grid stair-steps (an edge a cell short of its bank; --water-plane-skirt {"on" if water_fill.SKIRT[0] else "off"})')

        def bridges_wet(tag):
            # Each bridge's middle third: water over the drawn ground there or not (build 60: town_N4's stone bridge over a
            # dry gully, its reach's channel never carved past it into town_N4_port's own ground).
            dry_ = []
            under_sea_ = 0
            sea_level_w = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
            for br in bridge_list_w:
                pts_ = [br['a'] + (br['b'] - br['a']) * s for s in np.linspace(1 / 3, 2 / 3, 5)]
                ii_ = [min(max(int(round(p[1] / sp)), 0), H.shape[0] - 1) for p in pts_]
                jj_ = [min(max(int(round(p[0] / sp)), 0), H.shape[1] - 1) for p in pts_]
                if not any(water_level[i, j] > H[i, j] for i, j in zip(ii_, jj_)):
                    m_ = (br['a'] + br['b']) / 2
                    dry_.append(f'({m_[0] + cx0:.0f},{m_[1] + cy0:.0f}) {br["kind"]}')
                    if any(H[i, j] < sea_level_w for i, j in zip(ii_, jj_)):
                        under_sea_ += 1
            n_ = len(bridge_list_w)
            print(f'bridges {tag}: {n_ - len(dry_)} of {n_} with water under their middle; dry: ' + (', '.join(dry_[:12]) if dry_ else 'none')
                  + (f'; of the dry, {under_sea_} over ground under the sea (its water stands there)' if dry_ else ''))
        bridge_list_w = locals().get('bridge_list') or []
        if bridge_list_w:
            bridges_wet('on the final heights')
        print(f'water edges and bridges reported in {time.time() - t_rep:.1f} s')
        if a.water_final_redo and locals().get('fill_start') is not None:
            lv_ = np.full(H.shape, -np.inf, np.float32)
            wn_ = []
            redo_ = copy.deepcopy(fill_start)
            if a.water_redo_settled:
                # Each body the first fill kept starts at its settled level: its rims are now the first fill's carved and eased
                # banks and its neighbours' (bank easing lowered them after that fill's passes), and from the planned level the
                # drop limit left out 221 more bodies on build 62.
                for b_ in redo_:
                    if b_.name in settled_w:
                        b_.W0 = b_.W = settled_w[b_.name]
                print(f'water fill: the redo starts {sum(1 for b_ in redo_ if b_.name in settled_w)} bodies at the levels the first fill settled')
            wp_, water_deep, kept_bodies = water_fill.fill(H, sp, redo_, level_out=lv_, names_out=wn_)
            water_slopes_provisional(a, locals().get('Wl'), locals().get('rlines'), sp, cx0, cy0, H, lv_, water_deep)
            wplanes, wflow, water_xml = finish_water(wp_, wn_)
            falls_xml = water_fill.falls_xml(sp) if a.water_falls else ''   # (the redo's falls)
            wnames[:] = wn_
            water_level[...] = lv_
            ship_levels(water_level)
            for t in towns or []:
                if t.id in town_water:   # its own planes replaced as before, by the redo's kept bodies (the boats' stranded rule reads it)
                    t.water_plane = dict(planes=[], z=0.0, wet=0.0, dropped=0) if t.id in kept_bodies else None
            print(water_fill.open_report(water_fill.open_edges(wplanes, H, sp, wnames), 'after the redo on the final heights'))
            print(f'water edges after the redo: {water_fill.stair_edges(wplanes, H, sp):.2f} km of grid stair-steps (--water-plane-skirt {"on" if water_fill.SKIRT[0] else "off"})')
            if bridge_list_w:
                bridges_wet('after the redo')
            if wnames:
                import flood_table
                flood_table.write(M, a.scene_name, wplanes, wnames, H, sp, road_segments or [], bridge_decks,
                                  flood_table.owned_mask(towns, H.shape, sp, cx0, cy0), cx0, cy0)
    if a.river_slope_reaches and a.rivers and locals().get('rlines') is not None:
        falls_xml = water_slopes_end(a, M, H, sp, cx0, cy0, rlines, locals().get('water_level'), locals().get('water_deep'), falls_xml, sea=locals().get('sea_w'))
    if a.water_shore_raise and locals().get('wplanes') is not None:
        # (R-121: the ground meets the water -- after the last fill, its redo and the ribbons, before the coarse heights become terrain)
        import water_shore
        rp_ = os.path.join(M, f'water_ribbons_{a.scene_name}.tsv')
        rib_ = []
        if a.river_slope_reaches and os.path.exists(rp_):
            import water_slopes as ws_
            rib_ = [dict(s_) for s_ in ws_.read(rp_)]
        size_ = (H.shape[0] - 1) * sp
        water_shore.shore_raise(H, sp, sea_w, [tuple(p_) for p_ in wplanes], rib_, size_, lock=locals().get('rlock'))
    if a.flora_clear_water and locals().get('water_level') is not None:
        # The trees' water test (tile_flora's water_at) takes the fill's own level per vertex too: lakes, pools, harbours and the
        # redo's bodies, which the planned upper reaches (Wl) don't carry.
        wl_fill_, wl_riv_ = water_level, locals().get('Wl')

        def river_water(x, y):
            j, i = int(round(x / sp)), int(round(y / sp))
            if not (0 <= i < wl_fill_.shape[0] and 0 <= j < wl_fill_.shape[1]):
                return float('nan')
            f_ = float(wl_fill_[i, j])
            r_ = float(wl_riv_[i, j]) if wl_riv_ is not None else float('nan')
            v_ = max(f_ if np.isfinite(f_) else -np.inf, r_ if r_ == r_ else -np.inf)
            return v_ if np.isfinite(v_) else float('nan')
        river_water_kind = 'fill'
    if a.hybrid and locals().get('cs_plan') is not None:
        # The hybrid outskirts' ground (hybrid_build.layout), after the last water fill and before the coarse heights become
        # terrain nodes: village ponds dipped into the coarse heights and marked in the water level (the painter and the flora
        # leave them bare), their footpaths worn by the painter; the fine heights carve their bowls (PondWays below).
        import hybrid_build
        hy_paths_ = hybrid_build.layout(towns, H, sp, cx0, cy0, float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)),
                                        locals().get('water_level'), cs_plan, road_segments or ())
        road_segments = list(road_segments or []) + hy_paths_
    gyw, gxw = np.gradient(H, sp)
    N = np.stack([-gxw, -gyw, np.ones_like(H)], -1); N /= np.linalg.norm(N, axis=-1, keepdims=True)
    hght, nrml = [None] * (a.nodes * a.nodes), [None] * (a.nodes * a.nodes)
    for y in range(a.nodes):
        for x in range(a.nodes):
            sl = (slice(y * (VERTS - 1), y * (VERTS - 1) + VERTS), slice(x * (VERTS - 1), x * (VERTS - 1) + VERTS))
            h = H[sl]; nn = N[sl]
            q16 = np.clip(np.round((h - hmin) / (hmax - hmin) * 65535), 0, 65535).astype(np.uint16)
            r = np.clip(np.round(fit_r[0] * nn[..., 0] + fit_r[1]), 0, 255).astype(np.uint8)
            g = np.clip(np.round(fit_g[0] * nn[..., 1] + fit_g[1]), 0, 255).astype(np.uint8)
            rgba = np.stack([r, g, np.full_like(r, 63), np.zeros_like(r)], -1)
            if transposed:
                q16 = q16.T; rgba = rgba.transpose(1, 0, 2)
            hght[index(x, y)] = png_bytes(Image.fromarray(q16, mode='I;16'))
            nrml[index(x, y)] = png_bytes(Image.fromarray(rgba, mode='RGBA'))
    # Fine heights near the player (World Architecture v2 part 2): level 10 per land node, for TerrainLod's ring.
    import fine_heights
    fine_heights.EDGE_INSIDE = a.fine_edge_inside
    print(f'ground shape: fine edge inside {"on" if a.fine_edge_inside else "off"} -- {len(towns or [])} settlements with fine ground eased '
          + ('over the last' if a.fine_edge_inside else 'over') + f' {fine_heights.EDGE} m ' + ('inside' if a.fine_edge_inside else 'beyond') + ' their edge')
    relief_fn = None
    relief_tiles = ground_tiles or tiles   # the painter's tiles (the whole map): relief and splat from the same scenes (S5, build 49)
    if a.tile_relief and relief_tiles:
        # Native relief between the settlements (tile_relief.py, PLAN_LOOKS_FIDELITY_KCD2 section 4 item 1): the battle
        # tiles' high-passed 1 m heights, faded at settlements, roads and water, clamped (the near navmesh is coarse).
        import tile_relief
        tile_relief.AMP = a.tile_relief
        if a.tile_relief_flat != 0.5:
            # R-155 gap 2: the flats' share of native's relief (was half: Sargot's meadows, slope p90 8 deg against the battle
            # scenes' 19-23, read as a golf course); the clamp (AMP) stays, so the coarse navmesh's step is unchanged
            tile_relief.SLOPE_SCALE = ((3.0, float(a.tile_relief_flat)),) + tuple(tile_relief.SLOPE_SCALE[1:])
        relief_fn =tile_relief.stage(M, a.scene_name, relief_tiles, city_build.relief_view(towns) if locals().get('cities') else (towns or []), road_segments or road_lines, river_water,
                                      float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)), sp,
                                      water_grids=river_water_grids(river_water, river_water_kind, locals().get('Wl'), locals().get('wl_fill_'),
                                                                    locals().get('wl_riv_')))
    def port_road_grades(M, scene_name, towns, H, sp, cx0, cy0):
        # (A function: run inline at main()'s top level its names were main()'s -- its xs = np.interp(...) replaced the
        # scene XML string main() hands native_ground.build_ground, and build 70 stopped there, 2026-11-05.)
        # Finish item 21 (coordinator 2026-11-05): each port --port-sea-from-map put on the sea bends the land round it down
        # to its harbour; the steepest 20 m of road on that bend (outside the port's own ground, within its reach), on the
        # coarse heights terrain.bin takes. Over ~15 deg gets a look.
        rf_g = os.path.join(M, f'native_roads_{scene_name}.tsv')
        lines_g = []
        for line in (open(rf_g, encoding='utf-8') if os.path.exists(rf_g) else ()):
            pts_g = []
            for xy in line.split():
                try:
                    pts_g.append(tuple(float(v) for v in xy.split(',')))
                except ValueError:
                    pass
            if len(pts_g) > 1:
                lines_g.append(np.array(pts_g))

        # Bridge spans (native_bridges_<scene>.tsv: ax ay bx by): a road on a deck is not on the ground under it (build 70's
        # first report read 50-53 deg at Askar's and Hargard's harbour bridges, the channel floor under their decks).
        bridges_g = []
        bf_g = os.path.join(M, f'native_bridges_{scene_name}.tsv')
        for line in (open(bf_g, encoding='utf-8') if os.path.exists(bf_g) else ()):
            f_ = line.rstrip(NL).split(chr(9))
            if line.startswith('#') or len(f_) < 7:
                continue
            try:
                bridges_g.append(tuple(float(v) for v in f_[3:7]))
            except ValueError:
                pass

        def on_bridge(x, y, pad=10.0):
            for ax, ay, bx, by in bridges_g:
                dx, dy = bx - ax, by - ay
                L2 = dx * dx + dy * dy
                u = 0.0 if L2 <= 0 else min(max(((x - ax) * dx + (y - ay) * dy) / L2, 0.0), 1.0)
                if math.hypot(x - (ax + u * dx), y - (ay + u * dy)) <= pad:
                    return True
            return False

        def h_g(x, y):
            j = min(max((x - cx0) / sp, 0.0), H.shape[1] - 1.001); i = min(max((y - cy0) / sp, 0.0), H.shape[0] - 1.001)
            j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
            return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
        for t in towns:
            if not (t.kind == 'port' and getattr(t, 'sea_from_map', False) and getattr(t, 'coastal', False)):
                continue
            r_in, r_out = float(getattr(t, 'outer', t.radius)), float(getattr(t, 'outer', t.radius)) + float(getattr(t, 'reach', 0.0))
            worst, at, metres = 0.0, None, 0.0
            for pts_g in lines_g:
                # resampled every 4 m; the grade over each 20 m (5 steps) with both ends inside the bend ring
                seg = np.diff(pts_g, axis=0); L = np.hypot(seg[:, 0], seg[:, 1])
                if L.sum() < 20.0:
                    continue
                cum = np.r_[0.0, np.cumsum(L)]
                ss = np.arange(0.0, cum[-1], 4.0)
                xs = np.interp(ss, cum, pts_g[:, 0]); ys = np.interp(ss, cum, pts_g[:, 1])
                dd = np.hypot(xs - t.world[0], ys - t.world[1])
                inside = (dd > r_in) & (dd <= r_out)
                if bridges_g and inside.any():
                    inside &= ~np.array([on_bridge(x_, y_) for x_, y_ in zip(xs, ys)])
                if not inside.any():
                    continue
                metres += float(inside.sum()) * 4.0
                zs = np.array([h_g(x_, y_) for x_, y_ in zip(xs, ys)])
                for k_ in range(len(ss) - 5):
                    if inside[k_] and inside[k_ + 5]:
                        g_ = math.degrees(math.atan(abs(zs[k_ + 5] - zs[k_]) / 20.0))
                        if g_ > worst:
                            worst, at = g_, (xs[k_], ys[k_])
            print(f'port road grade: {t.id} (coast from the map): {metres:.0f} m of road on its bend ({r_in:.0f}-{r_out:.0f} m out, bridge decks left out), '
                  f'steepest 20 m {worst:.1f} deg' + (f' at ({at[0]:.0f},{at[1]:.0f})' if at else '') + (' -- OVER 15 deg, look' if worst > 15.0 else ''))
    if a.port_sea_from_map and towns:
        port_road_grades(M, a.scene_name, towns, H, sp, cx0, cy0)
    if a.stop_after_water:
        stop_note(T, M, a.scene_name, H, sp)
        return
    # Rivers and roads again at the fine spacing (fine_ways.py): the carve's own channel surface where the coarse carve
    # cut, the roads' grade-limited profiles eased in within their corridors.
    import fine_ways
    fine_ways.ROAD_BED[0] = 1 if a.road_bed else 0
    if a.road_bed:
        print('fine ways: road beds sunk under their verges (--road-bed): ' +
              ', '.join(f'T{t} {d:g} m, crown {c:g}, shoulder {s:g}' for t, (d, c, s) in sorted(fine_ways.BED.items())))
    fr = locals().get('fine_rivers') or {}
    ways = None if a.no_fine_ways else fine_ways.Ways(fr.get('H_pre', H), H, sp, fr.get('lines', ()), fr.get('sea', 0.0),
                                                      fr.get('carved'), road_segments or (), fr.get('bridge_spans'), fr.get('bridges'), fr.get('floor'))
    if a.hybrid:
        import hybrid_build
        ponds_ = [t.hybrid['pond'] for t in towns or [] if getattr(t, 'hybrid', None) and t.hybrid.get('pond')]
        if ponds_:
            ways = hybrid_build.PondWays(ways, ponds_, H, sp)
    fine_heights.write(M, a.scene_name, H, sp, a.nodes, VERTS, hmin, hmax, towns, cx0, cy0,
                       float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)),
                       relief=relief_fn, ways=ways,
                       extra={tuple(int(v) for v in s_.split(':')[0].split(',')): int(s_.split(':')[1])
                              for s_ in a.fine_extra.split(';') if s_.strip()})
    del ways, fr
    fine_rivers = None
    if a.water_sea_fine > 0 and 'water' in meta and locals().get('wplanes'):
        # --water-sea-fine S (the coordinator's finish item 21): drop_over_sea again on the ground the game draws. It ran on the
        # coarse grid before the fine heights (fine_ways' channel cut, the relief) lowered the ground, so 69 kept 11 planes 2.6-6.6 m
        # over sea-level ground (perched_planes.py; Sagora, Draugmyr, Troverag, Hamoshawat). Each flat plane with its water more than
        # 0.3 m over the sea and more than S of the fine ground at its fill vertices under the sea is left out (the tilted sheets and
        # falls are separate). On the fill's planes in memory, before the scene is assembled: build 70 ran it on
        # water_planes_<scene>.tsv, which without --water-stream only the wrapper's stream step writes, at the end -- the step found
        # no file and printed nothing. Then the baked xml (or, with --water-stream, the tsv) is made again from what is kept.
        fg_ = fine_heights.FineGrid(M, a.scene_name)
        sea_f = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
        keep_k, gone_ = [], []
        for k_, (pcx, pcy, psx, psy, pz) in enumerate(wplanes):
            if pz > sea_f + 0.3:
                j0_, j1_ = int((pcx - psx / 2) / sp), int((pcx + psx / 2) / sp) + 1
                i0_, i1_ = int((pcy - psy / 2) / sp), int((pcy + psy / 2) / sp) + 1
                hs_ = [fg_.height(jx * sp + cx0, iy * sp + cy0) for iy in range(i0_, i1_ + 1) for jx in range(j0_, j1_ + 1)]
                hs_ = [h_ for h_ in hs_ if h_ is not None]
                if hs_ and sum(1 for h_ in hs_ if h_ < sea_f) / len(hs_) > a.water_sea_fine:
                    gone_.append((pcx, pcy, pz))
                    continue
            keep_k.append(k_)
        if gone_:
            wflow_ = locals().get('wflow')
            wplanes = [wplanes[k_] for k_ in keep_k]
            if wflow_ is not None:
                wflow = [wflow_[k_] for k_ in keep_k]
            if locals().get('wnames'):
                wnames[:] = [wnames[k_] for k_ in keep_k if k_ < len(wnames)]
            wflow_ = locals().get('wflow')
            if a.water_stream:
                water_fill.write_tsv(wplanes, os.path.join(M, f'water_planes_{a.scene_name}.tsv'), wflow_, locals().get('wnames'))
                water_xml = ''
            else:
                water_xml = water_fill.xml(wplanes, wflow_, locals().get('wnames')) if wplanes else ''
        print(f'water fill: --water-sea-fine {a.water_sea_fine:g}: {len(gone_)} planes over the sea on the fine ground left out'
              + (': ' + ', '.join(f'({x_:.0f},{y_:.0f}) z {z_:.2f}' for x_, y_, z_ in gone_[:12]) if gone_ else ''))
    if a.water_shore_cut and locals().get('wplanes'):
        wplanes, wflow, water_xml = water_shore_cut(a, M, wplanes, locals().get('wflow'), locals().get('wnames'), H, sp,
                                                    float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3,
                                                    locals().get("water_xml"), towns, road_segments, locals().get("bridge_decks"), cx0, cy0)
    ns_c = 0
    if (a.native_seat or a.native_seat_spur or a.native_seat_back) and towns:
        # --native-seat (S5_SEATING_PLAN.md): every low floating native building brought its ground on the final fine heights;
        # the fine nodes rewritten in place, the coarse heights raised to match and the terrain nodes encoded again.
        import native_seat
        # the neighbour guard: no building's change moves the ground under another settlement piece (vc12 plan gate, 11-29)
        ns_guard = native_seat.guard_pieces(towns, scene_obj_dirs)
        meta_ = locals().get('meta') or {}
        ns_sea = float(meta_.get('water', 0.2)) * float(meta_.get('vscale', 8)) - float(meta_.get('base', 0)) if meta_ else None
        print(f'native seat: the neighbour guard holds {len(ns_guard.K)} settlement pieces; sea {ns_sea}', flush=True)
        ns_rows, ns_c, ns_nodes = (native_seat.seat(M, a.scene_name, towns, scene_obj_dirs, H, sp, cx0, cy0, lift_max=a.native_seat_lift_max,
                                                    guard=ns_guard)
                                   if a.native_seat else ([], 0, set()))
        if a.native_seat_spur:
            sp_rows, sp_c, sp_nodes = native_seat.spur(M, a.scene_name, towns, scene_obj_dirs, H, sp, cx0, cy0, guard=ns_guard, sea=ns_sea)
            ns_rows, ns_c, ns_nodes = ns_rows + sp_rows, ns_c + sp_c, ns_nodes | sp_nodes
            print('native seat spur: ' + (', '.join(f'{r_[0]} {r_[1]} {r_[6]} ({r_[5]:+.1f} m, {r_[7]:+.1f} m, steepest {r_[8]} deg)'
                                                    for r_ in sp_rows) or 'no outlying building to bring ground to'), flush=True)
        if a.native_seat_back:
            bk_rows, bk_c, bk_nodes = native_seat.back(M, a.scene_name, towns, scene_obj_dirs, H, sp, cx0, cy0, guard=ns_guard, sea=ns_sea,
                                                       sea_ok=frozenset(s_.strip() for s_ in a.native_seat_back_sea_ids.split(',') if s_.strip()))
            ns_rows, ns_c, ns_nodes = ns_rows + bk_rows, ns_c + bk_c, ns_nodes | bk_nodes
            bb_ = {}
            for r_ in bk_rows:
                bb_[r_[6]] = bb_.get(r_[6], 0) + 1
            print(f'native seat back: {bb_.get("backed", 0)} pieces backed by their own ground (raise only, at most {native_seat.BACK_GRADE:g} deg), '
                  f'{bb_.get("back_blocked", 0)} left (a neighbour), {bb_.get("back_too_far", 0)} over {native_seat.BACK_LIFT_MAX:g} m, '
                  f'{bb_.get("back_steep", 0)} too steep, {bb_.get("back_sea", 0)} over the sea, {bb_.get("back_held", 0)} held by an earlier '
                  f'backing; {bk_c} coarse vertices raised: '
                  + ', '.join(f'{r_[0]} {r_[1]} +{r_[7]:.1f} m' for r_ in bk_rows if r_[6] == 'backed')[:3000], flush=True)
        native_seat.write_census(M, a.scene_name, ns_rows)
        by_ = {}
        for r_ in ns_rows:
            by_[r_[6]] = by_.get(r_[6], 0) + 1
        print(f'native seat: {by_.get("seated", 0)} buildings seated (lift up to {a.native_seat_lift_max:g} m), {by_.get("seated_steep", 0)} on '
              f'the steep rise, {by_.get("blocked", 0)} seats and {by_.get("spur_blocked", 0)} spurs left (a neighbour), {by_.get("spur_too_far", 0)} too far and {by_.get("spur_steep", 0)} too steep to spur, {by_.get("as_authored", 0)} as authored, {by_.get("fake_left", 0)} '
              f'fake houses left, {by_.get("TALL", 0)} tall ones '
              f'listed, {by_.get("held", 0)} held by a structure under them; {sum(r_[8] for r_ in ns_rows)} rock-step samples; '
              f'{len(ns_nodes)} fine nodes and {ns_c} coarse vertices raised; census native_seat_{a.scene_name}.tsv', flush=True)
    if a.sea_hollow_floor > 0 and a.sea_hollow_ids.strip() and towns:
        # --sea-hollow-floor (vc14 known issue 4, S5 12-01): a listed settlement's closed hollow under the sea floored M under it (raise
        # only, on the final fine heights after the native seat; the coarse vertices over it too, encoded below with the seat's)
        import native_seat
        import sea_hollow
        meta_ = locals().get('meta') or {}
        sh_sea = float(meta_.get('water', 0.2)) * float(meta_.get('vscale', 8)) - float(meta_.get('base', 0))
        sh_guard = locals().get('ns_guard') or native_seat.guard_pieces(towns, scene_obj_dirs)
        sh_rows, sh_c, sh_nodes = sea_hollow.fill(M, a.scene_name, towns, H, sp, cx0, cy0, sh_sea, float(a.sea_hollow_floor),
                                                  frozenset(s_.strip() for s_ in a.sea_hollow_ids.split(',') if s_.strip()),
                                                  guard=sh_guard)
        sea_hollow.write_census(M, a.scene_name, sh_rows)
        ns_c += sh_c
        print(f'sea hollow: {sum(1 for r_ in sh_rows if r_[8] == "filled")} closed hollows floored {a.sea_hollow_floor:g} m under the sea '
              f'({sh_sea:.2f}), {sum(1 for r_ in sh_rows if r_[8] != "filled")} left; {len(sh_nodes)} fine nodes and {sh_c} coarse '
              f'vertices raised; census sea_hollow_{a.scene_name}.tsv', flush=True)
    if a.own_yards and locals().get('wplan') and wplan.get('polys') and (cx0 or cy0):
        # R-134 --own-yards: a levelled yard under each of our own buildings (own_yards.py), after the native seat on the same
        # final fine heights; the asset rows written again with the dz that puts each base on its yard
        # (S5, 11-29: this stays AFTER the whole native seat block, --native-seat-spur included: the spur rewrites fine nodes
        # and coarse vertices round outlying native buildings, and a yard must read the ground it leaves; the terrain nodes
        # are encoded once below for both, ns_c counting every coarse vertex either changed)
        import native_seat as ns_oy_
        import own_yards
        fine_oy_ = ns_oy_.Fine(M, a.scene_name)
        ra_oy_ = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'RuntimeAssets')
        polys_oy_ = list(wplan['polys'])
        if a.own_yards_feet:
            loose_oy_ = own_yards.loose_polys(wplan['custom'], polys_oy_, cx0, cy0, ra_oy_, own_yards.ours_building_rx().search)
            polys_oy_ += loose_oy_
            print(f'own yards feet (D144): a {own_yards.FOOT_CELLS} quad wall-foot strip; {len(loose_oy_)} of our buildings outside '
                  f'every site yard given their own ({", ".join(p_[0] for p_ in loose_oy_[:6])})', flush=True)
        oy_rows_, oy_yards_, oy_c_, _oy_n = own_yards.level(fine_oy_, polys_oy_, H, sp, cx0, cy0, water_level=locals().get('water_level'),
                                                           sea=wild_window_(a, H, sp, meta, road_segments).get('sea'),
                                                           roads=wild_window_(a, H, sp, meta, road_segments)['roads'],
                                                           bases=own_yards.base_frames(wplan['custom'], ra_oy_),
                                                           feet=own_yards.FOOT_CELLS if a.own_yards_feet else 0.0)
        fine_oy_.close()
        own_yards.write_census(M, a.scene_name, oy_rows_)
        wplan['custom'], n_oy_ = own_yards.seat_rows(wplan['custom'], oy_yards_, H, sp, cx0, cy0, ra_oy_)
        import wild_build as wb_oy_
        wb_oy_.write_custom(M, a.scene_name, wplan['custom'], cx0, cy0)
        print(f'own yards: {n_oy_} asset rows given the dz that seats them on their yard; census own_yards_{a.scene_name}.tsv', flush=True)
        ns_c += oy_c_
    if ns_c:
        gyw, gxw = np.gradient(H, sp)
        N = np.stack([-gxw, -gyw, np.ones_like(H)], -1); N /= np.linalg.norm(N, axis=-1, keepdims=True)
        for y in range(a.nodes):
            for x in range(a.nodes):
                sl = (slice(y * (VERTS - 1), y * (VERTS - 1) + VERTS), slice(x * (VERTS - 1), x * (VERTS - 1) + VERTS))
                h = H[sl]; nn = N[sl]
                q16 = np.clip(np.round((h - hmin) / (hmax - hmin) * 65535), 0, 65535).astype(np.uint16)
                r = np.clip(np.round(fit_r[0] * nn[..., 0] + fit_r[1]), 0, 255).astype(np.uint8)
                g = np.clip(np.round(fit_g[0] * nn[..., 1] + fit_g[1]), 0, 255).astype(np.uint8)
                rgba = np.stack([r, g, np.full_like(r, 63), np.zeros_like(r)], -1)
                if transposed:
                    q16 = q16.T; rgba = rgba.transpose(1, 0, 2)
                hght[index(x, y)] = png_bytes(Image.fromarray(q16, mode='I;16'))
                nrml[index(x, y)] = png_bytes(Image.fromarray(rgba, mode='RGBA'))
    T.lap('terrain nodes and fine heights')
    if locals().get('g_ledger') is not None:
        g_ledger.write(M, a.scene_name, H, sp, cx0, cy0)
    if a.stop_after_plan:
        # (12-02) a plan-only run keeps the watch chain where the scene's settlements table is already there (an earlier build)
        watch_sight_step(a, M, H, sp, cx0, cy0, plan_only=True)
        plan_stop(a, T, M, xs, towns, tiles, scene_obj_dirs, H, sp, cx0, cy0, meta, locals().get('water_level'), river_water,
                  water_groups=((locals().get('river_planes') or ()), locals().get('water_xml') or '', locals().get('falls_xml') or ''),
                  lg_run=locals().get('lg_run'), lg_pieces=locals().get('lg_pieces'), g_lg=locals().get('g_lg'),
                  road_segments=locals().get('road_segments'), wplan=locals().get('wplan'), other_ways=locals().get('lg_graph_ways_') or ())
        return
    # Finer normal maps (--normal-level-nodes): a node's normals from its fine heights at that level, so its shading has the
    # fine ground's detail even where the coarse grid is drawn (the ring commits heights only; build 49, Sargot's 3x3).
    normal_level = parse_node_levels(a.normal_level_nodes)
    for (x, y), lv_n in sorted(normal_level.items()):
        fd_ = os.path.join(M, f'terrain_fine_{a.scene_name}' + ('' if lv_n == fine_heights.LEVEL else f'_L{lv_n}'))
        fp_ = os.path.join(fd_, f'{x}_{y}.u16')
        vn_ = 2 ** lv_n + 1
        # (below the fine heights' own level, every k-th of their samples: a 1628 m node at level 9 has a 3256 m node's detail at 10)
        fine_k = 2 ** (fine_heights.LEVEL - lv_n) if lv_n < fine_heights.LEVEL else 1
        if fine_k > 1:
            fp_ = os.path.join(M, f'terrain_fine_{a.scene_name}', f'{x}_{y}.u16')
        vf_ = (vn_ - 1) * fine_k + 1
        if not os.path.exists(fp_) or os.path.getsize(fp_) != vf_ * vf_ * 2:
            print(f'normal maps: node {x},{y} has no level-{lv_n} fine heights ({fp_}): left at level {int(round(math.log2(VERTS - 1)))}')
            del normal_level[(x, y)]
            continue
        F = np.fromfile(fp_, dtype='<u2').reshape(vf_, vf_).T[::fine_k, ::fine_k].astype(np.float64) / 65535 * (hmax - hmin) + hmin   # [y, x]
        gyf, gxf = np.gradient(F, node_size / (vn_ - 1))
        nf = np.stack([-gxf, -gyf, np.ones_like(F)], -1); nf /= np.linalg.norm(nf, axis=-1, keepdims=True)
        r = np.clip(np.round(fit_r[0] * nf[..., 0] + fit_r[1]), 0, 255).astype(np.uint8)
        g = np.clip(np.round(fit_g[0] * nf[..., 1] + fit_g[1]), 0, 255).astype(np.uint8)
        rgba = np.stack([r, g, np.full_like(r, 63), np.zeros_like(r)], -1)
        if transposed:
            rgba = rgba.transpose(1, 0, 2)
        nrml[index(x, y)] = png_bytes(Image.fromarray(rgba, mode='RGBA'))
        del F, gyf, gxf, nf
    if normal_level:
        print(f'normal maps: {len(normal_level)} nodes at level(s) {sorted(set(normal_level.values()))} from their fine heights')
    import ground_plates
    if a.ground_plates:
        # The settlements' own ground as decal plates over the fine terrain (ground_plates.py, the Phase 2 spike).
        gp_ids = set(a.ground_plates.split(','))
        # Hideouts too (PLAN_LOOKS_FIDELITY_KCD2 Phase 2: the 99 hideout scenes' own ground), at the villages' 8 texels a
        # metre (~5 MB a hideout). Set here, not in ground_plates.py: the stage's cache key holds that file's code, so an
        # edit there rebakes every settlement's plates (~10.5 GB); this way only the hideouts are new.
        if a.plates_hideouts and a.plates_hideouts_px > 0:
            ground_plates.KIND_PX.setdefault('hideout', a.plates_hideouts_px)
        import ground_plates_pool   # (bake_all with the settlements on worker processes; the same cache entries)
        ground_plates_pool.bake_all([t for t in towns if a.ground_plates == 'all' or t.id in gp_ids], M, a.scene_name, scene_obj_dirs,
                               # (War Sails' own packages too: the Nord towns' ground textures are there, build 43 left 31 without)
                               [os.path.join(modules, 'Native', 'EmAssetPackages')] +
                               ([os.path.join(modules, 'NavalDLC', 'AssetPackages')] if a.naval and os.path.isdir(os.path.join(modules, 'NavalDLC', 'AssetPackages')) else []),
                               fine=fine_heights.FineGrid(M, a.scene_name),
                               px_per_m=a.ground_plates_px or None)
        T.lap('ground plates')
        if a.tile_plates and (ground_tiles or tiles):
            # The battle tiles' own ground inside the battle-stamp pilots (tile_plates.py, BATTLE_STAMP_PILOT.md 1c and 5): one
            # composite per scene, one mask per placement, S2's "masked" rows appended to the plates manifest.
            import tile_plates
            import native_ground as ng_tp
            ny_c, nx_c = H.shape

            def ground_tp(x, y):   # world (settlement frame) -> the coarse ground, as drawn with terrain_ring=0
                j = min(max((x - cx0) / sp, 0.0), nx_c - 1.001); i = min(max((y - cy0) / sp, 0.0), ny_c - 1.001)
                j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
                return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
            water_tp = (lambda x, y: river_water(x - cx0, y - cy0)) if locals().get('river_water') is not None else None
            segs_tp = [dict(pts=np.asarray(r_['pts'], np.float64) + (cx0, cy0), tier=r_.get('tier', 2)) for r_ in (road_segments or ())]
            rows_tp = tile_plates.bake(M, a.scene_name, ground_tiles or tiles,
                                       ng_tp.parse_stamp(a.stamp_pilot or ['town_V1:3000'], towns), towns, segs_tp, ground_tp,
                                       float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)),
                                       ng_tp.RegionMaps.load(M, modules, a.naval, scale=float(meta.get('scale', 50))), scene_obj_dirs,
                                       [os.path.join(modules, 'Native', 'EmAssetPackages')] +
                                       ([os.path.join(modules, 'NavalDLC', 'AssetPackages')] if a.naval and os.path.isdir(os.path.join(modules, 'NavalDLC', 'AssetPackages')) else []),
                                       water_at=water_tp, px=a.tile_plates_px, split=a.tile_plates_split, alpha=a.tile_plates_alpha)
            mf = os.path.join(M, f'ground_plates_{a.scene_name}.tsv')
            with open(mf, 'a', encoding='utf-8', newline='') as fh:
                fh.write(''.join(r_ + NL for r_ in rows_tp))
            T.lap('tile plates')
    else:
        ground_plates.remove(M, a.scene_name)   # a previous build's plates belong to its world
    # Scene navmesh covering the whole terrain (the template's only covers its own battle area, and battle
    # deployment crashes where there is none): a grid of --navmesh-quad metres, sea and steep quads left out. Built
    # here, before the ground painting and the props bake (World Architecture v2 part 5): it reads only the final heights,
    # the placement, the roads (fords), the water and the buildings, and its checks fail a bad build in minutes.
    sea_nav = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
    if locals().get('cities') and not a.no_settlement_navmesh:
        # Each city's navmesh (city_nav.py) in place of its town's, the city's radius for the grid's hole until the checks.
        import city_build
        city_build.navmesh(cities, H, sp, cx0, cy0, sea_nav + 0.3, locals().get('water_level'), nmg)
        T.lap('city navmesh')
    nq, nres, NH, dry = grid_heights(a, H, sp, nv, size, sea_nav, towns, cx0, cy0, water=locals().get('water_level'))
    if locals().get('water_deep') is not None:
        # Settlement water and upper rivers over 0.8 m deep: no grid navmesh (people waded through Epicrotea's river);
        # road crossings (fords) keep theirs.
        gi = np.clip(np.round(np.arange(nres + 1) * nq / sp).astype(int), 0, nv - 1)
        deep_nh = water_deep[np.ix_(gi, gi)]
        deep0_ = deep_nh.copy() if a.bridge_deck_faces and bridge_decks else None
        for ln in road_lines:      # the fords: grid points within one quad of a road stay walkable
            p_ = np.asarray(ln, dtype=np.float64)
            if len(p_) < 2:
                continue
            ii = np.round(p_[:, 1] / nq).astype(int); jj = np.round(p_[:, 0] / nq).astype(int)
            for di in (-1, 0, 1):
                for dj in (-1, 0, 1):
                    deep_nh[np.clip(ii + di, 0, nres), np.clip(jj + dj, 0, nres)] = False
        if deep0_ is not None:
            # --bridge-deck-faces: no ford under a bridge (the old band had raised those points to the deck).
            import nav_obstacles
            print(f'navmesh: {nav_obstacles.deck_unford(deep_nh, deep0_, nq, nres, bridge_decks)} grid points under deep water '
                  f'by bridges kept unwalkable (no ford under a deck)')
            del deep0_
        print(f'navmesh: {int((deep_nh & dry).sum())} grid points under deep water left unwalkable')
        dry &= ~deep_nh
    if bridge_decks and not a.bridge_deck_faces:
        # Bridge decks: grid points within 0.75 quad of a bridge's road line carry the deck (walkable at its height).
        gx_ = np.arange(nres + 1) * nq
        GX, GY = np.meshgrid(gx_, gx_)
        nd = 0
        for a_, b_, z_ in bridge_decks:
            v_ = b_ - a_
            L_ = float(np.hypot(*v_)) or 1.0
            t_ = np.clip(((GX - a_[0]) * v_[0] + (GY - a_[1]) * v_[1]) / (L_ * L_), 0, 1)
            dd = np.hypot(GX - (a_[0] + t_ * v_[0]), GY - (a_[1] + t_ * v_[1]))
            on = dd <= 0.75 * nq
            NH[on] = z_
            dry[on] = True
            nd += int(on.sum())
        print(f'navmesh: {nd} grid points carry {len(bridge_decks)} bridge decks')
    if wild_obstacles:
        # Buildings: their discs leave the grid (bake_obstacle_navmesh fills them with a ring round the footprint).
        wild_quads = wild_build.quad_mask(wild_obstacles, nq, nres)
    decks_ = None
    if bridge_decks and a.bridge_deck_faces:
        # --bridge-deck-faces (nav_obstacles.Deck): each deck its own faces, rebuilt with the cut's quads; a deck in a
        # settlement's keep-out keeps the old band.
        import nav_obstacles
        decks_, band_ = nav_obstacles.deck_plan(bridge_decks, bridge_deck_kinds, locals().get('bdims') or {}, nq, nres, towns or [],
                                                 cx0, cy0, wild_quads if wild_obstacles else None)
        print(f'navmesh: {len(decks_)} bridge decks as their own faces (--bridge-deck-faces); {len(band_)} in a settlement\'s '
              f'keep-out keep the old band ({nav_obstacles.deck_band(NH, dry, nq, nres, band_)} grid points)')
        del band_
    wq = dry[:-1, :-1] & dry[:-1, 1:] & dry[1:, :-1] & dry[1:, 1:]
    nob_ = None
    if lg_pieces and lg_pieces['placed']:
        # R-122: the farm pieces again on the final ground (the fine heights are written now), before their navmesh cut: a
        # site with a fall under a piece deeper than its foundation is left out whole (rm89c3: 4 of 186)
        settle_lg_fine(lg_pieces, M, a.scene_name, cx0, cy0, g_lg, H, sp)
    write_livestock(a, lg_pieces, locals().get('lg_run'), M, sp, locals().get('g_lg'), locals().get('ways_lg_') or locals().get('road_segments'), locals().get('river_water'),
                    (float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))) if 'water' in meta else None)
    wild_cut_ = []
    if wplan and (cx0 or cy0):
        import nav_obstacles as nob_w_
        wild_cut_ = [nob_w_.Ob('wild', i_, p_) for i_, p_, _ in wplan['polys']]
    if a.nav_obstacles or decks_ or wild_cut_ or (lg_pieces and lg_pieces['obs']):
        # Holes round solid things (nav_obstacles.py): the quads round them leave the grid here and are rebuilt after the
        # settlements and the wild buildings, round each obstacle (and each bridge deck with --bridge-deck-faces).
        import nav_obstacles
        nav_obstacles.CUT['mode'] = a.nav_obstacles_cut
        nob_wg_ = river_water_grids(locals().get('river_water'), river_water_kind, locals().get('Wl'), locals().get('wl_fill_'),
                                    locals().get('wl_riv_'))
        nob_ = nav_obstacles.prepare(a, M, modules, towns, scene_obj_dirs, ground_tiles or tiles, cx0, cy0, H, sp, NH, nq, nres,
                                     wq & wild_quads if wild_obstacles else wq, wild_quads if wild_obstacles else None,
                                     locals().get('cs_plan'), locals().get('road_segments'), locals().get('river_water'),
                                     (sea_nav + 0.3) if 'water' in meta else None, decks=decks_, water_grids=nob_wg_,
                                     extra=list(lg_pieces['obs'] if lg_pieces else ()) + wild_cut_)
        del nob_wg_
        if decks_:
            print(f'navmesh: {nav_obstacles.deck_points(NH, nq, nres, decks_)} grid points over bridge decks at their height')
        T.lap('nav obstacles planned')
    walk_q_ = wq & wild_quads if wild_obstacles else wq
    if nob_ is not None:
        walk_q_ = walk_q_ & nob_['keep']
    # The grid's quads exactly as the navmesh gets them (walkable and not too steep): the settlements' bridges join
    # their hole edges (a 'dry' quad dropped for its slope left ~130 settlements an island, 2026-10-21).
    grid_quads = grid_mesh.GridMesh.kept_quads(NH, nq, walk_q_)
    if not a.navmesh_lists:
        navm = grid_mesh.GridMesh.build(NH, nq, walkable=walk_q_, trailer=gen_tile.TRAILER)
    else:
        walk = lambda i, j: bool(dry[j, i] and dry[j, i + 1] and dry[j + 1, i] and dry[j + 1, i + 1] and (not wild_obstacles or wild_quads[j, i])
                                 and (nob_ is None or nob_['keep'][j, i]))
        navm = gen_tile.grid_to_navmesh(NH.ravel().tolist(), nres, nq, 0, walkable=walk)
    if towns and not a.no_settlement_navmesh:
        bake_settlement_navmesh(M, a.scene_name, navm, towns, cx0, cy0, NH, nq, dry, scene_obj_dirs, bake_siege_nav=a.bake_siege_nav,
                                grid_quads=grid_quads)
        # Nothing reads the authored navmeshes after the bake: empty settlements.py's cache of them (NAV_KEEP scenes).
        import settlements as stl_
        stl_._NAVS.clear()
    if towns and a.no_settlement_navmesh:
        write_settlement_nav(M, a.scene_name, towns, cx0, cy0, NH, nq, dry)
    if wild_obstacles:
        sea_wb = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3

        def walk_wb(x, y):
            g = g_wb(x, y)
            w = river_water(x, y) if river_water is not None else float('nan')
            return g > sea_wb + 0.3 and not (w == w and g < w - 0.8)
        bake_obstacle_navmesh(navm, wild_obstacles, cx0, cy0, NH, nq, g_wb, walkable=walk_wb)
    if nob_ is not None:
        import settlement_nav as snav_
        vget_, eget_, ecount_ = grid_lookups(navm, nq)
        fit_ = [float(v) for v in a.nav_obstacles_fit.split(',')] if a.nav_obstacles_fit else None
        nav_obstacles.FIT[0] = tuple(fit_) if fit_ else None
        nav_obstacles.GROUND[0] = nob_['ground'] if (a.nav_obstacles_z == 'ground' or fit_) else None
        nav_obstacles.GROUND_V[0] = nob_['ground_v'] if fit_ else None
        nav_obstacles.bake(navm, nob_['A'], nob_['F'], nob_['obs'], NH, nq, vget_, eget_, ecount_, snav_._add_face)
        nav_obstacles.GROUND[0] = nav_obstacles.GROUND_V[0] = nav_obstacles.FIT[0] = nav_obstacles.DECKS[0] = None
        nav_obstacles.write_tsv(os.path.join(M, f'nav_obstacles_{a.scene_name}.tsv'), nob_['obs'], nob_['A'])
        del vget_, eget_, ecount_, nob_
    # The navmesh is written (beside the scene folder until that is written) and freed before the ground and the props
    # (it held the build's 13.9 GB peak through them); then checked: a bad one fails the build here, in minutes.
    nav_bytes = nmg.write(navm, version=b'NMG8', prefixed=False)
    nav_faces, nav_edges = len(navm.faces), len(navm.edges)
    del navm
    lg_nav_ = None
    if a.land_growth_work and locals().get('lg_run'):
        import land_growth_work as lgw_
        lg_nav_ = lgw_.NavIndex.from_nmg(nav_bytes)      # (the furlong rows' gate, on the final navmesh)
    import gc
    gc.collect()
    nav_new = os.path.join(M, f'navmesh_{a.scene_name}.bin.new')
    rnm.write(nav_new, nav_bytes)
    print(f'navmesh: {nav_faces} faces on a {nq:.0f} m grid ({nres}x{nres}), {os.path.getsize(nav_new) / 1e6:.1f} MB')
    if towns and not a.no_navmesh_checks:
        navmesh_checks(nav_bytes, nav_edges, towns, cx0, cy0, nq)
    if locals().get('cities'):
        city_build.restore(cities)
    del nav_bytes, NH, dry
    gc.collect()
    T.lap('navmesh and its checks')
    if a.flora_cells_all:
        a.tile_flora, a.flora_cells = True, False
    wlevel = a.weight_level if a.weight_level else int(round(math.log2(VERTS - 1)))
    wverts = 2 ** wlevel + 1
    # Finer weights on a few nodes (--weight-level-nodes): their own level and layer cap, each level its own slice list.
    node_level = {}
    for spec in (a.weight_level_nodes or '').split(';'):
        spec = spec.strip()
        if not spec:
            continue
        rng_, lv_ = spec.rsplit(':', 1)
        a_, _, b_ = rng_.partition('..')
        x0_, y0_ = (int(v) for v in a_.split(','))
        x1_, y1_ = (int(v) for v in (b_ or a_).split(','))
        for yy in range(min(y0_, y1_), max(y0_, y1_) + 1):
            for xx in range(min(x0_, x1_), max(x0_, x1_) + 1):
                node_level[(xx, yy)] = int(lv_)
    node_wverts = {k: 2 ** v + 1 for k, v in node_level.items()}
    if node_level:
        print(f'weights: {len(node_level)} nodes at level(s) {sorted(set(node_level.values()))} (the rest at {wlevel}), at most {a.node_max_layers} layers each')
    sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0))
    phym_nodes = None
    if ground_mode == 'native':
        # Native ground (native_ground.py): per region the native battle scenes' own ground, painted per node at weight
        # resolution, within the slice budget; the template's <layers> are replaced by the role palette.
        import native_ground
        # The inland water the painters keep flora out of (native_ground 4h): the water fill's own level per vertex (its kept
        # bodies' floods: lakes, settlement water, river reaches), plus any settlement water plane the fill did not replace
        # (worlds built without --water-fill), rasterised at its level.
        pw_ = np.array(locals()['water_level']) if locals().get('water_level') is not None else None
        n_sp = 0
        for t_ in towns or []:
            wp_ = getattr(t_, 'water_plane', None)
            if not wp_ or not wp_.get('planes'):
                continue
            if pw_ is None:
                pw_ = np.full(H.shape, -np.inf, np.float32)
            z_ = float(wp_['z']) + float(t_.dz)
            for pcx, pcy, psx, psy in wp_['planes']:
                cs_ = np.array([(pcx - psx / 2, pcy - psy / 2), (pcx + psx / 2, pcy - psy / 2), (pcx + psx / 2, pcy + psy / 2), (pcx - psx / 2, pcy + psy / 2)])
                wx_, wy_ = t_.to_world(cs_[:, 0], cs_[:, 1])
                gxp, gyp = (wx_ - cx0) / sp, (wy_ - cy0) / sp
                j0, j1 = max(0, int(gxp.min())), min(H.shape[1] - 1, int(gxp.max()) + 1)
                i0, i1 = max(0, int(gyp.min())), min(H.shape[0] - 1, int(gyp.max()) + 1)
                if j1 < j0 or i1 < i0:
                    continue
                GX_, GY_ = np.meshgrid(np.arange(j0, j1 + 1), np.arange(i0, i1 + 1))
                ins = np.ones(GX_.shape, bool)
                for k_ in range(4):   # inside the (turned) rectangle: on the inner side of each edge
                    ax_, ay_, bx_, by_ = gxp[k_], gyp[k_], gxp[(k_ + 1) % 4], gyp[(k_ + 1) % 4]
                    ins &= (bx_ - ax_) * (GY_ - ay_) - (by_ - ay_) * (GX_ - ax_) >= 0
                sub_ = pw_[i0:i1 + 1, j0:j1 + 1]
                sub_[ins] = np.maximum(sub_[ins], z_)
                n_sp += 1
        wp_l = locals().get('wplanes') or []
        if wp_l and pw_ is not None:
            # The fill's planes themselves too: a plane whose rectangle reaches past its body's flood (1,831 of 8,702
            # centres off the flood in build 46) still has water showing wherever the ground lies under it.
            on_ = sum(1 for pcx, pcy, _, _, _ in wp_l
                      if np.isfinite(pw_[min(max(int(round(pcy / sp)), 0), H.shape[0] - 1), min(max(int(round(pcx / sp)), 0), H.shape[1] - 1)]))
            for pcx, pcy, psx, psy, pz in wp_l:
                j0, j1 = max(0, int(np.ceil((pcx - psx / 2) / sp))), min(H.shape[1] - 1, int(np.floor((pcx + psx / 2) / sp)))
                i0, i1 = max(0, int(np.ceil((pcy - psy / 2) / sp))), min(H.shape[0] - 1, int(np.floor((pcy + psy / 2) / sp)))
                if j1 < j0 or i1 < i0:
                    continue
                sub_ = pw_[i0:i1 + 1, j0:j1 + 1]
                low_ = H[i0:i1 + 1, j0:j1 + 1] < pz
                sub_[low_] = np.maximum(sub_[low_], pz)
        else:
            on_ = 0
        if pw_ is not None:
            print(f'ground: no flora under inland water on {int(np.isfinite(pw_).sum())} vertices '
                  f'({on_} of {len(wp_l)} fill planes had their centre on a flood before the planes were added; {n_sp} settlement planes rasterised)')
        previews = []
        for p_ in a.ground_preview:
            nm_, _, v_ = p_.partition('=')
            previews.append((nm_, tuple(float(t_) for t_ in v_.split(','))))
        # Pilot settlements' tree layers: instances (tile_flora) when the tile flora is written, else converted as before.
        native_ground.TOWN_TREES[0] = bool(a.tile_flora) and not a.no_town_trees
        native_ground.BIG_TIER[0] = bool(a.big_tier)
        native_ground.GROUND_PALETTES[0] = bool(a.ground_palettes)
        if a.flora_side_masks and not a.ground_palettes:
            raise SystemExit('--flora-side-masks needs --ground-palettes')
        native_ground.FLORA_SIDE[0] = bool(a.flora_side_masks)
        if a.flora_snap and not a.flora_side_masks:
            raise SystemExit('--flora-snap needs --flora-side-masks')
        native_ground.FLORA_SNAP[0] = bool(a.flora_snap)
        native_ground.FLORA_SIDE_HOST_ZERO[0] = bool(a.flora_side_host_zero)
        native_ground.NEVER_BARE[0] = float(a.ground_never_bare) if a.flora_side_masks else 0.0
        if a.ground_never_bare > 0:
            print('native ground: bare land gets short grass in ~{:g} m clumps over {:.0%} of it (--ground-never-bare)'.format(
                native_ground.NEVER_BARE_CLUMP, a.ground_never_bare) + ('' if a.flora_side_masks else ': NOT in force, it needs --flora-side-masks'))
        native_ground.FAR_TINT[0] = float(a.ground_far_tint) if (native_ground.NEVER_BARE[0] > 0 and a.ground_palettes) else 0.0
        native_ground.GROUND_PATCHES[0] = float(a.ground_patches) if (a.ground_palettes and a.flora_palettes) else 0.0
        if a.ground_patches > 0:
            print(f'native ground: soil, stony grass, mud and dry grass patches in the grass by wetness and slope, x{a.ground_patches:g} '
                  '(--ground-patches)' + ('' if native_ground.GROUND_PATCHES[0] > 0 else ': NOT in force, it needs --ground-palettes and --flora-palettes'))
        if a.ground_far_tint > 0:
            print(f'native ground: under grass, {a.ground_far_tint:.0%} of soil-like textures\' weight to the node\'s grass texture '
                  f'(--ground-far-tint)' + ('' if native_ground.FAR_TINT[0] > 0 else ': NOT in force, it needs --ground-never-bare and --ground-palettes'))
        native_ground.ROLE_BLADES[0] = bool(a.role_blades)
        native_ground.MEADOW_NATIVE[0] = bool(a.meadow_native)
        native_ground.OLIVE_GROVES[0] = bool(a.land_growth_olives and a.land_growth)
        native_ground.NO_DESERT_ROCK[0] = bool(a.flora_no_desert_rock)
        native_ground.NO_NORD_ROCK[0] = bool(a.flora_no_nord_rock)
        native_ground.MEADOW_MIX[0] = bool(a.meadow_mix)
        native_ground.WOOD_EDGE[0] = bool(a.wood_edge)
        native_ground.ROAD_KIT[0] = bool(a.road_kit_fringe)
        native_ground.BANK_KIT[0] = bool(a.bank_kit)
        native_ground.wood_margin_bushes(bool(a.wood_edge and a.wood_edge_bushes))
        native_ground.TREES_NOT_UNDER_SEA[0] = float(a.trees_not_under_sea or 0.0)
        native_ground.FLORA_FINE_DRY[:] = ([float(a.flora_fine_dry), os.path.join(M, f'terrain_fine_{a.scene_name}')]
                                           if a.flora_fine_dry is not None else [])   # audit (b): trees off the drawn water
        native_ground.SEA_FLOOR_PAINT[0] = bool(a.sea_floor_paint)
        native_ground.HYBRID_FIELD_STOP[0] = bool(a.hybrid and a.hybrid_field_stop)
        native_ground.KEEP_WORK[0] = bool(a.keep_ng_work)
        native_ground.LAND_GROWTH.clear()
        if locals().get('lg_run'):
            native_ground.LAND_GROWTH.update(dir=lg_run['dir'], cx0=cx0, cy0=cy0, sp=sp, digest=lg_run['digest'])
            yards_ = list(lg_pieces['yards'] if lg_pieces else ()) + [(x_ + cx0, y_ + cy0, r_ + lgb_.YARD) for _, _, (x_, y_, r_) in
                                                                    (wplan['polys'] if wplan and (cx0 or cy0) else ())]
            if yards_:
                native_ground.LAND_GROWTH.update(pieces=yards_, digest=lg_run['digest'] + '_' + lgb_.pieces_digest(dict(yards=yards_)))
            vg_ = lgb_.verges_of(lg_run, getattr(a, 'hero_spots', '') or '')
            if vg_:
                # R-121 hero spots: a grass verge and a headland round each anchor, no crop (Relay-2 11-22, rm89c2's tour)
                native_ground.LAND_GROWTH.update(verges=vg_, digest=native_ground.LAND_GROWTH['digest'] + '_v' + lgb_.verges_digest(vg_))
            hy_ = lgb_.yards_of(lg_run, getattr(a, 'hero_spots', '') or '')
            if hy_:
                # R-121's hero yards: short grass, no strips, no trees (things-todo-wild 11-22)
                native_ground.LAND_GROWTH.update(hero_yards=hy_, digest=native_ground.LAND_GROWTH['digest'] + '_y' + lgb_.verges_digest(hy_))
            if a.land_growth_olives:
                # the run's olive ground a grove in rows, trees_dry olive only (relay 11-23)
                native_ground.LAND_GROWTH.update(olives=True, digest=native_ground.LAND_GROWTH['digest'] + '_o')
            if a.land_growth_vines:
                # the run's vine ground in rows of hoed soil, grass between (the vineyard meshdump 11-23: no vine flora kind)
                native_ground.LAND_GROWTH.update(vines=True, digest=native_ground.LAND_GROWTH['digest'] + '_vn')
                if a.land_growth_vine_ground:
                    # D063: the vine ground hoed bare earth, no flora role (no tufts, shrubs or wheat through the vines)
                    native_ground.LAND_GROWTH.update(vine_ground=True, digest=native_ground.LAND_GROWTH['digest'] + 'e')
                if a.land_growth_vine_plot_ground:
                    # D063 (fb2 11-25): each placed bay's bed is vine ground (a small plot read as the grass round it)
                    if not (a.land_growth_vine_ground and a.land_growth_vine_plots > 0):
                        raise SystemExit('--land-growth-vine-plot-ground: the bays\' beds of --land-growth-vine-ground and --land-growth-vine-plots')
                    vb_ = lgb_.vine_beds(lg_pieces, cx0, cy0)
                    native_ground.LAND_GROWTH.update(vine_beds=vb_, digest=native_ground.LAND_GROWTH['digest'] + '_vb' + lgb_.verges_digest(vb_))
                    print(f'land growth vine plot ground: {len(vb_)} bays\' beds of vine ground, r {lgb_.VINE_BED_R:g} m')
            elif a.land_growth_vine_plot_ground:
                raise SystemExit('--land-growth-vine-plot-ground: the vine ground of --land-growth-vines')
            elif a.land_growth_vine_ground:
                raise SystemExit('--land-growth-vine-ground: the vine ground of --land-growth-vines')
            if a.land_growth_crop_feather > 0:
                # S5 vc16 review: the corn's edge feathered over N texels (land_growth_build.crop_feather)
                native_ground.LAND_GROWTH.update(crop_feather=int(a.land_growth_crop_feather),
                                                 digest=native_ground.LAND_GROWTH['digest'] + f'_cf{int(a.land_growth_crop_feather)}')
            if a.land_growth_meadow_trees:
                # R-155 gap 3: lone trees and copses on the open grazed land (land_growth_build.meadow_tree_discs)
                native_ground.LAND_GROWTH.update(meadow_trees=True, digest=native_ground.LAND_GROWTH['digest'] + '_mt')
            if a.land_growth_ruin_growth:
                # the deserted houses' ground gone back, painted under the kit's growth (D056 fixed 11-24: the shrubs and beech stand again)
                if not a.land_growth_deserted:
                    raise SystemExit('--land-growth-ruin-growth: round the deserted houses (--land-growth-deserted)')
                rg_ = lgb_.ruin_grounds((lg_pieces or {}).get('sites', ()), cx0, cy0)
                native_ground.LAND_GROWTH.update(ruins=rg_, digest=native_ground.LAND_GROWTH['digest'] + '_r' + lgb_.verges_digest([r_[:3] for r_ in rg_]) + ('t' if any(r_[3] is not None for r_ in rg_) else '') + ('w' if any(r_[4] is not None for r_ in rg_) else ''))
                print(f"land growth ruin growth: {len(rg_)} deserted houses' ground gone back, {sum(r_[3] is not None for r_ in rg_)} lone trees")
            if a.land_growth_garths:
                # each built house's garth, kitchen garden and path to the nearest way, from its own household (relay 11-23: rm89v5b's
                # inn stood in ripe wheat to its walls)
                wild_ga_ = [(id_, (x_, y_)) for id_, _, (x_, y_, _r) in (wplan['polys'] if wplan else ())]
                ga_ = lgb_.garths(lg_run['dir'], (lg_pieces or {}).get('sites', ()), wild_ga_, road_segments, cx0, cy0)
                ga_['road_verges'] = lgb_.road_verges(road_segments, cx0, cy0)   # D059: no crop within a way's half width + 1.5 m
                ga_['verge_texel'] = bool(a.land_growth_verge_texel)   # R-89 11-24: the verge on each texel's whole square
                if a.land_growth_road_headland > 0:
                    ga_['road_headland'] = float(a.land_growth_road_headland)   # road phase 2: tall grass between the verge and the crop
                native_ground.LAND_GROWTH.update(ga_, digest=native_ground.LAND_GROWTH['digest'] + '_g' + lgb_.garths_digest(ga_)
                                                 + ('_vt' if a.land_growth_verge_texel else '')
                                                 + (f'_rh{a.land_growth_road_headland:g}' if a.land_growth_road_headland > 0 else ''))
                print(f"land growth garths: {len(ga_['garths'])} garths ({len(wild_ga_)} wild-built places), {len(ga_['gardens'])} kitchen "
                      f"gardens, {len(ga_['paths'])} paths to a way, verges along {len(ga_['road_verges'])} way pieces")
            if a.land_growth_woods:
                # The fields stop at the tile trees (Relay-2 11-22: rm89c3's wheat grew between E2's and N3's pines). Flora cells
                # places them later from the battle scenes; planned here by the same calls, seated on the fine heights.
                if not (a.tile_flora and (ground_tiles or tiles)):
                    raise SystemExit('--land-growth-woods: needs --tile-flora and the battle tiles (the trees it stops the fields at)')
                import native_ground as ng_w_
                fg_w_ = fine_heights.FineGrid(M, a.scene_name)

                def g_w_(x, y):
                    h_ = fg_w_.height(x + cx0, y + cy0)
                    if h_ is not None:
                        return h_
                    j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
                    j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
                    return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)
                pil_w_ = ng_w_.parse_stamp(a.stamp_pilot or ['town_V1:3000'], towns)
                T.lap('native ground set up')
                wd_ = lgb_.tile_tree_points(ground_tiles or tiles, [(26000.0, 26000.0, 1e7)] if a.flora_cells_all else pil_w_, scene_obj_dirs,
                                            M, modules, g_w_, towns, a.tile_spacing, (cx0, cy0),
                                            min_ground=(sea + 0.3) if 'water' in meta else None, water_at=river_water,
                                            layer_pilots=pil_w_ if a.tile_trees else None)
                T.lap('land growth woods planned')
                native_ground.LAND_GROWTH.update(woods=wd_, digest=native_ground.LAND_GROWTH['digest'] + '_w' + lgb_.woods_digest(wd_))
                del fg_w_
            if a.land_growth_islands > 0:
                native_ground.LAND_GROWTH.update(lgb_.plan_islands(native_ground.LAND_GROWTH, H, sea + 0.3 if 'water' in meta else None, road_segments or (), a.land_growth_islands))
                native_ground.LAND_GROWTH['digest'] += '_i' + lgb_.islands_digest(native_ground.LAND_GROWTH)
                T.lap('land growth islands planned')
            # D068 (relay 11-25): every land-growth feature asked for has placed something, before the painter runs
            pl_ = [str(q[5]) for q in (lg_pieces or {}).get('placed', ())]
            kinds_ = lambda pre: sum(1 for s_ in pl_ if s_.startswith(pre))
            lgcfg_ = native_ground.LAND_GROWTH
            n_ = lambda k_: 0 if lgcfg_.get(k_) is None else len(lgcfg_.get(k_))
            empty_ = lgb_.gate([
                ('--land-growth-pieces: farm pieces', a.land_growth_pieces, len(pl_) - kinds_('vine_') - kinds_('deserted')),
                ('--land-growth-pieces: farmsteads', a.land_growth_pieces, kinds_('farmstead')),
                ('--land-growth-pieces: cottages', a.land_growth_pieces, kinds_('cottage')),
                ('--land-growth-deserted: deserted houses', a.land_growth_deserted, kinds_('deserted')),
                ('--land-growth-vine-plots: vine bays', a.land_growth_vine_plots > 0, kinds_('vine_')),
                ('--land-growth-vine-plot-ground: bays\' beds', a.land_growth_vine_plot_ground, n_('vine_beds')),
                ('--land-growth-olives: olive ground cells', a.land_growth_olives, lgb_.crop_cells(lgcfg_, lgb_.OLIVE_CODE) if a.land_growth_olives else 0),
                ('--land-growth-vines: vine ground cells', a.land_growth_vines, lgb_.crop_cells(lgcfg_, lgb_.VINE_CODE) if a.land_growth_vines else 0),
                ('--land-growth-ruin-growth: deserted grounds', a.land_growth_ruin_growth, n_('ruins')),
                ('--land-growth-garths: garths', a.land_growth_garths, n_('garths')),
                ('--land-growth-woods: tile trees', a.land_growth_woods, n_('woods')),
            ])
            if empty_:
                raise SystemExit('land growth gate: asked for and placed nothing: ' + '; '.join(empty_) + ' (stopping before the painter)')
            print(f"native ground: --land-growth {lg_run['dir']} ({native_ground.LAND_GROWTH['digest']}; {len(vg_)} hero verges, "
                  f"{len(hy_)} hero yards; {len(native_ground.LAND_GROWTH.get('woods', ()))} tile trees the fields stop at)")
        native_ground.NATURE_WOODS.clear()
        if a.nature_woods:
            if not native_ground.LAND_GROWTH:
                raise SystemExit('--nature-woods: needs --land-growth (the woods are the run\'s)')
            import nature_woods
            native_ground.NATURE_WOODS.update(nature_woods.config(native_ground.LAND_GROWTH['dir'], cx0, cy0, sp, a.nature_woods_target))
            r_w_ = nature_woods.report(native_ground.NATURE_WOODS)
            r_v_ = nature_woods.report(native_ground.NATURE_WOODS, (1046.0, 2115.0, 5283.0, 7467.0))
            print(f"native ground: --nature-woods {native_ground.NATURE_WOODS['digest']} target {a.nature_woods_target:.0f} stems/ha: "
                  f"window {r_w_['ha_any']:.0f} ha wooded ({r_w_['ha_closed']:.0f} closed), {r_w_['stems']:.0f} stems by the law; "
                  f"valley box {r_v_['ha_any']:.0f} ha ({r_v_['ha_closed']:.0f} closed), {r_v_['stems']:.0f} stems (before roads, yards, "
                  f"steep and water clear some)")
        if native_ground.HYBRID_FIELD_STOP[0]:
            native_ground.HYBRID_CORES.clear()
            native_ground.HYBRID_CORES.update({t.id: 1 for t in towns if getattr(t, 'hybrid', None)})
            print(f'native ground: --hybrid-field-stop on {len(native_ground.HYBRID_CORES)} hybrid cores')
        hybrid_tree_band_paint(native_ground, towns, a)
        ring_mask_meet_init(native_ground, towns, a)
        native_ground.PAINT_FINE_LAND[0] = bool(a.paint_fine_land)
        native_ground.FLORA_COUNT[0] = bool(a.flora_count_match)
        native_ground.NATIVE_STEP[0] = bool(a.native_step)
        if a.flora_palettes and not a.flora_side_masks:
            raise SystemExit('--flora-palettes needs --flora-side-masks')
        native_ground.FLORA_PALETTES[0] = bool(a.flora_palettes)
        if a.palette_under_forest and not a.flora_palettes:
            raise SystemExit('--palette-under-forest needs --flora-palettes')
        native_ground.PALETTE_UNDER_FOREST[0] = bool(a.palette_under_forest)
        native_ground.FLORA_PALETTES_SPLIT[0] = float(a.flora_palettes_split or 0.0)
        if a.flora_palette_res != 129 and not a.flora_palettes:
            raise SystemExit('--flora-palette-res needs --flora-palettes')
        if a.flora_palette_res not in (129, 257, 513, 1025):
            raise SystemExit('--flora-palette-res: 129, 257, 513 or 1025 (a node side of 2^k + 1)')
        native_ground.FLORA_PALETTE_RES[0] = int(a.flora_palette_res)
        if a.dry_meadow and not a.flora_side_masks:
            raise SystemExit('--dry-meadow needs --flora-side-masks (its roles ride flat slots: without the side file the engine would grow them on the slots textures)')
        native_ground.DRY_MEADOW[:] = dict(all=['dry_meadow', 'nord_dry'], plain=['dry_meadow'], nord=['nord_dry']).get(a.dry_meadow, [])
        if locals().get('lg_run'):
            if a.flora_side_masks:
                # R-122: the corn strips' wheat as an extra plane (EXTRA_FLORA field_wheat), as the dry swards ride theirs
                native_ground.DRY_MEADOW.append('field_wheat')
            else:
                print('native ground: --land-growth without --flora-side-masks: the corn strips get no wheat (grass roles only)')
        if a.wood_edge:
            if a.nature_woods and a.flora_side_masks:
                native_ground.DRY_MEADOW.append(native_ground.WOOD_MARGIN)     # (an extra plane, as the wheat's)
            else:
                print('native ground: --wood-edge without --nature-woods and --flora-side-masks: the tones and bushes without the margin')
        if a.lane_hedges and not a.flora_cells_all:
            print('lane hedges: --lane-hedges without --flora-cells-all: no hedges (they are flora-cell instances)')
        if a.bank_kit:
            if a.flora_side_masks:
                native_ground.DRY_MEADOW.append(native_ground.BANK_REEDS)      # (an extra plane, as the wheat's)
            else:
                print('native ground: --bank-kit without --flora-side-masks: no reed beds')
        if a.road_kit_fringe:
            if a.road_paint_tiers and a.flora_side_masks:
                native_ground.DRY_MEADOW.append(native_ground.ROAD_VERGE)      # (an extra plane, as the wheat's)
            else:
                print('native ground: --road-kit-fringe without --road-paint-tiers and --flora-side-masks: no verge fringe')
        if a.meadow_mix:
            if locals().get('lg_run') and a.flora_side_masks:
                native_ground.DRY_MEADOW.append(native_ground.FLOWER_DRIFTS)   # (an extra plane, as the wheat's)
            else:
                print('native ground: --meadow-mix without --land-growth and --flora-side-masks: the mix without its flower drifts')
        if native_ground.DRY_MEADOW:
            print(f'native ground: dry swards as their own roles ({", ".join(native_ground.DRY_MEADOW)}; --dry-meadow)')
        native_ground.REGION_FINE[0] = a.region_fine_jitter
        native_ground.PALETTE_TEXTURE_BUDGET[0] = a.palette_texture_budget_mb
        native_ground.WEIGHT_LISTS_EXACT[0] = a.weight_lists_exact
        if a.look_busy is not None:
            native_ground.LOOK_BUSY[0] = a.look_busy
        native_ground.LOOK_SHADER[0] = bool(a.look_shader)
        native_ground.LOOK_SHINE[0] = a.look_shine
        native_ground.HARD_EXACT[0] = a.hard_exact
        native_ground.PALETTE_CORE[0] = a.palette_core_slots
        native_ground.PALETTE_CORE_MIN[0] = a.palette_core_min
        native_ground.PALETTE_CORE_WEIGHT[0] = a.palette_core_weight
        native_ground.PALETTE_OWN_ROCK[0] = a.palette_own_rock
        if a.core_rock > 0:
            import core_rock
            core_rock.CORE_ROCK[0] = float(a.core_rock)
            core_rock.FALLBACK[0] = 1 if a.core_rock_fallback else 0
            print(f'core rock: grass and soil over {a.core_rock:g} deg inside the settlements\' own ground turn rock (--core-rock, D142)'
                  + ('; a scene with no rock texture takes the palette\'s flat rock (--core-rock-fallback)' if a.core_rock_fallback else ''))
        native_ground.PALETTE_OWN_ROCK_MIN[0] = a.palette_own_rock_min
        native_ground.PALETTE_PLAN_ONLY[0] = a.palette_plan_only
        native_ground.PALETTE_SPLAT_MEAN[0] = a.palette_splat_mean
        native_ground.ROAD_TIERS[0] = 1 if a.road_paint_tiers else 0
        if a.way_cover_strong:
            if not a.road_paint_tiers:
                sys.exit('--way-cover-strong sets the --road-paint-tiers ways: give both')
            native_ground.WAYS.update(native_ground.WAYS_STRONG)
            print('road paint: tracks and footpaths at full weight (--way-cover-strong): ' +
                  ', '.join(f'{k} {v[1]:g} floor {v[5]:g}' for k, v in sorted(native_ground.WAYS_STRONG.items())))
        native_ground.SETTLE_ROADS[0] = 1 if a.road_through_settlements else 0
        native_ground.WAY_NO_BUSH[0] = 1 if a.way_no_bush else 0
        import graph_roads
        graph_roads.GRAPH_ROADS[0] = 1 if a.graph_roads else 0
        if a.road_gate_join:
            if not a.road_through_settlements:
                sys.exit('--road-gate-join lays the roads again after 4g: give --road-through-settlements too')
            native_ground.GATE_JOIN[0] = 1
            print('road paint: roads joined to the settlements\' own ways at their own ground\'s edge; none laid on a settlement\'s own '
                  'ground (--road-gate-join)')
        if a.track_two_lines:
            if not a.road_paint_tiers:
                sys.exit('--track-two-lines sets the --road-paint-tiers ways: give both')
            native_ground.WAYS.update(native_ground.WAYS_TWO_LINES)
            print(f"road paint: tracks light ({native_ground.WAYS_TWO_LINES['track'][1]:g}) for their grass crown between the wheel lines (--track-two-lines)")
        native_ground.BANK_EDGE[0] = bool(a.bank_edge)
        if a.bank_edge:
            import countryside as cs_bank_
            cs_bank_.BANK_CLUSTERS[0] = True
            print(f'native ground: river banks (--bank-edge): a wet band {native_ground.BANK_BAND:g} m from the water plane\'s edge in the node\'s '
                  f'own mud / stony grass / soil, reed beds on {native_ground.BANK_REED_SHARE:.0%} of the edge in long runs, stones in clusters '
                  f'(1 in {1 / cs_bank_.BANK_CLUSTER_P:.0f} bank steps) instead of the 12 m rhythm; off fords, bridges and settlements')
        native_ground.NEVER_BARE_OUTSKIRTS[0] = bool(a.never_bare_outskirts and a.ground_never_bare > 0 and a.palette_core_slots)
        if a.never_bare_outskirts:
            print('native ground: never-bare\'s grass and the roads\' rough verge on the settlements\' own ground past their cores, off the '
                  'towns\' own paths, paving, fields and yards (--never-bare-outskirts)'
                  + ('' if native_ground.NEVER_BARE_OUTSKIRTS[0] else ': NOT in force, it needs --ground-never-bare and --palette-core-slots'))
        native_ground.ROAD_TREE_LINE[0] = bool(a.road_tree_line)
        native_ground.ROAD_OVER_OUTSKIRTS[0] = bool(a.road_over_outskirts and a.road_through_settlements and a.road_gate_join)
        if a.road_over_outskirts:
            print(f'road paint: our ways over the settlements\' outskirts past their cores (+{native_ground.OUTSKIRT_START:g} m, eased over '
                  f'{native_ground.OUTSKIRT_FADE:g} m) (--road-over-outskirts)'
                  + ('' if native_ground.ROAD_OVER_OUTSKIRTS[0] else ': NOT in force, it needs --road-through-settlements and --road-gate-join'))
        if a.road_tree_line:
            print(f'road paint: the Empire highways\' tree line, {native_ground.TREE_LINE_WIDTH:g} m bands {native_ground.TREE_LINE_OFF:g} m past '
                  f'the cleared corridor, broadleaf (umbrella pines on the Mediterranean stretches) (--road-tree-line)')
        native_ground.ROAD_READABLE[0] = bool(a.road_readable and a.road_paint_tiers)
        if a.road_readable:
            if native_ground.ROAD_READABLE[0]:
                native_ground.WAYS.update(native_ground.WAYS_READABLE)
            print('road paint: readable ways (--road-readable): ' + ', '.join(f'{k} {2 * v[0]:g} m at {v[1]:g}, margin to {2 * v[2]:g} m'
                                                                          for k, v in sorted(native_ground.WAYS_READABLE.items()))
                  + ('; the fringe on lanes and tracks too' if a.road_kit else '; no fringe (needs --road-kit)')
                  + ('' if native_ground.ROAD_READABLE[0] else ': NOT in force, it needs --road-paint-tiers'))
        native_ground.ROAD_EDGES[0] = bool(a.road_edges and a.road_paint_tiers and a.road_kit)
        if a.road_edges:
            if native_ground.ROAD_EDGES[0]:
                native_ground.WAYS.update(native_ground.WAYS_EDGES)
                native_ground.apply_road_edges()
            print('road paint: road edges (--road-edges): ' + ', '.join(f'{k} {2 * v[0]:g} m, margin to {2 * v[2]:g} m'
                                                                      for k, v in sorted(native_ground.WAYS_EDGES.items()))
                  + f'; junctions clean within {native_ground.JUNCTION_R:g} m of {native_ground.JUNCTION_ENDS}+ way ends; the fringe on '
                  f'{native_ground.EDGE_FRINGE_SHARE:.0%} of the edge, by region, x{native_ground.EDGE_SIZE:g}'
                  + ('' if native_ground.ROAD_EDGES[0] else ': NOT in force, it needs --road-paint-tiers and --road-kit'))
        native_ground.ROAD_SURFACE[0] = a.road_surface or None
        if a.road_surface_match_flags and ':' not in a.road_surface_match_flags:
            sys.exit('--road-surface-match-flags takes SCENE:LAYER, e.g. battle_terrain_005:default_2')
        native_ground.ROAD_SURFACE_MATCH[0] = a.road_surface_match_flags if a.road_surface else None
        if a.road_surface_match_flags:
            print(f'road paint: the --road-surface layer takes the blend flags of {a.road_surface_match_flags} ('
                  + ', '.join(native_ground.ROAD_SURFACE_FLAGS) + ') (--road-surface-match-flags)' + ('' if a.road_surface else ': NOT in force, it needs --road-surface'))
        native_ground.ROAD_EDGE_BREAK[0] = float(a.road_edge_break or 0.0)
        if a.road_edge_break:
            print(f'road paint: the roads\' soft edges broken by a ~4 m noise x {a.road_edge_break:g} (--road-edge-break)')
        if a.road_surface:
            if ':' not in a.road_surface:
                sys.exit('--road-surface takes SCENE:LAYER, e.g. battle_terrain_005:default_2')
            print(f'road paint: the road role\'s layer is {a.road_surface} (--road-surface)')
        if a.road_through_settlements:
            print(f'road paint: roads laid again over the settlements\' own ground, up to walled keeps at {native_ground.ROAD_KEEP_SHARE:g} '
                  'of the centre-to-gate way (--road-through-settlements)')
        native_ground.PAINT_NODE_KEYS[0] = 1 if a.paint_node_keys else 0
        if a.palette_own_rock:
            print(f'palette picks: settlements\' own rock first, up to {a.palette_own_rock} of 16 slots after the cores (from {a.palette_own_rock_min:g} of a node; --palette-own-rock)')
        native_ground.NO_ROAD_FOLD[0] = a.palette_no_road_fold
        if a.look_shine or a.hard_exact or a.palette_core_slots or a.palette_core_weight != 1.0 or a.palette_no_road_fold:
            print(f'palette picks: look shine {a.look_shine:g}, fields and roads exact {bool(a.hard_exact)}{" (one road material per diffuse)" if a.hard_exact == 2 else ""}, '
                  f'settlement cores first {a.palette_core_slots} of 16 slots (from {a.palette_core_min:g} of a node), core ground x{a.palette_core_weight:g}, '
                  f'other ground onto road textures {("allowed", "barred", "barred in a node, eased to in a band")[min(a.palette_no_road_fold, 2)]}')
        native_ground.SLOPE_CURVES.clear()
        if a.slope_curves:
            import json
            native_ground.SLOPE_CURVES.update(json.load(open(a.slope_curves, encoding='utf-8')))
            print(f'slope curves: {len(native_ground.SLOPE_CURVES)} slope-alpha extras sharpened ({a.slope_curves})')
        if a.ground_palettes and not a.stamp_all:
            raise SystemExit('--ground-palettes needs --stamp-all')
        palette_nodes = []
        if a.ground_palettes:
            spec_ = 'all' if a.ground_palettes == 'all' else a.ground_palettes
            a_, _, b_ = (f'0,0..{a.nodes - 1},{a.nodes - 1}' if spec_ == 'all' else spec_).partition('..')
            x0_, y0_ = (int(v) for v in a_.split(','))
            x1_, y1_ = (int(v) for v in (b_ or a_).split(','))
            palette_nodes = [(xx, yy) for yy in range(min(y0_, y1_), max(y0_, y1_) + 1) for xx in range(min(x0_, x1_), max(x0_, x1_) + 1)]
        xs, layer_names, kept, wn, phym_nodes, ground_report = native_ground.build_ground(
            M, modules, xs, H, sp, cx0, cy0, sea, a.nodes, node_size, wverts, VERTS, towns if a.bake_settlements else [],
            scene_obj_dirs, road_lines, ground_tiles, naval_world, transposed, slice_budget=a.slice_budget, flora_scale=a.flora_scale,
            road_segments=road_segments, map_scale=float(meta.get('scale', 50)), water_level=pw_,
            workers=a.ground_workers, tile_spacing=a.tile_spacing, previews=previews, preview_only=a.preview_only,
            far_budget=a.far_flora_budget, near_budget=0 if a.flora_stream else a.near_flora_budget,
            far_trees_only=a.far_budget_trees and a.flora_stream,
            stamp=native_ground.parse_stamp(a.stamp_pilot or ['town_V1:3000'], towns if a.bake_settlements else []),
            node_wverts=node_wverts or None, node_max_roles={k: a.node_max_layers for k in node_wverts} or None,
            level_budgets=({wverts: a.slice_budget, **{v: 2000 for v in set(node_wverts.values())}} if node_wverts else None),
            town_blades=not a.no_town_blades, tile_trees=bool(a.tile_trees and a.tile_flora), stamp_all=bool(a.stamp_all),
            stamp_forests=not a.stamp_all_no_forests, stamp_all_rock=a.stamp_all_rock, town_blades_all=a.town_blades_all,
            palette_nodes=palette_nodes, scene_name=a.scene_name)
        if a.preview_only:
            return
        slot = {n: k for k, n in enumerate(layer_names)}
        # The flora budget factors, for ground_stats (it compares patterns with the native scenes at native density).
        stream_file = os.path.join(M, f'native_flora_stream_{a.scene_name}.txt')
        if a.flora_stream:
            xs, cloned = native_ground.add_near_trees(xs, modules, ground_report['far']['factor'])
            if cloned:
                n_k = native_ground.write_near_kinds(modules, M, cloned)
                print(f'flora stream: near-tier trees and shrubs at native density: {n_k} cwe_near_ kinds ({", ".join(sorted(cloned))})')
            xs = far_grass_band(a, native_ground, modules, M, xs)
            # The layers whose flora is limited by the flora rect (not every mesh "tree" flagged): FloraStream rebuilds them.
            near = native_ground.stream_layers(modules, layer_names, xs)
            with open(stream_file, 'w') as fh:
                fh.write(f"layers={','.join(str(k) for k in near)}{NL}radius={a.flora_stream_radius:.0f}{NL}step={a.flora_stream_radius * 0.4:.0f}{NL}")
            print(f'flora stream: grass layers {near} rebuilt around the camera (radius {a.flora_stream_radius:.0f} m)')
        elif os.path.exists(stream_file):
            os.remove(stream_file)
        with open(os.path.join(M, f'native_flora_budget_{a.scene_name}.txt'), 'w') as fh:
            fh.write(f"near={ground_report['near']['factor']:.6f}{NL}far={ground_report['far']['factor']:.6f}{NL}"
                     + (f"far_trees_only=1{NL}" if a.far_budget_trees and a.flora_stream else ''))
        wnodes = [None] * (a.nodes * a.nodes)
        for (x, y), blk in wn.items():
            wnodes[index(x, y)] = blk
        del wn
    else:
        # Ground layers, continuous over the whole terrain: rock on steep slopes, gravel on beaches, forest (a flora layer,
        # so the engine plants trees) in noise patches on gentle ground, grass elsewhere. Slots follow the template's
        # <layer> order; 16 slots per node, each absent (u32 0) or u32 1 + PNG weight map.
        if ROAD_LAYER not in xs[xs.find('<layers'):xs.find('</layers>')]:
            # The road texture comes from battle_terrain_018's 'yol' (Turkish: road) layer, appended as a new slot.
            src = next(os.path.join(modules, m_, 'SceneObj', 'battle_terrain_018', 'scene.xscene') for m_ in ('SandBoxCore', 'SandBox')
                       if os.path.exists(os.path.join(modules, m_, 'SceneObj', 'battle_terrain_018', 'scene.xscene')))
            sx_ = open(src, encoding='utf-8').read()
            block = re.search(r'\t*<layer name="%s">.*?</layer>\n' % ROAD_LAYER, sx_, re.S).group(0)
            # The road material takes the slot of the template's 'grass_stone' (only ever used for beaches); slot 0 stays
            # grass. (Roads are dressed with dirt meshes at runtime -- RoadStreamer -- which show whatever the layers do.)
            m_ = re.search(r'\t*<layer name="%s">.*?</layer>\n' % REPLACED_LAYER, xs, re.S)
            xs = xs[:m_.start()] + block + xs[m_.end():]
        # Quick win (NATIVE_GROUND_DESIGN.md section 4, legacy mode): slot 0 grows its flora everywhere whatever its
        # weight (the large grass blade over all land, beaches and sea floor too), so its meshes go; the grass comes from
        # a patchy native-like meadow layer instead (battle_terrain_021 'fora'), none on beaches or the sea floor.
        xs = strip_slot0_meshes(xs)
        xs = add_meadow_layer(xs, modules)
        layer_names = re.findall(r'<layer name="([^"]+)">', xs[xs.find('<layers'):xs.find('</layers>')])
        slot = {n: k for k, n in enumerate(layer_names)}
        slope = np.degrees(np.arctan(np.hypot(gxw, gyw)))
        rock = np.clip((slope - 24.0) / 14.0, 0, 1)
        beach = np.clip(1.0 - (H - sea) / 3.0, 0, 1) * (1 - rock)
        rng_x, rng_y = np.meshgrid(cx0 + coords, cy0 + coords)
        patch = np.sin(rng_x / 157.0) * np.cos(rng_y / 211.0) + 0.6 * np.sin((rng_x + rng_y) / 97.0) + 0.4 * np.cos((rng_x - 2 * rng_y) / 61.0)
        forest = np.clip((patch - 0.55) / 0.5, 0, 1) * (1 - rock) * (1 - beach) * (H > sea + 2)
        town_mask = np.zeros_like(H, dtype=bool)
        for t in towns:
            town_mask |= np.hypot(rng_x - t.world[0], rng_y - t.world[1]) < getattr(t, 'outer', t.radius) + getattr(t, 'blend', a.settlement_blend)
        forest = forest * (1 - R) * ~town_mask        # the forest layer plants trees: none in settlements or on roads
        # Each layer gives way where a road runs (roads are also dressed with dirt meshes at runtime: RoadStreamer).
        maps = {'grass': (1 - rock) * (1 - R), 'rock_k': rock * (1 - R), 'forest': forest, ROAD_LAYER: R}
        if MEADOW_LAYER in slot:
            maps[MEADOW_LAYER] = ((1 - rock) * (1 - R) * (1 - beach) * (H > sea + 2) * ~town_mask).astype(np.float32)
        if 'water' in meta:
            # Sea floor: bare rock, no grass growing under the water.
            wet = (H < sea - 1.0).astype(np.float32)
            maps['grass'] = maps['grass'] * (1 - wet)
            if MEADOW_LAYER in maps:
                maps[MEADOW_LAYER] = maps[MEADOW_LAYER] * (1 - wet)
            maps['rock_k'] = np.maximum(maps['rock_k'], wet * (1 - R))
        if towns and a.bake_settlements:
            # Each settlement's own ground (mud, paths, cobbles...) painted under it, eased into the world's layers.
            import ground_layers
            xs, layer_names = ground_layers.apply(xs, maps, layer_names, towns, scene_obj_dirs, rng_x, rng_y,
                                                  tiles=tiles, tile_spacing=a.tile_spacing, module_dir=M, road=R,
                                                  wet=(H < sea - 1.0) if 'water' in meta else None)
            slot = {n: k for k, n in enumerate(layer_names)}
        print('ground layers: ' + ', '.join(f'{n}->slot {slot.get(n)} ({float(maps[n].mean()) * 100:.0f}%)' for n in maps))
        # Layers per node: the engine keeps every node's weight masks in ONE D3D11 texture array (one slice per node and
        # used layer, at most 2048 slices), so a large terrain must cap them: each node keeps its --max-layers strongest
        # layers, renormalised so the ground stays fully covered.
        kept = {}
        for y in range(a.nodes):
            for x in range(a.nodes):
                sl = (slice(y * (VERTS - 1), y * (VERTS - 1) + VERTS), slice(x * (VERTS - 1), x * (VERTS - 1) + VERTS))
                used = [n for n in maps if n in slot and maps[n][sl].max() > 0.002]
                if a.max_layers and len(used) > a.max_layers:
                    used = sorted(used, key=lambda n: -float(maps[n][sl].sum()))[:a.max_layers]
                kept[(x, y)] = set(used)
        if a.max_layers:
            print(f'layers per node capped at {a.max_layers}: {sum(len(v) for v in kept.values())} weight slices (engine limit 2048)')
        wnodes = [None] * (a.nodes * a.nodes)
        for y in range(a.nodes):
            for x in range(a.nodes):
                sl = (slice(y * (VERTS - 1), y * (VERTS - 1) + VERTS), slice(x * (VERTS - 1), x * (VERTS - 1) + VERTS))
                block = bytearray()
                keep = kept[(x, y)]
                scale = None
                if a.max_layers:
                    tot = sum(maps[n][sl] for n in maps if n in slot)
                    part = sum(maps[n][sl] for n in keep) if keep else None
                    scale = np.where(part > 1e-4, tot / np.maximum(part, 1e-4), 1.0) if part is not None else None
                for k in range(16):
                    name = layer_names[k] if k < len(layer_names) else None
                    if name in keep:
                        wsrc = maps[name][sl] * scale if scale is not None else maps[name][sl]
                        wimg = np.clip(np.round(wsrc * 255), 0, 255).astype(np.uint8)
                        if wverts != VERTS:
                            # Weight maps at their own (lower) level: area-filtered so thin roads don't vanish.
                            wimg = np.array(Image.fromarray(wimg, mode='L').resize((wverts, wverts), Image.BOX))
                        if name == MEADOW_LAYER:
                            wimg = (wimg * meadow_patches(cx0 + x * node_size, cy0 + y * node_size, node_size, wimg.shape[0])).astype(np.uint8)
                        if transposed:
                            wimg = wimg.T   # same orientation as the height maps (vanilla: rock weights follow slope so)
                        block += struct.pack('<I', 1) + png_bytes(Image.fromarray(wimg, mode='L'))
                    else:
                        block += struct.pack('<I', 0)
                wnodes[index(x, y)] = bytes(block)
    T.lap('native ground')
    pnode = resample_phym(tpl['chunks']['PHYM']['nodes'][tnx * tny // 2], tverts, VERTS)
    total = a.nodes * a.nodes
    pnodes = [pnode] * total
    if phym_nodes:
        # Native ground: each vertex's physics material is its dominant textured layer (as in native scenes).
        tp_ = tpl['chunks']['PHYM']['nodes'][tnx * tny // 2]
        for (x, y), arr in phym_nodes.items():
            pnodes[index(x, y)] = phym_block(tp_, arr, VERTS)
        del phym_nodes
    # Per-node <nodes> entries in scene.xscene: without one, the engine renders/reads that node wrongly, and the
    # template's entries carry its own heights and resolution. heightmap_level = log2(verts - 1).
    level = int(round(np.log2(VERTS - 1)))
    # The coarsest LOD a node may drop to. The template's 2 (5 x 5 vertices) suits its 300 m nodes; on a 1700 m node it
    # makes 425 m triangles that span peak to peak across valleys -- terrain 'ribbons' arching through the sky.
    min_level = min(level, a.min_heightmap_level)
    node_xml = []
    snow = slot.get('snow_winter')
    for y in range(a.nodes):
        for x in range(a.nodes):
            sl = (slice(y * (VERTS - 1), y * (VERTS - 1) + VERTS), slice(x * (VERTS - 1), x * (VERTS - 1) + VERTS))
            h = H[sl]
            mask = 0
            for name in kept[(x, y)]:
                mask |= 1 << slot[name]
            mask = mask or 1   # a node with no layers compiles a terrain shader that divides by zero (open sea nodes)
            winter = mask | (1 << snow) if snow is not None else mask
            complexity = float(np.mean(np.hypot(gxw[sl], gyw[sl])))
            wl_ = node_level.get((x, y), wlevel)
            lv = ''.join(f'\n\t\t\t\t\t\t<variable layer="{k}" value="{wl_ if k < len(layer_names) else 0}"/>' for k in range(16))
            node_xml.append(
                f'\t\t\t<node idx="{x}" idy="{y}" occluders_enabled="true" layer_is_used_mask_summer="{mask}" '
                f'layer_is_used_mask_fall="{mask}" layer_is_used_mask_winter="{winter}" layer_is_used_mask_spring="{mask}" '
                f'layer_is_used_mask="true" height_complexity="{complexity:.3f}" min_height="{float(h.min()):.3f}" max_height="{float(h.max()):.3f}">\n'
                f'\t\t\t\t<texture_levels>\n'
                f'\t\t\t\t\t<variable name="heightmap_level" value="{level}"/>\n'
                f'\t\t\t\t\t<variable name="min_heightmap_level" value="{min_level}"/>\n'
                f'\t\t\t\t\t<variable name="normalmap_level" value="{normal_level.get((x, y), level)}"/>\n'
                f'\t\t\t\t\t<variable name="weightmap_levels">{lv}\n\t\t\t\t\t</variable>\n'
                f'\t\t\t\t</texture_levels>\n\t\t\t</node>')
    nodes_section = '<nodes>\n' + '\n'.join(node_xml) + '\n\t\t</nodes>'
    midx_side = a.nodes * a.midx_px   # vanilla: 256 px per node, whatever the node size
    full = Image.new('L', (midx_side, midx_side), 255)
    midx = png_bytes(full) * 4
    chunks = {
        'MIDX': {'version': tpl['chunks']['MIDX']['version'], 'data': midx},
        'HGHT': {'version': tpl['chunks']['HGHT']['version'], 'nodes': hght},
        'NRML': {'version': tpl['chunks']['NRML']['version'], 'nodes': nrml},
        'WGHT': {'version': tpl['chunks']['WGHT']['version'], 'nodes': wnodes},
        'PHYM': {'version': tpl['chunks']['PHYM']['version'], 'nodes': pnodes},
    }
    # The scene folder is staged beside SceneObj (where the game never takes it for a scene) and swapped in by rename
    # once complete: the deployed scene stays whole until then (an in-place rewrite left a half-written world when a
    # build failed or was stopped).
    out_final = os.path.join(M, 'SceneObj', a.scene_name)
    out = os.path.join(M, f'_staging_{a.scene_name}')
    if os.path.exists(out):
        shutil.rmtree(out)
    shutil.copytree(tdir, out)
    tb.write(os.path.join(out, 'terrain.bin'), tpl['version'], chunks)
    xs = re.sub(r'<scene name="[^"]+"', f'<scene name="{a.scene_name}"', xs, count=1)
    xs = re.sub(r'node_size="[\d.]+"', f'node_size="{node_size:.3f}"', xs, count=1)
    xs = re.sub(r'<nodes>.*?</nodes>', lambda _: nodes_section, xs, count=1, flags=re.S)
    xs = re.sub(r'node_dimension_x="\d+"', f'node_dimension_x="{a.nodes}"', xs, count=1)
    xs = re.sub(r'node_dimension_y="\d+"', f'node_dimension_y="{a.nodes}"', xs, count=1)
    xs = re.sub(r'(<terrain [^>]*?)min_height="[-\d.]+"', rf'\g<1>min_height="{hmin:.3f}"', xs, count=1)
    xs = re.sub(r'(<terrain [^>]*?)max_height="[-\d.]+"', rf'\g<1>max_height="{hmax:.3f}"', xs, count=1)
    # Sea level of the stitched world: campaign-map height 0.2 (the builder's --water) scaled like the terrain.
    sea = float(meta.get('water', 0.2)) * float(meta.get('vscale', 8)) - float(meta.get('base', 0)) - 0.3
    xs = re.sub(r'(<property name="water_level" value=")[-\d.]+', rf'\g<1>{sea:.3f}', xs, count=1)
    print(f'water level set to {sea:.2f} m')
    if 'water' in meta:
        # A world with a real sea (War Sails map): the template battle scene has its water switched off, so the sea
        # floor would lie dry under an invisible water level (underwater haze, harbours without water).
        xs = re.sub(r'(<property name="water_exists" value=")[^"]*', r'\g<1>true', xs, count=1)
        xs = re.sub(r'(<property name="water_material" value=")[^"]*', r'\g<1>wat_naval_sea_g', xs, count=1)
        print('sea switched on (wat_naval_sea_g)')
    if a.sea_strength is not None:
        # The sea's wave strength (the template's 5.0; the NavalDLC scenes with wat_naval_sea_g use 1.0 or 0.01, its ocean
        # scenes mostly 2.0): build 62's port quays, native-low for a calm harbour, stood in the waves.
        n_ = len(re.findall(r'<property name="water_strength" value="', xs))
        xs = re.sub(r'(<property name="water_strength" value=")[-\d.]+', rf'\g<1>{a.sea_strength:.3f}', xs, count=1)
        print(f'sea wave strength set to {a.sea_strength:g}' + ('' if n_ else ' (the template has no water_strength property: unchanged)'))
    xs = strip_template_entities(xs)
    # The template's horizon ring (<outer_mesh>, outer_mesh_forest, 2.5 km tall) wraps a 2 km battle map; stretched
    # round a 17 km world its rim arcs across the sky as green ribbons. The open world has real land to the horizon.
    xs = re.sub(r'(<variable name="outer_mesh_name" value=")[^"]*', r'\1', xs, count=1)
    # Spawn sets go to dry land in the middle of the terrain (the template's spawn may now be under the sea). The
    # set's formation spots lie up to ~300 m from its origin, so the origin needs land all round it: the nearest point
    # to the centre whose +-350 m square is all dry (an agent spawned off the navmesh, in the sea, costs a whole-world
    # nearest-face search -- half a minute on the 52 km map).
    sxl, syl = size / 2, size / 2
    k = max(1, int(350.0 / sp))
    dry_ = (H > sea + 3).astype(np.int32)
    ii = np.zeros((nv + 1, nv + 1), np.int32)
    ii[1:, 1:] = dry_.cumsum(0).cumsum(1)
    win = ii[2 * k + 1:, 2 * k + 1:] - ii[:-2 * k - 1, 2 * k + 1:] - ii[2 * k + 1:, :-2 * k - 1] + ii[:-2 * k - 1, :-2 * k - 1]
    ok = np.argwhere(win == (2 * k + 1) ** 2) + k        # centre cells whose whole square is dry
    del ii, win, dry_
    if len(ok):
        cy_, cx_ = ok[np.argmin(np.hypot(ok[:, 0] - nv / 2, ok[:, 1] - nv / 2))]
        sxl, syl = cx_ * sp, cy_ * sp
    elif H[int(syl / sp), int(sxl / sp)] <= sea + 1:
        land = np.argwhere(H > sea + 3)
        if len(land):
            cy_, cx_ = land[np.argmin(np.hypot(land[:, 0] - nv / 2, land[:, 1] - nv / 2))]
            sxl, syl = cx_ * sp, cy_ * sp
    sz = float(H[int(syl / sp), int(sxl / sp)]) + 1.0
    xs = re.sub(r'(<game_entity prefab="sp_(?:battle|duel)_set">\s*<transform position=")[^"]*', rf'\g<1>{sxl:.3f}, {syl:.3f}, {sz:.3f}', xs)
    print(f'spawn sets moved to ({sxl:.0f}, {syl:.0f}, {sz:.1f}) = world ({cx0 + sxl:.0f}, {cy0 + syl:.0f})')
    # With --flora-stream the load builds almost no grass (a 1 m rect at the corner); FloraStream moves the rect to the
    # camera and rebuilds the grass layers there.
    xs = fix_scene_extents(xs, size, H, sp, sxl, syl, flora_rect=(1.0, 1.0, 2.0, 2.0) if (a.flora_stream and ground_mode == 'native') else None)
    if towns and a.bake_settlements:
        import bake_entities
        # (R-132 M5: the same function seats the pieces in a plan, --stop-after-plan, so plan and build agree by construction;
        # it also lays the road kit's puddles, R-127 asset 4, on the same ground.)
        xs, fine_g, ground_t, water_t, wl_ = bake_pieces(a, xs, towns, tiles, scene_obj_dirs, M, H, sp, cx0, cy0, meta, sea,
                                                         locals().get('water_level'), river_water,
                                                         lg_run=locals().get('lg_run'), road_segments=locals().get('road_segments'),
                                                         lg_pieces=locals().get('lg_pieces'))
        if a.tile_flora and (ground_tiles or tiles):
            # The battle scenes' hand-placed flora (their flora.bin) inside the battle-stamp pilots (tile_flora.py,
            # BATTLE_STAMP_PILOT.md 1b); written as the scene's flora.bin below.
            # Seated as the tile props are (ground_t: the fine heights first, the coarse grid elsewhere): the TerrainLod ring
            # draws the fine heights near the player (terrain_ring=1 again after the one-node commit fix, S1 2026-10-26).
            import native_ground as ng_tf
            import tile_flora
            pil_ = ng_tf.parse_stamp(a.stamp_pilot or ['town_V1:3000'], towns)
            tile_flora_inst = []
            if not a.flora_cells_all:
                tile_flora_inst = tile_flora.plan(ground_tiles or tiles, pil_,
                                                  scene_obj_dirs, M, ground_t, towns, a.tile_spacing, (cx0, cy0),
                                                  min_ground=(sea + 0.3) if 'water' in meta else None, water_at=river_water)
                # ... and the settlements' own (their scene's flora.bin through their placement: Sargot's in-town grass and pines).
                tile_flora_inst += tile_flora.plan_settlements(towns, pil_, scene_obj_dirs, ground_t, (cx0, cy0), water_at=river_water,
                                                                min_ground=(sea + 0.3) if (a.flora_settlement_sea and 'water' in meta) else None)
            # Trees from the native tree LAYERS (the towns' unless --no-town-trees; the tiles' with --tile-trees), kept apart so
            # flora_notrees.bin can be written for the load test's A/B.
            tile_tree_inst = []
            if not a.no_town_trees:
                tile_tree_inst += tile_flora.plan_settlements(towns, pil_, scene_obj_dirs, ground_t, (cx0, cy0), water_at=river_water,
                                                                min_ground=(sea + 0.3) if (a.flora_settlement_sea and 'water' in meta) else None,
                                                              tree_layers='only')
            if a.tile_trees:
                tile_tree_inst += tile_flora.plan(ground_tiles or tiles, pil_, scene_obj_dirs, M, ground_t, towns, a.tile_spacing, (cx0, cy0),
                                                  min_ground=(sea + 0.3) if 'water' in meta else None, water_at=river_water, layer_trees=True)
            if a.flora_cells_all:
                # The map's hand-placed flora, seasons included, plus the pilots' tree layers: region files, not the scene xml.
                import flora_cells
                trees_c = tile_tree_inst
                if trees_c and a.tree_cap > 0:
                    trees_c, _ = tile_flora.cap_trees(trees_c, modules, node_size, a.tree_cap)
                hedge_rows_ = []
                if a.lane_hedges and road_segments:
                    # R-127 asset 6: the land-growth run's lane hedges as flora instances beside the tile trees (after the tree cap:
                    # a hedge is a row, thinning it by a node's count would cut holes in it). lane_hedge_rows: the plan's too (R-132).
                    hedge_rows_ = lane_hedge_rows(road_segments, ground_t, towns, cx0, cy0, sp, river_water, locals().get('lg_run'), locals().get('lg_pieces'),
                                                  locals().get('lg_graph_ways_') or (), hedge_sea(meta), ways_from=(M, a.scene_name))
                    trees_c = list(trees_c) + hedge_rows_
                if a.painter_trees_cells:
                    # R-137 Route A: the painter's tree layers as cell trees (fellable), scattered from the weights just written
                    # (the staged terrain.bin, the side masks), then the layers' tree meshes out of the scene (their ground kept).
                    import painter_trees
                    import time as time_pt
                    if not a.flora_trees_native:
                        raise SystemExit('--painter-trees-cells needs --flora-trees-native (else the trees become unturned meta meshes, D125)')
                    t_pt = time_pt.perf_counter()
                    pw_world = painter_trees.open_world(modules, xs, os.path.join(out, 'terrain.bin'),
                                                        os.path.join(M, f'terrain_flora_masks_{a.scene_name}.bin') if a.flora_side_masks else None,
                                                        cx0, cy0)
                    pt_a, pt_names, _, _ = painter_trees.world_scatter(M, a.scene_name, world=pw_world)
                    pt_inst = painter_trees.to_instances(pt_a, pt_names) if pt_a else []
                    trees_c = list(trees_c or []) + pt_inst
                    xs, pt_gone = painter_trees.strip_tree_meshes(xs, __import__("ground_stats").flora_kinds(modules))
                    print(f'painter trees as cells: {len(pt_inst)} trees, {pt_gone} tree meshes out of the layers '
                          f'({time_pt.perf_counter() - t_pt:.1f} s)')
                clear_roads = flora_road_clear(a, road_segments, ways_from=(M, a.scene_name, cx0, cy0, towns))
                wg_, ww_, share_ = None, None, None
                flora_cells.TREES_NATIVE[0] = a.flora_trees_native
                flora_cells.PIECE_ENTITIES[0] = a.flora_piece_entities
                if a.flora_cell_components > 0:
                    tile_flora.MAX_COMPONENTS = a.flora_cell_components
                if a.flora_workers > 1:
                    # The workers' twins of ground_t and river_water: the same arithmetic over the same grids, which they map
                    # from .npy files written here once (grid_samplers.py).
                    import grid_samplers
                    share_ = os.path.join(M, f'_flora_share_{a.scene_name}')
                    shutil.rmtree(share_, ignore_errors=True)
                    wg_ = grid_samplers.GroundT(fine_g, H, sp, cx0, cy0).share(share_)
                    if river_water is not None:
                        ww_ = (grid_samplers.FillWater(wl_fill_, wl_riv_, sp) if river_water_kind == 'fill'
                               else grid_samplers.PlannedWater(Wl, sp) if river_water_kind == 'planned' else None)
                        ww_ = ww_.share(share_) if ww_ is not None else None
                feet_ = flora_feet(a, M, locals().get('lg_run'), locals().get('lg_pieces'), wplan, cx0, cy0, hero_yards=locals().get('hy_'))
                flora_cells_left = flora_cells.build(M, a.scene_name, modules, ground_tiles or tiles, towns, scene_obj_dirs, ground_t, (cx0, cy0),
                                                     a.tile_spacing, min_ground=(sea + 0.3) if 'water' in meta else None, water_at=river_water,
                                                     extra=trees_c, grids=flora_grids_(sp, H, fine_g, river_water, river_water_kind, Wl, locals().get('wl_fill_'), locals().get('wl_riv_')),
                                                     roads=clear_roads, road_margin=a.flora_clear_roads or 0.0,
                                                     workers=a.flora_workers, worker_ground=wg_, worker_water=ww_,
                                                     footprints=feet_, footprint_margin=a.flora_footprint_margin,
                                                     settlement_min_ground=(sea + 0.3) if (a.flora_settlement_sea and 'water' in meta) else None)
                if share_:
                    shutil.rmtree(share_, ignore_errors=True)
                # R-132: the hedges' own positions, as the regions hold them (the same clears), so a plan's hedges can stand in for them
                shutil.rmtree(hedge_dir(M, a.scene_name), ignore_errors=True)
                if hedge_rows_:
                    os.makedirs(hedge_dir(M, a.scene_name))
                    ha_ = flora_cells.extra_records(hedge_rows_, flora_cells.Resolver(modules), modules, (cx0, cy0), roads=clear_roads,
                                                    road_margin=a.flora_clear_roads or 0.0, footprints=feet_, footprint_margin=a.flora_footprint_margin)
                    np.save(os.path.join(hedge_dir(M, a.scene_name), 'positions.npy'), ha_['p'].astype(np.float32))
                    print(f'lane hedges: {len(ha_)} of {len(hedge_rows_)} in the flora regions -> {hedge_dir(M, a.scene_name)}')
                tile_flora_inst, tile_tree_inst = flora_cells_left, []
                T.lap('flora cells')
            elif a.flora_cells:
                # The streamed flora cells (tile_flora.cells_xml): everything with a meta mesh becomes merged entities streamed
                # by distance; flora.bin keeps the rest. The tree cap applies first, as for flora.bin.
                trees_c = tile_tree_inst
                if trees_c and a.tree_cap > 0:
                    trees_c, _ = tile_flora.cap_trees(trees_c, modules, node_size, a.tree_cap)
                flora_cells_xml, flora_cells_left, fc_st = tile_flora.cells_xml(tile_flora_inst + trees_c, modules, (cx0, cy0))
                print(f'flora cells: {fc_st} (near cells of {tile_flora.CELL_NEAR:.0f} m, far cells of {tile_flora.CELL_FAR:.0f} m); '
                      f'{len(flora_cells_left)} instances without a meta mesh stay in flora.bin')
        # Distant stand-ins (the campaign map's model of each settlement, scaled up), shown while the settlement
        # itself is switched off beyond the draw distance.
        T.lap('props bake')
        import far_models
        models = far_models.map_models(modules, a.naval)
        ny_, nx_ = H.shape
        ground = lambda x, y: float(H[min(ny_ - 1, max(0, int(y / sp))), min(nx_ - 1, max(0, int(x / sp)))])
        far = [g for g in (far_models.far_group(t, models, float(meta.get('scale', 10)), cx0, cy0, ground) for t in towns if t.kind != 'hideout') if g]
        end = xs.rfind('</entities>')
        pilot_xml = ''
        if cs_plan:
            cs_groups, pc_ = countryside.xml(cs_plan, ground_t, sp, H, sea + 0.3 if 'water' in meta else -1e9, known=bake_entities.known_prefabs(M, a.naval))
            # (placed_gate.py reads it: a placing switch on whose pieces came out none stops the build)
            print('countryside pieces by tag: ' + ', '.join(f'{k} {v}' for k, v in sorted((pc_ or {}).items())))
            if a.hybrid:
                # The hybrid outskirts (hybrid_build.outskirts_xml): crofts round the village cores, crag rock round the
                # castles', in countryside's cells (streamed as its units).
                import hybrid_build
                hy_groups_, _ = hybrid_build.outskirts_xml(towns, cs_plan, ground_t, H, sp, cx0, cy0, sea + 0.3 if 'water' in meta else -1e9,
                                                           known=bake_entities.known_prefabs(M, a.naval))
                for k_, v_ in hy_groups_.items():
                    cs_groups.setdefault(k_, []).extend(v_)
                n_feat_ = hybrid_build.write_features(os.path.join(M, f'hybrid_features_{a.scene_name}.tsv'), towns, cs_plan, H, sp, cx0, cy0)
                print(f'hybrid: {n_feat_} feature rows -> hybrid_features_{a.scene_name}.tsv (the screenshot spots read them)')
            if a.hero_spots:
                # R-121 hero spots (hero_spots.py): ten hand-composed roadside scenes, native pieces, merged into the countryside cells.
                import hero_spots
                hero_groups_, hero_n_ = hero_spots.xml(hero_spots.read_spots(a.hero_spots), ground_t, cx0, cy0, sea + 0.3 if 'water' in meta else -1e9,
                                                       known=bake_entities.known_prefabs(M, a.naval), extent=(nx_ * sp, ny_ * sp))
                for k_, v_ in hero_groups_.items():
                    cs_groups.setdefault(k_, []).extend(v_)
                print(f'hero spots: {sum(len(v) for v in hero_groups_.values())} props from {a.hero_spots} ' +
                      ', '.join(f'{k} {v}' for k, v in sorted(hero_n_.items()) if k.startswith(('unknown', 'wet', 'outside'))))
            if locals().get('rk_place_'):
                # R-154 step 3: the road kits' native and composed pieces, named road_kit:<culture>:<role>:<n>[/<k>] for P8
                # (its own import and list: road_kit_hook_test holds every name read here bound on this block's path)
                import road_kit_place as rkp_x_
                rk_list_ = locals().get('rk_place_')
                rk_groups_, rk_n_ = rkp_x_.xml(rk_list_, ground_t, cx0, cy0, known=bake_entities.known_prefabs(M, a.naval), extent=(nx_ * sp, ny_ * sp))
                for k_, v_ in rk_groups_.items():
                    cs_groups.setdefault(k_, []).extend(v_)
                print(f'road kits: {sum(len(v) for v in rk_groups_.values())} entities in the countryside cells: '
                      + ', '.join(f'{k} {v}' for k, v in sorted(rk_n_.items())), flush=True)
            fx_kinds_ = [k_ for k_ in ('smoke', 'dust', 'mist') if getattr(a, 'window_' + k_)]
            if fx_kinds_:
                # R-121 window effects (window_fx.py, tools/design/WINDOW_FX.md): library particle prefabs on dry flat ground, off the
                # roads and the doors, in the countryside cells. Each switch is its own; off by default.
                import window_fx
                import hero_spots
                road_file_ = os.path.join(M, f'native_road_graph_{a.scene_name}.tsv')
                if not os.path.exists(road_file_):
                    raise SystemExit(f'window effects need {road_file_} (written by roads.py before the countryside step)')
                fx_towns_ = [window_fx.Town(t_.id, t_.kind, t_.world[0], t_.world[1], t_.radius, t_.gate_world[0], t_.gate_world[1]) for t_ in towns]
                fx_sea_ = sea + 0.3 if 'water' in meta else -1e9
                fx_box_ = (cx0, cy0, cx0 + nx_ * sp, cy0 + ny_ * sp)      # map metres
                fx_ps_ = window_fx.place(fx_kinds_, fx_box_, lambda x_, y_: ground_t(x_ - cx0, y_ - cy0), fx_sea_,
                                         window_fx.Roads(hero_spots.read_roads(road_file_)), fx_towns_)
                fx_groups_, fx_n_ = window_fx.xml(fx_ps_, ground_t, cx0, cy0, fx_sea_, known=bake_entities.known_prefabs(M, a.naval),
                                                  extent=(nx_ * sp, ny_ * sp))
                for k_, v_ in fx_groups_.items():
                    cs_groups.setdefault(k_, []).extend(v_)
                print(f'window effects ({", ".join(fx_kinds_)}): {len(fx_ps_)} placed, ' +
                      ', '.join(f'{k} {v}' for k, v in sorted(fx_n_.items())))
            pilot_xml = countryside.groups_xml(cs_groups)
            print(f'countryside: {sum(v for k, v in pc_.items() if not k.startswith("unknown"))} props ' +
                  ', '.join(f'{k} {v}' for k, v in sorted(pc_.items(), key=lambda kv: -kv[1])[:40]))
            countryside.budget_report(cs_groups)
            # The work sites for the towns lane's workers (Gameplay/Alive/WorkSites.cs), the signposts' destinations for
            # the gameplay side's lettering.
            ws_rows = countryside.worksite_rows(cs_plan, ground_t)
            if lg_nav_ is not None:
                # R-121 week 5: the furlongs' field and pasture rows after the sites' own (their numbers stay)
                vr_ = [q_['ring'] for q_ in (lg_pieces or {}).get('vine_plots', ()) if q_.get('ring')]
                lg_rows_, _ = lgw_.rows(dict(native_ground.LAND_GROWTH, vine_rings=vr_), lg_seeds_, H, sea + 0.3 if 'water' in meta else None, lg_nav_, ground_t,
                                        towns or [], road_segments, river_water, nq, kinds=lgw_.LAND_KINDS if a.land_growth_work_kinds else ())
                ws_rows = list(ws_rows) + lgw_.row_lines(lg_rows_)
                lg_nav_ = None
            if a.worksite_clear_pieces:
                # (S5 11-30, R-134's vc13 gate: olive site 17's spots under an lg farmhouse) every site's ring off the farm pieces
                # and our own buildings, turned, never moved or renumbered
                import worksite_clear
                import land_growth_build as lgb_wc_
                polys_wc_ = [lgb_wc_._piece_poly(pf_, x_, y_, yw_) for pf_, x_, y_, _z, yw_, _s in (lg_pieces or {}).get('placed', ())]
                polys_wc_ += [np.asarray(p_[1], np.float64) for p_ in ((locals().get('wplan') or {}).get('polys') or ())]
                ws_rows, _, _ = worksite_clear.clear(ws_rows, polys_wc_)
            with open(os.path.join(M, f'native_worksites_{a.scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
                fh.write('# kind x y z facing_deg village_id radius' + (' crop' if a.land_growth_work else '') + ' (countryside.py)' + NL + ''.join(r + NL for r in ws_rows))
            with open(os.path.join(M, f'native_signposts_{a.scene_name}.tsv'), 'w', encoding='utf-8', newline='') as fh:
                fh.write('# x y yaw_deg board...: settlement_id|name|distance_m|heading_deg (countryside.py)' + NL + ''.join(r + NL for r in countryside.signpost_rows(cs_plan)))
            print(f'countryside: {len(ws_rows)} work sites for WorkSites.cs, {len(cs_plan["signposts"])} signposts lettered in native_signposts_{a.scene_name}.tsv')
        if locals().get('flora_cells_xml'):
            pilot_xml = (pilot_xml + NL if pilot_xml else '') + flora_cells_xml
        if locals().get('rk_plan'):
            import rock_pilot
            rk_xml = rock_pilot.xml(rk_plan, ground_t, known=bake_entities.known_prefabs(M, a.naval) | bake_entities.own_prefabs(M))
            pilot_xml = (pilot_xml + NL if pilot_xml else '') + rk_xml
        if locals().get('cities'):
            # The cities' districts (city_build.xml): cells in each town's frame, streamed by stream_settlements (city_<town>_<ix>_<iy>).
            city_xml, _ = city_build.xml(cities, ground_t, cx0, cy0, M, a.scene_name, scene_obj_dirs, known=bake_entities.known_prefabs(M, a.naval), naval=a.naval)
            pilot_xml = (pilot_xml + NL if pilot_xml else '') + city_xml
        if a.rivers and a.river_upland > 0 and locals().get('river_reaches'):
            # --river-upland: a row of native timber walls at each upland step (weirs.py), its crest at the fill's own water.
            import weirs
            wl_ = locals().get('water_level')

            def weir_level(x, y):
                if wl_ is None:
                    return float('nan')
                v_ = float(wl_[min(max(int(round(y / sp)), 0), H.shape[0] - 1), min(max(int(round(x / sp)), 0), H.shape[1] - 1)])
                return v_ if np.isfinite(v_) else float('nan')
            weir_pieces = weirs.place(river_reaches, rlines, weirs.dims(M),
                                      lambda ln, k: rivers.channel_width(ln['w'][k], rivers.point_water(ln, k, sea_w)[0], ln['wbt'][k] if 'wbt' in ln else None) / 2,
                                      weir_level, origin=(cx0, cy0))
            if weir_pieces:
                pilot_xml = (pilot_xml + NL if pilot_xml else '') + weirs.xml(weir_pieces)
        if lg_pieces and lg_pieces['placed']:
            pilot_xml = (pilot_xml + NL if pilot_xml else '') + lgb_.pieces_xml(lg_pieces, ground_t)   # R-122 farm pieces
        xs = xs[:end] + NL.join(far) + NL + (pilot_xml + NL if pilot_xml else '') + (rivers.planes_xml(river_planes) + NL if river_planes else '') +             (roadside_xml + NL if roadside_xml else '') + (bridges_mod.xml(bridge_pieces) + NL if bridge_pieces else '') +             (road_decals_xml + NL if road_decals_xml else '') + (wild_xml + NL if wild_xml else '') + (water_xml + NL if water_xml else '') + (falls_xml + NL if falls_xml else '') + xs[end:]
        print(f'far stand-ins: {len(far)} settlements')
        open(os.path.join(M, f'native_baked_{a.scene_name}.txt'), 'w').write('settlement entities are in the scene' + NL)
    elif os.path.exists(os.path.join(M, f'native_baked_{a.scene_name}.txt')):
        os.remove(os.path.join(M, f'native_baked_{a.scene_name}.txt'))
    # The navmesh, built and checked before the ground (above): into the scene folder written just now.
    shutil.move(nav_new, os.path.join(out, 'navmesh.bin'))
    if towns:
        write_settlement_props(M, a.scene_name, towns, cx0, cy0, size)
        add_scene_look(M, a.scene_name, towns, scene_obj_dirs)
    # Hand-placed template flora sits at the template's heights (floating trees): use an empty flora file instead.
    empty_flora = next((p for p in (os.path.join(modules, m, 'SceneObj', 'battle_terrain_003', 'flora.bin') for m in ('SandBoxCore', 'SandBox'))
                        if os.path.exists(p) and os.path.getsize(p) <= 16), None)
    if locals().get('tile_flora_inst'):
        import tile_flora
        trees_ = locals().get('tile_tree_inst') or []
        if (a.flora_cells or a.flora_cells_all) and locals().get('flora_cells_left') is not None:
            # (the streamed cells carry the rest)
            tile_flora_inst, trees_ = flora_cells_left, []
        if trees_ and a.tree_cap > 0:
            trees_, cut_ = tile_flora.cap_trees(trees_, modules, node_size, a.tree_cap)
            print(f'flora.bin: --tree-cap {a.tree_cap}: {cut_} tree-layer trees thinned out ({len(trees_)} kept)')
        tile_flora.write(os.path.join(out, 'flora.bin'), tile_flora_inst + trees_)
        print(f'flora.bin: {len(tile_flora_inst)} hand-placed instances and {len(trees_)} trees from native tree layers (--tile-flora)')
        print(tile_flora.tree_report(tile_flora_inst + trees_, modules, node_size))
        if trees_:
            # The load test's A/B (the engine's tree pass at load): the same file without the tree-layer trees.
            tile_flora.write(os.path.join(out, 'flora_notrees.bin'), tile_flora_inst)
            print('flora_notrees.bin: ' + tile_flora.tree_report(tile_flora_inst, modules, node_size))
    elif empty_flora:
        shutil.copy(empty_flora, os.path.join(out, 'flora.bin'))
    # Light (S2, 2026-10-24): the template enforced color_grade_empire_harsh world-wide over the culture curves' own
    # grade and started the fog at the camera; native settlement scenes enforce none and start it at 50 m (30 at
    # Epicrotea; the runtime blends each settlement's own over its ring).
    xs = re.sub(r'(<property name="enforced_color_grade" value=")[^"]*"', r'\1"', xs)
    xs = re.sub(r'(<property name="fog_start_distance" value=")[^"]*"', r'\g<1>50.000"', xs)
    if a.prt_pilot:
        # Baked GI pilot (S2, B4.4; tools/re/PRT_BAKED_GI.md): the settlement's own probe grid in world axes, written into
        # the staged scene folder (swapped in with the rest), plus the xscene's gi_data_exists and fallback probe.
        import prt_regrid
        xs = prt_regrid.install(out, xs, towns, a.prt_pilot.split(','), stl.variant_for, scene_obj_dirs=None,
                                frames_tsv=os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'pairs', 'frames.tsv'))
    open(os.path.join(out, 'scene.xscene'), 'w', encoding='utf-8').write(xs)
    if a.prt_pilot:
        # The tile store's geometry (light_tiles, Gameplay/World/ProbeTiles.cs), from the prop rows just written. Lighting only:
        # a failure here costs tiles their proxies, not the world.
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'baker'))
        try:
            import proxy_stage
            proxy_stage.build(M, a.scene_name)
        except Exception as e:
            print(f'prt proxies FAILED, light_tiles has no geometry: {type(e).__name__}: {e}')
    # The engine caches this scene's compiled terrain shaders (they bake in the layer materials) under ProgramData;
    # a stale cache keeps drawing the old layers, so it goes with every rebuild (recompiled on the next load).
    # The cache is per MODULE and scene: the module's test copies (CalradiaWorldEngineGameplay, ...Render2 and so on:
    # SceneObj symlinked to this module's) load this same scene under their own name, so every module's copy goes.
    # (2026-10-19: CalradiaWorldEngineGameplay kept shaders from the 10-14 palette and drew the countryside solid red.)
    troot = os.path.join(os.environ.get('PROGRAMDATA', 'C:/ProgramData'), 'Mount and Blade II Bannerlord', 'Shaders', 'TerrainShaders')
    for mod in (sorted(os.listdir(troot)) if os.path.isdir(troot) else []):
        tcache = os.path.join(troot, mod, a.scene_name)
        if os.path.isdir(tcache):
            shutil.rmtree(tcache, ignore_errors=True)
            print(f'cleared the terrain shader cache {tcache}' + (' (STILL THERE: in use?)' if os.path.isdir(tcache) else ''))
    # Same for the terrain shader header copied in with the template (it describes the template's layers).
    shutil.rmtree(os.path.join(out, 'ShaderCache'), ignore_errors=True)
    swap_scene(out, out_final, os.path.join(M, f'_old_{a.scene_name}'))
    out = out_final
    # Campaign <-> open world mapping for LivingWorld (scene = map * scale - cx0/cy0).
    with open(os.path.join(M, f'native_scene_map_{a.scene_name}.txt'), 'w') as fh:
        fh.write(f"scale={float(meta.get('scale', 10))}{NL}cx0={cx0:.3f}{NL}cy0={cy0:.3f}{NL}")
    if a.flora_stream:
        # FloraStream's flora_tree_budget: the near trees expected per km2 of each 256 m cell, from the world just written.
        import tree_budget_table
        tree_budget_table.append(M, a.scene_name)
    T.lap('far stand-ins and scene written')
    print(f'wrote {out}: {a.nodes}x{a.nodes} nodes = {size / 1000:.1f} km square, terrain.bin {os.path.getsize(os.path.join(out, "terrain.bin")) / 1e6:.1f} MB')
    if ground_mode == 'native' and not a.no_ground_stats:
        # The offline gate: the written ground, region by region, against the native scenes' (ground_stats.py).
        import ground_stats
        ground_stats.world_stats(M, a.scene_name)
    if a.sight_raster:
        run_sight_raster(M, a.scene_name)
        T.lap('sight map')
    if a.prt_pilot and not a.no_prt_store:
        # Native's probes for the other settlements (light_native_probes): the runtime refuses a store from another build. Lighting
        # only, as the proxies above: a failure costs those probes, not the world.
        try:
            import prt_native_stage
            prt_native_stage.build(M, a.scene_name)
        except Exception as e:
            print(f'prt native store FAILED, light_native_probes will find none for this build: {type(e).__name__}: {e}')
        T.lap('native probe store')
    if cx0 or cy0:
        # A window: the whole map's copied tables in the frame the game reads, then every point table checked (window_tables.py; the relay
        # 2026-11-22: three tables had been read 11-16 km off). With --land-growth only the sites the run has a reason for stay.
        import window_tables

        def g_wt_(x, y):
            j = min(max(x / sp, 0.0), H.shape[1] - 1.001); i = min(max(y / sp, 0.0), H.shape[0] - 1.001)
            return float(H[int(i), int(j)])
        ws_p_ = os.path.join(M, f'wilderness_sites_{a.scene_name}.tsv')
        keep_ = None
        if locals().get('lg_run') and os.path.exists(ws_p_):
            import wild_build as wb_t_
            keep_ = lgb_.site_reasons(wb_t_._read_sites(ws_p_), lg_run, cx0, cy0)
            print(f'window tables: the land run has a reason for {len(keep_)} of the earlier wilderness sites (' +
                  '; '.join(f'{i_}: {r_}' for i_, r_ in sorted(keep_.items())) + ')')
        if a.land_growth_places and locals().get('lg_run'):
            import land_growth_places as lgpl_
            fp_ = {}
            for s_ in (lg_pieces or {}).get('sites', ()) if locals().get('lg_pieces') else ():
                if s_.get('feature') is not None:
                    fp_[s_['feature']] = (s_['at'][0], s_['at'][1], sum(1 for q_ in lg_pieces['placed'] if q_[5] == s_['id']))
            lgpl_.finish(M, a.scene_name, lg_run['dir'], wplan['moved'], fp_, g_wt_)
        window_tables.finish(M, a.scene_name, cx0, cy0, size, keep=keep_, ground=g_wt_)
        # R-156 4b here, after native_settlements_<scene>.tsv (write_settlement_props, above) and the sites in window metres (finish):
        # at the terrain step a fresh scene had no settlements table yet (p17 12-02 21:05, FileNotFoundError at watch_sight.py:48)
        watch_sight_step(a, M, H, sp, cx0, cy0)
        bad_ = window_tables.check(M, a.scene_name, cx0, cy0, size, skip=window_tables.LATER)      # (the CLI check after the last step judges those)
        if bad_:
            raise SystemExit('window tables: the game would read ' + ', '.join(n_ for n_, _ in bad_) + ' in the wrong place (see above)')
    T.summary()


if __name__ == '__main__':
    main()
