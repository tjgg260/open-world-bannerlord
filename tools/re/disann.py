# annotated disassembly: dis.py dll rva [maxbytes]; resolves rip-relative strings
import sys, re, pefile, capstone
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
img = p.get_memory_mapped_image(); rva = int(sys.argv[2], 16)
end = rva + (int(sys.argv[3], 0) if len(sys.argv) > 3 else 0x400)
if len(sys.argv) <= 3:
    for e in p.DIRECTORY_ENTRY_EXCEPTION:
        if e.struct.BeginAddress <= rva < e.struct.EndAddress: end = e.struct.EndAddress; break
def s_at(a):
    if a <= 0 or a >= len(img): return None
    b = img[a:a+100]; e = b.find(b'\0')
    if e >= 3 and all(32 <= c < 127 for c in b[:e]): return b[:e].decode()
    # wide string?
    try:
        w = img[a:a+200].decode('utf-16le').split('\0')[0]
        if len(w) >= 3 and all(32 <= ord(c) < 127 for c in w): return 'L' + w
    except Exception: pass
    return None
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
for i in md.disasm(img[rva:end], rva):
    note = ''
    m = re.search(r'\[rip ([+-]) (0x[0-9a-f]+)\]', i.op_str)
    if m:
        t = i.address + i.size + int(m.group(2), 16) * (1 if m.group(1) == '+' else -1)
        s = s_at(t); note = f'   ; {t:#x}' + (f' "{s}"' if s else '')
    print(f'{i.address:#x}: {i.mnemonic} {i.op_str}{note}')
