"""Ship lanes on the perched rivers (R-133, 2026-11-29): where a live ship can sail on the ribbons' own water, above the sea.

ship_lanes.py keeps a lane only where the carved bed is MIN_DEPTH under the SEA, so a valley whose rivers all stand over
the sea (rm89vc11) has no lanes, and RiverShips has nothing to steer by. But the water field (water_field_query, shipped on)
already gives a hull the ribbon's own level at both native water-level loads (buoyancy and the point query), so a ship floats
there. This writes lanes from the ribbons and the 2D bake instead:

- a section is sailable where the bake's centre depth is at least DRAUGHT + MARGIN and the ribbon at least MIN_WIDTH wide;
- a lane never crosses a planned fall or rapids (a surface steeper than GRADE_MAX between two sections). Native's buoyancy
  reads ONE level per hull, at its origin (cave B, WaterFieldPatch): the field's bilinear level follows a gentle slope
  smoothly as the hull moves, but a fall is a jump, and on a steep surface the hull floats flat while the drawn water tilts
  past it (1 % over a 30 m hull: 0.3 m). Each such break is a head of navigation (flag head_fall; portage, Ctrl+G, carries
  a ship past it);
- a lane ends where the water grows too shallow or narrow (head_shallow), or at a gap in the ribbon over GAP_BREAK m;
- a lane's downstream end within MOUTH_DW of the sea level is a mouth (it opens into the global water);
- a tributary's downstream end within JOIN m of another lane, at a level within STEP_MAX, joins it there;
- runs shorter than MIN_RUN are dropped (no room to turn a hull: 30-40 m);
- nodes under DEEP m are flagged shallow (only CanNavigateShallowWater hulls, RIVERS 7.2).

DRAUGHT is the War Sails liburna's from its prefab buoyancy volumes (NavalDLC_whiteboxShips_visuals.xml liburna_ship_visual:
457 floater columns 0.6 m square, keel -2.99 m under the hull origin; mass 50-60 t on water of 1000 kg/m3 floats at 1.05-1.19
m). The other hulls' volumes are generated in the binary packs (the Volume_generator script), so this is an estimate: the
probe (a live hull on reach 0's tail pool) measures it.

Depth: the bake's mid-channel depth (water_flow_<scene>.tsv) where the module has one; else (a world build, which runs
before any bake: --depth still) the still-water depth, the ribbon's W over the built bed (terrain.bin, ship_lanes.heights at
its 12 m plan step) at the same 5 points across each section. Still water reads deeper than the bake on a fast reach (the
bake's surface draws down over a riffle), so a bake rerun with --merge replaces a build's lanes.

Output: native_ship_lanes_<scene>.tsv in ship_lanes.py's format (N id x y depth width flow_x flow_y flags | E downstream
upstream length). Every node carries the flag `river`. With --merge, the file's other lanes (the sea-level ones) are kept and
these appended after them; nodes already flagged `river` (an earlier run of this) are dropped first, with their edges.

The world build runs it after ship_lanes.py when the wrapper gets -RiverLanes (world_build_full_world.ps1; off by default).

  python -I river_lanes.py <module dir> <scene> [--ribbons R.tsv] [--flow F.tsv | --depth still] [--cells C] [--sea 26.9]
                           [--merge] [--out PATH]
"""
import argparse
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

DRAUGHT = 1.2        # m: the liburna's estimated draught (the module docstring)
MARGIN = 0.5         # m of water under the keel
DEEP = 2.5           # m: a lane node under this is shallow (only CanNavigateShallowWater hulls)
MIN_WIDTH = 15.0     # m of water across (one ship to pass; RIVERS 4.2)
STEP_MAX = 0.3       # m: a tributary joins another lane only at a level this close
GRADE_MAX = 0.01     # a steeper surface between two sections is rapids: no lane (and a hull would heel on it)
GAP_BREAK = 120.0    # m: sections further apart than this are not one lane (a hole in the ribbon)
MIN_RUN = 150.0      # m: a shorter lane is dropped (no room to turn a hull)
SPACING = 25.0       # m: the least distance between two lane nodes (a run's ends always kept)
JOIN = 60.0          # m: a lane's downstream end this close to another lane joins it
MOUTH_DW = 0.5       # m: a downstream end this close over the sea level is a mouth


def read_ribbons(path):
    import water_slopes
    return water_slopes.read(path)


def read_flow(path):
    import water_bake
    return water_bake.read_flow(path)


def index(secs):
    """Per reach its sections in file order, each given _i, its place in the reach (the flow file's join key)."""
    by = {}
    for s in secs:
        s['_i'] = len(by.setdefault(s['reach'], []))
        by[s['reach']].append(s)
    return by


def still_flow(secs, H, hs):
    """No bake: the still-water depth per section, W minus the built bed at 5 points from the left bank to the right (the
    bake's own layout), bilinear in the heights grid H (rows y, columns x, step hs, origin 0,0)."""
    ny, nx = H.shape

    def bed(x, y):
        fx, fy = min(max(x / hs, 0.0), nx - 1.001), min(max(y / hs, 0.0), ny - 1.001)
        j, i = int(fx), int(fy)
        u, v = fx - j, fy - i
        return float((H[i, j] * (1 - u) + H[i, j + 1] * u) * (1 - v) + (H[i + 1, j] * (1 - u) + H[i + 1, j + 1] * u) * v)
    out = {}
    index(secs)
    for s in secs:
        d = []
        for t in (0.0, 0.25, 0.5, 0.75, 1.0):
            x, y = s['lx'] + (s['rx'] - s['lx']) * t, s['ly'] + (s['ry'] - s['ly']) * t
            d.append(max(0.0, s['W'] - bed(x, y)))
        out[(s['reach'], s['_i'])] = dict(depth=d)
    return out


def runs(S, flow, draught=DRAUGHT, margin=MARGIN):
    """One reach's sections (downstream order) -> sailable runs: list of (sections [(s, depth, width)], up_why, down_why), where
    a why is the head's cause at that end: 'fall', 'shallow' or 'gap' (or 'end' at the reach's own end)."""
    need = draught + margin
    out = []
    cur, start_why = [], 'end'
    for i, s in enumerate(S):
        f = flow.get((s['reach'], s['_i']))
        depth = f['depth'][len(f['depth']) // 2] if f else float('nan')
        width = math.hypot(s['rx'] - s['lx'], s['ry'] - s['ly'])
        ok = f is not None and depth >= need and width >= MIN_WIDTH
        if not ok:
            if cur:
                out.append((cur, start_why, 'shallow'))
                cur = []
            start_why = 'shallow'
            continue
        cur.append((s, depth, width))
        if i + 1 < len(S):
            n = S[i + 1]
            gap = math.hypot(n['x'] - s['x'], n['y'] - s['y'])
            why = ('gap' if gap > GAP_BREAK else 'fall' if (s['fall'] or abs(s['W'] - n['W']) > GRADE_MAX * max(gap, 1.0)) else None)
            if why:
                out.append((cur, start_why, why))
                cur, start_why = [], why
    if cur:
        out.append((cur, start_why, 'end'))
    return out


def run_length(run):
    return sum(math.hypot(b[0]['x'] - a[0]['x'], b[0]['y'] - a[0]['y']) for a, b in zip(run, run[1:]))


def thin(run, spacing=SPACING):
    """Keep the run's ends and nodes at least `spacing` apart."""
    keep = [run[0]]
    for r in run[1:-1]:
        if math.hypot(r[0]['x'] - keep[-1][0]['x'], r[0]['y'] - keep[-1][0]['y']) >= spacing:
            keep.append(r)
    if len(run) > 1:
        keep.append(run[-1])
    return keep


def lanes(secs, flow, sea=None, draught=DRAUGHT, margin=MARGIN):
    """-> nodes [dict(x, y, depth, width, flow, flags, W, reach)], edges [(down, up, length)], report lines."""
    by = index(secs)
    nodes, edges, rep = [], [], []
    chains = []   # (node ids downstream -> upstream order is reversed below), per run
    dropped = 0
    for rid in sorted(by):
        S = by[rid]                                # (file order: downstream, as the flow file's i counts)
        for run, up_why, down_why in runs(S, flow, draught, margin):
            if run_length(run) < MIN_RUN:
                dropped += 1
                continue
            run = thin(run)
            ids = []
            for j, (s, depth, width) in enumerate(run):
                nxt = run[j + 1][0] if j + 1 < len(run) else None
                prv = run[j - 1][0] if j > 0 else None
                a, b = (s, nxt) if nxt else (prv, s)
                dx, dy = b['x'] - a['x'], b['y'] - a['y']
                L = max(1e-6, math.hypot(dx, dy))
                flags = {'river'}
                if depth < DEEP:
                    flags.add('shallow')
                nodes.append(dict(x=s['x'], y=s['y'], depth=depth, width=width, flow=(dx / L, dy / L), flags=flags, W=s['W'], reach=rid))
                ids.append(len(nodes) - 1)
            # the upstream end (first, the reach runs downstream) and the downstream end (last)
            if up_why in ('fall', 'gap'):
                nodes[ids[0]]['flags'].add('head_fall' if up_why == 'fall' else 'head_shallow')
            elif up_why == 'shallow' or up_why == 'end':
                nodes[ids[0]]['flags'].add('head_shallow')
            chains.append((ids, down_why))
            rep.append(f'  run: reach {rid} sections {run[0][0]["k"]}-{run[-1][0]["k"]}, {run_length(run):.0f} m, from '
                       f'({run[0][0]["x"]:.0f},{run[0][0]["y"]:.0f}) W {run[0][0]["W"]:.2f}, depth {min(r[1] for r in run):.2f}-'
                       f'{max(r[1] for r in run):.2f} m, width {min(r[2] for r in run):.0f}-{max(r[2] for r in run):.0f} m; '
                       f'ends: up {up_why}, down {down_why}')
            for d_, u_ in zip(ids[1:], ids[:-1]):
                edges.append((d_, u_, math.hypot(nodes[d_]['x'] - nodes[u_]['x'], nodes[d_]['y'] - nodes[u_]['y'])))
    # downstream ends: a mouth at the sea, a join onto another lane, else a head of navigation (ships stop there too)
    joins = mouths = 0
    for ids, down_why in chains:
        end = nodes[ids[-1]]
        own = set(ids)
        best, bd = None, JOIN
        for k, n in enumerate(nodes):
            if k in own or abs(n['W'] - end['W']) > STEP_MAX:
                continue
            d = math.hypot(n['x'] - end['x'], n['y'] - end['y'])
            if d < bd:
                best, bd = k, d
        if best is not None:                       # (a tributary meeting its trunk, even near the sea)
            edges.append((best, ids[-1], bd))
            joins += 1
        elif sea is not None and end['W'] - sea <= MOUTH_DW:
            end['flags'].add('mouth')
            mouths += 1
        else:
            end['flags'].add('head_fall' if down_why == 'fall' else 'head_shallow')
    km = sum(l for _, _, l in edges) / 1000.0
    cnt = lambda f: sum(1 for n in nodes if f in n['flags'])
    rep.append(f'perched river lanes: {len(nodes)} nodes, {len(edges)} edges, {km:.2f} km in {len(chains)} runs '
               f'({dropped} under {MIN_RUN:.0f} m dropped); need {draught + margin:.2f} m of water, {MIN_WIDTH:.0f} m across')
    rep.append(f'  mouths {mouths}, joins {joins}, heads at falls {cnt("head_fall")}, where it grows shallow {cnt("head_shallow")}, '
               f'shallow nodes {cnt("shallow")}')
    return nodes, edges, rep


def read_lanes(path):
    """An existing native_ship_lanes_ file -> (N rows, E rows) as split fields."""
    N, E = [], []
    if not os.path.exists(path):
        return N, E
    with open(path, encoding='utf-8') as fh:
        rows = fh.read().split('\n')
    for line in rows:
        f = line.split('\t')
        if f[0] == 'N':
            N.append(f)
        elif f[0] == 'E':
            E.append(f)
    return N, E


def drop_river(N, E):
    """An earlier run's perched lanes (flag river) out of a lanes file's rows, the rest renumbered from 0."""
    keep = [f for f in N if 'river' not in (f[8].split(',') if len(f) > 8 else [])]
    new = {f[1]: str(i) for i, f in enumerate(keep)}
    KN = [[f[0], new[f[1]]] + f[2:] for f in keep]
    KE = [[f[0], new[f[1]], new[f[2]]] + f[3:] for f in E if f[1] in new and f[2] in new]
    return KN, KE, len(N) - len(keep)


def write(path, nodes, edges, keep_N=(), keep_E=()):
    base = len(keep_N)
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# N id x y depth width flow_x flow_y flags | E downstream upstream length (river_lanes.py: perched lanes after '
                 f'{base} kept nodes)\n')
        for f in keep_N:
            fh.write('\t'.join(f[:9]) + '\n')
        for i, n in enumerate(nodes):
            fh.write(f"N\t{base + i}\t{n['x']:.1f}\t{n['y']:.1f}\t{n['depth']:.2f}\t{n['width']:.0f}\t{n['flow'][0]:.3f}\t"
                     f"{n['flow'][1]:.3f}\t{','.join(sorted(n['flags']))}\n")
        for f in keep_E:
            fh.write('\t'.join(f[:4]) + '\n')
        for a, b, l in edges:
            fh.write(f'E\t{base + a}\t{base + b}\t{l:.1f}\n')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('scene')
    ap.add_argument('--ribbons', default=None, help="default: the module's water_ribbons_<scene>.tsv")
    ap.add_argument('--flow', default=None, help="the 2D bake's water_flow_<scene>.tsv (default: the module's)")
    ap.add_argument('--depth', choices=('auto', 'bake', 'still'), default='auto', help="auto: the bake's where its file exists, "
                    "else still water over the built bed")
    ap.add_argument('--cells', default=None, help="the world's cells name (world_meta_<cells>.txt: the sea level, as ship_lanes.py)")
    ap.add_argument('--sea', type=float, default=None, help='the scene water level: a lane ending this close over it is a mouth '
                    '(default: from --cells, else none)')
    ap.add_argument('--draught', type=float, default=DRAUGHT)
    ap.add_argument('--margin', type=float, default=MARGIN)
    ap.add_argument('--merge', action='store_true', help="keep the existing lanes file's lanes and append these")
    ap.add_argument('--out', default=None, help="default: the module's native_ship_lanes_<scene>.tsv")
    a = ap.parse_args()
    M = a.module_dir
    rp = a.ribbons or os.path.join(M, f'water_ribbons_{a.scene}.tsv')
    if not os.path.exists(rp):
        print('river lanes: no ribbons file', rp, '(a build without --river-slope-reaches): nothing to do')
        return
    secs = read_ribbons(rp)
    fp = a.flow or os.path.join(M, f'water_flow_{a.scene}.tsv')
    if a.depth == 'bake' or (a.depth == 'auto' and os.path.exists(fp)):
        flow, how = read_flow(fp), f'the bake ({fp})'
    else:
        import ship_lanes
        H, hs = ship_lanes.heights(M, a.scene, os.path.join(HERE, '.cache'), target=ship_lanes.PLAN_STEP)
        flow, how = still_flow(secs, H, hs), f'still water over the built bed ({hs:.1f} m heights)'
    sea = a.sea
    if sea is None and a.cells:
        import ship_lanes
        sea = ship_lanes.sea_level(M, a.cells)
    nodes, edges, rep = lanes(secs, flow, sea, a.draught, a.margin)
    rep.insert(0, f'river lanes: depth from {how}; sea {sea if sea is not None else "none"}')
    out = a.out or os.path.join(M, f'native_ship_lanes_{a.scene}.tsv')
    kn, ke = read_lanes(out) if a.merge else ([], [])
    kn, ke, gone = drop_river(kn, ke)
    write(out, nodes, edges, kn, ke)
    if a.merge:
        rep.append(f'  kept {len(kn)} nodes and {len(ke)} edges from the existing file ({gone} earlier river nodes replaced)')
    print('\n'.join(rep))
    print('wrote', out)


if __name__ == '__main__':
    main()
