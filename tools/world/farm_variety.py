"""Farms built from parts, by rule (R-138 steps 1-4, builder flag --land-growth-farm-variety, off; roadmap/BRIEF_VARIETY.md,
tools/design/VALLEY_VARIETY.md).

Without the flag every farmstead of a land-growth run is the same Vlandian house and two huts and every cottage the same two huts,
whatever its people (rm89vc11: 114 european_village_house_a, 444 hut_b outside the settlements). With it a farm is assembled:

  the house       of its people's culture (native village houses the builder never placed), its size by the farm's standing (a
                  holder's claim and age; a carter's small house; a cottager's hut), and of the candidates the one its neighbours
                  within NEAR m use least;
  outbuildings    a barn and sheds of the culture, as many as the farm's age has let it build, each in a slot round the house
                  (behind, at a gable end, across the yard), mirrored or not, a little turned and sized;
  the yard        (with --land-growth-farm-yard) a rick, wood, a cart, a barrow, goods at the back wall: which of them, which
                  mesh of each and where, by the same rule; an old farm keeps a broken cart.

With --land-growth-pb-pieces <roles> (off; pb_pieces.py) Persistent Bannerlord's farm pieces join, each role its own switch:
  sheds     an old holder (SHED_AGE years) may keep a cattle shed with its pen behind the yard;
  hens      a farm may keep a hen run (a little hut in its fenced run) beyond a gable end;
  handcart  half the barrows are a handcart;
  goods     the back wall's goods may be the farm's produce: wool, sacks, hides, baskets of apples, cabbages, leeks ...
They are yard pieces: each tried on its own, so none costs a farm; PB's are rigid (a pen cannot follow the ground), so the placer
takes them on near-flat ground only (land_growth_build.PB_FALL).

Everything follows from the site's own id and facts: the same run gives the same farms. Footprints and foundations come from
variety_catalogue.tsv (measured offline from the game's packs). No game entity is new: native prefabs, one mesh each, with a body,
none with a hazard in the catalogue."""
import hashlib
import math
import os

import numpy as np

import pb_pieces as pbp
import variety_catalogue as vc

NEAR = 400.0             # m: a farm avoids the house its neighbours within this already use
GAP = 2.5                # m between a house and an outbuilding
FOUNDATION_MAX = 2.5     # m of foundation a kit may count on (deeper ones exist; a house on more fall shows a wall of footing)
BIG_HA, BIG_AGE = 2.0, 60.0     # a holder with this claim, settled this long, has built the big house (the valley run's claims: median 1.4 ha)
SMALL_HA = 0.9                  # a holder with less land than this keeps a small house
TIERS = ('cot', 'small', 'mid', 'big')
BORROW = 1.5             # a house of the next standing up or down counts as used this many times more: taken when the farm's own are all about
OUT_AGES = (0.0, 60.0, 120.0)   # a holder's first, second and third outbuilding by the farm's age (years)
COT_SHED_AGE = 50.0
OLD = 120.0              # an old farm: a broken cart in the yard
SHED_AGE = 60.0          # a holder this old may keep a cattle shed (with --land-growth-pb-pieces sheds) ...
SHED_SHARE = 0.6         # ... this share of them
HEN_SHARE = (0.5, 0.35)  # a farmstead's, a cottage's share of hen runs (with ... hens)
GOODS_GAP = 0.8          # m between the back wall and a good's reach (over land_growth_build.YARD_OWN_GAP, 0.5)
PB_SIZE = (0.92, 1.08)   # a PB shed drawn this much smaller or larger, by the site (its look: the sameness score's 10 % steps)

HOUSES = {
    'vlandia': dict(big=('european_village_house_f', 'european_village_house_a'), mid=('european_village_house_a', 'european_village_house_b'),
                    small=('european_village_house_c', 'european_village_house_d'), cot=('hut_b', 'hut_a', 'european_village_house_c')),
    'battania': dict(big=('pict_houses_e', 'pict_houses_f', 'pict_houses_g'), mid=('pict_houses_h', 'pict_houses_m'),
                     small=('pict_houses_c', 'pict_houses_d'), cot=('pict_houses_b', 'pict_houses_c', 'hut_b')),
    'empire': dict(big=('empire_village_house_a', 'roman_houses_c'), mid=('empire_village_house_b', 'roman_houses_a', 'roman_houses_c'),
                   small=('empire_village_house_d', 'roman_houses_a'), cot=('empire_village_house_d', 'hut_b', 'hut_a')),
    'sturgia': dict(big=('sturgia_village_house_g', 'sturgia_village_house_f'), mid=('sturgia_village_house_c', 'sturgia_village_house_b', 'sturgia_village_house_d'),
                    small=('sturgia_village_house_a',), cot=('sturgia_village_house_a', 'hut_b')),
    'aserai': dict(big=('aserai_village_house_c',), mid=('aserai_village_house_b',), small=('aserai_village_house_a',), cot=('aserai_village_house_a', 'hut_a')),
    'khuzait': dict(big=('khuzait_village_house_b', 'khuzait_village_house_a'), mid=('khuzait_village_house_h', 'khuzait_village_house_c'),
                    small=('khuzait_village_house_g',), cot=('khuzait_village_house_g', 'hut_a')),
}
# --farm-open-houses (D155, relay 12-01, off): "a farmstead the player can ride up to must be a house with a real door". The
# Vlandian long houses european_village_house_a / _f are shells whose ground floor is a stone wall with a gate passage that ends
# on a dark wall (user playtest 12-01, look_qa/user_1201_walled_farmstead_nodoor.webp); with the switch no farm takes them, and
# the Vlandian farm's house is one of the open houses, each with a door under its porch (house_b the big one).
OPEN_HOUSES = [False]
WALLED = ('european_village_house_a', 'european_village_house_f')
OPEN_VLANDIA = dict(big=('european_village_house_b',), mid=('european_village_house_b', 'european_village_house_d'),
                    small=('european_village_house_c', 'european_village_house_d'), cot=HOUSES['vlandia']['cot'])
# a house's door in its own frame, unscaled: (dx, dy) on the wall, (nx, ny) the way out (D156: the garth path starts there).
# Measured offline 12-01 from the packs' lod0 (door material on the ground floor, checked on renders: cwe_fb2/r138/d155/doors.png).
DOORS = {'european_village_house_b': (-6.5, -3.2, -1.0, 0.0), 'european_village_house_c': (-4.1, 2.3, -1.0, 0.0),
         'european_village_house_d': (-4.1, 2.3, -1.0, 0.0), 'european_village_house_a': (-11.2, 0.0, -1.0, 0.0),
         'european_village_house_f': (-1.4, -7.8, 0.0, -1.0)}


def houses(cu):
    """The culture's houses by standing: with --farm-open-houses, Vlandia's without the walled shells."""
    return OPEN_VLANDIA if OPEN_HOUSES[0] and cu == 'vlandia' else HOUSES[cu]


BARNS = dict(vlandia=('european_village_barn_a', 'european_village_barn_b', 'european_village_storage_a'), battania=('pict_houses_m', 'pict_houses_h'),
             empire=('empire_village_barn_a', 'empire_village_barn_a2'), sturgia=('sturgia_village_barn_a', 'sturgia_village_barn_b'),
             aserai=('aserai_village_barn_a',), khuzait=('khuzait_barn_a',))
SHEDS = dict(vlandia=('hut_a', 'hut_b', 'hut_c', 'hut_d'), battania=('pict_houses_storage', 'hut_d', 'hut_c', 'hut_a'),
             empire=('empire_house_shed_a', 'empire_house_storage_a', 'hut_a', 'hut_d'), sturgia=('hut_b', 'hut_c', 'hut_d'),
             aserai=('hut_d', 'hut_a'), khuzait=('hut_d', 'hut_c'))
# the yard's roles: (candidates, who keeps one: 'all' | 'holder' | 'carter')
RICKS = ('bd_straw_a@1.5', 'bd_straw_a@1.2', 'bd_straw_a_dark@1.4', 'bd_straw_b')
WOOD = ('bd_wood_heap_a', 'bd_wood_heap_b', 'bd_wood_heap_c')
CARTS = ('bd_cart_c', 'bd_cart_b')
BROKEN = ('bd_cartbroken_c', 'bd_cartbroken_d', 'bd_cartbroken_a')
GOODS = ('bd_barrel_a', 'bd_barrel_e', 'bd_barrel_f', 'bd_sack_a', 'bd_basket_a', 'bd_sack_b', 'bd_urn_a')

_CAT = [None]


def catalogue():
    if _CAT[0] is None:
        _CAT[0] = vc.load()
    return _CAT[0]


def base(key):
    return key.split('@')[0]


def scale(key):
    return float(key.split('@')[1]) if '@' in key else 1.0


def foot(key):
    """((x0, y0, x1, y1), z0) of a kit piece, scaled: the catalogue's box, its foundation at most FOUNDATION_MAX."""
    r = catalogue()[base(key)]
    s = scale(key)
    return tuple(float(r[k]) * s for k in ('x0', 'y0', 'x1', 'y1')), max(float(r['z0']), -FOUNDATION_MAX) * s


def all_prefabs():
    out = set()
    for d in HOUSES.values():
        for v in d.values():
            out.update(v)
    for d in (BARNS, SHEDS):
        for v in d.values():
            out.update(v)
    out.update(pbp.PIECES)              # (their feet are wanted whether or not a role is on)
    out.update(base(k) for k in RICKS + WOOD + CARTS + BROKEN + GOODS + ('bd_log_and_axe', 'bd_manure_a', 'bd_wheelbarrow_a'))
    return out


def all_houses():
    return {h for d in HOUSES.values() for v in d.values() for h in v}


def door(house, x, y, yaw, grow=2.0):
    """D156: (door, out) window points of a placed house (prefab[@scale] at x, y turned yaw rad): its door on the wall and the
    point grow m out past its footprint, or None for a house with no measured door."""
    d = DOORS.get(base(house))
    if d is None:
        return None
    s = scale(house)
    (x0, y0, x1, y1), _ = foot(house)
    dx, dy, nx, ny = d[0] * s, d[1] * s, d[2], d[3]
    e = (dx - x0) if nx < 0 else (x1 - dx) if nx > 0 else (dy - y0) if ny < 0 else (y1 - dy)
    c, sn = math.cos(yaw), math.sin(yaw)

    def w(u, v):
        return (x + c * u - sn * v, y + sn * u + c * v)
    return w(dx, dy), w(dx + nx * (e + grow), dy + ny * (e + grow))


def feet():
    """{prefab: ((x0, y0, x1, y1), z0)} for every piece the rule may place (land_growth_build.FOOT's entries)."""
    return {p: foot(p) for p in sorted(all_prefabs())}


def roll(*key):
    return int(hashlib.sha1(repr(key).encode()).hexdigest()[:8], 16) / 0x100000000


def pick(options, used, *key):
    """The option the neighbours use least; among equals, by the site's own roll."""
    return min(options, key=lambda o: ((used or {}).get(base(o), 0), roll(o, *key)))


def poly(key, x, y, yaw_deg, grow=0.0):
    (x0, y0, x1, y1), _ = foot(key)
    c, s = math.cos(math.radians(yaw_deg)), math.sin(math.radians(yaw_deg))
    P = np.array([[x0 - grow, y0 - grow], [x1 + grow, y0 - grow], [x1 + grow, y1 + grow], [x0 - grow, y1 + grow]])
    return P @ np.array([[c, s], [-s, c]]) + (x, y)


def apart(A, B):
    """True if two convex quads do not overlap (a separating axis exists)."""
    for Q in (A, B):
        for k in range(4):
            e = Q[(k + 1) % 4] - Q[k]
            n = np.array([-e[1], e[0]])
            a, b = A @ n, B @ n
            if a.max() < b.min() or b.max() < a.min():
                return True
    return False


def tier(kind, cause, age, claim_ha, key):
    if kind == 'cottage':
        return 'small' if cause == 'carter' else 'cot'
    if claim_ha is None:                       # a hamlet's toft: no claim of its own
        return 'mid' if roll('tier', key) < 0.6 else 'small'
    if claim_ha < SMALL_HA:
        return 'small'
    return 'big' if (claim_ha >= BIG_HA and age >= BIG_AGE) else 'mid'


def house_for(cu, t, used, key):
    """The farm's house: of its own standing, the one its neighbours use least; where they use all of those, one of the next
    standing up or down."""
    k = TIERS.index(t)
    cost = {}
    for j in (k - 1, k + 1, k):                       # the farm's own standing last: its cost wins
        if 0 <= j < len(TIERS) and not (TIERS[j] == 'cot' and t != 'cot') and not (t == 'cot' and j != k):
            for h in houses(cu)[TIERS[j]]:
                cost[h] = 0.0 if j == k else BORROW
    return min(sorted(cost), key=lambda h: ((used or {}).get(h, 0) + cost[h], roll(h, 'house', key)))


def slots(house, out, mirror):
    """Where an outbuilding may stand round the house, in the kit's frame (+x along the contour, +y the front): [(dx, dy, yaw)].
    Behind (two places), at each gable end turned a quarter, and across the yard at a gable's front corner."""
    (hx0, hy0, hx1, hy1), _ = foot(house)
    (ox0, oy0, ox1, oy1), _ = foot(out)
    ow, od = (ox1 - ox0) / 2, (oy1 - oy0) / 2
    m = -1.0 if mirror else 1.0
    s = [(m * (hx0 + (hx1 - hx0) * 0.22), hy0 - GAP - oy1, 0.0),
         (m * (hx1 + GAP + od + 1.0), (hy0 + hy1) / 2 - 3.0, 90.0),
         (m * (hx0 + (hx1 - hx0) * 0.80), hy0 - GAP - oy1 - 1.5, 0.0),
         (m * (hx0 - GAP - od - 1.0), (hy0 + hy1) / 2 - 2.0, 270.0),
         (m * (hx1 + GAP + od + 2.0), hy1 + GAP + ow - 1.0, 90.0)]
    return s


def farm(key, kind, culture, cause=None, age=0.0, claim_ha=None, used=None):
    """A farm's kit and yard: ([(prefab[@scale], dx, dy, yaw deg)] with the house first, [(yard piece, dx, dy, yaw deg)]).
    key: the site's id; kind: 'farmstead' | 'cottage'; cause: holder, carter, cottager, gardener; age in years; used: {house prefab:
    how many farms within NEAR m have it}."""
    cu = culture if culture in HOUSES else 'vlandia'
    t = tier(kind, cause, age, claim_ha, key)
    house = house_for(cu, t, used, key)
    kit = [(house, 0.0, 0.0, 0.0)]
    mirror = roll('mirror', key) < 0.5
    if kind == 'farmstead':
        n = sum(1 for a in OUT_AGES if age >= a) if claim_ha is not None else 1 + (roll('n', key) < 0.5)
        want = [pick(BARNS[cu], used, 'barn', key)] + [pick(SHEDS[cu], None, 'shed', key, k) for k in range(n - 1)]
    else:
        n = (1 if age >= COT_SHED_AGE else 0) + (1 if cause == 'carter' and age >= OLD else 0)
        want = [pick(SHEDS[cu], None, 'shed', key, k) for k in range(n)]
    polys = [poly(house, 0.0, 0.0, 0.0, grow=GAP / 2)]
    for k, out in enumerate(want):
        if out in SHEDS[cu] and base(out).startswith('hut_'):
            out = f'{out}@{0.92 + 0.02 * int(roll("size", key, k) * 9):.2f}'            # 0.92 .. 1.08
        order = sorted(range(5), key=lambda j: roll('slot', key, k, j))
        for j in order:
            dx, dy, yaw = slots(house, out, mirror)[j]
            yaw += (roll('turn', key, k) - 0.5) * 12.0
            P = poly(out, dx, dy, yaw, grow=GAP / 2)
            if all(apart(P, Q) for Q in polys):
                kit.append((out, round(dx, 2), round(dy, 2), round(yaw, 1)))
                polys.append(P)
                break
    return kit, yard(key, kind, cu, cause, age, house, mirror)


def yard(key, kind, culture, cause, age, house, mirror):
    """The yard's pieces round the house (each is tried on its own by the placer, which leaves out one that finds no ground or
    stands on another piece): behind the house the rick, the wood and its block, the dung; goods at the back wall; the cart and
    the barrow at the gable ends."""
    (hx0, hy0, hx1, hy1), _ = foot(house)
    m = -1.0 if mirror else 1.0
    holder = kind == 'farmstead'
    out = []

    def at(u, back, piece, turn=0.0):
        """u: 0..1 along the house's back wall; back: m behind it."""
        out.append((piece, round(m * (hx0 + (hx1 - hx0) * u), 2), round(hy0 - back, 2), round(turn + roll('yt', key, piece) * 40.0 - 20.0, 1)))

    if holder or roll('rick', key) < 0.6:
        at(0.55 + roll('ru', key) * 0.5, 9.0 + roll('rb', key) * 5.0, pick(RICKS if holder else RICKS[1:], None, 'rick', key))
    if roll('wood', key) < 0.85:
        u = roll('wu', key) * 0.5
        at(u, 1.8, pick(WOOD, None, 'wood', key))
        if roll('block', key) < 0.7:
            at(u + 0.18, 3.6, 'bd_log_and_axe')
    if holder and roll('dung', key) < 0.8:
        at(-0.15 - roll('du', key) * 0.2, 12.0 + roll('db', key) * 6.0, 'bd_manure_a')
    # goods along the back wall, each its own reach clear of the wall and of the one before (R-138 plan 3: at a fixed 0.9 m
    # behind the wall, 546 of plan 2's yard pieces fell inside the placer's YARD_OWN_GAP of their own house and were left out)
    along = 0.62 * (hx1 - hx0)
    for k in range(1 + int(roll('goods', key) * 2.99) if holder else int(roll('goods', key) * 1.99)):
        g = pick(GOODS + pbp.role('goods', culture), None, 'goods', key, k)
        (gx0, gy0, gx1, gy1), _ = foot(g)
        r = max(abs(gx0), abs(gx1), abs(gy0), abs(gy1))     # (any turn: the piece's reach)
        along += r + roll('gu', key, k) * 0.4
        at(along / (hx1 - hx0), GOODS_GAP + r, g)
        along += r + 0.3
    if holder or cause == 'carter':
        cart = pick(BROKEN, None, 'cart', key) if age >= OLD and roll('broken', key) < 0.6 else pick(CARTS, None, 'cart', key)
        out.append((cart, round(m * (hx1 + 4.5), 2), round(hy1 - 2.0 + roll('cy', key) * 4.0, 2), round(90.0 + roll('ct', key) * 50.0, 1)))
    if roll('barrow', key) < (0.7 if holder else 0.5):
        hc = pbp.role('handcart', culture)
        barrow = hc[0] if hc and roll('handcart', key) < 0.5 else 'bd_wheelbarrow_a'
        out.append((barrow, round(m * (hx0 - 4.0), 2), round(hy0 - 2.0 - roll('by', key) * 4.0, 2), round(roll('bt', key) * 360.0, 1)))
    def sized(piece, *k):
        return f'{piece}@{PB_SIZE[0] + 0.02 * int(roll("pbsize", key, *k) * 9):.2f}'      # 0.92 .. 1.08

    sheds = pbp.role('sheds', culture)
    if holder and sheds and age >= SHED_AGE and roll('cshed', key) < SHED_SHARE:
        # behind the yard, past the rick and the dung, square to the house (a few degrees off)
        shed = sized(pick(sheds, None, 'cshedk', key), 'shed')
        (sx0, sy0, sx1, sy1), _ = foot(shed)
        out.append((shed, round(m * (hx0 + (hx1 - hx0) * (0.2 + 0.4 * roll('csu', key))) - (sx0 + sx1) / 2, 2), round(hy0 - 20.0 - sy1, 2),
                    round(roll('cst', key) * 10.0 - 5.0, 1)))
    hens = pbp.role('hens', culture)
    if hens and roll('hens', key) < HEN_SHARE[0 if holder else 1]:
        # beyond the barrow's gable end
        run = sized(pick(hens, None, 'hensk', key), 'hens')
        (rx0, ry0, rx1, ry1), _ = foot(run)
        out.append((run, round(m * (hx0 - 7.0) - (rx1 if m > 0 else rx0), 2), round((hy0 + hy1) / 2 - (ry0 + ry1) / 2 - 1.0, 2),
                    round(roll('hent', key) * 40.0 - 20.0, 1)))
    return out


def signature(kit):
    return tuple(sorted(base(p) for p, _, _, _ in kit))
