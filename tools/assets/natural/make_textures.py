"""Poly Haven maps (read as data by path) into native-sized textures for the editor import and DDS with mips:

    python -I make_textures.py <diff.png> <nor_gl.png> <arm.png> <out dir> <name> <size> [--disp <disp.png>] [--flip-green] [--flatten]

- <name>_d.png: the diffuse with half of the ambient occlusion (the arm map's red) multiplied in, resized to <size>
  (Lanczos); <name>_n.png: the normal map resized and renormalized (--flip-green turns OpenGL's Y+ into DirectX's Y-);
  these are what the editor imports (it compresses them and makes the mips itself, as for native's textures);
- <name>_d.dds (BC1) and <name>_n.dds (BC3), each with the full mip chain down to 4 x 4: for the looks lane's terrain
  and plate tests, which take textures outside the editor; with --disp, also <name>_dh.dds (BC3, the height in alpha,
  as terrain layers blend by height).
--flatten (tiling grounds; S2 2026-10-25: forest_leaves_02 has a horizontal brightness band, mean luminance 101 / 86 / 100
top to bottom, that tiles into stripes): the diffuse's brightness and the height are divided by (height: less) a wide
blur of themselves, wrapped round the tile so the edges still meet, and scaled back to their mean: the low frequencies
go flat, the detail and the colour stay.
Pillow writes BCn without mips, so each level is encoded on its own and the levels are chained under one header.
"""
import io
import os
import struct
import sys

from PIL import Image, ImageChops

try:
    import numpy as np
except ImportError:
    np = None

argv = sys.argv[1:]
DIFF, NOR, ARM, OUT, NAME, SIZE = argv[0], argv[1], argv[2], argv[3], argv[4], int(argv[5])
DISP = argv[argv.index('--disp') + 1] if '--disp' in argv else None
FLIP = '--flip-green' in argv
FLATTEN = '--flatten' in argv
os.makedirs(OUT, exist_ok=True)


def load(path, mode):
    im = Image.open(path)
    im.load()
    return im.convert(mode)


def resize(im, size):
    return im if im.size == (size, size) else im.resize((size, size), Image.LANCZOS)


def normalize(im):
    """Renormalize a resized normal map's vectors (the filter shortens them)."""
    if np is not None:
        a = np.asarray(im, dtype=np.float32)[..., :3] / 127.5 - 1.0
        a /= np.maximum(np.linalg.norm(a, axis=2, keepdims=True), 1e-6)
        return Image.fromarray(np.clip((a + 1.0) * 127.5 + 0.5, 0, 255).astype(np.uint8), 'RGB')
    px = im.load()
    w, h = im.size
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y][:3]
            nx, ny, nz = r / 127.5 - 1, g / 127.5 - 1, b / 127.5 - 1
            n = (nx * nx + ny * ny + nz * nz) ** 0.5 or 1.0
            px[x, y] = (int((nx / n + 1) * 127.5 + 0.5), int((ny / n + 1) * 127.5 + 0.5), int((nz / n + 1) * 127.5 + 0.5))
    return im


def wrap_blur(a, sigma):
    """A Gaussian blur of a 2D array that wraps round the tile: done in the frequency domain, which is periodic."""
    h, w = a.shape
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    g = np.exp(-2.0 * (np.pi ** 2) * (sigma ** 2) * (fx ** 2 + fy ** 2))
    return np.fft.irfft2(np.fft.rfft2(a) * g, s=(h, w)).astype(np.float32)


def flatten_rgb(im):
    a = np.asarray(im, dtype=np.float32)
    lum = a @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    low = wrap_blur(lum, im.size[0] / 12)
    gain = lum.mean() / np.maximum(low, 1.0)
    return Image.fromarray(np.clip(a * gain[..., None], 0, 255).astype(np.uint8), 'RGB')


def flatten_l(im):
    a = np.asarray(im, dtype=np.float32)
    low = wrap_blur(a, im.size[0] / 12)
    return Image.fromarray(np.clip(a - low + a.mean(), 0, 255).astype(np.uint8), 'L')


def write_dds(im, path, fmt):
    """BCn DDS with the full mip chain (box-filtered levels down to 4 x 4), from Pillow's single-level encoder."""
    levels, cur = [], im
    while True:
        buf = io.BytesIO()
        cur.save(buf, 'DDS', pixel_format=fmt)
        levels.append(buf.getvalue())
        if min(cur.size) <= 4:
            break
        cur = cur.resize((max(4, cur.size[0] // 2), max(4, cur.size[1] // 2)), Image.BOX)
    head_len = 148 if levels[0][84:88] == b'DX10' else 128
    head = bytearray(levels[0][:head_len])
    flags, = struct.unpack_from('<I', head, 8)
    struct.pack_into('<I', head, 8, flags | 0x20000)                    # DDSD_MIPMAPCOUNT
    struct.pack_into('<I', head, 28, len(levels))                      # mip count
    caps, = struct.unpack_from('<I', head, 108)
    struct.pack_into('<I', head, 108, caps | 0x400000 | 0x8)           # DDSCAPS_MIPMAP | DDSCAPS_COMPLEX
    with open(path, 'wb') as fh:
        fh.write(bytes(head))
        for lv in levels:
            fh.write(lv[head_len:])
    return len(levels)


d = resize(load(DIFF, 'RGB'), SIZE)
ao = resize(load(ARM, 'RGB'), SIZE).split()[0]
d = Image.blend(d, ImageChops.multiply(d, Image.merge('RGB', (ao, ao, ao))), 0.5)
if FLATTEN:
    d = flatten_rgb(d)
d.save(os.path.join(OUT, NAME + '_d.png'))
n = normalize(resize(load(NOR, 'RGB'), SIZE))
if FLIP:
    r, g, b = n.split()
    n = Image.merge('RGB', (r, Image.eval(g, lambda v: 255 - v), b))
n.save(os.path.join(OUT, NAME + '_n.png'))
out = [f"{NAME}_d.png / _n.png {SIZE} x {SIZE}", f"_d.dds BC1 {write_dds(d, os.path.join(OUT, NAME + '_d.dds'), 'DXT1')} mips",
       f"_n.dds BC3 {write_dds(n.convert('RGBA'), os.path.join(OUT, NAME + '_n.dds'), 'DXT5')} mips"]
if DISP:
    hgt = resize(load(DISP, 'L'), SIZE)
    if FLATTEN:
        hgt = flatten_l(hgt)
    dh = d.copy()
    dh.putalpha(hgt)
    out.append(f"_dh.dds BC3 (height in alpha) {write_dds(dh, os.path.join(OUT, NAME + '_dh.dds'), 'DXT5')} mips")
print('TEXTURES ' + '; '.join(out))
