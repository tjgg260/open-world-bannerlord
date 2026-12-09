"""Find a canon (v1.5.5) code site in another build when its function's body changed (the table can't place it).
Guess = the site + the delta of the nearest mapped function (map.pkl); then search the new image within +/-window of the
guess for the old bytes around the site: the longest exact context (bytes before + after the site) wins. Prints the
candidates with their context length, so a unique long match is a confident port; ties or short matches need a look.
Usage: python -I find_site.py <old dll> <new dll> <map.pkl> <canon rva hex>... [--window 0x8000]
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


args = [a for a in sys.argv[1:]]
window = 0x8000
if '--window' in args:
    i = args.index('--window'); window = int(args[i + 1], 16); del args[i:i + 2]
old, new, mp = image(args[0]), image(args[1]), pickle.load(open(args[2], 'rb'))
fb = sorted(mp['fmap'])
for h in args[3:]:
    rva = int(h, 16)
    j = bisect.bisect_left(fb, rva)
    near = [fb[k] for k in (j - 1, j) if 0 <= k < len(fb)]
    deltas = sorted({mp['fmap'][b] - b for b in near})
    best = []
    for dl in deltas:
        guess = rva + dl
        lo, hi = max(0, guess - window), min(len(new) - 64, guess + window)
        for pos in range(lo, hi):
            # context: how many bytes match going forward from the site and backward before it
            f = 0
            while f < 48 and new[pos + f] == old[rva + f]: f += 1
            if f < 4: continue
            b = 0
            while b < 48 and pos - b - 1 >= 0 and new[pos - b - 1] == old[rva - b - 1]: b += 1
            best.append((f + b, f, b, pos, dl))
    best = sorted(set(best), reverse=True)[:4]
    print(f'canon 0x{rva:x}: neighbour deltas {[hex(x) for x in deltas]}')
    for score, f, b, pos, dl in best:
        print(f'   -> 0x{pos:x}  context {score} (fwd {f}, back {b}); guess delta {dl:+#x}, off by {pos - rva - dl:+#x}')
