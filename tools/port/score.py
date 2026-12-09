"""Score main's engine RVA literals (anchors.tsv 'old' column) against map.pkl (v1.5.5 -> 0x6aeb01c6):
- code RVA inside a mapped function: new = mapped begin + offset (clean if the function body hashed identical);
- code RVA in an unmapped function: needs RE;
- data RVA: exact operand pair, else nearest pair's delta in the same section (piecewise, 'near');
- anything else (not in a section, header range): not an engine address.
Where anchors.py found the bytes (delta + hits 1), check the function map agrees. Usage: score.py <map.pkl> <anchors.tsv>"""
import pickle, sys, csv, bisect
from collections import Counter
m = pickle.load(open(sys.argv[1], 'rb'))
of = m['of']; fmap = m['fmap']; data = m['data']; osecs = m['osecs']
begins = [b for b, e in of]
dkeys = sorted(data)
rows = list(csv.DictReader(open(sys.argv[2], encoding='utf-8'), delimiter='\t'))
seen = {}
for r in rows:
    seen.setdefault(int(r['old'], 16), []).append(r)
def sec(rva):
    for n, va, vsz in osecs:
        if va <= rva < va + vsz: return n
    return None
cat = Counter(); agree = Counter(); unmapped = []
for rva, rs in sorted(seen.items()):
    s = sec(rva)
    anchor = next((r for r in rs if r['delta'] and r['hits'] == '1'), None)
    if s == '.text':
        j = bisect.bisect_right(begins, rva) - 1
        if j >= 0 and of[j][0] <= rva < of[j][1]:
            b = of[j][0]
            if b in fmap:
                cat['code: function mapped (body identical)'] += 1
                if anchor:
                    agree['agrees' if fmap[b] - b == int(anchor['delta'], 16) else 'DISAGREES'] += 1
            else:
                cat['code: function changed / unmatched (needs RE)'] += 1
                unmapped.append((rva, rs[0]['file'], rs[0]['line']))
        else:
            cat['code: outside any .pdata function (leaf/padding; needs a look)'] += 1
            unmapped.append((rva, rs[0]['file'], rs[0]['line']))
    elif s in ('.rdata', '.data'):
        if rva in data:
            cat[f'data {s}: exact operand pair'] += 1
        else:
            j = bisect.bisect_right(dkeys, rva) - 1
            cat[f'data {s}: nearest-pair delta (likely; check)'] += 1
    else:
        cat[f'not an engine address ({s})'] += 1
print(len(seen), 'distinct RVA literals')
for k, v in cat.most_common(): print(f'  {v:4}  {k}')
print('byte anchors vs function map:', dict(agree))
print('code sites needing RE (first 40):')
for rva, f, ln in unmapped[:40]: print(f'  0x{rva:x}  {f}:{ln}')
by = Counter(f for _, f, _ in unmapped)
print('by file:', by.most_common(20))
# per file: every RVA clean?
files = {}
for rva, rs in seen.items():
    s = sec(rva)
    ok = True
    if s == '.text':
        j = bisect.bisect_right(begins, rva) - 1
        ok = j >= 0 and of[j][0] <= rva < of[j][1] and of[j][0] in fmap
    elif s in ('.rdata', '.data'):
        ok = rva in data
    for r in rs:
        files.setdefault(r['file'], set()).add(ok)
clean = sorted(f for f, v in files.items() if v == {True})
mixed = sorted(f for f, v in files.items() if False in v)
print(len(clean), 'files all clean;', len(mixed), 'with sites needing work:', ', '.join(mixed))
print('disagreeing anchors:')
for rva, rs in sorted(seen.items()):
    a = next((r for r in rs if r['delta'] and r['hits'] == '1'), None)
    if not a or sec(rva) != '.text': continue
    j = bisect.bisect_right(begins, rva) - 1
    b = of[j][0]
    if b in fmap and fmap[b] - b != int(a['delta'], 16):
        print(f'  0x{rva:x} {a["file"]}:{a["line"]} anchor delta {a["delta"]} vs function map {fmap[b]-b:+#x}')
