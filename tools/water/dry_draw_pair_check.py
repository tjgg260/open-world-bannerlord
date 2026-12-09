"""One Water Field V1 (water_dry_draw): the computed check of its on/off pair (S5, 2026-11-30; written before the runs, the Relay:
"DRY cells draw no sea at V6_3 and Mareiven, and the controls are unchanged" -- judged from data, not by eye).

The pair: two arms back to back on one world, the same tree, no cache clear between them.
  off  water_dry_draw=0, water_dry_probe_only=1: native's sea; the probe logs the pack's sea pixel shaders.
  on   water_dry_draw=1, water_dry_pack_ps = the off arm's sea pixel shaders.
Each spot is shot twice in each arm (tags a, b, seconds apart): a-b inside one arm is the noise (waves, flora sway).

PASS needs all of:
 M1 off: the probe armed and logged pixel creates; the field published; nothing of ours compiled.
 M2 on: "water dry draw: on"; our water compiled (main_ps) at least once; no failed compile of ours; a mask bound.
    If the on arm's create hook armed with a list but had 0 hits and nothing of ours compiled, the list was stale: verdict
    RERUN (a fix rerun, never a pass).
 P1 every DRY spot (a nadir 300 m over the sea, the field's DRY cells in view): on its DRY-core pixels (DRY and 24 m from
    any other class, at the sea level's plane) WHOSE DRAWN (FINE) GROUND IS UNDER THE SEA -- at least MIN_WET of them (v2, Relay
    12-01: the first pair's V6_3 / V1_1 cores were 91 / 99 % ground above the sea, where no sea draws in either arm) --
    median |on-off| >= max(12, 4 x the arms' a-b noise there): the sea is gone there; on its other core pixels median
    |on-off| <= 1.5 x noise + 3: the rest is unchanged.
 --plan <module> <scene> <pairs.tsv>: the same premise offline before any run (every dry spot >= MIN_WET such pixels, every
    nadir control 0 DRY), so a wrong premise fails before the queue.
 P2 every control (Sargot's coast, the V7 port, a river mouth from above and at eye level) and Mareiven (no DRY in the
    window's field: nothing may change there): the field has 0 DRY cells in view (else the spot is mis-chosen: FAIL), and
    over the frame median |on-off| <= 1.5 x noise + 3 and p95 |on-off| <= 1.5 x noise p95 + 6.
 P3 the pixel-to-ground frame: of the 8 flips / turns of the image, the one that best separates DRY from the rest over the
    DRY spots is the expected one (north up, east right); else the mapping is unproven: FAIL.
Look shots (eye height in the hollows) are reported, not judged.
GPU: both arms' power limit and mean clock are printed (gpu_*.csv); arms more than 3 % apart are named.

python -I tools/water/dry_draw_pair_check.py <pair dir (off\\, on\\)> <module dir> <scene>
"""
import csv
import glob
import math
import os
import re
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
import water_field as wf  # noqa: E402

ERODE = 24.0
MIN_WET = 20000       # P1 v2: the least DRY-core pixels with the drawn ground under the sea a dry spot is judged on
FAILS, NOTES = [], []


def check(name, ok, detail=''):
    print(('PASS ' if ok else 'FAIL ') + name + (f' -- {detail}' if detail else ''))
    if not ok:
        FAILS.append(name)


def log_text(arm_dir):
    p = os.path.join(arm_dir, 'cwe_log.txt')
    return open(p, encoding='utf-8', errors='replace').read() if os.path.exists(p) else ''


def shots(arm_dir):
    """{(spot, tag): (png, camera dict)} from pair_hero@w_<spot>_12_<tag>_world.png and its .txt."""
    out = {}
    for png in glob.glob(os.path.join(arm_dir, 'pair_hero@w_*_world.png')):
        m = re.match(r'pair_hero@w_(.+)_12_([ab])_world\.png$', os.path.basename(png))
        if not m:
            continue
        txt = png[:-4] + '.txt'
        cam = None
        if os.path.exists(txt):
            t = open(txt, encoding='utf-8', errors='replace').read()
            c = re.search(r'camera \((-?[\d.]+),(-?[\d.]+),(-?[\d.]+)\) yaw (-?[\d.]+) pitch (-?[\d.]+) fov ([\d.]+)', t)
            if c:
                cam = dict(zip(('x', 'y', 'z', 'yaw', 'pitch', 'fov'), map(float, c.groups())))
        out[(m.group(1), m.group(2))] = (png, cam)
    return out


def luma(png):
    a = np.asarray(Image.open(png).convert('RGB'), dtype=np.float32)
    return 0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]


def ground_xy(cam, shape, sea, flip):
    """World x, y where each pixel's ray meets the sea level's plane (a nadir camera, yaw = image up's compass bearing).
    flip: one of the 8 flips / turns (0 = the expected frame)."""
    h, w = shape
    d = cam['z'] - sea
    ty = math.tan(math.radians(cam['fov'] / 2))
    tx = ty * w / h
    v, u = np.mgrid[0:h, 0:w].astype(np.float64)
    nx = (u + 0.5) / w * 2 - 1          # right +
    ny = 1 - (v + 0.5) / h * 2          # up +
    if flip & 1:
        nx = -nx
    if flip & 2:
        ny = -ny
    if flip & 4:
        nx, ny = ny, nx                 # a transpose (only to score the alternative frames)
    r, f = nx * tx * d, ny * ty * d     # metres right / forward (image up) at the plane
    b = math.radians(cam['yaw'])        # compass, clockwise from +y
    ux, uy = math.sin(b), math.cos(b)   # image up
    rx, ry = uy, -ux                    # image right
    return cam['x'] + r * rx + f * ux, cam['y'] + r * ry + f * uy


def drawn_ground(mod, scene, X, Y):
    """The drawn (fine) ground's height at each pixel's ground point (P1 v2): the sea only draws where this is under it."""
    sys.path.insert(0, os.path.join(HERE, '..', 'world', 'inspector'))
    import grounds
    G = grounds.fine(mod, scene, box=(float(X.min()) - 5, float(Y.min()) - 5, float(X.max()) + 5, float(Y.max()) + 5))
    return G.at(X, Y)


def wet_dry_core(rd, mod, scene, X, Y):
    """(DRY core, its pixels with the drawn ground under the sea, the non-DRY core) of a nadir frame's ground points."""
    c = classes(rd, X, Y)
    dcore = eroded(c == wf.DRY, X, Y, ERODE)
    return dcore, dcore & (drawn_ground(mod, scene, X, Y) < rd.sea), eroded(c != wf.DRY, X, Y, ERODE)


def plan(mod, scene, spots_tsv, w=2560, h=1600):
    """The offline premise gate (Relay 12-01), before any run: every dry_ spot holds at least MIN_WET DRY-core pixels whose drawn
    ground is under the sea (else its P1 cannot show the draw), every nadir control and Mareiven 0 DRY pixels. spots_tsv: the pair's
    pairs.tsv rows (id, spot, x, y, z, yaw, pitch, fov). -> exit 0 / 1."""
    rd = wf.Reader(open(os.path.join(mod, f'water_field_{scene}.bin'), 'rb').read())
    for line in open(spots_tsv, encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) < 8 or not (f[1].startswith('dry_') or f[1].startswith('ctl_') or f[1] == 'mareiven'):
            continue
        try:
            cam = dict(x=float(f[2]), y=float(f[3]), z=float(f[4]), yaw=float(f[5]), pitch=float(f[6]), fov=float(f[7]))
        except ValueError:
            continue                                    # (a ground-relative eye: not a nadir frame)
        if cam['pitch'] > -80:
            continue
        X, Y = ground_xy(cam, (h // 4, w // 4), rd.sea, 0)   # (a quarter of the shot's pixels each way; counts x 16)
        if f[1].startswith('dry_'):
            dcore, wet, _ = wet_dry_core(rd, mod, scene, X, Y)
            n = int(wet.sum()) * 16
            check(f'PLAN {f[1]}: DRY core with the drawn ground under the sea >= {MIN_WET:,} px', n >= MIN_WET,
                  f'{n:,} px ({int(dcore.sum()) * 16:,} px DRY core)')
        else:
            n = int((classes(rd, X, Y, 4) == wf.DRY).sum()) * 16
            check(f'PLAN {f[1]}: no DRY cell in view', n == 0, f'{n:,} px')
    print('PLAN PASS' if not FAILS else f'PLAN {len(FAILS)} FAILED')
    return 1 if FAILS else 0


def classes(rd, X, Y, step=4):
    """The field's class at each pixel (sampled every `step` pixels, then repeated)."""
    h, w = X.shape
    c = np.zeros((h, w), dtype=np.int16)
    for i in range(0, h, step):
        for j in range(0, w, step):
            c[i:i + step, j:j + step] = rd.at_scene(float(X[i, j]), float(Y[i, j]))[0]
    return c


def eroded(mask, X, Y, metres):
    """mask pixels whose ground point lies at least `metres` from any pixel outside it (by the pixel size at the plane)."""
    px = abs(float(X[0, 1] - X[0, 0])) + abs(float(Y[0, 1] - Y[0, 0])) or 1.0
    k = max(1, int(round(metres / px)))
    from numpy.lib.stride_tricks import sliding_window_view as sw
    pad = np.pad(mask, k, constant_values=False)
    return sw(pad, (2 * k + 1, 2 * k + 1))[:, :, ::k, ::k].all(axis=(2, 3))


def gpu(arm_dir):
    rows = []
    for p in glob.glob(os.path.join(arm_dir, 'gpu_*.csv')):
        with open(p, encoding='utf-8', errors='replace') as f:
            for r in csv.reader(f):
                rows.append(r)
    if not rows:
        return None
    head = [h.strip().lower() for h in rows[0]]
    def col(name):
        i = next((k for k, h in enumerate(head) if name in h), None)
        vals = []
        for r in rows[1:]:
            try:
                vals.append(float(re.sub(r'[^\d.]', '', r[i])))
            except (ValueError, IndexError, TypeError):
                pass
        return np.mean(vals) if vals else float('nan')
    return col('limit'), col('clock')


def main():
    pair, mod, scene = sys.argv[1], sys.argv[2], sys.argv[3]
    off, on = os.path.join(pair, 'off'), os.path.join(pair, 'on')
    rd = wf.Reader(open(os.path.join(mod, f'water_field_{scene}.bin'), 'rb').read())
    sea = rd.sea
    print(f'field {scene}: sea {sea:.2f}')
    lo, ln = log_text(off), log_text(on)
    # M1 / M2
    check('M1 off: the probe armed (probe only)', 'water dry draw: probe only' in lo and 'water create hook: ARMED' in lo)
    probes = re.findall(r"water create hook: probe -- CreatePixelShader (\d+) B DXBC ([0-9a-f]{32}) sig '([^']*)'", lo)
    check('M1 off: pixel creates logged', len(probes) > 0, f'{len(probes)} lines')
    check('M1 off: the field published', re.search(r'published \(\d+ KB, \d+ full tiles\)', lo) is not None)
    check('M1 off: nothing of ours compiled', 'our water compiled' not in lo)
    sea_ps = sorted({(int(n), s) for n, s, g in probes if all(k in g for k in ('COLOR1', 'COLOR2', 'SV_ClipDistance', 'SV_IsFrontFace'))})
    print(f'  the sea\'s pixel shaders in the off arm (COLOR1/2, clip distance, front face): {sea_ps}')
    on_ok = 'water dry draw: on' in ln
    compiled = len(re.findall(r'our water compiled \(main_ps\)', ln))
    hits = len(re.findall(r'water create hook: HIT', ln))
    armed_list = re.search(r'water dry draw: on.*pack targets \'([^\']+)\'', ln)
    check('M2 on: the dry draw on', on_ok)
    stale = bool(armed_list) and hits == 0 and compiled == 0
    if stale:
        print('RERUN the on arm armed a pack list, had 0 hits and compiled nothing of ours: the list is stale (a fix rerun, not a pass)')
    check('M2 on: our water compiled (main_ps)', compiled > 0, f'{compiled} compiles, {hits} create hits')
    check('M2 on: no failed compile of ours', not re.search(r'water shader hook: .*(OUR compile failed|compile failed)', ln))
    bound = len(re.findall(r'water dry draw: mask \d+ bound round .*slot 4 holds it: True', ln))
    check('M2 on: a mask bound to the sea', bound > 0, f'{bound}')
    # pixels
    so, sn = shots(off), shots(on)
    spots = sorted({k[0] for k in so} | {k[0] for k in sn})
    dry_spots = [s for s in spots if s.startswith('dry_')]
    flat = [s for s in spots if s.startswith('ctl_') or s == 'mareiven']
    look = [s for s in spots if s.startswith('look_')]
    data = {}
    for s in spots:
        need = [(s, 'a'), (s, 'b')]
        if not all(k in so for k in need) or not all(k in sn for k in need):
            check(f'{s}: four shots (a, b in both arms)', False, 'missing')
            continue
        Lo = [luma(so[k][0]) for k in need]
        Ln = [luma(sn[k][0]) for k in need]
        noise = np.maximum(np.abs(Lo[0] - Lo[1]), np.abs(Ln[0] - Ln[1]))
        delta = np.abs(Ln[0] - Lo[0])
        data[s] = (so[need[0]][1], noise, delta)
    # P3: the frame, by the DRY spots
    score = {}
    for flip in range(8):
        tot = 0.0
        for s in dry_spots:
            if s not in data or data[s][0] is None:
                continue
            cam, noise, delta = data[s]
            X, Y = ground_xy(cam, delta.shape, sea, flip)
            c = classes(rd, X, Y, 16)
            d = c == wf.DRY
            if d.any() and (~d).any():
                tot += float(np.median(delta[d]) - np.median(delta[~d]))
        score[flip] = tot
    best = max(score, key=score.get)
    print(f'  frame scores (0 = north up, east right): {", ".join(f"{k}: {v:.1f}" for k, v in sorted(score.items()))}')
    check('P3 the pixel-to-ground frame is the expected one', best == 0, f'best {best}')
    # P1
    for s in dry_spots:
        if s not in data:
            continue
        cam, noise, delta = data[s]
        if cam is None:
            check(f'P1 {s}: camera line', False)
            continue
        X, Y = ground_xy(cam, delta.shape, sea, 0)
        # P1 v2 (Relay 12-01, after the first pair): only the DRY-core pixels whose drawn ground is under the sea -- the off arm
        # draws no sea over ground above it, so the rest of a DRY core cannot change (V6_3: 91 % of it, V1_1: 99 %).
        dcore, wet, ocore = wet_dry_core(rd, mod, scene, X, Y)
        need = MIN_WET * delta.size / (2560 * 1600)      # (MIN_WET is for the pair's 2560 x 1600 shots)
        if wet.sum() < need:
            check(f'P1 {s}: DRY core with the drawn ground under the sea in view', False, f'{int(wet.sum()):,} px < {need:,.0f}')
            continue
        nd, dd = float(np.median(noise[wet])), float(np.median(delta[wet]))
        no_, do = float(np.median(noise[ocore])), float(np.median(delta[ocore])) if ocore.any() else 0.0
        check(f'P1 {s}: the sea gone over DRY under the sea (median |on-off| {dd:.1f} >= max(12, 4 x noise {nd:.1f}))', dd >= max(12.0, 4 * nd),
              f'{int(wet.sum()):,} px judged, {dcore.mean():.0%} of the frame DRY core')
        if ocore.any():
            check(f'P1 {s}: the rest unchanged (median {do:.1f} <= 1.5 x noise {no_:.1f} + 3)', do <= 1.5 * no_ + 3)
    # P2
    for s in flat:
        if s not in data:
            continue
        cam, noise, delta = data[s]
        if cam is None:
            check(f'P2 {s}: camera line', False)
            continue
        if cam['pitch'] < -80:
            X, Y = ground_xy(cam, delta.shape, sea, 0)
            ndry = int((classes(rd, X, Y, 16) == wf.DRY).sum())
            check(f'P2 {s}: no DRY cell in view', ndry == 0, f'{ndry} px')
        nm, dm = float(np.median(noise)), float(np.median(delta))
        n95, d95 = float(np.percentile(noise, 95)), float(np.percentile(delta, 95))
        check(f'P2 {s}: unchanged (median {dm:.1f} <= {1.5 * nm + 3:.1f}; p95 {d95:.1f} <= {1.5 * n95 + 6:.1f})',
              dm <= 1.5 * nm + 3 and d95 <= 1.5 * n95 + 6)
    for s in look:
        if s in data:
            _, noise, delta = data[s]
            print(f'  look {s}: median |on-off| {np.median(delta):.1f}, noise {np.median(noise):.1f} (not judged)')
    for arm, d in (('off', off), ('on', on)):
        g = gpu(d)
        print(f'  GPU {arm}: ' + ('no sampler file' if g is None else f'power limit {g[0]:.1f} W, mean clock {g[1]:.0f} MHz'))
    go, gn = gpu(off), gpu(on)
    if go and gn and all(np.isfinite(go + gn)):
        apart = max(abs(go[0] - gn[0]) / max(go[0], 1), abs(go[1] - gn[1]) / max(go[1], 1))
        print(f'  arms {apart:.1%} apart in power limit / clock' + (' -- over 3 %: named (a look pair, not a frame pair)' if apart > 0.03 else ''))
    if stale:
        print('VERDICT RERUN (stale pack list)')
        return 2
    print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
    return 1 if FAILS else 0


if __name__ == '__main__':
    if len(sys.argv) > 1 and sys.argv[1] == '--plan':
        sys.exit(plan(sys.argv[2], sys.argv[3], sys.argv[4]))
    sys.exit(main())
