"""Reader/writer for Bannerlord navmesh prefab files (NavMeshPrefabs/*.bin), NMG9 layout (reverse-engineered)."""
import struct

class NavMesh:
    def __init__(self):
        self.vertices = []   # (x, y, z)
        self.edges = []      # 6-tuple of i32: (a, vA, vB, b, c, d)
        self.faces = []      # dict(verts=[...], edges=[...], ints=(5 i32), flag=u8)
        self.trailer = b''   # raw bytes after the face table (still being decoded)

def read(data: bytes, prefixed: bool = True) -> NavMesh:
    """prefixed: NavMeshPrefabs file (u32 size first); False for a raw body, e.g. a decompressed scene navmesh."""
    base = 4 if prefixed else 0
    magic = data[base:base + 4]
    if magic not in (b'NMG7', b'NMG8', b'NMG9'): raise ValueError('unsupported version %r' % magic)
    if prefixed and struct.unpack_from('<I', data, 0)[0] != len(data) - 4: raise ValueError('size mismatch')
    ew = 6 if magic == b'NMG9' else 5
    flagged = magic != b'NMG7'   # NMG7 (older house interiors): NMG8 without the per-face flag byte
    m = NavMesh(); m.version = magic; o = base + 4
    nv, = struct.unpack_from('<I', data, o); o += 4
    m.vertices = [struct.unpack_from('<3f', data, o + 12 * i) for i in range(nv)]; o += 12 * nv
    ne, = struct.unpack_from('<I', data, o); o += 4
    m.edges = [struct.unpack_from('<%di' % ew, data, o + 4 * ew * i) for i in range(ne)]; o += 4 * ew * ne
    nf, = struct.unpack_from('<I', data, o); o += 4
    for _ in range(nf):
        n, = struct.unpack_from('<i', data, o); o += 4
        if not 3 <= n <= 64: raise ValueError('bad corner count %d at %d' % (n, o))
        verts = list(struct.unpack_from('<%di' % n, data, o)); o += 4 * n
        edges = list(struct.unpack_from('<%di' % n, data, o)); o += 4 * n
        ints = struct.unpack_from('<5i', data, o); o += 20
        flag = data[o] if flagged else 0; o += 1 if flagged else 0
        m.faces.append(dict(verts=verts, edges=edges, ints=ints, flag=flag))
    m.trailer = data[o:]
    return m

def write(m: NavMesh, version: bytes = b'NMG9', prefixed: bool = True) -> bytes:
    """NavMeshPrefabs file (NMG9, size-prefixed) by default. version=b'NMG8', prefixed=False gives the raw body used
    inside scene navmesh.bin (edges are 5 ints in NMG8, 6 in NMG9)."""
    if hasattr(m, 'to_bytes'):   # grid_mesh.GridMesh: the builder's grid held in arrays (same bytes)
        return m.to_bytes(version, prefixed)
    ew = 6 if version == b'NMG9' else 5
    out = bytearray(version)
    out += struct.pack('<I', len(m.vertices)); [out.extend(struct.pack('<3f', *v)) for v in m.vertices]
    out += struct.pack('<I', len(m.edges)); [out.extend(struct.pack('<%di' % ew, *(tuple(e[:ew]) + (0,) * (ew - len(e))))) for e in m.edges]
    out += struct.pack('<I', len(m.faces))
    for f in m.faces:
        n = len(f['verts'])
        out += struct.pack('<i', n) + struct.pack('<%di' % n, *f['verts']) + struct.pack('<%di' % n, *f['edges'])
        out += struct.pack('<5i', *f['ints']) + bytes([f['flag']])
    out += m.trailer
    return struct.pack('<I', len(out)) + bytes(out) if prefixed else bytes(out)
