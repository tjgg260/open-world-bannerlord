"""D072 offline proof: FloraStream's grass square, re-centred as in Tick() (origin/main 63bc4bf2), ridden along test paths.

The engine builds a streamed grass record's cells within half the kind's view of the flora rect (the cell box test,
flora_cell_overlap), so the ground covered round the camera reaches at least  radius + view/2 - Chebyshev(camera - centre).
Grass kinds fade natively to their view (fading_out; flora_edge_fade caps them at radius - 20 = 130 m). Where the covered
ground ends inside the view, the square's edge is seen, and the grass beyond it appears or vanishes at the next re-centre.

Off = shipping (radius 150, step 100, look-ahead 60 s, view 130). On = flora_edge_guard: step and lead G = radius - view/2 - pad,
and a re-centre also when the camera itself is more than G (Chebyshev) from the centre.
The rebuild is not instant: records come a few a frame; LATENCY_S models a re-centre's new grass arriving that late.
Writes grass_square_sim.txt and grass_square_sim.png (top-down, the worst frame of each mode).   python -I grass_square_sim.py
"""
import math
import os

import numpy as np
from PIL import Image, ImageDraw

OUT = os.path.dirname(os.path.abspath(__file__))
RADIUS, STEP, VIEW, PAD = 150.0, 100.0, 130.0, 10.0
LOOKAHEAD_S = 60.0
DT = 1 / 30
LATENCY_S = 0.5            # a rebuild's records over ~3-7 frames, more when the governor defers: 0.5 s, generous


def paths():
    """(name, list of (x, y) per frame): speeds in m/s, turns, a stop, a look-back is a camera not a path (the square is round
    the anchor, not the view, so every direction counts)."""
    out = {}

    def straight(v, secs, heading=0.0, x=0.0, y=0.0):
        pts = []
        for i in range(int(secs / DT)):
            pts.append((x, y))
            x += v * DT * math.cos(heading); y += v * DT * math.sin(heading)
        return pts
    out['walk 1.5 m/s'] = straight(1.5, 300)
    out['trot 6 m/s'] = straight(6, 120)
    out['gallop 15 m/s'] = straight(15, 60)
    out['diagonal gallop 15 m/s'] = straight(15, 60, math.pi / 4)
    # a road: 300 m legs at 8 m/s, turning 90, 45, 135 degrees
    pts, x, y, h = [], 0.0, 0.0, 0.0
    for turn in (0, 90, -45, 135, -90, 60, -120, 90):
        h += math.radians(turn)
        leg = straight(8, 300 / 8, h, x, y)
        pts += leg
        x, y = leg[-1][0] + 8 * DT * math.cos(h), leg[-1][1] + 8 * DT * math.sin(h)
    out['road with turns 8 m/s'] = pts
    # ride, stop 20 s, ride on, then a U-turn
    a = straight(10, 30)
    b = [a[-1]] * int(20 / DT)
    c = straight(10, 30, 0.0, *a[-1])
    d = straight(10, 30, math.pi, *c[-1])
    out['stop, go, U-turn 10 m/s'] = a + b + c + d
    # a wandering walk (gentle curve) at 4 m/s
    pts, x, y, h = [], 0.0, 0.0, 0.0
    for i in range(int(240 / DT)):
        pts.append((x, y)); h += 0.004 * math.sin(i * DT / 7.0); x += 4 * DT * math.cos(h); y += 4 * DT * math.sin(h)
    out['wandering walk 4 m/s'] = pts
    return out


def ride(pts, guard):
    g = RADIUS - VIEW / 2 - PAD
    step = min(STEP, g) if guard else STEP
    margin = VIEW / 2
    vel, last = np.zeros(2), None
    centre, placed = None, False
    pending = []             # (time the new rect is in, centre)
    shown = None             # the centre whose grass is drawn now
    rebuilds, worst, worst_at, short_frames = 0, 1e9, None, 0
    for i, p in enumerate(pts):
        at = np.array(p, float)
        t = i * DT
        if last is not None:
            v = (at - last) / DT
            if np.linalg.norm(v) < 60: vel = vel * 0.9 + v * 0.1
        last = at
        speed = np.linalg.norm(vel)
        want, step_now = at.copy(), step
        if speed > 1:
            want = at + vel / speed * min(step, speed * LOOKAHEAD_S)
        elif placed and np.linalg.norm(at - centre) > step * 0.5:
            step_now = step * 0.5
        trig = (not placed) or np.linalg.norm(want - centre) > step_now
        if guard and placed and not trig:
            trig = np.max(np.abs(at - centre)) > g
        if trig and not pending:
            centre, placed = want.copy(), True
            pending.append((t + (0 if shown is None else LATENCY_S), centre.copy()))
            rebuilds += 1
        while pending and pending[0][0] <= t:
            shown = pending.pop(0)[1]
        if shown is None: continue
        cover = RADIUS + margin - np.max(np.abs(at - shown))
        if cover < VIEW: short_frames += 1
        if cover < worst: worst, worst_at = cover, (at.copy(), shown.copy())
    dist = sum(math.dist(pts[k], pts[k + 1]) for k in range(len(pts) - 1))
    return dict(rebuilds=rebuilds, per_km=rebuilds / max(dist / 1000, 1e-9), worst=worst, short=short_frames / len(pts), at=worst_at, step=step)


def draw(cases, fn):
    S, sc = 520, 1.0
    im = Image.new('RGB', (S * len(cases), S), (250, 250, 248))
    d = ImageDraw.Draw(im)
    for k, (title, r) in enumerate(cases):
        ox = k * S
        cam, cen = r['at']
        def px(q):
            return (ox + S / 2 + (q[0] - cam[0]) * sc, S / 2 - (q[1] - cam[1]) * sc)
        m = VIEW / 2
        x0, y0 = px((cen[0] - RADIUS - m, cen[1] + RADIUS + m)); x1, y1 = px((cen[0] + RADIUS + m, cen[1] - RADIUS - m))
        d.rectangle([x0, y0, x1, y1], fill=(196, 226, 170), outline=(60, 120, 40), width=2)        # ground with grass built
        x0, y0 = px((cen[0] - RADIUS, cen[1] + RADIUS)); x1, y1 = px((cen[0] + RADIUS, cen[1] - RADIUS))
        d.rectangle([x0, y0, x1, y1], outline=(120, 160, 90), width=1)                              # the flora rect
        c = px(cam)
        d.ellipse([c[0] - VIEW * sc, c[1] - VIEW * sc, c[0] + VIEW * sc, c[1] + VIEW * sc], outline=(200, 40, 40), width=2)   # grass fade end
        d.ellipse([c[0] - 4, c[1] - 4, c[0] + 4, c[1] + 4], fill=(0, 0, 0))
        d.text((ox + 8, 8), title, fill=(0, 0, 0))
        d.text((ox + 8, 24), f"built ground ends {r['worst']:.0f} m from the camera; grass seen to {VIEW:.0f} m (red)", fill=(0, 0, 0))
        d.text((ox + 8, 40), 'inside the red circle = the square edge is seen' if r['worst'] < VIEW else 'edge outside the fade: not seen', fill=(160, 0, 0) if r['worst'] < VIEW else (0, 110, 0))
    im.save(fn)


lines = [f'radius {RADIUS:.0f}, step {STEP:.0f}, view {VIEW:.0f}, pad {PAD:.0f}, rebuild latency {LATENCY_S} s; guard step {RADIUS - VIEW / 2 - PAD:.0f} m', '']
lines.append(f"{'path':28} {'mode':5} {'nearest edge m':>15} {'frames edge<view':>17} {'rebuilds/km':>12}")
worst = {}
for name, pts in paths().items():
    for guard in (False, True):
        r = ride(pts, guard)
        mode = 'on' if guard else 'off'
        lines.append(f"{name:28} {mode:5} {r['worst']:15.1f} {100 * r['short']:16.1f}% {r['per_km']:12.1f}")
        if mode not in worst or r['worst'] < worst[mode][1]['worst']:
            worst[mode] = (name, r)
ok = worst['on'][1]['worst'] >= VIEW
lines += ['', f"worst off: {worst['off'][1]['worst']:.1f} m ({worst['off'][0]}); worst on: {worst['on'][1]['worst']:.1f} m ({worst['on'][0]})",
          'PASS: with the guard the built ground always reaches past the grass fade' if ok else 'FAIL: the edge is still inside the fade with the guard']
open(os.path.join(OUT, 'grass_square_sim.txt'), 'w').write('\n'.join(lines) + '\n')
print('\n'.join(lines))
draw([(f"OFF (shipping): {worst['off'][0]}", worst['off'][1]), (f"ON flora_edge_guard: {worst['on'][0]}", worst['on'][1])], os.path.join(OUT, 'grass_square_sim.png'))
