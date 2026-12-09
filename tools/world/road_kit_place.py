"""R-154 step 3 (S5, --road-kit-place, off by default): the region road kits placed along the road graph (road_kits.tsv, R-132's
gated table; tools/design/ROAD_KITS.md). The user 12-02: "You can create new road assets as well as use existing ones from the game -
just keep it region appropriate"; on rm89p17 in play: "still don't think roads are clear enough" -- posts, crosses at the forks and
milestones are what make a way read as a way.

What it places, per row of the way's own culture (the graph's culture column; 'all' rows everywhere) and rank (the graph's rank,
else T1/T2 main, T3 lane, a footpath flag footpath):
- '<n> m' rows: along each edge every n m (phase by edge id), alternating sides, a carriageway half + 2.5-4 m off the centre line;
  rows of one (culture, role, spacing) take turns;
- 'every junction' / '1 in <n> junctions' rows: at a node of 3+ edges, in its second-widest gap (the widest is the signpost's),
  JUNCTION_OFF m out; rows of one (culture, role) at every junction take turns by the junction's hash;
- '1 per region' rows: at the junction of that culture nearest its junctions' centre.
Left to others: 'continuous', 'spot' and 'each' rows (paving, hedges, bridges, fords, field gates, stiles: their own ground calls),
our signpost and Empire milestone (countryside places them), the worn milestone (a swap of countryside's own milestones).
Nothing within a settlement's radius + TOWN_PAD, on wet ground or on a slope over MAX_SLOPE.

Native and composed (road_kit_parts.tsv) pieces are scene entities named road_kit:<culture>:<role>:<n> (a part: .../<k>) for the
inspector's P8; our own pieces (src own) are CustomAssets rows (asset, x, y, yaw_deg, dz)."""
import math
import os
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
JUNCTION_OFF = 7.0      # m from a junction's centre to its marker
SIDE_OFF = (2.5, 4.0)   # m past the carriageway half to a piece along the way
TOWN_PAD = 40.0         # m past a settlement's radius: its own streets and gates are native's
MAX_SLOPE = 20.0        # deg under a piece
CELL = 512.0            # countryside.CELL: the streamed unit
HALF = {'main': 2.75, 'lane': 1.5, 'track': 0.95, 'footpath': 0.8}   # native_ground.WAYS_READABLE's carriageway halves
SKIP_PIECES = ('cwe_signpost', 'cwe_milestone_empire')               # countryside's own
SKIP_KINDS = ('continuous', 'spot', 'each', 'one_in_milestones')


def _h(*a):
    return (zlib.crc32('|'.join(str(x) for x in a).encode()) & 0xffffffff) / 2 ** 32


def read_graph(path):
    """[dict(id, tier, culture, flags, a, b, rank, pts (map metres) array)] of native_road_graph_<world>.tsv."""
    out = []
    for ln in open(path, encoding='utf-8'):
        f = ln.rstrip('\n').split('\t')
        if len(f) < 8 or not f[1].startswith('T'):
            continue
        flags = [x for x in f[4].split(',') if x]
        rank = next((x[5:] for x in flags if x.startswith('rank=')), None) or (f[8] if len(f) > 8 and f[8] else None)
        tier = int(f[1][1:]) if f[1][1:].isdigit() else 3
        out.append(dict(id=f[0], tier=tier, culture=f[2] or '', flags=flags, a=f[5], b=f[6], rank=rank_of(rank, tier, flags),
                        pts=np.array([[float(v) for v in q.split(',')] for q in f[7].split()], np.float64)))
    return out


def rank_of(rank, tier, flags):
    """main / lane / track / footpath: the graph's own rank (its 'road' is main), else by tier and flags."""
    if 'footpath' in flags:
        return 'footpath'
    if rank:
        return {'road': 'main'}.get(rank, rank)
    return 'main' if tier in (1, 2) else ('track' if 'track' in flags else 'lane')


def parts_table(path=os.path.join(HERE, 'road_kit_parts.tsv')):
    """{piece: [[(part, dx, dy, dz, yaw, pitch, roll, scale)] per variant]} of the composed pieces."""
    out = {}
    if not os.path.exists(path):
        return out
    by = {}
    with open(path, encoding='utf-8') as f:
        f.readline()
        for ln in f:
            c = ln.rstrip('\n').split('\t')
            if len(c) < 10 or not c[0]:
                continue
            by.setdefault(c[0], {}).setdefault(c[1], []).append((c[2],) + tuple(float(v) for v in c[3:10]))
    return {k: list(v.values()) for k, v in by.items()}


class Ctx:
    """towns: [(x, y, radius)] map metres; ground(x, y) -> z map metres; sea: z under which ground is wet."""
    def __init__(self, towns, ground, sea=-1e9):
        self.towns = [(float(x), float(y), float(r)) for x, y, r in towns]
        self.ground, self.sea = ground, sea

    def ok(self, x, y):
        for tx, ty, tr in self.towns:
            if (x - tx) ** 2 + (y - ty) ** 2 < (tr + TOWN_PAD) ** 2:
                return 'in a settlement'
        z = self.ground(x, y)
        if z < self.sea + 0.4:
            return 'wet'
        d = 1.5
        gx = (self.ground(x + d, y) - self.ground(x - d, y)) / (2 * d)
        gy = (self.ground(x, y + d) - self.ground(x, y - d)) / (2 * d)
        if math.degrees(math.atan(math.hypot(gx, gy))) > MAX_SLOPE:
            return 'steep'
        return None


def junctions(edges):
    """{node: [(edge, 0 | -1 end)]} of the nodes with 3+ edges."""
    ends = {}
    for e in edges:
        if len(e['pts']) < 2:
            continue
        ends.setdefault(e['a'], []).append((e, 0))
        ends.setdefault(e['b'], []).append((e, -1))
    return {n: v for n, v in ends.items() if len(v) >= 3 and n not in ('', '-1')}


def _gap(at, branches, k=1):
    """The middle angle of the k-th widest gap between a junction's branches (0: the widest)."""
    dirs = []
    for e, end in branches:
        p = e['pts']
        q = p[min(len(p) - 1, 6)] if end == 0 else p[max(0, len(p) - 7)]
        dirs.append(math.atan2(q[1] - at[1], q[0] - at[0]))
    da = sorted(a % (2 * math.pi) for a in dirs)
    gaps = sorted((((da[(i + 1) % len(da)] - da[i]) % (2 * math.pi)) or 2 * math.pi, da[i]) for i in range(len(da)))[::-1]
    g, a0 = gaps[min(k, len(gaps) - 1)]
    return a0 + g / 2


def place(rows, edges, ctx):
    """([placement dict(culture, role, piece, src, x, y, yaw, n)], {reason: count}). Rows: road_kits.load()."""
    out, counts = [], {}
    n_of = {}

    def put(r, x, y, yaw):
        why = ctx.ok(x, y)
        if why:
            counts[why] = counts.get(why, 0) + 1
            return
        key = (r['culture'], r['role'])
        n_of[key] = n_of.get(key, 0) + 1
        out.append(dict(culture=r['culture'], role=r['role'], piece=r['piece'], src=r['src'], x=x, y=y, yaw=yaw, n=n_of[key]))
    use = [r for r in rows if r['spacing_kind'] not in SKIP_KINDS and r['piece'] not in SKIP_PIECES and r['src'] != 'kit'
           and not r['piece'].startswith('need')]
    counts['rows used'] = len(use)
    # along the ways
    groups = {}
    for r in use:
        if r['spacing_kind'] == 'metres':
            groups.setdefault((r['culture'], r['role'], r['spacing_n']), []).append(r)
    for (cul, role, gap), rs in groups.items():
        k = 0
        for e in edges:
            if (cul != 'all' and e['culture'] != cul) or e['rank'] not in rs[0]['ranks']:
                continue
            p = e['pts']
            seg = np.hypot(*np.diff(p, axis=0).T)
            cum = np.concatenate([[0.0], np.cumsum(seg)])
            d = _h('kit', cul, role, e['id']) * gap
            while d < cum[-1]:
                i = min(max(int(np.searchsorted(cum, d)), 1), len(p) - 1)
                u = p[i] - p[i - 1]
                L = float(np.hypot(*u)) or 1.0
                nrm = np.array([-u[1], u[0]]) / L
                side = 1 if k % 2 == 0 else -1
                off = HALF.get(e['rank'], 1.5) + SIDE_OFF[0] + (SIDE_OFF[1] - SIDE_OFF[0]) * _h('off', e['id'], k)
                t = (d - cum[i - 1]) / max(seg[i - 1], 1e-6)
                c = p[i - 1] + t * u
                r = rs[k % len(rs)]
                put(r, float(c[0] + side * nrm[0] * off), float(c[1] + side * nrm[1] * off),
                    math.atan2(u[1], u[0]) + (math.pi / 2 if side > 0 else -math.pi / 2))
                d += gap
                k += 1
    # at the junctions
    J = junctions(edges)
    jrows = {}
    for r in use:
        if r['spacing_kind'] in ('every_junction', 'one_in_junctions'):
            jrows.setdefault((r['culture'], r['role'], r['spacing_kind'], r['spacing_n']), []).append(r)
    jinfo = {}
    for node, br in J.items():
        e0, end0 = br[0]
        at = (float(e0['pts'][end0][0]), float(e0['pts'][end0][1]))
        cults = [e['culture'] for e, _ in br if e['culture']]
        cul = max(sorted(set(cults)), key=cults.count) if cults else ''
        jinfo[node] = (at, cul, {e['rank'] for e, _ in br}, br)
    for (cul, role, kind, nth), rs in jrows.items():
        for node, (at, jc, ranks, br) in sorted(jinfo.items()):
            if (cul != 'all' and jc != cul) or not (ranks & set(rs[0]['ranks'])):
                continue
            if kind == 'one_in_junctions' and _h('nth', node, role) * nth >= 1.0:
                continue
            a = _gap(at, br, 1)
            r = rs[int(_h('alt', node, role) * len(rs)) % len(rs)]
            put(r, at[0] + JUNCTION_OFF * math.cos(a), at[1] + JUNCTION_OFF * math.sin(a), a + math.pi)
    # one per region
    for r in use:
        if r['spacing_kind'] != 'per_region':
            continue
        mine = [(node, v) for node, v in sorted(jinfo.items()) if v[1] == r['culture'] and v[2] & set(r['ranks'])]
        if not mine:
            counts[f'no junction for {r["piece"]}'] = counts.get(f'no junction for {r["piece"]}', 0) + 1
            continue
        cx = sum(v[0][0] for _, v in mine) / len(mine)
        cy = sum(v[0][1] for _, v in mine) / len(mine)
        node, (at, _, _, br) = min(mine, key=lambda m: (m[1][0][0] - cx) ** 2 + (m[1][0][1] - cy) ** 2)
        a = _gap(at, br, 2)
        put(r, at[0] + (JUNCTION_OFF + 4.0) * math.cos(a), at[1] + (JUNCTION_OFF + 4.0) * math.sin(a), a + math.pi)
    for p in out:
        counts[p['piece']] = counts.get(p['piece'], 0) + 1
    return out, counts


SUNK_EVERY, SUNK_DZ = 4, -0.45   # road_kits.tsv 'cwe_milestone_empire_worn': 1 in 4 milestones; road_kit_parts.tsv 'sunk': -0.45 m
GATE_REACH = 250.0                # m from a gate to an edge end that counts as reaching it (the graph ends at a settlement's edge node: 93-144 m from the gates on p17c)


def imperial_gates(gates, edges):
    """The gates (map metres) that Imperial ways reach: an edge end within GATE_REACH, the most of them Imperial."""
    out = []
    for gx, gy in gates:
        c = [e['culture'] for e in edges for end in (0, -1)
             if len(e['pts']) and (e['pts'][end][0] - gx) ** 2 + (e['pts'][end][1] - gy) ** 2 <= GATE_REACH ** 2]
        if c and max(sorted(set(c)), key=c.count) == 'empire':
            out.append((float(gx), float(gy)))
    return out


def sink_milestones(rows):
    """(rows, n): countryside's milestone rows (asset, x, y, yaw_deg, dz), 1 in SUNK_EVERY of them (by position) sunk SUNK_DZ."""
    out, n = [], 0
    for r in rows:
        if r[0] == 'cwe_milestone_empire' and _h('sunk', round(r[1], 1), round(r[2], 1)) * SUNK_EVERY < 1.0:
            r = (r[0], r[1], r[2], r[3], SUNK_DZ) + tuple(r[5:])
            n += 1
        out.append(r)
    return out, n


FENCE_CULTURE = {'fence_a': 'vlandia', 'fence_empire_a': 'empire', 'fence_old_a5': 'battania', 'fence_old_a4': 'nord'}   # countryside.FENCE
FENCE_PITCH = {'fence_a': 5.47, 'fence_empire_a': 5.77, 'fence_old_a5': 3.08, 'fence_old_a4': 3.18}
GAP_CLEAR = 1.0         # m from a way's centre line to a fence piece's span that counts as across the way


def _seg_dist(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    L2 = dx * dx + dy * dy
    t = 0.0 if L2 <= 0 else max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / L2))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))


def fence_gaps(fences, segments, rows, cx0=0.0, cy0=0.0):
    """road_kits.tsv's stiles and field gates where a way runs into a fence line (countryside lays its fences beside the graph's
    tracks and clears only the graph's ways; the land growth's footpaths and tracks can run into them: 6 places on vc16).
    fences: countryside's [(prefab, x, y, yaw)] scene metres; segments: the build's road segments (scene metres, flags).
    -> (the fences kept, [placement dicts in map metres], {what: count}): a fence piece whose span the way's line passes within
    GAP_CLEAR m of is left out; a footpath's gap takes the culture's stile, a track's or lane's its field gate standing open along
    the way at the gap's edge (rows of the fence's culture; none: the gap alone)."""
    gone, places, counts = set(), [], {}
    byrole = {}
    for r in rows:
        byrole.setdefault((r['culture'], r['role']), []).append(r)
    spans = []
    for i, (pf, x, y, yaw) in enumerate(fences):
        h = FENCE_PITCH.get(pf, 4.0) / 2
        spans.append((x - h * math.cos(yaw), y - h * math.sin(yaw), x + h * math.cos(yaw), y + h * math.sin(yaw)))
    cell = {}
    for i, (pf, x, y, yaw) in enumerate(fences):
        cell.setdefault((int(x // 10), int(y // 10)), []).append(i)
    n_of = {}
    gaps_ = []
    for s in segments:
        fl = set(s.get('flags') or ())
        kind = 'footpath' if 'footpath' in fl else ('lane' if 'lane' in fl else ('track' if 'track' in fl or s.get('tier') == 3 else None))
        if kind is None:
            continue
        p = np.asarray(s['pts'], np.float64)
        for a, b in zip(p[:-1], p[1:]):
            L = float(np.hypot(*(b - a)))
            for t in np.arange(0.0, L, 0.5):
                q = a + (b - a) * (t / max(L, 1e-6))
                for i in {j for dx in (-1, 0, 1) for dy in (-1, 0, 1) for j in cell.get((int(q[0] // 10) + dx, int(q[1] // 10) + dy), ())}:
                    if i in gone or _seg_dist(q[0], q[1], *spans[i]) > GAP_CLEAR:
                        continue
                    gone.add(i)
                    pf, fx, fy, fyaw = fences[i]
                    cul = FENCE_CULTURE.get(pf, '')
                    role = 'stile' if kind == 'footpath' else 'field_gate'
                    rs = byrole.get((cul, role))
                    if any(math.hypot(q[0] - gx, q[1] - gy) < 8.0 for gx, gy in gaps_):
                        continue                                           # (one gap, one kit piece: a second piece cut at the same gap)
                    gaps_.append((float(q[0]), float(q[1])))
                    counts[f'gap ({kind})'] = counts.get(f'gap ({kind})', 0) + 1
                    if not rs:
                        continue
                    r = rs[int(_h('gate', i) * len(rs)) % len(rs)]
                    way_yaw = math.atan2(b[1] - a[1], b[0] - a[0])
                    if role == 'stile':
                        x, y, yaw = q[0], q[1], fyaw                      # the stile's long axis along the fence
                    else:
                        off = HALF.get(kind, 1.5) + 0.8                    # the gate open along the way, at the gap's edge
                        x, y, yaw = q[0] + off * math.cos(fyaw), q[1] + off * math.sin(fyaw), way_yaw
                    key = (cul, role)
                    n_of[key] = n_of.get(key, 0) + 1
                    places.append(dict(culture=cul, role=role, piece=r['piece'], src=r['src'], x=x + cx0, y=y + cy0, yaw=yaw, n=n_of[key]))
                    counts[r['piece']] = counts.get(r['piece'], 0) + 1
    return [f for i, f in enumerate(fences) if i not in gone], places, counts


def custom_rows(placements):
    """Our own pieces: CustomAssets rows (asset, x, y, yaw_deg, dz) in map metres."""
    return [(p['piece'], p['x'], p['y'], math.degrees(p['yaw']), 0.0) for p in placements if p['src'] == 'own']


def xml(placements, ground, cx0, cy0, parts=None, known=None, extent=None):
    """countryside cells of the native and composed pieces: ({(ix, iy): [entity xml]}, counts). ground(scene x, scene y) -> z."""
    parts = parts_table() if parts is None else parts
    groups, counts = {}, {}

    def ent(name, prefab, x, y, yaw, dz=0.0, pitch=0.0, roll=0.0, scale=1.0):
        if known is not None and prefab not in known:
            counts['unknown prefab ' + prefab] = counts.get('unknown prefab ' + prefab, 0) + 1
            return
        z = ground(x, y) + dz
        groups.setdefault((int(x // CELL), int(y // CELL)), []).append(
            f'<game_entity name="{name}" prefab="{prefab}"><transform position="{x:.3f}, {y:.3f}, {z:.3f}" '
            f'rotation_euler="{math.radians(pitch):.4f}, {math.radians(roll):.4f}, {yaw:.4f}" scale="{scale:.3f}, {scale:.3f}, {scale:.3f}"/>'
            f'</game_entity>')
    for p in placements:
        if p['src'] == 'own':
            continue
        x, y = p['x'] - cx0, p['y'] - cy0
        if extent is not None and not (0.0 <= x < extent[0] and 0.0 <= y < extent[1]):
            counts['outside the window'] = counts.get('outside the window', 0) + 1
            continue
        name = f'road_kit:{p["culture"]}:{p["role"]}:{p["n"]}'
        if p['src'] == 'new':
            vs = parts.get(p['piece'])
            if not vs:
                counts['no parts for ' + p['piece']] = counts.get('no parts for ' + p['piece'], 0) + 1
                continue
            v = vs[int(_h('variant', name) * len(vs)) % len(vs)]
            ca, sa = math.cos(p['yaw']), math.sin(p['yaw'])
            for k, (part, dx, dy, dz, yaw, pitch, roll, scale) in enumerate(v, 1):
                ent(f'{name}/{k}', part, x + ca * dx - sa * dy, y + sa * dx + ca * dy, p['yaw'] + math.radians(yaw), dz, pitch, roll, scale)
        else:
            ent(name, p['piece'], x, y, p['yaw'])
        counts[p['piece']] = counts.get(p['piece'], 0) + 1
    return groups, counts
