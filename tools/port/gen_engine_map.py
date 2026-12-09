"""Writes an engine address table for EngineMap (CalradiaWorldEngine/src/EngineMap.cs): canon = TaleWorlds.Native.dll
stamp 0x6ac88eb2 (v1.5.5.124170, the build every patch was written against) -> another build.

Input: a map pickle from funcmap.py (functions matched by identical normalised bodies; data address pairs from their
RIP-relative operands). Output: EngineMaps/<stamp>.bin, little-endian:
  magic 'CWEM', u32 version 1, u32 canon stamp, u32 target stamp, u32 target SizeOfImage,
  u32 nfunc, then nfunc x (u32 canon begin, u32 canon end, u32 target begin), sorted by canon begin;
  u32 ndata, then ndata x (u32 canon, u32 target), sorted by canon;
  version 2 adds: u32 nsite, then nsite x (u32 canon, u32 target): exact sites placed by hand or by find_sites_batch.py
  (functions whose body changed), checked before the function table.
Usage: python -I gen_engine_map.py <canon dll> <target dll> <map.pkl> <out .bin> [--sites a.tsv,b.tsv]
"""
import pickle, struct, sys


def header(path):
    d = open(path, 'rb').read(4096)
    pe = struct.unpack_from('<I', d, 0x3C)[0]
    return struct.unpack_from('<I', d, pe + 8)[0], struct.unpack_from('<I', d, pe + 24 + 56)[0]


canon, target, mp, out = sys.argv[1:5]
site_files = sys.argv[sys.argv.index('--sites') + 1].split(',') if '--sites' in sys.argv else []
cs, _ = header(canon)
ts, tsize = header(target)
if cs != 0x6ac88eb2:
    sys.exit(f'canon dll stamp {cs:#x}, expected 0x6ac88eb2')
m = pickle.load(open(mp, 'rb'))
ends = dict(m['of'])
funcs = sorted((b, ends[b], nb) for b, nb in m['fmap'].items())
data = sorted(m['data'].items())
sites = {}
for sf in site_files:
    for ln in open(sf):
        f = ln.split('#')[0].split()
        if len(f) >= 2:
            c, t = int(f[0], 16), int(f[1], 16)
            if sites.get(c, t) != t: sys.exit(f'{sf}: canon {c:#x} placed twice ({sites[c]:#x} / {t:#x})')
            sites[c] = t
sites = sorted(sites.items())
with open(out, 'wb') as f:
    f.write(b'CWEM' + struct.pack('<IIII', 2, cs, ts, tsize))
    f.write(struct.pack('<I', len(funcs)))
    for b, e, nb in funcs:
        f.write(struct.pack('<III', b, e, nb))
    f.write(struct.pack('<I', len(data)))
    for o, n in data:
        f.write(struct.pack('<II', o, n))
    f.write(struct.pack('<I', len(sites)))
    for o, n in sites:
        f.write(struct.pack('<II', o, n))
print(f'{out}: canon {cs:#x} -> {ts:#x} (SizeOfImage {tsize:#x}); {len(funcs)} functions, {len(data)} data addresses, {len(sites)} exact sites')
