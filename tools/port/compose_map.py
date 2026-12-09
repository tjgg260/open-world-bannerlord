"""Chain engine address tables: canon (v1.5.5, 0x6ac88eb2) -> build A (an EngineMaps/<A>.bin plus A's hand overrides in
EngineMap.cs) and A -> build B (a funcmap.py pickle of A's DLL vs B's DLL) give canon -> B, without the canon DLL.

- functions: a canon function maps to B when its A body is identical in B (funcmap matched A's begin);
- data: each canon pair (c, a) goes to (c, b) when a is an exact A->B operand pair or lies between two pairs with the
  same delta (the rule EngineMap.Rva uses);
- exact sites (A's .bin sites + A's overrides in EngineMap.cs): a site inside a matched A function moves with it; else
  the longest unique byte context around it in B within +/-window of the nearest matched delta (>= --min-context
  bytes); else it is listed as needing RE (written to <out>.unplaced.tsv).
Output: EngineMaps/<B>.bin (version 2: the composed sites are its exact sites) and a report.
Usage: python -I compose_map.py <A .bin> <EngineMap.cs> <A dll> <B dll> <A->B map.pkl> <out .bin> [<mod src dir>]
       [--sites extra.tsv,...] [--window 0x8000] [--min-context 24]
"""
import bisect, pickle, re, struct, sys

args = sys.argv[1:]
def opt(name, default):
    if name in args:
        i = args.index(name); v = args[i + 1]; del args[i:i + 2]; return v
    return default
extra_sites = opt('--sites', '')
window = int(opt('--window', '0x8000'), 16)
min_ctx = int(opt('--min-context', '24'))
abin, enginemap_cs, adll, bdll, mpk, out = args[:6]


def image(p):
    d = open(p, 'rb').read()
    pe = struct.unpack_from('<I', d, 0x3C)[0]
    nsec = struct.unpack_from('<H', d, pe + 6)[0]
    osz = struct.unpack_from('<H', d, pe + 20)[0]
    stamp = struct.unpack_from('<I', d, pe + 8)[0]
    size = struct.unpack_from('<I', d, pe + 24 + 56)[0]
    img = bytearray(size)
    s = pe + 24 + osz
    for _ in range(nsec):
        vsz, va, rsz, raw = struct.unpack_from('<IIII', d, s + 8)
        img[va:va + min(vsz, rsz)] = d[raw:raw + min(vsz, rsz)]
        s += 40
    return bytes(img), stamp, size


# --- A table
r = open(abin, 'rb').read()
magic, ver, canon, astamp, asize = struct.unpack_from('<4sIIII', r, 0)
assert magic == b'CWEM' and canon == 0x6ac88eb2, 'bad A table'
o = 20
nf, = struct.unpack_from('<I', r, o); o += 4
afuncs = [struct.unpack_from('<III', r, o + 12 * i) for i in range(nf)]; o += 12 * nf
nd, = struct.unpack_from('<I', r, o); o += 4
adata = [struct.unpack_from('<II', r, o + 8 * i) for i in range(nd)]; o += 8 * nd
asites = {}
if ver >= 2:
    ns, = struct.unpack_from('<I', r, o); o += 4
    for i in range(ns):
        c, t = struct.unpack_from('<ii', r, o + 8 * i); asites[c] = t
# A's hand overrides (they win over the .bin sites, as in EngineMap.Read)
src = open(enginemap_cs, encoding='utf-8').read()
m = re.search(r'if \(stamp == 0x%08x\)\s*\{(.*?)\n            \}' % astamp, src, re.S)
over = {}
if m:
    for c, t in re.findall(r'd\[0x([0-9A-Fa-f]+)\]\s*=\s*0x([0-9A-Fa-f]+);', m.group(1)):
        over[int(c, 16)] = int(t, 16)
asites.update(over)
print(f'A {astamp:08x}: {nf} functions, {nd} data, {len(asites)} exact sites ({len(over)} from EngineMap.cs overrides)')

# --- A -> B
ai, s1, z1 = image(adll)
bi, bstamp, bsize = image(bdll)
assert s1 == astamp and z1 == asize, f'A dll is {s1:08x}/{z1:x}, table is for {astamp:08x}/{asize:x}'
mp = pickle.load(open(mpk, 'rb'))
of, fmap, dmap = mp['of'], mp['fmap'], mp['data']
obeg = [b for b, e in of]
mkeys = sorted(fmap)
dkeys = sorted(dmap)
print(f'B {bstamp:08x}/{bsize:x}; A->B: {len(fmap)} of {len(of)} functions, {len(dmap)} data pairs')


def a_func(a):
    j = bisect.bisect_right(obeg, a) - 1
    return of[j] if j >= 0 and of[j][0] <= a < of[j][1] else None


def a_to_b_code(a):
    f = a_func(a)
    if f and f[0] in fmap:
        return fmap[f[0]] + (a - f[0])
    return None


def a_to_b_data(a):
    if a in dmap: return dmap[a]
    j = bisect.bisect_left(dkeys, a)
    if 0 < j < len(dkeys):
        lo, hi = dkeys[j - 1], dkeys[j]
        if dmap[lo] - lo == dmap[hi] - hi and hi - lo < 0x10000:
            return a + dmap[lo] - lo
    return None


def near_delta(a):
    j = bisect.bisect_right(mkeys, a) - 1
    ds = [fmap[mkeys[k]] - mkeys[k] for k in (j, j + 1) if 0 <= k < len(mkeys)]
    return ds[0] if ds else 0


def by_context(a):
    """Longest exact byte context (before + after the site) unique within the window around the guess."""
    g = a + near_delta(a)
    lo, hi = max(0, g - window), min(len(bi), g + window)
    best = []
    for before in (48, 32, 24, 16, 8, 0):
        for after in (48, 32, 24, 16, 8):
            if before + after < min_ctx: continue
            pat = ai[a - before:a + after]
            hits, k = [], bi.find(pat, lo, hi)
            while k >= 0 and len(hits) < 2:
                hits.append(k + before); k = bi.find(pat, k + 1, hi)
            if len(hits) == 1:
                best.append((before + after, hits[0]))
    if not best: return None, 0
    best.sort(reverse=True)
    tops = {h for n, h in best if n == best[0][0]}
    return (best[0][1], best[0][0]) if len(tops) == 1 else (None, 0)


# --- compose
funcs = []
lost_funcs = 0
for cb, ce, ab in afuncs:
    nb = fmap.get(ab)
    if nb is not None: funcs.append((cb, ce, nb))
    else: lost_funcs += 1
data, lost_data = [], 0
for c, a in adata:
    b = a_to_b_data(a)
    if b is not None: data.append((c, b))
    else: lost_data += 1
sites, unplaced, how = {}, [], {'function': 0, 'context': 0, 'data': 0}
for c, a in sorted(asites.items()):
    b = a_to_b_code(a)
    if b is not None:
        sites[c] = b; how['function'] += 1; continue
    b = a_to_b_data(a) if not a_func(a) and a in dmap else None
    if b is not None:
        sites[c] = b; how['data'] += 1; continue
    b, n = by_context(a)
    if b is not None:
        sites[c] = b; how['context'] += 1; continue
    unplaced.append((c, a))
for sf in [x for x in extra_sites.split(',') if x]:
    for ln in open(sf):
        f = ln.split('#')[0].split()
        if len(f) >= 2:
            c, t = int(f[0], 16), int(f[1], 16)
            sites[c] = t
            unplaced = [u for u in unplaced if u[0] != c]


def rva(c, fb, fe, fn, dc, dt, ov, strict=False):
    """EngineMap.Rva in Python. strict: no same-delta interpolation, which EngineMap also applies to code addresses
    (RIP operands that point into .text are data pairs too), so a code literal in a changed function can come out
    plausible but unchecked."""
    if c in ov: return ov[c]
    i = bisect.bisect_right(fb, c) - 1
    if i >= 0 and c < fe[i]: return fn[i] + (c - fb[i])
    if i >= 0 and fe[i] <= c < fe[i] + 16: return None
    d = bisect.bisect_left(dc, c)
    if d < len(dc) and dc[d] == c: return dt[d]
    if strict: return None
    if 0 < d < len(dc):
        below, above = dt[d - 1] - dc[d - 1], dt[d] - dc[d]
        if below == above and dc[d] - dc[d - 1] < 0x10000: return c + below
    return None


# --- the mod's own literals (--src): every one A resolves must resolve in B; try byte context for the rest
src_dir = args[6] if len(args) > 6 else ''
literal_report = []
if src_dir:
    import os
    lits = {}
    for root, _, files in os.walk(src_dir):
        for fn_ in files:
            if not fn_.endswith('.cs') or fn_ == 'EngineMap.cs': continue   # its overrides' right sides are build RVAs
            p = os.path.join(root, fn_)
            for ln_no, ln in enumerate(open(p, encoding='utf-8', errors='replace'), 1):
                code = ln.split('//')[0]
                for h in re.findall(r'\b0x([0-9A-Fa-f]{5,6})\b', code):
                    v = int(h, 16)
                    if 0x1000 <= v < 0xF00000:
                        lits.setdefault(v, f'{os.path.relpath(p, src_dir)}:{ln_no}')
    A = ([x[0] for x in afuncs], [x[1] for x in afuncs], [x[2] for x in afuncs],
         [x[0] for x in adata], [x[1] for x in adata], asites)
    fs = sorted(funcs); ds = sorted(data)
    for v, where in sorted(lits.items()):
        a = rva(v, *A)
        if a is None: continue   # not an engine address A knows (or a struct offset): nothing to keep
        B = ([x[0] for x in fs], [x[1] for x in fs], [x[2] for x in fs], [x[0] for x in ds], [x[1] for x in ds], sites)
        if rva(v, *B, strict=True) is not None: continue
        loose = rva(v, *B)
        in_code = a_func(a) is not None or any(n == '.text' and va <= a < va + vs for n, va, vs in mp['osecs'])
        b = a_to_b_code(a)
        if b is None and a in dmap: b = dmap[a]
        state = 'placed'
        if b is None and loose is not None and (not in_code or ai[a:a + 12] == bi[loose:loose + 12]):
            b, state = loose, 'interpolated, bytes agree' if in_code else 'interpolated (data)'
        if b is None: b, _ = by_context(a)
        if b is not None:
            sites[v] = b; how['context'] += 1; literal_report.append(f'{v:x}\t{a:x}\t{b:x}\t{state}\t{where}')
        else:
            literal_report.append(f'{v:x}\t{a:x}\t-\tNEEDS RE\t{where}')
            unplaced.append((v, a))
    with open(out + '.literals.tsv', 'w', newline='\n') as f:
        f.write('# canon\tA\tB\tstate\tfirst use\n' + '\n'.join(literal_report) + '\n')
    print(f'mod literals: {len(lits)} hex literals scanned; {len(literal_report)} lost by the tables, '
          f'{sum("NEEDS RE" in x for x in literal_report)} still need RE (see {out}.literals.tsv)')
print(f'functions {len(funcs)} kept, {lost_funcs} lost (body changed A->B); data {len(data)} kept, {lost_data} lost')
print(f'exact sites {len(sites)} placed (by function {how["function"]}, data {how["data"]}, byte context {how["context"]}); '
      f'{len(unplaced)} need RE')
with open(out + '.unplaced.tsv', 'w', newline='\n') as f:
    f.write('# canon\tA (%08x)\tguess B (%08x)\n' % (astamp, bstamp))
    for c, a in unplaced:
        f.write(f'{c:x}\t{a:x}\t{a + near_delta(a):x}\n')
# The bytes right after an exact site move with it: patches compute canon Site + 4 / + 5 / + 8 (a displacement, the next
# instruction for a rel32), and without this those resolve only by data-pair interpolation (unchecked; on 6aeb01c6 it
# was off by up to 0x10 inside FloraStream's rebuilt function, where no code used it). The nearest preceding site wins.
explicit = dict(sites)
fills = {}
for c, t in sorted(explicit.items()):
    for k in range(1, 16):
        if c + k in explicit: break
        fills[c + k] = t + k
fs_, fe_ = [x[0] for x in sorted(funcs)], [x[1] for x in sorted(funcs)]
nfill = 0
for c, t in fills.items():
    i = bisect.bisect_right(fs_, c) - 1
    if i >= 0 and c < fe_[i]: continue   # inside a matched function: the table already places it
    sites[c] = t; nfill += 1
print(f'site+1..15 fills: {nfill}')
funcs.sort(); data.sort()
with open(out, 'wb') as f:
    f.write(b'CWEM' + struct.pack('<IIII', 2, canon, bstamp, bsize))
    f.write(struct.pack('<I', len(funcs)))
    for x in funcs: f.write(struct.pack('<III', *x))
    f.write(struct.pack('<I', len(data)))
    for x in data: f.write(struct.pack('<II', *x))
    f.write(struct.pack('<I', len(sites)))
    for c, t in sorted(sites.items()): f.write(struct.pack('<II', c, t))
print(f'{out}: canon {canon:#x} -> {bstamp:#x} (SizeOfImage {bsize:#x})')
