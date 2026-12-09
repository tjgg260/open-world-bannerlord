# callers.py dll rva... : direct E8/E9 call/jmp xrefs, with containing function
import sys, struct, pefile, bisect
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
fns = sorted((e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION); st = [f[0] for f in fns]
t = next(s for s in p.sections if s.Name.startswith(b'.text')); d = t.get_data(); tva = t.VirtualAddress
def fn_of(a):
    k = bisect.bisect_right(st, a) - 1
    return fns[k][0] if k >= 0 and a < fns[k][1] else 0
targets = {int(a, 16) for a in sys.argv[2:]}; res = {x: [] for x in targets}
for off in range(len(d)-5):
    if d[off] in (0xE8, 0xE9):
        tg = tva+off+5+struct.unpack_from('<i', d, off+1)[0]
        if tg in targets: res[tg].append((tva+off, d[off]))
img = p.get_memory_mapped_image()
for tg, hits in res.items():
    # also absolute pointers (vtables)
    va = (p.OPTIONAL_HEADER.ImageBase + tg).to_bytes(8, 'little'); ptrs = []
    i = img.find(va)
    while i != -1: ptrs.append(i); i = img.find(va, i+1)
    print(f'{tg:#x}: ' + ', '.join(f'{a:#x}{"j" if op==0xE9 else ""}(fn {fn_of(a):#x})' for a, op in hits) + (f'  ptrs: {[hex(x) for x in ptrs]}' if ptrs else ''))
