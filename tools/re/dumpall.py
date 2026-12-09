# Linear disassembly of every .pdata function and of the code in the gaps between them (leaf functions and some
# funclets have no .pdata) into one text file ("rva<TAB>mnemonic op_str"; "F rva end" per function, "G rva end" per gap).
# Usage: dumpall.py <dll> <out.txt>
import sys, pefile, capstone
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
img = p.get_memory_mapped_image()
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
md.skipdata = True
text = next(s for s in p.sections if s.Name.startswith(b'.text'))
chunks, cur = [], text.VirtualAddress
for b, en in sorted({(e.struct.BeginAddress, e.struct.EndAddress) for e in p.DIRECTORY_ENTRY_EXCEPTION}):
    if b > cur:
        g = cur
        while g < b and img[g] in (0xCC, 0x90): g += 1
        if g < b: chunks.append(('G', g, b))
    chunks.append(('F', b, en))
    cur = max(cur, en)
seen = set()
with open(sys.argv[2], 'w') as out:
    for kind, b, en in chunks:
        if b in seen: continue
        seen.add(b)
        out.write(f'{kind} {b:x} {en:x}\n')
        for a, sz, m, o in md.disasm_lite(img[b:en], b):
            out.write(f'{a:x}\t{m} {o}\n')
