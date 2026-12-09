"""Pre-handover checks of a built native world scene (no game needed).

  terrain   per settlement: how much near-vertical ground (> 60 degrees) lies in the ring where its own ground meets
            the world's (from just inside its edge to where the world has finished bending) -- bare banks and seams
            show up here. Worst settlements are listed and drawn (bright = steep, circle = walled interior).
  stand-ins every distant stand-in piece must sit on the ground under it.

Usage: python -I world_check.py <scene> [--top 8]
Writes <module>/check_<scene>.txt and check_<scene>.png; exit code 1 if anything fails.
"""
import argparse
import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import terrain_bin as tb  # noqa: E402

MODULE = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaWorldEngine'
STEEP = np.tan(np.radians(60))


def heights(scene):
    d = os.path.join(MODULE, 'SceneObj', scene)
    with open(os.path.join(d, 'scene.xscene'), encoding='utf-8') as fh:
        buf = ''
        while not re.search(r'<terrain [^>]*>', buf):
            chunk = fh.read(1 << 20)
            if not chunk:
                raise ValueError('no <terrain> in scene.xscene')
            buf += chunk
    t = re.search(r'<terrain [^>]*>', buf).group(0)
    g = lambda k: float(re.search(k + r'="([-\d.]+)"', t).group(1))
    nx, ns, hmin, hmax = int(g('node_dimension_x')), g('node_size'), g('min_height'), g('max_height')
    tr = tb.read(os.path.join(d, 'terrain.bin'), nx * nx)
    nodes = [np.array(tb.node_pngs(b), dtype=np.float32) / 65535 * (hmax - hmin) + hmin for b in tr['chunks']['HGHT']['nodes']]
    v = nodes[0].shape[0]
    s = v - 1
    H = np.zeros((nx * s + 1, nx * s + 1), np.float32)
    for y in range(nx):
        for x in range(nx):
            H[y * s:y * s + v, x * s:x * s + v] = nodes[y * nx + x]   # row-major, as build_native_scene writes
    return H, ns / s


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('scene')
    ap.add_argument('--top', type=int, default=8)
    ap.add_argument('--ring', type=float, default=700.0, help='metres beyond the walled interior to inspect')
    ap.add_argument('--fail-cells', type=int, default=40, help='steep cells in a settlement ring that count as a fail')
    a = ap.parse_args()
    H, sp = heights(a.scene)
    gy, gx = np.gradient(H, sp)
    steep = np.hypot(gx, gy) > STEEP
    sett = [l.rstrip('\n').split('\t') for l in open(os.path.join(MODULE, f'native_settlements_{a.scene}.tsv'), encoding='utf-8')]
    rows, report = [], []
    n = H.shape[0]
    # Native ground of every settlement is exactly its own scene (fjord cliffs included), so it never counts as a seam.
    native = np.zeros(H.shape, bool)
    for f in sett:
        x, y = float(f[2]), float(f[3])
        r = float(f[7]) if len(f) > 7 else float(f[6])   # column 8: how far its own scene's ground reaches
        i0, i1 = max(0, int((y - r) / sp)), min(n, int((y + r) / sp) + 1)
        j0, j1 = max(0, int((x - r) / sp)), min(n, int((x + r) / sp) + 1)
        if i0 < i1 and j0 < j1:
            yy, xx = np.mgrid[i0:i1, j0:j1]
            native[i0:i1, j0:j1] |= np.hypot(xx * sp - x, yy * sp - y) <= r
    steep &= ~native
    for f in sett:
        sid, kind, x, y, r = f[0], f[1], float(f[2]), float(f[3]), float(f[6])
        R = r + a.ring
        i0, i1 = max(0, int((y - R) / sp)), min(n, int((y + R) / sp) + 1)
        j0, j1 = max(0, int((x - R) / sp)), min(n, int((x + R) / sp) + 1)
        if i0 >= i1 or j0 >= j1:
            continue
        yy, xx = np.mgrid[i0:i1, j0:j1]
        dist = np.hypot(xx * sp - x, yy * sp - y)
        ring = (dist > r + 20) & (dist < R)
        cnt = int((steep[i0:i1, j0:j1] & ring).sum())
        rows.append((cnt, sid, kind, x, y, r))
    rows.sort(reverse=True)
    fails = [r_ for r_ in rows if r_[0] > a.fail_cells]
    report.append(f'terrain: {len(rows)} settlements checked; {len(fails)} with more than {a.fail_cells} near-vertical '
                  f'cells (> 60 deg, {sp:.1f} m cells) in the {a.ring:.0f} m ring outside their walled interior')
    for cnt, sid, kind, x, y, r in rows[:a.top]:
        report.append(f'  {sid:24s} {kind:8s} steep cells {cnt:5d}  at ({x:.0f},{y:.0f})')
    # Picture of the worst ones.
    tiles = []
    for cnt, sid, kind, x, y, r in rows[:a.top]:
        R = r + a.ring
        i0, j0 = max(0, int((y - R) / sp)), max(0, int((x - R) / sp))
        sub = np.hypot(gx, gy)[i0:i0 + int(2 * R / sp), j0:j0 + int(2 * R / sp)]
        im = Image.fromarray(np.clip(sub / STEEP * 200, 0, 255).astype(np.uint8)[::-1]).convert('RGB').resize((300, 300))
        dr = ImageDraw.Draw(im)
        c = 150 * r / R
        dr.ellipse([150 - c, 150 - c, 150 + c, 150 + c], outline=(255, 0, 0))
        dr.text((4, 4), f'{sid} {cnt}', fill=(255, 255, 0))
        tiles.append(im)
    if tiles:
        cols = 4
        sheet = Image.new('RGB', (300 * cols, 300 * ((len(tiles) + cols - 1) // cols)))
        for k, im in enumerate(tiles):
            sheet.paste(im, ((k % cols) * 300, (k // cols) * 300))
        sheet.save(os.path.join(MODULE, f'check_{a.scene}.png'))
    # Stand-ins: each piece's height above the ground.
    xsp = os.path.join(MODULE, 'SceneObj', a.scene, 'scene.xscene')
    text = open(xsp, encoding='utf-8').read()
    off = []
    for m in re.finditer(r'<game_entity name="cwe_far_[^"]+"[^>]*>.*?<transform position="([^"]+)" rotation_euler="([^"]+)" scale="([^"]+)"/><children>(.*?)</children></game_entity>', text, re.S):
        px, py, pz = [float(v) for v in m.group(1).split(',')]
        rz = float(m.group(2).split(',')[2])
        s = float(m.group(3).split(',')[0])
        for c in re.finditer(r'<game_entity [^>]*>\s*(?:<[^>]*>\s*)*?<transform position="([^"]+)"', m.group(4)):
            lx, ly, lz = [float(v) for v in c.group(1).split(',')]
            wx = px + s * (np.cos(rz) * lx - np.sin(rz) * ly)
            wy = py + s * (np.sin(rz) * lx + np.cos(rz) * ly)
            i, j = int(np.clip(wy / sp, 0, n - 1)), int(np.clip(wx / sp, 0, n - 1))
            off.append(pz + s * lz - float(H[i, j]))
            break   # first transform of each top-level piece
    off = np.array(off) if off else np.zeros(1)
    bad_far = int((np.abs(off) > 3.0).sum())
    report.append(f'stand-ins: {len(off)} pieces checked, {bad_far} more than 3 m off the ground (worst {np.abs(off).max():.1f} m)')
    ok = not fails and bad_far == 0
    report.append('RESULT: ' + ('PASS' if ok else 'FAIL'))
    out = '\n'.join(report)
    print(out)
    open(os.path.join(MODULE, f'check_{a.scene}.txt'), 'w', encoding='utf-8').write(out + '\n')
    sys.exit(0 if ok else 1)


if __name__ == '__main__':
    main()
