"""R-122, run 7's causes (LAND_GROWTH_SIM.md 10.2): what each village makes shapes its land; households its native scene has no house for live
outside it, where a year's trips cost them least; paths are worn by the trips people really make. Off unless land_growth.py --people is given.

Nothing here is a gap, a cap or a count to reach. A household's claim on its land is what keeps the next one away."""
import math

import numpy as np

import land_growth as lg
import land_growth_trade as tr

# ---- what a village makes: arable, pasture, managed wood and its special crop, shares of a household's 17 ha (the run's total a household stays) ----
# (the game's village types; a village that sells grain ploughs, one that sells wool grazes, one that sells iron burns wood)
MIX = {'wheat_farm': (11, 3, 3, None, 0), 'sheep_farm': (3, 12, 2, None, 0), 'cattle_farm': (4, 11, 2, None, 0), 'swine_farm': (6, 4, 7, None, 0),
       'vineyard': (6, 3, 3, 'vine', 5), 'olive_trees': (6, 3, 3, 'olive', 5), 'flax_plant': (7, 4, 3, 'flax', 3), 'silk_plant': (7, 4, 3, 'mulberry', 3),
       'date_farm': (6, 4, 3, 'date', 4), 'lumberjack': (4, 3, 10, None, 0), 'clay_mine': (6, 5, 6, None, 0), 'salt_mine': (5, 5, 7, None, 0),
       'iron_mine': (4, 4, 9, None, 0), 'silver_mine': (4, 4, 9, None, 0), 'europe_horse_ranch': (4, 12, 1, None, 0), 'steppe_horse_ranch': (2, 15, 0, None, 0),
       'desert_horse_ranch': (2, 15, 0, None, 0), 'battanian_horse_ranch': (4, 12, 1, None, 0), 'sturgian_horse_ranch': (4, 12, 1, None, 0),
       'vlandian_horse_ranch': (4, 12, 1, None, 0), 'fisherman': (6, 6, 5, None, 0), 'trapper': (4, 3, 10, None, 0), 'whaler': (4, 6, 7, None, 0),
       'walrus_hunter': (3, 8, 6, None, 0)}
DEFAULT = (9, 5, 3, None, 0)                # the run's own: castles, towns, a hamlet takes its village's
CROPS = ['', 'vine', 'olive', 'flax', 'mulberry', 'date']
VILLAGE_CULTURE = {'vine': (4.0, 18.0, True), 'olive': (3.0, 20.0, True), 'flax': (0.0, 4.0, False), 'mulberry': (0.0, 10.0, False), 'date': (0.0, 6.0, False)}
#                   slope from and to (degrees), and whether it wants the sun (a slope that falls to the south)
# ---- households outside the village ----
HOMES_HEARTH = None                         # houses a hearth: the map's own (native houses over hearths of the villages that were harvested)
LANDLESS = 0.4                              # cottagers: of the households, those who live by wages and trade, not by land (English surveys: 0.4-0.5)
# a year's walks a household makes from its door, there and back, by what it goes for; a holder's and a cottager's
TRIPS = {'field': (400.0, 60.0), 'water': (300.0, 300.0), 'village': (110.0, 300.0), 'road': (60.0, 200.0), 'neighbour': (150.0, 200.0)}
WELL_M = 250.0                              # a well costs less than a year's walks to water farther than this
TOFT = math.sqrt(lg.GARDEN_HA * 1e4)      # m: a household's garden (the run's own 0.15 ha) as a square; the next house stands beyond it
PEAK = 1.0 / lg.HARD_TOTAL   # people before the hard century over people now (the run's own numbers)
CENTURY = (200, 300)        # the years the hard century's households left in, one by one (run 8: not all in year 200)


def leave_years(lefts):
    """{household index: year it left} for a village's leavers (indices in the order they settled): the last to settle (the worst
    placed) left first, the first-settled of them last, evenly through CENTURY."""
    return {h: int(round(CENTURY[0] + (CENTURY[1] - CENTURY[0]) * (r + 0.5) / len(lefts))) for r, h in enumerate(sorted(lefts, reverse=True))}
TOWN_HOMES = 3.0          # households a house of a town holds (two or three floors, back houses); the rest live outside the wall: gardeners, carters
HOLD_HA = 14.0                              # arable, pasture and meadow of a holder's household
# ---- wear: passers a day both ways that keep a way open; a cart cuts as twenty feet ----
CART_FEET = 20.0
WEAR = [('footpath', 1.0), ('track', 6.0), ('lane', 30.0), ('road', 110.0)]


def mix_of(s, camp, by):
    c = camp.get(s['id'])
    if s['kind'] == 'hamlet' and s.get('parent') in camp:
        c = camp[s['parent']]
    t = (c or {}).get('type', '')
    return MIX.get(t, DEFAULT), t


def needs(s, people):
    """(arable, pasture, wood ha a household, special crop, ha of it) of a seed."""
    m, t = mix_of(s, people['camp'], None)
    s['makes'] = t
    return m


def sun(H, sp):
    """1 where the ground falls to the south, 0 to the north (rows grow north), 0.5 on the flat."""
    gy, gx = np.gradient(H, sp)
    g = np.hypot(gx, gy)
    return np.where(g > 0.01, 0.5 + 0.5 * gy / np.maximum(g, 1e-6), 0.5)


def crop_score(kind, st_slope, soil, wet, dist_w, sun_):
    lo, hi, warm = VILLAGE_CULTURE[kind]
    ok = (st_slope >= lo) & (st_slope <= hi)
    s = np.clip(soil, 0.2, 1.0) * (sun_ if warm else 1.0)
    if kind in ('flax', 'date', 'mulberry'):
        s = s * np.clip(1.5 - dist_w / 400.0, 0.2, 1.0)
    return np.where(ok & (~wet if warm else np.ones(ok.shape, bool)), s, 0.0)


def homes_hearth(camp, native):
    v = [(native[s], c['hearth']) for s, c in camp.items() if c['kind'] == 'village' and native.get(s) and c['hearth'] > 0]
    return (sum(a for a, _ in v) / sum(b for _, b in v)) if v else 0.054


RULE = 'hearths'        # 'weighted': a village's households are its houses shown x its hearths over the median village's


def outside(seeds, camp, native, log=print):
    """{seed id: (households outside its native scene now, at the peak before the hard century)}: the village's homes (hearths x the map's houses a
    hearth) over its houses. A village whose scene shows more than its hearths keeps them all in."""
    k = HOMES_HEARTH or homes_hearth(camp, native)
    med = float(np.median([n for s, n in native.items() if camp.get(s, {}).get('kind') == 'village'] or [18.0]))
    med_h = float(np.median([c['hearth'] for c in camp.values() if c['kind'] == 'village' and c['hearth'] > 0] or [304.0]))
    out = {}
    for s in seeds:
        c = camp.get(s['id'])
        if not c or c['kind'] != 'village' or not s['alive']:
            continue
        n = native.get(s['id'], med)
        s['scene_houses'] = n
        home = c['hearth'] * k if RULE == 'hearths' else n * c['hearth'] / med_h
        out[s['id']] = max(0.0, home - n), max(0.0, home * PEAK - n)
    for s in seeds:
        # a town's people outside its wall: as many as its houses cannot hold, all by wages and trade
        c = camp.get(s['id'])
        if c and c['kind'] == 'town' and s['alive'] and native.get(s['id']):
            h = c['prosperity'] * tr.TOWN_PEOPLE / tr.TOWN_PROSPERITY / tr.HEAD
            s['scene_houses'] = native[s['id']] * TOWN_HOMES
            # (a town fills again from the country after a bad century: nobody's place outside it stands empty)
            out[s['id']] = (max(0.0, h - s['scene_houses']),) * 2
    log(f'people: {k:.4f} houses a hearth (the map\'s villages), a village scene shows {med:.0f}; {sum(v[0] for v in out.values()):.0f} households of '
        f'{sum(v[0] > 0 for v in out.values())} villages (of {len(out)}) live outside, {sum(v[1] for v in out.values()):.0f} before the hard century')
    return out


def dwellings(world, st, pw, camp, native, log=print):
    """[dict(kind 'farmstead' / 'cottage' / 'hamlet_house', x, y, of, landless, claim...)] the households outside, each where its year costs
    least, in turn: every holder takes the nearest unheld farmland round its door (its claim is what keeps the next away), a cottager takes none."""
    H, sp, lu = world['H'], world['sp'], st['lu']
    n0, n1 = lu.shape
    seeds = [s for s in st['seeds'] if s['alive']]
    by = {s['id']: k for k, s in enumerate(st['seeds'])}
    cell_ha = sp * sp / 10000.0
    k = pw['k']
    up = lambda a: np.kron(a, np.ones((k, k)))[:n0, :n1]
    way = np.full(lu.shape, False)
    q = up(pw['rank'] >= 2)
    way[:q.shape[0], :q.shape[1]] = q > 0
    way |= st['trunk'] > 0
    D_way = (lg.relax(np.ones(lu.shape), way, max_pass=120) if lu.size <= 4e6 else __import__('gridcost').multi(np.ones(lu.shape, np.float32), np.where(way, 0, -1), 120.0))[0]
    D_way = np.where(np.isfinite(D_way), D_way, 120.0) * sp
    BUILD = ~st['water'] & ~world['lock'] & ~st['wet'] & ~st['sea_m'] & (st['slope'] < 6.0) & (st['trunk'] == 0) & (lg._box_sum(st['trunk'] > 0, 1) == 0)
    if world.get('no_piece') is not None:
        BUILD = BUILD & ~world['no_piece']          # (what the builder can stand: land_growth_map.use_built)
    FARM = np.isin(lu, [lg.LU.index(v) for v in ('arable', 'pasture', 'meadow', 'garden')])
    WATER_M = np.minimum(st['dist_w'], WELL_M)
    DWAY, LAB = D_way, st['lab']
    cells_of = None
    if lu.size > 4e6:
        o_ = np.argsort(LAB.ravel(), kind='stable')
        b_ = np.searchsorted(LAB.ravel()[o_], np.arange(len(st['seeds']) + 1))
        cells_of = [o_[b_[q]:b_[q + 1]] for q in range(len(st['seeds']))]
    hom = outside(st['seeds'], camp, native, log)
    out, skipped, none = [], 0, {}
    for sid, (n_out, n_peak) in sorted(hom.items()):
        s = st['seeds'][by[sid]]
        # its own hamlets house some of them
        kids = [o for o in seeds if o.get('parent') == sid and o['kind'] == 'hamlet']
        n_out -= sum(o['hh'] for o in kids)
        n_peak -= sum(o['hh'] for o in kids)
        now = max(0, int(math.floor(n_out + 0.5)))
        todo = max(now, int(math.floor(n_peak + 0.5)))          # everybody who lived there at the peak; the last to settle left
        if todo <= 0:
            continue
        # its land's box: everything below is worked out there
        all_i, all_j = np.nonzero(st['lab'] == by[sid]) if cells_of is None else np.unravel_index(cells_of[by[sid]], lu.shape)
        if not len(all_i):
            skipped += todo
            continue
        a_0, a_1, b_0, b_1 = max(0, all_i.min() - 45), all_i.max() + 46, max(0, all_j.min() - 45), all_j.max() + 46
        bx = np.s_[a_0:a_1, b_0:b_1]
        mine, build, farm, tdist, D_way, water_m = (A[bx] for A in (st['lab'] == by[sid] if cells_of is None else LAB, BUILD, FARM, st['tdist'], DWAY, WATER_M))
        if cells_of is not None:
            mine = mine == by[sid]
        i, j = np.nonzero(mine & build)
        if not len(i):
            skipped += todo
            continue
        fi, fj = np.nonzero(mine & farm)
        if not len(fi):
            skipped += todo
            continue
        # the households in the village hold the land nearest it; those outside share what is left
        total = len(fi) * cell_ha
        inside = s.get('scene_houses', 18.0)
        town = s['kind'] == 'town'
        hold = max(1, int(min(HOLD_HA, total * 0.9 / max(1.0, inside + todo)) / cell_ha))
        order = np.argsort(tdist[fi, fj])
        taken = np.zeros(mine.shape, bool)
        n_in = min(len(order), int(inside * hold))
        taken[fi[order[:n_in]], fj[order[:n_in]]] = True
        r = max(2, int(math.sqrt(hold * 2.0) / 1.2))
        holders = 0 if town else int(round(todo * (1.0 - LANDLESS)))
        stay = 0 if town else int(round(now * (1.0 - LANDLESS)))               # (of each kind, those who came first stayed)
        homes = []
        # who left, and when: the last to settle (the worst placed: the farthest, the least land) left first, then the next, through the century
        lefts = [h for h in range(todo) if (h >= stay if h < holders else h - holders >= now - stay)]
        when = leave_years(lefts)
        for h in range(todo):
            landless = h >= holders
            left = h >= stay if not landless else h - holders >= now - stay
            T = {a: v[1 if landless else 0] for a, v in TRIPS.items()}
            free = farm & mine & ~taken
            dens = lg._box_sum(free, r) / float((2 * r + 1) ** 2)
            walk = math.sqrt(hold * sp * sp / math.pi) * 0.67
            d_field = walk / np.sqrt(np.clip(dens[i, j], 0.02, 1.0))          # the thinner the free land, the longer the walk to one's own
            cost = T['field'] * d_field if not landless else T['field'] * 200.0
            cost = cost + T['water'] * water_m[i, j] + T['village'] * tdist[i, j] + T['road'] * D_way[i, j]
            if homes:
                hx, hy = np.array([x for x, _ in homes]) - b_0 * sp, np.array([y for _, y in homes]) - a_0 * sp
                d_n = np.min(np.hypot((j[:, None] + 0.5) * sp - hx[None], (i[:, None] + 0.5) * sp - hy[None]), axis=1)
                cost = cost + T['neighbour'] * np.minimum(d_n, tdist[i, j])
                cost[d_n < TOFT] = np.inf            # (a house's own ground: its garden)
            else:
                cost = cost + T['neighbour'] * tdist[i, j]
            q = int(np.argmin(cost))
            if not np.isfinite(cost[q]):
                skipped += 1
                none[sid] = none.get(sid, 0) + 1
                continue
            x, y = (j[q] + b_0 + 0.5) * sp, (i[q] + a_0 + 0.5) * sp
            homes.append((x, y))
            why = f'{"a cottager" if landless else "a holder"} of {sid}: {tdist[i[q], j[q]]:.0f} m to the village, {D_way[i[q], j[q]]:.0f} m to a way, {water_m[i[q], j[q]]:.0f} m to water'
            got = 0
            if not landless:
                a0, a1, b0, b1 = max(0, i[q] - 40), i[q] + 41, max(0, j[q] - 40), j[q] + 41
                sub = free[a0:a1, b0:b1]
                ci, cj = np.nonzero(sub)
                d = np.hypot(ci + a0 - i[q], cj + b0 - j[q])
                o = np.argsort(d)[:hold]
                taken[ci[o] + a0, cj[o] + b0] = True
                got = len(o)
                why += f', {got * cell_ha:.1f} ha round it'
            out.append(dict(kind='deserted' if left else 'cottage' if landless else 'farmstead', x=float(x), y=float(y), of=sid, landless=landless, claim_ha=round(got * cell_ha, 1), cause_code='holder' if not landless else 'cottager' if not town else 'carter' if D_way[i[q], j[q]] < 60.0 else 'gardener', cause=why, founded=int(round(200.0 * (h + 0.5) / max(1, todo))),
                            fate='deserted' if left else 'lived_in', changed=when.get(h, CENTURY[0]) if left else None))
        s['out_homes'] = now
    if none:
        log(f'people: no ground left for {none} (their land is full, steep, wet or built)')
    clusters(out)
    live = [o for o in out if o['fate'] == 'lived_in']
    log(f'people: {len(live)} dwellings outside the villages ({sum(o["landless"] for o in live)} cottagers), {len(out) - len(live)} deserted in the hard century; {skipped} found no ground; '
        f'{len({o["hamlet"] for o in live if o["hamlet"]})} hamlets of three or more, {len({o["hamlet"] for o in out if o["hamlet"] and o["fate"] != "lived_in"} - {o["hamlet"] for o in live})} all deserted')
    return out


HAMLET_M = 60.0          # m from door to door at which neighbours make one place


def clusters(homes):
    """Three dwellings or more, each within HAMLET_M of the next, are a hamlet: 'hamlet' = its id on each of them, else ''."""
    par = list(range(len(homes)))

    def root(a):
        while par[a] != a:
            par[a] = par[par[a]]
            a = par[a]
        return a
    for a in range(len(homes)):
        for b in range(a):
            if math.hypot(homes[a]['x'] - homes[b]['x'], homes[a]['y'] - homes[b]['y']) <= HAMLET_M:
                par[root(a)] = root(b)
    g = {}
    for a in range(len(homes)):
        g.setdefault(root(a), []).append(a)
    k = 0
    for r in sorted(g):
        big = len(g[r]) >= 3
        for a in g[r]:
            homes[a]['hamlet'] = f'hamlet_{k}' if big else ''
        k += big


def reworn(world, st, pw, F, homes, net, camp, log=print):
    """The path network worn by the trips people make a year (the caller runs it again on the ways it made): the trade's flows on their own
    costs, the households' to their village, water and fields. A path is as broad as what it carries a day."""
    sp, n0, n1 = net.sp, net.n0, net.n1
    by = {s['id']: s for s in st['seeds']}
    wear = np.zeros(n0 * n1)
    paths = []

    def walk(key, to, frm, foot, cart=0.0):
        p = net.path(key, to[0], to[1], frm[0], frm[1])
        if p is not None and len(p) > 1:
            paths.append((p, foot, cart))
    for f in F:
        paths.append((f['path'], f['foot'] + f['horse'], f['cart']))
    for h in homes:
        if h.get('fate') == 'deserted':
            continue
        s = by[h['of']]
        t = (s.get('gx', s['x']), s.get('gy', s['y']))
        foot = (TRIPS['village'][1 if h['landless'] else 0] + TRIPS['road'][1 if h['landless'] else 0]) * 2 / 365.0
        walk('v_' + s['id'], t, (h['x'], h['y']), foot)
    # the village's own people to their fields: a furlong block each 250 m, by its size
    k = net.k
    ar = st['lu'][::k, ::k][:n0, :n1] == lg.LU.index('arable')
    lab = st['lab'][::k, ::k][:n0, :n1]
    tile = max(1, int(250 / sp))
    for a in range(0, n0, tile):
        for b in range(0, n1, tile):
            m = ar[a:a + tile, b:b + tile]
            if m.sum() > 4 and lab[a:a + tile, b:b + tile][m].max() >= 0:
                q_ = lab[a:a + tile, b:b + tile][m]
                o = np.bincount(q_[q_ >= 0]).argmax()
                s = st['seeds'][o]
                ci, cj = np.nonzero(m)
                foot = float(m.sum()) * (sp / 100.0) ** 2 * 40.0 / 365.0 * 2           # 40 man-days a hectare a year, there and back
                walk('v_' + s['id'], (s.get('gx', s['x']), s.get('gy', s['y'])), ((b + int(np.median(cj)) + 0.5) * sp, (a + int(np.median(ci)) + 0.5) * sp), foot)
    cells = np.zeros(n0 * n1)
    for p, foot, cart in paths:
        cells[p] += foot + CART_FEET * cart
    rank = np.zeros((n0, n1), np.int8)
    day = cells.reshape(n0, n1)
    for q, (_, th) in enumerate(WEAR):
        rank[day >= th] = q + 1
    own = lg.coarse(world['lock'].astype(np.float32), net.k, 'mean')[:n0, :n1] > 0.5
    rank[own & ~(lg.coarse(st['trunk'].astype(np.float32), net.k, 'max')[:n0, :n1] > 0)] = 0      # (its native scene has its own ways)
    traces = [[(int(c // n1), int(c % n1)) for c in p] for p, _, _ in paths]
    km = {name: round(float((rank == q + 1).sum()) * sp / 1000.0, 1) for q, (name, _) in enumerate(WEAR)}
    log(f'people: worn by {len(paths)} trips, km by rank {km}')
    # the built roads are there already: a path is drawn only where none runs (a cell of one or next to it)
    road = lg.coarse(st['trunk'].astype(np.float32), net.k, 'max')[:n0, :n1] > 0
    by_road = lg._box_sum(road, 1) > 0
    km = {name: round(float(((rank == q + 1) & ~by_road).sum()) * sp / 1000.0, 1) for q, (name, _) in enumerate(WEAR)}
    log(f'people: off the built roads, km by rank {km}')
    chains = lg.chains_of(traces, rank, sp, by_road)
    join(chains, by_road, world['roads'], sp)
    return dict(pw, wear=day, rank=rank, chains=chains)


JOIN_M = 70.0


def join(chains, by_road, roads, sp):
    """A path's end that has come to a built road goes on to the road's own line (the road graph joins them there)."""
    if not roads:
        return
    R = np.concatenate([r['pts'] for r in roads])
    n0, n1 = by_road.shape
    for c in chains:
        for end in (0, -1):
            x, y = c['pts'][end]
            i, j = min(n0 - 1, max(0, int(y / sp))), min(n1 - 1, max(0, int(x / sp)))
            if not by_road[i, j]:
                continue
            d = np.hypot(R[:, 0] - x, R[:, 1] - y)
            q = int(d.argmin())
            if d[q] < JOIN_M:
                c['pts'].insert(0 if end == 0 else len(c['pts']), (float(R[q, 0]), float(R[q, 1])))
