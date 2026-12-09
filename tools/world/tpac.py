"""Read native textures out of the game's .tpac asset packages (Phase 2 plates spike: the settlement ground plates
composite the scene's own layer textures).

Format, as read off the files (2026-10-24; version 2):
  header   "TPAC", u32 version, guid package, u32 asset count, u32 table size (bytes after this 0x24-byte header), u32 0
  asset    guid type, guid id, u32 0, u32 name length, name, u64 metadata length, metadata, u64 hash, u32 segment count,
           per segment u64 offset (absolute in the file), u64 size, u64 stored size, ...
  texture  type guid c974cbcb-5f1c-49f6-9a32-2b5b6c92c2e8; its metadata ends with u32 width, u32 height, u32 depth,
           u8 mip count, u16, then the format as a length-prefixed string (DXT1, DXT5, BC4, BC5, ...)
  data     one LZ4 block per segment (stored -> size bytes): the mip chain, largest first.
Only the parts the plates need are read: texture name -> (file, format, size, mips, segment); index() caches the
names of every package under a few roots (headers only, so the 19 GB of packages cost seconds).
"""
import os
import pickle
import re
import struct

import numpy as np

TEX_TYPE = bytes.fromhex('cbcb74c91c5ff6499a322b5b6c92c2e8')
FORMATS = (b'DXT1', b'DXT3', b'DXT5', b'BC4', b'BC5', b'BC6H', b'BC7', b'A8R8G8B8', b'R8G8B8A8', b'L8', b'A8')
BLOCK = {'DXT1': 8, 'BC4': 8, 'DXT3': 16, 'DXT5': 16, 'BC5': 16, 'BC6H': 16, 'BC7': 16}
HERE = os.path.dirname(os.path.abspath(__file__))
CACHE = os.path.join(HERE, '.cache', 'tpac_index.pkl')
CACHE_FIELDS = 2   # a new field in an entry


def lz4_block(src, n_out):
    """Plain LZ4 block decompression (no frame)."""
    dst = bytearray()
    i, L = 0, len(src)
    while i < L:
        tok = src[i]; i += 1
        lit = tok >> 4
        if lit == 15:
            while True:
                b = src[i]; i += 1; lit += b
                if b != 255:
                    break
        dst += src[i:i + lit]; i += lit
        if i >= L or len(dst) >= n_out:
            break
        off = src[i] | (src[i + 1] << 8); i += 2
        ml = tok & 15
        if ml == 15:
            while True:
                b = src[i]; i += 1; ml += b
                if b != 255:
                    break
        ml += 4
        s = len(dst) - off
        if off >= ml:
            dst += dst[s:s + ml]
        else:
            for k in range(ml):
                dst.append(dst[s + k])
    if len(dst) != n_out:
        raise ValueError(f'lz4: {len(dst)} bytes, expected {n_out}')
    return bytes(dst)


def textures(path):
    """{name: dict(file, fmt, w, h, mips, segs=[(offset, size, stored)])} for one package (header only)."""
    with open(path, 'rb') as fh:
        head = fh.read(0x24)
        if head[:4] != b'TPAC':
            return {}
        n_assets, table = struct.unpack_from('<II', head, 0x18)
        tb = head + fh.read(table)
    out = {}
    p = 0x24
    while True:
        p = tb.find(TEX_TYPE, p)
        if p < 0:
            break
        try:
            nl = struct.unpack_from('<I', tb, p + 36)[0]
            if not 0 < nl < 256:
                raise ValueError
            name = tb[p + 40:p + 40 + nl].decode('ascii')
            q = p + 40 + nl
            ml = struct.unpack_from('<Q', tb, q)[0]
            if ml > len(tb):
                raise ValueError
            meta = tb[q + 8:q + 8 + ml]
            q += 8 + ml + 8
            ns = struct.unpack_from('<I', tb, q)[0]
            if not 0 < ns < 64 or len(meta) != ml:
                raise ValueError
            segs = [struct.unpack_from('<QQQ', tb, q + 4 + k * 64) for k in range(1)]
            m = None
            for f in FORMATS:
                k = meta.rfind(struct.pack('<I', len(f)) + f)
                if k >= 15 and (m is None or k > m[0]):
                    m = (k, f.decode())
            if m is None:
                raise ValueError
            k, fmt = m
            w, h, d = struct.unpack_from('<III', meta, k - 15)
            mips = meta[k - 3]
            out[name] = dict(file=path, fmt=fmt, w=w, h=h, depth=d, mips=mips, segs=segs, nseg=ns, for_terrain=b'for_terrain' in meta)
        except (ValueError, OverflowError, struct.error, UnicodeDecodeError):
            pass
        p += 16
    return out


def stamp(roots):
    """(path, size, mtime) of every .tpac under roots: what the index (and anything baked from it) depends on."""
    files = sorted(os.path.join(dp, f) for r in roots for dp, _, fs in os.walk(r) for f in fs if f.endswith('.tpac'))
    return [(f, os.path.getsize(f), int(os.path.getmtime(f))) for f in files]


def index(roots, refresh=False):
    """Texture name -> entry over every .tpac under roots (cached by file sizes and times)."""
    st = stamp(roots)
    files = [f for f, _, _ in st]
    if not refresh and os.path.exists(CACHE):
        with open(CACHE, 'rb') as fh:
            c = pickle.load(fh)
        if c['stamp'] == st and c.get('fields') == CACHE_FIELDS:
            return c['tex']
    tex = {}
    for f in files:
        for k, v in textures(f).items():
            tex.setdefault(k, v)
    os.makedirs(os.path.dirname(CACHE), exist_ok=True)
    with open(CACHE, 'wb') as fh:
        pickle.dump(dict(stamp=st, fields=CACHE_FIELDS, tex=tex), fh, protocol=pickle.HIGHEST_PROTOCOL)
    return tex


def mip_bytes(e, level=0):
    """(offset, length) of mip `level` inside the decompressed chain."""
    bs = BLOCK.get(e['fmt'])
    if bs is None:
        raise ValueError(f'tpac: format {e["fmt"]} not handled')
    off, w, h = 0, e['w'], e['h']
    for _ in range(level):
        off += max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * bs
        w, h = max(1, w // 2), max(1, h // 2)
    return off, max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * bs, w, h


def _chain_bytes(e):
    """Bytes of the whole mip chain, level 0 down to the last."""
    o, n, _, _ = mip_bytes(e, e['mips'] - 1)
    return o + n


def _dds(fmt, w, h, data):
    """A minimal DDS around raw block data, for Pillow's decoder."""
    four = {'DXT1': b'DXT1', 'DXT3': b'DXT3', 'DXT5': b'DXT5', 'BC4': b'ATI1', 'BC5': b'ATI2', 'BC7': b'DX10'}.get(fmt)
    pf = struct.pack('<II4s5I', 32, 4, four, 0, 0, 0, 0, 0)
    hdr = struct.pack('<7I', 124, 0x1 | 0x2 | 0x4 | 0x1000 | 0x80000, h, w, len(data), 0, 1) + b'\0' * 44 + pf + \
        struct.pack('<5I', 0x1000, 0, 0, 0, 0)
    if four == b'DX10':
        hdr += struct.pack('<5I', 98, 3, 0, 1, 0)   # DXGI_FORMAT_BC7_UNORM, 2D texture, array size 1
    return b'DDS ' + hdr + data


def read(e, level=0):
    """Decoded mip `level` of a texture as a uint8 array (h, w, 4) RGBA (BC4: (h, w) single channel)."""
    import io
    from PIL import Image
    off, size, stored = e['segs'][0]
    with open(e['file'], 'rb') as fh:
        fh.seek(off)
        raw = fh.read(stored)
    chain = lz4_block(raw, size) if stored != size else raw
    # A package may hold only the lower mips (War Sails' 4096 px ground: 699,064 bytes, the chain from 1024 px down; the
    # top levels stream from elsewhere): the stored chain starts at the level whose remaining chain is its size, and a
    # level above it is served from that one (the plates sample by UV, so any level's size works).
    first = 0
    while first < e['mips'] - 1 and mip_bytes(e, first)[0] + size < _chain_bytes(e):
        first += 1
    level = max(level, first)
    o, n, w, h = mip_bytes(e, level)
    o -= mip_bytes(e, first)[0]
    im = Image.open(io.BytesIO(_dds(e['fmt'], w, h, chain[o:o + n])))
    a = np.array(im)
    return a
