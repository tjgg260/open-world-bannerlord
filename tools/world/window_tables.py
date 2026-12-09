r"""Which frame each world table is in, for a window build (2026-11-22, the relay: the third fault of its kind -- water_field, wilderness_sites,
interiors_in_buildings: a table in MAP metres read by the game as SCENE metres, 11-16 km off, so nothing of it ever showed).

A window's scene is 0..size m; its corner in map metres is (cx0, cy0) (native_scene_map_<scene>.txt). On a whole map both frames are one.

- TABLES: every point table the game reads, the frame its READER asks in, and where the coordinates stand.
- finish(): the tables that are copied from the whole map (the builder or a script brings them over) put in their reader's frame, this window's
  rows only. A table already converted carries a "# frame scene" line and is left alone.
- check(): every table's coordinates against its frame, and each row that names a settlement against that settlement's own scene position:
  within the window and within its outer radius + 100 m. A fault stops the build.

    python -I window_tables.py check <module> <scene>                     the table (read only); exit 1 on a fault
    python -I window_tables.py finish <module> <scene> --out <dir>        the converted copies into dir (a check run leaves the module alone)
"""
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

FRAME = '# frame scene '
NEAR = 100.0        # m past a settlement's outer radius a point of it may stand
RIM = 200.0         # m past the window's edge a table's point may stand
SHARE = 0.9         # of a table's points that must be in its frame's rectangle

# name: (frame the game's reader asks in, where the coordinates are, the settlement's id column or None, the reader)
#   where: ('xy', cx, cy) two columns | ('rows', tag, cx, cy) rows whose first column is tag | ('list', col) "x,y x,y ..." | ('at', col) "id@x,y,.."
TABLES = {
    'native_settlements': ('scene', [('xy', 2, 3)], 0, 'NativeSettlementLoader, SettlementPresence'),
    'native_gates': ('scene', [('xy', 2, 3)], 0, 'PortQuays'),
    'native_spots': ('scene', [('xy', 1, 2)], 0, 'AliveSpots, SettlementPeople'),
    'native_workshops': ('scene', [('xy', 2, 3)], 0, 'WorkshopLook'),
    'native_alleys': ('scene', [('xy', 2, 3)], 0, 'WorldAlleys'),
    'native_worksites': ('scene', [('xy', 1, 2)], None, 'WorkSites, WorkshopLook'),
    'native_land_paths': ('scene', [('list', 4)], None, 'people plan'),
    'native_bridges': ('scene', [('xy', 1, 2), ('xy', 3, 4), ('xy', 5, 6)], None, 'bridge decks'),
    'native_offground': ('scene', [('xy', 2, 3)], None, 'MarchCampaign / AutoTestOutdoors'),
    'native_props': ('scene', [('xy', 2, 3)], None, 'HearthSmoke, PortAuditTest, NativeSettlementLoader'),
    'native_stream': ('scene', [('xy', 3, 4)], None, 'RoadStreamer'),
    'water_planes': ('scene', [('xy', 0, 1)], None, 'WorldWater, WaterStreamer'),
    'water_ribbons': ('scene', [('xy', 2, 3)], None, 'WaterRibbons'),
    'native_far_shells': ('scene', [('xy', 3, 4)], None, 'FarShells'),
    'native_interiors4': ('scene', [('rows', 'L', 7, 8)], 1, 'InteriorCatalog (the set in use; interiors2 / 3 are not read)'),
    'native_road_graph': ('map', [('list', 7)], None, 'RoadNetwork shifts it by the origin; AmbushSites does not (things-todo-wild)'),
    'native_road_nodes': ('map', [('xy', 2, 3)], None, 'RoadNetwork shifts it by the origin'),
    'wilderness_sites': ('scene', [('xy', 4, 5)], None, 'WildSites, Places, TavernLife'),
    'interiors_in_buildings': ('scene', [('xy', 2, 3)], 0, 'InBuildings'),
    'river_flood_planes': ('scene', [('xy', 0, 1)], None, 'RiverFloods'),
    'river_flood': ('scene', [('at', 7), ('at', 8)], None, 'RiverFloods'),
    'custom_assets': ('scene', [('xy', 1, 2)], None, 'CustomAssets, Places, RoadFerry'),
    'land_work': ('scene', [('xy', 3, 4)], None, 'WorkLife (field_work, pasture_flocks)'),
    'land_places': ('scene', [('xy', 2, 3)], None, 'LandPlaceTable (things-todo-wild)'),
    'native_ship_lanes': ('scene', [('rows', 'N', 2, 3)], None, 'RiverLanes'),
}
NUM = re.compile(r'^-?\d+(\.\d+)?$')


def to_scene(x, y, cx0, cy0):
    """Map metres to a window's scene metres (the game's)."""
    return x - cx0, y - cy0


def is_scene_file(path):
    """A table put in scene metres by finish() or wild_build (its first lines say so)."""
    with open(path, encoding='utf-8', errors='replace') as fh:
        for k, line in zip(range(4), fh):
            if line.startswith(FRAME):
                return True
    return False


def _points(c, where):
    for w in where:
        if w[0] == 'xy' or (w[0] == 'rows' and c and c[0] == w[1]):
            a, b = w[-2], w[-1]
            if len(c) > max(a, b) and NUM.match(c[a]) and NUM.match(c[b]):
                yield float(c[a]), float(c[b])
        elif w[0] in ('list', 'at') and len(c) > w[1]:
            v = c[w[1]]
            if w[0] == 'list':
                for m in re.findall(r'(-?\d+\.?\d*),(-?\d+\.?\d*)', v):
                    yield float(m[0]), float(m[1])
            else:
                for item in v.split(';'):
                    for m in re.findall(r'[@>](-?\d+\.?\d*),(-?\d+\.?\d*)', item):
                        yield float(m[0]), float(m[1])


def settlements(M, scene):
    """{id: (x, y, outer radius)} scene metres, from native_settlements."""
    out = {}
    p = os.path.join(M, f'native_settlements_{scene}.tsv')
    for l in open(p, encoding='utf-8'):
        c = l.rstrip('\n').split('\t')
        if len(c) > 7 and not l.startswith('#') and NUM.match(c[2]):
            out[c[0]] = (float(c[2]), float(c[3]), float(c[7]) if c[7] else 0.0)
    return out


# made or rewritten by a step after the builder (a copy of the whole map's may lie there until then): not judged inside the build
LATER = ('native_interiors4',)

# (D166, 2026-12-02) rooms the builder's own rooms table lacks, in map metres; finish() writes each window's extra table from it
EXTRA_MAP = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'rooms_extra', 'rooms_extra_map.tsv')


def _room_rows(path):
    """[(cells)] of a rooms table's data rows; [] when it is absent."""
    if not path or not os.path.exists(path):
        return []
    return [c for c in (l.rstrip('\n').split('\t') for l in open(path, encoding='utf-8', errors='replace') if not l.startswith('#') and l.strip())
            if len(c) >= 7 and NUM.match(c[2]) and NUM.match(c[3])]


def extra_rooms_due(M, scene, cx0, cy0, extra_map=EXTRA_MAP):
    """[(cells in scene metres)]: the extra rows this window must carry -- its settlements' rows of extra_map, within their outer radius
    + NEAR, that the world's own rooms table does not list (same settlement and location)."""
    sets = settlements(M, scene)
    own = {(c[0], c[1]) for c in _room_rows(os.path.join(M, f'interiors_in_buildings_{scene}.tsv'))}
    out = []
    for c in _room_rows(extra_map):
        if c[0] not in sets or (c[0], c[1]) in own:
            continue
        x, y = to_scene(float(c[2]), float(c[3]), cx0, cy0)
        if math.hypot(x - sets[c[0]][0], y - sets[c[0]][1]) < sets[c[0]][2] + NEAR:
            out.append([c[0], c[1], f'{x:.3f}', f'{y:.3f}'] + c[4:])
    return out


def check(M, scene, cx0, cy0, size, log=print, skip=(), extra_map=EXTRA_MAP):
    """[(table, what is wrong)]: coordinates out of the frame their reader asks in, a settlement's point away from it, and (D166) a room of
    extra_map this window's settlements should have that neither the own nor the extra rooms table lists."""
    inb = lambda x, y, r: -RIM < x < size + RIM and -RIM < y < size + RIM if r == 'scene' else cx0 - RIM < x < cx0 + size + RIM and cy0 - RIM < y < cy0 + size + RIM
    sets = settlements(M, scene)
    if not sets:
        return [('native_settlements', 'no settlement rows')]
    faults, done = [], 0
    for name, (frame, where, sid, reader) in TABLES.items():
        path = os.path.join(M, f'{name}_{scene}.tsv')
        if not os.path.exists(path) or name in skip:
            continue
        n = ok = 0
        far = []
        for l in open(path, encoding='utf-8', errors='replace'):
            if l.startswith('#') or not l.strip():
                continue
            c = l.rstrip('\n').split('\t')
            for x, y in _points(c, where):
                n += 1
                ok += inb(x, y, frame)
                if frame == 'scene' and sid is not None and len(c) > sid and c[sid] in sets:
                    sx, sy, r = sets[c[sid]]
                    if not inb(x, y, 'scene') or math.hypot(x - sx, y - sy) > r + NEAR:
                        far.append((c[sid], round(math.hypot(x - sx, y - sy))))
        done += 1
        if n and ok < SHARE * n:
            faults.append((name, f'{ok} of {n} coordinates are in {frame} metres (reader: {reader}); the table is in the other frame or of another world'))
        elif far:
            ids = sorted({f[0] for f in far})
            faults.append((name, f'{len(far)} rows of {len(ids)} settlements stand more than {NEAR:.0f} m past their settlement, e.g. {far[0][0]} {far[0][1]} m off (reader: {reader})'))
    # (D166) every room of extra_map due in this window is in the own or the extra rooms table (vc12-vc16 lost Sargot's tavern so)
    if 'interiors_in_buildings_extra' not in skip:
        have = {(c[0], c[1]) for c in _room_rows(os.path.join(M, f'interiors_in_buildings_extra_{scene}.tsv'))}
        lost = [f'{c[0]} {c[1]}' for c in extra_rooms_due(M, scene, cx0, cy0, extra_map) if (c[0], c[1]) not in have]
        if lost:
            faults.append(('interiors_in_buildings_extra', f'{len(lost)} room(s) of rooms_extra_map.tsv missing from the world: {", ".join(lost)} '
                                                           '(window_tables.finish writes them; reader: InBuildings with interiors_extra_rows)'))
    # the road tier raster (RoadNetwork.TierAt): 25 m cells of MAP metres; every road of the graph must lie on it
    png, gr = os.path.join(M, f'road_tier_{scene}.png'), os.path.join(M, f'native_road_graph_{scene}.tsv')
    if os.path.exists(png) and os.path.exists(gr):
        from PIL import Image
        img = Image.open(png)
        px, n, hit = img.load(), 0, 0
        for l in open(gr, encoding='utf-8'):
            c = l.rstrip('\n').split('\t')
            if len(c) > 7 and not l.startswith('#'):
                for p in c[7].split()[::8]:
                    x, y = (float(v) for v in p.split(',')[:2])
                    i, j = int(x / 25.0), int(y / 25.0)
                    n += 1
                    hit += any(0 <= i + a < img.width and 0 <= j + b < img.height and px[i + a, j + b] > 0 for a in (-1, 0, 1) for b in (-1, 0, 1))
        if n and hit < SHARE * n:
            faults.append(('road_tier', f'{hit} of {n} points of the road graph are roads on it (reader: RoadNetwork.TierAt, map metres): no road speed'))
    log(f'window tables: {done} of {len(TABLES)} tables checked, {len(faults)} fault(s)' + ''.join(f'; {n}: {w}' for n, w in faults))
    return faults


def finish(M, scene, cx0, cy0, size, out=None, sites=None, keep=None, ground=None, log=print, extra_map=EXTRA_MAP):
    """The whole-map copies in this window's frame, written back (to out, when given: a check run). sites: the window's wilderness rows as
    wild_build.window_sites gives them, or None for every row inside; keep: site ids to keep (None: all). A table already in scene
    metres is left alone. -> {table: rows written}."""
    import wild_build as wb
    out = out or M
    did = {}
    p = os.path.join(M, f'wilderness_sites_{scene}.tsv')
    if os.path.exists(p) and not is_scene_file(p):
        ss = sites if sites is not None else wb.window_sites(wb._read_sites(p), cx0, cy0, size)
        if keep is not None:
            ss = [s for s in ss if s['id'] in keep]
        wb.write_window_sites(os.path.join(out, f'wilderness_sites_{scene}.tsv'), ss, cx0, cy0, ground or (lambda x, y: 0.0))
        did['wilderness_sites'] = len(ss)
    p = os.path.join(M, f'interiors_in_buildings_{scene}.tsv')
    if os.path.exists(p) and not is_scene_file(p):
        sets = settlements(M, scene)
        lines = [l.rstrip('\n') for l in open(p, encoding='utf-8')]
        o = [f'{FRAME}{cx0:.3f} {cy0:.3f} (window_tables.py: scene metres; the whole map\'s is in map metres)']
        k = 0
        for l in lines:
            c = l.split('\t')
            if l.startswith('#') or len(c) < 7:
                o.append(l)
                continue
            x, y = to_scene(float(c[2]), float(c[3]), cx0, cy0)
            if c[0] in sets and math.hypot(x - sets[c[0]][0], y - sets[c[0]][1]) < sets[c[0]][2] + NEAR:
                c[2], c[3] = f'{x:.3f}', f'{y:.3f}'
                o.append('\t'.join(c))
                k += 1
        with open(os.path.join(out, f'interiors_in_buildings_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
            fh.write('\n'.join(o) + '\n')
        did['interiors_in_buildings'] = k
    # (D166) the extra rooms table, from EXTRA_MAP: written once (a file already in scene metres is left alone)
    p = os.path.join(M, f'interiors_in_buildings_extra_{scene}.tsv')
    if not (os.path.exists(p) and is_scene_file(p)):
        rows = extra_rooms_due(M, scene, cx0, cy0, extra_map)     # (the own table's room names; its frame does not matter)
        if rows:
            with open(os.path.join(out, f'interiors_in_buildings_extra_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
                fh.write(f'{FRAME}{cx0:.3f} {cy0:.3f} (window_tables.py from tools/world/rooms_extra/rooms_extra_map.tsv, D166)\n'
                         '# settlement\tlocation\tx\ty\tz\tyaw\tscale\tscene\n' + ''.join('\t'.join(r) + '\n' for r in rows))
            did['interiors_in_buildings_extra'] = len(rows)
    for k, v in did.items():
        log(f'window tables: {k} put in scene metres, {v} rows')
    return did


def scene_map(M, scene):
    """(cx0, cy0, size) of a built world, from its scene map and its fine heights' meta."""
    kv = dict(l.strip().split('=') for l in open(os.path.join(M, f'native_scene_map_{scene}.txt'), encoding='utf-8') if '=' in l)
    meta = os.path.join(M, f'terrain_fine_{scene}', 'meta.txt')
    if not os.path.exists(meta):
        raise SystemExit(f'window tables: no terrain_fine_{scene}/meta.txt, the world\'s size is unknown')
    f = dict(l.split(None, 1) for l in open(meta, encoding='utf-8') if len(l.split(None, 1)) == 2)
    return float(kv['cx0']), float(kv['cy0']), int(f['nodes']) * float(f['node_size'])


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('what', choices=('check', 'finish'))
    ap.add_argument('module')
    ap.add_argument('scene')
    ap.add_argument('--out', default=None)
    a = ap.parse_args()
    cx0, cy0, size = scene_map(a.module, a.scene)
    print(f'{a.scene}: corner ({cx0:.0f}, {cy0:.0f}), {size:.0f} m')
    if a.what == 'finish':
        finish(a.module, a.scene, cx0, cy0, size, out=a.out or a.module)
        return 0
    return 1 if check(a.module, a.scene, cx0, cy0, size) else 0


if __name__ == '__main__':
    sys.exit(main())
