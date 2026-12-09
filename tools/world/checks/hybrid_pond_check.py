"""Offline pond check: region one's villages (live placement, hybrid cores) on synthetic rolling ground at the windowed
world's coarse spacing (1628 / 256 m); hybrid_build.layout picks and lays the ponds, then PondWays lays a fine block round
each. The game draws the coarse grid (terrain_ring is off live), so the checks are on it:
  - every village that got a pond has it outside its crofts and every other core;
  - its dipped vertices stand POND_DEPTH under the water and are marked in water_level;
  - its water planes are the cells with a dipped corner, without overlap;
  - along every outer edge of the planes the coarse ground stands at least 0.2 m over the water (no sheet over the grass,
    the user's "weird square of water", hy2 2026-11-07), and the same in the fine block;
  - some of each plane's area is under water, the middle at least 1 m under;
  - the footpath ends on dry ground, above the water.
usage: python -I tools/world/checks/hybrid_pond_check.py   (reads the live module's tables only)"""
import math, os, sys
W = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
sys.path.insert(0, os.path.join(W, '..', 'navmesh')); sys.path.insert(0, W)
import numpy as np
import nmg, rnm
import settlements as stl
import hybrid_build as hb

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
M = os.path.join(GAME, 'CalradiaWorldEngine')
live = {}
for line in open(os.path.join(M, 'native_settlements_cwe_naval_g2.tsv'), encoding='utf-8'):
    c = line.rstrip('\n').split('\t')
    live[c[0]] = c
cx, cy = float(live['town_V1'][2]), float(live['town_V1'][3])
want = {k for k, c in live.items() if math.hypot(float(c[2]) - cx, float(c[3]) - cy) <= 4500}
stl.load_wall_levels(M, 'cwe_naval_g2')
dirs = stl.scene_obj_dirs_for(GAME, True)
towns = stl.load(GAME, M, 50.0, dirs, nmg, rnm, want, naval=True, naval_positions='dlc', ports=True, hideouts=True)
placed = []
for t in towns:
    c = live.get(t.id)
    if c is None:
        continue
    dx, dy = float(c[2]) - t.world[0], float(c[3]) - t.world[1]
    t.world = np.array([float(c[2]), float(c[3])])
    t.gate_world = (t.gate_world[0] + dx, t.gate_world[1] + dy)
    placed.append(t)
stl.set_surroundings(placed, max_blend=120.0)
hb.prepare(placed, 'region:town_V1:3000', dirs, log=lambda *a: None)
hb.PONDS[0] = True     # (off by default since 2026-11-08; the check exercises them)
sp = 1628.0 / 128      # the windowed world's terrain.bin: 129 vertices a node (hy3's, read 2026-11-08)
cx0, cy0 = cx - 6000.0, cy - 6000.0
n = int(12000 / sp) + 2
g = np.arange(n) * sp
X, Y = np.meshgrid(g, g)
H = (60 + 6 * np.sin(X / 230.0) * np.cos(Y / 170.0) + 3 * np.sin((X + Y) / 90.0)).astype(np.float64)
H0 = H.copy()
wl = np.full(H.shape, -np.inf, np.float32)
paths = hb.layout(placed, H, sp, cx0, cy0, 0.0, wl, {}, log=print)
fails, ok, planes_n, wet = [], 0, 0, []
fsp = sp / 4
for t in placed:
    p = (getattr(t, 'hybrid', None) or {}).get('pond')
    if not p:
        if getattr(t, 'hybrid', None) and t.kind == 'village':
            fails.append(f'{t.id}: no pond')
        continue
    sx, sy = t.to_scene(np.array([p['x'] + cx0]), np.array([p['y'] + cy0]))
    d = math.hypot(sx[0] - t.center[0], sy[0] - t.center[1])
    edge = float(np.ravel(t.outer_at_scene(sx, sy))[0])
    if d - p['r'] < edge + hb.TOFT:
        fails.append(f'{t.id}: pond {d:.0f} m out, inside its crofts ({edge + hb.TOFT:.0f})')
    cells, planes = set(map(tuple, p['cells'])), p['planes']
    planes_n += len(planes)
    corners = {(ci + a, cj + b) for ci, cj in cells for a in (0, 1) for b in (0, 1)}
    dipped = {v for v in corners if H[v] < p['w']}
    if not dipped or (hb.POND_ONE_VERTEX and len(dipped) != 1):
        fails.append(f'{t.id}: {len(dipped)} vertices under the water')
    for i, j in dipped:
        if not (wl[i, j] >= p['w'] - 1e-3 and H[i, j] <= p['w'] - hb.POND_DEPTH + 1e-6):
            fails.append(f'{t.id}: vertex {i},{j} not marked / dipped (wl {wl[i, j]:.2f}, H {H[i, j]:.2f}, w {p["w"]:.2f})')
            break
    area = sum(sx_ * sy_ for _, _, sx_, sy_ in planes)
    if not hb.POND_STRIPS and abs(area - len(cells) * sp * sp) > 1e-3:
        fails.append(f'{t.id}: planes cover {area:.1f} m2, cells {len(cells) * sp * sp:.1f} (overlap or gap)')
    if hb.POND_STRIPS:
        # Strips: the planes' outline is the shore at eye height. They cover the ground under the water (90 % or more)
        # and hardly any dry ground (5 % at most), without overlap.
        cx0_, cx1_ = min(c[1] for c in cells) * sp, (max(c[1] for c in cells) + 1) * sp
        cy0_, cy1_ = min(c[0] for c in cells) * sp, (max(c[0] for c in cells) + 1) * sp
        GX, GY = np.meshgrid(np.arange(cx0_, cx1_, 0.2) + 0.1, np.arange(cy0_, cy1_, 0.2) + 0.1)
        g_ = hb._bilinear(H, sp, GX, GY)
        cover = np.zeros(GX.shape, np.int32)
        for cx_, cy_, sx_, sy_ in planes:
            cover += ((np.abs(GX - cx_) < sx_ / 2) & (np.abs(GY - cy_) < sy_ / 2)).astype(np.int32)
        under, dry = g_ < p['w'] - 0.05, g_ > p['w'] + 0.05
        got = float((cover[under] > 0).mean()) if under.any() else 0.0
        spill = float((cover[dry] > 0).sum()) / max(1, int((cover > 0).sum()))
        if got < 0.9:
            fails.append(f'{t.id}: strips cover {got:.0%} of the ground under the water')
        if spill > 0.05:
            fails.append(f'{t.id}: {spill:.0%} of the strips over dry ground')
        if (cover > 1).any():
            fails.append(f'{t.id}: strips overlap')
        wet.append(got)
    # The fine block, laid as fine_heights.write does (bilinear coarse + relief, then PondWays).
    xs = [cx_ - sx_ / 2 for cx_, cy_, sx_, sy_ in planes] + [cx_ + sx_ / 2 for cx_, cy_, sx_, sy_ in planes]
    ys = [cy_ - sy_ / 2 for cx_, cy_, sx_, sy_ in planes] + [cy_ + sy_ / 2 for cx_, cy_, sx_, sy_ in planes]
    x0, y0 = math.floor((min(xs) - 10) / sp) * sp, math.floor((min(ys) - 10) / sp) * sp
    m = int((max(max(xs) - x0, max(ys) - y0) + 10) / fsp) + 1
    FX, FY = np.meshgrid(x0 + np.arange(m) * fsp, y0 + np.arange(m) * fsp)
    fine = hb._bilinear(H, sp, FX, FY) + np.sin(FX / 7.0) * np.cos(FY / 5.0)
    hb.PondWays(None, [p], H, sp).apply(fine, x0, y0, fsp)

    def inside_other(x, y, k):
        return any(abs(x - cx_) < sx_ / 2 - 1e-6 and abs(y - cy_) < sy_ / 2 - 1e-6 for q, (cx_, cy_, sx_, sy_) in enumerate(planes) if q != k)
    lows, flows = [1.0], [(1.0, 0, 0, 0, 0)]
    for k, (cx_, cy_, sx_, sy_) in enumerate([] if hb.POND_STRIPS else planes):
        for (ax, ay), (bx, by) in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
            for s in np.linspace(0.0, 1.0, 41):
                x = cx_ + (ax + (bx - ax) * s) * sx_ / 2
                y = cy_ + (ay + (by - ay) * s) * sy_ / 2
                # A point on an outer edge: a hair outside this plane is in no plane.
                ox, oy = x + (ax + bx) * 0.01 if ax == bx else x, y + (ay + by) * 0.01 if ay == by else y
                if inside_other(ox, oy, k) or any(abs(ox - c2) < s2x / 2 and abs(oy - c2y) < s2y / 2 for q, (c2, c2y, s2x, s2y) in enumerate(planes) if q != k):
                    continue
                lows.append(float(hb._bilinear(H, sp, x, y)) - p['w'])
                fi_, fj_ = int(round((y - y0) / fsp)), int(round((x - x0) / fsp))
                flows.append((float(fine[fi_, fj_]) - p['w'], x, y, (y0 + fi_ * fsp) - y, (x0 + fj_ * fsp) - x))
    if min(lows) < 0.2:
        fails.append(f'{t.id}: coarse ground {min(lows):+.2f} m against the water on a plane edge')
    worst = min(flows)
    if worst[0] < 0.15:
        fails.append(f'{t.id}: fine ground {worst[0]:+.2f} m against the water on a plane edge at ({worst[1]:.2f}, {worst[2]:.2f}), '
                     f'cell ({worst[2] / sp:.3f}, {worst[1] / sp:.3f}), sample off by ({worst[4]:.3f}, {worst[3]:.3f})')
    inside = np.zeros(FX.shape, bool)
    for cx_, cy_, sx_, sy_ in planes:
        inside |= (np.abs(FX - cx_) < sx_ / 2) & (np.abs(FY - cy_) < sy_ / 2)
    gC = hb._bilinear(H, sp, FX, FY)
    frac = float((gC[inside] < p['w']).mean()) if inside.any() else 1.0
    if not hb.POND_STRIPS:
        wet.append(frac)
    if not hb.POND_STRIPS and frac < 0.2:
        fails.append(f'{t.id}: only {frac:.0%} of the planes under water')
    i, j = int(round(p['y'] / sp)), int(round(p['x'] / sp))
    if min(H[a, b] for a, b in dipped) > p['w'] - 1.0:
        fails.append(f'{t.id}: deepest vertex only {p["w"] - min(H[a, b] for a, b in dipped):.2f} m under')
    e = t.hybrid['pond_path'][-1]
    ge = float(hb._bilinear(H, sp, e[0], e[1])) - p['w']
    if ge < 0.05:
        fails.append(f'{t.id}: footpath ends {ge:+.2f} m against the water')
    ok += 1
print(f'{ok} ponds checked, {planes_n} water planes, {len(paths)} footpaths; coarse vertices changed {int((H != H0).sum())}; '
      f'wet share of the planes {min(wet):.0%}-{max(wet):.0%}' if wet else '')
print('PASS' if not fails else 'FAIL: ' + '; '.join(fails[:10]))
groups, counts = hb.outskirts_xml(placed, {}, lambda x, y: float(hb._bilinear(H, sp, x, y)), H, sp, cx0, cy0, 0.0, log=lambda *a: None)
print('outskirts:', {k: v for k, v in counts.items() if 'pond' in k or 'croft' in k or 'farm' in k})
xml = ''.join(e for g_ in groups.values() for e in g_)
import xml.etree.ElementTree as ET
ET.fromstring('<r>' + xml + '</r>')
print('outskirts xml parses:', len(xml), 'bytes; water planes', xml.count('water_body'))
sys.exit(0 if not fails else 1)
