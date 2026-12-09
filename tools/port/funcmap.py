"""Old (6ac88eb2) -> new (6ae08b96) TaleWorlds.Native.dll address map.

Functions come from each image's .pdata (merged by begin RVA). Each function's bytes are normalised with capstone:
call/jmp rel32 targets and RIP-relative operands are masked (they move with the layout), everything else is kept.
Identical normalised bodies map old -> new (unique hash first, then ties resolved by the neighbours' delta).
Data: for every matched function, its RIP-relative operands give old -> new data address pairs, merged into a
piecewise map per section.
Usage: python -I funcmap.py <old dll> <new dll> <out pickle>
"""
import pickle, struct, sys, hashlib, bisect
from collections import defaultdict, Counter
import capstone

def load(p):
    d = open(p, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3C)[0]
    nsec = struct.unpack_from('<H', d, pe + 6)[0]
    osz = struct.unpack_from('<H', d, pe + 20)[0]
    size = struct.unpack_from('<I', d, pe + 24 + 56)[0]
    img = bytearray(size); secs = []
    s = pe + 24 + osz
    for _ in range(nsec):
        name = d[s:s + 8].rstrip(b'\0').decode()
        vsz, va, rsz, raw = struct.unpack_from('<IIII', d, s + 8)
        img[va:va + min(vsz, rsz)] = d[raw:raw + min(vsz, rsz)]
        secs.append((name, va, vsz)); s += 40
    img = bytes(img)
    pdata = next(x for x in secs if x[0] == '.pdata')
    funcs = {}
    for k in range(pdata[1], pdata[1] + pdata[2] - 11, 12):
        b, e, u = struct.unpack_from('<III', img, k)
        if b and e > b:
            funcs[b] = max(funcs.get(b, 0), e)
    # merge chained/funclet entries: keep each begin with its end
    return img, secs, sorted(funcs.items())

md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.detail = True

def norm(img, b, e):
    h = hashlib.blake2b(digest_size=12); rips = []
    off = b
    for ins in md.disasm(img[b:e], b):
        raw = bytes(ins.bytes)
        masked = False
        if ins.id in (capstone.x86.X86_INS_CALL, capstone.x86.X86_INS_JMP) and raw[0] in (0xE8, 0xE9):
            h.update(raw[:1] + b'R'); masked = True
            rips.append((ins.address - b, 'rel', ins.operands[0].imm))
        else:
            for op in ins.operands:
                if op.type == capstone.x86.X86_OP_MEM and op.mem.base == capstone.x86.X86_REG_RIP:
                    tgt = ins.address + ins.size + op.mem.disp
                    h.update(ins.mnemonic.encode() + b'|rip|' + str(ins.size).encode()); masked = True
                    rips.append((ins.address - b, 'rip', tgt)); break
        if not masked:
            h.update(raw)
        off = ins.address + ins.size
    h.update(b'end%d' % (e - b))
    return h.hexdigest(), rips, off - b

oldp, newp, out = sys.argv[1:4]
oi, osecs, of = load(oldp)
ni, nsecs, nf = load(newp)
print('functions old', len(of), 'new', len(nf))
oh = {}; nh = defaultdict(list); orips = {}; nrips = {}
for b, e in of:
    oh[b], orips[b], _ = norm(oi, b, e)
for b, e in nf:
    k, nrips[b], _ = norm(ni, b, e); nh[k].append(b)
fmap = {}
for b, e in of:
    c = nh.get(oh[b], [])
    if len(c) == 1:
        fmap[b] = c[0]
# ties: same hash in several places -> the candidate matching the nearest unique neighbour's delta
ok = sorted(fmap)
for b, e in of:
    if b in fmap: continue
    c = nh.get(oh[b], [])
    if len(c) > 1:
        j = bisect.bisect_left(ok, b)
        ds = [fmap[ok[x]] - ok[x] for x in (j - 1, j) if 0 <= x < len(ok)]
        for dlt in ds:
            if b + dlt in c:
                fmap[b] = b + dlt; break
print('mapped functions', len(fmap), 'of', len(of))
# data pairs from rip operands of mapped functions
pairs = Counter()
for b, nb in fmap.items():
    for (o1, k1, t1), (o2, k2, t2) in zip(orips[b], nrips[nb]):
        if o1 == o2 and k1 == k2:
            pairs[(t1, t2)] += 1
dmap = defaultdict(Counter)
for (t1, t2), n in pairs.items():
    dmap[t1][t2] += n
data = {t1: c.most_common(1)[0][0] for t1, c in dmap.items()}
print('address pairs from operands', len(data))
pickle.dump({'of': of, 'nf': nf, 'fmap': fmap, 'data': data, 'osecs': osecs, 'nsecs': nsecs}, open(out, 'wb'))
dc = Counter(nb - b for b, nb in fmap.items())
print('function deltas', dc.most_common(10))
