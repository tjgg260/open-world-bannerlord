r"""The hybrid pilot's screenshot set (HYBRID_WORLD.md section 5, step 3): ten named cameras at real places round Sargot, picked
from a hybrid build's own tables, written as the pair harness's spot files into the module (pairs.tsv, pair_frames.tsv:
AutoTestPair reads the module's own before the data root's). The frames are the identity: spots are the mini scene's own
coordinates, so the same spots serve the hybrid build and its twin (same window, same placement).

    python -I shots_sargot.py <module dir> <hybrid scene> [<twin scene>]   -> pairs.tsv, pair_frames.tsv, shots_<scene>.txt
    (line 1: the hybrid's requests; line 2: the twin's; then the notes)

Ids: '<settlement nearest the spot>@hyw2' (the hybrid) and '...@hyw0' (the twin). The world half waits for the part before
'@' to finish streaming (AutoTestPair.Ready: StreamComplete(SettlementOf(id)), up to 120 s a shot), so it must be a real
settlement near the spot, and the two worlds' ids differ so their screenshots (screens/pair_<id>_<spot>_<hour>_world.png)
don't overwrite each other.

Spots (eye 1.7 m over the ground; yaw = compass bearing clockwise from +Y, pitch up positive, fov 60):
  talivel_crag    the lowest meadow point 220 m from Talivel Castle (castle_V7), looking up at it          (ref 1)
  usanc_approach  150 m out on Usanc's (castle_V1) gate axis, looking at the gate                          (ref 1)
  sargot_walls    50 m past Sargot's own ground, square to its gate axis, looking at the walls             (refs 1, 2)
  sargot_gate_rd  300 m out along the road that leaves Sargot's gate, looking back at it                   (ref 6)
  echarfurd_toft  past Echarfurd's (village_V1_2) croft ring, looking in at the village                    (ref 5)
  echarfurd_pond  at the end of Echarfurd's pond path, looking across the water                             (ref 4)
  fields          25 m off the crop strips nearest Echarfurd, looking at them                               (ref 5)
  charas_road     the road vertex closest to the line between Sargot's and Charas' gates (30 % or more from each end),
                  looking towards Charas
  pond_2          the pond path end of the hybrid village nearest Sargot after Echarfurd                    (ref 4)
  croft_2         past that village's croft ring, looking in                                                (ref 5)
"""
import math
import os
import sys

HOURS = (10, 17)


def bearing(dx, dy):
    return math.degrees(math.atan2(dx, dy)) % 360.0


class Heights:
    """The build's fine heights (terrain_fine_<scene>/<x>_<y>.u16, x-major u16 over meta.txt's hmin..hmax): scene x, y -> m."""

    def __init__(self, M, scene):
        import numpy as np
        self.np = np
        self.d = os.path.join(M, f'terrain_fine_{scene}')
        meta = dict(l.split(None, 1) for l in open(os.path.join(self.d, 'meta.txt')).read().splitlines())
        self.V, self.lo, self.hi = int(meta['V']), float(meta['hmin']), float(meta['hmax'])
        self.q, self.ns = float(meta['quad']), float(meta['node_size'])
        self.nodes = {}

    def __call__(self, x, y):
        nx, ny = int(x // self.ns), int(y // self.ns)
        if (nx, ny) not in self.nodes:
            p = os.path.join(self.d, f'{nx}_{ny}.u16')
            self.nodes[(nx, ny)] = (self.np.fromfile(p, '<u2').reshape(self.V, self.V) if os.path.exists(p) else None)
        a = self.nodes[(nx, ny)]
        if a is None:
            return float('nan')
        i = min(max(int(round((x - nx * self.ns) / self.q)), 0), self.V - 1)
        j = min(max(int(round((y - ny * self.ns) / self.q)), 0), self.V - 1)
        return self.lo + float(a[i, j]) / 65535.0 * (self.hi - self.lo)


def clear_view(hg, x, y, tx, ty, tz, skip_near, eye=1.7, need=1.5):
    """The least clearance (m) of the sightline from (x, y, ground + eye) to (tx, ty, tz) over the ground, leaving out the
    first 15 m and the last skip_near m (the target's own walls); nan if the ground is unknown."""
    z0 = hg(x, y) + eye
    L = math.hypot(tx - x, ty - y)
    worst = float('inf')
    s = 15.0
    while s < L - skip_near:
        f = s / L
        g = hg(x + (tx - x) * f, y + (ty - y) * f)
        if g != g:
            return float('nan')
        worst = min(worst, z0 + (tz - z0) * f - g)
        s += 4.0
    return worst


def best_view(hg, S, cands, height, near, want=300.0):
    """The candidate (x, y, kind, note) with a clear view of settlement S (its centre, ground + height): the line clears
    the ground by 1.5 m; roads and crop strips first (open ground), then the distance nearest want."""
    # Crop strips first: open ground (hy3's sheets: from roads 300 m out, the woods still hid Talivel and Usanc).
    rank = {'field': 0, 'road': 1, 'meadow': 2}
    tz = hg(S['x'], S['y']) + height
    out = []
    for x, y, kind, note in cands:
        d = math.hypot(S['x'] - x, S['y'] - y)
        c = clear_view(hg, x, y, S['x'], S['y'], tz, near)
        if c == c and c >= 1.5:
            out.append((rank.get(kind, 3), abs(d - want), -c, x, y, kind, note, d, c))
    if not out:
        return None
    out.sort()
    _, _, _, x, y, kind, note, d, c = out[0]
    return x, y, kind, note, d, c, tz


def main(M, scene, twin='cwe_naval_hy0', tag='hyw2', twin_tag='hyw0'):
    sett = {}
    for line in open(os.path.join(M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        c = line.rstrip('\n').split('\t')
        if len(c) >= 8:
            sett[c[0]] = dict(kind=c[1], x=float(c[2]), y=float(c[3]), gx=float(c[4]), gy=float(c[5]), r=float(c[6]), outer=float(c[7]))
    feats = []
    for line in open(os.path.join(M, f'hybrid_features_{scene}.tsv'), encoding='utf-8'):
        if line.startswith('#') or not line.strip():
            continue
        feats.append(line.rstrip('\n').split('\t'))
    roads = []
    rp = os.path.join(M, f'native_roads_{scene}.tsv')
    if os.path.exists(rp):
        for line in open(rp, encoding='utf-8'):
            pts = [tuple(float(v) for v in p.split(',')) for p in line.split()]
            if len(pts) >= 2:
                roads.append(pts)
    spots, notes, looked = [], [], {}

    def add(name, x, y, yaw, pitch, what, looks=None):
        """looks: the settlement the shot is about (its id's part before '@', waited for); default the nearest."""
        spots.append((name, x, y, yaw, pitch))
        if looks:
            looked[name] = looks
        notes.append(f'{name}: ({x:.1f}, {y:.1f}) yaw {yaw:.0f} pitch {pitch:+.0f} -- {what}')

    def f_of(kind, sid=None):
        return [f for f in feats if f[0] == kind and (sid is None or f[1] == sid)]
    S = sett['town_V1']
    # Roads may be in world coordinates in a windowed world: shift them onto the scene's if they don't reach Sargot.
    if roads:
        near = min(math.hypot(px - S['gx'], py - S['gy']) for pts in roads for px, py in pts[::5])
        if near > 2000:
            notes.append(f'roads: nearest {near:.0f} m from the gate -- not the scene frame; road spots skipped')
            roads = []
    # Views of the castles: from road vertices, crop strips or the meadow ring 150-600 m out whose sightline to the castle
    # (ground + 15 m) clears the terrain (hy2's sheets: from the lowest meadow point and from 150 m on the gate axis, trees
    # and the hill hid both castles in both worlds).
    hg = Heights(M, scene) if os.path.isdir(os.path.join(M, f'terrain_fine_{scene}')) else None

    def cands_near(sid, lo=150.0, hi=900.0):
        S_ = sett[sid]
        out = []
        for pts in roads:
            for px, py in pts[::2]:
                if lo <= math.hypot(px - S_['x'], py - S_['y']) <= hi:
                    out.append((px, py, 'road', 'a road'))
        for f in f_of('field'):
            fx, fy = float(f[2]), float(f[3])
            if lo <= math.hypot(fx - S_['x'], fy - S_['y']) <= hi:
                out.append((fx, fy, 'field', f'{f[1]} crop strips'))
        for f in f_of('meadow', sid):
            out.append((float(f[2]), float(f[3]), 'meadow', 'the meadow ring'))
        return out

    def castle_view(name, sid, height=15.0):
        S_ = sett.get(sid)
        if S_ is None or hg is None:
            return False
        b = best_view(hg, S_, cands_near(sid), height, S_['r'] + 20.0)
        if b is None:
            return False
        x, y, kind, note, d, c, tz = b
        pitch = math.degrees(math.atan2(tz - (hg(x, y) + 1.7), d))
        add(name, x, y, bearing(S_['x'] - x, S_['y'] - y), round(pitch + 1.0), f'{note}, {d:.0f} m out, the view clears the ground by {c:.1f} m', sid)
        return True
    # 1. Talivel's crag
    if not castle_view('talivel_crag', 'castle_V7'):
        m = f_of('meadow', 'castle_V7')
        if m:
            lo = min(m, key=lambda f: float(f[4]))
            x, y = float(lo[2]), float(lo[3])
            c = sett['castle_V7']
            add('talivel_crag', x, y, bearing(c['x'] - x, c['y'] - y), 6, f'the lowest of {len(m)} meadow points, ground {float(lo[4]):.1f}', 'castle_V7')
    # 2. Usanc's approach
    c = sett.get('castle_V1')
    if c and not castle_view('usanc_approach', 'castle_V1'):
        ux, uy = c['gx'] - c['x'], c['gy'] - c['y']
        L = math.hypot(ux, uy) or 1.0
        x, y = c['gx'] + ux / L * 150, c['gy'] + uy / L * 150
        add('usanc_approach', x, y, bearing(c['gx'] - x, c['gy'] - y), 3, 'on the gate axis', 'castle_V1')
    # 3. Sargot's walls, square to the gate axis
    ux, uy = S['gx'] - S['x'], S['gy'] - S['y']
    L = math.hypot(ux, uy) or 1.0
    px, py = -uy / L, ux / L
    x, y = S['x'] + px * (S['outer'] + 50), S['y'] + py * (S['outer'] + 50)
    add('sargot_walls', x, y, bearing(S['x'] - x, S['y'] - y), 5, 'square to the gate axis', 'town_V1')
    # 4. The gate road, 300 m out (the roads table stops at the settlement's own ground: ~100 m from the gate in the hy1 window)
    best = None
    for pts in roads:
        d0 = math.hypot(pts[0][0] - S['gx'], pts[0][1] - S['gy'])
        d1 = math.hypot(pts[-1][0] - S['gx'], pts[-1][1] - S['gy'])
        if min(d0, d1) < 160 and (best is None or min(d0, d1) < best[0]):
            best = (min(d0, d1), pts if d0 <= d1 else pts[::-1])
    if best:
        # The table holds graph edges: a stub from the gate (55 m in hy1) goes on in the edge that starts where it ends, the
        # one heading furthest from the gate.
        pts, used = list(best[1]), {id(best[1])}
        while True:
            run = sum(math.hypot(b[0] - a[0], b[1] - a[1]) for a, b in zip(pts, pts[1:]))
            if run >= 300:
                break
            e = pts[-1]
            nxt = []
            for q in roads:
                if id(q) in used:
                    continue
                for cand in (q, q[::-1]):
                    if math.hypot(cand[0][0] - e[0], cand[0][1] - e[1]) < 8.0:
                        nxt.append((math.hypot(cand[-1][0] - S['gx'], cand[-1][1] - S['gy']), id(q), cand))
            if not nxt:
                break
            _, qi, cand = max(nxt)
            used.add(qi)
            pts += list(cand[1:])
        run, prev, along = 0.0, pts[0], []
        for p in pts[1:]:
            run += math.hypot(p[0] - prev[0], p[1] - prev[1])
            prev = p
            along.append((p[0], p[1], run))
            if run >= 450:
                break
        # The road vertex 120-450 m out whose sightline to the gate (ground + 8 m) clears the terrain, nearest 250 m (hy2's
        # sheets: from 300 m out Sargot barely showed); else 300 m out as before.
        G = dict(x=S['gx'], y=S['gy'])
        b = best_view(hg, G, [(x, y, 'road', f'{r_:.0f} m along the road') for x, y, r_ in along if r_ >= 120], 8.0, 20.0, want=250.0) if hg else None
        if b:
            x, y, kind, note, d, c, tz = b
            pitch = math.degrees(math.atan2(tz - (hg(x, y) + 1.7), d))
            add('sargot_gate_rd', x, y, bearing(S['gx'] - x, S['gy'] - y), round(pitch + 1.0), f'{note}, the view clears the ground by {c:.1f} m', 'town_V1')
        else:
            x, y, r_ = min(along, key=lambda a: abs(a[2] - 300.0))
            add('sargot_gate_rd', x, y, bearing(S['gx'] - x, S['gy'] - y), 1, f'{r_:.0f} m along the road', 'town_V1')
    # 5-6. Echarfurd: a croft viewpoint and its pond
    def village_spots(vid, tag_t, tag_p):
        cr = f_of('croft', vid)
        if cr:
            f = cr[len(cr) // 3]
            x, y, a = float(f[2]), float(f[3]), float(f[4])
            add(tag_t, x, y, bearing(math.cos(a), math.sin(a)), -2, f'{vid} croft ring, looking in', vid)
        pe, po = f_of('pond_end', vid), f_of('pond', vid)
        if pe and po:
            x, y = float(pe[0][2]), float(pe[0][3])
            cx, cy = float(po[0][2]), float(po[0][3])
            bx, by = x - (cx - x) * 0.4, y - (cy - y) * 0.4     # a few metres back up the path
            add(tag_p, bx, by, bearing(cx - bx, cy - by), -6, f'{vid} pond, r {float(po[0][4]):.1f} m', vid)
    village_spots('village_V1_2', 'echarfurd_toft', 'echarfurd_pond')
    # 7. Fields by Echarfurd
    E = sett.get('village_V1_2')
    fl = [f for f in f_of('field') if f[5] == 'crops']
    if fl and E:
        f = min(fl, key=lambda f: math.hypot(float(f[2]) - E['x'], float(f[3]) - E['y']))
        x, y, yaw = float(f[2]), float(f[3]), float(f[4])
        ex, ey = x + math.cos(yaw + math.pi / 2) * 25, y + math.sin(yaw + math.pi / 2) * 25
        add('fields', ex, ey, bearing(x - ex, y - ey), -3, f'crop strips of {f[1]}', f[1])
    # 8. The road to Charas, half way: the road vertex closest to the straight line between the gates, not too near either
    C = sett.get('town_V7')
    if C and roads:
        G = math.hypot(C['gx'] - S['gx'], C['gy'] - S['gy'])

        def detour(p):
            a, b = math.hypot(p[0] - S['gx'], p[1] - S['gy']), math.hypot(p[0] - C['gx'], p[1] - C['gy'])
            return a + b + (1e6 if min(a, b) < 0.3 * G else 0.0)
        p = min((p for pts in roads for p in pts), key=detour)
        add('charas_road', p[0], p[1], bearing(C['gx'] - p[0], C['gy'] - p[1]), 1,
            f'{math.hypot(p[0] - S["gx"], p[1] - S["gy"]):.0f} m from Sargot\'s gate, {math.hypot(p[0] - C["gx"], p[1] - C["gy"]):.0f} m from Charas\'')
    # A farmstead: the cut ring's hut cluster nearest Sargot, from 30 m on its Sargot side.
    fm = f_of('farm')
    if fm:
        f = min(fm, key=lambda f: math.hypot(float(f[2]) - S['x'], float(f[3]) - S['y']))
        x, y = float(f[2]), float(f[3])
        d = math.hypot(S['x'] - x, S['y'] - y) or 1.0
        ex, ey = x + (S['x'] - x) / d * 30, y + (S['y'] - y) / d * 30
        add('farmstead', ex, ey, bearing(x - ex, y - ey), -2, f'{f[1]} farmstead, {d:.0f} m from Sargot', f[1])
    # 9-10. The next hybrid village with a pond (ponds off, --hybrid-ponds: with crofts; no pond_2 then)
    ponds = sorted({f[1] for f in f_of('pond')} - {'village_V1_2'},
                   key=lambda v: math.hypot(sett[v]['x'] - S['x'], sett[v]['y'] - S['y']) if v in sett else 1e9)
    if not ponds:
        ponds = sorted({f[1] for f in f_of('croft')} - {'village_V1_2'},
                       key=lambda v: math.hypot(sett[v]['x'] - S['x'], sett[v]['y'] - S['y']) if v in sett else 1e9)
    if ponds:
        village_spots(ponds[0], 'croft_2', 'pond_2')
    # Ids: the settlement nearest each spot (towns, castles, villages: what the loader streams), '@hyw2' for the hybrid and
    # '@hyw0' for the twin -- see the module docstring.
    places = {k: v for k, v in sett.items() if v['kind'] in ('town', 'castle', 'village')}

    def near(x, y):
        return min(places, key=lambda k: math.hypot(places[k]['x'] - x, places[k]['y'] - y))
    worlds = ((tag, scene), (twin_tag, twin))
    owner = {name: looked.get(name) if looked.get(name) in places else near(x, y) for name, x, y, *_ in spots}
    # The module's spot files are shared by every queued shot run: keep the other tags' rows, replace only these two
    # (rewriting the whole file stripped a queued run's hyw4 spots, 2026-11-08 01:30).
    mine = {t_ for t_, _ in worlds}

    def kept(path):
        if not os.path.exists(path):
            return []
        return [l for l in open(path, encoding='utf-8').read().splitlines()
                if l.strip() and not l.startswith('#') and l.split('\t', 1)[0].rpartition('@')[2] not in mine]
    old_pairs, old_frames = kept(os.path.join(M, 'pairs.tsv')), kept(os.path.join(M, 'pair_frames.tsv'))
    with open(os.path.join(M, 'pairs.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# settlement_id\tspot\tscene_x\tscene_y\tscene_z\tyaw_deg\tpitch_deg\tfov (shots_sargot.py)\n')
        fh.writelines(l + '\n' for l in old_pairs)
        for t_, _ in worlds:
            for name, x, y, yaw, pitch in spots:
                fh.write(f'{owner[name]}@{t_}\t{name}\t{x:.1f}\t{y:.1f}\tg+1.7\t{yaw:.0f}\t{pitch:.0f}\t60\n')
    with open(os.path.join(M, 'pair_frames.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# settlement_id\tscene\ttheta_deg\ttx\tty\tdz (shots_sargot.py: the identity, spots in the scene\'s own frame)\n')
        fh.writelines(l + '\n' for l in old_frames)
        for t_, sc in worlds:
            for o in sorted(set(owner.values())):
                fh.write(f'{o}@{t_}\t{sc}\t0\t0\t0\t0\n')
    req = [';'.join(f'{owner[name]}@{t_}:{name}:{h}' for h in HOURS for name, *_ in spots) for t_, _ in worlds]
    notes = [f'{n} [{owner[n.split(":", 1)[0]]}]' if n.split(':', 1)[0] in owner else n for n in notes]
    with open(os.path.join(M, f'shots_{scene}.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(req[0] + '\n' + req[1] + '\n' + '\n'.join(notes) + '\n')
    print(f'{len(spots)} spots, {len(spots) * len(HOURS)} requests')
    print('\n'.join(notes))
    return req


if __name__ == '__main__':
    main(*sys.argv[1:6])
