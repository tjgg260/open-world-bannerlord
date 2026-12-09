"""Batch port of exact sites that the function table can't place (their function's body changed): for each canon site,
search the new image near the neighbouring functions' delta for the longest exact byte context around it; accept only a
unique best match whose own bytes equal the expected bytes and whose context is >= --min (default 16), and whose margin
over the runner-up is >= 8. Writes accepted 'canon<TAB>new' lines (for gen_engine_map.py --sites) and prints the rest.
Input sites: a native_agentpool.txt ('site <rva> <off> <size> <old> <a> <d> <b> <hexbytes>') or a TSV 'rva<TAB>hexbytes'.
Usage: python -I find_sites_batch.py <old dll> <new dll> <map.pkl> <sites file> <out.tsv> [--min 16] [--window 0x10000]
"""
import sys, pickle, struct, bisect


def image(p):
    d = open(p, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3C)[0]
    nsec = struct.unpack_from('<H', d, pe + 6)[0]
    osz = struct.unpack_from('<H', d, pe + 20)[0]
    size = struct.unpack_from('<I', d, pe + 24 + 56)[0]
    img = bytearray(size)
    s = pe + 24 + osz
    for _ in range(nsec):
        vsz, va, rsz, raw = struct.unpack_from('<IIII', d, s + 8)
        img[va:va + min(vsz, rsz)] = d[raw:raw + min(vsz, rsz)]
        s += 40
    return bytes(img)


a = sys.argv[1:]
mn, window = 16, 0x10000
if '--min' in a: i = a.index('--min'); mn = int(a[i + 1]); del a[i:i + 2]
if '--window' in a: i = a.index('--window'); window = int(a[i + 1], 16); del a[i:i + 2]
old, new, mp = image(a[0]), image(a[1]), pickle.load(open(a[2], 'rb'))
of = mp['of']; fmap = mp['fmap']; begins = [b for b, e in of]; mapped = sorted(fmap)
sites = []
for ln in open(a[3]):
    f = ln.split(';')[0].split()
    if not f or f[0].startswith('#'): continue
    if f[0] == 'site': sites.append((int(f[1], 16), bytes.fromhex(f[8])))
    elif len(f) == 2 and all(c in '0123456789abcdefABCDEF' for c in f[0]): sites.append((int(f[0], 16), bytes.fromhex(f[1])))
todo = []
for rva, bs in sites:
    j = bisect.bisect_right(begins, rva) - 1
    if not (j >= 0 and of[j][0] <= rva < of[j][1] and of[j][0] in fmap): todo.append((rva, bs))
ok, bad = [], []
for rva, bs in todo:
    k = bisect.bisect_left(mapped, rva)
    deltas = sorted({fmap[mapped[x]] - mapped[x] for x in (k - 2, k - 1, k, k + 1) if 0 <= x < len(mapped)})
    cands = {}
    for dl in deltas:
        g = rva + dl
        lo, hi = max(64, g - window), min(len(new) - 64, g + window)
        p = new.find(bs, lo, hi)
        while p != -1:
            fw = 0
            while fw < 64 and new[p + fw] == old[rva + fw]: fw += 1
            bk = 0
            while bk < 64 and new[p - bk - 1] == old[rva - bk - 1]: bk += 1
            cands[p] = fw + bk
            p = new.find(bs, p + 1, hi)
    best = sorted(cands.items(), key=lambda x: -x[1])
    if best and best[0][1] >= mn and (len(best) == 1 or best[0][1] - best[1][1] >= 8):
        ok.append((rva, best[0][0], best[0][1]))
    else:
        bad.append((rva, best[:3]))
with open(a[4], 'w') as out:
    for rva, p, c in ok: out.write(f'{rva:x}\t{p:x}\n')
print(f'{len(sites)} sites, {len(todo)} not placed by the table: {len(ok)} found (unique, context >= {mn}), {len(bad)} not')
for rva, b in bad[:40]: print(f'  0x{rva:x}: ' + ', '.join(f'0x{p:x} ctx {c}' for p, c in b))
