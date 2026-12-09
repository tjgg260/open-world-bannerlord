"""Seeded faults at scale and the scoreboard (R-132 M3; plan 8.3 step 1).

  python -I faults.py run <module> <world> [--n 40] [--seed 7] [--only S1,W2,...] [--out SCOREBOARD.md]   (a no-game slot)

Each fault class picks clean things (the rule does not list them as built), puts in one fault of a known size, and runs the
rule's own code on them, in memory: instances are moved in W.M, tables are changed through the rule module's reader, the
ground through grounds.fine. A trial is caught when the rule lists that thing (at its place) after the fault. Sizes are set
round each rule's threshold; the gate (plan M3) is 100 % caught at twice the threshold ('2x' in the table). The untouched
world's false alarms on the same picks are counted too (a pick the rule lists before any fault is not used, and counted).

The scoreboard (markdown) lists per class: rule, sizes, seeded, caught, the rate, and PASS/FAIL at twice the threshold."""
import copy
import math
import os
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..'))
import grounds  # noqa: E402
import kit  # noqa: E402
import rules  # noqa: E402

NL = chr(10)


class Ctx:
    def __init__(self, M, world, W, lib, rng, n, threads=4, log=print):
        self.M, self.world, self.W, self.lib, self.rng, self.n, self.threads, self.log = M, world, W, lib, rng, n, threads, log
        self.rows = []          # (class, rule, size, two_x (bool: at or past twice the threshold), caught, note)
        self.alarms = {}        # class -> picks the rule listed before any fault

    def add(self, cls, rule, size, two_x, caught, note=''):
        self.rows.append((cls, rule, size, two_x, bool(caught), note))
        if two_x and not caught:
            print(f'  MISS at 2x: {rule} {cls} size {size} {note}', flush=True)


def sizes_for(ctx, sizes, k):
    """k trials spread over the sizes, in a seeded order."""
    s = [sizes[i % len(sizes)] for i in range(k)]
    ctx.rng.shuffle(s)
    return s


def pick(ctx, pool, k, repeat=False):
    """k of pool in a seeded order; with repeat, a pool smaller than k is cycled (for table and ground faults, where each
    trial starts from a clean copy, so a thing may take several faults of different sizes)."""
    pool = list(pool)
    if len(pool) <= k:
        if not repeat or not pool:
            return pool
        out = []
        while len(out) < k:
            out += [pool[i] for i in ctx.rng.permutation(len(pool))]
        return out[:k]
    return [pool[i] for i in ctx.rng.choice(len(pool), size=k, replace=False)]


# ---------------------------------------------------------------------------------------------------------------- instances

def clean_seated(ctx, k):
    """k judged pieces S1 calls seated (base median within S1_GAP), and their underside records."""
    W = ctx.W
    J = rules.judged_instances(W)
    cand = pick(ctx, J, k * 25)
    U = rules.underside(ctx.M, ctx.world, W, ctx.lib, [i for i, _ in cand], 'fine', ctx.threads)
    good, bad = [], 0
    for i, c in cand:
        u = U.get(i)
        if u is None or not u['under'] or u['nog'] >= u['under']:
            continue
        if rules.s1_bad(u, c)[0]:
            bad += 1
            continue
        if abs(u['gap_med']) <= rules.S1_GAP:
            good.append((i, c))
    ctx.alarms['lift'] = bad
    return good[:k]


def f_lift(ctx):
    """S1: a seated piece lifted 0.15-20 m (threshold 0.3 m: 2x is 0.6)."""
    W = ctx.W
    picks = clean_seated(ctx, ctx.n)
    d = sizes_for(ctx, [0.15, 0.3, 0.45, 0.6, 1.0, 5.0, 20.0], len(picks))
    M0 = W.M.copy()
    for (i, _), dz in zip(picks, d):
        W.M[i][2, 3] += dz
    U = rules.underside(ctx.M, ctx.world, W, ctx.lib, [i for i, _ in picks], 'fine', ctx.threads)
    W.M[:] = M0
    for (i, c), dz in zip(picks, d):
        u = U.get(i)
        ctx.add('lift a piece', 'S1', dz, dz >= 2 * rules.S1_GAP, u is not None and u['under'] and rules.s1_bad(u, c)[0])
    return picks


def f_sink(ctx, picks):
    """S2: a seated piece sunk by a share of its own height (ours: over half under is a finding; 2x: all of it)."""
    W = ctx.W
    ours = [(i, c) for i, c in picks if c == 'ours']
    natv = [(i, c) for i, c in picks if c != 'ours']
    for group, bar in ((ours, rules.S2_OURS), (natv, 0.75)):
        if not group:
            continue
        fr = sizes_for(ctx, [0.3, 0.6, 0.8, 1.0, 1.2], len(group))
        M0 = W.M.copy()
        hs = []
        for (i, _), f in zip(group, fr):
            meta, ms = W.shapes[int(W.shape[i])]
            T = ctx.lib.shape(meta, list(ms) if ms else None).reshape(-1, 3)
            V = T @ W.M[i][:, :3].T
            h = float(V[:, 2].max() - V[:, 2].min()) if len(V) else 0.0
            hs.append(h)
            Vw = V + W.M[i][:, 3]
            gv = grounds.fine(ctx.M, ctx.world, (Vw[:, 0].min() - 2, Vw[:, 1].min() - 2, Vw[:, 0].max() + 2, Vw[:, 1].max() + 2)).at(Vw[:, 0], Vw[:, 1]) if len(Vw) else np.zeros(1)
            fall = float(np.nanmax(gv) - np.nanmin(gv)) if np.isfinite(gv).any() else 0.0
            W.M[i][2, 3] -= f * (h + fall) + 0.06      # (the ground's fall under it too: at 1.0 the whole piece is under on a slope)
        r = rules.s2(ctx.M, ctx.world, W, ctx.lib, 'fine', idx=group)
        W.M[:] = M0
        hit = {g['id'].split(':', 1)[1] for g in r.findings}
        for (i, c), f in zip(group, fr):
            ctx.add('sink a piece (' + ('ours' if c == 'ours' else 'native') + ')', 'S2', f, f >= min(1.0, 2 * bar), W.rows[i][2] in hit)


def water_spots(ctx, k):
    """k river points (x, y, level, ground) from the ribbons: the water over the ground by 0.5 m or more."""
    import water
    S = rules.ribbons(ctx.M, ctx.world)
    G = grounds.fine(ctx.M, ctx.world)
    rd = water.field(ctx.M, ctx.world)
    out = []
    for s in pick(ctx, [s for s in S if not s['fall']], k * 4):
        g = float(G.at(np.array([s['x']]), np.array([s['y']]))[0])
        lv = rd.at_scene(s['x'], s['y'])[1] if rd is not None else s['W']
        if g == g and s['W'] - g >= 0.5 and lv is not None and abs(lv - s['W']) <= 0.05:    # (the played field has the river there)
            out.append((s['x'], s['y'], lv if lv is not None else s['W'], g))   # the played level
    return out[:k]


def f_in_water(ctx, picks):
    """W8: a piece moved into a river with its lowest point under the water by 0.1-2 m (threshold 0.2: 2x 0.4)."""
    W = ctx.W
    group = [(i, c) for i, c in picks if not rules.WATER_KIND.search(W.rows[i][5])]
    spots = water_spots(ctx, len(group))
    group = group[:len(spots)]
    d = sizes_for(ctx, [0.1, 0.25, 0.4, 1.0, 2.0], len(group))
    M0 = W.M.copy()
    for (i, _), (x, y, lv, g), dz in zip(group, spots, d):
        meta, ms = W.shapes[int(W.shape[i])]
        T = ctx.lib.shape(meta, list(ms) if ms else None, coarse=True).reshape(-1, 3)
        low = float((T @ W.M[i][:, :3].T)[:, 2].min()) if len(T) else 0.0
        c = (T @ W.M[i][:, :3].T).mean(0) if len(T) else np.zeros(3)
        W.M[i][0, 3], W.M[i][1, 3] = x - c[0], y - c[1]
        W.M[i][2, 3] = lv - dz - low
    r = rules.w8(ctx.M, ctx.world, W, ctx.lib, idx=group)
    W.M[:] = M0
    hit = {g['id'].split(':', 1)[1] for g in r.findings}
    for (i, _), dz in zip(group, d):
        ctx.add('a piece into a river', 'W8', dz, dz >= 2 * rules.W8_UNDER, W.rows[i][2] in hit)


def f_trees_in_water(ctx):
    """W8t: placed trees moved into a river, their foot under the water by 0.02-1 m (threshold: any: every one)."""
    W = ctx.W
    trees = [k for k in range(getattr(W, 'n_base', 0), len(W.rows)) if W.rows[k][4] == 'flora_tree']
    if not trees:
        return
    ks = pick(ctx, trees, ctx.n)
    spots = water_spots(ctx, len(ks))
    ks = ks[:len(spots)]
    d = sizes_for(ctx, [0.02, 0.1, 0.5, 1.0], len(ks))
    M0 = W.M[ks].copy()
    for k, (x, y, lv, g), dz in zip(ks, spots, d):
        W.M[k][0, 3], W.M[k][1, 3], W.M[k][2, 3] = x, y, lv - dz
    r = rules.w8_trees(ctx.M, ctx.world, W)
    W.M[ks] = M0
    hit = {g['id'].split(':', 1)[1] for g in r.findings}
    for k, dz in zip(ks, d):
        ctx.add('a tree into a river', 'W8t', dz, True, W.rows[k][2] in hit)


class Sub:
    """A view of W holding only some base instances (copied), with extra ones added: geometry rules judge it whole."""
    def __init__(self, W, ks, extra=()):
        self.shapes = W.shapes
        ks = list(ks)
        self.rows = [W.rows[k] for k in ks] + [e[0] for e in extra]
        self.M = np.concatenate([W.M[ks]] + [e[1][None] for e in extra]) if (ks or extra) else np.zeros((0, 3, 4))
        self.shape = np.array([int(W.shape[k]) for k in ks] + [e[2] for e in extra], np.int32)
        self.markers, self.ledger = [], {}
        self.n_base = len(self.rows)


def f_scale(ctx):
    """S6: ours stretched on one axis 1.2-4 times (threshold 1.5: 2x 3) and scaled 1.5-8 times (threshold 2: 2x 4)."""
    import geometry
    W = ctx.W
    ours = [k for k in geometry.base_rows(W) if geometry.is_ours(W.rows[k]) and not geometry.NATURAL.search(W.rows[k][5])]   # (nature: exempt by design)
    ks = pick(ctx, ours, ctx.n * 2)
    S = Sub(W, ks)
    clean = {f['id'].split(':', 2)[2] for f in geometry.s6(S, ctx.lib).findings}
    ks2 = [j for j in range(len(ks)) if S.rows[j][2] not in clean]
    ctx.alarms['scale'] = len(ks) - len(ks2)
    half = len(ks2) // 2
    st = sizes_for(ctx, [1.2, 1.6, 2.0, 3.0, 4.0], half)
    sc = sizes_for(ctx, [1.5, 2.5, 4.0, 8.0], len(ks2) - half)
    for j, s_ in zip(ks2[:half], st):
        S.M[j][:, 2] *= s_
    for j, s_ in zip(ks2[half:], sc):
        S.M[j][:, :3] *= s_
    r = geometry.s6(S, ctx.lib)
    hit = {f['id'].split(':', 2)[1] + ':' + f['id'].split(':', 2)[2] for f in r.findings}
    for j, s_ in zip(ks2[:half], st):
        ctx.add('stretch ours', 'S6', s_, s_ >= 2 * geometry.S6_STRETCH, 'stretch:' + S.rows[j][2] in hit)
    for j, s_ in zip(ks2[half:], sc):
        ctx.add('scale ours', 'S6', s_, s_ >= 2 * geometry.S6_HI, 'scale:' + S.rows[j][2] in hit)


def f_double(ctx):
    """S7: a piece placed again 0-4 cm off (threshold 5 cm: 2x within 2.5 cm)."""
    import geometry
    W = ctx.W
    ks = pick(ctx, geometry.base_rows(W), ctx.n)
    off = sizes_for(ctx, [0.0, 0.01, 0.025, 0.04], len(ks))
    extra = []
    for k, o in zip(ks, off):
        Mk = W.M[k].copy()
        Mk[0, 3] += o
        row = W.rows[k]
        extra.append(((row[0], row[1], row[2] + '#double', row[3], row[4], row[5]), Mk, int(W.shape[k])))
    S = Sub(W, ks, extra)
    r = geometry.s7_doubles(S, ctx.M, ctx.world)
    txt = ' '.join(f['text'] for f in r.findings)
    for k, o in zip(ks, off):
        ctx.add('place a piece twice', 'S7', o, o <= geometry.S7_POS / 2, (W.rows[k][2] + '#double') in txt)


def f_lone(ctx):
    """S8: ours moved 60-300 m from every anchor (threshold 80 m: 2x 160)."""
    import geometry
    W = ctx.W
    P, discs = geometry.anchors(ctx.M, ctx.world)
    N = geometry.Near(P, 400.0)
    size = rules.WINDOW[0] or 9768.0
    ours = [k for k in geometry.base_rows(W) if geometry.is_ours(W.rows[k]) and not geometry.NATURAL.search(W.rows[k][5])]   # (nature: exempt by design)
    ks = pick(ctx, ours, ctx.n)
    want = sizes_for(ctx, [60.0, 100.0, 160.0, 300.0], len(ks))
    spots = []
    for d in want:
        for _ in range(4000):
            x, y = ctx.rng.uniform(400, size - 400, 2)
            dd, _ = N.nearest(x, y)
            far = min([dd] + [math.hypot(x - sx, y - sy) - sr for _, sx, sy, sr in discs])
            if abs(far - d) < 10.0:
                spots.append((x, y, far))
                break
        else:
            spots.append(None)
    S = Sub(W, ks)
    for j, sp in enumerate(spots):
        if sp:
            S.M[j][0, 3], S.M[j][1, 3] = sp[0], sp[1]
    r = geometry.s8(ctx.M, ctx.world, S)
    hit = {f['id'].split(':', 1)[1] for f in r.findings}
    for j, (d, sp) in enumerate(zip(want, spots)):
        if sp:
            ctx.add('a lone prop', 'S8', round(sp[2]), sp[2] >= 2 * geometry.S8_FAR, S.rows[j][2] in hit)


def f_clip(ctx):
    """S4: a tile prop pushed into a building of another owner 0.2-2 m deep (threshold 0.5 m: 2x 1)."""
    import geometry
    W = ctx.W
    b = [k for k in geometry.base_rows(W) if rules.whole_building(W.rows[k][5]) and not geometry.is_ours(W.rows[k])]
    props = [k for k in geometry.base_rows(W) if W.rows[k][1].startswith('tile_c') and not geometry.S4_SKIP.search(W.rows[k][5])]
    bs, ps = pick(ctx, b, ctx.n * 3), pick(ctx, props, ctx.n * 3)
    d = sizes_for(ctx, [0.2, 0.5, 1.0, 2.0], min(len(bs), len(ps)))
    n_done = 0
    for kb, kp, dd in zip(bs, ps, d):
        cache = {}
        bb = geometry._bbox_of(ctx.lib, W, int(W.shape[kb]), cache)
        pb = geometry._bbox_of(ctx.lib, W, int(W.shape[kp]), cache)
        if bb is None or pb is None:
            continue
        bext = (bb[1] - bb[0]) * np.linalg.norm(W.M[kb][:, :3], axis=0)
        pext = (pb[1] - pb[0]) * np.linalg.norm(W.M[kp][:, :3], axis=0)
        if bext[0] < 6.0 or bext[1] < 6.0 or pext.max() > bext[:2].min() / 2:
            continue                          # (the fault is a prop pushed into a building bigger than itself)
        lo, hi, _ = bb
        Mb = W.M[kb]
        # the prop's centre dd m inside the building's +x face, at mid height (the building's own frame)
        loc = np.array([hi[0] - dd / max(np.linalg.norm(Mb[:, 0]), 1e-6), (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2])
        at = Mb[:, :3] @ loc + Mb[:, 3]
        S = Sub(W, [kb, kp])
        pc = (pb[0] + pb[1]) / 2
        S.M[1][:, 3] = at - S.M[1][:, :3] @ pc
        r = geometry.s4(S, ctx.lib)
        n_done += 1
        if n_done > ctx.n:
            break
        ctx.add('a prop into a building', 'S4', dd, dd >= 2 * geometry.S4_DEPTH, any(f['id'].startswith('S4:clip:') for f in r.findings),
                f"{W.rows[kp][5]} ({W.rows[kp][1]}) into {W.rows[kb][5]} ({W.rows[kb][3]})")


NEAR_ROADS = [None]


def f_tree_on_road(ctx):
    """R2: placed trees moved onto a road, 0-1.5 half widths off its centre: listed under 1 (2x: within half), not at 1.5."""
    import road_rules
    W = ctx.W
    E = [e for e in road_rules.edges(ctx.M, ctx.world) if len(e['pts']) > 3]
    T = road_rules.towns(ctx.M, ctx.world)
    trees = [k for k in range(getattr(W, 'n_base', 0), len(W.rows)) if W.rows[k][4] == 'flora_tree']
    if not E or not trees:
        return
    import geometry
    NEAR_ROADS[0] = geometry.Near(np.concatenate([road_rules.samples(e, 1.0) for e in road_rules.edges(ctx.M, ctx.world)]), 4.0)
    for k, o in zip(pick(ctx, trees, ctx.n), sizes_for(ctx, [0.0, 0.5, 0.8, 1.5], ctx.n)):
        for _ in range(50):
            e = E[int(ctx.rng.integers(len(E)))]
            j = int(ctx.rng.integers(1, len(e['pts']) - 1))
            p, q = e['pts'][j], e['pts'][j + 1]
            if road_rules.in_town(p[0], p[1], T, 40.0):
                continue
            t = (q - p) / max(np.linalg.norm(q - p), 1e-6)
            at = (p + q) / 2 + np.array([-t[1], t[0]]) * o * e['half']
            if o >= 1.0 and NEAR_ROADS[0] is not None and NEAR_ROADS[0].nearest(*at)[0] < max(road_rules.HALF.values()) * 1.2:
                continue                      # (a negative control must not land on another road at a junction)
            Mk = W.M[k].copy()
            Mk[0, 3], Mk[1, 3] = at
            S = Sub(W, [], [((str(k), 'flora:seed', f'seed/{k}', '', 'flora_tree', W.rows[k][5]), Mk, int(W.shape[k]))])
            listed = any('tree' in f['text'] for f in road_rules.r2(ctx.M, ctx.world, S).findings)
            if o < 1.0:
                ctx.add('a tree onto a road', 'R2', o, o <= 0.5, listed)
            else:
                ctx.add('a tree beside a road (not listed)', 'R2', o, True, not listed)
            break


# ---------------------------------------------------------------------------------------------------------------- tables

def with_ribbons(ctx, S2):
    """Run W1/W2/W3 on a changed ribbon list (rules.ribbons and water's readers patched)."""
    import water
    orig = rules.ribbons, water.ribbons, water.read_sections
    try:
        rules.ribbons = lambda M, s: copy.deepcopy(S2)
        water.ribbons = rules.ribbons
        water.read_sections = lambda M, s: copy.deepcopy(S2)
        return rules.w1(ctx.M, ctx.world), rules.w2(ctx.M, ctx.world), water.w3(ctx.M, ctx.world)
    finally:
        rules.ribbons, water.ribbons, water.read_sections = orig


def f_rivers(ctx):
    """W1 a creased section (+3 to 50 cm on one height; threshold 5 cm: 2x 10); W2 a step (0.25-2 m down with no fall;
    threshold 0.5: 2x 1) and a rise (1-10 cm; threshold 2 cm: 2x 4); W2 a flattened fall (its drop 0.1-0.9 m; under 1 m listed);
    W3 a pinched quad (the inner edge 40-10 % of the spacing; threshold 30 %: 2x 15 %)."""
    import water
    S = water.read_sections(ctx.M, ctx.world)
    w1, w2, w3 = with_ribbons(ctx, S)
    listed = {(f['rule'], f['place']) for r in (w1, w2, w3) for f in r.findings}
    plain = [i for i in range(1, len(S) - 1) if S[i]['z'] and not S[i]['fall'] and not S[i - 1]['fall'] and S[i + 1]['reach'] == S[i]['reach']
             and S[i - 1]['reach'] == S[i]['reach'] and ('W1', f"({S[i]['x']:.0f},{S[i]['y']:.0f})") not in listed]
    falls = [i for i in range(len(S) - 1) if S[i]['fall'] and S[i + 1]['reach'] == S[i]['reach']]
    n = ctx.n

    def trial(cls, rule, size, two_x, mutate, place_of):
        S2 = copy.deepcopy(S)
        i = mutate(S2)
        rs = with_ribbons(ctx, S2)
        pl = place_of(S2, i)
        before = {(f['rule'], f['place'], f['id']) for r in (w1, w2, w3) for f in r.findings}
        if any(b_[0] == rule and b_[1] == pl for b_ in before):
            return                            # (already listed there before the fault: not a clean pick)
        new = [f for r in rs for f in r.findings if f['rule'] == rule and (f['rule'], f['place'], f['id']) not in before]
        ctx.add(cls, rule, size, two_x, any(f['place'] == pl for f in new) or bool(new and rule == 'W3'),
                f"reach {S2[i]['reach']} k {S2[i]['k']} at {pl}; new: {[(f['place'], f['text'][:50]) for f in new][:2]}")

    for i, d in zip(pick(ctx, plain, n), sizes_for(ctx, [0.03, 0.05, 0.1, 0.5], n)):
        def m(S2, i=i, d=d):
            S2[i]['z'][2] += d
            return i
        trial('crease a section', 'W1', d, d >= 2 * rules.W1_FIND, m, lambda S2, i: f"({S2[i]['x']:.0f},{S2[i]['y']:.0f})")
    for i, d in zip(pick(ctx, plain, n), sizes_for(ctx, [0.25, 0.5, 0.75, 1.0, 2.0], n)):
        def m(S2, i=i, d=d):
            r_ = S2[i]['reach']
            for j in range(i + 1, len(S2)):
                if S2[j]['reach'] != r_:
                    break
                S2[j]['W'] -= d
            return i
        trial('a step in a river', 'W2', d, d >= 2 * rules.W2_STEP, m, lambda S2, i: f"({S2[i + 1]['x']:.0f},{S2[i + 1]['y']:.0f})")
    for i, d in zip(pick(ctx, plain, n), sizes_for(ctx, [0.01, 0.02, 0.04, 0.1], n)):
        def m(S2, i=i, d=d):
            S2[i + 1]['W'] = S2[i]['W'] + d
            return i
        trial('a river that rises', 'W2', d, d >= 2 * rules.W2_RISE, m, lambda S2, i: f"({S2[i + 1]['x']:.0f},{S2[i + 1]['y']:.0f})")
    for i, d in zip(pick(ctx, falls, n, True), sizes_for(ctx, [0.1, 0.5, 0.9], n)):
        def m(S2, i=i, d=d):
            S2[i + 1]['W'] = S2[i]['W'] - d
            return i
        trial('flatten a fall', 'W2', d, d <= rules.W2_FALL / 2, m, lambda S2, i: f"({S2[i + 1]['x']:.0f},{S2[i + 1]['y']:.0f})")
    for i, f_ in zip(pick(ctx, plain, n), sizes_for(ctx, [0.4, 0.25, 0.15, 0.1], n)):
        def m(S2, i=i, f_=f_):
            a, b = S2[i], S2[i + 1]
            d = math.hypot(b['x'] - a['x'], b['y'] - a['y'])
            v = np.array(b['l']) - np.array(a['l'])
            L = np.linalg.norm(v)
            if L > 1e-6:
                b['l'] = tuple(np.array(a['l']) + v / L * f_ * d)
            return i
        trial('pinch a section', 'W3', f_, f_ <= water.W3_PINCH / 2, m, lambda S2, i: f"({S2[i + 1]['x']:.0f},{S2[i + 1]['y']:.0f})")


def f_bridges(ctx):
    """S7b a bridge placed again 0-4.5 m off (deck through deck within 5 m: 2x within 2.5 m); W12 a span made 150-400 m
    (threshold 200 m: 2x 400)."""
    import geometry
    import water
    B = geometry.read_bridges(ctx.M, ctx.world)
    if not B:
        return
    orig = geometry.read_bridges
    try:
        for b, o in zip(pick(ctx, B, ctx.n, True), sizes_for(ctx, [0.0, 1.0, 2.5, 4.5], ctx.n)):
            c = dict(b, id=b['id'] + 'x', a=(b['a'][0] + o, b['a'][1]), b=(b['b'][0] + o, b['b'][1]), c=(b['c'][0] + o, b['c'][1]))
            geometry.read_bridges = lambda M, s, c=c: orig(M, s) + [c]
            r = geometry.s7(ctx.M, ctx.world)
            ctx.add('a bridge placed twice', 'S7b', o, o <= geometry.S7_DECK / 2, any(f"{b['id']}x" in f['obj'] and 'deck' in f['text'] for f in r.fails))
        for b, L in zip(pick(ctx, [b for b in B if b['span'] < 150], ctx.n, True), sizes_for(ctx, [150.0, 250.0, 400.0], ctx.n)):
            c = dict(b, span=L)
            geometry.read_bridges = lambda M, s, c=c, b=b: [x for x in orig(M, s) if x['id'] != b['id']] + [c]
            water.read_bridges = geometry.read_bridges
            import importlib
            r = water.w12(ctx.M, ctx.world)
            ctx.add('a span too long', 'W12', L, L >= 2 * water.W12_SPAN, any(f['id'] == f"W12:span/{b['id']}" for f in r.fails) == (L > water.W12_SPAN))
    finally:
        geometry.read_bridges = orig


def f_roads(ctx):
    """R1: an edge's end moved 5-40 m off its node (threshold 10 m: 2x 20)."""
    import road_rules
    orig = road_rules.edges
    E = orig(ctx.M, ctx.world)
    size = rules.WINDOW[0] or 9768.0
    ok = [e for e in E if e['ends'][0] is not None and 50 < e['pts'][0][0] < size - 50 and 50 < e['pts'][0][1] < size - 50
          and math.hypot(e['ends'][0][0] - e['pts'][0][0], e['ends'][0][1] - e['pts'][0][1]) < 2.0]
    T = road_rules.towns(ctx.M, ctx.world)
    ok = [e for e in ok if not road_rules.in_town(e['pts'][0][0], e['pts'][0][1], T)]
    try:
        for e, d in zip(pick(ctx, ok, ctx.n), sizes_for(ctx, [5.0, 10.0, 15.0, 20.0, 40.0], ctx.n)):
            e2 = dict(e, pts=e['pts'].copy())
            far = next((p for p in e2['pts'][1:] if np.linalg.norm(p - e2['pts'][0]) > 1.0), e2['pts'][-1])   # (repeated first points)
            t = far - e2['pts'][0]
            t = t / max(np.linalg.norm(t), 1e-6)
            e2['pts'][0] = e2['pts'][0] + t * d
            road_rules.edges = lambda M, s, e2=e2: [e2]
            r = road_rules.r1(ctx.M, ctx.world)
            ctx.add('cut a road at its node', 'R1', d, d >= 2 * road_rules.R1_END, any(':gap:' in f['id'] for f in r.findings) == (d > road_rules.R1_END))
    finally:
        road_rules.edges = orig


# ---------------------------------------------------------------------------------------------------------------- ground

def with_ground(G2, fn):
    orig = grounds.fine
    try:
        grounds.fine = lambda M, s, box=None: G2.crop(*box) if box else G2
        return fn()
    finally:
        grounds.fine = orig


def f_ground(ctx):
    """W4 the ground at a bank point lowered 0.1-1 m under the water's edge (threshold 0.3: 2x 0.6); W7 an inland pit under the
    sea of 100-1,000 m2 (threshold 200 m2: 2x 400)."""
    import water
    G = grounds.fine(ctx.M, ctx.world)
    S = water.read_sections(ctx.M, ctx.world)
    sea = grounds.sea_level(ctx.M, ctx.world)
    base4 = {f['id'] for f in water.w4(ctx.M, ctx.world).findings}
    cands = []
    for s in S:
        if s['z'] is None:
            continue
        g = float(G.at(np.array([s['l'][0]]), np.array([s['l'][1]]))[0])
        if g == g and 0.0 <= g - s['z'][0] <= 1.5 and f"W4:hang/{s['reach']}/{s['k']}/left" not in base4:
            cands.append(s)
    for s, d in zip(pick(ctx, cands, ctx.n, True), sizes_for(ctx, [0.1, 0.3, 0.6, 1.0], ctx.n)):
        H = G.H.copy()
        j = int(round((s['l'][0] - G.x0) / G.step)); i = int(round((s['l'][1] - G.y0) / G.step))
        H[i - 3:i + 4, j - 3:j + 4] = s['z'][0] - d
        G2 = grounds.Grid(H, G.x0, G.y0, G.step, 'seeded')
        r = with_ground(G2, lambda: water.w4(ctx.M, ctx.world))
        hit = any(f['id'] == f"W4:hang/{s['reach']}/{s['k']}/left" for f in r.fails)
        ctx.add('a bank lowered under the water', 'W4', d, d >= 2 * water.W4_HANG, hit == (d > water.W4_HANG) if d != water.W4_HANG else True)
    # W7: pits on dry inland ground (30 m over the sea or more)
    H0 = G.H
    ny, nx = H0.shape
    n7 = 0
    for _ in range(ctx.n * 20):
        if n7 >= ctx.n:
            break
        i, j = int(ctx.rng.integers(100, ny - 100)), int(ctx.rng.integers(100, nx - 100))
        if not (H0[i, j] > sea + 30):
            continue
        A = [100.0, 200.0, 400.0, 1000.0][n7 % 4]
        side = int(math.ceil(math.sqrt(A) / G.step))
        H = H0.copy()
        H[i:i + side, j:j + side] = sea - 1.0
        G2 = grounds.Grid(H, G.x0, G.y0, G.step, 'seeded')
        r = with_ground(G2, lambda: water.w7(ctx.M, ctx.world, 'fine'))
        x, y = G.x0 + (j + side / 2) * G.step, G.y0 + (i + side / 2) * G.step
        hit = any('inland sea' in f['obj'] and abs(float(f['place'].strip('()').split(',')[0]) - x) < 20 for f in r.findings)
        area = side * side * G.step ** 2
        ctx.add('an inland pit under the sea', 'W7', round(area), area >= 2 * water.W7_MIN_M2, hit == (area >= water.W7_MIN_M2))
        n7 += 1


# ---------------------------------------------------------------------------------------------------------------- the board

CLASSES = [('S1', None), ('S2', None), ('W8', None), ('W8t', f_trees_in_water), ('S6', f_scale), ('S7', f_double), ('S8', f_lone),
           ('S4', f_clip), ('R2', f_tree_on_road), ('W1', f_rivers), ('S7b', f_bridges), ('R1', f_roads), ('W4', f_ground)]


def scoreboard(ctx, seconds):
    by = {}
    for cls, rule, size, two, caught, note in ctx.rows:
        by.setdefault((rule, cls), []).append((size, two, caught))
    out = [f'# Scoreboard: seeded faults on {ctx.world} (R-132 M3)', '',
           f'faults.py, seed {ctx.seed}, {len(ctx.rows)} trials, {seconds:.0f} s. A trial is caught when the rule lists the thing after '
           f'the fault. **Gate:** every trial at twice the threshold caught (2x column).', '',
           '| Rule | Fault | Seeded | Caught | Rate | By size (caught/seeded) | 2x caught | Gate |', '|---|---|---|---|---|---|---|---|']
    ok_all = True
    for (rule, cls), t in sorted(by.items()):
        sz = {}
        for size, two, c in t:
            e = sz.setdefault(size, [0, 0]); e[0] += c; e[1] += 1
        two = [c for _, tw, c in t if tw]
        gate = all(two) if two else None
        ok_all &= gate is not False
        out.append(f"| {rule} | {cls} | {len(t)} | {sum(c for _, _, c in t)} | {sum(c for _, _, c in t) / len(t):.0%} | "
                   + ', '.join(f'{k:g}: {v[0]}/{v[1]}' for k, v in sorted(sz.items())) + f" | {sum(two)}/{len(two)} | "
                   + ('PASS' if gate else ('n/a' if gate is None else '**FAIL**')) + ' |')
    out += ['', 'Picks the rule listed before any fault (not used; the untouched world\'s alarms on them): '
            + (', '.join(f'{k} {v}' for k, v in ctx.alarms.items()) or 'none'), '',
            f"**Board: {'PASS' if ok_all else 'FAIL'}** (every rule at twice its threshold)."]
    return NL.join(out) + NL, ok_all


def main():
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd')
    ap.add_argument('module')
    ap.add_argument('world')
    ap.add_argument('--n', type=int, default=40)
    ap.add_argument('--seed', type=int, default=7)
    ap.add_argument('--threads', type=int, default=4)
    ap.add_argument('--only', default='')
    ap.add_argument('--out', default=os.path.join(kit.CACHE, 'm3', 'SCOREBOARD.md'))
    a = ap.parse_args()
    t0 = time.time()
    W = wi.Loaded(a.world)
    rules.set_window(a.module, a.world)
    ctx = Ctx(a.module, a.world, W, kit.Library(), np.random.default_rng(a.seed), a.n, a.threads)
    ctx.seed = a.seed
    only = set(a.only.split(',')) if a.only else None
    want = lambda r: only is None or r in only
    if want('S1') or want('S2') or want('W8'):
        picks = f_lift(ctx) if want('S1') else clean_seated(ctx, a.n)
        if want('S2'):
            f_sink(ctx, picks)
        if want('W8'):
            f_in_water(ctx, picks)
    for rule, fn in CLASSES:
        if fn is not None and want(rule):
            t = time.time()
            fn(ctx)
            print(f'  {rule}: {time.time() - t:.0f} s', flush=True)
    txt, ok = scoreboard(ctx, time.time() - t0)
    os.makedirs(os.path.dirname(a.out), exist_ok=True)
    open(a.out, 'w', encoding='utf-8', newline='').write(txt)
    print(txt)
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
