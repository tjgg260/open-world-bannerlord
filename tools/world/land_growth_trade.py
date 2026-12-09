"""R-122, the land run's cause "trade and travel" (LAND_GROWTH_SIM.md 10.2): who goes where and why, what that brings past each metre of
road, and what can live off it. Offline only; run by land_growth.py --trade (off by default), no builder output yet.

Nothing here is a count along a road or a gap between two places. People and trade come from the campaign's own data and rules (hearths, prosperity, what each
village makes, the town it is bound to, its villagers' trips, the merchants' caravans: the user, 2026-11-22 "in vanilla we do have people
trading"), every trip has a stated reason, and an alehouse, inn, mill or smithy stands where a household would earn its living from the custom it gets, given
the ones already there: it opens if it can live, it closes if it cannot (entry and exit). A cross stands where somebody died.

The numbers below are per head, per household or per trip, with where they come from. A wrong-looking result is a wrong or missing cause here;
the places are not to be moved. `rates` (--trade-rates) multiplies any of them for a sensitivity run."""
import json
import math
import os
import re

import numpy as np

import land_growth as lg

# ---- people ----
TOWN_PEOPLE, TOWN_PROSPERITY = 1200.0, 4500.0   # the user's cities of 1200 people, at Sargot's prosperity: the one scale from campaign to ground
HEAD = 4.5                    # people a household
GARRISON = 60.0               # people a castle feeds besides its village
REAL_NN = 2500.0              # m between neighbouring villages in the research; over the window's own median it gives how compressed distances are
# ---- a household's year ----
GRAIN_T = 0.30                          # t of grain a head eats a year
FUEL_T, WOOD_T_HA = 1.0, 3.0            # t of wood a head burns a year in a town; t a hectare of worked wood gives
CART_T = 0.6                            # t a two-ox or one-horse cart carries on such roads
KIN_TRIPS = 12.0                        # visits a household makes to each neighbouring place (church, kin, hire) a year
# ---- the campaign's trade (the game's own rules, 1.5: DefaultVillageTypes, DefaultVillageProductionCalculatorModel, Village.GetWarehouseCapacity,
# VillagerCampaignBehavior, DefaultPartySizeLimitModel, DefaultVillageTradeModel, DefaultNotableSpawnModel, DefaultCaravanModel, CaravansCampaignBehavior) ----
PRODUCES = {'wheat_farm': 51.4, 'europe_horse_ranch': 8.07, 'steppe_horse_ranch': 6.25, 'desert_horse_ranch': 6.4, 'battanian_horse_ranch': 8.3,
            'sturgian_horse_ranch': 8.5, 'vlandian_horse_ranch': 7.78, 'lumberjack': 21.0, 'clay_mine': 13.0, 'salt_mine': 18.0, 'iron_mine': 13.0,
            'fisherman': 31.0, 'cattle_farm': 13.0, 'sheep_farm': 21.0, 'swine_farm': 15.0, 'vineyard': 14.0, 'flax_plant': 21.0, 'date_farm': 11.0,
            'olive_trees': 15.0, 'silk_plant': 11.0, 'silver_mine': 6.0, 'trapper': 4.4, 'whaler': 5.0, 'walrus_hunter': 5.0}   # goods a day at hearth level 1
WAREHOUSE_DAYS, TAKEN = 5.0, 1.0 - 0.8 ** 4      # a village's store is five days' make; a trip takes four times a fifth of what is left
SEND_HOURS = 1.0 / 0.15                 # hours till a full store is sent (a 15 % chance an hour)
VILLAGERS_MIN = 12.0                    # a villager party: 12 and one a 40 hearths (fewer hearths a head where more is made)
GOODS_CART = 25.0                       # goods (the game's items, about 10 kg) on one cart or two pack beasts
CARAVANS_TOWN, CARAVAN_MEN = 2.0, 25.0  # two merchants a town, each with one caravan; its size
LORD_SPEND = 0.1                        # of a lord's men (they camp; a few drink as they pass)
VILLAGER_SPEND = 0.25                   # of a villager party (the same rule: a campaign party carries its own food)
CARAVAN_SPEND, CARAVAN_BEDS = 0.25, 0.12   # of its men drink at a house on the way (a party carries its own food, the game's rule); sleep in one (the rest camp)
CARAVAN_SPEED, TOWN_DAYS = 5.0 * 24 * 50.0, 1.0   # metres a campaign day on the map (5 units an hour); days it stays to trade
CARAVAN_FAR = 5.0                       # it goes no farther than five times the towns' mean nearest distance; it picks by worth over days
# ---- livings (drinkers a day that keep a household) ----
ALE_LIVING = 12.0                       # 1577's count: an alehouse to about 30-36 households, each with a drinker every third day
DRINK_SHARE = 1.0 / 3.0                 # of a household's days that one of it drinks at the nearest house
DAY_M, DRAUGHTS = CARAVAN_SPEED, 4.0    # map metres a party covers in a campaign day (so a night a day's way), and how often it stops to drink on it
BED_WORTH = 4.0                         # drinkers one lodger is worth (bed, meal, stabling)
INN_LODGERS = 2.0                       # lodgers a night at which a house keeps beds: an inn
LONE = 1.5                              # a house by itself needs half as much again: its own well, stable and watch, no neighbours in the slack months
MILL_HH, SMITH_HH = 45.0, 45.0          # households that keep a mill (Domesday: 6000 mills, 270,000 households) and a smith
MILL_REACH_KM = 8.0                     # how far a household carries a sack (real km)
STONE_KW, WHEEL_EFF = 1.5, 0.25         # what a pair of stones takes; an undershot wheel's share of the water's power
FLOW_D, FLOW_V = 0.4, 0.6               # depth and speed of the streams (m, m/s): with the line's width, the water a wheel has
LEAT_W = 4.0                            # m, a leat's share of a navigable river
WINDMILL_CULTURE = ('vlandia',)         # who builds windmills (our assets are Vlandian; the others turn querns and horse mills at home)
SHOE_KM = 500.0                         # real km a horseshoe set lasts; one shoeing is SHOE_DAYS household-years of the smith's work
# ---- deaths ----
DEATHS, ROAD_SHARE, YEARS = 1.0e-4, 0.4, 300.0   # accidental deaths a head a year (coroners' rolls), the share met on roads and water, the run's span
CROSS_LIFE = 190.0                      # years till a cross has fallen (one in e stands): half of 300 years' stand
CROSS_SHARE, CROSS_LASTS = 0.1, 0.5     # of those deaths that kin could mark with a cross; crosses still standing
HAZ_FORD, HAZ_STEEP, HAZ_ROB = 40.0, 6.0, 4.0    # how much worse a ford, a steep road and a lonely wooded road are than open road, per passer
LONELY_M = 500.0                        # m from any dwelling at which a road is lonely (a cry is not heard)

DEBUG = False
RATES = {k: v for k, v in list(globals().items()) if k.isupper() and isinstance(v, float)}


def campaign(modules):
    """{settlement id: dict(kind, prosperity, hearth, bound, type, x, y)} from the game's own settlements (War Sails' file over the base game's)."""
    out = {}
    for m in ('SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'settlements.xml')
        if not os.path.exists(p):
            continue
        t = open(p, encoding='utf-8').read()
        for b in re.split(r'<Settlement\b', t)[1:]:
            g = lambda k, d=None: (lambda q: q.group(1) if q else d)(re.search(r'\b' + k + r'\s*=\s*"([^"]*)"', b))
            sid = g('id')
            if not sid or g('posX') is None:
                continue
            kind = 'village' if '<Village' in b else 'castle' if re.search(r'is_castle\s*=\s*"true"', b) else 'town' if '<Town' in b else 'other'
            bd = g('bound') or ''
            out[sid] = dict(kind=kind, prosperity=float(g('prosperity') or 0), hearth=float(g('hearth') or 0), bound=bd.split('.')[-1],
                            type=(g('village_type') or '').split('.')[-1], owner=(g('owner') or '').split('.')[-1], culture=(g('culture') or '').split('.')[-1], x=float(g('posX')) * 50.0, y=float(g('posY')) * 50.0)
    return out


def kingdoms(modules):
    """{clan: kingdom} at the campaign's start."""
    out = {}
    for m in ('SandBox', 'NavalDLC'):
        p = os.path.join(modules, m, 'ModuleData', 'spclans.xml')
        if os.path.exists(p):
            for b in re.split(r'<Faction\b', open(p, encoding='utf-8').read())[1:]:
                a, k = re.search(r'\bid\s*=\s*"([^"]*)"', b), re.search(r'super_faction\s*=\s*"([^"]*)"', b)
                if a and k:
                    out[a.group(1)] = k.group(1).split('.')[-1]
    return out


def trade_bound(camp, king):
    """{village: the town its villagers sell in}, the game's rule: its town, or (a castle's village) the nearest town of its own kingdom, else
    of another, within three times the towns' mean nearest distance."""
    towns = {t: v for t, v in camp.items() if v['kind'] == 'town'}

    def d(a, b):
        return math.hypot(a['x'] - b['x'], a['y'] - b['y'])
    lim = 3.0 * float(np.mean([min(d(a, b) for o, b in towns.items() if o != t) for t, a in towns.items()]))
    out = {}
    for s, v in camp.items():
        if v['kind'] != 'village':
            continue
        b = camp.get(v['bound'])
        if b and b['kind'] == 'town':
            out[s] = v['bound']
        elif b:
            k = king.get(b['owner'])
            own = [t for t in towns if king.get(towns[t]['owner']) == k and d(towns[t], v) < lim]
            for q in (own, [t for t in towns if d(towns[t], v) < lim]):
                if q:
                    out[s] = min(q, key=lambda t: d(towns[t], v))
                    break
    return out


def villager_party(v):
    """(trips a day to market, people, carts) of a village's own trade party."""
    level = 2 if v['hearth'] >= 600 else 1 if v['hearth'] >= 200 else 0
    make = PRODUCES.get(v['type'], 10.0) * (level + 1) * 0.5
    trip = math.ceil(max(1.0, make + level + 1) * WAREHOUSE_DAYS) * TAKEN
    per = 40.0 * (1 - (min(40.0, make) - 10.0) / 60.0) if make > 10 else 40.0
    days = trip / max(0.5, make) + SEND_HOURS / 24.0
    return 1.0 / days, VILLAGERS_MIN + int(v['hearth'] / per), trip / GOODS_CART


def full_graph(graph, nodes):
    """The whole map's roads: (adjacency {node: [(node, m, edge)]}, {edge: points}, {settlement id: node}), map metres."""
    adj, pts, at = {}, {}, {}
    for l in open(graph, encoding='utf-8'):
        if l.startswith('#') or not l.strip():
            continue
        c = l.rstrip('\n').split('\t')
        e, a, b = int(c[0]), int(c[5]), int(c[6])
        p = np.array([[float(v) for v in q.split(',')[:2]] for q in c[7].split()])
        m = float(np.hypot(*np.diff(p, axis=0).T).sum())
        pts[e] = p
        adj.setdefault(a, []).append((b, m, e))
        adj.setdefault(b, []).append((a, m, e))
    for l in open(nodes, encoding='utf-8'):
        c = l.rstrip('\n').split('\t')
        if len(c) > 3 and c[1].startswith('gate:'):
            at[c[1][5:]] = int(c[0])
    return adj, pts, at


def dijkstra(adj, src):
    import heapq
    D, P, h = {src: 0.0}, {}, [(0.0, src)]
    while h:
        d, u = heapq.heappop(h)
        if d > D[u]:
            continue
        for v, m, e in adj.get(u, ()):
            if d + m < D.get(v, 1e18):
                D[v] = d + m
                P[v] = (u, e)
                heapq.heappush(h, (d + m, v))
    return D, P


def long_roads(camp, adj, pts, at, rect, log=print):
    """The merchants' caravans over the whole map's roads: each goes on from town to town by the game's score (worth over days on the way, no
    farther than CARAVAN_FAR times the towns' mean nearest distance), so a town's share of the visits is what that walk gives in the long run.
    -> [(entry xy or town id, exit xy or town id, caravans a day, m walked before the window, m after)] for the ways that cross the window."""
    x0, y0, x1, y1 = rect
    towns = [s for s, v in camp.items() if v['kind'] == 'town' and s in at]
    DD = {s: dijkstra(adj, at[s]) for s in towns}
    near = [min(DD[s][0].get(at[o], 1e18) for o in towns if o != s) for s in towns]
    far = CARAVAN_FAR * float(np.mean([v for v in near if v < 1e17]))
    n = len(towns)
    Pm = np.zeros((n, n))
    for a, s in enumerate(towns):
        for b, o in enumerate(towns):
            m = DD[s][0].get(at[o], 1e18)
            if a != b and m < far:
                Pm[a, b] = camp[o]['prosperity'] / max(m, 500.0)
    alone = Pm.sum(1) == 0                      # a town no road joins to another (an island): its caravans sail
    Pm[alone, :] = 0.0
    Pm[alone, np.nonzero(alone)[0]] = 1.0
    Pm /= Pm.sum(1, keepdims=True)
    v = np.full(n, 1.0 / n)
    for _ in range(500):
        v = 0.5 * v + 0.5 * (v @ Pm)
    w = {(a, b): v[a] * Pm[a, b] for a in range(n) for b in range(n) if a != b and Pm[a, b] > 0}
    days = sum(q * (DD[towns[a]][0][at[towns[b]]] / CARAVAN_SPEED + TOWN_DAYS) for (a, b), q in w.items()) / max(1e-9, sum(w.values()))
    trips = float((~alone).sum()) * CARAVANS_TOWN / days          # caravan journeys a day on the whole map's roads
    log(f'trade: {n} towns ({int(alone.sum())} joined by no road), {n * CARAVANS_TOWN:.0f} caravans, {trips:.0f} journeys a day by road (one takes {days:.1f} days), none farther than {far / 1000:.1f} km')
    tot = sum(w.values())
    out = {}
    for (a, b), q_ in w.items():
        s, o, k = towns[a], towns[b], trips * q_ / tot
        D, P = DD[s]
        path, u = [], at[o]
        while u != at[s]:
            u2, e = P[u]
            q = pts[e]
            path.append(q if adj_first(adj, u2, e, pts) else q[::-1])
            u = u2
        if not path:
            continue
        q = np.concatenate(path[::-1])
        ins = (q[:, 0] > x0) & (q[:, 0] < x1) & (q[:, 1] > y0) & (q[:, 1] < y1)
        if not ins.any():
            continue
        L = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
        for i, j in np.nonzero(np.diff(np.concatenate([[0], ins.view(np.int8), [0]])))[0].reshape(-1, 2):      # its runs inside the window
            j -= 1
            if L[j] - L[i] < 200.0:
                continue
            A = s if i == 0 else (round(float(q[i, 0]), 1), round(float(q[i, 1]), 1))
            B = o if j == len(q) - 1 else (round(float(q[j, 0]), 1), round(float(q[j, 1]), 1))
            c = out.setdefault((A, B), [0.0, 0.0, 0.0])
            c[0] += k
            c[1] += k * L[i]
            c[2] += k * (L[-1] - L[j])
    return [(A, B, n_, d0 / n_, d1 / n_) for (A, B), (n_, d0, d1) in out.items() if n_ > 0]


def adj_first(adj, u, e, pts):
    """Whether edge e's points run away from node u."""
    for b, m, e2 in adj.get(u, ()):
        if e2 == e:
            # the node's own place is unknown here: the edge's first end is u's when some other edge of u shares that point
            for b3, m3, e3 in adj[u]:
                if e3 != e:
                    for end in (pts[e3][0], pts[e3][-1]):
                        if np.hypot(*(pts[e][0] - end)) < 1.0:
                            return True
                        if np.hypot(*(pts[e][-1] - end)) < 1.0:
                            return False
    # a dead end at u: away from it when the other end is shared
    for b, m, e2 in adj.get(u, ()):
        if e2 == e:
            for b3, m3, e3 in adj.get(b, ()):
                if e3 != e and min(np.hypot(*(pts[e][-1] - pts[e3][0])), np.hypot(*(pts[e][-1] - pts[e3][-1]))) < 1.0:
                    return True
    return False


class Net:
    """Least-cost travel on the 2x coarser grid of wear_paths: one search a destination (a heap over the grid: about 1 s, where the vectorised
    relaxation takes 10 on the sea's dear cells). Costs are cells' cost-metres a metre, as wear_paths' third round."""

    @staticmethod
    def grid(world, st, pw, wheels=False):
        c0, road = lg.coarse(st['cost'], pw['k'], 'max'), lg.coarse(st['trunk'].astype(np.float32), pw['k'], 'max') > 0
        # a worn way is easier than the ground it crosses, never easier than the built road (0.5); wheels and herds need a way: open ground is
        # three times a walker's cost to them and a footpath twice
        worn = np.maximum(c0 / (1.0 + pw['wear'] / (8.0 if 'people' not in world else 20.0)), 0.6)
        if wheels:
            worn = np.where(pw['rank'] >= 2, worn, np.where(pw['rank'] == 1, worn * 2.0, c0 * 3.0))
        return np.where(road, 0.5, worn)

    def __init__(self, world, st, pw, wheels=False):
        self.k, self.sp = pw['k'], pw['sp']
        self.cost = self.grid(world, st, pw, wheels)
        self.n0, self.n1 = self.cost.shape
        self.cache = {}
        # a rim of unreachable cells saves the bounds tests
        self.w = self.n1 + 2
        c = np.full((self.n0 + 2, self.w), np.inf)
        c[1:-1, 1:-1] = np.where(self.cost < 1e5, self.cost, np.inf)
        self._c = c.ravel().tolist()
        w = self.w
        self._nb = ((-w, 0.5), (w, 0.5), (-1, 0.5), (1, 0.5), (-w - 1, 0.7071), (-w + 1, 0.7071), (w - 1, 0.7071), (w + 1, 0.7071))

    def ij(self, x, y):
        return min(self.n0 - 1, max(0, int(y / self.sp))), min(self.n1 - 1, max(0, int(x / self.sp)))

    def _search(self, key, x, y):
        if key in self.cache:
            return self.cache[key]
        import heapq
        i, j = self.ij(x, y)
        src = (i + 1) * self.w + j + 1
        c, nb, inf = self._c, self._nb, math.inf
        D = [inf] * len(c)
        P = [-1] * len(c)
        D[src] = 0.0
        h = [(0.0, src)]
        push, pop = heapq.heappush, heapq.heappop
        while h:
            d, u = pop(h)
            if d > D[u]:
                continue
            cu = c[u] if c[u] < inf else 1.0      # (a place standing on a sea cell, a port's jetty: out of it on foot)
            for o, f in nb:
                v = u + o
                e = d + f * (cu + c[v])
                if e < D[v]:
                    D[v] = e
                    P[v] = u
                    push(h, (e, v))
        self.cache[key] = np.array(D, np.float64).reshape(self.n0 + 2, self.w)[1:-1, 1:-1], P
        return self.cache[key]

    def dist(self, key, x, y, cells, reach=None):
        """Cost in cells from each of `cells` (flat) to (x, y); inf where there is no way, or beyond `reach` metres straight off."""
        c = np.asarray(cells, np.int64)
        d = self._search(key, x, y)[0].ravel()[c]
        if reach is not None:
            i, j = self.ij(x, y)
            d = np.where(np.hypot(c // self.n1 - i, c % self.n1 - j) * self.sp > reach, np.inf, d)
        return d

    def resolve(self, log=None):
        return 0                       # (nothing is put off here: gridnet.BigNet)

    def path(self, key, x, y, fx, fy):
        """Cells from (fx, fy) to the destination, as flat indices; None when only the sea or navigable water would carry it."""
        D, P = self._search(key, x, y)
        i, j = self.ij(fx, fy)
        if not np.isfinite(D[i, j]):
            # the start stands on the sea (a port): from the nearest cell that has a way
            m = [(abs(a - i) + abs(b - j), a, b) for a in range(max(0, i - 6), min(self.n0, i + 7)) for b in range(max(0, j - 6), min(self.n1, j + 7)) if np.isfinite(D[a, b])]
            if not m:
                return None
            _, i, j = min(m)
        u, out = (i + 1) * self.w + j + 1, []
        while u >= 0:
            out.append((u // self.w - 1) * self.n1 + u % self.w - 1)
            u = P[u]
        return np.array(out, np.int64)


def nets(world, st, pw):
    """(walkers', wheels') travel on this world: searched in Python, or on a whole map by the compiled kernel in batches (gridnet)."""
    if st['lu'].size <= 4e6:
        return Net(world, st, pw), Net(world, st, pw, wheels=True)
    import gridnet
    return tuple(gridnet.BigNet(Net.grid(world, st, pw, w), pw['k'], pw['sp']) for w in (False, True))


def settled(both, fn, log=print):
    """fn(log) run until every way it asks for is known; the last run is the answer."""
    while True:
        said = []
        r = fn(said.append)
        if sum(n.resolve(log) for n in both) == 0:
            for q in said:
                log(q)
            return r


def ends_in(D, P, adj, pts, b, rect):
    """Where the whole map's road from D's source to node b runs inside the window: [((x, y) or None at the source, (x, y) or None at b, m before,
    m after)] -- None: that end lies inside."""
    path, u = [], b
    while u in P:
        u2, e = P[u]
        path.append(pts[e] if adj_first(adj, u2, e, pts) else pts[e][::-1])
        u = u2
    if not path:
        return []
    q = np.concatenate(path[::-1])
    x0, y0, x1, y1 = rect
    ins = (q[:, 0] > x0) & (q[:, 0] < x1) & (q[:, 1] > y0) & (q[:, 1] < y1)
    L = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
    out = []
    for i, j in np.nonzero(np.diff(np.concatenate([[0], ins.view(np.int8), [0]])))[0].reshape(-1, 2):
        j -= 1
        if L[j] - L[i] >= 200.0:
            out.append((None if i == 0 else tuple(q[i]), None if j == len(q) - 1 else tuple(q[j]), float(L[i]), float(L[-1] - L[j])))
    return out


def logged(world, seeds, graph, size, log=print):
    """The campaign's own trips (world['log'] = campaign_log.rates) as [(from xy, to xy, to key, kind, journeys a day, men, goods, beasts, m before)]
    in window metres, and the metres of road a party covers a day."""
    adj, pts, at = graph
    ox, oy = world['ox'], world['oy']
    rect = (ox, oy, ox + size, oy + size)
    by = {s['id']: s for s in seeds}
    src = {}
    for (a, b, kind, sea), r in world['log'].items():
        if not sea and a != b and kind in ('villagers', 'caravan', 'lord') and a in at and b in at:
            src.setdefault(a, []).append((b, kind, r))
    out, day, lost = [], [], 0.0
    for a in sorted(src):
        D, P = dijkstra(adj, at[a])
        done = {}
        for b, kind, (n, men, goods, beasts, h) in sorted(src[a], key=lambda t: (t[0], t[1])):
            m = D.get(at[b])
            if m is None:
                lost += n
                continue
            if kind == 'caravan' and h > 1:
                day.append((m / h * 24.0, n))
            if b not in done:
                done[b] = [(None, None, 0.0, 0.0)] if a in by and b in by else ends_in(D, P, adj, pts, at[b], rect)
            for A, B, d0, d1 in done[b]:
                fa = (by[a].get('gx', by[a]['x']), by[a].get('gy', by[a]['y'])) if A is None and a in by else (A[0] - ox, A[1] - oy) if A else None
                fb = (by[b].get('gx', by[b]['x']), by[b].get('gy', by[b]['y'])) if B is None and b in by else (B[0] - ox, B[1] - oy) if B else None
                if fa is None or fb is None:
                    continue
                clip = lambda p: (min(max(p[0], 30.0), size - 60.0), min(max(p[1], 30.0), size - 60.0))
                key = b if B is None else f'edge_{int(round(B[0] / 50))}_{int(round(B[1] / 50))}'
                out.append((clip(fa), clip(fb), key, kind, n, men, goods, beasts, d0, a, b, h, d0 + d1))
    v = np.array(sorted(day))
    day_m = float(v[np.searchsorted(np.cumsum(v[:, 1]), 0.5 * v[:, 1].sum()), 0]) if len(v) else DAY_M
    log(f'trade: {len(out)} ways of the logged campaign in this land, {sum(t[4] for t in out if t[3] == "caravan"):.1f} caravan and {sum(t[4] for t in out if t[3] == "villagers"):.1f} '
        f'villager journeys a day; {lost:.1f} a day between places no road joins; a caravan covers {day_m:.0f} m of road a day')
    return out, day_m


def gates(world, seeds):
    """Each settlement's own way out: the gate node of the built road graph when it has one (world['road_graph']), else its middle. s['gx'], s['gy']."""
    at = {}
    if world.get('road_graph'):
        for name, x, y in world['road_graph'].nodes.values():
            if name.startswith('gate:'):
                at[name[5:]] = (x, y)
    n = 0
    for s in seeds:
        s['gx'], s['gy'] = at.get(s['id'], (s['x'], s['y']))
        n += s['id'] in at
    return n


def flows(world, st, pw, camp, king, graph, net, wnet, log=print):
    """[dict(path, foot, cart, horse -- a day, both ways together --, why, at0: m walked since the last rest, night: whether some of them want a
    bed on the way)] and the households of each place."""
    seeds = [s for s in st['seeds'] if s['alive']]
    ox, oy, size = world['ox'], world['oy'], world['H'].shape[0] * world['sp']
    scale = TOWN_PEOPLE / TOWN_PROSPERITY
    n_g = gates(world, seeds)
    if n_g:
        log(f'trade: {n_g} of {len(seeds)} places have a gate on the road graph')
    for s in seeds:
        c = camp.get(s['id'])
        s['culture'] = (c or camp.get(s.get('parent') or '') or {}).get('culture', '')
        s['ppl'] = ((c['prosperity'] if c else TOWN_PROSPERITY) * scale if s['kind'] == 'town' else GARRISON if s['kind'] == 'castle' else
                    0.0 if s['kind'] == 'port' else c['hearth'] * HEAD * scale if c and c['hearth'] else s['hh'] * HEAD)
        s['homes'] = s['ppl'] / HEAD
    v = [s for s in seeds if s['kind'] != 'port']
    nn = float(np.median([min(math.hypot(a['x'] - b['x'], a['y'] - b['y']) for b in v if b is not a) for a in v]))
    comp = REAL_NN / nn
    by = {s['id']: s for s in seeds}
    towns = [s for s in seeds if s['kind'] == 'town']
    log(f'trade: {len(seeds)} places, {sum(s["ppl"] for s in seeds):.0f} people ({sum(s["ppl"] for s in towns):.0f} in {len(towns)} towns); neighbours '
        f'{nn:.0f} m apart (median) against {REAL_NN:.0f}: distances compressed {comp:.2f} times')
    F, lost, gone = [], 0, []
    lw, day_m = logged(world, seeds, graph, size, log) if world.get('log') and graph else ([], DAY_M)
    stage, rest = day_m, day_m / DRAUGHTS

    def add(N, key, to, frm, why, foot=0.0, cart=0.0, horse=0.0, at0=0.0, night=False, at0_bed=0.0, ab=('', ''), **more):
        nonlocal lost
        p = more.pop('way', None)
        if p is None:
            p = N.path(key, to[0], to[1], frm[0], frm[1])
        if p is None or len(p) < 2:
            lost += 1
            gone.append([why, ab[0], ab[1], round(more.get('journeys', 0.0), 3)])
            return
        F.append(dict(more, path=p, foot=foot, cart=cart, horse=horse, why=why, at0=at0, night=night, at0_bed=at0_bed, a=ab[0], b=ab[1]))
    # 1. the campaign's villagers: to the town their village sells in, with its goods; the town may lie beyond the window (by the whole map's roads)
    bound = trade_bound(camp, king)
    adj, pts, at = graph if graph else ({}, {}, {})
    cache = {}

    def beyond(a, b):
        """The place where the whole map's road from settlement a (in the window) to b leaves the window (window metres), or None."""
        if a not in at or b not in at:
            return None
        if b not in cache:
            cache[b] = dijkstra(adj, at[b])
        D, P = cache[b]
        u, last = at[a], None
        while u != at[b] and u in P:
            u2, e = P[u]
            q = pts[e] if adj_first(adj, u, e, pts) else pts[e][::-1]
            for x, y in q:
                if not (ox < x < ox + size and oy < y < oy + size):
                    return last
                last = (float(x) - ox, float(y) - oy)
            u = u2
        return None
    for s in seeds:
        if s['id'] in camp and camp[s['id']]['kind'] == 'village':
            t = s['market'] = bound.get(s['id'])
            if t and not lw:
                n, men, carts = villager_party(camp[s['id']])
                to = (by[t]['gx'], by[t]['gy']) if t in by else beyond(s['id'], t)
                if to:
                    add(wnet, t, to, (s['gx'], s['gy']), 'villagers to market', foot=2 * n * men, cart=2 * n * carts, ab=(s['id'], t), journeys=2 * n, men=men)
        elif s['kind'] == 'hamlet' and s.get('parent') in by:
            o = by[s['parent']]                     # a hamlet sells through its mother village, whose party carries it on
            add(net, o['id'], (o['gx'], o['gy']), (s['gx'], s['gy']), 'a hamlet to its village', foot=2 * s['homes'] * 52 / 365.0, ab=(s['id'], o['id']))
        # 2. daily life: kin, church and hire next door; the castle's own errands
        if s['kind'] in ('village', 'hamlet', 'castle'):
            for o in sorted((o for o in seeds if o is not s and o['kind'] in ('village', 'hamlet', 'castle')), key=lambda o: math.hypot(o['x'] - s['x'], o['y'] - s['y']))[:3]:
                add(net, o['id'], (o['gx'], o['gy']), (s['gx'], s['gy']), 'kin, church and hire', foot=2 * s['homes'] * KIN_TRIPS / 365.0, ab=(s['id'], o['id']))
        if s['kind'] == 'castle' and towns:
            t = min(towns, key=lambda t: math.hypot(t['x'] - s['x'], t['y'] - s['y']))
            add(wnet, t['id'], (t['gx'], t['gy']), (s['gx'], s['gy']), "the castle's errands", horse=2.0, cart=2 * GARRISON * (GRAIN_T + FUEL_T) / CART_T / 365.0, ab=(s['id'], t['id']))
    # 3. the towns' firewood from the worked woods, nearest in cost first, until each burns its fill or the woods in reach are used up
    k = net.k
    lu_c = st['lu'][::k, ::k][:net.n0, :net.n1]
    woods = np.isin(lu_c, [lg.LU.index('managed_wood'), lg.LU.index('wood')])
    tile = max(1, int(250 / net.sp))
    src = []
    for a in range(0, net.n0, tile):
        for b in range(0, net.n1, tile):
            m = woods[a:a + tile, b:b + tile]
            if m.sum() > 2:
                ci, cj = np.nonzero(m)
                src.append([a + int(np.median(ci)), b + int(np.median(cj)), m.sum() * (net.sp / 100.0) ** 2 * WOOD_T_HA])
    left = {t['id']: t['ppl'] * FUEL_T for t in towns}
    src_c = np.array([a * net.n1 + b for a, b, _ in src], np.int64)
    off = []
    for t in towns:
        d_ = wnet.dist(t['id'], t['x'], t['y'], src_c, DAY_M / 2) if src else []          # out and home in a day
        off += [(float(v), q, t['id']) for q, v in enumerate(d_) if np.isfinite(v)]
    off.sort()
    for d, q, tid in off:
        if left[tid] <= 0 or src[q][2] <= 0:
            continue
        take = min(left[tid], src[q][2])
        left[tid] -= take
        src[q][2] -= take
        add(wnet, tid, (by[tid]['gx'], by[tid]['gy']), ((src[q][1] + 0.5) * net.sp, (src[q][0] + 0.5) * net.sp), 'firewood', cart=2 * take / CART_T / 365.0, ab=(f'wood_{src[q][0]}_{src[q][1]}', tid))
    need = sum(t['ppl'] for t in towns) * FUEL_T
    log(f'trade: firewood {need - sum(left.values()):.0f} of {need:.0f} t a year from the window\'s woods (the rest comes by water or from beyond)')
    # 4. the merchants' caravans
    n_long = 0.0
    router = None
    if lw and world.get('road_graph'):
        import land_growth_roads as lgr
        router = lgr.Router(world['road_graph'])
    why_, on_ = {}, {}
    for fa, fb, key, kind, n, men, goods, beasts, d0, a_, b_, h_, out_ in lw:
        tag = dict(beyond=out_, ab=(a_, b_), journeys=n, men=men, goods=goods, beasts=beasts, hours=h_)
        cart = n * goods / (GOODS_CART * 10.0)
        if router:
            # off the road: the least-cost walk over the same land (its length; the game's native path), then the game's rule
            q_ = wnet.path(key, fb[0], fb[1], fa[0], fa[1])
            off_ = float(step_len(q_, net.n1, net.sp)[-1]) if q_ is not None and len(q_) > 1 else math.hypot(fa[0] - fb[0], fa[1] - fb[1]) * 1.15
            ids_, pl_, t_, o_, w_ = router.route(fa, fb, kind, off_)
            k_ = why_.setdefault(kind, {})
            k_[w_ or 'on the road'] = k_.get(w_ or 'on the road', 0.0) + n
            tag['edges'] = ids_
            if pl_ is not None:
                tag['way'] = lgr.cells(pl_, net)
        if kind == 'caravan':
            add(wnet, key, fb, fa, 'caravans', foot=n * men * 0.5, horse=n * men * 0.5, cart=cart, at0=min(d0, rest), night=True, at0_bed=d0 % stage, **tag)
            n_long += n
        else:
            add(wnet, key, fb, fa, 'villagers to market' if kind == 'villagers' else 'a lord and his men', foot=n * men * (1.0 if kind == 'villagers' else 0.6),
                horse=0.0 if kind == 'villagers' else n * men * 0.4, cart=cart, at0=min(d0, rest), **tag)
    if router:
        # by hours, not journeys: where a party is at any moment (a long way weighs more), within 60 m of a built road
        near_ = (lg._box_sum(lg.coarse(st['trunk'].astype(np.float32), net.k, 'max')[:net.n0, :net.n1] > 0, 2) > 0).ravel()
        for w_, k_ in (('villagers to market', 'villagers'), ('caravans', 'caravan'), ('a lord and his men', 'lord')):
            m_ = [(f['journeys'] * len(f['path']), float(near_[f['path']].mean())) for f in F if f['why'] == w_ and f.get('journeys')]
            if m_:
                log(f'roads: {k_}: {100 * sum(a_ * b_ for a_, b_ in m_) / sum(a_ for a_, _ in m_):.0f} % of their hours within 60 m of a built road')
    for k_, v_ in why_.items():
        t_ = sum(v_.values())
        log(f'roads: {k_}: ' + ', '.join(f'{w_} {100 * q_ / t_:.0f} %' for w_, q_ in sorted(v_.items(), key=lambda t: -t[1])) + f' of {t_:.1f} journeys a day')
    if graph and not lw:
        for A, B, n, d0, d1 in long_roads(camp, adj, pts, at, (ox, oy, ox + size, oy + size), log):
            ends = []
            for e in (A, B):
                if isinstance(e, str):
                    ends.append((by[e]['x'], by[e]['y'], e) if e in by else None)
                else:
                    ends.append((min(max(e[0] - ox, 30.0), size - 60.0), min(max(e[1] - oy, 30.0), size - 60.0), f'edge_{int(round(e[0] / 50))}_{int(round(e[1] / 50))}'))
            if None in ends:
                continue
            (ax, ay, _), (bx, by_, bk) = ends
            add(wnet, bk, (bx, by_), (ax, ay), 'caravans', foot=n * CARAVAN_MEN * 0.5, horse=n * CARAVAN_MEN * 0.5, cart=n * 5.0, beyond=d0 + d1,
                at0=min(d0, rest), night=True, at0_bed=d0 % stage)
            n_long += n
    log(f'trade: {len(F)} flows ({lost} could not be walked), {n_long:.1f} caravan journeys a day in or through the window')
    for f in F:
        road = wnet.cost.ravel()[f['path']] <= 0.5
        f['on_road'] = float(road.mean())
    for w in ('villagers to market', 'caravans'):
        L = sum(len(f['path']) for f in F if f['why'] == w)
        R = sum(f['on_road'] * len(f['path']) for f in F if f['why'] == w)
        log(f'trade: {w}: {100.0 * R / max(1, L):.0f} % of their way is on the built roads')
    return F, dict(not_walked=gone, day_m=day_m, comp=comp, nn=nn, people=sum(s['ppl'] for s in seeds))


def accumulate(F, net):
    T = {}
    for q in ('foot', 'cart', 'horse'):
        a = np.zeros(net.n0 * net.n1)
        for f in F:
            if f[q]:
                a[f['path']] += f[q]
        T[q] = a.reshape(net.n0, net.n1)
    return T


def step_len(p, n1, sp):
    i, j = p // n1, p % n1
    return np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(i), np.diff(j)) * sp)])


def buildable(world, st, net):
    """Coarse cells a house could stand on: every fine cell dry, gentle, not a settlement's own ground and not a carriageway."""
    ok = ~st['water'] & ~world['lock'] & (st['slope'] < 6.0) & ~st['wet'] & ~st['sea_m'] & (st['trunk'] == 0)
    if world.get('no_wild') is not None:
        ok &= ~world['no_wild']                       # (what the builder can stand: land_growth_map.use_built)
    return (lg.coarse(ok.astype(np.float64), net.k, 'mean') >= 0.5) & (lg.coarse(st['trunk'].astype(np.float64), net.k, 'max') == 0)


def road_cells(net, T, bld):
    """[(flat cell of the road, flat cell of the house site beside it)] -- a road cell with buildable ground next to it."""
    tot = T['foot'] + T['cart'] + T['horse']
    out = {}
    for a, b in np.argwhere(tot > 0.5):
        best = None
        for di in (-1, 0, 1):
            for dj in (-1, 0, 1):
                i, j = a + di, b + dj
                if (di or dj) and 0 <= i < net.n0 and 0 <= j < net.n1 and bld[i, j]:
                    d = abs(di) + abs(dj)
                    if best is None or d < best[0]:
                        best = (d, i * net.n1 + j)
        if best:
            out[int(a * net.n1 + b)] = best[1]
    return out


def alehouses(world, st, net, F, T, seeds, meta, bld, log=print):
    """Houses that live off drinkers: a settlement's own (nothing to build: its native scene has it) and wayside ones. Entry and exit: the best
    living opens; those that can no longer live close; until nobody else can."""
    n1, sp = net.n1, net.sp
    rest, stage = meta.get('day_m', DAY_M) / DRAUGHTS, meta.get('day_m', DAY_M)
    ncell = net.n0 * net.n1
    site = road_cells(net, T, bld)
    occ = [(f['path'], {'caravans': CARAVAN_SPEND, 'a lord and his men': LORD_SPEND, 'villagers to market': VILLAGER_SPEND}.get(f['why'], 1.0) * (f['foot'] + f['horse'] + f['cart']),
            f['at0'], f.get('at0_bed', 0.0), f['night'], f.get('beyond', 0.0)) for f in F]
    # every settlement serves drink where it can live off its own people and passers; its cells are those within 120 m of its middle
    R = max(1, int(round(120.0 / sp)))
    place = {}
    for s in seeds:
        if s['homes'] <= 0:
            continue
        i, j = net.ij(s['x'], s['y'])
        cells = [a * n1 + b for a in range(max(0, i - R), min(net.n0, i + R + 1)) for b in range(max(0, j - R), min(net.n1, j + R + 1)) if (a - i) ** 2 + (b - j) ** 2 <= R * R]
        place[s['id']] = dict(cells=cells, local=s['homes'] * DRINK_SHARE, own=True, x=s['x'], y=s['y'], beds=s['kind'] == 'town')
    hh_xy = [(s['x'], s['y'], s['homes']) for s in seeds if s['homes'] > 0]

    import land_growth_custom as lgc
    C = lgc.Custom(occ, ncell, n1, sp, rest, stage, step_len, CARAVAN_BEDS / CARAVAN_SPEND)
    houses = lgc.settle(C, [dict(p, id=k) for k, p in place.items()], site, hh_xy, n1, sp, rest, ALE_LIVING, LONE, BED_WORTH, INN_LODGERS, DRINK_SHARE,
                        lambda c, r: [a * n1 + b for a in range(c // n1 - r, c // n1 + r + 1) for b in range(c % n1 - r, c % n1 + r + 1) if 0 <= a < net.n0 and 0 <= b < n1],
                        log, DEBUG)
    way = [h for h in houses if not h['own']]
    log(f'trade: {sum(h["own"] for h in houses)} of {len(place)} settlements keep a house of their own; {len(way)} wayside houses can live, '
        f'{sum(h["beds"] for h in way)} of them with beds')
    return houses


def mills(world, st, net, seeds, meta, log=print):
    """A mill stands on the fall whose custom keeps a miller: households carry their grain to the mill that is nearest in cost."""
    H, sp_f = world['H'], world['sp']
    reach = MILL_REACH_KM * 1000.0 / meta['comp']
    cands = []
    # (a river line of the plan is a river only where the built water is: within 50 m)
    there = lg._box_sum(st['water'], max(1, int(50 / sp_f))) > 0
    for r in world['river']:
        pts = r['pts']
        if len(pts) < 4:
            continue
        ii = np.clip((pts[:, 1] / sp_f).astype(int), 0, H.shape[0] - 1); jj = np.clip((pts[:, 0] / sp_f).astype(int), 0, H.shape[1] - 1)
        hs = H[ii, jj]
        L = np.concatenate([[0.0], np.cumsum(np.hypot(*np.diff(pts, axis=0).T))])
        for q in range(0, len(pts), 2):
            if world['lock'][ii[q], jj[q]] or not there[ii[q], jj[q]] or not (0 < pts[q, 0] < H.shape[1] * sp_f and 0 < pts[q, 1] < H.shape[0] * sp_f):
                continue
            m = np.abs(L - L[q]) <= 150.0            # the fall a leat of 150 m either way can gather
            # the bed falls one way: what it drops between the reach's ends, not the bumps between
            a_, b_ = np.nonzero(m)[0][[0, -1]]
            fall, span = abs(float(hs[a_]) - float(hs[b_])), float(L[b_] - L[a_])
            # a stream's whole water; on a navigable river only a leat behind a wing weir (no weir across it: ships pass)
            wd = float(np.clip(0.25 * float(r['w'][min(q, len(r['w']) - 1)]), 12.0, 45.0)) if r['kind'] != 'navigable' else LEAT_W
            kw = 9.81 * wd * FLOW_D * FLOW_V * fall * WHEEL_EFF
            if span < 60 or kw < STONE_KW or fall < 0.3:
                continue
            tx, ty = pts[b_] - pts[a_]
            tl = math.hypot(tx, ty) or 1.0
            for sd in (1.0, -1.0):
                for off in np.arange(10.0, 260.0, sp_f / 2):              # the first dry ground out from the middle: the bank
                    x, y = float(pts[q, 0] - sd * ty / tl * off), float(pts[q, 1] + sd * tx / tl * off)
                    i, j = int(y / sp_f), int(x / sp_f)
                    if not (0 <= i < H.shape[0] and 0 <= j < H.shape[1]):
                        break
                    if st['water'][i, j]:
                        continue
                    # a leat can bring the water a little up the bank, not up a bluff
                    if not world['lock'][i, j] and st['slope'][i, j] < 10 and H[i, j] - hs[q] < 6.0:
                        cands.append((x, y, round(fall, 1), r['id'], round(kw, 1)))
                    break
    n_water = len(cands)
    # wind: open ground standing over its surroundings (the mean within 500 m), by the households of a people that builds windmills
    r_ = max(1, int(500.0 / sp_f))
    n_ = lg._box_sum(np.ones(H.shape, bool), r_)
    over = H - lg._box_sum(H, r_) / n_
    open_ = lg._box_sum(np.isin(st['lu'], [lg.LU.index('wood'), lg.LU.index('managed_wood')]), int(100 / sp_f)) == 0
    okw = (over > 4.0) & open_ & ~st['water'] & ~world['lock'] & (st['slope'] < 8) & (st['trunk'] == 0)
    t_ = max(1, int(150.0 / sp_f))
    for a in range(0, H.shape[0] - t_, t_):
        for b in range(0, H.shape[1] - t_, t_):
            m = np.where(okw[a:a + t_, b:b + t_], over[a:a + t_, b:b + t_], -1)
            if m.max() > 0:
                p_, q_ = np.unravel_index(int(m.argmax()), m.shape)
                cands.append(((b + q_ + 0.5) * sp_f, (a + p_ + 0.5) * sp_f, round(float(m.max()), 1), None, 0.0))
    hh = [s for s in seeds if s['homes'] > 0 and s['kind'] != 'town']
    D = np.full((len(hh), len(cands)), np.inf)
    c_c = np.array([(lambda q: q[0] * net.n1 + q[1])(net.ij(c[0], c[1])) for c in cands], np.int64)
    wind = np.array([c[3] is None for c in cands], bool)
    for a, s in enumerate(hh):
        if len(cands):
            D[a] = net.dist('at_' + s['id'], s['x'], s['y'], c_c, reach * 2) * net.sp         # (no cell is cheaper than half its metres)
            if s['culture'] not in WINDMILL_CULTURE:
                D[a, wind] = np.inf
    # a stream turns every day, the wind one in three: a household with a watermill in reach does not walk to a windmill of the same distance
    D = np.where(wind[None, :], D * 1.5, D) if cands else D
    homes = np.array([s['homes'] for s in hh])
    cur, chosen = np.full(len(hh), np.inf), []
    # entry: the fall that takes the most custom, weighed by the walk it saves them; exit: those left with too little
    for _ in range(4000):
        if not cands:
            break
        gain = ((D < reach) & (D < cur[:, None])) * homes[:, None] * (1.0 - D / reach).clip(0)
        got = (((D < reach) & (D < cur[:, None])) * homes[:, None]).sum(0)
        q = int(np.argmax(np.where(got >= MILL_HH, gain.sum(0), -1)))
        if got[q] < MILL_HH:
            break
        chosen.append(q)
        while True:
            E = D[:, chosen]
            own = np.where(E.min(1) < reach, E.argmin(1), -1)
            cust = np.array([homes[own == z].sum() for z in range(len(chosen))])
            if len(chosen) > 1 and cust.min() < MILL_HH:
                z = int(cust.argmin())
                dropped = chosen.pop(z)
                D[:, dropped] = np.inf          # it was tried and could not live
                continue
            break
        cur = D[:, chosen].min(1)
    E = D[:, chosen] if chosen else np.zeros((len(hh), 0))
    own = np.where(E.min(1) < reach, E.argmin(1), -1) if chosen else np.zeros(0, int)
    out = []
    for z, q in enumerate(chosen):
        c = cands[q]
        who = [hh[a]['id'] for a in range(len(hh)) if own[a] == z]
        out.append(dict(kind='mill' if c[3] is not None else 'windmill', x=c[0], y=c[1], fall=c[2], river=c[3], kw=c[4], homes=round(float(homes[own == z].sum())), serves=who))
    un = float(homes[own < 0].sum()) if len(own) else float(homes.sum())
    log(f'trade: {n_water} falls a wheel could use and {len(cands) - n_water} windy hills, {sum(o["kind"] == "mill" for o in out)} watermills and {sum(o["kind"] == "windmill" for o in out)} windmills can live; {un:.0f} of {homes.sum():.0f} households outside the towns have no mill in reach '
        '(querns and horse mills at home)')
    return out


def smiths(net, seeds, meta, houses, T, log=print):
    """A smith stands where enough ploughs and passing horses keep one: in the settlements (their own scenes) or at a wayside house's yard."""
    cand = [(s['x'], s['y'], s['id'], 0.0) for s in seeds if s['homes'] > 0]
    for h in houses:
        if not h['own']:
            # the horses' wear over the stretch of road whose travellers stop here (its drinkers over all who pass, of a rest's length)
            pas = float(sum(T[q].ravel()[h['cell']] for q in T))
            hor = float(T['horse'].ravel()[h['cell']] + T['cart'].ravel()[h['cell']]) * min(1.0, h['drinkers'] / max(pas, 1.0)) / DRAUGHTS
            # in households: a plough household has 12 shoeings a year; a day's way on the map is a real day's 30 km
            cand.append((h['x'], h['y'], 'wayside', hor * 365.0 * (30.0 / SHOE_KM) / 12.0))
    hh = [s for s in seeds if s['homes'] > 0 and s['kind'] != 'town']
    reach = 5000.0 / meta['comp']
    c_c = np.array([(lambda q: q[0] * net.n1 + q[1])(net.ij(c[0], c[1])) for c in cand], np.int64)
    D = np.array([net.dist('at_' + s['id'], s['x'], s['y'], c_c, reach * 2) * net.sp for s in hh])
    homes = np.array([s['homes'] for s in hh]); extra = np.array([c[3] for c in cand])
    # entry: where the walk saved is most, given a living there; exit: whoever is left with too little (each household takes the nearest)
    chosen, failed = [], set()
    cur = np.full(len(hh), reach)
    for _ in range(8000):
        gain = ((cur[:, None] - D).clip(0) * homes[:, None]).sum(0)
        got = ((D < cur[:, None]) * homes[:, None]).sum(0) + extra
        bad = got < SMITH_HH
        bad[chosen] = True
        bad[list(failed)] = True
        gain[bad] = -1
        q = int(np.argmax(gain))
        if gain[q] < 0:
            break
        chosen.append(q)
        E = D[:, chosen]
        own = np.where(E.min(1) < reach, E.argmin(1), -1)
        cust = np.array([homes[own == z].sum() + extra[chosen[z]] for z in range(len(chosen))])
        if cust.min() < SMITH_HH:
            failed.add(chosen.pop(int(cust.argmin())))
        cur = np.minimum(D[:, chosen].min(1), reach) if chosen else np.full(len(hh), reach)
    E = D[:, chosen] if chosen else np.full((len(hh), 1), np.inf)
    own = np.where(E.min(1) < reach, E.argmin(1), -1)
    way = [(cand[q], float(homes[own == z].sum()), [hh[a]['id'] for a in range(len(hh)) if own[a] == z]) for z, q in enumerate(chosen) if cand[q][2] == 'wayside']
    log(f'trade: {len(chosen)} smiths can live, {len(way)} of them at a wayside house')
    return [dict(kind='smithy', x=c[0], y=c[1], homes=round(n), serves=who, shoeings=round(c[3] * 12.0)) for c, n, who in way]


def crosses(world, st, net, T, seeds, meta, seed, log=print):
    """Crosses where people died: the window's accidental deaths on roads and water over the run's years, each met where the passers and the
    danger are, some marked by kin who could pay, some still standing."""
    rng = np.random.default_rng(seed + 17)
    n_d = meta['people'] * DEATHS * ROAD_SHARE * YEARS
    tot = T['foot'] + T['cart'] + T['horse']
    k = net.k
    river = (st['water'] & ~st['sea_m'])[::k, ::k][:net.n0, :net.n1]
    trunk = lg.coarse(st['trunk'].astype(np.float64), k, 'max')[:net.n0, :net.n1] > 0
    slope = lg.coarse(st['slope'], k, 'max')[:net.n0, :net.n1]
    woods = np.isin(st['lu'][::k, ::k][:net.n0, :net.n1], [lg.LU.index('managed_wood'), lg.LU.index('wood')])
    wood_near = lg._box_sum(woods, 3) > 6
    m_ = np.zeros(tot.shape, bool)
    for s in seeds:
        m_[net.ij(s['x'], s['y'])] = True
    far = lg.relax(np.ones(tot.shape), m_, max_pass=int(LONELY_M / net.sp) + 8)[0] * net.sp        # (inf: farther than anybody hears)
    lonely = wood_near & (far > LONELY_M)
    ford = river & ~trunk
    haz = np.where(ford, HAZ_FORD, np.where(slope > 8, HAZ_STEEP, 1.0)) + np.where(lonely, HAZ_ROB, 0.0)
    own = lg.coarse(world['lock'].astype(np.float64), k, 'max')[:net.n0, :net.n1] > 0
    w = (tot * haz * ~own).ravel()
    if w.sum() <= 0:
        return [], lonely
    n = rng.poisson(n_d * CROSS_SHARE * CROSS_LASTS)
    # deaths follow the people of the time (the run's growth and its hard century), what stands follows the age
    pop, yw = 1.0, []
    for q in range(int(YEARS / 25)):
        pop *= lg.HARD_STEP_CUT if q in lg.HARD_STEPS else lg.GROWTH
        yw.append(pop * math.exp(-(YEARS - 25 * q - 12) / CROSS_LIFE))
    yw = np.array(yw) / np.sum(yw)
    out = []
    for c in rng.choice(len(w), size=n, p=w / w.sum()):
        i, j = int(c // net.n1), int(c % net.n1)
        cause = 'drowned at the ford' if ford[i, j] else 'robbed and killed in the wood' if lonely[i, j] and rng.random() < HAZ_ROB / haz[i, j] else \
            'a cart went over on the hill' if slope[i, j] > 8 else 'died on the road'
        out.append(dict(kind='cross', x=float((j + 0.5) * net.sp), y=float((i + 0.5) * net.sp), cause=cause, year=int(rng.choice(len(yw), p=yw) * 25 + rng.integers(0, 25))))
    log(f'trade: {n_d:.0f} deaths on roads and water in {YEARS:.0f} years, {n} marked and still standing')
    return out, lonely


def lurks(net, T, lonely, seeds, log=print):
    """Where robbers would wait: passers with something to take (carts, riders) on a lonely wooded stretch; one score per stretch (R-125's input)."""
    v = np.where(lonely, T['cart'] * 3 + T['horse'] + 0.2 * T['foot'], 0.0)
    out, seen = [], np.zeros(v.shape, bool)
    for c in np.argsort(-v.ravel())[:max(4000, v.size // 60)]:
        i, j = int(c // net.n1), int(c % net.n1)
        if v[i, j] <= 0.5:
            break
        if seen[i, j]:
            continue
        # the whole connected stretch is one place: where the most passes
        st_, n = [(i, j)], 0
        while st_:
            a, b = st_.pop()
            if not (0 <= a < net.n0 and 0 <= b < net.n1) or seen[a, b] or v[a, b] <= 0.25 * v[i, j]:
                continue
            seen[a, b] = True
            n += 1
            st_ += [(a + da, b + db) for da in (-1, 0, 1) for db in (-1, 0, 1)]
        out.append(dict(kind='lurk', x=float((j + 0.5) * net.sp), y=float((i + 0.5) * net.sp), passers=round(float(v[i, j]), 1), cells=n))
    log(f'trade: {len(out)} lonely wooded stretches where robbing would pay')
    return out


def run(world, st, pw, modules, graph=None, seed=7, rates=None, log=print):
    """-> dict(T: traffic a day per coarse cell, flows, places: every place the passing trade keeps with its cause, meta)."""
    for k in rates or ():
        if k not in RATES:
            raise SystemExit(f'--trade-rates: no {k}')
    try:
        for k, v in (rates or {}).items():
            globals()[k] = RATES[k] * v
        camp, king = campaign(modules), kingdoms(modules)
        net, wnet = both = nets(world, st, pw)
        g = full_graph(*graph) if graph else None
        F, meta = settled(both, lambda lg_: flows(world, st, pw, camp, king, g, net, wnet, lg_), log)
        homes = []
        if world.get('people'):
            # run 7: the households outside the villages, then the ways worn by everybody's trips, then the trade again on those ways
            import land_growth_people as lgp
            homes = lgp.dwellings(world, st, pw, camp, world['people']['native'], log)
            pw = settled(both, lambda lg_: lgp.reworn(world, st, pw, F, homes, net, camp, lg_), log)
            homes = lgp.dwellings(world, st, pw, camp, world['people']['native'], log)      # (a way that is there now draws the door)
            net, wnet = both = nets(world, st, pw)
            F, meta = settled(both, lambda lg_: flows(world, st, pw, camp, king, g, net, wnet, lg_), log)
            pw = settled(both, lambda lg_: lgp.reworn(world, st, pw, F, homes, net, camp, lg_), log)
        T = accumulate(F, net)
        seeds = [s for s in st['seeds'] if s['alive']]
        bld = buildable(world, st, net)
        houses = alehouses(world, st, net, F, T, seeds, meta, bld, log)
        places = [dict(h) for h in homes]
        for h in houses:
            if not h['own']:
                i, j = divmod(h['site'], net.n1)
                a, b = divmod(h['cell'], net.n1)
                places.append(dict(kind='inn' if h['beds'] else 'alehouse', x=(j + 0.5) * net.sp, y=(i + 0.5) * net.sp, road=[(b + 0.5) * net.sp, (a + 0.5) * net.sp],
                                   cause_code='night' if h['beds'] else 'drink', drinkers=round(h['drinkers'], 1), lodgers=round(h['lodgers'], 1),
                                   cause=f'{h["drinkers"]:.0f} drinkers a day' + (f' and {h["lodgers"]:.0f} lodgers a night' if h['beds'] else '')
                                   + f' ({h["local"]:.0f} of them neighbours) keep a house here'))
        for m in settled(both, lambda lg_: mills(world, st, net, seeds, meta, lg_), log):
            places.append(dict(m, cause_code='grain', cause=f'{m["homes"]} households of {len(m["serves"])} places grind here: ' + (f'a fall of {m["fall"]} m, {m["kw"]} kW' if m['kind'] == 'mill' else f'{m["fall"]} m above the land round it, no fall of water nearer')))
        for s in settled(both, lambda lg_: smiths(net, seeds, meta, houses, T, lg_), log):
            places.append(dict(s, cause_code='shoeing', cause=f'{s["homes"]} households of {len(s["serves"])} places and {s["shoeings"]} shoeings a year from the road keep a smith here'))
        cr, lonely = crosses(world, st, net, T, seeds, meta, seed, log)
        places += [dict(q, cause_code={'drowned at the ford': 'drowned', 'robbed and killed in the wood': 'robbed_wood', 'a cart went over on the hill': 'cart_over'}.get(q['cause'], 'died_road')) for q in cr]
        places += [dict(q, cause_code='robbing', cause=f'{q["passers"]:.0f} worth robbing pass a day, out of earshot, in the wood') for q in lurks(net, T, lonely, seeds, log)]
        return dict(net=net, pw=pw, homes=homes, T=T, flows=F, places=places, houses=houses, meta=dict(meta, sp=net.sp, rates=rates or {}))
    finally:
        for k, v in RATES.items():
            globals()[k] = v


def save(out, r):
    np.savez_compressed(os.path.join(out, 'land_growth_traffic.npz'), sp=r['meta']['sp'], **{k: v.astype(np.float32) for k, v in r['T'].items()})
    json.dump(dict(meta=r['meta'], places=r['places'], own=[dict(id=h['id'], drinkers=h['drinkers'], lodgers=h['lodgers']) for h in r['houses'] if h['own']]),
              open(os.path.join(out, 'land_growth_trade.json'), 'w'), indent=1, default=float)
