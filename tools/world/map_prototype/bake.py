"""In-game bake of the world map (MAP_UI_DESIGN.md 2 and 9.6, MAP_UI_ENGINE.md 3): DDS with a full mip chain, unique
file names, the transform beside it, and the icon atlas the map screen draws its marks from.

Written into <module>/GUI/MapTextures (the data module, CalradiaWorldEngine):
  cwe_map_<style>_<stamp>.dds        the sheet, DXT1 (BC1) with every mip level down to 1x1
  cwe_map_<style>_<stamp>.json       the transform (world <-> sheet pixel), plus for traveller sheets the landmark
                                     table, the road links (world-metre polylines, days), the settlements drawn on the
                                     sheet and the names as written; no warp grids (they are in the .bin)
  cwe_map_<style>_<stamp>.bin        traveller only: the warp grids as float32 (WorldMapTransform reads this, no JSON
                                     parsing of 1.4 MB of numbers):  'CWEW' i32 n, f32 dx[n*n], f32 dy[n*n],
                                     i32 m (0 = no inverse), f32 ex[m*m], f32 ey[m*m]; grids row-major (row = sheet y)
  cwe_map_atlas_<style>_<stamp>.dds  the icon atlas (DXT5, mips): white glyphs the UI tints (ATLAS_CELLS below)
  cwe_map_current_<style>.txt        "<stamp>" of the newest bake of that style (the game reads this pointer)
The engine caches loaded textures by FILE NAME only (MAP_UI_ENGINE.md 1.1), so every bake gets a new stamp; old files
of the same style are deleted.

Pillow writes DXT1/DXT5 without mips (and no BC7). write_dds() encodes each level with Pillow and writes one header
with DDSD_MIPMAPCOUNT, so no new tools are needed.
"""
import glob
import hashlib
import io
import json
import math
import os
import struct
import time

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

DDSD_CAPS, DDSD_HEIGHT, DDSD_WIDTH, DDSD_PIXELFORMAT, DDSD_MIPMAPCOUNT, DDSD_LINEARSIZE = 0x1, 0x2, 0x4, 0x1000, 0x20000, 0x80000
DDSCAPS_COMPLEX, DDSCAPS_TEXTURE, DDSCAPS_MIPMAP = 0x8, 0x1000, 0x400000
DDPF_FOURCC = 0x4

# Icon atlas: 8 x 8 cells of 128 px in a 1024 px sheet; the UI addresses a cell by index (WorldMapAtlas.cs).
ATLAS_CELL, ATLAS_N = 128, 8
ATLAS_CELLS = ['town', 'castle', 'village', 'hideout', 'pin', 'arrow', 'pencil', 'tick',
               'ring', 'dot', 'white', 'banner', 'cross', 'flame', 'army', 'ink',
               'ruin', 'cave', 'shrine', 'lookout', 'oldfield', 'cache']   # found places (Gameplay/Alive/Places.cs, S6)


def _level_bytes(im, fmt):
    """One mip level encoded by Pillow, without its 128-byte header."""
    w, h = im.size
    if w < 4 or h < 4:   # a block is 4x4: encode a 4x4 copy, which is exactly one block per level
        im = im.resize((max(4, w), max(4, h)), Image.BOX)
    buf = io.BytesIO()
    (im.convert('RGB') if fmt == 'DXT1' else im.convert('RGBA')).save(buf, 'DDS', pixel_format=fmt)
    data = buf.getvalue()
    assert data[:4] == b'DDS ' and data[84:88] == fmt.encode(), 'unexpected Pillow DDS header'
    return data[128:]


def write_dds(img, path, fmt='DXT1'):
    """img (RGB or RGBA, power-of-two square) -> DDS with a full mip chain (Lanczos per level, from the full image)."""
    w, h = img.size
    levels, sizes = [], []
    lw, lh = w, h
    while True:
        lvl = img if (lw, lh) == (w, h) else img.resize((lw, lh), Image.LANCZOS)
        levels.append(_level_bytes(lvl, fmt))
        sizes.append((lw, lh))
        if lw == 1 and lh == 1:
            break
        lw, lh = max(1, lw // 2), max(1, lh // 2)
    block = 8 if fmt == 'DXT1' else 16
    linear = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * block
    flags = DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PIXELFORMAT | DDSD_MIPMAPCOUNT | DDSD_LINEARSIZE
    hdr = struct.pack('<4s7I44x', b'DDS ', 124, flags, h, w, linear, 0, len(levels))
    pf = struct.pack('<2I4s5I', 32, DDPF_FOURCC, fmt.encode(), 0, 0, 0, 0, 0)
    caps = struct.pack('<4I4x', DDSCAPS_COMPLEX | DDSCAPS_TEXTURE | DDSCAPS_MIPMAP, 0, 0, 0)
    head = hdr + pf + caps
    assert len(head) == 128, len(head)
    with open(path, 'wb') as fh:
        fh.write(head)
        for lv in levels:
            fh.write(lv)
    return len(levels)


def pow2_square(img, size):
    """The sheet resampled to a power-of-two square (mips need it), RGB."""
    return img.convert('RGB').resize((size, size), Image.LANCZOS) if img.size != (size, size) else img.convert('RGB')


def stamp_of(img):
    return hashlib.sha1(img.tobytes()[::4097]).hexdigest()[:8] + time.strftime('%m%d%H%M')


def clean_old(out, pattern, keep):
    for p in glob.glob(os.path.join(out, pattern)):
        if keep not in os.path.basename(p):
            try:
                os.remove(p)
            except OSError:
                pass


def write_warp_bin(path, warp):
    """'CWEW' n dx dy m ex ey (float32, row-major: row = sheet y)."""
    n = warp.n
    with open(path, 'wb') as fh:
        fh.write(b'CWEW' + struct.pack('<i', n))
        fh.write(np.asarray(warp.dx, np.float32).reshape(n, n).tobytes())
        fh.write(np.asarray(warp.dy, np.float32).reshape(n, n).tobytes())
        if warp.inv is not None:
            m = warp.inv['n']
            fh.write(struct.pack('<i', m))
            fh.write(np.asarray(warp.inv['ex'], np.float32).reshape(m, m).tobytes())
            fh.write(np.asarray(warp.inv['ey'], np.float32).reshape(m, m).tobytes())
        else:
            fh.write(struct.pack('<i', 0))


# ---- icon atlas ------------------------------------------------------------------------------------------------------

def _cell_box(k):
    return (k % ATLAS_N) * ATLAS_CELL, (k // ATLAS_N) * ATLAS_CELL


def atlas_image():
    """White glyphs on transparent cells (the UI tints them with SimpleMaterial.Color)."""
    S = ATLAS_CELL
    big = 4   # drawn at 4x, then downsampled: smooth edges
    im = Image.new('RGBA', (S * ATLAS_N * big, S * ATLAS_N * big), (255, 255, 255, 0))
    d = ImageDraw.Draw(im)
    W = (255, 255, 255, 255)

    def C(name):
        x, y = _cell_box(ATLAS_CELLS.index(name))
        return x * big, y * big, S * big

    def P(ox, oy, s, pts):
        return [(ox + u * s, oy + v * s) for u, v in pts]
    # town: a wall with three towers
    ox, oy, s = C('town')
    d.polygon(P(ox, oy, s, [(.12, .88), (.12, .45), (.22, .45), (.22, .3), (.32, .3), (.32, .45), (.44, .45), (.44, .18), (.56, .18),
                            (.56, .45), (.68, .45), (.68, .3), (.78, .3), (.78, .45), (.88, .45), (.88, .88)]), fill=W)
    # castle: a keep with a pennant
    ox, oy, s = C('castle')
    d.polygon(P(ox, oy, s, [(.3, .88), (.3, .35), (.38, .35), (.38, .27), (.46, .27), (.46, .35), (.54, .35), (.54, .27), (.62, .27),
                            (.62, .35), (.7, .35), (.7, .88)]), fill=W)
    d.line(P(ox, oy, s, [(.5, .27), (.5, .08)]), fill=W, width=int(.04 * s))
    d.polygon(P(ox, oy, s, [(.5, .08), (.72, .13), (.5, .18)]), fill=W)
    # village: two huts
    ox, oy, s = C('village')
    for x0 in (.14, .5):
        d.polygon(P(ox, oy, s, [(x0, .85), (x0, .58), (x0 + .18, .4), (x0 + .36, .58), (x0 + .36, .85)]), fill=W)
    # hideout: a skull
    ox, oy, s = C('hideout')
    d.ellipse(P(ox, oy, s, [(.22, .15), (.78, .66)]), fill=W)
    d.rectangle(P(ox, oy, s, [(.34, .55), (.66, .82)]), fill=W)
    for ex in (.36, .56):
        d.ellipse(P(ox, oy, s, [(ex, .36), (ex + .1, .48)]), fill=(255, 255, 255, 0))
    # pin: a wax pin head with a point
    ox, oy, s = C('pin')
    d.polygon(P(ox, oy, s, [(.44, .5), (.5, .95), (.56, .5)]), fill=W)
    d.ellipse(P(ox, oy, s, [(.28, .1), (.72, .54)]), fill=W)
    # arrow: pointing up (north) -- the widget rotates it
    ox, oy, s = C('arrow')
    d.polygon(P(ox, oy, s, [(.5, .06), (.84, .9), (.5, .7), (.16, .9)]), fill=W)
    # pencil: a soft grey stroke texture (u along the stroke, v across): grainy, soft edges
    ox, oy, s = C('pencil')
    rng = np.random.default_rng(7)
    g = np.zeros((s, s), np.float32)
    vv = np.abs(np.linspace(-1, 1, s))[:, None]
    g += np.clip(1 - vv ** 2.2, 0, 1)
    g *= 0.65 + 0.35 * rng.random((s, s))
    a = Image.fromarray(np.clip(g * 255, 0, 255).astype(np.uint8), 'L').filter(ImageFilter.GaussianBlur(1.5))
    im.paste(Image.merge('RGBA', [Image.new('L', (s, s), 255)] * 3 + [a]), (ox, oy))
    # tick: an ink check mark
    ox, oy, s = C('tick')
    d.line(P(ox, oy, s, [(.18, .55), (.42, .8), (.85, .2)]), fill=W, width=int(.11 * s), joint='curve')
    # ring: a pencil circle outline (wobbly, grainy)
    ox, oy, s = C('ring')
    for k in range(3):
        r0 = .40 + .015 * k
        pts = [(ox + s * (.5 + (r0 + .01 * math.sin(7 * t + k)) * math.cos(t)), oy + s * (.5 + (r0 + .01 * math.cos(5 * t)) * math.sin(t)))
               for t in np.linspace(0, 2 * math.pi + .3, 160)]
        d.line(pts, fill=(255, 255, 255, 150), width=int(.022 * s))
    # dot, white square
    ox, oy, s = C('dot')
    d.ellipse(P(ox, oy, s, [(.3, .3), (.7, .7)]), fill=W)
    ox, oy, s = C('white')
    d.rectangle(P(ox, oy, s, [(0, 0), (1, 1)]), fill=W)
    # banner: a party flag on a pole
    ox, oy, s = C('banner')
    d.line(P(ox, oy, s, [(.3, .92), (.3, .08)]), fill=W, width=int(.06 * s))
    d.polygon(P(ox, oy, s, [(.32, .1), (.8, .1), (.8, .5), (.56, .42), (.32, .5)]), fill=W)
    # cross (a cleared hideout, a crossed-out pin)
    ox, oy, s = C('cross')
    d.line(P(ox, oy, s, [(.2, .2), (.8, .8)]), fill=W, width=int(.1 * s))
    d.line(P(ox, oy, s, [(.8, .2), (.2, .8)]), fill=W, width=int(.1 * s))
    # flame (raid / siege)
    ox, oy, s = C('flame')
    d.polygon(P(ox, oy, s, [(.5, .06), (.7, .4), (.66, .58), (.78, .5), (.76, .78), (.5, .94), (.24, .78), (.26, .52), (.36, .6), (.34, .36)]), fill=W)
    # army: two banners
    ox, oy, s = C('army')
    for x0 in (.2, .5):
        d.line(P(ox, oy, s, [(x0, .92), (x0, .08)]), fill=W, width=int(.05 * s))
        d.polygon(P(ox, oy, s, [(x0 + .02, .1), (x0 + .32, .1), (x0 + .32, .42), (x0 + .02, .42)]), fill=W)
    # ink: a hard, slightly uneven pen stroke texture (u along, v across)
    ox, oy, s = C('ink')
    g = np.clip(1.4 - np.abs(np.linspace(-1, 1, s))[:, None] * 1.6, 0, 1) * np.ones((1, s))
    a = Image.fromarray(np.clip(g * 255, 0, 255).astype(np.uint8), 'L').filter(ImageFilter.GaussianBlur(1.0))
    im.paste(Image.merge('RGBA', [Image.new('L', (s, s), 255)] * 3 + [a]), (ox, oy))
    clear = (255, 255, 255, 0)
    # ruin: a broken wall -- stepped, jagged tops, a breach, a fallen stone
    ox, oy, s = C('ruin')
    d.polygon(P(ox, oy, s, [(.1, .86), (.1, .42), (.18, .36), (.24, .44), (.3, .3), (.38, .4), (.42, .86)]), fill=W)
    d.polygon(P(ox, oy, s, [(.54, .86), (.54, .5), (.62, .56), (.7, .38), (.78, .48), (.88, .44), (.88, .86)]), fill=W)
    d.ellipse(P(ox, oy, s, [(.43, .78), (.53, .87)]), fill=W)
    for x0, y0 in ((.16, .6), (.28, .72), (.62, .66), (.74, .76)):   # mortar lines
        d.line(P(ox, oy, s, [(x0, y0), (x0 + .1, y0)]), fill=clear, width=int(.025 * s))
    # cave: a rock mound with a dark arched mouth
    ox, oy, s = C('cave')
    d.polygon(P(ox, oy, s, [(.06, .88), (.18, .5), (.34, .3), (.52, .22), (.7, .3), (.84, .5), (.94, .88)]), fill=W)
    d.pieslice(P(ox, oy, s, [(.32, .5), (.68, .98)]), 180, 360, fill=clear)
    d.rectangle(P(ox, oy, s, [(.32, .74), (.68, .88)]), fill=clear)
    # shrine: a standing stone with a cap stone, on a plinth
    ox, oy, s = C('shrine')
    d.rounded_rectangle(P(ox, oy, s, [(.38, .22), (.62, .8)]), radius=int(.1 * s), fill=W)
    d.rectangle(P(ox, oy, s, [(.28, .78), (.72, .88)]), fill=W)
    d.polygon(P(ox, oy, s, [(.3, .2), (.5, .08), (.7, .2)]), fill=W)
    d.line(P(ox, oy, s, [(.5, .34), (.5, .58)]), fill=clear, width=int(.04 * s))     # a carved mark
    d.line(P(ox, oy, s, [(.42, .44), (.58, .44)]), fill=clear, width=int(.04 * s))
    # lookout: a slim watchtower with a crenellated platform
    ox, oy, s = C('lookout')
    d.polygon(P(ox, oy, s, [(.38, .9), (.42, .36), (.58, .36), (.62, .9)]), fill=W)
    d.polygon(P(ox, oy, s, [(.28, .36), (.28, .2), (.35, .2), (.35, .26), (.43, .26), (.43, .2), (.57, .2), (.57, .26),
                            (.65, .26), (.65, .2), (.72, .2), (.72, .36)]), fill=W)
    d.rectangle(P(ox, oy, s, [(.46, .5), (.54, .6)]), fill=clear)                     # a window
    # oldfield: crossed swords over a strip of field
    ox, oy, s = C('oldfield')
    for (x1, y1), (x2, y2), (gx, gy) in (((.18, .16), (.72, .7), (.68, .66)), ((.82, .16), (.28, .7), (.32, .66))):
        d.line(P(ox, oy, s, [(x1, y1), (x2, y2)]), fill=W, width=int(.065 * s))
        dx, dy = (y2 - y1) * .14, (x1 - x2) * .14                                      # the crossguard
        d.line(P(ox, oy, s, [(gx - dx, gy - dy), (gx + dx, gy + dy)]), fill=W, width=int(.05 * s))
    d.line(P(ox, oy, s, [(.08, .9), (.92, .9)]), fill=W, width=int(.05 * s))
    for x0 in (.16, .34, .52, .7, .86):                                                # stubble
        d.line(P(ox, oy, s, [(x0, .9), (x0 - .03, .8)]), fill=W, width=int(.025 * s))
    # cache: an X marked on a torn scrap
    ox, oy, s = C('cache')
    d.polygon(P(ox, oy, s, [(.14, .2), (.3, .14), (.5, .18), (.72, .12), (.88, .2), (.84, .42), (.9, .62), (.84, .86),
                            (.6, .82), (.42, .88), (.2, .84), (.12, .62), (.16, .42)]), fill=W)
    d.line(P(ox, oy, s, [(.32, .32), (.68, .68)]), fill=clear, width=int(.09 * s))
    d.line(P(ox, oy, s, [(.68, .32), (.32, .68)]), fill=clear, width=int(.09 * s))
    return im.resize((S * ATLAS_N, S * ATLAS_N), Image.LANCZOS)


# ---- the bake --------------------------------------------------------------------------------------------------------

def bake(out, style, sheet, meta, size=4096, warp=None, extra=None):
    """Write the sheet (any square PIL image) as cwe_map_<style>_<stamp>.dds (+ .json, + .bin for a warp) and the atlas,
    then point cwe_map_current_<style>.txt at it. meta: the renderer's transform JSON for the sheet as rendered; its
    image_size and map_rect are rescaled to the baked size here."""
    os.makedirs(out, exist_ok=True)
    t = time.time()
    img = pow2_square(sheet, size)
    stamp = stamp_of(img)
    base = f'cwe_map_{style}_{stamp}'
    n = write_dds(img, os.path.join(out, base + '.dds'), 'DXT1')
    k = size / float(meta['image_size'][0])
    m = dict(meta)
    m.pop('warp', None)
    m['source_image_size'] = meta['image_size']
    m['source_map_rect'] = meta['map_rect']
    m['image_size'] = [size, size]
    m['map_rect'] = [v * k for v in meta['map_rect']]
    m['metres_per_pixel'] = meta['world_size_m'] / m['map_rect'][2]
    m['texture'] = base + '.dds'
    m['mips'] = n
    m['style'] = style
    m['atlas'] = f'cwe_map_atlas_{style}_{stamp}.dds'
    m['atlas_cells'] = ATLAS_CELLS
    m['atlas_grid'] = ATLAS_N
    if warp is not None:
        # the grids stay in SOURCE pixels (WorldMapTransform works in source pixels and scales by k at the end)
        write_warp_bin(os.path.join(out, base + '.bin'), warp)
        m['warp_bin'] = base + '.bin'
        m['warp_scale_to_texture'] = k
    if extra:
        m.update(extra)
    with open(os.path.join(out, base + '.json'), 'w') as fh:
        json.dump(m, fh)
    write_dds(atlas_image(), os.path.join(out, m['atlas']), 'DXT5')
    clean_old(out, f'cwe_map_{style}_*', stamp)
    clean_old(out, f'cwe_map_atlas_{style}_*', stamp)
    with open(os.path.join(out, f'cwe_map_current_{style}.txt'), 'w') as fh:
        fh.write(stamp)
    print(f'baked {base}.dds ({size} px, {n} mips, {os.path.getsize(os.path.join(out, base + ".dds")) / 1e6:.1f} MB) '
          f'and its atlas in {time.time() - t:.0f} s -> {out}')
    return stamp
