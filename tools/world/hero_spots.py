r"""Hero spots (R-121 weeks 3-4, tools/design/HERO_SPOTS.md): ten hand-composed roadside scenes on Sargot's roads, native pieces only,
placed by eye on the real ground, baked into the world as countryside cells (streamed as its units). Behind the builder switch
--hero-spots FILE (off by default; the file is hero_spots_<world>.tsv, one row a spot).

A spot is a row: id, kind, x, y (MAP metres, as the tour lists: the anchor, on the verge), facing (compass degrees: where the scene looks,
toward its road), road (the native road graph edge it sits on, for the checks), side (L / R of the road's direction), branch, at (metres
along the branch from Sargot's gate, for the spacing), note. The scene is the kit of its kind (KITS), laid in the spot's frame (+x runs
AWAY from the road, so a piece at dx 9 stands 9 m behind the anchor; +y is the left of someone standing at the anchor looking away from the
road) on the final ground; every piece takes its own height, so nothing floats. Pieces whose prefab the game lacks are left out and counted (bake_entities.known_prefabs).

Checks (check_spot, run by the builder and by tools/world/test_hero_spots.py on the data file): the spot is 4-60 m from its road's
centre line, the ground under the kit is dry and under 9 degrees, no piece is within 3.5 m of the carriageway, the spots are 300-520 m
apart along their branch (neighbours within 150 m of each other are one scene), and no spot sits on a settlement's own ground.
"""
import math
import os

KITS_VERSION = 1

# Pieces: (prefab, dx, dy, yaw_deg, scale) in the spot frame (+x = away from the road, +y = left looking away; yaw relative to +x).
# Sizes (m, footprint x y / height) are from native_boxes_cwe_world.tsv; the gallows from its prefab (Native/Prefabs/archhitecture_aserai.xml: a platform
# of wooden_platform_c pieces x -4.6..5.2, y -1.4..1.7, a column and beam at 5.4 m, a barrel; its harvested box also holds the editor-only marker figure): bd_cartbroken_a 2.3 x 3.3, _b 2.1 x 2.7,
# _c 4.1 x 3.4, bd_plough_a 6.6 x 4.1, bd_hay_cart_a 4.3 x 2.4, bd_waterwell_a 2.6 x 2.7 / 4.3, bd_trough_a 2.6 x 0.9, hut_a 4.2 x 3.4,
# log_bench_pine_a 3.9 x 1.7, stone_pile_a 2.1 x 2.2 / 1.2, empire_statue_bust_place_a 2.1 x 0.9 / 3.4.
SIZES = {   # prefab: (width, depth, height) m
    'gallows': (10.5, 4.0, 7.0), 'bd_cartbroken_a': (2.3, 3.3, 2.8), 'bd_cartbroken_b': (2.1, 2.7, 1.6), 'bd_cartbroken_c': (4.1, 3.4, 2.1),
    'bd_cartbroken_d': (2.1, 3.1, 1.7), 'bd_cart_wheel_a': (0.6, 0.7, 1.5), 'bd_barrel_heap_a': (0.9, 0.7, 2.3), 'bd_plough_a': (7.4, 5.9, 2.0),
    'bd_plough_b': (4.0, 4.4, 1.9), 'bd_hay_cart_a': (4.3, 2.4, 2.2), 'bd_waterwell_a': (2.6, 2.7, 4.3), 'bd_trough_a': (2.6, 0.9, 1.5),
    'bd_bucket_a': (0.4, 0.4, 0.6), 'log_bench_pine_a': (3.9, 1.7, 0.7), 'vlandia_bench_a': (2.7, 0.7, 0.5), 'stone_pile_a': (2.1, 2.2, 1.2),
    'stone_pile_b': (1.0, 0.8, 0.6), 'hut_a': (4.2, 3.4, 6.3), 'bd_wood_heap_a': (1.5, 0.9, 1.1), 'bd_straw_c': (3.7, 1.8, 1.5),
    'stand_straw_a': (8.5, 9.4, 8.2), 'fire_stones_battania': (1.6, 1.7, 0.4), 'tents_pict_c': (3.5, 3.7, 2.9), 'bd_sack_a': (0.5, 0.8, 1.4),
    'bd_barrel_a': (0.4, 0.4, 1.2), 'bd_basket_a': (0.6, 0.6, 1.1), 'brushwood_a': (0.8, 2.8, 0.1), 'log_pine_a': (2.8, 1.0, 2.1),
    'empire_statue_bust_place_a': (1.4, 2.3, 3.4), 'fence_a': (4.2, 0.4, 2.5), 'clay_pot': (0.4, 0.3, 0.2), 'bd_log_and_axe': (1.3, 0.7, 1.1),
    'stone_pile_green_a': (0.7, 0.7, 0.4), 'bd_empty_sack': (0.3, 0.4, 0.7), 'bd_flag_1': (0.6, 0.6, 7.6),
    'pict_houses_m_burned': (12.9, 21.6, 11.3), 'european_castle_wall_a_damaged_heap_a': (4.1, 4.3, 2.6), 'burned_wood_a': (0.8, 0.8, 0.5),
    'burned_wood_b': (0.7, 0.7, 0.3), 'burned_wood_c': (0.5, 0.5, 0.2), 'stone_pile_c': (0.8, 0.8, 0.6), 'stone_pile_e': (1.3, 1.2, 1.0),
    'battania_stone_a': (1.0, 1.6, 3.4), 'forest_ruinous_tree_beech__broken_a': (0.4, 0.4, 2.6), 'brushwood_b': (1.4, 1.1, 0.1),
    'brushwood_c': (2.6, 1.8, 0.3), 'brushwood_d': (2.0, 1.9, 0.3), 'brushwood_e': (4.1, 2.5, 0.2), 'log_pine_b': (0.9, 1.0, 1.3),
    'burning_campfire': (0.5, 0.5, 12.0), 'burned_smoke_a': (0.5, 0.5, 14.0), 'burned_smoke_b': (0.5, 0.5, 14.0),
}
EFFECTS = {'burning_campfire', 'burned_smoke_a', 'burned_smoke_b'}   # particle emitters (flame / smoke): drawn as a thin column in the massing view
EMITTERS_SEEN = {'burning_campfire'}   # the emitters a tour has SEEN in a shot (N3's smoke, run 20261122_025708); burned_smoke_a/b never showed (b is level-3 only): not for a kit
OPEN_FRAME = {'gallows'}   # drawn as corner posts in the massing view: a frame, not a block
SMALL = 1.2        # m: a piece whose longer side is under this is decoration (it may rest against a bigger piece); bigger pieces must not overlap


KITS = {
    # The town's law at its gate: the gallows (empty: a notice, not a corpse), the boundary stone, a dead tree, the carter's wain.
    'gallows': [('gallows', 7.5, 0.0, 90, 1.0), ('battania_stone_a', 2.0, 8.0, 20, 1.0), ('stone_pile_b', 1.4, 7.2, 0, 1.0),
                ('forest_ruinous_tree_beech__broken_a', 7.0, -11.0, 40, 1.0), ('bd_cartbroken_d', 4.0, 12.5, 70, 1.0),
                ('brushwood_b', 9.0, 8.0, 100, 1.0), ('bd_barrel_heap_a', 12.0, -9.0, 0, 1.0)],
    # A wayside shrine at a lane's crossing: the carved cross-stone on a cairn (the Battanian knotwork slab: tour 20261122_025708 showed the Empire herm as a brick arch
    # and the slab as a high cross), the pilgrims' bench, offerings. Its carved face looks at the road (the slab's wide side is local y, its face normal local x).
    'shrine': [('battania_stone_a', 7.0, 0.0, 0, 1.0), ('stone_pile_a', 7.0, 2.6, 0, 1.0), ('stone_pile_b', 7.0, -2.4, 0, 1.0),
               ('log_bench_pine_a', 4.0, 5.0, 90, 1.0), ('clay_pot', 6.0, 0.9, 0, 1.0), ('clay_pot', 6.1, -0.8, 0, 1.0),
               ('bd_basket_a', 5.8, 1.6, 0, 1.0), ('brushwood_c', 9.0, -3.5, 60, 1.0), ('bd_flag_1', 8.5, -4.5, 0, 1.0)],
    # A plough left in the furrow: the plough, a dropped sack, the yoke's cart, a stack of straw: who left?
    'plough': [('bd_plough_a', 14.0, 0.0, 25, 1.0), ('bd_sack_a', 11.0, -3.5, 0, 1.0), ('bd_empty_sack', 12.0, 3.5, 30, 1.0),
               ('bd_hay_cart_a', 8.0, -8.0, 80, 1.0), ('bd_straw_c', 12.0, -8.5, 10, 1.0), ('bd_bucket_a', 13.5, 4.5, 0, 1.0)],
    # A charcoal burner's clamp at the wood's edge: the turf-covered mound (rocks and wood heaps), the hut, the barrows' logs.
    'charcoal': [('hut_a', 16.0, -4.0, 40, 1.0), ('bd_wood_heap_a', 8.0, 4.0, 0, 1.0), ('bd_wood_heap_a', 8.2, 5.6, 20, 1.0),
                 ('log_pine_a', 10.0, -2.0, 25, 1.0), ('log_pine_b', 11.5, 3.0, 80, 1.0), ('bd_log_and_axe', 12.0, 0.5, 10, 1.0),
                 ('stone_pile_a', 14.0, 5.0, 0, 1.0), ('stone_pile_green_a', 14.4, 7.4, 0, 1.0), ('burning_campfire', 18.0, 3.0, 0, 1.0), ('fire_stones_battania', 18.0, 3.0, 0, 1.0),
                 ('bd_barrel_a', 16.4, -0.5, 0, 1.0), ('bd_bucket_a', 17.2, 0.4, 0, 1.0)],
    # A cart that did not make it: the broken cart, a wheel in the ditch, spilled barrels and sacks, a hoof-churned verge.
    'brokencart': [('bd_cartbroken_a', 7.0, 0.0, 25, 1.0), ('bd_cart_wheel_a', 5.0, -3.0, 0, 1.0), ('bd_barrel_heap_a', 8.5, 3.2, 0, 1.0),
                   ('bd_barrel_a', 6.0, 3.6, 0, 1.0), ('bd_sack_a', 9.0, -2.4, 30, 1.0), ('bd_empty_sack', 5.4, 2.0, 120, 1.0),
                   ('bd_basket_a', 10.0, 1.0, 0, 1.0), ('brushwood_d', 11.0, -1.0, 80, 1.0)],
    # A shepherd's fold: the hut, the trough, the hurdles, the wood heap.
    'fold': [('hut_a', 14.0, 0.0, 90, 1.0), ('bd_trough_a', 9.0, -5.0, 0, 1.0), ('bd_wood_heap_a', 12.0, -6.5, 0, 1.0),
             ('fence_a', 8.0, 5.0, 0, 1.0), ('fence_a', 12.2, 5.0, 0, 1.0), ('fence_a', 16.4, 5.0, 0, 1.0), ('fence_a', 20.6, 5.0, 0, 1.0),
             ('fence_a', 23.2, 7.1, 90, 1.0), ('fence_a', 23.2, 11.3, 90, 1.0), ('bd_bucket_a', 10.0, -4.0, 0, 1.0), ('bd_sack_a', 15.0, -4.0, 20, 1.0)],
    # A farm the war passed over this week: the burned house, its hull still smoking, rubble, charred timber, a cart no one came back for.
    # Tour 20261122_025708: burned_smoke_a/b never showed (smoke_b is level-3 only), so the hull smokes with the camp's `burning_campfire` (its smoke read from 70 m);
    # the glowing burned_wood bits read as stray embers and the rubble heap as a pink gravel pile: both gone, a dead beech and spilled sacks say "raided" instead.
    'ruin': [('pict_houses_m_burned', 20.0, 0.0, 0, 1.0), ('burning_campfire', 20.0, 0.0, 0, 1.0),
             ('bd_cartbroken_b', 6.5, -8.0, 150, 1.0), ('forest_ruinous_tree_beech__broken_a', 9.0, 8.5, 40, 1.0),
             ('stone_pile_e', 9.0, -5.0, 0, 1.0), ('stone_pile_c', 10.5, 4.5, 0, 1.0), ('bd_barrel_a', 6.5, -5.5, 0, 1.0),
             ('bd_empty_sack', 7.5, 1.0, 70, 1.0), ('bd_basket_a', 8.2, 3.0, 0, 1.0), ('bd_barrel_heap_a', 12.0, -7.0, 0, 1.0),
             ('brushwood_e', 4.5, 2.0, 20, 1.0)],
    # A haywain at a field gate: the wain, a rick, the rake leaning (the haystack on its stand), a bench for the harvesters' bread.
    'haywain': [('bd_hay_cart_a', 7.0, 0.0, 90, 1.0), ('stand_straw_a', 17.0, -7.0, 0, 1.0), ('bd_straw_c', 9.0, -5.5, 40, 1.0),
                ('bd_straw_c', 10.0, 4.0, 120, 1.0), ('log_bench_pine_a', 5.0, 6.5, 90, 1.0), ('bd_basket_a', 5.4, 4.2, 0, 1.0),
                ('bd_bucket_a', 4.4, 4.6, 0, 1.0)],
    # The village's well: well, trough, buckets, a bench: where the day's talk happens.
    'well': [('bd_waterwell_a', 9.0, 0.0, 0, 1.0), ('bd_trough_a', 9.0, 4.6, 90, 1.0), ('bd_bucket_a', 7.4, -1.4, 0, 1.0),
             ('bd_bucket_a', 8.0, 1.6, 0, 1.0), ('vlandia_bench_a', 6.0, -4.5, 90, 1.0), ('bd_barrel_a', 11.6, -2.6, 0, 1.0),
             ('bd_basket_a', 11.4, 2.4, 0, 1.0)],
    # Pilgrims' fire at a crossroads: the hearth ring and its flame and smoke, logs for seats, a tent, bundles. (A fire to see from 300 m at night.)
    'camp': [('fire_stones_battania', 9.0, 0.0, 0, 1.0), ('burning_campfire', 9.0, 0.0, 0, 1.0), ('log_bench_pine_a', 9.0, 3.4, 90, 1.0), ('log_pine_a', 12.4, 0.0, 90, 1.0),
             ('log_pine_b', 9.0, -3.4, 0, 1.0), ('tents_pict_c', 14.0, 5.0, 220, 1.0), ('bd_sack_a', 12.0, 3.4, 0, 1.0),
             ('bd_wood_heap_a', 11.4, -3.6, 0, 1.0), ('bd_barrel_a', 13.0, -2.2, 0, 1.0)],
}
KIND_NEEDS = {'gallows': 'gate', 'shrine': 'crossing', 'plough': 'arable', 'charcoal': 'wood edge', 'brokencart': 'verge', 'fold': 'pasture',
              'ruin': 'rough', 'haywain': 'arable', 'well': 'village approach', 'camp': 'crossroads'}

MIN_OFF, MAX_OFF = 4.0, 60.0           # m from the road's centre line to the spot anchor
KEEP_OFF = 3.5                          # m: no piece closer than this to the carriageway centre (a T2 road is ~6 m wide)
MAX_SLOPE = 9.0                         # degrees under a big piece (a footprint over 3 m: hut, gallows, wall, cart, plough)
RELIEF_MAX, RELIEF_FROM = 2.0, 6.0        # m: the ground may rise or fall at most this much across a piece whose longer side is RELIEF_FROM m or more (a platform, a house)
MAX_SLOPE_SMALL = 12.0                  # degrees under a small piece (a log, a barrel, a stone): it sits on a slope
SPACING = (300.0, 520.0)                # m along the branch between neighbouring spots (the vision: 300-500 m)
ONE_SCENE = 150.0                       # m: spots this close are one scene
CELL = 512.0                            # countryside.CELL


class Spot:
    """One row of hero_spots_<world>.tsv."""
    __slots__ = ('id', 'kind', 'x', 'y', 'facing', 'road', 'side', 'note', 'branch', 'at', 'flip')

    def __init__(self, id, kind, x, y, facing, road, side, note='', branch='', at=0.0, flip=0):
        self.id, self.kind, self.x, self.y, self.facing, self.road, self.side, self.note = id, kind, float(x), float(y), float(facing), road, side, note
        self.branch, self.at, self.flip = branch, float(at), int(flip)


def read_spots(path):
    """[Spot] from the data file ('#' lines and the header skipped). Columns: id kind x y facing road side branch at flip note (flip 1 = the kit
    mirrored: a hand placer turns a scene over to fit the ground)."""
    out = []
    for ln in open(path, encoding='utf-8'):
        if ln.startswith('#') or not ln.strip():
            continue
        p = ln.rstrip('\n').split('\t')
        if p[0] == 'id':
            continue
        out.append(Spot(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[10] if len(p) > 10 else '', p[7], p[8] if len(p) > 8 and p[8] else 0.0,
                        p[9] if len(p) > 9 and p[9] else 0))
    return out


def layout(spot):
    """[(prefab, x, y, yaw_radians, scale, tag)] of a spot's kit in map metres: the kit's frame (+x away from the road) turned to the spot's
    facing + 180 (compass degrees: 0 = +y, 90 = +x; yaw is the engine's radians about up, 0 = +x)."""
    a = math.radians(90.0 - (spot.facing + 180.0))  # the kit's +x as a math angle (0 = +x, counter-clockwise)
    ca, sa = math.cos(a), math.sin(a)
    out = []
    for prefab, dx, dy, yaw_deg, scale in KITS[spot.kind]:
        if spot.flip:
            dy, yaw_deg = -dy, -yaw_deg
        x = spot.x + dx * ca - dy * sa
        y = spot.y + dx * sa + dy * ca
        out.append((prefab, x, y, a + math.radians(yaw_deg), scale, f'hero {spot.id} {spot.kind}'))
    return out


def footprint(prefab, x, y, yaw):
    """The four corners of a piece's footprint (rotated rectangle), map metres; a piece without a size is a 1 m square."""
    w, h = SIZES.get(prefab, (1.0, 1.0, 1.0))[:2]
    c, s = math.cos(yaw), math.sin(yaw)
    return [(x + (u * c - v * s), y + (u * s + v * c)) for u, v in ((-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2))]


def _axes(poly):
    out = []
    for i in range(4):
        ex, ey = poly[(i + 1) % 4][0] - poly[i][0], poly[(i + 1) % 4][1] - poly[i][1]
        n = math.hypot(ex, ey) or 1.0
        out.append((-ey / n, ex / n))
    return out


def rects_overlap(a, b, shrink=0.05):
    """Do two rotated rectangles (four corners each) overlap by more than `shrink` m? (separating axis; touching is not overlap)"""
    for ax, ay in _axes(a) + _axes(b):
        pa = [ax * x + ay * y for x, y in a]
        pb = [ax * x + ay * y for x, y in b]
        if max(pa) <= min(pb) + shrink or max(pb) <= min(pa) + shrink:
            return False
    return True


def overlaps(spot):
    """Pairs (prefab a, prefab b) of a spot's pieces whose footprints overlap, ignoring decoration (a piece under SMALL m) and the ground cover."""
    ps = [(pf, footprint(pf, x, y, yaw)) for pf, x, y, yaw, _, _ in layout(spot)
          if max(SIZES.get(pf, (1.0, 1.0, 1.0))[:2]) >= SMALL and not pf.startswith('brushwood')]
    return [(ps[i][0], ps[j][0]) for i in range(len(ps)) for j in range(i + 1, len(ps)) if rects_overlap(ps[i][1], ps[j][1])]


# ------------------------------------------------------------------------------------------------------------------ the roads

def read_roads(path):
    """{edge id: (tier, [(x, y)...])} from native_road_graph_<scene>.tsv (map metres)."""
    out = {}
    for ln in open(path, encoding='utf-8'):
        p = ln.rstrip('\n').split('\t')
        if len(p) < 8 or not p[1].startswith('T'):
            continue
        out[p[0]] = (int(p[1][1:]), [tuple(float(v) for v in q.split(',')) for q in p[7].split()])
    return out


def nearest_on(poly, x, y):
    """(distance, point (x, y), tangent angle radians (math), metres along the polyline) of the polyline's nearest point to (x, y)."""
    best = (1e18, None, 0.0, 0.0)
    run = 0.0
    for i in range(len(poly) - 1):
        ax, ay = poly[i]
        bx, by = poly[i + 1]
        dx, dy = bx - ax, by - ay
        L2 = dx * dx + dy * dy
        L = math.sqrt(L2)
        t = 0.0 if L2 < 1e-9 else max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / L2))
        px, py = ax + t * dx, ay + t * dy
        d = math.hypot(x - px, y - py)
        if d < best[0]:
            best = (d, (px, py), math.atan2(dy, dx), run + t * L)
        run += L
    return best


def point_at(poly, s):
    """(x, y, tangent angle radians) of the polyline s metres along it (clamped to its ends)."""
    run = 0.0
    for i in range(len(poly) - 1):
        seg = math.hypot(poly[i + 1][0] - poly[i][0], poly[i + 1][1] - poly[i][1])
        if seg > 0 and run + seg >= s:
            t = (s - run) / seg
            return (poly[i][0] + t * (poly[i + 1][0] - poly[i][0]), poly[i][1] + t * (poly[i + 1][1] - poly[i][1]),
                    math.atan2(poly[i + 1][1] - poly[i][1], poly[i + 1][0] - poly[i][0]))
        run += seg
    a, b = poly[-2], poly[-1]
    return b[0], b[1], math.atan2(b[1] - a[1], b[0] - a[0])


def side_of(poly, x, y):
    """'L' or 'R' of the polyline's direction at its nearest point to (x, y)."""
    d, p, ang, _ = nearest_on(poly, x, y)
    cross = math.cos(ang) * (y - p[1]) - math.sin(ang) * (x - p[0])
    return 'L' if cross >= 0 else 'R'


def dist_to_roads(roads, x, y, tiers=(1, 2, 3)):
    """Distance to the nearest road of those tiers (m) and its edge id."""
    best = (1e18, None)
    for eid, (tier, poly) in roads.items():
        if tier not in tiers:
            continue
        d = nearest_on(poly, x, y)[0]
        if d < best[0]:
            best = (d, eid)
    return best


# ------------------------------------------------------------------------------------------------------------------ checks

def check_spot(spot, roads, ground=None, slope=None, wet=None, own_ground=None, branch_prev=None):
    """Problems (strings) with one spot; an empty list is a pass. ground(x, y) -> height (None skips the ground checks), slope(x, y) degrees,
    wet(x, y) -> bool, own_ground(x, y) -> bool (a settlement's own ground), branch_prev: the previous spot of its branch (for the spacing)."""
    p = []
    if spot.kind not in KITS:
        return [f'{spot.id}: unknown kind {spot.kind}']
    if spot.road not in roads:
        return [f'{spot.id}: road edge {spot.road} not in the road graph']
    poly = roads[spot.road][1]
    d, pt, ang, along = nearest_on(poly, spot.x, spot.y)
    if not (MIN_OFF <= d <= MAX_OFF):
        p.append(f'{spot.id}: {d:.1f} m from its road, wanted {MIN_OFF:.0f}-{MAX_OFF:.0f}')
    if spot.side != side_of(poly, spot.x, spot.y):
        p.append(f'{spot.id}: on the {side_of(poly, spot.x, spot.y)} of its road, row says {spot.side}')
    # the kit faces the road: its facing is within 50 degrees of the direction to the road's nearest point
    to_road = math.degrees(math.atan2(pt[0] - spot.x, pt[1] - spot.y)) % 360.0
    off = abs((spot.facing - to_road + 180.0) % 360.0 - 180.0)
    if off > 50.0:
        p.append(f'{spot.id}: faces {spot.facing:.0f} but the road lies at {to_road:.0f} ({off:.0f} off)')
    p += [f'{spot.id}: {a} and {b} overlap' for a, b in overlaps(spot)]
    for prefab, x, y, yaw, scale, tag in layout(spot):
        dd, _ = dist_to_roads(roads, x, y)
        if dd < KEEP_OFF:
            p.append(f'{spot.id}: {prefab} is {dd:.1f} m from a carriageway (under {KEEP_OFF})')
        if ground is not None:
            if wet is not None and wet(x, y):
                p.append(f'{spot.id}: {prefab} stands in water')
            if max(SIZES.get(prefab, (1.0, 1.0, 1.0))[:2]) >= RELIEF_FROM and ground is not None:
                zs = [ground(cx, cy) for cx, cy in footprint(prefab, x, y, yaw)] + [ground(x, y)]
                if max(zs) - min(zs) > RELIEF_MAX:
                    p.append(f'{spot.id}: {prefab} over {max(zs) - min(zs):.1f} m of relief (over {RELIEF_MAX:.0f}): it would float or sink')
            lim = MAX_SLOPE_SMALL if max(SIZES.get(prefab, (1.0, 1.0, 1.0))[:2]) < 3.0 else MAX_SLOPE
            if slope is not None and slope(x, y) > lim:
                p.append(f'{spot.id}: {prefab} on {slope(x, y):.1f} degrees (over {lim:.0f})')
            if own_ground is not None and own_ground(x, y):
                p.append(f'{spot.id}: {prefab} on a settlement\'s own ground')
    if branch_prev is not None:
        gap = abs(spot.at - branch_prev.at)
        if not (SPACING[0] <= gap <= SPACING[1]):
            p.append(f'{spot.id}: {gap:.0f} m along {spot.branch} from {branch_prev.id}, wanted {SPACING[0]:.0f}-{SPACING[1]:.0f}')
    return p


def check_all(spots, roads, per_spot=None, **kw):
    """All problems of a list of spots: each spot's own, the spacing along each branch (rows of a branch ordered by `at`), duplicates and spots
    so close they are one scene. per_spot(spot) -> the ground keywords (ground, slope, wet, own_ground) for that spot, when the ground is read
    per spot (the offline check reads a small box round each); kw are the same for all."""
    out = []
    ids = [s.id for s in spots]
    out += [f'duplicate id {i}' for i in sorted(set(i for i in ids if ids.count(i) > 1))]
    by = {}
    for s in spots:
        by.setdefault(s.branch, []).append(s)
    for b, rows in by.items():
        rows.sort(key=lambda s: s.at)
        for i, s in enumerate(rows):
            out += check_spot(s, roads, branch_prev=rows[i - 1] if i else None, **(per_spot(s) if per_spot else kw))
    for i, a in enumerate(spots):
        for b in spots[i + 1:]:
            if math.hypot(a.x - b.x, a.y - b.y) < ONE_SCENE:
                out.append(f'{a.id} and {b.id} are {math.hypot(a.x - b.x, a.y - b.y):.0f} m apart (under {ONE_SCENE:.0f}: one scene)')
    return out


TALL, MARGIN_TALL, MARGIN_LOW = 1.5, 10.0, 2.0


def blocking_piece(spot, x, y, margin_tall=MARGIN_TALL, margin_low=MARGIN_LOW):
    """The prefab of the first piece of a spot's kit that a camera at (x, y) would stand inside or too close to (None when clear): within `margin_tall` m
    of the footprint of a piece TALL m or higher (it would fill the picture: tour 20261122_013426's W1_near stood against the carved stone), within `margin_low`
    m of a lower one. Flame and smoke emitters do not count."""
    for prefab, px, py, yaw, _, _ in layout(spot):
        if prefab in EFFECTS:
            continue
        w, d, h = SIZES.get(prefab, (1.0, 1.0, 1.0))
        m = margin_tall if h >= TALL else margin_low
        c, s_ = math.cos(yaw), math.sin(yaw)
        u = (x - px) * c + (y - py) * s_
        v = -(x - px) * s_ + (y - py) * c
        if abs(u) <= w / 2 + m and abs(v) <= d / 2 + m:
            return prefab
    return None


# ------------------------------------------------------------------------------------------------------------------ the yards

YARD_MARGIN = 5.0      # m round the kit's farthest footprint corner


def yards(spots, margin=YARD_MARGIN):
    """[(id, x, y, r)] map metres: the ground each scene needs cleared (no crop strips, no trees: short grass), two discs a spot: `kit` round the kit's middle
    (its farthest footprint corner plus the margin) and `front` round the anchor (the strip between the kit and the road, r = margin + 4 m). Tour run
    20261122_013426: the R-122 wheat (waist high at a rider's eye) swallowed the plough, the well, the cairn and the bench, and trees hid the E2 and E3 scenes from
    the road. The land growth painter (S5) clears these discs."""
    out = []
    for s in spots:
        pcs = [(pf, x, y, yaw) for pf, x, y, yaw, _, _ in layout(s) if pf not in EFFECTS]
        cx = sum(p[1] for p in pcs) / len(pcs)
        cy = sum(p[2] for p in pcs) / len(pcs)
        r = max(math.hypot(u - cx, v - cy) for pf, x, y, yaw in pcs for u, v in footprint(pf, x, y, yaw)) + margin
        out.append((s.id + ':kit', cx, cy, r))
        out.append((s.id + ':front', s.x, s.y, margin + 4.0))
    return out


# ------------------------------------------------------------------------------------------------------------------ the bake

def xml(spots, ground, cx0, cy0, sea=-1e9, known=None, collect=None, extent=None):
    """The kits on the final ground as countryside cells (scene coordinates = map less the window origin): ({(ix, iy): [entity xml]}, counts).
    ground(x, y) -> height in scene metres. A piece in water (under sea + 0.4), whose prefab the game lacks, or outside the window (extent = (width,
    height) in scene metres) is left out and counted."""
    groups, counts = {}, {}
    for s in spots:
        for prefab, mx, my, yaw, scale, tag in layout(s):
            x, y = mx - cx0, my - cy0
            if extent is not None and not (0.0 <= x < extent[0] and 0.0 <= y < extent[1]):
                counts['outside the window'] = counts.get('outside the window', 0) + 1
                continue
            if known is not None and prefab not in known:
                counts['unknown prefab ' + prefab] = counts.get('unknown prefab ' + prefab, 0) + 1
                continue
            z = ground(x, y)
            if z < sea + 0.4:
                counts['wet, left out'] = counts.get('wet, left out', 0) + 1
                continue
            groups.setdefault((int(x // CELL), int(y // CELL)), []).append(
                f'<game_entity prefab="{prefab}"><tags><tag name="cwe_hero"/></tags><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
                f'rotation_euler="0.000, 0.000, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/></game_entity>')
            counts[tag] = counts.get(tag, 0) + 1
            if collect is not None:
                collect.append((prefab, x, y, yaw, scale, tag))
    return groups, counts
