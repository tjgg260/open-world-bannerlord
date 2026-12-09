# Disassembles a function using its .pdata range (falls back to N bytes). Usage: dis.py <dll> <rva> [maxbytes]
import sys, pefile, capstone, struct
p = pefile.PE(sys.argv[1], fast_load=True)
p.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY['IMAGE_DIRECTORY_ENTRY_EXCEPTION']])
rva = int(sys.argv[2], 16); maxb = int(sys.argv[3], 0) if len(sys.argv) > 3 else 0x400
img = p.get_memory_mapped_image()
end = rva + maxb
for e in getattr(p, 'DIRECTORY_ENTRY_EXCEPTION', []):
    if e.struct.BeginAddress <= rva < e.struct.EndAddress:
        print(f'; pdata {e.struct.BeginAddress:#x}-{e.struct.EndAddress:#x}')
        if len(sys.argv) <= 3: end = e.struct.EndAddress
        break
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
for i in md.disasm(img[rva:end], rva):
    print(f'{i.address:#x}: {i.mnemonic} {i.op_str}')
