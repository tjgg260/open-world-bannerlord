"""The cities stage of the world build (CITIES_1200.md 4.5 and 4.7; build_native_scene --cities all|<ids>). For every
town with a plan (tools/world/cities/<id>.json):

  prepare()   right after the settlements are loaded: the plan and its culture's block catalogue attached, the
              city's radius (st.city_radius) seen by relax() (villages and castles inside the outline move out, their
              offsets recorded as relax's always are), by the countryside (no fields or work sites inside) and by the
              tile relief (faded out over the city); the plan's digest added to the scene stamp, so every
              per-settlement build-cache product of that town follows a plan edit;
  layout()    once the roads, rivers, water and countryside are planned: the placer on the world's ground and water
              seen from the scene frame, the world's roads through the districts as streets. The town's own ground
              (outer_at_scene) stops short of the districts and the plan's streets: there the native roots are left out
              of the town's bake, and the fine heights and ground paint are the world's -- flattened under every block,
              house and garden (FLAT_IN, eased out over FLAT_RING);
  navmesh()   before the world navmesh's grid: the city navmesh (city_nav.py) replaces the town's own, and its radius
              becomes the city's while the world navmesh is built (the grid's hole and the bake's zipper at the city's
              edge); restore() puts the town's own radius back after the navmesh checks;
  xml()       after the props bake, on the final ground: one group per CELL m cell (cwe_cy_<id>_<ix>_<iy>, in the town's
              own frame), its blocks as group entities (position, turn) holding their native roots unchanged, then the
              fillers, villas, garden walls and landmarks. stream_settlements streams each cell as a unit (city_<town>_c<ix>_<iy>).
              The people side's files (CITIES_PEOPLE_CONTRACT.md): the blocks' spots (native_city_spots, appended
              to native_spots by settlement_spots.py with the district as a tenth column), the districts as discs
              and two lower-town house doors.
The runtime shows the cells with city_districts=1 (battle_settings), optionally only at city_districts_at=<ids>.
Nothing here edits a shared stage's code: the hooks are attributes on the city's settlement object.
"""
import hashlib
import math
import os
import re
import xml.etree.ElementTree as ET

import numpy as np

CELL = 128.0
FLAT_IN = 4.0       # m round a footprint flattened to its ground
FLAT_RING = 12.0    # m beyond that easing back to the world's ground
CLEAR_MARGIN = 6.0  # m round districts and the plan's streets: the town's own ground (and its roots) stop there
KEEP_MARGIN = 4.0   # m round the walled hull never cleared
ROAD_HALF = {1: 5.5, 2: 4.5, 3: 2.5}
NL = '\n'


def prepare(towns, scope, game_modules, module_dir, log=print):
    """Plans and catalogues onto the towns in scope ('all' or ids): {id: settlement} of the cities."""
    import city_plan as cp
    import city_blocks as cb
    import build_cache
    ids = cp.available() if scope == 'all' else [s.strip() for s in scope.split(',') if s.strip()]
    cities, cats = {}, {}
    code = build_cache.digest(build_cache.code_of('city_place.py', 'city_nav.py', 'city_blocks.py', 'city_build.py', 'city_extent.py'))
    for st in towns:
        if st.id not in ids or st.kind != 'town':
            continue
        plan = cp.load(st.id)
        if plan.get('scene') and plan['scene'] != st.scene:
            log(f'city {st.id}: plan drawn for scene {plan["scene"]}, the town uses {st.scene}: skipped')
            continue
        cu = plan['culture']
        if cu not in cats:
            cats[cu] = cb.catalogue(game_modules, module_dir, cu, log=lambda *a: None)
        _make_city(st)
        st.city = dict(plan=plan, blocks=cats[cu], blocks_by_id={b['id']: b for b in cats[cu]})
        st.city_radius = float(plan['radius'])
        st.scene_stamp = list(st.scene_stamp) + [('city_plan', plan['digest'], code)]
        cities[st.id] = st
    if cities:
        log(f'cities: {len(cities)} planned ({", ".join(sorted(cities))}); catalogues ' +
            ', '.join(f'{k} {len(v)} blocks' for k, v in cats.items()))
    missing = sorted(set(ids) - set(cities)) if scope != 'all' else []
    if missing:
        log(f'cities: no plan used for {", ".join(missing)} (no town of that id in this world, or its plan names another scene)')
    return cities


# --- the city's settlement object -------------------------------------------------------------------------------------

class _City:
    """Mixed into a city's settlement (settlements.Settlement keeps nav as a read-only property and its own ground as
    outer_at_scene): the city navmesh once built, and the own ground stopping short of the districts. Picklable (the
    ground painters get the settlements in worker processes): the plan, layout and navmesh stay behind."""

    @property
    def nav(self):
        m = self.__dict__.get('_city_nav')
        return m if m is not None else super().nav

    def outer_at_scene(self, sx, sy):
        base = super().outer_at_scene(sx, sy)
        depth_fn = self.__dict__.get('_city_depth')
        if depth_fn is None:
            return base
        sx_, sy_ = np.atleast_1d(np.asarray(sx, np.float64)), np.atleast_1d(np.asarray(sy, np.float64))
        depth = depth_fn(sx_.ravel(), sy_.ravel()).reshape(sx_.shape)
        d = np.hypot(sx_ - self.center[0], sy_ - self.center[1])
        # depth > 0: in the districts. The own ground then ends depth m before the point: the fine heights and the paint
        # ease to the world's over their own edge widths from the district's edge in, and the bake's _inside test fails
        # there, so the native root is left out.
        out = np.where(depth > 0, np.minimum(np.broadcast_to(base, d.shape), d - np.maximum(depth, 1e-3)), base)
        return out.reshape(np.shape(sx)) if np.ndim(sx) else float(out.ravel()[0])

    def __getstate__(self):
        return {k: v for k, v in self.__dict__.items() if k not in ('city', '_city_nav')}


class _Depth:
    """depth(x, y) (scene frame, arrays): how far inside the cleared region -- the districts grown by CLEAR_MARGIN and
    the plan's streets' corridors -- a point lies, in metres; 0 outside it or within keep (the walled hull)."""

    def __init__(self, keep, polys, lines):
        self.keep, self.polys, self.lines = keep, polys, lines
        allp = np.vstack(polys + [ln for ln, _ in lines]) if polys or lines else np.zeros((1, 2))
        pad = max([r for _, r in lines], default=0.0)
        self.lo, self.hi = allp.min(0) - pad, allp.max(0) + pad

    def __call__(self, x, y):
        import city_blocks as cb
        import city_place as cpl
        x = np.asarray(x, np.float64); y = np.asarray(y, np.float64)
        dep = np.zeros(x.shape)
        near = (x >= self.lo[0]) & (x <= self.hi[0]) & (y >= self.lo[1]) & (y <= self.hi[1])
        if not near.any():
            return dep
        xn, yn = x[near], y[near]
        pts = np.stack([xn, yn], -1)
        dn = np.zeros(xn.shape)
        for p in self.polys:
            ins = cb.point_in_poly(xn, yn, p)
            if ins.any():
                dn[ins] = np.maximum(dn[ins], cpl.poly_dist(pts[ins], np.vstack([p, p[:1]])))
        for ln, r in self.lines:
            dn = np.maximum(dn, r - cpl.poly_dist(pts, ln))
        dn[cb.point_in_poly(xn, yn, self.keep)] = 0.0
        dep[near] = np.clip(dn, 0.0, None)
        return dep


import settlements as _stl  # noqa: E402


class CitySettlement(_City, _stl.Settlement):
    """A town with a city plan (importable by name: pickles to the ground painters' workers)."""


def _make_city(st):
    if isinstance(st, _City):
        return
    if type(st) is _stl.Settlement:
        st.__class__ = CitySettlement
    else:
        st.__class__ = type('City' + type(st).__name__, (_City, type(st)), {})


def _sampler(H, sp):
    def f(x, y):
        x = np.asarray(x, np.float64); y = np.asarray(y, np.float64)
        j = np.clip(x / sp, 0.0, H.shape[1] - 1.001); i = np.clip(y / sp, 0.0, H.shape[0] - 1.001)
        j0, i0 = j.astype(int), i.astype(int); tj, ti = j - j0, i - i0
        return (H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti
    return f


def _wet_fn(H, sp, sea, water_level, hs):
    def wet(gx, gy):
        g = hs(gx, gy)
        out = np.asarray(g < sea + 0.3)
        if water_level is not None:
            i = np.clip(np.round(np.asarray(gy) / sp).astype(int), 0, H.shape[0] - 1)
            j = np.clip(np.round(np.asarray(gx) / sp).astype(int), 0, H.shape[1] - 1)
            wl = water_level[i, j]
            out = out | (np.isfinite(wl) & (g < wl - 0.05))
        return out
    return wet


class _ReliefView:
    def __init__(self, t):
        self.id, self.world, self.radius = t.id, t.world, float(t.radius)
        self.outer = max(float(getattr(t, 'outer', t.radius)), float(getattr(t, 'city_radius', 0.0) or 0.0))
        self.blend = float(getattr(t, 'blend', 60.0))


def relief_view(towns):
    """The settlements as tile_relief.stage sees them: a city's own ground reaches its whole radius (no battle-tile relief
    under its districts; the stage's code, and so its cache, unchanged)."""
    return [(_ReliefView(t) if getattr(t, 'city_radius', None) else t) for t in towns or []]


# --- layout: after roads, rivers, water and countryside are planned ---------------------------------------------------

def layout(cities, H, sp, cx0, cy0, sea, water_level=None, road_segments=(), log=print):
    """Places every city on the world's ground (H as it stands) and flattens H under it; installs the cleared region."""
    import city_place as cpl
    import city_extent as ce
    import city_blocks as cb
    hs = _sampler(H, sp)
    wet_g = _wet_fn(H, sp, sea, water_level, hs)
    for sid, st in sorted(cities.items()):
        plan = st.city['plan']
        w = ce.walled(st)
        if w is None:
            log(f'city {sid}: no walled interior: skipped')
            st.city = None
            continue

        def land(x, y, st=st):
            wx, wy = st.to_world(np.array([x]), np.array([y]))
            gx, gy = wx - cx0, wy - cy0
            return float(hs(gx, gy)[0]) - st.dz, bool(wet_g(gx, gy)[0])
        roads = []
        for s in road_segments or ():
            p = np.asarray(s['pts'], np.float64)
            if len(p) < 2 or np.hypot(p[:, 0] + cx0 - st.world[0], p[:, 1] + cy0 - st.world[1]).min() > plan['radius'] + 50:
                continue
            sx, sy = st.to_scene(p[:, 0] + cx0, p[:, 1] + cy0)
            roads.append((np.stack([sx, sy], -1), 2 * ROAD_HALF.get(s.get('tier', 2), 4.0)))
        L = cpl.layout(plan, st.city['blocks'], w[0], land, roads=roads, log=log)
        st.city['layout'] = L
        # The cleared region: the town's own ground stops short of it (outer_at_scene above).
        keep = cpl.grow(w[0], KEEP_MARGIN)
        polys = [cpl.grow(d['outline'], CLEAR_MARGIN) for d in plan['districts']]
        lines = [(ln, wd / 2 + CLEAR_MARGIN) for ln, wd, surface, _, _ in L.streets if surface != 'world_road']
        st._city_depth = _Depth(keep, polys, lines)
        # Flatten the coarse ground under each footprint, easing out over FLAT_RING.
        n_flat = 0
        feet = [(b['outline'], b['ground']) for b in L.blocks] + [(g['outline'], g['ground']) for g in L.gardens] + \
               [(s_['outline'], s_['ground']) for s_ in L.singles if 'outline' in s_]
        for poly, g in feet:
            wx, wy = st.to_world(poly[:, 0], poly[:, 1])
            wp = np.stack([wx - cx0, wy - cy0], -1)
            lo, hi = wp.min(0) - FLAT_IN - FLAT_RING, wp.max(0) + FLAT_IN + FLAT_RING
            i0, i1 = max(0, int(lo[1] / sp)), min(H.shape[0] - 1, int(hi[1] / sp) + 1)
            j0, j1 = max(0, int(lo[0] / sp)), min(H.shape[1] - 1, int(hi[0] / sp) + 1)
            if i1 <= i0 or j1 <= j0:
                continue
            gx, gy = np.meshgrid(np.arange(j0, j1 + 1) * sp, np.arange(i0, i1 + 1) * sp)
            inside = cb.point_in_poly(gx, gy, wp)
            d = np.where(inside, 0.0, cpl.poly_dist(np.stack([gx.ravel(), gy.ravel()], -1), np.vstack([wp, wp[:1]])).reshape(gx.shape))
            wgt = np.clip(1.0 - (d - FLAT_IN) / FLAT_RING, 0.0, 1.0)
            sub = H[i0:i1 + 1, j0:j1 + 1]
            sub[...] = sub * (1 - wgt) + (g + st.dz) * wgt
            n_flat += int((wgt > 0.999).sum())
        # The layout joins the scene stamp: the bake, navmesh and ground products of this town follow it.
        h = hashlib.sha1(repr([(b['block'], np.round(b['at'], 2).tolist(), round(b['rot'], 4), round(b['ground'], 2)) for b in L.blocks] +
                              [(s_['prefab'], np.round(s_['at'], 2).tolist(), round(s_['yaw'], 4)) for s_ in L.singles] +
                              [(np.round(g['at'], 2).tolist(), g['size']) for g in L.gardens]).encode()).hexdigest()
        st.scene_stamp = list(st.scene_stamp) + [('city_layout', h)]
        log(f'city {sid}: ground flattened at {n_flat} world vertices under {len(feet)} footprints')


# --- navmesh: before the world navmesh's grid ---------------------------------------------------------------------------

def navmesh(cities, H, sp, cx0, cy0, sea, water_level, nmg, log=print):
    """The city navmesh in place of each city's own; the city's radius for the world navmesh's hole."""
    import city_nav
    import city_place as cpl
    hs = _sampler(H, sp)
    wet_g = _wet_fn(H, sp, sea, water_level, hs)
    for sid, st in sorted(cities.items()):
        if not st.city or 'layout' not in st.city or st.nav is None:
            continue
        L = st.city['layout']

        def ground(x, y, st=st):
            wx, wy = st.to_world(np.asarray(x, np.float64), np.asarray(y, np.float64))
            return hs(wx - cx0, wy - cy0) - st.dz

        def wet(x, y, st=st):
            wx, wy = st.to_world(np.asarray(x, np.float64), np.asarray(y, np.float64))
            return wet_g(wx - cx0, wy - cy0)
        for b in L.blocks:   # each block's height on the final coarse ground, for its navmesh and its props
            sm = cpl.samples(b['outline'])
            b['z'] = float(np.median(ground(sm[:, 0], sm[:, 1])))
        m, stats = city_nav.build(st, L, ground, wet, float(st.city['plan']['radius']), st.city['blocks_by_id'], nmg, log=log)
        st.city['nav_stats'] = stats
        st._city_nav = m
        st.city['own_radius'] = float(st.radius)
        st.radius = float(st.city['plan']['radius'])
        if st.city['plan'].get('triumph'):
            st.city['triumph'] = triumph_route(st, m, st.city['plan']['triumph'], log=log)


def restore(cities):
    """The town's own radius back once the world navmesh is built and checked (the settlements index, the bake and the
    runtime read it as the town's)."""
    for st in cities.values():
        if st.city and 'own_radius' in st.city:
            st.radius = st.city.pop('own_radius')


# --- xml: after the props bake --------------------------------------------------------------------------------------------

def _rz(e):
    tr = e.find('transform')
    r = tr.get('rotation_euler') if tr is not None else None
    return float(r.split(',')[2]) if r else 0.0


def _tag(e, name):
    tags = e.find('tags')
    if tags is None:
        tags = ET.Element('tags')
        e.insert(0, tags)
    ET.SubElement(tags, 'tag', name=name)


def xml(cities, ground, cx0, cy0, module_dir, scene_name, scene_obj_dirs, known=None, naval=True, game_modules=None, log=print):
    """(scene xml of the city cells, counts). ground(x, y): the final ground at world scene coordinates (world less the
    origin). Writes the people side's files (CITIES_PEOPLE_CONTRACT.md) for the towns lane:
      native_city_spots_<scene>.tsv   the blocks' spots as native_spots rows with the district as a tenth column
                                      (settlement_spots.py appends them to native_spots_<scene>.tsv after the build);
      native_districts_<scene>.tsv    each district as a few discs, with its crowd weight and hours;
      native_house_doors_<scene>.tsv  house_2 / house_3 at the doors of two lower-town houses (main street, a lane)."""
    import bake_entities as be
    import settlements as stl
    import settlement_spots as sps
    import city_place as cpl
    defs = sps.prefab_defs(game_modules or os.path.dirname(os.path.abspath(module_dir)), naval)
    out, counts, spots, districts, doors = [], {}, [], [], []
    bits_of = {}
    for sid, st in sorted(cities.items()):
        if not st.city or 'layout' not in st.city:
            continue
        L, plan = st.city['layout'], st.city['plan']
        # Occlusion bodies native scenes use (bo_occ_<prefab>): one per block (the performance lane's contract).
        occ_known = {m.group(1) for b0 in st.city['blocks'] for t in b0['roots'] for m in OCC_ATTR.finditer(t)}
        c_, s_ = math.cos(st.theta), math.sin(st.theta)
        px = float(st.world[0]) - cx0 - (c_ * st.center[0] - s_ * st.center[1])
        py = float(st.world[1]) - cy0 - (s_ * st.center[0] + c_ * st.center[1])
        frame = f'<transform position="{px:.3f}, {py:.3f}, {st.dz:.3f}" rotation_euler="0.000, 0.000, {st.theta:.6f}"/>'

        def ws(x, y, st=st):
            """scene frame -> world scene coordinates"""
            wx, wy = st.to_world(np.asarray([x], np.float64), np.asarray([y], np.float64))
            return float(wx[0]) - cx0, float(wy[0]) - cy0

        def gz(x, y):
            return float(ground(*ws(x, y))) - st.dz
        cells = {}
        house_cands = []   # (district, block index, house scene xy, z, block nav tris in scene frame)
        for k, b in enumerate(L.blocks):
            src = st.city['blocks_by_id'][b['block']]
            if src['scene'] not in bits_of:
                bits_of[src['scene']] = be.scene_roots(src['scene'], scene_obj_dirs)[0]
            bits = bits_of[src['scene']]
            civ = stl.variant_filter(bits, stl.VARIANT) if bits else (lambda m: True)
            stats = {'bits': bits, 'gates': 0, 'nested_dropped': 0}
            sc = np.asarray(src['centre'], np.float64)
            z = b.get('z')
            if z is None:
                sm = cpl.samples(b['outline'])
                z = float(np.median([gz(x, y) for x, y in sm]))
            R = np.array([[math.cos(b['rot']), -math.sin(b['rot'])], [math.sin(b['rot']), math.cos(b['rot'])]])
            kids = []
            block_occ = any(OCC_ATTR.search(t) for t in src['roots'])
            for text, (x, y, zz) in zip(src['roots'], src['root_pos']):
                e = ET.fromstring(text)
                pf = e.get('prefab') or ''
                if known is not None and pf and pf not in known:
                    counts['unknown prefab'] = counts.get('unknown prefab', 0) + 1
                    continue
                tr = e.find('transform')
                if tr is None:
                    tr = ET.SubElement(e, 'transform')
                tr.set('position', f'{x - sc[0]:.3f}, {y - sc[1]:.3f}, {zz - src["ground"]:.3f}')
                be._clean(e, civ, stats)
                q = (np.array([x, y]) - sc) @ R.T + b['at']
                key = pf or e.get('name') or ''
                if not pf.startswith('sp_') and CLUTTER.search(key) and not KEEP_SHOWN.search(key):
                    _tag(e, 'cwe_clutter')
                    counts['clutter tagged'] = counts.get('clutter tagged', 0) + 1
                    if e.get('occlusion_body_name'):
                        del e.attrib['occlusion_body_name']   # no occluders on props
                        counts['prop occluders stripped'] = counts.get('prop occluders stripped', 0) + 1
                elif not block_occ and HOUSE_DOOR.match(key) and f'bo_occ_{pf}' in occ_known:
                    e.set('occlusion_body_name', f'bo_occ_{pf}')
                    block_occ = True
                    counts['block occluders added'] = counts.get('block occluders added', 0) + 1
                for x_ in e.iter():
                    x_.tail = None
                kids.append(ET.tostring(e, encoding='unicode'))
                if pf.startswith('sp_') and pf in defs:
                    # Its spots in world scene coordinates, as settlement_spots expands a prop row.
                    yaw = st.theta + b['rot'] + _rz(e)
                    cy_, sy_ = math.cos(yaw), math.sin(yaw)
                    wx, wy = ws(q[0], q[1])
                    found = []
                    sps.spots(defs[pf], [[cy_, -sy_, 0.0], [sy_, cy_, 0.0], [0.0, 0.0, 1.0]], [wx, wy, z + zz - src['ground'] + st.dz], found)
                    for (p, fw, tags, name) in found:
                        spots.append(TAB.join([sid, f'{p[0]:.3f}', f'{p[1]:.3f}', f'{p[2]:.3f}', f'{fw[0]:.3f}', f'{fw[1]:.3f}',
                                               ','.join(tags), pf, name, _district_id(b['district'])]))
                elif HOUSE_DOOR.match(key) and not FAKE_HOUSE.search(key):
                    house_cands.append((b['district'], k, q, z + zz - src['ground']))
            ent = (f'<game_entity name="cwe_cb_{k}" mobility="0"><transform position="{b["at"][0]:.3f}, {b["at"][1]:.3f}, {z:.3f}" '
                   f'rotation_euler="0.000, 0.000, {b["rot"]:.6f}"/><children>{"".join(kids)}</children></game_entity>')
            cells.setdefault((int(b['at'][0] // CELL), int(b['at'][1] // CELL)), []).append(ent)
            counts['block roots'] = counts.get('block roots', 0) + len(kids)
        singles = [(s_['prefab'], s_['at'][0], s_['at'][1], s_['yaw'], s_['kind'], s_.get('z')) for s_ in L.singles]
        for gd in L.gardens:
            singles += [(pf, x, y, yaw, 'garden wall', None) for pf, x, y, yaw in cpl.garden_pieces(gd)]
        for pf, x, y, yaw, kind, z_ in singles:
            if known is not None and pf not in known:
                counts['unknown prefab'] = counts.get('unknown prefab', 0) + 1
                continue
            ent = (f'<game_entity prefab="{pf}"><transform position="{x:.3f}, {y:.3f}, {(gz(x, y) if z_ is None else z_):.3f}" '
                   f'rotation_euler="0.000, 0.000, {yaw:.6f}"/></game_entity>')
            cells.setdefault((int(x // CELL), int(y // CELL)), []).append(ent)
            counts[kind] = counts.get(kind, 0) + 1
        for (ix, iy), ents in sorted(cells.items()):
            out.append(f'<game_entity name="cwe_cy_{sid}_c{ix}_{iy}" mobility="0">{frame}<children>{"".join(ents)}</children></game_entity>')
        counts['blocks'] = counts.get('blocks', 0) + len(L.blocks)
        counts['cells'] = counts.get('cells', 0) + len(cells)
        districts += _district_rows(sid, plan, ws)
        doors += _door_rows(sid, st, L, plan, house_cands, ws, gz, log=log)
        counts['house candidates'] = counts.get('house candidates', 0) + len(house_cands)
    _write(module_dir, f'native_city_spots_{scene_name}.tsv',
           '# settlement x y z facing_x facing_y tags prefab name district (city_build.py; settlement_spots.py appends these)', spots)
    _write(module_dir, f'native_districts_{scene_name}.tsv', '# settlement district kind cx cy radius density open_h close_h (city_build.py)', districts)
    _write(module_dir, f'native_house_doors_{scene_name}.tsv', '# settlement location x y z fx fy fz (city_build.py)', doors)
    triumph = []
    for sid, st in sorted(cities.items()):
        for k, (x, y, z, kind, half) in enumerate((st.city or {}).get('triumph') or []):
            wx, wy = st.to_world(np.array([x]), np.array([y]))
            triumph.append(TAB.join([sid, str(k), f'{float(wx[0]) - cx0:.2f}', f'{float(wy[0]) - cy0:.2f}', f'{z + st.dz:.2f}', kind] +
                                    ([f'{half:.1f}'] if half else [])))
    _write(module_dir, f'native_triumph_{scene_name}.tsv', '# settlement index x y z kind [half_width] (city_build.py: the plan\'s triumph '
           'route along the city navmesh)', triumph)
    counts.update(spots=len(spots), district_discs=len(districts), house_doors=len(doors), triumph_rows=len(triumph))
    log('cities: ' + ', '.join(f'{k} {v}' for k, v in sorted(counts.items())))
    return NL.join(out), counts


# Clutter the runtime hides beyond city_clutter_m (CityClutter.cs): stalls, sacks, barrels, carts, laundry, small decals.
CLUTTER = re.compile(r'barrel|crate|sack|basket|amphora|jar_|_jar|pot_|_pot|bucket|bottle|bowl|plate|cup_|vase|box_|_box|'
                     r'chest|cart|wheelbarrow|hay|straw|log_pile|wood_pile|firewood|laundry|cloth|rope|bench|stool|table|'
                     r'chair|fruit|vegetable|food|bread|fish_|meat|stall|shop_goods|goods|decal|garbage|rubble_small|'
                     r'pile|bag_|_bag|tool|anvil|grindstone|loom|trough|well_bucket', re.I)
KEEP_SHOWN = re.compile(r'house|wall|tower|roof|bridge|stair|floor|gate|arch|column|fountain|statue|tree|vine|light|torch|'
                        r'lamp|banner|flag|sign', re.I)
OCC_ATTR = re.compile(r'occlusion_body_name="(bo_occ_[^"]+)"')
HOUSE_DOOR = re.compile(r'^(?:empire_house_[a-d]|roman_houses_[a-c]|empire_village_house_[a-c])$')
FAKE_HOUSE = re.compile(r'fake|roof|bridge|tower|shed|storage|basement|bay_window', re.I)
DISC = 70.0          # m between district disc centres; each disc's radius covers its square
HOURS = {'harbour': (5, 21), 'forum': (6, 22)}
WEIGHT = {'forum': 2.0, 'gardens': 0.3, 'suburb': 0.6}
DOOR_SEARCH = 14.0   # m from a house's origin towards its street: the first walkable point is its door
TAB = '\t'


def _district_id(name):
    return re.sub(r'[^a-z0-9]+', '_', name.lower()).strip('_')


def _write(module_dir, name, header, rows):
    with open(os.path.join(module_dir, name), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(header + NL + ''.join(r + NL for r in rows))


def _district_rows(sid, plan, ws):
    """Each district as discs on a DISC m lattice inside it (radius covering the lattice square), world scene coordinates.
    density: the plan's crowd share per disc against the mean, times the kind's weight."""
    import city_blocks as cb
    by = (plan.get('crowd') or {}).get('by_district') or {}
    hours = (plan.get('crowd') or {}).get('hours') or (7, 19)
    per = []
    for d in plan.get('districts', []):
        o = d['outline']
        lo, hi = o.min(0), o.max(0)
        gx, gy = np.meshgrid(np.arange(lo[0] + DISC / 2, hi[0], DISC), np.arange(lo[1] + DISC / 2, hi[1], DISC))
        ins = cb.point_in_poly(gx, gy, o)
        pts = np.stack([gx[ins], gy[ins]], -1) if ins.any() else o.mean(0, keepdims=True)
        per.append((d, pts))
    total = sum(len(p) for _, p in per) or 1
    share = sum(float(by.get(d['name'], 1.0)) for d, _ in per) or 1.0
    rows = []
    for d, pts in per:
        w = float(by.get(d['name'], 1.0)) / share * total / max(1, len(pts)) * WEIGHT.get(d['kind'], 1.0)
        h0, h1 = HOURS.get(d['kind'], hours)
        for x, y in pts:
            wx, wy = ws(x, y)
            rows.append(TAB.join([sid, _district_id(d['name']), d['kind'], f'{wx:.1f}', f'{wy:.1f}', f'{DISC * 0.75:.0f}',
                                  f'{w:.2f}', str(int(h0)), str(int(h1))]))
    return rows


def _door_rows(sid, st, L, plan, cands, ws, gz, log=print):
    """house_2 at a lower-town house on the plan's widest street, house_3 at one on a lane (another street or a back
    row): the door is the first point from the house's origin towards its street that lies on the block's own walkable
    ground (its source navmesh), and forward points into the house (the street side is -forward, as the contract says)."""
    import city_nav
    import city_blocks as cb
    import city_place as cpl
    lower = [c for c in cands if c[0] == next((d['name'] for d in plan.get('districts', []) if d['kind'] == 'lower_town'), None)]
    streets = [(s['line'], float(s['width']), s.get('name', '')) for s in plan.get('streets', [])]
    if not lower or not streets:
        return []
    main = max(streets, key=lambda s: s[1])
    out, used = [], set()
    for loc, want_main in (('house_2', True), ('house_3', False)):
        best = None
        for dist_, k, q, zz in lower:
            if k in used:
                continue
            near = min(streets, key=lambda s: float(cpl.poly_dist(q[None], s[0])[0]))
            on_main = near is main and float(cpl.poly_dist(q[None], main[0])[0]) < main[1] / 2 + 25
            if on_main != want_main:
                continue
            dd = float(cpl.poly_dist(q[None], near[0])[0])
            if best is None or dd < best[0]:
                best = (dd, k, q, zz, near)
        if best is None:
            log(f'city {sid}: no lower-town house {"on the main street" if want_main else "on a lane"} for {loc}')
            continue
        _, k, q, zz, near = best
        b = L.blocks[k]
        src = st.city['blocks_by_id'][b['block']]
        sc = np.asarray(src['centre'], np.float64)
        R = np.array([[math.cos(b['rot']), -math.sin(b['rot'])], [math.sin(b['rot']), math.cos(b['rot'])]])
        tris = []
        for f in src['nav']:
            pts = np.asarray(f, np.float64)
            xy = (pts[:, :2] - sc) @ R.T + b['at']
            zs = pts[:, 2] - src['ground'] + b.get('z', b['ground'])
            P = [(float(xy[i, 0]), float(xy[i, 1]), float(zs[i])) for i in range(len(pts))]
            tris += [(P[0], P[i], P[i + 1]) for i in range(1, len(P) - 1)]
        # towards the street's nearest point
        line = near[0]
        seg = min(range(len(line) - 1), key=lambda i: float(cpl._seg_dist(q[None], line[i], line[i + 1])[0]))
        a_, b_ = line[seg], line[seg + 1]
        ab = b_ - a_
        t = float(np.clip(((q - a_) @ ab) / max(float(ab @ ab), 1e-9), 0, 1))
        to = a_ + t * ab - q
        n = float(np.hypot(*to)) or 1.0
        u = to / n
        steps = np.arange(0.5, DOOR_SEARCH, 0.5)
        P_ = q[None] + steps[:, None] * u[None]
        h = city_nav._tri_cover(P_[:, 0], P_[:, 1], tris)
        # walkable: on the block's own navmesh, or past the block's outline (the street: the district grid)
        out_b = ~cb.point_in_poly(P_[:, 0], P_[:, 1], b['outline'])
        hit = np.nonzero(np.isfinite(h) | out_b)[0]
        if not len(hit):
            log(f'city {sid}: {loc}: no walkable ground within {DOOR_SEARCH:g} m of the house towards its street')
            continue
        p = P_[hit[0]]
        hz = float(h[hit[0]]) if np.isfinite(h[hit[0]]) else gz(p[0], p[1])
        wx, wy = ws(p[0], p[1])
        fw = -u
        fwx, fwy = st.to_world(np.array([st.center[0] + fw[0]]), np.array([st.center[1] + fw[1]]))
        fwx, fwy = float(fwx[0]) - float(st.world[0]), float(fwy[0]) - float(st.world[1])
        out.append(TAB.join([sid, loc, f'{wx:.3f}', f'{wy:.3f}', f'{hz + st.dz:.3f}', f'{fwx:.4f}', f'{fwy:.4f}', '0.0000']))
        used.add(k)
    return out


ROUTE_TOLERANCE = 1.5   # m: the avenue's polyline simplified this far from the face path


def triumph_route(st, m, tr, log=print):
    """The plan's triumph avenue on the city navmesh (scene frame): from each of its route points to the next and on to
    the keep's door, the shortest way over the walkable faces (authored ids under 100 and the open gate passages),
    simplified to ROUTE_TOLERANCE m: [(x, y, z, kind, half_width)] -- the first row 'gate' with the half width, the
    route points their own kind (forum, stand, way), 'way' between, the last 'keep' (CITIES_PEOPLE_CONTRACT.md 4)."""
    import heapq
    passage = {a for a, _ in st.gate_ids}
    V = np.asarray(m.vertices, np.float64)
    ok = [f['ints'][2] < 100 or f['ints'][2] in passage for f in m.faces]
    cen = np.array([V[f['verts']].mean(0) for f in m.faces])
    by_edge = {}
    for k, f in enumerate(m.faces):
        if ok[k]:
            for e in f['edges']:
                by_edge.setdefault(e, []).append(k)
    adj = {}
    for fs in by_edge.values():
        for a in fs:
            adj.setdefault(a, set()).update(b for b in fs if b != a)
    idx = np.nonzero(ok)[0]

    def nearest(p):
        return int(idx[np.argmin(np.hypot(cen[idx, 0] - p[0], cen[idx, 1] - p[1]))])

    def path(a, b):
        dist, prev, seen = {a: 0.0}, {}, set()
        q = [(0.0, a)]
        goal = cen[b, :2]
        while q:
            _, u = heapq.heappop(q)
            if u in seen:
                continue
            if u == b:
                break
            seen.add(u)
            for v in adj.get(u, ()):
                nd = dist[u] + float(np.hypot(*(cen[v, :2] - cen[u, :2])))
                if nd < dist.get(v, np.inf):
                    dist[v], prev[v] = nd, u
                    heapq.heappush(q, (nd + float(np.hypot(*(cen[v, :2] - goal))), v))
        if b not in dist:
            return None
        out = [b]
        while out[-1] != a:
            out.append(prev[out[-1]])
        return out[::-1]

    def simplify(P):
        if len(P) < 3:
            return P
        a, b = P[0], P[-1]
        ab = b[:2] - a[:2]
        L2 = float(ab @ ab) or 1e-9
        t = np.clip(((P[:, :2] - a[:2]) @ ab) / L2, 0, 1)
        d = np.hypot(*(P[:, :2] - (a[:2] + t[:, None] * ab)).T)
        k = int(np.argmax(d))
        if d[k] <= ROUTE_TOLERANCE:
            return np.vstack([a, b])
        return np.vstack([simplify(P[:k + 1])[:-1], simplify(P[k:])])
    pts = [(np.asarray(r['at'], np.float64), r.get('kind', 'way')) for r in tr.get('route', [])]
    pts.append((np.asarray(tr['keep'], np.float64), 'keep'))
    if pts:
        pts[0] = (pts[0][0], 'gate')
    rows, length = [], 0.0
    half = float(tr.get('half_width', 0.0))
    for i in range(len(pts) - 1):
        a, b = nearest(pts[i][0]), nearest(pts[i + 1][0])
        fp = path(a, b)
        if fp is None:
            log(f'city {st.id}: triumph route: no way on the navmesh from {pts[i][0].round(0).tolist()} to {pts[i + 1][0].round(0).tolist()}')
            return []
        P = simplify(cen[fp])
        rows.append((float(pts[i][0][0]), float(pts[i][0][1]), float(cen[a, 2]), pts[i][1], half if i == 0 else 0.0))
        rows += [(float(x), float(y), float(z), 'way', 0.0) for x, y, z in P[1:-1]]
        length += float(np.hypot(*np.diff(P[:, :2], axis=0).T).sum())
    b = nearest(pts[-1][0])
    rows.append((float(pts[-1][0][0]), float(pts[-1][0][1]), float(cen[b, 2]), 'keep', 0.0))
    log(f'city {st.id}: triumph avenue {length:.0f} m in {len(rows)} rows ({sum(1 for r in rows if r[3] in ("forum", "stand"))} fora and stands)')
    return rows
