"""v1.5.5 (6ac88eb2) -> v1.5.6 (6ae08b96) port: find where each of our engine sites moved.

For every RVA literal in the mod's C# with original bytes next to it (Site Old arrays, (rva, "hex") tuples,
FooRva + FooBytes pairs), search the new DLL's mapped image near the old RVA for those bytes. Unique hits give a
delta; the deltas give a piecewise map that the bare RVAs (no bytes) are then read through.
Usage: python -I anchors.py <src dir> <new dll> <out tsv>
"""
import os, re, struct, sys, bisect

src, dll, out = sys.argv[1:4]
d = open(dll, 'rb').read()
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
img = bytes(img)

HEX = re.compile(r'0x([0-9A-Fa-f]{5,6})\b')
ARR = re.compile(r'\{([^{}]*?)\}')
STR = re.compile(r'"([0-9A-Fa-f ]{8,})"')


def arr_bytes(t):
    v = re.findall(r'0x([0-9A-Fa-f]{1,2})\b', t)
    return bytes(int(x, 16) for x in v) if v and len(v) * 5 >= len(t.strip().replace(' ', '')) * 0.6 else None


rows = []
for root, _, files in os.walk(src):
    for fn in files:
        if not fn.endswith('.cs'):
            continue
        path = os.path.join(root, fn)
        lines = open(path, encoding='utf-8', errors='replace').read().split('\n')
        text = '\n'.join(lines)
        names = {}  # FooRva = 0x..  -> rva ; FooBytes = {..}
        for m in re.finditer(r'(\w+?)(Rva|Site|Back)\s*=\s*0x([0-9A-Fa-f]{5,6})', text):
            names.setdefault(m.group(1), []).append(int(m.group(3), 16))
        for i, ln in enumerate(lines):
            if ln.strip().startswith('///') or ln.strip().startswith('//'):
                continue
            code = ln.split('//')[0]
            for m in HEX.finditer(code):
                rva = int(m.group(1), 16)
                if not (0x1000 <= rva < size):
                    continue
                tail = code[m.end():] + ' ' + ' '.join(lines[i + 1:i + 3])
                b = None
                sm = STR.search(code[m.end():m.end() + 80])
                if sm:
                    b = bytes.fromhex(sm.group(1).replace(' ', ''))
                else:
                    am = re.search(r'Old\s*=\s*new byte\[\]\s*\{([^}]*)\}', tail)
                    if am and tail.find('Old') < 120:
                        b = arr_bytes(am.group(1))
                rows.append([path[len(src) + 1:], i + 1, rva, b.hex() if b else ''])
        # FooRva + FooBytes pairs
        for m in re.finditer(r'(\w+?)Bytes\s*=\s*\{([^}]*)\}', text):
            b = arr_bytes(m.group(2))
            for rva in names.get(m.group(1), []):
                if b:
                    for r in rows:
                        if r[0] == path[len(src) + 1:] and r[2] == rva and not r[3]:
                            r[3] = b.hex()

# Anchors: unique hit of >= 5 bytes within +-0x4000.
W = 0x4000
for r in rows:
    r += ['', '']
    if len(r[3]) >= 10:
        b = bytes.fromhex(r[3])
        lo, hi = max(0, r[2] - W), min(size, r[2] + W + len(b))
        hits, k = [], img.find(b, lo, hi)
        while k >= 0:
            hits.append(k); k = img.find(b, k + 1, hi)
        if len(hits) == 1:
            r[4] = hits[0] - r[2]
        r[5] = len(hits)
anch = sorted({(r[2], r[4]) for r in rows if r[4] != ''})
keys = [a[0] for a in anch]
with open(out, 'w') as f:
    f.write('file\tline\told\tbytes\tdelta\thits\tnear_delta\n')
    for r in sorted(rows, key=lambda r: r[2]):
        j = bisect.bisect_right(keys, r[2]) - 1
        near = ''
        if anch:
            lo = anch[max(j, 0)]; hi = anch[min(j + 1, len(anch) - 1)]
            near = f'{lo[1]:+#x}' if lo[1] == hi[1] else f'{lo[1]:+#x}..{hi[1]:+#x}'
        dl = f'{r[4]:+#x}' if r[4] != '' else ''
        f.write(f'{r[0]}\t{r[1]}\t{r[2]:#x}\t{r[3][:24]}\t{dl}\t{r[5]}\t{near}\n')
print(len(rows), 'rva literals,', len({r[2] for r in rows}), 'distinct;', len(anch), 'anchors')
from collections import Counter
print(Counter(a[1] for a in anch).most_common(12))
