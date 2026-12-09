# strxref.py <dll> "string" ...: RIP-relative LEA xrefs (with containing function) to exact NUL-terminated strings.

import sys, struct, pefile, bisect
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
fns = sorted((e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION); st = [f[0] for f in fns]
img = p.get_memory_mapped_image()
t = next(s for s in p.sections if s.Name.startswith(b'.text')); tva = t.VirtualAddress; d = img[tva:tva+t.Misc_VirtualSize]
def fn_of(a):
    k = bisect.bisect_right(st, a) - 1
    return fns[k][0] if k >= 0 and a < fns[k][1] else 0
for s in sys.argv[2:]:
    pat = s.encode() + b'\0'; targets = []
    i = img.find(pat)
    while i != -1:
        if img[i-1] == 0: targets.append(i)
        i = img.find(pat, i+1)
    for tg in targets:
        hits = []
        for off in range(len(d)-7):
            if d[off] in (0x48, 0x4C) and d[off+1] == 0x8D and (d[off+2] & 0xC7) == 0x05:
                if tva+off+7+struct.unpack_from('<i', d, off+3)[0] == tg: hits.append(tva+off)
        print(f'{s!r} @ {tg:#x}:', ', '.join(f'{h:#x}(fn {fn_of(h):#x})' for h in hits))
