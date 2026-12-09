"""Reader for native Bannerlord scene terrain (SceneObj/<scene>/terrain.bin), reverse-engineered.

File: 'ZGR6' 'RTRN' u32 version(2), then a chunk directory of 20-byte entries until the first non-alpha tag:
      char[4] tag, u32 chunkVersion(1), u32 offset, u32 packedSize, u32 unpackedSize
      Tags seen: MIDX (index image), HGHT (heights), NRML (normals), WGHT (layer weights), PHYM (physics materials).
Chunk (MIDX): the RNM-style 40-byte header (u32 3, 0, unpacked, 0, packed, 0, 16 bytes junk) + LZ4 block data.
Chunk (per-node: HGHT/NRML/WGHT/PHYM): u32 offset[nodeCount] into the unpacked data, then the 40-byte header + LZ4
      data; packedSize counts header + data (the offset table is extra). Per-node payloads:
      HGHT  u32 len + PNG, 65x65 16-bit greyscale (heights quantised over the scene's min/max height)
      NRML  u32 len + PNG, 65x65 RGBA
      WGHT  u32 layerCount, then per layer: u32 len + PNG
      PHYM  fixed-size raw block

Older scenes (v1.5.x villages etc.) use 'ZGR5' or 'ZGR4', read into the same structures (version 5/4, per-node
HGHT/NRML/WGHT/PHYM payloads as above, plus GLOB for ZGR5's whole-scene images):
      'ZGR5'|'ZGR4', u64 nodeOffset[16][16] indexed [x][y] (offsets into the unpacked stream; 0 = no node, except
      ZGR4's node (0, 0) at offset 0), u32 packedSize, then the 40-byte header (packedSize again at +16) + ONE LZ4
      block for everything (data at byte 2096).
      Unpacked stream: ZGR5 only: u32 1|2, 4 x (u32 len + PNG) of the whole scene (nx*256 x ny*256). Then per node at
      its offset (V may differ between the nodes of one ZGR4 file, e.g. 65 and 257):
        PHYM-like raw block, V = node verts: 4 x (u32 plane, u32 V*V, u8[V*V]) + (u32 V*V, u8[V*V]) = 5*V*V + 36 bytes
        HGHT  u32 len + PNG, V x V 16-bit greyscale (V = 5..513; 257 for most villages)
        WGHT  16 slots, each u32 0 or u32 1 + u32 len + PNG (8-bit greyscale) -- the same as ZGR6 WGHT
        NRML  u32 len + PNG, V x V RGBA
"""
import io, struct, sys, os

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rnm  # noqa: E402


def _read_zgr45(b, node_count):
    zgr = int(b[3:4])
    offs = struct.unpack_from('<256Q', b, 4)
    used = [i for i, o in enumerate(offs) if o or i == 0]
    nx, ny = max(i // 16 for i in used) + 1, max(i % 16 for i in used) + 1
    if nx * ny != node_count or len(used) != node_count:
        raise ValueError(f'ZGR{zgr} node table {nx}x{ny} ({len(used)} nodes), expected {node_count}')
    hdr = struct.unpack_from('<6I', b, 2056)
    data = rnm.lz4_block_decompress(b[2096:2056 + hdr[4]], hdr[2])
    if len(data) != hdr[2]:
        raise ValueError(f'ZGR{zgr} decompressed {len(data)} bytes, header says {hdr[2]}')
    o, glob = 4, []
    for _ in range(4 if zgr == 5 else 0):
        n = struct.unpack_from('<I', data, o)[0]
        glob.append(data[o:o + 4 + n])
        o += 4 + n
    chunks = {t: [] for t in ('PHYM', 'HGHT', 'WGHT', 'NRML')}
    for y in range(ny):
        for x in range(nx):
            o = start = offs[x * 16 + y]
            vv = struct.unpack_from('<I', data, o + 4)[0]
            o += 5 * vv + 36
            chunks['PHYM'].append(data[start:o])
            n = struct.unpack_from('<I', data, o)[0]
            chunks['HGHT'].append(data[o:o + 4 + n])
            o += 4 + n
            w0 = o
            for _ in range(16):
                flag = struct.unpack_from('<I', data, o)[0]
                o += 4
                if flag:
                    o += 4 + struct.unpack_from('<I', data, o)[0]
            chunks['WGHT'].append(data[w0:o])
            n = struct.unpack_from('<I', data, o)[0]
            chunks['NRML'].append(data[o:o + 4 + n])
            if data[o + 4:o + 8] != b'\x89PNG':
                raise ValueError(f'ZGR{zgr} node ({x}, {y}): no normal map after 16 weight slots')
    out = {'version': zgr, 'chunks': {'GLOB': {'version': 1, 'images': glob}}}
    for tag, nodes in chunks.items():
        out['chunks'][tag] = {'version': 1, 'nodes': nodes, 'unpacked': sum(map(len, nodes)), 'raw_len': len(data)}
    return out


def read(path, node_count):
    """-> {'version', 'chunks': {tag: {'nodes': [payload per node, y-major (y * nx + x)]...}}} for ZGR6, ZGR5 or ZGR4."""
    b = open(path, 'rb').read()
    if b[:4] in (b'ZGR5', b'ZGR4'):
        return _read_zgr45(b, node_count)
    if b[:8] != b'ZGR6RTRN':
        raise ValueError('not a terrain.bin')
    version = struct.unpack_from('<I', b, 8)[0]
    o, chunks = 12, {}
    while b[o:o + 4].isalpha():
        tag = b[o:o + 4].decode()
        cver, off, packed, unpacked = struct.unpack_from('<4I', b, o + 4)
        chunks[tag] = (cver, off, packed, unpacked)
        o += 20
    out = {'version': version, 'chunks': {}}
    for tag, (cver, off, packed, unpacked) in chunks.items():
        if tag == 'MIDX':
            hdr = struct.unpack_from('<6I', b, off)
            data = rnm.lz4_block_decompress(b[off + 40:off + packed], hdr[2])
            out['chunks'][tag] = {'version': cver, 'data': data}
            continue
        table = list(struct.unpack_from('<%dI' % node_count, b, off))
        base = off + 4 * node_count
        hdr = struct.unpack_from('<6I', b, base)
        data = rnm.lz4_block_decompress(b[base + 40:base + packed], hdr[2])
        ends = table[1:] + [len(data)]
        out['chunks'][tag] = {'version': cver, 'nodes': [data[table[i]:ends[i]] for i in range(node_count)],
                              'unpacked': unpacked, 'raw_len': len(data)}
    return out


def lz4_literal_block(data: bytes) -> bytes:
    """A valid LZ4 block holding `data` as one literal-only sequence (no compression, always decodable)."""
    n = len(data)
    out = bytearray()
    if n < 15:
        out.append(n << 4)
    else:
        out.append(0xF0)
        rest = n - 15
        while rest >= 255:
            out.append(255)
            rest -= 255
        out.append(rest)
    out += data
    return bytes(out)


def _packed(data: bytes) -> bytes:
    """40-byte RNM-style header (3, 0, unpacked, 0, packed, 0, 16 zero bytes) + LZ4 literal block."""
    body = lz4_literal_block(data)
    packed = 40 + len(body)
    return struct.pack('<6I', 3, 0, len(data), 0, packed, 0) + bytes(16) + body


def write(path, version, chunks, order=('MIDX', 'HGHT', 'NRML', 'WGHT', 'PHYM')):
    """chunks: tag -> {'version', 'data'} (MIDX) or {'version', 'nodes': [bytes]} (per-node chunks)."""
    tags = [t for t in order if t in chunks]
    header_len = 12 + 20 * len(tags)
    blobs, entries = [], []
    offset = header_len
    for t in tags:
        c = chunks[t]
        if 'nodes' in c:
            table, pos = [], 0
            for nd in c['nodes']:
                table.append(pos)
                pos += len(nd)
            raw = b''.join(c['nodes'])
            p = _packed(raw)
            blob = struct.pack('<%dI' % len(table), *table) + p
            entries.append((t, c.get('version', 1), offset, len(p), len(raw)))
        else:
            raw = c['data']
            blob = _packed(raw)
            entries.append((t, c.get('version', 1), offset, len(blob), len(raw)))
        blobs.append(blob)
        offset += len(blob)
    out = bytearray(b'ZGR6RTRN') + struct.pack('<I', version)
    for t, v, off, packed, unpacked in entries:
        out += t.encode() + struct.pack('<4I', v, off, packed, unpacked)
    for blob in blobs:
        out += blob
    with open(path, 'wb') as f:
        f.write(out)


def node_pngs(block):
    """HGHT/NRML node payload -> PIL image."""
    from PIL import Image
    n = struct.unpack_from('<I', block, 0)[0]
    return Image.open(io.BytesIO(block[4:4 + n]))


def weight_layers(block):
    from PIL import Image
    count = struct.unpack_from('<I', block, 0)[0]
    o, layers = 4, []
    for _ in range(count):
        n = struct.unpack_from('<I', block, o)[0]
        layers.append(Image.open(io.BytesIO(block[o + 4:o + 4 + n])))
        o += 4 + n
    return layers, block[o:]
