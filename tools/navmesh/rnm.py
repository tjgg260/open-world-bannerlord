"""Reader for scene navmeshes (SceneObj/<scene>/navmesh.bin): an 'RNM1' container holding an LZ4-block-compressed
NMG navmesh.

Header (little endian, 0x30 bytes): char[4] 'RNM1', u32 compressedSize (= fileSize - 8), u32 3, u32 0,
u32 uncompressedSize, u32 0, u32 compressedSize, u32 0, 16 bytes (runtime pointer junk). LZ4 block data follows at 0x30.

Usage: python -I rnm.py <navmesh.bin> [out.nmg]   -> prints the decoded NMG header, optionally writes the raw NMG.
"""
import struct, sys


def lz4_block_decompress(src: bytes, out_size: int) -> bytes:
    dst = bytearray()
    i, n = 0, len(src)
    while i < n and len(dst) < out_size:
        token = src[i]; i += 1
        lit = token >> 4
        if lit == 15:
            while True:
                b = src[i]; i += 1
                lit += b
                if b != 255:
                    break
        dst += src[i:i + lit]; i += lit
        if i >= n or len(dst) >= out_size:
            break
        offset = src[i] | (src[i + 1] << 8); i += 2
        mlen = token & 15
        if mlen == 15:
            while True:
                b = src[i]; i += 1
                mlen += b
                if b != 255:
                    break
        mlen += 4
        start = len(dst) - offset
        if offset >= mlen:
            dst += dst[start:start + mlen]
        else:
            for k in range(mlen):
                dst.append(dst[start + k])
    return bytes(dst)


def read(path: str) -> bytes:
    b = open(path, 'rb').read()
    magic, csize, _, _, usize = struct.unpack_from('<4sIIII', b, 0)
    if magic != b'RNM1':
        raise ValueError('not an RNM1 file')
    data = lz4_block_decompress(b[0x30:], usize)
    if len(data) != usize:
        raise ValueError(f'decompressed {len(data)} bytes, header says {usize}')
    return data


def write(path: str, body: bytes):
    """Scene navmesh.bin: 'RNM1', u32 (fileSize - 8), then the 40-byte header + LZ4 block (literal-only encoding)."""
    import terrain_bin
    packed = terrain_bin._packed(body)
    with open(path, 'wb') as f:
        f.write(b'RNM1' + struct.pack('<I', len(packed)) + packed)


if __name__ == '__main__':
    raw = read(sys.argv[1])
    print('decompressed', len(raw), 'bytes, magic', raw[:4], 'first u32s', struct.unpack_from('<5I', raw, 4))
    if len(sys.argv) > 2:
        open(sys.argv[2], 'wb').write(raw)
