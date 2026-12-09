"""Semi-automatic port of an engine patch file to EngineMap (CalradiaWorldEngine/src/EngineMap.cs).
- (image|_image|img) + EXPR, image.ToInt64() + EXPR  ->  EngineMap.Must(EXPR)[.ToInt64()], where EXPR is a canon address:
  a constant / field name, an indexer (Sites[k], s.Rva), or a hex literal >= 0x10000, optionally "+ small number";
  pe/0x3C header reads are left alone.
- "(uint)Marshal.ReadInt32(X + pe + 8) != <Stamp>" (and "stamp != Stamp") -> "!EngineMap.All(out string engineWhy, CanonSites)".
- "private const uint <..>Stamp = 0x6ac88eb2;" -> the CanonSites list: every hex literal >= 0x10000 in code (not comments).
Prints what it changed and every line it left with an address-like form, for review. Line endings are kept.
Usage: python -I convert_patch.py <file.cs> [--exclude 0x994b0,...]
"""
import re, sys

path = sys.argv[1]
excl = set()
if '--exclude' in sys.argv:
    excl = {int(x, 16) for x in sys.argv[sys.argv.index('--exclude') + 1].split(',')}
s = open(path, newline='').read()
nl = '\r\n' if '\r\n' in s else '\n'
lines = s.split(nl)
lits = set()
for ln in lines:
    code = ln.split('//')[0]
    if code.strip().startswith('///'): continue
    for m in re.finditer(r'0x([0-9A-Fa-f]{5,7})\b', code):
        v = int(m.group(1), 16)
        if 0x10000 <= v < 0xED1000 and v not in excl: lits.add(v)
EXPR = r'(?!pe\b)(?:[A-Za-z_][\w\.]*(?:\[[^\]\[]+\])?|0x[0-9A-Fa-f]{5,7})(?: \+ (?:0x[0-9A-Fa-f]{1,3}|\d{1,3}))?'
n_long = n_ptr = 0
def long_sub(m):
    global n_long; n_long += 1; return f'EngineMap.Must({m.group(2)}).ToInt64()'
def ptr_sub(m):
    global n_ptr; n_ptr += 1; return f'EngineMap.Must({m.group(2)})'
s = re.sub(r'\b(image|_image|img|_img)\.ToInt64\(\) \+ (' + EXPR + r')(?![\w\[])', long_sub, s)
s = re.sub(r'\b(img|_img) \+ (' + EXPR + r')(?![\w\[])', long_sub, s)
s = re.sub(r'\b(image|_image) \+ (' + EXPR + r')(?![\w\[(])', ptr_sub, s)
# undo header reads that matched (image + 0x3C is < 0x10000 and pe is excluded, so only check)
n_stamp = 0
def stamp_sub(m):
    global n_stamp; n_stamp += 1; return '!EngineMap.All(out string engineWhy, CanonSites)'
s = re.sub(r'\(uint\)Marshal\.ReadInt32\([\w]+ \+ pe \+ 8\) != \w*Stamp\w*', stamp_sub, s)
s = re.sub(r'\bstamp != \w*Stamp\b', stamp_sub, s)
lst = ', '.join(f'0x{v:x}' for v in sorted(lits))
m = re.search(r'( *)private const uint (\w*Stamp\w*) = 0x6ac88eb2u?;[^\r\n]*', s, re.I)
if m:
    ind = m.group(1)
    s = s[:m.start()] + (f'{ind}// Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.{nl}'
                         f'{ind}private static readonly int[] CanonSites = {{ {lst} }};') + s[m.end():]
open(path, 'w', newline='').write(s)
print(f'{path}: {n_ptr} pointer forms, {n_long} long forms, {n_stamp} stamp checks, {len(lits)} canon literals, const stamp {"replaced" if m else "NOT FOUND"}')
for i, ln in enumerate(s.split(nl), 1):
    if re.search(r'\b(image|_image|img)\b\s*(\+|\.ToInt64)|Stamp\b|0x6ac88eb2', ln) and 'EngineMap' not in ln and not ln.strip().startswith('//'):
        print(f'  REVIEW {i}: {ln.strip()[:150]}')
