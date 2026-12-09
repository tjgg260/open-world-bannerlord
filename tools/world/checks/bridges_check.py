"""Oddity check (audit 11-27, D040 / D041): one bridge per crossing, a bridge only where a road of rank crosses narrow water.

  python -I bridges_check.py <module dir> <scene> [--cap-stone M] [--cap-timber M] [--near M]

Reads native_bridges_<scene>.tsv (id cx cy ax ay bx by span kind nav tier culture deck; scene metres). FAILs:
- TANGLE: two bridges whose spans come within --near m of each other (default 25): one crossing, one bridge (rm89vc11: five
  meet at two points 12.7 m apart north-west of Sargot, a 36 m timber deck lying along three stone spans);
- LONG: a stone span over --cap-stone m (default 120) or a timber one over --cap-timber m (default 40) (rm89vc11: 518 m and
  278 m over the sea's inlets -- dams, not crossings);
- RANK: a stone bridge on a track (tier 3), or any bridge off the road network (tier 0).
Verdict: "bridges: N, worst span S m; T in tangles, L too long, R off rank"; exit 1 if any."""
import math
import os
import sys

NL, TAB = chr(10), chr(9)


def read(M, scene):
    rows = []
    p = os.path.join(M, f'native_bridges_{scene}.tsv')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip(NL).split(TAB)
        try:
            rows.append(dict(id=f[0], a=(float(f[3]), float(f[4])), b=(float(f[5]), float(f[6])), span=float(f[7]), kind=f[8],
                             nav=f[9] == '1', tier=int(f[10]) if f[10] else 0))
        except (ValueError, IndexError):
            pass
    return rows


def seg_dist(p, q, r, s):
    """The least distance between segments pq and rs (2-D)."""
    def pt_seg(x, a, b):
        ax, ay, bx, by = a[0], a[1], b[0], b[1]
        dx, dy = bx - ax, by - ay
        L = dx * dx + dy * dy
        t = 0.0 if L == 0 else max(0.0, min(1.0, ((x[0] - ax) * dx + (x[1] - ay) * dy) / L))
        return math.hypot(x[0] - ax - t * dx, x[1] - ay - t * dy)

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    d1, d2, d3, d4 = cross(r, s, p), cross(r, s, q), cross(p, q, r), cross(p, q, s)
    if ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0)):
        return 0.0
    return min(pt_seg(p, r, s), pt_seg(q, r, s), pt_seg(r, p, q), pt_seg(s, p, q))


def run(M, scene, cap_stone=120.0, cap_timber=40.0, near=25.0, out=print):
    br = read(M, scene)
    if not br:
        out('bridges: none listed')
        return False
    tangles, groups = [], {}
    for i in range(len(br)):
        for j in range(i + 1, len(br)):
            d = seg_dist(br[i]['a'], br[i]['b'], br[j]['a'], br[j]['b'])
            if d <= near:
                tangles.append((d, br[i]['id'], br[j]['id']))
                gi, gj = groups.get(br[i]['id'], {br[i]['id']}), groups.get(br[j]['id'], {br[j]['id']})
                g = gi | gj
                for k in g:
                    groups[k] = g
    clusters = {frozenset(g) for g in groups.values()}
    long_ = [b for b in br if b['span'] > (cap_timber if b['kind'] == 'timber' else cap_stone)]
    rank = [b for b in br if b['tier'] == 0 or (b['tier'] == 3 and b['kind'] == 'stone')]
    by = {b['id']: b for b in br}
    for c in sorted(clusters, key=lambda g: -len(g)):
        bs = sorted((by[k] for k in c), key=lambda b: -b['span'])
        mx = sum(b['a'][0] + b['b'][0] for b in bs) / (2 * len(bs)); my = sum(b['a'][1] + b['b'][1] for b in bs) / (2 * len(bs))
        out(f'  TANGLE {len(bs)} bridges round ({mx:.0f},{my:.0f}): ' + ', '.join(f'{b["id"]} {b["kind"]} {b["span"]:.0f} m T{b["tier"]}' for b in bs))
    for b in sorted(long_, key=lambda b: -b['span']):
        out(f'  LONG {b["id"]} {b["kind"]} {b["span"]:.0f} m T{b["tier"]}{" navigable" if b["nav"] else ""} '
            f'from ({b["a"][0]:.0f},{b["a"][1]:.0f}) to ({b["b"][0]:.0f},{b["b"][1]:.0f})')
    for b in rank:
        out(f'  RANK {b["id"]} {b["kind"]} {b["span"]:.0f} m on tier {b["tier"]}')
    in_t = sum(len(c) for c in clusters)
    out(f'bridges: {len(br)}, worst span {max(b["span"] for b in br):.0f} m; {in_t} in {len(clusters)} tangles '
        f'(spans within {near:g} m), {len(long_)} too long (stone over {cap_stone:g} m, timber over {cap_timber:g} m), {len(rank)} off rank')
    return bool(clusters or long_ or rank)


if __name__ == '__main__':
    a = sys.argv[1:]
    opt = lambda k, d: float(a[a.index(k) + 1]) if k in a else d
    sys.exit(1 if run(a[0], a[1], opt('--cap-stone', 120.0), opt('--cap-timber', 40.0), opt('--near', 25.0)) else 0)
