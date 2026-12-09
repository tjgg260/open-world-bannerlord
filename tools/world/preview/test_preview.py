"""Offline tests of the 3D preview (tools/world/preview/preview.py), on a synthetic module (no game, no world):
    python -I tools/world/preview/test_preview.py
A fine-height node pair, a hand-written CWWF v2 field (one full tile of local water, the rest uniform SEA / DRY) and two ribbon
sections. Checks: the fine heights read back at their samples; the field's classes and bilinear levels; a ribbon's triangles
cover their strip at the section level; a pool whose level stands over a lower bank is marked exposed there and only there; the
yaw convention (0 = +y); a render is sky above the horizon and water / ground below it."""
import os
import shutil
import struct
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import numpy as np  # noqa: E402

import preview as pv  # noqa: E402

TMP = tempfile.mkdtemp(prefix='preview_test_')
SCENE = 'cwe_test'
V, NODE, NODES = 65, 128.0, 4          # 2 m fine samples, 128 m nodes, a 512 m world
HMIN, HMAX = 0.0, 100.0
SEA = 10.0


def u16(h):
    return np.clip(np.rint((h - HMIN) / (HMAX - HMIN) * 65535), 0, 65535).astype('<u2')


def write_fine():
    d = os.path.join(TMP, f'terrain_fine_{SCENE}')
    os.makedirs(d)
    with open(os.path.join(d, 'meta.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(f'level 6\nV {V}\nhmin {HMIN}\nhmax {HMAX}\norder x-major\nquad {NODE / (V - 1):.6f}\nnode_size {NODE}\nnodes {NODES}\norigin 0 0\n')
    # Nodes (0,0) and (1,0): ground 20 m everywhere, a pool basin at 14 m round x 40..96, y 40..80, and a low bank (12 m) east of
    # the pool at x 96..110, past the field (lower than the pool's water: an exposed edge there).
    for nx in (0, 1):
        xs = nx * NODE + np.arange(V) * (NODE / (V - 1))
        ys = np.arange(V) * (NODE / (V - 1))
        X, Y = np.meshgrid(xs, ys, indexing='ij')                 # x-major [x, y]
        h = np.full(X.shape, 20.0)
        h[(X >= 40) & (X <= 96) & (Y >= 40) & (Y <= 80)] = 14.0
        h[(X > 96) & (X <= 110) & (Y >= 40) & (Y <= 80)] = 12.0   # past the field's water (x 32..96): dry, lower than the pool
        u16(h).tofile(os.path.join(d, f'{nx}_0.u16'))
    # node (2,0) missing: a hole inside the world


def write_field():
    """CWWF v2: lattice 8, tiles of 4 cells (32 m), 16 x 16 tiles. Tile (1,1) and (1,2) (x 32..96, y 32..64 ... see below) full of
    local water at 16 m; tile (0,0) uniform DRY; the rest uniform SEA."""
    lat, T, tx, ty = 8.0, 4, 16, 16
    header = struct.pack('<4sIffIIIffII', b'CWWF', 2, SEA, lat, T, tx, ty, 0.0, 0.0, 0, 0)
    header += b'\0' * (64 - len(header))
    dir_ = bytearray(16 * tx * ty)
    data = bytearray()
    off0 = 64 + len(dir_)
    full = {(1, 1), (1, 2), (2, 1), (2, 2)}                      # (tile row i: y, tile col j: x): x 32..96, y 32..96
    for i in range(ty):
        for j in range(tx):
            k = 16 * (i * tx + j)
            if (i, j) in full:
                while (off0 + len(data)) % 16:
                    data.append(0)
                off = off0 + len(data)
                pal = struct.pack('<B3x', 1) + struct.pack('<BBHB3x', pv.L, 0, 0, 1)
                lev = np.full((T + 1) * (T + 1), 600, '<u2').tobytes()          # base 10 + 6.00 m = 16 m
                idx = bytes(T * T)                                             # palette entry 0, no step bit
                data += pal + lev + idx
                struct.pack_into('<BBHfII', dir_, k, 1, 0, 0, 10.0, off, 0)
            else:
                struct.pack_into('<BBHfII', dir_, k, 0, pv.DRY if (i, j) == (0, 0) else pv.SEA, 0, 0.0, 0, 0)
    with open(os.path.join(TMP, f'water_field_{SCENE}.bin'), 'wb') as fh:
        fh.write(header + bytes(dir_) + bytes(data))


def write_ribbons():
    """One reach of two sections across y = 100 .. 120 at x 140..150, level 25 m, over node (1,0)'s 20 m ground and the field's
    SEA (10 m under that ground: dry): the ribbon's edges hang 5 m over dry ground."""
    rows = ['# reach line k x y W lx ly rx ry fall miss speed foam',
            '0\t0\t0\t145\t100\t25.0\t140\t100\t150\t100\t0\t0\t0.25\t1.0',
            '0\t0\t1\t145\t120\t25.0\t140\t120\t150\t120\t0\t0\t0.25\t1.0']
    with open(os.path.join(TMP, f'water_ribbons_{SCENE}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(rows) + '\n')


def main():
    write_fine(); write_field(); write_ribbons()
    fine = pv.Fine(TMP, SCENE)
    g = fine.grid(0.0, 0.0, 128, 2.0)                      # x, y 0..254 m
    assert abs(g[10, 10] - 20.0) < 0.01, g[10, 10]                                    # [iy, ix] = (y 20, x 20): plain ground
    assert abs(g[30, 30] - 14.0) < 0.01, g[30, 30]                                    # (x 60, y 60): the basin
    assert abs(fine.grid(60.0, 60.0, 1, 2.0)[0, 0] - 14.0) < 0.01                       # inside the basin
    assert abs(fine.grid(104.0, 60.0, 1, 2.0)[0, 0] - 12.0) < 0.01                      # the low bank
    assert np.isnan(fine.grid(300.0, 10.0, 1, 2.0)[0, 0])                               # node (2,0) missing
    f = pv.Field(os.path.join(TMP, f'water_field_{SCENE}.bin'))
    X, Y = np.array([60.0, 4.0, 200.0]), np.array([60.0, 4.0, 200.0])
    cls, lev = f.sample(X, Y)
    assert list(cls) == [pv.L, pv.DRY, pv.SEA], cls
    assert abs(lev[0] - 16.0) < 1e-3 and np.isnan(lev[1]) and np.isnan(lev[2]), lev
    rib = pv.ribbon_levels(pv.read_ribbons(os.path.join(TMP, f'water_ribbons_{SCENE}.tsv')), 130.0, 90.0, 20, 2.0)
    assert abs(rib[5, 7] - 25.0) < 1e-4 and np.isnan(rib[5, 0]) and np.isnan(rib[19, 7]), (rib[5, 7], rib[5, 0], rib[19, 7])

    logs = []
    sc = pv.Scene(TMP, SCENE, 150.0, 150.0, reach=150.0, step=2.0, log=logs.append)   # x, y 0..300: node (2,0) at x >= 256 is missing
    ij = lambda x, y: (int(round((y - sc.y0) / sc.step)), int(round((x - sc.x0) / sc.step)))
    assert sc.wet[ij(60, 60)] and abs(sc.water[ij(60, 60)] - 16.0) < 1e-3              # the pool: 16 m over 14 m ground
    assert not sc.wet[ij(30, 30)]                                                        # dry ground (field DRY / 20 m)
    assert sc.hole[ij(280, 10)] and not sc.hole[ij(250, 10)]                             # node (2,0) missing, node (1,0) there
    # The pool's water (16 m) meets the 12 m bank east of it -> exposed there; its west edge meets 20 m ground -> a rim, not exposed.
    ex = np.argwhere(sc.exposed)
    xs = sc.x0 + ex[:, 1] * sc.step
    pool_ex = ex[(xs >= 90) & (xs <= 100) & (sc.y0 + ex[:, 0] * sc.step >= 40) & (sc.y0 + ex[:, 0] * sc.step <= 80)]
    assert len(pool_ex) > 0, 'the low bank east of the pool is not marked exposed'
    west = [ij(x, 60) for x in (38, 40, 42)]
    assert any(sc.rim[k] for k in west), 'the pool\'s west edge has no rim'
    assert not any(sc.exposed[k] for k in west), 'the pool\'s west edge (20 m ground over 16 m water) marked exposed'
    assert any(sc.exposed[ij(x, 110)] for x in (138, 140, 142, 148, 150, 152)), 'the ribbon\'s hanging edge'
    assert abs(sc.water[ij(145, 110)] - 25.0) < 1e-4                                     # the ribbon drawn at its level
    assert any('exposed' in l for l in logs)

    # Yaw: from (60, 20) looking north (0) the pool lies ahead; looking south (180) it does not.
    img_n = pv.render(sc, 60.0, 20.0, 40.0, 0.0, -50.0, 60.0, 160, 90)   # (vertical fov 60 at 90 rows: pitch -30 put the horizon on row 0; -50 keeps the top row on near ground)
    img_s = pv.render(sc, 60.0, 20.0, 40.0, 180.0, -50.0, 60.0, 160, 90)
    blue = lambda im: int(((im[..., 2].astype(int) - im[..., 0].astype(int)) > 40).sum())
    assert blue(img_n) > 10 * max(1, blue(img_s)) // 10 and blue(img_n) > blue(img_s), (blue(img_n), blue(img_s))
    # Sky above the horizon: the top row is the sky colour (blue-white), the bottom row ground or water.
    level = pv.render(sc, 60.0, 20.0, 40.0, 0.0, 0.0, 60.0, 160, 90)   # pitch 0: the horizon mid-frame
    assert level[0].mean() > 150 and level[-1].mean() < level[0].mean(), (level[0].mean(), level[-1].mean())
    assert img_n[0].mean() < level[0].mean()                       # pitch -50 from 40 m: the horizon above the frame, ground at the top
    assert img_n.shape == (90, 160, 3) and img_n.dtype == np.uint8
    out = os.path.join(TMP, 'shot.png')
    pv.save(img_n, out)
    assert os.path.getsize(out) > 500
    assert sc.stats['exposed'] == int(sc.exposed.sum()) and sc.stats['rim'] > 0
    test_spots()
    test_window()
    test_drape()
    print('test_preview: PASS')


def test_window():
    """A window build: the same world as a window whose fine heights and field keep map coordinates (meta and header origin = its
    corner, here (1000, 2000)) while its ribbons stay window-local. Drawn from map coordinates it must equal the plain scene."""
    win = 'cwe_test_win'
    src, dst = os.path.join(TMP, f'terrain_fine_{SCENE}'), os.path.join(TMP, f'terrain_fine_{win}')
    shutil.copytree(src, dst)
    meta = open(os.path.join(dst, 'meta.txt'), encoding='utf-8').read().replace('origin 0 0', 'origin 1000 2000')
    assert 'origin 1000 2000' in meta
    open(os.path.join(dst, 'meta.txt'), 'w', encoding='utf-8', newline='\n').write(meta)
    shutil.copy(os.path.join(TMP, f'water_ribbons_{SCENE}.tsv'), os.path.join(TMP, f'water_ribbons_{win}.tsv'))   # window-local
    # The field's header carries the window's map origin (water_field.encode(field, cx0, cy0)): its samples stay as they are.
    fb = bytearray(open(os.path.join(TMP, f'water_field_{SCENE}.bin'), 'rb').read())
    struct.pack_into('<ff', fb, 28, 1000.0, 2000.0)
    open(os.path.join(TMP, f'water_field_{win}.bin'), 'wb').write(bytes(fb))
    assert (pv.Field(os.path.join(TMP, f'water_field_{win}.bin')).ox, pv.Field(os.path.join(TMP, f'water_field_{win}.bin')).oy) == (1000.0, 2000.0)
    q = lambda s: None
    a = pv.Scene(TMP, SCENE, 150.0, 150.0, reach=150.0, step=2.0, log=q)
    b = pv.Scene(TMP, win, 1150.0, 2150.0, reach=150.0, step=2.0, log=q)
    assert b.off == (1000.0, 2000.0) and a.off == (0.0, 0.0)
    assert np.array_equal(a.ground, b.ground) and np.array_equal(a.wet, b.wet) and np.array_equal(a.exposed, b.exposed)
    assert np.allclose(a.water, b.water, equal_nan=True) and a.stats == b.stats


def test_drape():
    """--drape: a top-down tile paints the dry ground north up (row 0 = the tile's max y), a later smaller tile lands on top, flat
    sunlit ground keeps the image's colour, and water still wins over the drape."""
    from PIL import Image
    a = np.zeros((20, 20, 3), np.uint8)
    a[:10] = (200, 40, 40)          # north half (y 20..40) red
    a[10:] = (40, 40, 200)          # south half (y 0..20) blue
    Image.fromarray(a).save(os.path.join(TMP, 'd_big.png'))
    sm = np.zeros((4, 4, 4), np.uint8); sm[...] = (30, 200, 30, 255); sm[0, 0, 3] = 0   # one transparent pixel (x 24..26, y 10..12; row 0 holds the sample at y 12)
    Image.fromarray(sm, 'RGBA').save(os.path.join(TMP, 'd_small.png'))
    rows = [('name', 'map_x0', 'map_y0', 'map_x1', 'map_y1', 'file'),
            ('small', 24, 4, 32, 12, 'd_small.png'),          # listed first, smaller: drawn last
            ('big', 0, 0, 40, 40, 'd_big.png'),
            ('pool', 50, 50, 70, 70, 'd_big.png')]
    with open(os.path.join(TMP, 'drape.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(''.join('\t'.join(str(v) for v in r) + '\n' for r in rows))
    tiles = pv.read_drape(os.path.join(TMP, 'drape.tsv'))
    assert [os.path.basename(t[0]) for t in tiles] == ['d_big.png', 'd_big.png', 'd_small.png'], tiles
    sc = pv.Scene(TMP, SCENE, 150.0, 150.0, reach=150.0, step=2.0, log=lambda s: None)
    sc.drape(tiles)
    col = sc.colours()
    ij = lambda x, y: (int(round((y - sc.y0) / sc.step)), int(round((x - sc.x0) / sc.step)))
    assert np.allclose(col[ij(10, 30)], np.array([200, 40, 40]) / 255.0, atol=0.02), col[ij(10, 30)]    # north half: red
    assert np.allclose(col[ij(10, 10)], np.array([40, 40, 200]) / 255.0, atol=0.02), col[ij(10, 10)]    # south half: blue
    assert np.allclose(col[ij(28, 8)], np.array([30, 200, 30]) / 255.0, atol=0.02), col[ij(28, 8)]      # the small tile on top
    assert np.allclose(col[ij(24, 12)], np.array([40, 40, 200]) / 255.0, atol=0.02), col[ij(24, 12)]    # transparent: the big tile shows
    assert sc.wet[ij(60, 60)] and col[ij(60, 60)][2] > col[ij(60, 60)][0] + 0.2 and col[ij(60, 60)][1] < 0.5   # water, not the drape
    assert not np.isfinite(sc.drape_rgb[ij(100, 100)]).any()                                         # outside every tile: no drape
    out = os.path.join(TMP, 'drape_spots')
    rows = pv.run_spots(TMP, SCENE, [dict(name='d', x=20.0, y=-10.0, z=None, eye=30.0, yaw=0.0, pitch=-40.0, fov=60.0, file='d.png')],
                        out, size=(160, 90), reach=150.0, sheet=False, log=lambda s: None, drape=tiles)
    assert 'error' not in rows[0] and os.path.getsize(os.path.join(out, 'd.png')) > 500, rows


def test_spots():
    """--spots: the tour list read (g+N, z=Z, bare numbers, comments, short and broken rows, a repeated name), one PNG per spot,
    the index's exposed figures as the Scene's, a spot that fails listed with its error while the others still draw, the sheet."""
    tl = os.path.join(TMP, 'pairs_t.tsv')
    with open(tl, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# a comment\n\n'
                 't@w\tpool\t60\t20\tg+40\t0\t-30\t60\n'
                 't@w\tpool\t60\t20\tz=55\t0\t-30\t60\n'          # the same name again -> pool_2
                 't@w\thigh\t60\t20\t70\t0\t-30\t60\n'
                 't@w\tshort\t1\t2\n'                              # 4 columns
                 't@w\tbroken\tsixty\t20\tg+40\t0\t-30\t60\n'      # not a number
                 't@w\toutside/x\t1e9\t20\tg+40\t0\t-30\t60\n')    # far outside: the box cannot be sampled
    spots, bad = pv.read_spots(tl)
    assert [s['name'] for s in spots] == ['pool', 'pool_2', 'high', 'outside/x'], [s['name'] for s in spots]
    assert spots[0]['eye'] == 40.0 and spots[0]['z'] is None
    assert spots[1]['z'] == 55.0 and spots[2]['z'] == 70.0 and spots[2]['eye'] is None
    assert spots[3]['file'] == 'outside_x.png'                           # no folder made from a name
    assert [b[0] for b in bad] == [6, 7], bad
    outdir = os.path.join(TMP, 'tour')
    logs = []
    small = dict(size=(160, 90), reach=150.0, step=2.0)
    spots[3]['x'] = float('nan')   # a spot that cannot be drawn (1e9 m would draw, all holes): shot() refuses a camera not finite
    rows = pv.run_spots(TMP, SCENE, spots, outdir, log=logs.append, **small)
    assert [('error' in r) for r in rows] == [False, False, False, True], rows
    for r in rows[:3]:
        assert os.path.getsize(os.path.join(outdir, r['file'])) > 300
    assert abs(rows[1]['z'] - 55.0) < 1e-6 and abs(rows[0]['z'] - (pv.Scene(TMP, SCENE, 60, 20, 150.0, 2.0, log=lambda s: None).ground_at(60, 20) + 40)) < 1e-3
    sc = pv.Scene(TMP, SCENE, 60.0, 20.0, reach=150.0, step=2.0, log=lambda s: None)
    assert rows[0]['exposed'] == sc.stats['exposed'] and abs(rows[0]['exposed_pct'] - 100.0 * sc.stats['exposed'] / sc.stats['rim']) < 1e-9
    idx = [l.rstrip('\n').split('\t') for l in open(os.path.join(outdir, 'index.tsv'), encoding='utf-8')]
    assert idx[0][0].startswith('#') and idx[1][:3] == ['name', 'x', 'y'] and len(idx) == 2 + 4
    assert idx[2][idx[1].index('exposed')] == str(sc.stats['exposed'])
    assert idx[5][0] == 'outside/x' and idx[5][-1], idx[5]                # the failed spot keeps its row and its error
    assert os.path.getsize(os.path.join(outdir, 'sheet.jpg')) > 1000
    assert any('3 of 4 spots' in l for l in logs), logs[-1]


if __name__ == '__main__':
    try:
        main()
    finally:
        shutil.rmtree(TMP, ignore_errors=True)
